namespace ProceduralGalaxies.Core.Surface.Composition
{
    /// <summary>
    /// What one vertex's terms share (plan "Composition order and masks", stage 0 "Substrate"): the direction, the substrate
    /// fields (the continent value, the site lookups of the candidate cube map), today's values that terms may read, and the
    /// fixed-slot <see cref="FeatureMarks"/> through which a feature's height terms pass their results to its colour, biome,
    /// material and glow terms without sampling again. Lives on the stack of one field evaluation; never stored.
    /// <para>Filled in order: the direction and <see cref="C"/> before stage 0; the site lookups at stage 0; <see cref="Ridge"/>
    /// after the legacy ranges (stage 1); <see cref="Bowl"/> and <see cref="BigBowl"/> after the legacy craters (stage 3);
    /// <see cref="Height"/>, <see cref="Band"/>, <see cref="Noise"/> and <see cref="Pattern"/> before the colour stages;
    /// <see cref="Cap"/> after the legacy polar cap (stage 5 colour). Fields not yet filled read 0.</para>
    /// </summary>
    public struct FieldContext
    {
        /// <summary>The unit direction, in the body's frame (+y north).</summary>
        public double X, Y, Z;

        /// <summary>
        /// The continent value (research 30 §4.1, the large-scale fBm that today's continents, ranges and colours read), in
        /// [-1, 1]. Substrate terms may reshape it; the legacy continents, ranges and accents then follow it.
        /// </summary>
        public double C;

        /// <summary>Today's ridged-range strength, 0-1 (0 where there are no ranges or they are replaced).</summary>
        public double Ridge;

        /// <summary>Today's crater bowls: how deep inside a crater of any scale, and of the two largest scales, 0-1.</summary>
        public double Bowl, BigBowl;

        /// <summary>Colour stages: the final height in metres above the radius (after the sea-level offset and the bounds).</summary>
        public double Height;

        /// <summary>Colour stages: the shader's height band, 0-1.</summary>
        public double Band;

        /// <summary>Colour stages: today's fine colour noise (frequency 18) and low-frequency pattern noise (frequency 5), about -1 to 1.</summary>
        public double Noise, Pattern;

        /// <summary>Colour stages from the overprints on: today's polar cap cover, 0-1.</summary>
        public double Cap;

        /// <summary>The province, surface-age unit and plate sites near the direction (stage 0), when a feature registered them.</summary>
        public SiteHits Provinces, Units, Plates;

        /// <summary>The features' marks (12 slots, assigned at composition).</summary>
        public FeatureMarks Marks;
    }

    /// <summary>
    /// Twelve values a feature's height terms leave for its colour, biome, material and glow terms (plan: "a fixed-slot
    /// FeatureMarks struct (12 slots, assigned per body at compile time; the budget caps optional features at 12) replaces
    /// per-feature fields in Marks"). A slot is reserved with <see cref="ComposeContext.Mark"/>; slot -1 (none left) reads 0
    /// and ignores writes, and the field lists it among its composition problems. All slots start at 0 for every vertex.
    /// </summary>
    public struct FeatureMarks
    {
        public const int Slots = 12;

        private double _0, _1, _2, _3, _4, _5, _6, _7, _8, _9, _10, _11;

        public double Get(int slot)
        {
            switch (slot)
            {
                case 0: return _0;
                case 1: return _1;
                case 2: return _2;
                case 3: return _3;
                case 4: return _4;
                case 5: return _5;
                case 6: return _6;
                case 7: return _7;
                case 8: return _8;
                case 9: return _9;
                case 10: return _10;
                case 11: return _11;
                default: return 0;
            }
        }

        public void Set(int slot, double value)
        {
            switch (slot)
            {
                case 0: _0 = value; break;
                case 1: _1 = value; break;
                case 2: _2 = value; break;
                case 3: _3 = value; break;
                case 4: _4 = value; break;
                case 5: _5 = value; break;
                case 6: _6 = value; break;
                case 7: _7 = value; break;
                case 8: _8 = value; break;
                case 9: _9 = value; break;
                case 10: _10 = value; break;
                case 11: _11 = value; break;
            }
        }

        /// <summary>Keeps the larger of the slot's value and <paramref name="value"/> (instances of one kind combined by max).</summary>
        public void Max(int slot, double value)
        {
            if (value > Get(slot)) Set(slot, value);
        }
    }

    /// <summary>Which shared site set a <see cref="SiteSet"/> stands for (research 30 §8.2: provinces, surface-age units, plates).</summary>
    public enum SiteRole : byte
    {
        /// <summary>SF-04's province seeds.</summary>
        Provinces = 0,
        /// <summary>SF-05's surface-age unit seeds.</summary>
        Units = 1,
        /// <summary>SF-09's plate seeds.</summary>
        Plates = 2,
    }

    /// <summary>
    /// The sites of one <see cref="SiteSet"/> within its blend band of a direction (research 30 §4.1 SF-04, "seam-free
    /// blending"): nearest first, at most <see cref="Capacity"/>, with exact distances and partition-of-unity weights
    /// <c>max(0, 1 − (dᵢ − d₀)/band)²</c> normalised to sum 1. Exact, not interpolated: the candidate cube map only narrows the
    /// search, and a lookup equals a search over every site bit for bit. Distances are chords on the unit sphere plus each
    /// site's additive offset.
    /// </summary>
    public struct SiteHits
    {
        /// <summary>
        /// Most sites kept. Three regions meet at a generic Voronoi junction; a fourth inside the band needs seeds closer than
        /// the band, which the features that make site sets avoid. When more are inside the band the farthest are left out
        /// and <see cref="Truncated"/> says so (the weights then still sum to 1, but a seam can appear where the left-out site
        /// changes: tests count it).
        /// </summary>
        public const int Capacity = 4;

        /// <summary>How many sites are within the band (1 to <see cref="Capacity"/>); 0 only before a lookup.</summary>
        public int Count;

        /// <summary>More than <see cref="Capacity"/> sites were within the band.</summary>
        public bool Truncated;

        /// <summary>Site indices, nearest first (ties by index).</summary>
        public int Site0, Site1, Site2, Site3;

        /// <summary>Distances (chord plus the site's offset), nearest first.</summary>
        public double Distance0, Distance1, Distance2, Distance3;

        /// <summary>Partition-of-unity weights, summing to 1 over the first <see cref="Count"/>.</summary>
        public double Weight0, Weight1, Weight2, Weight3;

        /// <summary>
        /// The distance to the second-nearest site, or the nearest's plus the band when no other site is within the band (so
        /// <c>Second − Distance0</c>, the distance to the nearest border, is exact up to the band and saturates there).
        /// </summary>
        public double Second;

        /// <summary>The nearest site's index.</summary>
        public int Nearest => Site0;

        public int Site(int k)
        {
            switch (k)
            {
                case 0: return Site0;
                case 1: return Site1;
                case 2: return Site2;
                case 3: return Site3;
                default: return -1;
            }
        }

        public double Distance(int k)
        {
            switch (k)
            {
                case 0: return Distance0;
                case 1: return Distance1;
                case 2: return Distance2;
                case 3: return Distance3;
                default: return double.PositiveInfinity;
            }
        }

        public double Weight(int k)
        {
            switch (k)
            {
                case 0: return Weight0;
                case 1: return Weight1;
                case 2: return Weight2;
                case 3: return Weight3;
                default: return 0;
            }
        }

        /// <summary>Bitwise equality of every field (tests: the cube map against brute force).</summary>
        public bool SameAs(in SiteHits o) =>
            Count == o.Count && Truncated == o.Truncated && Site0 == o.Site0 && Site1 == o.Site1 && Site2 == o.Site2 && Site3 == o.Site3 &&
            Bits(Distance0) == Bits(o.Distance0) && Bits(Distance1) == Bits(o.Distance1) && Bits(Distance2) == Bits(o.Distance2) &&
            Bits(Distance3) == Bits(o.Distance3) && Bits(Weight0) == Bits(o.Weight0) && Bits(Weight1) == Bits(o.Weight1) &&
            Bits(Weight2) == Bits(o.Weight2) && Bits(Weight3) == Bits(o.Weight3) && Bits(Second) == Bits(o.Second);

        private static long Bits(double v) => System.BitConverter.DoubleToInt64Bits(v);

        public override string ToString()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(Count).Append(Truncated ? "+" : "").Append(" [");
            for (int k = 0; k < Count; k++)
            {
                if (k > 0) sb.Append(", ");
                sb.Append(Site(k)).Append(" d ").Append(Distance(k).ToString("G9", System.Globalization.CultureInfo.InvariantCulture))
                  .Append(" w ").Append(Weight(k).ToString("G9", System.Globalization.CultureInfo.InvariantCulture));
            }
            return sb.Append("] second ").Append(Second.ToString("G9", System.Globalization.CultureInfo.InvariantCulture)).ToString();
        }
    }
}
