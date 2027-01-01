using System;
using UnityEngine;
using VectorHUD.Integrations;

namespace VectorHUD.Core
{
    public enum ReentryBankPhase
    {
        Idle = 0,
        WaitQ = 1,
        HoldRight = 2,
        HoldLeft = 3,
        Reversing = 4,
        Terminal = 5
    }

    /// <summary>
    /// Future plug-in hook for Auto-Fly HAC (Heading Alignment Cylinder) terminal glide guidance.
    /// Currently null -> TAEM smoothly aligns heading toward the landing target at the optimal gate
    /// and hands off cleanly to the pilot!
    /// </summary>
    public interface ITaemTerminalGuidance
    {
        bool TryComputeTerminalAttitude(Vessel v, TrajectoriesBridge trj, VectorHudSettings cfg, out Vector3 noseDir, out Vector3 dorsalDir);
    }

    /// <summary>
    /// High-performance, zero-allocation NASA FNPEG Stability-Axis Energy Management & Roll Reversal Controller:
    /// - Holds exact Mach/Energy-scheduled AoA (or legacy 4-band DESCENT AoA) with ZERO sideslip.
    /// - Consumes VectorTrajectories' 3-DOF FNPEG solved bank magnitude + auto lift polarity + online aero bias.
    /// - Applies identical live Phugoid (hDot) damping & Thermal/Peak-G corridor guard so live flight matches prediction 1:1.
    /// - Enforces adaptive crossrange azimuth deadband + reversal cooldown + shortest safe roll path.
    /// - Transitions cleanly into TAEM Handoff aligned directly toward the landing site at the optimal energy gate!
    /// </summary>
    public sealed class ReentryBankController
    {
        public ReentryBankPhase Phase { get; private set; } = ReentryBankPhase.Idle;
        public float CurrentVesselBankDeg { get; private set; }
        public float CommandedBankDeg { get; private set; }
        public float CommandedAoADeg { get; private set; }
        public float TargetBankMagDeg { get; private set; }
        public int BankSign { get; private set; } = 1; // +1 = Right bank, -1 = Left bank
        public float AzimuthErrDeg { get; private set; } // + = target RIGHT of track, - = target LEFT
        public float ActiveCorridorDeg { get; private set; } = 8f;
        public bool UsingFnpegSolver { get; private set; }
        public bool IsPathConstrained { get; private set; }
        public bool TaemHandoffReady { get; private set; }
        public bool IsTerminalExtensionActive { get; private set; }
        public double NextReversalCountdownSec { get; private set; } = -1.0;
        public float DownrangeErrKm { get; private set; }
        public float CrossrangeErrKm { get; private set; }
        public float LiveHeatNorm { get; private set; }
        public bool HasValidCue { get; private set; }
        public Vector3 BankedNoseDir { get; private set; }
        public Vector3 BankedDorsalDir { get; private set; }

        /// <summary>Optional Spaceplane Sky Gate terminal guidance hook.</summary>
        public ITaemTerminalGuidance TerminalExtension { get; set; }

        /// <summary>Optional Starship Skydiver Glide + Flip + Powered Landing guidance hook.</summary>
        public ITaemTerminalGuidance StarshipTerminalExtension { get; set; }

        private double _lastUpdateUT = -1.0;
        private double _lastReversalUT = -1e9;
        private bool _hasRefTrack;
        private int _refTrackBodyIdx = -1;
        private Vector3d _refTrackBodyLocal;
        private bool _initializedFromVessel;
        private bool _taemLatched;

        private const double MinDynamicPressureKpa = 0.12;
        private const double ReversalCooldownSec = 14.0;

        public void Reset()
        {
            Phase = ReentryBankPhase.Idle;
            _lastUpdateUT = -1.0;
            _hasRefTrack = false;
            _refTrackBodyIdx = -1;
            _initializedFromVessel = false;
            _taemLatched = false;
            HasValidCue = false;
            IsPathConstrained = false;
            TaemHandoffReady = false;
            IsTerminalExtensionActive = false;
            NextReversalCountdownSec = -1.0;
        }

        public void RequestManualFlip()
        {
            BankSign = BankSign >= 0 ? -1 : 1;
            _lastReversalUT = Planetarium.GetUniversalTime();
            if (Phase == ReentryBankPhase.HoldLeft || Phase == ReentryBankPhase.HoldRight)
                Phase = ReentryBankPhase.Reversing;
        }

        public static double ResolveEffectiveTaemDistMeters(CelestialBody body, VectorHudSettings cfg, TrajectoriesBridge trj = null)
        {
            if (cfg == null) return 0.0;
            if (cfg.ReentryVehicleClass == 2) return 0.0; // Capsule targets LZ directly
            if (cfg.ReentryTaemDistKm > 0.05f) return cfg.ReentryTaemDistKm * 1000.0;
            double r = body != null ? body.Radius : 600000.0;
            if (cfg.ReentryVehicleClass == 1) // Starship belly-flop overhead gate
                return Math.Max(1200.0, Math.Min(8000.0, r * 0.0007));
            // Spaceplane Imaginary-Line Sky Gate sits directly at FAF (~6.4 km RSS Earth, ~4.8 km Stock Kerbin)
            // evaluated at 10 km AGL (RSS) / 5 km AGL (Kerbin) so arrival over KSC has guaranteed altitude margin!
            return Math.Max(4800.0, Math.Min(6800.0, r * 0.0010));
        }

        public static double ResolveSkyGateAltMeters(CelestialBody body, VectorHudSettings cfg)
        {
            if (body == null || !body.atmosphere || cfg == null || cfg.ReentryVehicleClass != 0)
                return 0.0;
            return Math.Max(4200.0, Math.Min(10000.0, body.atmosphereDepth * 0.0715));
        }

        /// <summary>
        /// Evaluates NASA FNPEG bank magnitude, Phugoid + Thermal/G corridor guard, roll reversal state,
        /// TAEM handoff alignment, and stability-axis (nose, dorsal) attitude vectors (0 B GC).
        /// </summary>
        public bool UpdateGuidance(
            Vessel v,
            TrajectoriesBridge trj,
            VectorHudSettings cfg,
            out Vector3 noseDir,
            out Vector3 dorsalDir)
        {
            noseDir = Vector3.zero;
            dorsalDir = Vector3.zero;
            HasValidCue = false;
            IsPathConstrained = false;
            TaemHandoffReady = false;
            IsTerminalExtensionActive = false;

            if (v == null || v.mainBody == null || trj == null || !trj.IsInstalled || cfg == null || v.LandedOrSplashed)
            {
                Phase = ReentryBankPhase.Idle;
                NextReversalCountdownSec = -1.0;
                return false;
            }

            CelestialBody body = v.mainBody;
            Vector3d vPos = v.GetWorldPos3D() - body.position;
            Vector3d airVel = v.obt_velocity - body.getRFrmVel(body.position + vPos);
            double airSpdSq = airVel.sqrMagnitude;
            if (airSpdSq < 1.0)
            {
                Phase = ReentryBankPhase.Idle;
                NextReversalCountdownSec = -1.0;
                return false;
            }

            double airSpd = Math.Sqrt(airSpdSq);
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
            }
            _lastUpdateUT = nowUT;

            // Stability-axis basis around air-relative velocity (Unity left-handed: Cross(vel, up) = LEFT!)
            Vector3d up = vPos.normalized;
            Vector3d velNorm = airVel / airSpd;
            Vector3d velLeft = Vector3d.Cross(velNorm, up);
            if (velLeft.sqrMagnitude < 1e-10)
            {
                Phase = ReentryBankPhase.Idle;
                return false;
            }
            velLeft.Normalize();
            Vector3d velRight = -velLeft;
            Vector3d velUp = Vector3d.Cross(velLeft, velNorm).normalized;

            // Evaluate exact scheduled AoA (NASA Mach/Energy schedule if active, else 4-band DescentProfile)
            double aoa;
            if (cfg.ReentryUseAutoAoA && trj.HasEnergySolver && trj.TryEvaluateScheduledAoARad(v, out double schedAoA))
                aoa = schedAoA;
            else if (!trj.TryEvaluateProfileAoA(v, out aoa))
                aoa = trj.IsProgradeEntry ? 0.0 : Math.PI;

            double retroFlip = Math.Cos(aoa) >= 0.0 ? 1.0 : -1.0;
            double dispAoA = Math.Abs(aoa) > Math.PI * 0.5
                ? (aoa < 0.0 ? (-Math.PI - aoa) : (Math.PI - aoa))
                : aoa;
            CommandedAoADeg = (float)(Math.Abs(dispAoA) * (180.0 / Math.PI));

            // Effective lift polarity (respects auto-detected natural lift sign AND user InvertLift toggle!)
            int natSign = trj.HasEnergySolver && trj.NaturalLiftSign < 0 ? -1 : 1;
            bool effInvert = (natSign < 0) ^ cfg.ReentryInvertLift;

            // Measure live vessel stability-axis bank angle around airVel
            Transform rt = v.ReferenceTransform;
            Vector3d curDorsal = rt != null ? (Vector3d)(-rt.forward) : velUp;
            Vector3d dPerp = curDorsal - velNorm * Vector3d.Dot(curDorsal, velNorm);
            if (dPerp.sqrMagnitude > 1e-6)
            {
                dPerp.Normalize();
                Vector3d dEff = dPerp * (retroFlip * (effInvert ? -1.0 : 1.0));
                CurrentVesselBankDeg = (float)(Math.Atan2(Vector3d.Dot(dEff, velRight), Vector3d.Dot(dEff, velUp)) * (180.0 / Math.PI));
            }

            if (!_initializedFromVessel)
            {
                CommandedBankDeg = Mathf.Clamp(CurrentVesselBankDeg, -175f, 175f);
                if (Mathf.Abs(CurrentVesselBankDeg) > 10f)
                    BankSign = CurrentVesselBankDeg >= 0f ? 1 : -1;
                _initializedFromVessel = true;
            }

            // Live Sutton-Graves convective heating fraction matching AeroPolarSolver 1:1
            double vOrb = Math.Sqrt(body.gravParameter / Math.Max(1000.0, body.Radius));
            double rho = v.atmDensity;
            if (rho > 1e-10 && airSpd > 200.0)
            {
                double qDot = 1.7415e-7 * Math.Sqrt(rho) * airSpd * airSpd * airSpd;
                double vRatio = Math.Max(0.25, vOrb / 7905.0);
                double clsMult = cfg.ReentryVehicleClass == 0 ? 1.0 : (cfg.ReentryVehicleClass == 1 ? 1.35 : 1.90);
                double limKw = 1350.0 * clsMult * Math.Pow(vRatio, 2.05);
                LiveHeatNorm = (float)(qDot / Math.Max(25.0, limKw));
            }
            else
            {
                LiveHeatNorm = 0f;
            }

            // Downrange / crossrange telemetry & next reversal countdown from background 3-DOF FNPEG solver
            DownrangeErrKm = (float)(trj.DownrangeErrMeters * 0.001);
            CrossrangeErrKm = (float)(trj.CrossrangeErrMeters * 0.001);
            NextReversalCountdownSec = (trj.HasEnergySolver && trj.ReversalCount > 0 && trj.NextReversalUT > nowUT)
                ? (trj.NextReversalUT - nowUT)
                : -1.0;

            // Compute signed azimuth error (+ = target RIGHT of ground track, - = target LEFT)
            Vector3d hVel = airVel - up * Vector3d.Dot(airVel, up);
            double azmDeg = 0.0;
            bool hasAzm = false;
            double surfDistToTargetM = double.PositiveInfinity;
            Vector3d hTgtDir = Vector3d.zero;

            if (hVel.sqrMagnitude > 1.0)
            {
                Vector3d hFwd = hVel.normalized;
                Vector3d hRight = Vector3d.Cross(up, hFwd);
                if (hRight.sqrMagnitude > 1e-10)
                {
                    hRight.Normalize();
                    if (trj.HasTarget)
                    {
                        Vector3d tgtRel = body.GetWorldSurfacePosition(trj.TargetLat, trj.TargetLon, 0.0) - body.position;
                        double cosGC = Math.Max(-1.0, Math.Min(1.0, Vector3d.Dot(up, tgtRel.normalized)));
                        surfDistToTargetM = body.Radius * Math.Acos(cosGC);

                        Vector3d toTgt = tgtRel - vPos;
                        Vector3d hTgt = toTgt - up * Vector3d.Dot(toTgt, up);
                        if (hTgt.sqrMagnitude > 1.0)
                        {
                            hTgtDir = hTgt.normalized;
                            azmDeg = Math.Atan2(Vector3d.Dot(hTgtDir, hRight), Vector3d.Dot(hTgtDir, hFwd)) * (180.0 / Math.PI);
                            hasAzm = true;
                        }
                        _hasRefTrack = false;
                    }
                    else
                    {
                        if (!_hasRefTrack || _refTrackBodyIdx != body.flightGlobalsIndex)
                        {
                            _refTrackBodyLocal = body.transform.InverseTransformDirection(hFwd).normalized;
                            _refTrackBodyIdx = body.flightGlobalsIndex;
                            _hasRefTrack = true;
                        }
                        Vector3d refWorld = body.transform.TransformDirection(_refTrackBodyLocal);
                        Vector3d hRef = refWorld - up * Vector3d.Dot(refWorld, up);
                        if (hRef.sqrMagnitude > 1e-6)
                        {
                            azmDeg = Math.Atan2(Vector3d.Dot(hRef, hRight), Vector3d.Dot(hRef, hFwd)) * (180.0 / Math.PI);
                            hasAzm = true;
                        }
                    }
                }
            }
            AzimuthErrDeg = (float)azmDeg;

            // 3-regime NASA Shuttle-style tightening corridor scaled by vehicle L/D (matches EntryPropagator 1:1!)
            float baseCorr = Mathf.Clamp(cfg.ReentryCorridorDeg, 1f, 25f);
            float ldScale = (trj.HasEnergySolver && trj.HasPolar) ? Mathf.Clamp((float)(trj.HypersonicLD / 0.85), 0.14f, 1.0f) : 1f;
            float scaledBase = Mathf.Max(0.85f, baseCorr * ldScale);
            float machF = (float)v.mach;
            float cutMach = Mathf.Clamp(cfg.ReentryCutoffMach, 0.3f, 6.0f);
            float activeCorr;
            if (ldScale > 0.60f)
            {
                float hiCorr = Mathf.Min(18f, scaledBase * 1.35f);
                float midCorr = Mathf.Max(2.2f, scaledBase * 0.42f);
                float preTaemCorr = Mathf.Max(0.9f, scaledBase * 0.15f);
                if (machF >= 8f) activeCorr = hiCorr;
                else if (machF >= 3.5f) activeCorr = Mathf.Lerp(midCorr, hiCorr, (machF - 3.5f) / 4.5f);
                else activeCorr = Mathf.Lerp(preTaemCorr, midCorr, Mathf.Clamp01((machF - cutMach) / Mathf.Max(0.5f, 3.5f - cutMach)));
            }
            else
            {
                float machFrac = Mathf.Clamp01((machF - cutMach) / Mathf.Max(2f, 14f - cutMach));
                float minCorr = Mathf.Min(scaledBase * 0.30f, 1.8f * ldScale);
                activeCorr = Mathf.Max(0.25f, Mathf.Lerp(minCorr, scaledBase, machFrac));
            }
            ActiveCorridorDeg = activeCorr;

            // Compute desired bank magnitude |phi| from 3-DOF FNPEG solver + live Phugoid/Thermal/G corridor guard
            float maxBank = Mathf.Clamp(cfg.ReentryMaxBankDeg, 15f, 175f);
            double minCosBank = Math.Cos(maxBank * (Math.PI / 180.0));
            float targetMag;
            if (trj.HasTarget && trj.HasImpact)
            {
                if (trj.HasBankSolver && trj.HasSolvedBank)
                {
                    double solved = trj.SolvedBankDeg;
                    double refTrim = Math.Max(2000.0, body.Radius * 0.004);
                    double trimDeg = Math.Max(-4.0, Math.Min(4.0, (trj.DownrangeErrMeters / refTrim) * 4.0));
                    double rawMag = Math.Max(0.0, Math.Min(maxBank, solved + trimDeg));

                    // Apply live Phugoid (hDot) damping + Thermal/Peak-G corridor guard matching predictor 1:1!
                    double baseCos = Math.Cos(rawMag * (Math.PI / 180.0));
                    double vertSpd = Vector3d.Dot(airVel, up);
                    double effCos = ApplyLiveCorridorGuard(baseCos, minCosBank, airSpd, vertSpd, v.geeForce,
                        LiveHeatNorm, cfg.ReentryMaxG, vOrb, v.dynamicPressurekPa, out bool constrained);
                    IsPathConstrained = constrained;
                    targetMag = Mathf.Clamp((float)(Math.Acos(Math.Max(-1.0, Math.Min(1.0, effCos))) * (180.0 / Math.PI)), 0f, maxBank);
                    UsingFnpegSolver = true;
                }
                else
                {
                    double refRange = Math.Max(10000.0, body.Radius * 0.025);
                    double dr = trj.DownrangeErrMeters;
                    targetMag = dr > 0.0 ? Mathf.Clamp01((float)(dr / refRange)) * maxBank : 0f;
                    UsingFnpegSolver = false;
                }
            }
            else
            {
                targetMag = Mathf.Clamp(cfg.ReentryFixedBankDeg, 0f, maxBank);
                UsingFnpegSolver = false;
            }
            TargetBankMagDeg = targetMag;

            // Check Dynamic Pressure Gate (WaitQ) and TAEM Sky Gate / Cutoff Mach Handoff (with hysteresis latch!)
            bool inAtmo = body.atmosphere && v.altitude < body.atmosphereDepth;
            bool hasAeroGrip = inAtmo && v.dynamicPressurekPa >= MinDynamicPressureKpa;
            double taemDistM = ResolveEffectiveTaemDistMeters(body, cfg, trj);
            double skyGateAltM = ResolveSkyGateAltMeters(body, cfg);
            double taemAcquireDistM = cfg.ReentryVehicleClass == 0
                ? Math.Max(10000.0, Math.Min(32000.0, body.Radius * 0.0050))
                : Math.Max(4000.0, taemDistM * 1.15);
            bool insideTaemZone = trj.HasTarget && surfDistToTargetM <= taemAcquireDistM;
            bool nearSkyGateAlt = skyGateAltM > 100.0 && v.altitude <= skyGateAltM * 1.35 && machF < Math.Max(3.0f, cutMach * 1.5f);
            bool terminalTrigger = hasAeroGrip && (machF <= cutMach || (insideTaemZone && machF < cutMach * 1.55f) || nearSkyGateAlt);
            if (terminalTrigger)
                _taemLatched = true;
            else if (!hasAeroGrip || (machF > cutMach + 1.4f && !insideTaemZone && !nearSkyGateAlt))
                _taemLatched = false;
            bool terminal = hasAeroGrip && _taemLatched;

            float rollRate = Mathf.Clamp(cfg.ReentryRollRateDegSec, 2f, 30f);
            float desiredSignedBank;

            if (!hasAeroGrip)
            {
                Phase = ReentryBankPhase.WaitQ;
                if (hasAzm && Math.Abs(azmDeg) > 1.0)
                    BankSign = azmDeg >= 0.0 ? 1 : -1;
                desiredSignedBank = 0f;
                CommandedBankDeg = MoveBankSafe(CommandedBankDeg, 0f, (float)(rollRate * dt), wrapThrough180: false);
            }
            else if (terminal)
            {
                Phase = ReentryBankPhase.Terminal;
                TaemHandoffReady = true;

                // Route terminal phase to active vehicle-class controller (Spaceplane Sky Gate vs Starship Flip+Landing!)
                ITaemTerminalGuidance activeExt = cfg.ReentryVehicleClass == 1
                    ? StarshipTerminalExtension
                    : TerminalExtension;
                if (activeExt != null && activeExt.TryComputeTerminalAttitude(v, trj, cfg, out noseDir, out dorsalDir))
                {
                    IsTerminalExtensionActive = true;
                    if (activeExt is TaemHacController taem)
                    {
                        CommandedBankDeg = taem.CommandedBankDeg;
                        CommandedAoADeg = taem.CommandedAoADeg;
                        TaemHandoffReady = taem.HandoffReady;
                    }
                    else if (activeExt is StarshipLandingController star)
                    {
                        CommandedBankDeg = 0f;
                        CommandedAoADeg = (float)star.TiltFromUpDeg;
                        TaemHandoffReady = false;
                    }
                    BankedNoseDir = noseDir;
                    BankedDorsalDir = dorsalDir;
                    HasValidCue = true;
                    return true;
                }

                // TAEM Handoff: gently steer azimuth toward target (<= 22 deg safe bank) until pointing right at target,
                // then wings-level so pilot takes over smoothly at optimal standoff distance!
                float alignBank = (hasAzm && Math.Abs(azmDeg) > 2.0)
                    ? Mathf.Clamp((float)(azmDeg * 1.4), -22f, 22f)
                    : 0f;
                desiredSignedBank = alignBank;
                CommandedBankDeg = MoveBankSafe(CommandedBankDeg, desiredSignedBank, (float)(rollRate * 1.35 * dt), wrapThrough180: false);
            }
            else
            {
                float cmdMag = targetMag;
                if (hasAzm)
                {
                    if (cmdMag < 14f)
                    {
                        float crossBank = Mathf.Clamp(Mathf.Abs((float)azmDeg) * 2.5f, 0f, Mathf.Min(35f, maxBank));
                        if (crossBank > cmdMag)
                        {
                            cmdMag = crossBank;
                            BankSign = azmDeg >= 0.0 ? 1 : -1;
                        }
                    }
                    else
                    {
                        bool cooledDown = (nowUT - _lastReversalUT) >= ReversalCooldownSec;
                        bool needReverseLeft  = BankSign > 0 && azmDeg < -activeCorr;
                        bool needReverseRight = BankSign < 0 && azmDeg >  activeCorr;

                        if (cooledDown && (needReverseLeft || needReverseRight))
                        {
                            BankSign = needReverseLeft ? -1 : 1;
                            _lastReversalUT = nowUT;
                        }
                    }
                }

                desiredSignedBank = BankSign * cmdMag;
                bool deepLiftDown = cmdMag > 92f && Mathf.Abs(CommandedBankDeg) > 92f;
                CommandedBankDeg = MoveBankSafe(CommandedBankDeg, desiredSignedBank, (float)(rollRate * dt), deepLiftDown);

                float errToTarget = Mathf.Abs(ShortestAngleDiffDeg(CommandedBankDeg, desiredSignedBank));
                bool crossingSign = (CommandedBankDeg * BankSign) < 0f || Mathf.Abs(CommandedBankDeg) < 10f;
                if (errToTarget > 12f && crossingSign && cmdMag >= 14f)
                    Phase = ReentryBankPhase.Reversing;
                else
                    Phase = BankSign >= 0 ? ReentryBankPhase.HoldRight : ReentryBankPhase.HoldLeft;
            }

            // Construct exact stability-axis (nose, dorsal) around air-relative velocity -> 0.0 deg sideslip!
            double vesselBankRad = (CommandedBankDeg + (effInvert ? 180.0 : 0.0)) * (Math.PI / 180.0);
            Vector3d bUp = velUp * Math.Cos(vesselBankRad) + velRight * Math.Sin(vesselBankRad);
            Vector3d nVec = (velNorm * Math.Cos(aoa) + bUp * Math.Sin(aoa)).normalized;
            Vector3d dVec = ((-velNorm * Math.Sin(aoa) + bUp * Math.Cos(aoa)) * retroFlip).normalized;

            noseDir = new Vector3((float)nVec.x, (float)nVec.y, (float)nVec.z);
            dorsalDir = new Vector3((float)dVec.x, (float)dVec.y, (float)dVec.z);

            // For capsules (class 2) in terminal phase, blend gently into direct CorrectedDir as wings level
            if (Phase == ReentryBankPhase.Terminal && cfg.ReentryVehicleClass == 2 &&
                trj.HasTarget && trj.HasImpact && trj.CorrectedDir.sqrMagnitude > 0.01f)
            {
                float blend = Mathf.Clamp01(1f - Mathf.Abs(CommandedBankDeg) / 25f);
                if (blend > 0.01f)
                {
                    noseDir = Vector3.Slerp(noseDir, trj.CorrectedDir.normalized, blend).normalized;
                    Vector3 flatD = Vector3.ProjectOnPlane((Vector3)up, noseDir);
                    if (flatD.sqrMagnitude > 1e-4f)
                        dorsalDir = Vector3.Slerp(dorsalDir, flatD.normalized, blend).normalized;
                }
            }

            BankedNoseDir = noseDir;
            BankedDorsalDir = dorsalDir;
            HasValidCue = true;
            return true;
        }

        private static double ApplyLiveCorridorGuard(
            double baseCos, double minCosBank, double airSpd, double vertSpd,
            double aeroG, double heatNorm, double maxGLimit, double vOrb, double qKpa,
            out bool constrained)
        {
            constrained = false;
            double effCos = baseCos;

            if (qKpa >= 0.15 && airSpd > vOrb * 0.28)
            {
                double vScale = Math.Max(100.0, vOrb * 0.032);
                if (vertSpd > 12.0)
                    effCos -= Math.Min(0.32, ((vertSpd - 12.0) / vScale) * 0.45);
                else if (vertSpd < -150.0)
                    effCos += Math.Min(0.28, ((-vertSpd - 150.0) / vScale) * 0.35);
            }

            double gLim = Math.Max(1.8, maxGLimit);
            double gRatio = aeroG / gLim;
            double pressure = 0.0;
            if (gRatio > 0.78) pressure = Math.Max(pressure, (gRatio - 0.78) / 0.22);
            if (heatNorm > 0.80) pressure = Math.Max(pressure, (heatNorm - 0.80) / 0.20);

            if (pressure > 0.0 && vertSpd < 25.0)
            {
                effCos = effCos + (1.0 - effCos) * Math.Min(1.0, pressure * 0.90);
                constrained = true;
            }
            return Math.Max(minCosBank, Math.Min(1.0, effCos));
        }

        private static float MoveBankSafe(float currentDeg, float targetDeg, float maxStepDeg, bool wrapThrough180)
        {
            float delta = wrapThrough180
                ? ShortestAngleDiffDeg(currentDeg, targetDeg)
                : (targetDeg - currentDeg);

            float next = Math.Abs(delta) <= maxStepDeg ? targetDeg : (currentDeg + Math.Sign(delta) * maxStepDeg);
            while (next > 180f) next -= 360f;
            while (next < -180f) next += 360f;
            return next;
        }

        private static float ShortestAngleDiffDeg(float fromDeg, float toDeg)
        {
            float d = (toDeg - fromDeg) % 360f;
            if (d > 180f) d -= 360f;
            if (d < -180f) d += 360f;
            return d;
        }
    }
}
