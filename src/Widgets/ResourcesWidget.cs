using System;
using System.Collections.Generic;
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
    /// Resources, CommNet & Context-Aware Power/SystemHeat wing (DESIGN_GUIDE.md + resources.html, Opsi A):
    /// - Core (232x104): 4-bar CommNet vector signal + % + mode, context alert pill (only off-nominal),
    ///   STG|ALL toggle, fixed-height 3px overlay-scrollable clickable flow-lock bars for ANY stock/modded propellant.
    /// - Right-expand Wing (204px, 0px core shift):
    ///   * SystemHeat vessels: priority-sorted scrollable HeatLoop list + RAD ON/OFF (fixed & deployable) + RX ON/SCRAM!
    ///   * Chemical vessels: clean Power/Solar/Comm/Thermal summary with ZERO SystemHeat UI clutter.
    /// </summary>
    public sealed class ResourcesWidget
    {
        public WidgetFrame Frame { get; }

        private readonly SystemHeatBridge _sh;
        private readonly ZeroAllocFormatter _fmt = new ZeroAllocFormatter(32);

        private VectorRectGraphic _sigBars, _alertBg, _stgBg, _allBg, _wingBtnBg, _topSeam;
        private TextMeshProUGUI _sigLbl, _alertLbl, _stgLbl, _allLbl, _wingBtnLbl;
        private RectTransform _resScrollHostRt, _resContent;

        // Wing containers (Opsi A context switch)
        private GameObject _shWingPane, _chemWingPane;
        private RectTransform _loopContent;
        private VectorRectGraphic _radBg, _rxBg;
        private TextMeshProUGUI _radLbl, _rxLbl;
        private TextMeshProUGUI _chemEcNet, _chemSolar, _chemComm, _chemTemp;

        private WidgetLayoutVariant _variant = WidgetLayoutVariant.Default;

        private bool _stageOnly;
        private Guid _lastVesselId;
        private int _lastPartCount = -1;
        private double _lastEcAmount = -1.0;
        private double _lastEcTime = -1.0;
        private double _ecRate;
        private float _nextPoll;

        private readonly List<ResourceRow> _resRows = new List<ResourceRow>();
        private readonly List<LoopRow> _loopRows = new List<LoopRow>();
        private int _lastLoopCount = -1;

        private sealed class ResourceRow
        {
            public int ResId;
            public string Code;
            public bool IsEc;
            public VectorRectGraphic Bar;
            public TextMeshProUGUI ValLbl;
            public VectorRectGraphic LockDot;
        }

        private sealed class LoopRow
        {
            public VectorRectGraphic Bg;
            public VectorRectGraphic Dot;
            public TextMeshProUGUI IdLbl;
            public TextMeshProUGUI ValLbl;
        }

        public ResourcesWidget(Transform canvasRoot, SystemHeatBridge sh)
        {
            _sh = sh;
            Frame = WidgetFrame.Create("resources", canvasRoot, 232f, 104f, 204f);
            BuildCore();
            BuildWing();
            SetStageMode(false);
            Frame.OnWingSideChanged += ApplySideLayout;
            ApplySideLayout(Frame.IsWingFlippedLeft);
        }

        private void BuildCore()
        {
            Transform root = Frame.ContentRect;

            // Top bar: CommNet vector signal + % + alert pill + STG|ALL + wing toggle
            _sigBars = VectorResources.CreatePanel("SigBars", root, Color.clear, Color.clear, 0f);
            _sigBars.UseSignalBars = true;
            _sigBars.SignalLitBars = 4;
            VectorResources.SetTopLeft(_sigBars.rectTransform, 7f, 6f, 14f, 12f);

            _sigLbl = VectorResources.CreateText("SigLbl", root, "100% DSN", 7.8f, VectorResources.Ok, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(_sigLbl.rectTransform, 24f, 5f, 70f, 15f);

            _alertBg = VectorResources.CreatePanel("AlertPill", root, VectorResources.DangerFill, VectorResources.Danger, 1f);
            VectorResources.SetTopLeft(_alertBg.rectTransform, 92f, 5f, 44f, 15f);
            _alertLbl = VectorResources.CreateText("AlertLbl", _alertBg.transform, "HOT", 7.5f, VectorResources.Danger, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.Stretch(_alertLbl.rectTransform);
            _alertBg.gameObject.SetActive(false);

            VectorResources.CreateButton("StgBtn", root, "STG", 7.5f, () => SetStageMode(true), out _stgBg, out _stgLbl);
            VectorResources.SetTopLeft(_stgBg.rectTransform, 144f, 4f, 30f, 17f);

            VectorResources.CreateButton("AllBtn", root, "ALL", 7.5f, () => SetStageMode(false), out _allBg, out _allLbl);
            VectorResources.SetTopLeft(_allBg.rectTransform, 175f, 4f, 30f, 17f);

            VectorResources.CreateButton("ResWingBtn", root, "›", 10f, ToggleWing, out _wingBtnBg, out _wingBtnLbl);
            VectorResources.SetTopLeft(_wingBtnBg.rectTransform, 209f, 4f, 17f, 17f);

            _topSeam = VectorResources.CreatePanel("TopSeam", root, VectorResources.LineSoft, Color.clear, 0f);
            VectorResources.SetTopLeft(_topSeam.rectTransform, 0f, 24f, 232f, 1f);

            // Fixed-height 3px overlay-scrollable resource bar list
            var host = VectorResources.CreateUIObject("ResScrollHost", root);
            _resScrollHostRt = host.GetComponent<RectTransform>();
            VectorResources.SetTopLeft(_resScrollHostRt, 6f, 27f, 220f, 72f);
            PopupFrame.CreateOverlayScrollView(host.transform, out _resContent);
        }

        private void BuildWing()
        {
            Transform w = Frame.WingRect;

            // PANE A: SystemHeat / Nuclear vessels (priority-sorted loops + RAD & RX actions)
            _shWingPane = VectorResources.CreateUIObject("ShWing", w);
            VectorResources.Stretch(_shWingPane.GetComponent<RectTransform>());

            var loopHost = VectorResources.CreateUIObject("LoopScroll", _shWingPane.transform);
            VectorResources.SetTopLeft(loopHost.GetComponent<RectTransform>(), 6f, 6f, 192f, 62f);
            PopupFrame.CreateOverlayScrollView(loopHost.transform, out _loopContent);

            var shSeam = VectorResources.CreatePanel("ShSeam", _shWingPane.transform, VectorResources.LineSoft, Color.clear, 0f);
            VectorResources.SetTopLeft(shSeam.rectTransform, 0f, 71f, 204f, 1f);

            VectorResources.CreateButton("RadBtn", _shWingPane.transform, "RAD ON", 8f, () => _sh.ToggleRadiators(), out _radBg, out _radLbl);
            VectorResources.SetTopLeft(_radBg.rectTransform, 6f, 76f, 94f, 22f);

            VectorResources.CreateButton("RxBtn", _shWingPane.transform, "RX ON", 8f, () => _sh.ToggleReactors(), out _rxBg, out _rxLbl);
            VectorResources.SetTopLeft(_rxBg.rectTransform, 104f, 76f, 94f, 22f);

            // PANE B: Standard chemical vessel summary (zero SystemHeat clutter!)
            _chemWingPane = VectorResources.CreateUIObject("ChemWing", w);
            VectorResources.Stretch(_chemWingPane.GetComponent<RectTransform>());

            BuildSummaryRow(_chemWingPane.transform, "EC NET",   8f,  out _chemEcNet);
            BuildSummaryRow(_chemWingPane.transform, "SOLAR",    31f, out _chemSolar);
            BuildSummaryRow(_chemWingPane.transform, "COMM",     54f, out _chemComm);
            BuildSummaryRow(_chemWingPane.transform, "MAX TEMP", 77f, out _chemTemp);
        }

        private static void BuildSummaryRow(Transform parent, string key, float y, out TextMeshProUGUI val)
        {
            var k = VectorResources.CreateText("K_" + key, parent, key, 8f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(k.rectTransform, 8f, y, 68f, 16f);
            val = VectorResources.CreateText("V_" + key, parent, "--", 9f, VectorResources.Fg, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(val.rectTransform, 78f, y, 118f, 16f);
            var div = VectorResources.CreatePanel("D_" + key, parent, VectorResources.LineSoft, Color.clear, 0f);
            VectorResources.SetTopLeft(div.rectTransform, 8f, y + 18f, 188f, 1f);
        }

        private void SetStageMode(bool stageOnly)
        {
            _stageOnly = stageOnly;
            VectorResources.SetButtonStyle(_stgBg, _stgLbl,
                stageOnly ? VectorResources.Fg : VectorResources.WellBg, VectorResources.Line,
                stageOnly ? VectorResources.WellBg : VectorResources.FgMuted);
            VectorResources.SetButtonStyle(_allBg, _allLbl,
                !stageOnly ? VectorResources.Fg : VectorResources.WellBg, VectorResources.Line,
                !stageOnly ? VectorResources.WellBg : VectorResources.FgMuted);
            _lastPartCount = -1; // refresh bars on next tick
        }

        private void ToggleWing()
        {
            bool next = !Frame.IsWingOpen;
            Frame.SetWingOpen(next);
            UpdateWingToggleVisual();
        }

        public void SetVariant(WidgetLayoutVariant variant)
        {
            variant = VectorHudSettings.SanitizeVariant("resources", variant);
            _variant = variant;

            switch (_variant)
            {
                case WidgetLayoutVariant.HorizontalSlim:
                    Frame.SetCoreSize(416f, 54f);
                    Frame.ConfigureWing(WingDockAxis.Vertical, 204f, 104f, alignBottom: false, verticalAlignRight: true);
                    break;
                case WidgetLayoutVariant.Vertical:
                    Frame.SetCoreSize(164f, 176f);
                    Frame.ConfigureWing(WingDockAxis.Horizontal, 204f, 104f, alignBottom: false);
                    break;
                case WidgetLayoutVariant.VerticalSlim:
                    Frame.SetCoreSize(118f, 214f);
                    Frame.ConfigureWing(WingDockAxis.Horizontal, 204f, 104f, alignBottom: false);
                    break;
                default:
                    Frame.SetCoreSize(232f, 104f);
                    Frame.ConfigureWing(WingDockAxis.Horizontal, 204f, 0f, alignBottom: false);
                    break;
            }

            ApplySideLayout(_variant == WidgetLayoutVariant.HorizontalSlim ? Frame.IsWingFlippedUp : Frame.IsWingFlippedLeft);
            _lastPartCount = -1;
            _nextPoll = 0f;
            Vessel v = FlightGlobals.ActiveVessel;
            if (v != null)
            {
                _lastVesselId = v.id;
                _lastPartCount = v.Parts != null ? v.Parts.Count : 0;
                RebuildResourceRows(v);
            }
        }

        private void ApplySideLayout(bool flipped)
        {
            if (_variant == WidgetLayoutVariant.HorizontalSlim)
            {
                VectorResources.SetTopLeft(_sigBars.rectTransform, 6f, 6f, 14f, 12f);
                VectorResources.SetTopLeft(_sigLbl.rectTransform, 23f, 5f, 80f, 14f);
                _sigLbl.fontSize = 7.5f * VectorResources.FontScale;
                VectorResources.SetTopLeft(_alertBg.rectTransform, 6f, 19f, 95f, 11f);
                VectorResources.SetTopLeft(_stgBg.rectTransform, 6f, 32f, 46f, 17f);
                VectorResources.SetTopLeft(_allBg.rectTransform, 55f, 32f, 46f, 17f);
                VectorResources.SetTopLeft(_topSeam.rectTransform, 108f, 0f, 1f, 54f);
                VectorResources.SetTopLeft(_resScrollHostRt, 113f, 4f, 279f, 46f);
                VectorResources.SetTopLeft(_wingBtnBg.rectTransform, 396f, 5f, 15f, 44f);
            }
            else if (_variant == WidgetLayoutVariant.Vertical)
            {
                _sigLbl.fontSize = 7.6f * VectorResources.FontScale;
                if (flipped)
                {
                    VectorResources.SetTopLeft(_wingBtnBg.rectTransform, 6f, 4f, 17f, 17f);
                    VectorResources.SetTopLeft(_sigBars.rectTransform, 27f, 6f, 14f, 12f);
                    VectorResources.SetTopLeft(_sigLbl.rectTransform, 44f, 5f, 70f, 15f);
                    VectorResources.SetTopLeft(_alertBg.rectTransform, 116f, 5f, 42f, 14f);
                }
                else
                {
                    VectorResources.SetTopLeft(_sigBars.rectTransform, 6f, 6f, 14f, 12f);
                    VectorResources.SetTopLeft(_sigLbl.rectTransform, 23f, 5f, 72f, 15f);
                    VectorResources.SetTopLeft(_alertBg.rectTransform, 96f, 5f, 42f, 14f);
                    VectorResources.SetTopLeft(_wingBtnBg.rectTransform, 141f, 4f, 17f, 17f);
                }
                VectorResources.SetTopLeft(_stgBg.rectTransform, 6f, 24f, 74f, 16f);
                VectorResources.SetTopLeft(_allBg.rectTransform, 84f, 24f, 74f, 16f);
                VectorResources.SetTopLeft(_topSeam.rectTransform, 0f, 44f, 164f, 1f);
                VectorResources.SetTopLeft(_resScrollHostRt, 6f, 48f, 152f, 123f);
            }
            else if (_variant == WidgetLayoutVariant.VerticalSlim)
            {
                _sigLbl.fontSize = 7.2f * VectorResources.FontScale;
                if (flipped)
                {
                    VectorResources.SetTopLeft(_wingBtnBg.rectTransform, 5f, 4f, 17f, 17f);
                    VectorResources.SetTopLeft(_sigBars.rectTransform, 25f, 6f, 14f, 12f);
                    VectorResources.SetTopLeft(_sigLbl.rectTransform, 41f, 5f, 72f, 15f);
                }
                else
                {
                    VectorResources.SetTopLeft(_sigBars.rectTransform, 5f, 6f, 14f, 12f);
                    VectorResources.SetTopLeft(_sigLbl.rectTransform, 21f, 5f, 72f, 15f);
                    VectorResources.SetTopLeft(_wingBtnBg.rectTransform, 96f, 4f, 17f, 17f);
                }
                VectorResources.SetTopLeft(_stgBg.rectTransform, 5f, 24f, 32f, 16f);
                VectorResources.SetTopLeft(_allBg.rectTransform, 39f, 24f, 32f, 16f);
                VectorResources.SetTopLeft(_alertBg.rectTransform, 73f, 25f, 40f, 14f);
                VectorResources.SetTopLeft(_topSeam.rectTransform, 0f, 44f, 118f, 1f);
                VectorResources.SetTopLeft(_resScrollHostRt, 5f, 48f, 108f, 161f);
            }
            else
            {
                _sigLbl.fontSize = 7.8f * VectorResources.FontScale;
                VectorResources.SetTopLeft(_topSeam.rectTransform, 0f, 24f, 232f, 1f);
                VectorResources.SetTopLeft(_resScrollHostRt, 6f, 27f, 220f, 72f);

                if (flipped)
                {
                    // Wing expands LEFT -> move toggle to left edge & shift header elements right cleanly
                    VectorResources.SetTopLeft(_wingBtnBg.rectTransform, 6f, 4f, 17f, 17f);
                    VectorResources.SetTopLeft(_sigBars.rectTransform, 27f, 6f, 14f, 12f);
                    VectorResources.SetTopLeft(_sigLbl.rectTransform, 44f, 5f, 68f, 15f);
                    VectorResources.SetTopLeft(_alertBg.rectTransform, 114f, 5f, 44f, 15f);
                    VectorResources.SetTopLeft(_stgBg.rectTransform, 164f, 4f, 30f, 17f);
                    VectorResources.SetTopLeft(_allBg.rectTransform, 195f, 4f, 30f, 17f);
                }
                else
                {
                    VectorResources.SetTopLeft(_sigBars.rectTransform, 7f, 6f, 14f, 12f);
                    VectorResources.SetTopLeft(_sigLbl.rectTransform, 24f, 5f, 70f, 15f);
                    VectorResources.SetTopLeft(_alertBg.rectTransform, 92f, 5f, 44f, 15f);
                    VectorResources.SetTopLeft(_stgBg.rectTransform, 144f, 4f, 30f, 17f);
                    VectorResources.SetTopLeft(_allBg.rectTransform, 175f, 4f, 30f, 17f);
                    VectorResources.SetTopLeft(_wingBtnBg.rectTransform, 209f, 4f, 17f, 17f);
                }
            }
            UpdateWingToggleVisual();
        }

        private void UpdateWingToggleVisual()
        {
            bool open = Frame.IsWingOpen;
            if (Frame.WingAxis == WingDockAxis.Vertical)
            {
                bool up = Frame.IsWingFlippedUp;
                _wingBtnLbl.text = up ? (open ? "v" : "^") : (open ? "^" : "v");
            }
            else
            {
                bool left = Frame.IsWingFlippedLeft;
                _wingBtnLbl.text = left ? (open ? "›" : "‹") : (open ? "‹" : "›");
            }
            VectorResources.SetButtonStyle(_wingBtnBg, _wingBtnLbl,
                open ? VectorResources.AccentFill : VectorResources.Surface1,
                open ? VectorResources.Accent : VectorResources.Line,
                open ? VectorResources.Accent : VectorResources.FgMuted);
        }

        public void MarkDirty() => _lastPartCount = -1;

        public void UpdateFrame(Vessel v)
        {
            if (v == null || !Frame.gameObject.activeInHierarchy) return;
            if (Time.unscaledTime < _nextPoll) return;
            _nextPoll = Time.unscaledTime + 0.25f; // 4 Hz

            _sh.Poll();
            UpdateCommNet(v);

            int pCount = v.Parts != null ? v.Parts.Count : 0;
            if (v.id != _lastVesselId || pCount != _lastPartCount)
            {
                _lastVesselId = v.id;
                _lastPartCount = pCount;
                _lastEcAmount = -1.0;
                RebuildResourceRows(v);
            }

            // Update each resource bar + EC delta rate
            double ecPct = 1.0;
            for (int i = 0; i < _resRows.Count; i++)
            {
                ResourceRow r = _resRows[i];
                double amt = 0.0, max = 0.0;
                bool anyUnlocked = false;
                QueryResource(v, r.ResId, _stageOnly, out amt, out max, out anyUnlocked);

                float frac = max > 1e-5 ? Mathf.Clamp01((float)(amt / max)) : 0f;
                r.Bar.ProgressEnd = frac;
                r.Bar.ProgressColor = !anyUnlocked ? VectorResources.FgDim
                    : (r.IsEc ? (frac < 0.15f ? VectorResources.Danger : VectorResources.Accent)
                    : (frac < 0.12f ? VectorResources.Danger : ResourceColor(r.Code)));
                r.Bar.SetVerticesDirty();

                if (r.IsEc)
                {
                    ecPct = frac;
                    double ut = Planetarium.GetUniversalTime();
                    if (_lastEcTime > 0 && ut > _lastEcTime + 0.05)
                        _ecRate = (amt - _lastEcAmount) / (ut - _lastEcTime);
                    _lastEcAmount = amt;
                    _lastEcTime = ut;

                    _fmt.Clear();
                    if (Math.Abs(_ecRate) >= 0.05)
                    {
                        _fmt.AppendFixed(_ecRate, 1, false, true);
                        _fmt.Append("/s");
                        r.ValLbl.color = _ecRate >= 0 ? VectorResources.Ok : VectorResources.Amber;
                    }
                    else
                    {
                        FormatCompactAmount(amt);
                        r.ValLbl.color = frac < 0.15f ? VectorResources.Danger : VectorResources.Fg;
                    }
                    _fmt.Commit(r.ValLbl);
                }
                else
                {
                    _fmt.Clear();
                    FormatCompactAmount(amt);
                    _fmt.Commit(r.ValLbl);
                    r.ValLbl.color = anyUnlocked ? VectorResources.Fg : VectorResources.FgDim;
                }

                r.LockDot.FillColor = anyUnlocked ? VectorResources.Ok : VectorResources.Danger;
                r.LockDot.SetVerticesDirty();
            }

            // Context Alert Pill (hidden when nominal — no-ui-bullshit)
            if (_sh.HasOverheat)
            {
                _alertBg.gameObject.SetActive(true);
                _alertBg.FillColor = VectorResources.DangerFill;
                _alertBg.BorderColor = VectorResources.Danger;
                _alertBg.SetVerticesDirty();
                _alertLbl.text = "HOT";
                _alertLbl.color = VectorResources.Danger;
            }
            else if (ecPct < 0.12)
            {
                _alertBg.gameObject.SetActive(true);
                _alertBg.FillColor = VectorResources.AmberFill;
                _alertBg.BorderColor = VectorResources.Amber;
                _alertBg.SetVerticesDirty();
                _alertLbl.text = "LOW EC";
                _alertLbl.color = VectorResources.Amber;
            }
            else
            {
                _alertBg.gameObject.SetActive(false);
            }

            if (Frame.IsWingOpen) UpdateWing(v);
        }

        private void UpdateCommNet(Vessel v)
        {
            var conn = v.Connection;
            if (conn == null)
            {
                _sigBars.SignalLitBars = 4;
                _sigBars.SignalLitColor = VectorResources.Ok;
                _sigBars.SetVerticesDirty();
                _sigLbl.text = "LOCAL";
                _sigLbl.color = VectorResources.Fg2;
                return;
            }

            double strength = conn.SignalStrength;
            int bars = strength <= 0.001 ? 0 : (strength < 0.25 ? 1 : (strength < 0.55 ? 2 : (strength < 0.80 ? 3 : 4)));
            Color col = bars >= 3 ? VectorResources.Ok : (bars >= 1 ? VectorResources.Amber : VectorResources.Danger);
            _sigBars.SignalLitBars = bars;
            _sigBars.SignalLitColor = col;
            _sigBars.SetVerticesDirty();

            string mode = !conn.IsConnected ? "NONE" : (conn.ControlPath != null && conn.ControlPath.Count > 1 ? "RLY" : "DSN");
            _fmt.Clear();
            _fmt.AppendInt((long)Math.Round(strength * 100.0));
            _fmt.Append("% ");
            _fmt.Append(mode);
            _fmt.Commit(_sigLbl);
            _sigLbl.color = col;
        }

        private void UpdateWing(Vessel v)
        {
            bool hasThermalSys = _sh.HasLoops || _sh.HasRadiators || _sh.HasReactors;
            _shWingPane.SetActive(hasThermalSys);
            _chemWingPane.SetActive(!hasThermalSys);

            if (hasThermalSys)
            {
                var loops = _sh.Loops;
                if (loops.Count != _lastLoopCount)
                {
                    _lastLoopCount = loops.Count;
                    RebuildLoopRows(loops.Count);
                }

                for (int i = 0; i < loops.Count && i < _loopRows.Count; i++)
                {
                    var lp = loops[i];
                    var ui = _loopRows[i];
                    ui.Dot.FillColor = lp.LoopColor;
                    ui.Dot.SetVerticesDirty();
                    ui.IdLbl.text = "L" + lp.Id;

                    _fmt.Clear();
                    _fmt.AppendInt((long)Math.Round(lp.Temperature));
                    _fmt.Append("K · ");
                    _fmt.AppendFixed(lp.NetFlux, 0, false, true);
                    _fmt.Append("kW");
                    _fmt.Commit(ui.ValLbl);

                    Color valCol = lp.Severity == 2 ? VectorResources.Danger : (lp.Severity == 1 ? VectorResources.Amber : VectorResources.Ok);
                    ui.ValLbl.color = valCol;
                    ui.Bg.BorderColor = lp.Severity == 2 ? VectorResources.Danger : VectorResources.LineSoft;
                    ui.Bg.SetVerticesDirty();
                }

                // RAD button (full-width if vessel has no nuclear reactors)
                _rxBg.gameObject.SetActive(_sh.HasReactors);
                _radBg.gameObject.SetActive(_sh.HasRadiators);
                if (_sh.HasRadiators)
                {
                    VectorResources.SetTopLeft(_radBg.rectTransform, 6f, 76f, _sh.HasReactors ? 94f : 192f, 22f);
                    _radLbl.text = _sh.RadiatorsActive ? "RAD ON" : "RAD OFF";
                    VectorResources.SetButtonStyle(_radBg, _radLbl,
                        _sh.RadiatorsActive ? VectorResources.OkFill : VectorResources.Surface1,
                        _sh.RadiatorsActive ? VectorResources.Ok : VectorResources.Line,
                        _sh.RadiatorsActive ? VectorResources.Ok : VectorResources.FgMuted);
                }

                if (_sh.HasReactors)
                {
                    _rxLbl.text = _sh.ReactorsActive ? (_sh.HasOverheat ? "SCRAM!" : "RX ON") : "RX OFF";
                    Color rxCol = _sh.ReactorsActive ? (_sh.HasOverheat ? VectorResources.Danger : VectorResources.Ok) : VectorResources.FgMuted;
                    Color rxFill = _sh.ReactorsActive ? (_sh.HasOverheat ? VectorResources.DangerFill : VectorResources.OkFill) : VectorResources.Surface1;
                    VectorResources.SetButtonStyle(_rxBg, _rxLbl, rxFill, _sh.ReactorsActive ? rxCol : VectorResources.Line, rxCol);
                }
            }
            else
            {
                _fmt.Clear(); _fmt.AppendFixed(_ecRate, 2, false, true); _fmt.Append(" /s"); _fmt.Commit(_chemEcNet);
                _chemEcNet.color = _ecRate >= 0 ? VectorResources.Ok : VectorResources.Amber;

                _fmt.Clear(); _fmt.AppendFixed(v.solarFlux, 0, true); _fmt.Append(" W/m²"); _fmt.Commit(_chemSolar);
                _chemComm.text = v.Connection != null && v.Connection.IsConnected ? "CONNECTED" : "LOCAL";
                _chemComm.color = v.Connection != null && v.Connection.IsConnected ? VectorResources.Ok : VectorResources.Fg2;

                double maxSkin = 0.0;
                if (v.Parts != null)
                {
                    for (int i = 0; i < v.Parts.Count; i++)
                        if (v.Parts[i] != null && v.Parts[i].skinTemperature > maxSkin) maxSkin = v.Parts[i].skinTemperature;
                }
                _fmt.Clear(); _fmt.AppendFixed(maxSkin, 0); _fmt.Append(" K"); _fmt.Commit(_chemTemp);
                _chemTemp.color = maxSkin > 1200.0 ? VectorResources.Danger : (maxSkin > 700.0 ? VectorResources.Amber : VectorResources.Fg);
            }
        }

        private void RebuildResourceRows(Vessel v)
        {
            for (int i = _resContent.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(_resContent.GetChild(i).gameObject);
            _resRows.Clear();

            if (v?.Parts == null) return;
            var seen = new HashSet<int>();
            var ordered = new List<PartResourceDefinition>();

            for (int i = 0; i < v.Parts.Count; i++)
            {
                Part p = v.Parts[i];
                if (p?.Resources == null) continue;
                for (int j = 0; j < p.Resources.Count; j++)
                {
                    PartResource pr = p.Resources[j];
                    if (pr?.info == null || pr.maxAmount <= 1e-4) continue;
                    if (seen.Add(pr.info.id)) ordered.Add(pr.info);
                }
            }

            // Sort EC first, then propellants alphabetically
            ordered.Sort((a, b) =>
            {
                bool aEc = a.name == "ElectricCharge";
                bool bEc = b.name == "ElectricCharge";
                if (aEc != bEc) return aEc ? -1 : 1;
                return string.CompareOrdinal(a.name, b.name);
            });

            if (_variant == WidgetLayoutVariant.HorizontalSlim)
            {
                // 2-column compact rows inside 279x46 scroll well
                for (int i = 0; i < ordered.Count; i += 2)
                {
                    var rowHost = VectorResources.CreateUIObject("ResPair_" + i, _resContent);
                    var le = rowHost.AddComponent<LayoutElement>();
                    le.preferredHeight = 20f;

                    for (int c = 0; c < 2 && (i + c) < ordered.Count; c++)
                    {
                        PartResourceDefinition def = ordered[i + c];
                        int resId = def.id;
                        string code = AbbrevResource(def.name);

                        var cell = VectorResources.CreatePanel("Res_" + code, rowHost.transform, Color.clear, Color.clear, 0f, true);
                        VectorResources.SetTopLeft(cell.rectTransform, c * 138f, 0f, 134f, 20f);

                        var btn = cell.gameObject.AddComponent<Button>();
                        btn.transition = Selectable.Transition.None;
                        btn.onClick.AddListener(() => ToggleResourceFlowLock(resId));

                        var codeLbl = VectorResources.CreateText("C", cell.transform, code, 7.4f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
                        VectorResources.SetTopLeft(codeLbl.rectTransform, 0f, 0f, 29f, 20f);

                        var bar = VectorResources.CreatePanel("B", cell.transform, new Color(1f, 1f, 1f, 0.08f), Color.clear, 0f);
                        bar.UseProgressFill = true;
                        bar.ProgressStart = 0f;
                        VectorResources.SetTopLeft(bar.rectTransform, 30f, 8f, 47f, 4f);

                        var valLbl = VectorResources.CreateText("V", cell.transform, "0", 7.6f, VectorResources.Fg, TextAlignmentOptions.Right, FontStyles.Bold);
                        VectorResources.SetTopLeft(valLbl.rectTransform, 78f, 0f, 47f, 20f);

                        var lockDot = VectorResources.CreatePanel("L", cell.transform, VectorResources.Ok, Color.clear, 0f);
                        VectorResources.SetTopLeft(lockDot.rectTransform, 128f, 8f, 4f, 4f);

                        _resRows.Add(new ResourceRow
                        {
                            ResId = resId,
                            Code = code,
                            IsEc = def.name == "ElectricCharge",
                            Bar = bar,
                            ValLbl = valLbl,
                            LockDot = lockDot
                        });
                    }
                }
                return;
            }

            for (int i = 0; i < ordered.Count; i++)
            {
                PartResourceDefinition def = ordered[i];
                int resId = def.id;
                string code = AbbrevResource(def.name);

                var rowBg = VectorResources.CreatePanel("Res_" + code, _resContent, Color.clear, Color.clear, 0f, true);
                var le = rowBg.gameObject.AddComponent<LayoutElement>();

                var btn = rowBg.gameObject.AddComponent<Button>();
                btn.transition = Selectable.Transition.None;
                btn.onClick.AddListener(() => ToggleResourceFlowLock(resId));

                VectorRectGraphic bar, lockDot;
                TextMeshProUGUI valLbl;

                if (_variant == WidgetLayoutVariant.VerticalSlim)
                {
                    le.preferredHeight = 23f;

                    var codeLbl = VectorResources.CreateText("C", rowBg.transform, code, 7.4f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
                    VectorResources.SetTopLeft(codeLbl.rectTransform, 0f, 0f, 38f, 13f);

                    valLbl = VectorResources.CreateText("V", rowBg.transform, "0", 7.8f, VectorResources.Fg, TextAlignmentOptions.Right, FontStyles.Bold);
                    VectorResources.SetTopLeft(valLbl.rectTransform, 38f, 0f, 62f, 13f);

                    bar = VectorResources.CreatePanel("B", rowBg.transform, new Color(1f, 1f, 1f, 0.08f), Color.clear, 0f);
                    bar.UseProgressFill = true;
                    bar.ProgressStart = 0f;
                    VectorResources.SetTopLeft(bar.rectTransform, 0f, 16f, 92f, 4f);

                    lockDot = VectorResources.CreatePanel("L", rowBg.transform, VectorResources.Ok, Color.clear, 0f);
                    VectorResources.SetTopLeft(lockDot.rectTransform, 96f, 16f, 4f, 4f);
                }
                else if (_variant == WidgetLayoutVariant.Vertical)
                {
                    le.preferredHeight = 17.5f;

                    var codeLbl = VectorResources.CreateText("C", rowBg.transform, code, 7.6f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
                    VectorResources.SetTopLeft(codeLbl.rectTransform, 0f, 0f, 32f, 17.5f);

                    bar = VectorResources.CreatePanel("B", rowBg.transform, new Color(1f, 1f, 1f, 0.08f), Color.clear, 0f);
                    bar.UseProgressFill = true;
                    bar.ProgressStart = 0f;
                    VectorResources.SetTopLeft(bar.rectTransform, 33f, 7f, 52f, 4f);

                    valLbl = VectorResources.CreateText("V", rowBg.transform, "0", 8.0f, VectorResources.Fg, TextAlignmentOptions.Right, FontStyles.Bold);
                    VectorResources.SetTopLeft(valLbl.rectTransform, 86f, 0f, 51f, 17.5f);

                    lockDot = VectorResources.CreatePanel("L", rowBg.transform, VectorResources.Ok, Color.clear, 0f);
                    VectorResources.SetTopLeft(lockDot.rectTransform, 141f, 7f, 4f, 4f);
                }
                else
                {
                    le.preferredHeight = 17.5f;

                    var codeLbl = VectorResources.CreateText("C", rowBg.transform, code, 7.8f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
                    VectorResources.SetTopLeft(codeLbl.rectTransform, 0f, 0f, 38f, 17.5f);

                    bar = VectorResources.CreatePanel("B", rowBg.transform, new Color(1f, 1f, 1f, 0.08f), Color.clear, 0f);
                    bar.UseProgressFill = true;
                    bar.ProgressStart = 0f;
                    VectorResources.SetTopLeft(bar.rectTransform, 40f, 7f, 94f, 4f);

                    valLbl = VectorResources.CreateText("V", rowBg.transform, "0", 8.2f, VectorResources.Fg, TextAlignmentOptions.Right, FontStyles.Bold);
                    VectorResources.SetTopLeft(valLbl.rectTransform, 136f, 0f, 64f, 17.5f);

                    lockDot = VectorResources.CreatePanel("L", rowBg.transform, VectorResources.Ok, Color.clear, 0f);
                    VectorResources.SetTopLeft(lockDot.rectTransform, 205f, 7f, 4f, 4f);
                }

                _resRows.Add(new ResourceRow
                {
                    ResId = resId,
                    Code = code,
                    IsEc = def.name == "ElectricCharge",
                    Bar = bar,
                    ValLbl = valLbl,
                    LockDot = lockDot
                });
            }
        }

        private void RebuildLoopRows(int count)
        {
            for (int i = _loopContent.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(_loopContent.GetChild(i).gameObject);
            _loopRows.Clear();

            for (int i = 0; i < count; i++)
            {
                var bg = VectorResources.CreatePanel("Loop_" + i, _loopContent, VectorResources.WellBg, VectorResources.LineSoft, 1f);
                var le = bg.gameObject.AddComponent<LayoutElement>();
                le.preferredHeight = 18f;

                var dot = VectorResources.CreatePanel("Dot", bg.transform, VectorResources.Accent, Color.clear, 0f);
                VectorResources.SetTopLeft(dot.rectTransform, 5f, 6f, 6f, 6f);

                var idLbl = VectorResources.CreateText("Id", bg.transform, "L0", 8f, VectorResources.Fg2, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
                VectorResources.SetTopLeft(idLbl.rectTransform, 15f, 1f, 34f, 16f);

                var valLbl = VectorResources.CreateText("Val", bg.transform, "--", 8.5f, VectorResources.Ok, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
                VectorResources.SetTopLeft(valLbl.rectTransform, 50f, 1f, 130f, 16f);

                _loopRows.Add(new LoopRow { Bg = bg, Dot = dot, IdLbl = idLbl, ValLbl = valLbl });
            }
        }

        private static void QueryResource(Vessel v, int resId, bool stageOnly, out double amt, out double max, out bool anyUnlocked)
        {
            amt = 0.0; max = 0.0; anyUnlocked = false;
            if (v?.Parts == null) return;
            int activeStage = v.currentStage;
            for (int i = 0; i < v.Parts.Count; i++)
            {
                Part p = v.Parts[i];
                if (p?.Resources == null) continue;
                if (stageOnly && p.inverseStage != activeStage && p.inStageIndex < 0) continue;
                PartResource pr = p.Resources.Get(resId);
                if (pr == null) continue;
                amt += pr.amount;
                max += pr.maxAmount;
                if (pr.flowState) anyUnlocked = true;
            }
        }

        private void ToggleResourceFlowLock(int resId)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v?.Parts == null) return;
            bool anyUnlocked = false;
            for (int i = 0; i < v.Parts.Count; i++)
            {
                PartResource pr = v.Parts[i]?.Resources?.Get(resId);
                if (pr != null && pr.flowState) { anyUnlocked = true; break; }
            }
            bool target = !anyUnlocked;
            for (int i = 0; i < v.Parts.Count; i++)
            {
                PartResource pr = v.Parts[i]?.Resources?.Get(resId);
                if (pr != null) pr.flowState = target;
            }
        }

        private void FormatCompactAmount(double val)
        {
            if (val >= 1e6) { _fmt.AppendFixed(val / 1e6, 1); _fmt.Append('M'); }
            else if (val >= 1e4) { _fmt.AppendFixed(val / 1e3, 1); _fmt.Append('k'); }
            else _fmt.AppendFixed(val, 0, true);
        }

        private static string AbbrevResource(string name)
        {
            switch (name)
            {
                case "ElectricCharge": return "EC";
                case "LiquidFuel": return "LF";
                case "Oxidizer": return "OX";
                case "MonoPropellant": return "MONO";
                case "SolidFuel": return "SF";
                case "XenonGas": return "XE";
                case "LqdHydrogen": return "LH2";
                case "LqdMethane": return "CH4";
                case "LqdOxygen": return "LOX";
                case "Kerosene": return "RP1";
                case "Ablator": return "ABL";
                case "EnrichedUranium": return "U235";
                case "DepletedFuel": return "DEP";
                case "IntakeAir": return "AIR";
                default: return name.Length <= 4 ? name.ToUpperInvariant() : name.Substring(0, 4).ToUpperInvariant();
            }
        }

        private static Color ResourceColor(string code)
        {
            switch (code)
            {
                case "EC": return VectorResources.Accent;
                case "LF":
                case "LH2":
                case "CH4":
                case "RP1":
                case "SF": return VectorResources.Amber;
                case "OX":
                case "LOX": return VectorResources.Radial;
                case "MONO": return VectorResources.Fg2;
                case "XE": return VectorResources.Normal;
                case "U235": return VectorResources.Ok;
                default: return VectorResources.Fg2;
            }
        }
    }
}
