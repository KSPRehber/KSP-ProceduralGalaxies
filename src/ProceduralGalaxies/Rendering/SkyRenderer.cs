using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Imaging;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Sky;
using ProceduralGalaxies.Pool;
using ProceduralGalaxies.Stars;
using UnityEngine;
using UnityEngine.EventSystems;

namespace ProceduralGalaxies.Rendering
{
    /// <summary>
    /// The generated sky in game (docs/p5-plan.md step 4, research 18 §3.5).
    /// <para>Up to three skies are kept (docs/double-pool-plan.md DP10): home (Kerbol at <see cref="HomeSystem"/>) and one per
    /// slot group's loaded system. A group's sky is built when the camera needs it (the view star is that group's), or
    /// when no other group's sky is held: with one generated system loaded it is built as soon as it loads, as before the
    /// double pool, and a second loaded system costs no bake (about 3 s on a worker) and no 17 MB until it is looked at.
    /// Once built it is kept until its group shows another system. Each is
    /// built by <see cref="SkyData.Build"/> on a worker and uploaded here a piece per frame. It hangs under the stock
    /// <c>GalaxyCube</c> on layer 18 as <c>PGSky</c>: stock rotates the cube with the planetarium, so the sky turns with
    /// the planet and stays fixed in inertial space with no per-frame code of ours (P5 step 0, A2).</para>
    /// <list type="bullet">
    /// <item>Far tier: an inside box with <c>ProceduralGalaxies/SkyFar</c> sampling the baked cubemap by direction. The
    /// stock faces are switched off while it shows, unless <see cref="SkySettings.StockBackground"/>.</item>
    /// <item>Nebulae and clusters (additive sprites, only with <see cref="SkySettings.Nebulae"/>), constellation lines (when
    /// enabled) and resolved stars. Turning nebulae on or off rebuilds the skies.</item>
    /// <item>Fade: each frame the stock cube's fade colour is read from a face's property block (stock still writes it
    /// while the face is off) and given to our materials. We never write <c>maxGalaxyColor</c> (DOE does).</item>
    /// <item>Which sky shows: in flight the active vessel's star (M2's scene star); in map view and the Tracking Station
    /// the star of the camera's target; at the Space Center home.</item>
    /// </list>
    /// Without the shader bundle, or with <see cref="SkySettings.Enabled"/> off, nothing changes.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class SkyRenderer : MonoBehaviour
    {
        private const float Radius = 4f; // inside the galaxy camera's 0.1-20 range (research 18 §3.5)

        private sealed class View
        {
            public readonly string Label;
            public Vbid Want;
            public Task<SkyData> Building;
            public CancellationTokenSource Cancel;
            public SkyData Data;
            public GameObject Root, FarGo, LinesGo;
            public readonly List<UnityEngine.Object> Owned = new List<UnityEngine.Object>();
            public readonly List<Material> Materials = new List<Material>();
            public Cubemap Far;
            /// <summary>The next upload step (see <see cref="UploadSteps"/>); -1: nothing to upload.</summary>
            public int Step = -1;
            public int FacesUploaded = -1;
            public double UploadMs, UploadMaxMs;
            /// <summary>Main-thread milliseconds of each upload frame, one per step (the last face includes Apply).</summary>
            public readonly List<double> UploadFrames = new List<double>();
            public string Failure;
            public bool Pending;
            /// <summary><see cref="SkySettings.Nebulae"/> when the current build started.</summary>
            public bool BuiltNebulae;

            public View(string label) => Label = label;

            public bool Ready => Data != null && FacesUploaded >= 6;
        }

        internal static SkyRenderer Instance { get; private set; }

        /// <summary>The selection (navigation service); a click in the sky sets it.</summary>
        internal static Vbid Selected => Navigation.Selected;

        private readonly View home = new View("home");
        /// <summary>One view per slot group, by group: "foreign" (group 0, the name the P5 tests read), then "foreign1".</summary>
        private readonly View[] foreign = ForeignViews();
        private View[] all;

        private static View[] ForeignViews()
        {
            var v = new View[Core.Ksp.PoolTable.MaxGroups];
            for (int g = 0; g < v.Length; g++) v[g] = new View(g == 0 ? "foreign" : "foreign" + g);
            return v;
        }

        /// <summary>Home, then each group's view.</summary>
        private View[] All
        {
            get
            {
                if (all != null) return all;
                all = new View[1 + foreign.Length];
                all[0] = home;
                foreign.CopyTo(all, 1);
                return all;
            }
        }
        private static readonly FieldInfo CubeRenderers = typeof(GalaxyCubeControl).GetField("cubeRenderers", BindingFlags.Instance | BindingFlags.NonPublic);
        private readonly List<Renderer> hiddenFaces = new List<Renderer>();
        private MaterialPropertyBlock block;
        private View shown;
        private Color lastFade = Color.white;
        private string hoverText;
        private Vector2 hoverAt;
        private float nextPick;

        private void Awake()
        {
            if (Instance != null)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            block = new MaterialPropertyBlock();
        }

        private static bool SceneShowsSky()
        {
            GameScenes s = HighLogic.LoadedScene;
            return s == GameScenes.SPACECENTER || s == GameScenes.TRACKSTATION || s == GameScenes.FLIGHT;
        }

        private static bool ShadersReady() =>
            ShaderLibrary.IsSupported("ProceduralGalaxies/SkyFar") && ShaderLibrary.IsSupported("ProceduralGalaxies/SkyStars") &&
            ShaderLibrary.IsSupported("ProceduralGalaxies/SkySprites") && ShaderLibrary.IsSupported("ProceduralGalaxies/SkyLines");

        private void Update()
        {
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (!SkySettings.Enabled || sc == null || !sc.IsInitialized || !SceneShowsSky() || !ShadersReady()) return;
            RebuildIfNebulaeChanged();
            Want(home, HomeSystem.Id(sc.Seed));
            int viewGroup = ViewGroup(ViewStar());
            // First drop the sky of every group that shows another system now (a re-skin, or another save), so the choice
            // below does not depend on the order of the groups.
            for (int g = 0; g < foreign.Length; g++)
            {
                Vbid system = sc.SystemIn(g);
                if (foreign[g].Want != null && !foreign[g].Want.Equals(system)) Drop(foreign[g]);
            }
            for (int g = 0; g < foreign.Length; g++)
            {
                View v = foreign[g];
                Vbid system = sc.SystemIn(g);
                if (system == null || system.Equals(v.Want)) continue; // empty, or built, building or waiting for this system
                // DP10: build it when the camera needs it, or when it would be the only generated sky held (one loaded
                // system: built at once, as before the double pool). Otherwise wait until the camera looks at that group.
                if (g == viewGroup || !OtherForeignHeld(g)) Want(v, system);
            }
            StartNext(sc, viewGroup);
            foreach (View v in All) Advance(v);
            Hover();
        }

        /// <summary>
        /// A sky built (or being built) with the other nebulae setting is built again for the same system. Only a dev route
        /// or a future settings screen changes the setting during a game.
        /// </summary>
        private void RebuildIfNebulaeChanged()
        {
            bool nebulae = SkySettings.Nebulae;
            foreach (View v in All)
            {
                if (v.Want == null || (v.Data == null && v.Building == null) || v.BuiltNebulae == nebulae) continue;
                Vbid id = v.Want;
                Drop(v);
                Want(v, id);
                Log.Info("Sky (" + v.Label + "): nebulae " + (nebulae ? "on" : "off") + "; building again for " + id);
            }
        }

        private bool OtherForeignHeld(int group)
        {
            for (int g = 0; g < foreign.Length; g++)
                if (g != group && foreign[g].Want != null) return true;
            return false;
        }

        /// <summary>The slot group of the view star, or -1 for a star that is not a pool slot (home).</summary>
        private int ViewGroup(CelestialBody star)
        {
            int g = star != null ? PoolRegistry.GroupOf(star) : -1;
            return g < foreign.Length ? g : -1;
        }

        private void LateUpdate()
        {
            GalaxyCubeControl g = GalaxyCubeControl.Instance;
            View want = null;
            if (SkySettings.Enabled && g != null && g.gameObject.activeInHierarchy && SceneShowsSky())
            {
                int group = ViewGroup(ViewStar());
                View view = group >= 0 ? foreign[group] : home;
                want = view.Ready ? view : null;
            }
            foreach (View v in All)
            {
                if (v.Root == null) continue;
                if (g != null && v.Root.transform.parent != g.transform) Attach(v.Root, g.transform);
                if (v.Root.activeSelf != (v == want)) v.Root.SetActive(v == want);
            }
            SetStockFaces(g, want == null || SkySettings.StockBackground);
            if (want != null)
            {
                lastFade = ReadFade(g);
                foreach (Material m in want.Materials) m.SetColor("_PGSkyFade", lastFade);
                if (want.LinesGo != null && want.LinesGo.activeSelf != SkySettings.Constellations) want.LinesGo.SetActive(SkySettings.Constellations);
                if (want.FarGo != null && want.FarGo.activeSelf == SkySettings.StockBackground) want.FarGo.SetActive(!SkySettings.StockBackground);
            }
            shown = want;
        }

        // ------------------------------------------------------------------ building and uploading

        private void Want(View v, Vbid id)
        {
            if (v.Want != null && v.Want.Equals(id)) return;
            Drop(v);
            v.Want = id;
            v.Pending = true;
            // The far cubemap (16.8 MB) costs 4-6 ms to allocate. It used to be made here, in the frame where the system was
            // materialized or the scene loaded, which already stalled (step 4). Since double pool step 7 a load no longer stalls,
            // so the first upload step makes it, a frame of its own (UploadStep 0).
        }

        /// <summary>
        /// One build at a time: each bake allocates heavily on its workers, and two at once doubled the garbage-collection
        /// pauses on the main thread (step 4). The sky the camera needs goes first.
        /// </summary>
        private void StartNext(GalaxyScenario sc, int viewGroup)
        {
            foreach (View v in All) if (v.Building != null) return;
            View first = viewGroup >= 0 ? foreign[viewGroup] : home;
            if (first.Pending)
            {
                StartView(first, sc);
                return;
            }
            foreach (View v in All)
                if (v.Pending)
                {
                    StartView(v, sc);
                    return;
                }
        }

        // Not named Start: Unity treats Start as its own message and logs "Start() can not take parameters".
        private void StartView(View v, GalaxyScenario sc)
        {
            v.Pending = false;
            Vbid id = v.Want;
            v.Cancel = new CancellationTokenSource();
            CancellationToken ct = v.Cancel.Token;
            ulong seed = sc.Seed;
            int density = sc.DensityPerMille;
            bool nebulae = v.BuiltNebulae = SkySettings.Nebulae;
            v.Building = Task.Run(() =>
            {
                var p = new GalaxyParameters(densityPerMille: density);
                // Home, the galactic centre and generated stars through the shared resolver (deep-sky plan DS9).
                GalaxyPosition origin = Core.Systems.GalaxyObjects.PositionOf(new SectorGenerator(seed, p), id);
                return SkyData.Build(seed, density, id, origin, nebulae, ct);
            }, ct);
            Log.Info("Sky (" + v.Label + "): building for " + id);
        }

        private void Advance(View v)
        {
            if (v.Building != null && v.Building.IsCompleted)
            {
                Task<SkyData> t = v.Building;
                v.Building = null;
                if (t.IsCanceled) return;
                if (t.IsFaulted)
                {
                    v.Failure = t.Exception?.GetBaseException().Message;
                    Log.Error("Sky (" + v.Label + "): build failed for " + v.Want + ": " + t.Exception?.GetBaseException());
                    return;
                }
                v.Data = t.Result;
                v.Step = 0;
                v.UploadMs = v.UploadMaxMs = 0;
                v.UploadFrames.Clear();
            }
            if (v.Data == null || v.Step < 0) return;
            // One step per frame keeps the upload under a couple of milliseconds a frame (step 10 budget).
            var w = Stopwatch.StartNew();
            UploadStep(v, v.Step);
            v.Step = v.Step + 1 < UploadSteps ? v.Step + 1 : -1;
            v.UploadMs += w.Elapsed.TotalMilliseconds;
            v.UploadMaxMs = Math.Max(v.UploadMaxMs, w.Elapsed.TotalMilliseconds);
            v.UploadFrames.Add(w.Elapsed.TotalMilliseconds);
            if (v.FacesUploaded == 6)
                Log.Info("Sky (" + v.Label + ") ready for " + v.Want + ": " + v.Data.VisibleStars + " stars (" + v.Data.Stars.StarCount + " drawn), " +
                         (v.Data.Sprites != null ? v.Data.Sprites.SpriteCount + " sprites, " : "no nebulae, ") + v.Data.Lines.SegmentCount + " lines; built in " + v.Data.TotalMs.ToString("F0") +
                         " ms (stars " + v.Data.QueryMs.ToString("F0") + ", sprites " + v.Data.SpritesMs.ToString("F0") + ", pack " +
                         v.Data.PackMs.ToString("F0") + ", far " + v.Data.FarMs.ToString("F0") + "), main thread " + v.UploadMs.ToString("F1") + " ms, at most " +
                         v.UploadMaxMs.ToString("F1") + " ms in one frame (" + string.Join(" ", v.UploadFrames.ConvertAll(x => x.ToString("F1")).ToArray()) + ")");
        }

        private static void UploadFace(Cubemap cube, FarSkyBake bake, int face)
        {
            byte[] data = bake.Faces[face];
            int n = bake.FaceResolution, offset = 0;
            for (int mip = 0; mip < bake.MipCount; mip++)
            {
                int w = Math.Max(1, n >> mip);
                int bytes = Math.Max(1, (w + 3) / 4) * Math.Max(1, (w + 3) / 4) * 8; // BC1: 8 bytes per 4x4 block
                cube.SetPixelData(data, mip, (CubemapFace)face, offset);
                offset += bytes;
            }
            if (offset != data.Length) Log.Warn("Sky: far face " + face + " holds " + data.Length + " bytes, expected " + offset);
        }

        /// <summary>
        /// Upload steps, one per frame: the root and far cubemap, nebulae (nothing when built without them), constellations,
        /// stars, then six faces.
        /// </summary>
        private const int UploadSteps = 4 + 6;

        private void UploadStep(View v, int step)
        {
            SkyData d = v.Data;
            switch (step)
            {
                case 0:
                    v.Root = new GameObject("PGSky (" + v.Label + ")") { layer = 18 };
                    v.Root.SetActive(false);
                    if (GalaxyCubeControl.Instance != null) Attach(v.Root, GalaxyCubeControl.Instance.transform);
                    if (v.Far == null || v.Far.width != d.Far.FaceResolution)
                    {
                        if (v.Far != null) { v.Owned.Remove(v.Far); Destroy(v.Far); }
                        v.Far = new Cubemap(d.Far.FaceResolution, TextureFormat.DXT1, true) { name = "PGSky far (" + v.Label + ")", wrapMode = TextureWrapMode.Clamp };
                        v.Owned.Add(v.Far);
                    }
                    Material far = NewMaterial(v, "ProceduralGalaxies/SkyFar");
                    far.SetTexture("_PGFarSky", v.Far);
                    v.FarGo = Child(v, "Far", Box(), far);
                    return;
                case 1:
                    if (d.Sprites != null) Child(v, "Nebulae", SpriteMesh(d.Sprites), NewMaterial(v, "ProceduralGalaxies/SkySprites"));
                    return;
                case 2:
                    v.LinesGo = Child(v, "Constellations", LineMesh(d.Lines), NewMaterial(v, "ProceduralGalaxies/SkyLines"));
                    v.LinesGo.SetActive(SkySettings.Constellations);
                    return;
                case 3:
                    Child(v, "Stars", StarMesh(d.Stars), NewMaterial(v, "ProceduralGalaxies/SkyStars"));
                    v.FacesUploaded = 0;
                    return;
                default:
                    UploadFace(v.Far, d.Far, v.FacesUploaded);
                    v.FacesUploaded++;
                    if (v.FacesUploaded == 6)
                    {
                        v.Far.Apply(false, true);
                        d.Far = null; // the bytes are on the GPU now
                    }
                    return;
            }
        }

        private static void Attach(GameObject root, Transform cube)
        {
            root.transform.SetParent(cube, false);
            root.transform.localPosition = Vector3.zero;
            root.transform.localRotation = Quaternion.identity;
            root.transform.localScale = Vector3.one / Mathf.Max(1e-3f, cube.lossyScale.x); // our units are world units
        }

        private static Material NewMaterial(View v, string shader)
        {
            var m = new Material(ShaderLibrary.Get(shader)) { name = shader + " (" + v.Label + ")" };
            m.SetFloat("_PGRadius", Radius);
            v.Owned.Add(m);
            v.Materials.Add(m);
            return m;
        }

        private static GameObject Child(View v, string name, Mesh mesh, Material material)
        {
            var go = new GameObject(name) { layer = 18 };
            go.transform.SetParent(v.Root.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            v.Owned.Add(mesh);
            return go;
        }

        private static readonly Bounds SkyBounds = new Bounds(Vector3.zero, Vector3.one * 64);

        private static Mesh Box()
        {
            var m = new Mesh { name = "PGSky box" };
            m.vertices = new[]
            {
                new Vector3(-1, -1, -1), new Vector3(1, -1, -1), new Vector3(1, 1, -1), new Vector3(-1, 1, -1),
                new Vector3(-1, -1, 1), new Vector3(1, -1, 1), new Vector3(1, 1, 1), new Vector3(-1, 1, 1),
            };
            m.triangles = new[] { 0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7, 0, 1, 5, 0, 5, 4, 3, 7, 6, 3, 6, 2, 0, 4, 7, 0, 7, 3, 1, 2, 6, 1, 6, 5 };
            m.bounds = SkyBounds;
            return m;
        }

        private static Vector3[] Vec3(float[] a)
        {
            var v = new Vector3[a.Length / 3];
            for (int i = 0; i < v.Length; i++) v[i] = new Vector3(a[3 * i], a[3 * i + 1], a[3 * i + 2]);
            return v;
        }

        private static Vector4[] Vec4(float[] a)
        {
            var v = new Vector4[a.Length / 4];
            for (int i = 0; i < v.Length; i++) v[i] = new Vector4(a[4 * i], a[4 * i + 1], a[4 * i + 2], a[4 * i + 3]);
            return v;
        }

        private static Vector2[] Vec2(float[] a)
        {
            var v = new Vector2[a.Length / 2];
            for (int i = 0; i < v.Length; i++) v[i] = new Vector2(a[2 * i], a[2 * i + 1]);
            return v;
        }

        private static Color32[] Col(byte[] a)
        {
            var c = new Color32[a.Length / 4];
            for (int i = 0; i < c.Length; i++) c[i] = new Color32(a[4 * i], a[4 * i + 1], a[4 * i + 2], a[4 * i + 3]);
            return c;
        }

        private static Mesh StarMesh(SkyStarMesh s)
        {
            var m = new Mesh { name = "PGSky stars", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            m.vertices = Vec3(s.Positions);
            m.SetUVs(0, Vec4(s.Uv0));
            m.colors32 = Col(s.Colors);
            m.SetIndices(s.Indices, MeshTopology.Triangles, 0, false);
            m.bounds = SkyBounds;
            m.UploadMeshData(true);
            return m;
        }

        private static Mesh SpriteMesh(SkySpriteMesh s)
        {
            // Only the additive (emitting) sprites: dark nebulae are in the far tier and dim the stars on the CPU.
            var m = new Mesh { name = "PGSky sprites", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            m.vertices = Vec3(s.Positions);
            m.SetUVs(0, Vec4(s.Uv0));
            m.SetUVs(1, Vec2(s.Uv1));
            m.colors32 = Col(s.Colors);
            m.SetIndices(s.AdditiveIndices, MeshTopology.Triangles, 0, false);
            m.bounds = SkyBounds;
            m.UploadMeshData(true);
            return m;
        }

        private static Mesh LineMesh(SkyConstellationLines l)
        {
            var m = new Mesh { name = "PGSky constellations", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            m.vertices = Vec3(l.Positions);
            m.SetIndices(l.Indices, MeshTopology.Lines, 0, false);
            m.bounds = SkyBounds;
            m.UploadMeshData(true);
            return m;
        }

        private void Drop(View v)
        {
            if (v.Cancel != null) v.Cancel.Cancel();
            v.Cancel = null;
            v.Building = null;
            v.Data = null;
            v.Want = null;
            v.Pending = false;
            v.Failure = null;
            v.FacesUploaded = -1;
            v.Step = -1;
            foreach (UnityEngine.Object o in v.Owned) if (o != null) Destroy(o);
            v.Owned.Clear();
            v.Materials.Clear();
            if (v.Root != null) Destroy(v.Root);
            v.Root = v.FarGo = v.LinesGo = null;
            v.Far = null;
            if (shown == v) shown = null;
        }

        // ------------------------------------------------------------------ the stock cube

        private void SetStockFaces(GalaxyCubeControl g, bool visible)
        {
            if (visible)
            {
                foreach (Renderer r in hiddenFaces) if (r != null) r.enabled = true;
                hiddenFaces.Clear();
                return;
            }
            if (g == null || hiddenFaces.Count > 0 || !(CubeRenderers?.GetValue(g) is Renderer[] faces)) return;
            foreach (Renderer r in faces)
                if (r != null && r.enabled) { r.enabled = false; hiddenFaces.Add(r); }
        }

        private Color ReadFade(GalaxyCubeControl g)
        {
            if (CubeRenderers?.GetValue(g) is Renderer[] faces && faces.Length > 0 && faces[0] != null)
            {
                faces[0].GetPropertyBlock(block);
                if (!block.isEmpty) return block.GetColor("_Color");
            }
            return g.maxGalaxyColor;
        }

        /// <summary>
        /// Dev (flying step 3): the shown sky's data and its root's world rotation (cube-local directions to world, the same
        /// turn <see cref="PickAt"/> undoes), or false when no sky is shown and ready.
        /// </summary>
        internal static bool TryShown(out SkyData data, out Quaternion rotation, out string label)
        {
            View v = Instance?.shown;
            data = v?.Data;
            rotation = v?.Root != null ? v.Root.transform.rotation : Quaternion.identity;
            label = v?.Label;
            return v != null && v.Ready && v.Root != null && v.Root.activeInHierarchy;
        }

        /// <summary>The star whose system the camera shows (also read by <see cref="Compat.SingularityBlackHoles"/>).</summary>
        internal static CelestialBody ViewStar()
        {
            if (HighLogic.LoadedSceneIsFlight && !MapView.MapIsEnabled) return ActiveStar.ForScene();
            if (HighLogic.LoadedScene == GameScenes.SPACECENTER) return ActiveStar.Kerbol;
            MapObject t = PlanetariumCamera.fetch != null ? PlanetariumCamera.fetch.target : null;
            CelestialBody body = t == null ? null : t.celestialBody != null ? t.celestialBody : t.vessel != null ? t.vessel.mainBody : null;
            return body != null ? ActiveStar.StarOf(body) : ActiveStar.Kerbol;
        }

        // ------------------------------------------------------------------ hover and click

        private void Hover()
        {
            View v = shown;
            if (GalaxyMap.GalaxyMapMode.IsOpen) { hoverText = null; return; }
            if (v == null || v.Data?.Picker == null || Time.unscaledTime < nextPick && !Input.GetMouseButtonDown(0)) return;
            nextPick = Time.unscaledTime + 0.1f;
            hoverText = null;
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;
            SkyStarPick pick = PickAt(v, Input.mousePosition, out StarRecord star, out double distanceLy);
            if (pick.Id == null) return;
            hoverText = star.CatalogName + "  " + star.SpectralClass + "  mag " + v.Data.Stars.MagnitudeOf(pick.Star).ToString("F1") + "  " +
                        distanceLy.ToString("F1") + " ly";
            hoverAt = Input.mousePosition;
            if (Input.GetMouseButtonDown(0)) Select(pick.Id, star);
        }

        private static SkyStarPick PickAt(View v, Vector2 screen, out StarRecord star, out double distanceLy)
        {
            star = default;
            distanceLy = 0;
            Camera cam = ScaledCamera.Instance != null ? ScaledCamera.Instance.galaxyCamera : null;
            if (cam == null || v?.Root == null || v.Data?.Picker == null) return SkyStarPick.None;
            Vector3 dir = Quaternion.Inverse(v.Root.transform.rotation) * cam.ScreenPointToRay(screen).direction;
            SkyStarPick pick = SkyStarSelection.Pick(v.Data.Stars, v.Data.Picker, new Double3(dir.x, dir.y, dir.z),
                cam.fieldOfView * Math.PI / 180, cam.pixelHeight);
            if (pick.Id == null) return pick;
            star = v.Data.Generator.GenerateStar(pick.Id.Sector, pick.Id.StarIndex);
            var (dx, dy, dz) = v.Data.Origin.DeltaTo(GalaxyPosition.Of(star), v.Data.Generator.Parameters);
            distanceLy = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            return pick;
        }

        /// <summary>A click in the sky selects the star; the navigator shows it only when it is already open.</summary>
        private static void Select(Vbid id, StarRecord star)
        {
            Navigation.Select(id, "sky", UI.NavigatorController.AnythingOpen);
            Log.Info("Sky: selected " + star.CatalogName + " (" + id + ")");
        }

        /// <summary>Dev: a click at a screen point, as the mouse would. Returns the picked star or null.</summary>
        internal static Vbid ClickAt(Vector2 screen)
        {
            View v = Instance?.shown;
            SkyStarPick pick = PickAt(v, screen, out StarRecord star, out _);
            if (pick.Id == null) return null;
            Select(pick.Id, star);
            return pick.Id;
        }

        private void OnGUI()
        {
            if (hoverText == null || shown == null) return;
            var r = new Rect(hoverAt.x + 14, Screen.height - hoverAt.y + 10, 360, 22);
            GUI.Label(r, hoverText);
        }

        // ------------------------------------------------------------------ for mods that copy the sky

        /// <summary>
        /// Names the sky shown now: its label and system, or null when the stock sky shows. Changes when another sky takes
        /// over (a load, a re-skin, the camera moving to another system). For mods that keep a copy of the sky
        /// (<see cref="Compat.SingularityBlackHoles"/>).
        /// </summary>
        internal static string ShownKey
        {
            get
            {
                View v = Instance?.shown;
                return v == null ? null : v.Label + " " + v.Want;
            }
        }

        /// <summary>
        /// Runs <paramref name="render"/> with the shown sky at full brightness (the day-side fade taken off), then puts the
        /// fade back. For a copy of the sky made with the galaxy camera. Main thread.
        /// </summary>
        /// <summary>The stock galaxy cube's fade colour our sky is drawn with now (dev readouts).</summary>
        internal static Color Fade => Instance != null ? Instance.lastFade : Color.white;

        internal static void WithFullFade(Action render, float gain = 1f)
        {
            View v = Instance?.shown;
            Color full = new Color(gain, gain, gain, 1f);
            if (v != null) foreach (Material m in v.Materials) if (m != null) m.SetColor("_PGSkyFade", full);
            try { render(); }
            finally
            {
                if (v != null) foreach (Material m in v.Materials) if (m != null) m.SetColor("_PGSkyFade", Instance.lastFade);
            }
        }

        // ------------------------------------------------------------------ dev readout

        internal static Dictionary<string, object> Status()
        {
            var d = new Dictionary<string, object>
            {
                { "enabled", SkySettings.Enabled }, { "constellations", SkySettings.Constellations }, { "stockBackground", SkySettings.StockBackground },
                { "nebulae", SkySettings.Nebulae },
                { "shadersReady", ShadersReady() }, { "shown", Instance?.shown?.Label }, { "stockFacesHidden", Instance?.hiddenFaces.Count ?? 0 },
                { "fade", Instance != null ? Instance.lastFade.ToString() : null }, { "selected", Selected?.ToString() },
            };
            if (Instance != null)
                foreach (View v in Instance.All)
                    d[v.Label] = new Dictionary<string, object>
                    {
                        { "want", v.Want?.ToString() }, { "pending", v.Pending }, { "building", v.Building != null }, { "ready", v.Ready }, { "faces", v.FacesUploaded },
                        { "failure", v.Failure }, { "stars", v.Data?.Stars?.StarCount }, { "visible", v.Data?.VisibleStars },
                        { "nebulae", v.Data?.Nebulae }, { "sprites", v.Data?.Sprites?.SpriteCount }, { "lines", v.Data?.Lines?.SegmentCount }, { "buildMs", v.Data?.TotalMs },
                        { "queryMs", v.Data?.QueryMs }, { "spritesMs", v.Data?.SpritesMs }, { "farMs", v.Data?.FarMs }, { "uploadMs", v.UploadMs }, { "uploadMaxMs", v.UploadMaxMs },
                        { "active", v.Root != null && v.Root.activeInHierarchy },
                    };
            return d;
        }

        /// <summary>Drops every sky so they are built again (dev).</summary>
        internal static void Rebuild()
        {
            if (Instance == null) return;
            foreach (View v in Instance.All) Instance.Drop(v);
        }
    }
}
