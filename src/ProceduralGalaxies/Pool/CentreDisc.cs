using System.Collections.Generic;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Sky;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.Rendering;
using UnityEngine;

namespace ProceduralGalaxies.Pool
{
    /// <summary>
    /// The galactic centre's look without Singularity (docs/deep-sky-plan.md step 8, DS13): the plain black body plus a
    /// glowing ring in its equatorial plane, from 3 to 20 horizon radii, with the image Singularity's disc uses (a faint glow
    /// in the eye look, the bright ring in the photo look). An annulus <c>PGSlotNNDisc</c> under the black hole's scaled
    /// body, drawn additively by the scaled-space camera, like <see cref="PlanetRings"/>. Hidden while Singularity draws
    /// the black hole (its own disc is lensed); shown again when Singularity is off, missing or not attached (the camera
    /// in the other slot group). Main thread only.
    /// </summary>
    internal static class CentreDisc
    {
        // M1-VERIFY: which of these KSP 1.12.5 ships; stock's coronas use the particle family, so one is expected.
        private static readonly string[] ShaderNames = { "Legacy Shaders/Particles/Additive", "KSP/Particles/Additive", "Particles/Additive" };
        private const int Segments = 256;

        private static readonly Dictionary<int, PGCentreDisc> Discs = new Dictionary<int, PGCentreDisc>();

        /// <summary>The disc of a slot, or null (dev readout).</summary>
        internal static PGCentreDisc Of(PoolSlot slot) => slot != null && Discs.TryGetValue(slot.Definition.Slot, out PGCentreDisc d) && d != null ? d : null;

        /// <summary>Builds the disc when the slot now shows the galactic centre; removes it otherwise.</summary>
        internal static void Set(PoolSlot slot, KspBodySpec spec)
        {
            Remove(slot);
            CelestialBody b = slot?.Body;
            // The black hole itself: S2 shares the centre's address (a child of it), so the kind decides.
            if (spec?.Star == null || spec.Star.Kind != StarKind.BlackHole || !GalacticCentre.IsCentre(spec.Id) || b == null || b.scaledBody == null) return;

            AccretionDiscTexture.Look look = SkySettings.PhotoLook ? AccretionDiscTexture.CentrePhoto : AccretionDiscTexture.CentreEye;
            Shader shader = null;
            string shaderName = null;
            foreach (string n in ShaderNames)
                if ((shader = Shader.Find(n)) != null) { shaderName = n; break; }
            if (shader == null)
            {
                Log.Warn("Centre disc: no additive particle shader found; the galactic centre shows its black body only.");
                return;
            }

            string name = slot.Definition.InternalName + "Disc";
            var go = new GameObject(name) { layer = b.scaledBody.layer };
            go.transform.SetParent(b.scaledBody.transform, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            // Mesh units are body radii, as for planet rings.
            float parentScale = b.scaledBody.transform.lossyScale.x;
            float radiusScaled = (float)(b.Radius / ScaledSpace.ScaleFactor);
            go.transform.localScale = Vector3.one * (parentScale > 0 ? radiusScaled / parentScale : 1);

            Mesh mesh = Annulus(3f, (float)(3 * look.RadiusRatio), name);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;

            const int W = 256, H = 64;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false) { name = name + "Image", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            tex.LoadRawTextureData(AccretionDiscTexture.Build(look, W, H));
            tex.Apply(false, true);
            tex.wrapModeU = TextureWrapMode.Repeat; // around the ring

            var mat = new Material(shader) { name = name, mainTexture = tex, renderQueue = 3010 };
            if (mat.HasProperty("_TintColor")) mat.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.5f)); // × 2 in the shader: the image as is
            mr.sharedMaterial = mat;

            PGCentreDisc disc = go.AddComponent<PGCentreDisc>();
            Diagnostics.LeakWatch.Track(disc, "overlay.centreDisc");
            disc.Init(slot, look.Name, shaderName, mat, tex, mesh);
            Discs[slot.Definition.Slot] = disc;
            Log.Info("Centre disc: " + name + " " + look.Name + ", 3–" + (3 * look.RadiusRatio).ToString("F1") + " horizon radii (" +
                     (3 * b.Radius / 1e9).ToString("F1") + "–" + (3 * look.RadiusRatio * b.Radius / 1e9).ToString("F1") + " Gm), shader " + shaderName +
                     ", layer " + go.layer);
        }

        /// <summary>Removes the slot's disc, if it has one.</summary>
        internal static void Remove(PoolSlot slot)
        {
            if (slot == null || !Discs.TryGetValue(slot.Definition.Slot, out PGCentreDisc disc)) return;
            Discs.Remove(slot.Definition.Slot);
            if (disc != null) Object.Destroy(disc.gameObject);
        }

        /// <summary>
        /// A flat ring in the XZ plane (the body's equator), with u around the ring and v from the inner edge (0) to the outer
        /// (1): the layout of <see cref="AccretionDiscTexture"/>, whose rows run outward. Both faces, for an additive shader
        /// that culls back faces.
        /// </summary>
        private static Mesh Annulus(float inner, float outer, string name)
        {
            int n = Segments + 1;
            var vertices = new Vector3[4 * n];
            var uv = new Vector2[vertices.Length];
            var triangles = new int[12 * Segments];
            for (int i = 0; i <= Segments; i++)
            {
                float a = 2 * Mathf.PI * i / Segments, c = Mathf.Cos(a), s = Mathf.Sin(a), u = (float)i / Segments;
                for (int face = 0; face < 2; face++)
                {
                    int v = face * 2 * n + 2 * i;
                    vertices[v] = new Vector3(inner * c, 0, inner * s);
                    vertices[v + 1] = new Vector3(outer * c, 0, outer * s);
                    uv[v] = new Vector2(u, 0);
                    uv[v + 1] = new Vector2(u, 1);
                }
            }
            for (int i = 0; i < Segments; i++)
            {
                int k = 12 * i, v = 2 * i, w = 2 * n + 2 * i;
                triangles[k] = v; triangles[k + 1] = v + 1; triangles[k + 2] = v + 2;
                triangles[k + 3] = v + 1; triangles[k + 4] = v + 3; triangles[k + 5] = v + 2;
                triangles[k + 6] = w; triangles[k + 7] = w + 2; triangles[k + 8] = w + 1;
                triangles[k + 9] = w + 1; triangles[k + 10] = w + 2; triangles[k + 11] = w + 3;
            }
            var mesh = new Mesh { name = name, vertices = vertices, uv = uv, triangles = triangles };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }

    /// <summary>Shows the centre's disc only while Singularity does not draw the black hole. Owns mesh, material and image.</summary>
    internal sealed class PGCentreDisc : MonoBehaviour
    {
        private PoolSlot slot;
        private Renderer rend;
        private Material material;
        private Texture2D image;
        private Mesh mesh;

        public string LookName { get; private set; }
        public string ShaderName { get; private set; }
        public bool Shown => rend != null && rend.enabled;

        internal void Init(PoolSlot s, string lookName, string shaderName, Material m, Texture2D tex, Mesh discMesh)
        {
            slot = s;
            LookName = lookName;
            ShaderName = shaderName;
            material = m;
            image = tex;
            mesh = discMesh;
            rend = GetComponent<Renderer>();
            LateUpdate();
        }

        private void LateUpdate()
        {
            if (rend == null) return;
            bool show = !Compat.SingularityBlackHoles.IsAttached(slot);
            if (rend.enabled != show) rend.enabled = show;
        }

        private void OnDestroy()
        {
            if (material != null) Destroy(material);
            if (image != null) Destroy(image);
            if (mesh != null) Destroy(mesh);
        }
    }
}
