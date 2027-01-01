using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace VectorHUD.Core
{
    public enum NavBallTheme
    {
        SpaceXDark = 0,
        AerospaceMatte = 1,
        AvionicsMono = 2
    }

    public enum AltitudeFormatMode
    {
        AutoMetric = 0,
        StockKsp = 1
    }

    public enum HudSceneProfile
    {
        Flight = 0,
        MapView = 1,
        TrackingStation = 2
    }

    public enum WidgetLayoutVariant
    {
        Default = 0,
        HorizontalSlim = 1,
        Vertical = 2,
        VerticalSlim = 3
    }

    public enum ReentryGuidMode
    {
        Direct = 0,
        BankSTurn = 1
    }

    public sealed class WidgetLayoutEntry
    {
        public string Id;
        public float X;
        public float Y;
        public float Scale = 1f;
        public bool Visible = true;
        public bool WingOpen = false;
        public WidgetLayoutVariant Variant = WidgetLayoutVariant.Default;

        // Edge-anchored persistence so dynamically-sized widgets (e.g. ManeuverWidget with/without node,
        // PinnedStrip) stay locked to right/bottom corners across node toggles, shape changes, and reloads!
        public bool HasEdgeAnchors;
        public bool AnchorRight;
        public float RightOffset;
        public bool AnchorBottom;
        public float BottomOffset;

        public void CopyGeometryFrom(WidgetLayoutEntry src)
        {
            if (src == null) return;
            X = src.X;
            Y = src.Y;
            Scale = src.Scale;
            WingOpen = src.WingOpen;
            Variant = src.Variant;
            HasEdgeAnchors = src.HasEdgeAnchors;
            AnchorRight = src.AnchorRight;
            RightOffset = src.RightOffset;
            AnchorBottom = src.AnchorBottom;
            BottomOffset = src.BottomOffset;
        }
    }

    public sealed class ShortcutBinding
    {
        public string CommandId;
        public bool Ctrl;
        public bool Alt;
        public bool Shift;
        public KeyCode Key = KeyCode.None;
        public bool Pinned;
        public int Order = 999;
        public string CustomLabel = string.Empty;
        public int ColorTag; // 0=Auto, 1=Cyan, 2=Green, 3=Amber, 4=Red
        public bool Enabled = true;

        public string FormatLabel()
        {
            if (Key == KeyCode.None) return "UNBOUND";
            string s = string.Empty;
            if (Ctrl) s += "Ctrl+";
            if (Alt) s += "Alt+";
            if (Shift) s += "Shift+";
            s += FormatKeyShort(Key);
            return s;
        }

        public string FormatTinyKey()
        {
            if (Key == KeyCode.None) return string.Empty;
            string s = string.Empty;
            if (Ctrl) s += "C";
            if (Alt) s += "A";
            if (Shift) s += "S";
            if (s.Length > 0) s += "+";
            s += FormatKeyShort(Key);
            return s;
        }

        private static string FormatKeyShort(KeyCode kc)
        {
            if (kc >= KeyCode.Alpha0 && kc <= KeyCode.Alpha9)
                return ((int)(kc - KeyCode.Alpha0)).ToString();
            if (kc >= KeyCode.Keypad0 && kc <= KeyCode.Keypad9)
                return "NP" + ((int)(kc - KeyCode.Keypad0));
            if (kc == KeyCode.Space) return "SPC";
            if (kc == KeyCode.BackQuote) return "`";
            return kc.ToString();
        }
    }

    public sealed class ShortcutMacro
    {
        public string Id;
        public string Name;
        public int ColorTag;
        public readonly List<string> Steps = new List<string>();
    }

    /// <summary>
    /// Persists VectorHUD settings, per-scene widget layouts, telemetry slot selections,
    /// and custom shortcuts inside PluginData/*.cfg (immune to ModuleManager cache invalidation).
    /// </summary>
    public sealed class VectorHudSettings
    {
        public static VectorHudSettings Instance { get; private set; }

        public NavBallTheme NavTheme = NavBallTheme.SpaceXDark;
        public AltitudeFormatMode AltitudeFormat = AltitudeFormatMode.AutoMetric;
        public float MasterScale = 1.0f;
        public float BoxOpacity = 1.0f;
        public bool ShowProfiler = false;
        public bool SnapToEdges = false;
        public bool UseStockSasForGuidance = false;
        public bool ShowKeysOnStrip = false;
        public bool ShowStripManageButton = true;

        // Reentry Guidance / NASA Energy Management & Deorbit Planner settings
        public ReentryGuidMode ReentryMode = ReentryGuidMode.BankSTurn;
        public int ReentryVehicleClass = 0; // 0=Spaceplane, 1=Starship, 2=Capsule
        public bool ReentryUseAutoAoA = true;
        public float ReentryMaxAoADeg = 40.0f;
        public float ReentryBudgetDv = 120.0f;
        public int ReentryDvMode = 0; // 0=CorridorOptimal, 1=ExactBudget
        public int ReentrySearchMode = 0; // 0=Cheapest, 1=Earliest
        public int ReentryMaxNodes = 2; // 1=Single 3D burn, 2=Allow Node1 Plane-Align + Node2 Deorbit
        public int ReentryMaxOrbitsScan = 12;
        public int ReentryForcedPass = -1; // -1=AUTO, 0..23=specific orbit
        public float ReentryMaxG = 4.5f;
        public float ReentryTaemDistKm = 0f; // 0 = auto body-scaled standoff (e.g. ~38 km RSS Earth, ~3.6 km Kerbin)
        public bool ReentryOnlineAeroBias = true;
        public bool ReentryAoAModulation = true;
        public bool ReentryShowFootprint = true;
        public bool ReentryAutoFiniteComp = true;
        public bool ReentryAutoArmGuidance = true;
        public float ReentryMaxBankDeg = 80f;
        public float ReentryCorridorDeg = 8.0f;
        public float ReentryRollRateDegSec = 8.0f;
        public float ReentryCutoffMach = 2.0f;
        public float ReentryFixedBankDeg = 45.0f;
        public bool ReentryInvertLift = false;

        // TAEM -> HAC -> Final Approach -> Pilot Handoff settings
        public bool ReentryEnableTaemHac = true;         // Auto-fly TAEM ACQ -> HAC -> Final Approach (Spaceplanes)
        public bool ReentryAutoSpeedbrake = true;        // Proportional ModuleAeroSurface energy/speed control
        public bool ReentryAutoRcsOff = true;            // Auto-disable RCS once aero surfaces have full authority (q >= 2 kPa)
        public int ReentryHandoffMode = 0;               // 0=StickOverride (+ DH safety), 1=AutoDisengage at Final Gate
        public int ReentryRunwayEndPref = 0;             // 0=AUTO (best entry alignment), 1=RWY A (e.g. 09), 2=RWY B (e.g. 27)
        public float ReentryGlideslopeDeg = 12.0f;       // Magnitude in degrees (12.0 -> -12.0 deg Shuttle spaceplane glideslope)
        public float ReentryCustomRunwayHdgDeg = 90.0f;  // Used only for custom map-picked targets outside KSC/KSCSwitcher

        // Stock HUD & Mod UI visibility flags
        public bool HideStockNavBall = true;
        public bool HideStockAltimeter = true;
        public bool HideStockStaging = true;
        public bool HideStockTimeWarp = true;
        public bool HideStockCrewPortraits = true;
        public bool HideStockAppLauncher = true;
        public bool HideMechJebMenu = true;
        public bool HideKerHud = true;
        public bool HideBetterTimeWarp = true;
        public bool HideFmrsUi = true;
        public bool HideTrajectoriesUi = true;
        public bool HideTwpUi = true;
        public bool HideMoarConicsUi = true;

        // Customizable Altimetry/KER telemetry slots (10 primary + 5 extended)
        public readonly List<string> PrimaryTelemetrySlots = new List<string>
        {
            "ap", "tap", "pe", "tpe", "dynq", "mach", "aoa", "inc", "ecc", "per"
        };

        public readonly List<string> ExtendedTelemetrySlots = new List<string>
        {
            "sma", "lan", "critpct", "hotskin", "shmaxk"
        };

        // User-pinned custom resources shown on Systems Monitor Core (max 2)
        public readonly List<string> PinnedResources = new List<string>();

        // User-defined multi-step Shortcut Macros
        public readonly List<ShortcutMacro> Macros = new List<ShortcutMacro>();

        private readonly Dictionary<HudSceneProfile, Dictionary<string, WidgetLayoutEntry>> _layouts =
            new Dictionary<HudSceneProfile, Dictionary<string, WidgetLayoutEntry>>();

        public readonly Dictionary<string, ShortcutBinding> Shortcuts =
            new Dictionary<string, ShortcutBinding>(StringComparer.OrdinalIgnoreCase);

        private string _pluginDataDir;

        public static VectorHudSettings LoadOrCreate()
        {
            if (Instance != null) return Instance;
            Instance = new VectorHudSettings();
            Instance.ResolvePluginDataDir();
            Instance.InitDefaults();
            Instance.LoadAll();
            return Instance;
        }

        private void ResolvePluginDataDir()
        {
            string asmDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? KSPUtil.ApplicationRootPath;
            _pluginDataDir = Path.Combine(asmDir, "PluginData");
            if (!Directory.Exists(_pluginDataDir))
                Directory.CreateDirectory(_pluginDataDir);
        }

        private void InitDefaults()
        {
            foreach (HudSceneProfile p in Enum.GetValues(typeof(HudSceneProfile)))
                _layouts[p] = new Dictionary<string, WidgetLayoutEntry>(StringComparer.OrdinalIgnoreCase);

            ApplyDefaultLayout(HudSceneProfile.Flight);
            ApplyDefaultLayout(HudSceneProfile.MapView);
            ApplyDefaultLayout(HudSceneProfile.TrackingStation);

            ResetDefaultShortcuts(clearExisting: true);
        }

        public void ResetDefaultShortcuts(bool clearExisting = false)
        {
            if (clearExisting) Shortcuts.Clear();
            SetDefaultShortcut("hud.edit", false, true, false, KeyCode.F8, false, 0);
            SetDefaultShortcut("hud.palette", true, false, false, KeyCode.Space, false, 1);
            SetDefaultShortcut("hud.planner", false, true, false, KeyCode.M, true, 10, "PLAN");
            SetDefaultShortcut("mc.burst", false, true, true, KeyCode.M, false, 15, "BURST");
            SetDefaultShortcut("mc.perf", false, true, true, KeyCode.C, false, 16, "PERF");
            SetDefaultShortcut("hud.launch", false, true, false, KeyCode.A, true, 20, "ASCENT");
            SetDefaultShortcut("hud.reentry", false, true, false, KeyCode.T, true, 30, "REENTRY");
            SetDefaultShortcut("act.execnode", false, true, false, KeyCode.X, true, 40, "EXEC");
            SetDefaultShortcut("act.killrot", false, true, false, KeyCode.K, false, 45, "HOLD");
            SetDefaultShortcut("sys.planemode", false, true, false, KeyCode.P, false, 48, "PLANE");
            SetDefaultShortcut("sys.solar", false, true, false, KeyCode.None, false, 50, "SOLAR");
            SetDefaultShortcut("mj.landing", false, true, false, KeyCode.L, true, 60, "LAND");
            SetDefaultShortcut("mj.docking", false, true, false, KeyCode.D, true, 70, "DOCK");
            SetDefaultShortcut("mj.rendezvous", false, true, false, KeyCode.R, false, 80, "RDV");
        }

        private void SetDefaultShortcut(string id, bool ctrl, bool alt, bool shift, KeyCode key, bool pinned, int order = 999, string customLabel = "")
        {
            Shortcuts[id] = new ShortcutBinding
            {
                CommandId = id, Ctrl = ctrl, Alt = alt, Shift = shift, Key = key, Pinned = pinned,
                Order = order, CustomLabel = customLabel ?? string.Empty, ColorTag = 0, Enabled = true
            };
        }

        public void ApplyDefaultLayout(HudSceneProfile profile)
        {
            var map = _layouts[profile];
            map.Clear();

            float sw = Screen.width > 0 ? Screen.width : 1920f;
            float sh = Screen.height > 0 ? Screen.height : 1080f;

            if (profile == HudSceneProfile.Flight)
            {
                map["timewarp"]  = new WidgetLayoutEntry { Id = "timewarp",  X = 12f, Y = 12f, Scale = 1f, Visible = true };
                map["altimetry"] = new WidgetLayoutEntry { Id = "altimetry", X = Mathf.Round((sw - 352f) * 0.5f), Y = 12f, Scale = 1f, Visible = true };
                map["resources"] = new WidgetLayoutEntry { Id = "resources", X = sw - 244f, Y = 12f, Scale = 1f, Visible = true };
                map["staging"]   = new WidgetLayoutEntry { Id = "staging",   X = 12f, Y = sh - 284f, Scale = 1f, Visible = true };
                map["nav"]       = new WidgetLayoutEntry { Id = "nav",       X = Mathf.Round((sw - 380f) * 0.5f), Y = sh - 318f, Scale = 1f, Visible = true };
                map["maneuver"]  = new WidgetLayoutEntry { Id = "maneuver",  X = Mathf.Round((sw - 380f) * 0.5f) + 392f, Y = sh - 134f, Scale = 1f, Visible = true };
                map["crew"]      = new WidgetLayoutEntry { Id = "crew",      X = sw - 108f, Y = sh - 122f, Scale = 1f, Visible = true };
                map["pinned"]    = new WidgetLayoutEntry { Id = "pinned",    X = 12f, Y = 78f, Scale = 1f, Visible = true };
            }
            else if (profile == HudSceneProfile.MapView)
            {
                // Geometry is always shared with Flight; MapView only owns per-widget visibility!
                if (!_layouts.TryGetValue(HudSceneProfile.Flight, out var fltMap) || fltMap.Count == 0)
                    ApplyDefaultLayout(HudSceneProfile.Flight);
                fltMap = _layouts[HudSceneProfile.Flight];
                foreach (var kv in fltMap)
                {
                    bool mapVis = kv.Key == "timewarp" || kv.Key == "altimetry" || kv.Key == "nav" || kv.Key == "maneuver" || kv.Key == "pinned";
                    var copy = new WidgetLayoutEntry { Id = kv.Key, Visible = mapVis };
                    copy.CopyGeometryFrom(kv.Value);
                    map[kv.Key] = copy;
                }
            }
            else
            {
                map["timewarp"]  = new WidgetLayoutEntry { Id = "timewarp",  X = 12f, Y = 12f, Scale = 1f, Visible = true };
                map["altimetry"] = new WidgetLayoutEntry { Id = "altimetry", X = Mathf.Round((sw - 352f) * 0.5f), Y = 12f, Scale = 1f, Visible = true };
                map["resources"] = new WidgetLayoutEntry { Id = "resources", X = sw - 244f, Y = 12f, Scale = 1f, Visible = false };
                map["staging"]   = new WidgetLayoutEntry { Id = "staging",   X = 12f, Y = sh - 284f, Scale = 1f, Visible = false };
                map["nav"]       = new WidgetLayoutEntry { Id = "nav",       X = 20f, Y = 20f, Scale = 1f, Visible = false };
                map["maneuver"]  = new WidgetLayoutEntry { Id = "maneuver",  X = 20f, Y = 20f, Scale = 1f, Visible = false };
                map["crew"]      = new WidgetLayoutEntry { Id = "crew",      X = 20f, Y = 20f, Scale = 1f, Visible = false };
                map["pinned"]    = new WidgetLayoutEntry { Id = "pinned",    X = 12f, Y = 78f, Scale = 1f, Visible = false };
            }
        }

        public WidgetLayoutEntry GetLayout(HudSceneProfile profile, string id)
        {
            var map = _layouts[profile];
            if (!map.TryGetValue(id, out WidgetLayoutEntry entry))
            {
                entry = new WidgetLayoutEntry { Id = id, X = 32f, Y = 32f, Scale = 1f, Visible = true };
                map[id] = entry;
            }
            return entry;
        }

        /// <summary>
        /// Canonical shared geometry entry: Flight and MapView share identical position, scale,
        /// variant, wing state, and edge anchors; TrackingStation keeps its own geometry.
        /// </summary>
        public WidgetLayoutEntry GetGeometryEntry(HudSceneProfile profile, string id)
        {
            HudSceneProfile geomProfile = profile == HudSceneProfile.TrackingStation
                ? HudSceneProfile.TrackingStation
                : HudSceneProfile.Flight;
            return GetLayout(geomProfile, id);
        }

        public bool IsWidgetVisible(HudSceneProfile profile, string id)
        {
            return GetLayout(profile, id).Visible;
        }

        public void SetWidgetVisible(HudSceneProfile profile, string id, bool visible)
        {
            GetLayout(profile, id).Visible = visible;
        }

        public void SyncMapGeometryFromFlight()
        {
            if (!_layouts.TryGetValue(HudSceneProfile.Flight, out var flt)) return;
            foreach (var kv in flt)
            {
                var mapEntry = GetLayout(HudSceneProfile.MapView, kv.Key);
                mapEntry.CopyGeometryFrom(kv.Value);
            }
        }

        public static bool SupportsVariant(string widgetId, WidgetLayoutVariant variant)
        {
            if (variant == WidgetLayoutVariant.Default) return true;
            if (string.IsNullOrEmpty(widgetId)) return false;

            switch (widgetId.ToLowerInvariant())
            {
                case "altimetry":
                case "maneuver":
                case "timewarp":
                case "resources":
                    return true;
                case "staging":
                    return variant == WidgetLayoutVariant.HorizontalSlim;
                case "crew":
                    return variant == WidgetLayoutVariant.HorizontalSlim
                        || variant == WidgetLayoutVariant.VerticalSlim;
                case "pinned":
                    return variant == WidgetLayoutVariant.Vertical
                        || variant == WidgetLayoutVariant.VerticalSlim;
                case "nav":
                    return variant == WidgetLayoutVariant.Vertical;
                default:
                    return false;
            }
        }

        public static WidgetLayoutVariant SanitizeVariant(string widgetId, WidgetLayoutVariant requested)
        {
            return SupportsVariant(widgetId, requested) ? requested : WidgetLayoutVariant.Default;
        }

        /// <summary>
        /// Resolves the best matching variant when applying a scene-wide preset (DEF / H-SLIM / VERT / V-SLIM).
        /// For modules already slim on that axis by default (e.g. Staging is already V-Slim, Pinned is already H-Slim),
        /// falls back cleanly to their native equivalent instead of leaving them mismatched.
        /// </summary>
        public static WidgetLayoutVariant ResolveBatchPresetVariant(string widgetId, WidgetLayoutVariant preset)
        {
            if (SupportsVariant(widgetId, preset)) return preset;
            if (string.IsNullOrEmpty(widgetId)) return WidgetLayoutVariant.Default;

            string id = widgetId.ToLowerInvariant();
            if (preset == WidgetLayoutVariant.VerticalSlim)
            {
                if (id == "staging") return WidgetLayoutVariant.Default; // already vertical slim
                if (id == "nav") return WidgetLayoutVariant.Vertical;
            }
            else if (preset == WidgetLayoutVariant.Vertical)
            {
                if (id == "staging") return WidgetLayoutVariant.Default; // already vertical
                if (id == "crew") return WidgetLayoutVariant.Default;    // already compact vertical
            }
            else if (preset == WidgetLayoutVariant.HorizontalSlim)
            {
                if (id == "pinned") return WidgetLayoutVariant.Default;  // already horizontal slim
            }
            return WidgetLayoutVariant.Default;
        }

        public static WidgetLayoutVariant GetNextSupportedVariant(string widgetId, WidgetLayoutVariant current)
        {
            WidgetLayoutVariant[] order =
            {
                WidgetLayoutVariant.Default,
                WidgetLayoutVariant.HorizontalSlim,
                WidgetLayoutVariant.Vertical,
                WidgetLayoutVariant.VerticalSlim
            };
            int start = 0;
            for (int i = 0; i < order.Length; i++)
                if (order[i] == current) { start = i; break; }

            for (int step = 1; step <= order.Length; step++)
            {
                WidgetLayoutVariant cand = order[(start + step) % order.Length];
                if (SupportsVariant(widgetId, cand)) return cand;
            }
            return WidgetLayoutVariant.Default;
        }

        public void LoadAll()
        {
            try
            {
                string settingsPath = Path.Combine(_pluginDataDir, "settings.cfg");
                if (File.Exists(settingsPath))
                {
                    ConfigNode root = ConfigNode.Load(settingsPath);
                    ConfigNode n = root?.GetNode("VECTORHUD_SETTINGS") ?? root;
                    if (n != null)
                    {
                        if (n.HasValue("NavTheme") && Enum.TryParse(n.GetValue("NavTheme"), out NavBallTheme t)) NavTheme = t;
                        if (n.HasValue("AltitudeFormat") && Enum.TryParse(n.GetValue("AltitudeFormat"), out AltitudeFormatMode af)) AltitudeFormat = af;
                        if (n.HasValue("MasterScale") && float.TryParse(n.GetValue("MasterScale"), out float ms)) MasterScale = Mathf.Clamp(ms, 0.75f, 1.30f);
                        if (n.HasValue("BoxOpacity") && float.TryParse(n.GetValue("BoxOpacity"), out float bo)) BoxOpacity = Mathf.Clamp01(bo);
                        if (n.HasValue("ShowProfiler") && bool.TryParse(n.GetValue("ShowProfiler"), out bool sp)) ShowProfiler = sp;
                        ReadBool(n, "SnapToEdges", ref SnapToEdges);
                        ReadBool(n, "UseStockSasForGuidance", ref UseStockSasForGuidance);
                        ReadBool(n, "ShowKeysOnStrip", ref ShowKeysOnStrip);
                        ReadBool(n, "ShowStripManageButton", ref ShowStripManageButton);

                        if (n.HasValue("ReentryMode") && Enum.TryParse(n.GetValue("ReentryMode"), out ReentryGuidMode rm)) ReentryMode = rm;
                        if (n.HasValue("ReentryVehicleClass") && int.TryParse(n.GetValue("ReentryVehicleClass"), out int rvc)) ReentryVehicleClass = Mathf.Clamp(rvc, 0, 2);
                        ReadBool(n, "ReentryUseAutoAoA", ref ReentryUseAutoAoA);
                        if (n.HasValue("ReentryMaxAoADeg") && float.TryParse(n.GetValue("ReentryMaxAoADeg"), out float rma)) ReentryMaxAoADeg = Mathf.Clamp(rma, 4f, 85f);
                        if (n.HasValue("ReentryBudgetDv") && float.TryParse(n.GetValue("ReentryBudgetDv"), out float rbd)) ReentryBudgetDv = Mathf.Clamp(rbd, 5f, 4000f);
                        if (n.HasValue("ReentryDvMode") && int.TryParse(n.GetValue("ReentryDvMode"), out int rdm)) ReentryDvMode = Mathf.Clamp(rdm, 0, 1);
                        if (n.HasValue("ReentrySearchMode") && int.TryParse(n.GetValue("ReentrySearchMode"), out int rsm)) ReentrySearchMode = Mathf.Clamp(rsm, 0, 1);
                        if (n.HasValue("ReentryMaxNodes") && int.TryParse(n.GetValue("ReentryMaxNodes"), out int rmn)) ReentryMaxNodes = Mathf.Clamp(rmn, 1, 2);
                        if (n.HasValue("ReentryMaxOrbitsScan") && int.TryParse(n.GetValue("ReentryMaxOrbitsScan"), out int rmo)) ReentryMaxOrbitsScan = Mathf.Clamp(rmo, 1, 64);
                        if (n.HasValue("ReentryForcedPass") && int.TryParse(n.GetValue("ReentryForcedPass"), out int rfp)) ReentryForcedPass = Mathf.Clamp(rfp, -1, 63);
                        if (n.HasValue("ReentryMaxG") && float.TryParse(n.GetValue("ReentryMaxG"), out float rmg)) ReentryMaxG = Mathf.Clamp(rmg, 1.8f, 15f);
                        if (n.HasValue("ReentryTaemDistKm") && float.TryParse(n.GetValue("ReentryTaemDistKm"), out float rtd)) ReentryTaemDistKm = Mathf.Clamp(rtd, 0f, 250f);
                        ReadBool(n, "ReentryOnlineAeroBias", ref ReentryOnlineAeroBias);
                        ReadBool(n, "ReentryAoAModulation", ref ReentryAoAModulation);
                        ReadBool(n, "ReentryShowFootprint", ref ReentryShowFootprint);
                        ReadBool(n, "ReentryAutoFiniteComp", ref ReentryAutoFiniteComp);
                        ReadBool(n, "ReentryAutoArmGuidance", ref ReentryAutoArmGuidance);
                        if (n.HasValue("ReentryMaxBankDeg") && float.TryParse(n.GetValue("ReentryMaxBankDeg"), out float rmb)) ReentryMaxBankDeg = Mathf.Clamp(rmb, 15f, 175f);
                        if (n.HasValue("ReentryCorridorDeg") && float.TryParse(n.GetValue("ReentryCorridorDeg"), out float rcd)) ReentryCorridorDeg = Mathf.Clamp(rcd, 1f, 25f);
                        if (n.HasValue("ReentryRollRateDegSec") && float.TryParse(n.GetValue("ReentryRollRateDegSec"), out float rrr)) ReentryRollRateDegSec = Mathf.Clamp(rrr, 2f, 30f);
                        if (n.HasValue("ReentryCutoffMach") && float.TryParse(n.GetValue("ReentryCutoffMach"), out float rcm)) ReentryCutoffMach = Mathf.Clamp(rcm, 0.3f, 6.0f);
                        if (n.HasValue("ReentryFixedBankDeg") && float.TryParse(n.GetValue("ReentryFixedBankDeg"), out float rfb)) ReentryFixedBankDeg = Mathf.Clamp(rfb, 0f, 175f);
                        ReadBool(n, "ReentryInvertLift", ref ReentryInvertLift);
                        ReadBool(n, "ReentryEnableTaemHac", ref ReentryEnableTaemHac);
                        ReadBool(n, "ReentryAutoSpeedbrake", ref ReentryAutoSpeedbrake);
                        ReadBool(n, "ReentryAutoRcsOff", ref ReentryAutoRcsOff);
                        if (n.HasValue("ReentryHandoffMode") && int.TryParse(n.GetValue("ReentryHandoffMode"), out int rhm)) ReentryHandoffMode = Mathf.Clamp(rhm, 0, 1);
                        if (n.HasValue("ReentryRunwayEndPref") && int.TryParse(n.GetValue("ReentryRunwayEndPref"), out int rrp)) ReentryRunwayEndPref = Mathf.Clamp(rrp, 0, 2);
                        if (n.HasValue("ReentryGlideslopeDeg") && float.TryParse(n.GetValue("ReentryGlideslopeDeg"), out float rgs)) ReentryGlideslopeDeg = Mathf.Clamp(rgs, 3f, 22f);
                        if (n.HasValue("ReentryCustomRunwayHdgDeg") && float.TryParse(n.GetValue("ReentryCustomRunwayHdgDeg"), out float rch)) ReentryCustomRunwayHdgDeg = ((rch % 360f) + 360f) % 360f;

                        ReadBool(n, "HideStockNavBall", ref HideStockNavBall);
                        ReadBool(n, "HideStockAltimeter", ref HideStockAltimeter);
                        ReadBool(n, "HideStockStaging", ref HideStockStaging);
                        ReadBool(n, "HideStockTimeWarp", ref HideStockTimeWarp);
                        ReadBool(n, "HideStockCrewPortraits", ref HideStockCrewPortraits);
                        ReadBool(n, "HideStockAppLauncher", ref HideStockAppLauncher);
                        ReadBool(n, "HideMechJebMenu", ref HideMechJebMenu);
                        ReadBool(n, "HideKerHud", ref HideKerHud);
                        ReadBool(n, "HideBetterTimeWarp", ref HideBetterTimeWarp);
                        ReadBool(n, "HideFmrsUi", ref HideFmrsUi);
                        ReadBool(n, "HideTrajectoriesUi", ref HideTrajectoriesUi);
                        ReadBool(n, "HideTwpUi", ref HideTwpUi);
                        ReadBool(n, "HideMoarConicsUi", ref HideMoarConicsUi);

                        string prim = n.GetValue("PrimaryTelemetry");
                        if (!string.IsNullOrEmpty(prim))
                        {
                            PrimaryTelemetrySlots.Clear();
                            foreach (string s in prim.Split(','))
                            {
                                string tr = s.Trim();
                                if (tr.Length > 0) PrimaryTelemetrySlots.Add(tr);
                            }
                        }

                        string ext = n.GetValue("ExtendedTelemetry");
                        if (!string.IsNullOrEmpty(ext))
                        {
                            ExtendedTelemetrySlots.Clear();
                            foreach (string s in ext.Split(','))
                            {
                                string tr = s.Trim();
                                if (tr.Length > 0) ExtendedTelemetrySlots.Add(tr);
                            }
                        }

                        string pinRes = n.GetValue("PinnedResources");
                        if (n.HasValue("PinnedResources"))
                        {
                            PinnedResources.Clear();
                            if (!string.IsNullOrEmpty(pinRes))
                            {
                                foreach (string s in pinRes.Split(','))
                                {
                                    string tr = s.Trim();
                                    if (tr.Length > 0 && !PinnedResources.Contains(tr)) PinnedResources.Add(tr);
                                }
                            }
                        }
                    }
                }

                string layoutsPath = Path.Combine(_pluginDataDir, "layouts.cfg");
                if (File.Exists(layoutsPath))
                {
                    ConfigNode root = ConfigNode.Load(layoutsPath);
                    ConfigNode ln = root?.GetNode("VECTORHUD_LAYOUTS") ?? root;
                    if (ln != null)
                    {
                        foreach (HudSceneProfile p in Enum.GetValues(typeof(HudSceneProfile)))
                        {
                            ConfigNode pn = ln.GetNode(p.ToString());
                            if (pn == null) continue;
                            foreach (ConfigNode wn in pn.GetNodes("WIDGET"))
                            {
                                string id = wn.GetValue("id");
                                if (string.IsNullOrEmpty(id)) continue;
                                var e = GetLayout(p, id);
                                if (float.TryParse(wn.GetValue("x"), out float x)) e.X = x;
                                if (float.TryParse(wn.GetValue("y"), out float y)) e.Y = y;
                                if (float.TryParse(wn.GetValue("scale"), out float sc)) e.Scale = Mathf.Clamp(sc, 0.70f, 1.35f);
                                if (bool.TryParse(wn.GetValue("visible"), out bool vis)) e.Visible = vis;
                                if (bool.TryParse(wn.GetValue("wingOpen"), out bool wo)) e.WingOpen = wo;
                                if (wn.HasValue("variant") && Enum.TryParse(wn.GetValue("variant"), out WidgetLayoutVariant v))
                                    e.Variant = SanitizeVariant(id, v);
                                if (wn.HasValue("anchorRight") || wn.HasValue("anchorBottom"))
                                {
                                    e.HasEdgeAnchors = true;
                                    ReadBool(wn, "anchorRight", ref e.AnchorRight);
                                    if (float.TryParse(wn.GetValue("rightOffset"), out float ro)) e.RightOffset = Mathf.Max(0f, ro);
                                    ReadBool(wn, "anchorBottom", ref e.AnchorBottom);
                                    if (float.TryParse(wn.GetValue("bottomOffset"), out float bo2)) e.BottomOffset = Mathf.Max(0f, bo2);
                                }
                            }
                        }
                    }
                }
                // Enforce Flight <-> MapView shared geometry on load (preserves MapView Visible flags!)
                SyncMapGeometryFromFlight();

                string scPath = Path.Combine(_pluginDataDir, "shortcuts.cfg");
                if (File.Exists(scPath))
                {
                    ConfigNode root = ConfigNode.Load(scPath);
                    ConfigNode sn = root?.GetNode("VECTORHUD_SHORTCUTS") ?? root;
                    if (sn != null)
                    {
                        int loadIdx = 0;
                        foreach (ConfigNode bn in sn.GetNodes("BIND"))
                        {
                            string id = bn.GetValue("id");
                            if (string.IsNullOrEmpty(id)) continue;
                            var b = new ShortcutBinding { CommandId = id, Order = loadIdx * 10 };
                            loadIdx++;
                            ReadBool(bn, "ctrl", ref b.Ctrl);
                            ReadBool(bn, "alt", ref b.Alt);
                            ReadBool(bn, "shift", ref b.Shift);
                            ReadBool(bn, "pinned", ref b.Pinned);
                            ReadBool(bn, "enabled", ref b.Enabled);
                            if (bn.HasValue("order") && int.TryParse(bn.GetValue("order"), out int ord)) b.Order = ord;
                            if (bn.HasValue("color") && int.TryParse(bn.GetValue("color"), out int col)) b.ColorTag = Mathf.Clamp(col, 0, 4);
                            if (bn.HasValue("label")) b.CustomLabel = bn.GetValue("label") ?? string.Empty;
                            if (Enum.TryParse(bn.GetValue("key"), out KeyCode kc)) b.Key = kc;
                            Shortcuts[id] = b;
                        }

                        Macros.Clear();
                        foreach (ConfigNode mn in sn.GetNodes("MACRO"))
                        {
                            string mid = mn.GetValue("id");
                            if (string.IsNullOrEmpty(mid)) continue;
                            var m = new ShortcutMacro
                            {
                                Id = mid,
                                Name = mn.GetValue("name") ?? "MACRO",
                                ColorTag = mn.HasValue("color") && int.TryParse(mn.GetValue("color"), out int mc) ? Mathf.Clamp(mc, 0, 4) : 1
                            };
                            string stepsRaw = mn.GetValue("steps");
                            if (!string.IsNullOrEmpty(stepsRaw))
                            {
                                foreach (string st in stepsRaw.Split(','))
                                {
                                    string tr = st.Trim();
                                    if (tr.Length > 0) m.Steps.Add(tr);
                                }
                            }
                            Macros.Add(m);
                        }
                    }
                }
                // Ensure newly added built-in commands receive clean default strip label & hotkey on existing configs
                if (!Shortcuts.ContainsKey("sys.planemode"))
                    SetDefaultShortcut("sys.planemode", false, true, false, KeyCode.P, false, 48, "PLANE");
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] Failed loading PluginData config: " + ex.Message);
            }
        }

        public void SaveAll()
        {
            try
            {
                var sn = new ConfigNode("VECTORHUD_SETTINGS");
                sn.AddValue("NavTheme", NavTheme.ToString());
                sn.AddValue("AltitudeFormat", AltitudeFormat.ToString());
                sn.AddValue("MasterScale", MasterScale.ToString("0.###"));
                sn.AddValue("BoxOpacity", BoxOpacity.ToString("0.###"));
                sn.AddValue("ShowProfiler", ShowProfiler.ToString());
                sn.AddValue("SnapToEdges", SnapToEdges.ToString());
                sn.AddValue("UseStockSasForGuidance", UseStockSasForGuidance.ToString());
                sn.AddValue("ShowKeysOnStrip", ShowKeysOnStrip.ToString());
                sn.AddValue("ShowStripManageButton", ShowStripManageButton.ToString());
                sn.AddValue("ReentryMode", ReentryMode.ToString());
                sn.AddValue("ReentryVehicleClass", ReentryVehicleClass.ToString());
                sn.AddValue("ReentryUseAutoAoA", ReentryUseAutoAoA.ToString());
                sn.AddValue("ReentryMaxAoADeg", ReentryMaxAoADeg.ToString("0.##"));
                sn.AddValue("ReentryBudgetDv", ReentryBudgetDv.ToString("0.##"));
                sn.AddValue("ReentryDvMode", ReentryDvMode.ToString());
                sn.AddValue("ReentrySearchMode", ReentrySearchMode.ToString());
                sn.AddValue("ReentryMaxNodes", ReentryMaxNodes.ToString());
                sn.AddValue("ReentryMaxOrbitsScan", ReentryMaxOrbitsScan.ToString());
                sn.AddValue("ReentryForcedPass", ReentryForcedPass.ToString());
                sn.AddValue("ReentryMaxG", ReentryMaxG.ToString("0.##"));
                sn.AddValue("ReentryTaemDistKm", ReentryTaemDistKm.ToString("0.##"));
                sn.AddValue("ReentryOnlineAeroBias", ReentryOnlineAeroBias.ToString());
                sn.AddValue("ReentryAoAModulation", ReentryAoAModulation.ToString());
                sn.AddValue("ReentryShowFootprint", ReentryShowFootprint.ToString());
                sn.AddValue("ReentryAutoFiniteComp", ReentryAutoFiniteComp.ToString());
                sn.AddValue("ReentryAutoArmGuidance", ReentryAutoArmGuidance.ToString());
                sn.AddValue("ReentryMaxBankDeg", ReentryMaxBankDeg.ToString("0.##"));
                sn.AddValue("ReentryCorridorDeg", ReentryCorridorDeg.ToString("0.##"));
                sn.AddValue("ReentryRollRateDegSec", ReentryRollRateDegSec.ToString("0.##"));
                sn.AddValue("ReentryCutoffMach", ReentryCutoffMach.ToString("0.##"));
                sn.AddValue("ReentryFixedBankDeg", ReentryFixedBankDeg.ToString("0.##"));
                sn.AddValue("ReentryInvertLift", ReentryInvertLift.ToString());
                sn.AddValue("ReentryEnableTaemHac", ReentryEnableTaemHac.ToString());
                sn.AddValue("ReentryAutoSpeedbrake", ReentryAutoSpeedbrake.ToString());
                sn.AddValue("ReentryAutoRcsOff", ReentryAutoRcsOff.ToString());
                sn.AddValue("ReentryHandoffMode", ReentryHandoffMode.ToString());
                sn.AddValue("ReentryRunwayEndPref", ReentryRunwayEndPref.ToString());
                sn.AddValue("ReentryGlideslopeDeg", ReentryGlideslopeDeg.ToString("0.##"));
                sn.AddValue("ReentryCustomRunwayHdgDeg", ReentryCustomRunwayHdgDeg.ToString("0.##"));
                sn.AddValue("HideStockNavBall", HideStockNavBall.ToString());
                sn.AddValue("HideStockAltimeter", HideStockAltimeter.ToString());
                sn.AddValue("HideStockStaging", HideStockStaging.ToString());
                sn.AddValue("HideStockTimeWarp", HideStockTimeWarp.ToString());
                sn.AddValue("HideStockCrewPortraits", HideStockCrewPortraits.ToString());
                sn.AddValue("HideStockAppLauncher", HideStockAppLauncher.ToString());
                sn.AddValue("HideMechJebMenu", HideMechJebMenu.ToString());
                sn.AddValue("HideKerHud", HideKerHud.ToString());
                sn.AddValue("HideBetterTimeWarp", HideBetterTimeWarp.ToString());
                sn.AddValue("HideFmrsUi", HideFmrsUi.ToString());
                sn.AddValue("HideTrajectoriesUi", HideTrajectoriesUi.ToString());
                sn.AddValue("HideTwpUi", HideTwpUi.ToString());
                sn.AddValue("HideMoarConicsUi", HideMoarConicsUi.ToString());
                sn.AddValue("PrimaryTelemetry", string.Join(",", PrimaryTelemetrySlots));
                sn.AddValue("ExtendedTelemetry", string.Join(",", ExtendedTelemetrySlots));
                sn.AddValue("PinnedResources", string.Join(",", PinnedResources));
                var sRoot = new ConfigNode();
                sRoot.AddNode(sn);
                sRoot.Save(Path.Combine(_pluginDataDir, "settings.cfg"));

                SyncMapGeometryFromFlight();
                var ln = new ConfigNode("VECTORHUD_LAYOUTS");
                foreach (var kv in _layouts)
                {
                    var pn = new ConfigNode(kv.Key.ToString());
                    foreach (var w in kv.Value.Values)
                    {
                        var wn = new ConfigNode("WIDGET");
                        wn.AddValue("id", w.Id);
                        wn.AddValue("x", Mathf.RoundToInt(w.X).ToString());
                        wn.AddValue("y", Mathf.RoundToInt(w.Y).ToString());
                        wn.AddValue("scale", w.Scale.ToString("0.###"));
                        wn.AddValue("visible", w.Visible.ToString());
                        wn.AddValue("wingOpen", w.WingOpen.ToString());
                        if (w.Variant != WidgetLayoutVariant.Default)
                            wn.AddValue("variant", w.Variant.ToString());
                        if (w.HasEdgeAnchors)
                        {
                            wn.AddValue("anchorRight", w.AnchorRight.ToString());
                            wn.AddValue("rightOffset", Mathf.RoundToInt(w.RightOffset).ToString());
                            wn.AddValue("anchorBottom", w.AnchorBottom.ToString());
                            wn.AddValue("bottomOffset", Mathf.RoundToInt(w.BottomOffset).ToString());
                        }
                        pn.AddNode(wn);
                    }
                    ln.AddNode(pn);
                }
                var lRoot = new ConfigNode();
                lRoot.AddNode(ln);
                lRoot.Save(Path.Combine(_pluginDataDir, "layouts.cfg"));

                var kn = new ConfigNode("VECTORHUD_SHORTCUTS");
                foreach (var b in Shortcuts.Values)
                {
                    var bn = new ConfigNode("BIND");
                    bn.AddValue("id", b.CommandId);
                    bn.AddValue("ctrl", b.Ctrl.ToString());
                    bn.AddValue("alt", b.Alt.ToString());
                    bn.AddValue("shift", b.Shift.ToString());
                    bn.AddValue("key", b.Key.ToString());
                    bn.AddValue("pinned", b.Pinned.ToString());
                    bn.AddValue("enabled", b.Enabled.ToString());
                    bn.AddValue("order", b.Order.ToString());
                    if (b.ColorTag != 0) bn.AddValue("color", b.ColorTag.ToString());
                    if (!string.IsNullOrEmpty(b.CustomLabel)) bn.AddValue("label", b.CustomLabel);
                    kn.AddNode(bn);
                }
                for (int i = 0; i < Macros.Count; i++)
                {
                    var m = Macros[i];
                    if (m == null || string.IsNullOrEmpty(m.Id)) continue;
                    var mn = new ConfigNode("MACRO");
                    mn.AddValue("id", m.Id);
                    mn.AddValue("name", m.Name ?? "MACRO");
                    mn.AddValue("color", m.ColorTag.ToString());
                    mn.AddValue("steps", string.Join(",", m.Steps));
                    kn.AddNode(mn);
                }
                var kRoot = new ConfigNode();
                kRoot.AddNode(kn);
                kRoot.Save(Path.Combine(_pluginDataDir, "shortcuts.cfg"));
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] Failed saving PluginData config: " + ex.Message);
            }
        }

        private static void ReadBool(ConfigNode n, string key, ref bool target)
        {
            if (n.HasValue(key) && bool.TryParse(n.GetValue(key), out bool v))
                target = v;
        }
    }
}
