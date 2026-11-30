using ProceduralGalaxies.Core.Model;
using UnityEngine;

namespace ProceduralGalaxies.UI
{
    /// <summary>
    /// Data colours (docs/ui/ui-design.md §2.1): what a star or body *is*, not how the
    /// interface looks. Kept apart from <see cref="Theme"/> so Theme stays a copy of
    /// Boundless Missions'. Values are sRGB, used directly (KSP renders in gamma space).
    /// </summary>
    internal static class GalaxyPalette
    {
        // ── Star colour per spectral class (blackbody approximations) ───────
        /// <summary>--sc-bd · #c2643c</summary>
        public static readonly Color BrownDwarf = Hex(0xc2643c);
        /// <summary>--sc-m · #ffb56c</summary>
        public static readonly Color ClassM = Hex(0xffb56c);
        /// <summary>--sc-k · #ffd2a1</summary>
        public static readonly Color ClassK = Hex(0xffd2a1);
        /// <summary>--sc-g · #fff4ea</summary>
        public static readonly Color ClassG = Hex(0xfff4ea);
        /// <summary>--sc-f · #f8f7ff</summary>
        public static readonly Color ClassF = Hex(0xf8f7ff);
        /// <summary>--sc-a · #cad7ff</summary>
        public static readonly Color ClassA = Hex(0xcad7ff);
        /// <summary>--sc-b · #aabfff</summary>
        public static readonly Color ClassB = Hex(0xaabfff);
        /// <summary>--sc-o · #9bb0ff</summary>
        public static readonly Color ClassO = Hex(0x9bb0ff);

        // ── Body-type pips ──────────────────────────────────────────────────
        /// <summary>--body-rocky · #b8997a</summary>
        public static readonly Color BodyRocky = Hex(0xb8997a);
        /// <summary>--body-gas · #d9b77e</summary>
        public static readonly Color BodyGas = Hex(0xd9b77e);
        /// <summary>--body-ice · #9cc7d9</summary>
        public static readonly Color BodyIce = Hex(0x9cc7d9);
        /// <summary>--body-moon · #8f8f8f</summary>
        public static readonly Color BodyMoon = Hex(0x8f8f8f);

        /// <summary>The star colour for a spectral class.</summary>
        public static Color Star(SpectralClass c)
        {
            switch (c)
            {
                case SpectralClass.BrownDwarf: return BrownDwarf;
                case SpectralClass.M: return ClassM;
                case SpectralClass.K: return ClassK;
                case SpectralClass.G: return ClassG;
                case SpectralClass.F: return ClassF;
                case SpectralClass.A: return ClassA;
                case SpectralClass.B: return ClassB;
                case SpectralClass.O: return ClassO;
                default: return ClassG;
            }
        }

        private static Color Hex(int rgb) => new Color(
            ((rgb >> 16) & 0xff) / 255f, ((rgb >> 8) & 0xff) / 255f, (rgb & 0xff) / 255f, 1f);
    }
}
