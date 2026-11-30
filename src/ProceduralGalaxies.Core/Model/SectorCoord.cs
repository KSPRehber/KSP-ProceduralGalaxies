using System;
using System.Globalization;

namespace ProceduralGalaxies.Core.Model
{
    /// <summary>
    /// Integer address of a cubic sector of the galaxy. The galactic centre is the corner
    /// shared by sectors (-1,-1,-1) and (0,0,0); +Z is galactic north.
    /// Galaxy-scale positions are always a sector plus a local offset, never one large
    /// floating-point number (doubles lose metre precision far below galactic distances).
    /// </summary>
    public readonly struct SectorCoord : IEquatable<SectorCoord>
    {
        public readonly long X;
        public readonly long Y;
        public readonly long Z;

        public SectorCoord(long x, long y, long z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public bool Equals(SectorCoord other) => X == other.X && Y == other.Y && Z == other.Z;

        public override bool Equals(object? obj) => obj is SectorCoord other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = X.GetHashCode();
                h = h * 397 ^ Y.GetHashCode();
                return h * 397 ^ Z.GetHashCode();
            }
        }

        public static bool operator ==(SectorCoord a, SectorCoord b) => a.Equals(b);

        public static bool operator !=(SectorCoord a, SectorCoord b) => !a.Equals(b);

        /// <summary>Canonical text form "x.y.z", used inside VBIDs.</summary>
        public override string ToString() =>
            X.ToString(CultureInfo.InvariantCulture) + "." +
            Y.ToString(CultureInfo.InvariantCulture) + "." +
            Z.ToString(CultureInfo.InvariantCulture);

        public static bool TryParse(string? text, out SectorCoord coord)
        {
            coord = default;
            if (text == null) return false;
            string[] parts = text.Split('.');
            if (parts.Length != 3) return false;
            if (!TryParseLong(parts[0], out long x) || !TryParseLong(parts[1], out long y) || !TryParseLong(parts[2], out long z))
                return false;
            coord = new SectorCoord(x, y, z);
            return true;
        }

        internal static bool TryParseLong(string s, out long value) =>
            long.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value) &&
            value.ToString(CultureInfo.InvariantCulture) == s; // reject non-canonical forms like "+1" or "01"
    }
}
