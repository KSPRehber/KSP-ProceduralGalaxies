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

        /// <summary>
        /// The names of the suborbital vessels (P4 step 7, problem 8), for the warning to list them; may be empty (the warning
        /// then counts them). <see cref="TripConfirm.SuborbitalNamesShown"/> are named, the rest counted.
        /// </summary>
        public IList<string> SuborbitalNames { get; } = new List<string>();
    }

    /// <summary>
    /// The confirm window's title and warning lines (ui-design §6.5 "Confirm travel", §11: plain and direct, no emoji, KSP
    /// time), and its "What happens" lines (<see cref="WhatHappens"/>, P4 step 5).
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
                    if (suborbital > 0 && Named(counts.SuborbitalNames, suborbital) is string named)
                        list.Add(named + (suborbital == 1 ? " is" : " are") + " on a suborbital path and will keep falling when you return.");
                    else if (suborbital > 0)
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

        /// <summary>The save a trip writes before anything changes (the plugin's <c>TravelTransaction.BackupSave</c>).</summary>
        public const string BackupSaveName = "pg-before-trip";

        /// <summary>
        /// The confirm window's "What happens" lines, in the order the trip does them (docs/p4-plan.md step 2: one frame, the
        /// backup save first and the commit save last). <paramref name="toPark"/> counts the vessels of the replaced system (never
        /// the traveller), <paramref name="toRestore"/> the destination's parked vessels. <paramref name="reload"/> is true when
        /// the trip re-skins the traveller's own slot group, so KSP reloads the flight at the end. No parking or loading line for
        /// an Insert trip.
        /// </summary>
        public static IReadOnlyList<string> WhatHappens(TripPlan plan, TripRoute route, string? vesselName, string? destinationName,
            string? replacedName, int toPark, int toRestore, bool reload)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            if (route == null) throw new ArgumentNullException(nameof(route));
            string vessel = string.IsNullOrEmpty(vesselName) ? "The vessel" : vesselName!;
            string dest = string.IsNullOrEmpty(destinationName) ? "the destination" : destinationName!;
            var list = new List<string>(6) { "The game is saved as " + BackupSaveName + ", a backup you can load to undo the trip." };

            if (route.Reskins)
            {
                if (route.ParkedSystem != null)
                {
                    string replaced = string.IsNullOrEmpty(replacedName) ? "The loaded system" : replacedName!;
                    int n = Math.Max(0, toPark);
                    list.Add(n == 0
                        ? replaced + " leaves KSP."
                        : replaced + " leaves KSP. Its " + (n == 1 ? "vessel is" : Count(n) + " vessels are") +
                          " parked in the save and " + (n == 1 ? "comes" : "come") + " back when you load it again.");
                }
                int back = Math.Max(0, toRestore);
                list.Add((string.IsNullOrEmpty(destinationName) ? "The destination" : dest) + " is loaded into KSP." + (back == 0 ? ""
                    : back == 1 ? " The vessel parked there comes back." : " The " + Count(back) + " vessels parked there come back."));
            }

            if (plan.Mode == TravelMode.Cruise)
            {
                string speed = TravelFormat.FractionOfC(plan.CruiseSpeedMps / TravelSettings.SpeedOfLight);
                list.Add(plan.ExitCoastS > 0
                    ? "Time advances by " + TravelFormat.Duration(plan.DurationS) + ": " + TravelFormat.Duration(plan.ExitCoastS) +
                      " to reach the exit radius, then " + TravelFormat.Duration(plan.InterstellarDurationS) + " between the stars at " + speed + "."
                    : "Time advances by " + TravelFormat.Duration(plan.DurationS) + ", " + TravelFormat.LightYears(plan.DistanceLy) + " at " + speed + ".");
            }
            else
                list.Add("Time advances by " + TravelFormat.Duration(plan.DurationS) + ".");
            TargetedArrival? t = plan.Target;
            if (t != null && t.DelayS > 0)
                list[list.Count - 1] += " Of that, " + TravelFormat.Duration(t.DelayS) + " is waiting, so " + t.PlanetName + " is there when the vessel passes.";

            ArrivalPlan? a = plan.Arrival;
            list.Add(a == null
                ? vessel + " arrives near " + dest + "."
                : t != null
                    ? vessel + " arrives " + TravelFormat.Distance(a.EntryRadiusM) + " from " + dest + ", on a path that meets " + t.PlanetName + " " +
                      TravelFormat.Duration(t.MeetAfterEntryS) + " later, passing " + TravelFormat.Distance(t.AltitudeM) + " above it."
                    : vessel + " arrives " + TravelFormat.Distance(a.EntryRadiusM) + " from " + dest + ", on a path that passes " +
                      TravelFormat.Distance(a.PeriapsisRadiusM) + " from it " + TravelFormat.Duration(a.TimeToPeriapsisS) + " later.");

            list.Add(reload ? "The game is saved, and KSP reloads the flight." : "The game is saved.");
            return list;
        }

        private static string Count(int n) => n.ToString("#,0", CultureInfo.InvariantCulture);

        /// <summary>How many suborbital vessels the warning names; the others are "and N more".</summary>
        public const int SuborbitalNamesShown = 3;

        /// <summary>
        /// "A", "A and B", "A, B and C", "A, B, C and 2 more" for <paramref name="count"/> vessels of which
        /// <paramref name="names"/> are known; null when no name is known.
        /// </summary>
        private static string? Named(IList<string>? names, int count)
        {
            var shown = new List<string>(SuborbitalNamesShown);
            if (names != null)
                foreach (string n in names)
                {
                    if (string.IsNullOrWhiteSpace(n)) continue;
                    if (shown.Count == SuborbitalNamesShown) break;
                    shown.Add(n.Trim());
                }
            if (shown.Count == 0) return null;
            int more = Math.Max(0, count - shown.Count);
            if (more > 0) return string.Join(", ", shown.ToArray()) + " and " + Count(more) + " more";
            if (shown.Count == 1) return shown[0];
            return string.Join(", ", shown.GetRange(0, shown.Count - 1).ToArray()) + " and " + shown[shown.Count - 1];
        }
    }
}
