using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.Core.Generation
{
    /// <summary>Samples stellar masses from the Kroupa (2001) IMF using a precomputed integer quantile table.</summary>
    internal static partial class Imf
    {
        private const int FracBits = 32 - TableBits;

        /// <summary>Maps a uniform 32-bit value to a mass in micro-solar-masses.</summary>
        public static long SampleMicroSolar(uint u)
        {
            uint index = u >> FracBits;
            long frac = u & ((1u << FracBits) - 1);
            long a = QuantileMicroSolar[index];
            long b = QuantileMicroSolar[index + 1];
            return a + (((b - a) * frac) >> FracBits);
        }

        /// <summary>Main-sequence class boundaries (solar masses): BD &lt; 0.08 &lt; M &lt; 0.45 &lt; K &lt; 0.8 &lt; G &lt; 1.04 &lt; F &lt; 1.4 &lt; A &lt; 2.1 &lt; B &lt; 16 &lt; O.</summary>
        public static SpectralClass Classify(long massMicroSolar)
        {
            if (massMicroSolar < 80_000) return SpectralClass.BrownDwarf;
            if (massMicroSolar < 450_000) return SpectralClass.M;
            if (massMicroSolar < 800_000) return SpectralClass.K;
            if (massMicroSolar < 1_040_000) return SpectralClass.G;
            if (massMicroSolar < 1_400_000) return SpectralClass.F;
            if (massMicroSolar < 2_100_000) return SpectralClass.A;
            if (massMicroSolar < 16_000_000) return SpectralClass.B;
            return SpectralClass.O;
        }
    }
}
