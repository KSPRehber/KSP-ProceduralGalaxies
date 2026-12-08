// The galaxy image is display data, not seeded generation, and stays out of the golden check. It still follows
// docs/determinism.md (DetMath, append-only hash streams, no System.Random), so a seed gives the same bytes on every
// runtime and at any thread count.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Noise;

namespace ProceduralGalaxies.Core.Map
{
    /// <summary>
    /// Bakes <see cref="GalaxyImageData"/>: the galaxy seen face-on from galactic north, like a photograph of a spiral galaxy
    /// (docs/p5-plan.md decision 7, research 19 §3.4). Pure and thread-safe; run it on a worker once per save and cache it
    /// under (seed, parameters, size, <see cref="Version"/>).
    /// <para><b>Brightness</b> follows the generator's star density: the light of the disc is its column density,
    /// <c>exp(−R / DiscScaleLengthLy) × SpiralArms.DensityFactor(x, y)</c> bit for bit (the vertical profile only adds a
    /// constant factor), and 0 beyond <see cref="GalaxyParameters.MaxRadiusLy"/>, so the bright parts of the image are where
    /// the stars are. Each texel averages <see cref="SamplesPerTexel"/> exact samples at its four corners (shared with the
    /// neighbouring texels, so a texel costs about one evaluation), so neither the arms nor the rim alias. The cosmetic
    /// layers below only add light (the young ridge, knots) or absorb it (dust), always along the generator's arms.</para>
    /// <para><b>Look</b> (cosmetic; light mixed in linear RGB):</para>
    /// <list type="bullet">
    /// <item>Disc colour: the generator's population average, disc and halo stars mixed by their share of a column (stars
    /// above <c>PopulationAverage.HaloHeightLy</c> are <c>exp(−2000 / DiscScaleHeightLy)</c> of it) and weighted by V flux,
    /// as <see cref="CloudAggregator"/> mixes them. Between the arms and inside the arms' start radius it leans toward the
    /// halo (old) population's colour, since the average's young stars live in the arms; toward the centre it turns to a
    /// 4 000 K gold as <c>exp(−(R / (1.3 · BulgeRadiusLy))²)</c>.</item>
    /// <item>Young ridge: blue-white light (an 18 000 K star's colour) added along each arm, centred
    /// <see cref="RidgeOffsetSigma"/> arm widths σ from the crest, with a <c>(1 − u²)³</c> profile of half-width
    /// <see cref="RidgeHalfWidthSigma"/> σ and a peak of <see cref="YoungRidgeGain"/> × the local radial density. Noise
    /// breaks it into clumps strung along the arm. Like the arms, it fades in over 3 000 ly past the arms' start.</item>
    /// <item>Dust lanes: along one edge of each arm, centred <see cref="LaneOffsetSigma"/> σ from the crest, half-width
    /// <see cref="LaneHalfWidthSigma"/> σ, absorbing up to <see cref="LaneDepth"/> of the light (slightly more blue than red),
    /// broken into streaks by noise. The offset is positive: behind the arm in the sense the disc turns
    /// (<see cref="Browse.GalacticOrbitModel"/>: clockwise seen from +Z, toward lower azimuth, so behind is higher
    /// azimuth), where gas catches up with the arm and is compressed; the young ridge and H II regions lie just downstream.
    /// <see cref="SpiralArms"/>' arms open counter-clockwise, so they trail the rotation and the lanes sit on their inner,
    /// concave edge, as in real spiral galaxies. Lanes begin 4 000 ly inside the arms' start radius, so dust also spirals in toward the bulge, and fade
    /// out toward the rim.</item>
    /// <item>Knots: pink H II regions (the sky's emission-nebula colour) between lane and ridge, and blue-white young
    /// clusters on the ridge. One candidate per cell of a grid, kept with a chance that rises steeply toward its place on
    /// the arm and falls off toward the rim; position, size and brightness come from the seed through the knots' own hash
    /// streams (one <see cref="Draw"/> per cell, every draw made). Brightness is relative to the local density.</item>
    /// <item>Texture noise is seeded from the seed too, and sampled in spiral coordinates (along and across the arms, see
    /// <c>GalaxyLook.RenderRows</c>), so clumps and dust streaks follow the arms at every radius.</item>
    /// </list>
    /// <para><b>Tone mapping.</b> Light is in units of the centre's column density. Its largest channel I goes through an
    /// asinh stretch, <c>asinh(I / β) / asinh(I_sat / β)</c> with β = <see cref="StretchSoftening"/> and I_sat =
    /// <see cref="StretchSaturation"/>, so arm crests stay visible to 50 000 ly (about 0.004 there) while the core reaches 1.
    /// Above <see cref="ShoulderKnee"/> a tanh shoulder rolls the value off toward 1 and the colour blends toward white, so
    /// the core saturates to a warm white instead of clipping one channel. The sRGB-encoded hue, its saturation raised by
    /// <see cref="ColourSaturation"/>, is scaled so the mean of its channels is the display value (a blue arm reads as
    /// bright as a yellow disc of the same light); a channel pushed past 1 spills into whiteness.</para>
    /// <para><b>Mips</b> are 2 × 2 box filters of the level above in linear light (mip 0 decoded from its bytes, lower
    /// levels kept as floats), each re-encoded to sRGB.</para>
    /// <para><b>Cost.</b> About 0.5 s on one thread at 1024² under CoreCLR (Mono roughly twice that); blocks of rows render
    /// in parallel. Every texel depends only on its own position, so the bytes are the same at any thread count.</para>
    /// </summary>
    public static class GalaxyImageBaker
    {
        /// <summary>Bumped whenever the look changes, so cached images are rebaked.</summary>
        public const int Version = 2;

        /// <summary>Largest accepted <c>size</c> (64 MB at mip 0).</summary>
        public const int MaxSize = 4096;

        /// <summary>Exact density samples averaged per texel of mip 0 (its corners).</summary>
        public const int SamplesPerTexel = 4;

        /// <summary>Asinh softening β, in units of the centre's column density: below it the stretch is linear.</summary>
        public const double StretchSoftening = 0.012;

        /// <summary>Light (units of the centre's column density) that the stretch maps to display value 1, before the shoulder.</summary>
        public const double StretchSaturation = 0.8;

        /// <summary>Display value where the soft shoulder and the blend toward white begin.</summary>
        public const double ShoulderKnee = 0.86;

        /// <summary>Saturation gain on the sRGB hue (1 = as mixed).</summary>
        public const double ColourSaturation = 1.15;

        /// <summary>Peak light of the young ridge, in units of the local radial density (before clumping).</summary>
        public const double YoungRidgeGain = 1.5;

        /// <summary>Angular offset of the young ridge's centre from the arm's crest, in arm widths σ (toward the lane).</summary>
        public const double RidgeOffsetSigma = 0.45;

        /// <summary>Half-width of the young ridge's support, in arm widths σ.</summary>
        public const double RidgeHalfWidthSigma = 1.1;

        /// <summary>Angular offset of a dust lane's centre from its arm's crest, in arm widths σ (positive: behind the arm in the
        /// clockwise rotation, on its inner edge).</summary>
        public const double LaneOffsetSigma = 1.1;

        /// <summary>Half-width of a dust lane, in arm widths σ.</summary>
        public const double LaneHalfWidthSigma = 0.5;

        /// <summary>Largest fraction of light a dust lane absorbs.</summary>
        public const double LaneDepth = 0.85;

        private const int RowsPerBlock = 8;

        /// <summary>Runs <see cref="Bake(ulong, GalaxyParameters, int, CancellationToken)"/> on a thread-pool thread.</summary>
        public static Task<GalaxyImageData> BakeAsync(ulong seed, GalaxyParameters parameters, int size = 1024,
            CancellationToken cancellation = default) =>
            Task.Factory.StartNew(() => Bake(seed, parameters, size, cancellation), cancellation, TaskCreationOptions.DenyChildAttach,
                TaskScheduler.Default);

        /// <summary>Bakes the image with <paramref name="size"/>² texels at mip 0 (a power of two up to <see cref="MaxSize"/>), on all cores.</summary>
        public static GalaxyImageData Bake(ulong seed, GalaxyParameters parameters, int size = 1024, CancellationToken cancellation = default) =>
            Bake(seed, parameters, size, -1, cancellation);

        /// <summary>
        /// Bakes on at most <paramref name="maxDegreeOfParallelism"/> threads (−1: all cores, 1: the calling thread only). The
        /// bytes do not depend on it.
        /// </summary>
        public static GalaxyImageData Bake(ulong seed, GalaxyParameters parameters, int size, int maxDegreeOfParallelism,
            CancellationToken cancellation = default)
        {
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            if (size < 1 || size > MaxSize || (size & (size - 1)) != 0) throw new ArgumentOutOfRangeException(nameof(size));
            if (maxDegreeOfParallelism == 0 || maxDegreeOfParallelism < -1) throw new ArgumentOutOfRangeException(nameof(maxDegreeOfParallelism));
            cancellation.ThrowIfCancellationRequested();

            var look = new GalaxyLook(seed, parameters);
            double half = parameters.MaxRadiusLy;
            KnotBins knots = look.BinKnots(size, half);
            int levels = Imaging.Dxt.MipCount(size, size);
            int total = 0;
            for (int l = 0; l < levels; l++)
            {
                int n = Math.Max(1, size >> l);
                total += 4 * n * n;
            }
            var rgba = new byte[total];
            var linear = new float[size * size * 3];

            int blocks = (size + RowsPerBlock - 1) / RowsPerBlock;
            if (maxDegreeOfParallelism == 1)
            {
                for (int b = 0; b < blocks; b++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    look.RenderRows(b * RowsPerBlock, Math.Min(size, (b + 1) * RowsPerBlock), size, half, knots, rgba, linear);
                }
            }
            else
            {
                var options = new ParallelOptions { MaxDegreeOfParallelism = maxDegreeOfParallelism, CancellationToken = cancellation };
                Parallel.For(0, blocks, options,
                    b => look.RenderRows(b * RowsPerBlock, Math.Min(size, (b + 1) * RowsPerBlock), size, half, knots, rgba, linear));
            }

            cancellation.ThrowIfCancellationRequested();
            BuildMips(rgba, linear, size, levels);
            return new GalaxyImageData(seed, size, half, rgba);
        }

        /// <summary>Each level from the one above: 2 × 2 box filter of linear light, then sRGB-encoded.</summary>
        private static void BuildMips(byte[] rgba, float[] linear, int size, int levels)
        {
            float[] src = linear;
            int n = size, offset = 4 * size * size;
            for (int l = 1; l < levels; l++)
            {
                int m = Math.Max(1, n / 2);
                var dst = new float[m * m * 3];
                for (int y = 0; y < m; y++)
                {
                    int y0 = Math.Min(2 * y, n - 1), y1 = Math.Min(2 * y + 1, n - 1);
                    for (int x = 0; x < m; x++)
                    {
                        int x0 = Math.Min(2 * x, n - 1), x1 = Math.Min(2 * x + 1, n - 1);
                        int a = 3 * (y0 * n + x0), b = 3 * (y0 * n + x1), c = 3 * (y1 * n + x0), d = 3 * (y1 * n + x1);
                        int o = 3 * (y * m + x), p = offset + 4 * (y * m + x);
                        for (int k = 0; k < 3; k++)
                        {
                            float v = (src[a + k] + src[b + k] + src[c + k] + src[d + k]) * 0.25f;
                            dst[o + k] = v;
                            rgba[p + k] = SrgbBytes.Encode(v);
                        }
                        rgba[p + 3] = 255;
                    }
                }
                offset += 4 * m * m;
                src = dst;
                n = m;
            }
        }
    }

    /// <summary>Knot indices binned by 8 × 8-texel blocks of mip 0 (compressed rows, knot order within a bin).</summary>
    internal sealed class KnotBins
    {
        internal const int BinTexels = 8;

        internal KnotBins(int binsPerSide, int[] start, int[] items)
        {
            BinsPerSide = binsPerSide;
            Start = start;
            Items = items;
        }

        internal int BinsPerSide { get; }

        /// <summary>Bin b's knots are Items[Start[b] … Start[b + 1] − 1].</summary>
        internal int[] Start { get; }

        internal int[] Items { get; }
    }

    /// <summary>The galaxy image's model: density, colours, dust and knots. Immutable after construction; thread-safe.</summary>
    internal sealed class GalaxyLook
    {
        private const ulong StreamBase = 0x4741_4C49_4D47_0000UL; // "GALIMG"; append new streams, never renumber
        private const ulong HiiStream = StreamBase + 1;
        private const ulong ClusterStream = StreamBase + 2;
        private const ulong DustNoiseStream = StreamBase + 3;
        private const ulong YoungNoiseStream = StreamBase + 4;

        private const double ArmFadeLy = 3000; // SpiralArms.DensityFactor's fade-in length
        private const double LaneLeadLy = 4000;
        // Texture noise in spiral coordinates (see RenderRows): features per unit, which is R·sin(pitch) light-years at
        // radius R (4 300 ly at 20 000 ly), and how many times longer a feature is along the arm than across it.
        private const double ClumpFrequency = 4.0, ClumpElongation = 2;
        private const double DustFrequency = 2.6, DustElongation = 4;
        private const double KnotFalloffLy = 24000;

        /// <summary>The sky's emission-nebula pink (DeepSkyGenerator), sRGB.</summary>
        private static readonly SrgbColor HiiPink = new SrgbColor(1f, 0.35f, 0.45f);

        /// <summary>The blackbody table's 4 000 K (#FFDEB3) and 18 000 K (#9DBFFF), sRGB (constants, so no table lookup).</summary>
        private static readonly SrgbColor Gold = new SrgbColor(1f, 0xDE / 255f, 0xB3 / 255f);
        private static readonly SrgbColor BlueWhite = new SrgbColor(0x9D / 255f, 0xBF / 255f, 1f);

        private readonly SpiralArms _arms;
        private readonly bool _hasArms;
        private readonly double _maxR, _maxR2, _scaleLength, _armStart, _sigma, _mean, _contrast;
        private readonly double _laneCentre, _laneHalfWidth, _laneStart, _laneEnd, _ridgeCentre, _ridgeHalfWidth;
        private readonly double _cotPitch, _alongScale;
        private readonly double _invBulge2;
        private readonly double _invStretch, _invAsinhSat;
        private readonly GradientNoise3 _dustNoise, _youngNoise;

        // Linear colours, largest channel 1.
        private readonly double[] _base, _old, _young, _bulge;

        // Knots: centre (ly), reach (ly) and linear amplitude per channel (units of the centre's column density).
        private readonly double[] _kx, _ky, _kReach, _kr, _kg, _kb;

        internal GalaxyLook(ulong seed, GalaxyParameters p)
        {
            _arms = new SpiralArms(p);
            _hasArms = p.ArmCount > 0 && p.ArmContrastPerMille > 0;
            _maxR = p.MaxRadiusLy;
            _maxR2 = _maxR * _maxR;
            _scaleLength = p.DiscScaleLengthLy;
            _armStart = p.ArmStartRadiusLy;
            // SpiralArms' private constants, computed the same way so ColumnDensity matches DensityFactor to the bit.
            _sigma = p.ArmWidthMilliRad / 1000.0;
            double period = p.ArmCount > 0 ? DetMath.TwoPi / p.ArmCount : DetMath.TwoPi;
            _mean = p.ArmCount > 0 ? _sigma * DetMath.Sqrt(DetMath.TwoPi) / period : 0;
            _contrast = p.ArmContrastPerMille / 1000.0;

            _laneCentre = GalaxyImageBaker.LaneOffsetSigma * _sigma;
            _laneHalfWidth = GalaxyImageBaker.LaneHalfWidthSigma * _sigma;
            _laneStart = _armStart - LaneLeadLy;
            _laneEnd = 0.9 * _maxR;
            _ridgeCentre = GalaxyImageBaker.RidgeOffsetSigma * _sigma;
            _ridgeHalfWidth = GalaxyImageBaker.RidgeHalfWidthSigma * _sigma;
            double pitch = p.ArmPitchDeciDeg / 10.0 * DetMath.Pi / 180;
            _cotPitch = DetMath.Cos(pitch) / DetMath.Sin(pitch);
            _alongScale = 1 + _cotPitch * _cotPitch;
            double bulge = 1.3 * p.BulgeRadiusLy;
            _invBulge2 = 1 / (bulge * bulge);
            _invStretch = 1 / GalaxyImageBaker.StretchSoftening;
            _invAsinhSat = 1 / Asinh(GalaxyImageBaker.StretchSaturation / GalaxyImageBaker.StretchSoftening);

            _dustNoise = new GradientNoise3(AddressHash.Of(seed, DustNoiseStream));
            _youngNoise = new GradientNoise3(AddressHash.Of(seed, YoungNoiseStream));

            PopulationAverage disc = PopulationAverage.Disc, halo = PopulationAverage.Halo;
            double haloShare = DetMath.Exp(-PopulationAverage.HaloHeightLy / p.DiscScaleHeightLy);
            double discShare = 1 - haloShare;
            _base = Normalised(discShare * disc.VFluxR + haloShare * halo.VFluxR, discShare * disc.VFluxG + haloShare * halo.VFluxG,
                discShare * disc.VFluxB + haloShare * halo.VFluxB);
            _old = Normalised(halo.VFluxR, halo.VFluxG, halo.VFluxB);
            _young = Linear(BlueWhite);
            _bulge = Linear(Gold);

            var knots = new KnotList();
            if (_hasArms)
            {
                // H II regions: between the lane and the crest, sparse, bright and pink.
                knots.Add(this, seed, HiiStream, 800, 0.7, 0.6, 0.35, 180, 560, 1.2, 4.5, Linear(HiiPink));
                // Young clusters: on the young ridge, more of them, fainter, blue-white.
                knots.Add(this, seed, ClusterStream, 420, 0.5, 0.45, 0.5, 150, 400, 0.4, 1.5, _young);
            }
            _kx = knots.X.ToArray();
            _ky = knots.Y.ToArray();
            _kReach = knots.Reach.ToArray();
            _kr = knots.R.ToArray();
            _kg = knots.G.ToArray();
            _kb = knots.B.ToArray();
        }

        internal int KnotCount => _kx.Length;

        internal double ArmSigma => _sigma;

        internal double ArmStartLy => _armStart;

        /// <summary>
        /// Column density at (x, y) in units of the centre's: <c>exp(−R / h) × SpiralArms.DensityFactor(x, y)</c>, bit for
        /// bit, and 0 beyond the rim. Also the arm strength (fade-in × the arm's Gaussian profile: 1 on a crest where the arms
        /// have fully faded in, about 0.08 midway between arms) and
        /// the nearest arm's angular offset (π where there are no arms or the point lies inside the lanes' start radius).
        /// </summary>
        internal double ColumnDensity(double x, double y, out double crest, out double offset) =>
            ColumnDensity(x, y, out _, out crest, out offset, out _);

        /// <summary><see cref="ColumnDensity(double, double, out double, out double)"/>, with the arm density factor (1 without arms) and the nearest arm (−1 when not computed).</summary>
        internal double ColumnDensity(double x, double y, out double factor, out double crest, out double offset, out int arm)
        {
            arm = -1;
            factor = 1;
            crest = 0;
            offset = DetMath.Pi;
            double rr = x * x + y * y;
            if (rr > _maxR2) return 0;
            double r = DetMath.Sqrt(rr);
            double radial = DetMath.Exp(-r / _scaleLength);
            if (!_hasArms || r <= _laneStart) return radial;
            (arm, offset) = _arms.Nearest(x, y);
            double fade = DetMath.Clamp((r - _armStart) / ArmFadeLy, 0, 1);
            if (fade == 0) return radial;
            // SpiralArms.DensityFactor, operation for operation.
            double g = DetMath.Exp(-offset * offset / (2 * _sigma * _sigma));
            factor = 1 + fade * _contrast * (g - _mean);
            if (factor < 0.1) factor = 0.1;
            crest = fade * g;
            return radial * factor;
        }

        /// <summary>Dust lane weight (0–1) at a radius and arm offset, before patchiness.</summary>
        private double Lane(double r, double offset)
        {
            double u = (offset - _laneCentre) / _laneHalfWidth;
            double u2 = u * u;
            if (!(u2 < 1)) return 0;
            double fadeIn = DetMath.Clamp((r - _laneStart) / LaneLeadLy, 0, 1);
            double fadeOut = DetMath.Clamp((_laneEnd - r) / (0.4 * _maxR), 0, 1);
            double k = 1 - u2;
            return fadeIn * fadeOut * k * k;
        }

        /// <summary>Young-ridge profile (0–1) at an arm offset: <c>(1 − u²)³</c> with u = (offset − centre) / half-width.</summary>
        private double Ridge(double offset)
        {
            double u = (offset - _ridgeCentre) / _ridgeHalfWidth;
            double u2 = u * u;
            if (!(u2 < 1)) return 0;
            double k = 1 - u2;
            return k * k * k;
        }

        /// <summary>Renders texel rows [<paramref name="row0"/>, <paramref name="row1"/>) of mip 0.</summary>
        internal void RenderRows(int row0, int row1, int size, double half, KnotBins bins, byte[] rgba, float[] linear)
        {
            double texel = 2 * half / size;
            int cols = size + 1, cornerRows = row1 - row0 + 1;
            // Per corner: density, density × crest, young-ridge light, density × lane, and the arm coordinates.
            int count = cornerRows * cols;
            var sig = new double[count];
            var crestSig = new double[count];
            var ridgeLight = new double[count];
            var laneSig = new double[count];
            var offsets = new double[count];
            var armOf = new int[count];
            double reach2 = (_maxR + texel) * (_maxR + texel);
            for (int cj = 0; cj < cornerRows; cj++)
            {
                double y = -half + (row0 + cj) * texel;
                for (int ci = 0; ci < cols; ci++)
                {
                    double x = -half + ci * texel;
                    int c = cj * cols + ci;
                    offsets[c] = DetMath.Pi;
                    double s = ColumnDensity(x, y, out double factor, out double crest, out double offset, out int arm);
                    if (s <= 0) continue;
                    sig[c] = s;
                    crestSig[c] = s * crest;
                    offsets[c] = offset;
                    armOf[c] = arm;
                    if (offset < DetMath.Pi)
                    {
                        double r = DetMath.Sqrt(x * x + y * y);
                        laneSig[c] = s * Lane(r, offset);
                        double fade = DetMath.Clamp((r - _armStart) / ArmFadeLy, 0, 1);
                        if (fade > 0) ridgeLight[c] = s / factor * fade * Ridge(offset); // radial density × fade × profile
                    }
                }
            }

            float[] toLinear = SrgbBytes.ToLinear;
            for (int row = row0; row < row1; row++)
            {
                double yc = -half + (row + 0.5) * texel;
                int binRow = row / KnotBins.BinTexels;
                int c0 = (row - row0) * cols;
                for (int col = 0; col < size; col++)
                {
                    int o = 4 * (row * size + col);
                    rgba[o + 3] = 255;
                    double xc = -half + (col + 0.5) * texel;
                    double rc2 = xc * xc + yc * yc;
                    if (rc2 > reach2) continue; // black (the linear copy is already 0)

                    int a = c0 + col, b = a + cols;
                    double s = 0.25 * (sig[a] + sig[a + 1] + sig[b] + sig[b + 1]);
                    double crest = s > 0 ? 0.25 * (crestSig[a] + crestSig[a + 1] + crestSig[b] + crestSig[b + 1]) / s : 0;
                    double lane = s > 0 ? 0.25 * (laneSig[a] + laneSig[a + 1] + laneSig[b] + laneSig[b + 1]) / s : 0;
                    double ridge = 0.25 * (ridgeLight[a] + ridgeLight[a + 1] + ridgeLight[b] + ridgeLight[b + 1]);
                    double rc = DetMath.Sqrt(rc2);

                    // Spiral coordinates for texture. With k = cot(pitch), "across" = the arm offset is constant along an
                    // arm and "along" = (1 + k²)·ln R + k·offset is constant across it (on the orthogonal spirals); both
                    // advance R·sin(pitch) light-years per unit, so noise in them is not sheared. Arms are decorrelated.
                    double offset = offsets[a];
                    bool onArm = offset < DetMath.Pi && rc > 1;
                    double along = 0, across = 0;
                    if (onArm)
                    {
                        along = _alongScale * DetMath.Log(rc / _armStart) + _cotPitch * offset;
                        across = offset + 7.3 * armOf[a];
                    }

                    Hue(rc, crest, out double hr, out double hg, out double hb);
                    double r = s * hr, g = s * hg, bl = s * hb;

                    // Young stars: a narrow ridge along each arm, broken into clumps.
                    if (ridge > 0 && onArm)
                    {
                        double n = _youngNoise.Fbm(along * (ClumpFrequency / ClumpElongation), across * ClumpFrequency, 2.3, 3, 2.2, 0.5);
                        double light = ridge * GalaxyImageBaker.YoungRidgeGain * DetMath.Clamp(1 + 2.2 * n, 0, 3);
                        r += light * _young[0];
                        g += light * _young[1];
                        bl += light * _young[2];
                    }

                    // Dust: lanes broken into streaks along the arm, slightly redder transmission.
                    if (lane > 0 && onArm)
                    {
                        double n = _dustNoise.Fbm(along * (DustFrequency / DustElongation), across * DustFrequency, 0.71, 3, 2.0, 0.55);
                        double d = lane * GalaxyImageBaker.LaneDepth * DetMath.Clamp(0.6 + 1.1 * n, 0, 1);
                        r *= 1 - 0.8 * d;
                        g *= 1 - 0.9 * d;
                        bl *= 1 - d;
                    }

                    int bin = binRow * bins.BinsPerSide + col / KnotBins.BinTexels;
                    for (int k = bins.Start[bin], end = bins.Start[bin + 1]; k < end; k++)
                    {
                        int i = bins.Items[k];
                        double dx = xc - _kx[i], dy = yc - _ky[i];
                        double q = (dx * dx + dy * dy) / (_kReach[i] * _kReach[i]);
                        if (!(q < 1)) continue;
                        double w = 1 - q;
                        w = w * w * w;
                        r += _kr[i] * w;
                        g += _kg[i] * w;
                        bl += _kb[i] * w;
                    }

                    ToneMap(r, g, bl, rgba, o);
                    int li = 3 * (row * size + col);
                    linear[li] = toLinear[rgba[o]];
                    linear[li + 1] = toLinear[rgba[o + 1]];
                    linear[li + 2] = toLinear[rgba[o + 2]];
                }
            }
        }

        /// <summary>
        /// The image's layers kept apart for the volumetric map (deep-sky plan step 5), texel rows [<paramref name="row0"/>,
        /// <paramref name="row1"/>) of a <paramref name="size"/>² grid: the disc's light (density × hue), the young light
        /// (ridge and knots), and the dust lanes' absorbed fraction <c>d</c> (0–<see cref="GalaxyImageBaker.LaneDepth"/>). The
        /// same samples, noise and knots as <see cref="RenderRows"/>, without tone mapping, so a face-on column through the
        /// volume gives the image's light. Linear, units of the centre's column density. Each layer is 4 floats per texel
        /// (RGB and one spare); the lane fraction goes into the disc layer's fourth value.
        /// </summary>
        internal void LayerRows(int row0, int row1, int size, double half, KnotBins bins, float[] disc, float[] young)
        {
            double texel = 2 * half / size;
            int cols = size + 1, cornerRows = row1 - row0 + 1;
            int count = cornerRows * cols;
            var sig = new double[count];
            var crestSig = new double[count];
            var ridgeLight = new double[count];
            var laneSig = new double[count];
            var offsets = new double[count];
            var armOf = new int[count];
            double reach2 = (_maxR + texel) * (_maxR + texel);
            for (int cj = 0; cj < cornerRows; cj++)
            {
                double y = -half + (row0 + cj) * texel;
                for (int ci = 0; ci < cols; ci++)
                {
                    double x = -half + ci * texel;
                    int c = cj * cols + ci;
                    offsets[c] = DetMath.Pi;
                    double s = ColumnDensity(x, y, out double factor, out double crest, out double offset, out int arm);
                    if (s <= 0) continue;
                    sig[c] = s;
                    crestSig[c] = s * crest;
                    offsets[c] = offset;
                    armOf[c] = arm;
                    if (offset < DetMath.Pi)
                    {
                        double r = DetMath.Sqrt(x * x + y * y);
                        laneSig[c] = s * Lane(r, offset);
                        double fade = DetMath.Clamp((r - _armStart) / ArmFadeLy, 0, 1);
                        if (fade > 0) ridgeLight[c] = s / factor * fade * Ridge(offset);
                    }
                }
            }

            for (int row = row0; row < row1; row++)
            {
                double yc = -half + (row + 0.5) * texel;
                int binRow = row / KnotBins.BinTexels;
                int c0 = (row - row0) * cols;
                for (int col = 0; col < size; col++)
                {
                    int o = 4 * (row * size + col);
                    double xc = -half + (col + 0.5) * texel;
                    double rc2 = xc * xc + yc * yc;
                    if (rc2 > reach2) continue;

                    int a = c0 + col, b = a + cols;
                    double s = 0.25 * (sig[a] + sig[a + 1] + sig[b] + sig[b + 1]);
                    double crest = s > 0 ? 0.25 * (crestSig[a] + crestSig[a + 1] + crestSig[b] + crestSig[b + 1]) / s : 0;
                    double lane = s > 0 ? 0.25 * (laneSig[a] + laneSig[a + 1] + laneSig[b] + laneSig[b + 1]) / s : 0;
                    double ridge = 0.25 * (ridgeLight[a] + ridgeLight[a + 1] + ridgeLight[b] + ridgeLight[b + 1]);
                    double rc = DetMath.Sqrt(rc2);

                    double offset = offsets[a];
                    bool onArm = offset < DetMath.Pi && rc > 1;
                    double along = 0, across = 0;
                    if (onArm)
                    {
                        along = _alongScale * DetMath.Log(rc / _armStart) + _cotPitch * offset;
                        across = offset + 7.3 * armOf[a];
                    }

                    Hue(rc, crest, out double hr, out double hg, out double hb);
                    disc[o] = (float)(s * hr);
                    disc[o + 1] = (float)(s * hg);
                    disc[o + 2] = (float)(s * hb);

                    double yr = 0, yg = 0, yb = 0;
                    if (ridge > 0 && onArm)
                    {
                        double n = _youngNoise.Fbm(along * (ClumpFrequency / ClumpElongation), across * ClumpFrequency, 2.3, 3, 2.2, 0.5);
                        double light = ridge * GalaxyImageBaker.YoungRidgeGain * DetMath.Clamp(1 + 2.2 * n, 0, 3);
                        yr += light * _young[0];
                        yg += light * _young[1];
                        yb += light * _young[2];
                    }
                    if (lane > 0 && onArm)
                    {
                        double n = _dustNoise.Fbm(along * (DustFrequency / DustElongation), across * DustFrequency, 0.71, 3, 2.0, 0.55);
                        disc[o + 3] = (float)(lane * GalaxyImageBaker.LaneDepth * DetMath.Clamp(0.6 + 1.1 * n, 0, 1));
                    }

                    int bin = binRow * bins.BinsPerSide + col / KnotBins.BinTexels;
                    for (int k = bins.Start[bin], end = bins.Start[bin + 1]; k < end; k++)
                    {
                        int i = bins.Items[k];
                        double dx = xc - _kx[i], dy = yc - _ky[i];
                        double q = (dx * dx + dy * dy) / (_kReach[i] * _kReach[i]);
                        if (!(q < 1)) continue;
                        double w = 1 - q;
                        w = w * w * w;
                        yr += _kr[i] * w;
                        yg += _kg[i] * w;
                        yb += _kb[i] * w;
                    }
                    young[o] = (float)yr;
                    young[o + 1] = (float)yg;
                    young[o + 2] = (float)yb;
                }
            }
        }

        /// <summary>The colour of the density's light at a texel (linear, largest channel 1).</summary>
        private void Hue(double r, double crest, out double hr, out double hg, out double hb)
        {
            double armFade = _hasArms ? DetMath.Clamp((r - _armStart) / ArmFadeLy, 0, 1) : 0;
            // Older light between the arms and in the inner disc.
            double old = 0.65 * (1 - armFade) + 0.7 * armFade * (1 - crest) * (1 - crest);
            hr = _base[0] + (_old[0] - _base[0]) * old;
            hg = _base[1] + (_old[1] - _base[1]) * old;
            hb = _base[2] + (_old[2] - _base[2]) * old;
            double w = 0.9 * DetMath.Exp(-r * r * _invBulge2);
            hr += (_bulge[0] - hr) * w;
            hg += (_bulge[1] - hg) * w;
            hb += (_bulge[2] - hb) * w;
            double m = hr > hg ? (hr > hb ? hr : hb) : (hg > hb ? hg : hb);
            hr /= m;
            hg /= m;
            hb /= m;
        }

        private void ToneMap(double r, double g, double b, byte[] rgba, int o)
        {
            double max = r > g ? (r > b ? r : b) : (g > b ? g : b);
            if (!(max > 0)) return;
            double v = Asinh(max * _invStretch) * _invAsinhSat;
            double knee = GalaxyImageBaker.ShoulderKnee;
            double white = 0;
            if (v > knee)
            {
                double t = (v - knee) / (1 - knee);
                white = 0.85 * t * t / (1 + t * t);
                v = knee + (1 - knee) * Tanh(t);
            }
            double sat = GalaxyImageBaker.ColourSaturation;
            double er = Saturate(SrgbBytes.Encode(r / max) / 255.0, sat);
            double eg = Saturate(SrgbBytes.Encode(g / max) / 255.0, sat);
            double eb = Saturate(SrgbBytes.Encode(b / max) / 255.0, sat);
            // Scale the hue so the mean of its channels, not its largest, is the display value: a blue arm then reads as
            // bright as a yellow disc of the same light.
            double scale = v * 3 / (er + eg + eb);
            er *= scale;
            eg *= scale;
            eb *= scale;
            double top = er > eg ? (er > eb ? er : eb) : (eg > eb ? eg : eb);
            if (top > 1)
            {
                // Out of range: keep the hue's direction and spend the excess on whiteness.
                double spill = 1 - 1 / top;
                er = er / top + (1 - er / top) * spill;
                eg = eg / top + (1 - eg / top) * spill;
                eb = eb / top + (1 - eb / top) * spill;
            }
            er += (1 - er) * white;
            eg += (1 - eg) * white;
            eb += (1 - eb) * white;
            rgba[o] = ToByte(er);
            rgba[o + 1] = ToByte(eg);
            rgba[o + 2] = ToByte(eb);
        }

        /// <summary>Pushes an encoded channel of a hue whose largest channel is 1 away from white.</summary>
        private static double Saturate(double e, double gain)
        {
            double s = 1 - gain * (1 - e);
            return s < 0 ? 0 : s;
        }

        /// <summary>Knot indices per 8 × 8-texel bin of a <paramref name="size"/>² image, each knot in every bin its reach touches.</summary>
        internal KnotBins BinKnots(int size, double half)
        {
            int per = (size + KnotBins.BinTexels - 1) / KnotBins.BinTexels;
            double binLy = 2 * half / size * KnotBins.BinTexels;
            var start = new int[per * per + 1];
            var x0 = new int[_kx.Length];
            var x1 = new int[_kx.Length];
            var y0 = new int[_kx.Length];
            var y1 = new int[_kx.Length];
            for (int i = 0; i < _kx.Length; i++)
            {
                x0[i] = BinOf(_kx[i] - _kReach[i], half, binLy, per);
                x1[i] = BinOf(_kx[i] + _kReach[i], half, binLy, per);
                y0[i] = BinOf(_ky[i] - _kReach[i], half, binLy, per);
                y1[i] = BinOf(_ky[i] + _kReach[i], half, binLy, per);
                for (int by = y0[i]; by <= y1[i]; by++)
                    for (int bx = x0[i]; bx <= x1[i]; bx++)
                        start[by * per + bx + 1]++;
            }
            for (int bin = 0; bin < per * per; bin++) start[bin + 1] += start[bin];
            var items = new int[start[per * per]];
            var fill = new int[per * per];
            for (int i = 0; i < _kx.Length; i++)
                for (int by = y0[i]; by <= y1[i]; by++)
                    for (int bx = x0[i]; bx <= x1[i]; bx++)
                    {
                        int bin = by * per + bx;
                        items[start[bin] + fill[bin]++] = i;
                    }
            return new KnotBins(per, start, items);
        }

        private static int BinOf(double v, double half, double binLy, int per)
        {
            double f = DetMath.Floor((v + half) / binLy);
            return f < 0 ? 0 : f >= per ? per - 1 : (int)f;
        }

        private static byte ToByte(double v)
        {
            if (!(v > 0)) return 0;
            if (v >= 1) return 255;
            return (byte)(int)(v * 255 + 0.5);
        }

        private static double Asinh(double x) => DetMath.Log(x + DetMath.Sqrt(x * x + 1));

        private static double Tanh(double x)
        {
            double e = DetMath.Exp(-2 * x);
            return (1 - e) / (1 + e);
        }

        private static double[] Linear(SrgbColor c) => Normalised(SrgbBytes.Decode(c.R), SrgbBytes.Decode(c.G), SrgbBytes.Decode(c.B));

        private static double[] Normalised(double r, double g, double b)
        {
            double m = r > g ? (r > b ? r : b) : (g > b ? g : b);
            return m > 0 ? new[] { r / m, g / m, b / m } : new double[3];
        }

        /// <summary>Knots under construction, in the order they are found.</summary>
        private sealed class KnotList
        {
            internal readonly List<double> X = new List<double>(), Y = new List<double>(), Reach = new List<double>();
            internal readonly List<double> R = new List<double>(), G = new List<double>(), B = new List<double>();

            /// <summary>
            /// One candidate per <paramref name="cellLy"/> grid cell over the disc, rows from −y, cells from −x. Kept with chance
            /// <c>pMax · w²</c>, where <c>w = fade · exp(−(R − ArmStart) / KnotFalloffLy) · exp(−(offset − c)² / (2 s²))</c>
            /// with c = <paramref name="centreSigma"/>·σ and s = <paramref name="widthSigma"/>·σ around the nearest arm. Reach
            /// and amplitude (in units of the local column density) are log-uniform.
            /// </summary>
            internal void Add(GalaxyLook look, ulong seed, ulong stream, double cellLy, double pMax, double centreSigma, double widthSigma,
                double minReachLy, double maxReachLy, double minAmp, double maxAmp, double[] colour)
            {
                double sigma = look.ArmSigma, centre = centreSigma * sigma, width = widthSigma * sigma;
                int n = (int)DetMath.Floor(look._maxR / cellLy) + 1;
                ulong streamHash = AddressHash.Of(seed, stream);
                for (int cy = -n; cy < n; cy++)
                {
                    ulong rowHash = AddressHash.Combine(streamHash, (long)cy);
                    for (int cx = -n; cx < n; cx++)
                    {
                        var d = new Draw(AddressHash.Combine(rowHash, (long)cx));
                        double chance = d.Uniform();
                        double jx = d.Uniform(), jy = d.Uniform();
                        double reachRoll = d.Uniform();
                        double ampRoll = d.Uniform();
                        if (chance >= pMax) continue;
                        double x = (cx + jx) * cellLy, y = (cy + jy) * cellLy;
                        double s = look.ColumnDensity(x, y, out _, out double offset);
                        if (!(s > 0) || !(offset < DetMath.Pi)) continue;
                        double r = DetMath.Sqrt(x * x + y * y);
                        double fade = DetMath.Clamp((r - look.ArmStartLy) / ArmFadeLy, 0, 1);
                        double u = (offset - centre) / width;
                        // Fewer toward the rim, where the disc is faint and the stretch would turn every knot into a dot.
                        double outer = r > look.ArmStartLy ? DetMath.Exp(-(r - look.ArmStartLy) / KnotFalloffLy) : 1;
                        double w = fade * outer * DetMath.Exp(-0.5 * u * u);
                        if (chance >= pMax * w * w) continue;
                        X.Add(x);
                        Y.Add(y);
                        Reach.Add(minReachLy * DetMath.Exp(DetMath.Log(maxReachLy / minReachLy) * reachRoll));
                        double amp = s * minAmp * DetMath.Exp(DetMath.Log(maxAmp / minAmp) * ampRoll);
                        R.Add(amp * colour[0]);
                        G.Add(amp * colour[1]);
                        B.Add(amp * colour[2]);
                    }
                }
            }
        }
    }
}
