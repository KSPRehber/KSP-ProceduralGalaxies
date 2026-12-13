using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Surface.Variety;
using ProceduralGalaxies.Core.Tests.Surface.Variety;

namespace ProceduralGalaxies.Core.Tests.Surface.Features
{
    /// <summary>
    /// The planet states every feature test reads: the variety audit's sample (<see cref="VarietySampler"/>), 750 systems
    /// per seed (3,000 systems, about 10,700 solid bodies: the contract's "10,000 sampled states"), at surface version 5.
    /// Built once per test run; selections are cached per registry.
    /// </summary>
    internal static class FeatureSample
    {
        public const int SystemsPerSeed = 750;
        public const int Version = FeatureSet.FirstVersion;

        private static readonly Lazy<SystemState[]> LazySystems = new Lazy<SystemState[]>(() =>
        {
            var states = new SystemState[VarietySampler.Seeds.Count * SystemsPerSeed];
            FeatureCensus.Run(VarietyRegressionTests.Sampler, SystemsPerSeed, Version, FeatureRegistry.Empty, Environment.ProcessorCount,
                (i, sel) => states[i] = sel.State);
            return states;
        });

        private static readonly Lazy<PlanetState[]> LazySolid = new Lazy<PlanetState[]>(() =>
        {
            var list = new List<PlanetState>();
            foreach (SystemState sys in Systems)
                foreach (PlanetState s in sys.Bodies)
                    if (s.HasSolidSurface) list.Add(s);
            return list.ToArray();
        });

        private static readonly ConditionalWeakTable<FeatureRegistry, SystemSelection[]> Cache = new ConditionalWeakTable<FeatureRegistry, SystemSelection[]>();

        /// <summary>Every sampled system's state, in sample order.</summary>
        public static IReadOnlyList<SystemState> Systems => LazySystems.Value;

        /// <summary>Every solid body's state, in sample order.</summary>
        public static IReadOnlyList<PlanetState> SolidBodies => LazySolid.Value;

        /// <summary>The selection of every sampled system with <paramref name="registry"/> (cached).</summary>
        public static SystemSelection[] Selections(FeatureRegistry registry) =>
            Cache.GetValue(registry, r =>
            {
                IReadOnlyList<SystemState> systems = Systems;
                var result = new SystemSelection[systems.Count];
                Parallel.For(0, systems.Count, i => result[i] = SystemSelection.Compute(systems[i], r));
                return result;
            });
    }
}
