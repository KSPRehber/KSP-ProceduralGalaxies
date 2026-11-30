// Map data is display code, NOT seeded generation: Math.* is fine here (docs/determinism.md applies to generation only).
using System;
using System.Globalization;

namespace ProceduralGalaxies.Core.MapData
{
    /// <summary>
    /// A display colour as sRGB-encoded floats in [0, 1], ready for a gamma-space renderer (KSP 1.12 is believed
    /// to render in gamma space, research 04 §4.1). Use <see cref="ToLinear"/> when blending light physically.
    /// </summary>
    public readonly struct SrgbColor : IEquatable<SrgbColor>
    {
        public readonly float R;
        public readonly float G;
        public readonly float B;

        public SrgbColor(float r, float g, float b)
        {
            R = r;
            G = g;
            B = b;
        }

        public static SrgbColor Black => default;
        public static SrgbColor White => new SrgbColor(1, 1, 1);

        public float MaxChannel => Math.Max(R, Math.Max(G, B));

        /// <summary>Linear-light channels (inverse sRGB transfer function).</summary>
        public (double r, double g, double b) ToLinear() => (Decode(R), Decode(G), Decode(B));

        /// <summary>Encodes linear-light channels, clipping negatives to 0 and values above 1 to 1.</summary>
        public static SrgbColor FromLinear(double r, double g, double b) =>
            new SrgbColor((float)Encode(r), (float)Encode(g), (float)Encode(b));

        /// <summary>Linear interpolation of the encoded values (fine for neighbouring table entries).</summary>
        public static SrgbColor Lerp(SrgbColor a, SrgbColor b, double t) =>
            new SrgbColor((float)(a.R + (b.R - a.R) * t), (float)(a.G + (b.G - a.G) * t), (float)(a.B + (b.B - a.B) * t));

        /// <summary>Scales the light (in linear space) by a factor and re-encodes.</summary>
        public SrgbColor ScaledLinear(double factor)
        {
            var (r, g, b) = ToLinear();
            return FromLinear(r * factor, g * factor, b * factor);
        }

        internal static double Decode(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);

        internal static double Encode(double c)
        {
            if (!(c > 0)) return 0;
            if (c >= 1) return 1;
            return c <= 0.0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055;
        }

        public bool Equals(SrgbColor o) => R.Equals(o.R) && G.Equals(o.G) && B.Equals(o.B);
        public override bool Equals(object? obj) => obj is SrgbColor o && Equals(o);
        public override int GetHashCode() => R.GetHashCode() ^ (G.GetHashCode() << 1) ^ (B.GetHashCode() << 2);
        public static bool operator ==(SrgbColor a, SrgbColor b) => a.Equals(b);
        public static bool operator !=(SrgbColor a, SrgbColor b) => !a.Equals(b);

        /// <summary>"#RRGGBB".</summary>
        public override string ToString() =>
            "#" + Byte(R).ToString("X2", CultureInfo.InvariantCulture) + Byte(G).ToString("X2", CultureInfo.InvariantCulture) +
            Byte(B).ToString("X2", CultureInfo.InvariantCulture);

        private static int Byte(float c) => (int)Math.Round(Math.Max(0, Math.Min(1, c)) * 255);
    }
}
