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
    /// Ultra-slim 3-section Maneuver & Delta-V module + Translated Flight Planner (DESIGN_GUIDE.md + maneuver.html):
    /// - Section 1 (136px): DYN|VAC|ASL + compact KSP Planner button, Stage ΔV, margin bar, Total ΔV, TWR, burn.
    /// - Section 2 (166px): AUTO-HIDES completely when no Maneuver Node exists (core shrinks cleanly to 136px, 0px shift!).
    /// - Section 3 (Right wing 148px): Node Tuner with decade slider (0.01..1k m/s) + direct PRO/NML/RAD inputs + ±1 ORB.
    /// - Header-draggable fixed-height Flight Planner popup (ORBIT | RENDEZVOUS, no step numbers, no spin arrows).
    /// </summary>
    public sealed class ManeuverWidget
    {
        public WidgetFrame Frame { get; }

        private readonly MechJebBridge _mj;
        private readonly ZeroAllocFormatter _fmt = new ZeroAllocFormatter(48);

        // Section 1
        private RectTransform _sec1Rt;
        private int _atmoMode; // 0=DYN, 1=VAC, 2=ASL
        private readonly VectorRectGraphic[] _atmoBgs = new VectorRectGraphic[3];
        private readonly TextMeshProUGUI[] _atmoLbls = new TextMeshProUGUI[3];
        private TextMeshProUGUI _stageDvLbl, _atmoTag, _totalDvLbl, _twrLbl, _stageBurnLbl;
        private VectorRectGraphic _marginBar;

        // Section 2 (Auto-hides when no node)
        private GameObject _nodeSeamObj, _nodePaneObj;
        private TextMeshProUGUI _nodePhaseLbl, _tNodeLbl, _nodeDvLbl, _burnTimeLbl, _startInLbl, _postDvLbl;
        private VectorRectGraphic _execBg, _tuneBg;
        private TextMeshProUGUI _execLbl, _tuneLbl;

        // Section 3 (Tune Wing)
        private int _stepExp; // -2..3
        private Slider _stepSlider;
        private TextMeshProUGUI _stepValLbl;
        private VectorRectGraphic _tuneDnBg, _tuneUpBg, _tuneClsBg;
        private TMP_InputField _proInp, _nmlInp, _radInp;

        // Flight Planner Popup
        private PopupFrame _plannerPopup;
        private VectorRectGraphic _tabOrbBg, _tabRdvBg;
        private TextMeshProUGUI _tabOrbLbl, _tabRdvLbl;
        private GameObject _orbPane, _rdvPane;
        private int _selectedOp; // 0=CIRC, 1=AP, 2=PE, 3=MATCH PLANE
        private int _selectedTiming; // 0=AP, 1=PE, 2=NOW
        private readonly VectorRectGraphic[] _opBgs = new VectorRectGraphic[4];
        private readonly TextMeshProUGUI[] _opLbls = new TextMeshProUGUI[4];
        private readonly VectorRectGraphic[] _tmBgs = new VectorRectGraphic[3];
        private readonly TextMeshProUGUI[] _tmLbls = new TextMeshProUGUI[3];
        private TMP_InputField _altKmInp;
        private TextMeshProUGUI _rdvTgtLbl, _rdvIncLbl;

        private bool _lastHasNode = true;
        private float _nextPoll;

        public ManeuverWidget(Transform canvasRoot, MechJebBridge mj)
        {
            _mj = mj;
            Frame = WidgetFrame.Create("maneuver", canvasRoot, 303f, 118f, 148f);
            BuildSection1();
            BuildSection2();
            BuildTuneWing();
            BuildFlightPlannerPopup(canvasRoot);
            SetAtmoMode(0);
            Frame.OnWingSideChanged += ApplySideLayout;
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
            VectorResources.CreateButton("PlannerBtn", root, "", 11f, OpenPlanner, out var pBg, out var pLbl);
            VectorResources.SetButtonStyle(pBg, pLbl, VectorResources.Surface1, new Color(0.961f, 0.620f, 0.043f, 0.45f), VectorResources.Amber);
            pBg.Glyph = VectorGlyphType.ManeuverNode;
            pBg.GlyphColor = VectorResources.Amber;
            pBg.SetVerticesDirty();
            VectorResources.SetTopLeft(pBg.rectTransform, 108f, 6f, 22f, 17f);

            _stageDvLbl = VectorResources.CreateText("StageDv", root, "0 m/s", 13.8f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(_stageDvLbl.rectTransform, 7f, 26f, 94f, 25f);

            _atmoTag = VectorResources.CreateText("AtmoTag", root, "VAC", 7.8f, VectorResources.FgMuted, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_atmoTag.rectTransform, 98f, 30f, 32f, 18f);

            _marginBar = VectorResources.CreatePanel("MarginBar", root, new Color(1f, 1f, 1f, 0.14f), Color.clear, 0f);
            _marginBar.UseProgressFill = true;
            _marginBar.ProgressColor = VectorResources.Amber;
            VectorResources.SetTopLeft(_marginBar.rectTransform, 7f, 56f, 122f, 3f);

            var seam = VectorResources.CreatePanel("S1Seam", root, VectorResources.LineSoft, Color.clear, 0f);
            VectorResources.SetTopLeft(seam.rectTransform, 7f, 67f, 122f, 1f);

            var totK = VectorResources.CreateText("TotK", root, "TOTAL", 8f, VectorResources.FgMuted, TextAlignmentOptions.Left);
            VectorResources.SetTopLeft(totK.rectTransform, 7f, 73f, 40f, 14f);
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

            _nodePhaseLbl = VectorResources.CreateText("NPhase", _nodePaneObj.transform, "NODE #1 · RDY", 8f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(_nodePhaseLbl.rectTransform, 7f, 7f, 84f, 13f);
            _tNodeLbl = VectorResources.CreateText("TNode", _nodePaneObj.transform, "T-00m00s", 9f, VectorResources.Fg, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(_tNodeLbl.rectTransform, 92f, 6f, 67f, 14f);

            _nodeDvLbl = VectorResources.CreateText("NodeDv", _nodePaneObj.transform, "0.0 m/s", 13.8f, VectorResources.Amber, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(_nodeDvLbl.rectTransform, 7f, 25f, 108f, 25f);
            _burnTimeLbl = VectorResources.CreateText("BurnT", _nodePaneObj.transform, "0.0s", 8.5f, VectorResources.Fg2, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_burnTimeLbl.rectTransform, 114f, 29f, 45f, 18f);

            var sep = VectorResources.CreatePanel("NSep", _nodePaneObj.transform, VectorResources.LineSoft, Color.clear, 0f);
            VectorResources.SetTopLeft(sep.rectTransform, 7f, 58f, 152f, 1f);

            _startInLbl = VectorResources.CreateText("StartIn", _nodePaneObj.transform, "IN -00m00s", 8.5f, VectorResources.Fg2, TextAlignmentOptions.Left);
            VectorResources.SetTopLeft(_startInLbl.rectTransform, 7f, 66f, 84f, 14f);
            _postDvLbl = VectorResources.CreateText("PostDv", _nodePaneObj.transform, "+0", 9f, VectorResources.Ok, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(_postDvLbl.rectTransform, 92f, 66f, 67f, 14f);

            VectorResources.CreateButton("WarpNode", _nodePaneObj.transform, "WARP", 7.5f, WarpToNextNode, out var wBg, out _);
            VectorResources.SetTopLeft(wBg.rectTransform, 7f, 90f, 42f, 20f);

            VectorResources.CreateButton("ExecNode", _nodePaneObj.transform, "EXEC", 7.5f, ToggleExecNode, out _execBg, out _execLbl);
            VectorResources.SetButtonStyle(_execBg, _execLbl, VectorResources.AmberFill, VectorResources.Amber, VectorResources.Amber);
            VectorResources.SetTopLeft(_execBg.rectTransform, 52f, 90f, 42f, 20f);

            VectorResources.CreateButton("TuneNode", _nodePaneObj.transform, "TUNE", 7.5f, ToggleTuneWing, out _tuneBg, out _tuneLbl);
            VectorResources.SetTopLeft(_tuneBg.rectTransform, 97f, 90f, 40f, 20f);

            VectorResources.CreateButton("DelNode", _nodePaneObj.transform, "×", 10f, DeleteFirstNode, out var dBg, out _);
            VectorResources.SetTopLeft(dBg.rectTransform, 140f, 90f, 19f, 20f);
        }

        private void BuildTuneWing()
        {
            Transform w = Frame.WingRect;

            VectorResources.CreateButton("StDn", w, "-", 10f, () => SetStepExp(_stepExp - 1), out _tuneDnBg, out _);
            VectorResources.SetTopLeft(_tuneDnBg.rectTransform, 6f, 6f, 16f, 17f);

            var slGo = VectorResources.CreateUIObject("StepSl", w);
            VectorResources.SetTopLeft(slGo.GetComponent<RectTransform>(), 25f, 10f, 66f, 9f);
            var tr = VectorResources.CreatePanel("T", slGo.transform, VectorResources.Surface2, Color.clear, 0f, true);
            VectorResources.Stretch(tr.rectTransform, 0f, 3f, 0f, 3f);
            var ha = VectorResources.CreateUIObject("H", slGo.transform);
            VectorResources.Stretch(ha.GetComponent<RectTransform>());
            var hi = VectorResources.CreatePanel("Knob", ha.transform, VectorResources.Accent, VectorResources.WellBg, 1f, true);
            hi.rectTransform.sizeDelta = new Vector2(6f, 10f);

            _stepSlider = slGo.AddComponent<Slider>();
            _stepSlider.minValue = -2; _stepSlider.maxValue = 3; _stepSlider.wholeNumbers = true; _stepSlider.value = 0;
            _stepSlider.handleRect = hi.rectTransform;
            _stepSlider.onValueChanged.AddListener(v => SetStepExp(Mathf.RoundToInt(v)));

            VectorResources.CreateButton("StUp", w, "+", 10f, () => SetStepExp(_stepExp + 1), out _tuneUpBg, out _);
            VectorResources.SetTopLeft(_tuneUpBg.rectTransform, 94f, 6f, 16f, 17f);

            _stepValLbl = VectorResources.CreateText("StVal", w, "1", 8.5f, VectorResources.Accent, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(_stepValLbl.rectTransform, 112f, 7f, 20f, 14f);

            VectorResources.CreateButton("ClsTune", w, "×", 10f, () => SetTuneOpen(false), out _tuneClsBg, out var clLbl);
            VectorResources.SetButtonStyle(_tuneClsBg, clLbl, Color.clear, Color.clear, VectorResources.FgMuted);
            VectorResources.SetTopLeft(_tuneClsBg.rectTransform, 133f, 6f, 12f, 16f);

            _proInp = BuildTuneAxisRow(w, "PRO", VectorResources.Ok, 29f, d => NudgeNode(0, d), s => SetNodeAxis(0, s));
            _nmlInp = BuildTuneAxisRow(w, "NML", VectorResources.Normal, 51f, d => NudgeNode(1, d), s => SetNodeAxis(1, s));
            _radInp = BuildTuneAxisRow(w, "RAD", VectorResources.Radial, 73f, d => NudgeNode(2, d), s => SetNodeAxis(2, s));

            VectorResources.CreateButton("OrbPrev", w, "-1 ORB", 7.5f, () => ShiftNodeOrbit(-1), out var opBg, out _);
            VectorResources.SetTopLeft(opBg.rectTransform, 6f, 96f, 66f, 16f);

            VectorResources.CreateButton("OrbNext", w, "+1 ORB", 7.5f, () => ShiftNodeOrbit(1), out var onBg, out _);
            VectorResources.SetTopLeft(onBg.rectTransform, 76f, 96f, 66f, 16f);
        }

        private TMP_InputField BuildTuneAxisRow(Transform parent, string tag, Color col, float y, Action<int> onNudge, Action<string> onSet)
        {
            var l = VectorResources.CreateText("L_" + tag, parent, tag, 7.5f, col, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(l.rectTransform, 6f, y, 22f, 18f);

            VectorResources.CreateButton("M_" + tag, parent, "-", 10f, () => onNudge(-1), out var mBg, out _);
            VectorResources.SetTopLeft(mBg.rectTransform, 30f, y, 17f, 18f);

            var inp = VectorResources.CreateInputField("I_" + tag, parent, "+0.0", "0", 8.5f, TMP_InputField.ContentType.DecimalNumber, TextAlignmentOptions.Center);
            VectorResources.SetTopLeft(inp.GetComponent<RectTransform>(), 50f, y, 72f, 18f);
            inp.onEndEdit.AddListener(s => onSet(s));

            VectorResources.CreateButton("P_" + tag, parent, "+", 10f, () => onNudge(1), out var pBg, out _);
            VectorResources.SetTopLeft(pBg.rectTransform, 125f, y, 17f, 18f);
            return inp;
        }

        private void BuildFlightPlannerPopup(Transform canvasRoot)
        {
            // Minimal Compact Fixed-Height Flight Planner (404x266px, header-draggable, 0px drift, no-ui-bullshit)
            _plannerPopup = PopupFrame.Create("FlightPlanner", canvasRoot, 404f, 266f, 26f, 28f);

            VectorResources.CreateButton("PlOrb", _plannerPopup.HeaderRect, "ORBIT", 8.5f, () => SwitchPlannerTab(true), out _tabOrbBg, out _tabOrbLbl);
            VectorResources.SetTopLeft(_tabOrbBg.rectTransform, 8f, 4f, 58f, 18f);

            VectorResources.CreateButton("PlRdv", _plannerPopup.HeaderRect, "RENDEZVOUS", 8.5f, () => SwitchPlannerTab(false), out _tabRdvBg, out _tabRdvLbl);
            VectorResources.SetTopLeft(_tabRdvBg.rectTransform, 68f, 4f, 82f, 18f);

            // ORBIT TAB
            _orbPane = VectorResources.CreateUIObject("OrbPane", _plannerPopup.BodyRect);
            VectorResources.Stretch(_orbPane.GetComponent<RectTransform>());

            string[] ops = { "CIRCULARIZE", "CHANGE AP", "CHANGE PE", "MATCH PLANE" };
            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                VectorResources.CreateButton("Op_" + i, _orbPane.transform, ops[i], 8f, () => { _selectedOp = idx; RefreshPlannerStyles(); }, out _opBgs[i], out _opLbls[i]);
                VectorResources.SetTopLeft(_opBgs[i].rectTransform, i * 98f, 2f, 94f, 24f);
            }

            var well = VectorResources.CreatePanel("OpWell", _orbPane.transform, VectorResources.WellBg, VectorResources.Line, 1f);
            VectorResources.SetTopLeft(well.rectTransform, 0f, 34f, 388f, 154f);

            var tmLbl = VectorResources.CreateText("TmLbl", well.transform, "BURN AT", 8f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(tmLbl.rectTransform, 10f, 14f, 80f, 16f);

            string[] tms = { "NEXT AP", "NEXT PE", "NOW" };
            for (int i = 0; i < 3; i++)
            {
                int idx = i;
                VectorResources.CreateButton("Tm_" + i, well.transform, tms[i], 8f, () => { _selectedTiming = idx; RefreshPlannerStyles(); }, out _tmBgs[i], out _tmLbls[i]);
                VectorResources.SetTopLeft(_tmBgs[i].rectTransform, 198f + i * 60f, 11f, 58f, 20f);
            }

            var altLbl = VectorResources.CreateText("AltLbl", well.transform, "TARGET ALT (km)", 8f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(altLbl.rectTransform, 10f, 50f, 120f, 16f);

            _altKmInp = VectorResources.CreateInputField("AltKmInp", well.transform, "400", "km", 9.5f, TMP_InputField.ContentType.DecimalNumber, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_altKmInp.GetComponent<RectTransform>(), 298f, 47f, 78f, 22f);

            // RENDEZVOUS TAB (Clean single-line action rows, NO step numbers, NO filler subtitles)
            _rdvPane = VectorResources.CreateUIObject("RdvPane", _plannerPopup.BodyRect);
            VectorResources.Stretch(_rdvPane.GetComponent<RectTransform>());
            _rdvPane.SetActive(false);

            var telem = VectorResources.CreatePanel("RdvTelem", _rdvPane.transform, VectorResources.WellBg, VectorResources.Line, 1f);
            VectorResources.SetTopLeft(telem.rectTransform, 0f, 2f, 388f, 24f);
            _rdvTgtLbl = VectorResources.CreateText("RdvTgt", telem.transform, "NO TARGET", 9f, VectorResources.Accent, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(_rdvTgtLbl.rectTransform, 8f, 3f, 220f, 18f);
            _rdvIncLbl = VectorResources.CreateText("RdvInc", telem.transform, "INC --", 9f, VectorResources.Amber, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            VectorResources.SetTopLeft(_rdvIncLbl.rectTransform, 240f, 3f, 140f, 18f);

            BuildRdvRow(_rdvPane.transform, "ALIGN PLANES",   34f, () => PlotOrbitalOp(3, false));
            BuildRdvRow(_rdvPane.transform, "CIRCULARIZE",    66f, () => PlotOrbitalOp(0, false));
            BuildRdvRow(_rdvPane.transform, "MATCH VELOCITY", 98f, () => PlotMatchVelocity(false));

            // Footer CTAs
            VectorResources.CreateButton("PlClear", _plannerPopup.FooterRect, "CLEAR", 8f, DeleteAllNodes, out var clBg, out var clLbl);
            VectorResources.SetButtonStyle(clBg, clLbl, Color.clear, VectorResources.Line, VectorResources.FgMuted);
            VectorResources.SetTopLeft(clBg.rectTransform, 186f, 5f, 54f, 18f);

            VectorResources.CreateButton("PlCreate", _plannerPopup.FooterRect, "CREATE", 8f, () => PlotOrbitalOp(_selectedOp, false), out var crBg, out _);
            VectorResources.SetTopLeft(crBg.rectTransform, 244f, 5f, 60f, 18f);

            VectorResources.CreateButton("PlExec", _plannerPopup.FooterRect, "CREATE & EXEC", 8f, () => PlotOrbitalOp(_selectedOp, true), out var exBg, out var exLbl);
            VectorResources.SetButtonStyle(exBg, exLbl, VectorResources.AmberFill, VectorResources.Amber, VectorResources.Amber);
            VectorResources.SetTopLeft(exBg.rectTransform, 308f, 5f, 88f, 18f);

            SwitchPlannerTab(true);
            RefreshPlannerStyles();
        }

        private void BuildRdvRow(Transform parent, string label, float y, Action onPlot)
        {
            var row = VectorResources.CreatePanel("Rdv_" + label, parent, VectorResources.Surface1, VectorResources.Line, 1f);
            VectorResources.SetTopLeft(row.rectTransform, 0f, y, 388f, 26f);
            var txt = VectorResources.CreateText("N", row.transform, label, 8.5f, VectorResources.Fg, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(txt.rectTransform, 8f, 3f, 260f, 20f);
            VectorResources.CreateButton("P", row.transform, "PLOT", 8f, onPlot, out var bg, out var pl);
            VectorResources.SetButtonStyle(bg, pl, VectorResources.AmberFill, VectorResources.Amber, VectorResources.Amber);
            VectorResources.SetTopLeft(bg.rectTransform, 330f, 4f, 50f, 18f);
        }

        public void OpenPlanner()
        {
            _plannerPopup.Show();
            UpdateRendezvousHeader();
        }

        private void SwitchPlannerTab(bool orbit)
        {
            _orbPane.SetActive(orbit);
            _rdvPane.SetActive(!orbit);
            VectorResources.SetButtonStyle(_tabOrbBg, _tabOrbLbl, orbit ? VectorResources.Amber : VectorResources.WellBg, VectorResources.Line, orbit ? VectorResources.WellBg : VectorResources.FgMuted);
            VectorResources.SetButtonStyle(_tabRdvBg, _tabRdvLbl, !orbit ? VectorResources.Amber : VectorResources.WellBg, VectorResources.Line, !orbit ? VectorResources.WellBg : VectorResources.FgMuted);
            if (!orbit) UpdateRendezvousHeader();
        }

        private void RefreshPlannerStyles()
        {
            for (int i = 0; i < 4; i++)
                VectorResources.SetButtonStyle(_opBgs[i], _opLbls[i],
                    i == _selectedOp ? VectorResources.AmberFill : VectorResources.Surface1,
                    i == _selectedOp ? VectorResources.Amber : VectorResources.Line,
                    i == _selectedOp ? VectorResources.Amber : VectorResources.Fg2);
            for (int i = 0; i < 3; i++)
                VectorResources.SetButtonStyle(_tmBgs[i], _tmLbls[i],
                    i == _selectedTiming ? VectorResources.Fg : VectorResources.PanelBg,
                    VectorResources.Line,
                    i == _selectedTiming ? VectorResources.WellBg : VectorResources.FgMuted);
        }

        private void UpdateRendezvousHeader()
        {
            var tgt = FlightGlobals.fetch.VesselTarget;
            Vessel v = FlightGlobals.ActiveVessel;
            if (tgt == null || v == null || v.orbit == null)
            {
                _rdvTgtLbl.text = "NO TARGET SELECTED";
                _rdvIncLbl.text = "INC --";
                return;
            }
            _rdvTgtLbl.text = tgt.GetDisplayName().ToUpperInvariant();
            Orbit to = tgt.GetOrbit();
            if (to != null)
            {
                double relInc = Vector3d.Angle(v.orbit.GetOrbitNormal(), to.GetOrbitNormal());
                _rdvIncLbl.text = $"INC {relInc:0.00}°";
            }
        }

        /// <summary>
        /// Pure analytical Keplerian node solver (works natively even without MechJeb;
        /// pairs with MechJeb NodeExecutor when CREATE & EXEC is requested).
        /// </summary>
        private void PlotOrbitalOp(int op, bool execNow)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null || v.orbit == null || v.patchedConicSolver == null) return;
            Orbit o = v.orbit;
            double utNow = Planetarium.GetUniversalTime();
            double mu = o.referenceBody.gravParameter;
            double bodyR = o.referenceBody.Radius;

            double burnUt = _selectedTiming == 0 ? utNow + o.timeToAp
                : (_selectedTiming == 1 ? utNow + o.timeToPe : utNow + 30.0);

            double targetAltKm = 400.0;
            double.TryParse(_altKmInp.text.Replace(',', '.').Trim(), out targetAltKm);
            double targetR = bodyR + Math.Max(10.0, targetAltKm) * 1000.0;

            Vector3d rVec = o.getRelativePositionAtUT(burnUt);
            Vector3d vVec = o.getOrbitalVelocityAtUT(burnUt);
            double rMag = rVec.magnitude;
            Vector3d dv = Vector3d.zero;

            if (op == 0) // Circularize
            {
                double vCirc = Math.Sqrt(mu / rMag);
                Vector3d horizDir = Vector3d.Exclude(rVec.normalized, vVec).normalized;
                dv = horizDir * vCirc - vVec;
            }
            else if (op == 1 || op == 2) // Change Ap or Pe
            {
                double newSma = 0.5 * (rMag + targetR);
                double vNew = Math.Sqrt(Math.Max(0.0, mu * (2.0 / rMag - 1.0 / newSma)));
                dv = vVec.normalized * (vNew - vVec.magnitude);
            }
            else if (op == 3) // Match target plane at nearest node
            {
                Orbit to = FlightGlobals.fetch.VesselTarget?.GetOrbit();
                if (to != null)
                {
                    Vector3d n1 = o.GetOrbitNormal().normalized;
                    Vector3d n2 = to.GetOrbitNormal().normalized;
                    double incRad = Vector3d.Angle(n1, n2) * Math.PI / 180.0;
                    double dvMag = 2.0 * vVec.magnitude * Math.Sin(incRad * 0.5);
                    dv = Vector3d.Cross(n1, Vector3d.Cross(n2, n1)).normalized * dvMag;
                }
            }

            CreateNodeFromWorldDv(v, burnUt, dv, execNow);
            _plannerPopup.Hide();
        }

        private void PlotMatchVelocity(bool execNow)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            Orbit to = FlightGlobals.fetch.VesselTarget?.GetOrbit();
            if (v == null || v.orbit == null || to == null) return;
            double burnUt = Planetarium.GetUniversalTime() + 60.0;
            Vector3d dv = to.getOrbitalVelocityAtUT(burnUt) - v.orbit.getOrbitalVelocityAtUT(burnUt);
            CreateNodeFromWorldDv(v, burnUt, dv, execNow);
            _plannerPopup.Hide();
        }

        private void CreateNodeFromWorldDv(Vessel v, double ut, Vector3d worldDv, bool execNow)
        {
            Orbit o = v.orbit;
            Vector3d pro = o.getOrbitalVelocityAtUT(ut).normalized;
            Vector3d nml = o.GetOrbitNormal().normalized;
            Vector3d rad = Vector3d.Cross(pro, nml).normalized;

            Vector3d nodeDv = new Vector3d(
                Vector3d.Dot(worldDv, rad),
                Vector3d.Dot(worldDv, nml),
                Vector3d.Dot(worldDv, pro));

            ManeuverNode node = v.patchedConicSolver.AddManeuverNode(ut);
            node.OnGizmoUpdated(nodeDv, ut);
            if (execNow && _mj.HasVesselMechJeb)
                _mj.ExecuteNextNode();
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
        }

        private ManeuverNode GetFirstNode()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null || v.patchedConicSolver == null || v.patchedConicSolver.maneuverNodes.Count == 0) return null;
            return v.patchedConicSolver.maneuverNodes[0];
        }

        private void NudgeNode(int axis, int dir)
        {
            ManeuverNode n = GetFirstNode();
            if (n == null) return;
            double delta = dir * Math.Pow(10.0, _stepExp);
            Vector3d d = n.DeltaV;
            if (axis == 0) d.z += delta;      // Prograde
            else if (axis == 1) d.y += delta; // Normal
            else d.x += delta;                // Radial
            n.OnGizmoUpdated(d, n.UT);
        }

        private void SetNodeAxis(int axis, string txt)
        {
            ManeuverNode n = GetFirstNode();
            if (n == null || !double.TryParse(txt.Replace(',', '.').Trim(), out double val)) return;
            Vector3d d = n.DeltaV;
            if (axis == 0) d.z = val;
            else if (axis == 1) d.y = val;
            else d.x = val;
            n.OnGizmoUpdated(d, n.UT);
        }

        private void ShiftNodeOrbit(int dir)
        {
            ManeuverNode n = GetFirstNode();
            Vessel v = FlightGlobals.ActiveVessel;
            if (n == null || v == null || v.orbit == null) return;
            double nextUt = Math.Max(Planetarium.GetUniversalTime() + 10.0, n.UT + dir * v.orbit.period);
            n.OnGizmoUpdated(n.DeltaV, nextUt);
        }

        private void WarpToNextNode()
        {
            ManeuverNode n = GetFirstNode();
            if (n != null && TimeWarp.fetch != null)
                TimeWarp.fetch.WarpTo(Math.Max(Planetarium.GetUniversalTime(), n.UT - 60.0));
        }

        public void ToggleExecNode()
        {
            if (!_mj.HasVesselMechJeb) return;
            if (_mj.IsNodeExecuting()) _mj.AbortNodeExecution();
            else _mj.ExecuteNextNode();
        }

        private void ApplySideLayout(bool flippedLeft)
        {
            var nodeRt = _nodePaneObj.GetComponent<RectTransform>();
            var seamRt = _nodeSeamObj.GetComponent<RectTransform>();
            var slRt = _stepSlider.GetComponent<RectTransform>();

            if (flippedLeft)
            {
                if (_lastHasNode)
                {
                    // Place Node section on LEFT directly next to left-opening TUNE wing; dV on RIGHT!
                    VectorResources.SetTopLeft(nodeRt, 0f, 0f, 166f, 118f);
                    VectorResources.SetTopLeft(seamRt, 166f, 0f, 1f, 118f);
                    VectorResources.SetTopLeft(_sec1Rt, 167f, 0f, 136f, 118f);
                }
                else
                {
                    VectorResources.SetTopLeft(_sec1Rt, 0f, 0f, 136f, 118f);
                }

                VectorResources.SetTopLeft(_tuneClsBg.rectTransform, 5f, 6f, 12f, 16f);
                VectorResources.SetTopLeft(_tuneDnBg.rectTransform, 20f, 6f, 16f, 17f);
                VectorResources.SetTopLeft(slRt, 39f, 10f, 62f, 9f);
                VectorResources.SetTopLeft(_tuneUpBg.rectTransform, 104f, 6f, 16f, 17f);
                VectorResources.SetTopLeft(_stepValLbl.rectTransform, 122f, 7f, 20f, 14f);
            }
            else
            {
                VectorResources.SetTopLeft(_sec1Rt, 0f, 0f, 136f, 118f);
                VectorResources.SetTopLeft(seamRt, 136f, 0f, 1f, 118f);
                VectorResources.SetTopLeft(nodeRt, 137f, 0f, 166f, 118f);

                VectorResources.SetTopLeft(_tuneDnBg.rectTransform, 6f, 6f, 16f, 17f);
                VectorResources.SetTopLeft(slRt, 25f, 10f, 66f, 9f);
                VectorResources.SetTopLeft(_tuneUpBg.rectTransform, 94f, 6f, 16f, 17f);
                VectorResources.SetTopLeft(_stepValLbl.rectTransform, 112f, 7f, 20f, 14f);
                VectorResources.SetTopLeft(_tuneClsBg.rectTransform, 133f, 6f, 12f, 16f);
            }
        }

        private void DeleteFirstNode() => GetFirstNode()?.RemoveSelf();

        private void DeleteAllNodes()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v?.patchedConicSolver == null) return;
            while (v.patchedConicSolver.maneuverNodes.Count > 0)
                v.patchedConicSolver.maneuverNodes[0].RemoveSelf();
        }

        public void UpdateFrame(Vessel v)
        {
            if (v == null || !Frame.gameObject.activeInHierarchy) return;
            if (Time.unscaledTime < _nextPoll) return;
            _nextPoll = Time.unscaledTime + 0.1f; // 10 Hz

            // Section 1: Stage & Total ΔV via stock vessel.VesselDeltaV (0 custom simulation!)
            double stageDv = 0.0, totalDv = 0.0, twr = 0.0, stageBurn = 0.0;
            if (v.VesselDeltaV != null)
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

            // Section 2: Context Auto-Hide when no Maneuver Node exists (anchors right edge when on right side!)
            ManeuverNode node = GetFirstNode();
            bool hasNode = node != null;
            if (hasNode != _lastHasNode)
            {
                _lastHasNode = hasNode;
                _nodeSeamObj.SetActive(hasNode);
                _nodePaneObj.SetActive(hasNode);
                if (!hasNode) SetTuneOpen(false);
                Frame.SetCoreSize(hasNode ? 303f : 136f, 118f, Frame.IsWingFlippedLeft);
                ApplySideLayout(Frame.IsWingFlippedLeft);
            }

            double reqDv = hasNode ? node.GetBurnVector(v.orbit).magnitude : 0.0;
            _marginBar.ProgressEnd = stageDv > 1.0 ? Mathf.Clamp01((float)(reqDv / stageDv)) : 0f;
            _marginBar.SetVerticesDirty();

            if (!hasNode) return;

            double tToNode = node.UT - Planetarium.GetUniversalTime();
            double estBurn = (v.VesselDeltaV != null && v.VesselDeltaV.OperatingStageInfo.Count > 0 && v.VesselDeltaV.OperatingStageInfo[0].startMass > 0)
                ? (reqDv / Math.Max(0.1, twr * 9.81)) : 0.0;

            _fmt.Clear(); _fmt.AppendFixed(reqDv, 1, true); _fmt.Append(" m/s"); _fmt.Commit(_nodeDvLbl);
            _fmt.FormatDurationCompact(tToNode, true); _fmt.Commit(_tNodeLbl);
            _fmt.Clear(); _fmt.AppendFixed(estBurn, 1); _fmt.Append('s'); _fmt.Commit(_burnTimeLbl);
            _fmt.Clear(); _fmt.Append("IN "); _fmt.FormatDurationCompact(tToNode - estBurn * 0.5); _fmt.Commit(_startInLbl);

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
            _nodePhaseLbl.text = burning ? ("NODE #1 · " + _mj.GetNodeStateLabel()) : (_mj.HasVesselMechJeb ? "NODE #1 · RDY" : "NODE #1 · MAN");
            _nodePhaseLbl.color = burning ? VectorResources.Danger : VectorResources.FgMuted;

            if (burning)
            {
                _execLbl.text = "STOP";
                VectorResources.SetButtonStyle(_execBg, _execLbl, VectorResources.DangerFill, VectorResources.Danger, VectorResources.Danger);
            }
            else
            {
                _execLbl.text = "EXEC";
                VectorResources.SetButtonStyle(_execBg, _execLbl, VectorResources.AmberFill, VectorResources.Amber, VectorResources.Amber);
            }

            if (Frame.IsWingOpen)
            {
                if (!_proInp.isFocused) VectorResources.SetInputTextQuiet(_proInp, node.DeltaV.z.ToString("+0.0;-0.0;0.0"));
                if (!_nmlInp.isFocused) VectorResources.SetInputTextQuiet(_nmlInp, node.DeltaV.y.ToString("+0.0;-0.0;0.0"));
                if (!_radInp.isFocused) VectorResources.SetInputTextQuiet(_radInp, node.DeltaV.x.ToString("+0.0;-0.0;0.0"));
            }
        }
    }
}
