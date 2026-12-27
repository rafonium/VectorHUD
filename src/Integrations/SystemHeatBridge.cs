using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using VectorHUD.Rendering;

namespace VectorHUD.Integrations
{
    public struct HeatLoopSnapshot
    {
        public int Id;
        public float Temperature;
        public float NominalTemperature;
        public float NetFlux;
        public Color LoopColor;
        public int Severity; // 0=ok, 1=warn, 2=overheat
    }

    /// <summary>
    /// Soft-optional cached-reflection adapter over SystemHeat.dll v0.9.1 (SystemHeatVessel.Simulator.HeatLoops)
    /// + radiator & reactor quick controls (0 ms on vessels without SystemHeat loops).
    /// </summary>
    public sealed class SystemHeatBridge
    {
        public bool IsSystemHeatInstalled { get; private set; }
        public bool HasLoops => _loops.Count > 0;
        public bool HasRadiators => _radiators.Count > 0;
        public bool HasReactors => _reactors.Count > 0;
        public bool RadiatorsActive { get; private set; }
        public bool ReactorsActive { get; private set; }
        public bool HasOverheat { get; private set; }
        public float MaxLoopTemp { get; private set; }
        public float MaxNetFlux { get; private set; }
        public IReadOnlyList<HeatLoopSnapshot> Loops => _loops;

        private Type _tShVessel;
        private Type _tShSettings;
        private PropertyInfo _pSim;
        private PropertyInfo _pHeatLoops;
        private PropertyInfo _pLoopId, _pLoopTemp, _pLoopNom, _pLoopFlux;
        private MethodInfo _mGetLoopColor;

        private Vessel _boundVessel;
        private object _shVesselMod;
        private readonly List<HeatLoopSnapshot> _loops = new List<HeatLoopSnapshot>(8);
        private readonly List<PartModule> _radiators = new List<PartModule>();
        private readonly List<PartModule> _reactors = new List<PartModule>();

        public SystemHeatBridge()
        {
            ResolveTypesOnce();
        }

        private void ResolveTypesOnce()
        {
            try
            {
                Assembly shAsm = null;
                foreach (var la in AssemblyLoader.loadedAssemblies)
                {
                    if (la.assembly != null && la.assembly.GetName().Name == "SystemHeat")
                    {
                        shAsm = la.assembly;
                        break;
                    }
                }
                if (shAsm == null) return;

                _tShVessel = shAsm.GetType("SystemHeat.SystemHeatVessel");
                _tShSettings = shAsm.GetType("SystemHeat.SystemHeatSettings");
                Type tSim = shAsm.GetType("SystemHeat.SystemHeatSimulator");
                Type tLoop = shAsm.GetType("SystemHeat.HeatLoop");

                if (_tShVessel == null || tSim == null || tLoop == null) return;

                _pSim = _tShVessel.GetProperty("Simulator", BindingFlags.Public | BindingFlags.Instance);
                _pHeatLoops = tSim.GetProperty("HeatLoops", BindingFlags.Public | BindingFlags.Instance);
                _pLoopId = tLoop.GetProperty("ID", BindingFlags.Public | BindingFlags.Instance);
                _pLoopTemp = tLoop.GetProperty("Temperature", BindingFlags.Public | BindingFlags.Instance);
                _pLoopNom = tLoop.GetProperty("NominalTemperature", BindingFlags.Public | BindingFlags.Instance);
                _pLoopFlux = tLoop.GetProperty("NetFlux", BindingFlags.Public | BindingFlags.Instance);
                _mGetLoopColor = _tShSettings?.GetMethod("GetLoopColor", BindingFlags.Public | BindingFlags.Static);

                IsSystemHeatInstalled = _pSim != null && _pHeatLoops != null;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] SystemHeatBridge init warning: " + ex.Message);
            }
        }

        public void BindVessel(Vessel vessel)
        {
            _boundVessel = vessel;
            _shVesselMod = null;
            _loops.Clear();
            _radiators.Clear();
            _reactors.Clear();
            HasOverheat = false;
            MaxLoopTemp = 0f;
            MaxNetFlux = 0f;

            if (vessel == null) return;

            try
            {
                if (IsSystemHeatInstalled && vessel.vesselModules != null)
                {
                    for (int i = 0; i < vessel.vesselModules.Count; i++)
                    {
                        var vm = vessel.vesselModules[i];
                        if (vm != null && _tShVessel.IsInstanceOfType(vm))
                        {
                            _shVesselMod = vm;
                            break;
                        }
                    }
                }

                // Scan radiators & reactors ONCE per vessel change (never per frame!)
                if (vessel.Parts != null)
                {
                    for (int i = 0; i < vessel.Parts.Count; i++)
                    {
                        Part p = vessel.Parts[i];
                        if (p == null || p.Modules == null) continue;
                        for (int j = 0; j < p.Modules.Count; j++)
                        {
                            PartModule pm = p.Modules[j];
                            if (pm == null) continue;
                            string tn = pm.GetType().Name;
                            if (tn == "ModuleSystemHeatRadiator" || tn == "ModuleActiveRadiator")
                                _radiators.Add(pm);
                            else if (tn.IndexOf("FissionReactor", StringComparison.OrdinalIgnoreCase) >= 0
                                  || tn.IndexOf("FusionReactor", StringComparison.OrdinalIgnoreCase) >= 0)
                                _reactors.Add(pm);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] SystemHeatBridge.BindVessel warning: " + ex.Message);
            }
        }

        public void Poll()
        {
            _loops.Clear();
            HasOverheat = false;
            MaxLoopTemp = 0f;
            MaxNetFlux = 0f;

            if (_shVesselMod != null && _pSim != null && _pHeatLoops != null)
            {
                try
                {
                    object sim = _pSim.GetValue(_shVesselMod);
                    if (sim != null && _pHeatLoops.GetValue(sim) is IList rawLoops)
                    {
                        for (int i = 0; i < rawLoops.Count; i++)
                        {
                            object lp = rawLoops[i];
                            if (lp == null) continue;
                            int id = (int)_pLoopId.GetValue(lp);
                            float temp = (float)_pLoopTemp.GetValue(lp);
                            float nom = (float)_pLoopNom.GetValue(lp);
                            float flux = (float)_pLoopFlux.GetValue(lp);

                            int sev = flux > 1f ? 2 : (temp > nom + 5f ? 1 : 0);
                            if (sev == 2) HasOverheat = true;
                            if (temp > MaxLoopTemp) MaxLoopTemp = temp;
                            if (i == 0 || flux > MaxNetFlux) MaxNetFlux = flux;

                            Color col = VectorResources.Accent;
                            if (_mGetLoopColor != null)
                            {
                                try { col = (Color)_mGetLoopColor.Invoke(null, new object[] { id }); } catch { }
                            }

                            _loops.Add(new HeatLoopSnapshot
                            {
                                Id = id,
                                Temperature = temp,
                                NominalTemperature = nom,
                                NetFlux = flux,
                                LoopColor = col,
                                Severity = sev
                            });
                        }

                        // Priority sort: overheating loops always float to the top!
                        _loops.Sort((a, b) =>
                        {
                            int c = b.Severity.CompareTo(a.Severity);
                            return c != 0 ? c : a.Id.CompareTo(b.Id);
                        });
                    }
                }
                catch { /* safe skip during transitions */ }
            }

            // Poll radiator & reactor active flags cleanly
            bool anyRadOn = false;
            for (int i = 0; i < _radiators.Count; i++)
            {
                if (_radiators[i] is ModuleActiveRadiator ar && ar.IsCooling) { anyRadOn = true; break; }
            }
            RadiatorsActive = anyRadOn;

            bool anyRxOn = false;
            for (int i = 0; i < _reactors.Count; i++)
            {
                var r = _reactors[i];
                if (r == null) continue;
                var f = r.GetType().GetField("Enabled", BindingFlags.Public | BindingFlags.Instance);
                if (f != null && f.FieldType == typeof(bool) && (bool)f.GetValue(r)) { anyRxOn = true; break; }
            }
            ReactorsActive = anyRxOn;
        }

        public void ToggleRadiators()
        {
            bool targetOn = !RadiatorsActive;
            for (int i = 0; i < _radiators.Count; i++)
            {
                PartModule pm = _radiators[i];
                if (pm == null) continue;
                try
                {
                    if (pm is ModuleActiveRadiator ar)
                    {
                        if (targetOn) ar.Activate(); else ar.Shutdown();
                    }
                    var dep = pm.part?.FindModuleImplementing<ModuleDeployableRadiator>();
                    if (dep != null)
                    {
                        if (targetOn) dep.Extend(); else dep.Retract();
                    }
                }
                catch { }
            }
            RadiatorsActive = targetOn;
        }

        public void ToggleReactors()
        {
            bool targetOn = !ReactorsActive;
            for (int i = 0; i < _reactors.Count; i++)
            {
                PartModule r = _reactors[i];
                if (r == null) continue;
                try
                {
                    string method = targetOn ? "EnableReactor" : "DisableReactor";
                    MethodInfo m = r.GetType().GetMethod(method, BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
                    if (m != null) m.Invoke(r, null);
                    else
                    {
                        string evt = targetOn ? "StartReactor" : "StopReactor";
                        r.Events[evt]?.Invoke();
                    }
                }
                catch { }
            }
            ReactorsActive = targetOn;
        }
    }
}
