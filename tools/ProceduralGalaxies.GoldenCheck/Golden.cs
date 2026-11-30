using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.GoldenCheck
{
    /// <summary>Golden cases and their digest lines. Shared by the CLI and the unit tests.</summary>
    public static class Golden
    {
        public static readonly ulong[] Seeds = { 0UL, 1UL, 0xDEADBEEFUL, 0x0123456789ABCDEFUL };

        public static readonly SectorCoord[] Sectors =
        {
            new SectorCoord(0, 0, 0),
            new SectorCoord(-1, -1, -1),
            new SectorCoord(420, 0, 0),      // ~27 000 ly out: solar neighbourhood density
            new SectorCoord(100, -50, 3),
            new SectorCoord(-300, 200, -10),
            new SectorCoord(0, 0, 40),       // far above the disc
            new SectorCoord(2000, 0, 0),     // outside the galaxy: empty
        };

        public static IEnumerable<string> Lines()
        {
            yield return "# generatorVersion " + GeneratorVersion.Current.ToString(CultureInfo.InvariantCulture);
            yield return "# seed sector starCount digest";
            foreach (ulong seed in Seeds)
            {
                var gen = new SectorGenerator(seed, GalaxyParameters.Default);
                foreach (SectorCoord sector in Sectors)
                {
                    IReadOnlyList<StarRecord> stars = gen.Generate(sector);
                    yield return seed.ToString("X16", CultureInfo.InvariantCulture) + " " + sector + " " +
                                 stars.Count.ToString(CultureInfo.InvariantCulture) + " " +
                                 Digest(stars).ToString("X16", CultureInfo.InvariantCulture);
                }
            }
        }

        public static ulong Digest(IReadOnlyList<StarRecord> stars)
        {
            ulong h = 0x5052_4F43_4741_4C58UL;
            foreach (StarRecord s in stars)
            {
                h = AddressHash.Combine(h, (long)s.LocalMilliLyX);
                h = AddressHash.Combine(h, (long)s.LocalMilliLyY);
                h = AddressHash.Combine(h, (long)s.LocalMilliLyZ);
                h = AddressHash.Combine(h, s.MassMicroSolar);
                h = AddressHash.Combine(h, (long)s.SpectralClass);
                h = AddressHash.Combine(h, s.SystemSeed);
                foreach (char c in s.Id.ToString()) h = AddressHash.Combine(h, (ulong)c);
            }
            return h;
        }

        public static string Render() => string.Join("\n", Lines()) + "\n";
    }
}
