using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Systems;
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
            // Giants
            public bool Giant, GasShader;
            public BodyKind Kind;
            public double TemperatureK;
            public GiantLookData GiantResult;
            public byte[] BakedBands; // DXT1 colour map for the low-quality material (no gas giant shader)
            // Close-ups (step 7b): a wider colour map only, for the body that fills the view
            public bool CloseUp;
            public SurfaceSpec Surface;
            // Lava glow from afar (step 9): R8 with mips, GlowWidth × GlowWidth / 2, or null
            public byte[] GlowMap;
            public int GlowWidth;
            // Our own clouds (looks phase B4): the layer, and its cover map (R8 with mips, CloudWidth × CloudWidth / 2)
            public CloudLook Clouds;
            public byte[] CloudMap;
            public int CloudWidth;
            public bool NeedTypes;  // EVE's volumetric build gets a cloud-type map too
            public byte[] CloudTypes;
            // Full-cover kinds (looks B4, version 2): the deck's shade map and the streak layer's cover map, for 2D drawing.
            public byte[] CloudShade, CloudUpper;
            public Exception Error;
            public double WorkerMs;
            /// <summary>Not built: its slot showed another body when its turn came (<see cref="MaxWorkers"/>).</summary>
            public bool Skipped;
            /// <summary>Its maps are applied; its cloud layer comes in a frame of its own (<see cref="AppliesPerFrame"/>).</summary>
            public bool CloudsPending;
        }

        /// <summary>The template material values a slot had before we changed them, by property name.</summary>
        private sealed class Baseline
        {
            public readonly Dictionary<string, Texture> Textures = new Dictionary<string, Texture>();
            public readonly Dictionary<string, float> Floats = new Dictionary<string, float>();
        }

        private static readonly string[] TextureProps =
            { "_MainTex", "_BumpMap", "_rimColorRamp", "_CloudPatternTexture", "_CloudColorMap", "_CloudColorMap2", "_DetailCloudColorMap" };

        private static readonly string[] FloatProps = { "_rimBlend" };

        private static readonly string[] StarColorProps = { "_EmitColor0", "_EmitColor1", "_RimColor", "_SunspotColor" };

        /// <summary>Kerbol's blackbody colour: star colours are scaled from the Sun template's by (star colour / Kerbol's).</summary>
        private const double KerbolTemperatureK = 5772;

        /// <summary>Star slots: template colours of the surface material and the coronas, kept to restore and to scale from.</summary>
        private sealed class StarBaseline
        {
            public readonly Dictionary<string, Color> Surface = new Dictionary<string, Color>();
            public readonly List<KeyValuePair<Material, Color>> Coronas = new List<KeyValuePair<Material, Color>>();
            // The coronas' meshes: stock's, and our copy whose vertex colours carry the tint (see RecolorStar).
            public readonly List<KeyValuePair<MeshFilter, Mesh>> CoronaMeshes = new List<KeyValuePair<MeshFilter, Mesh>>();
            public readonly List<Mesh> OurCoronaMeshes = new List<Mesh>();
        }

        private static readonly Dictionary<int, StarBaseline> StarBaselines = new Dictionary<int, StarBaseline>();

        private sealed class Ours
        {
            public readonly List<Texture2D> Textures = new List<Texture2D>();
            // The surface maps and whose they are, for the ground's far field (texture plan step 5, FarMaps).
            public Vbid Id;
            public Texture2D Color, Normal;
            // The rim ramp's colour (its u = 0 end), black without a rim.
            public Color Rim;
        }

        private static readonly object Gate = new object();
        private static readonly List<Job> Finished = new List<Job>();
        private static readonly Dictionary<int, Baseline> Baselines = new Dictionary<int, Baseline>();
        private static readonly Dictionary<int, Ours> Applied = new Dictionary<int, Ours>();

        /// <summary>Textures applied this session and the main-thread milliseconds spent uploading them (dev status).</summary>
        public static int TexturesApplied { get; private set; }
        public static double UploadMs { get; private set; }
        public static double LastWorkerMs { get; private set; }

        /// <summary>Giant slots: the stock switcher's materials per graphics quality, kept when P3 removes it.</summary>
        private static readonly Dictionary<int, MaterialBasedOnGraphicsSetting.MaterialSwapInformation> GiantQualityMaterials =
            new Dictionary<int, MaterialBasedOnGraphicsSetting.MaterialSwapInformation>();

        private void Awake()
        {
            DontDestroyOnLoad(gameObject);
            GameEvents.OnGameSettingsApplied.Add(OnGameSettingsApplied);
        }

        private void OnDestroy() => GameEvents.OnGameSettingsApplied.Remove(OnGameSettingsApplied);

        /// <summary>
        /// Keeps the materials of a giant slot's <c>MaterialBasedOnGraphicsSetting</c> before it is removed (P3: it would
        /// drop our textures), so a graphics-quality change can still swap the material. Main thread.
        /// </summary>
        internal static void RegisterGiantMaterials(int slot, MaterialBasedOnGraphicsSetting switcher)
        {
            if (switcher != null && switcher.materialSwaps != null && switcher.materialSwaps.Count > 0)
                GiantQualityMaterials[slot] = switcher.materialSwaps[0];
        }

        /// <summary>
        /// Stock's rule (<c>MaterialBasedOnGraphicsSetting.ApplyMaterials</c>, SETTINGS scene only): the best material the
        /// terrain-quality setting allows. On a change, the giant gets the new material and its bands are built again.
        /// </summary>
        private void OnGameSettingsApplied()
        {
            if (HighLogic.LoadedScene != GameScenes.SETTINGS) return;
            foreach (var kv in GiantQualityMaterials)
            {
                PoolSlot slot = PoolRegistry.Get(kv.Key);
                Renderer r = slot?.Body?.scaledBody != null ? slot.Body.scaledBody.GetComponent<Renderer>() : null;
                Material want = ForQuality(kv.Value);
                if (r == null || want == null || (r.sharedMaterial != null && r.sharedMaterial.shader == want.shader)) continue;
                Restore(slot);
                Baselines.Remove(kv.Key);
                r.sharedMaterial = want;
                Log.Info("Looks " + slot.Definition.InternalName + ": material " + want.name + " for terrain quality " + GameSettings.TERRAIN_SHADER_QUALITY);
                KspBodySpec spec = SpecOf(kv.Key); // from the slot's own group: giants of both loaded systems are rebuilt
                if (spec != null && slot.CurrentId != null) RequestGiant(slot, spec);
            }
        }

        private static Material ForQuality(MaterialBasedOnGraphicsSetting.MaterialSwapInformation m)
        {
            int q = GameSettings.TERRAIN_SHADER_QUALITY;
            if (q >= 3 && m.ultraQualityMaterial != null) return m.ultraQualityMaterial;
            if (q >= 2 && m.highQualityMaterial != null) return m.highQualityMaterial;
            if (q >= 1 && m.mediumQualityMaterial != null) return m.mediumQualityMaterial;
            return m.lowQualityMaterial;
        }

        /// <summary>Starts building the looks of <paramref name="slot"/>, now showing <paramref name="spec"/>. Main thread.</summary>
        internal static void Request(PoolSlot slot, KspBodySpec spec, TerrainField field)
        {
            Compat.ScattererAtmo.Set(slot, spec); // at once: Scatterer drops a body whose node is missing when it loads
            if (field == null || slot?.Body?.scaledBody == null) return;
            var job = new Job
            {
                Slot = slot, Id = spec.Id, Field = field, Width = SurfaceTextures.WidthFor(spec.RadiusM), Sky = spec.Appearance?.Atmosphere,
                Clouds = CloudLook.For(spec), // drawn by us or handed to EVE
            };
            job.NeedTypes = job.Clouds != null && Compat.EveClouds.WantsVolume(job.Clouds.Kind);
            Run(job);
        }

        /// <summary>Starts building the bands of giant slot <paramref name="slot"/>, now showing <paramref name="spec"/>. Main thread.</summary>
        internal static void RequestGiant(PoolSlot slot, KspBodySpec spec)
        {
            Compat.ScattererAtmo.Set(slot, spec);
            if (slot?.Body?.scaledBody == null || spec.BodyKind == null) return;
            Material m = MaterialOf(slot);
            var job = new Job
            {
                Slot = slot, Id = spec.Id, Giant = true, Kind = spec.BodyKind.Value, Sky = spec.Appearance?.Atmosphere,
                TemperatureK = spec.Atmosphere?.TemperatureSeaLevelK ?? 150,
                GasShader = m != null && m.shader != null && m.shader.name == "Terrain/Gas Giant",
            };
            Run(job);
        }

        private static int holdDepth;
        private static readonly List<Job> Held = new List<Job>();

        /// <summary>True while a <see cref="Hold"/> scope is open: other worker jobs (the ground map) wait too.</summary>
        internal static bool Holding => holdDepth > 0;

        /// <summary>
        /// Queues texture jobs until the returned scope is disposed, then starts them (<see cref="MaxWorkers"/> at a time):
        /// while a system is applied the workers' large allocations would set off garbage collections that stall the main thread
        /// mid-apply. Main thread.
        /// </summary>
        internal static IDisposable Hold()
        {
            holdDepth++;
            return new HoldScope();
        }

        private sealed class HoldScope : IDisposable
        {
            private bool disposed;

            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                if (--holdDepth > 0) return;
                Job[] jobs = Held.ToArray();
                Held.Clear();
                foreach (Job job in jobs) Run(job);
            }
        }

        /// <summary>
        /// Texture jobs built at the same time; more wait their turn, in order (double pool step 7). Each job already spreads
        /// its rows over every core, so running all of a system's 10-30 jobs at once only multiplied the memory they hold and
        /// how fast they allocate it (30-50 MB each for a 2048-wide body): KSP's incremental collector (boot.config
        /// <c>gc-max-time-slice=3</c>) cannot keep up with that and stops every thread for a full collection, 50-220 ms with
        /// KSP's heap, which landed in the frame the jobs started (measured in game, 2026-12-06). Close-ups never wait.
        /// 0: no limit (as before). Dev: POST /split-load {textureWorkers}.
        /// </summary>
        internal static int MaxWorkers = 2;

        /// <summary>
        /// Pieces of finished jobs applied per frame, in order: a job's maps, then its cloud layer in a later frame. 0: every
        /// finished job at once, clouds with their maps (as before). One job's upload was 1-57 ms (the maps up to 11 ms, a deck's
        /// two cloud shells the rest), several in one frame passed 100 ms (measured in game, 2026-12-06). Dev: POST /split-load
        /// {texturesPerFrame}.
        /// </summary>
        internal static int AppliesPerFrame = 1;

        /// <summary>
        /// Samples per axis and texel of the surface maps (texture plan step 5): 2 box-filters each texel from 2 × 2 samples, so
        /// a texel is the mean of the ground it covers and the ground shader's far field (<see cref="FarMaps"/>) hands over to
        /// the same colours; 1 takes the texel's centre, as before. Four times the samples: the everyday maps took 0.3-0.8 s on
        /// a worker in game before (Mono). Dev: POST /tex/far {subsamples, closeUpSubsamples}.
        /// </summary>
        internal static int Subsamples = 2;

        /// <summary>The same for the 4096-wide close-up colour map (0.7-0.9 s in game with one sample a texel).</summary>
        internal static int CloseUpSubsamples = 2;

        private static int running;
        private static readonly Queue<Job> Waiting = new Queue<Job>();

        /// <summary>Dev readout: jobs building now, waiting to build, and built but not yet applied.</summary>
        internal static int RunningJobs { get { lock (Gate) return running; } }
        internal static int WaitingJobs { get { lock (Gate) return Waiting.Count; } }
        internal static int FinishedJobs { get { lock (Gate) return Finished.Count; } }

        private static void Run(Job job)
        {
            if (holdDepth > 0)
            {
                Held.Add(job);
                return;
            }
            lock (Gate)
            {
                if (!job.CloseUp && MaxWorkers > 0 && running >= MaxWorkers)
                {
                    Waiting.Enqueue(job);
                    return;
                }
                running++;
            }
            Start(job);
        }

        /// <summary>Builds <paramref name="job"/> on a worker, then starts the next waiting job (<see cref="MaxWorkers"/>).</summary>
        private static void Start(Job job)
        {
            Task.Run(() =>
            {
                var sw = Stopwatch.StartNew();
                try
                {
                    // Re-skinned or parked while it waited: its result would be dropped at the apply, so do not build it. A plain
                    // read of the slot's id from a worker: at worst a stale job is built, as before.
                    if (!job.CloseUp && !job.Id.Equals(job.Slot.CurrentId)) job.Skipped = true;
                    else if (!job.Giant)
                    {
                        TerrainField f = job.Field ?? new TerrainField(job.Surface);
                        job.Result = SurfaceTextures.Build(f, job.Width, normals: !job.CloseUp, subsamples: job.CloseUp ? CloseUpSubsamples : Subsamples);
                        if (!job.CloseUp && f.Spec.Glows)
                        {
                            job.GlowWidth = Math.Max(512, job.Width / 2);
                            job.GlowMap = SurfaceTextures.BuildGlow(f, job.GlowWidth);
                        }
                        if (!job.CloseUp && job.Clouds != null)
                        {
                            job.CloudWidth = job.Width;
                            job.CloudMap = CloudLook.Build(job.Clouds, job.CloudWidth);
                            if (job.NeedTypes) job.CloudTypes = CloudLook.BuildTypes(job.Clouds, job.CloudWidth);
                            if (job.Clouds.FullCover)
                            {
                                job.CloudShade = CloudLook.BuildShade(job.Clouds, job.CloudWidth);
                                if (job.Clouds.Upper != null) job.CloudUpper = CloudLook.Build(job.Clouds.Upper, job.CloudWidth);
                            }
                        }
                    }
                    else
                    {
                        job.GiantResult = GiantLook.Build(job.Id, job.Kind, job.TemperatureK, job.CloseUp ? job.Width : GiantLook.BaseWidth);
                        if (!job.GasShader) job.BakedBands = BakeBands(job.GiantResult);
                    }
                }
                catch (Exception e) { job.Error = e; }
                job.WorkerMs = sw.Elapsed.TotalMilliseconds;
                Diagnostics.LeakWatch.Track(job, job.CloseUp ? "scaled.closeUpJob" : "scaled.job");
                Diagnostics.LeakWatch.Track(job.Result, "scaled.surfaceData");
                Diagnostics.LeakWatch.Track(job.GiantResult, "scaled.giantData");
                Diagnostics.LeakWatch.Track(job.GlowMap, "scaled.glowMap");
                Diagnostics.LeakWatch.Track(job.CloudMap, "scaled.cloudMap");
                Diagnostics.LeakWatch.Track(job.CloudTypes, "scaled.cloudTypes");
                Diagnostics.LeakWatch.Track(job.BakedBands, "scaled.bakedBands");
                Job next = null;
                lock (Gate)
                {
                    Finished.Add(job);
                    running--;
                    if (Waiting.Count > 0 && (MaxWorkers <= 0 || running < MaxWorkers))
                    {
                        next = Waiting.Dequeue();
                        running++;
                    }
                }
                if (next != null) Start(next);
            });
        }

        /// <summary>The bands coloured through the first ramp, for materials that cannot read the pattern (graphics quality 0).</summary>
        internal static byte[] BakeBands(GiantLookData g)
        {
            var rgba = new byte[g.Width * g.Height * 4];
            byte[] ramp = g.Ramps[0];
            for (int k = 0; k < g.Pattern.Length; k++)
            {
                int y = g.Pattern[k] * (GiantLook.RampHeight - 1) / 255;
                int p = y * 2 * 4;
                rgba[k * 4] = ramp[p];
                rgba[k * 4 + 1] = ramp[p + 1];
                rgba[k * 4 + 2] = ramp[p + 2];
                rgba[k * 4 + 3] = 40; // little gloss
            }
            return Core.Imaging.Dxt.EncodeWithMips(rgba, g.Width, g.Height, false);
        }

        /// <summary>
        /// Colours a star slot (ProxyStar or companion) after its temperature: the surface material's emission, rim and
        /// sunspot colours and the coronas' tint are the Sun template's, scaled per channel by this star's blackbody colour
        /// over Kerbol's (research 16 §6), so a Kerbol-hot star looks exactly like Kerbol. The disk takes the ratio softened
        /// (^<see cref="DiskTintPower"/>: the template is already orange, and the full ratio turned a 3 900 K star salmon-red)
        /// and the coronas strengthened (^<see cref="CoronaTintPower"/>: their texture is pale yellow and drawn additively, so
        /// the plain ratio left them yellow-white around a red disk; owner, 2026-12-05). Coronas dim for brown dwarfs and
        /// vanish for stellar remnants; a black hole's disk is black. Main thread.
        /// </summary>
        internal static void RecolorStar(PoolSlot slot, KspBodySpec spec)
        {
            if (spec.Star == null || slot?.Body?.scaledBody == null) return;
            GameObject scaled = slot.Body.scaledBody;
            Material m = MaterialOf(slot);
            int key = slot.Definition.Slot;
            if (!StarBaselines.TryGetValue(key, out StarBaseline b))
            {
                b = new StarBaseline();
                if (m != null)
                    foreach (string prop in StarColorProps) if (m.HasProperty(prop)) b.Surface[prop] = m.GetColor(prop);
                foreach (Renderer r in scaled.GetComponentsInChildren<Renderer>(true))
                {
                    if (r.gameObject == scaled) continue;
                    if (r.material.HasProperty("_TintColor")) b.Coronas.Add(new KeyValuePair<Material, Color>(r.material, r.material.GetColor("_TintColor")));
                }
                StarBaselines[key] = b;
            }
            if (b.OurCoronaMeshes.Count == 0)
                foreach (Renderer r in scaled.GetComponentsInChildren<Renderer>(true))
                {
                    // Stock's coronas use Particles/Additive (Soft), which has no colour property: texture × vertex colour. So
                    // each star slot gets its own copy of the corona mesh (again after a park), and the tint goes into its
                    // vertex colours.
                    MeshFilter f = r.gameObject != scaled ? r.GetComponent<MeshFilter>() : null;
                    if (f == null || f.sharedMesh == null || r.sharedMaterial == null || r.sharedMaterial.shader == null ||
                        r.sharedMaterial.shader.name.IndexOf("Particles", StringComparison.Ordinal) < 0) continue;
                    b.CoronaMeshes.Add(new KeyValuePair<MeshFilter, Mesh>(f, f.sharedMesh));
                    Mesh copy = UnityEngine.Object.Instantiate(f.sharedMesh);
                    copy.name = f.sharedMesh.name + " (PG " + slot.Definition.InternalName + ")";
                    b.OurCoronaMeshes.Add(copy);
                    f.sharedMesh = copy;
                }
            var star = Core.MapData.StarColor.FromTemperature(spec.Star.TemperatureK);
            var kerbol = Core.MapData.StarColor.FromTemperature(KerbolTemperatureK);
            var ratio = new Color(star.R / Math.Max(kerbol.R, 0.01f), star.G / Math.Max(kerbol.G, 0.01f), star.B / Math.Max(kerbol.B, 0.01f));
            Color disk = Pow(ratio, DiskTintPower), halo = Pow(ratio, CoronaTintPower);
            // Brown dwarfs barely glow in visible light: their disk dims with temperature, to about a sixth at 700 K and
            // full brightness by 2 500 K (owner, 2026-12-05: a 744 K brown dwarf looked like a bright red sun).
            // A black hole gives no light (deep-sky plan step 4): its temperature is 0 K, which the colour table clamped to
            // its 1 000 K end, so it used to show as a small glowing red disk. Its disk is black now, its coronas off.
            float glow = spec.Star.Kind == StarKind.BlackHole && !ProbeOldBlackHoleLook ? 0f
                : spec.Star.Kind == StarKind.BrownDwarf ? Mathf.Clamp((float)((spec.Star.TemperatureK - 400) / 2100), 0.15f, 1f) : 1f;
            if (m != null)
                foreach (var kv in b.Surface) m.SetColor(kv.Key, Normalise(kv.Value * disk, kv.Value.a) * new Color(glow, glow, glow, 1));
            float corona;
            switch (spec.Star.Kind)
            {
                case StarKind.BrownDwarf: corona = 0.05f; break;
                case StarKind.WhiteDwarf: corona = 0.5f; break;
                case StarKind.NeutronStar:
                case StarKind.BlackHole: corona = 0f; break;
                default: corona = 1f; break;
            }
            foreach (var kv in b.Coronas)
                if (kv.Key != null) kv.Key.SetColor("_TintColor", Normalise(kv.Value * halo, kv.Value.a) * new Color(corona, corona, corona, 1));
            Color ht = Normalise(halo, 1) * new Color(corona, corona, corona, 1);
            var tint = new Color32((byte)(255 * Mathf.Clamp01(ht.r)), (byte)(255 * Mathf.Clamp01(ht.g)), (byte)(255 * Mathf.Clamp01(ht.b)), 255);
            foreach (Mesh mesh in b.OurCoronaMeshes)
            {
                if (mesh == null) continue;
                var cols = new Color32[mesh.vertexCount];
                for (int i = 0; i < cols.Length; i++) cols[i] = tint;
                mesh.colors32 = cols;
            }
            Log.Info("Looks " + slot.Definition.InternalName + ": star coloured for " + spec.Star.TemperatureK.ToString("F0") + " K (" + spec.Star.Kind + ")");
            // With Singularity installed, a black hole also gets its lensing (or loses it when the slot shows another star).
            Compat.SingularityBlackHoles.Set(slot, spec);
            CentreDisc.Set(slot, spec); // the galactic centre's glowing ring where Singularity does not draw it (deep-sky DS13)
            Compat.BlackHoleFlare.Set(slot, spec); // the light star's flare behind a black hole (step 8, owner 2026-12-09)
            // And on KSP's own map, a black hole keeps the galaxy map's marker (owner, 2026-12-08).
            GalaxyMap.DarkStarMapMarkers.Set(slot, spec);
        }

        /// <summary>
        /// Dev (deep-sky probe D0.6): colour black holes as before the step 4 fix, a disk at the colour table's 1 000 K end,
        /// for a before/after picture. Always false in play.
        /// </summary>
        internal static bool ProbeOldBlackHoleLook;

        /// <summary>How strongly the disk and the coronas follow the star's colour (exponents on the colour ratio; taste).</summary>
        private const float DiskTintPower = 0.6f, CoronaTintPower = 2f;

        private static Color Pow(Color c, float p) => new Color(Mathf.Pow(c.r, p), Mathf.Pow(c.g, p), Mathf.Pow(c.b, p), c.a);

        /// <summary>Scales a colour so its brightest channel keeps the template's brightest value.</summary>
        private static Color Normalise(Color c, float alpha)
        {
            float max = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
            if (max > 1) c = new Color(c.r / max, c.g / max, c.b / max);
            c.a = alpha;
            return c;
        }

        /// <summary>Puts the template's textures back and frees ours (slot parked). Main thread.</summary>
        internal static void Restore(PoolSlot slot)
        {
            int key = slot.Definition.Slot;
            if (key == closeUpSlot || key == closeUpPendingSlot) DropCloseUp(false); // the baseline below covers its properties
            LavaGlowScaled.Remove(slot);
            CloudLayerScaled.Remove(slot);
            Compat.EveClouds.Remove(slot);
            Compat.ScattererAtmo.Remove(slot);
            Compat.SingularityBlackHoles.Remove(slot);
            CentreDisc.Remove(slot);
            Compat.BlackHoleFlare.Remove(slot);
            GalaxyMap.DarkStarMapMarkers.Remove(slot);
            Material m = MaterialOf(slot);
            if (StarBaselines.TryGetValue(key, out StarBaseline sb))
            {
                if (m != null) foreach (var kv in sb.Surface) m.SetColor(kv.Key, kv.Value);
                foreach (var kv in sb.Coronas) if (kv.Key != null) kv.Key.SetColor("_TintColor", kv.Value);
                foreach (var kv in sb.CoronaMeshes) if (kv.Key != null) kv.Key.sharedMesh = kv.Value;
                foreach (Mesh mesh in sb.OurCoronaMeshes) if (mesh != null) UnityEngine.Object.Destroy(mesh);
                sb.CoronaMeshes.Clear();
                sb.OurCoronaMeshes.Clear();
            }
            if (m != null && Baselines.TryGetValue(key, out Baseline b))
            {
                foreach (var kv in b.Textures) m.SetTexture(kv.Key, kv.Value);
                foreach (var kv in b.Floats) m.SetFloat(kv.Key, kv.Value);
            }
            Free(key);
            GroundMaterials.FarChanged(slot);
        }

        /// <summary>Seconds without texture work after which the scratch kept for the next load is logged.</summary>
        private const float ScratchIdleSeconds = 15f;

        private static float lastTextureWork;
        private static bool scratchLogged = true;

        /// <summary>
        /// The texture builders keep their large scratch arrays for the next job (Core <c>Buffers</c>, double pool step 7: they
        /// allocated several hundred MB per system, faster than KSP's collector works). Since P4-1 they are kept for good:
        /// dropping them once the jobs had been idle a while let KSP's conservative collector keep many of them anyway, and
        /// every system's jobs allocated new ones (Buffers' notes). Once idle, the amount kept is logged.
        /// </summary>
        private static void LogScratchWhenIdle()
        {
            bool busy;
            lock (Gate) busy = running > 0 || Waiting.Count > 0 || Finished.Count > 0;
            if (busy || holdDepth > 0)
            {
                lastTextureWork = Time.unscaledTime;
                scratchLogged = false;
                return;
            }
            if (scratchLogged || Time.unscaledTime - lastTextureWork < ScratchIdleSeconds) return;
            scratchLogged = true;
            Log.Info("Looks: texture scratch kept for the next load: " + (Core.Imaging.Buffers.HeldBytes >> 20) + " MB (reused " +
                     Core.Imaging.Buffers.Reused + ", made " + Core.Imaging.Buffers.Made + " since start)");
        }

        private void Update()
        {
            PGBiomeMap.Pump();
            try { CheckCloseUp(); }
            catch (Exception e) { Log.Error("Looks: close-up check failed: " + e.Message); }
            LogScratchWhenIdle();
            // One piece a frame (AppliesPerFrame): a job's maps, then in the next frame its cloud layer (a deck's two shells
            // passed 50 ms). 0 applies everything that finished, clouds with their maps, as before.
            for (int done = 0; AppliesPerFrame <= 0 || done < AppliesPerFrame; done++)
            {
                Job job;
                lock (Gate)
                {
                    if (Finished.Count == 0) return;
                    job = Finished[0];
                }
                bool clouds = job.CloudsPending;
                try
                {
                    if (clouds) ApplyClouds(job);
                    else ApplyJob(job);
                }
                catch (Exception e)
                {
                    Log.Error("Looks " + job.Slot.Definition.InternalName + ": applying textures failed: " + e);
                    job.CloudsPending = false;
                }
                // Its clouds wait at the head of the queue for the next frame.
                if (!clouds && job.CloudsPending && AppliesPerFrame > 0) continue;
                if (!clouds && job.CloudsPending)
                {
                    try { ApplyClouds(job); }
                    catch (Exception e) { Log.Error("Looks " + job.Slot.Definition.InternalName + ": applying clouds failed: " + e); }
                }
                lock (Gate) Finished.Remove(job);
            }
        }

        /// <summary>A job's cloud layer (ours, or EVE's), a frame after its maps; nothing when the slot shows another body now.</summary>
        private static void ApplyClouds(Job job)
        {
            job.CloudsPending = false;
            if (!job.Id.Equals(job.Slot.CurrentId)) return; // re-skinned or parked meanwhile
            // Null without air: removed. With EVE active the layer goes to EVE instead (CloudLayerScaled.Wanted is false).
            CloudLayerScaled.Apply(job.Slot, job.Clouds, job.CloudMap, job.CloudShade, job.CloudUpper, job.CloudWidth);
            Compat.EveClouds.Set(job.Slot, job.Id, job.Clouds, job.CloudMap, job.CloudTypes, job.CloudWidth, job.CloudShade, job.CloudUpper);
        }

        private static void ApplyJob(Job job)
        {
            string name = job.Slot.Definition.InternalName;
            // A close-up that failed or went stale is no longer pending, so the body can ask again.
            if (job.CloseUp && job.Slot.Definition.Slot == closeUpPendingSlot && (job.Error != null || !job.Id.Equals(job.Slot.CurrentId)))
                closeUpPendingSlot = -1;
            if (job.Skipped) return; // stale when its turn came: never built
            if (job.Error != null)
            {
                Log.Error("Looks " + name + " (" + job.Id + "): texture build failed: " + job.Error.Message);
                return;
            }
            if (!job.Id.Equals(job.Slot.CurrentId)) return; // re-skinned or parked meanwhile: stale result
            if (job.CloseUp) { ApplyCloseUp(job); return; }
            var sw = Stopwatch.StartNew();
            Material m = MaterialOf(job.Slot);
            if (m == null) return;
            // Where an upload's time goes, in the log line when it is long (double pool step 7: some passed 100 ms).
            double last = 0;
            var phases = new System.Text.StringBuilder();
            void Mark(string phase)
            {
                double now = sw.Elapsed.TotalMilliseconds;
                phases.Append(' ').Append(phase).Append('=').Append((now - last).ToString("F1"));
                last = now;
            }
            Mark("material");
            int key = job.Slot.Definition.Slot;
            if (key == closeUpSlot) DropCloseUp(false); // new everyday textures replace the same properties
            if (!Baselines.ContainsKey(key))
            {
                var nb = new Baseline();
                foreach (string prop in TextureProps) if (m.HasProperty(prop)) nb.Textures[prop] = m.GetTexture(prop);
                foreach (string prop in FloatProps) if (m.HasProperty(prop)) nb.Floats[prop] = m.GetFloat(prop);
                Baselines[key] = nb;
            }
            Baseline baseline = Baselines[key];
            Free(key);
            Mark("free");
            var ours = new Ours();
            string size;

            if (job.Giant)
            {
                GiantLookData g = job.GiantResult;
                size = g.Width + "x" + g.Height + " bands";
                if (job.GasShader)
                {
                    Texture2D pattern = Upload(g.PatternDxt1, g.Width, g.Height, TextureFormat.DXT1, true, name + "_bands");
                    ours.Textures.Add(pattern);
                    m.SetTexture("_CloudPatternTexture", pattern);
                    string[] ramps = { "_CloudColorMap", "_CloudColorMap2", "_DetailCloudColorMap" };
                    for (int i = 0; i < ramps.Length; i++)
                    {
                        Texture2D ramp = RampTexture(g.Ramps[i], name + ramps[i]);
                        ours.Textures.Add(ramp);
                        if (m.HasProperty(ramps[i])) m.SetTexture(ramps[i], ramp);
                    }
                }
                else if (job.BakedBands != null && m.HasProperty("_MainTex"))
                {
                    Texture2D baked = Upload(job.BakedBands, g.Width, g.Height, TextureFormat.DXT1, false, name + "_bandsColor");
                    ours.Textures.Add(baked);
                    m.SetTexture("_MainTex", baked);
                }
            }
            else
            {
                SurfaceTextureData t = job.Result;
                size = t.Width + "x" + t.Height;
                Texture2D color = Upload(t.Color, t.Width, t.Height, TextureFormat.DXT5, false, name + "_color");
                Texture2D normal = Upload(t.Normal, t.Width, t.Height, TextureFormat.DXT5, true, name + "_normal");
                ours.Textures.Add(color);
                ours.Textures.Add(normal);
                ours.Id = job.Id;
                ours.Color = color;
                ours.Normal = normal;
                if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", color);
                if (m.HasProperty("_BumpMap")) m.SetTexture("_BumpMap", normal);
                if (m.HasProperty("_rimBlend"))
                {
                    // Airless bodies keep the rim shader with no rim, as stock does for Eeloo (research 16 §1.1).
                    if (job.Sky == null) m.SetFloat("_rimBlend", 0);
                    else if (baseline.Floats.TryGetValue("_rimBlend", out float rb)) m.SetFloat("_rimBlend", rb);
                }
            }
            Mark("maps");
            if (!job.Giant) LavaGlowScaled.Apply(job.Slot, job.GlowMap, job.GlowWidth); // null for other kinds: removed
            Mark("glow");
            if (!job.Giant) job.CloudsPending = true; // ApplyClouds, next (Update)
            if (job.Sky != null && m.HasProperty("_rimColorRamp"))
            {
                // Giants: a rim that matches their bands (dark classes stay dusky); others: the sky colour.
                SurfaceColor rimColour = job.Giant ? GiantLook.RimColor(job.Id, job.Kind, job.TemperatureK) : job.Sky.SkyColor;
                Texture2D rim = RimRamp(rimColour, name);
                ours.Textures.Add(rim);
                ours.Rim = new Color((float)rimColour.R, (float)rimColour.G, (float)rimColour.B, 1);
                m.SetTexture("_rimColorRamp", rim);
            }
            Applied[key] = ours;
            GroundMaterials.FarChanged(job.Slot);
            double ms = sw.Elapsed.TotalMilliseconds;
            UploadMs += ms;
            LastWorkerMs = job.WorkerMs;
            TexturesApplied++;
            Mark("rim");
            Log.Info("Looks " + name + " <- " + job.Id + ": " + size + " built in " + job.WorkerMs.ToString("F0") + " ms (worker), uploaded in " +
                     ms.ToString("F1") + " ms (main thread)" + (ms > 10 ? " (" + phases.ToString().Trim() + ")" : ""));
        }

        // ------------------------------------------------------------------ close-ups (step 7b)

        /// <summary>The close-up colour map's width: twice the everyday 2048.</summary>
        public const int CloseUpWidth = 4096;
        /// <summary>A body this many pixels in radius on screen gets the close-up; it goes once below the smaller value.</summary>
        private const float CloseUpFromPx = 450, CloseUpKeepPx = 280;

        private static int closeUpSlot = -1, closeUpPendingSlot = -1;
        private static readonly Dictionary<string, Texture> CloseUpReplaced = new Dictionary<string, Texture>();
        private static readonly List<Texture2D> CloseUpTextures = new List<Texture2D>();
        /// <summary>The close-up colour map now on <see cref="closeUpSlot"/>'s scaled body, or null (for <see cref="FarMaps"/>).</summary>
        private static Texture2D closeUpColour;
        private static float nextCloseUpCheck;

        /// <summary>Dev: the slot with a close-up colour map now ("PGSlotNN 4096"), or null.</summary>
        internal static string CloseUpStatus =>
            closeUpSlot >= 0 ? PoolRegistry.Get(closeUpSlot)?.Definition.InternalName + " " + CloseUpWidth : null;

        /// <summary>
        /// At 2 Hz in flight and the Tracking Station: the pool body largest on screen gets a 4096-wide colour map once it
        /// is big enough for the everyday 2048 one to look soft, built on a worker (seconds) and swapped in; it goes back
        /// when the body shrinks or another takes over. One body at a time (about 11 MB; the normal map stays 2048). Left
        /// alone while the galaxy map is open (KSP's cameras are off), dropped in other scenes.
        /// </summary>
        private static void CheckCloseUp()
        {
            if (Time.unscaledTime < nextCloseUpCheck) return;
            nextCloseUpCheck = Time.unscaledTime + 0.5f;
            if (GalaxyMap.GalaxyMapMode.IsOpen) return;
            bool map = HighLogic.LoadedScene == GameScenes.TRACKSTATION || (HighLogic.LoadedSceneIsFlight && MapView.MapIsEnabled);
            Camera cam = map ? PlanetariumCamera.Camera : HighLogic.LoadedSceneIsFlight && ScaledCamera.Instance != null ? ScaledCamera.Instance.cam : null;
            if (cam == null || !cam.isActiveAndEnabled)
            {
                if (closeUpSlot >= 0 && !HighLogic.LoadedSceneIsFlight && HighLogic.LoadedScene != GameScenes.TRACKSTATION) DropCloseUp(true);
                return;
            }
            PoolSlot best = null;
            float bestPx = 0, currentPx = 0;
            foreach (PoolSlot slot in PoolRegistry.Slots)
            {
                if (slot.IsParked || slot.Definition.IsStar || slot.Body == null || slot.Body.scaledBody == null || !slot.Body.scaledBody.activeInHierarchy) continue;
                float px = ScreenRadiusPx(cam, slot.Body);
                if (slot.Definition.Slot == closeUpSlot) currentPx = px;
                if (px > bestPx) { bestPx = px; best = slot; }
            }
            if (closeUpSlot >= 0 && (currentPx < CloseUpKeepPx || (best != null && best.Definition.Slot != closeUpSlot && bestPx >= CloseUpFromPx)))
                DropCloseUp(true);
            if (best == null || bestPx < CloseUpFromPx) return;
            int key = best.Definition.Slot;
            if (key == closeUpSlot || key == closeUpPendingSlot) return;
            KspBodySpec spec = SpecOf(key);
            if (spec == null || spec.Id == null || !spec.Id.Equals(best.CurrentId)) return;
            Material m = MaterialOf(best);
            var job = new Job { Slot = best, Id = spec.Id, Width = CloseUpWidth, CloseUp = true, Sky = spec.Appearance?.Atmosphere };
            if (!spec.HasSolidSurface && spec.BodyKind != null)
            {
                job.Giant = true;
                job.Kind = spec.BodyKind.Value;
                job.TemperatureK = spec.Atmosphere?.TemperatureSeaLevelK ?? 150;
                job.GasShader = m != null && m.shader != null && m.shader.name == "Terrain/Gas Giant";
            }
            else if (spec.Appearance?.Surface != null) job.Surface = spec.Appearance.Surface;
            else return;
            closeUpPendingSlot = key;
            Log.Info("Looks " + best.Definition.InternalName + ": close-up " + CloseUpWidth + " wide requested (" + bestPx.ToString("F0") + " px radius)");
            Run(job);
        }

        /// <summary>A body's apparent radius in pixels (from its angular radius, so it holds right up to the surface).</summary>
        private static float ScreenRadiusPx(Camera cam, CelestialBody b)
        {
            double r = b.Radius / ScaledSpace.ScaleFactor;
            double d = (b.scaledBody.transform.position - cam.transform.position).magnitude;
            if (d <= r * 1.0001) return 1e6f;
            double angle = Math.Asin(r / d);
            return (float)(Math.Tan(angle) / Math.Tan(cam.fieldOfView * Math.PI / 360) * cam.pixelHeight / 2);
        }

        /// <summary>The stored spec slot <paramref name="slot"/> shows, from its own group's system (either group).</summary>
        private static KspBodySpec SpecOf(int slot) => GalaxyScenario.Instance?.SpecAt(slot);

        private static void ApplyCloseUp(Job job)
        {
            int key = job.Slot.Definition.Slot;
            string name = job.Slot.Definition.InternalName;
            if (key != closeUpPendingSlot) return; // no longer wanted
            closeUpPendingSlot = -1;
            Material m = MaterialOf(job.Slot);
            if (m == null) return;
            var sw = Stopwatch.StartNew();
            DropCloseUp(true);
            void Put(string prop, Texture2D tex)
            {
                if (!m.HasProperty(prop)) { Destroy(tex); return; }
                CloseUpReplaced[prop] = m.GetTexture(prop);
                CloseUpTextures.Add(tex);
                m.SetTexture(prop, tex);
            }
            string size;
            if (job.Giant)
            {
                GiantLookData g = job.GiantResult;
                size = g.Width + "x" + g.Height + " bands";
                if (job.GasShader) Put("_CloudPatternTexture", Upload(g.PatternDxt1, g.Width, g.Height, TextureFormat.DXT1, true, name + "_bandsCloseUp"));
                else if (job.BakedBands != null) Put("_MainTex", Upload(job.BakedBands, g.Width, g.Height, TextureFormat.DXT1, false, name + "_bandsColorCloseUp"));
            }
            else
            {
                SurfaceTextureData t = job.Result;
                size = t.Width + "x" + t.Height;
                Texture2D colour = Upload(t.Color, t.Width, t.Height, TextureFormat.DXT5, false, name + "_colorCloseUp");
                Put("_MainTex", colour);
                if (CloseUpReplaced.ContainsKey("_MainTex")) closeUpColour = colour;
            }
            closeUpSlot = key;
            GroundMaterials.FarChanged(job.Slot);
            Log.Info("Looks " + name + ": close-up " + size + " in, built in " + job.WorkerMs.ToString("F0") + " ms (worker), uploaded in " +
                     sw.Elapsed.TotalMilliseconds.ToString("F1") + " ms (main thread)");
        }

        /// <summary>Takes the close-up out: the replaced textures back (when <paramref name="restore"/>) and ours freed.</summary>
        private static void DropCloseUp(bool restore)
        {
            PoolSlot was = closeUpSlot >= 0 ? PoolRegistry.Get(closeUpSlot) : null;
            if (was != null && restore)
            {
                Material m = MaterialOf(was);
                if (m != null) foreach (var kv in CloseUpReplaced) m.SetTexture(kv.Key, kv.Value);
                Log.Info("Looks " + was.Definition.InternalName + ": close-up out");
            }
            foreach (Texture2D t in CloseUpTextures) if (t != null) Destroy(t);
            CloseUpTextures.Clear();
            CloseUpReplaced.Clear();
            closeUpColour = null;
            closeUpSlot = -1;
            closeUpPendingSlot = -1;
            if (was != null) GroundMaterials.FarChanged(was); // its ground drew from the close-up just destroyed
        }

        // ------------------------------------------------------------------ the ground's far field (texture plan step 5)

        /// <summary>
        /// The colour and normal maps <paramref name="slot"/>'s scaled body shows now (the close-up colour while it is in), for
        /// the ground shader's far field and hand-over; false until ours for the body the slot shows are applied (a template's
        /// or the previous body's maps would be the wrong colours). Main thread.
        /// </summary>
        internal static bool FarMaps(PoolSlot slot, out Texture2D colour, out Texture2D normal)
        {
            colour = normal = null;
            if (slot == null || slot.IsParked || !Applied.TryGetValue(slot.Definition.Slot, out Ours o)) return false;
            if (o.Color == null || o.Normal == null || o.Id == null || !o.Id.Equals(slot.CurrentId)) return false;
            colour = slot.Definition.Slot == closeUpSlot && closeUpColour != null ? closeUpColour : o.Color;
            normal = o.Normal;
            return true;
        }

        /// <summary>
        /// The rim light <paramref name="slot"/>'s scaled body draws (stock's RimAerial shader: our ramp's colour, the material's
        /// <c>_rimPower</c> and <c>_rimBlend</c>), for the ground's hand-over; false without one (airless bodies, rim blend 0).
        /// Main thread.
        /// </summary>
        internal static bool Rim(PoolSlot slot, out Color colour, out float power, out float blend)
        {
            colour = default;
            power = blend = 0;
            if (slot == null || !Applied.TryGetValue(slot.Definition.Slot, out Ours o) || o.Rim.a <= 0) return false;
            Material m = MaterialOf(slot);
            if (m == null || !m.HasProperty("_rimBlend") || !m.HasProperty("_rimPower")) return false;
            colour = o.Rim;
            power = m.GetFloat("_rimPower");
            blend = m.GetFloat("_rimBlend");
            return blend > 0;
        }

        /// <summary>
        /// How far <paramref name="slot"/>'s scaled body has faded in: the <c>_Opacity</c> its <c>ScaledSpaceFader</c> writes, 0
        /// while the fader keeps it hidden (below its fade start it leaves the last value in the material). Main thread.
        /// </summary>
        internal static float ScaledFade(PoolSlot slot)
        {
            GameObject scaled = slot?.Body?.scaledBody;
            Renderer r = scaled != null ? scaled.GetComponent<Renderer>() : null;
            if (r == null || !r.enabled || !scaled.activeInHierarchy) return 0;
            Material m = r.sharedMaterial;
            return m != null && m.HasProperty("_Opacity") ? Mathf.Clamp01(m.GetFloat("_Opacity")) : 1;
        }

        /// <summary>The scaled body's material (the instance its fader drives), for dev readouts.</summary>
        internal static Material ScaledMaterial(PoolSlot slot) => MaterialOf(slot);

        /// <summary>Dev: builds <paramref name="slot"/>'s surface maps again with the current <see cref="Subsamples"/> (its close-up follows). Main thread.</summary>
        internal static bool Rebuild(PoolSlot slot, TerrainField field)
        {
            KspBodySpec spec = slot != null ? SpecOf(slot.Definition.Slot) : null;
            if (spec == null || field == null || spec.Id == null || !spec.Id.Equals(slot.CurrentId)) return false;
            Request(slot, spec, field);
            return true;
        }

        private static Texture2D RampTexture(byte[] rgba, string name)
        {
            var tex = new Texture2D(2, GiantLook.RampHeight, TextureFormat.RGBA32, false) { name = name, wrapMode = TextureWrapMode.Clamp };
            tex.LoadRawTextureData(rgba);
            tex.Apply(false, true);
            return tex;
        }

        private static Texture2D Upload(byte[] data, int w, int h, TextureFormat format, bool linear, string name)
        {
            var tex = new Texture2D(w, h, format, true, linear) { name = name, wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp };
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
            foreach (Texture2D t in ours.Textures) if (t != null) Destroy(t);
            Applied.Remove(key);
        }
    }
}
