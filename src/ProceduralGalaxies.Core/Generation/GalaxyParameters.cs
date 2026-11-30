using System;

namespace ProceduralGalaxies.Core.Generation
{
    /// <summary>
    /// Shape and density of a disc galaxy. Every value is an integer so a parameter set
    /// means exactly the same galaxy everywhere. Defaults approximate the Milky Way's thin disc;
    /// gameplay can thin the population with <see cref="DensityPerMille"/>.
    /// Spiral arms and the bulge are planned for P3 (see docs/research/10-astro-generation.md).
    /// </summary>
    public sealed class GalaxyParameters
    {
        /// <summary>Edge length of a cubic sector, in light-years (research 05 suggests 64 ly).</summary>
        public int SectorSizeLy { get; }

        /// <summary>Exponential radial scale length of the disc, light-years.</summary>
        public int DiscScaleLengthLy { get; }

        /// <summary>Exponential vertical scale height of the disc, light-years.</summary>
        public int DiscScaleHeightLy { get; }

        /// <summary>Stars per cubic light-year at the galactic centre plane, in millionths.</summary>
        public long CentralDensityMicroPerLy3 { get; }

        /// <summary>Gameplay multiplier on star counts, per mille (1000 = realistic).</summary>
        public int DensityPerMille { get; }

        /// <summary>Galactocentric radius beyond which no stars are generated, light-years.</summary>
        public int MaxRadiusLy { get; }

        /// <summary>Safety cap on stars in one sector.</summary>
        public int MaxStarsPerSector { get; }

        public GalaxyParameters(
            int sectorSizeLy = 64,
            int discScaleLengthLy = 8500,
            int discScaleHeightLy = 1000,
            long centralDensityMicroPerLy3 = 96_000,
            int densityPerMille = 1000,
            int maxRadiusLy = 60_000,
            int maxStarsPerSector = 200_000)
        {
            if (sectorSizeLy <= 0 || sectorSizeLy > 4096) throw new ArgumentOutOfRangeException(nameof(sectorSizeLy));
            if (discScaleLengthLy <= 0) throw new ArgumentOutOfRangeException(nameof(discScaleLengthLy));
            if (discScaleHeightLy <= 0) throw new ArgumentOutOfRangeException(nameof(discScaleHeightLy));
            if (centralDensityMicroPerLy3 < 0) throw new ArgumentOutOfRangeException(nameof(centralDensityMicroPerLy3));
            if (densityPerMille < 0) throw new ArgumentOutOfRangeException(nameof(densityPerMille));
            if (maxRadiusLy <= 0) throw new ArgumentOutOfRangeException(nameof(maxRadiusLy));
            if (maxStarsPerSector <= 0) throw new ArgumentOutOfRangeException(nameof(maxStarsPerSector));

            SectorSizeLy = sectorSizeLy;
            DiscScaleLengthLy = discScaleLengthLy;
            DiscScaleHeightLy = discScaleHeightLy;
            CentralDensityMicroPerLy3 = centralDensityMicroPerLy3;
            DensityPerMille = densityPerMille;
            MaxRadiusLy = maxRadiusLy;
            MaxStarsPerSector = maxStarsPerSector;

            long volumeLy3 = (long)sectorSizeLy * sectorSizeLy * sectorSizeLy;
            decimal micro = (decimal)centralDensityMicroPerLy3 * volumeLy3 * densityPerMille / 1000m;
            if (micro > MaxCentralMicroStarsPerSector)
                throw new ArgumentOutOfRangeException(nameof(centralDensityMicroPerLy3), "Central star count per sector exceeds 4 million.");
            CentralMicroStarsPerSector = (long)micro;
        }

        private const long MaxCentralMicroStarsPerSector = 4_000_000_000_000L;

        /// <summary>Expected stars (in millionths) in a sector at the galactic centre plane, after the gameplay multiplier.</summary>
        public long CentralMicroStarsPerSector { get; }

        public static GalaxyParameters Default { get; } = new GalaxyParameters();
    }
}
