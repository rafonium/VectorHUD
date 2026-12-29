using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace VectorHUD.Integrations
{
    public enum MjOpKind
    {
        // ORBIT (10)
        Circularize = 0,
        ChangeAp = 1,
        ChangePe = 2,
        ChangeBoth = 3,
        ChangeInc = 4,
        ChangeSma = 5,
        ChangeEcc = 6,
        ChangeLan = 7,
        ChangeLon = 8,
        Resonant = 9,

        // TARGET (5)
        Hohmann = 10,
        MatchPlanes = 11,
        MatchVelocity = 12,
        CourseCorrection = 13,
        LambertIntercept = 14,

        // TRANSFER (3)
        AdvancedTransfer = 15,
        ClassicTransfer = 16,
        MoonReturn = 17
    }

    public enum MjTimeRef
    {
        Computed = 0,
        Apoapsis = 1,
        Periapsis = 2,
        XFromNow = 3,
        Altitude = 4,
        ClosestApproach = 5,
        EqAscending = 6,
        EqDescending = 7,
        EqNearestAd = 8,
        EqHighestAd = 9,
        RelAscending = 10,
        RelDescending = 11,
        RelNearestAd = 12,
        RelHighestAd = 13
    }

    public sealed class MjOpParams
    {
        public MjTimeRef TimeRef = MjTimeRef.Apoapsis;
        public double LeadTimeSec = 30.0;
        public double AtAltitudeKm = 200.0;

        public double NewApKm = 400.0;
        public double NewPeKm = 200.0;
        public double NewIncDeg = 0.0;
        public double NewSmaKm = 800.0;
        public double NewEcc = 0.0;
        public double TargetLonDeg = 0.0;
        public int ResonNum = 2;
        public int ResonDen = 3;

        // Hohmann (OperationGeneric)
        public bool Capture = true;
        public bool PlanCapture = true;
        public bool Coplanar = false;
        public bool Rendezvous = true;
        public double LagTimeSec = 0.0;

        // Course Correction & Lambert
        public double FinalPeKm = 200.0;
        public double InterceptDistM = 200.0;
        public double InterceptTimeSec = 3600.0;

        // Transfers & Moon Return
        public bool WaitForPhaseAngle = true;
        public bool IncludeCaptureBurn = true;
        public double MoonReturnPeKm = 100.0;
        public double MaxArrivalSec = 86400.0 * 365.0;
    }

    /// <summary>
    /// Full cached-reflection Translation Layer over MechJeb2's entire Maneuver Planner (all 18 Operation classes),
    /// TimeSelector (14 TimeReference modes), NodeExecutor (ExecuteOne/All, Autowarp, RCSOnly, KillRoll, LeadTime,
    /// multi-stage NextNodeBurnTime), and AllGraphTransferCalculator / OptimizeEjection 3D Porkchop optimizer.
    /// Zero hard DLL dependency, zero per-frame reflection search.
    /// </summary>
    public sealed class MechJebManeuverBridge
    {
        private readonly MechJebBridge _mj;

        private bool _resolved;
        private Assembly _mjAsm;
        private object _lastCore;
        private object _coreTarget;
        private object _coreNode;

        // Core & VesselExtensions
        private FieldInfo _fCoreTarget;
        private FieldInfo _fCoreNode;
        private FieldInfo _fTargetLon;
        private MethodInfo _mPlaceNode;

        // Operation base & TimeSelector
        private Type _tOperation;
        private Type _tTimeSelector;
        private Type _tTimeReference;
        private MethodInfo _mOpMakeNodes;
        private MethodInfo _mOpGetError;
        private FieldInfo _fMpDv;
        private FieldInfo _fMpUt;

        private FieldInfo _fTsAllowed;
        private FieldInfo _fTsCurrent;
        private FieldInfo _fTsLeadTime;
        private FieldInfo _fTsCircAlt;

        // Editable types
        private PropertyInfo _pEdDoubleVal;
        private FieldInfo _fEdDoubleValConfig;
        private PropertyInfo _pEdIntVal;
        private Type _tEditableAngle;
        private ConstructorInfo _cEditableAngle;

        // NodeExecutor members
        private MethodInfo _mNodeExecOne;
        private MethodInfo _mNodeExecAll;
        private MethodInfo _mNodeAbort;
        private MethodInfo _mNodeBurnTime;
        private FieldInfo _fNodeState;
        private FieldInfo _fNodeAutowarp;
        private FieldInfo _fNodeRcsOnly;
        private FieldInfo _fNodeKillRoll;
        private FieldInfo _fNodeLeadTime;

        // TransferCalculator / AllGraphTransferCalculator (MechJeb2 native 3D Porkchop & OptimizeEjection!)
        private Type _tTransferCalc;
        private Type _tAllGraphCalc;
        private ConstructorInfo _cAllGraph;
        private ConstructorInfo _cLimitedTime;
        private PropertyInfo _pTcFinished;
        private PropertyInfo _pTcProgress;
        private FieldInfo _fTcStop;
        private FieldInfo _fTcComputed;
        private FieldInfo _fTcBestDate;
        private FieldInfo _fTcBestDur;
        private FieldInfo _fTcArrivalDate;
        private FieldInfo _fTcMinDep, _fTcMaxDep, _fTcMinTrv, _fTcMaxTrv;
        private MethodInfo _mTcDateFromIdx;
        private MethodInfo _mTcDurFromIdx;
        private MethodInfo _mTcOptimizeEjection;

        private readonly Dictionary<MjOpKind, object> _opInstances = new Dictionary<MjOpKind, object>();
        private readonly Dictionary<MjOpKind, FieldInfo> _opTimeSelectorField = new Dictionary<MjOpKind, FieldInfo>();
        private readonly Dictionary<MjOpKind, MjTimeRef[]> _opAllowedTimeRefs = new Dictionary<MjOpKind, MjTimeRef[]>();

        // Active MechJeb2 Porkchop worker (for ORBIT XFER MJ sub-mode)
        private object _mjWorker;
        private const int MjPlotW = 140;
        private const int MjPlotH = 96;
        private readonly Color32[] _mjPixels = new Color32[MjPlotW * MjPlotH];
        private Texture2D _mjTex;
        private bool _mjTexBuilt;
        private CelestialBody _mjWorkerTarget;
        private Orbit _mjWorkerOrigin;
        private bool _mjWorkerIncludeCap;

        public string LastMessage { get; private set; } = string.Empty;
        public bool LastWasError { get; private set; }

        public bool IsAvailable
        {
            get
            {
                EnsureBound();
                return _lastCore != null && _mPlaceNode != null;
            }
        }

        public MechJebManeuverBridge(MechJebBridge mj)
        {
            _mj = mj;
        }

        private void ResolveOnce()
        {
            if (_resolved) return;
            _resolved = true;
            _mjAsm = _mj?.MechJebAssembly;
            if (_mjAsm == null) return;

            try
            {
                const BindingFlags pubInst = BindingFlags.Public | BindingFlags.Instance | BindingFlags.FlattenHierarchy;
                const BindingFlags anyMember = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

                Type tCore = _mjAsm.GetType("MuMech.MechJebCore");
                if (tCore != null)
                {
                    _fCoreTarget = tCore.GetField("Target", pubInst);
                    _fCoreNode   = tCore.GetField("Node", pubInst);
                }

                Type tTgt = _mjAsm.GetType("MuMech.MechJebModuleTargetController");
                if (tTgt != null) _fTargetLon = tTgt.GetField("targetLongitude", pubInst);

                Type tVex = _mjAsm.GetType("MuMech.VesselExtensions");
                if (tVex != null)
                    _mPlaceNode = tVex.GetMethod("PlaceManeuverNode", BindingFlags.Public | BindingFlags.Static, null,
                        new[] { typeof(Vessel), typeof(Orbit), typeof(Vector3d), typeof(double) }, null);

                _tOperation = _mjAsm.GetType("MuMech.Operation");
                _tTimeSelector = _mjAsm.GetType("MuMech.TimeSelector");
                _tTimeReference = _mjAsm.GetType("MuMech.TimeReference");

                if (_tOperation != null && tTgt != null)
                {
                    _mOpMakeNodes = _tOperation.GetMethod("MakeNodes", new[] { typeof(Orbit), typeof(double), tTgt });
                    _mOpGetError  = _tOperation.GetMethod("GetErrorMessage", Type.EmptyTypes);
                }

                Type tMp = _mjAsm.GetType("MuMech.ManeuverParameters");
                if (tMp != null)
                {
                    _fMpDv = tMp.GetField("dV", pubInst);
                    _fMpUt = tMp.GetField("UT", pubInst);
                }

                if (_tTimeSelector != null)
                {
                    _fTsAllowed  = _tTimeSelector.GetField("_allowedTimeRef", anyMember);
                    _fTsCurrent  = _tTimeSelector.GetField("_currentTimeRef", anyMember);
                    _fTsLeadTime = _tTimeSelector.GetField("LeadTime", anyMember);
                    _fTsCircAlt  = _tTimeSelector.GetField("CircularizeAltitude", anyMember);
                }

                Type tEdD = _mjAsm.GetType("MuMech.EditableDouble");
                if (tEdD != null)
                {
                    _pEdDoubleVal = tEdD.GetProperty("Val", pubInst);
                    _fEdDoubleValConfig = tEdD.GetField("ValConfig", pubInst);
                }
                Type tEdI = _mjAsm.GetType("MuMech.EditableInt");
                if (tEdI != null) _pEdIntVal = tEdI.GetProperty("Val", pubInst);
                _tEditableAngle = _mjAsm.GetType("MuMech.EditableAngle");
                if (_tEditableAngle != null) _cEditableAngle = _tEditableAngle.GetConstructor(new[] { typeof(double) });

                Type tNode = _mjAsm.GetType("MuMech.MechJebModuleNodeExecutor");
                if (tNode != null)
                {
                    _mNodeExecOne  = tNode.GetMethod("ExecuteOneNode", new[] { typeof(object) });
                    _mNodeExecAll  = tNode.GetMethod("ExecuteAllNodes", new[] { typeof(object) });
                    _mNodeAbort    = tNode.GetMethod("Abort", Type.EmptyTypes);
                    _mNodeBurnTime = tNode.GetMethod("NextNodeBurnTime", Type.EmptyTypes);
                    _fNodeState    = tNode.GetField("State", pubInst);
                    _fNodeAutowarp = tNode.GetField("Autowarp", pubInst);
                    _fNodeRcsOnly  = tNode.GetField("RCSOnly", pubInst);
                    _fNodeKillRoll = tNode.GetField("KillRollRotation", pubInst);
                    _fNodeLeadTime = tNode.GetField("LeadTime", pubInst);
                }

                _tTransferCalc = _mjAsm.GetType("MuMech.TransferCalculator");
                _tAllGraphCalc = _mjAsm.GetType("MuMech.AllGraphTransferCalculator");
                if (_tTransferCalc != null && _tAllGraphCalc != null)
                {
                    _cAllGraph = _tAllGraphCalc.GetConstructor(new[]
                    {
                        typeof(Orbit), typeof(Orbit),
                        typeof(double), typeof(double), typeof(double), typeof(double),
                        typeof(int), typeof(int), typeof(bool)
                    });
                    _cLimitedTime = _tTransferCalc.GetConstructor(new[]
                    {
                        typeof(Orbit), typeof(Orbit),
                        typeof(double), typeof(double), typeof(double), typeof(bool)
                    });
                    _pTcFinished = _tTransferCalc.GetProperty("Finished", pubInst);
                    _pTcProgress = _tTransferCalc.GetProperty("Progress", pubInst);
                    _fTcStop     = _tTransferCalc.GetField("Stop", pubInst);
                    _fTcComputed = _tTransferCalc.GetField("Computed", pubInst);
                    _fTcBestDate = _tTransferCalc.GetField("BestDate", pubInst);
                    _fTcBestDur  = _tTransferCalc.GetField("BestDuration", pubInst);
                    _fTcArrivalDate = _tTransferCalc.GetField("ArrivalDate", pubInst);
                    _fTcMinDep = _tTransferCalc.GetField("MinDepartureTime", pubInst);
                    _fTcMaxDep = _tTransferCalc.GetField("MaxDepartureTime", pubInst);
                    _fTcMinTrv = _tTransferCalc.GetField("MinTransferTime", pubInst);
                    _fTcMaxTrv = _tTransferCalc.GetField("MaxTransferTime", pubInst);
                    _mTcDateFromIdx = _tTransferCalc.GetMethod("DateFromIndex", new[] { typeof(int) });
                    _mTcDurFromIdx  = _tTransferCalc.GetMethod("DurationFromIndex", new[] { typeof(int) });
                    _mTcOptimizeEjection = _tTransferCalc.GetMethod("OptimizeEjection", new[]
                    {
                        typeof(double), typeof(Orbit), typeof(CelestialBody),
                        typeof(double), typeof(double), typeof(double), typeof(bool)
                    });
                }

                // Instantiate all 18 Operation instances once & cache their TimeSelector handles
                RegisterOp(MjOpKind.Circularize,      "MuMech.OperationCircularize");
                RegisterOp(MjOpKind.ChangeAp,         "MuMech.OperationApoapsis");
                RegisterOp(MjOpKind.ChangePe,         "MuMech.OperationPeriapsis");
                RegisterOp(MjOpKind.ChangeBoth,       "MuMech.OperationEllipticize");
                RegisterOp(MjOpKind.ChangeInc,        "MuMech.OperationInclination");
                RegisterOp(MjOpKind.ChangeSma,        "MuMech.OperationSemiMajor");
                RegisterOp(MjOpKind.ChangeEcc,        "MuMech.OperationEccentricity");
                RegisterOp(MjOpKind.ChangeLan,        "MuMech.OperationLan");
                RegisterOp(MjOpKind.ChangeLon,        "MuMech.OperationLongitude");
                RegisterOp(MjOpKind.Resonant,         "MuMech.OperationResonantOrbit");
                RegisterOp(MjOpKind.Hohmann,          "MuMech.OperationGeneric");
                RegisterOp(MjOpKind.MatchPlanes,      "MuMech.OperationPlane");
                RegisterOp(MjOpKind.MatchVelocity,    "MuMech.OperationKillRelVel");
                RegisterOp(MjOpKind.CourseCorrection, "MuMech.OperationCourseCorrection");
                RegisterOp(MjOpKind.LambertIntercept, "MuMech.OperationLambert");
                RegisterOp(MjOpKind.AdvancedTransfer, "MuMech.OperationAdvancedTransfer");
                RegisterOp(MjOpKind.ClassicTransfer,  "MuMech.OperationInterplanetaryTransfer");
                RegisterOp(MjOpKind.MoonReturn,       "MuMech.OperationMoonReturn");
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] MechJebManeuverBridge resolve warning: " + ex.Message);
            }
        }

        private void RegisterOp(MjOpKind kind, string fullTypeName)
        {
            Type t = _mjAsm.GetType(fullTypeName);
            if (t == null) return;
            try
            {
                object inst = Activator.CreateInstance(t);
                _opInstances[kind] = inst;

                // Discover TimeSelector field (instance or static) by type match
                if (_tTimeSelector != null)
                {
                    const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
                    foreach (FieldInfo f in t.GetFields(flags))
                    {
                        if (f.FieldType == _tTimeSelector)
                        {
                            _opTimeSelectorField[kind] = f;
                            object ts = f.GetValue(f.IsStatic ? null : inst);
                            if (ts != null && _fTsAllowed != null)
                            {
                                Array arr = _fTsAllowed.GetValue(ts) as Array;
                                if (arr != null)
                                {
                                    var list = new List<MjTimeRef>(arr.Length);
                                    for (int i = 0; i < arr.Length; i++)
                                    {
                                        if (TryMapFromMjTimeRef(arr.GetValue(i).ToString(), out MjTimeRef tr))
                                            list.Add(tr);
                                    }
                                    _opAllowedTimeRefs[kind] = list.ToArray();
                                }
                            }
                            break;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[VectorHUD] Failed to init MJ2 op {fullTypeName}: {ex.Message}");
            }
        }

        private void EnsureBound()
        {
            ResolveOnce();
            object core = _mj?.ActiveCore;
            if (core == _lastCore) return;
            _lastCore = core;
            _coreTarget = null;
            _coreNode = null;
            if (core == null) return;
            try
            {
                _coreTarget = _fCoreTarget?.GetValue(core);
                _coreNode   = _fCoreNode?.GetValue(core);
            }
            catch { }
        }

        public MjTimeRef[] GetAllowedTimeRefs(MjOpKind kind)
        {
            ResolveOnce();
            if (_opAllowedTimeRefs.TryGetValue(kind, out MjTimeRef[] arr)) return arr;
            // Stock fallback allowed time refs
            switch (kind)
            {
                case MjOpKind.Circularize:
                case MjOpKind.ChangeAp:
                case MjOpKind.ChangePe:
                    return new[] { MjTimeRef.Apoapsis, MjTimeRef.Periapsis, MjTimeRef.XFromNow };
                case MjOpKind.MatchPlanes:
                    return new[] { MjTimeRef.RelHighestAd, MjTimeRef.RelNearestAd, MjTimeRef.RelAscending, MjTimeRef.RelDescending };
                case MjOpKind.MatchVelocity:
                    return new[] { MjTimeRef.ClosestApproach, MjTimeRef.XFromNow };
                default:
                    return Array.Empty<MjTimeRef>();
            }
        }

        /// <summary>
        /// Executes any of MechJeb2's 18 Operations using the exact active or chained post-node orbit,
        /// places all resulting maneuver nodes, and optionally starts NodeExecutor.
        /// </summary>
        public bool ExecuteOperation(Vessel v, MjOpKind kind, MjOpParams p, bool appendAfterLast, bool execAfter)
        {
            LastMessage = string.Empty;
            LastWasError = false;
            if (v == null || v.orbit == null || v.patchedConicSolver == null)
            {
                LastMessage = "NO ACTIVE FLIGHT ORBIT";
                LastWasError = true;
                return false;
            }

            EnsureBound();
            if (!IsAvailable || !_opInstances.TryGetValue(kind, out object op) || _mOpMakeNodes == null)
            {
                return ExecuteStockFallback(v, kind, p, appendAfterLast);
            }

            try
            {
                var nodes = v.patchedConicSolver.maneuverNodes;
                Orbit baseOrbit = v.orbit;
                double baseUt = Planetarium.GetUniversalTime();
                ManeuverNode toReplace = null;

                if (nodes.Count > 0)
                {
                    if (appendAfterLast)
                    {
                        ManeuverNode last = nodes[nodes.Count - 1];
                        baseUt = last.UT;
                        baseOrbit = last.nextPatch ?? v.orbit;
                    }
                    else
                    {
                        toReplace = nodes[nodes.Count - 1];
                        if (nodes.Count > 1)
                        {
                            ManeuverNode prev = nodes[nodes.Count - 2];
                            baseUt = prev.UT;
                            baseOrbit = prev.nextPatch ?? v.orbit;
                        }
                    }
                }

                ApplyOpParameters(kind, op, p);

                object rawList = _mOpMakeNodes.Invoke(op, new object[] { baseOrbit, baseUt, _coreTarget });
                string err = _mOpGetError?.Invoke(op, null) as string ?? string.Empty;

                if (rawList is IList list && list.Count > 0)
                {
                    if (toReplace != null) toReplace.RemoveSelf();

                    for (int i = 0; i < list.Count; i++)
                    {
                        object mp = list[i];
                        Vector3d dv = (Vector3d)_fMpDv.GetValue(mp);
                        double ut = (double)_fMpUt.GetValue(mp);
                        _mPlaceNode.Invoke(null, new object[] { v, baseOrbit, dv, ut });
                    }

                    if (execAfter)
                    {
                        if (list.Count > 1) ExecuteAllNodes();
                        else ExecuteOneNode();
                    }

                    LastMessage = !string.IsNullOrEmpty(err)
                        ? err
                        : (list.Count > 1 ? $"CREATED {list.Count} NODES" : "NODE CREATED");
                    LastWasError = false;
                    return true;
                }

                LastMessage = !string.IsNullOrEmpty(err) ? err : "COULD NOT COMPUTE NODE";
                LastWasError = true;
                return false;
            }
            catch (Exception ex)
            {
                Exception inner = ex.InnerException ?? ex;
                LastMessage = inner.Message;
                LastWasError = true;
                return false;
            }
        }

        private void ApplyOpParameters(MjOpKind kind, object op, MjOpParams p)
        {
            Type t = op.GetType();
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

            // Configure TimeSelector if this operation has one
            if (_opTimeSelectorField.TryGetValue(kind, out FieldInfo fTs))
            {
                object ts = fTs.GetValue(fTs.IsStatic ? null : op);
                if (ts != null) ApplyTimeSelector(ts, p);
            }

            switch (kind)
            {
                case MjOpKind.ChangeAp:
                    SetEdDouble(t.GetField("NewApA", flags)?.GetValue(op), p.NewApKm * 1000.0);
                    break;
                case MjOpKind.ChangePe:
                    SetEdDouble(t.GetField("NewPeA", flags)?.GetValue(op), p.NewPeKm * 1000.0);
                    break;
                case MjOpKind.ChangeBoth:
                    SetEdDouble(t.GetField("NewApA", flags)?.GetValue(op), p.NewApKm * 1000.0);
                    SetEdDouble(t.GetField("NewPeA", flags)?.GetValue(op), p.NewPeKm * 1000.0);
                    break;
                case MjOpKind.ChangeInc:
                    SetEdDouble(t.GetField("NewInc", flags)?.GetValue(op), p.NewIncDeg);
                    break;
                case MjOpKind.ChangeSma:
                    SetEdDouble(t.GetField("NewSma", flags)?.GetValue(op), p.NewSmaKm * 1000.0);
                    break;
                case MjOpKind.ChangeEcc:
                    SetEdDouble(t.GetField("NewEcc", flags)?.GetValue(op), p.NewEcc);
                    break;
                case MjOpKind.ChangeLan:
                case MjOpKind.ChangeLon:
                    if (_coreTarget != null && _fTargetLon != null && _cEditableAngle != null)
                        _fTargetLon.SetValue(_coreTarget, _cEditableAngle.Invoke(new object[] { p.TargetLonDeg }));
                    break;
                case MjOpKind.Resonant:
                    SetEdInt(t.GetField("ResonanceNumerator", flags)?.GetValue(op), Math.Max(1, p.ResonNum));
                    SetEdInt(t.GetField("ResonanceDenominator", flags)?.GetValue(op), Math.Max(1, p.ResonDen));
                    break;
                case MjOpKind.Hohmann:
                    t.GetField("Capture", flags)?.SetValue(op, p.Capture);
                    t.GetField("PlanCapture", flags)?.SetValue(op, p.PlanCapture);
                    t.GetField("Coplanar", flags)?.SetValue(op, p.Coplanar);
                    t.GetField("Rendezvous", flags)?.SetValue(op, p.Rendezvous);
                    SetEdDouble(t.GetField("LagTime", flags)?.GetValue(op), p.LagTimeSec);
                    break;
                case MjOpKind.CourseCorrection:
                    SetEdDouble(t.GetField("CourseCorrectFinalPeA", flags)?.GetValue(op), p.FinalPeKm * 1000.0);
                    SetEdDouble(t.GetField("InterceptDistance", flags)?.GetValue(op), p.InterceptDistM);
                    break;
                case MjOpKind.LambertIntercept:
                    SetEdDouble(t.GetField("InterceptInterval", flags)?.GetValue(op), Math.Max(60.0, p.InterceptTimeSec));
                    break;
                case MjOpKind.ClassicTransfer:
                    t.GetField("WaitForPhaseAngle", flags)?.SetValue(op, p.WaitForPhaseAngle);
                    break;
                case MjOpKind.MoonReturn:
                    SetEdDouble(t.GetField("MoonReturnAltitude", flags)?.GetValue(op), p.MoonReturnPeKm * 1000.0);
                    break;
            }
        }

        private void ApplyTimeSelector(object ts, MjOpParams p)
        {
            if (_fTsAllowed == null || _fTsCurrent == null) return;
            Array allowed = _fTsAllowed.GetValue(ts) as Array;
            if (allowed == null || allowed.Length == 0) return;

            string wantName = MapToMjTimeRefName(p.TimeRef);
            int idx = 0;
            for (int i = 0; i < allowed.Length; i++)
            {
                if (string.Equals(allowed.GetValue(i).ToString(), wantName, StringComparison.Ordinal))
                {
                    idx = i;
                    break;
                }
            }
            _fTsCurrent.SetValue(ts, idx);

            if (_fTsLeadTime != null) SetEdDouble(_fTsLeadTime.GetValue(ts), Math.Max(0.0, p.LeadTimeSec));
            if (_fTsCircAlt != null) SetEdDouble(_fTsCircAlt.GetValue(ts), Math.Max(1000.0, p.AtAltitudeKm * 1000.0));
        }

        // --- Seamless TWP Porkchop -> MechJeb2 3D OptimizeEjection Node Placement! ---
        public bool PlotFromTwpSolution(Vessel v, TwpTransferSolution sol, bool appendAfterLast, bool execAfter)
        {
            LastMessage = string.Empty;
            LastWasError = false;
            if (!sol.Valid || sol.Origin == null || sol.Destination == null)
            {
                LastMessage = "SELECT A PORKCHOP POINT FIRST";
                LastWasError = true;
                return false;
            }
            if (v == null || v.orbit == null || v.patchedConicSolver == null)
            {
                LastMessage = "SWITCH TO AN ORBITING VESSEL TO PLOT NODE";
                LastWasError = true;
                return false;
            }
            EnsureBound();
            if (!IsAvailable || _cAllGraph == null || _mTcOptimizeEjection == null)
            {
                LastMessage = "MECHJEB CORE REQUIRED ON VESSEL";
                LastWasError = true;
                return false;
            }
            if (v.orbit.referenceBody != sol.Origin)
            {
                LastMessage = $"VESSEL MUST ORBIT {sol.Origin.bodyName.ToUpperInvariant()}";
                LastWasError = true;
                return false;
            }
            if (v.orbit.eccentricity >= 1.0)
            {
                LastMessage = "INITIAL ORBIT MUST NOT BE HYPERBOLIC";
                LastWasError = true;
                return false;
            }

            try
            {
                var nodes = v.patchedConicSolver.maneuverNodes;
                Orbit baseOrbit = v.orbit;
                double earliestUt = Planetarium.GetUniversalTime();
                ManeuverNode toReplace = null;
                if (nodes.Count > 0)
                {
                    if (appendAfterLast)
                    {
                        var last = nodes[nodes.Count - 1];
                        earliestUt = last.UT;
                        baseOrbit = last.nextPatch ?? v.orbit;
                    }
                    else
                    {
                        toReplace = nodes[nodes.Count - 1];
                        if (nodes.Count > 1)
                        {
                            var prev = nodes[nodes.Count - 2];
                            earliestUt = prev.UT;
                            baseOrbit = prev.nextPatch ?? v.orbit;
                        }
                    }
                }

                // Construct a minimal 2x2 calculator solely to initialize _origin/_destination for OptimizeEjection
                object calc = _cAllGraph.Invoke(new object[]
                {
                    baseOrbit, sol.Destination.orbit,
                    sol.DepartureUT, sol.DepartureUT + 3600.0,
                    sol.TravelTime, sol.TravelTime + 3600.0,
                    2, 2, sol.IncludeCapture
                });
                _fTcStop?.SetValue(calc, true);

                double targetPeR = sol.Destination.Radius + (sol.IncludeCapture ? sol.FinalAltM : Math.Max(50000.0, sol.Destination.atmosphereDepth + 20000.0));
                object rawList = _mTcOptimizeEjection.Invoke(calc, new object[]
                {
                    sol.DepartureUT, baseOrbit, sol.Destination,
                    sol.ArrivalUT, earliestUt, targetPeR, sol.IncludeCapture
                });

                if (rawList is IList list && list.Count > 0)
                {
                    if (toReplace != null) toReplace.RemoveSelf();
                    for (int i = 0; i < list.Count; i++)
                    {
                        object mp = list[i];
                        Vector3d dv = (Vector3d)_fMpDv.GetValue(mp);
                        double ut = (double)_fMpUt.GetValue(mp);
                        _mPlaceNode.Invoke(null, new object[] { v, baseOrbit, dv, ut });
                    }
                    if (execAfter)
                    {
                        if (list.Count > 1) ExecuteAllNodes();
                        else ExecuteOneNode();
                    }
                    LastMessage = list.Count > 1 ? "EJECTION + CAPTURE NODES PLOTTED" : "EJECTION NODE PLOTTED";
                    LastWasError = false;
                    return true;
                }

                LastMessage = "EJECTION OPTIMIZATION RETURNED NO NODES";
                LastWasError = true;
                return false;
            }
            catch (Exception ex)
            {
                LastMessage = (ex.InnerException ?? ex).Message;
                LastWasError = true;
                return false;
            }
        }

        // --- MechJeb2 Native Porkchop Worker (for ORBIT XFER MJ sub-mode) ---
        public bool MjPorkchopRunning => _mjWorker != null && _pTcFinished != null && !(bool)_pTcFinished.GetValue(_mjWorker);
        public bool MjPorkchopReady => _mjWorker != null && _pTcFinished != null && (bool)_pTcFinished.GetValue(_mjWorker);
        public int MjPorkchopProgress => _mjWorker != null && _pTcProgress != null ? (int)_pTcProgress.GetValue(_mjWorker) : 0;

        public void CancelMjPorkchop()
        {
            if (_mjWorker != null)
            {
                try { _fTcStop?.SetValue(_mjWorker, true); } catch { }
                _mjWorker = null;
            }
            _mjTexBuilt = false;
        }

        public bool StartMjPorkchop(Vessel v, CelestialBody dest, bool limitedTime, double maxArrivalSec, bool includeCapture)
        {
            CancelMjPorkchop();
            EnsureBound();
            if (!IsAvailable || v?.orbit == null || dest?.orbit == null || _cAllGraph == null)
            {
                LastMessage = "REQUIRES ORBITING VESSEL + TARGET PLANET";
                LastWasError = true;
                return false;
            }
            if (v.orbit.eccentricity >= 1.0)
            {
                LastMessage = "ORBIT MUST NOT BE HYPERBOLIC";
                LastWasError = true;
                return false;
            }
            if (v.orbit.referenceBody.referenceBody != dest.orbit.referenceBody || v.orbit.referenceBody == dest)
            {
                LastMessage = "TARGET MUST ORBIT SAME PARENT BODY";
                LastWasError = true;
                return false;
            }

            try
            {
                double now = Planetarium.GetUniversalTime();
                _mjWorkerOrigin = v.orbit;
                _mjWorkerTarget = dest;
                _mjWorkerIncludeCap = includeCapture;

                if (limitedTime && _cLimitedTime != null)
                {
                    _mjWorker = _cLimitedTime.Invoke(new object[]
                    {
                        v.orbit, dest.orbit, now, Math.Max(86400.0, maxArrivalSec), 43200.0, includeCapture
                    });
                }
                else
                {
                    TwpBridge.ComputeDefaultWindow(v.orbit.referenceBody, dest, now,
                        out double depMin, out double depMax, out double trvMin, out double trvMax);
                    _mjWorker = _cAllGraph.Invoke(new object[]
                    {
                        v.orbit, dest.orbit, depMin, depMax, trvMin, trvMax, MjPlotW, MjPlotH, includeCapture
                    });
                }
                _mjTexBuilt = false;
                LastMessage = "COMPUTING MJ2 TRANSFER...";
                LastWasError = false;
                return true;
            }
            catch (Exception ex)
            {
                LastMessage = (ex.InnerException ?? ex).Message;
                LastWasError = true;
                return false;
            }
        }

        public Texture2D GetMjPorkchopTexture(out int bestX, out int bestY, out int asapY)
        {
            bestX = 0; bestY = 0; asapY = 0;
            if (!MjPorkchopReady) return _mjTex;

            try
            {
                bestX = (int)_fTcBestDate.GetValue(_mjWorker);
                bestY = (int)_fTcBestDur.GetValue(_mjWorker);
                double[,] comp = _fTcComputed.GetValue(_mjWorker) as double[,];
                if (comp == null) return _mjTex;

                int w = comp.GetLength(0);
                int h = comp.GetLength(1);
                double asapMin = double.MaxValue;
                for (int y = 0; y < h; y++)
                {
                    double dv0 = comp[0, y];
                    if (dv0 > 0.0 && dv0 < asapMin) { asapMin = dv0; asapY = y; }
                }

                if (!_mjTexBuilt && w == MjPlotW && h == MjPlotH)
                {
                    double minDv = double.MaxValue, maxDv = 0.0, sumLog = 0.0, sumSq = 0.0;
                    int cnt = 0;
                    for (int x = 0; x < w; x++)
                    {
                        for (int y = 0; y < h; y++)
                        {
                            double d = comp[x, y];
                            if (d > 1.0 && !double.IsNaN(d) && !double.IsInfinity(d))
                            {
                                double lg = Math.Log(d);
                                sumLog += lg; sumSq += lg * lg; cnt++;
                                if (d < minDv) minDv = d;
                                if (d > maxDv) maxDv = d;
                            }
                        }
                    }
                    double logMin = cnt > 0 ? Math.Log(minDv) : 0.0;
                    double mean = cnt > 0 ? sumLog / cnt : 0.0;
                    double std = cnt > 1 ? Math.Sqrt(Math.Max(0.0, sumSq / cnt - mean * mean)) : 1.0;
                    double logMax = cnt > 0 ? Math.Min(Math.Log(maxDv), mean + 1.8 * std) : 1.0;
                    double inv = logMax > logMin + 1e-6 ? 1.0 / (logMax - logMin) : 1.0;
                    Color32 bad = new Color32(10, 14, 22, 255);

                    for (int y = 0; y < h; y++)
                    {
                        for (int x = 0; x < w; x++)
                        {
                            double d = comp[x, y];
                            int idx = y * w + x;
                            _mjPixels[idx] = (d > 1.0 && !double.IsNaN(d) && !double.IsInfinity(d))
                                ? TwpBridge.SampleTacticalPalette((float)((Math.Log(d) - logMin) * inv))
                                : bad;
                        }
                    }

                    if (_mjTex == null)
                    {
                        _mjTex = new Texture2D(MjPlotW, MjPlotH, TextureFormat.RGBA32, false);
                        _mjTex.wrapMode = TextureWrapMode.Clamp;
                        _mjTex.filterMode = FilterMode.Bilinear;
                    }
                    _mjTex.SetPixels32(_mjPixels);
                    _mjTex.Apply(false, false);
                    _mjTexBuilt = true;
                }
            }
            catch { }

            return _mjTex;
        }

        public bool GetMjPorkchopPointInfo(int gx, int gy, out double dv, out double depUt, out double trvSec)
        {
            dv = 0.0; depUt = 0.0; trvSec = 0.0;
            if (!MjPorkchopReady) return false;
            try
            {
                double[,] comp = _fTcComputed.GetValue(_mjWorker) as double[,];
                if (comp == null) return false;
                gx = Mathf.Clamp(gx, 0, comp.GetLength(0) - 1);
                gy = Mathf.Clamp(gy, 0, comp.GetLength(1) - 1);
                dv = comp[gx, gy];
                depUt = (double)_mTcDateFromIdx.Invoke(_mjWorker, new object[] { gx });
                trvSec = (double)_mTcDurFromIdx.Invoke(_mjWorker, new object[] { gy });
                return dv > 0.0 && !double.IsNaN(dv);
            }
            catch { return false; }
        }

        public bool PlotFromMjPorkchop(Vessel v, int gx, int gy, double targetPeKm, bool execAfter)
        {
            LastMessage = string.Empty;
            LastWasError = false;
            if (!MjPorkchopReady || v?.orbit == null || _mjWorkerTarget == null)
            {
                LastMessage = "COMPUTE TRANSFER FIRST";
                LastWasError = true;
                return false;
            }
            try
            {
                double depUt = (double)_mTcDateFromIdx.Invoke(_mjWorker, new object[] { gx });
                double trv = (double)_mTcDurFromIdx.Invoke(_mjWorker, new object[] { gy });
                double targetPeR = _mjWorkerTarget.Radius + Math.Max(1000.0, targetPeKm * 1000.0);
                object rawList = _mTcOptimizeEjection.Invoke(_mjWorker, new object[]
                {
                    depUt, _mjWorkerOrigin, _mjWorkerTarget, depUt + trv, Planetarium.GetUniversalTime(), targetPeR, _mjWorkerIncludeCap
                });
                if (rawList is IList list && list.Count > 0)
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        object mp = list[i];
                        Vector3d dv = (Vector3d)_fMpDv.GetValue(mp);
                        double ut = (double)_fMpUt.GetValue(mp);
                        _mPlaceNode.Invoke(null, new object[] { v, _mjWorkerOrigin, dv, ut });
                    }
                    if (execAfter)
                    {
                        if (list.Count > 1) ExecuteAllNodes();
                        else ExecuteOneNode();
                    }
                    LastMessage = list.Count > 1 ? "EJECTION + CAPTURE PLOTTED" : "TRANSFER NODE PLOTTED";
                    LastWasError = false;
                    return true;
                }
                LastMessage = "OPTIMIZATION RETURNED NO NODES";
                LastWasError = true;
                return false;
            }
            catch (Exception ex)
            {
                LastMessage = (ex.InnerException ?? ex).Message;
                LastWasError = true;
                return false;
            }
        }

        // --- Full NodeExecutor Control ---
        public bool IsNodeExecuting => _mj != null && _mj.IsNodeExecuting();

        public void ExecuteOneNode()
        {
            EnsureBound();
            Vessel v = FlightGlobals.ActiveVessel;
            if (_coreNode == null || _mNodeExecOne == null || v?.patchedConicSolver == null || v.patchedConicSolver.maneuverNodes.Count == 0) return;
            try { _mNodeExecOne.Invoke(_coreNode, new object[] { this }); }
            catch (Exception ex) { Debug.LogWarning("[VectorHUD] ExecuteOneNode failed: " + (ex.InnerException?.Message ?? ex.Message)); }
        }

        public void ExecuteAllNodes()
        {
            EnsureBound();
            Vessel v = FlightGlobals.ActiveVessel;
            if (_coreNode == null || _mNodeExecAll == null || v?.patchedConicSolver == null || v.patchedConicSolver.maneuverNodes.Count == 0) return;
            try { _mNodeExecAll.Invoke(_coreNode, new object[] { this }); }
            catch (Exception ex) { Debug.LogWarning("[VectorHUD] ExecuteAllNodes failed: " + (ex.InnerException?.Message ?? ex.Message)); }
        }

        public void AbortExecution()
        {
            EnsureBound();
            if (_coreNode == null || _mNodeAbort == null) return;
            try { _mNodeAbort.Invoke(_coreNode, null); }
            catch { }
        }

        public string GetNextNodeBurnTimeText()
        {
            EnsureBound();
            if (_coreNode == null || _mNodeBurnTime == null) return null;
            try
            {
                string s = _mNodeBurnTime.Invoke(_coreNode, null) as string;
                return (!string.IsNullOrEmpty(s) && s != "-") ? s : null;
            }
            catch { return null; }
        }

        public bool Autowarp
        {
            get { EnsureBound(); return _coreNode != null && _fNodeAutowarp != null && (bool)_fNodeAutowarp.GetValue(_coreNode); }
            set { EnsureBound(); if (_coreNode != null && _fNodeAutowarp != null) _fNodeAutowarp.SetValue(_coreNode, value); }
        }

        public bool RcsOnly
        {
            get { EnsureBound(); return _coreNode != null && _fNodeRcsOnly != null && (bool)_fNodeRcsOnly.GetValue(_coreNode); }
            set { EnsureBound(); if (_coreNode != null && _fNodeRcsOnly != null) _fNodeRcsOnly.SetValue(_coreNode, value); }
        }

        public bool KillRollRotation
        {
            get { EnsureBound(); return _coreNode != null && _fNodeKillRoll != null && (bool)_fNodeKillRoll.GetValue(_coreNode); }
            set { EnsureBound(); if (_coreNode != null && _fNodeKillRoll != null) _fNodeKillRoll.SetValue(_coreNode, value); }
        }

        public double LeadTimeSec
        {
            get
            {
                EnsureBound();
                object ed = _coreNode != null && _fNodeLeadTime != null ? _fNodeLeadTime.GetValue(_coreNode) : null;
                return GetEdDouble(ed, 3.0);
            }
            set
            {
                EnsureBound();
                object ed = _coreNode != null && _fNodeLeadTime != null ? _fNodeLeadTime.GetValue(_coreNode) : null;
                SetEdDouble(ed, Math.Max(0.0, value));
            }
        }

        public void Dispose()
        {
            CancelMjPorkchop();
            if (_mjTex != null)
            {
                UnityEngine.Object.Destroy(_mjTex);
                _mjTex = null;
            }
        }

        // --- Stock Keplerian Fallback (when vessel lacks MechJebCore) ---
        private bool ExecuteStockFallback(Vessel v, MjOpKind kind, MjOpParams p, bool appendAfterLast)
        {
            Orbit o = v.orbit;
            double utNow = Planetarium.GetUniversalTime();
            var nodes = v.patchedConicSolver.maneuverNodes;
            ManeuverNode toReplace = null;
            if (nodes.Count > 0)
            {
                if (appendAfterLast) { utNow = nodes[nodes.Count - 1].UT; o = nodes[nodes.Count - 1].nextPatch ?? o; }
                else { toReplace = nodes[nodes.Count - 1]; if (nodes.Count > 1) { utNow = nodes[nodes.Count - 2].UT; o = nodes[nodes.Count - 2].nextPatch ?? o; } }
            }

            double mu = o.referenceBody.gravParameter;
            double bodyR = o.referenceBody.Radius;
            double burnUt = p.TimeRef == MjTimeRef.Periapsis ? utNow + o.timeToPe
                : (p.TimeRef == MjTimeRef.XFromNow ? utNow + Math.Max(5.0, p.LeadTimeSec) : utNow + o.timeToAp);

            Vector3d rVec = o.getRelativePositionAtUT(burnUt);
            Vector3d vVec = o.getOrbitalVelocityAtUT(burnUt);
            double rMag = rVec.magnitude;
            Vector3d dv = Vector3d.zero;

            if (kind == MjOpKind.Circularize)
            {
                double vCirc = Math.Sqrt(mu / rMag);
                Vector3d horiz = Vector3d.Exclude(rVec.normalized, vVec).normalized;
                dv = horiz * vCirc - vVec;
            }
            else if (kind == MjOpKind.ChangeAp || kind == MjOpKind.ChangePe)
            {
                double altKm = kind == MjOpKind.ChangeAp ? p.NewApKm : p.NewPeKm;
                double targetR = bodyR + Math.Max(10.0, altKm) * 1000.0;
                double newSma = 0.5 * (rMag + targetR);
                double vNew = Math.Sqrt(Math.Max(0.0, mu * (2.0 / rMag - 1.0 / newSma)));
                dv = vVec.normalized * (vNew - vVec.magnitude);
            }
            else
            {
                LastMessage = "MECHJEB CORE REQUIRED FOR THIS OP";
                LastWasError = true;
                return false;
            }

            if (toReplace != null) toReplace.RemoveSelf();
            Vector3d pro = vVec.normalized;
            Vector3d nml = o.GetOrbitNormal().normalized;
            Vector3d rad = Vector3d.Cross(pro, nml).normalized;
            Vector3d nodeDv = new Vector3d(Vector3d.Dot(dv, rad), Vector3d.Dot(dv, nml), Vector3d.Dot(dv, pro));
            ManeuverNode node = v.patchedConicSolver.AddManeuverNode(burnUt);
            node.OnGizmoUpdated(nodeDv, burnUt);
            LastMessage = "NODE CREATED (STOCK FALLBACK)";
            return true;
        }

        private void SetEdDouble(object ed, double val)
        {
            if (ed == null) return;
            if (_pEdDoubleVal != null && _pEdDoubleVal.CanWrite) _pEdDoubleVal.SetValue(ed, val);
            else _fEdDoubleValConfig?.SetValue(ed, val);
        }

        private double GetEdDouble(object ed, double fallback)
        {
            if (ed == null) return fallback;
            try
            {
                if (_pEdDoubleVal != null) return (double)_pEdDoubleVal.GetValue(ed);
                if (_fEdDoubleValConfig != null) return (double)_fEdDoubleValConfig.GetValue(ed);
            }
            catch { }
            return fallback;
        }

        private void SetEdInt(object ed, int val)
        {
            if (ed == null || _pEdIntVal == null) return;
            _pEdIntVal.SetValue(ed, val);
        }

        public static string ShortTimeRefLabel(MjTimeRef r)
        {
            switch (r)
            {
                case MjTimeRef.Computed:        return "OPT";
                case MjTimeRef.Apoapsis:        return "AP";
                case MjTimeRef.Periapsis:       return "PE";
                case MjTimeRef.XFromNow:        return "IN Δt";
                case MjTimeRef.Altitude:        return "ALT";
                case MjTimeRef.ClosestApproach: return "CLST";
                case MjTimeRef.EqAscending:     return "EQ AN";
                case MjTimeRef.EqDescending:    return "EQ DN";
                case MjTimeRef.EqNearestAd:     return "NR EQ";
                case MjTimeRef.EqHighestAd:     return "CHPST";
                case MjTimeRef.RelAscending:    return "AN";
                case MjTimeRef.RelDescending:   return "DN";
                case MjTimeRef.RelNearestAd:    return "NR AD";
                case MjTimeRef.RelHighestAd:    return "CHPST";
                default:                        return "AP";
            }
        }

        private static string MapToMjTimeRefName(MjTimeRef r)
        {
            switch (r)
            {
                case MjTimeRef.Computed:        return "COMPUTED";
                case MjTimeRef.Apoapsis:        return "APOAPSIS";
                case MjTimeRef.Periapsis:       return "PERIAPSIS";
                case MjTimeRef.XFromNow:        return "X_FROM_NOW";
                case MjTimeRef.Altitude:        return "ALTITUDE";
                case MjTimeRef.ClosestApproach: return "CLOSEST_APPROACH";
                case MjTimeRef.EqAscending:     return "EQ_ASCENDING";
                case MjTimeRef.EqDescending:    return "EQ_DESCENDING";
                case MjTimeRef.EqNearestAd:     return "EQ_NEAREST_AD";
                case MjTimeRef.EqHighestAd:     return "EQ_HIGHEST_AD";
                case MjTimeRef.RelAscending:    return "REL_ASCENDING";
                case MjTimeRef.RelDescending:   return "REL_DESCENDING";
                case MjTimeRef.RelNearestAd:    return "REL_NEAREST_AD";
                case MjTimeRef.RelHighestAd:    return "REL_HIGHEST_AD";
                default:                        return "APOAPSIS";
            }
        }

        private static bool TryMapFromMjTimeRef(string name, out MjTimeRef r)
        {
            switch (name)
            {
                case "COMPUTED":         r = MjTimeRef.Computed; return true;
                case "APOAPSIS":         r = MjTimeRef.Apoapsis; return true;
                case "PERIAPSIS":        r = MjTimeRef.Periapsis; return true;
                case "X_FROM_NOW":       r = MjTimeRef.XFromNow; return true;
                case "ALTITUDE":         r = MjTimeRef.Altitude; return true;
                case "CLOSEST_APPROACH": r = MjTimeRef.ClosestApproach; return true;
                case "EQ_ASCENDING":     r = MjTimeRef.EqAscending; return true;
                case "EQ_DESCENDING":    r = MjTimeRef.EqDescending; return true;
                case "EQ_NEAREST_AD":    r = MjTimeRef.EqNearestAd; return true;
                case "EQ_HIGHEST_AD":    r = MjTimeRef.EqHighestAd; return true;
                case "REL_ASCENDING":    r = MjTimeRef.RelAscending; return true;
                case "REL_DESCENDING":   r = MjTimeRef.RelDescending; return true;
                case "REL_NEAREST_AD":   r = MjTimeRef.RelNearestAd; return true;
                case "REL_HIGHEST_AD":   r = MjTimeRef.RelHighestAd; return true;
                default:                 r = MjTimeRef.Apoapsis; return false;
            }
        }
    }
}
