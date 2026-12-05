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

        [Fact]
        public void Version2_HasNoLandforms_Version3OnlyTheEnabledKinds()
        {
            int with = 0;
            foreach (var (b, k) in SurfaceBodies.All.Concat(LandformBodies.All))
            {
                Assert.False(SurfaceGenerator.Generate(b, k, version: 2)!.Landforms.Any);
                SurfaceLandforms l = SurfaceGenerator.Generate(b, k)!.Landforms;
                // Owner, 2026-12-05: rayed craters, dune seas and lava lakes; mesas, rifts and vents later.
                Assert.Equal(0, l.MesaFieldCount);
                Assert.Equal(0, l.RiftCount);
                Assert.Equal(0, l.VentFieldCount);
                if (l.Any) with++;
            }
            Assert.True(with > 0, "some bodies get the enabled landforms by default");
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
