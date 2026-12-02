using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Astro;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Map;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Sky;
using ProceduralGalaxies.Core.Systems;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Map
{
    public class MapSystemGeometryTests
    {
        private const ulong Seed = 0x92678FBC1719A9CBUL;
        private const double Ly = Units.LightYear;
        private const double Deg = Math.PI / 180;
        private static readonly GalaxyParameters P = GalaxyParameters.Default;

        /// <summary>A generated system near home with at least two planets and a moon, mapped for KSP.</summary>
        private static readonly Lazy<MaterializeSpec> Generated = new Lazy<MaterializeSpec>(() =>
        {
            var stars = new SectorGenerator(Seed, P);
            var systems = new SystemGenerator(P);
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default);
            var sector = new SectorCoord(420, 0, 0);
            for (int i = 0; i < stars.StarCount(sector); i++)
            {
                MaterializeSpec spec = mapper.Map(systems.Generate(stars.GenerateStar(sector, i)));
                if (spec.Bodies.Count(b => b.Role == KspBodyRole.Planet) >= 2 && spec.Bodies.Any(b => b.Role == KspBodyRole.Moon))
                    return spec;
            }
            throw new InvalidOperationException("No system with planets and moons near home.");
        });

        private static readonly SkyRotation Tilted = SkyFrame.ForSystem(new Vbid(Seed, new SectorCoord(420, 0, 0), 5));

        private static MapSystemInput Orbit(double aM, double e = 0, double incDeg = 0, double lanDeg = 0, double argPeDeg = 0,
            double m0 = 0, double epoch = 0, double period = 1000, int parent = -1, string name = "b") =>
            new MapSystemInput
            {
                Name = name,
                ParentIndex = parent,
                RadiusM = 1e6,
                SemiMajorAxisM = aM,
                Eccentricity = e,
                InclinationDeg = incDeg,
                AscendingNodeDeg = lanDeg,
                ArgPeriapsisDeg = argPeDeg,
                MeanAnomalyAtEpochRad = m0,
                EpochS = epoch,
                PeriodS = period,
            };

        private static MapSystemGeometry One(MapSystemInput body, SkyRotation frame, int segments = 128) =>
            MapSystemGeometry.Build(new[] { body }, null, "Test", 7e8, frame, segments);

        private static void Near((double x, double y, double z) a, Double3 b, double tol)
        {
            Assert.True(Math.Abs(a.x - b.X) <= tol && Math.Abs(a.y - b.Y) <= tol && Math.Abs(a.z - b.Z) <= tol,
                $"({a.x:R}, {a.y:R}, {a.z:R}) != {b} (tol {tol})");
        }

        private static Double3 D((double x, double y, double z) v) => new Double3(v.x, v.y, v.z);

        private static void Rel(double expected, double actual, double rel = 1e-14) =>
            Assert.True(Math.Abs(actual - expected) <= rel * Math.Abs(expected), $"{actual:R} != {expected:R}");

        private static Double3 Galactic(double x, double y, double z, SkyRotation frame) =>
            SkyFrame.SystemToGalactic(new Double3(x, y, z), frame);

        [Fact]
        public void CircularEquatorial_StartsOnPlusX_MovesTowardPlusY_InTheSystemFrame()
        {
            const double a = 1.36e10;
            double aLy = a / Ly;
            foreach (SkyRotation frame in new[] { SkyRotation.Identity, Tilted, SkyFrame.Home })
            {
                MapSystemGeometry g = One(Orbit(a), frame);
                Near(g.RelativePositionLy(0, 0), Galactic(aLy, 0, 0, frame), 1e-15 * aLy);
                Near(g.RelativePositionLy(0, 250), Galactic(0, aLy, 0, frame), 1e-15 * aLy); // a quarter turn, counterclockwise from +z
                Near(g.RelativePositionLy(0, 500), Galactic(-aLy, 0, 0, frame), 1e-15 * aLy);
                Near(g.PositionLy(0, 0), Galactic(aLy, 0, 0, frame), 1e-15 * aLy);
            }
        }

        [Fact]
        public void OrbitPhase_MatchesTheOrbitLineVertexNearestTheBody()
        {
            const int n = 128;
            MapSystemGeometry g = One(Orbit(5e9, e: 0.4, incDeg: 15, lanDeg: 30, argPeDeg: 60, m0: 0.7, epoch: 50, period: 1e6), Tilted, n);
            foreach (double ut in new[] { 0.0, 1.3e5, 4.9e5, 7.77e5 })
            {
                double phase = g.OrbitPhase(0, ut);
                Assert.InRange(phase, 0, 1);
                // The body sits on the line between the vertices around phase × n.
                var p = g.RelativePositionLy(0, ut);
                float[] line = g.Bodies[0].OrbitLine;
                int best = 0;
                double bestD = double.MaxValue;
                for (int k = 0; k < n; k++)
                {
                    double dx = line[3 * k] - p.x, dy = line[3 * k + 1] - p.y, dz = line[3 * k + 2] - p.z;
                    double d = dx * dx + dy * dy + dz * dz;
                    if (d < bestD) { bestD = d; best = k; }
                }
                double steps = Math.Abs(best - phase * n);
                Assert.True(Math.Min(steps, n - steps) <= 1.0, $"vertex {best}, phase × n {phase * n}");
            }
            Assert.True(double.IsNaN(One(Orbit(5e9, e: 1.2), Tilted).OrbitPhase(0, 0)));
        }

        [Fact]
        public void OnePeriodLater_IsTheSamePoint()
        {
            MapSystemGeometry g = One(Orbit(5e9, e: 0.3, incDeg: 20, lanDeg: 40, argPeDeg: 70, m0: 1.1, epoch: 123, period: 9.87e6), Tilted);
            foreach (double ut in new[] { 0.0, 4.4e5, 1e9 })
            {
                var p0 = g.RelativePositionLy(0, ut);
                foreach (int k in new[] { 1, -3, 1000 })
                    Near(g.RelativePositionLy(0, ut + k * 9.87e6), D(p0), 1e-9 * 5e9 / Ly);
            }
        }

        [Fact]
        public void Elements_FollowTheDocumentedConvention()
        {
            const double a = 1e10;
            double aLy = a / Ly;
            SkyRotation id = SkyRotation.Identity;
            // Ω turns the node (and here the periapsis) from +x toward +y.
            Near(One(Orbit(a, lanDeg: 90), id).RelativePositionLy(0, 0), new Double3(0, aLy, 0), 1e-15 * aLy);
            // ω turns the periapsis from the node in the direction of motion.
            Near(One(Orbit(a, argPeDeg: 90), id).RelativePositionLy(0, 0), new Double3(0, aLy, 0), 1e-15 * aLy);
            // Inclination turns the orbit about the node line: with the node on +x, 90° ahead of it climbs toward +z.
            var tilted = One(Orbit(a, incDeg: 30), id);
            Near(tilted.RelativePositionLy(0, 0), new Double3(aLy, 0, 0), 1e-15 * aLy);
            Near(tilted.RelativePositionLy(0, 250), new Double3(0, aLy * Math.Cos(30 * Deg), aLy * Math.Sin(30 * Deg)), 1e-15 * aLy);
            Near(One(Orbit(a, incDeg: 90, argPeDeg: 90), id).RelativePositionLy(0, 0), new Double3(0, 0, aLy), 1e-15 * aLy);
            // A polar orbit with its node on +y passes over +z a quarter turn after the node.
            var polar = One(Orbit(a, incDeg: 90, lanDeg: 90), id);
            Near(polar.RelativePositionLy(0, 250), new Double3(0, 0, aLy), 1e-15 * aLy);
            // Eccentric: periapsis at a(1 − e) at M = 0, apoapsis at a(1 + e) at M = π.
            var ecc = One(Orbit(a, e: 0.5, lanDeg: 30), id);
            Near(ecc.RelativePositionLy(0, 0), new Double3(0.5 * aLy * Math.Cos(30 * Deg), 0.5 * aLy * Math.Sin(30 * Deg), 0), 1e-15 * aLy);
            Near(ecc.RelativePositionLy(0, 500), new Double3(-1.5 * aLy * Math.Cos(30 * Deg), -1.5 * aLy * Math.Sin(30 * Deg), 0), 1e-14 * aLy);
            // The mean anomaly runs from the epoch.
            var late = One(Orbit(a, m0: Math.PI / 2, epoch: 1000), id);
            Near(late.RelativePositionLy(0, 1000), new Double3(0, aLy, 0), 1e-15 * aLy);
            Near(late.RelativePositionLy(0, 750), new Double3(aLy, 0, 0), 1e-15 * aLy);
        }

        [Fact]
        public void Positions_MatchKeplerElements_RotatedIntoGalacticAxes()
        {
            var rng = new Random(5);
            for (int k = 0; k < 200; k++)
            {
                double a = Math.Pow(10, 7 + rng.NextDouble() * 5), e = rng.NextDouble() * 0.95, period = Math.Pow(10, 3 + rng.NextDouble() * 6);
                double inc = rng.NextDouble() * 180, lan = rng.NextDouble() * 360, argPe = rng.NextDouble() * 360;
                double m0 = rng.NextDouble() * 2 * Math.PI - Math.PI, epoch = rng.NextDouble() * 1e6, ut = rng.NextDouble() * 1e8;
                MapSystemGeometry g = One(Orbit(a, e, inc, lan, argPe, m0, epoch, period), Tilted);
                double mu = 4 * Math.PI * Math.PI * a * a * a / (period * period);
                var el = KeplerElements.FromSemiMajorAxis(a, e, inc * Deg, lan * Deg, argPe * Deg, m0, epoch, mu);
                Double3 expected = SkyFrame.SystemToGalactic(el.StateAt(ut).Position, Tilted) / Ly;
                Near(g.RelativePositionLy(0, ut), expected, 1e-8 * a * (1 + e) / Ly);
            }
        }

        [Fact]
        public void OrbitLine_LiesOnTheEllipse_AndCloses()
        {
            const int segments = 96;
            const double a = 7e9, e = 0.4;
            MapSystemGeometry g = One(Orbit(a, e, incDeg: 35, lanDeg: 120, argPeDeg: 250), Tilted, segments);
            MapSystemBody b = g.Bodies[0];
            Assert.Equal(segments, g.Segments);
            Assert.Equal(3 * segments, b.OrbitLine.Length);
            Assert.True(b.IsClosed);
            Rel(a / Ly, b.SemiMajorAxisLy);
            Rel(a * (1 - e) / Ly, b.PeriapsisLy);
            Rel(a * (1 + e) / Ly, b.ApoapsisLy);

            // The orbit normal in galactic axes, from two positions a quarter apart.
            Double3 r0 = D(g.RelativePositionLy(0, 0)), r1 = D(g.RelativePositionLy(0, 250));
            Double3 normal = Double3.Cross(r0, r1).Normalized();
            Double3 Vertex(int v) => new Double3(b.OrbitLine[3 * v], b.OrbitLine[3 * v + 1], b.OrbitLine[3 * v + 2]);
            double maxStep = 0;
            for (int v = 0; v < segments; v++)
            {
                Double3 p = Vertex(v);
                double r = p.Length;
                Assert.InRange(r, b.PeriapsisLy * (1 - 1e-6), b.ApoapsisLy * (1 + 1e-6));
                Assert.True(Math.Abs(Double3.Dot(p, normal)) < 1e-6 * b.ApoapsisLy, "vertex off the orbit plane");
                if (v > 0) maxStep = Math.Max(maxStep, Double3.Distance(p, Vertex(v - 1)));
            }
            // Vertex 0 is periapsis (M0 = 0 puts the body there at UT 0), and the closing segment is like the others.
            Near((Vertex(0).X, Vertex(0).Y, Vertex(0).Z), r0, 1e-6 * b.ApoapsisLy);
            double closing = Double3.Distance(Vertex(segments - 1), Vertex(0));
            Assert.True(closing > 0 && closing <= maxStep * 1.0001, $"closing {closing} vs step {maxStep}");
            // The line runs in the direction of motion.
            Assert.True(Double3.Dot(Double3.Cross(Vertex(0), Vertex(1)), normal) > 0);
        }

        [Fact]
        public void Moon_IsThePlanetPlusItsOwnOffset()
        {
            var inputs = new[]
            {
                Orbit(1.3e10, e: 0.05, incDeg: 3, lanDeg: 10, argPeDeg: 20, period: 9.2e6, name: "planet"),
                Orbit(1.2e7, e: 0.1, incDeg: 15, lanDeg: 80, argPeDeg: 5, period: 1.4e5, parent: 0, name: "moon"),
                Orbit(3e5, period: 2000, parent: 1, name: "submoon"),
            };
            MapSystemGeometry g = MapSystemGeometry.Build(inputs, null, "Test", 7e8, Tilted);
            Assert.Equal(new[] { 1, 2, 3 }, g.Bodies.Select(b => b.Depth));
            Assert.Equal(new[] { -1, 0, 1 }, g.Bodies.Select(b => b.ParentIndex));
            Rel(1.3e10 * 1.05 / Ly, g.ExtentLy);
            foreach (double ut in new[] { 0.0, 3.3e4, 7.7e6 })
            {
                Double3 planet = D(g.PositionLy(0, ut)), moon = D(g.PositionLy(1, ut)), sub = D(g.PositionLy(2, ut));
                Near(g.PositionLy(0, ut), D(g.RelativePositionLy(0, ut)), 0);
                Near(g.PositionLy(1, ut), planet + D(g.RelativePositionLy(1, ut)), 1e-15 * planet.Length);
                Near(g.PositionLy(2, ut), moon + D(g.RelativePositionLy(2, ut)), 1e-15 * planet.Length);
                Assert.Equal(1.2e7 / Ly, Double3.Distance(moon, planet), 1.2e7 * 0.11 / Ly);
                Assert.True(Double3.Distance(sub, moon) < 3.0001e5 / Ly);
            }
        }

        [Fact]
        public void OpenOrBadOrbits_HaveNoLineAndNoPosition()
        {
            foreach (MapSystemInput bad in new[]
                     {
                         Orbit(-1e10, e: 1.5), Orbit(1e10, e: 1), Orbit(0), Orbit(1e10, period: 0), Orbit(1e10, incDeg: double.NaN),
                         Orbit(double.NaN), Orbit(1e10, e: -0.1),
                     })
            {
                var moon = Orbit(1e7, parent: 0);
                MapSystemGeometry g = MapSystemGeometry.Build(new[] { bad, moon }, null, "Test", 7e8, Tilted);
                Assert.False(g.Bodies[0].IsClosed);
                Assert.Empty(g.Bodies[0].OrbitLine);
                Assert.True(double.IsNaN(g.RelativePositionLy(0, 10).x));
                Assert.True(double.IsNaN(g.PositionLy(1, 10).x)); // a child of an unplaceable body cannot be placed either
                Assert.False(double.IsNaN(g.RelativePositionLy(1, 10).x));
                Assert.Equal(0, g.ExtentLy);
            }
        }

        [Fact]
        public void BadInputs_Throw()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => One(Orbit(1e10), Tilted, segments: 2));
            Assert.Throws<ArgumentException>(() => MapSystemGeometry.Build(new[] { Orbit(1e10, parent: 0) }, null, "T", 1, Tilted));
            Assert.Throws<ArgumentException>(() => MapSystemGeometry.Build(new[] { Orbit(1e10, parent: 1) }, null, "T", 1, Tilted));
            Assert.Throws<ArgumentException>(() => MapSystemGeometry.Build(new[] { Orbit(1e10, parent: -2) }, null, "T", 1, Tilted));
            Assert.Throws<ArgumentException>(() =>
                MapSystemGeometry.Build(new[] { Orbit(1e10, parent: 1), Orbit(1e10, parent: 0) }, null, "T", 1, Tilted));
            var g = One(Orbit(1e10), Tilted);
            Assert.Throws<ArgumentOutOfRangeException>(() => g.RelativePositionLy(1, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => g.PositionLy(-1, 0));
        }

        [Fact]
        public void GeneratedSystem_KeepsEveryOrbitingBody_InSpecOrder_WithTheirParents()
        {
            MaterializeSpec spec = Generated.Value;
            KspBodySpec star = spec.Bodies[0];
            SkyRotation frame = SkyFrame.ForSystem(star.Id);
            MapSystemGeometry g = MapSystemGeometry.Build(spec, frame);

            Assert.Equal(star.Id, g.StarId);
            Assert.Equal(star.DisplayName, g.StarName);
            Assert.Equal(star.RadiusM / Ly, g.StarRadiusLy);
            Assert.Equal(frame, g.SystemFrame);
            List<KspBodySpec> expected = spec.Bodies.Skip(1).Where(b => b.Orbit != null).ToList();
            Assert.Equal(expected.Count, g.Bodies.Count);
            for (int i = 0; i < expected.Count; i++)
            {
                MapSystemBody b = g.Bodies[i];
                KspBodySpec s = expected[i];
                Assert.Same(s, b.Spec);
                Assert.Equal(s.Id, b.Id);
                Assert.Equal(s.DisplayName, b.DisplayName);
                Assert.Equal(s.IsStar, b.IsStar);
                Assert.Equal(s.RadiusM / Ly, b.RadiusLy);
                Assert.Equal(s.Orbit!.SemiMajorAxisM / Ly, b.SemiMajorAxisLy);
                Assert.Equal(s.Orbit.PeriodS, b.PeriodS);
                Assert.True(b.IsClosed);
                Assert.Equal(3 * 128, b.OrbitLine.Length);
                if (b.ParentIndex < 0)
                {
                    Assert.Equal(star.Id, s.Parent);
                    Assert.Equal(1, b.Depth);
                }
                else
                {
                    Assert.True(b.ParentIndex < i);
                    Assert.Equal(g.Bodies[b.ParentIndex].Id, s.Parent);
                    Assert.Equal(g.Bodies[b.ParentIndex].Depth + 1, b.Depth);
                }
                Assert.Equal(s.Role == KspBodyRole.Moon ? 2 : 1, b.Depth);
            }
            Assert.Equal(g.Bodies.Where(b => b.ParentIndex < 0).Max(b => b.ApoapsisLy), g.ExtentLy);

            // Moons ride their planets.
            int moon = g.Bodies.ToList().FindIndex(b => b.Depth == 2);
            int planet = g.Bodies[moon].ParentIndex;
            foreach (double ut in new[] { 0.0, 1e5, 3e7 })
                Near(g.PositionLy(moon, ut), D(g.PositionLy(planet, ut)) + D(g.RelativePositionLy(moon, ut)), 1e-15 * g.ExtentLy);
        }

        [Fact]
        public void GeneratedSystem_SameAsThePlainInputs_FromTheSameValues()
        {
            MaterializeSpec spec = Generated.Value;
            SkyRotation frame = SkyFrame.ForSystem(spec.Bodies[0].Id);
            MapSystemGeometry fromSpec = MapSystemGeometry.Build(spec, frame, 64);
            var inputs = fromSpec.Bodies.Select(b => MapSystemInput.FromSpec(b.Spec!, b.ParentIndex)).ToList();
            foreach (MapSystemInput i in inputs)
            {
                i.Id = null;
                i.Spec = null;
            }
            MapSystemGeometry plain = MapSystemGeometry.Build(inputs, null, "Home", spec.Bodies[0].RadiusM, frame, 64);
            Assert.Null(plain.StarId);
            Assert.Equal(fromSpec.Bodies.Count, plain.Bodies.Count);
            for (int i = 0; i < plain.Bodies.Count; i++)
            {
                Assert.Null(plain.Bodies[i].Id);
                Assert.Null(plain.Bodies[i].Spec);
                Assert.Equal(fromSpec.Bodies[i].OrbitLine, plain.Bodies[i].OrbitLine);
                Assert.Equal(fromSpec.PositionLy(i, 4.5e6), plain.PositionLy(i, 4.5e6));
            }
        }

        [Fact]
        public void SpecOverload_LeavesOutTheProxyStar_BodiesWithoutOrbits_AndOrphans()
        {
            MaterializeSpec real = Generated.Value;
            KspBodySpec star = real.Bodies[0];
            KspBodySpec planet = real.Bodies.First(b => b.Role == KspBodyRole.Planet);
            var stray = new Vbid(Seed, new SectorCoord(1, 2, 3), 4);
            KspBodySpec Body(Vbid id, Vbid? parent, KspOrbitSpec? orbit) => new KspBodySpec(id, parent, KspBodyRole.Moon, "x" + id,
                null, true, 1e5, 1e9, 1e4, false, 0, orbit, 1e7, 1e7, null, new double[8], 0, 0, 0, null);
            var orbit = new KspOrbitSpec(1e8, 0.1, 5, 6, 7, 0.5, 3600);
            var bodies = new List<KspBodySpec>
            {
                star,
                Body(star.Id.Child(7), null, orbit),             // no parent: left out
                planet,
                Body(planet.Id.Child(0), planet.Id, orbit),      // kept, a moon of the planet
                Body(star.Id.Child(8), star.Id, null),           // no orbit: left out
                Body(star.Id.Child(8).Child(0), star.Id.Child(8), orbit), // its parent was left out: left out too
                Body(stray.Child(0), stray, orbit),              // parent elsewhere: left out
            };
            var spec = new MaterializeSpec(real.Source, real.Profile, bodies, Array.Empty<MaterializeIssue>(), false);
            MapSystemGeometry g = MapSystemGeometry.Build(spec, Tilted);
            Assert.Equal(new[] { planet.Id, planet.Id.Child(0) }, g.Bodies.Select(b => b.Id));
            Assert.Equal(new[] { -1, 0 }, g.Bodies.Select(b => b.ParentIndex));
        }
    }
}
