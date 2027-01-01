using System;
using UnityEngine;

namespace VectorHUD.Core
{
    /// <summary>
    /// Zero-GC native KSP 1.12.5 Plane Mode (A/D = Roll, Q/E = Yaw, Alt+A/D = Roll Trim, Alt+Q/E = Yaw Trim).
    ///
    /// Why in-memory GameSettings binding swap (NOT OnRawAxisInput axis swap):
    /// KSP's VesselAutopilot.VesselSAS.UpdateRollInput() and UpdateYawInput() check BOTH
    /// ExtendedInput.GetKey(GameSettings.ROLL_*/YAW_*) AND vessel.ctrlState.roll/yaw != 0f.
    /// Swapping only FlightCtrlState in OnRawAxisInput causes Stock SAS to reject ALL A/D/Q/E inputs
    /// and overwrite them with PID lock! Swapping GameSettings.ROLL_* <-> YAW_* primary/secondary
    /// in-memory makes FlightInputHandler, Stock SAS, Trim (Alt+key), CapsLock Precision Mode, and
    /// joysticks all work 100% natively!
    ///
    /// Settings.cfg safety:
    /// - NEVER calls GameSettings.SaveSettings().
    /// - Automatically restores original bindings on GamePause (before ESC->Settings can ever save),
    ///   SceneLoadRequested, EVA, Docking Mode, OnApplicationQuit, and Dispose().
    /// </summary>
    public sealed class PlaneModeController : IDisposable
    {
        public bool IsEnabled { get; private set; }
        public bool AreBindingsCurrentlySwapped => _bindingsSwapped;
        public event Action<bool> OnChanged;

        private bool _bindingsSwapped;
        private bool _paused;
        private bool _hooksAttached;
        private bool _disposed;

        // Saved original key/axis bindings (captured lazily right before first swap)
        private bool _originalsCaptured;
        private KeyCodeExtended _origYawLeftPri, _origYawLeftSec;
        private KeyCodeExtended _origYawRightPri, _origYawRightSec;
        private KeyCodeExtended _origRollLeftPri, _origRollLeftSec;
        private KeyCodeExtended _origRollRightPri, _origRollRightSec;
        private AxisBinding_Single _origAxisYawPri, _origAxisYawSec;
        private AxisBinding_Single _origAxisRollPri, _origAxisRollSec;

        public PlaneModeController()
        {
            AttachGameEvents();
        }

        private void AttachGameEvents()
        {
            if (_hooksAttached || _disposed) return;
            GameEvents.onGamePause.Add(OnGamePause);
            GameEvents.onGameUnpause.Add(OnGameUnpause);
            GameEvents.onGameSceneLoadRequested.Add(OnSceneLoadRequested);
            GameEvents.onVesselChange.Add(OnVesselChange);
            _hooksAttached = true;
        }

        public void SetEnabled(bool enabled, bool postMessage = true)
        {
            if (_disposed) return;
            if (IsEnabled == enabled)
            {
                SyncBindings(FlightGlobals.ActiveVessel);
                return;
            }

            IsEnabled = enabled;
            SyncBindings(FlightGlobals.ActiveVessel);
            OnChanged?.Invoke(IsEnabled);

            if (postMessage)
            {
                string msg = IsEnabled
                    ? "PLANE MODE ON · A/D ROLL · Q/E YAW"
                    : "PLANE MODE OFF · ROCKET CONTROLS";
                ScreenMessages.PostScreenMessage(msg, 3.0f, ScreenMessageStyle.UPPER_CENTER);
            }
        }

        public void Toggle(bool postMessage = true) => SetEnabled(!IsEnabled, postMessage);

        /// <summary>
        /// Zero-GC per-frame guard: ensures bindings are restored immediately during Pause, EVA, or Docking Mode,
        /// and seamlessly re-swapped when flying a vessel in Staging mode with Plane Mode enabled.
        /// </summary>
        public void SyncBindings(Vessel v)
        {
            if (_disposed)
            {
                RestoreOriginalBindings();
                return;
            }

            bool inDocking = FlightUIModeController.Instance != null &&
                             FlightUIModeController.Instance.Mode == FlightUIMode.DOCKING;
            bool shouldSwap = ShouldBindingsBeSwapped(
                IsEnabled,
                _paused || FlightDriver.Pause,
                v != null,
                v != null && v.isEVA,
                inDocking);

            if (shouldSwap) ApplySwappedBindings();
            else RestoreOriginalBindings();
        }

        public static bool ShouldBindingsBeSwapped(bool enabled, bool paused, bool hasVessel, bool isEva, bool isDocking)
        {
            return enabled && !paused && hasVessel && !isEva && !isDocking;
        }

        private void ApplySwappedBindings()
        {
            if (_bindingsSwapped) return;
            if (GameSettings.YAW_LEFT == null || GameSettings.YAW_RIGHT == null ||
                GameSettings.ROLL_LEFT == null || GameSettings.ROLL_RIGHT == null)
                return;

            // Always capture fresh originals right before swapping so any user keybind edits made in Pause->Settings are preserved!
            _origYawLeftPri = GameSettings.YAW_LEFT.primary;
            _origYawLeftSec = GameSettings.YAW_LEFT.secondary;
            _origYawRightPri = GameSettings.YAW_RIGHT.primary;
            _origYawRightSec = GameSettings.YAW_RIGHT.secondary;
            _origRollLeftPri = GameSettings.ROLL_LEFT.primary;
            _origRollLeftSec = GameSettings.ROLL_LEFT.secondary;
            _origRollRightPri = GameSettings.ROLL_RIGHT.primary;
            _origRollRightSec = GameSettings.ROLL_RIGHT.secondary;

            if (GameSettings.AXIS_YAW != null && GameSettings.AXIS_ROLL != null)
            {
                _origAxisYawPri = GameSettings.AXIS_YAW.primary;
                _origAxisYawSec = GameSettings.AXIS_YAW.secondary;
                _origAxisRollPri = GameSettings.AXIS_ROLL.primary;
                _origAxisRollSec = GameSettings.AXIS_ROLL.secondary;
            }
            _originalsCaptured = true;

            // Swap primary/secondary keys & axes IN-PLACE (preserves switchState, inputLockMask, and object references!)
            // Result: ROLL_LEFT = A, ROLL_RIGHT = D, YAW_LEFT = Q, YAW_RIGHT = E
            GameSettings.YAW_LEFT.primary = _origRollLeftPri;
            GameSettings.YAW_LEFT.secondary = _origRollLeftSec;
            GameSettings.YAW_RIGHT.primary = _origRollRightPri;
            GameSettings.YAW_RIGHT.secondary = _origRollRightSec;

            GameSettings.ROLL_LEFT.primary = _origYawLeftPri;
            GameSettings.ROLL_LEFT.secondary = _origYawLeftSec;
            GameSettings.ROLL_RIGHT.primary = _origYawRightPri;
            GameSettings.ROLL_RIGHT.secondary = _origYawRightSec;

            if (GameSettings.AXIS_YAW != null && GameSettings.AXIS_ROLL != null)
            {
                GameSettings.AXIS_YAW.primary = _origAxisRollPri;
                GameSettings.AXIS_YAW.secondary = _origAxisRollSec;
                GameSettings.AXIS_ROLL.primary = _origAxisYawPri;
                GameSettings.AXIS_ROLL.secondary = _origAxisYawSec;
            }

            _bindingsSwapped = true;
        }

        public void RestoreOriginalBindings()
        {
            if (!_bindingsSwapped || !_originalsCaptured) return;

            if (GameSettings.YAW_LEFT != null)
            {
                GameSettings.YAW_LEFT.primary = _origYawLeftPri;
                GameSettings.YAW_LEFT.secondary = _origYawLeftSec;
            }
            if (GameSettings.YAW_RIGHT != null)
            {
                GameSettings.YAW_RIGHT.primary = _origYawRightPri;
                GameSettings.YAW_RIGHT.secondary = _origYawRightSec;
            }
            if (GameSettings.ROLL_LEFT != null)
            {
                GameSettings.ROLL_LEFT.primary = _origRollLeftPri;
                GameSettings.ROLL_LEFT.secondary = _origRollLeftSec;
            }
            if (GameSettings.ROLL_RIGHT != null)
            {
                GameSettings.ROLL_RIGHT.primary = _origRollRightPri;
                GameSettings.ROLL_RIGHT.secondary = _origRollRightSec;
            }
            if (GameSettings.AXIS_YAW != null && GameSettings.AXIS_ROLL != null)
            {
                GameSettings.AXIS_YAW.primary = _origAxisYawPri;
                GameSettings.AXIS_YAW.secondary = _origAxisYawSec;
                GameSettings.AXIS_ROLL.primary = _origAxisRollPri;
                GameSettings.AXIS_ROLL.secondary = _origAxisRollSec;
            }

            _bindingsSwapped = false;
        }

        private void OnGamePause()
        {
            _paused = true;
            RestoreOriginalBindings();
        }

        private void OnGameUnpause()
        {
            _paused = false;
            SyncBindings(FlightGlobals.ActiveVessel);
        }

        private void OnSceneLoadRequested(GameScenes nextScene)
        {
            RestoreOriginalBindings();
        }

        private void OnVesselChange(Vessel v)
        {
            SyncBindings(v);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            IsEnabled = false;
            RestoreOriginalBindings();
            if (_hooksAttached)
            {
                GameEvents.onGamePause.Remove(OnGamePause);
                GameEvents.onGameUnpause.Remove(OnGameUnpause);
                GameEvents.onGameSceneLoadRequested.Remove(OnSceneLoadRequested);
                GameEvents.onVesselChange.Remove(OnVesselChange);
                _hooksAttached = false;
            }
        }
    }
}
