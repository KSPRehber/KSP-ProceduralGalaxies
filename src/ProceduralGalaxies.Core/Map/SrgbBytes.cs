// Display code, not seeded generation, and nothing here is golden. It still uses DetMath so the map's bytes are the same
// on every runtime.
using System;
using ProceduralGalaxies.Core.Determinism;

namespace ProceduralGalaxies.Core.Map
{
    /// <summary>
    /// The sRGB transfer function between 8-bit codes and linear light, as tables built once with <see cref="DetMath"/>.
    /// <see cref="Encode"/> rounds exactly: it returns the code whose encoded value is nearest to the encoded input.
    /// Thread-safe.
    /// </summary>
    internal static class SrgbBytes
    {
        /// <summary>Linear light of each 8-bit sRGB code.</summary>
        internal static readonly float[] ToLinear = BuildDecode();

        /// <summary>Linear value at the encoded midpoint between code b and b + 1: <c>Decode((b + ½) / 255)</c>.</summary>
        private static readonly double[] Upper = BuildUpper();

        /// <summary>Each 8-bit code's linear value as a byte (<c>round(255 · Decode(b / 255))</c>), for packing vertex colours.</summary>
        internal static readonly byte[] ToLinearByte = BuildLinearBytes();

        /// <summary>The 8-bit sRGB code of a linear value, clipped to [0, 1]: <c>round(255 · Encode(v))</c>.</summary>
        internal static byte Encode(double linear)
        {
            if (!(linear > Upper[0])) return 0;
            if (linear >= Upper[254]) return 255;
            // Find the first threshold at or above the value: codes 1 … 254.
            int lo = 1, hi = 254;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (linear < Upper[mid]) hi = mid;
                else lo = mid + 1;
            }
            return (byte)lo;
        }

        internal static double Decode(double c) => c <= 0.04045 ? c / 12.92 : DetMath.Pow((c + 0.055) / 1.055, 2.4);

        private static float[] BuildDecode()
        {
            var t = new float[256];
            for (int b = 0; b < 256; b++) t[b] = (float)Decode(b / 255.0);
            return t;
        }

        private static double[] BuildUpper()
        {
            var t = new double[255];
            for (int b = 0; b < 255; b++) t[b] = Decode((b + 0.5) / 255.0);
            return t;
        }

        private static byte[] BuildLinearBytes()
        {
            var t = new byte[256];
            for (int b = 0; b < 256; b++) t[b] = Sky.SkyQuads.Byte(Decode(b / 255.0)); // the sky meshes' rounding
            return t;
        }
    }
}
