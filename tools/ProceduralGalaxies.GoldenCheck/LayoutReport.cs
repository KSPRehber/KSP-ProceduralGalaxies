using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using ProceduralGalaxies.Core.Flight;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Sky;

namespace ProceduralGalaxies.GoldenCheck
{
    /// <summary>
    /// The real-scale layout report (docs/flying-plan.md step 1): for one galaxy and three anchors (home, a star about
    /// 1,000 ly out towards the centre, the galactic centre), where Kerbol, L, G, the central black hole's place and the
    /// star farthest from home sit about KSP's root, with the double step at each distance; nearest-neighbour distances
    /// around each anchor; and how many pairs would fail the SOI check (FD20). Analysis only: reads generation, never changes it.
    /// Usage: <c>--layout [seed hex|-] [neighbour radius ly]</c>.
    /// </summary>
    public static class LayoutReport
    {
        private const ulong DefaultSeed = 0x92678FBC1719A9CBUL;
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static int Run(string[] args)
        {
            ulong seed = args.Length > 1 && args[1] != "-" ? ulong.Parse(args[1], NumberStyles.HexNumber, Inv) : DefaultSeed;
            double nnRadius = args.Length > 2 ? double.Parse(args[2], Inv) : 20;
            var p = new GalaxyParameters();
            var gen = new SectorGenerator(seed, p);
            var sb = new StringBuilder();
            var clock = Stopwatch.StartNew();

            GalaxyPosition home = HomeSystem.Position(p);
            Vbid homeId = HomeSystem.Id(seed);
            var centre = new GalaxyPosition(new SectorCoord(0, 0, 0), 0, 0, 0);
            StarRecord l = gen.GenerateStar(new SectorCoord(420, 0, -2), 300);
            StarRecord g = gen.GenerateStar(new SectorCoord(420, 0, 0), 2);

            var (hx, hy, hz) = home.Galactocentric(p);
            sb.AppendLine("# Real-scale layout report (docs/flying-plan.md step 1)");
            sb.AppendLine("seed " + seed.ToString("X16", Inv) + "; home (Kerbol) at galactocentric (" + F(hx) + ", " + F(hy) + ", " + F(hz) +
                          ") ly; anchor ring " + E(FlightConstants.RingRadiusM) + " m; layout frame: home's sky frame (FD10)");
            sb.AppendLine();

            var farClock = Stopwatch.StartNew();
            (StarRecord far, double farLy, long sectorsChecked, long sectorsGenerated) = Farthest(gen, home);
            farClock.Stop();
            sb.AppendLine("Farthest star from home: " + far.CatalogName + " (" + far.Id + "), " + F(farLy) + " ly; branch-and-bound over " +
                          sectorsChecked.ToString("N0", Inv) + " sectors, " + sectorsGenerated.ToString("N0", Inv) + " generated, " +
                          F(farClock.Elapsed.TotalSeconds) + " s");

            // Anchor 2: the star nearest a point 1,000 ly from home towards the galactic centre.
            double len = Math.Sqrt(hx * hx + hy * hy + hz * hz);
            GalaxyPosition towards = home.Offset(-hx / len * 1000, -hy / len * 1000, -hz / len * 1000, p);
            FoundStar out1000 = StarQuery.Nearest(gen, towards, 200) ?? throw new InvalidOperationException("No star near 1,000 ly out.");
            sb.AppendLine("Star 1,000 ly out: " + out1000.Star.CatalogName + " (" + out1000.Star.Id + "), " +
                          F(home.DistanceLy(out1000.Position, p)) + " ly from home");
            sb.AppendLine();

            var anchors = new (string name, LayoutAnchor anchor)[]
            {
                ("home", LayoutAnchor.OnStar(homeId, home)),
                ("1,000 ly out", LayoutAnchor.OnStar(out1000.Star.Id, out1000.Position)),
                ("galactic centre", LayoutAnchor.AtPoint(centre)),
            };
            var targets = new (string name, GalaxyPosition pos)[]
            {
                ("Kerbol", home),
                ("L " + l.CatalogName, GalaxyPosition.Of(l)),
                ("G " + g.CatalogName, GalaxyPosition.Of(g)),
                ("central black hole (galactic centre)", centre),
                ("farthest star " + far.CatalogName, GalaxyPosition.Of(far)),
            };

            foreach (var (name, anchor) in anchors)
            {
                var layout = new GalaxyLayout(p, anchor);
                sb.AppendLine("## Anchor: " + name + " (" + anchor + ")");
                sb.AppendLine("| Object | From the anchor (ly) | From the root (m) | Double step there (m) |");
                sb.AppendLine("|---|---|---|---|");
                foreach (var (tName, tPos) in targets)
                {
                    double d = layout.PositionM(tPos).Length;
                    sb.AppendLine("| " + tName + " | " + F(anchor.Position.DistanceLy(tPos, p)) + " | " + E(d) + " | " + E(Ulp(d)) + " |");
                }
                sb.AppendLine();
                Neighbours(sb, gen, p, layout, anchor.Position, nnRadius, includeHome: name == "home", blackHole: name == "galactic centre" ? centre : (GalaxyPosition?)null);
                sb.AppendLine();
            }

            clock.Stop();
            sb.AppendLine("Total " + F(clock.Elapsed.TotalSeconds) + " s");
            Console.Write(sb.ToString());
            return 0;
        }

        private static void Neighbours(StringBuilder sb, SectorGenerator gen, GalaxyParameters p, GalaxyLayout layout, GalaxyPosition at,
            double radiusLy, bool includeHome, GalaxyPosition? blackHole)
        {
            // Stars within the radius (the sample) and within radius + 5 ly (their possible neighbours).
            List<FoundStar> wide = StarQuery.Within(gen, at, radiusLy + 5);
            var placed = new List<LayoutStar>(wide.Count + 2);
            foreach (FoundStar f in wide) placed.Add(new LayoutStar(f.Star.Id, f.Position, layout.PositionM(f.Position), FlightConstants.StarSoiM));
            GalaxyPosition home = HomeSystem.Position(p);
            if (includeHome) placed.Add(new LayoutStar(HomeSystem.Id(gen.Seed), home, layout.PositionM(home), FlightConstants.KerbolSoiM));
            if (blackHole.HasValue)
                placed.Add(new LayoutStar(new Vbid(gen.Seed, new SectorCoord(0, 0, 0), int.MaxValue - 1), blackHole.Value, layout.PositionM(blackHole.Value),
                    FlightConstants.CentralBlackHoleSoiM));

            var sample = new List<int>();
            for (int i = 0; i < placed.Count; i++)
                if (at.DistanceLy(placed[i].Galactic, p) <= radiusLy) sample.Add(i);

            // Nearest neighbour of each sampled star among all placed ones (a uniform grid keeps it near linear).
            double cell = 2 * FlightConstants.MetresPerLy;
            var grid = new Dictionary<(long, long, long), List<int>>();
            for (int i = 0; i < placed.Count; i++)
            {
                var key = Cell(placed[i].PositionM, cell);
                if (!grid.TryGetValue(key, out List<int>? list)) grid[key] = list = new List<int>();
                list.Add(i);
            }
            var nn = new List<double>(sample.Count);
            int conflicts = 0, blackHoleConflicts = 0;
            double? bhNearest = null;
            foreach (int i in sample)
            {
                double best = double.PositiveInfinity;
                var (cx, cy, cz) = Cell(placed[i].PositionM, cell);
                // A cube of half-width `ring` cells holds every point within ring × cell of the star: stop once the best is inside that.
                for (int ring = 1; ring <= 6; ring++)
                {
                    if (best <= (ring - 1) * cell) break;
                    best = double.PositiveInfinity;
                    for (long x = cx - ring; x <= cx + ring; x++)
                    for (long y = cy - ring; y <= cy + ring; y++)
                    for (long z = cz - ring; z <= cz + ring; z++)
                    {
                        if (!grid.TryGetValue((x, y, z), out List<int>? list)) continue;
                        foreach (int j in list)
                        {
                            if (j == i) continue;
                            double d = Double3.Distance(placed[i].PositionM, placed[j].PositionM);
                            if (d < best) best = d;
                        }
                    }
                }
                if (double.IsInfinity(best)) continue;
                nn.Add(best);
                if (placed[i].SphereOfInfluenceM > FlightConstants.StarSoiM) bhNearest = best;
            }
            // FD20 over every pair within the sample (each pair once).
            var sampled = sample.Select(i => placed[i]).ToList();
            var sgrid = new Dictionary<(long, long, long), List<int>>();
            double scell = 2 * FlightConstants.CentralBlackHoleSoiM;
            for (int i = 0; i < sampled.Count; i++)
            {
                var key = Cell(sampled[i].PositionM, scell);
                if (!sgrid.TryGetValue(key, out List<int>? list)) sgrid[key] = list = new List<int>();
                list.Add(i);
            }
            for (int i = 0; i < sampled.Count; i++)
            {
                var (cx, cy, cz) = Cell(sampled[i].PositionM, scell);
                for (long x = cx - 1; x <= cx + 1; x++)
                for (long y = cy - 1; y <= cy + 1; y++)
                for (long z = cz - 1; z <= cz + 1; z++)
                {
                    if (!sgrid.TryGetValue((x, y, z), out List<int>? list)) continue;
                    foreach (int j in list)
                    {
                        if (j <= i) continue;
                        double d = Double3.Distance(sampled[i].PositionM, sampled[j].PositionM);
                        double limit = sampled[i].SphereOfInfluenceM + sampled[j].SphereOfInfluenceM;
                        if (d < limit)
                        {
                            conflicts++;
                            if (sampled[i].SphereOfInfluenceM > FlightConstants.StarSoiM || sampled[j].SphereOfInfluenceM > FlightConstants.StarSoiM) blackHoleConflicts++;
                        }
                    }
                }
            }

            nn.Sort();
            sb.AppendLine("Neighbours within " + F(radiusLy) + " ly of the anchor: " + sample.Count.ToString("N0", Inv) + " stars" +
                          (includeHome ? " (Kerbol included)" : "") + (blackHole.HasValue ? " (the central black hole's place included, SOI " + E(FlightConstants.CentralBlackHoleSoiM) + " m)" : ""));
            if (nn.Count > 0)
            {
                sb.AppendLine("- nearest-neighbour distance: min " + Ly(nn[0]) + ", 5th percentile " + Ly(Pct(nn, 0.05)) + ", median " + Ly(Pct(nn, 0.5)) +
                              ", mean " + Ly(nn.Average()) + ", max " + Ly(nn[nn.Count - 1]));
            }
            sb.AppendLine("- FD20 failures (SOIs would meet): " + conflicts + (blackHole.HasValue ? " (" + blackHoleConflicts + " with the central black hole)" : "") +
                          (nn.Count > 0 ? "; the closest pair, " + Ly(nn[0]) + ", is " + F(nn[0] / (2 * FlightConstants.StarSoiM)) + " times two star SOIs (" + E(2 * FlightConstants.StarSoiM) + " m)" : "") +
                          (bhNearest.HasValue ? "; the central black hole's nearest star is " + Ly(bhNearest.Value) + ", " + F(bhNearest.Value / (FlightConstants.CentralBlackHoleSoiM + FlightConstants.StarSoiM)) + " times its limit (" + E(FlightConstants.CentralBlackHoleSoiM + FlightConstants.StarSoiM) + " m)" : ""));
        }

        /// <summary>
        /// The star farthest from <paramref name="from"/>, exactly: every sector column of the disc is bounded first by its
        /// farthest corner with the disc's full height; only columns and then sectors that could beat the best so far are
        /// counted, and only sectors with stars are generated.
        /// </summary>
        private static (StarRecord star, double ly, long checkedSectors, long generated) Farthest(SectorGenerator gen, GalaxyPosition from)
        {
            GalaxyParameters p = gen.Parameters;
            var (hx, hy, _) = from.Galactocentric(p);
            double planar = Math.Sqrt(hx * hx + hy * hy);
            // Start from the far rim, opposite home.
            var rim = new GalaxyPosition(new SectorCoord(0, 0, 0), -hx / planar * (p.MaxRadiusLy - 100), -hy / planar * (p.MaxRadiusLy - 100), 0);
            rim = rim.Offset(0, 0, 0, p);
            StarRecord? best = null;
            double bestLy = 0;
            foreach (FoundStar f in StarQuery.Within(gen, rim, 300))
            {
                double d = from.DistanceLy(f.Position, p);
                if (d > bestLy) { bestLy = d; best = f.Star; }
            }
            long limit = p.MaxRadiusLy / p.SectorSizeLy + 2;
            long zLimit = (16L * p.DiscScaleHeightLy) / p.SectorSizeLy + 2;
            double s = p.SectorSizeLy;
            long checkedSectors = 0, generated = 0;
            for (long x = -limit; x <= limit; x++)
            for (long y = -limit; y <= limit; y++)
            {
                // Column bound: the farthest planar corner and the disc's full height.
                var top = new SectorCoord(x, y, zLimit);
                var bottom = new SectorCoord(x, y, -zLimit - 1);
                double colBound = Math.Max(StarQuery.FarthestPointDistanceSq(from, top, p), StarQuery.FarthestPointDistanceSq(from, bottom, p));
                if (colBound <= bestLy * bestLy) continue;
                for (long z = -zLimit - 1; z <= zLimit; z++)
                {
                    var sector = new SectorCoord(x, y, z);
                    if (StarQuery.FarthestPointDistanceSq(from, sector, p) <= bestLy * bestLy) continue;
                    checkedSectors++;
                    if (gen.StarCount(sector) == 0) continue;
                    generated++;
                    foreach (StarRecord st in gen.Generate(sector))
                    {
                        double d = from.DistanceLy(GalaxyPosition.Of(st), p);
                        if (d > bestLy) { bestLy = d; best = st; }
                    }
                }
            }
            return (best ?? throw new InvalidOperationException("No star found."), bestLy, checkedSectors, generated);
        }

        private static (long, long, long) Cell(Double3 v, double size) =>
            ((long)Math.Floor(v.X / size), (long)Math.Floor(v.Y / size), (long)Math.Floor(v.Z / size));

        private static double Pct(List<double> sorted, double q) => sorted[Math.Min(sorted.Count - 1, (int)Math.Floor(q * (sorted.Count - 1) + 0.5))];

        private static double Ulp(double x)
        {
            double a = Math.Abs(x);
            long bits = BitConverter.DoubleToInt64Bits(a);
            return BitConverter.Int64BitsToDouble(bits + 1) - a;
        }

        private static string Ly(double m) => F(m / FlightConstants.MetresPerLy) + " ly (" + E(m) + " m)";
        private static string F(double v) => v.ToString("0.###", Inv);
        private static string E(double v) => v.ToString("0.###e+0", Inv);
    }
}
