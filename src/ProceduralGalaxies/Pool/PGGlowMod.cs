using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Hooks;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.Rendering;
using UnityEngine;

namespace ProceduralGalaxies.Pool
{
    /// <summary>
    /// Lava glow on a pool slot's terrain close up (docs/p5-plan.md step 9, research 20 §2.3): an extra additive material
    /// on each terrain quad of a lava world (the EVE city-lights pattern), reading the glow mask <see cref="PGTerrainMod"/>
    /// writes to UV4. The stock terrain shader stays as it is. The material sits in the sphere's
    /// <c>materialsForUpdates</c>, so KSP fades it with the terrain (<c>_PlanetOpacity</c>). Appended when a quad is built
    /// (stock resets a reused quad's materials), taken off when it is destroyed, and from every quad on re-skin and park.
    /// Off without the shader bundle.
    /// </summary>
    public sealed class PGGlowMod : PQSMod
    {
        public const int ModOrder = 52;
        public const string ShaderName = "ProceduralGalaxies/GlowPQS";

        /// <summary>Lava colour: orange-red, at most 1 so it reads without HDR.</summary>
        internal static readonly Color LavaColor = new Color(1f, 0.36f, 0.08f, 1f);

        [NonSerialized] private Material material;
        [NonSerialized] private CelestialBody body;
        private readonly HashSet<PQ> quads = new HashSet<PQ>();

        public int Quads => quads.Count;
        public Material Material => material;

        /// <summary>
        /// Glow for this surface (lava worlds only), or none. Called by the re-skinner before the sphere is rebuilt. Whether
        /// and in what colour come from <see cref="GlowLook.For(SurfaceSpec)"/>: today's rule, then the glow contributions of the body's
        /// features (surface features W7; none before surface version 5, so lava glows in <see cref="LavaColor"/> as before).
        /// </summary>
        internal void Configure(TerrainField field, string name)
        {
            Clear();
            if (field == null) return;
            GlowLook glow = GlowLook.For(field.Spec);
            if (!glow.Glows) return;
            Shader shader = ShaderLibrary.Get(ShaderName);
            if (shader == null) return;
            material = new Material(shader) { name = name + " lava glow" };
            SurfaceColor? tint = glow.Color;
            material.SetColor("_PGColor", tint.HasValue ? new Color((float)tint.Value.R, (float)tint.Value.G, (float)tint.Value.B, 1f) : LavaColor);
            // KSP's _PlanetOpacity is a fade-out amount: 0 on the ground, 1 once the terrain has handed over to scaled
            // space (measured in game, step 9: 0 landed, 0.28 at 80 km, 1 at 250 km). The overlay shows as 1 − it.
            material.SetFloat("_PGInvert", 1);
            if (sphere != null && !sphere.materialsForUpdates.Contains(material)) sphere.materialsForUpdates.Add(material);
        }

        public override void OnQuadBuilt(PQ quad)
        {
            if (material == null || quad?.meshRenderer == null) return;
            Material[] mats = quad.meshRenderer.sharedMaterials;
            foreach (Material m in mats) if (m == material) { quads.Add(quad); return; }
            var more = new Material[mats.Length + 1];
            Array.Copy(mats, more, mats.Length);
            more[mats.Length] = material;
            quad.meshRenderer.sharedMaterials = more;
            quads.Add(quad);
        }

        public override void OnQuadDestroy(PQ quad)
        {
            if (quad == null || !quads.Remove(quad)) return;
            TakeOff(quad);
        }

        private void TakeOff(PQ quad)
        {
            if (quad?.meshRenderer == null || material == null) return;
            Material[] mats = quad.meshRenderer.sharedMaterials;
            int keep = 0;
            foreach (Material m in mats) if (m != material) keep++;
            if (keep == mats.Length) return;
            var less = new Material[keep];
            int k = 0;
            foreach (Material m in mats) if (m != material) less[k++] = m;
            quad.meshRenderer.sharedMaterials = less;
        }

        private void Clear()
        {
            foreach (PQ q in quads) TakeOff(q);
            quads.Clear();
            if (material != null)
            {
                sphere?.materialsForUpdates.Remove(material);
                Destroy(material);
            }
            material = null;
        }

        private void LateUpdate()
        {
            if (material == null || sphere == null) return;
            if (body == null) body = sphere.GetComponentInParent<CelestialBody>();
            if (body == null) return;
            CelestialBody star = Stars.ActiveStar.StarOf(body);
            if (star == null || star == body) return;
            Vector3d toStar = (star.position - body.position).normalized;
            material.SetVector("_PGStarDir", new Vector4((float)toStar.x, (float)toStar.y, (float)toStar.z, 0));
        }

        private void OnDestroy() => Clear();
    }
}
