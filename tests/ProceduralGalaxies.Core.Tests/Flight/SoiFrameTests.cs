using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Flight;
using ProceduralGalaxies.Core.Orbits;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Flight
{
    /// <summary>
    /// R22 (MG12): the sphere-of-influence test from relative positions. Stock's test (world positions, from the root down)
    /// is emulated here with the root's world position where KSP has it, so the tests show both its failure far from the
    /// root and that the frame-local answer is stock's own where positions are fine.
    /// </summary>
    public class SoiFrameTests
    {
        private sealed class Body
        {
            public Body(string name, Body? parent, Double3 offsetM, double soiM)
            {
                Name = name;
                Parent = parent;
                OffsetM = offsetM;
                SoiM = soiM;
                parent?.Children.Add(this);
            }

            public string Name { get; }
            public Body? Parent { get; }
            public List<Body> Children { get; } = new List<Body>();
            public Double3 OffsetM { get; set; }
            public double SoiM { get; }
            public override string ToString() => Name;
        }

        private readonly struct Tree : ISoiTree<Body>
        {
            public Body? Parent(Body body) => body.Parent;
            public int ChildCount(Body body) => body.Children.Count;
            public Body? Child(Body body, int index) => body.Children[index];
            public Double3 OffsetFromParentM(Body body) => body.OffsetM;
            public double SphereOfInfluenceM(Body body) => body.SoiM;
        }

        /// <summary>A stock-like tree: the root, Kerbol and another star, Kerbin with the Mun and Minmus, Eve with Gilly.</summary>
        private sealed class System1
        {
            public readonly Body Root, Kerbol, Other, Kerbin, Mun, Minmus, Eve, Gilly;

            public System1(double kerbolFromRootM)
            {
                Double3 dir = new Double3(0.25, -0.35, -0.9).Normalized();
                Root = new Body("root", null, Double3.Zero, double.PositiveInfinity);
                Kerbol = new Body("Kerbol", Root, dir * kerbolFromRootM, 4e12);
                Other = new Body("Other", Root, dir * kerbolFromRootM + new Double3(3.1e16, -1.2e16, 4e15), 4e12);
                Kerbin = new Body("Kerbin", Kerbol, new Double3(1.2e10, -6.5e9, 1.1e7), 84_159_286);
                Mun = new Body("Mun", Kerbin, new Double3(-7.1e6, 9.67e6, 0), 2_429_559);
                Minmus = new Body("Minmus", Kerbin, new Double3(3.3e7, 3.3e7, 2.0e6), 2_247_428);
                Eve = new Body("Eve", Kerbol, new Double3(-9.0e9, -3.9e9, 2.2e8), 85_109_365);
                Gilly = new Body("Gilly", Eve, new Double3(2.1e7, -2.3e7, 1.0e6), 126_123);
            }

            public IEnumerable<Body> All() => new[] { Root, Kerbol, Other, Kerbin, Mun, Minmus, Eve, Gilly };
        }

        private static Body? FrameLocal(System1 s, Body reference, Double3 p) => SoiFrame.MainBody<Body, Tree>(default, s.Root, reference, p);

        /// <summary>
        /// Stock's test as KSP runs it: world positions summed down from the root's (the floating origin near the anchor,
        /// so the root sits <paramref name="rootWorld"/> away), the ship at its body's world position plus its offset, then
        /// from the root down into the first child whose sphere holds it.
        /// </summary>
        private static Body WorldStock(System1 s, Body reference, Double3 p, Double3 rootWorld)
        {
            var world = new Dictionary<Body, Double3> { [s.Root] = rootWorld };
            foreach (Body b in s.All())
                if (b.Parent != null) world[b] = world[b.Parent] + b.OffsetM;
            Double3 refPos = world[reference] + p;
            Body body = s.Root;
            while (true)
            {
                Body? next = null;
                foreach (Body c in body.Children)
                {
                    Double3 d = refPos - world[c];
                    if (d.LengthSquared < c.SoiM * c.SoiM) { next = c; break; }
                }
                if (next == null) return body;
                body = next;
            }
        }

        /// <summary>A small deterministic generator (tests only).</summary>
        private sealed class Lcg
        {
            private ulong _s;
            public Lcg(ulong seed) => _s = seed;
            public double Next()
            {
                _s = _s * 6364136223846793005UL + 1442695040888963407UL;
                return (_s >> 11) * (1.0 / 9007199254740992.0);
            }
            public Double3 Unit()
            {
                double z = 2 * Next() - 1, a = 2 * Math.PI * Next(), r = Math.Sqrt(1 - z * z);
                return new Double3(r * Math.Cos(a), r * Math.Sin(a), z);
            }
        }

        private static readonly double[] FarDistances = { 1e20, 3e20, 1e21, 1.5e21, 2.4e22, 1e24 };

        [Fact]
        public void AtHome_TheFrameLocalTest_IsStocksOwn()
        {
            // The root's rule puts the player's star 1e13 m from the root, the anchor place at the world origin.
            var s = new System1(1e13);
            Double3 rootWorld = -GalaxyLayout.AnchorPositionM;
            var rng = new Lcg(7);
            int n = 0;
            foreach (Body reference in new[] { s.Gilly, s.Eve, s.Mun, s.Minmus, s.Kerbin, s.Kerbol, s.Root })
            {
                double scale = reference == s.Root ? 1e13 : reference.SoiM;
                for (int i = 0; i < 400; i++)
                {
                    Double3 p = rng.Unit() * (scale * (0.05 + 1.2 * rng.Next()));
                    Body? local = FrameLocal(s, reference, p);
                    Body world = WorldStock(s, reference, p, rootWorld);
                    Assert.Same(world, local);
                    n++;
                }
            }
            Assert.Equal(2800, n);
        }

        [Fact]
        public void FarFromTheRoot_OrbitersNearASpheresEdge_KeepTheirBody_AsStocksTestDoesNot()
        {
            // R22 as measured: Gilly orbiters 6 km and 26 km inside the sphere's edge, and Eve orbiters 50 km outside it, the
            // root 1e20 m to 1e24 m away.
            var rng = new Lcg(11);
            foreach (double d in FarDistances)
            {
                var s = new System1(d);
                int worldWrong = 0;
                foreach (double inside in new[] { 6000.0, 26_000.0, 1.0 })
                    for (int i = 0; i < 200; i++)
                    {
                        Double3 p = rng.Unit() * (s.Gilly.SoiM - inside);
                        Assert.Same(s.Gilly, FrameLocal(s, s.Gilly, p));
                        if (WorldStock(s, s.Gilly, p, -GalaxyLayout.AnchorPositionM) != s.Gilly) worldWrong++;
                    }
                for (int i = 0; i < 200; i++)
                {
                    Double3 p = s.Gilly.OffsetM + rng.Unit() * (s.Gilly.SoiM + 50_000);
                    Assert.Same(s.Eve, FrameLocal(s, s.Eve, p));
                    if (WorldStock(s, s.Eve, p, -GalaxyLayout.AnchorPositionM) != s.Eve) worldWrong++;
                }
                // Stock's world test, for comparison: from 3e20 m it misjudges some of these (Gilly's edge orbiters seen
                // outside, or, once the step passes Gilly's size, Eve orbiters near Gilly rounded into it).
                if (d >= 3e20) Assert.True(worldWrong > 0, "stock judged every orbiter right at " + d);
            }
        }

        [Fact]
        public void FarFromTheRoot_TheAnswerIsTheSameAsAtHome_AtAMetreFromEveryEdge()
        {
            var home = new System1(1e13);
            var rng = new Lcg(23);
            var cases = new List<(Body reference, Body sphere, Double3 p)>();
            // Points a metre inside and a metre outside every moon's and planet's sphere, from the body itself and from its
            // parent (a ship about to leave, or about to enter).
            foreach (var pair in new[] { (home.Gilly, home.Eve), (home.Mun, home.Kerbin), (home.Minmus, home.Kerbin), (home.Eve, home.Kerbol), (home.Kerbin, home.Kerbol) })
            {
                Body moon = pair.Item1, parent = pair.Item2;
                for (int i = 0; i < 50; i++)
                {
                    Double3 u = rng.Unit();
                    foreach (double r in new[] { moon.SoiM - 1, moon.SoiM + 1 })
                    {
                        cases.Add((moon, moon, u * r));
                        cases.Add((parent, moon, moon.OffsetM + u * r));
                    }
                }
            }
            foreach (double d in FarDistances)
            {
                var far = new System1(d);
                foreach (var c in cases)
                {
                    Body want = WorldStock(home, c.reference, c.p, -GalaxyLayout.AnchorPositionM);
                    Body farRef = Same(far, home, c.reference);
                    Body? got = FrameLocal(far, farRef, c.p);
                    Assert.NotNull(got);
                    Assert.Equal(want.Name, got!.Name);
                }
            }
        }

        private static Body Same(System1 to, System1 from, Body b)
        {
            foreach (Body x in to.All())
                if (x.Name == b.Name) return x;
            throw new InvalidOperationException(b.Name);
        }

        [Fact]
        public void RealTransitions_AreFound_AtAnyDistance()
        {
            foreach (double d in new[] { 1e13, 1.5e21, 1e24 })
            {
                var s = new System1(d);
                Double3 u = new Double3(0.6, -0.48, 0.64);
                // Leaving Gilly for Eve, and both Gilly and Eve for Kerbol in one step.
                Assert.Same(s.Eve, FrameLocal(s, s.Gilly, u * (s.Gilly.SoiM + 1)));
                Assert.Same(s.Kerbol, FrameLocal(s, s.Gilly, -s.Gilly.OffsetM + u * (s.Eve.SoiM + 1)));
                // Entering Gilly from an Eve orbit; entering the Mun from a Kerbol orbit (two levels down).
                Assert.Same(s.Gilly, FrameLocal(s, s.Eve, s.Gilly.OffsetM + u * (s.Gilly.SoiM - 1)));
                Assert.Same(s.Mun, FrameLocal(s, s.Kerbol, s.Kerbin.OffsetM + s.Mun.OffsetM + u * 1000));
                // From the Mun straight into Minmus's sphere (siblings, through Kerbin).
                Assert.Same(s.Minmus, FrameLocal(s, s.Mun, s.Minmus.OffsetM - s.Mun.OffsetM + u * 5000));
                // A gap ship (orbiting the root) entering Kerbol's sphere, and one near the other star.
                Assert.Same(s.Kerbol, FrameLocal(s, s.Root, s.Kerbol.OffsetM + u * 3.9e12));
                Assert.Same(s.Root, FrameLocal(s, s.Root, s.Kerbol.OffsetM + u * 4.1e12));
                Assert.Same(s.Other, FrameLocal(s, s.Root, s.Other.OffsetM + u * 1e12));
                // Leaving Kerbol into the gap.
                Assert.Same(s.Root, FrameLocal(s, s.Kerbol, u * 4.000001e12));
            }
        }

        [Fact]
        public void TheEdge_IsOutside_AndTheFirstSphereInOrderWins()
        {
            var s = new System1(1e13);
            // Exactly on the sphere is outside (stock's strict test).
            Assert.Same(s.Eve, FrameLocal(s, s.Gilly, new Double3(s.Gilly.SoiM, 0, 0)));
            Assert.Same(s.Gilly, FrameLocal(s, s.Gilly, new Double3(Math.BitDecrement(s.Gilly.SoiM), 0, 0)));
            // Overlapping spheres: the first child in the parent's list, as stock's loop.
            var root = new Body("root", null, Double3.Zero, double.PositiveInfinity);
            var star = new Body("star", root, new Double3(1e21, 0, 0), 4e12);
            var a = new Body("a", star, new Double3(1e9, 0, 0), 5e8);
            var b = new Body("b", star, new Double3(1.2e9, 0, 0), 5e8);
            Assert.Same(a, SoiFrame.MainBody<Body, Tree>(default, root, b, new Double3(-1e8, 0, 0)));
        }

        [Fact]
        public void ABodyNotUnderTheTop_IsLeftToTheCaller()
        {
            var s = new System1(1e13);
            var stray = new Body("stray", null, Double3.Zero, 1e9);
            Assert.Null(SoiFrame.MainBody<Body, Tree>(default, s.Root, stray, Double3.Zero));
            Assert.Equal(-1, SoiFrame.DepthBelow<Body, Tree>(default, s.Root, stray));
            Assert.Equal(3, SoiFrame.DepthBelow<Body, Tree>(default, s.Root, s.Gilly));
            // The top itself: a gap ship far from every star stays on the root.
            Assert.Same(s.Root, SoiFrame.MainBody<Body, Tree>(default, s.Root, s.Root, new Double3(1e18, 0, 0)));
        }
    }
}
