using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Map;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;
using UnityEngine;

namespace ProceduralGalaxies.GalaxyMap
{
    /// <summary>
    /// The galactic centre on the galaxy map (docs/deep-sky-plan.md step 8): one fixed supermassive black hole at the
    /// galaxy's middle. It is in no sector's photometry, so the rules that mark generated black holes never see it; like
    /// home's star it is marked at every view width instead, with its name while the view is wide, and it can be picked,
    /// flown into and loaded like any other system.
    /// </summary>
    internal sealed partial class GalaxyMapMode
    {
        private Vbid centreId;
        private RegionMap centreRegions;
        private static readonly Color CentreLabelColor = new Color(0.78f, 0.7f, 0.92f, 0.95f);

        /// <summary>The marker is picked within this many pixels, ahead of the bright core's stars around it.</summary>
        private const float CentrePickRadiusPx = 7;

        private Vbid CentreId => worker == null ? null : centreId ?? (centreId = GalacticCentre.Id(worker.Generator.Seed));

        private string CentreName()
        {
            if (worker == null) return "";
            if (centreRegions == null) centreRegions = new RegionMap(worker.Generator.Seed, view.Parameters);
            return GalacticCentre.Name(centreRegions);
        }

        /// <summary>The centre's marker, first in the list, unless the shown system's own marker already stands for it.</summary>
        private void AddCentreMarker(MapCameraSnapshot s, List<MapDarkMarker> list)
        {
            Vbid id = CentreId;
            if (id == null || list.Exists(m => id.Equals(m.Id))) return;
            GalaxyPosition at = GalacticCentre.Position();
            if (!s.Project(at, out double x, out double y, out double depth)) return;
            if (x < -20 || y < -20 || x > s.ScreenWidthPx + 20 || y > s.ScreenHeightPx + 20) return;
            list.Insert(0, new MapDarkMarker(id, at, x, y, depth, Math.Max(depth, 0)));
            if (list.Count > GalaxyMapHud.MaxDarkMarkers) list.RemoveRange(GalaxyMapHud.MaxDarkMarkers, list.Count - GalaxyMapHud.MaxDarkMarkers);
        }

        /// <summary>The centre's marker when the cursor is on it (it wins over the core's stars around it).</summary>
        private MapDarkMarker? PickCentre(MapCameraSnapshot s, Vector2 at)
        {
            Vbid id = CentreId;
            if (id == null) return null;
            GalaxyPosition p = GalacticCentre.Position();
            if (!s.Project(p, out double x, out double y, out double depth)) return null;
            double d = Math.Sqrt((x - at.x) * (x - at.x) + (y - at.y) * (y - at.y));
            return d <= CentrePickRadiusPx ? new MapDarkMarker(id, p, x, y, depth, Math.Max(depth, 0)) : (MapDarkMarker?)null;
        }

        /// <summary>The centre as a candidate for the system view near <paramref name="at"/> (<c>NearestStar</c>).</summary>
        private void NearestCentre(GalaxyPosition at, ref Vbid best, ref double bestD)
        {
            Vbid id = CentreId;
            if (id == null) return;
            double d = at.DistanceLy(GalacticCentre.Position(), view.Parameters);
            if (d < bestD) { bestD = d; best = id; }
        }

        /// <summary>The centre's name beside its marker while the view is wider than a system and narrower than the region names.</summary>
        private void AddCentreLabel(List<(string, GalaxyPosition, Color)> list, double widthLy)
        {
            if (widthLy <= 30 || widthLy >= 25000 || worker == null) return;
            // UI-VERIFY: four spaces clear the 12 px marker the label starts on.
            list.Add(("    " + CentreName(), GalacticCentre.Position(), CentreLabelColor));
        }

        private StarRecordInfo DescribeCentre()
        {
            GalaxyPosition at = GalacticCentre.Position();
            return new StarRecordInfo
            {
                Name = CentreName(),
                Class = "Black hole",
                Remnant = "supermassive black hole",
                Position = at,
                DistanceLy = HerePosition().DistanceLy(at, view.Parameters),
            };
        }
    }
}
