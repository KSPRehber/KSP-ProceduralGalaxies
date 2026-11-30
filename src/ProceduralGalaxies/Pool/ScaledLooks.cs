using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface;
using UnityEngine;

namespace ProceduralGalaxies.Pool
{
    /// <summary>
    /// Scaled-space looks of pool slots (docs/p3-plan.md step 5): generated colour and normal maps for solid bodies, built
    /// on worker threads after a system is applied and swapped in on the main thread when ready, so a system appears at
    /// once and its textures follow a moment later.
    /// <para>Rules from research 16 §2: textures go on <c>renderer.material</c> (the instance the fader already made),
    /// never a property block (MaterialSetDirection replaces it every frame); only our own textures are destroyed; Park
    /// puts the template's back.</para>
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class ScaledLooks : MonoBehaviour
    {
        private sealed class Job
        {
            public PoolSlot Slot;
            public Vbid Id;
            public TerrainField Field;
            public int Width;
            public AtmosphereLook Sky;
            public SurfaceTextureData Result;
            public Exception Error;
            public double WorkerMs;
        }

        /// <summary>The template material values a slot had before we changed it.</summary>
        private sealed class Baseline
        {
            public Texture MainTex, BumpMap, RimRamp;
            public float RimBlend = -1;
        }

        private sealed class Ours
        {
            public Texture2D Color, Normal, Rim;
        }

        private static readonly object Gate = new object();
        private static readonly List<Job> Finished = new List<Job>();
        private static readonly Dictionary<int, Baseline> Baselines = new Dictionary<int, Baseline>();
        private static readonly Dictionary<int, Ours> Applied = new Dictionary<int, Ours>();

        /// <summary>Textures applied this session and the main-thread milliseconds spent uploading them (dev status).</summary>
        public static int TexturesApplied { get; private set; }
        public static double UploadMs { get; private set; }
        public static double LastWorkerMs { get; private set; }

        private void Awake() => DontDestroyOnLoad(gameObject);

        /// <summary>Starts building the looks of <paramref name="slot"/>, now showing <paramref name="spec"/>. Main thread.</summary>
        internal static void Request(PoolSlot slot, KspBodySpec spec, TerrainField field)
        {
            if (field == null || slot?.Body?.scaledBody == null) return;
            var job = new Job
            {
                Slot = slot, Id = spec.Id, Field = field, Width = SurfaceTextures.WidthFor(spec.RadiusM), Sky = spec.Appearance?.Atmosphere,
            };
            Task.Run(() =>
            {
                var sw = Stopwatch.StartNew();
                try { job.Result = SurfaceTextures.Build(job.Field, job.Width); }
                catch (Exception e) { job.Error = e; }
                job.WorkerMs = sw.Elapsed.TotalMilliseconds;
                lock (Gate) Finished.Add(job);
            });
        }

        /// <summary>Puts the template's textures back and frees ours (slot parked). Main thread.</summary>
        internal static void Restore(PoolSlot slot)
        {
            int key = slot.Definition.Slot;
            Material m = MaterialOf(slot);
            if (m != null && Baselines.TryGetValue(key, out Baseline b))
            {
                if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", b.MainTex);
                if (m.HasProperty("_BumpMap")) m.SetTexture("_BumpMap", b.BumpMap);
                if (m.HasProperty("_rimColorRamp")) m.SetTexture("_rimColorRamp", b.RimRamp);
                if (b.RimBlend >= 0 && m.HasProperty("_rimBlend")) m.SetFloat("_rimBlend", b.RimBlend);
            }
            Free(key);
        }

        private void Update()
        {
            Job[] ready;
            lock (Gate)
            {
                if (Finished.Count == 0) return;
                ready = Finished.ToArray();
                Finished.Clear();
            }
            foreach (Job job in ready)
            {
                try { ApplyJob(job); }
                catch (Exception e) { Log.Error("Looks " + job.Slot.Definition.InternalName + ": applying textures failed: " + e); }
            }
        }

        private static void ApplyJob(Job job)
        {
            string name = job.Slot.Definition.InternalName;
            if (job.Error != null)
            {
                Log.Error("Looks " + name + " (" + job.Id + "): texture build failed: " + job.Error.Message);
                return;
            }
            if (!job.Id.Equals(job.Slot.CurrentId)) return; // re-skinned or parked meanwhile: stale result
            Material m = MaterialOf(job.Slot);
            if (m == null) return;
            var sw = Stopwatch.StartNew();
            int key = job.Slot.Definition.Slot;
            if (!Baselines.ContainsKey(key))
                Baselines[key] = new Baseline
                {
                    MainTex = m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") : null,
                    BumpMap = m.HasProperty("_BumpMap") ? m.GetTexture("_BumpMap") : null,
                    RimRamp = m.HasProperty("_rimColorRamp") ? m.GetTexture("_rimColorRamp") : null,
                    RimBlend = m.HasProperty("_rimBlend") ? m.GetFloat("_rimBlend") : -1,
                };
            Baseline baseline = Baselines[key];
            Free(key);

            SurfaceTextureData t = job.Result;
            var ours = new Ours
            {
                Color = Upload(t.Color, t.Width, t.Height, false, name + "_color"),
                Normal = Upload(t.Normal, t.Width, t.Height, true, name + "_normal"),
            };
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", ours.Color);
            if (m.HasProperty("_BumpMap")) m.SetTexture("_BumpMap", ours.Normal);
            if (m.HasProperty("_rimBlend"))
            {
                // Airless bodies keep the rim shader with no rim, as stock does for Eeloo (research 16 §1.1).
                if (job.Sky == null) m.SetFloat("_rimBlend", 0);
                else if (baseline.RimBlend >= 0) m.SetFloat("_rimBlend", baseline.RimBlend);
            }
            if (job.Sky != null && m.HasProperty("_rimColorRamp"))
            {
                ours.Rim = RimRamp(job.Sky.SkyColor, name);
                m.SetTexture("_rimColorRamp", ours.Rim);
            }
            Applied[key] = ours;
            double ms = sw.Elapsed.TotalMilliseconds;
            UploadMs += ms;
            LastWorkerMs = job.WorkerMs;
            TexturesApplied++;
            Log.Info("Looks " + name + " <- " + job.Id + ": " + t.Width + "x" + t.Height + " textures built in " +
                     job.WorkerMs.ToString("F0") + " ms (worker), uploaded in " + ms.ToString("F1") + " ms (main thread)");
        }

        private static Texture2D Upload(byte[] data, int w, int h, bool linear, string name)
        {
            var tex = new Texture2D(w, h, TextureFormat.DXT5, true, linear) { name = name, wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp };
            tex.LoadRawTextureData(data);
            tex.Apply(false, true); // upload and drop the CPU copy, as stock does for DDS files
            return tex;
        }

        /// <summary>The rim ramp: the sky colour at u = 0 fading to black by u = 0.6, as stock's ramps do (research 16 §2.2).</summary>
        private static Texture2D RimRamp(SurfaceColor sky, string name)
        {
            const int w = 256, h = 4;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = name + "_rim", wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[w * h];
            for (int x = 0; x < w; x++)
            {
                float f = Mathf.Clamp01(1f - x / (0.6f * w));
                var c = new Color32((byte)(sky.R * f * 255), (byte)(sky.G * f * 255), (byte)(sky.B * f * 255), 255);
                for (int y = 0; y < h; y++) px[y * w + x] = c;
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }

        private static Material MaterialOf(PoolSlot slot)
        {
            GameObject scaled = slot?.Body?.scaledBody;
            Renderer r = scaled != null ? scaled.GetComponent<Renderer>() : null;
            return r != null ? r.material : null;
        }

        private static void Free(int key)
        {
            if (!Applied.TryGetValue(key, out Ours ours)) return;
            if (ours.Color != null) Destroy(ours.Color);
            if (ours.Normal != null) Destroy(ours.Normal);
            if (ours.Rim != null) Destroy(ours.Rim);
            Applied.Remove(key);
        }
    }
}
