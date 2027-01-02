using System;
using System.Globalization;
using TMPro;
using UnityEngine;
using VectorHUD.Core;
using VectorHUD.Integrations;
using VectorHUD.Rendering;
using VectorHUD.Windowing;

namespace VectorHUD.Widgets
{
    /// <summary>
    /// Top-Left Corner (Lower, docked 6px below TIME & MISSION): CONTEXTUAL FLIGHT DIRECTOR (280 px width).
    /// Completely invisible (0 px dead space!) in stable Orbit/Cruise. Automatically adapts to flight phase:
    /// 1. ASCENT (Prelaunch / Ascent): Compact 280x32 strip (Target Alt/Inc/Phase | ENGAGE | Gear -> FMC:LAUNCH | Expand v)
    ///    + Downward 280x70 Quick-Setup Drawer (direct Alt/Inc, CLSC|PVG, Autostage, FMRS Arm).
    /// 2. ENTRY (Reentry / EDL with impact trajectory): Compact 280x54 strip (IMP/G/Err + GUID/FLIP/PLANE/TRAJ + Gear + Expand v)
    ///    + Downward 280x200 Live Entry Monitor (Energy Corridor Chart + Dual Bank/ILS Gauge + 2-line Telemetry + FAR Flaps/Spoiler).
    /// 3. SURFACE (Landed / Splashed & stopped): Compact 280x32 strip (LANDED · BODY | RECOVER/TRACKING | KSC | Dismiss).
    /// </summary>
    public sealed class FlightDirectorPanel
    {
        public WidgetFrame Frame { get; }

        private enum DirectorMode { Hidden = 0, Ascent = 1, Entry = 2, Surface = 3 }

        private readonly VectorHudSettings _cfg;
        private readonly MechJebAscentBridge _asc;
        private readonly FmrsBridge _fmrs;
        private readonly TrajectoriesBridge _trj;
        private readonly FarBridge _far;
        private readonly KerBridge _ker;
        private readonly NavControlWidget _nav;
        private readonly PlaneModeController _planeMode;
        private readonly Action _onOpenLaunchFmc;
        private readonly Action _onOpenReentryFmc;
        private readonly ZeroAllocFormatter _fmt = new ZeroAllocFormatter(96);

        private bool _profileVisible = true;
        private DirectorMode _mode = DirectorMode.Hidden;
        private float _nextPoll;

        // Mode Panes inside Core
        private GameObject _ascCoreGo, _entCoreGo, _surfCoreGo;
        private GameObject _ascDrawerGo, _entDrawerGo;

        // ---- ASCENT CORE (280x32) & QUICK DRAWER (280x70) ----
        private VectorRectGraphic _ascDot, _ascEngBg, _ascExpBg;
        private TextMeshProUGUI _ascSummaryLbl, _ascEngLbl;
        private TMP_InputField _ascAltInp, _ascIncInp;
        private VectorRectGraphic _ascClscBg, _ascPvgBg, _ascAutoStgBg, _ascFmrsBg;
        private TextMeshProUGUI _ascClscLbl, _ascPvgLbl, _ascAutoStgLbl, _ascFmrsLbl;

        // ---- ENTRY CORE (280x54) & LIVE ENTRY MONITOR DRAWER (280x200) ----
        private VectorRectGraphic _entDot, _entExpBg, _entGuidBg, _entFlipBg, _entPlaneBg, _entTrajBg;
        private TextMeshProUGUI _entImpLbl, _entGLbl, _entErrLbl, _entGuidLbl, _entFlipLbl, _entPlaneLbl, _entTrajLbl;
        private VectorRectGraphic _monPhaseBg, _monNextBg, _monFptBg, _monFlapDnBg, _monFlapUpBg, _monSplBg;
        private TextMeshProUGUI _monPhaseLbl, _monNextLbl, _monGaugeTop, _monGaugeBot, _monBankLbl, _monCorrLbl;
        private TextMeshProUGUI _monLine1, _monLine2, _monFptLbl, _monFlapDnLbl, _monFlapUpLbl, _monSplLbl;
        private VectorEnergyCorridorGraphic _corridorChart;
        private VectorBankCorridorGraphic _bankGauge;

        // ---- SURFACE RECOVERY CORE (280x32) ----
        private VectorRectGraphic _surfDot, _surfPrimBg, _surfKscBg;
        private TextMeshProUGUI _surfStatusLbl, _surfPrimLbl, _surfKscLbl;
        private Guid _surfVesselId;
        private bool _surfDismissed;
        private bool _surfCanRecover;
        private float _recoverConfirmUntil;
        private bool _lastSurfRecoverMode, _lastSurfConfirming, _surfVisualInit;

        public bool IsEntryMonitorOpen => _mode == DirectorMode.Entry && Frame.gameObject.activeInHierarchy && Frame.IsWingOpen;

        public FlightDirectorPanel(
            Transform canvasRoot,
            VectorHudSettings cfg,
            MechJebAscentBridge asc,
            FmrsBridge fmrs,
            TrajectoriesBridge trj,
            FarBridge far,
            KerBridge ker,
            NavControlWidget nav,
            PlaneModeController planeMode,
            Action onOpenLaunchFmc,
            Action onOpenReentryFmc)
        {
            _cfg = cfg;
            _asc = asc;
            _fmrs = fmrs;
            _trj = trj;
            _far = far;
            _ker = ker;
            _nav = nav;
            _planeMode = planeMode;
            _onOpenLaunchFmc = onOpenLaunchFmc;
            _onOpenReentryFmc = onOpenReentryFmc;

            Frame = WidgetFrame.Create(
                "director", canvasRoot,
                CornerAnchor.TopLeft,
                VectorResources.TopLeftW, 32f,
                WingExpandDir.Down, 0f, 200f, wingAlignEnd: false);

            BuildAscentUi();
            BuildEntryUi();
            BuildSurfaceUi();

            Frame.SetVisible(false);
        }

        public void SyncProfileVisibility(bool visible)
        {
            _profileVisible = visible;
            if (!visible)
            {
                _mode = DirectorMode.Hidden;
                Frame.SetWingOpen(false);
                Frame.SetVisible(false);
            }
            else
            {
                _nextPoll = 0f;
            }
        }

        // ==================== UI Builders ====================

        private void BuildAscentUi()
        {
            Transform root = Frame.ContentRect;
            _ascCoreGo = VectorResources.CreateUIObject("AscentCore", root);
            VectorResources.Stretch(_ascCoreGo.GetComponent<RectTransform>());
            Transform p = _ascCoreGo.transform;

            _ascDot = VectorResources.CreatePanel("ADot", p, VectorResources.Accent, Color.clear, 0f);
            VectorResources.SetTopLeft(_ascDot.rectTransform, 8f, 13f, 6f, 6f);

            _ascSummaryLbl = VectorResources.CreateText("ASum", p, "ASCENT · 85 km", 8.2f, VectorResources.Fg, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_ascSummaryLbl.rectTransform, 18f, 6f, 146f, 20f);

            VectorResources.CreateButton("AEng", p, "ENGAGE", 7.6f, () =>
            {
                _asc?.ToggleEngage(FlightGlobals.ActiveVessel);
                _nextPoll = 0f;
            }, out _ascEngBg, out _ascEngLbl);
            VectorResources.SetButtonStyle(_ascEngBg, _ascEngLbl, VectorResources.OkFill, Color.clear, VectorResources.Ok);
            VectorResources.SetTopLeft(_ascEngBg.rectTransform, 168f, 7f, 62f, 18f);

            VectorResources.CreateIconButton("AGear", p, VectorGlyphType.Gear, () => _onOpenLaunchFmc?.Invoke(), out var gearBg);
            VectorResources.SetIconButtonStyle(gearBg, null, Color.clear, Color.clear, VectorResources.FgMuted);
            VectorResources.SetTopLeft(gearBg.rectTransform, 234f, 7f, 18f, 18f);

            VectorResources.CreateExpandButton("AExp", p, VectorGlyphType.ChevronDown, ToggleDrawer, out _ascExpBg);
            VectorResources.SetTopLeft(_ascExpBg.rectTransform, 255f, 7f, 18f, 18f);

            // Downward Quick-Setup Drawer (280x68)
            _ascDrawerGo = VectorResources.CreateUIObject("AscentDrawer", Frame.WingRect);
            VectorResources.Stretch(_ascDrawerGo.GetComponent<RectTransform>());
            Transform d = _ascDrawerGo.transform;

            var altK = VectorResources.CreateText("AAK", d, "ALT km", 7.4f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(altK.rectTransform, 8f, 6f, 40f, 18f);
            _ascAltInp = VectorResources.CreateInputField("AAI", d, "85", "km", 8.4f, TMP_InputField.ContentType.DecimalNumber, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_ascAltInp.GetComponent<RectTransform>(), 50f, 6f, 56f, 18f);
            _ascAltInp.onEndEdit.AddListener(s =>
            {
                if (_asc != null && !string.IsNullOrWhiteSpace(s))
                    _asc.SetSettingText("DesiredOrbitAltitude", s.Replace(',', '.').Trim());
            });

            var incK = VectorResources.CreateText("AIK", d, "INC °", 7.4f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(incK.rectTransform, 114f, 6f, 34f, 18f);
            _ascIncInp = VectorResources.CreateInputField("AII", d, "0", "deg", 8.4f, TMP_InputField.ContentType.DecimalNumber, TextAlignmentOptions.Right);
            VectorResources.SetTopLeft(_ascIncInp.GetComponent<RectTransform>(), 150f, 6f, 48f, 18f);
            _ascIncInp.onEndEdit.AddListener(s =>
            {
                if (_asc != null && double.TryParse(s.Replace(',', '.').Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double deg))
                    _asc.SetSettingDouble("DesiredInclination", Math.Max(-180.0, Math.Min(180.0, deg)));
            });

            VectorResources.CreateButton("AClsc", d, "CLSC", 7.2f, () => { if (_asc != null) _asc.IsPvg = false; _nextPoll = 0f; }, out _ascClscBg, out _ascClscLbl);
            VectorResources.SetTopLeft(_ascClscBg.rectTransform, 204f, 6f, 34f, 18f);

            VectorResources.CreateButton("APvg", d, "PVG", 7.2f, () => { if (_asc != null) _asc.IsPvg = true; _nextPoll = 0f; }, out _ascPvgBg, out _ascPvgLbl);
            VectorResources.SetTopLeft(_ascPvgBg.rectTransform, 239f, 6f, 33f, 18f);

            // Row 2: AUTOSTG + FMRS ARM + FULL FMC
            VectorResources.CreateButton("AAutoStg", d, "AUTOSTAGE", 7.4f, () => { if (_asc != null) _asc.Autostage = !_asc.Autostage; _nextPoll = 0f; }, out _ascAutoStgBg, out _ascAutoStgLbl);
            VectorResources.SetTopLeft(_ascAutoStgBg.rectTransform, 8f, 32f, 84f, 20f);

            VectorResources.CreateButton("AFmrs", d, "FMRS ARM", 7.4f, () => { if (_fmrs != null) _fmrs.IsArmed = !_fmrs.IsArmed; _nextPoll = 0f; }, out _ascFmrsBg, out _ascFmrsLbl);
            VectorResources.SetTopLeft(_ascFmrsBg.rectTransform, 96f, 32f, 82f, 20f);
            if (_fmrs == null || !_fmrs.IsInstalled) _ascFmrsBg.gameObject.SetActive(false);

            VectorResources.CreateButton("AFull", d, "FULL SETUP", 7.4f, () => _onOpenLaunchFmc?.Invoke(), out var fBg, out var fLbl);
            VectorResources.SetButtonStyle(fBg, fLbl, VectorResources.AccentFill, Color.clear, VectorResources.Accent);
            VectorResources.SetTopLeft(fBg.rectTransform, 184f, 32f, 88f, 20f);

            _ascCoreGo.SetActive(false);
            _ascDrawerGo.SetActive(false);
        }

        private void BuildEntryUi()
        {
            Transform root = Frame.ContentRect;
            _entCoreGo = VectorResources.CreateUIObject("EntryCore", root);
            VectorResources.Stretch(_entCoreGo.GetComponent<RectTransform>());
            Transform p = _entCoreGo.transform;

            // Row 1 (y = 5..23): Dot + IMP + Peak G + Target Err / AoA + Gear -> FMC:REENTRY + Expand v
            _entDot = VectorResources.CreatePanel("EDot", p, VectorResources.Amber, Color.clear, 0f);
            VectorResources.SetTopLeft(_entDot.rectTransform, 8f, 11f, 6f, 6f);

            _entImpLbl = VectorResources.CreateText("EImp", p, "IMP --", 8.2f, VectorResources.Fg, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(_entImpLbl.rectTransform, 18f, 5f, 70f, 18f);

            _entGLbl = VectorResources.CreateText("EG", p, "0.0G", 8.2f, VectorResources.Amber, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(_entGLbl.rectTransform, 90f, 5f, 40f, 18f);

            _entErrLbl = VectorResources.CreateText("EErr", p, "", 8.0f, VectorResources.Ok, TextAlignmentOptions.MidlineRight, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_entErrLbl.rectTransform, 130f, 5f, 98f, 18f);

            VectorResources.CreateIconButton("EGear", p, VectorGlyphType.Gear, () => _onOpenReentryFmc?.Invoke(), out var gearBg);
            VectorResources.SetIconButtonStyle(gearBg, null, Color.clear, Color.clear, VectorResources.FgMuted);
            VectorResources.SetTopLeft(gearBg.rectTransform, 234f, 5f, 18f, 18f);

            VectorResources.CreateExpandButton("EExp", p, VectorGlyphType.ChevronDown, ToggleDrawer, out _entExpBg);
            VectorResources.SetTopLeft(_entExpBg.rectTransform, 255f, 5f, 18f, 18f);

            // Row 2 (y = 28..48): Real-time flight controls: GUID | FLIP | PLANE | TRAJ
            VectorResources.CreateButton("EGuid", p, "GUID", 7.6f, () => { _nav?.ToggleTrjGuidance(); _nextPoll = 0f; }, out _entGuidBg, out _entGuidLbl);
            VectorResources.SetTopLeft(_entGuidBg.rectTransform, 8f, 28f, 64f, 20f);

            VectorResources.CreateButton("EFlip", p, "FLIP", 7.6f, () => { _nav?.RequestManualRollFlip(); _nextPoll = 0f; }, out _entFlipBg, out _entFlipLbl);
            VectorResources.SetTopLeft(_entFlipBg.rectTransform, 76f, 28f, 60f, 20f);

            VectorResources.CreateButton("EPlane", p, "PLANE", 7.6f, () => { _planeMode?.Toggle(true); _nextPoll = 0f; }, out _entPlaneBg, out _entPlaneLbl);
            VectorResources.SetTopLeft(_entPlaneBg.rectTransform, 140f, 28f, 64f, 20f);

            VectorResources.CreateButton("ETraj", p, "TRAJ", 7.6f, () =>
            {
                if (_trj != null) _trj.DisplayInFlight = !_trj.DisplayInFlight;
                _nextPoll = 0f;
            }, out _entTrajBg, out _entTrajLbl);
            VectorResources.SetTopLeft(_entTrajBg.rectTransform, 208f, 28f, 64f, 20f);

            // Downward Live Entry Monitor Drawer (280x200 — pure real-time flight monitor, ZERO tuning clutter!)
            _entDrawerGo = VectorResources.CreateUIObject("EntryMonitorDrawer", Frame.WingRect);
            VectorResources.Stretch(_entDrawerGo.GetComponent<RectTransform>());
            Transform d = _entDrawerGo.transform;

            // Monitor Row 1 (y = 4..20): Live Phase Pill + Next Flip / Airbrake / Thr Pill
            _monPhaseBg = VectorResources.CreatePanel("MPhase", d, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(_monPhaseBg.rectTransform, 8f, 4f, 152f, 17f);
            _monPhaseLbl = VectorResources.CreateText("MPL", _monPhaseBg.transform, "FNPEG RDY", 7.5f, VectorResources.Fg2, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.Stretch(_monPhaseLbl.rectTransform);

            _monNextBg = VectorResources.CreatePanel("MNext", d, VectorResources.WellBg, Color.clear, 0f);
            VectorResources.SetTopLeft(_monNextBg.rectTransform, 164f, 4f, 108f, 17f);
            _monNextLbl = VectorResources.CreateText("MNL", _monNextBg.transform, "NO FLIP", 7.5f, VectorResources.FgMuted, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.Stretch(_monNextLbl.rectTransform);

            // Energy Corridor Chart (y = 24..100, 264x76)
            var corrGo = VectorResources.CreateUIObject("LiveCorridor", d);
            _corridorChart = corrGo.AddComponent<VectorEnergyCorridorGraphic>();
            _corridorChart.raycastTarget = false;
            VectorResources.SetTopLeft(_corridorChart.rectTransform, 8f, 24f, 264f, 76f);

            // Dual-Lane Bank/Azimuth or ILS LOC/GS Gauge (y = 104..144, 264x40)
            var bgGo = VectorResources.CreateUIObject("LiveBankGauge", d);
            _bankGauge = bgGo.AddComponent<VectorBankCorridorGraphic>();
            _bankGauge.raycastTarget = false;
            VectorResources.SetTopLeft(_bankGauge.rectTransform, 8f, 104f, 264f, 40f);

            _monGaugeTop = VectorResources.CreateText("MGT", bgGo.transform, "BANK", 6.8f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(_monGaugeTop.rectTransform, 5f, 1f, 42f, 11f);
            _monBankLbl = VectorResources.CreateText("MGB", bgGo.transform, "0° / 0°", 7.2f, VectorResources.Fg, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(_monBankLbl.rectTransform, 150f, 1f, 109f, 11f);

            _monGaugeBot = VectorResources.CreateText("MG2", bgGo.transform, "AZM", 6.8f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(_monGaugeBot.rectTransform, 5f, 21f, 42f, 11f);
            _monCorrLbl = VectorResources.CreateText("MGC", bgGo.transform, "0.0°", 7.2f, VectorResources.Ok, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(_monCorrLbl.rectTransform, 150f, 21f, 109f, 11f);

            // 2-Line Live Telemetry (y = 147..173)
            _monLine1 = VectorResources.CreateText("ML1", d, "AoA --", 7.6f, VectorResources.Fg2, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_monLine1.rectTransform, 8f, 146f, 264f, 14f);

            _monLine2 = VectorResources.CreateText("ML2", d, "", 7.6f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_monLine2.rectTransform, 8f, 160f, 264f, 14f);

            // Bottom Quick Row (y = 176..194): FPT + FAR Flaps/Spoilers
            VectorResources.CreateButton("MFpt", d, "FOOTPRINT", 7.2f, () =>
            {
                _cfg.ReentryShowFootprint = !_cfg.ReentryShowFootprint;
                _cfg.SaveAll();
                _nav?.SyncBankConfigToSolver();
                _nextPoll = 0f;
            }, out _monFptBg, out _monFptLbl);
            VectorResources.SetTopLeft(_monFptBg.rectTransform, 8f, 176f, 76f, 18f);

            VectorResources.CreateButton("MFlapDn", d, "FLAP -", 7.2f, () => _far?.DecreaseFlaps(FlightGlobals.ActiveVessel), out _monFlapDnBg, out _monFlapDnLbl);
            VectorResources.SetTopLeft(_monFlapDnBg.rectTransform, 88f, 176f, 56f, 18f);

            VectorResources.CreateButton("MFlapUp", d, "FLAP +", 7.2f, () => _far?.IncreaseFlaps(FlightGlobals.ActiveVessel), out _monFlapUpBg, out _monFlapUpLbl);
            VectorResources.SetTopLeft(_monFlapUpBg.rectTransform, 148f, 176f, 56f, 18f);

            VectorResources.CreateButton("MSpl", d, "SPLR", 7.2f, () => _far?.ToggleSpoilers(FlightGlobals.ActiveVessel), out _monSplBg, out _monSplLbl);
            VectorResources.SetTopLeft(_monSplBg.rectTransform, 208f, 176f, 64f, 18f);

            bool hasFar = _far != null && _far.IsInstalled;
            _monFlapDnBg.gameObject.SetActive(hasFar);
            _monFlapUpBg.gameObject.SetActive(hasFar);
            _monSplBg.gameObject.SetActive(hasFar);

            _entCoreGo.SetActive(false);
            _entDrawerGo.SetActive(false);
        }

        private void BuildSurfaceUi()
        {
            Transform root = Frame.ContentRect;
            _surfCoreGo = VectorResources.CreateUIObject("SurfaceCore", root);
            VectorResources.Stretch(_surfCoreGo.GetComponent<RectTransform>());
            Transform p = _surfCoreGo.transform;

            _surfDot = VectorResources.CreatePanel("SDot", p, VectorResources.Ok, Color.clear, 0f);
            VectorResources.SetTopLeft(_surfDot.rectTransform, 8f, 13f, 6f, 6f);

            _surfStatusLbl = VectorResources.CreateText("SStat", p, "LANDED", 8.0f, VectorResources.Fg, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_surfStatusLbl.rectTransform, 18f, 6f, 108f, 20f);

            VectorResources.CreateButton("SPrim", p, "RECOVER", 7.4f, OnSurfacePrimaryClick, out _surfPrimBg, out _surfPrimLbl);
            VectorResources.SetTopLeft(_surfPrimBg.rectTransform, 128f, 7f, 68f, 18f);

            VectorResources.CreateButton("SKsc", p, "KSC", 7.4f, AltimetryWidget.TryReturnToSpaceCenter, out _surfKscBg, out _surfKscLbl);
            VectorResources.SetButtonStyle(_surfKscBg, _surfKscLbl, VectorResources.AccentFill, Color.clear, VectorResources.Accent);
            VectorResources.SetTopLeft(_surfKscBg.rectTransform, 200f, 7f, 48f, 18f);

            VectorResources.CreateButton("SClose", p, "×", 10.5f, () =>
            {
                _surfDismissed = true;
                _recoverConfirmUntil = 0f;
                SwitchMode(DirectorMode.Hidden);
            }, out var cBg, out var cLbl);
            VectorResources.SetButtonStyle(cBg, cLbl, Color.clear, Color.clear, VectorResources.FgMuted);
            VectorResources.SetTopLeft(cBg.rectTransform, 253f, 7f, 18f, 18f);

            _surfCoreGo.SetActive(false);
        }

        private void ToggleDrawer()
        {
            if (_mode != DirectorMode.Ascent && _mode != DirectorMode.Entry) return;
            Frame.SetWingOpen(!Frame.IsWingOpen);
            UpdateExpandVisuals();
            _nextPoll = 0f;
        }

        private void UpdateExpandVisuals()
        {
            bool open = Frame.IsWingOpen;
            VectorResources.SetExpandStyle(_ascExpBg, _mode == DirectorMode.Ascent && open, VectorGlyphType.ChevronDown, VectorGlyphType.ChevronUp);
            VectorResources.SetExpandStyle(_entExpBg, _mode == DirectorMode.Entry && open, VectorGlyphType.ChevronDown, VectorGlyphType.ChevronUp);
        }

        private void SwitchMode(DirectorMode next)
        {
            if (_mode == next) return;
            _mode = next;

            _ascCoreGo.SetActive(next == DirectorMode.Ascent);
            _entCoreGo.SetActive(next == DirectorMode.Entry);
            _surfCoreGo.SetActive(next == DirectorMode.Surface);
            _ascDrawerGo.SetActive(next == DirectorMode.Ascent);
            _entDrawerGo.SetActive(next == DirectorMode.Entry);

            if (next == DirectorMode.Hidden)
            {
                Frame.SetWingOpen(false);
                Frame.SetVisible(false);
                return;
            }

            if (next == DirectorMode.Ascent)
            {
                Frame.SetCoreSize(VectorResources.TopLeftW, 32f);
                Frame.ConfigureWing(WingExpandDir.Down, 0f, 60f, alignEnd: false);
            }
            else if (next == DirectorMode.Entry)
            {
                Frame.SetCoreSize(VectorResources.TopLeftW, 54f);
                Frame.ConfigureWing(WingExpandDir.Down, 0f, 200f, alignEnd: false);
            }
            else // Surface
            {
                Frame.SetWingOpen(false);
                Frame.SetCoreSize(VectorResources.TopLeftW, 32f);
            }

            Frame.SetVisible(true);
            UpdateExpandVisuals();
        }

        // ==================== Per-Frame Update (10 Hz, 0 B GC) ====================

        public void UpdateFrame(Vessel v)
        {
            if (!_profileVisible || v == null)
            {
                if (_mode != DirectorMode.Hidden) SwitchMode(DirectorMode.Hidden);
                return;
            }
            if (Time.unscaledTime < _nextPoll) return;
            _nextPoll = Time.unscaledTime + 0.10f; // 10 Hz

            if (v.id != _surfVesselId)
            {
                _surfVesselId = v.id;
                _surfDismissed = false;
                _recoverConfirmUntil = 0f;
            }
            if (!v.LandedOrSplashed)
            {
                _surfDismissed = false;
                _recoverConfirmUntil = 0f;
            }

            DirectorMode want = EvaluateMode(v);
            if (want != _mode) SwitchMode(want);

            if (_mode == DirectorMode.Ascent) UpdateAscent(v);
            else if (_mode == DirectorMode.Entry) UpdateEntry(v);
            else if (_mode == DirectorMode.Surface) UpdateSurface(v);
        }

        private DirectorMode EvaluateMode(Vessel v)
        {
            // 1. Active Ascent Guidance or Prelaunch pad with MechJeb installed
            bool hasAsc = _asc != null && _asc.IsAvailable;
            if (hasAsc && (_asc.IsEngaged || _asc.IsTimedLaunch || v.situation == Vessel.Situations.PRELAUNCH))
                return DirectorMode.Ascent;

            // 2. Active Reentry / Atmospheric Entry / Impact Trajectory (not landed/EVA)
            Orbit obt = v.orbit;
            bool inAtmo = v.mainBody != null && v.mainBody.atmosphere && v.altitude < v.mainBody.atmosphereDepth;
            bool subAtmoPe = obt != null && v.mainBody != null &&
                             (v.mainBody.atmosphere ? obt.PeA < v.mainBody.atmosphereDepth : obt.PeA < 0.0);
            bool hasEntry = !v.LandedOrSplashed && !v.isEVA && _trj != null && _trj.IsInstalled &&
                            ((_nav != null && (_nav.IsTrjGuidActive || _nav.IsTrjGuidArmed)) ||
                             (_trj.HasImpact && (inAtmo || subAtmoPe || _trj.HasTarget)));
            if (hasEntry)
                return DirectorMode.Entry;

            // 3. Landed / Splashed post-flight recovery strip
            bool landedPost = (v.situation == Vessel.Situations.LANDED || v.situation == Vessel.Situations.SPLASHED) &&
                              !_surfDismissed && !FlightDriver.Pause && v.srfSpeed < 0.5 &&
                              HighLogic.CurrentGame != null && HighLogic.CurrentGame.Parameters.Flight.CanLeaveToSpaceCenter;
            if (landedPost)
                return DirectorMode.Surface;

            // 4. Orbit / Cruise -> 0 px clean HUD!
            return DirectorMode.Hidden;
        }

        private void UpdateAscent(Vessel v)
        {
            if (_asc == null) return;
            bool engaged = _asc.IsEngaged;
            bool timed = _asc.IsTimedLaunch;

            Color dotCol = timed ? VectorResources.Amber : (engaged ? VectorResources.Ok : VectorResources.Accent);
            if (_ascDot.FillColor != dotCol) { _ascDot.FillColor = dotCol; _ascDot.SetVerticesDirty(); }

            if (engaged)
            {
                string st = _asc.Status;
                _ascSummaryLbl.text = string.IsNullOrEmpty(st) ? "ASCENT ACTIVE" : st.ToUpperInvariant();
                _ascSummaryLbl.color = VectorResources.Ok;
                _ascEngLbl.text = "STOP";
                VectorResources.SetButtonStyle(_ascEngBg, _ascEngLbl, VectorResources.DangerFill, Color.clear, VectorResources.Danger);
            }
            else if (timed)
            {
                _fmt.Clear(); _fmt.Append("T-"); _fmt.AppendDurationCompact(Math.Max(0.0, _asc.TMinus)); _fmt.Append(" · LAUNCH");
                _fmt.Commit(_ascSummaryLbl);
                _ascSummaryLbl.color = VectorResources.Amber;
                _ascEngLbl.text = "ABORT";
                VectorResources.SetButtonStyle(_ascEngBg, _ascEngLbl, VectorResources.DangerFill, Color.clear, VectorResources.Danger);
            }
            else
            {
                double altKm = _asc.GetSettingDouble("DesiredOrbitAltitude") * 0.001;
                double incDeg = _asc.GetSettingDouble("DesiredInclination");
                _fmt.Clear();
                _fmt.AppendFixed(altKm, 0);
                _fmt.Append(" km · ");
                _fmt.AppendFixed(incDeg, 1);
                _fmt.Append(_asc.IsPvg ? "° · PVG" : "° · CLSC");
                _fmt.Commit(_ascSummaryLbl);
                _ascSummaryLbl.color = VectorResources.Fg;
                _ascEngLbl.text = "ENGAGE";
                VectorResources.SetButtonStyle(_ascEngBg, _ascEngLbl, VectorResources.OkFill, Color.clear, VectorResources.Ok);
            }

            if (Frame.IsWingOpen)
            {
                if (!_ascAltInp.isFocused)
                    VectorResources.SetInputTextQuiet(_ascAltInp, _asc.GetSettingText("DesiredOrbitAltitude"));
                if (!_ascIncInp.isFocused)
                    VectorResources.SetInputTextQuiet(_ascIncInp, _asc.GetSettingDouble("DesiredInclination").ToString("0.#", CultureInfo.InvariantCulture));

                bool isPvg = _asc.IsPvg;
                VectorResources.SetSegmentedStyle(_ascClscBg, _ascClscLbl, !isPvg);
                VectorResources.SetSegmentedStyle(_ascPvgBg, _ascPvgLbl, isPvg, VectorResources.AccentFill, VectorResources.Accent);

                bool autoStg = _asc.Autostage;
                VectorResources.SetButtonStyle(_ascAutoStgBg, _ascAutoStgLbl,
                    autoStg ? VectorResources.OkFill : VectorResources.Surface1, Color.clear, autoStg ? VectorResources.Ok : VectorResources.FgMuted);

                if (_fmrs != null && _fmrs.IsInstalled)
                {
                    bool armed = _fmrs.IsArmed;
                    VectorResources.SetButtonStyle(_ascFmrsBg, _ascFmrsLbl,
                        armed ? VectorResources.AmberFill : VectorResources.Surface1, Color.clear, armed ? VectorResources.Amber : VectorResources.FgMuted);
                }
            }
        }

        private void UpdateEntry(Vessel v)
        {
            if (_trj == null) return;

            _fmt.Clear(); _fmt.Append("IMP "); _fmt.AppendDurationCompact(_trj.TimeTillImpact); _fmt.Commit(_entImpLbl);
            _entImpLbl.color = _trj.TimeTillImpact < 60.0 ? VectorResources.Amber : VectorResources.Fg;

            _fmt.Clear(); _fmt.AppendFixed(_trj.MaxGForce, 1); _fmt.Append('G'); _fmt.Commit(_entGLbl);
            Color gCol = _trj.MaxGForce > 5.5f ? VectorResources.Danger : (_trj.MaxGForce > 3.2f ? VectorResources.Amber : VectorResources.Ok);
            _entGLbl.color = gCol;

            Color dotCol = _trj.HasTarget && _trj.TargetDistMeters < 1000.0 ? VectorResources.Ok : gCol;
            if (_entDot.FillColor != dotCol) { _entDot.FillColor = dotCol; _entDot.SetVerticesDirty(); }

            bool inAtmo = v.mainBody != null && v.mainBody.atmosphere && v.altitude < v.mainBody.atmosphereDepth;
            _fmt.Clear();
            if (_trj.HasTarget)
            {
                AppendCompactDist(_trj.TargetDistMeters);
                _entErrLbl.color = _trj.TargetDistMeters < 1000.0 ? VectorResources.Ok : (_trj.TargetDistMeters < 10000.0 ? VectorResources.Amber : VectorResources.Fg2);
            }
            else if (_far != null && _far.IsInstalled && _far.HasValidData && inAtmo)
            {
                _fmt.Append("AoA "); _fmt.AppendFixed(_far.AoA, 1, false, true); _fmt.Append('°');
                _entErrLbl.color = _far.Status >= FarFlightStatus.MinorStall ? VectorResources.Danger : VectorResources.Fg2;
            }
            else
            {
                _fmt.Append(_trj.IsAtmoImpact ? "ATMO" : "IMPACT");
                _entErrLbl.color = VectorResources.FgMuted;
            }
            _fmt.Commit(_entErrLbl);

            // Row 2 buttons: GUID | FLIP | PLANE | TRAJ
            bool gOn = _nav != null && _nav.IsTrjGuidActive;
            bool gArmed = _nav != null && _nav.IsTrjGuidArmed;
            _entGuidLbl.text = gOn ? "GUID ON" : (gArmed ? "ARMED" : "GUID");
            VectorResources.SetButtonStyle(_entGuidBg, _entGuidLbl,
                gOn ? VectorResources.OkFill : (gArmed ? VectorResources.AmberFill : VectorResources.Surface1),
                Color.clear,
                gOn ? VectorResources.Ok : (gArmed ? VectorResources.Amber : VectorResources.Fg2));

            bool sturn = _cfg.ReentryMode == ReentryGuidMode.BankSTurn;
            VectorResources.SetButtonStyle(_entFlipBg, _entFlipLbl,
                sturn ? VectorResources.AmberFill : VectorResources.WellBg, Color.clear,
                sturn ? VectorResources.Amber : VectorResources.FgDim);

            bool pln = _planeMode != null && _planeMode.IsEnabled;
            VectorResources.SetButtonStyle(_entPlaneBg, _entPlaneLbl,
                pln ? VectorResources.OkFill : VectorResources.Surface1, Color.clear,
                pln ? VectorResources.Ok : VectorResources.Fg2);

            bool disp = _trj.DisplayInFlight;
            VectorResources.SetButtonStyle(_entTrajBg, _entTrajLbl,
                disp ? VectorResources.AccentFill : VectorResources.Surface1, Color.clear,
                disp ? VectorResources.Accent : VectorResources.Fg2);

            if (!Frame.IsWingOpen) return;

            // ---- Live Entry Monitor Drawer ----
            ReentryBankController bc = _nav?.BankController;
            TaemHacController tc = _nav?.TaemController;
            StarshipLandingController sc = _nav?.StarshipController;
            bool constrained = (bc != null && bc.IsPathConstrained) || _trj.PathConstraintActive;
            _corridorChart.UpdateFromBridge(_trj, v, constrained);

            bool starshipLive = sturn && _cfg.ReentryVehicleClass == 1 && sc != null && sc.Phase != StarshipPhase.Inactive;
            bool manualIls = _cfg.ReentryVehicleClass == 0 && tc != null && tc.Phase == TaemPhase.HandedOff && !v.LandedOrSplashed;
            bool taemLive = !starshipLive && ((sturn && _cfg.ReentryVehicleClass == 0 && bc != null && bc.IsTerminalExtensionActive && tc != null && tc.Phase != TaemPhase.Inactive) || manualIls);

            if (starshipLive)
            {
                Color pCol = sc.Phase == StarshipPhase.FlipManeuver ? VectorResources.Amber : (sc.Phase == StarshipPhase.SkydiverGlide ? VectorResources.Accent : VectorResources.Ok);
                Color pFill = sc.Phase == StarshipPhase.FlipManeuver ? VectorResources.AmberFill : (sc.Phase == StarshipPhase.SkydiverGlide ? VectorResources.AccentFill : VectorResources.OkFill);
                _monPhaseLbl.text = sc.Phase == StarshipPhase.SkydiverGlide ? "SKYDIVE GLIDE" : (sc.Phase == StarshipPhase.FlipManeuver ? "FLIP MANEUVER" : "POWERED LAND");
                VectorResources.SetButtonStyle(_monPhaseBg, _monPhaseLbl, pFill, Color.clear, pCol);

                if (sc.Phase == StarshipPhase.FlipManeuver || sc.Phase == StarshipPhase.PoweredLanding)
                {
                    _fmt.Clear(); _fmt.Append("THR "); _fmt.AppendInt(Mathf.RoundToInt(sc.CommandedThrottle * 100f)); _fmt.Append('%');
                    _fmt.Commit(_monNextLbl);
                    VectorResources.SetButtonStyle(_monNextBg, _monNextLbl, VectorResources.AmberFill, Color.clear, VectorResources.Amber);
                }
                else
                {
                    _fmt.Clear(); _fmt.Append("FLIP "); _fmt.AppendFixed(sc.FlipAltMeters, 0); _fmt.Append('m');
                    _fmt.Commit(_monNextLbl);
                    VectorResources.SetButtonStyle(_monNextBg, _monNextLbl, VectorResources.WellBg, Color.clear, VectorResources.Accent);
                }

                _monGaugeTop.text = "TILT"; _monGaugeBot.text = "LZ";
                _bankGauge.SetState(true, ReentryBankPhase.Terminal, 90f, 0f, Mathf.Clamp((float)sc.TiltFromUpDeg, 0f, 90f), 0f, Mathf.Clamp((float)(sc.DistToLzMeters * 0.05), 0f, 90f), 15f);
                _fmt.Clear(); _fmt.AppendFixed(sc.TiltFromUpDeg, 1); _fmt.Append("° UP"); _fmt.Commit(_monBankLbl);
                _fmt.Clear(); AppendCompactDist(sc.DistToLzMeters); _fmt.Commit(_monCorrLbl);

                _fmt.Clear(); _fmt.Append("AGL "); AppendCompactDist(sc.LegAltMeters); _fmt.Append(" · V "); _fmt.AppendFixed(sc.VertSpeedMs, 1, false, true); _fmt.Append("m/s"); _fmt.Commit(_monLine1);
                _fmt.Clear(); _fmt.Append("TWR "); _fmt.AppendFixed(sc.LiveTwr, 2); _fmt.Append(" · H-SPD "); _fmt.AppendFixed(sc.HorizSpeedMs, 1); _fmt.Append("m/s"); _fmt.Commit(_monLine2);
            }
            else if (taemLive)
            {
                Color pCol = tc.Phase == TaemPhase.Acquisition ? VectorResources.Accent : VectorResources.Ok;
                Color pFill = tc.Phase == TaemPhase.Acquisition ? VectorResources.AccentFill : VectorResources.OkFill;
                _fmt.Clear();
                if (tc.Phase == TaemPhase.Acquisition)
                {
                    _fmt.Append("TO GATE · R"); if (tc.ActiveRunwayNumber < 10) _fmt.Append('0'); _fmt.AppendInt(tc.ActiveRunwayNumber);
                }
                else _fmt.Append(pln ? "PILOT · PLANE" : "PILOT CTRL");
                _fmt.Commit(_monPhaseLbl);
                VectorResources.SetButtonStyle(_monPhaseBg, _monPhaseLbl, pFill, Color.clear, pCol);

                bool brkMod = tc.SpeedbrakeFraction > 0.03f;
                _fmt.Clear();
                if (tc.HasAirbrakes && _cfg.ReentryAutoSpeedbrake) { _fmt.Append("BRK "); _fmt.AppendInt(Mathf.RoundToInt(tc.SpeedbrakeFraction * 100f)); _fmt.Append('%'); }
                else { _fmt.Append("GS -"); _fmt.AppendFixed(tc.TargetGlideslopeDeg, 1); _fmt.Append('°'); }
                _fmt.Commit(_monNextLbl);
                VectorResources.SetButtonStyle(_monNextBg, _monNextLbl, brkMod ? VectorResources.AmberFill : VectorResources.WellBg, Color.clear, brkMod ? VectorResources.Amber : VectorResources.Accent);

                _monGaugeTop.text = "LOC"; _monGaugeBot.text = "GS";
                _bankGauge.SetState(true, ReentryBankPhase.Terminal, 90f, 0f, Mathf.Clamp((float)(tc.LocalizerOffsetMeters / 500.0) * 90f, -90f, 90f), 0f, Mathf.Clamp((float)tc.GlideslopeAltErrMeters, -120f, 120f), 60f);
                _fmt.Clear(); _fmt.Append(tc.LocalizerOffsetMeters >= 0.0 ? "R " : "L "); AppendCompactDist(Math.Abs(tc.LocalizerOffsetMeters)); _fmt.Commit(_monBankLbl);
                _fmt.Clear(); _fmt.Append(tc.GlideslopeAltErrMeters >= 0.0 ? "+" : "-"); AppendCompactDist(Math.Abs(tc.GlideslopeAltErrMeters)); _fmt.Commit(_monCorrLbl);

                _fmt.Clear(); _fmt.Append("RWY "); if (tc.ActiveRunwayNumber < 10) _fmt.Append('0'); _fmt.AppendInt(tc.ActiveRunwayNumber);
                _fmt.Append(" · "); AppendCompactDist(tc.DistToThresholdMeters); _fmt.Append(" · "); _fmt.AppendFixed(tc.CurrentEasMs, 0); _fmt.Append("m/s"); _fmt.Commit(_monLine1);
                _fmt.Clear(); _fmt.Append("TRK "); _fmt.AppendFixed(tc.TrackErrDeg, 1, false, true); _fmt.Append("° · E "); _fmt.Append(tc.EnergyErrMeters >= 0.0 ? "+" : "-"); AppendCompactDist(Math.Abs(tc.EnergyErrMeters)); _fmt.Commit(_monLine2);
            }
            else if (sturn && bc != null)
            {
                _monGaugeTop.text = "BANK"; _monGaugeBot.text = "AZM";
                Color pCol, pFill;
                _fmt.Clear();
                switch (bc.Phase)
                {
                    case ReentryBankPhase.WaitQ:
                        _fmt.Append("WAIT Q · B"); _fmt.AppendFixed(bc.TargetBankMagDeg, 0); _fmt.Append('°');
                        pCol = VectorResources.Accent; pFill = VectorResources.AccentFill; break;
                    case ReentryBankPhase.Reversing:
                        _fmt.Append(bc.BankSign >= 0 ? "REV > R " : "REV > L "); _fmt.AppendFixed(bc.TargetBankMagDeg, 0); _fmt.Append('°');
                        pCol = VectorResources.Amber; pFill = VectorResources.AmberFill; break;
                    case ReentryBankPhase.Terminal:
                        _fmt.Append("TAEM HANDOFF"); pCol = VectorResources.Ok; pFill = VectorResources.OkFill; break;
                    case ReentryBankPhase.HoldRight:
                    case ReentryBankPhase.HoldLeft:
                        _fmt.Append(bc.BankSign >= 0 ? "R " : "L "); _fmt.AppendFixed(Math.Abs(bc.CommandedBankDeg), 0); _fmt.Append('°');
                        _fmt.Append(constrained ? " · GUARD" : " · FNPEG");
                        pCol = constrained ? VectorResources.Danger : VectorResources.Ok;
                        pFill = constrained ? VectorResources.DangerFill : VectorResources.OkFill; break;
                    default:
                        _fmt.Append("FNPEG RDY"); pCol = VectorResources.Fg2; pFill = VectorResources.WellBg; break;
                }
                _fmt.Commit(_monPhaseLbl);
                VectorResources.SetButtonStyle(_monPhaseBg, _monPhaseLbl, pFill, Color.clear, pCol);

                if (bc.NextReversalCountdownSec > 0.5)
                {
                    _fmt.Clear(); _fmt.Append("FLIP "); _fmt.AppendDurationCompact(bc.NextReversalCountdownSec); _fmt.Commit(_monNextLbl);
                    bool soon = bc.NextReversalCountdownSec < 25.0;
                    VectorResources.SetButtonStyle(_monNextBg, _monNextLbl, soon ? VectorResources.AmberFill : VectorResources.WellBg, Color.clear, soon ? VectorResources.Amber : VectorResources.Fg2);
                }
                else
                {
                    _monNextLbl.text = _trj.ReversalCount > 0 ? ("REVS " + _trj.ReversalCount) : "NO FLIP";
                    VectorResources.SetButtonStyle(_monNextBg, _monNextLbl, VectorResources.WellBg, Color.clear, VectorResources.FgMuted);
                }

                float tgtSigned = bc.BankSign * bc.TargetBankMagDeg;
                _bankGauge.SetState(true, bc.Phase, _cfg.ReentryMaxBankDeg, bc.CommandedBankDeg, bc.CurrentVesselBankDeg, tgtSigned, bc.AzimuthErrDeg, bc.ActiveCorridorDeg);

                _fmt.Clear(); _fmt.AppendFixed(bc.CommandedBankDeg, 0, false, true); _fmt.Append("° / "); _fmt.AppendFixed(bc.CurrentVesselBankDeg, 0, false, true); _fmt.Append('°'); _fmt.Commit(_monBankLbl);
                _fmt.Clear(); _fmt.AppendFixed(bc.AzimuthErrDeg, 1, false, true); _fmt.Append("° / ±"); _fmt.AppendFixed(bc.ActiveCorridorDeg, 1); _fmt.Append('°'); _fmt.Commit(_monCorrLbl);

                _fmt.Clear(); _fmt.Append("AoA "); _fmt.AppendFixed(bc.CommandedAoADeg, 1); _fmt.Append("° · B "); _fmt.AppendFixed(_trj.SolvedBankDeg, 0); _fmt.Append('>'); _fmt.AppendFixed(_trj.SolvedBankFDeg, 0); _fmt.Append('°'); _fmt.Commit(_monLine1);
                float liveHeatPct = Mathf.Max(bc.LiveHeatNorm, (float)_trj.PeakHeatNorm) * 100f;
                _fmt.Clear();
                _fmt.Append("HEAT "); _fmt.AppendFixed(liveHeatPct, 0); _fmt.Append("% · ");
                if (_trj.HasTarget)
                {
                    _fmt.Append("ERR "); AppendCompactDist(_trj.TargetDistMeters);
                }
                else
                {
                    _fmt.Append("PK "); _fmt.AppendFixed(_trj.MaxGForce, 1); _fmt.Append('G');
                }
                _fmt.Commit(_monLine2);
                _monLine2.color = liveHeatPct > 95f ? VectorResources.Danger : (liveHeatPct > 75f ? VectorResources.Amber : VectorResources.Fg2);
            }
            else
            {
                _monPhaseLbl.text = "DIRECT GUID";
                VectorResources.SetButtonStyle(_monPhaseBg, _monPhaseLbl, VectorResources.AccentFill, Color.clear, VectorResources.Accent);
                _monNextLbl.text = "WINGS LVL";
                VectorResources.SetButtonStyle(_monNextBg, _monNextLbl, VectorResources.WellBg, Color.clear, VectorResources.FgMuted);
                _bankGauge.SetState(false, ReentryBankPhase.Idle, 90f, 0f, 0f, 0f, 0f, 8f);
                _monBankLbl.text = "--"; _monCorrLbl.text = "--";
                _monLine1.text = _trj.AeroModelName;
                _monLine2.text = _trj.HasTarget ? "TRACKING TARGET IMPACT" : "NO TARGET SELECTED";
            }

            VectorResources.SetButtonStyle(_monFptBg, _monFptLbl,
                _cfg.ReentryShowFootprint ? VectorResources.AccentFill : VectorResources.Surface1, Color.clear,
                _cfg.ReentryShowFootprint ? VectorResources.Accent : VectorResources.FgMuted);

            if (_far != null && _far.IsInstalled)
            {
                bool spl = _far.SpoilersActive;
                VectorResources.SetButtonStyle(_monSplBg, _monSplLbl,
                    spl ? VectorResources.AmberFill : VectorResources.Surface1, Color.clear,
                    spl ? VectorResources.Amber : VectorResources.Fg2);
            }
        }

        private void OnSurfacePrimaryClick()
        {
            if (_surfCanRecover)
            {
                float now = Time.unscaledTime;
                if (now <= _recoverConfirmUntil)
                {
                    _recoverConfirmUntil = 0f;
                    AltimetryWidget.TryRecoverActiveVessel();
                }
                else
                {
                    _recoverConfirmUntil = now + 3.5f;
                    UpdateSurfacePrimaryStyle(true);
                }
            }
            else
            {
                AltimetryWidget.TryGoToTrackingStation();
            }
        }

        private void UpdateSurfacePrimaryStyle(bool confirming)
        {
            if (_surfCanRecover)
            {
                if (confirming)
                {
                    _surfPrimLbl.text = "CONFIRM?";
                    VectorResources.SetButtonStyle(_surfPrimBg, _surfPrimLbl, VectorResources.AmberFill, Color.clear, VectorResources.Amber);
                }
                else
                {
                    _surfPrimLbl.text = "RECOVER";
                    VectorResources.SetButtonStyle(_surfPrimBg, _surfPrimLbl, VectorResources.OkFill, Color.clear, VectorResources.Ok);
                }
            }
            else
            {
                _surfPrimLbl.text = "TRACKING";
                VectorResources.SetButtonStyle(_surfPrimBg, _surfPrimLbl, VectorResources.Surface1, Color.clear, VectorResources.Fg2);
            }
            _lastSurfRecoverMode = _surfCanRecover;
            _lastSurfConfirming = confirming;
            _surfVisualInit = true;
        }

        private void UpdateSurface(Vessel v)
        {
            bool canRec = AltimetryWidget.CanRecoverVessel(v);
            if (!_surfVisualInit || canRec != _surfCanRecover)
            {
                _surfCanRecover = canRec;
                _recoverConfirmUntil = 0f;
                Color dotCol = canRec ? VectorResources.Ok : VectorResources.Accent;
                if (_surfDot.FillColor != dotCol) { _surfDot.FillColor = dotCol; _surfDot.SetVerticesDirty(); }
            }

            bool confirming = _surfCanRecover && Time.unscaledTime <= _recoverConfirmUntil;
            if (!_surfVisualInit || _lastSurfRecoverMode != _surfCanRecover || _lastSurfConfirming != confirming)
                UpdateSurfacePrimaryStyle(confirming);

            bool showPrim = _surfCanRecover || (HighLogic.CurrentGame != null && HighLogic.CurrentGame.Parameters.Flight.CanLeaveToTrackingStation);
            if (_surfPrimBg.gameObject.activeSelf != showPrim)
                _surfPrimBg.gameObject.SetActive(showPrim);

            _fmt.Clear();
            _fmt.Append(v.situation == Vessel.Situations.SPLASHED ? "SPLASHED" : "LANDED");
            if (v.mainBody != null && !string.IsNullOrEmpty(v.mainBody.displayName))
            {
                _fmt.Append(" · ");
                string bn = v.mainBody.displayName;
                for (int i = 0; i < bn.Length && bn[i] != '^'; i++)
                    _fmt.Append(char.ToUpperInvariant(bn[i]));
            }
            _fmt.Commit(_surfStatusLbl);
        }

        private void AppendCompactDist(double meters)
        {
            if (meters < 1000.0) { _fmt.AppendFixed(meters, 0); _fmt.Append("m"); }
            else if (meters < 1e6) { _fmt.AppendFixed(meters * 0.001, 1); _fmt.Append("km"); }
            else { _fmt.AppendFixed(meters * 1e-6, 2); _fmt.Append("Mm"); }
        }
    }
}
