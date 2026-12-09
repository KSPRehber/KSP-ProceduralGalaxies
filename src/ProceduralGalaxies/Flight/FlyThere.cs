using System;
using ProceduralGalaxies.Core.Flight;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;
using ProceduralGalaxies.Swap;
using UnityEngine;

namespace ProceduralGalaxies.Flight
{
    /// <summary>
    /// The Travel tab's "Fly there" actions (docs/flying-plan.md step 4, FD7, FD8, FD11), shared with the dev routes:
    /// "Point at target" writes the flight record, sets the target (the star's body when loaded, else
    /// <see cref="StarTarget"/>), holds SAS on it when it can, and loads the system at once when a slot group is free;
    /// "Load now" loads it whatever it replaces (with the warnings said first). Main thread.
    /// </summary>
    internal static class FlyThere
    {
        /// <summary>The split load started by "Point at target" or "Load now", while it runs (and its result after).</summary>
        internal static SystemLoader.LoadOutcome Loading { get; private set; }

        /// <summary>
        /// FD7's "a group is free": the group a load of <paramref name="star"/> would use shows nothing, or a system with no
        /// vessels that no other vessel flies to. False when it cannot be loaded now or is loaded already.
        /// </summary>
        internal static bool GroupFree(Vbid star, Guid self)
        {
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc == null || star == null || sc.IsLoaded(star) || HomeSystem.IsHome(star)) return false;
            if (SystemLoader.WhyNot(star) != null) return false;
            int group = SystemLoader.GroupFor(star, out _);
            if (group < 0) return false;
            Vbid there = sc.SystemIn(group);
            if (there == null) return true;
            return !SystemLoader.GroupHoldsVessels(group) && !FlightRecords.Keeps(there, self);
        }

        /// <summary>What a load of <paramref name="star"/> would do now, for the card: replaces nothing, or what (FD8 warning included).</summary>
        internal static string LoadLine(Vbid star)
        {
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc == null || star == null) return null;
            if (HomeSystem.IsHome(star) || sc.IsLoaded(star)) return StarPlaces.NameOf(star) + " is loaded in KSP.";
            if (Loading != null && Loading.Pending && star.Equals(Loading.Star)) return "Loading " + StarPlaces.NameOf(star) + " into KSP...";
            string why = SystemLoader.WhyNot(star);
            if (why != null) return StarPlaces.NameOf(star) + " is not in KSP yet. " + why;
            string replaces = SystemLoader.ReplacesText(star);
            return StarPlaces.NameOf(star) + " is not in KSP yet. " + (replaces ?? "A slot group is free.") +
                   " Otherwise it loads when the vessel gets near.";
        }

        /// <summary>"Point at target": null when done (<paramref name="done"/> says what happened), else why not.</summary>
        internal static string PointAtTarget(Vessel v, Vbid star, out string done)
        {
            done = null;
            if (!HighLogic.LoadedSceneIsFlight || v == null) return "Only in flight.";
            if (star == null) return "Choose a destination first.";
            if (StarPlaces.InSystemOf(v, star)) return "The vessel is already in " + StarPlaces.NameOf(star) + "'s system.";
            // A load stops a warp drive (FD13): while one is engaged the star loads at the approach radius instead.
            bool driving = WarpDrives.EngagedOn(v) != null;
            bool free = !driving && GroupFree(star, v.id);
            FlightRecords.Point(v, star, FlightRecord.SourcePoint);
            SetTarget(v, star, "point at target");
            bool sas = HoldTarget(v);
            string name = StarPlaces.NameOf(star);
            done = "Pointing at " + name + (sas ? " (SAS holds the target)." : ".");
            if (free)
            {
                string why = StartLoad(star);
                done += why == null ? " Loading " + name + " into KSP." : " " + why;
            }
            else if (!StarPlaces.IsLoaded(star))
                done += " " + name + " loads when the vessel gets near" + (driving ? " (a load now would stop the warp drive)." : ".");
            return null;
        }

        /// <summary>"Load now": null when the load started, else why not.</summary>
        internal static string LoadNow(Vbid star) => StartLoad(star);

        private static string StartLoad(Vbid star)
        {
            if (Loading != null && Loading.Pending) return "A load is already running.";
            SystemLoader.LoadOutcome o = SystemLoader.LoadNow(star, split: true);
            if (!o.Ok) return o.Error;
            Loading = o;
            Log.Info("Fly there: loading " + o.Name + " (" + star + ") into slot group " + o.Group + (o.Replaced != null ? " in place of " + o.ReplacedName : ""));
            return null;
        }

        /// <summary>Sets <paramref name="v"/>'s target to the star: its body when loaded, else the empty point (F0.9).</summary>
        internal static void SetTarget(Vessel v, Vbid star, string why)
        {
            if (v == null || star == null || FlightGlobals.fetch == null || v != FlightGlobals.ActiveVessel) return;
            ITargetable t = StarPlaces.BodyOf(star);
            if (t == null) t = StarTarget.For(star);
            else if (StarTarget.Current != null) StarTarget.Remove();
            if (FlightGlobals.fetch.VesselTarget == t) return;
            // M1-VERIFY (F0.9 passed): stock keeps a custom Direction-mode target and the navball shows it.
            FlightGlobals.fetch.SetVesselTarget(t, true);
            Log.Info("Fly there: target set to " + t.GetDisplayName() + " for '" + v.vesselName + "' (" + why + ")");
        }

        /// <summary>SAS on and holding the target, when the vessel has SAS and the mode is available; true when it does.</summary>
        private static bool HoldTarget(Vessel v)
        {
            try
            {
                if (v.Autopilot == null || !v.Autopilot.CanSetMode(VesselAutopilot.AutopilotMode.Target)) return false;
                if (!v.ActionGroups[KSPActionGroup.SAS]) v.ActionGroups.SetGroup(KSPActionGroup.SAS, true);
                return v.Autopilot.SetMode(VesselAutopilot.AutopilotMode.Target);
            }
            catch (Exception e)
            {
                Log.Warn("Fly there: SAS target hold failed: " + e.Message);
                return false;
            }
        }
    }
}
