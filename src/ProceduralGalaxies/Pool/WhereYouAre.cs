using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;
using ProceduralGalaxies.Stars;

namespace ProceduralGalaxies.Pool
{
    /// <summary>
    /// "Where you are" (docs/double-pool-plan.md §1, DP11; P4's D3), the plan's <c>PoolGroups.Here()</c> (a name of its own
    /// because Core's <see cref="PoolGroups"/> holds the pure rules: <see cref="PoolGroups.HereSourceFor"/>,
    /// <see cref="PoolGroups.There"/>). With two systems loaded there is no single "loaded system" to measure from:
    /// <list type="bullet">
    /// <item>in flight, the active vessel's star (<see cref="ActiveStar.ForVessel"/>);</item>
    /// <item>in map view and in the Tracking Station, the star of the map's target (a body, or a vessel's main body), as
    /// the sky chooses its view (<c>Rendering/SkyRenderer.ViewStar</c>);</item>
    /// <item>anywhere else (the Space Center), home.</item>
    /// </list>
    /// The here group is the slot group showing that star (none at home); the there group is the other one. Nothing is
    /// stored: roles change whenever the view star does. Main thread; cheap enough to call every frame.
    /// </summary>
    internal static class WhereYouAre
    {
        /// <summary>The star of where you are: a pool ProxyStar slot's body, or Kerbol.</summary>
        internal static CelestialBody Star()
        {
            bool flight = HighLogic.LoadedSceneIsFlight;
            HereSource source = PoolGroups.HereSourceFor(flight, flight && MapView.MapIsEnabled, HighLogic.LoadedScene == GameScenes.TRACKSTATION);
            switch (source)
            {
                case HereSource.ActiveVessel:
                    return ActiveStar.ForVessel(FlightGlobals.ActiveVessel);
                case HereSource.MapTarget:
                    CelestialBody target = MapTargetBody();
                    if (target != null) return ActiveStar.StarOf(target);
                    // No body or vessel focused (a maneuver node, nothing yet): the vessel's star in flight, else home.
                    return flight ? ActiveStar.ForVessel(FlightGlobals.ActiveVessel) : ActiveStar.Kerbol;
                default:
                    return ActiveStar.Kerbol;
            }
        }

        /// <summary>
        /// Where a trip would start (P4's D3, <c>Swap/TripCheck</c>): in flight the active vessel's star whatever map view looks
        /// at; elsewhere <see cref="Star"/>. A travel destination may be anything but this system.
        /// </summary>
        internal static CelestialBody TripStar() =>
            HighLogic.LoadedSceneIsFlight && FlightGlobals.ActiveVessel != null ? ActiveStar.ForVessel(FlightGlobals.ActiveVessel) : Star();

        /// <summary>The here group: the slot group of <see cref="Star"/>, or -1 at home.</summary>
        internal static int Group() => GroupOf(Star());

        /// <summary>The there group (<see cref="PoolGroups.There"/>): the other group, or -1 at home (every group is "there").</summary>
        internal static int There() => PoolGroups.There(Group(), PoolRegistry.GroupCount);

        /// <summary>The slot group of a star body: its pool slot's group, -1 for Kerbol (or null).</summary>
        internal static int GroupOf(CelestialBody star) => PoolRegistry.GroupOf(star);

        /// <summary>The system of where you are: its star's VBID, <see cref="HomeSystem.Id"/> at home; null without a galaxy.</summary>
        internal static Vbid System() => SystemOf(Star());

        /// <summary>
        /// The system a star body shows: the system of its slot group, home for Kerbol. Null without a galaxy. A pool star of a
        /// group that shows nothing cannot be a view star (hidden slots are not map targets and hold no vessels); it reads as home.
        /// </summary>
        internal static Vbid SystemOf(CelestialBody star)
        {
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc == null || !sc.IsInitialized) return null;
            int group = GroupOf(star);
            return (group >= 0 ? sc.SystemIn(group) : null) ?? HomeSystem.Id(sc.Seed);
        }

        /// <summary>The body the map is looking at: a body, or a vessel's main body; null for anything else.</summary>
        internal static CelestialBody MapTargetBody()
        {
            MapObject t = PlanetariumCamera.fetch != null ? PlanetariumCamera.fetch.target : null;
            if (t == null) return null;
            if (t.celestialBody != null) return t.celestialBody;
            return t.vessel != null ? t.vessel.mainBody : null;
        }
    }
}
