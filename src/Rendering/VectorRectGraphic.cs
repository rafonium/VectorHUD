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
        Rocket = 9,        // Crisp vector ascent arrow/chevron (ASC trigger)
        SasHold = 10,      // Stability Assist / Hold crosshair ring
        SasPrograde = 11,  // Prograde circle + dot + 3 fins
        SasRetrograde = 12,// Retrograde circle + X + 3 Y-fins
        SasNormal = 13,    // Normal upward triangle + center dot
        SasAntiNormal = 14,// Anti-Normal downward triangle + bottom stem
        SasRadialOut = 15, // Radial Out circle + 4 outward diagonal legs
        SasRadialIn = 16,  // Radial In circle + 4 inward diagonal spokes
        SasTarget = 17,    // Target 4-arc lock reticle + center dot
        SasAntiTarget = 18,// Anti-Target 4-arc lock reticle + center X
        SasManeuver = 19,  // Maneuver node 3-prong ring
        Trajectory = 20,   // Parabolic reentry arc + impact dot (TRJ trigger)
        StgEngine = 21,    // Rocket bell nozzle + exhaust chevron
        StgDecoupler = 22, // Split plates with opposing separation chevrons
        StgParachute = 23, // Canopy dome arc + converging shroud lines
        StgFairing = 24,   // Split ogive fairing halves separating outward
        StgClamp = 25,     // Launch stability enhancer tower + release jaw
        StgPart = 26,      // Generic staged part diamond node
        LockClosed = 27,   // Closed padlock (Staging Locked / Alt+L)
        LockOpen = 28,     // Open padlock (Staging Unlocked / Armed)
        ChevronUp = 29,    // Anti-aliased upward chevron
        ChevronDown = 30,  // Anti-aliased downward chevron
        DragGrip = 31,     // 2x3 tactical dot drag grip
        ChevronLeft = 32,  // Anti-aliased leftward chevron
        ChevronRight = 33, // Anti-aliased rightward chevron
        AppsGrid = 34      // Crisp 2x2 tactical utility/apps grid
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
        public Color BorderColor = Color.clear;
        public float BorderThickness = 1f;

        // Lightweight event-driven hover lift for borderless interactive buttons (0 B GC, 0 Update cost)
        public bool HoverHighlight = false;
        internal bool IsHovered = false;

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
        public Vector2 GlyphOffset = Vector2.zero;

        private static readonly Vector2[] _starScratch = new Vector2[10];
        private static readonly Vector2[] _triScratch = new Vector2[3];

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

            Color effFill = FillColor;
            if (HoverHighlight && IsHovered)
            {
                if (effFill.a < 0.02f)
                    effFill = new Color(VectorResources.Surface1.r, VectorResources.Surface1.g, VectorResources.Surface1.b, 0.85f);
                else
                    effFill = new Color(
                        Mathf.Min(1f, effFill.r + 0.042f),
                        Mathf.Min(1f, effFill.g + 0.050f),
                        Mathf.Min(1f, effFill.b + 0.064f),
                        Mathf.Min(1f, effFill.a + 0.08f));
            }

            if (effFill.a > 0.001f)
                AddQuad(vh, r.xMin, r.yMin, r.xMax, r.yMax, effFill);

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
                float aa = VectorAA.GetAaWidth(this);
                VectorAA.AddLine(vh, new Vector2(r.xMin + 3f, r.yMin + 3f), new Vector2(r.xMax - 3f, r.yMax - 3f), 1.3f, GlyphColor, aa);
                VectorAA.AddLine(vh, new Vector2(r.xMin + 7f, r.yMin + 3f), new Vector2(r.xMax - 3f, r.yMax - 7f), 1.3f, GlyphColor, aa);
            }

            if (Glyph != VectorGlyphType.None)
                DrawGlyph(vh, r);
        }

        private void DrawGlyph(VertexHelper vh, Rect r)
        {
            Vector2 c = r.center + GlyphOffset;
            float s = Mathf.Min(r.width, r.height) * 0.5f;
            float aa = VectorAA.GetAaWidth(this);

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
                    // Authentic compact 6-spoke KSP maneuver node glyph (AA ring + 6 radial handles)
                    float radIn = Mathf.Clamp(s * 0.36f, 2.2f, 3.4f);
                    float radOut = Mathf.Clamp(s * 0.78f, 5.0f, 6.8f);
                    VectorAA.AddCircleOutline(vh, c, radIn, 18, 1.15f, GlyphColor, aa);
                    for (int i = 0; i < 6; i++)
                    {
                        float ang = (i * 60f + 30f) * Mathf.Deg2Rad;
                        Vector2 dir = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
                        VectorAA.AddLine(vh, c + dir * radIn, c + dir * radOut, 1.15f, GlyphColor, aa);
                        Vector2 tip = c + dir * radOut;
                        VectorAA.AddCircleFilled(vh, tip, 1.15f, 10, GlyphColor, aa);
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
                    VectorAA.AddTriangleFilled(vh,
                        new Vector2(c.x - 2.6f, c.y - hh),
                        new Vector2(c.x - 2.6f, c.y + hh),
                        new Vector2(c.x + 3.6f, c.y),
                        GlyphColor, aa);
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
                        _starScratch[i * 2]     = c + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * outer;
                        _starScratch[i * 2 + 1] = c + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * inner;
                    }
                    if (filled)
                    {
                        for (int i = 0; i < 10; i++)
                            AddTriangle(vh, c, _starScratch[i], _starScratch[(i + 1) % 10], GlyphColor);
                        VectorAA.AddPolyline(vh, _starScratch, 10, 0.85f, GlyphColor, aa, closed: true, featherEnds: false);
                    }
                    else
                    {
                        VectorAA.AddPolyline(vh, _starScratch, 10, 1.05f, GlyphColor, aa, closed: true, featherEnds: false);
                    }
                    break;
                }
                case VectorGlyphType.Refresh:
                {
                    float rad = Mathf.Clamp(s * 0.54f, 3.8f, 5.2f);
                    VectorAA.AddArc(vh, c, rad, 40f, 315f, 20, 1.25f, GlyphColor, aa);
                    Vector2 tip = c + new Vector2(Mathf.Cos(40f * Mathf.Deg2Rad), Mathf.Sin(40f * Mathf.Deg2Rad)) * rad;
                    VectorAA.AddTriangleFilled(vh, tip + new Vector2(0.5f, 1.8f), tip + new Vector2(-2.2f, 0.2f), tip + new Vector2(1.2f, -1.5f), GlyphColor, aa);
                    break;
                }
                case VectorGlyphType.Gear:
                {
                    float rIn = Mathf.Clamp(s * 0.34f, 2.0f, 2.8f);
                    float rOut = Mathf.Clamp(s * 0.66f, 4.0f, 5.2f);
                    VectorAA.AddCircleOutline(vh, c, rIn, 18, 1.2f, GlyphColor, aa);
                    for (int i = 0; i < 8; i++)
                    {
                        float a = i * 45f * Mathf.Deg2Rad;
                        Vector2 d = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                        VectorAA.AddLine(vh, c + d * (rIn + 0.5f), c + d * rOut, 1.25f, GlyphColor, aa);
                    }
                    break;
                }
                case VectorGlyphType.Rocket:
                {
                    float hh = Mathf.Clamp(s * 0.62f, 3.8f, 5.0f);
                    float hw = hh * 0.68f;
                    VectorAA.AddLine(vh, new Vector2(c.x, c.y + hh), new Vector2(c.x + hw, c.y - hh * 0.15f), 1.35f, GlyphColor, aa);
                    VectorAA.AddLine(vh, new Vector2(c.x, c.y + hh), new Vector2(c.x - hw, c.y - hh * 0.15f), 1.35f, GlyphColor, aa);
                    VectorAA.AddLine(vh, new Vector2(c.x - hw * 0.72f, c.y - hh * 0.75f), new Vector2(c.x + hw * 0.72f, c.y - hh * 0.75f), 1.35f, GlyphColor, aa);
                    break;
                }
                case VectorGlyphType.SasHold:
                {
                    float sc = Mathf.Clamp(Mathf.Min(r.width, r.height) / 34f, 0.75f, 1.35f);
                    float rad = 4.5f * sc;
                    float w = 1.6f * sc;
                    VectorAA.AddCircleOutline(vh, c, rad, 28, w, GlyphColor, aa);
                    float r0 = rad + 0.55f * sc;
                    float r1 = 7.1f * sc;
                    VectorAA.AddLine(vh, c + new Vector2(0f,  r0), c + new Vector2(0f,  r1), w, GlyphColor, aa);
                    VectorAA.AddLine(vh, c + new Vector2(0f, -r0), c + new Vector2(0f, -r1), w, GlyphColor, aa);
                    VectorAA.AddLine(vh, c + new Vector2(-r0, 0f), c + new Vector2(-r1, 0f), w, GlyphColor, aa);
                    VectorAA.AddLine(vh, c + new Vector2( r0, 0f), c + new Vector2( r1, 0f), w, GlyphColor, aa);
                    break;
                }
                case VectorGlyphType.SasPrograde:
                {
                    float sc = Mathf.Clamp(Mathf.Min(r.width, r.height) / 34f, 0.75f, 1.35f);
                    float rad = 4.6f * sc;
                    float w = 1.6f * sc;
                    VectorAA.AddCircleOutline(vh, c, rad, 28, w, GlyphColor, aa);
                    VectorAA.AddCircleFilled(vh, c, 1.65f * sc, 16, GlyphColor, aa);
                    float r0 = rad + 0.55f * sc;
                    float r1 = 7.7f * sc;
                    VectorAA.AddLine(vh, c + new Vector2(0f,  r0), c + new Vector2(0f,  r1), w, GlyphColor, aa);
                    VectorAA.AddLine(vh, c + new Vector2(-r0, 0f), c + new Vector2(-r1, 0f), w, GlyphColor, aa);
                    VectorAA.AddLine(vh, c + new Vector2( r0, 0f), c + new Vector2( r1, 0f), w, GlyphColor, aa);
                    break;
                }
                case VectorGlyphType.SasRetrograde:
                {
                    float sc = Mathf.Clamp(Mathf.Min(r.width, r.height) / 34f, 0.75f, 1.35f);
                    float rad = 4.6f * sc;
                    float w = 1.6f * sc;
                    VectorAA.AddCircleOutline(vh, c, rad, 28, w, GlyphColor, aa);
                    float xh = 2.25f * sc;
                    VectorAA.AddLine(vh, c + new Vector2(-xh, -xh), c + new Vector2(xh,  xh), 1.35f * sc, GlyphColor, aa);
                    VectorAA.AddLine(vh, c + new Vector2(-xh,  xh), c + new Vector2(xh, -xh), 1.35f * sc, GlyphColor, aa);
                    float r0 = rad + 0.55f * sc;
                    float r1 = 7.7f * sc;
                    for (int i = 0; i < 3; i++)
                    {
                        float a = (90f + i * 120f) * Mathf.Deg2Rad;
                        Vector2 d = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                        VectorAA.AddLine(vh, c + d * r0, c + d * r1, w, GlyphColor, aa);
                    }
                    break;
                }
                case VectorGlyphType.SasNormal:
                {
                    float sc = Mathf.Clamp(Mathf.Min(r.width, r.height) / 34f, 0.75f, 1.35f);
                    float w = 1.6f * sc;
                    _triScratch[0] = c + new Vector2(0f,         6.7f * sc);
                    _triScratch[1] = c + new Vector2( 6.3f * sc, -4.4f * sc);
                    _triScratch[2] = c + new Vector2(-6.3f * sc, -4.4f * sc);
                    VectorAA.AddPolyline(vh, _triScratch, 3, w, GlyphColor, aa, closed: true, featherEnds: false);
                    VectorAA.AddCircleFilled(vh, c + new Vector2(0f, -0.75f * sc), 1.55f * sc, 16, GlyphColor, aa);
                    break;
                }
                case VectorGlyphType.SasAntiNormal:
                {
                    float sc = Mathf.Clamp(Mathf.Min(r.width, r.height) / 34f, 0.75f, 1.35f);
                    float w = 1.6f * sc;
                    _triScratch[0] = c + new Vector2(0f,         -5.1f * sc);
                    _triScratch[1] = c + new Vector2( 6.2f * sc,  5.5f * sc);
                    _triScratch[2] = c + new Vector2(-6.2f * sc,  5.5f * sc);
                    VectorAA.AddPolyline(vh, _triScratch, 3, w, GlyphColor, aa, closed: true, featherEnds: false);
                    VectorAA.AddLine(vh, c + new Vector2(0f, -5.6f * sc), c + new Vector2(0f, -8.2f * sc), w, GlyphColor, aa);
                    break;
                }
                case VectorGlyphType.SasRadialOut:
                {
                    float sc = Mathf.Clamp(Mathf.Min(r.width, r.height) / 34f, 0.75f, 1.35f);
                    float rad = 4.4f * sc;
                    float w = 1.6f * sc;
                    VectorAA.AddCircleOutline(vh, c, rad, 28, w, GlyphColor, aa);
                    float r0 = rad + 0.55f * sc;
                    float r1 = 7.6f * sc;
                    for (int i = 0; i < 4; i++)
                    {
                        float a = (45f + i * 90f) * Mathf.Deg2Rad;
                        Vector2 d = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                        VectorAA.AddLine(vh, c + d * r0, c + d * r1, w, GlyphColor, aa);
                    }
                    break;
                }
                case VectorGlyphType.SasRadialIn:
                {
                    float sc = Mathf.Clamp(Mathf.Min(r.width, r.height) / 34f, 0.75f, 1.35f);
                    float rad = 5.8f * sc;
                    float w = 1.6f * sc;
                    VectorAA.AddCircleOutline(vh, c, rad, 28, w, GlyphColor, aa);
                    float r0 = 1.85f * sc;
                    float r1 = rad - 0.65f * sc;
                    for (int i = 0; i < 4; i++)
                    {
                        float a = (45f + i * 90f) * Mathf.Deg2Rad;
                        Vector2 d = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                        VectorAA.AddLine(vh, c + d * r0, c + d * r1, 1.45f * sc, GlyphColor, aa);
                    }
                    break;
                }
                case VectorGlyphType.SasTarget:
                {
                    float sc = Mathf.Clamp(Mathf.Min(r.width, r.height) / 34f, 0.75f, 1.35f);
                    float rad = 5.8f * sc;
                    float w = 1.6f * sc;
                    for (int i = 0; i < 4; i++)
                    {
                        float a0 = 16f + i * 90f;
                        VectorAA.AddArc(vh, c, rad, a0, a0 + 58f, 10, w, GlyphColor, aa);
                    }
                    VectorAA.AddCircleFilled(vh, c, 1.85f * sc, 16, GlyphColor, aa);
                    break;
                }
                case VectorGlyphType.SasAntiTarget:
                {
                    float sc = Mathf.Clamp(Mathf.Min(r.width, r.height) / 34f, 0.75f, 1.35f);
                    float rad = 5.8f * sc;
                    float w = 1.6f * sc;
                    for (int i = 0; i < 4; i++)
                    {
                        float a0 = 16f + i * 90f;
                        VectorAA.AddArc(vh, c, rad, a0, a0 + 58f, 10, w, GlyphColor, aa);
                    }
                    float xh = 2.55f * sc;
                    VectorAA.AddLine(vh, c + new Vector2(-xh, -xh), c + new Vector2(xh,  xh), 1.45f * sc, GlyphColor, aa);
                    VectorAA.AddLine(vh, c + new Vector2(-xh,  xh), c + new Vector2(xh, -xh), 1.45f * sc, GlyphColor, aa);
                    break;
                }
                case VectorGlyphType.SasManeuver:
                {
                    float sc = Mathf.Clamp(Mathf.Min(r.width, r.height) / 34f, 0.75f, 1.35f);
                    float rad = 4.7f * sc;
                    float w = 1.6f * sc;
                    VectorAA.AddCircleOutline(vh, c, rad, 28, w, GlyphColor, aa);
                    float rOut0 = rad + 0.55f * sc;
                    float rOut1 = 7.5f * sc;
                    float rIn0  = 2.6f * sc;
                    float rIn1  = rad - 0.55f * sc;
                    for (int i = 0; i < 3; i++)
                    {
                        float a = (90f + i * 120f) * Mathf.Deg2Rad;
                        Vector2 d = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                        VectorAA.AddLine(vh, c + d * rOut0, c + d * rOut1, w, GlyphColor, aa);
                        VectorAA.AddLine(vh, c + d * rIn0,  c + d * rIn1,  1.3f * sc, GlyphColor, aa);
                    }
                    break;
                }
                case VectorGlyphType.Trajectory:
                {
                    // Clean parabolic reentry arc from top-left curving down to an impact crosshair dot at bottom-right
                    float hh = Mathf.Clamp(s * 0.62f, 3.8f, 5.2f);
                    float hw = hh * 0.85f;
                    _starScratch[0] = c + new Vector2(-hw,        hh * 0.72f);
                    _starScratch[1] = c + new Vector2(-hw * 0.25f, hh * 0.56f);
                    _starScratch[2] = c + new Vector2( hw * 0.28f, hh * 0.14f);
                    _starScratch[3] = c + new Vector2( hw * 0.62f, -hh * 0.45f);
                    VectorAA.AddPolyline(vh, _starScratch, 4, 1.35f, GlyphColor, aa, closed: false, featherEnds: true);
                    Vector2 imp = c + new Vector2(hw * 0.68f, -hh * 0.62f);
                    VectorAA.AddCircleFilled(vh, imp, 1.55f, 12, GlyphColor, aa);
                    VectorAA.AddLine(vh, new Vector2(c.x - hw * 0.9f, c.y - hh * 0.88f), new Vector2(c.x + hw * 0.95f, c.y - hh * 0.88f), 1.0f, new Color(GlyphColor.r, GlyphColor.g, GlyphColor.b, GlyphColor.a * 0.55f), aa);
                    break;
                }
                case VectorGlyphType.StgEngine:
                {
                    float h = Mathf.Clamp(s * 0.72f, 3.6f, 5.8f);
                    float w = Mathf.Clamp(h * 0.24f, 1.05f, 1.45f);
                    // Bell nozzle trapezoid (top throat -> wide flared exit)
                    _starScratch[0] = c + new Vector2(-h * 0.34f,  h * 0.72f);
                    _starScratch[1] = c + new Vector2( h * 0.34f,  h * 0.72f);
                    _starScratch[2] = c + new Vector2( h * 0.68f, -h * 0.16f);
                    _starScratch[3] = c + new Vector2(-h * 0.68f, -h * 0.16f);
                    VectorAA.AddPolyline(vh, _starScratch, 4, w, GlyphColor, aa, closed: true, featherEnds: false);
                    // Exhaust flame chevron below nozzle exit
                    Color flameCol = new Color(GlyphColor.r, GlyphColor.g, GlyphColor.b, GlyphColor.a * 0.85f);
                    VectorAA.AddTriangleFilled(vh,
                        c + new Vector2(-h * 0.34f, -h * 0.38f),
                        c + new Vector2( h * 0.34f, -h * 0.38f),
                        c + new Vector2(0f,         -h * 0.94f),
                        flameCol, aa);
                    break;
                }
                case VectorGlyphType.StgDecoupler:
                {
                    float h = Mathf.Clamp(s * 0.72f, 3.6f, 5.8f);
                    float w = Mathf.Clamp(h * 0.25f, 1.1f, 1.45f);
                    // Two split horizontal rings
                    VectorAA.AddLine(vh, c + new Vector2(-h * 0.72f,  h * 0.22f), c + new Vector2(h * 0.72f,  h * 0.22f), w, GlyphColor, aa);
                    VectorAA.AddLine(vh, c + new Vector2(-h * 0.72f, -h * 0.22f), c + new Vector2(h * 0.72f, -h * 0.22f), w, GlyphColor, aa);
                    // Outward separation triangles (up & down)
                    VectorAA.AddTriangleFilled(vh,
                        c + new Vector2(-h * 0.34f, h * 0.44f),
                        c + new Vector2( h * 0.34f, h * 0.44f),
                        c + new Vector2(0f,         h * 0.92f),
                        GlyphColor, aa);
                    VectorAA.AddTriangleFilled(vh,
                        c + new Vector2(-h * 0.34f, -h * 0.44f),
                        c + new Vector2( h * 0.34f, -h * 0.44f),
                        c + new Vector2(0f,         -h * 0.92f),
                        GlyphColor, aa);
                    break;
                }
                case VectorGlyphType.StgParachute:
                {
                    float h = Mathf.Clamp(s * 0.72f, 3.6f, 5.8f);
                    float w = Mathf.Clamp(h * 0.24f, 1.05f, 1.40f);
                    Vector2 domeC = c + new Vector2(0f, h * 0.14f);
                    float rad = h * 0.72f;
                    // Canopy dome arc (top hemisphere)
                    VectorAA.AddArc(vh, domeC, rad, 8f, 172f, 14, w, GlyphColor, aa);
                    Vector2 apex = c + new Vector2(0f, -h * 0.82f);
                    Vector2 rimL = domeC + new Vector2(-rad * 0.96f, rad * 0.10f);
                    Vector2 rimR = domeC + new Vector2( rad * 0.96f, rad * 0.10f);
                    // Shroud suspension lines
                    Color cordCol = new Color(GlyphColor.r, GlyphColor.g, GlyphColor.b, GlyphColor.a * 0.82f);
                    VectorAA.AddLine(vh, rimL, apex, w * 0.82f, cordCol, aa);
                    VectorAA.AddLine(vh, rimR, apex, w * 0.82f, cordCol, aa);
                    VectorAA.AddLine(vh, domeC + new Vector2(0f, rad * 0.72f), apex, w * 0.72f, cordCol, aa);
                    break;
                }
                case VectorGlyphType.StgFairing:
                {
                    float h = Mathf.Clamp(s * 0.72f, 3.6f, 5.8f);
                    float w = Mathf.Clamp(h * 0.24f, 1.05f, 1.40f);
                    // Left separating ogive half
                    _starScratch[0] = c + new Vector2(-h * 0.22f,  h * 0.82f);
                    _starScratch[1] = c + new Vector2(-h * 0.68f,  h * 0.10f);
                    _starScratch[2] = c + new Vector2(-h * 0.68f, -h * 0.72f);
                    _starScratch[3] = c + new Vector2(-h * 0.26f, -h * 0.72f);
                    VectorAA.AddPolyline(vh, _starScratch, 4, w, GlyphColor, aa, closed: false, featherEnds: true);
                    // Right separating ogive half
                    _starScratch[0] = c + new Vector2( h * 0.22f,  h * 0.82f);
                    _starScratch[1] = c + new Vector2( h * 0.68f,  h * 0.10f);
                    _starScratch[2] = c + new Vector2( h * 0.68f, -h * 0.72f);
                    _starScratch[3] = c + new Vector2( h * 0.26f, -h * 0.72f);
                    VectorAA.AddPolyline(vh, _starScratch, 4, w, GlyphColor, aa, closed: false, featherEnds: true);
                    break;
                }
                case VectorGlyphType.StgClamp:
                {
                    float h = Mathf.Clamp(s * 0.72f, 3.6f, 5.8f);
                    float w = Mathf.Clamp(h * 0.26f, 1.1f, 1.50f);
                    // Vertical launch tower stanchion + base foot
                    VectorAA.AddLine(vh, c + new Vector2(-h * 0.50f, -h * 0.78f), c + new Vector2(-h * 0.50f,  h * 0.74f), w, GlyphColor, aa);
                    VectorAA.AddLine(vh, c + new Vector2(-h * 0.82f, -h * 0.78f), c + new Vector2(-h * 0.12f, -h * 0.78f), w, GlyphColor, aa);
                    // Horizontal arm + gripping jaw
                    VectorAA.AddLine(vh, c + new Vector2(-h * 0.50f,  h * 0.28f), c + new Vector2( h * 0.44f,  h * 0.28f), w, GlyphColor, aa);
                    VectorAA.AddLine(vh, c + new Vector2( h * 0.44f,  h * 0.58f), c + new Vector2( h * 0.44f, -h * 0.04f), w, GlyphColor, aa);
                    VectorAA.AddLine(vh, c + new Vector2( h * 0.44f,  h * 0.58f), c + new Vector2( h * 0.74f,  h * 0.46f), w * 0.85f, GlyphColor, aa);
                    VectorAA.AddLine(vh, c + new Vector2( h * 0.44f, -h * 0.04f), c + new Vector2( h * 0.74f,  h * 0.08f), w * 0.85f, GlyphColor, aa);
                    break;
                }
                case VectorGlyphType.StgPart:
                {
                    float h = Mathf.Clamp(s * 0.66f, 3.4f, 5.2f);
                    float w = Mathf.Clamp(h * 0.24f, 1.05f, 1.35f);
                    _starScratch[0] = c + new Vector2(0f,  h * 0.82f);
                    _starScratch[1] = c + new Vector2( h * 0.82f, 0f);
                    _starScratch[2] = c + new Vector2(0f, -h * 0.82f);
                    _starScratch[3] = c + new Vector2(-h * 0.82f, 0f);
                    VectorAA.AddPolyline(vh, _starScratch, 4, w, GlyphColor, aa, closed: true, featherEnds: false);
                    VectorAA.AddCircleFilled(vh, c, h * 0.22f, 10, GlyphColor, aa);
                    break;
                }
                case VectorGlyphType.LockClosed:
                case VectorGlyphType.LockOpen:
                {
                    bool open = Glyph == VectorGlyphType.LockOpen;
                    float h = Mathf.Clamp(s * 0.72f, 3.6f, 5.6f);
                    float w = Mathf.Clamp(h * 0.25f, 1.1f, 1.45f);
                    // Padlock body
                    float bw = h * 0.62f;
                    float by0 = c.y - h * 0.78f;
                    float by1 = c.y + h * 0.06f;
                    AddQuad(vh, c.x - bw, by0, c.x + bw, by1, GlyphColor);
                    // Shackle arch
                    float sr = h * 0.42f;
                    Vector2 archC = c + new Vector2(open ? h * 0.14f : 0f, h * (open ? 0.46f : 0.36f));
                    VectorAA.AddArc(vh, archC, sr, 0f, 180f, 12, w, GlyphColor, aa);
                    VectorAA.AddLine(vh, archC + new Vector2(-sr, 0f), new Vector2(archC.x - sr, by1 - 0.3f), w, GlyphColor, aa);
                    if (!open)
                        VectorAA.AddLine(vh, archC + new Vector2(sr, 0f), new Vector2(archC.x + sr, by1 - 0.3f), w, GlyphColor, aa);
                    break;
                }
                case VectorGlyphType.ChevronUp:
                case VectorGlyphType.ChevronDown:
                {
                    float h = Mathf.Clamp(s * 0.56f, 2.8f, 4.6f);
                    float w = Mathf.Clamp(h * 0.34f, 1.15f, 1.55f);
                    float dir = Glyph == VectorGlyphType.ChevronUp ? 1f : -1f;
                    _starScratch[0] = c + new Vector2(-h * 0.88f, -dir * h * 0.36f);
                    _starScratch[1] = c + new Vector2(0f,          dir * h * 0.46f);
                    _starScratch[2] = c + new Vector2( h * 0.88f, -dir * h * 0.36f);
                    VectorAA.AddPolyline(vh, _starScratch, 3, w, GlyphColor, aa, closed: false, featherEnds: true);
                    break;
                }
                case VectorGlyphType.ChevronLeft:
                case VectorGlyphType.ChevronRight:
                {
                    float h = Mathf.Clamp(s * 0.56f, 2.8f, 4.6f);
                    float w = Mathf.Clamp(h * 0.34f, 1.15f, 1.55f);
                    float dir = Glyph == VectorGlyphType.ChevronRight ? 1f : -1f;
                    _starScratch[0] = c + new Vector2(-dir * h * 0.36f, -h * 0.88f);
                    _starScratch[1] = c + new Vector2( dir * h * 0.46f,  0f);
                    _starScratch[2] = c + new Vector2(-dir * h * 0.36f,  h * 0.88f);
                    VectorAA.AddPolyline(vh, _starScratch, 3, w, GlyphColor, aa, closed: false, featherEnds: true);
                    break;
                }
                case VectorGlyphType.AppsGrid:
                {
                    float d = Mathf.Clamp(s * 0.36f, 1.8f, 2.7f);
                    float q = Mathf.Clamp(s * 0.24f, 1.2f, 1.7f);
                    AddQuad(vh, c.x - d - q, c.y + d - q, c.x - d + q, c.y + d + q, GlyphColor);
                    AddQuad(vh, c.x + d - q, c.y + d - q, c.x + d + q, c.y + d + q, GlyphColor);
                    AddQuad(vh, c.x - d - q, c.y - d - q, c.x - d + q, c.y - d + q, GlyphColor);
                    AddQuad(vh, c.x + d - q, c.y - d - q, c.x + d + q, c.y - d + q, GlyphColor);
                    break;
                }
                case VectorGlyphType.DragGrip:
                {
                    float dx = Mathf.Clamp(s * 0.28f, 1.4f, 2.0f);
                    float dy = Mathf.Clamp(s * 0.38f, 2.0f, 2.8f);
                    float dr = 0.72f;
                    for (int row = -1; row <= 1; row++)
                    {
                        float py = c.y + row * dy;
                        AddQuad(vh, c.x - dx - dr, py - dr, c.x - dx + dr, py + dr, GlyphColor);
                        AddQuad(vh, c.x + dx - dr, py - dr, c.x + dx + dr, py + dr, GlyphColor);
                    }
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
