using System.Collections.Generic;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Rendering;
using UnityEngine;

namespace ProceduralGalaxies.Pool
{
    /// <summary>
    /// The mod's own cloud layer (looks phase B4, docs/looks-plan.md): a child of a scaled body with air, a smooth shell at
    /// the cloud altitude drawn with our cloud shader and the generated cover map (R8, the scaled UV layout). It copies
    /// the body's fade every frame like <see cref="GlowOverlay"/>, so it shows from orbit and the map and hands over to
    /// the terrain as the body does. Built with the scaled textures (<see cref="ScaledLooks"/>), removed on park.
    /// </summary>
    internal static class CloudLayerScaled
    {
        private static readonly Dictionary<int, CloudOverlay> Layers = new Dictionary<int, CloudOverlay>();
        /// <summary>Full-cover kinds: the streak layer above the shaded deck (looks B4 version 2).</summary>
        private static readonly Dictionary<int, CloudOverlay> Uppers = new Dictionary<int, CloudOverlay>();

        /// <summary>Highest the shell is drawn above the scaled surface, as a share of the radius (taste).</summary>
        private const double MaxShellHeight = 0.005;

        /// <summary>A full-cover deck sits at most this high, so its streak layer fits above it under the cap (taste).</summary>
        private const double MaxDeckHeight = 0.0038;

        /// <summary>A deck's shell clears the highest vertex of the scaled mesh by this share of its radius (taste).</summary>
        private const double DeckAboveTerrain = 0.0015;

        /// <summary>Days per lap: a deck turns slowly, its streaks about twice as fast (taste).</summary>
        private const double DeckDaysPerLap = 12, UpperDaysPerLap = 5;

        /// <summary>Whether the mod draws its own clouds: not while EVE Redux gets the generated layers (<see cref="Compat.EveClouds"/>).</summary>
        internal static bool Wanted => !Compat.EveClouds.Active;

        internal static CloudOverlay Of(PoolSlot slot) => slot != null && Layers.TryGetValue(slot.Definition.Slot, out CloudOverlay c) && c != null ? c : null;

        /// <summary>
        /// Shows <paramref name="look"/>'s clouds (maps R8 with mips, width × width/2), or removes them when null: a full-cover
        /// kind as a deck shaded by <paramref name="shade"/> under its streak layer (<paramref name="upper"/>), any other
        /// kind as <paramref name="cover"/>.
        /// </summary>
        internal static void Apply(PoolSlot slot, CloudLook look, byte[] cover, byte[] shade, byte[] upper, int width)
        {
            Remove(slot);
            CelestialBody b = slot?.Body;
            if (look == null || cover == null || b == null || b.scaledBody == null || !Wanted) return;
            bool deck = look.FullCover && shade != null;
            // KSP's small worlds have deep air: the real cloud height can be 3 % of the radius, which shows as a second
            // hard edge around the planet. The shells are drawn no higher than MaxShellHeight of the radius.
            double baseHeight = System.Math.Min(look.AltitudeM / b.Radius, deck ? MaxDeckHeight : MaxShellHeight);
            // A deck hides the ground, so it may (and must) clear the highest terrain of the scaled mesh: no second rim shows.
            CloudOverlay main = Add(slot, look, deck ? shade : cover, width, baseHeight, deck ? look.ShadeDepth : 0,
                                    deck ? DeckDaysPerLap : CloudOverlay.DefaultDaysPerLap, "Clouds", deck ? DeckAboveTerrain : 0);
            if (main == null) return;
            Layers[slot.Definition.Slot] = main;
            if (deck && look.Upper != null && upper != null)
            {
                double upperHeight = System.Math.Max(System.Math.Min(look.Upper.AltitudeM / b.Radius, MaxShellHeight), baseHeight + 0.0006);
                CloudOverlay top = Add(slot, look.Upper, upper, width, upperHeight, 0, UpperDaysPerLap, "CloudsUpper", DeckAboveTerrain + 0.0006);
                if (top != null) Uppers[slot.Definition.Slot] = top;
            }
        }

        private static CloudOverlay Add(PoolSlot slot, CloudLook look, byte[] map, int width, double height, double shadeDepth, double daysPerLap,
                                        string suffix, double aboveTerrain)
        {
            CelestialBody b = slot.Body;
            Shader shader = ShaderLibrary.Get("ProceduralGalaxies/CloudScaled");
            if (shader == null) return null;
            MeshFilter parentFilter = b.scaledBody.GetComponent<MeshFilter>();
            Renderer parent = b.scaledBody.GetComponent<Renderer>();
            if (parentFilter == null || parentFilter.sharedMesh == null || parent == null) return null;

            string name = slot.Definition.InternalName + suffix;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Mesh shell = Shell(slot, parentFilter.sharedMesh, 1 + height, name, aboveTerrain);
            if (shell == null) return null;
            double shellMs = sw.Elapsed.TotalMilliseconds;
            var tex = new Texture2D(width, width / 2, TextureFormat.R8, true, true) { name = name, wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp, anisoLevel = 4 };
            tex.LoadRawTextureData(map);
            tex.Apply(false, true);
            double texMs = sw.Elapsed.TotalMilliseconds - shellMs;
            var mat = new Material(shader) { name = name, mainTexture = tex };
            mat.SetColor("_PGColor", new Color((float)look.Color.R, (float)look.Color.G, (float)look.Color.B, (float)look.Opacity));
            mat.SetFloat("_PGShade", (float)shadeDepth);
            // The streak layer draws after the deck under it.
            if (suffix == "CloudsUpper") mat.renderQueue = mat.shader.renderQueue + 1;

            var go = new GameObject(name) { layer = b.scaledBody.layer };
            go.transform.SetParent(b.scaledBody.transform, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            go.AddComponent<MeshFilter>().sharedMesh = shell;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            CloudOverlay c = go.AddComponent<CloudOverlay>();
            Diagnostics.LeakWatch.Track(c, "overlay.cloud");
            c.Init(b, parent, r, mat, tex, shell, look, daysPerLap);
            Log.Info("Clouds: " + name + " " + look.Kind + (shadeDepth > 0 ? ", shaded deck " + shadeDepth.ToString("F2") : ", cover " + look.Coverage.ToString("F2")) +
                     ", " + width + "x" + (width / 2) + " at " + look.AltitudeM.ToString("F0") + " m; " + sw.Elapsed.TotalMilliseconds.ToString("F1") +
                     " ms (shell " + shellMs.ToString("F1") + ", map " + texMs.ToString("F1") + ") in frame " + Time.frameCount);
            return c;
        }

        internal static void Remove(PoolSlot slot)
        {
            if (slot == null) return;
            int key = slot.Definition.Slot;
            if (Layers.TryGetValue(key, out CloudOverlay c))
            {
                Layers.Remove(key);
                if (c != null) Object.Destroy(c.gameObject);
            }
            if (Uppers.TryGetValue(key, out CloudOverlay u))
            {
                Uppers.Remove(key);
                if (u != null) Object.Destroy(u.gameObject);
            }
        }

        /// <summary>
        /// The parent mesh made smooth: each vertex moved along its direction to the median vertex radius times
        /// <paramref name="scale"/> (and, when <paramref name="aboveTerrain"/> &gt; 0, at least that share above the highest
        /// vertex), normals pointing out; UVs and triangles kept, so the cover map uses the scaled layout.
        /// <para>For our own scaled meshes (double pool step 7) nothing is read back or sorted on the main thread: their
        /// topology is the reference geosphere's (its triangles and UVs are cached), their vertex directions are its unit
        /// directions, and the median and largest vertex lengths were measured on the terrain worker
        /// (<see cref="BodyReskinner.ShellRadii"/>). Reading, sorting and normalising 16,000 vertices took 7-21 ms a shell on the
        /// main thread, two shells for a deck.</para>
        /// </summary>
        private static Mesh Shell(PoolSlot slot, Mesh parent, double scale, string name, double aboveTerrain = 0)
        {
            BodyReskinner reskinner = PoolInjector.Reskinner;
            Vector3[] dirs = reskinner != null ? reskinner.ReferenceDirections() : null;
            if (BodyReskinner.ReferenceTopology(parent, out int[] triangles, out Vector2[] uv) && dirs != null && dirs.Length == parent.vertexCount &&
                reskinner.ShellRadii(slot, parent, out float median, out float max))
            {
                float r = median * (float)scale;
                if (aboveTerrain > 0) r = System.Math.Max(r, max * (float)(1 + aboveTerrain));
                var pos = new Vector3[dirs.Length];
                for (int i = 0; i < dirs.Length; i++) pos[i] = new Vector3(dirs[i].x * r, dirs[i].y * r, dirs[i].z * r);
                return Build(name, pos, dirs, uv, triangles);
            }
            Vector3[] v = parent.vertices;
            if (v == null || v.Length == 0) return null;
            var lengths = new float[v.Length];
            for (int i = 0; i < v.Length; i++) lengths[i] = v[i].magnitude;
            System.Array.Sort(lengths);
            float radius = lengths[lengths.Length / 2] * (float)scale;
            if (aboveTerrain > 0) radius = System.Math.Max(radius, lengths[lengths.Length - 1] * (float)(1 + aboveTerrain));
            var n = new Vector3[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                n[i] = v[i].sqrMagnitude > 0 ? v[i].normalized : Vector3.up;
                v[i] = n[i] * radius;
            }
            return Build(name, v, n, uv ?? parent.uv, triangles ?? parent.triangles);
        }

        private static Mesh Build(string name, Vector3[] vertices, Vector3[] normals, Vector2[] uv, int[] triangles)
        {
            var m = new Mesh { name = name };
            if (vertices.Length > 65535) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.vertices = vertices;
            m.normals = normals;
            m.uv = uv;
            m.triangles = triangles;
            m.RecalculateBounds();
            return m;
        }
    }

    /// <summary>Keeps a cloud layer in step with its scaled body: shown when it is, faded as it is, lit by the same star, drifting.</summary>
    internal sealed class CloudOverlay : MonoBehaviour
    {
        /// <summary>The clouds lap the body once every this many of its days unless told otherwise (taste).</summary>
        internal const double DefaultDaysPerLap = 8;

        private double daysPerLap = DefaultDaysPerLap;

        private CelestialBody body;
        private Renderer parent, own;
        private Material material;
        private Texture2D cover;
        private Mesh shell;

        public CloudLook Look { get; private set; }
        public float Opacity { get; private set; }
        public bool Shown => own != null && own.enabled;

        internal void Init(CelestialBody b, Renderer parentRenderer, Renderer renderer, Material m, Texture2D tex, Mesh mesh, CloudLook look,
                           double lapDays = DefaultDaysPerLap)
        {
            daysPerLap = lapDays > 0 ? lapDays : DefaultDaysPerLap;
            body = b;
            parent = parentRenderer;
            own = renderer;
            material = m;
            cover = tex;
            shell = mesh;
            Look = look;
            LateUpdate();
        }

        /// <summary>
        /// What the ground needs to draw this layer itself while it hands over to scaled space (texture plan step 5): the map
        /// (cover, or a deck's shading), the colour (alpha = opacity), x = the deck's shading depth (0 for a cover layer), y = the
        /// drift (u offset), z = the fade it shows with now (0 while hidden), w = the night-side brightness; and the shell's height
        /// above the body's radius in metres (the ground samples the map where its view ray meets the shell). False when gone.
        /// Main thread.
        /// </summary>
        internal bool ForGround(out Texture map, out Color colour, out Vector4 parms, out float shellHeightM)
        {
            map = cover;
            colour = default;
            parms = default;
            shellHeightM = 0;
            if (material == null || cover == null || shell == null || body == null || body.scaledBody == null) return false;
            colour = material.GetColor("_PGColor");
            parms = new Vector4(material.GetFloat("_PGShade"), material.GetFloat("_PGDrift"), Shown ? Opacity : 0, material.GetFloat("_PGNight"));
            // The shell's radius in scaled space, then in metres (scaled space is 1 / ScaleFactor of local space).
            // M1-VERIFY: lossyScale x ScaledSpace.ScaleFactor turns a scaled body's mesh units into metres for our slots.
            double radiusM = shell.bounds.extents.x * body.scaledBody.transform.lossyScale.x * ScaledSpace.ScaleFactor;
            shellHeightM = (float)System.Math.Max(0, radiusM - body.Radius);
            return true;
        }

        private void LateUpdate()
        {
            if (parent == null || own == null || material == null) return;
            if (own.enabled != parent.enabled) own.enabled = parent.enabled;
            Material pm = parent.sharedMaterial;
            Opacity = pm != null && pm.HasProperty("_Opacity") ? pm.GetFloat("_Opacity") : 1f;
            material.SetFloat("_PGOpacity", Opacity);
            CelestialBody star = Sun.Instance != null && Sun.Instance.sun != null ? Sun.Instance.sun : Stars.ActiveStar.StarOf(body);
            if (star != null && star.scaledBody != null) material.SetVector("_PGStarPos", star.scaledBody.transform.position);
            double day = body != null && body.rotationPeriod > 0 ? body.rotationPeriod : 21600;
            double laps = Planetarium.GetUniversalTime() / (day * daysPerLap);
            material.SetFloat("_PGDrift", (float)(laps - System.Math.Floor(laps)));
        }

        private void OnDestroy()
        {
            if (material != null) Destroy(material);
            if (cover != null) Destroy(cover);
            if (shell != null) Destroy(shell);
        }
    }
}
