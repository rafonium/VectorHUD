using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using Contracts;
using UnityEngine;

namespace VectorHUD.Integrations
{
    public struct TwpTransferSolution
    {
        public bool Valid;
        public CelestialBody Origin;
        public CelestialBody Destination;
        public double DepartureUT;
        public double TravelTime;
        public double ArrivalUT;
        public double InitAltM;
        public double InitIncDeg;
        public double FinalAltM;
        public bool IncludeCapture;
        public double DvEjection;
        public double DvInjection;
        public double DvTotal;
        public double PhaseAngleDeg;
        public double EjectionAngleDeg;
        public double EjectionIncDeg;
        public double EjectionLanDeg;
        public double InsertionIncDeg;
        public Vector3d EjectionVector;
        public Vector3d PeriDirection;
    }

    /// <summary>
    /// Soft-optional cached-reflection Translation Layer over TransferWindowPlanner.dll (v1.9+).
    /// Provides:
    /// - Background-thread Porkchop computation via TWP's LambertSolver.TransferDeltaV (0 main-thread stall).
    /// - Reusable Texture2D heatmap in VectorHUD's tactical aerospace palette (0 GC steady state).
    /// - Direct control of TWP's 3D Map View renderers (PhaseAngle, EjectAngle) + ParkingOrbit ContractOrbitRenderer.
    /// - Stock KSP AlarmClockScenario alarm creation & reversible hiding of TWP's legacy IMGUI window.
    /// </summary>
    public sealed class TwpBridge
    {
        public bool IsInstalled { get; private set; }

        public const int GridW = 140;
        public const int GridH = 96;

        // Cached TWP reflection handles
        private Assembly _twpAsm;
        private Type _tLambert;
        private MethodInfo _mTransferDvOut; // TransferDeltaV(CB, CB, double, double, double, double, double?, out TransferDetails)
        private Type _tDetails;
        private PropertyInfo _pDetDvEj, _pDetDvInj, _pDetDvTot, _pDetPhase, _pDetEjAng, _pDetEjInc, _pDetEjLan, _pDetInsInc, _pDetEjVec, _pDetPeriDir;

        private Type _tMainMb;
        private FieldInfo _fMainWindow;
        private FieldInfo _fMainPhase;
        private FieldInfo _fMainEject;
        private PropertyInfo _pWinVisible;

        private MethodInfo _mPhaseDraw3;
        private MethodInfo _mPhaseHide;
        private PropertyInfo _pPhaseIsDrawing;
        private MethodInfo _mEjectDraw3;
        private MethodInfo _mEjectHide;
        private PropertyInfo _pEjectIsDrawing;

        private UnityEngine.Object _cachedMb;
        private ContractOrbitRenderer _parkingRenderer;
        private bool _phaseOverlayOn;
        private bool _ejectOverlayOn;
        private bool _orbitOverlayOn;

        // Background Porkchop worker state
        private int _jobGen;
        private volatile bool _running;
        private volatile bool _finished;
        private volatile int _progress;
        private volatile bool _texDirty;

        private CelestialBody _jobOrigin, _jobDest;
        private double _jobDepMin, _jobDepMax, _jobTrvMin, _jobTrvMax;
        private double _jobInitAltM, _jobInitIncRad;
        private double? _jobFinalAltM;
        private bool _jobCapture;

        private readonly double[] _dvGrid = new double[GridW * GridH];
        private readonly Color32[] _pixelBuf = new Color32[GridW * GridH];
        private Texture2D _porkchopTex;

        public int BestX { get; private set; }
        public int BestY { get; private set; }
        public int AsapY { get; private set; }
        public double MinDv { get; private set; }
        public double MaxDv { get; private set; }
        public double DepMin => _jobDepMin;
        public double DepMax => _jobDepMax;
        public double TrvMin => _jobTrvMin;
        public double TrvMax => _jobTrvMax;

        public bool IsRunning => _running;
        public bool IsReady => _finished && !_running;
        public int Progress => _progress;
        public bool PhaseOverlayOn => _phaseOverlayOn;
        public bool EjectOverlayOn => _ejectOverlayOn;
        public bool OrbitOverlayOn => _orbitOverlayOn;

        public TwpBridge()
        {
            ResolveOnce();
        }

        private void ResolveOnce()
        {
            try
            {
                foreach (var la in AssemblyLoader.loadedAssemblies)
                {
                    if (la.assembly != null && string.Equals(la.assembly.GetName().Name, "TransferWindowPlanner", StringComparison.OrdinalIgnoreCase))
                    {
                        _twpAsm = la.assembly;
                        break;
                    }
                }
                if (_twpAsm == null) return;

                const BindingFlags anyInst = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                _tLambert = _twpAsm.GetType("LambertSolver");
                _tDetails = _twpAsm.GetType("TransferWindowPlanner.TransferDetails");
                if (_tLambert == null || _tDetails == null) return;

                _mTransferDvOut = _tLambert.GetMethod("TransferDeltaV", new[]
                {
                    typeof(CelestialBody), typeof(CelestialBody),
                    typeof(double), typeof(double), typeof(double), typeof(double),
                    typeof(double?), _tDetails.MakeByRefType()
                });
                if (_mTransferDvOut == null) return;

                _pDetDvEj    = _tDetails.GetProperty("DVEjection", anyInst);
                _pDetDvInj   = _tDetails.GetProperty("DVInjection", anyInst);
                _pDetDvTot   = _tDetails.GetProperty("DVTotal", anyInst);
                _pDetPhase   = _tDetails.GetProperty("PhaseAngle", anyInst);
                _pDetEjAng   = _tDetails.GetProperty("EjectionAngle", anyInst);
                _pDetEjInc   = _tDetails.GetProperty("EjectionInclination", anyInst);
                _pDetEjLan   = _tDetails.GetProperty("EjectionLongitudeOfAscendingNode", anyInst);
                _pDetInsInc  = _tDetails.GetProperty("InsertionInclination", anyInst);
                _pDetEjVec   = _tDetails.GetProperty("EjectionVector", anyInst);
                _pDetPeriDir = _tDetails.GetProperty("PeriDirection", anyInst);

                _tMainMb = _twpAsm.GetType("TransferWindowPlanner.TransferWindowPlanner");
                if (_tMainMb != null)
                {
                    _fMainWindow = _tMainMb.GetField("windowMain", anyInst);
                    _fMainPhase  = _tMainMb.GetField("PhaseAngle", anyInst);
                    _fMainEject  = _tMainMb.GetField("EjectAngle", anyInst);
                }

                Type tWin = _twpAsm.GetType("TransferWindowPlanner.TWPWindow");
                if (tWin != null)
                    _pWinVisible = tWin.GetProperty("Visible", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.FlattenHierarchy);

                Type tPhase = _twpAsm.GetType("TransferWindowPlanner.AngleRenderPhase");
                if (tPhase != null)
                {
                    _mPhaseDraw3    = tPhase.GetMethod("DrawAngle", new[] { typeof(CelestialBody), typeof(CelestialBody), typeof(double) });
                    _mPhaseHide     = tPhase.GetMethod("HideAngle", Type.EmptyTypes);
                    _pPhaseIsDrawing = tPhase.GetProperty("isDrawing", anyInst);
                }

                Type tEject = _twpAsm.GetType("TransferWindowPlanner.AngleRenderEject2");
                if (tEject != null)
                {
                    _mEjectDraw3     = tEject.GetMethod("DrawAngle", new[] { typeof(CelestialBody), typeof(Vector3d), typeof(Vector3d) });
                    _mEjectHide      = tEject.GetMethod("HideAngle", Type.EmptyTypes);
                    _pEjectIsDrawing = tEject.GetProperty("isDrawing", anyInst);
                }

                IsInstalled = true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] TwpBridge init warning: " + ex.Message);
                IsInstalled = false;
            }
        }

        private UnityEngine.Object GetMainInstance()
        {
            if (!IsInstalled || _tMainMb == null) return null;
            if (_cachedMb != null) return _cachedMb;
            try { _cachedMb = UnityEngine.Object.FindObjectOfType(_tMainMb); }
            catch { _cachedMb = null; }
            return _cachedMb;
        }

        /// <summary>
        /// Safely hides TWP's legacy IMGUI window without disabling its 3D Map View angle renderers or solver.
        /// </summary>
        public void SetStockUiHidden(bool hidden)
        {
            if (!hidden || !IsInstalled) return;
            try
            {
                object mb = GetMainInstance();
                if (mb == null || _fMainWindow == null || _pWinVisible == null) return;
                object win = _fMainWindow.GetValue(mb);
                if (win != null && (bool)_pWinVisible.GetValue(win))
                    _pWinVisible.SetValue(win, false);
            }
            catch { }
        }

        /// <summary>
        /// Lists all valid Origin bodies (any body that has at least one sibling orbiting the same parent).
        /// Sorted hierarchically by parent -> semiMajorAxis (works cleanly with Stock, RSS, OPM, KSRSS).
        /// </summary>
        public static List<CelestialBody> GetValidOriginBodies()
        {
            var result = new List<CelestialBody>();
            if (FlightGlobals.Bodies == null) return result;

            CelestialBody star = null;
            for (int i = 0; i < FlightGlobals.Bodies.Count; i++)
            {
                var b = FlightGlobals.Bodies[i];
                if (b != null && b.referenceBody == b) { star = b; break; }
            }
            if (star == null && FlightGlobals.Bodies.Count > 0) star = FlightGlobals.Bodies[0];

            AppendChildrenRecursive(star, result);
            return result;
        }

        private static void AppendChildrenRecursive(CelestialBody parent, List<CelestialBody> list)
        {
            if (parent == null || parent.orbitingBodies == null) return;
            var kids = new List<CelestialBody>(parent.orbitingBodies);
            kids.Sort((a, b) => a.orbit.semiMajorAxis.CompareTo(b.orbit.semiMajorAxis));
            if (kids.Count >= 2)
            {
                for (int i = 0; i < kids.Count; i++)
                {
                    list.Add(kids[i]);
                    if (kids[i].orbitingBodies != null && kids[i].orbitingBodies.Count >= 2)
                        AppendChildrenRecursive(kids[i], list);
                }
            }
            else
            {
                for (int i = 0; i < kids.Count; i++)
                    AppendChildrenRecursive(kids[i], list);
            }
        }

        public static List<CelestialBody> GetValidDestinations(CelestialBody origin)
        {
            var result = new List<CelestialBody>();
            if (origin == null || origin.referenceBody == null || origin.referenceBody == origin) return result;
            var parent = origin.referenceBody;
            if (parent.orbitingBodies == null) return result;
            for (int i = 0; i < parent.orbitingBodies.Count; i++)
            {
                var b = parent.orbitingBodies[i];
                if (b != null && b != origin) result.Add(b);
            }
            result.Sort((a, b) => a.orbit.semiMajorAxis.CompareTo(b.orbit.semiMajorAxis));
            return result;
        }

        public static void ComputeDefaultWindow(CelestialBody origin, CelestialBody dest, double nowUt,
            out double depMin, out double depMax, out double trvMin, out double trvMax)
        {
            depMin = nowUt;
            double syn = 365.0 * 86400.0;
            double hohmann = 180.0 * 86400.0;

            if (origin?.orbit != null && dest?.orbit != null && origin.referenceBody != null)
            {
                double p1 = origin.orbit.period;
                double p2 = dest.orbit.period;
                double diff = Math.Abs(1.0 / Math.Max(1.0, p1) - 1.0 / Math.Max(1.0, p2));
                if (diff > 1e-12) syn = Math.Min(10.0 * Math.Max(p1, p2), 1.0 / diff);
                else syn = Math.Max(p1, p2);

                double aTrans = 0.5 * (origin.orbit.semiMajorAxis + dest.orbit.semiMajorAxis);
                double mu = origin.referenceBody.gravParameter;
                if (mu > 1.0 && aTrans > 1.0)
                    hohmann = Math.PI * Math.Sqrt(aTrans * aTrans * aTrans / mu);
            }

            depMax = depMin + Math.Max(86400.0, syn * 1.15);
            trvMin = Math.Max(3600.0, hohmann * 0.35);
            trvMax = Math.Max(trvMin + 86400.0, hohmann * 2.15);
        }

        public void CancelPorkchop()
        {
            Interlocked.Increment(ref _jobGen);
            _running = false;
        }

        public void StartPorkchop(
            CelestialBody origin, CelestialBody dest,
            double depMin, double depMax, double trvMin, double trvMax,
            double initAltKm, double initIncDeg, double finalAltKm, bool includeCapture)
        {
            if (!IsInstalled || origin == null || dest == null || origin == dest || origin.referenceBody != dest.referenceBody)
                return;

            int gen = Interlocked.Increment(ref _jobGen);
            _jobOrigin = origin;
            _jobDest = dest;
            _jobDepMin = depMin;
            _jobDepMax = Math.Max(depMin + 3600.0, depMax);
            _jobTrvMin = Math.Max(600.0, trvMin);
            _jobTrvMax = Math.Max(_jobTrvMin + 3600.0, trvMax);
            _jobInitAltM = Math.Max(1000.0, initAltKm * 1000.0);
            _jobInitIncRad = Math.Abs(initIncDeg) * (Math.PI / 180.0);
            _jobCapture = includeCapture;
            _jobFinalAltM = includeCapture ? (double?)Math.Max(1000.0, finalAltKm * 1000.0) : (double?)0.0;

            _running = true;
            _finished = false;
            _progress = 0;
            _texDirty = false;

            ThreadPool.QueueUserWorkItem(_ => RunPorkchopWorker(gen));
        }

        private void RunPorkchopWorker(int gen)
        {
            try
            {
                double depStep = (_jobDepMax - _jobDepMin) / (GridW - 1);
                double trvStep = (_jobTrvMax - _jobTrvMin) / (GridH - 1);

                double minDv = double.MaxValue;
                double maxDv = 0.0;
                double sumLog = 0.0;
                double sumSqLog = 0.0;
                int validCnt = 0;
                int bestX = 0, bestY = 0;
                int asapY = 0;
                double asapMin = double.MaxValue;

                object[] invokeArgs = new object[8];
                invokeArgs[0] = _jobOrigin;
                invokeArgs[1] = _jobDest;
                invokeArgs[4] = _jobInitAltM;
                invokeArgs[5] = _jobInitIncRad;
                invokeArgs[6] = _jobFinalAltM;

                for (int x = 0; x < GridW; x++)
                {
                    if (_jobGen != gen) return;
                    double ut = _jobDepMin + x * depStep;
                    invokeArgs[2] = ut;

                    for (int y = 0; y < GridH; y++)
                    {
                        double dt = _jobTrvMin + y * trvStep;
                        invokeArgs[3] = dt;
                        invokeArgs[7] = null;

                        double tot = double.NaN;
                        try
                        {
                            _mTransferDvOut.Invoke(null, invokeArgs);
                            object det = invokeArgs[7];
                            if (det != null)
                            {
                                double ej = (double)_pDetDvEj.GetValue(det);
                                double inj = _jobCapture ? (double)_pDetDvInj.GetValue(det) : 0.0;
                                tot = ej + inj;
                            }
                        }
                        catch { tot = double.NaN; }

                        int idx = y * GridW + x;
                        if (!double.IsNaN(tot) && !double.IsInfinity(tot) && tot > 1.0 && tot < 1e7)
                        {
                            _dvGrid[idx] = tot;
                            double lg = Math.Log(tot);
                            sumLog += lg;
                            sumSqLog += lg * lg;
                            validCnt++;

                            if (tot < minDv) { minDv = tot; bestX = x; bestY = y; }
                            if (tot > maxDv) maxDv = tot;
                            if (x == 0 && tot < asapMin) { asapMin = tot; asapY = y; }
                        }
                        else
                        {
                            _dvGrid[idx] = double.NaN;
                        }
                    }

                    _progress = (int)(((x + 1) * 100L) / GridW);
                }

                if (_jobGen != gen) return;

                MinDv = validCnt > 0 ? minDv : 0.0;
                MaxDv = validCnt > 0 ? maxDv : 0.0;
                BestX = bestX;
                BestY = bestY;
                AsapY = asapY;

                // Build VectorHUD tactical heatmap (log-clamped mean + 1.8 sigma)
                double logMin = validCnt > 0 ? Math.Log(minDv) : 0.0;
                double mean = validCnt > 0 ? sumLog / validCnt : 0.0;
                double std = validCnt > 1 ? Math.Sqrt(Math.Max(0.0, sumSqLog / validCnt - mean * mean)) : 1.0;
                double logMax = validCnt > 0 ? Math.Min(Math.Log(maxDv), mean + 1.8 * std) : 1.0;
                double invSpan = logMax > logMin + 1e-6 ? 1.0 / (logMax - logMin) : 1.0;

                Color32 invalidCol = new Color32(10, 14, 22, 255);
                for (int i = 0; i < _dvGrid.Length; i++)
                {
                    double v = _dvGrid[i];
                    if (double.IsNaN(v))
                    {
                        _pixelBuf[i] = invalidCol;
                    }
                    else
                    {
                        float t = Mathf.Clamp01((float)((Math.Log(v) - logMin) * invSpan));
                        _pixelBuf[i] = SampleTacticalPalette(t);
                    }
                }

                _texDirty = true;
                _finished = true;
                _running = false;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] TWP Porkchop worker warning: " + ex.Message);
                _running = false;
            }
        }

        public Texture2D GetOrUploadTexture()
        {
            if (_porkchopTex == null)
            {
                _porkchopTex = new Texture2D(GridW, GridH, TextureFormat.RGBA32, false);
                _porkchopTex.wrapMode = TextureWrapMode.Clamp;
                _porkchopTex.filterMode = FilterMode.Bilinear;
            }
            if (_texDirty)
            {
                _porkchopTex.SetPixels32(_pixelBuf);
                _porkchopTex.Apply(false, false);
                _texDirty = false;
            }
            return _porkchopTex;
        }

        public TwpTransferSolution EvaluateGridPoint(int gx, int gy)
        {
            gx = Mathf.Clamp(gx, 0, GridW - 1);
            gy = Mathf.Clamp(gy, 0, GridH - 1);
            double dep = _jobDepMin + (_jobDepMax - _jobDepMin) * (gx / (double)(GridW - 1));
            double trv = _jobTrvMin + (_jobTrvMax - _jobTrvMin) * (gy / (double)(GridH - 1));
            return EvaluateExact(_jobOrigin, _jobDest, dep, trv, _jobInitAltM / 1000.0, _jobInitIncRad * (180.0 / Math.PI),
                _jobCapture ? (_jobFinalAltM ?? 100000.0) / 1000.0 : 0.0, _jobCapture);
        }

        public TwpTransferSolution EvaluateExact(
            CelestialBody origin, CelestialBody dest, double depUt, double trvSec,
            double initAltKm, double initIncDeg, double finalAltKm, bool includeCapture)
        {
            var sol = new TwpTransferSolution();
            if (!IsInstalled || origin == null || dest == null || _mTransferDvOut == null) return sol;

            try
            {
                double initM = Math.Max(1000.0, initAltKm * 1000.0);
                double initRad = Math.Abs(initIncDeg) * (Math.PI / 180.0);
                double? finM = includeCapture ? (double?)Math.Max(1000.0, finalAltKm * 1000.0) : (double?)0.0;
                object[] args = { origin, dest, depUt, trvSec, initM, initRad, finM, null };
                _mTransferDvOut.Invoke(null, args);
                object det = args[7];
                if (det == null) return sol;

                const double r2d = 180.0 / Math.PI;
                sol.Valid = true;
                sol.Origin = origin;
                sol.Destination = dest;
                sol.DepartureUT = depUt;
                sol.TravelTime = trvSec;
                sol.ArrivalUT = depUt + trvSec;
                sol.InitAltM = initM;
                sol.InitIncDeg = Math.Abs(initIncDeg);
                sol.FinalAltM = includeCapture ? Math.Max(1000.0, finalAltKm * 1000.0) : 0.0;
                sol.IncludeCapture = includeCapture;
                sol.DvEjection = (double)_pDetDvEj.GetValue(det);
                sol.DvInjection = includeCapture ? (double)_pDetDvInj.GetValue(det) : 0.0;
                sol.DvTotal = sol.DvEjection + sol.DvInjection;
                sol.PhaseAngleDeg = (double)_pDetPhase.GetValue(det) * r2d;
                sol.EjectionAngleDeg = (double)_pDetEjAng.GetValue(det) * r2d;
                sol.EjectionIncDeg = (double)_pDetEjInc.GetValue(det) * r2d;
                sol.EjectionLanDeg = (double)_pDetEjLan.GetValue(det) * r2d;
                sol.InsertionIncDeg = (double)_pDetInsInc.GetValue(det) * r2d;
                sol.EjectionVector = (Vector3d)_pDetEjVec.GetValue(det);
                sol.PeriDirection = (Vector3d)_pDetPeriDir.GetValue(det);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] TWP EvaluateExact warning: " + ex.Message);
            }
            return sol;
        }

        // --- Native 3D Map View Overlays (Phase Angle, Ejection Angle, Target Parking Orbit) ---
        public void SetPhaseOverlay(bool enable, TwpTransferSolution sol)
        {
            _phaseOverlayOn = enable && sol.Valid;
            try
            {
                object mb = GetMainInstance();
                object pa = mb != null ? _fMainPhase?.GetValue(mb) : null;
                if (pa == null) return;

                if (_phaseOverlayOn)
                {
                    if (_ejectOverlayOn) SetEjectOverlay(false, sol);
                    _mPhaseDraw3?.Invoke(pa, new object[] { sol.Origin, sol.Destination, sol.PhaseAngleDeg });
                }
                else
                {
                    _mPhaseHide?.Invoke(pa, null);
                }
            }
            catch (Exception ex) { Debug.LogWarning("[VectorHUD] TWP PhaseOverlay warning: " + ex.Message); }
        }

        public void SetEjectOverlay(bool enable, TwpTransferSolution sol)
        {
            _ejectOverlayOn = enable && sol.Valid;
            try
            {
                object mb = GetMainInstance();
                object ea = mb != null ? _fMainEject?.GetValue(mb) : null;
                if (ea == null) return;

                if (_ejectOverlayOn)
                {
                    if (_phaseOverlayOn) SetPhaseOverlay(false, sol);
                    _mEjectDraw3?.Invoke(ea, new object[] { sol.Origin, sol.EjectionVector, sol.PeriDirection });
                }
                else
                {
                    _mEjectHide?.Invoke(ea, null);
                }
            }
            catch (Exception ex) { Debug.LogWarning("[VectorHUD] TWP EjectOverlay warning: " + ex.Message); }
        }

        public void SetParkingOrbitOverlay(bool enable, TwpTransferSolution sol)
        {
            _orbitOverlayOn = enable && sol.Valid && sol.Origin != null;
            CleanupParkingOrbit();
            if (!_orbitOverlayOn) return;

            try
            {
                Orbit park = new Orbit(
                    sol.EjectionIncDeg,
                    0.0,
                    sol.InitAltM + sol.Origin.Radius,
                    sol.EjectionLanDeg,
                    0.0, 0.0, 0.0,
                    sol.Origin);
                _parkingRenderer = ContractOrbitRenderer.Setup(new Contract(), park);
                if (_parkingRenderer != null) _parkingRenderer.contract = null;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] ParkingOrbit overlay warning: " + ex.Message);
                _orbitOverlayOn = false;
            }
        }

        public void RefreshActiveOverlays(TwpTransferSolution sol)
        {
            if (_phaseOverlayOn) SetPhaseOverlay(true, sol);
            if (_ejectOverlayOn) SetEjectOverlay(true, sol);
            if (_orbitOverlayOn) SetParkingOrbitOverlay(true, sol);
        }

        public void CleanupOverlays()
        {
            _phaseOverlayOn = false;
            _ejectOverlayOn = false;
            _orbitOverlayOn = false;
            try
            {
                object mb = GetMainInstance();
                if (mb != null)
                {
                    object pa = _fMainPhase?.GetValue(mb);
                    if (pa != null && _pPhaseIsDrawing != null && (bool)_pPhaseIsDrawing.GetValue(pa))
                        _mPhaseHide?.Invoke(pa, null);
                    object ea = _fMainEject?.GetValue(mb);
                    if (ea != null && _pEjectIsDrawing != null && (bool)_pEjectIsDrawing.GetValue(ea))
                        _mEjectHide?.Invoke(ea, null);
                }
            }
            catch { }
            CleanupParkingOrbit();
        }

        private void CleanupParkingOrbit()
        {
            if (_parkingRenderer != null)
            {
                try { _parkingRenderer.Cleanup(); } catch { }
                _parkingRenderer = null;
            }
        }

        public void Dispose()
        {
            CancelPorkchop();
            CleanupOverlays();
            if (_porkchopTex != null)
            {
                UnityEngine.Object.Destroy(_porkchopTex);
                _porkchopTex = null;
            }
        }

        /// <summary>
        /// Creates a native KSP Stock Alarm Clock entry for the selected transfer window.
        /// </summary>
        public static bool CreateStockAlarm(TwpTransferSolution sol, double leadSeconds = 3600.0)
        {
            if (!sol.Valid || AlarmClockScenario.Instance == null) return false;
            try
            {
                double alarmUt = Math.Max(Planetarium.GetUniversalTime() + 60.0, sol.DepartureUT - leadSeconds);
                var alarm = new AlarmTypeRaw
                {
                    title = $"XFER: {sol.Origin.bodyName} -> {sol.Destination.bodyName}",
                    description = $"Ej {sol.DvEjection:0} m/s · Cap {sol.DvInjection:0} m/s · Inc {sol.EjectionIncDeg:0.0}° · LAN {sol.EjectionLanDeg:0.0}°",
                    ut = alarmUt,
                    eventOffset = leadSeconds
                };
                if (FlightGlobals.ActiveVessel != null)
                    alarm.vesselId = FlightGlobals.ActiveVessel.persistentId;
                return AlarmClockScenario.AddAlarm(alarm);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] CreateStockAlarm warning: " + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// Tactical aerospace heatmap: 0.0 (best ΔV) = bright cyan -> emerald -> amber -> crimson -> dark wine (1.0).
        /// </summary>
        public static Color32 SampleTacticalPalette(float t)
        {
            t = Mathf.Clamp01(t);
            Color c;
            if (t < 0.22f)
                c = Color.Lerp(new Color(0.10f, 0.88f, 0.98f), new Color(0.13f, 0.78f, 0.45f), t / 0.22f);
            else if (t < 0.50f)
                c = Color.Lerp(new Color(0.13f, 0.78f, 0.45f), new Color(0.96f, 0.65f, 0.08f), (t - 0.22f) / 0.28f);
            else if (t < 0.78f)
                c = Color.Lerp(new Color(0.96f, 0.65f, 0.08f), new Color(0.86f, 0.20f, 0.24f), (t - 0.50f) / 0.28f);
            else
                c = Color.Lerp(new Color(0.86f, 0.20f, 0.24f), new Color(0.24f, 0.06f, 0.14f), (t - 0.78f) / 0.22f);
            return c;
        }
    }
}
