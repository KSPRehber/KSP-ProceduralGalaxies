#if PG_AGENT_BRIDGE
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// Dev only: checks the stock fixes in game (docs/flying-plan.md step 0a).
    /// <list type="bullet">
    /// <item>POST /stockfix/check {angle = -2.9e9, timeS = 3e16}: calls stock <c>UtilMath.ClampRadians</c> and
    /// <c>ClampRadiansPI</c> on the angle (without <c>StockFixes/ClampRadiansLoop</c> they loop for seconds, or for ever on
    /// larger angles) and <c>KSPUtil.PrintDateCompact</c> and <c>PrintDate</c> on the time (without
    /// <c>StockFixes/DateOverflow</c> they throw an OverflowException), and reports the results and how long each took.</item>
    /// </list>
    /// </summary>
    internal static class StockFixProbe
    {
        public static object Dispatch(string method, string path, IDictionary<string, object> body)
        {
            if (method != "POST" || path != "/stockfix/check") return null;
            double angle = Num(body, "angle", -2.9e9);
            double timeS = Num(body, "timeS", 3e16);
            var result = new Dictionary<string, object> { { "ok", true }, { "angle", angle }, { "timeS", timeS } };
            Time(result, "clampRadians", () => UtilMath.ClampRadians(angle).ToString("R", CultureInfo.InvariantCulture));
            Time(result, "clampRadiansPI", () => UtilMath.ClampRadiansPI(angle).ToString("R", CultureInfo.InvariantCulture));
            Time(result, "printDateCompact", () => KSPUtil.PrintDateCompact(timeS, true));
            Time(result, "printDate", () => KSPUtil.PrintDate(timeS, true));
            return result;
        }

        private static void Time(Dictionary<string, object> result, string key, Func<string> call)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                string value = call();
                result[key] = new Dictionary<string, object> { { "value", value }, { "ms", sw.Elapsed.TotalMilliseconds } };
            }
            catch (Exception e)
            {
                result[key] = new Dictionary<string, object> { { "error", e.GetType().Name + ": " + e.Message }, { "ms", sw.Elapsed.TotalMilliseconds } };
            }
        }

        private static double Num(IDictionary<string, object> body, string key, double fallback)
        {
            if (body == null || !body.TryGetValue(key, out object v) || v == null) return fallback;
            return double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : fallback;
        }
    }
}
#endif
