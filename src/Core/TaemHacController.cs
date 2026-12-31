using System;
using System.Collections.Generic;
using UnityEngine;
using VectorHUD.Integrations;

namespace VectorHUD.Core
{
    public enum TaemPhase
    {
        Inactive = 0,
        Acquisition = 1,
        HacTurn = 2,
        FinalApproach = 3,
        HandedOff = 4
    }

    /// <summary>
    /// High-performance, zero-GC NASA Space Shuttle-style Terminal Area Energy Management (TAEM),
    /// dynamic Heading Alignment Cylinder (HAC), ILS Final Approach (Localizer + Glideslope),
    /// Proportional Auto-Speedbrake (ModuleAeroSurface), and Clean Pilot Handoff controller.
    /// Implements ITaemTerminalGuidance and plugs directly into ReentryBankController.TerminalExtension.
    /// </summary>
    public sealed class TaemHacController : ITaemTerminalGuidance
    {
        // Live read-only telemetry for HUD / ILS / 3D Overlay (0 B GC)
        public TaemPhase Phase { get; private set; } = TaemPhase.Inactive;
        public RunwayDefinition ActiveRunway { get; private set; }
        public bool UsingEndB { get; private set; }
        public int ActiveRunwayNumber { get; private set; } = 9;
        public double ActiveRunwayHeadingDeg { get; private set; } = 90.0;
        public int HacSide { get; private set; } = 1; // +1 = Right HAC (right turn), -1 = Left HAC (left turn)
        public double HacRadiusMeters { get; private set; } = 3200.0;
        public double FafDistMeters { get; private set; } = 8500.0;

        public double DistToThresholdMeters { get; private set; }
        public double LocalizerOffsetMeters { get; private set; } // + = right of centerline, - = left
        public double GlideslopeAltErrMeters { get; private set; } // + = above glideslope, - = below
        public double TargetGlideslopeDeg { get; private set; } = 8.0;
        public double TrackErrDeg { get; private set; }
        public double EnergyErrMeters { get; private set; } // + = high energy, - = low energy
        public double CurrentEasMs { get; private set; }
        public double TargetEasMs { get; private set; } = 100.0;
        public float SpeedbrakeFraction { get; private set; }
        public bool HasAirbrakes => _airbrakes.Count > 0;
        public float CommandedBankDeg { get; private set; }
        public float CommandedAoADeg { get; private set; }
        public bool HandoffReady { get; private set; }
        public bool HandoffTriggered { get; private set; }
        public string HandoffReason { get; private set; } = string.Empty;
        public bool OverlayValid { get; private set; }

        // Cached 3D Overlay geometry (lat/lon/alt in double -> pushed to VectorTrajectories at ~2 Hz!)
        public double HacCenterLat { get; private set; }
        public double HacCenterLon { get; private set; }
        public double FafLat { get; private set; }
        public double FafLon { get; private set; }
        public double FafAlt { get; private set; }
        public double Wp1Lat { get; private set; }
        public double Wp1Lon { get; private set; }
        public double Wp1Alt { get; private set; }

        // Internal state (zero allocations after init)
        private double _lastUpdateUT = -1.0;
        private double _aoaTrimDeg = 5.5;
        private double _gammaErrInt = 0.0;
        private bool _runwayLocked;
        private bool _nearRefreshed;
        private int _cachedBodyIdx = -1;
        private double _cachedTgtLat = double.NaN;
        private double _cachedTgtLon = double.NaN;
        private double _cachedCustomHdg = double.NaN;
        private bool _hacCommitted;
        private bool _inFinal;
        private int _bleedOrbitsDone;
        private bool _bleedBacksideSeen;

        // Cached vessel airbrakes (refreshed ONLY on vessel or part-count change -> 0 B/frame!)
        private Guid _brakeVesselId;
        private int _brakePartCount = -1;
        private readonly List<ModuleAeroSurface> _airbrakes = new List<ModuleAeroSurface>(8);
        private readonly List<float> _origBrakeAngles = new List<float>(8);
        private bool _brakesControlled;

        // Overlay sync throttle (no need to push static runway geometry every tick)
        private float _nextOverlayPushTime;
        private bool _lastOverlayPushedActive;

        public void Reset()
        {
            ReleaseSpeedbrakes();
            Phase = TaemPhase.Inactive;
            _lastUpdateUT = -1.0;
            _aoaTrimDeg = 5.5;
            _gammaErrInt = 0.0;
            _runwayLocked = false;
            _nearRefreshed = false;
            _hacCommitted = false;
            _inFinal = false;
            _bleedOrbitsDone = 0;
            _bleedBacksideSeen = false;
            HandoffReady = false;
            HandoffTriggered = false;
            HandoffReason = string.Empty;
            SpeedbrakeFraction = 0f;
            OverlayValid = false;
        }

        public void InvalidateRunwayCache()
        {
            _cachedBodyIdx = -1;
            _cachedTgtLat = double.NaN;
            _cachedTgtLon = double.NaN;
            _runwayLocked = false;
            _nearRefreshed = false;
            _hacCommitted = false;
            _inFinal = false;
        }

        /// <summary>
        /// Ensures ActiveRunway is resolved for the current target and optionally pushes the 3D HAC/Runway
        /// overlay to VectorTrajectories (safe to call from Flight/Map before TAEM begins so pilot previews HAC!).
        /// </summary>
        public void RefreshRunwayAndOverlay(Vessel v, TrajectoriesBridge trj, VectorHudSettings cfg, bool allowOverlay)
        {
            if (v == null || v.mainBody == null || trj == null || !trj.IsInstalled || cfg == null || !trj.HasTarget)
            {
                OverlayValid = false;
                if (_lastOverlayPushedActive && trj != null)
                {
                    _lastOverlayPushedActive = false;
                    trj.SetTerminalOverlay(false, -1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 8.0, false);
                }
                return;
            }

            CelestialBody body = v.mainBody;
            bool targetChanged =
                _cachedBodyIdx != body.flightGlobalsIndex ||
                double.IsNaN(_cachedTgtLat) ||
                Math.Abs(_cachedTgtLat - trj.TargetLat) > 1e-4 ||
                Math.Abs(_cachedTgtLon - trj.TargetLon) > 1e-4 ||
                Math.Abs(_cachedCustomHdg - cfg.ReentryCustomRunwayHdgDeg) > 0.25;

            if (targetChanged)
            {
                _cachedBodyIdx = body.flightGlobalsIndex;
                _cachedTgtLat = trj.TargetLat;
                _cachedTgtLon = trj.TargetLon;
                _cachedCustomHdg = cfg.ReentryCustomRunwayHdgDeg;
                _nearRefreshed = false;
                _runwayLocked = false;
                _hacCommitted = false;
                _inFinal = false;
                ActiveRunway = RunwayDetector.ResolveRunwayForTarget(body, trj.TargetLat, trj.TargetLon, cfg.ReentryCustomRunwayHdgDeg);
            }

            if (!ActiveRunway.Valid)
            {
                OverlayValid = false;
                return;
            }

            // Re-sample Live 3D active KSC runway once when vessel enters < 35 km (eliminates RSS 32-bit float jitter!)
            double distToRwyM = RunwayDetector.GreatCircleMeters(body.Radius, v.latitude, v.longitude, ActiveRunway.CenterLat, ActiveRunway.CenterLon);
            if (!_nearRefreshed && distToRwyM < 35000.0 && ActiveRunway.IsLive3D)
            {
                if (RunwayDetector.TryDetectActiveKscRunway(body, out RunwayDefinition fresh))
                    ActiveRunway = fresh;
                _nearRefreshed = true;
            }

            // Update runway end selection (AUTO picks straightest approach; 1=End A, 2=End B)
            if (cfg.ReentryRunwayEndPref == 1)
                UsingEndB = false;
            else if (cfg.ReentryRunwayEndPref == 2)
                UsingEndB = true;
            else if (!_runwayLocked)
                UsingEndB = ChooseBestRunwayEnd(v, body, ActiveRunway);

            ActiveRunway.GetApproachEnd(UsingEndB, out double thrLat, out double thrLon, out double thrAlt, out double rwyHdg, out int rwyNum);
            ActiveRunwayNumber = rwyNum;
            ActiveRunwayHeadingDeg = rwyHdg;
            TargetGlideslopeDeg = Mathf.Clamp(cfg.ReentryGlideslopeDeg, 3f, 22f);

            // Compute nominal geometry for overlay even prior to TAEM entry so pilot can preview HAC/centerline
            if (Phase == TaemPhase.Inactive)
                ComputeNominalGeometry(v, body, thrLat, thrLon, thrAlt, rwyHdg, TargetGlideslopeDeg);

            OverlayValid = allowOverlay && cfg.ReentryEnableTaemHac && cfg.ReentryVehicleClass == 0 && ActiveRunway.Valid;
            bool shouldShowOverlay = OverlayValid && (Phase != TaemPhase.Inactive || distToRwyM < Math.Max(45000.0, body.Radius * 0.045) || MapView.MapIsEnabled);

            float now = Time.unscaledTime;
            if (shouldShowOverlay && (now >= _nextOverlayPushTime || !_lastOverlayPushedActive))
            {
                _nextOverlayPushTime = now + 0.45f;
                _lastOverlayPushedActive = true;
                trj.SetTerminalOverlay(
                    true, body.flightGlobalsIndex,
                    ActiveRunway.StartLat, ActiveRunway.StartLon, ActiveRunway.StartAlt,
                    ActiveRunway.EndLat, ActiveRunway.EndLon, ActiveRunway.EndAlt,
                    HacCenterLat, HacCenterLon, HacRadiusMeters,
                    FafLat, FafLon, FafAlt,
                    Wp1Lat, Wp1Lon, Wp1Alt,
                    TargetGlideslopeDeg, UsingEndB);
            }
            else if (!shouldShowOverlay && _lastOverlayPushedActive)
            {
                _lastOverlayPushedActive = false;
                trj.SetTerminalOverlay(false, -1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 8.0, false);
            }
        }

        /// <summary>
        /// ITaemTerminalGuidance implementation called by ReentryBankController once entering TAEM gate.
        /// Computes exact zero-sideslip (noseDir, dorsalDir) for TAEM ACQ -> HAC -> Final Approach -> Handoff.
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

            // Only engage runway TAEM/HAC for Spaceplane class (0) when enabled and a target exists!
            if (v == null || v.mainBody == null || trj == null || cfg == null ||
                !cfg.ReentryEnableTaemHac || cfg.ReentryVehicleClass != 0 || !trj.HasTarget || v.LandedOrSplashed)
            {
                if (Phase != TaemPhase.Inactive)
                {
                    ReleaseSpeedbrakes();
                    Phase = TaemPhase.Inactive;
                }
                return false;
            }

            RefreshRunwayAndOverlay(v, trj, cfg, allowOverlay: true);
            if (!ActiveRunway.Valid) return false;

            CelestialBody body = v.mainBody;
            double nowUT = Planetarium.GetUniversalTime();
            double dt;
            if (_lastUpdateUT > 0.0 && nowUT >= _lastUpdateUT)
            {
                dt = nowUT - _lastUpdateUT;
                if (dt > 0.5) dt = 0.12;
            }
            else
            {
                dt = 0.12;
                // Initialize trim AoA from solved aerodynamic polar if available
                if (trj.HasPolar && trj.BestLdAoADeg > 1.0 && trj.BestLdAoADeg < 18.0)
                    _aoaTrimDeg = Math.Min(10.0, trj.BestLdAoADeg * 0.75);
            }
            _lastUpdateUT = nowUT;

            Vector3d vPos = v.GetWorldPos3D() - body.position;
            Vector3d airVel = v.obt_velocity - body.getRFrmVel(body.position + vPos);
            double airSpd = airVel.magnitude;
            if (airSpd < 15.0)
            {
                ReleaseSpeedbrakes();
                Phase = TaemPhase.Inactive;
                return false;
            }

            double gLocal = body.gravParameter / Math.Max(1.0, vPos.sqrMagnitude);
            double rho = Math.Max(0.0, v.atmDensity);
            CurrentEasMs = airSpd * Math.Sqrt(rho / 1.225);

            // Resolve active runway aiming point (120 m past threshold so glideslope aims onto solid asphalt)
            ActiveRunway.GetApproachEnd(UsingEndB, out double thrLat, out double thrLon, out double thrAlt, out double rwyHdgDeg, out int rwyNum);
            ActiveRunwayNumber = rwyNum;
            ActiveRunwayHeadingDeg = rwyHdgDeg;
            TargetGlideslopeDeg = Mathf.Clamp(cfg.ReentryGlideslopeDeg, 3f, 22f);

            RunwayDetector.OffsetLatLon(body.Radius, thrLat, thrLon, rwyHdgDeg, ActiveRunway.TouchdownOffsetMeters, out double aimLat, out double aimLon);
            Vector3d aimPos = body.GetWorldSurfacePosition(aimLat, aimLon, thrAlt) - body.position;

            // Local orthonormal runway basis at aiming point
            Vector3d aimUp = aimPos.normalized;
            Vector3d bodyUp = body.transform.up;
            Vector3d aimNorth = bodyUp - aimUp * Vector3d.Dot(bodyUp, aimUp);
            if (aimNorth.sqrMagnitude < 1e-8) aimNorth = Vector3d.forward;
            aimNorth.Normalize();
            Vector3d aimEast = Vector3d.Cross(aimUp, aimNorth).normalized;

            double rwyHdgRad = rwyHdgDeg * (Math.PI / 180.0);
            Vector3d rwyFwd = (aimNorth * Math.Cos(rwyHdgRad) + aimEast * Math.Sin(rwyHdgRad)).normalized;
            Vector3d rwyRight = Vector3d.Cross(aimUp, rwyFwd).normalized;

            // Aircraft position & velocity in runway frame:
            // xAlong < 0 before aiming point; yRight > 0 right of centerline; hAgl = altitude above runway
            Vector3d rel = vPos - aimPos;
            double xAlong = Vector3d.Dot(rel, rwyFwd);
            double yRight = Vector3d.Dot(rel, rwyRight);
            double hAgl = (vPos.magnitude - body.Radius) - thrAlt;

            double distBeforeAim = -xAlong;
            DistToThresholdMeters = Math.Sqrt(Math.Max(0.0, (distBeforeAim - ActiveRunway.TouchdownOffsetMeters) * (distBeforeAim - ActiveRunway.TouchdownOffsetMeters) + yRight * yRight));
            LocalizerOffsetMeters = yRight;

            double vFwd = Vector3d.Dot(airVel, rwyFwd);
            double vRight = Vector3d.Dot(airVel, rwyRight);
            double vHoriz = Math.Sqrt(vFwd * vFwd + vRight * vRight);
            Vector3d vUp = vPos.normalized;
            double vVert = Vector3d.Dot(airVel, vUp);

            double trackErrRad = Math.Atan2(vRight, vFwd); // + = heading right of runway, - = left
            TrackErrDeg = trackErrRad * (180.0 / Math.PI);
            double gammaCurRad = Math.Atan2(vVert, Math.Max(1.0, vHoriz));
            double gsRad = TargetGlideslopeDeg * (Math.PI / 180.0);

            // Lock runway direction once inside 28 km so we never flip-flop mid-HAC
            if (DistToThresholdMeters < 28000.0)
                _runwayLocked = true;

            // Scale FAF distance & nominal HAC radius by planet scale (RSS Earth ~9 km / 3.5 km; Stock Kerbin ~4.5 km / 1.6 km)
            double fafDist = ClampD(body.Radius * 0.00145, 4200.0, 9500.0);
            double nomHacR = ClampD(body.Radius * 0.00055, 1550.0, 3600.0);
            FafDistMeters = fafDist;

            // Compute aerodynamic turn-radius floor at current speed for 36 deg safe bank
            double minTurnR = (vHoriz * vHoriz) / Math.Max(1.0, gLocal * Math.Tan(36.0 * (Math.PI / 180.0)));

            // Select HAC side (Right=+1, Left=-1) before committing to HAC
            if (!_hacCommitted && !_inFinal)
            {
                double remR = EstimateHacTotalPath(xAlong, yRight, fafDist, nomHacR, +1);
                double remL = EstimateHacTotalPath(xAlong, yRight, fafDist, nomHacR, -1);
                HacSide = remR <= remL ? 1 : -1;
            }

            // Compute provisional HAC path & specific energy balance
            double provR = _hacCommitted ? HacRadiusMeters : ClampD(Math.Max(nomHacR, minTurnR * 1.08), nomHacR * 0.70, nomHacR * 1.60);
            ComputeHacKinematics(xAlong, yRight, fafDist, provR, HacSide,
                out double hacCx, out double hacCy, out double distToHacCenter,
                out double wp1X, out double wp1Y, out double distToWp1, out double arcRad);

            double pathRemM = _inFinal
                ? Math.Max(0.0, distBeforeAim)
                : (distToWp1 + provR * arcRad + fafDist);

            // Specific energy E = h + V^2 / (2g) vs nominal glide path energy
            double targetFinalV = 98.0; // ~98 m/s (~190 kt) comfortable spaceplane approach speed
            double taemSlope = Math.Tan(gsRad * (_inFinal ? 1.0 : 1.12));
            double eRef = pathRemM * taemSlope + (targetFinalV * targetFinalV) / (2.0 * Math.Max(0.5, gLocal));
            double eAct = Math.Max(0.0, hAgl) + (airSpd * airSpd) / (2.0 * Math.Max(0.5, gLocal));
            EnergyErrMeters = eAct - eRef;

            // Dynamically modulate HAC radius with energy surplus/deficit (rate-limited for butter-smooth turns!)
            double desiredHacR = ClampD(Math.Max(nomHacR + EnergyErrMeters * 0.30, minTurnR * 1.06), nomHacR * 0.65, nomHacR * 1.65);
            if (_hacCommitted)
                HacRadiusMeters = MoveTowardsD(HacRadiusMeters, desiredHacR, 90.0 * dt);
            else
                HacRadiusMeters = desiredHacR;

            // Recompute exact HAC geometry with active HacRadiusMeters
            ComputeHacKinematics(xAlong, yRight, fafDist, HacRadiusMeters, HacSide,
                out hacCx, out hacCy, out distToHacCenter,
                out wp1X, out wp1Y, out distToWp1, out arcRad);

            // Update 3D Overlay Lat/Lon/Alt coordinates for Map & Flight overlays
            UpdateOverlayCoords(body, aimLat, aimLon, thrAlt, rwyHdgDeg, fafDist, hacCx, hacCy, wp1X, wp1Y, gsRad);

            // Phase transitions: Acquisition -> HacTurn -> FinalApproach (with Straight-In shortcut & High-Energy HAC Bleed Orbit!)
            double hGsTarget = Math.Max(0.0, distBeforeAim) * Math.Tan(gsRad);
            GlideslopeAltErrMeters = hAgl - hGsTarget;

            // Track completed 360-deg bleed orbits on HAC so high-energy entries spiral down safely (max 2 bleed orbits)
            if (_hacCommitted && !_inFinal)
            {
                if (xAlong < -fafDist - HacRadiusMeters * 0.75)
                    _bleedBacksideSeen = true;
                else if (_bleedBacksideSeen && xAlong > -fafDist - HacRadiusMeters * 0.25 && Math.Abs(yRight) < HacRadiusMeters * 0.55)
                {
                    _bleedOrbitsDone++;
                    _bleedBacksideSeen = false;
                }
            }

            bool tooHighForFinal = GlideslopeAltErrMeters > 680.0 && hAgl > 1800.0 && _bleedOrbitsDone < 2;

            bool straightInEligible =
                !tooHighForFinal &&
                xAlong < -fafDist * 0.38 &&
                Math.Abs(yRight) < 1650.0 &&
                Math.Abs(TrackErrDeg) < 32.0 &&
                EnergyErrMeters < 1800.0;

            bool readyForFinal =
                straightInEligible ||
                (!tooHighForFinal &&
                 _hacCommitted &&
                 xAlong < -900.0 &&
                 xAlong > -fafDist - HacRadiusMeters * 0.45 &&
                 Math.Abs(yRight) < Math.Max(950.0, HacRadiusMeters * 0.38) &&
                 Math.Abs(TrackErrDeg) < 24.0);

            if (readyForFinal)
                _inFinal = true;

            if (_inFinal)
            {
                Phase = TaemPhase.FinalApproach;
            }
            else if (_hacCommitted || distToHacCenter <= HacRadiusMeters * 1.24 || distToWp1 <= Math.Max(900.0, vHoriz * 5.0))
            {
                _hacCommitted = true;
                Phase = TaemPhase.HacTurn;
            }
            else
            {
                Phase = TaemPhase.Acquisition;
            }

            // Compute desired bank angle (deg, + = right wing down) and desired flight-path angle (gammaCmdRad)
            double bankCmdDeg;
            double gammaCmdRad;

            if (Phase == TaemPhase.Acquisition)
            {
                TargetEasMs = ClampD(155.0 + (distToWp1 * 0.002), 140.0, 230.0);
                // Steer smoothly toward tangent point WP1
                double toWpX = wp1X - xAlong;
                double toWpY = wp1Y - yRight;
                double desTrack = Math.Atan2(toWpY, toWpX);
                double errRad = WrapPi(desTrack - trackErrRad);
                bankCmdDeg = ClampD(errRad * (180.0 / Math.PI) * 1.55, -42.0, 42.0);

                // Altitude-energy profile FPA
                double hProf = pathRemM * Math.Tan(gsRad * 1.10);
                double hErr = hAgl - hProf;
                gammaCmdRad = -(gsRad * 1.10) - ClampD(hErr / Math.Max(4500.0, pathRemM * 0.45), -0.10, 0.14);
            }
            else if (Phase == TaemPhase.HacTurn)
            {
                TargetEasMs = 132.0;
                // Coordinated orbit around HAC cylinder (Cx, Cy, R) with radial error feedback
                double rx = xAlong - hacCx;
                double ry = yRight - hacCy;
                double rCur = Math.Max(50.0, Math.Sqrt(rx * rx + ry * ry));
                double rErr = rCur - HacRadiusMeters; // + = outside cylinder -> need tighter turn toward C!
                double rDot = (rx * vFwd + ry * vRight) / rCur;

                // Feed-forward coordinated bank for cylinder radius R
                double nomBankRad = Math.Atan((vHoriz * vHoriz) / Math.Max(1.0, gLocal * HacRadiusMeters));
                double nomBankDeg = HacSide * nomBankRad * (180.0 / Math.PI);

                // Radial capture & damping: if outside cylinder (rErr > 0), add more turn toward HacSide
                double corrDeg = HacSide * (rErr * 0.032 + rDot * 0.28);
                bankCmdDeg = ClampD(nomBankDeg + corrDeg, -45.0, 45.0);

                // Follow continuous TAEM glide profile into FAF
                double hProf = (HacRadiusMeters * arcRad + fafDist) * Math.Tan(gsRad * 1.05);
                double hErr = hAgl - hProf;
                gammaCmdRad = -(gsRad * 1.05) - ClampD(hErr / 4200.0, -0.09, 0.12);
            }
            else // Phase == TaemPhase.FinalApproach (ILS Localizer + Glideslope!)
            {
                // Taper target approach airspeed smoothly as we close to runway threshold
                double dFrac = ClampD(distBeforeAim / Math.Max(2000.0, fafDist), 0.0, 1.0);
                TargetEasMs = 88.0 + dFrac * 36.0; // 124 m/s at FAF -> 88 m/s near threshold

                // Localizer steering: smooth intercept angle -> gentle coordinated bank (tightens near threshold)
                double lCap = ClampD(distBeforeAim * 0.30, 850.0, 2200.0);
                double interceptRad = -Math.Atan(yRight / lCap);
                interceptRad = ClampD(interceptRad, -0.45, 0.45); // max ~26 deg intercept cut
                double hdgErrRad = WrapPi(interceptRad - trackErrRad);

                double maxFinalBank = distBeforeAim < 2000.0 ? 14.0 : 25.0;
                bankCmdDeg = ClampD(hdgErrRad * (180.0 / Math.PI) * 1.65, -maxFinalBank, maxFinalBank);

                // Glideslope FPA tracking with smooth flare below 180 m AGL
                double gsCorrRad = ClampD(GlideslopeAltErrMeters / ClampD(distBeforeAim * 0.45, 650.0, 2400.0), -0.085, 0.115);
                gammaCmdRad = -gsRad - gsCorrRad;

                if (hAgl < 180.0)
                {
                    // Gentle pre-flare safety floor so aircraft approaches runway smoothly near minima
                    double flareFrac = ClampD((180.0 - hAgl) / 140.0, 0.0, 1.0);
                    double minGamma = -gsRad * (1.0 - flareFrac * 0.65);
                    if (gammaCmdRad < minGamma) gammaCmdRad = minGamma;
                }
            }

            // Hard aerodynamic stall / low-EAS envelope protection!
            double minSafeEas = 68.0;
            if (CurrentEasMs < minSafeEas + 12.0 && rho > 0.05)
            {
                double deficit = (minSafeEas + 12.0 - CurrentEasMs) / 12.0; // 0..1+
                double noseDownLimit = -(4.0 + deficit * 8.0) * (Math.PI / 180.0);
                if (gammaCmdRad > noseDownLimit) gammaCmdRad = noseDownLimit;
                bankCmdDeg *= Math.Max(0.25, 1.0 - deficit * 0.65);
            }

            // Rate-limit commanded bank smoothly (<= 16 deg/s)
            double maxBankStep = 16.0 * dt;
            CommandedBankDeg = (float)MoveTowardsD(CommandedBankDeg, bankCmdDeg, maxBankStep);

            // Convert FPA error -> closed-loop AoA with adaptive 1-g trim + turn lift compensation
            double gammaErr = ClampD(gammaCmdRad - gammaCurRad, -0.25, 0.25);
            if (Math.Abs(CommandedBankDeg) < 28.0 && CurrentEasMs > minSafeEas)
            {
                _gammaErrInt = ClampD(_gammaErrInt + gammaErr * dt * 1.4, -4.5, 6.5);
                _aoaTrimDeg = ClampD(5.0 + _gammaErrInt, 0.5, 12.5);
            }

            double bankRad = CommandedBankDeg * (Math.PI / 180.0);
            double turnBoost = _aoaTrimDeg * (1.0 / Math.Max(0.62, Math.Cos(bankRad)) - 1.0);
            double maxSafeAoA = v.mach > 0.85 ? 20.0 : 14.0;
            double minSafeAoA = -4.0;
            double aoaCmdDeg = ClampD(_aoaTrimDeg + turnBoost + gammaErr * (180.0 / Math.PI) * 0.85, minSafeAoA, maxSafeAoA);
            CommandedAoADeg = (float)aoaCmdDeg;

            // Construct exact zero-sideslip stability-axis (nose, dorsal) around airVel
            Vector3d velNorm = airVel / airSpd;
            Vector3d velLeft = Vector3d.Cross(velNorm, vUp);
            if (velLeft.sqrMagnitude < 1e-10) return false;
            velLeft.Normalize();
            Vector3d velRight = -velLeft;
            Vector3d velUp = Vector3d.Cross(velLeft, velNorm).normalized;

            double aoaRad = aoaCmdDeg * (Math.PI / 180.0);
            Vector3d bUp = velUp * Math.Cos(bankRad) + velRight * Math.Sin(bankRad);
            Vector3d nVec = (velNorm * Math.Cos(aoaRad) + bUp * Math.Sin(aoaRad)).normalized;
            Vector3d dVec = (-velNorm * Math.Sin(aoaRad) + bUp * Math.Cos(aoaRad)).normalized;

            noseDir = new Vector3((float)nVec.x, (float)nVec.y, (float)nVec.z);
            dorsalDir = new Vector3((float)dVec.x, (float)dVec.y, (float)dVec.z);

            // Proportional Auto-Speedbrake modulation (zero-GC cached ModuleAeroSurface)
            UpdateAutoSpeedbrake(v, cfg, dt, hAgl);

            // Evaluate Pilot Handoff readiness & trigger
            EvaluatePilotHandoff(cfg, hAgl, distBeforeAim);

            return true;
        }

        private void EvaluatePilotHandoff(VectorHudSettings cfg, double hAgl, double distBeforeAim)
        {
            HandoffReady = false;
            HandoffTriggered = false;
            HandoffReason = string.Empty;

            if (Phase != TaemPhase.FinalApproach) return;

            bool nearFinalGate = distBeforeAim < 7500.0 && Math.Abs(LocalizerOffsetMeters) < 450.0;
            HandoffReady = nearFinalGate;

            if (cfg.ReentryHandoffMode == 1) // AUTO disengage once stabilized on Final!
            {
                if (distBeforeAim <= 3500.0 &&
                    Math.Abs(LocalizerOffsetMeters) < 110.0 &&
                    Math.Abs(TrackErrDeg) < 7.0 &&
                    hAgl <= 700.0)
                {
                    TriggerHandoff("FINAL ALIGNED — PILOT HANDOFF");
                }
                return;
            }

            // Default Mode 0: Stick-Override (immediate handoff when pilot moves flight controls on Final)
            // + Decision Height safety gate (150 m AGL or < 850 m before threshold)
            if (nearFinalGate && IsHumanStickOverrideActive())
            {
                TriggerHandoff("PILOT OVERRIDE — MANUAL CONTROL");
                return;
            }

            if (hAgl <= 150.0 || distBeforeAim <= 850.0)
            {
                TriggerHandoff("FINAL MINIMA — PILOT HANDOFF");
            }
        }

        private void TriggerHandoff(string reason)
        {
            HandoffTriggered = true;
            HandoffReason = reason;
            Phase = TaemPhase.HandedOff;
            ReleaseSpeedbrakes();
        }

        /// <summary>
        /// Detects genuine human pilot flight input (keys or joystick axes) WITHOUT reading
        /// FlightInputHandler.state (which MechJeb SmartASS writes to via OnFlyByWire!).
        /// </summary>
        public static bool IsHumanStickOverrideActive()
        {
            // Ignore keyboard keys while typing into any UI input field
            if (UnityEngine.EventSystems.EventSystem.current != null &&
                UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject != null &&
                UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject.GetComponent<TMPro.TMP_InputField>() != null)
            {
                return false;
            }

            if (GameSettings.PITCH_UP.GetKey() || GameSettings.PITCH_DOWN.GetKey() ||
                GameSettings.ROLL_LEFT.GetKey() || GameSettings.ROLL_RIGHT.GetKey() ||
                GameSettings.YAW_LEFT.GetKey() || GameSettings.YAW_RIGHT.GetKey())
            {
                return true;
            }

            if (Mathf.Abs(GameSettings.AXIS_PITCH.GetAxis()) > 0.18f ||
                Mathf.Abs(GameSettings.AXIS_ROLL.GetAxis()) > 0.18f ||
                Mathf.Abs(GameSettings.AXIS_YAW.GetAxis()) > 0.18f)
            {
                return true;
            }

            return false;
        }

        private void UpdateAutoSpeedbrake(Vessel v, VectorHudSettings cfg, double dt, double hAgl)
        {
            EnsureAirbrakesCached(v);
            if (!cfg.ReentryAutoSpeedbrake || _airbrakes.Count == 0 || Phase == TaemPhase.Inactive || Phase == TaemPhase.HandedOff)
            {
                ReleaseSpeedbrakes();
                return;
            }

            double desiredFrac = 0.0;
            // Safety: immediately retract speedbrakes if airspeed is getting low or well below glideslope!
            if (CurrentEasMs < 78.0 || (Phase == TaemPhase.FinalApproach && GlideslopeAltErrMeters < -35.0))
            {
                desiredFrac = 0.0;
            }
            else if (Phase == TaemPhase.FinalApproach)
            {
                double altExcess = Math.Max(0.0, GlideslopeAltErrMeters - 12.0) / 140.0;
                double spdExcess = Math.Max(0.0, CurrentEasMs - (TargetEasMs + 6.0)) / 42.0;
                desiredFrac = ClampD(altExcess + spdExcess, 0.0, 1.0);
            }
            else
            {
                // TAEM ACQ / HAC: proportional energy-surplus bleed
                double eExcess = Math.Max(0.0, EnergyErrMeters - 120.0) / 2200.0;
                double spdExcess = Math.Max(0.0, CurrentEasMs - (TargetEasMs + 25.0)) / 80.0;
                desiredFrac = ClampD(Math.Max(eExcess, spdExcess * 0.75), 0.0, 1.0);
            }

            SpeedbrakeFraction = (float)MoveTowardsD(SpeedbrakeFraction, desiredFrac, 0.65 * dt);
            ApplySpeedbrakeFraction(SpeedbrakeFraction);
        }

        private void EnsureAirbrakesCached(Vessel v)
        {
            if (v == null || v.Parts == null) return;
            if (v.id == _brakeVesselId && v.Parts.Count == _brakePartCount) return;

            _brakeVesselId = v.id;
            _brakePartCount = v.Parts.Count;
            _airbrakes.Clear();
            _origBrakeAngles.Clear();

            var parts = v.Parts;
            for (int i = 0; i < parts.Count; i++)
            {
                Part p = parts[i];
                if (p == null || p.Modules == null) continue;
                var mods = p.Modules;
                for (int m = 0; m < mods.Count; m++)
                {
                    ModuleAeroSurface surf = mods[m] as ModuleAeroSurface;
                    if (surf != null)
                    {
                        _airbrakes.Add(surf);
                        float orig = float.IsNaN(surf.aeroDeployAngle) || surf.aeroDeployAngle <= 0.5f
                            ? surf.ctrlSurfaceRange
                            : surf.aeroDeployAngle;
                        _origBrakeAngles.Add(orig);
                    }
                }
            }
        }

        private void ApplySpeedbrakeFraction(float frac)
        {
            bool wantDeploy = frac > 0.03f;
            _brakesControlled = true;
            for (int i = 0; i < _airbrakes.Count; i++)
            {
                ModuleAeroSurface surf = _airbrakes[i];
                if (surf == null) continue;
                surf.deploy = wantDeploy;
                if (wantDeploy)
                    surf.aeroDeployAngle = Mathf.Clamp(frac, 0.03f, 1.0f) * _origBrakeAngles[i];
            }
        }

        public void ReleaseSpeedbrakes()
        {
            SpeedbrakeFraction = 0f;
            if (!_brakesControlled) return;
            _brakesControlled = false;
            for (int i = 0; i < _airbrakes.Count; i++)
            {
                ModuleAeroSurface surf = _airbrakes[i];
                if (surf == null) continue;
                surf.deploy = false;
                if (i < _origBrakeAngles.Count)
                    surf.aeroDeployAngle = _origBrakeAngles[i];
            }
        }

        private void ComputeNominalGeometry(
            Vessel v, CelestialBody body,
            double thrLat, double thrLon, double thrAlt, double rwyHdgDeg, double gsDeg)
        {
            double fafDist = ClampD(body.Radius * 0.00145, 4200.0, 9500.0);
            double nomHacR = ClampD(body.Radius * 0.00055, 1550.0, 3600.0);
            FafDistMeters = fafDist;
            HacRadiusMeters = nomHacR;

            RunwayDetector.OffsetLatLon(body.Radius, thrLat, thrLon, rwyHdgDeg, ActiveRunway.TouchdownOffsetMeters, out double aimLat, out double aimLon);
            Vector3d aimPos = body.GetWorldSurfacePosition(aimLat, aimLon, thrAlt) - body.position;
            Vector3d aimUp = aimPos.normalized;
            Vector3d bodyUp = body.transform.up;
            Vector3d aimNorth = bodyUp - aimUp * Vector3d.Dot(bodyUp, aimUp);
            if (aimNorth.sqrMagnitude < 1e-8) aimNorth = Vector3d.forward;
            aimNorth.Normalize();
            Vector3d aimEast = Vector3d.Cross(aimUp, aimNorth).normalized;

            double rRad = rwyHdgDeg * (Math.PI / 180.0);
            Vector3d rwyFwd = (aimNorth * Math.Cos(rRad) + aimEast * Math.Sin(rRad)).normalized;
            Vector3d rwyRight = Vector3d.Cross(aimUp, rwyFwd).normalized;

            Vector3d vPos = v.GetWorldPos3D() - body.position;
            Vector3d rel = vPos - aimPos;
            double xAlong = Vector3d.Dot(rel, rwyFwd);
            double yRight = Vector3d.Dot(rel, rwyRight);

            double remR = EstimateHacTotalPath(xAlong, yRight, fafDist, nomHacR, +1);
            double remL = EstimateHacTotalPath(xAlong, yRight, fafDist, nomHacR, -1);
            HacSide = remR <= remL ? 1 : -1;

            ComputeHacKinematics(xAlong, yRight, fafDist, nomHacR, HacSide,
                out double hacCx, out double hacCy, out _, out double wp1X, out double wp1Y, out _, out _);
            UpdateOverlayCoords(body, aimLat, aimLon, thrAlt, rwyHdgDeg, fafDist, hacCx, hacCy, wp1X, wp1Y, gsDeg * (Math.PI / 180.0));
        }

        private void UpdateOverlayCoords(
            CelestialBody body, double aimLat, double aimLon, double thrAlt, double rwyHdgDeg,
            double fafDist, double hacCx, double hacCy, double wp1X, double wp1Y, double gsRad)
        {
            // FAF sits at (-fafDist, 0) in runway frame -> heading = rwyHdg + 180
            RunwayDetector.OffsetLatLon(body.Radius, aimLat, aimLon, rwyHdgDeg + 180.0, fafDist, out double fLat, out double fLon);
            FafLat = fLat;
            FafLon = fLon;
            FafAlt = thrAlt + fafDist * Math.Tan(gsRad);

            // HAC center at (hacCx, hacCy)
            OffsetRunwayXY(body.Radius, aimLat, aimLon, rwyHdgDeg, hacCx, hacCy, out double cLat, out double cLon);
            HacCenterLat = cLat;
            HacCenterLon = cLon;

            // Tangent entry point WP1 at (wp1X, wp1Y)
            OffsetRunwayXY(body.Radius, aimLat, aimLon, rwyHdgDeg, wp1X, wp1Y, out double wLat, out double wLon);
            Wp1Lat = wLat;
            Wp1Lon = wLon;
            Wp1Alt = FafAlt + Math.Max(400.0, HacRadiusMeters * 0.45 * Math.Tan(gsRad * 1.1));
        }

        private static bool ChooseBestRunwayEnd(Vessel v, CelestialBody body, RunwayDefinition rwy)
        {
            Vector3d vPos = v.GetWorldPos3D() - body.position;
            Vector3d airVel = v.obt_velocity - body.getRFrmVel(body.position + vPos);
            Vector3d up = vPos.normalized;
            Vector3d hVel = airVel - up * Vector3d.Dot(airVel, up);

            // Compute bearing from vessel -> runway center if moving slowly, else align with velocity vector!
            Vector3d rwyCtr = body.GetWorldSurfacePosition(rwy.CenterLat, rwy.CenterLon, rwy.CenterAlt) - body.position;
            Vector3d approachVec = hVel.sqrMagnitude > 2500.0 ? hVel.normalized : (rwyCtr - vPos);
            approachVec = (approachVec - up * Vector3d.Dot(approachVec, up)).normalized;

            Vector3d bUp = body.transform.up;
            Vector3d north = bUp - up * Vector3d.Dot(bUp, up);
            if (north.sqrMagnitude < 1e-8) north = Vector3d.forward;
            north.Normalize();
            Vector3d east = Vector3d.Cross(up, north).normalized;

            double hARad = rwy.HeadingABDeg * (Math.PI / 180.0);
            Vector3d dirA = (north * Math.Cos(hARad) + east * Math.Sin(hARad)).normalized;

            // Positive dot -> vessel's incoming track aligns better with End A (HeadingAB), negative -> End B (HeadingBA)!
            return Vector3d.Dot(approachVec, dirA) < 0.0;
        }

        private static double EstimateHacTotalPath(double x, double y, double fafDist, double r, int side)
        {
            ComputeHacKinematics(x, y, fafDist, r, side, out _, out _, out _, out _, out _, out double distWp1, out double arcRad);
            return distWp1 + r * arcRad + fafDist;
        }

        /// <summary>
        /// Exact analytical external tangent point (WP1) and arc length on the Left (-1) or Right (+1) HAC cylinder
        /// tangent to the extended runway centerline at FAF = (-fafDist, 0).
        /// </summary>
        public static void ComputeHacKinematics(
            double x, double y, double fafDist, double r, int side,
            out double cx, out double cy, out double distToCenter,
            out double wp1X, out double wp1Y, out double distToWp1, out double arcRad)
        {
            int s = side >= 0 ? 1 : -1;
            cx = -fafDist;
            cy = s * r;

            double dx = x - cx;
            double dy = y - cy;
            distToCenter = Math.Sqrt(dx * dx + dy * dy);
            double alpha = Math.Atan2(dy, dx);
            double thetaFaf = -s * (Math.PI * 0.5);

            if (distToCenter > r * 1.01)
            {
                double beta = Math.Acos(ClampD(r / distToCenter, -1.0, 1.0));
                double thetaWp1 = alpha + s * beta;
                wp1X = cx + r * Math.Cos(thetaWp1);
                wp1Y = cy + r * Math.Sin(thetaWp1);
                distToWp1 = Math.Sqrt(Math.Max(0.0, distToCenter * distToCenter - r * r));
                arcRad = WrapPos2Pi(s * (thetaFaf - thetaWp1));
            }
            else
            {
                // Already on or inside cylinder -> project radially onto cylinder perimeter
                wp1X = cx + r * Math.Cos(alpha);
                wp1Y = cy + r * Math.Sin(alpha);
                distToWp1 = 0.0;
                arcRad = WrapPos2Pi(s * (thetaFaf - alpha));
            }
        }

        private static void OffsetRunwayXY(
            double bodyRadius, double aimLat, double aimLon, double rwyHdgDeg,
            double xFwd, double yRight, out double outLat, out double outLon)
        {
            double dist = Math.Sqrt(xFwd * xFwd + yRight * yRight);
            if (dist < 0.1)
            {
                outLat = aimLat;
                outLon = aimLon;
                return;
            }
            double relBrgDeg = Math.Atan2(yRight, xFwd) * (180.0 / Math.PI);
            RunwayDetector.OffsetLatLon(bodyRadius, aimLat, aimLon, rwyHdgDeg + relBrgDeg, dist, out outLat, out outLon);
        }

        private static double WrapPi(double rad)
        {
            double w = (rad + Math.PI) % (2.0 * Math.PI);
            if (w < 0.0) w += 2.0 * Math.PI;
            return w - Math.PI;
        }

        private static double WrapPos2Pi(double rad)
        {
            double w = rad % (2.0 * Math.PI);
            if (w < 0.0) w += 2.0 * Math.PI;
            return w;
        }

        private static double ClampD(double v, double lo, double hi) => v < lo ? lo : (v > hi ? hi : v);

        private static double MoveTowardsD(double cur, double tgt, double maxDelta)
        {
            double d = tgt - cur;
            if (Math.Abs(d) <= maxDelta) return tgt;
            return cur + Math.Sign(d) * maxDelta;
        }
    }
}
