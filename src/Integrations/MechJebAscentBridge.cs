using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using UnityEngine;

namespace VectorHUD.Integrations
{
    /// <summary>
    /// Cached-reflection Translation Layer over MechJeb2's full Ascent Suite
    /// (Ascent Guidance + Ascent Settings + Ascent Path Editor + PVG Settings + Autostage Settings).
    /// Zero hard DLL dependency, 100% parameter preservation, unit-faithful EditableDoubleMult access.
    /// </summary>
    public sealed class MechJebAscentBridge
    {
        private readonly MechJebBridge _mj;
        private readonly object _userToken = new object();

        // Cached Types & Core handles
        private bool _resolved;
        private PropertyInfo _pCoreAscent;
        private FieldInfo _fCoreAscentSettings;
        private FieldInfo _fCoreThrust;
        private FieldInfo _fCoreStaging;
        private FieldInfo _fCoreGuidance;
        private FieldInfo _fCoreNode;
        private FieldInfo _fCoreSettings;

        // AscentBaseAutopilot + UserPool
        private FieldInfo _fApStatus;
        private FieldInfo _fApTimedLaunch;
        private FieldInfo _fApCurMaxAoA;
        private PropertyInfo _pApTMinus;
        private PropertyInfo _pApEnabled;
        private FieldInfo _fApUsers;
        private MethodInfo _mApStartCountdown;
        private MethodInfo _mPoolAdd;
        private MethodInfo _mPoolRemove;
        private MethodInfo _mPoolClear;

        // AscentSettings
        private Type _tAscentType;
        private PropertyInfo _pSetAscentType;
        private PropertyInfo _pSetAutostage;
        private PropertyInfo _pSetAutoTurnStartAlt;
        private PropertyInfo _pSetAutoTurnStartVel;
        private PropertyInfo _pSetAutoTurnEndAlt;
        private readonly Dictionary<string, FieldInfo> _setFields = new Dictionary<string, FieldInfo>(StringComparer.Ordinal);
        private readonly Dictionary<string, FieldInfo> _thrFields = new Dictionary<string, FieldInfo>(StringComparer.Ordinal);
        private readonly Dictionary<string, FieldInfo> _stgFields = new Dictionary<string, FieldInfo>(StringComparer.Ordinal);

        // GuidanceController (PVG), NodeExecutor, Settings
        private FieldInfo _fGuidUllage;
        private FieldInfo _fGuidVgo;
        private FieldInfo _fGuidTgo;
        private FieldInfo _fGuidStatus;
        private FieldInfo _fNodeAutowarp;
        private FieldInfo _fModRssMode;

        // EditableDoubleMult / EditableInt / EditableIntList
        private PropertyInfo _pEdDoubleVal;
        private PropertyInfo _pEdDoubleText;
        private PropertyInfo _pEdIntVal;
        private PropertyInfo _pEdIntText;
        private PropertyInfo _pEdIntListText;

        // Timed launch math (MechJeb2 + MechJebLib.Functions.Astro)
        private MethodInfo _mTimeToPhaseAngle;
        private MethodInfo _mMinTimeToPlane;
        private MethodInfo _mTimeToPlane;

        // Soft-optional MechJebClassicApGuard compiled delegates (zero hard DLL dependency, zero alloc)
        private delegate bool ApGuardTelemetryDelegate(
            object classicAutopilot,
            out bool isActive,
            out bool isArmed,
            out double pitchLiftDeg,
            out double pitchFloorDeg,
            out double signedTimeToAp,
            out double targetTimeToAp);

        private bool _apGuardInstalled;
        private Func<bool> _getApGuardEnabled;
        private Action<bool> _setApGuardEnabled;
        private Func<bool> _getApGuardAutoTarget;
        private Action<bool> _setApGuardAutoTarget;
        private Func<double> _getApGuardManualTarget;
        private Action<double> _setApGuardManualTarget;
        private Func<double> _getApGuardMaxPitch;
        private Action<double> _setApGuardMaxPitch;
        private ApGuardTelemetryDelegate _getApGuardTelemetry;

        // Bound per-vessel instances
        private object _lastCore;
        private object _ascentSettings;
        private object _thrust;
        private object _staging;
        private object _guidance;
        private object _node;
        private object _mjSettings;

        public MechJebAscentBridge(MechJebBridge mj)
        {
            _mj = mj;
        }

        public bool IsAvailable
        {
            get
            {
                EnsureBound();
                return _ascentSettings != null;
            }
        }

        private void ResolveOnce()
        {
            if (_resolved) return;
            _resolved = true;
            Assembly mjAsm = _mj?.MechJebAssembly;
            if (mjAsm == null) return;

            try
            {
                const BindingFlags pubInst = BindingFlags.Public | BindingFlags.Instance | BindingFlags.FlattenHierarchy;
                Type tCore = mjAsm.GetType("MuMech.MechJebCore");
                if (tCore == null) return;

                _pCoreAscent = tCore.GetProperty("Ascent", pubInst);
                _fCoreAscentSettings = tCore.GetField("AscentSettings", pubInst);
                _fCoreThrust = tCore.GetField("Thrust", pubInst);
                _fCoreStaging = tCore.GetField("Staging", pubInst);
                _fCoreGuidance = tCore.GetField("Guidance", pubInst);
                _fCoreNode = tCore.GetField("Node", pubInst);
                _fCoreSettings = tCore.GetField("Settings", pubInst);

                Type tAp = mjAsm.GetType("MuMech.MechJebModuleAscentBaseAutopilot");
                if (tAp != null)
                {
                    _fApStatus = tAp.GetField("Status", pubInst);
                    _fApTimedLaunch = tAp.GetField("TimedLaunch", pubInst);
                    _fApCurMaxAoA = tAp.GetField("CurrentMaxAoA", pubInst);
                    _pApTMinus = tAp.GetProperty("TMinus", pubInst);
                    _pApEnabled = tAp.GetProperty("Enabled", pubInst);
                    _fApUsers = tAp.GetField("Users", pubInst);
                    _mApStartCountdown = tAp.GetMethod("StartCountdown", new[] { typeof(double) });
                }

                Type tPool = mjAsm.GetType("MuMech.UserPool");
                if (tPool != null)
                {
                    _mPoolAdd = tPool.GetMethod("Add", new[] { typeof(object) });
                    _mPoolRemove = tPool.GetMethod("Remove", new[] { typeof(object) });
                    _mPoolClear = tPool.GetMethod("Clear", Type.EmptyTypes);
                }

                _tAscentType = mjAsm.GetType("MuMech.AscentType");
                Type tSet = mjAsm.GetType("MuMech.MechJebModuleAscentSettings");
                if (tSet != null)
                {
                    _pSetAscentType = tSet.GetProperty("AscentType", pubInst);
                    _pSetAutostage = tSet.GetProperty("Autostage", pubInst);
                    _pSetAutoTurnStartAlt = tSet.GetProperty("AutoTurnStartAltitude", pubInst);
                    _pSetAutoTurnStartVel = tSet.GetProperty("AutoTurnStartVelocity", pubInst);
                    _pSetAutoTurnEndAlt = tSet.GetProperty("AutoTurnEndAltitude", pubInst);
                    foreach (FieldInfo f in tSet.GetFields(pubInst))
                        _setFields[f.Name] = f;
                }

                Type tThr = mjAsm.GetType("MuMech.MechJebModuleThrustController");
                if (tThr != null)
                {
                    foreach (FieldInfo f in tThr.GetFields(pubInst))
                        _thrFields[f.Name] = f;
                }

                Type tStg = mjAsm.GetType("MuMech.MechJebModuleStagingController");
                if (tStg != null)
                {
                    foreach (FieldInfo f in tStg.GetFields(pubInst))
                        _stgFields[f.Name] = f;
                }

                Type tGuid = mjAsm.GetType("MuMech.MechJebModuleGuidanceController");
                if (tGuid != null)
                {
                    _fGuidUllage = tGuid.GetField("UllageLeadTime", pubInst);
                    _fGuidVgo = tGuid.GetField("VGO", pubInst);
                    _fGuidTgo = tGuid.GetField("Tgo", pubInst);
                    _fGuidStatus = tGuid.GetField("Status", pubInst);
                }

                Type tNode = mjAsm.GetType("MuMech.MechJebModuleNodeExecutor");
                _fNodeAutowarp = tNode?.GetField("Autowarp", pubInst);

                Type tModSet = mjAsm.GetType("MuMech.MechJebModuleSettings");
                _fModRssMode = tModSet?.GetField("rssMode", pubInst);

                Type tEdMult = mjAsm.GetType("MuMech.EditableDoubleMult");
                if (tEdMult != null)
                {
                    _pEdDoubleVal = tEdMult.GetProperty("Val", pubInst);
                    _pEdDoubleText = tEdMult.GetProperty("Text", pubInst);
                }

                Type tEdInt = mjAsm.GetType("MuMech.EditableInt");
                if (tEdInt != null)
                {
                    _pEdIntVal = tEdInt.GetProperty("Val", pubInst);
                    _pEdIntText = tEdInt.GetProperty("Text", pubInst);
                }

                Type tEdIntList = mjAsm.GetType("MuMech.EditableIntList");
                _pEdIntListText = tEdIntList?.GetProperty("Text", pubInst);

                Type tMenu = mjAsm.GetType("MuMech.MechJebModuleAscentMenu");
                _mTimeToPhaseAngle = tMenu?.GetMethod("TimeToPhaseAngle",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance);

                // Resolve MechJebLib.Functions.Astro and optional MechJebClassicApGuard.ApGuardApi
                foreach (var la in AssemblyLoader.loadedAssemblies)
                {
                    if (la.assembly == null) continue;
                    if (_mMinTimeToPlane == null)
                    {
                        Type tAstro = la.assembly.GetType("MechJebLib.Functions.Astro");
                        if (tAstro != null)
                        {
                            _mMinTimeToPlane = tAstro.GetMethod("MinimumTimeToPlane", BindingFlags.Public | BindingFlags.Static);
                            _mTimeToPlane = tAstro.GetMethod("TimeToPlane", BindingFlags.Public | BindingFlags.Static);
                        }
                    }

                    if (!_apGuardInstalled)
                    {
                        Type tApGuard = la.assembly.GetType("MechJebClassicApGuard.ApGuardApi");
                        if (tApGuard != null)
                        {
                            BindApGuardApi(tApGuard);
                        }
                    }

                    if (_mMinTimeToPlane != null && _apGuardInstalled)
                    {
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] MechJebAscentBridge resolve warning: " + ex.Message);
            }
        }

        private void EnsureBound()
        {
            ResolveOnce();
            object core = _mj?.ActiveCore;
            if (core == _lastCore) return;
            _lastCore = core;
            _ascentSettings = null;
            _thrust = null;
            _staging = null;
            _guidance = null;
            _node = null;
            _mjSettings = null;
            if (core == null) return;

            try
            {
                _ascentSettings = _fCoreAscentSettings?.GetValue(core);
                _thrust = _fCoreThrust?.GetValue(core);
                _staging = _fCoreStaging?.GetValue(core);
                _guidance = _fCoreGuidance?.GetValue(core);
                _node = _fCoreNode?.GetValue(core);
                _mjSettings = _fCoreSettings?.GetValue(core);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] MechJebAscentBridge bind warning: " + ex.Message);
            }
        }

        private object GetActiveAutopilot()
        {
            EnsureBound();
            if (_lastCore == null || _pCoreAscent == null) return null;
            try { return _pCoreAscent.GetValue(_lastCore); }
            catch { return null; }
        }

        public bool IsEngaged
        {
            get
            {
                object ap = GetActiveAutopilot();
                if (ap == null || _pApEnabled == null) return false;
                try { return (bool)_pApEnabled.GetValue(ap); }
                catch { return false; }
            }
        }

        public bool IsTimedLaunch
        {
            get
            {
                object ap = GetActiveAutopilot();
                if (ap == null || _fApTimedLaunch == null) return false;
                try { return (bool)_fApTimedLaunch.GetValue(ap); }
                catch { return false; }
            }
        }

        public double TMinus
        {
            get
            {
                object ap = GetActiveAutopilot();
                if (ap == null || _pApTMinus == null) return 0.0;
                try { return (double)_pApTMinus.GetValue(ap); }
                catch { return 0.0; }
            }
        }

        public string Status
        {
            get
            {
                object ap = GetActiveAutopilot();
                if (ap == null || _fApStatus == null) return "UNAVAILABLE";
                try
                {
                    string s = _fApStatus.GetValue(ap) as string;
                    return string.IsNullOrEmpty(s) ? (IsEngaged ? "ACTIVE" : "READY") : s;
                }
                catch { return "READY"; }
            }
        }

        public double CurrentMaxAoA
        {
            get
            {
                object ap = GetActiveAutopilot();
                if (ap == null || _fApCurMaxAoA == null) return 0.0;
                try { return (double)_fApCurMaxAoA.GetValue(ap); }
                catch { return 0.0; }
            }
        }

        public bool IsPvg
        {
            get
            {
                EnsureBound();
                if (_ascentSettings == null || _pSetAscentType == null) return false;
                try { return string.Equals(_pSetAscentType.GetValue(_ascentSettings)?.ToString(), "PVG", StringComparison.OrdinalIgnoreCase); }
                catch { return false; }
            }
            set
            {
                EnsureBound();
                if (_ascentSettings == null || _pSetAscentType == null || _tAscentType == null) return;
                try
                {
                    bool wasEngaged = IsEngaged;
                    if (wasEngaged) Disengage();
                    _pSetAscentType.SetValue(_ascentSettings, Enum.Parse(_tAscentType, value ? "PVG" : "CLASSIC"));
                    if (wasEngaged) Engage(FlightGlobals.ActiveVessel);
                }
                catch (Exception ex) { Debug.LogWarning("[VectorHUD] Set IsPvg failed: " + ex.Message); }
            }
        }

        public void Engage(Vessel v)
        {
            object ap = GetActiveAutopilot();
            if (ap == null || _fApUsers == null || _mPoolAdd == null) return;
            try
            {
                // Interlock: yield Stock SAS & SmartASS so Ascent autopilot takes clean authority
                _mj?.SetSmartAssOff();
                if (v != null) v.ActionGroups.SetGroup(KSPActionGroup.SAS, false);
                object pool = _fApUsers.GetValue(ap);
                if (pool != null) _mPoolAdd.Invoke(pool, new[] { _userToken });
            }
            catch (Exception ex) { Debug.LogWarning("[VectorHUD] Ascent Engage failed: " + ex.Message); }
        }

        public void Disengage()
        {
            object ap = GetActiveAutopilot();
            if (ap == null || _fApUsers == null) return;
            try
            {
                AbortTimedLaunch();
                object pool = _fApUsers.GetValue(ap);
                if (pool != null)
                {
                    if (_mPoolClear != null) _mPoolClear.Invoke(pool, null);
                    else _mPoolRemove?.Invoke(pool, new[] { _userToken });
                }
            }
            catch (Exception ex) { Debug.LogWarning("[VectorHUD] Ascent Disengage failed: " + ex.Message); }
        }

        public void ToggleEngage(Vessel v)
        {
            if (IsEngaged) Disengage();
            else Engage(v);
        }

        public void AbortTimedLaunch()
        {
            object ap = GetActiveAutopilot();
            if (ap == null) return;
            try
            {
                _fApTimedLaunch?.SetValue(ap, false);
                SetSettingBool("LaunchingToPlane", false);
                SetSettingBool("LaunchingToRendezvous", false);
                SetSettingBool("LaunchingToMatchLan", false);
                SetSettingBool("LaunchingToLan", false);
                if (TimeWarp.CurrentRateIndex > 0) TimeWarp.SetRate(0, false);
            }
            catch { }
        }

        public bool LaunchToPlane(Vessel v)
        {
            object ap = GetActiveAutopilot();
            if (ap == null || v == null || v.mainBody == null || _mApStartCountdown == null || _mMinTimeToPlane == null) return false;
            Orbit tgtOrbit = v.targetObject?.GetOrbit();
            if (tgtOrbit == null || tgtOrbit.referenceBody != v.mainBody) return false;

            try
            {
                double celestialLon = (v.mainBody.rotationAngle + v.longitude) % 360.0;
                double lanDiff = GetSettingDouble("LaunchLANDifference");
                object tuple = _mMinTimeToPlane.Invoke(null, new object[]
                {
                    v.mainBody.rotationPeriod, v.latitude, celestialLon,
                    tgtOrbit.LAN - lanDiff, tgtOrbit.inclination
                });
                if (tuple == null) return false;
                Type tt = tuple.GetType();
                double dt = (double)tt.GetField("Item1").GetValue(tuple);
                double signedInc = (double)tt.GetField("Item2").GetValue(tuple);

                SetSettingDouble("DesiredInclination", signedInc);
                SetSettingBool("LaunchingToPlane", true);
                SetSettingBool("LaunchingToRendezvous", false);
                SetSettingBool("LaunchingToMatchLan", false);
                SetSettingBool("LaunchingToLan", false);

                if (!IsEngaged) Engage(v);
                _mApStartCountdown.Invoke(ap, new object[] { Planetarium.GetUniversalTime() + dt });
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] LaunchToPlane failed: " + ex.Message);
                return false;
            }
        }

        public bool LaunchToRendezvous(Vessel v)
        {
            object ap = GetActiveAutopilot();
            if (ap == null || v == null || v.mainBody == null || _mApStartCountdown == null || _mTimeToPhaseAngle == null) return false;
            Orbit tgtOrbit = v.targetObject?.GetOrbit();
            if (tgtOrbit == null || tgtOrbit.referenceBody != v.mainBody) return false;

            try
            {
                double phase = GetSettingDouble("LaunchPhaseAngle");
                double dt = (double)_mTimeToPhaseAngle.Invoke(null, new object[]
                {
                    phase, v.mainBody, v.longitude, tgtOrbit
                });
                SetSettingBool("LaunchingToRendezvous", true);
                SetSettingBool("LaunchingToPlane", false);
                SetSettingBool("LaunchingToMatchLan", false);
                SetSettingBool("LaunchingToLan", false);

                if (!IsEngaged) Engage(v);
                _mApStartCountdown.Invoke(ap, new object[] { Planetarium.GetUniversalTime() + dt });
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] LaunchToRendezvous failed: " + ex.Message);
                return false;
            }
        }

        public bool LaunchToLan(Vessel v)
        {
            object ap = GetActiveAutopilot();
            if (ap == null || v == null || v.mainBody == null || _mApStartCountdown == null || _mTimeToPlane == null) return false;
            try
            {
                double celestialLon = (v.mainBody.rotationAngle + v.longitude) % 360.0;
                double inc = GetSettingDouble("DesiredInclination");
                double lan = GetSettingDouble("DesiredLan") - GetSettingDouble("LaunchLANDifference");
                double dt = (double)_mTimeToPlane.Invoke(null, new object[]
                {
                    v.mainBody.rotationPeriod, v.latitude, celestialLon, lan, inc
                });
                SetSettingBool("LaunchingToLan", true);
                SetSettingBool("LaunchingToPlane", false);
                SetSettingBool("LaunchingToRendezvous", false);
                if (!IsEngaged) Engage(v);
                _mApStartCountdown.Invoke(ap, new object[] { Planetarium.GetUniversalTime() + dt });
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] LaunchToLan failed: " + ex.Message);
                return false;
            }
        }

        public string GetPvgReadout()
        {
            EnsureBound();
            if (_guidance == null) return "PVG IDLE";
            try
            {
                string st = _fGuidStatus?.GetValue(_guidance)?.ToString() ?? "IDLE";
                double vgo = _fGuidVgo != null ? (double)_fGuidVgo.GetValue(_guidance) : 0.0;
                double tgo = _fGuidTgo != null ? (double)_fGuidTgo.GetValue(_guidance) : 0.0;
                if (vgo > 1.0) return $"{st} · Vgo {vgo:0}m/s · {tgo:0}s";
                return "PVG · " + st;
            }
            catch { return "PVG"; }
        }

        // --- Classic Auto-Turn Computed Properties ---
        public double AutoTurnStartAltKm => ReadPropDouble(_pSetAutoTurnStartAlt, _ascentSettings) / 1000.0;
        public double AutoTurnStartVelMs => ReadPropDouble(_pSetAutoTurnStartVel, _ascentSettings);
        public double AutoTurnEndAltKm   => ReadPropDouble(_pSetAutoTurnEndAlt, _ascentSettings) / 1000.0;

        public bool Autostage
        {
            get
            {
                EnsureBound();
                if (_ascentSettings == null || _pSetAutostage == null) return false;
                try { return (bool)_pSetAutostage.GetValue(_ascentSettings); } catch { return false; }
            }
            set
            {
                EnsureBound();
                if (_ascentSettings == null || _pSetAutostage == null) return;
                try { _pSetAutostage.SetValue(_ascentSettings, value); } catch { }
            }
        }

        public bool Autowarp
        {
            get { EnsureBound(); return _node != null && _fNodeAutowarp != null && (bool)_fNodeAutowarp.GetValue(_node); }
            set { EnsureBound(); if (_node != null && _fNodeAutowarp != null) _fNodeAutowarp.SetValue(_node, value); }
        }

        public bool RssKeepThrottle
        {
            get { EnsureBound(); return _mjSettings != null && _fModRssMode != null && (bool)_fModRssMode.GetValue(_mjSettings); }
            set { EnsureBound(); if (_mjSettings != null && _fModRssMode != null) _fModRssMode.SetValue(_mjSettings, value); }
        }

        public string UllageLeadText
        {
            get { EnsureBound(); return GetEditableText(_guidance, _fGuidUllage); }
            set { EnsureBound(); SetEditableText(_guidance, _fGuidUllage, value); }
        }

        // --- Soft-Optional MechJebClassicApGuard Bridge (compiled delegates, 0 B/frame) ---
        public bool IsApGuardInstalled
        {
            get
            {
                ResolveOnce();
                return _apGuardInstalled;
            }
        }

        public bool ApGuardEnabled
        {
            get { ResolveOnce(); return _getApGuardEnabled != null && _getApGuardEnabled(); }
            set { ResolveOnce(); _setApGuardEnabled?.Invoke(value); }
        }

        public bool ApGuardAutoTarget
        {
            get { ResolveOnce(); return _getApGuardAutoTarget != null && _getApGuardAutoTarget(); }
            set { ResolveOnce(); _setApGuardAutoTarget?.Invoke(value); }
        }

        public double ApGuardManualTarget
        {
            get { ResolveOnce(); return _getApGuardManualTarget != null ? _getApGuardManualTarget() : 40.0; }
            set { ResolveOnce(); _setApGuardManualTarget?.Invoke(value); }
        }

        public double ApGuardMaxPitch
        {
            get { ResolveOnce(); return _getApGuardMaxPitch != null ? _getApGuardMaxPitch() : 35.0; }
            set { ResolveOnce(); _setApGuardMaxPitch?.Invoke(value); }
        }

        public bool TryGetApGuardTelemetry(
            out bool isActive,
            out bool isArmed,
            out double pitchLiftDeg,
            out double pitchFloorDeg,
            out double signedTimeToAp,
            out double targetTimeToAp)
        {
            ResolveOnce();
            if (_getApGuardTelemetry != null)
            {
                object ap = GetActiveAutopilot();
                if (ap != null)
                {
                    return _getApGuardTelemetry(
                        ap,
                        out isActive,
                        out isArmed,
                        out pitchLiftDeg,
                        out pitchFloorDeg,
                        out signedTimeToAp,
                        out targetTimeToAp);
                }
            }

            isActive = false;
            isArmed = false;
            pitchLiftDeg = 0.0;
            pitchFloorDeg = 0.0;
            signedTimeToAp = 0.0;
            targetTimeToAp = 0.0;
            return false;
        }

        private void BindApGuardApi(Type tApi)
        {
            try
            {
                const BindingFlags pubStat = BindingFlags.Public | BindingFlags.Static;
                PropertyInfo pEn = tApi.GetProperty("Enabled", pubStat);
                PropertyInfo pAuto = tApi.GetProperty("AutoTarget", pubStat);
                PropertyInfo pMan = tApi.GetProperty("ManualTargetSeconds", pubStat);
                PropertyInfo pMax = tApi.GetProperty("MaxPitchDeg", pubStat);
                MethodInfo mTel = tApi.GetMethod("GetTelemetry", pubStat);

                if (pEn == null || pAuto == null || pMan == null || pMax == null || mTel == null)
                {
                    return;
                }

                _getApGuardEnabled = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), pEn.GetGetMethod());
                _setApGuardEnabled = (Action<bool>)Delegate.CreateDelegate(typeof(Action<bool>), pEn.GetSetMethod());
                _getApGuardAutoTarget = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), pAuto.GetGetMethod());
                _setApGuardAutoTarget = (Action<bool>)Delegate.CreateDelegate(typeof(Action<bool>), pAuto.GetSetMethod());
                _getApGuardManualTarget = (Func<double>)Delegate.CreateDelegate(typeof(Func<double>), pMan.GetGetMethod());
                _setApGuardManualTarget = (Action<double>)Delegate.CreateDelegate(typeof(Action<double>), pMan.GetSetMethod());
                _getApGuardMaxPitch = (Func<double>)Delegate.CreateDelegate(typeof(Func<double>), pMax.GetGetMethod());
                _setApGuardMaxPitch = (Action<double>)Delegate.CreateDelegate(typeof(Action<double>), pMax.GetSetMethod());
                _getApGuardTelemetry = (ApGuardTelemetryDelegate)Delegate.CreateDelegate(typeof(ApGuardTelemetryDelegate), mTel);
                _apGuardInstalled = true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] MechJebClassicApGuard bridge bind warning: " + ex.Message);
            }
        }

        // --- Generic Cached Accessors over AscentSettings / Thrust / Staging ---
        public bool GetSettingBool(string name) => GetBool(_ascentSettings, _setFields, name);
        public void SetSettingBool(string name, bool v) => SetBool(_ascentSettings, _setFields, name, v);
        public float GetSettingFloat(string name) => GetFloat(_ascentSettings, _setFields, name);
        public void SetSettingFloat(string name, float v) => SetFloat(_ascentSettings, _setFields, name, v);
        public double GetSettingDouble(string name) => GetEditableDouble(_ascentSettings, _setFields, name);
        public void SetSettingDouble(string name, double v) => SetEditableDouble(_ascentSettings, _setFields, name, v);
        public string GetSettingText(string name) => GetEditableText(_ascentSettings, _setFields, name);
        public void SetSettingText(string name, string t) => SetEditableText(_ascentSettings, _setFields, name, t);

        public bool GetThrustBool(string name) => GetBool(_thrust, _thrFields, name);
        public void SetThrustBool(string name, bool v) => SetBool(_thrust, _thrFields, name, v);
        public string GetThrustText(string name) => GetEditableText(_thrust, _thrFields, name);
        public void SetThrustText(string name, string t) => SetEditableText(_thrust, _thrFields, name, t);

        public bool GetStagingBool(string name) => GetBool(_staging, _stgFields, name);
        public void SetStagingBool(string name, bool v) => SetBool(_staging, _stgFields, name, v);
        public string GetStagingText(string name) => GetEditableText(_staging, _stgFields, name);
        public void SetStagingText(string name, string t) => SetEditableText(_staging, _stgFields, name, t);

        private double ReadPropDouble(PropertyInfo p, object target)
        {
            EnsureBound();
            if (target == null || p == null) return 0.0;
            try { return (double)p.GetValue(target); } catch { return 0.0; }
        }

        private bool GetBool(object target, Dictionary<string, FieldInfo> map, string name)
        {
            EnsureBound();
            if (target == null || !map.TryGetValue(name, out FieldInfo f)) return false;
            try { return (bool)f.GetValue(target); } catch { return false; }
        }

        private void SetBool(object target, Dictionary<string, FieldInfo> map, string name, bool v)
        {
            EnsureBound();
            if (target == null || !map.TryGetValue(name, out FieldInfo f)) return;
            try { f.SetValue(target, v); } catch { }
        }

        private float GetFloat(object target, Dictionary<string, FieldInfo> map, string name)
        {
            EnsureBound();
            if (target == null || !map.TryGetValue(name, out FieldInfo f)) return 0f;
            try { return (float)f.GetValue(target); } catch { return 0f; }
        }

        private void SetFloat(object target, Dictionary<string, FieldInfo> map, string name, float v)
        {
            EnsureBound();
            if (target == null || !map.TryGetValue(name, out FieldInfo f)) return;
            try { f.SetValue(target, v); } catch { }
        }

        private double GetEditableDouble(object target, Dictionary<string, FieldInfo> map, string name)
        {
            EnsureBound();
            if (target == null || !map.TryGetValue(name, out FieldInfo f)) return 0.0;
            try
            {
                object ed = f.GetValue(target);
                if (ed == null) return 0.0;
                if (_pEdDoubleVal != null && _pEdDoubleVal.DeclaringType.IsInstanceOfType(ed))
                    return (double)_pEdDoubleVal.GetValue(ed);
                if (_pEdIntVal != null && _pEdIntVal.DeclaringType.IsInstanceOfType(ed))
                    return (int)_pEdIntVal.GetValue(ed);
            }
            catch { }
            return 0.0;
        }

        private void SetEditableDouble(object target, Dictionary<string, FieldInfo> map, string name, double val)
        {
            EnsureBound();
            if (target == null || !map.TryGetValue(name, out FieldInfo f)) return;
            try
            {
                object ed = f.GetValue(target);
                if (ed == null) return;
                if (_pEdDoubleVal != null && _pEdDoubleVal.DeclaringType.IsInstanceOfType(ed))
                    _pEdDoubleVal.SetValue(ed, val);
                else if (_pEdIntVal != null && _pEdIntVal.DeclaringType.IsInstanceOfType(ed))
                    _pEdIntVal.SetValue(ed, (int)Math.Round(val));
            }
            catch { }
        }

        private string GetEditableText(object target, Dictionary<string, FieldInfo> map, string name)
        {
            EnsureBound();
            if (target == null || !map.TryGetValue(name, out FieldInfo f)) return string.Empty;
            return GetEditableText(target, f);
        }

        private string GetEditableText(object target, FieldInfo f)
        {
            if (target == null || f == null) return string.Empty;
            try
            {
                object ed = f.GetValue(target);
                if (ed == null) return string.Empty;
                if (_pEdDoubleText != null && _pEdDoubleText.DeclaringType.IsInstanceOfType(ed))
                    return (_pEdDoubleText.GetValue(ed) as string) ?? string.Empty;
                if (_pEdIntText != null && _pEdIntText.DeclaringType.IsInstanceOfType(ed))
                    return (_pEdIntText.GetValue(ed) as string) ?? string.Empty;
                if (_pEdIntListText != null && _pEdIntListText.DeclaringType.IsInstanceOfType(ed))
                    return (_pEdIntListText.GetValue(ed) as string) ?? string.Empty;
            }
            catch { }
            return string.Empty;
        }

        private void SetEditableText(object target, Dictionary<string, FieldInfo> map, string name, string txt)
        {
            EnsureBound();
            if (target == null || !map.TryGetValue(name, out FieldInfo f)) return;
            SetEditableText(target, f, txt);
        }

        private void SetEditableText(object target, FieldInfo f, string txt)
        {
            if (target == null || f == null) return;
            try
            {
                object ed = f.GetValue(target);
                if (ed == null) return;
                if (_pEdDoubleText != null && _pEdDoubleText.DeclaringType.IsInstanceOfType(ed))
                    _pEdDoubleText.SetValue(ed, txt);
                else if (_pEdIntText != null && _pEdIntText.DeclaringType.IsInstanceOfType(ed))
                    _pEdIntText.SetValue(ed, txt);
                else if (_pEdIntListText != null && _pEdIntListText.DeclaringType.IsInstanceOfType(ed))
                    _pEdIntListText.SetValue(ed, txt);
            }
            catch { }
        }
    }
}
