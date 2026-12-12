namespace ProceduralGalaxies.Core.Surface.Composition
{
    /// <summary>
    /// What one vertex's terms share (plan "Composition order and masks", stage 0 "Substrate"): the direction, the substrate
    /// fields (the continent value, the site lookups of the candidate cube map), today's values that terms may read, and the
    /// fixed-slot <see cref="FeatureMarks"/> through which a feature's height terms pass their results to its colour, biome,
    /// material and glow terms without sampling again. Lives on the stack of one field evaluation; never stored.
    /// <para>Filled in order: the direction and <see cref="C"/> before stage 0; the site lookups at stage 0; <see cref="Ridge"/>
    /// after the legacy ranges (stage 1); <see cref="Bowl"/> and <see cref="BigBowl"/> after the legacy craters (stage 3), and
    /// again after today's younger landforms (a fresh rayed crater erases the old bowls inside its rim), which run after
    /// every height term; <see cref="Height"/>, <see cref="Band"/>, <see cref="Noise"/> and <see cref="Pattern"/> before the
    /// colour stages; <see cref="Cap"/> after the legacy polar cap (stage 5 colour). Fields not yet filled read 0.</para>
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

        /// <summary>
        /// Today's crater bowls: how deep inside a crater of any scale, and of the two largest scales, 0-1. Height terms read
        /// them as the legacy craters left them; colour, biome, glow and material terms as the fresh rayed craters left them.
        /// </summary>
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

        /// <summary>
        /// How far the field's lean height path has filled the context for this vertex (<c>TerrainComposed.cs</c>,
        /// <c>RawHooked</c>): 0 nothing yet, 1 the direction, <see cref="C"/> and <see cref="Ridge"/>, 2 also the bowls. That
        /// path fills it only at the first stage with terms, so a vertex no term reads writes no context.
        /// </summary>
        internal int Filled;
    }

    /// <summary>
    /// Twelve values a feature's height terms leave for its colour, biome, material and glow terms (plan: "a fixed-slot
    /// FeatureMarks struct (12 slots, assigned per body at compile time; the budget caps optional features at 12) replaces
    /// per-feature fields in Marks"). A slot is reserved with <see cref="ComposeContext.Mark"/>; slot -1 (none left) reads 0
    /// and ignores writes, and the field lists it among its composition problems. All slots start at 0 for every vertex. A term
    /// writes only the slots its own feature reserved: the field clears the marks only on bodies where a slot is reserved.
    /// </summary>
    public struct FeatureMarks
    {
        public const int Slots = 12;

        private double _0, _1, _2, _3, _4, _5, _6, _7, _8, _9, _10, _11;

        /// <summary>Every slot to 0 (one store each: a whole-struct assignment costs a memset call under Mono).</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        internal void Clear()
        {
            _0 = 0;
            _1 = 0;
            _2 = 0;
            _3 = 0;
            _4 = 0;
            _5 = 0;
            _6 = 0;
            _7 = 0;
            _8 = 0;
            _9 = 0;
            _10 = 0;
            _11 = 0;
        }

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
    /// blending", and §8.2 rule 4, "blends are partitions of unity over every region inside the band"): nearest first, at
    /// most <see cref="Capacity"/>, with exact distances and weights that sum to 1. Exact, not interpolated: the candidate
    /// cube map only narrows the search, and a lookup equals a search over every site bit for bit. Distances are chords on
    /// the unit sphere plus each site's additive offset.
    /// <para>Weights: with gaps gᵢ = dᵢ − d₀ and φ(g) = max(0, 1 − g/band)², site i weighs φ(gᵢ) − φ(g_12), normalised,
    /// g_12 being the gap of the thirteenth-nearest site. With up to twelve sites inside the band φ(g_12) = 0, and these are
    /// research 30's weights exactly (a partition of unity over every site inside the band). More sites can be inside the band
    /// than research 30's "about 8" candidates suggest: near-cocircular seeds put many there at a Voronoi vertex whatever
    /// their spacing (a regular pentagon of seeds puts five), and so does the middle of a large gap between random seeds (40
    /// random seeds with a 0.07 band put nine to eleven there in about one set in 500). Beyond twelve, every kept weight is
    /// lowered by the first left-out site's, so a site's weight reaches 0 exactly where it leaves the list, and a blend of
    /// per-site values stays continuous everywhere (<see cref="Truncated"/> says the taper is on; <see cref="SiteSet.MayTruncate"/>
    /// says whether it can be anywhere). The one point it cannot help is where thirteen or more sites tie exactly for nearest:
    /// every tapered weight is 0 there, and the kept sites share equally.</para>
    /// <para>Its fields are written only by <see cref="SiteSet.Find"/> and <see cref="SiteSet.FindAll"/>, which set every one
    /// of them and leave Count at least 1: a SiteHits with Count 0 is the default value, untouched (the terrain field relies on
    /// that to clear its per-thread context cheaply). Entries past Count read site −1, distance +∞ and weight 0.</para>
    /// </summary>
    public struct SiteHits
    {
        /// <summary>Most sites kept: more than research 30's "about 8", so that the province, unit and plate sets the features
        /// draw never need the taper (<see cref="SiteSet.MayTruncate"/>; tested on the golden bodies).</summary>
        public const int Capacity = 12;

        private int _count;
        private bool _truncated;
        private int _s0, _s1, _s2, _s3, _s4, _s5, _s6, _s7, _s8, _s9, _s10, _s11;
        private double _d0, _d1, _d2, _d3, _d4, _d5, _d6, _d7, _d8, _d9, _d10, _d11;
        private double _w0, _w1, _w2, _w3, _w4, _w5, _w6, _w7, _w8, _w9, _w10, _w11;
        private double _second;

        /// <summary>How many sites are within the band (1 to <see cref="Capacity"/>); 0 only before a lookup.</summary>
        public int Count => _count;

        /// <summary>More than <see cref="Capacity"/> sites were within the band: the weights are tapered (see the type).</summary>
        public bool Truncated => _truncated;

        /// <summary>The nearest site's index.</summary>
        public int Nearest => _s0;

        /// <summary>The nearest site's distance.</summary>
        public double Distance0 => _d0;

        /// <summary>The nearest site's weight.</summary>
        public double Weight0 => _w0;

        /// <summary>
        /// The distance to the second-nearest site, or the nearest's plus the band when no other site is within the band (so
        /// <c>Second − Distance0</c>, the distance to the nearest border, is exact up to the band and saturates there).
        /// </summary>
        public double Second => _second;

        /// <summary>The site of the k-th nearest site (k from 0); -1 past <see cref="Count"/>.</summary>
        public int Site(int k)
        {
            switch (k)
            {
                case 0: return _s0;
                case 1: return _s1;
                case 2: return _s2;
                case 3: return _s3;
                case 4: return _s4;
                case 5: return _s5;
                case 6: return _s6;
                case 7: return _s7;
                case 8: return _s8;
                case 9: return _s9;
                case 10: return _s10;
                case 11: return _s11;
                default: return -1;
            }
        }

        /// <summary>The distance of the k-th nearest site (k from 0); double.PositiveInfinity past <see cref="Count"/>.</summary>
        public double Distance(int k)
        {
            switch (k)
            {
                case 0: return _d0;
                case 1: return _d1;
                case 2: return _d2;
                case 3: return _d3;
                case 4: return _d4;
                case 5: return _d5;
                case 6: return _d6;
                case 7: return _d7;
                case 8: return _d8;
                case 9: return _d9;
                case 10: return _d10;
                case 11: return _d11;
                default: return double.PositiveInfinity;
            }
        }

        /// <summary>The weight of the k-th nearest site (k from 0); 0 past <see cref="Count"/>.</summary>
        public double Weight(int k)
        {
            switch (k)
            {
                case 0: return _w0;
                case 1: return _w1;
                case 2: return _w2;
                case 3: return _w3;
                case 4: return _w4;
                case 5: return _w5;
                case 6: return _w6;
                case 7: return _w7;
                case 8: return _w8;
                case 9: return _w9;
                case 10: return _w10;
                case 11: return _w11;
                default: return 0;
            }
        }

        /// <summary>
        /// Σ Weight(k) × <paramref name="values"/>[Site(k)] over the sites, nearest first: a per-site value (a province's base
        /// height, a unit's age) blended without seams.
        /// </summary>
        public double Blend(double[] values)
        {
            double s = _w0 * values[_s0];
            if (_count > 1)
            {
                s += _w1 * values[_s1];
                if (_count > 2)
                {
                    s += _w2 * values[_s2];
                    if (_count > 3)
                    {
                        s += _w3 * values[_s3];
                        if (_count > 4)
                        {
                            s += _w4 * values[_s4];
                            if (_count > 5)
                            {
                                s += _w5 * values[_s5];
                                if (_count > 6)
                                {
                                    s += _w6 * values[_s6];
                                    if (_count > 7)
                                    {
                                        s += _w7 * values[_s7];
                                        if (_count > 8)
                                        {
                                            s += _w8 * values[_s8];
                                            if (_count > 9)
                                            {
                                                s += _w9 * values[_s9];
                                                if (_count > 10)
                                                {
                                                    s += _w10 * values[_s10];
                                                    if (_count > 11)
                                                    {
                                                        s += _w11 * values[_s11];
                                                    }
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
            return s;
        }

        /// <summary>
        /// Offers site <paramref name="k"/> at distance <paramref name="d"/> to a search in progress (<see cref="SiteSet"/>
        /// offers its sites in index order, so equal distances keep index order): <paramref name="n"/> entries are held, the
        /// nearest so far first; <paramref name="excluded"/> is the smallest distance of a site that did not fit. A site outside
        /// the band of the nearest so far is outside the band of the nearest, and is dropped.
        /// </summary>
        internal void Offer(double d, int k, double band, ref int n, ref double excluded)
        {
            if (n == 0)
            {
                if (double.IsNaN(d)) return;
                _d0 = d;
                _s0 = k;
                n = 1;
                return;
            }
            if (!(d - _d0 < band)) return; // also NaN
            int m = n;
            if (m == Capacity)
            {
                if (!(d < _d11))
                {
                    if (d < excluded) excluded = d;
                    return;
                }
                if (_d11 < excluded) excluded = _d11;
                m = Capacity - 1;
            }
            else n = m + 1;
            // Slot m is free: move the entries above d down one and put d in its place.
            switch (m)
            {
                case 11:
                    if (d < _d10)
                    {
                        _d11 = _d10;
                        _s11 = _s10;
                        goto case 10;
                    }
                    _d11 = d;
                    _s11 = k;
                    return;
                case 10:
                    if (d < _d9)
                    {
                        _d10 = _d9;
                        _s10 = _s9;
                        goto case 9;
                    }
                    _d10 = d;
                    _s10 = k;
                    return;
                case 9:
                    if (d < _d8)
                    {
                        _d9 = _d8;
                        _s9 = _s8;
                        goto case 8;
                    }
                    _d9 = d;
                    _s9 = k;
                    return;
                case 8:
                    if (d < _d7)
                    {
                        _d8 = _d7;
                        _s8 = _s7;
                        goto case 7;
                    }
                    _d8 = d;
                    _s8 = k;
                    return;
                case 7:
                    if (d < _d6)
                    {
                        _d7 = _d6;
                        _s7 = _s6;
                        goto case 6;
                    }
                    _d7 = d;
                    _s7 = k;
                    return;
                case 6:
                    if (d < _d5)
                    {
                        _d6 = _d5;
                        _s6 = _s5;
                        goto case 5;
                    }
                    _d6 = d;
                    _s6 = k;
                    return;
                case 5:
                    if (d < _d4)
                    {
                        _d5 = _d4;
                        _s5 = _s4;
                        goto case 4;
                    }
                    _d5 = d;
                    _s5 = k;
                    return;
                case 4:
                    if (d < _d3)
                    {
                        _d4 = _d3;
                        _s4 = _s3;
                        goto case 3;
                    }
                    _d4 = d;
                    _s4 = k;
                    return;
                case 3:
                    if (d < _d2)
                    {
                        _d3 = _d2;
                        _s3 = _s2;
                        goto case 2;
                    }
                    _d3 = d;
                    _s3 = k;
                    return;
                case 2:
                    if (d < _d1)
                    {
                        _d2 = _d1;
                        _s2 = _s1;
                        goto case 1;
                    }
                    _d2 = d;
                    _s2 = k;
                    return;
                case 1:
                default:
                    if (d < _d0)
                    {
                        _d1 = _d0;
                        _s1 = _s0;
                        _d0 = d;
                        _s0 = k;
                        return;
                    }
                    _d1 = d;
                    _s1 = k;
                    return;
            }
        }

        /// <summary>
        /// Ends a search of <paramref name="n"/> held entries: keeps those within the band and weighs them. Entries past the
        /// count that the search or the previous lookup wrote are cleared (the rest already are: only those two write entries).
        /// </summary>
        internal void Finish(double band, int n, double excluded)
        {
            int dirty = _count == 0 ? Capacity : System.Math.Max(n, _count); // a default value holds zeros everywhere
            if (n == 0)
            {
                // A NaN direction: one site, so readers never index out of range.
                _count = 1;
                _truncated = false;
                _s0 = 0;
                _d0 = _second = double.NaN;
                _w0 = 1;
                Clear(1, dirty);
                return;
            }
            double d0 = _d0;
            int count = 1;
            if (n > 1 && _d1 - d0 < band)
            {
                count = 2;
                if (n > 2 && _d2 - d0 < band)
                {
                    count = 3;
                    if (n > 3 && _d3 - d0 < band)
                    {
                        count = 4;
                        if (n > 4 && _d4 - d0 < band)
                        {
                            count = 5;
                            if (n > 5 && _d5 - d0 < band)
                            {
                                count = 6;
                                if (n > 6 && _d6 - d0 < band)
                                {
                                    count = 7;
                                    if (n > 7 && _d7 - d0 < band)
                                    {
                                        count = 8;
                                        if (n > 8 && _d8 - d0 < band)
                                        {
                                            count = 9;
                                            if (n > 9 && _d9 - d0 < band)
                                            {
                                                count = 10;
                                                if (n > 10 && _d10 - d0 < band)
                                                {
                                                    count = 11;
                                                    if (n > 11 && _d11 - d0 < band)
                                                    {
                                                        count = 12;
                                                    }
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
            // The first site left out tapers every kept weight (0 unless more than Capacity sites are within the band).
            bool truncated = count == Capacity && excluded - d0 < band;
            double tail = truncated ? Phi(excluded - d0, band) : 0;
            double w0 = 1 - tail, sum = w0;
            if (count > 1)
            {
                sum += Phi(_d1 - d0, band) - tail;
                if (count > 2)
                {
                    sum += Phi(_d2 - d0, band) - tail;
                    if (count > 3)
                    {
                        sum += Phi(_d3 - d0, band) - tail;
                        if (count > 4)
                        {
                            sum += Phi(_d4 - d0, band) - tail;
                            if (count > 5)
                            {
                                sum += Phi(_d5 - d0, band) - tail;
                                if (count > 6)
                                {
                                    sum += Phi(_d6 - d0, band) - tail;
                                    if (count > 7)
                                    {
                                        sum += Phi(_d7 - d0, band) - tail;
                                        if (count > 8)
                                        {
                                            sum += Phi(_d8 - d0, band) - tail;
                                            if (count > 9)
                                            {
                                                sum += Phi(_d9 - d0, band) - tail;
                                                if (count > 10)
                                                {
                                                    sum += Phi(_d10 - d0, band) - tail;
                                                    if (count > 11)
                                                    {
                                                        sum += Phi(_d11 - d0, band) - tail;
                                                    }
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
            _count = count;
            _truncated = truncated;
            _second = count > 1 ? _d1 : d0 + band;
            if (!(sum > 0))
            {
                // More than Capacity sites tie exactly for nearest: every tapered weight is 0, so the kept sites share equally.
                double e = 1.0 / count;
                _w0 = e;
                if (count > 1)
                {
                    _w1 = e;
                    if (count > 2)
                    {
                        _w2 = e;
                        if (count > 3)
                        {
                            _w3 = e;
                            if (count > 4)
                            {
                                _w4 = e;
                                if (count > 5)
                                {
                                    _w5 = e;
                                    if (count > 6)
                                    {
                                        _w6 = e;
                                        if (count > 7)
                                        {
                                            _w7 = e;
                                            if (count > 8)
                                            {
                                                _w8 = e;
                                                if (count > 9)
                                                {
                                                    _w9 = e;
                                                    if (count > 10)
                                                    {
                                                        _w10 = e;
                                                        if (count > 11)
                                                        {
                                                            _w11 = e;
                                                        }
                                                    }
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
            else
            {
                _w0 = w0 / sum;
                if (count > 1)
                {
                    _w1 = (Phi(_d1 - d0, band) - tail) / sum;
                    if (count > 2)
                    {
                        _w2 = (Phi(_d2 - d0, band) - tail) / sum;
                        if (count > 3)
                        {
                            _w3 = (Phi(_d3 - d0, band) - tail) / sum;
                            if (count > 4)
                            {
                                _w4 = (Phi(_d4 - d0, band) - tail) / sum;
                                if (count > 5)
                                {
                                    _w5 = (Phi(_d5 - d0, band) - tail) / sum;
                                    if (count > 6)
                                    {
                                        _w6 = (Phi(_d6 - d0, band) - tail) / sum;
                                        if (count > 7)
                                        {
                                            _w7 = (Phi(_d7 - d0, band) - tail) / sum;
                                            if (count > 8)
                                            {
                                                _w8 = (Phi(_d8 - d0, band) - tail) / sum;
                                                if (count > 9)
                                                {
                                                    _w9 = (Phi(_d9 - d0, band) - tail) / sum;
                                                    if (count > 10)
                                                    {
                                                        _w10 = (Phi(_d10 - d0, band) - tail) / sum;
                                                        if (count > 11)
                                                        {
                                                            _w11 = (Phi(_d11 - d0, band) - tail) / sum;
                                                        }
                                                    }
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
            Clear(count, dirty);
        }

        /// <summary>Entries <paramref name="from"/> to <paramref name="to"/> (exclusive): site −1, distance +∞, weight 0.</summary>
        private void Clear(int from, int to)
        {
            if (from >= to) return;
            switch (from)
            {
                case 1:
                    _s1 = -1;
                    _d1 = double.PositiveInfinity;
                    _w1 = 0;
                    if (to <= 2) return;
                    goto case 2;
                case 2:
                    _s2 = -1;
                    _d2 = double.PositiveInfinity;
                    _w2 = 0;
                    if (to <= 3) return;
                    goto case 3;
                case 3:
                    _s3 = -1;
                    _d3 = double.PositiveInfinity;
                    _w3 = 0;
                    if (to <= 4) return;
                    goto case 4;
                case 4:
                    _s4 = -1;
                    _d4 = double.PositiveInfinity;
                    _w4 = 0;
                    if (to <= 5) return;
                    goto case 5;
                case 5:
                    _s5 = -1;
                    _d5 = double.PositiveInfinity;
                    _w5 = 0;
                    if (to <= 6) return;
                    goto case 6;
                case 6:
                    _s6 = -1;
                    _d6 = double.PositiveInfinity;
                    _w6 = 0;
                    if (to <= 7) return;
                    goto case 7;
                case 7:
                    _s7 = -1;
                    _d7 = double.PositiveInfinity;
                    _w7 = 0;
                    if (to <= 8) return;
                    goto case 8;
                case 8:
                    _s8 = -1;
                    _d8 = double.PositiveInfinity;
                    _w8 = 0;
                    if (to <= 9) return;
                    goto case 9;
                case 9:
                    _s9 = -1;
                    _d9 = double.PositiveInfinity;
                    _w9 = 0;
                    if (to <= 10) return;
                    goto case 10;
                case 10:
                    _s10 = -1;
                    _d10 = double.PositiveInfinity;
                    _w10 = 0;
                    if (to <= 11) return;
                    goto case 11;
                case 11:
                    _s11 = -1;
                    _d11 = double.PositiveInfinity;
                    _w11 = 0;
                    return;
            }
        }

        private static double Phi(double gap, double band)
        {
            double w = 1 - gap / band;
            return w * w;
        }

        /// <summary>Bitwise equality of every field (tests: the cube map against brute force).</summary>
        public bool SameAs(in SiteHits o)
        {
            if (_count != o._count || _truncated != o._truncated || Bits(_second) != Bits(o._second)) return false;
            for (int k = 0; k < Capacity; k++)
                if (Site(k) != o.Site(k) || Bits(Distance(k)) != Bits(o.Distance(k)) || Bits(Weight(k)) != Bits(o.Weight(k))) return false;
            return true;
        }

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
