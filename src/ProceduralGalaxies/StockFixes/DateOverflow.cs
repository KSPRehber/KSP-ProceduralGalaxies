using System;
using System.Reflection;
using HarmonyLib;

namespace ProceduralGalaxies.StockFixes
{
    /// <summary>
    /// Stock <c>KSPUtil.DefaultDateTimeFormatter.get_date_from_UT</c> (KSP 1.12.5, decompile) casts <c>time / yearLength</c> to an
    /// int and takes <c>Mathf.Abs</c> of it. Past about 2e16 s (a Kerbin year is 9 203 545 s) the cast gives int.MinValue and
    /// Abs throws an OverflowException. Found 2026-12-08 by the far-precision experiment (branch exp-far-precision,
    /// docs/research/29-full-scale-galaxy.md): with a generated system 1e17 m from Kerbol, stock's Maneuver Planner app printed
    /// transfer times that long every frame (<c>TransferTypeSimple.OnUpdate</c> → <c>KSPUtil.PrintDateCompact</c>) and threw
    /// each time. The prefix clamps the time to what the year counter can hold; such a date is meaningless either way.
    /// </summary>
    [HarmonyPatch]
    internal static class DateOverflow
    {
        private static MethodBase TargetMethod() =>
            AccessTools.Method(AccessTools.Inner(typeof(KSPUtil), "DefaultDateTimeFormatter"), "get_date_from_UT");

        private static void Prefix(ref double time, int year_len)
        {
            double limit = (int.MaxValue - 1) * (double)Math.Max(1, year_len);
            if (time > limit) time = limit;
            else if (time < -limit) time = -limit;
            else if (double.IsNaN(time)) time = 0;
        }
    }
}
