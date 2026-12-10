using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Astro;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface.State
{
    /// <summary>
    /// The state of every body of one system, and the system pass (research 30 §3.1, §8.3; plan SFD1). It reads generated
    /// data only: <see cref="StarSystemData.Planets"/> and each planet's moons in fixed id order, including bodies the mapper
    /// later drops; never <c>KspMapper</c>'s mapped lists, <c>PoolLimits</c> or slot assignment, so a body's state is the same
    /// in the galaxy map (<c>PoolLimits.Default</c>), in a load (<c>PoolLayout.Limits</c>) and in every tool.
    /// <para>The system pass: system facts and themes (PS-23, PS-28) once; resonances among siblings (PS-07) before the
    /// bodies; then, in id order, each planet and after it each of its moons (a moon reads its parent's state); last, per
    /// sibling set (the planets of the star, the moons of each planet), the tidal-heat ranks and the regime groups among
    /// which later waves draw signatures without replacement. O(bodies) work plus O(siblings²) for the groups, a few dozen
    /// bodies at most.</para>
    /// </summary>
    public sealed class SystemState
    {
        /// <summary>Resonance window (PS-07): a sibling period ratio within this fraction of 2:1 or 3:2.</summary>
        public const double ResonanceWindow = 0.03;
        /// <summary>Carbon-rich systems (C/O above 0.8): at most about 1 in 1,000 by design (PS-28).</summary>
        public const double CarbonRichChance = 0.001;
        /// <summary>
        /// Iron-rich system theme at or above this [Fe/H] (about three times solar iron; taste). The generator's radial gradient
        /// puts most inner-galaxy systems above +0.25, so a lower cut would be a third of all systems, not a theme; at +0.5
        /// it is about 13 % of the audit sample.
        /// </summary>
        public const double IronRichFeH = 0.5;
        /// <summary>
        /// Young systems are younger than <see cref="YoungGyr"/>; old-halo systems at least <see cref="OldGyr"/> Gyr. The disk
        /// draw ends at 10 Gyr and the halo draw is 8-12 Gyr, so only halo systems pass (about 7 % of the audit sample); the
        /// state has no position, so 8-10 Gyr halo systems are not told apart from old disk ones.
        /// </summary>
        public const double YoungGyr = 1, OldGyr = 10;

        private readonly List<PlanetState> _bodies;

        private SystemState(StarSystemData system, int surfaceVersion, SystemFacts facts, List<PlanetState> bodies)
        {
            System = system;
            SurfaceVersion = surfaceVersion;
            Facts = facts;
            _bodies = bodies;
        }

        public StarSystemData System { get; }
        public int SurfaceVersion { get; }
        internal SystemFacts Facts { get; }

        /// <summary>PS-28: the system themes.</summary>
        public SystemTheme Theme => Facts.Theme;
        /// <summary>PS-28: the system C/O ratio.</summary>
        public double CarbonToOxygen => Facts.CarbonToOxygen;

        /// <summary>Every planet and moon in id order: planet 0, its moons, planet 1, its moons, ...</summary>
        public IReadOnlyList<PlanetState> Bodies => _bodies;

        /// <summary>The state of body <paramref name="id"/>, or null when the system holds no such body.</summary>
        public PlanetState? For(Vbid id)
        {
            foreach (PlanetState s in _bodies)
                if (s.Id.Equals(id)) return s;
            return null;
        }

        /// <summary>Computes every body's state for terrain rules <paramref name="surfaceVersion"/>.</summary>
        public static SystemState Compute(StarSystemData sys, int surfaceVersion) => Compute(sys, surfaceVersion, null, null);

        /// <summary>
        /// As <see cref="Compute(StarSystemData, int)"/>, with the rolls supplied (tests: probe bodies judged on physics, not on
        /// their hash). Null means the hashed rolls.
        /// </summary>
        internal static SystemState Compute(StarSystemData sys, int surfaceVersion, Func<BodyData, StateRolls>? bodyRolls, SystemRolls? systemRolls)
        {
            if (sys == null) throw new ArgumentNullException(nameof(sys));
            SystemFacts facts = FactsOf(sys, systemRolls ?? SystemRolls.Draw(sys.Star.SystemSeed));
            var bodies = new List<PlanetState>();
            IReadOnlyList<BodyData> planets = sys.Planets;
            var pr = Resonances(planets);
            for (int p = 0; p < planets.Count; p++)
            {
                BodyData planet = planets[p];
                var pin = new BodyInputs(sys, planet, null, null, planets, p, facts, RollsOf(planet, bodyRolls), surfaceVersion);
                pr.Apply(p, pin);
                PlanetState ps = ComputeBody(pin);
                bodies.Add(ps);

                IReadOnlyList<BodyData> moons = planet.Moons;
                var mr = Resonances(moons);
                for (int m = 0; m < moons.Count; m++)
                {
                    var min = new BodyInputs(sys, moons[m], planet, ps, moons, m, facts, RollsOf(moons[m], bodyRolls), surfaceVersion);
                    mr.Apply(m, min);
                    bodies.Add(ComputeBody(min));
                }
            }
            var state = new SystemState(sys, surfaceVersion, facts, bodies);
            state.SiblingPass();
            return state;
        }

        private static StateRolls RollsOf(BodyData b, Func<BodyData, StateRolls>? bodyRolls) =>
            bodyRolls?.Invoke(b) ?? StateRolls.Draw(SystemGenerator.BodyHash(b.Id));

        /// <summary>One body, in the dependency order of research 30 §3.2.</summary>
        private static PlanetState ComputeBody(BodyInputs i)
        {
            var s = new PlanetState(i.Body.Id, i.Body.Kind, i.Parent?.Id, i.Version);
            Bulk.Compute(i, s);            // PS-01 to PS-04
            HeatAndTides.Compute(i, s);    // PS-05 to PS-08, SF-168
            Volatiles.Limits(i, s);        // the runaway limit and main-gas collapse (PS-14), which past water and the regime read
            Volatiles.Water(i, s);         // PS-12
            Regimes.Compute(i, s);         // PS-09 to PS-11, PS-24
            Volatiles.Air(i, s);           // PS-13 to PS-15
            Climate.Compute(i, s);         // PS-18 to PS-21
            AirTable.Compute(i, s);        // PS-16, PS-17, Table A
            Fields.Compute(i, s);          // PS-22 to PS-25
            Life.Compute(i, s);            // PS-26
            Archetypes.Compute(s);         // PS-27 (PS-28 is a system fact)
            return s;
        }

        /// <summary>System facts, PS-23 and PS-28.</summary>
        private static SystemFacts FactsOf(StarSystemData sys, SystemRolls rolls)
        {
            var f = new SystemFacts();
            CompanionData? c = sys.Companion;
            bool contact = c?.Layout == CompanionLayout.Contact;
            f.HostMassSolar = sys.Primary.MassSolar + (contact ? c!.Physics.MassSolar : 0);
            f.HostMassKg = f.HostMassSolar * Units.SolarMass;
            f.HostLuminositySolar = sys.Primary.LuminositySolar + (contact ? c!.Physics.LuminositySolar : 0);
            f.HostTemperatureK = sys.Primary.TemperatureK;
            // PS-03 uses the zero-age luminosity of the initial mass, so a white dwarf's planets keep their birth zones.
            double zeroAge = StellarModel.MainSequenceLuminosity(Math.Max(sys.Star.MassSolar, 0.01)) +
                             (contact ? StellarModel.MainSequenceLuminosity(Math.Max(c!.Physics.MassSolar, 0.01)) : 0);
            f.ZeroAgeFrostLineAu = StellarModel.FrostLineAu(Math.Max(zeroAge, 1e-4));
            if (c != null && c.Layout == CompanionLayout.Orbiting)
            {
                f.CompanionLuminositySolar = c.Physics.LuminositySolar;
                f.CompanionDistanceAu = c.Orbit.SemiMajorAxisM / Units.AU;
                f.CompanionTemperatureK = c.Physics.TemperatureK;
            }
            Fields.HostActivity(sys, f);

            // PS-28: carbon-rich by design at about 1 in 1,000 systems (C/O 0.8-1.2); otherwise C/O near solar (0.55, σ about
            // 0.05 dex), kept under 0.8. A carbon-rich system holds no water ocean and no oxygen (F26, SF-152), and the stored
            // Ocean kinds and oxygen air are never contradicted (§3.1 rule 5), so the roll is drawn and then vetoed in a
            // system that holds either.
            bool carbon = rolls.CarbonTheme < CarbonRichChance && !HoldsOceanOrOxygen(sys);
            f.CarbonToOxygen = carbon ? 0.8 + 0.4 * rolls.CarbonRichRatio : Math.Min(0.79, 0.55 * DetMath.Pow10(0.05 * rolls.CarbonToOxygen));
            SystemTheme theme = SystemTheme.None;
            if (carbon) theme |= SystemTheme.CarbonRich;
            if (sys.MetallicityFeH >= IronRichFeH) theme |= SystemTheme.IronRich;
            if (sys.AgeGyr < YoungGyr) theme |= SystemTheme.Young;
            if (sys.AgeGyr >= OldGyr) theme |= SystemTheme.OldHalo;
            f.Theme = theme;
            return f;
        }

        /// <summary>True when any generated planet or moon is an Ocean kind or stores oxygen air (the carbon-theme veto).</summary>
        private static bool HoldsOceanOrOxygen(StarSystemData sys)
        {
            foreach (BodyData p in sys.Planets)
            {
                if (OceanOrOxygen(p)) return true;
                foreach (BodyData m in p.Moons)
                    if (OceanOrOxygen(m)) return true;
            }
            return false;
        }

        private static bool OceanOrOxygen(BodyData b) => b.Kind == BodyKind.Ocean || b.Atmosphere?.HasOxygen == true;

        /// <summary>PS-07 for one sibling set: adjacent period ratios near 2:1 or 3:2 (Laplace chains are two 2:1 pairs).</summary>
        private static ResonanceSet Resonances(IReadOnlyList<BodyData> siblings)
        {
            var set = new ResonanceSet(siblings.Count);
            for (int k = 0; k + 1 < siblings.Count; k++)
            {
                double x = siblings[k + 1].Orbit.SemiMajorAxisM / siblings[k].Orbit.SemiMajorAxisM;
                double ratio = x * DetMath.Sqrt(x);
                if (Math.Abs(ratio / 2 - 1) < ResonanceWindow || Math.Abs(ratio / 1.5 - 1) < ResonanceWindow)
                {
                    set.Count[k]++;
                    set.Inner[k] = true;
                    set.Weight[k] += 1;
                    set.Count[k + 1]++;
                    set.Weight[k + 1] += HeatAndTides.OuterMemberForcing;
                }
            }
            return set;
        }

        private sealed class ResonanceSet
        {
            public ResonanceSet(int n)
            {
                Count = new int[n];
                Inner = new bool[n];
                Weight = new double[n];
            }

            public readonly int[] Count;
            public readonly bool[] Inner;
            public readonly double[] Weight;

            public void Apply(int k, BodyInputs i)
            {
                i.ResonanceCount = Count[k];
                i.ResonanceInner = Inner[k];
                i.ResonanceWeight = Weight[k];
            }
        }

        /// <summary>
        /// Per sibling set: the tidal-heat gradient (rank by heat flow, hottest first, ties by id order) and the regime groups
        /// (index in id order among solid siblings of the same regime), which later waves use to draw signatures without
        /// replacement so two moons of one giant never share a hero feature (research 30 §8.3).
        /// </summary>
        private void SiblingPass()
        {
            var group = new List<PlanetState>();
            // The planets of the star.
            foreach (PlanetState s in _bodies)
                if (!s.IsMoon) group.Add(s);
            RankGroup(group);
            // The moons of each planet.
            for (int k = 0; k < _bodies.Count; k++)
            {
                if (_bodies[k].IsMoon) continue;
                group.Clear();
                for (int j = k + 1; j < _bodies.Count && _bodies[j].IsMoon; j++) group.Add(_bodies[j]);
                RankGroup(group);
            }
        }

        private static void RankGroup(List<PlanetState> group)
        {
            int solid = 0;
            foreach (PlanetState s in group)
                if (s.HasSolidSurface) solid++;
            foreach (PlanetState s in group)
            {
                s.SiblingCount = group.Count;
                if (!s.HasSolidSurface)
                {
                    s.SiblingHeatRank = -1;
                    continue;
                }
                int rank = 0, index = 0, size = 0;
                foreach (PlanetState o in group)
                {
                    if (!o.HasSolidSurface || ReferenceEquals(o, s)) continue;
                    // Strictly hotter, or equally hot and earlier in id order (group order is id order).
                    if (o.HeatFlowWm2 > s.HeatFlowWm2 || (o.HeatFlowWm2 == s.HeatFlowWm2 && group.IndexOf(o) < group.IndexOf(s))) rank++;
                }
                foreach (PlanetState o in group)
                {
                    if (!o.HasSolidSurface || o.Regime != s.Regime) continue;
                    if (ReferenceEquals(o, s)) index = size;
                    size++;
                }
                s.SiblingHeatRank = rank;
                s.SolidSiblingCount = solid;
                s.RegimeGroupIndex = index;
                s.RegimeGroupSize = size;
            }
        }
    }
}
