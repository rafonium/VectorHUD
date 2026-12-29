using System;
using System.Reflection;
using UnityEngine;

namespace VectorHUD.Integrations
{
    public struct MoarArrivalSnapshot
    {
        public bool Valid;
        public bool HasEncounter;
        public string BodyName;
        public double PeAltitude;
        public double ApAltitude;
        public double InclinationDeg;
        public double VInfinity;
        public double CaptureDvCircular;
        public double CaptureDvElliptical;
        public double ArrivalUT;
        public double SunPhaseDeg;
        public double BurnDurationSec;
        public double PreBurnLeadSec;
        public bool FuelSufficient;
    }

    public struct MoarFiniteBurnSnapshot
    {
        public bool Valid;
        public double TotalBurnSec;
        public double PreBurnSec;
        public double PostBurnSec;
        public double GravLossDv;
        public double PostPeAlt;
        public double PostApAlt;
        public double BurnStartUT;
        public bool FuelSufficient;
        public bool ImpactWarning;
        public double Rk4Ms;
    }

    public struct MoarScanCandidate
    {
        public int OrbitNumber;
        public double ClosestUT;
        public double MissDistance;
        public bool InsideSoi;
        public double PhasingDv;
    }

    public struct MoarOptimizeSnapshot
    {
        public bool Ok;
        public bool HitPrimary;
        public bool HitSecondary;
        public double AchievedPeAlt;
        public double AchievedIncDeg;
        public double AchievedRetPeAlt;
        public double AchievedMissDist;
        public int Evals;
        public double ElapsedMs;
        public string StatusMessage;
    }

    public struct MoarLambertSnapshot
    {
        public bool Valid;
        public double DepDv;
        public double ArrDv;
        public double BurnUT;
        public double ArrUT;
        public string StatusMessage;
    }

    public struct MoarPerfSnapshot
    {
        public bool MasterEnabled;
        public bool AllBurstActive;
        public int CachedBodies;
        public string SoiDesc;
        public bool MjPorkchopHooked;

        public long CpBurstCalls, CpStockCalls;
        public double CpBurstUs, CpStockUs;
        public long FcpBurstCalls, FcpStockCalls;
        public double FcpBurstUs, FcpStockUs;
        public long CaBurstCalls, CaStockCalls;
        public double CaBurstUs, CaStockUs;
        public long SoiBurstCalls, SoiStockCalls;
        public double SoiBurstUs, SoiStockUs;
        public long NcaBurstCalls, NcaStockCalls;
        public double NcaBurstUs, NcaStockUs;

        public long OptRuns, ScanRuns, Rk4Runs, PorkGrids, PorkCells;
        public double LastOptMs, LastScanMs, LastRk4Ms, LastPorkMs;
    }

    /// <summary>
    /// Soft-optional, zero-hard-dependency compiled-delegate Translation Layer over MoarConics.dll (v0.5+).
    /// Binds static delegates once at scene startup (0 B/frame steady-state GC) and cleanly manages
    /// legacy IMGUI + duplicate toolbar handover while VectorHUD is active.
    /// </summary>
    public sealed class MoarConicsBridge
    {
        public bool IsInstalled { get; private set; }
        public bool IsBurstActive => _isBurstActive != null && _isBurstActive();
        public bool AllKernelsBurstActive => _allBurstActive != null && _allBurstActive();

        // Live cached snapshots for node #0 (shared cleanly between ManeuverWidget & Altimetry slots)
        public MoarArrivalSnapshot Arrival0 { get; private set; }
        public MoarFiniteBurnSnapshot Finite0 { get; private set; }

        private float _lastPollTime = -10f;
        private bool _uiHiddenApplied;

        // Compiled static delegates
        private delegate bool ArrivalInvoker(
            int nodeIndex,
            out bool hasEncounter, out string bodyName,
            out double peAlt, out double apAlt, out double incDeg, out double vInf,
            out double capCircDv, out double capEllipDv, out double arrivalUT, out double sunPhaseDeg,
            out double burnDurSec, out double preBurnLeadSec, out bool fuelSufficient);

        private delegate bool FiniteInvoker(
            int nodeIndex,
            out double totalBurnSec, out double preBurnSec, out double postBurnSec,
            out double gravLossDv, out double postPeAlt, out double postApAlt, out double burnStartUT,
            out bool fuelSufficient, out bool impactWarning, out double rk4Ms);

        private delegate bool AutoTuneInvoker(
            int nodeIndex, int goalMode, CelestialBody primaryTarget, CelestialBody secondaryTarget,
            double targetPeAltMeters, double targetIncDeg, bool optimizeInc, double returnPeAltMeters, bool optimizeUT,
            out bool hitPrimary, out bool hitSecondary,
            out double achievedPeAlt, out double achievedIncDeg, out double achievedRetPeAlt, out double achievedMissDist,
            out int evals, out double elapsedMs, out string statusMsg);

        private delegate int MultiScanInvoker(int nodeIndex, int maxOrbits, out string targetName, out double elapsedMs, out string statusMsg);
        private delegate bool GetScanResultInvoker(int resultIndex, out int orbitNum, out double closestUT, out double missDist, out bool insideSoi, out double phasingDv);
        private delegate void ApplyScanInvoker(int nodeIndex, int resultIndex, bool applyPhasingBurn, out string statusMsg);

        private delegate bool LambertInvoker(
            int nodeIndex, double depOffsetSec, double tofSec, int numRevs, bool applyToNode, bool recordUndo,
            out double depDv, out double arrDv, out double burnUT, out double arrUT, out string statusMsg);
        private delegate bool CreateArrivalNodeInvoker(int nodeIndex, out string statusMsg);

        private delegate bool CompensateInvoker(int nodeIndex, out string statusMsg);
        private delegate bool SplitKicksInvoker(int nodeIndex, int desiredKicks, out string statusMsg);

        private delegate void PerfSnapshotInvoker(
            out bool masterEnabled, out bool allBurstActive, out int cachedBodies, out string soiEffectiveDesc, out bool mjPorkchopHooked,
            out long cpBurstCalls, out double cpBurstUs, out long cpStockCalls, out double cpStockUs,
            out long fcpBurstCalls, out double fcpBurstUs, out long fcpStockCalls, out double fcpStockUs,
            out long caBurstCalls, out double caBurstUs, out long caStockCalls, out double caStockUs,
            out long soiBurstCalls, out double soiBurstUs, out long soiStockCalls, out double soiStockUs,
            out long ncaBurstCalls, out double ncaBurstUs, out long ncaStockCalls, out double ncaStockUs,
            out long optRuns, out double lastOptMs,
            out long scanRuns, out double lastScanMs,
            out long rk4Runs, out double lastRk4Ms,
            out long porkGrids, out long porkCells, out double lastPorkMs);

        private Func<bool> _isLoaded, _isBurstActive, _allBurstActive, _canUndo, _canRedo;
        private Func<bool> _getExtManaged, _getMasterEnabled, _getShowGhost;
        private Action<bool> _setExtManaged, _setMasterEnabled, _setShowGhost, _setCollectTimings;
        private Func<int> _getSoiMode, _getSteeringMode;
        private Action<int> _setSoiMode, _setSteeringMode, _recordUndo;
        private Func<double> _getMaxKickSec;
        private Action<double> _setMaxKickSec;
        private Func<Vessel, int> _getPatchLimit;
        private Action<Vessel, int> _setPatchLimit;
        private Func<bool> _performUndo, _performRedo;
        private Action _resetStats, _saveSettings;

        private ArrivalInvoker _tryGetArrival;
        private FiniteInvoker _tryGetFinite;
        private AutoTuneInvoker _runAutoTune;
        private MultiScanInvoker _runMultiScan;
        private GetScanResultInvoker _getScanResult;
        private ApplyScanInvoker _applyScan;
        private LambertInvoker _solveLambert;
        private CreateArrivalNodeInvoker _createLambertArrival;
        private CompensateInvoker _runCompensate;
        private SplitKicksInvoker _runSplitKicks;
        private PerfSnapshotInvoker _getPerf;

        public MoarConicsBridge()
        {
            ResolveOnce();
        }

        private void ResolveOnce()
        {
            try
            {
                Assembly mcAsm = null;
                foreach (var la in AssemblyLoader.loadedAssemblies)
                {
                    if (la.assembly == null) continue;
                    if (string.Equals(la.assembly.GetName().Name, "MoarConics", StringComparison.Ordinal))
                    {
                        mcAsm = la.assembly;
                        break;
                    }
                }
                if (mcAsm == null) return;

                Type tApi = mcAsm.GetType("MoarConics.MoarConicsAPI");
                if (tApi == null) return;

                const BindingFlags ps = BindingFlags.Public | BindingFlags.Static;

                _isLoaded = BindGet<bool>(tApi, "IsLoaded");
                _isBurstActive = BindGet<bool>(tApi, "IsBurstActive");
                _allBurstActive = BindGet<bool>(tApi, "AllKernelsBurstActive");
                _canUndo = BindGet<bool>(tApi, "CanUndo");
                _canRedo = BindGet<bool>(tApi, "CanRedo");

                _getExtManaged = BindGet<bool>(tApi, "ExternalUiManaged");
                _setExtManaged = BindSet<bool>(tApi, "ExternalUiManaged");
                _getMasterEnabled = BindGet<bool>(tApi, "MasterEnabled");
                _setMasterEnabled = BindSet<bool>(tApi, "MasterEnabled");
                _getShowGhost = BindGet<bool>(tApi, "ShowFiniteBurnGhost");
                _setShowGhost = BindSet<bool>(tApi, "ShowFiniteBurnGhost");

                _getSoiMode = BindGet<int>(tApi, "SoiSolverMode");
                _setSoiMode = BindSet<int>(tApi, "SoiSolverMode");
                _getSteeringMode = BindGet<int>(tApi, "FiniteBurnSteeringMode");
                _setSteeringMode = BindSet<int>(tApi, "FiniteBurnSteeringMode");
                _getMaxKickSec = BindGet<double>(tApi, "MaxKickBurnSeconds");
                _setMaxKickSec = BindSet<double>(tApi, "MaxKickBurnSeconds");

                _getPatchLimit = BindMethod<Func<Vessel, int>>(tApi, "GetPatchLimit", ps);
                _setPatchLimit = BindMethod<Action<Vessel, int>>(tApi, "SetPatchLimit", ps);
                _recordUndo = BindMethod<Action<int>>(tApi, "RecordUndoBeforeEdit", ps);
                _performUndo = BindMethod<Func<bool>>(tApi, "PerformUndo", ps);
                _performRedo = BindMethod<Func<bool>>(tApi, "PerformRedo", ps);
                _setCollectTimings = BindMethod<Action<bool>>(tApi, "SetCollectDetailedTimings", ps);
                _resetStats = BindMethod<Action>(tApi, "ResetStats", ps);
                _saveSettings = BindMethod<Action>(tApi, "SaveSettings", ps);

                _tryGetArrival = BindMethod<ArrivalInvoker>(tApi, "TryGetArrivalTelemetry", ps);
                _tryGetFinite = BindMethod<FiniteInvoker>(tApi, "TryGetFiniteBurnTelemetry", ps);
                _runAutoTune = BindMethod<AutoTuneInvoker>(tApi, "RunAutoTune", ps);
                _runMultiScan = BindMethod<MultiScanInvoker>(tApi, "RunMultiOrbitScan", ps);
                _getScanResult = BindMethod<GetScanResultInvoker>(tApi, "GetScanResult", ps);
                _applyScan = BindMethod<ApplyScanInvoker>(tApi, "ApplyScanCandidate", ps);
                _solveLambert = BindMethod<LambertInvoker>(tApi, "SolveInteractiveLambert", ps);
                _createLambertArrival = BindMethod<CreateArrivalNodeInvoker>(tApi, "CreateLambertArrivalNode", ps);
                _runCompensate = BindMethod<CompensateInvoker>(tApi, "RunFiniteBurnCompensate", ps);
                _runSplitKicks = BindMethod<SplitKicksInvoker>(tApi, "RunSplitPeriapsisKicks", ps);
                _getPerf = BindMethod<PerfSnapshotInvoker>(tApi, "GetPerfSnapshot", ps);

                IsInstalled = _isLoaded != null && _tryGetArrival != null;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] MoarConicsBridge init fallback: " + ex.Message);
                IsInstalled = false;
            }
        }

        private static Func<T> BindGet<T>(Type t, string propName)
        {
            MethodInfo m = t.GetProperty(propName, BindingFlags.Public | BindingFlags.Static)?.GetGetMethod();
            return m != null ? (Func<T>)Delegate.CreateDelegate(typeof(Func<T>), m) : null;
        }

        private static Action<T> BindSet<T>(Type t, string propName)
        {
            MethodInfo m = t.GetProperty(propName, BindingFlags.Public | BindingFlags.Static)?.GetSetMethod();
            return m != null ? (Action<T>)Delegate.CreateDelegate(typeof(Action<T>), m) : null;
        }

        private static TDel BindMethod<TDel>(Type t, string methodName, BindingFlags flags) where TDel : Delegate
        {
            MethodInfo m = t.GetMethod(methodName, flags);
            return m != null ? (TDel)Delegate.CreateDelegate(typeof(TDel), m) : null;
        }

        // ==================== UI HANDOVER ====================

        public void SetLegacyUiHidden(bool hidden)
        {
            if (!IsInstalled || _setExtManaged == null) return;
            try
            {
                if (hidden)
                {
                    _uiHiddenApplied = true;
                    if (_getExtManaged == null || !_getExtManaged())
                        _setExtManaged(true);
                }
                else if (_uiHiddenApplied)
                {
                    RestoreLegacyUi();
                }
            }
            catch { }
        }

        public void RestoreLegacyUi()
        {
            if (!IsInstalled || !_uiHiddenApplied) return;
            try
            {
                _setCollectTimings?.Invoke(false);
                _setExtManaged?.Invoke(false);
            }
            catch { }
            _uiHiddenApplied = false;
        }

        // ==================== LIVE TELEMETRY POLLING ====================

        public void PollNode0(Vessel v, bool includeFiniteBurn, bool force = false)
        {
            if (!IsInstalled || v == null || v.patchedConicSolver == null || v.patchedConicSolver.maneuverNodes.Count == 0)
            {
                Arrival0 = default;
                Finite0 = default;
                return;
            }

            float now = Time.unscaledTime;
            if (!force && now - _lastPollTime < 0.09f) return;
            _lastPollTime = now;

            Arrival0 = GetArrivalTelemetry(0);
            if (includeFiniteBurn || ShowFiniteBurnGhost)
                Finite0 = GetFiniteBurnTelemetry(0);
            else
                Finite0 = default;
        }

        public bool TryGetBestBurnTiming(out double totalBurnSec, out double preBurnLeadSec)
        {
            if (Finite0.Valid && Finite0.TotalBurnSec > 0.01)
            {
                totalBurnSec = Finite0.TotalBurnSec;
                preBurnLeadSec = Finite0.PreBurnSec;
                return true;
            }
            if (Arrival0.Valid && Arrival0.BurnDurationSec > 0.01)
            {
                totalBurnSec = Arrival0.BurnDurationSec;
                preBurnLeadSec = Arrival0.PreBurnLeadSec;
                return true;
            }
            totalBurnSec = preBurnLeadSec = 0.0;
            return false;
        }

        public MoarArrivalSnapshot GetArrivalTelemetry(int nodeIndex)
        {
            if (!IsInstalled || _tryGetArrival == null) return default;
            try
            {
                if (_tryGetArrival(nodeIndex,
                    out bool hasEnc, out string body,
                    out double pe, out double ap, out double inc, out double vInf,
                    out double capC, out double capE, out double arrUt, out double sunPh,
                    out double burnDur, out double preLead, out bool fuelOk))
                {
                    return new MoarArrivalSnapshot
                    {
                        Valid = true,
                        HasEncounter = hasEnc,
                        BodyName = body ?? string.Empty,
                        PeAltitude = pe,
                        ApAltitude = ap,
                        InclinationDeg = inc,
                        VInfinity = vInf,
                        CaptureDvCircular = capC,
                        CaptureDvElliptical = capE,
                        ArrivalUT = arrUt,
                        SunPhaseDeg = sunPh,
                        BurnDurationSec = burnDur,
                        PreBurnLeadSec = preLead,
                        FuelSufficient = fuelOk
                    };
                }
            }
            catch { }
            return default;
        }

        public MoarFiniteBurnSnapshot GetFiniteBurnTelemetry(int nodeIndex)
        {
            if (!IsInstalled || _tryGetFinite == null) return default;
            try
            {
                if (_tryGetFinite(nodeIndex,
                    out double tot, out double pre, out double post,
                    out double gl, out double pe, out double ap, out double startUt,
                    out bool fuelOk, out bool impWarn, out double rk4Ms))
                {
                    return new MoarFiniteBurnSnapshot
                    {
                        Valid = true,
                        TotalBurnSec = tot,
                        PreBurnSec = pre,
                        PostBurnSec = post,
                        GravLossDv = gl,
                        PostPeAlt = pe,
                        PostApAlt = ap,
                        BurnStartUT = startUt,
                        FuelSufficient = fuelOk,
                        ImpactWarning = impWarn,
                        Rk4Ms = rk4Ms
                    };
                }
            }
            catch { }
            return default;
        }

        // ==================== SETTINGS & PATCH LIMIT & UNDO ====================

        public bool MasterEnabled
        {
            get => IsInstalled && _getMasterEnabled != null && _getMasterEnabled();
            set { if (IsInstalled) _setMasterEnabled?.Invoke(value); }
        }

        public int SoiSolverMode
        {
            get => IsInstalled && _getSoiMode != null ? _getSoiMode() : 0;
            set { if (IsInstalled) _setSoiMode?.Invoke(value); }
        }

        public bool ShowFiniteBurnGhost
        {
            get => IsInstalled && _getShowGhost != null && _getShowGhost();
            set { if (IsInstalled) _setShowGhost?.Invoke(value); }
        }

        public int FiniteBurnSteeringMode
        {
            get => IsInstalled && _getSteeringMode != null ? _getSteeringMode() : 0;
            set { if (IsInstalled) _setSteeringMode?.Invoke(value); }
        }

        public double MaxKickBurnSeconds
        {
            get => IsInstalled && _getMaxKickSec != null ? _getMaxKickSec() : 240.0;
            set { if (IsInstalled) _setMaxKickSec?.Invoke(value); }
        }

        public bool CanUndo => IsInstalled && _canUndo != null && _canUndo();
        public bool CanRedo => IsInstalled && _canRedo != null && _canRedo();

        public int GetPatchLimit(Vessel v) => IsInstalled && _getPatchLimit != null ? _getPatchLimit(v) : GameSettings.CONIC_PATCH_LIMIT;
        public void SetPatchLimit(Vessel v, int limit) { if (IsInstalled) _setPatchLimit?.Invoke(v, limit); }
        public void RecordUndoBeforeEdit(int nodeIndex) { if (IsInstalled) _recordUndo?.Invoke(nodeIndex); }
        public bool PerformUndo() => IsInstalled && _performUndo != null && _performUndo();
        public bool PerformRedo() => IsInstalled && _performRedo != null && _performRedo();
        public void SetCollectDetailedTimings(bool collect) { if (IsInstalled) _setCollectTimings?.Invoke(collect); }
        public void ResetStats() { if (IsInstalled) _resetStats?.Invoke(); }
        public void SaveSettings() { if (IsInstalled) _saveSettings?.Invoke(); }

        // ==================== SOLVER INVOCATIONS ====================

        public MoarOptimizeSnapshot RunAutoTune(
            int nodeIndex, int goalMode, CelestialBody primaryTarget, CelestialBody secondaryTarget,
            double targetPeAltMeters, double targetIncDeg, bool optimizeInc, double returnPeAltMeters, bool optimizeUT)
        {
            if (!IsInstalled || _runAutoTune == null)
                return new MoarOptimizeSnapshot { StatusMessage = "MOARCONICS UNAVAILABLE" };

            bool ok = _runAutoTune(
                nodeIndex, goalMode, primaryTarget, secondaryTarget,
                targetPeAltMeters, targetIncDeg, optimizeInc, returnPeAltMeters, optimizeUT,
                out bool hitP, out bool hitS,
                out double pe, out double inc, out double retPe, out double miss,
                out int evals, out double ms, out string msg);

            return new MoarOptimizeSnapshot
            {
                Ok = ok,
                HitPrimary = hitP,
                HitSecondary = hitS,
                AchievedPeAlt = pe,
                AchievedIncDeg = inc,
                AchievedRetPeAlt = retPe,
                AchievedMissDist = miss,
                Evals = evals,
                ElapsedMs = ms,
                StatusMessage = msg ?? string.Empty
            };
        }

        public int RunMultiOrbitScan(int nodeIndex, int maxOrbits, out string targetName, out double elapsedMs, out string statusMsg)
        {
            targetName = string.Empty;
            elapsedMs = 0.0;
            statusMsg = string.Empty;
            if (!IsInstalled || _runMultiScan == null) return 0;
            return _runMultiScan(nodeIndex, maxOrbits, out targetName, out elapsedMs, out statusMsg);
        }

        public bool GetScanResult(int index, out MoarScanCandidate cand)
        {
            cand = default;
            if (!IsInstalled || _getScanResult == null) return false;
            if (!_getScanResult(index, out int orb, out double ut, out double miss, out bool soi, out double phDv))
                return false;
            cand = new MoarScanCandidate
            {
                OrbitNumber = orb,
                ClosestUT = ut,
                MissDistance = miss,
                InsideSoi = soi,
                PhasingDv = phDv
            };
            return true;
        }

        public string ApplyScanCandidate(int nodeIndex, int resultIndex, bool applyPhasingBurn)
        {
            if (!IsInstalled || _applyScan == null) return string.Empty;
            _applyScan(nodeIndex, resultIndex, applyPhasingBurn, out string msg);
            return msg ?? string.Empty;
        }

        public MoarLambertSnapshot SolveInteractiveLambert(
            int nodeIndex, double depOffsetSec, double tofSec, int numRevs, bool applyToNode, bool recordUndo)
        {
            if (!IsInstalled || _solveLambert == null)
                return new MoarLambertSnapshot { StatusMessage = "MOARCONICS UNAVAILABLE" };

            bool ok = _solveLambert(
                nodeIndex, depOffsetSec, tofSec, numRevs, applyToNode, recordUndo,
                out double depDv, out double arrDv, out double burnUt, out double arrUt, out string msg);

            return new MoarLambertSnapshot
            {
                Valid = ok,
                DepDv = depDv,
                ArrDv = arrDv,
                BurnUT = burnUt,
                ArrUT = arrUt,
                StatusMessage = msg ?? string.Empty
            };
        }

        public bool CreateLambertArrivalNode(int nodeIndex, out string statusMsg)
        {
            statusMsg = string.Empty;
            if (!IsInstalled || _createLambertArrival == null) return false;
            return _createLambertArrival(nodeIndex, out statusMsg);
        }

        public bool RunFiniteBurnCompensate(int nodeIndex, out string statusMsg)
        {
            statusMsg = string.Empty;
            if (!IsInstalled || _runCompensate == null) return false;
            return _runCompensate(nodeIndex, out statusMsg);
        }

        public bool RunSplitPeriapsisKicks(int nodeIndex, int desiredKicks, out string statusMsg)
        {
            statusMsg = string.Empty;
            if (!IsInstalled || _runSplitKicks == null) return false;
            return _runSplitKicks(nodeIndex, desiredKicks, out statusMsg);
        }

        public MoarPerfSnapshot GetPerfSnapshot()
        {
            if (!IsInstalled || _getPerf == null) return default;
            _getPerf(
                out bool master, out bool allBurst, out int bodies, out string soi, out bool mjPork,
                out long cpBc, out double cpBu, out long cpSc, out double cpSu,
                out long fcpBc, out double fcpBu, out long fcpSc, out double fcpSu,
                out long caBc, out double caBu, out long caSc, out double caSu,
                out long soiBc, out double soiBu, out long soiSc, out double soiSu,
                out long ncaBc, out double ncaBu, out long ncaSc, out double ncaSu,
                out long optR, out double optMs,
                out long scanR, out double scanMs,
                out long rk4R, out double rk4Ms,
                out long pG, out long pC, out double pMs);

            return new MoarPerfSnapshot
            {
                MasterEnabled = master,
                AllBurstActive = allBurst,
                CachedBodies = bodies,
                SoiDesc = soi ?? "--",
                MjPorkchopHooked = mjPork,
                CpBurstCalls = cpBc, CpBurstUs = cpBu, CpStockCalls = cpSc, CpStockUs = cpSu,
                FcpBurstCalls = fcpBc, FcpBurstUs = fcpBu, FcpStockCalls = fcpSc, FcpStockUs = fcpSu,
                CaBurstCalls = caBc, CaBurstUs = caBu, CaStockCalls = caSc, CaStockUs = caSu,
                SoiBurstCalls = soiBc, SoiBurstUs = soiBu, SoiStockCalls = soiSc, SoiStockUs = soiSu,
                NcaBurstCalls = ncaBc, NcaBurstUs = ncaBu, NcaStockCalls = ncaSc, NcaStockUs = ncaSu,
                OptRuns = optR, LastOptMs = optMs,
                ScanRuns = scanR, LastScanMs = scanMs,
                Rk4Runs = rk4R, LastRk4Ms = rk4Ms,
                PorkGrids = pG, PorkCells = pC, LastPorkMs = pMs
            };
        }
    }
}
