// Variety audit: sampling. Core's VarietySampler draws the stars (uniform per star over the galaxy, four seeds); this runs
// the draws on all cores, generates and maps each system as the plugin does (ScaleProfile.Stock, PoolLimits.Default, the
// chosen surface version), and records every mapped solid body. Bodies come out in a fixed order (seed, sample number,
// mapped order), whatever the thread count.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Surface.Variety;
using ProceduralGalaxies.Core.Systems;

internal static class Sampler
{
    /// <summary>
    /// Samples <paramref name="systemsPerSeed"/> systems per seed. Bodies of systems with sample number below
    /// <paramref name="descriptorsBelow"/> also get a <see cref="SurfaceDescriptor"/> of <paramref name="directions"/> points.
    /// </summary>
    public static List<Body> Run(VarietySampler sampler, int systemsPerSeed, int surfaceVersion, int descriptorsBelow, int directions,
        int threads, out int systemsWithSolid, bool v5 = false)
    {
        var systems = new SystemGenerator(sampler.Parameters);
        var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default, appearance: true, surfaceVersion: surfaceVersion);
        int seeds = VarietySampler.Seeds.Count;
        long total = (long)seeds * systemsPerSeed;
        var slots = new Body[total][];
        long done = 0;
        var watch = Stopwatch.StartNew();
        var options = new ParallelOptions { MaxDegreeOfParallelism = threads > 0 ? threads : -1 };
        Parallel.For(0L, total, options, i =>
        {
            int seed = (int)(i / systemsPerSeed);
            long k = i % systemsPerSeed;
            VarietySystem vs = sampler.Build(seed, k, systems, mapper);
            var list = new Body[vs.Bodies.Count];
            int dirs = k < descriptorsBelow ? directions : 0;
            SystemState? state = v5 ? SystemState.Compute(vs.System, V5.StateVersion) : null;
            for (int b = 0; b < list.Length; b++)
            {
                list[b] = Body.Measure(vs.Star, vs.System, vs.Bodies[b], dirs);
                if (state != null) V5.Fill(list[b], vs.Bodies[b], state.For(vs.Bodies[b].Body.Id));
            }
            slots[i] = list;
            long d = Interlocked.Increment(ref done);
            if (d % 20_000 == 0) Console.WriteLine($"  {d:N0} of {total:N0} systems, {watch.Elapsed.TotalSeconds:0} s");
        });
        var all = new List<Body>();
        systemsWithSolid = 0;
        foreach (Body[] list in slots)
        {
            if (list.Length > 0) systemsWithSolid++;
            all.AddRange(list);
        }
        return all;
    }
}
