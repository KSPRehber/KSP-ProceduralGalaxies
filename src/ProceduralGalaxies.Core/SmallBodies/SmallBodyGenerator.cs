using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Astro;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.SmallBodies
{
    /// <summary>
    /// Asteroids and comets for a generated system, in real SI units. Pure and thread-safe.
    /// <para>Two outputs: <see cref="Catalog"/> lists the named bodies (the largest asteroids, dwarf planets and
    /// named comets, for lists and the map), and <see cref="SpaceObject"/> is an endless index-addressed stream of
    /// small unnamed objects for the plugin to spawn as KSP asteroid and comet vessels.</para>
    /// <para>Determinism: everything is seeded from <c>StarRecord.SystemSeed</c> through this class's own
    /// streams, so it never changes <see cref="SystemGenerator"/> output. Each object has its own <see cref="Draw"/>;
    /// draws happen up front in a fixed order whatever branch is taken. Append, never reorder.</para>
    /// <para>Values marked UNVERIFIED are gameplay heuristics, not fitted to data.</para>
    /// </summary>
    public sealed class SmallBodyGenerator
    {
        private const ulong StreamBase = 0x534D_414C_4C00_0000UL; // "SMALL"
        private const ulong CatalogStream = StreamBase + 1;
        private const ulong AsteroidStreamBase = StreamBase + 0x1000; // + group * 0x100 + index
        private const ulong LongPeriodStreamBase = StreamBase + 0x2000;
        private const ulong ShortPeriodStreamBase = StreamBase + 0x2800;
        private const ulong FieldAsteroidStream = StreamBase + 0x3000;
        private const ulong FieldCometStream = StreamBase + 0x4000;

        private const double Deg = DetMath.Pi / 180;
        private const double CometAlbedo = 0.04;
        private const double CometDensity = 500;          // kg/m³ (67P is ~530)
        private const double SublimationTempK = 200;      // water ice becomes active around 3 AU from the Sun

        /// <summary>
        /// Longest comet aphelion, real metres. Keeps comets inside the ProxyStar's KSP sphere of influence
        /// (4e12 m at the stock 0.0909 orbit scale is ~290 AU real).
        /// </summary>
        public const double MaxCometAphelionM = 200 * Units.AU;

        /// <summary>The named asteroids and comets of a system. Same input, same output.</summary>
        public SmallBodyCatalog Catalog(StarSystemData sys)
        {
            if (sys == null) throw new ArgumentNullException(nameof(sys));
            var ctx = new Context(sys);
            var d = new Draw(AddressHash.Combine(sys.Star.SystemSeed, CatalogStream));
            int innerCount = d.Int(3, 8);
            int outerCount = d.Int(2, 6);
            int trojanCount = d.Int(0, 4);
            int longPeriod = d.Int(0, 2);
            int longPeriodOuter = d.Int(1, 3);
            int shortPeriod = d.Int(0, 3);

            var asteroids = new List<AsteroidData>();
            if (ctx.InnerBelt != null) AddGroup(asteroids, ctx, AsteroidGroup.InnerBelt, innerCount);
            if (ctx.OuterBelt != null) AddGroup(asteroids, ctx, AsteroidGroup.OuterBelt, outerCount);
            if (ctx.Giant != null) AddGroup(asteroids, ctx, AsteroidGroup.Trojan, trojanCount);
            SortLargestFirst(asteroids);
            for (int i = 0; i < asteroids.Count; i++)
            {
                var a = asteroids[i];
                if (a.IsDwarfPlanet) continue;
                string numbered = "(" + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + ") " + a.Name;
                asteroids[i] = new AsteroidData(a.Address, numbered, a.Group, a.Composition, false, a.DiameterM, a.MassKg, a.Albedo,
                    a.RotationPeriodS, a.Orbit);
            }

            var comets = new List<CometData>();
            int lp = longPeriod + (ctx.OuterBelt != null ? longPeriodOuter : 0);
            for (int j = 0; j < lp; j++) comets.Add(NamedComet(ctx, CometFamily.LongPeriod, j));
            if (ctx.CometGiant != null)
                for (int j = 0; j < shortPeriod; j++) comets.Add(NamedComet(ctx, CometFamily.ShortPeriod, j));

            return new SmallBodyCatalog(asteroids, comets);
        }

        /// <summary>
        /// Spawnable asteroid number <paramref name="index"/>, or null when the system has no belt and no giant to
        /// hold one. Any index is valid; the spawner picks which ones to show.
        /// </summary>
        public SpaceObjectData? SpaceObject(StarSystemData sys, long index, bool comet)
        {
            if (sys == null) throw new ArgumentNullException(nameof(sys));
            if (index < 0) throw new ArgumentOutOfRangeException(nameof(index));
            var ctx = new Context(sys);
            return comet ? FieldComet(ctx, index) : FieldAsteroid(ctx, index);
        }

        // --- asteroids --------------------------------------------------------------------------------

        private static void AddGroup(List<AsteroidData> list, Context ctx, AsteroidGroup group, int count)
        {
            double largestKm = 0;
            for (int j = 0; j < count; j++)
            {
                var d = new Draw(AddressHash.Combine(ctx.Sys.Star.SystemSeed, AsteroidStreamBase + (ulong)group * 0x100 + (ulong)j));
                double largestRoll = d.Uniform();
                double sizeRoll = d.Range(0.8, 1.0);
                var draws = AsteroidDraws.From(ref d);
                string name = Names.ProperName(ref d);

                if (j == 0)
                {
                    // Largest member, km (UNVERIFIED). Ceres is 940 km, Pluto 2380 km, Hektor ~225 km.
                    largestKm = group switch
                    {
                        AsteroidGroup.InnerBelt => Lerp(150, 950, largestRoll, log: true),
                        AsteroidGroup.OuterBelt => Lerp(300, 2400, largestRoll, log: true),
                        _ => Lerp(50, 250, largestRoll, log: true),
                    } * ctx.SizeScale;
                }
                // Rank-size from a cumulative size distribution N(>D) ∝ D^-2 (UNVERIFIED slope for the largest bodies).
                double diameterM = (j == 0 ? largestKm : largestKm / DetMath.Sqrt(j + 1) * sizeRoll) * 1000;
                string address = ctx.Sys.Star.Id + "#" + GroupCode(group) + j.ToString(System.Globalization.CultureInfo.InvariantCulture);
                list.Add(BuildAsteroid(ctx, group, draws, diameterM, address, name, named: true));
            }
        }

        private static AsteroidData BuildAsteroid(Context ctx, AsteroidGroup group, AsteroidDraws r, double diameterM, string address,
            string name, bool named)
        {
            OrbitData orbit = AsteroidOrbit(ctx, group, r);
            var comp = Composition(ctx, group, orbit.SemiMajorAxisM, r.CompositionRoll);
            double density = comp switch
            {
                AsteroidComposition.Carbonaceous => 1400,
                AsteroidComposition.Silicaceous => 2700,
                AsteroidComposition.Metallic => 5000,
                _ => 1600,
            };
            double massKg = density * DetMath.Pi / 6 * diameterM * diameterM * diameterM;
            // Round under its own gravity: icy and carbon-rich bodies near 400 km, stony ones near 800 km (UNVERIFIED).
            bool dwarf = named && diameterM >= (comp == AsteroidComposition.Icy || comp == AsteroidComposition.Carbonaceous ? 450e3 : 800e3);
            double albedo = comp switch
            {
                AsteroidComposition.Carbonaceous => Lerp(0.03, 0.09, r.AlbedoRoll),
                AsteroidComposition.Silicaceous => Lerp(0.15, 0.30, r.AlbedoRoll),
                AsteroidComposition.Metallic => Lerp(0.10, 0.20, r.AlbedoRoll),
                _ => dwarf ? Lerp(0.4, 0.9, r.AlbedoRoll) : Lerp(0.05, 0.25, r.AlbedoRoll),
            };
            double rotationS = Lerp(4, 30, r.RotationRoll, log: true) * 3600;
            return new AsteroidData(address, name, group, comp, dwarf, diameterM, massKg, albedo, rotationS, orbit);
        }

        private static OrbitData AsteroidOrbit(Context ctx, AsteroidGroup group, AsteroidDraws r)
        {
            double node = r.Node * DetMath.TwoPi;
            double argP = r.ArgP * DetMath.TwoPi;
            if (group == AsteroidGroup.Trojan)
            {
                // Same orbit as the giant, leading (L4) or trailing (L5) it by 60° with some libration.
                OrbitData g = ctx.Giant!.Orbit;
                double a = g.SemiMajorAxisM * Lerp(0.995, 1.005, r.A);
                double e = Math.Min(0.2, r.EccNormal * 0.05);
                double incl = Math.Min(DetMath.Pi / 4, r.InclNormal * 12 * Deg);
                double giantLongitude = g.AscendingNodeRad + g.ArgPeriapsisRad + g.MeanAnomalyAtEpochRad;
                double lead = (r.Side < 0.5 ? 60 : -60) * Deg + r.Libration * 12 * Deg;
                double meanAnomaly = Wrap(giantLongitude + lead - node - argP);
                return new OrbitData(a, e, incl, node, argP, meanAnomaly);
            }

            BeltData belt = group == AsteroidGroup.InnerBelt ? ctx.InnerBelt! : ctx.OuterBelt!;
            double sma = Lerp(belt.InnerM, belt.OuterM, r.A);
            // Keep the orbit roughly inside the belt: periapsis ≥ 0.85 inner edge, apoapsis ≤ 1.15 outer edge.
            double maxE = Math.Max(0, Math.Min(0.3, Math.Min(1 - 0.85 * belt.InnerM / sma, 1.15 * belt.OuterM / sma - 1)));
            double ecc = Math.Min(maxE, r.EccNormal * (group == AsteroidGroup.InnerBelt ? 0.1 : 0.12));
            double inclination = Math.Min(DetMath.Pi / 3, r.InclNormal * (group == AsteroidGroup.InnerBelt ? 8 : 10) * Deg);
            return new OrbitData(sma, ecc, inclination, node, argP, r.MeanAnomaly * DetMath.TwoPi);
        }

        private static AsteroidComposition Composition(Context ctx, AsteroidGroup group, double smaM, double roll)
        {
            if (group == AsteroidGroup.OuterBelt) return AsteroidComposition.Icy;
            if (group == AsteroidGroup.Trojan) return smaM > ctx.Sys.FrostLineM ? (roll < 0.7 ? AsteroidComposition.Carbonaceous : AsteroidComposition.Icy) : AsteroidComposition.Carbonaceous;
            if (roll < 0.08) return AsteroidComposition.Metallic;
            // Stony bodies dominate the warm inner edge, carbon-rich ones towards the frost line (UNVERIFIED gradient).
            double x = smaM / Math.Max(ctx.Sys.FrostLineM, 1);
            double pStony = DetMath.Clamp(1.4 - 1.3 * x, 0.1, 0.8);
            return (roll - 0.08) / 0.92 < pStony ? AsteroidComposition.Silicaceous : AsteroidComposition.Carbonaceous;
        }

        private static SpaceObjectData? FieldAsteroid(Context ctx, long index)
        {
            var d = new Draw(AddressHash.Of(ctx.Sys.Star.SystemSeed, FieldAsteroidStream, unchecked((ulong)index)));
            double groupRoll = d.Uniform();
            double sizeRoll = d.Uniform();
            var draws = AsteroidDraws.From(ref d);

            // Inner belt 0.6, outer belt 0.3, Trojans 0.1, renormalised over what the system has (UNVERIFIED).
            double wInner = ctx.InnerBelt != null ? 0.6 : 0;
            double wOuter = ctx.OuterBelt != null ? 0.3 : 0;
            double wTrojan = ctx.Giant != null ? 0.1 : 0;
            double total = wInner + wOuter + wTrojan;
            if (total <= 0) return null;
            double g = groupRoll * total;
            var group = g < wInner ? AsteroidGroup.InnerBelt : g < wInner + wOuter ? AsteroidGroup.OuterBelt : AsteroidGroup.Trojan;

            OrbitData orbit = AsteroidOrbit(ctx, group, draws);
            var comp = Composition(ctx, group, orbit.SemiMajorAxisM, draws.CompositionRoll);
            var size = PickClass(sizeRoll, AsteroidClassWeights);
            string address = ctx.Sys.Star.Id + "#a" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return new SpaceObjectData(address, false, group, CometFamily.LongPeriod, comp, size, orbit);
        }

        // --- comets -------------------------------------------------------------------------------------

        private static CometData NamedComet(Context ctx, CometFamily family, int j)
        {
            ulong stream = (family == CometFamily.LongPeriod ? LongPeriodStreamBase : ShortPeriodStreamBase) + (ulong)j;
            var d = new Draw(AddressHash.Combine(ctx.Sys.Star.SystemSeed, stream));
            var r = CometDraws.From(ref d);
            double sizeRoll = d.Uniform();
            string proper = Names.ProperName(ref d);

            OrbitData orbit = CometOrbit(ctx, family, r);
            double diameterKm = family == CometFamily.LongPeriod ? Lerp(1, 30, sizeRoll, log: true) : Lerp(0.6, 10, sizeRoll, log: true);
            double diameterM = diameterKm * 1000;
            double massKg = CometDensity * DetMath.Pi / 6 * diameterM * diameterM * diameterM;
            double rotationS = Lerp(5, 60, r.Rotation, log: true) * 3600;
            string name = family == CometFamily.LongPeriod
                ? "C/" + proper
                : (j + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + "P/" + proper;
            string address = ctx.Sys.Star.Id + "#" + (family == CometFamily.LongPeriod ? "LP" : "SP") +
                             j.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return new CometData(address, name, family, diameterM, massKg, rotationS, ctx.SublimationRadiusM, orbit);
        }

        private static OrbitData CometOrbit(Context ctx, CometFamily family, CometDraws r)
        {
            double node = r.Node * DetMath.TwoPi;
            double argP = r.ArgP * DetMath.TwoPi;
            double meanAnomaly = r.MeanAnomaly * DetMath.TwoPi;
            double q, bigQ, incl;
            if (family == CometFamily.ShortPeriod && ctx.CometGiant != null)
            {
                // Jupiter-family: aphelion near the giant's orbit, low inclination.
                bigQ = ctx.CometGiant.Orbit.ApoapsisM * Lerp(0.85, 1.25, r.Aphelion);
                q = Math.Min(ctx.SublimationRadiusM * Lerp(0.2, 1.2, r.Perihelion, log: true), 0.6 * bigQ);
                incl = Math.Min(DetMath.Pi / 2, r.InclNormal * 10 * Deg);
            }
            else
            {
                // Long-period: from the far reservoir, isotropic inclinations (prograde and retrograde).
                bigQ = Lerp(40, 200, r.Aphelion, log: true) * Units.AU;
                q = Math.Min(ctx.SublimationRadiusM * Lerp(0.1, 1.5, r.Perihelion, log: true), 0.3 * bigQ);
                double cosI = 2 * r.Isotropic - 1;
                incl = DetMath.Atan2(DetMath.Sqrt(1 - cosI * cosI), cosI);
            }
            q = Math.Max(q, ctx.MinPerihelionM);
            bigQ = Math.Min(Math.Max(bigQ, 2 * q), MaxCometAphelionM);
            double sma = (q + bigQ) / 2;
            double ecc = (bigQ - q) / (bigQ + q);
            return new OrbitData(sma, ecc, incl, node, argP, meanAnomaly);
        }

        private static SpaceObjectData? FieldComet(Context ctx, long index)
        {
            var d = new Draw(AddressHash.Of(ctx.Sys.Star.SystemSeed, FieldCometStream, unchecked((ulong)index)));
            double familyRoll = d.Uniform();
            double sizeRoll = d.Uniform();
            var r = CometDraws.From(ref d);

            // 40% short-period when there is a giant to feed them (UNVERIFIED).
            var family = ctx.CometGiant != null && familyRoll < 0.4 ? CometFamily.ShortPeriod : CometFamily.LongPeriod;
            OrbitData orbit = CometOrbit(ctx, family, r);
            var size = PickClass(sizeRoll, CometClassWeights);
            string address = ctx.Sys.Star.Id + "#c" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return new SpaceObjectData(address, true, AsteroidGroup.OuterBelt, family, AsteroidComposition.Icy, size, orbit);
        }

        // --- helpers ----------------------------------------------------------------------------------

        // Size class weights (UNVERIFIED; tune against stock spawn rates in game).
        private static readonly double[] AsteroidClassWeights = { 0.15, 0.25, 0.30, 0.20, 0.10 };
        private static readonly double[] CometClassWeights = { 0.20, 0.25, 0.25, 0.15, 0.10, 0.05 };

        private static SpaceObjectClass PickClass(double roll, double[] weights)
        {
            double total = 0;
            foreach (double w in weights) total += w;
            double x = roll * total;
            for (int i = 0; i < weights.Length; i++)
            {
                if (x < weights[i]) return (SpaceObjectClass)i;
                x -= weights[i];
            }
            return (SpaceObjectClass)(weights.Length - 1);
        }

        private static string GroupCode(AsteroidGroup g) => g switch
        {
            AsteroidGroup.InnerBelt => "IB",
            AsteroidGroup.OuterBelt => "OB",
            _ => "TR",
        };

        private static double Lerp(double min, double max, double t, bool log = false) =>
            log ? min * DetMath.Exp(DetMath.Log(max / min) * t) : min + (max - min) * t;

        private static double Wrap(double angle)
        {
            double x = angle - DetMath.TwoPi * DetMath.Floor(angle / DetMath.TwoPi);
            return x >= DetMath.TwoPi ? 0 : x;
        }

        /// <summary>Insertion sort, largest diameter first; ties keep generation order. Deterministic on every runtime.</summary>
        private static void SortLargestFirst(List<AsteroidData> list)
        {
            for (int i = 1; i < list.Count; i++)
            {
                var item = list[i];
                int k = i - 1;
                while (k >= 0 && list[k].DiameterM < item.DiameterM)
                {
                    list[k + 1] = list[k];
                    k--;
                }
                list[k + 1] = item;
            }
        }

        /// <summary>Fixed draw order for one asteroid. Append new fields at the end.</summary>
        private struct AsteroidDraws
        {
            public double A, EccNormal, InclNormal, Node, ArgP, MeanAnomaly, Side, Libration, CompositionRoll, AlbedoRoll, RotationRoll;

            public static AsteroidDraws From(ref Draw d) => new AsteroidDraws
            {
                A = d.Uniform(),
                EccNormal = Math.Abs(d.Normal()),
                InclNormal = Math.Abs(d.Normal()),
                Node = d.Uniform(),
                ArgP = d.Uniform(),
                MeanAnomaly = d.Uniform(),
                Side = d.Uniform(),
                Libration = d.Normal(),
                CompositionRoll = d.Uniform(),
                AlbedoRoll = d.Uniform(),
                RotationRoll = d.Uniform(),
            };
        }

        /// <summary>Fixed draw order for one comet. Append new fields at the end.</summary>
        private struct CometDraws
        {
            public double Aphelion, Perihelion, InclNormal, Isotropic, Node, ArgP, MeanAnomaly, Rotation;

            public static CometDraws From(ref Draw d) => new CometDraws
            {
                Aphelion = d.Uniform(),
                Perihelion = d.Uniform(),
                InclNormal = Math.Abs(d.Normal()),
                Isotropic = d.Uniform(),
                Node = d.Uniform(),
                ArgP = d.Uniform(),
                MeanAnomaly = d.Uniform(),
                Rotation = d.Uniform(),
            };
        }

        /// <summary>What the small-body rules need from a system, worked out once.</summary>
        private sealed class Context
        {
            public Context(StarSystemData sys)
            {
                Sys = sys;
                foreach (var b in sys.Belts)
                {
                    if (b.Name == BeltData.InnerName) InnerBelt = b;
                    else if (b.Name == BeltData.OuterName) OuterBelt = b;
                }
                // Trojans and short-period comets follow the most massive gas or ice giant.
                foreach (var p in sys.Planets)
                    if ((p.Kind == BodyKind.GasGiant || p.Kind == BodyKind.IceGiant) && (Giant == null || p.MassKg > Giant.MassKg))
                        Giant = p;

                bool contact = sys.Companion?.Layout == CompanionLayout.Contact;
                double lum = sys.Primary.LuminositySolar + (contact ? sys.Companion!.Physics.LuminositySolar : 0);
                // Distance where a dark nucleus reaches the sublimation temperature: T = 278.6 K · (L(1-A))^¼ / √a.
                double k = 278.6 / SublimationTempK;
                SublimationRadiusM = k * k * DetMath.Sqrt(Math.Max(lum, 1e-6) * (1 - CometAlbedo)) * Units.AU;
                MinPerihelionM = Math.Max(0.01 * Units.AU, 5 * sys.Primary.RadiusSolar * Units.SolarRadius);
                // Short-period comets need a giant out where ice survives, to capture them onto orbits that reach inwards.
                if (Giant != null && Giant.Orbit.SemiMajorAxisM > Math.Max(sys.FrostLineM, 2 * SublimationRadiusM)) CometGiant = Giant;
                // Smaller stars had smaller discs: scale the largest asteroids with ∛M (UNVERIFIED), within 0.3–1.3.
                double hostMass = sys.Primary.MassSolar + (contact ? sys.Companion!.Physics.MassSolar : 0);
                SizeScale = DetMath.Clamp(DetMath.Cbrt(hostMass), 0.3, 1.3);
            }

            public StarSystemData Sys { get; }
            public BeltData? InnerBelt { get; }
            public BeltData? OuterBelt { get; }
            public BodyData? Giant { get; }
            /// <summary>The giant that feeds short-period comets, or null when it is too close to the star.</summary>
            public BodyData? CometGiant { get; }
            public double SizeScale { get; }
            public double SublimationRadiusM { get; }
            public double MinPerihelionM { get; }
        }
    }
}
