using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using KSP.UI.Screens;
using UnityEngine;
using VectorHUD.Integrations;

namespace VectorHUD.Core
{
    public enum DeltaVAtmoMode
    {
        Dynamic = 0,
        Vacuum = 1,
        SeaLevel = 2
    }

    public enum DeltaVSourceKind
    {
        None = 0,
        MechJeb = 1,
        Ker = 2,
        Stock = 3,
        Analytical = 4
    }

    public struct StageDeltaVData
    {
        public bool Valid;
        public int Stage;
        public double DeltaVActual;
        public double DeltaVVac;
        public double DeltaVASL;
        public double TWRActual;
        public double TWRVac;
        public double TWRASL;
        public double BurnTime;
        public double StartMass;
        public double ThrustActual;
        public double ThrustVac;
        public double IspVac;

        public double GetDv(DeltaVAtmoMode mode)
        {
            return mode == DeltaVAtmoMode.Vacuum ? DeltaVVac
                : (mode == DeltaVAtmoMode.SeaLevel ? DeltaVASL : DeltaVActual);
        }

        public double GetTwr(DeltaVAtmoMode mode)
        {
            return mode == DeltaVAtmoMode.Vacuum ? TWRVac
                : (mode == DeltaVAtmoMode.SeaLevel ? TWRASL : TWRActual);
        }
    }

    /// <summary>
    /// High-performance, zero-GC shared Delta-V / TWR / Burn-Time provider for ManeuverWidget, StagingWidget,
    /// and KerBridge:
    /// 1. 4-tier authoritative waterfall:
    ///    - Tier 1: MechJeb2 MechJebModuleStageStats (background-threaded atomic FuelFlowSimulation, compiled zero-boxing reader)
    ///    - Tier 2: Kerbal Engineer Redux SimulationProcessor (background-threaded atomic Stage[], compiled zero-boxing reader)
    ///    - Tier 3: Stock Vessel.VesselDeltaV strictly gated by (IsReady && !SimulationRunning) so mid-coroutine 0-flashes never leak
    ///    - Tier 4: Lightweight analytical active-engine Tsiolkovsky safety net (runs ONLY if all simulators return 0 while active engines have fuel)
    /// 2. Adaptive event-driven cadence (~5 Hz while burning/in-atmo/settling, ~0.5 Hz coasting in vacuum -> near 0.000 ms/frame).
    /// 3. Transient zero-drop hold (1.8 s glitch guard) + coasting anti-flicker hysteresis so numbers NEVER jump when not burning.
    /// </summary>
    public sealed class VesselDeltaVProvider
    {
        public const int MaxStages = 64;
        private const double G0 = 9.80665;

        private readonly MechJebBridge _mj;

        // Preallocated flat stage tables (0 B GC, O(1) stage lookup)
        private readonly StageDeltaVData[] _stages = new StageDeltaVData[MaxStages];
        private readonly StageDeltaVData[] _scratch = new StageDeltaVData[MaxStages];
        private readonly double[] _aslIspRatio = new double[MaxStages];
        private readonly double[] _vacIspRatio = new double[MaxStages];
        private readonly double[] _wVacScratch = new double[MaxStages];
        private readonly double[] _wAslScratch = new double[MaxStages];
        private readonly double[] _wCurScratch = new double[MaxStages];

        // Analytical fallback scratch buffers (0 B GC)
        private readonly List<ModuleEngines> _engScratch = new List<ModuleEngines>(16);
        private readonly int[] _propIdScratch = new int[16];

        // Published totals & active stage selection
        public DeltaVSourceKind ActiveSource { get; private set; } = DeltaVSourceKind.None;
        public double TotalDvActual { get; private set; }
        public double TotalDvVac { get; private set; }
        public double TotalDvASL { get; private set; }
        public int ActiveStageIndex { get; private set; } = -1;
        public StageDeltaVData ActiveStage { get; private set; }
        public bool HasValidData { get; private set; }

        // Vessel & stability state tracking
        private Guid _vesselId;
        private int _lastPartCount = -1;
        private int _lastCurrentStage = -1;
        private int _lastStageCount = -1;
        private double _lastMass = -1.0;
        private double _lastPressKpa = -1.0;
        private float _nextRefreshTime;
        private float _settleUntilTime;
        private float _zeroDropStartTime = -1f;
        private bool _dirty = true;
        private bool _ispRatiosDirty = true;

        // ==================== Tier 1: MechJeb2 StageStats compiled zero-boxing handles ====================
        private bool _mjResolved;
        private bool _mjAvailable;
        private Action<object> _mjRequestUpdate;
        private Func<object, object> _mjGetAtmoList;
        private Func<object, object> _mjGetVacList;
        private IMjStatsReader _mjReader;
        private object _mjStageStatsObj;

        // ==================== Tier 2: KER SimulationProcessor compiled zero-boxing handles ====================
        private bool _kerResolved;
        private bool _kerAvailable;
        private Action _kerRequestUpdate;
        private Func<object[]> _kerGetStages;
        private Func<object, int> _kerNum;
        private Func<object, double> _kerDv, _kerTotalDv, _kerTime, _kerTwr, _kerMaxTwr, _kerThrust, _kerMass, _kerIsp;

        public VesselDeltaVProvider(MechJebBridge mj)
        {
            _mj = mj;
            ResolveMechJebStageStatsOnce();
            ResolveKerSimOnce();
        }

        public void BindVessel(Vessel v)
        {
            _vesselId = v != null ? v.id : Guid.Empty;
            _lastPartCount = v?.Parts != null ? v.Parts.Count : -1;
            _lastCurrentStage = v != null ? v.currentStage : -1;
            _lastStageCount = StageManager.StageCount;
            _lastMass = v != null ? v.totalMass : -1.0;
            _lastPressKpa = v != null ? v.staticPressurekPa : -1.0;
            _zeroDropStartTime = -1f;
            _dirty = true;
            _ispRatiosDirty = true;
            _settleUntilTime = Time.unscaledTime + 2.5f;
            _nextRefreshTime = 0f;

            ClearPublished();
            BindMechJebModule();
        }

        public void MarkDirty()
        {
            _dirty = true;
            _ispRatiosDirty = true;
            _settleUntilTime = Time.unscaledTime + 2.0f;
            _nextRefreshTime = 0f;
        }

        private void ClearPublished()
        {
            for (int i = 0; i < MaxStages; i++)
                _stages[i] = default;
            TotalDvActual = TotalDvVac = TotalDvASL = 0.0;
            ActiveStageIndex = -1;
            ActiveStage = default;
            HasValidData = false;
            ActiveSource = DeltaVSourceKind.None;
        }

        private void BindMechJebModule()
        {
            _mjStageStatsObj = null;
            if (!_mjAvailable || _mj == null || !_mj.HasVesselMechJeb) return;

            try
            {
                _mjStageStatsObj = _mj.GetComputerModule("MechJebModuleStageStats");
            }
            catch
            {
                _mjStageStatsObj = null;
            }
        }

        public double GetTotalDv(DeltaVAtmoMode mode)
        {
            return mode == DeltaVAtmoMode.Vacuum ? TotalDvVac
                : (mode == DeltaVAtmoMode.SeaLevel ? TotalDvASL : TotalDvActual);
        }

        public bool TryGetStage(int kspStage, out StageDeltaVData data)
        {
            if (kspStage >= 0 && kspStage < MaxStages && _stages[kspStage].Valid)
            {
                data = _stages[kspStage];
                return true;
            }
            data = default;
            return false;
        }

        /// <summary>
        /// Zero-GC export of active and upcoming propulsion stages in SI units (kg, kg, N, s, m/s)
        /// for MoarConics RK4 finite-burn simulation so HUD, Staging, and Map Ghost share one
        /// authoritative propulsion source (MJ2 -> KER -> Stock -> Analytical).
        /// </summary>
        public int ExportStagesForMoarConics(
            Vessel v,
            double[] startMassKg,
            double[] dryMassKg,
            double[] thrustN,
            double[] ispVac,
            double[] stageDv,
            int maxStages)
        {
            if (v == null || v.id != _vesselId || !HasValidData || maxStages <= 0 ||
                startMassKg == null || dryMassKg == null || thrustN == null || ispVac == null || stageDv == null)
                return 0;

            int cap = Math.Min(maxStages, Math.Min(startMassKg.Length, Math.Min(dryMassKg.Length, Math.Min(thrustN.Length, Math.Min(ispVac.Length, stageDv.Length)))));
            int startIdx = ActiveStageIndex >= 0 ? Math.Max(ActiveStageIndex, v.currentStage) : v.currentStage;
            startIdx = Math.Min(MaxStages - 1, Math.Max(0, startIdx));

            int count = 0;
            for (int stg = startIdx; stg >= 0 && count < cap; stg--)
            {
                StageDeltaVData s = _stages[stg];
                if (!s.Valid) continue;

                double dv = s.DeltaVVac > 0.1 ? s.DeltaVVac : s.DeltaVActual;
                double thrKn = s.ThrustVac > 1e-4 ? s.ThrustVac : s.ThrustActual;
                double m0T = s.StartMass;
                double isp = s.IspVac;

                if (dv <= 0.1 || thrKn <= 1e-4 || m0T <= 1e-5) continue;
                if (isp <= 1.0)
                {
                    if (s.BurnTime > 0.05)
                    {
                        double estEndM = m0T * Math.Exp(-dv / (300.0 * G0));
                        double estMdot = Math.Max(1e-9, (m0T - estEndM) / s.BurnTime);
                        isp = thrKn / (estMdot * G0);
                    }
                    if (isp <= 1.0 || double.IsNaN(isp) || double.IsInfinity(isp)) continue;
                }

                double m0Kg = m0T * 1000.0;
                double thrNewtons = thrKn * 1000.0;
                double ve = isp * G0;
                double mDryKg = Math.Max(1.0, m0Kg * Math.Exp(-dv / ve));
                if (mDryKg >= m0Kg) continue;

                startMassKg[count] = m0Kg;
                dryMassKg[count] = mDryKg;
                thrustN[count] = thrNewtons;
                ispVac[count] = isp;
                stageDv[count] = dv;
                count++;
            }

            return count;
        }

        /// <summary>
        /// Refreshes the shared Delta-V snapshot on an adaptive schedule (0 B GC steady state).
        /// Safe to call from multiple widgets; executes at most once per adaptive interval.
        /// </summary>
        public void Poll(Vessel v)
        {
            if (v == null || v.Parts == null || v.Parts.Count == 0) return;

            if (v.id != _vesselId)
                BindVessel(v);

            float now = Time.unscaledTime;
            int partCount = v.Parts.Count;
            int curStage = v.currentStage;
            int stageCount = StageManager.StageCount;
            double mass = v.totalMass;
            double pressKpa = v.staticPressurekPa;

            bool topologyChanged = partCount != _lastPartCount || curStage != _lastCurrentStage || stageCount != _lastStageCount;
            double massDelta = _lastMass >= 0.0 ? Math.Abs(mass - _lastMass) : 999.0;
            double pressDelta = _lastPressKpa >= 0.0 ? Math.Abs(pressKpa - _lastPressKpa) : 999.0;
            bool throttleOn = FlightInputHandler.state != null && FlightInputHandler.state.mainThrottle > 0.005f;
            bool isBurning = throttleOn || massDelta > 0.0008;
            bool inAtmo = v.mainBody != null && v.mainBody.atmosphere && pressKpa > 0.05;

            if (topologyChanged)
            {
                _lastPartCount = partCount;
                _lastCurrentStage = curStage;
                _lastStageCount = stageCount;
                _dirty = true;
                _ispRatiosDirty = true;
                _settleUntilTime = now + 2.0f;
                if (_mjStageStatsObj == null && _mjAvailable && _mj != null && _mj.HasVesselMechJeb)
                    BindMechJebModule();
            }
            else if (massDelta > 0.0015 || pressDelta > 1.5)
            {
                _dirty = true;
                if (pressDelta > 1.5) _ispRatiosDirty = true;
            }

            if (!_dirty && now < _nextRefreshTime)
                return;

            bool settling = now < _settleUntilTime;
            float interval = (isBurning || settling) ? 0.20f : (inAtmo ? 0.45f : 1.75f);
            _nextRefreshTime = now + interval;
            bool wasDirty = _dirty;
            _dirty = false;

            // Only poke background simulators when actually refreshing!
            if (_mjStageStatsObj != null)
            {
                try { _mjRequestUpdate(_mjStageStatsObj); } catch { }
            }
            else if (_kerAvailable)
            {
                try { _kerRequestUpdate(); } catch { }
            }

            // Recompute per-stage ASL/VAC Isp scaling ratios ONLY when vessel topology changed (0 B GC)
            if (_ispRatiosDirty)
            {
                ComputeStageIspRatios(v);
                _ispRatiosDirty = false;
            }

            // Evaluate 4-tier authoritative waterfall into _scratch (atomic, zero tearing!).
            // If a higher tier reports 0 m/s (e.g. mid-init or unsupported custom engine), seamlessly
            // fall through to the next tier before accepting 0 m/s!
            double candTotAct = 0.0, candTotVac = 0.0, candTotAsl = 0.0;
            DeltaVSourceKind candSource = DeltaVSourceKind.None;
            bool gotSample = false;
            bool anyTierAnsweredZero = false;

            // Tier 1: MechJeb2 FuelFlowSimulation
            ClearScratch();
            if (TryReadMechJeb(v, out double mjAct, out double mjVac, out double mjAsl))
            {
                if (mjVac > 0.5 || mjAct > 0.5)
                {
                    candTotAct = mjAct; candTotVac = mjVac; candTotAsl = mjAsl;
                    candSource = DeltaVSourceKind.MechJeb;
                    gotSample = true;
                }
                else
                {
                    anyTierAnsweredZero = true;
                    if (_kerAvailable) { try { _kerRequestUpdate(); } catch { } }
                }
            }

            // Tier 2: Kerbal Engineer Redux SimulationProcessor
            if (!gotSample)
            {
                ClearScratch();
                if (TryReadKer(v, out double kAct, out double kVac, out double kAsl))
                {
                    if (kVac > 0.5 || kAct > 0.5)
                    {
                        candTotAct = kAct; candTotVac = kVac; candTotAsl = kAsl;
                        candSource = DeltaVSourceKind.Ker;
                        gotSample = true;
                    }
                    else
                    {
                        anyTierAnsweredZero = true;
                    }
                }
            }

            // Tier 3: Hardened Stock VesselDeltaV (strictly gated by IsReady && !SimulationRunning)
            if (!gotSample)
            {
                ClearScratch();
                if (TryReadStock(v, out double sAct, out double sVac, out double sAsl))
                {
                    if (sVac > 0.5 || sAct > 0.5)
                    {
                        candTotAct = sAct; candTotVac = sVac; candTotAsl = sAsl;
                        candSource = DeltaVSourceKind.Stock;
                        gotSample = true;
                    }
                    else
                    {
                        anyTierAnsweredZero = true;
                    }
                }
            }

            // Tier 4: Emergency analytical active-engine Tsiolkovsky safety net
            if (!gotSample)
            {
                ClearScratch();
                if (TryComputeAnalyticalActiveFallback(v, out double fbAct, out double fbVac, out double fbAsl))
                {
                    candTotAct = fbAct; candTotVac = fbVac; candTotAsl = fbAsl;
                    candSource = DeltaVSourceKind.Analytical;
                    gotSample = true;
                }
                else if (anyTierAnsweredZero)
                {
                    // All queried simulators genuinely agree the vessel has 0 m/s
                    ClearScratch();
                    gotSample = true;
                }
            }

            if (!gotSample)
                return; // Hold previous valid snapshot cleanly (zero 0-flash!)

            // Transient Zero-Drop Glitch Guard:
            // If vessel topology & mass are unchanged, reject sudden bogus drops from >5 m/s to ~0 m/s for 1.8 s!
            bool suspiciousZeroDrop =
                HasValidData &&
                TotalDvVac > 5.0 &&
                candTotVac <= 0.5 &&
                candTotAct <= 0.5 &&
                !topologyChanged &&
                massDelta < 0.002;

            if (suspiciousZeroDrop)
            {
                if (_zeroDropStartTime < 0f) _zeroDropStartTime = now;
                if (now - _zeroDropStartTime < 1.8f)
                {
                    // Re-check soon without clobbering the valid UI display
                    _nextRefreshTime = now + 0.25f;
                    return;
                }
            }
            else
            {
                _zeroDropStartTime = -1f;
            }

            // Pick active propulsion stage (never falsely pick a 0 m/s decoupler if a real propulsion stage exists!)
            int candActiveIdx = SelectActiveStageIndex(_scratch, curStage, stageCount);
            StageDeltaVData candActive = (candActiveIdx >= 0 && candActiveIdx < MaxStages) ? _scratch[candActiveIdx] : default;

            // Coasting Anti-Flicker Hysteresis:
            // While coasting in steady conditions, suppress tiny simulator jitter (< 1.5 m/s, < 0.015 TWR)
            bool steadyCoast = HasValidData && !isBurning && !topologyChanged && !wasDirty && massDelta < 0.0005 && pressDelta < 0.5;
            if (steadyCoast)
            {
                double dvDiffVac = Math.Abs(candTotVac - TotalDvVac);
                double dvDiffAct = Math.Abs(candTotAct - TotalDvActual);
                double stgDiff = Math.Abs(candActive.DeltaVActual - ActiveStage.DeltaVActual);
                double twrDiff = Math.Abs(candActive.TWRActual - ActiveStage.TWRActual);
                double tol = Math.Max(1.5, TotalDvVac * 0.0015);
                if (dvDiffVac < tol && dvDiffAct < tol && stgDiff < tol && twrDiff < 0.015 && candActiveIdx == ActiveStageIndex)
                {
                    _lastMass = mass;
                    _lastPressKpa = pressKpa;
                    return;
                }
            }

            // Atomically commit new snapshot
            for (int i = 0; i < MaxStages; i++)
                _stages[i] = _scratch[i];

            TotalDvActual = candTotAct;
            TotalDvVac = candTotVac;
            TotalDvASL = candTotAsl;
            ActiveStageIndex = candActiveIdx;
            ActiveStage = candActive;
            ActiveSource = candSource;
            HasValidData = true;
            _lastMass = mass;
            _lastPressKpa = pressKpa;
        }

        private void ClearScratch()
        {
            for (int i = 0; i < MaxStages; i++) _scratch[i] = default;
        }

        private static int SelectActiveStageIndex(StageDeltaVData[] table, int curStage, int stageCount)
        {
            int maxIdx = Math.Min(MaxStages - 1, Math.Max(curStage, stageCount - 1));
            if (curStage >= 0 && curStage < MaxStages && table[curStage].Valid &&
                (table[curStage].DeltaVActual > 0.1 || table[curStage].DeltaVVac > 0.1))
                return curStage;

            // Scan downward from current/next stage to find the next real propulsion stage
            for (int s = Math.Min(MaxStages - 1, curStage - 1); s >= 0; s--)
            {
                if (table[s].Valid && (table[s].DeltaVActual > 0.1 || table[s].DeltaVVac > 0.1))
                    return s;
            }

            // Fallback: highest valid stage with dV > 0.1
            for (int s = maxIdx; s >= 0; s--)
            {
                if (table[s].Valid && (table[s].DeltaVActual > 0.1 || table[s].DeltaVVac > 0.1))
                    return s;
            }

            if (curStage >= 0 && curStage < MaxStages && table[curStage].Valid)
                return curStage;

            for (int s = maxIdx; s >= 0; s--)
                if (table[s].Valid) return s;

            return -1;
        }

        // ==================== TIER 1: MechJeb2 StageStats ====================
        private bool TryReadMechJeb(Vessel v, out double totAct, out double totVac, out double totAsl)
        {
            totAct = totVac = totAsl = 0.0;
            if (!_mjAvailable || _mjReader == null) return false;
            if (_mjStageStatsObj == null && _mj != null && _mj.HasVesselMechJeb)
                BindMechJebModule();
            if (_mjStageStatsObj == null) return false;

            object vacList, atmoList;
            try
            {
                vacList = _mjGetVacList(_mjStageStatsObj);
                atmoList = _mjGetAtmoList(_mjStageStatsObj);
            }
            catch { return false; }
            if (vacList == null || atmoList == null) return false;

            int vacCount = _mjReader.GetCount(vacList);
            int atmoCount = _mjReader.GetCount(atmoList);
            if (vacCount == 0 && atmoCount == 0) return false;

            CelestialBody body = v.mainBody;
            double localG = ComputeLocalGravity(v);
            double surfG = body != null ? Math.Max(0.01, body.GeeASL * G0) : G0;
            bool hasAtmo = body != null && body.atmosphere;
            double aslPressKpa = hasAtmo ? body.GetPressure(0.0) : 0.0;
            bool nearSeaLevel = hasAtmo && Math.Abs(v.staticPressurekPa - aslPressKpa) < 3.0;

            // Populate VAC stats
            for (int i = 0; i < vacCount; i++)
            {
                _mjReader.Read(vacList, i, out int stg, out double dv, out double dt, out double thrust, out double startMass, out double isp);
                if (stg < 0 || stg >= MaxStages) continue;
                if (double.IsNaN(dv) || double.IsInfinity(dv) || dv < 0.0) dv = 0.0;
                if (double.IsNaN(dt) || double.IsInfinity(dt) || dt < 0.0) dt = 0.0;

                ref StageDeltaVData s = ref _scratch[stg];
                if (!s.Valid || startMass > s.StartMass)
                {
                    s.Valid = true;
                    s.Stage = stg;
                    s.StartMass = startMass;
                    s.ThrustVac = thrust;
                    s.IspVac = isp;
                    if (startMass > 1e-6) s.TWRVac = thrust / (startMass * surfG);
                }
                s.DeltaVVac += dv;
                s.BurnTime += dt;
                totVac += dv;
            }

            // Populate Actual (DYN) stats
            for (int i = 0; i < atmoCount; i++)
            {
                _mjReader.Read(atmoList, i, out int stg, out double dv, out double dt, out double thrust, out double startMass, out double isp);
                if (stg < 0 || stg >= MaxStages) continue;
                if (double.IsNaN(dv) || double.IsInfinity(dv) || dv < 0.0) dv = 0.0;
                if (double.IsNaN(dt) || double.IsInfinity(dt) || dt < 0.0) dt = 0.0;

                ref StageDeltaVData s = ref _scratch[stg];
                if (!s.Valid)
                {
                    s.Valid = true;
                    s.Stage = stg;
                    s.StartMass = startMass;
                }
                if (thrust > 0.0 && (s.ThrustActual <= 0.0 || startMass >= s.StartMass - 1e-6))
                {
                    s.ThrustActual = thrust;
                    if (startMass > 1e-6) s.TWRActual = thrust / (startMass * localG);
                }
                s.DeltaVActual += dv;
                if (vacCount == 0) s.BurnTime += dt;
                totAct += dv;
            }

            if (atmoCount == 0 && vacCount > 0)
            {
                totAct = totVac;
                for (int i = 0; i < MaxStages; i++)
                {
                    if (!_scratch[i].Valid) continue;
                    _scratch[i].DeltaVActual = _scratch[i].DeltaVVac;
                    _scratch[i].TWRActual = _scratch[i].StartMass > 1e-6 ? _scratch[i].ThrustVac / (_scratch[i].StartMass * localG) : _scratch[i].TWRVac;
                }
            }

            // Derive exact ASL stats (0 extra simulation jobs: uses AtmoStats if near sea level, else exact Isp_ASL/Isp_Vac ratio!)
            for (int i = 0; i < MaxStages; i++)
            {
                if (!_scratch[i].Valid) continue;
                ref StageDeltaVData s = ref _scratch[i];
                if (!hasAtmo)
                {
                    s.DeltaVASL = s.DeltaVVac;
                    s.TWRASL = s.TWRVac;
                }
                else if (nearSeaLevel)
                {
                    s.DeltaVASL = s.DeltaVActual;
                    s.TWRASL = s.StartMass > 1e-6 ? s.ThrustActual / (s.StartMass * surfG) : s.TWRActual;
                }
                else
                {
                    double ratio = _aslIspRatio[i] > 0.001 ? _aslIspRatio[i] : 1.0;
                    s.DeltaVASL = s.DeltaVVac * ratio;
                    s.TWRASL = s.TWRVac * ratio;
                }
                totAsl += s.DeltaVASL;
            }

            return true;
        }

        // ==================== TIER 2: Kerbal Engineer Redux SimulationProcessor ====================
        private bool TryReadKer(Vessel v, out double totAct, out double totVac, out double totAsl)
        {
            totAct = totVac = totAsl = 0.0;
            if (!_kerAvailable) return false;

            object[] stages;
            try { stages = _kerGetStages(); }
            catch { return false; }

            if (stages == null || stages.Length == 0) return false;

            CelestialBody body = v.mainBody;
            bool hasAtmo = body != null && body.atmosphere;
            double surfG = body != null ? Math.Max(0.01, body.GeeASL * G0) : G0;
            double localG = ComputeLocalGravity(v);
            double gRatio = localG / surfG;

            int validStages = 0;
            double maxKerMass = 0.0;
            for (int i = 0; i < stages.Length; i++)
            {
                object st = stages[i];
                if (st == null) continue;
                int num = _kerNum(st);
                if (num < 0 || num >= MaxStages) continue;

                double dv = _kerDv(st);
                double dt = _kerTime(st);
                double twr = _kerTwr(st);
                double thrust = _kerThrust(st);
                double mass = _kerMass(st);
                double isp = _kerIsp(st);

                if (mass > maxKerMass) maxKerMass = mass;

                if (double.IsNaN(dv) || double.IsInfinity(dv) || dv < 0.0) dv = 0.0;
                if (double.IsNaN(dt) || double.IsInfinity(dt) || dt < 0.0) dt = 0.0;
                if (double.IsNaN(twr) || double.IsInfinity(twr) || twr < 0.0) twr = 0.0;

                double vacScale = hasAtmo && v.staticPressurekPa > 0.05 && _vacIspRatio[num] > 0.05 ? _vacIspRatio[num] : 1.0;
                double aslScale = hasAtmo && _aslIspRatio[num] > 0.001 ? _aslIspRatio[num] : 1.0;

                ref StageDeltaVData s = ref _scratch[num];
                s.Valid = true;
                s.Stage = num;
                s.DeltaVActual = dv;
                s.DeltaVVac = dv * vacScale;
                s.DeltaVASL = s.DeltaVVac * aslScale;
                s.TWRActual = twr;
                s.TWRVac = twr * gRatio * vacScale;
                s.TWRASL = s.TWRVac * aslScale;
                s.BurnTime = dt;
                s.StartMass = mass;
                s.ThrustActual = thrust;
                s.ThrustVac = thrust * vacScale;
                s.IspVac = isp * vacScale;

                totAct += s.DeltaVActual;
                totVac += s.DeltaVVac;
                totAsl += s.DeltaVASL;
                validStages++;
            }

            // Guard against stale static KER Stages array (e.g. career vessel without KER chip or FlightEngineer disabled)
            if (validStages == 0 || maxKerMass <= 0.0 || Math.Abs(maxKerMass - v.totalMass) > Math.Max(0.25, v.totalMass * 0.15))
                return false;

            return true;
        }

        // ==================== TIER 3: Hardened Stock VesselDeltaV ====================
        private bool TryReadStock(Vessel v, out double totAct, out double totVac, out double totAsl)
        {
            totAct = totVac = totAsl = 0.0;
            VesselDeltaV vdv = v.VesselDeltaV;
            if (vdv == null) return false;

            // CRITICAL FIX: Never read stock VesselDeltaV mid-coroutine while it zeroes & rebuilds stages!
            if (!vdv.IsReady || vdv.SimulationRunning)
                return false;

            var list = vdv.OperatingStageInfo;
            if (list == null || list.Count == 0) return false;

            double sumAct = 0.0, sumVac = 0.0, sumAsl = 0.0;
            for (int i = 0; i < list.Count; i++)
            {
                DeltaVStageInfo si = list[i];
                if (si == null) continue;
                int stg = si.stage;
                if (stg < 0 || stg >= MaxStages) continue;

                double dAct = SanitizePos(si.deltaVActual);
                double dVac = SanitizePos(si.deltaVinVac);
                double dAsl = SanitizePos(si.deltaVatASL);

                ref StageDeltaVData s = ref _scratch[stg];
                s.Valid = true;
                s.Stage = stg;
                s.DeltaVActual = dAct;
                s.DeltaVVac = dVac;
                s.DeltaVASL = dAsl;
                s.TWRActual = SanitizePos(si.TWRActual);
                s.TWRVac = SanitizePos(si.TWRVac);
                s.TWRASL = SanitizePos(si.TWRASL);
                s.BurnTime = SanitizePos(si.stageBurnTime);
                s.StartMass = SanitizePos(si.startMass);
                s.ThrustActual = SanitizePos(si.thrustActual);
                s.ThrustVac = SanitizePos(si.thrustVac);
                s.IspVac = SanitizePos(si.ispVac);

                sumAct += dAct;
                sumVac += dVac;
                sumAsl += dAsl;
            }

            double stockAct = SanitizePos(vdv.TotalDeltaVActual);
            double stockVac = SanitizePos(vdv.TotalDeltaVVac);
            double stockAsl = SanitizePos(vdv.TotalDeltaVASL);

            totAct = stockAct > 0.5 ? stockAct : sumAct;
            totVac = stockVac > 0.5 ? stockVac : sumVac;
            totAsl = stockAsl > 0.5 ? stockAsl : sumAsl;
            return true;
        }

        // ==================== TIER 4: Emergency Analytical Active-Engine Fallback ====================
        private bool TryComputeAnalyticalActiveFallback(Vessel v, out double totAct, out double totVac, out double totAsl)
        {
            totAct = totVac = totAsl = 0.0;
            if (v?.Parts == null || v.totalMass <= 1e-5) return false;

            _engScratch.Clear();
            int propCount = 0;

            // Pass 1: find ignited & operational engines (if none ignited, check highest staged engine)
            for (int i = 0; i < v.Parts.Count; i++)
            {
                Part p = v.Parts[i];
                if (p?.Modules == null) continue;
                for (int j = 0; j < p.Modules.Count; j++)
                {
                    if (p.Modules[j] is ModuleEngines eng && eng.EngineIgnited && !eng.engineShutdown && eng.isOperational)
                        _engScratch.Add(eng);
                }
            }

            if (_engScratch.Count == 0)
                return false;

            CelestialBody body = v.mainBody;
            float curAtm = (float)(v.staticPressurekPa * PhysicsGlobals.KpaToAtmospheres);
            float aslAtm = (body != null && body.atmosphere) ? (float)(body.GetPressure(0.0) * PhysicsGlobals.KpaToAtmospheres) : 0f;
            double localG = ComputeLocalGravity(v);
            double surfG = body != null ? Math.Max(0.01, body.GeeASL * G0) : G0;

            double sumThrustAct = 0.0, sumThrustVac = 0.0, sumThrustAsl = 0.0;
            double sumMdotAct = 0.0, sumMdotVac = 0.0, sumMdotAsl = 0.0;

            for (int i = 0; i < _engScratch.Count; i++)
            {
                ModuleEngines eng = _engScratch[i];
                float ispVac = eng.atmosphereCurve != null ? eng.atmosphereCurve.Evaluate(0f) : 0f;
                float ispAct = eng.atmosphereCurve != null ? eng.atmosphereCurve.Evaluate(curAtm) : ispVac;
                float ispAsl = eng.atmosphereCurve != null ? eng.atmosphereCurve.Evaluate(aslAtm) : ispVac;
                if (ispVac <= 1f) continue;

                double thrLimit = Math.Max(0.01, eng.thrustPercentage * 0.01);
                double tVac = eng.maxThrust * thrLimit;
                double mdot = tVac / (ispVac * G0);
                if (mdot <= 1e-8) continue;

                double tAct = mdot * ispAct * G0;
                double tAsl = mdot * ispAsl * G0;

                sumThrustVac += tVac;
                sumThrustAct += tAct;
                sumThrustAsl += tAsl;
                sumMdotVac += mdot;
                sumMdotAct += mdot;
                sumMdotAsl += mdot;

                // Collect unique non-EC/non-Air propellant IDs (0 allocations!)
                var props = eng.propellants;
                if (props != null)
                {
                    for (int k = 0; k < props.Count; k++)
                    {
                        Propellant pr = props[k];
                        if (pr == null || pr.ignoreForIsp || pr.id == PartResourceLibrary.ElectricityHashcode) continue;
                        var def = PartResourceLibrary.Instance?.GetDefinition(pr.id);
                        if (def == null || def.density <= 1e-7f) continue;
                        bool dup = false;
                        for (int u = 0; u < propCount; u++)
                            if (_propIdScratch[u] == pr.id) { dup = true; break; }
                        if (!dup && propCount < _propIdScratch.Length)
                            _propIdScratch[propCount++] = pr.id;
                    }
                }
            }

            if (sumMdotVac <= 1e-8 || propCount == 0)
                return false;

            // Compute total unlocked propellant mass on vessel (conservative single-stage bound)
            double propMass = 0.0;
            bool anyPropEmpty = false;
            for (int u = 0; u < propCount; u++)
            {
                int rid = _propIdScratch[u];
                v.GetConnectedResourceTotals(rid, out double amt, out _);
                if (amt <= 1e-4) { anyPropEmpty = true; break; }
                var def = PartResourceLibrary.Instance?.GetDefinition(rid);
                if (def != null) propMass += amt * def.density;
            }
            if (anyPropEmpty || propMass <= 1e-5)
                return false;

            double m0 = v.totalMass;
            double mDry = Math.Max(0.05 * m0, m0 - propMass);
            double lnMr = Math.Log(m0 / mDry);

            double effIspVac = sumThrustVac / (sumMdotVac * G0);
            double effIspAct = sumThrustAct / (sumMdotAct * G0);
            double effIspAsl = sumThrustAsl / (sumMdotAsl * G0);

            totVac = effIspVac * G0 * lnMr;
            totAct = effIspAct * G0 * lnMr;
            totAsl = effIspAsl * G0 * lnMr;
            double burnT = propMass / sumMdotVac;

            int stg = Mathf.Clamp(v.currentStage, 0, MaxStages - 1);
            _scratch[stg] = new StageDeltaVData
            {
                Valid = true,
                Stage = stg,
                DeltaVActual = totAct,
                DeltaVVac = totVac,
                DeltaVASL = totAsl,
                TWRActual = sumThrustAct / (m0 * localG),
                TWRVac = sumThrustVac / (m0 * surfG),
                TWRASL = sumThrustAsl / (m0 * surfG),
                BurnTime = burnT,
                StartMass = m0,
                ThrustActual = sumThrustAct,
                ThrustVac = sumThrustVac,
                IspVac = effIspVac
            };
            return totVac > 0.5;
        }

        /// <summary>
        /// Precomputes per-stage Isp_ASL/Isp_Vac and Isp_Vac/Isp_Cur ratios from actual ModuleEngines
        /// ONLY when vessel topology changes (0 B GC).
        /// </summary>
        private void ComputeStageIspRatios(Vessel v)
        {
            for (int i = 0; i < MaxStages; i++)
            {
                _aslIspRatio[i] = 1.0;
                _vacIspRatio[i] = 1.0;
                _wVacScratch[i] = 0.0;
                _wAslScratch[i] = 0.0;
                _wCurScratch[i] = 0.0;
            }
            if (v?.Parts == null || v.mainBody == null || !v.mainBody.atmosphere) return;

            float aslAtm = (float)(v.mainBody.GetPressure(0.0) * PhysicsGlobals.KpaToAtmospheres);
            float curAtm = (float)(v.staticPressurekPa * PhysicsGlobals.KpaToAtmospheres);

            for (int i = 0; i < v.Parts.Count; i++)
            {
                Part p = v.Parts[i];
                if (p?.Modules == null) continue;
                int stg = Mathf.Clamp(p.inverseStage, 0, MaxStages - 1);
                for (int j = 0; j < p.Modules.Count; j++)
                {
                    if (p.Modules[j] is ModuleEngines eng && eng.atmosphereCurve != null && eng.maxThrust > 0f)
                    {
                        float iv = eng.atmosphereCurve.Evaluate(0f);
                        if (iv <= 1f) continue;
                        float ia = eng.atmosphereCurve.Evaluate(aslAtm);
                        float ic = eng.atmosphereCurve.Evaluate(curAtm);
                        double w = eng.maxThrust;
                        _wVacScratch[stg] += w * iv;
                        _wAslScratch[stg] += w * ia;
                        _wCurScratch[stg] += w * ic;
                    }
                }
            }

            for (int i = 0; i < MaxStages; i++)
            {
                if (_wVacScratch[i] > 1.0)
                {
                    _aslIspRatio[i] = Math.Max(0.02, Math.Min(1.2, _wAslScratch[i] / _wVacScratch[i]));
                    _vacIspRatio[i] = _wCurScratch[i] > 1.0 ? Math.Max(0.8, Math.Min(25.0, _wVacScratch[i] / _wCurScratch[i])) : 1.0;
                }
            }
        }

        private static double ComputeLocalGravity(Vessel v)
        {
            CelestialBody b = v?.mainBody;
            if (b == null) return G0;
            double r = b.Radius + Math.Max(0.0, v.altitude);
            if (r < 1.0) return G0;
            return Math.Max(0.001, b.gravParameter / (r * r));
        }

        private static double SanitizePos(double val)
        {
            return (double.IsNaN(val) || double.IsInfinity(val) || val < 0.0) ? 0.0 : val;
        }

        // ==================== One-Time Compiled Reflection Setup (0 B GC at Runtime) ====================
        private void ResolveMechJebStageStatsOnce()
        {
            if (_mjResolved) return;
            _mjResolved = true;
            try
            {
                Assembly mjAsm = _mj?.MechJebAssembly;
                if (mjAsm == null) return;

                Type tStats = mjAsm.GetType("MuMech.MechJebModuleStageStats");
                if (tStats == null) return;

                MethodInfo mReq = tStats.GetMethod("RequestUpdate", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
                FieldInfo fAtmo = tStats.GetField("AtmoStats", BindingFlags.Public | BindingFlags.Instance);
                FieldInfo fVac = tStats.GetField("VacStats", BindingFlags.Public | BindingFlags.Instance);
                if (mReq == null || fAtmo == null || fVac == null) return;

                Type listType = fVac.FieldType;
                if (!listType.IsGenericType || listType.GetGenericTypeDefinition() != typeof(List<>)) return;
                Type tFuelStats = listType.GetGenericArguments()[0];

                // Compile Action<object> RequestUpdate
                var pObj = Expression.Parameter(typeof(object), "o");
                _mjRequestUpdate = Expression.Lambda<Action<object>>(
                    Expression.Call(Expression.Convert(pObj, tStats), mReq), pObj).Compile();

                _mjGetAtmoList = Expression.Lambda<Func<object, object>>(
                    Expression.Field(Expression.Convert(pObj, tStats), fAtmo), pObj).Compile();

                _mjGetVacList = Expression.Lambda<Func<object, object>>(
                    Expression.Field(Expression.Convert(pObj, tStats), fVac), pObj).Compile();

                Type readerType = typeof(MjStatsReader<>).MakeGenericType(tFuelStats);
                _mjReader = (IMjStatsReader)Activator.CreateInstance(readerType);
                _mjAvailable = _mjReader != null && _mjReader.IsValid;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] MechJeb StageStats reader fallback: " + ex.Message);
                _mjAvailable = false;
            }
        }

        private void ResolveKerSimOnce()
        {
            if (_kerResolved) return;
            _kerResolved = true;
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

                Type tProc = kerAsm.GetType("KerbalEngineer.Flight.Readouts.Vessel.SimulationProcessor");
                Type tStage = kerAsm.GetType("KerbalEngineer.VesselSimulator.Stage");
                if (tProc == null || tStage == null) return;

                MethodInfo mReq = tProc.GetMethod("RequestUpdate", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
                PropertyInfo pStages = tProc.GetProperty("Stages", BindingFlags.Public | BindingFlags.Static);
                if (mReq == null || pStages == null) return;

                _kerRequestUpdate = (Action)Delegate.CreateDelegate(typeof(Action), mReq);
                _kerGetStages = Expression.Lambda<Func<object[]>>(
                    Expression.Convert(Expression.Property(null, pStages), typeof(object[]))).Compile();

                _kerNum     = CompileObjField<int>(tStage, "number");
                _kerDv      = CompileObjField<double>(tStage, "deltaV");
                _kerTotalDv = CompileObjField<double>(tStage, "totalDeltaV");
                _kerTime    = CompileObjField<double>(tStage, "time");
                _kerTwr     = CompileObjField<double>(tStage, "thrustToWeight");
                _kerMaxTwr  = CompileObjField<double>(tStage, "maxThrustToWeight");
                _kerThrust  = CompileObjField<double>(tStage, "thrust");
                _kerMass    = CompileObjField<double>(tStage, "totalMass");
                _kerIsp     = CompileObjField<double>(tStage, "isp");

                _kerAvailable = _kerNum != null && _kerDv != null && _kerTime != null && _kerTwr != null;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] KER SimulationProcessor reader fallback: " + ex.Message);
                _kerAvailable = false;
            }
        }

        private static Func<object, T> CompileObjField<T>(Type targetType, string fieldName)
        {
            FieldInfo fi = targetType.GetField(fieldName, BindingFlags.Public | BindingFlags.Instance);
            if (fi == null) return null;
            var p = Expression.Parameter(typeof(object), "s");
            return Expression.Lambda<Func<object, T>>(
                Expression.Field(Expression.Convert(p, targetType), fi), p).Compile();
        }

        private interface IMjStatsReader
        {
            bool IsValid { get; }
            int GetCount(object listObj);
            void Read(object listObj, int idx, out int kspStage, out double dv, out double dt, out double thrust, out double startMass, out double isp);
        }

        private sealed class MjStatsReader<TStats> : IMjStatsReader where TStats : struct
        {
            private readonly Func<TStats, int> _fStage;
            private readonly Func<TStats, double> _fDv, _fDt, _fThrust, _fMass, _fIsp;

            public bool IsValid { get; }

            public MjStatsReader()
            {
                _fStage  = CompileStructField<int>("KSPStage");
                _fDv     = CompileStructField<double>("DeltaV");
                _fDt     = CompileStructField<double>("DeltaTime");
                _fThrust = CompileStructField<double>("Thrust");
                _fMass   = CompileStructField<double>("StartMass");
                _fIsp    = CompileStructField<double>("Isp");
                IsValid = _fStage != null && _fDv != null && _fDt != null && _fThrust != null && _fMass != null && _fIsp != null;
            }

            private static Func<TStats, T> CompileStructField<T>(string name)
            {
                FieldInfo fi = typeof(TStats).GetField(name, BindingFlags.Public | BindingFlags.Instance);
                if (fi == null) return null;
                var p = Expression.Parameter(typeof(TStats), "s");
                return Expression.Lambda<Func<TStats, T>>(Expression.Field(p, fi), p).Compile();
            }

            public int GetCount(object listObj) => listObj is List<TStats> list ? list.Count : 0;

            public void Read(object listObj, int idx, out int kspStage, out double dv, out double dt, out double thrust, out double startMass, out double isp)
            {
                var list = (List<TStats>)listObj;
                TStats item = list[idx];
                kspStage = _fStage(item);
                dv = _fDv(item);
                dt = _fDt(item);
                thrust = _fThrust(item);
                startMass = _fMass(item);
                isp = _fIsp(item);
            }
        }
    }
}
