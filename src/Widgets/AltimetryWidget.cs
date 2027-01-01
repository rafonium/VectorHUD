using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using VectorHUD.Core;
using VectorHUD.Integrations;
using VectorHUD.Rendering;
using VectorHUD.Windowing;

namespace VectorHUD.Widgets
{
    /// <summary>
    /// Altimetry & Customizable KER Telemetry widget (DESIGN_GUIDE.md + altimetry.html):
    /// - Left 134px: ASL|AGL, Config popup trigger, full-width RSS/KSP altitude row, log center-zero VSI bar + value.
    /// - Right 217px: 10 dense customizable KER/SystemHeat/Stock telemetry slots (2x5 grid) + right-expand wing (5 extra slots).
    /// - Header-draggable fixed-height Telemetry Customizer popup (PRIMARY|EXTENDED, 5 presets, 6 KER categories, ALT FMT AUTO|KSP).
    /// - Supports Flight, Map View, and Tracking Station selected-vessel orbit telemetry.
    /// </summary>
    public sealed class AltimetryWidget
    {
        public WidgetFrame Frame { get; }

        private readonly VectorHudSettings _cfg;
        private readonly KerBridge _ker;
        private readonly FarBridge _far;
        private readonly TrajectoriesBridge _trj;
        private readonly ZeroAllocFormatter _fmt = new ZeroAllocFormatter(48);

        private VectorRectGraphic _aslBg, _aglBg, _cfgBg, _extBtnBg, _vsiBar, _vsiZero, _mainSeam;
        private TextMeshProUGUI _aslLbl, _aglLbl, _extBtnLbl, _phaseTag, _altNum, _altUnit, _bodyLbl, _vsiVal;
        private RectTransform _coreInnerRt, _flightTopRt, _trackTopRt;
        private GameObject _flightTopGroup, _trackTopGroup;
        private TextMeshProUGUI _trkName, _trkState;

        private readonly TextMeshProUGUI[] _pKeys = new TextMeshProUGUI[10];
        private readonly TextMeshProUGUI[] _pVals = new TextMeshProUGUI[10];
        private readonly VectorRectGraphic[] _pDivs = new VectorRectGraphic[10];
        private readonly VectorRectGraphic[] _hColDivs = new VectorRectGraphic[4];
        private readonly TextMeshProUGUI[] _eKeys = new TextMeshProUGUI[5];
        private readonly TextMeshProUGUI[] _eVals = new TextMeshProUGUI[5];

        private WidgetLayoutVariant _variant = WidgetLayoutVariant.Default;

        // Context Auto-Hide Reentry Mini-Bar (anchored cleanly under core -> 0px shift, hidden in stable orbit!)
        private VectorRectGraphic _reentryBarBg, _reentryDot, _reentryGuidBg, _reentryTrjBg;
        private TextMeshProUGUI _reentryImpLbl, _reentryPeakLbl, _reentryErrLbl, _reentryGuidLbl, _reentryTrjLbl;
        private Func<bool> _isReentryPopupOpen;
        private Action _onOpenReentryPopup;
        private Func<bool> _getTrjGuidActive;
        private Func<bool> _getCanTrjGuid;
        private Action _onToggleTrjGuid;
        private float _boxOpacity = 1f;

        // Context Auto-Hide Surface / Recovery Mini-Bar (mutually exclusive with ReentryMiniBar: shows when LANDED/SPLASHED & stopped!)
        private VectorRectGraphic _surfBarBg, _surfDot, _surfPrimBg, _surfKscBg, _surfCloseBg;
        private TextMeshProUGUI _surfStatusLbl, _surfPrimLbl, _surfKscLbl, _surfCloseLbl;
        private bool _surfDismissed;
        private Guid _surfVesselId;
        private bool _surfCanRecover;
        private float _recoverConfirmUntil;
        private bool _lastSurfRecoverMode;
        private bool _lastSurfConfirming;
        private bool _surfVisualInit;

        // Customizer Popup
        private PopupFrame _cfgPopup;
        private RectTransform _catContent, _actContent;
        private VectorRectGraphic _tabPrimBg, _tabExtBg, _fmtAutoBg, _fmtKspBg;
        private TextMeshProUGUI _tabPrimLbl, _tabExtLbl, _fmtAutoLbl, _fmtKspLbl, _slotCountLbl;
        private readonly VectorRectGraphic[] _catBgs = new VectorRectGraphic[6];
        private readonly TextMeshProUGUI[] _catLbls = new TextMeshProUGUI[6];
        private readonly string[] _catIds = { "orb", "srf", "vsl", "thm", "rdv", "bdy" };

        private bool _editPrimary = true;
        private string _activeCat = "orb";
        private float _nextUpdateTime;

        public AltimetryWidget(Transform canvasRoot, VectorHudSettings cfg, KerBridge ker, FarBridge far = null, TrajectoriesBridge trj = null)
        {
            _cfg = cfg;
            _ker = ker;
            _far = far;
            _trj = trj;
            Frame = WidgetFrame.Create("altimetry", canvasRoot, 352f, 94f, 164f);
            BuildCore();
            BuildReentryMiniBar();
            BuildSurfaceMiniBar();
            BuildExtendedWing();
            BuildCustomizerPopup(canvasRoot);
            SyncSlotLabels();
            Frame.OnWingSideChanged += ApplySideLayout;
            ApplySideLayout(Frame.IsWingFlippedLeft);
        }

        private void BuildCore()
        {
            Transform root = Frame.ContentRect;

            // Inner container holding Section 1 + Seam + 10 Telemetry Slots (shifts cleanly when wing flips left!)
            var innerGo = VectorResources.CreateUIObject("AltInner", root);
            _coreInnerRt = innerGo.GetComponent<RectTransform>();
            VectorResources.SetTopLeft(_coreInnerRt, 0f, 0f, 332f, 94f);
            Transform inner = innerGo.transform;

            // Main seam between Altimeter block and 10 Telemetry Slots
            _mainSeam = VectorResources.CreatePanel("Seam", inner, VectorResources.Line, Color.clear, 0f);
            VectorResources.SetTopLeft(_mainSeam.rectTransform, 134f, 0f, 1f, 94f);

            // SECTION 1: Flight Top Row (ASL | AGL + Config Button + Phase Tag)
            _flightTopGroup = VectorResources.CreateUIObject("FlightTop", inner);
            _flightTopRt = _flightTopGroup.GetComponent<RectTransform>();
            VectorResources.SetTopLeft(_flightTopRt, 6f, 6f, 122f, 18f);

            VectorResources.CreateButton("AslBtn", _flightTopGroup.transform, "ASL", 7.5f, () => SetAltRef(false), out _aslBg, out _aslLbl);
            VectorResources.SetTopLeft(_aslBg.rectTransform, 0f, 0f, 27f, 17f);

            VectorResources.CreateButton("AglBtn", _flightTopGroup.transform, "AGL", 7.5f, () => SetAltRef(true), out _aglBg, out _aglLbl);
            VectorResources.SetTopLeft(_aglBg.rectTransform, 28f, 0f, 27f, 17f);

            VectorResources.CreateButton("CfgBtn", _flightTopGroup.transform, "", 10f, ToggleCustomizer, out _cfgBg, out var cfgLbl);
            VectorResources.SetButtonStyle(_cfgBg, cfgLbl, VectorResources.Surface1, VectorResources.Line, VectorResources.Fg2);
            _cfgBg.Glyph = VectorGlyphType.Sliders;
            _cfgBg.GlyphColor = VectorResources.Fg2;
            _cfgBg.SetVerticesDirty();
            VectorResources.SetTopLeft(_cfgBg.rectTransform, 58f, 0f, 19f, 17f);

            _phaseTag = VectorResources.CreateText("PhaseTag", _flightTopGroup.transform, "LEO", 8f, VectorResources.Accent, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(_phaseTag.rectTransform, 80f, 0f, 42f, 17f);

            // Tracking Station Top Row
            _trackTopGroup = VectorResources.CreateUIObject("TrackTop", inner);
            _trackTopRt = _trackTopGroup.GetComponent<RectTransform>();
            VectorResources.SetTopLeft(_trackTopRt, 6f, 6f, 122f, 18f);
            _trkName = VectorResources.CreateText("TrkName", _trackTopGroup.transform, "VESSEL", 8.5f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_trkName.rectTransform, 0f, 0f, 76f, 18f);
            _trkState = VectorResources.CreateText("TrkState", _trackTopGroup.transform, "ORBIT", 7.5f, VectorResources.Ok, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(_trkState.rectTransform, 78f, 0f, 44f, 18f);
            _trackTopGroup.SetActive(false);

            // Full-Horizontal Altitude Hero Row (generous 30px height for boosted 18*1.24 = 22.3pt!)
            _altNum = VectorResources.CreateText("AltNum", inner, "0.0", 17.5f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(_altNum.rectTransform, 7f, 25f, 96f, 30f);
            _altUnit = VectorResources.CreateText("AltUnit", inner, "m", 9f, VectorResources.FgMuted, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_altUnit.rectTransform, 102f, 32f, 26f, 18f);

            // Log Center-Zero VSI Bar + Body / VSI readout directly below
            _vsiBar = VectorResources.CreatePanel("VsiBar", inner, new Color(1f, 1f, 1f, 0.08f), Color.clear, 0f);
            _vsiBar.UseProgressFill = true;
            _vsiBar.ProgressStart = 0.5f;
            _vsiBar.ProgressEnd = 0.5f;
            VectorResources.SetTopLeft(_vsiBar.rectTransform, 7f, 62f, 120f, 3f);

            _vsiZero = VectorResources.CreatePanel("VsiZero", _vsiBar.transform, new Color(1f, 1f, 1f, 0.40f), Color.clear, 0f);
            VectorResources.SetTopLeft(_vsiZero.rectTransform, 60f, -1f, 1f, 5f);

            _bodyLbl = VectorResources.CreateText("BodyLbl", inner, "EARTH", 8f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Normal, true);
            VectorResources.SetTopLeft(_bodyLbl.rectTransform, 7f, 72f, 52f, 14f);

            _vsiVal = VectorResources.CreateText("VsiVal", inner, "+0.0 m/s", 8.5f, VectorResources.Fg2, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(_vsiVal.rectTransform, 58f, 72f, 69f, 14f);

            // SECTION 2: 10 Dense Customizable Telemetry Slots (reflowed by SetVariant) + Expand Button
            for (int i = 0; i < 10; i++)
            {
                int row = i / 2;
                int col = i % 2;
                float x = 141f + col * 96f;
                float y = 6f + row * 16.5f;

                _pKeys[i] = VectorResources.CreateText("PK_" + i, inner, "", 7.4f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
                VectorResources.SetTopLeft(_pKeys[i].rectTransform, x, y, 32f, 15.5f);

                _pVals[i] = VectorResources.CreateText("PV_" + i, inner, "--", 8.2f, VectorResources.Fg, TextAlignmentOptions.Right, FontStyles.Bold);
                VectorResources.SetTopLeft(_pVals[i].rectTransform, x + 30f, y, 60f, 15.5f);

                _pDivs[i] = VectorResources.CreatePanel("PD_" + i, inner, VectorResources.LineSoft, Color.clear, 0f);
                VectorResources.SetTopLeft(_pDivs[i].rectTransform, x, y + 15.5f, 90f, 1f);
                _pDivs[i].gameObject.SetActive(row < 4);
            }

            // Subtle column dividers used only in HorizontalSlim 5x2 telemetry ribbon
            for (int c = 0; c < 4; c++)
            {
                _hColDivs[c] = VectorResources.CreatePanel("HColDiv_" + c, inner, VectorResources.LineSoft, Color.clear, 0f);
                _hColDivs[c].gameObject.SetActive(false);
            }

            VectorResources.CreateButton("ExtToggle", root, "›", 10f, ToggleExtendedWing, out _extBtnBg, out _extBtnLbl);
            VectorResources.SetTopLeft(_extBtnBg.rectTransform, 333f, 6f, 14f, 82f);
        }

        public void BindReentryActions(
            Func<bool> isPopupOpen, Action onOpenPopup,
            Func<bool> isTrjGuidActive, Func<bool> canTrjGuid, Action onToggleTrjGuid)
        {
            _isReentryPopupOpen = isPopupOpen;
            _onOpenReentryPopup = onOpenPopup;
            _getTrjGuidActive = isTrjGuidActive;
            _getCanTrjGuid = canTrjGuid;
            _onToggleTrjGuid = onToggleTrjGuid;
        }

        public void SetBoxOpacity(float opacity)
        {
            _boxOpacity = Mathf.Clamp01(opacity);
            if (_reentryBarBg != null)
            {
                Color fill = new Color(VectorResources.PanelBg.r, VectorResources.PanelBg.g, VectorResources.PanelBg.b, VectorResources.PanelBg.a * _boxOpacity);
                Color border = _boxOpacity <= 0.01f
                    ? Color.clear
                    : new Color(VectorResources.Amber.r, VectorResources.Amber.g, VectorResources.Amber.b, 0.55f * Mathf.Lerp(0.35f, 1f, _boxOpacity));
                if (_reentryBarBg.FillColor != fill || _reentryBarBg.BorderColor != border)
                {
                    _reentryBarBg.FillColor = fill;
                    _reentryBarBg.BorderColor = border;
                    _reentryBarBg.SetVerticesDirty();
                }
            }
            ApplySurfaceBarOpacity();
        }

        private void ApplySurfaceBarOpacity()
        {
            if (_surfBarBg == null) return;
            Color accent = _surfCanRecover ? VectorResources.Ok : VectorResources.Accent;
            Color fill = new Color(VectorResources.PanelBg.r, VectorResources.PanelBg.g, VectorResources.PanelBg.b, VectorResources.PanelBg.a * _boxOpacity);
            Color border = _boxOpacity <= 0.01f
                ? Color.clear
                : new Color(accent.r, accent.g, accent.b, 0.55f * Mathf.Lerp(0.35f, 1f, _boxOpacity));
            if (_surfBarBg.FillColor != fill || _surfBarBg.BorderColor != border)
            {
                _surfBarBg.FillColor = fill;
                _surfBarBg.BorderColor = border;
                _surfBarBg.SetVerticesDirty();
            }
        }

        private void BuildReentryMiniBar()
        {
            // Anchored directly below Altimetry core (0px core shift, 0px dead space when hidden!)
            _reentryBarBg = VectorResources.CreatePanel("ReentryMiniBar", Frame.transform,
                VectorResources.PanelBg, new Color(VectorResources.Amber.r, VectorResources.Amber.g, VectorResources.Amber.b, 0.55f), 1f, true);
            RectTransform rt = _reentryBarBg.rectTransform;
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -2f);
            rt.sizeDelta = new Vector2(0f, 20f);

            _reentryDot = VectorResources.CreatePanel("RDot", _reentryBarBg.transform, VectorResources.Amber, Color.clear, 0f);
            VectorResources.SetTopLeft(_reentryDot.rectTransform, 6f, 7f, 6f, 6f);

            _reentryImpLbl = VectorResources.CreateText("RImp", _reentryBarBg.transform, "IMP --", 7.8f, VectorResources.Fg, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(_reentryImpLbl.rectTransform, 16f, 2f, 72f, 16f);

            _reentryPeakLbl = VectorResources.CreateText("RPeak", _reentryBarBg.transform, "0.0G", 7.8f, VectorResources.Amber, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(_reentryPeakLbl.rectTransform, 92f, 2f, 48f, 16f);

            _reentryErrLbl = VectorResources.CreateText("RErr", _reentryBarBg.transform, "", 7.8f, VectorResources.Ok, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_reentryErrLbl.rectTransform, 144f, 2f, 114f, 16f);

            VectorResources.CreateButton("RGuid", _reentryBarBg.transform, "GUID", 7.0f, () => _onToggleTrjGuid?.Invoke(), out _reentryGuidBg, out _reentryGuidLbl);
            VectorResources.SetTopLeft(_reentryGuidBg.rectTransform, 264f, 3f, 42f, 14f);

            VectorResources.CreateButton("RTrj", _reentryBarBg.transform, "TRJ", 7.0f, () => _onOpenReentryPopup?.Invoke(), out _reentryTrjBg, out _reentryTrjLbl);
            VectorResources.SetButtonStyle(_reentryTrjBg, _reentryTrjLbl, VectorResources.AccentFill, VectorResources.Accent, VectorResources.Accent);
            VectorResources.SetTopLeft(_reentryTrjBg.rectTransform, 310f, 3f, 36f, 14f);

            _reentryBarBg.gameObject.SetActive(false);
        }

        private void BuildSurfaceMiniBar()
        {
            // Anchored directly below Altimetry core (exact sibling of ReentryMiniBar: 0px core shift, 0px dead space when hidden!)
            _surfBarBg = VectorResources.CreatePanel("SurfaceRecoveryBar", Frame.transform,
                VectorResources.PanelBg, new Color(VectorResources.Ok.r, VectorResources.Ok.g, VectorResources.Ok.b, 0.55f), 1f, true);
            RectTransform rt = _surfBarBg.rectTransform;
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -2f);
            rt.sizeDelta = new Vector2(0f, 22f);

            _surfDot = VectorResources.CreatePanel("SDot", _surfBarBg.transform, VectorResources.Ok, Color.clear, 0f);
            _surfStatusLbl = VectorResources.CreateText("SStat", _surfBarBg.transform, "LANDED", 7.8f, VectorResources.Fg, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);

            VectorResources.CreateButton("SPrim", _surfBarBg.transform, "RECOVER", 7.2f, OnSurfacePrimaryClick, out _surfPrimBg, out _surfPrimLbl);
            VectorResources.CreateButton("SKsc", _surfBarBg.transform, "KSC", 7.2f, () => TryReturnToSpaceCenter(), out _surfKscBg, out _surfKscLbl);
            VectorResources.SetButtonStyle(_surfKscBg, _surfKscLbl, VectorResources.AccentFill, VectorResources.Accent, VectorResources.Accent);

            VectorResources.CreateButton("SClose", _surfBarBg.transform, "×", 8.8f, () =>
            {
                _surfDismissed = true;
                _recoverConfirmUntil = 0f;
                if (_surfBarBg != null) _surfBarBg.gameObject.SetActive(false);
            }, out _surfCloseBg, out _surfCloseLbl);
            VectorResources.SetButtonStyle(_surfCloseBg, _surfCloseLbl, Color.clear, Color.clear, VectorResources.FgMuted);

            LayoutSurfaceMiniBar();
            _surfBarBg.gameObject.SetActive(false);
        }

        private void OnSurfacePrimaryClick()
        {
            if (_surfCanRecover)
            {
                float now = Time.unscaledTime;
                if (now <= _recoverConfirmUntil)
                {
                    _recoverConfirmUntil = 0f;
                    TryRecoverActiveVessel();
                }
                else
                {
                    _recoverConfirmUntil = now + 3.5f;
                    UpdateSurfacePrimaryButtonStyle(true);
                }
            }
            else
            {
                TryGoToTrackingStation();
            }
        }

        private void UpdateSurfacePrimaryButtonStyle(bool confirming)
        {
            bool slim = _variant == WidgetLayoutVariant.VerticalSlim;
            if (_surfCanRecover)
            {
                if (confirming)
                {
                    _surfPrimLbl.text = slim ? "SURE?" : "CONFIRM?";
                    VectorResources.SetButtonStyle(_surfPrimBg, _surfPrimLbl, VectorResources.AmberFill, VectorResources.Amber, VectorResources.Amber);
                }
                else
                {
                    _surfPrimLbl.text = slim ? "REC" : "RECOVER";
                    VectorResources.SetButtonStyle(_surfPrimBg, _surfPrimLbl, VectorResources.OkFill, VectorResources.Ok, VectorResources.Ok);
                }
            }
            else
            {
                _surfPrimLbl.text = slim ? "TRK" : "TRACKING";
                VectorResources.SetButtonStyle(_surfPrimBg, _surfPrimLbl, VectorResources.Surface1, VectorResources.LineStrong, VectorResources.Fg2);
            }
            _lastSurfRecoverMode = _surfCanRecover;
            _lastSurfConfirming = confirming;
            _surfVisualInit = true;
        }

        public static bool CanRecoverVessel(Vessel v)
        {
            if (v == null || !v.LandedOrSplashed || v.mainBody == null || !v.mainBody.isHomeWorld) return false;
            if (v.horizontalSrfSpeed >= 0.35 || FlightDriver.Pause) return false;
            if (HighLogic.CurrentGame == null || !HighLogic.CurrentGame.Parameters.Flight.CanLeaveToSpaceCenter) return false;
            if (HighLogic.CurrentGame.Mode == Game.Modes.MISSION && IsMissionRecoveryPrevented()) return false;
            return v.IsClearToSave() == ClearToSaveStatus.CLEAR;
        }

        private static bool _missionParamResolved;
        private static Type _tMissionParamsGeneral;
        private static System.Reflection.FieldInfo _fPreventRecovery;

        private static bool IsMissionRecoveryPrevented()
        {
            try
            {
                if (!_missionParamResolved)
                {
                    _missionParamResolved = true;
                    _tMissionParamsGeneral = typeof(Game).Assembly.GetType("Expansions.Missions.MissionParamsGeneral");
                    if (_tMissionParamsGeneral != null)
                        _fPreventRecovery = _tMissionParamsGeneral.GetField("preventVesselRecovery",
                            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                }
                if (_tMissionParamsGeneral == null || _fPreventRecovery == null) return false;
                object mp = HighLogic.CurrentGame.Parameters.CustomParams(_tMissionParamsGeneral);
                return mp != null && (bool)_fPreventRecovery.GetValue(mp);
            }
            catch { return false; }
        }

        public static void TryRecoverActiveVessel()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return;
            if (!v.LandedOrSplashed || v.mainBody == null || !v.mainBody.isHomeWorld)
            {
                ScreenMessages.PostScreenMessage("Vessel must be landed/splashed on homeworld to recover.", 3f, ScreenMessageStyle.UPPER_CENTER);
                return;
            }
            if (v.horizontalSrfSpeed >= 0.35)
            {
                ScreenMessages.PostScreenMessage("Stop moving before recovering vessel.", 3f, ScreenMessageStyle.UPPER_CENTER);
                return;
            }
            if (HighLogic.CurrentGame == null || !HighLogic.CurrentGame.Parameters.Flight.CanLeaveToSpaceCenter)
            {
                ScreenMessages.PostScreenMessage("Vessel recovery is disabled in current game mode.", 3f, ScreenMessageStyle.UPPER_CENTER);
                return;
            }
            ClearToSaveStatus status = FlightGlobals.ClearToSave();
            if (status == ClearToSaveStatus.CLEAR)
            {
                GameEvents.OnVesselRecoveryRequested.Fire(v);
            }
            else
            {
                ScreenMessages.PostScreenMessage(FlightGlobals.GetNotClearToSaveStatusReason(status, "recover vessel"), 3f, ScreenMessageStyle.UPPER_CENTER);
            }
        }

        public static void TryReturnToSpaceCenter()
        {
            if (HighLogic.CurrentGame == null || !HighLogic.CurrentGame.Parameters.Flight.CanLeaveToSpaceCenter)
            {
                ScreenMessages.PostScreenMessage("Returning to Space Center is disabled in current game mode.", 3f, ScreenMessageStyle.UPPER_CENTER);
                return;
            }
            ClearToSaveStatus status = FlightGlobals.ClearToSave();
            if (status == ClearToSaveStatus.CLEAR)
            {
                GamePersistence.SaveGame("persistent", HighLogic.SaveFolder, SaveMode.OVERWRITE);
                HighLogic.LoadScene(GameScenes.SPACECENTER);
            }
            else
            {
                ScreenMessages.PostScreenMessage(FlightGlobals.GetNotClearToSaveStatusReason(status, "return to Space Center"), 3f, ScreenMessageStyle.UPPER_CENTER);
            }
        }

        public static void TryGoToTrackingStation()
        {
            if (HighLogic.CurrentGame == null || !HighLogic.CurrentGame.Parameters.Flight.CanLeaveToTrackingStation)
            {
                ScreenMessages.PostScreenMessage("Switching to Tracking Station is disabled in current game mode.", 3f, ScreenMessageStyle.UPPER_CENTER);
                return;
            }
            ClearToSaveStatus status = FlightGlobals.ClearToSave();
            if (status == ClearToSaveStatus.CLEAR)
            {
                GamePersistence.SaveGame("persistent", HighLogic.SaveFolder, SaveMode.OVERWRITE);
                HighLogic.LoadScene(GameScenes.TRACKSTATION);
            }
            else
            {
                ScreenMessages.PostScreenMessage(FlightGlobals.GetNotClearToSaveStatusReason(status, "switch to Tracking Station"), 3f, ScreenMessageStyle.UPPER_CENTER);
            }
        }

        private void BuildExtendedWing()
        {
            Transform w = Frame.WingRect;
            for (int i = 0; i < 5; i++)
            {
                float y = 6f + i * 16.5f;
                _eKeys[i] = VectorResources.CreateText("EK_" + i, w, "", 7.5f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
                VectorResources.SetTopLeft(_eKeys[i].rectTransform, 8f, y, 54f, 15f);

                _eVals[i] = VectorResources.CreateText("EV_" + i, w, "--", 8.5f, VectorResources.Fg, TextAlignmentOptions.Right, FontStyles.Bold);
                VectorResources.SetTopLeft(_eVals[i].rectTransform, 64f, y, 92f, 15f);

                if (i < 4)
                {
                    var div = VectorResources.CreatePanel("ED_" + i, w, VectorResources.LineSoft, Color.clear, 0f);
                    VectorResources.SetTopLeft(div.rectTransform, 8f, y + 15.5f, 148f, 1f);
                }
            }
        }

        private void BuildCustomizerPopup(Transform canvasRoot)
        {
            _cfgPopup = PopupFrame.Create("TelemetryConfig", canvasRoot, 472f, 296f, 26f, 28f);

            // Header: PRIMARY | EXTENDED + 5 quick presets
            VectorResources.CreateButton("TabPrim", _cfgPopup.HeaderRect, "PRIMARY", 8f, () => { _editPrimary = true; RebuildCustomizerLists(); }, out _tabPrimBg, out _tabPrimLbl);
            VectorResources.SetTopLeft(_tabPrimBg.rectTransform, 6f, 4f, 58f, 18f);

            VectorResources.CreateButton("TabExt", _cfgPopup.HeaderRect, "EXTENDED", 8f, () => { _editPrimary = false; RebuildCustomizerLists(); }, out _tabExtBg, out _tabExtLbl);
            VectorResources.SetTopLeft(_tabExtBg.rectTransform, 66f, 4f, 62f, 18f);

            string[] presets = { "ASCENT", "ORBIT", "LAND", "HEAT", "RDV" };
            for (int i = 0; i < presets.Length; i++)
            {
                string pre = presets[i];
                VectorResources.CreateButton("Pre_" + pre, _cfgPopup.HeaderRect, pre, 7.5f, () => ApplyPreset(pre), out var pb, out var pl);
                VectorResources.SetButtonStyle(pb, pl, VectorResources.WellBg, VectorResources.Line, VectorResources.FgMuted);
                VectorResources.SetTopLeft(pb.rectTransform, 138f + i * 44f, 5f, 41f, 16f);
            }

            // Body split: Left 6-category catalog (250px) | Right active slots (195px)
            Transform body = _cfgPopup.BodyRect;
            string[] catLabels = { "ORB", "SRF", "VSL", "THM", "RDV", "BDY" };
            for (int i = 0; i < 6; i++)
            {
                string cid = _catIds[i];
                VectorResources.CreateButton("Cat_" + cid, body, catLabels[i], 7.5f, () => { _activeCat = cid; RebuildCustomizerLists(); }, out _catBgs[i], out _catLbls[i]);
                VectorResources.SetTopLeft(_catBgs[i].rectTransform, i * 41f, 0f, 39f, 18f);
            }

            var catScrollHost = VectorResources.CreateUIObject("CatScrollHost", body);
            VectorResources.SetTopLeft(catScrollHost.GetComponent<RectTransform>(), 0f, 22f, 246f, 206f);
            PopupFrame.CreateOverlayScrollView(catScrollHost.transform, out _catContent);

            var midSeam = VectorResources.CreatePanel("MidSeam", body, VectorResources.Line, Color.clear, 0f);
            VectorResources.SetTopLeft(midSeam.rectTransform, 252f, 0f, 1f, 228f);

            _slotCountLbl = VectorResources.CreateText("SlotCount", body, "SLOTS 10/10", 8f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(_slotCountLbl.rectTransform, 260f, 2f, 190f, 14f);

            var actScrollHost = VectorResources.CreateUIObject("ActScrollHost", body);
            VectorResources.SetTopLeft(actScrollHost.GetComponent<RectTransform>(), 260f, 22f, 196f, 206f);
            PopupFrame.CreateOverlayScrollView(actScrollHost.transform, out _actContent);

            // Footer: ALT FMT AUTO | KSP + DONE
            var fmtLbl = VectorResources.CreateText("FmtLbl", _cfgPopup.FooterRect, "ALT FMT", 8f, VectorResources.FgMuted, TextAlignmentOptions.Left);
            VectorResources.SetTopLeft(fmtLbl.rectTransform, 8f, 7f, 44f, 14f);

            VectorResources.CreateButton("FmtAuto", _cfgPopup.FooterRect, "AUTO", 7.5f, () => SetAltFormat(AltitudeFormatMode.AutoMetric), out _fmtAutoBg, out _fmtAutoLbl);
            VectorResources.SetTopLeft(_fmtAutoBg.rectTransform, 54f, 5f, 38f, 18f);

            VectorResources.CreateButton("FmtKsp", _cfgPopup.FooterRect, "KSP", 7.5f, () => SetAltFormat(AltitudeFormatMode.StockKsp), out _fmtKspBg, out _fmtKspLbl);
            VectorResources.SetTopLeft(_fmtKspBg.rectTransform, 94f, 5f, 38f, 18f);

            VectorResources.CreateButton("DoneCfg", _cfgPopup.FooterRect, "DONE", 8f, () => { _cfg.SaveAll(); _cfgPopup.Hide(); }, out var dBg, out var dLbl);
            VectorResources.SetButtonStyle(dBg, dLbl, VectorResources.AccentFill, VectorResources.Accent, VectorResources.Accent);
            VectorResources.SetTopLeft(dBg.rectTransform, 412f, 5f, 52f, 18f);
        }

        private void ToggleCustomizer()
        {
            _cfgPopup.Toggle();
            if (_cfgPopup.IsOpen) RebuildCustomizerLists();
        }

        public void SetVariant(WidgetLayoutVariant variant)
        {
            variant = VectorHudSettings.SanitizeVariant("altimetry", variant);
            _variant = variant;

            for (int c = 0; c < _hColDivs.Length; c++)
                _hColDivs[c].gameObject.SetActive(false);

            switch (_variant)
            {
                case WidgetLayoutVariant.HorizontalSlim:
                    Frame.SetCoreSize(640f, 48f);
                    Frame.ConfigureWing(WingDockAxis.Vertical, 164f, 94f, alignBottom: false, verticalAlignRight: true);
                    LayoutHorizontalSlim();
                    break;

                case WidgetLayoutVariant.Vertical:
                    Frame.SetCoreSize(196f, 192f);
                    Frame.ConfigureWing(WingDockAxis.Horizontal, 164f, 94f, alignBottom: false);
                    LayoutVertical();
                    break;

                case WidgetLayoutVariant.VerticalSlim:
                    Frame.SetCoreSize(128f, 268f);
                    Frame.ConfigureWing(WingDockAxis.Horizontal, 164f, 94f, alignBottom: false);
                    LayoutVerticalSlim();
                    break;

                default:
                    Frame.SetCoreSize(352f, 94f);
                    Frame.ConfigureWing(WingDockAxis.Horizontal, 164f, 0f, alignBottom: false);
                    LayoutDefault();
                    break;
            }

            ApplySideLayout(_variant == WidgetLayoutVariant.HorizontalSlim ? Frame.IsWingFlippedUp : Frame.IsWingFlippedLeft);
            LayoutReentryMiniBar();
            LayoutSurfaceMiniBar();
        }

        private void LayoutDefault()
        {
            VectorResources.SetTopLeft(_mainSeam.rectTransform, 134f, 0f, 1f, 94f);

            VectorResources.SetTopLeft(_flightTopRt, 6f, 6f, 122f, 18f);
            VectorResources.SetTopLeft(_aslBg.rectTransform, 0f, 0f, 27f, 17f);
            VectorResources.SetTopLeft(_aglBg.rectTransform, 28f, 0f, 27f, 17f);
            VectorResources.SetTopLeft(_cfgBg.rectTransform, 58f, 0f, 19f, 17f);
            VectorResources.SetTopLeft(_phaseTag.rectTransform, 80f, 0f, 42f, 17f);
            _phaseTag.alignment = TextAlignmentOptions.Right;
            _phaseTag.fontSize = 8f * VectorResources.FontScale;

            VectorResources.SetTopLeft(_trackTopRt, 6f, 6f, 122f, 18f);
            VectorResources.SetTopLeft(_trkName.rectTransform, 0f, 0f, 76f, 18f);
            VectorResources.SetTopLeft(_trkState.rectTransform, 78f, 0f, 44f, 18f);
            _trkState.alignment = TextAlignmentOptions.Right;

            VectorResources.SetTopLeft(_altNum.rectTransform, 7f, 25f, 96f, 30f);
            _altNum.fontSize = 17.5f * VectorResources.FontScale;
            _altNum.alignment = TextAlignmentOptions.Left;
            VectorResources.SetTopLeft(_altUnit.rectTransform, 102f, 32f, 26f, 18f);
            _altUnit.fontSize = 9f * VectorResources.FontScale;
            _altUnit.alignment = TextAlignmentOptions.Right;

            VectorResources.SetTopLeft(_vsiBar.rectTransform, 7f, 62f, 120f, 3f);
            VectorResources.SetTopLeft(_vsiZero.rectTransform, 60f, -1f, 1f, 5f);

            VectorResources.SetTopLeft(_bodyLbl.rectTransform, 7f, 72f, 52f, 14f);
            _bodyLbl.fontSize = 8f * VectorResources.FontScale;
            VectorResources.SetTopLeft(_vsiVal.rectTransform, 58f, 72f, 69f, 14f);
            _vsiVal.fontSize = 8.5f * VectorResources.FontScale;

            for (int i = 0; i < 10; i++)
            {
                int row = i / 2;
                int col = i % 2;
                float x = 141f + col * 96f;
                float y = 6f + row * 16.5f;
                VectorResources.SetTopLeft(_pKeys[i].rectTransform, x, y, 32f, 15.5f);
                _pKeys[i].fontSize = 7.4f * VectorResources.FontScale;
                VectorResources.SetTopLeft(_pVals[i].rectTransform, x + 30f, y, 60f, 15.5f);
                _pVals[i].fontSize = 8.2f * VectorResources.FontScale;
                _pDivs[i].gameObject.SetActive(row < 4);
                if (row < 4) VectorResources.SetTopLeft(_pDivs[i].rectTransform, x, y + 15.5f, 90f, 1f);
            }
        }

        private void LayoutHorizontalSlim()
        {
            VectorResources.SetTopLeft(_coreInnerRt, 0f, 0f, 620f, 48f);
            VectorResources.SetTopLeft(_mainSeam.rectTransform, 189f, 0f, 1f, 48f);

            // Top row left controls + phase tag moved neatly to row 2 left
            VectorResources.SetTopLeft(_flightTopRt, 5f, 4f, 180f, 36f);
            VectorResources.SetTopLeft(_aslBg.rectTransform, 0f, 0f, 24f, 16f);
            VectorResources.SetTopLeft(_aglBg.rectTransform, 25f, 0f, 24f, 16f);
            VectorResources.SetTopLeft(_cfgBg.rectTransform, 51f, 0f, 17f, 16f);
            VectorResources.SetTopLeft(_phaseTag.rectTransform, 0f, 20f, 35f, 14f);
            _phaseTag.alignment = TextAlignmentOptions.Left;
            _phaseTag.fontSize = 7.2f * VectorResources.FontScale;

            VectorResources.SetTopLeft(_trackTopRt, 5f, 4f, 180f, 36f);
            VectorResources.SetTopLeft(_trkName.rectTransform, 0f, 0f, 68f, 16f);
            VectorResources.SetTopLeft(_trkState.rectTransform, 0f, 20f, 38f, 14f);
            _trkState.alignment = TextAlignmentOptions.Left;

            // Compact inline altitude hero on Row 1 right
            VectorResources.SetTopLeft(_altNum.rectTransform, 75f, 2f, 87f, 20f);
            _altNum.fontSize = 12.5f * VectorResources.FontScale;
            _altNum.alignment = TextAlignmentOptions.Right;
            VectorResources.SetTopLeft(_altUnit.rectTransform, 164f, 5f, 21f, 16f);
            _altUnit.fontSize = 7.8f * VectorResources.FontScale;
            _altUnit.alignment = TextAlignmentOptions.Left;

            // Row 2: Body + VSI value, thin VSI bar along bottom
            VectorResources.SetTopLeft(_bodyLbl.rectTransform, 43f, 24f, 54f, 14f);
            _bodyLbl.fontSize = 7.4f * VectorResources.FontScale;
            VectorResources.SetTopLeft(_vsiVal.rectTransform, 98f, 24f, 86f, 14f);
            _vsiVal.fontSize = 7.8f * VectorResources.FontScale;

            VectorResources.SetTopLeft(_vsiBar.rectTransform, 5f, 41f, 179f, 3f);
            VectorResources.SetTopLeft(_vsiZero.rectTransform, 89.5f, -1f, 1f, 5f);

            // 5 columns x 2 rows = 10 telemetry slots across x = 194..616
            for (int i = 0; i < 10; i++)
            {
                int col = i % 5;
                int row = i / 5;
                float x = 194f + col * 85f;
                float y = 5f + row * 20f;
                VectorResources.SetTopLeft(_pKeys[i].rectTransform, x, y, 28f, 16f);
                _pKeys[i].fontSize = 7.0f * VectorResources.FontScale;
                VectorResources.SetTopLeft(_pVals[i].rectTransform, x + 27f, y, 54f, 16f);
                _pVals[i].fontSize = 7.6f * VectorResources.FontScale;
                _pDivs[i].gameObject.SetActive(row == 0);
                if (row == 0) VectorResources.SetTopLeft(_pDivs[i].rectTransform, x, 23f, 81f, 1f);
            }

            for (int c = 0; c < 4; c++)
            {
                _hColDivs[c].gameObject.SetActive(true);
                VectorResources.SetTopLeft(_hColDivs[c].rectTransform, 192f + (c + 1) * 85f, 5f, 1f, 38f);
            }

            VectorResources.SetTopLeft(_extBtnBg.rectTransform, 622f, 5f, 14f, 38f);
        }

        private void LayoutVertical()
        {
            VectorResources.SetTopLeft(_coreInnerRt, 0f, 0f, 196f, 192f);
            VectorResources.SetTopLeft(_mainSeam.rectTransform, 0f, 82f, 196f, 1f);

            VectorResources.SetTopLeft(_altNum.rectTransform, 7f, 24f, 152f, 28f);
            _altNum.fontSize = 17.5f * VectorResources.FontScale;
            _altNum.alignment = TextAlignmentOptions.Left;
            VectorResources.SetTopLeft(_altUnit.rectTransform, 160f, 30f, 29f, 18f);
            _altUnit.fontSize = 9f * VectorResources.FontScale;
            _altUnit.alignment = TextAlignmentOptions.Right;

            VectorResources.SetTopLeft(_vsiBar.rectTransform, 7f, 56f, 182f, 3f);
            VectorResources.SetTopLeft(_vsiZero.rectTransform, 91f, -1f, 1f, 5f);

            VectorResources.SetTopLeft(_bodyLbl.rectTransform, 7f, 64f, 78f, 14f);
            _bodyLbl.fontSize = 8f * VectorResources.FontScale;
            VectorResources.SetTopLeft(_vsiVal.rectTransform, 88f, 64f, 101f, 14f);
            _vsiVal.fontSize = 8.5f * VectorResources.FontScale;

            for (int i = 0; i < 10; i++)
            {
                int row = i / 2;
                int col = i % 2;
                float x = 6f + col * 95f;
                float y = 87f + row * 20f;
                VectorResources.SetTopLeft(_pKeys[i].rectTransform, x, y, 30f, 16f);
                _pKeys[i].fontSize = 7.4f * VectorResources.FontScale;
                VectorResources.SetTopLeft(_pVals[i].rectTransform, x + 29f, y, 60f, 16f);
                _pVals[i].fontSize = 8.2f * VectorResources.FontScale;
                _pDivs[i].gameObject.SetActive(row < 4);
                if (row < 4) VectorResources.SetTopLeft(_pDivs[i].rectTransform, x, y + 18f, 89f, 1f);
            }
        }

        private void LayoutVerticalSlim()
        {
            VectorResources.SetTopLeft(_coreInnerRt, 0f, 0f, 128f, 268f);
            VectorResources.SetTopLeft(_mainSeam.rectTransform, 0f, 80f, 128f, 1f);

            VectorResources.SetTopLeft(_altNum.rectTransform, 6f, 24f, 92f, 26f);
            _altNum.fontSize = 15.5f * VectorResources.FontScale;
            _altNum.alignment = TextAlignmentOptions.Left;
            VectorResources.SetTopLeft(_altUnit.rectTransform, 99f, 30f, 23f, 16f);
            _altUnit.fontSize = 8.5f * VectorResources.FontScale;
            _altUnit.alignment = TextAlignmentOptions.Right;

            VectorResources.SetTopLeft(_vsiBar.rectTransform, 6f, 54f, 116f, 3f);
            VectorResources.SetTopLeft(_vsiZero.rectTransform, 58f, -1f, 1f, 5f);

            VectorResources.SetTopLeft(_bodyLbl.rectTransform, 6f, 62f, 48f, 14f);
            _bodyLbl.fontSize = 7.4f * VectorResources.FontScale;
            VectorResources.SetTopLeft(_vsiVal.rectTransform, 54f, 62f, 68f, 14f);
            _vsiVal.fontSize = 7.8f * VectorResources.FontScale;

            for (int i = 0; i < 10; i++)
            {
                float y = 85f + i * 18f;
                VectorResources.SetTopLeft(_pKeys[i].rectTransform, 6f, y, 38f, 15.5f);
                _pKeys[i].fontSize = 7.4f * VectorResources.FontScale;
                VectorResources.SetTopLeft(_pVals[i].rectTransform, 44f, y, 78f, 15.5f);
                _pVals[i].fontSize = 8.2f * VectorResources.FontScale;
                _pDivs[i].gameObject.SetActive(i < 9);
                if (i < 9) VectorResources.SetTopLeft(_pDivs[i].rectTransform, 6f, y + 16.5f, 116f, 1f);
            }
        }

        private void LayoutReentryMiniBar()
        {
            if (_reentryBarBg == null) return;
            RectTransform rt = _reentryBarBg.rectTransform;

            if (_variant == WidgetLayoutVariant.Vertical)
            {
                rt.anchorMin = new Vector2(0f, 0f);
                rt.anchorMax = new Vector2(1f, 0f);
                rt.pivot = new Vector2(0.5f, 1f);
                rt.anchoredPosition = new Vector2(0f, -2f);
                rt.sizeDelta = new Vector2(0f, 36f);

                VectorResources.SetTopLeft(_reentryDot.rectTransform, 6f, 6f, 6f, 6f);
                VectorResources.SetTopLeft(_reentryImpLbl.rectTransform, 16f, 2f, 76f, 15f);
                VectorResources.SetTopLeft(_reentryPeakLbl.rectTransform, 94f, 2f, 52f, 15f);
                VectorResources.SetTopLeft(_reentryTrjBg.rectTransform, 154f, 2f, 36f, 14f);

                VectorResources.SetTopLeft(_reentryErrLbl.rectTransform, 6f, 18f, 138f, 15f);
                VectorResources.SetTopLeft(_reentryGuidBg.rectTransform, 148f, 19f, 42f, 14f);
            }
            else if (_variant == WidgetLayoutVariant.VerticalSlim)
            {
                rt.anchorMin = new Vector2(0f, 0f);
                rt.anchorMax = new Vector2(1f, 0f);
                rt.pivot = new Vector2(0.5f, 1f);
                rt.anchoredPosition = new Vector2(0f, -2f);
                rt.sizeDelta = new Vector2(0f, 52f);

                VectorResources.SetTopLeft(_reentryDot.rectTransform, 5f, 6f, 6f, 6f);
                VectorResources.SetTopLeft(_reentryImpLbl.rectTransform, 14f, 2f, 66f, 15f);
                VectorResources.SetTopLeft(_reentryPeakLbl.rectTransform, 80f, 2f, 43f, 15f);
                VectorResources.SetTopLeft(_reentryErrLbl.rectTransform, 5f, 18f, 118f, 15f);
                VectorResources.SetTopLeft(_reentryGuidBg.rectTransform, 5f, 34f, 56f, 14f);
                VectorResources.SetTopLeft(_reentryTrjBg.rectTransform, 66f, 34f, 56f, 14f);
            }
            else if (_variant == WidgetLayoutVariant.HorizontalSlim)
            {
                bool avoidRightWing = Frame.IsWingOpen && !Frame.IsWingFlippedUp;
                float barW = avoidRightWing ? 470f : 640f;
                rt.anchorMin = new Vector2(0f, 0f);
                rt.anchorMax = new Vector2(0f, 0f);
                rt.pivot = new Vector2(0f, 1f);
                rt.anchoredPosition = new Vector2(0f, -2f);
                rt.sizeDelta = new Vector2(barW, 20f);

                VectorResources.SetTopLeft(_reentryDot.rectTransform, 6f, 7f, 6f, 6f);
                VectorResources.SetTopLeft(_reentryImpLbl.rectTransform, 16f, 2f, 80f, 16f);
                VectorResources.SetTopLeft(_reentryPeakLbl.rectTransform, 100f, 2f, 54f, 16f);
                VectorResources.SetTopLeft(_reentryErrLbl.rectTransform, 158f, 2f, barW - 252f, 16f);
                VectorResources.SetTopLeft(_reentryGuidBg.rectTransform, barW - 88f, 3f, 42f, 14f);
                VectorResources.SetTopLeft(_reentryTrjBg.rectTransform, barW - 42f, 3f, 36f, 14f);
            }
            else
            {
                rt.anchorMin = new Vector2(0f, 0f);
                rt.anchorMax = new Vector2(1f, 0f);
                rt.pivot = new Vector2(0.5f, 1f);
                rt.anchoredPosition = new Vector2(0f, -2f);
                rt.sizeDelta = new Vector2(0f, 20f);

                VectorResources.SetTopLeft(_reentryDot.rectTransform, 6f, 7f, 6f, 6f);
                VectorResources.SetTopLeft(_reentryImpLbl.rectTransform, 16f, 2f, 72f, 16f);
                VectorResources.SetTopLeft(_reentryPeakLbl.rectTransform, 92f, 2f, 48f, 16f);
                VectorResources.SetTopLeft(_reentryErrLbl.rectTransform, 144f, 2f, 114f, 16f);
                VectorResources.SetTopLeft(_reentryGuidBg.rectTransform, 264f, 3f, 42f, 14f);
                VectorResources.SetTopLeft(_reentryTrjBg.rectTransform, 310f, 3f, 36f, 14f);
            }
        }

        private void LayoutSurfaceMiniBar()
        {
            if (_surfBarBg == null) return;
            RectTransform rt = _surfBarBg.rectTransform;

            if (_variant == WidgetLayoutVariant.Vertical)
            {
                rt.anchorMin = new Vector2(0f, 0f);
                rt.anchorMax = new Vector2(1f, 0f);
                rt.pivot = new Vector2(0.5f, 1f);
                rt.anchoredPosition = new Vector2(0f, -2f);
                rt.sizeDelta = new Vector2(0f, 38f);

                VectorResources.SetTopLeft(_surfDot.rectTransform, 6f, 6f, 6f, 6f);
                VectorResources.SetTopLeft(_surfStatusLbl.rectTransform, 16f, 2f, 156f, 15f);
                VectorResources.SetTopLeft(_surfCloseBg.rectTransform, 176f, 2f, 15f, 15f);

                VectorResources.SetTopLeft(_surfPrimBg.rectTransform, 6f, 19f, 94f, 16f);
                VectorResources.SetTopLeft(_surfKscBg.rectTransform, 104f, 19f, 86f, 16f);
            }
            else if (_variant == WidgetLayoutVariant.VerticalSlim)
            {
                rt.anchorMin = new Vector2(0f, 0f);
                rt.anchorMax = new Vector2(1f, 0f);
                rt.pivot = new Vector2(0.5f, 1f);
                rt.anchoredPosition = new Vector2(0f, -2f);
                rt.sizeDelta = new Vector2(0f, 38f);

                VectorResources.SetTopLeft(_surfDot.rectTransform, 5f, 6f, 6f, 6f);
                VectorResources.SetTopLeft(_surfStatusLbl.rectTransform, 14f, 2f, 92f, 15f);
                VectorResources.SetTopLeft(_surfCloseBg.rectTransform, 109f, 2f, 14f, 15f);

                VectorResources.SetTopLeft(_surfPrimBg.rectTransform, 5f, 19f, 60f, 16f);
                VectorResources.SetTopLeft(_surfKscBg.rectTransform, 68f, 19f, 55f, 16f);
            }
            else if (_variant == WidgetLayoutVariant.HorizontalSlim)
            {
                bool avoidRightWing = Frame.IsWingOpen && !Frame.IsWingFlippedUp;
                float barW = avoidRightWing ? 470f : 640f;
                rt.anchorMin = new Vector2(0f, 0f);
                rt.anchorMax = new Vector2(0f, 0f);
                rt.pivot = new Vector2(0f, 1f);
                rt.anchoredPosition = new Vector2(0f, -2f);
                rt.sizeDelta = new Vector2(barW, 22f);

                VectorResources.SetTopLeft(_surfDot.rectTransform, 6f, 8f, 6f, 6f);
                VectorResources.SetTopLeft(_surfStatusLbl.rectTransform, 16f, 2f, barW - 186f, 18f);
                VectorResources.SetTopLeft(_surfPrimBg.rectTransform, barW - 166f, 3f, 76f, 16f);
                VectorResources.SetTopLeft(_surfKscBg.rectTransform, barW - 86f, 3f, 62f, 16f);
                VectorResources.SetTopLeft(_surfCloseBg.rectTransform, barW - 20f, 3f, 15f, 16f);
            }
            else
            {
                rt.anchorMin = new Vector2(0f, 0f);
                rt.anchorMax = new Vector2(1f, 0f);
                rt.pivot = new Vector2(0.5f, 1f);
                rt.anchoredPosition = new Vector2(0f, -2f);
                rt.sizeDelta = new Vector2(0f, 22f);

                VectorResources.SetTopLeft(_surfDot.rectTransform, 6f, 8f, 6f, 6f);
                VectorResources.SetTopLeft(_surfStatusLbl.rectTransform, 16f, 2f, 166f, 18f);
                VectorResources.SetTopLeft(_surfPrimBg.rectTransform, 186f, 3f, 74f, 16f);
                VectorResources.SetTopLeft(_surfKscBg.rectTransform, 264f, 3f, 64f, 16f);
                VectorResources.SetTopLeft(_surfCloseBg.rectTransform, 332f, 3f, 15f, 16f);
            }

            if (_surfVisualInit)
                UpdateSurfacePrimaryButtonStyle(Time.unscaledTime <= _recoverConfirmUntil);
        }

        private void ToggleExtendedWing()
        {
            bool next = !Frame.IsWingOpen;
            Frame.SetWingOpen(next);
            UpdateExtToggleVisual();
            if (_variant == WidgetLayoutVariant.HorizontalSlim)
            {
                LayoutReentryMiniBar();
                LayoutSurfaceMiniBar();
            }
        }

        private void ApplySideLayout(bool flipped)
        {
            if (_variant == WidgetLayoutVariant.HorizontalSlim)
            {
                VectorResources.SetTopLeft(_coreInnerRt, 0f, 0f, 620f, 48f);
                VectorResources.SetTopLeft(_extBtnBg.rectTransform, 622f, 5f, 14f, 38f);
                LayoutReentryMiniBar();
                LayoutSurfaceMiniBar();
            }
            else if (_variant == WidgetLayoutVariant.Vertical)
            {
                VectorResources.SetTopLeft(_coreInnerRt, 0f, 0f, 196f, 192f);
                if (flipped)
                {
                    VectorResources.SetTopLeft(_extBtnBg.rectTransform, 5f, 5f, 16f, 17f);
                    VectorResources.SetTopLeft(_flightTopRt, 24f, 5f, 166f, 18f);
                    VectorResources.SetTopLeft(_aslBg.rectTransform, 0f, 0f, 28f, 17f);
                    VectorResources.SetTopLeft(_aglBg.rectTransform, 29f, 0f, 28f, 17f);
                    VectorResources.SetTopLeft(_cfgBg.rectTransform, 59f, 0f, 19f, 17f);
                    VectorResources.SetTopLeft(_phaseTag.rectTransform, 82f, 0f, 84f, 17f);
                    _phaseTag.alignment = TextAlignmentOptions.Right;
                    _phaseTag.fontSize = 8f * VectorResources.FontScale;

                    VectorResources.SetTopLeft(_trackTopRt, 24f, 5f, 166f, 18f);
                    VectorResources.SetTopLeft(_trkName.rectTransform, 0f, 0f, 108f, 18f);
                    VectorResources.SetTopLeft(_trkState.rectTransform, 110f, 0f, 56f, 18f);
                    _trkState.alignment = TextAlignmentOptions.Right;
                }
                else
                {
                    VectorResources.SetTopLeft(_flightTopRt, 6f, 5f, 166f, 18f);
                    VectorResources.SetTopLeft(_aslBg.rectTransform, 0f, 0f, 28f, 17f);
                    VectorResources.SetTopLeft(_aglBg.rectTransform, 29f, 0f, 28f, 17f);
                    VectorResources.SetTopLeft(_cfgBg.rectTransform, 59f, 0f, 19f, 17f);
                    VectorResources.SetTopLeft(_phaseTag.rectTransform, 82f, 0f, 82f, 17f);
                    _phaseTag.alignment = TextAlignmentOptions.Right;
                    _phaseTag.fontSize = 8f * VectorResources.FontScale;

                    VectorResources.SetTopLeft(_trackTopRt, 6f, 5f, 166f, 18f);
                    VectorResources.SetTopLeft(_trkName.rectTransform, 0f, 0f, 108f, 18f);
                    VectorResources.SetTopLeft(_trkState.rectTransform, 110f, 0f, 54f, 18f);
                    _trkState.alignment = TextAlignmentOptions.Right;

                    VectorResources.SetTopLeft(_extBtnBg.rectTransform, 175f, 5f, 16f, 17f);
                }
            }
            else if (_variant == WidgetLayoutVariant.VerticalSlim)
            {
                VectorResources.SetTopLeft(_coreInnerRt, 0f, 0f, 128f, 268f);
                if (flipped)
                {
                    VectorResources.SetTopLeft(_extBtnBg.rectTransform, 4f, 5f, 15f, 16f);
                    VectorResources.SetTopLeft(_flightTopRt, 21f, 5f, 102f, 17f);
                    VectorResources.SetTopLeft(_aslBg.rectTransform, 0f, 0f, 24f, 16f);
                    VectorResources.SetTopLeft(_aglBg.rectTransform, 25f, 0f, 24f, 16f);
                    VectorResources.SetTopLeft(_cfgBg.rectTransform, 51f, 0f, 17f, 16f);
                    VectorResources.SetTopLeft(_phaseTag.rectTransform, 69f, 0f, 33f, 16f);
                    _phaseTag.alignment = TextAlignmentOptions.Right;
                    _phaseTag.fontSize = 7.4f * VectorResources.FontScale;

                    VectorResources.SetTopLeft(_trackTopRt, 21f, 5f, 102f, 17f);
                    VectorResources.SetTopLeft(_trkName.rectTransform, 0f, 0f, 66f, 17f);
                    VectorResources.SetTopLeft(_trkState.rectTransform, 68f, 0f, 34f, 17f);
                    _trkState.alignment = TextAlignmentOptions.Right;
                }
                else
                {
                    VectorResources.SetTopLeft(_flightTopRt, 5f, 5f, 102f, 17f);
                    VectorResources.SetTopLeft(_aslBg.rectTransform, 0f, 0f, 24f, 16f);
                    VectorResources.SetTopLeft(_aglBg.rectTransform, 25f, 0f, 24f, 16f);
                    VectorResources.SetTopLeft(_cfgBg.rectTransform, 51f, 0f, 17f, 16f);
                    VectorResources.SetTopLeft(_phaseTag.rectTransform, 69f, 0f, 32f, 16f);
                    _phaseTag.alignment = TextAlignmentOptions.Right;
                    _phaseTag.fontSize = 7.4f * VectorResources.FontScale;

                    VectorResources.SetTopLeft(_trackTopRt, 5f, 5f, 102f, 17f);
                    VectorResources.SetTopLeft(_trkName.rectTransform, 0f, 0f, 66f, 17f);
                    VectorResources.SetTopLeft(_trkState.rectTransform, 68f, 0f, 33f, 17f);
                    _trkState.alignment = TextAlignmentOptions.Right;

                    VectorResources.SetTopLeft(_extBtnBg.rectTransform, 109f, 5f, 15f, 16f);
                }
            }
            else
            {
                if (flipped)
                {
                    VectorResources.SetTopLeft(_extBtnBg.rectTransform, 5f, 6f, 14f, 82f);
                    VectorResources.SetTopLeft(_coreInnerRt, 20f, 0f, 332f, 94f);
                }
                else
                {
                    VectorResources.SetTopLeft(_coreInnerRt, 0f, 0f, 332f, 94f);
                    VectorResources.SetTopLeft(_extBtnBg.rectTransform, 333f, 6f, 14f, 82f);
                }
            }
            UpdateExtToggleVisual();
        }

        private void UpdateExtToggleVisual()
        {
            bool open = Frame.IsWingOpen;
            if (Frame.WingAxis == WingDockAxis.Vertical)
            {
                bool up = Frame.IsWingFlippedUp;
                _extBtnLbl.text = up ? (open ? "v" : "^") : (open ? "^" : "v");
            }
            else
            {
                bool left = Frame.IsWingFlippedLeft;
                _extBtnLbl.text = left ? (open ? "›" : "‹") : (open ? "‹" : "›");
            }
            VectorResources.SetButtonStyle(_extBtnBg, _extBtnLbl,
                open ? VectorResources.AccentFill : VectorResources.Surface1,
                open ? VectorResources.Accent : VectorResources.Line,
                open ? VectorResources.Accent : VectorResources.FgMuted);
        }

        private void SetAltRef(bool agl)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v != null)
            {
                v.altimeterDisplayState = agl ? AltimeterDisplayState.AGL : AltimeterDisplayState.ASL;
                GameEvents.OnAltimeterDisplayModeToggle.Fire(v.altimeterDisplayState);
            }
        }

        private void SetAltFormat(AltitudeFormatMode mode)
        {
            _cfg.AltitudeFormat = mode;
            _cfg.SaveAll();
            RefreshFormatButtons();
        }

        private void RefreshFormatButtons()
        {
            bool isAuto = _cfg.AltitudeFormat == AltitudeFormatMode.AutoMetric;
            VectorResources.SetButtonStyle(_fmtAutoBg, _fmtAutoLbl, isAuto ? VectorResources.Fg : VectorResources.WellBg, VectorResources.Line, isAuto ? VectorResources.WellBg : VectorResources.FgMuted);
            VectorResources.SetButtonStyle(_fmtKspBg, _fmtKspLbl, !isAuto ? VectorResources.Fg : VectorResources.WellBg, VectorResources.Line, !isAuto ? VectorResources.WellBg : VectorResources.FgMuted);
        }

        private void ApplyPreset(string name)
        {
            _cfg.PrimaryTelemetrySlots.Clear();
            _cfg.ExtendedTelemetrySlots.Clear();
            switch (name)
            {
                case "ASCENT":
                    _cfg.PrimaryTelemetrySlots.AddRange(new[] { "ap", "tap", "pe", "tpe", "dynq", "mach", "aoa", "inc", "atmeff", "mass" });
                    _cfg.ExtendedTelemetrySlots.AddRange(new[] { "twr", "critpct", "hotskin", "shmaxk", "ec" });
                    break;
                case "LAND":
                    _cfg.PrimaryTelemetrySlots.AddRange(new[] { "impt", "trjdist", "trjmaxg", "hspd", "terr", "aoa", "farld", "twr", "pe", "ec" });
                    _cfg.ExtendedTelemetrySlots.AddRange(new[] { "trjvimp", "ias", "stall", "biome", "mass" });
                    break;
                case "HEAT":
                    _cfg.PrimaryTelemetrySlots.AddRange(new[] { "critpct", "hotskin", "hotcore", "cflux", "dynq", "mach", "aoa", "impt", "trjmaxg", "shmaxk" });
                    _cfg.ExtendedTelemetrySlots.AddRange(new[] { "trjdist", "farld", "stall", "shflux", "terr" });
                    break;
                case "RDV":
                    _cfg.PrimaryTelemetrySlots.AddRange(new[] { "relinc", "csep", "tca", "phase", "ap", "pe", "per", "inc", "ecc", "ec" });
                    _cfg.ExtendedTelemetrySlots.AddRange(new[] { "sma", "lan", "argpe", "mass", "shmaxk" });
                    break;
                default: // ORBIT
                    _cfg.PrimaryTelemetrySlots.AddRange(new[] { "ap", "tap", "pe", "tpe", "inc", "ecc", "per", "sma", "lan", "argpe" });
                    _cfg.ExtendedTelemetrySlots.AddRange(new[] { "ec", "mass", "shmaxk", "shflux", "grav" });
                    break;
            }
            SyncSlotLabels();
            RebuildCustomizerLists();
        }

        private void SyncSlotLabels()
        {
            for (int i = 0; i < 10; i++)
            {
                bool has = i < _cfg.PrimaryTelemetrySlots.Count;
                _pKeys[i].text = has ? KerBridge.GetDef(_cfg.PrimaryTelemetrySlots[i]).ShortLabel : string.Empty;
                if (!has) _pVals[i].text = string.Empty;
            }
            for (int i = 0; i < 5; i++)
            {
                bool has = i < _cfg.ExtendedTelemetrySlots.Count;
                _eKeys[i].text = has ? KerBridge.GetDef(_cfg.ExtendedTelemetrySlots[i]).ShortLabel : string.Empty;
                if (!has) _eVals[i].text = string.Empty;
            }
        }

        private void RebuildCustomizerLists()
        {
            VectorResources.SetButtonStyle(_tabPrimBg, _tabPrimLbl, _editPrimary ? VectorResources.Accent : VectorResources.WellBg, VectorResources.Line, _editPrimary ? VectorResources.WellBg : VectorResources.FgMuted);
            VectorResources.SetButtonStyle(_tabExtBg, _tabExtLbl, !_editPrimary ? VectorResources.Accent : VectorResources.WellBg, VectorResources.Line, !_editPrimary ? VectorResources.WellBg : VectorResources.FgMuted);
            RefreshFormatButtons();

            for (int i = 0; i < 6; i++)
            {
                bool sel = _catIds[i] == _activeCat;
                VectorResources.SetButtonStyle(_catBgs[i], _catLbls[i], sel ? VectorResources.Fg : VectorResources.WellBg, VectorResources.Line, sel ? VectorResources.WellBg : VectorResources.FgMuted);
            }

            List<string> list = _editPrimary ? _cfg.PrimaryTelemetrySlots : _cfg.ExtendedTelemetrySlots;
            int max = _editPrimary ? 10 : 5;
            _slotCountLbl.text = $"SLOTS {list.Count}/{max}";

            ClearChildren(_catContent);
            for (int i = 0; i < KerBridge.Catalog.Length; i++)
            {
                var def = KerBridge.Catalog[i];
                if (def.Category != _activeCat) continue;
                bool added = list.Contains(def.Id);
                string capId = def.Id;

                var btn = VectorResources.CreateButton("CatItem_" + def.Id, _catContent, def.DisplayName + (added ? "  ✓" : "  +"), 8.5f, () =>
                {
                    int idx = list.IndexOf(capId);
                    if (idx >= 0) { if (list.Count > 1) list.RemoveAt(idx); }
                    else if (list.Count < max) list.Add(capId);
                    else list[max - 1] = capId;
                    SyncSlotLabels();
                    RebuildCustomizerLists();
                }, out var bg, out var lbl);

                lbl.alignment = TextAlignmentOptions.MidlineLeft;
                VectorResources.Stretch(lbl.rectTransform, 6f, 0f, 6f, 0f);
                var le = btn.gameObject.AddComponent<UnityEngine.UI.LayoutElement>();
                le.preferredHeight = 22f;
                VectorResources.SetButtonStyle(bg, lbl,
                    added ? VectorResources.AccentFill : VectorResources.Surface1,
                    added ? VectorResources.Accent : VectorResources.Line,
                    added ? VectorResources.Accent : VectorResources.Fg);
            }

            ClearChildren(_actContent);
            for (int i = 0; i < list.Count; i++)
            {
                int idx = i;
                var def = KerBridge.GetDef(list[i]);
                var row = VectorResources.CreatePanel("ActSlot_" + i, _actContent, VectorResources.WellBg, VectorResources.Line, 1f, false);
                var le = row.gameObject.AddComponent<UnityEngine.UI.LayoutElement>();
                le.preferredHeight = 22f;

                var nameTxt = VectorResources.CreateText("N", row.transform, def.DisplayName, 8.5f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Normal, true);
                VectorResources.Stretch(nameTxt.rectTransform, 6f, 0f, 54f, 0f);

                VectorResources.CreateButton("Up", row.transform, "^", 8.5f, () => { if (idx > 0) { Swap(list, idx, idx - 1); SyncSlotLabels(); RebuildCustomizerLists(); } }, out var uBg, out _);
                VectorResources.SetTopLeft(uBg.rectTransform, 136f, 3f, 16f, 16f);

                VectorResources.CreateButton("Dn", row.transform, "v", 8f, () => { if (idx < list.Count - 1) { Swap(list, idx, idx + 1); SyncSlotLabels(); RebuildCustomizerLists(); } }, out var dBg, out _);
                VectorResources.SetTopLeft(dBg.rectTransform, 154f, 3f, 16f, 16f);

                VectorResources.CreateButton("Rm", row.transform, "×", 9f, () => { if (list.Count > 1) { list.RemoveAt(idx); SyncSlotLabels(); RebuildCustomizerLists(); } }, out var rBg, out var rLbl);
                VectorResources.SetButtonStyle(rBg, rLbl, Color.clear, Color.clear, VectorResources.FgMuted);
                VectorResources.SetTopLeft(rBg.rectTransform, 172f, 3f, 16f, 16f);
            }
        }

        private static void Swap(List<string> l, int a, int b) { string tmp = l[a]; l[a] = l[b]; l[b] = tmp; }
        private static void ClearChildren(Transform t)
        {
            for (int i = t.childCount - 1; i >= 0; i--) UnityEngine.Object.Destroy(t.GetChild(i).gameObject);
        }

        public void UpdateFrame(Vessel vessel, bool isTrackingStation)
        {
            if (!Frame.gameObject.activeInHierarchy) return;
            if (Time.unscaledTime < _nextUpdateTime) return;
            _nextUpdateTime = Time.unscaledTime + 0.08f; // ~12.5 Hz

            // In Tracking Station, inspect PlanetariumCamera.fetch.target.vessel
            Orbit obt = null;
            if (isTrackingStation)
            {
                vessel = PlanetariumCamera.fetch?.target?.vessel;
                if (vessel == null) return;
                obt = vessel.orbit;
                _flightTopGroup.SetActive(false);
                _trackTopGroup.SetActive(true);
                _trkName.text = vessel.vesselName;
                _trkState.text = vessel.situation.ToString().ToUpperInvariant();
            }
            else
            {
                if (vessel == null) return;
                obt = vessel.orbit;
                _flightTopGroup.SetActive(true);
                _trackTopGroup.SetActive(false);

                _far?.Poll(vessel);
                _trj?.Poll(vessel);

                bool isAgl = vessel.altimeterDisplayState == AltimeterDisplayState.AGL;
                VectorResources.SetButtonStyle(_aslBg, _aslLbl, !isAgl ? VectorResources.Fg : VectorResources.WellBg, VectorResources.Line, !isAgl ? VectorResources.WellBg : VectorResources.FgMuted);
                VectorResources.SetButtonStyle(_aglBg, _aglLbl, isAgl ? VectorResources.Fg : VectorResources.WellBg, VectorResources.Line, isAgl ? VectorResources.WellBg : VectorResources.FgMuted);

                bool inAtmo = vessel.mainBody != null && vessel.mainBody.atmosphere && vessel.altitude < vessel.mainBody.atmosphereDepth;
                if (inAtmo)
                {
                    if (_far != null && _far.IsInstalled && _far.HasValidData && _far.Status >= FarFlightStatus.MinorStall)
                    {
                        _phaseTag.text = "STALL";
                        _phaseTag.color = _far.Status == FarFlightStatus.MajorStall ? VectorResources.Danger : VectorResources.Amber;
                    }
                    else
                    {
                        _fmt.Clear(); _fmt.Append('M'); _fmt.AppendFixed(vessel.mach, 2); _fmt.Commit(_phaseTag);
                        _phaseTag.color = VectorResources.Amber;
                    }
                }
                else
                {
                    _phaseTag.text = vessel.situation == Vessel.Situations.ORBITING ? "ORB" : "VAC";
                    _phaseTag.color = VectorResources.Accent;
                }
            }

            // Altitude hero (AUTO or Stock KSP format)
            double alt = (!isTrackingStation && vessel.altimeterDisplayState == AltimeterDisplayState.AGL)
                ? vessel.radarAltitude : vessel.altitude;
            string unit = _fmt.FormatAltitudeNumber(alt, _cfg.AltitudeFormat == AltitudeFormatMode.StockKsp);
            _fmt.Commit(_altNum);
            _altUnit.text = unit;

            // VSI bar + readout
            double vsi = vessel.verticalSpeed;
            _fmt.Clear();
            _fmt.AppendFixed(vsi, 1, false, true);
            _fmt.Append(" m/s");
            _fmt.Commit(_vsiVal);
            _vsiVal.color = vsi > 0.5 ? VectorResources.Ok : (vsi < -15.0 ? VectorResources.Danger : (vsi < -0.5 ? VectorResources.Amber : VectorResources.Fg2));

            float logFrac = Mathf.Min(1f, (float)(Math.Log10(1.0 + Math.Abs(vsi)) / 3.2)) * 0.5f;
            if (vsi >= 0.0)
            {
                _vsiBar.ProgressStart = 0.5f;
                _vsiBar.ProgressEnd = 0.5f + logFrac;
                _vsiBar.ProgressColor = VectorResources.Ok;
            }
            else
            {
                _vsiBar.ProgressStart = 0.5f - logFrac;
                _vsiBar.ProgressEnd = 0.5f;
                _vsiBar.ProgressColor = vsi < -15.0 ? VectorResources.Danger : VectorResources.Amber;
            }
            _vsiBar.SetVerticesDirty();

            if (vessel.mainBody != null) _bodyLbl.text = vessel.mainBody.displayName.Split('^')[0].ToUpperInvariant();

            // Request ONLY active KER processors & fill customizable slots
            _ker.RequestActiveProcessors(_cfg.PrimaryTelemetrySlots, _cfg.ExtendedTelemetrySlots, Frame.IsWingOpen);

            for (int i = 0; i < 10 && i < _cfg.PrimaryTelemetrySlots.Count; i++)
            {
                var sample = _ker.FormatField(_cfg.PrimaryTelemetrySlots[i], vessel, obt, _fmt);
                _fmt.Commit(_pVals[i]);
                _pVals[i].color = sample.ValueColor;
            }

            if (Frame.IsWingOpen)
            {
                for (int i = 0; i < 5 && i < _cfg.ExtendedTelemetrySlots.Count; i++)
                {
                    var sample = _ker.FormatField(_cfg.ExtendedTelemetrySlots[i], vessel, obt, _fmt);
                    _fmt.Commit(_eVals[i]);
                    _eVals[i].color = sample.ValueColor;
                }
            }

            UpdateReentryMiniBar(vessel, obt, isTrackingStation);
            UpdateSurfaceMiniBar(vessel, isTrackingStation);
        }

        private void UpdateSurfaceMiniBar(Vessel vessel, bool isTrackingStation)
        {
            if (_surfBarBg == null) return;

            if (vessel == null || isTrackingStation)
            {
                if (_surfBarBg.gameObject.activeSelf) _surfBarBg.gameObject.SetActive(false);
                return;
            }

            // Reset temporary dismiss on vessel change or liftoff
            if (vessel.id != _surfVesselId)
            {
                _surfVesselId = vessel.id;
                _surfDismissed = false;
                _recoverConfirmUntil = 0f;
            }
            if (!vessel.LandedOrSplashed)
            {
                _surfDismissed = false;
                _recoverConfirmUntil = 0f;
            }

            // Auto-show ONLY after landing/splashing (keeps PRELAUNCH on launchpad clean!) once stopped (< 0.5 m/s)
            bool landedAfterFlight = vessel.situation == Vessel.Situations.LANDED || vessel.situation == Vessel.Situations.SPLASHED;
            bool canLeaveKsc = HighLogic.CurrentGame != null && HighLogic.CurrentGame.Parameters.Flight.CanLeaveToSpaceCenter;
            bool show = landedAfterFlight && !_surfDismissed && !Frame.IsEditMode && !FlightDriver.Pause &&
                        canLeaveKsc && vessel.srfSpeed < 0.5 &&
                        (_reentryBarBg == null || !_reentryBarBg.gameObject.activeSelf);

            if (_surfBarBg.gameObject.activeSelf != show)
            {
                _surfBarBg.gameObject.SetActive(show);
                if (!show) _recoverConfirmUntil = 0f;
            }
            if (!show) return;

            bool canRec = CanRecoverVessel(vessel);
            if (!_surfVisualInit || canRec != _surfCanRecover)
            {
                _surfCanRecover = canRec;
                _recoverConfirmUntil = 0f;
                ApplySurfaceBarOpacity();
                Color dotCol = canRec ? VectorResources.Ok : VectorResources.Accent;
                if (_surfDot.FillColor != dotCol)
                {
                    _surfDot.FillColor = dotCol;
                    _surfDot.SetVerticesDirty();
                }
            }

            bool confirming = _surfCanRecover && Time.unscaledTime <= _recoverConfirmUntil;
            if (!_surfVisualInit || _lastSurfRecoverMode != _surfCanRecover || _lastSurfConfirming != confirming)
                UpdateSurfacePrimaryButtonStyle(confirming);

            // Hide Tracking button on non-home bodies if Tracking Station exit is disabled
            bool showPrim = _surfCanRecover || (HighLogic.CurrentGame != null && HighLogic.CurrentGame.Parameters.Flight.CanLeaveToTrackingStation);
            if (_surfPrimBg.gameObject.activeSelf != showPrim)
                _surfPrimBg.gameObject.SetActive(showPrim);

            _fmt.Clear();
            _fmt.Append(vessel.situation == Vessel.Situations.SPLASHED ? "SPLASHED" : "LANDED");
            if (_variant != WidgetLayoutVariant.VerticalSlim && vessel.mainBody != null)
            {
                string bodyName = vessel.mainBody.displayName;
                if (!string.IsNullOrEmpty(bodyName))
                {
                    _fmt.Append(" · ");
                    for (int i = 0; i < bodyName.Length && bodyName[i] != '^'; i++)
                        _fmt.Append(char.ToUpperInvariant(bodyName[i]));
                }
            }
            _fmt.Commit(_surfStatusLbl);
        }

        private void UpdateReentryMiniBar(Vessel vessel, Orbit obt, bool isTrackingStation)
        {
            if (_reentryBarBg == null) return;

            bool popupOpen = _isReentryPopupOpen != null && _isReentryPopupOpen();
            bool inAtmo = vessel != null && vessel.mainBody != null && vessel.mainBody.atmosphere && vessel.altitude < vessel.mainBody.atmosphereDepth;
            bool subAtmoPe = obt != null && vessel != null && vessel.mainBody != null &&
                             (vessel.mainBody.atmosphere ? obt.PeA < vessel.mainBody.atmosphereDepth : obt.PeA < 0.0);

            bool show = !isTrackingStation && !Frame.IsEditMode && !popupOpen &&
                        vessel != null && !vessel.LandedOrSplashed && !vessel.isEVA &&
                        _trj != null && _trj.IsInstalled && _trj.HasImpact &&
                        (inAtmo || subAtmoPe || _trj.HasTarget);

            if (_reentryBarBg.gameObject.activeSelf != show)
                _reentryBarBg.gameObject.SetActive(show);
            if (!show) return;

            _fmt.Clear(); _fmt.Append("IMP "); _fmt.AppendDurationCompact(_trj.TimeTillImpact); _fmt.Commit(_reentryImpLbl);
            _reentryImpLbl.color = _trj.TimeTillImpact < 60.0 ? VectorResources.Amber : VectorResources.Fg;

            _fmt.Clear(); _fmt.AppendFixed(_trj.MaxGForce, 1); _fmt.Append('G'); _fmt.Commit(_reentryPeakLbl);
            Color gCol = _trj.MaxGForce > 5.5f ? VectorResources.Danger : (_trj.MaxGForce > 3.2f ? VectorResources.Amber : VectorResources.Ok);
            _reentryPeakLbl.color = gCol;
            Color dotCol = _trj.HasTarget && _trj.TargetDistMeters < 1000.0 ? VectorResources.Ok : gCol;
            if (_reentryDot.FillColor != dotCol)
            {
                _reentryDot.FillColor = dotCol;
                _reentryDot.SetVerticesDirty();
            }

            _fmt.Clear();
            if (_trj.HasTarget)
            {
                _fmt.Append("ERR ");
                double m = _trj.TargetDistMeters;
                if (m < 1000.0) { _fmt.AppendFixed(m, 0); _fmt.Append(" m"); }
                else if (m < 1e6) { _fmt.AppendFixed(m / 1000.0, 2); _fmt.Append(" km"); }
                else { _fmt.AppendFixed(m / 1e6, 2); _fmt.Append(" Mm"); }
                _reentryErrLbl.color = m < 1000.0 ? VectorResources.Ok : (m < 10000.0 ? VectorResources.Amber : VectorResources.Fg2);
            }
            else if (_far != null && _far.IsInstalled && _far.HasValidData && inAtmo)
            {
                _fmt.Append("AoA "); _fmt.AppendFixed(_far.AoA, 1, false, true); _fmt.Append("° · L/D "); _fmt.AppendFixed(_far.LiftToDrag, 1);
                _reentryErrLbl.color = _far.Status >= FarFlightStatus.MinorStall ? VectorResources.Danger : VectorResources.Fg2;
            }
            else if (inAtmo && vessel.dynamicPressurekPa > 0.02 && vessel.srfSpeed > 10.0)
            {
                _ker.PollStockAero(vessel);
                _fmt.Append("AoA "); _fmt.AppendFixed(_ker.StockAoADeg, 1, false, true); _fmt.Append("° · L/D "); _fmt.AppendFixed(_ker.StockLiveLD, 2);
                _reentryErrLbl.color = VectorResources.Fg2;
            }
            else
            {
                _fmt.Append(_trj.IsAtmoImpact ? "ATMO ENTRY" : "SURFACE IMP");
                _reentryErrLbl.color = VectorResources.FgMuted;
            }
            _fmt.Commit(_reentryErrLbl);

            bool canGuid = _getCanTrjGuid != null && _getCanTrjGuid();
            if (_reentryGuidBg.gameObject.activeSelf != canGuid)
                _reentryGuidBg.gameObject.SetActive(canGuid);
            if (canGuid)
            {
                bool gOn = _getTrjGuidActive != null && _getTrjGuidActive();
                VectorResources.SetButtonStyle(_reentryGuidBg, _reentryGuidLbl,
                    gOn ? VectorResources.OkFill : VectorResources.Surface1,
                    gOn ? VectorResources.Ok : VectorResources.Line,
                    gOn ? VectorResources.Ok : VectorResources.Fg2);
            }
        }
    }
}
