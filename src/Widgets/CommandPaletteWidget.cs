using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using VectorHUD.Core;
using VectorHUD.Integrations;
using VectorHUD.Rendering;
using VectorHUD.Windowing;

namespace VectorHUD.Widgets
{
    public sealed class PaletteCommand
    {
        public string Id;
        public string Label;
        public string Category; // "auto", "hud", "act"
        public Func<bool> IsActive;
        public Action Execute;
    }

    /// <summary>
    /// MechJeb2 & VectorHUD Command Palette (Ctrl+Space) + Optional Pinned Vector Strip (DESIGN_GUIDE.md + command-palette.html):
    /// - Fixed-height header-draggable popup (420x282) with instant search, ALL|AUTO|HUD|ACT filters,
    ///   one-click Pin to Strip, and click-to-rebind custom shortcuts persisted to shortcuts.cfg.
    /// - Global keyboard shortcut dispatcher guarded against active TMP_InputField typing.
    /// </summary>
    public sealed class CommandPaletteWidget
    {
        public WidgetFrame PinnedStripFrame { get; }

        private readonly VectorHudSettings _cfg;
        private readonly MechJebBridge _mj;
        private readonly List<PaletteCommand> _commands = new List<PaletteCommand>();
        private readonly List<PaletteCommand> _builtinCommands = new List<PaletteCommand>();

        private PopupFrame _popup;
        private TMP_InputField _searchInp;
        private RectTransform _listContent;
        private TextMeshProUGUI _footerHint;

        private readonly VectorRectGraphic[] _catBgs = new VectorRectGraphic[4];
        private readonly TextMeshProUGUI[] _catLbls = new TextMeshProUGUI[4];
        private readonly string[] _catIds = { "all", "auto", "hud", "act" };

        private string _activeCat = "all";
        private string _rebindingCmdId;
        private WidgetLayoutVariant _pinnedVariant = WidgetLayoutVariant.Default;

        public CommandPaletteWidget(Transform canvasRoot, VectorHudSettings cfg, MechJebBridge mj)
        {
            _cfg = cfg;
            _mj = mj;

            PinnedStripFrame = WidgetFrame.Create("pinned", canvasRoot, 240f, 26f, 0f);
            BuildPopup(canvasRoot);
        }

        public void RegisterBuiltIn(string id, string label, string category, Action execute, Func<bool> isActive = null)
        {
            _builtinCommands.Add(new PaletteCommand
            {
                Id = id, Label = label, Category = category, Execute = execute, IsActive = isActive
            });
        }

        public void RebuildCatalog()
        {
            _commands.Clear();
            _commands.AddRange(_builtinCommands);

            // Dynamically expose every discovered MechJeb2 DisplayModule
            var mjMods = _mj.DisplayModules;
            for (int i = 0; i < mjMods.Count; i++)
            {
                var dm = mjMods[i];
                string id = "mj." + dm.TypeName.Replace("MechJebModule", "").ToLowerInvariant();
                _commands.Add(new PaletteCommand
                {
                    Id = id,
                    Label = dm.DisplayName,
                    Category = "auto",
                    IsActive = dm.IsEnabled,
                    Execute = () => dm.SetEnabled(!dm.IsEnabled())
                });
            }

            RebuildPinnedStrip();
            if (_popup.IsOpen) RebuildPaletteList();
        }

        public void TogglePalette()
        {
            if (_popup.IsOpen)
            {
                _rebindingCmdId = null;
                _popup.Hide();
            }
            else
            {
                _rebindingCmdId = null;
                VectorResources.SetInputTextQuiet(_searchInp, string.Empty);
                RebuildPaletteList();
                _popup.Show();
                _searchInp.ActivateInputField();
            }
        }

        private void BuildPopup(Transform canvasRoot)
        {
            _popup = PopupFrame.Create("CommandPalette", canvasRoot, 420f, 282f, 26f, 22f);

            var title = VectorResources.CreateText("Title", _popup.HeaderRect, "COMMANDS", 9f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(title.rectTransform, 10f, 6f, 120f, 14f);

            // Search input + Category filter pills inside body top
            _searchInp = VectorResources.CreateInputField("Search", _popup.BodyRect, "", "Search...", 9.5f,
                TMP_InputField.ContentType.Standard, TextAlignmentOptions.MidlineLeft);
            VectorResources.SetTopLeft(_searchInp.GetComponent<RectTransform>(), 0f, 0f, 212f, 22f);
            _searchInp.onValueChanged.AddListener(_ => RebuildPaletteList());

            string[] catNames = { "ALL", "AUTO", "HUD", "ACT" };
            for (int i = 0; i < 4; i++)
            {
                string cid = _catIds[i];
                VectorResources.CreateButton("Cat_" + cid, _popup.BodyRect, catNames[i], 7.5f, () =>
                {
                    _activeCat = cid;
                    RefreshCatTabs();
                    RebuildPaletteList();
                }, out _catBgs[i], out _catLbls[i]);
                VectorResources.SetTopLeft(_catBgs[i].rectTransform, 218f + i * 47f, 0f, 45f, 22f);
            }

            var listHost = VectorResources.CreateUIObject("CmdScroll", _popup.BodyRect);
            VectorResources.SetTopLeft(listHost.GetComponent<RectTransform>(), 0f, 28f, 404f, 194f);
            PopupFrame.CreateOverlayScrollView(listHost.transform, out _listContent);

            _footerHint = VectorResources.CreateText("Hint", _popup.FooterRect, "", 8f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft);
            VectorResources.SetTopLeft(_footerHint.rectTransform, 10f, 3f, 380f, 16f);

            RefreshCatTabs();
        }

        private void RefreshCatTabs()
        {
            for (int i = 0; i < 4; i++)
            {
                bool on = _catIds[i] == _activeCat;
                VectorResources.SetButtonStyle(_catBgs[i], _catLbls[i],
                    on ? VectorResources.AccentFill : VectorResources.Surface1,
                    on ? VectorResources.Accent : VectorResources.Line,
                    on ? VectorResources.Accent : VectorResources.FgMuted);
            }
        }

        private void RebuildPaletteList()
        {
            ClearChildren(_listContent);
            string q = (_searchInp.text ?? string.Empty).Trim();

            for (int i = 0; i < _commands.Count; i++)
            {
                PaletteCommand cmd = _commands[i];
                if (_activeCat != "all" && cmd.Category != _activeCat) continue;
                if (q.Length > 0 && cmd.Label.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0
                                 && cmd.Id.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;

                _cfg.Shortcuts.TryGetValue(cmd.Id, out ShortcutBinding bind);
                bool isPinned = bind != null && bind.Pinned;
                bool isActive = cmd.IsActive != null && cmd.IsActive();
                bool isRebinding = _rebindingCmdId == cmd.Id;

                var row = VectorResources.CreatePanel("Cmd_" + cmd.Id, _listContent,
                    isActive ? new Color(0.133f, 0.773f, 0.369f, 0.08f) : VectorResources.Surface1,
                    isRebinding ? VectorResources.Accent : VectorResources.LineSoft, 1f, true);
                var le = row.gameObject.AddComponent<LayoutElement>();
                le.preferredHeight = 24f;

                // Pin star toggle (pure-vector star glyph)
                VectorResources.CreateButton("Pin", row.transform, "", 10f, () =>
                {
                    TogglePin(cmd.Id);
                    RebuildPaletteList();
                }, out var pBg, out var pLbl);
                VectorResources.SetButtonStyle(pBg, pLbl, Color.clear, Color.clear, Color.clear);
                pBg.Glyph = isPinned ? VectorGlyphType.StarFilled : VectorGlyphType.StarOutline;
                pBg.GlyphColor = isPinned ? VectorResources.Amber : VectorResources.FgDim;
                pBg.SetVerticesDirty();
                VectorResources.SetTopLeft(pBg.rectTransform, 3f, 2f, 20f, 20f);

                // Command Execute trigger
                VectorResources.CreateButton("Run", row.transform, "", 8.5f, () =>
                {
                    cmd.Execute?.Invoke();
                    if (cmd.Category == "act") _popup.Hide();
                    else RebuildPaletteList();
                }, out var runBg, out _);
                VectorResources.SetButtonStyle(runBg, null, Color.clear, Color.clear, Color.clear);
                VectorResources.SetTopLeft(runBg.rectTransform, 24f, 0f, 268f, 24f);

                var lbl = VectorResources.CreateText("Name", runBg.transform, cmd.Label, 8.5f,
                    isActive ? VectorResources.Ok : VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Bold, true);
                VectorResources.Stretch(lbl.rectTransform, 4f, 0f, 4f, 0f);

                // Rebind Key Button
                string keyTxt = isRebinding ? "PRESS KEY" : (bind != null ? bind.FormatLabel() : "BIND");
                VectorResources.CreateButton("Key", row.transform, keyTxt, 7.5f, () =>
                {
                    _rebindingCmdId = isRebinding ? null : cmd.Id;
                    _footerHint.text = _rebindingCmdId != null ? "ESC cancel · BACKSPACE clear" : string.Empty;
                    RebuildPaletteList();
                }, out var kBg, out var kLbl);
                VectorResources.SetButtonStyle(kBg, kLbl,
                    isRebinding ? VectorResources.AccentFill : VectorResources.WellBg,
                    isRebinding ? VectorResources.Accent : VectorResources.Line,
                    isRebinding ? VectorResources.Accent : (bind != null && bind.Key != KeyCode.None ? VectorResources.Fg2 : VectorResources.FgDim));
                VectorResources.SetTopLeft(kBg.rectTransform, 298f, 3f, 94f, 18f);
            }
        }

        private void TogglePin(string cmdId)
        {
            if (!_cfg.Shortcuts.TryGetValue(cmdId, out ShortcutBinding b))
            {
                b = new ShortcutBinding { CommandId = cmdId };
                _cfg.Shortcuts[cmdId] = b;
            }
            b.Pinned = !b.Pinned;
            _cfg.SaveAll();
            RebuildPinnedStrip();
        }

        public void SetPinnedVariant(WidgetLayoutVariant variant)
        {
            _pinnedVariant = VectorHudSettings.SanitizeVariant("pinned", variant);
            RebuildPinnedStrip();
        }

        public void RebuildPinnedStrip()
        {
            ClearChildren(PinnedStripFrame.ContentRect);
            var pinned = new List<PaletteCommand>();
            for (int i = 0; i < _commands.Count; i++)
            {
                PaletteCommand cmd = _commands[i];
                if (_cfg.Shortcuts.TryGetValue(cmd.Id, out ShortcutBinding b) && b.Pinned)
                    pinned.Add(cmd);
            }

            if (_pinnedVariant == WidgetLayoutVariant.VerticalSlim)
            {
                // Single narrow vertical column (78px wide)
                const float w = 78f;
                const float chipW = 70f;
                if (pinned.Count == 0)
                {
                    VectorResources.CreateButton("OpenPalChip", PinnedStripFrame.ContentRect, "CMD", 8f, TogglePalette, out var oBg, out _);
                    VectorResources.SetTopLeft(oBg.rectTransform, 4f, 4f, chipW, 20f);
                    PinnedStripFrame.SetCoreSize(w, 28f);
                    return;
                }

                for (int i = 0; i < pinned.Count; i++)
                {
                    PaletteCommand cmd = pinned[i];
                    string shortLbl = ShortChipLabel(cmd.Label);
                    VectorResources.CreateButton("Chip_" + cmd.Id, PinnedStripFrame.ContentRect, shortLbl, 7.8f, () =>
                    {
                        cmd.Execute?.Invoke();
                        RebuildPinnedStrip();
                    }, out var cBg, out var cLbl);

                    bool active = cmd.IsActive != null && cmd.IsActive();
                    VectorResources.SetButtonStyle(cBg, cLbl,
                        active ? VectorResources.AccentFill : VectorResources.Surface1,
                        active ? VectorResources.Accent : VectorResources.Line,
                        active ? VectorResources.Accent : VectorResources.Fg2);
                    VectorResources.SetTopLeft(cBg.rectTransform, 4f, 4f + i * 23f, chipW, 20f);
                }

                PinnedStripFrame.SetCoreSize(w, Mathf.Max(28f, 4f + pinned.Count * 23f + 1f));
                return;
            }

            if (_pinnedVariant == WidgetLayoutVariant.Vertical)
            {
                // Compact 2-column vertical grid (148px wide)
                const float w = 148f;
                const float chipW = 68f;
                if (pinned.Count == 0)
                {
                    VectorResources.CreateButton("OpenPalChip", PinnedStripFrame.ContentRect, "CMD", 8f, TogglePalette, out var oBg, out _);
                    VectorResources.SetTopLeft(oBg.rectTransform, 4f, 4f, 140f, 20f);
                    PinnedStripFrame.SetCoreSize(w, 28f);
                    return;
                }

                for (int i = 0; i < pinned.Count; i++)
                {
                    PaletteCommand cmd = pinned[i];
                    string shortLbl = ShortChipLabel(cmd.Label);
                    int col = i % 2;
                    int row = i / 2;

                    VectorResources.CreateButton("Chip_" + cmd.Id, PinnedStripFrame.ContentRect, shortLbl, 7.8f, () =>
                    {
                        cmd.Execute?.Invoke();
                        RebuildPinnedStrip();
                    }, out var cBg, out var cLbl);

                    bool active = cmd.IsActive != null && cmd.IsActive();
                    VectorResources.SetButtonStyle(cBg, cLbl,
                        active ? VectorResources.AccentFill : VectorResources.Surface1,
                        active ? VectorResources.Accent : VectorResources.Line,
                        active ? VectorResources.Accent : VectorResources.Fg2);
                    VectorResources.SetTopLeft(cBg.rectTransform, 4f + col * 72f, 4f + row * 23f, chipW, 20f);
                }

                int rows = (pinned.Count + 1) / 2;
                PinnedStripFrame.SetCoreSize(w, Mathf.Max(28f, 4f + rows * 23f + 1f));
                return;
            }

            // Default: single horizontal slim strip
            float x = 4f;
            for (int i = 0; i < pinned.Count; i++)
            {
                PaletteCommand cmd = pinned[i];
                string shortLbl = ShortChipLabel(cmd.Label);
                float w = Mathf.Clamp(shortLbl.Length * 6.5f + 14f, 42f, 84f);

                VectorResources.CreateButton("Chip_" + cmd.Id, PinnedStripFrame.ContentRect, shortLbl, 8f, () =>
                {
                    cmd.Execute?.Invoke();
                    RebuildPinnedStrip();
                }, out var cBg, out var cLbl);

                bool active = cmd.IsActive != null && cmd.IsActive();
                VectorResources.SetButtonStyle(cBg, cLbl,
                    active ? VectorResources.AccentFill : VectorResources.Surface1,
                    active ? VectorResources.Accent : VectorResources.Line,
                    active ? VectorResources.Accent : VectorResources.Fg2);
                VectorResources.SetTopLeft(cBg.rectTransform, x, 3f, w, 20f);
                x += w + 4f;
            }

            if (pinned.Count == 0)
            {
                VectorResources.CreateButton("OpenPalChip", PinnedStripFrame.ContentRect, "CMD", 8f, TogglePalette, out var oBg, out _);
                VectorResources.SetTopLeft(oBg.rectTransform, 4f, 3f, 44f, 20f);
                x = 52f;
            }

            PinnedStripFrame.SetCoreSize(Mathf.Max(56f, x), 26f);
        }

        /// <summary>
        /// Processes live shortcut capture (when rebinding) and global hotkeys (with typing-field guard).
        /// </summary>
        public void UpdateShortcuts()
        {
            if (_rebindingCmdId != null)
            {
                CaptureRebindKey();
                return;
            }

            // Never fire global shortcuts while user is typing in any input field
            if (IsTypingInInputField()) return;

            bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            bool alt  = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

            // Escape closes open Command Palette
            if (_popup.IsOpen && Input.GetKeyDown(KeyCode.Escape))
            {
                _popup.Hide();
                return;
            }

            foreach (var kv in _cfg.Shortcuts)
            {
                ShortcutBinding b = kv.Value;
                if (b == null || b.Key == KeyCode.None) continue;
                if (b.Ctrl != ctrl || b.Alt != alt || b.Shift != shift) continue;
                if (!Input.GetKeyDown(b.Key)) continue;

                ExecuteById(b.CommandId);
                break;
            }
        }

        private void CaptureRebindKey()
        {
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                _rebindingCmdId = null;
                _footerHint.text = string.Empty;
                RebuildPaletteList();
                return;
            }

            if (Input.GetKeyDown(KeyCode.Backspace) || Input.GetKeyDown(KeyCode.Delete))
            {
                if (_cfg.Shortcuts.TryGetValue(_rebindingCmdId, out var b))
                {
                    b.Key = KeyCode.None;
                    b.Ctrl = b.Alt = b.Shift = false;
                }
                _cfg.SaveAll();
                _rebindingCmdId = null;
                _footerHint.text = string.Empty;
                RebuildPaletteList();
                return;
            }

            if (!Input.anyKeyDown) return;

            bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            bool alt  = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

            foreach (KeyCode kc in Enum.GetValues(typeof(KeyCode)))
            {
                if (kc == KeyCode.None || kc >= KeyCode.Mouse0) continue;
                if (kc == KeyCode.LeftControl || kc == KeyCode.RightControl
                 || kc == KeyCode.LeftAlt || kc == KeyCode.RightAlt
                 || kc == KeyCode.LeftShift || kc == KeyCode.RightShift) continue;

                if (Input.GetKeyDown(kc))
                {
                    if (!_cfg.Shortcuts.TryGetValue(_rebindingCmdId, out var b))
                    {
                        b = new ShortcutBinding { CommandId = _rebindingCmdId };
                        _cfg.Shortcuts[_rebindingCmdId] = b;
                    }
                    b.Ctrl = ctrl; b.Alt = alt; b.Shift = shift; b.Key = kc;
                    _cfg.SaveAll();
                    _rebindingCmdId = null;
                    _footerHint.text = string.Empty;
                    RebuildPaletteList();
                    return;
                }
            }
        }

        private void ExecuteById(string cmdId)
        {
            for (int i = 0; i < _commands.Count; i++)
            {
                if (string.Equals(_commands[i].Id, cmdId, StringComparison.OrdinalIgnoreCase))
                {
                    _commands[i].Execute?.Invoke();
                    return;
                }
            }
        }

        private static bool IsTypingInInputField()
        {
            if (EventSystem.current == null) return false;
            GameObject sel = EventSystem.current.currentSelectedGameObject;
            if (sel == null) return false;
            var tmpInp = sel.GetComponent<TMP_InputField>();
            if (tmpInp != null && tmpInp.isFocused) return true;
            var legacyInp = sel.GetComponent<InputField>();
            return legacyInp != null && legacyInp.isFocused;
        }

        private static string ShortChipLabel(string name)
        {
            if (string.IsNullOrEmpty(name)) return "CMD";
            string u = name.ToUpperInvariant();
            if (u.Contains("BURST")) return "BURST";
            if (u.Contains("CONIC")) return "CONIC";
            if (u.Contains("REENTRY") || u.Contains("TRAJECT")) return "REENTRY";
            if (u.Contains("ASCENT")) return "ASCENT";
            if (u.Contains("LANDING")) return "LAND";
            if (u.Contains("DOCKING")) return "DOCK";
            if (u.Contains("RENDEZVOUS")) return "RDV";
            if (u.Contains("PLANNER")) return "PLAN";
            if (u.Contains("EXECUTE")) return "EXEC";
            if (u.Contains("KILL")) return "HOLD";
            return u.Length > 8 ? u.Substring(0, 8) : u;
        }

        private static void ClearChildren(Transform t)
        {
            for (int i = t.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(t.GetChild(i).gameObject);
        }
    }
}
