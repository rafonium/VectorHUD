using System;
using System.Collections.Generic;
using System.Diagnostics;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VectorHUD.Integrations;
using VectorHUD.Rendering;
using VectorHUD.Widgets;
using VectorHUD.Windowing;
using Debug = UnityEngine.Debug;

namespace VectorHUD.Core
{
    /// <summary>
    /// Flight scene bootstrapper for VectorHUD (Flight + Map View profiles).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public sealed class VectorHudFlightAddon : VectorHudController
    {
        protected override bool IsTrackingStationScene => false;
    }

    /// <summary>
    /// Tracking Station bootstrapper for VectorHUD (Tracking Station profile: TimeWarp + Altimetry/Orbit).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.TrackingStation, false)]
    public sealed class VectorHudTrackingAddon : VectorHudController
    {
        protected override bool IsTrackingStationScene => true;
    }

    /// <summary>
    /// Master lifecycle controller managing dedicated ScreenSpaceOverlay Canvas, soft-optional mod bridges,
    /// all 8 standalone HUD widgets, per-scene layout profiles (Flight/MapView/TrackingStation),
    /// F2 hide-UI sync, and built-in micro-profiler.
    /// </summary>
    public abstract class VectorHudController : MonoBehaviour
    {
        protected abstract bool IsTrackingStationScene { get; }

        private VectorHudSettings _cfg;
        private StockHudManager _stock;
        private MechJebBridge _mj;
        private MechJebAscentBridge _asc;
        private FmrsBridge _fmrs;
        private SystemHeatBridge _sh;
        private KerBridge _ker;
        private AppLauncherBridge _apps;

        private GameObject _canvasGo;
        private Canvas _rootCanvas;
        private readonly Dictionary<string, WidgetFrame> _frames = new Dictionary<string, WidgetFrame>(StringComparer.OrdinalIgnoreCase);

        // Widgets
        private NavControlWidget _nav;
        private AltimetryWidget _alt;
        private StagingWidget _stg;
        private ManeuverWidget _mnv;
        private ResourcesWidget _res;
        private CrewWidget _crew;
        private TimeWarpWidget _tw;
        private CommandPaletteWidget _palette;
        private SettingsAppsWidget _settings;
        private LaunchGuidancePopup _launchPopup;

        // Micro-profiler overlay
        private GameObject _profBadgeGo;
        private TextMeshProUGUI _profBadgeLbl;
        private readonly Stopwatch _sw = new Stopwatch();
        private double _emaMs;
        private long _lastMemBytes;
        private float _nextProfDisplay;

        private HudSceneProfile _profile;
        private bool _editMode;
        private bool _f2Hidden;
        private bool _leavingScene;

        private void Start()
        {
            try
            {
                _cfg = VectorHudSettings.LoadOrCreate();
                _stock = new StockHudManager();
                _mj = new MechJebBridge();
                _asc = new MechJebAscentBridge(_mj);
                _fmrs = new FmrsBridge();
                _sh = new SystemHeatBridge();
                _ker = new KerBridge(_sh);
                _apps = new AppLauncherBridge();

                _profile = IsTrackingStationScene
                    ? HudSceneProfile.TrackingStation
                    : (MapView.MapIsEnabled ? HudSceneProfile.MapView : HudSceneProfile.Flight);

                BuildRootCanvas();
                BuildWidgets();
                RegisterCommands();
                BindActiveVessel(FlightGlobals.ActiveVessel);
                ApplyProfileLayout(_profile);
                _stock.Apply(_cfg, _mj, _fmrs);

                GameEvents.onHideUI.Add(OnHideUI);
                GameEvents.onShowUI.Add(OnShowUI);
                GameEvents.OnMapEntered.Add(OnMapEntered);
                GameEvents.OnMapExited.Add(OnMapExited);
                GameEvents.onVesselChange.Add(OnVesselChanged);
                GameEvents.onVesselWasModified.Add(OnVesselModified);
                GameEvents.onFlightReady.Add(OnFlightReady);
                GameEvents.onGameSceneLoadRequested.Add(OnSceneLoadRequested);

                Debug.Log($"[VectorHUD] Initialized ({_profile}) | MJ2={_mj.IsMechJebInstalled} KER={_ker.IsKerInstalled} SH={_sh.IsSystemHeatInstalled} FMRS={_fmrs.IsInstalled}");
            }
            catch (Exception ex)
            {
                Debug.LogError("[VectorHUD] Failed to initialize: " + ex);
            }
        }

        private void BuildRootCanvas()
        {
            _canvasGo = new GameObject("VectorHUD_RootCanvas");
            _canvasGo.layer = 5;
            _rootCanvas = _canvasGo.AddComponent<Canvas>();
            _rootCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _rootCanvas.sortingOrder = 50;

            var scaler = _canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.scaleFactor = 1f;

            _canvasGo.AddComponent<GraphicRaycaster>();
        }

        private void BuildWidgets()
        {
            Transform root = _canvasGo.transform;

            _alt = new AltimetryWidget(root, _cfg, _ker);
            _tw = new TimeWarpWidget(root);
            RegisterFrame(_alt.Frame);
            RegisterFrame(_tw.Frame);

            if (!IsTrackingStationScene)
            {
                _launchPopup = new LaunchGuidancePopup(root, _asc, _fmrs);
                _nav = new NavControlWidget(root, _mj, _asc, _launchPopup, _cfg);
                _stg = new StagingWidget(root, _fmrs);
                _mnv = new ManeuverWidget(root, _mj);
                _res = new ResourcesWidget(root, _sh);
                _crew = new CrewWidget(root);
                _palette = new CommandPaletteWidget(root, _cfg, _mj);

                RegisterFrame(_nav.Frame);
                RegisterFrame(_stg.Frame);
                RegisterFrame(_mnv.Frame);
                RegisterFrame(_res.Frame);
                RegisterFrame(_crew.Frame);
                RegisterFrame(_palette.PinnedStripFrame);
            }

            _settings = new SettingsAppsWidget(
                root, _cfg, _stock, _mj, _fmrs, _apps,
                () => _profile,
                () => _editMode,
                SetEditMode,
                ResetActiveLayout,
                ApplyStyleAndVisibility);

            // Micro-profiler corner badge (hidden unless ShowProfiler == true)
            var profBg = VectorResources.CreatePanel("ProfilerBadge", root, VectorResources.PanelBg, VectorResources.Line, 1f);
            VectorResources.SetTopLeft(profBg.rectTransform, Screen.width - 146f, Screen.height - 22f, 140f, 18f);
            _profBadgeLbl = VectorResources.CreateText("PT", profBg.transform, "0.00ms · 0 B", 8f, VectorResources.Ok, TextAlignmentOptions.Center, FontStyles.Bold);
            VectorResources.Stretch(_profBadgeLbl.rectTransform);
            _profBadgeGo = profBg.gameObject;
            _profBadgeGo.SetActive(_cfg.ShowProfiler);
        }

        private void RegisterFrame(WidgetFrame frame)
        {
            _frames[frame.WidgetId] = frame;
            frame.OnGeometryChanged += f =>
            {
                f.WriteLayout(_cfg.GetLayout(_profile, f.WidgetId), _cfg.MasterScale);
            };
        }

        private void RegisterCommands()
        {
            if (_palette == null) return;

            _palette.RegisterBuiltIn("hud.edit", "Settings & Layout (Alt+F8)", "hud", () => _settings.ToggleSettings());
            _palette.RegisterBuiltIn("hud.palette", "Command Palette", "hud", () => _palette.TogglePalette());
            _palette.RegisterBuiltIn("hud.apps", "Mod App Launcher", "hud", () => _settings.ToggleApps());
            _palette.RegisterBuiltIn("hud.planner", "Flight Planner", "hud", () => _mnv?.OpenPlanner());
            _palette.RegisterBuiltIn("hud.launch", "Launch Guidance", "hud", () => _launchPopup?.Toggle(), () => _asc != null && _asc.IsEngaged);
            _palette.RegisterBuiltIn("act.launch.engage", "Launch: Engage / Disengage", "act", () => _asc?.ToggleEngage(FlightGlobals.ActiveVessel), () => _asc != null && _asc.IsEngaged);
            _palette.RegisterBuiltIn("act.execnode", "Execute Next Node", "act", () => _mnv?.ToggleExecNode(), () => _mj.IsNodeExecuting());
            if (_fmrs != null && _fmrs.IsInstalled)
            {
                _palette.RegisterBuiltIn("fmrs.panel", "FMRS: Recovery Panel", "hud", () => _stg?.OpenFmrsTab());
                _palette.RegisterBuiltIn("fmrs.arm", "FMRS: Toggle Arm", "act", () => _fmrs.IsArmed = !_fmrs.IsArmed, () => _fmrs.IsArmed);
                _palette.RegisterBuiltIn("fmrs.main", "FMRS: Jump to Main Mission", "act", () => _fmrs.JumpToMain());
            }
            _palette.RegisterBuiltIn("act.killrot", "Kill Rotation / Hold", "act", () =>
            {
                Vessel v = FlightGlobals.ActiveVessel;
                if (v != null) _mj.ApplyGuidance(v, GuidanceCommand.Hold, FlightGlobals.speedDisplayMode);
            });

            _palette.RebuildCatalog();
        }

        private void Update()
        {
            if (_canvasGo == null || _leavingScene) return;

            // Single-owner shortcut handling (avoid double-toggle in Flight where CommandPalette owns hud.edit!)
            if (_palette != null)
            {
                _palette.UpdateShortcuts();
            }
            else
            {
                bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
                if (alt && Input.GetKeyDown(KeyCode.F8))
                    _settings?.ToggleSettings();
            }

            // Continuously guard against KSP UIPanelTransition / KER SectionWindow / FMRS re-enabling hidden UI
            _stock?.Enforce(_cfg, _mj, _fmrs);

            if (_f2Hidden) return;

            _sw.Restart();

            Vessel v = FlightGlobals.ActiveVessel;
            _alt?.UpdateFrame(v, IsTrackingStationScene);
            _tw?.UpdateFrame(v, IsTrackingStationScene);

            if (!IsTrackingStationScene && v != null)
            {
                _nav?.UpdateFrame(v);
                _stg?.UpdateFrame(v);
                _mnv?.UpdateFrame(v);
                _res?.UpdateFrame(v);
                _crew?.UpdateFrame(v);
                _launchPopup?.UpdateFrame(v);
            }

            _sw.Stop();

            if (_cfg != null && _cfg.ShowProfiler)
            {
                double ms = _sw.Elapsed.TotalMilliseconds;
                _emaMs = _emaMs <= 0.0001 ? ms : (_emaMs * 0.92 + ms * 0.08);
                if (Time.unscaledTime >= _nextProfDisplay)
                {
                    _nextProfDisplay = Time.unscaledTime + 0.5f;
                    long mem = GC.GetTotalMemory(false);
                    long diff = _lastMemBytes > 0 ? Math.Max(0L, mem - _lastMemBytes) : 0L;
                    _lastMemBytes = mem;
                    string txt = $"{_emaMs:0.00}ms · {diff / 1024.0:0.0}KB";
                    _profBadgeGo.SetActive(true);
                    _profBadgeLbl.text = txt;
                    _settings?.UpdateProfilerText(txt);
                }
            }
            else if (_profBadgeGo != null && _profBadgeGo.activeSelf)
            {
                _profBadgeGo.SetActive(false);
            }
        }

        private void SetEditMode(bool edit)
        {
            _editMode = edit;
            foreach (var frame in _frames.Values)
                frame.SetEditMode(edit);
            if (!edit) _cfg.SaveAll();
        }

        private void ApplyProfileLayout(HudSceneProfile profile)
        {
            _profile = profile;
            foreach (var kv in _frames)
                kv.Value.ApplyLayout(_cfg.GetLayout(profile, kv.Key), _cfg.MasterScale);
        }

        private void SaveCurrentProfileLayout()
        {
            if (_cfg == null) return;
            foreach (var kv in _frames)
            {
                if (kv.Value != null && kv.Value.gameObject != null)
                    kv.Value.WriteLayout(_cfg.GetLayout(_profile, kv.Key), _cfg.MasterScale);
            }
        }

        private void ResetActiveLayout()
        {
            _cfg.ApplyDefaultLayout(_profile);
            ApplyProfileLayout(_profile);
            _cfg.SaveAll();
        }

        private void ApplyStyleAndVisibility()
        {
            _nav?.SetTheme(_cfg.NavTheme);
            ApplyProfileLayout(_profile);
            _cfg.SaveAll();
        }

        private void BindActiveVessel(Vessel v)
        {
            if (IsTrackingStationScene || v == null) return;
            _mj.BindVessel(v);
            _sh.BindVessel(v);
            _res?.MarkDirty();
            _palette?.RebuildCatalog();
        }

        private void OnHideUI()
        {
            _f2Hidden = true;
            if (_canvasGo != null) _canvasGo.SetActive(false);
        }

        private void OnShowUI()
        {
            _f2Hidden = false;
            if (_canvasGo != null) _canvasGo.SetActive(true);
        }

        private void OnMapEntered()
        {
            if (IsTrackingStationScene) return;
            SaveCurrentProfileLayout();
            ApplyProfileLayout(HudSceneProfile.MapView);
            _stock?.Apply(_cfg, _mj, _fmrs);
        }

        private void OnMapExited()
        {
            if (IsTrackingStationScene) return;
            SaveCurrentProfileLayout();
            ApplyProfileLayout(HudSceneProfile.Flight);
            _stock?.Apply(_cfg, _mj, _fmrs);
        }

        private void OnFlightReady() => _stock?.Apply(_cfg, _mj, _fmrs);

        private void OnVesselChanged(Vessel v)
        {
            BindActiveVessel(v);
            _stock?.Apply(_cfg, _mj, _fmrs);
        }
        private void OnVesselModified(Vessel v)
        {
            if (v == FlightGlobals.ActiveVessel)
            {
                _sh?.BindVessel(v);
                _res?.MarkDirty();
            }
        }

        private void OnSceneLoadRequested(GameScenes nextScene)
        {
            // Immediately restore DontDestroyOnLoad UI (especially ApplicationLauncher!) BEFORE
            // Unity begins destroying scene objects or transitioning to Space Center / VAB / SPH.
            _leavingScene = true;
            try { SaveCurrentProfileLayout(); } catch { }
            try { _cfg?.SaveAll(); } catch { }
            try { _stock?.RestoreAll(_mj, _fmrs); } catch { }
        }

        private void OnDestroy()
        {
            _leavingScene = true;
            GameEvents.onHideUI.Remove(OnHideUI);
            GameEvents.onShowUI.Remove(OnShowUI);
            GameEvents.OnMapEntered.Remove(OnMapEntered);
            GameEvents.OnMapExited.Remove(OnMapExited);
            GameEvents.onVesselChange.Remove(OnVesselChanged);
            GameEvents.onVesselWasModified.Remove(OnVesselModified);
            GameEvents.onFlightReady.Remove(OnFlightReady);
            GameEvents.onGameSceneLoadRequested.Remove(OnSceneLoadRequested);

            // Isolate each cleanup step so a destroyed Unity object can NEVER skip RestoreAll()!
            try { SaveCurrentProfileLayout(); } catch { }
            try { _cfg?.SaveAll(); } catch { }
            try { _stock?.RestoreAll(_mj, _fmrs); }
            catch (Exception ex) { Debug.LogWarning("[VectorHUD] Stock restore warning: " + ex.Message); }

            if (_canvasGo != null)
            {
                Destroy(_canvasGo);
                _canvasGo = null;
            }
        }
    }
}
