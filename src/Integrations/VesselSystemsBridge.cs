using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace VectorHUD.Integrations
{
    /// <summary>
    /// Zero-hard-dependency, 0 B/frame steady-state GC Spacecraft Systems & Consumables bridge powering
    /// the EICAS-style ResourcesWidget and 1-click Systems Shortcut commands:
    /// - Power: DynamicBatteryStorage VesselElectricalData (prod/cons/net) + fallback EC delta + TTE/CHG timers.
    /// - Active Propulsion: auto-pairs active-stage engine propellants (LFO, LH2/OX, CH4/OX, LH2, XE, SF...) + RCS.
    /// - CryoTanks & SystemHeatBoiloff: detects ModuleCryoTank & ModuleSystemHeatCryoTank boiloff + cooling toggle.
    /// - TAC Life Support (ThunderAerospace): reads Tac.VesselInfo (Food/Water/O2 depletion timers + CO2/Waste/WasteW fill).
    /// - Hardware Toggles: Deployable Solar Panels (with live flowRate), Antennas, Fuel Cells, Cryo Cooling.
    /// - Thermal / TPS: Max skin temp/ratio + Ablator heatshield fraction.
    /// </summary>
    public sealed class VesselSystemsBridge
    {
        // Power (EC)
        public double EcAmt { get; private set; }
        public double EcMax { get; private set; }
        public float EcFrac { get; private set; }
        public double EcProd { get; private set; }
        public double EcCons { get; private set; }
        public double EcNet { get; private set; }
        public double EcTteSec { get; private set; } // Time to empty (>0 when draining)
        public double EcTtfSec { get; private set; } // Time to full (>0 when charging)
        public bool HasDbsData { get; private set; }

        // Active Engine Propulsion Pair
        public bool HasMainProp { get; private set; }
        public string MainPropLabel { get; private set; } = "PROP";
        public float MainPropFrac { get; private set; }
        public double MainPropAmt { get; private set; }
        public bool MainPropUnbalanced { get; private set; }
        public bool HasJetEngine { get; private set; }

        // RCS
        public bool HasRcs { get; private set; }
        public int RcsResId { get; private set; }
        public string RcsLabel { get; private set; } = "RCS";
        public double RcsAmt { get; private set; }
        public double RcsMax { get; private set; }
        public float RcsFrac { get; private set; }

        // CryoTanks / SystemHeatBoiloff
        public bool HasCryo => _cryos.Count > 0;
        public bool CryoCoolingOn { get; private set; }
        public bool CryoBoiloffActive { get; private set; }
        public double CryoCoolingEcCost { get; private set; }
        public double CryoCoolingHeatKw { get; private set; }

        // TAC Life Support
        public bool HasLifeSupport { get; private set; }
        public int CrewCount { get; private set; }
        public double FoodAmt { get; private set; }
        public double FoodMax { get; private set; }
        public double FoodSec { get; private set; }
        public double WaterAmt { get; private set; }
        public double WaterMax { get; private set; }
        public double WaterSec { get; private set; }
        public double O2Amt { get; private set; }
        public double O2Max { get; private set; }
        public double O2Sec { get; private set; }
        public float Co2Frac { get; private set; }
        public float WasteFrac { get; private set; }
        public float WasteWFrac { get; private set; }
        public double LsMinSec { get; private set; }
        public float LsMinFrac { get; private set; }
        public string LsBottleneckTag { get; private set; } = "OK";
        public bool LsWasteFull { get; private set; }
        public int LsSeverity { get; private set; } // 0=ok, 1=warn (<1d or waste>90%), 2=crit (<3h)

        // Thermal / TPS
        public double MaxSkinTemp { get; private set; }
        public double MaxSkinRatio { get; private set; }
        public bool HasAblator { get; private set; }
        public double AblatorAmt { get; private set; }
        public double AblatorMax { get; private set; }
        public float AblatorFrac { get; private set; }
        public bool IsThermalReentry { get; private set; }

        // Hardware Toggles
        public bool HasSolars => _solars.Count > 0;
        public bool SolarsExtended { get; private set; }
        public double SolarOutputEcSec { get; private set; }
        public bool HasAntennas => _antennas.Count > 0;
        public bool AntennasExtended { get; private set; }
        public bool HasFuelCells => _fuelCells.Count > 0;
        public bool FuelCellsActive { get; private set; }

        // Cached vessel hardware lists (populated ONLY in BindVessel)
        private Vessel _boundVessel;
        private Guid _boundId;
        private int _boundPartCount = -1;
        private int _lastStageIdx = -1;

        private readonly List<ModuleDeployableSolarPanel> _solars = new List<ModuleDeployableSolarPanel>(8);
        private readonly List<ModuleDeployableAntenna> _antennas = new List<ModuleDeployableAntenna>(4);
        private readonly List<ModuleResourceConverter> _fuelCells = new List<ModuleResourceConverter>(4);
        private readonly List<PartModule> _cryos = new List<PartModule>(8);
        private readonly List<ModuleEngines> _engines = new List<ModuleEngines>(12);

        private int _propIdA, _propIdB;
        private int _idFood, _idWater, _idO2, _idCo2, _idWaste, _idWasteW, _idAblator, _idMono;
        private bool _resIdsResolved;

        // EC delta fallback state
        private double _lastEcAmt = -1.0;
        private double _lastEcUt = -1.0;
        private double _ecRateSmooth;

        // Soft-optional reflection handles (resolved once per session)
        private bool _typesResolved;
        // DBS
        private Type _tDbsVdm;
        private PropertyInfo _pDbsReady, _pDbsElec, _pDbsProd, _pDbsCons;
        private object _dbsVdmObj;
        // CryoTanks + SystemHeatCryoTank
        private FieldInfo _fCryoAllowed, _fCryoEnabled, _fCryoBoil, _fCryoEcCost;
        private FieldInfo _fShCryoAllowed, _fShCryoEnabled, _fShCryoBoil, _fShCryoHeatCost;
        private MethodInfo _mCryoEnable, _mCryoDisable, _mShCryoEnable, _mShCryoDisable;
        // TAC-LS
        private Type _tTacMain;
        private FieldInfo _fTacInst;
        private PropertyInfo _pTacSettings, _pTacKnownVessels;
        private MethodInfo _mKnownTryGet;
        private FieldInfo _fViNumCrew, _fViFood, _fViMaxFood, _fViWater, _fViMaxWater, _fViO2, _fViMaxO2;
        private FieldInfo _fViEstFood, _fViEstWater, _fViEstO2, _fViCo2, _fViWaste, _fViWasteW;
        private bool _tacAvailable;

        private readonly object[] _tryGetArgs = new object[2];

        public VesselSystemsBridge()
        {
            ResolveTypesOnce();
        }

        private void ResolveResourceIdsOnce()
        {
            if (_resIdsResolved || PartResourceLibrary.Instance == null) return;
            _resIdsResolved = true;
            _idFood    = GetResId("Food");
            _idWater   = GetResId("Water");
            _idO2      = GetResId("Oxygen");
            _idCo2     = GetResId("CarbonDioxide");
            _idWaste   = GetResId("Waste");
            _idWasteW  = GetResId("WasteWater");
            _idAblator = GetResId("Ablator");
            _idMono    = GetResId("MonoPropellant");
        }

        private static int GetResId(string name)
        {
            var def = PartResourceLibrary.Instance?.GetDefinition(name);
            return def != null ? def.id : 0;
        }

        private void ResolveTypesOnce()
        {
            if (_typesResolved) return;
            _typesResolved = true;
            try
            {
                const BindingFlags pubInst = BindingFlags.Public | BindingFlags.Instance;
                const BindingFlags pubStat = BindingFlags.Public | BindingFlags.Static;

                foreach (var la in AssemblyLoader.loadedAssemblies)
                {
                    if (la.assembly == null) continue;
                    string n = la.assembly.GetName().Name;
                    if (n == "DynamicBatteryStorage")
                    {
                        _tDbsVdm = la.assembly.GetType("DynamicBatteryStorage.VesselDataManager");
                        Type tVd = la.assembly.GetType("DynamicBatteryStorage.VesselData");
                        if (_tDbsVdm != null && tVd != null)
                        {
                            _pDbsReady = _tDbsVdm.GetProperty("Ready", pubInst);
                            _pDbsElec = _tDbsVdm.GetProperty("ElectricalData", pubInst);
                            _pDbsProd = tVd.GetProperty("CurrentProduction", pubInst);
                            _pDbsCons = tVd.GetProperty("CurrentConsumption", pubInst);
                        }
                    }
                    else if (n == "SimpleBoiloff")
                    {
                        Type t = la.assembly.GetType("SimpleBoiloff.ModuleCryoTank");
                        if (t != null)
                        {
                            _fCryoAllowed = t.GetField("CoolingAllowed", pubInst);
                            _fCryoEnabled = t.GetField("CoolingEnabled", pubInst);
                            _fCryoBoil = t.GetField("BoiloffOccuring", pubInst);
                            _fCryoEcCost = t.GetField("currentCoolingCost", pubInst);
                            _mCryoEnable = t.GetMethod("Enable", pubInst, null, Type.EmptyTypes, null);
                            _mCryoDisable = t.GetMethod("Disable", pubInst, null, Type.EmptyTypes, null);
                        }
                    }
                    else if (n == "SystemHeat")
                    {
                        Type t = la.assembly.GetType("SystemHeat.ModuleSystemHeatCryoTank");
                        if (t != null)
                        {
                            _fShCryoAllowed = t.GetField("CoolingAllowed", pubInst);
                            _fShCryoEnabled = t.GetField("CoolingEnabled", pubInst);
                            _fShCryoBoil = t.GetField("BoiloffOccuring", pubInst);
                            _fShCryoHeatCost = t.GetField("currentCoolingHeatCost", pubInst);
                            _mShCryoEnable = t.GetMethod("Enable", pubInst, null, Type.EmptyTypes, null);
                            _mShCryoDisable = t.GetMethod("Disable", pubInst, null, Type.EmptyTypes, null);
                        }
                    }
                    else if (n == "TacLifeSupport")
                    {
                        _tTacMain = la.assembly.GetType("Tac.TacLifeSupport");
                        Type tSettings = la.assembly.GetType("Tac.TacGameSettings");
                        Type tVi = la.assembly.GetType("Tac.VesselInfo");
                        if (_tTacMain != null && tSettings != null && tVi != null)
                        {
                            _fTacInst = _tTacMain.GetField("Instance", pubStat);
                            _pTacSettings = _tTacMain.GetProperty("gameSettings", pubInst);
                            _pTacKnownVessels = tSettings.GetProperty("knownVessels", pubInst);
                            if (_pTacKnownVessels != null)
                                _mKnownTryGet = _pTacKnownVessels.PropertyType.GetMethod("TryGetValue", pubInst);

                            _fViNumCrew = tVi.GetField("numCrew", pubInst);
                            _fViFood = tVi.GetField("remainingFood", pubInst);
                            _fViMaxFood = tVi.GetField("maxFood", pubInst);
                            _fViWater = tVi.GetField("remainingWater", pubInst);
                            _fViMaxWater = tVi.GetField("maxWater", pubInst);
                            _fViO2 = tVi.GetField("remainingOxygen", pubInst);
                            _fViMaxO2 = tVi.GetField("maxOxygen", pubInst);
                            _fViEstFood = tVi.GetField("estimatedTimeFoodDepleted", pubInst);
                            _fViEstWater = tVi.GetField("estimatedTimeWaterDepleted", pubInst);
                            _fViEstO2 = tVi.GetField("estimatedTimeOxygenDepleted", pubInst);
                            _fViCo2 = tVi.GetField("remainingCO2", pubInst);
                            _fViWaste = tVi.GetField("remainingWaste", pubInst);
                            _fViWasteW = tVi.GetField("remainingWasteWater", pubInst);

                            _tacAvailable = _fTacInst != null && _pTacSettings != null && _pTacKnownVessels != null && _mKnownTryGet != null;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] VesselSystemsBridge resolve warning: " + ex.Message);
            }
        }

        public void BindVessel(Vessel v)
        {
            ResolveResourceIdsOnce();
            _boundVessel = v;
            _boundId = v != null ? v.id : Guid.Empty;
            _boundPartCount = v?.Parts != null ? v.Parts.Count : -1;
            _lastStageIdx = v != null ? v.currentStage : -1;
            _lastEcAmt = -1.0;
            _lastEcUt = -1.0;
            _ecRateSmooth = 0.0;

            _solars.Clear();
            _antennas.Clear();
            _fuelCells.Clear();
            _cryos.Clear();
            _engines.Clear();
            _dbsVdmObj = null;

            HasRcs = false;
            RcsResId = _idMono;
            RcsLabel = "RCS";
            HasAblator = false;
            HasJetEngine = false;

            if (v == null || v.Parts == null) return;

            if (_tDbsVdm != null && v.vesselModules != null)
            {
                for (int i = 0; i < v.vesselModules.Count; i++)
                {
                    var vm = v.vesselModules[i];
                    if (vm != null && _tDbsVdm.IsInstanceOfType(vm)) { _dbsVdmObj = vm; break; }
                }
            }

            int rcsPropCandidate = 0;
            for (int i = 0; i < v.Parts.Count; i++)
            {
                Part p = v.Parts[i];
                if (p == null) continue;

                if (_idAblator != 0 && p.Resources != null && p.Resources.Get(_idAblator) != null)
                    HasAblator = true;

                if (p.Modules == null) continue;
                for (int j = 0; j < p.Modules.Count; j++)
                {
                    PartModule pm = p.Modules[j];
                    if (pm == null) continue;

                    if (pm is ModuleDeployableSolarPanel sp)
                    {
                        _solars.Add(sp);
                    }
                    else if (pm is ModuleDeployableAntenna ant)
                    {
                        _antennas.Add(ant);
                    }
                    else if (pm is ModuleResourceConverter conv)
                    {
                        if (OutputsElectricCharge(conv))
                            _fuelCells.Add(conv);
                    }
                    else if (pm is ModuleEngines eng)
                    {
                        _engines.Add(eng);
                        if (!HasJetEngine && eng.propellants != null)
                        {
                            for (int k = 0; k < eng.propellants.Count; k++)
                            {
                                if (eng.propellants[k]?.name == "IntakeAir") { HasJetEngine = true; break; }
                            }
                        }
                    }
                    else if (pm is ModuleRCS rcs)
                    {
                        HasRcs = true;
                        if (rcsPropCandidate == 0 && rcs.propellants != null && rcs.propellants.Count > 0)
                        {
                            for (int k = 0; k < rcs.propellants.Count; k++)
                            {
                                var pr = rcs.propellants[k];
                                if (pr != null && pr.id != PartResourceLibrary.ElectricityHashcode)
                                {
                                    rcsPropCandidate = pr.id;
                                    break;
                                }
                            }
                        }
                    }
                    else
                    {
                        string tn = pm.GetType().Name;
                        if (tn == "ModuleCryoTank" || tn == "ModuleSystemHeatCryoTank")
                            _cryos.Add(pm);
                    }
                }
            }

            if (HasRcs)
            {
                RcsResId = rcsPropCandidate != 0 ? rcsPropCandidate : _idMono;
                var def = PartResourceLibrary.Instance?.GetDefinition(RcsResId);
                RcsLabel = def != null && def.name != "MonoPropellant" ? ShortCode(def.name) : "RCS";
            }

            ResolveActivePropellantPair(v);
        }

        private static bool OutputsElectricCharge(ModuleResourceConverter conv)
        {
            if (conv?.outputList == null) return false;
            for (int i = 0; i < conv.outputList.Count; i++)
            {
                if (conv.outputList[i].ResourceName == "ElectricCharge" && conv.outputList[i].Ratio > 0.001)
                    return true;
            }
            return false;
        }

        private void ResolveActivePropellantPair(Vessel v)
        {
            _propIdA = 0;
            _propIdB = 0;
            HasMainProp = false;
            MainPropLabel = "PROP";
            if (v == null || _engines.Count == 0) return;

            // Priority 1: currently ignited & operational engines
            ModuleEngines picked = null;
            for (int i = 0; i < _engines.Count; i++)
            {
                var e = _engines[i];
                if (e != null && e.EngineIgnited && !e.engineShutdown && e.isOperational)
                {
                    picked = e;
                    break;
                }
            }

            // Priority 2: highest-stage engine <= currentStage (next engine to fire)
            if (picked == null)
            {
                int bestStage = -1;
                for (int i = 0; i < _engines.Count; i++)
                {
                    var e = _engines[i];
                    if (e?.part == null) continue;
                    int stg = e.part.inverseStage;
                    if (stg <= v.currentStage && stg > bestStage)
                    {
                        bestStage = stg;
                        picked = e;
                    }
                }
            }

            // Priority 3: any engine on vessel
            if (picked == null)
            {
                for (int i = 0; i < _engines.Count; i++)
                    if (_engines[i] != null) { picked = _engines[i]; break; }
            }

            if (picked?.propellants == null) return;

            string nameA = null, nameB = null;
            for (int k = 0; k < picked.propellants.Count; k++)
            {
                Propellant pr = picked.propellants[k];
                if (pr == null || pr.ignoreForIsp || pr.id == PartResourceLibrary.ElectricityHashcode || pr.name == "IntakeAir")
                    continue;
                if (_propIdA == 0) { _propIdA = pr.id; nameA = pr.name; }
                else if (_propIdB == 0 && pr.id != _propIdA) { _propIdB = pr.id; nameB = pr.name; break; }
            }

            if (_propIdA == 0) return;
            HasMainProp = true;

            if (_propIdB != 0)
            {
                if ((nameA == "LiquidFuel" && nameB == "Oxidizer") || (nameB == "LiquidFuel" && nameA == "Oxidizer"))
                    MainPropLabel = "LFO";
                else if ((nameA == "LqdHydrogen" && nameB == "Oxidizer") || (nameB == "LqdHydrogen" && nameA == "Oxidizer"))
                    MainPropLabel = "LH2/OX";
                else if ((nameA == "LqdMethane" && nameB == "Oxidizer") || (nameB == "LqdMethane" && nameA == "Oxidizer"))
                    MainPropLabel = "CH4/OX";
                else if ((nameA == "Kerosene" && nameB == "LqdOxygen") || (nameB == "Kerosene" && nameA == "LqdOxygen"))
                    MainPropLabel = "RP1/OX";
                else
                    MainPropLabel = ShortCode(nameA) + "/" + ShortCode(nameB);
            }
            else
            {
                MainPropLabel = ShortCode(nameA);
            }
        }

        public void Poll(Vessel v)
        {
            if (v == null || v.Parts == null) return;
            ResolveResourceIdsOnce();

            int pCount = v.Parts.Count;
            if (v.id != _boundId || pCount != _boundPartCount)
                BindVessel(v);
            else if (v.currentStage != _lastStageIdx)
            {
                _lastStageIdx = v.currentStage;
                ResolveActivePropellantPair(v);
            }

            PollPower(v);
            PollPropulsionAndRcs(v);
            PollCryoTanks();
            PollLifeSupport(v);
            PollThermalAndHardware(v);
        }

        private void PollPower(Vessel v)
        {
            v.GetConnectedResourceTotals(PartResourceLibrary.ElectricityHashcode, out double amt, out double max);
            EcAmt = amt;
            EcMax = max;
            EcFrac = max > 1e-5 ? Mathf.Clamp01((float)(amt / max)) : 0f;

            bool gotDbs = false;
            if (_dbsVdmObj != null && _pDbsReady != null && _pDbsElec != null)
            {
                try
                {
                    if ((bool)_pDbsReady.GetValue(_dbsVdmObj))
                    {
                        object ed = _pDbsElec.GetValue(_dbsVdmObj);
                        if (ed != null)
                        {
                            double prod = (double)_pDbsProd.GetValue(ed);
                            double cons = (double)_pDbsCons.GetValue(ed); // negative
                            EcProd = prod;
                            EcCons = cons;
                            EcNet = prod + cons;
                            gotDbs = true;
                        }
                    }
                }
                catch { }
            }

            HasDbsData = gotDbs;
            double ut = Planetarium.GetUniversalTime();
            if (!gotDbs)
            {
                if (_lastEcUt > 0.0 && ut > _lastEcUt + 0.05)
                {
                    double raw = (amt - _lastEcAmt) / (ut - _lastEcUt);
                    _ecRateSmooth = Math.Abs(_ecRateSmooth) < 1e-6 ? raw : (_ecRateSmooth * 0.65 + raw * 0.35);
                }
                EcNet = _ecRateSmooth;
                EcProd = EcNet > 0.0 ? EcNet : 0.0;
                EcCons = EcNet < 0.0 ? EcNet : 0.0;
            }
            _lastEcAmt = amt;
            _lastEcUt = ut;

            if (EcNet < -0.02 && amt > 0.01)
            {
                EcTteSec = amt / (-EcNet);
                EcTtfSec = 0.0;
            }
            else if (EcNet > 0.02 && max > amt + 0.5)
            {
                EcTteSec = 0.0;
                EcTtfSec = (max - amt) / EcNet;
            }
            else
            {
                EcTteSec = 0.0;
                EcTtfSec = 0.0;
            }
        }

        private void PollPropulsionAndRcs(Vessel v)
        {
            if (HasMainProp && _propIdA != 0)
            {
                v.GetConnectedResourceTotals(_propIdA, out double aA, out double mA);
                float fA = mA > 1e-5 ? Mathf.Clamp01((float)(aA / mA)) : 0f;
                if (_propIdB != 0)
                {
                    v.GetConnectedResourceTotals(_propIdB, out double aB, out double mB);
                    float fB = mB > 1e-5 ? Mathf.Clamp01((float)(aB / mB)) : 0f;
                    MainPropFrac = Mathf.Min(fA, fB);
                    MainPropAmt = aA + aB;
                    MainPropUnbalanced = Math.Abs(fA - fB) > 0.12f && (mA > 1.0 && mB > 1.0);
                }
                else
                {
                    MainPropFrac = fA;
                    MainPropAmt = aA;
                    MainPropUnbalanced = false;
                }
            }
            else
            {
                MainPropFrac = 0f;
                MainPropAmt = 0.0;
                MainPropUnbalanced = false;
            }

            if (HasRcs && RcsResId != 0)
            {
                v.GetConnectedResourceTotals(RcsResId, out double rA, out double rM);
                RcsAmt = rA;
                RcsMax = rM;
                RcsFrac = rM > 1e-5 ? Mathf.Clamp01((float)(rA / rM)) : 0f;
            }
            else
            {
                RcsAmt = RcsMax = 0.0;
                RcsFrac = 0f;
            }
        }

        private void PollCryoTanks()
        {
            bool anyCoolOn = false;
            bool anyBoil = false;
            double ecCost = 0.0;
            double heatKw = 0.0;

            for (int i = 0; i < _cryos.Count; i++)
            {
                PartModule pm = _cryos[i];
                if (pm == null) continue;
                try
                {
                    bool isSh = pm.GetType().Name == "ModuleSystemHeatCryoTank";
                    FieldInfo fEn = isSh ? _fShCryoEnabled : _fCryoEnabled;
                    FieldInfo fBoil = isSh ? _fShCryoBoil : _fCryoBoil;
                    if (fEn != null && (bool)fEn.GetValue(pm)) anyCoolOn = true;
                    if (fBoil != null && (bool)fBoil.GetValue(pm)) anyBoil = true;
                    if (isSh && _fShCryoHeatCost != null) heatKw += (double)_fShCryoHeatCost.GetValue(pm);
                    else if (!isSh && _fCryoEcCost != null) ecCost += (double)_fCryoEcCost.GetValue(pm);
                }
                catch { }
            }

            CryoCoolingOn = anyCoolOn;
            CryoBoiloffActive = anyBoil;
            CryoCoolingEcCost = ecCost;
            CryoCoolingHeatKw = heatKw;
        }

        private void PollLifeSupport(Vessel v)
        {
            CrewCount = v.GetCrewCount();
            if (CrewCount <= 0 || (_idFood == 0 && _idWater == 0 && _idO2 == 0))
            {
                HasLifeSupport = false;
                LsSeverity = 0;
                LsWasteFull = false;
                return;
            }

            // Read actual connected totals on vessel
            double fA = 0, fM = 0, wA = 0, wM = 0, oA = 0, oM = 0;
            if (_idFood != 0) v.GetConnectedResourceTotals(_idFood, out fA, out fM);
            if (_idWater != 0) v.GetConnectedResourceTotals(_idWater, out wA, out wM);
            if (_idO2 != 0) v.GetConnectedResourceTotals(_idO2, out oA, out oM);

            if (fM <= 1e-4 && wM <= 1e-4 && oM <= 1e-4)
            {
                HasLifeSupport = false;
                LsSeverity = 0;
                LsWasteFull = false;
                return;
            }

            HasLifeSupport = true;
            FoodAmt = fA; FoodMax = fM;
            WaterAmt = wA; WaterMax = wM;
            O2Amt = oA; O2Max = oM;

            double cA = 0, cM = 0, wsA = 0, wsM = 0, wwA = 0, wwM = 0;
            if (_idCo2 != 0) v.GetConnectedResourceTotals(_idCo2, out cA, out cM);
            if (_idWaste != 0) v.GetConnectedResourceTotals(_idWaste, out wsA, out wsM);
            if (_idWasteW != 0) v.GetConnectedResourceTotals(_idWasteW, out wwA, out wwM);

            Co2Frac = cM > 1e-4 ? Mathf.Clamp01((float)(cA / cM)) : 0f;
            WasteFrac = wsM > 1e-4 ? Mathf.Clamp01((float)(wsA / wsM)) : 0f;
            WasteWFrac = wwM > 1e-4 ? Mathf.Clamp01((float)(wwA / wwM)) : 0f;
            LsWasteFull = (cM > 1e-4 && Co2Frac > 0.90f) || (wsM > 1e-4 && WasteFrac > 0.90f) || (wwM > 1e-4 && WasteWFrac > 0.90f);

            // Try reading TAC-LS's own estimated depletion times (accounts for recyclers & custom rates!)
            bool gotTacEst = false;
            if (_tacAvailable)
            {
                try
                {
                    object inst = _fTacInst.GetValue(null);
                    object gs = inst != null ? _pTacSettings.GetValue(inst) : null;
                    object known = gs != null ? _pTacKnownVessels.GetValue(gs) : null;
                    if (known != null)
                    {
                        _tryGetArgs[0] = v.id;
                        _tryGetArgs[1] = null;
                        if ((bool)_mKnownTryGet.Invoke(known, _tryGetArgs) && _tryGetArgs[1] != null)
                        {
                            object vi = _tryGetArgs[1];
                            double ef = (double)_fViEstFood.GetValue(vi);
                            double ew = (double)_fViEstWater.GetValue(vi);
                            double eo = (double)_fViEstO2.GetValue(vi);
                            if (ef > 0.0 || ew > 0.0 || eo > 0.0)
                            {
                                FoodSec = Math.Max(0.0, ef);
                                WaterSec = Math.Max(0.0, ew);
                                O2Sec = Math.Max(0.0, eo);
                                gotTacEst = true;
                            }
                        }
                    }
                }
                catch { }
            }

            if (!gotTacEst)
            {
                // Standard TAC-LS per-Kerbal consumption rates fallback
                double n = Math.Max(1, CrewCount);
                FoodSec  = fA / (n * 1.6927083333e-5);
                WaterSec = wA / (n * 1.1188078704e-5);
                O2Sec    = oA / (n * 0.001713537562385);
            }

            // Pick shortest consumable bottleneck
            double minSec = double.MaxValue;
            string tag = "OK";
            float minFrac = 1f;

            if (fM > 1e-4 && FoodSec < minSec)  { minSec = FoodSec;  tag = "FOOD"; minFrac = Mathf.Clamp01((float)(fA / fM)); }
            if (wM > 1e-4 && WaterSec < minSec) { minSec = WaterSec; tag = "H2O";  minFrac = Mathf.Clamp01((float)(wA / wM)); }
            if (oM > 1e-4 && O2Sec < minSec)    { minSec = O2Sec;    tag = "O2";   minFrac = Mathf.Clamp01((float)(oA / oM)); }

            LsMinSec = minSec < double.MaxValue * 0.5 ? minSec : 0.0;
            LsBottleneckTag = tag;
            LsMinFrac = minFrac;

            if (LsMinSec < 10800.0) LsSeverity = 2; // < 3 hours
            else if (LsMinSec < 86400.0 || LsWasteFull) LsSeverity = 1; // < 1 day or waste full
            else LsSeverity = 0;
        }

        private void PollThermalAndHardware(Vessel v)
        {
            double maxSkin = 0.0;
            double maxRatio = 0.0;
            for (int i = 0; i < v.Parts.Count; i++)
            {
                Part p = v.Parts[i];
                if (p == null) continue;
                if (p.skinTemperature > maxSkin) maxSkin = p.skinTemperature;
                if (p.skinMaxTemp > 10.0)
                {
                    double r = p.skinTemperature / p.skinMaxTemp;
                    if (r > maxRatio) maxRatio = r;
                }
            }
            MaxSkinTemp = maxSkin;
            MaxSkinRatio = maxRatio;

            if (HasAblator && _idAblator != 0)
            {
                v.GetConnectedResourceTotals(_idAblator, out double abA, out double abM);
                AblatorAmt = abA;
                AblatorMax = abM;
                AblatorFrac = abM > 1e-4 ? Mathf.Clamp01((float)(abA / abM)) : 0f;
            }
            else
            {
                AblatorAmt = AblatorMax = 0.0;
                AblatorFrac = 0f;
            }

            bool inAtmo = v.mainBody != null && v.mainBody.atmosphere && v.altitude < v.mainBody.atmosphereDepth;
            IsThermalReentry = (inAtmo && (maxSkin > 550.0 || maxRatio > 0.35 || (HasAblator && v.mach > 2.5)))
                            || maxRatio > 0.55;

            // Solar panels
            bool anySolarExt = false;
            double solarFlow = 0.0;
            for (int i = 0; i < _solars.Count; i++)
            {
                var sp = _solars[i];
                if (sp == null) continue;
                if (sp.deployState == ModuleDeployablePart.DeployState.EXTENDED ||
                    sp.deployState == ModuleDeployablePart.DeployState.EXTENDING ||
                    !sp.isTracking && sp.deployState == ModuleDeployablePart.DeployState.EXTENDED)
                    anySolarExt = true;
                solarFlow += sp.flowRate;
            }
            SolarsExtended = anySolarExt;
            SolarOutputEcSec = solarFlow;

            // Antennas
            bool anyAntExt = false;
            for (int i = 0; i < _antennas.Count; i++)
            {
                var ant = _antennas[i];
                if (ant == null) continue;
                if (ant.deployState == ModuleDeployablePart.DeployState.EXTENDED ||
                    ant.deployState == ModuleDeployablePart.DeployState.EXTENDING)
                {
                    anyAntExt = true;
                    break;
                }
            }
            AntennasExtended = anyAntExt;

            // Fuel Cells
            bool anyCellOn = false;
            for (int i = 0; i < _fuelCells.Count; i++)
            {
                var fc = _fuelCells[i];
                if (fc != null && fc.IsActivated) { anyCellOn = true; break; }
            }
            FuelCellsActive = anyCellOn;
        }

        // ==================== 1-Click Hardware Toggles ====================
        public void ToggleSolars()
        {
            bool targetExt = !SolarsExtended;
            for (int i = 0; i < _solars.Count; i++)
            {
                var sp = _solars[i];
                if (sp == null) continue;
                try
                {
                    if (targetExt) sp.Extend();
                    else if (sp.retractable) sp.Retract();
                }
                catch { }
            }
            SolarsExtended = targetExt;
        }

        public void ToggleAntennas()
        {
            bool targetExt = !AntennasExtended;
            for (int i = 0; i < _antennas.Count; i++)
            {
                var ant = _antennas[i];
                if (ant == null) continue;
                try
                {
                    if (targetExt) ant.Extend();
                    else if (ant.retractable) ant.Retract();
                }
                catch { }
            }
            AntennasExtended = targetExt;
        }

        public void ToggleFuelCells()
        {
            bool targetOn = !FuelCellsActive;
            for (int i = 0; i < _fuelCells.Count; i++)
            {
                var fc = _fuelCells[i];
                if (fc == null) continue;
                try
                {
                    if (targetOn) fc.StartResourceConverter();
                    else fc.StopResourceConverter();
                }
                catch { }
            }
            FuelCellsActive = targetOn;
        }

        public void ToggleCryoCooling()
        {
            bool targetOn = !CryoCoolingOn;
            for (int i = 0; i < _cryos.Count; i++)
            {
                PartModule pm = _cryos[i];
                if (pm == null) continue;
                try
                {
                    bool isSh = pm.GetType().Name == "ModuleSystemHeatCryoTank";
                    FieldInfo fAllow = isSh ? _fShCryoAllowed : _fCryoAllowed;
                    if (fAllow != null && !(bool)fAllow.GetValue(pm)) continue;
                    MethodInfo m = targetOn
                        ? (isSh ? _mShCryoEnable : _mCryoEnable)
                        : (isSh ? _mShCryoDisable : _mCryoDisable);
                    if (m != null) m.Invoke(pm, null);
                    else
                    {
                        FieldInfo fEn = isSh ? _fShCryoEnabled : _fCryoEnabled;
                        fEn?.SetValue(pm, targetOn);
                    }
                }
                catch { }
            }
            CryoCoolingOn = targetOn;
        }

        public static string ShortCode(string name)
        {
            if (string.IsNullOrEmpty(name)) return "RES";
            switch (name)
            {
                case "ElectricCharge": return "EC";
                case "LiquidFuel": return "LF";
                case "Oxidizer": return "OX";
                case "MonoPropellant": return "MONO";
                case "SolidFuel": return "SF";
                case "XenonGas": return "XE";
                case "ArgonGas": return "AR";
                case "Lithium": return "LI";
                case "LqdHydrogen": return "LH2";
                case "LqdMethane": return "CH4";
                case "LqdOxygen": return "LOX";
                case "LqdDeuterium": return "D2";
                case "LqdHe3": return "HE3";
                case "Antimatter": return "AM";
                case "FissionPellets": return "FPEL";
                case "FusionPellets": return "FUS";
                case "Kerosene": return "RP1";
                case "Ablator": return "ABL";
                case "EnrichedUranium": return "U235";
                case "DepletedFuel": return "DEP";
                case "Food": return "FOOD";
                case "Water": return "H2O";
                case "Oxygen": return "O2";
                case "CarbonDioxide": return "CO2";
                case "Waste": return "WST";
                case "WasteWater": return "WH2O";
                case "Ore": return "ORE";
                case "IntakeAir": return "AIR";
                default: return name.Length <= 4 ? name.ToUpperInvariant() : name.Substring(0, 4).ToUpperInvariant();
            }
        }
    }
}
