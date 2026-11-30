using System.Globalization;

namespace ProceduralGalaxies.Core.Model
{
    /// <summary>
    /// One generated star, as pure data. All values are integers so they are identical on every
    /// platform; convert to doubles only for display or when materializing into KSP.
    /// </summary>
    public sealed class StarRecord
    {
        public Vbid Id { get; }

        /// <summary>Position inside the sector, in milli-light-years from the sector's minimum corner.</summary>
        public int LocalMilliLyX { get; }
        public int LocalMilliLyY { get; }
        public int LocalMilliLyZ { get; }

        /// <summary>Mass in millionths of a solar mass.</summary>
        public long MassMicroSolar { get; }

        public SpectralClass SpectralClass { get; }

        /// <summary>Seed for generating this star's planetary system (P3).</summary>
        public ulong SystemSeed { get; }

        public StarRecord(Vbid id, int localX, int localY, int localZ, long massMicroSolar, SpectralClass spectralClass, ulong systemSeed)
        {
            Id = id;
            LocalMilliLyX = localX;
            LocalMilliLyY = localY;
            LocalMilliLyZ = localZ;
            MassMicroSolar = massMicroSolar;
            SpectralClass = spectralClass;
            SystemSeed = systemSeed;
        }

        public double MassSolar => MassMicroSolar / 1_000_000.0;

        /// <summary>Default catalogue designation, e.g. "PG 12.-3.0-42". Players can rename via the delta layer.</summary>
        public string CatalogName =>
            "PG " + Id.Sector + "-" + Id.StarIndex.ToString(CultureInfo.InvariantCulture);
    }
}
