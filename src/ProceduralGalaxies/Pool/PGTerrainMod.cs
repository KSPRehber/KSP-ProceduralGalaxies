using ProceduralGalaxies.Core.Terrain;
using UnityEngine;

namespace ProceduralGalaxies.Pool
{
    /// <summary>
    /// Our own terrain PQSMod: surface height and vertex colour from the Core <see cref="TerrainModel"/> and
    /// <see cref="SurfacePalette"/>. One sits under every planet and moon slot's PQS (added by the injector, disabled), and
    /// the reskinner switches it on with the shown body's terrain, switching the template's height and colour mods off.
    /// <para>Heights are bit-identical on every machine (Core determinism), so a landed vessel finds the same ground after
    /// a reload or on another PC. The model is immutable, so building quads on any thread is safe.</para>
    /// <para>Clean-room: written from the stock PQSMod contract (OnVertexBuildHeight adds to vertHeight), not from any mod.</para>
    /// </summary>
    public sealed class PGTerrainMod : PQSMod
    {
        /// <summary>The terrain shown, or null while the template's own terrain is in use.</summary>
        public TerrainModel Model { get; private set; }

        public SurfacePalette Palette { get; private set; }

        /// <summary>
        /// True when the body has a sea but the slot has no ocean PQS (planet slots are Duna clones): the seabed is then
        /// raised to sea level, so the low ground reads as a flat shore instead of dry basins.
        /// </summary>
        public bool ClampToSea { get; private set; }

        public void Show(TerrainModel model, SurfacePalette palette, bool clampToSea)
        {
            Model = model;
            Palette = palette;
            ClampToSea = clampToSea;
            modEnabled = model != null;
        }

        public void Clear()
        {
            Model = null;
            Palette = null;
            ClampToSea = false;
            modEnabled = false;
        }

        // M1-VERIFY: PQS axes. Core assumes +Y is the rotation axis and longitude 0 is +X in data.directionFromCenter, and the
        // scaled-space texture follows that; if the PQS frame differs, terrain and map-view texture would not line up.
        public override void OnVertexBuildHeight(PQS.VertexBuildData data)
        {
            TerrainModel m = Model;
            if (m == null) return;
            Vector3d d = data.directionFromCenter;
            double h = m.Height(d.x, d.y, d.z);
            if (ClampToSea && h < 0) h = 0;
            data.vertHeight += h;
        }

        // M1-VERIFY: vertex colours only show if the template's terrain material uses them (Duna's and Ike's do in stock).
        public override void OnVertexBuild(PQS.VertexBuildData data)
        {
            TerrainModel m = Model;
            SurfacePalette p = Palette;
            if (m == null || p == null) return;
            Vector3d d = data.directionFromCenter;
            double height = data.vertHeight - sphere.radius;
            var (r, g, b, _) = p.ShadeAt(height, d.x, d.y, d.z);
            data.vertColor = new Color((float)r, (float)g, (float)b, 1f);
        }

        public override double GetVertexMaxHeight() => Model?.MaxHeightM ?? 0;

        public override double GetVertexMinHeight() => Model?.MinHeightM ?? 0;
    }
}
