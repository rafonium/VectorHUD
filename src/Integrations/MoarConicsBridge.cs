using System;
using System.Reflection;
using UnityEngine;
using VectorHUD.Core;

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
        public double RequestedDv;
        public double RemainingDv;
        public double AvailableDv;
        public double AchievedDv;
        public double TotalBurnSec;
        public double PreBurnSec;
        public double PostBurnSec;
        public double GravLossDv;
        public double PostPeAlt;
        public double PostApAlt;
        public double BurnStartUT;
        public bool FuelSufficient;
        public bool ImpactWarning;
        public byte ImpactKind;
        public bool EntersAtmo;
        public bool EncounterChanged;
        public bool ShouldAutoShow;
        public double Rk4Ms;
    }

    public struct MoarMapMarkers
    {
        public bool HasBurnout;
        public Vector3d BurnoutWorldPos;
        public bool HasImpact;
        public Vector3d ImpactWorldPos;
        public bool HasPreview;
        public Vector3d PreviewTipWorldPos;
    }

    public struct MoarPreviewSummary
    {
        public bool Valid;
        public int NodeCount;
        public double DepDv;
        public double ArrDv;
        public double TotalDv;
        public double TravelSec;
        public double ArrPeAlt;
        public double ArrIncDeg;
        public double ArrSunPhaseDeg;
        public double RetPeAlt;
        public double FuelMarginDv;
        public bool FuelSufficient;
        public bool HasEncounter;
        public bool HasReturnEncounter;
        public string TargetName;
        public string Summary;
    }

    public struct MoarBurnComparison
    {
        public bool Valid;
        public double SingleBurnSec;
        public double SingleGravLoss;
        public double SingleDv;
        public bool SingleFuelOk;
        public bool SingleImpact;

        public bool CompValid;
        public double CompBurnSec;
        public double CompExtraDv;
        public double CompErrDeg;

        public bool KicksValid;
        public int KickCount;
        public double KickMaxBurnSec;
        public double KickExtraTimeSec;
        public double KickGravLossEst;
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
    /// Soft-optional, zero-hard-dependency compiled-delegate Translation Layer over MoarConics.dll (v0.6+).
    /// Binds static delegates once at scene startup (0 B/frame steady-state GC), bridges VectorHUD's
    /// VesselDeltaVProvider as the single propulsion truth, and cleanly manages legacy IMGUI handover.
    /// </summary>
    public sealed class MoarConicsBridge
    {
        public bool IsInstalled { get; private set; }
        public bool IsBurstActive => _isBurstActive != null && _isBurstActive();
        public bool AllKernelsBurstActive => _allBurstActive != null && _allBurstActive();

        // Live cached snapshots for Node #0 (always updated independently of visual GhostMode)
        public MoarArrivalSnapshot Arrival0 { get; private set; }
        public MoarFiniteBurnSnapshot Finite0 { get; private set; }

        private float _lastPollTime = -10f;
        private bool _uiHiddenApplied;
        private bool _stageProviderRegistered;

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

        private delegate bool FiniteDetailsInvoker(
            int nodeIndex,
            out double reqDv, out double remDv, out double availDv, out double achievedDv,
            out double totalBurnSec, out double preBurnSec, out double postBurnSec,
            out double gravLossDv, out double postPeAlt, out double postApAlt, out double burnStartUT,
            out bool fuelSufficient, out bool impactWarning, out byte impactKind,
            out bool entersAtmo, out bool encounterChanged, out bool shouldAutoShow, out double rk4Ms);

        private delegate bool MapMarkersInvoker(
            out bool hasBurnout, out Vector3d burnoutWorldPos,
            out bool hasImpact, out Vector3d impactWorldPos,
            out bool hasPreview, out Vector3d previewTipWorldPos);

        private delegate bool PreviewSummaryInvoker(
            out int nodeCount, out double depDv, out double arrDv, out double totalDv,
            out double travelSec, out double arrPeAlt, out double arrIncDeg, out double arrSunPhaseDeg,
            out double retPeAlt, out double fuelMarginDv, out bool fuelSufficient,
            out bool hasEncounter, out bool hasReturnEncounter, out string targetName, out string summary);

        private delegate bool SmartBoundsInvoker(
            out double minDepSec, out double maxDepSec, out double minTofSec, out double maxTofSec,
            out bool isInterplanetary, out int targetKind);

        private delegate bool PreviewLambertInvoker(
            int replaceNodeIndex, double depOffsetSec, double tofSec, int numRevs, bool includeArrivalNode,
            out double depDv, out double arrDv, out double burnUT, out double arrUT, out string statusMsg);

        private delegate bool FindBestLambertInvoker(
            int replaceNodeIndex, bool fastMode, int numRevs, bool includeArrivalNode,
            double minDepSec, double maxDepSec, double minTofSec, double maxTofSec,
            out double bestDepSec, out double bestTofSec, out string statusMsg);

        private delegate bool FindMissionRouteInvoker(
            int objectiveCode, bool fastMode, double targetPeAltMeters, double targetIncDeg, bool lockInc,
            double returnPeAltMeters, CelestialBody secondaryBody, bool previewOnly, int replaceNodeIndex,
            out string statusMsg);

        private delegate bool ApplyPreviewInvoker(out string statusMsg);

        private delegate bool EvaluateBurnStrategiesInvoker(
            int nodeIndex, int desiredKicks,
            out double singleBurnSec, out double singleGravLoss, out double singleDv, out bool singleFuelOk, out bool singleImpact,
            out bool compValid, out double compBurnSec, out double compExtraDv, out double compErrDeg,
            out bool kicksValid, out int kickCount, out double kickMaxBurnSec, out double kickExtraTimeSec, out double kickGravLossEst);

        private delegate bool PreviewBurnStrategyInvoker(int nodeIndex, int strategyIdx, out string statusMsg);

        private delegate bool CreateTrimInvoker(
            double delaySec, double targetPeAltMeters, double targetIncDeg, bool lockInc, bool previewOnly, out string statusMsg);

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

        private delegate bool OrbitRenderStatsInvoker(
            out bool active, out int drawCalls, out int renderedOrbits, out int culledOrbits, out int vertexCount, out double lastRebuildMs);

        private Func<bool> _isLoaded, _isBurstActive, _allBurstActive, _canUndo, _canRedo;
        private Func<bool> _getExtManaged, _getMasterEnabled, _getShowGhost, _getForceGhostUi, _getSyncMjIgn, _getIsMjIgnSynced, _hasActivePreview;
        private Action<bool> _setExtManaged, _setMasterEnabled, _setShowGhost, _setForceGhostUi, _setSyncMjIgn, _setCollectTimings;
        private Func<int> _getSoiMode, _getGhostMode, _getActiveGhostIdx, _getSteeringMode;
        private Action<int> _setSoiMode, _setGhostMode, _setActiveGhostIdx, _setSteeringMode, _recordUndo;
        private Func<double> _getMaxKickSec;
        private Action<double> _setMaxKickSec;
        private Func<Vessel, int> _getPatchLimit;
        private Action<Vessel, int> _setPatchLimit;
        private Func<bool> _performUndo, _performRedo;
        private Action _resetStats, _saveSettings, _invalidateCaches, _cancelPreview;
        private Action<Func<Vessel, double[], double[], double[], double[], double[], int, int>> _registerStageProvider;

        private ArrivalInvoker _tryGetArrival;
        private FiniteInvoker _tryGetFinite;
        private FiniteDetailsInvoker _tryGetFiniteDetails;
        private MapMarkersInvoker _tryGetMapMarkers;
        private PreviewSummaryInvoker _getPreviewSummary;
        private SmartBoundsInvoker _computeSmartBounds;
        private PreviewLambertInvoker _previewLambert;
        private FindBestLambertInvoker _findBestLambert;
        private FindMissionRouteInvoker _findMissionRoute;
        private ApplyPreviewInvoker _applyPreview;
        private EvaluateBurnStrategiesInvoker _evalBurnStrategies;
        private PreviewBurnStrategyInvoker _previewBurnStrategy;
        private CreateTrimInvoker _createTrim;

        private AutoTuneInvoker _runAutoTune;
        private MultiScanInvoker _runMultiScan;
        private GetScanResultInvoker _getScanResult;
        private ApplyScanInvoker _applyScan;
        private LambertInvoker _solveLambert;
        private CreateArrivalNodeInvoker _createLambertArrival;
        private CompensateInvoker _runCompensate;
        private SplitKicksInvoker _runSplitKicks;
        private PerfSnapshotInvoker _getPerf;

        // Total KSP Orbit Line Overhaul delegates
        private Func<bool> _getVecOrbits, _getOrbDirFade, _getOrbAtmoClip, _getOrbBfxDim, _getOrbContractAnim, _getOrbEdgeClick, _getOrbSmartSnap, _getOrbCalmGizmo;
        private Action<bool> _setVecOrbits, _setOrbDirFade, _setOrbAtmoClip, _setOrbBfxDim, _setOrbContractAnim, _setOrbEdgeClick, _setOrbSmartSnap, _setOrbCalmGizmo;
        private Func<int> _getOrbTheme, _getOrbMnvStyle, _getOrbFbMode, _getOrbPerf, _getOrbDashScale;
        private Action<int> _setOrbTheme, _setOrbMnvStyle, _setOrbFbMode, _setOrbPerf, _setOrbDashScale;
        private Func<float> _getOrbWidth, _getOrbBgDim;
        private Action<float> _setOrbWidth, _setOrbBgDim;
        private OrbitRenderStatsInvoker _getOrbStats;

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
                _hasActivePreview = BindGet<bool>(tApi, "HasActivePreview");

                _getExtManaged = BindGet<bool>(tApi, "ExternalUiManaged");
                _setExtManaged = BindSet<bool>(tApi, "ExternalUiManaged");
                _getMasterEnabled = BindGet<bool>(tApi, "MasterEnabled");
                _setMasterEnabled = BindSet<bool>(tApi, "MasterEnabled");
                _getShowGhost = BindGet<bool>(tApi, "ShowFiniteBurnGhost");
                _setShowGhost = BindSet<bool>(tApi, "ShowFiniteBurnGhost");
                _getForceGhostUi = BindGet<bool>(tApi, "ForceShowGhostFromUi");
                _setForceGhostUi = BindSet<bool>(tApi, "ForceShowGhostFromUi");
                _getSyncMjIgn = BindGet<bool>(tApi, "SyncMechJebIgnitionTiming");
                _setSyncMjIgn = BindSet<bool>(tApi, "SyncMechJebIgnitionTiming");
                _getIsMjIgnSynced = BindGet<bool>(tApi, "IsMechJebIgnitionSynced");

                _getSoiMode = BindGet<int>(tApi, "SoiSolverMode");
                _setSoiMode = BindSet<int>(tApi, "SoiSolverMode");
                _getGhostMode = BindGet<int>(tApi, "GhostMode");
                _setGhostMode = BindSet<int>(tApi, "GhostMode");
                _getActiveGhostIdx = BindGet<int>(tApi, "ActiveGhostNodeIndex");
                _setActiveGhostIdx = BindSet<int>(tApi, "ActiveGhostNodeIndex");
                _getSteeringMode = BindGet<int>(tApi, "FiniteBurnSteeringMode");
                _setSteeringMode = BindSet<int>(tApi, "FiniteBurnSteeringMode");
                _getMaxKickSec = BindGet<double>(tApi, "MaxKickBurnSeconds");
                _setMaxKickSec = BindSet<double>(tApi, "MaxKickBurnSeconds");

                _registerStageProvider = BindMethod<Action<Func<Vessel, double[], double[], double[], double[], double[], int, int>>>(tApi, "RegisterExternalStageProvider", ps);
                _invalidateCaches = BindMethod<Action>(tApi, "InvalidateVesselCaches", ps);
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
                _tryGetFiniteDetails = BindMethod<FiniteDetailsInvoker>(tApi, "TryGetFiniteBurnDetails", ps);
                _tryGetMapMarkers = BindMethod<MapMarkersInvoker>(tApi, "TryGetMapMarkerWorldPositions", ps);

                _getPreviewSummary = BindMethod<PreviewSummaryInvoker>(tApi, "GetPreviewSummary", ps);
                _computeSmartBounds = BindMethod<SmartBoundsInvoker>(tApi, "ComputeSmartLambertBounds", ps);
                _previewLambert = BindMethod<PreviewLambertInvoker>(tApi, "PreviewInteractiveLambert", ps);
                _findBestLambert = BindMethod<FindBestLambertInvoker>(tApi, "FindBestLambertWindow", ps);
                _findMissionRoute = BindMethod<FindMissionRouteInvoker>(tApi, "FindMissionRoute", ps);
                _applyPreview = BindMethod<ApplyPreviewInvoker>(tApi, "ApplyPreview", ps);
                _cancelPreview = BindMethod<Action>(tApi, "CancelPreview", ps);

                _evalBurnStrategies = BindMethod<EvaluateBurnStrategiesInvoker>(tApi, "EvaluateBurnStrategies", ps);
                _previewBurnStrategy = BindMethod<PreviewBurnStrategyInvoker>(tApi, "PreviewBurnStrategy", ps);
                _createTrim = BindMethod<CreateTrimInvoker>(tApi, "CreatePostBurnTrimNode", ps);

                _runAutoTune = BindMethod<AutoTuneInvoker>(tApi, "RunAutoTune", ps);
                _runMultiScan = BindMethod<MultiScanInvoker>(tApi, "RunMultiOrbitScan", ps);
                _getScanResult = BindMethod<GetScanResultInvoker>(tApi, "GetScanResult", ps);
                _applyScan = BindMethod<ApplyScanInvoker>(tApi, "ApplyScanCandidate", ps);
                _solveLambert = BindMethod<LambertInvoker>(tApi, "SolveInteractiveLambert", ps);
                _createLambertArrival = BindMethod<CreateArrivalNodeInvoker>(tApi, "CreateLambertArrivalNode", ps);
                _runCompensate = BindMethod<CompensateInvoker>(tApi, "RunFiniteBurnCompensate", ps);
                _runSplitKicks = BindMethod<SplitKicksInvoker>(tApi, "RunSplitPeriapsisKicks", ps);
                _getPerf = BindMethod<PerfSnapshotInvoker>(tApi, "GetPerfSnapshot", ps);

                // Orbit Line Overhaul bindings
                _getVecOrbits = BindGet<bool>(tApi, "EnableVectorOrbitLines");
                _setVecOrbits = BindSet<bool>(tApi, "EnableVectorOrbitLines");
                _getOrbTheme = BindGet<int>(tApi, "OrbitTheme");
                _setOrbTheme = BindSet<int>(tApi, "OrbitTheme");
                _getOrbMnvStyle = BindGet<int>(tApi, "ManeuverLineStyle");
                _setOrbMnvStyle = BindSet<int>(tApi, "ManeuverLineStyle");
                _getOrbFbMode = BindGet<int>(tApi, "FiniteBurnDisplayMode");
                _setOrbFbMode = BindSet<int>(tApi, "FiniteBurnDisplayMode");
                _getOrbPerf = BindGet<int>(tApi, "OrbitPerfMode");
                _setOrbPerf = BindSet<int>(tApi, "OrbitPerfMode");
                _getOrbDashScale = BindGet<int>(tApi, "OrbitDashScale");
                _setOrbDashScale = BindSet<int>(tApi, "OrbitDashScale");
                _getOrbWidth = BindGet<float>(tApi, "OrbitWidthScale");
                _setOrbWidth = BindSet<float>(tApi, "OrbitWidthScale");
                _getOrbBgDim = BindGet<float>(tApi, "BackgroundOrbitDim");
                _setOrbBgDim = BindSet<float>(tApi, "BackgroundOrbitDim");
                _getOrbDirFade = BindGet<bool>(tApi, "OrbitDirectionalFade");
                _setOrbDirFade = BindSet<bool>(tApi, "OrbitDirectionalFade");
                _getOrbAtmoClip = BindGet<bool>(tApi, "OrbitAtmoHandoff");
                _setOrbAtmoClip = BindSet<bool>(tApi, "OrbitAtmoHandoff");
                _getOrbBfxDim = BindGet<bool>(tApi, "OrbitBodyFixedDim");
                _setOrbBfxDim = BindSet<bool>(tApi, "OrbitBodyFixedDim");
                _getOrbContractAnim = BindGet<bool>(tApi, "OrbitContractAnimated");
                _setOrbContractAnim = BindSet<bool>(tApi, "OrbitContractAnimated");
                _getOrbEdgeClick = BindGet<bool>(tApi, "OrbitEdgeOnClickFix");
                _setOrbEdgeClick = BindSet<bool>(tApi, "OrbitEdgeOnClickFix");
                _getOrbSmartSnap = BindGet<bool>(tApi, "OrbitSmartSnap");
                _setOrbSmartSnap = BindSet<bool>(tApi, "OrbitSmartSnap");
                _getOrbCalmGizmo = BindGet<bool>(tApi, "OrbitCalmGizmo");
                _setOrbCalmGizmo = BindSet<bool>(tApi, "OrbitCalmGizmo");
                _getOrbStats = BindMethod<OrbitRenderStatsInvoker>(tApi, "TryGetOrbitRenderStats", ps);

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

        // ==================== PROPULSION SYNC & UI HANDOVER ====================

        public void BindDeltaVProvider(VesselDeltaVProvider dv)
        {
            if (!IsInstalled || _registerStageProvider == null || dv == null) return;
            try
            {
                _registerStageProvider(dv.ExportStagesForMoarConics);
                _stageProviderRegistered = true;
            }
            catch { }
        }

        public void UnbindDeltaVProvider()
        {
            if (!IsInstalled || !_stageProviderRegistered || _registerStageProvider == null) return;
            try
            {
                _registerStageProvider(null);
                _stageProviderRegistered = false;
            }
            catch { }
        }

        public void InvalidateVesselCaches()
        {
            if (IsInstalled) _invalidateCaches?.Invoke();
            _lastPollTime = -10f;
        }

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
                _cancelPreview?.Invoke();
                _setForceGhostUi?.Invoke(false);
                _setCollectTimings?.Invoke(false);
                _setExtManaged?.Invoke(false);
            }
            catch { }
            _uiHiddenApplied = false;
        }

        // ==================== LIVE TELEMETRY POLLING (DECOUPLED FROM GHOST MODE) ====================

        public void PollNode0(Vessel v, bool includeFiniteBurn = true, bool force = false)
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

            // Always refresh both Arrival0 and Finite0 independently of visual GhostMode
            // (Slot 0 in MoarConics is dirty-cached -> 0.00 ms steady-state, never mutates SelectedNodeIndex!)
            Arrival0 = GetArrivalTelemetry(0);
            Finite0 = GetFiniteBurnTelemetry(0);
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
            if (!IsInstalled) return default;
            try
            {
                if (_tryGetFiniteDetails != null)
                {
                    if (_tryGetFiniteDetails(nodeIndex,
                        out double reqDv, out double remDv, out double availDv, out double achDv,
                        out double tot, out double pre, out double post,
                        out double gl, out double pe, out double ap, out double startUt,
                        out bool fuelOk, out bool impWarn, out byte impKind,
                        out bool entersAtmo, out bool encChanged, out bool shouldAuto, out double rk4Ms))
                    {
                        return new MoarFiniteBurnSnapshot
                        {
                            Valid = true,
                            RequestedDv = reqDv,
                            RemainingDv = remDv,
                            AvailableDv = availDv,
                            AchievedDv = achDv,
                            TotalBurnSec = tot,
                            PreBurnSec = pre,
                            PostBurnSec = post,
                            GravLossDv = gl,
                            PostPeAlt = pe,
                            PostApAlt = ap,
                            BurnStartUT = startUt,
                            FuelSufficient = fuelOk,
                            ImpactWarning = impWarn,
                            ImpactKind = impKind,
                            EntersAtmo = entersAtmo,
                            EncounterChanged = encChanged,
                            ShouldAutoShow = shouldAuto,
                            Rk4Ms = rk4Ms
                        };
                    }
                    return default;
                }

                if (_tryGetFinite != null && _tryGetFinite(nodeIndex,
                    out double totL, out double preL, out double postL,
                    out double glL, out double peL, out double apL, out double startUtL,
                    out bool fuelOkL, out bool impWarnL, out double rk4MsL))
                {
                    return new MoarFiniteBurnSnapshot
                    {
                        Valid = true,
                        TotalBurnSec = totL,
                        PreBurnSec = preL,
                        PostBurnSec = postL,
                        GravLossDv = glL,
                        PostPeAlt = peL,
                        PostApAlt = apL,
                        BurnStartUT = startUtL,
                        FuelSufficient = fuelOkL,
                        ImpactWarning = impWarnL,
                        Rk4Ms = rk4MsL
                    };
                }
            }
            catch { }
            return default;
        }

        public bool TryGetMapMarkers(out MoarMapMarkers markers)
        {
            markers = default;
            if (!IsInstalled || _tryGetMapMarkers == null) return false;
            try
            {
                if (_tryGetMapMarkers(
                    out bool hb, out Vector3d bp,
                    out bool hi, out Vector3d ip,
                    out bool hp, out Vector3d pp))
                {
                    markers = new MoarMapMarkers
                    {
                        HasBurnout = hb,
                        BurnoutWorldPos = bp,
                        HasImpact = hi,
                        ImpactWorldPos = ip,
                        HasPreview = hp,
                        PreviewTipWorldPos = pp
                    };
                    return true;
                }
            }
            catch { }
            return false;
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

        /// <summary>0 = Auto (Smart), 1 = Always On, 2 = Off.</summary>
        public int GhostMode
        {
            get => IsInstalled && _getGhostMode != null ? _getGhostMode() : (ShowFiniteBurnGhost ? 1 : 2);
            set
            {
                if (!IsInstalled) return;
                if (_setGhostMode != null) _setGhostMode(value);
                else _setShowGhost?.Invoke(value != 2);
            }
        }

        public bool ShowFiniteBurnGhost
        {
            get => IsInstalled && _getShowGhost != null && _getShowGhost();
            set { if (IsInstalled) _setShowGhost?.Invoke(value); }
        }

        public bool ForceShowGhostFromUi
        {
            get => IsInstalled && _getForceGhostUi != null && _getForceGhostUi();
            set { if (IsInstalled) _setForceGhostUi?.Invoke(value); }
        }

        public int ActiveGhostNodeIndex
        {
            get => IsInstalled && _getActiveGhostIdx != null ? _getActiveGhostIdx() : 0;
            set { if (IsInstalled) _setActiveGhostIdx?.Invoke(Math.Max(0, value)); }
        }

        public bool SyncMechJebIgnitionTiming
        {
            get => IsInstalled && _getSyncMjIgn != null && _getSyncMjIgn();
            set { if (IsInstalled) _setSyncMjIgn?.Invoke(value); }
        }

        public bool IsMechJebIgnitionSynced => IsInstalled && _getIsMjIgnSynced != null && _getIsMjIgnSynced();
        public bool HasActivePreview => IsInstalled && _hasActivePreview != null && _hasActivePreview();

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

        // ==================== NON-DESTRUCTIVE PREVIEW, ROUTE FINDER & BURN OPTIMIZER ====================

        public MoarPreviewSummary GetPreviewSummary()
        {
            if (!IsInstalled || _getPreviewSummary == null) return default;
            if (!_getPreviewSummary(
                out int nc, out double dep, out double arr, out double tot,
                out double trv, out double pe, out double inc, out double sun,
                out double retPe, out double margin, out bool fuelOk,
                out bool hasEnc, out bool hasRet, out string tgt, out string sum))
                return default;

            return new MoarPreviewSummary
            {
                Valid = true,
                NodeCount = nc,
                DepDv = dep,
                ArrDv = arr,
                TotalDv = tot,
                TravelSec = trv,
                ArrPeAlt = pe,
                ArrIncDeg = inc,
                ArrSunPhaseDeg = sun,
                RetPeAlt = retPe,
                FuelMarginDv = margin,
                FuelSufficient = fuelOk,
                HasEncounter = hasEnc,
                HasReturnEncounter = hasRet,
                TargetName = tgt ?? string.Empty,
                Summary = sum ?? string.Empty
            };
        }

        public bool ComputeSmartLambertBounds(
            out double minDepSec, out double maxDepSec, out double minTofSec, out double maxTofSec,
            out bool isInterplanetary, out int targetKind)
        {
            minDepSec = 120.0; maxDepSec = 14400.0; minTofSec = 600.0; maxTofSec = 21600.0;
            isInterplanetary = false; targetKind = 0;
            if (!IsInstalled || _computeSmartBounds == null) return false;
            return _computeSmartBounds(out minDepSec, out maxDepSec, out minTofSec, out maxTofSec, out isInterplanetary, out targetKind);
        }

        public MoarLambertSnapshot PreviewInteractiveLambert(
            int replaceNodeIndex, double depOffsetSec, double tofSec, int numRevs, bool includeArrivalNode)
        {
            if (!IsInstalled || _previewLambert == null)
                return new MoarLambertSnapshot { StatusMessage = "SOLVER UNAVAILABLE" };

            bool ok = _previewLambert(
                replaceNodeIndex, depOffsetSec, tofSec, numRevs, includeArrivalNode,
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

        public bool FindBestLambertWindow(
            int replaceNodeIndex, bool fastMode, int numRevs, bool includeArrivalNode,
            double minDepSec, double maxDepSec, double minTofSec, double maxTofSec,
            out double bestDepSec, out double bestTofSec, out string statusMsg)
        {
            bestDepSec = minDepSec; bestTofSec = minTofSec; statusMsg = string.Empty;
            if (!IsInstalled || _findBestLambert == null) return false;
            return _findBestLambert(
                replaceNodeIndex, fastMode, numRevs, includeArrivalNode,
                minDepSec, maxDepSec, minTofSec, maxTofSec,
                out bestDepSec, out bestTofSec, out statusMsg);
        }

        public bool FindMissionRoute(
            int objectiveCode, bool fastMode, double targetPeAltMeters, double targetIncDeg, bool lockInc,
            double returnPeAltMeters, CelestialBody secondaryBody, bool previewOnly, int replaceNodeIndex,
            out string statusMsg)
        {
            statusMsg = string.Empty;
            if (!IsInstalled || _findMissionRoute == null) return false;
            return _findMissionRoute(
                objectiveCode, fastMode, targetPeAltMeters, targetIncDeg, lockInc,
                returnPeAltMeters, secondaryBody, previewOnly, replaceNodeIndex, out statusMsg);
        }

        public bool ApplyPreview(out string statusMsg)
        {
            statusMsg = string.Empty;
            if (!IsInstalled || _applyPreview == null) return false;
            return _applyPreview(out statusMsg);
        }

        public void CancelPreview()
        {
            if (IsInstalled) _cancelPreview?.Invoke();
        }

        public MoarBurnComparison EvaluateBurnStrategies(int nodeIndex, int desiredKicks)
        {
            if (!IsInstalled || _evalBurnStrategies == null) return default;
            if (!_evalBurnStrategies(nodeIndex, desiredKicks,
                out double sB, out double sG, out double sD, out bool sF, out bool sI,
                out bool cV, out double cB, out double cEx, out double cEr,
                out bool kV, out int kC, out double kM, out double kEx, out double kG))
                return default;

            return new MoarBurnComparison
            {
                Valid = true,
                SingleBurnSec = sB,
                SingleGravLoss = sG,
                SingleDv = sD,
                SingleFuelOk = sF,
                SingleImpact = sI,
                CompValid = cV,
                CompBurnSec = cB,
                CompExtraDv = cEx,
                CompErrDeg = cEr,
                KicksValid = kV,
                KickCount = kC,
                KickMaxBurnSec = kM,
                KickExtraTimeSec = kEx,
                KickGravLossEst = kG
            };
        }

        public bool PreviewBurnStrategy(int nodeIndex, int strategyIdx, out string statusMsg)
        {
            statusMsg = string.Empty;
            if (!IsInstalled || _previewBurnStrategy == null) return false;
            return _previewBurnStrategy(nodeIndex, strategyIdx, out statusMsg);
        }

        public bool CreatePostBurnTrimNode(
            double delaySec, double targetPeAltMeters, double targetIncDeg, bool lockInc, bool previewOnly, out string statusMsg)
        {
            statusMsg = string.Empty;
            if (!IsInstalled || _createTrim == null) return false;
            return _createTrim(delaySec, targetPeAltMeters, targetIncDeg, lockInc, previewOnly, out statusMsg);
        }

        // ==================== LEGACY SOLVER INVOCATIONS ====================

        public MoarOptimizeSnapshot RunAutoTune(
            int nodeIndex, int goalMode, CelestialBody primaryTarget, CelestialBody secondaryTarget,
            double targetPeAltMeters, double targetIncDeg, bool optimizeInc, double returnPeAltMeters, bool optimizeUT)
        {
            if (!IsInstalled || _runAutoTune == null)
                return new MoarOptimizeSnapshot { StatusMessage = "SOLVER UNAVAILABLE" };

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
                return new MoarLambertSnapshot { StatusMessage = "SOLVER UNAVAILABLE" };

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

        // ==================== TOTAL KSP ORBIT LINE OVERHAUL CONTROLS ====================

        public bool HasOrbitOverhaulApi => IsInstalled && _getVecOrbits != null;

        public bool EnableVectorOrbitLines
        {
            get => IsInstalled && _getVecOrbits != null && _getVecOrbits();
            set { if (IsInstalled) _setVecOrbits?.Invoke(value); }
        }

        public int OrbitTheme
        {
            get => IsInstalled && _getOrbTheme != null ? _getOrbTheme() : 0;
            set { if (IsInstalled) _setOrbTheme?.Invoke(value); }
        }

        public int ManeuverLineStyle
        {
            get => IsInstalled && _getOrbMnvStyle != null ? _getOrbMnvStyle() : 0;
            set { if (IsInstalled) _setOrbMnvStyle?.Invoke(value); }
        }

        public int FiniteBurnDisplayMode
        {
            get => IsInstalled && _getOrbFbMode != null ? _getOrbFbMode() : 0;
            set { if (IsInstalled) _setOrbFbMode?.Invoke(value); }
        }

        public int OrbitPerfMode
        {
            get => IsInstalled && _getOrbPerf != null ? _getOrbPerf() : 0;
            set { if (IsInstalled) _setOrbPerf?.Invoke(value); }
        }

        public int OrbitDashScale
        {
            get => IsInstalled && _getOrbDashScale != null ? _getOrbDashScale() : 1;
            set { if (IsInstalled) _setOrbDashScale?.Invoke(value); }
        }

        public float OrbitWidthScale
        {
            get => IsInstalled && _getOrbWidth != null ? _getOrbWidth() : 1.0f;
            set { if (IsInstalled) _setOrbWidth?.Invoke(value); }
        }

        public float BackgroundOrbitDim
        {
            get => IsInstalled && _getOrbBgDim != null ? _getOrbBgDim() : 0.48f;
            set { if (IsInstalled) _setOrbBgDim?.Invoke(value); }
        }

        public bool OrbitDirectionalFade
        {
            get => !IsInstalled || _getOrbDirFade == null || _getOrbDirFade();
            set { if (IsInstalled) _setOrbDirFade?.Invoke(value); }
        }

        public bool OrbitAtmoHandoff
        {
            get => !IsInstalled || _getOrbAtmoClip == null || _getOrbAtmoClip();
            set { if (IsInstalled) _setOrbAtmoClip?.Invoke(value); }
        }

        public bool OrbitBodyFixedDim
        {
            get => !IsInstalled || _getOrbBfxDim == null || _getOrbBfxDim();
            set { if (IsInstalled) _setOrbBfxDim?.Invoke(value); }
        }

        public bool OrbitContractAnimated
        {
            get => !IsInstalled || _getOrbContractAnim == null || _getOrbContractAnim();
            set { if (IsInstalled) _setOrbContractAnim?.Invoke(value); }
        }

        public bool OrbitEdgeOnClickFix
        {
            get => !IsInstalled || _getOrbEdgeClick == null || _getOrbEdgeClick();
            set { if (IsInstalled) _setOrbEdgeClick?.Invoke(value); }
        }

        public bool OrbitSmartSnap
        {
            get => !IsInstalled || _getOrbSmartSnap == null || _getOrbSmartSnap();
            set { if (IsInstalled) _setOrbSmartSnap?.Invoke(value); }
        }

        public bool OrbitCalmGizmo
        {
            get => !IsInstalled || _getOrbCalmGizmo == null || _getOrbCalmGizmo();
            set { if (IsInstalled) _setOrbCalmGizmo?.Invoke(value); }
        }

        public bool TryGetOrbitRenderStats(
            out bool active, out int drawCalls, out int renderedOrbits, out int culledOrbits, out int vertexCount, out double lastRebuildMs)
        {
            active = false;
            drawCalls = renderedOrbits = culledOrbits = vertexCount = 0;
            lastRebuildMs = 0.0;
            if (!IsInstalled || _getOrbStats == null) return false;
            return _getOrbStats(out active, out drawCalls, out renderedOrbits, out culledOrbits, out vertexCount, out lastRebuildMs);
        }
    }
}
