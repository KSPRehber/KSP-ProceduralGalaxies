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

        /// <summary>Highest the shell is drawn above the scaled surface, as a share of the radius (taste).</summary>
        private const double MaxShellHeight = 0.005;

        /// <summary>Whether the mod draws its own clouds: not while EVE Redux gets the generated layers (<see cref="Compat.EveClouds"/>).</summary>
        internal static bool Wanted => !Compat.EveClouds.Active;

        internal static CloudOverlay Of(PoolSlot slot) => slot != null && Layers.TryGetValue(slot.Definition.Slot, out CloudOverlay c) && c != null ? c : null;

        /// <summary>Shows <paramref name="cover"/> (R8 with mips, width × width/2) as <paramref name="look"/>'s layer, or removes it when null.</summary>
        internal static void Apply(PoolSlot slot, CloudLook look, byte[] cover, int width)
        {
            Remove(slot);
            CelestialBody b = slot?.Body;
            Shader shader = ShaderLibrary.Get("ProceduralGalaxies/CloudScaled");
            if (look == null || cover == null || b == null || b.scaledBody == null || shader == null || !Wanted) return;
            MeshFilter parentFilter = b.scaledBody.GetComponent<MeshFilter>();
            Renderer parent = b.scaledBody.GetComponent<Renderer>();
            if (parentFilter == null || parentFilter.sharedMesh == null || parent == null) return;

            string name = slot.Definition.InternalName + "Clouds";
            // KSP's small worlds have deep air: the real cloud height can be 3 % of the radius, which shows as a second
            // hard edge around the planet. The shell is drawn no higher than MaxShellHeight of the radius.
            Mesh shell = Shell(parentFilter.sharedMesh, 1 + System.Math.Min(look.AltitudeM / b.Radius, MaxShellHeight), name);
            if (shell == null) return;
            var tex = new Texture2D(width, width / 2, TextureFormat.R8, true, true) { name = name, wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp, anisoLevel = 4 };
            tex.LoadRawTextureData(cover);
            tex.Apply(false, true);
            var mat = new Material(shader) { name = name, mainTexture = tex };
            mat.SetColor("_PGColor", new Color((float)look.Color.R, (float)look.Color.G, (float)look.Color.B, (float)look.Opacity));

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
            c.Init(b, parent, r, mat, tex, shell, look);
            Layers[slot.Definition.Slot] = c;
            Log.Info("Clouds: " + name + " " + look.Kind + ", cover " + look.Coverage.ToString("F2") + ", " + width + "x" + (width / 2) +
                     " at " + look.AltitudeM.ToString("F0") + " m");
        }

        internal static void Remove(PoolSlot slot)
        {
            if (slot == null || !Layers.TryGetValue(slot.Definition.Slot, out CloudOverlay c)) return;
            Layers.Remove(slot.Definition.Slot);
            if (c != null) Object.Destroy(c.gameObject);
        }

        /// <summary>
        /// The parent mesh made smooth: each vertex moved along its direction to the median vertex radius times
        /// <paramref name="scale"/>, normals pointing out; UVs and triangles kept, so the cover map uses the scaled layout.
        /// </summary>
        private static Mesh Shell(Mesh parent, double scale, string name)
        {
            Vector3[] v = parent.vertices;
            if (v == null || v.Length == 0) return null;
            var lengths = new float[v.Length];
            for (int i = 0; i < v.Length; i++) lengths[i] = v[i].magnitude;
            System.Array.Sort(lengths);
            float radius = lengths[lengths.Length / 2] * (float)scale;
            var n = new Vector3[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                n[i] = v[i].sqrMagnitude > 0 ? v[i].normalized : Vector3.up;
                v[i] = n[i] * radius;
            }
            var m = new Mesh { name = name };
            if (v.Length > 65535) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.vertices = v;
            m.normals = n;
            m.uv = parent.uv;
            m.triangles = parent.triangles;
            m.RecalculateBounds();
            return m;
        }
    }

    /// <summary>Keeps a cloud layer in step with its scaled body: shown when it is, faded as it is, lit by the same star, drifting.</summary>
    internal sealed class CloudOverlay : MonoBehaviour
    {
        /// <summary>The clouds lap the body once every this many of its days (taste).</summary>
        private const double DaysPerLap = 8;

        private CelestialBody body;
        private Renderer parent, own;
        private Material material;
        private Texture2D cover;
        private Mesh shell;

        public CloudLook Look { get; private set; }
        public float Opacity { get; private set; }
        public bool Shown => own != null && own.enabled;

        internal void Init(CelestialBody b, Renderer parentRenderer, Renderer renderer, Material m, Texture2D tex, Mesh mesh, CloudLook look)
        {
            body = b;
            parent = parentRenderer;
            own = renderer;
            material = m;
            cover = tex;
            shell = mesh;
            Look = look;
            LateUpdate();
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
            double laps = Planetarium.GetUniversalTime() / (day * DaysPerLap);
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
