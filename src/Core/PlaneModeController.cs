using System;
using System.Reflection;
using UnityEngine;

namespace VectorHUD.Core
{
    /// <summary>
    /// Early boot guard running once at MainMenu so any leaked swapped YAW/ROLL bindings
    /// in settings.cfg (from an earlier build before the WriteCfg guard) are repaired
    /// immediately before entering Settings, VAB/SPH, or Flight, and the zero-dependency
    /// GameSettings.WriteCfg Harmony guard is armed for the entire session.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public sealed class PlaneModeSettingsGuardAddon : MonoBehaviour
    {
        private void Awake()
        {
            PlaneModeController.EnsureSettingsWriteGuardInstalled();
            PlaneModeController.RepairLeakedBindingsIfNeeded(saveToDisk: true);
        }
    }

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
    /// Settings.cfg leak-proof architecture (3 independent safety layers):
    /// 1. Soft-optional Harmony Prefix+Finalizer on GameSettings.WriteCfg() (reflected from loaded
    ///    0Harmony with zero hard dependency): mathematically guarantees WriteCfg() ALWAYS sees and
    ///    persists clean Rocket bindings (A/D=Yaw, Q/E=Roll), even during F5 quicksaves, autosaves,
    ///    PAW-collapse SaveSettingsOnNextGameSave(), or third-party SaveSettings() calls!
    /// 2. Stock GameEvents defense-in-depth (works even without 0Harmony): restores originals on
    ///    onGameStateSave (before onGameStateSaved -> GameSettings.OnGameSave), onGamePause,
    ///    onGameSceneLoadRequested (latches _leavingScene), EVA, Docking Mode, OnApplicationQuit, Dispose.
    /// 3. Self-healing startup/pre-swap check: detects leaked swapped defaults (YAW=Q/E, ROLL=A/D)
    ///    when Plane Mode is OFF and restores clean Rocket defaults (YAW=A/D, ROLL=Q/E) once on disk,
    ///    so Plane Mode and Rocket Mode can NEVER become inverted!
    /// </summary>
    public sealed class PlaneModeController : IDisposable
    {
        public bool IsEnabled { get; private set; }
        public bool AreBindingsCurrentlySwapped => _bindingsSwapped;
        public event Action<bool> OnChanged;

        private static PlaneModeController _activeInstance;
        private static bool _harmonyGuardAttempted;
        private static bool _harmonyGuardInstalled;
        private static bool _suppressWriteGuard;

        private bool _bindingsSwapped;
        private bool _paused;
        private bool _savingGame;
        private int _saveStartFrame = -1;
        private bool _leavingScene;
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
            _activeInstance = this;
            EnsureSettingsWriteGuardInstalled();
            RepairLeakedBindingsIfNeeded(saveToDisk: true);
            AttachGameEvents();
        }

        private void AttachGameEvents()
        {
            if (_hooksAttached || _disposed) return;
            GameEvents.onGamePause.Add(OnGamePause);
            GameEvents.onGameUnpause.Add(OnGameUnpause);
            GameEvents.onGameStateSave.Add(OnGameStateSave);
            GameEvents.onGameStateSaved.Add(OnGameStateSaved);
            GameEvents.onGameSceneLoadRequested.Add(OnSceneLoadRequested);
            GameEvents.onVesselChange.Add(OnVesselChange);
            _hooksAttached = true;
        }

        /// <summary>
        /// Pure detector for the exact leaked state left in settings.cfg when a previous build allowed
        /// GameSettings.WriteCfg() to save while Plane Mode bindings were swapped (YAW=Q/E, ROLL=A/D).
        /// </summary>
        public static bool IsLeakedSwappedDefaults(KeyCode yawL, KeyCode yawR, KeyCode rollL, KeyCode rollR)
        {
            return yawL == KeyCode.Q && yawR == KeyCode.E &&
                   rollL == KeyCode.A && rollR == KeyCode.D;
        }

        /// <summary>
        /// Detects & repairs leaked swapped QWERTY YAW/ROLL defaults (YAW=Q/E, ROLL=A/D -> YAW=A/D, ROLL=Q/E)
        /// whenever Plane Mode is NOT actively holding swapped bindings.
        /// </summary>
        public static bool RepairLeakedBindingsIfNeeded(bool saveToDisk)
        {
            if (_activeInstance != null && _activeInstance._bindingsSwapped)
                return false;
            if (GameSettings.YAW_LEFT == null || GameSettings.YAW_RIGHT == null ||
                GameSettings.ROLL_LEFT == null || GameSettings.ROLL_RIGHT == null)
                return false;

            KeyCodeExtended ylP = GameSettings.YAW_LEFT.primary;
            KeyCodeExtended yrP = GameSettings.YAW_RIGHT.primary;
            KeyCodeExtended rlP = GameSettings.ROLL_LEFT.primary;
            KeyCodeExtended rrP = GameSettings.ROLL_RIGHT.primary;
            if (ylP == null || yrP == null || rlP == null || rrP == null)
                return false;

            if (!IsLeakedSwappedDefaults(ylP.code, yrP.code, rlP.code, rrP.code))
                return false;

            KeyCodeExtended ylS = GameSettings.YAW_LEFT.secondary;
            KeyCodeExtended yrS = GameSettings.YAW_RIGHT.secondary;
            KeyCodeExtended rlS = GameSettings.ROLL_LEFT.secondary;
            KeyCodeExtended rrS = GameSettings.ROLL_RIGHT.secondary;

            GameSettings.YAW_LEFT.primary = rlP;
            GameSettings.YAW_LEFT.secondary = rlS;
            GameSettings.YAW_RIGHT.primary = rrP;
            GameSettings.YAW_RIGHT.secondary = rrS;

            GameSettings.ROLL_LEFT.primary = ylP;
            GameSettings.ROLL_LEFT.secondary = ylS;
            GameSettings.ROLL_RIGHT.primary = yrP;
            GameSettings.ROLL_RIGHT.secondary = yrS;

            if (saveToDisk)
            {
                _suppressWriteGuard = true;
                try
                {
                    GameSettings.SaveGameSettingsOnly();
                }
                catch (Exception ex)
                {
                    SafeLogWarning("[VectorHUD] PlaneMode: Failed saving repaired settings.cfg: " + ex.Message);
                }
                finally
                {
                    _suppressWriteGuard = false;
                }
            }

            SafeLog("[VectorHUD] PlaneMode: Repaired leaked swapped YAW/ROLL bindings (restored A/D=Yaw, Q/E=Roll).");
            return true;
        }

        private static void SafeLog(string msg) { try { Debug.Log(msg); } catch { } }
        private static void SafeLogWarning(string msg) { try { Debug.LogWarning(msg); } catch { } }

        /// <summary>
        /// Zero-hard-dependency soft-reflection Harmony guard around GameSettings.WriteCfg().
        /// Ensures settings.cfg NEVER receives swapped Plane Mode bindings from any KSP or mod save path.
        /// </summary>
        public static void EnsureSettingsWriteGuardInstalled()
        {
            if (_harmonyGuardAttempted) return;
            _harmonyGuardAttempted = true;

            try
            {
                Assembly harmonyAsm = FindLoadedHarmonyAssembly();
                if (harmonyAsm == null) return;

                MethodInfo writeCfg = typeof(GameSettings).GetMethod("WriteCfg", BindingFlags.Instance | BindingFlags.NonPublic);
                if (writeCfg == null) return;

                if (TryInstallWriteCfgHarmonyPatch(harmonyAsm, writeCfg))
                {
                    _harmonyGuardInstalled = true;
                    SafeLog("[VectorHUD] PlaneMode: Installed GameSettings.WriteCfg leak-prevention guard.");
                }
            }
            catch (Exception ex)
            {
                SafeLogWarning("[VectorHUD] PlaneMode: Soft Harmony WriteCfg guard unavailable (using GameEvents fallback): " + ex.Message);
            }
        }

        public static bool IsHarmonyGuardInstalled => _harmonyGuardInstalled;

        /// <summary>
        /// Pure reflection helper exposed for offline verification against real 0Harmony.dll.
        /// </summary>
        public static bool TryInstallWriteCfgHarmonyPatch(Assembly harmonyAsm, MethodInfo targetMethod)
        {
            if (harmonyAsm == null || targetMethod == null) return false;

            Type harmonyType = harmonyAsm.GetType("HarmonyLib.Harmony");
            Type harmonyMethodType = harmonyAsm.GetType("HarmonyLib.HarmonyMethod");
            if (harmonyType == null || harmonyMethodType == null) return false;

            MethodInfo prefixMi = typeof(PlaneModeController).GetMethod(nameof(WriteCfgPrefix), BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo finalizerMi = typeof(PlaneModeController).GetMethod(nameof(WriteCfgFinalizer), BindingFlags.Static | BindingFlags.NonPublic);
            if (prefixMi == null || finalizerMi == null) return false;

            ConstructorInfo hmCtor = harmonyMethodType.GetConstructor(new[] { typeof(MethodInfo) });
            MethodInfo patchMi = harmonyType.GetMethod("Patch", new[]
            {
                typeof(MethodBase), harmonyMethodType, harmonyMethodType, harmonyMethodType, harmonyMethodType
            });
            if (hmCtor == null || patchMi == null) return false;

            object harmony = Activator.CreateInstance(harmonyType, "VectorHUD.PlaneModeSettingsGuard");
            object prefixHm = hmCtor.Invoke(new object[] { prefixMi });
            object finalizerHm = hmCtor.Invoke(new object[] { finalizerMi });
            patchMi.Invoke(harmony, new object[] { targetMethod, prefixHm, null, null, finalizerHm });
            return true;
        }

        private static Assembly FindLoadedHarmonyAssembly()
        {
            if (AssemblyLoader.loadedAssemblies != null)
            {
                for (int i = 0; i < AssemblyLoader.loadedAssemblies.Count; i++)
                {
                    Assembly a = AssemblyLoader.loadedAssemblies[i]?.assembly;
                    if (a != null && a.GetName().Name == "0Harmony")
                        return a;
                }
            }

            Assembly[] domainAsms = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < domainAsms.Length; i++)
            {
                if (domainAsms[i] != null && domainAsms[i].GetName().Name == "0Harmony")
                    return domainAsms[i];
            }
            return null;
        }

        // Harmony Prefix + Finalizer for GameSettings.WriteCfg()
        private static void WriteCfgPrefix(out bool __state)
        {
            __state = SuspendActiveForSettingsWrite();
        }

        private static Exception WriteCfgFinalizer(Exception __exception, bool __state)
        {
            ResumeActiveAfterSettingsWrite(__state);
            return __exception;
        }

        /// <summary>
        /// Temporarily restores Rocket bindings immediately before GameSettings.WriteCfg() serializes settings.cfg.
        /// Returns true if Plane Mode bindings were active and suspended.
        /// </summary>
        public static bool SuspendActiveForSettingsWrite()
        {
            if (_suppressWriteGuard) return false;
            PlaneModeController inst = _activeInstance;
            if (inst != null && !inst._disposed && inst._bindingsSwapped)
            {
                inst.RestoreOriginalBindings();
                return true;
            }
            return false;
        }

        /// <summary>
        /// Re-applies Plane Mode bindings right after GameSettings.WriteCfg() completes (if still in active flight).
        /// </summary>
        public static void ResumeActiveAfterSettingsWrite(bool wasSuspended)
        {
            if (!wasSuspended) return;
            PlaneModeController inst = _activeInstance;
            if (inst != null && !inst._disposed && inst.IsEnabled &&
                !inst._paused && !inst._savingGame && !inst._leavingScene)
            {
                inst.ApplySwappedBindings();
            }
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
        /// Zero-GC per-frame guard: ensures bindings are restored immediately during Pause, Save,
        /// Scene Unload, EVA, or Docking Mode, and seamlessly re-swapped when flying a vessel
        /// in Staging mode with Plane Mode enabled.
        /// </summary>
        public void SyncBindings(Vessel v)
        {
            if (_disposed)
            {
                RestoreOriginalBindings();
                return;
            }

            if (_savingGame && Time.frameCount != _saveStartFrame)
                _savingGame = false;

            bool inDocking = FlightUIModeController.Instance != null &&
                             FlightUIModeController.Instance.Mode == FlightUIMode.DOCKING;
            bool shouldSwap = ShouldBindingsBeSwapped(
                IsEnabled,
                _paused || FlightDriver.Pause,
                _savingGame,
                _leavingScene,
                v != null,
                v != null && v.isEVA,
                inDocking);

            if (shouldSwap) ApplySwappedBindings();
            else RestoreOriginalBindings();
        }

        public static bool ShouldBindingsBeSwapped(bool enabled, bool paused, bool hasVessel, bool isEva, bool isDocking)
            => ShouldBindingsBeSwapped(enabled, paused, false, false, hasVessel, isEva, isDocking);

        public static bool ShouldBindingsBeSwapped(
            bool enabled, bool paused, bool savingGame, bool leavingScene,
            bool hasVessel, bool isEva, bool isDocking)
        {
            return enabled && !paused && !savingGame && !leavingScene && hasVessel && !isEva && !isDocking;
        }

        private void ApplySwappedBindings()
        {
            if (_bindingsSwapped) return;
            if (GameSettings.YAW_LEFT == null || GameSettings.YAW_RIGHT == null ||
                GameSettings.ROLL_LEFT == null || GameSettings.ROLL_RIGHT == null)
                return;

            // Safety belt: NEVER capture leaked swapped defaults (YAW=Q/E, ROLL=A/D) as "original Rocket controls"!
            RepairLeakedBindingsIfNeeded(saveToDisk: true);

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

        private void OnGameStateSave(ConfigNode node)
        {
            _savingGame = true;
            _saveStartFrame = Time.frameCount;
            RestoreOriginalBindings();
        }

        private void OnGameStateSaved(Game game)
        {
            _savingGame = false;
        }

        private void OnSceneLoadRequested(GameScenes nextScene)
        {
            _leavingScene = true;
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
            _leavingScene = true;
            IsEnabled = false;
            RestoreOriginalBindings();
            if (_activeInstance == this)
                _activeInstance = null;
            if (_hooksAttached)
            {
                GameEvents.onGamePause.Remove(OnGamePause);
                GameEvents.onGameUnpause.Remove(OnGameUnpause);
                GameEvents.onGameStateSave.Remove(OnGameStateSave);
                GameEvents.onGameStateSaved.Remove(OnGameStateSaved);
                GameEvents.onGameSceneLoadRequested.Remove(OnSceneLoadRequested);
                GameEvents.onVesselChange.Remove(OnVesselChange);
                _hooksAttached = false;
            }
        }
    }
}
