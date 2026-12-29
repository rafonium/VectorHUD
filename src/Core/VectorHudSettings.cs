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
    }

    public sealed class ShortcutBinding
    {
        public string CommandId;
        public bool Ctrl;
        public bool Alt;
        public bool Shift;
        public KeyCode Key = KeyCode.None;
        public bool Pinned;

        public string FormatLabel()
        {
            if (Key == KeyCode.None) return "UNBOUND";
            string s = string.Empty;
            if (Ctrl) s += "Ctrl+";
            if (Alt) s += "Alt+";
            if (Shift) s += "Shift+";
            s += Key.ToString();
            return s;
        }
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

        // Reentry Guidance / Roll Reversal (Bank-Angle S-Turn) settings
        public ReentryGuidMode ReentryMode = ReentryGuidMode.Direct;
        public float ReentryMaxBankDeg = 80f;
        public float ReentryCorridorDeg = 8.0f;
        public float ReentryRollRateDegSec = 8.0f;
        public float ReentryCutoffMach = 2.0f;
        public float ReentryFixedBankDeg = 45.0f;
        public bool ReentryInvertLift = false;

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

            SetDefaultShortcut("hud.edit", false, true, false, KeyCode.F8, false);
            SetDefaultShortcut("hud.palette", true, false, false, KeyCode.Space, false);
            SetDefaultShortcut("hud.planner", false, true, false, KeyCode.M, true);
            SetDefaultShortcut("mc.burst", false, true, true, KeyCode.M, false);
            SetDefaultShortcut("mc.perf", false, true, true, KeyCode.C, false);
            SetDefaultShortcut("hud.launch", false, true, false, KeyCode.A, true);
            SetDefaultShortcut("hud.reentry", false, true, false, KeyCode.T, true);
            SetDefaultShortcut("act.execnode", false, true, false, KeyCode.X, true);
            SetDefaultShortcut("act.killrot", false, true, false, KeyCode.K, false);
            SetDefaultShortcut("mj.landing", false, true, false, KeyCode.L, true);
            SetDefaultShortcut("mj.docking", false, true, false, KeyCode.D, true);
            SetDefaultShortcut("mj.rendezvous", false, true, false, KeyCode.R, false);
        }

        private void SetDefaultShortcut(string id, bool ctrl, bool alt, bool shift, KeyCode key, bool pinned)
        {
            Shortcuts[id] = new ShortcutBinding
            {
                CommandId = id, Ctrl = ctrl, Alt = alt, Shift = shift, Key = key, Pinned = pinned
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
                map["timewarp"]  = new WidgetLayoutEntry { Id = "timewarp",  X = 12f, Y = 12f, Scale = 1f, Visible = true };
                map["altimetry"] = new WidgetLayoutEntry { Id = "altimetry", X = Mathf.Round((sw - 352f) * 0.5f), Y = 12f, Scale = 1f, Visible = true };
                map["resources"] = new WidgetLayoutEntry { Id = "resources", X = sw - 244f, Y = 12f, Scale = 1f, Visible = false };
                map["staging"]   = new WidgetLayoutEntry { Id = "staging",   X = 12f, Y = sh - 284f, Scale = 1f, Visible = false };
                map["nav"]       = new WidgetLayoutEntry { Id = "nav",       X = Mathf.Round((sw - 388f) * 0.5f), Y = sh - 352f, Scale = 0.88f, Visible = true };
                map["maneuver"]  = new WidgetLayoutEntry { Id = "maneuver",  X = Mathf.Round((sw - 388f) * 0.5f) + 356f, Y = sh - 134f, Scale = 1f, Visible = true };
                map["crew"]      = new WidgetLayoutEntry { Id = "crew",      X = sw - 108f, Y = sh - 122f, Scale = 1f, Visible = false };
                map["pinned"]    = new WidgetLayoutEntry { Id = "pinned",    X = 12f, Y = 78f, Scale = 1f, Visible = true };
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

                        if (n.HasValue("ReentryMode") && Enum.TryParse(n.GetValue("ReentryMode"), out ReentryGuidMode rm)) ReentryMode = rm;
                        if (n.HasValue("ReentryMaxBankDeg") && float.TryParse(n.GetValue("ReentryMaxBankDeg"), out float rmb)) ReentryMaxBankDeg = Mathf.Clamp(rmb, 15f, 175f);
                        if (n.HasValue("ReentryCorridorDeg") && float.TryParse(n.GetValue("ReentryCorridorDeg"), out float rcd)) ReentryCorridorDeg = Mathf.Clamp(rcd, 1f, 25f);
                        if (n.HasValue("ReentryRollRateDegSec") && float.TryParse(n.GetValue("ReentryRollRateDegSec"), out float rrr)) ReentryRollRateDegSec = Mathf.Clamp(rrr, 2f, 30f);
                        if (n.HasValue("ReentryCutoffMach") && float.TryParse(n.GetValue("ReentryCutoffMach"), out float rcm)) ReentryCutoffMach = Mathf.Clamp(rcm, 0.3f, 6.0f);
                        if (n.HasValue("ReentryFixedBankDeg") && float.TryParse(n.GetValue("ReentryFixedBankDeg"), out float rfb)) ReentryFixedBankDeg = Mathf.Clamp(rfb, 0f, 175f);
                        ReadBool(n, "ReentryInvertLift", ref ReentryInvertLift);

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
                            }
                        }
                    }
                }

                string scPath = Path.Combine(_pluginDataDir, "shortcuts.cfg");
                if (File.Exists(scPath))
                {
                    ConfigNode root = ConfigNode.Load(scPath);
                    ConfigNode sn = root?.GetNode("VECTORHUD_SHORTCUTS") ?? root;
                    if (sn != null)
                    {
                        foreach (ConfigNode bn in sn.GetNodes("BIND"))
                        {
                            string id = bn.GetValue("id");
                            if (string.IsNullOrEmpty(id)) continue;
                            var b = new ShortcutBinding { CommandId = id };
                            ReadBool(bn, "ctrl", ref b.Ctrl);
                            ReadBool(bn, "alt", ref b.Alt);
                            ReadBool(bn, "shift", ref b.Shift);
                            ReadBool(bn, "pinned", ref b.Pinned);
                            if (Enum.TryParse(bn.GetValue("key"), out KeyCode kc)) b.Key = kc;
                            Shortcuts[id] = b;
                        }
                    }
                }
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
                sn.AddValue("ReentryMode", ReentryMode.ToString());
                sn.AddValue("ReentryMaxBankDeg", ReentryMaxBankDeg.ToString("0.##"));
                sn.AddValue("ReentryCorridorDeg", ReentryCorridorDeg.ToString("0.##"));
                sn.AddValue("ReentryRollRateDegSec", ReentryRollRateDegSec.ToString("0.##"));
                sn.AddValue("ReentryCutoffMach", ReentryCutoffMach.ToString("0.##"));
                sn.AddValue("ReentryFixedBankDeg", ReentryFixedBankDeg.ToString("0.##"));
                sn.AddValue("ReentryInvertLift", ReentryInvertLift.ToString());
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
                var sRoot = new ConfigNode();
                sRoot.AddNode(sn);
                sRoot.Save(Path.Combine(_pluginDataDir, "settings.cfg"));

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
                    kn.AddNode(bn);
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
