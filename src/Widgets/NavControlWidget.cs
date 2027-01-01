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
        private readonly TrajectoriesBridge _trj;
        private readonly ReentryPopup _reentryPopup;
        private readonly PlaneModeController _planeMode;
        private readonly VectorHudSettings _cfg;
        private readonly ZeroAllocFormatter _fmt = new ZeroAllocFormatter(32);

        private VectorNavBallGraphic _navBall;
        private TextMeshProUGUI _frameLbl, _velVal, _guidLbl, _ascLbl, _trjLbl, _thrVal, _gVal, _hdgVal, _pitVal, _rolVal;
        private VectorRectGraphic _topSeam, _frameBg, _guidBg, _ascBg, _ascIcon, _trjBg, _trjIcon, _thrBar, _gBar, _gPeakTick, _vSeam, _attCloseBg, _botBg;
        private RectTransform _navPaneRt, _railPaneRt;
        private WidgetLayoutVariant _variant = WidgetLayoutVariant.Default;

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
        private bool _trjGuidActive;
        private bool _trjGuidArmed;
        private float _nextTrjGuidTime;
        private GuidanceCommand _activeCmd = GuidanceCommand.Hold;
        private readonly ReentryBankController _bankCtrl = new ReentryBankController();
        private readonly TaemHacController _taemCtrl = new TaemHacController();
        private readonly StarshipLandingController _starshipCtrl = new StarshipLandingController();
        private readonly ReentryRcsSupervisor _rcsSup = new ReentryRcsSupervisor();
        private Guid _aeroCtrlVesselId;
        private int _aeroCtrlPartCount = -1;
        private bool _hasAeroCtrlSurfaces;
        private bool _hasRcsModules;
        private bool _hasLastCmdAtt;
        private Vector3 _lastCmdNose;
        private Vector3 _lastCmdDorsal;
        private bool _lastCmdLockRoll;
        private float _lastRcsStandbyBannerTime = -100f;

        public ReentryBankController BankController => _bankCtrl;
        public TaemHacController TaemController => _taemCtrl;
        public StarshipLandingController StarshipController => _starshipCtrl;
        public ReentryRcsSupervisor RcsSupervisor => _rcsSup;
        public bool IsTrjGuidActive => _trjGuidActive;
        public bool IsTrjGuidArmed => _trjGuidArmed;
        public bool CanUseTrjGuid => (_mj != null && _mj.HasVesselMechJeb || HasStarshipFlapGncApi) && _trj != null && _trj.IsInstalled;
        public event Action OnTrjGuidChanged;

        public void ArmAutoTrjGuidance()
        {
            if (_trjGuidActive || !CanUseTrjGuid) return;
            _trjGuidArmed = true;
            SyncBankConfigToSolver();
            RefreshTrjButtonVisual();
            OnTrjGuidChanged?.Invoke();
        }

        public void SyncBankConfigToSolver()
        {
            if (_trj == null || !_trj.IsInstalled || _cfg == null) return;
            bool enableBank = _cfg.ReentryMode == ReentryGuidMode.BankSTurn;
            Vessel v = FlightGlobals.ActiveVessel;
            double taemDist = ReentryBankController.ResolveEffectiveTaemDistMeters(v != null ? v.mainBody : null, _cfg, _trj);

            _trj.SetEnergyGuidanceConfig(
                enableBank,
                _cfg.ReentryUseAutoAoA,
                _cfg.ReentryVehicleClass,
                _cfg.ReentryMaxAoADeg,
                _cfg.ReentryMaxBankDeg,
                _cfg.ReentryFixedBankDeg,
                _cfg.ReentryCorridorDeg,
                _cfg.ReentryRollRateDegSec,
                _cfg.ReentryMaxG,
                taemDist,
                _cfg.ReentryCutoffMach,
                _cfg.ReentryInvertLift,
                _cfg.ReentryOnlineAeroBias,
                _cfg.ReentryAoAModulation,
                _cfg.ReentryShowFootprint,
                _bankCtrl.BankSign);
        }

        public void RequestManualRollFlip()
        {
            _bankCtrl.RequestManualFlip();
        }

        // Soft-optional compiled delegate to StarshipFlaps.StarshipFlapGuidanceAPI (zero hard dependency!)
        private static bool s_sfApiResolved;
        private static Action<Vessel, Vector3, Vector3, bool, float> s_sfSetTarget;
        private static Action<Vessel> s_sfClearTarget;
        private static bool HasStarshipFlapGncApi { get { EnsureStarshipFlapApi(); return s_sfSetTarget != null; } }

        private static void EnsureStarshipFlapApi()
        {
            if (s_sfApiResolved) return;
            s_sfApiResolved = true;
            try
            {
                foreach (var la in AssemblyLoader.loadedAssemblies)
                {
                    if (la.assembly == null || la.assembly.GetName().Name != "StarshipFlaps") continue;
                    Type t = la.assembly.GetType("StarshipFlaps.StarshipFlapGuidanceAPI");
                    if (t == null) break;
                    var mSet = t.GetMethod("SetExternalTargetDirection", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                    var mClr = t.GetMethod("ClearExternalTarget", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                    if (mSet != null) s_sfSetTarget = (Action<Vessel, Vector3, Vector3, bool, float>)Delegate.CreateDelegate(typeof(Action<Vessel, Vector3, Vector3, bool, float>), mSet);
                    if (mClr != null) s_sfClearTarget = (Action<Vessel>)Delegate.CreateDelegate(typeof(Action<Vessel>), mClr);
                    break;
                }
            }
            catch { }
        }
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
        private Guid _lastVesselId;
        private float _nextTextTime;
        private int _lastAvailMask = -1;
        private float _lastThrH = -1f;
        private float _lastGH = -1f;
        private float _lastPeakGY = -1f;
        private Color _lastGCol = Color.clear;

        public NavControlWidget(Transform canvasRoot, MechJebBridge mj, MechJebAscentBridge asc, LaunchGuidancePopup launchPopup, TrajectoriesBridge trj, ReentryPopup reentryPopup, VectorHudSettings cfg, PlaneModeController planeMode = null)
        {
            _mj = mj;
            _asc = asc;
            _launchPopup = launchPopup;
            _trj = trj;
            _reentryPopup = reentryPopup;
            _planeMode = planeMode;
            _cfg = cfg;
            _bankCtrl.TerminalExtension = _taemCtrl;
            _bankCtrl.StarshipTerminalExtension = _starshipCtrl;
            Frame = WidgetFrame.Create("nav", canvasRoot, 380f, 300f, 188f);
            BuildCore(cfg);
            BuildAttWing();
            if (_launchPopup != null)
                _launchPopup.OnVisibilityChanged += RefreshAscButtonVisual;
            if (_reentryPopup != null)
                _reentryPopup.OnVisibilityChanged += RefreshTrjButtonVisual;
            RefreshGuidanceStyles();
            RefreshAscButtonVisual();
            RefreshTrjButtonVisual();
            Frame.OnWingSideChanged += ApplySideLayout;
            ApplySideLayout(Frame.IsWingFlippedLeft);
        }

        private void BuildCore(VectorHudSettings cfg)
        {
            Transform root = Frame.ContentRect;

            // TOP BAR (h = 30)
            _topSeam = VectorResources.CreatePanel("TopSeam", root, VectorResources.LineSoft, Color.clear, 0f);
            VectorResources.SetTopLeft(_topSeam.rectTransform, 0f, 30f, 380f, 1f);

            VectorResources.CreateButton("FrameBtn", root, "OBT", 9.5f, CycleSpeedFrame, out _frameBg, out _frameLbl);
            VectorResources.SetButtonStyle(_frameBg, _frameLbl, VectorResources.Surface1, VectorResources.LineStrong, VectorResources.Fg);
            VectorResources.SetTopLeft(_frameBg.rectTransform, 8f, 5f, 44f, 20f);

            _velVal = VectorResources.CreateText("VelVal", root, "0.0 m/s", 16.0f, VectorResources.Fg, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.SetTopLeft(_velVal.rectTransform, 54f, 2f, 160f, 26f);

            VectorResources.CreateButton("TrjBtn", root, "TRJ", 8.6f, () => _reentryPopup?.Toggle(), out _trjBg, out _trjLbl);
            VectorResources.SetTopLeft(_trjBg.rectTransform, 216f, 5f, 46f, 20f);
            VectorResources.Stretch(_trjLbl.rectTransform, 13f, 0f, 2f, 0f);
            _trjIcon = VectorResources.CreatePanel("TrjIco", _trjBg.transform, Color.clear, Color.clear, 0f, false);
            _trjIcon.Glyph = VectorGlyphType.Trajectory;
            _trjIcon.GlyphColor = VectorResources.Fg2;
            VectorResources.SetTopLeft(_trjIcon.rectTransform, 3f, 3f, 12f, 14f);
            if (_trj == null || !_trj.IsInstalled) _trjBg.gameObject.SetActive(false);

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

            // Predicted Reentry Peak-G tick mark overlaid on G-meter (auto-hides when no atmospheric impact!)
            _gPeakTick = VectorResources.CreatePanel("GPeakTick", gTrack.transform, VectorResources.Amber, Color.clear, 0f);
            _gPeakTick.rectTransform.anchorMin = new Vector2(0.5f, 0f);
            _gPeakTick.rectTransform.anchorMax = new Vector2(0.5f, 0f);
            _gPeakTick.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            _gPeakTick.rectTransform.anchoredPosition = new Vector2(0f, 0f);
            _gPeakTick.rectTransform.sizeDelta = new Vector2(11f, 2f);
            _gPeakTick.gameObject.SetActive(false);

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

            string[] names = { "HOLD", "PRO", "RET", "NML", "ANM", "RAD+", "RAD-", "TGT", "ATGT", "NODE", "ATT" };
            VectorGlyphType[] glyphs =
            {
                VectorGlyphType.SasHold,
                VectorGlyphType.SasPrograde, VectorGlyphType.SasRetrograde,
                VectorGlyphType.SasNormal,   VectorGlyphType.SasAntiNormal,
                VectorGlyphType.SasRadialOut, VectorGlyphType.SasRadialIn,
                VectorGlyphType.SasTarget,   VectorGlyphType.SasAntiTarget,
                VectorGlyphType.SasManeuver, VectorGlyphType.None
            };

            for (int i = 0; i < _gCmds.Length; i++)
            {
                GuidanceCommand cmd = _gCmds[i];
                if (i == 0)
                {
                    VectorResources.CreateButton("G_" + names[i], rp, "HOLD", 9f, () => OnGuidanceClick(cmd), out _gBgs[i], out _gLbls[i]);
                    _gBgs[i].Glyph = glyphs[i];
                    _gBgs[i].GlyphColor = VectorResources.Fg2;
                    _gBgs[i].GlyphOffset = new Vector2(-20f, 0f);
                    VectorResources.Stretch(_gLbls[i].rectTransform, 27f, 0f, 4f, 0f);
                    VectorResources.SetTopLeft(_gBgs[i].rectTransform, 6f, 5f, 81f, 30f);
                }
                else if (glyphs[i] != VectorGlyphType.None)
                {
                    // Pure-vector AA icon button (zero child TMP / batches cleanly with button geometry!)
                    VectorResources.CreateIconButton("G_" + names[i], rp, glyphs[i], () => OnGuidanceClick(cmd), out _gBgs[i]);
                    _gLbls[i] = null;
                    int r = (i - 1) / 2;
                    int c = (i - 1) % 2;
                    VectorResources.SetTopLeft(_gBgs[i].rectTransform, 6f + c * 42f, 39f + r * 38f, 39f, 34f);
                }
                else
                {
                    VectorResources.CreateButton("G_" + names[i], rp, names[i], 8.5f, () => OnGuidanceClick(cmd), out _gBgs[i], out _gLbls[i]);
                    int r = (i - 1) / 2;
                    int c = (i - 1) % 2;
                    VectorResources.SetTopLeft(_gBgs[i].rectTransform, 6f + c * 42f, 39f + r * 38f, 39f, 34f);
                }
            }

            // BOTTOM BAR: RCS / BRK / GEAR / LGHT + Slide-to-Abort
            _botBg = VectorResources.CreatePanel("BotBar", root, new Color(0.024f, 0.031f, 0.043f, 0.65f), VectorResources.Line, 1f);
            _botBg.BorderBottom = false; _botBg.BorderLeft = false; _botBg.BorderRight = false;
            VectorResources.SetTopLeft(_botBg.rectTransform, 0f, 268f, 380f, 32f);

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

        public void SetBoxOpacity(float opacity)
        {
            if (_botBg == null) return;
            float op = Mathf.Clamp01(opacity);
            Color fill = new Color(0.024f, 0.031f, 0.043f, 0.65f * op);
            Color border = op <= 0.01f
                ? Color.clear
                : new Color(VectorResources.Line.r, VectorResources.Line.g, VectorResources.Line.b,
                    VectorResources.Line.a * Mathf.Lerp(0.35f, 1f, op));
            if (_botBg.FillColor != fill || _botBg.BorderColor != border)
            {
                _botBg.FillColor = fill;
                _botBg.BorderColor = border;
                _botBg.SetVerticesDirty();
            }
        }

        public void SetVariant(WidgetLayoutVariant variant)
        {
            variant = VectorHudSettings.SanitizeVariant("nav", variant);
            _variant = variant;

            if (_variant == WidgetLayoutVariant.Vertical)
            {
                // Preserves full 194x194 NavBall while saving 94px horizontal width by docking Guidance Rail underneath!
                Frame.SetCoreSize(286f, 393f);
                Frame.ConfigureWing(WingDockAxis.Horizontal, 188f, 300f, alignBottom: true);

                VectorResources.SetTopLeft(_topSeam.rectTransform, 0f, 30f, 286f, 1f);
                VectorResources.SetTopLeft(_navPaneRt, 0f, 31f, 286f, 237f);
                VectorResources.SetTopLeft(_vSeam.rectTransform, 0f, 268f, 286f, 1f);
                VectorResources.SetTopLeft(_railPaneRt, 0f, 269f, 286f, 92f);

                // Top bar: OBT | full-size Velocity | GUID
                VectorResources.SetTopLeft(_frameBg.rectTransform, 6f, 5f, 42f, 20f);
                VectorResources.SetTopLeft(_velVal.rectTransform, 52f, 2f, 174f, 26f);
                VectorResources.SetTopLeft(_guidBg.rectTransform, 230f, 5f, 50f, 20f);

                // Guidance Block Row 1: HOLD + optional TRJ + optional ASC
                bool hasTrj = _trj != null && _trj.IsInstalled;
                bool hasAsc = _asc != null && _mj.IsMechJebInstalled;
                float holdW = (hasTrj && hasAsc) ? 110f : ((hasTrj || hasAsc) ? 186f : 274f);
                VectorResources.SetTopLeft(_gBgs[0].rectTransform, 6f, 5f, holdW, 22f);
                _gBgs[0].GlyphOffset = new Vector2(-24f, 0f);
                _gBgs[0].SetVerticesDirty();
                VectorResources.Stretch(_gLbls[0].rectTransform, 24f, 0f, 4f, 0f);

                if (hasTrj && hasAsc)
                {
                    VectorResources.SetTopLeft(_trjBg.rectTransform, 122f, 274f, 76f, 22f);
                    VectorResources.SetTopLeft(_trjIcon.rectTransform, 14f, 4f, 12f, 14f);
                    VectorResources.SetTopLeft(_ascBg.rectTransform, 204f, 274f, 76f, 22f);
                    VectorResources.SetTopLeft(_ascIcon.rectTransform, 14f, 4f, 12f, 14f);
                }
                else if (hasTrj)
                {
                    VectorResources.SetTopLeft(_trjBg.rectTransform, 198f, 274f, 82f, 22f);
                    VectorResources.SetTopLeft(_trjIcon.rectTransform, 16f, 4f, 12f, 14f);
                }
                else if (hasAsc)
                {
                    VectorResources.SetTopLeft(_ascBg.rectTransform, 198f, 274f, 82f, 22f);
                    VectorResources.SetTopLeft(_ascIcon.rectTransform, 16f, 4f, 12f, 14f);
                }

                // Guidance Block Rows 2-3: 5x2 paired vertical columns (PRO/RET, NML/ANM, RAD+/RAD-, TGT/ATGT, NODE/ATT)
                for (int i = 1; i < _gCmds.Length; i++)
                {
                    int col = (i - 1) / 2;
                    int row = (i - 1) % 2;
                    VectorResources.SetTopLeft(_gBgs[i].rectTransform, 6f + col * 55.5f, 31f + row * 30f, 52f, 27f);
                    _gBgs[i].SetVerticesDirty();
                }

                // Bottom Utility Bar (y = 361..393)
                VectorResources.SetTopLeft(_botBg.rectTransform, 0f, 361f, 286f, 32f);
                VectorResources.SetTopLeft(_rcsBg.rectTransform, 6f, 366f, 36f, 22f);
                VectorResources.SetTopLeft(_brkBg.rectTransform, 45f, 366f, 36f, 22f);
                VectorResources.SetTopLeft(_gearBg.rectTransform, 84f, 366f, 40f, 22f);
                VectorResources.SetTopLeft(_lghtBg.rectTransform, 127f, 366f, 40f, 22f);
                VectorResources.SetTopLeft(_abortTrackBg.rectTransform, 174f, 366f, 106f, 22f);
            }
            else
            {
                Frame.SetCoreSize(380f, 300f);
                Frame.ConfigureWing(WingDockAxis.Horizontal, 188f, 0f, alignBottom: false);

                VectorResources.SetTopLeft(_topSeam.rectTransform, 0f, 30f, 380f, 1f);
                VectorResources.SetTopLeft(_trjIcon.rectTransform, 3f, 3f, 12f, 14f);
                VectorResources.SetTopLeft(_ascIcon.rectTransform, 3f, 3f, 12f, 14f);

                VectorResources.SetTopLeft(_gBgs[0].rectTransform, 6f, 5f, 81f, 30f);
                _gBgs[0].GlyphOffset = new Vector2(-20f, 0f);
                _gBgs[0].SetVerticesDirty();
                VectorResources.Stretch(_gLbls[0].rectTransform, 27f, 0f, 4f, 0f);

                for (int i = 1; i < _gCmds.Length; i++)
                {
                    int r = (i - 1) / 2;
                    int c = (i - 1) % 2;
                    VectorResources.SetTopLeft(_gBgs[i].rectTransform, 6f + c * 42f, 39f + r * 38f, 39f, 34f);
                    _gBgs[i].SetVerticesDirty();
                }

                VectorResources.SetTopLeft(_botBg.rectTransform, 0f, 268f, 380f, 32f);
                VectorResources.SetTopLeft(_rcsBg.rectTransform, 8f, 273f, 40f, 22f);
                VectorResources.SetTopLeft(_brkBg.rectTransform, 52f, 273f, 40f, 22f);
                VectorResources.SetTopLeft(_gearBg.rectTransform, 96f, 273f, 44f, 22f);
                VectorResources.SetTopLeft(_lghtBg.rectTransform, 144f, 273f, 44f, 22f);
                VectorResources.SetTopLeft(_abortTrackBg.rectTransform, 250f, 273f, 122f, 22f);
            }

            ApplySideLayout(Frame.IsWingFlippedLeft);
        }

        private void ApplySideLayout(bool flippedLeft)
        {
            if (_variant == WidgetLayoutVariant.Vertical)
            {
                if (flippedLeft)
                {
                    VectorResources.SetTopLeft(_attCloseBg.rectTransform, 7f, 6f, 20f, 20f);
                    VectorResources.SetTopLeft(_liveBg.rectTransform, 31f, 6f, 72f, 20f);
                    VectorResources.SetTopLeft(_planBg.rectTransform, 105f, 6f, 72f, 20f);
                }
                else
                {
                    VectorResources.SetTopLeft(_liveBg.rectTransform, 7f, 6f, 72f, 20f);
                    VectorResources.SetTopLeft(_planBg.rectTransform, 81f, 6f, 72f, 20f);
                    VectorResources.SetTopLeft(_attCloseBg.rectTransform, 160f, 6f, 20f, 20f);
                }
                return;
            }

            if (flippedLeft)
            {
                // Mirror Guidance Rail to LEFT edge directly adjacent to left-expanding ATT wing!
                VectorResources.SetTopLeft(_railPaneRt, 0f, 31f, 93f, 237f);
                VectorResources.SetTopLeft(_vSeam.rectTransform, 93f, 31f, 1f, 237f);
                VectorResources.SetTopLeft(_navPaneRt, 94f, 31f, 286f, 237f);

                VectorResources.SetTopLeft(_guidBg.rectTransform, 8f, 5f, 54f, 20f);
                VectorResources.SetTopLeft(_ascBg.rectTransform, 66f, 5f, 48f, 20f);
                VectorResources.SetTopLeft(_trjBg.rectTransform, 118f, 5f, 46f, 20f);
                bool hasTrj = _trj != null && _trj.IsInstalled;
                VectorResources.SetTopLeft(_velVal.rectTransform, hasTrj ? 166f : 118f, 2f, hasTrj ? 158f : 206f, 26f);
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
                bool hasTrj = _trj != null && _trj.IsInstalled;
                VectorResources.SetTopLeft(_velVal.rectTransform, 54f, 2f, hasTrj ? 158f : 208f, 26f);
                VectorResources.SetTopLeft(_trjBg.rectTransform, 216f, 5f, 46f, 20f);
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
            if (v.id != _lastVesselId)
            {
                _lastVesselId = v.id;
                _bankCtrl.Reset();
                _taemCtrl.Reset();
                _taemCtrl.InvalidateRunwayCache();
                _starshipCtrl.Reset();
                _rcsSup.Reset();
                _hasLastCmdAtt = false;
                _planeMode?.SetEnabled(false, postMessage: false);
                _trjGuidArmed = false;
                if (_trjGuidActive) DisengageTrjGuidance(false);
            }

            // 0-latency Stick-Override Handoff near Sky Gate (checked every frame, 0 B GC!)
            if (_trjGuidActive && _taemCtrl.HandoffReady && TaemHacController.IsHumanStickOverrideActive())
            {
                PerformSkyGatePilotHandoff(v, "PILOT OVERRIDE — MANUAL CONTROL");
            }

            // Adaptive On-Demand Reentry RCS Supervisor (fuel-saving standby + instant closed-loop LOC recovery!)
            if (_trjGuidActive && _cfg.ReentryAutoRcsOff)
                UpdateAutoRcsSupervisor(v);
            else if (_rcsSup.Status != RcsSupervisorStatus.Idle)
                _rcsSup.Reset();

            // Auto-Arm Reentry Guidance: waits cleanly until all deorbit maneuver nodes finish,
            // then engages FNPEG S-Turn Guidance seamlessly as vessel approaches Entry Interface!
            if (_trjGuidArmed && !_trjGuidActive)
            {
                if (v.LandedOrSplashed || !CanUseTrjGuid)
                {
                    _trjGuidArmed = false;
                    OnTrjGuidChanged?.Invoke();
                }
                else
                {
                    int remNodes = v.patchedConicSolver != null && v.patchedConicSolver.maneuverNodes != null
                        ? v.patchedConicSolver.maneuverNodes.Count
                        : 0;
                    bool burnDone = remNodes == 0 && (_mj == null || !_mj.IsNodeExecuting());
                    bool enteringAtmo = v.mainBody != null && v.mainBody.atmosphere && v.orbit != null &&
                                        v.orbit.PeA < v.mainBody.atmosphereDepth &&
                                        v.altitude <= v.mainBody.atmosphereDepth * 1.18;
                    if (burnDone && enteringAtmo)
                    {
                        _trjGuidArmed = false;
                        ToggleTrjGuidance();
                    }
                }
            }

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

            // Keep Trajectories telemetry fresh even if Altimetry is hidden (internally rate-limited at 12.5 Hz)
            _trj?.Poll(v);

            bool bankMode = _cfg.ReentryMode == ReentryGuidMode.BankSTurn;
            bool needBankEval = bankMode && _trj != null && _trj.IsInstalled && !v.LandedOrSplashed &&
                                (_trjGuidActive || _trj.DisplayTrajectories || (_reentryPopup != null && _reentryPopup.IsOpen));
            if (!needBankEval && _bankCtrl.HasValidCue)
                _bankCtrl.Reset();

            // Rate-limited (~8.3 Hz) Bank-Angle S-Turn + TRJ GUID evaluation (0 B GC!)
            bool doGuidTick = Time.unscaledTime >= _nextTrjGuidTime;
            if (doGuidTick && (needBankEval || _trjGuidActive))
            {
                bool starshipPowered = _cfg.ReentryVehicleClass == 1 &&
                    (_starshipCtrl.Phase == StarshipPhase.FlipManeuver || _starshipCtrl.Phase == StarshipPhase.PoweredLanding);
                _nextTrjGuidTime = Time.unscaledTime + (starshipPowered ? 0.04f : 0.12f);
                SyncBankConfigToSolver();

                bool bankValid = false;
                Vector3 bankNose = Vector3.zero;
                Vector3 bankDorsal = Vector3.zero;
                if (needBankEval)
                {
                    bankValid = _bankCtrl.UpdateGuidance(v, _trj, _cfg, out bankNose, out bankDorsal);
                    if (!_bankCtrl.IsTerminalExtensionActive)
                        _taemCtrl.RefreshRunwayAndOverlay(v, _trj, _cfg, _trj.DisplayTrajectories || _trjGuidActive || _taemCtrl.Phase == TaemPhase.HandedOff || (_reentryPopup != null && _reentryPopup.IsOpen));
                }
                else
                {
                    _bankCtrl.Reset();
                    if (_taemCtrl.Phase != TaemPhase.HandedOff)
                        _taemCtrl.Reset();
                    _taemCtrl.RefreshRunwayAndOverlay(v, _trj, _cfg, _taemCtrl.Phase == TaemPhase.HandedOff && !v.LandedOrSplashed);
                }

                // Sky Gate Pilot Handoff (Spaceplane): release autopilot cleanly, stabilize with Stock SAS Hold, and enable Plane Mode!
                if (_trjGuidActive && _taemCtrl.HandoffTriggered)
                {
                    string hMsg = string.IsNullOrEmpty(_taemCtrl.HandoffReason) ? "SKY GATE REACHED — PILOT HANDOFF" : _taemCtrl.HandoffReason;
                    PerformSkyGatePilotHandoff(v, hMsg);
                }

                // Starship Touchdown or Low-TWR Abort Handoff: cut throttle, detach FBW, stabilize upright with Stock SAS!
                if (_trjGuidActive && (_starshipCtrl.TouchdownTriggered || _starshipCtrl.AbortTriggered))
                {
                    string sMsg = string.IsNullOrEmpty(_starshipCtrl.StatusMessage) ? "STARSHIP TOUCHDOWN" : _starshipCtrl.StatusMessage;
                    bool cutThr = _starshipCtrl.TouchdownTriggered;
                    DisengageTrjGuidance(turnGuidanceOff: false);
                    if (cutThr && FlightInputHandler.state != null) FlightInputHandler.state.mainThrottle = 0f;
                    _mj.ApplyGuidance(v, GuidanceCommand.Hold, FlightGlobals.speedDisplayMode, preferStockSas: true);
                    _guidOn = v.ActionGroups[KSPActionGroup.SAS];
                    _activeCmd = GuidanceCommand.Hold;
                    RefreshGuidanceStyles();
                    RefreshTrjButtonVisual();
                    ScreenMessages.PostScreenMessage(sMsg, 5.0f, ScreenMessageStyle.UPPER_CENTER);
                }

                // Live TRJ GUID autopilot tracking:
                // - S-TURN mode: stability-axis banked (nose, dorsal) -> exact AoA, zero sideslip, smooth roll reversals!
                // - DIRECT mode: existing pitch/yaw CorrectedDir with wings-level roll=0.
                // Feeds BOTH MechJeb2 SmartASS AND StarshipFlaps Precision Flap GNC simultaneously!
                if (_trjGuidActive)
                {
                    if ((!_mj.HasVesselMechJeb && !HasStarshipFlapGncApi) || v.LandedOrSplashed || (_asc != null && _asc.IsEngaged))
                    {
                        DisengageTrjGuidance(false);
                    }
                    else
                    {
                        Vector3 steerDir = Vector3.zero;
                        Vector3 dorsalDes = Vector3.zero;

                        if (bankMode && bankValid && bankNose.sqrMagnitude > 0.01f)
                        {
                            steerDir = bankNose;
                            dorsalDes = bankDorsal;
                        }
                        else
                        {
                            if (_trj != null && _trj.HasNavGuidance)
                            {
                                if (_trj.HasTarget && _trj.HasImpact && _trj.CorrectedDir.sqrMagnitude > 0.01f)
                                    steerDir = _trj.CorrectedDir.normalized;
                                else if (_trj.PlannedDir.sqrMagnitude > 0.01f)
                                    steerDir = _trj.PlannedDir.normalized;
                            }
                            if (steerDir.sqrMagnitude <= 0.01f && _trj != null)
                                _trj.TryComputeLocalPlannedDir(v, out steerDir);
                            if (steerDir.sqrMagnitude <= 0.01f && v.srf_velocity.sqrMagnitude > 1.0)
                                steerDir = (_trj != null && _trj.IsProgradeEntry) ? (Vector3)v.srf_velocity.normalized : -(Vector3)v.srf_velocity.normalized;

                            if (steerDir.sqrMagnitude > 0.01f)
                            {
                                dorsalDes = Vector3.ProjectOnPlane(up, steerDir);
                                if (dorsalDes.sqrMagnitude < 1e-4f) dorsalDes = -rt.forward;
                                dorsalDes.Normalize();
                            }
                        }

                        if (steerDir.sqrMagnitude > 0.01f)
                        {
                            bool lockRol = _cfg.ReentryVehicleClass != 1 || !_bankCtrl.IsTerminalExtensionActive || _starshipCtrl.LockRollRequested;
                            _hasLastCmdAtt = true;
                            _lastCmdNose = steerDir.normalized;
                            _lastCmdDorsal = dorsalDes.sqrMagnitude > 0.01f ? dorsalDes.normalized : (-rt.forward);
                            _lastCmdLockRoll = bankMode && lockRol;

                            if (_mj.HasVesselMechJeb)
                            {
                                double trjPit = Mathf.Asin(Mathf.Clamp(Vector3.Dot(steerDir, up), -1f, 1f)) * Mathf.Rad2Deg;
                                Vector3 hdgRef = Math.Abs(trjPit) > 88.5
                                    ? Vector3.ProjectOnPlane((Vector3)v.srf_velocity, up)
                                    : steerDir;
                                if (hdgRef.sqrMagnitude < 1e-4f) hdgRef = north;
                                double trjHdg = (Mathf.Atan2(Vector3.Dot(hdgRef, east), Vector3.Dot(hdgRef, north)) * Mathf.Rad2Deg + 360f) % 360f;

                                double trjRol = 0.0;
                                if (bankMode && dorsalDes.sqrMagnitude > 0.01f)
                                {
                                    Vector3 fRight = Vector3.Cross(up, steerDir);
                                    if (fRight.sqrMagnitude > 1e-6f)
                                    {
                                        fRight.Normalize();
                                        Vector3 fUp = Vector3.Cross(steerDir, fRight).normalized;
                                        trjRol = Mathf.Atan2(Vector3.Dot(dorsalDes, fRight), Vector3.Dot(dorsalDes, fUp)) * Mathf.Rad2Deg;
                                    }
                                }

                                _mj.ApplyGuidance(v, GuidanceCommand.SurfaceAtt, FlightGlobals.SpeedDisplayModes.Surface,
                                    trjHdg, trjPit, trjRol, lockRoll: lockRol, resetPid: false, preferStockSas: false);
                            }

                            // Feed exact 3D nose + banked dorsal vector into StarshipFlaps Precision GNC (clear during vertical flip/burn!)
                            EnsureStarshipFlapApi();
                            bool starshipVertical = _cfg.ReentryVehicleClass == 1 && _bankCtrl.IsTerminalExtensionActive && !_starshipCtrl.IsUsingFlapBellyFlop;
                            if (starshipVertical)
                            {
                                s_sfClearTarget?.Invoke(v);
                            }
                            else if (s_sfSetTarget != null)
                            {
                                s_sfSetTarget(v, steerDir, dorsalDes, true, 0.45f);
                            }
                        }
                    }
                }
            }

            // Trajectories native Vector NavBall entry guidance markers (Planned ref + Corrected/Banked steering + Rim Bank Cue!)
            bool showTrajMarkers = _trj != null && _trj.IsInstalled && _trj.HasNavGuidance &&
                                   (_trjGuidActive || _trj.HasTarget || _trj.DisplayTrajectories || (_reentryPopup != null && _reentryPopup.IsOpen));
            if (showTrajMarkers)
            {
                _navBall.TrajPlanned = new NavMarkerData { WorldDir = _trj.PlannedDir, Valid = _trj.PlannedDir.sqrMagnitude > 0.01f };
                if (bankMode && _bankCtrl.HasValidCue)
                {
                    _navBall.TrajCorrected = new NavMarkerData { WorldDir = _bankCtrl.BankedNoseDir, Valid = true };
                    _navBall.TrajBankCueValid = _bankCtrl.Phase != ReentryBankPhase.Idle;
                    _navBall.TrajBankDorsalDir = _bankCtrl.BankedDorsalDir;
                    _navBall.TrajBankReversing = _bankCtrl.Phase == ReentryBankPhase.Reversing;
                }
                else
                {
                    bool showCorrected = _trj.HasTarget && _trj.HasImpact && _trj.CorrectedDir.sqrMagnitude > 0.01f;
                    _navBall.TrajCorrected = new NavMarkerData { WorldDir = _trj.CorrectedDir, Valid = showCorrected };
                    _navBall.TrajBankCueValid = false;
                }
            }
            else
            {
                _navBall.TrajPlanned.Valid = false;
                _navBall.TrajCorrected.Valid = false;
                _navBall.TrajBankCueValid = false;
            }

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
                float thrH = Mathf.Max(2f, 152f * thr);
                if (Mathf.Abs(thrH - _lastThrH) > 0.15f)
                {
                    _lastThrH = thrH;
                    _thrBar.rectTransform.sizeDelta = new Vector2(0f, thrH);
                }
                _fmt.Clear(); _fmt.AppendInt(Mathf.RoundToInt(thr * 100f)); _fmt.Append('%'); _fmt.Commit(_thrVal);

                float gee = (float)v.geeForce;
                float gH = Mathf.Max(2f, 152f * Mathf.Clamp01(gee / 6f));
                Color gCol = gee > 4.5f ? VectorResources.Danger : (gee > 3f ? VectorResources.Amber : VectorResources.Ok);
                if (Mathf.Abs(gH - _lastGH) > 0.15f)
                {
                    _lastGH = gH;
                    _gBar.rectTransform.sizeDelta = new Vector2(0f, gH);
                }
                if (_lastGCol != gCol)
                {
                    _lastGCol = gCol;
                    _gBar.FillColor = gCol;
                    _gBar.SetVerticesDirty();
                }
                _fmt.Clear(); _fmt.AppendFixed(gee, 1); _fmt.Commit(_gVal);

                // Predicted Reentry Peak-G tick on G-meter (auto-hides when no atmospheric impact!)
                bool showPeakG = _trj != null && _trj.IsInstalled && _trj.HasImpact && _trj.MaxGForce >= 0.5f;
                if (_gPeakTick.gameObject.activeSelf != showPeakG)
                    _gPeakTick.gameObject.SetActive(showPeakG);
                if (showPeakG)
                {
                    float pY = 152f * Mathf.Clamp01(_trj.MaxGForce / 6f);
                    if (Mathf.Abs(pY - _lastPeakGY) > 0.25f)
                    {
                        _lastPeakGY = pY;
                        _gPeakTick.rectTransform.anchoredPosition = new Vector2(0f, pY);
                    }
                    Color pCol = _trj.MaxGForce > 5f ? VectorResources.Danger : (_trj.MaxGForce > 3f ? VectorResources.Amber : VectorResources.Accent);
                    if (_gPeakTick.FillColor != pCol) { _gPeakTick.FillColor = pCol; _gPeakTick.SetVerticesDirty(); }
                }

                // Sync system button states (dirty-guarded -> 0 rebuilds in steady state)
                SyncSysBtn(_rcsBg, _rcsLbl, v.ActionGroups[KSPActionGroup.RCS], VectorResources.Ok, VectorResources.OkFill);
                SyncSysBtn(_brkBg, _brkLbl, v.ActionGroups[KSPActionGroup.Brakes], VectorResources.Amber, VectorResources.AmberFill);
                SyncSysBtn(_gearBg, _gearLbl, v.ActionGroups[KSPActionGroup.Gear], VectorResources.Amber, VectorResources.AmberFill);
                SyncSysBtn(_lghtBg, _lghtLbl, v.ActionGroups[KSPActionGroup.Light], VectorResources.Accent, VectorResources.AccentFill);

                SyncStockSasState(v);
                RefreshAscButtonVisual();
                RefreshTrjButtonVisual();
            }
        }

        private bool UseStockSasBackend => _cfg.UseStockSasForGuidance || !_mj.HasVesselMechJeb;

        private void SyncStockSasState(Vessel v)
        {
            if ((_asc != null && _asc.IsEngaged) || _trjGuidActive) return;

            if (!UseStockSasBackend)
            {
                if (_lastAvailMask != -1)
                {
                    _lastAvailMask = -1;
                    RefreshGuidanceStyles();
                }
                return;
            }

            bool sasOn = v.ActionGroups[KSPActionGroup.SAS];

            // If ATT (SmartASS) is currently flying, only yield if pilot manually turned Stock SAS on (e.g. 'T' key)
            if (_guidOn && _activeCmd == GuidanceCommand.SurfaceAtt)
            {
                if (sasOn)
                {
                    _mj.SetSmartAssOff();
                    _isDamping = false;
                    _dampLbl.text = string.Empty;
                    Frame.SetWingOpen(false);
                    _activeCmd = v.Autopilot != null ? MechJebBridge.MapFromStockSasMode(v.Autopilot.Mode) : GuidanceCommand.Hold;
                    _lastAvailMask = ComputeStockSasAvailMask(v);
                    RefreshGuidanceStyles();
                }
                else
                {
                    int mask = ComputeStockSasAvailMask(v);
                    if (mask != _lastAvailMask)
                    {
                        _lastAvailMask = mask;
                        RefreshGuidanceStyles();
                    }
                }
                return;
            }

            GuidanceCommand liveCmd = v.Autopilot != null
                ? MechJebBridge.MapFromStockSasMode(v.Autopilot.Mode)
                : GuidanceCommand.Hold;
            int availMask = ComputeStockSasAvailMask(v);

            if (sasOn != _guidOn || (sasOn && liveCmd != _activeCmd) || availMask != _lastAvailMask)
            {
                _guidOn = sasOn;
                if (sasOn) _activeCmd = liveCmd;
                _lastAvailMask = availMask;
                RefreshGuidanceStyles();
            }
        }

        private int ComputeStockSasAvailMask(Vessel v)
        {
            if (v?.Autopilot == null) return 0x7FF;
            int mask = 0;
            for (int i = 0; i < _gCmds.Length; i++)
            {
                if (_gCmds[i] == GuidanceCommand.SurfaceAtt)
                {
                    if (_mj.HasVesselMechJeb) mask |= (1 << i);
                    continue;
                }
                if (v.Autopilot.CanSetMode(MechJebBridge.MapStockSasMode(_gCmds[i])))
                    mask |= (1 << i);
            }
            return mask;
        }

        public void OnGuidanceBackendChanged(Vessel v)
        {
            if (v != null && _guidOn && _activeCmd != GuidanceCommand.SurfaceAtt && (_asc == null || !_asc.IsEngaged))
            {
                _mj.ApplyGuidance(v, _activeCmd, FlightGlobals.speedDisplayMode, _appHdg, _appPit, _appRol, _lockRoll, true, _cfg.UseStockSasForGuidance);
                if (UseStockSasBackend && v.Autopilot != null)
                {
                    _guidOn = v.ActionGroups[KSPActionGroup.SAS];
                    if (_guidOn) _activeCmd = MechJebBridge.MapFromStockSasMode(v.Autopilot.Mode);
                }
            }
            _lastAvailMask = UseStockSasBackend && v != null ? ComputeStockSasAvailMask(v) : -1;
            RefreshGuidanceStyles();
        }

        private void RefreshAscButtonVisual()
        {
            if (_ascBg == null || !_ascBg.gameObject.activeSelf) return;
            bool engaged = _asc != null && _asc.IsEngaged;
            bool timed = _asc != null && _asc.IsTimedLaunch;
            bool open = _launchPopup != null && _launchPopup.IsOpen;

            Color icoCol;
            if (timed)
            {
                VectorResources.SetButtonStyle(_ascBg, _ascLbl, VectorResources.AmberFill, VectorResources.Amber, VectorResources.Amber);
                icoCol = VectorResources.Amber;
            }
            else if (engaged)
            {
                VectorResources.SetButtonStyle(_ascBg, _ascLbl, VectorResources.OkFill, VectorResources.Ok, VectorResources.Ok);
                icoCol = VectorResources.Ok;
            }
            else if (open)
            {
                VectorResources.SetButtonStyle(_ascBg, _ascLbl, VectorResources.AccentFill, VectorResources.Accent, VectorResources.Accent);
                icoCol = VectorResources.Accent;
            }
            else
            {
                VectorResources.SetButtonStyle(_ascBg, _ascLbl, VectorResources.Surface1, VectorResources.Line, VectorResources.Fg2);
                icoCol = VectorResources.Fg2;
            }
            if (_ascIcon.GlyphColor != icoCol)
            {
                _ascIcon.GlyphColor = icoCol;
                _ascIcon.SetVerticesDirty();
            }

            if (engaged)
            {
                if (_guidLbl.text != "ASC") _guidLbl.text = "ASC";
                VectorResources.SetButtonStyle(_guidBg, _guidLbl, VectorResources.OkFill, VectorResources.Ok, VectorResources.Ok);
            }
            else if (_trjGuidActive)
            {
                if (_guidLbl.text != "TRJ") _guidLbl.text = "TRJ";
                VectorResources.SetButtonStyle(_guidBg, _guidLbl, VectorResources.OkFill, VectorResources.Ok, VectorResources.Ok);
            }
            else if (_guidLbl.text == "ASC" || _guidLbl.text == "TRJ")
            {
                RefreshGuidanceStyles();
            }
        }

        public void ToggleTrjGuidance()
        {
            if (_trjGuidActive)
            {
                DisengageTrjGuidance(true);
                return;
            }
            if (_trjGuidArmed)
            {
                _trjGuidArmed = false;
                RefreshTrjButtonVisual();
                OnTrjGuidChanged?.Invoke();
                return;
            }
            if (!CanUseTrjGuid) return;
            if (_asc != null && _asc.IsEngaged) _asc.Disengage();
            _isDamping = false;
            _dampLbl.text = string.Empty;
            Frame.SetWingOpen(false);
            _trjGuidActive = true;
            _trjGuidArmed = false;
            _guidOn = true;
            _bankCtrl.Reset();
            _taemCtrl.Reset();
            _starshipCtrl.Reset();
            _rcsSup.Reset();
            _hasLastCmdAtt = false;
            SyncBankConfigToSolver();
            _nextTrjGuidTime = 0f;
            RefreshAscButtonVisual();
            RefreshTrjButtonVisual();
            OnTrjGuidChanged?.Invoke();
        }

        public void DisengageTrjGuidance(bool turnGuidanceOff = false)
        {
            if (!_trjGuidActive) return;
            _trjGuidActive = false;
            _taemCtrl.ReleaseSpeedbrakes();
            _starshipCtrl.Disengage(cutThrottle: false);
            _rcsSup.Reset();
            _hasLastCmdAtt = false;
            EnsureStarshipFlapApi();
            s_sfClearTarget?.Invoke(FlightGlobals.ActiveVessel);
            if (turnGuidanceOff)
            {
                _guidOn = false;
                _mj.ApplyGuidance(FlightGlobals.ActiveVessel, GuidanceCommand.Off, FlightGlobals.speedDisplayMode);
            }
            RefreshGuidanceStyles();
            RefreshTrjButtonVisual();
            OnTrjGuidChanged?.Invoke();
        }

        private void PerformSkyGatePilotHandoff(Vessel v, string reason)
        {
            DisengageTrjGuidance(turnGuidanceOff: false);

            // Switch cleanly from SmartASS -> Stock SAS StabilityAssist so attitude stays calm on handoff
            if (v != null)
            {
                _mj.ApplyGuidance(v, GuidanceCommand.Hold, FlightGlobals.speedDisplayMode, preferStockSas: true);
                _guidOn = v.ActionGroups[KSPActionGroup.SAS];
                _activeCmd = GuidanceCommand.Hold;
            }
            else
            {
                _guidOn = false;
            }

            // Enable native Plane Mode (A/D = Roll, Q/E = Yaw) for manual Alignment Cone & Final Approach!
            if (_cfg.ReentryVehicleClass == 0 && _planeMode != null)
            {
                _planeMode.SetEnabled(true, postMessage: false);
                ScreenMessages.PostScreenMessage(reason + " · PLANE MODE ON (A/D ROLL · Q/E YAW)", 5.0f, ScreenMessageStyle.UPPER_CENTER);
            }
            else
            {
                ScreenMessages.PostScreenMessage(reason, 4.5f, ScreenMessageStyle.UPPER_CENTER);
            }

            RefreshGuidanceStyles();
            RefreshTrjButtonVisual();
            OnTrjGuidChanged?.Invoke();
        }

        private void UpdateAutoRcsSupervisor(Vessel v)
        {
            if (v == null || v.LandedOrSplashed || v.mainBody == null || !v.mainBody.atmosphere || FlightDriver.Pause)
                return;
            if (TimeWarp.WarpMode == TimeWarp.Modes.HIGH && TimeWarp.CurrentRate > 1.01f)
                return;

            EnsureAeroCtrlCached(v);

            float dt = Mathf.Clamp(Time.deltaTime, 0f, 0.25f);
            Transform rt = v.ReferenceTransform;
            Vector3d airVel = v.srf_velocity;
            double airSpd = airVel.magnitude;

            float aoaDeg = 0f;
            float sideslipDeg = 0f;
            if (rt != null && airSpd > 5.0)
            {
                Vector3 airDir = (Vector3)(airVel / airSpd);
                aoaDeg = Mathf.Abs(Mathf.Atan2(Vector3.Dot(airDir, rt.forward), Vector3.Dot(airDir, rt.up)) * Mathf.Rad2Deg);
                sideslipDeg = Mathf.Abs(Mathf.Asin(Mathf.Clamp(Vector3.Dot(airDir, rt.right), -1f, 1f)) * Mathf.Rad2Deg);
            }

            float noseErrDeg = 0f;
            float rollErrDeg = 0f;
            if (_hasLastCmdAtt && rt != null)
            {
                noseErrDeg = Vector3.Angle(rt.up, _lastCmdNose);
                Vector3 dCurProj = Vector3.ProjectOnPlane(-rt.forward, _lastCmdNose);
                Vector3 dDesProj = Vector3.ProjectOnPlane(_lastCmdDorsal, _lastCmdNose);
                if (dCurProj.sqrMagnitude > 1e-4f && dDesProj.sqrMagnitude > 1e-4f)
                    rollErrDeg = Vector3.Angle(dCurProj, dDesProj);
            }

            float maxCtrl = 0f;
            if (v.ctrlState != null)
            {
                maxCtrl = Mathf.Max(
                    Mathf.Abs(v.ctrlState.pitch),
                    Mathf.Max(Mathf.Abs(v.ctrlState.yaw), Mathf.Abs(v.ctrlState.roll)));
            }

            bool starshipNeedsRcs = _cfg.ReentryVehicleClass == 1 &&
                (_starshipCtrl.Phase == StarshipPhase.FlipManeuver ||
                 _starshipCtrl.Phase == StarshipPhase.PoweredLanding ||
                 (_starshipCtrl.Phase == StarshipPhase.SkydiverGlide &&
                  _starshipCtrl.LegAltMeters <= _starshipCtrl.FlipAltMeters + 900.0));

            bool bankMode = _cfg.ReentryMode == ReentryGuidMode.BankSTurn;
            var inp = new RcsSupervisorInput
            {
                Dt = dt,
                VehicleClass = _cfg.ReentryVehicleClass,
                RcsCurrentlyOn = v.ActionGroups[KSPActionGroup.RCS],
                HasAeroCtrlSurfaces = _hasAeroCtrlSurfaces,
                HasRcsModules = _hasRcsModules,
                InTaemPhase = _taemCtrl.Phase != TaemPhase.Inactive,
                StarshipNeedsRcs = starshipNeedsRcs,
                DynamicPressureKPa = v.dynamicPressurekPa,
                Mach = v.mach,
                AoADeg = aoaDeg,
                SideslipDeg = sideslipDeg,
                OmegaDegPerSec = v.angularVelocity.magnitude * Mathf.Rad2Deg,
                MaxControlDeflection = maxCtrl,
                HasCommandedAttitude = _hasLastCmdAtt,
                NoseErrorDeg = noseErrDeg,
                RollErrorDeg = rollErrDeg,
                LockRoll = _lastCmdLockRoll,
                BankReversing = bankMode && _bankCtrl.Phase == ReentryBankPhase.Reversing,
                BankErrorDeg = bankMode ? Mathf.Abs(_bankCtrl.CommandedBankDeg - _bankCtrl.CurrentVesselBankDeg) : 0f
            };

            RcsSupervisorAction action = _rcsSup.Evaluate(in inp, out string banner);
            if (action == RcsSupervisorAction.TurnOff)
            {
                v.ActionGroups.SetGroup(KSPActionGroup.RCS, false);
                if (!string.IsNullOrEmpty(banner) && Time.unscaledTime - _lastRcsStandbyBannerTime >= 3.0f)
                {
                    _lastRcsStandbyBannerTime = Time.unscaledTime;
                    ScreenMessages.PostScreenMessage(banner, 2.5f, ScreenMessageStyle.UPPER_CENTER);
                }
            }
            else if (action == RcsSupervisorAction.TurnOn)
            {
                v.ActionGroups.SetGroup(KSPActionGroup.RCS, true);
                if (!string.IsNullOrEmpty(banner))
                    ScreenMessages.PostScreenMessage(banner, 3.5f, ScreenMessageStyle.UPPER_CENTER);
            }
            else if (!string.IsNullOrEmpty(banner))
            {
                ScreenMessages.PostScreenMessage(banner, 3.5f, ScreenMessageStyle.UPPER_CENTER);
            }
        }

        private void EnsureAeroCtrlCached(Vessel v)
        {
            if (v == null || v.Parts == null) return;
            if (v.id == _aeroCtrlVesselId && v.Parts.Count == _aeroCtrlPartCount) return;

            _aeroCtrlVesselId = v.id;
            _aeroCtrlPartCount = v.Parts.Count;
            _hasAeroCtrlSurfaces = false;
            _hasRcsModules = false;

            var parts = v.Parts;
            for (int i = 0; i < parts.Count; i++)
            {
                Part p = parts[i];
                if (p == null || p.Modules == null) continue;
                var mods = p.Modules;
                for (int m = 0; m < mods.Count; m++)
                {
                    PartModule pm = mods[m];
                    if (pm == null) continue;

                    if (!_hasRcsModules && (pm is ModuleRCS || pm.GetType().Name.IndexOf("RCS", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        _hasRcsModules = true;
                    }

                    if (!_hasAeroCtrlSurfaces)
                    {
                        if (pm is ModuleControlSurface)
                        {
                            // Exclude pure airbrakes that ignore pitch/yaw/roll
                            var cs = (ModuleControlSurface)pm;
                            if (!(pm is ModuleAeroSurface) || !cs.ignorePitch || !cs.ignoreYaw)
                                _hasAeroCtrlSurfaces = true;
                        }
                        else
                        {
                            string tn = pm.GetType().Name;
                            if (tn.IndexOf("ControlSurface", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                tn.IndexOf("StarshipFlap", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                _hasAeroCtrlSurfaces = true;
                            }
                        }
                    }

                    if (_hasAeroCtrlSurfaces && _hasRcsModules)
                        return;
                }
            }
        }

        private void RefreshTrjButtonVisual()
        {
            if (_trjBg == null || !_trjBg.gameObject.activeSelf) return;
            bool open = _reentryPopup != null && _reentryPopup.IsOpen;
            bool disp = _trj != null && _trj.DisplayTrajectories;
            bool hasTgt = _trj != null && _trj.HasTarget && _trj.HasImpact;

            Color icoCol;
            if (open)
            {
                VectorResources.SetButtonStyle(_trjBg, _trjLbl, VectorResources.AccentFill, VectorResources.Accent, VectorResources.Accent);
                icoCol = VectorResources.Accent;
            }
            else if (_trjGuidActive)
            {
                VectorResources.SetButtonStyle(_trjBg, _trjLbl, VectorResources.OkFill, VectorResources.Ok, VectorResources.Ok);
                icoCol = VectorResources.Ok;
            }
            else if (hasTgt)
            {
                VectorResources.SetButtonStyle(_trjBg, _trjLbl, VectorResources.AmberFill, VectorResources.Amber, VectorResources.Amber);
                icoCol = VectorResources.Amber;
            }
            else if (disp)
            {
                VectorResources.SetButtonStyle(_trjBg, _trjLbl, VectorResources.OkFill, VectorResources.Ok, VectorResources.Ok);
                icoCol = VectorResources.Ok;
            }
            else
            {
                VectorResources.SetButtonStyle(_trjBg, _trjLbl, VectorResources.Surface1, VectorResources.Line, VectorResources.Fg2);
                icoCol = VectorResources.Fg2;
            }
            if (_trjIcon.GlyphColor != icoCol)
            {
                _trjIcon.GlyphColor = icoCol;
                _trjIcon.SetVerticesDirty();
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
            if (_trjGuidActive)
            {
                DisengageTrjGuidance(true);
                return;
            }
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
                _mj.ApplyGuidance(v, _activeCmd, FlightGlobals.speedDisplayMode, _appHdg, _appPit, _appRol, _lockRoll, true, _cfg.UseStockSasForGuidance);
                if (UseStockSasBackend && _activeCmd != GuidanceCommand.SurfaceAtt && v?.Autopilot != null)
                {
                    _guidOn = v.ActionGroups[KSPActionGroup.SAS];
                    if (_guidOn) _activeCmd = MechJebBridge.MapFromStockSasMode(v.Autopilot.Mode);
                }
            }
            RefreshGuidanceStyles();
        }

        private void OnGuidanceClick(GuidanceCommand cmd)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (_asc != null && _asc.IsEngaged) _asc.Disengage();
            if (_trjGuidActive) DisengageTrjGuidance(false);

            if (cmd == GuidanceCommand.SurfaceAtt)
            {
                _guidOn = true;
                _activeCmd = cmd;
                Frame.SetWingOpen(true);
                _pilotOverrodeDamping = false;
                float omegaDeg = v != null ? v.angularVelocity.magnitude * Mathf.Rad2Deg : 0f;
                if (omegaDeg >= 6.0f)
                {
                    _isDamping = true;
                    _calmTimer = 0f;
                    _dampElapsed = 0f;
                    // SmartASS damping before SmartASS Surface capture (ATT always uses SmartASS)
                    _mj.ApplyGuidance(v, GuidanceCommand.Hold, FlightGlobals.speedDisplayMode, preferStockSas: false);
                }
                else
                {
                    _isDamping = false;
                    _dampLbl.text = string.Empty;
                    _attHdg = _appHdg = Math.Round(_curHdg, 1);
                    _attPit = _appPit = Math.Round(_curPit, 1);
                    _attRol = _appRol = Math.Round(_curRol, 1);
                    SyncAttVisuals();
                    _mj.ApplyGuidance(v, GuidanceCommand.SurfaceAtt, FlightGlobals.speedDisplayMode, _appHdg, _appPit, _appRol, _lockRoll, true, preferStockSas: false);
                }
            }
            else
            {
                // When KSP Stock SAS mode is enabled, ignore clicks on modes unavailable to this vessel/pilot
                if (UseStockSasBackend && cmd != GuidanceCommand.Hold && v?.Autopilot != null)
                {
                    if (!v.Autopilot.CanSetMode(MechJebBridge.MapStockSasMode(cmd)))
                        return;
                }

                _guidOn = true;
                _activeCmd = cmd;
                _isDamping = false;
                _dampLbl.text = string.Empty;
                Frame.SetWingOpen(false);
                _mj.ApplyGuidance(v, cmd, FlightGlobals.speedDisplayMode, preferStockSas: _cfg.UseStockSasForGuidance);

                if (UseStockSasBackend && v?.Autopilot != null)
                {
                    _guidOn = v.ActionGroups[KSPActionGroup.SAS];
                    if (_guidOn) _activeCmd = MechJebBridge.MapFromStockSasMode(v.Autopilot.Mode);
                }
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
            bool stockMode = UseStockSasBackend;
            bool isAttSmartAss = _guidOn && _activeCmd == GuidanceCommand.SurfaceAtt;

            if (!_guidOn)
            {
                _guidLbl.text = "OFF";
                VectorResources.SetButtonStyle(_guidBg, _guidLbl, VectorResources.WellBg, VectorResources.Line, VectorResources.FgMuted);
            }
            else if (isAttSmartAss && stockMode)
            {
                _guidLbl.text = "ATT";
                VectorResources.SetButtonStyle(_guidBg, _guidLbl, VectorResources.AmberFill, VectorResources.Amber, VectorResources.Amber);
            }
            else
            {
                _guidLbl.text = stockMode ? "SAS" : "GUID";
                VectorResources.SetButtonStyle(_guidBg, _guidLbl, VectorResources.AccentFill, VectorResources.Accent, VectorResources.Accent);
            }

            for (int i = 0; i < _gCmds.Length; i++)
            {
                bool active = _guidOn && _activeCmd == _gCmds[i];
                bool available = !stockMode || _lastAvailMask < 0 || (_lastAvailMask & (1 << i)) != 0;

                Color acc = VectorResources.Accent;
                if (_gCmds[i] == GuidanceCommand.Prograde || _gCmds[i] == GuidanceCommand.Retrograde) acc = VectorResources.Ok;
                else if (_gCmds[i] == GuidanceCommand.Normal || _gCmds[i] == GuidanceCommand.AntiNormal) acc = VectorResources.Normal;
                else if (_gCmds[i] == GuidanceCommand.RadialOut || _gCmds[i] == GuidanceCommand.RadialIn) acc = VectorResources.Radial;
                else if (_gCmds[i] == GuidanceCommand.Target || _gCmds[i] == GuidanceCommand.AntiTarget) acc = VectorResources.TargetPink;
                else if (_gCmds[i] == GuidanceCommand.Node || _gCmds[i] == GuidanceCommand.SurfaceAtt) acc = VectorResources.Amber;

                if (active)
                {
                    VectorResources.SetIconButtonStyle(_gBgs[i], _gLbls[i], new Color(acc.r, acc.g, acc.b, 0.16f), acc, acc);
                }
                else if (!available)
                {
                    VectorResources.SetIconButtonStyle(_gBgs[i], _gLbls[i], VectorResources.WellBg, VectorResources.LineSoft,
                        new Color(VectorResources.FgDim.r, VectorResources.FgDim.g, VectorResources.FgDim.b, 0.45f));
                }
                else
                {
                    VectorResources.SetIconButtonStyle(_gBgs[i], _gLbls[i], VectorResources.Surface1, VectorResources.Line, VectorResources.Fg2);
                }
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
                float trackSpan = Mathf.Max(20f, Owner._abortTrackBg.rectTransform.rect.width - Owner._abortThumb.sizeDelta.x - 2f);
                float maxPx = trackSpan * Owner.Frame.Scale;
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
