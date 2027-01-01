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
        public const double ImaginaryLineWindowMeters = 1000.0; // +/-1 km lateral capture window on Imaginary Runway Line

        // Live read-only telemetry for HUD / ILS / 3D Overlay (0 B GC)
        public TaemPhase Phase { get; private set; } = TaemPhase.Inactive;
        public RunwayDefinition ActiveRunway { get; private set; }
        public bool UsingEndB { get; private set; }
        public int ActiveRunwayNumber { get; private set; } = 9;
        public double ActiveRunwayHeadingDeg { get; private set; } = 90.0;
        public int HacSide { get; private set; } = 1; // +1 = Right HAC (right turn), -1 = Left HAC (left turn)
        public double HacRadiusMeters { get; private set; } = 3200.0;
        public double FafDistMeters { get; private set; } = 8500.0;
        public double SkyGateAltMeters { get; private set; } = 10000.0;
        public bool InsideLineWindow { get; private set; }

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
            InsideLineWindow = false;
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
            InsideLineWindow = false;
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
                InsideLineWindow = false;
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

            // Compute nominal geometry & live manual ILS telemetry whenever not actively guiding Stage 1
            // so the 3D Runway/Sky Gate/Cone overlay AND ILS LOC/GS gauges remain live after pilot handoff!
            if (Phase == TaemPhase.Inactive || Phase == TaemPhase.HandedOff)
                ComputeNominalGeometry(v, body, thrLat, thrLon, thrAlt, rwyHdg, TargetGlideslopeDeg);

            OverlayValid = allowOverlay && cfg.ReentryEnableTaemHac && cfg.ReentryVehicleClass == 0 && ActiveRunway.Valid;
            bool shouldShowOverlay = OverlayValid && (Phase != TaemPhase.Inactive || distToRwyM < Math.Max(65000.0, body.Radius * 0.045) || MapView.MapIsEnabled);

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
        /// ITaemTerminalGuidance implementation called by ReentryBankController once entering TAEM zone.
        /// Guides Spaceplanes cleanly into the +/-1 km Imaginary-Line Sky Gate (@ 10 km RSS / 5 km Kerbin),
        /// then performs an immediate, clean Pilot Handoff (letting the pilot fly the Alignment Cone & Final
        /// Approach manually with Plane Mode + 3D Runway/Cone/ILS overlay active!).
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
            HandoffTriggered = false;

            // Only engage Sky Gate acquisition for Spaceplane class (0) when enabled and a target exists!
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

            // Already handed off at Sky Gate: keep 3D overlay + live ILS telemetry updated via RefreshRunwayAndOverlay,
            // never fight pilot inputs, and never re-trigger handoff!
            if (Phase == TaemPhase.HandedOff)
            {
                ReleaseSpeedbrakes();
                HandoffReady = false;
                return false;
            }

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

            // Sky Gate Acquisition (TO LINE) -> Clean Pilot Handoff right at the +/-1 km Imaginary-Line Sky Gate!
            // Pilot manually flies the Alignment Cone & ILS Final Approach using Plane Mode + 3D Runway/Cone Overlay.
            double fafDist = ClampD(body.Radius * 0.0010, 4800.0, 6800.0);
            double baseHacR = ClampD(body.Radius * 0.00044, 1850.0, 2850.0);
            double maxHacR = Math.Max(baseHacR * 2.8, ClampD(body.Radius * 0.00145, 3800.0, 9200.0));
            double skyGateAlt = body.atmosphere ? ClampD(body.atmosphereDepth * 0.0715, 4200.0, 10000.0) : 5000.0;
            FafDistMeters = fafDist;
            SkyGateAltMeters = skyGateAlt;

            double hFafTarget = fafDist * Math.Tan(gsRad);
            double minSafeConeAlt = hFafTarget + Math.Max(1800.0, baseHacR * 0.78);
            double altAboveFaf = Math.Max(0.0, hAgl - hFafTarget);
            double minTurnR = (vHoriz * vHoriz) / Math.Max(1.0, gLocal * Math.Tan(42.0 * (Math.PI / 180.0)));

            // Imaginary Runway Line +/-1 km Sky Gate capture window centered around FAF (-fafDist, 0)
            double dxGate = xAlong + fafDist;
            double distToSkyGate = Math.Sqrt(dxGate * dxGate + yRight * yRight);
            bool nearKscGateX = xAlong >= -(fafDist + Math.Max(3000.0, baseHacR * 1.15)) && xAlong <= Math.Max(2200.0, baseHacR * 0.85);
            InsideLineWindow = Math.Abs(yRight) <= ImaginaryLineWindowMeters && nearKscGateX;

            // Keep 3D Cone overlay sized realistically for pilot visual reference!
            double altRadiusSlope = Math.Abs(TrackErrDeg) > 105.0 ? 0.38 : 0.22;
            HacSide = ChooseSkyGateConeSide(TrackErrDeg, yRight);
            HacRadiusMeters = ClampD(Math.Max(baseHacR * 0.86 + altAboveFaf * altRadiusSlope, minTurnR * 1.05), baseHacR * 0.70, maxHacR);

            ComputeHacKinematics(xAlong, yRight, fafDist, HacRadiusMeters, HacSide,
                out double hacCx, out double hacCy, out _,
                out double wp1X, out double wp1Y, out _, out double arcRad);

            double hGsTarget = Math.Max(0.0, distBeforeAim) * Math.Tan(gsRad);
            GlideslopeAltErrMeters = hAgl - hGsTarget;

            double estConeArcM = HacRadiusMeters * (Math.Abs(TrackErrDeg) < 55.0 ? 2.0 * Math.PI : Math.Max(Math.PI, arcRad));
            double pathRemM = distToSkyGate + estConeArcM + fafDist;
            double targetFinalV = 98.0;
            double eRef = pathRemM * Math.Tan(gsRad * 1.08) + (targetFinalV * targetFinalV) / (2.0 * Math.Max(0.5, gLocal));
            double eAct = Math.Max(0.0, hAgl) + (airSpd * airSpd) / (2.0 * Math.Max(0.5, gLocal));
            EnergyErrMeters = eAct - eRef;

            // Update 3D Overlay Lat/Lon/Alt coordinates for Map & Flight overlays
            UpdateOverlayCoords(body, aimLat, aimLon, thrAlt, rwyHdgDeg, fafDist, hacCx, hacCy, wp1X, wp1Y, gsRad);

            // Check immediate clean Pilot Handoff triggers at Sky Gate (or safety/override conditions):
            bool reachedSkyGate = InsideLineWindow || distToSkyGate <= Math.Max(1100.0, vHoriz * 3.0);
            bool nearRunwayPastGate = DistToThresholdMeters < 2200.0 || (xAlong > -fafDist * 0.45 && Math.Abs(yRight) <= 1200.0 && hAgl < minSafeConeAlt);
            bool lowAltAligned = hAgl < minSafeConeAlt && xAlong < -1600.0 && Math.Abs(yRight) <= 1200.0 && Math.Abs(TrackErrDeg) < 42.0;

            HandoffReady = distToSkyGate < 22000.0 || DistToThresholdMeters < 22000.0;

            if (reachedSkyGate)
            {
                TriggerHandoff("SKY GATE REACHED — PILOT HANDOFF");
                return false;
            }
            if (hAgl <= 450.0)
            {
                TriggerHandoff("LOW ALTITUDE — PILOT HANDOFF");
                return false;
            }
            if (nearRunwayPastGate || lowAltAligned)
            {
                TriggerHandoff("APPROACH GATE — PILOT HANDOFF");
                return false;
            }
            if (HandoffReady && IsHumanStickOverrideActive())
            {
                TriggerHandoff("PILOT OVERRIDE — MANUAL CONTROL");
                return false;
            }

            // Stage 1 (TO LINE): Smooth energy-preserving glide directly into the +/-1 km Imaginary Runway Line Sky Gate!
            Phase = TaemPhase.Acquisition;
            bool lowEnergyStretch = hAgl < minSafeConeAlt + 1500.0 && EnergyErrMeters < -150.0;
            double maxSafeTurnBank = lowEnergyStretch ? 26.0 : (CurrentEasMs < 105.0 ? 32.0 : 42.0);
            double minGlideRad = lowEnergyStretch ? -3.0 * (Math.PI / 180.0) : -4.5 * (Math.PI / 180.0);

            TargetEasMs = ClampD(150.0 + (distToSkyGate * 0.0018), 140.0, 230.0);
            double aimX = xAlong < -(fafDist + 2000.0)
                ? Math.Min(-fafDist, xAlong + Math.Max(4500.0, Math.Abs(yRight) * 1.35))
                : -fafDist;
            double desTrack = Math.Atan2(0.0 - yRight, aimX - xAlong);
            double errRad = WrapPi(desTrack - trackErrRad);
            double bankCmdDeg = ClampD(errRad * (180.0 / Math.PI) * 1.50, -maxSafeTurnBank, maxSafeTurnBank);

            // Protect arrival altitude toward skyGateAlt (~10 km RSS / ~5 km Kerbin) — NEVER dive prematurely!
            double gammaCmdRad;
            if (hAgl > skyGateAlt + 900.0)
            {
                double reqGamma = -Math.Atan2(hAgl - skyGateAlt, Math.Max(3000.0, distToSkyGate));
                gammaCmdRad = ClampD(reqGamma, -20.0 * (Math.PI / 180.0), minGlideRad);
            }
            else
            {
                double gentleGamma = -Math.Atan2(Math.Max(0.0, hAgl - (minSafeConeAlt + 1200.0)), Math.Max(6000.0, distToSkyGate));
                gammaCmdRad = ClampD(gentleGamma, -9.0 * (Math.PI / 180.0), minGlideRad);
            }

            // Hard aerodynamic stall / low-EAS envelope protection!
            double minSafeEas = 70.0;
            if (CurrentEasMs < minSafeEas + 14.0 && rho > 0.05)
            {
                double deficit = (minSafeEas + 14.0 - CurrentEasMs) / 14.0;
                double noseDownLimit = -(4.0 + deficit * 8.0) * (Math.PI / 180.0);
                if (gammaCmdRad > noseDownLimit) gammaCmdRad = noseDownLimit;
                bankCmdDeg *= Math.Max(0.20, 1.0 - deficit * 0.65);
            }

            // Rate-limit commanded bank smoothly (18 deg/s)
            double maxBankStep = 18.0 * dt;
            CommandedBankDeg = (float)MoveTowardsD(CommandedBankDeg, bankCmdDeg, maxBankStep);

            // Convert FPA error -> closed-loop AoA with Best-L/D Maximum-Range Glide Cap when low on energy!
            double bestLdAoA = (trj.HasPolar && trj.BestLdAoADeg > 2.5 && trj.BestLdAoADeg < 16.0)
                ? trj.BestLdAoADeg
                : 8.5;

            double gammaErr = ClampD(gammaCmdRad - gammaCurRad, -0.25, 0.25);
            if (Math.Abs(CommandedBankDeg) < 46.0 && CurrentEasMs > minSafeEas)
            {
                double bankFactor = Math.Max(0.60, Math.Cos(CommandedBankDeg * (Math.PI / 180.0)));
                double maxTrimCap = lowEnergyStretch ? Math.Min(11.5, bestLdAoA + 1.5) : 14.5;
                _gammaErrInt = ClampD(_gammaErrInt + gammaErr * dt * 1.35 * bankFactor, -4.5, maxTrimCap - 5.5);
                _aoaTrimDeg = ClampD(5.5 + _gammaErrInt, 0.5, maxTrimCap);
            }

            double bankRad = CommandedBankDeg * (Math.PI / 180.0);
            double turnBoost = _aoaTrimDeg * (1.0 / Math.Max(0.58, Math.Cos(bankRad)) - 1.0);
            double maxSafeAoA = lowEnergyStretch
                ? Math.Min(12.5, bestLdAoA + 2.2 + Math.Min(2.0, turnBoost))
                : (v.mach > 0.85 ? 22.0 : 18.0);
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

            // Proportional Auto-Speedbrake modulation (only when significantly above safe Sky Gate altitude!)
            UpdateAutoSpeedbrake(v, cfg, dt, hAgl);

            return true;
        }

        private void TriggerHandoff(string reason)
        {
            HandoffReady = false;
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
            // Sky Gate Acquisition (TO LINE): NEVER bleed altitude with airbrakes unless well ABOVE safe Sky Gate altitude!
            if (CurrentEasMs >= 80.0 && EnergyErrMeters >= 80.0 && Phase == TaemPhase.Acquisition && hAgl > SkyGateAltMeters + 1200.0)
            {
                double gateAltEx = (hAgl - (SkyGateAltMeters + 1200.0)) / 3500.0;
                double spdEx = Math.Max(0.0, CurrentEasMs - (TargetEasMs + 35.0)) / 90.0;
                desiredFrac = ClampD(Math.Max(gateAltEx, spdEx * 0.60), 0.0, 0.85);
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
            double fafDist = ClampD(body.Radius * 0.0010, 4800.0, 6800.0);
            double nomHacR = ClampD(body.Radius * 0.00044, 1850.0, 2850.0);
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
            Vector3d airVel = v.obt_velocity - body.getRFrmVel(body.position + vPos);
            Vector3d rel = vPos - aimPos;
            double xAlong = Vector3d.Dot(rel, rwyFwd);
            double yRight = Vector3d.Dot(rel, rwyRight);
            double hAgl = (vPos.magnitude - body.Radius) - thrAlt;
            double distBeforeAim = -xAlong;
            double gsRad = gsDeg * (Math.PI / 180.0);

            // Live manual ILS & energy telemetry (keeps LOC / GS / TRK / EAS HUD gauges live during manual Cone & Final!)
            DistToThresholdMeters = Math.Sqrt(Math.Max(0.0, (distBeforeAim - ActiveRunway.TouchdownOffsetMeters) * (distBeforeAim - ActiveRunway.TouchdownOffsetMeters) + yRight * yRight));
            LocalizerOffsetMeters = yRight;
            GlideslopeAltErrMeters = hAgl - Math.Max(0.0, distBeforeAim) * Math.Tan(gsRad);
            double vFwd = Vector3d.Dot(airVel, rwyFwd);
            double vRight = Vector3d.Dot(airVel, rwyRight);
            TrackErrDeg = Math.Atan2(vRight, vFwd) * (180.0 / Math.PI);
            CurrentEasMs = airVel.magnitude * Math.Sqrt(Math.Max(0.0, v.atmDensity) / 1.225);
            double gLocal = body.gravParameter / Math.Max(1.0, vPos.sqrMagnitude);
            double eRef = Math.Max(0.0, distBeforeAim) * Math.Tan(gsRad) + (98.0 * 98.0) / (2.0 * Math.Max(0.5, gLocal));
            EnergyErrMeters = (Math.Max(0.0, hAgl) + airVel.sqrMagnitude / (2.0 * Math.Max(0.5, gLocal))) - eRef;

            if (!_runwayLocked && Phase == TaemPhase.Inactive)
                HacSide = ChooseSkyGateConeSide(TrackErrDeg, yRight);

            ComputeHacKinematics(xAlong, yRight, fafDist, nomHacR, HacSide,
                out double hacCx, out double hacCy, out _, out double wp1X, out double wp1Y, out _, out _);
            UpdateOverlayCoords(body, aimLat, aimLon, thrAlt, rwyHdgDeg, fafDist, hacCx, hacCy, wp1X, wp1Y, gsRad);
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

        private static int ChooseSkyGateConeSide(double trackErrDeg, double yRight)
        {
            // Crossing the Imaginary Line obliquely -> continue smoothly into the Cone on the crossing side (zero S-kink!).
            // Arriving dead-straight -> curve cleanly onto the slight offset side (default Right +1).
            if (Math.Abs(trackErrDeg) >= 18.0)
                return trackErrDeg >= 0.0 ? 1 : -1;
            return yRight >= 0.0 ? 1 : -1;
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
