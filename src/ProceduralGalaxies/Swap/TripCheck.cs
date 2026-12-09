using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Sky;
using ProceduralGalaxies.Core.Travel;
using ProceduralGalaxies.Persistence;
using ProceduralGalaxies.Pool;
using ProceduralGalaxies.Stars;

namespace ProceduralGalaxies.Swap
{
    /// <summary>
    /// The "Before you go" gate and the plan of one trip for the active vessel (docs/p4-plan.md step 1 "For step 2
    /// (plugin)" items 1-3): the origin is the vessel's star (D3), <see cref="TripRoute.Classify"/> decides the trip kind,
    /// <see cref="ExitDetector"/> feeds the cruise row, KSP's rotating-frame altitude feeds the altitude row, and
    /// <see cref="TripPlanner"/> gives the skip (<see cref="TripPlan.DurationS"/>) and the arrival. KSP-side reasons the Core
    /// gate does not know (stock would not save now, an unreadable orbit) are in <see cref="Problems"/>. Main thread.
    /// <para>Double pool step 5 (docs/double-pool-plan.md §5): the origin is the system the vessel's star's slot group shows,
    /// the route is classified against every group's system, and a destination that is not loaded goes into the group
    /// <see cref="SystemLoader.GroupForTrip"/> chooses (the there group in flight; never the traveller's while another
    /// exists). Only that group's vessels are parked.</para>
    /// </summary>
    internal sealed class TripCheck
    {
        public Vessel Vessel;
        public Vbid Origin;
        public Vbid Destination;
        public string DestinationName;
        /// <summary>The traveller's slot group (-1 at home).</summary>
        public int HereGroup = -1;
        public TripRoute Route;
        public TravelGateInput Input;
        public TravelGateResult Gate;
        public ExitStatus? Exit;
        /// <summary>Blocking reasons from KSP's side, beyond the gate's rows.</summary>
        public readonly List<string> Problems = new List<string>();
        /// <summary>The plan, or null while the destination's star is not known yet (see <see cref="PlanProblem"/>).</summary>
        public TripPlan Plan;
        public string PlanProblem;
        /// <summary>The planet the plan aims the arrival at (P4 step 6), or null for the star.</summary>
        public ArrivalTarget Target;
        /// <summary>True while a re-skin trip waits for its system to be generated on a worker.</summary>
        public bool Pending;
        public double DistanceLy = double.NaN;
        /// <summary>Vessels a re-skin trip would park (those of the system its group shows, never the traveller).</summary>
        public List<Vessel> ToPark = new List<Vessel>();

        /// <summary>The name of the system a re-skin trip takes out of KSP, or null (an Insert, or an empty group).</summary>
        public string ReplacedName;

        public bool CanStart => Route != null && !Route.IsRefused && Gate != null && Gate.CanTravel && Problems.Count == 0 && Plan != null && Plan.IsValid;

        /// <summary>Everything that stops the trip, as sentences, without repeats.</summary>
        public List<string> Reasons
        {
            get
            {
                var list = new List<string>();
                void Add(string s)
                {
                    if (!string.IsNullOrEmpty(s) && !list.Contains(s)) list.Add(s);
                }
                if (Route != null && Route.IsRefused) Add(Route.RefusalReason);
                if (Gate != null) foreach (string s in Gate.BlockingReasons) Add(s);
                foreach (string s in Problems) Add(s);
                // The planner's coast issues repeat a failed cruise row (P4 step 3): the row's own detail says why.
                bool cruiseRowFailed = false;
                if (Gate != null)
                    foreach (TravelCheck r in Gate.Checks)
                        if (r.Id == TravelCheckId.BeyondExitRadius && !r.Passed) cruiseRowFailed = true;
                if (Plan != null)
                    foreach (string s in Plan.Issues)
                        if (!(cruiseRowFailed && (s == TripPlanner.CoastUnknownIssue || s == TripPlanner.CoastNeverIssue))) Add(s);
                Add(PlanProblem);
                return list;
            }
        }

        // ------------------------------------------------------------------ evaluation

        /// <summary>
        /// Checks a trip of <paramref name="v"/> (the active vessel) to <paramref name="destination"/> leaving at
        /// <paramref name="departureUt"/>. <paramref name="destinationSpec"/> is the generated destination system
        /// (<see cref="SystemLoader.Prepare"/>), needed to plan a re-skin trip; Insert trips plan from the live bodies.
        /// </summary>
        internal static TripCheck Evaluate(Vessel v, Vbid destination, MaterializeSpec destinationSpec, TravelSettings settings, TravelMode mode,
            double departureUt, ArrivalTarget target = null)
        {
            var c = new TripCheck { Vessel = v, Destination = destination };
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc == null || !sc.IsInitialized)
            {
                c.Problems.Add("No galaxy in this save.");
                return c;
            }
            if (!HighLogic.LoadedSceneIsFlight || v == null || v != FlightGlobals.ActiveVessel)
            {
                c.Problems.Add("Only the active vessel can travel, in flight.");
                return c;
            }
            if (destination == null)
            {
                c.Problems.Add("Choose a destination first.");
                return c;
            }
            if (SplitLoad.Busy)
            {
                // A slot group is half-loaded and recorded empty until the split load ends (double pool step 7): no route yet.
                c.Problems.Add(SplitLoad.BusyMessage);
                return c;
            }
            var galaxy = new GalaxyParameters(densityPerMille: sc.DensityPerMille);
            Vbid home = HomeSystem.Id(sc.Seed);
            CelestialBody star = ActiveStar.ForVessel(v);
            bool inPool = PoolRegistry.IsPoolBody(star);
            // The origin is the system the star's own slot group shows (home for Kerbol).
            c.HereGroup = inPool ? PoolRegistry.GroupOf(star) : -1;
            c.Origin = inPool ? sc.SystemIn(c.HereGroup) : home;
            c.DestinationName = NameOf(sc, destination, destinationSpec);
            if (c.Origin == null)
                c.Problems.Add("The vessel orbits a star that is not loaded.");
            else
            {
                int replace = -1;
                string noGroup = null;
                if (!HomeSystem.IsHome(destination) && destination.Depth == 0 && !sc.IsLoaded(destination))
                    replace = SystemLoader.GroupForTrip(destination, out noGroup);
                c.Route = TripRoute.Classify(c.Origin, destination, LoadedSystems(sc), replace);
                if (c.Route.Kind == TripKind.Refused && c.Route.RefusalReason == TripRoute.NoGroupReason && noGroup != null)
                    c.Problems.Add(noGroup);
            }

            // --- the gate's input (plan step 1 note 1-2) ------------------------------------------------------------
            CelestialBody body = v.mainBody;
            var input = new TravelGateInput
            {
                Mode = mode,
                HasDestination = true,
                DestinationName = c.DestinationName,
                CurrentStarName = Clean(star != null ? star.displayName : null),
                Landed = v.Landed,
                Splashed = v.Splashed,
                InAtmosphere = body != null && body.atmosphere && v.altitude < body.atmosphereDepth,
                AltitudeM = v.altitude,
                // Owner 2026-12-04: trips start above the body's rotating-frame altitude (research 25 §4.6).
                RotatingFrameAltitudeM = body == null ? double.NaN : body.rotates ? body.inverseRotThresholdAltitude : 0,
                WarpRate = TimeWarp.fetch != null ? TimeWarp.CurrentRate : 1,
                ManeuverNodeCount = v.patchedConicSolver != null && v.patchedConicSolver.maneuverNodes != null ? v.patchedConicSolver.maneuverNodes.Count : 0,
                NearbyLoadedVesselCount = NearbyLoaded(v, settings.NearbyVesselRangeM),
                OrbitsCurrentStar = body != null && body == star,
                ReferenceBodyName = body != null && body != star ? Clean(body.displayName) : null,
            };
            // Flying plan FD13: the row "Warp drive off" when the vessel carries a drive the mod can read.
            Flight.WarpDriveState drive = Flight.WarpDrives.Describe(v);
            if (drive != null)
            {
                input.WarpDriveName = drive.Name;
                input.WarpDriveEngaged = drive.Engaged;
                input.WarpDriveCourseLocked = drive.CourseLocked;
            }
            if (c.Route != null && c.Route.IsRefused)
            {
                input.DestinationValid = false;
                input.DestinationProblem = c.Route.RefusalReason;
            }
            if (c.Route != null && c.Route.Reskins)
            {
                int group = c.Route.DestinationGroup;
                c.ToPark = VesselParking.GroupVessels(group, v); // the vessels of the group the trip re-skins, never the traveller
                c.ReplacedName = c.Route.ParkedSystem != null ? NameOf(sc, c.Route.ParkedSystem, null) : null;
                input.VesselsToParkCount = c.ToPark.Count;
                input.ParkedSystemName = c.ReplacedName;
                // A loaded vessel cannot be parked (the gate's neighbour row covers 2.5 km; physics range mods reach further).
                foreach (Vessel o in c.ToPark)
                    if (o.loaded) c.Problems.Add("'" + o.vesselName + "' is loaded near you and would have to be parked. Move away first.");
                if (SwapTransaction.Reskinner == null) c.Problems.Add("The body pool cannot be changed (no re-skinner).");
                if (PoolRegistry.SlotsOf(group).Count == 0) c.Problems.Add("This build has no slot group " + group + ".");
                // DP4, asked before anything is parked: the rule never picks a group that breaks it, so this only fires when the
                // live slots and the save disagree.
                else if (SkinApplier.WhyNotLoad(sc, group, destination) != null) c.Problems.Add("KSP's slots do not match this save; see the log.");
            }
            c.Exit = ExitOf(v, star, settings);
            if (c.Exit.HasValue) input.ApplyExitStatus(c.Exit.Value);
            else c.Problems.Add("The vessel's orbit cannot be read. Stop time warp and try again.");
            if (c.Origin != null && !destination.Equals(c.Origin))
            {
                try
                {
                    c.DistanceLy = PositionOf(sc, c.Origin, galaxy).DistanceLy(PositionOf(sc, destination, galaxy), galaxy);
                    input.DestinationDistanceLy = c.DistanceLy;
                }
                catch (Exception e)
                {
                    Log.Warn("Trip check: no galactic position for " + destination + ": " + e.Message);
                }
            }
            c.Input = input;
            c.Gate = TravelGate.Evaluate(input, settings);

            // --- KSP-side problems ---------------------------------------------------------------------------------
            if (v.state == Vessel.State.DEAD) c.Problems.Add("The vessel is destroyed.");
            if (!PoolRegistry.IsReady) c.Problems.Add("The body pool is not ready.");
            string save = ClearToSaveProblem();
            if (save != null) c.Problems.Add(save);

            // --- the plan ------------------------------------------------------------------------------------------
            if (c.Route == null || c.Route.IsRefused) return c;
            TripStar dest;
            try
            {
                dest = DestinationStar(sc, c.Route, destinationSpec, galaxy, out c.PlanProblem, out c.Pending);
            }
            catch (Exception e)
            {
                Log.Error("Trip check: the destination star could not be built: " + e);
                c.PlanProblem = "The destination could not be read.";
                return c;
            }
            if (dest == null) return c;
            if (destinationSpec != null && c.Route.Reskins)
                foreach (MaterializeIssue i in destinationSpec.Issues)
                    if (i.Severity == IssueSeverity.Invalid) c.Problems.Add(c.DestinationName + " cannot be loaded: " + i.Message);
            var planner = new TripPlanner(settings, galaxy);
            c.Target = target;
            c.Plan = planner.Plan(mode, c.Origin, PositionOf(sc, c.Origin, galaxy), dest, departureUt, null, c.Gate.ExitCoastS, target);
            return c;
        }

        /// <summary>
        /// The destination star for the planner (plan step 1 note 3): home from KSP's own bodies, a loaded system from the
        /// stored specs of the group showing it, another system from its generated specs (null with <paramref name="problem"/>
        /// until they exist).
        /// </summary>
        internal static TripStar DestinationStar(GalaxyScenario sc, TripRoute route, MaterializeSpec spec, GalaxyParameters galaxy, out string problem,
            out bool pending)
        {
            problem = null;
            pending = false;
            if (route.DestinationIsHome) return HomeTripStar(sc, galaxy);
            if (!route.Reskins)
            {
                int group = sc.GroupShowing(route.Destination);
                MaterializedSystem shown = sc.MaterializedIn(group);
                if (shown == null || shown.Bodies.Count == 0)
                {
                    problem = "The destination is not loaded.";
                    return null;
                }
                return LoadedTripStar(sc, group, galaxy);
            }
            if (spec == null || spec.Source?.Star?.Id == null || !route.Destination.Equals(spec.Source.Star.Id))
            {
                pending = true;
                problem = "Generating the destination system. Try again in a moment.";
                return null;
            }
            if (spec.Bodies.Count == 0 || spec.Bodies[0].Role != KspBodyRole.Star)
            {
                problem = "The destination system has no star to arrive at.";
                return null;
            }
            return TripStar.FromSpecs(spec.Bodies[0], PositionOf(sc, route.Destination, galaxy), spec.Bodies, PoolLayout.ProxySphereOfInfluenceFor(route.Destination));
        }

        /// <summary>
        /// The system slot group <paramref name="group"/> shows, as a destination, from its stored specs (what the group's slots
        /// show). Throws when the group shows nothing.
        /// </summary>
        internal static TripStar LoadedTripStar(GalaxyScenario sc, int group, GalaxyParameters galaxy)
        {
            MaterializedSystem shown = sc.MaterializedIn(group);
            if (shown == null || shown.Bodies.Count == 0) throw new InvalidOperationException("Slot group " + group + " shows no system.");
            var specs = new List<KspBodySpec>();
            foreach (SlotAssignment s in shown.Bodies) specs.Add(s.Spec);
            return TripStar.FromSpecs(specs[0], PositionOf(sc, shown.SystemId, galaxy), specs, PoolLayout.ProxySphereOfInfluenceFor(shown.SystemId));
        }

        /// <summary>The systems KSP shows, one per slot group this build injected and the save knows (null = empty).</summary>
        internal static Vbid[] LoadedSystems(GalaxyScenario sc)
        {
            int n = Math.Min(sc.GroupCount, PoolRegistry.GroupCount);
            var systems = new Vbid[Math.Max(0, n)];
            for (int g = 0; g < systems.Length; g++) systems[g] = sc.SystemIn(g);
            return systems;
        }

        /// <summary>Home as a destination: Kerbol with an infinite SOI and every stock body from KSP's own orbits, parents first.</summary>
        internal static TripStar HomeTripStar(GalaxyScenario sc, GalaxyParameters galaxy)
        {
            CelestialBody sun = ActiveStar.Kerbol;
            var bodies = new List<ArrivalBody>();
            var index = new Dictionary<CelestialBody, int>();
            var queue = new Queue<CelestialBody>();
            foreach (CelestialBody c in sun.orbitingBodies) queue.Enqueue(c);
            double inner = double.PositiveInfinity, outer = 0;
            while (queue.Count > 0)
            {
                CelestialBody b = queue.Dequeue();
                if (b == null || b.orbit == null || PoolRegistry.IsPoolBody(b)) continue;
                int parent = -1;
                if (b.referenceBody != sun && !index.TryGetValue(b.referenceBody, out parent)) continue;
                Orbit o = b.orbit;
                var values = new KspOrbitValues(o.semiMajorAxis, o.eccentricity, o.inclination, o.argumentOfPeriapsis, o.LAN, o.meanAnomalyAtEpoch, o.epoch);
                index[b] = bodies.Count;
                bodies.Add(ArrivalBody.FromKsp(Clean(b.displayName), parent, values, b.referenceBody.gravParameter, b.sphereOfInfluence, null,
                    b.gravParameter, b.Radius));
                if (parent == -1)
                {
                    inner = Math.Min(inner, o.PeR);
                    outer = Math.Max(outer, o.ApR);
                }
                foreach (CelestialBody c in b.orbitingBodies) queue.Enqueue(c);
            }
            if (double.IsPositiveInfinity(inner)) inner = 0;
            return new TripStar(HomeSystem.Id(sc.Seed), HomeSystem.Position(galaxy), sun.gravParameter, sun.Radius, double.PositiveInfinity, inner, outer,
                Clean(sun.displayName), bodies);
        }

        internal static GalaxyPosition PositionOf(GalaxyScenario sc, Vbid star, GalaxyParameters galaxy) =>
            Core.Systems.GalaxyObjects.PositionOf(new SectorGenerator(sc.Seed, galaxy), star); // home, the galactic centre, generated stars (DS9)

        /// <summary>
        /// The vessel's state about its star (position and velocity summed up the parent chain; ExitDetector uses only lengths
        /// and dot products, so no frame mapping), or null when it is not finite: a broken orbit (NaN state) made
        /// ExitDetector throw in the first step 0 runs (P0.3), so callers are guarded here.
        /// </summary>
        internal static ExitStatus? ExitOf(Vessel v, CelestialBody star, TravelSettings settings = null)
        {
            try
            {
                if (v == null || v.orbit == null || star == null) return null;
                double ut = Planetarium.GetUniversalTime();
                Vector3d r = v.orbit.getRelativePositionAtUT(ut), vel = v.orbit.getOrbitalVelocityAtUT(ut);
                CelestialBody b = v.mainBody;
                for (int i = 0; b != null && b != star && b.orbit != null && i < 16; i++)
                {
                    r += b.orbit.getRelativePositionAtUT(ut);
                    vel += b.orbit.getOrbitalVelocityAtUT(ut);
                    b = b.referenceBody;
                }
                if (b != star) return null;
                if (!Finite(r) || !Finite(vel) || !(r.magnitude > 0)) return null;
                return ExitDetector.Evaluate(new Double3(r.x, r.y, r.z), new Double3(vel.x, vel.y, vel.z), star.gravParameter, ut, settings ?? TravelSettings.Default);
            }
            catch (Exception e)
            {
                Log.Warn("Trip check: the exit status could not be computed: " + e.Message);
                return null;
            }
        }

        private static bool Finite(Vector3d a) => !double.IsNaN(a.x + a.y + a.z) && !double.IsInfinity(a.x + a.y + a.z);

        /// <summary>Other loaded vessels within <paramref name="rangeM"/> of <paramref name="v"/> (the gate's neighbour row).</summary>
        internal static int NearbyLoaded(Vessel v, double rangeM)
        {
            int n = 0;
            if (FlightGlobals.VesselsLoaded == null) return 0;
            Vector3d at = v.GetWorldPos3D();
            foreach (Vessel o in FlightGlobals.VesselsLoaded)
                if (o != null && o != v && (o.GetWorldPos3D() - at).magnitude <= rangeM) n++;
            return n;
        }

        /// <summary>
        /// Why stock would not save now (<c>FlightGlobals.ClearToSave</c>), as a sentence, or null. Both the backup and the
        /// commit are saves, and a reload trip is stock's vessel switch, which stock refuses in these states.
        /// </summary>
        internal static string ClearToSaveProblem()
        {
            if (FlightGlobals.ActiveVessel == null) return null;
            switch (FlightGlobals.ClearToSave(false))
            {
                case ClearToSaveStatus.CLEAR: return null;
                case ClearToSaveStatus.NOT_IN_ATMOSPHERE: return "Climb above the atmosphere first.";
                case ClearToSaveStatus.NOT_UNDER_ACCELERATION: return "Stop accelerating first.";
                case ClearToSaveStatus.NOT_WHILE_THROTTLED_UP: return "Set the throttle to zero first.";
                case ClearToSaveStatus.NOT_WHILE_MOVING_OVER_SURFACE: return "The vessel is moving over the ground.";
                case ClearToSaveStatus.NOT_WHILE_ABOUT_TO_CRASH: return "The vessel is about to crash.";
                case ClearToSaveStatus.NOT_WHILE_ON_A_LADDER: return "Get off the ladder first.";
                case ClearToSaveStatus.ORBIT_EVENT_IMMINENT: return "The vessel is about to change sphere of influence. Wait until it has.";
                default: return "The game cannot be saved now.";
            }
        }

        internal static string NameOf(GalaxyScenario sc, Vbid star, MaterializeSpec spec)
        {
            if (star == null) return null;
            if (HomeSystem.IsHome(star)) return ActiveStar.Kerbol != null ? Clean(ActiveStar.Kerbol.displayName) : "Kerbol";
            MaterializedSystem shown = sc?.MaterializedIn(sc.GroupShowing(star));
            if (shown != null && shown.Bodies.Count > 0) return Clean(shown.Bodies[0].Spec.DisplayName);
            if (spec?.Source != null && star.Equals(spec.Source.Star?.Id)) return Clean(spec.Source.DisplayName);
            return star.ToString();
        }

        internal static string Clean(string name) =>
            name != null && name.EndsWith("^N", StringComparison.Ordinal) ? name.Substring(0, name.Length - 2) : name;
    }
}
