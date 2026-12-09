using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.DeepSky;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Imaging;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Sky;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.GoldenCheck
{
    /// <summary>
    /// Deep-sky plan step 8, probe C0.5 (offline): the galactic centre's sky built the way the plugin builds a system's sky
    /// (<c>Rendering/SkyData.Build</c>: the near tier within 256 ly to the sprite limit, capped at 40 000 stars; the far tier
    /// baked at 2048² with dark clouds), timed, with previews; and home's sky toward the centre.
    /// Usage: <c>--bench-centre [png directory or -] [face resolution]</c>. Seed 92678FBC1719A9CB, density 1000.
    /// <para>Previews: all-sky panoramas in galactic coordinates (latitude up), longitude 0 toward home for the centre's
    /// sky and toward the centre for home's, with the near-tier stars splatted over the far tier, and a 60° × 30° crop at
    /// longitude 0 from home.</para>
    /// </summary>
    public static class CentreSkyBench
    {
        private const ulong Seed = 0x92678FBC1719A9CBUL;
        private const double ResolveRadiusLy = 256, CloudSearchRadiusLy = 1000;
        private const int MaxStars = 40000;

        public static int Run(string[] args)
        {
            var c = CultureInfo.InvariantCulture;
            string? dir = args.Length > 1 && args[1] != "-" ? args[1] : null;
            int faces = args.Length > 2 ? int.Parse(args[2], c) : 2048;
            var p = new GalaxyParameters(densityPerMille: 1000);
            var gen = new SectorGenerator(Seed, p);
            var regions = new RegionMap(Seed, p);
            Vbid centre = GalacticCentre.Id(Seed);
            Console.WriteLine("runtime: " + Program.RuntimeName() + ", " + Environment.ProcessorCount + " logical processors");
            Console.WriteLine("centre: " + centre + " \"" + GalacticCentre.Name(regions) + "\" at " + GalacticCentre.Position());

            GalaxyPosition home = HomeSystem.Position(p);
            var (hx, hy, hz) = GalacticCentre.Position().DeltaTo(home, p);
            Double3 towardHome = Unit(hx, hy, hz);
            Double3 towardCentre = new Double3(-towardHome.X, -towardHome.Y, -towardHome.Z);

            var results = new List<string>();
            Sky centreSky = Build("centre", gen, p, GalacticCentre.Position(), SkyFrame.ForSystem(centre), faces, results);
            Sky homeSky = Build("home", gen, p, home, SkyFrame.Home, faces, results);

            // The core as home sees it: near-tier stars and far-tier light within 5° of the centre's direction.
            int near5 = 0;
            foreach (VisibleStar s in homeSky.Stars.Stars)
                if (Dot(s.Direction, towardCentre) > Math.Cos(5 * Math.PI / 180)) near5++;
            Console.WriteLine(string.Format(c, "home toward the centre: {0} near-tier stars within 5°; far-tier mean luminance within 5° {1:0.000}, whole sky median {2:0.000}",
                near5, homeSky.MeanAround(towardCentre, 5), homeSky.MedianLuminance()));
            Console.WriteLine(string.Format(c, "centre sky: far-tier whole-sky median luminance {0:0.000}, brightest 1 % {1:0.000}; near-tier stars brighter than magnitude 0: {2}, than -2: {3}",
                centreSky.MedianLuminance(), centreSky.Percentile(0.99), CountBrighter(centreSky.Stars, 0), CountBrighter(centreSky.Stars, -2)));

            // The real nuclear star cluster holds millions of stars within about 15 ly (owner question C5): what the generated
            // galaxy has there.
            int within15 = 0, shown15 = 0;
            double mass15 = 0;
            for (long x = -1; x <= 0; x++)
                for (long y = -1; y <= 0; y++)
                    for (long z = -1; z <= 0; z++)
                        foreach (StarRecord r in gen.Generate(new SectorCoord(x, y, z)))
                            if (GalacticCentre.Position().DistanceLy(GalaxyPosition.Of(r), p) < 15) { within15++; mass15 += r.MassSolar; }
            foreach (VisibleStar s in centreSky.Stars.Stars) if (s.DistanceLy < 15) shown15++;
            float faintest = float.MinValue;
            foreach (VisibleStar s in centreSky.Stars.Stars) faintest = Math.Max(faintest, s.ApparentMagnitude);
            Console.WriteLine(string.Format(c, "within 15 ly of the centre: {0} generated stars ({1:0} solar masses), {2} of them in the near tier; the capped near tier's faintest star is magnitude {3:0.00}",
                within15, mass15, shown15, faintest));

            if (dir != null)
            {
                Directory.CreateDirectory(dir);
                centreSky.WritePanorama(Path.Combine(dir, "centre-sky-galactic.png"), towardHome, 2048, true);
                centreSky.WritePanorama(Path.Combine(dir, "centre-sky-far-only.png"), towardHome, 2048, false);
                homeSky.WritePanorama(Path.Combine(dir, "home-sky-galactic.png"), towardCentre, 2048, true);
                homeSky.WriteCrop(Path.Combine(dir, "home-toward-centre-60x30.png"), towardCentre, 60, 30, 1200, true);
                Console.WriteLine("previews in " + dir);
            }
            return 0;
        }

        private static int CountBrighter(VisibleStarList list, double magnitude)
        {
            int n = 0;
            foreach (VisibleStar s in list.Stars) if (s.ApparentMagnitude < magnitude) n++;
            return n;
        }

        private static Sky Build(string name, SectorGenerator gen, GalaxyParameters p, GalaxyPosition origin, SkyRotation rotation, int faces, List<string> results)
        {
            var c = CultureInfo.InvariantCulture;
            SpriteMapping mapping = SpriteMapping.Default;
            int h = (int)Math.Ceiling(ResolveRadiusLy / p.SectorSizeLy);
            var sectors = new List<SectorCoord>();
            for (long x = -h; x <= h; x++)
                for (long y = -h; y <= h; y++)
                    for (long z = -h; z <= h; z++)
                        sectors.Add(new SectorCoord(origin.Sector.X + x, origin.Sector.Y + y, origin.Sector.Z + z));
            var sw = Stopwatch.StartNew();
            var query = new VisibleStarQuery(gen, new VisibleStarQueryOptions { MaxCacheBytes = 0 });
            VisibleStarList list = query.Run(new VisibleStarRequest(origin, sectors, mapping.LimitingMagnitude, MaxStars));
            double queryMs = sw.Elapsed.TotalMilliseconds;
            Console.WriteLine(string.Format(c, "{0}: near tier {1} sectors, {2} stars tested, {3} kept (cap {4}{5}), limit {6:0.0} mag, {7:0} ms",
                name, sectors.Count, list.StarsTested, list.Stars.Count, MaxStars, list.Stars.Count >= MaxStars ? ", CAPPED" : "", mapping.LimitingMagnitude, queryMs));

            sw.Restart();
            var deep = new DeepSkyGenerator(Seed, p);
            var request = new FarSkyRequest(Seed, p, origin, rotation, ResolveRadiusLy, mapping,
                new FarSkySettings(faceResolution: faces, cloudSearchRadiusLy: CloudSearchRadiusLy), new Clouds(deep, p));
            FarSkyBake bake = FarSkyBaker.Bake(request);
            double farMs = sw.Elapsed.TotalMilliseconds;
            FarSkyStats s = bake.Stats;
            Console.WriteLine(string.Format(c, "{0}: far tier {1}² faces, {2:0} ms (model {3:0}, diffuse {4:0}, points {5:0} [{6} baked], compose+BC1 {7:0})",
                name, faces, farMs, s.ModelMs, s.DiffuseMs, s.PointsMs, s.Points, s.ComposeMs));
            return new Sky(bake, request, list);
        }

        private static Double3 Unit(double x, double y, double z)
        {
            double n = Math.Sqrt(x * x + y * y + z * z);
            return new Double3(x / n, y / n, z / n);
        }

        private static double Dot(Double3 a, Double3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        /// <summary>The dark clouds of the far tier, as the plugin's <c>DeepSkyClouds</c> finds them.</summary>
        private sealed class Clouds : IFarSkyClouds
        {
            private readonly DeepSkyGenerator deep;
            private readonly GalaxyParameters parameters;

            public Clouds(DeepSkyGenerator deep, GalaxyParameters parameters)
            {
                this.deep = deep;
                this.parameters = parameters;
            }

            public int Version => 1;

            public IReadOnlyList<FarSkyCloud> CloudsNear(GalaxyPosition viewer, double radiusLy)
            {
                int h = (int)Math.Ceiling((radiusLy + DeepSkyGenerator.MaxRadiusLy) / parameters.SectorSizeLy);
                SectorCoord c = viewer.Sector;
                var slabs = new List<FarSkyCloud>[2 * h + 1];
                Parallel.For(0, slabs.Length, i =>
                {
                    var found = new List<FarSkyCloud>();
                    long x = i - h;
                    for (long y = -h; y <= h; y++)
                        for (long z = -h; z <= h; z++)
                            foreach (DeepSkyObject o in deep.GenerateField(new SectorCoord(c.X + x, c.Y + y, c.Z + z)))
                            {
                                if (o.Kind != DeepSkyKind.DarkNebula || !(o.Opacity > 0)) continue;
                                var (dx, dy, dz) = viewer.DeltaTo(o.Position, parameters);
                                if (Math.Sqrt(dx * dx + dy * dy + dz * dz) - o.RadiusLy > radiusLy) continue;
                                found.Add(new FarSkyCloud(o.Position, o.RadiusLy, o.Opacity));
                            }
                    slabs[i] = found;
                });
                var clouds = new List<FarSkyCloud>();
                foreach (List<FarSkyCloud> s in slabs) clouds.AddRange(s);
                return clouds;
            }
        }

        /// <summary>A baked sky with its near-tier stars, and previews of it.</summary>
        private sealed class Sky
        {
            private readonly FarSkyRequest request;
            private readonly byte[][] faces = new byte[6][];
            private readonly int n;

            public Sky(FarSkyBake bake, FarSkyRequest request, VisibleStarList stars)
            {
                this.request = request;
                Stars = stars;
                n = bake.FaceResolution;
                for (int f = 0; f < 6; f++) faces[f] = Dxt.DecodeLevel0(bake.Faces[f], n, n, false);
            }

            public VisibleStarList Stars { get; }

            private int Texel(Double3 g, out int face)
            {
                FarSkyFace f = FarSkyFaces.Locate(FarSkyFaces.GalacticToCube(g, request.Rotation), out double sc, out double tc);
                int i = Math.Min(n - 1, (int)((sc + 1) / 2 * n)), j = Math.Min(n - 1, (int)((tc + 1) / 2 * n));
                face = (int)f;
                return (j * n + i) * 4;
            }

            private double Luminance(Double3 g)
            {
                int t = Texel(g, out int f);
                byte[] px = faces[f];
                return (0.2126 * px[t] + 0.7152 * px[t + 1] + 0.0722 * px[t + 2]) / 255.0;
            }

            /// <summary>Mean far-tier luminance within <paramref name="deg"/> of <paramref name="axis"/> (sampled).</summary>
            public double MeanAround(Double3 axis, double deg)
            {
                double sum = 0;
                int count = 0;
                Basis(axis, out Double3 e1, out Double3 e2);
                for (int k = 0; k < 2000; k++)
                {
                    double r = deg * Math.PI / 180 * Math.Sqrt((k + 0.5) / 2000), a = k * 2.399963;
                    double cr = Math.Cos(r), sr = Math.Sin(r);
                    var g = new Double3(axis.X * cr + (e1.X * Math.Cos(a) + e2.X * Math.Sin(a)) * sr,
                        axis.Y * cr + (e1.Y * Math.Cos(a) + e2.Y * Math.Sin(a)) * sr, axis.Z * cr + (e1.Z * Math.Cos(a) + e2.Z * Math.Sin(a)) * sr);
                    sum += Luminance(g);
                    count++;
                }
                return sum / count;
            }

            private List<double>? sorted;

            private List<double> Sorted()
            {
                if (sorted != null) return sorted;
                sorted = new List<double>();
                for (int k = 0; k < 20000; k++)
                {
                    // Fibonacci sphere: even sampling of the whole sky.
                    double z = 1 - 2 * (k + 0.5) / 20000, r = Math.Sqrt(1 - z * z), a = k * 2.399963229728653;
                    sorted.Add(Luminance(new Double3(r * Math.Cos(a), r * Math.Sin(a), z)));
                }
                sorted.Sort();
                return sorted;
            }

            public double MedianLuminance() => Sorted()[Sorted().Count / 2];
            public double Percentile(double q) => Sorted()[(int)(q * (Sorted().Count - 1))];

            private static void Basis(Double3 axis, out Double3 e1, out Double3 e2)
            {
                Double3 up = Math.Abs(axis.Z) < 0.9 ? new Double3(0, 0, 1) : new Double3(1, 0, 0);
                e1 = Unit(up.Y * axis.Z - up.Z * axis.Y, up.Z * axis.X - up.X * axis.Z, up.X * axis.Y - up.Y * axis.X);
                e2 = new Double3(axis.Y * e1.Z - axis.Z * e1.Y, axis.Z * e1.X - axis.X * e1.Z, axis.X * e1.Y - axis.Y * e1.X);
            }

            /// <summary>Galactic panorama, longitude 0 at <paramref name="forward"/> (projected on the disc), increasing left.</summary>
            public void WritePanorama(string path, Double3 forward, int width, bool stars) =>
                WriteView(path, forward, 360, 180, width, stars);

            /// <summary>A crop <paramref name="lonDeg"/> × <paramref name="latDeg"/> about longitude 0, latitude 0.</summary>
            public void WriteCrop(string path, Double3 forward, double lonDeg, double latDeg, int width, bool stars) =>
                WriteView(path, forward, lonDeg, latDeg, width, stars);

            private void WriteView(string path, Double3 forward, double lonDeg, double latDeg, int pw, bool stars)
            {
                int ph = (int)Math.Round(pw * latDeg / lonDeg);
                double a0 = Math.Atan2(forward.Y, forward.X);
                double lonSpan = lonDeg * Math.PI / 180, latSpan = latDeg * Math.PI / 180;
                var img = new double[pw * ph * 3];
                for (int y = 0; y < ph; y++)
                {
                    double b = latSpan / 2 - (y + 0.5) * latSpan / ph;
                    for (int x = 0; x < pw; x++)
                    {
                        double l = lonSpan / 2 - (x + 0.5) * lonSpan / pw;
                        var g = new Double3(Math.Cos(b) * Math.Cos(l + a0), Math.Cos(b) * Math.Sin(l + a0), Math.Sin(b));
                        int t = Texel(g, out int f);
                        int o = (y * pw + x) * 3;
                        img[o] = faces[f][t] / 255.0;
                        img[o + 1] = faces[f][t + 1] / 255.0;
                        img[o + 2] = faces[f][t + 2] / 255.0;
                    }
                }
                if (stars)
                {
                    // Near-tier stars as points: brightness from magnitude (a point of magnitude 1 at full white), a
                    // one-pixel halo for the brightest. A preview of where they are and how many, not of the in-game sprites.
                    foreach (VisibleStar s in Stars.Stars)
                    {
                        Double3 d = s.Direction;
                        double l = Math.Atan2(d.Y, d.X) - a0;
                        while (l > Math.PI) l -= 2 * Math.PI;
                        while (l < -Math.PI) l += 2 * Math.PI;
                        double b = Math.Asin(Math.Max(-1, Math.Min(1, d.Z)));
                        int x = (int)Math.Floor((lonSpan / 2 - l) / lonSpan * pw), y = (int)Math.Floor((latSpan / 2 - b) / latSpan * ph);
                        if (x < 0 || y < 0 || x >= pw || y >= ph) continue;
                        double v = Math.Min(4, Math.Pow(10, -0.4 * (s.ApparentMagnitude - 1)));
                        Add(img, pw, ph, x, y, v, s.Color);
                        if (v > 0.5)
                            for (int k = -1; k <= 1; k++)
                                for (int m = -1; m <= 1; m++)
                                    if (k != 0 || m != 0) Add(img, pw, ph, x + k, y + m, 0.3 * v, s.Color);
                    }
                }
                var rgba = new byte[pw * ph * 4];
                for (int i = 0; i < pw * ph; i++)
                {
                    rgba[i * 4] = (byte)Math.Round(255 * Math.Min(1, img[i * 3]));
                    rgba[i * 4 + 1] = (byte)Math.Round(255 * Math.Min(1, img[i * 3 + 1]));
                    rgba[i * 4 + 2] = (byte)Math.Round(255 * Math.Min(1, img[i * 3 + 2]));
                    rgba[i * 4 + 3] = 255;
                }
                FarSkyBench.WritePng(path, rgba, pw, ph);
            }

            private static void Add(double[] img, int pw, int ph, int x, int y, double v, SrgbColor c)
            {
                if (x < 0 || y < 0 || x >= pw || y >= ph) return;
                int o = (y * pw + x) * 3;
                img[o] += v * c.R;
                img[o + 1] += v * c.G;
                img[o + 2] += v * c.B;
            }
        }
    }
}
