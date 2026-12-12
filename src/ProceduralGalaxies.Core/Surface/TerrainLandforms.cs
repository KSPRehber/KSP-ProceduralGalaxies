using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Noise;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface
{
    /// <summary>
    /// A caldera lava lake (looks phase B6): a flat lava surface in a volcano's summit caldera. Enough for a later physics
    /// step to float, sink or heat vessels in it; <see cref="TerrainField.LavaDepthAt"/> gives the depth at a point.
    /// </summary>
    public readonly struct LavaLake
    {
        public LavaLake(double x, double y, double z, double radiusM, double surfaceHeightM, double maxDepthM)
        {
            X = x;
            Y = y;
            Z = z;
            RadiusM = radiusM;
            SurfaceHeightM = surfaceHeightM;
            MaxDepthM = maxDepthM;
        }

        /// <summary>Unit direction of the lake centre in the body frame (+y north).</summary>
        public readonly double X, Y, Z;
        /// <summary>The lava never reaches farther than this from the centre (metres along the surface): the caldera radius.</summary>
        public readonly double RadiusM;
        /// <summary>Height of the flat lava surface above the body radius, in the metres of <see cref="TerrainField.Height"/>.</summary>
        public readonly double SurfaceHeightM;
        /// <summary>About the deepest lava (surface minus the caldera floor), in metres.</summary>
        public readonly double MaxDepthM;
    }

    /// <summary>One placed landform (looks phase B6), for previews and dev readouts.</summary>
    public readonly struct LandformInfo
    {
        public LandformInfo(LandformKinds kind, double x, double y, double z, double tx, double ty, double tz, double radiusM, double scaleM,
            double sizeM, string detail)
        {
            Kind = kind;
            X = x;
            Y = y;
            Z = z;
            Tx = tx;
            Ty = ty;
            Tz = tz;
            RadiusM = radiusM;
            ScaleM = scaleM;
            SizeM = sizeM;
            Detail = detail;
        }

        /// <summary>A single flag.</summary>
        public readonly LandformKinds Kind;
        /// <summary>Unit direction of the landform's centre (a rift's middle, a crater's centre).</summary>
        public readonly double X, Y, Z;
        /// <summary>A unit tangent at the centre: the downwind direction of dunes, the strike of a rift or of fractures.</summary>
        public readonly double Tx, Ty, Tz;
        /// <summary>Rough extent from the centre, metres (rays: their reach; rifts: half their length).</summary>
        public readonly double RadiusM;
        /// <summary>Its local scale, metres: dune spacing, mesa size, rift floor width, crater radius, fracture spacing, lake radius.</summary>
        public readonly double ScaleM;
        /// <summary>Its height or depth scale, metres.</summary>
        public readonly double SizeM;
        public readonly string Detail;
    }

    // Landforms of looks phase B6 (SurfaceLandforms; terrain version 3 and 4). Placed from the surface seed, one stream per
    // type (21–26) plus noise seeds 27 and 28, and 50–51 for the detail of mesas, rifts and vent fields; every shape is
    // culled by a bounding cap before it is evaluated. With no landforms nothing here runs, and the field gives exactly
    // what it gave before.
    public sealed partial class TerrainField
    {
        private const ulong DuneStream = 21, MesaStream = 22, RiftStream = 23, RayStream = 24, VentStream = 25, LakeStream = 26;
        private const ulong DuneNoiseStream = 27, MesaNoiseStream = 28;
        /// <summary>Version 4 detail noises (mesas, rifts, vent fields; those kinds exist from version 4 only).</summary>
        private const ulong LandformDetailStream = 50, LandformWarpStream = 51;
        /// <summary>Mesa cliff bands are this much wider than the smooth-outline design, for the rougher outlines.</summary>
        private const double MesaCliffWiden = 1.1;
        /// <summary>Added to the mesa cut (see <see cref="MesaCut"/>).</summary>
        private const double MesaCutBias = 0.55;
        /// <summary>How far each vent-field fracture wanders on its own, in fracture spacings.</summary>
        private const double StripeWander = 0.07;

        /// <summary>Placed landforms, or null for a surface without any (the common case: every check is one null test).</summary>
        private readonly Placed? _lf;

        private sealed class Placed
        {
            public Erg[] Ergs = Array.Empty<Erg>();
            public MesaField[] Mesas = Array.Empty<MesaField>();
            public Rift[] Rifts = Array.Empty<Rift>();
            public RayCrater[] Craters = Array.Empty<RayCrater>();
            public VentField[] Vents = Array.Empty<VentField>();
            public Lake[] Lakes = Array.Empty<Lake>();
            public GradientNoise3? DuneNoise, MesaNoise;
            /// <summary>Detail and warp noise of the version 4 landforms (outlines, gullies, hummocks, washes, varying widths).</summary>
            public GradientNoise3? Detail, Warp;
            /// <summary>Frequency of the rift floors' hummocks (cycles per unit length on the unit sphere).</summary>
            public double RiftFloorF;
            /// <summary>Mesa strata (version 4): the seed of the body's bed sequence and the mean bed thickness, metres.</summary>
            public ulong StrataSeed;
            public double BedM;
            /// <summary>Most a landform raises or lowers a raw height (hard bounds for <see cref="RawMaxM"/> and <see cref="RawMinM"/>).</summary>
            public double Up, Down;
            public readonly List<(double X, double Y, double Z)> Probes = new List<(double, double, double)>();
            /// <summary>The probes that lie inside their landform's biome (tests).</summary>
            public readonly List<(LandformKinds Kind, double X, double Y, double Z)> Inside = new List<(LandformKinds, double, double, double)>();

            public void Probe(LandformKinds kind, (double X, double Y, double Z) p, bool inside)
            {
                Probes.Add(p);
                if (inside) Inside.Add((kind, p.X, p.Y, p.Z));
            }
            public readonly List<LandformInfo> Info = new List<LandformInfo>();
            /// <summary>
            /// Where the absolute levels were read (surface features W6: version 5 reads them again from the composed field,
            /// <c>TerrainComposed.cs</c>): eight rim points per rayed crater, in crater order; seven floor points per lava lake,
            /// in lake order; and each lake's entry in <see cref="Info"/>.
            /// </summary>
            public readonly List<(double X, double Y, double Z)> CraterRims = new List<(double, double, double)>();
            public readonly List<(double X, double Y, double Z)> LakeFloors = new List<(double, double, double)>();
            public readonly List<int> LakeInfo = new List<int>();
        }

        /// <summary>A dune sea: centre, downwind W and crosswind X tangents, cap radius, wavelength (rad), crest height, sand line.</summary>
        private struct Erg
        {
            public double X, Y, Z, Wx, Wy, Wz, Xx, Xy, Xz, Reach, MinDot, Lambda, H, Cut, WarpF, Ox, Oy, Oz;
            public bool Linear;
            public ulong Seed;
        }

        /// <summary>
        /// A mesa field: centre, cap radius, plateau height, noise frequency and offsets, threshold, cliff band, terraces and
        /// where each terrace step ends (B1, B2: shares of the cliff, so the benches stand at uneven heights). Detail
        /// (frequencies in cycles per unit length): outline warp (Fw, WarpAmp in mesa-noise cells), gullies (Fg, Gully in
        /// cut units), bench widening (Fb, Bench in shares of a step), plateau height and talus share (Fd), talus texture
        /// (Ft), hummocks (Fh, HumM metres) and washes (Fwash, WashM metres).
        /// </summary>
        private struct MesaField
        {
            public double X, Y, Z, Reach, MinDot, H, F, Ox, Oy, Oz, T0, Delta, B1, B2;
            public double Fw, WarpAmp, Fg, Gully, Fb, Bench, Fd, Ft, Fh, Fwash, HumM, WashM;
            public int Steps;
        }

        /// <summary>
        /// A rift valley along a great circle (centre C, tangent T, normal N, sin of the half length), in segments offset
        /// sideways: floor half width Wf, scarp width Sw and shoulder width Shw (radians), floor depth, shoulder uplift.
        /// The scarps wander by up to Wq at frequency Fs; width and depth vary along strike at frequency Fa (noise offset
        /// O); the floor carries hummocks of Hum metres.
        /// </summary>
        private struct Rift
        {
            public double Cx, Cy, Cz, Tx, Ty, Tz, Nx, Ny, Nz, SinL, Wf, Sw, Shw, D, U, Tilt, A1, A2, P1, P2, Reach, Ov;
            public double Wq, Fs, Fa, O, Hum;
            public double[] Offsets;
        }

        /// <summary>A fresh rayed crater: centre, tangent frame, radius (rad), depth, rim and peak heights, pre-impact level, rays.</summary>
        private struct RayCrater
        {
            public double X, Y, Z, Rc, D, Hr, Hp, Tf, H0, MinDot, Reach, Rs, Spacing;
            public bool Terraced;
            public RayLine[] Rays;
            public ulong Seed;
        }

        /// <summary>One ray: its direction D from the crater (tangent), the normal N of its great circle, width, widening, length.</summary>
        private struct RayLine
        {
            public double Dx, Dy, Dz, Nx, Ny, Nz, W0, Widen, Length, Strength, Sub, Phase;
            public ulong Key;
        }

        /// <summary>
        /// A vent field: parallel fractures along T around C, offsets along N, trough and flank shape, vents with fans. The
        /// fractures wander together by up to Wq (frequency Fq) and each on its own, and vary in width and depth (Fs).
        /// </summary>
        private struct VentField
        {
            public double X, Y, Z, Tx, Ty, Tz, Nx, Ny, Nz, SinL, Sp, O0, Wt, Dt, Hf, A, P, MinDot, QMin, QMax, EReach, BandLo, BandHi;
            public double Fq, Wq, Fs;
            public double[] Jitter;
            public Vent[] Vents;
            public bool Dark;
        }

        /// <summary>A vent on a fracture: along-coordinate E, lateral position Q, pit radius and depth, fan direction (T, N), length, spread, strength.</summary>
        private struct Vent
        {
            public double E, Q, Rv, Dv, FanT, FanN, FanL, Spread, Strength;
        }

        /// <summary>A lava lake in volcano <see cref="Volcano"/>'s caldera: centre, caldera radius (chord), raw lava level.</summary>
        private struct Lake
        {
            public int Volcano;
            public double X, Y, Z, Rc, MinDot, Level, Floor;
        }

        /// <summary>Placed landforms (looks phase B6) and their lava lakes, for previews, dev readouts and later physics.</summary>
        public IReadOnlyList<LandformInfo> PlacedLandforms => _lf != null ? _lf.Info.AsReadOnly() : (IReadOnlyList<LandformInfo>)Array.Empty<LandformInfo>();

        /// <summary>The lava lakes, with their surface heights in the metres of <see cref="Height"/>.</summary>
        public IReadOnlyList<LavaLake> LavaLakes
        {
            get
            {
                if (_lf == null || _lf.Lakes.Length == 0) return Array.Empty<LavaLake>();
                var list = new LavaLake[_lf.Lakes.Length];
                for (int i = 0; i < list.Length; i++)
                {
                    Lake k = _lf.Lakes[i];
                    list[i] = new LavaLake(k.X, k.Y, k.Z, k.Rc * _radius, Bound(k.Level + _s.SeaLevelOffsetM), Math.Max(0, k.Level - k.Floor));
                }
                return list;
            }
        }

        /// <summary>Depth of lava at unit direction (x, y, z) in metres: 0 outside every lava lake.</summary>
        public double LavaDepthAt(double x, double y, double z)
        {
            if (_lf == null || _lf.Lakes.Length == 0) return 0;
            Marks mk;
            if (_pipeRaw) RawPipe(x, y, z, out mk); // surface features W6: version 5+ composes
            else Raw(x, y, z, out mk);
            return mk.LakeDepth;
        }

        /// <summary>Probe points inside each landform's own biome: an erg or mesa field centre, a rift floor, a fracture, a crater, a lake.</summary>
        internal IReadOnlyList<(LandformKinds Kind, double X, double Y, double Z)> LandformBiomeProbes() =>
            _lf != null ? _lf.Inside.AsReadOnly() : (IReadOnlyList<(LandformKinds, double, double, double)>)Array.Empty<(LandformKinds, double, double, double)>();

        /// <summary>True when (x, y, z) is within the bounding cap of a placed landform (tests: everything else is unchanged).</summary>
        internal bool NearLandform(double x, double y, double z)
        {
            if (_lf == null) return false;
            foreach (Erg g in _lf.Ergs) if (x * g.X + y * g.Y + z * g.Z >= g.MinDot) return true;
            foreach (MesaField f in _lf.Mesas) if (x * f.X + y * f.Y + z * f.Z >= f.MinDot) return true;
            foreach (Rift t in _lf.Rifts)
            {
                double q = x * t.Nx + y * t.Ny + z * t.Nz;
                if (q > -t.Reach && q < t.Reach && x * t.Cx + y * t.Cy + z * t.Cz > 0) return true;
            }
            foreach (RayCrater k in _lf.Craters) if (x * k.X + y * k.Y + z * k.Z >= k.MinDot) return true;
            foreach (VentField f in _lf.Vents) if (x * f.X + y * f.Y + z * f.Z >= f.MinDot) return true;
            foreach (Lake k in _lf.Lakes) if (x * k.X + y * k.Y + z * k.Z >= k.MinDot) return true;
            return false;
        }

        // ---- evaluation ----

        /// <summary>Landforms older than the crater field: mesas, then rifts (craters land on them).</summary>
        private double LandformsBeforeCraters(double x, double y, double z, double h, ref Marks mk)
        {
            Placed lf = _lf!;
            if (lf.Mesas.Length > 0) h = Mesas(lf, x, y, z, h, ref mk);
            if (lf.Rifts.Length > 0) h = Rifts(lf, x, y, z, h, ref mk);
            return h;
        }

        /// <summary>Landforms younger than the crater field: dunes (burying small craters), vents, fresh rayed craters, then lava lakes.</summary>
        private double LandformsAfterCraters(double x, double y, double z, double h, double craters, ref Marks mk)
        {
            Placed lf = _lf!;
            if (lf.Ergs.Length > 0) h = Dunes(lf, x, y, z, h, craters, ref mk);
            if (lf.Vents.Length > 0) h = Vents(lf, x, y, z, h, ref mk);
            if (lf.Craters.Length > 0) h = RayCraters(lf, x, y, z, h, ref mk);
            if (lf.Lakes.Length > 0) h = Lakes(lf, x, y, z, h, ref mk);
            return h;
        }

        private double Dunes(Placed lf, double x, double y, double z, double h, double craters, ref Marks mk)
        {
            double sandMax = DuneSea(lf, x, y, z, ref mk, out double best);
            if (sandMax <= 0) return h;
            return h - 0.7 * sandMax * craters + best; // sand buries the small craters
        }

        /// <summary>
        /// The dune seas at a direction: the sand cover (returned, 0 outside every erg) and the dune height
        /// (<paramref name="best"/>); sets the dune marks where there is sand. <see cref="Dunes"/> buries the small craters
        /// under the sand and adds the dunes; a composed field does the two apart (surface features W6, <c>TerrainComposed.cs</c>).
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static double DuneSea(Placed lf, double x, double y, double z, ref Marks mk, out double best)
        {
            double sandMax = 0, crest = 0;
            best = 0;
            foreach (Erg g in lf.Ergs)
            {
                double dot = x * g.X + y * g.Y + z * g.Z;
                if (dot < g.MinDot) continue;
                double s = DetMath.Sqrt(Math.Max(0, 2 - 2 * dot)) / g.Reach;
                double region = 1 - Smooth01((s - 0.45) / 0.55);
                if (region <= 0) continue;
                double sand = region * Smooth01((g.Cut - mk.C) / 0.07); // sand fills the basin up to the cut
                if (sand <= 0) continue;
                double a = (x * g.Wx + y * g.Wy + z * g.Wz) / g.Lambda, b = (x * g.Xx + y * g.Xy + z * g.Xz) / g.Lambda;
                double share = g.Linear ? LinearDunes(lf.DuneNoise!, g, x, y, z, b) : Barchans(g, a, b);
                // Linear dunes shrink toward the margins; barchans stay crescents but get smaller.
                double hgt = g.H * share * (g.Linear ? sand : 0.3 + 0.7 * sand) * Smooth01(sand * 4);
                if (hgt > best)
                {
                    best = hgt;
                    crest = share;
                }
                if (sand > sandMax) sandMax = sand;
            }
            if (sandMax <= 0) return 0;
            mk.Dune = sandMax;
            mk.DuneCrest = crest;
            return sandMax;
        }

        /// <summary>Long ridges along the wind, gently wandering, with extra ridges between them in patches. 0–1.</summary>
        private static double LinearDunes(GradientNoise3 noise, in Erg g, double x, double y, double z, double b)
        {
            // Noise stretched 4× along the wind, so ridges stay straight for many wavelengths.
            double f = g.WarpF, along = (x * g.Wx + y * g.Wy + z * g.Wz) * f * 0.75;
            double nx = x * f - along * g.Wx + g.Ox, ny = y * f - along * g.Wy + g.Oy, nz = z * f - along * g.Wz + g.Oz;
            double n1 = noise.Sample(nx, ny, nz);
            double n2 = noise.Sample(nx * 1.9 + 17.3, ny * 1.9 + 5.1, nz * 1.9 + 9.7);
            double phi = b + 0.9 * n1;
            double main = Ridge(phi, 0.8) * (0.8 + 0.2 * n2);
            double extra = 0.8 * Ridge(phi + 0.5, 0.6) * Smooth01((n2 - 0.05) / 0.3);
            return main > extra ? main : extra;
        }

        /// <summary>A sharp-crested ridge every whole phase (crest at phase ½), <paramref name="width"/> of the spacing wide. 0–1.</summary>
        private static double Ridge(double phase, double width)
        {
            double t = phase - Math.Floor(phase);
            double d = (t < 0.5 ? 0.5 - t : t - 0.5) * 2 / width;
            return d >= 1 ? 0 : (1 - d) * (1 - d);
        }

        /// <summary>
        /// Crescent dunes on a jittered grid (a along the wind, b across, in wavelengths): a long gentle windward slope, a
        /// steep slip face and horns trailing downwind. Where they crowd they join into barchanoid ridges. 0–1.
        /// </summary>
        private static double Barchans(in Erg g, double a, double b)
        {
            const double ca = 1.9, cb = 1.2;
            long i0 = (long)Math.Floor(a / ca), j0 = (long)Math.Floor(b / cb);
            double best = 0;
            for (long i = i0 - 1; i <= i0 + 1; i++)
                for (long j = j0 - 1; j <= j0 + 1; j++)
                {
                    ulong hs = CellHash(g.Seed, i, j);
                    if ((hs >> 40) >= (ulong)(0.85 * (1 << 24))) continue;
                    ulong h2 = SplitMix64.Mix(hs);
                    double ac = (i + 0.5 + 0.7 * ((hs & 0xFFFF) / 65536.0 - 0.5)) * ca;
                    double bc = (j + 0.5 + 0.35 * (((hs >> 16) & 0xFFFF) / 65536.0 - 0.5)) * cb;
                    double uk = (h2 & 0xFFFF) / 65536.0, k = 0.4 + 0.6 * uk * uk; // more small dunes than large
                    double hw = 0.5 * cb * k;
                    double v = (b - bc) / hw;
                    if (v <= -1 || v >= 1) continue;
                    double ap = (a - ac) / hw - 0.9 * v * v; // the crest bends downwind toward the horns
                    if (ap <= -1.6 || ap >= 0.3) continue;
                    double prof;
                    if (ap < 0)
                    {
                        double q = (ap + 1.6) / 1.6;
                        prof = q * (2 - q);
                    }
                    else prof = 1 - Smooth01(ap / 0.3);
                    double hgt = k * (1 - v * v) * prof;
                    if (hgt > best) best = hgt;
                }
            return best;
        }

        private double Mesas(Placed lf, double x, double y, double z, double h, ref Marks mk)
        {
            foreach (MesaField f in lf.Mesas)
            {
                double dot = x * f.X + y * f.Y + z * f.Z;
                if (dot < f.MinDot) continue;
                double r = DetMath.Sqrt(Math.Max(0, 2 - 2 * dot)) / f.Reach;
                double g = 1 - Smooth01((r - 0.6) / 0.4);
                if (g <= 0) continue;
                GradientNoise3 det = lf.Detail!;
                double e = MesaCut(lf, f, x, y, z, r);
                double cliff = MesaCliff(e, f, det, x, y, z, out double riser);
                // Plateau height, talus share and apron vary across the field: some mesas taller, some aprons broader.
                double fd = f.Fd, ft = f.Ft;
                double hn = det.Sample(x * fd + 91.3, y * fd + 3.9, z * fd + 47.1);
                double sn = det.Sample(x * fd + 13.7, y * fd + 67.3, z * fd + 21.9);
                double tn = det.Sample(x * ft + 17.9, y * ft + 83.1, z * ft + 7.3);
                double H = f.H * (1 + 0.25 * hn), ts = 0.07 + 0.05 * (1 + sn);
                double apron = Smooth01((e + 1.2) / 1.2) * (0.8 + 0.4 * tn);
                double p = ts * apron + (1 - ts) * cliff;
                // An erosion plain: the old relief worn down to its large-scale shape, mesas left standing on it, with low
                // hummocks and dry washes (less of both on the resistant benches and caprock).
                h = Flatten(x, y, z, h, 0.8 * g, ref mk);
                double fh = f.Fh, fw = f.Fwash;
                double hum = det.Fbm(x * fh + 37.3, y * fh + 11.1, z * fh + 73.7, 2, 2, 0.5);
                double wn = det.Sample(x * fw + 3.7, y * fw + 29.3, z * fw + 97.1) * 7;
                double wash = wn > -1 && wn < 1 ? (1 - wn * wn) * (1 - wn * wn) : 0;
                double low = 1 - cliff;
                h += g * (H * p + f.HumM * hum * (0.35 + 0.65 * low) - f.WashM * wash * low);
                if (g > mk.Mesa) mk.Mesa = g; // the whole field is the biome: plateaus, cliffs and the plain between
                double wall = g * riser, cap = g * Smooth01((cliff - 0.96) * 25);
                if (wall > mk.MesaWall)
                {
                    mk.MesaWall = wall;
                    mk.MesaStrata = H * cliff; // metres above the plain: the beds run level across the field
                }
                if (cap > mk.MesaCap) mk.MesaCap = cap;
                double talus = g * (1 - riser) * (1 - cap) * Math.Min(1, Smooth01((e + 1.2) / 1.2) * (0.6 + 0.6 * tn));
                if (talus > mk.MesaTalus) mk.MesaTalus = talus;
                if (g * wash * low > mk.MesaWash) mk.MesaWash = g * wash * low;
                if (g >= mk.Mesa)
                {
                    mk.MesaTone = 0.6 * hum + 0.4 * tn;
                    mk.MesaLevel = H * cliff; // the ground map's strata height (cosmetic; feeds nothing above)
                }
            }
            return h;
        }

        /// <summary>
        /// The mesa field's cut value at a point (r = distance from the centre in cap radii): below 0 the plain, from 0 the
        /// terraced cliff, the plateau above it. The noise is domain-warped (bays and spurs a few kilometres across) and has
        /// four octaves, and side canyons along a coarser noise's zero lines cut back into the plateau edges (not into the
        /// plateau interiors).
        /// </summary>
        private static double MesaCut(Placed lf, in MesaField f, double x, double y, double z, double r)
        {
            GradientNoise3 warp = lf.Warp!, det = lf.Detail!;
            double fw = f.Fw, a = f.WarpAmp;
            double qx = x * f.F + f.Ox + a * warp.Sample(x * fw + 11.3, y * fw + 7.1, z * fw + 3.7);
            double qy = y * f.F + f.Oy + a * warp.Sample(x * fw + 41.9, y * fw + 23.3, z * fw + 17.7);
            double qz = z * f.F + f.Oz + a * warp.Sample(x * fw + 71.1, y * fw + 53.9, z * fw + 29.3);
            double m = lf.MesaNoise!.Fbm(qx, qy, qz, 4, 2, 0.45);
            // The cut rises outward: plateaus inside, buttes at the edge. Shifted so the middle of the (wider, benched)
            // cliff sits where the smooth design's did, and the plateaus keep their extent.
            double e = (m - (f.T0 + 0.3 * r * r)) / f.Delta + MesaCutBias;
            double fg = f.Fg;
            double gn = det.Sample(x * fg + 5.3, y * fg + 61.7, z * fg + 33.1) * 2;
            if (gn > -1 && gn < 1)
            {
                double b = 1 - gn * gn;
                e -= f.Gully * b * b * (1 - Smooth01((e - 1.5) / 1.5));
            }
            return e;
        }

        /// <summary>
        /// A mesa's terraced cliff, 0 at the foot to 1 at the top: steps of uneven height (ending at
        /// <see cref="MesaField.B1"/> and <see cref="MesaField.B2"/>), each a tread then a riser over 60 % of the step.
        /// The benches above the first widen by up to <see cref="MesaField.Bench"/> of their step where a noise says so, so
        /// they pinch and swell along the cliff instead of following its outline at a fixed offset. Widening only moves
        /// risers apart, and every riser is as steep as in <see cref="Terraces"/>. <paramref name="riser"/>: 1 in the
        /// middle of a riser, 0 on the treads and the top.
        /// </summary>
        private static double MesaCliff(double e, in MesaField f, GradientNoise3 det, double x, double y, double z, out double riser)
        {
            riser = 0;
            if (e <= 0) return 0;
            double cliff = 0, o = 0, fb = f.Fb;
            for (int k = 0; k < f.Steps; k++)
            {
                double lo = k == 0 ? 0 : k == 1 ? f.B1 : f.B2;
                double hi = k == f.Steps - 1 ? 1 : k == 0 ? f.B1 : f.B2;
                double L = hi - lo;
                if (k > 0) o += f.Bench * L * (0.5 + 0.5 * det.Sample(x * fb + 23.9 * k, y * fb + 3.1, z * fb + 59.3 * k));
                double s = (e - lo - 0.4 * L - o) / (0.6 * L);
                if (s <= 0) break; // every later riser starts farther in
                if (s >= 1)
                {
                    cliff += L;
                    continue;
                }
                cliff += L * s * s * (3 - 2 * s);
                riser = 4 * s * (1 - s);
            }
            return cliff;
        }

        /// <summary>Terraced cliff, 0 at the foot to 1 at the top: flat treads and steeper risers, continuous.</summary>
        private static double Terraces(double e, int steps)
        {
            double s = e * steps, k = Math.Floor(s), f = s - k;
            if (k >= steps) return 1;
            return (k + Smooth01((f - 0.4) / 0.6)) / steps;
        }

        /// <summary>
        /// Removes <paramref name="share"/> of the <see cref="Detail"/> relief, at most 90 % in all (mesa plains and rift
        /// floors can overlap), computing it once per point.
        /// </summary>
        private double Flatten(double x, double y, double z, double h, double share, ref Marks mk)
        {
            if (share > 0.9 - mk.Flat) share = 0.9 - mk.Flat;
            if (share <= 0) return h;
            if (!mk.HasDetail)
            {
                mk.DetailM = Detail(x, y, z, mk.C, mk.Ridge);
                mk.HasDetail = true;
            }
            mk.Flat += share;
            return h - share * mk.DetailM;
        }

        /// <summary>
        /// The relief finer than the continents' two largest octaves plus the mountain ridges, in metres: what an erosion
        /// plain or a rift floor smooths away.
        /// </summary>
        private double Detail(double x, double y, double z, double c, double ridge)
        {
            double cf = _s.ContinentFrequency;
            double px = x * cf, py = y * cf, pz = z * cf;
            double g = _s.ContinentGain, norm = 0, amp = 1;
            for (int i = 0; i < _s.ContinentOctaves; i++)
            {
                norm += amp;
                amp *= g;
            }
            // The same first two octaves Fbm sums (frequency 1 and 2, offsets 0 and 37.19).
            double low = _continents.Sample(px, py, pz);
            if (_s.ContinentOctaves > 1) low += g * _continents.Sample(px * 2 + 37.19, py * 2 + 37.19, pz * 2 + 37.19);
            low /= norm;
            return (c - low) * _s.ContinentAmplitudeM + (_s.HasMountains ? ridge * _s.MountainAmplitudeM : 0);
        }

        private double Rifts(Placed lf, double x, double y, double z, double h, ref Marks mk)
        {
            double floorMax = 0, humM = 0;
            foreach (Rift t in lf.Rifts)
            {
                double q = x * t.Nx + y * t.Ny + z * t.Nz;
                if (q >= t.Reach || q <= -t.Reach) continue;
                if (x * t.Cx + y * t.Cy + z * t.Cz <= 0) continue;
                double e = (x * t.Tx + y * t.Ty + z * t.Tz) / t.SinL;
                if (e <= -1 - t.Ov || e >= 1 + t.Ov) continue;
                GradientNoise3 det = lf.Detail!;
                double wig = t.A1 * DetMath.Sin(e * 2.2 + t.P1) + t.A2 * DetMath.Sin(e * 5.3 + t.P2);
                // The scarps wander at 1.5-6 km (spurs and re-entrants); the floor widens, narrows, deepens and shallows
                // along strike over some 100 km.
                double fs = t.Fs, fa = t.Fa;
                wig += t.Wq * lf.Warp!.Fbm(x * fs + t.O, y * fs + 3.1, z * fs + 7.9, 3, 2, 0.5);
                double wmod = 1 + 0.35 * det.Sample(x * fa + t.O + 19.3, y * fa + 5.7, z * fa + 1.9);
                double dmod = 1 + 0.3 * det.Sample(x * fa + 7.7, y * fa + t.O + 37.1, z * fa + 13.3);
                int n = t.Offsets.Length;
                double hl = 1.0 / n;
                int k0 = (int)Math.Floor((e + 1) / (2 * hl));
                double up = 0, down = 0, floor = 0, scarp = 0, shoulder = 0;
                for (int k = k0 - 1; k <= k0 + 1; k++)
                {
                    if (k < 0 || k >= n) continue;
                    double ec = -1 + (2 * k + 1) * hl, de = e - ec;
                    if (de < 0) de = -de;
                    double te = Smooth01((hl + t.Ov - de) / (2 * t.Ov)); // segments overlap and taper at their ends
                    if (te <= 0) continue;
                    // Rounded ends: the floor narrows as the segment tapers out.
                    double wl = t.Wf * wmod * (0.35 + 0.65 * te * (2 - te));
                    double dq = q - wig - t.Offsets[k], ad = dq < 0 ? -dq : dq;
                    double fl = ad <= wl ? 1 : 1 - Smooth01((ad - wl) / t.Sw);
                    double sh;
                    if (ad <= wl + t.Sw) sh = 1;
                    else
                    {
                        double v = (ad - wl - t.Sw) / (t.Shw * wmod);
                        sh = v >= 1 ? 0 : (1 - v) * (1 - v) * (1 + 2 * v);
                    }
                    double u = dq / wl;
                    double tilt = 1 + t.Tilt * (u < -1 ? -1 : u > 1 ? 1 : u); // half-graben: deeper toward the master fault
                    if (te * sh > up) up = te * sh;
                    if (te * fl * tilt > down) down = te * fl * tilt;
                    if (te * fl > floor) floor = te * fl;
                    double sc = te * fl * (1 - fl) * 4; // the scarp face, between floor and shoulder
                    if (sc > scarp) scarp = sc;
                    double so = te * sh * (1 - fl); // the uplifted flank outside the scarp
                    if (so > shoulder) shoulder = so;
                }
                h += t.U * dmod * up - (t.D + t.U) * dmod * down;
                if (floor > floorMax)
                {
                    floorMax = floor;
                    humM = t.Hum * dmod;
                }
                if (scarp > mk.RiftScarp) mk.RiftScarp = scarp;
                if (shoulder > mk.RiftShoulder) mk.RiftShoulder = shoulder;
            }
            if (floorMax > 0)
            {
                h = Flatten(x, y, z, h, 0.85 * floorMax, ref mk); // sediment fills the floor
                // ...not flat: hummocky fill and braided dry washes.
                GradientNoise3 det = lf.Detail!;
                double ff = lf.RiftFloorF;
                double hum = det.Fbm(x * ff + 3.3, y * ff + 71.9, z * ff + 29.1, 2, 2, 0.5);
                double wn = det.Sample(x * ff * 0.4 + 43.7, y * ff * 0.4 + 9.1, z * ff * 0.4 + 61.3) * 8;
                double wash = wn > -1 && wn < 1 ? (1 - wn * wn) * (1 - wn * wn) : 0;
                h += floorMax * humM * (hum - 0.6 * wash);
                if (floorMax > mk.Rift) mk.Rift = floorMax;
                mk.RiftWash = floorMax * wash;
                mk.RiftTone = hum;
            }
            return h;
        }

        private double RayCraters(Placed lf, double x, double y, double z, double h, ref Marks mk)
        {
            foreach (RayCrater k in lf.Craters)
            {
                double dot = x * k.X + y * k.Y + z * k.Z;
                if (dot < k.MinDot) continue;
                double chord = DetMath.Sqrt(Math.Max(0, 2 - 2 * dot)), t = chord / k.Rc;
                if (t < 2.6)
                {
                    // Inside the rim the old surface is gone: pull it to the pre-impact level, then cut the fresh crater.
                    double inside = 1 - Smooth01((t - 0.8) / 0.35);
                    h = k.H0 + (h - k.H0) * (1 - 0.9 * inside);
                    h += CraterShape(k, t);
                    mk.Bowl *= 1 - inside;
                    mk.BigBowl *= 1 - inside;
                    double c = 1 - Smooth01((t - 1.05) / 0.3);
                    if (c > mk.RayCrater) mk.RayCrater = c;
                }
                // A bright continuous ejecta blanket to about 3 radii, then the rays.
                double ray = 1 - Smooth01((t - 1.4) / 1.6), pit = 0, rim = 0;
                if (t > 1.6 && chord < k.Reach)
                {
                    foreach (RayLine r in k.Rays)
                    {
                        if (chord >= r.Length) continue;
                        double along = x * r.Dx + y * r.Dy + z * r.Dz;
                        if (along <= 0) continue;
                        double lat = x * r.Nx + y * r.Ny + z * r.Nz, alat = lat < 0 ? -lat : lat;
                        double hw = r.W0 + chord * r.Widen;
                        if (alat < hw)
                        {
                            double xr = alat / hw, lobe = 1 - xr * xr;
                            double fade = 1 - chord / r.Length;
                            double streak = 0.5 + 0.5 * DetMath.Sin(lat / hw * r.Sub + r.Phase); // feathery sub-streaks
                            double patch = 0.5 + 0.5 * DetMath.Sin(chord / k.Rc * 0.9 + r.Phase * 3); // brighter and fainter stretches
                            double i = r.Strength * lobe * Smooth01(fade * 1.6) * (0.6 + 0.4 * streak) * (0.55 + 0.45 * patch) *
                                       Smooth01((t - 1.6) / 1.5 + 0.5);
                            if (i > ray) ray = i;
                        }
                        // Secondary craterlets in chains along the ray, beyond the blanket (gated by each craterlet's centre).
                        double reach = 1.3 * hw + 2 * k.Rs;
                        if (alat < reach && chord > 2.2 * k.Rc - 2 * k.Rs && chord < 0.75 * r.Length + 2 * k.Rs)
                            Craterlets(k, r, chord, lat, ref pit, ref rim);
                    }
                }
                h += (pit + rim) * _radius;
                if (ray > mk.Ray) mk.Ray = ray;
            }
            return h;
        }

        /// <summary>Fresh crater profile in metres at t = distance / radius: flat floor (central peak), terraced walls, rim, ejecta.</summary>
        private static double CraterShape(in RayCrater k, double t)
        {
            if (t >= 2.6) return 0;
            if (t >= 1)
            {
                double e = 1 - (t - 1) / 1.6;
                return k.Hr * e * e * e;
            }
            double peak = 0;
            if (k.Hp > 0 && t < 0.22)
            {
                double p = t / 0.22;
                peak = k.Hp * (1 - p * p) * (1 - p * p);
            }
            if (t <= k.Tf) return -k.D + peak;
            double x = (t - k.Tf) / (1 - k.Tf);
            double wall = x * x * (3 - 2 * x);
            if (k.Terraced) wall = 0.7 * wall + 0.3 * Terraces(x, 2); // slumped terraces, softened
            return -k.D + (k.D + k.Hr) * wall + peak;
        }

        /// <summary>Craterlets in chains along a ray (unit-sphere lengths, like <see cref="CraterField"/>): deepest plus highest.</summary>
        private static void Craterlets(in RayCrater k, in RayLine r, double s, double lat, ref double deepest, ref double highest)
        {
            long j0 = (long)Math.Floor(s / k.Spacing);
            for (long j = j0 - 1; j <= j0 + 1; j++)
            {
                if (j < 0) continue;
                if ((CellHash(r.Key, j / 5, 7) >> 40) >= (ulong)(0.5 * (1 << 24))) continue; // chains of about five
                ulong hs = CellHash(r.Key, j, 3);
                if ((hs >> 40) >= (ulong)(0.85 * (1 << 24))) continue;
                double sj = (j + 0.5 + 0.3 * ((hs & 0xFFFF) / 65536.0 - 0.5)) * k.Spacing;
                if (sj < 2.2 * k.Rc || sj > 0.75 * r.Length) continue;
                double lj = (((hs >> 16) & 0xFFFF) / 65536.0 - 0.5) * 0.6 * (r.W0 + sj * r.Widen);
                double rr = k.Rs * (0.6 + 0.4 * ((SplitMix64.Mix(hs) & 0xFFFF) / 65536.0));
                double ds = s - sj, dl = lat - lj, d2 = ds * ds + dl * dl, reach = rr * (1 + CraterField.RimWidth);
                if (d2 >= reach * reach) continue;
                double hgt = CraterField.Profile(DetMath.Sqrt(d2) / rr) * 0.4 * rr; // depth/diameter 0.2
                if (hgt < deepest) deepest = hgt;
                if (hgt > highest) highest = hgt;
            }
        }

        private double Vents(Placed lf, double x, double y, double z, double h, ref Marks mk)
        {
            foreach (VentField f in lf.Vents)
            {
                double dot = x * f.X + y * f.Y + z * f.Z;
                if (dot < f.MinDot) continue;
                double q = x * f.Nx + y * f.Ny + z * f.Nz;
                if (q <= f.QMin || q >= f.QMax) continue;
                double e = (x * f.Tx + y * f.Ty + z * f.Tz) / f.SinL;
                if (e <= -1 - f.EReach || e >= 1 + f.EReach) continue;
                GradientNoise3 det = lf.Detail!;
                double fq = f.Fq, fs = f.Fs;
                double wig = f.A * DetMath.Sin(e * 3 + f.P) + f.Wq * lf.Warp!.Fbm(x * fq + 31.3, y * fq + 7.7, z * fq + 53.1, 2, 2, 0.5);
                double qq = q - wig;
                double ae = e < 0 ? -e : e;
                // The field's region: between the outer fractures and a little beyond.
                double band = Smooth01((qq - f.BandLo) / (0.25 * f.Sp)) * Smooth01((f.BandHi - qq) / (0.25 * f.Sp)) * Smooth01((1.05 - ae) * 6);
                if (band > mk.Vent) mk.Vent = band;
                if (ae < 1)
                {
                    double te = Smooth01((1 - ae) * 5);
                    int stripes = f.Jitter.Length;
                    int j0 = (int)Math.Floor((qq - f.O0) / f.Sp + 0.5);
                    for (int j = j0 - 1; j <= j0 + 1; j++)
                    {
                        if (j < 0 || j >= stripes) continue;
                        // Each fracture wanders on its own and varies in width and depth along its length.
                        double oj = 13.7 * j;
                        double nA = det.Sample(x * fq + oj, y * fq + 5.3, z * fq + 2.9);
                        double nB = det.Sample(x * fs + 7.1, y * fs + oj, z * fs + 41.3);
                        double nC = det.Sample(x * fs + 29.9, y * fs + 17.3, z * fs + oj);
                        // Fractures run in stretches: deeper, wider, shallower, almost closed.
                        double wt = f.Wt * (1 + 0.4 * nB), dt = f.Dt * Math.Max(0.25, 0.85 + 0.5 * nC);
                        double u = (qq - f.O0 - j * f.Sp - f.Jitter[j] - StripeWander * f.Sp * nA) / wt, au = u < 0 ? -u : u;
                        if (au >= 3) continue;
                        double trough = au < 1 ? (1 - au) * (1 - au) * (1 + au) : 0; // V-shaped, rounded at the rims
                        double xb = (au - 1.9) / 1.1, flank = xb > -1 && xb < 1 ? (1 - xb * xb) * (1 - xb * xb) : 0;
                        h += te * (f.Hf * (dt / f.Dt) * flank - dt * trough);
                        double st = te * (1 - Smooth01((au - 0.6) / 0.9)) * Math.Min(1, dt / f.Dt);
                        if (st > mk.Stripe) mk.Stripe = st;
                    }
                }
                double pit = 0, fan = 0;
                foreach (Vent v in f.Vents)
                {
                    double da = (e - v.E) * f.SinL;
                    if (da > v.FanL + v.Rv || da < -v.FanL - v.Rv) continue;
                    double dq = q - v.Q, d2 = da * da + dq * dq;
                    if (d2 < v.Rv * v.Rv)
                    {
                        double w = 1 - d2 / (v.Rv * v.Rv);
                        if (v.Dv * w * w > pit) pit = v.Dv * w * w;
                    }
                    double a = da * v.FanT + dq * v.FanN;
                    if (a <= -v.Rv || a >= v.FanL) continue;
                    double b = -da * v.FanN + dq * v.FanT, hw = v.Rv + (a > 0 ? a : 0) * v.Spread;
                    if (b <= -hw || b >= hw) continue;
                    double xx = b / hw, side = 1 - xx * xx;
                    double i = side * side * (1 - 0.6 * (a > 0 ? a : 0) / v.FanL) * Smooth01((v.FanL - a) / v.FanL * 3) * Smooth01((a + v.Rv) / v.Rv);
                    if (i <= 0) continue;
                    // Feathery: streaks along the fan and a strength of its own.
                    double sn = det.Sample(x * fs * 6 + 3.3, y * fs * 6 + 81.7, z * fs * 6 + 14.9);
                    i *= v.Strength * (0.7 + 0.3 * sn);
                    if (i > fan) fan = i;
                }
                h -= pit;
                if (fan > mk.Fan) mk.Fan = fan;
            }
            return h;
        }

        private static double Lakes(Placed lf, double x, double y, double z, double h, ref Marks mk)
        {
            foreach (Lake k in lf.Lakes)
            {
                double dot = x * k.X + y * k.Y + z * k.Z;
                if (dot < k.MinDot) continue;
                double s = DetMath.Sqrt(Math.Max(0, 2 - 2 * dot)) / k.Rc;
                if (s >= 1 || h >= k.Level) continue;
                double m = 1 - Smooth01((s - 0.75) / 0.25); // the lava stays inside the caldera
                double depth = (k.Level - h) * m;
                double lake = m * Smooth01((k.Level - h) / 3);
                if (lake > mk.Lake) mk.Lake = lake;
                if (depth > mk.LakeDepth) mk.LakeDepth = depth;
                h += depth; // flat at the lava level wherever m = 1
            }
            return h;
        }

        // ---- colours ----

        /// <summary>
        /// The landforms' colours (taste), before the polar caps and the sea; the lava lakes come last, in <see cref="LakeColor"/>.
        /// <paramref name="older"/>: the landforms older than the crater field (mesas, then rifts); <paramref name="younger"/>:
        /// those younger (dune seas, fresh rays, fractures, then plume fans). Today's fields paint both at once; a composed field
        /// with stage 2-4 colour terms paints them apart, the terms between (surface features W6, <c>TerrainComposed.cs</c>).
        /// </summary>
        private SurfaceColor LandformColor(SurfaceColor col, in Marks mk, double v, bool older = true, bool younger = true)
        {
            if (older && mk.Mesa > 0)
            {
                // Albedo by geology, so a field reads from orbit: a pale eroded plain (paler sand in the washes), mid-toned
                // talus on the aprons and benches, banded cliff walls (beds of uneven thickness: pale cliff-formers, darker
                // slope-formers, a few dark marker beds) and a slightly darker caprock on every plateau and butte.
                SurfaceColor plain = SurfaceColor.Lerp(_s.MidColor, _s.HighColor, 0.55).Scaled(1.04 + 0.1 * mk.MesaWash + 0.04 * v + 0.04 * mk.MesaTone);
                col = SurfaceColor.Lerp(col, plain, 0.5 * mk.Mesa);
                if (mk.MesaTalus > 0)
                    col = SurfaceColor.Lerp(col, SurfaceColor.Lerp(_s.MidColor, _s.AccentColor, 0.3).Scaled(0.9 + 0.06 * v), 0.5 * mk.MesaTalus);
                if (mk.MesaWall > 0) col = SurfaceColor.Lerp(col, Bed(mk.MesaStrata), 0.85 * mk.MesaWall);
                // The caprock is the plain's colour a little darker and toward the accent (about 85 % of its brightness), so a
                // field reads by its relief and edges, not as dark patches (owner, 2026-12-07: half as bright was too dark).
                if (mk.MesaCap > 0)
                {
                    SurfaceColor cap = SurfaceColor.Lerp(plain, SurfaceColor.Lerp(_s.LowColor, _s.AccentColor, 0.5), 0.35);
                    col = SurfaceColor.Lerp(col, cap.Scaled(0.86 + 0.04 * v + 0.06 * mk.MesaTone), 0.75 * mk.MesaCap);
                }
            }
            if (older && (mk.Rift > 0 || mk.RiftShoulder > 0 || mk.RiftScarp > 0))
            {
                // A darker rift floor (paler sediment in the washes), slightly paler eroded shoulders, and bright fresh fault
                // faces on the scarps. The floor is the low colour a little darkened, not much darker than the ground around.
                SurfaceColor fill = _s.LowColor.Scaled(0.82 + 0.06 * mk.RiftTone + 0.04 * v);
                fill = SurfaceColor.Lerp(fill, SurfaceColor.Lerp(_s.MidColor, _s.HighColor, 0.4), 0.22 * mk.RiftWash);
                col = SurfaceColor.Lerp(col, fill, 0.6 * mk.Rift);
                col = SurfaceColor.Lerp(col, SurfaceColor.Lerp(_s.MidColor, _s.HighColor, 0.7).Scaled(1.04), 0.18 * mk.RiftShoulder);
                col = SurfaceColor.Lerp(col, SurfaceColor.Lerp(_s.HighColor, _s.PolarColor, 0.2).Scaled(1.12), 0.6 * mk.RiftScarp);
            }
            if (!younger) return col;
            if (mk.Dune > 0)
            {
                // Sand: pale on sandy worlds, dark basaltic or organic dunes elsewhere; interdune corridors show the floor.
                bool pale = _s.Style == SurfaceStyle.Desert || _s.Style == SurfaceStyle.Nitrogen;
                SurfaceColor sand = pale
                    ? new SurfaceColor(1.12 * _s.HighColor.R, 1.05 * _s.HighColor.G, 0.86 * _s.HighColor.B).Scaled(1.08) // warm bright sand
                    : SurfaceColor.Lerp(_s.LowColor, _s.AccentColor, 0.55).Scaled(0.85);
                SurfaceColor sheet = SurfaceColor.Lerp(col, sand, 0.45);
                col = SurfaceColor.Lerp(col, SurfaceColor.Lerp(sheet, sand.Scaled(1.05), mk.DuneCrest), mk.Dune);
            }
            if (mk.Ray > 0 || mk.RayCrater > 0)
            {
                bool icy = _s.Kind == BodyKind.Ice || _s.Kind == BodyKind.IcyMoon;
                SurfaceColor fresh = icy
                    ? new SurfaceColor(0.80, 0.92, 1.0) // fresh ice: bluer than the old, dusty surface
                    : SurfaceColor.Lerp(_s.HighColor, _s.PolarColor, 0.65).Scaled(1.15);
                double t = Math.Max(0.9 * mk.Ray, 0.6 * mk.RayCrater) * (0.85 + 0.15 * v);
                col = SurfaceColor.Lerp(col, fresh, t);
            }
            if (mk.Stripe > 0)
            {
                // Fracture troughs: a muted blue-grey over the darkened ground, varying in tone along them.
                SurfaceColor crack = SurfaceColor.Lerp(col.Scaled(0.78), new SurfaceColor(0.50, 0.58, 0.64), 0.5).Scaled(0.9 + 0.1 * v);
                col = SurfaceColor.Lerp(col, crack, 0.7 * mk.Stripe);
            }
            if (mk.Fan > 0)
            {
                // Plume deposits: dark wind-blown fans where there is air, bright fallout otherwise, each of its own strength.
                SurfaceColor dep = _s.Landforms.VentDarkFans
                    ? SurfaceColor.Lerp(_s.LowColor, _s.AccentColor, 0.4).Scaled(0.58 + 0.06 * v)
                    : SurfaceColor.Lerp(_s.PolarColor, new SurfaceColor(0.92, 0.95, 0.98), 0.5).Scaled(0.97 + 0.04 * v);
                col = SurfaceColor.Lerp(col, dep, (_s.Landforms.VentDarkFans ? 0.65 : 0.6) * mk.Fan);
            }
            return col;
        }

        /// <summary>
        /// The colour of the bed <paramref name="m"/> metres above a mesa plain. Bed boundaries sit at whole multiples of
        /// <see cref="Placed.BedM"/>, each moved by up to 0.4 of a bed (a hash per boundary), so beds are 0.2–1.8 thick;
        /// each bed's rock is a hash too. One sequence per body, so the same beds run through every mesa and butte.
        /// </summary>
        private SurfaceColor Bed(double m)
        {
            Placed lf = _lf!;
            double u = m / lf.BedM;
            long k = (long)Math.Floor(u);
            long bed = u < k + Jitter(k) ? k - 1 : u >= k + 1 + Jitter(k + 1) ? k + 1 : k;
            ulong h = CellHash(lf.StrataSeed, bed, 1);
            double rock = (h & 0xFFFF) / 65536.0, tone = 0.94 + 0.12 * (((h >> 16) & 0xFFFF) / 65536.0);
            SurfaceColor pale = SurfaceColor.Lerp(_s.MidColor, _s.HighColor, 0.6).Scaled(1.08);
            SurfaceColor c = rock < 0.5 ? pale
                : rock < 0.86 ? SurfaceColor.Lerp(_s.MidColor, _s.AccentColor, 0.45)
                : SurfaceColor.Lerp(_s.LowColor, _s.AccentColor, 0.5).Scaled(0.8);
            return c.Scaled(tone);

            double Jitter(long b) => 0.8 * ((CellHash(lf.StrataSeed, b, 0) & 0xFFFF) / 65536.0 - 0.5);
        }

        /// <summary>Molten lava in cracks between darker crust plates. Returns the glow (0–1) through <paramref name="glow"/>.</summary>
        private SurfaceColor LakeColor(SurfaceColor col, in Marks mk, double x, double y, double z, out double glow)
        {
            double f = _radius / 350; // crust plates a few hundred metres across
            double n = _color.Sample(x * f + 71.3, y * f + 11.9, z * f + 43.7);
            double crack = 1 - Smooth01(((n < 0 ? -n : n) - 0.015) / 0.07);
            double hot = 0.3 + 0.7 * crack;
            var molten = new SurfaceColor(0.99, 0.42, 0.10);
            SurfaceColor crust = _s.LowColor.Scaled(0.3);
            glow = mk.Lake * (0.2 + 0.8 * crack); // the crust glows dull red, the cracks bright
            return SurfaceColor.Lerp(col, SurfaceColor.Lerp(crust, molten, hot), mk.Lake);
        }

        // ---- placement ----

        /// <summary>
        /// Places the spec's landforms from its seed, after the large features: each type from its own stream (21–26), in
        /// a fixed draw order. Lava levels and crater levels are read from the field without landforms (<see cref="_lf"/>
        /// is still null while this runs).
        /// </summary>
        private Placed? PlaceLandforms(SurfaceSpec spec)
        {
            SurfaceLandforms l = spec.Landforms;
            if (!l.Any) return null;
            var p = new Placed();
            double R = Math.Max(1, spec.RadiusM);
            bool flatten = false;

            if (l.DuneFieldCount > 0)
            {
                p.DuneNoise = new GradientNoise3(AddressHash.Combine(spec.Seed, DuneNoiseStream));
                var d = new Draw(AddressHash.Combine(spec.Seed, DuneStream));
                p.Ergs = new Erg[l.DuneFieldCount];
                double duneUp = 0;
                for (int i = 0; i < p.Ergs.Length; i++)
                {
                    // Sand gathers in the lows: the lowest of eight directions (eight drawn every time), off the ice caps.
                    PickSite(ref d, spec, 0, true, out double bx, out double by, out double bz, out double bc);
                    double lambda = d.Range(1200, 2600) / R;
                    double reach = Clamp(d.Range(0.18, 0.35), 25 * lambda, 0.5);
                    var g = new Erg
                    {
                        X = bx, Y = by, Z = bz, Lambda = lambda, Reach = reach, MinDot = 1 - 0.5 * reach * reach,
                        H = l.DuneHeightM * d.Range(0.7, 1.3), Cut = bc + d.Range(0.25, 0.4), Linear = d.Chance(0.5),
                        WarpF = 1 / (5 * lambda), Ox = d.Range(0, 200), Oy = d.Range(0, 200), Oz = d.Range(0, 200),
                    };
                    Wind(bx, by, bz, d.Range(-0.4, 0.4), out g.Wx, out g.Wy, out g.Wz);
                    g.Xx = by * g.Wz - bz * g.Wy;
                    g.Xy = bz * g.Wx - bx * g.Wz;
                    g.Xz = bx * g.Wy - by * g.Wx;
                    g.Seed = AddressHash.Combine(AddressHash.Combine(spec.Seed, DuneStream), (ulong)i);
                    p.Ergs[i] = g;
                    duneUp = Math.Max(duneUp, g.H);
                    p.Probe(LandformKinds.DuneSeas, (bx, by, bz), true);
                    p.Info.Add(new LandformInfo(LandformKinds.DuneSeas, bx, by, bz, g.Wx, g.Wy, g.Wz, reach * R, lambda * R, g.H,
                        FormattableString.Invariant($"{(g.Linear ? "linear" : "crescent")} dunes, spacing {lambda * R / 1000:0.0} km, wind toward {Heading(bx, by, bz, g.Wx, g.Wy, g.Wz):0}°")));
                }
                // Dunes bury up to 70 % of the crater relief: bowls fill, rims sink.
                p.Up += duneUp + 0.7 * CraterBound(true);
                p.Down += 0.7 * CraterBound(false);
            }

            if (l.MesaFieldCount > 0 || l.RiftCount > 0 || l.VentFieldCount > 0)
            {
                p.Detail = new GradientNoise3(AddressHash.Combine(spec.Seed, LandformDetailStream));
                p.Warp = new GradientNoise3(AddressHash.Combine(spec.Seed, LandformWarpStream));
                p.RiftFloorF = R / 2500; // hummocks about 2.5 km and 1.2 km across
            }

            if (l.MesaFieldCount > 0)
            {
                p.MesaNoise = new GradientNoise3(AddressHash.Combine(spec.Seed, MesaNoiseStream));
                p.StrataSeed = AddressHash.Combine(AddressHash.Combine(spec.Seed, MesaStream), 0xBED5);
                p.BedM = Math.Max(20, l.MesaHeightM / 6);
                var d = new Draw(AddressHash.Combine(spec.Seed, MesaStream));
                p.Mesas = new MesaField[l.MesaFieldCount];
                double target = spec.HasMountains ? Math.Min(0.15, spec.MountainThreshold - 0.08) : 0.15;
                for (int i = 0; i < p.Mesas.Length; i++)
                {
                    // Eroded uplands: of eight directions, the one nearest a moderately high continent value, off the caps.
                    PickSite(ref d, spec, target, false, out double bx, out double by, out double bz, out _);
                    double reach = Clamp(d.Range(0.1, 0.2), 30_000 / R, 0.35);
                    double sizeM = d.Range(7000, 14000);
                    double H = l.MesaHeightM * d.Range(0.7, 1.3);
                    int steps = d.Int(2, 3);
                    // Cliff band: risers no steeper than about 1.2 (50°); the noise climbs about 1.7 per lattice cell. Wider for
                    // the tallest local plateaus (+25 %) and the rougher outlines (warp, gullies, a fourth octave).
                    double cliffM = Math.Max(450, 1.6 * 1.25 * H) * MesaCliffWiden;
                    var f = new MesaField
                    {
                        X = bx, Y = by, Z = bz, Reach = reach, MinDot = 1 - 0.5 * reach * reach, H = H, F = R / sizeM,
                        Ox = d.Range(0, 300), Oy = d.Range(0, 300), Oz = d.Range(0, 300), T0 = d.Range(-0.12, 0), Delta = 1.7 * cliffM / sizeM,
                        Steps = steps,
                    };
                    // Version 4: terrace steps of uneven height (each 0.45–1.35 of the mean), from the field's own draw so
                    // the placement draws above stay as they were.
                    var sd = new Draw(AddressHash.Combine(AddressHash.Combine(spec.Seed, MesaStream), (ulong)i));
                    double w0 = sd.Range(0.45, 1.35), w1 = sd.Range(0.45, 1.35), w2 = steps > 2 ? sd.Range(0.45, 1.35) : 0;
                    f.B1 = w0 / (w0 + w1 + w2);
                    f.B2 = steps > 2 ? (w0 + w1) / (w0 + w1 + w2) : 1;
                    // Detail scales: outline warp and gullies at about the feature size, benches pinching over 2-4 km, plateau
                    // heights over a few plateaus, talus texture about 900 m, hummocks 1.5 km, washes along 6 km cells.
                    f.Fw = R / (1.1 * sizeM);
                    f.WarpAmp = 0.2;
                    f.Fg = R / (1.4 * sizeM);
                    f.Gully = 0.7;
                    f.Fb = R / (0.3 * sizeM);
                    f.Bench = 0.5;
                    f.Fd = R / (2.5 * sizeM);
                    f.Ft = R / 900;
                    f.Fh = R / 1500;
                    f.Fwash = R / 6000;
                    f.HumM = Math.Max(8, 0.04 * H);
                    f.WashM = Math.Max(5, 0.025 * H);
                    p.Mesas[i] = f;
                    p.Up += 1.25 * 1.05 * H + f.HumM;
                    p.Down += f.HumM + f.WashM;
                    p.Probe(LandformKinds.Mesas, MesaTop(p, f), true);
                    Perpendicular(bx, by, bz, 0.31, 0.83, 0.47, out double mtx, out double mty, out double mtz);
                    p.Info.Add(new LandformInfo(LandformKinds.Mesas, bx, by, bz, mtx, mty, mtz, reach * R, sizeM, H,
                        FormattableString.Invariant($"mesas {H:0} m tall, {steps} terraces, features about {sizeM / 1000:0.0} km")));
                }
                flatten = true;
            }

            if (l.RiftCount > 0)
            {
                var d = new Draw(AddressHash.Combine(spec.Seed, RiftStream));
                p.Rifts = new Rift[l.RiftCount];
                double down = 0, up = 0;
                for (int i = 0; i < p.Rifts.Length; i++)
                {
                    RandomDirection(ref d, out double cx, out double cy, out double cz);
                    RandomDirection(ref d, out double rx, out double ry, out double rz);
                    Perpendicular(cx, cy, cz, rx, ry, rz, out double tx, out double ty, out double tz);
                    double L = Clamp(d.Range(0.25, 0.55), 120_000 / R, 0.7);
                    // Floors 9-40 km wide (at most 0.16 rad on small bodies), so a rift reads as a valley from orbit.
                    double Wf = Math.Min(d.Range(4500, 20_000) / R, 0.08);
                    // Shoulders rise 40 % of the floor depth, so they show; depth and width vary by up to 30 and 35 % along
                    // strike, and the scarps wander, so the scarp band is wider to keep them under about 50 degrees.
                    double D = l.RiftDepthM * d.Range(0.7, 1.2), U = 0.4 * D;
                    double scarpM = Math.Max(400, 1.25 * (D + U) * 1.3) * 1.2;
                    int segs = d.Int(2, 5);
                    var offsets = new double[segs];
                    double mean = 0;
                    for (int k = 1; k < segs; k++)
                    {
                        // En echelon: each segment steps 0.4-0.8 floor widths sideways.
                        offsets[k] = offsets[k - 1] + 0.6 * d.Range(1.3, 2.6) * Wf * (d.Chance(0.5) ? 1 : -1);
                        mean += offsets[k] / segs;
                    }
                    double maxOff = 0;
                    for (int k = 0; k < segs; k++)
                    {
                        offsets[k] -= mean;
                        maxOff = Math.Max(maxOff, Math.Abs(offsets[k]));
                    }
                    var t = new Rift
                    {
                        Cx = cx, Cy = cy, Cz = cz, Tx = tx, Ty = ty, Tz = tz,
                        Nx = cy * tz - cz * ty, Ny = cz * tx - cx * tz, Nz = cx * ty - cy * tx,
                        SinL = DetMath.Sin(L), Wf = Wf, Sw = scarpM / R, Shw = 0.5 * d.Range(2.5, 4.5) * Wf, D = D, U = U, Tilt = d.Range(-0.2, 0.2),
                        A1 = L * d.Range(0.03, 0.08), A2 = L * 0.015, P1 = d.Range(0, 6.3), P2 = d.Range(0, 6.3), Offsets = offsets, Ov = 0.45 / segs,
                        Wq = 450 / R, Fs = R / 6000, Fa = R / 90_000, O = 17.3 * (i + 1), Hum = Math.Max(15, 0.05 * D),
                    };
                    t.Reach = maxOff + t.A1 + t.A2 + t.Wq + 1.35 * (Wf + t.Shw) + t.Sw;
                    p.Rifts[i] = t;
                    down += 1.3 * ((D + U) * (1 + Math.Abs(t.Tilt)) + 1.6 * t.Hum);
                    up += 1.3 * (U + t.Hum);
                    // A probe on the floor at the middle and one on a shoulder.
                    int mid = segs / 2;
                    double hl = 1.0 / segs, emid = -1 + (2 * mid + 1) * hl;
                    double ex = DetMath.Sin(emid * L), cxm = DetMath.Cos(emid * L);
                    double mx = cxm * cx + ex * tx, my = cxm * cy + ex * ty, mz = cxm * cz + ex * tz;
                    double wigm = t.A1 * DetMath.Sin(emid * 2.2 + t.P1) + t.A2 * DetMath.Sin(emid * 5.3 + t.P2);
                    p.Probe(LandformKinds.RiftValleys, OnPlane(mx, my, mz, t.Nx, t.Ny, t.Nz, wigm + offsets[mid]), true);
                    p.Probe(LandformKinds.RiftValleys, OnPlane(mx, my, mz, t.Nx, t.Ny, t.Nz, wigm + offsets[mid] + Wf + t.Sw), false);
                    p.Info.Add(new LandformInfo(LandformKinds.RiftValleys, cx, cy, cz, tx, ty, tz, L * R, 2 * Wf * R, D,
                        FormattableString.Invariant($"rift {2 * L * R / 1000:0} km long, floor {2 * Wf * R / 1000:0.0} km wide, {segs} segments, shoulders +{U:0} m")));
                }
                p.Down += down;
                p.Up += up;
                flatten = true;
            }
            if (flatten)
            {
                // Mesa plains and rift floors remove at most 90 % of the detail relief, in either direction.
                p.Down += 0.9 * DetailBound();
                p.Up += 0.9 * DetailBound();
            }

            if (l.VentFieldCount > 0)
            {
                var d = new Draw(AddressHash.Combine(spec.Seed, VentStream));
                p.Vents = new VentField[l.VentFieldCount];
                for (int i = 0; i < p.Vents.Length; i++)
                {
                    // Tiger-stripe worlds vent near the south pole; other icy bodies anywhere.
                    RandomDirection(ref d, out double cx, out double cy, out double cz);
                    double polar = d.Range(-0.97, -0.92), lon = d.Range(0, DetMath.TwoPi);
                    if (spec.Style == SurfaceStyle.TigerStripes)
                    {
                        double rr = DetMath.Sqrt(1 - polar * polar);
                        cx = rr * DetMath.Cos(lon);
                        cy = polar;
                        cz = rr * DetMath.Sin(lon);
                    }
                    RandomDirection(ref d, out double rx, out double ry, out double rz);
                    Perpendicular(cx, cy, cz, rx, ry, rz, out double tx, out double ty, out double tz);
                    int stripes = d.Int(3, 5);
                    // At least 60 km long and 15 km apart, but never more than a modest share of a small moon.
                    double L = Clamp(d.Range(0.18, 0.32), Math.Min(60_000 / R, 0.35), 0.35);
                    double Sp = Clamp(d.Range(0.06, 0.1), Math.Min(15_000 / R, 0.12), 0.12);
                    double Wt = d.Range(1200, 2000) / R;
                    double Dt = l.VentDepthM * d.Range(0.8, 1.2);
                    var f = new VentField
                    {
                        X = cx, Y = cy, Z = cz, Tx = tx, Ty = ty, Tz = tz,
                        Nx = cy * tz - cz * ty, Ny = cz * tx - cx * tz, Nz = cx * ty - cy * tx,
                        SinL = DetMath.Sin(L), Sp = Sp, O0 = -0.5 * (stripes - 1) * Sp, Wt = Wt, Dt = Dt, Hf = 0.45 * Dt,
                        A = d.Range(0.2, 0.5) * Sp, P = d.Range(0, 6.3), Dark = l.VentDarkFans, Jitter = new double[stripes],
                    };
                    for (int j = 0; j < stripes; j++) f.Jitter[j] = d.Range(-0.15, 0.15) * Sp;
                    // The fractures wander together by up to 8 % of their spacing over about 20 km cells, each on its own
                    // by 7 %, and vary in width and depth over about 8 km.
                    f.Fq = R / 20_000;
                    f.Wq = 0.08 * Sp;
                    f.Fs = R / 8000;
                    Wind(cx, cy, cz, 0, out double wx, out double wy, out double wz);
                    double windAngle = DetMath.Atan2(wx * f.Nx + wy * f.Ny + wz * f.Nz, wx * tx + wy * ty + wz * tz);
                    var vents = new List<Vent>();
                    double maxFan = 0;
                    for (int j = 0; j < stripes; j++)
                    {
                        int n = d.Int(3, 6);
                        for (int k = 0; k < n; k++)
                        {
                            // Pits 450-1700 m across (most small), fans of very different lengths, spreads, headings and strengths.
                            double pr = d.Range(0, 1), e = d.Range(-0.85, 0.85), rv = (450 + 1250 * pr * pr) / R, dv = Dt * d.Range(0.3, 0.75);
                            double angle = f.Dark ? windAngle + d.Range(-0.6, 0.6) : d.Range(0, DetMath.TwoPi);
                            double fl = d.Range(0, 1);
                            double fanL = Math.Min((f.Dark ? 6000 + 40_000 * fl * DetMath.Sqrt(fl) : 3000 + 20_000 * fl * fl) / R, 0.6 * L), spread = d.Range(0.08, 0.4);
                            double strength = d.Range(0.45, 1);
                            vents.Add(new Vent
                            {
                                E = e, Q = FractureAt(p, f, cx, cy, cz, tx, ty, tz, j, e), Rv = rv, Dv = dv,
                                FanT = DetMath.Cos(angle), FanN = DetMath.Sin(angle), FanL = fanL, Spread = spread, Strength = strength,
                            });
                            maxFan = Math.Max(maxFan, fanL + rv);
                        }
                    }
                    f.Vents = vents.ToArray();
                    f.BandLo = f.O0 - 0.6 * Sp;
                    f.BandHi = -f.O0 + 0.6 * Sp;
                    // Every trough (up to 1.4 Wt wide, reaching 3 widths), the wander and the fans stay inside the band.
                    double margin = f.A + f.Wq + StripeWander * Sp + 4.2 * Wt + maxFan + 0.15 * Sp;
                    f.QMin = Math.Min(f.BandLo - f.A - 0.3 * Sp - maxFan - 0.15 * Sp, f.O0 - margin);
                    f.QMax = Math.Max(f.BandHi + f.A + 0.3 * Sp + maxFan + 0.15 * Sp, -f.O0 + margin);
                    f.EReach = Math.Max(0.06, maxFan / f.SinL);
                    double reach = L * (1 + f.EReach) + Math.Max(-f.QMin, f.QMax);
                    f.MinDot = 1 - 0.5 * reach * reach;
                    p.Vents[i] = f;
                    p.Up += 1.4 * f.Hf;
                    p.Down += 2.2 * Dt; // a trough 1.4 Dt deep and a pit 0.75 Dt below it
                    int mid = stripes / 2;
                    p.Probe(LandformKinds.FrostVents, OnPlane(cx, cy, cz, f.Nx, f.Ny, f.Nz, FractureAt(p, f, cx, cy, cz, tx, ty, tz, mid, 0)), true);
                    p.Info.Add(new LandformInfo(LandformKinds.FrostVents, cx, cy, cz, tx, ty, tz, L * R, Sp * R, Dt,
                        FormattableString.Invariant($"{stripes} fractures {2 * L * R / 1000:0} km long, {Sp * R / 1000:0} km apart, {vents.Count} vents, ") +
                        (f.Dark ? "dark fans downwind" : "bright fallout")));
                }
            }

            if (l.RayCraterCount > 0)
            {
                var d = new Draw(AddressHash.Combine(spec.Seed, RayStream));
                p.Craters = new RayCrater[l.RayCraterCount];
                for (int i = 0; i < p.Craters.Length; i++)
                {
                    RandomDirection(ref d, out double cx, out double cy, out double cz);
                    RandomDirection(ref d, out double rx, out double ry, out double rz);
                    Perpendicular(cx, cy, cz, rx, ry, rz, out double e1x, out double e1y, out double e1z);
                    double e2x = cy * e1z - cz * e1y, e2y = cz * e1x - cx * e1z, e2z = cx * e1y - cy * e1x;
                    double share = i == 0 ? 1 : d.Range(0.45, 0.9); // the first is the largest
                    double rm = l.RayCraterRadiusM * share;
                    double rc = rm / R;
                    double D = l.RayCraterDepthM * share;
                    bool complex = rm > 6000;
                    double reach = Clamp(rc * d.Range(16, 30), 0.2, 1.3);
                    int rays = d.Int(16, 28);
                    var k = new RayCrater
                    {
                        X = cx, Y = cy, Z = cz, Rc = rc, D = D, Hr = 0.2 * D, Hp = complex ? 0.4 * D : 0, Tf = complex ? 0.45 : 0.15,
                        Terraced = complex, Reach = reach, Rs = d.Range(500, 900) / R, Rays = new RayLine[rays],
                        Seed = AddressHash.Combine(AddressHash.Combine(spec.Seed, RayStream), (ulong)i),
                    };
                    k.Spacing = 2.4 * k.Rs;
                    double outer = Math.Max(reach, 2.6 * rc);
                    k.MinDot = 1 - 0.5 * outer * outer;
                    for (int j = 0; j < rays; j++)
                    {
                        double th = d.Range(0, DetMath.TwoPi), ct = DetMath.Cos(th), st = DetMath.Sin(th);
                        double dx = ct * e1x + st * e2x, dy = ct * e1y + st * e2y, dz = ct * e1z + st * e2z;
                        bool longRay = d.Chance(0.3);
                        double len = reach * (longRay ? d.Range(0.7, 1) : d.Range(0.3, 0.7));
                        k.Rays[j] = new RayLine
                        {
                            Dx = dx, Dy = dy, Dz = dz, Nx = cy * dz - cz * dy, Ny = cz * dx - cx * dz, Nz = cx * dy - cy * dx,
                            W0 = rc * d.Range(0.35, 0.8), Widen = d.Range(0.05, 0.12), Length = len, Strength = d.Range(0.65, 1),
                            Sub = d.Range(4, 8), Phase = d.Range(0, 6.3), Key = AddressHash.Combine(k.Seed, (ulong)j),
                        };
                    }
                    // The pre-impact level: the mean height around the rim (old craters at the centre do not count).
                    double sum = 0;
                    for (int j = 0; j < 8; j++)
                    {
                        double a = j * DetMath.TwoPi / 8, ca = DetMath.Cos(a), sa = DetMath.Sin(a);
                        double ox = ca * e1x + sa * e2x, oy = ca * e1y + sa * e2y, oz = ca * e1z + sa * e2z;
                        double cr = DetMath.Cos(0.95 * rc), sr = DetMath.Sin(0.95 * rc);
                        double px = cr * cx + sr * ox, py = cr * cy + sr * oy, pz = cr * cz + sr * oz;
                        p.CraterRims.Add((px, py, pz));
                        sum += Raw(px, py, pz, out _);
                    }
                    k.H0 = sum / 8;
                    p.Craters[i] = k;
                    p.Up += k.Hr + CraterField.RimHeight * 0.4 * 900;
                    p.Down += D + CraterField.FloorDepth * 0.4 * 900;
                    p.Probe(LandformKinds.RayedCraters, (cx, cy, cz), true);
                    double c1 = DetMath.Cos(rc), s1 = DetMath.Sin(rc);
                    p.Probe(LandformKinds.RayedCraters, (c1 * cx + s1 * e1x, c1 * cy + s1 * e1y, c1 * cz + s1 * e1z), true);
                    p.Info.Add(new LandformInfo(LandformKinds.RayedCraters, cx, cy, cz, e1x, e1y, e1z, reach * R, rm, D,
                        FormattableString.Invariant($"crater r {rm / 1000:0.0} km, {D:0} m deep, {rays} rays to {reach * R / 1000:0} km") +
                        (complex ? ", central peak, terraced walls" : "")));
                }
                // Inside a fresh crater the old relief is pulled to the pre-impact level, which lies within the old range.
                p.Down += RawSpan();
                p.Up += RawSpan();
            }

            if (l.LavaLakeCount > 0 && _volcanoes.Length > 0)
            {
                var d = new Draw(AddressHash.Combine(spec.Seed, LakeStream));
                int n = Math.Min(l.LavaLakeCount, _volcanoes.Length);
                var used = new bool[_volcanoes.Length];
                p.Lakes = new Lake[n];
                for (int i = 0; i < n; i++)
                {
                    int vi = d.Int(0, _volcanoes.Length - 1);
                    while (used[vi]) vi = (vi + 1) % _volcanoes.Length;
                    used[vi] = true;
                    Dome v = _volcanoes[vi];
                    // The caldera floor: the mean of its centre and six points halfway to the wall.
                    Perpendicular(v.X, v.Y, v.Z, 0.31, 0.83, 0.47, out double e1x, out double e1y, out double e1z);
                    double e2x = v.Y * e1z - v.Z * e1y, e2y = v.Z * e1x - v.X * e1z, e2z = v.X * e1y - v.Y * e1x;
                    double floor = Raw(v.X, v.Y, v.Z, out _), lowest = floor;
                    p.LakeFloors.Add((v.X, v.Y, v.Z));
                    for (int j = 0; j < 6; j++)
                    {
                        double a = j * DetMath.TwoPi / 6, ca = DetMath.Cos(a), sa = DetMath.Sin(a), r = 0.5 * v.Rc;
                        double cr = DetMath.Cos(r), sr = DetMath.Sin(r);
                        double px = cr * v.X + sr * (ca * e1x + sa * e2x), py = cr * v.Y + sr * (ca * e1y + sa * e2y), pz = cr * v.Z + sr * (ca * e1z + sa * e2z);
                        p.LakeFloors.Add((px, py, pz));
                        double hj = Raw(px, py, pz, out _);
                        floor += hj;
                        if (hj < lowest) lowest = hj;
                    }
                    floor /= 7;
                    var k = new Lake
                    {
                        Volcano = vi, X = v.X, Y = v.Y, Z = v.Z, Rc = v.Rc, MinDot = 1 - 0.5 * v.Rc * v.Rc,
                        Level = floor + l.LavaLakeFill * v.Dc, Floor = lowest,
                    };
                    p.Lakes[i] = k;
                    p.Probe(LandformKinds.LavaLakes, (v.X, v.Y, v.Z), true);
                    p.LakeInfo.Add(p.Info.Count);
                    p.Info.Add(new LandformInfo(LandformKinds.LavaLakes, v.X, v.Y, v.Z, e1x, e1y, e1z, v.Rc * R, v.Rc * R, l.LavaLakeFill * v.Dc,
                        LakeDetail(vi, v.Rc * R, k.Level - lowest)));
                }
            }
            return p;
        }

        /// <summary>A lava lake's dev readout (its <see cref="LandformInfo.Detail"/>).</summary>
        private static string LakeDetail(int volcano, double calderaRadiusM, double depthM) =>
            FormattableString.Invariant($"lava lake in volcano {volcano + 1}, caldera r {calderaRadiusM / 1000:0.0} km, lava {depthM:0} m deep");

        /// <summary>
        /// Of eight random directions (all drawn, a fixed draw order), the one off the polar caps with the lowest continent
        /// value (<paramref name="lowest"/>) or the one nearest <paramref name="target"/>. If every one lies on a cap, the
        /// one nearest the equator.
        /// </summary>
        private void PickSite(ref Draw d, SurfaceSpec spec, double target, bool lowest, out double x, out double y, out double z, out double value)
        {
            x = 0; y = 1; z = 0; value = 0;
            double best = double.MaxValue, bestLat = double.MaxValue, capLimit = spec.HasPolarCaps ? spec.PolarCapStart - 0.12 : 2;
            double fx = 0, fy = 1, fz = 0, fv = 0;
            bool found = false;
            for (int c = 0; c < 8; c++)
            {
                RandomDirection(ref d, out double cx, out double cy, out double cz);
                double cv = ContinentAt(cx, cy, cz), lat = cy < 0 ? -cy : cy;
                if (lat < bestLat) { bestLat = lat; fx = cx; fy = cy; fz = cz; fv = cv; }
                if (lat > capLimit) continue;
                double score = lowest ? cv : (cv > target ? cv - target : target - cv);
                if (score < best) { best = score; x = cx; y = cy; z = cz; value = cv; found = true; }
            }
            if (!found) { x = fx; y = fy; z = fz; value = fv; }
        }

        /// <summary>The continent noise value (−1…1) at a unit direction.</summary>
        private double ContinentAt(double x, double y, double z)
        {
            double cf = _s.ContinentFrequency;
            return _continents.Fbm(x * cf, y * cf, z * cf, _s.ContinentOctaves, Lacunarity, _s.ContinentGain);
        }

        /// <summary>
        /// The lateral coordinate (sine off the field's great circle) of fracture <paramref name="j"/> at along-coordinate
        /// <paramref name="e"/>: its base line plus the wander <see cref="Vents"/> adds there (taken at the base line; the
        /// wander changes little over its own size), so vents and probes sit in the troughs.
        /// </summary>
        private static double FractureAt(Placed lf, in VentField f, double cx, double cy, double cz, double tx, double ty, double tz, int j, double e)
        {
            double qb = f.O0 + j * f.Sp + f.Jitter[j] + f.A * DetMath.Sin(e * 3 + f.P);
            double se = e * f.SinL, ce = DetMath.Sqrt(Math.Max(0, 1 - se * se));
            var (x, y, z) = OnPlane(ce * cx + se * tx, ce * cy + se * ty, ce * cz + se * tz, f.Nx, f.Ny, f.Nz, qb);
            double fq = f.Fq, oj = 13.7 * j;
            return qb + f.Wq * lf.Warp!.Fbm(x * fq + 31.3, y * fq + 7.7, z * fq + 53.1, 2, 2, 0.5) +
                   StripeWander * f.Sp * lf.Detail!.Sample(x * fq + oj, y * fq + 5.3, z * fq + 2.9);
        }

        /// <summary>The highest of the mesa field's cut values among 48 points near its centre: a probe on a plateau top.</summary>
        private static (double, double, double) MesaTop(Placed lf, in MesaField f)
        {
            Perpendicular(f.X, f.Y, f.Z, 0.31, 0.83, 0.47, out double e1x, out double e1y, out double e1z);
            double e2x = f.Y * e1z - f.Z * e1y, e2y = f.Z * e1x - f.X * e1z, e2z = f.X * e1y - f.Y * e1x;
            (double, double, double) best = (f.X, f.Y, f.Z);
            double top = double.MinValue;
            for (int i = 0; i < 48; i++)
            {
                double r = 0.4 * f.Reach * DetMath.Sqrt((i + 0.5) / 48), a = i * 2.39996322972865332;
                double ca = DetMath.Cos(a) * r, sa = DetMath.Sin(a) * r;
                double x = f.X + ca * e1x + sa * e2x, y = f.Y + ca * e1y + sa * e2y, z = f.Z + ca * e1z + sa * e2z;
                Normalize(ref x, ref y, ref z);
                double rr = r / f.Reach;
                double m = MesaCut(lf, f, x, y, z, rr) - 0.15 * rr * rr / f.Delta;
                if (m > top) { top = m; best = (x, y, z); }
            }
            return best;
        }

        /// <summary>Most the erosion plain and the rift floors can move a height: the continents' detail and the ranges.</summary>
        private double DetailBound() => 2 * _s.ContinentAmplitudeM + (_s.HasMountains ? _s.MountainAmplitudeM : 0);

        /// <summary>The whole raw range without landforms, a safe bound for pulling heights toward a level inside it.</summary>
        private double RawSpan()
        {
            double hi = _s.ContinentAmplitudeM + (_s.HasMountains ? _s.MountainAmplitudeM : 0), lo = -_s.ContinentAmplitudeM;
            foreach (CraterField c in _craters)
            {
                hi += CraterField.RimHeight * c.MaxDepth * _radius;
                lo -= CraterField.FloorDepth * c.MaxDepth * _radius;
            }
            foreach (Dome v in _volcanoes) { hi += v.H; lo -= v.Dc; }
            foreach (Bowl b in _basins) { hi += BasinRing * b.D; lo -= b.D; }
            foreach (Trough t in _troughs) lo -= t.D;
            return hi - lo;
        }

        /// <summary>Deepest crater bowls (<paramref name="bowls"/>) or highest crater rims, summed over the scales, in metres.</summary>
        private double CraterBound(bool bowls)
        {
            double m = 0;
            foreach (CraterField c in _craters) m += (bowls ? CraterField.FloorDepth : CraterField.RimHeight) * c.MaxDepth * _radius;
            return m;
        }

        /// <summary>
        /// The prevailing wind's downwind direction at unit direction c, turned by <paramref name="turn"/> radians: easterly
        /// trades within 30° of the equator (blowing west and a little toward the equator), westerlies to 60°, polar
        /// easterlies beyond.
        /// </summary>
        private static void Wind(double cx, double cy, double cz, double turn, out double wx, out double wy, out double wz)
        {
            double r = DetMath.Sqrt(cx * cx + cz * cz);
            double ex, ey, ez, nx, ny, nz;
            if (r < 1e-6)
            {
                Perpendicular(cx, cy, cz, 1, 0, 0, out ex, out ey, out ez);
                nx = cy * ez - cz * ey;
                ny = cz * ex - cx * ez;
                nz = cx * ey - cy * ex;
            }
            else
            {
                ex = -cz / r; ey = 0; ez = cx / r;
                nx = -cy * cx / r; ny = r; nz = -cy * cz / r;
            }
            double lat = cy < 0 ? -cy : cy;
            double east = lat < 0.5 || lat > 0.866 ? -1 : 1;
            double north = lat < 0.5 ? (cy > 0 ? -0.3 : 0.3) : 0;
            double dx = east * ex + north * nx, dy = east * ey + north * ny, dz = east * ez + north * nz;
            Normalize(ref dx, ref dy, ref dz);
            // Turn about the local vertical.
            double sx = cy * dz - cz * dy, sy = cz * dx - cx * dz, sz = cx * dy - cy * dx;
            double ct = DetMath.Cos(turn), st = DetMath.Sin(turn);
            wx = ct * dx + st * sx;
            wy = ct * dy + st * sy;
            wz = ct * dz + st * sz;
            Normalize(ref wx, ref wy, ref wz);
        }

        /// <summary>Compass heading (degrees from north, east = 90) of tangent w at unit direction c.</summary>
        private static double Heading(double cx, double cy, double cz, double wx, double wy, double wz)
        {
            double r = DetMath.Sqrt(cx * cx + cz * cz);
            if (r < 1e-6) return 0;
            double e = (-cz * wx + cx * wz) / r, n = (-cy * cx * wx + r * r * wy - cy * cz * wz) / r;
            double deg = DetMath.Atan2(e, n) * 180 / DetMath.Pi;
            return deg < 0 ? deg + 360 : deg;
        }

        /// <summary>The unit direction at signed distance <paramref name="q"/> (sine) off the great circle through m with normal n.</summary>
        private static (double, double, double) OnPlane(double mx, double my, double mz, double nx, double ny, double nz, double q)
        {
            double k = DetMath.Sqrt(Math.Max(0, 1 - q * q));
            double x = k * mx + q * nx, y = k * my + q * ny, z = k * mz + q * nz;
            Normalize(ref x, ref y, ref z);
            return (x, y, z);
        }

        private static double Smooth01(double t)
        {
            if (t <= 0) return 0;
            if (t >= 1) return 1;
            return t * t * (3 - 2 * t);
        }

        private static ulong CellHash(ulong seed, long i, long j) =>
            SplitMix64.Mix(seed ^ unchecked((ulong)i * 0x9E3779B97F4A7C15UL ^ (ulong)j * 0xC2B2AE3D27D4EB4FUL));
    }
}
