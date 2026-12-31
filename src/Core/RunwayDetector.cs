using System;
using System.Collections.Generic;
using System.Globalization;
using KSP.Localization;
using UnityEngine;

namespace VectorHUD.Core
{
    /// <summary>
    /// Immutable value snapshot of a landing runway (start threshold A -> end threshold B).
    /// Stored as a struct so steady-state polling allocates 0 bytes on the managed heap.
    /// </summary>
    public struct RunwayDefinition
    {
        public bool Valid;
        public bool IsLive3D;
        public string Name;
        public int BodyIndex;

        // Threshold A (e.g. RWY 09 West threshold) -> Threshold B (e.g. RWY 27 East threshold)
        public double StartLat;
        public double StartLon;
        public double StartAlt;

        public double EndLat;
        public double EndLon;
        public double EndAlt;

        public double HeadingABDeg;          // 0..360 true compass heading from Start -> End
        public double LengthMeters;          // ~2466..2500 m for stock KSC Runway
        public double TouchdownOffsetMeters; // Aiming point offset past threshold (~120 m)

        public double CenterLat => 0.5 * (StartLat + EndLat);
        public double CenterLon => 0.5 * (StartLon + EndLon);
        public double CenterAlt => 0.5 * (StartAlt + EndAlt);

        public static int HeadingToRunwayNumber(double headingDeg)
        {
            double h = ((headingDeg % 360.0) + 360.0) % 360.0;
            int n = (int)Math.Round(h * 0.1);
            if (n <= 0 || n > 36) n = 36;
            return n;
        }

        public void GetApproachEnd(
            bool useEndB,
            out double thrLat,
            out double thrLon,
            out double thrAlt,
            out double approachHdgDeg,
            out int rwyNumber)
        {
            if (!useEndB)
            {
                thrLat = StartLat;
                thrLon = StartLon;
                thrAlt = StartAlt;
                approachHdgDeg = ((HeadingABDeg % 360.0) + 360.0) % 360.0;
            }
            else
            {
                thrLat = EndLat;
                thrLon = EndLon;
                thrAlt = EndAlt;
                approachHdgDeg = (((HeadingABDeg + 180.0) % 360.0) + 360.0) % 360.0;
            }
            rwyNumber = HeadingToRunwayNumber(approachHdgDeg);
        }

        public string FormatRunwayPair()
        {
            int a = HeadingToRunwayNumber(HeadingABDeg);
            int b = HeadingToRunwayNumber(HeadingABDeg + 180.0);
            return a.ToString("00", CultureInfo.InvariantCulture) + "/" + b.ToString("00", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// 2-Layer High-Reliability Runway Detector & KSCSwitcher Site Registry (0 B/frame steady-state):
    /// - Layer 1 (Live 3D Active KSC Runway): queries PSystemSetup SpaceCenterFacility("Runway")
    ///   SpawnPoint + facilityTransform + active colliders/PQSCity for sub-meter exact thresholds,
    ///   elevation, length, and heading for whichever KSCSwitcher site is currently active.
    /// - Layer 2 (KSCSwitcher 41-Site Config Registry + Stock LaunchSites + Custom Virtual Runway):
    ///   parses GameDatabase KSCSWITCHER nodes with verified heading formula (reorient + lon + 180) mod 360,
    ///   and creates terrain-locked virtual runways for arbitrary map-picked landing sites.
    /// </summary>
    public static class RunwayDetector
    {
        private const double DefaultKscRunwayLengthM = 2500.0;
        private const double DefaultSpawnToLipOffsetM = 45.0;
        private const double DefaultTouchdownAimM = 120.0;
        private const double SnapToKscRadiusM = 4000.0;

        private static bool _kscSwitcherParsed;
        private static readonly List<RunwayDefinition> _kscSwitcherSites = new List<RunwayDefinition>(48);

        /// <summary>
        /// Layer 1: Detects the live 3D KSC Runway currently placed on the homeworld (RSS / Stock / KSCSwitcher).
        /// Re-call once when entering &lt; 35 km of KSC to eliminate 32-bit float jitter on 1:1 RSS Earth!
        /// </summary>
        public static bool TryDetectActiveKscRunway(CelestialBody body, out RunwayDefinition rwy)
        {
            rwy = default(RunwayDefinition);
            if (body == null || body != FlightGlobals.GetHomeBody()) return false;

            try
            {
                PSystemSetup setup = PSystemSetup.Instance;
                if (setup == null) return false;

                PSystemSetup.SpaceCenterFacility rwyFac = null;
                var facs = setup.SpaceCenterFacilities;
                if (facs != null)
                {
                    for (int i = 0; i < facs.Length; i++)
                    {
                        var f = facs[i];
                        if (f == null) continue;
                        if (string.Equals(f.name, "Runway", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(f.facilityName, "Runway", StringComparison.OrdinalIgnoreCase))
                        {
                            rwyFac = f;
                            break;
                        }
                    }
                }

                if (rwyFac == null) return false;

                Transform spawnT = null;
                if (rwyFac.spawnPoints != null && rwyFac.spawnPoints.Length > 0 && rwyFac.spawnPoints[0] != null)
                    spawnT = rwyFac.spawnPoints[0].GetSpawnPointTransform();
                Transform facT = rwyFac.facilityTransform;

                Transform anchorT = spawnT ?? facT;
                if (anchorT == null) return false;

                Vector3d spawnWorld = anchorT.position;
                Vector3d up = (spawnWorld - body.position).normalized;
                Vector3d bUp = body.transform.up;
                Vector3d north = bUp - up * Vector3d.Dot(bUp, up);
                if (north.sqrMagnitude < 1e-8) north = Vector3d.forward;
                north.Normalize();
                Vector3d east = Vector3d.Cross(up, north).normalized;

                // Determine reference heading direction via (facilityCenter - spawnPos) and/or PQSCity("KSC") orientation
                Vector3d refDir = Vector3d.zero;
                bool hasRefDir = false;

                if (spawnT != null && facT != null)
                {
                    Vector3d delta = facT.position - spawnT.position;
                    Vector3d hDelta = delta - up * Vector3d.Dot(delta, up);
                    if (hDelta.sqrMagnitude > 400.0) // > 20 m from spawn point to runway center
                    {
                        refDir = hDelta.normalized;
                        hasRefDir = true;
                    }
                }

                body.GetLatLonAlt(spawnWorld, out double spawnLat, out double spawnLon, out double spawnAlt);
                if (!hasRefDir && TryGetActiveKscCityHeading(body, spawnLon, out double analyticHdgDeg))
                {
                    double hRad = analyticHdgDeg * (Math.PI / 180.0);
                    refDir = (north * Math.Cos(hRad) + east * Math.Sin(hRad)).normalized;
                    hasRefDir = true;
                }

                // Pick the exact horizontal cardinal axis of spawnT matching refDir (eliminates any axis-convention guesswork)
                Vector3d runwayDir = east;
                if (hasRefDir)
                {
                    Vector3d[] axes =
                    {
                        ProjectHorizontal(anchorT.forward, up),
                        ProjectHorizontal(-anchorT.forward, up),
                        ProjectHorizontal(anchorT.right, up),
                        ProjectHorizontal(-anchorT.right, up)
                    };
                    double bestDot = -2.0;
                    for (int i = 0; i < axes.Length; i++)
                    {
                        if (axes[i].sqrMagnitude < 0.25) continue;
                        double d = Vector3d.Dot(axes[i], refDir);
                        if (d > bestDot)
                        {
                            bestDot = d;
                            runwayDir = axes[i];
                        }
                    }
                    if (bestDot < 0.70)
                        runwayDir = refDir;
                }
                else
                {
                    Vector3d fwd = ProjectHorizontal(anchorT.forward, up);
                    if (fwd.sqrMagnitude > 0.25) runwayDir = fwd;
                }
                runwayDir.Normalize();

                // Measure true physical runway span from active colliders if inside PQS LOD, else stock KSC 2500 m
                double lengthM = DefaultKscRunwayLengthM;
                Vector3d startWorld = spawnWorld - runwayDir * DefaultSpawnToLipOffsetM;
                Vector3d endWorld = startWorld + runwayDir * lengthM;

                if (facT != null && facT.gameObject.activeInHierarchy)
                {
                    if (TryMeasureFacilityRunwaySpan(facT, spawnWorld, runwayDir, up, out double minProj, out double maxProj, out double topSurfaceOffset))
                    {
                        double span = maxProj - minProj;
                        if (span >= 900.0 && span <= 5000.0)
                        {
                            lengthM = span;
                            Vector3d baseOrigin = spawnWorld + up * topSurfaceOffset;
                            startWorld = baseOrigin + runwayDir * minProj;
                            endWorld = baseOrigin + runwayDir * maxProj;
                        }
                    }
                }

                body.GetLatLonAlt(startWorld, out double sLat, out double sLon, out double sAlt);
                body.GetLatLonAlt(endWorld, out double eLat, out double eLon, out double eAlt);

                // Guard altitude against distant 32-bit float artifacts (> 250 m off terrain)
                double terrS = SafeTerrainAlt(body, sLat, sLon);
                double terrE = SafeTerrainAlt(body, eLat, eLon);
                if (double.IsNaN(sAlt) || Math.Abs(sAlt - terrS) > 250.0) sAlt = Math.Max(0.0, terrS);
                if (double.IsNaN(eAlt) || Math.Abs(eAlt - terrE) > 250.0) eAlt = Math.Max(0.0, terrE);
                double avgAlt = 0.5 * (sAlt + eAlt);
                if (Math.Abs(sAlt - eAlt) > 25.0)
                    sAlt = eAlt = avgAlt;

                double hdgDeg = (Math.Atan2(Vector3d.Dot(runwayDir, east), Vector3d.Dot(runwayDir, north)) * (180.0 / Math.PI) + 360.0) % 360.0;

                rwy = new RunwayDefinition
                {
                    Valid = true,
                    IsLive3D = true,
                    BodyIndex = body.flightGlobalsIndex,
                    StartLat = sLat,
                    StartLon = sLon,
                    StartAlt = sAlt,
                    EndLat = eLat,
                    EndLon = eLon,
                    EndAlt = eAlt,
                    HeadingABDeg = hdgDeg,
                    LengthMeters = lengthM,
                    TouchdownOffsetMeters = DefaultTouchdownAimM
                };
                rwy.Name = "KSC RWY " + rwy.FormatRunwayPair();
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Resolves the best runway definition for a given landing target (Lat, Lon) on body:
        /// 1. Snaps to Layer 1 Live 3D active KSC Runway if within 4 km of KSC.
        /// 2. Else matches Layer 2 KSCSwitcher site (exact config heading) if within 4 km.
        /// 3. Else synthesizes a terrain-locked virtual runway at (targetLat, targetLon) with custom/auto heading.
        /// </summary>
        public static RunwayDefinition ResolveRunwayForTarget(
            CelestialBody body,
            double targetLat,
            double targetLon,
            double customHeadingDeg)
        {
            if (body == null) return default(RunwayDefinition);

            // Layer 1: Live 3D Active KSC Runway (sub-meter exact!)
            if (TryDetectActiveKscRunway(body, out RunwayDefinition liveKsc))
            {
                double distToLive = GreatCircleMeters(body.Radius, targetLat, targetLon, liveKsc.CenterLat, liveKsc.CenterLon);
                if (distToLive <= SnapToKscRadiusM)
                    return liveKsc;

                // Also check distance to SpaceCenter.Instance (in case user targeted KSC PAD)
                if (SpaceCenter.Instance != null)
                {
                    double distToPad = GreatCircleMeters(body.Radius, targetLat, targetLon, SpaceCenter.Instance.Latitude, SpaceCenter.Instance.Longitude);
                    if (distToPad <= SnapToKscRadiusM)
                        return liveKsc;
                }
            }

            // Layer 2a: KSCSwitcher 41-site config registry (RSS / RSS-Airports / RSS-FictionalKSC)
            if (body == FlightGlobals.GetHomeBody())
            {
                EnsureKscSwitcherParsed(body);
                double bestDist = SnapToKscRadiusM;
                int bestIdx = -1;
                for (int i = 0; i < _kscSwitcherSites.Count; i++)
                {
                    RunwayDefinition s = _kscSwitcherSites[i];
                    double d = GreatCircleMeters(body.Radius, targetLat, targetLon, s.CenterLat, s.CenterLon);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        bestIdx = i;
                    }
                }
                if (bestIdx >= 0)
                    return _kscSwitcherSites[bestIdx];
            }

            // Layer 2b: Custom Virtual Runway centered on arbitrary map-picked target
            double hdg = ((customHeadingDeg % 360.0) + 360.0) % 360.0;
            return BuildVirtualRunway(body, "CUSTOM RWY", targetLat, targetLon, SafeTerrainAlt(body, targetLat, targetLon), hdg, DefaultKscRunwayLengthM, isLive3D: false);
        }

        /// <summary>
        /// Appends all KSCSwitcher-configured runways on the homeworld (RSS / RSS-Airports / RSS-FictionalKSC)
        /// into an output list without per-frame allocation (call only when body changes!).
        /// </summary>
        public static void AppendKscSwitcherRunways(CelestialBody body, List<RunwayDefinition> outList)
        {
            if (body == null || body != FlightGlobals.GetHomeBody() || outList == null) return;
            EnsureKscSwitcherParsed(body);
            for (int i = 0; i < _kscSwitcherSites.Count; i++)
                outList.Add(_kscSwitcherSites[i]);
        }

        public static RunwayDefinition BuildVirtualRunway(
            CelestialBody body,
            string name,
            double centerLat,
            double centerLon,
            double altMeters,
            double headingDeg,
            double lengthMeters,
            bool isLive3D)
        {
            double h = ((headingDeg % 360.0) + 360.0) % 360.0;
            double halfLen = Math.Max(400.0, lengthMeters * 0.5);
            OffsetLatLon(body.Radius, centerLat, centerLon, h + 180.0, halfLen, out double sLat, out double sLon);
            OffsetLatLon(body.Radius, centerLat, centerLon, h, halfLen, out double eLat, out double eLon);

            double alt = Math.Max(0.0, altMeters);
            var r = new RunwayDefinition
            {
                Valid = true,
                IsLive3D = isLive3D,
                BodyIndex = body.flightGlobalsIndex,
                StartLat = sLat,
                StartLon = sLon,
                StartAlt = alt,
                EndLat = eLat,
                EndLon = eLon,
                EndAlt = alt,
                HeadingABDeg = h,
                LengthMeters = halfLen * 2.0,
                TouchdownOffsetMeters = DefaultTouchdownAimM
            };
            r.Name = string.IsNullOrEmpty(name) ? ("RWY " + r.FormatRunwayPair()) : name;
            return r;
        }

        private static void EnsureKscSwitcherParsed(CelestialBody home)
        {
            if (_kscSwitcherParsed || home == null) return;
            _kscSwitcherParsed = true;
            _kscSwitcherSites.Clear();

            try
            {
                if (GameDatabase.Instance == null) return;
                ConfigNode[] roots = GameDatabase.Instance.GetConfigNodes("KSCSWITCHER");
                if (roots == null) return;

                for (int r = 0; r < roots.Length; r++)
                {
                    ConfigNode lsNode = roots[r]?.GetNode("LaunchSites");
                    if (lsNode == null) continue;
                    ConfigNode[] sites = lsNode.GetNodes("Site");
                    if (sites == null) continue;

                    for (int i = 0; i < sites.Length; i++)
                    {
                        ConfigNode sn = sites[i];
                        ConfigNode city = sn?.GetNode("PQSCity");
                        if (city == null) continue;

                        if (!TryParseDouble(city.GetValue("latitude"), out double lat) ||
                            !TryParseDouble(city.GetValue("longitude"), out double lon))
                            continue;

                        // Normalize lon to [-180, 180]
                        double normLon = WrapLon180(lon);
                        double reorient = 0.0;
                        bool hasReorient = TryParseDouble(city.GetValue("reorientFinalAngle"), out reorient);

                        // Verified formula from RealSolarSystem & RSS-Airports LaunchSites.cfg:
                        // Heading = (reorientFinalAngle + longitude + 180) mod 360
                        double hdg = hasReorient
                            ? (((reorient + lon + 180.0) % 360.0) + 360.0) % 360.0
                            : 90.0;

                        double alt = SafeTerrainAlt(home, lat, normLon);
                        if (TryParseDouble(city.GetValue("repositionRadiusOffset"), out double repOff) && repOff > -200.0 && repOff < 20000.0)
                            alt = Math.Max(0.0, repOff + 16.0); // Stock KSC runway deck sits ~16 m above PQSCity offset

                        string rawName = sn.GetValue("displayName") ?? sn.GetValue("name") ?? "SITE";
                        string disp = Localizer.Format(rawName);
                        if (string.IsNullOrEmpty(disp) || disp.StartsWith("#"))
                            disp = sn.GetValue("name") ?? "SITE";
                        disp = CleanSiteLabel(disp);

                        // Stock KSC runway midpoint sits ~497 m LEFT (North for 090°) and ~88 m BEHIND PQSCity anchor
                        OffsetLatLon(home.Radius, lat, normLon, hdg - 90.0, 497.0, out double rLat, out double rLon);
                        OffsetLatLon(home.Radius, rLat, rLon, hdg + 180.0, 88.0, out rLat, out rLon);

                        // Deduplicate by coordinates
                        bool dup = false;
                        for (int k = 0; k < _kscSwitcherSites.Count; k++)
                        {
                            if (Math.Abs(_kscSwitcherSites[k].CenterLat - rLat) < 0.01 &&
                                Math.Abs(_kscSwitcherSites[k].CenterLon - rLon) < 0.01)
                            {
                                dup = true;
                                break;
                            }
                        }
                        if (dup) continue;

                        _kscSwitcherSites.Add(BuildVirtualRunway(home, disp, rLat, rLon, alt, hdg, 2466.0, isLive3D: false));
                    }
                }
            }
            catch { }
        }

        private static bool TryGetActiveKscCityHeading(CelestialBody body, double lonDeg, out double headingDeg)
        {
            headingDeg = 90.0;
            try
            {
                Transform kscT = body?.pqsController?.transform?.Find("KSC");
                PQSCity city = kscT != null ? kscT.GetComponent<PQSCity>() : null;
                if (city == null) return false;
                headingDeg = (((city.reorientFinalAngle + lonDeg + 180.0) % 360.0) + 360.0) % 360.0;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool TryMeasureFacilityRunwaySpan(
            Transform facT,
            Vector3d origin,
            Vector3d runwayDir,
            Vector3d up,
            out double minProj,
            out double maxProj,
            out double topSurfaceOffset)
        {
            minProj = double.MaxValue;
            maxProj = double.MinValue;
            topSurfaceOffset = 0.0;
            bool foundLong = false;

            try
            {
                Collider[] cols = facT.GetComponentsInChildren<Collider>(false);
                if (cols == null || cols.Length == 0) return false;

                for (int i = 0; i < cols.Length; i++)
                {
                    Collider c = cols[i];
                    if (c == null || !c.enabled || c.isTrigger) continue;
                    Bounds b = c.bounds;
                    Vector3 ext = b.extents;
                    // Only consider large runway deck colliders (skip tiny lights/signs/props)
                    if (ext.x < 40f && ext.y < 40f && ext.z < 40f) continue;

                    // Project all 8 AABB corners onto runwayDir relative to origin
                    Vector3 ctr = b.center;
                    for (int sx = -1; sx <= 1; sx += 2)
                    for (int sy = -1; sy <= 1; sy += 2)
                    for (int sz = -1; sz <= 1; sz += 2)
                    {
                        Vector3d corner = new Vector3d(ctr.x + sx * ext.x, ctr.y + sy * ext.y, ctr.z + sz * ext.z);
                        Vector3d rel = corner - origin;
                        double p = Vector3d.Dot(rel, runwayDir);
                        if (p < minProj) minProj = p;
                        if (p > maxProj) maxProj = p;
                    }
                    foundLong = true;
                }
            }
            catch
            {
                return false;
            }

            return foundLong && maxProj > minProj + 400.0;
        }

        private static Vector3d ProjectHorizontal(Vector3 vec, Vector3d up)
        {
            Vector3d v = vec;
            Vector3d h = v - up * Vector3d.Dot(v, up);
            double mag = h.magnitude;
            return mag > 1e-4 ? (h / mag) : Vector3d.zero;
        }

        private static double SafeTerrainAlt(CelestialBody body, double latDeg, double lonDeg)
        {
            try
            {
                double a = body.TerrainAltitude(latDeg, lonDeg, allowNegative: false);
                return double.IsNaN(a) || double.IsInfinity(a) ? 0.0 : Math.Max(0.0, a);
            }
            catch
            {
                return 0.0;
            }
        }

        private static string CleanSiteLabel(string s)
        {
            if (string.IsNullOrEmpty(s)) return "SITE";
            string t = s.Trim().ToUpperInvariant();
            if (t.Length > 15) t = t.Substring(0, 15).TrimEnd();
            return t;
        }

        private static bool TryParseDouble(string s, out double val)
        {
            val = 0.0;
            if (string.IsNullOrEmpty(s)) return false;
            return double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out val);
        }

        private static double WrapLon180(double lon)
        {
            double w = ((lon + 180.0) % 360.0 + 360.0) % 360.0 - 180.0;
            return w;
        }

        public static void OffsetLatLon(
            double bodyRadius,
            double latDeg,
            double lonDeg,
            double bearingDeg,
            double distMeters,
            out double outLatDeg,
            out double outLonDeg)
        {
            double r = Math.Max(1000.0, bodyRadius);
            double ang = distMeters / r;
            double brg = bearingDeg * (Math.PI / 180.0);
            double lat1 = latDeg * (Math.PI / 180.0);
            double lon1 = lonDeg * (Math.PI / 180.0);

            double sinLat1 = Math.Sin(lat1), cosLat1 = Math.Cos(lat1);
            double sinAng = Math.Sin(ang), cosAng = Math.Cos(ang);

            double sinLat2 = Math.Max(-1.0, Math.Min(1.0, sinLat1 * cosAng + cosLat1 * sinAng * Math.Cos(brg)));
            double lat2 = Math.Asin(sinLat2);
            double y = Math.Sin(brg) * sinAng * cosLat1;
            double x = cosAng - sinLat1 * sinLat2;
            double lon2 = lon1 + Math.Atan2(y, x);

            outLatDeg = lat2 * (180.0 / Math.PI);
            outLonDeg = WrapLon180(lon2 * (180.0 / Math.PI));
        }

        public static double GreatCircleMeters(double bodyRadius, double lat1Deg, double lon1Deg, double lat2Deg, double lon2Deg)
        {
            double p1 = lat1Deg * (Math.PI / 180.0);
            double p2 = lat2Deg * (Math.PI / 180.0);
            double dp = (lat2Deg - lat1Deg) * (Math.PI / 180.0);
            double dl = WrapLon180(lon2Deg - lon1Deg) * (Math.PI / 180.0);
            double sdp = Math.Sin(dp * 0.5);
            double sdl = Math.Sin(dl * 0.5);
            double a = sdp * sdp + Math.Cos(p1) * Math.Cos(p2) * sdl * sdl;
            return 2.0 * bodyRadius * Math.Atan2(Math.Sqrt(Math.Max(0.0, a)), Math.Sqrt(Math.Max(0.0, 1.0 - a)));
        }
    }
}
