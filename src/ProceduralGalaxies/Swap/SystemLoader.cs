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
    /// loaded one is parked (kept in the save) until that system is loaded again, as travel will do (P4).
    /// <list type="bullet">
    /// <item><see cref="Prepare"/> generates and maps the system on a worker (pure Core).</item>
    /// <item><see cref="Load"/> applies it on the main thread (about 300 ms for a full system), in the Tracking Station
    /// only: there every vessel is a ProtoVessel, which is what parking works on.</item>
    /// <item>In flight the map only browses. With the active vessel inside the loaded system, KSP cannot swap the bodies
    /// under it at all (owner: "handle universe views ... while on a craft that's on a loadable universe").</item>
    /// </list>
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
            if (HighLogic.LoadedSceneIsFlight)
            {
                Vessel v = FlightGlobals.ActiveVessel;
                if (v != null && v.mainBody != null && PoolRegistry.Find(Stars.ActiveStar.StarOf(v.mainBody)) != null)
                    return "Your vessel is in " + NameOf(sc.CurrentSystem) + ", so KSP can't load another system while you fly there.";
                return "Load it from the Tracking Station.";
            }
            if (HighLogic.LoadedScene != GameScenes.TRACKSTATION) return "Load it from the Tracking Station.";
            if (SwapTransaction.Instance != null && SwapTransaction.Instance.Busy) return "A swap is running.";
            if (!PoolRegistry.IsReady) return "The body pool is not ready.";
            return null;
        }

        /// <summary>The vessels that loading another system would park: every vessel in the loaded generated system.</summary>
        internal static List<string> VesselsToPark()
        {
            var names = new List<string>();
            FlightState state = HighLogic.CurrentGame?.flightState;
            if (state?.protoVessels == null) return names;
            var pool = new HashSet<int>();
            foreach (PoolSlot s in PoolRegistry.Slots) if (s.Body != null) pool.Add(s.Body.flightGlobalsIndex);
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
        /// Applies a prepared system (main thread, Tracking Station): parks the loaded system's vessels, re-skins the pool,
        /// restores the vessels parked in this one earlier. Returns null on success, else why it failed.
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
            var sw = Stopwatch.StartNew();
            Vbid before = sc.CurrentSystem;
            int parked = VesselParking.ParkPoolVessels(sc);
            MaterializedSystem sys = SkinApplier.Build(star, spec.Bodies, spec.Profile.Name);
            if (sys == null) return "The system could not be assigned to the body pool.";
            bool ok = SkinApplier.Apply(sc, sys, "map");
            int restored = ok && sc.CurrentSystem != null ? VesselParking.RestoreSystem(sc.CurrentSystem, sc) : 0;
            Log.Info("Load: " + spec.Source.DisplayName + " (" + star + ") " + (ok ? "loaded" : "FAILED") + " from the galaxy map in " +
                     sw.ElapsedMilliseconds + " ms (main thread); was " + (before?.ToString() ?? "none") + "; parked " + parked + ", restored " + restored);
            return ok ? null : "Loading " + spec.Source.DisplayName + " failed; see the log.";
        }

        private static string NameOf(Vbid star)
        {
            if (star == null) return "a generated system";
            GalaxyScenario sc = GalaxyScenario.Instance;
            return sc?.Materialized != null && star.Equals(sc.CurrentSystem) && sc.Materialized.Bodies.Count > 0
                ? Clean(sc.Materialized.Bodies[0].Spec.DisplayName) : star.ToString();
        }

        private static string Clean(string name) => name != null && name.EndsWith("^N", StringComparison.Ordinal) ? name.Substring(0, name.Length - 2) : name;
    }
}
