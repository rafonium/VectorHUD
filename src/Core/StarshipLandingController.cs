using System;
using System.Collections.Generic;
using UnityEngine;
using VectorHUD.Integrations;

namespace VectorHUD.Core
{
    public enum StarshipPhase
    {
        Inactive = 0,
        SkydiverGlide = 1,
        FlipManeuver = 2,
        PoweredLanding = 3,
        Landed = 4
    }

    /// <summary>
    /// High-performance, zero-GC SpaceX Starship Terminal Guidance Controller:
    /// 1. SkydiverGlide (Mach <= 0.85 -> FlipAlt): Aerodynamic belly-flop glide steering directly over LZ,
    ///    feeding exact stability-axis (nose, dorsal) to both MechJeb SmartASS and StarshipFlapGnc.
    /// 2. FlipManeuver (FlipAlt -> vertical): Arms RCS & engines, clears belly-flop flap override, executes
    ///    fast 90-deg TVC + RCS tail-down flip with adaptive kick-throttle.
    /// 3. PoweredLanding (vertical -> touchdown): 50 Hz OnFlyByWire hover-slam / suicide-burn throttle,
    ///    precision lateral divert onto LZ, automatic landing gear deployment, and soft -1.8 m/s leg touchdown.
    /// 4. Landed: Immediate engine cutoff, OnFlyByWire detach, and clean Stock SAS upright hold.
    /// </summary>
    public sealed class StarshipLandingController : ITaemTerminalGuidance
    {
        // Live zero-GC telemetry for HUD / ReentryPopup
        public StarshipPhase Phase { get; private set; } = StarshipPhase.Inactive;
        public double DistToLzMeters { get; private set; }
        public double LegAltMeters { get; private set; }
        public double VertSpeedMs { get; private set; }
        public double HorizSpeedMs { get; private set; }
        public double FlipAltMeters { get; private set; }
        public double LiveTwr { get; private set; }
        public double TiltFromUpDeg { get; private set; }
        public float CommandedThrottle { get; private set; }
        public bool TouchdownTriggered { get; private set; }
        public bool AbortTriggered { get; private set; }
        public string StatusMessage { get; private set; } = string.Empty;
        public bool IsUsingFlapBellyFlop => Phase == StarshipPhase.SkydiverGlide;
        public bool LockRollRequested => Phase == StarshipPhase.SkydiverGlide;

        // Cached vessel geometry & engine list (refreshed ONLY on vessel/part-count change -> 0 B/frame!)
        private Guid _cachedVesselId;
        private int _cachedPartCount = -1;
        private double _bottomOffsetMeters = 6.0;
        private readonly List<ModuleEngines> _engines = new List<ModuleEngines>(12);

        // 50 Hz OnFlyByWire throttle hook state
        private Vessel _fbwVessel;
        private bool _fbwHooked;
        private bool _rcsArmedForFlip;
        private bool _enginesPrimed;
        private bool _gearDeployed;
        private double _flipStartUT = -1.0;

        // Cached target for 50 Hz throttle loop
        private bool _hasTarget;
        private double _tgtLat, _tgtLon;
        private double _lastGLocal = 9.80665;
        private double _lastAMax = 15.0;
        private double _lastANet = 5.0;
        private double _lastTiltCos = 1.0;

        public void Reset()
        {
            DetachFlyByWire(cutThrottle: false);
            Phase = StarshipPhase.Inactive;
            CommandedThrottle = 0f;
            TouchdownTriggered = false;
            AbortTriggered = false;
            StatusMessage = string.Empty;
            _rcsArmedForFlip = false;
            _enginesPrimed = false;
            _gearDeployed = false;
            _flipStartUT = -1.0;
            _hasTarget = false;
        }

        public void Disengage(bool cutThrottle)
        {
            DetachFlyByWire(cutThrottle);
            Phase = StarshipPhase.Inactive;
            CommandedThrottle = 0f;
            _rcsArmedForFlip = false;
            _enginesPrimed = false;
            _gearDeployed = false;
            _flipStartUT = -1.0;
        }

        /// <summary>
        /// ITaemTerminalGuidance entry point invoked by ReentryBankController for VehicleClass == 1 (Starship).
        /// </summary>
        public bool TryComputeTerminalAttitude(
            Vessel v,
            TrajectoriesBridge trj,
            VectorHudSettings cfg,
            out Vector3 noseDir,
            out Vector3 dorsalDir)
        {
            noseDir = Vector3.zero;
            dorsalDir = Vector3.zero;
            TouchdownTriggered = false;
            AbortTriggered = false;

            if (v == null || v.mainBody == null || cfg == null ||
                !cfg.ReentryEnableTaemHac || cfg.ReentryVehicleClass != 1)
            {
                if (Phase != StarshipPhase.Inactive)
                    Disengage(cutThrottle: false);
                return false;
            }

            if (Phase == StarshipPhase.Landed)
            {
                DetachFlyByWire(cutThrottle: false);
                return false;
            }

            if (v.LandedOrSplashed)
            {
                TriggerTouchdown(v, "STARSHIP TOUCHDOWN — ENGINES CUTOFF");
                return false;
            }

            EnsureVesselCached(v);
            CelestialBody body = v.mainBody;
            Vector3d vPos = v.GetWorldPos3D() - body.position;
            Vector3d up = vPos.normalized;
            double gLocal = body.gravParameter / Math.Max(1.0, vPos.sqrMagnitude);
            _lastGLocal = gLocal;

            Vector3d srfVel = v.srf_velocity;
            double vVert = Vector3d.Dot(srfVel, up);
            Vector3d vHoriz = srfVel - up * vVert;
            double vHorizMag = vHoriz.magnitude;
            double vDown = Math.Max(0.0, -vVert);

            VertSpeedMs = vVert;
            HorizSpeedMs = vHorizMag;

            // True radar AGL above terrain/pad minus vessel CoM-to-legs offset
            double rawAgl = ComputeTrueAgl(v, body, vPos);
            double legAlt = Math.Max(0.0, rawAgl - _bottomOffsetMeters);
            LegAltMeters = legAlt;

            // Resolve LZ target position (if set, else land safely vertically right beneath craft)
            Vector3d posErrH = Vector3d.zero;
            _hasTarget = trj != null && trj.IsInstalled && trj.HasTarget;
            if (_hasTarget)
            {
                _tgtLat = trj.TargetLat;
                _tgtLon = trj.TargetLon;
                double tgtAlt = body.TerrainAltitude(_tgtLat, _tgtLon, allowNegative: false);
                Vector3d tgtPos = body.GetWorldSurfacePosition(_tgtLat, _tgtLon, Math.Max(0.0, tgtAlt)) - body.position;
                Vector3d delta = tgtPos - vPos;
                posErrH = delta - up * Vector3d.Dot(delta, up);
                DistToLzMeters = posErrH.magnitude;
            }
            else
            {
                DistToLzMeters = 0.0;
            }

            // Live engine thrust & TWR evaluation (active engines, or all available liquid engines prior to ignition!)
            double massT = Math.Max(0.1, v.totalMass);
            double maxThrustKN = ComputeAvailableThrustKN(v, out int ignitedCount);
            double aMax = maxThrustKN / massT;
            double aNet = aMax - gLocal;
            LiveTwr = aMax / Math.Max(0.1, gLocal);
            _lastAMax = aMax;
            _lastANet = aNet;

            Transform rt = v.ReferenceTransform;
            Vector3 curNose = rt != null ? rt.up : (Vector3)up;
            double dotUp = Math.Max(-1.0, Math.Min(1.0, Vector3d.Dot((Vector3d)curNose, up)));
            TiltFromUpDeg = Math.Acos(dotUp) * (180.0 / Math.PI);
            _lastTiltCos = Math.Max(0.25, dotUp);

            // Compute dynamic physics-based Flip Altitude matching the exact landing deceleration curve (aDecel <= 8.5 m/s^2)
            double aDecel = ClampD(aNet * 0.55, 0.8, 8.5);
            double hStop = (vDown * vDown) / (2.0 * aDecel);
            double hFlipDrop = vDown * 3.0;
            double hCushion = 65.0;
            double flipAlt = ClampD(hStop + hFlipDrop + hCushion, 340.0, 3400.0);
            FlipAltMeters = flipAlt;

            // Initialize phase
            if (Phase == StarshipPhase.Inactive)
                Phase = StarshipPhase.SkydiverGlide;

            // Arm RCS ~650 m before Flip Altitude so thrusters are ready to assist Raptor gimbal!
            if (!_rcsArmedForFlip && legAlt <= flipAlt + 650.0)
            {
                _rcsArmedForFlip = true;
                if (!v.ActionGroups[KSPActionGroup.RCS])
                    v.ActionGroups.SetGroup(KSPActionGroup.RCS, true);
            }

            // Phase transitions: SkydiverGlide -> FlipManeuver -> PoweredLanding -> Landed
            if (Phase == StarshipPhase.SkydiverGlide)
            {
                if (legAlt <= flipAlt && vVert < -4.0)
                {
                    if (LiveTwr < 1.08)
                    {
                        AbortTriggered = true;
                        StatusMessage = $"STARSHIP LOW TWR ({LiveTwr:0.00}) — MANUAL CONTROL";
                        Disengage(cutThrottle: false);
                        return false;
                    }

                    Phase = StarshipPhase.FlipManeuver;
                    _flipStartUT = Planetarium.GetUniversalTime();
                    if (!v.ActionGroups[KSPActionGroup.RCS])
                        v.ActionGroups.SetGroup(KSPActionGroup.RCS, true);
                    if (ignitedCount == 0 && !_enginesPrimed)
                    {
                        PrimeLandingEngines();
                        _enginesPrimed = true;
                    }
                    AttachFlyByWire(v);
                }
            }
            else if (Phase == StarshipPhase.FlipManeuver)
            {
                double flipElapsed = _flipStartUT > 0.0 ? (Planetarium.GetUniversalTime() - _flipStartUT) : 0.0;
                if (TiltFromUpDeg <= 24.0 || legAlt <= hStop * 1.15 || flipElapsed >= 5.5)
                {
                    Phase = StarshipPhase.PoweredLanding;
                }
            }
            else if (Phase == StarshipPhase.PoweredLanding)
            {
                // Auto-deploy landing gear cleanly before touchdown!
                double tToGround = legAlt / Math.Max(2.0, vDown);
                if (!_gearDeployed && (legAlt <= 150.0 || tToGround <= 6.0))
                {
                    _gearDeployed = true;
                    if (!v.ActionGroups[KSPActionGroup.Gear])
                        v.ActionGroups.SetGroup(KSPActionGroup.Gear, true);
                }

                // Soft touchdown completion check
                if (v.LandedOrSplashed || (legAlt <= 1.2 && Math.Abs(vVert) < 0.9 && vHorizMag < 1.2))
                {
                    TriggerTouchdown(v, "STARSHIP TOUCHDOWN — ENGINES CUTOFF");
                    return false;
                }
            }

            // Compute desired attitude (noseDir, dorsalDir) for active phase
            if (Phase == StarshipPhase.SkydiverGlide)
            {
                CommandedThrottle = 0f;
                ComputeSkydiverAttitude(up, vHoriz, vDown, legAlt, flipAlt, posErrH, gLocal, rt, out noseDir, out dorsalDir);
                return true;
            }

            // FlipManeuver & PoweredLanding: keep 50 Hz OnFlyByWire throttle alive!
            AttachFlyByWire(v);
            ComputePoweredAttitude(up, vHoriz, vDown, legAlt, posErrH, gLocal, aMax, aNet, rt, out noseDir, out dorsalDir);
            return true;
        }

        private static void ComputeSkydiverAttitude(
            Vector3d up, Vector3d vHoriz, double vDown, double legAlt, double flipAlt, Vector3d posErrH, double gLocal,
            Transform rt, out Vector3 noseDir, out Vector3 dorsalDir)
        {
            // Skydiver aerodynamic horizontal guidance:
            // Aim to arrive directly above the LZ before FlipAlt so PoweredLanding only needs small fine-tuning!
            double altToAim = Math.Max(0.0, legAlt - flipAlt * 0.65);
            double tFall = ClampD(altToAim / Math.Max(18.0, vDown), 3.0, 70.0);
            double distH = posErrH.magnitude;
            Vector3d vDesH = Vector3d.zero;
            if (distH > 5.0)
            {
                double spd = ClampD(distH / tFall, 0.0, 55.0);
                vDesH = (posErrH / distH) * spd;
            }

            Vector3d vErrH = vDesH - vHoriz;
            double vErrMag = vErrH.magnitude;
            double maxTiltRad = 26.0 * (Math.PI / 180.0);
            double tiltRad = Math.Atan(ClampD((vErrMag * 0.42) / Math.Max(1.0, gLocal), 0.0, Math.Tan(maxTiltRad)));

            Vector3d dVec;
            if (vErrMag > 0.25 && tiltRad > 1e-4)
            {
                Vector3d tiltDir = vErrH / vErrMag;
                dVec = (up * Math.Cos(tiltRad) + tiltDir * Math.Sin(tiltRad)).normalized;
            }
            else
            {
                dVec = up;
            }

            // Align nose smoothly toward LZ (or current horizontal track if close to LZ) perpendicular to dorsal -> 0 sideslip!
            Vector3d hdgRef;
            if (distH > 60.0)
                hdgRef = posErrH / distH;
            else if (vHoriz.sqrMagnitude > 4.0)
                hdgRef = vHoriz.normalized;
            else if (rt != null)
                hdgRef = (Vector3d)rt.up;
            else
                hdgRef = Vector3d.Cross(up, Vector3d.right);

            Vector3d nVec = hdgRef - dVec * Vector3d.Dot(hdgRef, dVec);
            if (nVec.sqrMagnitude < 1e-6)
                nVec = Vector3d.Cross(dVec, Math.Abs(dVec.y) < 0.9 ? Vector3d.up : Vector3d.right);
            nVec.Normalize();

            noseDir = new Vector3((float)nVec.x, (float)nVec.y, (float)nVec.z);
            dorsalDir = new Vector3((float)dVec.x, (float)dVec.y, (float)dVec.z);
        }

        private void ComputePoweredAttitude(
            Vector3d up, Vector3d vHoriz, double vDown, double legAlt, Vector3d posErrH,
            double gLocal, double aMax, double aNet, Transform rt,
            out Vector3 noseDir, out Vector3 dorsalDir)
        {
            Vector3d aHorizCmd = Vector3d.zero;
            double maxTiltDeg;

            if (Phase == StarshipPhase.FlipManeuver)
            {
                // Snap swiftly to vertical (slight retrograde bias to kill drift, zero wild lateral tilt during 90 deg flip!)
                maxTiltDeg = 14.0;
                aHorizCmd = ClampMag(-vHoriz * 0.25, gLocal * 0.24);
            }
            else
            {
                // PoweredLanding: precision lateral divert toward LZ above 20 m, pure vertical velocity kill below 20 m!
                if (legAlt > 20.0 && _hasTarget)
                {
                    double distH = posErrH.magnitude;
                    double tRem = Math.Max(1.8, (legAlt - 18.0) / Math.Max(8.0, vDown));
                    double maxDivertSpd = ClampD(Math.Sqrt(2.0 * 2.0 * Math.Max(0.0, legAlt - 20.0)), 0.0, 34.0);
                    Vector3d vDesH = distH > 0.5 ? (posErrH / distH) * ClampD(distH / tRem, 0.0, maxDivertSpd) : Vector3d.zero;
                    aHorizCmd = ClampMag((vDesH - vHoriz) * 1.35, aMax * 0.48);
                }
                else
                {
                    // Final 20 m touchdown zone: aggressively zero out horizontal velocity for dead-vertical leg contact!
                    aHorizCmd = ClampMag(-vHoriz * 1.85, gLocal * 0.30);
                }

                if (legAlt > 55.0) maxTiltDeg = 26.0;
                else if (legAlt > 12.0) maxTiltDeg = 10.0 + ((legAlt - 12.0) / 43.0) * 16.0;
                else maxTiltDeg = legAlt > 3.5 ? 8.0 : 3.0;
            }

            double aDecelRef = ClampD(aNet * 0.55, 0.8, 8.5);
            double aVertRef = gLocal + aDecelRef * 0.5;
            Vector3d thrustVec = up * aVertRef + aHorizCmd;
            Vector3d nVec = thrustVec.normalized;

            // Clamp maximum tilt from local vertical so landing legs NEVER tip over near ground!
            double maxTiltRad = maxTiltDeg * (Math.PI / 180.0);
            double cosCur = Math.Max(-1.0, Math.Min(1.0, Vector3d.Dot(nVec, up)));
            if (Math.Acos(cosCur) > maxTiltRad)
            {
                Vector3d lat = nVec - up * cosCur;
                if (lat.sqrMagnitude > 1e-8)
                    nVec = (up * Math.Cos(maxTiltRad) + lat.normalized * Math.Sin(maxTiltRad)).normalized;
                else
                    nVec = up;
            }

            // Preserve current dorsal/roll heading so we waste ZERO RCS torque spinning around the long axis
            Vector3d refDorsal = rt != null ? (Vector3d)(-rt.forward) : Vector3d.forward;
            Vector3d dVec = refDorsal - nVec * Vector3d.Dot(refDorsal, nVec);
            if (dVec.sqrMagnitude < 1e-6)
                dVec = Vector3d.Cross(nVec, Math.Abs(nVec.y) < 0.9 ? Vector3d.up : Vector3d.right);
            dVec.Normalize();

            noseDir = new Vector3((float)nVec.x, (float)nVec.y, (float)nVec.z);
            dorsalDir = new Vector3((float)dVec.x, (float)dVec.y, (float)dVec.z);
        }

        /// <summary>
        /// 50 Hz physics-rate throttle law (invoked via vessel.OnFlyByWire) for crisp hover-slam & soft touchdown!
        /// </summary>
        private void OnVesselFlyByWire(FlightCtrlState s)
        {
            if (s == null || _fbwVessel == null || _fbwVessel.LandedOrSplashed ||
                (Phase != StarshipPhase.FlipManeuver && Phase != StarshipPhase.PoweredLanding))
            {
                return;
            }

            Vessel v = _fbwVessel;
            CelestialBody body = v.mainBody;
            if (body == null) return;

            Vector3d vPos = v.GetWorldPos3D() - body.position;
            Vector3d up = vPos.normalized;
            double vVert = Vector3d.Dot(v.srf_velocity, up);
            double vDown = Math.Max(0.0, -vVert);
            double legAlt = Math.Max(0.0, ComputeTrueAgl(v, body, vPos) - _bottomOffsetMeters);
            LegAltMeters = legAlt;
            VertSpeedMs = vVert;

            Transform rt = v.ReferenceTransform;
            double dotUp = rt != null ? Math.Max(0.1, Math.Min(1.0, Vector3d.Dot((Vector3d)rt.up, up))) : _lastTiltCos;
            double tiltDeg = Math.Acos(Math.Max(-1.0, Math.Min(1.0, dotUp))) * (180.0 / Math.PI);

            float thr = ComputeThrottleLaw(Phase, legAlt, vDown, tiltDeg, _lastGLocal, _lastAMax, _lastANet);
            CommandedThrottle = thr;
            s.mainThrottle = thr;
            if (FlightInputHandler.state != null)
                FlightInputHandler.state.mainThrottle = thr;
        }

        /// <summary>
        /// Pure mathematical 50 Hz vertical throttle law (shared 1:1 with offline physics verification suite!).
        /// </summary>
        public static float ComputeThrottleLaw(
            StarshipPhase phase, double legAlt, double vDown, double tiltDeg,
            double gLocal, double aMax, double aNet)
        {
            if (aMax <= 0.5) return 0f;

            if (phase == StarshipPhase.FlipManeuver)
            {
                // TWR-normalized kick-throttle (~0.95g -> 1.20g) for crisp Raptor TVC flip torque without blasting high-TWR craft sideways!
                if (tiltDeg > 55.0) return (float)ClampD((gLocal * 0.95) / aMax, 0.22, 0.55);
                if (tiltDeg > 35.0) return (float)ClampD((gLocal * 1.20) / aMax, 0.30, 0.70);
                // Fall through to closed-loop suicide burn below 35 deg so flip blends seamlessly into landing burn!
            }

            // Smooth continuous zero-lag suicide-burn profile settling at constant -1.8 m/s over final 4 m!
            double aDecel = ClampD(aNet * 0.55, 0.8, 8.5);
            double vCurve = Math.Sqrt(2.0 * aDecel * Math.Max(0.0, legAlt - 4.0));
            double vDownDes = 1.8 + vCurve;

            double ffDecel = vCurve > 1.0 ? aDecel * ClampD((vDown - 1.8) / vCurve, 0.0, 1.35) : 0.0;
            double kp = legAlt < 40.0 ? 2.6 : 2.0;
            double aVertCmd = gLocal + ffDecel + (vDown - vDownDes) * kp;
            if (aVertCmd <= 0.0)
                return legAlt < 60.0 ? 0.05f : 0f; // Keep tiny gimbal idle close to pad, zero throttle if still high!

            double cosTilt = Math.Max(0.35, Math.Cos(tiltDeg * (Math.PI / 180.0)));
            double thr = aVertCmd / (aMax * cosTilt);
            return (float)ClampD(thr, 0.0, 1.0);
        }

        private void TriggerTouchdown(Vessel v, string msg)
        {
            DetachFlyByWire(cutThrottle: true);
            Phase = StarshipPhase.Landed;
            CommandedThrottle = 0f;
            TouchdownTriggered = true;
            StatusMessage = msg;
            if (v != null && v.ctrlState != null)
                v.ctrlState.mainThrottle = 0f;
            if (FlightInputHandler.state != null)
                FlightInputHandler.state.mainThrottle = 0f;
        }

        private void AttachFlyByWire(Vessel v)
        {
            if (v == null) return;
            if (_fbwHooked && _fbwVessel == v) return;
            DetachFlyByWire(cutThrottle: false);
            _fbwVessel = v;
            _fbwVessel.OnFlyByWire -= OnVesselFlyByWire;
            _fbwVessel.OnFlyByWire += OnVesselFlyByWire;
            _fbwHooked = true;
        }

        private void DetachFlyByWire(bool cutThrottle)
        {
            if (_fbwHooked && _fbwVessel != null)
            {
                _fbwVessel.OnFlyByWire -= OnVesselFlyByWire;
            }
            _fbwHooked = false;
            _fbwVessel = null;
            if (cutThrottle && FlightInputHandler.state != null)
                FlightInputHandler.state.mainThrottle = 0f;
        }

        private void EnsureVesselCached(Vessel v)
        {
            if (v == null || v.Parts == null) return;
            if (v.id == _cachedVesselId && v.Parts.Count == _cachedPartCount) return;

            _cachedVesselId = v.id;
            _cachedPartCount = v.Parts.Count;
            _engines.Clear();

            Transform rt = v.ReferenceTransform;
            Vector3 noseAxis = rt != null ? rt.up : Vector3.up;
            Vector3 com = v.CoM;
            double maxBelowCom = 3.0;

            var parts = v.Parts;
            for (int i = 0; i < parts.Count; i++)
            {
                Part p = parts[i];
                if (p == null) continue;

                // Measure lowest point along -nose axis (covers engine bells & landing legs!)
                if (p.transform != null)
                {
                    double below = Vector3.Dot(com - p.transform.position, noseAxis) + 1.4;
                    if (below > maxBelowCom && below < 80.0)
                        maxBelowCom = below;
                }

                if (p.Modules == null) continue;
                var mods = p.Modules;
                for (int m = 0; m < mods.Count; m++)
                {
                    if (mods[m] is ModuleEngines eng && !eng.throttleLocked)
                        _engines.Add(eng);
                }
            }

            _bottomOffsetMeters = ClampD(maxBelowCom, 2.5, 55.0);
        }

        private double ComputeAvailableThrustKN(Vessel v, out int ignitedCount)
        {
            ignitedCount = 0;
            double activeKN = 0.0;
            double allOperationalKN = 0.0;
            double atmAtm = v.staticPressurekPa / 101.325;

            for (int i = 0; i < _engines.Count; i++)
            {
                ModuleEngines e = _engines[i];
                if (e == null || e.flameout) continue;
                double frac = Math.Max(0.0, Math.Min(1.0, e.thrustPercentage * 0.01));
                double maxT = e.maxThrust * frac;
                if (e.atmosphereCurve != null)
                {
                    double ispVac = Math.Max(1.0, e.atmosphereCurve.Evaluate(0f));
                    double ispCur = Math.Max(1.0, e.atmosphereCurve.Evaluate((float)atmAtm));
                    maxT *= Math.Min(1.0, ispCur / ispVac);
                }

                if (e.EngineIgnited && e.isOperational)
                {
                    activeKN += maxT;
                    ignitedCount++;
                }
                allOperationalKN += maxT;
            }

            return activeKN > 0.5 ? activeKN : allOperationalKN;
        }

        private void PrimeLandingEngines()
        {
            for (int i = 0; i < _engines.Count; i++)
            {
                ModuleEngines e = _engines[i];
                if (e != null && !e.EngineIgnited && !e.flameout)
                    e.Activate();
            }
        }

        private static double ComputeTrueAgl(Vessel v, CelestialBody body, Vector3d vPos)
        {
            if (v.radarAltitude > 0.0 && v.radarAltitude < v.altitude + 100.0)
                return v.radarAltitude;
            double terr = Math.Max(0.0, v.terrainAltitude);
            return Math.Max(0.0, (vPos.magnitude - body.Radius) - terr);
        }

        private static Vector3d ClampMag(Vector3d v, double maxMag)
        {
            double m = v.magnitude;
            return (m > maxMag && m > 1e-8) ? (v * (maxMag / m)) : v;
        }

        private static double ClampD(double v, double lo, double hi) => v < lo ? lo : (v > hi ? hi : v);
    }
}
