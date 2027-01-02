using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace VectorHUD.Rendering
{
    /// <summary>
    /// Shared color palette (DESIGN_GUIDE.md Borderless Stepped Matte Tactical Aerospace),
    /// cached KSP TMP SDF font, procedural AA sprite, and clean uGUI builder helpers.
    /// </summary>
    public static class VectorResources
    {
        // Borderless Stepped Matte Tactical Aerospace Palette (tonal hierarchy replaces chrome borders)
        public static readonly Color PanelBg     = new Color(0.039f, 0.047f, 0.063f, 0.94f); // #0A0C10 @ 94%
        public static readonly Color PopupBg     = new Color(0.055f, 0.071f, 0.094f, 0.98f); // #0E1218 @ 98% (floating lift)
        public static readonly Color WingBg      = new Color(0.027f, 0.035f, 0.051f, 0.96f); // #07090D @ 96% (stepped wing)
        public static readonly Color Surface1    = new Color(0.075f, 0.094f, 0.133f, 1.00f); // #131822 (interactive surface)
        public static readonly Color Surface2    = new Color(0.110f, 0.141f, 0.196f, 1.00f); // #1C2432 (hover / elevated)
        public static readonly Color WellBg      = new Color(0.020f, 0.027f, 0.039f, 1.00f); // #05070A (recessed well / input)

        public static readonly Color Line        = new Color(1.00f, 1.00f, 1.00f, 0.13f);
        public static readonly Color LineSoft    = new Color(1.00f, 1.00f, 1.00f, 0.06f);
        public static readonly Color LineStrong  = new Color(1.00f, 1.00f, 1.00f, 0.25f);

        public static readonly Color Fg          = new Color(0.957f, 0.969f, 0.980f, 1.00f); // #F4F7FA
        public static readonly Color Fg2         = new Color(0.722f, 0.761f, 0.816f, 1.00f); // #B8C2D0
        public static readonly Color FgMuted     = new Color(0.435f, 0.482f, 0.549f, 1.00f); // #6F7B8C
        public static readonly Color FgDim       = new Color(0.275f, 0.314f, 0.373f, 1.00f); // #46505F

        public static readonly Color Accent      = new Color(0.220f, 0.741f, 0.973f, 1.00f); // #38BDF8
        public static readonly Color AccentFill  = new Color(0.220f, 0.741f, 0.973f, 0.19f);
        public static readonly Color Amber       = new Color(0.961f, 0.620f, 0.043f, 1.00f); // #F59E0B
        public static readonly Color AmberFill   = new Color(0.961f, 0.620f, 0.043f, 0.19f);
        public static readonly Color Ok          = new Color(0.133f, 0.773f, 0.369f, 1.00f); // #22C55E
        public static readonly Color OkFill      = new Color(0.133f, 0.773f, 0.369f, 0.19f);
        public static readonly Color Danger      = new Color(0.937f, 0.267f, 0.267f, 1.00f); // #EF4444
        public static readonly Color DangerFill  = new Color(0.937f, 0.267f, 0.267f, 0.20f);
        public static readonly Color Normal      = new Color(0.659f, 0.333f, 0.969f, 1.00f); // #A855F7
        public static readonly Color Radial      = new Color(0.024f, 0.714f, 0.831f, 1.00f); // #06B6D4
        public static readonly Color TargetPink  = new Color(0.925f, 0.282f, 0.600f, 1.00f); // #EC4899

        public static readonly Color EditTint    = new Color(0.220f, 0.741f, 0.973f, 0.07f);

        // Unified 4-Corner Flight Deck spatial tokens (DESIGN_GUIDE.md)
        public const float CornerMargin    = 12f;
        public const float StackGap        = 6f;
        public const float PanelPad        = 8f;
        public const float TopLeftW        = 280f;
        public const float TopRightW       = 148f; // Exact column symmetry with Bottom-Right MANEUVER & ΔV (148 px)
        public const float TopRightDrawerW = 248f; // Left-expand drawer width for FLIGHT DATA
        public const float ExpandBtnSz     = 18f;

        // Calibrated global TMPro typographic scale (KSP's TMPFont renders ~24% smaller than CSS px)
        public const float FontScale = 1.24f;

        private static TMP_FontAsset _font;
        private static Texture2D _whiteTex;
        private static Sprite _whiteSprite;
        private static readonly TMP_InputField.OnChangeEvent DummyOnChange = new TMP_InputField.OnChangeEvent();
        private static readonly System.Reflection.FieldInfo FAlignConverted =
            typeof(TMP_Text).GetField("m_isAlignmentEnumConverted",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        public static void SetInputTextQuiet(TMP_InputField inp, string value)
        {
            if (inp == null || inp.text == value) return;
            var prev = inp.onValueChanged;
            inp.onValueChanged = DummyOnChange;
            inp.text = value;
            inp.onValueChanged = prev;
        }

        public static TMP_FontAsset Font
        {
            get
            {
                if (_font == null)
                {
                    _font = UISkinManager.TMPFont;
                    if (_font == null)
                        _font = Resources.Load<TMP_FontAsset>("Fonts & Materials/LiberationSans SDF");
                }
                return _font;
            }
        }

        public static Sprite WhiteSprite
        {
            get
            {
                if (_whiteSprite == null)
                {
                    _whiteTex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    _whiteTex.SetPixels(new[] { Color.white, Color.white, Color.white, Color.white });
                    _whiteTex.Apply(false, true);
                    _whiteSprite = Sprite.Create(_whiteTex, new Rect(0, 0, 2, 2), new Vector2(0.5f, 0.5f));
                }
                return _whiteSprite;
            }
        }

        public static GameObject CreateUIObject(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = 5; // UI
            go.transform.SetParent(parent, false);
            return go;
        }

        public static VectorRectGraphic CreatePanel(
            string name, Transform parent, Color fill, Color border, float borderWidth = 1f, bool raycast = false)
        {
            var go = CreateUIObject(name, parent);
            var g = go.AddComponent<VectorRectGraphic>();
            g.FillColor = fill;
            g.BorderColor = border;
            g.BorderThickness = borderWidth;
            g.raycastTarget = raycast;
            return g;
        }

        public static TextMeshProUGUI CreateText(
            string name, Transform parent, string text, float size, Color color,
            TextAlignmentOptions align = TextAlignmentOptions.Left, FontStyles style = FontStyles.Normal,
            bool useEllipsis = false)
        {
            var go = CreateUIObject(name, parent);
            var tmp = go.AddComponent<TextMeshProUGUI>();
            // CRITICAL KSP 1.12 TMPro fix: when created under an inactive parent (Wing or Popup),
            // Awake() is deferred until SetActive(true) and converts m_textAlignment via old enum
            // table, clobbering Center/Right/Midline into TopLeft unless marked already converted!
            FAlignConverted?.SetValue(tmp, true);
            if (Font != null) tmp.font = Font;
            tmp.text = text;
            tmp.fontSize = size * FontScale;
            tmp.color = color;
            tmp.alignment = align;
            tmp.fontStyle = style;
            tmp.enableWordWrapping = false;
            tmp.overflowMode = useEllipsis ? TextOverflowModes.Ellipsis : TextOverflowModes.Overflow;
            tmp.margin = Vector4.zero;
            tmp.raycastTarget = false;
            return tmp;
        }

        public static Button CreateButton(
            string name, Transform parent, string label, float fontSize,
            Action onClick, out VectorRectGraphic bg, out TextMeshProUGUI lbl)
        {
            var go = CreateUIObject(name, parent);
            bg = go.AddComponent<VectorRectGraphic>();
            bg.FillColor = Surface1;
            bg.BorderColor = Color.clear;
            bg.BorderThickness = 1f;
            bg.HoverHighlight = true;
            bg.raycastTarget = true;

            var btn = go.AddComponent<Button>();
            btn.transition = Selectable.Transition.None;
            if (onClick != null) btn.onClick.AddListener(() => onClick());

            var hover = go.AddComponent<VectorHoverRelay>();
            hover.Graphic = bg;

            lbl = CreateText("Label", go.transform, label, fontSize, Fg2, TextAlignmentOptions.Center, FontStyles.Bold);
            Stretch(lbl.rectTransform, 1f, 0f, 1f, 0f);
            return btn;
        }

        /// <summary>
        /// Pure-vector AA icon button (zero child TextMeshProUGUI / zero extra CanvasRenderer -> batches cleanly!).
        /// </summary>
        public static Button CreateIconButton(
            string name, Transform parent, VectorGlyphType glyph, Action onClick, out VectorRectGraphic bg)
        {
            var go = CreateUIObject(name, parent);
            bg = go.AddComponent<VectorRectGraphic>();
            bg.FillColor = Surface1;
            bg.BorderColor = Color.clear;
            bg.BorderThickness = 1f;
            bg.HoverHighlight = true;
            bg.Glyph = glyph;
            bg.GlyphColor = Fg2;
            bg.raycastTarget = true;

            var btn = go.AddComponent<Button>();
            btn.transition = Selectable.Transition.None;
            if (onClick != null) btn.onClick.AddListener(() => onClick());

            var hover = go.AddComponent<VectorHoverRelay>();
            hover.Graphic = bg;
            return btn;
        }

        /// <summary>
        /// Clean direct-keyboard numeric/text TMP_InputField (no spin arrows — DESIGN_GUIDE.md rule).
        /// Borderless recessed well at rest; crisp 1 px bottom cyan underline only while focused.
        /// </summary>
        public static TMP_InputField CreateInputField(
            string name, Transform parent, string initialText, string placeholder,
            float fontSize, TMP_InputField.ContentType contentType = TMP_InputField.ContentType.Standard,
            TextAlignmentOptions align = TextAlignmentOptions.Right)
        {
            var go = CreateUIObject(name, parent);
            var bg = go.AddComponent<VectorRectGraphic>();
            bg.FillColor = WellBg;
            bg.BorderColor = Color.clear;
            bg.BorderThickness = 1f;
            bg.BorderTop = false;
            bg.BorderLeft = false;
            bg.BorderRight = false;
            bg.BorderBottom = true;
            bg.raycastTarget = true;

            var viewport = CreateUIObject("Viewport", go.transform);
            Stretch(viewport.GetComponent<RectTransform>(), 4f, 0f, 4f, 0f);
            viewport.AddComponent<RectMask2D>();

            var ph = CreateText("Placeholder", viewport.transform, placeholder, fontSize, FgDim, align);
            Stretch(ph.rectTransform);

            var txt = CreateText("Text", viewport.transform, initialText, fontSize, Fg, align, FontStyles.Bold);
            Stretch(txt.rectTransform);

            var inp = go.AddComponent<TMP_InputField>();
            inp.textViewport = viewport.GetComponent<RectTransform>();
            inp.textComponent = txt;
            inp.placeholder = ph;
            inp.contentType = contentType;
            inp.text = initialText;
            inp.caretColor = Accent;
            inp.selectionColor = new Color(Accent.r, Accent.g, Accent.b, 0.30f);
            inp.caretWidth = 1;

            var focus = go.AddComponent<VectorInputFocus>();
            focus.Bg = bg;
            return inp;
        }

        public static void SetButtonStyle(
            VectorRectGraphic bg, TextMeshProUGUI lbl, Color fill, Color border, Color text, bool keepBorder = false)
        {
            Color effBorder = keepBorder ? border : Color.clear;
            if (bg != null)
            {
                if (bg.FillColor != fill || bg.BorderColor != effBorder)
                {
                    bg.FillColor = fill;
                    bg.BorderColor = effBorder;
                    bg.SetVerticesDirty();
                }
            }
            if (lbl != null && lbl.color != text)
                lbl.color = text;
        }

        public static void SetIconButtonStyle(
            VectorRectGraphic bg, TextMeshProUGUI lbl, Color fill, Color border, Color content, bool keepBorder = false)
        {
            Color effBorder = keepBorder ? border : Color.clear;
            if (bg != null)
            {
                if (bg.FillColor != fill || bg.BorderColor != effBorder || bg.GlyphColor != content)
                {
                    bg.FillColor = fill;
                    bg.BorderColor = effBorder;
                    bg.GlyphColor = content;
                    bg.SetVerticesDirty();
                }
            }
            if (lbl != null && lbl.color != content)
                lbl.color = content;
        }

        /// <summary>
        /// Unified Borderless Stepped Matte segmented toggle style (replaces jarring solid-white active blocks).
        /// Inactive sits recessed in WellBg; active lifts cleanly to Surface2 (or semantic tint when provided).
        /// </summary>
        public static void SetSegmentedStyle(
            VectorRectGraphic bg, TextMeshProUGUI lbl, bool active, Color? activeFill = null, Color? activeText = null)
        {
            Color fill = active ? (activeFill ?? Surface2) : WellBg;
            Color txt = active ? (activeText ?? Fg) : FgMuted;
            SetButtonStyle(bg, lbl, fill, Color.clear, txt);
        }

        /// <summary>
        /// Standard 18x18 pure-vector corner expand chevron toggle used across all 4 corners.
        /// Ghost at rest, AccentFill + flipped chevron when expanded.
        /// </summary>
        public static Button CreateExpandButton(
            string name, Transform parent, VectorGlyphType closedGlyph, Action onClick, out VectorRectGraphic bg)
        {
            var btn = CreateIconButton(name, parent, closedGlyph, onClick, out bg);
            bg.FillColor = Color.clear;
            bg.GlyphColor = FgMuted;
            bg.SetVerticesDirty();
            return btn;
        }

        public static void SetExpandStyle(
            VectorRectGraphic bg, bool open, VectorGlyphType closedGlyph, VectorGlyphType openGlyph)
        {
            if (bg == null) return;
            VectorGlyphType targetGlyph = open ? openGlyph : closedGlyph;
            Color targetFill = open ? AccentFill : Color.clear;
            Color targetCol = open ? Accent : FgMuted;
            if (bg.Glyph != targetGlyph || bg.FillColor != targetFill || bg.GlyphColor != targetCol)
            {
                bg.Glyph = targetGlyph;
                bg.FillColor = targetFill;
                bg.BorderColor = Color.clear;
                bg.GlyphColor = targetCol;
                bg.SetVerticesDirty();
            }
        }

        public static void Stretch(RectTransform rt, float left = 0f, float top = 0f, float right = 0f, float bottom = 0f)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }

        public static void SetTopLeft(RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
        }

        public static void AttachHoverHighlight(VectorRectGraphic graphic)
        {
            if (graphic == null) return;
            graphic.HoverHighlight = true;
            var relay = graphic.gameObject.GetComponent<VectorHoverRelay>();
            if (relay == null) relay = graphic.gameObject.AddComponent<VectorHoverRelay>();
            relay.Graphic = graphic;
        }

        private sealed class VectorHoverRelay : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
        {
            public VectorRectGraphic Graphic;

            public void OnPointerEnter(PointerEventData eventData)
            {
                if (Graphic != null && !Graphic.IsHovered)
                {
                    Graphic.IsHovered = true;
                    Graphic.SetVerticesDirty();
                }
            }

            public void OnPointerExit(PointerEventData eventData)
            {
                if (Graphic != null && Graphic.IsHovered)
                {
                    Graphic.IsHovered = false;
                    Graphic.SetVerticesDirty();
                }
            }

            private void OnDisable()
            {
                if (Graphic != null && Graphic.IsHovered)
                {
                    Graphic.IsHovered = false;
                    Graphic.SetVerticesDirty();
                }
            }
        }

        private sealed class VectorInputFocus : MonoBehaviour, ISelectHandler, IDeselectHandler
        {
            public VectorRectGraphic Bg;

            public void OnSelect(BaseEventData eventData)
            {
                if (Bg != null && Bg.BorderColor != Accent)
                {
                    Bg.BorderColor = Accent;
                    Bg.SetVerticesDirty();
                }
            }

            public void OnDeselect(BaseEventData eventData)
            {
                if (Bg != null && Bg.BorderColor != Color.clear)
                {
                    Bg.BorderColor = Color.clear;
                    Bg.SetVerticesDirty();
                }
            }

            private void OnDisable()
            {
                if (Bg != null && Bg.BorderColor != Color.clear)
                {
                    Bg.BorderColor = Color.clear;
                    Bg.SetVerticesDirty();
                }
            }
        }
    }
}
