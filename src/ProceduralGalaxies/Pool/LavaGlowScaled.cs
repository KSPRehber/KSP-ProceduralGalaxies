using System.Collections.Generic;
using ProceduralGalaxies.Rendering;
using UnityEngine;

namespace ProceduralGalaxies.Pool
{
    /// <summary>
    /// Lava glow from afar (docs/p5-plan.md step 9, research 20 §2.2–2.3): a child of a lava world's scaled body that draws
    /// the same mesh a hair larger with our additive glow shader and the generated glow map (R8, the scaled UV layout).
    /// <see cref="GlowOverlay"/> copies the body's fade every frame: <c>ScaledSpaceFader</c> drives only the body's own
    /// renderer. Built with the scaled textures (<see cref="ScaledLooks"/>), removed on park and for other kinds.
    /// </summary>
    internal static class LavaGlowScaled
    {
        private static readonly Dictionary<int, GlowOverlay> Overlays = new Dictionary<int, GlowOverlay>();

        internal static GlowOverlay Of(PoolSlot slot) => slot != null && Overlays.TryGetValue(slot.Definition.Slot, out GlowOverlay g) && g != null ? g : null;

        /// <summary>Shows <paramref name="mask"/> (R8 with mips, <paramref name="width"/> × width/2) on the slot, or removes the glow when null.</summary>
        internal static void Apply(PoolSlot slot, byte[] mask, int width)
        {
            Remove(slot);
            CelestialBody b = slot?.Body;
            Shader shader = ShaderLibrary.Get("ProceduralGalaxies/GlowScaled");
            if (mask == null || b == null || b.scaledBody == null || shader == null) return;
            MeshFilter parentFilter = b.scaledBody.GetComponent<MeshFilter>();
            Renderer parent = b.scaledBody.GetComponent<Renderer>();
            if (parentFilter == null || parent == null) return;

            string name = slot.Definition.InternalName + "Glow";
            var tex = new Texture2D(width, width / 2, TextureFormat.R8, true, true) { name = name, wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp };
            tex.LoadRawTextureData(mask);
            tex.Apply(false, true);
            var mat = new Material(shader) { name = name, mainTexture = tex };
            mat.SetColor("_PGColor", PGGlowMod.LavaColor);

            var go = new GameObject(name) { layer = b.scaledBody.layer };
            go.transform.SetParent(b.scaledBody.transform, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one * 1.0008f; // just over the surface: no fighting with it
            go.AddComponent<MeshFilter>().sharedMesh = parentFilter.sharedMesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            GlowOverlay g = go.AddComponent<GlowOverlay>();
            Diagnostics.LeakWatch.Track(g, "overlay.glow");
            g.Init(b, parent, parentFilter, r, mat, tex);
            Overlays[slot.Definition.Slot] = g;
            Log.Info("Glow: " + name + " from afar, " + width + "x" + (width / 2) + " mask");
        }

        internal static void Remove(PoolSlot slot)
        {
            if (slot == null || !Overlays.TryGetValue(slot.Definition.Slot, out GlowOverlay g)) return;
            Overlays.Remove(slot.Definition.Slot);
            if (g != null) Object.Destroy(g.gameObject);
        }
    }

    /// <summary>Keeps a glow overlay in step with its scaled body: shown when it is, faded as it is, lit by the same star.</summary>
    internal sealed class GlowOverlay : MonoBehaviour
    {
        private CelestialBody body;
        private Renderer parent, own;
        private MeshFilter parentFilter, ownFilter;
        private Material material;
        private Texture2D mask;

        public float Opacity { get; private set; }
        public bool Shown => own != null && own.enabled;

        internal void Init(CelestialBody b, Renderer parentRenderer, MeshFilter parentMesh, Renderer renderer, Material m, Texture2D tex)
        {
            body = b;
            parent = parentRenderer;
            parentFilter = parentMesh;
            own = renderer;
            ownFilter = GetComponent<MeshFilter>();
            material = m;
            mask = tex;
            LateUpdate();
        }

        private void LateUpdate()
        {
            if (parent == null || own == null || material == null) return;
            if (own.enabled != parent.enabled) own.enabled = parent.enabled;
            if (parentFilter != null && ownFilter != null && ownFilter.sharedMesh != parentFilter.sharedMesh) ownFilter.sharedMesh = parentFilter.sharedMesh;
            Material pm = parent.sharedMaterial;
            Opacity = pm != null && pm.HasProperty("_Opacity") ? pm.GetFloat("_Opacity") : 1f;
            material.SetFloat("_PGOpacity", Opacity);
            CelestialBody star = Sun.Instance != null && Sun.Instance.sun != null ? Sun.Instance.sun : Stars.ActiveStar.StarOf(body);
            if (star != null && star.scaledBody != null) material.SetVector("_PGStarPos", star.scaledBody.transform.position);
        }

        private void OnDestroy()
        {
            if (material != null) Destroy(material);
            if (mask != null) Destroy(mask);
        }
    }
}
