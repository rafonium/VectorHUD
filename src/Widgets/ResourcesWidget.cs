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
    /// Spacecraft Systems & Consumables Monitor (EICAS flight-deck overhaul):
    /// - Zero-scroll Core showing ONLY vital real-time subsystems (auto-hides absent hardware):
    ///   * Header: 4-bar CommNet + % DSN/RLY + priority Master Caution Pill (HOT / BOIL / LS! / LOW EC / NO COMM)
    ///   * PWR: EC bar + live DBS/delta net rate + TTE/CHG timer
    ///   * PROP: Smart paired active-stage propellant (LFO, LH2/OX, CH4/OX, XE...) + BOIL / IMB alerts
    ///   * RCS: Dedicated RCS propellant bar (only if vessel has RCS)
    ///   * LS: TAC-LS shortest consumable bottleneck timer + waste full warning (only on crewed vessels)
    ///   * THM/TPS: Context-switching between reentry Skin/Ablator and hottest SystemHeat loop
    ///   * + Up to 2 user-pinned custom resources (from RES tab star toggle)
    /// - 3-Tab Actionable Wing (SYS | LS | RES, auto-hiding LS on unmanned probes):
    ///   * SYS: 1-click hardware toggles (SOLAR, RAD, CRYO, CELL, RX/SCRAM, ANT) + SystemHeat loops or Power/Thermal summary
    ///   * LS: Full TAC-LS Food/Water/O2 duration breakdown + CO2/Waste/WasteWater fill bars
    ///   * RES: Smart-sorted grouped resources (noise filtered) with Pin-to-Core star & click-dot flow lock.
    /// </summary>
    public sealed class ResourcesWidget
    {
        public WidgetFrame Frame { get; }

        private readonly VectorHudSettings _cfg;
        private readonly SystemHeatBridge _sh;
        private readonly VesselSystemsBridge _sys;
        private readonly ZeroAllocFormatter _fmt = new ZeroAllocFormatter(48);

        // Header elements
        private VectorRectGraphic _sigBars, _alertBg, _wingBtnBg, _topSeam;
        private TextMeshProUGUI _sigLbl, _alertLbl, _wingBtnLbl;
        private RectTransform _vitalHostRt;

        // Pre-allocated Core Vital Rows (0 B/frame GC, zero scroll!)
        private const int MaxVitalSlots = 6;
        private readonly VitalRowUi[] _vitals = new VitalRowUi[MaxVitalSlots];
        private int _lastVitalActiveCount = -1;

        private sealed class VitalRowUi
        {
            public GameObject Root;
            public RectTransform Rt;
            public TextMeshProUGUI CodeLbl;
            public VectorRectGraphic Bar;
            public TextMeshProUGUI ValLbl;
        }

        // Wing (3 tabs: 0=SYS, 1=LS, 2=RES)
        private readonly VectorRectGraphic[] _wTabBgs = new VectorRectGraphic[3];
        private readonly TextMeshProUGUI[] _wTabLbls = new TextMeshProUGUI[3];
        private readonly GameObject[] _wPanes = new GameObject[3];
        private int _wingTab;
        private bool _lastHasLsTab = true;

        // Wing Tab 0: SYS (6 dynamic 1-click hardware toggles + HeatLoops or Power summary)
        private const int SysBtnCount = 6; // 0=SOLAR, 1=RAD, 2=CRYO, 3=CELL, 4=RX, 5=ANT
        private readonly VectorRectGraphic[] _sysBgs = new VectorRectGraphic[SysBtnCount];
        private readonly TextMeshProUGUI[] _sysLbls = new TextMeshProUGUI[SysBtnCount];
        private readonly bool[] _sysVisible = new bool[SysBtnCount];
        private int _lastSysVisMask = -1;

        private VectorRectGraphic _sysMidSeam;
        private GameObject _shLoopsHostGo, _chemSumHostGo;
        private RectTransform _loopContent;
        private readonly List<LoopRow> _loopRows = new List<LoopRow>();
        private int _lastLoopCount = -1;
        private TextMeshProUGUI _sumProdVal, _sumConsVal, _sumSolarVal, _sumSkinVal;

        // Wing Tab 1: LS (TAC-LS breakdown)
        private readonly VectorRectGraphic[] _lsConsBars = new VectorRectGraphic[3]; // Food, Water, O2
        private readonly TextMeshProUGUI[] _lsConsVals = new TextMeshProUGUI[3];
        private readonly VectorRectGraphic[] _lsWstBars = new VectorRectGraphic[3];  // CO2, Waste, WasteW
        private readonly TextMeshProUGUI[] _lsWstVals = new TextMeshProUGUI[3];
        private TextMeshProUGUI _lsCrewHdr;

        // Wing Tab 2: RES (Smart grouped resource list + Pin-to-Core + Flow-Lock)
        private RectTransform _resContent;
        private readonly List<ResListRow> _resRows = new List<ResListRow>();

        private sealed class LoopRow
        {
            public VectorRectGraphic Bg;
            public VectorRectGraphic Dot;
            public TextMeshProUGUI IdLbl;
            public TextMeshProUGUI ValLbl;
        }

        private sealed class ResListRow
        {
            public int ResId;
            public string Name;
            public string Code;
            public VectorRectGraphic PinBg;
            public VectorRectGraphic Bar;
            public TextMeshProUGUI ValLbl;
            public VectorRectGraphic LockDot;
        }

        private WidgetLayoutVariant _variant = WidgetLayoutVariant.Default;
        private Guid _lastVesselId;
        private int _lastPartCount = -1;
        private float _nextPoll;
        private bool _resListDirty = true;

        public ResourcesWidget(Transform canvasRoot, VectorHudSettings cfg, SystemHeatBridge sh, VesselSystemsBridge sys)
        {
            _cfg = cfg;
            _sh = sh;
            _sys = sys;
            Frame = WidgetFrame.Create("resources", canvasRoot, 236f, 110f, 224f);
            BuildCore();
            BuildWing();
            SwitchWingTab(0);
            Frame.OnWingSideChanged += ApplySideLayout;
            ApplySideLayout(Frame.IsWingFlippedLeft);
        }

        private void BuildCore()
        {
            Transform root = Frame.ContentRect;

            _sigBars = VectorResources.CreatePanel("SigBars", root, Color.clear, Color.clear, 0f);
            _sigBars.UseSignalBars = true;
            _sigBars.SignalLitBars = 4;
            VectorResources.SetTopLeft(_sigBars.rectTransform, 7f, 6f, 14f, 12f);

            _sigLbl = VectorResources.CreateText("SigLbl", root, "100% DSN", 7.8f, VectorResources.Ok, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(_sigLbl.rectTransform, 24f, 5f, 82f, 15f);

            _alertBg = VectorResources.CreatePanel("AlertPill", root, VectorResources.DangerFill, VectorResources.Danger, 1f);
            VectorResources.SetTopLeft(_alertBg.rectTransform, 134f, 4f, 72f, 16f);
            _alertLbl = VectorResources.CreateText("AlertLbl", _alertBg.transform, "HOT", 7.4f, VectorResources.Danger, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.Stretch(_alertLbl.rectTransform);
            _alertBg.gameObject.SetActive(false);

            VectorResources.CreateButton("ResWingBtn", root, "›", 10f, ToggleWing, out _wingBtnBg, out _wingBtnLbl);
            VectorResources.SetTopLeft(_wingBtnBg.rectTransform, 213f, 4f, 17f, 17f);

            _topSeam = VectorResources.CreatePanel("TopSeam", root, VectorResources.LineSoft, Color.clear, 0f);
            VectorResources.SetTopLeft(_topSeam.rectTransform, 0f, 24f, 236f, 1f);

            var hostGo = VectorResources.CreateUIObject("VitalHost", root);
            _vitalHostRt = hostGo.GetComponent<RectTransform>();
            VectorResources.SetTopLeft(_vitalHostRt, 6f, 27f, 224f, 79f);

            for (int i = 0; i < MaxVitalSlots; i++)
            {
                var rowGo = VectorResources.CreateUIObject("Vital_" + i, _vitalHostRt);
                var rt = rowGo.GetComponent<RectTransform>();

                var code = VectorResources.CreateText("C", rowGo.transform, "PWR", 7.6f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
                var bar = VectorResources.CreatePanel("B", rowGo.transform, new Color(1f, 1f, 1f, 0.08f), Color.clear, 0f);
                bar.UseProgressFill = true;
                bar.ProgressStart = 0f;
                var val = VectorResources.CreateText("V", rowGo.transform, "--", 7.8f, VectorResources.Fg, TextAlignmentOptions.MidlineRight, FontStyles.Bold, true);

                rowGo.SetActive(false);
                _vitals[i] = new VitalRowUi { Root = rowGo, Rt = rt, CodeLbl = code, Bar = bar, ValLbl = val };
            }
        }

        private void BuildWing()
        {
            Transform w = Frame.WingRect;

            // Header Tabs: SYS | LS | RES
            string[] tabNames = { "SYS", "LS", "RES" };
            for (int i = 0; i < 3; i++)
            {
                int idx = i;
                VectorResources.CreateButton("WTab_" + tabNames[i], w, tabNames[i], 7.4f, () => SwitchWingTab(idx), out _wTabBgs[i], out _wTabLbls[i]);
                VectorResources.SetTopLeft(_wTabBgs[i].rectTransform, 6f + i * 72f, 5f, 68f, 17f);
            }

            var hdrSeam = VectorResources.CreatePanel("WHdrSeam", w, VectorResources.LineSoft, Color.clear, 0f);
            VectorResources.SetTopLeft(hdrSeam.rectTransform, 0f, 25f, 224f, 1f);

            for (int i = 0; i < 3; i++)
            {
                _wPanes[i] = VectorResources.CreateUIObject("WPane_" + i, w);
                var prt = _wPanes[i].GetComponent<RectTransform>();
                VectorResources.SetTopLeft(prt, 0f, 26f, 224f, 150f);
            }

            BuildWingSysPane(_wPanes[0].transform);
            BuildWingLsPane(_wPanes[1].transform);
            BuildWingResPane(_wPanes[2].transform);
        }

        private void BuildWingSysPane(Transform p)
        {
            Action[] actions =
            {
                () => _sys?.ToggleSolars(),
                () => _sh?.ToggleRadiators(),
                () => _sys?.ToggleCryoCooling(),
                () => _sys?.ToggleFuelCells(),
                () => _sh?.ToggleReactors(),
                () => _sys?.ToggleAntennas()
            };
            string[] labels = { "SOLAR", "RAD", "CRYO", "CELL", "RX", "ANT" };

            for (int i = 0; i < SysBtnCount; i++)
            {
                int idx = i;
                VectorResources.CreateButton("Sys_" + labels[i], p, labels[i], 7.5f, () =>
                {
                    actions[idx]?.Invoke();
                    _nextPoll = 0f;
                }, out _sysBgs[i], out _sysLbls[i]);
                _sysBgs[i].gameObject.SetActive(false);
            }

            _sysMidSeam = VectorResources.CreatePanel("SysMidSeam", p, VectorResources.LineSoft, Color.clear, 0f);
            VectorResources.SetTopLeft(_sysMidSeam.rectTransform, 0f, 70f, 224f, 1f);

            // SystemHeat loops scroll host
            _shLoopsHostGo = VectorResources.CreateUIObject("ShLoopsHost", p);
            VectorResources.SetTopLeft(_shLoopsHostGo.GetComponent<RectTransform>(), 6f, 74f, 212f, 72f);
            PopupFrame.CreateOverlayScrollView(_shLoopsHostGo.transform, out _loopContent);

            // Standard Power & Thermal summary host (shown when no SystemHeat loops)
            _chemSumHostGo = VectorResources.CreateUIObject("ChemSumHost", p);
            VectorResources.SetTopLeft(_chemSumHostGo.GetComponent<RectTransform>(), 0f, 72f, 224f, 76f);
            BuildSummaryRow(_chemSumHostGo.transform, "EC PROD", 2f,  out _sumProdVal);
            BuildSummaryRow(_chemSumHostGo.transform, "EC CONS", 20f, out _sumConsVal);
            BuildSummaryRow(_chemSumHostGo.transform, "SOLAR",   38f, out _sumSolarVal);
            BuildSummaryRow(_chemSumHostGo.transform, "MAX SKIN",56f, out _sumSkinVal);
        }

        private void BuildWingLsPane(Transform p)
        {
            _lsCrewHdr = VectorResources.CreateText("LsCrew", p, "CREW · 0", 7.6f, VectorResources.Accent, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(_lsCrewHdr.rectTransform, 8f, 4f, 208f, 14f);

            string[] cLabels = { "FOOD", "WATER", "OXYGEN" };
            Color[] cCols = { VectorResources.Ok, VectorResources.Accent, VectorResources.Fg };
            for (int i = 0; i < 3; i++)
            {
                float y = 22f + i * 21f;
                var k = VectorResources.CreateText("LCK_" + i, p, cLabels[i], 7.5f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
                VectorResources.SetTopLeft(k.rectTransform, 8f, y, 48f, 16f);

                var bar = VectorResources.CreatePanel("LCB_" + i, p, new Color(1f, 1f, 1f, 0.08f), Color.clear, 0f);
                bar.UseProgressFill = true;
                bar.ProgressStart = 0f;
                bar.ProgressColor = cCols[i];
                VectorResources.SetTopLeft(bar.rectTransform, 58f, y + 6f, 74f, 4f);
                _lsConsBars[i] = bar;

                _lsConsVals[i] = VectorResources.CreateText("LCV_" + i, p, "--", 8.0f, VectorResources.Fg, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
                VectorResources.SetTopLeft(_lsConsVals[i].rectTransform, 134f, y, 82f, 16f);
            }

            var mid = VectorResources.CreatePanel("LsMid", p, VectorResources.LineSoft, Color.clear, 0f);
            VectorResources.SetTopLeft(mid.rectTransform, 8f, 86f, 208f, 1f);

            string[] wLabels = { "CO2", "WASTE", "W-H2O" };
            for (int i = 0; i < 3; i++)
            {
                float y = 91f + i * 18f;
                var k = VectorResources.CreateText("LWK_" + i, p, wLabels[i], 7.4f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
                VectorResources.SetTopLeft(k.rectTransform, 8f, y, 48f, 15f);

                var bar = VectorResources.CreatePanel("LWB_" + i, p, new Color(1f, 1f, 1f, 0.08f), Color.clear, 0f);
                bar.UseProgressFill = true;
                bar.ProgressStart = 0f;
                bar.ProgressColor = VectorResources.Fg2;
                VectorResources.SetTopLeft(bar.rectTransform, 58f, y + 6f, 102f, 4f);
                _lsWstBars[i] = bar;

                _lsWstVals[i] = VectorResources.CreateText("LWV_" + i, p, "0%", 7.8f, VectorResources.Fg2, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
                VectorResources.SetTopLeft(_lsWstVals[i].rectTransform, 164f, y, 52f, 15f);
            }
        }

        private void BuildWingResPane(Transform p)
        {
            var hint = VectorResources.CreateText("ResHint", p, "★ PIN TO CORE · DOT = FLOW LOCK", 6.8f, VectorResources.FgDim, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(hint.rectTransform, 8f, 3f, 208f, 12f);

            var host = VectorResources.CreateUIObject("ResScroll", p);
            VectorResources.SetTopLeft(host.GetComponent<RectTransform>(), 6f, 17f, 212f, 129f);
            PopupFrame.CreateOverlayScrollView(host.transform, out _resContent);
        }

        private static void BuildSummaryRow(Transform parent, string key, float y, out TextMeshProUGUI val)
        {
            var k = VectorResources.CreateText("K_" + key, parent, key, 7.6f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(k.rectTransform, 8f, y, 70f, 15f);
            val = VectorResources.CreateText("V_" + key, parent, "--", 8.2f, VectorResources.Fg, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(val.rectTransform, 80f, y, 136f, 15f);
        }

        private void SwitchWingTab(int tab)
        {
            if (tab == 1 && _sys != null && !_sys.HasLifeSupport) tab = 0;
            _wingTab = Mathf.Clamp(tab, 0, 2);
            for (int i = 0; i < 3; i++)
            {
                bool on = i == _wingTab;
                _wPanes[i].SetActive(on);
                VectorResources.SetButtonStyle(_wTabBgs[i], _wTabLbls[i],
                    on ? VectorResources.AccentFill : VectorResources.WellBg,
                    on ? VectorResources.Accent : VectorResources.Line,
                    on ? VectorResources.Accent : VectorResources.FgMuted);
            }
            if (_wingTab == 2 && _resListDirty && FlightGlobals.ActiveVessel != null)
            {
                RebuildWingResourceList(FlightGlobals.ActiveVessel);
                _resListDirty = false;
            }
        }

        private void SyncWingTabVisibility(bool hasLs)
        {
            if (hasLs == _lastHasLsTab) return;
            _lastHasLsTab = hasLs;
            _wTabBgs[1].gameObject.SetActive(hasLs);
            if (hasLs)
            {
                VectorResources.SetTopLeft(_wTabBgs[0].rectTransform, 6f,   5f, 68f, 17f);
                VectorResources.SetTopLeft(_wTabBgs[1].rectTransform, 78f,  5f, 68f, 17f);
                VectorResources.SetTopLeft(_wTabBgs[2].rectTransform, 150f, 5f, 68f, 17f);
            }
            else
            {
                VectorResources.SetTopLeft(_wTabBgs[0].rectTransform, 6f,   5f, 104f, 17f);
                VectorResources.SetTopLeft(_wTabBgs[2].rectTransform, 114f, 5f, 104f, 17f);
                if (_wingTab == 1) SwitchWingTab(0);
            }
        }

        private void ToggleWing()
        {
            bool next = !Frame.IsWingOpen;
            Frame.SetWingOpen(next);
            UpdateWingToggleVisual();
            if (next) _nextPoll = 0f;
        }

        public void SetVariant(WidgetLayoutVariant variant)
        {
            variant = VectorHudSettings.SanitizeVariant("resources", variant);
            _variant = variant;

            switch (_variant)
            {
                case WidgetLayoutVariant.HorizontalSlim:
                    Frame.SetCoreSize(432f, 54f);
                    Frame.ConfigureWing(WingDockAxis.Vertical, 224f, 176f, alignBottom: false, verticalAlignRight: true);
                    break;
                case WidgetLayoutVariant.Vertical:
                    Frame.SetCoreSize(168f, 178f);
                    Frame.ConfigureWing(WingDockAxis.Horizontal, 224f, 176f, alignBottom: false);
                    break;
                case WidgetLayoutVariant.VerticalSlim:
                    Frame.SetCoreSize(120f, 214f);
                    Frame.ConfigureWing(WingDockAxis.Horizontal, 224f, 176f, alignBottom: false);
                    break;
                default:
                    Frame.SetCoreSize(236f, 110f);
                    Frame.ConfigureWing(WingDockAxis.Horizontal, 224f, 176f, alignBottom: false);
                    break;
            }

            ApplySideLayout(_variant == WidgetLayoutVariant.HorizontalSlim ? Frame.IsWingFlippedUp : Frame.IsWingFlippedLeft);
            _lastVitalActiveCount = -1;
            _nextPoll = 0f;
        }

        private void ApplySideLayout(bool flipped)
        {
            if (_variant == WidgetLayoutVariant.HorizontalSlim)
            {
                VectorResources.SetTopLeft(_sigBars.rectTransform, 6f, 6f, 14f, 12f);
                VectorResources.SetTopLeft(_sigLbl.rectTransform, 23f, 5f, 80f, 14f);
                _sigLbl.fontSize = 7.5f * VectorResources.FontScale;
                VectorResources.SetTopLeft(_alertBg.rectTransform, 6f, 25f, 94f, 18f);
                VectorResources.SetTopLeft(_topSeam.rectTransform, 106f, 0f, 1f, 54f);
                VectorResources.SetTopLeft(_vitalHostRt, 111f, 3f, 297f, 48f);
                VectorResources.SetTopLeft(_wingBtnBg.rectTransform, 412f, 5f, 15f, 44f);
            }
            else if (_variant == WidgetLayoutVariant.Vertical)
            {
                _sigLbl.fontSize = 7.6f * VectorResources.FontScale;
                if (flipped)
                {
                    VectorResources.SetTopLeft(_wingBtnBg.rectTransform, 6f, 4f, 17f, 17f);
                    VectorResources.SetTopLeft(_sigBars.rectTransform, 27f, 6f, 14f, 12f);
                    VectorResources.SetTopLeft(_sigLbl.rectTransform, 44f, 5f, 70f, 15f);
                    VectorResources.SetTopLeft(_alertBg.rectTransform, 116f, 5f, 46f, 15f);
                }
                else
                {
                    VectorResources.SetTopLeft(_sigBars.rectTransform, 6f, 6f, 14f, 12f);
                    VectorResources.SetTopLeft(_sigLbl.rectTransform, 23f, 5f, 70f, 15f);
                    VectorResources.SetTopLeft(_alertBg.rectTransform, 95f, 5f, 46f, 15f);
                    VectorResources.SetTopLeft(_wingBtnBg.rectTransform, 145f, 4f, 17f, 17f);
                }
                VectorResources.SetTopLeft(_topSeam.rectTransform, 0f, 25f, 168f, 1f);
                VectorResources.SetTopLeft(_vitalHostRt, 6f, 29f, 156f, 144f);
            }
            else if (_variant == WidgetLayoutVariant.VerticalSlim)
            {
                _sigLbl.fontSize = 7.2f * VectorResources.FontScale;
                if (flipped)
                {
                    VectorResources.SetTopLeft(_wingBtnBg.rectTransform, 5f, 4f, 17f, 17f);
                    VectorResources.SetTopLeft(_sigBars.rectTransform, 25f, 6f, 14f, 12f);
                    VectorResources.SetTopLeft(_sigLbl.rectTransform, 41f, 5f, 74f, 15f);
                }
                else
                {
                    VectorResources.SetTopLeft(_sigBars.rectTransform, 5f, 6f, 14f, 12f);
                    VectorResources.SetTopLeft(_sigLbl.rectTransform, 21f, 5f, 74f, 15f);
                    VectorResources.SetTopLeft(_wingBtnBg.rectTransform, 98f, 4f, 17f, 17f);
                }
                VectorResources.SetTopLeft(_alertBg.rectTransform, 5f, 23f, 110f, 14f);
                VectorResources.SetTopLeft(_topSeam.rectTransform, 0f, 40f, 120f, 1f);
                VectorResources.SetTopLeft(_vitalHostRt, 5f, 43f, 110f, 166f);
            }
            else
            {
                _sigLbl.fontSize = 7.8f * VectorResources.FontScale;
                VectorResources.SetTopLeft(_topSeam.rectTransform, 0f, 24f, 236f, 1f);
                VectorResources.SetTopLeft(_vitalHostRt, 6f, 27f, 224f, 79f);

                if (flipped)
                {
                    VectorResources.SetTopLeft(_wingBtnBg.rectTransform, 6f, 4f, 17f, 17f);
                    VectorResources.SetTopLeft(_sigBars.rectTransform, 27f, 6f, 14f, 12f);
                    VectorResources.SetTopLeft(_sigLbl.rectTransform, 44f, 5f, 82f, 15f);
                    VectorResources.SetTopLeft(_alertBg.rectTransform, 156f, 4f, 74f, 16f);
                }
                else
                {
                    VectorResources.SetTopLeft(_sigBars.rectTransform, 7f, 6f, 14f, 12f);
                    VectorResources.SetTopLeft(_sigLbl.rectTransform, 24f, 5f, 82f, 15f);
                    VectorResources.SetTopLeft(_alertBg.rectTransform, 134f, 4f, 74f, 16f);
                    VectorResources.SetTopLeft(_wingBtnBg.rectTransform, 213f, 4f, 17f, 17f);
                }
            }

            _lastVitalActiveCount = -1;
            UpdateWingToggleVisual();
        }

        private void LayoutVitalRows(int activeCount)
        {
            if (activeCount == _lastVitalActiveCount) return;
            _lastVitalActiveCount = activeCount;

            int shown = Mathf.Clamp(activeCount, 0, MaxVitalSlots);
            if (_variant == WidgetLayoutVariant.HorizontalSlim)
            {
                // Up to 6 vitals in 2 cols x 3 rows (or 2x2 when <=4) inside 297x48
                int rows = shown > 4 ? 3 : 2;
                float rowH = rows == 3 ? 16f : 23f;
                for (int i = 0; i < MaxVitalSlots; i++)
                {
                    var v = _vitals[i];
                    if (i >= shown) { if (v.Root.activeSelf) v.Root.SetActive(false); continue; }
                    if (!v.Root.activeSelf) v.Root.SetActive(true);
                    int col = i % 2;
                    int row = i / 2;
                    VectorResources.SetTopLeft(v.Rt, col * 150f, row * rowH, 146f, rowH);
                    VectorResources.SetTopLeft(v.CodeLbl.rectTransform, 0f, 0f, 38f, rowH);
                    v.CodeLbl.fontSize = 7.2f * VectorResources.FontScale;
                    VectorResources.SetTopLeft(v.Bar.rectTransform, 39f, (rowH - 4f) * 0.5f, 38f, 4f);
                    VectorResources.SetTopLeft(v.ValLbl.rectTransform, 79f, 0f, 67f, rowH);
                    v.ValLbl.fontSize = 7.3f * VectorResources.FontScale;
                }
                return;
            }

            if (_variant == WidgetLayoutVariant.VerticalSlim)
            {
                float rowH = shown > 5 ? 27f : 31f;
                for (int i = 0; i < MaxVitalSlots; i++)
                {
                    var v = _vitals[i];
                    if (i >= shown) { if (v.Root.activeSelf) v.Root.SetActive(false); continue; }
                    if (!v.Root.activeSelf) v.Root.SetActive(true);
                    VectorResources.SetTopLeft(v.Rt, 0f, i * rowH, 110f, rowH);
                    VectorResources.SetTopLeft(v.CodeLbl.rectTransform, 0f, 1f, 38f, 14f);
                    v.CodeLbl.fontSize = 7.3f * VectorResources.FontScale;
                    VectorResources.SetTopLeft(v.ValLbl.rectTransform, 38f, 1f, 72f, 14f);
                    v.ValLbl.fontSize = 7.4f * VectorResources.FontScale;
                    VectorResources.SetTopLeft(v.Bar.rectTransform, 0f, 17f, 110f, 4f);
                }
                return;
            }

            if (_variant == WidgetLayoutVariant.Vertical)
            {
                float rowH = shown > 5 ? 23.5f : 26f;
                for (int i = 0; i < MaxVitalSlots; i++)
                {
                    var v = _vitals[i];
                    if (i >= shown) { if (v.Root.activeSelf) v.Root.SetActive(false); continue; }
                    if (!v.Root.activeSelf) v.Root.SetActive(true);
                    VectorResources.SetTopLeft(v.Rt, 0f, i * rowH, 156f, rowH);
                    VectorResources.SetTopLeft(v.CodeLbl.rectTransform, 0f, 0f, 42f, 14f);
                    v.CodeLbl.fontSize = 7.6f * VectorResources.FontScale;
                    VectorResources.SetTopLeft(v.ValLbl.rectTransform, 44f, 0f, 112f, 14f);
                    v.ValLbl.fontSize = 7.8f * VectorResources.FontScale;
                    VectorResources.SetTopLeft(v.Bar.rectTransform, 0f, 16f, 156f, 4f);
                }
                return;
            }

            // Default: 224 x 79, zero-scroll adaptive row pitch (19.5px for <=4 rows, 15.5px for 5, 13px for 6)
            float pitch = shown <= 4 ? 19.5f : (shown == 5 ? 15.8f : 13.2f);
            float fontSz = shown <= 5 ? 7.6f : 7.0f;
            for (int i = 0; i < MaxVitalSlots; i++)
            {
                var v = _vitals[i];
                if (i >= shown) { if (v.Root.activeSelf) v.Root.SetActive(false); continue; }
                if (!v.Root.activeSelf) v.Root.SetActive(true);
                VectorResources.SetTopLeft(v.Rt, 0f, i * pitch, 224f, pitch);
                VectorResources.SetTopLeft(v.CodeLbl.rectTransform, 0f, 0f, 46f, pitch);
                v.CodeLbl.fontSize = fontSz * VectorResources.FontScale;
                VectorResources.SetTopLeft(v.Bar.rectTransform, 48f, (pitch - 4f) * 0.5f, 82f, 4f);
                VectorResources.SetTopLeft(v.ValLbl.rectTransform, 133f, 0f, 91f, pitch);
                v.ValLbl.fontSize = fontSz * VectorResources.FontScale;
            }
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

        public void MarkDirty()
        {
            _lastPartCount = -1;
            _resListDirty = true;
            _lastSysVisMask = -1;
            _nextPoll = 0f;
        }

        public void UpdateFrame(Vessel v)
        {
            if (v == null || !Frame.gameObject.activeInHierarchy) return;
            if (Time.unscaledTime < _nextPoll) return;
            _nextPoll = Time.unscaledTime + 0.25f; // 4 Hz

            _sh?.Poll();
            _sys?.Poll(v);

            int pCount = v.Parts != null ? v.Parts.Count : 0;
            if (v.id != _lastVesselId || pCount != _lastPartCount)
            {
                _lastVesselId = v.id;
                _lastPartCount = pCount;
                _resListDirty = true;
                _lastSysVisMask = -1;
            }

            UpdateCommNet(v);
            UpdateCoreVitals(v);
            UpdateMasterCaution(v);

            if (Frame.IsWingOpen)
            {
                SyncWingTabVisibility(_sys != null && _sys.HasLifeSupport);
                UpdateWing(v);
            }
        }

        private void UpdateCoreVitals(Vessel v)
        {
            if (_sys == null) return;
            int idx = 0;

            // 1. POWER (EC + net rate + TTE/CHG timer)
            if (_sys.EcMax > 1e-4 && idx < MaxVitalSlots)
            {
                var r = _vitals[idx++];
                r.CodeLbl.text = "PWR";
                r.CodeLbl.color = VectorResources.FgMuted;
                r.Bar.ProgressEnd = _sys.EcFrac;
                r.Bar.ProgressColor = _sys.EcFrac < 0.12f ? VectorResources.Danger
                    : (_sys.EcFrac < 0.25f || (_sys.EcTteSec > 0 && _sys.EcTteSec < 600) ? VectorResources.Amber : VectorResources.Accent);
                r.Bar.SetVerticesDirty();

                _fmt.Clear();
                if (_sys.EcNet < -0.05 && _sys.EcTteSec > 0.0)
                {
                    if (_variant != WidgetLayoutVariant.VerticalSlim)
                    {
                        _fmt.AppendFixed(_sys.EcNet, 1, false, true);
                        _fmt.Append(" · ");
                    }
                    AppendShortTime(_sys.EcTteSec);
                    r.ValLbl.color = _sys.EcTteSec < 300.0 || _sys.EcFrac < 0.12f ? VectorResources.Danger : VectorResources.Amber;
                }
                else if (_sys.EcNet > 0.05 && _sys.EcFrac < 0.995f)
                {
                    _fmt.AppendFixed(_sys.EcNet, 1, false, true);
                    _fmt.Append("/s");
                    r.ValLbl.color = VectorResources.Ok;
                }
                else
                {
                    _fmt.AppendInt((long)Math.Round(_sys.EcFrac * 100.0));
                    _fmt.Append('%');
                    r.ValLbl.color = _sys.EcFrac < 0.15f ? VectorResources.Danger : VectorResources.Fg;
                }
                _fmt.Commit(r.ValLbl);
            }

            // 2. ACTIVE PROPULSION PAIR (+ Cryo BOIL / IMB indicator)
            if (_sys.HasMainProp && idx < MaxVitalSlots)
            {
                var r = _vitals[idx++];
                r.CodeLbl.text = _sys.MainPropLabel;
                r.CodeLbl.color = _sys.CryoBoiloffActive ? VectorResources.Amber : VectorResources.FgMuted;
                r.Bar.ProgressEnd = _sys.MainPropFrac;
                r.Bar.ProgressColor = _sys.MainPropFrac < 0.12f ? VectorResources.Danger : VectorResources.Amber;
                r.Bar.SetVerticesDirty();

                _fmt.Clear();
                if (_sys.CryoBoiloffActive)
                {
                    _fmt.Append("BOIL ");
                    _fmt.AppendInt((long)Math.Round(_sys.MainPropFrac * 100.0));
                    _fmt.Append('%');
                    r.ValLbl.color = VectorResources.Amber;
                }
                else if (_sys.MainPropUnbalanced)
                {
                    _fmt.Append("IMB ");
                    _fmt.AppendInt((long)Math.Round(_sys.MainPropFrac * 100.0));
                    _fmt.Append('%');
                    r.ValLbl.color = VectorResources.Amber;
                }
                else
                {
                    _fmt.AppendInt((long)Math.Round(_sys.MainPropFrac * 100.0));
                    _fmt.Append('%');
                    r.ValLbl.color = _sys.MainPropFrac < 0.12f ? VectorResources.Danger : VectorResources.Fg;
                }
                _fmt.Commit(r.ValLbl);
            }

            // 3. RCS (only when vessel has RCS thrusters)
            if (_sys.HasRcs && _sys.RcsMax > 1e-4 && idx < MaxVitalSlots)
            {
                var r = _vitals[idx++];
                r.CodeLbl.text = _sys.RcsLabel;
                r.CodeLbl.color = VectorResources.FgMuted;
                r.Bar.ProgressEnd = _sys.RcsFrac;
                r.Bar.ProgressColor = _sys.RcsFrac < 0.12f ? VectorResources.Danger : VectorResources.Fg2;
                r.Bar.SetVerticesDirty();

                _fmt.Clear();
                _fmt.AppendInt((long)Math.Round(_sys.RcsFrac * 100.0));
                _fmt.Append('%');
                _fmt.Commit(r.ValLbl);
                r.ValLbl.color = _sys.RcsFrac < 0.12f ? VectorResources.Danger : VectorResources.Fg;
            }

            // 4. LIFE SUPPORT BOTTLENECK (TAC-LS, only on crewed vessels)
            if (_sys.HasLifeSupport && idx < MaxVitalSlots)
            {
                var r = _vitals[idx++];
                r.CodeLbl.text = "LS";
                r.CodeLbl.color = _sys.LsSeverity == 2 ? VectorResources.Danger : (_sys.LsSeverity == 1 ? VectorResources.Amber : VectorResources.FgMuted);
                r.Bar.ProgressEnd = _sys.LsMinFrac;
                r.Bar.ProgressColor = _sys.LsSeverity == 2 ? VectorResources.Danger : (_sys.LsSeverity == 1 ? VectorResources.Amber : VectorResources.Ok);
                r.Bar.SetVerticesDirty();

                _fmt.Clear();
                if (_sys.LsWasteFull)
                {
                    _fmt.Append("WST! ");
                    AppendShortTime(_sys.LsMinSec);
                    r.ValLbl.color = VectorResources.Amber;
                }
                else
                {
                    AppendShortTime(_sys.LsMinSec);
                    _fmt.Append(' ');
                    _fmt.Append(_sys.LsBottleneckTag);
                    r.ValLbl.color = _sys.LsSeverity == 2 ? VectorResources.Danger : (_sys.LsSeverity == 1 ? VectorResources.Amber : VectorResources.Ok);
                }
                _fmt.Commit(r.ValLbl);
            }

            // 5. CONTEXT THERMAL / TPS (SystemHeat hottest loop OR hot reentry TPS/Ablator)
            bool showLoop = _sh != null && _sh.HasLoops;
            bool showTps = _sys.IsThermalReentry;
            if ((showTps || showLoop) && idx < MaxVitalSlots)
            {
                var r = _vitals[idx++];
                if (showTps)
                {
                    r.CodeLbl.text = _sys.HasAblator ? "TPS" : "SKIN";
                    r.CodeLbl.color = _sys.MaxSkinRatio > 0.75 ? VectorResources.Danger : VectorResources.Amber;
                    r.Bar.ProgressEnd = _sys.HasAblator ? _sys.AblatorFrac : Mathf.Clamp01((float)_sys.MaxSkinRatio);
                    r.Bar.ProgressColor = _sys.MaxSkinRatio > 0.75 ? VectorResources.Danger : VectorResources.Amber;
                    r.Bar.SetVerticesDirty();

                    _fmt.Clear();
                    _fmt.AppendInt((long)Math.Round(_sys.MaxSkinTemp));
                    _fmt.Append('K');
                    if (_sys.HasAblator)
                    {
                        _fmt.Append(" · ");
                        _fmt.AppendInt((long)Math.Round(_sys.AblatorFrac * 100.0));
                        _fmt.Append('%');
                    }
                    _fmt.Commit(r.ValLbl);
                    r.ValLbl.color = _sys.MaxSkinRatio > 0.75 ? VectorResources.Danger : VectorResources.Amber;
                }
                else
                {
                    var lp = _sh.Loops[0];
                    r.CodeLbl.text = "THM";
                    r.CodeLbl.color = lp.Severity == 2 ? VectorResources.Danger : (lp.Severity == 1 ? VectorResources.Amber : VectorResources.FgMuted);
                    r.Bar.ProgressEnd = Mathf.Clamp01(lp.Temperature / Math.Max(200f, lp.NominalTemperature * 1.25f));
                    r.Bar.ProgressColor = lp.Severity == 2 ? VectorResources.Danger : (lp.Severity == 1 ? VectorResources.Amber : lp.LoopColor);
                    r.Bar.SetVerticesDirty();

                    _fmt.Clear();
                    _fmt.AppendInt((long)Math.Round(lp.Temperature));
                    _fmt.Append("K ");
                    _fmt.AppendFixed(lp.NetFlux, 0, false, true);
                    _fmt.Append("kW");
                    _fmt.Commit(r.ValLbl);
                    r.ValLbl.color = lp.Severity == 2 ? VectorResources.Danger : (lp.Severity == 1 ? VectorResources.Amber : VectorResources.Ok);
                }
            }

            // 6. USER-PINNED CUSTOM RESOURCES (up to 2 from RES tab star)
            if (_cfg != null && _cfg.PinnedResources.Count > 0 && idx < MaxVitalSlots)
            {
                for (int p = 0; p < _cfg.PinnedResources.Count && idx < MaxVitalSlots; p++)
                {
                    var def = PartResourceLibrary.Instance?.GetDefinition(_cfg.PinnedResources[p]);
                    if (def == null) continue;
                    v.GetConnectedResourceTotals(def.id, out double amt, out double max);
                    if (max <= 1e-4) continue;

                    var r = _vitals[idx++];
                    string code = VesselSystemsBridge.ShortCode(def.name);
                    float frac = Mathf.Clamp01((float)(amt / max));
                    r.CodeLbl.text = code;
                    r.CodeLbl.color = VectorResources.Accent;
                    r.Bar.ProgressEnd = frac;
                    r.Bar.ProgressColor = frac < 0.12f ? VectorResources.Danger : ResourceColor(code);
                    r.Bar.SetVerticesDirty();

                    _fmt.Clear();
                    _fmt.AppendInt((long)Math.Round(frac * 100.0));
                    _fmt.Append("% · ");
                    FormatCompactAmount(amt);
                    _fmt.Commit(r.ValLbl);
                    r.ValLbl.color = frac < 0.12f ? VectorResources.Danger : VectorResources.Fg;
                }
            }

            LayoutVitalRows(idx);
        }

        private void UpdateMasterCaution(Vessel v)
        {
            string tag = null;
            Color fg = VectorResources.Danger;
            Color fill = VectorResources.DangerFill;

            if ((_sh != null && _sh.HasOverheat) || (_sys != null && _sys.MaxSkinRatio > 0.78))
            {
                tag = "OVERHEAT";
            }
            else if (_sys != null && _sys.CryoBoiloffActive)
            {
                tag = "BOILOFF";
                fg = VectorResources.Amber;
                fill = VectorResources.AmberFill;
            }
            else if (_sys != null && _sys.HasLifeSupport && _sys.LsSeverity >= 2)
            {
                tag = "LOW LS";
            }
            else if (_sys != null && (_sys.EcFrac < 0.12f || (_sys.EcTteSec > 0.0 && _sys.EcTteSec < 300.0)))
            {
                tag = "LOW EC";
                fg = VectorResources.Amber;
                fill = VectorResources.AmberFill;
            }
            else if (v.Connection != null && !v.Connection.IsConnected && v.GetCrewCount() == 0)
            {
                tag = "NO COMM";
                fg = VectorResources.Amber;
                fill = VectorResources.AmberFill;
            }

            bool show = tag != null;
            if (_alertBg.gameObject.activeSelf != show)
                _alertBg.gameObject.SetActive(show);
            if (!show) return;

            if (_alertBg.FillColor != fill || _alertBg.BorderColor != fg)
            {
                _alertBg.FillColor = fill;
                _alertBg.BorderColor = fg;
                _alertBg.SetVerticesDirty();
            }
            _alertLbl.text = tag;
            _alertLbl.color = fg;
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
            if (_wingTab == 0) UpdateWingSys(v);
            else if (_wingTab == 1) UpdateWingLs();
            else UpdateWingRes(v);
        }

        private void UpdateWingSys(Vessel v)
        {
            _sysVisible[0] = _sys != null && _sys.HasSolars;
            _sysVisible[1] = _sh != null && _sh.HasRadiators;
            _sysVisible[2] = _sys != null && _sys.HasCryo;
            _sysVisible[3] = _sys != null && _sys.HasFuelCells;
            _sysVisible[4] = _sh != null && _sh.HasReactors;
            _sysVisible[5] = _sys != null && _sys.HasAntennas;

            int mask = 0;
            for (int i = 0; i < SysBtnCount; i++)
                if (_sysVisible[i]) mask |= (1 << i);

            if (mask != _lastSysVisMask)
            {
                _lastSysVisMask = mask;
                int slot = 0;
                for (int i = 0; i < SysBtnCount; i++)
                {
                    _sysBgs[i].gameObject.SetActive(_sysVisible[i]);
                    if (!_sysVisible[i]) continue;
                    int col = slot % 2;
                    int row = slot / 2;
                    VectorResources.SetTopLeft(_sysBgs[i].rectTransform, 6f + col * 108f, 5f + row * 21f, 104f, 18f);
                    slot++;
                }
                int rows = (slot + 1) / 2;
                float seamY = rows > 0 ? (7f + rows * 21f) : 4f;
                _sysMidSeam.gameObject.SetActive(rows > 0);
                VectorResources.SetTopLeft(_sysMidSeam.rectTransform, 0f, seamY, 224f, 1f);
                float lowY = rows > 0 ? seamY + 4f : 4f;
                float lowH = Mathf.Max(48f, 146f - lowY);
                VectorResources.SetTopLeft(_shLoopsHostGo.GetComponent<RectTransform>(), 6f, lowY, 212f, lowH);
                VectorResources.SetTopLeft(_chemSumHostGo.GetComponent<RectTransform>(), 0f, lowY, 224f, lowH);
            }

            // Update hardware toggle styles
            if (_sysVisible[0])
            {
                bool on = _sys.SolarsExtended;
                if (on && _sys.SolarOutputEcSec >= 0.1)
                {
                    _fmt.Clear(); _fmt.Append("SOL +"); _fmt.AppendFixed(_sys.SolarOutputEcSec, 1); _fmt.Commit(_sysLbls[0]);
                }
                else _sysLbls[0].text = on ? "SOLAR EXT" : "SOLAR RET";
                VectorResources.SetButtonStyle(_sysBgs[0], _sysLbls[0],
                    on ? VectorResources.OkFill : VectorResources.Surface1,
                    on ? VectorResources.Ok : VectorResources.Line,
                    on ? VectorResources.Ok : VectorResources.FgMuted);
            }
            if (_sysVisible[1])
            {
                bool on = _sh.RadiatorsActive;
                _sysLbls[1].text = on ? "RAD ON" : "RAD OFF";
                VectorResources.SetButtonStyle(_sysBgs[1], _sysLbls[1],
                    on ? VectorResources.OkFill : VectorResources.Surface1,
                    on ? VectorResources.Ok : VectorResources.Line,
                    on ? VectorResources.Ok : VectorResources.FgMuted);
            }
            if (_sysVisible[2])
            {
                bool boil = _sys.CryoBoiloffActive;
                bool on = _sys.CryoCoolingOn;
                _sysLbls[2].text = boil ? "CRYO BOIL!" : (on ? "CRYO COOL" : "CRYO OFF");
                Color fg = boil ? VectorResources.Amber : (on ? VectorResources.Accent : VectorResources.FgMuted);
                Color fill = boil ? VectorResources.AmberFill : (on ? VectorResources.AccentFill : VectorResources.Surface1);
                VectorResources.SetButtonStyle(_sysBgs[2], _sysLbls[2], fill, boil || on ? fg : VectorResources.Line, fg);
            }
            if (_sysVisible[3])
            {
                bool on = _sys.FuelCellsActive;
                _sysLbls[3].text = on ? "CELL ON" : "CELL OFF";
                VectorResources.SetButtonStyle(_sysBgs[3], _sysLbls[3],
                    on ? VectorResources.OkFill : VectorResources.Surface1,
                    on ? VectorResources.Ok : VectorResources.Line,
                    on ? VectorResources.Ok : VectorResources.FgMuted);
            }
            if (_sysVisible[4])
            {
                bool on = _sh.ReactorsActive;
                bool hot = _sh.HasOverheat;
                _sysLbls[4].text = on ? (hot ? "SCRAM!" : "RX ON") : "RX OFF";
                Color fg = on ? (hot ? VectorResources.Danger : VectorResources.Ok) : VectorResources.FgMuted;
                Color fill = on ? (hot ? VectorResources.DangerFill : VectorResources.OkFill) : VectorResources.Surface1;
                VectorResources.SetButtonStyle(_sysBgs[4], _sysLbls[4], fill, on ? fg : VectorResources.Line, fg);
            }
            if (_sysVisible[5])
            {
                bool on = _sys.AntennasExtended;
                _sysLbls[5].text = on ? "ANT EXT" : "ANT RET";
                VectorResources.SetButtonStyle(_sysBgs[5], _sysLbls[5],
                    on ? VectorResources.AccentFill : VectorResources.Surface1,
                    on ? VectorResources.Accent : VectorResources.Line,
                    on ? VectorResources.Accent : VectorResources.FgMuted);
            }

            // Lower area: SystemHeat loops OR Power/Thermal summary
            bool hasLoops = _sh != null && _sh.HasLoops;
            _shLoopsHostGo.SetActive(hasLoops);
            _chemSumHostGo.SetActive(!hasLoops);

            if (hasLoops)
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
            }
            else if (_sys != null)
            {
                _fmt.Clear(); _fmt.Append('+'); _fmt.AppendFixed(_sys.EcProd, 1); _fmt.Append("/s"); _fmt.Commit(_sumProdVal);
                _sumProdVal.color = _sys.EcProd > 0.05 ? VectorResources.Ok : VectorResources.FgMuted;

                _fmt.Clear(); _fmt.AppendFixed(_sys.EcCons, 1); _fmt.Append("/s"); _fmt.Commit(_sumConsVal);
                _sumConsVal.color = _sys.EcCons < -0.05 ? VectorResources.Amber : VectorResources.FgMuted;

                _fmt.Clear(); _fmt.AppendFixed(v.solarFlux, 0, true); _fmt.Append(" W/m²"); _fmt.Commit(_sumSolarVal);
                _sumSolarVal.color = v.solarFlux > 10.0 ? VectorResources.Fg : VectorResources.FgMuted;

                _fmt.Clear(); _fmt.AppendFixed(_sys.MaxSkinTemp, 0); _fmt.Append(" K"); _fmt.Commit(_sumSkinVal);
                _sumSkinVal.color = _sys.MaxSkinRatio > 0.75 ? VectorResources.Danger : (_sys.MaxSkinRatio > 0.45 ? VectorResources.Amber : VectorResources.Fg);
            }
        }

        private void UpdateWingLs()
        {
            if (_sys == null || !_sys.HasLifeSupport) return;

            _fmt.Clear(); _fmt.Append("CREW · "); _fmt.AppendInt(_sys.CrewCount); _fmt.Commit(_lsCrewHdr);

            UpdateLsConsumableRow(0, _sys.FoodAmt, _sys.FoodMax, _sys.FoodSec);
            UpdateLsConsumableRow(1, _sys.WaterAmt, _sys.WaterMax, _sys.WaterSec);
            UpdateLsConsumableRow(2, _sys.O2Amt, _sys.O2Max, _sys.O2Sec);

            UpdateLsWasteRow(0, _sys.Co2Frac);
            UpdateLsWasteRow(1, _sys.WasteFrac);
            UpdateLsWasteRow(2, _sys.WasteWFrac);
        }

        private void UpdateLsConsumableRow(int idx, double amt, double max, double sec)
        {
            float frac = max > 1e-4 ? Mathf.Clamp01((float)(amt / max)) : 0f;
            Color col = sec < 10800.0 ? VectorResources.Danger : (sec < 86400.0 ? VectorResources.Amber : VectorResources.Ok);
            _lsConsBars[idx].ProgressEnd = frac;
            _lsConsBars[idx].ProgressColor = col;
            _lsConsBars[idx].SetVerticesDirty();

            _fmt.Clear();
            AppendShortTime(sec);
            _fmt.Commit(_lsConsVals[idx]);
            _lsConsVals[idx].color = col;
        }

        private void UpdateLsWasteRow(int idx, float frac)
        {
            Color col = frac > 0.95f ? VectorResources.Danger : (frac > 0.85f ? VectorResources.Amber : VectorResources.Fg2);
            _lsWstBars[idx].ProgressEnd = frac;
            _lsWstBars[idx].ProgressColor = col;
            _lsWstBars[idx].SetVerticesDirty();

            _fmt.Clear();
            _fmt.AppendInt((long)Math.Round(frac * 100.0));
            _fmt.Append('%');
            _fmt.Commit(_lsWstVals[idx]);
            _lsWstVals[idx].color = col;
        }

        private void UpdateWingRes(Vessel v)
        {
            if (_resListDirty)
            {
                RebuildWingResourceList(v);
                _resListDirty = false;
            }

            for (int i = 0; i < _resRows.Count; i++)
            {
                var r = _resRows[i];
                QueryResource(v, r.ResId, out double amt, out double max, out bool unlocked);
                float frac = max > 1e-5 ? Mathf.Clamp01((float)(amt / max)) : 0f;
                r.Bar.ProgressEnd = frac;
                r.Bar.ProgressColor = !unlocked ? VectorResources.FgDim : (frac < 0.12f ? VectorResources.Danger : ResourceColor(r.Code));
                r.Bar.SetVerticesDirty();

                _fmt.Clear();
                FormatCompactAmount(amt);
                _fmt.Commit(r.ValLbl);
                r.ValLbl.color = unlocked ? VectorResources.Fg : VectorResources.FgDim;

                r.LockDot.FillColor = unlocked ? VectorResources.Ok : VectorResources.Danger;
                r.LockDot.SetVerticesDirty();

                bool pinned = _cfg != null && _cfg.PinnedResources.Contains(r.Name);
                r.PinBg.Glyph = pinned ? VectorGlyphType.StarFilled : VectorGlyphType.StarOutline;
                r.PinBg.GlyphColor = pinned ? VectorResources.Amber : VectorResources.FgDim;
                r.PinBg.SetVerticesDirty();
            }
        }

        private void RebuildWingResourceList(Vessel v)
        {
            for (int i = _resContent.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(_resContent.GetChild(i).gameObject);
            _resRows.Clear();

            if (v?.Parts == null) return;
            var seen = new HashSet<int>();
            var ordered = new List<PartResourceDefinition>();
            bool hasJet = _sys != null && _sys.HasJetEngine;

            for (int i = 0; i < v.Parts.Count; i++)
            {
                Part p = v.Parts[i];
                if (p?.Resources == null) continue;
                for (int j = 0; j < p.Resources.Count; j++)
                {
                    PartResource pr = p.Resources[j];
                    if (pr?.info == null || pr.maxAmount <= 1e-4) continue;
                    if (pr.info.name == "IntakeAir" && !hasJet) continue;
                    if (seen.Add(pr.info.id)) ordered.Add(pr.info);
                }
            }

            // Priority sort: Propellants (0) -> Power/Nuclear (1) -> Life Support (2) -> Waste/Other (3)
            ordered.Sort((a, b) =>
            {
                int pa = ResourcePriority(a.name);
                int pb = ResourcePriority(b.name);
                return pa != pb ? pa.CompareTo(pb) : string.CompareOrdinal(a.name, b.name);
            });

            for (int i = 0; i < ordered.Count; i++)
            {
                PartResourceDefinition def = ordered[i];
                int resId = def.id;
                string resName = def.name;
                string code = VesselSystemsBridge.ShortCode(resName);

                var row = VectorResources.CreatePanel("WRes_" + code, _resContent, Color.clear, Color.clear, 0f, false);
                var le = row.gameObject.AddComponent<LayoutElement>();
                le.preferredHeight = 18f;

                // Pin-to-Core star toggle
                VectorResources.CreateButton("Pin", row.transform, "", 8f, () => TogglePinResource(resName), out var pinBg, out var pinLbl);
                VectorResources.SetButtonStyle(pinBg, pinLbl, Color.clear, Color.clear, Color.clear);
                VectorResources.SetTopLeft(pinBg.rectTransform, 0f, 1f, 16f, 16f);

                var codeLbl = VectorResources.CreateText("C", row.transform, code, 7.4f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
                VectorResources.SetTopLeft(codeLbl.rectTransform, 18f, 0f, 34f, 18f);

                var bar = VectorResources.CreatePanel("B", row.transform, new Color(1f, 1f, 1f, 0.08f), Color.clear, 0f);
                bar.UseProgressFill = true;
                bar.ProgressStart = 0f;
                VectorResources.SetTopLeft(bar.rectTransform, 54f, 7f, 74f, 4f);

                var valLbl = VectorResources.CreateText("V", row.transform, "0", 7.8f, VectorResources.Fg, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
                VectorResources.SetTopLeft(valLbl.rectTransform, 130f, 0f, 58f, 18f);

                // Dedicated clickable Flow-Lock dot (prevents accidental global tank locking!)
                VectorResources.CreateButton("Lock", row.transform, "", 6f, () => ToggleResourceFlowLock(resId), out var lockBtn, out var lockLbl);
                VectorResources.SetButtonStyle(lockBtn, lockLbl, Color.clear, Color.clear, Color.clear);
                VectorResources.SetTopLeft(lockBtn.rectTransform, 190f, 1f, 16f, 16f);
                var lockDot = VectorResources.CreatePanel("LDot", lockBtn.transform, VectorResources.Ok, Color.clear, 0f);
                VectorResources.SetTopLeft(lockDot.rectTransform, 5f, 5f, 6f, 6f);

                _resRows.Add(new ResListRow
                {
                    ResId = resId,
                    Name = resName,
                    Code = code,
                    PinBg = pinBg,
                    Bar = bar,
                    ValLbl = valLbl,
                    LockDot = lockDot
                });
            }
        }

        private void TogglePinResource(string resName)
        {
            if (_cfg == null || string.IsNullOrEmpty(resName)) return;
            int idx = _cfg.PinnedResources.IndexOf(resName);
            if (idx >= 0) _cfg.PinnedResources.RemoveAt(idx);
            else
            {
                if (_cfg.PinnedResources.Count >= 2) _cfg.PinnedResources.RemoveAt(0);
                _cfg.PinnedResources.Add(resName);
            }
            _cfg.SaveAll();
            _lastVitalActiveCount = -1;
            _nextPoll = 0f;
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

                var valLbl = VectorResources.CreateText("Val", bg.transform, "--", 8.2f, VectorResources.Ok, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
                VectorResources.SetTopLeft(valLbl.rectTransform, 50f, 1f, 150f, 16f);

                _loopRows.Add(new LoopRow { Bg = bg, Dot = dot, IdLbl = idLbl, ValLbl = valLbl });
            }
        }

        private static void QueryResource(Vessel v, int resId, out double amt, out double max, out bool anyUnlocked)
        {
            amt = 0.0; max = 0.0; anyUnlocked = false;
            if (v?.Parts == null) return;
            for (int i = 0; i < v.Parts.Count; i++)
            {
                PartResource pr = v.Parts[i]?.Resources?.Get(resId);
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
            _nextPoll = 0f;
        }

        private void AppendShortTime(double sec)
        {
            if (double.IsNaN(sec) || double.IsInfinity(sec) || sec <= 0.0) { _fmt.Append("0s"); return; }
            if (sec >= 31536000.0) { _fmt.AppendFixed(sec / 31536000.0, 1); _fmt.Append('y'); return; }
            if (sec >= 86400.0)
            {
                long d = (long)(sec / 86400.0);
                long h = (long)((sec % 86400.0) / 3600.0);
                _fmt.AppendInt(d); _fmt.Append('d');
                if (d < 10 && h > 0) { _fmt.AppendInt(h); _fmt.Append('h'); }
                return;
            }
            if (sec >= 3600.0)
            {
                long h = (long)(sec / 3600.0);
                long m = (long)((sec % 3600.0) / 60.0);
                _fmt.AppendInt(h); _fmt.Append('h');
                if (m > 0) { _fmt.AppendInt(m); _fmt.Append('m'); }
                return;
            }
            if (sec >= 60.0)
            {
                _fmt.AppendInt((long)(sec / 60.0)); _fmt.Append('m');
                return;
            }
            _fmt.AppendInt((long)sec); _fmt.Append('s');
        }

        private void FormatCompactAmount(double val)
        {
            if (val >= 1e6) { _fmt.AppendFixed(val / 1e6, 1); _fmt.Append('M'); }
            else if (val >= 1e4) { _fmt.AppendFixed(val / 1e3, 1); _fmt.Append('k'); }
            else _fmt.AppendFixed(val, 0, true);
        }

        private static int ResourcePriority(string name)
        {
            switch (name)
            {
                case "LqdHydrogen":
                case "LqdMethane":
                case "LiquidFuel":
                case "Oxidizer":
                case "LqdOxygen":
                case "Kerosene":
                case "SolidFuel":
                case "MonoPropellant":
                case "XenonGas":
                case "ArgonGas":
                case "Lithium":
                case "LqdDeuterium":
                case "LqdHe3":
                case "Antimatter":
                case "FusionPellets":
                case "FissionPellets":
                    return 0;
                case "ElectricCharge":
                case "EnrichedUranium":
                    return 1;
                case "Food":
                case "Water":
                case "Oxygen":
                    return 2;
                case "Ablator":
                case "Ore":
                    return 3;
                default:
                    return 4; // CO2, Waste, WasteWater, DepletedFuel, etc.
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
                case "MONO":
                case "RCS": return VectorResources.Fg2;
                case "XE":
                case "AR":
                case "AM":
                case "HE3":
                case "D2": return VectorResources.Normal;
                case "U235":
                case "FOOD":
                case "H2O":
                case "O2": return VectorResources.Ok;
                default: return VectorResources.Fg2;
            }
        }
    }
}
