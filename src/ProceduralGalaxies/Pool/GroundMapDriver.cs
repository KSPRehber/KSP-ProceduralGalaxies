using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Surface;
using UnityEngine;

namespace ProceduralGalaxies.Pool
{
    /// <summary>
    /// The ground map in flight (texture plan step 3, docs/texture-plan.md §3.4 and §4): Core's <see cref="GroundMap"/> baked
    /// on workers around the active vessel, for the pool slot it is on, into three <c>Texture2DArray</c>s (colour with the
    /// strata height, normal, material weights; one slice per level) that the ground shader samples per pixel.
    /// <para>Windows follow the vessel (<see cref="GroundMapWindows"/>); each gained block is baked in strips of
    /// <see cref="GroundMapSettings.Stride"/> rows or columns, BC3-encoded on the worker and copied into its toroidal place
    /// (texel (i, j) at (i mod N, j mod N)) with <c>Graphics.CopyTexture</c>, a few strips a frame. A level is shown only where
    /// it holds the texels it should: after a move, the part its old and new windows share, until the gained strips are in.
    /// Levels the camera can use come first (texels about the pixel size at the camera's height, then coarser, then finer).
    /// The vertex colour and normal stay wherever no level is ready, so a cold start fades the map in.</para>
    /// <para>Only with our ground shader on the slot (Terrain Detail high or ultra). Main thread for Unity objects; workers
    /// use Core objects only, hold back while <see cref="ScaledLooks.Hold"/> is open, and their results are dropped when
    /// the body or the field changed meanwhile (a generation number).</para>
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public sealed class GroundMapDriver : MonoBehaviour
    {
        private const string ShaderName = "ProceduralGalaxies/TerrainPQS";
        /// <summary>Levels the shader knows (its uniform arrays).</summary>
        public const int MaxLevels = 8;

        internal static GroundMapDriver Instance { get; private set; }
        /// <summary>Dev switch: off shows the vertex look (for comparisons).</summary>
        internal static bool Enabled = true;
        internal static GroundMapSettings Settings = new GroundMapSettings(512, 8, 8, 2);
        /// <summary>Workers while a level the camera needs is missing, and afterwards (owner, 2026-12-06: up to three, then one).</summary>
        internal static int ColdWorkers = 3, SteadyWorkers = 1;
        /// <summary>Strips copied into the arrays per frame at most.</summary>
        internal static int UploadsPerFrame = 2;

        private sealed class Job
        {
            public int Generation;
            public GroundMapRect Rect;
            public int Priority;
            public byte[] Colour, Normal, Weights;
            public double BakeMs;
            public int Samples;
            public Exception Error;
        }

        // The slot's terrain mod, looked up once per PQS.
        private PQS modOwner;
        private PGTerrainMod mod;

        // The body shown, its field and the windows.
        private CelestialBody body;
        private PQS pqs;
        private TerrainField field;
        private GroundMapSettings settings;
        private GroundMapWindows windows;
        private int generation;
        private Texture2DArray colour, normal, weights;
        /// <summary>The body's strata colours by height above the plain (texture plan step 4); null without mesas.</summary>
        private Texture2D strata;
        private float strataTop;
        /// <summary>Entries in the strata table.</summary>
        private const int StrataEntries = 256;

        // Per level: the texels it holds and may show [iLo, iHi) x [jLo, jHi), strips still to come, fade-in 0-1.
        private readonly int[] lo = new int[MaxLevels * 2], hi = new int[MaxLevels * 2];
        private readonly int[] pending = new int[MaxLevels];
        private readonly float[] fade = new float[MaxLevels];
        private readonly Vector4[] rectsOut = new Vector4[MaxLevels], levelsOut = new Vector4[MaxLevels];

        private readonly List<Job> queue = new List<Job>();
        private readonly ConcurrentQueue<Job> done = new ConcurrentQueue<Job>();
        private int running;
        private readonly int[] inFlight = new int[MaxLevels];
        private int lastFace = -1;
        private readonly Dictionary<long, Texture2D> staging = new Dictionary<long, Texture2D>();

        // Readouts for the dev route.
        internal int StripsBaked, StripsUploaded, Rebuilds;
        internal double BakeMsTotal, UploadMsTotal, UploadMsMax, ColdStartS = -1;
        internal long SamplesTotal;
        private float coldStarted = -1;
        internal string Status = "off";

        private void Awake() => Instance = this;

        private void OnDestroy()
        {
            Off("scene");
            foreach (Texture2D t in staging.Values) if (t != null) Destroy(t);
            staging.Clear();
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            try
            {
                Tick();
            }
            catch (Exception e)
            {
                Log.Error("Ground map: " + e);
                Enabled = false;
                Off("error");
            }
        }

        private void Tick()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            CelestialBody b = v != null ? v.mainBody : null;
            PoolSlot slot = PoolRegistry.Find(b);
            PQS p = b != null ? b.pqsController : null;
            Material m = p != null ? p.surfaceMaterial : null;
            if (!Enabled || slot == null || slot.IsParked || p == null || !p.isActive || m == null || m.shader == null || m.shader.name != ShaderName)
            {
                Off(!Enabled ? "switched off" : slot == null ? "not a pool body" : "no ground shader or no live PQS");
                return;
            }
            if (p != modOwner)
            {
                mod = p.GetComponentInChildren<PGTerrainMod>(true);
                modOwner = p;
            }
            TerrainField f = mod != null ? mod.Field : null;
            if (f == null)
            {
                Off("no terrain field");
                return;
            }
            if (b != body || f != field || settings != Settings) Begin(b, p, f);

            // Keep the windows around the vessel (Core directions: latitude = asin(y), longitude = atan2(z, x)).
            double lat = v.latitude * Math.PI / 180, lon = v.longitude * Math.PI / 180;
            List<GroundMapRect> gained = windows.Update(Math.Cos(lat) * Math.Cos(lon), Math.Sin(lat), Math.Cos(lat) * Math.Sin(lon));
            if (windows.Face != lastFace)
            {
                // Another cube face: nothing held is on it. Start over in the same textures.
                if (lastFace >= 0) Forget();
                lastFace = windows.Face;
            }
            if (gained.Count > 0) Gain(gained);

            StartJobs(v);
            Upload();
            Publish(m);
        }

        // ------------------------------------------------------------------ windows and jobs

        private void Begin(CelestialBody b, PQS p, TerrainField f)
        {
            Off("restart");
            body = b;
            pqs = p;
            field = f;
            settings = Settings;
            if (settings.Levels > MaxLevels) throw new InvalidOperationException("At most " + MaxLevels + " ground map levels.");
            windows = new GroundMapWindows(settings, f.Spec.RadiusM);
            int n = settings.Size;
            colour = MakeArray(n, settings.Levels, "PG ground map colour");
            normal = MakeArray(n, settings.Levels, "PG ground map normal");
            weights = MakeArray(n, settings.Levels, "PG ground map weights");
            Shader.SetGlobalTexture("_PGMapColour", colour);
            Shader.SetGlobalTexture("_PGMapNormal", normal);
            Shader.SetGlobalTexture("_PGMapWeights", weights);
            // The strata table: the body's bed colours, one entry per 1/256 of its highest mesa (crisp beds, owner 2026-12-06).
            strataTop = (float)f.StrataTopM;
            if (strataTop > 0)
            {
                strata = new Texture2D(StrataEntries, 1, TextureFormat.RGBA32, true, true)
                {
                    name = "PG strata " + b.bodyName, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear,
                };
                // Level 0 from the table, the mips by Unity (the raw data would have to hold every mip).
                byte[] table = f.StrataTable(StrataEntries, strataTop / StrataEntries);
                var px = new Color32[StrataEntries];
                for (int i = 0; i < StrataEntries; i++) px[i] = new Color32(table[i * 4], table[i * 4 + 1], table[i * 4 + 2], 255);
                strata.SetPixels32(px);
                strata.Apply(true, true);
            }
            Shader.SetGlobalTexture("_PGStrataTex", strata != null ? (Texture)strata : Texture2D.grayTexture);
            Shader.SetGlobalFloat("_PGStrataTop", strataTop);
            Rebuilds++;
            coldStarted = Time.realtimeSinceStartup;
            ColdStartS = -1;
            Status = "baking";
            Log.Info("Ground map: " + b.bodyName + ", " + n + " texels, " + settings.TexelM + " m, " + settings.Levels + " levels");
        }

        private static Texture2DArray MakeArray(int n, int levels, string name)
        {
            var t = new Texture2DArray(n, n, levels, TextureFormat.DXT5, false, true)
            {
                name = name, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, anisoLevel = 0,
            };
            t.Apply(false, true);
            return t;
        }

        /// <summary>New blocks to bake: each level shrinks to what its old and new windows share until they are in.</summary>
        private void Gain(List<GroundMapRect> gained)
        {
            int n = settings.Size, stride = settings.Stride;
            var touched = new HashSet<int>();
            foreach (GroundMapRect r in gained) touched.Add(r.Level);
            foreach (int k in touched)
            {
                windows.Origin(k, out int i0, out int j0);
                // What the level may still show: its old valid texels inside the new window.
                lo[2 * k] = Math.Max(lo[2 * k], i0);
                lo[2 * k + 1] = Math.Max(lo[2 * k + 1], j0);
                hi[2 * k] = Math.Min(hi[2 * k], i0 + n);
                hi[2 * k + 1] = Math.Min(hi[2 * k + 1], j0 + n);
                // Jobs of this level for texels it no longer holds are stale: drop them.
                queue.RemoveAll(j => j.Rect.Level == k && !Overlaps(j.Rect, i0, j0, n));
            }
            foreach (GroundMapRect r in gained)
            {
                // Strips of Stride rows (wide blocks) or columns (tall blocks), whole 4 x 4 blocks either way.
                if (r.Width >= r.Height)
                    for (int j = 0; j < r.Height; j += stride)
                        Enqueue(new GroundMapRect(r.Face, r.Level, r.I0, r.J0 + j, r.Width, Math.Min(stride, r.Height - j)));
                else
                    for (int i = 0; i < r.Width; i += stride)
                        Enqueue(new GroundMapRect(r.Face, r.Level, r.I0 + i, r.J0, Math.Min(stride, r.Width - i), r.Height));
            }
            RecountPending();
        }

        private static bool Overlaps(GroundMapRect r, int i0, int j0, int n) =>
            r.I0 < i0 + n && r.I0 + r.Width > i0 && r.J0 < j0 + n && r.J0 + r.Height > j0;

        private void Enqueue(GroundMapRect r) => queue.Add(new Job { Generation = generation, Rect = r });

        private void RecountPending()
        {
            Array.Clear(pending, 0, pending.Length);
            foreach (Job j in queue) pending[j.Rect.Level]++;
        }

        /// <summary>The level whose texels are about a pixel at the camera's height: it and the coarser ones come first.</summary>
        private int NeededLevel()
        {
            Camera cam = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : null;
            double h = 100;
            if (cam != null && body != null)
            {
                // The camera's height over the ground under the vessel (good enough near it).
                double alt = body.GetAltitude(cam.transform.position);
                Vessel v = FlightGlobals.ActiveVessel;
                h = Math.Max(100, alt - (v != null ? Math.Max(0, v.terrainAltitude) : 0));
            }
            double pixel = h / 935; // metres per pixel looking down, 1080 rows, 60° field of view
            int k = (int)Math.Floor(Math.Log(Math.Max(1e-6, pixel / settings.TexelM), 2));
            return Math.Max(0, Math.Min(settings.Levels - 1, k));
        }

        private void StartJobs(Vessel v)
        {
            if (queue.Count == 0 || ScaledLooks.Holding) return;
            int need = NeededLevel();
            bool cold = false;
            for (int k = need; k < settings.Levels && !cold; k++) cold = pending[k] > 0;
            int max = cold ? ColdWorkers : SteadyWorkers;
            if (running >= max) return;
            // Order: the needed level, then coarser ones, then finer ones; within a level, nearest the vessel first.
            foreach (Job j in queue) j.Priority = Priority(j.Rect, need);
            queue.Sort((a, b) => a.Priority.CompareTo(b.Priority));
            while (running < max && queue.Count > 0)
            {
                Job job = queue[0];
                queue.RemoveAt(0);
                running++;
                inFlight[job.Rect.Level]++;
                TerrainField f = field;
                GroundMapSettings s = settings;
                Task.Run(() => Bake(job, f, s));
            }
        }

        private int Priority(GroundMapRect r, int need)
        {
            int k = r.Level;
            int order = k >= need ? k - need : settings.Levels + (need - k);
            windows.Origin(k, out int i0, out int j0);
            int n = settings.Size;
            double ci = i0 + n / 2.0, cj = j0 + n / 2.0;
            double di = Math.Max(0, Math.Max(r.I0 - ci, ci - (r.I0 + r.Width))), dj = Math.Max(0, Math.Max(r.J0 - cj, cj - (r.J0 + r.Height)));
            return order * 100_000 + (int)Math.Min(99_999, di + dj);
        }

        // Each worker thread's tile, and the encoded blocks, reused: a strip would otherwise leave about 0.5 MB of garbage,
        // and a fast pass bakes a dozen a second, enough for Mono to stop the game for collections (step 3, first try).
        [ThreadStatic] private static GroundMapTile workerTile;
        private static readonly ConcurrentBag<byte[]> BlockPool = new ConcurrentBag<byte[]>();

        private static byte[] RentBlocks(int length)
        {
            while (BlockPool.TryTake(out byte[] b)) if (b.Length == length) return b;
            return new byte[length];
        }

        private static void ReturnBlocks(Job job)
        {
            if (BlockPool.Count > 64) return;
            if (job.Colour != null) BlockPool.Add(job.Colour);
            if (job.Normal != null) BlockPool.Add(job.Normal);
            if (job.Weights != null) BlockPool.Add(job.Weights);
            job.Colour = job.Normal = job.Weights = null;
        }

        private void Bake(Job job, TerrainField f, GroundMapSettings s)
        {
            try
            {
                var sw = Stopwatch.StartNew();
                GroundMapTile t = workerTile = GroundMap.Bake(f, s, job.Rect, workerTile);
                int bytes = ProceduralGalaxies.Core.Imaging.Dxt.Level0Size(job.Rect.Width, job.Rect.Height, true);
                job.Colour = RentBlocks(bytes);
                job.Normal = RentBlocks(bytes);
                job.Weights = RentBlocks(bytes);
                t.Encode(job.Colour, job.Normal, job.Weights);
                job.Samples = t.Samples;
                job.BakeMs = sw.Elapsed.TotalMilliseconds;
            }
            catch (Exception e)
            {
                job.Error = e;
            }
            done.Enqueue(job);
        }

        // ------------------------------------------------------------------ uploads

        private void Upload()
        {
            int uploads = 0;
            while (uploads < UploadsPerFrame && done.TryDequeue(out Job job))
            {
                running--;
                if (job.Generation != generation || colour == null) continue;
                inFlight[job.Rect.Level]--;
                if (job.Error != null)
                {
                    Log.Error("Ground map: bake failed: " + job.Error);
                    continue;
                }
                GroundMapRect r = job.Rect;
                windows.Origin(r.Level, out int i0, out int j0);
                if (r.Face != windows.Face || !Overlaps(r, i0, j0, settings.Size)) continue; // the window left it meanwhile
                var sw = Stopwatch.StartNew();
                // Only the part inside the window: a texel outside it would land on another one's toroidal place.
                int ci0 = Math.Max(r.I0, i0), cj0 = Math.Max(r.J0, j0);
                int ci1 = Math.Min(r.I0 + r.Width, i0 + settings.Size), cj1 = Math.Min(r.J0 + r.Height, j0 + settings.Size);
                var clip = new GroundMapRect(r.Face, r.Level, ci0, cj0, ci1 - ci0, cj1 - cj0);
                CopyToroidal(job.Colour, colour, r, clip);
                CopyToroidal(job.Normal, normal, r, clip);
                CopyToroidal(job.Weights, weights, r, clip);
                ReturnBlocks(job);
                double ms = sw.Elapsed.TotalMilliseconds;
                UploadMsTotal += ms;
                UploadMsMax = Math.Max(UploadMsMax, ms);
                BakeMsTotal += job.BakeMs;
                SamplesTotal += job.Samples;
                StripsBaked++;
                StripsUploaded++;
                uploads++;
                RecountPending();
                int k = r.Level;
                if (pending[k] == 0 && inFlight[k] == 0)
                {
                    // Whole: the level shows its full window.
                    lo[2 * k] = i0;
                    lo[2 * k + 1] = j0;
                    hi[2 * k] = i0 + settings.Size;
                    hi[2 * k + 1] = j0 + settings.Size;
                }
            }
            // The level the camera needs being whole ends the cold start.
            if (coldStarted >= 0 && ColdStartS < 0)
            {
                int need = NeededLevel();
                if (hi[2 * need] > lo[2 * need] && fade[need] >= 1) ColdStartS = Time.realtimeSinceStartup - coldStarted;
            }
        }

        /// <summary>
        /// Copies the part <paramref name="c"/> of block <paramref name="r"/> (its BC3 blocks) into level r.Level of
        /// <paramref name="dst"/> at the texels' toroidal places, in up to four pieces where it wraps.
        /// </summary>
        private void CopyToroidal(byte[] blocks, Texture2DArray dst, GroundMapRect r, GroundMapRect c)
        {
            Texture2D src = Staging(r.Width, r.Height);
            src.LoadRawTextureData(blocks);
            src.Apply(false, false);
            int n = settings.Size;
            int sx = c.I0 - r.I0, sy = c.J0 - r.J0;
            int x0 = Mod(c.I0, n), y0 = Mod(c.J0, n);
            int w1 = Math.Min(c.Width, n - x0), h1 = Math.Min(c.Height, n - y0);
            Graphics.CopyTexture(src, 0, 0, sx, sy, w1, h1, dst, r.Level, 0, x0, y0);
            if (w1 < c.Width) Graphics.CopyTexture(src, 0, 0, sx + w1, sy, c.Width - w1, h1, dst, r.Level, 0, 0, y0);
            if (h1 < c.Height) Graphics.CopyTexture(src, 0, 0, sx, sy + h1, w1, c.Height - h1, dst, r.Level, 0, x0, 0);
            if (w1 < c.Width && h1 < c.Height) Graphics.CopyTexture(src, 0, 0, sx + w1, sy + h1, c.Width - w1, c.Height - h1, dst, r.Level, 0, 0, 0);
        }

        private static int Mod(int a, int n) => ((a % n) + n) % n;

        private Texture2D Staging(int w, int h)
        {
            long key = ((long)w << 32) | (uint)h;
            if (!staging.TryGetValue(key, out Texture2D t) || t == null)
            {
                t = new Texture2D(w, h, TextureFormat.DXT5, false, true) { name = "PG ground map staging " + w + "x" + h };
                staging[key] = t;
            }
            return t;
        }

        // ------------------------------------------------------------------ shader values

        private void Publish(Material m)
        {
            float dt = Time.unscaledDeltaTime;
            bool any = false;
            for (int k = 0; k < MaxLevels; k++)
            {
                bool valid = k < settings.Levels && hi[2 * k] > lo[2 * k] && hi[2 * k + 1] > lo[2 * k + 1];
                fade[k] = valid ? Math.Min(1, fade[k] + dt * 2) : 0;
                any |= valid;
                rectsOut[k] = valid ? new Vector4(lo[2 * k], lo[2 * k + 1], hi[2 * k], hi[2 * k + 1]) : Vector4.zero;
                levelsOut[k] = new Vector4(k < settings.Levels ? (float)GroundMap.TexelFace(settings, field.Spec.RadiusM, k) : 1, fade[k], 0, 0);
            }
            GroundMap.Basis(windows.Face < 0 ? 0 : windows.Face, out double nx, out double ny, out double nz, out double ux, out double uy, out double uz,
                out double vx, out double vy, out double vz);
            Shader.SetGlobalVector("_PGMapFaceN", new Vector4((float)nx, (float)ny, (float)nz, 0));
            Shader.SetGlobalVector("_PGMapFaceU", new Vector4((float)ux, (float)uy, (float)uz, 0));
            Shader.SetGlobalVector("_PGMapFaceV", new Vector4((float)vx, (float)vy, (float)vz, 0));
            Shader.SetGlobalVectorArray("_PGMapRect", rectsOut);
            Shader.SetGlobalVectorArray("_PGMapLevel", levelsOut);
            Shader.SetGlobalFloat("_PGMapSize", settings.Size);
            Shader.SetGlobalFloat("_PGMapLevels", settings.Levels);
            Shader.SetGlobalFloat("_PGMapTexelM0", (float)settings.TexelM);
            Shader.SetGlobalFloat("_PGMapStrataScale", Math.Max(1f, (float)field.StrataTopM));
            if (m.HasProperty("_PGMapOn")) m.SetFloat("_PGMapOn", any ? 1 : 0);
            Status = queue.Count > 0 || running > 0 ? "baking" : "ready";
        }

        // ------------------------------------------------------------------ off

        private void Off(string why)
        {
            if (body == null && colour == null)
            {
                Status = why;
                return;
            }
            Forget();
            lastFace = -1;
            if (pqs != null && pqs.surfaceMaterial != null && pqs.surfaceMaterial.HasProperty("_PGMapOn")) pqs.surfaceMaterial.SetFloat("_PGMapOn", 0);
            if (colour != null) Destroy(colour);
            if (normal != null) Destroy(normal);
            if (weights != null) Destroy(weights);
            if (strata != null) Destroy(strata);
            colour = normal = weights = null;
            strata = null;
            strataTop = 0;
            Shader.SetGlobalFloat("_PGStrataTop", 0);
            body = null;
            pqs = null;
            field = null;
            windows = null;
            Status = why;
        }

        /// <summary>Drops every queued and running job and every level's valid texels (the textures stay).</summary>
        private void Forget()
        {
            generation++;
            queue.Clear();
            Array.Clear(pending, 0, pending.Length);
            Array.Clear(inFlight, 0, inFlight.Length);
            Array.Clear(fade, 0, fade.Length);
            Array.Clear(lo, 0, lo.Length);
            Array.Clear(hi, 0, hi.Length);
        }

        /// <summary>Readouts for the dev route (main thread).</summary>
        internal Dictionary<string, object> Readout()
        {
            var levels = new List<object>();
            if (settings != null)
                for (int k = 0; k < settings.Levels; k++)
                {
                    int i0 = 0, j0 = 0;
                    windows?.Origin(k, out i0, out j0);
                    levels.Add(new Dictionary<string, object>
                    {
                        { "level", k }, { "texelM", settings.TexelM * (1 << k) }, { "origin", new[] { i0, j0 } },
                        { "valid", new[] { lo[2 * k], lo[2 * k + 1], hi[2 * k], hi[2 * k + 1] } }, { "pending", pending[k] }, { "fade", fade[k] },
                    });
                }
            return new Dictionary<string, object>
            {
                { "enabled", Enabled }, { "status", Status }, { "body", body != null ? body.bodyName : null },
                { "face", windows != null ? windows.Face : -1 }, { "size", settings?.Size ?? Settings.Size },
                { "texelM", settings?.TexelM ?? Settings.TexelM }, { "levelCount", settings?.Levels ?? Settings.Levels },
                { "supersampleFromLevel", settings?.SupersampleFromLevel ?? Settings.SupersampleFromLevel },
                { "queued", queue.Count }, { "running", running }, { "neededLevel", settings != null && body != null ? NeededLevel() : -1 },
                { "stripsUploaded", StripsUploaded }, { "bakeMsMean", StripsBaked > 0 ? BakeMsTotal / StripsBaked : 0 },
                { "samplesTotal", SamplesTotal }, { "uploadMsMean", StripsUploaded > 0 ? UploadMsTotal / StripsUploaded : 0 },
                { "uploadMsMax", UploadMsMax }, { "coldStartS", ColdStartS }, { "rebuilds", Rebuilds },
                { "vramMB", settings != null ? 3.0 * settings.Size * settings.Size * settings.Levels / (1 << 20) : 0 }, { "levels", levels },
            };
        }

        internal void ResetStats()
        {
            StripsBaked = StripsUploaded = 0;
            BakeMsTotal = UploadMsTotal = UploadMsMax = 0;
            SamplesTotal = 0;
        }
    }
}
