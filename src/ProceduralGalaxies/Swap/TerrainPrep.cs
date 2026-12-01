using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Persistence;
using ProceduralGalaxies.Pool;
using UnityEngine;

namespace ProceduralGalaxies.Swap
{
    /// <summary>
    /// Before a system is applied: one <see cref="TerrainField"/> per solid body, and its scaled-space mesh vertices built
    /// on worker threads (docs/p3-plan.md step 4). The fields are immutable and the work is pure arithmetic, so the
    /// workers touch no Unity object; the main thread hands the results to the reskinner.
    /// <para>Surface policy: a body's stored <see cref="SurfaceSpec"/> is used when valid. A body saved without one
    /// (before P3) or with one this build cannot use (another terrain version) gets its surface regenerated from its VBID,
    /// with a warning: its ground may move under landed vessels, which only test saves have today.</para>
    /// </summary>
    internal static class TerrainPrep
    {
        private const float ReferenceMeshRadius = 1000f;

        private sealed class Job
        {
            public PoolSlot Slot;
            public KspBodySpec Spec;
            public TerrainField Field;
            public Vector3[] Vertices;
            public byte[] BiomeGrid;
        }

        // One regenerated system at a time is enough: repairs happen when an old save's system is applied.
        private static Vbid regeneratedFor;
        private static MaterializeSpec regenerated;

        public static void Prepare(GalaxyScenario scenario, MaterializedSystem system, BodyReskinner reskinner)
        {
            var sw = Stopwatch.StartNew();
            Vector3[] dirs = reskinner.ReferenceDirections();
            var jobs = new List<Job>();
            foreach (SlotAssignment a in system.Bodies)
            {
                PoolSlot slot = PoolRegistry.Get(a.Slot);
                if (slot == null) continue;
                var job = new Job { Slot = slot, Spec = a.Spec };
                if (a.Spec.HasSolidSurface && !a.Spec.IsStar)
                {
                    SurfaceSpec surface = SurfaceFor(scenario, system.SystemId, a.Spec);
                    if (surface != null)
                    {
                        try { job.Field = new TerrainField(surface); }
                        catch (Exception e) { Log.Error("Terrain " + a.Spec.Id + ": field could not be built (" + e.Message + "); smooth sphere."); }
                    }
                }
                jobs.Add(job);
            }
            double setupMs = sw.Elapsed.TotalMilliseconds;

            var meshJobs = jobs.FindAll(j => j.Field != null && dirs != null);
            try
            {
                Parallel.ForEach(meshJobs, j =>
                {
                    j.Vertices = ScaledVertices(j.Field, j.Spec.RadiusM, dirs);
                    j.BiomeGrid = PGBiomeMap.ComputeGrid(j.Field);
                });
            }
            catch (AggregateException e)
            {
                Log.Error("Terrain: scaled mesh jobs failed (" + e.InnerException?.Message + "); those bodies get smooth scaled meshes.");
            }
            foreach (Job j in jobs) reskinner.PrepareTerrain(j.Slot, j.Field, j.Vertices, j.BiomeGrid);
            Log.Info("Terrain: prepared " + meshJobs.Count + " surfaces for " + system.SystemId + " in " +
                     sw.Elapsed.TotalMilliseconds.ToString("F0") + " ms (fields " + setupMs.ToString("F0") + " ms, scaled meshes on workers)");
        }

        /// <summary>Vertices of the scaled mesh: each reference direction at 1000 × (1 + height / radius), seas flat.</summary>
        private static Vector3[] ScaledVertices(TerrainField field, double radius, Vector3[] dirs)
        {
            var v = new Vector3[dirs.Length];
            bool ocean = field.Spec.HasOcean;
            for (int i = 0; i < dirs.Length; i++)
            {
                Vector3 d = dirs[i];
                double h = field.Height(d.x, d.y, d.z);
                if (ocean && h < 0) h = 0;
                v[i] = d * (float)(ReferenceMeshRadius * (1 + h / radius));
            }
            return v;
        }

        private static SurfaceSpec SurfaceFor(GalaxyScenario scenario, Vbid systemId, KspBodySpec spec)
        {
            SurfaceSpec stored = spec.Appearance?.Surface;
            string reason;
            if (stored == null) reason = "no stored surface (saved before P3)";
            else if (stored.IsValid(out string why)) return stored;
            else reason = "stored surface unusable: " + why;

            if (scenario == null) return null;
            if (!systemId.Equals(regeneratedFor))
            {
                regenerated = TestSystems.Regenerate(systemId, scenario.DensityPerMille);
                regeneratedFor = systemId;
            }
            SurfaceSpec fresh = null;
            if (regenerated != null)
                foreach (KspBodySpec b in regenerated.Bodies)
                    if (b.Id.Equals(spec.Id)) { fresh = b.Appearance?.Surface; break; }
            Log.Warn("Terrain " + spec.Id + ": " + reason + "; " + (fresh != null ? "regenerated from its VBID." : "no surface could be regenerated, smooth sphere."));
            return fresh;
        }
    }
}
