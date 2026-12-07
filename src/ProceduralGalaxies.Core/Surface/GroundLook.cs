using System;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface
{
    /// <summary>
    /// A kind of ground seen from a few metres (looks phase B5, research 24 §4.1): one tileable detail texture pair each
    /// (<see cref="GroundTextures"/>). The textures are near-neutral grey; the terrain's vertex colour gives the hue.
    /// </summary>
    public enum GroundFamily
    {
        /// <summary>Grey dust with pebbles and small craterlets (Moon-like).</summary>
        Regolith = 0,
        /// <summary>Dark fractured rock: jointed plates with vesicles.</summary>
        Basalt = 1,
        /// <summary>Fine dust with faint ripples and a few dark rocks (Mars-like plains).</summary>
        RustDust = 2,
        /// <summary>Wind ripples in sand.</summary>
        Sand = 3,
        /// <summary>Fine, clumpy dark dust.</summary>
        CarbonSoot = 4,
        /// <summary>Crust of curled plates with cracks between them.</summary>
        SulfurCrust = 5,
        /// <summary>Smooth ice with a network of fractures.</summary>
        WaterIce = 6,
        /// <summary>Granular frost in pillowed cells.</summary>
        NitrogenFrost = 7,
        /// <summary>Soft snow with wind-cut ridges.</summary>
        Snow = 8,
        /// <summary>Fine earth with clods, small stones and dark tufts (plants as texture only).</summary>
        Soil = 9,
        /// <summary>Angular gravel and stones, for slopes.</summary>
        Scree = 10,
        /// <summary>Layered rock with joints, for steep faces.</summary>
        Cliff = 11,
    }

    /// <summary>
    /// The close-up ground of a solid body (looks phase B5, research 24 §4.1): which <see cref="GroundFamily"/> the ground
    /// shader draws in the low, mid and high height bands (vertex alpha) and on steep slopes, and how this body varies
    /// them (tile size, orientation, contrast, relief). Derived from the stored <see cref="SurfaceSpec"/>, so nothing new
    /// is saved; cosmetic, so it is versioned here (<see cref="Version"/>) and not in the golden file.
    /// <para>Families follow the style first, then the kind for <see cref="SurfaceStyle.Classic"/>; every style and kind
    /// gives four valid families, whatever the combination. Taste.</para>
    /// </summary>
    public sealed class GroundLook
    {
        /// <summary>Bump when the families or the variation of an existing body change. 2: material slots (texture plan step 4).</summary>
        public const int Version = 2;

        private const ulong GroundStream = 40;

        /// <summary>Range of the finest tile, metres (the textures are drawn for about 2 m). Taste.</summary>
        public const double MinTileM = 1.6, MaxTileM = 2.6;

        private GroundLook(GroundFamily low, GroundFamily mid, GroundFamily high, GroundFamily steep, double tileM, int quarterTurns,
            bool mirrored, double contrast, double grain)
        {
            Low = low;
            Mid = mid;
            High = high;
            Steep = steep;
            TileM = tileM;
            PeriodM = WrappedCoords.PeriodFor(tileM);
            QuarterTurns = quarterTurns;
            Mirrored = mirrored;
            Contrast = contrast;
            Grain = grain;
        }

        /// <summary>Family of the low band (vertex alpha near 0): plains, basins, shores on ocean worlds.</summary>
        public GroundFamily Low { get; }
        /// <summary>Family of the middle band.</summary>
        public GroundFamily Mid { get; }
        /// <summary>Family of the high band (vertex alpha near 1).</summary>
        public GroundFamily High { get; }
        /// <summary>Family on steep slopes, in every band.</summary>
        public GroundFamily Steep { get; }

        /// <summary>Size of the finest detail tile on the ground, metres; coarser scales are doublings of it.</summary>
        public double TileM { get; }
        /// <summary>The wrap period of this body's texture coordinate (<see cref="WrappedCoords.PeriodFor"/>).</summary>
        public double PeriodM { get; }

        // Every size below is fixed in the world, whatever the camera does (owner review 2026-12-05: the texture must not
        // change with distance, only lose detail), and divides the period (P / a whole number) so the quad seams stay
        // hidden (WrappedCoords).

        /// <summary>
        /// The second tiling of the family textures, about 2.7 × <see cref="TileM"/> (P / 379): laid with the first under a
        /// weight that wanders with the large-scale texture, so neither repeats visibly and stones come in two sizes.
        /// </summary>
        public double Tile2M => PeriodM / Tile2Divisor;

        /// <summary>The near layer of <see cref="GroundMacro"/>: P / 8, about 200–330 m (patches of tens of metres).</summary>
        public double MacroTileM => PeriodM / 8;

        /// <summary>
        /// The middle layer of <see cref="GroundMacro"/>: P / 3, about 550–890 m. Not a doubling of the near layer, so the
        /// near layer's patches, which alone repeated visibly from a few hundred metres up (owner, 2026-12-05), line up
        /// with it only once a period.
        /// </summary>
        public double MacroMidTileM => PeriodM / 3;

        /// <summary>The far layer of <see cref="GroundMacro"/>: the period itself, about 1.6–2.7 km (patches of hundreds of metres).</summary>
        public double MacroFarTileM => PeriodM;

        private const int Tile2Divisor = 379;
        /// <summary>
        /// Quarter turns (0–3) of the textures in their projection planes. Quarter turns and mirroring keep the period
        /// lattice, so the quad seams stay hidden; other angles would not.
        /// </summary>
        public int QuarterTurns { get; }
        /// <summary>Whether the textures are mirrored (u flipped) before turning.</summary>
        public bool Mirrored { get; }
        /// <summary>Multiplier on the albedo's departure from neutral, about 0.8–1.2.</summary>
        public double Contrast { get; }
        /// <summary>Multiplier on the normal maps' strength (how hard the small relief shades), about 0.75–1.25.</summary>
        public double Grain { get; }

        /// <summary>The four families in band order: low, mid, high, steep.</summary>
        public GroundFamily[] Families => new[] { Low, Mid, High, Steep };

        /// <summary>
        /// Which band slot (0 low, 1 mid, 2 high; −1 none) draws the ground map's loose fines, its crust and its frost (texture
        /// plan step 4): the ground shader moves those materials' share of a pixel to that slot's family, whatever the height
        /// band says. Rock goes to the steep slot. Fines: the first slot with sand, dust, soot or soil; crust: the highest slot
        /// with basalt, sulfur crust, regolith or water ice (caprock and lava crust are hard and dark); frost: the first slot
        /// with snow or nitrogen frost.
        /// </summary>
        public int FinesSlot => FirstSlot(GroundFamily.Sand, GroundFamily.RustDust, GroundFamily.CarbonSoot, GroundFamily.Soil);

        public int CrustSlot
        {
            get
            {
                GroundFamily[] f = Families;
                for (int i = 2; i >= 0; i--)
                    if (f[i] == GroundFamily.Basalt || f[i] == GroundFamily.SulfurCrust || f[i] == GroundFamily.Regolith || f[i] == GroundFamily.WaterIce) return i;
                return -1;
            }
        }

        public int FrostSlot => FirstSlot(GroundFamily.Snow, GroundFamily.NitrogenFrost);

        private int FirstSlot(params GroundFamily[] kinds)
        {
            GroundFamily[] f = Families;
            for (int i = 0; i < 3; i++)
                if (Array.IndexOf(kinds, f[i]) >= 0) return i;
            return -1;
        }

        /// <summary>The ground of <paramref name="spec"/>. Pure: the same spec always gives the same look.</summary>
        public static GroundLook For(SurfaceSpec spec)
        {
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            Pick(spec, out GroundFamily low, out GroundFamily mid, out GroundFamily high, out GroundFamily steep);
            // Whatever the style says: the low band of an ocean world starts at the waterline (shores), and icy kinds
            // have no soil.
            if (spec.HasOcean) low = GroundFamily.Sand;
            if (spec.Kind == BodyKind.Ice || spec.Kind == BodyKind.IcyMoon)
            {
                if (low == GroundFamily.Soil) low = GroundFamily.WaterIce;
                if (mid == GroundFamily.Soil) mid = GroundFamily.WaterIce;
                if (high == GroundFamily.Soil) high = GroundFamily.Snow;
            }
            // Fixed draw order; append new draws at the end.
            var d = new Draw(AddressHash.Combine(spec.Seed, GroundStream));
            double tile = MinTileM + (MaxTileM - MinTileM) * d.Uniform();
            int turns = d.Int(0, 3);
            bool mirrored = d.Uniform() < 0.5;
            double contrast = d.Range(0.8, 1.2);
            double grain = d.Range(0.75, 1.25);
            return new GroundLook(low, mid, high, steep, tile, turns, mirrored, contrast, grain);
        }

        /// <summary>
        /// Low, mid, high and steep families. Steep faces are layered cliffs where the body has mountain ranges or canyons
        /// and scree (talus) elsewhere, with style exceptions. Snow goes only on icy kinds and styles, whose heights are
        /// frosted anyway: polar caps follow latitude, which the shader does not see, so snow in the high band of a
        /// capped rocky or ocean world would lie on grey equatorial peaks. Taste.
        /// </summary>
        private static void Pick(SurfaceSpec s, out GroundFamily low, out GroundFamily mid, out GroundFamily high, out GroundFamily steep)
        {
            bool walls = s.HasMountains || s.Features.CanyonCount > 0 || s.Landforms.MesaFieldCount > 0 || s.Landforms.RiftCount > 0;
            GroundFamily rockFace = walls ? GroundFamily.Cliff : GroundFamily.Scree;
            switch (s.Style)
            {
                case SurfaceStyle.IronRed: // dust plains, rock-strewn midlands, dark basalt heights
                    Set(GroundFamily.RustDust, GroundFamily.Regolith, GroundFamily.Basalt, rockFace, out low, out mid, out high, out steep);
                    return;
                case SurfaceStyle.Desert: // dune seas, dark rocky uplands, layered mesas
                    Set(GroundFamily.Sand, GroundFamily.Sand, GroundFamily.Basalt, GroundFamily.Cliff, out low, out mid, out high, out steep);
                    return;
                case SurfaceStyle.Carbon:
                    Set(GroundFamily.CarbonSoot, GroundFamily.CarbonSoot, GroundFamily.Basalt, rockFace, out low, out mid, out high, out steep);
                    return;
                case SurfaceStyle.Sulfur: // crusted plains, frost on the heights, lava scarps
                    Set(GroundFamily.SulfurCrust, GroundFamily.SulfurCrust, GroundFamily.NitrogenFrost, walls ? GroundFamily.Cliff : GroundFamily.Basalt,
                        out low, out mid, out high, out steep);
                    return;
                case SurfaceStyle.Nitrogen: // nitrogen plains, water-ice bedrock, frost-capped peaks (Pluto)
                    Set(GroundFamily.NitrogenFrost, GroundFamily.WaterIce, GroundFamily.Snow, rockFace, out low, out mid, out high, out steep);
                    return;
                case SurfaceStyle.TigerStripes: // fresh plume snow over cracked ice
                    Set(GroundFamily.WaterIce, GroundFamily.Snow, GroundFamily.Snow, rockFace, out low, out mid, out high, out steep);
                    return;
                case SurfaceStyle.Archipelago: // beaches, soil, volcanic heights, sea cliffs
                    Set(GroundFamily.Sand, GroundFamily.Soil, GroundFamily.Basalt, GroundFamily.Cliff, out low, out mid, out high, out steep);
                    return;
                case SurfaceStyle.DarkRubble:
                    Set(GroundFamily.Regolith, GroundFamily.Scree, GroundFamily.Basalt, GroundFamily.Scree, out low, out mid, out high, out steep);
                    return;
            }
            // Classic (and any style this build does not know): the kind's ground.
            switch (s.Kind)
            {
                case BodyKind.Lava:
                    Set(GroundFamily.Basalt, GroundFamily.Basalt, GroundFamily.Scree, walls ? GroundFamily.Cliff : GroundFamily.Basalt,
                        out low, out mid, out high, out steep);
                    return;
                case BodyKind.Ocean: // shores at the low band (it starts at sea level), soil inland, stony heights
                    Set(GroundFamily.Sand, GroundFamily.Soil, GroundFamily.Regolith, rockFace,
                        out low, out mid, out high, out steep);
                    return;
                case BodyKind.Ice:
                case BodyKind.IcyMoon:
                    Set(GroundFamily.WaterIce, GroundFamily.WaterIce, GroundFamily.Snow, rockFace, out low, out mid, out high, out steep);
                    return;
                case BodyKind.Moon:
                    Set(GroundFamily.Regolith, GroundFamily.Regolith, GroundFamily.Scree, rockFace, out low, out mid, out high, out steep);
                    return;
                default: // Rocky, and anything else with a surface: dust (rusty where the lowland colour is), rock heights
                    bool rusty = s.LowColor.R - s.LowColor.B > 0.15;
                    Set(rusty ? GroundFamily.RustDust : GroundFamily.Regolith, GroundFamily.Regolith, GroundFamily.Basalt, rockFace,
                        out low, out mid, out high, out steep);
                    return;
            }
        }

        private static void Set(GroundFamily a, GroundFamily b, GroundFamily c, GroundFamily d,
            out GroundFamily low, out GroundFamily mid, out GroundFamily high, out GroundFamily steep)
        {
            low = a;
            mid = b;
            high = c;
            steep = d;
        }

        public override string ToString() =>
            Low + " / " + Mid + " / " + High + " / steep " + Steep + ", tile " +
            TileM.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " m";
    }
}
