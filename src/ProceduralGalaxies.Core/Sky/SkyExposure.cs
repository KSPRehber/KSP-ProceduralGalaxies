using System;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.MapData;

namespace ProceduralGalaxies.Core.Sky
{
    /// <summary>
    /// One brightness scale for everything in the sky (docs/p5-plan.md decision 4): resolved stars drawn as quads, stars
    /// and light baked into the far tier, and nebula sprites. A star must look as bright baked as drawn.
    /// <para><b>Unit.</b> Energy is counted in "full-white pixels": one pixel at value 1 on the reference display (60°
    /// vertical field of view on 1 080 lines, the galaxy camera's default; P5 step 0). A point source of magnitude
    /// <see cref="UnitMagnitude"/> carries energy 1: the magnitude where <see cref="SpriteMapping"/> first draws a star fully
    /// opaque at its minimum size. Fainter and brighter sources scale linearly with flux.</para>
    /// <para><b>Drawn stars</b> keep <see cref="SpriteMapping"/>'s perceptual curve (size and alpha). <b>Baked</b> light uses
    /// linear energy: <see cref="TexelValue"/> spreads a source's energy over a texel's solid angle, and
    /// <see cref="RadianceToPixel"/> turns energy per steradian into a pixel value. Values are linear; encode to sRGB once,
    /// at the end (KSP renders in gamma space). Cosmetic: not part of the golden check.</para>
    /// </summary>
    public static class SkyExposure
    {
        /// <summary>Angular size of one reference pixel: 60° over 1 080 lines.</summary>
        public const double ReferencePixelRadians = 60.0 / 1080.0 * Math.PI / 180.0;

        public const double ReferencePixelSolidAngle = ReferencePixelRadians * ReferencePixelRadians;

        /// <summary>The magnitude of energy 1 for a sprite mapping (its limit minus its fade range: 5.0 by default).</summary>
        public static double UnitMagnitude(SpriteMapping sprites) =>
            (sprites ?? throw new ArgumentNullException(nameof(sprites))).LimitingMagnitude - sprites.FadeMagnitudes;

        /// <summary>Linear energy of a point source of apparent magnitude <paramref name="magnitude"/>, in full-white pixels.</summary>
        public static double PointEnergy(double magnitude, SpriteMapping sprites) =>
            DetMath.Pow10(-0.4 * (magnitude - UnitMagnitude(sprites)));

        /// <summary>The magnitude that carries <paramref name="energy"/> full-white pixels.</summary>
        public static double MagnitudeOfEnergy(double energy, SpriteMapping sprites)
        {
            if (!(energy > 0)) return double.PositiveInfinity;
            return UnitMagnitude(sprites) - 2.5 * DetMath.Log10(energy);
        }

        /// <summary>
        /// The linear value a texel of solid angle <paramref name="texelSolidAngle"/> (sr) needs to show
        /// <paramref name="energy"/> full-white pixels in total at reference resolution.
        /// </summary>
        public static double TexelValue(double energy, double texelSolidAngle)
        {
            if (!(texelSolidAngle > 0)) throw new ArgumentOutOfRangeException(nameof(texelSolidAngle));
            return energy * ReferencePixelSolidAngle / texelSolidAngle;
        }

        /// <summary>A surface brightness (full-white-pixel energy per steradian) as a linear pixel value.</summary>
        public static double RadianceToPixel(double energyPerSteradian) => energyPerSteradian * ReferencePixelSolidAngle;

        /// <summary>
        /// The energy a drawn sprite shows (alpha × area in pixels): what a baked stand-in for a visible but unresolved
        /// star should carry, so it matches its drawn neighbours.
        /// </summary>
        public static double SpriteEnergy(double magnitude, SpriteMapping sprites)
        {
            SpriteAppearance a = (sprites ?? throw new ArgumentNullException(nameof(sprites))).Map(magnitude);
            return a.Visible ? a.Alpha * a.SizePx * a.SizePx : 0;
        }
    }
}
