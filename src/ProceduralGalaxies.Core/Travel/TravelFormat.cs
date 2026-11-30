using System;
using System.Globalization;
using System.Text;

namespace ProceduralGalaxies.Core.Travel
{
    /// <summary>
    /// Text for travel estimates and gate messages, following docs/ui/ui-design.md §11: KSP time (6 h days, 426-day
    /// years, the two or three largest units), in-system distances in km / Mm / Gm, interstellar distances in ly, ASCII
    /// minus only. Invariant culture throughout.
    /// </summary>
    public static class TravelFormat
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>A duration such as <c>85y 350d 4h</c>, <c>1d 5h 53m</c> or <c>12m 4s</c>. Negative values get a leading "-".</summary>
        public static string Duration(double seconds)
        {
            if (double.IsNaN(seconds)) return "-";
            if (double.IsInfinity(seconds)) return seconds > 0 ? "never" : "-never";
            string sign = seconds < 0 ? "-" : "";
            double s = Math.Abs(seconds);
            if (s >= 1e15) return sign + (s / TravelSettings.KspYearS).ToString("0.###E+0", Inv) + "y";

            long total = (long)Math.Floor(s);
            long years = total / (long)TravelSettings.KspYearS;
            long rem = total - years * (long)TravelSettings.KspYearS;
            long days = rem / (long)TravelSettings.KspDayS;
            rem -= days * (long)TravelSettings.KspDayS;
            long hours = rem / 3600;
            rem -= hours * 3600;
            long minutes = rem / 60;
            long secs = rem - minutes * 60;

            long[] values = { years, days, hours, minutes, secs };
            string[] units = { "y", "d", "h", "m", "s" };
            int first = 0;
            while (first < 4 && values[first] == 0) first++;
            var sb = new StringBuilder(sign);
            int last = Math.Min(first + 2, 4);
            for (int i = first; i <= last; i++)
            {
                if (i > first) sb.Append(' ');
                sb.Append(values[i].ToString(Inv)).Append(units[i]);
            }
            return sb.ToString();
        }

        /// <summary>A UT as a 1-based KSP date, e.g. <c>Y14, D203, 3:50:35</c>.</summary>
        public static string Date(double ut)
        {
            if (double.IsNaN(ut) || double.IsInfinity(ut) || Math.Abs(ut) >= 1e15) return "-";
            long t = (long)Math.Floor(ut);
            long year = FloorDiv(t, (long)TravelSettings.KspYearS);
            long rem = t - year * (long)TravelSettings.KspYearS;
            long day = rem / (long)TravelSettings.KspDayS;
            rem -= day * (long)TravelSettings.KspDayS;
            long h = rem / 3600, m = rem % 3600 / 60, s = rem % 60;
            return "Y" + (year + 1).ToString(Inv) + ", D" + (day + 1).ToString(Inv) + ", " + h.ToString(Inv) + ":" +
                   m.ToString("00", Inv) + ":" + s.ToString("00", Inv);
        }

        /// <summary>In-system distance: <c>412.3 km</c> below 1 000 km, <c>842.113 Mm</c> below 1 Gm, else <c>13.5924 Gm</c>.</summary>
        public static string Distance(double metres)
        {
            if (double.IsNaN(metres)) return "-";
            if (double.IsInfinity(metres)) return "infinite";
            double a = Math.Abs(metres);
            if (a < 1e6) return (metres / 1e3).ToString("#,0.0", Inv) + " km";
            if (a < 1e9) return (metres / 1e6).ToString("#,0.000", Inv) + " Mm";
            return (metres / 1e9).ToString("#,0.0000", Inv) + " Gm";
        }

        /// <summary>Interstellar distance: <c>3.754 ly</c> below 10 ly, <c>11.51 ly</c> below 1 000 ly, else <c>26,412 ly</c>.</summary>
        public static string LightYears(double ly)
        {
            if (double.IsNaN(ly) || double.IsInfinity(ly)) return "-";
            double a = Math.Abs(ly);
            if (a < 10) return ly.ToString("0.000", Inv) + " ly";
            if (a < 1000) return ly.ToString("0.00", Inv) + " ly";
            return ly.ToString("#,0", Inv) + " ly";
        }

        /// <summary>Speed: <c>53.7 km/s</c> below 1 000 km/s, else <c>44,953 km/s</c>.</summary>
        public static string Speed(double mps)
        {
            if (double.IsNaN(mps) || double.IsInfinity(mps)) return "-";
            double kms = mps / 1e3;
            return (Math.Abs(kms) < 1000 ? kms.ToString("0.0", Inv) : kms.ToString("#,0", Inv)) + " km/s";
        }

        /// <summary>A fraction of the speed of light, e.g. <c>0.15 c</c>.</summary>
        public static string FractionOfC(double fraction) => fraction.ToString("0.###", Inv) + " c";

        /// <summary>A ΔV in m/s, e.g. <c>1,234 m/s</c>.</summary>
        public static string DeltaV(double mps) => double.IsNaN(mps) ? "-" : mps.ToString("#,0", Inv) + " m/s";

        private static long FloorDiv(long a, long b)
        {
            long q = a / b;
            if ((a % b != 0) && ((a < 0) != (b < 0))) q--;
            return q;
        }
    }
}
