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
    /// Adaptive, pure-vector Staging module (DESIGN_GUIDE.md):
    /// - Smart Lifecycle (SMART | MANUAL | AUTO-HIDE):
    ///   * Expands automatically for Launch / Ascent / EDL with chutes or decouplers / Launch Guidance / active FMRS.
    ///   * Auto-collapses to a sleek 116x28 Mini-Pill in Orbit/Idle (0px corner drift via edge anchors) or hides in AutoHide.
    /// - Dynamic-height Active Rail (up to 4 slots, skips DONE by default — zero wasted blank space):
    ///   * Pure-vector part-type glyphs (Engine / Decoupler / Parachute / Fairing / Clamp / Part) + counts directly on rail.
    ///   * Live 2px bottom fuel/burn bar on active burning CUR stage (green -> amber -> red, 0 B GC).
    ///   * 3D vessel part hover-highlight across Rail, Detail Wing, and Staging Manager.
    /// - Safe Footer: bidirectional Staging Lock (Alt+L) + MANAGE (+ FMRS pill when installed) — zero accidental click-to-stage.
    /// - Symmetry-grouped Detail Wing & Header-draggable Staging Manager (drag moves entire symmetry group; Shift+drag splits x1;
    ///   inline + stage insertion anywhere; pure-vector drag grip & chevrons).
    /// </summary>
    public sealed class StagingWidget
    {
        public WidgetFrame Frame { get; }

        private const int MaxRailSlots = 4;
        private const float PillWidth = 116f;
        private const float PillHeight = 28f;
        private const float VertCoreWidth = 108f;
        private const float WingHeight = 226f;
        private const float OrbitCollapseDelaySec = 5.0f;
        private const float InspectAutoReturnSec = 6.5f;

        private readonly VectorHudSettings _cfg;
        private readonly FmrsBridge _fmrs;
        private readonly VesselDeltaVProvider _dv;
        private readonly MechJebAscentBridge _asc;
        private readonly bool _hasFmrs;
        private readonly float _wingWidth;
        private readonly ZeroAllocFormatter _fmt = new ZeroAllocFormatter(32);

        // Profile visibility vs AutoHide & Collapse state
        private bool _profileVisible = true;
        private bool _autoHidden;
        private bool _isCollapsed;
        private bool _manualCollapseOverride;
        private Vessel.Situations _manualOverrideSituation = Vessel.Situations.LANDED;
        private float _idleSinceTime = -1f;
        private int _visibleSlotCount = 1;
        private int _lastAppliedSlotCount = -1;
        private bool _lastAppliedCollapsed;
        private bool _lastLockState;

        // Core Panes (Expanded Rail vs Collapsed Mini-Pill)
        private GameObject _expandedPaneGo;
        private GameObject _pillPaneGo;

        // Collapsed Mini-Pill UI
        private VectorRectGraphic _pillGlyph;
        private TextMeshProUGUI _pillStageLbl;
        private TextMeshProUGUI _pillValLbl;
        private VectorRectGraphic _pillExpBg;
        private VectorRectGraphic _pillExpIcon;
        private VectorRectGraphic _pillFuelBar;

        // Expanded Header & Footer UI
        private VectorRectGraphic _counterBg;
        private TextMeshProUGUI _counterLbl;
        private VectorRectGraphic _collapseBtnBg;
        private VectorRectGraphic _collapseIcon;
        private VectorRectGraphic _detailBtnBg;
        private RectTransform _railVpRt;
        private VectorRectGraphic _lockBtnBg;
        private VectorRectGraphic _lockIcon;
        private TextMeshProUGUI _lockLbl;
        private VectorRectGraphic _mngBtnBg;
        private TextMeshProUGUI _mngLbl;
        private VectorRectGraphic _fmrsFootBg;
        private TextMeshProUGUI _fmrsFootLbl;

        // Dynamic Rail Slots (up to 4 visible active stages)
        private readonly VectorRectGraphic[] _slotBgs = new VectorRectGraphic[MaxRailSlots];
        private readonly TextMeshProUGUI[] _slotNums = new TextMeshProUGUI[MaxRailSlots];
        private readonly VectorRectGraphic[] _slotIcon1 = new VectorRectGraphic[MaxRailSlots];
        private readonly VectorRectGraphic[] _slotIcon2 = new VectorRectGraphic[MaxRailSlots];
        private readonly TextMeshProUGUI[] _slotCnts = new TextMeshProUGUI[MaxRailSlots];
        private readonly TextMeshProUGUI[] _slotDvs = new TextMeshProUGUI[MaxRailSlots];
        private readonly TextMeshProUGUI[] _slotSubs = new TextMeshProUGUI[MaxRailSlots];
        private readonly VectorRectGraphic[] _slotFuelBars = new VectorRectGraphic[MaxRailSlots];
        private readonly int[] _slotStageNums = new int[MaxRailSlots];

        // Detail + Native FMRS Wing
        private GameObject _detailPaneGo, _fmrsPaneGo, _fmrsListHostGo, _fmrsSetGo;
        private VectorRectGraphic _wTabDetBg, _wTabFmrsBg, _wGearBg, _wGearIcon;
        private TextMeshProUGUI _wTabDetLbl, _wTabFmrsLbl;
        private TextMeshProUGUI _prvStageLbl, _prvDv, _prvTwr, _prvBurn;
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
        private VectorRectGraphic _mgrLockBg, _mgrLockIcon;
        private TextMeshProUGUI _mgrLockLbl;
        private readonly List<ManagerCardRef> _mgrCards = new List<ManagerCardRef>();

        // Reusable Zero-GC buffers for stage scanning, fuel telemetry, and 3D part highlighting
        private readonly StageSummary[] _summaries = new StageSummary[VesselDeltaVProvider.MaxStages];
        private readonly List<int> _displayStages = new List<int>(32);
        private readonly List<Part> _highlightedParts = new List<Part>(32);
        private readonly List<PartGroup> _groupScratch = new List<PartGroup>(32);
        private readonly HashSet<uint> _seenFlightIds = new HashSet<uint>();

        // Scroll / inspect state & cached fuel peak
        private int _scrollOffset;
        private int _inspectedStage = -1;
        private float _lastInspectInteractTime = -1f;
        private int _lastStageCount = -1;
        private int _lastDetailStage = -1;
        private int _lastDetailPartHash = -1;
        private int _peakDvStage = -1;
        private double _peakStageDv;
        private Guid _lastVesselId;
        private float _nextPoll;

        private struct StageSummary
        {
            public int EngCount;
            public int DecCount;
            public int ChtCount;
            public int SepCount;
            public int ClmCount;
            public int PrtCount;
            public int TotalCount;
            public bool HasActivePart;
            public VectorGlyphType PrimaryGlyph;
            public Color PrimaryColor;
            public int PrimaryCount;
            public VectorGlyphType SecondaryGlyph;
            public Color SecondaryColor;
        }

        private sealed class PartGroup
        {
            public readonly List<Part> Parts = new List<Part>(6);
            public Part Representative;
            public string Title;
            public string Tag;
            public VectorGlyphType Glyph;
            public Color Color;
            public bool AnyActive;
        }

        private sealed class ManagerCardRef
        {
            public int StageIdx;
            public bool IsDone;
            public RectTransform CardRt;
            public VectorRectGraphic CardBg;
            public Color BaseBorderColor;
        }

        public StagingWidget(
            Transform canvasRoot,
            VectorHudSettings cfg,
            FmrsBridge fmrs = null,
            VesselDeltaVProvider dv = null,
            MechJebAscentBridge asc = null)
        {
            _cfg = cfg;
            _fmrs = fmrs;
            _dv = dv;
            _asc = asc;
            _hasFmrs = fmrs != null && fmrs.IsInstalled;
            _wingWidth = _hasFmrs ? 216f : 168f;

            Frame = WidgetFrame.Create(
                "staging", canvasRoot,
                CornerAnchor.BottomLeft,
                VertCoreWidth, 188f,
                WingExpandDir.Right, _wingWidth, WingHeight, wingAlignEnd: true);
            var guard = Frame.gameObject.AddComponent<HighlightCleanupGuard>();
            guard.Owner = this;

            BuildPillPane();
            BuildExpandedPane();
            BuildDetailWing();
            BuildManagerPopup(canvasRoot);

            ApplyCoreGeometry(force: true);
            UpdateDetailToggleVisual();
        }

        public static bool IsStagingLocked()
        {
            bool manual = FlightInputHandler.fetch != null && FlightInputHandler.fetch.stageLock;
            bool inputLocked = !InputLockManager.IsUnlocked(ControlTypes.STAGING);
            return manual || inputLocked;
        }

        public void ToggleStagingLock()
        {
            if (FlightInputHandler.fetch != null)
            {
                bool next = !FlightInputHandler.fetch.stageLock;
                FlightInputHandler.fetch.stageLock = next;
                if (next)
                    InputLockManager.SetControlLock(ControlTypes.STAGING, "manualStageLock");
                else
                    InputLockManager.RemoveControlLock("manualStageLock");
            }
            else
            {
                bool locked = !InputLockManager.IsUnlocked(ControlTypes.STAGING);
                if (locked)
                    InputLockManager.RemoveControlLock("manualStageLock");
                else
                    InputLockManager.SetControlLock(ControlTypes.STAGING, "manualStageLock");
            }

            _nextPoll = 0f;
            if (FlightGlobals.ActiveVessel != null)
                RefreshNow(FlightGlobals.ActiveVessel, false);
            RefreshManagerLockButton();
        }

        public void SyncProfileVisibility(bool profileVisible)
        {
            _profileVisible = profileVisible;
            if (!_profileVisible)
            {
                _autoHidden = false;
                ClearPartHighlights();
                Frame.SetVisible(false);
                return;
            }

            _nextPoll = 0f;
            Frame.SetVisible(!_autoHidden);
            if (FlightGlobals.ActiveVessel != null)
                EvaluateLifecycle(FlightGlobals.ActiveVessel, immediate: true);
        }

        public void RefreshModeFromSettings()
        {
            _manualCollapseOverride = false;
            _idleSinceTime = -1f;
            _nextPoll = 0f;
            if (!_profileVisible) return;
            if (FlightGlobals.ActiveVessel != null)
                EvaluateLifecycle(FlightGlobals.ActiveVessel, immediate: true);
        }

        public void OnVesselChanged()
        {
            ClearPartHighlights();
            _manualCollapseOverride = false;
            _idleSinceTime = -1f;
            _scrollOffset = 0;
            _inspectedStage = -1;
            _peakDvStage = -1;
            _peakStageDv = 0.0;
            _lastStageCount = -1;
            _lastDetailStage = -1;
            _lastDetailPartHash = -1;
            _lastVesselId = Guid.Empty;
            _nextPoll = 0f;
            if (_mgrPopup != null && _mgrPopup.IsOpen)
                RebuildManagerList();
        }

        public void Cleanup()
        {
            ClearPartHighlights();
        }

        public void OnStageActivated()
        {
            _scrollOffset = 0;
            _inspectedStage = -1;
            _lastInspectInteractTime = -1f;
            _lastDetailPartHash = -1;
            _nextPoll = 0f;
            if (_mgrPopup != null && _mgrPopup.IsOpen)
                RebuildManagerList();
        }

        public void ToggleExpanded()
        {
            if (!_profileVisible) return;
            Vessel v = FlightGlobals.ActiveVessel;
            if (_autoHidden)
            {
                _autoHidden = false;
                Frame.gameObject.SetActive(true);
                SetCollapsedState(false, fromUser: true, vessel: v);
            }
            else
            {
                SetCollapsedState(!_isCollapsed, fromUser: true, vessel: v);
            }
            if (v != null) RefreshNow(v, true);
        }

        public void OpenFmrsTab()
        {
            if (!_hasFmrs || !_profileVisible) return;
            Vessel v = FlightGlobals.ActiveVessel;
            if (_autoHidden)
            {
                _autoHidden = false;
                Frame.gameObject.SetActive(true);
            }
            if (_isCollapsed)
                SetCollapsedState(false, fromUser: true, vessel: v);
            if (!Frame.IsWingOpen) Frame.SetWingOpen(true);
            SetWingTab(1);
            UpdateDetailToggleVisual();
            RefreshFmrs(true);
        }

        public void OpenManager()
        {
            _mgrPopup.Show();
            RebuildManagerList();
            RefreshManagerLockButton();
        }

        // ==================== UI Construction ====================

        private void BuildPillPane()
        {
            _pillPaneGo = VectorResources.CreateUIObject("PillPane", Frame.ContentRect);
            VectorResources.Stretch(_pillPaneGo.GetComponent<RectTransform>());
            Transform root = _pillPaneGo.transform;

            // Clicking the pill body expands the staging rail immediately
            var bodyHit = VectorResources.CreatePanel("PillHit", root, Color.clear, Color.clear, 0f, true);
            VectorResources.AttachHoverHighlight(bodyHit);
            VectorResources.SetTopLeft(bodyHit.rectTransform, 0f, 0f, 94f, PillHeight);
            var bodyBtn = bodyHit.gameObject.AddComponent<Button>();
            bodyBtn.transition = Selectable.Transition.None;
            bodyBtn.onClick.AddListener(OnPillBodyClick);

            var hoverProxy = bodyHit.gameObject.AddComponent<StageHoverProxy>();
            hoverProxy.Owner = this;
            hoverProxy.GetStageIndex = GetNextHighlightStage;

            _pillGlyph = VectorResources.CreatePanel("PillGlyph", root, Color.clear, Color.clear, 0f, false);
            _pillGlyph.Glyph = VectorGlyphType.StgEngine;
            _pillGlyph.GlyphColor = VectorResources.Amber;
            VectorResources.SetTopLeft(_pillGlyph.rectTransform, 5f, 6f, 15f, 15f);

            _pillStageLbl = VectorResources.CreateText("PillStg", root, "S0", 8.4f, VectorResources.Amber, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(_pillStageLbl.rectTransform, 23f, 5f, 25f, 17f);

            _pillValLbl = VectorResources.CreateText("PillVal", root, "0 m/s", 7.8f, VectorResources.Fg2, TextAlignmentOptions.Right, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_pillValLbl.rectTransform, 47f, 5f, 47f, 17f);

            VectorResources.CreateButton("PillExp", root, "", 8f, () => SetCollapsedState(false, fromUser: true, vessel: FlightGlobals.ActiveVessel), out _pillExpBg, out _);
            VectorResources.SetButtonStyle(_pillExpBg, null, Color.clear, Color.clear, Color.clear);
            VectorResources.SetTopLeft(_pillExpBg.rectTransform, 96f, 4f, 17f, 19f);
            _pillExpIcon = VectorResources.CreatePanel("PillExpIco", _pillExpBg.transform, Color.clear, Color.clear, 0f, false);
            _pillExpIcon.Glyph = VectorGlyphType.ChevronUp;
            _pillExpIcon.GlyphColor = VectorResources.FgMuted;
            VectorResources.Stretch(_pillExpIcon.rectTransform, 2f, 2f, 2f, 2f);

            _pillFuelBar = VectorResources.CreatePanel("PillFuel", root, new Color(1f, 1f, 1f, 0.08f), Color.clear, 0f, false);
            _pillFuelBar.UseProgressFill = true;
            _pillFuelBar.ProgressColor = VectorResources.Ok;
            VectorResources.SetTopLeft(_pillFuelBar.rectTransform, 2f, PillHeight - 2f, PillWidth - 4f, 2f);
            _pillFuelBar.gameObject.SetActive(false);

            _pillPaneGo.SetActive(false);
        }

        private void BuildExpandedPane()
        {
            _expandedPaneGo = VectorResources.CreateUIObject("ExpandedPane", Frame.ContentRect);
            VectorResources.Stretch(_expandedPaneGo.GetComponent<RectTransform>());
            Transform root = _expandedPaneGo.transform;

            // Clickable header counter (snaps scroll/inspect back to NEXT)
            VectorResources.CreateButton("StgCntBtn", root, "0 REM", 8.0f, ResetInspectFocus, out _counterBg, out _counterLbl);
            VectorResources.SetButtonStyle(_counterBg, _counterLbl, Color.clear, Color.clear, VectorResources.FgMuted);
            _counterLbl.alignment = TextAlignmentOptions.MidlineLeft;
            VectorResources.Stretch(_counterLbl.rectTransform, 2f, 0f, 2f, 0f);
            VectorResources.SetTopLeft(_counterBg.rectTransform, 4f, 3f, 58f, 17f);

            // Collapse-to-Mini-Pill toggle
            VectorResources.CreateButton("CollapseStg", root, "", 8f, () => SetCollapsedState(true, fromUser: true, vessel: FlightGlobals.ActiveVessel), out _collapseBtnBg, out _);
            VectorResources.SetButtonStyle(_collapseBtnBg, null, Color.clear, Color.clear, Color.clear);
            VectorResources.SetTopLeft(_collapseBtnBg.rectTransform, 66f, 3f, 18f, 17f);
            _collapseIcon = VectorResources.CreatePanel("ColIco", _collapseBtnBg.transform, Color.clear, Color.clear, 0f, false);
            _collapseIcon.Glyph = VectorGlyphType.ChevronDown;
            _collapseIcon.GlyphColor = VectorResources.FgMuted;
            VectorResources.Stretch(_collapseIcon.rectTransform, 2f, 2f, 2f, 2f);

            // Standard 18x18 pure-vector Detail / FMRS Expand chevron (opens Right ->)
            VectorResources.CreateExpandButton("ToggleDetail", root, VectorGlyphType.ChevronRight, ToggleDetail, out _detailBtnBg);
            VectorResources.SetTopLeft(_detailBtnBg.rectTransform, 86f, 3f, 18f, 18f);

            // Dynamic active stage rail viewport (up to 4 slots)
            var vp = VectorResources.CreateUIObject("RailViewport", root);
            _railVpRt = vp.GetComponent<RectTransform>();
            VectorResources.SetTopLeft(_railVpRt, 4f, 24f, 100f, 136f);
            var wheelProxy = vp.AddComponent<RailWheelProxy>();
            wheelProxy.OnStep = OnRailScroll;

            for (int i = 0; i < MaxRailSlots; i++)
            {
                int slotIdx = i;
                _slotStageNums[i] = -1;

                _slotBgs[i] = VectorResources.CreatePanel("Slot_" + i, vp.transform, VectorResources.Surface1, Color.clear, 0f, true);
                VectorResources.AttachHoverHighlight(_slotBgs[i]);
                VectorResources.SetTopLeft(_slotBgs[i].rectTransform, 0f, i * 34f, 100f, 31f);

                var stageHover = _slotBgs[i].gameObject.AddComponent<StageHoverProxy>();
                stageHover.Owner = this;
                stageHover.GetStageIndex = () => _slotStageNums[slotIdx];

                var btn = _slotBgs[i].gameObject.AddComponent<Button>();
                btn.transition = Selectable.Transition.None;
                btn.onClick.AddListener(() => OnSlotClicked(slotIdx));

                _slotNums[i] = VectorResources.CreateText("N_" + i, _slotBgs[i].transform, "", 8.0f, VectorResources.Fg2, TextAlignmentOptions.Left, FontStyles.Bold);
                VectorResources.SetTopLeft(_slotNums[i].rectTransform, 5f, 2f, 48f, 13f);

                _slotIcon2[i] = VectorResources.CreatePanel("I2_" + i, _slotBgs[i].transform, Color.clear, Color.clear, 0f, false);
                VectorResources.SetTopLeft(_slotIcon2[i].rectTransform, 56f, 2f, 13f, 13f);
                _slotIcon2[i].gameObject.SetActive(false);

                _slotIcon1[i] = VectorResources.CreatePanel("I1_" + i, _slotBgs[i].transform, Color.clear, Color.clear, 0f, false);
                VectorResources.SetTopLeft(_slotIcon1[i].rectTransform, 71f, 2f, 13f, 13f);
                _slotIcon1[i].gameObject.SetActive(false);

                _slotCnts[i] = VectorResources.CreateText("C_" + i, _slotBgs[i].transform, "", 6.8f, VectorResources.FgMuted, TextAlignmentOptions.Right, FontStyles.Bold);
                VectorResources.SetTopLeft(_slotCnts[i].rectTransform, 83f, 2f, 14f, 13f);

                _slotDvs[i] = VectorResources.CreateText("D_" + i, _slotBgs[i].transform, "", 7.8f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Normal, true);
                VectorResources.SetTopLeft(_slotDvs[i].rectTransform, 5f, 15f, 65f, 13f);

                _slotSubs[i] = VectorResources.CreateText("Sub_" + i, _slotBgs[i].transform, "", 6.8f, VectorResources.FgMuted, TextAlignmentOptions.Right, FontStyles.Bold);
                VectorResources.SetTopLeft(_slotSubs[i].rectTransform, 70f, 15f, 26f, 13f);

                _slotFuelBars[i] = VectorResources.CreatePanel("Fuel_" + i, _slotBgs[i].transform, new Color(1f, 1f, 1f, 0.08f), Color.clear, 0f, false);
                _slotFuelBars[i].UseProgressFill = true;
                _slotFuelBars[i].ProgressColor = VectorResources.Ok;
                VectorResources.SetTopLeft(_slotFuelBars[i].rectTransform, 2f, 29f, 96f, 2f);
                _slotFuelBars[i].gameObject.SetActive(false);
            }

            // Safe Footer: Staging Lock (Alt+L synced) + MANAGE (+ FMRS pill)
            VectorResources.CreateButton("LockStgBtn", root, _hasFmrs ? "" : "LOCK", 7.4f, ToggleStagingLock, out _lockBtnBg, out _lockLbl);
            _lockIcon = VectorResources.CreatePanel("LockIco", _lockBtnBg.transform, Color.clear, Color.clear, 0f, false);
            _lockIcon.Glyph = VectorGlyphType.LockOpen;
            _lockIcon.GlyphColor = VectorResources.FgMuted;

            VectorResources.CreateButton("ManageBtn", root, _hasFmrs ? "MNG" : "MANAGE", 7.5f, OpenManager, out _mngBtnBg, out _mngLbl);
            VectorResources.SetButtonStyle(_mngBtnBg, _mngLbl, VectorResources.AccentFill, Color.clear, VectorResources.Accent);

            if (_hasFmrs)
            {
                VectorResources.CreateButton("FmrsFootBtn", root, "FMRS", 7.4f, OnCoreFmrsClick, out _fmrsFootBg, out _fmrsFootLbl);
            }
        }

        private void BuildDetailWing()
        {
            Transform w = Frame.WingRect;
            float ww = _wingWidth;
            float bodyTop = 24f;

            // 24px stepped wing header (shows DETAIL|FMRS tabs when FMRS is installed, or stage title + MNG shortcut)
            var wHead = VectorResources.CreatePanel("WHead", w, VectorResources.Surface1, Color.clear, 0f);
            VectorResources.SetTopLeft(wHead.rectTransform, 0f, 0f, ww, 24f);

            if (_hasFmrs)
            {
                VectorResources.CreateButton("WTabDet", wHead.transform, "DETAIL", 7.4f, () => SetWingTab(0), out _wTabDetBg, out _wTabDetLbl);
                VectorResources.SetTopLeft(_wTabDetBg.rectTransform, 5f, 3f, 56f, 17f);

                VectorResources.CreateButton("WTabFmrs", wHead.transform, "FMRS", 7.4f, () => SetWingTab(1), out _wTabFmrsBg, out _wTabFmrsLbl);
                VectorResources.SetTopLeft(_wTabFmrsBg.rectTransform, 64f, 3f, 74f, 17f);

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
            else
            {
                _prvStageLbl = VectorResources.CreateText("PrvStgHdr", wHead.transform, "STAGE 0", 7.8f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Bold);
                VectorResources.SetTopLeft(_prvStageLbl.rectTransform, 8f, 4f, ww - 16f, 16f);
            }

            // TAB 0: STAGE DETAIL PANE
            float ph = WingHeight - bodyTop; // 202px
            _detailPaneGo = VectorResources.CreateUIObject("DetailPane", w);
            VectorResources.SetTopLeft(_detailPaneGo.GetComponent<RectTransform>(), 0f, bodyTop, ww, ph);
            Transform dp = _detailPaneGo.transform;

            if (_hasFmrs)
            {
                _prvStageLbl = VectorResources.CreateText("PrvStgK", dp, "S0 · NEXT", 7.6f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
                VectorResources.SetTopLeft(_prvStageLbl.rectTransform, 8f, 6f, 74f, 15f);
            }
            else
            {
                var dvK = VectorResources.CreateText("DvK", dp, "dV", 7.8f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
                VectorResources.SetTopLeft(dvK.rectTransform, 8f, 6f, 26f, 15f);
            }

            _prvDv = VectorResources.CreateText("PrvDv", dp, "0 m/s", 11.2f, VectorResources.Fg, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(_prvDv.rectTransform, _hasFmrs ? 82f : 34f, 5f, ww - (_hasFmrs ? 90f : 42f), 16f);

            _prvTwr = VectorResources.CreateText("PrvTwr", dp, "TWR 0.00", 8.2f, VectorResources.FgMuted, TextAlignmentOptions.Left);
            VectorResources.SetTopLeft(_prvTwr.rectTransform, 8f, 24f, 88f, 13f);

            _prvBurn = VectorResources.CreateText("PrvBurn", dp, "00m00s", 8.2f, VectorResources.FgMuted, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_prvBurn.rectTransform, ww - 76f, 24f, 68f, 13f);

            var host = VectorResources.CreateUIObject("PartsScrollHost", dp);
            VectorResources.SetTopLeft(host.GetComponent<RectTransform>(), 6f, 42f, ww - 12f, ph - 48f);
            PopupFrame.CreateOverlayScrollView(host.transform, out _prvPartsContent);

            if (_hasFmrs)
            {
                BuildFmrsPane(w, ww, bodyTop);
                SetWingTab(0);
            }
        }

        private void BuildFmrsPane(Transform w, float ww, float bodyTop)
        {
            float ph = WingHeight - bodyTop; // 202px
            _fmrsPaneGo = VectorResources.CreateUIObject("FmrsPane", w);
            VectorResources.SetTopLeft(_fmrsPaneGo.GetComponent<RectTransform>(), 0f, bodyTop, ww, ph);
            Transform fp = _fmrsPaneGo.transform;

            // Status bar (y=0..24)
            VectorResources.CreateButton("FmrsArm", fp, "ARMED", 7.4f, () =>
            {
                _fmrs.IsArmed = !_fmrs.IsArmed;
                RefreshFmrs(true);
            }, out _fmrsArmBg, out _fmrsArmLbl);
            VectorResources.SetTopLeft(_fmrsArmBg.rectTransform, 6f, 4f, 64f, 17f);

            _fmrsMetLbl = VectorResources.CreateText("FMet", fp, "T+00:00", 7.8f, VectorResources.FgMuted, TextAlignmentOptions.Center);
            VectorResources.SetTopLeft(_fmrsMetLbl.rectTransform, 73f, 4f, 68f, 17f);

            _fmrsBranchBg = VectorResources.CreatePanel("FBrBg", fp, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(_fmrsBranchBg.rectTransform, ww - 68f, 4f, 62f, 17f);
            _fmrsBranchLbl = VectorResources.CreateText("FBrL", _fmrsBranchBg.transform, "MAIN", 7.2f, VectorResources.Fg2, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.Stretch(_fmrsBranchLbl.rectTransform);

            // Dropped Stages List Host (y=26..172)
            float listH = ph - 56f; // 146px
            _fmrsListHostGo = VectorResources.CreateUIObject("FmrsListHost", fp);
            VectorResources.SetTopLeft(_fmrsListHostGo.GetComponent<RectTransform>(), 6f, 26f, ww - 12f, listH);
            PopupFrame.CreateOverlayScrollView(_fmrsListHostGo.transform, out _fmrsListContent);

            // Inline FMRS Settings Pane (0px resize!)
            _fmrsSetGo = VectorResources.CreateUIObject("FmrsSetPane", fp);
            VectorResources.SetTopLeft(_fmrsSetGo.GetComponent<RectTransform>(), 6f, 26f, ww - 12f, listH);
            Transform sp = _fmrsSetGo.transform;

            string[] stNames = { "MESSAGES", "AUTO CUT", "AUTO REC", "THROT LOG" };
            float btnW = (ww - 16f) * 0.5f;
            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                int r = i / 2;
                int c = i % 2;
                VectorResources.CreateButton("FSt_" + i, sp, stNames[i], 7.2f, () => ToggleFmrsSetting(idx), out _fmrsSetBgs[i], out _fmrsSetLbls[i]);
                VectorResources.SetTopLeft(_fmrsSetBgs[i].rectTransform, c * (btnW + 4f), 4f + r * 24f, btnW, 19f);
            }

            var dlLbl = VectorResources.CreateText("FDlK", sp, "DELAY", 7.4f, VectorResources.Fg2, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(dlLbl.rectTransform, 0f, 58f, 42f, 16f);

            var slGo = VectorResources.CreateUIObject("FDlSl", sp);
            VectorResources.SetTopLeft(slGo.GetComponent<RectTransform>(), 44f, 60f, ww - 98f, 12f);
            var trk = VectorResources.CreatePanel("Trk", slGo.transform, VectorResources.Surface2, Color.clear, 0f);
            VectorResources.Stretch(trk.rectTransform, 0f, 4f, 0f, 4f);
            var hArea = VectorResources.CreateUIObject("HA", slGo.transform);
            VectorResources.Stretch(hArea.GetComponent<RectTransform>(), 3f, 0f, 3f, 0f);
            var knob = VectorResources.CreatePanel("Knob", hArea.transform, VectorResources.Accent, Color.clear, 0f, true);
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
            VectorResources.SetTopLeft(_fmrsDelayLbl.rectTransform, ww - 48f, 58f, 36f, 16f);

            VectorResources.CreateButton("FClose", sp, "CLOSE FMRS SESSION", 7.4f, () =>
            {
                if (!_fmrsCloseConfirm) { _fmrsCloseConfirm = true; RefreshFmrs(true); return; }
                _fmrsCloseConfirm = false;
                _fmrsShowSettings = false;
                _fmrs.CloseSession();
                RefreshFmrs(true);
            }, out _fmrsCloseBg, out _fmrsCloseLbl);
            VectorResources.SetButtonStyle(_fmrsCloseBg, _fmrsCloseLbl, VectorResources.DangerFill, Color.clear, VectorResources.Danger);
            VectorResources.SetTopLeft(_fmrsCloseBg.rectTransform, 0f, listH - 22f, ww - 12f, 20f);
            _fmrsSetGo.SetActive(false);

            // Wing Footer (y = ph - 27 .. ph)
            var footBg = VectorResources.CreatePanel("FFoot", fp, VectorResources.Surface1, Color.clear, 0f);
            VectorResources.SetTopLeft(footBg.rectTransform, 0f, ph - 27f, ww, 27f);

            VectorResources.CreateButton("FJumpMain", footBg.transform, "< JUMP MAIN", 7.6f, () =>
            {
                _fmrsRevertConfirm = false;
                _fmrs.JumpToMain();
            }, out _fmrsJumpMainBg, out _fmrsJumpMainLbl);
            VectorResources.SetButtonStyle(_fmrsJumpMainBg, _fmrsJumpMainLbl, VectorResources.OkFill, Color.clear, VectorResources.Ok);
            VectorResources.SetTopLeft(_fmrsJumpMainBg.rectTransform, 6f, 4f, 120f, 19f);

            VectorResources.CreateButton("FRevert", footBg.transform, "REVERT LAUNCH", 7.4f, () =>
            {
                if (!_fmrsRevertConfirm) { _fmrsRevertConfirm = true; RefreshFmrs(true); return; }
                _fmrsRevertConfirm = false;
                _fmrs.RevertToLaunch();
            }, out _fmrsRevBg, out _fmrsRevLbl);
            VectorResources.SetTopLeft(_fmrsRevBg.rectTransform, 6f, 4f, ww - 12f, 19f);
        }

        private void BuildManagerPopup(Transform canvasRoot)
        {
            _mgrPopup = PopupFrame.Create("StagingManager", canvasRoot, 464f, 356f, 26f, 28f);
            _mgrPopup.OnClosed += ClearPartHighlights;

            var title = VectorResources.CreateText("MgrTitle", _mgrPopup.HeaderRect, "STAGING", 9f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(title.rectTransform, 10f, 6f, 100f, 14f);

            VectorResources.CreateButton("AddStage", _mgrPopup.HeaderRect, "+ STAGE", 8f, () => InsertStageAt(0), out var aBg, out var aLbl);
            VectorResources.SetButtonStyle(aBg, aLbl, VectorResources.AccentFill, Color.clear, VectorResources.Accent);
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
            VectorResources.SetButtonStyle(clBg, clLbl, VectorResources.Surface1, Color.clear, VectorResources.Fg2);
            VectorResources.SetTopLeft(clBg.rectTransform, 8f, 5f, 94f, 18f);

            VectorResources.CreateButton("MgrLock", _mgrPopup.FooterRect, "LOCK", 7.8f, ToggleStagingLock, out _mgrLockBg, out _mgrLockLbl);
            VectorResources.SetTopLeft(_mgrLockBg.rectTransform, 108f, 5f, 78f, 18f);
            _mgrLockIcon = VectorResources.CreatePanel("MgrLockIco", _mgrLockBg.transform, Color.clear, Color.clear, 0f, false);
            _mgrLockIcon.Glyph = VectorGlyphType.LockOpen;
            _mgrLockIcon.GlyphColor = VectorResources.FgMuted;
            VectorResources.SetTopLeft(_mgrLockIcon.rectTransform, 5f, 2f, 14f, 14f);
            VectorResources.Stretch(_mgrLockLbl.rectTransform, 20f, 0f, 3f, 0f);
            _mgrLockLbl.alignment = TextAlignmentOptions.MidlineLeft;

            VectorResources.CreateButton("DoneMgr", _mgrPopup.FooterRect, "DONE", 8.5f, () => _mgrPopup.Hide(), out var dBg, out var dLbl);
            VectorResources.SetButtonStyle(dBg, dLbl, VectorResources.AccentFill, Color.clear, VectorResources.Accent);
            VectorResources.SetTopLeft(dBg.rectTransform, 400f, 5f, 56f, 18f);
        }

        // ==================== Lifecycle & Adaptive Geometry ====================

        private void EvaluateLifecycle(Vessel v, bool immediate)
        {
            if (v == null || !_profileVisible) return;
            if (immediate)
                ScanStageSummaries(v, Math.Max(1, StageManager.StageCount));

            StagingBehaviorMode mode = _cfg != null ? _cfg.StagingMode : StagingBehaviorMode.Smart;
            if (mode == StagingBehaviorMode.Manual)
            {
                if (_autoHidden)
                {
                    _autoHidden = false;
                    Frame.SetVisible(true);
                }
                return;
            }

            bool demandsAttention = DoesFlightDemandStaging(v, out int fmrsFlying);

            // Clear user's manual override when vessel changes flight phase fundamentally (e.g. orbit -> reentry, pad -> orbit)
            if (_manualCollapseOverride && v.situation != _manualOverrideSituation)
            {
                bool prevOrbit = _manualOverrideSituation == Vessel.Situations.ORBITING || _manualOverrideSituation == Vessel.Situations.ESCAPING;
                bool nowOrbit = v.situation == Vessel.Situations.ORBITING || v.situation == Vessel.Situations.ESCAPING;
                if (prevOrbit != nowOrbit || v.situation == Vessel.Situations.PRELAUNCH)
                    _manualCollapseOverride = false;
            }

            // Active FMRS dropped booster or switched branch always overrides collapse/auto-hide
            if (_hasFmrs && (_fmrs.IsSwitchedToDropped || fmrsFlying > 0))
            {
                _idleSinceTime = -1f;
                if (_autoHidden)
                {
                    _autoHidden = false;
                    Frame.gameObject.SetActive(true);
                }
                if (_isCollapsed && !_manualCollapseOverride)
                    SetCollapsedState(false, fromUser: false, vessel: v);
                return;
            }

            if (demandsAttention)
            {
                _idleSinceTime = -1f;
                if (_autoHidden)
                {
                    _autoHidden = false;
                    Frame.gameObject.SetActive(true);
                }
                if (!_manualCollapseOverride && _isCollapsed)
                    SetCollapsedState(false, fromUser: false, vessel: v);
            }
            else
            {
                // Vessel is in stable orbit / landed / exhausted stages
                float now = Time.unscaledTime;
                if (_idleSinceTime < 0f)
                    _idleSinceTime = immediate ? (now - OrbitCollapseDelaySec - 1f) : now;

                bool settled = immediate || (now - _idleSinceTime) >= OrbitCollapseDelaySec;
                if (!settled) return;

                if (mode == StagingBehaviorMode.AutoHide)
                {
                    if (!_manualCollapseOverride && !_autoHidden && !Frame.IsWingOpen)
                    {
                        ClearPartHighlights();
                        _autoHidden = true;
                        Frame.gameObject.SetActive(false);
                    }
                }
                else // Smart
                {
                    if (_autoHidden)
                    {
                        _autoHidden = false;
                        Frame.gameObject.SetActive(true);
                    }
                    if (!_manualCollapseOverride && !_isCollapsed && !Frame.IsWingOpen)
                        SetCollapsedState(true, fromUser: false, vessel: v);
                }
            }
        }

        private bool DoesFlightDemandStaging(Vessel v, out int fmrsFlying)
        {
            fmrsFlying = 0;
            if (_hasFmrs)
            {
                _fmrs.ReadDroppedStages(_fmrsDropped);
                for (int i = 0; i < _fmrsDropped.Count; i++)
                    if (_fmrsDropped[i].State == FmrsStageState.Flying) fmrsFlying++;
                if (_fmrs.IsSwitchedToDropped || fmrsFlying > 0) return true;
            }

            if (_asc != null && _asc.IsEngaged) return true;

            int totalStages = Math.Max(1, StageManager.StageCount);
            int remaining = Mathf.Clamp(v.currentStage, 0, totalStages);

            if (v.situation == Vessel.Situations.PRELAUNCH)
                return remaining > 0;

            bool inAtmo = v.mainBody != null && v.mainBody.atmosphere && v.altitude < v.mainBody.atmosphereDepth;

            // Atmospheric ascent / descent / suborbital trajectory with remaining stages (boosters, fairings, chutes, decouplers)
            if (v.situation == Vessel.Situations.FLYING || v.situation == Vessel.Situations.SUB_ORBITAL)
            {
                if (remaining > 0) return true;
                if (v.situation == Vessel.Situations.SUB_ORBITAL && HasAnyActiveBurningEngine(v)) return true;
            }

            // Reentry EDL: entering atmosphere with chutes or decouplers still staged
            if (inAtmo && remaining > 0)
            {
                for (int s = 0; s < remaining && s < _summaries.Length; s++)
                    if (_summaries[s].ChtCount > 0 || _summaries[s].DecCount > 0)
                        return true;
            }

            return false;
        }

        private void SetCollapsedState(bool collapsed, bool fromUser, Vessel vessel)
        {
            if (fromUser && vessel != null)
            {
                _manualCollapseOverride = true;
                _manualOverrideSituation = vessel.situation;
            }

            if (_isCollapsed == collapsed && _lastAppliedCollapsed == collapsed)
                return;

            _isCollapsed = collapsed;
            if (collapsed && Frame.IsWingOpen)
            {
                Frame.SetWingOpen(false);
                UpdateDetailToggleVisual();
            }
            ClearPartHighlights();
            ApplyCoreGeometry(force: true);
        }

        private void ApplyCoreGeometry(bool force = false)
        {
            int slots = Mathf.Clamp(_visibleSlotCount, 1, MaxRailSlots);
            if (!force && _lastAppliedCollapsed == _isCollapsed && _lastAppliedSlotCount == slots)
                return;

            _lastAppliedCollapsed = _isCollapsed;
            _lastAppliedSlotCount = slots;

            _pillPaneGo.SetActive(_isCollapsed);
            _expandedPaneGo.SetActive(!_isCollapsed);

            if (_isCollapsed)
            {
                Frame.SetCoreSize(PillWidth, PillHeight);
                RefreshDirectionalChevrons();
                return;
            }

            float railH = slots * 34f;
            float totalH = 24f + railH + 28f;
            Frame.SetCoreSize(VertCoreWidth, totalH);
            Frame.ConfigureWing(WingExpandDir.Right, _wingWidth, WingHeight, alignEnd: true);

            VectorResources.SetTopLeft(_counterBg.rectTransform, 4f, 3f, 58f, 18f);
            _counterLbl.alignment = TextAlignmentOptions.MidlineLeft;
            VectorResources.SetTopLeft(_collapseBtnBg.rectTransform, 66f, 3f, 18f, 18f);
            VectorResources.SetTopLeft(_detailBtnBg.rectTransform, 86f, 3f, 18f, 18f);
            VectorResources.SetTopLeft(_railVpRt, 4f, 24f, 100f, railH);

            for (int i = 0; i < MaxRailSlots; i++)
            {
                bool vis = i < slots;
                _slotBgs[i].gameObject.SetActive(vis);
                if (!vis) continue;

                VectorResources.SetTopLeft(_slotBgs[i].rectTransform, 0f, i * 34f, 100f, 31f);
                VectorResources.SetTopLeft(_slotNums[i].rectTransform, 5f, 2f, 48f, 13f);
                _slotNums[i].alignment = TextAlignmentOptions.Left;
                _slotNums[i].fontSize = 8.0f * VectorResources.FontScale;

                VectorResources.SetTopLeft(_slotIcon2[i].rectTransform, 56f, 2f, 13f, 13f);
                VectorResources.SetTopLeft(_slotIcon1[i].rectTransform, 71f, 2f, 13f, 13f);
                VectorResources.SetTopLeft(_slotCnts[i].rectTransform, 83f, 2f, 14f, 13f);

                VectorResources.SetTopLeft(_slotDvs[i].rectTransform, 5f, 15f, 65f, 13f);
                _slotDvs[i].alignment = TextAlignmentOptions.Left;
                _slotDvs[i].fontSize = 7.8f * VectorResources.FontScale;

                VectorResources.SetTopLeft(_slotSubs[i].rectTransform, 70f, 15f, 26f, 13f);
                _slotSubs[i].alignment = TextAlignmentOptions.Right;
                _slotSubs[i].fontSize = 6.8f * VectorResources.FontScale;

                VectorResources.SetTopLeft(_slotFuelBars[i].rectTransform, 2f, 29f, 96f, 2f);
            }

            float footY = 24f + railH + 3f;
            if (_hasFmrs)
            {
                VectorResources.SetTopLeft(_lockBtnBg.rectTransform, 4f, footY, 24f, 20f);
                VectorResources.SetTopLeft(_lockIcon.rectTransform, 5f, 3f, 14f, 14f);
                _lockLbl.gameObject.SetActive(false);

                VectorResources.SetTopLeft(_mngBtnBg.rectTransform, 30f, footY, 34f, 20f);
                _mngLbl.text = "MNG";
                VectorResources.SetTopLeft(_fmrsFootBg.rectTransform, 66f, footY, 38f, 20f);
            }
            else
            {
                VectorResources.SetTopLeft(_lockBtnBg.rectTransform, 4f, footY, 48f, 20f);
                VectorResources.SetTopLeft(_lockIcon.rectTransform, 4f, 3f, 13f, 13f);
                _lockLbl.gameObject.SetActive(true);
                _lockLbl.alignment = TextAlignmentOptions.MidlineLeft;
                VectorResources.Stretch(_lockLbl.rectTransform, 19f, 0f, 2f, 0f);

                VectorResources.SetTopLeft(_mngBtnBg.rectTransform, 55f, footY, 49f, 20f);
                _mngLbl.text = "MNG";
            }

            UpdateDetailToggleVisual();
            RefreshDirectionalChevrons();
        }

        private void RefreshDirectionalChevrons()
        {
            if (_pillExpIcon != null)
            {
                _pillExpIcon.Glyph = VectorGlyphType.ChevronUp;
                _pillExpIcon.SetVerticesDirty();
            }
            if (_collapseIcon != null)
            {
                _collapseIcon.Glyph = VectorGlyphType.ChevronDown;
                _collapseIcon.SetVerticesDirty();
            }
        }

        private void UpdateDetailToggleVisual()
        {
            VectorResources.SetExpandStyle(_detailBtnBg, Frame.IsWingOpen, VectorGlyphType.ChevronRight, VectorGlyphType.ChevronLeft);
        }

        // ==================== User Interactions ====================

        private void OnPillBodyClick()
        {
            if (_hasFmrs && _fmrs.IsSwitchedToDropped)
            {
                _fmrs.JumpToMain();
                return;
            }
            SetCollapsedState(false, fromUser: true, vessel: FlightGlobals.ActiveVessel);
            if (FlightGlobals.ActiveVessel != null)
                RefreshNow(FlightGlobals.ActiveVessel, true);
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

        private void ToggleDetail()
        {
            bool next = !Frame.IsWingOpen;
            Frame.SetWingOpen(next);
            UpdateDetailToggleVisual();
            if (next)
                RefreshNow(FlightGlobals.ActiveVessel, true);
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
                Color.clear,
                tab == 0 ? VectorResources.Accent : VectorResources.FgMuted);

            VectorResources.SetButtonStyle(_wTabFmrsBg, _wTabFmrsLbl,
                tab == 1 ? VectorResources.AmberFill : VectorResources.WellBg,
                Color.clear,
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

        private void OnRailScroll(int delta)
        {
            if (_displayStages.Count <= MaxRailSlots) return;
            int maxOffset = Math.Max(0, _displayStages.Count - MaxRailSlots);
            _scrollOffset = Mathf.Clamp(_scrollOffset + delta, 0, maxOffset);
            _lastInspectInteractTime = Time.unscaledTime;
            RefreshNow(FlightGlobals.ActiveVessel, false);
        }

        private void OnSlotClicked(int slotIdx)
        {
            if (slotIdx < 0 || slotIdx >= MaxRailSlots) return;
            int stg = _slotStageNums[slotIdx];
            if (stg < 0) return;

            bool sameAsInspected = _inspectedStage == stg;
            _inspectedStage = stg;
            _lastInspectInteractTime = Time.unscaledTime;

            if (!Frame.IsWingOpen)
            {
                Frame.SetWingOpen(true);
                if (_hasFmrs) SetWingTab(0);
                UpdateDetailToggleVisual();
            }
            else if (sameAsInspected && (!_hasFmrs || _wingTab == 0))
            {
                Frame.SetWingOpen(false);
                UpdateDetailToggleVisual();
            }
            else if (_hasFmrs && _wingTab != 0)
            {
                SetWingTab(0);
            }

            RefreshNow(FlightGlobals.ActiveVessel, true);
        }

        private void ResetInspectFocus()
        {
            _scrollOffset = 0;
            _inspectedStage = -1;
            _lastInspectInteractTime = -1f;
            RefreshNow(FlightGlobals.ActiveVessel, true);
        }

        private int GetNextHighlightStage()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return -1;
            int total = Math.Max(1, StageManager.StageCount);
            if (v.currentStage > 0) return Math.Min(v.currentStage - 1, total - 1);
            return v.currentStage >= 0 && v.currentStage < total ? v.currentStage : -1;
        }

        // ==================== Per-Frame Polling (5 Hz, Zero-GC Steady State) ====================

        public void UpdateFrame(Vessel v)
        {
            if (v == null || !_profileVisible) return;
            if (Time.unscaledTime < _nextPoll) return;
            _nextPoll = Time.unscaledTime + 0.2f; // 5 Hz

            if (v.id != _lastVesselId)
            {
                _lastVesselId = v.id;
                OnVesselChanged();
                _lastVesselId = v.id;
            }

            // Always scan lightweight part summary before lifecycle evaluation (handles AutoHide wakeups!)
            int totalStages = Math.Max(1, StageManager.StageCount);
            ScanStageSummaries(v, totalStages);

            // Detect live Alt+L lock transitions even while collapsed/auto-hidden
            bool locked = IsStagingLocked();
            if (locked != _lastLockState)
            {
                _lastLockState = locked;
                if (_mgrPopup != null && _mgrPopup.IsOpen)
                    RefreshManagerLockButton();
            }

            EvaluateLifecycle(v, immediate: false);

            if (!Frame.gameObject.activeInHierarchy) return;

            // Auto-return scroll/inspect focus after idle if Detail Wing is closed
            if ((_scrollOffset != 0 || _inspectedStage >= 0) && !Frame.IsWingOpen &&
                _lastInspectInteractTime > 0f && (Time.unscaledTime - _lastInspectInteractTime) >= InspectAutoReturnSec)
            {
                _scrollOffset = 0;
                _inspectedStage = -1;
                _lastInspectInteractTime = -1f;
            }

            RefreshNow(v, false);
            if (_hasFmrs) RefreshFmrs(false);
        }

        private void ScanStageSummaries(Vessel v, int totalStages)
        {
            int cap = Math.Min(totalStages, _summaries.Length);
            for (int s = 0; s < cap; s++)
                _summaries[s] = default;

            if (v.Parts != null)
            {
                int partCount = v.Parts.Count;
                for (int i = 0; i < partCount; i++)
                {
                    Part p = v.Parts[i];
                    if (p == null || !p.hasStagingIcon) continue;
                    int s = p.inverseStage;
                    if (s < 0 || s >= cap) continue;

                    ref StageSummary sum = ref _summaries[s];
                    sum.TotalCount++;
                    if (p.State == PartStates.ACTIVE) sum.HasActivePart = true;

                    ClassifyPartKind(p, out PartKind kind);
                    switch (kind)
                    {
                        case PartKind.Engine:    sum.EngCount++; break;
                        case PartKind.Decoupler: sum.DecCount++; break;
                        case PartKind.Parachute: sum.ChtCount++; break;
                        case PartKind.Fairing:   sum.SepCount++; break;
                        case PartKind.Clamp:     sum.ClmCount++; break;
                        default:                 sum.PrtCount++; break;
                    }
                }
            }

            for (int s = 0; s < cap; s++)
                ResolveSummaryGlyphs(ref _summaries[s]);
        }

        private static void ResolveSummaryGlyphs(ref StageSummary sum)
        {
            // Priority: Parachute (safety) > Engine (thrust) > Decoupler (sep) > Fairing > Clamp > Part
            AssignGlyphSlot(ref sum, sum.ChtCount, VectorGlyphType.StgParachute, VectorResources.Ok);
            AssignGlyphSlot(ref sum, sum.EngCount, VectorGlyphType.StgEngine, VectorResources.Amber);
            AssignGlyphSlot(ref sum, sum.DecCount, VectorGlyphType.StgDecoupler, VectorResources.Accent);
            AssignGlyphSlot(ref sum, sum.SepCount, VectorGlyphType.StgFairing, VectorResources.Normal);
            AssignGlyphSlot(ref sum, sum.ClmCount, VectorGlyphType.StgClamp, VectorResources.Danger);
            AssignGlyphSlot(ref sum, sum.PrtCount, VectorGlyphType.StgPart, VectorResources.Fg2);
        }

        private static void AssignGlyphSlot(ref StageSummary sum, int count, VectorGlyphType glyph, Color col)
        {
            if (count <= 0) return;
            if (sum.PrimaryGlyph == VectorGlyphType.None)
            {
                sum.PrimaryGlyph = glyph;
                sum.PrimaryColor = col;
                sum.PrimaryCount = count;
            }
            else if (sum.SecondaryGlyph == VectorGlyphType.None)
            {
                sum.SecondaryGlyph = glyph;
                sum.SecondaryColor = col;
            }
        }

        private bool HasAnyActiveBurningEngine(Vessel v)
        {
            if (v?.Parts == null) return false;
            int n = v.Parts.Count;
            for (int i = 0; i < n; i++)
            {
                Part p = v.Parts[i];
                if (p == null || p.State != PartStates.ACTIVE) continue;
                var mods = p.Modules;
                for (int m = 0; m < mods.Count; m++)
                {
                    if (mods[m] is ModuleEngines eng && eng.EngineIgnited && !eng.flameout && eng.isOperational)
                        return true;
                }
            }
            return false;
        }

        private bool TryComputeActiveBurnFuelFraction(Vessel v, int curStage, double curStageDv, out float frac)
        {
            frac = 0f;
            if (v?.Parts == null) return false;

            bool foundStageEng = false;
            double stageMinRatio = 2.0;
            bool foundAnyEng = false;
            double anyMinRatio = 2.0;

            int n = v.Parts.Count;
            for (int i = 0; i < n; i++)
            {
                Part p = v.Parts[i];
                if (p == null || p.State != PartStates.ACTIVE) continue;
                var mods = p.Modules;
                for (int m = 0; m < mods.Count; m++)
                {
                    if (!(mods[m] is ModuleEngines eng) || !eng.EngineIgnited || eng.flameout || !eng.isOperational)
                        continue;

                    double engRatio = 2.0;
                    var props = eng.propellants;
                    if (props != null)
                    {
                        for (int k = 0; k < props.Count; k++)
                        {
                            Propellant pr = props[k];
                            if (pr == null || pr.ignoreForIsp) continue;
                            pr.UpdateConnectedResources(p);
                            if (pr.totalResourceCapacity > 1e-4)
                            {
                                double r = pr.currentAmount / pr.totalResourceCapacity;
                                if (r < engRatio) engRatio = r;
                            }
                        }
                    }

                    if (engRatio <= 1.5)
                    {
                        foundAnyEng = true;
                        if (engRatio < anyMinRatio) anyMinRatio = engRatio;
                        if (p.inverseStage == curStage)
                        {
                            foundStageEng = true;
                            if (engRatio < stageMinRatio) stageMinRatio = engRatio;
                        }
                    }
                }
            }

            if (foundStageEng)
            {
                frac = Mathf.Clamp01((float)stageMinRatio);
                return true;
            }
            if (foundAnyEng)
            {
                frac = Mathf.Clamp01((float)anyMinRatio);
                return true;
            }

            // Secondary analytical fallback when engine uses custom propellant module
            if (curStageDv > 0.5 && HasAnyActiveBurningEngine(v))
            {
                if (_peakDvStage != curStage || curStageDv > _peakStageDv)
                {
                    _peakDvStage = curStage;
                    _peakStageDv = curStageDv;
                }
                if (_peakStageDv > 0.5)
                {
                    frac = Mathf.Clamp01((float)(curStageDv / _peakStageDv));
                    return true;
                }
            }
            return false;
        }

        private double GetStageDv(Vessel v, int stgNum, bool isCurrentActive, out double burnTime, out double twr)
        {
            burnTime = 0.0;
            twr = 0.0;
            if (_dv != null)
            {
                if (_dv.TryGetStage(stgNum, out StageDeltaVData s))
                {
                    burnTime = s.BurnTime;
                    twr = s.TWRActual;
                    return s.DeltaVActual;
                }
                if (isCurrentActive && _dv.ActiveStage.Valid && _dv.ActiveStageIndex == stgNum)
                {
                    burnTime = _dv.ActiveStage.BurnTime;
                    twr = _dv.ActiveStage.TWRActual;
                    return _dv.ActiveStage.DeltaVActual;
                }
                return 0.0;
            }
            if (v?.VesselDeltaV == null || !v.VesselDeltaV.IsReady || v.VesselDeltaV.SimulationRunning) return 0.0;
            DeltaVStageInfo dvi = v.VesselDeltaV.GetStage(stgNum);
            if (dvi == null && isCurrentActive && v.VesselDeltaV.OperatingStageInfo != null && v.VesselDeltaV.OperatingStageInfo.Count > 0)
                dvi = v.VesselDeltaV.OperatingStageInfo[0];
            if (dvi != null)
            {
                burnTime = dvi.stageBurnTime;
                twr = dvi.TWRActual;
                return dvi.deltaVActual;
            }
            return 0.0;
        }

        private void RefreshNow(Vessel v, bool forceParts)
        {
            if (v == null) return;
            _dv?.Poll(v);

            int totalStages = Math.Max(1, StageManager.StageCount);
            int curStage = v.currentStage;
            bool hasCurrent = curStage >= 0 && curStage < totalStages;
            int remainingStages = Mathf.Clamp(curStage, 0, totalStages);
            int nextStage = curStage > 0 ? Math.Min(curStage - 1, totalStages - 1) : -1;
            bool locked = IsStagingLocked();

            // Active stage burn fuel fraction (used both in Rail CUR card and Collapsed Mini-Pill)
            double curBurn = 0.0;
            double curDv = hasCurrent ? GetStageDv(v, curStage, true, out curBurn, out _) : 0.0;
            float fuelFrac = 0f;
            bool hasBurnBar = hasCurrent && TryComputeActiveBurnFuelFraction(v, curStage, curDv, out fuelFrac);
            Color burnBarCol = fuelFrac <= 0.06f ? VectorResources.Danger
                : (fuelFrac <= 0.18f ? VectorResources.Amber : VectorResources.Ok);

            // Build active-only display list (skips DONE stages > curStage to eliminate empty clutter!)
            _displayStages.Clear();
            int maxShownStage = hasCurrent ? curStage : (totalStages - 1);
            for (int s = 0; s <= maxShownStage; s++)
                _displayStages.Add(s);
            if (_displayStages.Count == 0)
                _displayStages.Add(0);

            _visibleSlotCount = Mathf.Clamp(_displayStages.Count, 1, MaxRailSlots);
            ApplyCoreGeometry(force: false);

            // ---- Collapsed Mini-Pill Update ----
            if (_isCollapsed)
            {
                RefreshCollapsedPill(v, nextStage, curStage, hasCurrent, remainingStages, locked, hasBurnBar, fuelFrac, burnBarCol);
                return;
            }

            // ---- Expanded Rail Header & Lock Footer Update ----
            int maxScroll = Math.Max(0, _displayStages.Count - _visibleSlotCount);
            _scrollOffset = Mathf.Clamp(_scrollOffset, 0, maxScroll);

            // Default window anchors at the bottom of _displayStages (showing CUR + NEXT + upcoming above)
            int windowStart = Math.Max(0, _displayStages.Count - _visibleSlotCount - _scrollOffset);

            int focusStage = _inspectedStage >= 0 && _inspectedStage < totalStages
                ? _inspectedStage
                : (nextStage >= 0 ? nextStage : (hasCurrent ? curStage : 0));

            bool customFocus = _scrollOffset != 0 || (_inspectedStage >= 0 && _inspectedStage != (nextStage >= 0 ? nextStage : curStage));
            if (customFocus)
            {
                _fmt.Clear();
                _fmt.Append("• S"); _fmt.AppendInt(focusStage);
                _fmt.Commit(_counterLbl);
                _counterLbl.color = VectorResources.Accent;
            }
            else if (remainingStages > 0)
            {
                _fmt.Clear();
                _fmt.AppendInt(remainingStages); _fmt.Append(" REM");
                _fmt.Commit(_counterLbl);
                _counterLbl.color = locked ? VectorResources.Danger : VectorResources.FgMuted;
            }
            else
            {
                _counterLbl.text = "STG 0";
                _counterLbl.color = locked ? VectorResources.Danger : VectorResources.FgDim;
            }

            RefreshCoreLockButton(locked);

            // ---- Populate Dynamic Active Rail Slots ----
            for (int i = 0; i < MaxRailSlots; i++)
            {
                if (i >= _visibleSlotCount)
                {
                    _slotStageNums[i] = -1;
                    _slotBgs[i].gameObject.SetActive(false);
                    continue;
                }

                int listIdx = windowStart + i;
                int stgNum = (listIdx >= 0 && listIdx < _displayStages.Count) ? _displayStages[listIdx] : -1;
                _slotStageNums[i] = stgNum;

                if (stgNum < 0)
                {
                    _slotBgs[i].gameObject.SetActive(false);
                    continue;
                }

                _slotBgs[i].gameObject.SetActive(true);

                bool isCur = hasCurrent && stgNum == curStage;
                bool isNext = stgNum == nextStage && !isCur;
                bool isInspected = Frame.IsWingOpen && stgNum == focusStage && !isNext && !isCur;
                StageSummary sum = stgNum < _summaries.Length ? _summaries[stgNum] : default;

                // Tonal surface hierarchy (borderless stepped matte)
                if (isNext)
                {
                    _slotBgs[i].FillColor = locked ? VectorResources.DangerFill : VectorResources.AmberFill;
                    _slotNums[i].color = locked ? VectorResources.Danger : VectorResources.Amber;
                    _slotDvs[i].color = VectorResources.Fg;
                    _fmt.Clear(); _fmt.Append('S'); _fmt.AppendInt(stgNum); _fmt.Append(locked ? " LCK" : " NXT");
                    _fmt.Commit(_slotNums[i]);
                }
                else if (isCur)
                {
                    _slotBgs[i].FillColor = VectorResources.OkFill;
                    _slotNums[i].color = VectorResources.Ok;
                    _slotDvs[i].color = VectorResources.Fg;
                    _fmt.Clear(); _fmt.Append('S'); _fmt.AppendInt(stgNum); _fmt.Append(" CUR");
                    _fmt.Commit(_slotNums[i]);
                }
                else if (isInspected)
                {
                    _slotBgs[i].FillColor = VectorResources.AccentFill;
                    _slotNums[i].color = VectorResources.Accent;
                    _slotDvs[i].color = VectorResources.Fg;
                    _fmt.Clear(); _fmt.Append('S'); _fmt.AppendInt(stgNum);
                    _fmt.Commit(_slotNums[i]);
                }
                else
                {
                    _slotBgs[i].FillColor = VectorResources.Surface1;
                    _slotNums[i].color = VectorResources.Fg2;
                    _slotDvs[i].color = VectorResources.FgMuted;
                    _fmt.Clear(); _fmt.Append('S'); _fmt.AppendInt(stgNum);
                    _fmt.Commit(_slotNums[i]);
                }
                _slotBgs[i].SetVerticesDirty();

                // Pure-vector part-type glyphs directly on rail slot (aligned cleanly with or without ×N count)
                bool hasMultiCnt = sum.PrimaryGlyph != VectorGlyphType.None && sum.PrimaryCount > 1;
                VectorResources.SetTopLeft(_slotIcon1[i].rectTransform, hasMultiCnt ? 70f : 83f, 2f, 13f, 13f);
                VectorResources.SetTopLeft(_slotIcon2[i].rectTransform, hasMultiCnt ? 55f : 68f, 2f, 13f, 13f);
                VectorResources.SetTopLeft(_slotCnts[i].rectTransform, 83f, 2f, 14f, 13f);

                if (sum.PrimaryGlyph != VectorGlyphType.None)
                {
                    _slotIcon1[i].gameObject.SetActive(true);
                    _slotIcon1[i].Glyph = sum.PrimaryGlyph;
                    _slotIcon1[i].GlyphColor = sum.PrimaryColor;
                    _slotIcon1[i].SetVerticesDirty();

                    if (hasMultiCnt)
                    {
                        _fmt.Clear(); _fmt.Append('×'); _fmt.AppendInt(sum.PrimaryCount);
                        _fmt.Commit(_slotCnts[i]);
                        _slotCnts[i].color = sum.PrimaryColor;
                    }
                    else
                    {
                        _slotCnts[i].text = string.Empty;
                    }
                }
                else
                {
                    _slotIcon1[i].gameObject.SetActive(false);
                    _slotCnts[i].text = string.Empty;
                }

                if (sum.SecondaryGlyph != VectorGlyphType.None)
                {
                    _slotIcon2[i].gameObject.SetActive(true);
                    _slotIcon2[i].Glyph = sum.SecondaryGlyph;
                    _slotIcon2[i].GlyphColor = sum.SecondaryColor;
                    _slotIcon2[i].SetVerticesDirty();
                }
                else
                {
                    _slotIcon2[i].gameObject.SetActive(false);
                }

                // Bottom row: ΔV or literal stage action + burn time on CUR
                double stgBurn = curBurn;
                double stgTwr = 0.0;
                double dv = isCur ? curDv : GetStageDv(v, stgNum, false, out stgBurn, out stgTwr);

                if (dv > 0.5)
                {
                    _fmt.Clear(); _fmt.AppendFixed(dv, 0, true); _fmt.Append(" m/s"); _fmt.Commit(_slotDvs[i]);
                }
                else
                {
                    FormatStageActionLabel(sum, isCur, _slotDvs[i]);
                }

                if (isCur && curBurn > 0.5)
                {
                    _fmt.FormatDurationCompact(curBurn);
                    _fmt.Commit(_slotSubs[i]);
                    _slotSubs[i].color = VectorResources.Ok;
                }
                else
                {
                    _slotSubs[i].text = string.Empty;
                }

                // Live 2px bottom fuel bar on CUR stage while burning
                bool showBar = isCur && hasBurnBar;
                _slotFuelBars[i].gameObject.SetActive(showBar);
                if (showBar)
                {
                    _slotFuelBars[i].ProgressStart = 0f;
                    _slotFuelBars[i].ProgressEnd = fuelFrac;
                    _slotFuelBars[i].ProgressColor = burnBarCol;
                    _slotFuelBars[i].SetVerticesDirty();
                }
            }

            // ---- Detail Wing Update ----
            if (Frame.IsWingOpen && (!_hasFmrs || _wingTab == 0))
            {
                bool focusIsCur = hasCurrent && focusStage == curStage;
                bool focusIsNext = focusStage == nextStage && !focusIsCur;
                double prvDv = GetStageDv(v, focusStage, focusIsCur, out double prvBurn, out double prvTwr);

                if (_prvStageLbl != null)
                {
                    _fmt.Clear();
                    _fmt.Append('S'); _fmt.AppendInt(focusStage);
                    if (focusIsNext) _fmt.Append(" · NEXT");
                    else if (focusIsCur) _fmt.Append(" · CUR");
                    else if (focusStage > curStage) _fmt.Append(" · DONE");
                    _fmt.Commit(_prvStageLbl);
                    _prvStageLbl.color = focusIsNext ? VectorResources.Amber : (focusIsCur ? VectorResources.Ok : VectorResources.Fg2);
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

                int partHash = ComputeStagePartHash(v, focusStage);
                if (forceParts || totalStages != _lastStageCount || focusStage != _lastDetailStage || partHash != _lastDetailPartHash)
                {
                    _lastStageCount = totalStages;
                    _lastDetailStage = focusStage;
                    _lastDetailPartHash = partHash;
                    RebuildDetailParts(v, focusStage);
                }
            }
        }

        private void RefreshCollapsedPill(
            Vessel v, int nextStage, int curStage, bool hasCurrent, int remainingStages,
            bool locked, bool hasBurnBar, float fuelFrac, Color burnBarCol)
        {
            // FMRS override on pill if user manually collapsed while FMRS has active boosters
            if (_hasFmrs && _fmrs.IsSwitchedToDropped)
            {
                _pillGlyph.Glyph = VectorGlyphType.Rocket;
                _pillGlyph.GlyphColor = VectorResources.Ok;
                _pillGlyph.SetVerticesDirty();
                _pillStageLbl.text = "FMRS";
                _pillStageLbl.color = VectorResources.Ok;
                _pillValLbl.text = "< MAIN";
                _pillValLbl.color = VectorResources.Ok;
                _pillFuelBar.gameObject.SetActive(false);
                return;
            }

            int showStage = nextStage >= 0 ? nextStage : (hasCurrent ? curStage : 0);
            StageSummary sum = showStage >= 0 && showStage < _summaries.Length ? _summaries[showStage] : default;

            if (locked)
            {
                _pillGlyph.Glyph = VectorGlyphType.LockClosed;
                _pillGlyph.GlyphColor = VectorResources.Danger;
                _pillStageLbl.text = "LCK";
                _pillStageLbl.color = VectorResources.Danger;
            }
            else if (remainingStages > 0)
            {
                _pillGlyph.Glyph = sum.PrimaryGlyph != VectorGlyphType.None ? sum.PrimaryGlyph : VectorGlyphType.StgPart;
                _pillGlyph.GlyphColor = sum.PrimaryGlyph != VectorGlyphType.None ? sum.PrimaryColor : VectorResources.Amber;
                _fmt.Clear(); _fmt.Append('S'); _fmt.AppendInt(showStage);
                _fmt.Commit(_pillStageLbl);
                _pillStageLbl.color = VectorResources.Amber;
            }
            else
            {
                _pillGlyph.Glyph = hasBurnBar ? VectorGlyphType.StgEngine : VectorGlyphType.StgPart;
                _pillGlyph.GlyphColor = hasBurnBar ? VectorResources.Ok : VectorResources.FgDim;
                _pillStageLbl.text = "S0";
                _pillStageLbl.color = hasBurnBar ? VectorResources.Ok : VectorResources.FgDim;
            }
            _pillGlyph.SetVerticesDirty();

            if (remainingStages > 0)
            {
                double dv = GetStageDv(v, showStage, false, out _, out _);
                if (dv > 0.5)
                {
                    _fmt.Clear(); _fmt.AppendFixed(dv, 0, true); _fmt.Append("m/s");
                    _fmt.Commit(_pillValLbl);
                    _pillValLbl.color = locked ? VectorResources.FgMuted : VectorResources.Fg;
                }
                else
                {
                    FormatStageActionLabel(sum, false, _pillValLbl);
                    _pillValLbl.color = locked ? VectorResources.FgMuted : VectorResources.Fg2;
                }
            }
            else
            {
                _pillValLbl.text = hasBurnBar ? "BURN" : "DONE";
                _pillValLbl.color = hasBurnBar ? VectorResources.Ok : VectorResources.FgDim;
            }

            _pillFuelBar.gameObject.SetActive(hasBurnBar);
            if (hasBurnBar)
            {
                _pillFuelBar.ProgressStart = 0f;
                _pillFuelBar.ProgressEnd = fuelFrac;
                _pillFuelBar.ProgressColor = burnBarCol;
                _pillFuelBar.SetVerticesDirty();
            }
        }

        private void RefreshCoreLockButton(bool locked)
        {
            _lockIcon.Glyph = locked ? VectorGlyphType.LockClosed : VectorGlyphType.LockOpen;
            _lockIcon.GlyphColor = locked ? VectorResources.Danger : VectorResources.FgMuted;
            _lockIcon.SetVerticesDirty();

            if (_lockLbl != null && _lockLbl.gameObject.activeSelf)
                _lockLbl.text = locked ? "LCK" : "LOCK";

            VectorResources.SetButtonStyle(_lockBtnBg, _lockLbl,
                locked ? VectorResources.DangerFill : VectorResources.Surface1,
                Color.clear,
                locked ? VectorResources.Danger : VectorResources.FgMuted);
        }

        private void RefreshManagerLockButton()
        {
            if (_mgrLockBg == null) return;
            bool locked = IsStagingLocked();
            _mgrLockIcon.Glyph = locked ? VectorGlyphType.LockClosed : VectorGlyphType.LockOpen;
            _mgrLockIcon.GlyphColor = locked ? VectorResources.Danger : VectorResources.FgMuted;
            _mgrLockIcon.SetVerticesDirty();
            _mgrLockLbl.text = locked ? "LOCKED" : "LOCK";
            VectorResources.SetButtonStyle(_mgrLockBg, _mgrLockLbl,
                locked ? VectorResources.DangerFill : VectorResources.Surface1,
                Color.clear,
                locked ? VectorResources.Danger : VectorResources.Fg2);
        }

        private void FormatStageActionLabel(in StageSummary sum, bool isCur, TextMeshProUGUI target)
        {
            if (isCur && sum.HasActivePart) { target.text = "ACTIVE"; return; }
            if (sum.ChtCount > 0)
            {
                _fmt.Clear(); _fmt.Append("CHT"); if (sum.ChtCount > 1) { _fmt.Append(" ×"); _fmt.AppendInt(sum.ChtCount); }
                _fmt.Commit(target); return;
            }
            if (sum.ClmCount > 0)
            {
                _fmt.Clear(); _fmt.Append("CLAMP"); if (sum.ClmCount > 1) { _fmt.Append(" ×"); _fmt.AppendInt(sum.ClmCount); }
                _fmt.Commit(target); return;
            }
            if (sum.DecCount > 0)
            {
                _fmt.Clear(); _fmt.Append("DEC"); if (sum.DecCount > 1) { _fmt.Append(" ×"); _fmt.AppendInt(sum.DecCount); }
                _fmt.Commit(target); return;
            }
            if (sum.SepCount > 0)
            {
                _fmt.Clear(); _fmt.Append("FAIRING");
                _fmt.Commit(target); return;
            }
            if (sum.EngCount > 0) { target.text = "IGNITE"; return; }
            target.text = sum.TotalCount == 0 ? "EMPTY" : "STAGE";
        }

        private static int ComputeStagePartHash(Vessel v, int stageNum)
        {
            if (v?.Parts == null) return 0;
            int hash = 17;
            int n = v.Parts.Count;
            for (int i = 0; i < n; i++)
            {
                Part p = v.Parts[i];
                if (p == null || !p.hasStagingIcon || p.inverseStage != stageNum) continue;
                hash = hash * 31 + (int)p.flightID;
                hash = hash * 31 + (int)p.State;
            }
            return hash;
        }

        // ==================== FMRS Wing Update ====================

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

            if (switched)
            {
                _fmrsFootLbl.text = "< MN";
                VectorResources.SetButtonStyle(_fmrsFootBg, _fmrsFootLbl, VectorResources.OkFill, Color.clear, VectorResources.Ok);
            }
            else if (!armed)
            {
                _fmrsFootLbl.text = "FMRS";
                VectorResources.SetButtonStyle(_fmrsFootBg, _fmrsFootLbl, VectorResources.Surface1, Color.clear, VectorResources.FgMuted);
            }
            else if (flyingCount > 0)
            {
                _fmrsFootLbl.text = $"F {flyingCount}";
                VectorResources.SetButtonStyle(_fmrsFootBg, _fmrsFootLbl, VectorResources.AmberFill, Color.clear, VectorResources.Amber);
            }
            else
            {
                _fmrsFootLbl.text = "ARM";
                VectorResources.SetButtonStyle(_fmrsFootBg, _fmrsFootLbl, VectorResources.OkFill, Color.clear, VectorResources.Ok);
            }

            if (!Frame.IsWingOpen) return;

            _wTabFmrsLbl.text = _fmrsDropped.Count > 0 ? $"FMRS {_fmrsDropped.Count}" : "FMRS";
            if (_wingTab != 1) return;

            _fmrsArmLbl.text = armed ? "ARMED" : "DISARM";
            VectorResources.SetButtonStyle(_fmrsArmBg, _fmrsArmLbl,
                armed ? VectorResources.OkFill : VectorResources.Surface1,
                Color.clear,
                armed ? VectorResources.Ok : VectorResources.FgMuted);

            double met = _fmrs.MissionElapsedSeconds;
            int mins = (int)(met / 60.0);
            int secs = (int)(met % 60.0);
            _fmrsMetLbl.text = $"T+{mins:00}:{secs:00}";

            _fmrsBranchLbl.text = switched ? "DROPPED" : "MAIN";
            VectorResources.SetButtonStyle(_fmrsBranchBg, _fmrsBranchLbl,
                switched ? VectorResources.AmberFill : VectorResources.WellBg,
                Color.clear,
                switched ? VectorResources.Amber : VectorResources.Fg2);

            VectorResources.SetButtonStyle(_wGearBg, null,
                _fmrsShowSettings ? VectorResources.AccentFill : VectorResources.WellBg,
                Color.clear, Color.clear);
            _wGearIcon.GlyphColor = _fmrsShowSettings ? VectorResources.Accent : VectorResources.FgMuted;
            _wGearIcon.SetVerticesDirty();

            _fmrsJumpMainBg.gameObject.SetActive(switched);
            if (switched)
            {
                VectorResources.SetTopLeft(_fmrsRevBg.rectTransform, 130f, 4f, _wingWidth - 136f, 19f);
                _fmrsRevLbl.text = _fmrsRevertConfirm ? "CONFIRM?" : "REVERT";
            }
            else
            {
                VectorResources.SetTopLeft(_fmrsRevBg.rectTransform, 6f, 4f, _wingWidth - 12f, 19f);
                _fmrsRevLbl.text = _fmrsRevertConfirm ? "CONFIRM REVERT?" : "REVERT LAUNCH";
            }
            VectorResources.SetButtonStyle(_fmrsRevBg, _fmrsRevLbl,
                _fmrsRevertConfirm ? VectorResources.DangerFill : VectorResources.WellBg,
                Color.clear,
                _fmrsRevertConfirm ? VectorResources.Danger : VectorResources.Fg2);

            _fmrsSetGo.SetActive(_fmrsShowSettings);
            _fmrsListHostGo.SetActive(!_fmrsShowSettings);

            if (_fmrsShowSettings)
            {
                bool[] vals = { _fmrs.Messages, _fmrs.AutoCutOff, _fmrs.AutoRecover, _fmrs.ThrottleLog };
                for (int i = 0; i < 4; i++)
                {
                    VectorResources.SetButtonStyle(_fmrsSetBgs[i], _fmrsSetLbls[i],
                        vals[i] ? VectorResources.OkFill : VectorResources.Surface1,
                        Color.clear,
                        vals[i] ? VectorResources.Ok : VectorResources.FgMuted);
                }
                float delay = _fmrs.StageDelay;
                _fmrsDelaySlider.SetValueWithoutNotify(Mathf.Clamp(delay, 0.2f, 5.0f));
                _fmrsDelayLbl.text = $"{delay:0.0}s";
                _fmrsCloseLbl.text = _fmrsCloseConfirm ? "CONFIRM CLOSE?" : "CLOSE FMRS SESSION";
                return;
            }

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
                ele.preferredHeight = 44f;
                var elbl = VectorResources.CreateText("EL", emptyGo.transform,
                    armed ? "ARMED · WAITING FOR SEP" : "FMRS DISARMED",
                    7.6f, VectorResources.FgMuted, TextAlignmentOptions.Center, FontStyles.Bold);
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
                Color cardFill = item.IsActiveVessel ? VectorResources.AccentFill : VectorResources.WellBg;

                var card = VectorResources.CreatePanel("Drop_" + i, _fmrsListContent, cardFill, Color.clear, 0f, true);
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
                VectorResources.SetTopLeft(nameLbl.rectTransform, 5f, 0f, 118f, 24f);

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

                var stBg = VectorResources.CreatePanel("St", card.transform, stFill, Color.clear, 0f);
                VectorResources.SetTopLeft(stBg.rectTransform, 126f, 4f, 46f, 16f);
                var stLbl = VectorResources.CreateText("SL", stBg.transform, stTxt, 6.8f, stCol, TextAlignmentOptions.Center, FontStyles.Bold);
                VectorResources.Stretch(stLbl.rectTransform);

                VectorResources.CreateButton("Del", card.transform, "×", 9.5f, () =>
                {
                    _fmrs.DeleteDroppedStage(vid);
                    RefreshFmrs(true);
                }, out var xBg, out var xLbl);
                VectorResources.SetButtonStyle(xBg, xLbl, Color.clear, Color.clear, VectorResources.FgMuted);
                VectorResources.SetTopLeft(xBg.rectTransform, 176f, 4f, 18f, 16f);
            }
        }

        // ==================== Symmetry-Grouped Detail Wing & Staging Manager ====================

        private void GroupStageParts(Vessel v, int stageNum, List<PartGroup> output, bool mergeIdentical)
        {
            output.Clear();
            _seenFlightIds.Clear();
            if (v?.Parts == null) return;

            int n = v.Parts.Count;
            for (int i = 0; i < n; i++)
            {
                Part p = v.Parts[i];
                if (p == null || !p.hasStagingIcon || p.inverseStage != stageNum) continue;
                if (!_seenFlightIds.Add(p.flightID)) continue;

                ClassifyPart(p, out string tag, out VectorGlyphType glyph, out Color col);
                string title = p.partInfo != null ? p.partInfo.title : p.name;

                PartGroup grp = null;
                if (mergeIdentical)
                {
                    string partKey = p.partInfo != null ? p.partInfo.name : p.name;
                    for (int g = 0; g < output.Count; g++)
                    {
                        Part rep = output[g].Representative;
                        string repKey = rep.partInfo != null ? rep.partInfo.name : rep.name;
                        if (string.Equals(repKey, partKey, StringComparison.Ordinal))
                        {
                            grp = output[g];
                            break;
                        }
                    }
                }

                if (grp == null)
                {
                    grp = new PartGroup
                    {
                        Representative = p,
                        Title = title,
                        Tag = tag,
                        Glyph = glyph,
                        Color = col
                    };
                    output.Add(grp);
                }

                grp.Parts.Add(p);
                if (p.State == PartStates.ACTIVE) grp.AnyActive = true;

                // Collect symmetry counterparts residing in the exact same stage
                var syms = p.symmetryCounterparts;
                if (syms != null && syms.Count > 0)
                {
                    for (int k = 0; k < syms.Count; k++)
                    {
                        Part sp = syms[k];
                        if (sp == null || !sp.hasStagingIcon || sp.inverseStage != stageNum) continue;
                        if (_seenFlightIds.Add(sp.flightID))
                        {
                            grp.Parts.Add(sp);
                            if (sp.State == PartStates.ACTIVE) grp.AnyActive = true;
                        }
                    }
                }
            }
        }

        private void RebuildDetailParts(Vessel v, int stageNum)
        {
            ClearPartHighlights();
            for (int i = _prvPartsContent.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(_prvPartsContent.GetChild(i).gameObject);

            if (v?.Parts == null) return;
            GroupStageParts(v, stageNum, _groupScratch, mergeIdentical: true);

            if (_groupScratch.Count == 0)
            {
                var emptyRow = VectorResources.CreatePanel("EmptyDet", _prvPartsContent, VectorResources.WellBg, Color.clear, 0f);
                var ele = emptyRow.gameObject.AddComponent<LayoutElement>();
                ele.preferredHeight = 24f;
                var elbl = VectorResources.CreateText("EL", emptyRow.transform, "NO PARTS IN STAGE", 7.4f, VectorResources.FgDim, TextAlignmentOptions.Center, FontStyles.Bold);
                VectorResources.Stretch(elbl.rectTransform);
                return;
            }

            float rowW = _wingWidth - 18f;
            for (int i = 0; i < _groupScratch.Count; i++)
            {
                PartGroup grp = _groupScratch[i];
                var partsCopy = new List<Part>(grp.Parts);

                var row = VectorResources.CreatePanel("Pt_" + i, _prvPartsContent, VectorResources.WellBg, Color.clear, 0f, true);
                VectorResources.AttachHoverHighlight(row);
                var le = row.gameObject.AddComponent<LayoutElement>();
                le.preferredHeight = 21f;

                var pHover = row.gameObject.AddComponent<PartListHoverProxy>();
                pHover.Owner = this;
                pHover.Parts = partsCopy;
                pHover.HighlightColor = grp.Color;

                var ico = VectorResources.CreatePanel("Ico", row.transform, Color.clear, Color.clear, 0f, false);
                ico.Glyph = grp.Glyph;
                ico.GlyphColor = grp.Color;
                VectorResources.SetTopLeft(ico.rectTransform, 4f, 4f, 13f, 13f);

                bool hasCount = grp.Parts.Count > 1;
                float rightPad = hasCount ? 28f : 6f;

                var txt = VectorResources.CreateText("T", row.transform, grp.Title, 7.6f,
                    grp.AnyActive ? VectorResources.Fg : VectorResources.Fg2, TextAlignmentOptions.Left, FontStyles.Normal, true);
                VectorResources.Stretch(txt.rectTransform, 21f, 0f, rightPad, 0f);

                if (hasCount)
                {
                    var cnt = VectorResources.CreateText("Cnt", row.transform, $"×{grp.Parts.Count}", 7.2f, grp.Color, TextAlignmentOptions.Right, FontStyles.Bold);
                    VectorResources.SetTopLeft(cnt.rectTransform, rowW - 26f, 0f, 22f, 21f);
                }
            }
        }

        private void RebuildManagerList()
        {
            ClearPartHighlights();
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
            int nextStage = curStage > 0 ? Math.Min(curStage - 1, total - 1) : -1;

            for (int s = 0; s < total; s++)
            {
                int stageIdx = s;
                bool isCur = hasCurrent && s == curStage;
                bool isNext = s == nextStage && !isCur;
                bool isDone = s > curStage;

                GroupStageParts(v, s, _groupScratch, mergeIdentical: false);
                var stageGroups = new List<PartGroup>(_groupScratch);

                int rows = Math.Max(1, (stageGroups.Count + 1) / 2);
                float wellH = rows * 24f + 10f;
                float cardH = 24f + wellH;

                Color borderCol = Color.clear;
                Color hdrBgCol = isNext ? new Color(0.135f, 0.102f, 0.058f, 1f)
                    : (isCur ? new Color(0.058f, 0.135f, 0.088f, 1f) : VectorResources.Surface1);
                Color hdrTextCol = isNext ? VectorResources.Amber : (isCur ? VectorResources.Ok : (isDone ? VectorResources.FgDim : VectorResources.Fg));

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

                // TOP HEADER BAR (sole drag handle for reordering entire stage + hover highlights all stage parts in 3D)
                var hdr = VectorResources.CreatePanel("Hdr", card.transform, hdrBgCol, Color.clear, 0f, true);
                VectorResources.SetTopLeft(hdr.rectTransform, 0f, 0f, 442f, 24f);

                var hdrHover = hdr.gameObject.AddComponent<StageHoverProxy>();
                hdrHover.Owner = this;
                hdrHover.GetStageIndex = () => stageIdx;

                if (!isDone)
                {
                    var grip = VectorResources.CreatePanel("Grip", hdr.transform, Color.clear, Color.clear, 0f, false);
                    grip.Glyph = VectorGlyphType.DragGrip;
                    grip.GlyphColor = new Color(hdrTextCol.r, hdrTextCol.g, hdrTextCol.b, 0.65f);
                    VectorResources.SetTopLeft(grip.rectTransform, 6f, 4f, 12f, 16f);
                }

                double dv = GetStageDv(v, s, isCur, out _, out _);
                string dvTxt = dv > 0.5 ? $"{dv:0} m/s" : (isCur ? "ACTIVE" : "NO dV");
                string statusTxt = isNext ? "NEXT" : (isCur ? "CUR" : (isDone ? "DONE" : "UP"));

                var lbl = VectorResources.CreateText("L", hdr.transform, $"S{s}  ·  {statusTxt}  ·  {dvTxt}", 8.2f,
                    hdrTextCol, TextAlignmentOptions.Left, FontStyles.Bold);
                VectorResources.SetTopLeft(lbl.rectTransform, isDone ? 10f : 22f, 1f, 316f, 21f);

                if (!isDone)
                {
                    var hdrDrag = hdr.gameObject.AddComponent<StageHeaderDragProxy>();
                    hdrDrag.Owner = this;
                    hdrDrag.StageIdx = stageIdx;
                    hdrDrag.Label = $"S{s} · {statusTxt}";

                    // Insert empty stage directly above this stage
                    VectorResources.CreateButton("Ins", hdr.transform, "+", 9.5f, () => InsertStageAt(stageIdx), out var insBg, out var insLbl);
                    VectorResources.SetButtonStyle(insBg, insLbl, Color.clear, Color.clear, VectorResources.FgMuted);
                    VectorResources.SetTopLeft(insBg.rectTransform, 354f, 3f, 18f, 17f);

                    if (s > 0)
                    {
                        VectorResources.CreateButton("Up", hdr.transform, "", 8f, () => MoveEntireStage(stageIdx, stageIdx - 1), out var uBg, out _);
                        VectorResources.SetButtonStyle(uBg, null, Color.clear, Color.clear, Color.clear);
                        VectorResources.SetTopLeft(uBg.rectTransform, 376f, 3f, 18f, 17f);
                        var uIco = VectorResources.CreatePanel("UI", uBg.transform, Color.clear, Color.clear, 0f, false);
                        uIco.Glyph = VectorGlyphType.ChevronUp;
                        uIco.GlyphColor = VectorResources.Fg2;
                        VectorResources.Stretch(uIco.rectTransform, 3f, 3f, 3f, 3f);
                    }
                    if (s < Math.Min(total - 1, curStage))
                    {
                        VectorResources.CreateButton("Dn", hdr.transform, "", 8f, () => MoveEntireStage(stageIdx, stageIdx + 1), out var dBg, out _);
                        VectorResources.SetButtonStyle(dBg, null, Color.clear, Color.clear, Color.clear);
                        VectorResources.SetTopLeft(dBg.rectTransform, 396f, 3f, 18f, 17f);
                        var dIco = VectorResources.CreatePanel("DI", dBg.transform, Color.clear, Color.clear, 0f, false);
                        dIco.Glyph = VectorGlyphType.ChevronDown;
                        dIco.GlyphColor = VectorResources.Fg2;
                        VectorResources.Stretch(dIco.rectTransform, 3f, 3f, 3f, 3f);
                    }
                    if (stageGroups.Count == 0 && total > 1)
                    {
                        VectorResources.CreateButton("Del", hdr.transform, "×", 9.5f, () => DeleteEmptyStageIndex(stageIdx), out var xBg, out var xLbl);
                        VectorResources.SetButtonStyle(xBg, xLbl, Color.clear, Color.clear, VectorResources.Danger);
                        VectorResources.SetTopLeft(xBg.rectTransform, 417f, 3f, 18f, 17f);
                    }
                }

                // BOTTOM WELL: Symmetry-Grouped Draggable Part Chips (2-column grid)
                if (stageGroups.Count == 0)
                {
                    var emptyLbl = VectorResources.CreateText("Empty", card.transform, "Drop part here", 7.8f, VectorResources.FgDim, TextAlignmentOptions.Center);
                    VectorResources.SetTopLeft(emptyLbl.rectTransform, 6f, 26f, 430f, wellH - 4f);
                }
                else
                {
                    for (int idx = 0; idx < stageGroups.Count; idx++)
                    {
                        PartGroup grp = stageGroups[idx];
                        var grpParts = new List<Part>(grp.Parts);
                        int r = idx / 2;
                        int c = idx % 2;

                        var chip = VectorResources.CreatePanel("Chip_" + grp.Representative.flightID, card.transform, VectorResources.Surface1, Color.clear, 1f, true);
                        VectorResources.AttachHoverHighlight(chip);
                        VectorResources.SetTopLeft(chip.rectTransform, 6f + c * 216f, 28f + r * 24f, 211f, 21f);

                        var chipPartHover = chip.gameObject.AddComponent<PartListHoverProxy>();
                        chipPartHover.Owner = this;
                        chipPartHover.Parts = grpParts;
                        chipPartHover.HighlightColor = grp.Color;

                        // Pure-vector part icon badge
                        var badge = VectorResources.CreatePanel("B", chip.transform, new Color(grp.Color.r, grp.Color.g, grp.Color.b, 0.16f), Color.clear, 0f, false);
                        VectorResources.SetTopLeft(badge.rectTransform, 3f, 3f, 18f, 15f);
                        badge.Glyph = grp.Glyph;
                        badge.GlyphColor = grp.Color;

                        bool hasMulti = grpParts.Count > 1;
                        float titleWidth = hasMulti ? 156f : 180f;

                        var pLbl = VectorResources.CreateText("PT", chip.transform, grp.Title, 7.6f,
                            isDone ? VectorResources.FgDim : (grp.AnyActive ? VectorResources.Ok : VectorResources.Fg),
                            TextAlignmentOptions.Left, FontStyles.Normal, true);
                        VectorResources.SetTopLeft(pLbl.rectTransform, 25f, 1f, titleWidth, 19f);

                        if (hasMulti)
                        {
                            var cntBg = VectorResources.CreatePanel("CntBg", chip.transform, new Color(grp.Color.r, grp.Color.g, grp.Color.b, 0.18f), Color.clear, 0f, false);
                            VectorResources.SetTopLeft(cntBg.rectTransform, 183f, 3f, 24f, 15f);
                            var cntLbl = VectorResources.CreateText("CntL", cntBg.transform, $"×{grpParts.Count}", 6.8f, grp.Color, TextAlignmentOptions.Center, FontStyles.Bold);
                            VectorResources.Stretch(cntLbl.rectTransform);
                        }

                        if (!isDone)
                        {
                            var chipDrag = chip.gameObject.AddComponent<PartChipDragProxy>();
                            chipDrag.Owner = this;
                            chipDrag.Parts = grpParts;
                            chipDrag.SourceStage = stageIdx;
                            chipDrag.Tag = grp.Tag;
                            chipDrag.Title = grp.Title;
                            chipDrag.ChipGraphic = chip;
                        }
                    }
                }
            }

            RefreshManagerLockButton();
        }

        // ==================== Live Drag & Drop Handlers (Symmetry-Aware) ====================

        internal void BeginPartDrag(List<Part> parts, string tag, string title, bool splitSingle, Vector2 screenPos)
        {
            ClearPartHighlights();
            string label;
            if (splitSingle && parts.Count > 1)
                label = $"[{tag} SPLIT 1/{parts.Count}]  {title}";
            else if (parts.Count > 1)
                label = $"[{tag} ×{parts.Count}]  {title}";
            else
                label = $"[{tag}]  {title}";
            SpawnDragGhost(label, screenPos);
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

        internal void EndPartDrag(List<Part> parts, int srcStage, bool splitSingle, Vector2 screenPos)
        {
            DestroyDragGhost();
            int hovered = FindHoveredCardIndex(screenPos);
            ResetCardHighlights();

            if (parts != null && parts.Count > 0 && hovered >= 0 && hovered < _mgrCards.Count)
            {
                var dst = _mgrCards[hovered];
                if (!dst.IsDone && dst.StageIdx != srcStage)
                {
                    MovePartsToStage(parts, dst.StageIdx, splitSingle);
                }
            }
        }

        internal void BeginStageDrag(string label, Vector2 screenPos)
        {
            ClearPartHighlights();
            SpawnDragGhost(label, screenPos);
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
                RectTransformUtility.ScreenPointToLocalPointInRectangle(_mgrPopup.BodyRect, new Vector2(screenPos.x, worldY), null, out Vector2 localPt);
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

        private void InsertStageAt(int index)
        {
            if (StageManager.Instance != null)
            {
                int safeIdx = Mathf.Clamp(index, 0, Math.Max(0, StageManager.StageCount));
                StageManager.Instance.AddStageAt(safeIdx);
                CommitKspStagingChange(FlightGlobals.ActiveVessel);
            }
            RebuildManagerList();
            RefreshNow(FlightGlobals.ActiveVessel, true);
        }

        private void MovePartsToStage(List<Part> parts, int targetStage, bool splitSingle)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null || parts == null || parts.Count == 0) return;
            int count = splitSingle ? 1 : parts.Count;
            for (int i = 0; i < count; i++)
            {
                Part p = parts[i];
                if (p != null) p.inverseStage = targetStage;
            }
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
                _lastDetailPartHash = -1;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] Staging commit warning: " + ex.Message);
            }
        }

        // ==================== 3D Vessel Part Highlighting ====================

        internal void HighlightStageParts(int stageNum)
        {
            ClearPartHighlights();
            if (stageNum < 0 || MapView.MapIsEnabled) return;
            Vessel v = FlightGlobals.ActiveVessel;
            if (v?.Parts == null) return;

            Color col = stageNum == v.currentStage ? VectorResources.Ok : VectorResources.Amber;
            int n = v.Parts.Count;
            for (int i = 0; i < n; i++)
            {
                Part p = v.Parts[i];
                if (p == null || !p.hasStagingIcon || p.inverseStage != stageNum || p.State == PartStates.DEAD) continue;
                ApplyPartHighlight(p, col);
            }
        }

        internal void HighlightPartList(List<Part> parts, Color col)
        {
            ClearPartHighlights();
            if (parts == null || MapView.MapIsEnabled) return;
            for (int i = 0; i < parts.Count; i++)
            {
                Part p = parts[i];
                if (p == null || p.State == PartStates.DEAD) continue;
                ApplyPartHighlight(p, col);
            }
        }

        private void ApplyPartHighlight(Part p, Color col)
        {
            if (p == null || p.gameObject == null) return;
            try
            {
                p.SetHighlightType(Part.HighlightType.AlwaysOn);
                p.SetHighlightColor(col);
                p.SetHighlight(true, false);
                _highlightedParts.Add(p);
            }
            catch { }
        }

        internal void ClearPartHighlights()
        {
            if (_highlightedParts.Count == 0) return;
            for (int i = 0; i < _highlightedParts.Count; i++)
            {
                Part p = _highlightedParts[i];
                if (p == null || p.gameObject == null) continue;
                try
                {
                    p.SetHighlightDefault();
                    p.SetHighlight(false, false);
                }
                catch { }
            }
            _highlightedParts.Clear();
        }

        // ==================== Helpers & Drag/Hover Proxies ====================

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
                new Color(0.055f, 0.082f, 0.125f, 0.96f), VectorResources.Accent, 1f, false);
            _dragGhost = bg.gameObject;
            _dragGhostRt = bg.rectTransform;
            _dragGhostRt.anchorMin = new Vector2(0f, 0f);
            _dragGhostRt.anchorMax = new Vector2(0f, 0f);
            _dragGhostRt.pivot = new Vector2(0.5f, 0.5f);
            _dragGhostRt.sizeDelta = new Vector2(236f, 22f);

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

        private enum PartKind
        {
            Part = 0,
            Engine = 1,
            Decoupler = 2,
            Parachute = 3,
            Fairing = 4,
            Clamp = 5
        }

        private static void ClassifyPartKind(Part p, out PartKind kind)
        {
            if (p.FindModuleImplementing<ModuleEngines>() != null) { kind = PartKind.Engine; return; }
            if (p.FindModuleImplementing<ModuleDecouple>() != null || p.FindModuleImplementing<ModuleAnchoredDecoupler>() != null) { kind = PartKind.Decoupler; return; }
            if (p.FindModuleImplementing<ModuleParachute>() != null) { kind = PartKind.Parachute; return; }
            if (p.FindModuleImplementing<LaunchClamp>() != null) { kind = PartKind.Clamp; return; }
            if (p.FindModuleImplementing<ModuleProceduralFairing>() != null || p.FindModuleImplementing<ModuleJettison>() != null) { kind = PartKind.Fairing; return; }
            kind = PartKind.Part;
        }

        private static void ClassifyPart(Part p, out string tag, out VectorGlyphType glyph, out Color col)
        {
            ClassifyPartKind(p, out PartKind kind);
            switch (kind)
            {
                case PartKind.Engine:    tag = "ENG"; glyph = VectorGlyphType.StgEngine;    col = VectorResources.Amber;  return;
                case PartKind.Decoupler: tag = "DEC"; glyph = VectorGlyphType.StgDecoupler; col = VectorResources.Accent; return;
                case PartKind.Parachute: tag = "CHT"; glyph = VectorGlyphType.StgParachute; col = VectorResources.Ok;     return;
                case PartKind.Clamp:     tag = "CLM"; glyph = VectorGlyphType.StgClamp;     col = VectorResources.Danger; return;
                case PartKind.Fairing:   tag = "SEP"; glyph = VectorGlyphType.StgFairing;   col = VectorResources.Normal; return;
                default:                 tag = "PRT"; glyph = VectorGlyphType.StgPart;      col = VectorResources.Fg2;    return;
            }
        }

        private sealed class HighlightCleanupGuard : MonoBehaviour
        {
            public StagingWidget Owner;
            private void OnDisable() => Owner?.ClearPartHighlights();
            private void OnDestroy() => Owner?.ClearPartHighlights();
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

        private sealed class StageHoverProxy : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
        {
            public StagingWidget Owner;
            public Func<int> GetStageIndex;

            public void OnPointerEnter(PointerEventData eventData)
            {
                if (Owner == null || GetStageIndex == null) return;
                Owner.HighlightStageParts(GetStageIndex());
            }

            public void OnPointerExit(PointerEventData eventData) => Owner?.ClearPartHighlights();
            private void OnDisable() => Owner?.ClearPartHighlights();
        }

        private sealed class PartListHoverProxy : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
        {
            public StagingWidget Owner;
            public List<Part> Parts;
            public Color HighlightColor;

            public void OnPointerEnter(PointerEventData eventData) => Owner?.HighlightPartList(Parts, HighlightColor);
            public void OnPointerExit(PointerEventData eventData) => Owner?.ClearPartHighlights();
            private void OnDisable() => Owner?.ClearPartHighlights();
        }

        private sealed class PartChipDragProxy : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
        {
            public StagingWidget Owner;
            public List<Part> Parts;
            public int SourceStage;
            public string Tag;
            public string Title;
            public VectorRectGraphic ChipGraphic;
            private bool _splitSingle;

            public void OnBeginDrag(PointerEventData eventData)
            {
                _splitSingle = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                if (ChipGraphic != null)
                {
                    ChipGraphic.BorderColor = VectorResources.Accent;
                    ChipGraphic.FillColor = new Color(0.220f, 0.741f, 0.973f, 0.14f);
                    ChipGraphic.SetVerticesDirty();
                }
                Owner.BeginPartDrag(Parts, Tag, Title, _splitSingle, eventData.position);
            }

            public void OnDrag(PointerEventData eventData) => Owner.UpdatePartDrag(eventData.position);

            public void OnEndDrag(PointerEventData eventData)
            {
                if (ChipGraphic != null)
                {
                    ChipGraphic.BorderColor = Color.clear;
                    ChipGraphic.FillColor = VectorResources.Surface1;
                    ChipGraphic.SetVerticesDirty();
                }
                Owner.EndPartDrag(Parts, SourceStage, _splitSingle, eventData.position);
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
