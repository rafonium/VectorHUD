using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using KSP.UI.Screens;
using UnityEngine;
using UnityEngine.UI;

namespace VectorHUD.Integrations
{
    public sealed class AppLauncherEntry
    {
        public string Id;
        public string Code;
        public string Name;
        public bool IsMod;
        public Texture IconTexture;
        public Rect IconUvRect = new Rect(0f, 0f, 1f, 1f);
        public Sprite FallbackSprite;
        public ApplicationLauncherButton Button;

        public bool IsActive => Button != null && Button.toggleButton != null
            && Button.toggleButton.CurrentState == KSP.UI.UIRadioButton.State.True;

        public void Toggle()
        {
            if (Button == null || Button.toggleButton == null) return;
            try
            {
                if (IsActive) Button.SetFalse(true);
                else Button.SetTrue(true);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[VectorHUD] AppLauncher toggle failed for " + Name + ": " + ex.Message);
            }
        }
    }

    /// <summary>
    /// Safely discovers stock & third-party ApplicationLauncherButtons, extracting their REAL mod icons
    /// (RawImage.texture / Sprite) and real mod names/initials (skipping KSP's default ApplicationLauncherButton.<>c
    /// no-op callbacks and unwrapping ToolbarControl wrappers).
    /// </summary>
    public sealed class AppLauncherBridge
    {
        private readonly FieldInfo _fAppList;
        private readonly FieldInfo _fAppListMod;
        private readonly List<AppLauncherEntry> _entries = new List<AppLauncherEntry>();

        public IReadOnlyList<AppLauncherEntry> Entries => _entries;

        public AppLauncherBridge()
        {
            Type t = typeof(ApplicationLauncher);
            _fAppList = t.GetField("appList", BindingFlags.NonPublic | BindingFlags.Instance);
            _fAppListMod = t.GetField("appListMod", BindingFlags.NonPublic | BindingFlags.Instance);
        }

        public void Refresh()
        {
            _entries.Clear();
            var inst = ApplicationLauncher.Instance;
            if (inst == null) return;

            CollectList(_fAppList?.GetValue(inst) as IEnumerable, false);
            CollectList(_fAppListMod?.GetValue(inst) as IEnumerable, true);
        }

        public int GetUnreadMessageCount()
        {
            try
            {
                if (MessageSystem.Instance != null)
                {
                    var list = MessageSystem.Instance.FindMessages(m => !m.IsRead);
                    return list != null ? list.Count : 0;
                }
            }
            catch { }
            return 0;
        }

        private void CollectList(IEnumerable raw, bool isMod)
        {
            if (raw == null) return;
            foreach (object obj in raw)
            {
                if (!(obj is ApplicationLauncherButton btn) || btn == null) continue;
                if (!btn.gameObject.activeSelf) continue;

                ExtractVisualIcon(btn, out Texture tex, out Rect uv, out Sprite sp);
                string name = InferAppName(btn, isMod, tex, sp);
                if (name.IndexOf("VectorHUD", StringComparison.OrdinalIgnoreCase) >= 0) continue;

                _entries.Add(new AppLauncherEntry
                {
                    Id = (isMod ? "mod_" : "stk_") + btn.GetInstanceID(),
                    Name = name,
                    Code = MakeCode(name),
                    IsMod = isMod,
                    IconTexture = tex,
                    IconUvRect = uv,
                    FallbackSprite = sp,
                    Button = btn
                });
            }
        }

        private static void ExtractVisualIcon(ApplicationLauncherButton btn, out Texture tex, out Rect uv, out Sprite sp)
        {
            tex = null;
            uv = new Rect(0f, 0f, 1f, 1f);
            sp = null;

            try
            {
                if (btn.sprite != null && btn.sprite.texture != null)
                {
                    tex = btn.sprite.texture;
                    uv = btn.sprite.uvRect;
                    return;
                }

                // Fallback: look for any RawImage or Image icon inside button hierarchy (e.g. animated stock buttons)
                var rawImgs = btn.GetComponentsInChildren<RawImage>(true);
                for (int i = 0; i < rawImgs.Length; i++)
                {
                    if (rawImgs[i] != null && rawImgs[i].texture != null)
                    {
                        tex = rawImgs[i].texture;
                        uv = rawImgs[i].uvRect;
                        return;
                    }
                }

                var imgs = btn.GetComponentsInChildren<Image>(true);
                for (int i = 0; i < imgs.Length; i++)
                {
                    var im = imgs[i];
                    if (im == null || im.sprite == null) continue;
                    // Skip generic button background frame sprites
                    if (im.gameObject == btn.gameObject || (btn.toggleButton != null && im.gameObject == btn.toggleButton.gameObject))
                        continue;
                    sp = im.sprite;
                    return;
                }
            }
            catch { }
        }

        private static string InferAppName(ApplicationLauncherButton btn, bool isMod, Texture tex, Sprite sp)
        {
            // 1. Inspect ALL delegates in invocation lists, skipping ApplicationLauncherButton's built-in <>c no-ops!
            Delegate[] callbacks = { btn.onTrue, btn.onFalse, btn.onLeftClick, btn.onRightClick, btn.onEnable, btn.onDisable, btn.onHover };
            string toolbarFallback = null;

            for (int c = 0; c < callbacks.Length; c++)
            {
                Delegate del = callbacks[c];
                if (del == null) continue;
                Delegate[] invs;
                try { invs = del.GetInvocationList(); }
                catch { continue; }

                for (int i = invs.Length - 1; i >= 0; i--)
                {
                    Delegate d = invs[i];
                    if (d == null) continue;

                    Type declType = UnwrapClosureType(d.Target != null ? d.Target.GetType() : d.Method?.DeclaringType);
                    if (declType == null || declType == typeof(ApplicationLauncherButton) || declType == typeof(ApplicationLauncher))
                        continue;

                    string asm = declType.Assembly.GetName().Name;

                    // Unwrap ToolbarControl wrapper to get the ACTUAL wrapped mod name!
                    if (asm.IndexOf("ToolbarControl", StringComparison.OrdinalIgnoreCase) >= 0 && d.Target != null)
                    {
                        string unwrapped = TryReadToolbarControlName(d.Target);
                        if (!string.IsNullOrEmpty(unwrapped)) return CleanLabel(unwrapped);
                        toolbarFallback = "Toolbar";
                        continue;
                    }

                    if (isMod && asm != "Assembly-CSharp" && asm != "Assembly-CSharp-firstpass")
                        return CleanLabel(asm);

                    if (!isMod || asm == "Assembly-CSharp")
                        return CleanLabel(declType.Name);
                }
            }

            // 2. Texture asset path often starts with exact mod folder: e.g. "SystemHeat/UI/..." or "GravityTurn/..."
            string texName = tex != null ? tex.name : (sp != null ? sp.name : null);
            string fromTex = ExtractModFromAssetName(texName);
            if (!string.IsNullOrEmpty(fromTex)) return CleanLabel(fromTex);

            if (!string.IsNullOrEmpty(toolbarFallback)) return toolbarFallback;

            string goName = CleanLabel(btn.name);
            return !string.IsNullOrEmpty(goName) && !goName.Equals("Clone", StringComparison.OrdinalIgnoreCase)
                ? goName
                : (isMod ? "Mod App" : "Stock App");
        }

        private static Type UnwrapClosureType(Type t)
        {
            while (t != null && (t.Name.StartsWith("<", StringComparison.Ordinal) || t.Name.Contains("__DisplayClass")))
                t = t.DeclaringType;
            return t;
        }

        private static string TryReadToolbarControlName(object target)
        {
            try
            {
                Type t = target.GetType();
                // Check direct fields & nested fields for ToolbarControl's modName / toolTip / nameSpace
                string[] preferredFields = { "modName", "toolTip", "nameSpace", "modId" };
                for (int i = 0; i < preferredFields.Length; i++)
                {
                    var f = t.GetField(preferredFields[i], BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                    if (f != null && f.FieldType == typeof(string))
                    {
                        string val = f.GetValue(target) as string;
                        if (!string.IsNullOrEmpty(val)) return val;
                    }
                    var p = t.GetProperty(preferredFields[i], BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                    if (p != null && p.PropertyType == typeof(string))
                    {
                        string val = p.GetValue(target) as string;
                        if (!string.IsNullOrEmpty(val)) return val;
                    }
                }

                // If closure captured the ToolbarControl instance in a field, step one level inside
                var fields = t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                for (int i = 0; i < fields.Length; i++)
                {
                    object inner = fields[i].GetValue(target);
                    if (inner == null || inner == target) continue;
                    Type it = inner.GetType();
                    if (it.Name.IndexOf("ToolbarControl", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    for (int k = 0; k < preferredFields.Length; k++)
                    {
                        var f2 = it.GetField(preferredFields[k], BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                        if (f2 != null && f2.FieldType == typeof(string))
                        {
                            string val = f2.GetValue(inner) as string;
                            if (!string.IsNullOrEmpty(val)) return val;
                        }
                    }
                }
            }
            catch { }
            return null;
        }

        private static string ExtractModFromAssetName(string assetName)
        {
            if (string.IsNullOrEmpty(assetName)) return null;
            int slash = assetName.IndexOf('/');
            if (slash > 1)
            {
                string folder = assetName.Substring(0, slash);
                if (!folder.Equals("Squad", StringComparison.OrdinalIgnoreCase)
                 && !folder.Equals("SquadExpansion", StringComparison.OrdinalIgnoreCase))
                    return folder;
            }
            // Use filename without path/extension if meaningful
            int lastSlash = assetName.LastIndexOf('/');
            string leaf = lastSlash >= 0 ? assetName.Substring(lastSlash + 1) : assetName;
            leaf = leaf.Replace("(Clone)", "").Replace("_icon", "").Replace("icon_", "").Replace("Icon", "").Trim('_', '-', ' ');
            return leaf.Length >= 2 ? leaf : null;
        }

        private static string CleanLabel(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            string s = raw
                .Replace("(Clone)", "")
                .Replace("ApplicationLauncher", "")
                .Replace("AppLauncher", "")
                .Replace("Button", "")
                .Replace("Controller", "")
                .Replace("Toolbar", "")
                .Replace("Module", "")
                .Replace("_", " ")
                .Trim();
            return s;
        }

        private static string MakeCode(string name)
        {
            if (string.IsNullOrEmpty(name)) return "APP";
            string upper = name.ToUpperInvariant();
            if (upper.Contains("SYSTEMHEAT")) return "HEAT";
            if (upper.Contains("DYNAMICBATTERY") || upper.Contains("BATTERY")) return "DBS";
            if (upper.Contains("TRAJECT")) return "TRAJ";
            if (upper.Contains("SCANSAT")) return "SCAN";
            if (upper.Contains("MECHJEB")) return "MJ2";
            if (upper.Contains("ENGINEER")) return "KER";
            if (upper.Contains("BETTERTIME")) return "BTW";
            if (upper.Contains("GRAVITYTURN")) return "GT";
            if (upper.Contains("FINALFRONTIER")) return "FF";
            if (upper.Contains("MESSAGE")) return "MSG";
            if (upper.Contains("CONTRACT")) return "CTR";
            if (upper.Contains("RESOURCE")) return "RES";
            if (upper.Contains("DELTAV")) return "DV";
            if (upper.Contains("ALARM")) return "ALM";
            if (upper.Contains("KSPEDIA")) return "PED";
            if (upper.Contains("TUFX")) return "TUFX";
            if (upper.Contains("SCATTERER")) return "SCAT";
            if (upper.Contains("WATERFALL")) return "WFL";
            if (upper.Contains("KOPERNICUS")) return "KOP";
            if (upper.Contains("JANITOR")) return "JAN";
            if (upper.Contains("HYPEREDIT")) return "HYP";

            // Build initials from capital letters / word starts (e.g. "Gravity Turn" -> "GT")
            string initials = "";
            string[] words = name.Split(new[] { ' ', '-', '.' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length >= 2)
            {
                for (int i = 0; i < words.Length && initials.Length < 4; i++)
                    if (char.IsLetterOrDigit(words[i][0])) initials += char.ToUpperInvariant(words[i][0]);
            }
            if (initials.Length >= 2) return initials;

            string letters = "";
            for (int i = 0; i < upper.Length && letters.Length < 4; i++)
                if (char.IsLetterOrDigit(upper[i])) letters += upper[i];
            return letters.Length > 0 ? letters : "APP";
        }
    }
}
