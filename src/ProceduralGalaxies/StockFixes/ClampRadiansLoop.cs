using System;
using HarmonyLib;

namespace ProceduralGalaxies.StockFixes
{
    /// <summary>
    /// Stock <c>UtilMath.ClampRadians</c> and <c>ClampRadiansPI</c> (KSP 1.12.5, decompile) bring an angle into range by
    /// subtracting or adding 2π (π) in a loop. Past about 1e17 rad a subtraction no longer changes the double, and for
    /// ±Infinity it never does, so the loop never ends and the game freezes; from about 1e10 rad it already takes seconds.
    /// Found 2026-12-08 by the far-precision experiment (branch exp-far-precision, docs/research/29-full-scale-galaxy.md): with a
    /// generated system 1e16 m or more from Kerbol, stock's Maneuver Planner app (<c>ManeuverTool</c> → <c>TransferTypeSimple</c>
    /// → <c>TransferMath.AlignmentTime</c>) froze the game when a fast ship entered the star's sphere of influence.
    /// <para>For angles under 1e6 rad stock runs unchanged. Larger finite angles are reduced with a remainder instead of the loop
    /// (stock's ranges: [0, 2π], and (0, π] or [-π, 0) by sign); an infinite angle gives NaN.</para>
    /// M1-VERIFY: that the freeze is this loop (the experiment's re-run with the patch is the check).
    /// </summary>
    internal static class ClampRadiansLoop
    {
        private const double Huge = 1e6;
        private static int logged;

        /// <summary>The first few huge angles go to the log with the caller, so a freeze this prevents can be traced.</summary>
        private static void Note(string method, double angle)
        {
            if (logged >= 5) return;
            logged++;
            string caller;
            try
            {
                var trace = new System.Diagnostics.StackTrace(2, false);
                var frames = new System.Collections.Generic.List<string>();
                for (int i = 0; i < trace.FrameCount && i < 4; i++)
                {
                    System.Reflection.MethodBase m = trace.GetFrame(i)?.GetMethod();
                    if (m != null) frames.Add(m.DeclaringType?.Name + "." + m.Name);
                }
                caller = string.Join(" <- ", frames.ToArray());
            }
            catch (Exception e)
            {
                caller = "unknown (" + e.Message + ")";
            }
            Log.Warn("Stock " + method + " given " + angle.ToString("R", System.Globalization.CultureInfo.InvariantCulture) +
                     " rad; reduced without stock's loop (which would not end). Called from " + caller);
        }

        [HarmonyPatch(typeof(UtilMath), nameof(UtilMath.ClampRadians))]
        private static class TwoPi
        {
            private static bool Prefix(double angle, ref double __result)
            {
                if (!(Math.Abs(angle) >= Huge)) return true; // normal angles, and NaN, go through stock
                Note(nameof(UtilMath.ClampRadians), angle);
                if (double.IsInfinity(angle)) { __result = double.NaN; return false; }
                double r = angle % (2 * Math.PI);
                __result = r < 0 ? r + 2 * Math.PI : r;
                return false;
            }
        }

        [HarmonyPatch(typeof(UtilMath), nameof(UtilMath.ClampRadiansPI))]
        private static class Pi
        {
            private static bool Prefix(double angle, ref double __result)
            {
                if (!(Math.Abs(angle) >= Huge)) return true;
                Note(nameof(UtilMath.ClampRadiansPI), angle);
                if (double.IsInfinity(angle)) { __result = double.NaN; return false; }
                // Stock steps by π here (not 2π): a positive angle ends in (0, π], a negative one in [-π, 0).
                double r = angle % Math.PI;
                if (r == 0) r = angle > 0 ? Math.PI : -Math.PI;
                __result = r;
                return false;
            }
        }
    }
}
