using System;
using ProceduralGalaxies.Core.Surface.State;

namespace ProceduralGalaxies.Core.Surface.Features
{
    /// <summary>
    /// The dominant themes of each regime (research 30 §8.2 "Dominant theme"; §3.3 regime table and §8.3 signature table
    /// for which families lead where). The dead-lid split is weighted (impact the most common); the others are even.
    /// </summary>
    public static class Themes
    {
        private static readonly Theme[] DeadLid = { Theme.Impact, Theme.Mare, Theme.Scarp, Theme.Ray, Theme.OldRelic };
        private static readonly double[] DeadLidWeights = { 0.30, 0.20, 0.15, 0.15, 0.20 };

        /// <summary>The themes a body of <paramref name="regime"/> can lead with, in a fixed order.</summary>
        public static Theme[] Of(TectonicRegime regime)
        {
            switch (regime)
            {
                case TectonicRegime.MagmaSurface: return new[] { Theme.Melt, Theme.Volcanic };
                case TectonicRegime.HeatPipe: return new[] { Theme.Paterae, Theme.Plumes, Theme.Blocks };
                case TectonicRegime.MobileLid: return new[] { Theme.Belts, Theme.Continents, Theme.Arcs, Theme.Hotspots };
                case TectonicRegime.Episodic:
                case TectonicRegime.Squishy: return new[] { Theme.Tessera, Theme.Corona, Theme.Plains, Theme.Rift };
                case TectonicRegime.Sluggish: return new[] { Theme.Belts, Theme.Rift, Theme.Volcanic, Theme.Plains };
                case TectonicRegime.StagnantLid: return new[] { Theme.Volcanic, Theme.Rift, Theme.Dichotomy, Theme.Impact };
                case TectonicRegime.DeadLid: return (Theme[])DeadLid.Clone();
                case TectonicRegime.IceShellTidal: return new[] { Theme.Lineae, Theme.Chaos, Theme.Ridges, Theme.Plumes };
                case TectonicRegime.IceShellConvective: return new[] { Theme.Grooves, Theme.Cryovolcanic, Theme.Ridges, Theme.Impact };
                case TectonicRegime.DeadIce: return new[] { Theme.Impact, Theme.Grooves, Theme.Palimpsest, Theme.OldRelic };
                default: return new[] { Theme.Impact };
            }
        }

        /// <summary>A dead lid's chance to lead with <paramref name="theme"/> (0 for themes dead lids do not have).</summary>
        public static double DeadLidWeight(Theme theme)
        {
            int i = Array.IndexOf(DeadLid, theme);
            return i < 0 ? 0 : DeadLidWeights[i];
        }

        /// <summary>The theme for a uniform <paramref name="roll"/> in [0, 1).</summary>
        public static Theme Pick(TectonicRegime regime, double roll)
        {
            if (regime == TectonicRegime.DeadLid)
            {
                double u = roll;
                for (int i = 0; i < DeadLid.Length; i++)
                {
                    if (u < DeadLidWeights[i]) return DeadLid[i];
                    u -= DeadLidWeights[i];
                }
                return DeadLid[DeadLid.Length - 1];
            }
            Theme[] all = Of(regime);
            int k = (int)(roll * all.Length);
            return all[k < all.Length ? k : all.Length - 1];
        }
    }
}
