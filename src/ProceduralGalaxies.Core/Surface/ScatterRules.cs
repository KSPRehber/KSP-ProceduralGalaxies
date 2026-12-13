using System;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Surface.Hooks;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface
{
    /// <summary>Which stock scatter asset a body's rocks borrow (meshes and materials stay stock; only the tint is ours).</summary>
    public enum ScatterAsset
    {
        /// <summary>A grey boulder (the Mun's).</summary>
        Rock,
        /// <summary>An icy boulder (Minmus').</summary>
        IceRock,
        /// <summary>A dark, rough boulder (Ike's).</summary>
        DarkRock,
    }

    /// <summary>How a body's surface is scattered with rocks (docs/p5-plan.md step 8). Cosmetic: no colliders, no golden.</summary>
    public sealed class ScatterStyle
    {
        public ScatterStyle(ScatterAsset asset, SurfaceColor tint, double density)
        {
            Asset = asset;
            Tint = tint;
            Density = density;
        }

        public ScatterAsset Asset { get; }
        /// <summary>Multiplied into the stock material's colour.</summary>
        public SurfaceColor Tint { get; }
        /// <summary>Share of a quad's rock slots filled where the biome weight is 1 and the player's factor is 1 (0–1).</summary>
        public double Density { get; }
    }

    /// <summary>
    /// Taste rules for scatter: what each kind of world strews about and where. Rocks gather in craters and on mountains,
    /// thin out on plains and shores, never lie under the sea, and slide off steep slopes. The tint comes from the
    /// surface's own colours, so rocks match the ground they lie on. Pure; the plugin places the rocks.
    /// </summary>
    public static class ScatterRules
    {
        /// <summary>Rock slots per max-level quad, as stock's boulder scatters (maxScatter 20).</summary>
        public const int MaxPerQuad = 20;

        /// <summary>The style for a surface, or null for kinds without rocks.</summary>
        public static ScatterStyle? For(SurfaceSpec spec)
        {
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            return For(spec, CosmeticHooks.For(spec));
        }

        /// <summary>
        /// The style with <paramref name="hooks"/>' scatter rules applied after today's (surface features W7; the overload
        /// above uses the body's hooks from the Core registry, none before surface version 5).
        /// </summary>
        public static ScatterStyle? For(SurfaceSpec spec, CosmeticHooks hooks)
        {
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            if (hooks == null) throw new ArgumentNullException(nameof(hooks));
            ScatterStyle? style = Base(spec);
            return hooks.ScatterRules.Count == 0 ? style : hooks.Scatter(style, spec);
        }

        /// <summary>Today's style for <paramref name="spec"/>, before any feature's scatter rule (surface features W7).</summary>
        private static ScatterStyle? Base(SurfaceSpec spec)
        {
            switch (spec.Style) // looks phase B2; taste
            {
                case SurfaceStyle.Desert: // sand seas: few rocks
                    return new ScatterStyle(ScatterAsset.Rock, Tint(spec.MidColor, spec.HighColor, 0.35), 0.35);
                case SurfaceStyle.Carbon:
                case SurfaceStyle.DarkRubble:
                    return new ScatterStyle(ScatterAsset.DarkRock, Tint(spec.LowColor, spec.MidColor, 0.4), 0.9);
                case SurfaceStyle.Sulfur:
                    return new ScatterStyle(ScatterAsset.DarkRock, Tint(spec.LowColor, spec.AccentColor, 0.3), 0.5);
            }
            switch (spec.Kind)
            {
                case BodyKind.Rocky:
                case BodyKind.Moon:
                    return new ScatterStyle(ScatterAsset.Rock, Tint(spec.MidColor, spec.HighColor, 0.35), 0.8);
                case BodyKind.Ocean:
                    return new ScatterStyle(ScatterAsset.Rock, Tint(spec.MidColor, spec.HighColor, 0.35), 0.45);
                case BodyKind.Lava:
                    return new ScatterStyle(ScatterAsset.DarkRock, Tint(spec.LowColor, spec.MidColor, 0.3), 0.6);
                case BodyKind.Ice:
                case BodyKind.IcyMoon:
                    return new ScatterStyle(ScatterAsset.IceRock, Tint(spec.HighColor, spec.PolarColor, 0.5), 0.5);
                default:
                    return null;
            }
        }

        /// <summary>
        /// How likely a rock is at a point, 0–1: by biome, times a slope factor (rocks rest on gentle slopes and gather at
        /// the foot of steeper ones; above 45° they slide off). <paramref name="underwater"/> points get none.
        /// </summary>
        public static double Weight(BiomeCategory biome, double slopeDeg, bool underwater)
        {
            if (underwater) return 0;
            double b;
            switch (biome)
            {
                case BiomeCategory.Water: return 0;
                case BiomeCategory.Craters: b = 1.0; break;
                case BiomeCategory.Mountains: b = 0.9; break;
                case BiomeCategory.Highlands: b = 0.8; break;
                case BiomeCategory.Midlands: b = 0.6; break;
                case BiomeCategory.Lowlands: b = 0.45; break;
                case BiomeCategory.Poles: b = 0.4; break;
                case BiomeCategory.Shores: b = 0.3; break;
                case BiomeCategory.Canyons: b = 1.0; break;   // rock fall under the walls
                case BiomeCategory.Volcanoes: b = 0.7; break;
                case BiomeCategory.Basins: b = 0.45; break;   // smooth floors, like lowlands
                case BiomeCategory.Dunes: b = 0.05; break;    // loose sand buries rocks
                case BiomeCategory.Mesas: b = 0.9; break;     // talus under the cliffs
                case BiomeCategory.RiftFloor: b = 0.6; break;
                case BiomeCategory.Rays: b = 0.9; break;      // fresh ejecta blocks
                case BiomeCategory.Vents: b = 0.5; break;
                case BiomeCategory.LavaLake: return 0;        // molten
                default: b = 0.5; break;
            }
            double s = slopeDeg <= 15 ? 1 + slopeDeg / 50
                     : slopeDeg <= 45 ? 1.3 - 1.1 * Smooth((slopeDeg - 15) / 30)
                     : 0.2 * Math.Max(0, 1 - (slopeDeg - 45) / 25);
            return DetMath.Clamp(b * s, 0, 1);
        }

        /// <summary>
        /// Where a rock's size falls between the asset's smallest and largest, from a uniform draw: u^1.5, a little more
        /// small rocks than stock's even spread (u³ made most of them pebbles nobody saw).
        /// </summary>
        public static double SizeShare(double u) => u <= 0 ? 0 : u >= 1 ? 1 : u * Math.Sqrt(u);

        private static double Smooth(double t)
        {
            t = DetMath.Clamp(t, 0, 1);
            return t * t * (3 - 2 * t);
        }

        // A colour between two surface colours, brightened toward a mid grey so a stock rock texture stays readable.
        private static SurfaceColor Tint(SurfaceColor a, SurfaceColor b, double t)
        {
            SurfaceColor c = SurfaceColor.Lerp(a, b, t);
            double m = Math.Max(c.R, Math.Max(c.G, c.B));
            double k = m > 0 ? Math.Min(1.6, 0.85 / m) : 1;
            return new SurfaceColor(DetMath.Clamp(c.R * k, 0, 1), DetMath.Clamp(c.G * k, 0, 1), DetMath.Clamp(c.B * k, 0, 1));
        }
    }
}
