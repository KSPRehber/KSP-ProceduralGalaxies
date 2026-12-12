// Cosmetic sky code, NOT seeded generation: Math.* is fine (docs/determinism.md applies to generated output only).
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Orbits;

namespace ProceduralGalaxies.Core.Sky
{
    /// <summary>A baked star on a face: position in face texture coordinates, energy per channel, footprint.</summary>
    internal struct FarSkyPoint
    {
        public byte Face;

        /// <summary>Face texture coordinates in [0, 1]: s = (sc + 1)/2, t = (tc + 1)/2.</summary>
        public float S, T;

        /// <summary><see cref="SkyExposure"/> energy per channel (full-white pixels).</summary>
        public float R, G, B;

        /// <summary>Drawn width in reference pixels (the sprite size for visible stars, else the minimum).</summary>
        public float SizePx;

        /// <summary>Brighter than the sprite limit after dust: a visible star the near tier does not draw.</summary>
        public bool Visible;
    }

    /// <summary>
    /// Stars the far tier bakes as points: every star brighter than <see cref="FarSkySettings.PointLimitMagnitude"/>
    /// (before dust), except those the near tier draws (brighter than the sprite limit and within the resolve radius).
    /// So past the radius they include the visible stars the near tier cannot reach (bright giants), and everywhere a
    /// field of stars too faint to draw as sprites.
    /// <para><b>Statistical, anchored in galactic space.</b> They are not the generator's stars. For each population
    /// (disc, halo) and each 0.25-mag bin of its luminosity function, space is cut into cubes about a tenth of the
    /// bin's reach (a power of two in ly, fixed per bin). Each cube's hash draws a Poisson count from the expected
    /// density (thinned against an upper bound, heights by the exact vertical profile) and, per star, a position and
    /// one of the population's samples (magnitude and colour). Viewers near each other therefore see the same stars,
    /// shifted by parallax. Hashes only (<see cref="AddressHash"/>, <see cref="Pcg32"/>); results are gathered in a
    /// fixed order, so the output does not depend on thread timing.</para>
    /// <para><b>Brightness:</b> dust and dark clouds dim and redden each star. A star that ends up brighter than the
    /// sprite limit carries <see cref="SkyExposure.SpriteEnergy"/>, like a drawn sprite of that magnitude, and is
    /// spread over the sprite's size; fainter ones carry the linear <see cref="SkyExposure.PointEnergy"/>.</para>
    /// </summary>
    internal static class FarSkyPoints
    {
        /// <summary>Hash stream of the baked stars ("FSSTAR"). Cosmetic: changing it only changes the bake.</summary>
        private const ulong Stream = 0x4653_5354_4152UL;

        private const double MinDistanceLy = 0.05;
        private const double MagPerTau = 2.5 / 2.302585092994046; // 1.0857: magnitudes per unit optical depth

        private readonly struct Pass
        {
            public Pass(FarSkyPopulation pop, int popIndex, int bin, double reach, double cell)
            {
                Pop = pop;
                PopIndex = popIndex;
                Bin = bin;
                Reach = reach;
                Cell = cell;
            }

            public readonly FarSkyPopulation Pop;
            public readonly int PopIndex, Bin;
            public readonly double Reach, Cell;
        }

        /// <summary>
        /// The point limit actually used: <see cref="FarSkySettings.PointLimitMagnitude"/>, lowered in steps (never below
        /// the sprite limit) while the expected number of candidate stars exceeds
        /// <see cref="FarSkySettings.MaxPointCandidates"/>. Dense regions (toward the core) then bake fewer faint points and
        /// keep their light in the diffuse term.
        /// </summary>
        public static double EffectiveLimit(FarSkyRequest request, FarSkyModel model, ParallelOptions options)
        {
            FarSkySettings settings = request.Settings;
            double limit = settings.PointLimitMagnitude, floor = request.Sprites.LimitingMagnitude;
            if (double.IsNegativeInfinity(limit)) return limit;
            for (int round = 0; round < 12; round++)
            {
                double expected = Expected(request, model, limit, options);
                if (expected <= settings.MaxPointCandidates || limit <= floor) break;
                // Counts grow about 10^(0.5 Δm) (between a disc, 0.4, and open space, 0.6).
                double step = Math.Max(0.25, Math.Log10(expected / settings.MaxPointCandidates) / 0.5);
                limit = Math.Max(floor, limit - Math.Ceiling(step * 4) / 4);
            }
            return limit;
        }

        private static double Expected(FarSkyRequest request, FarSkyModel model, double limit, ParallelOptions options)
        {
            var (x0, y0, z0) = request.Viewer.Galactocentric(request.Galaxy);
            Plan(request, model, limit, out List<Pass> passes, out var items);
            var sums = new double[items.Count];
            Parallel.For(0, items.Count, options, i =>
            {
                Pass pass = passes[items[i].pass];
                Run(pass, items[i].iy, items[i].iz, request, model, null, x0, y0, z0, null, null, null, out sums[i]);
            });
            double total = 0;
            foreach (double v in sums) total += v;
            return total;
        }

        /// <summary>One pass per populated bin of each population, and its rows of cubes within reach, in a fixed order.</summary>
        private static void Plan(FarSkyRequest request, FarSkyModel model, double limit, out List<Pass> passes, out List<(int pass, long iy, long iz)> items)
        {
            var (x0, y0, z0) = request.Viewer.Galactocentric(request.Galaxy);
            double maxReach = Math.Sqrt(x0 * x0 + y0 * y0) + model.MaxRadiusLy + Math.Abs(z0) + model.ZCutLy;
            passes = new List<Pass>();
            for (int p = 0; p < 2; p++)
            {
                FarSkyPopulation pop = p == 0 ? FarSkyPopulation.Disc : FarSkyPopulation.Halo;
                for (int b = 0; b < pop.BinCount; b++)
                {
                    if (pop.BinStart[b + 1] == pop.BinStart[b]) continue;
                    double reach = FarSkyDiffuse.TenParsecLy * Math.Pow(10, (limit - pop.BinMag(b)) / 5);
                    if (reach < MinDistanceLy) continue;
                    // The cube size depends on the bin alone (not on the viewer), so every viewer cuts space the same way.
                    double cell = Math.Pow(2, Math.Round(Math.Log(reach / 10) / Math.Log(2)));
                    cell = Math.Max(0.125, Math.Min(8192, cell));
                    passes.Add(new Pass(pop, p, b, Math.Min(reach, maxReach), cell));
                }
            }

            // Work items: one row of cubes (fixed y and z) of one pass each, for load balance.
            items = new List<(int pass, long iy, long iz)>();
            for (int i = 0; i < passes.Count; i++)
            {
                double c = passes[i].Cell, reach = passes[i].Reach;
                long iz0 = (long)Math.Floor(Math.Max(z0 - reach, -model.ZCutLy) / c), iz1 = (long)Math.Floor(Math.Min(z0 + reach, model.ZCutLy) / c);
                long iy0 = (long)Math.Floor((y0 - reach) / c), iy1 = (long)Math.Floor((y0 + reach) / c);
                for (long iz = iz0; iz <= iz1; iz++)
                {
                    double nz = Nearest(z0, iz * c, iz * c + c);
                    for (long iy = iy0; iy <= iy1; iy++)
                    {
                        double ny = Nearest(y0, iy * c, iy * c + c);
                        if (nz * nz + ny * ny <= reach * reach) items.Add((i, iy, iz));
                    }
                }
            }
        }

        public static List<List<FarSkyPoint>> Generate(FarSkyRequest request, FarSkyModel model, FarSkyDiffuse dust, double limit, ParallelOptions options,
            out long candidates)
        {
            var all = new List<List<FarSkyPoint>>();
            candidates = 0;
            if (double.IsNegativeInfinity(limit)) return all;
            var (x0, y0, z0) = request.Viewer.Galactocentric(request.Galaxy);
            Plan(request, model, limit, out List<Pass> passes, out var items);

            // Squared distances within which each sample is brighter than the point limit and the sprite limit.
            var reachLimit = new double[2][];
            var reachSprite = new double[2][];
            for (int p = 0; p < 2; p++)
            {
                FarSkyPopulation pop = p == 0 ? FarSkyPopulation.Disc : FarSkyPopulation.Halo;
                reachLimit[p] = new double[pop.SampleCount];
                reachSprite[p] = new double[pop.SampleCount];
                for (int i = 0; i < pop.SampleCount; i++)
                {
                    reachLimit[p][i] = Reach2(limit, pop.MagV[i]);
                    reachSprite[p][i] = Reach2(request.Sprites.LimitingMagnitude, pop.MagV[i]);
                }
            }

            var ctx = new Context(request, dust);
            var results = new PointChunks?[items.Count];
            var counts = new long[items.Count];
            Parallel.For(0, items.Count, options, i =>
            {
                var chunks = new PointChunks();
                Pass pass = passes[items[i].pass];
                counts[i] = Run(pass, items[i].iy, items[i].iz, request, model, ctx, x0, y0, z0, reachLimit[pass.PopIndex], reachSprite[pass.PopIndex],
                    chunks, out _);
                results[i] = chunks.Lists.Count > 0 ? chunks : null;
            });
            for (int i = 0; i < results.Length; i++)
            {
                if (results[i] != null) all.AddRange(results[i]!.Lists);
                candidates += counts[i];
            }
            return all;
        }

        /// <summary>
        /// One row of cubes' points, in lists of at most <see cref="ChunkPoints"/> in the order they are added (P4-1: one
        /// list per row grew to arrays of 8 MB and more, and KSP's conservative collector often keeps such dropped arrays
        /// for good). The lists follow each other in order, so the points' order is the same.
        /// </summary>
        internal sealed class PointChunks
        {
            /// <summary>Points per list (512 KB of points).</summary>
            public const int ChunkPoints = 16384;

            public readonly List<List<FarSkyPoint>> Lists = new List<List<FarSkyPoint>>();
            private List<FarSkyPoint>? current;

            public void Add(FarSkyPoint p)
            {
                if (current == null || current.Count == ChunkPoints)
                    Lists.Add(current = Lists.Count == 0 ? new List<FarSkyPoint>() : new List<FarSkyPoint>(ChunkPoints));
                current.Add(p);
            }
        }

        private static double Reach2(double limit, double absMag)
        {
            if (double.IsPositiveInfinity(absMag)) return 0;
            double r = FarSkyDiffuse.TenParsecLy * Math.Pow(10, (limit - absMag) / 5);
            return r * r;
        }

        /// <summary>
        /// Places the stars of one row of cubes (or, with no <paramref name="output"/>, only sums their expected candidate
        /// count into <paramref name="expected"/>). Returns the candidates tested.
        /// </summary>
        private static long Run(in Pass pass, long iy, long iz, FarSkyRequest request, FarSkyModel model, Context? ctx, double x0, double y0, double z0,
            double[]? reachLimit2, double[]? reachSprite2, PointChunks? output, out double expected)
        {
            double resolve2 = request.ResolveRadiusLy * request.ResolveRadiusLy;
            double reach = pass.Reach, c = pass.Cell, reach2 = reach * reach;
            double h = model.ScaleHeightLy, rMax = model.MaxRadiusLy;
            GalaxyParametersBound(model, out double n0, out double invRd, out double armMax);
            double fraction = pass.Pop.BinFraction(pass.Bin);
            int start = pass.Pop.BinStart[pass.Bin], span = pass.Pop.BinStart[pass.Bin + 1] - start;
            ulong passHash = AddressHash.Of(request.Seed, Stream, (ulong)(pass.PopIndex * 4096 + pass.Bin));
            passHash = AddressHash.Combine(passHash, BitConverter.DoubleToInt64Bits(c));

            long ix0 = (long)Math.Floor((x0 - reach) / c), ix1 = (long)Math.Floor((x0 + reach) / c);
            Span2 segs = default;
            long tested = 0;
            double za = iz * c, zb = za + c;
            expected = 0;
            double nz = Nearest(z0, za, zb);
            if (nz * nz > reach2) return 0;
            double vertical = VerticalIntegral(za, zb, pass.PopIndex == 1, model.ZCutLy, h, ref segs);
            if (vertical <= 0) return 0;
            double ya = iy * c, yb = ya + c;
            double ny = Nearest(y0, ya, yb);
            {
                for (long ix = ix0; ix <= ix1; ix++)
                {
                    double xa = ix * c, xb = xa + c;
                    double nx = Nearest(x0, xa, xb);
                    if (nx * nx + ny * ny + nz * nz > reach2) continue;
                    // Upper bound of the plane density over the cube, from its point nearest the galactic centre.
                    double gx = Nearest(0, xa, xb), gy = Nearest(0, ya, yb);
                    double rMin = Math.Sqrt(gx * gx + gy * gy);
                    if (rMin > rMax) continue;
                    double bound = n0 * Math.Exp(-rMin * invRd) * armMax;
                    double lambda = bound * c * c * vertical * fraction;
                    if (!(lambda > 1e-12)) continue;
                    expected += lambda;
                    if (output == null) continue;
                    ulong cellHash = AddressHash.Combine(AddressHash.Combine(AddressHash.Combine(passHash, ix), iy), iz);
                    var rng = new Pcg32(cellHash, (cellHash >> 17) ^ 0x5DEECE66DUL);
                    int count = Poisson(ref rng, lambda);
                    for (int k = 0; k < count; k++)
                    {
                        // Viewer-independent draws first (position, thinning, sample), so nearby viewers share the stars.
                        double x = xa + c * U(ref rng), y = ya + c * U(ref rng);
                        double accept = U(ref rng);
                        tested++;
                        model.Plane(x, y, out double n, out _);
                        if (accept * bound >= n) continue;
                        double z = SampleHeight(ref segs, h, U(ref rng));
                        int sample = start + Math.Min(span - 1, (int)(U(ref rng) * span));
                        double dx = x - x0, dy = y - y0, dz = z - z0;
                        double s2 = dx * dx + dy * dy + dz * dz;
                        if (s2 >= reachLimit2![sample] || s2 < MinDistanceLy * MinDistanceLy) continue;
                        if (s2 <= resolve2 && s2 < reachSprite2![sample]) continue; // the near tier draws it
                        double s = Math.Sqrt(s2);
                        output.Add(Make(ctx!, dx / s, dy / s, dz / s, s2, s, pass.Pop, sample, reachSprite2![sample]));
                    }
                }
            }
            return tested;
        }

        private static double U(ref Pcg32 rng) => rng.NextUInt() * (1.0 / 4294967296.0);

        private static FarSkyPoint Make(Context ctx, double dx, double dy, double dz, double s2, double s, FarSkyPopulation pop, int sample,
            double reachSprite2)
        {
            double tau = ctx.Dust.DustDepth(dx, dy, dz, s) + ctx.Dust.CloudDepth(dx, dy, dz, s);
            double unit = ctx.UnitEnergy[pop == FarSkyPopulation.Disc ? 0 : 1][sample];
            Light(pop.MagV[sample], unit, pop.R[sample], pop.G[sample], pop.B[sample], s2, tau, reachSprite2, ctx.Sprites,
                out float r, out float g, out float b, out float size, out bool visible);

            // Galactic -> system (R_sys) -> cube (swap y and z).
            double[] m = ctx.Matrix;
            double cx = m[0] * dx + m[1] * dy + m[2] * dz;
            double cy = m[3] * dx + m[4] * dy + m[5] * dz;
            double cz = m[6] * dx + m[7] * dy + m[8] * dz;
            int face = FarSkyFaces.Locate(cx, cy, cz, out double sc, out double tc);
            return new FarSkyPoint
            {
                Face = (byte)face,
                S = (float)((sc + 1) * 0.5),
                T = (float)((tc + 1) * 0.5),
                R = r,
                G = g,
                B = b,
                SizePx = size,
                Visible = visible,
            };
        }

        /// <summary>
        /// The energy per channel and drawn size of a baked star of absolute magnitude <paramref name="absMag"/> (with
        /// <paramref name="unitEnergy"/> = its <see cref="SkyExposure.PointEnergy"/> at 10 pc) and linear colour, at squared
        /// distance <paramref name="s2"/> ly² behind V optical depth <paramref name="tau"/>.
        /// <list type="bullet">
        /// <item>Brighter than the sprite limit after dust (<paramref name="reachSprite2"/>: the squared distance where the
        /// undimmed star reaches the limit): exactly <see cref="SkyExposure.SpriteEnergy"/> of the dimmed magnitude, in the
        /// reddened colour with its largest channel 1, at the sprite's size.</item>
        /// <item>Fainter: the linear <see cref="SkyExposure.PointEnergy"/> per channel, dimmed per channel like the diffuse
        /// light.</item>
        /// </list>
        /// </summary>
        internal static void Light(double absMag, double unitEnergy, float colR, float colG, float colB, double s2, double tau, double reachSprite2,
            SpriteMapping sprites, out float r, out float g, out float b, out float size, out bool visible)
        {
            size = sprites.MinSizePx;
            // Dust dims by e^(-tau) in V: still brighter than the sprite limit while s^2 e^tau < the sprite reach^2.
            visible = s2 * Math.Exp(tau) < reachSprite2;
            if (visible)
            {
                double mExt = absMag + 2.5 * Math.Log10(s2 / (FarSkyDiffuse.TenParsecLy * FarSkyDiffuse.TenParsecLy)) + MagPerTau * tau;
                SpriteAppearance look = sprites.Map(mExt);
                if (look.Visible)
                {
                    // Relative to red, the least dimmed channel, so nothing overflows.
                    double cr = colR;
                    double cg = colG * NegExp.Of(tau * (1 - FarSkyDiffuse.Reddening[0]));
                    double cb = colB * NegExp.Of(tau * (FarSkyDiffuse.Reddening[2] - FarSkyDiffuse.Reddening[0]));
                    double max = Math.Max(cr, Math.Max(cg, cb));
                    double energy = max > 0 ? SkyExposure.SpriteEnergy(mExt, sprites) / max : 0;
                    r = (float)(cr * energy);
                    g = (float)(cg * energy);
                    b = (float)(cb * energy);
                    size = look.SizePx;
                    return;
                }
                visible = false; // rounding at the limit
            }
            double e = unitEnergy * (FarSkyDiffuse.TenParsecLy * FarSkyDiffuse.TenParsecLy) / s2;
            r = (float)(e * colR * NegExp.Of(tau * FarSkyDiffuse.Reddening[0]));
            g = (float)(e * colG * NegExp.Of(tau));
            b = (float)(e * colB * NegExp.Of(tau * FarSkyDiffuse.Reddening[2]));
        }

        /// <summary>What every work item of one bake shares.</summary>
        private sealed class Context
        {
            public Context(FarSkyRequest request, FarSkyDiffuse dust)
            {
                Sprites = request.Sprites;
                Dust = dust;
                // Rows of ToCube(R g): the system frame's x, z and y rows.
                Double3 ex = request.Rotation.Apply(Double3.UnitX), ey = request.Rotation.Apply(Double3.UnitY), ez = request.Rotation.Apply(Double3.UnitZ);
                Matrix = new[] { ex.X, ey.X, ez.X, ex.Z, ey.Z, ez.Z, ex.Y, ey.Y, ez.Y };
                UnitEnergy = new double[2][];
                for (int p = 0; p < 2; p++)
                {
                    FarSkyPopulation pop = p == 0 ? FarSkyPopulation.Disc : FarSkyPopulation.Halo;
                    UnitEnergy[p] = new double[pop.SampleCount];
                    for (int i = 0; i < pop.SampleCount; i++)
                        UnitEnergy[p][i] = double.IsPositiveInfinity(pop.MagV[i]) ? 0 : SkyExposure.PointEnergy(pop.MagV[i], Sprites);
                }
            }

            public readonly SpriteMapping Sprites;
            public readonly FarSkyDiffuse Dust;
            public readonly double[] Matrix;

            /// <summary>PointEnergy of each sample at 10 pc.</summary>
            public readonly double[][] UnitEnergy;
        }

        private static void GalaxyParametersBound(FarSkyModel model, out double n0, out double invRd, out double armMax)
        {
            var p = model.Galaxy;
            n0 = p.CentralDensityMicroPerLy3 * 1e-6 * p.DensityPerMille / 1000.0;
            invRd = 1.0 / p.DiscScaleLengthLy;
            armMax = p.ArmCount > 0 ? 1 + p.ArmContrastPerMille / 1000.0 : 1; // SpiralArms.DensityFactor never exceeds 1 + contrast
        }

        private static double Nearest(double v, double lo, double hi) => v < lo ? lo - v : v > hi ? v - hi : 0;

        /// <summary>Up to two height ranges of a cube that hold the population, with their share of ∫ e^(−|z|/h) dz.</summary>
        private struct Span2
        {
            public int Count;
            public double A0, B0, W0, A1, B1, W1;
        }

        private static double VerticalIntegral(double za, double zb, bool halo, double zCut, double h, ref Span2 segs)
        {
            segs.Count = 0;
            double total = 0;
            const double H = FarSkyModel.HaloHeightLy;
            if (!halo) total += Add(ref segs, Math.Max(za, -H), Math.Min(zb, H), h);
            else
            {
                total += Add(ref segs, Math.Max(za, -zCut), Math.Min(zb, -H), h);
                total += Add(ref segs, Math.Max(za, H), Math.Min(zb, zCut), h);
            }
            return total;
        }

        private static double Add(ref Span2 segs, double a, double b, double h)
        {
            if (!(b > a)) return 0;
            double w = ProfileIntegral(b, h) - ProfileIntegral(a, h);
            if (!(w > 0)) return 0;
            if (segs.Count == 0)
            {
                segs.A0 = a;
                segs.B0 = b;
                segs.W0 = w;
            }
            else
            {
                segs.A1 = a;
                segs.B1 = b;
                segs.W1 = w;
            }
            segs.Count++;
            return w;
        }

        /// <summary>∫ from 0 to z of e^(−|z'|/h) dz' (odd in z).</summary>
        private static double ProfileIntegral(double z, double h) =>
            z >= 0 ? h * (1 - Math.Exp(-z / h)) : -h * (1 - Math.Exp(z / h));

        /// <summary>Inverse of <see cref="ProfileIntegral"/>.</summary>
        private static double InverseProfile(double p, double h) =>
            p >= 0 ? -h * Math.Log(Math.Max(1e-300, 1 - p / h)) : h * Math.Log(Math.Max(1e-300, 1 + p / h));

        /// <summary>A height with density ∝ e^(−|z|/h) over the cube's population ranges, from a uniform draw.</summary>
        private static double SampleHeight(ref Span2 segs, double h, double u)
        {
            double a = segs.A0, b = segs.B0, w = segs.W0;
            double total = segs.Count > 1 ? w + segs.W1 : w;
            double target = u * total;
            if (segs.Count > 1 && target > w)
            {
                target -= w;
                a = segs.A1;
                b = segs.B1;
            }
            double z = InverseProfile(ProfileIntegral(a, h) + target, h);
            return z < a ? a : z > b ? b : z;
        }

        /// <summary>A Poisson count (Knuth's product of uniforms; a rounded normal above λ = 30).</summary>
        private static int Poisson(ref Pcg32 rng, double lambda)
        {
            if (lambda < 30)
            {
                double l = Math.Exp(-lambda), p = 1;
                int k = 0;
                while (true)
                {
                    p *= U(ref rng);
                    if (p <= l) return k;
                    k++;
                }
            }
            double sum = 0;
            for (int i = 0; i < 12; i++) sum += U(ref rng);
            double v = Math.Floor(lambda + Math.Sqrt(lambda) * (sum - 6) + 0.5);
            return v < 0 ? 0 : v > int.MaxValue ? int.MaxValue : (int)v;
        }
    }
}
