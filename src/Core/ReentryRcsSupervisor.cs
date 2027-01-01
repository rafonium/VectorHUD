using System;

namespace VectorHUD
{
    public enum RcsSupervisorStatus
    {
        Idle = 0,
        Monitoring = 1,      // RCS ON: watching for proven aero hold to enter fuel-saving Standby
        StandbyOff = 2,      // RCS OFF (fuel-saving standby): actively guarding against LOC/reversals
        AssistOn = 3,        // RCS AUTO-ON: recovering departure or assisting bank reversal, will return to Standby once calm
        LockedOnUnstable = 4,// RCS LOCKED ON: vessel repeatedly failed aero hold -> stay ON until subsonic
        PilotOverride = 5    // Pilot manually forced RCS ON -> auto-off paused
    }

    public enum RcsSupervisorAction
    {
        None = 0,
        TurnOff = 1,
        TurnOn = 2
    }

    /// <summary>
    /// Snapshot of vessel aerodynamic, attitude-tracking, and control-saturation telemetry for one frame (0 B GC struct).
    /// </summary>
    public struct RcsSupervisorInput
    {
        public float Dt;
        public int VehicleClass;           // 0 = Spaceplane, 1 = Starship, 2 = Capsule
        public bool RcsCurrentlyOn;
        public bool HasAeroCtrlSurfaces;
        public bool HasRcsModules;
        public bool InTaemPhase;
        public bool StarshipNeedsRcs;      // Flip prep / flip / powered landing
        public double DynamicPressureKPa;
        public double Mach;
        public float AoADeg;               // Absolute angle of attack (deg)
        public float SideslipDeg;          // Absolute aerodynamic sideslip beta (deg)
        public float OmegaDegPerSec;       // Angular rate magnitude (deg/s)
        public float MaxControlDeflection; // max(|pitch|, |yaw|, |roll|) in [0..1]
        public bool HasCommandedAttitude;
        public float NoseErrorDeg;         // Angle between vessel nose and commanded nose
        public float RollErrorDeg;         // Angle between vessel dorsal and commanded dorsal
        public bool LockRoll;
        public bool BankReversing;         // True during active S-Turn roll reversal
        public float BankErrorDeg;         // |CommandedBankDeg - CurrentVesselBankDeg|
    }

    /// <summary>
    /// Adaptive On-Demand Reentry RCS Supervisor (Fuel-Efficient + Closed-Loop Anti-LOC).
    ///
    /// Core philosophy: "Only burn RCS when aero surfaces genuinely need help."
    /// 1. Fuel-Saving Standby (RCS OFF): As soon as aero surfaces hold tight tracking with margin
    ///    (low error, low sideslip, non-saturated control surfaces, not reversing bank), turns RCS OFF
    ///    into Armed Standby — even during hypersonic glide — eliminating continuous SAS/SmartASS micro-pulse waste.
    /// 2. Ultra-Fast Post-Cutoff Watch (first 5 s after Standby OFF): Tight early-departure guard catches
    ///    weak-aero craft (e.g. ~60 km high-AoA rudder shadowing) in ~0.20 s BEFORE any spin begins,
    ///    snaps RCS ON, and adaptively raises this vessel's learned minimum safe dynamic pressure floor (x1.50)
    ///    so it never buzzes ON/OFF at the same altitude.
    /// 3. Always-Awake Closed-Loop Recovery & Reversal Assist: Wakes RCS briefly for bank reversals,
    ///    transonic yaw/pitch wobbles, control saturation, or thin-air skip bounces — then returns to Standby OFF
    ///    as soon as aero surfaces stabilize again!
    /// 4. Anti-Chatter Safety Lock & Pilot Respect: After 3 quick aero-hold failures, locks RCS ON until
    ///    calm subsonic flight (Mach < 1.2). If the pilot manually forces RCS ON, auto-off pauses completely.
    /// </summary>
    public sealed class ReentryRcsSupervisor
    {
        // Base dynamic-pressure floors (adaptive floor ratchets up automatically if a vessel fails post-cutoff check)
        private const double BaseHypersonicMinQKPa = 3.0;  // Mach > 5.0
        private const double BaseSupersonicMinQKPa = 2.2;  // Mach <= 5.0
        private const double BaseTaemMinQKPa = 1.5;        // TAEM / Sky Gate
        private const double MaxLearnedFloorQKPa = 14.0;
        private const double LearnedFloorMultiplier = 1.50;

        // Post-cutoff watch: immediate proof that aero truly holds WITHOUT RCS!
        private const float PostCutoffWatchSec = 5.0f;
        private const float PostCutoffNoseErrDeg = 9.0f;
        private const float PostCutoffSideslipDeg = 5.0f;
        private const float PostCutoffOmegaDegS = 12.0f;
        private const float PostCutoffDebounceSec = 0.20f;

        // Steady Standby-OFF Loss-of-Control (LOC) guard thresholds
        private const float SevereNoseErrDeg = 14.0f;
        private const float SevereOmegaDegS = 18.0f;
        private const float SevereSideslipDeg = 8.5f;
        private const float SevereStarshipRollDeg = 26.0f;
        private const float SevereDebounceSec = 0.20f;

        private const float SatCtrlThreshold = 0.76f;
        private const float SatNoseErrDeg = 7.5f;
        private const float SatRollErrDeg = 15.0f;
        private const float SatSideslipDeg = 5.0f;
        private const float SatDebounceSec = 0.55f;

        // Temporary Bank-Reversal burst assist (does NOT ratchet learned floor!)
        private const float ReversalRollErrDeg = 20.0f;
        private const float ReversalCtrlThreshold = 0.68f;
        private const float ReversalDebounceSec = 0.30f;

        private const double ThinAirBaseQKPa = 1.4;
        private const float ThinAirDebounceSec = 0.40f;

        // Backoff / anti-chatter constants
        private const float QuickFailCooldownSec = 6.0f;
        private const float AssistCooldownSec = 2.0f;
        private const float ManualOffGraceSec = 8.0f;
        private const int MaxQuickFailuresBeforeLock = 3;

        public RcsSupervisorStatus Status { get; private set; } = RcsSupervisorStatus.Idle;
        public int QuickFailureCount { get; private set; }
        public int AssistBurstCount { get; private set; }
        public double LearnedHypersonicMinQKPa { get; private set; } = BaseHypersonicMinQKPa;
        public double LearnedLowMachMinQKPa { get; private set; } = BaseSupersonicMinQKPa;
        public string LastEventMessage { get; private set; } = string.Empty;

        private bool _initialized;
        private bool _lastKnownRcsOn;
        private bool _disabledBySupervisor;
        private bool _enabledBySupervisor;
        private bool _pilotForcedRcsOn;

        private float _timeSinceAutoOff;
        private float _aeroSolidSec;
        private float _severeLocSec;
        private float _postCutoffFailSec;
        private float _satLocSec;
        private float _reversalAssistSec;
        private float _thinAirSec;
        private float _cooldownSec;
        private float _manualOffGraceSec;

        public void Reset()
        {
            Status = RcsSupervisorStatus.Idle;
            QuickFailureCount = 0;
            AssistBurstCount = 0;
            LearnedHypersonicMinQKPa = BaseHypersonicMinQKPa;
            LearnedLowMachMinQKPa = BaseSupersonicMinQKPa;
            LastEventMessage = string.Empty;
            _initialized = false;
            _lastKnownRcsOn = false;
            _disabledBySupervisor = false;
            _enabledBySupervisor = false;
            _pilotForcedRcsOn = false;
            _timeSinceAutoOff = 999f;
            _aeroSolidSec = 0f;
            _severeLocSec = 0f;
            _postCutoffFailSec = 0f;
            _satLocSec = 0f;
            _reversalAssistSec = 0f;
            _thinAirSec = 0f;
            _cooldownSec = 0f;
            _manualOffGraceSec = 0f;
        }

        /// <summary>
        /// Evaluates one frame of reentry telemetry and decides whether RCS should enter fuel-saving Standby (OFF)
        /// or snap ON for departure recovery / bank-reversal assist. Pure, deterministic, 0 B GC.
        /// </summary>
        public RcsSupervisorAction Evaluate(in RcsSupervisorInput inp, out string bannerMessage)
        {
            bannerMessage = null;

            if (inp.Dt <= 1e-5f) return RcsSupervisorAction.None;

            // Capsules rely on RCS for bank authority throughout reentry -> never auto-disable.
            if (inp.VehicleClass == 2)
            {
                Status = RcsSupervisorStatus.Idle;
                _aeroSolidSec = 0f;
                return RcsSupervisorAction.None;
            }

            if (!_initialized)
            {
                _initialized = true;
                _lastKnownRcsOn = inp.RcsCurrentlyOn;
            }

            // Detect manual pilot toggle (RCS flipped since last frame without a supervisor command)
            if (inp.RcsCurrentlyOn != _lastKnownRcsOn)
            {
                if (inp.RcsCurrentlyOn && _disabledBySupervisor && !inp.StarshipNeedsRcs)
                {
                    // Pilot manually forced RCS ON while in Standby -> strictly respect pilot override!
                    _pilotForcedRcsOn = true;
                    _disabledBySupervisor = false;
                    _enabledBySupervisor = false;
                    _aeroSolidSec = 0f;
                    Status = RcsSupervisorStatus.PilotOverride;
                    bannerMessage = "PILOT RCS ON — AUTO-STANDBY PAUSED";
                    LastEventMessage = bannerMessage;
                }
                else if (!inp.RcsCurrentlyOn && _enabledBySupervisor)
                {
                    // Pilot manually switched RCS OFF after auto-assist -> short grace unless catastrophic spin
                    _enabledBySupervisor = false;
                    _manualOffGraceSec = ManualOffGraceSec;
                }
                _lastKnownRcsOn = inp.RcsCurrentlyOn;
            }

            if (_cooldownSec > 0f) _cooldownSec = Math.Max(0f, _cooldownSec - inp.Dt);
            if (_manualOffGraceSec > 0f) _manualOffGraceSec = Math.Max(0f, _manualOffGraceSec - inp.Dt);

            // Space / exoatmospheric skip: restore RCS if supervisor had turned it off, clear timers
            if (inp.DynamicPressureKPa < 0.08)
            {
                ClearOffTimers();
                _aeroSolidSec = 0f;
                if (_disabledBySupervisor && !inp.RcsCurrentlyOn && inp.HasRcsModules)
                {
                    _disabledBySupervisor = false;
                    _enabledBySupervisor = true;
                    _lastKnownRcsOn = true;
                    Status = RcsSupervisorStatus.Monitoring;
                    bannerMessage = "THIN AIR — RCS AUTO-ON";
                    LastEventMessage = bannerMessage;
                    return RcsSupervisorAction.TurnOn;
                }
                Status = _pilotForcedRcsOn ? RcsSupervisorStatus.PilotOverride : RcsSupervisorStatus.Monitoring;
                return RcsSupervisorAction.None;
            }

            // Starship landing flip / powered descent owns RCS directly -> never interfere or disable
            if (inp.StarshipNeedsRcs)
            {
                ClearOffTimers();
                _aeroSolidSec = 0f;
                _disabledBySupervisor = false;
                _lastKnownRcsOn = inp.RcsCurrentlyOn;
                Status = RcsSupervisorStatus.Monitoring;
                return RcsSupervisorAction.None;
            }

            // =========================================================================
            // BRANCH A: RCS IS OFF -> ARMED STANDBY GUARD (INSTANT ON-DEMAND WAKE-UP!)
            // =========================================================================
            if (!inp.RcsCurrentlyOn)
            {
                _aeroSolidSec = 0f;
                if (_disabledBySupervisor) _timeSinceAutoOff += inp.Dt;

                if (!inp.HasRcsModules)
                    return RcsSupervisorAction.None;

                bool isSpaceplane = inp.VehicleClass == 0;
                bool isStarship = inp.VehicleClass == 1;
                bool inPostCutoffWatch = _disabledBySupervisor && _timeSinceAutoOff <= PostCutoffWatchSec;

                // 1. Ultra-sensitive early drift watch during first 5 s after Standby OFF!
                //    Catches weak-aero craft (e.g. 60 km hypersonic rudder shadow) BEFORE control is lost!
                bool postCutoffDrift = inPostCutoffWatch &&
                    ((inp.HasCommandedAttitude && inp.NoseErrorDeg >= PostCutoffNoseErrDeg)
                     || inp.OmegaDegPerSec >= PostCutoffOmegaDegS
                     || (isSpaceplane && inp.SideslipDeg >= PostCutoffSideslipDeg)
                     || (inp.MaxControlDeflection >= SatCtrlThreshold &&
                         ((inp.HasCommandedAttitude && inp.NoseErrorDeg >= 6.0f) ||
                          (inp.HasCommandedAttitude && inp.LockRoll && inp.RollErrorDeg >= 12.0f) ||
                          (isSpaceplane && inp.SideslipDeg >= 3.5f))));
                if (postCutoffDrift) _postCutoffFailSec += inp.Dt;
                else _postCutoffFailSec = Math.Max(0f, _postCutoffFailSec - inp.Dt * 2.5f);

                // 2. Always-awake severe attitude departure / spin / sideslip guard
                bool severeNow = (inp.HasCommandedAttitude && inp.NoseErrorDeg >= SevereNoseErrDeg)
                                 || inp.OmegaDegPerSec >= SevereOmegaDegS
                                 || (isSpaceplane && inp.DynamicPressureKPa >= 0.25 && inp.SideslipDeg >= SevereSideslipDeg)
                                 || (isStarship && inp.DynamicPressureKPa >= 0.25 && inp.HasCommandedAttitude && inp.RollErrorDeg >= SevereStarshipRollDeg);

                bool catastrophicNow = (inp.HasCommandedAttitude && inp.NoseErrorDeg >= 30.0f)
                                       || inp.OmegaDegPerSec >= 32.0f
                                       || (isSpaceplane && inp.DynamicPressureKPa >= 0.25 && inp.SideslipDeg >= 16.0f);

                if (severeNow) _severeLocSec += inp.Dt;
                else _severeLocSec = Math.Max(0f, _severeLocSec - inp.Dt * 2.5f);

                // 3. Sustained control-surface saturation while attitude or sideslip drifts
                bool driftNow = (inp.HasCommandedAttitude && inp.NoseErrorDeg >= SatNoseErrDeg)
                                || (inp.HasCommandedAttitude && inp.LockRoll && inp.RollErrorDeg >= SatRollErrDeg)
                                || (isSpaceplane && inp.DynamicPressureKPa >= 0.25 && inp.SideslipDeg >= SatSideslipDeg);
                bool satLocNow = inp.MaxControlDeflection >= SatCtrlThreshold && driftNow;
                if (satLocNow) _satLocSec += inp.Dt;
                else _satLocSec = Math.Max(0f, _satLocSec - inp.Dt * 1.8f);

                // 4. Temporary Bank-Reversal burst assist (wakes RCS for ~4-6 s, then returns to Standby!)
                bool revAssistNow = _disabledBySupervisor && inp.BankReversing &&
                                    ((inp.RollErrorDeg >= ReversalRollErrDeg && inp.MaxControlDeflection >= ReversalCtrlThreshold) ||
                                     (inp.RollErrorDeg >= 25.0f && inp.DynamicPressureKPa < 5.0));
                if (revAssistNow) _reversalAssistSec += inp.Dt;
                else _reversalAssistSec = Math.Max(0f, _reversalAssistSec - inp.Dt * 2.0f);

                // 5. Thin-air skip-glide bounce (dynamic pressure dropped below regime's safe floor)
                double regimeFloor = inp.Mach > 5.0 ? LearnedHypersonicMinQKPa : LearnedLowMachMinQKPa;
                double minKeepQ = Math.Max(ThinAirBaseQKPa, regimeFloor * 0.65);
                bool thinAirNow = _disabledBySupervisor && inp.DynamicPressureKPa < minKeepQ;
                if (thinAirNow) _thinAirSec += inp.Dt;
                else _thinAirSec = Math.Max(0f, _thinAirSec - inp.Dt * 1.8f);

                string recoveryReason = null;
                bool isQuickAeroHoldFailure = false;
                bool isTemporaryAssist = false;

                if (_postCutoffFailSec >= PostCutoffDebounceSec && _manualOffGraceSec <= 0f)
                {
                    recoveryReason = (isSpaceplane && inp.SideslipDeg >= PostCutoffSideslipDeg)
                        ? "WEAK AERO YAW — RCS AUTO-ON"
                        : "WEAK AERO HOLD — RCS AUTO-ON";
                    isQuickAeroHoldFailure = true;
                }
                else if (_severeLocSec >= SevereDebounceSec && (_manualOffGraceSec <= 0f || catastrophicNow))
                {
                    recoveryReason = (isSpaceplane && inp.SideslipDeg >= SevereSideslipDeg)
                        ? "YAW/SIDESLIP DEPARTURE — RCS AUTO-ON"
                        : "ATTITUDE LOSS — RCS AUTO-ON";
                    isQuickAeroHoldFailure = inPostCutoffWatch;
                    isTemporaryAssist = !inPostCutoffWatch;
                }
                else if (_manualOffGraceSec <= 0f)
                {
                    if (_satLocSec >= SatDebounceSec)
                    {
                        recoveryReason = "AERO SATURATED — RCS AUTO-ON";
                        isQuickAeroHoldFailure = inPostCutoffWatch;
                        isTemporaryAssist = !inPostCutoffWatch;
                    }
                    else if (_reversalAssistSec >= ReversalDebounceSec)
                    {
                        recoveryReason = "BANK REVERSAL — RCS ASSIST";
                        isTemporaryAssist = true;
                    }
                    else if (_thinAirSec >= ThinAirDebounceSec)
                    {
                        recoveryReason = "THIN AIR — RCS AUTO-ON";
                        isTemporaryAssist = true;
                    }
                }

                if (recoveryReason != null)
                {
                    _disabledBySupervisor = false;
                    _enabledBySupervisor = true;
                    _lastKnownRcsOn = true;
                    ClearOffTimers();
                    AssistBurstCount++;

                    if (isQuickAeroHoldFailure)
                    {
                        // Aero proved too weak at this dynamic pressure -> adaptively raise this Mach regime's safe q floor!
                        QuickFailureCount++;
                        if (inp.Mach > 5.0)
                        {
                            double raised = Math.Max(LearnedHypersonicMinQKPa * LearnedFloorMultiplier,
                                                     inp.DynamicPressureKPa * LearnedFloorMultiplier);
                            LearnedHypersonicMinQKPa = Math.Min(MaxLearnedFloorQKPa, raised);
                        }
                        else
                        {
                            double raised = Math.Max(LearnedLowMachMinQKPa * LearnedFloorMultiplier,
                                                     inp.DynamicPressureKPa * LearnedFloorMultiplier);
                            LearnedLowMachMinQKPa = Math.Min(MaxLearnedFloorQKPa, raised);
                        }
                        _cooldownSec = QuickFailCooldownSec;

                        if (QuickFailureCount >= MaxQuickFailuresBeforeLock)
                        {
                            Status = RcsSupervisorStatus.LockedOnUnstable;
                            bannerMessage = "UNSTABLE AERO — RCS HELD UNTIL SUBSONIC";
                        }
                        else
                        {
                            Status = RcsSupervisorStatus.AssistOn;
                            bannerMessage = recoveryReason;
                        }
                    }
                    else
                    {
                        // Transient disturbance or bank reversal -> recover quickly, then return to Standby OFF to save fuel!
                        _cooldownSec = isTemporaryAssist ? AssistCooldownSec : QuickFailCooldownSec;
                        Status = RcsSupervisorStatus.AssistOn;
                        bannerMessage = recoveryReason;
                    }

                    LastEventMessage = bannerMessage;
                    return RcsSupervisorAction.TurnOn;
                }

                if (_disabledBySupervisor) Status = RcsSupervisorStatus.StandbyOff;
                return RcsSupervisorAction.None;
            }

            // =========================================================================
            // BRANCH B: RCS IS ON -> ENTER FUEL-SAVING STANDBY AS SOON AS AERO HOLDS!
            // =========================================================================
            ClearOffTimers();

            if (_pilotForcedRcsOn)
            {
                Status = RcsSupervisorStatus.PilotOverride;
                _aeroSolidSec = 0f;
                return RcsSupervisorAction.None;
            }

            // If craft repeatedly failed aero hold, stay locked ON until calm subsonic flight (Mach < 1.2)
            bool unstableLock = QuickFailureCount >= MaxQuickFailuresBeforeLock && inp.Mach >= 1.2;
            if (unstableLock)
            {
                Status = RcsSupervisorStatus.LockedOnUnstable;
                _aeroSolidSec = 0f;
                return RcsSupervisorAction.None;
            }

            if (!inp.HasAeroCtrlSurfaces || _cooldownSec > 0f)
            {
                Status = _enabledBySupervisor ? RcsSupervisorStatus.AssistOn : RcsSupervisorStatus.Monitoring;
                _aeroSolidSec = 0f;
                return RcsSupervisorAction.None;
            }

            bool aeroSolid = IsAeroHoldCalm(in inp, out float holdRequiredSec);
            if (aeroSolid)
            {
                _aeroSolidSec += inp.Dt;
                if (_aeroSolidSec >= holdRequiredSec)
                {
                    _aeroSolidSec = 0f;
                    _disabledBySupervisor = true;
                    _enabledBySupervisor = false;
                    _lastKnownRcsOn = false;
                    _timeSinceAutoOff = 0f;
                    Status = RcsSupervisorStatus.StandbyOff;
                    bannerMessage = "AERO HOLD — RCS STANDBY (FUEL SAVE)";
                    LastEventMessage = bannerMessage;
                    return RcsSupervisorAction.TurnOff;
                }
            }
            else
            {
                _aeroSolidSec = Math.Max(0f, _aeroSolidSec - inp.Dt * 1.5f);
            }

            Status = _enabledBySupervisor ? RcsSupervisorStatus.AssistOn : RcsSupervisorStatus.Monitoring;
            return RcsSupervisorAction.None;
        }

        private void ClearOffTimers()
        {
            _severeLocSec = 0f;
            _postCutoffFailSec = 0f;
            _satLocSec = 0f;
            _reversalAssistSec = 0f;
            _thinAirSec = 0f;
        }

        private bool IsAeroHoldCalm(in RcsSupervisorInput inp, out float holdRequiredSec)
        {
            bool isSpaceplane = inp.VehicleClass == 0;

            // Dynamic pressure floor respects learned per-vessel Mach-regime floor
            double minQ;
            if (inp.InTaemPhase)
            {
                minQ = Math.Max(BaseTaemMinQKPa, LearnedLowMachMinQKPa * 0.70);
                holdRequiredSec = 2.0f;
            }
            else if (inp.Mach <= 5.0)
            {
                minQ = Math.Max(BaseSupersonicMinQKPa, LearnedLowMachMinQKPa);
                holdRequiredSec = QuickFailureCount > 0 ? 3.5f : 2.5f;
            }
            else
            {
                // Hypersonic fuel-saving standby IS allowed once q clears adaptive floor & plane is dead-calm!
                // Post-cutoff watch (0.20 s) immediately catches any rudder-shadow drift and raises LearnedHypersonicMinQKPa!
                minQ = Math.Max(BaseHypersonicMinQKPa, LearnedHypersonicMinQKPa);
                holdRequiredSec = QuickFailureCount > 0 ? 3.5f : 2.5f;
            }

            if (inp.DynamicPressureKPa < minQ) return false;

            // Never cut RCS during an active bank reversal or large bank error
            if (inp.BankReversing || inp.BankErrorDeg > 10.0f) return false;

            // Tight angular rate + actual attitude tracking + zero sideslip
            if (inp.OmegaDegPerSec >= 5.0f) return false;

            if (inp.HasCommandedAttitude)
            {
                if (inp.NoseErrorDeg >= 5.5f) return false;
                if (inp.LockRoll && inp.RollErrorDeg >= 10.0f) return false;
            }

            if (isSpaceplane && inp.SideslipDeg >= 3.5f) return false;

            // Control surfaces must have plenty of headroom (not already straining with RCS on!)
            float maxCtrlAllowed = QuickFailureCount > 0 ? 0.55f : 0.62f;
            if (inp.MaxControlDeflection >= maxCtrlAllowed) return false;

            return true;
        }
    }
}
