using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace VectorHUD.Integrations
{
    public enum FmrsStageState
    {
        None = 1,
        Flying = 2,
        Landed = 3,
        Destroyed = 4,
        Recovered = 5
    }

    public sealed class FmrsDroppedStageInfo
    {
        public Guid VesselId;
        public string Name;
        public string SaveFile;
        public string SepTimeLabel;
        public FmrsStageState State;
        public bool IsActiveVessel;
    }

    /// <summary>
    /// Soft-optional cached-reflection Translation Layer over FMRSContinued (Flight Manager for Reusable Stages).
    /// Zero hard DLL dependency, clean suppression of FMRS's native IMGUI box via static FMRS_Core.HideFMRSUI
    /// while preserving 100% of FMRS background save-branching, stage-jump, and recovery logic.
    /// </summary>
    public sealed class FmrsBridge
    {
        public bool IsInstalled { get; private set; }

        private Type _tCore;
        private Type _tUtil;
        private Type _tSaveUtil;
        private Type _tSaveCat;

        private PropertyInfo _pCoreInstance;
        private FieldInfo _fHideUi;
        private PropertyInfo _pSaveUtilInstance;
        private PropertyInfo _pJumpInProgress;

        // Core / Util fields
        private FieldInfo _fEnabled;
        private FieldInfo _fArmed;
        private FieldInfo _fMainUiActive;
        private FieldInfo _fShowSetting;
        private FieldInfo _fHasLaunched;
        private FieldInfo _fLaunchedAt;
        private FieldInfo _fSwitchedToDropped;
        private FieldInfo _fMainVessel;
        private FieldInfo _fTimerStageDelay;
        private FieldInfo _fVesselsDropped;
        private FieldInfo _fVesselsDroppedNames;
        private FieldInfo _fVesselState;

        // Static settings on FMRS_Util
        private FieldInfo _fSetMessages;
        private FieldInfo _fSetAutoCutOff;
        private FieldInfo _fSetAutoRecover;
        private FieldInfo _fSetThrottleLog;

        // Core / Util methods
        private MethodInfo _mToolbarOpen;
        private MethodInfo _mCloseFmrs;
        private MethodInfo _mJumpGuidBool;
        private MethodInfo _mJumpMain;
        private MethodInfo _mJumpGuidSave;
        private MethodInfo _mDeleteDropped;
        private MethodInfo _mGetSaveValue;
        private MethodInfo _mGetTimeString;

        private bool _savedOrigHide;
        private bool _origHideUi;
        private bool _currentlyHiding;

        public FmrsBridge()
        {
            ResolveOnce();
        }

        private void ResolveOnce()
        {
            try
            {
                Assembly fmrsAsm = null;
                foreach (var la in AssemblyLoader.loadedAssemblies)
                {
                    if (la.assembly == null) continue;
                    string name = la.assembly.GetName().Name;
                    if (name.IndexOf("FMRS", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        fmrsAsm = la.assembly;
                        break;
                    }
                }
                if (fmrsAsm == null) return;

                const BindingFlags inst = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.FlattenHierarchy;
                const BindingFlags stat = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.FlattenHierarchy;

                _tCore = fmrsAsm.GetType("FMRS.FMRS_Core");
                _tUtil = fmrsAsm.GetType("FMRS.FMRS_Util");
                _tSaveUtil = fmrsAsm.GetType("FMRS.FMRS_SAVE_Util");
                _tSaveCat = fmrsAsm.GetType("FMRS.FMRS_Util+save_cat");
                if (_tCore == null || _tUtil == null) return;

                _pCoreInstance = _tCore.GetProperty("Instance", stat);
                _fHideUi = _tCore.GetField("HideFMRSUI", stat);

                if (_tSaveUtil != null)
                {
                    _pSaveUtilInstance = _tSaveUtil.GetProperty("Instance", stat) ?? null;
                    FieldInfo fInst = _tSaveUtil.GetField("Instance", stat);
                    _pJumpInProgress = _tSaveUtil.GetProperty("jumpInProgress", inst);
                    _fSaveUtilInst = fInst;
                }

                _fEnabled = _tUtil.GetField("_SETTING_Enabled", inst);
                _fArmed = _tUtil.GetField("_SETTING_Armed", inst);
                _fMainUiActive = _tCore.GetField("main_ui_active", inst);
                _fShowSetting = _tCore.GetField("show_setting", inst);
                _fHasLaunched = _tUtil.GetField("_SAVE_Has_Launched", inst);
                _fLaunchedAt = _tUtil.GetField("_SAVE_Launched_At", inst);
                _fSwitchedToDropped = _tUtil.GetField("_SAVE_Switched_To_Dropped", inst);
                _fMainVessel = _tUtil.GetField("_SAVE_Main_Vessel", inst);
                _fTimerStageDelay = _tCore.GetField("Timer_Stage_Delay", inst);
                _fVesselsDropped = _tUtil.GetField("Vessels_dropped", inst);
                _fVesselsDroppedNames = _tUtil.GetField("Vessels_dropped_names", inst);
                _fVesselState = _tUtil.GetField("Vessel_State", inst);

                _fSetMessages = _tUtil.GetField("_SETTING_Messages", stat);
                _fSetAutoCutOff = _tUtil.GetField("_SETTING_Auto_Cut_Off", stat);
                _fSetAutoRecover = _tUtil.GetField("_SETTING_Auto_Recover", stat);
                _fSetThrottleLog = _tUtil.GetField("_SETTING_Throttle_Log", stat);

                _mToolbarOpen = _tCore.GetMethod("toolbar_open", inst);
                _mCloseFmrs = _tCore.GetMethod("close_FMRS", inst);
                _mJumpGuidBool = _tCore.GetMethod("jump_to_vessel", inst, null, new[] { typeof(Guid), typeof(bool) }, null);
                _mJumpMain = _tCore.GetMethod("jump_to_vessel", inst, null, new[] { typeof(string) }, null);
                _mJumpGuidSave = _tCore.GetMethod("jump_to_vessel", inst, null, new[] { typeof(Guid), typeof(string) }, null);
                _mDeleteDropped = _tUtil.GetMethod("delete_dropped_vessel", inst, null, new[] { typeof(Guid) }, null);
                if (_tSaveCat != null)
                    _mGetSaveValue = _tUtil.GetMethod("get_save_value", inst, null, new[] { _tSaveCat, typeof(string) }, null);
                _mGetTimeString = _tUtil.GetMethod("get_time_string", inst, null, new[] { typeof(double) }, null);

                IsInstalled = true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] FmrsBridge resolve fallback: " + ex.Message);
                IsInstalled = false;
            }
        }

        private FieldInfo _fSaveUtilInst;
        private UnityEngine.Object _cachedCoreObj;
        private float _nextCoreSearchTime;

        private object GetCoreInstance()
        {
            if (!IsInstalled) return null;
            try
            {
                if (_pCoreInstance != null)
                {
                    object inst = _pCoreInstance.GetValue(null);
                    if (inst != null && !(inst is UnityEngine.Object uo && uo == null))
                        return inst;
                }

                // FMRS_Core.Instance is only assigned inside FMRS.Update() (flight_scene_update_routine),
                // so during Awake()/Start() fall back to a cached FindObjectOfType lookup (0 B GC once found).
                if (_cachedCoreObj != null)
                    return _cachedCoreObj;

                float now = Time.unscaledTime;
                if (_tCore != null && now >= _nextCoreSearchTime)
                {
                    _nextCoreSearchTime = now + 0.5f;
                    _cachedCoreObj = UnityEngine.Object.FindObjectOfType(_tCore);
                    if (_cachedCoreObj != null)
                        return _cachedCoreObj;
                }
                return null;
            }
            catch { return null; }
        }

        public bool IsSessionAvailable => GetCoreInstance() != null;

        public bool IsEnabled
        {
            get
            {
                object c = GetCoreInstance();
                return c != null && _fEnabled != null && (bool)_fEnabled.GetValue(c);
            }
        }

        public bool IsArmed
        {
            get
            {
                object c = GetCoreInstance();
                return c != null && _fArmed != null && (bool)_fArmed.GetValue(c);
            }
            set
            {
                object c = GetCoreInstance();
                if (c == null) return;
                try
                {
                    if (value && _fEnabled != null && !(bool)_fEnabled.GetValue(c))
                    {
                        _mToolbarOpen?.Invoke(c, null);
                        if (_currentlyHiding && _fMainUiActive != null && (bool)_fMainUiActive.GetValue(c))
                            _fMainUiActive.SetValue(c, false);
                    }
                    _fArmed?.SetValue(c, value);
                }
                catch (Exception ex) { Debug.LogWarning("[VectorHUD] FmrsBridge SetArmed failed: " + ex.Message); }
            }
        }

        public bool IsSwitchedToDropped
        {
            get
            {
                object c = GetCoreInstance();
                return c != null && _fSwitchedToDropped != null && (bool)_fSwitchedToDropped.GetValue(c);
            }
        }

        public bool HasLaunched
        {
            get
            {
                object c = GetCoreInstance();
                return c != null && _fHasLaunched != null && (bool)_fHasLaunched.GetValue(c);
            }
        }

        public double MissionElapsedSeconds
        {
            get
            {
                object c = GetCoreInstance();
                if (c == null || _fHasLaunched == null || !(bool)_fHasLaunched.GetValue(c)) return 0.0;
                if (_fLaunchedAt == null) return 0.0;
                double t0 = (double)_fLaunchedAt.GetValue(c);
                return Math.Max(0.0, Planetarium.GetUniversalTime() - t0);
            }
        }

        public bool IsJumpInProgress
        {
            get
            {
                if (!IsInstalled || _pJumpInProgress == null) return false;
                try
                {
                    object su = _fSaveUtilInst != null ? _fSaveUtilInst.GetValue(null) : _pSaveUtilInstance?.GetValue(null);
                    if (su == null) return false;
                    return (bool)_pJumpInProgress.GetValue(su);
                }
                catch { return false; }
            }
        }

        public bool Messages
        {
            get => _fSetMessages != null && (bool)_fSetMessages.GetValue(null);
            set { if (_fSetMessages != null) _fSetMessages.SetValue(null, value); }
        }

        public bool AutoCutOff
        {
            get => _fSetAutoCutOff != null && (bool)_fSetAutoCutOff.GetValue(null);
            set { if (_fSetAutoCutOff != null) _fSetAutoCutOff.SetValue(null, value); }
        }

        public bool AutoRecover
        {
            get => _fSetAutoRecover != null && (bool)_fSetAutoRecover.GetValue(null);
            set { if (_fSetAutoRecover != null) _fSetAutoRecover.SetValue(null, value); }
        }

        public bool ThrottleLog
        {
            get => _fSetThrottleLog != null && (bool)_fSetThrottleLog.GetValue(null);
            set { if (_fSetThrottleLog != null) _fSetThrottleLog.SetValue(null, value); }
        }

        public float StageDelay
        {
            get
            {
                object c = GetCoreInstance();
                return (c != null && _fTimerStageDelay != null) ? (float)_fTimerStageDelay.GetValue(c) : 1.0f;
            }
            set
            {
                object c = GetCoreInstance();
                if (c != null && _fTimerStageDelay != null)
                    _fTimerStageDelay.SetValue(c, Mathf.Clamp(value, 0.2f, 5.0f));
            }
        }

        public void SetStockUiHidden(bool hidden)
        {
            if (!IsInstalled || _fHideUi == null) return;
            try
            {
                if (!_savedOrigHide)
                {
                    _origHideUi = (bool)_fHideUi.GetValue(null);
                    _savedOrigHide = true;
                }

                if (hidden)
                {
                    // Double-lock: static HideFMRSUI=true AND instance main_ui_active=false.
                    // FMRS.ShowUI() resets HideFMRSUI=false whenever GameEvents.onShowUI fires (e.g. launchpad ready/F2),
                    // so clearing main_ui_active guarantees zero flicker while preserving 100% of background FMRS save/recovery logic.
                    if (!(bool)_fHideUi.GetValue(null))
                        _fHideUi.SetValue(null, true);

                    object c = GetCoreInstance();
                    if (c != null)
                    {
                        if (_fMainUiActive != null && (bool)_fMainUiActive.GetValue(c))
                            _fMainUiActive.SetValue(c, false);
                        if (_fShowSetting != null && (bool)_fShowSetting.GetValue(c))
                            _fShowSetting.SetValue(c, false);
                    }
                    _currentlyHiding = true;
                }
                else if (_currentlyHiding)
                {
                    _fHideUi.SetValue(null, _origHideUi);
                    object c = GetCoreInstance();
                    if (c != null && _fEnabled != null && (bool)_fEnabled.GetValue(c) && _fMainUiActive != null)
                        _fMainUiActive.SetValue(c, true);
                    _currentlyHiding = false;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] FmrsBridge.SetStockUiHidden warning: " + ex.Message);
            }
        }

        public void RestoreStockUi()
        {
            if (!_currentlyHiding || _fHideUi == null) return;
            try
            {
                _fHideUi.SetValue(null, _origHideUi);
                _currentlyHiding = false;
            }
            catch { }
        }

        public void ReadDroppedStages(List<FmrsDroppedStageInfo> outList)
        {
            outList.Clear();
            object c = GetCoreInstance();
            if (c == null || _fVesselsDropped == null) return;

            try
            {
                var dropped = _fVesselsDropped.GetValue(c) as Dictionary<Guid, string>;
                if (dropped == null || dropped.Count == 0) return;

                var names = _fVesselsDroppedNames?.GetValue(c) as Dictionary<Guid, string>;
                var statesObj = _fVesselState?.GetValue(c) as IDictionary;
                Guid activeId = FlightGlobals.ActiveVessel != null ? FlightGlobals.ActiveVessel.id : Guid.Empty;
                double launchedAt = _fLaunchedAt != null ? (double)_fLaunchedAt.GetValue(c) : 0.0;
                object saveFileCat = _tSaveCat != null ? Enum.Parse(_tSaveCat, "SAVEFILE") : null;

                foreach (var kv in dropped)
                {
                    Guid id = kv.Key;
                    string saveFile = kv.Value ?? string.Empty;
                    string vName = (names != null && names.TryGetValue(id, out string n) && !string.IsNullOrEmpty(n))
                        ? n : "Dropped Stage";

                    FmrsStageState st = FmrsStageState.Flying;
                    if (statesObj != null && statesObj.Contains(id))
                    {
                        object sv = statesObj[id];
                        if (sv != null)
                            st = (FmrsStageState)Convert.ToInt32(sv);
                    }

                    string sepLabel = saveFile;
                    if (_mGetSaveValue != null && saveFileCat != null && !string.IsNullOrEmpty(saveFile))
                    {
                        try
                        {
                            string raw = _mGetSaveValue.Invoke(c, new[] { saveFileCat, saveFile }) as string;
                            if (!string.IsNullOrEmpty(raw) && double.TryParse(raw, out double ut))
                            {
                                double dt = Math.Max(0.0, ut - launchedAt);
                                int mins = (int)(dt / 60.0);
                                int secs = (int)(dt % 60.0);
                                sepLabel = $"T+{mins:00}:{secs:00}";
                            }
                        }
                        catch { }
                    }

                    outList.Add(new FmrsDroppedStageInfo
                    {
                        VesselId = id,
                        Name = vName,
                        SaveFile = saveFile,
                        SepTimeLabel = sepLabel,
                        State = st,
                        IsActiveVessel = id == activeId
                    });
                }

                outList.Sort((a, b) => string.CompareOrdinal(a.SaveFile, b.SaveFile));
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] FmrsBridge.ReadDroppedStages warning: " + ex.Message);
            }
        }

        public void JumpToDroppedStage(Guid vesselId)
        {
            object c = GetCoreInstance();
            if (c == null || IsJumpInProgress) return;
            try
            {
                // Match FMRS_Core.MainGUI: if vessel is currently loaded nearby in physics bubble, switch directly;
                // otherwise jump cleanly via FMRS's save-branch loader.
                if (FlightGlobals.Vessels != null)
                {
                    for (int i = 0; i < FlightGlobals.Vessels.Count; i++)
                    {
                        Vessel v = FlightGlobals.Vessels[i];
                        if (v != null && v.id == vesselId && v.loaded && !v.packed)
                        {
                            FlightGlobals.ForceSetActiveVessel(v);
                            return;
                        }
                    }
                }
                _mJumpGuidBool?.Invoke(c, new object[] { vesselId, true });
            }
            catch (Exception ex) { Debug.LogWarning("[VectorHUD] FmrsBridge.JumpToDroppedStage failed: " + ex.Message); }
        }

        public void JumpToMain()
        {
            object c = GetCoreInstance();
            if (c == null || IsJumpInProgress) return;
            try { _mJumpMain?.Invoke(c, new object[] { "Main" }); }
            catch (Exception ex) { Debug.LogWarning("[VectorHUD] FmrsBridge.JumpToMain failed: " + ex.Message); }
        }

        public void RevertToLaunch()
        {
            object c = GetCoreInstance();
            if (c == null || IsJumpInProgress || _fMainVessel == null || _mJumpGuidSave == null) return;
            try
            {
                Guid mainId = (Guid)_fMainVessel.GetValue(c);
                _mJumpGuidSave.Invoke(c, new object[] { mainId, "before_launch" });
            }
            catch (Exception ex) { Debug.LogWarning("[VectorHUD] FmrsBridge.RevertToLaunch failed: " + ex.Message); }
        }

        public void DeleteDroppedStage(Guid vesselId)
        {
            object c = GetCoreInstance();
            if (c == null || _mDeleteDropped == null) return;
            try { _mDeleteDropped.Invoke(c, new object[] { vesselId }); }
            catch (Exception ex) { Debug.LogWarning("[VectorHUD] FmrsBridge.DeleteDroppedStage failed: " + ex.Message); }
        }

        public void CloseSession()
        {
            object c = GetCoreInstance();
            if (c == null || _mCloseFmrs == null) return;
            try { _mCloseFmrs.Invoke(c, null); }
            catch (Exception ex) { Debug.LogWarning("[VectorHUD] FmrsBridge.CloseSession failed: " + ex.Message); }
        }
    }
}
