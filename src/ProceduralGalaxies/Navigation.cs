using System;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;

namespace ProceduralGalaxies
{
    /// <summary>
    /// The navigation service (docs/p5-plan.md decision 8, step 6): one selection and one travel destination shared by the
    /// sky, the galaxy map and the navigator's panels, with events. The destination is a star's VBID kept in
    /// <see cref="GalaxyScenario"/>, so it survives the scene loads of a swap and save/load; P4 plans the trip from it.
    /// Main thread only.
    /// </summary>
    internal static class Navigation
    {
        /// <summary>The selected star or body, or null.</summary>
        public static Vbid Selected { get; private set; }

        /// <summary>Where <see cref="Selected"/> came from: "sky", "map", "panel" or "dev".</summary>
        public static string SelectedFrom { get; private set; }

        /// <summary>Raised after the selection changes: (id or null, source).</summary>
        public static event Action<Vbid, string> SelectionChanged;

        /// <summary>Raised after the destination is set or cleared: the new destination or null.</summary>
        public static event Action<Vbid> DestinationChanged;

        /// <summary>Bumped on every destination change, so views that cache a model know to rebuild it.</summary>
        public static int DestinationRevision { get; private set; }

        public static Vbid Destination => GalaxyScenario.Instance != null && GalaxyScenario.Instance.IsInitialized ? GalaxyScenario.Instance.Destination : null;

        /// <summary>
        /// Selects a star or body. With <paramref name="openDetail"/>, the navigator opens on the Galaxy tab with its detail
        /// (the map does this; the sky only does when the navigator is already open).
        /// </summary>
        public static void Select(Vbid id, string source, bool openDetail)
        {
            bool changed = !Equals(id, Selected);
            Selected = id;
            SelectedFrom = source;
            if (changed) SelectionChanged?.Invoke(id, source);
            if (openDetail && id != null) UI.NavigatorController.Current?.ShowStar(id);
        }

        /// <summary>Why <paramref name="star"/> cannot be the destination, or null when it can.</summary>
        public static string CannotTarget(Vbid star)
        {
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc == null || !sc.IsInitialized) return "No galaxy in this save.";
            if (star == null) return "Nothing selected.";
            if (star.Seed != sc.Seed) return "That star belongs to another galaxy.";
            if (star.Depth != 0) return "Only a star can be a travel destination.";
            // The system a trip would start from (double pool step 3, P4's D3): the vessel's in flight, where you are elsewhere.
            // Not "the loaded system": with a vessel at home, a loaded system is a destination like any other.
            Vbid current = Pool.WhereYouAre.SystemOf(Pool.WhereYouAre.TripStar()) ?? HomeSystem.Id(sc.Seed);
            if (star.Equals(current) || (HomeSystem.IsHome(current) && HomeSystem.IsHome(star))) return "You are already in that system.";
            return null;
        }

        /// <summary>Sets the travel destination. Returns why not, or null when it was set.</summary>
        public static string SetDestination(Vbid star)
        {
            string why = CannotTarget(star);
            if (why != null) return why;
            if (star.Equals(Destination)) return null;
            GalaxyScenario.Instance.Destination = star;
            DestinationRevision++;
            Log.Info("Navigation: destination set to " + star);
            DestinationChanged?.Invoke(star);
            return null;
        }

        public static void ClearDestination()
        {
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc == null || sc.Destination == null) return;
            sc.Destination = null;
            DestinationRevision++;
            Log.Info("Navigation: destination cleared");
            DestinationChanged?.Invoke(null);
        }

        /// <summary>Called by <see cref="GalaxyScenario"/> after a load, so views pick up the stored destination.</summary>
        public static void DestinationLoaded()
        {
            DestinationRevision++;
            DestinationChanged?.Invoke(Destination);
        }

        /// <summary>Opens the galaxy map (if it can open) and flies to the star or body's star. Returns why not, or null.</summary>
        public static string ShowOnMap(Vbid id)
        {
            if (id == null) return "Nothing selected.";
            GalaxyMap.GalaxyMapMode map = GalaxyMap.GalaxyMapMode.Instance;
            if (map == null) return "The galaxy map is not available.";
            if (!GalaxyMap.GalaxyMapMode.IsOpen)
            {
                string why = map.Open();
                if (why != null) return why;
            }
            Select(id, Selected != null && Selected.Equals(id) ? SelectedFrom : "panel", false);
            map.FlyToStar(id);
            return null;
        }
    }
}
