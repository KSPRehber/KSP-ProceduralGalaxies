using System;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.MapData
{
    /// <summary>
    /// Star colour from effective temperature (research 10 §3.6), read from the committed 256-entry table in
    /// StarColorTable.g.cs (tools/gen_star_colors.py: Planck x CIE 1931 2° CMFs, 5800 K white point, sRGB-encoded,
    /// largest channel 1). Nothing is computed from the spectrum at runtime. Thread-safe.
    /// </summary>
    public static partial class StarColor
    {
        private static readonly double LogMin = Math.Log(TableMinK);
        private static readonly double LogSpan = Math.Log(TableMaxK) - Math.Log(TableMinK);

        /// <summary>Blackbody colour; temperatures outside 1000–50 000 K clamp to the table ends.</summary>
        public static SrgbColor FromTemperature(double temperatureK)
        {
            if (double.IsNaN(temperatureK) || temperatureK <= TableMinK) return Entry(0);
            if (temperatureK >= TableMaxK) return Entry(TableEntries - 1);
            double f = (Math.Log(temperatureK) - LogMin) / LogSpan * (TableEntries - 1);
            int i = Math.Min((int)f, TableEntries - 2);
            return SrgbColor.Lerp(Entry(i), Entry(i + 1), f - i);
        }

        /// <summary>
        /// Display colour for a star of a given kind. Main-sequence stars and giants use the blackbody table.
        /// Brown dwarfs are shown deep red shifted toward magenta (alkali absorption makes them look violet, research
        /// 10 §3.6) and dimmed. White dwarfs use their temperature (default 12 000 K when unknown). Neutron stars are
        /// bluish white. Black holes emit nothing (<see cref="SrgbColor.Black"/>; check <see cref="Emits"/>).
        /// </summary>
        public static SrgbColor For(StarKind kind, double temperatureK)
        {
            switch (kind)
            {
                case StarKind.BlackHole:
                    return SrgbColor.Black;
                case StarKind.NeutronStar:
                    return SrgbColor.Lerp(FromTemperature(40_000), SrgbColor.White, 0.35);
                case StarKind.WhiteDwarf:
                    return FromTemperature(temperatureK > 0 ? temperatureK : 12_000);
                case StarKind.BrownDwarf:
                {
                    SrgbColor bb = FromTemperature(temperatureK > 0 ? temperatureK : 1500);
                    var deep = new SrgbColor(0.55f, 0.10f, 0.32f); // dim magenta-red
                    return SrgbColor.Lerp(new SrgbColor(bb.R * 0.75f, bb.G * 0.45f, bb.B * 0.45f), deep, 0.5);
                }
                default:
                    return FromTemperature(temperatureK);
            }
        }

        /// <summary>Colour of an estimate from <see cref="StarEstimate"/>.</summary>
        public static SrgbColor For(in StarEstimate star) => For(star.Kind, star.TemperatureK);

        /// <summary>False for objects that should not be drawn as a light source (black holes).</summary>
        public static bool Emits(StarKind kind) => kind != StarKind.BlackHole;

        private static SrgbColor Entry(int i) => new SrgbColor(TableRgb[3 * i], TableRgb[3 * i + 1], TableRgb[3 * i + 2]);
    }
}
