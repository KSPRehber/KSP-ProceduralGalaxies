using System;
using System.Collections.Generic;
using System.Globalization;

namespace ProceduralGalaxies.Core.Travel
{
    /// <summary>
    /// What the plugin counts for the confirm window (docs/p4-plan.md step 1, "Confirm-window warnings as data"). Core turns
    /// the counts into sentences (<see cref="TripConfirm.Warnings(TripPlan, TripRoute, TripWarningCounts, string)"/>). Negative counts count as 0.
    /// </summary>
    public sealed class TripWarningCounts
    {
        /// <summary>Active contracts whose deadline falls inside the time skip (<see cref="TripConfirm.CountInSkip"/>); they fail.</summary>
        public int ContractsFailing { get; set; }

        /// <summary>Alarms whose time falls inside the time skip; they all go off when time advances.</summary>
        public int AlarmsInSkip { get; set; }

        /// <summary>Vessels of the parked system that will be parked (never the traveller, never home vessels).</summary>
        public int VesselsToPark { get; set; }

        /// <summary>Of <see cref="VesselsToPark"/>, those on a suborbital path (flying or falling); they keep falling when restored.</summary>
        public int SuborbitalVesselsToPark { get; set; }
    }

    /// <summary>
    /// The confirm window's title and warning lines (ui-design §6.5 "Confirm travel", §11: plain and direct, no emoji, KSP
    /// time). Independent of how the trip runs (decision D1 is open), so the "What happens" steps are not here.
    /// </summary>
    public static class TripConfirm
    {
        public const string RevertWarning = "Revert to launch is not available after this.";

        /// <summary>"Confirm cruise" / "Confirm jump".</summary>
        public static string Title(TravelMode mode) => mode == TravelMode.Cruise ? "Confirm cruise" : "Confirm jump";

        /// <summary>
        /// How many of <paramref name="times"/> (UTs: contract deadlines, alarm times) fall inside the skip
        /// (<paramref name="departureUt"/>, <paramref name="arrivalUt"/>]. Times ≤ 0, NaN and infinite are ignored: KSP
        /// writes 0 for "no deadline".
        /// </summary>
        public static int CountInSkip(IEnumerable<double> times, double departureUt, double arrivalUt)
        {
            if (times == null) throw new ArgumentNullException(nameof(times));
            int n = 0;
            foreach (double t in times)
                if (t > 0 && !double.IsInfinity(t) && t > departureUt && t <= arrivalUt) n++;
            return n;
        }

        /// <summary>
        /// The warning lines for the confirm window, in order: the plan's own warnings (arrival, clearance), contracts that
        /// will fail, alarms that will go off, vessels to park and the suborbital ones among them (only when the trip re-skins,
        /// decision D2), and last "Revert to launch is not available after this." (decision D8).
        /// <paramref name="parkedSystemName"/> names the loaded system whose vessels are parked; it may be null.
        /// </summary>
        public static IReadOnlyList<string> Warnings(TripPlan plan, TripRoute route, TripWarningCounts counts, string? parkedSystemName)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            var list = new List<string>(plan.Warnings);
            list.AddRange(Warnings(route, counts, parkedSystemName));
            return list;
        }

        /// <summary>As <see cref="Warnings(TripPlan, TripRoute, TripWarningCounts, string)"/>, without the plan's own warnings.</summary>
        public static IReadOnlyList<string> Warnings(TripRoute route, TripWarningCounts counts, string? parkedSystemName)
        {
            if (route == null) throw new ArgumentNullException(nameof(route));
            if (counts == null) throw new ArgumentNullException(nameof(counts));
            var list = new List<string>(5);

            int contracts = Math.Max(0, counts.ContractsFailing);
            if (contracts > 0)
                list.Add(contracts == 1
                    ? "1 contract will fail: its deadline falls during the trip."
                    : Count(contracts) + " contracts will fail: their deadlines fall during the trip.");

            int alarms = Math.Max(0, counts.AlarmsInSkip);
            if (alarms > 0)
                list.Add(alarms == 1
                    ? "1 alarm falls during the trip and will go off when you arrive."
                    : Count(alarms) + " alarms fall during the trip and will all go off when you arrive.");

            if (route.ParkedSystem != null) // only a re-skin parks, and only when something was loaded
            {
                int suborbital = Math.Max(0, counts.SuborbitalVesselsToPark);
                int park = Math.Max(Math.Max(0, counts.VesselsToPark), suborbital);
                if (park > 0)
                {
                    // The traveller is never parked: when it leaves from the parked system, the others are "other vessels".
                    bool fromThere = route.ParkedSystem.Equals(route.Origin);
                    string what = park == 1 ? (fromThere ? "other vessel" : "vessel") : (fromThere ? "other vessels" : "vessels");
                    string star = string.IsNullOrEmpty(parkedSystemName) ? "the loaded star" : parkedSystemName!;
                    list.Add(Count(park) + " " + what + " around " + star + " will be parked in the save.");
                    if (suborbital > 0)
                        list.Add(suborbital == park
                            ? (park == 1 ? "It is" : park == 2 ? "Both are" : "All " + Count(park) + " are") +
                              " on a suborbital path and will keep falling when you return."
                            : Count(suborbital) + " of them " + (suborbital == 1 ? "is" : "are") +
                              " on a suborbital path and will keep falling when you return.");
                }
            }

            list.Add(RevertWarning);
            return list;
        }

        private static string Count(int n) => n.ToString("#,0", CultureInfo.InvariantCulture);
    }
}
