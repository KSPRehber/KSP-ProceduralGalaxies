using System;
using System.Collections.Generic;
using System.Globalization;

namespace ProceduralGalaxies.Core.Flight
{
    /// <summary>
    /// What the warp drive adapters of flying plan steps 5b (KSP Interstellar Extended) and 5c (USI) read from their drives,
    /// as pure functions: a speed table's top entry the ship's power affords, and a status line's speeds. The drives are read
    /// for behaviour only; nothing here comes from their code. Pure.
    /// </summary>
    public static class DriveReadings
    {
        /// <summary>
        /// The highest speed in <paramref name="factors"/> (ascending, in c) whose power requirement is within
        /// <paramref name="supply"/> (an infinite supply affords the last entry); NaN when none is affordable or the table is
        /// empty. <paramref name="requirement"/> gives the power one entry needs, in the supply's unit.
        /// </summary>
        public static double HighestAffordable(IReadOnlyList<double> factors, Func<double, double> requirement, double supply)
        {
            if (factors == null || factors.Count == 0 || requirement == null || double.IsNaN(supply)) return double.NaN;
            for (int i = factors.Count - 1; i >= 0; i--)
            {
                double f = factors[i];
                if (!(f > 0) || double.IsInfinity(f)) continue;
                if (double.IsPositiveInfinity(supply)) return f;
                double need = requirement(f);
                if (!double.IsNaN(need) && need <= supply) return f;
            }
            return double.NaN;
        }

        /// <summary>The index of the entry of <paramref name="factors"/> nearest to <paramref name="speedC"/> by ratio; -1 for none.</summary>
        public static int NearestIndex(IReadOnlyList<double> factors, double speedC)
        {
            if (factors == null || factors.Count == 0 || !(speedC > 0) || double.IsInfinity(speedC)) return -1;
            int best = -1;
            double bestErr = double.MaxValue;
            for (int i = 0; i < factors.Count; i++)
            {
                if (!(factors[i] > 0)) continue;
                double err = Math.Max(factors[i] / speedC, speedC / factors[i]);
                if (err < bestErr)
                {
                    bestErr = err;
                    best = i;
                }
            }
            return best;
        }

        /// <summary>
        /// The step of <paramref name="factors"/> to select for <paramref name="speedC"/> under a cap: the nearest step by ratio
        /// when it is not above <paramref name="capC"/>, else the highest step not above the cap (KSPIE drops out when the
        /// selected step is too fast for the distance to the nearest body, so a step above its cap must never be selected);
        /// -1 when no step is at or under the cap. A NaN cap is no cap.
        /// </summary>
        public static int StepUnderCap(IReadOnlyList<double> factors, double speedC, double capC)
        {
            int i = NearestIndex(factors, speedC);
            if (i < 0 || double.IsNaN(capC) || factors[i] <= capC) return i;
            int best = -1;
            for (int j = 0; j < factors.Count; j++)
                if (factors[j] > 0 && factors[j] <= capC && (best < 0 || factors[j] > factors[best])) best = j;
            return best;
        }

        /// <summary>
        /// USI's warp engine status while it moves the ship: "&lt;speed&gt;c [Max &lt;top here&gt;c] T@&lt;turbo start&gt;c", numbers in the
        /// game's culture (a decimal point or comma, maybe an exponent). False for any other status ("inactive",
        /// "failsafe: 300km").
        /// </summary>
        public static bool TryParseUsiStatus(string? status, out double speedC, out double maxHereC)
        {
            speedC = maxHereC = double.NaN;
            if (string.IsNullOrEmpty(status)) return false;
            string s = status!.Trim();
            int maxAt = s.IndexOf("[Max ", StringComparison.Ordinal);
            if (maxAt <= 0) return false;
            string first = s.Substring(0, maxAt).Trim();
            if (!first.EndsWith("c", StringComparison.Ordinal)) return false;
            if (!Number(first.Substring(0, first.Length - 1), out speedC)) return false;
            int end = s.IndexOf("c]", maxAt, StringComparison.Ordinal);
            if (end < 0) return false;
            string max = s.Substring(maxAt + 5, end - maxAt - 5);
            if (!Number(max, out maxHereC))
            {
                speedC = double.NaN;
                return false;
            }
            return true;
        }

        /// <summary>
        /// USI's warp engine top speed far from every body (its gravity brake gone, the turbo on): warp factor × turbo factor ×
        /// turbo multiplier, in c. NaN when a factor is not positive.
        /// </summary>
        public static double UsiTopSpeedC(double warpFactor, double turboFactor, double turboMult)
        {
            if (!(warpFactor > 0) || !(turboFactor > 0) || !(turboMult > 0)) return double.NaN;
            double top = warpFactor * turboFactor * turboMult;
            return double.IsInfinity(top) ? double.NaN : top;
        }

        private static bool Number(string text, out double value)
        {
            // Formats without group separators: a comma is the decimal separator of the game's culture.
            string t = text.Trim().Replace(',', '.');
            return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }
}
