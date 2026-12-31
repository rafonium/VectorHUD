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
    /// Master VectorHUD Settings (Alt+F8) + Separate Mod App Launcher Window (DESIGN_GUIDE.md + settings-apps.html):
    /// - Fixed-height header-draggable Master Settings (424x316): LAYOUT | MODULES (visibility + per-module layout variants
    ///   DEF / H-SLIM / VERT / V-SLIM + 1-click scene presets) | STYLE + single APPS footer button.
    /// - Separate header-draggable Mod App Launcher (278x286): ALL | MODS | STOCK filter, search, 3-col matte tile grid.
    /// - Zero visual bloat, zero spin arrows, immediate live preview on every toggle.
    /// </summary>
    public sealed class SettingsAppsWidget
    {
        private readonly VectorHudSettings _cfg;
        private readonly StockHudManager _stock;
        private readonly MechJebBridge _mj;
        private readonly FmrsBridge _fmrs;
        private readonly TrajectoriesBridge _trj;
        private readonly FarBridge _far;
        private readonly TwpBridge _twp;
        private readonly MoarConicsBridge _mc;
        private readonly AppLauncherBridge _apps;
        private readonly Func<HudSceneProfile> _getProfile;
        private readonly Func<bool> _getEditMode;
        private readonly Action<bool> _setEditMode;
        private readonly Action _onLayoutReset;
        private readonly Action _onStyleOrVisibilityChanged;
        private readonly Action<float> _onBoxOpacityChanged;
        private readonly Action<string, WidgetLayoutVariant> _onVariantChanged;
        private readonly Action<WidgetLayoutVariant> _onBatchVariantPreset;
        private readonly Action _onOpenShortcuts;

        private PopupFrame _settingsPopup;
        private PopupFrame _appsPopup;

        // Settings Tabs
        private readonly VectorRectGraphic[] _tabBgs = new VectorRectGraphic[3];
        private readonly TextMeshProUGUI[] _tabLbls = new TextMeshProUGUI[3];
        private readonly GameObject[] _tabPanes = new GameObject[3];

        // LAYOUT controls
        private VectorRectGraphic _lockBg, _editBg, _snapBg;
        private TextMeshProUGUI _lockLbl, _editLbl, _snapLbl, _profileLbl, _editHintLbl;
        private readonly VectorRectGraphic[] _stockBgs = new VectorRectGraphic[13];
        private readonly TextMeshProUGUI[] _stockLbls = new TextMeshProUGUI[13];

        // MODULES controls (visibility + per-module layout variant matrix + batch presets)
        private readonly string[] _modIds = { "nav", "altimetry", "staging", "maneuver", "resources", "crew", "timewarp", "pinned" };
        private readonly string[] _modNames = { "NAVBALL", "ALTIMETRY", "STAGING", "MANEUVER", "SYSTEMS", "CREW", "TIMEWARP", "SHORTCUTS" };
        private readonly WidgetLayoutVariant[] _varOrder =
        {
            WidgetLayoutVariant.Default,
            WidgetLayoutVariant.HorizontalSlim,
            WidgetLayoutVariant.Vertical,
            WidgetLayoutVariant.VerticalSlim
        };
        private readonly string[] _varLabels = { "DEF", "H-SLIM", "VERT", "V-SLIM" };
        private TextMeshProUGUI _modProfileLbl;
        private readonly VectorRectGraphic[] _batchPresetBgs = new VectorRectGraphic[4];
        private readonly TextMeshProUGUI[] _batchPresetLbls = new TextMeshProUGUI[4];
        private readonly VectorRectGraphic[] _modBgs = new VectorRectGraphic[8];
        private readonly TextMeshProUGUI[] _modLbls = new TextMeshProUGUI[8];
        private readonly VectorRectGraphic[] _mapVisBgs = new VectorRectGraphic[8];
        private readonly TextMeshProUGUI[] _mapVisLbls = new TextMeshProUGUI[8];
        private readonly VectorRectGraphic[,] _varBgs = new VectorRectGraphic[8, 4];
        private readonly TextMeshProUGUI[,] _varLbls = new TextMeshProUGUI[8, 4];
        private TextMeshProUGUI _mapColHdr;

        // STYLE controls
        private readonly VectorRectGraphic[] _themeBgs = new VectorRectGraphic[3];
        private readonly TextMeshProUGUI[] _themeLbls = new TextMeshProUGUI[3];
        private VectorRectGraphic _fmtAutoBg, _fmtKspBg, _guidMjBg, _guidSasBg, _profOffBg, _profOnBg;
        private TextMeshProUGUI _fmtAutoLbl, _fmtKspLbl, _guidMjLbl, _guidSasLbl, _profOffLbl, _profOnLbl;
        private Slider _opacitySlider;
        private TextMeshProUGUI _opacityValLbl;
        private VectorRectGraphic _opacityFill;
        private readonly float[] _scalePresets = { 0.85f, 0.95f, 1.00f, 1.10f, 1.20f };
        private readonly VectorRectGraphic[] _scaleBgs = new VectorRectGraphic[5];
        private readonly TextMeshProUGUI[] _scaleLbls = new TextMeshProUGUI[5];

        // Footer APPS trigger + profiler readout
        private VectorRectGraphic _appsBtnBg;
        private TextMeshProUGUI _appsBtnLbl, _profReadoutLbl;

        // App Launcher Popup controls
        private TMP_InputField _appSearch;
        private RectTransform _appGridContent;
        private TextMeshProUGUI _appCountLbl;
        private readonly VectorRectGraphic[] _appFilterBgs = new VectorRectGraphic[3];
        private readonly TextMeshProUGUI[] _appFilterLbls = new TextMeshProUGUI[3];
        private int _appFilter; // 0=ALL, 1=MODS, 2=STOCK

        private int _activeTab;

        public SettingsAppsWidget(
            Transform canvasRoot,
            VectorHudSettings cfg,
            StockHudManager stock,
            MechJebBridge mj,
            FmrsBridge fmrs,
            TrajectoriesBridge trj,
            FarBridge far,
            TwpBridge twp,
            AppLauncherBridge apps,
            Func<HudSceneProfile> getProfile,
            Func<bool> getEditMode,
            Action<bool> setEditMode,
            Action onLayoutReset,
            Action onStyleOrVisibilityChanged,
            Action<float> onBoxOpacityChanged,
            Action<string, WidgetLayoutVariant> onVariantChanged = null,
            Action<WidgetLayoutVariant> onBatchVariantPreset = null,
            MoarConicsBridge mc = null,
            Action onOpenShortcuts = null)
        {
            _cfg = cfg;
            _stock = stock;
            _mj = mj;
            _fmrs = fmrs;
            _trj = trj;
            _far = far;
            _twp = twp;
            _mc = mc;
            _apps = apps;
            _getProfile = getProfile;
            _getEditMode = getEditMode;
            _setEditMode = setEditMode;
            _onLayoutReset = onLayoutReset;
            _onStyleOrVisibilityChanged = onStyleOrVisibilityChanged;
            _onBoxOpacityChanged = onBoxOpacityChanged;
            _onVariantChanged = onVariantChanged;
            _onBatchVariantPreset = onBatchVariantPreset;
            _onOpenShortcuts = onOpenShortcuts;

            BuildSettingsPopup(canvasRoot);
            BuildAppLauncherPopup(canvasRoot);
            SwitchTab(0);
        }

        public void ToggleSettings()
        {
            if (_settingsPopup.IsOpen) _settingsPopup.Hide();
            else
            {
                RefreshSettingsUI();
                _settingsPopup.Show();
            }
        }

        public void ToggleApps()
        {
            if (_appsPopup.IsOpen) _appsPopup.Hide();
            else
            {
                _apps.Refresh();
                RebuildAppGrid();
                _appsPopup.Show();
            }
        }

        public void UpdateProfilerText(string text)
        {
            if (_profReadoutLbl != null && _settingsPopup.IsOpen)
                _profReadoutLbl.text = _cfg.ShowProfiler ? text : string.Empty;
        }

        private void BuildSettingsPopup(Transform canvasRoot)
        {
            _settingsPopup = PopupFrame.Create("Settings", canvasRoot, 424f, 316f, 26f, 28f);
            _settingsPopup.OnClosed += () => _cfg.SaveAll();

            var title = VectorResources.CreateText("Title", _settingsPopup.HeaderRect, "VECTORHUD", 9f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(title.rectTransform, 10f, 6f, 96f, 14f);

            string[] tabs = { "LAYOUT", "MODULES", "STYLE" };
            for (int i = 0; i < 3; i++)
            {
                int idx = i;
                VectorResources.CreateButton("Tab_" + tabs[i], _settingsPopup.HeaderRect, tabs[i], 7.5f, () => SwitchTab(idx), out _tabBgs[i], out _tabLbls[i]);
                VectorResources.SetTopLeft(_tabBgs[i].rectTransform, 132f + i * 74f, 4f, 70f, 18f);
            }

            // TAB 0: LAYOUT
            _tabPanes[0] = VectorResources.CreateUIObject("PaneLayout", _settingsPopup.BodyRect);
            VectorResources.Stretch(_tabPanes[0].GetComponent<RectTransform>());
            BuildLayoutTab(_tabPanes[0].transform);

            // TAB 1: MODULES
            _tabPanes[1] = VectorResources.CreateUIObject("PaneModules", _settingsPopup.BodyRect);
            VectorResources.Stretch(_tabPanes[1].GetComponent<RectTransform>());
            BuildModulesTab(_tabPanes[1].transform);

            // TAB 2: STYLE
            _tabPanes[2] = VectorResources.CreateUIObject("PaneStyle", _settingsPopup.BodyRect);
            VectorResources.Stretch(_tabPanes[2].GetComponent<RectTransform>());
            BuildStyleTab(_tabPanes[2].transform);

            // FOOTER: APPS + KEYS triggers (left) + Profiler (center) + SAVE (right)
            VectorResources.CreateButton("AppsTrigger", _settingsPopup.FooterRect, "APPS", 8.2f, ToggleApps, out _appsBtnBg, out _appsBtnLbl);
            VectorResources.SetButtonStyle(_appsBtnBg, _appsBtnLbl, VectorResources.AccentFill, VectorResources.Accent, VectorResources.Accent);
            VectorResources.SetTopLeft(_appsBtnBg.rectTransform, 8f, 5f, 64f, 18f);

            if (_onOpenShortcuts != null)
            {
                VectorResources.CreateButton("KeysTrigger", _settingsPopup.FooterRect, "KEYS", 8.2f, () => _onOpenShortcuts(), out var kBg, out var kLbl);
                VectorResources.SetButtonStyle(kBg, kLbl, VectorResources.Surface1, VectorResources.LineStrong, VectorResources.Fg);
                VectorResources.SetTopLeft(kBg.rectTransform, 76f, 5f, 64f, 18f);
            }

            _profReadoutLbl = VectorResources.CreateText("ProfLbl", _settingsPopup.FooterRect, "", 8f, VectorResources.FgMuted, TextAlignmentOptions.Center);
            VectorResources.SetTopLeft(_profReadoutLbl.rectTransform, 146f, 5f, 206f, 18f);

            VectorResources.CreateButton("SaveCfg", _settingsPopup.FooterRect, "SAVE", 8f, () => _cfg.SaveAll(), out var sBg, out var sLbl);
            VectorResources.SetButtonStyle(sBg, sLbl, VectorResources.OkFill, VectorResources.Ok, VectorResources.Ok);
            VectorResources.SetTopLeft(sBg.rectTransform, 360f, 5f, 56f, 18f);
        }

        private void BuildLayoutTab(Transform p)
        {
            var mLbl = VectorResources.CreateText("ML", p, "HUD MODE", 8f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(mLbl.rectTransform, 2f, 6f, 74f, 16f);

            VectorResources.CreateButton("LockBtn", p, "LOCK", 8f, () => { _setEditMode(false); RefreshSettingsUI(); }, out _lockBg, out _lockLbl);
            VectorResources.SetTopLeft(_lockBg.rectTransform, 78f, 4f, 54f, 20f);

            VectorResources.CreateButton("EditBtn", p, "EDIT", 8f, () => { _setEditMode(true); RefreshSettingsUI(); }, out _editBg, out _editLbl);
            VectorResources.SetTopLeft(_editBg.rectTransform, 135f, 4f, 54f, 20f);

            VectorResources.CreateButton("SnapBtn", p, "SNAP", 8f, () =>
            {
                _cfg.SnapToEdges = !_cfg.SnapToEdges;
                _cfg.SaveAll();
                RefreshSettingsUI();
            }, out _snapBg, out _snapLbl);
            VectorResources.SetTopLeft(_snapBg.rectTransform, 196f, 4f, 74f, 20f);

            VectorResources.CreateButton("ResetBtn", p, "RESET", 8f, () => { _onLayoutReset(); RefreshSettingsUI(); }, out var rBg, out var rLbl);
            VectorResources.SetButtonStyle(rBg, rLbl, VectorResources.DangerFill, new Color(0.937f, 0.267f, 0.267f, 0.45f), VectorResources.Danger);
            VectorResources.SetTopLeft(rBg.rectTransform, 342f, 4f, 64f, 20f);

            _profileLbl = VectorResources.CreateText("Prof", p, "PROFILE · FLIGHT", 8f, VectorResources.Accent, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(_profileLbl.rectTransform, 2f, 33f, 180f, 16f);

            _editHintLbl = VectorResources.CreateText("EditHint", p, "DRAG MOVE · RMB SHAPE", 7.4f, VectorResources.Accent, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(_editHintLbl.rectTransform, 186f, 33f, 220f, 16f);
            _editHintLbl.gameObject.SetActive(false);

            var seam = VectorResources.CreatePanel("Seam", p, VectorResources.LineSoft, Color.clear, 0f);
            VectorResources.SetTopLeft(seam.rectTransform, 0f, 55f, 408f, 1f);

            var sLbl = VectorResources.CreateText("SL", p, "HIDE STOCK & MOD UI", 8f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(sLbl.rectTransform, 2f, 63f, 180f, 16f);

            string[] stockNames = { "NAVBALL", "ALTIMETER", "STAGING", "TIMEWARP", "PORTRAITS", "APP BAR", "MECHJEB", "KER HUD", "BETTERTW", "FMRS", "TRAJ UI", "TWP UI", "MOARCON" };
            for (int i = 0; i < 13; i++)
            {
                int idx = i;
                int row = i / 3;
                int col = i % 3;
                VectorResources.CreateButton("Stk_" + i, p, stockNames[i], 7.8f, () => ToggleStockFlag(idx), out _stockBgs[i], out _stockLbls[i]);
                VectorResources.SetTopLeft(_stockBgs[i].rectTransform, col * 138f, 85f + row * 28f, 132f, 23f);
            }
        }

        private void BuildModulesTab(Transform p)
        {
            // Top bar: FLT / MAP headers + 1-click Batch Layout Presets (DEF / H-SLIM / VERT / V-SLIM)
            _modProfileLbl = VectorResources.CreateText("ModProf", p, "FLIGHT", 7.6f, VectorResources.Ok, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(_modProfileLbl.rectTransform, 4f, 4f, 84f, 16f);

            _mapColHdr = VectorResources.CreateText("MapHdr", p, "MAP", 7.2f, VectorResources.Accent, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.SetTopLeft(_mapColHdr.rectTransform, 92f, 4f, 35f, 16f);

            for (int v = 0; v < 4; v++)
            {
                WidgetLayoutVariant preset = _varOrder[v];
                VectorResources.CreateButton("AllVar_" + v, p, _varLabels[v], 7.2f, () =>
                {
                    _onBatchVariantPreset?.Invoke(preset);
                    RefreshSettingsUI();
                }, out _batchPresetBgs[v], out _batchPresetLbls[v]);
                VectorResources.SetTopLeft(_batchPresetBgs[v].rectTransform, 132f + v * 69f, 2f, 67f, 19f);
            }

            var seam = VectorResources.CreatePanel("ModSeam", p, VectorResources.LineSoft, Color.clear, 0f);
            VectorResources.SetTopLeft(seam.rectTransform, 0f, 25f, 408f, 1f);

            // 8 module rows: Left Flight visibility + Middle MAP visibility pill + Right 4-column shared shape picker
            for (int i = 0; i < _modIds.Length; i++)
            {
                string id = _modIds[i];
                float y = 30f + i * 27f;

                VectorResources.CreateButton("Mod_" + id, p, _modNames[i], 7.6f, () =>
                {
                    HudSceneProfile cur = _getProfile();
                    HudSceneProfile targetProf = cur == HudSceneProfile.TrackingStation ? HudSceneProfile.TrackingStation : HudSceneProfile.Flight;
                    _cfg.SetWidgetVisible(targetProf, id, !_cfg.IsWidgetVisible(targetProf, id));
                    _onStyleOrVisibilityChanged();
                    RefreshSettingsUI();
                }, out _modBgs[i], out _modLbls[i]);
                _modLbls[i].alignment = TextAlignmentOptions.MidlineLeft;
                VectorResources.Stretch(_modLbls[i].rectTransform, 6f, 0f, 3f, 0f);
                VectorResources.SetTopLeft(_modBgs[i].rectTransform, 0f, y, 89f, 23f);

                VectorResources.CreateButton("MapVis_" + id, p, "MAP", 7.0f, () =>
                {
                    _cfg.SetWidgetVisible(HudSceneProfile.MapView, id, !_cfg.IsWidgetVisible(HudSceneProfile.MapView, id));
                    _onStyleOrVisibilityChanged();
                    RefreshSettingsUI();
                }, out _mapVisBgs[i], out _mapVisLbls[i]);
                VectorResources.SetTopLeft(_mapVisBgs[i].rectTransform, 92f, y, 35f, 23f);

                for (int v = 0; v < 4; v++)
                {
                    WidgetLayoutVariant variant = _varOrder[v];
                    bool supported = VectorHudSettings.SupportsVariant(id, variant);
                    var btn = VectorResources.CreateButton($"Var_{id}_{v}", p, supported ? _varLabels[v] : "·", 7.3f,
                        supported ? (Action)(() =>
                        {
                            _onVariantChanged?.Invoke(id, variant);
                            RefreshSettingsUI();
                        }) : null,
                        out _varBgs[i, v], out _varLbls[i, v]);
                    VectorResources.SetTopLeft(_varBgs[i, v].rectTransform, 132f + v * 69f, y, 67f, 23f);
                    if (!supported)
                    {
                        btn.interactable = false;
                        VectorResources.SetButtonStyle(_varBgs[i, v], _varLbls[i, v], VectorResources.WellBg, VectorResources.LineSoft, VectorResources.FgDim);
                    }
                }
            }
        }

        private void BuildStyleTab(Transform p)
        {
            // NavBall Theme (y = 6..30)
            var tLbl = VectorResources.CreateText("TL", p, "NAVBALL", 8f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(tLbl.rectTransform, 2f, 10f, 88f, 16f);

            string[] tNames = { "SPACEX", "MATTE", "MONO" };
            for (int i = 0; i < 3; i++)
            {
                NavBallTheme theme = (NavBallTheme)i;
                VectorResources.CreateButton("Th_" + i, p, tNames[i], 8f, () =>
                {
                    _cfg.NavTheme = theme;
                    _onStyleOrVisibilityChanged();
                    RefreshSettingsUI();
                }, out _themeBgs[i], out _themeLbls[i]);
                VectorResources.SetTopLeft(_themeBgs[i].rectTransform, 100f + i * 103f, 6f, 99f, 24f);
            }

            // Altitude Format (y = 44..68)
            var aLbl = VectorResources.CreateText("AL", p, "ALTITUDE", 8f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(aLbl.rectTransform, 2f, 48f, 88f, 16f);

            VectorResources.CreateButton("FmtAuto", p, "AUTO (m/km/Mm)", 8f, () =>
            {
                _cfg.AltitudeFormat = AltitudeFormatMode.AutoMetric;
                _onStyleOrVisibilityChanged();
                RefreshSettingsUI();
            }, out _fmtAutoBg, out _fmtAutoLbl);
            VectorResources.SetTopLeft(_fmtAutoBg.rectTransform, 100f, 44f, 150f, 24f);

            VectorResources.CreateButton("FmtKsp", p, "STOCK (m/K/M)", 8f, () =>
            {
                _cfg.AltitudeFormat = AltitudeFormatMode.StockKsp;
                _onStyleOrVisibilityChanged();
                RefreshSettingsUI();
            }, out _fmtKspBg, out _fmtKspLbl);
            VectorResources.SetTopLeft(_fmtKspBg.rectTransform, 255f, 44f, 150f, 24f);

            // Global Scale (y = 82..106)
            var scLbl = VectorResources.CreateText("ScL", p, "UI SCALE", 8f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(scLbl.rectTransform, 2f, 86f, 88f, 16f);

            for (int i = 0; i < _scalePresets.Length; i++)
            {
                float sc = _scalePresets[i];
                VectorResources.CreateButton("Sc_" + i, p, $"{Mathf.RoundToInt(sc * 100)}%", 8f, () =>
                {
                    _cfg.MasterScale = sc;
                    _onStyleOrVisibilityChanged();
                    RefreshSettingsUI();
                }, out _scaleBgs[i], out _scaleLbls[i]);
                VectorResources.SetTopLeft(_scaleBgs[i].rectTransform, 100f + i * 62f, 82f, 58f, 24f);
            }

            // Module Box Opacity Slider (y = 120..144; affects ONLY module panel boxes, never buttons/text/icons!)
            var opLbl = VectorResources.CreateText("OpL", p, "BOX OPACITY", 8f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(opLbl.rectTransform, 2f, 124f, 92f, 16f);

            var slGo = VectorResources.CreateUIObject("BoxOpacitySlider", p);
            VectorResources.SetTopLeft(slGo.GetComponent<RectTransform>(), 100f, 124f, 256f, 16f);
            var slTrack = VectorResources.CreatePanel("Track", slGo.transform, VectorResources.Surface2, VectorResources.Line, 1f, true);
            VectorResources.Stretch(slTrack.rectTransform, 0f, 5f, 0f, 5f);

            _opacityFill = VectorResources.CreatePanel("Fill", slTrack.transform, Color.clear, Color.clear, 0f, false);
            _opacityFill.UseProgressFill = true;
            _opacityFill.ProgressColor = VectorResources.Accent;
            VectorResources.Stretch(_opacityFill.rectTransform, 1f, 1f, 1f, 1f);

            var handleArea = VectorResources.CreateUIObject("HandleArea", slGo.transform);
            VectorResources.Stretch(handleArea.GetComponent<RectTransform>(), 4f, 0f, 4f, 0f);
            var handleImg = VectorResources.CreatePanel("Handle", handleArea.transform, VectorResources.Accent, VectorResources.WellBg, 1f, true);
            handleImg.rectTransform.sizeDelta = new Vector2(8f, 14f);

            _opacitySlider = slGo.AddComponent<Slider>();
            _opacitySlider.minValue = 0f;
            _opacitySlider.maxValue = 100f;
            _opacitySlider.wholeNumbers = true;
            _opacitySlider.handleRect = handleImg.rectTransform;
            _opacitySlider.onValueChanged.AddListener(v =>
            {
                float op = Mathf.Clamp01(v * 0.01f);
                _cfg.BoxOpacity = op;
                SyncOpacitySliderVisual(op);
                _onBoxOpacityChanged?.Invoke(op);
            });

            _opacityValLbl = VectorResources.CreateText("OpVal", p, "100%", 8.5f, VectorResources.Accent, TextAlignmentOptions.Right, FontStyles.Bold);
            VectorResources.SetTopLeft(_opacityValLbl.rectTransform, 360f, 122f, 44f, 20f);

            // Guidance Rail Backend (y = 158..182; SmartASS vs KSP Stock SAS; ATT always uses SmartASS)
            var gLbl = VectorResources.CreateText("GL", p, "GUIDANCE", 8f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(gLbl.rectTransform, 2f, 162f, 88f, 16f);

            VectorResources.CreateButton("GuidMj", p, "SMARTASS (MJ)", 7.8f, () =>
            {
                _cfg.UseStockSasForGuidance = false;
                _onStyleOrVisibilityChanged();
                RefreshSettingsUI();
            }, out _guidMjBg, out _guidMjLbl);
            VectorResources.SetTopLeft(_guidMjBg.rectTransform, 100f, 158f, 150f, 24f);

            VectorResources.CreateButton("GuidSas", p, "KSP SAS (ATT=MJ)", 7.6f, () =>
            {
                _cfg.UseStockSasForGuidance = true;
                _onStyleOrVisibilityChanged();
                RefreshSettingsUI();
            }, out _guidSasBg, out _guidSasLbl);
            VectorResources.SetTopLeft(_guidSasBg.rectTransform, 255f, 158f, 150f, 24f);

            // Micro-Profiler toggle (y = 196..220)
            var prLbl = VectorResources.CreateText("PrL", p, "PROFILER", 8f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(prLbl.rectTransform, 2f, 200f, 88f, 16f);

            VectorResources.CreateButton("PrOff", p, "OFF", 8f, () => { _cfg.ShowProfiler = false; RefreshSettingsUI(); }, out _profOffBg, out _profOffLbl);
            VectorResources.SetTopLeft(_profOffBg.rectTransform, 100f, 196f, 72f, 24f);

            VectorResources.CreateButton("PrOn", p, "ON", 8f, () => { _cfg.ShowProfiler = true; RefreshSettingsUI(); }, out _profOnBg, out _profOnLbl);
            VectorResources.SetTopLeft(_profOnBg.rectTransform, 176f, 196f, 72f, 24f);
        }

        private void SyncOpacitySliderVisual(float op)
        {
            int pct = Mathf.RoundToInt(Mathf.Clamp01(op) * 100f);
            if (_opacitySlider != null && Mathf.RoundToInt(_opacitySlider.value) != pct)
                _opacitySlider.SetValueWithoutNotify(pct);
            if (_opacityValLbl != null)
                _opacityValLbl.text = pct + "%";
            if (_opacityFill != null && Mathf.Abs(_opacityFill.ProgressEnd - op) > 0.002f)
            {
                _opacityFill.ProgressEnd = op;
                _opacityFill.SetVerticesDirty();
            }
        }

        private void BuildAppLauncherPopup(Transform canvasRoot)
        {
            _appsPopup = PopupFrame.Create("AppLauncher", canvasRoot, 278f, 286f, 26f, 22f);

            var title = VectorResources.CreateText("Title", _appsPopup.HeaderRect, "APPS", 9f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(title.rectTransform, 10f, 6f, 50f, 14f);

            string[] filters = { "ALL", "MODS", "STOCK" };
            for (int i = 0; i < 3; i++)
            {
                int f = i;
                VectorResources.CreateButton("AF_" + i, _appsPopup.HeaderRect, filters[i], 7f, () =>
                {
                    _appFilter = f;
                    RefreshAppFilters();
                    RebuildAppGrid();
                }, out _appFilterBgs[i], out _appFilterLbls[i]);
                VectorResources.SetTopLeft(_appFilterBgs[i].rectTransform, 64f + i * 48f, 4f, 45f, 18f);
            }

            VectorResources.CreateButton("RefApps", _appsPopup.HeaderRect, "", 10f, () =>
            {
                _apps.Refresh();
                RebuildAppGrid();
            }, out var rBg, out _);
            rBg.Glyph = VectorGlyphType.Refresh;
            rBg.GlyphColor = VectorResources.Fg2;
            rBg.SetVerticesDirty();
            VectorResources.SetTopLeft(rBg.rectTransform, 224f, 4f, 22f, 18f);

            _appSearch = VectorResources.CreateInputField("AppSearch", _appsPopup.BodyRect, "", "Filter apps...", 9f,
                TMP_InputField.ContentType.Standard, TextAlignmentOptions.MidlineLeft);
            VectorResources.SetTopLeft(_appSearch.GetComponent<RectTransform>(), 0f, 0f, 262f, 22f);
            _appSearch.onValueChanged.AddListener(_ => RebuildAppGrid());

            var scrollHost = VectorResources.CreateUIObject("AppScrollHost", _appsPopup.BodyRect);
            VectorResources.SetTopLeft(scrollHost.GetComponent<RectTransform>(), 0f, 28f, 262f, 198f);
            PopupFrame.CreateOverlayScrollView(scrollHost.transform, out _appGridContent);

            _appCountLbl = VectorResources.CreateText("AppCnt", _appsPopup.FooterRect, "0 APPS", 8f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft);
            VectorResources.SetTopLeft(_appCountLbl.rectTransform, 10f, 3f, 240f, 16f);

            RefreshAppFilters();
        }

        private void SwitchTab(int tab)
        {
            _activeTab = tab;
            for (int i = 0; i < 3; i++)
            {
                bool on = i == tab;
                _tabPanes[i].SetActive(on);
                VectorResources.SetButtonStyle(_tabBgs[i], _tabLbls[i],
                    on ? VectorResources.AccentFill : VectorResources.WellBg,
                    on ? VectorResources.Accent : VectorResources.Line,
                    on ? VectorResources.Accent : VectorResources.FgMuted);
            }
            RefreshSettingsUI();
        }

        private void ToggleStockFlag(int idx)
        {
            switch (idx)
            {
                case 0: _cfg.HideStockNavBall = !_cfg.HideStockNavBall; break;
                case 1: _cfg.HideStockAltimeter = !_cfg.HideStockAltimeter; break;
                case 2: _cfg.HideStockStaging = !_cfg.HideStockStaging; break;
                case 3: _cfg.HideStockTimeWarp = !_cfg.HideStockTimeWarp; break;
                case 4: _cfg.HideStockCrewPortraits = !_cfg.HideStockCrewPortraits; break;
                case 5: _cfg.HideStockAppLauncher = !_cfg.HideStockAppLauncher; break;
                case 6: _cfg.HideMechJebMenu = !_cfg.HideMechJebMenu; break;
                case 7: _cfg.HideKerHud = !_cfg.HideKerHud; break;
                case 8: _cfg.HideBetterTimeWarp = !_cfg.HideBetterTimeWarp; break;
                case 9: _cfg.HideFmrsUi = !_cfg.HideFmrsUi; break;
                case 10: _cfg.HideTrajectoriesUi = !_cfg.HideTrajectoriesUi; break;
                case 11: _cfg.HideTwpUi = !_cfg.HideTwpUi; break;
                case 12: _cfg.HideMoarConicsUi = !_cfg.HideMoarConicsUi; break;
            }
            _stock.Apply(_cfg, _mj, _fmrs, _trj, _far, _twp, _mc);
            RefreshSettingsUI();
        }

        public void RefreshSettingsUI()
        {
            bool edit = _getEditMode();
            VectorResources.SetButtonStyle(_lockBg, _lockLbl, !edit ? VectorResources.Fg : VectorResources.Surface1, VectorResources.Line, !edit ? VectorResources.WellBg : VectorResources.Fg2);
            VectorResources.SetButtonStyle(_editBg, _editLbl, edit ? VectorResources.AccentFill : VectorResources.Surface1, edit ? VectorResources.Accent : VectorResources.Line, edit ? VectorResources.Accent : VectorResources.Fg2);

            _snapLbl.text = _cfg.SnapToEdges ? "SNAP ON" : "SNAP OFF";
            VectorResources.SetButtonStyle(_snapBg, _snapLbl,
                _cfg.SnapToEdges ? VectorResources.AccentFill : VectorResources.Surface1,
                _cfg.SnapToEdges ? VectorResources.Accent : VectorResources.Line,
                _cfg.SnapToEdges ? VectorResources.Accent : VectorResources.FgMuted);

            HudSceneProfile prof = _getProfile();
            bool isTrack = prof == HudSceneProfile.TrackingStation;
            string profName = prof.ToString().ToUpperInvariant();
            _profileLbl.text = isTrack ? "PROFILE · TRACKING" : "SHARED FLT/MAP · " + profName;
            if (_editHintLbl != null) _editHintLbl.gameObject.SetActive(edit);
            if (_modProfileLbl != null) _modProfileLbl.text = isTrack ? "TRACKING" : "FLIGHT";
            if (_mapColHdr != null) _mapColHdr.gameObject.SetActive(!isTrack);

            bool[] stockFlags =
            {
                _cfg.HideStockNavBall, _cfg.HideStockAltimeter, _cfg.HideStockStaging,
                _cfg.HideStockTimeWarp, _cfg.HideStockCrewPortraits, _cfg.HideStockAppLauncher,
                _cfg.HideMechJebMenu, _cfg.HideKerHud, _cfg.HideBetterTimeWarp, _cfg.HideFmrsUi,
                _cfg.HideTrajectoriesUi, _cfg.HideTwpUi, _cfg.HideMoarConicsUi
            };
            for (int i = 0; i < 13; i++)
            {
                bool on = stockFlags[i];
                VectorResources.SetButtonStyle(_stockBgs[i], _stockLbls[i],
                    on ? VectorResources.AmberFill : VectorResources.Surface1,
                    on ? VectorResources.Amber : VectorResources.Line,
                    on ? VectorResources.Amber : VectorResources.FgMuted);
            }

            // Refresh batch preset highlight (reads shared geometry!)
            for (int v = 0; v < 4; v++)
            {
                WidgetLayoutVariant preset = _varOrder[v];
                bool allMatch = true;
                for (int i = 0; i < _modIds.Length; i++)
                {
                    if (isTrack && _modIds[i] != "altimetry" && _modIds[i] != "timewarp")
                        continue;
                    var geom = _cfg.GetGeometryEntry(prof, _modIds[i]);
                    if (geom.Variant != VectorHudSettings.ResolveBatchPresetVariant(_modIds[i], preset))
                    {
                        allMatch = false;
                        break;
                    }
                }
                VectorResources.SetButtonStyle(_batchPresetBgs[v], _batchPresetLbls[v],
                    allMatch ? VectorResources.AccentFill : VectorResources.WellBg,
                    allMatch ? VectorResources.Accent : VectorResources.Line,
                    allMatch ? VectorResources.Accent : VectorResources.Fg2);
            }

            for (int i = 0; i < _modIds.Length; i++)
            {
                string id = _modIds[i];
                var geom = _cfg.GetGeometryEntry(prof, id);
                HudSceneProfile mainVisProf = isTrack ? HudSceneProfile.TrackingStation : HudSceneProfile.Flight;
                bool vis = _cfg.IsWidgetVisible(mainVisProf, id);
                VectorResources.SetButtonStyle(_modBgs[i], _modLbls[i],
                    vis ? VectorResources.OkFill : VectorResources.Surface1,
                    vis ? VectorResources.Ok : VectorResources.Line,
                    vis ? VectorResources.Ok : VectorResources.FgMuted);

                if (_mapVisBgs[i] != null)
                {
                    _mapVisBgs[i].gameObject.SetActive(!isTrack);
                    if (!isTrack)
                    {
                        bool mapVis = _cfg.IsWidgetVisible(HudSceneProfile.MapView, id);
                        VectorResources.SetButtonStyle(_mapVisBgs[i], _mapVisLbls[i],
                            mapVis ? VectorResources.AccentFill : VectorResources.WellBg,
                            mapVis ? VectorResources.Accent : VectorResources.Line,
                            mapVis ? VectorResources.Accent : VectorResources.FgDim);
                    }
                }

                for (int v = 0; v < 4; v++)
                {
                    WidgetLayoutVariant variant = _varOrder[v];
                    if (!VectorHudSettings.SupportsVariant(id, variant)) continue;
                    bool sel = geom.Variant == variant;
                    VectorResources.SetButtonStyle(_varBgs[i, v], _varLbls[i, v],
                        sel ? VectorResources.AccentFill : VectorResources.Surface1,
                        sel ? VectorResources.Accent : VectorResources.Line,
                        sel ? VectorResources.Accent : VectorResources.Fg2);
                }
            }

            for (int i = 0; i < 3; i++)
            {
                bool on = (int)_cfg.NavTheme == i;
                VectorResources.SetButtonStyle(_themeBgs[i], _themeLbls[i],
                    on ? VectorResources.AccentFill : VectorResources.Surface1,
                    on ? VectorResources.Accent : VectorResources.Line,
                    on ? VectorResources.Accent : VectorResources.Fg2);
            }

            bool isAuto = _cfg.AltitudeFormat == AltitudeFormatMode.AutoMetric;
            VectorResources.SetButtonStyle(_fmtAutoBg, _fmtAutoLbl, isAuto ? VectorResources.AccentFill : VectorResources.Surface1, isAuto ? VectorResources.Accent : VectorResources.Line, isAuto ? VectorResources.Accent : VectorResources.Fg2);
            VectorResources.SetButtonStyle(_fmtKspBg, _fmtKspLbl, !isAuto ? VectorResources.AccentFill : VectorResources.Surface1, !isAuto ? VectorResources.Accent : VectorResources.Line, !isAuto ? VectorResources.Accent : VectorResources.Fg2);

            for (int i = 0; i < _scalePresets.Length; i++)
            {
                bool on = Mathf.Abs(_cfg.MasterScale - _scalePresets[i]) < 0.02f;
                VectorResources.SetButtonStyle(_scaleBgs[i], _scaleLbls[i],
                    on ? VectorResources.AccentFill : VectorResources.Surface1,
                    on ? VectorResources.Accent : VectorResources.Line,
                    on ? VectorResources.Accent : VectorResources.Fg2);
            }

            SyncOpacitySliderVisual(_cfg.BoxOpacity);

            bool useSas = _cfg.UseStockSasForGuidance;
            VectorResources.SetButtonStyle(_guidMjBg, _guidMjLbl, !useSas ? VectorResources.AccentFill : VectorResources.Surface1, !useSas ? VectorResources.Accent : VectorResources.Line, !useSas ? VectorResources.Accent : VectorResources.Fg2);
            VectorResources.SetButtonStyle(_guidSasBg, _guidSasLbl, useSas ? VectorResources.OkFill : VectorResources.Surface1, useSas ? VectorResources.Ok : VectorResources.Line, useSas ? VectorResources.Ok : VectorResources.Fg2);

            VectorResources.SetButtonStyle(_profOffBg, _profOffLbl, !_cfg.ShowProfiler ? VectorResources.Fg : VectorResources.Surface1, VectorResources.Line, !_cfg.ShowProfiler ? VectorResources.WellBg : VectorResources.Fg2);
            VectorResources.SetButtonStyle(_profOnBg, _profOnLbl, _cfg.ShowProfiler ? VectorResources.OkFill : VectorResources.Surface1, _cfg.ShowProfiler ? VectorResources.Ok : VectorResources.Line, _cfg.ShowProfiler ? VectorResources.Ok : VectorResources.Fg2);

            int unread = _apps.GetUnreadMessageCount();
            _appsBtnLbl.text = unread > 0 ? $"APPS ({unread})" : "APPS";
        }

        private void RefreshAppFilters()
        {
            for (int i = 0; i < 3; i++)
            {
                bool on = i == _appFilter;
                VectorResources.SetButtonStyle(_appFilterBgs[i], _appFilterLbls[i],
                    on ? VectorResources.AccentFill : VectorResources.WellBg,
                    on ? VectorResources.Accent : VectorResources.Line,
                    on ? VectorResources.Accent : VectorResources.FgMuted);
            }
        }

        private void RebuildAppGrid()
        {
            for (int i = _appGridContent.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(_appGridContent.GetChild(i).gameObject);

            string q = (_appSearch.text ?? string.Empty).Trim();
            var filtered = new List<AppLauncherEntry>();
            var all = _apps.Entries;

            for (int i = 0; i < all.Count; i++)
            {
                var e = all[i];
                if (_appFilter == 1 && !e.IsMod) continue;
                if (_appFilter == 2 && e.IsMod) continue;
                if (q.Length > 0 && e.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0
                                 && e.Code.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                filtered.Add(e);
            }

            // Build 3-column matte rows with REAL mod icon textures (or crisp initials fallback)
            int activeCount = 0;
            for (int i = 0; i < filtered.Count; i += 3)
            {
                var rowGo = VectorResources.CreateUIObject("AppRow_" + i, _appGridContent);
                var le = rowGo.AddComponent<LayoutElement>();
                le.preferredHeight = 50f;

                for (int c = 0; c < 3 && (i + c) < filtered.Count; c++)
                {
                    AppLauncherEntry entry = filtered[i + c];
                    bool act = entry.IsActive;
                    if (act) activeCount++;

                    VectorResources.CreateButton("Tile_" + entry.Id, rowGo.transform, "", 8f, () =>
                    {
                        entry.Toggle();
                        RebuildAppGrid();
                    }, out var bg, out _);

                    VectorResources.SetButtonStyle(bg, null,
                        act ? VectorResources.AccentFill : VectorResources.Surface1,
                        act ? VectorResources.Accent : VectorResources.Line,
                        Color.clear);
                    VectorResources.SetTopLeft(bg.rectTransform, c * 85f, 0f, 82f, 48f);

                    if (entry.IconTexture != null)
                    {
                        var iconGo = VectorResources.CreateUIObject("Icon", bg.transform);
                        var raw = iconGo.AddComponent<RawImage>();
                        raw.texture = entry.IconTexture;
                        raw.uvRect = entry.IconUvRect;
                        raw.color = act ? Color.white : new Color(0.92f, 0.94f, 0.98f, 0.92f);
                        raw.raycastTarget = false;
                        VectorResources.SetTopLeft(raw.rectTransform, 29f, 5f, 24f, 24f);
                    }
                    else if (entry.FallbackSprite != null)
                    {
                        var iconGo = VectorResources.CreateUIObject("IconSp", bg.transform);
                        var img = iconGo.AddComponent<Image>();
                        img.sprite = entry.FallbackSprite;
                        img.preserveAspect = true;
                        img.color = act ? Color.white : new Color(0.92f, 0.94f, 0.98f, 0.92f);
                        img.raycastTarget = false;
                        VectorResources.SetTopLeft(img.rectTransform, 29f, 5f, 24f, 24f);
                    }
                    else
                    {
                        var codeLbl = VectorResources.CreateText("Code", bg.transform, entry.Code, 9.5f,
                            act ? VectorResources.Accent : VectorResources.Fg, TextAlignmentOptions.Center, FontStyles.Bold);
                        VectorResources.SetTopLeft(codeLbl.rectTransform, 3f, 7f, 76f, 20f);
                    }

                    var nameLbl = VectorResources.CreateText("Name", bg.transform, entry.Name, 7.2f,
                        act ? VectorResources.Accent : VectorResources.Fg2, TextAlignmentOptions.Center, FontStyles.Normal, true);
                    VectorResources.SetTopLeft(nameLbl.rectTransform, 3f, 31f, 76f, 15f);
                }
            }

            _appCountLbl.text = $"{activeCount} ACTIVE · {filtered.Count} SHOWN";
        }
    }
}
