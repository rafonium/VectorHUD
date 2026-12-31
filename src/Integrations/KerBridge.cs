using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using VectorHUD.Core;
using VectorHUD.Rendering;

namespace VectorHUD.Integrations
{
    public sealed class TelemetryFieldDef
    {
        public string Id;
        public string Category; // orb, srf, vsl, thm, rdv, bdy
        public string ShortLabel;
        public string DisplayName;
        public bool RequiresKer;
    }

    public struct TelemetrySample
    {
        public Color ValueColor;
        public bool HasValue;
    }

    /// <summary>
    /// Soft-optional cached-reflection Translation Layer over KerbalEngineer.dll (v1.1.9.5) + Stock KSP APIs.
    /// Requests updates ONLY for KER static processors whose readouts are actively pinned by the user.
    /// </summary>
    public sealed class KerBridge
    {
        public bool IsKerInstalled { get; private set; }

        public static readonly TelemetryFieldDef[] Catalog = new[]
        {
            // ORB
            new TelemetryFieldDef { Id = "ap",      Category = "orb", ShortLabel = "AP",     DisplayName = "Apoapsis",          RequiresKer = false },
            new TelemetryFieldDef { Id = "tap",     Category = "orb", ShortLabel = "T-AP",   DisplayName = "Time to Ap",        RequiresKer = false },
            new TelemetryFieldDef { Id = "pe",      Category = "orb", ShortLabel = "PE",     DisplayName = "Periapsis",         RequiresKer = false },
            new TelemetryFieldDef { Id = "tpe",     Category = "orb", ShortLabel = "T-PE",   DisplayName = "Time to Pe",        RequiresKer = false },
            new TelemetryFieldDef { Id = "inc",     Category = "orb", ShortLabel = "INC",    DisplayName = "Inclination",       RequiresKer = false },
            new TelemetryFieldDef { Id = "ecc",     Category = "orb", ShortLabel = "ECC",    DisplayName = "Eccentricity",      RequiresKer = false },
            new TelemetryFieldDef { Id = "per",     Category = "orb", ShortLabel = "PER",    DisplayName = "Orbital Period",    RequiresKer = false },
            new TelemetryFieldDef { Id = "sma",     Category = "orb", ShortLabel = "SMA",    DisplayName = "Semi-Major Axis",   RequiresKer = false },
            new TelemetryFieldDef { Id = "lan",     Category = "orb", ShortLabel = "LAN",    DisplayName = "Long. Asc. Node",   RequiresKer = false },
            new TelemetryFieldDef { Id = "argpe",   Category = "orb", ShortLabel = "ARG",    DisplayName = "Arg. of Periapsis", RequiresKer = false },
            new TelemetryFieldDef { Id = "fbstart", Category = "orb", ShortLabel = "BURN T-", DisplayName = "Finite Burn Start", RequiresKer = false },
            new TelemetryFieldDef { Id = "fbgloss", Category = "orb", ShortLabel = "G-LOSS", DisplayName = "Finite Grav Loss",  RequiresKer = false },

            // SRF
            new TelemetryFieldDef { Id = "mach",    Category = "srf", ShortLabel = "MACH",   DisplayName = "Mach Number",       RequiresKer = false },
            new TelemetryFieldDef { Id = "dynq",    Category = "srf", ShortLabel = "Q",      DisplayName = "Dynamic Pressure",  RequiresKer = false },
            new TelemetryFieldDef { Id = "ias",     Category = "srf", ShortLabel = "IAS",    DisplayName = "Indicated Airspd",  RequiresKer = false },
            new TelemetryFieldDef { Id = "eas",     Category = "srf", ShortLabel = "EAS",    DisplayName = "Equiv. Airspeed",   RequiresKer = false },
            new TelemetryFieldDef { Id = "atmeff",  Category = "srf", ShortLabel = "A-EFF",  DisplayName = "Atmo Efficiency",   RequiresKer = true  },
            new TelemetryFieldDef { Id = "hspd",    Category = "srf", ShortLabel = "H-SPD",  DisplayName = "Horizontal Speed",  RequiresKer = false },
            new TelemetryFieldDef { Id = "terr",    Category = "srf", ShortLabel = "TERR",   DisplayName = "Terrain Elev.",     RequiresKer = false },
            new TelemetryFieldDef { Id = "impt",    Category = "srf", ShortLabel = "IMP T",  DisplayName = "Impact Time",       RequiresKer = false },
            new TelemetryFieldDef { Id = "trjdist", Category = "srf", ShortLabel = "T-ERR",  DisplayName = "Target Distance",   RequiresKer = false },
            new TelemetryFieldDef { Id = "trjmaxg", Category = "srf", ShortLabel = "MAX G",  DisplayName = "Predicted Peak G",  RequiresKer = false },
            new TelemetryFieldDef { Id = "trjvimp", Category = "srf", ShortLabel = "IMP V",  DisplayName = "Impact Speed",      RequiresKer = false },
            new TelemetryFieldDef { Id = "biome",   Category = "srf", ShortLabel = "BIOME",  DisplayName = "Current Biome",     RequiresKer = false },

            // VSL
            new TelemetryFieldDef { Id = "aoa",     Category = "vsl", ShortLabel = "AoA",    DisplayName = "Angle of Attack",   RequiresKer = false },
            new TelemetryFieldDef { Id = "slip",    Category = "vsl", ShortLabel = "SLIP",   DisplayName = "Sideslip Angle",    RequiresKer = false },
            new TelemetryFieldDef { Id = "farld",   Category = "vsl", ShortLabel = "L/D",    DisplayName = "FAR Lift/Drag",     RequiresKer = false },
            new TelemetryFieldDef { Id = "farcl",   Category = "vsl", ShortLabel = "CL",     DisplayName = "FAR Lift Coeff",    RequiresKer = false },
            new TelemetryFieldDef { Id = "farcd",   Category = "vsl", ShortLabel = "CD",     DisplayName = "FAR Drag Coeff",    RequiresKer = false },
            new TelemetryFieldDef { Id = "stall",   Category = "vsl", ShortLabel = "STALL",  DisplayName = "FAR Stall %",       RequiresKer = false },
            new TelemetryFieldDef { Id = "bcoef",   Category = "vsl", ShortLabel = "B-COEF", DisplayName = "Ballistic Coeff",   RequiresKer = false },
            new TelemetryFieldDef { Id = "tvel",    Category = "vsl", ShortLabel = "V-TRM",  DisplayName = "Terminal Velocity", RequiresKer = false },
            new TelemetryFieldDef { Id = "mass",    Category = "vsl", ShortLabel = "MASS",   DisplayName = "Vessel Mass",       RequiresKer = false },
            new TelemetryFieldDef { Id = "twr",     Category = "vsl", ShortLabel = "TWR",    DisplayName = "Stage TWR",         RequiresKer = false },
            new TelemetryFieldDef { Id = "ec",      Category = "vsl", ShortLabel = "EC",     DisplayName = "Electric Charge",   RequiresKer = false },

            // THM (KER ThermalProcessor + SystemHeat)
            new TelemetryFieldDef { Id = "critpct", Category = "thm", ShortLabel = "HEAT%",  DisplayName = "Critical Heat %",   RequiresKer = true  },
            new TelemetryFieldDef { Id = "hotskin", Category = "thm", ShortLabel = "SKIN",   DisplayName = "Hottest Skin Temp", RequiresKer = true  },
            new TelemetryFieldDef { Id = "hotcore", Category = "thm", ShortLabel = "CORE",   DisplayName = "Hottest Core Temp", RequiresKer = true  },
            new TelemetryFieldDef { Id = "cflux",   Category = "thm", ShortLabel = "CONV",   DisplayName = "Convection Flux",   RequiresKer = true  },
            new TelemetryFieldDef { Id = "shmaxk",  Category = "thm", ShortLabel = "SH MAX", DisplayName = "Loop Max Temp",     RequiresKer = false },
            new TelemetryFieldDef { Id = "shflux",  Category = "thm", ShortLabel = "SH FLX", DisplayName = "Loop Net Flux",     RequiresKer = false },

            // RDV
            new TelemetryFieldDef { Id = "relinc",  Category = "rdv", ShortLabel = "R-INC",  DisplayName = "Rel. Inclination",  RequiresKer = true  },
            new TelemetryFieldDef { Id = "csep",    Category = "rdv", ShortLabel = "CA SEP", DisplayName = "Closest Approach",  RequiresKer = true  },
            new TelemetryFieldDef { Id = "tca",     Category = "rdv", ShortLabel = "T-CA",   DisplayName = "Time to Closest",   RequiresKer = true  },
            new TelemetryFieldDef { Id = "phase",   Category = "rdv", ShortLabel = "PHASE",  DisplayName = "Phase Angle",       RequiresKer = true  },
            new TelemetryFieldDef { Id = "arrpe",   Category = "rdv", ShortLabel = "ARR PE", DisplayName = "Arrival Periapsis", RequiresKer = false },
            new TelemetryFieldDef { Id = "arrcap",  Category = "rdv", ShortLabel = "CAP ΔV", DisplayName = "Arrival Capture ΔV", RequiresKer = false },

            // BDY
            new TelemetryFieldDef { Id = "grav",    Category = "bdy", ShortLabel = "GRAV",   DisplayName = "Surface Gravity",   RequiresKer = false },
            new TelemetryFieldDef { Id = "minorb",  Category = "bdy", ShortLabel = "MIN-O",  DisplayName = "Min Safe Orbit",    RequiresKer = false }
        };

        private static readonly Dictionary<string, TelemetryFieldDef> _byId = new Dictionary<string, TelemetryFieldDef>(StringComparer.OrdinalIgnoreCase);

        // Cached static methods/properties in KerbalEngineer.dll
        private MethodInfo _mThmReq, _mRdvReq, _mImpReq, _mAtmReq, _mAttReq;
        private PropertyInfo _pThmCritPct, _pThmHotSkin, _pThmHotCore, _pThmConvFlux;
        private PropertyInfo _pRdvRelInc, _pRdvSep, _pRdvTca, _pRdvPhase;
        private PropertyInfo _pImpTime;
        private PropertyInfo _pAtmEff;
        private PropertyInfo _pAttAoa, _pAttSlip;

        private SystemHeatBridge _shBridge;
        private FarBridge _farBridge;
        private TrajectoriesBridge _trjBridge;
        private MoarConicsBridge _mcBridge;
        private VesselDeltaVProvider _dvProvider;

        static KerBridge()
        {
            for (int i = 0; i < Catalog.Length; i++)
                _byId[Catalog[i].Id] = Catalog[i];
        }

        public static TelemetryFieldDef GetDef(string id)
        {
            return _byId.TryGetValue(id ?? "", out var def) ? def : Catalog[0];
        }

        public KerBridge(SystemHeatBridge shBridge, FarBridge farBridge = null, TrajectoriesBridge trjBridge = null, MoarConicsBridge mcBridge = null, VesselDeltaVProvider dvProvider = null)
        {
            _shBridge = shBridge;
            _farBridge = farBridge;
            _trjBridge = trjBridge;
            _mcBridge = mcBridge;
            _dvProvider = dvProvider;
            ResolveKerOnce();
        }

        private void ResolveKerOnce()
        {
            try
            {
                Assembly kerAsm = null;
                foreach (var la in AssemblyLoader.loadedAssemblies)
                {
                    if (la.assembly != null && la.assembly.GetName().Name == "KerbalEngineer")
                    {
                        kerAsm = la.assembly;
                        break;
                    }
                }
                if (kerAsm == null) return;

                Type tThm = kerAsm.GetType("KerbalEngineer.Flight.Readouts.Thermal.ThermalProcessor");
                if (tThm != null)
                {
                    _mThmReq = tThm.GetMethod("RequestUpdate", BindingFlags.Public | BindingFlags.Static);
                    _pThmCritPct = tThm.GetProperty("CriticalTemperaturePercentage", BindingFlags.Public | BindingFlags.Static);
                    _pThmHotSkin = tThm.GetProperty("HottestSkinTemperature", BindingFlags.Public | BindingFlags.Static);
                    _pThmHotCore = tThm.GetProperty("HottestTemperature", BindingFlags.Public | BindingFlags.Static);
                    _pThmConvFlux = tThm.GetProperty("ConvectionFlux", BindingFlags.Public | BindingFlags.Static);
                }

                Type tRdv = kerAsm.GetType("KerbalEngineer.Flight.Readouts.Rendezvous.RendezvousProcessor");
                if (tRdv != null)
                {
                    _mRdvReq = tRdv.GetMethod("RequestUpdate", BindingFlags.Public | BindingFlags.Static);
                    _pRdvRelInc = tRdv.GetProperty("RelativeInclination", BindingFlags.Public | BindingFlags.Static);
                    _pRdvSep = tRdv.GetProperty("SeparationAtClosestApproach", BindingFlags.Public | BindingFlags.Static);
                    _pRdvTca = tRdv.GetProperty("TimeTilClosestApproach", BindingFlags.Public | BindingFlags.Static);
                    _pRdvPhase = tRdv.GetProperty("PhaseAngle", BindingFlags.Public | BindingFlags.Static);
                }

                Type tImp = kerAsm.GetType("KerbalEngineer.Flight.Readouts.Surface.ImpactProcessor");
                if (tImp != null)
                {
                    _mImpReq = tImp.GetMethod("RequestUpdate", BindingFlags.Public | BindingFlags.Static);
                    _pImpTime = tImp.GetProperty("Time", BindingFlags.Public | BindingFlags.Static);
                }

                Type tAtm = kerAsm.GetType("KerbalEngineer.Flight.Readouts.Surface.AtmosphericProcessor");
                if (tAtm != null)
                {
                    _mAtmReq = tAtm.GetMethod("RequestUpdate", BindingFlags.Public | BindingFlags.Static);
                    _pAtmEff = tAtm.GetProperty("Efficiency", BindingFlags.Public | BindingFlags.Static);
                }

                Type tAtt = kerAsm.GetType("KerbalEngineer.Flight.Readouts.Vessel.AttitudeProcessor");
                if (tAtt != null)
                {
                    _mAttReq = tAtt.GetMethod("RequestUpdate", BindingFlags.Public | BindingFlags.Static);
                    _pAttAoa = tAtt.GetProperty("AngleOfAttack", BindingFlags.Public | BindingFlags.Static);
                    _pAttSlip = tAtt.GetProperty("AngleOfSideslip", BindingFlags.Public | BindingFlags.Static);
                }

                IsKerInstalled = tThm != null || tRdv != null;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] KerBridge init fallback (stock only): " + ex.Message);
                IsKerInstalled = false;
            }
        }

        /// <summary>
        /// Triggers KER lazy RequestUpdate ONLY for processor groups actively displayed in visible slots.
        /// </summary>
        public void RequestActiveProcessors(IList<string> primarySlots, IList<string> extSlots, bool extOpen)
        {
            if (!IsKerInstalled) return;
            bool needThm = false, needRdv = false, needImp = false, needAtm = false, needAtt = false;
            ScanNeeded(primarySlots, ref needThm, ref needRdv, ref needImp, ref needAtm, ref needAtt);
            if (extOpen) ScanNeeded(extSlots, ref needThm, ref needRdv, ref needImp, ref needAtm, ref needAtt);

            try
            {
                if (needThm) _mThmReq?.Invoke(null, null);
                if (needRdv) _mRdvReq?.Invoke(null, null);
                if (needImp) _mImpReq?.Invoke(null, null);
                if (needAtm) _mAtmReq?.Invoke(null, null);
                if (needAtt) _mAttReq?.Invoke(null, null);
            }
            catch { /* swallow occasional scene-transition nulls */ }
        }

        private static void ScanNeeded(IList<string> ids, ref bool thm, ref bool rdv, ref bool imp, ref bool atm, ref bool att)
        {
            if (ids == null) return;
            for (int i = 0; i < ids.Count; i++)
            {
                switch (ids[i])
                {
                    case "critpct": case "hotskin": case "hotcore": case "cflux": thm = true; break;
                    case "relinc": case "csep": case "tca": case "phase": rdv = true; break;
                    case "impt": imp = true; break;
                    case "atmeff": atm = true; break;
                    case "aoa": case "slip": att = true; break;
                }
            }
        }

        /// <summary>
        /// Formats the requested telemetry field into the provided ZeroAllocFormatter (0 B GC for numeric fields).
        /// </summary>
        public TelemetrySample FormatField(string id, Vessel v, Orbit obt, ZeroAllocFormatter fmt)
        {
            fmt.Clear();
            Color col = VectorResources.Fg;
            if (obt == null && v != null) obt = v.orbit;
            CelestialBody body = obt != null ? obt.referenceBody : (v != null ? v.mainBody : null);
            double atmoH = (body != null && body.atmosphere) ? body.atmosphereDepth : 0.0;

            switch (id)
            {
                case "ap":
                    if (obt == null) { fmt.Append("--"); break; }
                    fmt.FormatDistance(obt.ApA, false);
                    if (atmoH > 0.0 && obt.ApA < atmoH) col = VectorResources.Amber;
                    break;
                case "tap":
                    if (obt == null || obt.eccentricity >= 1.0) { fmt.Append("--"); break; }
                    fmt.FormatDurationCompact(obt.timeToAp);
                    break;
                case "pe":
                    if (obt == null) { fmt.Append("--"); break; }
                    fmt.FormatDistance(obt.PeA, false);
                    if (obt.PeA < 0.0) col = VectorResources.Danger;
                    else if (atmoH > 0.0 && obt.PeA < atmoH) col = VectorResources.Amber;
                    else col = VectorResources.Ok;
                    break;
                case "tpe":
                    if (obt == null) { fmt.Append("--"); break; }
                    fmt.FormatDurationCompact(obt.timeToPe);
                    break;
                case "inc":
                    if (obt == null) { fmt.Append("--"); break; }
                    fmt.AppendFixed(obt.inclination, 1); fmt.Append('°');
                    break;
                case "ecc":
                    if (obt == null) { fmt.Append("--"); break; }
                    fmt.AppendFixed(obt.eccentricity, obt.eccentricity < 0.01 ? 4 : 3);
                    break;
                case "per":
                    if (obt == null || obt.eccentricity >= 1.0) { fmt.Append("--"); break; }
                    fmt.FormatDurationCompact(obt.period);
                    break;
                case "sma":
                    if (obt == null) { fmt.Append("--"); break; }
                    fmt.FormatDistance(obt.semiMajorAxis, false);
                    break;
                case "lan":
                    if (obt == null) { fmt.Append("--"); break; }
                    fmt.AppendFixed(obt.LAN, 1); fmt.Append('°');
                    break;
                case "argpe":
                    if (obt == null) { fmt.Append("--"); break; }
                    fmt.AppendFixed(obt.argumentOfPeriapsis, 1); fmt.Append('°');
                    break;

                case "mach":
                    if (v == null) { fmt.Append("--"); break; }
                    fmt.AppendFixed(v.mach, 2);
                    if (v.mach >= 5.0) col = VectorResources.Amber;
                    break;
                case "dynq":
                    if (_farBridge != null && _farBridge.IsInstalled && _farBridge.HasValidData)
                    {
                        double fq = _farBridge.DynPresKPa;
                        fmt.AppendFixed(fq, 1); fmt.Append(" kPa");
                        if (fq >= 40.0) col = VectorResources.Danger;
                        else if (fq >= 25.0) col = VectorResources.Amber;
                    }
                    else if (v != null)
                    {
                        fmt.AppendFixed(v.dynamicPressurekPa, 1); fmt.Append(" kPa");
                        if (v.dynamicPressurekPa >= 40.0) col = VectorResources.Danger;
                        else if (v.dynamicPressurekPa >= 25.0) col = VectorResources.Amber;
                    }
                    else fmt.Append("--");
                    break;
                case "ias":
                    if (_farBridge == null || !_farBridge.IsInstalled || !_farBridge.HasValidData) { fmt.Append("--"); break; }
                    fmt.AppendFixed(_farBridge.IAS, 1, true); fmt.Append(" m/s");
                    break;
                case "eas":
                    if (_farBridge == null || !_farBridge.IsInstalled || !_farBridge.HasValidData) { fmt.Append("--"); break; }
                    fmt.AppendFixed(_farBridge.EAS, 1, true); fmt.Append(" m/s");
                    break;
                case "atmeff":
                    if (!TryReadKerDouble(_pAtmEff, out double eff)) { fmt.Append("--"); break; }
                    fmt.AppendFixed(eff * 100.0, 0); fmt.Append('%');
                    break;
                case "hspd":
                    if (v == null) { fmt.Append("--"); break; }
                    fmt.AppendFixed(v.horizontalSrfSpeed, 1, true); fmt.Append(" m/s");
                    break;
                case "terr":
                    if (v == null) { fmt.Append("--"); break; }
                    fmt.FormatDistance(v.terrainAltitude, false);
                    break;
                case "impt":
                    if (_trjBridge != null && _trjBridge.IsInstalled && _trjBridge.HasImpact)
                    {
                        fmt.FormatDurationCompact(_trjBridge.TimeTillImpact);
                        if (_trjBridge.TimeTillImpact < 60.0) col = VectorResources.Amber;
                    }
                    else if (TryReadKerDouble(_pImpTime, out double it) && it > 0.0)
                    {
                        fmt.FormatDurationCompact(it);
                        if (it < 60.0) col = VectorResources.Amber;
                    }
                    else fmt.Append("--");
                    break;
                case "trjdist":
                    if (_trjBridge == null || !_trjBridge.IsInstalled || !_trjBridge.HasTarget || !_trjBridge.HasImpact) { fmt.Append("--"); break; }
                    fmt.FormatDistance(_trjBridge.TargetDistMeters, false);
                    if (_trjBridge.TargetDistMeters < 1000.0) col = VectorResources.Ok;
                    else if (_trjBridge.TargetDistMeters < 10000.0) col = VectorResources.Amber;
                    break;
                case "trjmaxg":
                    if (_trjBridge == null || !_trjBridge.IsInstalled || !_trjBridge.HasImpact) { fmt.Append("--"); break; }
                    fmt.AppendFixed(_trjBridge.MaxGForce, 1); fmt.Append(" G");
                    if (_trjBridge.MaxGForce > 6f) col = VectorResources.Danger;
                    else if (_trjBridge.MaxGForce > 3.5f) col = VectorResources.Amber;
                    else col = VectorResources.Ok;
                    break;
                case "trjvimp":
                    if (_trjBridge == null || !_trjBridge.IsInstalled || !_trjBridge.HasImpact) { fmt.Append("--"); break; }
                    double vImp = Math.Sqrt(_trjBridge.ImpactVertSpd * _trjBridge.ImpactVertSpd + _trjBridge.ImpactHorizSpd * _trjBridge.ImpactHorizSpd);
                    fmt.AppendFixed(vImp, 1); fmt.Append(" m/s");
                    break;
                case "biome":
                    if (v == null || body == null) { fmt.Append("--"); break; }
                    fmt.Append(ScienceUtil.GetExperimentBiome(body, v.latitude, v.longitude));
                    break;

                case "aoa":
                    if (_farBridge != null && _farBridge.IsInstalled && _farBridge.HasValidData && _farBridge.DynPresKPa > 0.005)
                    {
                        double faoa = _farBridge.AoA;
                        fmt.AppendFixed(faoa, 1, false, true); fmt.Append('°');
                        col = Math.Abs(faoa) > 20.0 ? VectorResources.Danger : (Math.Abs(faoa) > 12.0 ? VectorResources.Amber : VectorResources.Ok);
                    }
                    else if (TryReadKerDouble(_pAttAoa, out double aoa))
                    {
                        fmt.AppendFixed(aoa, 1, false, true); fmt.Append('°');
                        col = Math.Abs(aoa) > 15.0 ? VectorResources.Amber : VectorResources.Ok;
                    }
                    else if (v != null && v.srfSpeed > 1.0)
                    {
                        double stockAoa = Vector3d.Angle(v.ReferenceTransform.up, v.srf_velocity.normalized);
                        fmt.AppendFixed(stockAoa, 1); fmt.Append('°');
                    }
                    else fmt.Append("--");
                    break;
                case "slip":
                    if (_farBridge != null && _farBridge.IsInstalled && _farBridge.HasValidData && _farBridge.DynPresKPa > 0.005)
                    {
                        double fsl = _farBridge.Sideslip;
                        fmt.AppendFixed(fsl, 1, false, true); fmt.Append('°');
                        if (Math.Abs(fsl) > 10.0) col = VectorResources.Amber;
                    }
                    else if (TryReadKerDouble(_pAttSlip, out double sl))
                    {
                        fmt.AppendFixed(sl, 1, false, true); fmt.Append('°');
                    }
                    else fmt.Append("--");
                    break;
                case "farld":
                    if (_farBridge == null || !_farBridge.IsInstalled || !_farBridge.HasValidData || _farBridge.DynPresKPa <= 0.005) { fmt.Append("--"); break; }
                    fmt.AppendFixed(_farBridge.LiftToDrag, 2);
                    break;
                case "farcl":
                    if (_farBridge == null || !_farBridge.IsInstalled || !_farBridge.HasValidData || _farBridge.DynPresKPa <= 0.005) { fmt.Append("--"); break; }
                    fmt.AppendFixed(_farBridge.Cl, 3);
                    break;
                case "farcd":
                    if (_farBridge == null || !_farBridge.IsInstalled || !_farBridge.HasValidData || _farBridge.DynPresKPa <= 0.005) { fmt.Append("--"); break; }
                    fmt.AppendFixed(_farBridge.Cd, 3);
                    break;
                case "stall":
                    if (_farBridge == null || !_farBridge.IsInstalled || !_farBridge.HasValidData) { fmt.Append("--"); break; }
                    double sp = _farBridge.StallFrac * 100.0;
                    fmt.AppendFixed(sp, 0); fmt.Append('%');
                    if (sp >= 50.0) col = VectorResources.Danger;
                    else if (sp >= 5.0) col = VectorResources.Amber;
                    else col = VectorResources.Ok;
                    break;
                case "bcoef":
                    if (_farBridge == null || !_farBridge.IsInstalled || !_farBridge.HasValidData || _farBridge.BallisticCoeff <= 0.01) { fmt.Append("--"); break; }
                    fmt.AppendFixed(_farBridge.BallisticCoeff, 0, true);
                    break;
                case "tvel":
                    if (_farBridge == null || !_farBridge.IsInstalled || !_farBridge.HasValidData || _farBridge.TermVel <= 0.01) { fmt.Append("--"); break; }
                    fmt.AppendFixed(_farBridge.TermVel, 1, true); fmt.Append(" m/s");
                    break;
                case "mass":
                    if (v == null) { fmt.Append("--"); break; }
                    fmt.AppendFixed(v.totalMass, 2); fmt.Append(" t");
                    break;
                case "twr":
                    if (v == null) { fmt.Append("--"); break; }
                    if (_dvProvider != null)
                    {
                        _dvProvider.Poll(v);
                        if (_dvProvider.ActiveStage.Valid)
                            fmt.AppendFixed(_dvProvider.ActiveStage.TWRActual, 2);
                        else
                            fmt.Append("--");
                        break;
                    }
                    if (v.VesselDeltaV == null || !v.VesselDeltaV.IsReady || v.VesselDeltaV.SimulationRunning || v.VesselDeltaV.OperatingStageInfo.Count == 0) { fmt.Append("--"); break; }
                    fmt.AppendFixed(v.VesselDeltaV.OperatingStageInfo[0].TWRActual, 2);
                    break;
                case "ec":
                    if (v == null) { fmt.Append("--"); break; }
                    v.GetConnectedResourceTotals(PartResourceLibrary.ElectricityHashcode, out double amt, out double max);
                    double pct = max > 0.01 ? (amt / max) * 100.0 : 0.0;
                    fmt.AppendFixed(pct, 0); fmt.Append('%');
                    if (pct < 15.0) col = VectorResources.Danger;
                    else if (pct < 35.0) col = VectorResources.Amber;
                    else col = VectorResources.Ok;
                    break;

                case "critpct":
                    if (!TryReadKerDouble(_pThmCritPct, out double hp)) { fmt.Append("--"); break; }
                    double hPct = hp * 100.0;
                    fmt.AppendFixed(hPct, 0); fmt.Append('%');
                    if (hPct >= 75.0) col = VectorResources.Danger;
                    else if (hPct >= 50.0) col = VectorResources.Amber;
                    break;
                case "hotskin":
                    if (!TryReadKerDouble(_pThmHotSkin, out double sk)) { fmt.Append("--"); break; }
                    fmt.AppendFixed(sk, 0, true); fmt.Append(" K");
                    if (sk >= 1800.0) col = VectorResources.Danger;
                    else if (sk >= 1100.0) col = VectorResources.Amber;
                    break;
                case "hotcore":
                    if (!TryReadKerDouble(_pThmHotCore, out double cr)) { fmt.Append("--"); break; }
                    fmt.AppendFixed(cr, 0, true); fmt.Append(" K");
                    break;
                case "cflux":
                    if (!TryReadKerDouble(_pThmConvFlux, out double cf)) { fmt.Append("--"); break; }
                    if (Math.Abs(cf) >= 1000.0) { fmt.AppendFixed(cf / 1000.0, 2); fmt.Append(" MW"); }
                    else { fmt.AppendFixed(cf, 1); fmt.Append(" kW"); }
                    break;
                case "shmaxk":
                    if (_shBridge == null || !_shBridge.HasLoops) { fmt.Append("--"); break; }
                    fmt.AppendFixed(_shBridge.MaxLoopTemp, 0, true); fmt.Append(" K");
                    if (_shBridge.HasOverheat) col = VectorResources.Danger;
                    break;
                case "shflux":
                    if (_shBridge == null || !_shBridge.HasLoops) { fmt.Append("--"); break; }
                    fmt.AppendFixed(_shBridge.MaxNetFlux, 0, false, true); fmt.Append(" kW");
                    col = _shBridge.MaxNetFlux > 0.5f ? VectorResources.Danger : VectorResources.Ok;
                    break;

                case "relinc":
                    if (!TryReadKerDouble(_pRdvRelInc, out double ri)) { fmt.Append("--"); break; }
                    fmt.AppendFixed(ri, 2); fmt.Append('°');
                    if (Math.Abs(ri) > 0.2) col = VectorResources.Amber;
                    break;
                case "csep":
                    if (!TryReadKerDouble(_pRdvSep, out double sep)) { fmt.Append("--"); break; }
                    fmt.FormatDistance(sep, false);
                    break;
                case "tca":
                    if (!TryReadKerDouble(_pRdvTca, out double tca)) { fmt.Append("--"); break; }
                    fmt.FormatDurationCompact(tca);
                    break;
                case "phase":
                    if (!TryReadKerDouble(_pRdvPhase, out double ph)) { fmt.Append("--"); break; }
                    fmt.AppendFixed(ph, 1); fmt.Append('°');
                    break;
                case "arrpe":
                    if (_mcBridge == null || !_mcBridge.IsInstalled) { fmt.Append("--"); break; }
                    _mcBridge.PollNode0(v, includeFiniteBurn: false);
                    if (!_mcBridge.Arrival0.Valid || !_mcBridge.Arrival0.HasEncounter) { fmt.Append("--"); break; }
                    fmt.FormatDistance(_mcBridge.Arrival0.PeAltitude, false);
                    col = _mcBridge.Arrival0.PeAltitude < 0.0 ? VectorResources.Danger : VectorResources.Accent;
                    break;
                case "arrcap":
                    if (_mcBridge == null || !_mcBridge.IsInstalled) { fmt.Append("--"); break; }
                    _mcBridge.PollNode0(v, includeFiniteBurn: false);
                    if (!_mcBridge.Arrival0.Valid || !_mcBridge.Arrival0.HasEncounter) { fmt.Append("--"); break; }
                    fmt.AppendFixed(_mcBridge.Arrival0.CaptureDvCircular, 0, true); fmt.Append(" m/s");
                    col = VectorResources.Amber;
                    break;
                case "fbstart":
                    if (_mcBridge == null || !_mcBridge.IsInstalled || v?.patchedConicSolver == null || v.patchedConicSolver.maneuverNodes.Count == 0) { fmt.Append("--"); break; }
                    _mcBridge.PollNode0(v, includeFiniteBurn: true);
                    if (!_mcBridge.TryGetBestBurnTiming(out _, out double fbPre)) { fmt.Append("--"); break; }
                    double startDt = v.patchedConicSolver.maneuverNodes[0].UT - fbPre - Planetarium.GetUniversalTime();
                    fmt.FormatDurationCompact(startDt, true);
                    col = startDt <= 10.0 ? VectorResources.Danger : (startDt <= 60.0 ? VectorResources.Amber : VectorResources.Fg);
                    break;
                case "fbgloss":
                    if (_mcBridge == null || !_mcBridge.IsInstalled) { fmt.Append("--"); break; }
                    _mcBridge.PollNode0(v, includeFiniteBurn: true);
                    if (!_mcBridge.Finite0.Valid) { fmt.Append("--"); break; }
                    fmt.AppendFixed(_mcBridge.Finite0.GravLossDv, 1); fmt.Append(" m/s");
                    if (_mcBridge.Finite0.ImpactWarning) col = VectorResources.Danger;
                    else if (_mcBridge.Finite0.GravLossDv >= 50.0) col = VectorResources.Amber;
                    break;

                case "grav":
                    if (body == null) { fmt.Append("--"); break; }
                    fmt.AppendFixed(body.GeeASL * 9.80665, 2); fmt.Append(" m/s²");
                    break;
                case "minorb":
                    if (body == null) { fmt.Append("--"); break; }
                    fmt.FormatDistance(body.atmosphere ? body.atmosphereDepth : body.Radius * 0.03, false);
                    break;
                default:
                    fmt.Append("--");
                    break;
            }

            return new TelemetrySample { ValueColor = col, HasValue = fmt.Length > 0 };
        }

        private bool TryReadKerDouble(PropertyInfo prop, out double val)
        {
            val = 0.0;
            if (!IsKerInstalled || prop == null) return false;
            try
            {
                object raw = prop.GetValue(null);
                if (raw is double d && !double.IsNaN(d) && !double.IsInfinity(d))
                {
                    val = d;
                    return true;
                }
            }
            catch { }
            return false;
        }
    }
}
