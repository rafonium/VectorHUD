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
    /// Pure-C# resolution-independent spherical Vector NavBall MaskableGraphic with analytical
    /// vertex-alpha anti-aliasing (zero RenderTextures, zero shaders, zero GC per frame).
    /// Uses mathematically exact convex-majority hemisphere projection (zero concave crescent artifacts
    /// at any pitch/roll), continuous miter-joined AA horizon/latitude/meridian curves, 3-band AA bezel,
    /// bezel-bounded AA attitude vector markers, PLAN ghost reticle, and center aircraft reticle.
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
        public NavMarkerData TrajPlanned;
        public NavMarkerData TrajCorrected;
        public bool TrajBankCueValid;
        public Vector3 TrajBankDorsalDir;
        public bool TrajBankReversing;

        private const int CircleSegs = 96;
        private const int HorizonSteps = 64;
        private const int RimSteps = 48;
        private const int LatSegs = 96;
        private const int MeridianSegs = 48;

        // Preallocated scratch buffers (zero GC allocation inside OnPopulateMesh)
        private readonly Vector2[] _polyScratch = new Vector2[192];
        private readonly Vector2[] _curveScratch = new Vector2[128];
        private readonly Vector3[] _projScratch = new Vector3[LatSegs];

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
            float aa = VectorAA.GetAaWidth(this);

            GetThemeColors(out Color skyCol, out Color gndCol, out Color horCol, out Color gridMaj, out Color gridMin, out Color northCol, out Color bezelCol, out bool wireframe);

            // 1. Exact Sky & Ground Hemispheres with genuine 360-deg analytical AA outer rim (works on any box opacity!)
            int horCount;
            if (wireframe)
            {
                VectorAA.AddCircleFilled(vh, center, radius, CircleSegs, skyCol, aa);
                horCount = ComputeFrontHorizonArc(center, radius - 0.35f);
            }
            else
            {
                horCount = DrawExactHemispheres(vh, center, radius, skyCol, gndCol, aa);
            }

            float gridR = radius - 0.35f;

            // 2. Continuous Miter-Joined AA Pitch Rings (±15, ±30, ±45, ±60) clipped cleanly inside sphere rim
            DrawLatitudeRing(vh, center, gridR,  30f, gridMaj, 1.15f, aa);
            DrawLatitudeRing(vh, center, gridR, -30f, gridMaj, 1.15f, aa);
            DrawLatitudeRing(vh, center, gridR,  60f, gridMaj, 1.05f, aa);
            DrawLatitudeRing(vh, center, gridR, -60f, gridMaj, 1.05f, aa);
            DrawLatitudeRing(vh, center, gridR,  15f, gridMin, 0.85f, aa);
            DrawLatitudeRing(vh, center, gridR, -15f, gridMin, 0.85f, aa);
            DrawLatitudeRing(vh, center, gridR,  45f, gridMin, 0.85f, aa);
            DrawLatitudeRing(vh, center, gridR, -45f, gridMin, 0.85f, aa);

            // 3. Continuous Miter-Joined AA Meridians every 45 deg (0 deg North highlighted red)
            for (int lon = 0; lon < 360; lon += 45)
            {
                bool isNorth = lon == 0;
                bool isCard = (lon % 90) == 0;
                DrawMeridian(vh, center, gridR, lon, isNorth ? northCol : (isCard ? gridMaj : gridMin), isNorth ? 1.8f : (isCard ? 1.05f : 0.8f), aa);
            }

            // 4. Seamless Rim-to-Rim AA Horizon Polyline (uses exact same front arc as sky/ground seam!)
            if (horCount >= 2)
                VectorAA.AddPolyline(vh, _polyScratch, horCount, 2.0f, horCol, aa, closed: false, featherEnds: false);

            // 5. Crisp AA Horizon Heading Ticks (every 15 deg, North tick red)
            DrawHorizonTicks(vh, center, gridR, horCol, northCol, aa);

            // 6. Crisp 3-Band AA Outer Bezel Ring (transparent-box safe: zero opaque collar ring!)
            VectorAA.AddCircleOutline(vh, center, radius, CircleSegs, 1.5f, bezelCol, aa);

            // Optional S-Turn Roll Reversal bezel bank-target chevron (12 o'clock = aligned with target roll!)
            if (TrajBankCueValid)
            {
                float bx = Vector3.Dot(TrajBankDorsalDir, Right);
                float by = Vector3.Dot(TrajBankDorsalDir, Dorsal);
                float bMag = Mathf.Sqrt(bx * bx + by * by);
                if (bMag > 0.05f)
                {
                    Vector2 dir = new Vector2(bx / bMag, by / bMag);
                    Vector2 tan = new Vector2(-dir.y, dir.x);
                    Vector2 tip = center + dir * (radius - 6.5f);
                    Vector2 bL = center + dir * (radius - 0.8f) - tan * 4.2f;
                    Vector2 bR = center + dir * (radius - 0.8f) + tan * 4.2f;
                    VectorAA.AddTriangleFilled(vh, tip, bL, bR, TrajBankReversing ? VectorResources.Amber : VectorResources.Ok, aa);
                }
            }

            // 7. AA Attitude Vector Markers (cleanly bounded inside NavBall rim!)
            if (Prograde.Valid)   DrawMarker(vh, center, radius, Prograde.WorldDir,   0, VectorResources.Ok, false, aa);
            if (Retrograde.Valid) DrawMarker(vh, center, radius, Retrograde.WorldDir, 1, VectorResources.Ok, false, aa);
            if (Normal.Valid)     DrawMarker(vh, center, radius, Normal.WorldDir,     2, VectorResources.Normal, false, aa);
            if (AntiNormal.Valid) DrawMarker(vh, center, radius, AntiNormal.WorldDir, 3, VectorResources.Normal, false, aa);
            if (RadialOut.Valid)  DrawMarker(vh, center, radius, RadialOut.WorldDir,  4, VectorResources.Radial, false, aa);
            if (RadialIn.Valid)   DrawMarker(vh, center, radius, RadialIn.WorldDir,   4, VectorResources.Radial, false, aa);
            if (Target.Valid)     DrawMarker(vh, center, radius, Target.WorldDir,     5, VectorResources.TargetPink, false, aa);
            if (AntiTarget.Valid) DrawMarker(vh, center, radius, AntiTarget.WorldDir, 5, VectorResources.TargetPink, false, aa);
            if (Maneuver.Valid)      DrawMarker(vh, center, radius, Maneuver.WorldDir,      6, VectorResources.Amber, true, aa);
            if (PlanGhost.Valid)     DrawMarker(vh, center, radius, PlanGhost.WorldDir,     7, VectorResources.Accent, true, aa);
            if (TrajPlanned.Valid && TrajCorrected.Valid)
                DrawSteeringLeash(vh, center, radius, TrajPlanned.WorldDir, TrajCorrected.WorldDir, aa);
            if (TrajPlanned.Valid)   DrawMarker(vh, center, radius, TrajPlanned.WorldDir,   8, new Color(0.722f, 0.761f, 0.816f, 0.85f), false, aa);
            if (TrajCorrected.Valid) DrawMarker(vh, center, radius, TrajCorrected.WorldDir, 9, VectorResources.Ok, true, aa);

            // 8. Center Fixed Aircraft Reticle (Single miter-joined AA chevron + AA center dot)
            Color retCol = Theme == NavBallTheme.AvionicsMono ? VectorResources.Ok : VectorResources.Amber;
            _curveScratch[0] = center + new Vector2(-18f, 0f);
            _curveScratch[1] = center + new Vector2(-6f,  0f);
            _curveScratch[2] = center + new Vector2(0f,  -5f);
            _curveScratch[3] = center + new Vector2(6f,   0f);
            _curveScratch[4] = center + new Vector2(18f,  0f);
            VectorAA.AddPolyline(vh, _curveScratch, 5, 2.3f, retCol, aa, closed: false, featherEnds: true);
            VectorAA.AddCircleFilled(vh, center, 2.1f, 16, retCol, aa);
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

        private int DrawExactHemispheres(VertexHelper vh, Vector2 c, float r, Color skyCol, Color gndCol, float aa)
        {
            float upDotNose = Vector3.Dot(Up, Nose);

            // Pure zenith or nadir edge cases (horizon sits entirely on rim)
            if (upDotNose >= 0.9995f)
            {
                VectorAA.AddCircleFilled(vh, c, r, CircleSegs, skyCol, aa);
                return 0;
            }
            if (upDotNose <= -0.9995f)
            {
                VectorAA.AddCircleFilled(vh, c, r, CircleSegs, gndCol, aa);
                return 0;
            }

            // Always paint the solid interior disk (rIn) with the MINORITY hemisphere color,
            // overlay the strictly CONVEX MAJORITY hemisphere fan (rIn), then emit two non-overlapping
            // 180-deg AA outer feather fringes (rIn -> rOut) so the 360-deg silhouette is glass-smooth on ANY background!
            bool skyIsMajority = upDotNose >= 0f;
            Color minorityCol = skyIsMajority ? gndCol : skyCol;
            Color majorityCol = skyIsMajority ? skyCol : gndCol;

            float rIn = Mathf.Max(4f, r - aa * 0.5f);
            float rOut = r + aa * 0.5f;

            AddSolidDisk(vh, c, rIn, CircleSegs, minorityCol);

            int horCount = ComputeFrontHorizonArc(c, rIn);
            if (horCount < 2) return 0;

            int totalCount = horCount;
            Vector2 last = _polyScratch[horCount - 1] - c;
            float aStart = Mathf.Atan2(last.y, last.x);

            // Pick the rim semicircle (+PI CCW vs -PI CW) facing the majority pole
            Vector3 majPole = ProjectWorld(skyIsMajority ? Up : -Up);
            float midCCW = aStart + Mathf.PI * 0.5f;
            float dotMaj = Mathf.Cos(midCCW) * majPole.x + Mathf.Sin(midCCW) * majPole.y;
            float sweep = dotMaj >= 0f ? Mathf.PI : -Mathf.PI;

            for (int i = 1; i < RimSteps; i++)
            {
                float ang = aStart + sweep * (i / (float)RimSteps);
                _polyScratch[totalCount++] = c + new Vector2(Mathf.Cos(ang) * rIn, Mathf.Sin(ang) * rIn);
            }

            // Guaranteed strictly interior fan pivot for any 3D rotation (even at exact pitch = 0 deg!)
            Vector2 fanPivot = c + new Vector2(majPole.x, majPole.y) * (rIn * 0.35f);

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

            // Non-overlapping 1px radial AA outer feather for each hemisphere semicircle (0.08px sagitta tuck)
            float rFeatherIn = rIn - 0.08f;
            AddRimFeatherArc(vh, c, rFeatherIn, rOut, aStart, sweep, RimSteps, majorityCol);
            AddRimFeatherArc(vh, c, rFeatherIn, rOut, aStart + sweep, sweep, RimSteps, minorityCol);

            return horCount;
        }

        private static void AddRimFeatherArc(VertexHelper vh, Vector2 c, float rIn, float rOut, float startRad, float sweepRad, int segs, Color col)
        {
            Color32 cIn = col;
            Color32 cOut = new Color32(cIn.r, cIn.g, cIn.b, 0);
            int bi = vh.currentVertCount;
            for (int i = 0; i <= segs; i++)
            {
                float a = startRad + sweepRad * (i / (float)segs);
                float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                vh.AddVert(new Vector3(c.x + ca * rIn,  c.y + sa * rIn,  0f), cIn,  Vector2.zero);
                vh.AddVert(new Vector3(c.x + ca * rOut, c.y + sa * rOut, 0f), cOut, Vector2.zero);
            }
            for (int i = 0; i < segs; i++)
            {
                int i0 = bi + i * 2;
                int j0 = i0 + 2;
                vh.AddTriangle(i0, i0 + 1, j0 + 1);
                vh.AddTriangle(i0, j0 + 1, j0);
            }
        }

        private void DrawHorizonTicks(VertexHelper vh, Vector2 c, float r, Color horCol, Color northCol, float aa)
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
                    VectorAA.AddLine(vh,
                        c + new Vector2(p0.x * r, p0.y * r),
                        c + new Vector2(p1.x * r, p1.y * r),
                        isCard ? 1.6f : 1.0f, col, aa);
                }
            }
        }

        private static Vector2 ToDisk(Vector2 c, float r, Vector3 p)
        {
            Vector2 v = new Vector2(p.x, p.y);
            if (v.sqrMagnitude > 1f) v.Normalize();
            return c + v * r;
        }

        private void PushCurvePoint(ref int count, Vector2 pt, bool forceEndpoint = false)
        {
            if (count == 0)
            {
                _curveScratch[count++] = pt;
                return;
            }
            if ((pt - _curveScratch[count - 1]).sqrMagnitude >= 0.04f)
            {
                if (count < _curveScratch.Length)
                    _curveScratch[count++] = pt;
            }
            else if (forceEndpoint)
            {
                _curveScratch[count - 1] = pt;
            }
        }

        private void DrawLatitudeRing(VertexHelper vh, Vector2 c, float r, float latDeg, Color col, float width, float aa)
        {
            int firstBack = -1;
            for (int i = 0; i < LatSegs; i++)
            {
                Vector3 p = ProjectWorld(SurfaceDir(latDeg, i * (360f / LatSegs)));
                _projScratch[i] = p;
                if (firstBack < 0 && p.z <= 0f) firstBack = i;
            }

            // Entire ring lies on the visible front hemisphere -> single seamless closed AA loop
            if (firstBack < 0)
            {
                int count = 0;
                for (int i = 0; i < LatSegs; i++)
                    PushCurvePoint(ref count, ToDisk(c, r, _projScratch[i]));
                if (count >= 3)
                    VectorAA.AddPolyline(vh, _curveScratch, count, width, col, aa, closed: true, featherEnds: false);
                return;
            }

            // Start from a back-hemisphere vertex so the visible arc is collected as ONE unbroken polyline
            Vector3 prev = _projScratch[firstBack];
            int runCount = 0;
            for (int step = 1; step <= LatSegs; step++)
            {
                Vector3 cur = _projScratch[(firstBack + step) % LatSegs];
                if (prev.z <= 0f && cur.z > 0f)
                {
                    float t = -prev.z / (cur.z - prev.z);
                    runCount = 0;
                    PushCurvePoint(ref runCount, ToDisk(c, r, Vector3.Lerp(prev, cur, t)));
                    PushCurvePoint(ref runCount, ToDisk(c, r, cur));
                }
                else if (prev.z > 0f && cur.z > 0f)
                {
                    PushCurvePoint(ref runCount, ToDisk(c, r, cur));
                }
                else if (prev.z > 0f && cur.z <= 0f)
                {
                    float t = prev.z / (prev.z - cur.z);
                    PushCurvePoint(ref runCount, ToDisk(c, r, Vector3.Lerp(prev, cur, t)), forceEndpoint: true);
                    if (runCount >= 2)
                        VectorAA.AddPolyline(vh, _curveScratch, runCount, width, col, aa, closed: false, featherEnds: false);
                    runCount = 0;
                }
                prev = cur;
            }

            if (runCount >= 2)
                VectorAA.AddPolyline(vh, _curveScratch, runCount, width, col, aa, closed: false, featherEnds: false);
        }

        private void DrawMeridian(VertexHelper vh, Vector2 c, float r, float lonDeg, Color col, float width, float aa)
        {
            Vector3 prev = ProjectWorld(SurfaceDir(-82f, lonDeg));
            int runCount = 0;
            if (prev.z > 0f)
                PushCurvePoint(ref runCount, ToDisk(c, r, prev));

            for (int i = 1; i <= MeridianSegs; i++)
            {
                float lat = Mathf.Lerp(-82f, 82f, i / (float)MeridianSegs);
                Vector3 cur = ProjectWorld(SurfaceDir(lat, lonDeg));

                if (prev.z <= 0f && cur.z > 0f)
                {
                    float t = -prev.z / (cur.z - prev.z);
                    runCount = 0;
                    PushCurvePoint(ref runCount, ToDisk(c, r, Vector3.Lerp(prev, cur, t)));
                    PushCurvePoint(ref runCount, ToDisk(c, r, cur));
                }
                else if (prev.z > 0f && cur.z > 0f)
                {
                    PushCurvePoint(ref runCount, ToDisk(c, r, cur));
                }
                else if (prev.z > 0f && cur.z <= 0f)
                {
                    float t = prev.z / (prev.z - cur.z);
                    PushCurvePoint(ref runCount, ToDisk(c, r, Vector3.Lerp(prev, cur, t)), forceEndpoint: true);
                    if (runCount >= 2)
                        VectorAA.AddPolyline(vh, _curveScratch, runCount, width, col, aa, closed: false, featherEnds: true);
                    runCount = 0;
                }
                prev = cur;
            }

            if (runCount >= 2)
                VectorAA.AddPolyline(vh, _curveScratch, runCount, width, col, aa, closed: false, featherEnds: true);
        }

        private void DrawSteeringLeash(VertexHelper vh, Vector2 c, float r, Vector3 plannedDir, Vector3 correctedDir, float aa)
        {
            Vector3 p0 = ProjectWorld(plannedDir.normalized);
            Vector3 p1 = ProjectWorld(correctedDir.normalized);
            if (p0.z <= 0.05f || p1.z <= 0.05f) return;
            float markerScale = r - 7f;
            Vector2 m0 = c + new Vector2(p0.x * markerScale, p0.y * markerScale);
            Vector2 m1 = c + new Vector2(p1.x * markerScale, p1.y * markerScale);
            if ((m1 - m0).sqrMagnitude < 9f) return;
            float fade = Mathf.Clamp01((Mathf.Min(p0.z, p1.z) - 0.05f) / 0.20f);
            Color leashCol = new Color(VectorResources.Ok.r, VectorResources.Ok.g, VectorResources.Ok.b, 0.68f * fade);
            VectorAA.AddLine(vh, m0, m1, 1.35f, leashCol, aa);
        }

        private void DrawMarker(VertexHelper vh, Vector2 c, float r, Vector3 worldDir, int kind, Color col, bool clampEdge, float aa)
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
                VectorAA.AddTriangleFilled(vh, tip, tip - dir2 * 7f + perp * 4f, tip - dir2 * 7f - perp * 4f, col, aa);
                return;
            }

            // Keep markers cleanly inside bezel rim (never poke outside the circle!)
            float markerScale = r - 7f;
            Vector2 m = c + new Vector2(p.x * markerScale, p.y * markerScale);
            if (p.z < 0.25f) col.a *= Mathf.Clamp01((p.z - 0.05f) / 0.20f);

            switch (kind)
            {
                case 0: // Prograde
                    VectorAA.AddCircleOutline(vh, m, 5.5f, 24, 1.8f, col, aa);
                    VectorAA.AddLine(vh, m + new Vector2(-9f, 0f), m + new Vector2(-5.5f, 0f), 1.8f, col, aa);
                    VectorAA.AddLine(vh, m + new Vector2(5.5f, 0f), m + new Vector2(9f, 0f), 1.8f, col, aa);
                    VectorAA.AddLine(vh, m + new Vector2(0f, 5.5f), m + new Vector2(0f, 9f), 1.8f, col, aa);
                    VectorAA.AddCircleFilled(vh, m, 1.5f, 14, col, aa);
                    break;
                case 1: // Retrograde
                    VectorAA.AddCircleOutline(vh, m, 5.5f, 24, 1.8f, col, aa);
                    VectorAA.AddLine(vh, m + new Vector2(-4f, -4f), m + new Vector2(4f, 4f), 1.6f, col, aa);
                    VectorAA.AddLine(vh, m + new Vector2(-4f, 4f), m + new Vector2(4f, -4f), 1.6f, col, aa);
                    break;
                case 2: // Normal+ (crisp closed miter-joined triangle)
                    _curveScratch[0] = m + new Vector2(0f,   6.5f);
                    _curveScratch[1] = m + new Vector2(6f,  -4.5f);
                    _curveScratch[2] = m + new Vector2(-6f, -4.5f);
                    VectorAA.AddPolyline(vh, _curveScratch, 3, 1.8f, col, aa, closed: true, featherEnds: false);
                    break;
                case 3: // AntiNormal (crisp closed miter-joined triangle)
                    _curveScratch[0] = m + new Vector2(0f,  -6.5f);
                    _curveScratch[1] = m + new Vector2(6f,   4.5f);
                    _curveScratch[2] = m + new Vector2(-6f,  4.5f);
                    VectorAA.AddPolyline(vh, _curveScratch, 3, 1.8f, col, aa, closed: true, featherEnds: false);
                    break;
                case 4: // Radial
                    VectorAA.AddCircleOutline(vh, m, 5f, 24, 1.8f, col, aa);
                    VectorAA.AddLine(vh, m + new Vector2(3.5f, 3.5f), m + new Vector2(7f, 7f), 1.6f, col, aa);
                    VectorAA.AddLine(vh, m + new Vector2(-3.5f, 3.5f), m + new Vector2(-7f, 7f), 1.6f, col, aa);
                    VectorAA.AddLine(vh, m + new Vector2(3.5f, -3.5f), m + new Vector2(7f, -7f), 1.6f, col, aa);
                    VectorAA.AddLine(vh, m + new Vector2(-3.5f, -3.5f), m + new Vector2(-7f, -7f), 1.6f, col, aa);
                    break;
                case 5: // Target
                    VectorAA.AddCircleOutline(vh, m, 5.5f, 24, 1.8f, col, aa);
                    VectorAA.AddCircleFilled(vh, m, 1.6f, 14, col, aa);
                    break;
                case 6: // Maneuver Node (amber 3-prong)
                    VectorAA.AddCircleOutline(vh, m, 6f, 24, 1.9f, col, aa);
                    VectorAA.AddLine(vh, m + new Vector2(0f, 3.5f), m + new Vector2(0f, 9.5f), 1.9f, col, aa);
                    VectorAA.AddLine(vh, m + new Vector2(-3f, -2f), m + new Vector2(-8f, -5.5f), 1.9f, col, aa);
                    VectorAA.AddLine(vh, m + new Vector2(3f, -2f), m + new Vector2(8f, -5.5f), 1.9f, col, aa);
                    break;
                case 7: // PLAN Ghost Target Reticle (cyan crosshair)
                    VectorAA.AddCircleOutline(vh, m, 7.5f, 28, 1.6f, col, aa);
                    VectorAA.AddLine(vh, m + new Vector2(-11f, 0f), m + new Vector2(-5.5f, 0f), 1.6f, col, aa);
                    VectorAA.AddLine(vh, m + new Vector2(5.5f, 0f), m + new Vector2(11f, 0f), 1.6f, col, aa);
                    VectorAA.AddLine(vh, m + new Vector2(0f, -11f), m + new Vector2(0f, -5.5f), 1.6f, col, aa);
                    VectorAA.AddLine(vh, m + new Vector2(0f, 5.5f), m + new Vector2(0f, 11f), 1.6f, col, aa);
                    break;
                case 8: // Trajectories Planned Entry Reference (crisp hollow diamond)
                    _curveScratch[0] = m + new Vector2(0f,   6.0f);
                    _curveScratch[1] = m + new Vector2(6.0f, 0f);
                    _curveScratch[2] = m + new Vector2(0f,  -6.0f);
                    _curveScratch[3] = m + new Vector2(-6.0f, 0f);
                    VectorAA.AddPolyline(vh, _curveScratch, 4, 1.5f, col, aa, closed: true, featherEnds: false);
                    break;
                case 9: // Trajectories Corrected Entry Guidance (emerald square bracket + center cross)
                    _curveScratch[0] = m + new Vector2(-5.5f,  5.5f);
                    _curveScratch[1] = m + new Vector2( 5.5f,  5.5f);
                    _curveScratch[2] = m + new Vector2( 5.5f, -5.5f);
                    _curveScratch[3] = m + new Vector2(-5.5f, -5.5f);
                    VectorAA.AddPolyline(vh, _curveScratch, 4, 1.7f, col, aa, closed: true, featherEnds: false);
                    VectorAA.AddLine(vh, m + new Vector2(-9f, 0f), m + new Vector2(-5.5f, 0f), 1.6f, col, aa);
                    VectorAA.AddLine(vh, m + new Vector2(5.5f, 0f), m + new Vector2(9f, 0f), 1.6f, col, aa);
                    VectorAA.AddLine(vh, m + new Vector2(0f, -9f), m + new Vector2(0f, -5.5f), 1.6f, col, aa);
                    VectorAA.AddLine(vh, m + new Vector2(0f, 5.5f), m + new Vector2(0f, 9f), 1.6f, col, aa);
                    VectorAA.AddCircleFilled(vh, m, 1.5f, 12, col, aa);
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

        private static void AddSolidDisk(VertexHelper vh, Vector2 c, float r, int segs, Color col)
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
    }
}
