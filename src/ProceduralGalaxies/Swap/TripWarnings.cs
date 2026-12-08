using System;
using System.Collections.Generic;
using KSP.Localization;
using ProceduralGalaxies.Core.Travel;

namespace ProceduralGalaxies.Swap
{
    /// <summary>
    /// What the confirm window warns about (P4 step 5, docs/p4-plan.md step 1 "Confirm-window warnings as data"): the plugin
    /// counts, Core (<see cref="TripConfirm"/>) words them.
    /// </summary>
    internal static class TripWarnings
    {
        /// <summary>
        /// Counts for <paramref name="c"/>'s plan: active contracts whose deadline falls inside the skip, alarms inside the skip
        /// other than the traveller's own (the trip deletes those at the commit), and the vessels the trip parks with the
        /// suborbital ones among them, by name (problem 8, P4 step 7).
        /// </summary>
        internal static TripWarningCounts Count(TripCheck c)
        {
            var w = new TripWarningCounts();
            if (c == null || c.Plan == null) return w;
            double departure = c.Plan.DepartureUt, arrival = c.Plan.ArrivalUt;
            try
            {
                var deadlines = new List<double>();
                if (Contracts.ContractSystem.Instance != null && Contracts.ContractSystem.Instance.Contracts != null)
                    foreach (Contracts.Contract k in Contracts.ContractSystem.Instance.Contracts)
                        if (k != null && k.ContractState == Contracts.Contract.State.Active) deadlines.Add(k.DateDeadline);
                w.ContractsFailing = TripConfirm.CountInSkip(deadlines, departure, arrival);
            }
            catch (Exception e)
            {
                Log.Warn("Trip warnings: contracts could not be read: " + e.Message);
            }
            try
            {
                uint own = c.Vessel != null ? c.Vessel.persistentId : 0;
                var times = new List<double>();
                if (AlarmClockScenario.Instance != null && AlarmClockScenario.Instance.alarms != null)
                    foreach (AlarmTypeBase a in AlarmClockScenario.Instance.alarms.Values)
                        if (a != null && (own == 0 || a.vesselId != own)) times.Add(a.ut);
                w.AlarmsInSkip = TripConfirm.CountInSkip(times, departure, arrival);
            }
            catch (Exception e)
            {
                Log.Warn("Trip warnings: alarms could not be read: " + e.Message);
            }
            if (c.Route != null && c.Route.Reskins)
            {
                w.VesselsToPark = c.ToPark.Count;
                foreach (Vessel v in c.ToPark)
                    if (v != null && (v.situation == Vessel.Situations.SUB_ORBITAL || v.situation == Vessel.Situations.FLYING))
                    {
                        w.SuborbitalVesselsToPark++;
                        w.SuborbitalNames.Add(Localizer.Format(v.vesselName ?? ""));
                    }
            }
            return w;
        }

        /// <summary>How many parked vessels of the destination a re-skin trip brings back (0 for an Insert).</summary>
        internal static int ToRestore(TripCheck c)
        {
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc == null || c == null || c.Route == null || !c.Route.Reskins || c.Destination == null) return 0;
            return sc.Parked.Get(c.Destination).Count;
        }

        /// <summary>True when the trip ends with a flight reload (it re-skins the traveller's own slot group, or the fallback is on).</summary>
        internal static bool Reloads(TripCheck c) =>
            c != null && c.Route != null && c.Route.Reskins && (c.Route.ReplacesOrigin || TravelTransaction.ReskinByReload);
    }
}
