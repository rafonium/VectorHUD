using UnityEngine;
using UnityEngine.UI;

namespace VectorHUD.Rendering
{
    public enum VectorGlyphType
    {
        None = 0,
        Sliders = 1,       // 3 horizontal sliders with knobs (Altimetry Config)
        ManeuverNode = 2,  // Authentic 6-spoke KSP maneuver node icon
        Pause = 3,         // Two crisp vertical bars
        Play = 4,          // Crisp right-pointing triangle
        StarFilled = 5,    // Pinned star
        StarOutline = 6,   // Unpinned star
        Refresh = 7,       // Circular refresh arrows
        Gear = 8,          // Crisp vector settings gear (FMRS inline settings)
        Rocket = 9         // Crisp vector ascent arrow/chevron (ASC trigger)
    }

    /// <summary>
    /// Resolution-independent pure-vector MaskableGraphic for matte panels, 1px hairline borders,
    /// unidirectional progress bars, center-zero VSI bars, 4-bar CommNet signal, and pure-vector UI glyphs
    /// (zero reliance on missing Unicode characters in KSP's TMPFont!).
    /// Zero GC allocation inside OnPopulateMesh.
    /// </summary>
    public sealed class VectorRectGraphic : MaskableGraphic
    {
        public Color FillColor = VectorResources.PanelBg;
        public Color BorderColor = VectorResources.Line;
        public float BorderThickness = 1f;

        // Optional selective borders (e.g. seamless outline between core & open wing in Edit Mode)
        public bool BorderTop = true;
        public bool BorderBottom = true;
        public bool BorderLeft = true;
        public bool BorderRight = true;

        // Optional horizontal bar fill (0..1)
        public bool UseProgressFill = false;
        public float ProgressStart = 0f;
        public float ProgressEnd = 0f;
        public Color ProgressColor = VectorResources.Amber;

        // Optional 4-bar CommNet signal mode
        public bool UseSignalBars = false;
        public int SignalLitBars = 0;
        public Color SignalLitColor = VectorResources.Ok;
        public Color SignalDimColor = new Color(1f, 1f, 1f, 0.14f);

        // Optional diagonal corner resize grip glyph
        public bool UseResizeGlyph = false;
        public Color GlyphColor = VectorResources.Accent;

        // Optional crisp pure-vector centered icon glyph
        public VectorGlyphType Glyph = VectorGlyphType.None;

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = GetPixelAdjustedRect();
            if (r.width <= 0.1f || r.height <= 0.1f) return;

            if (UseSignalBars)
            {
                DrawSignalBars(vh, r);
                return;
            }

            if (FillColor.a > 0.001f)
                AddQuad(vh, r.xMin, r.yMin, r.xMax, r.yMax, FillColor);

            if (UseProgressFill)
            {
                float s = Mathf.Clamp01(ProgressStart);
                float e = Mathf.Clamp01(ProgressEnd);
                if (e > s + 0.001f)
                {
                    float x0 = Mathf.Lerp(r.xMin, r.xMax, s);
                    float x1 = Mathf.Lerp(r.xMin, r.xMax, e);
                    AddQuad(vh, x0, r.yMin, x1, r.yMax, ProgressColor);
                }
            }

            float t = BorderThickness;
            if (t > 0.01f && BorderColor.a > 0.001f)
            {
                if (BorderTop)    AddQuad(vh, r.xMin, r.yMax - t, r.xMax, r.yMax, BorderColor);
                if (BorderBottom) AddQuad(vh, r.xMin, r.yMin, r.xMax, r.yMin + t, BorderColor);
                if (BorderLeft)   AddQuad(vh, r.xMin, r.yMin, r.xMin + t, r.yMax, BorderColor);
                if (BorderRight)  AddQuad(vh, r.xMax - t, r.yMin, r.xMax, r.yMax, BorderColor);
            }

            if (UseResizeGlyph)
            {
                AddLine(vh, new Vector2(r.xMin + 3f, r.yMin + 3f), new Vector2(r.xMax - 3f, r.yMax - 3f), 1.3f, GlyphColor);
                AddLine(vh, new Vector2(r.xMin + 7f, r.yMin + 3f), new Vector2(r.xMax - 3f, r.yMax - 7f), 1.3f, GlyphColor);
            }

            if (Glyph != VectorGlyphType.None)
                DrawGlyph(vh, r);
        }

        private void DrawGlyph(VertexHelper vh, Rect r)
        {
            Vector2 c = r.center;
            float s = Mathf.Min(r.width, r.height) * 0.5f;

            switch (Glyph)
            {
                case VectorGlyphType.Sliders:
                {
                    float hw = Mathf.Min(r.width * 0.34f, 5.5f);
                    float dy = Mathf.Min(r.height * 0.22f, 3.4f);
                    float[] kx = { -hw * 0.35f, hw * 0.35f, -hw * 0.15f };
                    for (int i = -1; i <= 1; i++)
                    {
                        float y = c.y - i * dy;
                        AddQuad(vh, c.x - hw, y - 0.55f, c.x + hw, y + 0.55f, GlyphColor);
                        float x = c.x + kx[i + 1];
                        AddQuad(vh, x - 1.3f, y - 1.3f, x + 1.3f, y + 1.3f, GlyphColor);
                    }
                    break;
                }
                case VectorGlyphType.ManeuverNode:
                {
                    // Authentic compact 6-spoke KSP maneuver node glyph (ring + 6 radial handles)
                    float radIn = Mathf.Clamp(s * 0.36f, 2.2f, 3.4f);
                    float radOut = Mathf.Clamp(s * 0.78f, 5.0f, 6.8f);
                    DrawRing(vh, c, radIn, 1.1f, 12, GlyphColor);
                    for (int i = 0; i < 6; i++)
                    {
                        float ang = (i * 60f + 30f) * Mathf.Deg2Rad;
                        Vector2 dir = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
                        AddLine(vh, c + dir * radIn, c + dir * radOut, 1.1f, GlyphColor);
                        Vector2 tip = c + dir * radOut;
                        AddQuad(vh, tip.x - 1.0f, tip.y - 1.0f, tip.x + 1.0f, tip.y + 1.0f, GlyphColor);
                    }
                    break;
                }
                case VectorGlyphType.Pause:
                {
                    float hh = Mathf.Clamp(s * 0.48f, 3.5f, 5.0f);
                    AddQuad(vh, c.x - 3.0f, c.y - hh, c.x - 1.2f, c.y + hh, GlyphColor);
                    AddQuad(vh, c.x + 1.2f, c.y - hh, c.x + 3.0f, c.y + hh, GlyphColor);
                    break;
                }
                case VectorGlyphType.Play:
                {
                    float hh = Mathf.Clamp(s * 0.50f, 3.5f, 5.0f);
                    AddTriangle(vh,
                        new Vector2(c.x - 2.6f, c.y - hh),
                        new Vector2(c.x - 2.6f, c.y + hh),
                        new Vector2(c.x + 3.6f, c.y),
                        GlyphColor);
                    break;
                }
                case VectorGlyphType.StarFilled:
                case VectorGlyphType.StarOutline:
                {
                    float outer = Mathf.Clamp(s * 0.62f, 4.0f, 5.5f);
                    float inner = outer * 0.46f;
                    bool filled = Glyph == VectorGlyphType.StarFilled;
                    for (int i = 0; i < 5; i++)
                    {
                        float a0 = (90f + i * 72f) * Mathf.Deg2Rad;
                        float a1 = (90f + i * 72f + 36f) * Mathf.Deg2Rad;
                        float a2 = (90f + (i + 1) * 72f) * Mathf.Deg2Rad;
                        Vector2 p0 = c + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * outer;
                        Vector2 p1 = c + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * inner;
                        Vector2 p2 = c + new Vector2(Mathf.Cos(a2), Mathf.Sin(a2)) * outer;
                        if (filled)
                        {
                            AddTriangle(vh, c, p0, p1, GlyphColor);
                            AddTriangle(vh, c, p1, p2, GlyphColor);
                        }
                        else
                        {
                            AddLine(vh, p0, p1, 1.0f, GlyphColor);
                            AddLine(vh, p1, p2, 1.0f, GlyphColor);
                        }
                    }
                    break;
                }
                case VectorGlyphType.Refresh:
                {
                    float rad = Mathf.Clamp(s * 0.54f, 3.8f, 5.2f);
                    // 270-degree circular arc + tiny arrowhead
                    const int segs = 12;
                    for (int i = 0; i < segs; i++)
                    {
                        float a0 = (40f + i * (275f / segs)) * Mathf.Deg2Rad;
                        float a1 = (40f + (i + 1) * (275f / segs)) * Mathf.Deg2Rad;
                        AddLine(vh,
                            c + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * rad,
                            c + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * rad,
                            1.2f, GlyphColor);
                    }
                    Vector2 tip = c + new Vector2(Mathf.Cos(40f * Mathf.Deg2Rad), Mathf.Sin(40f * Mathf.Deg2Rad)) * rad;
                    AddTriangle(vh, tip + new Vector2(0.5f, 1.8f), tip + new Vector2(-2.2f, 0.2f), tip + new Vector2(1.2f, -1.5f), GlyphColor);
                    break;
                }
                case VectorGlyphType.Gear:
                {
                    float rIn = Mathf.Clamp(s * 0.34f, 2.0f, 2.8f);
                    float rOut = Mathf.Clamp(s * 0.66f, 4.0f, 5.2f);
                    DrawRing(vh, c, rIn, 1.15f, 10, GlyphColor);
                    for (int i = 0; i < 8; i++)
                    {
                        float a = i * 45f * Mathf.Deg2Rad;
                        Vector2 d = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                        AddLine(vh, c + d * (rIn + 0.5f), c + d * rOut, 1.25f, GlyphColor);
                    }
                    break;
                }
                case VectorGlyphType.Rocket:
                {
                    float hh = Mathf.Clamp(s * 0.62f, 3.8f, 5.0f);
                    float hw = hh * 0.68f;
                    AddLine(vh, new Vector2(c.x, c.y + hh), new Vector2(c.x + hw, c.y - hh * 0.15f), 1.3f, GlyphColor);
                    AddLine(vh, new Vector2(c.x, c.y + hh), new Vector2(c.x - hw, c.y - hh * 0.15f), 1.3f, GlyphColor);
                    AddLine(vh, new Vector2(c.x - hw * 0.72f, c.y - hh * 0.75f), new Vector2(c.x + hw * 0.72f, c.y - hh * 0.75f), 1.3f, GlyphColor);
                    break;
                }
            }
        }

        private void DrawSignalBars(VertexHelper vh, Rect r)
        {
            const int count = 4;
            float gap = 1.5f;
            float bw = (r.width - gap * (count - 1)) / count;
            for (int i = 0; i < count; i++)
            {
                float frac = (i + 1) / (float)count;
                float x0 = r.xMin + i * (bw + gap);
                float h = Mathf.Max(2.5f, r.height * frac);
                Color c = i < SignalLitBars ? SignalLitColor : SignalDimColor;
                AddQuad(vh, x0, r.yMin, x0 + bw, r.yMin + h, c);
            }
        }

        private static void DrawRing(VertexHelper vh, Vector2 center, float radius, float width, int segments, Color col)
        {
            for (int i = 0; i < segments; i++)
            {
                float a0 = (i / (float)segments) * Mathf.PI * 2f;
                float a1 = ((i + 1) / (float)segments) * Mathf.PI * 2f;
                AddLine(vh,
                    center + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * radius,
                    center + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * radius,
                    width, col);
            }
        }

        public static void AddTriangle(VertexHelper vh, Vector2 a, Vector2 b, Vector2 c, Color col)
        {
            int idx = vh.currentVertCount;
            Color32 c32 = col;
            vh.AddVert(new Vector3(a.x, a.y, 0f), c32, Vector2.zero);
            vh.AddVert(new Vector3(b.x, b.y, 0f), c32, Vector2.zero);
            vh.AddVert(new Vector3(c.x, c.y, 0f), c32, Vector2.zero);
            vh.AddTriangle(idx, idx + 1, idx + 2);
        }

        public static void AddQuad(VertexHelper vh, float x0, float y0, float x1, float y1, Color col)
        {
            int idx = vh.currentVertCount;
            Color32 c = col;
            vh.AddVert(new Vector3(x0, y0, 0f), c, Vector2.zero);
            vh.AddVert(new Vector3(x0, y1, 0f), c, Vector2.zero);
            vh.AddVert(new Vector3(x1, y1, 0f), c, Vector2.zero);
            vh.AddVert(new Vector3(x1, y0, 0f), c, Vector2.zero);
            vh.AddTriangle(idx, idx + 1, idx + 2);
            vh.AddTriangle(idx, idx + 2, idx + 3);
        }

        public static void AddLine(VertexHelper vh, Vector2 a, Vector2 b, float width, Color col)
        {
            Vector2 dir = b - a;
            float len = dir.magnitude;
            if (len < 0.001f) return;
            Vector2 n = new Vector2(-dir.y / len, dir.x / len) * (width * 0.5f);
            int idx = vh.currentVertCount;
            Color32 c = col;
            vh.AddVert(new Vector3(a.x - n.x, a.y - n.y, 0f), c, Vector2.zero);
            vh.AddVert(new Vector3(a.x + n.x, a.y + n.y, 0f), c, Vector2.zero);
            vh.AddVert(new Vector3(b.x + n.x, b.y + n.y, 0f), c, Vector2.zero);
            vh.AddVert(new Vector3(b.x - n.x, b.y - n.y, 0f), c, Vector2.zero);
            vh.AddTriangle(idx, idx + 1, idx + 2);
            vh.AddTriangle(idx, idx + 2, idx + 3);
        }
    }
}
