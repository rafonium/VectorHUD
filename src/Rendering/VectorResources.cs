using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VectorHUD.Rendering
{
    /// <summary>
    /// Shared color palette (DESIGN_GUIDE.md Stepped Matte Tactical Aerospace),
    /// cached KSP TMP SDF font, procedural AA sprite, and clean uGUI builder helpers.
    /// </summary>
    public static class VectorResources
    {
        // Stepped Matte Tactical Aerospace Palette
        public static readonly Color PanelBg     = new Color(0.039f, 0.047f, 0.063f, 0.94f); // #0A0C10 @ 94%
        public static readonly Color WingBg      = new Color(0.031f, 0.039f, 0.055f, 0.96f); // #080A0E @ 96%
        public static readonly Color Surface1    = new Color(0.067f, 0.082f, 0.110f, 1.00f); // #11151C
        public static readonly Color Surface2    = new Color(0.098f, 0.122f, 0.161f, 1.00f); // #191F29
        public static readonly Color WellBg      = new Color(0.024f, 0.031f, 0.043f, 1.00f); // #06080B

        public static readonly Color Line        = new Color(1.00f, 1.00f, 1.00f, 0.13f);
        public static readonly Color LineSoft    = new Color(1.00f, 1.00f, 1.00f, 0.06f);
        public static readonly Color LineStrong  = new Color(1.00f, 1.00f, 1.00f, 0.25f);

        public static readonly Color Fg          = new Color(0.957f, 0.969f, 0.980f, 1.00f); // #F4F7FA
        public static readonly Color Fg2         = new Color(0.722f, 0.761f, 0.816f, 1.00f); // #B8C2D0
        public static readonly Color FgMuted     = new Color(0.435f, 0.482f, 0.549f, 1.00f); // #6F7B8C
        public static readonly Color FgDim       = new Color(0.275f, 0.314f, 0.373f, 1.00f); // #46505F

        public static readonly Color Accent      = new Color(0.220f, 0.741f, 0.973f, 1.00f); // #38BDF8
        public static readonly Color AccentFill  = new Color(0.220f, 0.741f, 0.973f, 0.14f);
        public static readonly Color Amber       = new Color(0.961f, 0.620f, 0.043f, 1.00f); // #F59E0B
        public static readonly Color AmberFill   = new Color(0.961f, 0.620f, 0.043f, 0.14f);
        public static readonly Color Ok          = new Color(0.133f, 0.773f, 0.369f, 1.00f); // #22C55E
        public static readonly Color OkFill      = new Color(0.133f, 0.773f, 0.369f, 0.14f);
        public static readonly Color Danger      = new Color(0.937f, 0.267f, 0.267f, 1.00f); // #EF4444
        public static readonly Color DangerFill  = new Color(0.937f, 0.267f, 0.267f, 0.16f);
        public static readonly Color Normal      = new Color(0.659f, 0.333f, 0.969f, 1.00f); // #A855F7
        public static readonly Color Radial      = new Color(0.024f, 0.714f, 0.831f, 1.00f); // #06B6D4
        public static readonly Color TargetPink  = new Color(0.925f, 0.282f, 0.600f, 1.00f); // #EC4899

        public static readonly Color EditTint    = new Color(0.220f, 0.741f, 0.973f, 0.07f);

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
            bg.BorderColor = Line;
            bg.BorderThickness = 1f;
            bg.raycastTarget = true;

            var btn = go.AddComponent<Button>();
            btn.transition = Selectable.Transition.None;
            if (onClick != null) btn.onClick.AddListener(() => onClick());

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
            bg.BorderColor = Line;
            bg.BorderThickness = 1f;
            bg.Glyph = glyph;
            bg.GlyphColor = Fg2;
            bg.raycastTarget = true;

            var btn = go.AddComponent<Button>();
            btn.transition = Selectable.Transition.None;
            if (onClick != null) btn.onClick.AddListener(() => onClick());
            return btn;
        }

        /// <summary>
        /// Clean direct-keyboard numeric/text TMP_InputField (no spin arrows — DESIGN_GUIDE.md rule).
        /// </summary>
        public static TMP_InputField CreateInputField(
            string name, Transform parent, string initialText, string placeholder,
            float fontSize, TMP_InputField.ContentType contentType = TMP_InputField.ContentType.Standard,
            TextAlignmentOptions align = TextAlignmentOptions.Right)
        {
            var go = CreateUIObject(name, parent);
            var bg = go.AddComponent<VectorRectGraphic>();
            bg.FillColor = WellBg;
            bg.BorderColor = LineStrong;
            bg.BorderThickness = 1f;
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
            return inp;
        }

        public static void SetButtonStyle(VectorRectGraphic bg, TextMeshProUGUI lbl, Color fill, Color border, Color text)
        {
            if (bg != null)
            {
                if (bg.FillColor != fill || bg.BorderColor != border)
                {
                    bg.FillColor = fill;
                    bg.BorderColor = border;
                    bg.SetVerticesDirty();
                }
            }
            if (lbl != null && lbl.color != text)
                lbl.color = text;
        }

        public static void SetIconButtonStyle(VectorRectGraphic bg, TextMeshProUGUI lbl, Color fill, Color border, Color content)
        {
            if (bg != null)
            {
                if (bg.FillColor != fill || bg.BorderColor != border || bg.GlyphColor != content)
                {
                    bg.FillColor = fill;
                    bg.BorderColor = border;
                    bg.GlyphColor = content;
                    bg.SetVerticesDirty();
                }
            }
            if (lbl != null && lbl.color != content)
                lbl.color = content;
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
    }
}
