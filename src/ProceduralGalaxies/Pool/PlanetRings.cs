using System.Collections.Generic;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Rendering;
using UnityEngine;

namespace ProceduralGalaxies.Pool
{
    /// <summary>
    /// Rings of pool planets (docs/p5-plan.md step 7). Each ringed planet gets an annulus <c>PGSlotNNRing</c> under its
    /// scaled body, in the equatorial plane, drawn by KSP's scaled-space camera: in flight, in map view and in the Tracking
    /// Station alike, and hidden with the slot (a parked slot's scaled body is inactive). The material is our ring shader
    /// (planet shadow, forward scattering, fade near the camera); without the shader bundle it falls back to stock's
    /// <c>Legacy Shaders/Transparent/Diffuse</c> with the same profile. The only texture is the generated profile
    /// (512 × 1 texels). Built on re-skin, removed on park and when a spec has no rings. Main thread only.
    /// </summary>
    internal static class PlanetRings
    {
        public const string ShaderName = "ProceduralGalaxies/Ring";
        private const string FallbackShader = "Legacy Shaders/Transparent/Diffuse";
        private const int Segments = 256;

        private static readonly Dictionary<int, PGRing> Rings = new Dictionary<int, PGRing>();

        /// <summary>The ring of a slot, or null.</summary>
        internal static PGRing Of(PoolSlot slot) => slot != null && Rings.TryGetValue(slot.Definition.Slot, out PGRing r) && r != null ? r : null;

        /// <summary>Builds, rebuilds or removes the slot's ring for <paramref name="spec"/>. Call after the scaled mesh is set.</summary>
        internal static void Apply(PoolSlot slot, KspBodySpec spec)
        {
            Remove(slot);
            RingLook look = spec?.Appearance?.Ring;
            CelestialBody b = slot.Body;
            if (look == null || b == null || b.scaledBody == null) return;

            string name = slot.Definition.InternalName + "Ring";
            var go = new GameObject(name) { layer = b.scaledBody.layer };
            go.transform.SetParent(b.scaledBody.transform, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            // Mesh units are planet radii: one unit is the radius in scaled space, whatever scale the scaled body carries.
            float parentScale = b.scaledBody.transform.lossyScale.x;
            float radiusScaled = (float)(b.Radius / ScaledSpace.ScaleFactor);
            go.transform.localScale = Vector3.one * (parentScale > 0 ? radiusScaled / parentScale : 1);

            Mesh mesh = Annulus((float)(look.InnerRadiusM / b.Radius), (float)(look.OuterRadiusM / b.Radius), name);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;

            var tex = new Texture2D(RingLook.ProfileSamples, 1, TextureFormat.RGBA32, false) { name = name + "Profile", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            tex.LoadRawTextureData(look.Profile());
            tex.Apply(false, true);

            Shader shader = ShaderLibrary.Get(ShaderName);
            bool ours = shader != null;
            if (!ours) shader = Shader.Find(FallbackShader);
            var mat = new Material(shader) { name = name, mainTexture = tex };
            if (ours)
            {
                mat.SetFloat("_PGForward", (float)look.ForwardScatter);
            }
            else
            {
                mat.color = Color.white;
                mat.renderQueue = 3010;
            }
            mr.sharedMaterial = mat;

            PGRing ring = go.AddComponent<PGRing>();
            Diagnostics.LeakWatch.Track(ring, "overlay.ring");
            ring.Init(b, look, mat, tex, mesh, ours);
            Rings[slot.Definition.Slot] = ring;

            AtmosphereFromGround afg = b.afg;
            Renderer afgRenderer = afg != null ? afg.GetComponent<Renderer>() : null;
            int afgQueue = afgRenderer != null && afgRenderer.sharedMaterial != null ? afgRenderer.sharedMaterial.renderQueue : -1;
            Log.Info("Rings: " + name + " " + (look.InnerRadiusM / 1000).ToString("F0") + "–" + (look.OuterRadiusM / 1000).ToString("F0") + " km, " +
                     look.Style + ", opacity " + look.Opacity.ToString("F2") + ", shader " + (ours ? ShaderName : FallbackShader) +
                     ", queue " + mat.renderQueue + ", AFG queue " + afgQueue + ", layer " + go.layer);
        }

        /// <summary>Removes the slot's ring, if it has one.</summary>
        internal static void Remove(PoolSlot slot)
        {
            if (slot == null || !Rings.TryGetValue(slot.Definition.Slot, out PGRing ring)) return;
            Rings.Remove(slot.Definition.Slot);
            if (ring != null) Object.Destroy(ring.gameObject);
        }

        /// <summary>
        /// A flat ring in the XZ plane (Unity's equator for a body: its axis is local Y), inner to outer radius, with
        /// u = 0 at the inner edge and 1 at the outer. One face; the shader draws both.
        /// </summary>
        private static Mesh Annulus(float inner, float outer, string name)
        {
            var vertices = new Vector3[2 * (Segments + 1)];
            var uv = new Vector2[vertices.Length];
            var normals = new Vector3[vertices.Length];
            var triangles = new int[6 * Segments];
            for (int i = 0; i <= Segments; i++)
            {
                float a = 2 * Mathf.PI * i / Segments, c = Mathf.Cos(a), s = Mathf.Sin(a);
                vertices[2 * i] = new Vector3(inner * c, 0, inner * s);
                vertices[2 * i + 1] = new Vector3(outer * c, 0, outer * s);
                uv[2 * i] = new Vector2(0, (float)i / Segments);
                uv[2 * i + 1] = new Vector2(1, (float)i / Segments);
                normals[2 * i] = normals[2 * i + 1] = Vector3.up;
            }
            for (int i = 0; i < Segments; i++)
            {
                int k = 6 * i, v = 2 * i;
                triangles[k] = v; triangles[k + 1] = v + 1; triangles[k + 2] = v + 2;
                triangles[k + 3] = v + 1; triangles[k + 4] = v + 3; triangles[k + 5] = v + 2;
            }
            var mesh = new Mesh { name = name, vertices = vertices, uv = uv, normals = normals, triangles = triangles };
            mesh.RecalculateBounds();
            return mesh;
        }
    }

    /// <summary>
    /// Feeds the ring shader each frame: where the planet's star is and the planet's radius in scaled space, and how close
    /// the ring may come to the camera before it fades. Owns the ring's mesh, material and profile.
    /// </summary>
    internal sealed class PGRing : MonoBehaviour
    {
        /// <summary>The ring fades out within this distance of the camera (real metres), fully visible from four times it.</summary>
        public const double FadeNearM = 2000;

        private CelestialBody body;
        private Material material;
        private Renderer rend;
        private Texture2D profile;
        private Mesh mesh;
        private bool ours;

        public Material Material => material;
        public RingLook Look { get; private set; }
        public bool UsesOurShader => ours;

        internal void Init(CelestialBody b, RingLook look, Material m, Texture2D tex, Mesh ringMesh, bool ourShader)
        {
            body = b;
            Look = look;
            material = m;
            profile = tex;
            mesh = ringMesh;
            ours = ourShader;
            rend = GetComponent<Renderer>();
            Feed();
        }

        private void LateUpdate() => Feed();

        private void Feed()
        {
            if (!ours || material == null || body == null) return;
            // Feed the material the renderer draws with now: Scatterer finds "<name>Ring" objects and instances their
            // material (research 22), which would leave our copy unseen and the ring's lighting frozen.
            Material m = rend != null && rend.sharedMaterial != null ? rend.sharedMaterial : material;
            // The star KSP's light comes from, so the ring and the planet are lit alike; else the planet's own star.
            CelestialBody star = Sun.Instance != null && Sun.Instance.sun != null ? Sun.Instance.sun : Stars.ActiveStar.StarOf(body);
            if (star != null && star.scaledBody != null) m.SetVector("_PGStarPos", star.scaledBody.transform.position);
            m.SetFloat("_PGPlanetRadius", (float)(body.Radius / ScaledSpace.ScaleFactor));
            m.SetFloat("_PGFadeNear", (float)(FadeNearM / ScaledSpace.ScaleFactor));
        }

        private void OnDestroy()
        {
            if (material != null) Destroy(material);
            if (profile != null) Destroy(profile);
            if (mesh != null) Destroy(mesh);
        }
    }
}
