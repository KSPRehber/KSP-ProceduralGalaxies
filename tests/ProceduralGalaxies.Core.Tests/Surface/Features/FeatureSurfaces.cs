using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.GoldenCheck;

namespace ProceduralGalaxies.Core.Tests.Surface.Features
{
    /// <summary>
    /// Today's surfaces of the feature sample's bodies (<see cref="FeatureSample"/>), for the terrain half of the feature
    /// contract: each system mapped once, on first use, by the stock mapper at today's surface version. Bodies the pool
    /// limits leave out have none.
    /// </summary>
    internal static class FeatureSurfaces
    {
        /// <summary>Systems between the bodies tried, so the 20 bodies come from many systems and kinds.</summary>
        private const int Stride = 7;

        private static readonly KspMapper Mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default, appearance: true);
        private static readonly Dictionary<int, Dictionary<Vbid, SurfaceSpec>> Mapped = new Dictionary<int, Dictionary<Vbid, SurfaceSpec>>();

        /// <summary>Today's surface of each solid body of sample system <paramref name="i"/>.</summary>
        public static IReadOnlyDictionary<Vbid, SurfaceSpec> Of(int i)
        {
            lock (Mapped)
            {
                if (Mapped.TryGetValue(i, out Dictionary<Vbid, SurfaceSpec>? found)) return found;
                var byId = new Dictionary<Vbid, SurfaceSpec>();
                foreach (var (k, surface) in SurfaceDigest.Surfaces(Mapper.Map(FeatureSample.Systems[i].System))) byId[k.Id] = surface;
                Mapped[i] = byId;
                return byId;
            }
        }

        /// <summary>
        /// Up to <paramref name="count"/> bodies <paramref name="d"/> is eligible on, with today's surfaces, spread over the
        /// sample (every <see cref="Stride"/>th system first, then the rest); the same bodies on every run.
        /// </summary>
        public static List<(PlanetState State, SurfaceSpec Surface)> Eligible(FeatureDef d, int count)
        {
            var list = new List<(PlanetState, SurfaceSpec)>();
            IReadOnlyList<SystemState> systems = FeatureSample.Systems;
            for (int pass = 0; pass < Stride && list.Count < count; pass++)
                for (int i = pass; i < systems.Count && list.Count < count; i += Stride)
                {
                    PlanetState? pick = null;
                    foreach (PlanetState s in systems[i].Bodies)
                        if (s.HasSolidSurface && d.Needs(s) != Eligibility.No)
                        {
                            pick = s;
                            break;
                        }
                    if (pick == null) continue;
                    if (Of(i).TryGetValue(pick.Id, out SurfaceSpec? surface)) list.Add((pick, surface));
                }
            return list;
        }

        /// <summary>
        /// <paramref name="surface"/> at <paramref name="d"/>'s first surface version holding <paramref name="record"/>, its
        /// lengths scaled from the real body to the KSP one (research 30 §4.0).
        /// </summary>
        public static SurfaceSpec WithRecord(SurfaceSpec surface, PlanetState s, FeatureDef d, BodyCharacter c, FeatureRecord record)
        {
            double ratio = s.RadiusKm > 0 ? surface.RadiusM / (s.RadiusKm * 1000) : 1;
            FeatureSet set = new FeatureSet(c, new[] { record }).Scaled(1, ratio);
            return Core.Surface.Composition.PipelineSpecs.WithVersion(surface, Math.Max(FeatureSet.FirstVersion, d.Info.Since), set);
        }
    }
}
