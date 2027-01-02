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
    /// Top-Right Corner (Lower): SHIP &amp; CREW (148 px slim unified column matching FLIGHT DATA &amp; MANEUVER &amp; ΔV):
    /// - Tier 1 (Essential, dynamic height 32..182 px):
    ///   * Header: Standard downward-expand chevron, 4-bar CommNet + %, smart Master Caution Pill (inline on probes,
    ///     or full-width 16 px sub-banner when both Crew Pill and Caution are active), and clickable Crew Pill (3/3, hidden on probes).
    ///   * Stacked Bar-Under-Row Vital Bars (132 px full-width 2 px bars matching MANEUVER &amp; ΔV -> zero text truncation!).
    /// - Tier 2 (Expand Down, 148x224 — exact core width): Unified 4-Tab Detail Drawer (SYS | LS | CREW | RES).
    /// - Tier 3 (Popup, 310x214): Crew Pod Transfer Modal (XFR).
    /// </summary>
    public sealed class ResourcesWidget
    {
        public WidgetFrame Frame { get; }

        private const float DrawerW = VectorResources.TopRightW; // 148 (matches core module width)
        private const float DrawerH = 224f;

        private readonly VectorHudSettings _cfg;
        private readonly SystemHeatBridge _sh;
        private readonly VesselSystemsBridge _sys;
        private readonly ZeroAllocFormatter _fmt = new ZeroAllocFormatter(48);

        // Header elements
        private VectorRectGraphic _wingBtnBg, _sigBars, _alertBg, _crewPillBg;
        private TextMeshProUGUI _sigLbl, _alertLbl, _crewPillLbl;
        private RectTransform _vitalHostRt;

        // Pre-allocated Core Vital Rows (0 B/frame GC, zero scroll, dynamic height!)
        private const int MaxVitalSlots = 6;
        private readonly VitalRowUi[] _vitals = new VitalRowUi[MaxVitalSlots];
        private int _lastVitalActiveCount = -1;
        private bool _lastHasAlertBanner;

        private sealed class VitalRowUi
        {
            public GameObject Root;
            public RectTransform Rt;
            public TextMeshProUGUI CodeLbl;
            public VectorRectGraphic Bar;
            public TextMeshProUGUI ValLbl;
        }

        // Expand Drawer (4 tabs: 0=SYS, 1=LS, 2=CREW, 3=RES)
        private readonly VectorRectGraphic[] _wTabBgs = new VectorRectGraphic[4];
        private readonly TextMeshProUGUI[] _wTabLbls = new TextMeshProUGUI[4];
        private readonly GameObject[] _wPanes = new GameObject[4];
        private int _wingTab;
        private int _lastTabVisMask = -1;

        // Tab 0: SYS (6 dynamic 1-click hardware toggles + HeatLoops or Power summary)
        private const int SysBtnCount = 6; // 0=SOLAR, 1=RAD, 2=CRYO, 3=CELL, 4=RX, 5=ANT
        private readonly VectorRectGraphic[] _sysBgs = new VectorRectGraphic[SysBtnCount];
        private readonly TextMeshProUGUI[] _sysLbls = new TextMeshProUGUI[SysBtnCount];
        private readonly bool[] _sysVisible = new bool[SysBtnCount];
        private int _lastSysVisMask = -1;

        private GameObject _shLoopsHostGo, _chemSumHostGo;
        private RectTransform _loopContent;
        private readonly List<LoopRow> _loopRows = new List<LoopRow>();
        private int _lastLoopCount = -1;
        private TextMeshProUGUI _sumProdVal, _sumConsVal, _sumSolarVal, _sumSkinVal;

        // Tab 1: LS (TAC-LS breakdown)
        private readonly VectorRectGraphic[] _lsConsBars = new VectorRectGraphic[3];
        private readonly TextMeshProUGUI[] _lsConsVals = new TextMeshProUGUI[3];
        private readonly VectorRectGraphic[] _lsWstBars = new VectorRectGraphic[3];
        private readonly TextMeshProUGUI[] _lsWstVals = new TextMeshProUGUI[3];
        private TextMeshProUGUI _lsCrewHdr;

        // Tab 2: CREW (Integrated Crew Indicator + Roster + Pod Transfer Modal)
        private TextMeshProUGUI _crewSummaryLbl, _crewCtrlLbl;
        private VectorRectGraphic _crewCtrlBg;
        private readonly VectorRectGraphic[] _seatPipBgs = new VectorRectGraphic[8];
        private readonly TextMeshProUGUI[] _seatPipLbls = new TextMeshProUGUI[8];
        private RectTransform _rosterContent;
        private PopupFrame _xfrPopup;
        private TextMeshProUGUI _xfrHeader;
        private RectTransform _xfrContent;
        private int _lastCrewHash = -1;

        // Tab 3: RES (Smart grouped resource list + Pin-to-Core + Flow-Lock)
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

        private Guid _lastVesselId;
        private int _lastPartCount = -1;
        private float _nextPoll;
        private bool _resListDirty = true;

        public ResourcesWidget(Transform canvasRoot, VectorHudSettings cfg, SystemHeatBridge sh, VesselSystemsBridge sys)
        {
            _cfg = cfg;
            _sh = sh;
            _sys = sys;

            Frame = WidgetFrame.Create(
                "resources", canvasRoot,
                CornerAnchor.TopRight,
                VectorResources.TopRightW, 96f,
                WingExpandDir.Down, 0f, DrawerH, wingAlignEnd: false);
            Frame.OnWingOpenChanged += _ => UpdateWingToggleVisual();

            BuildCore();
            BuildDrawer();
            BuildTransferPopup(canvasRoot);
            SwitchWingTab(0);
            UpdateWingToggleVisual();
        }

        private void BuildCore()
        {
            Transform root = Frame.ContentRect;
            float w = VectorResources.TopRightW; // 148 (matches FLIGHT DATA & MANEUVER & ΔV)

            // Standard 18x18 pure-vector downward expand chevron (exact vertical alignment with Flight Data chevron above!)
            VectorResources.CreateExpandButton("ResWingBtn", root, VectorGlyphType.ChevronDown, ToggleWing, out _wingBtnBg);
            VectorResources.SetTopLeft(_wingBtnBg.rectTransform, 6f, 6f, 18f, 18f);

            // 4-bar CommNet signal + % (expands to "% DSN" when right slot is free)
            _sigBars = VectorResources.CreatePanel("SigBars", root, Color.clear, Color.clear, 0f);
            _sigBars.UseSignalBars = true;
            _sigBars.SignalLitBars = 4;
            VectorResources.SetTopLeft(_sigBars.rectTransform, 27f, 9f, 12f, 12f);

            _sigLbl = VectorResources.CreateText("SigLbl", root, "100%", 7.6f, VectorResources.Ok, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(_sigLbl.rectTransform, 42f, 6f, 46f, 18f);

            // Priority Master Caution Pill (inline on probes, or full-width 16 px sub-banner when crew pill also shown)
            _alertBg = VectorResources.CreatePanel("AlertPill", root, VectorResources.DangerFill, Color.clear, 0f);
            VectorResources.SetTopLeft(_alertBg.rectTransform, 88f, 6f, 52f, 18f);
            _alertLbl = VectorResources.CreateText("AlertLbl", _alertBg.transform, "HOT!", 7.2f, VectorResources.Danger, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.Stretch(_alertLbl.rectTransform);
            _alertBg.gameObject.SetActive(false);

            // Compact Clickable Crew Pill (e.g. "3/3" — auto-hidden on unmanned probes! Opens CREW tab directly)
            VectorResources.CreateButton("CrewPill", root, "0/0", 7.6f, OpenCrewTab, out _crewPillBg, out _crewPillLbl);
            VectorResources.SetButtonStyle(_crewPillBg, _crewPillLbl, VectorResources.Surface1, Color.clear, VectorResources.Fg2);
            VectorResources.SetTopLeft(_crewPillBg.rectTransform, w - 42f, 6f, 34f, 18f);
            _crewPillBg.gameObject.SetActive(false);

            var hostGo = VectorResources.CreateUIObject("VitalHost", root);
            _vitalHostRt = hostGo.GetComponent<RectTransform>();
            VectorResources.SetTopLeft(_vitalHostRt, 8f, 28f, w - 16f, 132f);

            for (int i = 0; i < MaxVitalSlots; i++)
            {
                var rowGo = VectorResources.CreateUIObject("Vital_" + i, _vitalHostRt);
                var rt = rowGo.GetComponent<RectTransform>();

                var code = VectorResources.CreateText("C", rowGo.transform, "PWR", 7.4f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
                var bar = VectorResources.CreatePanel("B", rowGo.transform, new Color(1f, 1f, 1f, 0.10f), Color.clear, 0f);
                bar.UseProgressFill = true;
                bar.ProgressStart = 0f;
                var val = VectorResources.CreateText("V", rowGo.transform, "--", 8.2f, VectorResources.Fg, TextAlignmentOptions.MidlineRight, FontStyles.Bold, true);

                rowGo.SetActive(false);
                _vitals[i] = new VitalRowUi { Root = rowGo, Rt = rt, CodeLbl = code, Bar = bar, ValLbl = val };
            }
        }

        private void BuildDrawer()
        {
            Transform w = Frame.WingRect;

            // Header Tabs: SYS | LS | CREW | RES (148 px width -> 132 px inner span)
            string[] tabNames = { "SYS", "LS", "CREW", "RES" };
            float[] tabWidths = { 31f, 26f, 38f, 31f };
            float tx = 8f;
            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                VectorResources.CreateButton("WTab_" + tabNames[i], w, tabNames[i], 6.9f, () => SwitchWingTab(idx), out _wTabBgs[i], out _wTabLbls[i]);
                VectorResources.SetTopLeft(_wTabBgs[i].rectTransform, tx, 6f, tabWidths[i], 18f);
                tx += tabWidths[i] + 2f;
            }

            for (int i = 0; i < 4; i++)
            {
                _wPanes[i] = VectorResources.CreateUIObject("WPane_" + i, w);
                VectorResources.SetTopLeft(_wPanes[i].GetComponent<RectTransform>(), 0f, 28f, DrawerW, DrawerH - 28f);
            }

            BuildWingSysPane(_wPanes[0].transform);
            BuildWingLsPane(_wPanes[1].transform);
            BuildWingCrewPane(_wPanes[2].transform);
            BuildWingResPane(_wPanes[3].transform);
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
                VectorResources.CreateButton("Sys_" + labels[i], p, labels[i], 7.0f, () =>
                {
                    actions[idx]?.Invoke();
                    _nextPoll = 0f;
                }, out _sysBgs[i], out _sysLbls[i]);
                _sysBgs[i].gameObject.SetActive(false);
            }

            _shLoopsHostGo = VectorResources.CreateUIObject("ShLoopsHost", p);
            VectorResources.SetTopLeft(_shLoopsHostGo.GetComponent<RectTransform>(), 8f, 74f, DrawerW - 16f, 116f);
            PopupFrame.CreateOverlayScrollView(_shLoopsHostGo.transform, out _loopContent);

            _chemSumHostGo = VectorResources.CreateUIObject("ChemSumHost", p);
            VectorResources.SetTopLeft(_chemSumHostGo.GetComponent<RectTransform>(), 0f, 74f, DrawerW, 116f);
            BuildSummaryRow(_chemSumHostGo.transform, "EC PROD",  2f, out _sumProdVal);
            BuildSummaryRow(_chemSumHostGo.transform, "EC CONS", 22f, out _sumConsVal);
            BuildSummaryRow(_chemSumHostGo.transform, "SOLAR",   42f, out _sumSolarVal);
            BuildSummaryRow(_chemSumHostGo.transform, "MAX SKIN",62f, out _sumSkinVal);
        }

        private void BuildWingLsPane(Transform p)
        {
            float innerW = DrawerW - 16f; // 132 px (matches core vitals)
            _lsCrewHdr = VectorResources.CreateText("LsCrew", p, "CREW · 0", 7.4f, VectorResources.Accent, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(_lsCrewHdr.rectTransform, 8f, 2f, innerW, 14f);

            // Stacked Bar-Under-Row Consumables (132 px full-width 3 px bars)
            string[] cLabels = { "FOOD", "WATER", "OXYGEN" };
            Color[] cCols = { VectorResources.Ok, VectorResources.Accent, VectorResources.Fg };
            for (int i = 0; i < 3; i++)
            {
                float y = 20f + i * 24f;
                var k = VectorResources.CreateText("LCK_" + i, p, cLabels[i], 7.2f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
                VectorResources.SetTopLeft(k.rectTransform, 8f, y, 52f, 14f);

                _lsConsVals[i] = VectorResources.CreateText("LCV_" + i, p, "--", 8.0f, VectorResources.Fg, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
                VectorResources.SetTopLeft(_lsConsVals[i].rectTransform, 60f, y, innerW - 52f, 14f);

                var bar = VectorResources.CreatePanel("LCB_" + i, p, new Color(1f, 1f, 1f, 0.08f), Color.clear, 0f);
                bar.UseProgressFill = true;
                bar.ProgressStart = 0f;
                bar.ProgressColor = cCols[i];
                VectorResources.SetTopLeft(bar.rectTransform, 8f, y + 16f, innerW, 3f);
                _lsConsBars[i] = bar;
            }

            // Stacked Bar-Under-Row Waste (132 px full-width 3 px bars)
            string[] wLabels = { "CO2", "WASTE", "W-H2O" };
            for (int i = 0; i < 3; i++)
            {
                float y = 100f + i * 24f;
                var k = VectorResources.CreateText("LWK_" + i, p, wLabels[i], 7.2f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
                VectorResources.SetTopLeft(k.rectTransform, 8f, y, 56f, 14f);

                _lsWstVals[i] = VectorResources.CreateText("LWV_" + i, p, "0%", 8.0f, VectorResources.Fg2, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
                VectorResources.SetTopLeft(_lsWstVals[i].rectTransform, 64f, y, innerW - 56f, 14f);

                var bar = VectorResources.CreatePanel("LWB_" + i, p, new Color(1f, 1f, 1f, 0.08f), Color.clear, 0f);
                bar.UseProgressFill = true;
                bar.ProgressStart = 0f;
                bar.ProgressColor = VectorResources.Fg2;
                VectorResources.SetTopLeft(bar.rectTransform, 8f, y + 16f, innerW, 3f);
                _lsWstBars[i] = bar;
            }
        }

        private void BuildWingCrewPane(Transform p)
        {
            // Row 1: Occupancy + Control Authority pill (148 px width)
            _crewSummaryLbl = VectorResources.CreateText("CrewSum", p, "0/0", 8.2f, VectorResources.Fg, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(_crewSummaryLbl.rectTransform, 8f, 2f, 56f, 16f);

            _crewCtrlBg = VectorResources.CreatePanel("CtrlPill", p, VectorResources.OkFill, Color.clear, 0f);
            VectorResources.SetTopLeft(_crewCtrlBg.rectTransform, DrawerW - 66f, 2f, 58f, 16f);
            _crewCtrlLbl = VectorResources.CreateText("CtrlLbl", _crewCtrlBg.transform, "FULL", 7.0f, VectorResources.Ok, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.Stretch(_crewCtrlLbl.rectTransform);

            // Row 2: 8 inline seat pips spanning exact 132 px inner width (x = 8..140)
            for (int i = 0; i < 8; i++)
            {
                _seatPipBgs[i] = VectorResources.CreatePanel("SeatPip_" + i, p, VectorResources.WellBg, Color.clear, 0f);
                VectorResources.SetTopLeft(_seatPipBgs[i].rectTransform, Mathf.Round(8f + i * 16.85f), 21f, 14f, 14f);
                _seatPipLbls[i] = VectorResources.CreateText("L", _seatPipBgs[i].transform, "", 6.8f, VectorResources.FgDim, TextAlignmentOptions.Center, FontStyles.Bold);
                VectorResources.Stretch(_seatPipLbls[i].rectTransform);
            }

            var host = VectorResources.CreateUIObject("RosterScroll", p);
            VectorResources.SetTopLeft(host.GetComponent<RectTransform>(), 8f, 40f, DrawerW - 16f, 150f);
            PopupFrame.CreateOverlayScrollView(host.transform, out _rosterContent);
        }

        private void BuildWingResPane(Transform p)
        {
            var hint = VectorResources.CreateText("ResHint", p, "STAR: PIN · DOT: FLOW", 6.5f, VectorResources.FgDim, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(hint.rectTransform, 8f, 2f, DrawerW - 16f, 12f);

            var host = VectorResources.CreateUIObject("ResScroll", p);
            VectorResources.SetTopLeft(host.GetComponent<RectTransform>(), 8f, 16f, DrawerW - 16f, 174f);
            PopupFrame.CreateOverlayScrollView(host.transform, out _resContent);
        }

        private void BuildTransferPopup(Transform canvasRoot)
        {
            _xfrPopup = PopupFrame.Create("CrewTransfer", canvasRoot, 310f, 214f, 26f, 26f);
            _xfrHeader = VectorResources.CreateText("XfrTitle", _xfrPopup.HeaderRect, "TRANSFER", 8.5f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(_xfrHeader.rectTransform, 10f, 6f, 260f, 14f);

            PopupFrame.CreateOverlayScrollView(_xfrPopup.BodyRect, out _xfrContent);

            VectorResources.CreateButton("XfrCancel", _xfrPopup.FooterRect, "CLOSE", 8f, () => _xfrPopup.Hide(), out var cBg, out _);
            VectorResources.SetTopLeft(cBg.rectTransform, 250f, 4f, 52f, 18f);
        }

        private static void BuildSummaryRow(Transform parent, string key, float y, out TextMeshProUGUI val)
        {
            var k = VectorResources.CreateText("K_" + key, parent, key, 7.2f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(k.rectTransform, 8f, y, 56f, 18f);
            val = VectorResources.CreateText("V_" + key, parent, "--", 8.0f, VectorResources.Fg, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            VectorResources.SetTopLeft(val.rectTransform, 64f, y, DrawerW - 72f, 18f);
        }

        private void OpenCrewTab()
        {
            if (Frame.IsWingOpen && _wingTab == 2)
            {
                Frame.SetWingOpen(false);
                UpdateWingToggleVisual();
                return;
            }
            SwitchWingTab(2);
            if (!Frame.IsWingOpen)
            {
                Frame.SetWingOpen(true);
                UpdateWingToggleVisual();
            }
            _nextPoll = 0f;
            Vessel v = FlightGlobals.ActiveVessel;
            if (v != null) RefreshCrewTab(v, forceRoster: true);
        }

        private void SwitchWingTab(int tab)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            bool hasLs = _sys != null && _sys.HasLifeSupport;
            bool hasCrew = v != null && v.GetCrewCapacity() > 0;
            if (tab == 1 && !hasLs) tab = 0;
            if (tab == 2 && !hasCrew) tab = 0;

            _wingTab = Mathf.Clamp(tab, 0, 3);
            for (int i = 0; i < 4; i++)
            {
                bool on = i == _wingTab;
                _wPanes[i].SetActive(on);
                VectorResources.SetSegmentedStyle(_wTabBgs[i], _wTabLbls[i], on, VectorResources.AccentFill, VectorResources.Accent);
            }
            if (_wingTab == 2 && v != null) RefreshCrewTab(v, forceRoster: true);
            if (_wingTab == 3 && _resListDirty && v != null)
            {
                RebuildWingResourceList(v);
                _resListDirty = false;
            }
        }

        private void SyncWingTabVisibility(bool hasLs, bool hasCrew)
        {
            int mask = 1 | (hasLs ? 2 : 0) | (hasCrew ? 4 : 0) | 8;
            if (mask == _lastTabVisMask) return;
            _lastTabVisMask = mask;

            int visibleCount = 2 + (hasLs ? 1 : 0) + (hasCrew ? 1 : 0);
            float availW = DrawerW - 16f; // 132 px
            float gap = visibleCount >= 4 ? 2f : (visibleCount == 3 ? 3f : 4f);
            float equalTabW = Mathf.Floor((availW - gap * (visibleCount - 1)) / visibleCount);
            float[] fourTabWidths = { 31f, 26f, 38f, 31f }; // 31+26+38+31 + 6 gap = 132 exact

            float x = 8f;
            for (int i = 0; i < 4; i++)
            {
                bool vis = (mask & (1 << i)) != 0;
                _wTabBgs[i].gameObject.SetActive(vis);
                if (!vis) continue;
                float tabW = visibleCount >= 4 ? fourTabWidths[i] : equalTabW;
                VectorResources.SetTopLeft(_wTabBgs[i].rectTransform, x, 6f, tabW, 18f);
                x += tabW + gap;
            }

            if ((_wingTab == 1 && !hasLs) || (_wingTab == 2 && !hasCrew))
                SwitchWingTab(0);
        }

        private void ToggleWing()
        {
            bool next = !Frame.IsWingOpen;
            Frame.SetWingOpen(next);
            UpdateWingToggleVisual();
            if (next) _nextPoll = 0f;
        }

        private void UpdateWingToggleVisual()
        {
            VectorResources.SetExpandStyle(_wingBtnBg, Frame.IsWingOpen, VectorGlyphType.ChevronDown, VectorGlyphType.ChevronUp);
        }

        private void LayoutVitalRows(int activeCount, bool hasAlertBanner)
        {
            if (activeCount == _lastVitalActiveCount && hasAlertBanner == _lastHasAlertBanner) return;
            _lastVitalActiveCount = activeCount;
            _lastHasAlertBanner = hasAlertBanner;

            int shown = Mathf.Clamp(activeCount, 0, MaxVitalSlots);
            const float pitch = 22f;
            float w = VectorResources.TopRightW - 16f; // 132 (matches ManeuverWidget bar width)
            float vitalTop = hasAlertBanner ? 46f : 28f;

            VectorResources.SetTopLeft(_vitalHostRt, 8f, vitalTop, w, shown * pitch);

            for (int i = 0; i < MaxVitalSlots; i++)
            {
                var v = _vitals[i];
                if (i >= shown)
                {
                    if (v.Root.activeSelf) v.Root.SetActive(false);
                    continue;
                }
                if (!v.Root.activeSelf) v.Root.SetActive(true);

                // Stacked Bar-Under-Row: full 132 px text span (zero clipping) + 2 px full-width bar underneath
                VectorResources.SetTopLeft(v.Rt, 0f, i * pitch, w, pitch);
                VectorResources.SetTopLeft(v.CodeLbl.rectTransform, 0f, 0f, 44f, 14f);
                VectorResources.SetTopLeft(v.ValLbl.rectTransform, 44f, 0f, w - 44f, 14f);
                VectorResources.SetTopLeft(v.Bar.rectTransform, 0f, 16f, w, 2f);
            }

            float targetH = shown > 0 ? (vitalTop + shown * pitch + 4f) : (hasAlertBanner ? 48f : 32f);
            Frame.SetCoreSize(VectorResources.TopRightW, targetH);
        }

        public void MarkDirty()
        {
            _lastPartCount = -1;
            _lastCrewHash = -1;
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
                _lastCrewHash = -1;
                _resListDirty = true;
                _lastSysVisMask = -1;
            }

            bool hasCrewCap = UpdateCrewHeaderPill(v);
            bool hasAlertBanner = UpdateMasterCaution(v, hasCrewCap, out bool hasInlineAlert);
            UpdateCommNet(v, hasCrewCap || hasInlineAlert);
            UpdateCoreVitals(v, hasAlertBanner);

            if (Frame.IsWingOpen)
            {
                SyncWingTabVisibility(_sys != null && _sys.HasLifeSupport, hasCrewCap);
                UpdateWing(v);
            }
        }

        private bool UpdateCrewHeaderPill(Vessel v)
        {
            int cap = v.GetCrewCapacity();
            bool hasCap = cap > 0;
            if (_crewPillBg.gameObject.activeSelf != hasCap)
                _crewPillBg.gameObject.SetActive(hasCap);
            if (!hasCap) return false;

            int count = v.GetCrewCount();
            _fmt.Clear();
            _fmt.AppendInt(count);
            _fmt.Append('/');
            _fmt.AppendInt(cap);
            _fmt.Commit(_crewPillLbl);

            bool crewTabOpen = Frame.IsWingOpen && _wingTab == 2;
            Color txtCol = crewTabOpen ? VectorResources.Accent : (count > 0 ? VectorResources.Fg : VectorResources.FgMuted);
            Color fillCol = crewTabOpen ? VectorResources.AccentFill : VectorResources.Surface1;
            VectorResources.SetButtonStyle(_crewPillBg, _crewPillLbl, fillCol, Color.clear, txtCol);
            return true;
        }

        private void UpdateCoreVitals(Vessel v, bool hasAlertBanner)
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
                    _fmt.AppendFixed(_sys.EcNet, 1, false, true);
                    _fmt.Append(" · ");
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

            // 2. ACTIVE PROPULSION PAIR (+ Cryo BOIL / IMB)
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

            // 3. RCS (only if vessel has RCS thrusters)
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

            // 4. LIFE SUPPORT BOTTLENECK (TAC-LS, crewed vessels only)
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

            // 5. CONTEXT THERMAL / TPS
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

            // 6. USER-PINNED CUSTOM RESOURCES (up to 2)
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

            LayoutVitalRows(idx, hasAlertBanner);
        }

        private bool UpdateMasterCaution(Vessel v, bool crewPillVisible, out bool inlineAlert)
        {
            inlineAlert = false;
            string fullTag = null;
            string shortTag = null;
            Color fg = VectorResources.Danger;
            Color fill = VectorResources.DangerFill;

            if ((_sh != null && _sh.HasOverheat) || (_sys != null && _sys.MaxSkinRatio > 0.78))
            {
                fullTag = "OVERHEAT";
                shortTag = "HOT!";
            }
            else if (_sys != null && _sys.CryoBoiloffActive)
            {
                fullTag = "BOILOFF";
                shortTag = "BOIL";
                fg = VectorResources.Amber;
                fill = VectorResources.AmberFill;
            }
            else if (_sys != null && _sys.HasLifeSupport && _sys.LsSeverity >= 2)
            {
                fullTag = "LOW LS";
                shortTag = "LOW LS";
            }
            else if (_sys != null && (_sys.EcFrac < 0.12f || (_sys.EcTteSec > 0.0 && _sys.EcTteSec < 300.0)))
            {
                fullTag = "LOW EC";
                shortTag = "LOW EC";
                fg = VectorResources.Amber;
                fill = VectorResources.AmberFill;
            }
            else if (v.Connection != null && !v.Connection.IsConnected && v.GetCrewCount() == 0)
            {
                fullTag = "NO COMM";
                shortTag = "NO COM";
                fg = VectorResources.Amber;
                fill = VectorResources.AmberFill;
            }

            bool show = fullTag != null;
            if (_alertBg.gameObject.activeSelf != show)
                _alertBg.gameObject.SetActive(show);
            if (!show) return false;

            // On crewed vessels, keep 3/3 Crew Pill in header & drop alert cleanly into a 16 px full-width sub-banner.
            // On unmanned probes, sit inline on the right of the header (0 px extra height!).
            bool useSubBanner = crewPillVisible;
            if (useSubBanner)
            {
                VectorResources.SetTopLeft(_alertBg.rectTransform, 8f, 26f, VectorResources.TopRightW - 16f, 16f);
                _alertLbl.text = fullTag;
            }
            else
            {
                inlineAlert = true;
                VectorResources.SetTopLeft(_alertBg.rectTransform, VectorResources.TopRightW - 60f, 6f, 52f, 18f);
                _alertLbl.text = shortTag;
            }

            if (_alertBg.FillColor != fill || _alertBg.BorderColor != Color.clear)
            {
                _alertBg.FillColor = fill;
                _alertBg.BorderColor = Color.clear;
                _alertBg.SetVerticesDirty();
            }
            _alertLbl.color = fg;
            return useSubBanner;
        }

        private void UpdateCommNet(Vessel v, bool compactHeader)
        {
            VectorResources.SetTopLeft(_sigLbl.rectTransform, 42f, 6f, compactHeader ? 46f : 98f, 18f);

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

            _fmt.Clear();
            _fmt.AppendInt((long)Math.Round(strength * 100.0));
            _fmt.Append('%');
            if (!compactHeader)
            {
                string mode = !conn.IsConnected ? " NONE" : (conn.ControlPath != null && conn.ControlPath.Count > 1 ? " RLY" : " DSN");
                _fmt.Append(mode);
            }
            _fmt.Commit(_sigLbl);
            _sigLbl.color = col;
        }

        private void UpdateWing(Vessel v)
        {
            if (_wingTab == 0) UpdateWingSys(v);
            else if (_wingTab == 1) UpdateWingLs();
            else if (_wingTab == 2) RefreshCrewTab(v, forceRoster: false);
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
                    VectorResources.SetTopLeft(_sysBgs[i].rectTransform, 8f + col * 68f, 4f + row * 22f, 64f, 19f);
                    slot++;
                }
                int rows = (slot + 1) / 2;
                float lowY = rows > 0 ? (8f + rows * 22f) : 4f;
                float lowH = Mathf.Max(64f, (DrawerH - 28f) - lowY - 6f);
                VectorResources.SetTopLeft(_shLoopsHostGo.GetComponent<RectTransform>(), 8f, lowY, DrawerW - 16f, lowH);
                VectorResources.SetTopLeft(_chemSumHostGo.GetComponent<RectTransform>(), 0f, lowY, DrawerW, lowH);
            }

            if (_sysVisible[0])
            {
                bool on = _sys.SolarsExtended;
                if (on && _sys.SolarOutputEcSec >= 0.1)
                {
                    _fmt.Clear(); _fmt.Append("SOL +");
                    if (_sys.SolarOutputEcSec >= 100.0) _fmt.AppendFixed(_sys.SolarOutputEcSec, 0);
                    else _fmt.AppendFixed(_sys.SolarOutputEcSec, 1);
                    _fmt.Commit(_sysLbls[0]);
                }
                else _sysLbls[0].text = on ? "SOL EXT" : "SOL RET";
                VectorResources.SetButtonStyle(_sysBgs[0], _sysLbls[0], on ? VectorResources.OkFill : VectorResources.Surface1, Color.clear, on ? VectorResources.Ok : VectorResources.FgMuted);
            }
            if (_sysVisible[1])
            {
                bool on = _sh.RadiatorsActive;
                _sysLbls[1].text = on ? "RAD ON" : "RAD OFF";
                VectorResources.SetButtonStyle(_sysBgs[1], _sysLbls[1], on ? VectorResources.OkFill : VectorResources.Surface1, Color.clear, on ? VectorResources.Ok : VectorResources.FgMuted);
            }
            if (_sysVisible[2])
            {
                bool boil = _sys.CryoBoiloffActive;
                bool on = _sys.CryoCoolingOn;
                _sysLbls[2].text = boil ? "CRYO BOIL" : (on ? "CRYO ON" : "CRYO OFF");
                Color fg = boil ? VectorResources.Amber : (on ? VectorResources.Accent : VectorResources.FgMuted);
                Color fill = boil ? VectorResources.AmberFill : (on ? VectorResources.AccentFill : VectorResources.Surface1);
                VectorResources.SetButtonStyle(_sysBgs[2], _sysLbls[2], fill, Color.clear, fg);
            }
            if (_sysVisible[3])
            {
                bool on = _sys.FuelCellsActive;
                _sysLbls[3].text = on ? "CELL ON" : "CELL OFF";
                VectorResources.SetButtonStyle(_sysBgs[3], _sysLbls[3], on ? VectorResources.OkFill : VectorResources.Surface1, Color.clear, on ? VectorResources.Ok : VectorResources.FgMuted);
            }
            if (_sysVisible[4])
            {
                bool on = _sh.ReactorsActive;
                bool hot = _sh.HasOverheat;
                _sysLbls[4].text = on ? (hot ? "SCRAM!" : "RX ON") : "RX OFF";
                Color fg = on ? (hot ? VectorResources.Danger : VectorResources.Ok) : VectorResources.FgMuted;
                Color fill = on ? (hot ? VectorResources.DangerFill : VectorResources.OkFill) : VectorResources.Surface1;
                VectorResources.SetButtonStyle(_sysBgs[4], _sysLbls[4], fill, Color.clear, fg);
            }
            if (_sysVisible[5])
            {
                bool on = _sys.AntennasExtended;
                _sysLbls[5].text = on ? "ANT EXT" : "ANT RET";
                VectorResources.SetButtonStyle(_sysBgs[5], _sysLbls[5], on ? VectorResources.AccentFill : VectorResources.Surface1, Color.clear, on ? VectorResources.Accent : VectorResources.FgMuted);
            }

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
                    ui.Bg.FillColor = lp.Severity == 2 ? VectorResources.DangerFill : VectorResources.WellBg;
                    ui.Bg.BorderColor = Color.clear;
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

        // ---- Integrated CREW Tab (replaces standalone CrewWidget) ----

        private void RefreshCrewTab(Vessel v, bool forceRoster)
        {
            int crewCount = v.GetCrewCount();
            int cap = v.GetCrewCapacity();
            int hash = crewCount * 397 ^ cap * 31 ^ (int)v.CurrentControlLevel;
            if (!forceRoster && hash == _lastCrewHash) return;
            _lastCrewHash = hash;

            _crewSummaryLbl.text = cap > 0 ? $"{crewCount}/{cap}" : "PROBE";

            List<ProtoCrewMember> crew = v.GetVesselCrew();
            for (int i = 0; i < 8; i++)
            {
                if (i < crew.Count)
                {
                    ProtoCrewMember pcm = crew[i];
                    Color col = RoleColor(pcm.trait);
                    _seatPipBgs[i].FillColor = new Color(col.r, col.g, col.b, 0.22f);
                    _seatPipBgs[i].SetVerticesDirty();
                    _seatPipLbls[i].text = RoleCode(pcm.trait);
                    _seatPipLbls[i].color = col;
                }
                else if (i < cap)
                {
                    _seatPipBgs[i].FillColor = VectorResources.Surface1;
                    _seatPipBgs[i].SetVerticesDirty();
                    _seatPipLbls[i].text = "·";
                    _seatPipLbls[i].color = VectorResources.FgDim;
                }
                else
                {
                    _seatPipBgs[i].FillColor = new Color(1f, 1f, 1f, 0.025f);
                    _seatPipBgs[i].SetVerticesDirty();
                    _seatPipLbls[i].text = string.Empty;
                }
            }

            Color ctrlCol;
            Color ctrlFill;
            string ctrlTxt;
            switch (v.CurrentControlLevel)
            {
                case Vessel.ControlLevel.FULL:
                    ctrlTxt = v.isEVA ? "EVA" : (cap == 0 ? "PROBE" : "FULL");
                    ctrlCol = cap == 0 ? VectorResources.Accent : VectorResources.Ok;
                    ctrlFill = cap == 0 ? VectorResources.AccentFill : VectorResources.OkFill;
                    break;
                case Vessel.ControlLevel.PARTIAL_MANNED:
                case Vessel.ControlLevel.PARTIAL_UNMANNED:
                    ctrlTxt = "PARTIAL";
                    ctrlCol = VectorResources.Amber;
                    ctrlFill = VectorResources.AmberFill;
                    break;
                default:
                    ctrlTxt = "NO CTRL";
                    ctrlCol = VectorResources.Danger;
                    ctrlFill = VectorResources.DangerFill;
                    break;
            }
            _crewCtrlBg.FillColor = ctrlFill;
            _crewCtrlBg.SetVerticesDirty();
            _crewCtrlLbl.text = ctrlTxt;
            _crewCtrlLbl.color = ctrlCol;

            RebuildRoster(v);
        }

        private void RebuildRoster(Vessel v)
        {
            ClearChildren(_rosterContent);
            if (v?.Parts == null) return;

            int shown = 0;
            for (int pIdx = 0; pIdx < v.Parts.Count; pIdx++)
            {
                Part part = v.Parts[pIdx];
                if (part?.protoModuleCrew == null || part.protoModuleCrew.Count == 0) continue;

                for (int cIdx = 0; cIdx < part.protoModuleCrew.Count; cIdx++)
                {
                    ProtoCrewMember pcm = part.protoModuleCrew[cIdx];
                    if (pcm == null) continue;
                    shown++;

                    Part srcPart = part;
                    ProtoCrewMember member = pcm;

                    var row = VectorResources.CreatePanel("CrewRow_" + shown, _rosterContent, VectorResources.WellBg, Color.clear, 0f);
                    var le = row.gameObject.AddComponent<LayoutElement>();
                    le.preferredHeight = 42f;

                    Color roleCol = RoleColor(member.trait);
                    var badge = VectorResources.CreatePanel("R", row.transform, new Color(roleCol.r, roleCol.g, roleCol.b, 0.22f), Color.clear, 0f);
                    VectorResources.SetTopLeft(badge.rectTransform, 4f, 3f, 15f, 15f);
                    var rLbl = VectorResources.CreateText("RL", badge.transform, RoleCode(member.trait), 7.0f, roleCol, TextAlignmentOptions.Center, FontStyles.Bold);
                    VectorResources.Stretch(rLbl.rectTransform);

                    string shortName = member.name.Replace(" Kerman", "");
                    var nameLbl = VectorResources.CreateText("Name", row.transform, shortName, 7.8f, VectorResources.Fg, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
                    VectorResources.SetTopLeft(nameLbl.rectTransform, 23f, 2f, 100f, 17f);

                    VectorResources.CreateButton("IVA", row.transform, "IVA", 7.0f, () => TriggerIva(srcPart, member), out var iBg, out var iLbl);
                    VectorResources.SetButtonStyle(iBg, iLbl, VectorResources.Surface1, Color.clear, VectorResources.Fg2);
                    VectorResources.SetTopLeft(iBg.rectTransform, 4f, 22f, 37f, 16f);

                    bool canEva = srcPart.airlock != null && HighLogic.CurrentGame.Parameters.Flight.CanEVA;
                    VectorResources.CreateButton("EVA", row.transform, "EVA", 7.0f, () => TriggerEva(srcPart, member), out var eBg, out var eLbl);
                    VectorResources.SetButtonStyle(eBg, eLbl,
                        canEva ? VectorResources.Surface1 : VectorResources.WellBg,
                        Color.clear,
                        canEva ? VectorResources.Fg2 : VectorResources.FgDim);
                    VectorResources.SetTopLeft(eBg.rectTransform, 45f, 22f, 37f, 16f);

                    VectorResources.CreateButton("XFR", row.transform, "XFR", 7.0f, () => OpenTransferPopup(v, srcPart, member), out var xBg, out var xLbl);
                    VectorResources.SetButtonStyle(xBg, xLbl, VectorResources.Surface1, Color.clear, VectorResources.Fg2);
                    VectorResources.SetTopLeft(xBg.rectTransform, 86f, 22f, 37f, 16f);
                }
            }

            if (shown == 0)
            {
                var empty = VectorResources.CreateText("Empty", _rosterContent, "NO CREW ABOARD", 8.2f, VectorResources.FgDim, TextAlignmentOptions.Center);
                var le = empty.gameObject.AddComponent<LayoutElement>();
                le.preferredHeight = 28f;
            }
        }

        private static void TriggerIva(Part part, ProtoCrewMember pcm)
        {
            try
            {
                if (CameraManager.Instance == null || part == null) return;
                if (CameraManager.Instance.currentCameraMode == CameraManager.CameraMode.IVA)
                    CameraManager.Instance.SetCameraFlight();
                else if (pcm?.KerbalRef != null)
                    CameraManager.Instance.SetCameraIVA(pcm.KerbalRef, true);
                else
                    CameraManager.Instance.SetCameraIVA();
            }
            catch (Exception ex) { Debug.LogWarning("[VectorHUD] IVA switch failed: " + ex.Message); }
        }

        private static void TriggerEva(Part part, ProtoCrewMember pcm)
        {
            try
            {
                if (FlightEVA.fetch == null || part == null || pcm == null || part.airlock == null) return;
                FlightEVA.fetch.spawnEVA(pcm, part, part.airlock);
            }
            catch (Exception ex) { Debug.LogWarning("[VectorHUD] EVA spawn failed: " + ex.Message); }
        }

        private void OpenTransferPopup(Vessel v, Part srcPart, ProtoCrewMember pcm)
        {
            _xfrHeader.text = "TRANSFER · " + pcm.name.Replace(" Kerman", "").ToUpperInvariant();
            ClearChildren(_xfrContent);

            int destCount = 0;
            for (int i = 0; i < v.Parts.Count; i++)
            {
                Part dst = v.Parts[i];
                if (dst == null || dst == srcPart || dst.CrewCapacity <= 0) continue;
                int occ = dst.protoModuleCrew.Count;
                bool hasSpace = occ < dst.CrewCapacity;
                destCount++;

                Part targetPart = dst;
                var row = VectorResources.CreatePanel("Pod_" + destCount, _xfrContent, VectorResources.Surface1, Color.clear, 0f);
                var le = row.gameObject.AddComponent<LayoutElement>();
                le.preferredHeight = 26f;

                string title = dst.partInfo != null ? dst.partInfo.title : dst.name;
                var lbl = VectorResources.CreateText("T", row.transform, $"{title}  ({occ}/{dst.CrewCapacity})", 8.4f,
                    hasSpace ? VectorResources.Fg : VectorResources.FgDim, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, true);
                VectorResources.SetTopLeft(lbl.rectTransform, 8f, 3f, 210f, 20f);

                if (hasSpace)
                {
                    VectorResources.CreateButton("Go", row.transform, "MOVE", 7.5f, () =>
                    {
                        ExecuteTransfer(v, srcPart, targetPart, pcm);
                        _xfrPopup.Hide();
                    }, out var mBg, out var mLbl);
                    VectorResources.SetButtonStyle(mBg, mLbl, VectorResources.AccentFill, Color.clear, VectorResources.Accent);
                    VectorResources.SetTopLeft(mBg.rectTransform, 232f, 4f, 48f, 18f);
                }
            }

            if (destCount == 0)
            {
                var empty = VectorResources.CreateText("NoPods", _xfrContent, "NO OTHER HABITABLE PODS", 8.4f, VectorResources.FgDim, TextAlignmentOptions.Center);
                var le = empty.gameObject.AddComponent<LayoutElement>();
                le.preferredHeight = 30f;
            }

            _xfrPopup.Show();
        }

        private void ExecuteTransfer(Vessel v, Part src, Part dst, ProtoCrewMember pcm)
        {
            try
            {
                if (src == null || dst == null || pcm == null || dst.protoModuleCrew.Count >= dst.CrewCapacity) return;
                src.RemoveCrewmember(pcm);
                pcm.seat = null;
                dst.AddCrewmember(pcm);
                pcm.rosterStatus = ProtoCrewMember.RosterStatus.Assigned;
                v.SpawnCrew();
                GameEvents.onVesselCrewWasModified.Fire(v);
                _lastCrewHash = -1;
                _nextPoll = 0f;
            }
            catch (Exception ex) { Debug.LogWarning("[VectorHUD] Crew transfer failed: " + ex.Message); }
        }

        private static string RoleCode(string trait)
        {
            if (string.IsNullOrEmpty(trait)) return "K";
            if (trait.StartsWith("P", StringComparison.OrdinalIgnoreCase)) return "P";
            if (trait.StartsWith("E", StringComparison.OrdinalIgnoreCase)) return "E";
            if (trait.StartsWith("S", StringComparison.OrdinalIgnoreCase)) return "S";
            return "T";
        }

        private static Color RoleColor(string trait)
        {
            if (string.IsNullOrEmpty(trait)) return VectorResources.Fg2;
            if (trait.StartsWith("P", StringComparison.OrdinalIgnoreCase)) return VectorResources.Accent;
            if (trait.StartsWith("E", StringComparison.OrdinalIgnoreCase)) return VectorResources.Amber;
            if (trait.StartsWith("S", StringComparison.OrdinalIgnoreCase)) return VectorResources.Ok;
            return VectorResources.FgMuted;
        }

        private static void ClearChildren(Transform t)
        {
            for (int i = t.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(t.GetChild(i).gameObject);
        }

        // ---- RES Tab ----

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
            ClearChildren(_resContent);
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

                // Stacked Bar-Under-Row Resource entry (127 px scroll row width -> 0 clipping!)
                var row = VectorResources.CreatePanel("WRes_" + code, _resContent, Color.clear, Color.clear, 0f, false);
                var le = row.gameObject.AddComponent<LayoutElement>();
                le.preferredHeight = 23f;

                VectorResources.CreateButton("Pin", row.transform, "", 8f, () => TogglePinResource(resName), out var pinBg, out var pinLbl);
                VectorResources.SetButtonStyle(pinBg, pinLbl, Color.clear, Color.clear, Color.clear);
                VectorResources.SetTopLeft(pinBg.rectTransform, 0f, 1f, 15f, 15f);

                var codeLbl = VectorResources.CreateText("C", row.transform, code, 7.2f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
                VectorResources.SetTopLeft(codeLbl.rectTransform, 17f, 0f, 36f, 16f);

                var valLbl = VectorResources.CreateText("V", row.transform, "0", 7.6f, VectorResources.Fg, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
                VectorResources.SetTopLeft(valLbl.rectTransform, 53f, 0f, 56f, 16f);

                VectorResources.CreateButton("Lock", row.transform, "", 6f, () => ToggleResourceFlowLock(resId), out var lockBtn, out var lockLbl);
                VectorResources.SetButtonStyle(lockBtn, lockLbl, Color.clear, Color.clear, Color.clear);
                VectorResources.SetTopLeft(lockBtn.rectTransform, 111f, 1f, 15f, 15f);
                var lockDot = VectorResources.CreatePanel("LDot", lockBtn.transform, VectorResources.Ok, Color.clear, 0f);
                VectorResources.SetTopLeft(lockDot.rectTransform, 4.5f, 4.5f, 6f, 6f);

                var bar = VectorResources.CreatePanel("B", row.transform, new Color(1f, 1f, 1f, 0.08f), Color.clear, 0f);
                bar.UseProgressFill = true;
                bar.ProgressStart = 0f;
                VectorResources.SetTopLeft(bar.rectTransform, 0f, 18f, 127f, 2f);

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
            ClearChildren(_loopContent);
            _loopRows.Clear();

            for (int i = 0; i < count; i++)
            {
                var bg = VectorResources.CreatePanel("Loop_" + i, _loopContent, VectorResources.WellBg, Color.clear, 0f);
                var le = bg.gameObject.AddComponent<LayoutElement>();
                le.preferredHeight = 19f;

                var dot = VectorResources.CreatePanel("Dot", bg.transform, VectorResources.Accent, Color.clear, 0f);
                VectorResources.SetTopLeft(dot.rectTransform, 4f, 6f, 6f, 6f);

                var idLbl = VectorResources.CreateText("Id", bg.transform, "L0", 7.6f, VectorResources.Fg2, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
                VectorResources.SetTopLeft(idLbl.rectTransform, 13f, 1f, 22f, 17f);

                var valLbl = VectorResources.CreateText("Val", bg.transform, "--", 7.6f, VectorResources.Ok, TextAlignmentOptions.MidlineRight, FontStyles.Bold, true);
                VectorResources.SetTopLeft(valLbl.rectTransform, 36f, 1f, 87f, 17f);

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
                    return 4;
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
