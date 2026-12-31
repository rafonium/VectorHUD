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
        private readonly FlightPlannerPopup _planner;
        private readonly TrajectoriesBridge _trj;
        private readonly MoarConicsBridge _mc;
        private readonly VesselDeltaVProvider _dv;
        private readonly ZeroAllocFormatter _fmt = new ZeroAllocFormatter(48);

        // Section 1
        private RectTransform _sec1Rt;
        private int _atmoMode; // 0=DYN, 1=VAC, 2=ASL
        private readonly VectorRectGraphic[] _atmoBgs = new VectorRectGraphic[3];
        private readonly TextMeshProUGUI[] _atmoLbls = new TextMeshProUGUI[3];
        private VectorRectGraphic _plannerBg, _s1Seam;
        private TextMeshProUGUI _totKeyLbl, _stageDvLbl, _atmoTag, _totalDvLbl, _twrLbl, _stageBurnLbl;
        private VectorRectGraphic _marginBar;

        // Section 2 (Auto-hides when no node)
        private GameObject _nodeSeamObj, _nodePaneObj;
        private VectorRectGraphic _nodeSep, _warpBg, _delBg;
        private TextMeshProUGUI _nodePhaseLbl, _tNodeLbl, _nodeDvLbl, _burnTimeLbl, _startInLbl, _postDvLbl, _trjErrLbl;
        private VectorRectGraphic _execBg, _tuneBg;
        private TextMeshProUGUI _execLbl, _tuneLbl;

        private WidgetLayoutVariant _variant = WidgetLayoutVariant.Default;

        // Section 3 (Full Node Editor TUNE Wing — 172x118)
        private int _stepExp; // -2..3
        private int _tuneNodeIdx;
        private Slider _stepSlider;
        private TextMeshProUGUI _stepValLbl, _tuneNodeIdxLbl;
        private VectorRectGraphic _tuneDnBg, _tuneUpBg, _tuneClsBg, _tunePrevBg, _tuneNextBg, _tuneMrgBg;
        private VectorRectGraphic _tuneUndoBg, _tuneRedoBg;
        private TextMeshProUGUI _tuneUndoLbl, _tuneRedoLbl;
        private TMP_InputField _proInp, _nmlInp, _radInp;

        private bool _lastHasNode = true;
        private float _lastMarginEnd = -1f;
        private float _nextPoll;

        public ManeuverWidget(
            Transform canvasRoot,
            MechJebBridge mj,
            MechJebManeuverBridge mnvBridge,
            FlightPlannerPopup planner,
            TrajectoriesBridge trj = null,
            MoarConicsBridge mc = null,
            VesselDeltaVProvider dv = null)
        {
            _mj = mj;
            _mnvBridge = mnvBridge;
            _planner = planner;
            _trj = trj;
            _mc = mc;
            _dv = dv;
            Frame = WidgetFrame.Create("maneuver", canvasRoot, 303f, 118f, 172f);
            BuildSection1();
            BuildSection2();
            BuildTuneWing();
            SetAtmoMode(0);
            Frame.OnWingSideChanged += ApplySideLayout;
            Frame.OnGeometryChanged += _ => ApplySideLayout(_variant == WidgetLayoutVariant.HorizontalSlim ? Frame.IsWingFlippedUp : Frame.IsWingFlippedLeft);
            ApplySideLayout(Frame.IsWingFlippedLeft);
        }

        private void BuildSection1()
        {
            var sec1Go = VectorResources.CreateUIObject("Sec1Pane", Frame.ContentRect);
            _sec1Rt = sec1Go.GetComponent<RectTransform>();
            VectorResources.SetTopLeft(_sec1Rt, 0f, 0f, 136f, 118f);
            Transform root = sec1Go.transform;

            string[] modes = { "DYN", "VAC", "ASL" };
            for (int i = 0; i < 3; i++)
            {
                int m = i;
                VectorResources.CreateButton("Atmo_" + modes[i], root, modes[i], 7.5f, () => SetAtmoMode(m), out _atmoBgs[i], out _atmoLbls[i]);
                VectorResources.SetTopLeft(_atmoBgs[i].rectTransform, 6f + i * 33f, 6f, 32f, 17f);
            }

            // Compact KSP 6-Spoke Maneuver Planner Pure-Vector Icon Trigger (Amber)
            VectorResources.CreateButton("PlannerBtn", root, "", 11f, OpenPlanner, out _plannerBg, out var pLbl);
            VectorResources.SetButtonStyle(_plannerBg, pLbl, VectorResources.Surface1, new Color(0.961f, 0.620f, 0.043f, 0.45f), VectorResources.Amber);
            _plannerBg.Glyph = VectorGlyphType.ManeuverNode;
            _plannerBg.GlyphColor = VectorResources.Amber;
            _plannerBg.SetVerticesDirty();
            VectorResources.SetTopLeft(_plannerBg.rectTransform, 108f, 6f, 22f, 17f);

            _stageDvLbl = VectorResources.CreateText("StageDv", root, "0 m/s", 13.8f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(_stageDvLbl.rectTransform, 7f, 26f, 94f, 25f);

            _atmoTag = VectorResources.CreateText("AtmoTag", root, "VAC", 7.8f, VectorResources.FgMuted, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_atmoTag.rectTransform, 98f, 30f, 32f, 18f);

            _marginBar = VectorResources.CreatePanel("MarginBar", root, new Color(1f, 1f, 1f, 0.14f), Color.clear, 0f);
            _marginBar.UseProgressFill = true;
            _marginBar.ProgressColor = VectorResources.Amber;
            VectorResources.SetTopLeft(_marginBar.rectTransform, 7f, 56f, 122f, 3f);

            _s1Seam = VectorResources.CreatePanel("S1Seam", root, VectorResources.LineSoft, Color.clear, 0f);
            VectorResources.SetTopLeft(_s1Seam.rectTransform, 7f, 67f, 122f, 1f);

            _totKeyLbl = VectorResources.CreateText("TotK", root, "TOTAL", 8f, VectorResources.FgMuted, TextAlignmentOptions.Left);
            VectorResources.SetTopLeft(_totKeyLbl.rectTransform, 7f, 73f, 40f, 14f);
            _totalDvLbl = VectorResources.CreateText("TotalDv", root, "0 m/s", 9.5f, VectorResources.Fg, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(_totalDvLbl.rectTransform, 48f, 72f, 81f, 14f);

            _twrLbl = VectorResources.CreateText("TwrLbl", root, "TWR 0.00", 8.5f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(_twrLbl.rectTransform, 7f, 94f, 68f, 14f);
            _stageBurnLbl = VectorResources.CreateText("StageBurn", root, "00m00s", 8.5f, VectorResources.Fg2, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_stageBurnLbl.rectTransform, 76f, 94f, 53f, 14f);
        }

        private void BuildSection2()
        {
            Transform root = Frame.ContentRect;

            var seam = VectorResources.CreatePanel("NodeSeam", root, VectorResources.Line, Color.clear, 0f);
            VectorResources.SetTopLeft(seam.rectTransform, 136f, 0f, 1f, 118f);
            _nodeSeamObj = seam.gameObject;

            _nodePaneObj = VectorResources.CreateUIObject("NodePane", root);
            VectorResources.SetTopLeft(_nodePaneObj.GetComponent<RectTransform>(), 137f, 0f, 166f, 118f);

            _nodePhaseLbl = VectorResources.CreateText("NPhase", _nodePaneObj.transform, "NODE #1 · RDY", 8f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_nodePhaseLbl.rectTransform, 7f, 7f, 88f, 13f);
            _tNodeLbl = VectorResources.CreateText("TNode", _nodePaneObj.transform, "T-00m00s", 9f, VectorResources.Fg, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(_tNodeLbl.rectTransform, 94f, 6f, 65f, 14f);

            _nodeDvLbl = VectorResources.CreateText("NodeDv", _nodePaneObj.transform, "0.0 m/s", 13.8f, VectorResources.Amber, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(_nodeDvLbl.rectTransform, 7f, 25f, 108f, 25f);
            _burnTimeLbl = VectorResources.CreateText("BurnT", _nodePaneObj.transform, "0.0s", 8.5f, VectorResources.Fg2, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_burnTimeLbl.rectTransform, 112f, 29f, 47f, 18f);

            _nodeSep = VectorResources.CreatePanel("NSep", _nodePaneObj.transform, VectorResources.LineSoft, Color.clear, 0f);
            VectorResources.SetTopLeft(_nodeSep.rectTransform, 7f, 54f, 152f, 1f);

            _startInLbl = VectorResources.CreateText("StartIn", _nodePaneObj.transform, "IN -00m00s", 8.2f, VectorResources.Fg2, TextAlignmentOptions.Left);
            VectorResources.SetTopLeft(_startInLbl.rectTransform, 7f, 58f, 84f, 13f);
            _postDvLbl = VectorResources.CreateText("PostDv", _nodePaneObj.transform, "+0", 8.6f, VectorResources.Ok, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(_postDvLbl.rectTransform, 92f, 58f, 67f, 13f);

            // Context auto-hiding live deorbit landing feedback (shown ONLY when Trajectories predicts impact!)
            _trjErrLbl = VectorResources.CreateText("TrjErr", _nodePaneObj.transform, "", 7.5f, VectorResources.Ok, TextAlignmentOptions.Left, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_trjErrLbl.rectTransform, 7f, 73f, 152f, 13f);
            _trjErrLbl.gameObject.SetActive(false);

            VectorResources.CreateButton("WarpNode", _nodePaneObj.transform, "WARP", 7.5f, WarpToNextNode, out _warpBg, out _);
            VectorResources.SetTopLeft(_warpBg.rectTransform, 7f, 90f, 42f, 20f);

            VectorResources.CreateButton("ExecNode", _nodePaneObj.transform, "EXEC", 7.5f, ToggleExecNode, out _execBg, out _execLbl);
            VectorResources.SetButtonStyle(_execBg, _execLbl, VectorResources.AmberFill, VectorResources.Amber, VectorResources.Amber);
            VectorResources.SetTopLeft(_execBg.rectTransform, 52f, 90f, 42f, 20f);

            VectorResources.CreateButton("TuneNode", _nodePaneObj.transform, "TUNE", 7.5f, ToggleTuneWing, out _tuneBg, out _tuneLbl);
            VectorResources.SetTopLeft(_tuneBg.rectTransform, 97f, 90f, 40f, 20f);

            VectorResources.CreateButton("DelNode", _nodePaneObj.transform, "×", 10f, DeleteFirstNode, out _delBg, out _);
            VectorResources.SetTopLeft(_delBg.rectTransform, 140f, 90f, 19f, 20f);
        }

        private void BuildTuneWing()
        {
            Transform w = Frame.WingRect;

            // Row 1 (y=4..20): Step decade slider (- [===] + val) + Close ×
            VectorResources.CreateButton("StDn", w, "-", 10f, () => SetStepExp(_stepExp - 1), out _tuneDnBg, out _);
            VectorResources.SetTopLeft(_tuneDnBg.rectTransform, 5f, 4f, 16f, 16f);

            var slGo = VectorResources.CreateUIObject("StepSl", w);
            VectorResources.SetTopLeft(slGo.GetComponent<RectTransform>(), 24f, 8f, 82f, 8f);
            var tr = VectorResources.CreatePanel("T", slGo.transform, VectorResources.Surface2, Color.clear, 0f, true);
            VectorResources.Stretch(tr.rectTransform, 0f, 2f, 0f, 2f);
            var ha = VectorResources.CreateUIObject("H", slGo.transform);
            VectorResources.Stretch(ha.GetComponent<RectTransform>());
            var hi = VectorResources.CreatePanel("Knob", ha.transform, VectorResources.Accent, VectorResources.WellBg, 1f, true);
            hi.rectTransform.sizeDelta = new Vector2(6f, 10f);

            _stepSlider = slGo.AddComponent<Slider>();
            _stepSlider.minValue = -2; _stepSlider.maxValue = 3; _stepSlider.wholeNumbers = true; _stepSlider.value = 0;
            _stepSlider.handleRect = hi.rectTransform;
            _stepSlider.onValueChanged.AddListener(v => SetStepExp(Mathf.RoundToInt(v)));

            VectorResources.CreateButton("StUp", w, "+", 10f, () => SetStepExp(_stepExp + 1), out _tuneUpBg, out _);
            VectorResources.SetTopLeft(_tuneUpBg.rectTransform, 109f, 4f, 16f, 16f);

            _stepValLbl = VectorResources.CreateText("StVal", w, "1", 8.0f, VectorResources.Accent, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(_stepValLbl.rectTransform, 127f, 5f, 26f, 14f);

            VectorResources.CreateButton("ClsTune", w, "×", 10f, () => SetTuneOpen(false), out _tuneClsBg, out var clLbl);
            VectorResources.SetButtonStyle(_tuneClsBg, clLbl, Color.clear, Color.clear, VectorResources.FgMuted);
            VectorResources.SetTopLeft(_tuneClsBg.rectTransform, 155f, 4f, 13f, 16f);

            // Rows 2-4 (y=23..78): Direct PRO / NML / RAD tuning
            _proInp = BuildTuneAxisRow(w, "PRO", VectorResources.Ok,     23f, d => NudgeNode(0, d), s => SetNodeAxis(0, s));
            _nmlInp = BuildTuneAxisRow(w, "NML", VectorResources.Normal, 43f, d => NudgeNode(1, d), s => SetNodeAxis(1, s));
            _radInp = BuildTuneAxisRow(w, "RAD", VectorResources.Radial, 63f, d => NudgeNode(2, d), s => SetNodeAxis(2, s));

            // Row 5 (y=83..97): Time shift (-o / -t / +t / +o) + Multi-node switcher (< #1/N >) + MRG
            VectorResources.CreateButton("OrbPrev", w, "-o", 7.2f, () => ShiftNodeOrbit(-1), out var opBg, out _);
            VectorResources.SetTopLeft(opBg.rectTransform, 5f, 83f, 21f, 15f);

            VectorResources.CreateButton("TimPrev", w, "-t", 7.2f, () => ShiftNodeSeconds(-1), out var tpBg, out _);
            VectorResources.SetTopLeft(tpBg.rectTransform, 28f, 83f, 21f, 15f);

            VectorResources.CreateButton("TimNext", w, "+t", 7.2f, () => ShiftNodeSeconds(1), out var tnBg, out _);
            VectorResources.SetTopLeft(tnBg.rectTransform, 51f, 83f, 21f, 15f);

            VectorResources.CreateButton("OrbNext", w, "+o", 7.2f, () => ShiftNodeOrbit(1), out var onBg, out _);
            VectorResources.SetTopLeft(onBg.rectTransform, 74f, 83f, 21f, 15f);

            VectorResources.CreateButton("NdPrev", w, "<", 7.4f, () => CycleTuneNode(-1), out _tunePrevBg, out _);
            VectorResources.SetTopLeft(_tunePrevBg.rectTransform, 98f, 83f, 13f, 15f);

            _tuneNodeIdxLbl = VectorResources.CreateText("NdIdx", w, "#1", 7.0f, VectorResources.Fg2, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.SetTopLeft(_tuneNodeIdxLbl.rectTransform, 111f, 83f, 22f, 15f);

            VectorResources.CreateButton("NdNext", w, ">", 7.4f, () => CycleTuneNode(1), out _tuneNextBg, out _);
            VectorResources.SetTopLeft(_tuneNextBg.rectTransform, 133f, 83f, 13f, 15f);

            VectorResources.CreateButton("NdMrg", w, "M", 7.2f, MergeSelectedWithNext, out _tuneMrgBg, out var mrgLbl);
            VectorResources.SetButtonStyle(_tuneMrgBg, mrgLbl, VectorResources.AmberFill, VectorResources.Amber, VectorResources.Amber);
            VectorResources.SetTopLeft(_tuneMrgBg.rectTransform, 148f, 83f, 19f, 15f);

            // Row 6 (y=100..114): SNAP AP | PE | AN | DN (+ compact U/R Undo/Redo when MoarConics is active)
            string[] snaps = { "AP", "PE", "AN", "DN" };
            bool hasMc = _mc != null && _mc.IsInstalled;
            if (hasMc)
            {
                for (int i = 0; i < 4; i++)
                {
                    int snapKind = i;
                    VectorResources.CreateButton("Sn_" + snaps[i], w, snaps[i], 6.8f, () => SnapSelectedNode(snapKind), out var sb, out _);
                    VectorResources.SetTopLeft(sb.rectTransform, 5f + i * 29f, 100f, 27f, 14f);
                }

                VectorResources.CreateButton("McUndo", w, "U", 7.0f, () =>
                {
                    if (_mc.PerformUndo()) RefreshTuneMultiNodeControls();
                }, out _tuneUndoBg, out _tuneUndoLbl);
                VectorResources.SetTopLeft(_tuneUndoBg.rectTransform, 123f, 100f, 21f, 14f);

                VectorResources.CreateButton("McRedo", w, "R", 7.0f, () =>
                {
                    if (_mc.PerformRedo()) RefreshTuneMultiNodeControls();
                }, out _tuneRedoBg, out _tuneRedoLbl);
                VectorResources.SetTopLeft(_tuneRedoBg.rectTransform, 146f, 100f, 21f, 14f);
            }
            else
            {
                var snL = VectorResources.CreateText("SnL", w, "SNAP", 6.6f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
                VectorResources.SetTopLeft(snL.rectTransform, 5f, 100f, 31f, 14f);

                for (int i = 0; i < 4; i++)
                {
                    int snapKind = i;
                    VectorResources.CreateButton("Sn_" + snaps[i], w, snaps[i], 7.0f, () => SnapSelectedNode(snapKind), out var sb, out _);
                    VectorResources.SetTopLeft(sb.rectTransform, 37f + i * 33f, 100f, 31f, 14f);
                }
            }
        }

        private TMP_InputField BuildTuneAxisRow(Transform parent, string tag, Color col, float y, Action<int> onNudge, Action<string> onSet)
        {
            var l = VectorResources.CreateText("L_" + tag, parent, tag, 7.4f, col, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(l.rectTransform, 5f, y, 24f, 17f);

            VectorResources.CreateButton("M_" + tag, parent, "-", 10f, () => onNudge(-1), out var mBg, out _);
            VectorResources.SetTopLeft(mBg.rectTransform, 30f, y, 18f, 17f);

            var inp = VectorResources.CreateInputField("I_" + tag, parent, "+0.0", "0", 8.2f, TMP_InputField.ContentType.DecimalNumber, TextAlignmentOptions.Center);
            VectorResources.SetTopLeft(inp.GetComponent<RectTransform>(), 50f, y, 97f, 17f);
            inp.onEndEdit.AddListener(s => onSet(s));

            VectorResources.CreateButton("P_" + tag, parent, "+", 10f, () => onNudge(1), out var pBg, out _);
            VectorResources.SetTopLeft(pBg.rectTransform, 149f, y, 18f, 17f);
            return inp;
        }

        public void OpenPlanner() => _planner?.Open();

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
                VectorResources.SetButtonStyle(_atmoBgs[i], _atmoLbls[i],
                    i == m ? VectorResources.Fg : VectorResources.WellBg,
                    VectorResources.Line,
                    i == m ? VectorResources.WellBg : VectorResources.FgMuted);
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

        public void SetVariant(WidgetLayoutVariant variant)
        {
            variant = VectorHudSettings.SanitizeVariant("maneuver", variant);
            _variant = variant;

            bool hasNode = GetFirstNode() != null;
            _lastHasNode = hasNode;
            _nodeSeamObj.SetActive(hasNode);
            _nodePaneObj.SetActive(hasNode);
            if (!hasNode && Frame.IsWingOpen) SetTuneOpen(false);

            GetCoreDimensions(hasNode, out float w, out float h);
            Frame.SetCoreSize(w, h, anchorRightEdge: Frame.IsRightHalfOfScreen, anchorBottomEdge: Frame.IsBottomHalfOfScreen);

            switch (_variant)
            {
                case WidgetLayoutVariant.HorizontalSlim:
                    Frame.ConfigureWing(WingDockAxis.Vertical, 172f, 118f, alignBottom: false, verticalAlignRight: true);
                    LayoutHorizontalSlim();
                    break;
                case WidgetLayoutVariant.Vertical:
                    Frame.ConfigureWing(WingDockAxis.Horizontal, 172f, 118f, alignBottom: true);
                    LayoutVertical();
                    break;
                case WidgetLayoutVariant.VerticalSlim:
                    Frame.ConfigureWing(WingDockAxis.Horizontal, 172f, 118f, alignBottom: true);
                    LayoutVerticalSlim();
                    break;
                default:
                    Frame.ConfigureWing(WingDockAxis.Horizontal, 172f, 0f, alignBottom: false);
                    LayoutDefault();
                    break;
            }

            ApplySideLayout(_variant == WidgetLayoutVariant.HorizontalSlim ? Frame.IsWingFlippedUp : Frame.IsWingFlippedLeft);
        }

        private void GetCoreDimensions(bool hasNode, out float w, out float h)
        {
            switch (_variant)
            {
                case WidgetLayoutVariant.HorizontalSlim:
                    w = hasNode ? 492f : 224f;
                    h = 58f;
                    break;
                case WidgetLayoutVariant.Vertical:
                    w = 166f;
                    h = hasNode ? 224f : 106f;
                    break;
                case WidgetLayoutVariant.VerticalSlim:
                    w = 124f;
                    h = hasNode ? 258f : 118f;
                    break;
                default:
                    w = hasNode ? 303f : 136f;
                    h = 118f;
                    break;
            }
        }

        private void LayoutDefault()
        {
            for (int i = 0; i < 3; i++)
                VectorResources.SetTopLeft(_atmoBgs[i].rectTransform, 6f + i * 33f, 6f, 32f, 17f);
            VectorResources.SetTopLeft(_plannerBg.rectTransform, 108f, 6f, 22f, 17f);

            VectorResources.SetTopLeft(_stageDvLbl.rectTransform, 7f, 26f, 94f, 25f);
            _stageDvLbl.fontSize = 13.8f * VectorResources.FontScale;
            _stageDvLbl.alignment = TextAlignmentOptions.Left;
            VectorResources.SetTopLeft(_atmoTag.rectTransform, 98f, 30f, 32f, 18f);
            _atmoTag.fontSize = 7.8f * VectorResources.FontScale;

            VectorResources.SetTopLeft(_marginBar.rectTransform, 7f, 56f, 122f, 3f);
            _s1Seam.gameObject.SetActive(true);
            VectorResources.SetTopLeft(_s1Seam.rectTransform, 7f, 67f, 122f, 1f);

            _totKeyLbl.text = "TOTAL";
            VectorResources.SetTopLeft(_totKeyLbl.rectTransform, 7f, 73f, 40f, 14f);
            _totKeyLbl.fontSize = 8f * VectorResources.FontScale;
            VectorResources.SetTopLeft(_totalDvLbl.rectTransform, 48f, 72f, 81f, 14f);
            _totalDvLbl.fontSize = 9.5f * VectorResources.FontScale;
            _totalDvLbl.alignment = TextAlignmentOptions.Right;

            VectorResources.SetTopLeft(_twrLbl.rectTransform, 7f, 94f, 68f, 14f);
            _twrLbl.fontSize = 8.5f * VectorResources.FontScale;
            _twrLbl.alignment = TextAlignmentOptions.Left;
            VectorResources.SetTopLeft(_stageBurnLbl.rectTransform, 76f, 94f, 53f, 14f);
            _stageBurnLbl.fontSize = 8.5f * VectorResources.FontScale;
            _stageBurnLbl.alignment = TextAlignmentOptions.Right;

            LayoutNodeStandard166();
        }

        private void LayoutNodeStandard166()
        {
            VectorResources.SetTopLeft(_nodePhaseLbl.rectTransform, 7f, 7f, 88f, 13f);
            _nodePhaseLbl.fontSize = 8f * VectorResources.FontScale;
            VectorResources.SetTopLeft(_tNodeLbl.rectTransform, 94f, 6f, 65f, 14f);
            _tNodeLbl.fontSize = 9f * VectorResources.FontScale;

            VectorResources.SetTopLeft(_nodeDvLbl.rectTransform, 7f, 25f, 108f, 25f);
            _nodeDvLbl.fontSize = 13.8f * VectorResources.FontScale;
            VectorResources.SetTopLeft(_burnTimeLbl.rectTransform, 112f, 29f, 47f, 18f);
            _burnTimeLbl.fontSize = 8.5f * VectorResources.FontScale;

            _nodeSep.gameObject.SetActive(true);
            VectorResources.SetTopLeft(_nodeSep.rectTransform, 7f, 54f, 152f, 1f);

            VectorResources.SetTopLeft(_startInLbl.rectTransform, 7f, 58f, 84f, 13f);
            _startInLbl.fontSize = 8.2f * VectorResources.FontScale;
            VectorResources.SetTopLeft(_postDvLbl.rectTransform, 92f, 58f, 67f, 13f);
            _postDvLbl.fontSize = 8.6f * VectorResources.FontScale;
            _postDvLbl.alignment = TextAlignmentOptions.Right;

            VectorResources.SetTopLeft(_trjErrLbl.rectTransform, 7f, 73f, 152f, 13f);
            _trjErrLbl.fontSize = 7.5f * VectorResources.FontScale;
            _trjErrLbl.alignment = TextAlignmentOptions.Left;

            VectorResources.SetTopLeft(_warpBg.rectTransform, 7f, 90f, 42f, 20f);
            VectorResources.SetTopLeft(_execBg.rectTransform, 52f, 90f, 42f, 20f);
            VectorResources.SetTopLeft(_tuneBg.rectTransform, 97f, 90f, 40f, 20f);
            VectorResources.SetTopLeft(_delBg.rectTransform, 140f, 90f, 19f, 20f);
        }

        private void LayoutHorizontalSlim()
        {
            // Section 1: 224 x 58
            for (int i = 0; i < 3; i++)
                VectorResources.SetTopLeft(_atmoBgs[i].rectTransform, 5f + i * 29f, 5f, 28f, 16f);
            VectorResources.SetTopLeft(_plannerBg.rectTransform, 94f, 5f, 20f, 16f);

            VectorResources.SetTopLeft(_stageDvLbl.rectTransform, 116f, 4f, 78f, 18f);
            _stageDvLbl.fontSize = 11.2f * VectorResources.FontScale;
            _stageDvLbl.alignment = TextAlignmentOptions.Right;
            VectorResources.SetTopLeft(_atmoTag.rectTransform, 195f, 5f, 24f, 16f);
            _atmoTag.fontSize = 7.2f * VectorResources.FontScale;

            VectorResources.SetTopLeft(_marginBar.rectTransform, 5f, 26f, 214f, 3f);
            _s1Seam.gameObject.SetActive(false);

            _totKeyLbl.text = "TOT";
            VectorResources.SetTopLeft(_totKeyLbl.rectTransform, 5f, 35f, 24f, 16f);
            _totKeyLbl.fontSize = 7.2f * VectorResources.FontScale;
            VectorResources.SetTopLeft(_totalDvLbl.rectTransform, 29f, 35f, 68f, 16f);
            _totalDvLbl.fontSize = 8.4f * VectorResources.FontScale;
            _totalDvLbl.alignment = TextAlignmentOptions.Left;

            VectorResources.SetTopLeft(_twrLbl.rectTransform, 99f, 35f, 62f, 16f);
            _twrLbl.fontSize = 8.0f * VectorResources.FontScale;
            _twrLbl.alignment = TextAlignmentOptions.Center;
            VectorResources.SetTopLeft(_stageBurnLbl.rectTransform, 163f, 35f, 56f, 16f);
            _stageBurnLbl.fontSize = 8.0f * VectorResources.FontScale;
            _stageBurnLbl.alignment = TextAlignmentOptions.Right;

            // Section 2: 267 x 58 (left 178px telemetry, right 2x2 buttons)
            VectorResources.SetTopLeft(_nodePhaseLbl.rectTransform, 7f, 4f, 78f, 13f);
            _nodePhaseLbl.fontSize = 7.4f * VectorResources.FontScale;
            VectorResources.SetTopLeft(_tNodeLbl.rectTransform, 86f, 4f, 92f, 13f);
            _tNodeLbl.fontSize = 8.2f * VectorResources.FontScale;

            VectorResources.SetTopLeft(_nodeDvLbl.rectTransform, 7f, 19f, 84f, 18f);
            _nodeDvLbl.fontSize = 11.2f * VectorResources.FontScale;
            VectorResources.SetTopLeft(_burnTimeLbl.rectTransform, 92f, 20f, 38f, 16f);
            _burnTimeLbl.fontSize = 7.8f * VectorResources.FontScale;
            VectorResources.SetTopLeft(_postDvLbl.rectTransform, 131f, 20f, 47f, 16f);
            _postDvLbl.fontSize = 7.8f * VectorResources.FontScale;
            _postDvLbl.alignment = TextAlignmentOptions.Right;

            _nodeSep.gameObject.SetActive(false);

            VectorResources.SetTopLeft(_startInLbl.rectTransform, 7f, 40f, 82f, 13f);
            _startInLbl.fontSize = 7.6f * VectorResources.FontScale;
            VectorResources.SetTopLeft(_trjErrLbl.rectTransform, 90f, 40f, 88f, 13f);
            _trjErrLbl.fontSize = 7.2f * VectorResources.FontScale;
            _trjErrLbl.alignment = TextAlignmentOptions.Right;

            VectorResources.SetTopLeft(_warpBg.rectTransform, 184f, 6f, 37f, 21f);
            VectorResources.SetTopLeft(_execBg.rectTransform, 223f, 6f, 37f, 21f);
            VectorResources.SetTopLeft(_tuneBg.rectTransform, 184f, 31f, 52f, 21f);
            VectorResources.SetTopLeft(_delBg.rectTransform, 238f, 31f, 22f, 21f);
        }

        private void LayoutVertical()
        {
            // Section 1: 166 x 106
            for (int i = 0; i < 3; i++)
                VectorResources.SetTopLeft(_atmoBgs[i].rectTransform, 6f + i * 40f, 6f, 38f, 17f);
            VectorResources.SetTopLeft(_plannerBg.rectTransform, 136f, 6f, 24f, 17f);

            VectorResources.SetTopLeft(_stageDvLbl.rectTransform, 7f, 26f, 118f, 24f);
            _stageDvLbl.fontSize = 13.8f * VectorResources.FontScale;
            _stageDvLbl.alignment = TextAlignmentOptions.Left;
            VectorResources.SetTopLeft(_atmoTag.rectTransform, 126f, 30f, 33f, 18f);
            _atmoTag.fontSize = 7.8f * VectorResources.FontScale;

            VectorResources.SetTopLeft(_marginBar.rectTransform, 7f, 53f, 152f, 3f);
            _s1Seam.gameObject.SetActive(true);
            VectorResources.SetTopLeft(_s1Seam.rectTransform, 7f, 62f, 152f, 1f);

            _totKeyLbl.text = "TOTAL";
            VectorResources.SetTopLeft(_totKeyLbl.rectTransform, 7f, 67f, 46f, 14f);
            _totKeyLbl.fontSize = 8f * VectorResources.FontScale;
            VectorResources.SetTopLeft(_totalDvLbl.rectTransform, 56f, 67f, 103f, 14f);
            _totalDvLbl.fontSize = 9.5f * VectorResources.FontScale;
            _totalDvLbl.alignment = TextAlignmentOptions.Right;

            VectorResources.SetTopLeft(_twrLbl.rectTransform, 7f, 86f, 78f, 14f);
            _twrLbl.fontSize = 8.5f * VectorResources.FontScale;
            _twrLbl.alignment = TextAlignmentOptions.Left;
            VectorResources.SetTopLeft(_stageBurnLbl.rectTransform, 88f, 86f, 71f, 14f);
            _stageBurnLbl.fontSize = 8.5f * VectorResources.FontScale;
            _stageBurnLbl.alignment = TextAlignmentOptions.Right;

            // Section 2: exact 166 x 117 layout below Section 1
            LayoutNodeStandard166();
        }

        private void LayoutVerticalSlim()
        {
            // Section 1: 124 x 118
            for (int i = 0; i < 3; i++)
                VectorResources.SetTopLeft(_atmoBgs[i].rectTransform, 5f + i * 29f, 5f, 28f, 16f);
            VectorResources.SetTopLeft(_plannerBg.rectTransform, 97f, 5f, 22f, 16f);

            VectorResources.SetTopLeft(_stageDvLbl.rectTransform, 6f, 24f, 86f, 22f);
            _stageDvLbl.fontSize = 12.2f * VectorResources.FontScale;
            _stageDvLbl.alignment = TextAlignmentOptions.Left;
            VectorResources.SetTopLeft(_atmoTag.rectTransform, 92f, 27f, 26f, 16f);
            _atmoTag.fontSize = 7.4f * VectorResources.FontScale;

            VectorResources.SetTopLeft(_marginBar.rectTransform, 6f, 48f, 112f, 3f);
            _s1Seam.gameObject.SetActive(true);
            VectorResources.SetTopLeft(_s1Seam.rectTransform, 6f, 56f, 112f, 1f);

            _totKeyLbl.text = "TOT";
            VectorResources.SetTopLeft(_totKeyLbl.rectTransform, 6f, 61f, 28f, 14f);
            _totKeyLbl.fontSize = 7.6f * VectorResources.FontScale;
            VectorResources.SetTopLeft(_totalDvLbl.rectTransform, 34f, 61f, 84f, 14f);
            _totalDvLbl.fontSize = 8.8f * VectorResources.FontScale;
            _totalDvLbl.alignment = TextAlignmentOptions.Right;

            VectorResources.SetTopLeft(_twrLbl.rectTransform, 6f, 79f, 112f, 14f);
            _twrLbl.fontSize = 8.2f * VectorResources.FontScale;
            _twrLbl.alignment = TextAlignmentOptions.Left;
            VectorResources.SetTopLeft(_stageBurnLbl.rectTransform, 6f, 97f, 112f, 14f);
            _stageBurnLbl.fontSize = 8.2f * VectorResources.FontScale;
            _stageBurnLbl.alignment = TextAlignmentOptions.Left;

            // Section 2: 124 x 139 below Section 1
            VectorResources.SetTopLeft(_nodePhaseLbl.rectTransform, 6f, 4f, 56f, 13f);
            _nodePhaseLbl.fontSize = 7.2f * VectorResources.FontScale;
            VectorResources.SetTopLeft(_tNodeLbl.rectTransform, 62f, 4f, 56f, 13f);
            _tNodeLbl.fontSize = 7.8f * VectorResources.FontScale;

            VectorResources.SetTopLeft(_nodeDvLbl.rectTransform, 6f, 19f, 80f, 20f);
            _nodeDvLbl.fontSize = 11.6f * VectorResources.FontScale;
            VectorResources.SetTopLeft(_burnTimeLbl.rectTransform, 86f, 22f, 32f, 16f);
            _burnTimeLbl.fontSize = 7.6f * VectorResources.FontScale;

            _nodeSep.gameObject.SetActive(true);
            VectorResources.SetTopLeft(_nodeSep.rectTransform, 6f, 42f, 112f, 1f);

            VectorResources.SetTopLeft(_startInLbl.rectTransform, 6f, 46f, 112f, 13f);
            _startInLbl.fontSize = 7.8f * VectorResources.FontScale;
            VectorResources.SetTopLeft(_postDvLbl.rectTransform, 6f, 61f, 112f, 13f);
            _postDvLbl.fontSize = 8.0f * VectorResources.FontScale;
            _postDvLbl.alignment = TextAlignmentOptions.Left;

            VectorResources.SetTopLeft(_trjErrLbl.rectTransform, 6f, 75f, 112f, 12f);
            _trjErrLbl.fontSize = 7.0f * VectorResources.FontScale;
            _trjErrLbl.alignment = TextAlignmentOptions.Left;

            VectorResources.SetTopLeft(_warpBg.rectTransform, 6f, 91f, 54f, 19f);
            VectorResources.SetTopLeft(_execBg.rectTransform, 64f, 91f, 54f, 19f);
            VectorResources.SetTopLeft(_tuneBg.rectTransform, 6f, 113f, 82f, 19f);
            VectorResources.SetTopLeft(_delBg.rectTransform, 92f, 113f, 26f, 19f);
        }

        private void ApplySideLayout(bool flipped)
        {
            var nodeRt = _nodePaneObj.GetComponent<RectTransform>();
            var seamRt = _nodeSeamObj.GetComponent<RectTransform>();
            var slRt = _stepSlider.GetComponent<RectTransform>();
            bool horizLeft = Frame.WingAxis == WingDockAxis.Horizontal && Frame.IsWingFlippedLeft;
            bool growLeft = Frame.IsRightHalfOfScreen || horizLeft;
            bool growUp = Frame.IsBottomHalfOfScreen;

            if (_variant == WidgetLayoutVariant.HorizontalSlim)
            {
                if (growLeft)
                {
                    if (_lastHasNode)
                    {
                        VectorResources.SetTopLeft(nodeRt, 0f, 0f, 267f, 58f);
                        VectorResources.SetTopLeft(seamRt, 267f, 0f, 1f, 58f);
                        VectorResources.SetTopLeft(_sec1Rt, 268f, 0f, 224f, 58f);
                    }
                    else
                    {
                        VectorResources.SetTopLeft(_sec1Rt, 0f, 0f, 224f, 58f);
                    }
                }
                else
                {
                    VectorResources.SetTopLeft(_sec1Rt, 0f, 0f, 224f, 58f);
                    VectorResources.SetTopLeft(seamRt, 224f, 0f, 1f, 58f);
                    VectorResources.SetTopLeft(nodeRt, 225f, 0f, 267f, 58f);
                }
            }
            else if (_variant == WidgetLayoutVariant.Vertical)
            {
                if (growUp)
                {
                    if (_lastHasNode)
                    {
                        VectorResources.SetTopLeft(nodeRt, 0f, 0f, 166f, 117f);
                        VectorResources.SetTopLeft(seamRt, 0f, 117f, 166f, 1f);
                        VectorResources.SetTopLeft(_sec1Rt, 0f, 118f, 166f, 106f);
                    }
                    else
                    {
                        VectorResources.SetTopLeft(_sec1Rt, 0f, 0f, 166f, 106f);
                    }
                }
                else
                {
                    VectorResources.SetTopLeft(_sec1Rt, 0f, 0f, 166f, 106f);
                    VectorResources.SetTopLeft(seamRt, 0f, 106f, 166f, 1f);
                    VectorResources.SetTopLeft(nodeRt, 0f, 107f, 166f, 117f);
                }
            }
            else if (_variant == WidgetLayoutVariant.VerticalSlim)
            {
                if (growUp)
                {
                    if (_lastHasNode)
                    {
                        VectorResources.SetTopLeft(nodeRt, 0f, 0f, 124f, 139f);
                        VectorResources.SetTopLeft(seamRt, 0f, 139f, 124f, 1f);
                        VectorResources.SetTopLeft(_sec1Rt, 0f, 140f, 124f, 118f);
                    }
                    else
                    {
                        VectorResources.SetTopLeft(_sec1Rt, 0f, 0f, 124f, 118f);
                    }
                }
                else
                {
                    VectorResources.SetTopLeft(_sec1Rt, 0f, 0f, 124f, 118f);
                    VectorResources.SetTopLeft(seamRt, 0f, 118f, 124f, 1f);
                    VectorResources.SetTopLeft(nodeRt, 0f, 119f, 124f, 139f);
                }
            }
            else
            {
                if (growLeft)
                {
                    if (_lastHasNode)
                    {
                        VectorResources.SetTopLeft(nodeRt, 0f, 0f, 166f, 118f);
                        VectorResources.SetTopLeft(seamRt, 166f, 0f, 1f, 118f);
                        VectorResources.SetTopLeft(_sec1Rt, 167f, 0f, 136f, 118f);
                    }
                    else
                    {
                        VectorResources.SetTopLeft(_sec1Rt, 0f, 0f, 136f, 118f);
                    }
                }
                else
                {
                    VectorResources.SetTopLeft(_sec1Rt, 0f, 0f, 136f, 118f);
                    VectorResources.SetTopLeft(seamRt, 136f, 0f, 1f, 118f);
                    VectorResources.SetTopLeft(nodeRt, 137f, 0f, 166f, 118f);
                }
            }

            if (horizLeft)
            {
                VectorResources.SetTopLeft(_tuneClsBg.rectTransform, 4f, 4f, 13f, 16f);
                VectorResources.SetTopLeft(_tuneDnBg.rectTransform, 19f, 4f, 16f, 16f);
                VectorResources.SetTopLeft(slRt, 38f, 8f, 80f, 8f);
                VectorResources.SetTopLeft(_tuneUpBg.rectTransform, 121f, 4f, 16f, 16f);
                VectorResources.SetTopLeft(_stepValLbl.rectTransform, 139f, 5f, 28f, 14f);
            }
            else
            {
                VectorResources.SetTopLeft(_tuneDnBg.rectTransform, 5f, 4f, 16f, 16f);
                VectorResources.SetTopLeft(slRt, 24f, 8f, 82f, 8f);
                VectorResources.SetTopLeft(_tuneUpBg.rectTransform, 109f, 4f, 16f, 16f);
                VectorResources.SetTopLeft(_stepValLbl.rectTransform, 127f, 5f, 26f, 14f);
                VectorResources.SetTopLeft(_tuneClsBg.rectTransform, 155f, 4f, 13f, 16f);
            }
        }

        private void DeleteFirstNode()
        {
            ManeuverNode n = GetFirstNode();
            if (n == null) return;
            _mc?.RecordUndoBeforeEdit(0);
            n.RemoveSelf();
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
            {
                _lastHasNode = hasNode;
                _nodeSeamObj.SetActive(hasNode);
                _nodePaneObj.SetActive(hasNode);
                if (!hasNode) SetTuneOpen(false);
                GetCoreDimensions(hasNode, out float cw, out float ch);
                bool anchorRight = (_variant == WidgetLayoutVariant.Default || _variant == WidgetLayoutVariant.HorizontalSlim)
                    && (Frame.IsRightHalfOfScreen || Frame.IsWingFlippedLeft);
                bool anchorBottom = (_variant == WidgetLayoutVariant.Vertical || _variant == WidgetLayoutVariant.VerticalSlim)
                    && Frame.IsBottomHalfOfScreen;
                Frame.SetCoreSize(cw, ch, anchorRightEdge: anchorRight, anchorBottomEdge: anchorBottom);
                ApplySideLayout(_variant == WidgetLayoutVariant.HorizontalSlim ? Frame.IsWingFlippedUp : Frame.IsWingFlippedLeft);
            }

            double reqDv = hasNode ? node.GetBurnVector(v.orbit).magnitude : 0.0;
            float marginEnd = stageDv > 1.0 ? Mathf.Clamp01((float)(reqDv / stageDv)) : 0f;
            if (Mathf.Abs(marginEnd - _lastMarginEnd) > 0.004f)
            {
                _lastMarginEnd = marginEnd;
                _marginBar.ProgressEnd = marginEnd;
                _marginBar.SetVerticesDirty();
            }

            if (!hasNode) return;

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
                _mc.PollNode0(v, includeFiniteBurn: false);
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
            else
            {
                _fmt.Clear(); _fmt.Append("STG "); _fmt.AppendFixed(Math.Max(0.0, totalDv - reqDv), 0, true); _fmt.Commit(_postDvLbl);
                _postDvLbl.color = VectorResources.Amber;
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
            bool showMcLine = !showTrj && _mc != null && _mc.IsInstalled &&
                ((_mc.Finite0.Valid && (_mc.Finite0.ImpactWarning || _mc.Finite0.GravLossDv >= 5.0)) ||
                 (_mc.Arrival0.Valid && _mc.Arrival0.HasEncounter));

            bool showSubLine = showTrj || showMcLine;
            if (_trjErrLbl.gameObject.activeSelf != showSubLine)
                _trjErrLbl.gameObject.SetActive(showSubLine);
            if (showTrj)
            {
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
                if (_mc.Finite0.Valid && _mc.Finite0.ImpactWarning)
                {
                    _fmt.Append("FINITE IMPACT WARN");
                    _trjErrLbl.color = VectorResources.Danger;
                }
                else if (_mc.Arrival0.Valid && _mc.Arrival0.HasEncounter)
                {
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
                    _trjErrLbl.color = _mc.Arrival0.PeAltitude < 0.0 ? VectorResources.Danger : VectorResources.Accent;
                }
                else
                {
                    _fmt.Append("FINITE GL ");
                    _fmt.AppendFixed(_mc.Finite0.GravLossDv, 1);
                    _fmt.Append(" m/s");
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
