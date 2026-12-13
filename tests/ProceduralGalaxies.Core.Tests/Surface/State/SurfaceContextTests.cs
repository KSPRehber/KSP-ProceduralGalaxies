using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Surface.Variety;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.Core.Tests.Surface.Variety;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface.State
{
    /// <summary>
    /// The plumbing into <see cref="SurfaceGenerator.Generate"/>: the context carries the generated system only, so the state
    /// is the same under any pool limits, covers every generated body (mapped or not), and versions 1-4 ignore it.
    /// </summary>
    public class SurfaceContextTests
    {
        private static IEnumerable<StarSystemData> Sample(int perSeed)
        {
            VarietySampler sampler = VarietyRegressionTests.Sampler;
            var generator = new SystemGenerator(sampler.Parameters);
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default, appearance: false);
            for (int seed = 0; seed < VarietySampler.Seeds.Count; seed++)
                for (int i = 0; i < perSeed; i++)
                    yield return sampler.Build(seed, i, generator, mapper).System;
        }

        private static IEnumerable<BodyData> AllBodies(StarSystemData sys)
        {
            foreach (BodyData p in sys.Planets)
            {
                yield return p;
                foreach (BodyData m in p.Moons) yield return m;
            }
        }

        private static ulong DigestOf(SystemState state)
        {
            ulong d = 0;
            foreach (PlanetState s in state.Bodies) d = Determinism.AddressHash.Combine(d, s.Digest());
            return d;
        }

        [Fact]
        public void State_IdenticalUnderVariedPoolLimits()
        {
            var limits = new[]
            {
                PoolLimits.Default,
                new PoolLimits(maxGiantPlanets: 1, maxSolidPlanets: 2, maxOceanPlanets: 0, maxMoons: 1),
                new PoolLimits(maxGiantPlanets: 16, maxSolidPlanets: 16, maxOceanPlanets: 4, maxMoons: 40),
            };
            int systems = 0, dropped = 0;
            foreach (StarSystemData sys in Sample(25))
            {
                ulong direct = DigestOf(SystemState.Compute(sys, PlanetState.FirstReadingVersion));
                var allIds = new HashSet<Vbid>(AllBodies(sys).Select(b => b.Id));
                foreach (PoolLimits l in limits)
                {
                    var mapper = new KspMapper(ScaleProfile.Stock, l, appearance: false);
                    MaterializeSpec spec = mapper.Map(sys);
                    SurfaceContext context = KspMapper.ContextFor(sys);
                    SystemState state = context.StateFor(PlanetState.FirstReadingVersion);
                    Assert.Equal(direct, DigestOf(state));
                    // Every generated body has a state, whatever the mapper kept.
                    Assert.Equal(allIds.Count, state.Bodies.Count);
                    Assert.True(state.Bodies.All(s => allIds.Contains(s.Id)));
                    foreach (KspBodySpec b in spec.Bodies.Where(b => allIds.Contains(b.Id)))
                        Assert.NotNull(context.StateOf(b.Id, PlanetState.FirstReadingVersion));
                    dropped += allIds.Count - spec.Bodies.Count(b => allIds.Contains(b.Id));
                }
                systems++;
            }
            Assert.Equal(100, systems);
            Assert.True(dropped > 0, "the tight limits never dropped a body; the test proves nothing");
        }

        [Fact]
        public void Context_ComputesOnceAndOnlyWhenAsked()
        {
            StarSystemData sys = SolarProbe.System;
            var context = new SurfaceContext(sys);
            Assert.False(context.StateComputed);
            SystemState a = context.StateFor(PlanetState.FirstReadingVersion);
            Assert.True(context.StateComputed);
            Assert.Same(a, context.StateFor(PlanetState.FirstReadingVersion));
            Assert.Null(context.StateOf(new Vbid(1, new SectorCoord(1, 2, 3), 9), PlanetState.FirstReadingVersion));
            Assert.Throws<ArgumentNullException>(() => new SurfaceContext(null!));
        }

        [Fact]
        public void VersionsOneToFour_IgnoreTheContext()
        {
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default, appearance: false);
            int surfaces = 0;
            foreach (StarSystemData sys in Sample(6))
            {
                MaterializeSpec spec = mapper.Map(sys);
                var byId = AllBodies(sys).ToDictionary(b => b.Id);
                foreach (KspBodySpec ksp in spec.Bodies)
                {
                    if (!byId.TryGetValue(ksp.Id, out BodyData? body)) continue;
                    bool allowOcean = body.Kind == BodyKind.Ocean;
                    for (int v = 1; v <= SurfaceGenerator.Version; v++)
                    {
                        var context = new SurfaceContext(sys);
                        SurfaceSpec? without = SurfaceGenerator.Generate(body, ksp, allowOcean, double.MaxValue, v);
                        SurfaceSpec? with = SurfaceGenerator.Generate(body, ksp, allowOcean, double.MaxValue, v, context: context);
                        Assert.Equal(Fingerprint(without), Fingerprint(with));
                        Assert.False(context.StateComputed, "version " + v + " read the state");
                        if (with != null) surfaces++;
                    }
                }
            }
            Assert.True(surfaces > 100, "too few surfaces: " + surfaces);
        }

        /// <summary>Every public property and field, recursively, with doubles as bits: equal fingerprints, equal surfaces.</summary>
        private static string Fingerprint(object? o)
        {
            var sb = new StringBuilder();
            Dump(o, sb, 0);
            return sb.ToString();
        }

        private static void Dump(object? o, StringBuilder sb, int depth)
        {
            if (o == null) { sb.Append("null;"); return; }
            if (depth > 10) { sb.Append("...;"); return; }
            Type t = o.GetType();
            switch (o)
            {
                case double d: sb.Append(BitConverter.DoubleToInt64Bits(d).ToString("X", CultureInfo.InvariantCulture)).Append(';'); return;
                case float f: sb.Append(BitConverter.DoubleToInt64Bits(f).ToString("X", CultureInfo.InvariantCulture)).Append(';'); return;
                case string s: sb.Append(s).Append(';'); return;
                case IEnumerable e:
                    sb.Append('[');
                    foreach (object? item in e) Dump(item, sb, depth + 1);
                    sb.Append(']');
                    return;
            }
            if (t.IsPrimitive || t.IsEnum || o is decimal)
            {
                sb.Append(Convert.ToString(o, CultureInfo.InvariantCulture)).Append(';');
                return;
            }
            sb.Append(t.Name).Append('{');
            foreach (PropertyInfo p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.GetIndexParameters().Length == 0).OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                sb.Append(p.Name).Append('=');
                Dump(p.GetValue(o), sb, depth + 1);
            }
            foreach (FieldInfo f in t.GetFields(BindingFlags.Public | BindingFlags.Instance).OrderBy(f => f.Name, StringComparer.Ordinal))
            {
                sb.Append(f.Name).Append('=');
                Dump(f.GetValue(o), sb, depth + 1);
            }
            sb.Append('}');
        }
    }
}
