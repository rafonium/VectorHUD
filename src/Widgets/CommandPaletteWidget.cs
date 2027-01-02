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
        public string Category; // "sys", "act", "hud", "auto", "mac"
        public Func<bool> IsActive;
        public Action Execute;
    }

    /// <summary>
    /// Tier-3 Shortcut & Macro Studio Popup (Alt+` — DESIGN_GUIDE.md v2):
    /// - 2-Tab Popup (512x348):
    ///   * COMMANDS: Instant search + filter pills (ALL|KEY|SYS|ACT|HUD|AUTO|MAC), click-to-run,
    ///     live hotkey capture with automatic conflict resolution, and per-binding mute toggle.
    ///   * MACROS: Visual multi-action Macro Builder — chain up to 8 commands into 1 custom shortcut!
    /// (Redundant HUD Pinned Strip retired in Fixed 4-Corner Flight Deck.)
    /// </summary>
    public sealed class CommandPaletteWidget
    {
        private readonly VectorHudSettings _cfg;
        private readonly MechJebBridge _mj;
        private readonly List<PaletteCommand> _commands = new List<PaletteCommand>();
        private readonly List<PaletteCommand> _builtinCommands = new List<PaletteCommand>();

        // Popup & 2 Main Tabs (0=COMMANDS, 1=MACROS)
        private PopupFrame _popup;
        private readonly VectorRectGraphic[] _mainTabBgs = new VectorRectGraphic[2];
        private readonly TextMeshProUGUI[] _mainTabLbls = new TextMeshProUGUI[2];
        private readonly GameObject[] _mainPanes = new GameObject[2];
        private int _activeMainTab;
        private TextMeshProUGUI _footerHint;
        private VectorRectGraphic _resetBtnBg;
        private TextMeshProUGUI _resetBtnLbl;
        private float _resetConfirmUntil;

        // Tab 0: COMMANDS
        private TMP_InputField _searchInp;
        private RectTransform _cmdListContent;
        private readonly VectorRectGraphic[] _catBgs = new VectorRectGraphic[7];
        private readonly TextMeshProUGUI[] _catLbls = new TextMeshProUGUI[7];
        private readonly string[] _catIds = { "all", "key", "sys", "act", "hud", "auto", "mac" };
        private string _activeCat = "all";

        // Tab 1: MACROS
        private RectTransform _macroListContent;
        private GameObject _macroDetailGo;
        private TextMeshProUGUI _macroEmptyLbl;
        private TMP_InputField _macroNameInp, _macroStepSearchInp;
        private VectorRectGraphic _macroColorBg, _macroKeyBg;
        private TextMeshProUGUI _macroColorLbl, _macroKeyLbl;
        private RectTransform _macroStepsContent, _macroPickContent;
        private string _selectedMacroId;

        private string _rebindingCmdId;

        private static readonly string[] ColorTagNames = { "AUTO", "CYAN", "GRN", "AMB", "RED" };

        public CommandPaletteWidget(Transform canvasRoot, VectorHudSettings cfg, MechJebBridge mj)
        {
            _cfg = cfg;
            _mj = mj;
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

            // Expose user macros as first-class commands
            for (int i = 0; i < _cfg.Macros.Count; i++)
            {
                ShortcutMacro m = _cfg.Macros[i];
                if (m == null || string.IsNullOrEmpty(m.Id)) continue;
                ShortcutMacro captured = m;
                _commands.Add(new PaletteCommand
                {
                    Id = captured.Id,
                    Label = "Macro: " + (string.IsNullOrEmpty(captured.Name) ? "Untitled" : captured.Name),
                    Category = "mac",
                    Execute = () => ExecuteMacro(captured)
                });
            }

            // Dynamically expose every discovered MechJeb2 DisplayModule
            if (_mj != null)
            {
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
            }

            if (_popup.IsOpen) RefreshActiveTab();
        }

        private void ExecuteMacro(ShortcutMacro m)
        {
            if (m == null || m.Steps.Count == 0) return;
            for (int i = 0; i < m.Steps.Count; i++)
            {
                string stepId = m.Steps[i];
                if (string.IsNullOrEmpty(stepId) || stepId == m.Id) continue; // block self-recursion
                ExecuteById(stepId);
            }
        }

        public void TogglePalette() => OpenPaletteTab(-1);

        private void OpenPaletteTab(int tabIndex, bool forceOpen = false)
        {
            if (_popup.IsOpen && !forceOpen && (tabIndex < 0 || tabIndex == _activeMainTab))
            {
                _rebindingCmdId = null;
                _popup.Hide();
                return;
            }

            _rebindingCmdId = null;
            _footerHint.text = "Click any command to run · Click hotkey pill to rebind";
            if (tabIndex >= 0) _activeMainTab = Mathf.Clamp(tabIndex, 0, 1);
            if (_activeMainTab == 0) VectorResources.SetInputTextQuiet(_searchInp, string.Empty);

            SwitchMainTab(_activeMainTab);
            _popup.Show();
            if (_activeMainTab == 0) _searchInp.ActivateInputField();
        }

        private void BuildPopup(Transform canvasRoot)
        {
            _popup = PopupFrame.Create("CommandPalette", canvasRoot, 512f, 348f, 26f, 24f);
            _popup.OnClosed += () => { _rebindingCmdId = null; _cfg.SaveAll(); };

            var title = VectorResources.CreateText("Title", _popup.HeaderRect, "SHORTCUTS", 9f, VectorResources.Fg, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(title.rectTransform, 10f, 6f, 92f, 14f);

            string[] mainTabs = { "COMMANDS", "MACROS" };
            for (int i = 0; i < 2; i++)
            {
                int idx = i;
                VectorResources.CreateButton("MTab_" + mainTabs[i], _popup.HeaderRect, mainTabs[i], 7.5f, () => SwitchMainTab(idx), out _mainTabBgs[i], out _mainTabLbls[i]);
                VectorResources.SetTopLeft(_mainTabBgs[i].rectTransform, 114f + i * 86f, 4f, 82f, 18f);
            }

            for (int i = 0; i < 2; i++)
            {
                _mainPanes[i] = VectorResources.CreateUIObject("MPane_" + i, _popup.BodyRect);
                VectorResources.Stretch(_mainPanes[i].GetComponent<RectTransform>());
            }

            BuildCommandsTab(_mainPanes[0].transform);
            BuildMacrosTab(_mainPanes[1].transform);

            // Footer
            _footerHint = VectorResources.CreateText("Hint", _popup.FooterRect, "Click any command to run · Click hotkey pill to rebind", 7.6f, VectorResources.FgMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, true);
            VectorResources.SetTopLeft(_footerHint.rectTransform, 10f, 3f, 386f, 18f);

            VectorResources.CreateButton("ResetKeys", _popup.FooterRect, "RESET KEYS", 7.4f, OnResetDefaultsClick, out _resetBtnBg, out _resetBtnLbl);
            VectorResources.SetButtonStyle(_resetBtnBg, _resetBtnLbl, VectorResources.Surface1, Color.clear, VectorResources.FgMuted);
            VectorResources.SetTopLeft(_resetBtnBg.rectTransform, 412f, 3f, 90f, 18f);

            SwitchMainTab(0);
        }

        private void OnResetDefaultsClick()
        {
            float now = Time.unscaledTime;
            if (now <= _resetConfirmUntil)
            {
                _resetConfirmUntil = 0f;
                _cfg.ResetDefaultShortcuts(clearExisting: true);
                _cfg.SaveAll();
                RefreshActiveTab();
                _footerHint.text = "Default shortcuts restored";
                _footerHint.color = VectorResources.Ok;
                VectorResources.SetButtonStyle(_resetBtnBg, _resetBtnLbl, VectorResources.Surface1, Color.clear, VectorResources.FgMuted);
                _resetBtnLbl.text = "RESET KEYS";
            }
            else
            {
                _resetConfirmUntil = now + 3.5f;
                _resetBtnLbl.text = "CONFIRM?";
                VectorResources.SetButtonStyle(_resetBtnBg, _resetBtnLbl, VectorResources.DangerFill, Color.clear, VectorResources.Danger);
            }
        }

        private void BuildCommandsTab(Transform p)
        {
            _searchInp = VectorResources.CreateInputField("Search", p, "", "Search commands...", 9f,
                TMP_InputField.ContentType.Standard, TextAlignmentOptions.MidlineLeft);
            VectorResources.SetTopLeft(_searchInp.GetComponent<RectTransform>(), 0f, 0f, 198f, 22f);
            _searchInp.onValueChanged.AddListener(_ => RebuildCommandsList());

            string[] catNames = { "ALL", "KEY", "SYS", "ACT", "HUD", "AUTO", "MAC" };
            for (int i = 0; i < 7; i++)
            {
                string cid = _catIds[i];
                VectorResources.CreateButton("Cat_" + cid, p, catNames[i], 7.0f, () =>
                {
                    _activeCat = cid;
                    RefreshCatTabs();
                    RebuildCommandsList();
                }, out _catBgs[i], out _catLbls[i]);
                VectorResources.SetTopLeft(_catBgs[i].rectTransform, 203f + i * 42f, 0f, 40f, 22f);
            }

            var listHost = VectorResources.CreateUIObject("CmdScroll", p);
            VectorResources.SetTopLeft(listHost.GetComponent<RectTransform>(), 0f, 27f, 496f, 255f);
            PopupFrame.CreateOverlayScrollView(listHost.transform, out _cmdListContent);

            RefreshCatTabs();
        }

        private void BuildMacrosTab(Transform p)
        {
            // Left: Macro list + New button
            VectorResources.CreateButton("NewMac", p, "+ NEW MACRO", 7.8f, CreateNewMacro, out var newBg, out var newLbl);
            VectorResources.SetButtonStyle(newBg, newLbl, VectorResources.OkFill, VectorResources.Ok, VectorResources.Ok);
            VectorResources.SetTopLeft(newBg.rectTransform, 0f, 0f, 152f, 22f);

            var mListHost = VectorResources.CreateUIObject("MacList", p);
            VectorResources.SetTopLeft(mListHost.GetComponent<RectTransform>(), 0f, 26f, 152f, 256f);
            PopupFrame.CreateOverlayScrollView(mListHost.transform, out _macroListContent);

            var vSeam = VectorResources.CreatePanel("MacVSeam", p, Color.clear, Color.clear, 0f);
            VectorResources.SetTopLeft(vSeam.rectTransform, 157f, 0f, 1f, 282f);

            // Right: Selected macro editor
            _macroEmptyLbl = VectorResources.CreateText("MacEmpty", p, "Create a macro to chain\n2–8 commands into 1 hotkey.", 8.4f, VectorResources.FgMuted, TextAlignmentOptions.Center);
            VectorResources.SetTopLeft(_macroEmptyLbl.rectTransform, 166f, 100f, 324f, 52f);

            _macroDetailGo = VectorResources.CreateUIObject("MacDetail", p);
            VectorResources.SetTopLeft(_macroDetailGo.GetComponent<RectTransform>(), 164f, 0f, 332f, 282f);

            _macroNameInp = VectorResources.CreateInputField("MacName", _macroDetailGo.transform, "", "Macro name...", 8.5f,
                TMP_InputField.ContentType.Standard, TextAlignmentOptions.MidlineLeft);
            VectorResources.SetTopLeft(_macroNameInp.GetComponent<RectTransform>(), 0f, 0f, 146f, 22f);
            _macroNameInp.onEndEdit.AddListener(val =>
            {
                var m = GetSelectedMacro();
                if (m == null) return;
                string clean = (val ?? string.Empty).Trim();
                m.Name = clean.Length > 0 ? clean : "MACRO";
                var bind = EnsureBinding(m.Id);
                bind.CustomLabel = m.Name.Length > 10 ? m.Name.Substring(0, 10).ToUpperInvariant() : m.Name.ToUpperInvariant();
                _cfg.SaveAll();
                RebuildCatalog();
            });

            VectorResources.CreateButton("MacCol", _macroDetailGo.transform, "CYAN", 7.2f, () =>
            {
                var m = GetSelectedMacro();
                if (m == null) return;
                m.ColorTag = (m.ColorTag + 1) % ColorTagNames.Length;
                var bind = EnsureBinding(m.Id);
                bind.ColorTag = m.ColorTag;
                _cfg.SaveAll();
                RefreshMacroEditor();
            }, out _macroColorBg, out _macroColorLbl);
            VectorResources.SetTopLeft(_macroColorBg.rectTransform, 150f, 0f, 46f, 22f);

            VectorResources.CreateButton("MacKey", _macroDetailGo.transform, "BIND", 7.2f, () =>
            {
                var m = GetSelectedMacro();
                if (m == null) return;
                StartRebind(m.Id);
                RefreshMacroEditor();
            }, out _macroKeyBg, out _macroKeyLbl);
            VectorResources.SetTopLeft(_macroKeyBg.rectTransform, 200f, 0f, 86f, 22f);

            VectorResources.CreateButton("MacRun", _macroDetailGo.transform, "TEST", 7.2f, () =>
            {
                ExecuteMacro(GetSelectedMacro());
            }, out var runBg, out var runLbl);
            VectorResources.SetButtonStyle(runBg, runLbl, VectorResources.OkFill, VectorResources.Ok, VectorResources.Ok);
            VectorResources.SetTopLeft(runBg.rectTransform, 290f, 0f, 42f, 22f);

            var stHdr = VectorResources.CreateText("StHdr", _macroDetailGo.transform, "SEQUENCE STEPS (MAX 8)", 7.2f, VectorResources.FgMuted, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(stHdr.rectTransform, 0f, 26f, 200f, 13f);

            var stHost = VectorResources.CreateUIObject("MacSteps", _macroDetailGo.transform);
            VectorResources.SetTopLeft(stHost.GetComponent<RectTransform>(), 0f, 41f, 332f, 102f);
            PopupFrame.CreateOverlayScrollView(stHost.transform, out _macroStepsContent);

            var addHdr = VectorResources.CreateText("AddHdr", _macroDetailGo.transform, "ADD COMMAND STEP", 7.2f, VectorResources.Accent, TextAlignmentOptions.Left, FontStyles.Bold);
            VectorResources.SetTopLeft(addHdr.rectTransform, 0f, 148f, 130f, 14f);

            _macroStepSearchInp = VectorResources.CreateInputField("StepSearch", _macroDetailGo.transform, "", "Filter step...", 8f,
                TMP_InputField.ContentType.Standard, TextAlignmentOptions.MidlineLeft);
            VectorResources.SetTopLeft(_macroStepSearchInp.GetComponent<RectTransform>(), 144f, 145f, 188f, 18f);
            _macroStepSearchInp.onValueChanged.AddListener(_ => RebuildMacroStepPicker());

            var pickHost = VectorResources.CreateUIObject("MacPick", _macroDetailGo.transform);
            VectorResources.SetTopLeft(pickHost.GetComponent<RectTransform>(), 0f, 166f, 332f, 116f);
            PopupFrame.CreateOverlayScrollView(pickHost.transform, out _macroPickContent);
        }

        private void SwitchMainTab(int tab)
        {
            _activeMainTab = Mathf.Clamp(tab, 0, 1);
            for (int i = 0; i < 2; i++)
            {
                bool on = i == _activeMainTab;
                _mainPanes[i].SetActive(on);
                VectorResources.SetSegmentedStyle(_mainTabBgs[i], _mainTabLbls[i], on, VectorResources.AccentFill, VectorResources.Accent);
            }
            RefreshActiveTab();
        }

        private void RefreshActiveTab()
        {
            if (_activeMainTab == 0) RebuildCommandsList();
            else { RebuildMacroList(); RefreshMacroEditor(); }
        }

        private void RefreshCatTabs()
        {
            for (int i = 0; i < 7; i++)
            {
                bool on = _catIds[i] == _activeCat;
                VectorResources.SetSegmentedStyle(_catBgs[i], _catLbls[i], on, VectorResources.AccentFill, VectorResources.Accent);
            }
        }

        private void RebuildCommandsList()
        {
            ClearChildren(_cmdListContent);
            string q = (_searchInp.text ?? string.Empty).Trim();

            for (int i = 0; i < _commands.Count; i++)
            {
                PaletteCommand cmd = _commands[i];
                _cfg.Shortcuts.TryGetValue(cmd.Id, out ShortcutBinding bind);
                bool hasKey = bind != null && bind.Key != KeyCode.None;

                if (_activeCat == "key") { if (!hasKey) continue; }
                else if (_activeCat != "all" && cmd.Category != _activeCat) continue;

                if (q.Length > 0 && cmd.Label.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0
                                 && cmd.Id.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0
                                 && (bind == null || bind.CustomLabel.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0))
                    continue;

                bool isActive = cmd.IsActive != null && cmd.IsActive();
                bool isRebinding = _rebindingCmdId == cmd.Id;
                bool keyMuted = hasKey && !bind.Enabled;

                var row = VectorResources.CreatePanel("Cmd_" + cmd.Id, _cmdListContent,
                    isActive ? new Color(0.133f, 0.773f, 0.369f, 0.10f) : VectorResources.Surface1,
                    isRebinding ? VectorResources.Accent : Color.clear, 1f, true);
                var le = row.gameObject.AddComponent<LayoutElement>();
                le.preferredHeight = 23f;

                // Category badge
                var catBg = VectorResources.CreatePanel("CB", row.transform, VectorResources.WellBg, Color.clear, 0f);
                VectorResources.SetTopLeft(catBg.rectTransform, 6f, 4f, 36f, 15f);
                var catLbl = VectorResources.CreateText("CL", catBg.transform, cmd.Category.ToUpperInvariant(), 6.5f, CategoryColor(cmd.Category), TextAlignmentOptions.Center, FontStyles.Bold);
                VectorResources.Stretch(catLbl.rectTransform);

                // Command Execute trigger
                VectorResources.CreateButton("Run", row.transform, "", 8.2f, () =>
                {
                    cmd.Execute?.Invoke();
                    if (cmd.Category == "act" || cmd.Category == "mac") _popup.Hide();
                    else RebuildCommandsList();
                }, out var runBg, out _);
                VectorResources.SetButtonStyle(runBg, null, Color.clear, Color.clear, Color.clear);
                VectorResources.SetTopLeft(runBg.rectTransform, 46f, 0f, 318f, 23f);

                var lbl = VectorResources.CreateText("Name", runBg.transform, cmd.Label, 8.2f,
                    isActive ? VectorResources.Ok : VectorResources.Fg, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
                VectorResources.Stretch(lbl.rectTransform, 4f, 0f, 4f, 0f);

                // Mute hotkey toggle (only when bound)
                if (hasKey)
                {
                    VectorResources.CreateButton("Mute", row.transform, keyMuted ? "OFF" : "ON", 6.4f, () =>
                    {
                        bind.Enabled = !bind.Enabled;
                        _cfg.SaveAll();
                        RebuildCommandsList();
                    }, out var mBg, out var mLbl);
                    VectorResources.SetButtonStyle(mBg, mLbl,
                        keyMuted ? VectorResources.WellBg : VectorResources.OkFill,
                        Color.clear,
                        keyMuted ? VectorResources.FgDim : VectorResources.Ok);
                    VectorResources.SetTopLeft(mBg.rectTransform, 368f, 3f, 24f, 17f);
                }

                // Rebind Key Button
                string keyTxt = isRebinding ? "PRESS KEY" : (hasKey ? bind.FormatLabel() : "BIND");
                VectorResources.CreateButton("Key", row.transform, keyTxt, 7.2f, () =>
                {
                    if (isRebinding) CancelRebind();
                    else StartRebind(cmd.Id);
                    RebuildCommandsList();
                }, out var kBg, out var kLbl);
                VectorResources.SetButtonStyle(kBg, kLbl,
                    isRebinding ? VectorResources.AccentFill : VectorResources.WellBg,
                    Color.clear,
                    isRebinding ? VectorResources.Accent : (keyMuted ? VectorResources.FgDim : (hasKey ? VectorResources.Fg2 : VectorResources.FgDim)));
                VectorResources.SetTopLeft(kBg.rectTransform, 395f, 3f, 92f, 17f);
            }
        }

        private void CreateNewMacro()
        {
            string id = "mac." + Guid.NewGuid().ToString("N").Substring(0, 6);
            int num = _cfg.Macros.Count + 1;
            var m = new ShortcutMacro { Id = id, Name = "MACRO " + num, ColorTag = 1 };
            _cfg.Macros.Add(m);
            var bind = EnsureBinding(id);
            bind.Pinned = true;
            bind.CustomLabel = "MAC" + num;
            bind.ColorTag = 1;
            bind.Order = 500 + num;
            _selectedMacroId = id;
            _cfg.SaveAll();
            RebuildCatalog();
            RebuildMacroList();
            RefreshMacroEditor();
        }

        private ShortcutMacro GetSelectedMacro()
        {
            if (string.IsNullOrEmpty(_selectedMacroId)) return null;
            for (int i = 0; i < _cfg.Macros.Count; i++)
                if (_cfg.Macros[i].Id == _selectedMacroId) return _cfg.Macros[i];
            return null;
        }

        private void RebuildMacroList()
        {
            ClearChildren(_macroListContent);
            if (_cfg.Macros.Count > 0 && GetSelectedMacro() == null)
                _selectedMacroId = _cfg.Macros[0].Id;

            for (int i = 0; i < _cfg.Macros.Count; i++)
            {
                ShortcutMacro m = _cfg.Macros[i];
                bool sel = m.Id == _selectedMacroId;

                var row = VectorResources.CreatePanel("MR_" + m.Id, _macroListContent,
                    sel ? VectorResources.AccentFill : VectorResources.Surface1,
                    Color.clear, 0f, true);
                var le = row.gameObject.AddComponent<LayoutElement>();
                le.preferredHeight = 23f;

                VectorResources.CreateButton("Sel", row.transform, "", 8f, () =>
                {
                    _selectedMacroId = m.Id;
                    RebuildMacroList();
                    RefreshMacroEditor();
                }, out var sBg, out _);
                VectorResources.SetButtonStyle(sBg, null, Color.clear, Color.clear, Color.clear);
                VectorResources.SetTopLeft(sBg.rectTransform, 0f, 0f, 126f, 23f);

                var nLbl = VectorResources.CreateText("N", sBg.transform, m.Name + " (" + m.Steps.Count + ")", 7.8f,
                    sel ? VectorResources.Accent : VectorResources.Fg, TextAlignmentOptions.MidlineLeft, FontStyles.Bold, true);
                VectorResources.Stretch(nLbl.rectTransform, 6f, 0f, 2f, 0f);

                VectorResources.CreateButton("Del", row.transform, "×", 8.8f, () =>
                {
                    _cfg.Macros.Remove(m);
                    _cfg.Shortcuts.Remove(m.Id);
                    if (_selectedMacroId == m.Id) _selectedMacroId = _cfg.Macros.Count > 0 ? _cfg.Macros[0].Id : null;
                    _cfg.SaveAll();
                    RebuildCatalog();
                }, out var dBg, out var dLbl);
                VectorResources.SetButtonStyle(dBg, dLbl, Color.clear, Color.clear, VectorResources.FgMuted);
                VectorResources.SetTopLeft(dBg.rectTransform, 128f, 2f, 18f, 19f);
            }
        }

        private void RefreshMacroEditor()
        {
            var m = GetSelectedMacro();
            bool has = m != null;
            _macroDetailGo.SetActive(has);
            _macroEmptyLbl.gameObject.SetActive(!has);
            if (!has) return;

            var bind = EnsureBinding(m.Id);
            VectorResources.SetInputTextQuiet(_macroNameInp, m.Name);

            Color c = GetAccentColor(m.ColorTag, false);
            Color cf = GetAccentFill(m.ColorTag, false);
            _macroColorLbl.text = ColorTagNames[Mathf.Clamp(m.ColorTag, 0, 4)];
            VectorResources.SetButtonStyle(_macroColorBg, _macroColorLbl, cf, Color.clear, c);

            bool isReb = _rebindingCmdId == m.Id;
            _macroKeyLbl.text = isReb ? "PRESS..." : (bind.Key != KeyCode.None ? bind.FormatLabel() : "BIND");
            VectorResources.SetButtonStyle(_macroKeyBg, _macroKeyLbl,
                isReb ? VectorResources.AccentFill : VectorResources.WellBg,
                Color.clear,
                isReb ? VectorResources.Accent : VectorResources.Fg2);

            // Rebuild Steps list
            ClearChildren(_macroStepsContent);
            for (int i = 0; i < m.Steps.Count; i++)
            {
                int idx = i;
                string stepId = m.Steps[i];
                string stepName = FindCommandLabel(stepId);

                var row = VectorResources.CreatePanel("MS_" + i, _macroStepsContent, VectorResources.WellBg, Color.clear, 0f, false);
                var le = row.gameObject.AddComponent<LayoutElement>();
                le.preferredHeight = 20f;

                var numLbl = VectorResources.CreateText("N", row.transform, (i + 1) + ".", 7.4f, VectorResources.Accent, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
                VectorResources.SetTopLeft(numLbl.rectTransform, 5f, 0f, 18f, 20f);

                var tLbl = VectorResources.CreateText("T", row.transform, stepName, 7.6f, VectorResources.Fg, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, true);
                VectorResources.SetTopLeft(tLbl.rectTransform, 23f, 0f, 240f, 20f);

                VectorResources.CreateButton("U", row.transform, "^", 7.4f, () =>
                {
                    if (idx <= 0) return;
                    string tmp = m.Steps[idx]; m.Steps[idx] = m.Steps[idx - 1]; m.Steps[idx - 1] = tmp;
                    _cfg.SaveAll();
                    RefreshMacroEditor();
                }, out var uBg, out _);
                VectorResources.SetTopLeft(uBg.rectTransform, 268f, 2f, 17f, 16f);

                VectorResources.CreateButton("D", row.transform, "v", 7.0f, () =>
                {
                    if (idx >= m.Steps.Count - 1) return;
                    string tmp = m.Steps[idx]; m.Steps[idx] = m.Steps[idx + 1]; m.Steps[idx + 1] = tmp;
                    _cfg.SaveAll();
                    RefreshMacroEditor();
                }, out var dBg, out _);
                VectorResources.SetTopLeft(dBg.rectTransform, 287f, 2f, 17f, 16f);

                VectorResources.CreateButton("X", row.transform, "×", 8.4f, () =>
                {
                    m.Steps.RemoveAt(idx);
                    _cfg.SaveAll();
                    RebuildMacroList();
                    RefreshMacroEditor();
                }, out var xBg, out var xLbl);
                VectorResources.SetButtonStyle(xBg, xLbl, Color.clear, Color.clear, VectorResources.FgMuted);
                VectorResources.SetTopLeft(xBg.rectTransform, 306f, 2f, 18f, 16f);
            }

            RebuildMacroStepPicker();
        }

        private void RebuildMacroStepPicker()
        {
            ClearChildren(_macroPickContent);
            var m = GetSelectedMacro();
            if (m == null) return;

            string q = (_macroStepSearchInp.text ?? string.Empty).Trim();
            for (int i = 0; i < _commands.Count; i++)
            {
                PaletteCommand cmd = _commands[i];
                if (cmd.Category == "mac") continue; // no nested macros
                if (q.Length > 0 && cmd.Label.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 && cmd.Id.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                var btn = VectorResources.CreateButton("Pk_" + cmd.Id, _macroPickContent, "+  " + cmd.Label, 7.6f, () =>
                {
                    if (m.Steps.Count >= 8)
                    {
                        _footerHint.text = "Max 8 steps per macro";
                        _footerHint.color = VectorResources.Amber;
                        return;
                    }
                    m.Steps.Add(cmd.Id);
                    _cfg.SaveAll();
                    RebuildMacroList();
                    RefreshMacroEditor();
                }, out var bg, out var lbl);
                lbl.alignment = TextAlignmentOptions.MidlineLeft;
                VectorResources.Stretch(lbl.rectTransform, 6f, 0f, 6f, 0f);
                var le = btn.gameObject.AddComponent<LayoutElement>();
                le.preferredHeight = 19f;
                VectorResources.SetButtonStyle(bg, lbl, VectorResources.Surface1, VectorResources.LineSoft, VectorResources.Fg2);
            }
        }

        private ShortcutBinding EnsureBinding(string cmdId)
        {
            if (!_cfg.Shortcuts.TryGetValue(cmdId, out ShortcutBinding b))
            {
                b = new ShortcutBinding { CommandId = cmdId, Order = 900 + _cfg.Shortcuts.Count };
                _cfg.Shortcuts[cmdId] = b;
            }
            return b;
        }

        private void StartRebind(string cmdId)
        {
            _rebindingCmdId = cmdId;
            _footerHint.text = "PRESS ANY KEY COMBO · ESC cancel · BACKSPACE clear";
            _footerHint.color = VectorResources.Accent;
        }

        private void CancelRebind()
        {
            _rebindingCmdId = null;
            _footerHint.text = "Click any command to run · Click hotkey pill to rebind";
            _footerHint.color = VectorResources.FgMuted;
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

            // Escape closes open Shortcut Studio
            if (_popup.IsOpen && Input.GetKeyDown(KeyCode.Escape))
            {
                _popup.Hide();
                return;
            }

            foreach (var kv in _cfg.Shortcuts)
            {
                ShortcutBinding b = kv.Value;
                if (b == null || !b.Enabled || b.Key == KeyCode.None) continue;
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
                CancelRebind();
                RefreshActiveTab();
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
                _footerHint.text = "Shortcut cleared";
                _footerHint.color = VectorResources.FgMuted;
                RefreshActiveTab();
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
                    // Conflict detection & automatic clean reassignment
                    string conflictOwner = null;
                    foreach (var kv in _cfg.Shortcuts)
                    {
                        var other = kv.Value;
                        if (other == null || other.CommandId == _rebindingCmdId || other.Key != kc) continue;
                        if (other.Ctrl == ctrl && other.Alt == alt && other.Shift == shift)
                        {
                            conflictOwner = FindCommandLabel(other.CommandId);
                            other.Key = KeyCode.None;
                            other.Ctrl = other.Alt = other.Shift = false;
                        }
                    }

                    var b = EnsureBinding(_rebindingCmdId);
                    b.Ctrl = ctrl; b.Alt = alt; b.Shift = shift; b.Key = kc; b.Enabled = true;
                    _cfg.SaveAll();
                    _rebindingCmdId = null;

                    string kspWarn = GetKspFlightControlWarning(ctrl, alt, shift, kc);
                    if (kspWarn != null)
                    {
                        _footerHint.text = "Bound " + b.FormatLabel() + " · WARN: " + kspWarn;
                        _footerHint.color = VectorResources.Amber;
                    }
                    else if (conflictOwner != null)
                    {
                        _footerHint.text = "CONFLICT RESOLVED · Reassigned from " + conflictOwner;
                        _footerHint.color = VectorResources.Amber;
                    }
                    else
                    {
                        _footerHint.text = "Bound " + b.FormatLabel();
                        _footerHint.color = VectorResources.Ok;
                    }

                    RefreshActiveTab();
                    return;
                }
            }
        }

        private static string GetKspFlightControlWarning(bool ctrl, bool alt, bool shift, KeyCode kc)
        {
            if (ctrl || shift) return "Ctrl/Shift controls KSP throttle!";
            if (kc == KeyCode.Space) return "Space triggers KSP staging!";
            if (alt && (kc == KeyCode.W || kc == KeyCode.A || kc == KeyCode.S || kc == KeyCode.D || kc == KeyCode.Q || kc == KeyCode.E || kc == KeyCode.X))
                return "Alt+WASDQE/X adjusts KSP trim!";
            if (alt && kc == KeyCode.L) return "Alt+L toggles KSP staging lock!";
            return null;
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

        private string FindCommandLabel(string cmdId)
        {
            for (int i = 0; i < _commands.Count; i++)
                if (string.Equals(_commands[i].Id, cmdId, StringComparison.OrdinalIgnoreCase))
                    return _commands[i].Label;
            return cmdId;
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

        private static Color CategoryColor(string cat)
        {
            switch (cat)
            {
                case "sys": return VectorResources.Ok;
                case "act": return VectorResources.Amber;
                case "hud": return VectorResources.Accent;
                case "mac": return VectorResources.Normal;
                default:    return VectorResources.Fg2;
            }
        }

        private static Color GetAccentColor(int colorTag, bool active)
        {
            switch (colorTag)
            {
                case 1: return VectorResources.Accent;
                case 2: return VectorResources.Ok;
                case 3: return VectorResources.Amber;
                case 4: return VectorResources.Danger;
                default: return active ? VectorResources.Accent : VectorResources.Fg2;
            }
        }

        private static Color GetAccentFill(int colorTag, bool active)
        {
            if (!active && colorTag == 0) return VectorResources.Surface1;
            switch (colorTag)
            {
                case 1: return active ? VectorResources.AccentFill : new Color(0.220f, 0.741f, 0.973f, 0.08f);
                case 2: return active ? VectorResources.OkFill : new Color(0.133f, 0.773f, 0.369f, 0.08f);
                case 3: return active ? VectorResources.AmberFill : new Color(0.961f, 0.620f, 0.043f, 0.08f);
                case 4: return active ? VectorResources.DangerFill : new Color(0.937f, 0.267f, 0.267f, 0.10f);
                default: return VectorResources.AccentFill;
            }
        }

        private static void ClearChildren(Transform t)
        {
            for (int i = t.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(t.GetChild(i).gameObject);
        }
    }
}
