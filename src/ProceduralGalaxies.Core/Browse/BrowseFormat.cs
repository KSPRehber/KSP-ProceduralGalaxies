// Display code, not generation: Math.* is fine here (docs/determinism.md applies to generation paths only).
using System;
using System.Globalization;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Browse
{
    /// <summary>
    /// Text formatting for the navigator panels (docs/ui/ui-design.md §11). Invariant culture everywhere, ASCII "-" for
    /// minus (no U+2212), fixed decimals so right-aligned live columns do not jitter, KSP time with 6-hour days and
    /// 426-day years. Pure and thread-safe.
    /// </summary>
    public static class BrowseFormat
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>Seconds in a KSP day (6 hours).</summary>
        public const double KspDaySeconds = 6 * 3600;

        /// <summary>Seconds in a KSP year (426 days).</summary>
        public const double KspYearSeconds = 426 * KspDaySeconds;

        /// <summary>Shown for NaN or infinite values.</summary>
        public const string NotAvailable = "n/a";

        /// <summary>Separator between parts of a secondary line ("K · 0.71 Msun · #17").</summary>
        public const string Dot = " · ";

        /// <summary>A number with fixed decimals and thousands separators; never prints "-0.000".</summary>
        public static string Number(double value, int decimals)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return NotAvailable;
            if (Math.Round(value, Math.Min(decimals, 15), MidpointRounding.AwayFromZero) == 0) value = 0;
            return value.ToString("N" + decimals.ToString(Inv), Inv);
        }

        /// <summary>An integer count with thousands separators ("19,017").</summary>
        public static string Count(long n) => n.ToString("N0", Inv);

        /// <summary>"1 planet" / "6 planets".</summary>
        public static string Count(long n, string singular, string plural) => Count(n) + " " + (n == 1 ? singular : plural);

        /// <summary>Interstellar distance: "3.754 ly" under 10 ly, "11.51 ly" under 1 000 ly, "26,412 ly" above.</summary>
        public static string LightYears(double ly) => Number(ly, LightYearDecimals(ly)) + " ly";

        internal static int LightYearDecimals(double ly)
        {
            double a = Math.Abs(ly);
            return a < 10 ? 3 : a < 1000 ? 2 : 0;
        }

        /// <summary>Signed light-years with an explicit "+" ("+12.34 ly", "-3.10 ly"), for height above the plane.</summary>
        public static string SignedLightYears(double ly, int decimals = 2)
        {
            string s = Number(ly, decimals);
            return (s.Length > 0 && s[0] != '-' && ly >= 0 ? "+" : "") + s + " ly";
        }

        /// <summary>In-system distance: "412.3 km" under 1 000 km, "842.113 Mm" under 1 Gm, "13.5924 Gm" above.</summary>
        public static string SystemDistance(double metres)
        {
            if (double.IsNaN(metres) || double.IsInfinity(metres)) return NotAvailable;
            double a = Math.Abs(metres);
            if (a < 1e6) return Number(metres / 1e3, 1) + " km";
            if (a < 1e9) return Number(metres / 1e6, 3) + " Mm";
            return Number(metres / 1e9, 4) + " Gm";
        }

        /// <summary>Kilometres with one decimal ("45.0 km"), for atmosphere heights.</summary>
        public static string Kilometres(double metres) => Number(metres / 1e3, 1) + " km";

        /// <summary>Interstellar speed: "53.7 km/s" under 1 000 km/s, "44,953 km/s" above.</summary>
        public static string KilometresPerSecond(double kms) => Number(kms, Math.Abs(kms) < 1000 ? 1 : 0) + " km/s";

        /// <summary>Signed range rate: "receding 1.2 km/s" (positive) or "closing 1.2 km/s" (negative).</summary>
        public static string RangeRate(double kms)
        {
            if (double.IsNaN(kms) || double.IsInfinity(kms)) return NotAvailable;
            string mag = KilometresPerSecond(Math.Abs(kms));
            if (Number(Math.Abs(kms), Math.Abs(kms) < 1000 ? 1 : 0) == "0.0") return mag;
            return (kms > 0 ? "receding " : "closing ") + mag;
        }

        /// <summary>Orbital speed: "2,296.4 m/s".</summary>
        public static string MetresPerSecond(double ms) => Number(ms, 1) + " m/s";

        /// <summary>A fraction of light speed: "0.15 c".</summary>
        public static string FractionOfC(double fraction) => Number(fraction, 2) + " c";

        /// <summary>Angle in degrees with fixed decimals: "12.2016°".</summary>
        public static string Degrees(double degrees, int decimals) => Number(degrees, decimals) + "°";

        /// <summary>Wraps an angle in radians to degrees in [0, 360).</summary>
        public static double ToDegrees360(double radians)
        {
            double d = radians * (180.0 / Math.PI) % 360.0;
            if (d < 0) d += 360.0;
            return d >= 360.0 ? 0 : d;
        }

        /// <summary>Stellar mass: "0.71 Msun" (three decimals under 0.1 Msun, none from 10,000: the galactic centre's "4,150,000 Msun").</summary>
        public static string SolarMass(double massSolar) =>
            Number(massSolar, Math.Abs(massSolar) < 0.1 ? 3 : Math.Abs(massSolar) >= 1e4 ? 0 : 2) + " Msun";

        /// <summary>Luminosity: "1.07 Lsun", four decimals under 0.01, scientific under 0.0001.</summary>
        public static string SolarLuminosity(double lum)
        {
            if (double.IsNaN(lum) || double.IsInfinity(lum)) return NotAvailable;
            if (lum > 0 && lum < 1e-4) return Scientific(lum, 2) + " Lsun";
            return Number(lum, lum < 0.01 ? 4 : 2) + " Lsun";
        }

        /// <summary>Temperature rounded to 10 K: "5,780 K".</summary>
        public static string Kelvin(double k) => Number(Math.Round(k / 10, MidpointRounding.AwayFromZero) * 10, 0) + " K";

        /// <summary>Surface gravity: "11.72 m/s² (1.19 g)".</summary>
        public static string SurfaceGravity(double ms2) => Number(ms2, 2) + " m/s² (" + Number(ms2 / Astro.Units.G0, 2) + " g)";

        /// <summary>Acceleration only: "11.72 m/s²".</summary>
        public static string Acceleration(double ms2) => Number(ms2, 2) + " m/s²";

        /// <summary>Pressure in standard atmospheres from kPa: "0.76 atm".</summary>
        public static string Atmospheres(double kPa) => Number(kPa / 101.325, 2) + " atm";

        /// <summary>Gravitational parameter: "3.531e12 m³/s²".</summary>
        public static string GravParameter(double mu) => Scientific(mu, 3) + " m³/s²";

        /// <summary>Galactic year in millions of years: "225.31 Myr".</summary>
        public static string Megayears(double myr) => Number(myr, 2) + " Myr";

        /// <summary>Scientific notation without "+": "1.23e-5", "3.531e12".</summary>
        public static string Scientific(double v, int decimals)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return NotAvailable;
            string s = v.ToString((decimals > 0 ? "0." + new string('0', decimals) : "0") + "e0", Inv);
            return s;
        }

        /// <summary>
        /// KSP duration with the two or three largest units: "85y 350d 4h", "1d 5h 53m", "3h 12m", "12m 4s".
        /// Negative values get a leading "-". Rounded to whole seconds.
        /// </summary>
        public static string KspDuration(double seconds)
        {
            if (double.IsNaN(seconds) || double.IsInfinity(seconds)) return NotAvailable;
            double r = Math.Round(seconds, MidpointRounding.AwayFromZero);
            return (r < 0 ? "-" : "") + DurationParts((long)Math.Min(Math.Abs(r), 9e15));
        }

        internal static string DurationParts(long s)
        {
            long y = s / (long)KspYearSeconds;
            s -= y * (long)KspYearSeconds;
            long d = s / (long)KspDaySeconds;
            s -= d * (long)KspDaySeconds;
            long h = s / 3600;
            s -= h * 3600;
            long m = s / 60;
            long sec = s - m * 60;
            if (y > 0) return Count(y) + "y " + d.ToString(Inv) + "d " + h.ToString(Inv) + "h";
            if (d > 0) return d.ToString(Inv) + "d " + h.ToString(Inv) + "h " + m.ToString(Inv) + "m";
            if (h > 0) return h.ToString(Inv) + "h " + m.ToString(Inv) + "m";
            return m.ToString(Inv) + "m " + sec.ToString(Inv) + "s";
        }

        /// <summary>KSP date, 1-based: "Y14, D203, 3:50:35". Negative times show as the epoch.</summary>
        public static string KspDate(double ut)
        {
            if (double.IsNaN(ut) || double.IsInfinity(ut)) return NotAvailable;
            return DateParts((long)Math.Floor(Math.Max(0, Math.Min(ut, 9e15))));
        }

        internal static string DateParts(long s)
        {
            long y = s / (long)KspYearSeconds;
            s -= y * (long)KspYearSeconds;
            long d = s / (long)KspDaySeconds;
            s -= d * (long)KspDaySeconds;
            long h = s / 3600;
            s -= h * 3600;
            long m = s / 60;
            long sec = s - m * 60;
            return "Y" + (y + 1).ToString(Inv) + ", D" + (d + 1).ToString(Inv) + ", " + h.ToString(Inv) + ":" +
                   m.ToString("00", Inv) + ":" + sec.ToString("00", Inv);
        }

        /// <summary>Short class chip caption: "BD", "M", "K", ... "O".</summary>
        public static string ClassShort(SpectralClass c) => c == SpectralClass.BrownDwarf ? "BD" : c.ToString();

        /// <summary>Class badge caption: "Brown dwarf" or "K class".</summary>
        public static string ClassBadge(SpectralClass c) => c == SpectralClass.BrownDwarf ? "Brown dwarf" : c + " class";

        /// <summary>
        /// A star's badge as it is now: its class while it shines, or what it became ("White dwarf", "Neutron star",
        /// "Black hole"). The spectral class of a record is the star it formed as; an old massive star may be a remnant.
        /// </summary>
        public static string StarBadge(SpectralClass c, Systems.StarKind? kind)
        {
            switch (kind)
            {
                case Systems.StarKind.WhiteDwarf: return "White dwarf";
                case Systems.StarKind.NeutronStar: return "Neutron star";
                case Systems.StarKind.BlackHole: return "Black hole";
                default: return ClassBadge(c);
            }
        }

        /// <summary>Whether a star is a remnant (white dwarf, neutron star or black hole).</summary>
        public static bool IsRemnant(Systems.StarKind? kind) =>
            kind == Systems.StarKind.WhiteDwarf || kind == Systems.StarKind.NeutronStar || kind == Systems.StarKind.BlackHole;

        /// <summary>What a remnant formed as: "an O star of 27.25 Msun".</summary>
        public static string FormedAs(SpectralClass c, double initialMassSolar) =>
            (c == SpectralClass.O || c == SpectralClass.A || c == SpectralClass.F ? "an " : "a ") + c + " star of " + SolarMass(initialMassSolar);

        /// <summary>Plain body-type label: "Rocky", "Gas giant", "Icy moon"...</summary>
        public static string BodyKindLabel(BodyKind kind) => kind switch
        {
            BodyKind.Lava => "Lava world",
            BodyKind.Rocky => "Rocky",
            BodyKind.Ocean => "Ocean world",
            BodyKind.Ice => "Ice world",
            BodyKind.MiniNeptune => "Mini-Neptune",
            BodyKind.IceGiant => "Ice giant",
            BodyKind.GasGiant => "Gas giant",
            BodyKind.HotJupiter => "Hot Jupiter",
            BodyKind.Moon => "Moon",
            BodyKind.IcyMoon => "Icy moon",
            _ => kind.ToString(),
        };

        /// <summary>"Sector 12.-3.0" (panel heading) and "SECTOR 12.-3.0" (group header).</summary>
        public static string SectorTitle(SectorCoord s) => "Sector " + s;

        /// <summary>Upper-case group header for the favorites list: "SECTOR 12.-3.0".</summary>
        public static string SectorHeader(SectorCoord s) => "SECTOR " + s;

        /// <summary>"6 planets, 9 moons".</summary>
        public static string PlanetsAndMoons(int planets, int moons) => Count(planets, "planet", "planets") + ", " + Count(moons, "moon", "moons");
    }
}
