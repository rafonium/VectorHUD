using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace VectorHUD.Integrations
{
    public enum GuidanceCommand
    {
        Off,
        Hold,       // SAS StabilityAssist or SmartASS KILLROT
        Prograde,
        Retrograde,
        Normal,
        AntiNormal,
        RadialOut,
        RadialIn,
        Target,
        AntiTarget,
        Node,
        SurfaceAtt  // SmartASS SURFACE (HDG/PIT/ROL)
    }

    public sealed class ModDisplayModuleEntry
    {
        public string TypeName;
        public string DisplayName;
        public object ModuleInstance;
        public Func<bool> IsEnabled;
        public Action<bool> SetEnabled;
    }

    /// <summary>
    /// Soft-optional cached-reflection Translation Layer over MechJeb2 (v2.15+) + Stock SAS.
    /// Zero hard DLL dependency, zero per-frame reflection search, automatic SAS <-> SmartASS interlock.
    /// </summary>
    public sealed class MechJebBridge
    {
        public bool IsMechJebInstalled { get; private set; }
        public bool HasVesselMechJeb => _activeCore != null;
        internal object ActiveCore => _activeCore;
        internal Assembly MechJebAssembly => _mjAssembly;

        internal object GetComputerModule(string moduleName)
        {
            if (_activeCore == null || _mGetCompModByName == null || string.IsNullOrEmpty(moduleName))
                return null;
            try { return _mGetCompModByName.Invoke(_activeCore, new object[] { moduleName }); }
            catch { return null; }
        }

        private Assembly _mjAssembly;
        private Type _tCore;
        private Type _tSmartAss;
        private Type _tSmartTarget;
        private Type _tSmartMode;
        private Type _tDisplayMod;
        private Type _tEditableDouble;

        private MethodInfo _mGetCompModByName;
        private FieldInfo _fCoreNode;
        private FieldInfo _fCoreAttitude;
        private FieldInfo _fModulesList;

        // SmartASS & AttitudeController cached members
        private FieldInfo _fSaMode;
        private FieldInfo _fSaTarget;
        private FieldInfo _fSaHdg;
        private FieldInfo _fSaPit;
        private FieldInfo _fSaRol;
        private FieldInfo _fSaForceRol;
        private FieldInfo _fSaForcePitch;
        private FieldInfo _fSaForceYaw;
        private MethodInfo _mSaEngage;
        private PropertyInfo _pEdVal;
        private FieldInfo _fEdValConfig;
        private MethodInfo _mAttSetAxisControl;
        private FieldInfo _fAttKillRot;

        // NodeExecutor cached members
        private FieldInfo _fNodeState;
        private MethodInfo _mNodeExecOne;
        private MethodInfo _mNodeAbort;

        // DisplayModule cached members
        private PropertyInfo _pDispEnabled;
        private MethodInfo _mDispGetName;
        private FieldInfo _fMenuWindowStat;
        private Type _tMenuWindowStat;

        // Per-vessel cached instances
        private Vessel _boundVessel;
        private object _activeCore;
        private object _smartAss;
        private object _attitudeCtrl;
        private object _nodeExec;
        private object _menuModule;
        private bool _savedMenuState;
        private bool _origMenuEnabled = true;
        private bool _menuCurrentlyHidden;
        private readonly List<ModDisplayModuleEntry> _displayModules = new List<ModDisplayModuleEntry>();

        public IReadOnlyList<ModDisplayModuleEntry> DisplayModules => _displayModules;

        public MechJebBridge()
        {
            ResolveTypesOnce();
        }

        private void ResolveTypesOnce()
        {
            try
            {
                Assembly mjAsm = null;
                foreach (var la in AssemblyLoader.loadedAssemblies)
                {
                    if (la.assembly != null && la.assembly.GetName().Name == "MechJeb2")
                    {
                        mjAsm = la.assembly;
                        break;
                    }
                }
                if (mjAsm == null) return;
                _mjAssembly = mjAsm;

                _tCore = mjAsm.GetType("MuMech.MechJebCore");
                _tSmartAss = mjAsm.GetType("MuMech.MechJebModuleSmartASS");
                _tSmartTarget = mjAsm.GetType("MuMech.MechJebModuleSmartASS+Target");
                _tSmartMode = mjAsm.GetType("MuMech.MechJebModuleSmartASS+Mode");
                _tDisplayMod = mjAsm.GetType("MuMech.DisplayModule");
                _tEditableDouble = mjAsm.GetType("MuMech.EditableDouble");

                if (_tCore == null || _tSmartAss == null) return;

                _mGetCompModByName = _tCore.GetMethod("GetComputerModule", new[] { typeof(string) });
                _fCoreNode = _tCore.GetField("Node", BindingFlags.Public | BindingFlags.Instance);
                _fCoreAttitude = _tCore.GetField("Attitude", BindingFlags.Public | BindingFlags.Instance);
                _fModulesList = _tCore.GetField("_computerModules", BindingFlags.NonPublic | BindingFlags.Instance)
                                ?? _tCore.GetField("computerModules", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);

                _fSaMode = _tSmartAss.GetField("mode", BindingFlags.Public | BindingFlags.Instance);
                _fSaTarget = _tSmartAss.GetField("target", BindingFlags.Public | BindingFlags.Instance);
                _fSaHdg = _tSmartAss.GetField("srfHdg", BindingFlags.Public | BindingFlags.Instance);
                _fSaPit = _tSmartAss.GetField("srfPit", BindingFlags.Public | BindingFlags.Instance);
                _fSaRol = _tSmartAss.GetField("srfRol", BindingFlags.Public | BindingFlags.Instance);
                _fSaForceRol = _tSmartAss.GetField("forceRol", BindingFlags.Public | BindingFlags.Instance);
                _fSaForcePitch = _tSmartAss.GetField("forcePitch", BindingFlags.Public | BindingFlags.Instance);
                _fSaForceYaw = _tSmartAss.GetField("forceYaw", BindingFlags.Public | BindingFlags.Instance);
                _mSaEngage = _tSmartAss.GetMethod("Engage", new[] { typeof(bool) });

                if (_tEditableDouble != null)
                {
                    // CRITICAL: MechJeb2 EditableDoubleMult defines capital-V 'Val' & 'ValConfig'!
                    const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.FlattenHierarchy;
                    _pEdVal = _tEditableDouble.GetProperty("Val", flags)
                              ?? _tEditableDouble.GetProperty("val", flags);
                    _fEdValConfig = _tEditableDouble.GetField("ValConfig", flags)
                                    ?? _tEditableDouble.GetField("_val", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.FlattenHierarchy);
                }

                Type tAtt = mjAsm.GetType("MuMech.MechJebModuleAttitudeController");
                if (tAtt != null)
                {
                    _mAttSetAxisControl = tAtt.GetMethod("SetAxisControl", new[] { typeof(bool), typeof(bool), typeof(bool) });
                    _fAttKillRot = tAtt.GetField("attitudeKILLROT", BindingFlags.Public | BindingFlags.Instance);
                }

                Type tNode = mjAsm.GetType("MuMech.MechJebModuleNodeExecutor");
                if (tNode != null)
                {
                    _fNodeState = tNode.GetField("State", BindingFlags.Public | BindingFlags.Instance);
                    _mNodeExecOne = tNode.GetMethod("ExecuteOneNode", new[] { typeof(object) });
                    _mNodeAbort = tNode.GetMethod("Abort", Type.EmptyTypes);
                }

                if (_tDisplayMod != null)
                {
                    _pDispEnabled = _tDisplayMod.GetProperty("Enabled", BindingFlags.Public | BindingFlags.Instance)
                                    ?? _tDisplayMod.GetProperty("enabled", BindingFlags.Public | BindingFlags.Instance);
                    _mDispGetName = _tDisplayMod.GetMethod("GetName", Type.EmptyTypes);
                }

                Type tMenu = mjAsm.GetType("MuMech.MechJebModuleMenu");
                if (tMenu != null)
                {
                    _fMenuWindowStat = tMenu.GetField("windowStat", BindingFlags.Public | BindingFlags.Instance);
                    _tMenuWindowStat = mjAsm.GetType("MuMech.MechJebModuleMenu+WindowStat");
                }

                IsMechJebInstalled = true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] MechJebBridge init fallback (stock only): " + ex.Message);
                IsMechJebInstalled = false;
            }
        }

        public void BindVessel(Vessel vessel)
        {
            RestoreStockMenu();
            _boundVessel = vessel;
            _activeCore = null;
            _smartAss = null;
            _attitudeCtrl = null;
            _nodeExec = null;
            _menuModule = null;
            _savedMenuState = false;
            _menuCurrentlyHidden = false;
            _displayModules.Clear();

            if (!IsMechJebInstalled || vessel == null || vessel.Parts == null) return;

            try
            {
                for (int i = 0; i < vessel.Parts.Count && _activeCore == null; i++)
                {
                    Part p = vessel.Parts[i];
                    if (p == null || p.Modules == null) continue;
                    for (int j = 0; j < p.Modules.Count; j++)
                    {
                        PartModule pm = p.Modules[j];
                        if (pm != null && _tCore.IsInstanceOfType(pm))
                        {
                            _activeCore = pm;
                            break;
                        }
                    }
                }

                if (_activeCore == null) return;

                _smartAss = _mGetCompModByName?.Invoke(_activeCore, new object[] { "MechJebModuleSmartASS" });
                _attitudeCtrl = _fCoreAttitude?.GetValue(_activeCore);
                _nodeExec = _fCoreNode?.GetValue(_activeCore);
                _menuModule = _mGetCompModByName?.Invoke(_activeCore, new object[] { "MechJebModuleMenu" });

                // Discover all DisplayModules once per vessel for Command Palette
                if (_fModulesList != null && _tDisplayMod != null)
                {
                    if (_fModulesList.GetValue(_activeCore) is IEnumerable mods)
                    {
                        foreach (object m in mods)
                        {
                            if (m == null || !_tDisplayMod.IsInstanceOfType(m)) continue;
                            string typeName = m.GetType().Name;
                            if (typeName == "MechJebModuleMenu") continue;
                            string dispName = typeName.Replace("MechJebModule", "");
                            try
                            {
                                string localized = _mDispGetName?.Invoke(m, null) as string;
                                if (!string.IsNullOrEmpty(localized)) dispName = localized;
                            }
                            catch { /* keep fallback name */ }

                            object captured = m;
                            _displayModules.Add(new ModDisplayModuleEntry
                            {
                                TypeName = typeName,
                                DisplayName = dispName,
                                ModuleInstance = captured,
                                IsEnabled = () => _pDispEnabled != null && (bool)_pDispEnabled.GetValue(captured),
                                SetEnabled = v => _pDispEnabled?.SetValue(captured, v)
                            });
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] MechJebBridge.BindVessel warning: " + ex.Message);
            }
        }

        public bool IsNodeExecuting()
        {
            if (_nodeExec == null || _fNodeState == null) return false;
            try
            {
                object state = _fNodeState.GetValue(_nodeExec);
                return state != null && !string.Equals(state.ToString(), "IDLE", StringComparison.Ordinal);
            }
            catch { return false; }
        }

        public string GetNodeStateLabel()
        {
            if (_nodeExec == null || _fNodeState == null) return "IDLE";
            try
            {
                return _fNodeState.GetValue(_nodeExec)?.ToString() ?? "IDLE";
            }
            catch { return "IDLE"; }
        }

        public void ExecuteNextNode()
        {
            if (_nodeExec == null || _mNodeExecOne == null) return;
            Vessel v = FlightGlobals.ActiveVessel;
            if (v?.patchedConicSolver == null || v.patchedConicSolver.maneuverNodes.Count == 0) return;
            try { _mNodeExecOne.Invoke(_nodeExec, new object[] { this }); }
            catch (Exception ex) { Debug.LogWarning("[VectorHUD] ExecuteNextNode failed: " + (ex.InnerException?.Message ?? ex.Message)); }
        }

        public void AbortNodeExecution()
        {
            if (_nodeExec == null || _mNodeAbort == null) return;
            try { _mNodeAbort.Invoke(_nodeExec, null); }
            catch (Exception ex) { Debug.LogWarning("[VectorHUD] AbortNodeExecution failed: " + ex.Message); }
        }

        /// <summary>
        /// Unified guidance command with automatic Stock SAS <-> SmartASS interlock.
        /// When preferStockSas is true, all guidance modes EXCEPT SurfaceAtt use KSP Stock SAS;
        /// SurfaceAtt always uses MechJeb SmartASS when installed.
        /// </summary>
        public void ApplyGuidance(Vessel vessel, GuidanceCommand cmd, FlightGlobals.SpeedDisplayModes speedMode,
            double hdg = 90.0, double pit = 0.0, double rol = 0.0, bool lockRoll = true, bool resetPid = true,
            bool preferStockSas = false)
        {
            if (vessel == null) return;

            if (cmd == GuidanceCommand.Off)
            {
                SetSmartAssOff();
                vessel.ActionGroups.SetGroup(KSPActionGroup.SAS, false);
                vessel.Autopilot?.Disable();
                return;
            }

            bool useSmartAss = (cmd == GuidanceCommand.SurfaceAtt || !preferStockSas)
                               && _smartAss != null && _tSmartTarget != null && _mSaEngage != null;

            // Use MechJeb SmartASS when selected (or always for SurfaceAtt HDG/PIT/ROL)
            if (useSmartAss)
            {
                string targetName = MapSmartAssTarget(cmd, speedMode);
                if (targetName != null)
                {
                    try
                    {
                        vessel.ActionGroups.SetGroup(KSPActionGroup.SAS, false); // Interlock: disable stock SAS
                        vessel.Autopilot?.Disable();
                        if (cmd != GuidanceCommand.Hold && _attitudeCtrl != null && _fAttKillRot != null)
                            _fAttKillRot.SetValue(_attitudeCtrl, false);

                        if (cmd == GuidanceCommand.SurfaceAtt)
                        {
                            SetEditableDouble(_fSaHdg, hdg);
                            SetEditableDouble(_fSaPit, pit);
                            SetEditableDouble(_fSaRol, rol);
                            _fSaForcePitch?.SetValue(_smartAss, true);
                            _fSaForceYaw?.SetValue(_smartAss, true);
                            _fSaForceRol?.SetValue(_smartAss, lockRoll);
                            if (_fSaMode != null && _tSmartMode != null)
                                _fSaMode.SetValue(_smartAss, Enum.Parse(_tSmartMode, "SURFACE"));
                        }

                        _fSaTarget.SetValue(_smartAss, Enum.Parse(_tSmartTarget, targetName));
                        _mSaEngage.Invoke(_smartAss, new object[] { resetPid });

                        if (cmd == GuidanceCommand.SurfaceAtt && _attitudeCtrl != null && _mAttSetAxisControl != null)
                            _mAttSetAxisControl.Invoke(_attitudeCtrl, new object[] { true, true, lockRoll });
                        return;
                    }
                    catch (Exception ex)
                    {
                        Debug.LogWarning("[VectorHUD] SmartASS apply fallback to SAS: " + ex.Message);
                    }
                }
            }

            // KSP Stock SAS (direct Enable(mode) prevents VesselAutopilot.Update() from resetting to StabilityAssist!)
            SetSmartAssOff();
            vessel.ActionGroups.SetGroup(KSPActionGroup.SAS, true);
            VesselAutopilot.AutopilotMode sasMode = MapStockSasMode(cmd);
            if (vessel.Autopilot != null)
            {
                if (vessel.Autopilot.CanSetMode(sasMode))
                    vessel.Autopilot.Enable(sasMode);
                else if (vessel.Autopilot.CanSetMode(VesselAutopilot.AutopilotMode.StabilityAssist))
                    vessel.Autopilot.Enable(VesselAutopilot.AutopilotMode.StabilityAssist);
            }
        }

        public void SetSmartAssOff()
        {
            if (_smartAss == null || _tSmartTarget == null || _mSaEngage == null) return;
            try
            {
                _fSaTarget.SetValue(_smartAss, Enum.Parse(_tSmartTarget, "OFF"));
                _mSaEngage.Invoke(_smartAss, new object[] { false });
            }
            catch { /* safe ignore */ }
        }

        public bool ToggleDisplayModule(string typeNameContains)
        {
            for (int i = 0; i < _displayModules.Count; i++)
            {
                var dm = _displayModules[i];
                if (dm.TypeName.IndexOf(typeNameContains, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    bool next = !dm.IsEnabled();
                    dm.SetEnabled(next);
                    return next;
                }
            }
            return false;
        }

        /// <summary>
        /// Safely hides/restores the floating MechJeb2 sidebar tab & menu (MechJebModuleMenu)
        /// without affecting SmartASS, NodeExecutor, or individual windows opened via Command Palette.
        /// </summary>
        public void SetStockMenuHidden(bool hidden)
        {
            if (_menuModule == null || _pDispEnabled == null) return;
            try
            {
                if (!_savedMenuState)
                {
                    _origMenuEnabled = (bool)_pDispEnabled.GetValue(_menuModule);
                    _savedMenuState = true;
                }

                if (hidden)
                {
                    if ((bool)_pDispEnabled.GetValue(_menuModule))
                        _pDispEnabled.SetValue(_menuModule, false);
                    if (_fMenuWindowStat != null && _tMenuWindowStat != null)
                        _fMenuWindowStat.SetValue(_menuModule, Enum.Parse(_tMenuWindowStat, "HIDDEN"));
                    _menuCurrentlyHidden = true;
                }
                else if (_menuCurrentlyHidden)
                {
                    _pDispEnabled.SetValue(_menuModule, _origMenuEnabled);
                    _menuCurrentlyHidden = false;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] SetStockMenuHidden warning: " + ex.Message);
            }
        }

        public void RestoreStockMenu()
        {
            if (!_menuCurrentlyHidden || _menuModule == null || _pDispEnabled == null) return;
            try
            {
                _pDispEnabled.SetValue(_menuModule, _origMenuEnabled);
                _menuCurrentlyHidden = false;
            }
            catch { }
        }

        private void SetEditableDouble(FieldInfo field, double val)
        {
            if (field == null || _smartAss == null) return;
            object ed = field.GetValue(_smartAss);
            if (ed == null) return;
            if (_pEdVal != null && _pEdVal.CanWrite) _pEdVal.SetValue(ed, val);
            else _fEdValConfig?.SetValue(ed, val);
        }

        private static string MapSmartAssTarget(GuidanceCommand cmd, FlightGlobals.SpeedDisplayModes mode)
        {
            bool srf = mode == FlightGlobals.SpeedDisplayModes.Surface;
            bool tgt = mode == FlightGlobals.SpeedDisplayModes.Target;
            switch (cmd)
            {
                case GuidanceCommand.Hold:       return "KILLROT";
                case GuidanceCommand.Prograde:   return tgt ? "RELATIVE_PLUS" : (srf ? "SURFACE_PROGRADE" : "PROGRADE");
                case GuidanceCommand.Retrograde: return tgt ? "RELATIVE_MINUS" : (srf ? "SURFACE_RETROGRADE" : "RETROGRADE");
                case GuidanceCommand.Normal:     return "NORMAL_PLUS";
                case GuidanceCommand.AntiNormal: return "NORMAL_MINUS";
                case GuidanceCommand.RadialOut:  return "RADIAL_PLUS";
                case GuidanceCommand.RadialIn:   return "RADIAL_MINUS";
                case GuidanceCommand.Target:     return "TARGET_PLUS";
                case GuidanceCommand.AntiTarget: return "TARGET_MINUS";
                case GuidanceCommand.Node:       return "NODE";
                case GuidanceCommand.SurfaceAtt: return "SURFACE";
                default: return null;
            }
        }

        public static VesselAutopilot.AutopilotMode MapStockSasMode(GuidanceCommand cmd)
        {
            switch (cmd)
            {
                case GuidanceCommand.Prograde:   return VesselAutopilot.AutopilotMode.Prograde;
                case GuidanceCommand.Retrograde: return VesselAutopilot.AutopilotMode.Retrograde;
                case GuidanceCommand.Normal:     return VesselAutopilot.AutopilotMode.Normal;
                case GuidanceCommand.AntiNormal: return VesselAutopilot.AutopilotMode.Antinormal;
                case GuidanceCommand.RadialOut:  return VesselAutopilot.AutopilotMode.RadialOut;
                case GuidanceCommand.RadialIn:   return VesselAutopilot.AutopilotMode.RadialIn;
                case GuidanceCommand.Target:     return VesselAutopilot.AutopilotMode.Target;
                case GuidanceCommand.AntiTarget: return VesselAutopilot.AutopilotMode.AntiTarget;
                case GuidanceCommand.Node:       return VesselAutopilot.AutopilotMode.Maneuver;
                default:                         return VesselAutopilot.AutopilotMode.StabilityAssist;
            }
        }

        public static GuidanceCommand MapFromStockSasMode(VesselAutopilot.AutopilotMode mode)
        {
            switch (mode)
            {
                case VesselAutopilot.AutopilotMode.Prograde:   return GuidanceCommand.Prograde;
                case VesselAutopilot.AutopilotMode.Retrograde: return GuidanceCommand.Retrograde;
                case VesselAutopilot.AutopilotMode.Normal:     return GuidanceCommand.Normal;
                case VesselAutopilot.AutopilotMode.Antinormal: return GuidanceCommand.AntiNormal;
                case VesselAutopilot.AutopilotMode.RadialOut:  return GuidanceCommand.RadialOut;
                case VesselAutopilot.AutopilotMode.RadialIn:   return GuidanceCommand.RadialIn;
                case VesselAutopilot.AutopilotMode.Target:     return GuidanceCommand.Target;
                case VesselAutopilot.AutopilotMode.AntiTarget: return GuidanceCommand.AntiTarget;
                case VesselAutopilot.AutopilotMode.Maneuver:   return GuidanceCommand.Node;
                default:                                       return GuidanceCommand.Hold;
            }
        }
    }
}
