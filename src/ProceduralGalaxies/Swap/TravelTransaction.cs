using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;
using ProceduralGalaxies.Core.Travel;
using ProceduralGalaxies.Persistence;
using ProceduralGalaxies.PhysicsFixes;
using ProceduralGalaxies.Stars;
using UnityEngine;

namespace ProceduralGalaxies.Swap
{
    /// <summary>The steps of a trip, in order. The names of Backup to Commit are the failure-injection points.</summary>
    public enum TravelStep
    {
        Idle,
        Backup,
        Pack,
        Hop,
        Park,
        Apply,
        Terrain,
        Restore,
        Skip,
        Insert,
        Commit,
        /// <summary>Re-skin trips: the commit is written and flight is reloading on the traveller.</summary>
        Reloading,
        /// <summary>A step failed: flight is reloading the pre-trip backup.</summary>
        Recovering,
        Done,
        Failed,
    }

    /// <summary>
    /// One trip in flight, jump only for now (docs/p4-plan.md step 2; research 25 §3.1 A1, §3.3 C, §3.5). The active vessel
    /// (the traveller) goes from its system to the destination star:
    /// <list type="bullet">
    /// <item><b>Insert trips</b> (home → the loaded system L, L → home), in scene: warp 1×, backup save, pack every loaded
    /// vessel, clear the target, skip the clock to the arrival, <c>SetShipOrbit</c> onto the arrival hyperbola,
    /// <c>FrameSafety.AfterSwap</c>, <c>updateFromParameters</c>, block revert, commit save. No loading screen.</item>
    /// <item><b>Re-skin trips</b> (home → another system G, L → G): as above up to the pack, then hop out of L onto a Kerbol
    /// holding orbit if the traveller is in L, park L's vessels (<c>BackupVessel</c> first), re-skin the pool to G,
    /// <c>ResetAndWait</c> on every shown sphere, restore G's parked vessels, reset CommNet, then a soft reload:
    /// <c>Game.Updated()</c>, the traveller's proto edited onto the arrival hyperbola with the clock at the arrival, commit
    /// save, <c>FlightDriver.StartAndFocusVessel</c>. On the flight's GUI ready: <c>FrameSafety.AfterSwap</c>, the SOI
    /// event from == to, revert block, "Arrived".</item>
    /// </list>
    /// Everything up to the commit runs in one frame inside <see cref="TryStart"/>. Nothing is written between the backup
    /// (<c>pg-before-trip</c>) and the commit (<c>persistent</c>), and there is no mid-trip record to resume from: any
    /// failure in between reloads the backup (research 25 §3.5), including the apply's own rollback (every slot hidden).
    /// The Core <see cref="Traveller"/> record (format 2, phase Arrived) is written into the scenario at the commit as the
    /// trip's log. The skip (<see cref="TripPlan.DurationS"/>) comes from <see cref="TripPlanner"/>, so a cruise can reuse
    /// this path (step 3). The Tracking Station swap (<see cref="SwapTransaction"/>) stays as the M1 debug swap and the
    /// fallback.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class TravelTransaction : MonoBehaviour
    {
        /// <summary>The pre-trip copy of the game: the player's undo and the failure path (D7).</summary>
        public const string BackupSave = "pg-before-trip";

        private const string CommitSave = "persistent";

        /// <summary>
        /// Radius of the Kerbol holding orbit for the hop out of the loaded system (research 25 §3.1 A2): beyond Eeloo's
        /// apoapsis (1.1e11 m) and far inside Kerbol's part of space (the ProxyStar's SOI starts 6e12 m from Kerbol).
        /// </summary>
        internal const double HopRadiusM = 5e11;

        public static TravelTransaction Instance { get; private set; }

        public TravelStep Step { get; private set; } = TravelStep.Idle;
        public bool Busy => Step != TravelStep.Idle && Step != TravelStep.Done && Step != TravelStep.Failed;

        /// <summary>What the last trip did (for the log and the dev routes); null before the first trip of the session.</summary>
        internal TripLog Last { get; private set; }

        /// <summary>
        /// Dev routes only (<c>POST /travel/fail</c>): the step at which the next trip throws once (a <see cref="TravelStep"/>
        /// name from Backup to Commit, any case). Consumed by the next trip.
        /// </summary>
        internal string FailAt { get; set; }

        private TravelSettings settings = TravelSettings.Default;
        private Vbid preparedStar;
        private Task<MaterializeSpec> prepared;

        // The trip in progress.
        private string failAt;
        private GalaxyScenario sc;
        private Vessel traveller;
        private Guid pid;
        private uint persistentId;
        private TripRoute route;
        private TripPlan plan;
        private MaterializeSpec spec;
        private bool committed;
        private Game reloadGame;
        private int reloadIndex = -1;
        private readonly Stopwatch total = new Stopwatch();
        private readonly Stopwatch stepWatch = new Stopwatch();

        private EventData<GameScenes>.OnEvent guiReadyHandler;
        private EventData<GameScenes>.OnEvent sceneRequestHandler;

        /// <summary>Dev switch (POST /leak-fixes): <see cref="ReleaseSceneObjects"/> on or off, to compare in one session.</summary>
        internal static bool ReleaseAfterTrip = true;

        /// <summary>Re-skin trips reload flight (they set <see cref="reloadGame"/> before the commit).</summary>
        private bool Reloads => route != null && route.Reskins;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            guiReadyHandler = OnGuiReady;
            sceneRequestHandler = OnSceneRequested;
            GameEvents.onLevelWasLoadedGUIReady.Add(guiReadyHandler);
            GameEvents.onGameSceneLoadRequested.Add(sceneRequestHandler);
        }

        private void OnDestroy()
        {
            if (Instance != this) return;
            GameEvents.onLevelWasLoadedGUIReady.Remove(guiReadyHandler);
            GameEvents.onGameSceneLoadRequested.Remove(sceneRequestHandler);
            Instance = null;
        }

        // ------------------------------------------------------------------ preparing the destination

        /// <summary>
        /// The destination system generated on a worker (<see cref="SystemLoader.Prepare"/>), needed by re-skin trips.
        /// Starts the work on the first call for a star; <paramref name="pending"/> while it runs. Null with no pending flag
        /// for home and the loaded system (nothing to generate) or after a failure (<paramref name="error"/>).
        /// </summary>
        internal MaterializeSpec Prepared(Vbid star, out bool pending, out string error)
        {
            pending = false;
            error = null;
            GalaxyScenario scenario = GalaxyScenario.Instance;
            // Double pool step 5: "loaded" means either group (IsLoaded); TripCheck refuses a destination in group 1 until then.
            if (star == null || scenario == null || HomeSystem.IsHome(star) || star.Equals(scenario.CurrentSystem)) return null;
            if (prepared == null || !star.Equals(preparedStar))
            {
                preparedStar = star;
                prepared = SystemLoader.Prepare(star);
                Log.Info("Travel: generating " + star + " on a worker");
            }
            if (!prepared.IsCompleted)
            {
                pending = true;
                return null;
            }
            if (prepared.IsFaulted || prepared.IsCanceled || prepared.Result == null)
            {
                Exception e = prepared.Exception;
                error = "Generating the destination failed: " + (e != null ? e.GetBaseException().Message : "no result");
                prepared = null;
                return null;
            }
            return prepared.Result;
        }

        /// <summary>The gate and plan for a trip of the active vessel to <paramref name="destination"/> now.</summary>
        internal TripCheck Check(Vbid destination)
        {
            MaterializeSpec s = Prepared(destination, out bool pending, out string error);
            TripCheck c = TripCheck.Evaluate(FlightGlobals.ActiveVessel, destination, s, settings, TravelMode.Jump, Planetarium.GetUniversalTime());
            if (error != null) c.Problems.Add(error);
            if (pending) c.Pending = true;
            return c;
        }

        // ------------------------------------------------------------------ start

        /// <summary>Why no trip can start now, before looking at the destination, or null.</summary>
        internal string WhyNotNow()
        {
            if (!HighLogic.LoadedSceneIsFlight) return "Trips start in flight.";
            if (Busy) return "A trip is already in progress (" + Step + ").";
            if (SwapTransaction.Instance != null && SwapTransaction.Instance.Busy) return "A system swap is running.";
            GalaxyScenario scenario = GalaxyScenario.Instance;
            if (scenario == null || !scenario.IsInitialized) return "No galaxy in this save.";
            if (!scenario.PoolCompatible) return "This save was made with another body pool layout.";
            if (FlightGlobals.ActiveVessel == null) return "No active vessel.";
            return null;
        }

        /// <summary>
        /// Starts a jump of the active vessel to <paramref name="destination"/> (a star; home is <c>HomeSystem.Id(seed)</c>).
        /// False with the reasons when the gate refuses, or with <paramref name="pending"/> while a re-skin trip's system is
        /// still being generated (call again). True once the trip ran: an Insert trip has arrived when this returns, a re-skin
        /// trip is reloading flight, and a trip that failed after its backup is reloading the backup (see <see cref="Last"/>).
        /// </summary>
        public bool TryStart(Vbid destination, out string reason, out bool pending)
        {
            pending = false;
            reason = WhyNotNow();
            if (reason != null) return false;
            TripCheck check = Check(destination);
            if (!check.CanStart)
            {
                pending = check.Pending;
                reason = string.Join(" ", check.Reasons.ToArray());
                if (reason.Length == 0) reason = "The trip cannot start.";
                Log.Warn("Trip to " + destination + " not started: " + reason);
                return false;
            }
            Run(check);
            return true;
        }

        // ------------------------------------------------------------------ the trip (one frame)

        private void Run(TripCheck check)
        {
            sc = GalaxyScenario.Instance;
            traveller = check.Vessel;
            Diagnostics.LeakWatch.TrackOnce(traveller, "trip.traveller");
            pid = traveller.id;
            persistentId = traveller.persistentId;
            route = check.Route;
            plan = check.Plan;
            spec = route.Reskins ? Prepared(route.Destination, out _, out _) : null;
            prepared = null; // generate again next time: surface pins can change with parking
            committed = false;
            reloadGame = null;
            reloadIndex = -1;
            failAt = string.IsNullOrEmpty(FailAt) ? null : FailAt.Trim().ToLowerInvariant();
            FailAt = null;
            total.Reset();
            total.Start();
            Last = new TripLog
            {
                Destination = route.Destination,
                DestinationName = check.DestinationName,
                Origin = route.Origin,
                Kind = route.Kind,
                Route = route.ToString(),
                Mode = route.Reskins ? "reload" : "scene",
                VesselName = traveller.vesselName,
                Pid = pid,
                PersistentId = persistentId,
                OriginBody = traveller.mainBody != null ? traveller.mainBody.bodyName : null,
                DepartureUt = plan.DepartureUt,
                PlannedArrivalUt = plan.ArrivalUt,
                DurationS = plan.DurationS,
                FailAt = failAt,
                ExpectedToPark = check.ToPark.Count,
                State = "running",
            };
            Log.Info("Trip " + route + " for '" + traveller.vesselName + "' (pid " + pid.ToString("N") + ", persistentId " + persistentId + ") from " +
                     Last.OriginBody + ": jump of " + TravelFormat.Duration(plan.DurationS) + ", " + Last.Mode +
                     (failAt != null ? ", failure injected at " + failAt : ""));
            try
            {
                Do(TravelStep.Backup, Backup);
                Do(TravelStep.Pack, Pack);
                if (route.Reskins)
                {
                    // Double pool step 5: re-skin trips replace the there group and lose the hop. Until then they re-skin
                    // group 0 (SkinApplier.LoadGroup), and TripCheck refuses trips from or to group 1.
                    if (VesselParking.InPoolSystem(traveller)) Do(TravelStep.Hop, Hop);
                    Do(TravelStep.Park, Park);
                    Do(TravelStep.Apply, Apply);
                    Do(TravelStep.Terrain, () => Last.PqsReset = InFlightReskin.ResetTerrain(SkinApplier.LoadGroup));
                    Do(TravelStep.Restore, Restore);
                    Do(TravelStep.Insert, InsertByReload);
                }
                else
                {
                    Do(TravelStep.Skip, Skip);
                    Do(TravelStep.Insert, InsertInScene);
                }
                Do(TravelStep.Commit, Commit);
            }
            catch (Exception e)
            {
                Failed(e);
                return;
            }
            if (!route.Reskins)
            {
                Arrived(FlightGlobals.ActiveVessel);
                return;
            }
            try
            {
                Reload();
            }
            catch (Exception e)
            {
                Failed(e);
            }
        }

        private void Do(TravelStep step, Action action)
        {
            Step = step;
            stepWatch.Reset();
            stepWatch.Start();
            if (step == TravelStep.Commit) Inject(step); // before the commit is written
            action();
            if (step != TravelStep.Commit && step != TravelStep.Apply) Inject(step);
            Last.StepMs[step.ToString()] = stepWatch.Elapsed.TotalMilliseconds;
            Log.Info("Trip step " + step + " done in " + stepWatch.Elapsed.TotalMilliseconds.ToString("0.0", CultureInfo.InvariantCulture) + " ms");
        }

        private void Inject(TravelStep step)
        {
            if (failAt != null && failAt == step.ToString().ToLowerInvariant()) throw new InjectedFailure(step);
        }

        private bool InjectAt(TravelStep step) => failAt != null && failAt == step.ToString().ToLowerInvariant();

        /// <summary>A failure thrown on purpose by the dev routes' failure injection.</summary>
        internal sealed class InjectedFailure : Exception
        {
            public InjectedFailure(TravelStep step) : base("Injected failure at " + step) { }
        }

        private void Backup()
        {
            // Verified in M1: SetRate(0, instant) drops out of rails warp before a save. The gate already requires 1×.
            TimeWarp.SetRate(0, true);
            // D7 / research 25 §3.5. SaveGame(string, ...) runs CurrentGame.Updated(), so the flight state now holds fresh protos.
            string file = GamePersistence.SaveGame(BackupSave, HighLogic.SaveFolder, SaveMode.OVERWRITE);
            int index = HighLogic.CurrentGame.flightState.protoVessels.FindIndex(p => p.vesselID == pid);
            if (string.IsNullOrEmpty(file) || index < 0)
                throw new InvalidOperationException("The pre-trip save could not be written (file '" + file + "', vessel index " + index + ").");
            Last.BackupFile = file;
            Last.BackupIndex = index;
        }

        private void Pack()
        {
            Last.Packed = InFlightReskin.Pack(traveller);
            Last.TargetsCleared = InFlightReskin.ClearPoolTargets(traveller, true, SkinApplier.LoadGroup);
        }

        /// <summary>research 25 §3.1 A2 step 1: out of L onto a Kerbol holding orbit, so the pool can be re-skinned (CheckQuiet).</summary>
        private void Hop()
        {
            CelestialBody kerbol = ActiveStar.Kerbol;
            FlightGlobals.fetch.SetShipOrbit(kerbol.flightGlobalsIndex, 0, HopRadiusM, 0, 0, 0, 0, 0);
            // PostOrbitSet holds the unpack for 10 ticks only; ours must be the one that counts (research 25 §2.2, §4.3).
            FrameSafety.HoldVesselUnpack();
            Last.HopBody = traveller.mainBody != null ? traveller.mainBody.bodyName : null;
            if (VesselParking.InPoolSystem(traveller))
                throw new InvalidOperationException("The hop left the vessel in the loaded system (" + Last.HopBody + ").");
        }

        private void Park()
        {
            if (VesselParking.InPoolSystem(traveller)) throw new InvalidOperationException("The traveller is still in the loaded system.");
            Last.Parked = InFlightReskin.Park(sc, traveller, SkinApplier.LoadGroup, out int expected);
            Last.ExpectedToPark = expected;
        }

        private void Apply()
        {
            if (spec == null) throw new InvalidOperationException("The destination system was not generated.");
            Last.ParkedInDestinationBefore = sc.Parked.Get(route.Destination).Count;
            InFlightReskin.Apply(sc, SkinApplier.LoadGroup, route.Destination, spec, "travel");
            if (InjectAt(TravelStep.Apply))
            {
                // What Apply leaves behind when a slot fails: the group's slots hidden, nothing loaded in it (SkinApplier.ApplyAll's
                // rollback). The trip must then reload its backup (research 25 §3.5), which this injection checks.
                SkinApplier.ParkGroup(sc, SkinApplier.LoadGroup, "travel rollback (injected failure)");
                throw new InjectedFailure(TravelStep.Apply);
            }
        }

        private void Restore()
        {
            Last.Restored = InFlightReskin.Restore(sc, route.Destination, out int expected);
            Last.ExpectedToRestore = expected;
            if (Last.Restored != expected) Log.Error("Trip: restored " + Last.Restored + " of " + expected + " vessels parked in " + route.Destination + "; the rest stay parked");
            Last.CommNetReset = InFlightReskin.ResetCommNet();
        }

        /// <summary>research 25 §3.2: the clock to the arrival, every loaded vessel packed (P0.12: exact when packed).</summary>
        private void Skip()
        {
            double from = Planetarium.GetUniversalTime();
            // M1-VERIFY: with every loaded vessel packed, the in-flight skip is one large rails step (research 25 §3.2;
            // P0.12 measured it without a teleport in the same frame).
            Planetarium.SetUniversalTime(plan.ArrivalUt);
            // M1-VERIFY: the bodies are placed at the new time now, as FlightDriver does after its own SetUniversalTime at
            // flight start, instead of on the next tick, so the teleport below places the vessel against the bodies' new
            // positions (Assembly-CSharp:Planetarium.cs UpdateCBs is FixedUpdate's body update).
            Planetarium.fetch.UpdateCBs();
            Last.SkippedFrom = from;
            Last.SkippedTo = Planetarium.GetUniversalTime();
        }

        /// <summary>research 25 §3.1 A1 steps 3-4 (P0.11): <c>SetShipOrbit</c>, then AfterSwap and the driver update.</summary>
        private void InsertInScene()
        {
            ArrivalOrbit arrival = ArrivalOrbit.FromPlan(plan.Arrival, route);
            int refIndex = RefIndexFor(arrival);
            CelestialBody star = FlightGlobals.Bodies[refIndex];
            double now = Planetarium.GetUniversalTime();
            // SetShipOrbit takes "now" as the epoch (Assembly-CSharp:FlightGlobals.cs SetShipOrbit); the skip put the clock on
            // the plan's arrival, so this is normally a no-op.
            KspOrbitValues val = ReEpoch(arrival.Values, star.gravParameter, now);
            Record(arrival, val, refIndex);
            // Verified in step 0 (P0.1, P0.11): a negative SMA passes SetShipOrbit's Math.Min(0.99 SOI, sma) clamp and the
            // hyperbola is set exactly (orbit to 1e-13).
            FlightGlobals.fetch.SetShipOrbit(refIndex, val.Eccentricity, val.SemiMajorAxisM, val.InclinationDeg, val.AscendingNodeDeg,
                val.MeanAnomalyAtEpochRad, val.ArgPeriapsisDeg, 0);
            OrbitDriver.UpdateMode mode = traveller.orbitDriver.updateMode;
            if (traveller.packed && mode != OrbitDriver.UpdateMode.UPDATE)
            {
                // Step 0 (P0.3): a vessel packed while on the ground keeps an IDLE driver, which rebuilds a radial orbit every
                // tick. The gate refuses landed travellers; this is the guard behind it.
                traveller.orbitDriver.SetOrbitMode(OrbitDriver.UpdateMode.UPDATE);
                Log.Warn("Trip: the traveller's OrbitDriver was " + mode + " after SetShipOrbit; set to UPDATE");
            }
            // After SetShipOrbit, so its unpack hold (120 ticks) replaces PostOrbitSet's 10 (research 25 §2.2).
            FrameSafety.AfterSwap();
            // P0.11: puts the packed vessel back on the floating origin in the same frame (3e-7 m); without it the transform
            // stays 89-272 km off until the next tick. The order (AfterSwap, then this) is the one P0.11 measured.
            traveller.orbitDriver.updateFromParameters();
            Last.ArrivalAtInsert = OrbitOf(traveller);
        }

        /// <summary>
        /// research 25 §3.3 C step 3: the plan again from the destination now on the pool, <c>Game.Updated()</c>, and the
        /// traveller's own ProtoVessel edited (a proto rebuilt from a node while the live vessel exists gets a new
        /// persistentId, step 0): ORBIT, REF, situation, landed flags, <c>rot</c> for the new body, no target, no flight plan,
        /// and the clock at the arrival. The PG_BODY stamp is written from the new REF when the commit saves it.
        /// </summary>
        private void InsertByReload()
        {
            var galaxy = new GalaxyParameters(densityPerMille: sc.DensityPerMille);
            // Plan step 1 note 5: re-plan from the live star (the applied specs), same departure and skip.
            TripStar dest = TripCheck.LoadedTripStar(sc, galaxy);
            TripPlan again = new TripPlanner(settings, galaxy).Plan(plan.Mode, route.Origin, TripCheck.PositionOf(sc, route.Origin, galaxy), dest,
                plan.DepartureUt, null, plan.ExitCoastS);
            if (!again.IsValid) throw new InvalidOperationException("The arrival could not be planned again: " + string.Join(" ", ToArray(again.Issues)));
            plan = again;
            ArrivalOrbit arrival = ArrivalOrbit.FromPlan(plan.Arrival, route);
            int refIndex = RefIndexFor(arrival);
            CelestialBody star = FlightGlobals.Bodies[refIndex];
            KspOrbitValues val = arrival.Values;
            Record(arrival, val, refIndex);

            Quaternion world = traveller.transform.rotation;
            // Game.Updated() captures every scenario: the record and the revert block must be set before it.
            sc.RevertBlocked = true;
            // M1-VERIFY (P0.13 passed): Game.Updated() in flight rebuilds the flight state from the live vessels (BackupVessel; a
            // loaded vessel gets a new ProtoVessel) and captures every scenario (Assembly-CSharp:Game.cs:1450-1515).
            Game game = HighLogic.CurrentGame.Updated();
            int index = game.flightState.protoVessels.FindIndex(p => p.vesselID == pid);
            if (index < 0) throw new InvalidOperationException("The traveller is not in the updated flight state.");
            ProtoVessel pv = game.flightState.protoVessels[index];
            if (pv.persistentId != persistentId) Log.Warn("Trip: the traveller's proto has persistentId " + pv.persistentId + " (vessel " + persistentId + ")");

            OrbitSnapshot o = pv.orbitSnapShot;
            o.semiMajorAxis = val.SemiMajorAxisM;
            o.eccentricity = val.Eccentricity;
            o.inclination = val.InclinationDeg;
            o.argOfPeriapsis = val.ArgPeriapsisDeg;
            o.LAN = val.AscendingNodeDeg;
            o.meanAnomalyAtEpoch = val.MeanAnomalyAtEpochRad;
            o.epoch = val.EpochS;
            o.ReferenceBodyIndex = refIndex;
            pv.situation = (Vessel.Situations)Enum.Parse(typeof(Vessel.Situations), arrival.SituationName);
            pv.landed = false;
            pv.splashed = false;
            pv.landedAt = "";
            // rot is relative to the main body's transform (Assembly-CSharp:ProtoVessel.cs:2672-2673, KSPCF #166): keep the
            // world attitude across the change of body, at the time the vessel will load (P0.13: within 1°).
            pv.rotation = Quaternion.Inverse(BodyRotationAt(star, val.EpochS)) * world;
            pv.targetInfo = new ProtoTargetInfo();
            pv.flightPlan = new ConfigNode("FLIGHTPLAN");
            // M1-VERIFY (P0.13: clock within 0.04 s): flight start sets the clock from the cached game's
            // flightState.universalTime (Assembly-CSharp:FlightDriver.cs:340).
            game.flightState.universalTime = val.EpochS;
            reloadGame = game;
            Diagnostics.LeakWatch.TrackOnce(game, "trip.reloadGame");
            reloadIndex = index;
            Last.ReloadIndex = index;
        }

        /// <summary>The arrival values, REF, stamp and the trip's record (the Core Traveller, written at the commit).</summary>
        private void Record(ArrivalOrbit arrival, KspOrbitValues values, int refIndex)
        {
            Last.Values = values;
            Last.RefIndex = refIndex;
            Last.PlannedArrivalUt = plan.ArrivalUt;
            Last.Warnings = new List<string>(plan.Warnings);
            Last.ExpectedStamp = arrival.Reference == ArrivalReference.HomeStar
                ? VbidStamping.StockPrefix + FlightGlobals.Bodies[refIndex].bodyName
                : arrival.ReferenceBody.ToString();
            // ArrivalOrbit's rule: for the ProxyStar the stamp must name the destination, i.e. the pool shows it.
            string stamp = VbidStamping.Stamp(new ConfigNode("ORBIT"), refIndex, "'" + traveller.vesselName + "' (arrival check)");
            if (stamp != Last.ExpectedStamp)
                throw new InvalidOperationException("The arrival star is stamped " + (stamp ?? "<none>") + ", not " + Last.ExpectedStamp + ".");
            Traveller t = Traveller.Start(pid.ToString("N"), traveller.vesselName, plan, route)
                .MoveTo(TravelPhase.Jumping).MoveTo(TravelPhase.Arriving).MoveTo(TravelPhase.Arrived);
            Last.Record = t;
            sc.LastTrip = t;
        }

        /// <summary>REF for the arrival: Kerbol for a trip home, the ProxyStar slot (which must show the destination) otherwise.</summary>
        private int RefIndexFor(ArrivalOrbit arrival)
        {
            if (arrival.Reference == ArrivalReference.HomeStar) return ActiveStar.Kerbol.flightGlobalsIndex;
            // Double pool step 5: the proxy of the group showing the destination.
            CelestialBody proxy = InFlightReskin.ProxyStar(SkinApplier.LoadGroup);
            if (proxy == null) throw new InvalidOperationException("The ProxyStar slot is hidden: there is no star to arrive at.");
            Vbid shows = InFlightReskin.ProxyStarShows(SkinApplier.LoadGroup);
            if (!route.Destination.Equals(shows))
                throw new InvalidOperationException("The pool shows " + shows + ", not the destination " + route.Destination + ".");
            return proxy.flightGlobalsIndex;
        }

        private void Commit()
        {
            // D8: revert is blocked after a trip (SwapTransaction re-asserts the flags on the next flight start).
            sc.RevertBlocked = true;
            string file = reloadGame != null
                ? GamePersistence.SaveGame(reloadGame, CommitSave, HighLogic.SaveFolder, SaveMode.OVERWRITE)
                : GamePersistence.SaveGame(CommitSave, HighLogic.SaveFolder, SaveMode.OVERWRITE);
            // SaveGame returns "" when the game's parameters forbid saving to persistent.
            if (string.IsNullOrEmpty(file)) throw new InvalidOperationException("The trip could not be saved (persistent).");
            committed = true;
            Last.CommitFile = file;
            if (reloadGame == null)
            {
                FlightDriver.CanRevertToPostInit = false;
                FlightDriver.CanRevertToPrelaunch = false;
            }
        }

        private void Reload()
        {
            Step = TravelStep.Reloading;
            Last.State = "reloading";
            Last.ReloadClock = Stopwatch.StartNew();
            Log.Info("Trip: committed '" + Last.CommitFile + "'; reloading flight on vessel index " + reloadIndex + " at UT " +
                     reloadGame.flightState.universalTime.ToString("R", CultureInfo.InvariantCulture));
            FlightDriver.StartAndFocusVessel(reloadGame, reloadIndex);
            // FlightDriver keeps the Game (FlightStateCache) for the flight start; this object does not need it any more.
            ReleaseSceneObjects();
        }

        /// <summary>
        /// Drops the trip's KSP objects: the departing scene's traveller Vessel, the reload Game, the scenario module and the
        /// destination spec. This object outlives scenes and kept them until the next trip: the old Vessel holds its parts
        /// and its CommNet node, whose network still lists every vessel of the departing scene (StockFixes.CommNetVesselLeak),
        /// and the Game holds the whole save (<c>Game.config</c>) and the flight state with every vessel the trip restored.
        /// Called once flight is reloading (the scene is about to go) and when a trip ends. Core state (route, plan, pid,
        /// <see cref="Last"/>) stays for the dev routes.
        /// </summary>
        private void ReleaseSceneObjects()
        {
            if (ReleaseAfterTrip) DropTripObjects();
        }

        /// <summary>
        /// The release itself, whatever <see cref="ReleaseAfterTrip"/> says (dev route POST /leak-fixes {dropTrip}, to free what
        /// a trip made with the switch off still holds). Refused while a trip runs. Returns false then.
        /// </summary>
        internal bool DropTripObjects()
        {
            if (Busy && Step != TravelStep.Reloading && Step != TravelStep.Recovering) return false;
            traveller = null;
            reloadGame = null;
            sc = null;
            spec = null;
            return true;
        }

        // ------------------------------------------------------------------ arrival and failure

        /// <summary>The traveller flies at the destination: frame safety (re-skin trips; the scene path did it at insertion), the record, the toast.</summary>
        private void Arrived(Vessel v)
        {
            bool reloaded = Step == TravelStep.Reloading;
            if (reloaded && v != null)
            {
                FrameSafety.AfterSwap();
                // Verified in M1: stock listeners tolerate from == to (SwapTransaction.FireSoiChanged).
                if (v.mainBody != null) GameEvents.onVesselSOIChanged.Fire(new GameEvents.HostedFromToAction<Vessel, CelestialBody>(v, v.mainBody, v.mainBody));
                FlightDriver.CanRevertToPostInit = false;
                FlightDriver.CanRevertToPrelaunch = false;
                Last.ArrivalAtInsert = OrbitOf(v);
            }
            total.Stop();
            Last.TotalMs = total.Elapsed.TotalMilliseconds;
            if (Last.ReloadClock != null) Last.LoadMs = Last.ReloadClock.Elapsed.TotalMilliseconds;
            Last.State = "arrived";
            Last.ArrivedUt = Planetarium.GetUniversalTime();
            Last.ArrivedPid = v != null ? v.id : Guid.Empty;
            Last.ArrivedPersistentId = v != null ? v.persistentId : 0;
            Last.ArrivedBody = v != null && v.mainBody != null ? v.mainBody.bodyName : null;
            Last.ArrivedPacked = v != null && v.packed;
            Step = TravelStep.Done;
            if (v == null || v.id != pid)
                Log.Error("Trip: flight is on '" + v?.vesselName + "' instead of the traveller '" + Last.VesselName + "'");
            else
                Log.Info("Trip arrived: '" + v.vesselName + "' around " + Last.ArrivedBody + " (REF " + (v.mainBody != null ? v.mainBody.flightGlobalsIndex : -1) +
                         "), SMA " + v.orbit.semiMajorAxis.ToString("R", CultureInfo.InvariantCulture) + " ECC " +
                         v.orbit.eccentricity.ToString("R", CultureInfo.InvariantCulture) + ", UT " +
                         Last.ArrivedUt.ToString("R", CultureInfo.InvariantCulture) + ", " + Last.TotalMs.ToString("0", CultureInfo.InvariantCulture) + " ms");
            Toast("Arrived", (v != null ? v.vesselName : Last.VesselName) + " is near " + Last.DestinationName + ".");
            ReleaseSceneObjects();
        }

        /// <summary>
        /// research 25 §3.5: drop the half-changed state and reload the pre-trip backup (F9 across a pool change works both
        /// ways, M1 §5; <c>SkinApplier.EnsureApplied</c> puts the old skin back during that load). After the commit the
        /// commit is the truth: flight is reloaded from it instead. Before the backup exists nothing has changed.
        /// </summary>
        private void Failed(Exception e)
        {
            bool injected = e is InjectedFailure;
            Last.FailedStep = Step.ToString();
            Last.Failure = e.GetType().Name + ": " + e.Message;
            Last.Injected = injected;
            if (injected) Log.Warn("Trip: " + e.Message);
            else Log.Error("Trip failed at " + Step + ": " + e);
            try
            {
                if (committed)
                {
                    if (!Reloads)
                    {
                        // The scene path's last step is the commit; it is done, so the trip is.
                        Arrived(FlightGlobals.ActiveVessel);
                        return;
                    }
                    Step = TravelStep.Reloading;
                    Last.State = "reloading";
                    Last.ReloadClock = Stopwatch.StartNew();
                    Log.Warn("Trip: the commit is saved; loading it on vessel index " + reloadIndex);
                    // M1-VERIFY: the string overload reads saves/<folder>/<file>.sfs (Assembly-CSharp:FlightDriver.cs:1141-1147); the
                    // M1 swap enters flight this way (SwapTransaction.EnterFlight).
                    FlightDriver.StartAndFocusVessel(CommitSave, reloadIndex);
                    ReleaseSceneObjects();
                    return;
                }
                if (Last.BackupFile != null && Last.BackupIndex >= 0 && HighLogic.LoadedSceneIsFlight)
                {
                    Step = TravelStep.Recovering;
                    Last.State = "recovering";
                    Last.Recovering = true;
                    Last.ReloadClock = Stopwatch.StartNew();
                    Log.Warn("Trip: loading the backup '" + Last.BackupFile + "' on vessel index " + Last.BackupIndex);
                    // M1-VERIFY: as above, for the backup file (P0.15's backup reload has not run usefully yet).
                    FlightDriver.StartAndFocusVessel(Last.BackupFile, Last.BackupIndex);
                    ReleaseSceneObjects();
                    return;
                }
            }
            catch (Exception again)
            {
                Log.Error("Trip: reloading after the failure threw: " + again);
            }
            Step = TravelStep.Failed;
            Last.State = "failed";
            total.Stop();
            Last.TotalMs = total.Elapsed.TotalMilliseconds;
            ReleaseSceneObjects();
            Toast("Trip failed", committed ? "The trip is saved, but flight could not be reloaded. Load the game to continue."
                : Last.BackupFile != null ? "The pre-trip save could not be loaded. Load " + BackupSave + " to go back."
                : "Nothing changed. See KSP.log.");
        }

        private static void Toast(string title, string message)
        {
            try
            {
                UI.NavigatorController.Current?.Toast(title, message);
            }
            catch (Exception e)
            {
                Log.Warn("Trip: toast '" + title + "' failed: " + e.Message);
            }
        }

        private void Recovered(Vessel v)
        {
            total.Stop();
            Last.TotalMs = total.Elapsed.TotalMilliseconds;
            if (Last.ReloadClock != null) Last.LoadMs = Last.ReloadClock.Elapsed.TotalMilliseconds;
            Last.State = "recovered";
            Last.Recovered = true;
            Last.ArrivedUt = Planetarium.GetUniversalTime();
            Last.ArrivedPid = v != null ? v.id : Guid.Empty;
            Last.ArrivedPersistentId = v != null ? v.persistentId : 0;
            Last.ArrivedBody = v != null && v.mainBody != null ? v.mainBody.bodyName : null;
            Last.ArrivedPacked = v != null && v.packed;
            Step = TravelStep.Failed;
            Log.Warn("Trip failed at " + Last.FailedStep + " and the pre-trip save was loaded; flight is on '" + v?.vesselName + "' around " + Last.ArrivedBody);
            Toast("Trip failed", "The game was loaded from before the trip. See KSP.log.");
            ReleaseSceneObjects();
        }

        // ------------------------------------------------------------------ events

        private void OnGuiReady(GameScenes scene)
        {
            if (Step != TravelStep.Reloading && Step != TravelStep.Recovering) return;
            if (scene != GameScenes.FLIGHT)
            {
                Log.Error("Trip: scene " + scene + " loaded instead of flight during " + Step);
                Last.Failure = (Last.Failure != null ? Last.Failure + "; " : "") + "scene " + scene + " loaded instead of flight";
                Last.State = "failed";
                Step = TravelStep.Failed;
                ReleaseSceneObjects();
                return;
            }
            try
            {
                if (Step == TravelStep.Reloading) Arrived(FlightGlobals.ActiveVessel);
                else Recovered(FlightGlobals.ActiveVessel);
            }
            catch (Exception e)
            {
                Log.Error("Trip: finishing in flight threw: " + e);
                Last.Failure = (Last.Failure != null ? Last.Failure + "; " : "") + "finishing threw: " + e.Message;
                Step = TravelStep.Failed;
                ReleaseSceneObjects();
            }
        }

        private void OnSceneRequested(GameScenes scene)
        {
            if (Busy && scene != GameScenes.FLIGHT) Log.Warn("Trip: scene " + scene + " requested during " + Step);
        }

        // ------------------------------------------------------------------ helpers

        internal static TripLog.OrbitRow OrbitOf(Vessel v)
        {
            if (v == null || v.orbit == null) return null;
            Orbit o = v.orbit;
            return new TripLog.OrbitRow
            {
                Body = o.referenceBody != null ? o.referenceBody.bodyName : null,
                Ref = o.referenceBody != null ? o.referenceBody.flightGlobalsIndex : -1,
                Sma = o.semiMajorAxis,
                Ecc = o.eccentricity,
                PeR = o.PeR,
                Inc = o.inclination,
                Lan = o.LAN,
                ArgPe = o.argumentOfPeriapsis,
                MeanAnomalyAtEpoch = o.meanAnomalyAtEpoch,
                Epoch = o.epoch,
                Packed = v.packed,
                Ut = Planetarium.GetUniversalTime(),
            };
        }

        /// <summary>The same orbit with its epoch moved to <paramref name="ut"/> (mean anomaly advanced by n·Δt, KSP's convention).</summary>
        internal static KspOrbitValues ReEpoch(KspOrbitValues v, double mu, double ut)
        {
            if (v.EpochS == ut) return v;
            double a = Math.Abs(v.SemiMajorAxisM);
            double m = v.MeanAnomalyAtEpochRad + Math.Sqrt(mu / (a * a * a)) * (ut - v.EpochS);
            if (!v.IsHyperbolic) m = Math.IEEERemainder(m, 2 * Math.PI);
            return new KspOrbitValues(v.SemiMajorAxisM, v.Eccentricity, v.InclinationDeg, v.ArgPeriapsisDeg, v.AscendingNodeDeg, m, ut);
        }

        /// <summary>
        /// A body's transform rotation at <paramref name="ut"/>, as <c>CelestialBody.CBUpdate</c> sets it outside the rotating
        /// frame. M1-VERIFY: from the decompile (rotation angle from <c>initialRotation</c> and the period,
        /// <c>PlanetaryFrame(0, 90, angle - InverseRotAngle).Rotation.swizzle</c>); assumes the body is not the rotating frame,
        /// which holds at the arrival radius. P0.13 kept the attitude within 1° with it.
        /// </summary>
        internal static Quaternion BodyRotationAt(CelestialBody b, double ut)
        {
            if (b == null) return Quaternion.identity;
            if (Math.Abs(ut - Planetarium.GetUniversalTime()) < 1e-6 || !b.rotates) return b.bodyTransform.rotation;
            double period = b.tidallyLocked && b.orbit != null ? b.orbit.period : b.rotationPeriod;
            if (!(period > 0) || double.IsInfinity(period)) return b.bodyTransform.rotation;
            double angle = (b.initialRotation + 360.0 / period * ut) % 360.0;
            double direct = (angle - Planetarium.InverseRotAngle) % 360.0;
            var frame = new Planetarium.CelestialFrame();
            Planetarium.CelestialFrame.PlanetaryFrame(0.0, 90.0, direct, ref frame);
            return frame.Rotation.swizzle;
        }

        private static string[] ToArray(IReadOnlyList<string> items)
        {
            var a = new string[items.Count];
            for (int i = 0; i < a.Length; i++) a[i] = items[i];
            return a;
        }
    }

    /// <summary>What one trip did, step by step (for KSP.log readers and the dev routes' checks).</summary>
    internal sealed class TripLog
    {
        internal sealed class OrbitRow
        {
            public string Body;
            public int Ref;
            public double Sma, Ecc, PeR, Inc, Lan, ArgPe, MeanAnomalyAtEpoch, Epoch, Ut;
            public bool Packed;
        }

        public Vbid Destination, Origin;
        public string DestinationName, Route, Mode, VesselName, OriginBody, HopBody, TargetsCleared;
        public TripKind Kind;
        public Guid Pid;
        public uint PersistentId;
        /// <summary>running, reloading, arrived, recovering, recovered, failed.</summary>
        public string State;
        public double DepartureUt, PlannedArrivalUt, DurationS;
        public double SkippedFrom = double.NaN, SkippedTo = double.NaN;
        public KspOrbitValues Values;
        public int RefIndex = -1;
        public string ExpectedStamp;
        public List<string> Warnings = new List<string>();
        public Traveller Record;
        public string BackupFile, CommitFile;
        public int BackupIndex = -1, ReloadIndex = -1;
        public int Packed, ExpectedToPark, Parked, ParkedInDestinationBefore, Restored, ExpectedToRestore, PqsReset;
        public bool CommNetReset;
        public string FailAt, FailedStep, Failure;
        public bool Injected, Recovering, Recovered;
        public readonly Dictionary<string, double> StepMs = new Dictionary<string, double>();
        public double TotalMs, LoadMs = double.NaN;
        public Stopwatch ReloadClock;
        /// <summary>The traveller's orbit right after the insertion (scene) or at the reloaded flight's GUI ready, while packed.</summary>
        public OrbitRow ArrivalAtInsert;
        public double ArrivedUt = double.NaN;
        public Guid ArrivedPid;
        public uint ArrivedPersistentId;
        public string ArrivedBody;
        public bool ArrivedPacked;
    }
}
