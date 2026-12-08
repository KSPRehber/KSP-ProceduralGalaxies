using System;
using System.Collections;
using System.Diagnostics;
using System.Globalization;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Persistence;
using ProceduralGalaxies.PhysicsFixes;
using ProceduralGalaxies.Pool;
using UnityEngine;

namespace ProceduralGalaxies.Swap
{
    public enum SwapMode
    {
        /// <summary>M1 debug swap: park, re-skin to test system B, re-skin back to A, restore (00-SUMMARY §8 M1 step 4).</summary>
        SwapABA,
        /// <summary>Park and restore the pool vessels without re-skinning (tests parking alone).</summary>
        ParkRestore,
    }

    public enum SwapStep
    {
        Idle,
        Saving,
        LoadingTrackStation,
        Parking,
        SkinB,
        SkinBackA,
        Restoring,
        EnteringFlight,
        Done,
        Failed,
    }

    /// <summary>
    /// The M1 swap transaction as a small state machine that survives scene changes: this object lives for the whole
    /// session (DontDestroyOnLoad) and mirrors its step into the scenario's <c>SWAP</c> journal, so a save taken mid-swap
    /// says where it stopped. Sequence (research 09 §6, minimal-risk swap, without the time advance):
    /// <list type="number">
    /// <item>FLIGHT: require the active vessel in orbit of the pool planet slot; stop warp.</item>
    /// <item><c>GamePersistence.SaveGame("persistent")</c>.</item>
    /// <item><c>HighLogic.LoadScene(TRACKSTATION)</c>.</item>
    /// <item>TRACKSTATION: park every vessel whose REF is a pool slot (the traveller included).</item>
    /// <item>Re-skin the slots to generated test system B.</item>
    /// <item>Re-skin back to A from A's stored (saved and re-decoded) values.</item>
    /// <item>Restore A's parked vessels with <c>new ProtoVessel(node, game).Load(flightState)</c>.</item>
    /// <item>Save, then <c>FlightDriver.StartAndFocusVessel</c> on the traveller; revert is blocked in that flight.</item>
    /// </list>
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class SwapTransaction : MonoBehaviour
    {
        private const string SaveName = "persistent";

        /// <summary>
        /// The body re-skinner. The pool injector (or bootstrap) must assign this once the pool exists; every re-skin
        /// fails loudly while it is null.
        /// </summary>
        public static IBodyReskinner Reskinner { get; set; } = PoolInjector.Reskinner;

        public static SwapTransaction Instance { get; private set; }

        public SwapStep Step { get; private set; } = SwapStep.Idle;
        public SwapMode Mode { get; private set; }
        public string LastMessage { get; private set; } = "";
        public bool Busy => Step != SwapStep.Idle && Step != SwapStep.Done && Step != SwapStep.Failed;

        private bool aborted;
        private Guid travellerPid;
        private string travellerName;
        private GameScenes expectedScene;
        private readonly Stopwatch total = new Stopwatch();
        private readonly Stopwatch stepWatch = new Stopwatch();

        private EventData<GameScenes>.OnEvent guiReadyHandler;
        private EventData<GameScenes>.OnEvent sceneRequestHandler;
        private EventData<ShipConstruct>.OnEvent rolloutHandler;

        public static IBodyReskinner RequireReskinner()
        {
            if (Reskinner != null) return Reskinner;
            const string message = "SwapTransaction.Reskinner is not set; the pool injector/bootstrap must assign it";
            Log.Error(message);
            throw new InvalidOperationException(message);
        }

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
            rolloutHandler = OnRollout;
            GameEvents.onLevelWasLoadedGUIReady.Add(guiReadyHandler);
            GameEvents.onGameSceneLoadRequested.Add(sceneRequestHandler);
            GameEvents.OnVesselRollout.Add(rolloutHandler);
        }

        private void OnDestroy()
        {
            if (Instance != this) return;
            GameEvents.onLevelWasLoadedGUIReady.Remove(guiReadyHandler);
            GameEvents.onGameSceneLoadRequested.Remove(sceneRequestHandler);
            GameEvents.OnVesselRollout.Remove(rolloutHandler);
            Instance = null;
        }

        // ------------------------------------------------------------------ start (FLIGHT)

        /// <summary>Why the active vessel cannot start a swap, or null if it can.</summary>
        public static string CheckTraveller(SwapMode mode)
        {
            if (!HighLogic.LoadedSceneIsFlight) return "Start from flight.";
            if (Instance != null && Instance.Busy) return "A swap is already running (" + Instance.Step + ").";
            if (TravelTransaction.Instance != null && TravelTransaction.Instance.Busy) return "A trip is in progress.";
            if (SplitLoad.Busy) return SplitLoad.BusyMessage;
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc == null || !sc.IsInitialized) return "No galaxy in this save.";
            if (!sc.PoolCompatible) return "Save's poolVersion differs from this build.";
            if (mode == SwapMode.SwapABA && Reskinner == null) return "SwapTransaction.Reskinner is not set.";
            if (mode == SwapMode.SwapABA && sc.Materialized == null) return "The pool shows no system (materialize system A first).";
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) return "No active vessel.";
            if (v.situation != Vessel.Situations.ORBITING) return "Vessel must be ORBITING (is " + v.situation + ").";
            PoolSlot slot = PoolRegistry.Find(v.mainBody);
            if (slot == null || slot.IsParked) return "Vessel must orbit a materialized pool body (orbits " + v.mainBody?.bodyName + ").";
            // The M1 debug swap stays on group 0 (docs/double-pool-plan.md §3).
            if (slot.Definition.Group != SkinApplier.LoadGroup) return "The debug swap works on slot group " + SkinApplier.LoadGroup + " only.";
            if (mode == SwapMode.SwapABA && slot.Definition.Role != SlotRole.Planet) return "Vessel must orbit the pool planet slot.";
            return null;
        }

        public bool TryStart(SwapMode mode, out string reason)
        {
            reason = CheckTraveller(mode);
            if (reason != null)
            {
                Log.Warn("Swap not started: " + reason);
                return false;
            }

            Vessel v = FlightGlobals.ActiveVessel;
            aborted = false;
            Mode = mode;
            travellerPid = v.id;
            travellerName = v.vesselName;
            total.Reset();
            total.Start();
            Log.Info("Swap " + mode + " started for '" + travellerName + "' (pid " + travellerPid.ToString("N") + ", persistentId " +
                     v.persistentId + ") around " + v.mainBody.bodyName + " / " + PoolRegistry.Find(v.mainBody).CurrentId);
            foreach (Vessel other in FlightGlobals.VesselsLoaded)
                if (other != v) Log.Warn("Swap: another vessel is loaded nearby: '" + other.vesselName + "' (it is parked with the rest)");

            if (!Run(SwapStep.Saving, SaveBeforeLeaving)) return false;
            Enter(SwapStep.LoadingTrackStation);
            expectedScene = GameScenes.TRACKSTATION;
            HighLogic.LoadScene(GameScenes.TRACKSTATION);
            return true;
        }

        private bool SaveBeforeLeaving()
        {
            // Verified in M1: SetRate(0, instant) drops out of rails warp before the save.
            TimeWarp.SetRate(0, true);
            string saved = GamePersistence.SaveGame(SaveName, HighLogic.SaveFolder, SaveMode.OVERWRITE);
            Log.Info("Swap: saved '" + saved + "' before leaving flight");
            return saved != null;
        }

        // ------------------------------------------------------------------ TRACKSTATION

        private IEnumerator RunInTrackStation()
        {
            // Let the Tracking Station spawn its vessels and the scenario run OnLoad first.
            // Verified in M1: two frames after onLevelWasLoadedGUIReady are enough for both (25+ swaps).
            yield return null;
            yield return null;
            if (Stopped()) yield break;
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc == null)
            {
                Fail("GalaxyScenario is not loaded in the Tracking Station");
                yield break;
            }

            MaterializedSystem a = sc.Materialized;
            ConfigNode aStored = a?.Save();
            if (!Run(SwapStep.Parking, () => Park(sc))) yield break;

            if (Mode == SwapMode.SwapABA)
            {
                if (!Run(SwapStep.SkinB, () => SkinToB(sc, a))) yield break;
                // A few frames showing B, so PQS/scaled-space work queued by the re-skin actually runs.
                for (int i = 0; i < 5; i++) yield return null;
                if (Stopped() || !Run(SwapStep.SkinBackA, () => SkinBackToA(sc, a, aStored))) yield break;
                yield return null;
            }

            if (Stopped() || !Run(SwapStep.Restoring, () => Restore(sc))) yield break;
            yield return null;
            if (Stopped()) yield break;
            Run(SwapStep.EnteringFlight, () => EnterFlight(sc));
        }

        private bool Park(GalaxyScenario sc)
        {
            int parked = VesselParking.ParkPoolVessels(sc, SkinApplier.LoadGroup);
            bool travellerParked = false;
            foreach (string system in sc.Parked.Systems)
            foreach (ConfigNode n in sc.Parked.Get(Core.Model.Vbid.TryParse(system, out Core.Model.Vbid id) ? id : null))
                if (VbidStamping.ReadPid(n) == travellerPid) travellerParked = true;
            Log.Info("Swap: parked " + parked + " pool vessels (" + sc.Parked.Count + " parked in total)");
            if (!travellerParked) Log.Error("Swap: the traveller was not parked");
            return travellerParked;
        }

        private bool SkinToB(GalaxyScenario sc, MaterializedSystem a)
        {
            MaterializeSpec b = TestSystems.Find(sc.Seed, sc.DensityPerMille, a.SystemId, alsoExclude: sc.SystemIn(1));
            if (b == null) return false;
            MaterializedSystem sysB = SkinApplier.Build(b.Source.Star.Id, b.Bodies, b.Profile.Name, SkinApplier.LoadGroup);
            return sysB != null && SkinApplier.Apply(sc, SkinApplier.LoadGroup, sysB, "B");
        }

        private bool SkinBackToA(GalaxyScenario sc, MaterializedSystem a, ConfigNode aStored)
        {
            // Re-decode A from its stored node, exercising the save path rather than reusing the objects in memory.
            MaterializedSystem back = MaterializedSystem.Load(aStored);
            if (back == null) return false;
            for (int i = 0; i < a.Bodies.Count && i < back.Bodies.Count; i++)
                if (!BodySpecCodec.SameBits(a.Bodies[i].Spec, back.Bodies[i].Spec))
                    Log.Error("Swap: stored body " + a.Bodies[i].Spec.Id + " did not round-trip bit-exactly");
            CompareWithRegeneration(sc, back);
            return SkinApplier.Apply(sc, SkinApplier.LoadGroup, back, "A");
        }

        /// <summary>Diagnostic only: stored values are authoritative; a difference means the generator drifted.</summary>
        private static void CompareWithRegeneration(GalaxyScenario sc, MaterializedSystem stored)
        {
            try
            {
                MaterializeSpec regen = TestSystems.Regenerate(stored.SystemId, sc.DensityPerMille, SurfacePins.Of(stored));
                foreach (SlotAssignment s in stored.Bodies)
                {
                    KspBodySpec match = null;
                    foreach (KspBodySpec r in regen.Bodies)
                        if (r.Id.Equals(s.Spec.Id)) match = r;
                    Log.Info("Swap: " + s.Spec.Id + " stored vs regenerated: " +
                             (match == null ? "missing from regeneration" : BodySpecCodec.SameBits(match, s.Spec) ? "bit-identical" : "DIFFERENT"));
                }
            }
            catch (Exception e)
            {
                Log.Warn("Swap: regeneration comparison failed: " + e.Message);
            }
        }

        private bool Restore(GalaxyScenario sc)
        {
            if (sc.CurrentSystem == null) return false;
            int restored = VesselParking.RestoreSystem(sc.CurrentSystem, sc);
            ProtoVessel traveller = HighLogic.CurrentGame.flightState.protoVessels.Find(p => p.vesselID == travellerPid);
            Log.Info("Swap: restored " + restored + " vessels of " + sc.CurrentSystem + "; traveller " + (traveller != null ? "back" : "MISSING"));
            if (traveller == null) return false;

            // Physics agent: post-swap frame reset, then announce the (unchanged-index) SOI so listeners refresh.
            FrameSafety.AfterSwap();
            FireSoiChanged(traveller.vesselRef);
            return true;
        }

        private bool EnterFlight(GalaxyScenario sc)
        {
            sc.RevertBlocked = true;
            Journal(sc, SwapStep.EnteringFlight);
            string saved = GamePersistence.SaveGame(SaveName, HighLogic.SaveFolder, SaveMode.OVERWRITE);
            int index = HighLogic.CurrentGame.flightState.protoVessels.FindIndex(p => p.vesselID == travellerPid);
            if (saved == null || index < 0)
            {
                Log.Error("Swap: cannot enter flight (save '" + saved + "', traveller index " + index + ")");
                return false;
            }
            Log.Info("Swap: saved '" + saved + "', entering flight on vessel index " + index);
            expectedScene = GameScenes.FLIGHT;
            // Verified in M1: the index in the reloaded save matches; every swap arrived on the traveller.
            FlightDriver.StartAndFocusVessel(saved, index);
            return true;
        }

        // ------------------------------------------------------------------ FLIGHT (arrival)

        private void FinishInFlight()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            FrameSafety.AfterSwap();
            FireSoiChanged(v);
            if (v == null || v.id != travellerPid)
                Log.Error("Swap: flight started on '" + v?.vesselName + "' instead of the traveller '" + travellerName + "'");
            else
                Log.Info("Swap: arrived on '" + v.vesselName + "' around " + v.mainBody.bodyName + " (" + PoolRegistry.Find(v.mainBody)?.CurrentId +
                         "), persistentId " + v.persistentId + ", SMA " + v.orbit.semiMajorAxis.ToString("0") + " m");
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc != null) sc.SwapJournal = null;
            Enter(SwapStep.Done);
            total.Stop();
            Log.Info("Swap " + Mode + " finished in " + total.ElapsedMilliseconds + " ms total");
        }

        private static void FireSoiChanged(Vessel v)
        {
            if (v == null || v.mainBody == null) return;
            // Verified in M1: stock listeners tolerate from == to (no exceptions over 25+ swaps).
            GameEvents.onVesselSOIChanged.Fire(new GameEvents.HostedFromToAction<Vessel, CelestialBody>(v, v.mainBody, v.mainBody));
        }

        // ------------------------------------------------------------------ events

        private void OnGuiReady(GameScenes scene)
        {
            if (Step == SwapStep.LoadingTrackStation && scene == GameScenes.TRACKSTATION)
                StartCoroutine(RunInTrackStation());
            else if (Step == SwapStep.EnteringFlight && scene == GameScenes.FLIGHT)
                FinishInFlight();

            if (scene == GameScenes.FLIGHT) StartCoroutine(BlockRevertIfNeeded());

            GalaxyScenario sc = GalaxyScenario.Instance;
            if (!Busy && Step != SwapStep.Done && sc?.SwapJournal != null)
            {
                Log.Error("Save holds an interrupted swap (step " + sc.SwapJournal.GetValue("step") + ", mode " + sc.SwapJournal.GetValue("mode") +
                          "); " + sc.Parked.Count + " vessels are parked. Use the PG debug window to restore them.");
                sc.SwapJournal = null;
            }
        }

        private void OnSceneRequested(GameScenes scene)
        {
            if (!Busy) return;
            if (scene == expectedScene && (Step == SwapStep.LoadingTrackStation || Step == SwapStep.EnteringFlight)) return;
            Fail("scene change to " + scene + " during step " + Step);
        }

        private void OnRollout(ShipConstruct ship)
        {
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc != null && sc.RevertBlocked)
            {
                sc.RevertBlocked = false;
                Log.Info("Revert block cleared by a new launch");
            }
        }

        private IEnumerator BlockRevertIfNeeded()
        {
            // A new launch is its own revert point and owes nothing to an earlier re-skin. Stock fires OnVesselRollout (OnRollout
            // above) only once the vessel has settled, after this first pass, then captures PostInitState
            // (Assembly-CSharp:FlightDriver.cs, the start coroutine's end); a launch from a craft node fires no rollout at all.
            // Blocking here took revert from every launch made after a trip (P4 step 4, 2026-12-07).
            if (FlightDriver.StartupBehaviour == FlightDriver.StartupBehaviours.NEW_FROM_FILE ||
                FlightDriver.StartupBehaviour == FlightDriver.StartupBehaviours.NEW_FROM_CRAFT_NODE)
            {
                GalaxyScenario launched = GalaxyScenario.Instance;
                if (launched != null && launched.RevertBlocked)
                {
                    launched.RevertBlocked = false;
                    Log.Info("Revert block cleared by a new launch (" + FlightDriver.StartupBehaviour + ")");
                }
                yield break;
            }
            // Verified in M1: GalaxyScenario.OnLoad has run by onLevelWasLoadedGUIReady and the revert flags stay cleared;
            // they are still re-asserted after 1 s and 5 s in case.
            float[] delays = { 0f, 1f, 4f };
            foreach (float d in delays)
            {
                if (d > 0) yield return new WaitForSeconds(d);
                GalaxyScenario sc = GalaxyScenario.Instance;
                if (sc == null || !sc.RevertBlocked || !HighLogic.LoadedSceneIsFlight) yield break;
                if (FlightDriver.CanRevertToPostInit || FlightDriver.CanRevertToPrelaunch)
                    Log.Info("Blocking revert: the pool was re-skinned since this flight's launch");
                FlightDriver.CanRevertToPostInit = false;
                FlightDriver.CanRevertToPrelaunch = false;
            }
        }

        // ------------------------------------------------------------------ plumbing

        /// <summary>
        /// True once the swap has failed or the Tracking Station is no longer the scene. This object outlives scenes, so
        /// the coroutine checks it after every yield instead of carrying on in whatever scene came next.
        /// </summary>
        private bool Stopped()
        {
            if (aborted) return true;
            if (HighLogic.LoadedScene == GameScenes.TRACKSTATION) return false;
            Fail("left the Tracking Station during step " + Step);
            return true;
        }

        private bool Run(SwapStep step, Func<bool> action)
        {
            if (aborted)
            {
                Log.Warn("Swap step " + step + " skipped: the swap already failed");
                return false;
            }
            Enter(step);
            bool ok;
            try
            {
                ok = action();
            }
            catch (Exception e)
            {
                Log.Error("Swap step " + step + " threw: " + e);
                ok = false;
            }
            Log.Info("Swap step " + step + (ok ? " done" : " FAILED") + " in " + stepWatch.ElapsedMilliseconds + " ms (" +
                     total.ElapsedMilliseconds + " ms since start)");
            if (!ok) Fail("step " + step + " failed");
            return ok;
        }

        private void Enter(SwapStep step)
        {
            Step = step;
            stepWatch.Reset();
            stepWatch.Start();
            LastMessage = step.ToString();
            if (GalaxyScenario.Instance != null && step != SwapStep.Done) Journal(GalaxyScenario.Instance, step);
            Log.Info("Swap step " + step + " (scene " + HighLogic.LoadedScene + ", " + total.ElapsedMilliseconds + " ms since start)");
        }

        private void Journal(GalaxyScenario sc, SwapStep step)
        {
            var j = new ConfigNode("SWAP");
            j.AddValue("step", step.ToString());
            j.AddValue("mode", Mode.ToString());
            j.AddValue("traveller", travellerPid.ToString("N"));
            j.AddValue("ut", Planetarium.GetUniversalTime().ToString("R", CultureInfo.InvariantCulture));
            sc.SwapJournal = j;
        }

        private void Fail(string reason)
        {
            aborted = true;
            Log.Error("Swap " + Mode + " FAILED: " + reason + ". Pool vessels may be parked; use the PG debug window to restore them.");
            Step = SwapStep.Failed;
            LastMessage = "Failed: " + reason;
            total.Stop();
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc != null) Journal(sc, SwapStep.Failed);
        }
    }
}
