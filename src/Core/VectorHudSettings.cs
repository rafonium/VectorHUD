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

    public enum ReentryGuidMode
    {
        Direct = 0,
        BankSTurn = 1
    }

    public enum StagingBehaviorMode
    {
        Smart = 0,
        Manual = 1,
        AutoHide = 2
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
    /// Persists VectorHUD v2 Fixed 4-Corner Flight Deck settings, per-scene corner visibility,
    /// telemetry slot selections (6 Essential + 8 Extended), reentry/guidance parameters,
    /// and custom shortcuts/macros inside PluginData/*.cfg (immune to ModuleManager cache invalidation).
    /// </summary>
    public sealed class VectorHudSettings
    {
        public static VectorHudSettings Instance { get; private set; }

        public const int PrimarySlotCapacity = 6;
        public const int ExtendedSlotCapacity = 8;

        public NavBallTheme NavTheme = NavBallTheme.SpaceXDark;
        public AltitudeFormatMode AltitudeFormat = AltitudeFormatMode.AutoMetric;
        public float MasterScale = 1.0f;
        public float BoxOpacity = 1.0f;
        public float CornerMargin = 12f;
        public float ModuleGap = 6f;
        public bool ShowProfiler = false;
        public bool UseStockSasForGuidance = false;
        public StagingBehaviorMode StagingMode = StagingBehaviorMode.Smart;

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
        public float ReentryTaemDistKm = 0f;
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
        public bool ReentryEnableTaemHac = true;
        public bool ReentryAutoSpeedbrake = true;
        public bool ReentryAutoRcsOff = true;
        public int ReentryHandoffMode = 0; // 0=StickOverride (+ DH safety), 1=AutoDisengage at Final Gate
        public int ReentryRunwayEndPref = 0; // 0=AUTO, 1=RWY A, 2=RWY B
        public float ReentryGlideslopeDeg = 12.0f;
        public float ReentryCustomRunwayHdgDeg = 90.0f;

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

        // 4-Corner Deck Telemetry Slots: 6 breathable Essential + 8 Expanded Drawer
        public readonly List<string> PrimaryTelemetrySlots = new List<string>
        {
            "ap", "tap", "pe", "tpe", "dynq", "mach"
        };

        public readonly List<string> ExtendedTelemetrySlots = new List<string>
        {
            "aoa", "inc", "ecc", "per", "sma", "lan", "critpct", "shmaxk"
        };

        // User-pinned custom resources shown on Ship & Crew Core (max 2)
        public readonly List<string> PinnedResources = new List<string>();

        // User-defined multi-step Shortcut Macros
        public readonly List<ShortcutMacro> Macros = new List<ShortcutMacro>();

        // Per-scene visibility for the 4-Corner Deck panels:
        // "timewarp", "director", "altimetry", "resources", "nav", "staging", "maneuver"
        private readonly Dictionary<HudSceneProfile, Dictionary<string, bool>> _sceneVisibility =
            new Dictionary<HudSceneProfile, Dictionary<string, bool>>();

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
                _sceneVisibility[p] = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

            ApplyDefaultVisibility(HudSceneProfile.Flight);
            ApplyDefaultVisibility(HudSceneProfile.MapView);
            ApplyDefaultVisibility(HudSceneProfile.TrackingStation);

            ResetDefaultShortcuts(clearExisting: true);
        }

        public void ApplyDefaultVisibility(HudSceneProfile profile)
        {
            var map = _sceneVisibility[profile];
            map.Clear();

            if (profile == HudSceneProfile.Flight)
            {
                map["timewarp"]  = true;
                map["director"]  = true;
                map["altimetry"] = true;
                map["resources"] = true;
                map["nav"]       = true;
                map["staging"]   = true;
                map["maneuver"]  = true;
            }
            else if (profile == HudSceneProfile.MapView)
            {
                map["timewarp"]  = true;
                map["director"]  = true;
                map["altimetry"] = true;
                map["resources"] = false;
                map["nav"]       = true;
                map["staging"]   = false;
                map["maneuver"]  = true;
            }
            else
            {
                map["timewarp"]  = true;
                map["director"]  = false;
                map["altimetry"] = true;
                map["resources"] = false;
                map["nav"]       = false;
                map["staging"]   = false;
                map["maneuver"]  = false;
            }
        }

        public bool IsPanelVisible(HudSceneProfile profile, string id)
        {
            if (_sceneVisibility.TryGetValue(profile, out var map) && map.TryGetValue(id, out bool v))
                return v;
            return true;
        }

        public void SetPanelVisible(HudSceneProfile profile, string id, bool visible)
        {
            if (!_sceneVisibility.TryGetValue(profile, out var map))
            {
                map = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                _sceneVisibility[profile] = map;
            }
            map[id] = visible;
        }

        public void ResetDefaultShortcuts(bool clearExisting = false)
        {
            if (clearExisting) Shortcuts.Clear();
            // 100% KSP flight-safe defaults: zero Ctrl/Shift (throttle), zero Space (staging),
            // zero Alt+W/A/S/D/Q/E/X (trim/reset trim), zero Alt+L (stock staging lock).
            SetDefaultShortcut("hud.edit", false, true, false, KeyCode.F8, false, 0);
            SetDefaultShortcut("hud.palette", false, true, false, KeyCode.BackQuote, false, 1);
            SetDefaultShortcut("hud.fmc", false, true, false, KeyCode.F, false, 5, "FMC");
            SetDefaultShortcut("hud.planner", false, true, false, KeyCode.M, false, 10, "PLAN");
            SetDefaultShortcut("mc.burst", false, true, false, KeyCode.B, false, 15, "BURN");
            SetDefaultShortcut("mc.perf", false, true, false, KeyCode.C, false, 16, "PERF");
            SetDefaultShortcut("hud.launch", false, true, false, KeyCode.G, false, 20, "ASCENT");
            SetDefaultShortcut("hud.reentry", false, true, false, KeyCode.T, false, 30, "REENTRY");
            SetDefaultShortcut("act.execnode", false, true, false, KeyCode.N, false, 40, "EXEC");
            SetDefaultShortcut("act.killrot", false, true, false, KeyCode.K, false, 45, "HOLD");
            SetDefaultShortcut("sys.planemode", false, true, false, KeyCode.P, false, 48, "PLANE");
            SetDefaultShortcut("sys.solar", false, true, false, KeyCode.None, false, 50, "SOLAR");
            SetDefaultShortcut("mj.landing", false, true, false, KeyCode.J, false, 60, "LAND");
            SetDefaultShortcut("mj.docking", false, true, false, KeyCode.I, false, 70, "DOCK");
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
                        if (n.HasValue("CornerMargin") && float.TryParse(n.GetValue("CornerMargin"), out float cm)) CornerMargin = Mathf.Clamp(cm, 0f, 32f);
                        if (n.HasValue("ModuleGap") && float.TryParse(n.GetValue("ModuleGap"), out float mg)) ModuleGap = Mathf.Clamp(mg, 0f, 24f);
                        if (n.HasValue("ShowProfiler") && bool.TryParse(n.GetValue("ShowProfiler"), out bool sp)) ShowProfiler = sp;
                        ReadBool(n, "UseStockSasForGuidance", ref UseStockSasForGuidance);
                        if (n.HasValue("StagingMode") && Enum.TryParse(n.GetValue("StagingMode"), out StagingBehaviorMode sm)) StagingMode = sm;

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

                        // Migrate cleanly from legacy 10+5 slot configs into 6 Essential + 8 Extended
                        var overflow = new List<string>();
                        string prim = n.GetValue("PrimaryTelemetry");
                        if (!string.IsNullOrEmpty(prim))
                        {
                            PrimaryTelemetrySlots.Clear();
                            foreach (string s in prim.Split(','))
                            {
                                string tr = s.Trim();
                                if (tr.Length == 0) continue;
                                if (PrimaryTelemetrySlots.Count < PrimarySlotCapacity)
                                    PrimaryTelemetrySlots.Add(tr);
                                else
                                    overflow.Add(tr);
                            }
                        }

                        string ext = n.GetValue("ExtendedTelemetry");
                        if (!string.IsNullOrEmpty(ext))
                        {
                            ExtendedTelemetrySlots.Clear();
                            for (int i = 0; i < overflow.Count && ExtendedTelemetrySlots.Count < ExtendedSlotCapacity; i++)
                                if (!ExtendedTelemetrySlots.Contains(overflow[i])) ExtendedTelemetrySlots.Add(overflow[i]);
                            foreach (string s in ext.Split(','))
                            {
                                string tr = s.Trim();
                                if (tr.Length == 0 || ExtendedTelemetrySlots.Count >= ExtendedSlotCapacity) continue;
                                if (!ExtendedTelemetrySlots.Contains(tr)) ExtendedTelemetrySlots.Add(tr);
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

                // Load v2 per-scene visibility (or gently honor visibility flags from legacy layouts.cfg)
                string deckPath = Path.Combine(_pluginDataDir, "deck.cfg");
                if (File.Exists(deckPath))
                {
                    ConfigNode root = ConfigNode.Load(deckPath);
                    ConfigNode dn = root?.GetNode("VECTORHUD_DECK") ?? root;
                    if (dn != null)
                    {
                        foreach (HudSceneProfile p in Enum.GetValues(typeof(HudSceneProfile)))
                        {
                            ConfigNode pn = dn.GetNode(p.ToString());
                            if (pn == null) continue;
                            foreach (ConfigNode.Value val in pn.values)
                            {
                                if (bool.TryParse(val.value, out bool vis))
                                    SetPanelVisible(p, val.name, vis);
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
                if (!Shortcuts.ContainsKey("sys.planemode"))
                    SetDefaultShortcut("sys.planemode", false, true, false, KeyCode.P, false, 48, "PLANE");
                if (!Shortcuts.ContainsKey("hud.fmc"))
                    SetDefaultShortcut("hud.fmc", false, true, false, KeyCode.F, false, 5, "FMC");

                // Auto-migrate legacy built-in shortcuts that collided with KSP throttle (Ctrl/Shift),
                // staging (Space), trim (Alt+A/D/X), or stock staging lock (Alt+L) without disturbing custom user binds.
                bool migrated = false;
                migrated |= MigrateLegacyBinding("hud.palette",  true,  false, false, KeyCode.Space, false, true, false, KeyCode.BackQuote);
                migrated |= MigrateLegacyBinding("mc.burst",     false, true,  true,  KeyCode.M,     false, true, false, KeyCode.B);
                migrated |= MigrateLegacyBinding("mc.perf",      false, true,  true,  KeyCode.C,     false, true, false, KeyCode.C);
                migrated |= MigrateLegacyBinding("hud.launch",   false, true,  false, KeyCode.A,     false, true, false, KeyCode.G);
                migrated |= MigrateLegacyBinding("act.execnode", false, true,  false, KeyCode.X,     false, true, false, KeyCode.N);
                migrated |= MigrateLegacyBinding("mj.landing",   false, true,  false, KeyCode.L,     false, true, false, KeyCode.J);
                migrated |= MigrateLegacyBinding("mj.docking",   false, true,  false, KeyCode.D,     false, true, false, KeyCode.I);
                if (migrated) SaveAll();
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] Failed loading PluginData config: " + ex.Message);
            }
        }

        private bool MigrateLegacyBinding(
            string id,
            bool oldCtrl, bool oldAlt, bool oldShift, KeyCode oldKey,
            bool newCtrl, bool newAlt, bool newShift, KeyCode newKey)
        {
            if (!Shortcuts.TryGetValue(id, out ShortcutBinding b) || b == null) return false;
            if (b.Ctrl != oldCtrl || b.Alt != oldAlt || b.Shift != oldShift || b.Key != oldKey) return false;
            b.Ctrl = newCtrl;
            b.Alt = newAlt;
            b.Shift = newShift;
            b.Key = newKey;
            return true;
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
                sn.AddValue("CornerMargin", CornerMargin.ToString("0.##"));
                sn.AddValue("ModuleGap", ModuleGap.ToString("0.##"));
                sn.AddValue("ShowProfiler", ShowProfiler.ToString());
                sn.AddValue("UseStockSasForGuidance", UseStockSasForGuidance.ToString());
                sn.AddValue("StagingMode", StagingMode.ToString());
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

                var dn = new ConfigNode("VECTORHUD_DECK");
                foreach (var kv in _sceneVisibility)
                {
                    var pn = new ConfigNode(kv.Key.ToString());
                    foreach (var pkv in kv.Value)
                        pn.AddValue(pkv.Key, pkv.Value.ToString());
                    dn.AddNode(pn);
                }
                var dRoot = new ConfigNode();
                dRoot.AddNode(dn);
                dRoot.Save(Path.Combine(_pluginDataDir, "deck.cfg"));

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
