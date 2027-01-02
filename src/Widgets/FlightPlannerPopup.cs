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
    /// Full Native 4-Tab Flight & Transfer Window Planner Popup (436x336 fixed-height, header-draggable):
    /// - TAB 0 ORBIT:    All 10 MechJeb2 Orbit Shaping operations + dynamic 14-mode TimeSelector + Node Chaining.
    /// - TAB 1 TARGET:   All 5 MechJeb2 Target/Rendezvous operations (Hohmann 2-impuls, Plane, Match V, Fine Tune, Lambert).
    /// - TAB 2 TRANSFER: Seamless Hybrid TWP Porkchop (Flight + Tracking Station + 3D Map Overlays + Stock Alarm +
    ///                   1-click -> LAUNCH LAN + 1-click -> PLOT NODE via MechJeb2) + MJ2 Orbit Xfer + Moon Return.
    /// - TAB 3 EXEC:     Full Core.Node Executor (Autowarp, RCS Only, Kill Roll, Lead Time, Exec Next/All, Abort),
    ///                   Conic Relativity Mode (0..4), and Multi-Node Queue.
    /// Zero per-frame GC when closed or steady-state; Porkchop solvers run strictly on background threads.
    /// </summary>
    public sealed class FlightPlannerPopup
    {
        private readonly MechJebManeuverBridge _mnv;
        private readonly TwpBridge _twp;
        private readonly MoarConicsBridge _mc;
        private readonly PopupFrame _popup;
        private readonly bool _isTrackingStation;

        private Action<double, double> _onSendToLaunch;
        private Action<int> _onSelectTuneNode;
        private Action _onOpenReentryPlan;

        public bool IsOpen => _popup.IsOpen;

        // Header Tabs (0=ORBIT, 1=TARGET, 2=TRANSFER, 3=EXEC)
        private readonly VectorRectGraphic[] _tabBgs = new VectorRectGraphic[4];
        private readonly TextMeshProUGUI[] _tabLbls = new TextMeshProUGUI[4];
        private readonly GameObject[] _tabPanes = new GameObject[4];
        private TargetRoutePane _targetRoutePane;
        private ExecBurnPane _execBurnPane;
        private GameObject _tgtClassicHostGo;
        private GameObject _execQueueHostGo;
        private GameObject _execBurnHostGo;
        private readonly VectorRectGraphic[] _exSubBgs = new VectorRectGraphic[2];
        private readonly TextMeshProUGUI[] _exSubLbls = new TextMeshProUGUI[2];
        private VectorRectGraphic _exUndoBg, _exRedoBg;
        private TextMeshProUGUI _exUndoLbl, _exRedoLbl;
        private GameObject _trimIdleGo, _trimCommitGo;
        private VectorRectGraphic _ftRelayBg;
        private TextMeshProUGUI _ftRelayLbl;
        private int _relayTargetMode; // 0=none, 1=TargetRoute, 2=ExecBurn
        private int _activeTab;
        private int _execSubTab; // 0=QUEUE, 1=BURN
        private RectTransform _chainBarRt;
        private RectTransform _opParamWellRt;

        // Shared Chaining State (ORBIT + TARGET)
        private bool _appendAfterLast = true;
        private GameObject _chainBtnGroup;
        private VectorRectGraphic _chainAddBg, _chainRepBg;
        private TextMeshProUGUI _chainAddLbl, _chainRepLbl, _chainInfoLbl, _chainCountLbl;

        // TAB 0: ORBIT (10 ops)
        private static readonly MjOpKind[] OrbitOps =
        {
            MjOpKind.Circularize, MjOpKind.ChangeAp, MjOpKind.ChangePe, MjOpKind.ChangeBoth, MjOpKind.ChangeInc,
            MjOpKind.ChangeSma,   MjOpKind.ChangeEcc, MjOpKind.ChangeLan, MjOpKind.ChangeLon, MjOpKind.Resonant
        };
        private static readonly string[] OrbitOpLabels =
        {
            "CIRC", "CHG AP", "CHG PE", "AP + PE", "CHG INC",
            "CHG SMA", "CHG ECC", "CHG LAN", "SFC LON", "RESONANT"
        };
        private readonly VectorRectGraphic[] _orbOpBgs = new VectorRectGraphic[10];
        private readonly TextMeshProUGUI[] _orbOpLbls = new TextMeshProUGUI[10];
        private int _selOrbitIdx;

        // TAB 1: TARGET (5 ops)
        private static readonly MjOpKind[] TargetOps =
        {
            MjOpKind.Hohmann, MjOpKind.MatchPlanes, MjOpKind.MatchVelocity, MjOpKind.CourseCorrection, MjOpKind.LambertIntercept
        };
        private static readonly string[] TargetOpLabels = { "HOHMANN", "PLANE", "MATCH V", "FINE TUNE", "INTERCEPT" };
        private readonly VectorRectGraphic[] _tgtOpBgs = new VectorRectGraphic[5];
        private readonly TextMeshProUGUI[] _tgtOpLbls = new TextMeshProUGUI[5];
        private int _selTargetIdx;
        private TextMeshProUGUI _tgtNameLbl, _tgtStatsLbl;

        // Shared TimeSelector + Parameter Controls for ORBIT & TARGET
        private GameObject _tsHostGo, _tsValRowGo;
        private TextMeshProUGUI _tsValLbl;
        private TMP_InputField _tsValInp;
        private readonly VectorRectGraphic[] _tsBgs = new VectorRectGraphic[8];
        private readonly TextMeshProUGUI[] _tsLbls = new TextMeshProUGUI[8];
        private MjTimeRef[] _curAllowedTimeRefs = Array.Empty<MjTimeRef>();

        private GameObject _paramRowAGo, _paramRowBGo, _hohmannOptsGo;
        private TextMeshProUGUI _paramLblA, _paramLblB, _paramHintLbl;
        private TMP_InputField _paramInpA, _paramInpB;
        private VectorRectGraphic _hmCapBg, _hmPlanBg, _hmCopBg, _hmRdvBg;
        private TextMeshProUGUI _hmCapLbl, _hmPlanLbl, _hmCopLbl, _hmRdvLbl;

        private readonly MjOpParams _opParams = new MjOpParams();

        // TAB 2: TRANSFER (0 = WINDOW TWP, 1 = ORBIT XFER MJ, 2 = MOON RET)
        private int _xferMode;
        private readonly VectorRectGraphic[] _xfModeBgs = new VectorRectGraphic[3];
        private readonly TextMeshProUGUI[] _xfModeLbls = new TextMeshProUGUI[3];
        private readonly GameObject[] _xfPanes = new GameObject[3];

        // Pane 2A: TWP Window Porkchop
        private List<CelestialBody> _twpOrigins = new List<CelestialBody>();
        private List<CelestialBody> _twpDests = new List<CelestialBody>();
        private int _twpOriginIdx, _twpDestIdx;
        private TextMeshProUGUI _twpOriginLbl, _twpDestLbl;
        private TMP_InputField _twpParkAltInp, _twpParkIncInp, _twpArrAltInp;
        private TMP_InputField _twpDepMinInp, _twpDepMaxInp, _twpTrvMinInp, _twpTrvMaxInp;
        private VectorRectGraphic _twpCapBg;
        private TextMeshProUGUI _twpCapLbl;
        private bool _twpIncludeCap = true;

        private RawImage _twpPlotImg;
        private RectTransform _twpCrossH, _twpCrossV, _twpCrossDot;
        private GameObject _twpProgGo;
        private TextMeshProUGUI _twpProgLbl;
        private int _twpSelX, _twpSelY;
        private bool _twpAutoSelected;
        private TwpTransferSolution _twpSol;

        private TextMeshProUGUI _twpTotDvLbl, _twpSplitDvLbl, _twpDepLbl, _twpTrvLbl, _twpAngLbl, _twpLanLbl, _twpHintLbl;
        private VectorRectGraphic _ovPhsBg, _ovEjcBg, _ovOrbBg, _twpSendLaunchBg;
        private TextMeshProUGUI _ovPhsLbl, _ovEjcLbl, _ovOrbLbl, _twpSendLaunchLbl;

        // Pane 2B: MechJeb2 Orbit Transfer
        private int _mjXfSub; // 0=PORKCHOP, 1=MAX TIME, 2=CLASSIC
        private readonly VectorRectGraphic[] _mjXfSubBgs = new VectorRectGraphic[3];
        private readonly TextMeshProUGUI[] _mjXfSubLbls = new TextMeshProUGUI[3];
        private VectorRectGraphic _mjXfCapBg, _mjXfWaitBg;
        private TextMeshProUGUI _mjXfCapLbl, _mjXfWaitLbl, _mjXfTgtLbl, _mjXfDvLbl, _mjXfDepLbl, _mjXfTrvLbl, _mjXfProgLbl;
        private TMP_InputField _mjXfPeInp, _mjXfMaxDayInp;
        private GameObject _mjXfPlotBoxGo, _mjXfProgGo, _mjXfMaxDayRowGo, _mjXfClassicRowGo;
        private RawImage _mjXfPlotImg;
        private RectTransform _mjXfCrossH, _mjXfCrossV;
        private int _mjSelX, _mjSelY;
        private bool _mjAutoSelected;

        // Pane 2C: Moon Return
        private TextMeshProUGUI _moonRetInfoLbl, _moonRetWarnLbl;
        private TMP_InputField _moonRetPeInp;

        // TAB 3: EXEC
        private VectorRectGraphic _exWarpBg, _exRcsBg, _exRollBg;
        private TextMeshProUGUI _exWarpLbl, _exRcsLbl, _exRollLbl, _exConicNameLbl;
        private TMP_InputField _exLeadInp;
        private readonly VectorRectGraphic[] _conicBgs = new VectorRectGraphic[5];
        private readonly TextMeshProUGUI[] _conicLbls = new TextMeshProUGUI[5];
        private TextMeshProUGUI _exPatchValLbl;
        private VectorRectGraphic _exNextBg, _exAllBg, _exAbortBg;
        private TextMeshProUGUI _exNextLbl, _exAllLbl, _exAbortLbl;
        private RectTransform _queueContent;
        private int _lastQueueCount = -1;
        private readonly List<TextMeshProUGUI> _queueRowLbls = new List<TextMeshProUGUI>();

        // Footer
        private TextMeshProUGUI _statusLbl;
        private VectorRectGraphic _ftClearBg, _ftCreateBg, _ftExecBg;
        private TextMeshProUGUI _ftClearLbl, _ftCreateLbl, _ftExecLbl;

        private float _nextPoll;

        public FlightPlannerPopup(
            Transform canvasRoot,
            MechJebManeuverBridge mnv,
            TwpBridge twp,
            bool isTrackingStation,
            MoarConicsBridge mc = null,
            Transform embeddedHost = null,
            Action onRequestHostShow = null,
            Action onRequestHostHide = null)
        {
            _mnv = mnv;
            _twp = twp;
            _mc = mc;
            _isTrackingStation = isTrackingStation;

            if (embeddedHost != null)
            {
                _popup = PopupFrame.CreateEmbedded("FlightPlanner", embeddedHost, 436f, 312f, 0f, 28f);
                VectorResources.SetTopLeft(_popup.RootRect, 0f, 0f, 436f, 312f);
                _popup.OnRequestHostShow = onRequestHostShow;
                _popup.OnRequestHostHide = onRequestHostHide;
            }
            else
            {
                _popup = PopupFrame.Create("FlightPlanner", canvasRoot, 436f, 336f, 26f, 28f);
                _popup.OnClosed += OnHostHidden;
            }

            if (_popup.HeaderRect != null) BuildHeader();
            BuildFooter();
            BuildBody();

            _xferMode = (_twp != null && _twp.IsInstalled) ? 0 : 1;
            SwitchTab(_isTrackingStation ? 2 : 0);
        }

        public int ActivePlannerTab => _activeTab;

        public void SelectEmbeddedTab(int tab)
        {
            SwitchTab(tab);
            SyncSubPaneActivation();
            SyncLive(FlightGlobals.ActiveVessel, forceRebuild: true);
        }

        public void SelectTargetSubMode(int mode)
        {
            SwitchTab(1);
            _targetRoutePane?.SelectMode(mode);
            RefreshFooterButtons();
            SyncSubPaneActivation();
            SyncLive(FlightGlobals.ActiveVessel, forceRebuild: true);
        }

        public void SelectExecSubTab(int subTab)
        {
            SwitchTab(3);
            SwitchExecSubTab(subTab);
            SyncLive(FlightGlobals.ActiveVessel, forceRebuild: true);
        }

        public void OnHostHidden()
        {
            _targetRoutePane?.SetTabActive(false);
            _execBurnPane?.SetTabActive(false);
            _mc?.CancelPreview();
        }

        public void BindIntegrations(Action<double, double> onSendToLaunch, Action<int> onSelectTuneNode, Action onOpenReentryPlan = null)
        {
            _onSendToLaunch = onSendToLaunch;
            _onSelectTuneNode = onSelectTuneNode;
            _onOpenReentryPlan = onOpenReentryPlan;
            if (_hdrEntryBg != null)
                _hdrEntryBg.gameObject.SetActive(!_isTrackingStation && _onOpenReentryPlan != null);
        }

        private VectorRectGraphic _hdrEntryBg;
        private TextMeshProUGUI _hdrEntryLbl;

        public void Open(int? forceTab = null)
        {
            if (forceTab.HasValue) SwitchTab(forceTab.Value);
            else if (_isTrackingStation) SwitchTab(2);
            _popup.Show();
            SyncSubPaneActivation();
            SyncLive(FlightGlobals.ActiveVessel, forceRebuild: true);
        }

        public void Toggle(int? forceTab = null)
        {
            if (_popup.IsOpen && (!forceTab.HasValue || _activeTab == forceTab.Value))
                _popup.Hide();
            else
                Open(forceTab);
        }

        public void UpdateFrame(Vessel v)
        {
            if (!_popup.IsOpen) return;
            _targetRoutePane?.UpdateEveryFrame();
            if (Time.unscaledTime < _nextPoll) return;
            _nextPoll = Time.unscaledTime + 0.15f;
            SyncLive(v, forceRebuild: false);
        }

        private void SyncSubPaneActivation()
        {
            bool open = _popup.IsOpen;
            _targetRoutePane?.SetTabActive(open && _activeTab == 1);
            _execBurnPane?.SetTabActive(open && _activeTab == 3 && _execSubTab == 1);
        }

        // =========================================================================
        // UI CONSTRUCTION
        // =========================================================================
        private void BuildHeader()
        {
            Transform h = _popup.HeaderRect;
            var title = VectorResources.CreateText("Title", h, "PLANNER", 8.8f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(title.rectTransform, 8f, 6f, 54f, 14f);

            string[] tabs = { "ORBIT", "TARGET", "TRANSFER", "EXEC" };
            float[] widths = { 62f, 68f, 80f, 60f };
            float x = 66f;
            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                VectorResources.CreateButton("PTab_" + tabs[i], h, tabs[i], 7.8f, () => SwitchTab(idx), out _tabBgs[i], out _tabLbls[i]);
                VectorResources.SetTopLeft(_tabBgs[i].rectTransform, x, 4f, widths[i], 18f);
                x += widths[i] + 4f;
            }

            VectorResources.CreateButton("PTab_Entry", h, "ENTRY", 7.4f, () => _onOpenReentryPlan?.Invoke(), out _hdrEntryBg, out _hdrEntryLbl);
            VectorResources.SetButtonStyle(_hdrEntryBg, _hdrEntryLbl, VectorResources.OkFill, VectorResources.Ok, VectorResources.Ok);
            VectorResources.SetTopLeft(_hdrEntryBg.rectTransform, 366f, 4f, 44f, 18f);
            _hdrEntryBg.gameObject.SetActive(false);
        }

        private void BuildBody()
        {
            for (int i = 0; i < 4; i++)
            {
                _tabPanes[i] = VectorResources.CreateUIObject("Pane_" + i, _popup.BodyRect);
                VectorResources.Stretch(_tabPanes[i].GetComponent<RectTransform>());
                _tabPanes[i].SetActive(false);
            }

            BuildSharedChainBar();
            BuildSharedOpParamWell();
            BuildOrbitTab(_tabPanes[0].transform);
            BuildTargetTab(_tabPanes[1].transform);
            BuildTransferTab(_tabPanes[2].transform);
            BuildExecTab(_tabPanes[3].transform);
        }

        private void BuildSharedChainBar()
        {
            var bar = VectorResources.CreateUIObject("ChainBar", _tabPanes[0].transform);
            _chainBarRt = bar.GetComponent<RectTransform>();
            VectorResources.SetTopLeft(_chainBarRt, 0f, 0f, 420f, 22f);
            _chainBtnGroup = VectorResources.CreateUIObject("ChainBtns", bar.transform);
            VectorResources.Stretch(_chainBtnGroup.GetComponent<RectTransform>());

            VectorResources.CreateButton("ChAdd", _chainBtnGroup.transform, "+ AFTER LAST", 7.4f, () =>
            {
                _appendAfterLast = true;
                RefreshChainBar(FlightGlobals.ActiveVessel);
            }, out _chainAddBg, out _chainAddLbl);
            VectorResources.SetTopLeft(_chainAddBg.rectTransform, 0f, 1f, 114f, 19f);

            VectorResources.CreateButton("ChRep", _chainBtnGroup.transform, "REPLACE LAST", 7.4f, () =>
            {
                _appendAfterLast = false;
                RefreshChainBar(FlightGlobals.ActiveVessel);
            }, out _chainRepBg, out _chainRepLbl);
            VectorResources.SetTopLeft(_chainRepBg.rectTransform, 118f, 1f, 114f, 19f);

            _chainInfoLbl = VectorResources.CreateText("ChInfo", bar.transform, "CUR ORBIT", 7.8f, VectorResources.Fg2, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_chainInfoLbl.rectTransform, 2f, 1f, 330f, 19f);

            _chainCountLbl = VectorResources.CreateText("ChCnt", bar.transform, "0 NODES", 7.6f, VectorResources.FgMuted, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            VectorResources.SetTopLeft(_chainCountLbl.rectTransform, 336f, 1f, 82f, 19f);
        }

        private void BuildOrbitTab(Transform p)
        {
            for (int i = 0; i < 10; i++)
            {
                int idx = i;
                int row = i / 5;
                int col = i % 5;
                VectorResources.CreateButton("Orb_" + i, p, OrbitOpLabels[i], 7.4f, () =>
                {
                    _selOrbitIdx = idx;
                    RefreshOpSelection();
                }, out _orbOpBgs[i], out _orbOpLbls[i]);
                VectorResources.SetTopLeft(_orbOpBgs[i].rectTransform, col * 84.75f, 26f + row * 24f, 81f, 21f);
            }
        }

        private void BuildTargetTab(Transform p)
        {
            bool hasMc = !_isTrackingStation && _mc != null && _mc.IsInstalled;

            _tgtClassicHostGo = VectorResources.CreateUIObject("TgtClassicHost", p);
            VectorResources.Stretch(_tgtClassicHostGo.GetComponent<RectTransform>());

            if (!hasMc)
            {
                var telem = VectorResources.CreatePanel("TgtTelem", _tgtClassicHostGo.transform, VectorResources.WellBg, Color.clear, 0f);
                VectorResources.SetTopLeft(telem.rectTransform, 0f, 26f, 420f, 21f);
                _tgtNameLbl = VectorResources.CreateText("TgtN", telem.transform, "NO TARGET SELECTED", 8.0f, VectorResources.Accent, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
                VectorResources.SetTopLeft(_tgtNameLbl.rectTransform, 8f, 1f, 232f, 19f);
                _tgtStatsLbl = VectorResources.CreateText("TgtS", telem.transform, "INC --", 7.8f, VectorResources.Amber, TextAlignmentOptions.MidlineRight, FontStyles.Bold, true);
                VectorResources.SetTopLeft(_tgtStatsLbl.rectTransform, 242f, 1f, 170f, 19f);
            }

            float opY = hasMc ? 50f : 51f;
            for (int i = 0; i < 5; i++)
            {
                int idx = i;
                VectorResources.CreateButton("Tgt_" + i, _tgtClassicHostGo.transform, TargetOpLabels[i], 7.4f, () =>
                {
                    _selTargetIdx = idx;
                    RefreshOpSelection();
                }, out _tgtOpBgs[i], out _tgtOpLbls[i]);
                VectorResources.SetTopLeft(_tgtOpBgs[i].rectTransform, i * 84.75f, opY, 81f, 21f);
            }

            if (hasMc)
            {
                _targetRoutePane = new TargetRoutePane(
                    p, _mc, SetStatus,
                    () =>
                    {
                        Vessel v = FlightGlobals.ActiveVessel;
                        RefreshChainBar(v);
                        RebuildNodeQueue(v, force: true);
                    },
                    classicOn =>
                    {
                        _tgtClassicHostGo.SetActive(classicOn);
                        if (_activeTab == 1 && classicOn)
                        {
                            MountSharedOpControls(_tgtClassicHostGo.transform, chainY: 24f, wellY: 75f);
                            RefreshOpSelection();
                        }
                        RefreshFooterButtons();
                    });
            }
        }

        private void MountSharedOpControls(Transform host, float chainY, float wellY)
        {
            if (_chainBarRt != null)
            {
                _chainBarRt.SetParent(host, false);
                VectorResources.SetTopLeft(_chainBarRt, 0f, chainY, 420f, 22f);
            }
            if (_opParamWellRt != null)
            {
                _opParamWellRt.SetParent(host, false);
                VectorResources.SetTopLeft(_opParamWellRt, 0f, wellY, 420f, 192f);
            }
        }

        private void BuildSharedOpParamWell()
        {
            var well = VectorResources.CreatePanel("OpParamWell", _tabPanes[0].transform, VectorResources.WellBg, Color.clear, 0f);
            _opParamWellRt = well.rectTransform;
            VectorResources.SetTopLeft(_opParamWellRt, 0f, 76f, 420f, 192f);
            Transform w = well.transform;

            // TimeSelector group (y = 6..94)
            _tsHostGo = VectorResources.CreateUIObject("TsHost", w);
            VectorResources.SetTopLeft(_tsHostGo.GetComponent<RectTransform>(), 0f, 0f, 420f, 96f);

            var burnLbl = VectorResources.CreateText("BurnAtLbl", _tsHostGo.transform, "BURN AT", 7.4f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(burnLbl.rectTransform, 8f, 6f, 80f, 13f);

            for (int i = 0; i < 8; i++)
            {
                int slot = i;
                int row = i / 4;
                int col = i % 4;
                VectorResources.CreateButton("Ts_" + i, _tsHostGo.transform, "AP", 7.4f, () =>
                {
                    if (slot < _curAllowedTimeRefs.Length)
                    {
                        _opParams.TimeRef = _curAllowedTimeRefs[slot];
                        RefreshTimeSelectorUI();
                    }
                }, out _tsBgs[i], out _tsLbls[i]);
                VectorResources.SetTopLeft(_tsBgs[i].rectTransform, 8f + col * 102f, 21f + row * 22f, 98f, 19f);
                _tsBgs[i].gameObject.SetActive(false);
            }

            _tsValRowGo = VectorResources.CreateUIObject("TsValRow", _tsHostGo.transform);
            VectorResources.SetTopLeft(_tsValRowGo.GetComponent<RectTransform>(), 8f, 68f, 404f, 22f);
            _tsValLbl = VectorResources.CreateText("TsVL", _tsValRowGo.transform, "DELAY (s / 5m / 2h)", 7.8f, VectorResources.Fg2, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(_tsValLbl.rectTransform, 0f, 1f, 220f, 20f);
            _tsValInp = VectorResources.CreateInputField("TsVI", _tsValRowGo.transform, "30s", "30s", 8.6f, TMP_InputField.ContentType.Standard, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_tsValInp.GetComponent<RectTransform>(), 280f, 0f, 124f, 21f);
            _tsValInp.onEndEdit.AddListener(OnTimeParamChanged);
            _tsValRowGo.SetActive(false);

            var seam = VectorResources.CreatePanel("OpMidSeam", w, Color.clear, Color.clear, 0f);
            VectorResources.SetTopLeft(seam.rectTransform, 8f, 96f, 404f, 1f);

            // Hohmann 4-toggle row (visible ONLY on Hohmann op)
            _hohmannOptsGo = VectorResources.CreateUIObject("HohmannOpts", w);
            VectorResources.SetTopLeft(_hohmannOptsGo.GetComponent<RectTransform>(), 8f, 102f, 404f, 22f);
            VectorResources.CreateButton("HmCap",  _hohmannOptsGo.transform, "CAPTURE",   7.3f, () => { _opParams.Capture = !_opParams.Capture; RefreshHohmannToggles(); }, out _hmCapBg, out _hmCapLbl);
            VectorResources.SetTopLeft(_hmCapBg.rectTransform, 0f, 0f, 98f, 20f);
            VectorResources.CreateButton("HmPlan", _hohmannOptsGo.transform, "PLAN BURN", 7.3f, () => { _opParams.PlanCapture = !_opParams.PlanCapture; RefreshHohmannToggles(); }, out _hmPlanBg, out _hmPlanLbl);
            VectorResources.SetTopLeft(_hmPlanBg.rectTransform, 102f, 0f, 98f, 20f);
            VectorResources.CreateButton("HmCop",  _hohmannOptsGo.transform, "COPLANAR",  7.3f, () => { _opParams.Coplanar = !_opParams.Coplanar; RefreshHohmannToggles(); }, out _hmCopBg, out _hmCopLbl);
            VectorResources.SetTopLeft(_hmCopBg.rectTransform, 204f, 0f, 98f, 20f);
            VectorResources.CreateButton("HmRdv",  _hohmannOptsGo.transform, "RENDEZVOUS", 7.3f, () => { _opParams.Rendezvous = !_opParams.Rendezvous; RefreshHohmannToggles(); RefreshOpParamInputs(); }, out _hmRdvBg, out _hmRdvLbl);
            VectorResources.SetTopLeft(_hmRdvBg.rectTransform, 306f, 0f, 98f, 20f);
            _hohmannOptsGo.SetActive(false);

            // Parameter Input Row A (y = 104, shifts to 130 when Hohmann toggles visible)
            _paramRowAGo = VectorResources.CreateUIObject("ParamRowA", w);
            VectorResources.SetTopLeft(_paramRowAGo.GetComponent<RectTransform>(), 8f, 106f, 404f, 22f);
            _paramLblA = VectorResources.CreateText("PL_A", _paramRowAGo.transform, "TARGET ALT (km)", 8.0f, VectorResources.Fg2, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(_paramLblA.rectTransform, 0f, 1f, 240f, 20f);
            _paramInpA = VectorResources.CreateInputField("PI_A", _paramRowAGo.transform, "400", "0", 8.8f, TMP_InputField.ContentType.Standard, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_paramInpA.GetComponent<RectTransform>(), 280f, 0f, 124f, 21f);
            _paramInpA.onEndEdit.AddListener(OnParamAChanged);

            // Parameter Input Row B (y = 134)
            _paramRowBGo = VectorResources.CreateUIObject("ParamRowB", w);
            VectorResources.SetTopLeft(_paramRowBGo.GetComponent<RectTransform>(), 8f, 134f, 404f, 22f);
            _paramLblB = VectorResources.CreateText("PL_B", _paramRowBGo.transform, "NEW APOAPSIS (km)", 8.0f, VectorResources.Fg2, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(_paramLblB.rectTransform, 0f, 1f, 240f, 20f);
            _paramInpB = VectorResources.CreateInputField("PI_B", _paramRowBGo.transform, "400", "0", 8.8f, TMP_InputField.ContentType.Standard, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_paramInpB.GetComponent<RectTransform>(), 280f, 0f, 124f, 21f);
            _paramInpB.onEndEdit.AddListener(OnParamBChanged);

            _paramHintLbl = VectorResources.CreateText("OpHint", w, "", 7.5f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, true);
            VectorResources.SetTopLeft(_paramHintLbl.rectTransform, 8f, 164f, 404f, 20f);
        }

        private void BuildTransferTab(Transform p)
        {
            string[] modes = { "WINDOW (TWP)", "ORBIT XFER (MJ)", "MOON RET" };
            float[] ws = { 112f, 118f, 84f };
            float x = 0f;
            for (int i = 0; i < 3; i++)
            {
                int idx = i;
                VectorResources.CreateButton("XfM_" + i, p, modes[i], 7.5f, () => SwitchTransferSubMode(idx), out _xfModeBgs[i], out _xfModeLbls[i]);
                VectorResources.SetTopLeft(_xfModeBgs[i].rectTransform, x, 0f, ws[i], 20f);
                x += ws[i] + 4f;
            }

            VectorResources.CreateButton("XfRecalc", p, "CALC", 7.6f, TriggerActivePorkchopCalc, out var rcBg, out var rcLbl);
            VectorResources.SetButtonStyle(rcBg, rcLbl, VectorResources.AccentFill, VectorResources.Accent, VectorResources.Accent);
            VectorResources.SetTopLeft(rcBg.rectTransform, 362f, 0f, 58f, 20f);

            for (int i = 0; i < 3; i++)
            {
                _xfPanes[i] = VectorResources.CreateUIObject("XfPane_" + i, p);
                VectorResources.SetTopLeft(_xfPanes[i].GetComponent<RectTransform>(), 0f, 24f, 420f, 244f);
                _xfPanes[i].SetActive(false);
            }

            BuildTwpWindowPane(_xfPanes[0].transform);
            BuildMjTransferPane(_xfPanes[1].transform);
            BuildMoonReturnPane(_xfPanes[2].transform);
        }

        private void BuildTwpWindowPane(Transform p)
        {
            // Row 1 (y=0..20): Origin [< Earth >] -> Dest [< Mars >] + PK / INC / AR / CAP
            VectorResources.CreateButton("OrPrev", p, "<", 8.5f, () => CycleTwpOrigin(-1), out var opBg, out _);
            VectorResources.SetTopLeft(opBg.rectTransform, 0f, 0f, 16f, 20f);
            var orBox = VectorResources.CreatePanel("OrBox", p, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(orBox.rectTransform, 17f, 0f, 60f, 20f);
            _twpOriginLbl = VectorResources.CreateText("OrL", orBox.transform, "EARTH", 7.4f, VectorResources.Fg, TextAlignmentOptions.Center, FontStyles.Bold, true);
            VectorResources.Stretch(_twpOriginLbl.rectTransform, 2f, 0f, 2f, 0f);
            VectorResources.CreateButton("OrNext", p, ">", 8.5f, () => CycleTwpOrigin(1), out var onBg, out _);
            VectorResources.SetTopLeft(onBg.rectTransform, 78f, 0f, 16f, 20f);

            var arrLbl = VectorResources.CreateText("ArrSep", p, "›", 10f, VectorResources.Amber, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.SetTopLeft(arrLbl.rectTransform, 95f, 0f, 12f, 20f);

            VectorResources.CreateButton("DsPrev", p, "<", 8.5f, () => CycleTwpDest(-1), out var dpBg, out _);
            VectorResources.SetTopLeft(dpBg.rectTransform, 108f, 0f, 16f, 20f);
            var dsBox = VectorResources.CreatePanel("DsBox", p, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(dsBox.rectTransform, 125f, 0f, 60f, 20f);
            _twpDestLbl = VectorResources.CreateText("DsL", dsBox.transform, "MARS", 7.4f, VectorResources.Accent, TextAlignmentOptions.Center, FontStyles.Bold, true);
            VectorResources.Stretch(_twpDestLbl.rectTransform, 2f, 0f, 2f, 0f);
            VectorResources.CreateButton("DsNext", p, ">", 8.5f, () => CycleTwpDest(1), out var dnBg, out _);
            VectorResources.SetTopLeft(dnBg.rectTransform, 186f, 0f, 16f, 20f);

            var pkL = VectorResources.CreateText("PkL", p, "PK", 7f, VectorResources.FgMuted, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(pkL.rectTransform, 204f, 0f, 18f, 20f);
            _twpParkAltInp = VectorResources.CreateInputField("PkI", p, "200", "km", 7.8f, TMP_InputField.ContentType.DecimalNumber, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_twpParkAltInp.GetComponent<RectTransform>(), 224f, 0f, 40f, 20f);

            var inL = VectorResources.CreateText("InL", p, "INC", 7f, VectorResources.FgMuted, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(inL.rectTransform, 266f, 0f, 20f, 20f);
            _twpParkIncInp = VectorResources.CreateInputField("InI", p, "0", "°", 7.8f, TMP_InputField.ContentType.DecimalNumber, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_twpParkIncInp.GetComponent<RectTransform>(), 288f, 0f, 32f, 20f);

            var arL = VectorResources.CreateText("ArL", p, "AR", 7f, VectorResources.FgMuted, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(arL.rectTransform, 322f, 0f, 18f, 20f);
            _twpArrAltInp = VectorResources.CreateInputField("ArI", p, "200", "km", 7.8f, TMP_InputField.ContentType.DecimalNumber, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_twpArrAltInp.GetComponent<RectTransform>(), 342f, 0f, 38f, 20f);

            VectorResources.CreateButton("TwpCap", p, "CAP", 7.2f, () =>
            {
                _twpIncludeCap = !_twpIncludeCap;
                RefreshTwpCapStyle();
                StartTwpCalc();
            }, out _twpCapBg, out _twpCapLbl);
            VectorResources.SetTopLeft(_twpCapBg.rectTransform, 384f, 0f, 36f, 20f);

            // Left: Porkchop Heatmap Box (x=0..216, y=24..214, h=190)
            var plotFrame = VectorResources.CreatePanel("TwpPlotFrame", p, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(plotFrame.rectTransform, 0f, 24f, 216f, 190f);

            var plotGo = VectorResources.CreateUIObject("TwpPlotImg", plotFrame.transform);
            VectorResources.SetTopLeft(plotGo.GetComponent<RectTransform>(), 2f, 2f, 212f, 160f);
            _twpPlotImg = plotGo.AddComponent<RawImage>();
            _twpPlotImg.color = Color.white;
            _twpPlotImg.raycastTarget = true;
            var clickProxy = plotGo.AddComponent<PorkchopPointerProxy>();
            clickProxy.OnNormalizedSelect = (nx, ny) => SelectTwpPoint(
                Mathf.RoundToInt(nx * (TwpBridge.GridW - 1)),
                Mathf.RoundToInt(ny * (TwpBridge.GridH - 1)));

            // Crosshair lines inside plot
            var chH = VectorResources.CreatePanel("ChH", plotGo.transform, new Color(1f, 1f, 1f, 0.72f), Color.clear, 0f);
            _twpCrossH = chH.rectTransform;
            _twpCrossH.anchorMin = new Vector2(0f, 0f); _twpCrossH.anchorMax = new Vector2(1f, 0f);
            _twpCrossH.pivot = new Vector2(0.5f, 0.5f); _twpCrossH.sizeDelta = new Vector2(0f, 1f);
            var chV = VectorResources.CreatePanel("ChV", plotGo.transform, new Color(1f, 1f, 1f, 0.72f), Color.clear, 0f);
            _twpCrossV = chV.rectTransform;
            _twpCrossV.anchorMin = new Vector2(0f, 0f); _twpCrossV.anchorMax = new Vector2(0f, 1f);
            _twpCrossV.pivot = new Vector2(0.5f, 0.5f); _twpCrossV.sizeDelta = new Vector2(1f, 0f);
            var chD = VectorResources.CreatePanel("ChD", plotGo.transform, VectorResources.WellBg, Color.white, 1f);
            _twpCrossDot = chD.rectTransform;
            _twpCrossDot.anchorMin = Vector2.zero; _twpCrossDot.anchorMax = Vector2.zero;
            _twpCrossDot.pivot = new Vector2(0.5f, 0.5f); _twpCrossDot.sizeDelta = new Vector2(6f, 6f);
            SetTwpCrosshairVisible(false);

            // Progress overlay
            var progBg = VectorResources.CreatePanel("TwpProg", plotGo.transform, new Color(0.024f, 0.031f, 0.043f, 0.85f), Color.clear, 0f);
            VectorResources.Stretch(progBg.rectTransform);
            _twpProgLbl = VectorResources.CreateText("TwpProgL", progBg.transform, "CLICK CALC", 8.5f, VectorResources.Accent, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.Stretch(_twpProgLbl.rectTransform);
            _twpProgGo = progBg.gameObject;

            // Plot footer controls (y=165..186 inside plotFrame)
            var axL = VectorResources.CreateText("AxL", plotFrame.transform, "DEP → · ↑TRV", 6.5f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(axL.rectTransform, 4f, 166f, 70f, 18f);

            VectorResources.CreateButton("TwpBest", plotFrame.transform, "LOWEST ΔV", 7.0f, () =>
            {
                if (_twp != null && _twp.IsReady) SelectTwpPoint(_twp.BestX, _twp.BestY);
            }, out var bBg, out _);
            VectorResources.SetTopLeft(bBg.rectTransform, 75f, 166f, 68f, 19f);

            VectorResources.CreateButton("TwpAsap", plotFrame.transform, "ASAP", 7.0f, () =>
            {
                if (_twp != null && _twp.IsReady) SelectTwpPoint(0, _twp.AsapY);
            }, out var aBg, out _);
            VectorResources.SetTopLeft(aBg.rectTransform, 146f, 166f, 40f, 19f);

            VectorResources.CreateButton("TwpRst", plotFrame.transform, "R", 7.2f, () =>
            {
                ResetTwpDefaultWindow();
                StartTwpCalc();
            }, out var rBg, out _);
            VectorResources.SetTopLeft(rBg.rectTransform, 189f, 166f, 23f, 19f);

            // Right: Telemetry & Native Integration Card (x=222..420, y=24..214, h=190)
            var infoCard = VectorResources.CreatePanel("TwpInfoCard", p, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(infoCard.rectTransform, 222f, 24f, 198f, 190f);
            Transform ic = infoCard.transform;

            var dvTag = VectorResources.CreateText("DvTag", ic, "TOTAL ΔV", 7.0f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(dvTag.rectTransform, 7f, 5f, 64f, 13f);
            _twpTotDvLbl = VectorResources.CreateText("TotDv", ic, "-- m/s", 13.0f, VectorResources.Amber, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(_twpTotDvLbl.rectTransform, 68f, 2f, 123f, 22f);

            _twpSplitDvLbl = VectorResources.CreateText("SpDv", ic, "EJ -- · CAP --", 7.6f, VectorResources.Fg2, TextAlignmentOptions.Left, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_twpSplitDvLbl.rectTransform, 7f, 26f, 184f, 14f);

            _twpDepLbl = VectorResources.CreateText("DepL", ic, "DEP  --", 7.6f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Normal, true);
            VectorResources.SetTopLeft(_twpDepLbl.rectTransform, 7f, 43f, 184f, 14f);

            _twpTrvLbl = VectorResources.CreateText("TrvL", ic, "TRV  --", 7.6f, VectorResources.Fg2, TextAlignmentOptions.Left, FontStyles.Normal, true);
            VectorResources.SetTopLeft(_twpTrvLbl.rectTransform, 7f, 59f, 184f, 14f);

            _twpAngLbl = VectorResources.CreateText("AngL", ic, "PHS -- · EJC --", 7.6f, VectorResources.Fg2, TextAlignmentOptions.Left, FontStyles.Normal, true);
            VectorResources.SetTopLeft(_twpAngLbl.rectTransform, 7f, 75f, 184f, 14f);

            _twpLanLbl = VectorResources.CreateText("LanL", ic, "INC -- · LAN --", 7.8f, VectorResources.Accent, TextAlignmentOptions.Left, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_twpLanLbl.rectTransform, 7f, 92f, 184f, 15f);

            var s1 = VectorResources.CreatePanel("IcSeam", ic, Color.clear, Color.clear, 0f);
            VectorResources.SetTopLeft(s1.rectTransform, 6f, 111f, 186f, 1f);

            var m3Lbl = VectorResources.CreateText("M3L", ic, "3D MAP", 7.0f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(m3Lbl.rectTransform, 7f, 117f, 42f, 19f);

            VectorResources.CreateButton("OvPhs", ic, "PHS", 7.2f, () =>
            {
                if (_twp != null && _twpSol.Valid) { _twp.SetPhaseOverlay(!_twp.PhaseOverlayOn, _twpSol); RefreshTwpOverlayBtns(); }
            }, out _ovPhsBg, out _ovPhsLbl);
            VectorResources.SetTopLeft(_ovPhsBg.rectTransform, 50f, 117f, 45f, 19f);

            VectorResources.CreateButton("OvEjc", ic, "EJC", 7.2f, () =>
            {
                if (_twp != null && _twpSol.Valid) { _twp.SetEjectOverlay(!_twp.EjectOverlayOn, _twpSol); RefreshTwpOverlayBtns(); }
            }, out _ovEjcBg, out _ovEjcLbl);
            VectorResources.SetTopLeft(_ovEjcBg.rectTransform, 98f, 117f, 45f, 19f);

            VectorResources.CreateButton("OvOrb", ic, "ORB", 7.2f, () =>
            {
                if (_twp != null && _twpSol.Valid) { _twp.SetParkingOrbitOverlay(!_twp.OrbitOverlayOn, _twpSol); RefreshTwpOverlayBtns(); }
            }, out _ovOrbBg, out _ovOrbLbl);
            VectorResources.SetTopLeft(_ovOrbBg.rectTransform, 146f, 117f, 45f, 19f);

            VectorResources.CreateButton("TwpAlarm", ic, "+ ALARM", 7.5f, OnAddStockAlarm, out var alBg, out var alLbl);
            VectorResources.SetButtonStyle(alBg, alLbl, VectorResources.AccentFill, VectorResources.Accent, VectorResources.Accent);
            VectorResources.SetTopLeft(alBg.rectTransform, 7f, 142f, 88f, 21f);

            VectorResources.CreateButton("TwpLaunch", ic, "→ LAUNCH", 7.5f, OnSendWindowToLaunch, out _twpSendLaunchBg, out _twpSendLaunchLbl);
            VectorResources.SetButtonStyle(_twpSendLaunchBg, _twpSendLaunchLbl, VectorResources.OkFill, VectorResources.Ok, VectorResources.Ok);
            VectorResources.SetTopLeft(_twpSendLaunchBg.rectTransform, 100f, 142f, 91f, 21f);

            _twpHintLbl = VectorResources.CreateText("TwpHint", ic, "CREATE plots 3D node via MJ2", 6.8f, VectorResources.FgMuted, TextAlignmentOptions.Center, FontStyles.Normal, true);
            VectorResources.SetTopLeft(_twpHintLbl.rectTransform, 5f, 168f, 188f, 15f);

            // Bottom Range Strip (y=219..241): DEP +d [min]..[max] | TRV d [min]..[max] | APPLY
            var dRL = VectorResources.CreateText("DRL", p, "DEP +d", 7.0f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(dRL.rectTransform, 0f, 220f, 38f, 20f);
            _twpDepMinInp = VectorResources.CreateInputField("DMin", p, "0", "0", 7.8f, TMP_InputField.ContentType.DecimalNumber, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_twpDepMinInp.GetComponent<RectTransform>(), 39f, 220f, 44f, 20f);
            var dSep = VectorResources.CreateText("DS", p, "..", 7.5f, VectorResources.FgMuted, TextAlignmentOptions.Center);
            VectorResources.SetTopLeft(dSep.rectTransform, 84f, 220f, 10f, 20f);
            _twpDepMaxInp = VectorResources.CreateInputField("DMax", p, "400", "d", 7.8f, TMP_InputField.ContentType.DecimalNumber, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_twpDepMaxInp.GetComponent<RectTransform>(), 95f, 220f, 48f, 20f);

            var tRL = VectorResources.CreateText("TRL", p, "TRV d", 7.0f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(tRL.rectTransform, 152f, 220f, 34f, 20f);
            _twpTrvMinInp = VectorResources.CreateInputField("TMin", p, "100", "d", 7.8f, TMP_InputField.ContentType.DecimalNumber, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_twpTrvMinInp.GetComponent<RectTransform>(), 187f, 220f, 44f, 20f);
            var tSep = VectorResources.CreateText("TS", p, "..", 7.5f, VectorResources.FgMuted, TextAlignmentOptions.Center);
            VectorResources.SetTopLeft(tSep.rectTransform, 232f, 220f, 10f, 20f);
            _twpTrvMaxInp = VectorResources.CreateInputField("TMax", p, "500", "d", 7.8f, TMP_InputField.ContentType.DecimalNumber, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_twpTrvMaxInp.GetComponent<RectTransform>(), 243f, 220f, 48f, 20f);

            VectorResources.CreateButton("TwpApplyRng", p, "APPLY RANGE", 7.2f, StartTwpCalc, out var rngBg, out _);
            VectorResources.SetTopLeft(rngBg.rectTransform, 324f, 220f, 96f, 20f);

            RefreshTwpCapStyle();
            RefreshTwpOverlayBtns();
        }

        private void BuildMjTransferPane(Transform p)
        {
            string[] subs = { "PORKCHOP", "MAX TIME", "CLASSIC" };
            for (int i = 0; i < 3; i++)
            {
                int idx = i;
                VectorResources.CreateButton("MjXf_" + i, p, subs[i], 7.3f, () =>
                {
                    _mjXfSub = idx;
                    RefreshMjXfSubMode();
                }, out _mjXfSubBgs[i], out _mjXfSubLbls[i]);
                VectorResources.SetTopLeft(_mjXfSubBgs[i].rectTransform, i * 82f, 0f, 78f, 20f);
            }

            VectorResources.CreateButton("MjXfCap", p, "+ CAPTURE", 7.3f, () =>
            {
                _opParams.IncludeCaptureBurn = !_opParams.IncludeCaptureBurn;
                RefreshMjXfToggles();
            }, out _mjXfCapBg, out _mjXfCapLbl);
            VectorResources.SetTopLeft(_mjXfCapBg.rectTransform, 252f, 0f, 80f, 20f);

            var peL = VectorResources.CreateText("MjPeL", p, "PE", 7.2f, VectorResources.FgMuted, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(peL.rectTransform, 336f, 0f, 20f, 20f);
            _mjXfPeInp = VectorResources.CreateInputField("MjPeI", p, "200", "km", 8.0f, TMP_InputField.ContentType.DecimalNumber, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_mjXfPeInp.GetComponent<RectTransform>(), 358f, 0f, 62f, 20f);

            // Left: MJ2 Porkchop Plot (x=0..216, y=26..218)
            var plotFrame = VectorResources.CreatePanel("MjPlotFrame", p, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(plotFrame.rectTransform, 0f, 26f, 216f, 192f);
            _mjXfPlotBoxGo = plotFrame.gameObject;

            var plotGo = VectorResources.CreateUIObject("MjPlotImg", plotFrame.transform);
            VectorResources.SetTopLeft(plotGo.GetComponent<RectTransform>(), 2f, 2f, 212f, 162f);
            _mjXfPlotImg = plotGo.AddComponent<RawImage>();
            _mjXfPlotImg.color = Color.white;
            _mjXfPlotImg.raycastTarget = true;
            var px = plotGo.AddComponent<PorkchopPointerProxy>();
            px.OnNormalizedSelect = (nx, ny) =>
            {
                _mjSelX = Mathf.RoundToInt(nx * 139f);
                _mjSelY = Mathf.RoundToInt(ny * 95f);
                RefreshMjSelectedReadout();
            };

            var chH = VectorResources.CreatePanel("MjChH", plotGo.transform, new Color(1f, 1f, 1f, 0.72f), Color.clear, 0f);
            _mjXfCrossH = chH.rectTransform;
            _mjXfCrossH.anchorMin = new Vector2(0f, 0f); _mjXfCrossH.anchorMax = new Vector2(1f, 0f);
            _mjXfCrossH.pivot = new Vector2(0.5f, 0.5f); _mjXfCrossH.sizeDelta = new Vector2(0f, 1f);
            var chV = VectorResources.CreatePanel("MjChV", plotGo.transform, new Color(1f, 1f, 1f, 0.72f), Color.clear, 0f);
            _mjXfCrossV = chV.rectTransform;
            _mjXfCrossV.anchorMin = new Vector2(0f, 0f); _mjXfCrossV.anchorMax = new Vector2(0f, 1f);
            _mjXfCrossV.pivot = new Vector2(0.5f, 0.5f); _mjXfCrossV.sizeDelta = new Vector2(1f, 0f);

            var prgBg = VectorResources.CreatePanel("MjProg", plotGo.transform, new Color(0.024f, 0.031f, 0.043f, 0.85f), Color.clear, 0f);
            VectorResources.Stretch(prgBg.rectTransform);
            _mjXfProgLbl = VectorResources.CreateText("MjProgL", prgBg.transform, "SELECT TARGET · CALC", 8f, VectorResources.Accent, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.Stretch(_mjXfProgLbl.rectTransform);
            _mjXfProgGo = prgBg.gameObject;

            VectorResources.CreateButton("MjBest", plotFrame.transform, "LOWEST ΔV", 7.2f, () =>
            {
                if (_mnv.MjPorkchopReady)
                {
                    _mnv.GetMjPorkchopTexture(out int bx, out int by, out _);
                    _mjSelX = bx; _mjSelY = by;
                    RefreshMjSelectedReadout();
                }
            }, out var mbBg, out _);
            VectorResources.SetTopLeft(mbBg.rectTransform, 6f, 168f, 96f, 19f);

            VectorResources.CreateButton("MjAsap", plotFrame.transform, "ASAP", 7.2f, () =>
            {
                if (_mnv.MjPorkchopReady)
                {
                    _mnv.GetMjPorkchopTexture(out _, out _, out int ay);
                    _mjSelX = 0; _mjSelY = ay;
                    RefreshMjSelectedReadout();
                }
            }, out var maBg, out _);
            VectorResources.SetTopLeft(maBg.rectTransform, 108f, 168f, 102f, 19f);

            // Right: MJ2 Info Card
            var card = VectorResources.CreatePanel("MjXfCard", p, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(card.rectTransform, 222f, 26f, 198f, 192f);
            Transform c = card.transform;

            _mjXfTgtLbl = VectorResources.CreateText("MjTgt", c, "TARGET: NONE", 8.0f, VectorResources.Accent, TextAlignmentOptions.Left, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_mjXfTgtLbl.rectTransform, 8f, 8f, 182f, 16f);

            _mjXfDvLbl = VectorResources.CreateText("MjDv", c, "ΔV  -- m/s", 11.5f, VectorResources.Amber, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(_mjXfDvLbl.rectTransform, 8f, 30f, 182f, 22f);

            _mjXfDepLbl = VectorResources.CreateText("MjDep", c, "DEPART  --", 7.8f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Normal, true);
            VectorResources.SetTopLeft(_mjXfDepLbl.rectTransform, 8f, 58f, 182f, 16f);

            _mjXfTrvLbl = VectorResources.CreateText("MjTrv", c, "TRANSIT --", 7.8f, VectorResources.Fg2, TextAlignmentOptions.Left, FontStyles.Normal, true);
            VectorResources.SetTopLeft(_mjXfTrvLbl.rectTransform, 8f, 78f, 182f, 16f);

            _mjXfMaxDayRowGo = VectorResources.CreateUIObject("MaxDayRow", c);
            VectorResources.SetTopLeft(_mjXfMaxDayRowGo.GetComponent<RectTransform>(), 8f, 108f, 182f, 22f);
            var mdL = VectorResources.CreateText("MdL", _mjXfMaxDayRowGo.transform, "MAX ARR (d)", 7.5f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(mdL.rectTransform, 0f, 0f, 96f, 20f);
            _mjXfMaxDayInp = VectorResources.CreateInputField("MdI", _mjXfMaxDayRowGo.transform, "365", "days", 8.2f, TMP_InputField.ContentType.DecimalNumber, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_mjXfMaxDayInp.GetComponent<RectTransform>(), 100f, 0f, 82f, 20f);

            _mjXfClassicRowGo = VectorResources.CreateUIObject("ClscRow", c);
            VectorResources.SetTopLeft(_mjXfClassicRowGo.GetComponent<RectTransform>(), 8f, 108f, 182f, 24f);
            VectorResources.CreateButton("MjWait", _mjXfClassicRowGo.transform, "WAIT WINDOW", 7.5f, () =>
            {
                _opParams.WaitForPhaseAngle = !_opParams.WaitForPhaseAngle;
                RefreshMjXfToggles();
            }, out _mjXfWaitBg, out _mjXfWaitLbl);
            VectorResources.SetTopLeft(_mjXfWaitBg.rectTransform, 0f, 0f, 182f, 22f);

            RefreshMjXfSubMode();
            RefreshMjXfToggles();
        }

        private void BuildMoonReturnPane(Transform p)
        {
            var card = VectorResources.CreatePanel("MoonRetCard", p, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(card.rectTransform, 0f, 4f, 420f, 140f);
            Transform c = card.transform;

            _moonRetInfoLbl = VectorResources.CreateText("MrInfo", c, "RETURN FROM MOON", 9.0f, VectorResources.Accent, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(_moonRetInfoLbl.rectTransform, 10f, 12f, 400f, 18f);

            var lbl = VectorResources.CreateText("MrPeL", c, "TARGET FINAL PERIAPSIS (km)", 8.0f, VectorResources.Fg2, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(lbl.rectTransform, 10f, 46f, 240f, 22f);

            _moonRetPeInp = VectorResources.CreateInputField("MrPeI", c, "100", "km", 9.0f, TMP_InputField.ContentType.DecimalNumber, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_moonRetPeInp.GetComponent<RectTransform>(), 290f, 46f, 118f, 22f);
            _moonRetPeInp.onEndEdit.AddListener(s =>
            {
                if (TryParseDouble(s, out double v)) _opParams.MoonReturnPeKm = v;
            });

            _moonRetWarnLbl = VectorResources.CreateText("MrWarn", c, "Plots ejection at next optimal return window.", 7.8f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Normal, true);
            VectorResources.SetTopLeft(_moonRetWarnLbl.rectTransform, 10f, 84f, 400f, 36f);
        }

        private void BuildExecTab(Transform p)
        {
            bool hasMc = !_isTrackingStation && _mc != null && _mc.IsInstalled;
            float topOffset = hasMc ? 24f : 0f;
            float hostH = 268f - topOffset;

            if (hasMc)
            {
                string[] subNames = { "QUEUE", "BURN" };
                for (int i = 0; i < 2; i++)
                {
                    int s = i;
                    VectorResources.CreateButton("ExSub_" + subNames[i], p, subNames[i], 7.5f,
                        () => SwitchExecSubTab(s), out _exSubBgs[i], out _exSubLbls[i]);
                    VectorResources.SetTopLeft(_exSubBgs[i].rectTransform, i * 82f, 0f, 78f, 20f);
                }

                VectorResources.CreateButton("ExUndo", p, "UNDO", 7.1f, () =>
                {
                    if (_mc.PerformUndo()) { RefreshExecControls(); RebuildNodeQueue(FlightGlobals.ActiveVessel, true); }
                }, out _exUndoBg, out _exUndoLbl);
                VectorResources.SetTopLeft(_exUndoBg.rectTransform, 314f, 0f, 50f, 20f);

                VectorResources.CreateButton("ExRedo", p, "REDO", 7.1f, () =>
                {
                    if (_mc.PerformRedo()) { RefreshExecControls(); RebuildNodeQueue(FlightGlobals.ActiveVessel, true); }
                }, out _exRedoBg, out _exRedoLbl);
                VectorResources.SetTopLeft(_exRedoBg.rectTransform, 368f, 0f, 52f, 20f);
            }

            _execQueueHostGo = VectorResources.CreateUIObject("ExecQueueHost", p);
            VectorResources.SetTopLeft(_execQueueHostGo.GetComponent<RectTransform>(), 0f, topOffset, 420f, hostH);
            Transform qp = _execQueueHostGo.transform;

            var card = VectorResources.CreatePanel("ExecCard", qp, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(card.rectTransform, 0f, 0f, 420f, 58f);
            Transform c = card.transform;

            VectorResources.CreateButton("ExWarp", c, "AUTOWARP", 7.4f, () => { _mnv.Autowarp = !_mnv.Autowarp; RefreshExecControls(); }, out _exWarpBg, out _exWarpLbl);
            VectorResources.SetTopLeft(_exWarpBg.rectTransform, 8f, 5f, 94f, 20f);

            VectorResources.CreateButton("ExRcs", c, "RCS ONLY", 7.4f, () => { _mnv.RcsOnly = !_mnv.RcsOnly; RefreshExecControls(); }, out _exRcsBg, out _exRcsLbl);
            VectorResources.SetTopLeft(_exRcsBg.rectTransform, 106f, 5f, 94f, 20f);

            VectorResources.CreateButton("ExRoll", c, "KILL ROLL", 7.4f, () => { _mnv.KillRollRotation = !_mnv.KillRollRotation; RefreshExecControls(); }, out _exRollBg, out _exRollLbl);
            VectorResources.SetTopLeft(_exRollBg.rectTransform, 204f, 5f, 94f, 20f);

            var ldL = VectorResources.CreateText("LdL", c, "LEAD", 7.2f, VectorResources.FgMuted, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(ldL.rectTransform, 302f, 5f, 34f, 20f);
            _exLeadInp = VectorResources.CreateInputField("LdI", c, "3", "s", 8.2f, TMP_InputField.ContentType.DecimalNumber, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_exLeadInp.GetComponent<RectTransform>(), 338f, 5f, 46f, 20f);
            _exLeadInp.onEndEdit.AddListener(s => { if (TryParseDouble(s, out double v)) _mnv.LeadTimeSec = v; });

            VectorResources.CreateButton("LdRst", c, "R", 7.5f, () => { _mnv.LeadTimeSec = 3.0; RefreshExecControls(); }, out var lrBg, out _);
            VectorResources.SetTopLeft(lrBg.rectTransform, 388f, 5f, 24f, 20f);

            var cnL = VectorResources.CreateText("CnL", c, "CONIC", 7.3f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(cnL.rectTransform, 8f, 32f, 42f, 20f);
            for (int i = 0; i < 5; i++)
            {
                int mode = i;
                VectorResources.CreateButton("Cn_" + i, c, i.ToString(), 7.6f, () => SetConicMode(mode), out _conicBgs[i], out _conicLbls[i]);
                VectorResources.SetTopLeft(_conicBgs[i].rectTransform, 52f + i * 23f, 32f, 21f, 20f);
            }
            _exConicNameLbl = VectorResources.CreateText("CnName", c, "SOI ENTRY", 7.2f, VectorResources.Fg2, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, true);
            VectorResources.SetTopLeft(_exConicNameLbl.rectTransform, 172f, 32f, 114f, 20f);

            if (hasMc)
            {
                var ptL = VectorResources.CreateText("PtL", c, "PATCH", 7.2f, VectorResources.FgMuted, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
                VectorResources.SetTopLeft(ptL.rectTransform, 288f, 32f, 40f, 20f);

                VectorResources.CreateButton("PtDn", c, "-", 9.5f, () => AdjustPatchLimit(-1), out var pdBg, out _);
                VectorResources.SetTopLeft(pdBg.rectTransform, 332f, 32f, 22f, 20f);

                _exPatchValLbl = VectorResources.CreateText("PtVal", c, "3", 8.2f, VectorResources.Accent, TextAlignmentOptions.Center, FontStyles.Bold);
                VectorResources.SetTopLeft(_exPatchValLbl.rectTransform, 356f, 32f, 28f, 20f);

                VectorResources.CreateButton("PtUp", c, "+", 9.5f, () => AdjustPatchLimit(1), out var puBg, out _);
                VectorResources.SetTopLeft(puBg.rectTransform, 386f, 32f, 22f, 20f);
            }

            // Exec Action Row (y=63..84)
            VectorResources.CreateButton("ExNext", qp, "EXEC NEXT", 8.0f, () => _mnv.ExecuteOneNode(), out _exNextBg, out _exNextLbl);
            VectorResources.SetButtonStyle(_exNextBg, _exNextLbl, VectorResources.AmberFill, Color.clear, VectorResources.Amber);
            VectorResources.SetTopLeft(_exNextBg.rectTransform, 0f, 63f, 136f, 21f);

            VectorResources.CreateButton("ExAll", qp, "EXEC ALL", 8.0f, () => _mnv.ExecuteAllNodes(), out _exAllBg, out _exAllLbl);
            VectorResources.SetButtonStyle(_exAllBg, _exAllLbl, VectorResources.OkFill, Color.clear, VectorResources.Ok);
            VectorResources.SetTopLeft(_exAllBg.rectTransform, 142f, 63f, 136f, 21f);

            VectorResources.CreateButton("ExAbort", qp, "ABORT", 8.0f, () => _mnv.AbortExecution(), out _exAbortBg, out _exAbortLbl);
            VectorResources.SetButtonStyle(_exAbortBg, _exAbortLbl, VectorResources.DangerFill, Color.clear, VectorResources.Danger);
            VectorResources.SetTopLeft(_exAbortBg.rectTransform, 284f, 63f, 136f, 21f);

            // Multi-Node Queue Scroll List
            var qHead = VectorResources.CreateText("QHead", qp, "MANEUVER NODE QUEUE", 7.2f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(qHead.rectTransform, 2f, 89f, 200f, 13f);

            float qHeight = hasMc ? 113f : (hostH - 106f);
            var qHost = VectorResources.CreatePanel("QHost", qp, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(qHost.rectTransform, 0f, 104f, 420f, qHeight);
            PopupFrame.CreateOverlayScrollView(qHost.transform, out _queueContent);

            if (hasMc)
            {
                // Post-burn mid-course trim strip (y=221..242)
                _trimIdleGo = VectorResources.CreateUIObject("TrimIdle", qp);
                VectorResources.SetTopLeft(_trimIdleGo.GetComponent<RectTransform>(), 0f, 221f, 420f, 21f);
                VectorResources.CreateButton("TrimBtn", _trimIdleGo.transform, "POST-BURN COURSE TRIM (PREVIEW)", 7.4f, OnPostBurnTrimClicked, out var tb, out var tl);
                VectorResources.SetButtonStyle(tb, tl, VectorResources.Surface1, Color.clear, VectorResources.Accent);
                VectorResources.SetTopLeft(tb.rectTransform, 0f, 0f, 420f, 21f);

                _trimCommitGo = VectorResources.CreateUIObject("TrimCommit", qp);
                VectorResources.SetTopLeft(_trimCommitGo.GetComponent<RectTransform>(), 0f, 221f, 420f, 21f);
                VectorResources.CreateButton("TrimApply", _trimCommitGo.transform, "APPLY TRIM NODE", 7.5f, () =>
                {
                    bool ok = _mc.ApplyPreview(out string msg);
                    SetStatus(msg, !ok);
                    RefreshTrimStrip();
                    RebuildNodeQueue(FlightGlobals.ActiveVessel, true);
                }, out var tab, out var tal);
                VectorResources.SetButtonStyle(tab, tal, VectorResources.OkFill, Color.clear, VectorResources.Ok);
                VectorResources.SetTopLeft(tab.rectTransform, 0f, 0f, 278f, 21f);

                VectorResources.CreateButton("TrimCan", _trimCommitGo.transform, "CANCEL", 7.5f, () =>
                {
                    _mc.CancelPreview();
                    RefreshTrimStrip();
                }, out var tcb, out var tcl);
                VectorResources.SetButtonStyle(tcb, tcl, VectorResources.DangerFill, Color.clear, VectorResources.Danger);
                VectorResources.SetTopLeft(tcb.rectTransform, 284f, 0f, 136f, 21f);
                _trimCommitGo.SetActive(false);

                _execBurnHostGo = VectorResources.CreateUIObject("ExecBurnHost", p);
                VectorResources.SetTopLeft(_execBurnHostGo.GetComponent<RectTransform>(), 0f, topOffset, 420f, hostH);
                _execBurnPane = new ExecBurnPane(_execBurnHostGo.transform, _mc, SetStatus, () =>
                {
                    Vessel v = FlightGlobals.ActiveVessel;
                    RefreshChainBar(v);
                    RebuildNodeQueue(v, force: true);
                });
                _execBurnHostGo.SetActive(false);
                SwitchExecSubTab(0);
            }
        }

        private void SwitchExecSubTab(int sub)
        {
            _execSubTab = _execBurnPane != null ? Mathf.Clamp(sub, 0, 1) : 0;
            if (_execQueueHostGo != null) _execQueueHostGo.SetActive(_execSubTab == 0);
            if (_execBurnHostGo != null) _execBurnHostGo.SetActive(_execSubTab == 1);
            for (int i = 0; i < 2; i++)
            {
                if (_exSubBgs[i] == null) continue;
                VectorResources.SetSegmentedStyle(_exSubBgs[i], _exSubLbls[i], i == _execSubTab,
                    i == 1 ? VectorResources.AmberFill : VectorResources.AccentFill,
                    i == 1 ? VectorResources.Amber : VectorResources.Accent);
            }
            SyncSubPaneActivation();
        }

        private void OnPostBurnTrimClicked()
        {
            if (_mc == null || !_mc.IsInstalled) return;
            bool ok = _mc.CreatePostBurnTrimNode(180.0, 150000.0, 0.0, false, previewOnly: true, out string msg);
            SetStatus(msg, !ok);
            RefreshTrimStrip();
        }

        private void RefreshTrimStrip()
        {
            if (_trimIdleGo == null || _trimCommitGo == null || _mc == null) return;
            bool prev = _mc.HasActivePreview;
            _trimCommitGo.SetActive(prev);
            _trimIdleGo.SetActive(!prev);
        }

        private void BuildFooter()
        {
            Transform f = _popup.FooterRect;
            _statusLbl = VectorResources.CreateText("PlStat", f, "READY", 7.6f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_statusLbl.rectTransform, 8f, 4f, 200f, 20f);

            // Contextual post-transfer relay pill (e.g. "→ OPT BURN" / "→ REFINE", hidden unless relevant)
            VectorResources.CreateButton("PlRelay", f, "→ REFINE", 7.4f, OnFooterRelayClicked, out _ftRelayBg, out _ftRelayLbl);
            VectorResources.SetButtonStyle(_ftRelayBg, _ftRelayLbl, VectorResources.AccentFill, Color.clear, VectorResources.Accent);
            VectorResources.SetTopLeft(_ftRelayBg.rectTransform, 134f, 5f, 74f, 18f);
            _ftRelayBg.gameObject.SetActive(false);

            VectorResources.CreateButton("PlClear", f, "CLEAR", 7.8f, DeleteAllNodes, out _ftClearBg, out _ftClearLbl);
            VectorResources.SetButtonStyle(_ftClearBg, _ftClearLbl, Color.clear, VectorResources.Line, VectorResources.FgMuted);
            VectorResources.SetTopLeft(_ftClearBg.rectTransform, 212f, 5f, 50f, 18f);

            VectorResources.CreateButton("PlCreate", f, "CREATE", 7.8f, () => OnCreateClicked(false), out _ftCreateBg, out _ftCreateLbl);
            VectorResources.SetButtonStyle(_ftCreateBg, _ftCreateLbl, VectorResources.Surface1, VectorResources.LineStrong, VectorResources.Fg);
            VectorResources.SetTopLeft(_ftCreateBg.rectTransform, 266f, 5f, 62f, 18f);

            VectorResources.CreateButton("PlExec", f, "CREATE & EXEC", 7.8f, () => OnCreateClicked(true), out _ftExecBg, out _ftExecLbl);
            VectorResources.SetButtonStyle(_ftExecBg, _ftExecLbl, VectorResources.AmberFill, VectorResources.Amber, VectorResources.Amber);
            VectorResources.SetTopLeft(_ftExecBg.rectTransform, 332f, 5f, 96f, 18f);
        }

        private void OnFooterRelayClicked()
        {
            int mode = _relayTargetMode;
            ClearFooterRelay();
            if (mode == 2) SelectExecSubTab(1);
            else if (mode == 1) SelectTargetSubMode(TargetRoutePane.ModeRoute);
        }

        private void ClearFooterRelay()
        {
            _relayTargetMode = 0;
            if (_ftRelayBg != null) _ftRelayBg.gameObject.SetActive(false);
        }

        // =========================================================================
        // TAB & MODE SWITCHING
        // =========================================================================
        private void SwitchTab(int tab)
        {
            _activeTab = Mathf.Clamp(tab, 0, 3);
            ClearFooterRelay();
            for (int i = 0; i < 4; i++)
            {
                bool on = i == _activeTab;
                _tabPanes[i].SetActive(on);
                if (_tabBgs[i] != null)
                {
                    VectorResources.SetButtonStyle(_tabBgs[i], _tabLbls[i],
                        on ? VectorResources.AmberFill : VectorResources.WellBg,
                        Color.clear,
                        on ? VectorResources.Amber : VectorResources.FgMuted);
                }
            }

            SyncSubPaneActivation();

            // Reparent shared ChainBar & OpParamWell onto active ORBIT or TARGET (Classic) tab
            if (_activeTab == 0)
            {
                MountSharedOpControls(_tabPanes[0].transform, chainY: 0f, wellY: 76f);
                RefreshOpSelection();
            }
            else if (_activeTab == 1)
            {
                bool showClassic = _targetRoutePane == null || _targetRoutePane.ActiveMode == TargetRoutePane.ModeClassic;
                if (_tgtClassicHostGo != null) _tgtClassicHostGo.SetActive(showClassic);
                if (showClassic)
                {
                    MountSharedOpControls(_tgtClassicHostGo.transform,
                        chainY: _targetRoutePane != null ? 24f : 0f,
                        wellY: _targetRoutePane != null ? 75f : 76f);
                    RefreshOpSelection();
                }
                else
                {
                    _targetRoutePane?.SyncLive(FlightGlobals.ActiveVessel, force: true);
                }
            }
            else if (_activeTab == 2)
            {
                InitTwpBodiesIfNeeded();
                SwitchTransferSubMode(_xferMode);
            }
            else if (_activeTab == 3)
            {
                if (_execSubTab == 1 && _execBurnPane != null)
                    _execBurnPane.SyncLive(FlightGlobals.ActiveVessel, force: true);
                else
                {
                    RefreshExecControls();
                    RebuildNodeQueue(FlightGlobals.ActiveVessel, force: true);
                    RefreshTrimStrip();
                }
            }

            RefreshFooterButtons();
        }

        private void SwitchTransferSubMode(int mode)
        {
            _xferMode = Mathf.Clamp(mode, 0, 2);
            if (_xferMode == 0 && (_twp == null || !_twp.IsInstalled)) _xferMode = 1;

            for (int i = 0; i < 3; i++)
            {
                bool on = i == _xferMode;
                _xfPanes[i].SetActive(on);
                VectorResources.SetButtonStyle(_xfModeBgs[i], _xfModeLbls[i],
                    on ? VectorResources.AccentFill : VectorResources.Surface1,
                    on ? VectorResources.Accent : VectorResources.Line,
                    on ? VectorResources.Accent : VectorResources.FgMuted);
            }

            if (_xferMode == 0)
            {
                InitTwpBodiesIfNeeded();
                if (_twp != null && _twp.IsInstalled && !_twp.IsRunning && !_twp.IsReady)
                    StartTwpCalc();
            }
            else if (_xferMode == 2)
            {
                RefreshMoonReturnInfo(FlightGlobals.ActiveVessel);
            }

            RefreshFooterButtons();
        }

        private MjOpKind GetCurrentOpKind()
        {
            if (_activeTab == 0) return OrbitOps[_selOrbitIdx];
            if (_activeTab == 1) return TargetOps[_selTargetIdx];
            if (_activeTab == 2)
            {
                if (_xferMode == 2) return MjOpKind.MoonReturn;
                if (_xferMode == 1 && _mjXfSub == 2) return MjOpKind.ClassicTransfer;
                return MjOpKind.AdvancedTransfer;
            }
            return MjOpKind.Circularize;
        }

        private void RefreshOpSelection()
        {
            for (int i = 0; i < 10; i++)
                VectorResources.SetButtonStyle(_orbOpBgs[i], _orbOpLbls[i],
                    i == _selOrbitIdx ? VectorResources.AmberFill : VectorResources.Surface1,
                    i == _selOrbitIdx ? VectorResources.Amber : VectorResources.Line,
                    i == _selOrbitIdx ? VectorResources.Amber : VectorResources.Fg2);

            for (int i = 0; i < 5; i++)
                VectorResources.SetButtonStyle(_tgtOpBgs[i], _tgtOpLbls[i],
                    i == _selTargetIdx ? VectorResources.AmberFill : VectorResources.Surface1,
                    i == _selTargetIdx ? VectorResources.Amber : VectorResources.Line,
                    i == _selTargetIdx ? VectorResources.Amber : VectorResources.Fg2);

            MjOpKind kind = GetCurrentOpKind();
            _curAllowedTimeRefs = _mnv.GetAllowedTimeRefs(kind);
            if (_curAllowedTimeRefs.Length > 0)
            {
                bool found = false;
                for (int i = 0; i < _curAllowedTimeRefs.Length; i++)
                    if (_curAllowedTimeRefs[i] == _opParams.TimeRef) { found = true; break; }
                if (!found) _opParams.TimeRef = _curAllowedTimeRefs[0];
            }

            RefreshTimeSelectorUI();
            RefreshHohmannToggles();
            RefreshOpParamInputs();
        }

        private void RefreshTimeSelectorUI()
        {
            bool hasTs = _curAllowedTimeRefs.Length > 0;
            _tsHostGo.SetActive(hasTs);
            if (!hasTs) return;

            int shown = Math.Min(8, _curAllowedTimeRefs.Length);
            for (int i = 0; i < 8; i++)
            {
                bool vis = i < shown;
                _tsBgs[i].gameObject.SetActive(vis);
                if (!vis) continue;
                MjTimeRef tr = _curAllowedTimeRefs[i];
                bool sel = tr == _opParams.TimeRef;
                _tsLbls[i].text = MechJebManeuverBridge.ShortTimeRefLabel(tr);
                VectorResources.SetButtonStyle(_tsBgs[i], _tsLbls[i],
                    sel ? VectorResources.Fg : VectorResources.PanelBg,
                    sel ? VectorResources.Fg : VectorResources.Line,
                    sel ? VectorResources.WellBg : VectorResources.FgMuted);
            }

            bool needDelay = _opParams.TimeRef == MjTimeRef.XFromNow;
            bool needAlt = _opParams.TimeRef == MjTimeRef.Altitude;
            _tsValRowGo.SetActive(needDelay || needAlt);
            if (needDelay)
            {
                _tsValLbl.text = "DELAY FROM NOW (s / 5m / 2h)";
                if (!_tsValInp.isFocused) VectorResources.SetInputTextQuiet(_tsValInp, FormatCompactTime(_opParams.LeadTimeSec));
            }
            else if (needAlt)
            {
                _tsValLbl.text = "BURN AT ALTITUDE (km)";
                if (!_tsValInp.isFocused) VectorResources.SetInputTextQuiet(_tsValInp, _opParams.AtAltitudeKm.ToString("0.#", CultureInfo.InvariantCulture));
            }
        }

        private void RefreshHohmannToggles()
        {
            bool isHm = GetCurrentOpKind() == MjOpKind.Hohmann;
            _hohmannOptsGo.SetActive(isHm);
            if (!isHm) return;

            StyleToggle(_hmCapBg,  _hmCapLbl,  _opParams.Capture, VectorResources.Ok, VectorResources.OkFill);
            StyleToggle(_hmPlanBg, _hmPlanLbl, _opParams.Capture && _opParams.PlanCapture, VectorResources.Accent, VectorResources.AccentFill);
            StyleToggle(_hmCopBg,  _hmCopLbl,  _opParams.Coplanar, VectorResources.Amber, VectorResources.AmberFill);
            _hmRdvLbl.text = _opParams.Rendezvous ? "RENDEZVOUS" : "TRANSFER";
            StyleToggle(_hmRdvBg, _hmRdvLbl, _opParams.Rendezvous, VectorResources.Accent, VectorResources.AccentFill);
        }

        private void RefreshOpParamInputs()
        {
            MjOpKind kind = GetCurrentOpKind();
            bool showA = false, showB = false;
            float rowAY = kind == MjOpKind.Hohmann ? 130f : 106f;
            VectorResources.SetTopLeft(_paramRowAGo.GetComponent<RectTransform>(), 8f, rowAY, 404f, 22f);

            string hint = string.Empty;
            Vessel v = FlightGlobals.ActiveVessel;

            switch (kind)
            {
                case MjOpKind.Circularize:
                    hint = "Circularizes current orbit at selected burn time.";
                    break;
                case MjOpKind.ChangeAp:
                    showA = true;
                    _paramLblA.text = "NEW APOAPSIS (km)";
                    SetQuiet(_paramInpA, _opParams.NewApKm.ToString("0.#", CultureInfo.InvariantCulture));
                    hint = "Raises or lowers apoapsis above sea level.";
                    break;
                case MjOpKind.ChangePe:
                    showA = true;
                    _paramLblA.text = "NEW PERIAPSIS (km)";
                    SetQuiet(_paramInpA, _opParams.NewPeKm.ToString("0.#", CultureInfo.InvariantCulture));
                    hint = "Raises or lowers periapsis above sea level.";
                    break;
                case MjOpKind.ChangeBoth:
                    showA = true; showB = true;
                    _paramLblA.text = "NEW PERIAPSIS (km)";
                    _paramLblB.text = "NEW APOAPSIS (km)";
                    SetQuiet(_paramInpA, _opParams.NewPeKm.ToString("0.#", CultureInfo.InvariantCulture));
                    SetQuiet(_paramInpB, _opParams.NewApKm.ToString("0.#", CultureInfo.InvariantCulture));
                    hint = "Ellipticizes orbit to exact Pe & Ap in one impulse.";
                    break;
                case MjOpKind.ChangeInc:
                    showA = true;
                    _paramLblA.text = "NEW INCLINATION (°)";
                    SetQuiet(_paramInpA, _opParams.NewIncDeg.ToString("0.##", CultureInfo.InvariantCulture));
                    hint = "Changes equatorial inclination at selected AN/DN.";
                    break;
                case MjOpKind.ChangeSma:
                    showA = true;
                    _paramLblA.text = "NEW SEMI-MAJOR AXIS (km)";
                    SetQuiet(_paramInpA, _opParams.NewSmaKm.ToString("0.#", CultureInfo.InvariantCulture));
                    hint = "Sets orbital semi-major axis (from body center).";
                    break;
                case MjOpKind.ChangeEcc:
                    showA = true;
                    _paramLblA.text = "NEW ECCENTRICITY";
                    SetQuiet(_paramInpA, _opParams.NewEcc.ToString("0.###", CultureInfo.InvariantCulture));
                    hint = "0 = circular, < 1 = elliptic, > 1 = hyperbolic.";
                    break;
                case MjOpKind.ChangeLan:
                    showA = true;
                    _paramLblA.text = "NEW LAN (°)";
                    SetQuiet(_paramInpA, _opParams.TargetLonDeg.ToString("0.##", CultureInfo.InvariantCulture));
                    hint = "Shifts Longitude of Ascending Node (best when Inc > 10°).";
                    break;
                case MjOpKind.ChangeLon:
                    showA = true;
                    _paramLblA.text = "SURFACE LONGITUDE (°E)";
                    SetQuiet(_paramInpA, _opParams.TargetLonDeg.ToString("0.##", CultureInfo.InvariantCulture));
                    hint = "Adjusts ground-track longitude of apsis after 1 orbit.";
                    break;
                case MjOpKind.Resonant:
                    showA = true; showB = true;
                    _paramLblA.text = "PERIOD NUMERATOR (N)";
                    _paramLblB.text = "PERIOD DENOMINATOR (D)";
                    SetQuiet(_paramInpA, _opParams.ResonNum.ToString());
                    SetQuiet(_paramInpB, _opParams.ResonDen.ToString());
                    if (v?.orbit != null && _opParams.ResonDen > 0)
                    {
                        double newP = v.orbit.period * (_opParams.ResonNum / (double)_opParams.ResonDen);
                        hint = $"PERIOD {FormatCompactTime(v.orbit.period)} → {FormatCompactTime(newP)} ({_opParams.ResonNum}/{_opParams.ResonDen})";
                    }
                    else hint = "Sets orbital period ratio N/D for relay constellations.";
                    break;
                case MjOpKind.Hohmann:
                    if (_opParams.Rendezvous)
                    {
                        showA = true;
                        _paramLblA.text = "RENDEZVOUS LAG TIME (s)";
                        SetQuiet(_paramInpA, _opParams.LagTimeSec.ToString("0.#", CultureInfo.InvariantCulture));
                    }
                    hint = _opParams.Capture && _opParams.PlanCapture
                        ? "Plots 2-impulse transfer + insertion burn simultaneously."
                        : "Plots single-impulse intercept transfer.";
                    break;
                case MjOpKind.MatchPlanes:
                    hint = "Matches orbital plane with target in same SOI.";
                    break;
                case MjOpKind.MatchVelocity:
                    hint = "Kills relative velocity at closest approach or fixed time.";
                    break;
                case MjOpKind.CourseCorrection:
                    showA = true;
                    bool isBody = FlightGlobals.fetch?.VesselTarget is CelestialBody;
                    _paramLblA.text = isBody ? "APPROX FINAL PERIAPSIS (km)" : "CLOSEST APPROACH DIST (m)";
                    SetQuiet(_paramInpA, (isBody ? _opParams.FinalPeKm : _opParams.InterceptDistM).ToString("0.#", CultureInfo.InvariantCulture));
                    hint = "Minimizes ΔV for mid-course fine-tuning.";
                    break;
                case MjOpKind.LambertIntercept:
                    showA = true;
                    _paramLblA.text = "TRANSIT TIME (s / 30m / 2h)";
                    SetQuiet(_paramInpA, FormatCompactTime(_opParams.InterceptTimeSec));
                    hint = "Solves Lambert trajectory to intercept target at exact time.";
                    break;
            }

            _paramRowAGo.SetActive(showA);
            _paramRowBGo.SetActive(showB);
            _paramHintLbl.text = hint;
        }

        private void OnTimeParamChanged(string s)
        {
            if (_opParams.TimeRef == MjTimeRef.XFromNow)
            {
                if (TryParseDuration(s, out double sec)) _opParams.LeadTimeSec = Math.Max(0.0, sec);
            }
            else if (_opParams.TimeRef == MjTimeRef.Altitude)
            {
                if (TryParseDouble(s, out double km)) _opParams.AtAltitudeKm = Math.Max(1.0, km);
            }
        }

        private void OnParamAChanged(string s)
        {
            MjOpKind kind = GetCurrentOpKind();
            switch (kind)
            {
                case MjOpKind.ChangeAp:         if (TryParseDouble(s, out double ap))  _opParams.NewApKm = ap; break;
                case MjOpKind.ChangePe:
                case MjOpKind.ChangeBoth:       if (TryParseDouble(s, out double pe))  _opParams.NewPeKm = pe; break;
                case MjOpKind.ChangeInc:        if (TryParseDouble(s, out double inc)) _opParams.NewIncDeg = inc; break;
                case MjOpKind.ChangeSma:        if (TryParseDouble(s, out double sma)) _opParams.NewSmaKm = sma; break;
                case MjOpKind.ChangeEcc:        if (TryParseDouble(s, out double ecc)) _opParams.NewEcc = Math.Max(0.0, ecc); break;
                case MjOpKind.ChangeLan:
                case MjOpKind.ChangeLon:        if (TryParseDouble(s, out double lon)) _opParams.TargetLonDeg = lon; break;
                case MjOpKind.Resonant:         if (int.TryParse(s.Trim(), out int n)) { _opParams.ResonNum = Math.Max(1, n); RefreshOpParamInputs(); } break;
                case MjOpKind.Hohmann:          if (TryParseDouble(s, out double lag)) _opParams.LagTimeSec = lag; break;
                case MjOpKind.CourseCorrection:
                    if (TryParseDouble(s, out double cc))
                    {
                        if (FlightGlobals.fetch?.VesselTarget is CelestialBody) _opParams.FinalPeKm = cc;
                        else _opParams.InterceptDistM = Math.Max(0.0, cc);
                    }
                    break;
                case MjOpKind.LambertIntercept: if (TryParseDuration(s, out double dt)) _opParams.InterceptTimeSec = Math.Max(60.0, dt); break;
            }
        }

        private void OnParamBChanged(string s)
        {
            MjOpKind kind = GetCurrentOpKind();
            if (kind == MjOpKind.ChangeBoth && TryParseDouble(s, out double ap)) _opParams.NewApKm = ap;
            else if (kind == MjOpKind.Resonant && int.TryParse(s.Trim(), out int d)) { _opParams.ResonDen = Math.Max(1, d); RefreshOpParamInputs(); }
        }

        // =========================================================================
        // TWP PORKCHOP & SEAMLESS INTEGRATIONS
        // =========================================================================
        private void InitTwpBodiesIfNeeded()
        {
            if (_twpOrigins.Count > 0) return;
            _twpOrigins = TwpBridge.GetValidOriginBodies();
            if (_twpOrigins.Count == 0) return;

            // Auto-select current vessel's body (or HomeWorld in Tracking Station)
            CelestialBody prefOrigin = FlightGlobals.ActiveVessel?.mainBody ?? FlightGlobals.GetHomeBody();
            _twpOriginIdx = 0;
            for (int i = 0; i < _twpOrigins.Count; i++)
                if (_twpOrigins[i] == prefOrigin) { _twpOriginIdx = i; break; }

            RebuildTwpDestinations(preferActiveTarget: true);
            SyncTwpInitialParkingFromVessel();
            ResetTwpDefaultWindow();
        }

        private void RebuildTwpDestinations(bool preferActiveTarget)
        {
            CelestialBody orig = _twpOrigins.Count > 0 ? _twpOrigins[_twpOriginIdx] : null;
            _twpDests = TwpBridge.GetValidDestinations(orig);
            _twpDestIdx = 0;

            CelestialBody prefDest = null;
            if (preferActiveTarget)
                prefDest = FlightGlobals.fetch?.VesselTarget as CelestialBody;

            if (prefDest != null)
            {
                for (int i = 0; i < _twpDests.Count; i++)
                    if (_twpDests[i] == prefDest) { _twpDestIdx = i; break; }
            }
            else if (_twpDests.Count > 1 && orig != null)
            {
                // Pick nearest outer neighbor by default (e.g. Earth -> Mars, Kerbin -> Duna)
                for (int i = 0; i < _twpDests.Count; i++)
                    if (_twpDests[i].orbit.semiMajorAxis > orig.orbit.semiMajorAxis) { _twpDestIdx = i; break; }
            }

            _twpOriginLbl.text = orig != null ? orig.bodyName.ToUpperInvariant() : "--";
            CelestialBody dst = _twpDests.Count > 0 ? _twpDests[_twpDestIdx] : null;
            _twpDestLbl.text = dst != null ? dst.bodyName.ToUpperInvariant() : "--";

            if (dst != null)
            {
                double defArrKm = dst.atmosphere ? Math.Ceiling(dst.atmosphereDepth / 1000.0 + 30.0) : 100.0;
                SetQuiet(_twpArrAltInp, defArrKm.ToString("0", CultureInfo.InvariantCulture));
            }
        }

        private void SyncTwpInitialParkingFromVessel()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            CelestialBody orig = _twpOrigins.Count > 0 ? _twpOrigins[_twpOriginIdx] : null;
            if (v?.orbit != null && orig != null && v.mainBody == orig && v.situation == Vessel.Situations.ORBITING)
            {
                double altKm = Math.Max(20.0, (v.orbit.PeA + v.orbit.ApA) * 0.5 / 1000.0);
                SetQuiet(_twpParkAltInp, altKm.ToString("0", CultureInfo.InvariantCulture));
                SetQuiet(_twpParkIncInp, Math.Abs(v.orbit.inclination).ToString("0.0", CultureInfo.InvariantCulture));
            }
            else if (orig != null)
            {
                double defPark = orig.atmosphere ? Math.Ceiling(orig.atmosphereDepth / 1000.0 + 60.0) : 100.0;
                SetQuiet(_twpParkAltInp, defPark.ToString("0", CultureInfo.InvariantCulture));
                double defInc = v != null && v.mainBody == orig ? Math.Abs(v.latitude) : 0.0;
                SetQuiet(_twpParkIncInp, defInc.ToString("0.0", CultureInfo.InvariantCulture));
            }
        }

        private void ResetTwpDefaultWindow()
        {
            if (_twpOrigins.Count == 0 || _twpDests.Count == 0) return;
            double now = Planetarium.GetUniversalTime();
            TwpBridge.ComputeDefaultWindow(_twpOrigins[_twpOriginIdx], _twpDests[_twpDestIdx], now,
                out double dMin, out double dMax, out double tMin, out double tMax);
            double daySec = KSPUtil.dateTimeFormatter.Day;
            if (daySec < 1000.0) daySec = 86400.0;

            SetQuiet(_twpDepMinInp, "0");
            SetQuiet(_twpDepMaxInp, Math.Round((dMax - dMin) / daySec).ToString("0", CultureInfo.InvariantCulture));
            SetQuiet(_twpTrvMinInp, Math.Max(1.0, Math.Round(tMin / daySec)).ToString("0", CultureInfo.InvariantCulture));
            SetQuiet(_twpTrvMaxInp, Math.Max(2.0, Math.Round(tMax / daySec)).ToString("0", CultureInfo.InvariantCulture));
        }

        private void CycleTwpOrigin(int dir)
        {
            if (_twpOrigins.Count <= 1) return;
            _twpOriginIdx = (_twpOriginIdx + dir + _twpOrigins.Count) % _twpOrigins.Count;
            RebuildTwpDestinations(preferActiveTarget: false);
            SyncTwpInitialParkingFromVessel();
            ResetTwpDefaultWindow();
            StartTwpCalc();
        }

        private void CycleTwpDest(int dir)
        {
            if (_twpDests.Count <= 1) return;
            _twpDestIdx = (_twpDestIdx + dir + _twpDests.Count) % _twpDests.Count;
            _twpDestLbl.text = _twpDests[_twpDestIdx].bodyName.ToUpperInvariant();
            CelestialBody dst = _twpDests[_twpDestIdx];
            double defArrKm = dst.atmosphere ? Math.Ceiling(dst.atmosphereDepth / 1000.0 + 30.0) : 100.0;
            SetQuiet(_twpArrAltInp, defArrKm.ToString("0", CultureInfo.InvariantCulture));
            ResetTwpDefaultWindow();
            StartTwpCalc();
        }

        private void TriggerActivePorkchopCalc()
        {
            if (_xferMode == 0) StartTwpCalc();
            else if (_xferMode == 1) StartMjTransferCalc();
        }

        private void StartTwpCalc()
        {
            if (_twp == null || !_twp.IsInstalled || _twpOrigins.Count == 0 || _twpDests.Count == 0)
            {
                SetStatus("TWP NOT INSTALLED", true);
                return;
            }
            double now = Planetarium.GetUniversalTime();
            double daySec = KSPUtil.dateTimeFormatter.Day;
            if (daySec < 1000.0) daySec = 86400.0;

            TryParseDouble(_twpDepMinInp.text, out double dMinD);
            if (!TryParseDouble(_twpDepMaxInp.text, out double dMaxD) || dMaxD <= dMinD) dMaxD = dMinD + 365.0;
            if (!TryParseDouble(_twpTrvMinInp.text, out double tMinD) || tMinD <= 0.0) tMinD = 30.0;
            if (!TryParseDouble(_twpTrvMaxInp.text, out double tMaxD) || tMaxD <= tMinD) tMaxD = tMinD + 300.0;
            if (!TryParseDouble(_twpParkAltInp.text, out double pkKm) || pkKm <= 0.0) pkKm = 200.0;
            TryParseDouble(_twpParkIncInp.text, out double pkInc);
            if (!TryParseDouble(_twpArrAltInp.text, out double arKm) || arKm <= 0.0) arKm = 200.0;

            _twpAutoSelected = false;
            SetTwpCrosshairVisible(false);
            _twpProgGo.SetActive(true);
            _twpProgLbl.text = "COMPUTING 0%";

            _twp.StartPorkchop(
                _twpOrigins[_twpOriginIdx], _twpDests[_twpDestIdx],
                now + Math.Max(0.0, dMinD) * daySec,
                now + Math.Max(dMinD + 1.0, dMaxD) * daySec,
                tMinD * daySec, tMaxD * daySec,
                pkKm, pkInc, arKm, _twpIncludeCap);
            SetStatus("COMPUTING TWP PORKCHOP...", false);
        }

        private void SelectTwpPoint(int gx, int gy)
        {
            if (_twp == null || !_twp.IsReady) return;
            _twpSelX = Mathf.Clamp(gx, 0, TwpBridge.GridW - 1);
            _twpSelY = Mathf.Clamp(gy, 0, TwpBridge.GridH - 1);

            _twpSol = _twp.EvaluateGridPoint(_twpSelX, _twpSelY);
            UpdateTwpCrosshair(_twpSelX / (float)(TwpBridge.GridW - 1), _twpSelY / (float)(TwpBridge.GridH - 1));
            RefreshTwpSolutionUI();
            _twp.RefreshActiveOverlays(_twpSol);
        }

        private void UpdateTwpCrosshair(float nx, float ny)
        {
            SetTwpCrosshairVisible(true);
            float px = nx * 212f;
            float py = ny * 160f;
            _twpCrossH.anchoredPosition = new Vector2(0f, py);
            _twpCrossV.anchoredPosition = new Vector2(px, 0f);
            _twpCrossDot.anchoredPosition = new Vector2(px, py);
        }

        private void SetTwpCrosshairVisible(bool vis)
        {
            _twpCrossH.gameObject.SetActive(vis);
            _twpCrossV.gameObject.SetActive(vis);
            _twpCrossDot.gameObject.SetActive(vis);
        }

        private void RefreshTwpSolutionUI()
        {
            if (!_twpSol.Valid)
            {
                _twpTotDvLbl.text = "-- m/s";
                _twpSplitDvLbl.text = "EJ -- · CAP --";
                return;
            }

            double now = Planetarium.GetUniversalTime();
            double depIn = Math.Max(0.0, _twpSol.DepartureUT - now);
            _twpTotDvLbl.text = $"{_twpSol.DvTotal:N0} m/s";
            _twpSplitDvLbl.text = _twpSol.IncludeCapture
                ? $"EJ {_twpSol.DvEjection:N0} · CAP {_twpSol.DvInjection:N0}"
                : $"EJ {_twpSol.DvEjection:N0} · FLYBY";
            _twpDepLbl.text = $"DEP  +{FormatDaysHours(depIn)}";
            _twpTrvLbl.text = $"TRV  {FormatDaysHours(_twpSol.TravelTime)}";
            _twpAngLbl.text = $"PHS {_twpSol.PhaseAngleDeg:0.0}° · EJC {_twpSol.EjectionAngleDeg:0.0}°";
            _twpLanLbl.text = $"INC {_twpSol.EjectionIncDeg:0.1}° · LAN {_twpSol.EjectionLanDeg:0.1}°";

            Vessel v = FlightGlobals.ActiveVessel;
            bool canPlot = !_isTrackingStation && v?.orbit != null && v.mainBody == _twpSol.Origin && v.situation == Vessel.Situations.ORBITING;
            _twpHintLbl.text = canPlot
                ? "CREATE plots 3D node via MJ2"
                : "Pad/Track: + Alarm or → Launch";
        }

        private void RefreshTwpCapStyle()
        {
            _twpCapLbl.text = _twpIncludeCap ? "CAP" : "FLY";
            StyleToggle(_twpCapBg, _twpCapLbl, _twpIncludeCap, VectorResources.Ok, VectorResources.OkFill);
            _twpArrAltInp.interactable = _twpIncludeCap;
        }

        private void RefreshTwpOverlayBtns()
        {
            StyleToggle(_ovPhsBg, _ovPhsLbl, _twp != null && _twp.PhaseOverlayOn, VectorResources.Accent, VectorResources.AccentFill);
            StyleToggle(_ovEjcBg, _ovEjcLbl, _twp != null && _twp.EjectOverlayOn, VectorResources.Amber, VectorResources.AmberFill);
            StyleToggle(_ovOrbBg, _ovOrbLbl, _twp != null && _twp.OrbitOverlayOn, VectorResources.Ok, VectorResources.OkFill);
        }

        private void OnAddStockAlarm()
        {
            if (!_twpSol.Valid) { SetStatus("SELECT A WINDOW FIRST", true); return; }
            bool ok = TwpBridge.CreateStockAlarm(_twpSol, 3600.0);
            SetStatus(ok ? $"ALARM ADDED ({_twpSol.Origin.bodyName}→{_twpSol.Destination.bodyName})" : "ALARM CLOCK UNAVAILABLE", !ok);
        }

        private void OnSendWindowToLaunch()
        {
            if (!_twpSol.Valid) { SetStatus("SELECT A WINDOW FIRST", true); return; }
            if (_onSendToLaunch == null)
            {
                SetStatus("OPEN IN FLIGHT TO SEND TO LAUNCH", true);
                return;
            }
            _onSendToLaunch(_twpSol.EjectionIncDeg, _twpSol.EjectionLanDeg);
            SetStatus($"SENT INC {_twpSol.EjectionIncDeg:0.1}° · LAN {_twpSol.EjectionLanDeg:0.1}° → LAUNCH", false);
        }

        // =========================================================================
        // MJ2 ORBIT TRANSFER SUB-MODE
        // =========================================================================
        private void RefreshMjXfSubMode()
        {
            for (int i = 0; i < 3; i++)
                VectorResources.SetButtonStyle(_mjXfSubBgs[i], _mjXfSubLbls[i],
                    i == _mjXfSub ? VectorResources.AmberFill : VectorResources.Surface1,
                    i == _mjXfSub ? VectorResources.Amber : VectorResources.Line,
                    i == _mjXfSub ? VectorResources.Amber : VectorResources.Fg2);

            _mjXfPlotBoxGo.SetActive(_mjXfSub == 0);
            _mjXfMaxDayRowGo.SetActive(_mjXfSub == 1);
            _mjXfClassicRowGo.SetActive(_mjXfSub == 2);
        }

        private void RefreshMjXfToggles()
        {
            StyleToggle(_mjXfCapBg, _mjXfCapLbl, _opParams.IncludeCaptureBurn, VectorResources.Ok, VectorResources.OkFill);
            _mjXfWaitLbl.text = _opParams.WaitForPhaseAngle ? "WAIT FOR WINDOW" : "ASAP (HIGH ΔV)";
            StyleToggle(_mjXfWaitBg, _mjXfWaitLbl, _opParams.WaitForPhaseAngle, VectorResources.Accent, VectorResources.AccentFill);
        }

        private void StartMjTransferCalc()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            CelestialBody dst = FlightGlobals.fetch?.VesselTarget as CelestialBody;
            if (dst == null)
            {
                SetStatus("TARGET A PLANET FIRST", true);
                return;
            }
            if (_mjXfSub == 2)
            {
                SetStatus("CLASSIC READY — CLICK CREATE", false);
                return;
            }
            double daySec = KSPUtil.dateTimeFormatter.Day;
            if (daySec < 1000.0) daySec = 86400.0;
            if (!TryParseDouble(_mjXfMaxDayInp.text, out double maxD) || maxD <= 0.0) maxD = 365.0;

            _mjAutoSelected = false;
            _mjXfProgGo.SetActive(true);
            _mjXfProgLbl.text = "COMPUTING 0%";
            bool ok = _mnv.StartMjPorkchop(v, dst, _mjXfSub == 1, maxD * daySec, _opParams.IncludeCaptureBurn);
            SetStatus(_mnv.LastMessage, !ok);
        }

        private void RefreshMjSelectedReadout()
        {
            if (!_mnv.GetMjPorkchopPointInfo(_mjSelX, _mjSelY, out double dv, out double depUt, out double trv))
                return;
            _mjXfDvLbl.text = $"ΔV  {dv:N0} m/s";
            _mjXfDepLbl.text = $"DEPART  +{FormatDaysHours(Math.Max(0.0, depUt - Planetarium.GetUniversalTime()))}";
            _mjXfTrvLbl.text = $"TRANSIT {FormatDaysHours(trv)}";

            _mjXfCrossH.anchoredPosition = new Vector2(0f, (_mjSelY / 95f) * 162f);
            _mjXfCrossV.anchoredPosition = new Vector2((_mjSelX / 139f) * 212f, 0f);
        }

        private void RefreshMoonReturnInfo(Vessel v)
        {
            if (v?.mainBody == null)
            {
                _moonRetInfoLbl.text = "NO ACTIVE VESSEL";
                return;
            }
            CelestialBody parent = v.mainBody.referenceBody;
            if (parent == null || parent == v.mainBody || parent == Planetarium.fetch.Sun)
            {
                _moonRetInfoLbl.text = $"{v.mainBody.bodyName.ToUpperInvariant()} IS NOT A MOON";
                _moonRetWarnLbl.text = "Use WINDOW (TWP) or ORBIT XFER for interplanetary transfers.";
                return;
            }
            string atmoTxt = parent.atmosphere ? $"ATMO {parent.atmosphereDepth / 1000.0:0} km" : "AIRLESS";
            _moonRetInfoLbl.text = $"{v.mainBody.bodyName.ToUpperInvariant()} → {parent.bodyName.ToUpperInvariant()} ({atmoTxt})";
            _moonRetWarnLbl.text = v.orbit != null && v.orbit.eccentricity >= 0.2
                ? $"Warning: current eccentricity {v.orbit.eccentricity:0.00} (> 0.2); near-circular orbit recommended."
                : "Plots optimal moon-return ejection burn to target final periapsis.";
        }

        // =========================================================================
        // EXEC TAB & NODE QUEUE
        // =========================================================================
        private void RefreshExecControls()
        {
            StyleToggle(_exWarpBg, _exWarpLbl, _mnv.Autowarp, VectorResources.Ok, VectorResources.OkFill);
            StyleToggle(_exRcsBg,  _exRcsLbl,  _mnv.RcsOnly, VectorResources.Amber, VectorResources.AmberFill);
            StyleToggle(_exRollBg, _exRollLbl, _mnv.KillRollRotation, VectorResources.Accent, VectorResources.AccentFill);
            if (!_exLeadInp.isFocused) SetQuiet(_exLeadInp, _mnv.LeadTimeSec.ToString("0.#", CultureInfo.InvariantCulture));

            Vessel v = FlightGlobals.ActiveVessel;
            int curConic = v?.patchedConicRenderer != null ? (int)v.patchedConicRenderer.relativityMode : 0;
            for (int i = 0; i < 5; i++)
                VectorResources.SetButtonStyle(_conicBgs[i], _conicLbls[i],
                    i == curConic ? VectorResources.AccentFill : VectorResources.Surface1,
                    i == curConic ? VectorResources.Accent : VectorResources.Line,
                    i == curConic ? VectorResources.Accent : VectorResources.Fg2);
            _exConicNameLbl.text = v?.patchedConicRenderer != null
                ? ShortConicModeName(v.patchedConicRenderer.relativityMode)
                : "N/A";
            if (_exPatchValLbl != null && _mc != null)
                _exPatchValLbl.text = _mc.GetPatchLimit(v).ToString();

            if (_exUndoBg != null && _mc != null)
            {
                bool cu = _mc.CanUndo;
                bool cr = _mc.CanRedo;
                VectorResources.SetButtonStyle(_exUndoBg, _exUndoLbl,
                    cu ? VectorResources.Surface2 : VectorResources.WellBg, Color.clear,
                    cu ? VectorResources.Fg : VectorResources.FgDim);
                VectorResources.SetButtonStyle(_exRedoBg, _exRedoLbl,
                    cr ? VectorResources.Surface2 : VectorResources.WellBg, Color.clear,
                    cr ? VectorResources.Fg : VectorResources.FgDim);
            }
        }

        private void AdjustPatchLimit(int delta)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (_mc == null || !_mc.IsInstalled || v == null) return;
            int next = Mathf.Clamp(_mc.GetPatchLimit(v) + delta, 1, 20);
            _mc.SetPatchLimit(v, next);
            RefreshExecControls();
            SetStatus($"PATCH LIMIT → {next}", false);
        }

        private static string ShortConicModeName(PatchRendering.RelativityMode m)
        {
            switch (m)
            {
                case PatchRendering.RelativityMode.LOCAL_TO_BODIES: return "LOCAL";
                case PatchRendering.RelativityMode.LOCAL_AT_SOI_ENTRY_UT: return "SOI ENTRY";
                case PatchRendering.RelativityMode.LOCAL_AT_SOI_EXIT_UT: return "SOI EXIT";
                case PatchRendering.RelativityMode.RELATIVE: return "RELATIVE";
                case PatchRendering.RelativityMode.DYNAMIC: return "DYNAMIC";
                default: return m.ToString();
            }
        }

        private void SetConicMode(int mode)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v?.patchedConicRenderer == null) return;
            v.patchedConicRenderer.relativityMode = (PatchRendering.RelativityMode)Mathf.Clamp(mode, 0, 4);
            RefreshExecControls();
        }

        private string BuildQueueRowLabel(Vessel v, ManeuverNode n, int idx, double now, out Color rowCol)
        {
            double dv = n.GetBurnVector(n.patch ?? v.orbit).magnitude;
            string s = $"#{idx + 1} · T-{FormatCompactTime(Math.Max(0.0, n.UT - now))} · {dv:0.0} m/s";
            rowCol = idx == 0 ? VectorResources.Amber : VectorResources.Fg;

            if (_mc != null && _mc.IsInstalled)
            {
                var fb = _mc.GetFiniteBurnTelemetry(idx);
                if (fb.Valid)
                {
                    if (fb.ImpactWarning) { s += " · IMP!"; rowCol = VectorResources.Danger; }
                    else if (!fb.FuelSufficient) { s += " · FUEL!"; rowCol = VectorResources.Danger; }
                    else if (fb.GravLossDv >= 15.0) { s += $" · GL {fb.GravLossDv:0}"; }
                }
                var arr = _mc.GetArrivalTelemetry(idx);
                if (arr.Valid && arr.HasEncounter && !string.IsNullOrEmpty(arr.BodyName))
                {
                    string b = arr.BodyName.Length > 5 ? arr.BodyName.Substring(0, 5).ToUpperInvariant() : arr.BodyName.ToUpperInvariant();
                    s += $" · {b}";
                    if (rowCol != VectorResources.Danger) rowCol = VectorResources.Accent;
                }
            }
            return s;
        }

        private void RebuildNodeQueue(Vessel v, bool force)
        {
            var nodes = v?.patchedConicSolver?.maneuverNodes;
            int count = nodes != null ? nodes.Count : 0;
            if (!force && count == _lastQueueCount)
            {
                double now = Planetarium.GetUniversalTime();
                for (int i = 0; i < count && i < _queueRowLbls.Count; i++)
                {
                    _queueRowLbls[i].text = BuildQueueRowLabel(v, nodes[i], i, now, out Color rc);
                    _queueRowLbls[i].color = rc;
                }
                return;
            }

            _lastQueueCount = count;
            _queueRowLbls.Clear();
            for (int i = _queueContent.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(_queueContent.GetChild(i).gameObject);

            if (count == 0)
            {
                var empty = VectorResources.CreateUIObject("QEmpty", _queueContent);
                empty.AddComponent<LayoutElement>().preferredHeight = 28f;
                var l = VectorResources.CreateText("EL", empty.transform, "NO MANEUVER NODES SCHEDULED", 8.0f, VectorResources.FgMuted, TextAlignmentOptions.Center);
                VectorResources.Stretch(l.rectTransform);
                return;
            }

            double utNow = Planetarium.GetUniversalTime();
            for (int i = 0; i < count; i++)
            {
                int idx = i;
                ManeuverNode n = nodes[i];
                var row = VectorResources.CreatePanel("QRow_" + i, _queueContent, VectorResources.Surface1, Color.clear, 0f);
                row.gameObject.AddComponent<LayoutElement>().preferredHeight = 24f;

                string txt = BuildQueueRowLabel(v, n, i, utNow, out Color rowCol);
                var lbl = VectorResources.CreateText("QL", row.transform, txt,
                    7.6f, rowCol, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
                VectorResources.SetTopLeft(lbl.rectTransform, 6f, 2f, 272f, 20f);
                _queueRowLbls.Add(lbl);

                VectorResources.CreateButton("QW", row.transform, "WARP", 7.0f, () =>
                {
                    var cur = FlightGlobals.ActiveVessel?.patchedConicSolver?.maneuverNodes;
                    if (cur != null && idx < cur.Count && TimeWarp.fetch != null)
                    {
                        double lead = 0.0;
                        if (_mc != null && _mc.IsInstalled)
                        {
                            var fb = _mc.GetFiniteBurnTelemetry(idx);
                            if (fb.Valid && fb.PreBurnSec > 0.1) lead = fb.PreBurnSec;
                        }
                        TimeWarp.fetch.WarpTo(Math.Max(Planetarium.GetUniversalTime(), cur[idx].UT - lead - 60.0));
                    }
                }, out var wb, out _);
                VectorResources.SetTopLeft(wb.rectTransform, 282f, 3f, 44f, 18f);

                VectorResources.CreateButton("QT", row.transform, "TUNE", 7.0f, () => _onSelectTuneNode?.Invoke(idx), out var tb, out _);
                VectorResources.SetTopLeft(tb.rectTransform, 329f, 3f, 44f, 18f);

                VectorResources.CreateButton("QD", row.transform, "×", 9.5f, () =>
                {
                    var cur = FlightGlobals.ActiveVessel?.patchedConicSolver?.maneuverNodes;
                    if (cur != null && idx < cur.Count)
                    {
                        _mc?.RecordUndoBeforeEdit(idx);
                        cur[idx].RemoveSelf();
                        RebuildNodeQueue(FlightGlobals.ActiveVessel, true);
                    }
                }, out var db, out var dl);
                VectorResources.SetButtonStyle(db, dl, VectorResources.DangerFill, VectorResources.Line, VectorResources.Danger);
                VectorResources.SetTopLeft(db.rectTransform, 376f, 3f, 22f, 18f);
            }
        }

        // =========================================================================
        // FOOTER ACTIONS & LIVE SYNC
        // =========================================================================
        private void OnCreateClicked(bool execAfter)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (_isTrackingStation || v == null)
            {
                SetStatus("USE + ALARM IN TRACKING STATION", true);
                return;
            }

            // Commit any currently focused inputs before solving
            OnTimeParamChanged(_tsValInp.text);
            OnParamAChanged(_paramInpA.text);
            OnParamBChanged(_paramInpB.text);
            if (TryParseDouble(_moonRetPeInp.text, out double mrPe)) _opParams.MoonReturnPeKm = mrPe;

            bool ok;
            _mc?.RecordUndoBeforeEdit(0);
            if (_activeTab == 2 && _xferMode == 0)
            {
                ok = _mnv.PlotFromTwpSolution(v, _twpSol, _appendAfterLast, execAfter);
                SetStatus(_mnv.LastMessage, !ok);
            }
            else if (_activeTab == 2 && _xferMode == 1 && _mjXfSub != 2)
            {
                if (!TryParseDouble(_mjXfPeInp.text, out double peKm)) peKm = 200.0;
                ok = _mnv.PlotFromMjPorkchop(v, _mjSelX, _mjSelY, peKm, execAfter);
                SetStatus(_mnv.LastMessage, !ok);
            }
            else
            {
                MjOpKind kind = GetCurrentOpKind();
                ok = _mnv.ExecuteOperation(v, kind, _opParams, _appendAfterLast, execAfter);
                SetStatus(_mnv.LastMessage, !ok);
            }

            if (ok)
            {
                RefreshChainBar(v);
                RebuildNodeQueue(v, true);
                EvaluatePostTransferRelay(v);
            }
        }

        private void EvaluatePostTransferRelay(Vessel v)
        {
            ClearFooterRelay();
            if (_activeTab != 2 || _mc == null || !_mc.IsInstalled || _ftRelayBg == null) return;
            var nodes = v?.patchedConicSolver?.maneuverNodes;
            if (nodes == null || nodes.Count == 0) return;

            int lastIdx = nodes.Count - 1;
            var fb = _mc.GetFiniteBurnTelemetry(lastIdx);
            if (fb.Valid && (!fb.FuelSufficient || fb.ImpactWarning || fb.TotalBurnSec >= 240.0 || fb.GravLossDv >= 25.0))
            {
                _relayTargetMode = 2;
                _ftRelayLbl.text = "→ OPT BURN";
                VectorResources.SetButtonStyle(_ftRelayBg, _ftRelayLbl, VectorResources.AmberFill, Color.clear, VectorResources.Amber);
                _ftRelayBg.gameObject.SetActive(true);
                VectorResources.SetTopLeft(_statusLbl.rectTransform, 8f, 4f, 122f, 20f);
                return;
            }

            if (FlightGlobals.fetch?.VesselTarget is CelestialBody)
            {
                _relayTargetMode = 1;
                _ftRelayLbl.text = "→ REFINE";
                VectorResources.SetButtonStyle(_ftRelayBg, _ftRelayLbl, VectorResources.AccentFill, Color.clear, VectorResources.Accent);
                _ftRelayBg.gameObject.SetActive(true);
                VectorResources.SetTopLeft(_statusLbl.rectTransform, 8f, 4f, 122f, 20f);
            }
        }

        private void DeleteAllNodes()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v?.patchedConicSolver == null) return;
            if (v.patchedConicSolver.maneuverNodes.Count > 0)
                _mc?.RecordUndoBeforeEdit(0);
            while (v.patchedConicSolver.maneuverNodes.Count > 0)
                v.patchedConicSolver.maneuverNodes[0].RemoveSelf();
            SetStatus("ALL NODES CLEARED", false);
            RefreshChainBar(v);
            RebuildNodeQueue(v, true);
        }

        private void RefreshFooterButtons()
        {
            if (_ftClearBg == null || _ftCreateBg == null || _ftExecBg == null || _statusLbl == null) return;
            bool targetUsesClassic = _targetRoutePane == null || _targetRoutePane.ActiveMode == TargetRoutePane.ModeClassic;
            bool canNode = !_isTrackingStation && (_activeTab == 0 || _activeTab == 2 || (_activeTab == 1 && targetUsesClassic));
            _ftClearBg.gameObject.SetActive(!_isTrackingStation);
            _ftCreateBg.gameObject.SetActive(canNode);
            _ftExecBg.gameObject.SetActive(canNode);
            bool hasRelay = _ftRelayBg != null && _ftRelayBg.gameObject.activeSelf;
            VectorResources.SetTopLeft(_statusLbl.rectTransform, 8f, 4f, hasRelay ? 122f : (canNode ? 200f : 350f), 20f);
            VectorResources.SetTopLeft(_ftClearBg.rectTransform, canNode ? 212f : 378f, 5f, 50f, 18f);
            if (_activeTab == 2 && _xferMode == 0)
            {
                _ftCreateLbl.text = "PLOT NODE";
                _ftExecLbl.text = "PLOT & EXEC";
            }
            else
            {
                _ftCreateLbl.text = "CREATE";
                _ftExecLbl.text = "CREATE & EXEC";
            }
        }

        private void SyncLive(Vessel v, bool forceRebuild)
        {
            if (_activeTab == 0)
            {
                RefreshChainBar(v);
            }
            else if (_activeTab == 1)
            {
                if (_targetRoutePane != null && _targetRoutePane.ActiveMode != TargetRoutePane.ModeClassic)
                {
                    _targetRoutePane.SyncLive(v, forceRebuild);
                }
                else
                {
                    RefreshChainBar(v);
                    RefreshTargetHeader(v);
                    _targetRoutePane?.SyncLive(v, forceRebuild);
                }
            }
            else if (_activeTab == 2)
            {
                if (_xferMode == 0 && _twp != null && _twp.IsInstalled)
                {
                    if (_twp.IsRunning)
                    {
                        _twpProgGo.SetActive(true);
                        _twpProgLbl.text = $"COMPUTING {_twp.Progress}%";
                    }
                    else if (_twp.IsReady)
                    {
                        _twpProgGo.SetActive(false);
                        _twpPlotImg.texture = _twp.GetOrUploadTexture();
                        if (!_twpAutoSelected)
                        {
                            _twpAutoSelected = true;
                            SelectTwpPoint(_twp.BestX, _twp.BestY);
                            SetStatus($"TWP READY · BEST {_twp.MinDv:N0} m/s", false);
                        }
                    }
                    RefreshTwpOverlayBtns();
                    _twpSendLaunchBg.gameObject.SetActive(!_isTrackingStation && _onSendToLaunch != null);
                }
                else if (_xferMode == 1)
                {
                    CelestialBody dst = FlightGlobals.fetch?.VesselTarget as CelestialBody;
                    _mjXfTgtLbl.text = dst != null ? $"TARGET: {dst.bodyName.ToUpperInvariant()}" : "TARGET: SELECT PLANET";

                    if (_mnv.MjPorkchopRunning)
                    {
                        _mjXfProgGo.SetActive(true);
                        _mjXfProgLbl.text = $"COMPUTING {_mnv.MjPorkchopProgress}%";
                    }
                    else if (_mnv.MjPorkchopReady)
                    {
                        _mjXfProgGo.SetActive(false);
                        _mjXfPlotImg.texture = _mnv.GetMjPorkchopTexture(out int bx, out int by, out _);
                        if (!_mjAutoSelected)
                        {
                            _mjAutoSelected = true;
                            _mjSelX = bx; _mjSelY = by;
                            RefreshMjSelectedReadout();
                            SetStatus("MJ2 PORKCHOP READY", false);
                        }
                    }
                }
                else if (_xferMode == 2 && forceRebuild)
                {
                    RefreshMoonReturnInfo(v);
                }
            }
            else if (_activeTab == 3)
            {
                if (_execSubTab == 1 && _execBurnPane != null)
                {
                    _execBurnPane.SyncLive(v, forceRebuild);
                }
                else
                {
                    RefreshExecControls();
                    RebuildNodeQueue(v, forceRebuild);
                    RefreshTrimStrip();
                }
            }
        }

        private void RefreshChainBar(Vessel v)
        {
            int cnt = v?.patchedConicSolver != null ? v.patchedConicSolver.maneuverNodes.Count : 0;
            bool hasNodes = cnt > 0;
            _chainBtnGroup.SetActive(hasNodes);
            _chainInfoLbl.gameObject.SetActive(!hasNodes);

            if (hasNodes)
            {
                _chainAddLbl.text = $"+ AFTER #{cnt}";
                _chainRepLbl.text = $"REPLACE #{cnt}";
                StyleToggle(_chainAddBg, _chainAddLbl, _appendAfterLast, VectorResources.Accent, VectorResources.AccentFill);
                StyleToggle(_chainRepBg, _chainRepLbl, !_appendAfterLast, VectorResources.Amber, VectorResources.AmberFill);
                _chainCountLbl.text = cnt == 1 ? "1 NODE" : $"{cnt} NODES";
                _chainCountLbl.color = VectorResources.Amber;
            }
            else
            {
                if (v?.orbit != null)
                    _chainInfoLbl.text = $"CUR {v.orbit.PeA / 1000.0:0}×{v.orbit.ApA / 1000.0:0} km · INC {v.orbit.inclination:0.1}°";
                else
                    _chainInfoLbl.text = "NO ACTIVE FLIGHT ORBIT";
                _chainCountLbl.text = "0 NODES";
                _chainCountLbl.color = VectorResources.FgMuted;
            }
        }

        private void RefreshTargetHeader(Vessel v)
        {
            if (_tgtNameLbl == null || _tgtStatsLbl == null) return;
            var tgt = FlightGlobals.fetch?.VesselTarget;
            if (tgt == null || v?.orbit == null)
            {
                _tgtNameLbl.text = "NO TARGET SELECTED";
                _tgtStatsLbl.text = "INC --";
                return;
            }
            _tgtNameLbl.text = tgt.GetDisplayName().ToUpperInvariant();
            Orbit to = tgt.GetOrbit();
            if (to != null && to.referenceBody == v.orbit.referenceBody)
            {
                double relInc = Vector3d.Angle(v.orbit.GetOrbitNormal(), to.GetOrbitNormal());
                double dist = Vector3d.Distance(v.CoM, tgt.GetTransform().position);
                string dStr = dist < 1000.0 ? $"{dist:0} m" : (dist < 1e6 ? $"{dist / 1000.0:0.1} km" : $"{dist / 1e6:0.1} Mm");
                _tgtStatsLbl.text = $"INC {relInc:0.00}° · {dStr}";
            }
            else
            {
                _tgtStatsLbl.text = "DIFFERENT SOI";
            }
        }

        private void SetStatus(string msg, bool isErr)
        {
            if (_statusLbl == null) return;
            _statusLbl.text = string.IsNullOrEmpty(msg) ? "READY" : msg.ToUpperInvariant();
            _statusLbl.color = isErr ? VectorResources.Danger : VectorResources.Ok;
        }

        private static void StyleToggle(VectorRectGraphic bg, TextMeshProUGUI lbl, bool on, Color acc, Color fill)
        {
            VectorResources.SetButtonStyle(bg, lbl,
                on ? fill : VectorResources.Surface1,
                on ? acc : VectorResources.Line,
                on ? acc : VectorResources.FgMuted);
        }

        private static void SetQuiet(TMP_InputField inp, string val)
        {
            if (inp != null && !inp.isFocused) VectorResources.SetInputTextQuiet(inp, val);
        }

        private static bool TryParseDouble(string s, out double val)
        {
            val = 0.0;
            if (string.IsNullOrWhiteSpace(s)) return false;
            return double.TryParse(s.Replace(',', '.').Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out val);
        }

        private static bool TryParseDuration(string s, out double seconds)
        {
            seconds = 0.0;
            if (string.IsNullOrWhiteSpace(s)) return false;
            string t = s.Trim().ToLowerInvariant();
            if (TryParseDouble(t, out double raw)) { seconds = raw; return true; }

            double total = 0.0;
            bool any = false;
            double daySec = KSPUtil.dateTimeFormatter != null && KSPUtil.dateTimeFormatter.Day > 1000 ? KSPUtil.dateTimeFormatter.Day : 86400.0;
            int i = 0;
            while (i < t.Length)
            {
                while (i < t.Length && (t[i] == ' ' || t[i] == ',')) i++;
                int start = i;
                while (i < t.Length && (char.IsDigit(t[i]) || t[i] == '.' || t[i] == '-' || t[i] == '+')) i++;
                if (i == start) { i++; continue; }
                if (!double.TryParse(t.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out double num))
                    continue;
                double mult = 1.0;
                if (i < t.Length)
                {
                    char u = t[i++];
                    if (u == 'd') mult = daySec;
                    else if (u == 'h') mult = 3600.0;
                    else if (u == 'm') mult = 60.0;
                    else if (u == 'y') mult = daySec * 365.0;
                }
                total += num * mult;
                any = true;
            }
            seconds = total;
            return any;
        }

        private static string FormatCompactTime(double sec)
        {
            if (sec < 0.0) sec = 0.0;
            double daySec = KSPUtil.dateTimeFormatter != null && KSPUtil.dateTimeFormatter.Day > 1000 ? KSPUtil.dateTimeFormatter.Day : 86400.0;
            if (sec >= daySec)
            {
                int d = (int)(sec / daySec);
                int h = (int)((sec % daySec) / 3600.0);
                return $"{d}d {h}h";
            }
            if (sec >= 3600.0)
            {
                int h = (int)(sec / 3600.0);
                int m = (int)((sec % 3600.0) / 60.0);
                return $"{h}h {m:00}m";
            }
            if (sec >= 60.0)
            {
                int m = (int)(sec / 60.0);
                int s = (int)(sec % 60.0);
                return $"{m}m {s:00}s";
            }
            return $"{sec:0}s";
        }

        private static string FormatDaysHours(double sec)
        {
            double daySec = KSPUtil.dateTimeFormatter != null && KSPUtil.dateTimeFormatter.Day > 1000 ? KSPUtil.dateTimeFormatter.Day : 86400.0;
            int d = (int)(sec / daySec);
            int h = (int)((sec % daySec) / 3600.0);
            return $"{d}d {h:00}h";
        }

        private sealed class PorkchopPointerProxy : MonoBehaviour, IPointerDownHandler, IDragHandler
        {
            public Action<float, float> OnNormalizedSelect;
            private RectTransform _rt;

            private void Awake() => _rt = GetComponent<RectTransform>();

            public void OnPointerDown(PointerEventData eventData) => Pick(eventData);
            public void OnDrag(PointerEventData eventData) => Pick(eventData);

            private void Pick(PointerEventData ed)
            {
                if (_rt == null || OnNormalizedSelect == null) return;
                if (RectTransformUtility.ScreenPointToLocalPointInRectangle(_rt, ed.position, ed.pressEventCamera, out Vector2 local))
                {
                    Rect r = _rt.rect;
                    float nx = Mathf.Clamp01((local.x - r.xMin) / Mathf.Max(1f, r.width));
                    float ny = Mathf.Clamp01((local.y - r.yMin) / Mathf.Max(1f, r.height));
                    OnNormalizedSelect(nx, ny);
                }
            }
        }
    }
}
