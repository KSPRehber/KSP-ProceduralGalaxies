using System;

namespace ProceduralGalaxies.Core.Surface
{
    /// <summary>
    /// What the ground is made of at a point (texture plan step 2, docs/texture-plan.md §4.2): weights 0-1 the ground map
    /// bakes for the ground shader, which picks its texture families from them per pixel instead of from the height band.
    /// Cosmetic and new: heights, colours, biomes and glow do not depend on it, so it is versioned with the ground map
    /// (<see cref="GroundMap.Version"/>), not <see cref="SurfaceGenerator.Version"/>. Weights overlap; the shader
    /// normalises them against the ground's own family.
    /// </summary>
    public struct GroundMaterial
    {
        /// <summary>
        /// Bare rock from the landforms' own walls: mesa risers, rift scarps, canyon and caldera walls, talus and fresh
        /// crater interiors in part. The ground map adds steep ground from its own normals (<see cref="GroundMap.RockFromSlope"/>).
        /// </summary>
        public float Rock;
        /// <summary>Loose fines: dune sand, the washes of mesa plains and rift floors, plume fans.</summary>
        public float Fines;
        /// <summary>A crust unlike the ground around it: mesa caprock, the crust of lava lakes, fracture troughs.</summary>
        public float Crust;
        /// <summary>Frost and ice: the polar caps.</summary>
        public float Frost;
        /// <summary>
        /// Metres above the plain of a mesa field (its plateau height times the share of the cliff climbed), everywhere in
        /// the field and 0 outside: the strata table's coordinate. Smooth, so it interpolates between texels.
        /// </summary>
        public float StrataM;
    }

    public sealed partial class TerrainField
    {
        /// <summary>The material weights from this point's marks; <paramref name="cap"/> is the polar cap's cover.</summary>
        private static GroundMaterial Material(in Marks mk, double cap)
        {
            double canyonWall = 4 * mk.Canyon * (1 - mk.Canyon);
            double calderaWall = 4 * mk.Caldera * (1 - mk.Caldera);
            double rock = Math.Max(Math.Max(mk.MesaWall, mk.RiftScarp), Math.Max(canyonWall, calderaWall));
            rock = Math.Max(rock, Math.Max(0.6 * mk.MesaTalus, 0.5 * mk.RayCrater));
            double fines = Math.Max(Math.Max(mk.Dune, mk.Fan), Math.Max(mk.MesaWash, mk.RiftWash));
            double crust = Math.Max(Math.Max(mk.MesaCap, mk.Lake), 0.7 * mk.Stripe);
            return new GroundMaterial
            {
                Rock = Weight(rock),
                Fines = Weight(fines),
                Crust = Weight(crust),
                Frost = Weight(cap),
                StrataM = mk.Mesa > 0 ? (float)Math.Max(0, mk.MesaLevel) : 0f,
            };
        }

        private static float Weight(double v) => v >= 0 ? (v <= 1 ? (float)v : 1f) : 0f; // NaN → 0

        /// <summary>
        /// The colour of each bed of this body's mesa strata, <paramref name="count"/> entries of
        /// <paramref name="metresPerEntry"/> from the plain up, as RGBA bytes (alpha 255): the ground shader's strata table,
        /// looked up by <see cref="GroundMaterial.StrataM"/>. All grey 0.5 when the body has no mesas.
        /// </summary>
        public byte[] StrataTable(int count, double metresPerEntry)
        {
            if (count <= 0) throw new ArgumentOutOfRangeException(nameof(count));
            var table = new byte[count * 4];
            for (int i = 0; i < count; i++)
            {
                SurfaceColor c = _lf != null && _lf.Mesas.Length > 0 ? Bed((i + 0.5) * metresPerEntry) : new SurfaceColor(0.5, 0.5, 0.5);
                table[i * 4] = Byte(c.R);
                table[i * 4 + 1] = Byte(c.G);
                table[i * 4 + 2] = Byte(c.B);
                table[i * 4 + 3] = 255;
            }
            return table;
        }

        /// <summary>The highest strata height any mesa field here reaches, metres (0 without mesas): the table's span.</summary>
        public double StrataTopM
        {
            get
            {
                if (_lf == null) return 0;
                double top = 0;
                foreach (MesaField f in _lf.Mesas) top = Math.Max(top, 1.25 * f.H); // plateau height varies by ±25 %
                return top;
            }
        }

        private static byte Byte(double v) => (byte)(v <= 0 ? 0 : v >= 1 ? 255 : (int)(v * 255 + 0.5));
    }
}
