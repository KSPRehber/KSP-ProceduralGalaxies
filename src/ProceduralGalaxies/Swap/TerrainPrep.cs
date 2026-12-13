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
            public float Median, Max; // of the vertices' lengths: the cloud shells' size (BodyReskinner.ShellRadii)
        }

        private static void Shape(Job j, Vector3[] dirs)
        {
            j.Vertices = ScaledVertices(j.Field, j.Spec.RadiusM, dirs);
            BodyReskinner.LengthStats(j.Vertices, out j.Median, out j.Max);
        }

        /// <summary>
        /// The last system generated again to repair a body's surface. One at a time is enough: repairs happen when an old
        /// save's system is applied. <see cref="Prepare"/> keeps one for the main thread; each <see cref="PrepareAsync"/> worker
        /// has its own, so a worker never shares it with an apply on the main thread.
        /// </summary>
        private sealed class RegenCache
        {
            public Vbid For;
            public SystemPin Pin;
            public MaterializeSpec Spec;
        }

        private static readonly RegenCache MainCache = new RegenCache();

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
                    SurfaceSpec surface = scenario != null ? SurfaceFor(scenario.DensityPerMille, system.SystemId, system.MapperVersion, a.Spec, MainCache) : StoredSurface(a.Spec);
                    if (surface != null)
                    {
                        try { job.Field = new TerrainField(surface); Diagnostics.LeakWatch.Track(job.Field, "terrain.field"); }
                        catch (Exception e) { Log.Error("Terrain " + a.Spec.Id + ": field could not be built (" + e.Message + "); smooth sphere."); }
                    }
                }
                jobs.Add(job);
            }
            double setupMs = sw.Elapsed.TotalMilliseconds;

            var meshJobs = jobs.FindAll(j => j.Field != null && dirs != null);
            try
            {
                Parallel.ForEach(meshJobs, j => Shape(j, dirs));
            }
            catch (AggregateException e)
            {
                Log.Error("Terrain: scaled mesh jobs failed (" + e.InnerException?.Message + "); those bodies get smooth scaled meshes.");
            }
            foreach (Job j in jobs) reskinner.PrepareTerrain(j.Slot, j.Field, j.Vertices, j.Median, j.Max);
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

        /// <summary>The body's stored surface when this build can use it, else null (no scenario to repair it from).</summary>
        private static SurfaceSpec StoredSurface(KspBodySpec spec)
        {
            SurfaceSpec stored = spec.Appearance?.Surface;
            return stored != null && stored.IsValid(out _) ? stored : null;
        }

        /// <summary>
        /// The body's stored surface, or one generated again from its VBID when the stored one is missing or unusable: with
        /// today's terrain rules and the mapping rules the system was stored with (<paramref name="mapperVersion"/>, surface
        /// features W3). Pure Core work: safe on a worker that passes its own <paramref name="cache"/>.
        /// </summary>
        private static SurfaceSpec SurfaceFor(int densityPerMille, Vbid systemId, int mapperVersion, KspBodySpec spec, RegenCache cache)
        {
            SurfaceSpec stored = spec.Appearance?.Surface;
            string reason;
            if (stored == null) reason = "no stored surface (saved before P3)";
            else if (stored.IsValid(out string why)) return stored;
            else reason = "stored surface unusable: " + why;

            SystemPin pin = new SystemPin(SurfaceGenerator.Version, mapperVersion).OrCurrent();
            if (!systemId.Equals(cache.For) || cache.Pin.MapperVersion != pin.MapperVersion || cache.Pin.SurfaceVersion != pin.SurfaceVersion)
            {
                cache.Spec = TestSystems.Regenerate(systemId, densityPerMille, pin);
                cache.For = systemId;
                cache.Pin = pin;
            }
            SurfaceSpec fresh = null;
            if (cache.Spec != null)
                foreach (KspBodySpec b in cache.Spec.Bodies)
                    if (b.Id.Equals(spec.Id)) { fresh = b.Appearance?.Surface; break; }
            Log.Warn("Terrain " + spec.Id + ": " + reason + "; " + (fresh != null ? "regenerated from its VBID." : "no surface could be regenerated, smooth sphere."));
            return fresh;
        }

        // ------------------------------------------------------------------ the split load's preparation (double pool step 7)

        /// <summary>
        /// <see cref="Prepare"/> for the split load (double pool step 7, <see cref="SplitLoad"/>): the slots and the reference
        /// directions are read on the main thread, then the surfaces, terrain fields and scaled-mesh vertices are built on a
        /// worker (pure Core work and arithmetic; <see cref="Prepare"/> blocks the main thread for them, 75-90 ms in the
        /// KSP.log of 2026-12-06). Each slot's results are handed to the reskinner just before that slot's apply
        /// (<see cref="Pending.HandOver"/>), so a load that stops early leaves nothing behind for a later apply of the same slot.
        /// Main thread.
        /// </summary>
        internal static Pending PrepareAsync(GalaxyScenario scenario, MaterializedSystem system, BodyReskinner reskinner) =>
            new Pending(scenario, system, reskinner);

        /// <summary>A running <see cref="PrepareAsync"/>.</summary>
        internal sealed class Pending
        {
            private readonly Dictionary<int, Job> bySlot = new Dictionary<int, Job>();
            private readonly BodyReskinner reskinner;
            private readonly Task task;
            private readonly Stopwatch wall = Stopwatch.StartNew();
            private readonly Vbid systemId;
            private readonly int mapperVersion;
            private double fieldsMs;
            private int surfaces;
            private bool logged;

            internal Pending(GalaxyScenario scenario, MaterializedSystem system, BodyReskinner reskinner)
            {
                this.reskinner = reskinner;
                systemId = system.SystemId;
                mapperVersion = system.MapperVersion;
                Vector3[] dirs = reskinner.ReferenceDirections();
                int density = scenario != null ? scenario.DensityPerMille : 1000;
                bool repair = scenario != null;
                var jobs = new List<Job>();
                foreach (SlotAssignment a in system.Bodies)
                {
                    PoolSlot slot = PoolRegistry.Get(a.Slot);
                    if (slot == null) continue;
                    var job = new Job { Slot = slot, Spec = a.Spec };
                    jobs.Add(job);
                    bySlot[a.Slot] = job;
                }
                task = Task.Run(() => Build(jobs, dirs, density, repair));
            }

            /// <summary>The worker has finished (or failed).</summary>
            internal bool IsDone => task.IsCompleted;

            /// <summary>Why the worker failed, or null. Every body is then a smooth sphere, as after a failed <see cref="Prepare"/>.</summary>
            internal string Failure => task.IsFaulted ? task.Exception?.GetBaseException().Message ?? "failed" : task.IsCanceled ? "cancelled" : null;

            /// <summary>Wall time from the start to the first look after the worker's end (ms).</summary>
            internal double WallMs { get; private set; }

            private void Build(List<Job> jobs, Vector3[] dirs, int density, bool repair)
            {
                var sw = Stopwatch.StartNew();
                var cache = new RegenCache();
                foreach (Job job in jobs)
                {
                    if (!job.Spec.HasSolidSurface || job.Spec.IsStar) continue;
                    SurfaceSpec surface = repair ? SurfaceFor(density, systemId, mapperVersion, job.Spec, cache) : StoredSurface(job.Spec);
                    if (surface == null) continue;
                    try { job.Field = new TerrainField(surface); }
                    catch (Exception e) { Log.Error("Terrain " + job.Spec.Id + ": field could not be built (" + e.Message + "); smooth sphere."); }
                }
                fieldsMs = sw.Elapsed.TotalMilliseconds;
                var meshJobs = jobs.FindAll(j => j.Field != null && dirs != null);
                surfaces = meshJobs.Count;
                try
                {
                    Parallel.ForEach(meshJobs, j => Shape(j, dirs));
                }
                catch (AggregateException e)
                {
                    Log.Error("Terrain: scaled mesh jobs failed (" + e.InnerException?.Message + "); those bodies get smooth scaled meshes.");
                }
            }

            /// <summary>
            /// Hands <paramref name="slot"/>'s field and vertices to the reskinner for its next apply (main thread, once the worker
            /// is done). Nothing when the worker failed: the apply then makes a smooth sphere and says so.
            /// </summary>
            internal void HandOver(PoolSlot slot)
            {
                if (!IsDone) throw new InvalidOperationException("Terrain for " + systemId + " is still being prepared.");
                LogOnce();
                if (Failure != null || slot == null || !bySlot.TryGetValue(slot.Definition.Slot, out Job job)) return;
                if (job.Field != null) Diagnostics.LeakWatch.Track(job.Field, "terrain.field");
                reskinner.PrepareTerrain(slot, job.Field, job.Vertices, job.Median, job.Max);
            }

            /// <summary>Logs the outcome once (main thread, once the worker is done).</summary>
            internal void LogOnce()
            {
                if (logged || !IsDone) return;
                logged = true;
                WallMs = wall.Elapsed.TotalMilliseconds;
                if (Failure != null)
                    Log.Error("Skin [split load] terrain preparation for " + systemId + " failed; surfaces will be smooth: " + Failure);
                else
                    Log.Info("Terrain: prepared " + surfaces + " surfaces for " + systemId + " on a worker in " + WallMs.ToString("F0") +
                             " ms (fields " + fieldsMs.ToString("F0") + " ms, scaled meshes on workers)");
            }
        }
    }
}
