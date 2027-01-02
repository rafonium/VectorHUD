using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using VectorHUD.Core;
using VectorHUD.Integrations;
using VectorHUD.Rendering;
using VectorHUD.Windowing;

namespace VectorHUD.Widgets
{
    /// <summary>
    /// Fixed-Height Header-Draggable NASA Deorbit & Entry Energy Management Popup (428x276):
    /// - 5 task-focused tabs: PLAN (3-step Deorbit + Maneuver Synergy) | ENERGY (Live Altitude-Velocity Corridor + FNPEG S-Turn)
    ///   | IMP (Impact & FAR Flaps) | DSC (Auto-Energy / 4-Band AoA Curve) | ADV (Manual Target + Solver Tuning).
    /// - Zero spin arrows, zero filler copy, zero layout drift, 0 B/frame steady-state text updates via ZeroAllocFormatter.
    /// </summary>
    public sealed class ReentryPopup
    {
        private readonly TrajectoriesBridge _trj;
        private readonly FarBridge _far;
        private readonly VectorHudSettings _cfg;
        private readonly VesselDeltaVProvider _dv;
        private readonly MoarConicsBridge _mc;
        private readonly MechJebManeuverBridge _mnv;
        private readonly PopupFrame _popup;
        private readonly ZeroAllocFormatter _fmt = new ZeroAllocFormatter(96);

        private Func<bool> _getTrjGuidActive;
        private Func<bool> _getTrjGuidArmed;
        private Func<bool> _getCanTrjGuid;
        private Action _onToggleTrjGuid;
        private Action _onArmAutoGuid;
        private Func<ReentryBankController> _getBankCtrl;
        private Func<TaemHacController> _getTaemCtrl;
        private Func<StarshipLandingController> _getStarshipCtrl;
        private Func<ReentryRcsSupervisor> _getRcsSup;
        private Func<PlaneModeController> _getPlaneMode;
        private Action _onBankConfigChanged;
        private Action _onManualFlip;
        private Action<int?> _onOpenPlanner;

        public bool IsOpen => _popup.IsOpen;
        public bool IsPickingOnMap => _pickingOnMap;
        public event Action OnVisibilityChanged;

        // Header (5 tabs: PLAN | ENERGY | IMP | DSC | ADV)
        private readonly VectorRectGraphic[] _tabBgs = new VectorRectGraphic[5];
        private readonly TextMeshProUGUI[] _tabLbls = new TextMeshProUGUI[5];
        private readonly GameObject[] _panes = new GameObject[5];
        private VectorRectGraphic _hdrMapBg, _hdrFltBg;
        private TextMeshProUGUI _hdrMapLbl, _hdrFltLbl;
        private int _activeTab;

        // TAB 0: PLAN (3-step NASA Deorbit & Energy Synergy)
        private VectorRectGraphic _pickMapBg, _siteApplyBg, _searchModeBg, _dvModeBg, _maxNodesBg, _fCompBg;
        private TextMeshProUGUI _pickMapLbl, _siteApplyLbl, _planTgtCoordLbl, _searchModeLbl, _dvModeLbl, _maxNodesLbl, _passLbl, _fCompLbl;
        private readonly VectorRectGraphic[] _clsBgs = new VectorRectGraphic[3];
        private readonly TextMeshProUGUI[] _clsLbls = new TextMeshProUGUI[3];
        private TMP_InputField _inpBudgetDv, _inpMaxAoA, _inpMaxG, _inpMaxOrbits, _inpTaemKm;
        private TextMeshProUGUI _aoaInputLbl;
        private VectorRectGraphic _btnComputeBg, _btnPlotBg, _btnPlotExecBg, _planStatusBg;
        private TextMeshProUGUI _btnComputeLbl, _btnPlotLbl, _btnPlotExecLbl, _planStatusLbl, _planHeadlineLbl;
        private TextMeshProUGUI _planCorrVal, _planPeakGVal, _planHeatVal, _planMissVal;
        private TextMeshProUGUI _planRevLineLbl, _planPolarLineLbl;

        private readonly List<LandingSitePreset> _sitePresets = new List<LandingSitePreset>();
        private int _sitePresetIdx;
        private int _siteBodyIdx = -1;
        private bool _pickingOnMap;
        private string _plotFeedback;
        private float _plotFeedbackUntil;

        // TAB 1: ENERGY (NASA Altitude-Velocity Corridor + Live FNPEG S-Turn)
        private VectorRectGraphic _modeDirBg, _modeSTurnBg, _guidPhaseBg, _nextFlipBg, _flipBg, _fptBg;
        private TextMeshProUGUI _modeDirLbl, _modeSTurnLbl, _guidPhaseLbl, _nextFlipLbl, _flipLbl, _fptLbl;
        private VectorEnergyCorridorGraphic _corridorChart;
        private VectorBankCorridorGraphic _bankGauge;
        private TextMeshProUGUI _gaugeTopTag, _gaugeBotTag, _gaugeBankLbl, _gaugeCorrLbl;
        private TextMeshProUGUI _enAoALbl, _enErrLbl, _enHeatLbl, _enBiasLbl;
        private VectorRectGraphic _liftPolBg, _autoAoABg, _biasEnBg, _aoaModBg, _autoRcsBg;
        private TextMeshProUGUI _liftPolLbl, _autoAoALbl, _biasEnLbl, _aoaModLbl, _autoRcsLbl;
        private VectorRectGraphic _taemEnBg, _rwyEndBg, _autoBrkBg, _handoffBg;
        private TextMeshProUGUI _taemEnLbl, _rwyEndLbl, _autoBrkLbl, _handoffLbl;
        private TMP_InputField _inpGsDeg, _inpRwyHdg;
        private TMP_InputField _inpMaxBank, _inpCorr, _inpRollRate, _inpCutMach, _inpFixBank;

        // TAB 2: IMP (Impact & FAR)
        private TextMeshProUGUI _impCoordLbl, _impTimeVal, _impPeakGVal, _impVertVal, _impHorizVal;
        private TextMeshProUGUI _tgtHdrInfo, _tgtDistVal, _tgtNsVal, _tgtEwVal;
        private VectorRectGraphic _btnFixedBg, _btnFullBg, _btnCacheBg, _btnRecalcBg;
        private TextMeshProUGUI _btnFixedLbl, _btnFullLbl, _btnCacheLbl, _btnRecalcLbl;
        private TextMeshProUGUI _aeroLineLbl;
        private VectorRectGraphic _farFlapDnBg, _farFlapUpBg, _farSplBg;
        private TextMeshProUGUI _farFlapDnLbl, _farFlapUpLbl, _farSplLbl;

        // TAB 3: DSC (Descent Profile Curve)
        private VectorRectGraphic _dscAutoBg, _dscManualBg, _btnRetroAllBg, _btnProAllBg;
        private TextMeshProUGUI _dscAutoLbl, _dscManualLbl, _btnRetroAllLbl, _btnProAllLbl;
        private VectorDescentCurveGraphic _descentCurve;
        private readonly TMP_InputField[] _bandInputs = new TMP_InputField[4];
        private readonly VectorRectGraphic[] _bandModeBgs = new VectorRectGraphic[4];
        private readonly TextMeshProUGUI[] _bandModeLbls = new TextMeshProUGUI[4];
        private readonly VectorRectGraphic[] _bandGradeBgs = new VectorRectGraphic[4];
        private readonly TextMeshProUGUI[] _bandGradeLbls = new TextMeshProUGUI[4];

        // TAB 4: ADV (Manual Coords + Solver Config)
        private TMP_InputField _inpLat, _inpLon;
        private TextMeshProUGUI _cfgEngineVal, _cfgAeroVal, _cfgSolveVal, _cfgErrVal;
        private VectorRectGraphic _cfgCacheBg, _cfgAutoBg, _cfgDefRetBg;
        private TextMeshProUGUI _cfgCacheLbl, _cfgAutoLbl, _cfgDefRetLbl;
        private readonly double[] _dtPresets = { 0.5, 1.0, 1.5, 2.5, 4.0 };
        private readonly VectorRectGraphic[] _dtBgs = new VectorRectGraphic[5];
        private readonly TextMeshProUGUI[] _dtLbls = new TextMeshProUGUI[5];
        private readonly VectorRectGraphic[] _patchBgs = new VectorRectGraphic[4];
        private readonly TextMeshProUGUI[] _patchLbls = new TextMeshProUGUI[4];

        // Footer
        private VectorRectGraphic _statusDot, _footGuidBg, _footToggleBg;
        private TextMeshProUGUI _statusLbl, _footGuidLbl, _footToggleLbl;

        private float _nextPoll;

        public ReentryPopup(
            Transform canvasRoot,
            TrajectoriesBridge trj,
            FarBridge far,
            VectorHudSettings cfg,
            VesselDeltaVProvider dv = null,
            MoarConicsBridge mc = null,
            MechJebManeuverBridge mnv = null,
            Transform embeddedHost = null,
            Action onRequestHostShow = null,
            Action onRequestHostHide = null)
        {
            _trj = trj;
            _far = far;
            _cfg = cfg;
            _dv = dv;
            _mc = mc;
            _mnv = mnv;
            if (embeddedHost != null)
            {
                _popup = PopupFrame.CreateEmbedded("ReentryTrajectories", embeddedHost, 436f, 278f, 24f, 26f);
                VectorResources.SetTopLeft(_popup.RootRect, 0f, 0f, 436f, 278f);
                _popup.OnRequestHostShow = onRequestHostShow;
                _popup.OnRequestHostHide = onRequestHostHide;
            }
            else
            {
                _popup = PopupFrame.Create("ReentryTrajectories", canvasRoot, 428f, 276f, 24f, 26f);
                _popup.OnClosed += () =>
                {
                    _pickingOnMap = false;
                    OnVisibilityChanged?.Invoke();
                };
            }

            BuildHeader();
            BuildBody();
            BuildFooter();
            SwitchTab(0);
        }

        public void RefreshNow() => SyncFromBridge(FlightGlobals.ActiveVessel, true);
        public void OnHostHidden() => _pickingOnMap = false;

        public void BindTrjGuidance(
            Func<bool> isActive,
            Func<bool> canUse,
            Action onToggle,
            Func<ReentryBankController> getBankCtrl = null,
            Action onBankConfigChanged = null,
            Action onManualFlip = null,
            Action<int?> onOpenPlanner = null,
            Func<bool> isArmed = null,
            Action onArmAutoGuid = null,
            Func<TaemHacController> getTaemCtrl = null,
            Func<PlaneModeController> getPlaneMode = null,
            Func<StarshipLandingController> getStarshipCtrl = null,
            Func<ReentryRcsSupervisor> getRcsSup = null)
        {
            _getTrjGuidActive = isActive;
            _getTrjGuidArmed = isArmed;
            _getCanTrjGuid = canUse;
            _onToggleTrjGuid = onToggle;
            _onArmAutoGuid = onArmAutoGuid;
            _getBankCtrl = getBankCtrl;
            _getTaemCtrl = getTaemCtrl;
            _getPlaneMode = getPlaneMode;
            _getStarshipCtrl = getStarshipCtrl;
            _getRcsSup = getRcsSup;
            _onBankConfigChanged = onBankConfigChanged;
            _onManualFlip = onManualFlip;
            _onOpenPlanner = onOpenPlanner;
            RefreshGuidFooterButton();
        }

        public void Toggle()
        {
            if (_popup.IsOpen) _popup.Hide();
            else
            {
                _popup.Show();
                SyncFromBridge(FlightGlobals.ActiveVessel, true);
                OnVisibilityChanged?.Invoke();
            }
        }

        public void Show()
        {
            if (!_popup.IsOpen)
            {
                _popup.Show();
                SyncFromBridge(FlightGlobals.ActiveVessel, true);
                OnVisibilityChanged?.Invoke();
            }
        }

        public void OpenOnTab(int tabIndex)
        {
            Show();
            SwitchTab(Mathf.Clamp(tabIndex, 0, 4));
        }

        public void UpdateFrame(Vessel v)
        {
            if (_pickingOnMap)
                HandleMapPickInput(v);

            if (!_popup.IsOpen || v == null) return;
            if (Time.unscaledTime < _nextPoll) return;
            _nextPoll = Time.unscaledTime + 0.14f; // ~7 Hz
            SyncFromBridge(v, false);
        }

        private void HandleMapPickInput(Vessel v)
        {
            if (Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1) || !MapView.MapIsEnabled)
            {
                _pickingOnMap = false;
                SyncFromBridge(v, true);
                return;
            }

            if (Input.GetMouseButtonDown(0))
            {
                if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
                    return;

                if (_trj.TryPickTargetFromMapClick(Input.mousePosition, v, out _, out _, out _))
                {
                    _pickingOnMap = false;
                    SyncFromBridge(v, true);
                }
            }
        }

        private void ToggleMapPickMode()
        {
            if (_pickingOnMap)
            {
                _pickingOnMap = false;
                SyncFromBridge(FlightGlobals.ActiveVessel, true);
                return;
            }

            if (!MapView.MapIsEnabled)
                MapView.EnterMapView();
            _pickingOnMap = true;
            SyncFromBridge(FlightGlobals.ActiveVessel, true);
        }

        // ==================== HEADER & FRAME ====================
        private void BuildHeader()
        {
            Transform h = _popup.HeaderRect;
            bool emb = _popup.IsEmbedded;

            if (!emb)
            {
                var title = VectorResources.CreateText("Title", h, "REENTRY", 8.4f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Bold);
                VectorResources.SetTopLeft(title.rectTransform, 7f, 5f, 48f, 14f);
            }

            string[] tabs = { "PLAN", "ENERGY", "IMP", "DSC", "ADV" };
            float[] widths = emb ? new[] { 46f, 56f, 38f, 40f, 40f } : new[] { 38f, 48f, 32f, 34f, 34f };
            float tx = emb ? 8f : 58f;
            float gap = emb ? 4f : 2f;
            for (int i = 0; i < 5; i++)
            {
                int idx = i;
                VectorResources.CreateButton("RT_" + i, h, tabs[i], 7.3f, () => SwitchTab(idx), out _tabBgs[i], out _tabLbls[i]);
                VectorResources.SetTopLeft(_tabBgs[i].rectTransform, tx, 4f, widths[i], 16f);
                tx += widths[i] + gap;
            }

            float mapX = emb ? 342f : 316f;
            float fltX = emb ? 387f : 357f;
            float mfW = emb ? 41f : 38f;
            VectorResources.CreateButton("HdrMap", h, "MAP", 7.2f, () =>
            {
                _trj.DisplayTrajectories = !_trj.DisplayTrajectories;
                SyncFromBridge(FlightGlobals.ActiveVessel, true);
                OnVisibilityChanged?.Invoke();
            }, out _hdrMapBg, out _hdrMapLbl);
            VectorResources.SetTopLeft(_hdrMapBg.rectTransform, mapX, 4f, mfW, 16f);

            VectorResources.CreateButton("HdrFlt", h, "FLT", 7.2f, () =>
            {
                _trj.DisplayInFlight = !_trj.DisplayInFlight;
                SyncFromBridge(FlightGlobals.ActiveVessel, true);
            }, out _hdrFltBg, out _hdrFltLbl);
            VectorResources.SetTopLeft(_hdrFltBg.rectTransform, fltX, 4f, mfW, 16f);
        }

        private void BuildBody()
        {
            float sidePad = _popup.IsEmbedded ? 10f : 6f;
            VectorResources.Stretch(_popup.BodyRect, sidePad, 29f, sidePad, 31f); // Exact 416 x 218 internal canvas

            for (int i = 0; i < 5; i++)
            {
                _panes[i] = VectorResources.CreateUIObject("Pane_" + i, _popup.BodyRect);
                VectorResources.Stretch(_panes[i].GetComponent<RectTransform>());
            }

            BuildPlanPane(_panes[0].transform);
            BuildEnergyPane(_panes[1].transform);
            BuildImpactPane(_panes[2].transform);
            BuildDescentPane(_panes[3].transform);
            BuildAdvPane(_panes[4].transform);
        }

        private void BuildFooter()
        {
            Transform f = _popup.FooterRect;
            float dx = _popup.IsEmbedded ? 8f : 0f;

            _statusDot = VectorResources.CreatePanel("SDot", f, VectorResources.FgDim, Color.clear, 0f);
            VectorResources.SetTopLeft(_statusDot.rectTransform, 8f, 10f, 6f, 6f);

            _statusLbl = VectorResources.CreateText("SLbl", f, "--", 8.0f, VectorResources.Fg2, TextAlignmentOptions.Left, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_statusLbl.rectTransform, 19f, 5f, 230f + dx, 16f);

            VectorResources.CreateButton("FootGuid", f, "GUID", 7.8f, () =>
            {
                _onToggleTrjGuid?.Invoke();
                RefreshGuidFooterButton();
            }, out _footGuidBg, out _footGuidLbl);
            VectorResources.SetTopLeft(_footGuidBg.rectTransform, 254f + dx, 4f, 66f, 18f);
            _footGuidBg.gameObject.SetActive(false);

            VectorResources.CreateButton("FootToggle", f, "TRAJ ON", 8.0f, () =>
            {
                _trj.DisplayTrajectories = !_trj.DisplayTrajectories;
                SyncFromBridge(FlightGlobals.ActiveVessel, true);
                OnVisibilityChanged?.Invoke();
            }, out _footToggleBg, out _footToggleLbl);
            VectorResources.SetTopLeft(_footToggleBg.rectTransform, 324f + dx, 4f, 96f, 18f);
        }

        // ==================== TAB 0: PLAN (3-Step Deorbit & Energy Planner) ====================
        private void BuildPlanPane(Transform p)
        {
            // Row 1 (y=0..24): Target Selector Strip
            var tgtBar = VectorResources.CreatePanel("PlanTgtBar", p, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(tgtBar.rectTransform, 0f, 0f, 416f, 24f);

            VectorResources.CreateButton("PickMap", tgtBar.transform, "PICK MAP", 7.2f, ToggleMapPickMode, out _pickMapBg, out _pickMapLbl);
            VectorResources.SetTopLeft(_pickMapBg.rectTransform, 4f, 3f, 64f, 18f);

            VectorResources.CreateButton("SitePrev", tgtBar.transform, "<", 8.5f, () => CycleSitePreset(-1), out var spBg, out _);
            VectorResources.SetTopLeft(spBg.rectTransform, 71f, 3f, 17f, 18f);

            VectorResources.CreateButton("SiteApply", tgtBar.transform, "SET: KSC PAD", 7.1f, ApplySelectedSitePreset, out _siteApplyBg, out _siteApplyLbl);
            VectorResources.SetTopLeft(_siteApplyBg.rectTransform, 90f, 3f, 142f, 18f);

            VectorResources.CreateButton("SiteNext", tgtBar.transform, ">", 8.5f, () => CycleSitePreset(+1), out var snBg, out _);
            VectorResources.SetTopLeft(snBg.rectTransform, 234f, 3f, 17f, 18f);

            _planTgtCoordLbl = VectorResources.CreateText("PTgtC", tgtBar.transform, "NO TARGET", 7.2f, VectorResources.FgMuted, TextAlignmentOptions.Right, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_planTgtCoordLbl.rectTransform, 255f, 5f, 118f, 14f);

            VectorResources.CreateButton("PlanClr", tgtBar.transform, "CLR", 7.0f, () =>
            {
                _pickingOnMap = false;
                _trj.ClearTarget();
                _trj.ClearDeorbitPlan();
                SyncFromBridge(FlightGlobals.ActiveVessel, true);
            }, out var clrBg, out var clrLbl);
            VectorResources.SetButtonStyle(clrBg, clrLbl, VectorResources.DangerFill, new Color(0.937f, 0.267f, 0.267f, 0.45f), VectorResources.Danger);
            VectorResources.SetTopLeft(clrBg.rectTransform, 376f, 3f, 36f, 18f);

            // Row 2 (y=28..76): Vehicle Class + Smart Window Controls (CHEAP/EARLY, OPT/EXACT, 1N/2N, PASS) + Inputs
            var inpWell = VectorResources.CreatePanel("PlanInpWell", p, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(inpWell.rectTransform, 0f, 28f, 416f, 48f);

            string[] clsNames = { "PLANE", "STARSHIP", "CAPSULE" };
            float[] clsW = { 48f, 60f, 54f };
            float cx = 6f;
            for (int i = 0; i < 3; i++)
            {
                int idx = i;
                VectorResources.CreateButton("Cls_" + i, inpWell.transform, clsNames[i], 6.8f, () => ApplyVehicleClassPreset(idx), out _clsBgs[i], out _clsLbls[i]);
                VectorResources.SetTopLeft(_clsBgs[i].rectTransform, cx, 4f, clsW[i], 18f);
                cx += clsW[i] + 2f;
            }

            VectorResources.CreateButton("SearchMode", inpWell.transform, "CHEAP", 6.8f, () =>
            {
                _cfg.ReentrySearchMode = _cfg.ReentrySearchMode == 0 ? 1 : 0;
                _cfg.ReentryForcedPass = -1; // Switching strategy always restores PASS AUTO so full orbit window scans!
                _cfg.SaveAll();
                SyncPlanTab(false, FlightGlobals.ActiveVessel);
            }, out _searchModeBg, out _searchModeLbl);
            VectorResources.SetTopLeft(_searchModeBg.rectTransform, 176f, 4f, 46f, 18f);

            VectorResources.CreateButton("DvMode", inpWell.transform, "A-GUID", 6.6f, () =>
            {
                _cfg.ReentryAutoArmGuidance = !_cfg.ReentryAutoArmGuidance;
                _cfg.SaveAll();
                SyncPlanTab(false, FlightGlobals.ActiveVessel);
            }, out _dvModeBg, out _dvModeLbl);
            VectorResources.SetTopLeft(_dvModeBg.rectTransform, 224f, 4f, 42f, 18f);

            VectorResources.CreateButton("MaxNodes", inpWell.transform, "2N", 6.8f, () =>
            {
                _cfg.ReentryMaxNodes = _cfg.ReentryMaxNodes == 2 ? 1 : 2;
                _cfg.SaveAll();
                SyncPlanTab(false, FlightGlobals.ActiveVessel);
            }, out _maxNodesBg, out _maxNodesLbl);
            VectorResources.SetTopLeft(_maxNodesBg.rectTransform, 268f, 4f, 30f, 18f);

            VectorResources.CreateButton("PassPrev", inpWell.transform, "<", 8.5f, () => CycleForcedPass(-1), out var ppBg, out _);
            VectorResources.SetTopLeft(ppBg.rectTransform, 302f, 4f, 17f, 18f);
            var passBox = VectorResources.CreatePanel("PassBox", inpWell.transform, VectorResources.Surface1, Color.clear, 0f);
            VectorResources.SetTopLeft(passBox.rectTransform, 321f, 4f, 70f, 18f);
            _passLbl = VectorResources.CreateText("PassL", passBox.transform, "PASS AUTO", 6.9f, VectorResources.Accent, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.Stretch(_passLbl.rectTransform, 2f, 0f, 2f, 0f);
            VectorResources.CreateButton("PassNext", inpWell.transform, ">", 8.5f, () => CycleForcedPass(+1), out var pnBg, out _);
            VectorResources.SetTopLeft(pnBg.rectTransform, 393f, 4f, 17f, 18f);

            // Bottom input sub-row (y=25..44): dV, MAX/MIN AoA, MAXG, ORB (max pass scan), TAEM, RK4
            _inpBudgetDv = BuildCompactInput(inpWell.transform, "ΔV", 5f, 25f, 15f, 41f, "120", v =>
            {
                _cfg.ReentryBudgetDv = Mathf.Clamp(v, 5f, 4000f);
            });
            var dvU = VectorResources.CreateText("DvU", inpWell.transform, "m/s", 6.4f, VectorResources.FgMuted, TextAlignmentOptions.Left);
            VectorResources.SetTopLeft(dvU.rectTransform, 62f, 28f, 18f, 14f);

            _inpMaxAoA = BuildCompactInput(inpWell.transform, "MAX AoA", 83f, 25f, 39f, 31f, "40", v =>
            {
                _cfg.ReentryMaxAoADeg = Mathf.Clamp(v, 4f, 85f);
                _cfg.ReentryUseAutoAoA = true;
            }, out _aoaInputLbl, 6.4f);
            var aU = VectorResources.CreateText("AoAU", inpWell.transform, "°", 7.0f, VectorResources.FgMuted, TextAlignmentOptions.Left);
            VectorResources.SetTopLeft(aU.rectTransform, 154f, 27f, 7f, 14f);

            _inpMaxG = BuildCompactInput(inpWell.transform, "MAXG", 164f, 25f, 27f, 31f, "4.5", v =>
            {
                _cfg.ReentryMaxG = Mathf.Clamp(v, 1.8f, 15f);
            });

            _inpMaxOrbits = BuildCompactInput(inpWell.transform, "ORB", 226f, 25f, 21f, 28f, "12", v =>
            {
                _cfg.ReentryMaxOrbitsScan = Mathf.Clamp(Mathf.RoundToInt(v), 1, 64);
                _cfg.ReentryForcedPass = -1; // Editing ORB restores PASS AUTO so new orbit window actually scans!
            });

            _inpTaemKm = BuildCompactInput(inpWell.transform, "TAEM", 279f, 25f, 27f, 38f, "AUTO", v =>
            {
                _cfg.ReentryTaemDistKm = Mathf.Clamp(v, 0f, 250f);
            });
            var tU = VectorResources.CreateText("TaemU", inpWell.transform, "km", 6.4f, VectorResources.FgMuted, TextAlignmentOptions.Left);
            VectorResources.SetTopLeft(tU.rectTransform, 346f, 28f, 16f, 14f);

            VectorResources.CreateButton("FCompBtn", inpWell.transform, "RK4", 6.8f, () =>
            {
                _cfg.ReentryAutoFiniteComp = !_cfg.ReentryAutoFiniteComp;
                NotifyBankConfigChanged();
                SyncPlanTab(false, FlightGlobals.ActiveVessel);
            }, out _fCompBg, out _fCompLbl);
            VectorResources.SetTopLeft(_fCompBg.rectTransform, 368f, 25f, 42f, 19f);

            // Row 3 (y=80..102): Primary Synergy Action Bar
            VectorResources.CreateButton("BtnCompute", p, "COMPUTE PLAN", 7.8f, OnComputeDeorbitPlan, out _btnComputeBg, out _btnComputeLbl);
            VectorResources.SetButtonStyle(_btnComputeBg, _btnComputeLbl, VectorResources.AccentFill, VectorResources.Accent, VectorResources.Accent);
            VectorResources.SetTopLeft(_btnComputeBg.rectTransform, 0f, 80f, 144f, 22f);

            VectorResources.CreateButton("BtnPlot", p, "PLOT NODE", 7.6f, () => OnPlotDeorbitNode(false), out _btnPlotBg, out _btnPlotLbl);
            VectorResources.SetButtonStyle(_btnPlotBg, _btnPlotLbl, VectorResources.OkFill, VectorResources.Ok, VectorResources.Ok);
            VectorResources.SetTopLeft(_btnPlotBg.rectTransform, 148f, 80f, 104f, 22f);

            VectorResources.CreateButton("BtnPlotExec", p, "PLOT & EXEC", 7.6f, () => OnPlotDeorbitNode(true), out _btnPlotExecBg, out _btnPlotExecLbl);
            VectorResources.SetButtonStyle(_btnPlotExecBg, _btnPlotExecLbl, VectorResources.AmberFill, VectorResources.Amber, VectorResources.Amber);
            VectorResources.SetTopLeft(_btnPlotExecBg.rectTransform, 256f, 80f, 96f, 22f);

            VectorResources.CreateButton("BtnOpenPln", p, "PLANNER", 7.2f, () => _onOpenPlanner?.Invoke(3), out var opBg, out var opL);
            VectorResources.SetButtonStyle(opBg, opL, VectorResources.Surface1, VectorResources.Line, VectorResources.Fg2);
            VectorResources.SetTopLeft(opBg.rectTransform, 356f, 80f, 60f, 22f);

            // Row 4 (y=106..216): Mission Go/No-Go Summary Card (416 x 110)
            var sumWell = VectorResources.CreatePanel("PlanSummary", p, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(sumWell.rectTransform, 0f, 106f, 416f, 110f);

            _planStatusBg = VectorResources.CreatePanel("PStatBg", sumWell.transform, VectorResources.Surface1, Color.clear, 0f);
            VectorResources.SetTopLeft(_planStatusBg.rectTransform, 6f, 5f, 66f, 17f);
            _planStatusLbl = VectorResources.CreateText("PStatL", _planStatusBg.transform, "READY", 7.2f, VectorResources.FgMuted, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.Stretch(_planStatusLbl.rectTransform, 2f, 0f, 2f, 0f);

            _planHeadlineLbl = VectorResources.CreateText("PHead", sumWell.transform, "SELECT TARGET · COMPUTE PLAN", 7.6f, VectorResources.Fg2, TextAlignmentOptions.Left, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_planHeadlineLbl.rectTransform, 78f, 6f, 332f, 15f);

            BuildMetricCell(sumWell.transform, "CORRIDOR",  6f,   27f, 100f, out _planCorrVal);
            BuildMetricCell(sumWell.transform, "PEAK G",    110f, 27f, 96f,  out _planPeakGVal);
            BuildMetricCell(sumWell.transform, "PEAK HEAT", 210f, 27f, 96f,  out _planHeatVal);
            BuildMetricCell(sumWell.transform, "MISS / CR", 310f, 27f, 100f, out _planMissVal);

            var seam = VectorResources.CreatePanel("PSumSeam", sumWell.transform, Color.clear, Color.clear, 0f);
            VectorResources.SetTopLeft(seam.rectTransform, 6f, 60f, 404f, 1f);

            var revK = VectorResources.CreateText("RevK", sumWell.transform, "REVERSALS", 6.8f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(revK.rectTransform, 6f, 66f, 62f, 14f);
            _planRevLineLbl = VectorResources.CreateText("RevV", sumWell.transform, "--", 7.4f, VectorResources.Fg2, TextAlignmentOptions.Left, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_planRevLineLbl.rectTransform, 70f, 65f, 340f, 15f);

            var polK = VectorResources.CreateText("PolK", sumWell.transform, "POLAR", 6.8f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(polK.rectTransform, 6f, 87f, 42f, 14f);
            _planPolarLineLbl = VectorResources.CreateText("PolV", sumWell.transform, "--", 7.4f, VectorResources.Accent, TextAlignmentOptions.Left, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_planPolarLineLbl.rectTransform, 50f, 86f, 360f, 15f);
        }

        // ==================== TAB 1: ENERGY (NASA Corridor Chart + Live FNPEG S-Turn) ====================
        private void BuildEnergyPane(Transform p)
        {
            // Row 1 (y=0..20): Mode + Live Phase + Next Flip Countdown + Manual FLIP + Footprint Toggle
            VectorResources.CreateButton("ModeDir", p, "DIRECT", 7.1f, () => SetReentryMode(ReentryGuidMode.Direct), out _modeDirBg, out _modeDirLbl);
            VectorResources.SetTopLeft(_modeDirBg.rectTransform, 0f, 0f, 50f, 20f);

            VectorResources.CreateButton("ModeSTurn", p, "FNPEG", 7.1f, () => SetReentryMode(ReentryGuidMode.BankSTurn), out _modeSTurnBg, out _modeSTurnLbl);
            VectorResources.SetTopLeft(_modeSTurnBg.rectTransform, 52f, 0f, 50f, 20f);

            _guidPhaseBg = VectorResources.CreatePanel("GPhaseBg", p, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(_guidPhaseBg.rectTransform, 106f, 0f, 132f, 20f);
            _guidPhaseLbl = VectorResources.CreateText("GPhaseL", _guidPhaseBg.transform, "FNPEG READY", 7.2f, VectorResources.FgMuted, TextAlignmentOptions.Center, FontStyles.Bold, true);
            VectorResources.Stretch(_guidPhaseLbl.rectTransform, 3f, 0f, 3f, 0f);

            _nextFlipBg = VectorResources.CreatePanel("NFlipBg", p, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(_nextFlipBg.rectTransform, 242f, 0f, 78f, 20f);
            _nextFlipLbl = VectorResources.CreateText("NFlipL", _nextFlipBg.transform, "FLIP --", 7.0f, VectorResources.FgMuted, TextAlignmentOptions.Center, FontStyles.Bold, true);
            VectorResources.Stretch(_nextFlipLbl.rectTransform, 2f, 0f, 2f, 0f);

            VectorResources.CreateButton("FlipBtn", p, "FLIP", 7.3f, () =>
            {
                if (_cfg.ReentryMode == ReentryGuidMode.BankSTurn)
                {
                    _onManualFlip?.Invoke();
                    SyncEnergyTab(false, FlightGlobals.ActiveVessel);
                }
            }, out _flipBg, out _flipLbl);
            VectorResources.SetTopLeft(_flipBg.rectTransform, 324f, 0f, 44f, 20f);

            VectorResources.CreateButton("FptBtn", p, "FPT", 7.1f, () =>
            {
                _cfg.ReentryShowFootprint = !_cfg.ReentryShowFootprint;
                NotifyBankConfigChanged();
                SyncEnergyTab(false, FlightGlobals.ActiveVessel);
            }, out _fptBg, out _fptLbl);
            VectorResources.SetTopLeft(_fptBg.rectTransform, 372f, 0f, 44f, 20f);

            // Row 2 (y=24..144, h=120): Left Energy Corridor Chart + Right Bank/Corridor & Telemetry
            var corrGo = VectorResources.CreateUIObject("EnergyCorridorChart", p);
            VectorResources.SetTopLeft(corrGo.GetComponent<RectTransform>(), 0f, 24f, 234f, 120f);
            _corridorChart = corrGo.AddComponent<VectorEnergyCorridorGraphic>();
            _corridorChart.raycastTarget = false;

            var cTopL = VectorResources.CreateText("CTL", corrGo.transform, "ALT · CORRIDOR", 6.2f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(cTopL.rectTransform, 5f, 1f, 96f, 10f);
            var cTopR = VectorResources.CreateText("CTR", corrGo.transform, "SKIP / THERM", 6.0f, VectorResources.FgMuted, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(cTopR.rectTransform, 128f, 1f, 100f, 10f);
            var cBotL = VectorResources.CreateText("CBL", corrGo.transform, "HI-V", 6.0f, VectorResources.FgMuted, TextAlignmentOptions.Left);
            VectorResources.SetTopLeft(cBotL.rectTransform, 5f, 109f, 40f, 10f);
            var cBotR = VectorResources.CreateText("CBR", corrGo.transform, "TAEM >", 6.0f, VectorResources.Accent, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(cBotR.rectTransform, 174f, 109f, 54f, 10f);

            // Right Top: Dual Bank & Crossrange Corridor Gauge (178 x 46)
            var gaugeGo = VectorResources.CreateUIObject("BankCorridorGauge", p);
            VectorResources.SetTopLeft(gaugeGo.GetComponent<RectTransform>(), 238f, 24f, 178f, 46f);
            _bankGauge = gaugeGo.AddComponent<VectorBankCorridorGraphic>();
            _bankGauge.raycastTarget = false;

            _gaugeTopTag = VectorResources.CreateText("BTag", gaugeGo.transform, "BANK", 6.0f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(_gaugeTopTag.rectTransform, 5f, 1f, 34f, 10f);
            _gaugeBankLbl = VectorResources.CreateText("GBank", gaugeGo.transform, "0° / 0°", 6.2f, VectorResources.Fg2, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(_gaugeBankLbl.rectTransform, 44f, 1f, 129f, 10f);

            _gaugeBotTag = VectorResources.CreateText("CTag", gaugeGo.transform, "AZM", 6.0f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(_gaugeBotTag.rectTransform, 5f, 24f, 30f, 10f);
            _gaugeCorrLbl = VectorResources.CreateText("GCorr", gaugeGo.transform, "0.0° / ±8°", 6.2f, VectorResources.Fg2, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(_gaugeCorrLbl.rectTransform, 40f, 24f, 133f, 10f);

            // Right Bottom: Live Energy Management Readout Well (178 x 70)
            var telemWell = VectorResources.CreatePanel("EnTelemWell", p, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(telemWell.rectTransform, 238f, 74f, 178f, 70f);

            _enAoALbl  = VectorResources.CreateText("EnAoA",  telemWell.transform, "AoA -- · B --", 7.3f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_enAoALbl.rectTransform, 6f, 4f, 166f, 14f);
            _enErrLbl  = VectorResources.CreateText("EnErr",  telemWell.transform, "DR -- · CR --", 7.3f, VectorResources.Fg2, TextAlignmentOptions.Left, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_enErrLbl.rectTransform, 6f, 20f, 166f, 14f);
            _enHeatLbl = VectorResources.CreateText("EnHeat", telemWell.transform, "HEAT -- · G --", 7.3f, VectorResources.Fg2, TextAlignmentOptions.Left, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_enHeatLbl.rectTransform, 6f, 36f, 166f, 14f);
            _enBiasLbl = VectorResources.CreateText("EnBias", telemWell.transform, "kD 1.00 · kL 1.00", 7.1f, VectorResources.Accent, TextAlignmentOptions.Left, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_enBiasLbl.rectTransform, 6f, 52f, 166f, 14f);

            // Row 3 (y=148..216, h=68): Compact 3-strip Entry / Terminal Runway / Bank Tuning Controls
            var ctrlWell = VectorResources.CreatePanel("EnCtrlWell", p, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(ctrlWell.rectTransform, 0f, 148f, 416f, 68f);

            // Sub-row 1 (y=3..21): Entry Energy & Auto-RCS-Off toggles
            VectorResources.CreateButton("LiftPol", ctrlWell.transform, "LIFT NML", 6.7f, () =>
            {
                _cfg.ReentryInvertLift = !_cfg.ReentryInvertLift;
                NotifyBankConfigChanged();
                SyncEnergyTab(false, FlightGlobals.ActiveVessel);
            }, out _liftPolBg, out _liftPolLbl);
            VectorResources.SetTopLeft(_liftPolBg.rectTransform, 5f, 3f, 66f, 18f);

            VectorResources.CreateButton("AutoAoA", ctrlWell.transform, "AUTO AoA", 6.7f, () =>
            {
                _cfg.ReentryUseAutoAoA = !_cfg.ReentryUseAutoAoA;
                NotifyBankConfigChanged();
                SyncEnergyTab(false, FlightGlobals.ActiveVessel);
            }, out _autoAoABg, out _autoAoALbl);
            VectorResources.SetTopLeft(_autoAoABg.rectTransform, 74f, 3f, 70f, 18f);

            VectorResources.CreateButton("BiasEn", ctrlWell.transform, "BIAS ON", 6.7f, () =>
            {
                _cfg.ReentryOnlineAeroBias = !_cfg.ReentryOnlineAeroBias;
                NotifyBankConfigChanged();
                SyncEnergyTab(false, FlightGlobals.ActiveVessel);
            }, out _biasEnBg, out _biasEnLbl);
            VectorResources.SetTopLeft(_biasEnBg.rectTransform, 147f, 3f, 62f, 18f);

            VectorResources.CreateButton("BiasRst", ctrlWell.transform, "RST BIAS", 6.7f, () =>
            {
                _trj.ResetOnlineAeroBias();
                SyncEnergyTab(false, FlightGlobals.ActiveVessel);
            }, out var brBg, out var brL);
            VectorResources.SetButtonStyle(brBg, brL, VectorResources.Surface1, VectorResources.Line, VectorResources.Fg2);
            VectorResources.SetTopLeft(brBg.rectTransform, 212f, 3f, 62f, 18f);

            VectorResources.CreateButton("AoAMod", ctrlWell.transform, "AoA MOD", 6.7f, () =>
            {
                _cfg.ReentryAoAModulation = !_cfg.ReentryAoAModulation;
                NotifyBankConfigChanged();
                SyncEnergyTab(false, FlightGlobals.ActiveVessel);
            }, out _aoaModBg, out _aoaModLbl);
            VectorResources.SetTopLeft(_aoaModBg.rectTransform, 277f, 3f, 68f, 18f);

            VectorResources.CreateButton("AutoRcs", ctrlWell.transform, "A-RCS", 6.7f, () =>
            {
                _cfg.ReentryAutoRcsOff = !_cfg.ReentryAutoRcsOff;
                NotifyBankConfigChanged();
                SyncEnergyTab(false, FlightGlobals.ActiveVessel);
            }, out _autoRcsBg, out _autoRcsLbl);
            VectorResources.SetTopLeft(_autoRcsBg.rectTransform, 348f, 3f, 63f, 18f);

            // Sub-row 2 (y=24..42): SKY GATE / Runway End / Auto-Speedbrake / Plane Mode / Glideslope / Heading
            VectorResources.CreateButton("TaemEn", ctrlWell.transform, "SKY GATE", 6.6f, () =>
            {
                _cfg.ReentryEnableTaemHac = !_cfg.ReentryEnableTaemHac;
                NotifyBankConfigChanged();
                SyncEnergyTab(false, FlightGlobals.ActiveVessel);
            }, out _taemEnBg, out _taemEnLbl);
            VectorResources.SetTopLeft(_taemEnBg.rectTransform, 5f, 24f, 66f, 18f);

            VectorResources.CreateButton("RwyEnd", ctrlWell.transform, "RWY AUTO", 6.6f, () =>
            {
                _cfg.ReentryRunwayEndPref = (_cfg.ReentryRunwayEndPref + 1) % 3;
                NotifyBankConfigChanged();
                SyncEnergyTab(true, FlightGlobals.ActiveVessel);
            }, out _rwyEndBg, out _rwyEndLbl);
            VectorResources.SetTopLeft(_rwyEndBg.rectTransform, 74f, 24f, 70f, 18f);

            VectorResources.CreateButton("AutoBrk", ctrlWell.transform, "A-BRK", 6.6f, () =>
            {
                _cfg.ReentryAutoSpeedbrake = !_cfg.ReentryAutoSpeedbrake;
                NotifyBankConfigChanged();
                SyncEnergyTab(false, FlightGlobals.ActiveVessel);
            }, out _autoBrkBg, out _autoBrkLbl);
            VectorResources.SetTopLeft(_autoBrkBg.rectTransform, 147f, 24f, 54f, 18f);

            VectorResources.CreateButton("HandoffM", ctrlWell.transform, "PLANE", 6.5f, () =>
            {
                _getPlaneMode?.Invoke()?.Toggle(true);
                SyncEnergyTab(false, FlightGlobals.ActiveVessel);
            }, out _handoffBg, out _handoffLbl);
            VectorResources.SetTopLeft(_handoffBg.rectTransform, 204f, 24f, 62f, 18f);

            _inpGsDeg  = BuildGuidParam(ctrlWell.transform, "GS°",  272f, 24f, 24f, 40f, v => { _cfg.ReentryGlideslopeDeg = Mathf.Clamp(Mathf.Abs(v), 3f, 22f); }, 18f);
            _inpRwyHdg = BuildGuidParam(ctrlWell.transform, "HDG",  342f, 24f, 26f, 43f, v => { _cfg.ReentryCustomRunwayHdgDeg = ((v % 360f) + 360f) % 360f; _getTaemCtrl?.Invoke()?.InvalidateRunwayCache(); }, 18f);

            // Sub-row 3 (y=46..64): Direct Bank Tuning inputs
            _inpMaxBank  = BuildGuidParam(ctrlWell.transform, "MAX°", 5f,   46f, 32f, 44f, v => { _cfg.ReentryMaxBankDeg = Mathf.Clamp(v, 15f, 175f); _cfg.ReentryFixedBankDeg = Mathf.Min(_cfg.ReentryFixedBankDeg, _cfg.ReentryMaxBankDeg); }, 18f);
            _inpCorr     = BuildGuidParam(ctrlWell.transform, "CORR", 87f,  46f, 32f, 44f, v => { _cfg.ReentryCorridorDeg = Mathf.Clamp(v, 1f, 25f); }, 18f);
            _inpRollRate = BuildGuidParam(ctrlWell.transform, "RATE", 169f, 46f, 32f, 44f, v => { _cfg.ReentryRollRateDegSec = Mathf.Clamp(v, 2f, 30f); }, 18f);
            _inpCutMach  = BuildGuidParam(ctrlWell.transform, "CUTM", 251f, 46f, 32f, 44f, v => { _cfg.ReentryCutoffMach = Mathf.Clamp(v, 0.3f, 6.0f); }, 18f);
            _inpFixBank  = BuildGuidParam(ctrlWell.transform, "FIX°", 333f, 46f, 30f, 48f, v => { _cfg.ReentryFixedBankDeg = Mathf.Clamp(v, 0f, _cfg.ReentryMaxBankDeg); }, 18f);
        }

        // ==================== TAB 2: IMP ====================
        private void BuildImpactPane(Transform p)
        {
            var impWell = VectorResources.CreatePanel("ImpWell", p, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(impWell.rectTransform, 0f, 0f, 416f, 64f);

            var h1 = VectorResources.CreateText("H1", impWell.transform, "PREDICTED IMPACT", 7.2f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(h1.rectTransform, 8f, 5f, 140f, 12f);

            _impCoordLbl = VectorResources.CreateText("ImpCoord", impWell.transform, "--", 7.8f, VectorResources.Fg2, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(_impCoordLbl.rectTransform, 154f, 5f, 254f, 13f);

            BuildMetricCell(impWell.transform, "T-IMP",  8f,   23f, 96f, out _impTimeVal);
            BuildMetricCell(impWell.transform, "PEAK G", 108f, 23f, 96f, out _impPeakGVal);
            BuildMetricCell(impWell.transform, "V-VRT",  208f, 23f, 96f, out _impVertVal);
            BuildMetricCell(impWell.transform, "V-HRZ",  308f, 23f, 100f, out _impHorizVal);

            var tgtWell = VectorResources.CreatePanel("TgtWell", p, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(tgtWell.rectTransform, 0f, 69f, 416f, 60f);

            var h2 = VectorResources.CreateText("H2", tgtWell.transform, "LANDING TARGET", 7.2f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(h2.rectTransform, 8f, 5f, 124f, 12f);

            _tgtHdrInfo = VectorResources.CreateText("TgtHdr", tgtWell.transform, "NO TARGET", 7.6f, VectorResources.FgMuted, TextAlignmentOptions.Right, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_tgtHdrInfo.rectTransform, 138f, 5f, 270f, 13f);

            BuildMetricCell(tgtWell.transform, "DIST",  8f,   22f, 130f, out _tgtDistVal);
            BuildMetricCell(tgtWell.transform, "N / S", 142f, 22f, 130f, out _tgtNsVal);
            BuildMetricCell(tgtWell.transform, "E / W", 276f, 22f, 132f, out _tgtEwVal);

            var actWell = VectorResources.CreatePanel("ActWell", p, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(actWell.rectTransform, 0f, 134f, 416f, 82f);

            VectorResources.CreateButton("BtnFixed", actWell.transform, "BODY-FIXED", 7.4f, () =>
            {
                _trj.BodyFixedMode = !_trj.BodyFixedMode;
                SyncFromBridge(FlightGlobals.ActiveVessel, false);
            }, out _btnFixedBg, out _btnFixedLbl);
            VectorResources.SetTopLeft(_btnFixedBg.rectTransform, 8f, 8f, 96f, 22f);

            VectorResources.CreateButton("BtnFull", actWell.transform, "COMPLETE", 7.4f, () =>
            {
                _trj.DisplayComplete = !_trj.DisplayComplete;
                SyncFromBridge(FlightGlobals.ActiveVessel, false);
            }, out _btnFullBg, out _btnFullLbl);
            VectorResources.SetTopLeft(_btnFullBg.rectTransform, 108f, 8f, 96f, 22f);

            VectorResources.CreateButton("BtnCache", actWell.transform, "CACHE", 7.4f, () =>
            {
                _trj.UseCache = !_trj.UseCache;
                SyncFromBridge(FlightGlobals.ActiveVessel, false);
            }, out _btnCacheBg, out _btnCacheLbl);
            VectorResources.SetTopLeft(_btnCacheBg.rectTransform, 208f, 8f, 96f, 22f);

            VectorResources.CreateButton("BtnRecalc", actWell.transform, "RECALC", 7.4f, () =>
            {
                _trj.ForceRecalculateAero();
            }, out _btnRecalcBg, out _btnRecalcLbl);
            VectorResources.SetButtonStyle(_btnRecalcBg, _btnRecalcLbl, VectorResources.Surface1, VectorResources.Line, VectorResources.Fg2);
            VectorResources.SetTopLeft(_btnRecalcBg.rectTransform, 308f, 8f, 100f, 22f);

            _aeroLineLbl = VectorResources.CreateText("AeroLine", actWell.transform, "--", 8.0f, VectorResources.Fg2, TextAlignmentOptions.Left, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_aeroLineLbl.rectTransform, 8f, 46f, 276f, 18f);

            VectorResources.CreateButton("FlpDn", actWell.transform, "F-", 7.4f, () =>
            {
                _far?.DecreaseFlaps(FlightGlobals.ActiveVessel);
                SyncFromBridge(FlightGlobals.ActiveVessel, false);
            }, out _farFlapDnBg, out _farFlapDnLbl);
            VectorResources.SetTopLeft(_farFlapDnBg.rectTransform, 290f, 44f, 30f, 21f);

            VectorResources.CreateButton("FlpUp", actWell.transform, "F+", 7.4f, () =>
            {
                _far?.IncreaseFlaps(FlightGlobals.ActiveVessel);
                SyncFromBridge(FlightGlobals.ActiveVessel, false);
            }, out _farFlapUpBg, out _farFlapUpLbl);
            VectorResources.SetTopLeft(_farFlapUpBg.rectTransform, 323f, 44f, 30f, 21f);

            VectorResources.CreateButton("SplBtn", actWell.transform, "SPL", 7.4f, () =>
            {
                Vessel av = FlightGlobals.ActiveVessel;
                if (_far != null && _far.IsInstalled)
                    _far.ToggleSpoilers(av);
                else if (av != null)
                    ToggleStockAirbrakes(av);
                SyncFromBridge(av, false);
            }, out _farSplBg, out _farSplLbl);
            VectorResources.SetTopLeft(_farSplBg.rectTransform, 357f, 44f, 51f, 21f);

            bool hasFar = _far != null && _far.IsInstalled;
            _farFlapDnBg.gameObject.SetActive(hasFar);
            _farFlapUpBg.gameObject.SetActive(hasFar);
            _farSplBg.gameObject.SetActive(hasFar);
        }

        private static bool QueryStockAirbrakes(Vessel v, out bool anyDeployed)
        {
            anyDeployed = false;
            if (v == null || v.Parts == null) return false;
            bool found = false;
            for (int i = 0; i < v.Parts.Count; i++)
            {
                Part p = v.Parts[i];
                if (p == null || p.Modules == null) continue;
                for (int j = 0; j < p.Modules.Count; j++)
                {
                    if (p.Modules[j] is ModuleAeroSurface mas)
                    {
                        found = true;
                        if (mas.deploy) anyDeployed = true;
                    }
                }
            }
            return found;
        }

        private static void ToggleStockAirbrakes(Vessel v)
        {
            if (v == null || v.Parts == null) return;
            QueryStockAirbrakes(v, out bool anyDeployed);
            bool next = !anyDeployed;
            for (int i = 0; i < v.Parts.Count; i++)
            {
                Part p = v.Parts[i];
                if (p == null || p.Modules == null) continue;
                for (int j = 0; j < p.Modules.Count; j++)
                {
                    if (p.Modules[j] is ModuleAeroSurface mas)
                        mas.deploy = next;
                }
            }
        }

        // ==================== TAB 3: DSC (Auto Energy / 4-Band Descent Profile) ====================
        private void BuildDescentPane(Transform p)
        {
            VectorResources.CreateButton("DscAuto", p, "AUTO MACH AoA", 7.3f, () =>
            {
                _cfg.ReentryUseAutoAoA = true;
                NotifyBankConfigChanged();
                SyncDescentInputs(true);
            }, out _dscAutoBg, out _dscAutoLbl);
            VectorResources.SetTopLeft(_dscAutoBg.rectTransform, 0f, 0f, 108f, 20f);

            VectorResources.CreateButton("DscMan", p, "4-BAND MANUAL", 7.3f, () =>
            {
                _cfg.ReentryUseAutoAoA = false;
                NotifyBankConfigChanged();
                SyncDescentInputs(true);
            }, out _dscManualBg, out _dscManualLbl);
            VectorResources.SetTopLeft(_dscManualBg.rectTransform, 112f, 0f, 108f, 20f);

            VectorResources.CreateButton("AllRetro", p, "RETROGRADE", 7.3f, () =>
            {
                _cfg.ReentryUseAutoAoA = false;
                _trj.SetRetrogradeEntry();
                NotifyBankConfigChanged();
                SyncDescentInputs(true);
            }, out _btnRetroAllBg, out _btnRetroAllLbl);
            VectorResources.SetTopLeft(_btnRetroAllBg.rectTransform, 226f, 0f, 92f, 20f);

            VectorResources.CreateButton("AllPro", p, "PROGRADE", 7.3f, () =>
            {
                _cfg.ReentryUseAutoAoA = false;
                _trj.SetProgradeEntry();
                NotifyBankConfigChanged();
                SyncDescentInputs(true);
            }, out _btnProAllBg, out _btnProAllLbl);
            VectorResources.SetTopLeft(_btnProAllBg.rectTransform, 322f, 0f, 94f, 20f);

            // LEFT (x=0..142, y=26..216): Interactive pure-vector atmospheric Descent Profile curve
            var curveGo = VectorResources.CreateUIObject("DescentCurve", p);
            VectorResources.SetTopLeft(curveGo.GetComponent<RectTransform>(), 0f, 26f, 142f, 190f);
            _descentCurve = curveGo.AddComponent<VectorDescentCurveGraphic>();
            _descentCurve.raycastTarget = true;
            _descentCurve.OnBandDragged = (idx, deg) =>
            {
                _cfg.ReentryUseAutoAoA = false;
                var cur = _trj.GetDescentBand(idx);
                _trj.SetDescentBand(idx, deg, cur.Horizon, cur.Retrograde);
                NotifyBankConfigChanged();
                if (!_bandInputs[idx].isFocused)
                    VectorResources.SetInputTextQuiet(_bandInputs[idx], deg.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture));
            };

            var aTop = VectorResources.CreateText("AT", curveGo.transform, "100%", 6.4f, VectorResources.FgMuted, TextAlignmentOptions.Left);
            VectorResources.SetTopLeft(aTop.rectTransform, 4f, 2f, 34f, 10f);
            var aBot = VectorResources.CreateText("AB", curveGo.transform, "-90    0   +90", 6.2f, VectorResources.FgMuted, TextAlignmentOptions.Center);
            VectorResources.SetTopLeft(aBot.rectTransform, 2f, 177f, 138f, 10f);

            // RIGHT (x=148..416, w=268): 4 altitude band rows
            string[] bandNames = { "ENTRY", "HIGH", "LOW", "FINAL" };
            string[] bandAlts  = { ">50%", "25-50", "5-25%", "<5%" };

            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                float y = 26f + i * 48f;
                var row = VectorResources.CreatePanel("Band_" + i, p, VectorResources.WellBg, Color.clear, 0f);
                VectorResources.SetTopLeft(row.rectTransform, 148f, y, 268f, 44f);

                var nm = VectorResources.CreateText("BN", row.transform, bandNames[i], 7.8f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Bold);
                VectorResources.SetTopLeft(nm.rectTransform, 7f, 8f, 42f, 14f);

                var alt = VectorResources.CreateText("BA", row.transform, bandAlts[i], 6.6f, VectorResources.FgMuted, TextAlignmentOptions.Left);
                VectorResources.SetTopLeft(alt.rectTransform, 7f, 23f, 42f, 12f);

                VectorResources.CreateButton("Mn_" + i, row.transform, "-", 9.5f, () => NudgeBand(idx, -5.0), out var mnBg, out _);
                VectorResources.SetTopLeft(mnBg.rectTransform, 54f, 11f, 21f, 22f);

                var inp = VectorResources.CreateInputField("Inp_" + i, row.transform, "0.0", "0", 8.2f, TMP_InputField.ContentType.Standard, TextAlignmentOptions.Center);
                VectorResources.SetTopLeft(inp.GetComponent<RectTransform>(), 78f, 11f, 52f, 22f);
                inp.onEndEdit.AddListener(txt =>
                {
                    string clean = (txt ?? string.Empty).Replace("°", "").Replace(',', '.').Trim();
                    if (double.TryParse(clean, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                    {
                        _cfg.ReentryUseAutoAoA = false;
                        v = Math.Max(-90.0, Math.Min(90.0, v));
                        var cur = _trj.GetDescentBand(idx);
                        _trj.SetDescentBand(idx, v, cur.Horizon, cur.Retrograde);
                        NotifyBankConfigChanged();
                    }
                    SyncDescentInputs(true);
                });
                _bandInputs[i] = inp;

                VectorResources.CreateButton("Pl_" + i, row.transform, "+", 9.5f, () => NudgeBand(idx, +5.0), out var plBg, out _);
                VectorResources.SetTopLeft(plBg.rectTransform, 133f, 11f, 21f, 22f);

                VectorResources.CreateButton("Mode_" + i, row.transform, "AoA", 7.2f, () =>
                {
                    _cfg.ReentryUseAutoAoA = false;
                    var cur = _trj.GetDescentBand(idx);
                    _trj.SetDescentBand(idx, cur.DisplayDeg, !cur.Horizon, cur.Retrograde);
                    NotifyBankConfigChanged();
                    SyncDescentInputs(true);
                }, out _bandModeBgs[i], out _bandModeLbls[i]);
                VectorResources.SetTopLeft(_bandModeBgs[i].rectTransform, 160f, 11f, 49f, 22f);

                VectorResources.CreateButton("Grd_" + i, row.transform, "RET", 7.2f, () =>
                {
                    _cfg.ReentryUseAutoAoA = false;
                    var cur = _trj.GetDescentBand(idx);
                    _trj.SetDescentBand(idx, cur.DisplayDeg, cur.Horizon, !cur.Retrograde);
                    NotifyBankConfigChanged();
                    SyncDescentInputs(true);
                }, out _bandGradeBgs[i], out _bandGradeLbls[i]);
                VectorResources.SetTopLeft(_bandGradeBgs[i].rectTransform, 213f, 11f, 49f, 22f);
            }
        }

        // ==================== TAB 4: ADV (Manual Target + Solver Config) ====================
        private void BuildAdvPane(Transform p)
        {
            // Row 1 (y=0..62): Quick Target Presets + Manual Lat/Lon
            var tgtWell = VectorResources.CreatePanel("AdvTgtWell", p, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(tgtWell.rectTransform, 0f, 0f, 416f, 62f);

            VectorResources.CreateButton("TImp", tgtWell.transform, "TGT IMPACT", 7.3f, () => { _trj.SetTargetImpact(); SyncFromBridge(FlightGlobals.ActiveVessel, true); }, out var b1, out _);
            VectorResources.SetTopLeft(b1.rectTransform, 6f, 6f, 98f, 20f);
            VectorResources.CreateButton("TVes", tgtWell.transform, "TGT VESSEL", 7.3f, () => { _trj.SetTargetVessel(); SyncFromBridge(FlightGlobals.ActiveVessel, true); }, out var b2, out _);
            VectorResources.SetTopLeft(b2.rectTransform, 108f, 6f, 98f, 20f);
            VectorResources.CreateButton("TWp", tgtWell.transform, "TGT WAYPT", 7.3f, () => { _trj.SetTargetWaypoint(); SyncFromBridge(FlightGlobals.ActiveVessel, true); }, out var b3, out _);
            VectorResources.SetTopLeft(b3.rectTransform, 210f, 6f, 98f, 20f);
            VectorResources.CreateButton("TKsc", tgtWell.transform, "TGT KSC", 7.3f, () => { _trj.SetTargetKSC(); SyncFromBridge(FlightGlobals.ActiveVessel, true); }, out var b4, out _);
            VectorResources.SetTopLeft(b4.rectTransform, 312f, 6f, 98f, 20f);

            var latL = VectorResources.CreateText("LatL", tgtWell.transform, "LAT", 7.4f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(latL.rectTransform, 6f, 34f, 26f, 20f);
            _inpLat = VectorResources.CreateInputField("InpLat", tgtWell.transform, "", "-0.097", 8.2f, TMP_InputField.ContentType.Standard, TextAlignmentOptions.Center);
            VectorResources.SetTopLeft(_inpLat.GetComponent<RectTransform>(), 34f, 33f, 104f, 21f);

            var lonL = VectorResources.CreateText("LonL", tgtWell.transform, "LON", 7.4f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(lonL.rectTransform, 146f, 34f, 28f, 20f);
            _inpLon = VectorResources.CreateInputField("InpLon", tgtWell.transform, "", "-74.558", 8.2f, TMP_InputField.ContentType.Standard, TextAlignmentOptions.Center);
            VectorResources.SetTopLeft(_inpLon.GetComponent<RectTransform>(), 176f, 33f, 104f, 21f);

            VectorResources.CreateButton("SetMan", tgtWell.transform, "SET COORDS", 7.6f, ApplyManualTarget, out var smBg, out var smLbl);
            VectorResources.SetButtonStyle(smBg, smLbl, VectorResources.AccentFill, VectorResources.Accent, VectorResources.Accent);
            VectorResources.SetTopLeft(smBg.rectTransform, 290f, 33f, 120f, 21f);

            // Row 2 (y=66..114): Solver Diagnostics
            var diagWell = VectorResources.CreatePanel("DiagWell", p, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(diagWell.rectTransform, 0f, 66f, 416f, 48f);

            BuildMetricCell(diagWell.transform, "ENGINE", 8f,   8f, 96f, out _cfgEngineVal);
            BuildMetricCell(diagWell.transform, "AERO",   108f, 8f, 106f, out _cfgAeroVal);
            BuildMetricCell(diagWell.transform, "SOLVE",  218f, 8f, 96f, out _cfgSolveVal);
            BuildMetricCell(diagWell.transform, "ERR",    318f, 8f, 90f, out _cfgErrVal);

            // Row 3 (y=118..216): Solver Controls
            var setWell = VectorResources.CreatePanel("SetWell", p, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(setWell.rectTransform, 0f, 118f, 416f, 98f);

            VectorResources.CreateButton("CfgCache", setWell.transform, "AERO CACHE", 7.4f, () =>
            {
                _trj.UseCache = !_trj.UseCache;
                SyncFromBridge(FlightGlobals.ActiveVessel, false);
            }, out _cfgCacheBg, out _cfgCacheLbl);
            VectorResources.SetTopLeft(_cfgCacheBg.rectTransform, 6f, 7f, 130f, 21f);

            VectorResources.CreateButton("CfgAuto", setWell.transform, "AUTO UPDATE", 7.4f, () =>
            {
                _trj.AutoUpdateAero = !_trj.AutoUpdateAero;
                SyncFromBridge(FlightGlobals.ActiveVessel, false);
            }, out _cfgAutoBg, out _cfgAutoLbl);
            VectorResources.SetTopLeft(_cfgAutoBg.rectTransform, 142f, 7f, 130f, 21f);

            VectorResources.CreateButton("CfgDefR", setWell.transform, "DEF RETRO", 7.4f, () =>
            {
                _trj.DefaultRetrograde = !_trj.DefaultRetrograde;
                SyncFromBridge(FlightGlobals.ActiveVessel, false);
            }, out _cfgDefRetBg, out _cfgDefRetLbl);
            VectorResources.SetTopLeft(_cfgDefRetBg.rectTransform, 278f, 7f, 132f, 21f);

            var dtLbl = VectorResources.CreateText("DtL", setWell.transform, "STEP DT", 7.4f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(dtLbl.rectTransform, 6f, 38f, 64f, 18f);

            for (int i = 0; i < _dtPresets.Length; i++)
            {
                double dt = _dtPresets[i];
                VectorResources.CreateButton("Dt_" + i, setWell.transform, dt.ToString("0.0", CultureInfo.InvariantCulture) + "s", 7.4f, () =>
                {
                    _trj.IntegrationStepSize = dt;
                    SyncFromBridge(FlightGlobals.ActiveVessel, false);
                }, out _dtBgs[i], out _dtLbls[i]);
                VectorResources.SetTopLeft(_dtBgs[i].rectTransform, 76f + i * 67f, 36f, 63f, 20f);
            }

            var mpLbl = VectorResources.CreateText("MpL", setWell.transform, "PATCHES", 7.4f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(mpLbl.rectTransform, 6f, 69f, 64f, 18f);

            for (int i = 0; i < 4; i++)
            {
                int pc = i + 1;
                VectorResources.CreateButton("Pc_" + pc, setWell.transform, pc.ToString(), 7.6f, () =>
                {
                    _trj.MaxPatchCount = pc;
                    SyncFromBridge(FlightGlobals.ActiveVessel, false);
                }, out _patchBgs[i], out _patchLbls[i]);
                VectorResources.SetTopLeft(_patchBgs[i].rectTransform, 76f + i * 38f, 67f, 34f, 20f);
            }

            VectorResources.CreateButton("CfgRecalc", setWell.transform, "UPDATE AERO MODEL", 7.4f, () =>
            {
                _trj.ForceRecalculateAero();
            }, out var rcBg, out var rcLbl);
            VectorResources.SetButtonStyle(rcBg, rcLbl, VectorResources.AmberFill, VectorResources.Amber, VectorResources.Amber);
            VectorResources.SetTopLeft(rcBg.rectTransform, 246f, 67f, 164f, 20f);
        }

        // ==================== ACTIONS & HELPERS ====================
        private TMP_InputField BuildCompactInput(Transform parent, string label, float x, float y, float lblW, float inpW, string placeholder, Action<float> onApply)
            => BuildCompactInput(parent, label, x, y, lblW, inpW, placeholder, onApply, out _, 7.0f);

        private TMP_InputField BuildCompactInput(Transform parent, string label, float x, float y, float lblW, float inpW, string placeholder, Action<float> onApply, out TextMeshProUGUI lblOut, float labelFontSize = 7.0f)
        {
            lblOut = VectorResources.CreateText("PL_" + label, parent, label, labelFontSize, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(lblOut.rectTransform, x, y + 3f, lblW, 14f);

            var inp = VectorResources.CreateInputField("PI_" + label, parent, "", placeholder, 7.8f, TMP_InputField.ContentType.Standard, TextAlignmentOptions.Center);
            VectorResources.SetTopLeft(inp.GetComponent<RectTransform>(), x + lblW, y, inpW, 19f);
            inp.onEndEdit.AddListener(txt =>
            {
                string clean = (txt ?? string.Empty).Replace("°", "").Replace(',', '.').Trim();
                if (string.IsNullOrEmpty(clean) || string.Equals(clean, "AUTO", StringComparison.OrdinalIgnoreCase))
                {
                    onApply(0f);
                    NotifyBankConfigChanged();
                }
                else if (float.TryParse(clean, NumberStyles.Float, CultureInfo.InvariantCulture, out float val))
                {
                    onApply(val);
                    NotifyBankConfigChanged();
                }
                SyncPlanTab(true, FlightGlobals.ActiveVessel);
            });
            return inp;
        }

        private TMP_InputField BuildGuidParam(Transform parent, string label, float x, float y, float lblW, float inpW, Action<float> onApply, float height = 21f)
        {
            var l = VectorResources.CreateText("GL_" + label, parent, label, 6.7f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(l.rectTransform, x, y + 2f, lblW, height - 3f);

            var inp = VectorResources.CreateInputField("GI_" + label, parent, "0", "0", 7.6f, TMP_InputField.ContentType.Standard, TextAlignmentOptions.Center);
            VectorResources.SetTopLeft(inp.GetComponent<RectTransform>(), x + lblW, y, inpW, height);
            inp.onEndEdit.AddListener(txt =>
            {
                string clean = (txt ?? string.Empty).Replace("°", "").Replace(',', '.').Trim();
                if (float.TryParse(clean, NumberStyles.Float, CultureInfo.InvariantCulture, out float val))
                {
                    onApply(val);
                    NotifyBankConfigChanged();
                }
                SyncEnergyTab(true, FlightGlobals.ActiveVessel);
            });
            return inp;
        }

        private void ApplyVehicleClassPreset(int cls)
        {
            _cfg.ReentryVehicleClass = Mathf.Clamp(cls, 0, 2);
            _cfg.ReentryMode = ReentryGuidMode.BankSTurn;
            _cfg.ReentryUseAutoAoA = true;
            _cfg.ReentryInvertLift = false;
            _cfg.ReentryTaemDistKm = 0f; // Auto body-scaled optimal standoff!

            if (cls == 0) // Spaceplane (Shuttle / StarClipper / NFLV)
            {
                _cfg.ReentryMaxAoADeg = 40f;
                _cfg.ReentryMaxBankDeg = 82f;
                _cfg.ReentryCorridorDeg = 8.0f;
                _cfg.ReentryRollRateDegSec = 8.0f;
                _cfg.ReentryCutoffMach = 2.0f;
                _cfg.ReentryMaxG = 4.5f;
                _cfg.ReentryFixedBankDeg = 48f;
            }
            else if (cls == 1) // Starship (Belly-Flop / Flaps — AoA input is MIN AoA floor [MinAoA..85°])
            {
                _cfg.ReentryMaxAoADeg = 60f;
                _cfg.ReentryMaxBankDeg = 55f;
                _cfg.ReentryCorridorDeg = 6.0f;
                _cfg.ReentryRollRateDegSec = 6.0f;
                _cfg.ReentryCutoffMach = 0.85f;
                _cfg.ReentryMaxG = 5.5f;
                _cfg.ReentryFixedBankDeg = 35f;
            }
            else // Capsule (Lifting Reentry)
            {
                _cfg.ReentryMaxAoADeg = 18f;
                _cfg.ReentryMaxBankDeg = 165f;
                _cfg.ReentryCorridorDeg = 5.0f;
                _cfg.ReentryRollRateDegSec = 12.0f;
                _cfg.ReentryCutoffMach = 1.5f;
                _cfg.ReentryMaxG = 7.5f;
                _cfg.ReentryFixedBankDeg = 60f;
            }

            NotifyBankConfigChanged();
            SyncFromBridge(FlightGlobals.ActiveVessel, true);
        }

        private void CycleForcedPass(int delta)
        {
            // -1 = AUTO, 0..15 = specific pass
            int next = _cfg.ReentryForcedPass + delta;
            if (next < -1) next = _cfg.ReentryMaxOrbitsScan - 1;
            else if (next >= _cfg.ReentryMaxOrbitsScan) next = -1;
            _cfg.ReentryForcedPass = next;
            _cfg.SaveAll();
            SyncPlanTab(false, FlightGlobals.ActiveVessel);
        }

        private void OnComputeDeorbitPlan()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null || v.mainBody == null)
            {
                SetPlotFeedback("NO ACTIVE VESSEL");
                return;
            }
            if (!_trj.HasTarget)
            {
                SetPlotFeedback("SELECT LANDING TARGET FIRST");
                return;
            }

            // Ensure FNPEG mode + latest config are synced to solver before planning
            _cfg.ReentryMode = ReentryGuidMode.BankSTurn;
            NotifyBankConfigChanged();

            double ispVac = 315.0;
            double availDv = _cfg.ReentryBudgetDv;
            if (_dv != null)
            {
                _dv.Poll(v);
                if (_dv.HasValidData)
                {
                    if (_dv.ActiveStage.IspVac > 50.0) ispVac = _dv.ActiveStage.IspVac;
                    if (_dv.TotalDvVac > 1.0) availDv = _dv.TotalDvVac;
                }
            }

            bool ok = _trj.RequestDeorbitPlanSmart(
                _cfg.ReentryBudgetDv,
                0, // Always smart budget cap <= BudgetDv with full 1N/2N targeting!
                _cfg.ReentrySearchMode,
                _cfg.ReentryMaxOrbitsScan,
                _cfg.ReentryForcedPass,
                _cfg.ReentryMaxNodes,
                ispVac,
                availDv);

            if (!ok)
                SetPlotFeedback("PLANNER REQUIRES ORBIT & TARGET");
            else
                SetPlotFeedback("SOLVING 3-DOF DEORBIT PLAN...");

            SyncPlanTab(false, v);
        }

        private void OnPlotDeorbitNode(bool executeNow)
        {
            if (!_trj.PlanValid || _trj.PlanStatusCode == 4 || _trj.PlanStatusCode == 5)
            {
                SetPlotFeedback("COMPUTE A VALID PLAN FIRST");
                return;
            }

            if (!_trj.PlotDeorbitPlanNode(clearExistingNodes: true))
            {
                SetPlotFeedback("FAILED TO CREATE NODE");
                return;
            }

            // Ensure FNPEG Auto-AoA & trajectory overlay are live cleanly
            _cfg.ReentryMode = ReentryGuidMode.BankSTurn;
            _cfg.ReentryUseAutoAoA = true;
            NotifyBankConfigChanged();

            int nCount = Math.Max(1, _trj.PlanNodeCount);
            string note = nCount >= 2 ? "2 NODES PLOTTED" : "DEORBIT NODE PLOTTED";
            if (_cfg.ReentryAutoFiniteComp && _mc != null && _mc.IsInstalled)
            {
                bool c0 = _mc.RunFiniteBurnCompensate(0, out _);
                bool c1 = nCount >= 2 && _mc.RunFiniteBurnCompensate(1, out _);
                if (c0 || c1)
                    note = nCount >= 2 ? "2 NODES + RK4 COMP" : "NODE + RK4 COMP";
            }

            if (executeNow && _mnv != null)
            {
                if (nCount >= 2)
                {
                    _mnv.ExecuteAllNodes();
                    note += " · EXEC ALL";
                }
                else
                {
                    _mnv.ExecuteOneNode();
                    note += " · EXEC";
                }
            }

            if (_cfg.ReentryAutoArmGuidance && _onArmAutoGuid != null)
            {
                _onArmAutoGuid();
                note += " · GUID ARMED";
            }

            SetPlotFeedback(note);
            SyncFromBridge(FlightGlobals.ActiveVessel, false);
        }

        private void SetPlotFeedback(string msg)
        {
            _plotFeedback = msg;
            _plotFeedbackUntil = Time.unscaledTime + 3.5f;
        }

        private void NudgeBand(int idx, double deltaDeg)
        {
            _cfg.ReentryUseAutoAoA = false;
            var cur = _trj.GetDescentBand(idx);
            double next = Math.Max(-90.0, Math.Min(90.0, Math.Round((cur.DisplayDeg + deltaDeg) * 2.0) * 0.5));
            _trj.SetDescentBand(idx, next, cur.Horizon, cur.Retrograde);
            NotifyBankConfigChanged();
            SyncDescentInputs(true);
        }

        private void SetReentryMode(ReentryGuidMode mode)
        {
            _cfg.ReentryMode = mode;
            NotifyBankConfigChanged();
            SyncEnergyTab(true, FlightGlobals.ActiveVessel);
        }

        private void NotifyBankConfigChanged()
        {
            _cfg.SaveAll();
            _onBankConfigChanged?.Invoke();
        }

        private void RefreshSitePresets(Vessel v)
        {
            CelestialBody body = v != null ? v.mainBody : FlightGlobals.currentMainBody;
            int idx = body != null ? body.flightGlobalsIndex : -1;
            if (idx != _siteBodyIdx)
            {
                _siteBodyIdx = idx;
                TrajectoriesBridge.CollectBodyLandingPresets(body, _sitePresets);
                _sitePresetIdx = 0;
            }
            if (_sitePresets.Count > 0)
            {
                _sitePresetIdx = ((_sitePresetIdx % _sitePresets.Count) + _sitePresets.Count) % _sitePresets.Count;
                _siteApplyLbl.text = "SET: " + _sitePresets[_sitePresetIdx].Name;
                VectorResources.SetButtonStyle(_siteApplyBg, _siteApplyLbl, VectorResources.OkFill, VectorResources.Ok, VectorResources.Ok);
            }
            else
            {
                _siteApplyLbl.text = "NO SITES";
                VectorResources.SetButtonStyle(_siteApplyBg, _siteApplyLbl, VectorResources.Surface1, VectorResources.Line, VectorResources.FgDim);
            }
        }

        private void CycleSitePreset(int delta)
        {
            RefreshSitePresets(FlightGlobals.ActiveVessel);
            if (_sitePresets.Count == 0) return;
            _sitePresetIdx = ((_sitePresetIdx + delta) % _sitePresets.Count + _sitePresets.Count) % _sitePresets.Count;
            _siteApplyLbl.text = "SET: " + _sitePresets[_sitePresetIdx].Name;
        }

        private void ApplySelectedSitePreset()
        {
            RefreshSitePresets(FlightGlobals.ActiveVessel);
            if (_sitePresets.Count == 0)
                _trj.SetTargetKSC();
            else
            {
                var site = _sitePresets[_sitePresetIdx];
                if (site.HasRunwayHeading)
                    _cfg.ReentryCustomRunwayHdgDeg = (float)site.HeadingDeg;
                _trj.SetTargetLatLon(site.Lat, site.Lon);
                _getTaemCtrl?.Invoke()?.InvalidateRunwayCache();
            }
            _pickingOnMap = false;
            SyncFromBridge(FlightGlobals.ActiveVessel, true);
        }

        private void ApplyManualTarget()
        {
            string sLat = (_inpLat.text ?? string.Empty).Replace(',', '.').Trim();
            string sLon = (_inpLon.text ?? string.Empty).Replace(',', '.').Trim();
            if (double.TryParse(sLat, NumberStyles.Float, CultureInfo.InvariantCulture, out double lat) &&
                double.TryParse(sLon, NumberStyles.Float, CultureInfo.InvariantCulture, out double lon))
            {
                _trj.SetTargetLatLon(Math.Max(-90.0, Math.Min(90.0, lat)), Math.Max(-180.0, Math.Min(180.0, lon)));
                _pickingOnMap = false;
                SyncFromBridge(FlightGlobals.ActiveVessel, true);
            }
        }

        private static void BuildMetricCell(Transform parent, string label, float x, float y, float w, out TextMeshProUGUI val)
        {
            var k = VectorResources.CreateText("K_" + label, parent, label, 6.8f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(k.rectTransform, x, y, w, 11f);
            val = VectorResources.CreateText("V_" + label, parent, "--", 9.0f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Bold, true);
            VectorResources.SetTopLeft(val.rectTransform, x, y + 12f, w, 16f);
        }

        private void SwitchTab(int tab)
        {
            _activeTab = tab;
            if (tab != 0) _pickingOnMap = false;
            for (int i = 0; i < 5; i++)
            {
                bool on = i == tab;
                _panes[i].SetActive(on);
                VectorResources.SetButtonStyle(_tabBgs[i], _tabLbls[i],
                    on ? VectorResources.AccentFill : VectorResources.WellBg,
                    on ? VectorResources.Accent : VectorResources.Line,
                    on ? VectorResources.Accent : VectorResources.FgMuted);
            }
            SyncFromBridge(FlightGlobals.ActiveVessel, true);
        }

        public void RefreshGuidFooterButton()
        {
            if (_footGuidBg == null) return;
            bool can = _getCanTrjGuid != null && _getCanTrjGuid();
            _footGuidBg.gameObject.SetActive(can);
            if (!can) return;
            bool on = _getTrjGuidActive != null && _getTrjGuidActive();
            bool armed = !on && _getTrjGuidArmed != null && _getTrjGuidArmed();
            _footGuidLbl.text = on ? "GUID ON" : (armed ? "GUID ARM" : "GUID");
            VectorResources.SetButtonStyle(_footGuidBg, _footGuidLbl,
                on ? VectorResources.OkFill : (armed ? VectorResources.AmberFill : VectorResources.Surface1),
                on ? VectorResources.Ok : (armed ? VectorResources.Amber : VectorResources.Line),
                on ? VectorResources.Ok : (armed ? VectorResources.Amber : VectorResources.Fg2));
        }

        // ==================== LIVE SYNC ====================
        private void SyncFromBridge(Vessel v, bool forceInputs)
        {
            if (_trj == null || !_trj.IsInstalled) return;
            _trj.Poll(v, true);
            if (_activeTab == 0 || _trj.PlanComputing)
                _trj.PollDeorbitPlan();
            _far?.Poll(v, true);

            bool mapOn = _trj.DisplayTrajectories;
            bool fltOn = _trj.DisplayInFlight;

            VectorResources.SetButtonStyle(_hdrMapBg, _hdrMapLbl,
                mapOn ? VectorResources.OkFill : VectorResources.WellBg,
                mapOn ? VectorResources.Ok : VectorResources.Line,
                mapOn ? VectorResources.Ok : VectorResources.FgMuted);
            VectorResources.SetButtonStyle(_hdrFltBg, _hdrFltLbl,
                fltOn ? VectorResources.AccentFill : VectorResources.WellBg,
                fltOn ? VectorResources.Accent : VectorResources.Line,
                fltOn ? VectorResources.Accent : VectorResources.FgMuted);

            RefreshGuidFooterButton();

            Color dotCol;
            if (_pickingOnMap)
            {
                dotCol = VectorResources.Accent;
                _statusLbl.text = "CLICK PLANET · ESC CANCEL";
                _statusLbl.color = VectorResources.Accent;
            }
            else if (!string.IsNullOrEmpty(_plotFeedback) && Time.unscaledTime < _plotFeedbackUntil)
            {
                dotCol = VectorResources.Accent;
                _statusLbl.text = _plotFeedback;
                _statusLbl.color = VectorResources.Accent;
            }
            else if (_trj.HasImpact && _trj.HasTarget)
            {
                dotCol = VectorResources.Ok;
                _fmt.Clear();
                _fmt.Append(_trj.AeroModelName);
                _fmt.Append(" · ");
                AppendCompactDist(_trj.TargetDistMeters);
                if (_trj.HasEnergySolver && _trj.HasSolvedBank)
                {
                    _fmt.Append(" · B"); _fmt.AppendFixed(_trj.SolvedBankDeg, 0); _fmt.Append('°');
                }
                _fmt.Commit(_statusLbl);
                _statusLbl.color = _trj.TargetDistMeters < 1500.0 ? VectorResources.Ok : VectorResources.Amber;
            }
            else if (_trj.HasImpact)
            {
                dotCol = VectorResources.Amber;
                _fmt.Clear();
                _fmt.Append(_trj.AeroModelName);
                _fmt.Append(" · T-");
                _fmt.AppendDurationCompact(_trj.TimeTillImpact);
                _fmt.Commit(_statusLbl);
                _statusLbl.color = VectorResources.Fg;
            }
            else
            {
                dotCol = VectorResources.FgDim;
                _statusLbl.text = mapOn ? (_trj.AeroModelName + " · ORBIT") : (_trj.AeroModelName + " · IDLE");
                _statusLbl.color = VectorResources.FgMuted;
            }
            if (_statusDot.FillColor != dotCol)
            {
                _statusDot.FillColor = dotCol;
                _statusDot.SetVerticesDirty();
            }

            _footToggleLbl.text = mapOn ? "HIDE TRAJ" : "SHOW TRAJ";
            VectorResources.SetButtonStyle(_footToggleBg, _footToggleLbl,
                mapOn ? VectorResources.OkFill : VectorResources.AccentFill,
                mapOn ? VectorResources.Ok : VectorResources.Accent,
                mapOn ? VectorResources.Ok : VectorResources.Accent);

            if (_activeTab == 0) SyncPlanTab(forceInputs, v);
            else if (_activeTab == 1) SyncEnergyTab(forceInputs, v);
            else if (_activeTab == 2) SyncImpactTab();
            else if (_activeTab == 3) SyncDescentInputs(forceInputs, v);
            else SyncAdvTab(forceInputs);
        }

        private void SyncPlanTab(bool forceInputs, Vessel v)
        {
            RefreshSitePresets(v);

            _pickMapLbl.text = _pickingOnMap ? "CLICK BODY" : "PICK MAP";
            VectorResources.SetButtonStyle(_pickMapBg, _pickMapLbl,
                _pickingOnMap ? VectorResources.Accent : VectorResources.AccentFill,
                VectorResources.Accent,
                _pickingOnMap ? VectorResources.WellBg : VectorResources.Accent);

            if (_trj.HasTarget)
            {
                _fmt.Clear();
                _fmt.AppendFixed(_trj.TargetLat, 2, false, true); _fmt.Append("°, ");
                _fmt.AppendFixed(_trj.TargetLon, 2, false, true); _fmt.Append('°');
                _fmt.Commit(_planTgtCoordLbl);
                _planTgtCoordLbl.color = VectorResources.Ok;
            }
            else
            {
                _planTgtCoordLbl.text = "NO TARGET";
                _planTgtCoordLbl.color = VectorResources.FgMuted;
            }

            for (int i = 0; i < 3; i++)
            {
                bool on = _cfg.ReentryVehicleClass == i;
                VectorResources.SetButtonStyle(_clsBgs[i], _clsLbls[i],
                    on ? VectorResources.AccentFill : VectorResources.Surface1,
                    on ? VectorResources.Accent : VectorResources.Line,
                    on ? VectorResources.Accent : VectorResources.FgMuted);
            }

            bool earlyMode = _cfg.ReentrySearchMode == 1;
            _searchModeLbl.text = earlyMode ? "EARLY" : "CHEAP";
            VectorResources.SetButtonStyle(_searchModeBg, _searchModeLbl,
                earlyMode ? VectorResources.AccentFill : VectorResources.OkFill,
                earlyMode ? VectorResources.Accent : VectorResources.Ok,
                earlyMode ? VectorResources.Accent : VectorResources.Ok);

            bool autoGuid = _cfg.ReentryAutoArmGuidance;
            _dvModeLbl.text = autoGuid ? "A-GUID" : "MANUAL";
            VectorResources.SetButtonStyle(_dvModeBg, _dvModeLbl,
                autoGuid ? VectorResources.OkFill : VectorResources.Surface1,
                autoGuid ? VectorResources.Ok : VectorResources.Line,
                autoGuid ? VectorResources.Ok : VectorResources.FgMuted);

            bool allow2N = _cfg.ReentryMaxNodes >= 2;
            _maxNodesLbl.text = allow2N ? "2N" : "1N";
            VectorResources.SetButtonStyle(_maxNodesBg, _maxNodesLbl,
                allow2N ? VectorResources.AccentFill : VectorResources.Surface1,
                allow2N ? VectorResources.Accent : VectorResources.Line,
                allow2N ? VectorResources.Accent : VectorResources.Fg2);

            if (_cfg.ReentryForcedPass < 0)
            {
                _passLbl.text = "PASS AUTO";
                _passLbl.color = VectorResources.Accent;
            }
            else
            {
                _fmt.Clear(); _fmt.Append("PASS #"); _fmt.AppendInt(_cfg.ReentryForcedPass); _fmt.Commit(_passLbl);
                _passLbl.color = VectorResources.Amber;
            }

            bool hasMc = _mc != null && _mc.IsInstalled;
            _fCompBg.gameObject.SetActive(hasMc);
            if (hasMc)
            {
                VectorResources.SetButtonStyle(_fCompBg, _fCompLbl,
                    _cfg.ReentryAutoFiniteComp ? VectorResources.AccentFill : VectorResources.Surface1,
                    _cfg.ReentryAutoFiniteComp ? VectorResources.Accent : VectorResources.Line,
                    _cfg.ReentryAutoFiniteComp ? VectorResources.Accent : VectorResources.FgMuted);
            }

            string aoaTag = _cfg.ReentryVehicleClass == 1 ? "MIN AoA" : "MAX AoA";
            if (_aoaInputLbl != null && _aoaInputLbl.text != aoaTag)
                _aoaInputLbl.text = aoaTag;

            if (forceInputs)
            {
                if (!_inpBudgetDv.isFocused)   VectorResources.SetInputTextQuiet(_inpBudgetDv,   _cfg.ReentryBudgetDv.ToString("0", CultureInfo.InvariantCulture));
                if (!_inpMaxAoA.isFocused)     VectorResources.SetInputTextQuiet(_inpMaxAoA,     _cfg.ReentryMaxAoADeg.ToString("0", CultureInfo.InvariantCulture));
                if (!_inpMaxG.isFocused)       VectorResources.SetInputTextQuiet(_inpMaxG,       _cfg.ReentryMaxG.ToString("0.0", CultureInfo.InvariantCulture));
                if (!_inpMaxOrbits.isFocused)  VectorResources.SetInputTextQuiet(_inpMaxOrbits,  _cfg.ReentryMaxOrbitsScan.ToString(CultureInfo.InvariantCulture));
                if (!_inpTaemKm.isFocused)
                {
                    VectorResources.SetInputTextQuiet(_inpTaemKm,
                        _cfg.ReentryTaemDistKm <= 0.05f ? "AUTO" : _cfg.ReentryTaemDistKm.ToString("0.0", CultureInfo.InvariantCulture));
                }
            }

            _btnPlotLbl.text = (_trj.PlanValid && _trj.PlanNodeCount >= 2) ? "PLOT 2 NODES" : "PLOT NODE";

            // Summary Card live state
            if (_trj.PlanComputing)
            {
                _planStatusLbl.text = "SOLVING";
                VectorResources.SetButtonStyle(_planStatusBg, _planStatusLbl, VectorResources.AccentFill, VectorResources.Accent, VectorResources.Accent);
                _planHeadlineLbl.text = "SCANNING ORBITS & 3-DOF ENTRY...";
                _planHeadlineLbl.color = VectorResources.Accent;
            }
            else if (_trj.PlanValid)
            {
                Color sCol = _trj.PlanStatusCode == 1 ? VectorResources.Ok
                    : (_trj.PlanStatusCode == 2 ? VectorResources.Amber : VectorResources.Danger);
                Color sFill = _trj.PlanStatusCode == 1 ? VectorResources.OkFill
                    : (_trj.PlanStatusCode == 2 ? VectorResources.AmberFill : VectorResources.DangerFill);
                _planStatusLbl.text = _trj.PlanStatusCode == 1 ? "GO" : (_trj.PlanStatusCode == 2 ? "MARGIN" : "NO-GO");
                VectorResources.SetButtonStyle(_planStatusBg, _planStatusLbl, sFill, sCol, sCol);

                if (_trj.PlanStatusCode >= 3)
                {
                    _planHeadlineLbl.text = _trj.PlanStatusSummary;
                    _planHeadlineLbl.color = VectorResources.Amber;
                }
                else
                {
                    double tWait = Math.Max(0.0, _trj.PlanBurnUT - Planetarium.GetUniversalTime());
                    _fmt.Clear();
                    _fmt.Append("P#"); _fmt.AppendInt(_trj.PlanSelectedPass);
                    _fmt.Append(_trj.PlanNodeCount >= 2 ? " · 2N · T-" : " · 1N · T-");
                    _fmt.AppendDurationCompact(tWait);
                    _fmt.Append(" · "); _fmt.AppendFixed(_trj.PlanUsedDv, 0);
                    _fmt.Append('/'); _fmt.AppendFixed(_cfg.ReentryBudgetDv, 0);
                    if (_trj.PlanNormalDv >= 3.0)
                    {
                        if (_trj.PlanNodeCount >= 2)
                        {
                            _fmt.Append(" (N"); _fmt.AppendFixed(_trj.PlanNormalDv, 0);
                            _fmt.Append("+R"); _fmt.AppendFixed(_trj.PlanRetroDv, 0); _fmt.Append(')');
                        }
                        else
                        {
                            _fmt.Append(" (R"); _fmt.AppendFixed(_trj.PlanRetroDv, 0);
                            _fmt.Append(" N"); _fmt.AppendFixed(_trj.PlanNormalDv, 0); _fmt.Append(')');
                        }
                    }
                    else if (_trj.PlanNodeCount >= 2 && Math.Abs(_trj.PlanNode1Dv.z) >= 2.0)
                    {
                        _fmt.Append(" (P"); _fmt.AppendFixed(_trj.PlanNode1Dv.z, 0, false, true);
                        _fmt.Append("+R"); _fmt.AppendFixed(_trj.PlanRetroDv, 0); _fmt.Append(')');
                    }
                    else
                    {
                        _fmt.Append(" m/s · γ"); _fmt.AppendFixed(_trj.PlanEntryGammaDeg, 1, false, true); _fmt.Append('°');
                    }
                    _fmt.Commit(_planHeadlineLbl);
                    _planHeadlineLbl.color = VectorResources.Fg;
                }

                _fmt.Clear();
                _fmt.AppendFixed(_trj.PlanCorridorMarginPct, 0); _fmt.Append("% B");
                _fmt.AppendFixed(_trj.PlanNomBank0Deg, 0); _fmt.Append('>'); _fmt.AppendFixed(_trj.PlanNomBankFDeg, 0); _fmt.Append('°');
                _fmt.Commit(_planCorrVal);
                _planCorrVal.color = (_trj.PlanCorridorMarginPct >= 20.0 && _trj.PlanCorridorMarginPct <= 82.0) ? VectorResources.Ok : VectorResources.Amber;

                _fmt.Clear(); _fmt.AppendFixed(_trj.PlanPeakG, 2); _fmt.Append(" G"); _fmt.Commit(_planPeakGVal);
                _planPeakGVal.color = _trj.PlanPeakG > _cfg.ReentryMaxG ? VectorResources.Danger
                    : (_trj.PlanPeakG > _cfg.ReentryMaxG * 0.8 ? VectorResources.Amber : VectorResources.Ok);

                _fmt.Clear(); _fmt.AppendFixed(_trj.PlanPeakHeatNorm * 100.0, 0); _fmt.Append('%'); _fmt.Commit(_planHeatVal);
                _planHeatVal.color = _trj.PlanPeakHeatNorm > 1.0 ? VectorResources.Danger
                    : (_trj.PlanPeakHeatNorm > 0.80 ? VectorResources.Amber : VectorResources.Ok);

                _fmt.Clear(); AppendCompactDist(_trj.PlanMissMeters); _fmt.Commit(_planMissVal);
                _planMissVal.color = _trj.PlanMissMeters < 5000.0 ? VectorResources.Ok : VectorResources.Amber;

                // Reversal schedule readout
                if (_trj.PlanReversalCount > 0)
                {
                    _fmt.Clear();
                    _fmt.AppendInt(_trj.PlanReversalCount);
                    int shown = Math.Min(4, _trj.PlanReversalCount);
                    for (int r = 0; r < shown; r++)
                    {
                        if (_trj.TryGetPlanReversal(r, out _, out double rm, out _, out int sign))
                        {
                            _fmt.Append(" · M"); _fmt.AppendFixed(rm, 1);
                            _fmt.Append(sign >= 0 ? "(R)" : "(L)");
                        }
                    }
                    _fmt.Commit(_planRevLineLbl);
                    _planRevLineLbl.color = VectorResources.Amber;
                }
                else
                {
                    _planRevLineLbl.text = "0 REVERSALS (SINGLE BANK ARC)";
                    _planRevLineLbl.color = VectorResources.Fg2;
                }
            }
            else if (_trj.PlanStatusCode >= 3)
            {
                _planStatusLbl.text = "NO-GO";
                VectorResources.SetButtonStyle(_planStatusBg, _planStatusLbl, VectorResources.DangerFill, VectorResources.Danger, VectorResources.Danger);
                _planHeadlineLbl.text = _trj.PlanStatusSummary;
                _planHeadlineLbl.color = VectorResources.Danger;
                _planCorrVal.text = _planPeakGVal.text = _planHeatVal.text = _planMissVal.text = "--";
                _planRevLineLbl.text = "--";
            }
            else
            {
                _planStatusLbl.text = "READY";
                VectorResources.SetButtonStyle(_planStatusBg, _planStatusLbl, VectorResources.Surface1, VectorResources.Line, VectorResources.FgMuted);
                _planHeadlineLbl.text = _trj.HasTarget ? "CLICK COMPUTE PLAN TO SOLVE PASS" : "PICK TARGET ON MAP OR SELECT SITE";
                _planHeadlineLbl.color = VectorResources.FgMuted;
                _planCorrVal.text = _planPeakGVal.text = _planHeatVal.text = _planMissVal.text = "--";
                _planRevLineLbl.text = "--";
            }

            // Live Auto-Polar Aerodynamic Summary line
            if (_trj.HasEnergySolver && _trj.HasPolar)
            {
                double taemKm = ReentryBankController.ResolveEffectiveTaemDistMeters(v != null ? v.mainBody : null, _cfg, _trj) * 0.001;
                double crKm = _trj.PlanValid && _trj.PlanMaxCrossrangeKm > 0.5 ? _trj.PlanMaxCrossrangeKm : _trj.EstMaxCrossrangeKm;
                _fmt.Clear();
                _fmt.Append("L/D "); _fmt.AppendFixed(_trj.HypersonicLD, 2);
                _fmt.Append(" · OPT "); _fmt.AppendFixed(_trj.BestLdAoADeg, 1);
                _fmt.Append("° · CR ±"); _fmt.AppendFixed(crKm, 0);
                double gateAltKm = ReentryBankController.ResolveSkyGateAltMeters(v != null ? v.mainBody : null, _cfg) * 0.001;
                if (gateAltKm > 0.5)
                {
                    _fmt.Append(" km · GATE "); _fmt.AppendFixed(gateAltKm, 0); _fmt.Append("km");
                }
                else
                {
                    _fmt.Append(" km · TAEM "); _fmt.AppendFixed(taemKm, 1); _fmt.Append(" km");
                }
                _fmt.Commit(_planPolarLineLbl);
                _planPolarLineLbl.color = VectorResources.Accent;
            }
            else
            {
                _planPolarLineLbl.text = "WAITING FOR AERO SNAPSHOT...";
                _planPolarLineLbl.color = VectorResources.FgMuted;
            }
        }

        private void SyncEnergyTab(bool forceInputs, Vessel v)
        {
            bool sturn = _cfg.ReentryMode == ReentryGuidMode.BankSTurn;

            VectorResources.SetButtonStyle(_modeDirBg, _modeDirLbl,
                !sturn ? VectorResources.AccentFill : VectorResources.Surface1,
                !sturn ? VectorResources.Accent : VectorResources.Line,
                !sturn ? VectorResources.Accent : VectorResources.FgMuted);
            VectorResources.SetButtonStyle(_modeSTurnBg, _modeSTurnLbl,
                sturn ? VectorResources.OkFill : VectorResources.Surface1,
                sturn ? VectorResources.Ok : VectorResources.Line,
                sturn ? VectorResources.Ok : VectorResources.FgMuted);

            VectorResources.SetButtonStyle(_flipBg, _flipLbl,
                sturn ? VectorResources.AmberFill : VectorResources.WellBg,
                sturn ? VectorResources.Amber : VectorResources.LineSoft,
                sturn ? VectorResources.Amber : VectorResources.FgDim);

            VectorResources.SetButtonStyle(_fptBg, _fptLbl,
                _cfg.ReentryShowFootprint ? VectorResources.AccentFill : VectorResources.Surface1,
                _cfg.ReentryShowFootprint ? VectorResources.Accent : VectorResources.Line,
                _cfg.ReentryShowFootprint ? VectorResources.Accent : VectorResources.FgMuted);

            _liftPolLbl.text = _cfg.ReentryInvertLift ? "LIFT INV" : "LIFT NML";
            VectorResources.SetButtonStyle(_liftPolBg, _liftPolLbl,
                _cfg.ReentryInvertLift ? VectorResources.AmberFill : VectorResources.Surface1,
                _cfg.ReentryInvertLift ? VectorResources.Amber : VectorResources.Line,
                _cfg.ReentryInvertLift ? VectorResources.Amber : VectorResources.Fg2);

            _autoAoALbl.text = _cfg.ReentryUseAutoAoA ? "AUTO AoA" : "4-BAND AoA";
            VectorResources.SetButtonStyle(_autoAoABg, _autoAoALbl,
                _cfg.ReentryUseAutoAoA ? VectorResources.OkFill : VectorResources.Surface1,
                _cfg.ReentryUseAutoAoA ? VectorResources.Ok : VectorResources.Line,
                _cfg.ReentryUseAutoAoA ? VectorResources.Ok : VectorResources.Fg2);

            _biasEnLbl.text = _cfg.ReentryOnlineAeroBias ? "BIAS ON" : "BIAS OFF";
            VectorResources.SetButtonStyle(_biasEnBg, _biasEnLbl,
                _cfg.ReentryOnlineAeroBias ? VectorResources.AccentFill : VectorResources.Surface1,
                _cfg.ReentryOnlineAeroBias ? VectorResources.Accent : VectorResources.Line,
                _cfg.ReentryOnlineAeroBias ? VectorResources.Accent : VectorResources.FgMuted);

            VectorResources.SetButtonStyle(_aoaModBg, _aoaModLbl,
                _cfg.ReentryAoAModulation ? VectorResources.OkFill : VectorResources.Surface1,
                _cfg.ReentryAoAModulation ? VectorResources.Ok : VectorResources.Line,
                _cfg.ReentryAoAModulation ? VectorResources.Ok : VectorResources.FgMuted);

            ReentryRcsSupervisor rcsSup = _getRcsSup != null ? _getRcsSup() : null;
            RcsSupervisorStatus rcsSt = (_cfg.ReentryAutoRcsOff && rcsSup != null) ? rcsSup.Status : RcsSupervisorStatus.Idle;
            string rcsBtnTxt = "A-RCS";
            Color rcsFill = _cfg.ReentryAutoRcsOff ? VectorResources.OkFill : VectorResources.Surface1;
            Color rcsBorder = _cfg.ReentryAutoRcsOff ? VectorResources.Ok : VectorResources.Line;
            Color rcsFg = _cfg.ReentryAutoRcsOff ? VectorResources.Ok : VectorResources.FgMuted;
            if (_cfg.ReentryAutoRcsOff && _getTrjGuidActive != null && _getTrjGuidActive())
            {
                switch (rcsSt)
                {
                    case RcsSupervisorStatus.StandbyOff:
                        rcsBtnTxt = "RCS STBY";
                        rcsFill = VectorResources.AccentFill; rcsBorder = VectorResources.Accent; rcsFg = VectorResources.Accent;
                        break;
                    case RcsSupervisorStatus.AssistOn:
                        rcsBtnTxt = "RCS ASST";
                        rcsFill = VectorResources.AmberFill; rcsBorder = VectorResources.Amber; rcsFg = VectorResources.Amber;
                        break;
                    case RcsSupervisorStatus.LockedOnUnstable:
                        rcsBtnTxt = "RCS LOCK";
                        rcsFill = VectorResources.AmberFill; rcsBorder = VectorResources.Amber; rcsFg = VectorResources.Amber;
                        break;
                    case RcsSupervisorStatus.PilotOverride:
                        rcsBtnTxt = "RCS MAN";
                        rcsFill = VectorResources.AccentFill; rcsBorder = VectorResources.Accent; rcsFg = VectorResources.Accent;
                        break;
                }
            }
            if (_autoRcsLbl.text != rcsBtnTxt) _autoRcsLbl.text = rcsBtnTxt;
            VectorResources.SetButtonStyle(_autoRcsBg, _autoRcsLbl, rcsFill, rcsBorder, rcsFg);

            _taemEnLbl.text = _cfg.ReentryVehicleClass == 1 ? "AUTO LAND" : "SKY GATE";
            VectorResources.SetButtonStyle(_taemEnBg, _taemEnLbl,
                _cfg.ReentryEnableTaemHac ? VectorResources.OkFill : VectorResources.Surface1,
                _cfg.ReentryEnableTaemHac ? VectorResources.Ok : VectorResources.Line,
                _cfg.ReentryEnableTaemHac ? VectorResources.Ok : VectorResources.FgMuted);

            TaemHacController tc = _getTaemCtrl != null ? _getTaemCtrl() : null;
            bool hasRwy = tc != null && tc.ActiveRunway.Valid;
            int rwyNumA = hasRwy ? RunwayDefinition.HeadingToRunwayNumber(tc.ActiveRunway.HeadingABDeg) : 9;
            int rwyNumB = hasRwy ? RunwayDefinition.HeadingToRunwayNumber(tc.ActiveRunway.HeadingABDeg + 180.0) : 27;
            if (_cfg.ReentryRunwayEndPref == 0)
            {
                _fmt.Clear(); _fmt.Append("AUTO R");
                int curN = hasRwy ? tc.ActiveRunwayNumber : rwyNumA;
                if (curN < 10) _fmt.Append('0');
                _fmt.AppendInt(curN);
                _fmt.Commit(_rwyEndLbl);
                VectorResources.SetButtonStyle(_rwyEndBg, _rwyEndLbl, VectorResources.AccentFill, VectorResources.Accent, VectorResources.Accent);
            }
            else
            {
                int selN = _cfg.ReentryRunwayEndPref == 1 ? rwyNumA : rwyNumB;
                _fmt.Clear(); _fmt.Append("RWY ");
                if (selN < 10) _fmt.Append('0');
                _fmt.AppendInt(selN);
                _fmt.Commit(_rwyEndLbl);
                VectorResources.SetButtonStyle(_rwyEndBg, _rwyEndLbl, VectorResources.OkFill, VectorResources.Ok, VectorResources.Ok);
            }

            bool brkModulating = tc != null && tc.SpeedbrakeFraction > 0.03f;
            VectorResources.SetButtonStyle(_autoBrkBg, _autoBrkLbl,
                brkModulating ? VectorResources.AmberFill : (_cfg.ReentryAutoSpeedbrake ? VectorResources.OkFill : VectorResources.Surface1),
                brkModulating ? VectorResources.Amber : (_cfg.ReentryAutoSpeedbrake ? VectorResources.Ok : VectorResources.Line),
                brkModulating ? VectorResources.Amber : (_cfg.ReentryAutoSpeedbrake ? VectorResources.Ok : VectorResources.FgMuted));

            PlaneModeController pm = _getPlaneMode != null ? _getPlaneMode() : null;
            bool planeOn = pm != null && pm.IsEnabled;
            _handoffLbl.text = planeOn ? "PLANE ON" : "PLANE";
            VectorResources.SetButtonStyle(_handoffBg, _handoffLbl,
                planeOn ? VectorResources.OkFill : VectorResources.Surface1,
                planeOn ? VectorResources.Ok : VectorResources.Line,
                planeOn ? VectorResources.Ok : VectorResources.FgMuted);

            ReentryBankController bc = _getBankCtrl != null ? _getBankCtrl() : null;
            bool constrained = (bc != null && bc.IsPathConstrained) || _trj.PathConstraintActive;
            _corridorChart.UpdateFromBridge(_trj, v, constrained);

            StarshipLandingController sc = _getStarshipCtrl != null ? _getStarshipCtrl() : null;
            bool starshipLive = sturn && _cfg.ReentryVehicleClass == 1 && sc != null && sc.Phase != StarshipPhase.Inactive && v != null;
            bool manualIlsPostHandoff = _cfg.ReentryVehicleClass == 0 && tc != null && tc.Phase == TaemPhase.HandedOff && v != null && !v.LandedOrSplashed;
            bool taemLive = !starshipLive && ((sturn && _cfg.ReentryVehicleClass == 0 && bc != null && bc.IsTerminalExtensionActive && tc != null && tc.Phase != TaemPhase.Inactive) || manualIlsPostHandoff);

            if (starshipLive)
            {
                Color pCol, pFill;
                string pTxt;
                switch (sc.Phase)
                {
                    case StarshipPhase.SkydiverGlide: pTxt = "SKYDIVE GLIDE"; pCol = VectorResources.Accent; pFill = VectorResources.AccentFill; break;
                    case StarshipPhase.FlipManeuver:  pTxt = "FLIP MANEUVER"; pCol = VectorResources.Amber;  pFill = VectorResources.AmberFill;  break;
                    case StarshipPhase.PoweredLanding: pTxt = "POWERED LAND"; pCol = VectorResources.Ok;     pFill = VectorResources.OkFill;     break;
                    default:                          pTxt = "TOUCHDOWN";     pCol = VectorResources.Ok;     pFill = VectorResources.OkFill;     break;
                }
                _guidPhaseLbl.text = pTxt;
                VectorResources.SetButtonStyle(_guidPhaseBg, _guidPhaseLbl, pFill, pCol, pCol);

                if (sc.Phase == StarshipPhase.FlipManeuver || sc.Phase == StarshipPhase.PoweredLanding)
                {
                    _fmt.Clear(); _fmt.Append("THR "); _fmt.AppendInt(Mathf.RoundToInt(sc.CommandedThrottle * 100f)); _fmt.Append('%');
                    _fmt.Commit(_nextFlipLbl);
                    VectorResources.SetButtonStyle(_nextFlipBg, _nextFlipLbl, VectorResources.AmberFill, VectorResources.Amber, VectorResources.Amber);
                }
                else
                {
                    _fmt.Clear(); _fmt.Append("FLIP "); _fmt.AppendFixed(sc.FlipAltMeters, 0); _fmt.Append('m');
                    _fmt.Commit(_nextFlipLbl);
                    VectorResources.SetButtonStyle(_nextFlipBg, _nextFlipLbl, VectorResources.WellBg, VectorResources.Line, VectorResources.Accent);
                }

                _gaugeTopTag.text = "TILT";
                _gaugeBotTag.text = "LZ";
                float tiltClamped = Mathf.Clamp((float)sc.TiltFromUpDeg, 0f, 90f);
                float lzClamped = Mathf.Clamp((float)(sc.DistToLzMeters * 0.05), 0f, 90f);
                _bankGauge.SetState(true, ReentryBankPhase.Terminal, 90f, 0f, tiltClamped, 0f, lzClamped, 15f);

                _fmt.Clear(); _fmt.AppendFixed(sc.TiltFromUpDeg, 1); _fmt.Append("° UP"); _fmt.Commit(_gaugeBankLbl);
                _fmt.Clear(); AppendCompactDist(sc.DistToLzMeters); _fmt.Commit(_gaugeCorrLbl);

                _fmt.Clear();
                _fmt.Append("AGL "); AppendCompactDist(sc.LegAltMeters);
                _fmt.Append(" · V "); _fmt.AppendFixed(sc.VertSpeedMs, 1, false, true); _fmt.Append("m/s");
                _fmt.Commit(_enAoALbl);

                _fmt.Clear();
                _fmt.Append("H-SPD "); _fmt.AppendFixed(sc.HorizSpeedMs, 1);
                _fmt.Append(" · LZ "); AppendCompactDist(sc.DistToLzMeters);
                _fmt.Commit(_enErrLbl);
                _enErrLbl.color = sc.DistToLzMeters < 25.0 ? VectorResources.Ok : VectorResources.Fg2;

                _fmt.Clear();
                _fmt.Append("TWR "); _fmt.AppendFixed(sc.LiveTwr, 2);
                _fmt.Append(" · FLIP "); _fmt.AppendFixed(sc.FlipAltMeters, 0); _fmt.Append('m');
                _fmt.Commit(_enHeatLbl);
                _enHeatLbl.color = sc.LiveTwr < 1.25 ? VectorResources.Danger : VectorResources.Fg2;

                _enBiasLbl.text = sc.Phase == StarshipPhase.SkydiverGlide ? "BELLY-FLOP -> FLIP -> LAND" : "50Hz POWERED LANDING";
            }
            else if (taemLive)
            {
                // Seamless ILS / Sky Gate HUD mode during TO LINE acquisition AND manual post-handoff Cone/Final flight!
                Color pCol, pFill;
                _fmt.Clear();
                switch (tc.Phase)
                {
                    case TaemPhase.Acquisition:
                        _fmt.Append("TO GATE · R");
                        if (tc.ActiveRunwayNumber < 10) _fmt.Append('0');
                        _fmt.AppendInt(tc.ActiveRunwayNumber);
                        pCol = VectorResources.Accent; pFill = VectorResources.AccentFill;
                        break;
                    default:
                        _fmt.Append(planeOn ? "PILOT · PLANE" : "PILOT CTRL");
                        pCol = VectorResources.Ok; pFill = VectorResources.OkFill;
                        break;
                }
                _fmt.Commit(_guidPhaseLbl);
                VectorResources.SetButtonStyle(_guidPhaseBg, _guidPhaseLbl, pFill, pCol, pCol);

                if (tc.HasAirbrakes && _cfg.ReentryAutoSpeedbrake)
                {
                    _fmt.Clear(); _fmt.Append("BRK "); _fmt.AppendInt(Mathf.RoundToInt(tc.SpeedbrakeFraction * 100f)); _fmt.Append('%');
                    _fmt.Commit(_nextFlipLbl);
                    VectorResources.SetButtonStyle(_nextFlipBg, _nextFlipLbl,
                        brkModulating ? VectorResources.AmberFill : VectorResources.WellBg,
                        brkModulating ? VectorResources.Amber : VectorResources.Line,
                        brkModulating ? VectorResources.Amber : VectorResources.FgMuted);
                }
                else
                {
                    _fmt.Clear(); _fmt.Append("GS -"); _fmt.AppendFixed(tc.TargetGlideslopeDeg, 1); _fmt.Append('°');
                    _fmt.Commit(_nextFlipLbl);
                    VectorResources.SetButtonStyle(_nextFlipBg, _nextFlipLbl, VectorResources.WellBg, VectorResources.Line, VectorResources.Accent);
                }

                // Reuse zero-GC dual gauge as live ILS LOC (top: +/-500 m) & GS (bottom: +/-60 m safe zone)!
                _gaugeTopTag.text = "LOC";
                _gaugeBotTag.text = "GS";
                float locScaled = Mathf.Clamp((float)(tc.LocalizerOffsetMeters / 500.0) * 90f, -90f, 90f);
                float gsClamped = Mathf.Clamp((float)tc.GlideslopeAltErrMeters, -120f, 120f);
                _bankGauge.SetState(true, ReentryBankPhase.Terminal, 90f, 0f, locScaled, 0f, gsClamped, 60f);

                _fmt.Clear();
                _fmt.Append(tc.LocalizerOffsetMeters >= 0.0 ? "R " : "L ");
                AppendCompactDist(Math.Abs(tc.LocalizerOffsetMeters));
                _fmt.Commit(_gaugeBankLbl);

                _fmt.Clear();
                _fmt.Append(tc.GlideslopeAltErrMeters >= 0.0 ? "+" : "-");
                AppendCompactDist(Math.Abs(tc.GlideslopeAltErrMeters));
                _fmt.Commit(_gaugeCorrLbl);

                _fmt.Clear();
                _fmt.Append("RWY ");
                if (tc.ActiveRunwayNumber < 10) _fmt.Append('0');
                _fmt.AppendInt(tc.ActiveRunwayNumber);
                _fmt.Append(" · "); AppendCompactDist(tc.DistToThresholdMeters);
                _fmt.Append(" · "); _fmt.AppendFixed(tc.CurrentEasMs, 0); _fmt.Append("m/s");
                _fmt.Commit(_enAoALbl);

                _fmt.Clear();
                _fmt.Append("TRK "); _fmt.AppendFixed(tc.TrackErrDeg, 1, false, true);
                _fmt.Append("° · B "); _fmt.AppendFixed(tc.CommandedBankDeg, 0, false, true); _fmt.Append('°');
                _fmt.Commit(_enErrLbl);
                _enErrLbl.color = Math.Abs(tc.LocalizerOffsetMeters) < 60.0 ? VectorResources.Ok : VectorResources.Fg2;

                _fmt.Clear();
                _fmt.Append("HAC R"); _fmt.AppendFixed(tc.HacRadiusMeters * 0.001, 1);
                _fmt.Append("km · E "); _fmt.Append(tc.EnergyErrMeters >= 0.0 ? "+" : "-");
                AppendCompactDist(Math.Abs(tc.EnergyErrMeters));
                _fmt.Commit(_enHeatLbl);
                _enHeatLbl.color = Math.Abs(tc.EnergyErrMeters) > 900.0 ? VectorResources.Amber : VectorResources.Fg2;

                _fmt.Clear();
                _fmt.Append(tc.ActiveRunway.IsLive3D ? "LIVE 3D · " : "CFG RWY · ");
                _fmt.Append(planeOn ? "A/D ROL · Q/E YAW" : "GATE HANDOFF");
                _fmt.Commit(_enBiasLbl);
            }
            else if (sturn && bc != null)
            {
                _gaugeTopTag.text = "BANK";
                _gaugeBotTag.text = "AZM";
                Color pCol, pFill;
                _fmt.Clear();
                switch (bc.Phase)
                {
                    case ReentryBankPhase.WaitQ:
                        _fmt.Append("WAIT Q · B"); _fmt.AppendFixed(bc.TargetBankMagDeg, 0); _fmt.Append('°');
                        pCol = VectorResources.Accent; pFill = VectorResources.AccentFill;
                        break;
                    case ReentryBankPhase.Reversing:
                        _fmt.Append(bc.BankSign >= 0 ? "REV > R " : "REV > L ");
                        _fmt.AppendFixed(bc.TargetBankMagDeg, 0); _fmt.Append('°');
                        pCol = VectorResources.Amber; pFill = VectorResources.AmberFill;
                        break;
                    case ReentryBankPhase.Terminal:
                        _fmt.Append("TAEM HANDOFF");
                        pCol = VectorResources.Ok; pFill = VectorResources.OkFill;
                        break;
                    case ReentryBankPhase.HoldRight:
                    case ReentryBankPhase.HoldLeft:
                        _fmt.Append(bc.BankSign >= 0 ? "R " : "L ");
                        _fmt.AppendFixed(Math.Abs(bc.CommandedBankDeg), 0); _fmt.Append('°');
                        _fmt.Append(constrained ? " · GUARD" : (bc.UsingFnpegSolver ? " · FNPEG" : " · PROP"));
                        pCol = constrained ? VectorResources.Danger : VectorResources.Ok;
                        pFill = constrained ? VectorResources.DangerFill : VectorResources.OkFill;
                        break;
                    default:
                        _fmt.Append("FNPEG RDY");
                        pCol = VectorResources.Fg2; pFill = VectorResources.WellBg;
                        break;
                }
                _fmt.Commit(_guidPhaseLbl);
                VectorResources.SetButtonStyle(_guidPhaseBg, _guidPhaseLbl, pFill, pCol, pCol);

                if (bc.NextReversalCountdownSec > 0.5)
                {
                    _fmt.Clear(); _fmt.Append("FLIP "); _fmt.AppendDurationCompact(bc.NextReversalCountdownSec);
                    _fmt.Commit(_nextFlipLbl);
                    bool soon = bc.NextReversalCountdownSec < 25.0;
                    VectorResources.SetButtonStyle(_nextFlipBg, _nextFlipLbl,
                        soon ? VectorResources.AmberFill : VectorResources.WellBg,
                        soon ? VectorResources.Amber : VectorResources.Line,
                        soon ? VectorResources.Amber : VectorResources.Fg2);
                }
                else
                {
                    _nextFlipLbl.text = _trj.ReversalCount > 0 ? ("REVS " + _trj.ReversalCount) : "NO FLIP";
                    VectorResources.SetButtonStyle(_nextFlipBg, _nextFlipLbl, VectorResources.WellBg, VectorResources.Line, VectorResources.FgMuted);
                }

                float tgtSigned = bc.BankSign * bc.TargetBankMagDeg;
                _bankGauge.SetState(true, bc.Phase, _cfg.ReentryMaxBankDeg, bc.CommandedBankDeg,
                    bc.CurrentVesselBankDeg, tgtSigned, bc.AzimuthErrDeg, bc.ActiveCorridorDeg);

                _fmt.Clear();
                _fmt.AppendFixed(bc.CommandedBankDeg, 0, false, true); _fmt.Append("° / ");
                _fmt.AppendFixed(bc.CurrentVesselBankDeg, 0, false, true); _fmt.Append('°');
                _fmt.Commit(_gaugeBankLbl);

                _fmt.Clear();
                _fmt.AppendFixed(bc.AzimuthErrDeg, 1, false, true); _fmt.Append("° / ±");
                _fmt.AppendFixed(bc.ActiveCorridorDeg, 1); _fmt.Append('°');
                _fmt.Commit(_gaugeCorrLbl);

                _fmt.Clear();
                _fmt.Append("AoA "); _fmt.AppendFixed(bc.CommandedAoADeg, 1); _fmt.Append("° · B ");
                _fmt.AppendFixed(_trj.SolvedBankDeg, 0); _fmt.Append('>'); _fmt.AppendFixed(_trj.SolvedBankFDeg, 0); _fmt.Append('°');
                _fmt.Commit(_enAoALbl);

                float liveHeatPct = Mathf.Max(bc.LiveHeatNorm, (float)_trj.PeakHeatNorm) * 100f;
                _fmt.Clear();
                _fmt.Append("HEAT "); _fmt.AppendFixed(liveHeatPct, 0); _fmt.Append("% · PK ");
                _fmt.AppendFixed(_trj.MaxGForce, 1); _fmt.Append("G");
                _fmt.Commit(_enHeatLbl);
                _enHeatLbl.color = liveHeatPct > 95f ? VectorResources.Danger : (liveHeatPct > 75f ? VectorResources.Amber : VectorResources.Fg2);
            }
            else
            {
                _gaugeTopTag.text = "BANK";
                _gaugeBotTag.text = "AZM";
                _guidPhaseLbl.text = sturn ? "FNPEG IDLE" : "DIRECT MODE";
                VectorResources.SetButtonStyle(_guidPhaseBg, _guidPhaseLbl, VectorResources.WellBg, VectorResources.Line, VectorResources.FgMuted);
                _nextFlipLbl.text = "--";
                VectorResources.SetButtonStyle(_nextFlipBg, _nextFlipLbl, VectorResources.WellBg, VectorResources.Line, VectorResources.FgMuted);
                _bankGauge.SetState(false, ReentryBankPhase.Idle, _cfg.ReentryMaxBankDeg, 0f, 0f, 0f, 0f, _cfg.ReentryCorridorDeg);
                _gaugeBankLbl.text = "LEVEL";
                _gaugeCorrLbl.text = "DIRECT";
                _enAoALbl.text = "AoA -- · DIRECT";
                _enHeatLbl.text = "HEAT -- · PK --";
            }

            if (!taemLive && !starshipLive)
            {
                if (_trj.HasTarget && _trj.HasImpact)
                {
                    _fmt.Clear();
                    _fmt.Append("DR "); _fmt.Append(_trj.DownrangeErrMeters >= 0.0 ? '+' : '-');
                    AppendCompactDist(Math.Abs(_trj.DownrangeErrMeters));
                    _fmt.Append(" · CR "); _fmt.Append(_trj.CrossrangeErrMeters >= 0.0 ? 'L' : 'R');
                    AppendCompactDist(Math.Abs(_trj.CrossrangeErrMeters));
                    _fmt.Commit(_enErrLbl);
                    _enErrLbl.color = _trj.TargetDistMeters < 1500.0 ? VectorResources.Ok : VectorResources.Fg2;
                }
                else
                {
                    _enErrLbl.text = "DR -- · CR --";
                    _enErrLbl.color = VectorResources.FgMuted;
                }

                _fmt.Clear();
                _fmt.Append("kD "); _fmt.AppendFixed(_trj.AeroDragBias, 2);
                _fmt.Append(" · kL "); _fmt.AppendFixed(_trj.AeroLiftBias, 2);
                _fmt.Append(" · C "); _fmt.AppendFixed(_trj.CorridorMarginPct, 0); _fmt.Append('%');
                _fmt.Commit(_enBiasLbl);
            }

            string aoaTag = _cfg.ReentryVehicleClass == 1 ? "MIN AoA" : "MAX AoA";
            if (_aoaInputLbl != null && _aoaInputLbl.text != aoaTag)
                _aoaInputLbl.text = aoaTag;

            if (forceInputs)
            {
                if (!_inpGsDeg.isFocused)    VectorResources.SetInputTextQuiet(_inpGsDeg,    _cfg.ReentryGlideslopeDeg.ToString("0.0", CultureInfo.InvariantCulture));
                if (!_inpRwyHdg.isFocused)
                {
                    double dispHdg = hasRwy ? tc.ActiveRunwayHeadingDeg : _cfg.ReentryCustomRunwayHdgDeg;
                    VectorResources.SetInputTextQuiet(_inpRwyHdg, dispHdg.ToString("000", CultureInfo.InvariantCulture));
                }
                if (!_inpMaxBank.isFocused)  VectorResources.SetInputTextQuiet(_inpMaxBank,  _cfg.ReentryMaxBankDeg.ToString("0", CultureInfo.InvariantCulture));
                if (!_inpCorr.isFocused)     VectorResources.SetInputTextQuiet(_inpCorr,     _cfg.ReentryCorridorDeg.ToString("0.0", CultureInfo.InvariantCulture));
                if (!_inpRollRate.isFocused) VectorResources.SetInputTextQuiet(_inpRollRate, _cfg.ReentryRollRateDegSec.ToString("0.0", CultureInfo.InvariantCulture));
                if (!_inpCutMach.isFocused)  VectorResources.SetInputTextQuiet(_inpCutMach,  _cfg.ReentryCutoffMach.ToString("0.0", CultureInfo.InvariantCulture));
                if (!_inpFixBank.isFocused)  VectorResources.SetInputTextQuiet(_inpFixBank,  _cfg.ReentryFixedBankDeg.ToString("0", CultureInfo.InvariantCulture));
            }
        }

        private void SyncImpactTab()
        {
            if (_trj.HasImpact)
            {
                _fmt.FormatDurationCompact(_trj.TimeTillImpact);
                _fmt.Commit(_impTimeVal);
                _impTimeVal.color = _trj.TimeTillImpact < 60.0 ? VectorResources.Amber : VectorResources.Fg;

                _fmt.Clear(); _fmt.AppendFixed(_trj.MaxGForce, 2); _fmt.Append(" G"); _fmt.Commit(_impPeakGVal);
                _impPeakGVal.color = _trj.MaxGForce > 6f ? VectorResources.Danger : (_trj.MaxGForce > 3.5f ? VectorResources.Amber : VectorResources.Ok);

                _fmt.Clear(); _fmt.AppendFixed(_trj.ImpactVertSpd, 1); _fmt.Append(" m/s"); _fmt.Commit(_impVertVal);
                _fmt.Clear(); _fmt.AppendFixed(_trj.ImpactHorizSpd, 1); _fmt.Append(" m/s"); _fmt.Commit(_impHorizVal);

                _fmt.Clear();
                _fmt.AppendFixed(_trj.ImpactLat, 3, false, true); _fmt.Append("°, ");
                _fmt.AppendFixed(_trj.ImpactLon, 3, false, true); _fmt.Append('°');
                _fmt.Commit(_impCoordLbl);
            }
            else
            {
                _impTimeVal.text = "--"; _impTimeVal.color = VectorResources.FgMuted;
                _impPeakGVal.text = "--"; _impPeakGVal.color = VectorResources.FgMuted;
                _impVertVal.text = "--";
                _impHorizVal.text = "--";
                _impCoordLbl.text = "NO IMPACT";
            }

            if (_trj.HasTarget)
            {
                _fmt.Clear();
                _fmt.Append(_trj.TargetBodyName); _fmt.Append(' ');
                _fmt.AppendFixed(_trj.TargetLat, 2, false, true); _fmt.Append("°, ");
                _fmt.AppendFixed(_trj.TargetLon, 2, false, true); _fmt.Append('°');
                _fmt.Commit(_tgtHdrInfo);
                _tgtHdrInfo.color = VectorResources.Ok;

                if (_trj.HasImpact)
                {
                    _fmt.FormatDistance(_trj.TargetDistMeters, false);
                    _fmt.Commit(_tgtDistVal);
                    _tgtDistVal.color = _trj.TargetDistMeters < 1000.0 ? VectorResources.Ok
                        : (_trj.TargetDistMeters < 10000.0 ? VectorResources.Amber : VectorResources.Fg);

                    _fmt.Clear(); _fmt.Append(_trj.TargetNorthMeters >= 0.0 ? "N " : "S ");
                    AppendCompactDist(Math.Abs(_trj.TargetNorthMeters));
                    _fmt.Commit(_tgtNsVal);

                    _fmt.Clear(); _fmt.Append(_trj.TargetEastMeters >= 0.0 ? "E " : "W ");
                    AppendCompactDist(Math.Abs(_trj.TargetEastMeters));
                    _fmt.Commit(_tgtEwVal);
                }
                else
                {
                    _tgtDistVal.text = "--"; _tgtDistVal.color = VectorResources.FgMuted;
                    _tgtNsVal.text = "--"; _tgtEwVal.text = "--";
                }
            }
            else
            {
                _tgtHdrInfo.text = "NO TARGET"; _tgtHdrInfo.color = VectorResources.FgMuted;
                _tgtDistVal.text = "--"; _tgtDistVal.color = VectorResources.FgMuted;
                _tgtNsVal.text = "--"; _tgtEwVal.text = "--";
            }

            bool fixedOn = _trj.BodyFixedMode;
            bool fullOn = _trj.DisplayComplete;
            bool cacheOn = _trj.UseCache;

            VectorResources.SetButtonStyle(_btnFixedBg, _btnFixedLbl,
                fixedOn ? VectorResources.AccentFill : VectorResources.Surface1,
                fixedOn ? VectorResources.Accent : VectorResources.Line,
                fixedOn ? VectorResources.Accent : VectorResources.FgMuted);
            VectorResources.SetButtonStyle(_btnFullBg, _btnFullLbl,
                fullOn ? VectorResources.AccentFill : VectorResources.Surface1,
                fullOn ? VectorResources.Accent : VectorResources.Line,
                fullOn ? VectorResources.Accent : VectorResources.FgMuted);
            _btnCacheLbl.text = cacheOn ? "CACHE" : "EXACT";
            VectorResources.SetButtonStyle(_btnCacheBg, _btnCacheLbl,
                !cacheOn ? VectorResources.AmberFill : VectorResources.Surface1,
                !cacheOn ? VectorResources.Amber : VectorResources.Line,
                !cacheOn ? VectorResources.Amber : VectorResources.Fg2);

            if (_far != null && _far.IsInstalled && _far.HasValidData)
            {
                _fmt.Clear();
                if (_far.Status >= FarFlightStatus.MinorStall)
                {
                    _fmt.Append("STALL "); _fmt.AppendFixed(_far.StallFrac * 100.0, 0); _fmt.Append("% · ");
                    _aeroLineLbl.color = _far.Status == FarFlightStatus.MajorStall ? VectorResources.Danger : VectorResources.Amber;
                }
                else
                {
                    _fmt.Append(_far.HasValidVoxel ? "FAR · " : "VOXEL.. · ");
                    _aeroLineLbl.color = _far.HasValidVoxel ? VectorResources.Fg2 : VectorResources.Amber;
                }
                _fmt.Append("AoA "); _fmt.AppendFixed(_far.AoA, 1, false, true); _fmt.Append("° · L/D ");
                _fmt.AppendFixed(_far.LiftToDrag, 2);
                if (_far.FlapSetting >= 0) { _fmt.Append(" · F"); _fmt.AppendInt(_far.FlapSetting); }
                _fmt.Commit(_aeroLineLbl);

                bool hasFlaps = _far.FlapSetting >= 0;
                _farFlapDnBg.gameObject.SetActive(hasFlaps);
                _farFlapUpBg.gameObject.SetActive(hasFlaps);
                _farSplBg.gameObject.SetActive(true);
                VectorResources.SetButtonStyle(_farSplBg, _farSplLbl,
                    _far.SpoilersActive ? VectorResources.AmberFill : VectorResources.Surface1,
                    _far.SpoilersActive ? VectorResources.Amber : VectorResources.Line,
                    _far.SpoilersActive ? VectorResources.Amber : VectorResources.FgMuted);
            }
            else
            {
                Vessel av = FlightGlobals.ActiveVessel;
                _farFlapDnBg.gameObject.SetActive(false);
                _farFlapUpBg.gameObject.SetActive(false);
                bool hasBrk = QueryStockAirbrakes(av, out bool brkOn);
                _farSplBg.gameObject.SetActive(hasBrk);
                if (hasBrk)
                {
                    _farSplLbl.text = brkOn ? "BRK ON" : "BRK";
                    VectorResources.SetButtonStyle(_farSplBg, _farSplLbl,
                        brkOn ? VectorResources.AmberFill : VectorResources.Surface1,
                        brkOn ? VectorResources.Amber : VectorResources.Line,
                        brkOn ? VectorResources.Amber : VectorResources.FgMuted);
                }

                _fmt.Clear();
                _fmt.Append(_trj.AeroModelName);
                if (av != null && av.dynamicPressurekPa > 0.01 && av.srfSpeed > 5.0)
                {
                    KerBridge.ComputeStockSignedAoASlip(av, out double sAoa, out _);
                    _fmt.Append(" · AoA "); _fmt.AppendFixed(sAoa, 1, false, true); _fmt.Append("°");
                    if (_trj.HasPolar)
                    {
                        _fmt.Append(" · L/D "); _fmt.AppendFixed(av.mach > 4.0 ? _trj.HypersonicLD : _trj.SupersonicLD, 2);
                    }
                    _aeroLineLbl.color = VectorResources.Fg2;
                }
                else
                {
                    _fmt.Append(" · "); _fmt.AppendFixed(_trj.SolveMs, 2); _fmt.Append(" ms");
                    _aeroLineLbl.color = VectorResources.FgMuted;
                }
                _fmt.Commit(_aeroLineLbl);
            }
        }

        private void SyncDescentInputs(bool forceInputs, Vessel v = null)
        {
            if (v == null) v = FlightGlobals.ActiveVessel;
            bool autoMode = _cfg.ReentryUseAutoAoA;
            VectorResources.SetButtonStyle(_dscAutoBg, _dscAutoLbl,
                autoMode ? VectorResources.OkFill : VectorResources.Surface1,
                autoMode ? VectorResources.Ok : VectorResources.Line,
                autoMode ? VectorResources.Ok : VectorResources.FgMuted);
            VectorResources.SetButtonStyle(_dscManualBg, _dscManualLbl,
                !autoMode ? VectorResources.AccentFill : VectorResources.Surface1,
                !autoMode ? VectorResources.Accent : VectorResources.Line,
                !autoMode ? VectorResources.Accent : VectorResources.FgMuted);

            bool isRet = !autoMode && _trj.IsRetrogradeEntry;
            bool isPro = !autoMode && _trj.IsProgradeEntry;

            VectorResources.SetButtonStyle(_btnRetroAllBg, _btnRetroAllLbl,
                isRet ? VectorResources.AmberFill : VectorResources.Surface1,
                isRet ? VectorResources.Amber : VectorResources.Line,
                isRet ? VectorResources.Amber : VectorResources.Fg2);
            VectorResources.SetButtonStyle(_btnProAllBg, _btnProAllLbl,
                isPro ? VectorResources.OkFill : VectorResources.Surface1,
                isPro ? VectorResources.Ok : VectorResources.Line,
                isPro ? VectorResources.Ok : VectorResources.Fg2);

            for (int i = 0; i < 4; i++)
            {
                var b = _trj.GetDescentBand(i);
                if (autoMode)
                {
                    // Visualize the auto-derived NASA Mach/Energy AoA schedule right on the curve!
                    bool retro = _cfg.ReentryVehicleClass == 2;
                    float aoaCfg = _cfg.ReentryMaxAoADeg;
                    float visA;
                    if (_cfg.ReentryVehicleClass == 1)
                    {
                        // Starship MIN AoA profile: hold MinAoA hypersonic (ENTRY/HIGH), smooth ramp Mach 4->1.5 to 82 deg belly-flop (LOW/FINAL)
                        float termA = Mathf.Clamp(Mathf.Max(aoaCfg, 82f), aoaCfg, 85f);
                        visA = i <= 1 ? aoaCfg : (i == 2 ? Mathf.Lerp(aoaCfg, termA, 0.55f) : termA);
                    }
                    else
                    {
                        float bestA = _trj.HasPolar ? (float)_trj.BestLdAoADeg : Mathf.Min(aoaCfg, 15f);
                        visA = i == 0 ? aoaCfg
                            : (i == 1 ? (_cfg.ReentryVehicleClass == 0 ? Mathf.Lerp(bestA, aoaCfg, 0.7f) : aoaCfg)
                            : (i == 2 ? (_cfg.ReentryVehicleClass == 0 ? bestA : aoaCfg)
                            : (retro ? 0f : bestA)));
                    }
                    _descentCurve.SetBand(i, visA, retro);
                }
                else
                {
                    _descentCurve.SetBand(i, (float)b.DisplayDeg, b.Retrograde);
                }

                if (forceInputs || !_bandInputs[i].isFocused)
                    VectorResources.SetInputTextQuiet(_bandInputs[i], b.DisplayDeg.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture));

                _bandModeLbls[i].text = b.Horizon ? "HRZ" : "AoA";
                VectorResources.SetButtonStyle(_bandModeBgs[i], _bandModeLbls[i],
                    b.Horizon ? VectorResources.AccentFill : VectorResources.Surface1,
                    b.Horizon ? VectorResources.Accent : VectorResources.Line,
                    b.Horizon ? VectorResources.Accent : VectorResources.Fg2);

                _bandGradeLbls[i].text = b.Retrograde ? "RET" : "PRO";
                VectorResources.SetButtonStyle(_bandGradeBgs[i], _bandGradeLbls[i],
                    b.Retrograde ? VectorResources.AmberFill : VectorResources.OkFill,
                    b.Retrograde ? VectorResources.Amber : VectorResources.Ok,
                    b.Retrograde ? VectorResources.Amber : VectorResources.Ok);
            }

            float liveFrac = -1f;
            if (v != null && v.mainBody != null && v.mainBody.atmosphere && v.mainBody.atmosphereDepth > 1.0 &&
                v.altitude >= 0.0 && v.altitude <= v.mainBody.atmosphereDepth)
            {
                liveFrac = (float)(v.altitude / v.mainBody.atmosphereDepth);
            }
            _descentCurve.SetLiveAltFrac(liveFrac);
        }

        private void SyncAdvTab(bool forceInputs)
        {
            if (forceInputs && _trj.HasTarget)
            {
                if (!_inpLat.isFocused) VectorResources.SetInputTextQuiet(_inpLat, _trj.TargetLat.ToString("0.0000", CultureInfo.InvariantCulture));
                if (!_inpLon.isFocused) VectorResources.SetInputTextQuiet(_inpLon, _trj.TargetLon.ToString("0.0000", CultureInfo.InvariantCulture));
            }

            _cfgEngineVal.text = _trj.BackendDisplayName;
            _cfgEngineVal.color = _trj.Backend == TrajectoryBackendKind.VectorTrajectories ? VectorResources.Ok : VectorResources.Amber;
            _cfgAeroVal.text = _trj.AeroModelName;
            _fmt.Clear(); _fmt.AppendFixed(_trj.SolveMs, 2); _fmt.Append(" ms"); _fmt.Commit(_cfgSolveVal);
            _fmt.Clear(); _fmt.AppendInt(_trj.ErrorCount); _fmt.Commit(_cfgErrVal);
            _cfgErrVal.color = _trj.ErrorCount > 0 ? VectorResources.Danger : VectorResources.Ok;

            bool cacheOn = _trj.UseCache;
            bool autoOn = _trj.AutoUpdateAero;
            bool defRet = _trj.DefaultRetrograde;

            _cfgCacheLbl.text = cacheOn ? "CACHE: ON" : "MODE: EXACT";
            VectorResources.SetButtonStyle(_cfgCacheBg, _cfgCacheLbl,
                cacheOn ? VectorResources.OkFill : VectorResources.AmberFill,
                cacheOn ? VectorResources.Ok : VectorResources.Amber,
                cacheOn ? VectorResources.Ok : VectorResources.Amber);

            VectorResources.SetButtonStyle(_cfgAutoBg, _cfgAutoLbl,
                autoOn ? VectorResources.AccentFill : VectorResources.Surface1,
                autoOn ? VectorResources.Accent : VectorResources.Line,
                autoOn ? VectorResources.Accent : VectorResources.FgMuted);

            VectorResources.SetButtonStyle(_cfgDefRetBg, _cfgDefRetLbl,
                defRet ? VectorResources.AmberFill : VectorResources.Surface1,
                defRet ? VectorResources.Amber : VectorResources.Line,
                defRet ? VectorResources.Amber : VectorResources.FgMuted);

            double curDt = _trj.IntegrationStepSize;
            for (int i = 0; i < _dtPresets.Length; i++)
            {
                bool on = Math.Abs(curDt - _dtPresets[i]) < 0.2;
                VectorResources.SetButtonStyle(_dtBgs[i], _dtLbls[i],
                    on ? VectorResources.AccentFill : VectorResources.Surface1,
                    on ? VectorResources.Accent : VectorResources.Line,
                    on ? VectorResources.Accent : VectorResources.Fg2);
            }

            int curPatches = _trj.MaxPatchCount;
            for (int i = 0; i < 4; i++)
            {
                bool on = (i + 1) == curPatches;
                VectorResources.SetButtonStyle(_patchBgs[i], _patchLbls[i],
                    on ? VectorResources.AccentFill : VectorResources.Surface1,
                    on ? VectorResources.Accent : VectorResources.Line,
                    on ? VectorResources.Accent : VectorResources.Fg2);
            }
        }

        private void AppendCompactDist(double meters)
        {
            if (meters < 1000.0) { _fmt.AppendFixed(meters, 0); _fmt.Append(" m"); }
            else if (meters < 1e6) { _fmt.AppendFixed(meters / 1000.0, 2); _fmt.Append(" km"); }
            else { _fmt.AppendFixed(meters / 1e6, 2); _fmt.Append(" Mm"); }
        }
    }
}
