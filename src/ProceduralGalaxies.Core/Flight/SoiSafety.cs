using System;
using System.Collections.Generic;
using System.Globalization;

namespace ProceduralGalaxies.Core.Flight
{
    /// <summary>Two shown stars whose spheres of influence would meet.</summary>
    public readonly struct SoiConflict
    {
        public SoiConflict(LayoutStar a, LayoutStar b, double distanceM)
        {
            A = a;
            B = b;
            DistanceM = distanceM;
        }

        public LayoutStar A { get; }
        public LayoutStar B { get; }
        public double DistanceM { get; }

        /// <summary>Plain reason for the refusal (UI copy: plain and direct).</summary>
        public string Reason(string nameA, string nameB) =>
            nameA + " and " + nameB + " are " + (DistanceM / FlightConstants.MetresPerLy).ToString("0.####", CultureInfo.InvariantCulture) +
            " ly apart, so their spheres of influence would overlap. Load one of them at a time.";
    }

    /// <summary>
    /// FD20: two stars may be shown together only if their SOIs do not meet (distance ≥ SOI_a + SOI_b). At real spacing
    /// this should never fire: star positions are stored to 0.001 ly (9.46e12 m) per axis, more than two 4e12 m SOIs.
    /// The central black hole's 5e13 m SOI is the case to watch. Pure.
    /// </summary>
    public static class SoiSafety
    {
        public static bool Overlap(LayoutStar a, LayoutStar b, out double distanceM)
        {
            if (a == null) throw new ArgumentNullException(nameof(a));
            if (b == null) throw new ArgumentNullException(nameof(b));
            distanceM = Orbits.Double3.Distance(a.PositionM, b.PositionM);
            return distanceM < a.SphereOfInfluenceM + b.SphereOfInfluenceM;
        }

        /// <summary>Every pair of <paramref name="stars"/> whose SOIs meet (empty when the set may be shown).</summary>
        public static List<SoiConflict> Conflicts(IReadOnlyList<LayoutStar> stars)
        {
            if (stars == null) throw new ArgumentNullException(nameof(stars));
            var conflicts = new List<SoiConflict>();
            for (int i = 0; i < stars.Count; i++)
            for (int j = i + 1; j < stars.Count; j++)
            {
                if (Overlap(stars[i], stars[j], out double d)) conflicts.Add(new SoiConflict(stars[i], stars[j], d));
            }
            return conflicts;
        }

        /// <summary>
        /// The pairs of <paramref name="stars"/> (each with its SOI, <see cref="ShownStar.Of"/>) that may not be shown together,
        /// laid out about the first one (distances do not depend on the anchor).
        /// </summary>
        public static List<SoiConflict> Conflicts(Generation.GalaxyParameters parameters, IReadOnlyList<ShownStar> stars)
        {
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            if (stars == null) throw new ArgumentNullException(nameof(stars));
            if (stars.Count < 2) return new List<SoiConflict>();
            var layout = new GalaxyLayout(parameters, LayoutAnchor.OnStar(stars[0].Id, stars[0].Position));
            var placed = new List<LayoutStar>(layout.Place(stars));
            return Conflicts(placed);
        }
    }
}
