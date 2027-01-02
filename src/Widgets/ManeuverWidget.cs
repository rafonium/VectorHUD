using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VectorHUD.Core;
using VectorHUD.Integrations;
using VectorHUD.Rendering;
using VectorHUD.Windowing;

namespace VectorHUD.Widgets
{
    /// <summary>
    /// Ultra-slim 3-section Maneuver & Delta-V module + Native Node Editor TUNE Wing (DESIGN_GUIDE.md):
    /// - Section 1 (136px): DYN|VAC|ASL + compact KSP Planner trigger, Stage ΔV, margin bar, Total ΔV, TWR, burn.
    /// - Section 2 (166px): AUTO-HIDES completely when no Maneuver Node exists (core shrinks cleanly to 136px, 0px shift!),
    ///   uses MechJeb2 multi-stage BurnTime when available, shows live node count (#1/N) and Trajectories deorbit err.
    /// - Section 3 (Wing 172px): Full Node Editor — decade slider (0.01..1k), direct PRO/NML/RAD inputs,
    ///   multi-node switcher (< #1/N >) + MRG (merge next), ±1 ORB, ±Δt fine time shift, and SNAP (AP|PE|AN|DN).
    /// - Delegates full 4-tab planning (18 MJ2 ops + TWP Porkchop + Executor) to FlightPlannerPopup.
    /// </summary>
    public sealed class ManeuverWidget
    {
        public WidgetFrame Frame { get; }

        private readonly MechJebBridge _mj;
        private readonly MechJebManeuverBridge _mnvBridge;
        private readonly Action _onOpenPlanner;
        private readonly Action _onOpenReentry;
        private readonly Action _onOpenTargetRoute;
        private readonly Action _onOpenExecBurn;
        private readonly TrajectoriesBridge _trj;
        private readonly MoarConicsBridge _mc;
        private readonly VesselDeltaVProvider _dv;
        private readonly ZeroAllocFormatter _fmt = new ZeroAllocFormatter(48);

        private const float Sec1Width = 148f;
        private const float Sec2Width = 174f;
        private const float CoreHeight = 112f;
        private const float TuneWidth = 180f;

        // Section 1 (pinned to right edge — stationary with 0px shift when node appears!)
        private RectTransform _sec1Rt;
        private int _atmoMode; // 0=DYN, 1=VAC, 2=ASL
        private readonly VectorRectGraphic[] _atmoBgs = new VectorRectGraphic[3];
        private readonly TextMeshProUGUI[] _atmoLbls = new TextMeshProUGUI[3];
        private VectorRectGraphic _plannerBg;
        private TextMeshProUGUI _totKeyLbl, _stageDvLbl, _atmoTag, _totalDvLbl, _twrLbl, _stageBurnLbl;
        private VectorRectGraphic _marginBar;

        // Section 2 (Auto-hides completely when no node; slides out leftward cleanly!)
        private GameObject _nodePaneObj;
        private VectorRectGraphic _warpBg, _delBg, _subLineBg;
        private TextMeshProUGUI _nodePhaseLbl, _tNodeLbl, _nodeDvLbl, _burnTimeLbl, _startInLbl, _postDvLbl, _trjErrLbl;
        private VectorRectGraphic _execBg, _tuneBg;
        private TextMeshProUGUI _execLbl, _tuneLbl;
        private int _subLineActionKind; // 0=None, 1=Reentry, 2=TargetRoute, 3=ExecBurn

        // Map View zero-GC micro-tags (FUEL OUT / IMPACT / PREVIEW)
        private readonly Transform _canvasRoot;
        private RectTransform _tagFuelRt, _tagImpRt, _tagPrevRt;
        private GameObject _tagFuelGo, _tagImpGo, _tagPrevGo;

        // Section 3 (Left-expand TUNE Wing — 180x112)
        private int _stepExp; // -2..3
        private int _tuneNodeIdx;
        private Slider _stepSlider;
        private TextMeshProUGUI _stepValLbl, _tuneNodeIdxLbl;
        private VectorRectGraphic _tuneDnBg, _tuneUpBg, _tuneClsBg, _tunePrevBg, _tuneNextBg, _tuneMrgBg;
        private VectorRectGraphic _tuneUndoBg, _tuneRedoBg;
        private TextMeshProUGUI _tuneUndoLbl, _tuneRedoLbl;
        private TMP_InputField _proInp, _nmlInp, _radInp;

        private bool _lastHasNode = false;
        private float _lastMarginEnd = -1f;
        private float _nextPoll;

        public ManeuverWidget(
            Transform canvasRoot,
            MechJebBridge mj,
            MechJebManeuverBridge mnvBridge,
            Action onOpenPlanner,
            TrajectoriesBridge trj = null,
            MoarConicsBridge mc = null,
            VesselDeltaVProvider dv = null,
            Action onOpenReentry = null,
            Action onOpenTargetRoute = null,
            Action onOpenExecBurn = null)
        {
            _canvasRoot = canvasRoot;
            _mj = mj;
            _mnvBridge = mnvBridge;
            _onOpenPlanner = onOpenPlanner;
            _onOpenReentry = onOpenReentry;
            _onOpenTargetRoute = onOpenTargetRoute;
            _onOpenExecBurn = onOpenExecBurn;
            _trj = trj;
            _mc = mc;
            _dv = dv;

            Frame = WidgetFrame.Create(
                "maneuver", canvasRoot,
                CornerAnchor.BottomRight,
                Sec1Width, CoreHeight,
                WingExpandDir.Left, TuneWidth, 0f, wingAlignEnd: true);

            BuildSection1();
            BuildSection2();
            BuildTuneWing();
            BuildMapMicroTags();
            SetAtmoMode(0);
            ApplyNodePresenceLayout(false);
        }

        private void BuildSection1()
        {
            var sec1Go = VectorResources.CreateUIObject("Sec1Pane", Frame.ContentRect);
            _sec1Rt = sec1Go.GetComponent<RectTransform>();
            VectorResources.SetTopLeft(_sec1Rt, 0f, 0f, Sec1Width, CoreHeight);
            Transform root = sec1Go.transform;

            string[] modes = { "DYN", "VAC", "ASL" };
            for (int i = 0; i < 3; i++)
            {
                int m = i;
                VectorResources.CreateButton("Atmo_" + modes[i], root, modes[i], 7.5f, () => SetAtmoMode(m), out _atmoBgs[i], out _atmoLbls[i]);
                VectorResources.SetTopLeft(_atmoBgs[i].rectTransform, 8f + i * 34f, 6f, 33f, 18f);
            }

            // Compact KSP 6-Spoke Maneuver Planner Pure-Vector Icon Trigger (Amber) -> opens FMC:ORBIT
            VectorResources.CreateIconButton("PlannerBtn", root, VectorGlyphType.ManeuverNode, OpenPlanner, out _plannerBg);
            VectorResources.SetIconButtonStyle(_plannerBg, null, VectorResources.Surface1, Color.clear, VectorResources.Amber);
            VectorResources.SetTopLeft(_plannerBg.rectTransform, 118f, 6f, 22f, 18f);

            _stageDvLbl = VectorResources.CreateText("StageDv", root, "0 m/s", 14.5f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(_stageDvLbl.rectTransform, 8f, 27f, 100f, 24f);

            _atmoTag = VectorResources.CreateText("AtmoTag", root, "VAC", 7.8f, VectorResources.FgMuted, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(_atmoTag.rectTransform, 108f, 31f, 32f, 18f);

            _marginBar = VectorResources.CreatePanel("MarginBar", root, new Color(1f, 1f, 1f, 0.12f), Color.clear, 0f);
            _marginBar.UseProgressFill = true;
            _marginBar.ProgressColor = VectorResources.Amber;
            VectorResources.SetTopLeft(_marginBar.rectTransform, 8f, 55f, 132f, 3f);

            _totKeyLbl = VectorResources.CreateText("TotK", root, "TOTAL", 7.5f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(_totKeyLbl.rectTransform, 8f, 65f, 44f, 16f);
            _totalDvLbl = VectorResources.CreateText("TotalDv", root, "0 m/s", 9.2f, VectorResources.Fg, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            VectorResources.SetTopLeft(_totalDvLbl.rectTransform, 52f, 65f, 88f, 16f);

            _twrLbl = VectorResources.CreateText("TwrLbl", root, "TWR 0.00", 8.5f, VectorResources.Fg, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(_twrLbl.rectTransform, 8f, 87f, 74f, 16f);
            _stageBurnLbl = VectorResources.CreateText("StageBurn", root, "00m00s", 8.5f, VectorResources.Fg2, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            VectorResources.SetTopLeft(_stageBurnLbl.rectTransform, 82f, 87f, 58f, 16f);
        }

        private void BuildSection2()
        {
            Transform root = Frame.ContentRect;

            _nodePaneObj = VectorResources.CreateUIObject("NodePane", root);
            VectorResources.SetTopLeft(_nodePaneObj.GetComponent<RectTransform>(), 0f, 0f, Sec2Width, CoreHeight);

            _nodePhaseLbl = VectorResources.CreateText("NPhase", _nodePaneObj.transform, "NODE #1 · RDY", 7.5f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_nodePhaseLbl.rectTransform, 8f, 6f, 92f, 16f);
            _tNodeLbl = VectorResources.CreateText("TNode", _nodePaneObj.transform, "T-00m00s", 8.8f, VectorResources.Fg, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            VectorResources.SetTopLeft(_tNodeLbl.rectTransform, 98f, 6f, 68f, 16f);

            _nodeDvLbl = VectorResources.CreateText("NodeDv", _nodePaneObj.transform, "0.0 m/s", 14.2f, VectorResources.Amber, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(_nodeDvLbl.rectTransform, 8f, 25f, 112f, 24f);
            _burnTimeLbl = VectorResources.CreateText("BurnT", _nodePaneObj.transform, "0.0s", 8.5f, VectorResources.Fg2, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(_burnTimeLbl.rectTransform, 118f, 29f, 48f, 18f);

            _startInLbl = VectorResources.CreateText("StartIn", _nodePaneObj.transform, "IN -00m00s", 8.0f, VectorResources.Fg2, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(_startInLbl.rectTransform, 8f, 52f, 88f, 15f);
            _postDvLbl = VectorResources.CreateText("PostDv", _nodePaneObj.transform, "+0", 8.4f, VectorResources.Ok, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            VectorResources.SetTopLeft(_postDvLbl.rectTransform, 96f, 52f, 70f, 15f);

            // Context auto-hiding clickable action strip (Reentry / Impact / Fuel Short / Encounter / Long Burn)
            VectorResources.CreateButton("TrjErrBtn", _nodePaneObj.transform, "", 7.4f, OnSubLineClicked, out _subLineBg, out _trjErrLbl);
            VectorResources.SetButtonStyle(_subLineBg, _trjErrLbl, Color.clear, Color.clear, VectorResources.Ok);
            _trjErrLbl.alignment = TextAlignmentOptions.MidlineLeft;
            _trjErrLbl.overflowMode = TextOverflowModes.Ellipsis;
            VectorResources.Stretch(_trjErrLbl.rectTransform, 2f, 0f, 2f, 0f);
            VectorResources.SetTopLeft(_subLineBg.rectTransform, 6f, 68f, 162f, 15f);
            _subLineBg.gameObject.SetActive(false);

            VectorResources.CreateButton("WarpNode", _nodePaneObj.transform, "WARP", 7.5f, WarpToNextNode, out _warpBg, out _);
            VectorResources.SetTopLeft(_warpBg.rectTransform, 8f, 86f, 42f, 20f);

            VectorResources.CreateButton("ExecNode", _nodePaneObj.transform, "EXEC", 7.5f, ToggleExecNode, out _execBg, out _execLbl);
            VectorResources.SetButtonStyle(_execBg, _execLbl, VectorResources.AmberFill, Color.clear, VectorResources.Amber);
            VectorResources.SetTopLeft(_execBg.rectTransform, 53f, 86f, 42f, 20f);

            VectorResources.CreateButton("TuneNode", _nodePaneObj.transform, "TUNE", 7.5f, ToggleTuneWing, out _tuneBg, out _tuneLbl);
            VectorResources.SetTopLeft(_tuneBg.rectTransform, 98f, 86f, 44f, 20f);

            VectorResources.CreateButton("DelNode", _nodePaneObj.transform, "×", 10.5f, DeleteFirstNode, out _delBg, out _);
            VectorResources.SetTopLeft(_delBg.rectTransform, 145f, 86f, 21f, 20f);
        }

        private void BuildTuneWing()
        {
            Transform w = Frame.WingRect;

            // Row 1 (y=5..21): Close × (left edge, matches left-expand) + Step decade slider (- [===] + val)
            VectorResources.CreateButton("ClsTune", w, "×", 10.5f, () => SetTuneOpen(false), out _tuneClsBg, out var clLbl);
            VectorResources.SetButtonStyle(_tuneClsBg, clLbl, Color.clear, Color.clear, VectorResources.FgMuted);
            VectorResources.SetTopLeft(_tuneClsBg.rectTransform, 6f, 5f, 16f, 16f);

            VectorResources.CreateButton("StDn", w, "-", 10f, () => SetStepExp(_stepExp - 1), out _tuneDnBg, out _);
            VectorResources.SetTopLeft(_tuneDnBg.rectTransform, 24f, 5f, 16f, 16f);

            var slGo = VectorResources.CreateUIObject("StepSl", w);
            VectorResources.SetTopLeft(slGo.GetComponent<RectTransform>(), 43f, 9f, 82f, 8f);
            var tr = VectorResources.CreatePanel("T", slGo.transform, VectorResources.Surface2, Color.clear, 0f, true);
            VectorResources.Stretch(tr.rectTransform, 0f, 2f, 0f, 2f);
            var ha = VectorResources.CreateUIObject("H", slGo.transform);
            VectorResources.Stretch(ha.GetComponent<RectTransform>());
            var hi = VectorResources.CreatePanel("Knob", ha.transform, VectorResources.Accent, Color.clear, 0f, true);
            hi.rectTransform.sizeDelta = new Vector2(6f, 10f);

            _stepSlider = slGo.AddComponent<Slider>();
            _stepSlider.minValue = -2; _stepSlider.maxValue = 3; _stepSlider.wholeNumbers = true; _stepSlider.value = 0;
            _stepSlider.handleRect = hi.rectTransform;
            _stepSlider.onValueChanged.AddListener(v => SetStepExp(Mathf.RoundToInt(v)));

            VectorResources.CreateButton("StUp", w, "+", 10f, () => SetStepExp(_stepExp + 1), out _tuneUpBg, out _);
            VectorResources.SetTopLeft(_tuneUpBg.rectTransform, 128f, 5f, 16f, 16f);

            _stepValLbl = VectorResources.CreateText("StVal", w, "1", 8.0f, VectorResources.Accent, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(_stepValLbl.rectTransform, 146f, 6f, 28f, 14f);

            // Rows 2-4 (y=24..75): Direct PRO / NML / RAD tuning
            _proInp = BuildTuneAxisRow(w, "PRO", VectorResources.Ok,     24f, d => NudgeNode(0, d), s => SetNodeAxis(0, s));
            _nmlInp = BuildTuneAxisRow(w, "NML", VectorResources.Normal, 42f, d => NudgeNode(1, d), s => SetNodeAxis(1, s));
            _radInp = BuildTuneAxisRow(w, "RAD", VectorResources.Radial, 60f, d => NudgeNode(2, d), s => SetNodeAxis(2, s));

            // Row 5 (y=79..93): Time shift (-o / -t / +t / +o) + Multi-node switcher + MRG
            VectorResources.CreateButton("OrbPrev", w, "-o", 7.2f, () => ShiftNodeOrbit(-1), out var opBg, out _);
            VectorResources.SetTopLeft(opBg.rectTransform, 6f, 79f, 22f, 15f);

            VectorResources.CreateButton("TimPrev", w, "-t", 7.2f, () => ShiftNodeSeconds(-1), out var tpBg, out _);
            VectorResources.SetTopLeft(tpBg.rectTransform, 30f, 79f, 22f, 15f);

            VectorResources.CreateButton("TimNext", w, "+t", 7.2f, () => ShiftNodeSeconds(1), out var tnBg, out _);
            VectorResources.SetTopLeft(tnBg.rectTransform, 54f, 79f, 22f, 15f);

            VectorResources.CreateButton("OrbNext", w, "+o", 7.2f, () => ShiftNodeOrbit(1), out var onBg, out _);
            VectorResources.SetTopLeft(onBg.rectTransform, 78f, 79f, 22f, 15f);

            VectorResources.CreateButton("NdPrev", w, "<", 7.4f, () => CycleTuneNode(-1), out _tunePrevBg, out _);
            VectorResources.SetTopLeft(_tunePrevBg.rectTransform, 103f, 79f, 13f, 15f);

            _tuneNodeIdxLbl = VectorResources.CreateText("NdIdx", w, "#1", 7.2f, VectorResources.Fg2, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.SetTopLeft(_tuneNodeIdxLbl.rectTransform, 117f, 79f, 22f, 15f);

            VectorResources.CreateButton("NdNext", w, ">", 7.4f, () => CycleTuneNode(1), out _tuneNextBg, out _);
            VectorResources.SetTopLeft(_tuneNextBg.rectTransform, 140f, 79f, 13f, 15f);

            VectorResources.CreateButton("NdMrg", w, "M", 7.2f, MergeSelectedWithNext, out _tuneMrgBg, out var mrgLbl);
            VectorResources.SetButtonStyle(_tuneMrgBg, mrgLbl, VectorResources.AmberFill, Color.clear, VectorResources.Amber);
            VectorResources.SetTopLeft(_tuneMrgBg.rectTransform, 155f, 79f, 19f, 15f);

            // Row 6 (y=96..109): SNAP AP | PE | AN | DN (+ U/R Undo/Redo when MoarConics active)
            string[] snaps = { "AP", "PE", "AN", "DN" };
            bool hasMc = _mc != null && _mc.IsInstalled;
            if (hasMc)
            {
                for (int i = 0; i < 4; i++)
                {
                    int snapKind = i;
                    VectorResources.CreateButton("Sn_" + snaps[i], w, snaps[i], 6.8f, () => SnapSelectedNode(snapKind), out var sb, out _);
                    VectorResources.SetTopLeft(sb.rectTransform, 6f + i * 30f, 96f, 28f, 13f);
                }

                VectorResources.CreateButton("McUndo", w, "U", 7.0f, () =>
                {
                    if (_mc.PerformUndo()) RefreshTuneMultiNodeControls();
                }, out _tuneUndoBg, out _tuneUndoLbl);
                VectorResources.SetTopLeft(_tuneUndoBg.rectTransform, 128f, 96f, 22f, 13f);

                VectorResources.CreateButton("McRedo", w, "R", 7.0f, () =>
                {
                    if (_mc.PerformRedo()) RefreshTuneMultiNodeControls();
                }, out _tuneRedoBg, out _tuneRedoLbl);
                VectorResources.SetTopLeft(_tuneRedoBg.rectTransform, 152f, 96f, 22f, 13f);
            }
            else
            {
                var snL = VectorResources.CreateText("SnL", w, "SNAP", 6.8f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
                VectorResources.SetTopLeft(snL.rectTransform, 6f, 96f, 32f, 13f);

                for (int i = 0; i < 4; i++)
                {
                    int snapKind = i;
                    VectorResources.CreateButton("Sn_" + snaps[i], w, snaps[i], 7.0f, () => SnapSelectedNode(snapKind), out var sb, out _);
                    VectorResources.SetTopLeft(sb.rectTransform, 40f + i * 34f, 96f, 32f, 13f);
                }
            }
        }

        private TMP_InputField BuildTuneAxisRow(Transform parent, string tag, Color col, float y, Action<int> onNudge, Action<string> onSet)
        {
            var l = VectorResources.CreateText("L_" + tag, parent, tag, 7.5f, col, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(l.rectTransform, 6f, y, 25f, 16f);

            VectorResources.CreateButton("M_" + tag, parent, "-", 10f, () => onNudge(-1), out var mBg, out _);
            VectorResources.SetTopLeft(mBg.rectTransform, 32f, y, 18f, 16f);

            var inp = VectorResources.CreateInputField("I_" + tag, parent, "+0.0", "0", 8.4f, TMP_InputField.ContentType.DecimalNumber, TextAlignmentOptions.Center);
            VectorResources.SetTopLeft(inp.GetComponent<RectTransform>(), 52f, y, 102f, 16f);
            inp.onEndEdit.AddListener(s => onSet(s));

            VectorResources.CreateButton("P_" + tag, parent, "+", 10f, () => onNudge(1), out var pBg, out _);
            VectorResources.SetTopLeft(pBg.rectTransform, 156f, y, 18f, 16f);
            return inp;
        }

        public void OpenPlanner() => _onOpenPlanner?.Invoke();

        public void SelectTuneNode(int index)
        {
            _tuneNodeIdx = Math.Max(0, index);
            if (!Frame.IsWingOpen) SetTuneOpen(true);
            RefreshTuneMultiNodeControls();
        }

        private void SetAtmoMode(int m)
        {
            _atmoMode = m;
            for (int i = 0; i < 3; i++)
                VectorResources.SetSegmentedStyle(_atmoBgs[i], _atmoLbls[i], i == m);
        }

        private void SetStepExp(int e)
        {
            _stepExp = Mathf.Clamp(e, -2, 3);
            if (_stepSlider != null && Mathf.RoundToInt(_stepSlider.value) != _stepExp)
                _stepSlider.SetValueWithoutNotify(_stepExp);
            _stepValLbl.text = _stepExp < 0 ? Math.Pow(10, _stepExp).ToString("0.##") : (_stepExp >= 3 ? "1k" : Math.Pow(10, _stepExp).ToString("0"));
        }

        private void ToggleTuneWing() => SetTuneOpen(!Frame.IsWingOpen);

        private void SetTuneOpen(bool open)
        {
            Frame.SetWingOpen(open);
            VectorResources.SetButtonStyle(_tuneBg, _tuneLbl,
                open ? VectorResources.AccentFill : VectorResources.Surface1,
                open ? VectorResources.Accent : VectorResources.Line,
                open ? VectorResources.Accent : VectorResources.Fg2);
            if (_mc != null && _mc.IsInstalled)
                _mc.ActiveGhostNodeIndex = open ? _tuneNodeIdx : 0;
            if (open) RefreshTuneMultiNodeControls();
        }

        private ManeuverNode GetFirstNode()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v?.patchedConicSolver == null || v.patchedConicSolver.maneuverNodes.Count == 0) return null;
            return v.patchedConicSolver.maneuverNodes[0];
        }

        private ManeuverNode GetSelectedTuneNode()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            var nodes = v?.patchedConicSolver?.maneuverNodes;
            if (nodes == null || nodes.Count == 0) return null;
            _tuneNodeIdx = Mathf.Clamp(_tuneNodeIdx, 0, nodes.Count - 1);
            return nodes[_tuneNodeIdx];
        }

        private void CycleTuneNode(int dir)
        {
            var nodes = FlightGlobals.ActiveVessel?.patchedConicSolver?.maneuverNodes;
            if (nodes == null || nodes.Count <= 1) return;
            _tuneNodeIdx = (_tuneNodeIdx + dir + nodes.Count) % nodes.Count;
            if (_mc != null && _mc.IsInstalled && Frame.IsWingOpen)
                _mc.ActiveGhostNodeIndex = _tuneNodeIdx;
            RefreshTuneMultiNodeControls();
        }

        private void RefreshTuneMultiNodeControls()
        {
            var nodes = FlightGlobals.ActiveVessel?.patchedConicSolver?.maneuverNodes;
            int cnt = nodes != null ? nodes.Count : 0;
            _tuneNodeIdx = cnt > 0 ? Mathf.Clamp(_tuneNodeIdx, 0, cnt - 1) : 0;

            bool multi = cnt > 1;
            _tunePrevBg.gameObject.SetActive(multi);
            _tuneNextBg.gameObject.SetActive(multi);
            _tuneMrgBg.gameObject.SetActive(multi && _tuneNodeIdx < cnt - 1);
            _tuneNodeIdxLbl.text = cnt > 1 ? $"#{_tuneNodeIdx + 1}/{cnt}" : "#1";

            if (_tuneUndoBg != null && _mc != null)
            {
                bool cu = _mc.CanUndo;
                bool cr = _mc.CanRedo;
                VectorResources.SetButtonStyle(_tuneUndoBg, _tuneUndoLbl,
                    cu ? VectorResources.AccentFill : VectorResources.WellBg,
                    cu ? VectorResources.Accent : VectorResources.LineSoft,
                    cu ? VectorResources.Accent : VectorResources.FgDim);
                VectorResources.SetButtonStyle(_tuneRedoBg, _tuneRedoLbl,
                    cr ? VectorResources.AccentFill : VectorResources.WellBg,
                    cr ? VectorResources.Accent : VectorResources.LineSoft,
                    cr ? VectorResources.Accent : VectorResources.FgDim);
            }
        }

        private void NudgeNode(int axis, int dir)
        {
            ManeuverNode n = GetSelectedTuneNode();
            if (n == null) return;
            _mc?.RecordUndoBeforeEdit(_tuneNodeIdx);
            double delta = dir * Math.Pow(10.0, _stepExp);
            Vector3d d = n.DeltaV;
            if (axis == 0) d.z += delta;      // Prograde
            else if (axis == 1) d.y += delta; // Normal
            else d.x += delta;                // Radial
            n.OnGizmoUpdated(d, n.UT);
        }

        private void SetNodeAxis(int axis, string txt)
        {
            ManeuverNode n = GetSelectedTuneNode();
            if (n == null || !double.TryParse(txt.Replace(',', '.').Trim(), out double val)) return;
            _mc?.RecordUndoBeforeEdit(_tuneNodeIdx);
            Vector3d d = n.DeltaV;
            if (axis == 0) d.z = val;
            else if (axis == 1) d.y = val;
            else d.x = val;
            n.OnGizmoUpdated(d, n.UT);
        }

        private void ShiftNodeOrbit(int dir)
        {
            ManeuverNode n = GetSelectedTuneNode();
            Orbit patch = n?.patch ?? FlightGlobals.ActiveVessel?.orbit;
            if (n == null || patch == null || patch.eccentricity >= 1.0) return;
            _mc?.RecordUndoBeforeEdit(_tuneNodeIdx);
            double nextUt = Math.Max(Planetarium.GetUniversalTime() + 10.0, n.UT + dir * patch.period);
            n.OnGizmoUpdated(n.DeltaV, nextUt);
        }

        private void ShiftNodeSeconds(int dir)
        {
            ManeuverNode n = GetSelectedTuneNode();
            if (n == null) return;
            _mc?.RecordUndoBeforeEdit(_tuneNodeIdx);
            double stepSec = Math.Max(0.1, Math.Pow(10.0, _stepExp));
            double nextUt = Math.Max(Planetarium.GetUniversalTime() + 5.0, n.UT + dir * stepSec);
            n.OnGizmoUpdated(n.DeltaV, nextUt);
        }

        private void MergeSelectedWithNext()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            var nodes = v?.patchedConicSolver?.maneuverNodes;
            if (nodes == null || _tuneNodeIdx < 0 || _tuneNodeIdx >= nodes.Count - 1) return;

            _mc?.RecordUndoBeforeEdit(_tuneNodeIdx);
            ManeuverNode n1 = nodes[_tuneNodeIdx];
            ManeuverNode n2 = nodes[_tuneNodeIdx + 1];
            Orbit patch = n1.patch ?? v.orbit;
            if (patch == null) return;

            double ut = 0.5 * (n1.UT + n2.UT);
            Vector3d w1 = n1.GetBurnVector(patch);
            Vector3d w2 = n2.GetBurnVector(n2.patch ?? patch);
            Vector3d sumW = w1 + w2;

            Vector3d pro = patch.getOrbitalVelocityAtUT(ut).normalized;
            Vector3d nml = patch.GetOrbitNormal().normalized;
            Vector3d rad = Vector3d.Cross(pro, nml).normalized;
            Vector3d localDv = new Vector3d(Vector3d.Dot(sumW, rad), Vector3d.Dot(sumW, nml), Vector3d.Dot(sumW, pro));

            n1.OnGizmoUpdated(localDv, ut);
            n2.RemoveSelf();
            RefreshTuneMultiNodeControls();
        }

        private void SnapSelectedNode(int kind)
        {
            ManeuverNode n = GetSelectedTuneNode();
            Vessel v = FlightGlobals.ActiveVessel;
            Orbit patch = n?.patch ?? v?.orbit;
            if (n == null || patch == null) return;

            double utRef = patch.eccentricity < 1.0 ? Math.Max(Planetarium.GetUniversalTime(), n.UT - patch.period * 0.5) : Planetarium.GetUniversalTime();
            double targetUt = n.UT;

            if (kind == 0) // AP
            {
                if (patch.eccentricity >= 1.0) return;
                targetUt = NextApsisUT(patch, utRef, isApoapsis: true);
            }
            else if (kind == 1) // PE
            {
                targetUt = NextApsisUT(patch, utRef, isApoapsis: false);
            }
            else if (kind == 2 || kind == 3) // AN / DN (relative to target if in same SOI, else equatorial!)
            {
                Orbit to = FlightGlobals.fetch?.VesselTarget?.GetOrbit();
                bool useRel = to != null && to.referenceBody == patch.referenceBody;
                Vector3d refNormal = useRel ? to.GetOrbitNormal().normalized : Vector3d.forward; // KSP orbit frame Z = north pole
                Vector3d nodeDir = Vector3d.Cross(refNormal, patch.GetOrbitNormal().normalized);
                if (nodeDir.sqrMagnitude < 1e-8) return;
                if (kind == 3) nodeDir = -nodeDir; // DN is opposite AN

                double ta = TrueAnomalyOfDirection(patch, nodeDir.normalized);
                double dt = patch.GetDTforTrueAnomaly(ta, 0.0);
                targetUt = Planetarium.GetUniversalTime() + dt;
                if (patch.eccentricity < 1.0)
                {
                    while (targetUt < Planetarium.GetUniversalTime() + 5.0) targetUt += patch.period;
                    while (targetUt - patch.period > Planetarium.GetUniversalTime() + 5.0) targetUt -= patch.period;
                }
            }

            if (targetUt > Planetarium.GetUniversalTime() + 1.0 && !double.IsNaN(targetUt) && !double.IsInfinity(targetUt))
            {
                _mc?.RecordUndoBeforeEdit(_tuneNodeIdx);
                n.OnGizmoUpdated(n.DeltaV, targetUt);
            }
        }

        private static double NextApsisUT(Orbit o, double refUt, bool isApoapsis)
        {
            double now = Planetarium.GetUniversalTime();
            double ut = isApoapsis ? now + o.timeToAp : now + o.timeToPe;
            if (o.eccentricity < 1.0 && o.period > 1.0)
            {
                while (ut < refUt) ut += o.period;
                while (ut - o.period > Math.Max(now + 5.0, refUt)) ut -= o.period;
            }
            return ut;
        }

        private static double TrueAnomalyOfDirection(Orbit o, Vector3d dir)
        {
            Vector3d ecc = o.GetEccVector();
            if (ecc.sqrMagnitude < 1e-8)
            {
                Vector3d r0 = o.getRelativePositionAtUT(Planetarium.GetUniversalTime()).normalized;
                double a0 = Vector3d.Angle(r0, dir) * (Math.PI / 180.0);
                if (Vector3d.Dot(Vector3d.Cross(r0, dir), o.GetOrbitNormal()) < 0.0) a0 = Math.PI * 2.0 - a0;
                return (o.trueAnomaly + a0) % (Math.PI * 2.0);
            }
            double ta = Vector3d.Angle(ecc, dir) * (Math.PI / 180.0);
            if (Vector3d.Dot(Vector3d.Cross(ecc, dir), o.GetOrbitNormal()) < 0.0) ta = Math.PI * 2.0 - ta;
            return ta;
        }

        private void WarpToNextNode()
        {
            ManeuverNode n = GetFirstNode();
            if (n == null || TimeWarp.fetch == null) return;
            double lead = 0.0;
            if (_mc != null && _mc.IsInstalled && _mc.TryGetBestBurnTiming(out _, out double preLead))
                lead = preLead;
            TimeWarp.fetch.WarpTo(Math.Max(Planetarium.GetUniversalTime(), n.UT - lead - 60.0));
        }

        public void ToggleExecNode()
        {
            if (!_mj.HasVesselMechJeb) return;
            if (_mj.IsNodeExecuting()) _mnvBridge.AbortExecution();
            else _mnvBridge.ExecuteOneNode();
        }

        public void ExecuteAllNodes()
        {
            if (!_mj.HasVesselMechJeb) return;
            if (_mj.IsNodeExecuting()) _mnvBridge.AbortExecution();
            else _mnvBridge.ExecuteAllNodes();
        }

        private void ApplyNodePresenceLayout(bool hasNode)
        {
            _lastHasNode = hasNode;
            _nodePaneObj.SetActive(hasNode);
            if (!hasNode && Frame.IsWingOpen) SetTuneOpen(false);

            if (hasNode)
            {
                // Section 2 slides out leftward; Section 1 stays pinned to the right edge (0px cursor drift!)
                Frame.SetCoreSize(Sec2Width + Sec1Width, CoreHeight);
                VectorResources.SetTopLeft(_nodePaneObj.GetComponent<RectTransform>(), 0f, 0f, Sec2Width, CoreHeight);
                VectorResources.SetTopLeft(_sec1Rt, Sec2Width, 0f, Sec1Width, CoreHeight);
            }
            else
            {
                Frame.SetCoreSize(Sec1Width, CoreHeight);
                VectorResources.SetTopLeft(_sec1Rt, 0f, 0f, Sec1Width, CoreHeight);
            }
        }

        private void DeleteFirstNode()
        {
            ManeuverNode n = GetFirstNode();
            if (n == null) return;
            _mc?.RecordUndoBeforeEdit(0);
            n.RemoveSelf();
        }

        private void BuildMapMicroTags()
        {
            if (_canvasRoot == null || _mc == null || !_mc.IsInstalled) return;
            _tagFuelGo = CreateMapTag("MapTag_FuelOut", "FUEL OUT", VectorResources.AmberFill, VectorResources.Amber, 54f, out _tagFuelRt);
            _tagImpGo  = CreateMapTag("MapTag_Impact",  "IMPACT",   VectorResources.DangerFill, VectorResources.Danger, 44f, out _tagImpRt);
            _tagPrevGo = CreateMapTag("MapTag_Preview", "PREVIEW",  VectorResources.OkFill, VectorResources.Ok, 48f, out _tagPrevRt);
        }

        private GameObject CreateMapTag(string name, string text, Color fill, Color txtCol, float width, out RectTransform rt)
        {
            var bg = VectorResources.CreatePanel(name, _canvasRoot, fill, Color.clear, 0f, raycast: false);
            rt = bg.rectTransform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.zero;
            rt.pivot = new Vector2(0f, 0f);
            rt.sizeDelta = new Vector2(width, 14f);
            var lbl = VectorResources.CreateText("L", bg.transform, text, 6.8f, txtCol, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.Stretch(lbl.rectTransform);
            bg.gameObject.SetActive(false);
            return bg.gameObject;
        }

        private void OnSubLineClicked()
        {
            if (_subLineActionKind == 1) _onOpenReentry?.Invoke();
            else if (_subLineActionKind == 2) _onOpenTargetRoute?.Invoke();
            else if (_subLineActionKind == 3) _onOpenExecBurn?.Invoke();
        }

        public void UpdateMapMicroTagsEveryFrame()
        {
            if (_tagFuelGo == null) return;
            if (!MapView.MapIsEnabled || _mc == null || !_mc.IsInstalled)
            {
                if (_tagFuelGo.activeSelf) _tagFuelGo.SetActive(false);
                if (_tagImpGo.activeSelf) _tagImpGo.SetActive(false);
                if (_tagPrevGo.activeSelf) _tagPrevGo.SetActive(false);
                return;
            }

            Camera cam = PlanetariumCamera.Camera;
            if (cam == null || !_mc.TryGetMapMarkers(out MoarMapMarkers m))
            {
                if (_tagFuelGo.activeSelf) _tagFuelGo.SetActive(false);
                if (_tagImpGo.activeSelf) _tagImpGo.SetActive(false);
                if (_tagPrevGo.activeSelf) _tagPrevGo.SetActive(false);
                return;
            }

            PositionMapTag(cam, _tagFuelGo, _tagFuelRt, m.HasBurnout, m.BurnoutWorldPos, 10f, 8f);
            PositionMapTag(cam, _tagImpGo, _tagImpRt, m.HasImpact, m.ImpactWorldPos, 10f, -18f);
            PositionMapTag(cam, _tagPrevGo, _tagPrevRt, m.HasPreview, m.PreviewTipWorldPos, 8f, 8f);
        }

        private static void PositionMapTag(Camera cam, GameObject go, RectTransform rt, bool show, Vector3d worldPos, float ox, float oy)
        {
            if (!show)
            {
                if (go.activeSelf) go.SetActive(false);
                return;
            }

            Vector3 scaled = ScaledSpace.LocalToScaledSpace(worldPos);
            Vector3 sp = cam.WorldToScreenPoint(scaled);
            bool inView = sp.z > 0.05f && sp.x >= 0f && sp.x <= Screen.width && sp.y >= 0f && sp.y <= Screen.height;
            if (!inView)
            {
                if (go.activeSelf) go.SetActive(false);
                return;
            }

            if (!go.activeSelf) go.SetActive(true);
            rt.anchoredPosition = new Vector2(Mathf.Round(sp.x + ox), Mathf.Round(sp.y + oy));
        }

        public void UpdateFrame(Vessel v)
        {
            if (v == null || !Frame.gameObject.activeInHierarchy) return;
            if (Time.unscaledTime < _nextPoll) return;
            _nextPoll = Time.unscaledTime + 0.1f; // 10 Hz

            // Section 1: Stage & Total ΔV via robust shared multi-backend VesselDeltaVProvider
            // (MechJeb2 atomic FuelFlowSimulation -> KER -> hardened Stock -> analytical fallback; anti-flicker & 0-glitch protected!)
            double stageDv = 0.0, totalDv = 0.0, twr = 0.0, stageBurn = 0.0;
            StageDeltaVData actStage = default;
            DeltaVAtmoMode mode = _atmoMode == 1 ? DeltaVAtmoMode.Vacuum
                : (_atmoMode == 2 ? DeltaVAtmoMode.SeaLevel : DeltaVAtmoMode.Dynamic);

            if (_dv != null)
            {
                _dv.Poll(v);
                totalDv = _dv.GetTotalDv(mode);
                actStage = _dv.ActiveStage;
                if (actStage.Valid)
                {
                    stageDv = actStage.GetDv(mode);
                    twr = actStage.GetTwr(mode);
                    stageBurn = actStage.BurnTime;
                }
            }
            else if (v.VesselDeltaV != null && v.VesselDeltaV.IsReady && !v.VesselDeltaV.SimulationRunning)
            {
                totalDv = _atmoMode == 1 ? v.VesselDeltaV.TotalDeltaVVac
                    : (_atmoMode == 2 ? v.VesselDeltaV.TotalDeltaVASL : v.VesselDeltaV.TotalDeltaVActual);

                if (v.VesselDeltaV.OperatingStageInfo.Count > 0)
                {
                    var s = v.VesselDeltaV.OperatingStageInfo[0];
                    stageDv = _atmoMode == 1 ? s.deltaVinVac : (_atmoMode == 2 ? s.deltaVatASL : s.deltaVActual);
                    twr = _atmoMode == 1 ? s.TWRVac : (_atmoMode == 2 ? s.TWRASL : s.TWRActual);
                    stageBurn = s.stageBurnTime;
                }
            }

            _fmt.Clear(); _fmt.AppendFixed(stageDv, 0, true); _fmt.Append(" m/s"); _fmt.Commit(_stageDvLbl);
            _fmt.Clear(); _fmt.AppendFixed(totalDv, 0, true); _fmt.Append(" m/s"); _fmt.Commit(_totalDvLbl);
            _fmt.Clear(); _fmt.Append("TWR "); _fmt.AppendFixed(twr, 2); _fmt.Commit(_twrLbl);
            _fmt.FormatDurationCompact(stageBurn); _fmt.Commit(_stageBurnLbl);

            if (_atmoMode == 0)
            {
                _fmt.Clear(); _fmt.AppendFixed(v.staticPressurekPa / 101.325, 2); _fmt.Append('a'); _fmt.Commit(_atmoTag);
            }
            else _atmoTag.text = _atmoMode == 1 ? "VAC" : "1.0a";

            // Section 2: Context Auto-Hide when no Maneuver Node exists
            ManeuverNode node = GetFirstNode();
            bool hasNode = node != null;
            if (hasNode != _lastHasNode)
                ApplyNodePresenceLayout(hasNode);

            double reqDv = hasNode ? node.GetBurnVector(v.orbit).magnitude : 0.0;
            float marginEnd = stageDv > 1.0 ? Mathf.Clamp01((float)(reqDv / stageDv)) : 0f;
            if (Mathf.Abs(marginEnd - _lastMarginEnd) > 0.004f)
            {
                _lastMarginEnd = marginEnd;
                _marginBar.ProgressEnd = marginEnd;
                _marginBar.SetVerticesDirty();
            }

            if (!hasNode)
            {
                _mc?.PollNode0(v);
                return;
            }

            int nodeCnt = v.patchedConicSolver.maneuverNodes.Count;
            double tToNode = node.UT - Planetarium.GetUniversalTime();
            double thrustForBurn = mode == DeltaVAtmoMode.Vacuum
                ? (actStage.ThrustVac > 0.0 ? actStage.ThrustVac : actStage.ThrustActual)
                : (actStage.ThrustActual > 0.0 ? actStage.ThrustActual : actStage.ThrustVac);
            double accel = actStage.Valid && actStage.StartMass > 1e-6 && thrustForBurn > 0.0
                ? thrustForBurn / actStage.StartMass
                : (twr > 0.005 ? twr * 9.80665 : 0.0);
            double estBurn = accel > 0.01 ? (reqDv / accel) : 0.0;
            double preBurnLead = estBurn * 0.5;

            bool hasMcTiming = false;
            double mcBurnSec = 0.0;
            if (_mc != null && _mc.IsInstalled)
            {
                _mc.PollNode0(v, includeFiniteBurn: true);
                if (_mc.TryGetBestBurnTiming(out double totB, out double preB))
                {
                    hasMcTiming = true;
                    mcBurnSec = totB;
                    preBurnLead = preB;
                }
            }

            _fmt.Clear(); _fmt.AppendFixed(reqDv, 1, true); _fmt.Append(" m/s"); _fmt.Commit(_nodeDvLbl);
            _fmt.FormatDurationCompact(tToNode, true); _fmt.Commit(_tNodeLbl);

            string mjBurn = _mnvBridge != null && _mnvBridge.IsAvailable ? _mnvBridge.GetNextNodeBurnTimeText() : null;
            if (hasMcTiming)
            {
                if (mcBurnSec >= 60.0) { _fmt.FormatDurationCompact(mcBurnSec); _fmt.Commit(_burnTimeLbl); }
                else { _fmt.Clear(); _fmt.AppendFixed(mcBurnSec, 1); _fmt.Append('s'); _fmt.Commit(_burnTimeLbl); }
            }
            else if (!string.IsNullOrEmpty(mjBurn))
                _burnTimeLbl.text = mjBurn;
            else
            {
                _fmt.Clear(); _fmt.AppendFixed(estBurn, 1); _fmt.Append('s'); _fmt.Commit(_burnTimeLbl);
            }

            _fmt.Clear(); _fmt.Append("IN "); _fmt.AppendDurationCompact(tToNode - preBurnLead); _fmt.Commit(_startInLbl);

            double rem = stageDv - reqDv;
            if (rem >= 0.0)
            {
                _fmt.Clear(); _fmt.Append('+'); _fmt.AppendFixed(rem, 0, true); _fmt.Commit(_postDvLbl);
                _postDvLbl.color = VectorResources.Ok;
            }
            else if (totalDv >= reqDv)
            {
                _fmt.Clear(); _fmt.Append("STG "); _fmt.AppendFixed(totalDv - reqDv, 0, true); _fmt.Commit(_postDvLbl);
                _postDvLbl.color = VectorResources.Amber;
            }
            else
            {
                _fmt.Clear(); _fmt.Append('-'); _fmt.AppendFixed(reqDv - totalDv, 0, true); _fmt.Commit(_postDvLbl);
                _postDvLbl.color = VectorResources.Danger;
            }

            bool burning = _mj.IsNodeExecuting();
            string tag = nodeCnt > 1 ? $"#1/{nodeCnt}" : "NODE #1";
            _nodePhaseLbl.text = burning ? ($"{tag} · " + _mj.GetNodeStateLabel()) : (_mj.HasVesselMechJeb ? $"{tag} · RDY" : $"{tag} · MAN");
            _nodePhaseLbl.color = burning ? VectorResources.Danger : VectorResources.FgMuted;

            if (burning)
            {
                if (_execLbl.text != "STOP") _execLbl.text = "STOP";
                VectorResources.SetButtonStyle(_execBg, _execLbl, VectorResources.DangerFill, VectorResources.Danger, VectorResources.Danger);
            }
            else
            {
                if (_execLbl.text != "EXEC") _execLbl.text = "EXEC";
                VectorResources.SetButtonStyle(_execBg, _execLbl, VectorResources.AmberFill, VectorResources.Amber, VectorResources.Amber);
            }

            bool showTrj = _trj != null && _trj.IsInstalled && _trj.HasImpact && (_trj.HasTarget || _trj.IsAtmoImpact);
            bool mcValid = _mc != null && _mc.IsInstalled;
            bool mcImpact = mcValid && _mc.Finite0.Valid && _mc.Finite0.ImpactWarning;
            bool mcFuelShort = mcValid && _mc.Finite0.Valid && !_mc.Finite0.FuelSufficient;
            bool mcEnc = mcValid && _mc.Arrival0.Valid && _mc.Arrival0.HasEncounter;
            bool mcLongBurn = mcValid && _mc.Finite0.Valid &&
                              (_mc.Finite0.TotalBurnSec >= 180.0 || _mc.Finite0.GravLossDv >= 15.0 || _mc.Finite0.EncounterChanged);
            bool showMcLine = !showTrj && (mcImpact || mcFuelShort || mcEnc || mcLongBurn);

            bool showSubLine = showTrj || showMcLine;
            if (_subLineBg.gameObject.activeSelf != showSubLine)
                _subLineBg.gameObject.SetActive(showSubLine);
            _subLineActionKind = 0;

            if (showTrj)
            {
                _subLineActionKind = 1;
                _fmt.Clear();
                if (_trj.HasTarget)
                {
                    _fmt.Append("ERR ");
                    AppendCompactMeters(_trj.TargetDistMeters);
                    if (_trj.MaxGForce >= 0.5f) { _fmt.Append(" · "); _fmt.AppendFixed(_trj.MaxGForce, 1); _fmt.Append('G'); }
                    _trjErrLbl.color = _trj.TargetDistMeters < 1000.0 ? VectorResources.Ok
                        : (_trj.TargetDistMeters < 10000.0 ? VectorResources.Amber : VectorResources.Fg2);
                }
                else
                {
                    _fmt.Append("IMP ");
                    _fmt.AppendDurationCompact(_trj.TimeTillImpact);
                    if (_trj.MaxGForce >= 0.5f) { _fmt.Append(" · "); _fmt.AppendFixed(_trj.MaxGForce, 1); _fmt.Append('G'); }
                    _trjErrLbl.color = _trj.MaxGForce > 5f ? VectorResources.Danger : VectorResources.Amber;
                }
                _fmt.Commit(_trjErrLbl);
            }
            else if (showMcLine)
            {
                _fmt.Clear();
                if (mcImpact)
                {
                    _subLineActionKind = 3;
                    _fmt.Append("IMPACT · REVIEW ›");
                    _trjErrLbl.color = VectorResources.Danger;
                }
                else if (mcFuelShort)
                {
                    _subLineActionKind = 3;
                    double deficit = Math.Max(0.0, _mc.Finite0.RemainingDv - _mc.Finite0.AvailableDv);
                    _fmt.Append("FUEL -");
                    _fmt.AppendFixed(deficit, 0, true);
                    _fmt.Append(" m/s ›");
                    _trjErrLbl.color = VectorResources.Danger;
                }
                else if (mcEnc)
                {
                    _subLineActionKind = 2;
                    string bName = _mc.Arrival0.BodyName;
                    if (!string.IsNullOrEmpty(bName))
                    {
                        int lim = Math.Min(bName.Length, 5);
                        for (int k = 0; k < lim; k++) _fmt.Append(char.ToUpperInvariant(bName[k]));
                        _fmt.Append(' ');
                    }
                    AppendCompactMeters(_mc.Arrival0.PeAltitude);
                    _fmt.Append(" · CAP ");
                    _fmt.AppendFixed(_mc.Arrival0.CaptureDvCircular, 0, true);
                    _fmt.Append(" ›");
                    _trjErrLbl.color = _mc.Arrival0.PeAltitude < 0.0 ? VectorResources.Danger : VectorResources.Accent;
                }
                else
                {
                    _subLineActionKind = 3;
                    _fmt.Append(_mc.Finite0.EncounterChanged ? "SHIFT · GL " : "LONG BURN · GL ");
                    _fmt.AppendFixed(_mc.Finite0.GravLossDv, 0);
                    _fmt.Append(" ›");
                    _trjErrLbl.color = VectorResources.Amber;
                }
                _fmt.Commit(_trjErrLbl);
            }

            if (Frame.IsWingOpen)
            {
                RefreshTuneMultiNodeControls();
                ManeuverNode sel = GetSelectedTuneNode();
                if (sel != null)
                {
                    if (!_proInp.isFocused) VectorResources.SetInputTextQuiet(_proInp, sel.DeltaV.z.ToString("+0.0;-0.0;0.0"));
                    if (!_nmlInp.isFocused) VectorResources.SetInputTextQuiet(_nmlInp, sel.DeltaV.y.ToString("+0.0;-0.0;0.0"));
                    if (!_radInp.isFocused) VectorResources.SetInputTextQuiet(_radInp, sel.DeltaV.x.ToString("+0.0;-0.0;0.0"));
                }
            }
        }

        private void AppendCompactMeters(double m)
        {
            double a = Math.Abs(m);
            if (a < 1000.0) { _fmt.AppendFixed(m, 0); _fmt.Append(" m"); }
            else if (a < 1e6) { _fmt.AppendFixed(m / 1000.0, 2); _fmt.Append(" km"); }
            else { _fmt.AppendFixed(m / 1e6, 2); _fmt.Append(" Mm"); }
        }
    }
}
