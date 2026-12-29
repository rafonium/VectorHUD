using System;
using System.Reflection;
using UnityEngine;

namespace VectorHUD.Integrations
{
    public enum FarFlightStatus
    {
        Nominal = 0,
        HighQ = 1,
        HighAoA = 2,
        MinorStall = 3,
        MajorStall = 4
    }

    /// <summary>
    /// Soft-optional, zero-allocation compiled-delegate Translation Layer over FerramAerospaceResearch.FARAPI.
    /// Uses FARRedux's single-call TryGetVesselFlightTelemetry when available (0 B GC) and falls back cleanly
    /// to standard FAR v0.16/v0.17 FARAPI methods with zero hard DLL dependencies.
    /// </summary>
    public sealed class FarBridge
    {
        public bool IsInstalled { get; private set; }
        public bool IsFarReduxFastApi { get; private set; }

        // Live polled telemetry snapshot (updated <= 12.5 Hz by Altimetry/Reentry)
        public bool HasValidData { get; private set; }
        public bool HasValidVoxel { get; private set; }
        public double IAS { get; private set; }
        public double EAS { get; private set; }
        public double DynPresKPa { get; private set; }
        public double AoA { get; private set; }
        public double Sideslip { get; private set; }
        public double Cl { get; private set; }
        public double Cd { get; private set; }
        public double LiftToDrag => Math.Abs(Cd) > 1e-5 ? (Cl / Cd) : 0.0;
        public double RefArea { get; private set; }
        public double StallFrac { get; private set; }
        public double TermVel { get; private set; }
        public double BallisticCoeff { get; private set; }
        public double TSFC { get; private set; }
        public FarFlightStatus Status { get; private set; }
        public int FlapSetting { get; private set; } = -1;
        public bool SpoilersActive { get; private set; }

        // Compiled fast batch delegate (FARRedux)
        private delegate bool BatchTelemetryInvoker(
            Vessel v,
            out double ias, out double eas, out double dynPres, out double aoa, out double sideslip,
            out double cl, out double cd, out double refArea, out double stallFrac,
            out double termVel, out double ballisticCoeff, out double tsfc, out int statusCode);

        private BatchTelemetryInvoker _batchTelemetry;

        // Compiled fallback per-field delegates (vanilla FAR)
        private Func<Vessel, double> _getIas, _getEas, _getDynPres, _getAoa, _getSlip;
        private Func<Vessel, double> _getCl, _getCd, _getRefArea, _getStall, _getTermVel, _getBCoef, _getTsfc;

        // Controls & window toggles
        private Func<Vessel, bool> _getVoxelValid;
        private Func<Vessel, int> _getFlaps;
        private Action<Vessel> _incFlaps, _decFlaps;
        private Func<Vessel, bool> _getSpoilers;
        private Action<Vessel, bool> _setSpoilers;
        private Func<bool?, Vessel, bool> _toggleAirspeed;
        private Func<bool?, bool> _toggleFlightGui;
        private Func<bool> _isFlightGuiVisible;
        private Action _fallbackToggleGui;

        private bool _airspeedHidden;
        private float _lastPollTime = -10f;

        public FarBridge()
        {
            ResolveOnce();
        }

        private void ResolveOnce()
        {
            try
            {
                Assembly farAsm = null;
                foreach (var la in AssemblyLoader.loadedAssemblies)
                {
                    if (la.assembly != null && la.assembly.GetName().Name == "FerramAerospaceResearch")
                    {
                        farAsm = la.assembly;
                        break;
                    }
                }
                if (farAsm == null) return;

                Type tApi = farAsm.GetType("FerramAerospaceResearch.FARAPI");
                if (tApi == null) return;

                const BindingFlags pubStat = BindingFlags.Public | BindingFlags.Static;

                // Preferred FARRedux zero-alloc single-call batch API
                Type dRef = typeof(double).MakeByRefType();
                Type iRef = typeof(int).MakeByRefType();
                MethodInfo mBatch = tApi.GetMethod("TryGetVesselFlightTelemetry", pubStat, null,
                    new[] { typeof(Vessel), dRef, dRef, dRef, dRef, dRef, dRef, dRef, dRef, dRef, dRef, dRef, dRef, iRef }, null);
                if (mBatch != null)
                {
                    _batchTelemetry = (BatchTelemetryInvoker)Delegate.CreateDelegate(typeof(BatchTelemetryInvoker), mBatch);
                    IsFarReduxFastApi = true;
                }
                else
                {
                    _getIas = BindVesselDouble(tApi, "VesselIAS");
                    _getEas = BindVesselDouble(tApi, "VesselEAS");
                    _getDynPres = BindVesselDouble(tApi, "VesselDynPres");
                    _getAoa = BindVesselDouble(tApi, "VesselAoA");
                    _getSlip = BindVesselDouble(tApi, "VesselSideslip");
                    _getCl = BindVesselDouble(tApi, "VesselLiftCoeff");
                    _getCd = BindVesselDouble(tApi, "VesselDragCoeff");
                    _getRefArea = BindVesselDouble(tApi, "VesselRefArea");
                    _getStall = BindVesselDouble(tApi, "VesselStallFrac");
                    _getTermVel = BindVesselDouble(tApi, "VesselTermVelEst");
                    _getBCoef = BindVesselDouble(tApi, "VesselBallisticCoeff");
                    _getTsfc = BindVesselDouble(tApi, "VesselTSFC");
                }

                MethodInfo mVox = tApi.GetMethod("VesselVoxelizationCompletedAndValid", pubStat, null, new[] { typeof(Vessel) }, null);
                if (mVox != null) _getVoxelValid = (Func<Vessel, bool>)Delegate.CreateDelegate(typeof(Func<Vessel, bool>), mVox);

                MethodInfo mFlap = tApi.GetMethod("VesselFlapSetting", pubStat, null, new[] { typeof(Vessel) }, null);
                if (mFlap != null) _getFlaps = (Func<Vessel, int>)Delegate.CreateDelegate(typeof(Func<Vessel, int>), mFlap);

                MethodInfo mIncF = tApi.GetMethod("VesselIncreaseFlapDeflection", pubStat, null, new[] { typeof(Vessel) }, null);
                if (mIncF != null) _incFlaps = (Action<Vessel>)Delegate.CreateDelegate(typeof(Action<Vessel>), mIncF);

                MethodInfo mDecF = tApi.GetMethod("VesselDecreaseFlapDeflection", pubStat, null, new[] { typeof(Vessel) }, null);
                if (mDecF != null) _decFlaps = (Action<Vessel>)Delegate.CreateDelegate(typeof(Action<Vessel>), mDecF);

                MethodInfo mSpGet = tApi.GetMethod("VesselSpoilerSetting", pubStat, null, new[] { typeof(Vessel) }, null);
                if (mSpGet != null) _getSpoilers = (Func<Vessel, bool>)Delegate.CreateDelegate(typeof(Func<Vessel, bool>), mSpGet);

                MethodInfo mSpSet = tApi.GetMethod("VesselSetSpoilers", pubStat, null, new[] { typeof(Vessel), typeof(bool) }, null);
                if (mSpSet != null) _setSpoilers = (Action<Vessel, bool>)Delegate.CreateDelegate(typeof(Action<Vessel, bool>), mSpSet);

                MethodInfo mAir = tApi.GetMethod("ToggleAirspeedDisplay", pubStat, null, new[] { typeof(bool?), typeof(Vessel) }, null);
                if (mAir != null) _toggleAirspeed = (Func<bool?, Vessel, bool>)Delegate.CreateDelegate(typeof(Func<bool?, Vessel, bool>), mAir);

                MethodInfo mGui = tApi.GetMethod("ToggleFlightGUI", pubStat, null, new[] { typeof(bool?) }, null);
                if (mGui != null) _toggleFlightGui = (Func<bool?, bool>)Delegate.CreateDelegate(typeof(Func<bool?, bool>), mGui);

                MethodInfo mGuiVis = tApi.GetMethod("IsFlightGUIVisible", pubStat, null, Type.EmptyTypes, null);
                if (mGuiVis != null) _isFlightGuiVisible = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), mGuiVis);

                Type tFlightGui = farAsm.GetType("FerramAerospaceResearch.FARGUI.FARFlightGUI.FlightGUI");
                MethodInfo mAppTog = tFlightGui?.GetMethod("onAppLaunchToggle", pubStat, null, Type.EmptyTypes, null);
                if (mAppTog != null) _fallbackToggleGui = (Action)Delegate.CreateDelegate(typeof(Action), mAppTog);

                IsInstalled = IsFarReduxFastApi || _getDynPres != null;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] FarBridge init fallback: " + ex.Message);
                IsInstalled = false;
            }
        }

        private static Func<Vessel, double> BindVesselDouble(Type tApi, string name)
        {
            MethodInfo m = tApi.GetMethod(name, BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(Vessel) }, null);
            return m != null ? (Func<Vessel, double>)Delegate.CreateDelegate(typeof(Func<Vessel, double>), m) : null;
        }

        public void Poll(Vessel v, bool force = false)
        {
            if (!IsInstalled || v == null)
            {
                HasValidData = false;
                HasValidVoxel = false;
                return;
            }

            float now = Time.unscaledTime;
            if (!force && now - _lastPollTime < 0.07f) return;
            _lastPollTime = now;

            try
            {
                HasValidVoxel = _getVoxelValid == null || _getVoxelValid(v);

                if (_batchTelemetry != null)
                {
                    HasValidData = _batchTelemetry(v,
                        out double ias, out double eas, out double dynPres, out double aoa, out double slip,
                        out double cl, out double cd, out double refArea, out double stall,
                        out double termVel, out double bCoef, out double tsfc, out int st);
                    IAS = ias; EAS = eas; DynPresKPa = dynPres; AoA = aoa; Sideslip = slip;
                    Cl = cl; Cd = cd; RefArea = refArea; StallFrac = stall;
                    TermVel = termVel; BallisticCoeff = bCoef; TSFC = tsfc;
                    Status = (FarFlightStatus)st;
                }
                else
                {
                    IAS = _getIas != null ? _getIas(v) : 0.0;
                    EAS = _getEas != null ? _getEas(v) : 0.0;
                    DynPresKPa = _getDynPres != null ? _getDynPres(v) : 0.0;
                    AoA = _getAoa != null ? _getAoa(v) : 0.0;
                    Sideslip = _getSlip != null ? _getSlip(v) : 0.0;
                    Cl = _getCl != null ? _getCl(v) : 0.0;
                    Cd = _getCd != null ? _getCd(v) : 0.0;
                    RefArea = _getRefArea != null ? _getRefArea(v) : 0.0;
                    StallFrac = _getStall != null ? _getStall(v) : 0.0;
                    TermVel = _getTermVel != null ? _getTermVel(v) : 0.0;
                    BallisticCoeff = _getBCoef != null ? _getBCoef(v) : 0.0;
                    TSFC = _getTsfc != null ? _getTsfc(v) : 0.0;
                    Status = DynPresKPa < 0.01 ? FarFlightStatus.Nominal
                        : (StallFrac > 0.5 ? FarFlightStatus.MajorStall
                        : (StallFrac > 0.005 ? FarFlightStatus.MinorStall
                        : ((Math.Abs(AoA) > 20.0 && Math.Abs(AoA) < 160.0) || (Math.Abs(Sideslip) > 20.0 && Math.Abs(Sideslip) < 160.0)
                            ? FarFlightStatus.HighAoA
                            : (DynPresKPa > 40.0 ? FarFlightStatus.HighQ : FarFlightStatus.Nominal))));
                    HasValidData = true;
                }

                FlapSetting = _getFlaps != null ? _getFlaps(v) : -1;
                SpoilersActive = _getSpoilers != null && _getSpoilers(v);
            }
            catch
            {
                HasValidData = false;
            }
        }

        public void IncreaseFlaps(Vessel v)
        {
            if (IsInstalled && v != null && _incFlaps != null)
            {
                try { _incFlaps(v); FlapSetting = _getFlaps != null ? _getFlaps(v) : FlapSetting; } catch { }
            }
        }

        public void DecreaseFlaps(Vessel v)
        {
            if (IsInstalled && v != null && _decFlaps != null)
            {
                try { _decFlaps(v); FlapSetting = _getFlaps != null ? _getFlaps(v) : FlapSetting; } catch { }
            }
        }

        public void ToggleSpoilers(Vessel v)
        {
            if (IsInstalled && v != null && _setSpoilers != null)
            {
                try
                {
                    bool next = !SpoilersActive;
                    _setSpoilers(v, next);
                    SpoilersActive = next;
                }
                catch { }
            }
        }

        public bool IsFlightGuiVisible => _isFlightGuiVisible != null && _isFlightGuiVisible();

        public void ToggleFlightGui()
        {
            if (!IsInstalled) return;
            try
            {
                if (_toggleFlightGui != null) _toggleFlightGui(null);
                else _fallbackToggleGui?.Invoke();
            }
            catch { }
        }

        public void SetAirspeedDisplaySuppressed(bool suppressed)
        {
            if (!IsInstalled || _toggleAirspeed == null) return;
            try
            {
                if (suppressed && !_airspeedHidden)
                {
                    _toggleAirspeed(false, null);
                    _airspeedHidden = true;
                }
                else if (!suppressed && _airspeedHidden)
                {
                    _toggleAirspeed(true, null);
                    _airspeedHidden = false;
                }
            }
            catch { }
        }

        public void RestoreAirspeedDisplay() => SetAirspeedDisplaySuppressed(false);
    }
}
