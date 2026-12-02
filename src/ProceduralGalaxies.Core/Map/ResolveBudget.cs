using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.Core.Map
{
    /// <summary>The sectors whose stars the map resolves around a focus (<see cref="ResolveBudget.Select"/>).</summary>
    public sealed class ResolveSet
    {
        internal ResolveSet(GalaxyPosition focus, IReadOnlyList<SectorCoord> sectors, double radiusLy, long expectedStars, double capLy,
            bool budgetReached)
        {
            Focus = focus;
            Sectors = sectors;
            RadiusLy = radiusLy;
            ExpectedStars = expectedStars;
            CapLy = capLy;
            BudgetReached = budgetReached;
        }

        /// <summary>The focus the set was grown around (renormalised into its sector).</summary>
        public GalaxyPosition Focus { get; }

        /// <summary>Nearest first; the focus's own sector is always first.</summary>
        public IReadOnlyList<SectorCoord> Sectors { get; }

        /// <summary>
        /// Every point closer than this to the focus lies in one of <see cref="Sectors"/>: the distance to the nearest box
        /// point of the first sector left out, or <see cref="CapLy"/> when every candidate fitted.
        /// </summary>
        public double RadiusLy { get; }

        /// <summary>Sum of the sectors' expected star counts (<see cref="SectorGenerator.ExpectedStarCountQ16"/>), rounded.</summary>
        public long ExpectedStars { get; }

        /// <summary>The radius the set could grow to: view factor × view width, clamped to the minimum and maximum radius.</summary>
        public double CapLy { get; }

        /// <summary>True when the budget stopped the growth before <see cref="CapLy"/>.</summary>
        public bool BudgetReached { get; }
    }

    /// <summary>
    /// Chooses the sectors to resolve into stars around the map's focus (research 19 §3.2; p5-plan decision 7): nearest
    /// first, until about a budget of stars is expected, within a radius clamped to the view. Pure, deterministic and
    /// thread-safe; it reads only <see cref="SectorGenerator.ExpectedStarCountQ16"/>, so it costs well under a
    /// millisecond.
    /// </summary>
    public static class ResolveBudget
    {
        public const long DefaultBudgetStars = 250_000;
        public const double DefaultMinRadiusLy = 32;
        public const double DefaultMaxRadiusLy = 256;

        /// <summary>
        /// cap = clamp(<paramref name="viewFactor"/> × <paramref name="viewWidthLy"/>, <paramref name="minRadiusLy"/>,
        /// <paramref name="maxRadiusLy"/>). The candidates are the sectors whose box comes within cap of the focus, sorted
        /// by the distance to the box's nearest point (ties: distance to its centre, then X, Y, Z), the focus's own sector
        /// first. Their expected counts are summed in Q16 until the next sector would exceed the budget; that sector and
        /// every later one are left out. The focus's own sector is always kept.
        /// </summary>
        public static ResolveSet Select(SectorGenerator generator, GalaxyPosition focus, double viewWidthLy, long budgetStars = DefaultBudgetStars,
            double minRadiusLy = DefaultMinRadiusLy, double maxRadiusLy = DefaultMaxRadiusLy, double viewFactor = 1.0)
        {
            if (generator == null) throw new ArgumentNullException(nameof(generator));
            if (!IsFinite(focus.LocalXLy) || !IsFinite(focus.LocalYLy) || !IsFinite(focus.LocalZLy))
                throw new ArgumentException("The focus must be finite.", nameof(focus));
            if (double.IsNaN(viewWidthLy)) throw new ArgumentOutOfRangeException(nameof(viewWidthLy));
            if (budgetStars < 0) throw new ArgumentOutOfRangeException(nameof(budgetStars));
            if (!(minRadiusLy >= 0) || double.IsInfinity(minRadiusLy)) throw new ArgumentOutOfRangeException(nameof(minRadiusLy));
            if (!(maxRadiusLy >= minRadiusLy) || double.IsInfinity(maxRadiusLy)) throw new ArgumentOutOfRangeException(nameof(maxRadiusLy));
            if (double.IsNaN(viewFactor)) throw new ArgumentOutOfRangeException(nameof(viewFactor));

            GalaxyParameters p = generator.Parameters;
            double size = p.SectorSizeLy;
            focus = focus.Offset(0, 0, 0, p);
            double cap = viewFactor * viewWidthLy;
            cap = double.IsNaN(cap) ? minRadiusLy : Math.Max(minRadiusLy, Math.Min(maxRadiusLy, cap));
            double cap2 = cap * cap;

            SectorCoord own = focus.Sector;
            long n = (long)Math.Ceiling(cap / size) + 1;
            var candidates = new List<Candidate>();
            for (long dz = -n; dz <= n; dz++)
            for (long dy = -n; dy <= n; dy++)
            for (long dx = -n; dx <= n; dx++)
            {
                var s = new SectorCoord(own.X + dx, own.Y + dy, own.Z + dz);
                var (bx, by, bz) = focus.DeltaTo(new GalaxyPosition(s, 0, 0, 0), p); // focus -> the sector's minimum corner
                double ox = Outside(bx, size), oy = Outside(by, size), oz = Outside(bz, size);
                double near2 = ox * ox + oy * oy + oz * oz;
                if (!(near2 <= cap2)) continue;
                double h = size / 2, cx = bx + h, cy = by + h, cz = bz + h;
                candidates.Add(new Candidate(s, near2, cx * cx + cy * cy + cz * cz, s == own));
            }
            candidates.Sort(Compare);

            long budgetQ16 = budgetStars > (long.MaxValue >> 16) ? long.MaxValue : budgetStars << 16;
            var sectors = new List<SectorCoord>(candidates.Count);
            long sumQ16 = 0;
            double radius = cap;
            bool reached = false;
            for (int k = 0; k < candidates.Count; k++)
            {
                Candidate c = candidates[k];
                long q = generator.ExpectedStarCountQ16(c.Sector);
                if (k > 0 && q > budgetQ16 - sumQ16)
                {
                    radius = Math.Sqrt(c.Near2);
                    reached = true;
                    break;
                }
                sumQ16 += q;
                sectors.Add(c.Sector);
            }
            return new ResolveSet(focus, sectors.AsReadOnly(), radius, (sumQ16 + 0x8000) >> 16, cap, reached);
        }

        private static int Compare(Candidate a, Candidate b)
        {
            if (a.Own != b.Own) return a.Own ? -1 : 1;
            int c = a.Near2.CompareTo(b.Near2);
            if (c != 0) return c;
            c = a.Centre2.CompareTo(b.Centre2);
            if (c != 0) return c;
            c = a.Sector.X.CompareTo(b.Sector.X);
            if (c != 0) return c;
            c = a.Sector.Y.CompareTo(b.Sector.Y);
            return c != 0 ? c : a.Sector.Z.CompareTo(b.Sector.Z);
        }

        // Distance from 0 to the interval [b, b + size] along one axis.
        private static double Outside(double b, double size) => b > 0 ? b : b + size < 0 ? -(b + size) : 0;

        private static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        private readonly struct Candidate
        {
            public Candidate(SectorCoord sector, double near2, double centre2, bool own)
            {
                Sector = sector;
                Near2 = near2;
                Centre2 = centre2;
                Own = own;
            }

            public readonly SectorCoord Sector;
            public readonly double Near2;
            public readonly double Centre2;
            public readonly bool Own;
        }
    }
}
