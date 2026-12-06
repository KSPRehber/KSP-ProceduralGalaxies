using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Systems;
using Xunit;
using Xunit.Abstractions;

namespace ProceduralGalaxies.Core.Tests.Surface
{
    /// <summary>
    /// Bodies with each landform candidate (looks phase B6), from sector 420.0.0 of the "Kerbal" seed: the generator asked
    /// for one landform kind and forced past its draw, so every suitable body gets it.
    /// </summary>
    internal static class LandformBodies
    {
        public static readonly LandformKinds[] Kinds =
        {
            LandformKinds.DuneSeas, LandformKinds.Mesas, LandformKinds.RiftValleys, LandformKinds.RayedCraters, LandformKinds.FrostVents,
            LandformKinds.LavaLakes,
        };

        private static readonly Lazy<List<(BodyData Body, KspBodySpec Ksp)>> Candidates = new Lazy<List<(BodyData, KspBodySpec)>>(Find);
        private static readonly Lazy<Dictionary<LandformKinds, List<(BodyData Body, KspBodySpec Ksp, SurfaceSpec Spec)>>> Cache =
            new Lazy<Dictionary<LandformKinds, List<(BodyData, KspBodySpec, SurfaceSpec)>>>(Build);

        /// <summary>Up to three bodies per landform kind, with the spec made with only that kind.</summary>
        public static IReadOnlyList<(BodyData Body, KspBodySpec Ksp, SurfaceSpec Spec)> With(LandformKinds kind) => Cache.Value[kind];

        public static IEnumerable<object[]> KindData() => Kinds.Select(k => new object[] { k });

        public static IReadOnlyList<(BodyData Body, KspBodySpec Ksp)> All => Candidates.Value;

        private static Dictionary<LandformKinds, List<(BodyData, KspBodySpec, SurfaceSpec)>> Build()
        {
            var d = new Dictionary<LandformKinds, List<(BodyData, KspBodySpec, SurfaceSpec)>>();
            foreach (LandformKinds kind in Kinds)
            {
                var list = new List<(BodyData, KspBodySpec, SurfaceSpec)>();
                foreach (var (b, k) in Candidates.Value)
                {
                    if (list.Count >= 3) break;
                    SurfaceSpec? s = SurfaceGenerator.Generate(b, k, landforms: kind, forceLandforms: true);
                    if (s != null && (s.Landforms.Kinds & kind) != 0) list.Add((b, k, s));
                }
                d[kind] = list;
            }
            return d;
        }

        /// <summary>Solid bodies of the first 60 systems of the sector: enough of every kind, style and air.</summary>
        private static List<(BodyData, KspBodySpec)> Find()
        {
            var stars = new SectorGenerator(0x92678FBC1719A9CBUL, GalaxyParameters.Default);
            var systems = new SystemGenerator(GalaxyParameters.Default);
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default);
            var sector = new SectorCoord(420, 0, 0);
            var found = new List<(BodyData, KspBodySpec)>();
            int n = Math.Min(60, stars.Generate(sector).Count);
            for (int i = 0; i < n; i++)
            {
                StarSystemData sys = systems.Generate(stars.GenerateStar(sector, i));
                var byId = new Dictionary<string, BodyData>();
                foreach (BodyData p in sys.Planets)
                {
                    byId[p.Id.ToString()] = p;
                    foreach (BodyData m in p.Moons) byId[m.Id.ToString()] = m;
                }
                foreach (KspBodySpec k in mapper.Map(sys).Bodies)
                    if (byId.TryGetValue(k.Id.ToString(), out BodyData? b) && b.HasSolidSurface) found.Add((b, k));
            }
            return found;
        }
    }

    public class LandformTests
    {
        private readonly ITestOutputHelper _out;
        public LandformTests(ITestOutputHelper output) => _out = output;

        private static readonly Dictionary<LandformKinds, string> BiomeOf = new Dictionary<LandformKinds, string>
        {
            [LandformKinds.DuneSeas] = "Dune Fields", [LandformKinds.Mesas] = "Mesas", [LandformKinds.RiftValleys] = "Rift Floor",
            [LandformKinds.RayedCraters] = "Crater Rays", [LandformKinds.FrostVents] = "Vent Fields", [LandformKinds.LavaLakes] = "Lava Lake",
        };

        [Theory]
        [MemberData(nameof(LandformBodies.KindData), MemberType = typeof(LandformBodies))]
        public void EveryLandform_HasSuitableBodiesNearHome(LandformKinds kind)
        {
            Assert.NotEmpty(LandformBodies.With(kind));
            foreach (var (_, _, spec) in LandformBodies.With(kind))
            {
                Assert.True(spec.IsValid(out string why), kind + ": " + why);
                Assert.Equal(kind, spec.Landforms.Kinds); // asked for one kind, got only that one
            }
        }

        /// <summary>
        /// The version gate: version 2 surfaces have no landforms, version 3 only its three kinds (dune seas, rayed craters,
        /// lava lakes; even when asked for the others and forced), version 4 all six by the body rules. The three version 3
        /// kinds land on the same bodies in both versions.
        /// </summary>
        [Fact]
        public void VersionGate_Version3KeepsItsThreeKinds_Version4AddsMesasRiftsAndVents()
        {
            Assert.Equal(LandformKinds.None, SurfaceGenerator.LandformsAt(2));
            Assert.Equal(LandformKinds.DuneSeas | LandformKinds.RayedCraters | LandformKinds.LavaLakes, SurfaceGenerator.LandformsAt(3));
            Assert.Equal(LandformKinds.All, SurfaceGenerator.LandformsAt(4));
            Assert.Equal(4, SurfaceGenerator.Version);
            Assert.Equal(SurfaceGenerator.EnabledLandforms, SurfaceGenerator.LandformsAt(SurfaceGenerator.Version));
            var added = LandformKinds.Mesas | LandformKinds.RiftValleys | LandformKinds.FrostVents;
            int v3With = 0;
            var v4Kinds = new Dictionary<LandformKinds, int>();
            foreach (var (b, k) in SurfaceBodies.All.Concat(LandformBodies.All))
            {
                Assert.False(SurfaceGenerator.Generate(b, k, version: 2)!.Landforms.Any);
                Assert.False(SurfaceGenerator.Generate(b, k, version: 2, landforms: LandformKinds.All, forceLandforms: true)!.Landforms.Any);
                SurfaceSpec v3 = SurfaceGenerator.Generate(b, k, version: 3)!;
                Assert.Equal(3, v3.Version);
                Assert.Equal(LandformKinds.None, v3.Landforms.Kinds & added);
                Assert.Equal(LandformKinds.None, SurfaceGenerator.Generate(b, k, version: 3, landforms: added, forceLandforms: true)!.Landforms.Kinds);
                Assert.True(v3.IsValid(out string why), b.Id + ": " + why);
                if (v3.Landforms.Any) v3With++;
                SurfaceSpec v4 = SurfaceGenerator.Generate(b, k)!;
                Assert.Equal(4, v4.Version);
                Assert.True(v4.IsValid(out why), b.Id + ": " + why);
                Assert.Equal(v3.Landforms.Kinds, v4.Landforms.Kinds & SurfaceGenerator.Version3Landforms);
                foreach (LandformKinds kind in LandformBodies.Kinds)
                    if ((v4.Landforms.Kinds & kind) != 0) v4Kinds[kind] = v4Kinds.TryGetValue(kind, out int n) ? n + 1 : 1;
            }
            _out.WriteLine("version 3: " + v3With + " bodies with landforms; version 4: " +
                           string.Join(", ", v4Kinds.OrderBy(kv => kv.Key).Select(kv => kv.Key + " " + kv.Value)));
            Assert.True(v3With > 0, "version 3 still places its landforms");
            foreach (LandformKinds kind in new[] { LandformKinds.Mesas, LandformKinds.RiftValleys, LandformKinds.FrostVents })
                Assert.True(v4Kinds.TryGetValue(kind, out int n) && n > 0, kind + ": no body gets it at version 4");
        }

        /// <summary>
        /// A body that version 4 gives none of the new kinds keeps its version 3 surface exactly (only the version number
        /// differs; on tiger-stripe worlds also the muted stripe colour), so the new rules touch only the bodies that get a
        /// mesa field, a rift or a vent field.
        /// </summary>
        [Fact]
        public void Version4_WithoutTheNewKinds_IsTheVersion3Surface()
        {
            int same = 0, changed = 0, tigers = 0;
            foreach (var (b, k) in LandformBodies.All)
            {
                SurfaceSpec v3 = SurfaceGenerator.Generate(b, k, version: 3)!, v4 = SurfaceGenerator.Generate(b, k)!;
                if ((v4.Landforms.Kinds & ~SurfaceGenerator.Version3Landforms) != 0)
                {
                    changed++;
                    continue;
                }
                same++;
                Assert.True(v3.Landforms.Equals(v4.Landforms) && v3.Features.Equals(v4.Features), b.Id.ToString());
                Assert.Equal(v3.Style, v4.Style);
                Assert.Equal(v3.MinHeightM, v4.MinHeightM);
                Assert.Equal(v3.MaxHeightM, v4.MaxHeightM);
                Assert.Equal(v3.SeaLevelOffsetM, v4.SeaLevelOffsetM);
                Assert.Equal(v3.BandLowM, v4.BandLowM);
                Assert.Equal(v3.BandHighM, v4.BandHighM);
                Assert.Equal(v3.BiomeMask, v4.BiomeMask);
                Assert.Equal(v3.ContinentAmplitudeM, v4.ContinentAmplitudeM);
                Assert.Equal(v3.CraterDepthScale, v4.CraterDepthScale);
                TerrainField a = new TerrainField(v3), c = new TerrainField(v4);
                Assert.Equal(a.Biomes, c.Biomes);
                // Version 4 mutes the tiger stripes' blue (palette accent and pattern): their colours differ, nothing else.
                bool stripes = v4.Style == SurfaceStyle.TigerStripes;
                if (stripes) tigers++;
                else Assert.Equal(v3.AccentColor, v4.AccentColor);
                for (int i = 0; i < 64; i++)
                {
                    SurfaceGenerator.FibonacciDirection(i, 64, out double x, out double y, out double z);
                    SurfaceSample p = a.Sample(x, y, z), q = c.Sample(x, y, z);
                    if (!stripes) Assert.Equal(p, q);
                    Assert.Equal(p.Height, q.Height);
                    Assert.Equal(p.Biome, q.Biome);
                    Assert.Equal(p.A, q.A);
                }
            }
            _out.WriteLine($"{same} bodies unchanged ({tigers} of them tiger-stripe worlds, colours muted), {changed} got mesas, rifts or vent fields");
            Assert.True(same > 20 && changed > 3, $"{same} unchanged, {changed} changed");
        }

        /// <summary>
        /// Rift valleys on about one body in twelve (owner, 2026-12-05; the candidate rules gave about one in four): the mean
        /// rift chance over the sample, and the bodies the draws actually give one (a small sample, so a loose bound). Only
        /// bodies whose roll falls under their chance get one, never archipelagos nor icy bodies with B3 rift canyons. Mesas
        /// only where there is air on rocky worlds, vent fields only on icy bodies.
        /// </summary>
        [Fact]
        public void Version4_RiftsOnAboutOneBodyInTwelve_AndEachNewKindFollowsItsRules()
        {
            int bodies = 0, rifts = 0;
            double expected = 0;
            foreach (var (b, k) in LandformBodies.All)
            {
                SurfaceSpec s = SurfaceGenerator.Generate(b, k)!;
                bodies++;
                bool icy = b.Kind == BodyKind.Ice || b.Kind == BodyKind.IcyMoon;
                if (s.Landforms.MesaFieldCount > 0) Assert.True(b.Kind == BodyKind.Rocky && k.Atmosphere != null, b.Id + ": mesas");
                if (s.Landforms.VentFieldCount > 0) Assert.True(icy, b.Id + ": vents");
                double chance = SurfaceGenerator.RiftChance(b.Kind, s.Style, s.Features);
                Assert.InRange(chance, 0, 0.16);
                expected += chance;
                if (s.Landforms.RiftCount == 0) continue;
                rifts++;
                Assert.True(chance > 0, b.Id + ": a rift where the rules give none");
                Assert.NotEqual(SurfaceStyle.Archipelago, s.Style);
                Assert.False(icy && s.Features.CanyonCount > 0, b.Id + ": a rift valley beside rift canyons");
                Assert.InRange(s.Landforms.RiftCount, 1, 2);
            }
            _out.WriteLine($"rift valleys on {rifts} of {bodies} bodies (1 in {(double)bodies / Math.Max(1, rifts):0.0}); " +
                           $"mean chance 1 in {bodies / expected:0.0}");
            Assert.InRange(expected / bodies, 1 / 14.0, 1 / 10.0);
            Assert.InRange((double)rifts / bodies, 1 / 24.0, 1 / 6.0);
            // The candidate rules gave about one body in four; version 4 keeps a third of each chance.
            Assert.Equal(0.45 * 0.33, SurfaceGenerator.RiftChance(BodyKind.Rocky, SurfaceStyle.IronRed, SurfaceFeatures.None), 12);
            Assert.Equal(0, SurfaceGenerator.RiftChance(BodyKind.Ocean, SurfaceStyle.Archipelago, SurfaceFeatures.None));
        }

        /// <summary>
        /// Asking for landforms changes nothing but the landforms: a body the rules leave without any is the default surface
        /// exactly (the six new draws come after every old one), and a body with some keeps every other spec value.
        /// </summary>
        [Fact]
        public void AskingForLandforms_ChangesNothingElse()
        {
            int unchanged = 0, changed = 0;
            foreach (var (b, k) in LandformBodies.All)
            {
                SurfaceSpec plain = SurfaceGenerator.Generate(b, k)!, asked = SurfaceGenerator.Generate(b, k, landforms: LandformKinds.All)!;
                Assert.Equal(plain.Style, asked.Style);
                Assert.True(plain.Features.Equals(asked.Features) || asked.Landforms.Any, b.Id + ": features moved");
                Assert.Equal(plain.ContinentFrequency, asked.ContinentFrequency);
                Assert.Equal(plain.LowColor, asked.LowColor);
                Assert.Equal(plain.AccentAmount, asked.AccentAmount);
                if (asked.Landforms.Any)
                {
                    changed++;
                    continue;
                }
                unchanged++;
                Assert.Equal(plain.MinHeightM, asked.MinHeightM);
                Assert.Equal(plain.MaxHeightM, asked.MaxHeightM);
                Assert.Equal(plain.SeaLevelOffsetM, asked.SeaLevelOffsetM);
                Assert.Equal(plain.BiomeMask, asked.BiomeMask);
                TerrainField a = new TerrainField(plain), c = new TerrainField(asked);
                Assert.Equal(a.Biomes, c.Biomes);
                for (int i = 0; i < 64; i++)
                {
                    SurfaceGenerator.FibonacciDirection(i, 64, out double x, out double y, out double z);
                    Assert.Equal(a.Sample(x, y, z), c.Sample(x, y, z));
                }
            }
            _out.WriteLine($"{changed} bodies got landforms by the rules, {unchanged} did not");
            Assert.True(unchanged > 5 && changed > 5, $"{changed} with, {unchanged} without");
        }

        /// <summary>A spec with landforms and the same spec without them agree everywhere outside the landforms' caps.</summary>
        [Theory]
        [MemberData(nameof(LandformBodies.KindData), MemberType = typeof(LandformBodies))]
        public void OutsideTheLandforms_TheSurfaceIsUntouched(LandformKinds kind)
        {
            var rnd = new Random(11);
            foreach (var (_, _, spec) in LandformBodies.With(kind))
            {
                var with = new TerrainField(spec);
                var without = new TerrainField(Without(spec));
                int outside = 0;
                for (int i = 0; i < 4000; i++)
                {
                    NoiseTests.UnitVector(rnd, out double x, out double y, out double z);
                    if (with.NearLandform(x, y, z)) continue;
                    outside++;
                    SurfaceSample p = with.Sample(x, y, z), q = without.Sample(x, y, z);
                    Assert.Equal(q.Height, p.Height);
                    Assert.Equal(q.R, p.R);
                    Assert.Equal(q.G, p.G);
                    Assert.Equal(q.B, p.B);
                    Assert.Equal(q.Glow, p.Glow);
                    Assert.Equal(without.Biomes[q.Biome], with.Biomes[p.Biome]);
                }
                Assert.True(outside > 400, kind + ": only " + outside + " points outside the landforms");
            }
        }

        [Theory]
        [MemberData(nameof(LandformBodies.KindData), MemberType = typeof(LandformBodies))]
        public void Landforms_AreDeterministic(LandformKinds kind)
        {
            foreach (var (b, k, spec) in LandformBodies.With(kind))
            {
                SurfaceSpec again = SurfaceGenerator.Generate(b, k, landforms: kind, forceLandforms: true)!;
                Assert.True(spec.Landforms.Equals(again.Landforms));
                Assert.Equal(spec.MinHeightM, again.MinHeightM);
                Assert.Equal(spec.MaxHeightM, again.MaxHeightM);
                Assert.Equal(spec.BiomeMask, again.BiomeMask);
                TerrainField f = new TerrainField(spec), g = new TerrainField(again);
                Assert.Equal(f.FeatureProbes().ToList(), g.FeatureProbes().ToList());
                foreach (var (_, x, y, z) in f.LandformBiomeProbes())
                    for (int i = 0; i < 50; i++)
                    {
                        // Points scattered around each landform.
                        double a = i * 0.7, r = 0.002 * i;
                        double px = x + r * Math.Cos(a) * y, py = y + r * Math.Sin(a) * z, pz = z + r * Math.Cos(a) * x;
                        double m = Math.Sqrt(px * px + py * py + pz * pz);
                        Assert.Equal(f.Sample(px / m, py / m, pz / m), g.Sample(px / m, py / m, pz / m));
                    }
            }
        }

        [Theory]
        [MemberData(nameof(LandformBodies.KindData), MemberType = typeof(LandformBodies))]
        public void Landforms_StayInBounds(LandformKinds kind)
        {
            foreach (var (_, _, spec) in LandformBodies.With(kind))
            {
                var field = new TerrainField(spec);
                int clamped = 0, n = 0;
                foreach (var (_, px, py, pz) in field.LandformBiomeProbes())
                {
                    var rnd = new Random(5);
                    double cap = 0.05;
                    for (int i = 0; i < 4000; i++)
                    {
                        // Dense around the landform, where its extremes are.
                        double x = px + cap * (rnd.NextDouble() * 2 - 1), y = py + cap * (rnd.NextDouble() * 2 - 1), z = pz + cap * (rnd.NextDouble() * 2 - 1);
                        double m = Math.Sqrt(x * x + y * y + z * z);
                        double h = field.Height(x / m, y / m, z / m);
                        Assert.InRange(h, spec.MinHeightM, spec.MaxHeightM);
                        n++;
                        if (h == spec.MinHeightM || h == spec.MaxHeightM) clamped++;
                    }
                }
                Assert.True(clamped <= n / 200, kind + ": " + clamped + " of " + n + " samples clamped");
                Assert.InRange(field.RawMinM + spec.SeaLevelOffsetM, double.MinValue, spec.MinHeightM);
                Assert.InRange(field.RawMaxM + spec.SeaLevelOffsetM, spec.MaxHeightM, double.MaxValue);
                foreach (var (x, y, z) in field.FeatureProbes())
                {
                    double h = field.Height(x, y, z);
                    Assert.True(h > spec.MinHeightM && h < spec.MaxHeightM, kind + ": a landform extreme sits on the height bound");
                }
            }
        }

        /// <summary>
        /// Heights are continuous through every landform (walks of 20 m steps in four directions through each probe) and
        /// across the map's wrap (longitude ±180°), and no slope is steeper than a terrain mesh can follow.
        /// </summary>
        [Theory]
        [MemberData(nameof(LandformBodies.KindData), MemberType = typeof(LandformBodies))]
        public void Heights_AreContinuous_AndHaveNoSeam(LandformKinds kind)
        {
            double worst = 0;
            foreach (var (_, _, spec) in LandformBodies.With(kind))
            {
                var field = new TerrainField(spec);
                const double stepM = 20;
                double step = stepM / spec.RadiusM;
                foreach (var (_, px, py, pz) in field.LandformBiomeProbes())
                    for (int dir = 0; dir < 4; dir++)
                    {
                        Tangent(px, py, pz, dir * Math.PI / 4, out double tx, out double ty, out double tz);
                        double prev = double.NaN;
                        for (int i = -1500; i <= 1500; i++)
                        {
                            double a = i * step, x = px + a * tx, y = py + a * ty, z = pz + a * tz;
                            double m = Math.Sqrt(x * x + y * y + z * z);
                            double h = field.Height(x / m, y / m, z / m);
                            if (!double.IsNaN(prev))
                            {
                                double slope = Math.Abs(h - prev) / stepM;
                                worst = Math.Max(worst, slope);
                                Assert.True(slope < 2.5, kind + ": jump of " + (h - prev).ToString("F1") + " m over 20 m");
                            }
                            prev = h;
                        }
                    }
                // The map wrap: longitude −180° and +180° are the same meridian.
                for (int j = 0; j < 2000; j++)
                {
                    double lat = -Math.PI / 2 + (j + 0.5) * Math.PI / 2000, c = Math.Cos(lat), s = Math.Sin(lat);
                    double west = field.Height(c * Math.Cos(-Math.PI), s, c * Math.Sin(-Math.PI));
                    double east = field.Height(c * Math.Cos(Math.PI), s, c * Math.Sin(Math.PI));
                    Assert.True(Math.Abs(west - east) < 1e-6, kind + ": seam of " + (west - east) + " m at the wrap");
                }
            }
            _out.WriteLine(kind + ": steepest 20 m step " + worst.ToString("F2"));
        }

        [Theory]
        [MemberData(nameof(LandformBodies.KindData), MemberType = typeof(LandformBodies))]
        public void LandformBiomes_AppearWherePlaced(LandformKinds kind)
        {
            int hits = 0, probes = 0;
            foreach (var (_, _, spec) in LandformBodies.With(kind))
            {
                var field = new TerrainField(spec);
                Assert.Contains(BiomeOf[kind], field.Biomes);
                Assert.Equal(spec.Landforms.Kinds, field.PlacedLandforms.Select(l => l.Kind).Aggregate((a, b) => a | b));
                foreach (var (k, x, y, z) in field.LandformBiomeProbes())
                {
                    Assert.Equal(kind, k);
                    probes++;
                    if (field.Biomes[field.Sample(x, y, z).Biome] == BiomeOf[kind]) hits++;
                }
                // The biome is listed and has a name like the others: letters and spaces only.
                foreach (string b in field.Biomes) Assert.Matches("^[A-Za-z ]+$", b);
            }
            Assert.True(hits >= 0.8 * probes, kind + ": " + hits + " of " + probes + " probes in " + BiomeOf[kind]);
        }

        [Fact]
        public void LavaLakes_AreFlat_Glow_AndReportTheirLevel()
        {
            int lakes = 0;
            foreach (var (_, _, spec) in LandformBodies.With(LandformKinds.LavaLakes))
            {
                Assert.True(spec.Glows);
                var field = new TerrainField(spec);
                IReadOnlyList<LavaLake> list = field.LavaLakes;
                Assert.Equal(Math.Min(spec.Landforms.LavaLakeCount, spec.Features.VolcanoCount), list.Count);
                foreach (LavaLake lake in list)
                {
                    lakes++;
                    Assert.True(lake.RadiusM > 500 && lake.MaxDepthM > 0, "radius " + lake.RadiusM + ", depth " + lake.MaxDepthM);
                    Assert.Equal("Lava Lake", field.Biomes[field.Sample(lake.X, lake.Y, lake.Z).Biome]);
                    Tangent(lake.X, lake.Y, lake.Z, 0.3, out double tx, out double ty, out double tz);
                    int molten = 0;
                    for (int i = -40; i <= 40; i++)
                    {
                        double a = i / 40.0 * 0.6 * lake.RadiusM / spec.RadiusM;
                        double x = lake.X + a * tx, y = lake.Y + a * ty, z = lake.Z + a * tz, m = Math.Sqrt(x * x + y * y + z * z);
                        x /= m; y /= m; z /= m;
                        if (field.LavaDepthAt(x, y, z) <= 0.5) continue;
                        molten++;
                        SurfaceSample s = field.Sample(x, y, z);
                        Assert.True(Math.Abs(s.Height - lake.SurfaceHeightM) < 1e-6, "lake surface at " + s.Height + ", level " + lake.SurfaceHeightM);
                        Assert.True(s.Glow > 0.15f, "lava glow " + s.Glow);
                    }
                    Assert.True(molten > 40, "only " + molten + " of 81 points across the inner caldera are lava");
                    // Far from the caldera there is no lava.
                    double far = 3 * lake.RadiusM / spec.RadiusM;
                    double fx = lake.X + far * tx, fy = lake.Y + far * ty, fz = lake.Z + far * tz, fm = Math.Sqrt(fx * fx + fy * fy + fz * fz);
                    Assert.Equal(0, field.LavaDepthAt(fx / fm, fy / fm, fz / fm));
                }
            }
            Assert.True(lakes > 0);
        }

        [Fact]
        public void PlacementRules_FollowTheBody()
        {
            var none = SurfaceFeatures.None;
            var volcanoes = new SurfaceFeatures(2, 5000, 0, 0, 0, 0);
            for (double r = 0; r < 1; r += 0.05)
            {
                // Airless: no dunes, no mesas.
                SurfaceLandforms airless = SurfaceGenerator.PickLandforms(LandformKinds.All, true, BodyKind.Rocky, SurfaceStyle.Desert, false, 0, false,
                    400_000, 2500, none, r, r, r, r, r, r);
                Assert.Equal(0, airless.DuneFieldCount);
                Assert.Equal(0, airless.MesaFieldCount);
                Assert.Equal(0, airless.VentFieldCount); // not icy
                Assert.Equal(0, airless.LavaLakeCount);  // no volcanoes
                Assert.True(airless.IsValid(1e6));
                // Thick air: no rays; dunes and mesas on a desert.
                SurfaceLandforms desert = SurfaceGenerator.PickLandforms(LandformKinds.All, true, BodyKind.Rocky, SurfaceStyle.Desert, true, 90, false,
                    400_000, 2500, volcanoes, r, r, r, r, r, r);
                Assert.Equal(0, desert.RayCraterCount);
                Assert.True(desert.DuneFieldCount > 0 && desert.MesaFieldCount > 0);
                Assert.InRange(desert.LavaLakeCount, 1, 2);
                Assert.InRange(desert.DuneHeightM, 20, 150);
                // Ocean worlds: no dunes, no mesas, no rays.
                SurfaceLandforms ocean = SurfaceGenerator.PickLandforms(LandformKinds.All, true, BodyKind.Ocean, SurfaceStyle.Classic, true, 100, true,
                    600_000, 4000, none, r, r, r, r, r, r);
                Assert.Equal(0, ocean.DuneFieldCount + ocean.MesaFieldCount + ocean.RayCraterCount + ocean.VentFieldCount);
                // Icy: vents, dark fans only with air.
                SurfaceLandforms icy = SurfaceGenerator.PickLandforms(LandformKinds.FrostVents, true, BodyKind.IcyMoon, SurfaceStyle.TigerStripes, false, 0,
                    false, 250_000, 2800, none, r, r, r, r, r, r);
                Assert.Equal(1, icy.VentFieldCount);
                Assert.False(icy.VentDarkFans);
                Assert.Equal(LandformKinds.FrostVents, icy.Kinds); // only what was asked for
                Assert.True(SurfaceGenerator.PickLandforms(LandformKinds.FrostVents, true, BodyKind.Ice, SurfaceStyle.Nitrogen, true, 1, false,
                    250_000, 2800, none, r, r, r, r, r, r).VentDarkFans);
                // Nothing asked for, nothing placed.
                Assert.False(SurfaceGenerator.PickLandforms(LandformKinds.None, true, BodyKind.Rocky, SurfaceStyle.Desert, true, 90, false,
                    400_000, 2500, volcanoes, r, r, r, r, r, r).Any);
            }
            // Rift valleys (version 4): a third of the candidate share, so an iron-red world (0.45) keeps a rift only under
            // a roll of 0.1485 (two under half that); an icy body with B3 rift canyons never gets one, even forced.
            Assert.Equal(1, SurfaceGenerator.PickLandforms(LandformKinds.RiftValleys, false, BodyKind.Rocky, SurfaceStyle.IronRed, true, 5, false,
                400_000, 2500, none, 0, 0, 0.07, 0, 0, 0).RiftCount);
            Assert.Equal(2, SurfaceGenerator.PickLandforms(LandformKinds.RiftValleys, false, BodyKind.Rocky, SurfaceStyle.IronRed, true, 5, false,
                400_000, 2500, none, 0, 0, 0.14, 0, 0, 0).RiftCount);
            Assert.Equal(0, SurfaceGenerator.PickLandforms(LandformKinds.RiftValleys, false, BodyKind.Rocky, SurfaceStyle.IronRed, true, 5, false,
                400_000, 2500, none, 0, 0, 0.15, 0, 0, 0).RiftCount);
            var canyons = new SurfaceFeatures(0, 0, 0, 0, 1, 2000);
            Assert.Equal(0, SurfaceGenerator.PickLandforms(LandformKinds.RiftValleys, true, BodyKind.IcyMoon, SurfaceStyle.Classic, false, 0, false,
                250_000, 2800, canyons, 0, 0, 0.01, 0, 0, 0).RiftCount);
            Assert.Equal(1, SurfaceGenerator.PickLandforms(LandformKinds.RiftValleys, false, BodyKind.IcyMoon, SurfaceStyle.Classic, false, 0, false,
                250_000, 2800, none, 0, 0, 0.01, 0, 0, 0).RiftCount);
            Assert.Equal(1, SurfaceGenerator.PickLandforms(LandformKinds.RiftValleys, false, BodyKind.Rocky, SurfaceStyle.Classic, true, 5, false,
                400_000, 2500, canyons, 0, 0, 0.01, 0, 0, 0).RiftCount); // canyons on rocky worlds do not matter
            // Without forcing, the draw decides: high rolls place nothing.
            Assert.False(SurfaceGenerator.PickLandforms(LandformKinds.All, false, BodyKind.Rocky, SurfaceStyle.Desert, true, 90, false,
                400_000, 2500, volcanoes, 0.99, 0.99, 0.99, 0.99, 0.99, 0.99).Any);
        }

        [Fact]
        public void BrokenLandforms_AreCaught()
        {
            var (_, _, spec) = LandformBodies.With(LandformKinds.LavaLakes)[0];
            Assert.True(spec.IsValid(out string why), why);
            Assert.False(With(spec, 2, new SurfaceLandforms(-1, 50, 0, 0, 0, 0, 0, 0, 0, 0, 0, false, 0, 0)).IsValid(out _));
            Assert.False(With(spec, 2, new SurfaceLandforms(1, double.NaN, 0, 0, 0, 0, 0, 0, 0, 0, 0, false, 0, 0)).IsValid(out _));
            Assert.False(With(spec, 2, new SurfaceLandforms(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, false, spec.Features.VolcanoCount + 1, 0.4)).IsValid(out _));
            Assert.False(With(spec, 2, new SurfaceLandforms(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, false, 1, 1.5)).IsValid(out _));
            Assert.False(With(spec, 1, spec.Landforms).IsValid(out _)); // version 1 surfaces have none
            Assert.True(With(spec, 2, SurfaceLandforms.None).IsValid(out why), why);
        }

        /// <summary>
        /// Version 4 surfaces as generated (all their landforms together, e.g. a rift through a mesa field): heights stay
        /// inside the spec's bounds, rarely at them, and stay continuous with no slope steeper than a terrain mesh follows,
        /// on walks through every landform probe.
        /// </summary>
        [Fact]
        public void Version4_Surfaces_WithTheNewKinds_StayInBoundsAndContinuous()
        {
            double worst = 0;
            int checkedBodies = 0;
            foreach (var (b, k) in LandformBodies.All)
            {
                SurfaceSpec spec = SurfaceGenerator.Generate(b, k)!;
                if ((spec.Landforms.Kinds & ~SurfaceGenerator.Version3Landforms) == 0) continue;
                checkedBodies++;
                var field = new TerrainField(spec);
                const double stepM = 20;
                double step = stepM / spec.RadiusM;
                int clamped = 0, n = 0;
                foreach (var (_, px, py, pz) in field.LandformBiomeProbes())
                    for (int dir = 0; dir < 4; dir++)
                    {
                        Tangent(px, py, pz, dir * Math.PI / 4, out double tx, out double ty, out double tz);
                        double prev = double.NaN;
                        for (int i = -1500; i <= 1500; i++)
                        {
                            double a = i * step, x = px + a * tx, y = py + a * ty, z = pz + a * tz;
                            double m = Math.Sqrt(x * x + y * y + z * z);
                            double h = field.Height(x / m, y / m, z / m);
                            Assert.InRange(h, spec.MinHeightM, spec.MaxHeightM);
                            n++;
                            if (h == spec.MinHeightM || h == spec.MaxHeightM) clamped++;
                            if (!double.IsNaN(prev))
                            {
                                double slope = Math.Abs(h - prev) / stepM;
                                worst = Math.Max(worst, slope);
                                Assert.True(slope < 2.5, b.Id + ": jump of " + (h - prev).ToString("F1") + " m over 20 m");
                            }
                            prev = h;
                        }
                    }
                Assert.True(clamped <= n / 200, b.Id + ": " + clamped + " of " + n + " samples clamped");
            }
            _out.WriteLine($"{checkedBodies} bodies; steepest 20 m step {worst:F2}");
            Assert.True(checkedBodies > 3);
        }

        /// <summary>
        /// Stored surfaces keep their version: a version 3 spec with dune seas, rayed craters or a lava lake stays valid, one
        /// with a mesa field, a rift or a vent field does not (version 3 never made them); from version 4 all six are valid.
        /// </summary>
        [Theory]
        [MemberData(nameof(LandformBodies.KindData), MemberType = typeof(LandformBodies))]
        public void IsValid_AcceptsTheNewKindsFromVersion4Only(LandformKinds kind)
        {
            foreach (var (_, _, spec) in LandformBodies.With(kind))
            {
                Assert.Equal(4, spec.Version);
                Assert.True(spec.IsValid(out string why), kind + ": " + why);
                bool v3Kind = (SurfaceGenerator.Version3Landforms & kind) != 0;
                Assert.Equal(v3Kind, With(spec, 3, spec.Landforms).IsValid(out why));
                if (!v3Kind) Assert.Equal("landforms", why);
                Assert.False(With(spec, 2, spec.Landforms).IsValid(out _));
                Assert.True(With(spec, 3, SurfaceLandforms.None).IsValid(out why), why);
            }
        }

        private static void Tangent(double x, double y, double z, double angle, out double tx, out double ty, out double tz)
        {
            // Two tangents from a fixed helper axis, turned by angle.
            double ax = 0.31, ay = 0.83, az = 0.47;
            double k = ax * x + ay * y + az * z;
            double ux = ax - k * x, uy = ay - k * y, uz = az - k * z, ul = Math.Sqrt(ux * ux + uy * uy + uz * uz);
            ux /= ul; uy /= ul; uz /= ul;
            double vx = y * uz - z * uy, vy = z * ux - x * uz, vz = x * uy - y * ux;
            tx = Math.Cos(angle) * ux + Math.Sin(angle) * vx;
            ty = Math.Cos(angle) * uy + Math.Sin(angle) * vy;
            tz = Math.Cos(angle) * uz + Math.Sin(angle) * vz;
        }

        private static SurfaceSpec Without(SurfaceSpec s) => With(s, s.Version, SurfaceLandforms.None);

        private static SurfaceSpec With(SurfaceSpec s, int version, SurfaceLandforms landforms) =>
            new SurfaceSpec(version, s.Kind, s.Seed, s.RadiusM, s.ContinentFrequency, s.ContinentOctaves, s.ContinentGain, s.ContinentAmplitudeM,
                s.MountainFrequency, s.MountainOctaves, s.MountainAmplitudeM, s.MountainThreshold, s.CraterFrequency, s.CraterScales,
                s.CraterPresence, s.CraterDepthScale, s.SeaLevelOffsetM, s.HasOcean, s.PolarCapStart, s.LowColor, s.MidColor, s.HighColor,
                s.AccentColor, s.PolarColor, s.SeabedColor, s.AccentAmount, s.MinHeightM, s.MaxHeightM, s.BandLowM, s.BandHighM,
                s.BiomeMask, version < 2 ? SurfaceStyle.Classic : s.Style, version < 2 ? SurfaceFeatures.None : s.Features, landforms);
    }
}
