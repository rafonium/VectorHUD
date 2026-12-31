using System;
using System.Collections.Generic;
using KSP.UI.Screens;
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
    /// Standalone Compact Staging widget (DESIGN_GUIDE.md + staging.html):
    /// - 88px center-locked scroll stage rail with DUAL highlights:
    ///   * NEXT stage to fire (AMBER outline + tint)
    ///   * CUR active burning stage & live remaining dV (EMERALD GREEN outline + tint)
    /// - Dynamic right/left collapsible Stage Detail wing (0px shift): dV, TWR, burn duration, part list.
    /// - STAGE & MANAGE buttons on core footer + full prototype-spec header-draggable Staging Manager:
    ///   * Two-tone stage cards (uniform 1px border, header-only drag to reorder entire stages with cyan drop line).
    ///   * Interactive draggable Part Chips (ENG/DEC/CHT/SEP/CLM/PRT) inside each darker stage well with
    ///     live floating ghost, cyan drop-zone highlight, and direct sync into KSP StageManager + VesselDeltaV!
    /// </summary>
    public sealed class StagingWidget
    {
        public WidgetFrame Frame { get; }

        private readonly FmrsBridge _fmrs;
        private readonly VesselDeltaVProvider _dv;
        private readonly bool _hasFmrs;
        private readonly ZeroAllocFormatter _fmt = new ZeroAllocFormatter(32);
        private TextMeshProUGUI _counterLbl, _detailBtnLbl;
        private VectorRectGraphic _detailBtnBg, _topSeam, _footSeam, _stageBtnBg, _mngBtnBg;
        private RectTransform _railVpRt;
        private VectorRectGraphic _fmrsFootBg;
        private TextMeshProUGUI _fmrsFootLbl;
        private WidgetLayoutVariant _variant = WidgetLayoutVariant.Default;

        // 5 visible slots in center-locked rail (idx 2 = center focus)
        private readonly VectorRectGraphic[] _slotBgs = new VectorRectGraphic[5];
        private readonly TextMeshProUGUI[] _slotNums = new TextMeshProUGUI[5];
        private readonly TextMeshProUGUI[] _slotDvs = new TextMeshProUGUI[5];

        // Detail + Native FMRS Wing
        private GameObject _detailPaneGo, _fmrsPaneGo, _fmrsListHostGo, _fmrsSetGo;
        private VectorRectGraphic _wTabDetBg, _wTabFmrsBg, _wGearBg, _wGearIcon;
        private TextMeshProUGUI _wTabDetLbl, _wTabFmrsLbl;
        private TextMeshProUGUI _prvDv, _prvTwr, _prvBurn;
        private RectTransform _prvPartsContent;

        // Native FMRS controls
        private VectorRectGraphic _fmrsArmBg, _fmrsBranchBg, _fmrsJumpMainBg, _fmrsRevBg, _fmrsCloseBg;
        private TextMeshProUGUI _fmrsArmLbl, _fmrsMetLbl, _fmrsBranchLbl, _fmrsJumpMainLbl, _fmrsRevLbl, _fmrsCloseLbl;
        private RectTransform _fmrsListContent;
        private readonly VectorRectGraphic[] _fmrsSetBgs = new VectorRectGraphic[4];
        private readonly TextMeshProUGUI[] _fmrsSetLbls = new TextMeshProUGUI[4];
        private Slider _fmrsDelaySlider;
        private TextMeshProUGUI _fmrsDelayLbl;
        private readonly List<FmrsDroppedStageInfo> _fmrsDropped = new List<FmrsDroppedStageInfo>();
        private int _wingTab; // 0 = DETAIL, 1 = FMRS
        private bool _fmrsShowSettings;
        private bool _fmrsRevertConfirm;
        private bool _fmrsCloseConfirm;
        private string _lastFmrsSig = string.Empty;

        // Staging Manager Popup + Full Drag & Drop state
        private PopupFrame _mgrPopup;
        private RectTransform _mgrContent;
        private VectorRectGraphic _dropLine;
        private GameObject _dragGhost;
        private RectTransform _dragGhostRt;
        private readonly List<ManagerCardRef> _mgrCards = new List<ManagerCardRef>();

        private sealed class ManagerCardRef
        {
            public int StageIdx;
            public bool IsDone;
            public RectTransform CardRt;
            public VectorRectGraphic CardBg;
            public Color BaseBorderColor;
        }

        private int _inspectOffset; // 0 = next stage to execute
        private int _lastStageCount = -1;
        private int _lastCurrentStage = -1;
        private float _nextPoll;

        public StagingWidget(Transform canvasRoot, FmrsBridge fmrs = null, VesselDeltaVProvider dv = null)
        {
            _fmrs = fmrs;
            _dv = dv;
            _hasFmrs = fmrs != null && fmrs.IsInstalled;
            Frame = WidgetFrame.Create("staging", canvasRoot, 88f, 250f, _hasFmrs ? 208f : 152f);
            BuildCore();
            BuildDetailWing();
            BuildManagerPopup(canvasRoot);
            Frame.OnWingSideChanged += ApplySideLayout;
            ApplySideLayout(Frame.IsWingFlippedLeft);
        }

        public void OpenFmrsTab()
        {
            if (!_hasFmrs) return;
            if (!Frame.IsWingOpen) Frame.SetWingOpen(true);
            SetWingTab(1);
            UpdateDetailToggleVisual();
            RefreshFmrs(true);
        }

        private void BuildCore()
        {
            Transform root = Frame.ContentRect;

            _counterLbl = VectorResources.CreateText("StgCnt", root, "S0/0", 8.5f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(_counterLbl.rectTransform, 6f, 5f, 56f, 14f);

            VectorResources.CreateButton("ToggleDetail", root, "›", 10f, ToggleDetail, out _detailBtnBg, out _detailBtnLbl);
            VectorResources.SetTopLeft(_detailBtnBg.rectTransform, 66f, 4f, 16f, 16f);

            _topSeam = VectorResources.CreatePanel("TopSeam", root, VectorResources.LineSoft, Color.clear, 0f);
            VectorResources.SetTopLeft(_topSeam.rectTransform, 0f, 23f, 88f, 1f);

            // Center-locked 5-slot scroll viewport (y = 26..196)
            var vp = VectorResources.CreateUIObject("RailViewport", root);
            _railVpRt = vp.GetComponent<RectTransform>();
            VectorResources.SetTopLeft(_railVpRt, 3f, 26f, 82f, 170f);
            var wheelProxy = vp.AddComponent<RailWheelProxy>();
            wheelProxy.OnStep = delta => { _inspectOffset += delta; RefreshNow(FlightGlobals.ActiveVessel, true); };

            for (int i = 0; i < 5; i++)
            {
                int offsetFromCenter = i - 2;
                _slotBgs[i] = VectorResources.CreatePanel("Slot_" + i, vp.transform, Color.clear, Color.clear, 1f, true);
                VectorResources.SetTopLeft(_slotBgs[i].rectTransform, 0f, i * 34f, 82f, 32f);

                var btn = _slotBgs[i].gameObject.AddComponent<Button>();
                btn.transition = Selectable.Transition.None;
                btn.onClick.AddListener(() => { _inspectOffset += offsetFromCenter; RefreshNow(FlightGlobals.ActiveVessel, true); });

                _slotNums[i] = VectorResources.CreateText("N_" + i, _slotBgs[i].transform, "", 8.5f, VectorResources.Fg2, TextAlignmentOptions.Left, FontStyles.Bold);
                VectorResources.SetTopLeft(_slotNums[i].rectTransform, 5f, 2f, 72f, 14f);

                _slotDvs[i] = VectorResources.CreateText("D_" + i, _slotBgs[i].transform, "", 8.2f, VectorResources.FgMuted, TextAlignmentOptions.Left);
                VectorResources.SetTopLeft(_slotDvs[i].rectTransform, 5f, 16f, 72f, 14f);
            }

            // Footer: STAGE + MANAGE
            _footSeam = VectorResources.CreatePanel("FootSeam", root, VectorResources.LineSoft, Color.clear, 0f);
            VectorResources.SetTopLeft(_footSeam.rectTransform, 0f, 198f, 88f, 1f);

            VectorResources.CreateButton("StageBtn", root, "STAGE", 8.5f, FireStage, out _stageBtnBg, out var sLbl);
            VectorResources.SetButtonStyle(_stageBtnBg, sLbl, VectorResources.AmberFill, VectorResources.Amber, VectorResources.Amber);
            VectorResources.SetTopLeft(_stageBtnBg.rectTransform, 5f, 203f, 78f, 20f);

            if (_hasFmrs)
            {
                VectorResources.CreateButton("ManageBtn", root, "MNG", 7.8f, OpenManager, out _mngBtnBg, out var mLbl);
                VectorResources.SetButtonStyle(_mngBtnBg, mLbl, VectorResources.AccentFill, new Color(0.220f, 0.741f, 0.973f, 0.45f), VectorResources.Accent);
                VectorResources.SetTopLeft(_mngBtnBg.rectTransform, 5f, 226f, 32f, 19f);

                VectorResources.CreateButton("FmrsFootBtn", root, "FMRS", 7.6f, OnCoreFmrsClick, out _fmrsFootBg, out _fmrsFootLbl);
                VectorResources.SetTopLeft(_fmrsFootBg.rectTransform, 39f, 226f, 44f, 19f);
            }
            else
            {
                VectorResources.CreateButton("ManageBtn", root, "MANAGE", 8.5f, OpenManager, out _mngBtnBg, out var mLbl);
                VectorResources.SetButtonStyle(_mngBtnBg, mLbl, VectorResources.AccentFill, new Color(0.220f, 0.741f, 0.973f, 0.45f), VectorResources.Accent);
                VectorResources.SetTopLeft(_mngBtnBg.rectTransform, 5f, 226f, 78f, 19f);
            }
        }

        private void BuildDetailWing()
        {
            Transform w = Frame.WingRect;
            float ww = _hasFmrs ? 208f : 152f;
            float bodyTop = _hasFmrs ? 24f : 0f;

            if (_hasFmrs)
            {
                // 23px wing header aligned seam-for-seam with Core TopSeam
                var wHead = VectorResources.CreatePanel("WHead", w, VectorResources.Surface1, VectorResources.Line, 1f);
                wHead.BorderTop = false; wHead.BorderLeft = false; wHead.BorderRight = false;
                VectorResources.SetTopLeft(wHead.rectTransform, 0f, 0f, ww, 24f);

                VectorResources.CreateButton("WTabDet", wHead.transform, "DETAIL", 7.4f, () => SetWingTab(0), out _wTabDetBg, out _wTabDetLbl);
                VectorResources.SetTopLeft(_wTabDetBg.rectTransform, 5f, 3f, 54f, 17f);

                VectorResources.CreateButton("WTabFmrs", wHead.transform, "FMRS", 7.4f, () => SetWingTab(1), out _wTabFmrsBg, out _wTabFmrsLbl);
                VectorResources.SetTopLeft(_wTabFmrsBg.rectTransform, 62f, 3f, 70f, 17f);

                VectorResources.CreateButton("WGear", wHead.transform, "", 8f, () =>
                {
                    _fmrsShowSettings = !_fmrsShowSettings;
                    _fmrsCloseConfirm = false;
                    RefreshFmrs(true);
                }, out _wGearBg, out _);
                VectorResources.SetTopLeft(_wGearBg.rectTransform, ww - 23f, 3f, 18f, 17f);
                _wGearIcon = VectorResources.CreatePanel("GearIco", _wGearBg.transform, Color.clear, Color.clear, 0f, false);
                _wGearIcon.Glyph = VectorGlyphType.Gear;
                _wGearIcon.GlyphColor = VectorResources.FgMuted;
                VectorResources.Stretch(_wGearIcon.rectTransform, 2f, 2f, 2f, 2f);
            }

            // TAB 0: STAGE DETAIL PANE
            _detailPaneGo = VectorResources.CreateUIObject("DetailPane", w);
            VectorResources.SetTopLeft(_detailPaneGo.GetComponent<RectTransform>(), 0f, bodyTop, ww, 250f - bodyTop);
            Transform dp = _detailPaneGo.transform;

            var dvK = VectorResources.CreateText("DvK", dp, "dV", 8f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(dvK.rectTransform, 8f, 5f, 24f, 16f);

            _prvDv = VectorResources.CreateText("PrvDv", dp, "0 m/s", 11.5f, VectorResources.Fg, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(_prvDv.rectTransform, 32f, 5f, ww - 40f, 16f);

            _prvTwr = VectorResources.CreateText("PrvTwr", dp, "TWR 0.00", 8.5f, VectorResources.FgMuted, TextAlignmentOptions.Left);
            VectorResources.SetTopLeft(_prvTwr.rectTransform, 8f, 24f, 76f, 13f);

            _prvBurn = VectorResources.CreateText("PrvBurn", dp, "00m00s", 8.5f, VectorResources.FgMuted, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_prvBurn.rectTransform, ww - 76f, 24f, 68f, 13f);

            var seam = VectorResources.CreatePanel("PrvSeam", dp, VectorResources.LineSoft, Color.clear, 0f);
            VectorResources.SetTopLeft(seam.rectTransform, 0f, 41f, ww, 1f);

            var host = VectorResources.CreateUIObject("PartsScrollHost", dp);
            VectorResources.SetTopLeft(host.GetComponent<RectTransform>(), 6f, 45f, ww - 12f, (250f - bodyTop) - 51f);
            PopupFrame.CreateOverlayScrollView(host.transform, out _prvPartsContent);

            if (_hasFmrs)
            {
                BuildFmrsPane(w, ww, bodyTop);
                SetWingTab(0);
            }
        }

        private void BuildFmrsPane(Transform w, float ww, float bodyTop)
        {
            float ph = 250f - bodyTop; // 226px
            _fmrsPaneGo = VectorResources.CreateUIObject("FmrsPane", w);
            VectorResources.SetTopLeft(_fmrsPaneGo.GetComponent<RectTransform>(), 0f, bodyTop, ww, ph);
            Transform fp = _fmrsPaneGo.transform;

            // Status bar (y=0..25)
            VectorResources.CreateButton("FmrsArm", fp, "ARMED", 7.4f, () =>
            {
                _fmrs.IsArmed = !_fmrs.IsArmed;
                RefreshFmrs(true);
            }, out _fmrsArmBg, out _fmrsArmLbl);
            VectorResources.SetTopLeft(_fmrsArmBg.rectTransform, 6f, 4f, 64f, 17f);

            _fmrsMetLbl = VectorResources.CreateText("FMet", fp, "T+00:00", 7.8f, VectorResources.FgMuted, TextAlignmentOptions.Center);
            VectorResources.SetTopLeft(_fmrsMetLbl.rectTransform, 73f, 4f, 66f, 17f);

            _fmrsBranchBg = VectorResources.CreatePanel("FBrBg", fp, VectorResources.WellBg, VectorResources.Line, 1f);
            VectorResources.SetTopLeft(_fmrsBranchBg.rectTransform, 142f, 4f, 60f, 17f);
            _fmrsBranchLbl = VectorResources.CreateText("FBrL", _fmrsBranchBg.transform, "MAIN", 7.2f, VectorResources.Fg2, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.Stretch(_fmrsBranchLbl.rectTransform);

            var s1 = VectorResources.CreatePanel("FSeam1", fp, VectorResources.LineSoft, Color.clear, 0f);
            VectorResources.SetTopLeft(s1.rectTransform, 0f, 25f, ww, 1f);

            // Dropped Stages List Host (y=27..197, h=170)
            _fmrsListHostGo = VectorResources.CreateUIObject("FmrsListHost", fp);
            VectorResources.SetTopLeft(_fmrsListHostGo.GetComponent<RectTransform>(), 6f, 28f, ww - 12f, 168f);
            PopupFrame.CreateOverlayScrollView(_fmrsListHostGo.transform, out _fmrsListContent);

            // Inline FMRS Settings Pane (y=28..196, 0px resize!)
            _fmrsSetGo = VectorResources.CreateUIObject("FmrsSetPane", fp);
            VectorResources.SetTopLeft(_fmrsSetGo.GetComponent<RectTransform>(), 6f, 28f, ww - 12f, 168f);
            Transform sp = _fmrsSetGo.transform;

            string[] stNames = { "MESSAGES", "AUTO CUT", "AUTO REC", "THROT LOG" };
            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                int r = i / 2;
                int c = i % 2;
                VectorResources.CreateButton("FSt_" + i, sp, stNames[i], 7.2f, () => ToggleFmrsSetting(idx), out _fmrsSetBgs[i], out _fmrsSetLbls[i]);
                VectorResources.SetTopLeft(_fmrsSetBgs[i].rectTransform, c * 100f, 4f + r * 24f, 96f, 19f);
            }

            var dlLbl = VectorResources.CreateText("FDlK", sp, "DELAY", 7.4f, VectorResources.Fg2, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(dlLbl.rectTransform, 0f, 60f, 42f, 16f);

            var slGo = VectorResources.CreateUIObject("FDlSl", sp);
            VectorResources.SetTopLeft(slGo.GetComponent<RectTransform>(), 44f, 62f, 114f, 12f);
            var trk = VectorResources.CreatePanel("Trk", slGo.transform, VectorResources.Surface2, Color.clear, 0f);
            VectorResources.Stretch(trk.rectTransform, 0f, 4f, 0f, 4f);
            var hArea = VectorResources.CreateUIObject("HA", slGo.transform);
            VectorResources.Stretch(hArea.GetComponent<RectTransform>(), 3f, 0f, 3f, 0f);
            var knob = VectorResources.CreatePanel("Knob", hArea.transform, VectorResources.Accent, VectorResources.WellBg, 1f, true);
            knob.rectTransform.sizeDelta = new Vector2(8f, 12f);
            _fmrsDelaySlider = slGo.AddComponent<Slider>();
            _fmrsDelaySlider.minValue = 0.2f;
            _fmrsDelaySlider.maxValue = 5.0f;
            _fmrsDelaySlider.handleRect = knob.rectTransform;
            _fmrsDelaySlider.targetGraphic = knob;
            _fmrsDelaySlider.transition = Selectable.Transition.None;
            _fmrsDelaySlider.onValueChanged.AddListener(val =>
            {
                float rounded = Mathf.Round(val * 10f) / 10f;
                _fmrs.StageDelay = rounded;
                _fmrsDelayLbl.text = $"{rounded:0.0}s";
            });

            _fmrsDelayLbl = VectorResources.CreateText("FDlV", sp, "1.0s", 7.6f, VectorResources.Fg2, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(_fmrsDelayLbl.rectTransform, 160f, 60f, 36f, 16f);

            VectorResources.CreateButton("FClose", sp, "CLOSE FMRS SESSION", 7.4f, () =>
            {
                if (!_fmrsCloseConfirm) { _fmrsCloseConfirm = true; RefreshFmrs(true); return; }
                _fmrsCloseConfirm = false;
                _fmrsShowSettings = false;
                _fmrs.CloseSession();
                RefreshFmrs(true);
            }, out _fmrsCloseBg, out _fmrsCloseLbl);
            VectorResources.SetButtonStyle(_fmrsCloseBg, _fmrsCloseLbl, VectorResources.DangerFill, VectorResources.Danger, VectorResources.Danger);
            VectorResources.SetTopLeft(_fmrsCloseBg.rectTransform, 0f, 140f, 196f, 20f);
            _fmrsSetGo.SetActive(false);

            // Wing Footer (y=199..226, aligned with Core footer)
            var footBg = VectorResources.CreatePanel("FFoot", fp, VectorResources.Surface1, VectorResources.Line, 1f);
            footBg.BorderBottom = false; footBg.BorderLeft = false; footBg.BorderRight = false;
            VectorResources.SetTopLeft(footBg.rectTransform, 0f, 199f, ww, 27f);

            VectorResources.CreateButton("FJumpMain", footBg.transform, "< JUMP MAIN", 7.6f, () =>
            {
                _fmrsRevertConfirm = false;
                _fmrs.JumpToMain();
            }, out _fmrsJumpMainBg, out _fmrsJumpMainLbl);
            VectorResources.SetButtonStyle(_fmrsJumpMainBg, _fmrsJumpMainLbl, VectorResources.OkFill, VectorResources.Ok, VectorResources.Ok);
            VectorResources.SetTopLeft(_fmrsJumpMainBg.rectTransform, 6f, 4f, 118f, 19f);

            VectorResources.CreateButton("FRevert", footBg.transform, "REVERT LAUNCH", 7.4f, () =>
            {
                if (!_fmrsRevertConfirm) { _fmrsRevertConfirm = true; RefreshFmrs(true); return; }
                _fmrsRevertConfirm = false;
                _fmrs.RevertToLaunch();
            }, out _fmrsRevBg, out _fmrsRevLbl);
            VectorResources.SetTopLeft(_fmrsRevBg.rectTransform, 6f, 4f, 196f, 19f);
        }

        private void OnCoreFmrsClick()
        {
            if (!_hasFmrs) return;
            if (_fmrs.IsSwitchedToDropped)
            {
                _fmrs.JumpToMain();
                return;
            }
            if (!Frame.IsWingOpen)
            {
                Frame.SetWingOpen(true);
                UpdateDetailToggleVisual();
            }
            SetWingTab(1);
            RefreshFmrs(true);
        }

        private void SetWingTab(int tab)
        {
            _wingTab = tab;
            if (!_hasFmrs) return;
            _detailPaneGo.SetActive(tab == 0);
            _fmrsPaneGo.SetActive(tab == 1);
            _wGearBg.gameObject.SetActive(tab == 1);

            VectorResources.SetButtonStyle(_wTabDetBg, _wTabDetLbl,
                tab == 0 ? VectorResources.AccentFill : VectorResources.WellBg,
                tab == 0 ? VectorResources.Accent : VectorResources.Line,
                tab == 0 ? VectorResources.Accent : VectorResources.FgMuted);

            VectorResources.SetButtonStyle(_wTabFmrsBg, _wTabFmrsLbl,
                tab == 1 ? VectorResources.AmberFill : VectorResources.WellBg,
                tab == 1 ? VectorResources.Amber : VectorResources.Line,
                tab == 1 ? VectorResources.Amber : VectorResources.FgMuted);

            if (tab == 1) RefreshFmrs(true);
        }

        private void ToggleFmrsSetting(int idx)
        {
            if (!_hasFmrs) return;
            switch (idx)
            {
                case 0: _fmrs.Messages = !_fmrs.Messages; break;
                case 1: _fmrs.AutoCutOff = !_fmrs.AutoCutOff; break;
                case 2: _fmrs.AutoRecover = !_fmrs.AutoRecover; break;
                case 3: _fmrs.ThrottleLog = !_fmrs.ThrottleLog; break;
            }
            RefreshFmrs(true);
        }

        private void BuildManagerPopup(Transform canvasRoot)
        {
            _mgrPopup = PopupFrame.Create("StagingManager", canvasRoot, 464f, 356f, 26f, 28f);

            var title = VectorResources.CreateText("MgrTitle", _mgrPopup.HeaderRect, "STAGING", 9f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(title.rectTransform, 10f, 6f, 100f, 14f);

            VectorResources.CreateButton("AddStage", _mgrPopup.HeaderRect, "+ STAGE", 8f, () =>
            {
                if (StageManager.Instance != null)
                {
                    StageManager.Instance.AddStageAt(0);
                    CommitKspStagingChange(FlightGlobals.ActiveVessel);
                }
                RebuildManagerList();
            }, out var aBg, out var aLbl);
            VectorResources.SetButtonStyle(aBg, aLbl, VectorResources.AccentFill, new Color(0.220f, 0.741f, 0.973f, 0.55f), VectorResources.Accent);
            VectorResources.SetTopLeft(aBg.rectTransform, 366f, 4f, 66f, 18f);

            PopupFrame.CreateOverlayScrollView(_mgrPopup.BodyRect, out _mgrContent);

            // Cyan insertion indicator line for stage header drag & drop
            _dropLine = VectorResources.CreatePanel("DropLine", _mgrPopup.BodyRect, VectorResources.Accent, Color.clear, 0f, false);
            VectorResources.SetTopLeft(_dropLine.rectTransform, 0f, 0f, 442f, 2f);
            _dropLine.gameObject.SetActive(false);

            VectorResources.CreateButton("CleanStg", _mgrPopup.FooterRect, "CLEAN EMPTY", 7.8f, () =>
            {
                if (StageManager.Instance != null)
                {
                    StageManager.Instance.DeleteEmptyStages(true);
                    CommitKspStagingChange(FlightGlobals.ActiveVessel);
                }
                RebuildManagerList();
            }, out var clBg, out var clLbl);
            VectorResources.SetButtonStyle(clBg, clLbl, VectorResources.Surface1, VectorResources.Line, VectorResources.Fg2);
            VectorResources.SetTopLeft(clBg.rectTransform, 8f, 5f, 94f, 18f);

            VectorResources.CreateButton("DoneMgr", _mgrPopup.FooterRect, "DONE", 8.5f, () => _mgrPopup.Hide(), out var dBg, out var dLbl);
            VectorResources.SetButtonStyle(dBg, dLbl, VectorResources.AccentFill, VectorResources.Accent, VectorResources.Accent);
            VectorResources.SetTopLeft(dBg.rectTransform, 400f, 5f, 56f, 18f);
        }

        private void ToggleDetail()
        {
            bool next = !Frame.IsWingOpen;
            Frame.SetWingOpen(next);
            UpdateDetailToggleVisual();
            RefreshNow(FlightGlobals.ActiveVessel, true);
        }

        public void SetVariant(WidgetLayoutVariant variant)
        {
            variant = VectorHudSettings.SanitizeVariant("staging", variant);
            _variant = variant;
            float ww = _hasFmrs ? 208f : 152f;

            if (_variant == WidgetLayoutVariant.HorizontalSlim)
            {
                Frame.SetCoreSize(424f, 58f);
                Frame.ConfigureWing(WingDockAxis.Vertical, ww, 250f, alignBottom: false, verticalAlignRight: false);

                VectorResources.SetTopLeft(_counterLbl.rectTransform, 4f, 7f, 40f, 16f);
                _counterLbl.alignment = TextAlignmentOptions.Center;
                VectorResources.SetTopLeft(_detailBtnBg.rectTransform, 14f, 28f, 20f, 20f);

                VectorResources.SetTopLeft(_topSeam.rectTransform, 48f, 0f, 1f, 58f);
                VectorResources.SetTopLeft(_railVpRt, 52f, 4f, 288f, 50f);

                for (int i = 0; i < 5; i++)
                {
                    VectorResources.SetTopLeft(_slotBgs[i].rectTransform, i * 58f, 0f, 56f, 50f);
                    VectorResources.SetTopLeft(_slotNums[i].rectTransform, 2f, 6f, 52f, 16f);
                    _slotNums[i].alignment = TextAlignmentOptions.Center;
                    _slotNums[i].fontSize = 7.4f * VectorResources.FontScale;
                    VectorResources.SetTopLeft(_slotDvs[i].rectTransform, 2f, 26f, 52f, 16f);
                    _slotDvs[i].alignment = TextAlignmentOptions.Center;
                    _slotDvs[i].fontSize = 7.2f * VectorResources.FontScale;
                }

                VectorResources.SetTopLeft(_footSeam.rectTransform, 341f, 0f, 1f, 58f);
                VectorResources.SetTopLeft(_stageBtnBg.rectTransform, 346f, 6f, 73f, 21f);
                if (_hasFmrs)
                {
                    VectorResources.SetTopLeft(_mngBtnBg.rectTransform, 346f, 31f, 29f, 21f);
                    VectorResources.SetTopLeft(_fmrsFootBg.rectTransform, 377f, 31f, 42f, 21f);
                }
                else
                {
                    VectorResources.SetTopLeft(_mngBtnBg.rectTransform, 346f, 31f, 73f, 21f);
                }
            }
            else
            {
                Frame.SetCoreSize(88f, 250f);
                Frame.ConfigureWing(WingDockAxis.Horizontal, ww, 0f, alignBottom: false);

                VectorResources.SetTopLeft(_topSeam.rectTransform, 0f, 23f, 88f, 1f);
                VectorResources.SetTopLeft(_railVpRt, 3f, 26f, 82f, 170f);

                for (int i = 0; i < 5; i++)
                {
                    VectorResources.SetTopLeft(_slotBgs[i].rectTransform, 0f, i * 34f, 82f, 32f);
                    VectorResources.SetTopLeft(_slotNums[i].rectTransform, 5f, 2f, 72f, 14f);
                    _slotNums[i].alignment = TextAlignmentOptions.Left;
                    _slotNums[i].fontSize = 8.5f * VectorResources.FontScale;
                    VectorResources.SetTopLeft(_slotDvs[i].rectTransform, 5f, 16f, 72f, 14f);
                    _slotDvs[i].alignment = TextAlignmentOptions.Left;
                    _slotDvs[i].fontSize = 8.2f * VectorResources.FontScale;
                }

                VectorResources.SetTopLeft(_footSeam.rectTransform, 0f, 198f, 88f, 1f);
                VectorResources.SetTopLeft(_stageBtnBg.rectTransform, 5f, 203f, 78f, 20f);
                if (_hasFmrs)
                {
                    VectorResources.SetTopLeft(_mngBtnBg.rectTransform, 5f, 226f, 32f, 19f);
                    VectorResources.SetTopLeft(_fmrsFootBg.rectTransform, 39f, 226f, 44f, 19f);
                }
                else
                {
                    VectorResources.SetTopLeft(_mngBtnBg.rectTransform, 5f, 226f, 78f, 19f);
                }
            }

            ApplySideLayout(_variant == WidgetLayoutVariant.HorizontalSlim ? Frame.IsWingFlippedUp : Frame.IsWingFlippedLeft);
            _nextPoll = 0f;
            if (FlightGlobals.ActiveVessel != null)
                RefreshNow(FlightGlobals.ActiveVessel, false);
        }

        private void ApplySideLayout(bool flipped)
        {
            if (_variant == WidgetLayoutVariant.HorizontalSlim)
            {
                VectorResources.SetTopLeft(_counterLbl.rectTransform, 4f, 7f, 40f, 16f);
                _counterLbl.alignment = TextAlignmentOptions.Center;
                VectorResources.SetTopLeft(_detailBtnBg.rectTransform, 14f, 28f, 20f, 20f);
            }
            else if (flipped)
            {
                VectorResources.SetTopLeft(_detailBtnBg.rectTransform, 6f, 4f, 16f, 16f);
                VectorResources.SetTopLeft(_counterLbl.rectTransform, 26f, 5f, 56f, 14f);
                _counterLbl.alignment = TextAlignmentOptions.Right;
            }
            else
            {
                VectorResources.SetTopLeft(_counterLbl.rectTransform, 6f, 5f, 56f, 14f);
                _counterLbl.alignment = TextAlignmentOptions.Left;
                VectorResources.SetTopLeft(_detailBtnBg.rectTransform, 66f, 4f, 16f, 16f);
            }
            UpdateDetailToggleVisual();
        }

        private void UpdateDetailToggleVisual()
        {
            bool open = Frame.IsWingOpen;
            if (Frame.WingAxis == WingDockAxis.Vertical)
            {
                bool up = Frame.IsWingFlippedUp;
                _detailBtnLbl.text = up ? (open ? "v" : "^") : (open ? "^" : "v");
            }
            else
            {
                bool left = Frame.IsWingFlippedLeft;
                _detailBtnLbl.text = left ? (open ? "›" : "‹") : (open ? "‹" : "›");
            }
            VectorResources.SetButtonStyle(_detailBtnBg, _detailBtnLbl,
                open ? VectorResources.AccentFill : VectorResources.Surface1,
                open ? VectorResources.Accent : VectorResources.Line,
                open ? VectorResources.Accent : VectorResources.FgMuted);
        }

        private void FireStage()
        {
            if (StageManager.CanSeparate && InputLockManager.IsUnlocked(ControlTypes.STAGING))
            {
                StageManager.ActivateNextStage();
                _inspectOffset = 0;
                if (_mgrPopup.IsOpen) RebuildManagerList();
            }
        }

        private void OpenManager()
        {
            _mgrPopup.Show();
            RebuildManagerList();
        }

        public void UpdateFrame(Vessel v)
        {
            if (v == null || !Frame.gameObject.activeInHierarchy) return;
            if (Time.unscaledTime < _nextPoll) return;
            _nextPoll = Time.unscaledTime + 0.2f; // 5 Hz
            RefreshNow(v, false);
            if (_hasFmrs) RefreshFmrs(false);
        }

        private void RefreshFmrs(bool forceList)
        {
            if (!_hasFmrs) return;
            bool avail = _fmrs.IsSessionAvailable;
            bool armed = avail && _fmrs.IsArmed;
            bool switched = avail && _fmrs.IsSwitchedToDropped;
            _fmrs.ReadDroppedStages(_fmrsDropped);

            int flyingCount = 0;
            for (int i = 0; i < _fmrsDropped.Count; i++)
                if (_fmrsDropped[i].State == FmrsStageState.Flying) flyingCount++;

            // Update 0px-height Core Footer FMRS pill
            if (switched)
            {
                _fmrsFootLbl.text = "< MAIN";
                VectorResources.SetButtonStyle(_fmrsFootBg, _fmrsFootLbl, VectorResources.OkFill, VectorResources.Ok, VectorResources.Ok);
            }
            else if (!armed)
            {
                _fmrsFootLbl.text = "FMRS";
                VectorResources.SetButtonStyle(_fmrsFootBg, _fmrsFootLbl, VectorResources.Surface1, VectorResources.Line, VectorResources.FgMuted);
            }
            else if (flyingCount > 0)
            {
                _fmrsFootLbl.text = $"F {flyingCount}";
                VectorResources.SetButtonStyle(_fmrsFootBg, _fmrsFootLbl, VectorResources.AmberFill, VectorResources.Amber, VectorResources.Amber);
            }
            else
            {
                _fmrsFootLbl.text = "ARM";
                VectorResources.SetButtonStyle(_fmrsFootBg, _fmrsFootLbl, VectorResources.OkFill, new Color(0.133f, 0.773f, 0.369f, 0.55f), VectorResources.Ok);
            }

            if (!Frame.IsWingOpen) return;

            _wTabFmrsLbl.text = _fmrsDropped.Count > 0 ? $"FMRS {_fmrsDropped.Count}" : "FMRS";
            if (_wingTab != 1) return;

            // Wing FMRS status bar
            _fmrsArmLbl.text = armed ? "ARMED" : "DISARM";
            VectorResources.SetButtonStyle(_fmrsArmBg, _fmrsArmLbl,
                armed ? VectorResources.OkFill : VectorResources.Surface1,
                armed ? VectorResources.Ok : VectorResources.Line,
                armed ? VectorResources.Ok : VectorResources.FgMuted);

            double met = _fmrs.MissionElapsedSeconds;
            int mins = (int)(met / 60.0);
            int secs = (int)(met % 60.0);
            _fmrsMetLbl.text = $"T+{mins:00}:{secs:00}";

            _fmrsBranchLbl.text = switched ? "DROPPED" : "MAIN";
            VectorResources.SetButtonStyle(_fmrsBranchBg, _fmrsBranchLbl,
                switched ? VectorResources.AmberFill : VectorResources.WellBg,
                switched ? VectorResources.Amber : VectorResources.Line,
                switched ? VectorResources.Amber : VectorResources.Fg2);

            // Gear icon highlight
            VectorResources.SetButtonStyle(_wGearBg, null,
                _fmrsShowSettings ? VectorResources.AccentFill : VectorResources.WellBg,
                _fmrsShowSettings ? VectorResources.Accent : VectorResources.Line,
                Color.clear);
            _wGearIcon.GlyphColor = _fmrsShowSettings ? VectorResources.Accent : VectorResources.FgMuted;
            _wGearIcon.SetVerticesDirty();

            // Footer: JUMP MAIN + REVERT LAUNCH
            _fmrsJumpMainBg.gameObject.SetActive(switched);
            if (switched)
            {
                VectorResources.SetTopLeft(_fmrsRevBg.rectTransform, 128f, 4f, 74f, 19f);
                _fmrsRevLbl.text = _fmrsRevertConfirm ? "CONFIRM?" : "REVERT";
            }
            else
            {
                VectorResources.SetTopLeft(_fmrsRevBg.rectTransform, 6f, 4f, 196f, 19f);
                _fmrsRevLbl.text = _fmrsRevertConfirm ? "CONFIRM REVERT?" : "REVERT LAUNCH";
            }
            VectorResources.SetButtonStyle(_fmrsRevBg, _fmrsRevLbl,
                _fmrsRevertConfirm ? VectorResources.DangerFill : VectorResources.WellBg,
                _fmrsRevertConfirm ? VectorResources.Danger : VectorResources.Line,
                _fmrsRevertConfirm ? VectorResources.Danger : VectorResources.Fg2);

            // Inline settings vs list visibility
            _fmrsSetGo.SetActive(_fmrsShowSettings);
            _fmrsListHostGo.SetActive(!_fmrsShowSettings);

            if (_fmrsShowSettings)
            {
                bool[] vals = { _fmrs.Messages, _fmrs.AutoCutOff, _fmrs.AutoRecover, _fmrs.ThrottleLog };
                for (int i = 0; i < 4; i++)
                {
                    VectorResources.SetButtonStyle(_fmrsSetBgs[i], _fmrsSetLbls[i],
                        vals[i] ? VectorResources.OkFill : VectorResources.Surface1,
                        vals[i] ? VectorResources.Ok : VectorResources.Line,
                        vals[i] ? VectorResources.Ok : VectorResources.FgMuted);
                }
                float delay = _fmrs.StageDelay;
                _fmrsDelaySlider.SetValueWithoutNotify(Mathf.Clamp(delay, 0.2f, 5.0f));
                _fmrsDelayLbl.text = $"{delay:0.0}s";
                _fmrsCloseLbl.text = _fmrsCloseConfirm ? "CONFIRM CLOSE?" : "CLOSE FMRS SESSION";
                return;
            }

            // Build lightweight signature to avoid rebuilding list rows unnecessarily at 5Hz
            string sig = armed ? "A|" : "D|";
            for (int i = 0; i < _fmrsDropped.Count; i++)
            {
                var d = _fmrsDropped[i];
                sig += $"{d.VesselId:N}:{(int)d.State}:{(d.IsActiveVessel ? 1 : 0)}|";
            }
            if (!forceList && sig == _lastFmrsSig) return;
            _lastFmrsSig = sig;

            RebuildFmrsList(armed);
        }

        private void RebuildFmrsList(bool armed)
        {
            for (int i = _fmrsListContent.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(_fmrsListContent.GetChild(i).gameObject);

            if (_fmrsDropped.Count == 0)
            {
                var emptyGo = VectorResources.CreateUIObject("Empty", _fmrsListContent);
                var ele = emptyGo.AddComponent<LayoutElement>();
                ele.preferredHeight = 48f;
                var elbl = VectorResources.CreateText("EL", emptyGo.transform,
                    armed ? "ARMED · WAITING FOR SEP" : "FMRS DISARMED",
                    7.8f, VectorResources.FgMuted, TextAlignmentOptions.Center, FontStyles.Bold);
                VectorResources.Stretch(elbl.rectTransform);
                return;
            }

            string lastSep = null;
            for (int i = 0; i < _fmrsDropped.Count; i++)
            {
                FmrsDroppedStageInfo item = _fmrsDropped[i];
                if (item.SepTimeLabel != lastSep)
                {
                    lastSep = item.SepTimeLabel;
                    var hdrGo = VectorResources.CreateUIObject("SepH_" + i, _fmrsListContent);
                    var hle = hdrGo.AddComponent<LayoutElement>();
                    hle.preferredHeight = 14f;
                    var hTxt = VectorResources.CreateText("HT", hdrGo.transform, "SEP · " + lastSep,
                        7.0f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
                    VectorResources.Stretch(hTxt.rectTransform, 2f, 0f, 2f, 0f);
                }

                Guid vid = item.VesselId;
                Color cardFill = item.IsActiveVessel ? new Color(0.220f, 0.741f, 0.973f, 0.10f) : VectorResources.WellBg;
                Color cardBorder = item.IsActiveVessel ? VectorResources.Accent : VectorResources.Line;

                var card = VectorResources.CreatePanel("Drop_" + i, _fmrsListContent, cardFill, cardBorder, 1f, true);
                var cle = card.gameObject.AddComponent<LayoutElement>();
                cle.preferredHeight = 24f;

                var jumpBtn = card.gameObject.AddComponent<Button>();
                jumpBtn.transition = Selectable.Transition.None;
                jumpBtn.onClick.AddListener(() =>
                {
                    _fmrsRevertConfirm = false;
                    _fmrs.JumpToDroppedStage(vid);
                });

                var nameLbl = VectorResources.CreateText("N", card.transform, item.Name, 7.6f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Bold, true);
                VectorResources.SetTopLeft(nameLbl.rectTransform, 5f, 0f, 112f, 24f);

                string stTxt;
                Color stCol, stFill;
                if (item.IsActiveVessel && item.State == FmrsStageState.Flying)
                {
                    stTxt = "ACTIVE"; stCol = VectorResources.Accent; stFill = VectorResources.AccentFill;
                }
                else
                {
                    switch (item.State)
                    {
                        case FmrsStageState.Landed:    stTxt = "LANDED"; stCol = VectorResources.Ok; stFill = VectorResources.OkFill; break;
                        case FmrsStageState.Recovered: stTxt = "RECOV";  stCol = new Color(0.133f, 0.773f, 0.369f, 0.75f); stFill = VectorResources.Surface1; break;
                        case FmrsStageState.Destroyed: stTxt = "LOST";   stCol = VectorResources.Danger; stFill = VectorResources.DangerFill; break;
                        default:                       stTxt = "FLY";    stCol = VectorResources.Accent; stFill = VectorResources.AccentFill; break;
                    }
                }

                var stBg = VectorResources.CreatePanel("St", card.transform, stFill, stCol, 1f);
                VectorResources.SetTopLeft(stBg.rectTransform, 120f, 4f, 46f, 16f);
                var stLbl = VectorResources.CreateText("SL", stBg.transform, stTxt, 6.8f, stCol, TextAlignmentOptions.Center, FontStyles.Bold);
                VectorResources.Stretch(stLbl.rectTransform);

                VectorResources.CreateButton("Del", card.transform, "×", 9.5f, () =>
                {
                    _fmrs.DeleteDroppedStage(vid);
                    RefreshFmrs(true);
                }, out var xBg, out var xLbl);
                VectorResources.SetButtonStyle(xBg, xLbl, Color.clear, Color.clear, VectorResources.FgMuted);
                VectorResources.SetTopLeft(xBg.rectTransform, 170f, 4f, 18f, 16f);
            }
        }

        private double GetStageDv(Vessel v, int stgNum, bool isCurrentActive)
        {
            if (_dv != null)
            {
                if (_dv.TryGetStage(stgNum, out StageDeltaVData s))
                    return s.DeltaVActual;
                if (isCurrentActive && _dv.ActiveStage.Valid && _dv.ActiveStageIndex == stgNum)
                    return _dv.ActiveStage.DeltaVActual;
                return 0.0;
            }
            if (v?.VesselDeltaV == null || !v.VesselDeltaV.IsReady || v.VesselDeltaV.SimulationRunning) return 0.0;
            DeltaVStageInfo dvi = v.VesselDeltaV.GetStage(stgNum);
            if (dvi != null) return dvi.deltaVActual;
            if (isCurrentActive && v.VesselDeltaV.OperatingStageInfo != null && v.VesselDeltaV.OperatingStageInfo.Count > 0)
                return v.VesselDeltaV.OperatingStageInfo[0].deltaVActual;
            return 0.0;
        }

        private void RefreshNow(Vessel v, bool forceParts)
        {
            if (v == null) return;
            _dv?.Poll(v);
            int totalStages = Math.Max(1, StageManager.StageCount);
            int curStage = v.currentStage; // Currently burning/active stage (if < totalStages)
            bool hasCurrent = curStage >= 0 && curStage < totalStages;
            int nextStage = Mathf.Clamp(curStage - 1, 0, totalStages - 1);
            int focusStage = Mathf.Clamp(nextStage - _inspectOffset, 0, totalStages - 1);
            _inspectOffset = nextStage - focusStage;

            _fmt.Clear();
            _fmt.Append('S'); _fmt.AppendInt(nextStage); _fmt.Append('/'); _fmt.AppendInt(totalStages);
            _fmt.Commit(_counterLbl);

            // Populate 5 center-locked slots with DUAL highlights: NEXT (amber) + CUR active burning (green)
            for (int i = 0; i < 5; i++)
            {
                int stgNum = focusStage + (i - 2);
                bool isCenter = i == 2;

                if (stgNum < 0 || stgNum >= totalStages)
                {
                    _slotNums[i].text = string.Empty;
                    _slotDvs[i].text = string.Empty;
                    _slotBgs[i].FillColor = Color.clear;
                    _slotBgs[i].BorderColor = Color.clear;
                    _slotBgs[i].SetVerticesDirty();
                    continue;
                }

                bool isCur = hasCurrent && stgNum == curStage;
                bool isNext = stgNum == nextStage && !isCur;
                bool isDone = stgNum > curStage;

                bool compactSlot = _variant == WidgetLayoutVariant.HorizontalSlim;

                // Dual highlight colors (NEXT = amber, CUR = emerald green, center inspect = subtle cyan)
                if (isNext)
                {
                    _slotBgs[i].FillColor = new Color(0.961f, 0.620f, 0.043f, 0.11f);
                    _slotBgs[i].BorderColor = new Color(0.961f, 0.620f, 0.043f, 0.72f);
                    _slotNums[i].text = compactSlot ? $"S{stgNum} NXT" : $"S{stgNum}  NEXT";
                    _slotNums[i].color = VectorResources.Amber;
                    _slotDvs[i].color = VectorResources.Fg;
                }
                else if (isCur)
                {
                    _slotBgs[i].FillColor = new Color(0.133f, 0.773f, 0.369f, 0.12f);
                    _slotBgs[i].BorderColor = new Color(0.133f, 0.773f, 0.369f, 0.75f);
                    _slotNums[i].text = compactSlot ? $"S{stgNum} CUR" : $"S{stgNum}  CUR";
                    _slotNums[i].color = VectorResources.Ok;
                    _slotDvs[i].color = VectorResources.Fg;
                }
                else
                {
                    _slotBgs[i].FillColor = isCenter ? VectorResources.AccentFill : Color.clear;
                    _slotBgs[i].BorderColor = isCenter ? VectorResources.Accent : Color.clear;
                    _slotNums[i].text = isDone ? (compactSlot ? $"S{stgNum} DN" : $"S{stgNum}  DONE") : $"S{stgNum}";
                    _slotNums[i].color = isDone ? VectorResources.FgDim : VectorResources.Fg2;
                    _slotDvs[i].color = isDone ? VectorResources.FgDim : VectorResources.FgMuted;
                }
                _slotBgs[i].SetVerticesDirty();

                double dv = GetStageDv(v, stgNum, isCur);
                if (dv > 0.5)
                {
                    _fmt.Clear(); _fmt.AppendFixed(dv, 0, true); _fmt.Append(" m/s"); _fmt.Commit(_slotDvs[i]);
                }
                else
                {
                    _slotDvs[i].text = isCur ? "ACTIVE" : "SEP";
                }
            }

            if (Frame.IsWingOpen)
            {
                bool focusIsCur = hasCurrent && focusStage == curStage;
                double prvDv = 0.0, prvTwr = 0.0, prvBurn = 0.0;
                if (_dv != null)
                {
                    if (_dv.TryGetStage(focusStage, out StageDeltaVData s))
                    {
                        prvDv = s.DeltaVActual;
                        prvTwr = s.TWRActual;
                        prvBurn = s.BurnTime;
                    }
                    else if (focusIsCur && _dv.ActiveStage.Valid && _dv.ActiveStageIndex == focusStage)
                    {
                        prvDv = _dv.ActiveStage.DeltaVActual;
                        prvTwr = _dv.ActiveStage.TWRActual;
                        prvBurn = _dv.ActiveStage.BurnTime;
                    }
                }
                else if (v.VesselDeltaV != null && v.VesselDeltaV.IsReady && !v.VesselDeltaV.SimulationRunning)
                {
                    DeltaVStageInfo fi = v.VesselDeltaV.GetStage(focusStage);
                    if (fi == null && focusIsCur && v.VesselDeltaV.OperatingStageInfo != null && v.VesselDeltaV.OperatingStageInfo.Count > 0)
                        fi = v.VesselDeltaV.OperatingStageInfo[0];
                    if (fi != null)
                    {
                        prvDv = fi.deltaVActual;
                        prvTwr = fi.TWRActual;
                        prvBurn = fi.stageBurnTime;
                    }
                }

                if (prvDv > 0.5)
                {
                    _fmt.Clear(); _fmt.AppendFixed(prvDv, 0, true); _fmt.Append(" m/s"); _fmt.Commit(_prvDv);
                    _fmt.Clear(); _fmt.Append("TWR "); _fmt.AppendFixed(prvTwr, 2); _fmt.Commit(_prvTwr);
                    _fmt.FormatDurationCompact(prvBurn); _fmt.Commit(_prvBurn);
                }
                else
                {
                    _prvDv.text = "0 m/s";
                    _prvTwr.text = "NO THRUST";
                    _prvBurn.text = "00m00s";
                }

                if (forceParts || totalStages != _lastStageCount || focusStage != _lastCurrentStage)
                {
                    _lastStageCount = totalStages;
                    _lastCurrentStage = focusStage;
                    RebuildDetailParts(v, focusStage);
                }
            }
        }

        private void RebuildDetailParts(Vessel v, int stageNum)
        {
            for (int i = _prvPartsContent.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(_prvPartsContent.GetChild(i).gameObject);

            if (v.Parts == null) return;
            int shown = 0;
            for (int i = 0; i < v.Parts.Count && shown < 24; i++)
            {
                Part p = v.Parts[i];
                if (p == null || !p.hasStagingIcon || p.inverseStage != stageNum) continue;
                shown++;
                ClassifyPart(p, out string tag, out Color tagCol);

                var row = VectorResources.CreatePanel("Pt_" + shown, _prvPartsContent, VectorResources.WellBg, VectorResources.LineSoft, 1f);
                var le = row.gameObject.AddComponent<LayoutElement>();
                le.preferredHeight = 20f;

                var tLbl = VectorResources.CreateText("Tag", row.transform, tag, 7f, tagCol, TextAlignmentOptions.Left, FontStyles.Bold);
                VectorResources.SetTopLeft(tLbl.rectTransform, 4f, 0f, 26f, 20f);

                string title = p.partInfo != null ? p.partInfo.title : p.name;
                var txt = VectorResources.CreateText("T", row.transform, title, 8f, VectorResources.Fg2, TextAlignmentOptions.Left, FontStyles.Normal, true);
                VectorResources.Stretch(txt.rectTransform, 32f, 0f, 4f, 0f);
            }
        }

        private void RebuildManagerList()
        {
            for (int i = _mgrContent.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(_mgrContent.GetChild(i).gameObject);
            _mgrCards.Clear();
            DestroyDragGhost();
            _dropLine.gameObject.SetActive(false);

            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return;
            int total = Math.Max(1, StageManager.StageCount);
            int curStage = v.currentStage;
            bool hasCurrent = curStage >= 0 && curStage < total;
            int nextStage = Mathf.Clamp(curStage - 1, 0, total - 1);

            for (int s = 0; s < total; s++)
            {
                int stageIdx = s;
                bool isCur = hasCurrent && s == curStage;
                bool isNext = s == nextStage && !isCur;
                bool isDone = s > curStage;

                // Collect staged parts in this stage
                var stageParts = new List<Part>();
                if (v.Parts != null)
                {
                    for (int p = 0; p < v.Parts.Count; p++)
                    {
                        Part pt = v.Parts[p];
                        if (pt != null && pt.hasStagingIcon && pt.inverseStage == s)
                            stageParts.Add(pt);
                    }
                }

                int rows = Math.Max(1, (stageParts.Count + 1) / 2);
                float wellH = rows * 24f + 10f;
                float cardH = 24f + wellH;

                Color borderCol = isNext ? VectorResources.Amber : (isCur ? VectorResources.Ok : VectorResources.Line);
                Color hdrBgCol = isNext ? new Color(0.115f, 0.090f, 0.055f, 1f)
                    : (isCur ? new Color(0.055f, 0.115f, 0.080f, 1f) : new Color(0.082f, 0.102f, 0.141f, 1f));
                Color hdrTextCol = isNext ? VectorResources.Amber : (isCur ? VectorResources.Ok : (isDone ? VectorResources.FgDim : VectorResources.Fg));

                // Two-tone card (lighter draggable header bar on top, darker part-chip drop well below, uniform 1px border!)
                var card = VectorResources.CreatePanel("StgCard_" + s, _mgrContent, VectorResources.WellBg, borderCol, 1f, true);
                var le = card.gameObject.AddComponent<LayoutElement>();
                le.preferredHeight = cardH;

                _mgrCards.Add(new ManagerCardRef
                {
                    StageIdx = stageIdx,
                    IsDone = isDone,
                    CardRt = card.rectTransform,
                    CardBg = card,
                    BaseBorderColor = borderCol
                });

                // TOP HEADER BAR (ONLY area draggable for stage reordering!)
                var hdr = VectorResources.CreatePanel("Hdr", card.transform, hdrBgCol, VectorResources.LineSoft, 1f, true);
                hdr.BorderTop = false; hdr.BorderLeft = false; hdr.BorderRight = false;
                VectorResources.SetTopLeft(hdr.rectTransform, 1f, 1f, 440f, 23f);

                double dv = GetStageDv(v, s, isCur);
                string dvTxt = dv > 0.5 ? $"{dv:0} m/s" : (isCur ? "ACTIVE" : "SEP");
                string statusTxt = isNext ? "NEXT" : (isCur ? "CUR" : (isDone ? "DONE" : "UP"));
                string grip = isDone ? "  " : ":: ";

                var lbl = VectorResources.CreateText("L", hdr.transform, $"{grip}S{s}  ·  {statusTxt}  ·  {dvTxt}", 8.2f,
                    hdrTextCol, TextAlignmentOptions.Left, FontStyles.Bold);
                VectorResources.SetTopLeft(lbl.rectTransform, 8f, 1f, 330f, 21f);

                if (!isDone)
                {
                    var hdrDrag = hdr.gameObject.AddComponent<StageHeaderDragProxy>();
                    hdrDrag.Owner = this;
                    hdrDrag.StageIdx = stageIdx;
                    hdrDrag.Label = $"S{s} · {statusTxt}";

                    // Quick Up/Down buttons + Delete Empty Stage button on right edge of header
                    if (s > 0)
                    {
                        VectorResources.CreateButton("Up", hdr.transform, "^", 8f, () => MoveEntireStage(stageIdx, stageIdx - 1), out var uBg, out _);
                        VectorResources.SetTopLeft(uBg.rectTransform, 376f, 3f, 18f, 17f);
                    }
                    if (s < Math.Min(total - 1, curStage))
                    {
                        VectorResources.CreateButton("Dn", hdr.transform, "v", 7.8f, () => MoveEntireStage(stageIdx, stageIdx + 1), out var dBg, out _);
                        VectorResources.SetTopLeft(dBg.rectTransform, 396f, 3f, 18f, 17f);
                    }
                    if (stageParts.Count == 0 && total > 1)
                    {
                        VectorResources.CreateButton("Del", hdr.transform, "×", 9.5f, () => DeleteEmptyStageIndex(stageIdx), out var xBg, out var xLbl);
                        VectorResources.SetButtonStyle(xBg, xLbl, Color.clear, Color.clear, VectorResources.Danger);
                        VectorResources.SetTopLeft(xBg.rectTransform, 417f, 3f, 18f, 17f);
                    }
                }

                // BOTTOM WELL: Interactive Draggable Part Chips (2-column grid)
                if (stageParts.Count == 0)
                {
                    var emptyLbl = VectorResources.CreateText("Empty", card.transform, "Drop part here", 7.8f, VectorResources.FgDim, TextAlignmentOptions.Center);
                    VectorResources.SetTopLeft(emptyLbl.rectTransform, 6f, 26f, 430f, wellH - 4f);
                }
                else
                {
                    for (int idx = 0; idx < stageParts.Count; idx++)
                    {
                        Part pt = stageParts[idx];
                        ClassifyPart(pt, out string tag, out Color tagCol);
                        int r = idx / 2;
                        int c = idx % 2;

                        var chip = VectorResources.CreatePanel("Chip_" + pt.flightID, card.transform, VectorResources.Surface1, VectorResources.Line, 1f, true);
                        VectorResources.SetTopLeft(chip.rectTransform, 6f + c * 216f, 28f + r * 24f, 211f, 21f);

                        var badge = VectorResources.CreatePanel("B", chip.transform, new Color(tagCol.r, tagCol.g, tagCol.b, 0.16f),
                            new Color(tagCol.r, tagCol.g, tagCol.b, 0.65f), 1f);
                        VectorResources.SetTopLeft(badge.rectTransform, 3f, 3f, 28f, 15f);
                        var bLbl = VectorResources.CreateText("BL", badge.transform, tag, 6.8f, tagCol, TextAlignmentOptions.Center, FontStyles.Bold);
                        VectorResources.Stretch(bLbl.rectTransform);

                        string pTitle = pt.partInfo != null ? pt.partInfo.title : pt.name;
                        var pLbl = VectorResources.CreateText("PT", chip.transform, pTitle, 7.8f, isDone ? VectorResources.FgDim : VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Normal, true);
                        VectorResources.SetTopLeft(pLbl.rectTransform, 35f, 1f, 172f, 19f);

                        if (!isDone)
                        {
                            var chipDrag = chip.gameObject.AddComponent<PartChipDragProxy>();
                            chipDrag.Owner = this;
                            chipDrag.PartRef = pt;
                            chipDrag.SourceStage = stageIdx;
                            chipDrag.Tag = tag;
                            chipDrag.Title = pTitle;
                            chipDrag.ChipGraphic = chip;
                        }
                    }
                }
            }
        }

        // ---- Live Drag & Drop Handlers (Parts & Stage Headers) ----

        internal void BeginPartDrag(string tag, string title, Vector2 screenPos)
        {
            SpawnDragGhost($"[{tag}]  {title}", screenPos);
        }

        internal void UpdatePartDrag(Vector2 screenPos)
        {
            MoveDragGhost(screenPos);
            int hovered = FindHoveredCardIndex(screenPos);
            for (int i = 0; i < _mgrCards.Count; i++)
            {
                var c = _mgrCards[i];
                bool hl = i == hovered && !c.IsDone;
                c.CardBg.BorderColor = hl ? VectorResources.Accent : c.BaseBorderColor;
                c.CardBg.FillColor = hl ? new Color(0.220f, 0.741f, 0.973f, 0.08f) : VectorResources.WellBg;
                c.CardBg.SetVerticesDirty();
            }
        }

        internal void EndPartDrag(Part part, int srcStage, Vector2 screenPos)
        {
            DestroyDragGhost();
            int hovered = FindHoveredCardIndex(screenPos);
            ResetCardHighlights();

            if (part != null && hovered >= 0 && hovered < _mgrCards.Count)
            {
                var dst = _mgrCards[hovered];
                if (!dst.IsDone && dst.StageIdx != srcStage)
                {
                    MovePartToStage(part, dst.StageIdx);
                    return;
                }
            }
        }

        internal void BeginStageDrag(string label, Vector2 screenPos)
        {
            SpawnDragGhost(":: " + label, screenPos);
        }

        internal void UpdateStageDrag(int srcStage, Vector2 screenPos)
        {
            MoveDragGhost(screenPos);
            int hovered = FindHoveredCardIndex(screenPos);
            if (hovered >= 0 && hovered < _mgrCards.Count && !_mgrCards[hovered].IsDone && _mgrCards[hovered].StageIdx != srcStage)
            {
                var card = _mgrCards[hovered];
                Vector3[] corners = new Vector3[4];
                card.CardRt.GetWorldCorners(corners);
                bool insertBefore = card.StageIdx < srcStage;
                float worldY = insertBefore ? corners[1].y : corners[0].y;
                Vector2 localPt;
                RectTransformUtility.ScreenPointToLocalPointInRectangle(_mgrPopup.BodyRect, new Vector2(screenPos.x, worldY), null, out localPt);
                _dropLine.gameObject.SetActive(true);
                _dropLine.rectTransform.anchorMin = new Vector2(0f, 0.5f);
                _dropLine.rectTransform.anchorMax = new Vector2(1f, 0.5f);
                _dropLine.rectTransform.pivot = new Vector2(0.5f, 0.5f);
                _dropLine.rectTransform.anchoredPosition = new Vector2(0f, localPt.y);
                _dropLine.rectTransform.sizeDelta = new Vector2(0f, 2f);
                _dropLine.transform.SetAsLastSibling();
            }
            else
            {
                _dropLine.gameObject.SetActive(false);
            }
        }

        internal void EndStageDrag(int srcStage, Vector2 screenPos)
        {
            DestroyDragGhost();
            _dropLine.gameObject.SetActive(false);
            int hovered = FindHoveredCardIndex(screenPos);
            if (hovered >= 0 && hovered < _mgrCards.Count && !_mgrCards[hovered].IsDone && _mgrCards[hovered].StageIdx != srcStage)
            {
                MoveEntireStage(srcStage, _mgrCards[hovered].StageIdx);
            }
        }

        private void MovePartToStage(Part part, int targetStage)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null || part == null) return;
            part.inverseStage = targetStage;
            CommitKspStagingChange(v);
            RebuildManagerList();
            RefreshNow(v, true);
        }

        private void MoveEntireStage(int fromStage, int toStage)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v?.Parts == null || fromStage == toStage) return;

            for (int i = 0; i < v.Parts.Count; i++)
            {
                Part p = v.Parts[i];
                if (p == null || !p.hasStagingIcon) continue;
                int cur = p.inverseStage;
                if (cur == fromStage)
                    p.inverseStage = toStage;
                else if (fromStage < toStage && cur > fromStage && cur <= toStage)
                    p.inverseStage = cur - 1;
                else if (fromStage > toStage && cur >= toStage && cur < fromStage)
                    p.inverseStage = cur + 1;
            }

            CommitKspStagingChange(v);
            RebuildManagerList();
            RefreshNow(v, true);
        }

        private void DeleteEmptyStageIndex(int stageIdx)
        {
            if (StageManager.Instance == null) return;
            var stages = StageManager.Instance.Stages;
            if (stages != null && stageIdx >= 0 && stageIdx < stages.Count)
            {
                StageManager.Instance.DeleteStage(stages[stageIdx], false);
                CommitKspStagingChange(FlightGlobals.ActiveVessel);
            }
            RebuildManagerList();
            RefreshNow(FlightGlobals.ActiveVessel, true);
        }

        private void CommitKspStagingChange(Vessel v)
        {
            try
            {
                if (StageManager.Instance != null)
                {
                    StageManager.Instance.SortIcons(true, false);
                    StageManager.SetSeparationIndices();
                }
                v?.VesselDeltaV?.SetCalcsDirty(true, true);
                _dv?.MarkDirty();
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] Staging commit warning: " + ex.Message);
            }
        }

        private int FindHoveredCardIndex(Vector2 screenPos)
        {
            for (int i = 0; i < _mgrCards.Count; i++)
            {
                if (RectTransformUtility.RectangleContainsScreenPoint(_mgrCards[i].CardRt, screenPos, null))
                    return i;
            }
            return -1;
        }

        private void ResetCardHighlights()
        {
            for (int i = 0; i < _mgrCards.Count; i++)
            {
                _mgrCards[i].CardBg.BorderColor = _mgrCards[i].BaseBorderColor;
                _mgrCards[i].CardBg.FillColor = VectorResources.WellBg;
                _mgrCards[i].CardBg.SetVerticesDirty();
            }
        }

        private void SpawnDragGhost(string text, Vector2 screenPos)
        {
            DestroyDragGhost();
            var bg = VectorResources.CreatePanel("DragGhost", _mgrPopup.transform,
                new Color(0.055f, 0.082f, 0.125f, 0.95f), VectorResources.Accent, 1f, false);
            _dragGhost = bg.gameObject;
            _dragGhostRt = bg.rectTransform;
            _dragGhostRt.anchorMin = new Vector2(0f, 0f);
            _dragGhostRt.anchorMax = new Vector2(0f, 0f);
            _dragGhostRt.pivot = new Vector2(0.5f, 0.5f);
            _dragGhostRt.sizeDelta = new Vector2(210f, 22f);

            var lbl = VectorResources.CreateText("GL", bg.transform, text, 8f, VectorResources.Accent, TextAlignmentOptions.Left, FontStyles.Bold, true);
            VectorResources.Stretch(lbl.rectTransform, 6f, 0f, 6f, 0f);
            MoveDragGhost(screenPos);
        }

        private void MoveDragGhost(Vector2 screenPos)
        {
            if (_dragGhostRt == null) return;
            _dragGhostRt.position = new Vector3(screenPos.x, screenPos.y, 0f);
        }

        private void DestroyDragGhost()
        {
            if (_dragGhost != null)
            {
                UnityEngine.Object.Destroy(_dragGhost);
                _dragGhost = null;
                _dragGhostRt = null;
            }
        }

        private static void ClassifyPart(Part p, out string tag, out Color col)
        {
            if (p.FindModuleImplementing<ModuleEngines>() != null)
            { tag = "ENG"; col = VectorResources.Amber; return; }
            if (p.FindModuleImplementing<ModuleDecouple>() != null || p.FindModuleImplementing<ModuleAnchoredDecoupler>() != null)
            { tag = "DEC"; col = VectorResources.Accent; return; }
            if (p.FindModuleImplementing<ModuleParachute>() != null)
            { tag = "CHT"; col = VectorResources.Ok; return; }
            if (p.FindModuleImplementing<LaunchClamp>() != null)
            { tag = "CLM"; col = VectorResources.Danger; return; }
            if (p.FindModuleImplementing<ModuleProceduralFairing>() != null || p.FindModuleImplementing<ModuleJettison>() != null)
            { tag = "SEP"; col = VectorResources.Normal; return; }
            tag = "PRT"; col = VectorResources.Fg2;
        }

        private sealed class RailWheelProxy : MonoBehaviour, IScrollHandler
        {
            public Action<int> OnStep;
            public void OnScroll(PointerEventData eventData)
            {
                if (Mathf.Abs(eventData.scrollDelta.y) > 0.01f)
                    OnStep?.Invoke(eventData.scrollDelta.y > 0 ? 1 : -1);
            }
        }

        private sealed class PartChipDragProxy : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
        {
            public StagingWidget Owner;
            public Part PartRef;
            public int SourceStage;
            public string Tag;
            public string Title;
            public VectorRectGraphic ChipGraphic;

            public void OnBeginDrag(PointerEventData eventData)
            {
                if (ChipGraphic != null)
                {
                    ChipGraphic.BorderColor = VectorResources.Accent;
                    ChipGraphic.FillColor = new Color(0.220f, 0.741f, 0.973f, 0.14f);
                    ChipGraphic.SetVerticesDirty();
                }
                Owner.BeginPartDrag(Tag, Title, eventData.position);
            }

            public void OnDrag(PointerEventData eventData) => Owner.UpdatePartDrag(eventData.position);

            public void OnEndDrag(PointerEventData eventData)
            {
                if (ChipGraphic != null)
                {
                    ChipGraphic.BorderColor = VectorResources.Line;
                    ChipGraphic.FillColor = VectorResources.Surface1;
                    ChipGraphic.SetVerticesDirty();
                }
                Owner.EndPartDrag(PartRef, SourceStage, eventData.position);
            }
        }

        private sealed class StageHeaderDragProxy : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
        {
            public StagingWidget Owner;
            public int StageIdx;
            public string Label;

            public void OnBeginDrag(PointerEventData eventData) => Owner.BeginStageDrag(Label, eventData.position);
            public void OnDrag(PointerEventData eventData) => Owner.UpdateStageDrag(StageIdx, eventData.position);
            public void OnEndDrag(PointerEventData eventData) => Owner.EndStageDrag(StageIdx, eventData.position);
        }
    }
}
