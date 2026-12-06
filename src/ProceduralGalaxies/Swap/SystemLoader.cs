using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;
using ProceduralGalaxies.Persistence;
using ProceduralGalaxies.Pool;

namespace ProceduralGalaxies.Swap
{
    /// <summary>
    /// Loads a generated system into KSP from the galaxy map (docs/p5-plan.md step 7c), without a vessel travelling there.
    /// KSP holds Kerbol's system and one generated system: loading another re-skins the pool, so every vessel in the
    /// loaded one is parked (kept in the save) until that system is loaded again, as travel does (P4).
    /// <list type="bullet">
    /// <item><see cref="Prepare"/> generates and maps the system on a worker (pure Core).</item>
    /// <item><see cref="Load"/> applies it on the main thread (about 300 ms for a full system). In the Tracking Station every
    /// vessel is a ProtoVessel, which is what parking works on. In flight (owner, 2026-12-04) it is the in-flight re-skin of
    /// P4 step 2 (<see cref="InFlightReskin"/>), allowed while the active vessel is in Kerbol's system.</item>
    /// <item>With the active vessel inside the loaded system, KSP cannot swap the bodies under it at all (owner: "handle
    /// universe views ... while on a craft that's on a loadable universe"): the map only browses.</item>
    /// </list>
    /// Loads go into slot group 0 (<see cref="SkinApplier.LoadGroup"/>) and touch nothing of group 1. Double pool step 4:
    /// both scenes choose the group (DP6), "already loaded" means either group, and the confirm names what leaves KSP.
    /// </summary>
    internal static class SystemLoader
    {
        /// <summary>Why <paramref name="star"/> cannot be loaded now, or null when it can.</summary>
        internal static string WhyNot(Vbid star)
        {
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (star == null || sc == null) return "No galaxy in this save.";
            if (HomeSystem.IsHome(star)) return "Kerbol is always loaded.";
            if (star.Equals(sc.CurrentSystem)) return null; // already loaded: nothing to do
            // DP4: never load a system the other group shows (only the dev routes put one there until step 4). Asked before
            // anything is parked: a refused apply changes nothing.
            if (SkinApplier.WhyNotLoad(sc, SkinApplier.LoadGroup, star) != null)
                return "That system is already loaded in KSP's second slot group.";
            if (SwapTransaction.Instance != null && SwapTransaction.Instance.Busy) return "A swap is running.";
            if (TravelTransaction.Instance != null && TravelTransaction.Instance.Busy) return "A trip is in progress.";
            if (HighLogic.LoadedSceneIsFlight)
            {
                Vessel v = FlightGlobals.ActiveVessel;
                PoolSlot vesselStar = v != null && v.mainBody != null ? PoolRegistry.Find(Stars.ActiveStar.StarOf(v.mainBody)) : null;
                if (vesselStar != null)
                    return "Your vessel is in " + NameOf(sc.SystemIn(vesselStar.Definition.Group)) + ", so KSP can't load another system while you fly there.";
                return InFlightReskin.WhyNot(v);
            }
            if (HighLogic.LoadedScene != GameScenes.TRACKSTATION) return "Load it from the Tracking Station or from flight.";
            if (!PoolRegistry.IsReady) return "The body pool is not ready.";
            return null;
        }

        /// <summary>The vessels that loading another system would park: every vessel in the system the load replaces.</summary>
        internal static List<string> VesselsToPark()
        {
            var names = new List<string>();
            if (HighLogic.LoadedSceneIsFlight)
            {
                // Protos go stale in flight (research 25 §1.3): count the live vessels by their main body.
                foreach (Vessel v in VesselParking.GroupVessels(SkinApplier.LoadGroup))
                    names.Add(KSP.Localization.Localizer.Format(v.vesselName));
                return names;
            }
            FlightState state = HighLogic.CurrentGame?.flightState;
            if (state?.protoVessels == null) return names;
            var pool = new HashSet<int>();
            foreach (PoolSlot s in PoolRegistry.SlotsOf(SkinApplier.LoadGroup)) if (s.Body != null) pool.Add(s.Body.flightGlobalsIndex);
            foreach (ProtoVessel pv in state.protoVessels)
                if (pv?.orbitSnapShot != null && pool.Contains(pv.orbitSnapShot.ReferenceBodyIndex))
                    names.Add(KSP.Localization.Localizer.Format(pv.vesselName)); // stock craft names are #autoLOC tags
            return names;
        }

        /// <summary>Generates and maps <paramref name="star"/>'s system on a worker.</summary>
        internal static Task<MaterializeSpec> Prepare(Vbid star)
        {
            int density = GalaxyScenario.Instance != null ? GalaxyScenario.Instance.DensityPerMille : 1000;
            int surfaceVersion = SurfacePins.For(GalaxyScenario.Instance, star); // vessels parked there keep their ground
            return Task.Run(() => TestSystems.Regenerate(star, density, surfaceVersion));
        }

        /// <summary>
        /// Applies a prepared system (main thread, Tracking Station or flight): parks the loaded system's vessels, re-skins the
        /// pool, restores the vessels parked in this one earlier. Returns null on success, else why it failed.
        /// </summary>
        internal static string Load(MaterializeSpec spec)
        {
            Vbid star = spec?.Source?.Star?.Id;
            string why = WhyNot(star);
            if (why != null) return why;
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (star.Equals(sc.CurrentSystem)) return null;
            foreach (MaterializeIssue i in spec.Issues)
                if (i.Severity == IssueSeverity.Invalid) return spec.Source.DisplayName + " maps with an invalid value: " + i.Message;
            if (HighLogic.LoadedSceneIsFlight) return LoadInFlight(sc, star, spec);
            var sw = Stopwatch.StartNew();
            Vbid before = sc.CurrentSystem;
            int group = SkinApplier.LoadGroup;
            int parked = VesselParking.ParkPoolVessels(sc, group);
            MaterializedSystem sys = SkinApplier.Build(star, spec.Bodies, spec.Profile.Name, group);
            if (sys == null) return "The system could not be assigned to the body pool.";
            bool ok = SkinApplier.Apply(sc, group, sys, "map");
            int restored = ok && sc.CurrentSystem != null ? VesselParking.RestoreSystem(sc.CurrentSystem, sc) : 0;
            Log.Info("Load: " + spec.Source.DisplayName + " (" + star + ") " + (ok ? "loaded" : "FAILED") + " from the galaxy map in " +
                     sw.ElapsedMilliseconds + " ms (main thread); was " + (before?.ToString() ?? "none") + "; parked " + parked + ", restored " + restored);
            return ok ? null : "Loading " + spec.Source.DisplayName + " failed; see the log.";
        }

        /// <summary>
        /// The galaxy map's load in flight, with the active vessel in Kerbol's system (research 25 §1, P0.9, P0.10, P0.16): warp
        /// 1×, every loaded vessel packed, target and map focus off the loaded system, its vessels parked (<c>BackupVessel</c>
        /// first), the apply, <c>ResetAndWait</c> on every shown sphere, the restore, the CommNet reset. Revert is blocked
        /// afterwards, as after a trip: the pool was re-skinned since this flight's launch (00-SUMMARY cheat sheet #34).
        /// Nothing is saved; the next save writes the new state.
        /// </summary>
        private static string LoadInFlight(GalaxyScenario sc, Vbid star, MaterializeSpec spec)
        {
            var sw = Stopwatch.StartNew();
            Vessel active = FlightGlobals.ActiveVessel;
            Vbid before = sc.CurrentSystem;
            int group = SkinApplier.LoadGroup;
            TimeWarp.SetRate(0, true); // verified in M1; the apply is one long frame and must land on rails at 1×
            int packed = InFlightReskin.Pack();
            string cleared = InFlightReskin.ClearPoolTargets(active, false, group);
            int parked = 0, expected = 0, restored = 0, expectedBack = 0, pqs = 0;
            bool commNet = false;
            try
            {
                parked = InFlightReskin.Park(sc, active, group, out expected);
            }
            catch (Exception e)
            {
                // Put back what was parked: the loaded system stays loaded, with all its vessels.
                Log.Error("Load in flight: parking failed (" + e.Message + "); restoring what was parked");
                if (before != null) VesselParking.RestoreSystem(before, sc);
                return "Loading " + spec.Source.DisplayName + " failed: a vessel in " + NameOf(before) + " could not be parked.";
            }
            try
            {
                InFlightReskin.Apply(sc, group, star, spec, "map (flight)");
                pqs = InFlightReskin.ResetTerrain(group);
                restored = InFlightReskin.Restore(sc, star, out expectedBack);
                commNet = InFlightReskin.ResetCommNet();
            }
            catch (Exception e)
            {
                // The apply hid the group's slots on failure; the parked vessels wait in the save, as after a failed Tracking
                // Station load.
                Log.Error("Load in flight: " + spec.Source.DisplayName + " (" + star + ") failed after " + sw.ElapsedMilliseconds + " ms: " + e);
                return "Loading " + spec.Source.DisplayName + " failed; see the log.";
            }
            sc.RevertBlocked = true;
            FlightDriver.CanRevertToPostInit = false;
            FlightDriver.CanRevertToPrelaunch = false;
            Log.Info("Load: " + spec.Source.DisplayName + " (" + star + ") loaded from the galaxy map in flight in " + sw.ElapsedMilliseconds +
                     " ms; was " + (before?.ToString() ?? "none") + "; packed " + packed + ", parked " + parked + " of " + expected + ", restored " +
                     restored + " of " + expectedBack + ", " + pqs + " spheres reset, CommNet reset " + commNet + (cleared != null ? ", cleared " + cleared : ""));
            return null;
        }

        private static string NameOf(Vbid star)
        {
            if (star == null) return "a generated system";
            MaterializedSystem shown = GalaxyScenario.Instance?.MaterializedIn(GalaxyScenario.Instance.GroupShowing(star));
            return shown != null && shown.Bodies.Count > 0 ? Clean(shown.Bodies[0].Spec.DisplayName) : star.ToString();
        }

        private static string Clean(string name) => name != null && name.EndsWith("^N", StringComparison.Ordinal) ? name.Substring(0, name.Length - 2) : name;
    }
}
