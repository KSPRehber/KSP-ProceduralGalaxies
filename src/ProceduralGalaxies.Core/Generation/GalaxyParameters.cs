using System;

namespace ProceduralGalaxies.Core.Generation
{
    /// <summary>
    /// Shape and density of a disc galaxy. Every value is an integer so a parameter set
    /// means exactly the same galaxy everywhere. Defaults approximate the Milky Way's thin disc;
    /// gameplay can thin the population with <see cref="DensityPerMille"/>.
    /// Spiral arms follow research 10 §2.2 (logarithmic spirals with Gaussian density modulation).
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
            int maxStarsPerSector = 200_000,
            int armCount = 4,
            int armPitchDeciDeg = 125,
            int armContrastPerMille = 1000,
            int armWidthMilliRad = 350,
            int armStartRadiusLy = 9000,
            int bulgeRadiusLy = 4500)
        {
            if (sectorSizeLy <= 0 || sectorSizeLy > 4096) throw new ArgumentOutOfRangeException(nameof(sectorSizeLy));
            if (discScaleLengthLy <= 0) throw new ArgumentOutOfRangeException(nameof(discScaleLengthLy));
            if (discScaleHeightLy <= 0) throw new ArgumentOutOfRangeException(nameof(discScaleHeightLy));
            if (centralDensityMicroPerLy3 < 0) throw new ArgumentOutOfRangeException(nameof(centralDensityMicroPerLy3));
            if (densityPerMille < 0) throw new ArgumentOutOfRangeException(nameof(densityPerMille));
            if (maxRadiusLy <= 0) throw new ArgumentOutOfRangeException(nameof(maxRadiusLy));
            if (maxStarsPerSector <= 0) throw new ArgumentOutOfRangeException(nameof(maxStarsPerSector));
            if (armCount < 0 || armCount > 8) throw new ArgumentOutOfRangeException(nameof(armCount));
            if (armPitchDeciDeg < 30 || armPitchDeciDeg > 450) throw new ArgumentOutOfRangeException(nameof(armPitchDeciDeg));
            if (armContrastPerMille < 0 || armContrastPerMille > 3000) throw new ArgumentOutOfRangeException(nameof(armContrastPerMille));
            if (armWidthMilliRad < 50 || armWidthMilliRad > 1500) throw new ArgumentOutOfRangeException(nameof(armWidthMilliRad));
            if (armStartRadiusLy <= 0 || bulgeRadiusLy <= 0) throw new ArgumentOutOfRangeException(nameof(armStartRadiusLy));

            SectorSizeLy = sectorSizeLy;
            DiscScaleLengthLy = discScaleLengthLy;
            DiscScaleHeightLy = discScaleHeightLy;
            CentralDensityMicroPerLy3 = centralDensityMicroPerLy3;
            DensityPerMille = densityPerMille;
            MaxRadiusLy = maxRadiusLy;
            MaxStarsPerSector = maxStarsPerSector;
            ArmCount = armCount;
            ArmPitchDeciDeg = armPitchDeciDeg;
            ArmContrastPerMille = armContrastPerMille;
            ArmWidthMilliRad = armWidthMilliRad;
            ArmStartRadiusLy = armStartRadiusLy;
            BulgeRadiusLy = bulgeRadiusLy;

            long volumeLy3 = (long)sectorSizeLy * sectorSizeLy * sectorSizeLy;
            decimal micro = (decimal)centralDensityMicroPerLy3 * volumeLy3 * densityPerMille / 1000m;
            if (micro > MaxCentralMicroStarsPerSector)
                throw new ArgumentOutOfRangeException(nameof(centralDensityMicroPerLy3), "Central star count per sector exceeds 4 million.");
            CentralMicroStarsPerSector = (long)micro;
        }

        private const long MaxCentralMicroStarsPerSector = 4_000_000_000_000L;

        /// <summary>Expected stars (in millionths) in a sector at the galactic centre plane, after the gameplay multiplier.</summary>
        public long CentralMicroStarsPerSector { get; }

        /// <summary>Number of logarithmic spiral arms (0 = plain disc).</summary>
        public int ArmCount { get; }

        /// <summary>Arm pitch angle in tenths of a degree (Milky Way ~10–14°, research 10 §2.2).</summary>
        public int ArmPitchDeciDeg { get; }

        /// <summary>Density contrast of the arms, per mille. Average density over a ring stays the same.</summary>
        public int ArmContrastPerMille { get; }

        /// <summary>Angular half-width (Gaussian σ) of an arm, milliradians.</summary>
        public int ArmWidthMilliRad { get; }

        /// <summary>Radius where the arms begin (the end of the bar/bulge region), light-years.</summary>
        public int ArmStartRadiusLy { get; }

        /// <summary>Radius of the central bulge, named "Core" on the map, light-years.</summary>
        public int BulgeRadiusLy { get; }

        public static GalaxyParameters Default { get; } = new GalaxyParameters();
    }
}
