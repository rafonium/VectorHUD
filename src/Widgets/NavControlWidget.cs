using System;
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
    /// Dense Navigation & Vessel Control widget (DESIGN_GUIDE.md + nav-control.html):
    /// - Compact 380x300 core with zero wasted black space: Full-info Vector NavBall + bottom-to-top THR/G bars,
    ///   OBT/SRF/TGT + big velocity & HDG/PIT/ROL readouts, wide 93px right Guidance Rail (SAS + SmartASS).
    /// - Right-expand 188x300 ATT wing (0px core shift): LIVE|PLAN, interactive relative-drag HDG compass dial,
    ///   PIT semicircle arc, and ROL bank bar (double-click to zero), decade step slider, direct-typing H/P/R
    ///   inputs with cyan pending-diff borders, smooth Rate-Damping -> Auto-Capture, LOCK ROL & APPLY/LEVEL 0°.
    /// - Bottom bar: RCS / BRK / GEAR / LGHT + accident-proof Slide-to-Abort.
    /// </summary>
    public sealed class NavControlWidget
    {
        public WidgetFrame Frame { get; }

        private readonly MechJebBridge _mj;
        private readonly MechJebAscentBridge _asc;
        private readonly LaunchGuidancePopup _launchPopup;
        private readonly ZeroAllocFormatter _fmt = new ZeroAllocFormatter(32);

        private VectorNavBallGraphic _navBall;
        private TextMeshProUGUI _frameLbl, _velVal, _guidLbl, _ascLbl, _thrVal, _gVal, _hdgVal, _pitVal, _rolVal;
        private VectorRectGraphic _frameBg, _guidBg, _ascBg, _ascIcon, _thrBar, _gBar, _vSeam, _attCloseBg;
        private RectTransform _navPaneRt, _railPaneRt;

        // Vessel system buttons
        private VectorRectGraphic _rcsBg, _brkBg, _gearBg, _lghtBg;
        private TextMeshProUGUI _rcsLbl, _brkLbl, _gearLbl, _lghtLbl;

        // Guidance rail buttons
        private readonly VectorRectGraphic[] _gBgs = new VectorRectGraphic[11];
        private readonly TextMeshProUGUI[] _gLbls = new TextMeshProUGUI[11];
        private readonly GuidanceCommand[] _gCmds = new[]
        {
            GuidanceCommand.Hold,
            GuidanceCommand.Prograde, GuidanceCommand.Retrograde,
            GuidanceCommand.Normal, GuidanceCommand.AntiNormal,
            GuidanceCommand.RadialOut, GuidanceCommand.RadialIn,
            GuidanceCommand.Target, GuidanceCommand.AntiTarget,
            GuidanceCommand.Node, GuidanceCommand.SurfaceAtt
        };

        // ATT wing controls (LIVE|PLAN + interactive HDG/PIT/ROL vector dials + decade step + direct inputs)
        private VectorRectGraphic _liveBg, _planBg, _lockRolBg, _applyBg;
        private TextMeshProUGUI _liveLbl, _planLbl, _lockRolLbl, _applyLbl, _stepValLbl, _dampLbl;
        private VectorAttitudeDialGraphic _hdgDial, _pitDial, _rolBar;
        private TMP_InputField _hdgInp, _pitInp, _rolInp;
        private VectorRectGraphic _hdgInpBg, _pitInpBg, _rolInpBg;
        private Slider _stepSlider;

        // Slide-to-Abort state
        private VectorRectGraphic _abortFill, _abortTrackBg;
        private TextMeshProUGUI _abortLbl;
        private RectTransform _abortThumb;

        // Guidance & Smooth ATT State Machine
        private bool _guidOn;
        private GuidanceCommand _activeCmd = GuidanceCommand.Hold;
        private bool _planMode = true;
        private bool _lockRoll = true;
        private int _stepExp = 0; // -1=0.1, 0=1, 1=10, 2=100
        private double _attHdg = 90.0, _attPit = 0.0, _attRol = 0.0;
        private double _appHdg = 90.0, _appPit = 0.0, _appRol = 0.0;
        private bool _isDamping;
        private float _calmTimer;
        private float _dampElapsed;
        private bool _pilotOverrodeDamping;

        private float _curHdg, _curPit, _curRol;
        private float _nextTextTime;

        public NavControlWidget(Transform canvasRoot, MechJebBridge mj, MechJebAscentBridge asc, LaunchGuidancePopup launchPopup, VectorHudSettings cfg)
        {
            _mj = mj;
            _asc = asc;
            _launchPopup = launchPopup;
            Frame = WidgetFrame.Create("nav", canvasRoot, 380f, 300f, 188f);
            BuildCore(cfg);
            BuildAttWing();
            if (_launchPopup != null)
                _launchPopup.OnVisibilityChanged += RefreshAscButtonVisual;
            RefreshGuidanceStyles();
            RefreshAscButtonVisual();
            Frame.OnWingSideChanged += ApplySideLayout;
            ApplySideLayout(Frame.IsWingFlippedLeft);
        }

        private void BuildCore(VectorHudSettings cfg)
        {
            Transform root = Frame.ContentRect;

            // TOP BAR (h = 30)
            var topSeam = VectorResources.CreatePanel("TopSeam", root, VectorResources.LineSoft, Color.clear, 0f);
            VectorResources.SetTopLeft(topSeam.rectTransform, 0f, 30f, 380f, 1f);

            VectorResources.CreateButton("FrameBtn", root, "OBT", 9.5f, CycleSpeedFrame, out _frameBg, out _frameLbl);
            VectorResources.SetButtonStyle(_frameBg, _frameLbl, VectorResources.Surface1, VectorResources.LineStrong, VectorResources.Fg);
            VectorResources.SetTopLeft(_frameBg.rectTransform, 8f, 5f, 44f, 20f);

            _velVal = VectorResources.CreateText("VelVal", root, "0.0 m/s", 16.0f, VectorResources.Fg, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.SetTopLeft(_velVal.rectTransform, 56f, 2f, 206f, 26f);

            VectorResources.CreateButton("AscBtn", root, "ASC", 8.6f, () => _launchPopup?.Toggle(), out _ascBg, out _ascLbl);
            VectorResources.SetTopLeft(_ascBg.rectTransform, 266f, 5f, 48f, 20f);
            VectorResources.Stretch(_ascLbl.rectTransform, 13f, 0f, 2f, 0f);
            _ascIcon = VectorResources.CreatePanel("AscIco", _ascBg.transform, Color.clear, Color.clear, 0f, false);
            _ascIcon.Glyph = VectorGlyphType.Rocket;
            _ascIcon.GlyphColor = VectorResources.Fg2;
            VectorResources.SetTopLeft(_ascIcon.rectTransform, 3f, 3f, 12f, 14f);
            if (_asc == null || !_mj.IsMechJebInstalled) _ascBg.gameObject.SetActive(false);

            VectorResources.CreateButton("GuidMaster", root, "OFF", 9.5f, ToggleGuidMaster, out _guidBg, out _guidLbl);
            VectorResources.SetTopLeft(_guidBg.rectTransform, 318f, 5f, 54f, 20f);

            // Vertical seam between NavBall area (286px) and Guidance Rail (93px)
            _vSeam = VectorResources.CreatePanel("VSeam", root, VectorResources.LineSoft, Color.clear, 0f);
            VectorResources.SetTopLeft(_vSeam.rectTransform, 286f, 31f, 1f, 237f);

            // NavBall + THR/G + HDG/PIT/ROL sub-container (mirrors cleanly when ATT flips left!)
            var navPane = VectorResources.CreateUIObject("NavPane", root);
            _navPaneRt = navPane.GetComponent<RectTransform>();
            VectorResources.SetTopLeft(_navPaneRt, 0f, 31f, 286f, 237f);
            Transform np = navPane.transform;

            var thrLbl = VectorResources.CreateText("ThrLbl", np, "THR", 8f, VectorResources.FgMuted, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.SetTopLeft(thrLbl.rectTransform, 5f, 4f, 34f, 14f);

            var thrTrack = VectorResources.CreatePanel("ThrTrack", np, new Color(1f, 1f, 1f, 0.10f), Color.clear, 0f);
            VectorResources.SetTopLeft(thrTrack.rectTransform, 19f, 21f, 5f, 152f);
            _thrBar = VectorResources.CreatePanel("ThrBar", thrTrack.transform, VectorResources.Fg, Color.clear, 0f);
            _thrBar.rectTransform.anchorMin = new Vector2(0f, 0f);
            _thrBar.rectTransform.anchorMax = new Vector2(1f, 0f);
            _thrBar.rectTransform.pivot = new Vector2(0.5f, 0f);
            _thrBar.rectTransform.anchoredPosition = Vector2.zero;
            _thrBar.rectTransform.sizeDelta = new Vector2(0f, 2f);

            _thrVal = VectorResources.CreateText("ThrVal", np, "0%", 8.5f, VectorResources.Fg2, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.SetTopLeft(_thrVal.rectTransform, 2f, 176f, 40f, 15f);

            var navGo = VectorResources.CreateUIObject("NavBall", np);
            _navBall = navGo.AddComponent<VectorNavBallGraphic>();
            _navBall.Theme = cfg.NavTheme;
            _navBall.raycastTarget = false;
            VectorResources.SetTopLeft(_navBall.rectTransform, 46f, 4f, 194f, 194f);

            var gLbl = VectorResources.CreateText("GLbl", np, "G", 8f, VectorResources.FgMuted, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.SetTopLeft(gLbl.rectTransform, 249f, 4f, 30f, 14f);

            var gTrack = VectorResources.CreatePanel("GTrack", np, new Color(1f, 1f, 1f, 0.10f), Color.clear, 0f);
            VectorResources.SetTopLeft(gTrack.rectTransform, 261f, 21f, 5f, 152f);
            _gBar = VectorResources.CreatePanel("GBar", gTrack.transform, VectorResources.Ok, Color.clear, 0f);
            _gBar.rectTransform.anchorMin = new Vector2(0f, 0f);
            _gBar.rectTransform.anchorMax = new Vector2(1f, 0f);
            _gBar.rectTransform.pivot = new Vector2(0.5f, 0f);
            _gBar.rectTransform.anchoredPosition = Vector2.zero;
            _gBar.rectTransform.sizeDelta = new Vector2(0f, 2f);

            _gVal = VectorResources.CreateText("GVal", np, "1.0", 8.5f, VectorResources.Fg2, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.SetTopLeft(_gVal.rectTransform, 245f, 176f, 38f, 15f);

            var angSeam = VectorResources.CreatePanel("AngSeam", np, VectorResources.LineSoft, Color.clear, 0f);
            VectorResources.SetTopLeft(angSeam.rectTransform, 8f, 200f, 270f, 1f);

            BuildAngleCell(np, "HDG", 8f, out _hdgVal);
            BuildAngleCell(np, "PIT", 98f, out _pitVal);
            BuildAngleCell(np, "ROL", 188f, out _rolVal);

            // Guidance Rail sub-container (stays directly adjacent to ATT wing on whichever side it opens!)
            var railPane = VectorResources.CreateUIObject("RailPane", root);
            _railPaneRt = railPane.GetComponent<RectTransform>();
            VectorResources.SetTopLeft(_railPaneRt, 287f, 31f, 93f, 237f);
            Transform rp = railPane.transform;

            string[] labels = { "HOLD", "PRO", "RET", "NML", "ANM", "RAD+", "RAD-", "TGT", "ATGT", "NODE", "ATT" };
            for (int i = 0; i < _gCmds.Length; i++)
            {
                GuidanceCommand cmd = _gCmds[i];
                VectorResources.CreateButton("G_" + labels[i], rp, labels[i], i == 0 ? 9f : 8.5f, () => OnGuidanceClick(cmd), out _gBgs[i], out _gLbls[i]);
                if (i == 0)
                {
                    VectorResources.SetTopLeft(_gBgs[i].rectTransform, 6f, 5f, 81f, 30f);
                }
                else
                {
                    int r = (i - 1) / 2;
                    int c = (i - 1) % 2;
                    VectorResources.SetTopLeft(_gBgs[i].rectTransform, 6f + c * 42f, 39f + r * 38f, 39f, 34f);
                }
            }

            // BOTTOM BAR: RCS / BRK / GEAR / LGHT + Slide-to-Abort
            var botBg = VectorResources.CreatePanel("BotBar", root, new Color(0.024f, 0.031f, 0.043f, 0.65f), VectorResources.Line, 1f);
            botBg.BorderBottom = false; botBg.BorderLeft = false; botBg.BorderRight = false;
            VectorResources.SetTopLeft(botBg.rectTransform, 0f, 268f, 380f, 32f);

            VectorResources.CreateButton("RCS", root, "RCS", 8.5f, () => ToggleActionGroup(KSPActionGroup.RCS), out _rcsBg, out _rcsLbl);
            VectorResources.SetTopLeft(_rcsBg.rectTransform, 8f, 273f, 40f, 22f);

            VectorResources.CreateButton("BRK", root, "BRK", 8.5f, () => ToggleActionGroup(KSPActionGroup.Brakes), out _brkBg, out _brkLbl);
            VectorResources.SetTopLeft(_brkBg.rectTransform, 52f, 273f, 40f, 22f);

            VectorResources.CreateButton("GEAR", root, "GEAR", 8.5f, () => ToggleActionGroup(KSPActionGroup.Gear), out _gearBg, out _gearLbl);
            VectorResources.SetTopLeft(_gearBg.rectTransform, 96f, 273f, 44f, 22f);

            VectorResources.CreateButton("LGHT", root, "LGHT", 8.5f, () => ToggleActionGroup(KSPActionGroup.Light), out _lghtBg, out _lghtLbl);
            VectorResources.SetTopLeft(_lghtBg.rectTransform, 144f, 273f, 44f, 22f);

            BuildSlideToAbort(root);
        }

        private void BuildAngleCell(Transform parent, string label, float x, out TextMeshProUGUI valText)
        {
            var k = VectorResources.CreateText("K_" + label, parent, label, 8f, VectorResources.FgMuted, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.SetTopLeft(k.rectTransform, x, 202f, 90f, 13f);
            valText = VectorResources.CreateText("V_" + label, parent, "000.0°", 12f, VectorResources.Fg, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.SetTopLeft(valText.rectTransform, x, 215f, 90f, 20f);
        }

        private void BuildSlideToAbort(Transform parent)
        {
            _abortTrackBg = VectorResources.CreatePanel("AbortTrack", parent, VectorResources.WellBg, new Color(0.937f, 0.267f, 0.267f, 0.45f), 1f, true);
            VectorResources.SetTopLeft(_abortTrackBg.rectTransform, 250f, 273f, 122f, 22f);

            _abortFill = VectorResources.CreatePanel("AbortFill", _abortTrackBg.transform, Color.clear, Color.clear, 0f);
            _abortFill.UseProgressFill = true;
            _abortFill.ProgressColor = new Color(0.937f, 0.267f, 0.267f, 0.34f);
            VectorResources.Stretch(_abortFill.rectTransform);

            _abortLbl = VectorResources.CreateText("AbortLbl", _abortTrackBg.transform, "ABORT", 8.5f, new Color(0.937f, 0.267f, 0.267f, 0.85f), TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.Stretch(_abortLbl.rectTransform, 22f, 0f, 2f, 0f);

            var thumbBg = VectorResources.CreatePanel("AbortThumb", _abortTrackBg.transform, VectorResources.DangerFill, VectorResources.Danger, 1f, true);
            _abortThumb = thumbBg.rectTransform;
            VectorResources.SetTopLeft(_abortThumb, 1f, 1f, 22f, 20f);
            var arrow = VectorResources.CreateText("ThumbGlyph", thumbBg.transform, "»", 10.5f, VectorResources.Danger, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.Stretch(arrow.rectTransform);

            var slider = thumbBg.gameObject.AddComponent<SlideToAbortProxy>();
            slider.Owner = this;
        }

        private void BuildAttWing()
        {
            Transform w = Frame.WingRect;

            // ROW 1 (y=6..26): LIVE | PLAN toggle + Close ×
            VectorResources.CreateButton("LiveBtn", w, "LIVE", 8.5f, () => SetPlanMode(false), out _liveBg, out _liveLbl);
            VectorResources.SetTopLeft(_liveBg.rectTransform, 7f, 6f, 72f, 20f);

            VectorResources.CreateButton("PlanBtn", w, "PLAN", 8.5f, () => SetPlanMode(true), out _planBg, out _planLbl);
            VectorResources.SetTopLeft(_planBg.rectTransform, 81f, 6f, 72f, 20f);

            VectorResources.CreateButton("CloseWing", w, "×", 11.5f, () => Frame.SetWingOpen(false), out _attCloseBg, out var cLbl);
            VectorResources.SetButtonStyle(_attCloseBg, cLbl, Color.clear, Color.clear, VectorResources.FgMuted);
            VectorResources.SetTopLeft(_attCloseBg.rectTransform, 160f, 6f, 20f, 20f);

            // ROW 2 (y=31..119, h=88): Interactive Relative-Drag HDG Compass + PIT Arc (1:1 nav-control.html!)
            var hdgCard = VectorResources.CreatePanel("HdgCard", w, VectorResources.WellBg, VectorResources.Line, 1f);
            VectorResources.SetTopLeft(hdgCard.rectTransform, 7f, 31f, 85f, 88f);

            var hdgGo = VectorResources.CreateUIObject("HdgDial", hdgCard.transform);
            VectorResources.Stretch(hdgGo.GetComponent<RectTransform>());
            _hdgDial = hdgGo.AddComponent<VectorAttitudeDialGraphic>();
            _hdgDial.Kind = AttitudeDialKind.Heading;
            _hdgDial.raycastTarget = true;
            _hdgDial.OnDeltaDegrees = d =>
            {
                _pilotOverrodeDamping = true;
                _attHdg = ((_attHdg + d) % 360.0 + 360.0) % 360.0;
                OnAttEdited();
            };

            // Cardinal letters around HDG compass
            var nLbl = VectorResources.CreateText("N", hdgCard.transform, "N", 6.5f, VectorResources.Danger, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.SetTopLeft(nLbl.rectTransform, 34f, 1f, 17f, 11f);
            var sLbl = VectorResources.CreateText("S", hdgCard.transform, "S", 6.5f, VectorResources.FgMuted, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.SetTopLeft(sLbl.rectTransform, 34f, 62f, 17f, 11f);
            var wLbl = VectorResources.CreateText("W", hdgCard.transform, "W", 6.5f, VectorResources.FgMuted, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.SetTopLeft(wLbl.rectTransform, 2f, 34f, 13f, 12f);
            var eLbl = VectorResources.CreateText("E", hdgCard.transform, "E", 6.5f, VectorResources.FgMuted, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.SetTopLeft(eLbl.rectTransform, 70f, 34f, 13f, 12f);
            var hdgCap = VectorResources.CreateText("HC", hdgCard.transform, "HDG", 7.5f, VectorResources.FgMuted, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.SetTopLeft(hdgCap.rectTransform, 0f, 73f, 85f, 13f);

            var pitCard = VectorResources.CreatePanel("PitCard", w, VectorResources.WellBg, VectorResources.Line, 1f);
            VectorResources.SetTopLeft(pitCard.rectTransform, 96f, 31f, 85f, 88f);

            var pitGo = VectorResources.CreateUIObject("PitDial", pitCard.transform);
            VectorResources.Stretch(pitGo.GetComponent<RectTransform>());
            _pitDial = pitGo.AddComponent<VectorAttitudeDialGraphic>();
            _pitDial.Kind = AttitudeDialKind.Pitch;
            _pitDial.raycastTarget = true;
            _pitDial.OnDeltaDegrees = d =>
            {
                _pilotOverrodeDamping = true;
                _attPit = Math.Max(-90.0, Math.Min(90.0, _attPit + d));
                OnAttEdited();
            };

            var p90 = VectorResources.CreateText("P90", pitCard.transform, "+90", 6.5f, VectorResources.FgMuted, TextAlignmentOptions.Left);
            VectorResources.SetTopLeft(p90.rectTransform, 14f, 2f, 28f, 11f);
            var m90 = VectorResources.CreateText("M90", pitCard.transform, "-90", 6.5f, VectorResources.FgMuted, TextAlignmentOptions.Left);
            VectorResources.SetTopLeft(m90.rectTransform, 14f, 62f, 28f, 11f);
            var pitCap = VectorResources.CreateText("PC", pitCard.transform, "PIT", 7.5f, VectorResources.FgMuted, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.SetTopLeft(pitCap.rectTransform, 0f, 73f, 85f, 13f);

            // Live damping banner overlays top edge of dials ONLY while damping is active
            _dampLbl = VectorResources.CreateText("DampLbl", w, "", 7.5f, VectorResources.Amber, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.SetTopLeft(_dampLbl.rectTransform, 7f, 119f, 174f, 11f);

            // ROW 3 (y=124..148, h=24): Interactive Relative-Drag ROL Bank Bar (double-click resets 0°)
            var rolCard = VectorResources.CreatePanel("RolCard", w, VectorResources.WellBg, VectorResources.Line, 1f);
            VectorResources.SetTopLeft(rolCard.rectTransform, 7f, 124f, 174f, 24f);

            var rolCap = VectorResources.CreateText("RC", rolCard.transform, "ROL", 7.5f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(rolCap.rectTransform, 6f, 0f, 28f, 24f);

            var rolGo = VectorResources.CreateUIObject("RolBar", rolCard.transform);
            VectorResources.SetTopLeft(rolGo.GetComponent<RectTransform>(), 34f, 0f, 136f, 24f);
            _rolBar = rolGo.AddComponent<VectorAttitudeDialGraphic>();
            _rolBar.Kind = AttitudeDialKind.Roll;
            _rolBar.raycastTarget = true;
            _rolBar.OnDeltaDegrees = d =>
            {
                _pilotOverrodeDamping = true;
                _attRol = Math.Max(-180.0, Math.Min(180.0, _attRol + d));
                OnAttEdited();
            };
            _rolBar.OnDoubleClick = () =>
            {
                _pilotOverrodeDamping = true;
                _attRol = 0.0;
                OnAttEdited();
            };

            // ROW 4 (y=153..173, h=20): Decade Step Slider (0.1° / 1° / 10° / 100°)
            VectorResources.CreateButton("StepDn", w, "-", 10f, () => SetStepExp(_stepExp - 1), out var dnBg, out _);
            VectorResources.SetTopLeft(dnBg.rectTransform, 7f, 153f, 20f, 20f);

            var slGo = VectorResources.CreateUIObject("StepSlider", w);
            VectorResources.SetTopLeft(slGo.GetComponent<RectTransform>(), 31f, 158f, 92f, 10f);
            var slTrack = VectorResources.CreatePanel("Track", slGo.transform, VectorResources.Surface2, Color.clear, 0f, true);
            VectorResources.Stretch(slTrack.rectTransform, 0f, 3f, 0f, 3f);

            // 4 decade tick pips on track
            for (int t = 0; t < 4; t++)
            {
                var tick = VectorResources.CreatePanel("Tk_" + t, slGo.transform, new Color(1f, 1f, 1f, 0.25f), Color.clear, 0f);
                VectorResources.SetTopLeft(tick.rectTransform, 3f + t * 28.5f, 8f, 1f, 4f);
            }

            var handleArea = VectorResources.CreateUIObject("HandleArea", slGo.transform);
            VectorResources.Stretch(handleArea.GetComponent<RectTransform>());
            var handleImg = VectorResources.CreatePanel("Handle", handleArea.transform, VectorResources.Accent, VectorResources.WellBg, 1f, true);
            handleImg.rectTransform.sizeDelta = new Vector2(8f, 12f);

            _stepSlider = slGo.AddComponent<Slider>();
            _stepSlider.minValue = -1;
            _stepSlider.maxValue = 2;
            _stepSlider.wholeNumbers = true;
            _stepSlider.value = 0;
            _stepSlider.handleRect = handleImg.rectTransform;
            _stepSlider.onValueChanged.AddListener(v => SetStepExp(Mathf.RoundToInt(v)));

            VectorResources.CreateButton("StepUp", w, "+", 10f, () => SetStepExp(_stepExp + 1), out var upBg, out _);
            VectorResources.SetTopLeft(upBg.rectTransform, 127f, 153f, 20f, 20f);

            _stepValLbl = VectorResources.CreateText("StepVal", w, "1°", 8.5f, VectorResources.Accent, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(_stepValLbl.rectTransform, 149f, 153f, 32f, 20f);

            // ROW 5 (y=178..252): Dense H / P / R Direct Inputs + Stepper Buttons (no spin arrows!)
            _hdgInp = BuildAxisRow(w, "H", 178f, d => StepAxis(0, d), txt => ParseAxisInput(0, txt), out _hdgInpBg);
            _pitInp = BuildAxisRow(w, "P", 204f, d => StepAxis(1, d), txt => ParseAxisInput(1, txt), out _pitInpBg);
            _rolInp = BuildAxisRow(w, "R", 230f, d => StepAxis(2, d), txt => ParseAxisInput(2, txt), out _rolInpBg);

            // ROW 6 (y=266..292): LOCK ROL + APPLY / LEVEL 0°
            var footSeam = VectorResources.CreatePanel("AttFootSeam", w, VectorResources.LineSoft, Color.clear, 0f);
            VectorResources.SetTopLeft(footSeam.rectTransform, 0f, 260f, 188f, 1f);

            VectorResources.CreateButton("LockRol", w, "LOCK ROL", 8.5f, ToggleLockRoll, out _lockRolBg, out _lockRolLbl);
            VectorResources.SetTopLeft(_lockRolBg.rectTransform, 7f, 267f, 85f, 25f);

            VectorResources.CreateButton("ApplyBtn", w, "APPLY", 8.5f, OnAttActionButton, out _applyBg, out _applyLbl);
            VectorResources.SetTopLeft(_applyBg.rectTransform, 96f, 267f, 85f, 25f);

            SyncAttVisuals();
            SetPlanMode(true);
        }

        private TMP_InputField BuildAxisRow(Transform parent, string tag, float y, Action<int> onStep, Action<string> onEndEdit, out VectorRectGraphic inpBg)
        {
            var lbl = VectorResources.CreateText("Ax_" + tag, parent, tag, 9f, VectorResources.FgMuted, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.SetTopLeft(lbl.rectTransform, 6f, y, 16f, 22f);

            VectorResources.CreateButton("M_" + tag, parent, "-", 10.5f, () => onStep(-1), out var mBg, out _);
            VectorResources.SetTopLeft(mBg.rectTransform, 25f, y, 22f, 22f);

            var inp = VectorResources.CreateInputField("I_" + tag, parent, "0.0°", "0", 9.5f, TMP_InputField.ContentType.Standard, TextAlignmentOptions.Center);
            inpBg = inp.GetComponent<VectorRectGraphic>();
            VectorResources.SetTopLeft(inp.GetComponent<RectTransform>(), 50f, y, 106f, 22f);
            inp.onEndEdit.AddListener(s => onEndEdit(s));

            VectorResources.CreateButton("P_" + tag, parent, "+", 10.5f, () => onStep(1), out var pBg, out _);
            VectorResources.SetTopLeft(pBg.rectTransform, 159f, y, 22f, 22f);
            return inp;
        }

        public void SetTheme(NavBallTheme theme)
        {
            _navBall.Theme = theme;
            _navBall.SetVerticesDirty();
        }

        private void ApplySideLayout(bool flippedLeft)
        {
            if (flippedLeft)
            {
                // Mirror Guidance Rail to LEFT edge directly adjacent to left-expanding ATT wing!
                VectorResources.SetTopLeft(_railPaneRt, 0f, 31f, 93f, 237f);
                VectorResources.SetTopLeft(_vSeam.rectTransform, 93f, 31f, 1f, 237f);
                VectorResources.SetTopLeft(_navPaneRt, 94f, 31f, 286f, 237f);

                VectorResources.SetTopLeft(_guidBg.rectTransform, 8f, 5f, 54f, 20f);
                VectorResources.SetTopLeft(_ascBg.rectTransform, 66f, 5f, 48f, 20f);
                VectorResources.SetTopLeft(_velVal.rectTransform, 118f, 2f, 206f, 26f);
                VectorResources.SetTopLeft(_frameBg.rectTransform, 328f, 5f, 44f, 20f);

                VectorResources.SetTopLeft(_attCloseBg.rectTransform, 7f, 6f, 20f, 20f);
                VectorResources.SetTopLeft(_liveBg.rectTransform, 31f, 6f, 72f, 20f);
                VectorResources.SetTopLeft(_planBg.rectTransform, 105f, 6f, 72f, 20f);
            }
            else
            {
                VectorResources.SetTopLeft(_navPaneRt, 0f, 31f, 286f, 237f);
                VectorResources.SetTopLeft(_vSeam.rectTransform, 286f, 31f, 1f, 237f);
                VectorResources.SetTopLeft(_railPaneRt, 287f, 31f, 93f, 237f);

                VectorResources.SetTopLeft(_frameBg.rectTransform, 8f, 5f, 44f, 20f);
                VectorResources.SetTopLeft(_velVal.rectTransform, 56f, 2f, 206f, 26f);
                VectorResources.SetTopLeft(_ascBg.rectTransform, 266f, 5f, 48f, 20f);
                VectorResources.SetTopLeft(_guidBg.rectTransform, 318f, 5f, 54f, 20f);

                VectorResources.SetTopLeft(_liveBg.rectTransform, 7f, 6f, 72f, 20f);
                VectorResources.SetTopLeft(_planBg.rectTransform, 81f, 6f, 72f, 20f);
                VectorResources.SetTopLeft(_attCloseBg.rectTransform, 160f, 6f, 20f, 20f);
            }
        }

        public void UpdateFrame(Vessel v)
        {
            if (v == null || !Frame.gameObject.activeInHierarchy) return;

            // Compute surface basis (Up, North, East) & vessel basis (Nose, Right, Dorsal)
            Vector3 up = (v.CoM - v.mainBody.position).normalized;
            Vector3 north = Vector3.ProjectOnPlane(v.mainBody.transform.up, up).normalized;
            if (north.sqrMagnitude < 1e-5f) north = Vector3.forward;
            Vector3 east = Vector3.Cross(up, north).normalized;

            Transform rt = v.ReferenceTransform;
            Vector3 nose = rt.up;
            Vector3 right = rt.right;
            Vector3 dorsal = -rt.forward;

            // Compute HDG / PIT / ROL
            _curPit = Mathf.Asin(Mathf.Clamp(Vector3.Dot(nose, up), -1f, 1f)) * Mathf.Rad2Deg;
            _curHdg = (Mathf.Atan2(Vector3.Dot(nose, east), Vector3.Dot(nose, north)) * Mathf.Rad2Deg + 360f) % 360f;
            Vector3 flatRight = Vector3.Cross(up, nose);
            if (flatRight.sqrMagnitude > 1e-6f)
            {
                flatRight.Normalize();
                Vector3 flatUp = Vector3.Cross(nose, flatRight).normalized;
                _curRol = Mathf.Atan2(Vector3.Dot(dorsal, flatRight), Vector3.Dot(dorsal, flatUp)) * Mathf.Rad2Deg;
            }

            // Smooth ATT Rate-Damping -> Live Track -> Auto Capture state machine (DESIGN_GUIDE.md §5)
            if (_isDamping)
            {
                _dampElapsed += Time.unscaledDeltaTime;
                float omegaDeg = v.angularVelocity.magnitude * Mathf.Rad2Deg;
                if (!_pilotOverrodeDamping)
                {
                    _attHdg = Math.Round(_curHdg, 1);
                    _attPit = Math.Round(_curPit, 1);
                    _attRol = Math.Round(_curRol, 1);
                    SyncAttVisuals();
                }

                if (omegaDeg < 2.5f || _dampElapsed >= 2.5f)
                {
                    _calmTimer += Time.unscaledDeltaTime;
                    if (_calmTimer >= 0.15f || _dampElapsed >= 2.5f)
                    {
                        _isDamping = false;
                        _dampLbl.text = string.Empty;
                        _appHdg = _attHdg; _appPit = _attPit; _appRol = _attRol;
                        _mj.ApplyGuidance(v, GuidanceCommand.SurfaceAtt, FlightGlobals.speedDisplayMode, _appHdg, _appPit, _appRol, _lockRoll, true);
                        SyncAttVisuals();
                    }
                }
                else
                {
                    _calmTimer = 0f;
                    _fmt.Clear();
                    _fmt.Append("DAMP · ");
                    _fmt.AppendFixed(omegaDeg, 1);
                    _fmt.Append("°/s");
                    _fmt.Commit(_dampLbl);
                }
            }

            // Populate orbital / surface / target / maneuver markers on NavBall
            var spdMode = FlightGlobals.speedDisplayMode;
            Vector3 velVec;
            if (spdMode == FlightGlobals.SpeedDisplayModes.Surface)
                velVec = v.srf_velocity;
            else if (spdMode == FlightGlobals.SpeedDisplayModes.Target && FlightGlobals.fetch.VesselTarget != null)
                velVec = v.obt_velocity - FlightGlobals.fetch.VesselTarget.GetObtVelocity();
            else
                velVec = v.obt_velocity;

            bool hasVel = velVec.sqrMagnitude > 0.04f;
            _navBall.Prograde = new NavMarkerData { WorldDir = hasVel ? velVec.normalized : nose, Valid = hasVel };
            _navBall.Retrograde = new NavMarkerData { WorldDir = hasVel ? -velVec.normalized : -nose, Valid = hasVel };

            if (v.orbit != null && v.orbit.referenceBody != null)
            {
                Vector3 nml = v.orbit.GetOrbitNormal().xzy.normalized;
                Vector3 radOut = Vector3.Cross(velVec.normalized, nml).normalized;
                _navBall.Normal = new NavMarkerData { WorldDir = nml, Valid = true };
                _navBall.AntiNormal = new NavMarkerData { WorldDir = -nml, Valid = true };
                _navBall.RadialOut = new NavMarkerData { WorldDir = radOut, Valid = hasVel };
                _navBall.RadialIn = new NavMarkerData { WorldDir = -radOut, Valid = hasVel };
            }

            var tgt = FlightGlobals.fetch.VesselTarget;
            if (tgt != null)
            {
                Vector3 td = (tgt.GetTransform().position - v.CoM).normalized;
                _navBall.Target = new NavMarkerData { WorldDir = td, Valid = true };
                _navBall.AntiTarget = new NavMarkerData { WorldDir = -td, Valid = true };
            }
            else
            {
                _navBall.Target.Valid = false;
                _navBall.AntiTarget.Valid = false;
            }

            if (v.patchedConicSolver != null && v.patchedConicSolver.maneuverNodes.Count > 0)
            {
                Vector3 bv = v.patchedConicSolver.maneuverNodes[0].GetBurnVector(v.orbit);
                _navBall.Maneuver = new NavMarkerData { WorldDir = bv.normalized, Valid = bv.sqrMagnitude > 0.01f };
            }
            else _navBall.Maneuver.Valid = false;

            // PLAN mode cyan ghost target reticle on NavBall
            bool showGhost = _guidOn && _activeCmd == GuidanceCommand.SurfaceAtt && _planMode && HasPendingPlanDiff();
            if (showGhost)
            {
                float lat = (float)_attPit * Mathf.Deg2Rad;
                float lon = (float)_attHdg * Mathf.Deg2Rad;
                Vector3 gDir = up * Mathf.Sin(lat) + north * (Mathf.Cos(lat) * Mathf.Cos(lon)) + east * (Mathf.Cos(lat) * Mathf.Sin(lon));
                _navBall.PlanGhost = new NavMarkerData { WorldDir = gDir.normalized, Valid = true };
            }
            else _navBall.PlanGhost.Valid = false;

            _navBall.SetOrientation(up, north, east, nose, right, dorsal);

            // Throttled 15 Hz text & gauge readouts (0 B GC via ZeroAllocFormatter)
            if (Time.unscaledTime >= _nextTextTime)
            {
                _nextTextTime = Time.unscaledTime + 0.066f;

                _frameLbl.text = spdMode == FlightGlobals.SpeedDisplayModes.Surface ? "SRF"
                    : (spdMode == FlightGlobals.SpeedDisplayModes.Target ? "TGT" : "OBT");

                _fmt.Clear();
                _fmt.AppendFixed(velVec.magnitude, 1, true);
                _fmt.Append(" m/s");
                _fmt.Commit(_velVal);

                _fmt.Clear(); _fmt.AppendFixed(_curHdg, 1, false, false, 3); _fmt.Append('°'); _fmt.Commit(_hdgVal);
                _fmt.Clear(); _fmt.AppendFixed(_curPit, 1, false, true); _fmt.Append('°'); _fmt.Commit(_pitVal);
                _fmt.Clear(); _fmt.AppendFixed(_curRol, 1, false, true); _fmt.Append('°'); _fmt.Commit(_rolVal);

                float thr = Mathf.Clamp01(FlightInputHandler.state.mainThrottle);
                _thrBar.rectTransform.sizeDelta = new Vector2(0f, Mathf.Max(2f, 152f * thr));
                _thrBar.FillColor = VectorResources.Fg;
                _thrBar.SetVerticesDirty();
                _fmt.Clear(); _fmt.AppendInt(Mathf.RoundToInt(thr * 100f)); _fmt.Append('%'); _fmt.Commit(_thrVal);

                float gee = (float)v.geeForce;
                float gFrac = Mathf.Clamp01(gee / 6f);
                _gBar.rectTransform.sizeDelta = new Vector2(0f, Mathf.Max(2f, 152f * gFrac));
                _gBar.FillColor = gee > 4.5f ? VectorResources.Danger : (gee > 3f ? VectorResources.Amber : VectorResources.Ok);
                _gBar.SetVerticesDirty();
                _fmt.Clear(); _fmt.AppendFixed(gee, 1); _fmt.Commit(_gVal);

                // Sync system button states
                SyncSysBtn(_rcsBg, _rcsLbl, v.ActionGroups[KSPActionGroup.RCS], VectorResources.Ok, VectorResources.OkFill);
                SyncSysBtn(_brkBg, _brkLbl, v.ActionGroups[KSPActionGroup.Brakes], VectorResources.Amber, VectorResources.AmberFill);
                SyncSysBtn(_gearBg, _gearLbl, v.ActionGroups[KSPActionGroup.Gear], VectorResources.Amber, VectorResources.AmberFill);
                SyncSysBtn(_lghtBg, _lghtLbl, v.ActionGroups[KSPActionGroup.Light], VectorResources.Accent, VectorResources.AccentFill);

                RefreshAscButtonVisual();
            }
        }

        private void RefreshAscButtonVisual()
        {
            if (_ascBg == null || !_ascBg.gameObject.activeSelf) return;
            bool engaged = _asc != null && _asc.IsEngaged;
            bool timed = _asc != null && _asc.IsTimedLaunch;
            bool open = _launchPopup != null && _launchPopup.IsOpen;

            if (timed)
            {
                VectorResources.SetButtonStyle(_ascBg, _ascLbl, VectorResources.AmberFill, VectorResources.Amber, VectorResources.Amber);
                _ascIcon.GlyphColor = VectorResources.Amber;
            }
            else if (engaged)
            {
                VectorResources.SetButtonStyle(_ascBg, _ascLbl, VectorResources.OkFill, VectorResources.Ok, VectorResources.Ok);
                _ascIcon.GlyphColor = VectorResources.Ok;
            }
            else if (open)
            {
                VectorResources.SetButtonStyle(_ascBg, _ascLbl, VectorResources.AccentFill, VectorResources.Accent, VectorResources.Accent);
                _ascIcon.GlyphColor = VectorResources.Accent;
            }
            else
            {
                VectorResources.SetButtonStyle(_ascBg, _ascLbl, VectorResources.Surface1, VectorResources.Line, VectorResources.Fg2);
                _ascIcon.GlyphColor = VectorResources.Fg2;
            }
            _ascIcon.SetVerticesDirty();

            if (engaged)
            {
                _guidLbl.text = "ASC";
                VectorResources.SetButtonStyle(_guidBg, _guidLbl, VectorResources.OkFill, VectorResources.Ok, VectorResources.Ok);
            }
            else if (_guidLbl.text == "ASC")
            {
                RefreshGuidanceStyles();
            }
        }

        private static void SyncSysBtn(VectorRectGraphic bg, TextMeshProUGUI lbl, bool on, Color acc, Color fill)
        {
            if (on) VectorResources.SetButtonStyle(bg, lbl, fill, acc, acc);
            else VectorResources.SetButtonStyle(bg, lbl, VectorResources.Surface1, VectorResources.Line, VectorResources.FgDim);
        }

        private void CycleSpeedFrame() => FlightGlobals.CycleSpeedModes();

        private void ToggleActionGroup(KSPActionGroup grp)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v != null) v.ActionGroups.ToggleGroup(grp);
        }

        private void ToggleGuidMaster()
        {
            _guidOn = !_guidOn;
            _isDamping = false;
            _dampLbl.text = string.Empty;
            Vessel v = FlightGlobals.ActiveVessel;
            if (!_guidOn)
            {
                Frame.SetWingOpen(false);
                _mj.ApplyGuidance(v, GuidanceCommand.Off, FlightGlobals.speedDisplayMode);
            }
            else
            {
                _mj.ApplyGuidance(v, _activeCmd, FlightGlobals.speedDisplayMode, _appHdg, _appPit, _appRol, _lockRoll);
            }
            RefreshGuidanceStyles();
        }

        private void OnGuidanceClick(GuidanceCommand cmd)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (_asc != null && _asc.IsEngaged) _asc.Disengage();
            _guidOn = true;
            _activeCmd = cmd;

            if (cmd == GuidanceCommand.SurfaceAtt)
            {
                Frame.SetWingOpen(true);
                _pilotOverrodeDamping = false;
                float omegaDeg = v != null ? v.angularVelocity.magnitude * Mathf.Rad2Deg : 0f;
                if (omegaDeg >= 6.0f)
                {
                    _isDamping = true;
                    _calmTimer = 0f;
                    _dampElapsed = 0f;
                    _mj.ApplyGuidance(v, GuidanceCommand.Hold, FlightGlobals.speedDisplayMode);
                }
                else
                {
                    _isDamping = false;
                    _dampLbl.text = string.Empty;
                    _attHdg = _appHdg = Math.Round(_curHdg, 1);
                    _attPit = _appPit = Math.Round(_curPit, 1);
                    _attRol = _appRol = Math.Round(_curRol, 1);
                    SyncAttVisuals();
                    _mj.ApplyGuidance(v, GuidanceCommand.SurfaceAtt, FlightGlobals.speedDisplayMode, _appHdg, _appPit, _appRol, _lockRoll, true);
                }
            }
            else
            {
                _isDamping = false;
                _dampLbl.text = string.Empty;
                Frame.SetWingOpen(false);
                _mj.ApplyGuidance(v, cmd, FlightGlobals.speedDisplayMode);
            }

            RefreshGuidanceStyles();
        }

        private void SetPlanMode(bool plan)
        {
            _planMode = plan;
            VectorResources.SetButtonStyle(_liveBg, _liveLbl,
                !plan ? VectorResources.AmberFill : VectorResources.WellBg,
                !plan ? VectorResources.Amber : VectorResources.Line,
                !plan ? VectorResources.Amber : VectorResources.FgMuted);
            VectorResources.SetButtonStyle(_planBg, _planLbl,
                plan ? VectorResources.AccentFill : VectorResources.WellBg,
                plan ? VectorResources.Accent : VectorResources.Line,
                plan ? VectorResources.Accent : VectorResources.FgMuted);
            if (!plan && Frame.IsWingOpen)
            {
                _isDamping = false;
                _dampLbl.text = string.Empty;
                _guidOn = true;
                _activeCmd = GuidanceCommand.SurfaceAtt;
                _appHdg = _attHdg; _appPit = _attPit; _appRol = _attRol;
                _mj.ApplyGuidance(FlightGlobals.ActiveVessel, GuidanceCommand.SurfaceAtt, FlightGlobals.speedDisplayMode, _appHdg, _appPit, _appRol, _lockRoll, false);
                RefreshGuidanceStyles();
            }
            SyncAttVisuals();
            RefreshAttFooter();
        }

        private void SetStepExp(int exp)
        {
            _stepExp = Mathf.Clamp(exp, -1, 2);
            if (_stepSlider != null && Mathf.RoundToInt(_stepSlider.value) != _stepExp)
                _stepSlider.SetValueWithoutNotify(_stepExp);
            _stepValLbl.text = _stepExp < 0 ? "0.1°" : (Math.Pow(10, _stepExp).ToString("0") + "°");
        }

        private void StepAxis(int ax, int dir)
        {
            _pilotOverrodeDamping = true;
            double delta = dir * Math.Pow(10.0, _stepExp);
            if (ax == 0) _attHdg = ((_attHdg + delta) % 360.0 + 360.0) % 360.0;
            else if (ax == 1) _attPit = Math.Max(-90.0, Math.Min(90.0, _attPit + delta));
            else _attRol = Math.Max(-180.0, Math.Min(180.0, _attRol + delta));
            OnAttEdited();
        }

        private void ParseAxisInput(int ax, string txt)
        {
            string clean = (txt ?? string.Empty).Replace("°", "").Replace(',', '.').Trim();
            if (double.TryParse(clean, out double val))
            {
                _pilotOverrodeDamping = true;
                if (ax == 0) _attHdg = ((val % 360.0) + 360.0) % 360.0;
                else if (ax == 1) _attPit = Math.Max(-90.0, Math.Min(90.0, val));
                else _attRol = Math.Max(-180.0, Math.Min(180.0, val));
                OnAttEdited();
            }
            else SyncAttVisuals();
        }

        private void OnAttEdited()
        {
            if (!_planMode)
            {
                _isDamping = false;
                _dampLbl.text = string.Empty;
                _guidOn = true;
                _activeCmd = GuidanceCommand.SurfaceAtt;
                _appHdg = _attHdg; _appPit = _attPit; _appRol = _attRol;
                _mj.ApplyGuidance(FlightGlobals.ActiveVessel, GuidanceCommand.SurfaceAtt, FlightGlobals.speedDisplayMode, _appHdg, _appPit, _appRol, _lockRoll, false);
                RefreshGuidanceStyles();
            }
            SyncAttVisuals();
            RefreshAttFooter();
        }

        private void ToggleLockRoll()
        {
            _lockRoll = !_lockRoll;
            RefreshAttFooter();
            if (!_planMode && _guidOn && _activeCmd == GuidanceCommand.SurfaceAtt)
                _mj.ApplyGuidance(FlightGlobals.ActiveVessel, GuidanceCommand.SurfaceAtt, FlightGlobals.speedDisplayMode, _appHdg, _appPit, _appRol, _lockRoll, false);
        }

        private void OnAttActionButton()
        {
            if (_planMode)
            {
                _isDamping = false;
                _dampLbl.text = string.Empty;
                _guidOn = true;
                _activeCmd = GuidanceCommand.SurfaceAtt;
                _appHdg = _attHdg; _appPit = _attPit; _appRol = _attRol;
                _mj.ApplyGuidance(FlightGlobals.ActiveVessel, GuidanceCommand.SurfaceAtt, FlightGlobals.speedDisplayMode, _appHdg, _appPit, _appRol, _lockRoll, false);
                RefreshGuidanceStyles();
                SyncAttVisuals();
                RefreshAttFooter();
            }
            else
            {
                _attPit = 0.0; _attRol = 0.0;
                OnAttEdited();
            }
        }

        private bool HasPendingPlanDiff()
        {
            return Math.Abs(_attHdg - _appHdg) > 0.05 || Math.Abs(_attPit - _appPit) > 0.05 || Math.Abs(_attRol - _appRol) > 0.05;
        }

        private void SyncAttVisuals()
        {
            Color dialCol = _planMode ? VectorResources.Accent : VectorResources.Amber;
            _hdgDial?.SetState((float)_attHdg, dialCol);
            _pitDial?.SetState((float)_attPit, dialCol);
            _rolBar?.SetState((float)_attRol, dialCol);

            if (_hdgInp != null && !_hdgInp.isFocused) VectorResources.SetInputTextQuiet(_hdgInp, _attHdg.ToString("000.0") + "°");
            if (_pitInp != null && !_pitInp.isFocused) VectorResources.SetInputTextQuiet(_pitInp, _attPit.ToString("+0.0;-0.0;0.0") + "°");
            if (_rolInp != null && !_rolInp.isFocused) VectorResources.SetInputTextQuiet(_rolInp, _attRol.ToString("+0.0;-0.0;0.0") + "°");

            SetAxisBorder(_hdgInpBg, _planMode && Math.Abs(_attHdg - _appHdg) > 0.05);
            SetAxisBorder(_pitInpBg, _planMode && Math.Abs(_attPit - _appPit) > 0.05);
            SetAxisBorder(_rolInpBg, _planMode && Math.Abs(_attRol - _appRol) > 0.05);
        }

        private static void SetAxisBorder(VectorRectGraphic bg, bool dirtyPlan)
        {
            if (bg == null) return;
            bg.BorderColor = dirtyPlan ? VectorResources.Accent : VectorResources.LineStrong;
            bg.FillColor = dirtyPlan ? new Color(0.220f, 0.741f, 0.973f, 0.08f) : VectorResources.WellBg;
            bg.SetVerticesDirty();
        }

        private void RefreshAttFooter()
        {
            if (_planMode)
            {
                bool pending = HasPendingPlanDiff();
                _applyLbl.text = "APPLY";
                VectorResources.SetButtonStyle(_applyBg, _applyLbl,
                    pending ? VectorResources.Accent : VectorResources.Surface1,
                    pending ? VectorResources.Accent : VectorResources.Line,
                    pending ? VectorResources.WellBg : VectorResources.FgDim);
            }
            else
            {
                _applyLbl.text = "LEVEL 0°";
                VectorResources.SetButtonStyle(_applyBg, _applyLbl, VectorResources.Surface1, VectorResources.Line, VectorResources.Fg2);
            }
            VectorResources.SetButtonStyle(_lockRolBg, _lockRolLbl,
                _lockRoll ? VectorResources.AmberFill : VectorResources.Surface1,
                _lockRoll ? VectorResources.Amber : VectorResources.Line,
                _lockRoll ? VectorResources.Amber : VectorResources.Fg2);
        }

        private void RefreshGuidanceStyles()
        {
            _guidLbl.text = _guidOn ? "GUID" : "OFF";
            VectorResources.SetButtonStyle(_guidBg, _guidLbl,
                _guidOn ? VectorResources.AccentFill : VectorResources.WellBg,
                _guidOn ? VectorResources.Accent : VectorResources.Line,
                _guidOn ? VectorResources.Accent : VectorResources.FgMuted);

            for (int i = 0; i < _gCmds.Length; i++)
            {
                bool active = _guidOn && _activeCmd == _gCmds[i];
                Color acc = VectorResources.Accent;
                if (_gCmds[i] == GuidanceCommand.Prograde || _gCmds[i] == GuidanceCommand.Retrograde) acc = VectorResources.Ok;
                else if (_gCmds[i] == GuidanceCommand.Normal || _gCmds[i] == GuidanceCommand.AntiNormal) acc = VectorResources.Normal;
                else if (_gCmds[i] == GuidanceCommand.RadialOut || _gCmds[i] == GuidanceCommand.RadialIn) acc = VectorResources.Radial;
                else if (_gCmds[i] == GuidanceCommand.Target || _gCmds[i] == GuidanceCommand.AntiTarget) acc = VectorResources.TargetPink;
                else if (_gCmds[i] == GuidanceCommand.Node || _gCmds[i] == GuidanceCommand.SurfaceAtt) acc = VectorResources.Amber;

                if (active) VectorResources.SetButtonStyle(_gBgs[i], _gLbls[i], new Color(acc.r, acc.g, acc.b, 0.16f), acc, acc);
                else VectorResources.SetButtonStyle(_gBgs[i], _gLbls[i], VectorResources.Surface1, VectorResources.Line, VectorResources.Fg2);
            }
        }

        internal void OnAbortSlideProgress(float ratio)
        {
            float maxX = _abortTrackBg.rectTransform.rect.width - _abortThumb.sizeDelta.x - 2f;
            _abortThumb.anchoredPosition = new Vector2(1f + maxX * ratio, -1f);
            _abortFill.ProgressEnd = ratio;
            _abortFill.SetVerticesDirty();
        }

        internal void OnAbortSlideRelease(float ratio)
        {
            if (ratio >= 0.92f)
            {
                Vessel v = FlightGlobals.ActiveVessel;
                if (v != null) v.ActionGroups.SetGroup(KSPActionGroup.Abort, true);
                _abortLbl.text = "ABORTED";
                _abortFill.ProgressEnd = 1f;
                _abortFill.SetVerticesDirty();
            }
            else
            {
                OnAbortSlideProgress(0f);
            }
        }

        private sealed class SlideToAbortProxy : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
        {
            public NavControlWidget Owner;
            private float _startX;
            private float _ratio;

            public void OnBeginDrag(PointerEventData eventData)
            {
                _startX = eventData.position.x;
                _ratio = 0f;
            }

            public void OnDrag(PointerEventData eventData)
            {
                float maxPx = 96f * Owner.Frame.Scale;
                _ratio = Mathf.Clamp01((eventData.position.x - _startX) / Mathf.Max(20f, maxPx));
                Owner.OnAbortSlideProgress(_ratio);
            }

            public void OnEndDrag(PointerEventData eventData)
            {
                Owner.OnAbortSlideRelease(_ratio);
            }
        }
    }
}
