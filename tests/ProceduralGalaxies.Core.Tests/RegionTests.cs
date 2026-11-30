using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;
using Xunit;

namespace ProceduralGalaxies.Core.Tests
{
    public class RegionTests
    {
        private static readonly RegionMap Map = new RegionMap(0xC0FFEE, GalaxyParameters.Default);

        [Fact]
        public void Trig_MatchesSystemMath()
        {
            for (double x = -50; x <= 50; x += 0.0137)
            {
                Assert.True(Math.Abs(DetMath.Sin(x) - Math.Sin(x)) < 2e-15, "sin " + x);
                Assert.True(Math.Abs(DetMath.Cos(x) - Math.Cos(x)) < 2e-15, "cos " + x);
            }
            for (double y = -3; y <= 3; y += 0.071)
                for (double x = -3; x <= 3; x += 0.093)
                    Assert.True(Math.Abs(DetMath.Atan2(y, x) - Math.Atan2(y, x)) < 2e-15, "atan2 " + y + "," + x);
            Assert.Equal(Math.PI / 2, DetMath.Atan2(1, 0), 15);
            Assert.Equal(Math.PI, DetMath.Atan2(0, -1), 15);
        }

        [Fact]
        public void Regions_CoverCoreArmsRiftsHaloAndRim()
        {
            Assert.Equal(RegionKind.Core, Map.Classify(new SectorCoord(0, 0, 0)).Kind);
            Assert.Equal(RegionKind.Halo, Map.Classify(new SectorCoord(300, 0, 60)).Kind);
            Assert.Equal(RegionKind.OuterRim, Map.Classify(new SectorCoord(870, 0, 0)).Kind);
            Assert.Equal(RegionKind.Void, Map.Classify(new SectorCoord(2000, 0, 0)).Kind);

            var kinds = new HashSet<RegionKind>();
            var arms = new HashSet<int>();
            for (int i = 0; i < 360; i++)
            {
                double a = i * Math.PI / 180;
                var r = Map.Classify(25000 * Math.Cos(a), 25000 * Math.Sin(a), 0);
                kinds.Add(r.Kind);
                if (r.Kind == RegionKind.Arm) arms.Add(r.ArmIndex);
            }
            Assert.Contains(RegionKind.Arm, kinds);
            Assert.Contains(RegionKind.Rift, kinds);
            Assert.Equal(GalaxyParameters.Default.ArmCount, arms.Count); // every arm crosses the 25 000 ly ring
        }

        [Fact]
        public void ArmNames_AreDistinctAndSeeded()
        {
            var names = Enumerable.Range(0, GalaxyParameters.Default.ArmCount).Select(Map.ArmName).ToList();
            Assert.Equal(names.Count, names.Distinct().Count());
            var other = new RegionMap(0xBEEF, GalaxyParameters.Default);
            Assert.NotEqual(names, Enumerable.Range(0, 4).Select(other.ArmName).ToList());
            Assert.Equal(names, Enumerable.Range(0, 4).Select(new RegionMap(0xC0FFEE, GalaxyParameters.Default).ArmName).ToList());
        }

        [Fact]
        public void RegionLabels_ReadNaturally()
        {
            var arm = Enumerable.Range(0, 360).Select(i => Map.Classify(30000 * Math.Cos(i * Math.PI / 180), 30000 * Math.Sin(i * Math.PI / 180), 0))
                .First(r => r.Kind == RegionKind.Arm);
            Assert.EndsWith(" Arm, middle reach", arm.FullName);
            Assert.Matches(@"^Arm (I|II|III|IV), middle$", arm.Designation);
        }

        [Fact]
        public void Arms_RaiseDensityInArmsAndLowerItBetween()
        {
            var gen = new SectorGenerator(0xC0FFEE, GalaxyParameters.Default);
            var flat = new SectorGenerator(0xC0FFEE, new GalaxyParameters(armCount: 0));
            double inArm = 0, inRift = 0, flatSum = 0;
            int nArm = 0, nRift = 0, n = 0;
            for (int i = 0; i < 720; i++)
            {
                double a = i * Math.PI / 360;
                var s = new SectorCoord((long)Math.Floor(25000 * Math.Cos(a) / 64), (long)Math.Floor(25000 * Math.Sin(a) / 64), 0);
                double c = gen.ExpectedStarCountQ16(s), f = flat.ExpectedStarCountQ16(s);
                flatSum += f;
                n++;
                if (Map.Classify(s).Kind == RegionKind.Arm) { inArm += c / f; nArm++; } else { inRift += c / f; nRift++; }
            }
            Assert.True(inArm / nArm > 1.2, "arm contrast " + inArm / nArm);
            Assert.True(inRift / nRift < 0.9, "rift contrast " + inRift / nRift);
        }

        [Fact]
        public void PrintDensityMap()
        {
            // Not an assertion: a coarse ASCII picture of the galaxy for eyeballing (dotnet test --logger "console;verbosity=detailed").
            var gen = new SectorGenerator(0xC0FFEE, GalaxyParameters.Default);
            const string shades = " .:-=+*#%@";
            var lines = new List<string>();
            for (int y = 30; y >= -30; y -= 2)
            {
                var row = new char[61];
                for (int x = -30; x <= 30; x++)
                {
                    var s = new SectorCoord(x * 15, y * 15, 0);
                    double c = gen.ExpectedStarCountQ16(s) / 65536.0;
                    int idx = c <= 0 ? 0 : Math.Min(9, (int)(Math.Log10(c) * 2.2));
                    row[x + 30] = shades[Math.Max(0, idx)];
                }
                lines.Add(new string(row));
            }
            Assert.Equal(31, lines.Count);
            System.IO.File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pg-galaxy-map.txt"), string.Join("\n", lines));
        }
    }
}
