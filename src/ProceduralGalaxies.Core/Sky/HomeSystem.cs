using System;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;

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

        /// <summary>Kerbol drawn as a star from other systems: the Sun's absolute visual magnitude.</summary>
        public const double AbsoluteVisualMagnitude = 4.83;

        /// <summary>Kerbol's colour in other systems' skies: the Sun's effective temperature.</summary>
        public const double TemperatureK = 5772;

        /// <summary>
        /// Kerbol as one more star in the sky of a generated system at <paramref name="origin"/> (docs/flying-plan.md FD11):
        /// sector generation never produces it, so without this a generated sky has no point where Kerbol's body is. Null
        /// when it is fainter than <paramref name="limitingMagnitude"/> or nearer than <paramref name="minDistanceLy"/>
        /// (home's own sky, where Kerbol is the real body).
        /// </summary>
        public static VisibleStar? SeenFrom(GalaxyPosition origin, ulong seed, GalaxyParameters parameters, double limitingMagnitude,
            double minDistanceLy = 1e-3)
        {
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            var (x, y, z) = origin.DeltaTo(Position(parameters), parameters);
            var v = new Double3(x, y, z);
            double d = v.Length;
            if (!(d >= minDistanceLy)) return null;
            double m = Photometry.ApparentMagnitude(AbsoluteVisualMagnitude, d);
            if (!(m <= limitingMagnitude)) return null;
            return new VisibleStar(v / d, (float)m, StarColor.FromTemperature(TemperatureK), Id(seed), d);
        }
    }
}
