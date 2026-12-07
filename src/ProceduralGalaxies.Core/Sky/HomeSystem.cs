using System;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.Core.Sky
{
    /// <summary>
    /// Kerbol's place in the generated galaxy (docs/p5-plan.md decision 3). Kerbol is not a generated star: it sits at the
    /// centre of sector (420, 0, 0), about 26 900 ly from the galactic centre in the disc, where the UI has always measured
    /// "home" from. It gets a synthetic VBID with a star index no sector can reach, so lists, favourites and travel can name
    /// it like any other star. Owner input: the place can move to a chosen generated star later.
    /// </summary>
    public static class HomeSystem
    {
        public static readonly SectorCoord Sector = new SectorCoord(420, 0, 0);

        /// <summary>Above any real star index (sectors hold at most <c>GalaxyParameters.MaxStarsPerSector</c>).</summary>
        public const int StarIndex = int.MaxValue;

        public static Vbid Id(ulong seed) => new Vbid(seed, Sector, StarIndex);

        public static bool IsHome(Vbid id) => id != null && id.StarIndex == StarIndex && id.Sector.Equals(Sector);

        public static GalaxyPosition Position(GalaxyParameters parameters)
        {
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            return GalaxyPosition.CentreOf(Sector, parameters);
        }
    }
}
