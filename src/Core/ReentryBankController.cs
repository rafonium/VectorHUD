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
    /// High-performance, zero-allocation Stability-Axis Bank-Angle & Roll Reversal (S-Turn) guidance controller:
    /// - Holds exact 4-band DESCENT Angle of Attack with ZERO sideslip (rotates nose+dorsal around air-relative velocity).
    /// - Consumes VectorTrajectories' background FNPEG-lite solved bank magnitude when available, or smoothly falls back
    ///   to body-radius-scaled proportional downrange modulation for legacy Trajectories 2.4.
    /// - Enforces hysteresis crossrange/azimuth corridor + reversal cooldown + shortest safe roll path (over-the-top
    ///   through 0 deg for lift-up vehicles, under-the-bottom through 180 deg for deep lift-down capsules).
    /// - Includes dynamic-pressure gate (WaitQ), terminal Mach/distance wings-level handoff, and manual FLIP trigger.
    /// </summary>
    public sealed class ReentryBankController
    {
        public ReentryBankPhase Phase { get; private set; } = ReentryBankPhase.Idle;
        public float CurrentVesselBankDeg { get; private set; }
        public float CommandedBankDeg { get; private set; }
        public float TargetBankMagDeg { get; private set; }
        public int BankSign { get; private set; } = 1; // +1 = Right bank, -1 = Left bank
        public float AzimuthErrDeg { get; private set; } // + = target RIGHT of track, - = target LEFT
        public float ActiveCorridorDeg { get; private set; } = 8f;
        public bool UsingFnpegSolver { get; private set; }
        public float DownrangeErrKm { get; private set; }
        public float CrossrangeErrKm { get; private set; }
        public bool HasValidCue { get; private set; }
        public Vector3 BankedNoseDir { get; private set; }
        public Vector3 BankedDorsalDir { get; private set; }

        private double _lastUpdateUT = -1.0;
        private double _lastReversalUT = -1e9;
        private bool _hasRefTrack;
        private int _refTrackBodyIdx = -1;
        private Vector3d _refTrackBodyLocal;
        private bool _initializedFromVessel;

        private const double MinDynamicPressureKpa = 0.12;
        private const double ReversalCooldownSec = 12.0;

        public void Reset()
        {
            Phase = ReentryBankPhase.Idle;
            _lastUpdateUT = -1.0;
            _hasRefTrack = false;
            _refTrackBodyIdx = -1;
            _initializedFromVessel = false;
            HasValidCue = false;
        }

        public void RequestManualFlip()
        {
            BankSign = BankSign >= 0 ? -1 : 1;
            _lastReversalUT = Planetarium.GetUniversalTime();
            if (Phase == ReentryBankPhase.HoldLeft || Phase == ReentryBankPhase.HoldRight)
                Phase = ReentryBankPhase.Reversing;
        }

        /// <summary>
        /// Evaluates bank magnitude, roll reversal corridor state, and stability-axis (nose, dorsal) attitude vectors.
        /// Call at ~8-10 Hz; performs pure scalar/vector math with 0 B GC allocation.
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

            if (v == null || v.mainBody == null || trj == null || !trj.IsInstalled || cfg == null || v.LandedOrSplashed)
            {
                Phase = ReentryBankPhase.Idle;
                return false;
            }

            CelestialBody body = v.mainBody;
            Vector3d vPos = v.GetWorldPos3D() - body.position;
            Vector3d airVel = v.obt_velocity - body.getRFrmVel(body.position + vPos);
            double airSpdSq = airVel.sqrMagnitude;
            if (airSpdSq < 1.0)
            {
                Phase = ReentryBankPhase.Idle;
                return false;
            }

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
            Vector3d velNorm = airVel / Math.Sqrt(airSpdSq);
            Vector3d velLeft = Vector3d.Cross(velNorm, up);
            if (velLeft.sqrMagnitude < 1e-10)
            {
                Phase = ReentryBankPhase.Idle;
                return false;
            }
            velLeft.Normalize();
            Vector3d velRight = -velLeft;
            Vector3d velUp = Vector3d.Cross(velLeft, velNorm).normalized;

            // Exact 4-band DESCENT profile AoA (preserved strictly with beta = 0!)
            if (!trj.TryEvaluateProfileAoA(v, out double aoa))
                aoa = trj.IsProgradeEntry ? 0.0 : Math.PI;
            double retroFlip = Math.Cos(aoa) >= 0.0 ? 1.0 : -1.0;

            // Measure live vessel stability-axis bank angle around airVel
            Transform rt = v.ReferenceTransform;
            Vector3d curDorsal = rt != null ? (Vector3d)(-rt.forward) : velUp;
            Vector3d dPerp = curDorsal - velNorm * Vector3d.Dot(curDorsal, velNorm);
            if (dPerp.sqrMagnitude > 1e-6)
            {
                dPerp.Normalize();
                Vector3d dEff = dPerp * (retroFlip * (cfg.ReentryInvertLift ? -1.0 : 1.0));
                CurrentVesselBankDeg = (float)(Math.Atan2(Vector3d.Dot(dEff, velRight), Vector3d.Dot(dEff, velUp)) * (180.0 / Math.PI));
            }

            if (!_initializedFromVessel)
            {
                CommandedBankDeg = Mathf.Clamp(CurrentVesselBankDeg, -175f, 175f);
                if (Mathf.Abs(CurrentVesselBankDeg) > 10f)
                    BankSign = CurrentVesselBankDeg >= 0f ? 1 : -1;
                _initializedFromVessel = true;
            }

            // Downrange / crossrange telemetry from solver
            DownrangeErrKm = (float)(trj.DownrangeErrMeters * 0.001);
            CrossrangeErrKm = (float)(trj.CrossrangeErrMeters * 0.001);

            // Compute signed azimuth error (+ = target RIGHT of ground track, - = target LEFT)
            Vector3d hVel = airVel - up * Vector3d.Dot(airVel, up);
            double azmDeg = 0.0;
            bool hasAzm = false;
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
                        Vector3d toTgt = tgtRel - vPos;
                        Vector3d hTgt = toTgt - up * Vector3d.Dot(toTgt, up);
                        if (hTgt.sqrMagnitude > 1.0)
                        {
                            azmDeg = Math.Atan2(Vector3d.Dot(hTgt, hRight), Vector3d.Dot(hTgt, hFwd)) * (180.0 / Math.PI);
                            hasAzm = true;
                        }
                        _hasRefTrack = false;
                    }
                    else
                    {
                        // Fixed-bank S-turn without target: hold entry ground-track heading symmetrically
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

            // Adaptive corridor narrowing: full width at Mach >= 12, narrows gently toward CutoffMach
            float baseCorr = Mathf.Clamp(cfg.ReentryCorridorDeg, 1f, 25f);
            float machF = (float)v.mach;
            float cutMach = Mathf.Clamp(cfg.ReentryCutoffMach, 0.3f, 6.0f);
            float machFrac = Mathf.Clamp01((machF - cutMach) / Mathf.Max(1f, 12f - cutMach));
            float activeCorr = Mathf.Lerp(Mathf.Max(1.5f, baseCorr * 0.45f), baseCorr, machFrac);
            ActiveCorridorDeg = activeCorr;

            // Compute desired bank magnitude |phi| from FNPEG-lite solver or proportional fallback
            float maxBank = Mathf.Clamp(cfg.ReentryMaxBankDeg, 15f, 175f);
            float targetMag;
            if (trj.HasTarget && trj.HasImpact)
            {
                if (trj.HasBankSolver && trj.HasSolvedBank)
                {
                    // Layer 2 FNPEG-lite bank magnitude + tiny residual trim
                    double solved = trj.SolvedBankDeg;
                    double refTrim = Math.Max(2000.0, body.Radius * 0.004);
                    double trimDeg = Math.Max(-4.0, Math.Min(4.0, (trj.DownrangeErrMeters / refTrim) * 4.0));
                    targetMag = Mathf.Clamp((float)(solved + trimDeg), 0f, maxBank);
                    UsingFnpegSolver = true;
                }
                else
                {
                    // Layer 1 universal fallback (legacy Trajectories 2.4): body-scaled downrange law
                    double refRange = Math.Max(10000.0, body.Radius * 0.025);
                    double dr = trj.DownrangeErrMeters;
                    targetMag = dr > 0.0
                        ? Mathf.Clamp01((float)(dr / refRange)) * maxBank
                        : 0f;
                    UsingFnpegSolver = false;
                }
            }
            else
            {
                targetMag = Mathf.Clamp(cfg.ReentryFixedBankDeg, 0f, maxBank);
                UsingFnpegSolver = false;
            }
            TargetBankMagDeg = targetMag;

            // Check Dynamic Pressure Gate (WaitQ) and Terminal Cutoff (TAEM handoff)
            bool inAtmo = body.atmosphere && v.altitude < body.atmosphereDepth;
            bool hasAeroGrip = inAtmo && v.dynamicPressurekPa >= MinDynamicPressureKpa;
            bool nearTarget = trj.HasTarget && trj.HasImpact && trj.TargetDistMeters < 4000.0;
            bool terminal = hasAeroGrip && (machF < cutMach || nearTarget);

            float rollRate = Mathf.Clamp(cfg.ReentryRollRateDegSec, 2f, 30f);
            float desiredSignedBank;

            if (!hasAeroGrip)
            {
                // Vacuum / ultra-thin upper atmo: hold wings-level (0 deg) to save RCS, pre-align BankSign toward target
                Phase = ReentryBankPhase.WaitQ;
                if (hasAzm && Math.Abs(azmDeg) > 1.0)
                    BankSign = azmDeg >= 0.0 ? 1 : -1;
                desiredSignedBank = 0f;
                CommandedBankDeg = MoveBankSafe(CommandedBankDeg, 0f, (float)(rollRate * dt), wrapThrough180: false);
            }
            else if (terminal)
            {
                // Terminal cutoff: smoothly level wings for clean TAEM / landing approach
                Phase = ReentryBankPhase.Terminal;
                desiredSignedBank = 0f;
                CommandedBankDeg = MoveBankSafe(CommandedBankDeg, 0f, (float)(rollRate * 1.5 * dt), wrapThrough180: false);
            }
            else
            {
                // Active S-Turn / Roll Reversal Corridor Logic
                float cmdMag = targetMag;

                if (hasAzm)
                {
                    if (cmdMag < 14f)
                    {
                        // Near zero downrange error (low bank): steer gently directly toward target azimuth without flipping
                        float crossBank = Mathf.Clamp(Mathf.Abs((float)azmDeg) * 2.5f, 0f, Mathf.Min(35f, maxBank));
                        if (crossBank > cmdMag)
                        {
                            cmdMag = crossBank;
                            BankSign = azmDeg >= 0.0 ? 1 : -1;
                        }
                    }
                    else
                    {
                        // Hysteresis roll reversal trigger: reverse ONLY when target is outside corridor
                        // opposite our current turn direction AND cooldown has elapsed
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
            double vesselBankRad = (CommandedBankDeg + (cfg.ReentryInvertLift ? 180.0 : 0.0)) * (Math.PI / 180.0);
            Vector3d bUp = velUp * Math.Cos(vesselBankRad) + velRight * Math.Sin(vesselBankRad);
            Vector3d nVec = (velNorm * Math.Cos(aoa) + bUp * Math.Sin(aoa)).normalized;
            Vector3d dVec = ((-velNorm * Math.Sin(aoa) + bUp * Math.Cos(aoa)) * retroFlip).normalized;

            noseDir = new Vector3((float)nVec.x, (float)nVec.y, (float)nVec.z);
            dorsalDir = new Vector3((float)dVec.x, (float)dVec.y, (float)dVec.z);

            // In Terminal phase with target, smoothly blend into direct CorrectedDir as wings approach level
            if (Phase == ReentryBankPhase.Terminal && trj.HasTarget && trj.HasImpact && trj.CorrectedDir.sqrMagnitude > 0.01f)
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

        private static float MoveBankSafe(float currentDeg, float targetDeg, float maxStepDeg, bool wrapThrough180)
        {
            float delta = wrapThrough180
                ? ShortestAngleDiffDeg(currentDeg, targetDeg)
                : (targetDeg - currentDeg); // Force over-the-top through 0 deg (lift-up safe path!)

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
