using System;
using UnityEngine;
using UnityEngine.UI;
using VectorHUD.Core;

namespace VectorHUD.Rendering
{
    public struct NavMarkerData
    {
        public Vector3 WorldDir;
        public bool Valid;
    }

    /// <summary>
    /// Pure-C# resolution-independent spherical Vector NavBall MaskableGraphic.
    /// Uses mathematically exact convex-majority hemisphere projection (zero concave crescent artifacts
    /// at any pitch/roll), seamless rim-to-rim horizon line, clipped latitude/meridian grid,
    /// bezel-bounded attitude vector markers, PLAN ghost reticle, and center aircraft reticle.
    /// Zero GC allocation inside OnPopulateMesh.
    /// </summary>
    public sealed class VectorNavBallGraphic : MaskableGraphic
    {
        public NavBallTheme Theme = NavBallTheme.SpaceXDark;

        // Current basis vectors (world space, unit length)
        public Vector3 Up = Vector3.up;
        public Vector3 North = Vector3.forward;
        public Vector3 East = Vector3.right;
        public Vector3 Nose = Vector3.right;
        public Vector3 Right = Vector3.back;
        public Vector3 Dorsal = Vector3.up;

        // Active markers in world direction
        public NavMarkerData Prograde;
        public NavMarkerData Retrograde;
        public NavMarkerData Normal;
        public NavMarkerData AntiNormal;
        public NavMarkerData RadialOut;
        public NavMarkerData RadialIn;
        public NavMarkerData Target;
        public NavMarkerData AntiTarget;
        public NavMarkerData Maneuver;
        public NavMarkerData PlanGhost;

        private const int CircleSegs = 72;
        private const int HorizonSteps = 48;
        private readonly Vector2[] _polyScratch = new Vector2[160];

        public void SetOrientation(
            Vector3 up, Vector3 north, Vector3 east,
            Vector3 nose, Vector3 right, Vector3 dorsal)
        {
            Up = up; North = north; East = east;
            Nose = nose; Right = right; Dorsal = dorsal;
            SetVerticesDirty();
        }

        private Vector3 ProjectWorld(Vector3 w)
        {
            return new Vector3(
                Vector3.Dot(w, Right),
                Vector3.Dot(w, Dorsal),
                Vector3.Dot(w, Nose));
        }

        private Vector3 SurfaceDir(float latDeg, float lonDeg)
        {
            float lat = latDeg * Mathf.Deg2Rad;
            float lon = lonDeg * Mathf.Deg2Rad;
            float cl = Mathf.Cos(lat);
            return Up * Mathf.Sin(lat) + North * (cl * Mathf.Cos(lon)) + East * (cl * Mathf.Sin(lon));
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = GetPixelAdjustedRect();
            float radius = Mathf.Min(r.width, r.height) * 0.475f;
            if (radius < 12f) return;
            Vector2 center = r.center;

            GetThemeColors(out Color skyCol, out Color gndCol, out Color horCol, out Color gridMaj, out Color gridMin, out Color northCol, out Color bezelCol, out bool wireframe);

            // 1. Exact Sky & Ground Hemispheres (convex-majority decomposition -> zero concave artifacts!)
            int horCount = 0;
            if (wireframe)
            {
                AddFilledCircle(vh, center, radius, CircleSegs, skyCol);
                horCount = ComputeFrontHorizonArc(center, radius);
            }
            else
            {
                horCount = DrawExactHemispheres(vh, center, radius, skyCol, gndCol);
            }

            // 2. Pitch Rings (±15, ±30, ±45, ±60) clipped cleanly to sphere rim
            DrawLatitudeRing(vh, center, radius, 30f, gridMaj, 1.15f);
            DrawLatitudeRing(vh, center, radius, -30f, gridMaj, 1.15f);
            DrawLatitudeRing(vh, center, radius, 60f, gridMaj, 1.05f);
            DrawLatitudeRing(vh, center, radius, -60f, gridMaj, 1.05f);
            DrawLatitudeRing(vh, center, radius, 15f, gridMin, 0.85f);
            DrawLatitudeRing(vh, center, radius, -15f, gridMin, 0.85f);
            DrawLatitudeRing(vh, center, radius, 45f, gridMin, 0.85f);
            DrawLatitudeRing(vh, center, radius, -45f, gridMin, 0.85f);

            // 3. Meridians every 45 deg (0 deg North highlighted red)
            for (int lon = 0; lon < 360; lon += 45)
            {
                bool isNorth = lon == 0;
                bool isCard = (lon % 90) == 0;
                DrawMeridian(vh, center, radius, lon, isNorth ? northCol : (isCard ? gridMaj : gridMin), isNorth ? 1.8f : (isCard ? 1.05f : 0.8f));
            }

            // 4. Seamless Rim-to-Rim Horizon Line (uses exact same front arc as sky/ground seam!)
            for (int i = 0; i < horCount - 1; i++)
                VectorRectGraphic.AddLine(vh, _polyScratch[i], _polyScratch[i + 1], 2.0f, horCol);

            // 5. Crisp Horizon Heading Ticks (every 15 deg, North tick red)
            DrawHorizonTicks(vh, center, radius, horCol, northCol);

            // 6. Outer Bezel Ring + subtle inner rim frame
            AddCircleOutline(vh, center, radius + 0.5f, CircleSegs, 2.2f, VectorResources.PanelBg);
            AddCircleOutline(vh, center, radius, CircleSegs, 1.5f, bezelCol);

            // 7. Attitude Vector Markers (cleanly bounded inside NavBall rim!)
            if (Prograde.Valid)   DrawMarker(vh, center, radius, Prograde.WorldDir,   0, VectorResources.Ok, false);
            if (Retrograde.Valid) DrawMarker(vh, center, radius, Retrograde.WorldDir, 1, VectorResources.Ok, false);
            if (Normal.Valid)     DrawMarker(vh, center, radius, Normal.WorldDir,     2, VectorResources.Normal, false);
            if (AntiNormal.Valid) DrawMarker(vh, center, radius, AntiNormal.WorldDir, 3, VectorResources.Normal, false);
            if (RadialOut.Valid)  DrawMarker(vh, center, radius, RadialOut.WorldDir,  4, VectorResources.Radial, false);
            if (RadialIn.Valid)   DrawMarker(vh, center, radius, RadialIn.WorldDir,   4, VectorResources.Radial, false);
            if (Target.Valid)     DrawMarker(vh, center, radius, Target.WorldDir,     5, VectorResources.TargetPink, false);
            if (AntiTarget.Valid) DrawMarker(vh, center, radius, AntiTarget.WorldDir, 5, VectorResources.TargetPink, false);
            if (Maneuver.Valid)   DrawMarker(vh, center, radius, Maneuver.WorldDir,   6, VectorResources.Amber, true);
            if (PlanGhost.Valid)  DrawMarker(vh, center, radius, PlanGhost.WorldDir,  7, VectorResources.Accent, true);

            // 8. Center Fixed Aircraft Reticle (Amber)
            Color retCol = Theme == NavBallTheme.AvionicsMono ? VectorResources.Ok : VectorResources.Amber;
            VectorRectGraphic.AddLine(vh, center + new Vector2(-18f, 0f), center + new Vector2(-6f, 0f), 2.3f, retCol);
            VectorRectGraphic.AddLine(vh, center + new Vector2(-6f, 0f),  center + new Vector2(0f, -5f), 2.3f, retCol);
            VectorRectGraphic.AddLine(vh, center + new Vector2(0f, -5f),  center + new Vector2(6f, 0f),  2.3f, retCol);
            VectorRectGraphic.AddLine(vh, center + new Vector2(6f, 0f),   center + new Vector2(18f, 0f), 2.3f, retCol);
            AddFilledCircle(vh, center, 2.1f, 10, retCol);
        }

        private int ComputeFrontHorizonArc(Vector2 c, float r)
        {
            Vector3 horFwd = Vector3.ProjectOnPlane(Nose, Up);
            if (horFwd.sqrMagnitude < 1e-6f) return 0;
            horFwd.Normalize();
            Vector3 horRight = Vector3.Cross(Up, horFwd).normalized;

            int count = 0;
            for (int i = 0; i <= HorizonSteps; i++)
            {
                float a = Mathf.Lerp(-Mathf.PI * 0.5f, Mathf.PI * 0.5f, i / (float)HorizonSteps);
                Vector3 w = horFwd * Mathf.Cos(a) + horRight * Mathf.Sin(a);
                Vector3 p = ProjectWorld(w);
                _polyScratch[count++] = c + new Vector2(p.x * r, p.y * r);
            }
            return count;
        }

        private int DrawExactHemispheres(VertexHelper vh, Vector2 c, float r, Color skyCol, Color gndCol)
        {
            float upDotNose = Vector3.Dot(Up, Nose);

            // Pure zenith or nadir edge cases (horizon sits entirely on rim)
            if (upDotNose >= 0.9995f)
            {
                AddFilledCircle(vh, c, r, CircleSegs, skyCol);
                return 0;
            }
            if (upDotNose <= -0.9995f)
            {
                AddFilledCircle(vh, c, r, CircleSegs, gndCol);
                return 0;
            }

            // Always paint the full disk with the MINORITY (crescent) hemisphere color,
            // then overlay the strictly CONVEX MAJORITY hemisphere via a fan from a guaranteed interior point!
            bool skyIsMajority = upDotNose >= 0f;
            Color minorityCol = skyIsMajority ? gndCol : skyCol;
            Color majorityCol = skyIsMajority ? skyCol : gndCol;

            AddFilledCircle(vh, c, r, CircleSegs, minorityCol);

            int horCount = ComputeFrontHorizonArc(c, r);
            if (horCount < 2) return 0;

            int totalCount = horCount;
            Vector2 last = _polyScratch[horCount - 1] - c;
            float aStart = Mathf.Atan2(last.y, last.x);

            // Pick the rim semicircle (+PI CCW vs -PI CW) facing the majority pole
            Vector3 majPole = ProjectWorld(skyIsMajority ? Up : -Up);
            float midCCW = aStart + Mathf.PI * 0.5f;
            float dotMaj = Mathf.Cos(midCCW) * majPole.x + Mathf.Sin(midCCW) * majPole.y;
            float sweep = dotMaj >= 0f ? Mathf.PI : -Mathf.PI;

            const int rimSteps = 36;
            for (int i = 1; i < rimSteps; i++)
            {
                float ang = aStart + sweep * (i / (float)rimSteps);
                _polyScratch[totalCount++] = c + new Vector2(Mathf.Cos(ang) * r, Mathf.Sin(ang) * r);
            }

            // Guaranteed strictly interior fan pivot for any 3D rotation (even at exact pitch = 0 deg!)
            Vector2 fanPivot = c + new Vector2(majPole.x, majPole.y) * (r * 0.35f);

            int baseIdx = vh.currentVertCount;
            Color32 c32 = majorityCol;
            vh.AddVert(new Vector3(fanPivot.x, fanPivot.y, 0f), c32, Vector2.zero);
            for (int i = 0; i < totalCount; i++)
                vh.AddVert(new Vector3(_polyScratch[i].x, _polyScratch[i].y, 0f), c32, Vector2.zero);

            for (int i = 0; i < totalCount; i++)
            {
                int next = (i + 1) % totalCount;
                vh.AddTriangle(baseIdx, baseIdx + 1 + i, baseIdx + 1 + next);
            }

            return horCount;
        }

        private void DrawHorizonTicks(VertexHelper vh, Vector2 c, float r, Color horCol, Color northCol)
        {
            for (int lon = 0; lon < 360; lon += 15)
            {
                bool isNorth = lon == 0;
                bool isCard = (lon % 90) == 0;
                float latHalf = isCard ? 4.5f : ((lon % 45) == 0 ? 3.0f : 1.8f);
                Vector3 p0 = ProjectWorld(SurfaceDir(-latHalf, lon));
                Vector3 p1 = ProjectWorld(SurfaceDir(latHalf, lon));
                if (p0.z > 0.04f && p1.z > 0.04f)
                {
                    Color col = isNorth ? northCol : (isCard ? horCol : new Color(horCol.r, horCol.g, horCol.b, 0.55f));
                    VectorRectGraphic.AddLine(vh,
                        c + new Vector2(p0.x * r, p0.y * r),
                        c + new Vector2(p1.x * r, p1.y * r),
                        isCard ? 1.6f : 1.0f, col);
                }
            }
        }

        private void DrawLatitudeRing(VertexHelper vh, Vector2 c, float r, float latDeg, Color col, float width)
        {
            const int segs = 72;
            Vector3 prevP = ProjectWorld(SurfaceDir(latDeg, 0f));
            for (int i = 1; i <= segs; i++)
            {
                float lon = i * (360f / segs);
                Vector3 curP = ProjectWorld(SurfaceDir(latDeg, lon));
                DrawClippedSphericalSegment(vh, c, r, prevP, curP, col, width);
                prevP = curP;
            }
        }

        private void DrawMeridian(VertexHelper vh, Vector2 c, float r, float lonDeg, Color col, float width)
        {
            const int segs = 36;
            Vector3 prevP = ProjectWorld(SurfaceDir(-82f, lonDeg));
            for (int i = 1; i <= segs; i++)
            {
                float lat = Mathf.Lerp(-82f, 82f, i / (float)segs);
                Vector3 curP = ProjectWorld(SurfaceDir(lat, lonDeg));
                DrawClippedSphericalSegment(vh, c, r, prevP, curP, col, width);
                prevP = curP;
            }
        }

        private static void DrawClippedSphericalSegment(VertexHelper vh, Vector2 c, float r, Vector3 a, Vector3 b, Color col, float width)
        {
            if (a.z <= 0f && b.z <= 0f) return;

            if (a.z < 0f)
            {
                float t = -a.z / (b.z - a.z);
                a = Vector3.Lerp(a, b, t);
            }
            else if (b.z < 0f)
            {
                float t = -b.z / (a.z - b.z);
                b = Vector3.Lerp(b, a, t);
            }

            Vector2 pa = new Vector2(a.x, a.y);
            Vector2 pb = new Vector2(b.x, b.y);
            if (pa.sqrMagnitude > 1f) pa.Normalize();
            if (pb.sqrMagnitude > 1f) pb.Normalize();
            VectorRectGraphic.AddLine(vh, c + pa * r, c + pb * r, width, col);
        }

        private void DrawMarker(VertexHelper vh, Vector2 c, float r, Vector3 worldDir, int kind, Color col, bool clampEdge)
        {
            Vector3 p = ProjectWorld(worldDir.normalized);
            if (p.z <= 0.05f)
            {
                if (!clampEdge) return;
                Vector2 dir2 = new Vector2(p.x, p.y);
                if (dir2.sqrMagnitude < 1e-6f) dir2 = Vector2.up;
                dir2.Normalize();
                Vector2 tip = c + dir2 * (r - 3f);
                Vector2 perp = new Vector2(-dir2.y, dir2.x);
                int bi = vh.currentVertCount;
                Color32 c32 = col;
                vh.AddVert(tip, c32, Vector2.zero);
                vh.AddVert(tip - dir2 * 7f + perp * 4f, c32, Vector2.zero);
                vh.AddVert(tip - dir2 * 7f - perp * 4f, c32, Vector2.zero);
                vh.AddTriangle(bi, bi + 1, bi + 2);
                return;
            }

            // Keep markers cleanly inside bezel rim (never poke outside the circle!)
            float markerScale = r - 7f;
            Vector2 m = c + new Vector2(p.x * markerScale, p.y * markerScale);
            if (p.z < 0.25f) col.a *= Mathf.Clamp01((p.z - 0.05f) / 0.20f);

            switch (kind)
            {
                case 0: // Prograde
                    AddCircleOutline(vh, m, 5.5f, 16, 1.8f, col);
                    VectorRectGraphic.AddLine(vh, m + new Vector2(-9f, 0f), m + new Vector2(-5.5f, 0f), 1.8f, col);
                    VectorRectGraphic.AddLine(vh, m + new Vector2(5.5f, 0f), m + new Vector2(9f, 0f), 1.8f, col);
                    VectorRectGraphic.AddLine(vh, m + new Vector2(0f, 5.5f), m + new Vector2(0f, 9f), 1.8f, col);
                    AddFilledCircle(vh, m, 1.4f, 8, col);
                    break;
                case 1: // Retrograde
                    AddCircleOutline(vh, m, 5.5f, 16, 1.8f, col);
                    VectorRectGraphic.AddLine(vh, m + new Vector2(-4f, -4f), m + new Vector2(4f, 4f), 1.6f, col);
                    VectorRectGraphic.AddLine(vh, m + new Vector2(-4f, 4f), m + new Vector2(4f, -4f), 1.6f, col);
                    break;
                case 2: // Normal+
                    VectorRectGraphic.AddLine(vh, m + new Vector2(0f, 6.5f), m + new Vector2(6f, -4.5f), 1.8f, col);
                    VectorRectGraphic.AddLine(vh, m + new Vector2(6f, -4.5f), m + new Vector2(-6f, -4.5f), 1.8f, col);
                    VectorRectGraphic.AddLine(vh, m + new Vector2(-6f, -4.5f), m + new Vector2(0f, 6.5f), 1.8f, col);
                    break;
                case 3: // AntiNormal
                    VectorRectGraphic.AddLine(vh, m + new Vector2(0f, -6.5f), m + new Vector2(6f, 4.5f), 1.8f, col);
                    VectorRectGraphic.AddLine(vh, m + new Vector2(6f, 4.5f), m + new Vector2(-6f, 4.5f), 1.8f, col);
                    VectorRectGraphic.AddLine(vh, m + new Vector2(-6f, 4.5f), m + new Vector2(0f, -6.5f), 1.8f, col);
                    break;
                case 4: // Radial
                    AddCircleOutline(vh, m, 5f, 16, 1.8f, col);
                    VectorRectGraphic.AddLine(vh, m + new Vector2(3.5f, 3.5f), m + new Vector2(7f, 7f), 1.6f, col);
                    VectorRectGraphic.AddLine(vh, m + new Vector2(-3.5f, 3.5f), m + new Vector2(-7f, 7f), 1.6f, col);
                    VectorRectGraphic.AddLine(vh, m + new Vector2(3.5f, -3.5f), m + new Vector2(7f, -7f), 1.6f, col);
                    VectorRectGraphic.AddLine(vh, m + new Vector2(-3.5f, -3.5f), m + new Vector2(-7f, -7f), 1.6f, col);
                    break;
                case 5: // Target
                    AddCircleOutline(vh, m, 5.5f, 16, 1.8f, col);
                    AddFilledCircle(vh, m, 1.6f, 8, col);
                    break;
                case 6: // Maneuver Node (amber 3-prong)
                    AddCircleOutline(vh, m, 6f, 16, 1.9f, col);
                    VectorRectGraphic.AddLine(vh, m + new Vector2(0f, 3.5f), m + new Vector2(0f, 9.5f), 1.9f, col);
                    VectorRectGraphic.AddLine(vh, m + new Vector2(-3f, -2f), m + new Vector2(-8f, -5.5f), 1.9f, col);
                    VectorRectGraphic.AddLine(vh, m + new Vector2(3f, -2f), m + new Vector2(8f, -5.5f), 1.9f, col);
                    break;
                case 7: // PLAN Ghost Target Reticle (cyan crosshair)
                    AddCircleOutline(vh, m, 7.5f, 16, 1.6f, col);
                    VectorRectGraphic.AddLine(vh, m + new Vector2(-11f, 0f), m + new Vector2(-5.5f, 0f), 1.6f, col);
                    VectorRectGraphic.AddLine(vh, m + new Vector2(5.5f, 0f), m + new Vector2(11f, 0f), 1.6f, col);
                    VectorRectGraphic.AddLine(vh, m + new Vector2(0f, -11f), m + new Vector2(0f, -5.5f), 1.6f, col);
                    VectorRectGraphic.AddLine(vh, m + new Vector2(0f, 5.5f), m + new Vector2(0f, 11f), 1.6f, col);
                    break;
            }
        }

        private void GetThemeColors(out Color sky, out Color gnd, out Color hor, out Color maj, out Color min, out Color north, out Color bezel, out bool wire)
        {
            wire = false;
            switch (Theme)
            {
                case NavBallTheme.AerospaceMatte:
                    sky = new Color(0.137f, 0.353f, 0.549f, 1f);
                    gnd = new Color(0.369f, 0.227f, 0.141f, 1f);
                    hor = VectorResources.Fg;
                    maj = new Color(1f, 1f, 1f, 0.42f);
                    min = new Color(1f, 1f, 1f, 0.16f);
                    north = VectorResources.Danger;
                    bezel = VectorResources.LineStrong;
                    break;
                case NavBallTheme.AvionicsMono:
                    wire = true;
                    sky = new Color(0.024f, 0.039f, 0.031f, 0.88f);
                    gnd = sky;
                    hor = VectorResources.Ok;
                    maj = new Color(0.133f, 0.773f, 0.369f, 0.45f);
                    min = new Color(0.133f, 0.773f, 0.369f, 0.18f);
                    north = VectorResources.Amber;
                    bezel = new Color(0.133f, 0.773f, 0.369f, 0.60f);
                    break;
                default: // SpaceXDark
                    sky = new Color(0.094f, 0.145f, 0.212f, 1f);
                    gnd = new Color(0.161f, 0.125f, 0.102f, 1f);
                    hor = VectorResources.Fg;
                    maj = new Color(1f, 1f, 1f, 0.34f);
                    min = new Color(1f, 1f, 1f, 0.13f);
                    north = VectorResources.Danger;
                    bezel = VectorResources.LineStrong;
                    break;
            }
        }

        private static void AddFilledCircle(VertexHelper vh, Vector2 c, float r, int segs, Color col)
        {
            int bi = vh.currentVertCount;
            Color32 c32 = col;
            vh.AddVert(new Vector3(c.x, c.y, 0f), c32, Vector2.zero);
            for (int i = 0; i < segs; i++)
            {
                float a = i * (Mathf.PI * 2f / segs);
                vh.AddVert(new Vector3(c.x + Mathf.Cos(a) * r, c.y + Mathf.Sin(a) * r, 0f), c32, Vector2.zero);
            }
            for (int i = 0; i < segs; i++)
                vh.AddTriangle(bi, bi + 1 + i, bi + 1 + ((i + 1) % segs));
        }

        private static void AddCircleOutline(VertexHelper vh, Vector2 c, float r, int segs, float width, Color col)
        {
            float rIn = r - width * 0.5f;
            float rOut = r + width * 0.5f;
            int bi = vh.currentVertCount;
            Color32 c32 = col;
            for (int i = 0; i < segs; i++)
            {
                float a = i * (Mathf.PI * 2f / segs);
                float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                vh.AddVert(new Vector3(c.x + ca * rIn, c.y + sa * rIn, 0f), c32, Vector2.zero);
                vh.AddVert(new Vector3(c.x + ca * rOut, c.y + sa * rOut, 0f), c32, Vector2.zero);
            }
            for (int i = 0; i < segs; i++)
            {
                int i0 = bi + i * 2;
                int i1 = bi + ((i + 1) % segs) * 2;
                vh.AddTriangle(i0, i0 + 1, i1 + 1);
                vh.AddTriangle(i0, i1 + 1, i1);
            }
        }
    }
}
