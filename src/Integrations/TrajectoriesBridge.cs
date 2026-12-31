using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace VectorHUD.Integrations
{
    public enum TrajectoryBackendKind
    {
        None = 0,
        VectorTrajectories = 1,
        LegacyTrajectories = 2
    }

    public struct LandingSitePreset
    {
        public string Name;
        public double Lat;
        public double Lon;
        public bool HasRunwayHeading;
        public double HeadingDeg;
    }

    public struct DescentBandReadout
    {
        public double DisplayDeg;
        public bool Horizon;
        public bool Retrograde;
    }

    /// <summary>
    /// Dual-backend soft-optional Translation Layer for atmospheric & vacuum trajectory prediction:
    /// 1. Preferred: VectorTrajectories (0.00 ms main-thread background RK4 + FARRedux KSPBurst snapshots, 0 B GC compiled delegates).
    /// 2. Fallback: Classic Trajectories.dll v2.4.x (with safe suppression of legacy DialogGUI and stock NavBall sprite bleed-through).
    /// Zero hard DLL dependencies!
    /// </summary>
    public sealed class TrajectoriesBridge
    {
        public TrajectoryBackendKind Backend { get; private set; } = TrajectoryBackendKind.None;
        public bool IsInstalled => Backend != TrajectoryBackendKind.None;
        public string BackendDisplayName => Backend == TrajectoryBackendKind.VectorTrajectories
            ? "V-TRAJ"
            : (Backend == TrajectoryBackendKind.LegacyTrajectories ? "TRAJ 2.4" : "NONE");

        // Live polled telemetry (0 B GC in VectorTrajectories mode)
        public bool HasImpact { get; private set; }
        public bool IsAtmoImpact { get; private set; }
        public bool HasAtmoEntry { get; private set; }
        public double AtmoEntryUT { get; private set; }
        public double TimeToAtmoEntry => HasAtmoEntry ? Math.Max(0.0, AtmoEntryUT - Planetarium.GetUniversalTime()) : 0.0;
        public double TimeTillImpact { get; private set; }
        public double ImpactLat { get; private set; }
        public double ImpactLon { get; private set; }
        public double ImpactVertSpd { get; private set; }
        public double ImpactHorizSpd { get; private set; }
        public float MaxGForce { get; private set; }

        public bool HasTarget { get; private set; }
        public string TargetBodyName { get; private set; } = string.Empty;
        public double TargetLat { get; private set; }
        public double TargetLon { get; private set; }
        public double TargetDistMeters { get; private set; }
        public double TargetNorthMeters { get; private set; }
        public double TargetEastMeters { get; private set; }

        public bool HasNavGuidance { get; private set; }
        public Vector3 PlannedDir { get; private set; }
        public Vector3 CorrectedDir { get; private set; }

        public string AeroModelName { get; private set; } = "--";
        public double SolveMs { get; private set; }
        public int ErrorCount { get; private set; }

        // Bank-angle / NASA FNPEG Energy Management telemetry (populated at 0 B GC when VectorTrajectories v0.2+ is active)
        public bool HasBankSolver => _vtSetBankConfig != null && _vtBankTelemetry != null;
        public bool HasEnergySolver => _vtSetEnergyConfig != null && _vtEnergyTelemetry != null;
        public bool HasSolvedBank { get; private set; }
        public double SolvedBankDeg { get; private set; }
        public double SolvedBankFDeg { get; private set; }
        public double SolvedAoATrimDeg { get; private set; }
        public double CommandedAoADeg { get; private set; }
        public double DownrangeErrMeters { get; private set; }
        public double CrossrangeErrMeters { get; private set; }
        public double PeakHeatNorm { get; private set; }
        public double CorridorMarginPct { get; private set; } = 50.0;
        public bool PathConstraintActive { get; private set; }
        public double AeroDragBias { get; private set; } = 1.0;
        public double AeroLiftBias { get; private set; } = 1.0;

        // Auto-characterized Polar telemetry
        public bool HasPolar { get; private set; }
        public double BestLdAoADeg { get; private set; } = 15.0;
        public double HypersonicLD { get; private set; }
        public double SupersonicLD { get; private set; }
        public double BallisticCoeff { get; private set; }
        public double EstMaxCrossrangeKm { get; private set; }
        public int NaturalLiftSign { get; private set; } = 1;

        // Predicted Roll Reversals & Corridor samples
        public int ReversalCount { get; private set; }
        public double NextReversalUT { get; private set; }
        public double NextReversalMach { get; private set; }
        public int CorridorSampleCount { get; private set; }

        // Multi-Orbit Deorbit Plan summary (polled only when PLAN tab is open or computing!)
        public bool PlanComputing { get; private set; }
        public bool PlanValid { get; private set; }
        public int PlanStatusCode { get; private set; }
        public string PlanStatusSummary { get; private set; } = "IDLE";
        public int PlanSelectedPass { get; private set; }
        public int PlanTotalPasses { get; private set; }
        public double PlanBurnUT { get; private set; }
        public Vector3d PlanBurnDvNode { get; private set; }
        public double PlanUsedDv { get; private set; }
        public double PlanMinReqDv { get; private set; }
        public double PlanPostBurnMass { get; private set; }
        public double PlanEntryUT { get; private set; }
        public double PlanImpactUT { get; private set; }
        public double PlanEntryGammaDeg { get; private set; }
        public double PlanNomBank0Deg { get; private set; }
        public double PlanNomBankFDeg { get; private set; }
        public double PlanCorridorMarginPct { get; private set; }
        public double PlanPeakG { get; private set; }
        public double PlanPeakHeatNorm { get; private set; }
        public double PlanMissMeters { get; private set; }
        public double PlanMaxCrossrangeKm { get; private set; }
        public int PlanReversalCount { get; private set; }
        public double PlanSolveMs { get; private set; }
        public int PlanNodeCount { get; private set; } = 1;
        public double PlanNode1UT { get; private set; }
        public Vector3d PlanNode1Dv { get; private set; }
        public double PlanNode2UT { get; private set; }
        public Vector3d PlanNode2Dv { get; private set; }
        public double PlanRetroDv { get; private set; }
        public double PlanNormalDv { get; private set; }

        private float _lastPollTime = -10f;

        // ==================== VectorTrajectories compiled delegates ====================
        private delegate bool VtTelemetryInvoker(
            out bool hasImpact, out bool isAtmoImpact, out double timeTillImpact,
            out double impactLat, out double impactLon, out double impactVertSpd, out double impactHorizSpd, out float maxGForce,
            out bool hasTarget, out double targetLat, out double targetLon,
            out double targetDistMeters, out double targetNorthMeters, out double targetEastMeters,
            out bool hasNavGuidance, out Vector3 plannedDir, out Vector3 correctedDir,
            out string aeroModelName, out double solveMs, out int errorCount);

        private delegate bool VtAtmoEntryInvoker(out double entryUT);
        private delegate bool VtGetBandInvoker(int index, out double deg, out bool horizon, out bool retro);
        private delegate void VtSetBandInvoker(int index, double deg, bool horizon, bool retro);
        private delegate void VtSetBankConfigInvoker(bool enabled, double maxBankDeg, double fixedBankDeg, bool invertLift, double terminalCutoffMach);
        private delegate bool VtBankTelemetryInvoker(out bool hasSolvedBank, out double solvedBankDeg, out double downrangeErrMeters, out double crossrangeErrMeters);

        private delegate void VtSetEnergyConfigInvoker(
            bool enabled, bool useAutoAoASchedule, int vehicleClass, double maxAoADeg,
            double maxBankDeg, double fixedBankDeg, double corridorDeg, double rollRateDegSec,
            double maxGLimit, double taemDistMeters, double taemCutoffMach,
            bool invertLift, bool enableOnlineBias, bool enableAoAMod, bool showFootprint, int initialBankSign);

        private delegate bool VtEnergyTelemetryInvoker(
            out bool hasSolvedBank, out double solvedBank0Deg, out double solvedBankFDeg, out double solvedAoATrimDeg, out double commandedAoADeg,
            out double downrangeErrMeters, out double crossrangeErrMeters, out double peakHeatNorm, out double corridorMarginPct, out bool pathConstraintActive,
            out double aeroDragBias, out double aeroLiftBias, out bool hasPolar, out double bestLdAoADeg, out double hypersonicLD, out double supersonicLD,
            out double ballisticCoeff, out double estMaxCrossrangeKm, out int naturalLiftSign, out int reversalCount, out double nextReversalUT,
            out double nextReversalMach, out int corridorSampleCount);

        private delegate bool VtCorridorSampleInvoker(
            int index, out float velocity, out float altitude, out float dragG, out float heatNorm,
            out float bankDeg, out float aoaDeg, out float equilAlt, out float thermalFloorAlt);

        private delegate bool VtReversalEventInvoker(int index, out double ut, out double mach, out double alt, out int newSign);
        private delegate bool VtRequestPlanInvoker(double budgetDv, int dvMode, int maxOrbits, int forcedOrbitIndex, double activeStageIspVac, double availableDv);
        private delegate bool VtRequestPlanSmartInvoker(double budgetDv, int dvMode, int searchMode, int maxOrbits, int forcedOrbitIndex, int maxNodes, double activeStageIspVac, double availableDv);
        private delegate bool VtPlotPlanNodeInvoker(bool clearExistingNodes);
        private delegate bool VtPlanNodesInvoker(out int nodeCount, out double node1UT, out Vector3d node1Dv, out double node2UT, out Vector3d node2Dv, out double retroDv, out double normalDv);
        private delegate bool VtEvalSchedAoAInvoker(Vessel v, out double aoaRad);

        private delegate bool VtPlanSummaryInvoker(
            out bool isComputing, out bool valid, out int statusCode, out string statusSummary,
            out int selectedPass, out int totalPasses, out double burnUT, out Vector3d burnDvNode,
            out double usedDv, out double minReqDv, out double postBurnMass, out double entryUT, out double impactUT,
            out double entryGammaDeg, out double nomBank0Deg, out double nomBankFDeg, out double corridorMarginPct,
            out double peakG, out double peakHeatNorm, out double missMeters, out double maxCrossrangeKm,
            out int reversalCount, out double solveMs);

        private delegate void VtSetTerminalOverlayInvoker(
            bool active, int bodyIndex,
            double rwyStartLat, double rwyStartLon, double rwyStartAlt,
            double rwyEndLat, double rwyEndLon, double rwyEndAlt,
            double hacCenterLat, double hacCenterLon, double hacRadiusMeters,
            double fafLat, double fafLon, double fafAlt,
            double wp1Lat, double wp1Lon, double wp1Alt,
            double glideslopeDeg, bool activeEndB);

        private Func<bool> _vtIsActive;
        private VtTelemetryInvoker _vtTelemetry;
        private VtAtmoEntryInvoker _vtAtmoEntry;
        private VtGetBandInvoker _vtGetBand;
        private VtSetBandInvoker _vtSetBand;
        private VtSetBankConfigInvoker _vtSetBankConfig;
        private VtBankTelemetryInvoker _vtBankTelemetry;
        private VtSetEnergyConfigInvoker _vtSetEnergyConfig;
        private VtEnergyTelemetryInvoker _vtEnergyTelemetry;
        private VtCorridorSampleInvoker _vtCorridorSample;
        private VtReversalEventInvoker _vtReversalEvent;
        private VtReversalEventInvoker _vtPlanReversal;
        private VtRequestPlanInvoker _vtRequestPlan;
        private VtRequestPlanSmartInvoker _vtRequestPlanSmart;
        private VtPlotPlanNodeInvoker _vtPlotPlanNode;
        private VtPlanSummaryInvoker _vtPlanSummary;
        private VtPlanNodesInvoker _vtPlanNodes;
        private VtEvalSchedAoAInvoker _vtEvalSchedAoA;
        private VtSetTerminalOverlayInvoker _vtSetTerminalOverlay;
        private Action _vtResetAeroBias, _vtClearPlan;
        private PropertyInfo _vtDisplay, _vtFlight, _vtFixed, _vtComplete, _vtCache, _vtAutoUpd, _vtDefRetro, _vtStep, _vtMaxPatch;
        private PropertyInfo _vtIsPro, _vtIsRetro;
        private Action _vtSetPro, _vtSetRetro, _vtTgtKsc, _vtTgtImp, _vtTgtVes, _vtTgtWp, _vtTgtClear, _vtRecalc;
        private Action<double, double> _vtTgtLatLon;
        private Func<string> _vtTgtBodyName;

        // ==================== Legacy Trajectories.dll reflection handles ====================
        private Type _lgApi, _lgSettings, _lgTrajectory, _lgDescent, _lgTarget, _lgMainGui, _lgNavOverlay;
        private PropertyInfo _lgDisp, _lgDispFlight, _lgFixed, _lgComplete, _lgUseCache, _lgAutoUpd, _lgDefRetro, _lgStep, _lgMaxPatch, _lgMainGuiOn;
        private PropertyInfo _lgAeroName, _lgMaxAccel, _lgCompTime, _lgErrCount, _lgPatches;
        private PropertyInfo _lgPatchIsAtmo, _lgPatchStartState, _lgStateTime;
        private PropertyInfo _lgProEntry, _lgRetroEntry;
        private MethodInfo _lgGetTimeImp, _lgGetImpPos, _lgGetImpVel, _lgHasTgt, _lgGetTgt, _lgSetTgt, _lgClearTgt, _lgPlanned, _lgCorrected, _lgResetDesc;
        private MethodInfo _lgOnClickDisp, _lgOnClickTgtImp, _lgOnClickTgtKsc, _lgOnClickTgtVes, _lgOnClickTgtWp, _lgInvalidateAero;
        private MethodInfo _lgDescSave, _lgDescRefresh;
        private readonly PropertyInfo[] _lgBandProps = new PropertyInfo[4];
        private PropertyInfo _lgNodeHorizon, _lgNodeRetro, _lgNodeAngleRad;
        private PropertyInfo _lgTargetBody;
        private FieldInfo _lgGuideRenderer, _lgRefRenderer;
        private FieldInfo _lgPopupDialog, _lgMainGuiSpawned;
        private MethodInfo _lgMainGuiDeSpawn, _lgMainGuiHide;
        private bool _hasLegacyUiHandles;

        public TrajectoriesBridge()
        {
            ResolveOnce();
        }

        private void ResolveOnce()
        {
            try
            {
                Assembly vtAsm = null;
                Assembly lgAsm = null;

                foreach (var la in AssemblyLoader.loadedAssemblies)
                {
                    if (la.assembly == null) continue;
                    string n = la.assembly.GetName().Name;
                    if (n == "VectorTrajectories") vtAsm = la.assembly;
                    else if (n == "Trajectories") lgAsm = la.assembly;
                }

                if (vtAsm != null && TryBindVectorTrajectories(vtAsm))
                {
                    // Check if VectorTrajectories is actively running (it yields if legacy Trajectories.dll is installed!)
                    bool vtYielding = false;
                    Type tApi = vtAsm.GetType("VectorTrajectories.TrajectoriesAPI");
                    PropertyInfo pYield = tApi?.GetProperty("IsYieldingToLegacy", BindingFlags.Public | BindingFlags.Static);
                    if (pYield != null)
                    {
                        try { vtYielding = (bool)pYield.GetValue(null); } catch { }
                    }

                    if (!vtYielding || lgAsm == null)
                    {
                        Backend = TrajectoryBackendKind.VectorTrajectories;
                        // Still bind legacy UI suppression handles whenever Trajectories.dll is present
                        // so MainGUI.popup_dialog (spawned active by Trajectories.OnLoad) is always dismissed!
                        if (lgAsm != null) BindLegacyUiSuppressionHandles(lgAsm);
                        return;
                    }
                }

                if (lgAsm != null && TryBindLegacyTrajectories(lgAsm))
                {
                    Backend = TrajectoryBackendKind.LegacyTrajectories;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] TrajectoriesBridge init fallback: " + ex.Message);
                Backend = TrajectoryBackendKind.None;
            }
        }

        private bool TryBindVectorTrajectories(Assembly asm)
        {
            Type tApi = asm.GetType("VectorTrajectories.TrajectoriesAPI");
            if (tApi == null) return false;

            const BindingFlags ps = BindingFlags.Public | BindingFlags.Static;
            MethodInfo mAct = tApi.GetProperty("IsActive", ps)?.GetGetMethod();
            if (mAct != null) _vtIsActive = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), mAct);

            MethodInfo mTel = tApi.GetMethod("TryGetTelemetry", ps);
            if (mTel == null) return false;
            _vtTelemetry = (VtTelemetryInvoker)Delegate.CreateDelegate(typeof(VtTelemetryInvoker), mTel);

            MethodInfo mAtmo = tApi.GetMethod("TryGetAtmoEntryUT", ps);
            if (mAtmo != null) _vtAtmoEntry = (VtAtmoEntryInvoker)Delegate.CreateDelegate(typeof(VtAtmoEntryInvoker), mAtmo);

            MethodInfo mGb = tApi.GetMethod("GetDescentBand", ps);
            if (mGb != null) _vtGetBand = (VtGetBandInvoker)Delegate.CreateDelegate(typeof(VtGetBandInvoker), mGb);

            MethodInfo mSb = tApi.GetMethod("SetDescentBand", ps);
            if (mSb != null) _vtSetBand = (VtSetBandInvoker)Delegate.CreateDelegate(typeof(VtSetBandInvoker), mSb);

            MethodInfo mBankCfg = tApi.GetMethod("SetBankGuidanceConfig", ps);
            if (mBankCfg != null) _vtSetBankConfig = (VtSetBankConfigInvoker)Delegate.CreateDelegate(typeof(VtSetBankConfigInvoker), mBankCfg);

            MethodInfo mBankTel = tApi.GetMethod("TryGetBankTelemetry", ps);
            if (mBankTel != null) _vtBankTelemetry = (VtBankTelemetryInvoker)Delegate.CreateDelegate(typeof(VtBankTelemetryInvoker), mBankTel);

            MethodInfo mECfg = tApi.GetMethod("SetEnergyGuidanceConfig", ps);
            if (mECfg != null) _vtSetEnergyConfig = (VtSetEnergyConfigInvoker)Delegate.CreateDelegate(typeof(VtSetEnergyConfigInvoker), mECfg);

            MethodInfo mETel = tApi.GetMethod("TryGetEnergyTelemetry", ps);
            if (mETel != null) _vtEnergyTelemetry = (VtEnergyTelemetryInvoker)Delegate.CreateDelegate(typeof(VtEnergyTelemetryInvoker), mETel);

            MethodInfo mCorrS = tApi.GetMethod("TryGetCorridorSample", ps);
            if (mCorrS != null) _vtCorridorSample = (VtCorridorSampleInvoker)Delegate.CreateDelegate(typeof(VtCorridorSampleInvoker), mCorrS);

            MethodInfo mRev = tApi.GetMethod("TryGetReversalEvent", ps);
            if (mRev != null) _vtReversalEvent = (VtReversalEventInvoker)Delegate.CreateDelegate(typeof(VtReversalEventInvoker), mRev);

            MethodInfo mPRev = tApi.GetMethod("TryGetPlanReversal", ps);
            if (mPRev != null) _vtPlanReversal = (VtReversalEventInvoker)Delegate.CreateDelegate(typeof(VtReversalEventInvoker), mPRev);

            MethodInfo mReqP = tApi.GetMethod("RequestDeorbitPlan", ps);
            if (mReqP != null) _vtRequestPlan = (VtRequestPlanInvoker)Delegate.CreateDelegate(typeof(VtRequestPlanInvoker), mReqP);

            MethodInfo mReqPS = tApi.GetMethod("RequestDeorbitPlanSmart", ps);
            if (mReqPS != null) _vtRequestPlanSmart = (VtRequestPlanSmartInvoker)Delegate.CreateDelegate(typeof(VtRequestPlanSmartInvoker), mReqPS);

            MethodInfo mPlotP = tApi.GetMethod("PlotDeorbitPlanNode", ps);
            if (mPlotP != null) _vtPlotPlanNode = (VtPlotPlanNodeInvoker)Delegate.CreateDelegate(typeof(VtPlotPlanNodeInvoker), mPlotP);

            MethodInfo mPSum = tApi.GetMethod("TryGetDeorbitPlanSummary", ps);
            if (mPSum != null) _vtPlanSummary = (VtPlanSummaryInvoker)Delegate.CreateDelegate(typeof(VtPlanSummaryInvoker), mPSum);

            MethodInfo mPNod = tApi.GetMethod("TryGetDeorbitPlanNodes", ps);
            if (mPNod != null) _vtPlanNodes = (VtPlanNodesInvoker)Delegate.CreateDelegate(typeof(VtPlanNodesInvoker), mPNod);

            MethodInfo mEvalA = tApi.GetMethod("TryEvaluateScheduledAoARad", ps);
            if (mEvalA != null) _vtEvalSchedAoA = (VtEvalSchedAoAInvoker)Delegate.CreateDelegate(typeof(VtEvalSchedAoAInvoker), mEvalA);

            MethodInfo mTermOv = tApi.GetMethod("SetTerminalOverlay", ps);
            if (mTermOv != null) _vtSetTerminalOverlay = (VtSetTerminalOverlayInvoker)Delegate.CreateDelegate(typeof(VtSetTerminalOverlayInvoker), mTermOv);

            _vtResetAeroBias = BindAction(tApi, "ResetOnlineAeroBias");
            _vtClearPlan = BindAction(tApi, "ClearDeorbitPlan");

            _vtDisplay = tApi.GetProperty("DisplayTrajectories", ps);
            _vtFlight = tApi.GetProperty("DisplayInFlight", ps);
            _vtFixed = tApi.GetProperty("BodyFixedMode", ps);
            _vtComplete = tApi.GetProperty("DisplayComplete", ps);
            _vtCache = tApi.GetProperty("UseCache", ps);
            _vtAutoUpd = tApi.GetProperty("AutoUpdateAero", ps);
            _vtDefRetro = tApi.GetProperty("DefaultRetrograde", ps);
            _vtStep = tApi.GetProperty("IntegrationStepSize", ps);
            _vtMaxPatch = tApi.GetProperty("MaxPatchCount", ps);
            _vtIsPro = tApi.GetProperty("IsProgradeEntry", ps);
            _vtIsRetro = tApi.GetProperty("IsRetrogradeEntry", ps);

            _vtSetPro = BindAction(tApi, "SetProgradeEntry");
            _vtSetRetro = BindAction(tApi, "SetRetrogradeEntry");
            _vtTgtKsc = BindAction(tApi, "SetTargetKSC");
            _vtTgtImp = BindAction(tApi, "SetTargetImpact");
            _vtTgtVes = BindAction(tApi, "SetTargetVessel");
            _vtTgtWp = BindAction(tApi, "SetTargetWaypoint");
            _vtTgtClear = BindAction(tApi, "ClearTarget");
            _vtRecalc = BindAction(tApi, "ForceRecalculateAero");

            MethodInfo mLl = tApi.GetMethod("SetTargetLatLon", ps, null, new[] { typeof(double), typeof(double) }, null);
            if (mLl != null) _vtTgtLatLon = (Action<double, double>)Delegate.CreateDelegate(typeof(Action<double, double>), mLl);

            MethodInfo mTb = tApi.GetMethod("GetTargetBodyName", ps, null, Type.EmptyTypes, null);
            if (mTb != null) _vtTgtBodyName = (Func<string>)Delegate.CreateDelegate(typeof(Func<string>), mTb);

            return true;
        }

        private bool TryBindLegacyTrajectories(Assembly asm)
        {
            const BindingFlags anyStat = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
            const BindingFlags anyInst = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

            _lgApi = asm.GetType("Trajectories.API");
            _lgSettings = asm.GetType("Trajectories.Settings");
            _lgTrajectory = asm.GetType("Trajectories.Trajectory");
            _lgDescent = asm.GetType("Trajectories.DescentProfile");
            _lgTarget = asm.GetType("Trajectories.TargetProfile");
            _lgMainGui = asm.GetType("Trajectories.MainGUI");
            _lgNavOverlay = asm.GetType("Trajectories.NavBallOverlay");

            if (_lgApi == null || _lgSettings == null || _lgTrajectory == null) return false;

            _lgDisp = _lgSettings.GetProperty("DisplayTrajectories", anyStat);
            _lgDispFlight = _lgSettings.GetProperty("DisplayTrajectoriesInFlight", anyStat);
            _lgFixed = _lgSettings.GetProperty("BodyFixedMode", anyStat);
            _lgComplete = _lgSettings.GetProperty("DisplayCompleteTrajectory", anyStat);
            _lgUseCache = _lgSettings.GetProperty("UseCache", anyStat);
            _lgAutoUpd = _lgSettings.GetProperty("AutoUpdateAeroDynamicModel", anyStat);
            _lgDefRetro = _lgSettings.GetProperty("DefaultDescentIsRetro", anyStat);
            _lgStep = _lgSettings.GetProperty("IntegrationStepSize", anyStat);
            _lgMaxPatch = _lgSettings.GetProperty("MaxPatchCount", anyStat);
            _lgMainGuiOn = _lgSettings.GetProperty("MainGUIEnabled", anyStat);

            _lgAeroName = _lgTrajectory.GetProperty("AerodynamicModelName", anyStat);
            _lgMaxAccel = _lgTrajectory.GetProperty("MaxAccel", anyStat);
            _lgCompTime = _lgTrajectory.GetProperty("ComputationTime", anyStat);
            _lgErrCount = _lgTrajectory.GetProperty("ErrorCount", anyStat);
            _lgPatches = _lgTrajectory.GetProperty("Patches", anyStat);
            _lgInvalidateAero = _lgTrajectory.GetMethod("InvalidateAerodynamicModel", anyStat);

            Type tPatch = asm.GetType("Trajectories.Trajectory+Patch");
            Type tVState = asm.GetType("Trajectories.Trajectory+VesselState");
            if (tPatch != null && tVState != null)
            {
                _lgPatchIsAtmo = tPatch.GetProperty("IsAtmospheric", anyInst);
                _lgPatchStartState = tPatch.GetProperty("StartingState", anyInst);
                _lgStateTime = tVState.GetProperty("Time", anyInst);
            }

            _lgProEntry = _lgApi.GetProperty("ProgradeEntry", anyStat);
            _lgRetroEntry = _lgApi.GetProperty("RetrogradeEntry", anyStat);
            _lgGetTimeImp = _lgApi.GetMethod("GetTimeTillImpact", anyStat);
            _lgGetImpPos = _lgApi.GetMethod("GetImpactPosition", anyStat);
            _lgGetImpVel = _lgApi.GetMethod("GetImpactVelocity", anyStat);
            _lgHasTgt = _lgApi.GetMethod("HasTarget", anyStat);
            _lgGetTgt = _lgApi.GetMethod("GetTarget", anyStat);
            _lgSetTgt = _lgApi.GetMethod("SetTarget", anyStat);
            _lgClearTgt = _lgApi.GetMethod("ClearTarget", anyStat);
            _lgPlanned = _lgApi.GetMethod("PlannedDirection", anyStat);
            _lgCorrected = _lgApi.GetMethod("CorrectedDirection", anyStat);
            _lgResetDesc = _lgApi.GetMethod("ResetDescentProfile", anyStat);

            if (_lgMainGui != null)
            {
                _lgOnClickDisp = _lgMainGui.GetMethod("OnButtonClick_DisplayTrajectories", anyStat);
                _lgOnClickTgtImp = _lgMainGui.GetMethod("OnButtonClick_TargetImpact", anyStat);
                _lgOnClickTgtKsc = _lgMainGui.GetMethod("OnButtonClick_TargetKSC", anyStat);
                _lgOnClickTgtVes = _lgMainGui.GetMethod("OnButtonClick_TargetVessel", anyStat);
                _lgOnClickTgtWp = _lgMainGui.GetMethod("OnButtonClick_TargetWaypoint", anyStat);
            }

            if (_lgDescent != null)
            {
                _lgBandProps[0] = _lgDescent.GetProperty("AtmosEntry", anyStat);
                _lgBandProps[1] = _lgDescent.GetProperty("HighAltitude", anyStat);
                _lgBandProps[2] = _lgDescent.GetProperty("LowAltitude", anyStat);
                _lgBandProps[3] = _lgDescent.GetProperty("FinalApproach", anyStat);
                _lgDescSave = _lgDescent.GetMethod("Save", anyStat, null, Type.EmptyTypes, null);
                _lgDescRefresh = _lgDescent.GetMethod("RefreshGui", anyStat, null, Type.EmptyTypes, null);

                Type tNode = asm.GetType("Trajectories.DescentProfile+Node");
                if (tNode != null)
                {
                    _lgNodeHorizon = tNode.GetProperty("Horizon", anyInst);
                    _lgNodeRetro = tNode.GetProperty("Retrograde", anyInst);
                    _lgNodeAngleRad = tNode.GetProperty("AngleRad", anyInst);
                }
            }

            if (_lgTarget != null)
                _lgTargetBody = _lgTarget.GetProperty("Body", anyStat);

            if (_lgNavOverlay != null)
            {
                _lgGuideRenderer = _lgNavOverlay.GetField("guide_renderer", anyStat);
                _lgRefRenderer = _lgNavOverlay.GetField("reference_renderer", anyStat);
            }

            BindLegacyUiSuppressionHandles(asm);
            return true;
        }

        private void BindLegacyUiSuppressionHandles(Assembly lgAsm)
        {
            if (lgAsm == null) return;
            const BindingFlags anyStat = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
            try
            {
                if (_lgSettings == null) _lgSettings = lgAsm.GetType("Trajectories.Settings");
                if (_lgMainGui == null) _lgMainGui = lgAsm.GetType("Trajectories.MainGUI");
                if (_lgNavOverlay == null) _lgNavOverlay = lgAsm.GetType("Trajectories.NavBallOverlay");

                if (_lgMainGuiOn == null && _lgSettings != null)
                    _lgMainGuiOn = _lgSettings.GetProperty("MainGUIEnabled", anyStat);

                if (_lgMainGui != null)
                {
                    _lgPopupDialog = _lgMainGui.GetField("popup_dialog", anyStat);
                    _lgMainGuiSpawned = _lgMainGui.GetField("spawned", anyStat);
                    _lgMainGuiDeSpawn = _lgMainGui.GetMethod("DeSpawn", anyStat, null, Type.EmptyTypes, null);
                    _lgMainGuiHide = _lgMainGui.GetMethod("Hide", anyStat, null, Type.EmptyTypes, null);
                }

                if (_lgNavOverlay != null)
                {
                    if (_lgGuideRenderer == null) _lgGuideRenderer = _lgNavOverlay.GetField("guide_renderer", anyStat);
                    if (_lgRefRenderer == null) _lgRefRenderer = _lgNavOverlay.GetField("reference_renderer", anyStat);
                }

                _hasLegacyUiHandles = _lgMainGuiOn != null || _lgPopupDialog != null || _lgGuideRenderer != null || _lgRefRenderer != null;
            }
            catch { }
        }

        private static Action BindAction(Type t, string name)
        {
            MethodInfo m = t.GetMethod(name, BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            return m != null ? (Action)Delegate.CreateDelegate(typeof(Action), m) : null;
        }

        public void Poll(Vessel v, bool force = false)
        {
            if (!IsInstalled) return;
            float now = Time.unscaledTime;
            if (!force && now - _lastPollTime < 0.08f) return;
            _lastPollTime = now;

            if (Backend == TrajectoryBackendKind.VectorTrajectories)
                PollVectorTrajectories();
            else if (Backend == TrajectoryBackendKind.LegacyTrajectories)
                PollLegacyTrajectories(v);
        }

        private void PollVectorTrajectories()
        {
            if (_vtTelemetry == null) return;
            try
            {
                bool ok = _vtTelemetry(
                    out bool hasImp, out bool isAtmo, out double tImp,
                    out double impLat, out double impLon, out double impV, out double impH, out float maxG,
                    out bool hasTgt, out double tLat, out double tLon,
                    out double tDist, out double tNorth, out double tEast,
                    out bool hasNav, out Vector3 planD, out Vector3 corrD,
                    out string aeroName, out double solveMs, out int errs);
                if (!ok) { HasImpact = HasNavGuidance = false; return; }

                HasImpact = hasImp;
                IsAtmoImpact = isAtmo;
                TimeTillImpact = tImp;
                ImpactLat = impLat;
                ImpactLon = impLon;
                ImpactVertSpd = impV;
                ImpactHorizSpd = impH;
                MaxGForce = maxG;

                HasTarget = hasTgt;
                TargetBodyName = hasTgt && _vtTgtBodyName != null ? _vtTgtBodyName() : string.Empty;
                TargetLat = tLat;
                TargetLon = tLon;
                TargetDistMeters = tDist;
                TargetNorthMeters = tNorth;
                TargetEastMeters = tEast;

                HasNavGuidance = hasNav;
                PlannedDir = planD;
                CorrectedDir = corrD;

                AeroModelName = aeroName ?? "Stock";
                SolveMs = solveMs;
                ErrorCount = errs;

                if (_vtAtmoEntry != null && _vtAtmoEntry(out double entryUt))
                {
                    HasAtmoEntry = true;
                    AtmoEntryUT = entryUt;
                }
                else
                {
                    HasAtmoEntry = false;
                    AtmoEntryUT = 0.0;
                }

                if (_vtEnergyTelemetry != null &&
                    _vtEnergyTelemetry(
                        out bool hasBank, out double b0Deg, out double bFDeg, out double aoaTrim, out double cmdAoA,
                        out double drErr, out double crErr, out double pHeat, out double corrPct, out bool pathConst,
                        out double dBias, out double lBias, out bool hasPol, out double bestLdA, out double hLd, out double sLd,
                        out double balC, out double maxCr, out int natSign, out int revCnt, out double nextRevUT,
                        out double nextRevM, out int corrCnt))
                {
                    HasSolvedBank = hasBank;
                    SolvedBankDeg = b0Deg;
                    SolvedBankFDeg = bFDeg;
                    SolvedAoATrimDeg = aoaTrim;
                    CommandedAoADeg = cmdAoA;
                    DownrangeErrMeters = drErr;
                    CrossrangeErrMeters = crErr;
                    PeakHeatNorm = pHeat;
                    CorridorMarginPct = corrPct;
                    PathConstraintActive = pathConst;
                    AeroDragBias = dBias;
                    AeroLiftBias = lBias;
                    HasPolar = hasPol;
                    BestLdAoADeg = bestLdA;
                    HypersonicLD = hLd;
                    SupersonicLD = sLd;
                    BallisticCoeff = balC;
                    EstMaxCrossrangeKm = maxCr;
                    NaturalLiftSign = natSign == 0 ? 1 : natSign;
                    ReversalCount = revCnt;
                    NextReversalUT = nextRevUT;
                    NextReversalMach = nextRevM;
                    CorridorSampleCount = corrCnt;
                }
                else if (_vtBankTelemetry != null &&
                    _vtBankTelemetry(out bool hasBank2, out double bankDeg2, out double drErr2, out double crErr2))
                {
                    HasSolvedBank = hasBank2;
                    SolvedBankDeg = bankDeg2;
                    DownrangeErrMeters = drErr2;
                    CrossrangeErrMeters = crErr2;
                }
                else
                {
                    HasSolvedBank = false;
                    SolvedBankDeg = 0.0;
                    DownrangeErrMeters = 0.0;
                    CrossrangeErrMeters = 0.0;
                }
            }
            catch { }
        }

        public void PollDeorbitPlan()
        {
            if (Backend != TrajectoryBackendKind.VectorTrajectories || _vtPlanSummary == null) return;
            try
            {
                if (_vtPlanSummary(
                    out bool comp, out bool val, out int sCode, out string sSum,
                    out int selP, out int totP, out double bUt, out Vector3d bDv,
                    out double uDv, out double mReq, out double pMass, out double eUt, out double iUt,
                    out double eGam, out double nB0, out double nBF, out double cPct,
                    out double pG, out double pHeat, out double miss, out double maxCr,
                    out int revC, out double sMs))
                {
                    PlanComputing = comp;
                    PlanValid = val;
                    PlanStatusCode = sCode;
                    PlanStatusSummary = sSum ?? "IDLE";
                    PlanSelectedPass = selP;
                    PlanTotalPasses = totP;
                    PlanBurnUT = bUt;
                    PlanBurnDvNode = bDv;
                    PlanUsedDv = uDv;
                    PlanMinReqDv = mReq;
                    PlanPostBurnMass = pMass;
                    PlanEntryUT = eUt;
                    PlanImpactUT = iUt;
                    PlanEntryGammaDeg = eGam;
                    PlanNomBank0Deg = nB0;
                    PlanNomBankFDeg = nBF;
                    PlanCorridorMarginPct = cPct;
                    PlanPeakG = pG;
                    PlanPeakHeatNorm = pHeat;
                    PlanMissMeters = miss;
                    PlanMaxCrossrangeKm = maxCr;
                    PlanReversalCount = revC;
                    PlanSolveMs = sMs;

                    if (val && _vtPlanNodes != null &&
                        _vtPlanNodes(out int nc, out double n1ut, out Vector3d n1dv, out double n2ut, out Vector3d n2dv, out double rDv, out double nDv))
                    {
                        PlanNodeCount = Math.Max(1, nc);
                        PlanNode1UT = n1ut;
                        PlanNode1Dv = n1dv;
                        PlanNode2UT = n2ut;
                        PlanNode2Dv = n2dv;
                        PlanRetroDv = rDv;
                        PlanNormalDv = nDv;
                    }
                    else
                    {
                        PlanNodeCount = 1;
                        PlanNode1UT = bUt;
                        PlanNode1Dv = bDv;
                        PlanNode2UT = 0.0;
                        PlanNode2Dv = Vector3d.zero;
                        PlanRetroDv = Math.Abs(bDv.z);
                        PlanNormalDv = Math.Abs(bDv.y);
                    }
                }
            }
            catch { }
        }

        public void SetBankGuidanceConfig(bool enabled, double maxBankDeg, double fixedBankDeg, bool invertLift, double terminalCutoffMach)
        {
            try
            {
                _vtSetBankConfig?.Invoke(enabled, maxBankDeg, fixedBankDeg, invertLift, terminalCutoffMach);
            }
            catch { }
        }

        public void SetEnergyGuidanceConfig(
            bool enabled, bool useAutoAoASchedule, int vehicleClass, double maxAoADeg,
            double maxBankDeg, double fixedBankDeg, double corridorDeg, double rollRateDegSec,
            double maxGLimit, double taemDistMeters, double taemCutoffMach,
            bool invertLift, bool enableOnlineBias, bool enableAoAMod, bool showFootprint, int initialBankSign)
        {
            try
            {
                if (_vtSetEnergyConfig != null)
                {
                    _vtSetEnergyConfig(
                        enabled, useAutoAoASchedule, vehicleClass, maxAoADeg,
                        maxBankDeg, fixedBankDeg, corridorDeg, rollRateDegSec,
                        maxGLimit, taemDistMeters, taemCutoffMach,
                        invertLift, enableOnlineBias, enableAoAMod, showFootprint, initialBankSign);
                }
                else
                {
                    _vtSetBankConfig?.Invoke(enabled, maxBankDeg, fixedBankDeg, invertLift, taemCutoffMach);
                }
            }
            catch { }
        }

        public void ResetOnlineAeroBias()
        {
            try { _vtResetAeroBias?.Invoke(); } catch { }
        }

        public bool RequestDeorbitPlan(double budgetDv, int dvMode, int maxOrbits, int forcedOrbitIndex, double activeStageIspVac, double availableDv)
            => RequestDeorbitPlanSmart(budgetDv, dvMode, 0, maxOrbits, forcedOrbitIndex, 2, activeStageIspVac, availableDv);

        public bool RequestDeorbitPlanSmart(
            double budgetDv, int dvMode, int searchMode, int maxOrbits, int forcedOrbitIndex, int maxNodes,
            double activeStageIspVac, double availableDv)
        {
            try
            {
                bool ok = _vtRequestPlanSmart != null
                    ? _vtRequestPlanSmart(budgetDv, dvMode, searchMode, maxOrbits, forcedOrbitIndex, maxNodes, activeStageIspVac, availableDv)
                    : (_vtRequestPlan != null && _vtRequestPlan(budgetDv, dvMode, maxOrbits, forcedOrbitIndex, activeStageIspVac, availableDv));
                if (ok) PlanComputing = true;
                return ok;
            }
            catch { return false; }
        }

        public void ClearDeorbitPlan()
        {
            try
            {
                _vtClearPlan?.Invoke();
                PlanValid = false; PlanComputing = false; PlanStatusCode = 0; PlanStatusSummary = "IDLE";
                PlanNodeCount = 1; PlanRetroDv = 0.0; PlanNormalDv = 0.0;
            }
            catch { }
        }

        public bool PlotDeorbitPlanNode(bool clearExistingNodes)
        {
            if (_vtPlotPlanNode == null) return false;
            try { return _vtPlotPlanNode(clearExistingNodes); } catch { return false; }
        }

        public bool TryGetCorridorSample(
            int index, out float velocity, out float altitude, out float dragG, out float heatNorm,
            out float bankDeg, out float aoaDeg, out float equilAlt, out float thermalFloorAlt)
        {
            if (_vtCorridorSample != null)
            {
                try { return _vtCorridorSample(index, out velocity, out altitude, out dragG, out heatNorm, out bankDeg, out aoaDeg, out equilAlt, out thermalFloorAlt); }
                catch { }
            }
            velocity = altitude = dragG = heatNorm = bankDeg = aoaDeg = equilAlt = thermalFloorAlt = 0f;
            return false;
        }

        public bool TryGetReversalEvent(int index, out double ut, out double mach, out double alt, out int newSign)
        {
            if (_vtReversalEvent != null)
            {
                try { return _vtReversalEvent(index, out ut, out mach, out alt, out newSign); }
                catch { }
            }
            ut = mach = alt = 0.0; newSign = 1;
            return false;
        }

        public bool TryGetPlanReversal(int index, out double ut, out double mach, out double alt, out int newSign)
        {
            if (_vtPlanReversal != null)
            {
                try { return _vtPlanReversal(index, out ut, out mach, out alt, out newSign); }
                catch { }
            }
            ut = mach = alt = 0.0; newSign = 1;
            return false;
        }

        public bool TryEvaluateScheduledAoARad(Vessel v, out double aoaRad)
        {
            if (_vtEvalSchedAoA != null && v != null)
            {
                try { return _vtEvalSchedAoA(v, out aoaRad); }
                catch { }
            }
            aoaRad = Math.PI;
            return false;
        }

        private void PollLegacyTrajectories(Vessel v)
        {
            try
            {
                AeroModelName = (_lgAeroName?.GetValue(null) as string) ?? "Stock";
                SolveMs = _lgCompTime != null ? (double)_lgCompTime.GetValue(null) : 0.0;
                ErrorCount = _lgErrCount != null ? (int)_lgErrCount.GetValue(null) : 0;
                float maxAcc = _lgMaxAccel != null ? (float)_lgMaxAccel.GetValue(null) : 0f;
                MaxGForce = maxAcc / 9.80665f;

                double? tImp = _lgGetTimeImp?.Invoke(null, null) as double?;
                Vector3? impPos = _lgGetImpPos?.Invoke(null, null) as Vector3?;
                Vector3? impVel = _lgGetImpVel?.Invoke(null, null) as Vector3?;

                HasImpact = tImp.HasValue && impPos.HasValue;
                TimeTillImpact = HasImpact ? Math.Max(0.0, tImp.Value) : 0.0;
                IsAtmoImpact = HasImpact && v?.mainBody != null && v.mainBody.atmosphere;

                HasAtmoEntry = false;
                AtmoEntryUT = 0.0;
                if (_lgPatches != null && _lgPatchIsAtmo != null && _lgPatchStartState != null && _lgStateTime != null)
                {
                    if (_lgPatches.GetValue(null) is System.Collections.IList patches)
                    {
                        for (int i = 0; i < patches.Count; i++)
                        {
                            object p = patches[i];
                            if (p != null && (bool)_lgPatchIsAtmo.GetValue(p))
                            {
                                object st = _lgPatchStartState.GetValue(p);
                                if (st != null)
                                {
                                    HasAtmoEntry = true;
                                    AtmoEntryUT = (double)_lgStateTime.GetValue(st);
                                    break;
                                }
                            }
                        }
                    }
                }

                CelestialBody body = v?.mainBody;
                if (HasImpact && body != null)
                {
                    Vector3d wPos = (Vector3d)impPos.Value + body.position;
                    body.GetLatLonAlt(wPos, out double lat, out double lon, out _);
                    ImpactLat = lat;
                    ImpactLon = lon;
                    if (impVel.HasValue)
                    {
                        Vector3d up = ((Vector3d)impPos.Value).normalized;
                        Vector3d srfV = (Vector3d)impVel.Value - body.getRFrmVel(wPos);
                        double vd = Vector3d.Dot(srfV, up);
                        ImpactVertSpd = -vd;
                        ImpactHorizSpd = (srfV - up * vd).magnitude;
                    }
                }

                HasTarget = _lgHasTgt != null && (bool)_lgHasTgt.Invoke(null, null);
                CelestialBody tgtBody = _lgTargetBody?.GetValue(null) as CelestialBody;
                TargetBodyName = tgtBody != null ? tgtBody.bodyName : string.Empty;
                TargetDistMeters = TargetNorthMeters = TargetEastMeters = 0.0;

                if (HasTarget)
                {
                    Vector3d? lla = _lgGetTgt?.Invoke(null, null) as Vector3d?;
                    if (lla.HasValue)
                    {
                        TargetLat = lla.Value.x;
                        TargetLon = lla.Value.y;
                        if (HasImpact && tgtBody != null && body == tgtBody)
                        {
                            double r = body.Radius;
                            TargetDistMeters = GreatCircle(r, ImpactLat, ImpactLon, TargetLat, TargetLon);
                            double dLat = TargetLat - ImpactLat;
                            double dLon = WrapLon(TargetLon - ImpactLon);
                            TargetNorthMeters = GreatCircle(r, ImpactLat, TargetLon, TargetLat, TargetLon) * (dLat >= 0.0 ? 1.0 : -1.0);
                            TargetEastMeters = GreatCircle(r, TargetLat, ImpactLon, TargetLat, TargetLon) * (dLon >= 0.0 ? 1.0 : -1.0);

                            // Compute exact spherical Downrange / Crossrange fallback for legacy Trajectories 2.4
                            Vector3d vPos = v.GetWorldPos3D() - body.position;
                            Vector3d airVel = v.obt_velocity - body.getRFrmVel(body.position + vPos);
                            Vector3d tgtPos = body.GetWorldSurfacePosition(TargetLat, TargetLon, 0.0) - body.position;
                            ComputeSphericalDownCross(r, vPos, airVel, (Vector3d)impPos.Value, tgtPos,
                                out double drM, out double crM);
                            DownrangeErrMeters = drM;
                            CrossrangeErrMeters = crM;
                        }
                    }
                    HasSolvedBank = false;
                    SolvedBankDeg = 0.0;

                    Vector3? pDir = _lgPlanned?.Invoke(null, null) as Vector3?;
                    Vector3? cDir = _lgCorrected?.Invoke(null, null) as Vector3?;
                    if (pDir.HasValue && pDir.Value.sqrMagnitude > 0.01f)
                    {
                        HasNavGuidance = true;
                        PlannedDir = pDir.Value.normalized;
                        CorrectedDir = (cDir.HasValue && cDir.Value.sqrMagnitude > 0.01f) ? cDir.Value.normalized : PlannedDir;
                    }
                    else if (TryComputeLocalPlannedDir(v, out Vector3 localDir))
                    {
                        HasNavGuidance = true;
                        PlannedDir = CorrectedDir = localDir;
                    }
                    else
                    {
                        HasNavGuidance = false;
                    }
                }
                else
                {
                    if (TryComputeLocalPlannedDir(v, out Vector3 localDir))
                    {
                        HasNavGuidance = true;
                        PlannedDir = CorrectedDir = localDir;
                    }
                    else
                    {
                        HasNavGuidance = false;
                    }
                }
            }
            catch { }
        }

        /// <summary>
        /// Evaluates the active 4-band Descent Profile angle-of-attack (radians) at the vessel's current altitude.
        /// Zero allocations; compatible with both VectorTrajectories and legacy Trajectories 2.4.
        /// </summary>
        public bool TryEvaluateProfileAoA(Vessel v, out double aoaRad)
        {
            aoaRad = Math.PI;
            if (!IsInstalled || v == null || v.mainBody == null) return false;

            CelestialBody body = v.mainBody;
            Vector3d pos = v.GetWorldPos3D() - body.position;
            Vector3d airVel = v.obt_velocity - body.getRFrmVel(body.position + pos);
            if (airVel.sqrMagnitude < 1.0) return false;

            double alt = pos.magnitude - body.Radius;
            double atmoD = body.atmosphere ? body.atmosphereDepth : 1.0;
            double frac = atmoD > 1.0 ? Math.Max(0.0, Math.Min(1.0, alt / atmoD)) : 0.0;

            if (frac > 0.5)
            {
                double t = Math.Min(1.0, (frac - 0.5) * 2.0);
                aoaRad = LerpAngleRad(EvalBandAoA(1, pos, airVel), EvalBandAoA(0, pos, airVel), t);
            }
            else if (frac > 0.25)
            {
                double t = frac * 4.0 - 1.0;
                aoaRad = LerpAngleRad(EvalBandAoA(2, pos, airVel), EvalBandAoA(1, pos, airVel), t);
            }
            else if (frac > 0.05)
            {
                double t = (frac - 0.05) * 5.0;
                aoaRad = LerpAngleRad(EvalBandAoA(3, pos, airVel), EvalBandAoA(2, pos, airVel), t);
            }
            else
            {
                aoaRad = EvalBandAoA(3, pos, airVel);
            }
            return true;
        }

        private static void ComputeSphericalDownCross(
            double bodyRadius, Vector3d refPos, Vector3d airVel, Vector3d impPos, Vector3d tgtPos,
            out double downrangeMeters, out double crossrangeMeters)
        {
            downrangeMeters = 0.0;
            crossrangeMeters = 0.0;
            double rRef = refPos.magnitude, rImp = impPos.magnitude, rTgt = tgtPos.magnitude;
            if (rRef < 1.0 || rImp < 1.0 || rTgt < 1.0) return;

            Vector3d p0 = refPos / rRef;
            Vector3d pi = impPos / rImp;
            Vector3d pt = tgtPos / rTgt;
            Vector3d vh = airVel - p0 * Vector3d.Dot(p0, airVel);
            bool hasVel = vh.sqrMagnitude > 1.0;

            Vector3d fRaw = pt - p0 * Vector3d.Dot(p0, pt);
            Vector3d fwd;
            if (fRaw.sqrMagnitude > 1e-10)
            {
                fwd = fRaw.normalized;
                if (hasVel && Vector3d.Dot(fwd, vh) < 0.0) fwd = vh.normalized;
            }
            else if (hasVel) fwd = vh.normalized;
            else return;

            Vector3d left = Vector3d.Cross(fwd, p0);
            if (left.sqrMagnitude < 1e-10) return;
            left.Normalize();

            double thImp = Math.Atan2(Vector3d.Dot(pi, fwd), Vector3d.Dot(pi, p0));
            double thTgt = Math.Atan2(Vector3d.Dot(pt, fwd), Vector3d.Dot(pt, p0));
            downrangeMeters = bodyRadius * (thImp - thTgt);
            crossrangeMeters = bodyRadius * Math.Asin(Math.Max(-1.0, Math.Min(1.0, Vector3d.Dot(pi, left))));
        }

        /// <summary>
        /// Evaluates the active 4-band Descent Profile into a world-space planned nose direction
        /// even when no landing target is set (used as universal AoA/Horizon guidance fallback).
        /// </summary>
        public bool TryComputeLocalPlannedDir(Vessel v, out Vector3 plannedDir)
        {
            plannedDir = Vector3.zero;
            if (!IsInstalled || v == null || v.mainBody == null) return false;

            CelestialBody body = v.mainBody;
            Vector3d pos = v.GetWorldPos3D() - body.position;
            Vector3d airVel = v.obt_velocity - body.getRFrmVel(body.position + pos);
            if (airVel.sqrMagnitude < 1.0) return false;

            Vector3d up = pos.normalized;
            Vector3d velLeft = Vector3d.Cross(airVel, up);
            if (velLeft.sqrMagnitude < 1e-10) return false;
            velLeft.Normalize();

            double alt = pos.magnitude - body.Radius;
            double atmoD = body.atmosphere ? body.atmosphereDepth : 1.0;
            double frac = atmoD > 1.0 ? Math.Max(0.0, Math.Min(1.0, alt / atmoD)) : 0.0;

            double aoa;
            if (frac > 0.5)
            {
                double t = Math.Min(1.0, (frac - 0.5) * 2.0);
                aoa = LerpAngleRad(EvalBandAoA(1, pos, airVel), EvalBandAoA(0, pos, airVel), t);
            }
            else if (frac > 0.25)
            {
                double t = frac * 4.0 - 1.0;
                aoa = LerpAngleRad(EvalBandAoA(2, pos, airVel), EvalBandAoA(1, pos, airVel), t);
            }
            else if (frac > 0.05)
            {
                double t = (frac - 0.05) * 5.0;
                aoa = LerpAngleRad(EvalBandAoA(3, pos, airVel), EvalBandAoA(2, pos, airVel), t);
            }
            else
            {
                aoa = EvalBandAoA(3, pos, airVel);
            }

            Vector3d velNorm = airVel.normalized;
            Vector3d velUp = Vector3d.Cross(velLeft, velNorm).normalized;
            Vector3d refDir = (velNorm * Math.Cos(aoa) + velUp * Math.Sin(aoa)).normalized;
            plannedDir = new Vector3((float)refDir.x, (float)refDir.y, (float)refDir.z);
            return true;
        }

        private double EvalBandAoA(int idx, Vector3d relPos, Vector3d airVel)
        {
            var b = GetDescentBand(idx);
            double rad = Math.Max(-90.0, Math.Min(90.0, b.DisplayDeg)) * (Math.PI / 180.0);
            double angleRad = b.Retrograde ? (rad < 0.0 ? (-Math.PI - rad) : (Math.PI - rad)) : rad;
            if (!b.Horizon) return angleRad;
            double pm = relPos.magnitude;
            double vm = airVel.magnitude;
            if (pm < 1e-6 || vm < 1e-6) return angleRad;
            double cos = Math.Max(-1.0, Math.Min(1.0, Vector3d.Dot(relPos, airVel) / (pm * vm)));
            return Math.Acos(cos) - Math.PI * 0.5 + angleRad;
        }

        private static double LerpAngleRad(double a0, double a1, double t)
        {
            double diff = a1 - a0;
            while (diff > Math.PI) diff -= Math.PI * 2.0;
            while (diff < -Math.PI) diff += Math.PI * 2.0;
            return a0 + diff * t;
        }

        /// <summary>
        /// Safely suppresses legacy Trajectories.dll DialogGUI and stock-NavBall bitmap markers
        /// (works for BOTH VectorTrajectories and LegacyTrajectories backends!).
        /// Actively dismisses MainGUI.popup_dialog so Trajectories.OnLoad() -> SpawnDialog()
        /// never leaves a stuck window visible on Flight startup from VAB/SPH.
        /// </summary>
        public void EnforceLegacyUiHidden(bool hideUi, bool hideStockNavBall)
        {
            if (!_hasLegacyUiHandles) return;
            try
            {
                if (hideUi)
                {
                    if (_lgMainGuiOn != null && (bool)_lgMainGuiOn.GetValue(null))
                        _lgMainGuiOn.SetValue(null, false);

                    if (_lgPopupDialog != null && _lgPopupDialog.GetValue(null) is UnityEngine.Object pd && pd != null)
                    {
                        try { _lgMainGuiDeSpawn?.Invoke(null, null); } catch { }
                        try { _lgMainGuiHide?.Invoke(null, null); } catch { }
                        if (_lgMainGuiSpawned != null)
                            try { _lgMainGuiSpawned.SetValue(null, 2); } catch { }
                    }
                }

                if (hideStockNavBall)
                {
                    if (_lgGuideRenderer?.GetValue(null) is Renderer gr && gr != null && gr.enabled)
                        gr.enabled = false;
                    if (_lgRefRenderer?.GetValue(null) is Renderer rr && rr != null && rr.enabled)
                        rr.enabled = false;
                }
            }
            catch { }
        }

        public void RestoreLegacyUi()
        {
        }

        // ==================== Settings & Controls ====================
        public bool DisplayTrajectories
        {
            get => ReadBool(_vtDisplay, _lgDisp);
            set
            {
                if (Backend == TrajectoryBackendKind.VectorTrajectories) WriteBool(_vtDisplay, value);
                else if (Backend == TrajectoryBackendKind.LegacyTrajectories)
                {
                    if (_lgOnClickDisp != null) try { _lgOnClickDisp.Invoke(null, new object[] { value }); return; } catch { }
                    WriteBool(_lgDisp, value);
                }
            }
        }

        public bool DisplayInFlight
        {
            get => ReadBool(_vtFlight, _lgDispFlight);
            set => WriteBool(Backend == TrajectoryBackendKind.VectorTrajectories ? _vtFlight : _lgDispFlight, value);
        }

        public bool BodyFixedMode
        {
            get => ReadBool(_vtFixed, _lgFixed);
            set => WriteBool(Backend == TrajectoryBackendKind.VectorTrajectories ? _vtFixed : _lgFixed, value);
        }

        public bool DisplayComplete
        {
            get => ReadBool(_vtComplete, _lgComplete);
            set => WriteBool(Backend == TrajectoryBackendKind.VectorTrajectories ? _vtComplete : _lgComplete, value);
        }

        public bool UseCache
        {
            get => ReadBool(_vtCache, _lgUseCache, true);
            set => WriteBool(Backend == TrajectoryBackendKind.VectorTrajectories ? _vtCache : _lgUseCache, value);
        }

        public bool AutoUpdateAero
        {
            get => ReadBool(_vtAutoUpd, _lgAutoUpd, true);
            set => WriteBool(Backend == TrajectoryBackendKind.VectorTrajectories ? _vtAutoUpd : _lgAutoUpd, value);
        }

        public bool DefaultRetrograde
        {
            get => ReadBool(_vtDefRetro, _lgDefRetro, true);
            set => WriteBool(Backend == TrajectoryBackendKind.VectorTrajectories ? _vtDefRetro : _lgDefRetro, value);
        }

        public double IntegrationStepSize
        {
            get => ReadDouble(_vtStep, _lgStep, 1.5);
            set => WriteDouble(Backend == TrajectoryBackendKind.VectorTrajectories ? _vtStep : _lgStep, Math.Max(0.25, Math.Min(5.0, value)));
        }

        public int MaxPatchCount
        {
            get => ReadInt(_vtMaxPatch, _lgMaxPatch, 4);
            set => WriteInt(Backend == TrajectoryBackendKind.VectorTrajectories ? _vtMaxPatch : _lgMaxPatch, Math.Max(1, Math.Min(4, value)));
        }

        public bool IsProgradeEntry
        {
            get
            {
                if (Backend == TrajectoryBackendKind.VectorTrajectories) return ReadBool(_vtIsPro, null);
                if (Backend == TrajectoryBackendKind.LegacyTrajectories && _lgProEntry != null)
                    try { return (_lgProEntry.GetValue(null) as bool?) == true; } catch { }
                return false;
            }
        }

        public bool IsRetrogradeEntry
        {
            get
            {
                if (Backend == TrajectoryBackendKind.VectorTrajectories) return ReadBool(_vtIsRetro, null);
                if (Backend == TrajectoryBackendKind.LegacyTrajectories && _lgRetroEntry != null)
                    try { return (_lgRetroEntry.GetValue(null) as bool?) == true; } catch { }
                return false;
            }
        }

        public DescentBandReadout GetDescentBand(int idx)
        {
            var r = new DescentBandReadout { DisplayDeg = 0.0, Horizon = false, Retrograde = true };
            if (idx < 0 || idx > 3) return r;
            try
            {
                if (Backend == TrajectoryBackendKind.VectorTrajectories && _vtGetBand != null)
                {
                    if (_vtGetBand(idx, out double deg, out bool hor, out bool ret))
                        return new DescentBandReadout { DisplayDeg = deg, Horizon = hor, Retrograde = ret };
                }
                else if (Backend == TrajectoryBackendKind.LegacyTrajectories && _lgBandProps[idx] != null)
                {
                    object node = _lgBandProps[idx].GetValue(null);
                    if (node != null && _lgNodeAngleRad != null)
                    {
                        double rad = (double)_lgNodeAngleRad.GetValue(node);
                        bool retro = _lgNodeRetro != null && (bool)_lgNodeRetro.GetValue(node);
                        bool hor = _lgNodeHorizon != null && (bool)_lgNodeHorizon.GetValue(node);
                        double a = rad;
                        if (Math.Abs(a) > Math.PI * 0.5) a = a < 0.0 ? (-Math.PI - a) : (Math.PI - a);
                        return new DescentBandReadout { DisplayDeg = a * (180.0 / Math.PI), Horizon = hor, Retrograde = retro };
                    }
                }
            }
            catch { }
            return r;
        }

        public void SetDescentBand(int idx, double displayDeg, bool horizon, bool retrograde)
        {
            if (idx < 0 || idx > 3) return;
            try
            {
                if (Backend == TrajectoryBackendKind.VectorTrajectories)
                {
                    _vtSetBand?.Invoke(idx, displayDeg, horizon, retrograde);
                }
                else if (Backend == TrajectoryBackendKind.LegacyTrajectories && _lgBandProps[idx] != null)
                {
                    object node = _lgBandProps[idx].GetValue(null);
                    if (node != null)
                    {
                        double clamped = Math.Max(-90.0, Math.Min(90.0, displayDeg)) * (Math.PI / 180.0);
                        double rad = retrograde ? (clamped < 0.0 ? (-Math.PI - clamped) : (Math.PI - clamped)) : clamped;
                        _lgNodeHorizon?.SetValue(node, horizon);
                        _lgNodeRetro?.SetValue(node, retrograde);
                        _lgNodeAngleRad?.SetValue(node, rad);
                        _lgDescRefresh?.Invoke(null, null);
                        _lgDescSave?.Invoke(null, null);
                    }
                }
            }
            catch { }
        }

        public void SetProgradeEntry()
        {
            try
            {
                if (Backend == TrajectoryBackendKind.VectorTrajectories) _vtSetPro?.Invoke();
                else _lgResetDesc?.Invoke(null, new object[] { 0.0 });
            }
            catch { }
        }

        public void SetRetrogradeEntry()
        {
            try
            {
                if (Backend == TrajectoryBackendKind.VectorTrajectories) _vtSetRetro?.Invoke();
                else _lgResetDesc?.Invoke(null, new object[] { Math.PI });
            }
            catch { }
        }

        public void SetTargetKSC() => InvokeAction(_vtTgtKsc, _lgOnClickTgtKsc);
        public void SetTargetImpact() => InvokeAction(_vtTgtImp, _lgOnClickTgtImp);
        public void SetTargetVessel() => InvokeAction(_vtTgtVes, _lgOnClickTgtVes);
        public void SetTargetWaypoint() => InvokeAction(_vtTgtWp, _lgOnClickTgtWp);
        public void ClearTarget() => InvokeAction(_vtTgtClear, _lgClearTgt);
        public void ForceRecalculateAero() => InvokeAction(_vtRecalc, _lgInvalidateAero);

        public void SetTargetLatLon(double lat, double lon)
        {
            try
            {
                if (Backend == TrajectoryBackendKind.VectorTrajectories) _vtTgtLatLon?.Invoke(lat, lon);
                else _lgSetTgt?.Invoke(null, new object[] { lat, lon, null });
            }
            catch { }
        }

        /// <summary>
        /// Computes analytical ray-sphere intersection in Map View (ScaledSpace) under the cursor
        /// to pick a landing target directly on the focused planet surface (works in Stock & RSS!).
        /// </summary>
        public bool TryPickTargetFromMapClick(Vector3 screenMousePos, Vessel activeVessel, out double latDeg, out double lonDeg, out string bodyName)
        {
            latDeg = lonDeg = 0.0;
            bodyName = string.Empty;
            if (!MapView.MapIsEnabled || PlanetariumCamera.Camera == null) return false;

            CelestialBody body = activeVessel != null ? activeVessel.mainBody : FlightGlobals.currentMainBody;
            if (body == null) return false;

            Camera cam = PlanetariumCamera.Camera;
            Ray ray = cam.ScreenPointToRay(screenMousePos);
            Vector3 center = (Vector3)ScaledSpace.LocalToScaledSpace(body.position);
            float radius = (float)(body.Radius * ScaledSpace.InverseScaleFactor);

            Vector3 oc = ray.origin - center;
            float b = Vector3.Dot(oc, ray.direction);
            float c = Vector3.Dot(oc, oc) - radius * radius;
            float disc = b * b - c;
            if (disc < 0f) return false;

            float t = -b - Mathf.Sqrt(disc);
            if (t <= 0f) return false;

            Vector3 hitScaled = ray.origin + ray.direction * t;
            Vector3d hitWorld = ScaledSpace.ScaledToLocalSpace(hitScaled);
            body.GetLatLonAlt(hitWorld, out latDeg, out lonDeg, out _);
            bodyName = body.bodyName;
            SetTargetLatLon(latDeg, lonDeg);
            return true;
        }

        public void SetTerminalOverlay(
            bool active, int bodyIndex,
            double rwyStartLat, double rwyStartLon, double rwyStartAlt,
            double rwyEndLat, double rwyEndLon, double rwyEndAlt,
            double hacCenterLat, double hacCenterLon, double hacRadiusMeters,
            double fafLat, double fafLon, double fafAlt,
            double wp1Lat, double wp1Lon, double wp1Alt,
            double glideslopeDeg, bool activeEndB)
        {
            if (Backend != TrajectoryBackendKind.VectorTrajectories || _vtSetTerminalOverlay == null) return;
            try
            {
                _vtSetTerminalOverlay(active, bodyIndex,
                    rwyStartLat, rwyStartLon, rwyStartAlt,
                    rwyEndLat, rwyEndLon, rwyEndAlt,
                    hacCenterLat, hacCenterLon, hacRadiusMeters,
                    fafLat, fafLon, fafAlt,
                    wp1Lat, wp1Lon, wp1Alt,
                    glideslopeDeg, activeEndB);
            }
            catch { }
        }

        /// <summary>
        /// Collects available launchsites / runway presets on the vessel's current CelestialBody:
        /// 1. Layer 1 Live 3D active KSC Runway (exact sub-meter runway midpoint &amp; heading).
        /// 2. Active KSC PAD center.
        /// 3. Layer 2 KSCSwitcher 41-site RSS / RSS-Airports / RSS-FictionalKSC registry.
        /// 4. Stock PSystemSetup LaunchSites (Woomerang, Dessert, etc.).
        /// </summary>
        public static void CollectBodyLandingPresets(CelestialBody body, List<LandingSitePreset> outList)
        {
            outList.Clear();
            if (body == null) return;

            if (body == FlightGlobals.GetHomeBody())
            {
                if (VectorHUD.Core.RunwayDetector.TryDetectActiveKscRunway(body, out var liveRwy))
                {
                    outList.Add(new LandingSitePreset
                    {
                        Name = liveRwy.Name,
                        Lat = liveRwy.CenterLat,
                        Lon = liveRwy.CenterLon,
                        HasRunwayHeading = true,
                        HeadingDeg = liveRwy.HeadingABDeg
                    });
                }

                if (SpaceCenter.Instance != null)
                {
                    outList.Add(new LandingSitePreset
                    {
                        Name = "KSC PAD",
                        Lat = SpaceCenter.Instance.Latitude,
                        Lon = SpaceCenter.Instance.Longitude,
                        HasRunwayHeading = false,
                        HeadingDeg = 90.0
                    });
                }

                // Append all KSCSwitcher sites (RSS / RSS-Airports / RSS-FictionalKSC)
                var kscSites = new List<VectorHUD.Core.RunwayDefinition>(48);
                VectorHUD.Core.RunwayDetector.AppendKscSwitcherRunways(body, kscSites);
                for (int i = 0; i < kscSites.Count; i++)
                {
                    var s = kscSites[i];
                    bool dup = false;
                    for (int k = 0; k < outList.Count; k++)
                    {
                        if (Math.Abs(outList[k].Lat - s.CenterLat) < 0.025 && Math.Abs(outList[k].Lon - s.CenterLon) < 0.025)
                        {
                            dup = true;
                            break;
                        }
                    }
                    if (!dup)
                    {
                        outList.Add(new LandingSitePreset
                        {
                            Name = s.Name,
                            Lat = s.CenterLat,
                            Lon = s.CenterLon,
                            HasRunwayHeading = true,
                            HeadingDeg = s.HeadingABDeg
                        });
                    }
                }
            }

            try
            {
                if (PSystemSetup.Instance != null && PSystemSetup.Instance.LaunchSites != null)
                {
                    var sites = PSystemSetup.Instance.LaunchSites;
                    for (int i = 0; i < sites.Count; i++)
                    {
                        var ls = sites[i];
                        if (ls == null || ls.Body != body) continue;
                        double lat = ls.spawnPoints != null && ls.spawnPoints.Length > 0 ? ls.spawnPoints[0].latitude : 0.0;
                        double lon = ls.spawnPoints != null && ls.spawnPoints.Length > 0 ? ls.spawnPoints[0].longitude : 0.0;
                        if (Math.Abs(lat) < 1e-6 && Math.Abs(lon) < 1e-6) continue;
                        string clean = (ls.launchSiteName ?? ls.name ?? "SITE").Replace("LaunchPad", "PAD").Replace("Runway", "RWY").Trim();
                        if (clean.Length > 14) clean = clean.Substring(0, 14);

                        bool dup = false;
                        for (int k = 0; k < outList.Count; k++)
                        {
                            if (Math.Abs(outList[k].Lat - lat) < 0.01 && Math.Abs(outList[k].Lon - lon) < 0.01) { dup = true; break; }
                        }
                        if (!dup) outList.Add(new LandingSitePreset { Name = clean.ToUpperInvariant(), Lat = lat, Lon = lon });
                    }
                }
            }
            catch { }
        }

        private void InvokeAction(Action vt, MethodInfo lg)
        {
            try
            {
                if (Backend == TrajectoryBackendKind.VectorTrajectories) vt?.Invoke();
                else lg?.Invoke(null, null);
            }
            catch { }
        }

        private bool ReadBool(PropertyInfo vt, PropertyInfo lg, bool def = false)
        {
            PropertyInfo p = Backend == TrajectoryBackendKind.VectorTrajectories ? vt : lg;
            if (p == null) return def;
            try { return (bool)p.GetValue(null); } catch { return def; }
        }

        private static void WriteBool(PropertyInfo p, bool v)
        {
            if (p == null) return;
            try { p.SetValue(null, v); } catch { }
        }

        private double ReadDouble(PropertyInfo vt, PropertyInfo lg, double def)
        {
            PropertyInfo p = Backend == TrajectoryBackendKind.VectorTrajectories ? vt : lg;
            if (p == null) return def;
            try { return (double)p.GetValue(null); } catch { return def; }
        }

        private static void WriteDouble(PropertyInfo p, double v)
        {
            if (p == null) return;
            try { p.SetValue(null, v); } catch { }
        }

        private int ReadInt(PropertyInfo vt, PropertyInfo lg, int def)
        {
            PropertyInfo p = Backend == TrajectoryBackendKind.VectorTrajectories ? vt : lg;
            if (p == null) return def;
            try { return (int)p.GetValue(null); } catch { return def; }
        }

        private static void WriteInt(PropertyInfo p, int v)
        {
            if (p == null) return;
            try { p.SetValue(null, v); } catch { }
        }

        private static double GreatCircle(double r, double lat1, double lon1, double lat2, double lon2)
        {
            double p1 = lat1 * (Math.PI / 180.0);
            double p2 = lat2 * (Math.PI / 180.0);
            double dp = (lat2 - lat1) * (Math.PI / 180.0);
            double dl = WrapLon(lon2 - lon1) * (Math.PI / 180.0);
            double sdp = Math.Sin(dp * 0.5);
            double sdl = Math.Sin(dl * 0.5);
            double a = sdp * sdp + Math.Cos(p1) * Math.Cos(p2) * sdl * sdl;
            return 2.0 * r * Math.Atan2(Math.Sqrt(Math.Max(0.0, a)), Math.Sqrt(Math.Max(0.0, 1.0 - a)));
        }

        private static double WrapLon(double d)
        {
            while (d > 180.0) d -= 360.0;
            while (d < -180.0) d += 360.0;
            return d;
        }
    }
}
