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
    /// Top-Right Corner: FLIGHT DATA (148 px slim unified column matching Bottom-Right MANEUVER &amp; ΔV):
    /// - Tier 1 (Essential, 148x192): Standard left-expand chevron, ASL|AGL segmented pill, Customizer trigger,
    ///   phase badge, Hero Altitude (14.5 pt), full-width 132 px center-zero log VSI bar + readout,
    ///   and 6 breathable single-column customizable KER/SystemHeat/FAR telemetry slots.
    /// - Tier 2 (Expand Left, 248x192 — exact CoreHeight, 0 px downward overhang):
    ///   1-click telemetry presets (ASC|ORB|LND|THM|RDV) + 8 extended slots.
    /// - Tier 3 (Popup, 472x296): Full 6-category KER Customizer + Altitude Format (AUTO | KSP).
    /// </summary>
    public sealed class AltimetryWidget
    {
        public WidgetFrame Frame { get; }

        private const int PrimaryCount = VectorHudSettings.PrimarySlotCapacity;   // 6
        private const int ExtendedCount = VectorHudSettings.ExtendedSlotCapacity; // 8

        private readonly VectorHudSettings _cfg;
        private readonly KerBridge _ker;
        private readonly FarBridge _far;
        private readonly TrajectoriesBridge _trj;
        private readonly ZeroAllocFormatter _fmt = new ZeroAllocFormatter(48);

        // Header & Core controls
        private VectorRectGraphic _extBtnBg, _aslBg, _aglBg, _cfgBg, _vsiBar, _vsiZero;
        private TextMeshProUGUI _aslLbl, _aglLbl, _phaseTag, _altNum, _altUnit, _bodyLbl, _vsiVal;
        private GameObject _flightTopGroup, _trackTopGroup;
        private TextMeshProUGUI _trkName, _trkState;

        private readonly TextMeshProUGUI[] _pKeys = new TextMeshProUGUI[PrimaryCount];
        private readonly TextMeshProUGUI[] _pVals = new TextMeshProUGUI[PrimaryCount];
        private readonly TextMeshProUGUI[] _eKeys = new TextMeshProUGUI[ExtendedCount];
        private readonly TextMeshProUGUI[] _eVals = new TextMeshProUGUI[ExtendedCount];

        // Customizer Popup
        private PopupFrame _cfgPopup;
        private RectTransform _catContent, _actContent;
        private VectorRectGraphic _tabPrimBg, _tabExtBg, _fmtAutoBg, _fmtKspBg;
        private TextMeshProUGUI _tabPrimLbl, _tabExtLbl, _fmtAutoLbl, _fmtKspLbl, _slotCountLbl;
        private readonly VectorRectGraphic[] _catBgs = new VectorRectGraphic[6];
        private readonly TextMeshProUGUI[] _catLbls = new TextMeshProUGUI[6];
        private readonly string[] _catIds = { "orb", "srf", "vsl", "thm", "rdv", "bdy" };

        private bool _editPrimary = true;
        private string _activeCat = "orb";
        private float _nextUpdateTime;

        public AltimetryWidget(Transform canvasRoot, VectorHudSettings cfg, KerBridge ker, FarBridge far = null, TrajectoriesBridge trj = null)
        {
            _cfg = cfg;
            _ker = ker;
            _far = far;
            _trj = trj;

            Frame = WidgetFrame.Create(
                "altimetry", canvasRoot,
                CornerAnchor.TopRight,
                VectorResources.TopRightW, 192f,
                WingExpandDir.Left, VectorResources.TopRightDrawerW, 0f, wingAlignEnd: false);
            Frame.OnWingOpenChanged += _ => UpdateExtToggleVisual();

            BuildCore();
            BuildExtendedDrawer();
            BuildCustomizerPopup(canvasRoot);
            SyncSlotLabels();
            UpdateExtToggleVisual();
        }

        private void BuildCore()
        {
            Transform root = Frame.ContentRect;
            float w = VectorResources.TopRightW; // 148 (matches Bottom-Right MANEUVER & ΔV)

            // Standard 18x18 pure-vector expand chevron (left edge of Top-Right column -> expands left!)
            VectorResources.CreateExpandButton("ExtToggle", root, VectorGlyphType.ChevronLeft, ToggleExtendedDrawer, out _extBtnBg);
            VectorResources.SetTopLeft(_extBtnBg.rectTransform, 6f, 6f, 18f, 18f);

            // Flight Header Row (x = 26..142, w = 116)
            _flightTopGroup = VectorResources.CreateUIObject("FlightTop", root);
            VectorResources.SetTopLeft(_flightTopGroup.GetComponent<RectTransform>(), 26f, 6f, w - 32f, 18f);

            VectorResources.CreateButton("AslBtn", _flightTopGroup.transform, "ASL", 7.1f, () => SetAltRef(false), out _aslBg, out _aslLbl);
            VectorResources.SetTopLeft(_aslBg.rectTransform, 0f, 0f, 26f, 18f);

            VectorResources.CreateButton("AglBtn", _flightTopGroup.transform, "AGL", 7.1f, () => SetAltRef(true), out _aglBg, out _aglLbl);
            VectorResources.SetTopLeft(_aglBg.rectTransform, 27f, 0f, 26f, 18f);

            VectorResources.CreateIconButton("CfgBtn", _flightTopGroup.transform, VectorGlyphType.Sliders, ToggleCustomizer, out _cfgBg);
            VectorResources.SetIconButtonStyle(_cfgBg, null, Color.clear, Color.clear, VectorResources.FgMuted);
            VectorResources.SetTopLeft(_cfgBg.rectTransform, 55f, 0f, 16f, 18f);

            _phaseTag = VectorResources.CreateText("PhaseTag", _flightTopGroup.transform, "ORB", 7.8f, VectorResources.Accent, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            VectorResources.SetTopLeft(_phaseTag.rectTransform, 72f, 0f, 44f, 18f);

            // Tracking Station Header Row
            _trackTopGroup = VectorResources.CreateUIObject("TrackTop", root);
            VectorResources.SetTopLeft(_trackTopGroup.GetComponent<RectTransform>(), 26f, 6f, w - 32f, 18f);
            _trkName = VectorResources.CreateText("TrkName", _trackTopGroup.transform, "VESSEL", 7.8f, VectorResources.Fg, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_trkName.rectTransform, 0f, 0f, 74f, 18f);
            _trkState = VectorResources.CreateText("TrkState", _trackTopGroup.transform, "ORBIT", 7.0f, VectorResources.Ok, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            VectorResources.SetTopLeft(_trkState.rectTransform, 75f, 0f, 41f, 18f);
            _trackTopGroup.SetActive(false);

            // Hero Altitude Row (y = 26..50, matching ManeuverWidget 14.5pt Hero ΔV scale)
            _altNum = VectorResources.CreateText("AltNum", root, "0.0", 14.5f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(_altNum.rectTransform, 8f, 26f, 104f, 24f);

            _altUnit = VectorResources.CreateText("AltUnit", root, "m", 8.5f, VectorResources.FgMuted, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(_altUnit.rectTransform, 112f, 30f, 28f, 18f);

            // Center-Zero Logarithmic VSI Bar (132 px, matching ManeuverWidget margin bar width)
            _vsiBar = VectorResources.CreatePanel("VsiBar", root, new Color(1f, 1f, 1f, 0.08f), Color.clear, 0f);
            _vsiBar.UseProgressFill = true;
            _vsiBar.ProgressStart = 0.5f;
            _vsiBar.ProgressEnd = 0.5f;
            VectorResources.SetTopLeft(_vsiBar.rectTransform, 8f, 53f, 132f, 3f);

            _vsiZero = VectorResources.CreatePanel("VsiZero", _vsiBar.transform, new Color(1f, 1f, 1f, 0.42f), Color.clear, 0f);
            VectorResources.SetTopLeft(_vsiZero.rectTransform, 66f, -1f, 1f, 5f);

            _bodyLbl = VectorResources.CreateText("BodyLbl", root, "EARTH", 7.4f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
            VectorResources.SetTopLeft(_bodyLbl.rectTransform, 8f, 59f, 54f, 14f);

            _vsiVal = VectorResources.CreateText("VsiVal", root, "+0.0 m/s", 8.2f, VectorResources.Fg2, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            VectorResources.SetTopLeft(_vsiVal.rectTransform, 62f, 59f, 78f, 14f);

            // 6 Breathable Single-Column Essential Telemetry Slots (y = 77..185 -> 192 px total height)
            for (int i = 0; i < PrimaryCount; i++)
            {
                float y = 77f + i * 18f;

                _pKeys[i] = VectorResources.CreateText("PK_" + i, root, "", 7.4f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
                VectorResources.SetTopLeft(_pKeys[i].rectTransform, 8f, y, 44f, 16f);

                _pVals[i] = VectorResources.CreateText("PV_" + i, root, "--", 8.5f, VectorResources.Fg, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
                VectorResources.SetTopLeft(_pVals[i].rectTransform, 52f, y, 88f, 16f);
            }
        }

        private void BuildExtendedDrawer()
        {
            Transform w = Frame.WingRect;

            // Quick 1-click presets row inside Expand Drawer (248 px width aligned with SHIP & CREW drawer)
            string[] presets = { "ASC", "ORB", "LND", "THM", "RDV" };
            string[] presetKeys = { "ASCENT", "ORBIT", "LAND", "HEAT", "RDV" };
            for (int i = 0; i < presets.Length; i++)
            {
                string key = presetKeys[i];
                VectorResources.CreateButton("DrwPre_" + presets[i], w, presets[i], 7.3f, () =>
                {
                    ApplyPreset(key);
                    _cfg.SaveAll();
                }, out var pb, out var pl);
                VectorResources.SetButtonStyle(pb, pl, VectorResources.Surface1, Color.clear, VectorResources.Fg2);
                VectorResources.SetTopLeft(pb.rectTransform, 8f + i * 47f, 6f, 44f, 18f);
            }

            // 8 Extended Customizable Telemetry Slots (y = 30..186 inside 192 px height -> 0 px overhang!)
            for (int i = 0; i < ExtendedCount; i++)
            {
                float y = 30f + i * 19.2f;
                _eKeys[i] = VectorResources.CreateText("EK_" + i, w, "", 7.5f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
                VectorResources.SetTopLeft(_eKeys[i].rectTransform, 8f, y, 78f, 17f);

                _eVals[i] = VectorResources.CreateText("EV_" + i, w, "--", 8.8f, VectorResources.Fg, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
                VectorResources.SetTopLeft(_eVals[i].rectTransform, 88f, y, 152f, 17f);
            }
        }

        private void BuildCustomizerPopup(Transform canvasRoot)
        {
            _cfgPopup = PopupFrame.Create("TelemetryConfig", canvasRoot, 472f, 296f, 26f, 28f);

            // Header: ESSENTIAL (6) | EXPANDED (8) + 5 quick presets
            VectorResources.CreateButton("TabPrim", _cfgPopup.HeaderRect, "ESSENTIAL", 7.8f, () => { _editPrimary = true; RebuildCustomizerLists(); }, out _tabPrimBg, out _tabPrimLbl);
            VectorResources.SetTopLeft(_tabPrimBg.rectTransform, 8f, 4f, 64f, 18f);

            VectorResources.CreateButton("TabExt", _cfgPopup.HeaderRect, "EXPANDED", 7.8f, () => { _editPrimary = false; RebuildCustomizerLists(); }, out _tabExtBg, out _tabExtLbl);
            VectorResources.SetTopLeft(_tabExtBg.rectTransform, 74f, 4f, 64f, 18f);

            string[] presets = { "ASCENT", "ORBIT", "LAND", "HEAT", "RDV" };
            for (int i = 0; i < presets.Length; i++)
            {
                string pre = presets[i];
                VectorResources.CreateButton("Pre_" + pre, _cfgPopup.HeaderRect, pre, 7.2f, () => ApplyPreset(pre), out var pb, out var pl);
                VectorResources.SetButtonStyle(pb, pl, VectorResources.WellBg, Color.clear, VectorResources.FgMuted);
                VectorResources.SetTopLeft(pb.rectTransform, 148f + i * 44f, 5f, 41f, 16f);
            }

            // Body split: Left 6-category catalog (248px) | Right active slots (198px)
            Transform body = _cfgPopup.BodyRect;
            string[] catLabels = { "ORB", "SRF", "VSL", "THM", "RDV", "BDY" };
            for (int i = 0; i < 6; i++)
            {
                string cid = _catIds[i];
                VectorResources.CreateButton("Cat_" + cid, body, catLabels[i], 7.5f, () => { _activeCat = cid; RebuildCustomizerLists(); }, out _catBgs[i], out _catLbls[i]);
                VectorResources.SetTopLeft(_catBgs[i].rectTransform, i * 41f, 0f, 39f, 18f);
            }

            var catScrollHost = VectorResources.CreateUIObject("CatScrollHost", body);
            VectorResources.SetTopLeft(catScrollHost.GetComponent<RectTransform>(), 0f, 22f, 246f, 206f);
            PopupFrame.CreateOverlayScrollView(catScrollHost.transform, out _catContent);

            _slotCountLbl = VectorResources.CreateText("SlotCount", body, "SLOTS 6/6", 8f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(_slotCountLbl.rectTransform, 258f, 2f, 194f, 14f);

            var actScrollHost = VectorResources.CreateUIObject("ActScrollHost", body);
            VectorResources.SetTopLeft(actScrollHost.GetComponent<RectTransform>(), 258f, 22f, 198f, 206f);
            PopupFrame.CreateOverlayScrollView(actScrollHost.transform, out _actContent);

            // Footer: ALT FMT AUTO | KSP + DONE
            var fmtLbl = VectorResources.CreateText("FmtLbl", _cfgPopup.FooterRect, "ALT FMT", 7.8f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            VectorResources.SetTopLeft(fmtLbl.rectTransform, 8f, 5f, 46f, 18f);

            VectorResources.CreateButton("FmtAuto", _cfgPopup.FooterRect, "AUTO", 7.5f, () => SetAltFormat(AltitudeFormatMode.AutoMetric), out _fmtAutoBg, out _fmtAutoLbl);
            VectorResources.SetTopLeft(_fmtAutoBg.rectTransform, 58f, 5f, 40f, 18f);

            VectorResources.CreateButton("FmtKsp", _cfgPopup.FooterRect, "KSP", 7.5f, () => SetAltFormat(AltitudeFormatMode.StockKsp), out _fmtKspBg, out _fmtKspLbl);
            VectorResources.SetTopLeft(_fmtKspBg.rectTransform, 100f, 5f, 40f, 18f);

            VectorResources.CreateButton("DoneCfg", _cfgPopup.FooterRect, "DONE", 8f, () => { _cfg.SaveAll(); _cfgPopup.Hide(); }, out var dBg, out var dLbl);
            VectorResources.SetButtonStyle(dBg, dLbl, VectorResources.AccentFill, Color.clear, VectorResources.Accent);
            VectorResources.SetTopLeft(dBg.rectTransform, 412f, 5f, 52f, 18f);
        }

        private void ToggleCustomizer()
        {
            _cfgPopup.Toggle();
            if (_cfgPopup.IsOpen) RebuildCustomizerLists();
        }

        private void ToggleExtendedDrawer()
        {
            Frame.SetWingOpen(!Frame.IsWingOpen);
            UpdateExtToggleVisual();
        }

        private void UpdateExtToggleVisual()
        {
            VectorResources.SetExpandStyle(_extBtnBg, Frame.IsWingOpen, VectorGlyphType.ChevronLeft, VectorGlyphType.ChevronRight);
        }

        private void SetAltRef(bool agl)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v != null)
            {
                v.altimeterDisplayState = agl ? AltimeterDisplayState.AGL : AltimeterDisplayState.ASL;
                GameEvents.OnAltimeterDisplayModeToggle.Fire(v.altimeterDisplayState);
            }
        }

        private void SetAltFormat(AltitudeFormatMode mode)
        {
            _cfg.AltitudeFormat = mode;
            _cfg.SaveAll();
            RefreshFormatButtons();
        }

        private void RefreshFormatButtons()
        {
            bool isAuto = _cfg.AltitudeFormat == AltitudeFormatMode.AutoMetric;
            VectorResources.SetSegmentedStyle(_fmtAutoBg, _fmtAutoLbl, isAuto);
            VectorResources.SetSegmentedStyle(_fmtKspBg, _fmtKspLbl, !isAuto);
        }

        private void ApplyPreset(string name)
        {
            _cfg.PrimaryTelemetrySlots.Clear();
            _cfg.ExtendedTelemetrySlots.Clear();
            switch (name)
            {
                case "ASCENT":
                    _cfg.PrimaryTelemetrySlots.AddRange(new[] { "ap", "tap", "pe", "tpe", "dynq", "mach" });
                    _cfg.ExtendedTelemetrySlots.AddRange(new[] { "aoa", "inc", "atmeff", "mass", "twr", "critpct", "hotskin", "shmaxk" });
                    break;
                case "LAND":
                    _cfg.PrimaryTelemetrySlots.AddRange(new[] { "impt", "trjdist", "trjmaxg", "hspd", "terr", "aoa" });
                    _cfg.ExtendedTelemetrySlots.AddRange(new[] { "farld", "twr", "pe", "trjvimp", "ias", "stall", "biome", "mass" });
                    break;
                case "HEAT":
                    _cfg.PrimaryTelemetrySlots.AddRange(new[] { "critpct", "hotskin", "dynq", "mach", "aoa", "trjmaxg" });
                    _cfg.ExtendedTelemetrySlots.AddRange(new[] { "hotcore", "cflux", "impt", "shmaxk", "trjdist", "farld", "stall", "shflux" });
                    break;
                case "RDV":
                    _cfg.PrimaryTelemetrySlots.AddRange(new[] { "relinc", "csep", "tca", "phase", "ap", "pe" });
                    _cfg.ExtendedTelemetrySlots.AddRange(new[] { "per", "inc", "ecc", "sma", "lan", "argpe", "mass", "ec" });
                    break;
                default: // ORBIT
                    _cfg.PrimaryTelemetrySlots.AddRange(new[] { "ap", "tap", "pe", "tpe", "inc", "ecc" });
                    _cfg.ExtendedTelemetrySlots.AddRange(new[] { "per", "sma", "lan", "argpe", "ec", "mass", "shmaxk", "grav" });
                    break;
            }
            SyncSlotLabels();
            if (_cfgPopup != null && _cfgPopup.IsOpen) RebuildCustomizerLists();
        }

        private void SyncSlotLabels()
        {
            for (int i = 0; i < PrimaryCount; i++)
            {
                bool has = i < _cfg.PrimaryTelemetrySlots.Count;
                _pKeys[i].text = has ? KerBridge.GetDef(_cfg.PrimaryTelemetrySlots[i]).ShortLabel : string.Empty;
                if (!has) _pVals[i].text = string.Empty;
            }
            for (int i = 0; i < ExtendedCount; i++)
            {
                bool has = i < _cfg.ExtendedTelemetrySlots.Count;
                _eKeys[i].text = has ? KerBridge.GetDef(_cfg.ExtendedTelemetrySlots[i]).ShortLabel : string.Empty;
                if (!has) _eVals[i].text = string.Empty;
            }
        }

        private void RebuildCustomizerLists()
        {
            VectorResources.SetSegmentedStyle(_tabPrimBg, _tabPrimLbl, _editPrimary, VectorResources.AccentFill, VectorResources.Accent);
            VectorResources.SetSegmentedStyle(_tabExtBg, _tabExtLbl, !_editPrimary, VectorResources.AccentFill, VectorResources.Accent);
            RefreshFormatButtons();

            for (int i = 0; i < 6; i++)
                VectorResources.SetSegmentedStyle(_catBgs[i], _catLbls[i], _catIds[i] == _activeCat);

            List<string> list = _editPrimary ? _cfg.PrimaryTelemetrySlots : _cfg.ExtendedTelemetrySlots;
            int max = _editPrimary ? PrimaryCount : ExtendedCount;
            _slotCountLbl.text = $"SLOTS {list.Count}/{max}";

            ClearChildren(_catContent);
            for (int i = 0; i < KerBridge.Catalog.Length; i++)
            {
                var def = KerBridge.Catalog[i];
                if (def.Category != _activeCat) continue;
                bool added = list.Contains(def.Id);
                string capId = def.Id;

                var btn = VectorResources.CreateButton("CatItem_" + def.Id, _catContent, def.DisplayName + (added ? "  ✓" : "  +"), 8.4f, () =>
                {
                    int idx = list.IndexOf(capId);
                    if (idx >= 0) { if (list.Count > 1) list.RemoveAt(idx); }
                    else if (list.Count < max) list.Add(capId);
                    else list[max - 1] = capId;
                    SyncSlotLabels();
                    RebuildCustomizerLists();
                }, out var bg, out var lbl);

                lbl.alignment = TextAlignmentOptions.MidlineLeft;
                VectorResources.Stretch(lbl.rectTransform, 6f, 0f, 6f, 0f);
                var le = btn.gameObject.AddComponent<LayoutElement>();
                le.preferredHeight = 22f;
                VectorResources.SetButtonStyle(bg, lbl,
                    added ? VectorResources.AccentFill : VectorResources.Surface1,
                    Color.clear,
                    added ? VectorResources.Accent : VectorResources.Fg);
            }

            ClearChildren(_actContent);
            for (int i = 0; i < list.Count; i++)
            {
                int idx = i;
                var def = KerBridge.GetDef(list[i]);
                var row = VectorResources.CreatePanel("ActSlot_" + i, _actContent, VectorResources.WellBg, Color.clear, 0f, false);
                var le = row.gameObject.AddComponent<LayoutElement>();
                le.preferredHeight = 22f;

                var nameTxt = VectorResources.CreateText("N", row.transform, def.DisplayName, 8.4f, VectorResources.Fg, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, true);
                VectorResources.Stretch(nameTxt.rectTransform, 6f, 0f, 56f, 0f);

                VectorResources.CreateIconButton("Up", row.transform, VectorGlyphType.ChevronUp, () =>
                {
                    if (idx > 0) { Swap(list, idx, idx - 1); SyncSlotLabels(); RebuildCustomizerLists(); }
                }, out var uBg);
                VectorResources.SetIconButtonStyle(uBg, null, Color.clear, Color.clear, idx > 0 ? VectorResources.Fg2 : VectorResources.FgDim);
                VectorResources.SetTopLeft(uBg.rectTransform, 138f, 3f, 16f, 16f);

                VectorResources.CreateIconButton("Dn", row.transform, VectorGlyphType.ChevronDown, () =>
                {
                    if (idx < list.Count - 1) { Swap(list, idx, idx + 1); SyncSlotLabels(); RebuildCustomizerLists(); }
                }, out var dBg);
                VectorResources.SetIconButtonStyle(dBg, null, Color.clear, Color.clear, idx < list.Count - 1 ? VectorResources.Fg2 : VectorResources.FgDim);
                VectorResources.SetTopLeft(dBg.rectTransform, 156f, 3f, 16f, 16f);

                VectorResources.CreateButton("Rm", row.transform, "×", 9.5f, () =>
                {
                    if (list.Count > 1) { list.RemoveAt(idx); SyncSlotLabels(); RebuildCustomizerLists(); }
                }, out var rBg, out var rLbl);
                VectorResources.SetButtonStyle(rBg, rLbl, Color.clear, Color.clear, VectorResources.FgMuted);
                VectorResources.SetTopLeft(rBg.rectTransform, 174f, 3f, 16f, 16f);
            }
        }

        private static void Swap(List<string> l, int a, int b) { string tmp = l[a]; l[a] = l[b]; l[b] = tmp; }
        private static void ClearChildren(Transform t)
        {
            for (int i = t.childCount - 1; i >= 0; i--) UnityEngine.Object.Destroy(t.GetChild(i).gameObject);
        }

        public void UpdateFrame(Vessel vessel, bool isTrackingStation)
        {
            if (!Frame.gameObject.activeInHierarchy) return;
            if (Time.unscaledTime < _nextUpdateTime) return;
            _nextUpdateTime = Time.unscaledTime + 0.08f; // ~12.5 Hz

            Orbit obt;
            if (isTrackingStation)
            {
                vessel = PlanetariumCamera.fetch?.target?.vessel;
                if (vessel == null) return;
                obt = vessel.orbit;
                _flightTopGroup.SetActive(false);
                _trackTopGroup.SetActive(true);
                _trkName.text = vessel.vesselName;
                _trkState.text = vessel.situation.ToString().ToUpperInvariant();
            }
            else
            {
                if (vessel == null) return;
                obt = vessel.orbit;
                _flightTopGroup.SetActive(true);
                _trackTopGroup.SetActive(false);

                _far?.Poll(vessel);
                _trj?.Poll(vessel);

                bool isAgl = vessel.altimeterDisplayState == AltimeterDisplayState.AGL;
                VectorResources.SetSegmentedStyle(_aslBg, _aslLbl, !isAgl);
                VectorResources.SetSegmentedStyle(_aglBg, _aglLbl, isAgl);

                bool inAtmo = vessel.mainBody != null && vessel.mainBody.atmosphere && vessel.altitude < vessel.mainBody.atmosphereDepth;
                if (inAtmo)
                {
                    if (_far != null && _far.IsInstalled && _far.HasValidData && _far.Status >= FarFlightStatus.MinorStall)
                    {
                        _phaseTag.text = "STALL";
                        _phaseTag.color = _far.Status == FarFlightStatus.MajorStall ? VectorResources.Danger : VectorResources.Amber;
                    }
                    else
                    {
                        _fmt.Clear(); _fmt.Append('M'); _fmt.AppendFixed(vessel.mach, 2); _fmt.Commit(_phaseTag);
                        _phaseTag.color = VectorResources.Amber;
                    }
                }
                else
                {
                    _phaseTag.text = vessel.situation == Vessel.Situations.ORBITING ? "ORB" : "VAC";
                    _phaseTag.color = VectorResources.Accent;
                }
            }

            // Altitude Hero
            double alt = (!isTrackingStation && vessel.altimeterDisplayState == AltimeterDisplayState.AGL)
                ? vessel.radarAltitude : vessel.altitude;
            string unit = _fmt.FormatAltitudeNumber(alt, _cfg.AltitudeFormat == AltitudeFormatMode.StockKsp);
            _fmt.Commit(_altNum);
            _altUnit.text = unit;

            // VSI Bar + Readout
            double vsi = vessel.verticalSpeed;
            _fmt.Clear();
            _fmt.AppendFixed(vsi, 1, false, true);
            _fmt.Append(" m/s");
            _fmt.Commit(_vsiVal);
            _vsiVal.color = vsi > 0.5 ? VectorResources.Ok : (vsi < -15.0 ? VectorResources.Danger : (vsi < -0.5 ? VectorResources.Amber : VectorResources.Fg2));

            float logFrac = Mathf.Min(1f, (float)(Math.Log10(1.0 + Math.Abs(vsi)) / 3.2)) * 0.5f;
            if (vsi >= 0.0)
            {
                _vsiBar.ProgressStart = 0.5f;
                _vsiBar.ProgressEnd = 0.5f + logFrac;
                _vsiBar.ProgressColor = VectorResources.Ok;
            }
            else
            {
                _vsiBar.ProgressStart = 0.5f - logFrac;
                _vsiBar.ProgressEnd = 0.5f;
                _vsiBar.ProgressColor = vsi < -15.0 ? VectorResources.Danger : VectorResources.Amber;
            }
            _vsiBar.SetVerticesDirty();

            if (vessel.mainBody != null) _bodyLbl.text = vessel.mainBody.displayName.Split('^')[0].ToUpperInvariant();

            // Poll ONLY active KER processors & render slots
            _ker.RequestActiveProcessors(_cfg.PrimaryTelemetrySlots, _cfg.ExtendedTelemetrySlots, Frame.IsWingOpen);

            for (int i = 0; i < PrimaryCount && i < _cfg.PrimaryTelemetrySlots.Count; i++)
            {
                var sample = _ker.FormatField(_cfg.PrimaryTelemetrySlots[i], vessel, obt, _fmt);
                _fmt.Commit(_pVals[i]);
                _pVals[i].color = sample.ValueColor;
            }

            if (Frame.IsWingOpen)
            {
                for (int i = 0; i < ExtendedCount && i < _cfg.ExtendedTelemetrySlots.Count; i++)
                {
                    var sample = _ker.FormatField(_cfg.ExtendedTelemetrySlots[i], vessel, obt, _fmt);
                    _fmt.Commit(_eVals[i]);
                    _eVals[i].color = sample.ValueColor;
                }
            }
        }

        // ---- Shared Stock Surface Recovery / Scene Exit Helpers (used by FlightDirectorPanel & CommandPalette) ----

        public static bool CanRecoverVessel(Vessel v)
        {
            if (v == null || !v.LandedOrSplashed || v.mainBody == null || !v.mainBody.isHomeWorld) return false;
            if (v.horizontalSrfSpeed >= 0.35 || FlightDriver.Pause) return false;
            if (HighLogic.CurrentGame == null || !HighLogic.CurrentGame.Parameters.Flight.CanLeaveToSpaceCenter) return false;
            if (HighLogic.CurrentGame.Mode == Game.Modes.MISSION && IsMissionRecoveryPrevented()) return false;
            return v.IsClearToSave() == ClearToSaveStatus.CLEAR;
        }

        private static bool _missionParamResolved;
        private static Type _tMissionParamsGeneral;
        private static System.Reflection.FieldInfo _fPreventRecovery;

        private static bool IsMissionRecoveryPrevented()
        {
            try
            {
                if (!_missionParamResolved)
                {
                    _missionParamResolved = true;
                    _tMissionParamsGeneral = typeof(Game).Assembly.GetType("Expansions.Missions.MissionParamsGeneral");
                    if (_tMissionParamsGeneral != null)
                        _fPreventRecovery = _tMissionParamsGeneral.GetField("preventVesselRecovery",
                            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                }
                if (_tMissionParamsGeneral == null || _fPreventRecovery == null) return false;
                object mp = HighLogic.CurrentGame.Parameters.CustomParams(_tMissionParamsGeneral);
                return mp != null && (bool)_fPreventRecovery.GetValue(mp);
            }
            catch { return false; }
        }

        public static void TryRecoverActiveVessel()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return;
            if (!v.LandedOrSplashed || v.mainBody == null || !v.mainBody.isHomeWorld)
            {
                ScreenMessages.PostScreenMessage("Vessel must be landed/splashed on homeworld to recover.", 3f, ScreenMessageStyle.UPPER_CENTER);
                return;
            }
            if (v.horizontalSrfSpeed >= 0.35)
            {
                ScreenMessages.PostScreenMessage("Stop moving before recovering vessel.", 3f, ScreenMessageStyle.UPPER_CENTER);
                return;
            }
            if (HighLogic.CurrentGame == null || !HighLogic.CurrentGame.Parameters.Flight.CanLeaveToSpaceCenter)
            {
                ScreenMessages.PostScreenMessage("Vessel recovery is disabled in current game mode.", 3f, ScreenMessageStyle.UPPER_CENTER);
                return;
            }
            ClearToSaveStatus status = FlightGlobals.ClearToSave();
            if (status == ClearToSaveStatus.CLEAR)
                GameEvents.OnVesselRecoveryRequested.Fire(v);
            else
                ScreenMessages.PostScreenMessage(FlightGlobals.GetNotClearToSaveStatusReason(status, "recover vessel"), 3f, ScreenMessageStyle.UPPER_CENTER);
        }

        public static void TryReturnToSpaceCenter()
        {
            if (HighLogic.CurrentGame == null || !HighLogic.CurrentGame.Parameters.Flight.CanLeaveToSpaceCenter)
            {
                ScreenMessages.PostScreenMessage("Returning to Space Center is disabled in current game mode.", 3f, ScreenMessageStyle.UPPER_CENTER);
                return;
            }
            ClearToSaveStatus status = FlightGlobals.ClearToSave();
            if (status == ClearToSaveStatus.CLEAR)
            {
                GamePersistence.SaveGame("persistent", HighLogic.SaveFolder, SaveMode.OVERWRITE);
                HighLogic.LoadScene(GameScenes.SPACECENTER);
            }
            else
            {
                ScreenMessages.PostScreenMessage(FlightGlobals.GetNotClearToSaveStatusReason(status, "return to Space Center"), 3f, ScreenMessageStyle.UPPER_CENTER);
            }
        }

        public static void TryGoToTrackingStation()
        {
            if (HighLogic.CurrentGame == null || !HighLogic.CurrentGame.Parameters.Flight.CanLeaveToTrackingStation)
            {
                ScreenMessages.PostScreenMessage("Switching to Tracking Station is disabled in current game mode.", 3f, ScreenMessageStyle.UPPER_CENTER);
                return;
            }
            ClearToSaveStatus status = FlightGlobals.ClearToSave();
            if (status == ClearToSaveStatus.CLEAR)
            {
                GamePersistence.SaveGame("persistent", HighLogic.SaveFolder, SaveMode.OVERWRITE);
                HighLogic.LoadScene(GameScenes.TRACKSTATION);
            }
            else
            {
                ScreenMessages.PostScreenMessage(FlightGlobals.GetNotClearToSaveStatusReason(status, "switch to Tracking Station"), 3f, ScreenMessageStyle.UPPER_CENTER);
            }
        }
    }
}
