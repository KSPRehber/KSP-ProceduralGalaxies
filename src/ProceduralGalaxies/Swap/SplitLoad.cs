using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Persistence;
using ProceduralGalaxies.PhysicsFixes;
using ProceduralGalaxies.Pool;
using UnityEngine;

namespace ProceduralGalaxies.Swap
{
    /// <summary>
    /// The split load (docs/double-pool-plan.md §5 "Split apply", step 7): a load into a slot group that is not the player's
    /// own runs as a job on the main thread, a little each frame, instead of one long frame (up to about 0.5 s, p99 525 ms over
    /// 100 systems, docs/p3-results.md; a solid body alone costs 27-31 ms). Nothing is packed. Used by
    /// <see cref="SystemLoader.Load"/> for the galaxy map (flight and Tracking Station) and the Tracking Station list's Fly;
    /// the one-frame path stays behind <see cref="Enabled"/> (dev route POST /split-load) and as the fallback when this one
    /// refuses (<see cref="WhyNot"/>).
    /// <list type="number">
    /// <item><b>Generate</b> (only for the dev route's own generation) and <b>terrain</b>: on workers; nothing in KSP changes,
    /// so a refusal up to here leaves everything as it was.</item>
    /// <item><b>Park</b>: targets and map focus off the group (flight), the replaced system's terrain pin taken, the group
    /// recorded <b>empty</b> in the scenario, then every vessel of the replaced system parked, one a step in flight (2-20 ms
    /// each), as many a step as fit in the budget in the Tracking Station (every frame in which vessels go or come costs 70-130
    /// ms in stock code there), all of them before the first body changes (research 25 §1.4: every vessel's orbit checks its SOI each tick);
    /// stale <c>inverseRotation</c> cleared. From the record-empty on, a save, or a scene change that slipped past the locks,
    /// finds the group consistent: no system, the vessels parked so far in the store and the others live, which the next
    /// scene's vessel check parks (the next scene's pool check hides the half-applied group, <c>SkinApplier.EnsureApplied</c>).
    /// Revert is blocked from here (Q6).</item>
    /// <item><b>Slots</b>: each body in three stages (<see cref="BodyReskinner.SlotApply"/>), parents first.</item>
    /// <item><b>Hide</b> the group's unused slots, children first; <b>spheres</b>: <c>ResetAndWait</c> on each (flight,
    /// research 25 §1.2 item 4); <b>colliders</b>: the collider guard's one rebuild for the system (held until here, as the
    /// one-frame apply holds it; see <see cref="RebuildColliders"/>); <b>restore</b> this system's parked vessels (one a step in
    /// flight, as many as fit in the budget in the Tracking Station; still recorded empty: a vessel restored before an interruption is parked
    /// again by the next scene's vessel check).</item>
    /// <item><b>Record</b>: the group shows the system (<c>SetMaterialized</c>), texture jobs start (<c>ScaledLooks</c> held
    /// until here; it builds two at a time and applies one piece a frame); <b>CommNet</b> reset (flight); the notice; unlock.</item>
    /// </list>
    /// Each frame runs units until <see cref="BudgetMs"/> would be passed (always at least one; the next unit's cost is guessed
    /// from the most the same kind of unit took so far, leaving out units a Mono collection fell into). A frame of work over
    /// <see cref="LongFrameMs"/> is logged with its steps, the collider rebuild and any collection in it.
    /// <para><b>Locks while it runs</b> (<see cref="Busy"/>, <see cref="BusyMessage"/>, SplitLoadPatches): quicksave and
    /// quickload, autosave (stock's clear-to-save says no, so it tries again shortly), leaving flight (the altimeter's Space
    /// Center and Recover, switching to an unloaded vessel), the pause menu (with its save, load, revert and exits), in the
    /// Tracking Station its buttons (Fly waits for the job, then flies), trips, swaps and other loads. While the group is
    /// half-applied, the map's focus and the vessel's target are kept off it, the Tracking Station does not list it
    /// (<c>LoadedSystems</c>), dormant groups stay awake and EVE's clouds wait.</para>
    /// <para><b>Failure</b> after the park frame: any vessel restored so far is parked again, the group is hidden and recorded
    /// empty (as a failed <c>SkinApplier.Apply</c>); every vessel of both systems stays parked in the save. The player's group
    /// and vessel are never touched.</para>
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    internal sealed class SplitLoad : MonoBehaviour
    {
        /// <summary>What the player is told when something waits for a split load.</summary>
        internal const string BusyMessage = "A system is loading into KSP. Wait a moment.";

        /// <summary>The default work per frame (ms): one heavy stage of a solid body is 8-14 ms.</summary>
        internal const double DefaultBudgetMs = 10;

        private const string LockId = "PG_SplitLoad";

        /// <summary>Dev switch (POST /split-load {mode}): false loads in one frame, as before step 7.</summary>
        internal static bool Enabled = true;

        /// <summary>Dev (POST /split-load {budgetMs}): work per frame; 0 runs one unit per frame.</summary>
        internal static double BudgetMs = DefaultBudgetMs;

        /// <summary>Dev (POST /split-load {delayFrames}): idle frames after each unit, to stretch a job for a test.</summary>
        internal static int DelayFrames;

        private static SplitLoad instance;
        private static Job job;
        private static Job tail;
        private static ScreenMessage busyNote;
        private static float lastNoteAt = -10;

        /// <summary>A split load is running (from its start to its last frame, whatever step it is in).</summary>
        internal static bool Busy => job != null;

        /// <summary>The running job, or null.</summary>
        internal static Job Current => job;

        /// <summary>The last job that ended (dev readout), or null.</summary>
        internal static Job Last { get; private set; }

        /// <summary>
        /// The slot group a running split load has changed and not yet recorded (its bodies are half-applied), or -1. Readers
        /// that list loaded systems leave it out (<c>TrackingStation.LoadedSystems</c>).
        /// </summary>
        internal static int LoadingGroup => job != null && job.Touched && !job.Recorded ? job.Group : -1;

        internal enum Step { Generate, Terrain, Park, ParkVessels, Slots, Hide, Spheres, Colliders, Restore, Record, CommNet, Done, Failed, Interrupted }

        /// <summary>A frame whose work passes this (ms) is logged with what it ran (dev readout <c>longFrames</c>).</summary>
        internal const double LongFrameMs = 20;

        /// <summary>One split load: its outcome (filled in as it goes), its progress and its timing.</summary>
        internal sealed class Job
        {
            internal Job(SystemLoader.LoadOutcome outcome, int group)
            {
                Outcome = outcome;
                Group = group;
                Flight = HighLogic.LoadedSceneIsFlight;
                Scene = HighLogic.LoadedScene;
                StartFrame = Time.frameCount;
            }

            internal readonly SystemLoader.LoadOutcome Outcome;
            internal readonly int Group;
            internal readonly bool Flight;
            internal readonly GameScenes Scene;
            internal readonly int StartFrame;
            internal int EndFrame;
            internal Step Step = Step.Terrain;
            internal Step FailedAt;
            internal Task<MaterializeSpec> Generating;
            internal MaterializedSystem System;
            internal TerrainPrep.Pending Terrain;
            internal int SlotIndex, SlotStage;
            internal BodyReskinner.SlotApply Current;
            internal readonly HashSet<int> Assigned = new HashSet<int>();
            internal readonly List<PoolSlot> ToHide = new List<PoolSlot>();
            internal readonly List<PoolSlot> Spheres = new List<PoolSlot>();
            internal readonly List<string> SphereNames = new List<string>();
            internal readonly List<ConfigNode> ToRestore = new List<ConfigNode>();
            internal int Index, Hidden;
            internal bool Touched, Recorded, CommNetReset;
            internal IDisposable LooksHold;
            /// <summary>The collider guard's batch from the first body change to the <see cref="Step.Colliders"/> step.</summary>
            internal IDisposable ColliderBatch;
            internal MapObject KeepFocus;
            internal int DelayLeft;
            // Parking, one vessel a step: the vessels (flight: live; Tracking Station: protos), the replaced system's terrain
            // pin (taken before the group is recorded empty), and what the group recorded, to put back if one cannot be parked.
            internal readonly List<Vessel> ParkLive = new List<Vessel>();
            internal readonly List<ProtoVessel> ParkProtos = new List<ProtoVessel>();
            internal int? Pin;
            internal MaterializedSystem ReplacedSystem;
            internal long ReplacedOrder;

            internal readonly Stopwatch Wall = Stopwatch.StartNew();
            internal readonly List<float> FrameWorkMs = new List<float>();
            internal readonly Dictionary<string, double> UnitMaxMs = new Dictionary<string, double>();
            internal double WorkMs, MaxWorkMs, LongestFrameMs, WallMs, TerrainWallMs, MaxRebuildMs;
            internal string MaxWorkAt, LongestFrameAt;
            internal int Frames, Units, ActivePackedFrames, SavesDuringJob, SavesRefused, TailFrames;
            /// <summary>Mono collections while the job ran (any thread's allocations can set one off), and in its work.</summary>
            internal int Collections, CollectionsInWork;
            /// <summary>Frames whose work passed the long-frame mark: what they ran, for the dev readout and the log.</summary>
            internal readonly List<string> LongFrames = new List<string>();
            internal int StartCollections = GC.CollectionCount(0);
            internal float WarpRate = 1f;

            internal int SlotsTotal;
            internal bool Finished => Step == Step.Done || Step == Step.Failed || Step == Step.Interrupted;
            internal string Why => Flight ? "map (flight, split)" : "map (split)";
        }

        // ------------------------------------------------------------------ start

        /// <summary>
        /// Why the split path cannot take a load now, or null. The caller (<see cref="SystemLoader.Load"/>) then loads in one
        /// frame, as before step 7. Not "busy": the caller refuses a second load first.
        /// </summary>
        internal static string WhyNot()
        {
            if (!Enabled) return "the split load is switched off (dev)";
            if (instance == null) return "the split load's runner is missing";
            if (!(SwapTransaction.Reskinner is BodyReskinner)) return "the re-skinner cannot apply a body in stages";
            if (!HighLogic.LoadedSceneIsFlight && HighLogic.LoadedScene != GameScenes.TRACKSTATION) return "not in flight or the Tracking Station";
            return null;
        }

        /// <summary>
        /// Starts loading <paramref name="spec"/> into <paramref name="o"/>'s group (its star, name, group and replaced system
        /// set by the caller, every check passed). Returns <paramref name="o"/>: <c>Pending</c> while the job runs, or with an
        /// error when it could not start (nothing changed).
        /// </summary>
        internal static SystemLoader.LoadOutcome Start(GalaxyScenario sc, MaterializeSpec spec, SystemLoader.LoadOutcome o)
        {
            var j = new Job(o, o.Group);
            o.Split = true;
            if (!Begin(j, sc, spec)) return o;
            Install(j);
            return o;
        }

        /// <summary>
        /// As <see cref="Start"/>, with the system still being generated on a worker (the dev route's load,
        /// <see cref="SystemLoader.LoadNow"/>): the job waits for it, then checks and assigns it.
        /// </summary>
        internal static SystemLoader.LoadOutcome StartGenerating(Task<MaterializeSpec> generating, SystemLoader.LoadOutcome o)
        {
            var j = new Job(o, o.Group) { Generating = generating, Step = Step.Generate };
            o.Split = true;
            Install(j);
            return o;
        }

        /// <summary>Assigns the slots and starts the terrain worker; false (with the outcome's error) when the system cannot be used.</summary>
        private static bool Begin(Job j, GalaxyScenario sc, MaterializeSpec spec)
        {
            SystemLoader.LoadOutcome o = j.Outcome;
            foreach (MaterializeIssue i in spec.Issues)
                if (i.Severity == IssueSeverity.Invalid)
                {
                    o.Error = o.Name + " maps with an invalid value: " + i.Message;
                    return false;
                }
            // Assigned first: a system that gets no slots leaves everything as it was, its vessels included.
            j.System = SkinApplier.Build(o.Star, spec.Bodies, spec.Profile.Name, j.Group);
            j.SlotsTotal = j.System != null ? j.System.Bodies.Count : 0;
            if (j.System == null)
            {
                o.Error = "The system could not be assigned to the body pool.";
                return false;
            }
            j.Terrain = TerrainPrep.PrepareAsync(sc, j.System, (BodyReskinner)SwapTransaction.Reskinner);
            j.Step = Step.Terrain;
            return true;
        }

        private static void Install(Job j)
        {
            SystemLoader.LoadOutcome o = j.Outcome;
            o.Pending = true;
            j.WarpRate = TimeWarp.fetch != null ? TimeWarp.CurrentRate : 1f;
            o.WarpRate = j.WarpRate;
            if (!j.Flight)
            {
                // The Tracking Station's focus never points into the group being replaced (the group rule); keep it so.
                PlanetariumCamera cam = PlanetariumCamera.fetch;
                MapObject t = cam != null ? cam.target : null;
                j.KeepFocus = t != null && !InGroup(t, j.Group) ? t : HomeFocus();
            }
            job = j;
            Lock(j);
            Log.Info("Load: " + o.Name + " (" + o.Star + ") starts as a split load into slot group " + j.Group + " in " + j.Scene +
                     " (budget " + BudgetMs.ToString("F1", CultureInfo.InvariantCulture) + " ms a frame" +
                     (DelayFrames > 0 ? ", " + DelayFrames + " idle frames after each step" : "") + "; replaces " +
                     (o.Replaced?.ToString() ?? "nothing") + ")");
        }

        // ------------------------------------------------------------------ the frame loop

        private void Awake()
        {
            if (instance != null && instance != this)
            {
                Destroy(this);
                return;
            }
            instance = this;
            DontDestroyOnLoad(gameObject);
            GameEvents.onGameSceneLoadRequested.Add(OnSceneRequested);
        }

        private void OnDestroy()
        {
            if (instance != this) return;
            GameEvents.onGameSceneLoadRequested.Remove(OnSceneRequested);
            if (job != null) Interrupt(job, "the game is closing");
            instance = null;
        }

        private void OnSceneRequested(GameScenes next)
        {
            if (job != null) Interrupt(job, "the scene changed to " + next);
        }

        private void Update()
        {
            Job t = tail;
            if (t != null)
            {
                // The frame after a job's last work frame still carries that work in its interval.
                Sample(t);
                if (--t.TailFrames <= 0) tail = null;
            }
            Job j = job;
            if (j == null) return;
            if (HighLogic.LoadedScene != j.Scene)
            {
                Interrupt(j, "the scene changed");
                return;
            }
            if (Time.frameCount > j.StartFrame) Sample(j);
            if (j.Flight && FlightGlobals.ActiveVessel != null && FlightGlobals.ActiveVessel.packed) j.ActivePackedFrames++;
            KeepOff(j);
            SayWhyOnKeys();

            var sw = Stopwatch.StartNew();
            int units = 0, gcFrame = GC.CollectionCount(0);
            string heaviest = null;
            double heaviestMs = -1, unitsMs = 0, beforeRebuild = 0;
            Steps.Clear();
            using (FarColliderGuard.Batch()) // one collider rebuild at the end of this frame's work, before the next physics step
            {
                while (job == j && !j.Finished)
                {
                    if (j.DelayLeft > 0)
                    {
                        j.DelayLeft--;
                        break;
                    }
                    string kind = KindOf(j);
                    if (units > 0 && sw.Elapsed.TotalMilliseconds + Estimate(j, kind) > BudgetMs) break;
                    var one = Stopwatch.StartNew();
                    int gcUnit = GC.CollectionCount(0);
                    bool did;
                    try
                    {
                        did = RunOne(j);
                    }
                    catch (Exception e)
                    {
                        Fail(j, e);
                        did = true;
                    }
                    if (!did) break; // waiting on a worker
                    units++;
                    j.Units++;
                    double ms = one.Elapsed.TotalMilliseconds;
                    bool collected = GC.CollectionCount(0) != gcUnit;
                    // A unit a collection fell into says nothing about its own cost: keep it out of the estimates.
                    if (!collected && (!j.UnitMaxMs.TryGetValue(kind, out double max) || ms > max)) j.UnitMaxMs[kind] = ms;
                    unitsMs += ms;
                    Steps.Add(new KeyValuePair<string, double>(collected ? kind + " (with a collection)" : kind, ms));
                    if (ms > heaviestMs)
                    {
                        heaviestMs = ms;
                        heaviest = kind;
                    }
                    if (DelayFrames > 0)
                    {
                        j.DelayLeft = DelayFrames;
                        break;
                    }
                }
                beforeRebuild = sw.Elapsed.TotalMilliseconds;
            }
            if (units > 0)
            {
                double ms = sw.Elapsed.TotalMilliseconds; // with the collider guard's rebuild
                double rebuildMs = ms - beforeRebuild;
                int collections = GC.CollectionCount(0) - gcFrame;
                j.Frames++;
                j.WorkMs += ms;
                j.CollectionsInWork += collections;
                if (rebuildMs > j.MaxRebuildMs) j.MaxRebuildMs = rebuildMs;
                if (j.FrameWorkMs.Count < 4000) j.FrameWorkMs.Add((float)ms);
                if (ms > j.MaxWorkMs)
                {
                    j.MaxWorkMs = ms;
                    // The frame's heaviest unit, and every unit it ran when more than one: "Slot2solid", "Hide (Slot3other+Hide+Hide)".
                    j.MaxWorkAt = heaviest + (units > 1 ? " (" + KindsOf() + ")" : "");
                }
                if (ms > LongFrameMs) NoteLongFrame(j, ms, unitsMs, rebuildMs, collections);
            }
            if (j.Finished && job == j) End(j);
        }

        /// <summary>The units the current frame ran, with their times (reused).</summary>
        private static readonly List<KeyValuePair<string, double>> Steps = new List<KeyValuePair<string, double>>();

        private static string KindsOf()
        {
            var parts = new string[Steps.Count];
            for (int i = 0; i < Steps.Count; i++) parts[i] = Steps[i].Key;
            return string.Join("+", parts);
        }

        /// <summary>
        /// A frame of work over <see cref="LongFrameMs"/>: what took the time, its steps, the collider guard's rebuild at its end,
        /// and any Mono collection that fell into it (a collection stops every thread; KSP's incremental collector does this
        /// when allocation outruns it).
        /// </summary>
        private static void NoteLongFrame(Job j, double ms, double unitsMs, double rebuildMs, int collections)
        {
            var parts = new string[Steps.Count];
            for (int i = 0; i < Steps.Count; i++) parts[i] = Steps[i].Key + " " + Steps[i].Value.ToString("F1", CultureInfo.InvariantCulture);
            string line = "frame " + j.Frames + " (KSP frame " + Time.frameCount + "): " + ms.ToString("F1", CultureInfo.InvariantCulture) + " ms (steps " +
                          unitsMs.ToString("F1", CultureInfo.InvariantCulture) + " ms: " + string.Join(", ", parts) + "; collider rebuild " +
                          rebuildMs.ToString("F1", CultureInfo.InvariantCulture) + " ms; other " +
                          Math.Max(0, ms - unitsMs - rebuildMs).ToString("F1", CultureInfo.InvariantCulture) + " ms" +
                          (collections > 0 ? "; " + collections + " Mono collection(s) in it" : "") + ")";
            if (j.LongFrames.Count < 50) j.LongFrames.Add(line);
            Log.Warn("Load: split load of " + j.Outcome.Name + ", long " + line);
        }

        /// <summary>The interval since the last frame (it holds the last frame's work).</summary>
        private static void Sample(Job j)
        {
            double ms = Time.unscaledDeltaTime * 1000.0;
            if (ms <= j.LongestFrameMs) return;
            j.LongestFrameMs = ms;
            j.LongestFrameAt = j.Step.ToString();
        }

        /// <summary>A name for the next unit, to keep its cost per kind (slot stages per solid or not).</summary>
        private static string KindOf(Job j)
        {
            if (j.Step != Step.Slots || j.System == null || j.SlotIndex >= j.System.Bodies.Count) return j.Step.ToString();
            KspBodySpec s = j.System.Bodies[j.SlotIndex].Spec;
            bool solid = s.HasSolidSurface && !s.IsStar;
            return "Slot" + (j.SlotStage + 1) + (solid ? "solid" : "other");
        }

        /// <summary>The next unit's guessed cost: the most it took so far in this job, else a guess from the KSP.log timings.</summary>
        private static double Estimate(Job j, string kind)
        {
            if (j.UnitMaxMs.TryGetValue(kind, out double ms)) return ms;
            switch (kind)
            {
                case "Park": return 2;
                case "ParkVessels": return 10;
                case "Slot1solid": return 12;
                case "Slot2solid": return 14;
                case "Slot3solid": return 6;
                case "Slot1other": return 2;
                case "Slot2other": return 1;
                case "Slot3other": return 6;
                case "Hide": return 2;
                case "Spheres": return 3;
                case "Restore": return 10;
                case "Colliders": return 15;
                case "CommNet": return 10;
                default: return 1;
            }
        }

        /// <summary>One unit of work; false when the job waits on a worker (nothing was done).</summary>
        private static bool RunOne(Job j)
        {
            switch (j.Step)
            {
                case Step.Generate: return Generated(j);
                case Step.Terrain:
                    if (!j.Terrain.IsDone) return false;
                    j.Terrain.LogOnce();
                    j.TerrainWallMs = j.Terrain.WallMs;
                    j.Step = Step.Park;
                    return true;
                case Step.Park: Park(j); return true;
                case Step.ParkVessels: ParkVessel(j); return true;
                case Step.Slots: SlotStage(j); return true;
                case Step.Hide: HideOne(j); return true;
                case Step.Spheres: ResetOne(j); return true;
                case Step.Colliders: RebuildColliders(j); return true;
                case Step.Restore: RestoreOne(j); return true;
                case Step.Record: Record(j); return true;
                case Step.CommNet: CommNetReset(j); return true;
                default: return false;
            }
        }

        private static bool Generated(Job j)
        {
            if (!j.Generating.IsCompleted) return false;
            SystemLoader.LoadOutcome o = j.Outcome;
            Task<MaterializeSpec> t = j.Generating;
            j.Generating = null;
            if (t.IsFaulted || t.IsCanceled || t.Result == null)
            {
                Log.Error("Load: generating " + o.Star + " failed: " + t.Exception?.GetBaseException());
                Refuse(j, "The system could not be generated; see the log.");
                return true;
            }
            if (!string.IsNullOrEmpty(t.Result.Source?.DisplayName)) o.Name = t.Result.Source.DisplayName;
            if (!Begin(j, GalaxyScenario.Instance, t.Result)) Refuse(j, o.Error);
            return true;
        }

        /// <summary>
        /// The start of parking (see the class summary): the checks again (nothing has changed yet, so a refusal leaves everything
        /// as it was), targets off the group, the vessels to park listed, the replaced system's terrain pin taken, and the group
        /// recorded empty. The vessels are then parked (<see cref="ParkVessel"/>: one a step in flight, 2-20 ms each), all of them
        /// before the first body changes (research 25 §1.4). Between those steps the group still shows the replaced system, its
        /// vessels partly parked; a save then holds the group empty, its parked vessels in the store and the others live, which
        /// the next vessel check parks too, as for vessels restored before an interruption.
        /// </summary>
        private static void Park(Job j)
        {
            SystemLoader.LoadOutcome o = j.Outcome;
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc == null)
            {
                Refuse(j, "No galaxy in this save.");
                return;
            }
            string why = SkinApplier.WhyNotLoad(sc, j.Group, o.Star);
            if (why != null)
            {
                Log.Error("Load: " + o.Name + " refused for group " + j.Group + " at the park step: " + why);
                Refuse(j, "KSP's slots do not match this save; see the log.");
                return;
            }
            if (j.Flight)
            {
                Vessel active = FlightGlobals.ActiveVessel;
                why = InFlightReskin.WhyNot(active, j.Group);
                if (why != null)
                {
                    Refuse(j, why);
                    return;
                }
                o.TargetsCleared = InFlightReskin.ClearPoolTargets(active, false, j.Group);
                j.ParkLive.AddRange(VesselParking.GroupVessels(j.Group, active));
                o.ExpectedToPark = j.ParkLive.Count;
            }
            else
            {
                FlightState state = HighLogic.CurrentGame?.flightState;
                var indices = new HashSet<int>();
                foreach (PoolSlot s in PoolRegistry.SlotsOf(j.Group))
                    if (s.Body != null) indices.Add(s.Body.flightGlobalsIndex);
                if (state?.protoVessels != null)
                    foreach (ProtoVessel pv in state.protoVessels)
                        if (pv?.orbitSnapShot != null && indices.Contains(pv.orbitSnapShot.ReferenceBodyIndex)) j.ParkProtos.Add(pv);
                o.ExpectedToPark = j.ParkProtos.Count;
            }
            // The pin a parked vessel's system gets is the version of the group showing it, which is about to be recorded empty.
            j.ReplacedSystem = sc.MaterializedIn(j.Group);
            j.ReplacedOrder = sc.LoadOrderOf(j.Group);
            j.Pin = j.ReplacedSystem != null ? SurfacePins.Of(j.ReplacedSystem) : (int?)null;
            // Recorded empty from now until the record frame (see the class summary). From here a failure rolls the group back.
            sc.SetMaterialized(j.Group, null);
            j.Touched = true;
            if (j.Flight)
            {
                // Q6, as after the one-frame load: from the first change on.
                sc.RevertBlocked = true;
                FlightDriver.CanRevertToPostInit = false;
                FlightDriver.CanRevertToPrelaunch = false;
            }
            j.Index = 0;
            j.Step = Step.ParkVessels;
            if (o.ExpectedToPark == 0) ParkDone(j);
        }

        /// <summary>
        /// Parks one vessel of the replaced system (flight: <c>BackupVessel</c> first). One that cannot be parked (it became loaded,
        /// or its node could not be written) puts everything back: the vessels parked so far restored and the group's record as
        /// it was, then the load is refused, as the one-frame load does.
        /// </summary>
        private static void ParkVessel(Job j)
        {
            SystemLoader.LoadOutcome o = j.Outcome;
            GalaxyScenario sc = GalaxyScenario.Instance;
            string failed = null;
            if (j.Flight)
            {
                Vessel v = j.ParkLive[j.Index++];
                // Destroyed meanwhile: nothing to park.
                if (v != null)
                {
                    if (VesselParking.ParkInFlight(v, sc, j.Pin) != null) o.Parked++;
                    else failed = v.vesselName;
                }
            }
            else
            {
                // The Tracking Station: as many as fit in the budget in this step (about 5 ms each there, no BackupVessel). Every
                // frame in which a vessel goes or comes costs 70-130 ms in stock code outside our scripts there (measured
                // 2026-12-06 with the dev routes /park and /restore, our list on or off): fewer such frames, not one per vessel.
                var sw = Stopwatch.StartNew();
                bool first = true;
                while (failed == null && j.Index < j.ParkProtos.Count && (first || sw.Elapsed.TotalMilliseconds < BudgetMs))
                {
                    first = false;
                    ProtoVessel pv = j.ParkProtos[j.Index++];
                    if (pv == null) continue;
                    if (VesselParking.Park(pv, sc, null, j.Pin) != null) o.Parked++;
                    else failed = pv.vesselName;
                }
            }
            if (failed != null)
            {
                Log.Error("Load: '" + failed + "' could not be parked; putting back the " + o.Parked + " parked so far and " + o.ReplacedName + "'s record");
                if (o.Replaced != null) VesselParking.RestoreSystem(o.Replaced, sc);
                sc.RestoreMaterialized(j.Group, j.ReplacedSystem, j.ReplacedOrder);
                j.Touched = false;
                Refuse(j, "Loading " + o.Name + " failed: a vessel in " + (o.ReplacedName ?? "the other system") + " could not be parked.");
                return;
            }
            if (j.Index >= (j.Flight ? j.ParkLive.Count : j.ParkProtos.Count)) ParkDone(j);
        }

        /// <summary>Every vessel parked: the bodies may change from the next step on.</summary>
        private static void ParkDone(Job j)
        {
            if (j.Outcome.Parked != j.Outcome.ExpectedToPark)
                Log.Warn("Load: parked " + j.Outcome.Parked + " of " + j.Outcome.ExpectedToPark + " (the others were gone meanwhile)");
            j.ParkLive.Clear();
            j.ParkProtos.Clear();
            FrameSafety.ClearStaleInverseRotation(j.Group);
            j.LooksHold = ScaledLooks.Hold(); // texture jobs start at the record frame: their allocations set off collections
            // One collider-guard rebuild for the whole system, at the Colliders step, as the one-frame apply does (Batch): a
            // rebuild costs 8-20 ms in the Tracking Station (measured 2026-12-06), so one a frame broke the budget. See
            // RebuildColliders for why the bodies' colliders stay safe until then.
            j.ColliderBatch = FarColliderGuard.Batch();
            SkinApplier.BeginSplit(j.Group, j.System);
            j.Step = Step.Slots;
        }

        private static void SlotStage(Job j)
        {
            SlotAssignment a = j.System.Bodies[j.SlotIndex];
            PoolSlot slot = PoolRegistry.Get(a.Slot);
            if (slot?.Body == null || slot.Definition.Group != j.Group)
                throw new InvalidOperationException("slot " + a.Slot + " <- " + a.Spec.Id + ": " +
                                                    (slot == null ? "no such slot" : slot.Definition.InternalName + " is not a live slot of group " + j.Group));
            BodyReskinner r = Reskinner();
            switch (j.SlotStage)
            {
                case 0:
                    j.Terrain.HandOver(slot);
                    j.Current = r.BeginApply(slot, a.Spec);
                    FarColliderGuard.Rebuild(); // the body may have been shown: rebuilt at this frame's end (Batch)
                    j.SlotStage = 1;
                    return;
                case 1:
                    r.ApplyScaledStage(j.Current);
                    j.SlotStage = 2;
                    return;
                default:
                    r.FinishApply(j.Current);
                    slot.CurrentId = a.Spec.Id;
                    j.Assigned.Add(a.Slot);
                    Log.Info("Skin [" + j.Why + "] " + slot.Definition.InternalName + " <- " + a.Spec.Id + " '" + a.Spec.DisplayName + "' R=" +
                             a.Spec.RadiusM.ToString("0") + " m GM=" + a.Spec.GravParameter.ToString("G6") + " in " +
                             j.Current.WorkMs.ToString("F0", CultureInfo.InvariantCulture) + " ms over three frames' stages");
                    j.Current = null;
                    j.SlotStage = 0;
                    j.SlotIndex++;
                    if (j.SlotIndex >= j.System.Bodies.Count) EnterHide(j);
                    return;
            }
        }

        private static void EnterHide(Job j)
        {
            // Children first, so no shown body orbits a hidden parent; this group only.
            IReadOnlyList<PoolSlot> own = PoolRegistry.SlotsOf(j.Group);
            for (int i = own.Count - 1; i >= 0; i--)
                if (!j.Assigned.Contains(own[i].Definition.Slot) && !own[i].IsParked) j.ToHide.Add(own[i]);
            j.Index = 0;
            j.Step = Step.Hide;
            if (j.ToHide.Count == 0) EnterSpheres(j);
        }

        private static void HideOne(Job j)
        {
            PoolSlot slot = j.ToHide[j.Index++];
            if (!slot.IsParked)
            {
                if (!SkinApplier.ParkOne(slot, j.Why)) throw new InvalidOperationException("hiding " + slot.Definition.InternalName + " failed");
                j.Hidden++;
            }
            if (j.Index >= j.ToHide.Count) EnterSpheres(j);
        }

        private static void EnterSpheres(Job j)
        {
            j.Index = 0;
            if (j.Flight)
                foreach (PoolSlot s in PoolRegistry.SlotsOf(j.Group))
                {
                    if (s.IsParked || s.Body == null) continue;
                    PQS pqs = s.Body.pqsController;
                    if (pqs != null && pqs.gameObject.activeInHierarchy) j.Spheres.Add(s);
                }
            j.Step = Step.Spheres;
            if (j.Spheres.Count == 0) SpheresDone(j);
        }

        /// <summary><c>PQS.ResetAndWait()</c> on one sphere of the group (as <see cref="InFlightReskin.ResetTerrain"/>, per sphere).</summary>
        private static void ResetOne(Job j)
        {
            PoolSlot s = j.Spheres[j.Index++];
            PQS pqs = s.Body != null ? s.Body.pqsController : null;
            if (pqs != null && pqs.gameObject.activeInHierarchy)
            {
                pqs.ResetAndWait();
                j.SphereNames.Add(s.Definition.InternalName);
            }
            if (j.Index >= j.Spheres.Count) SpheresDone(j);
        }

        private static void SpheresDone(Job j)
        {
            SystemLoader.LoadOutcome o = j.Outcome;
            if (j.Flight)
            {
                o.SpheresReset = j.SphereNames.Count;
                // The line InFlightReskin.ResetTerrain writes, so the tests read both paths alike.
                Log.Info("In-flight re-skin: ResetAndWait on group " + j.Group + "'s spheres: " +
                         (j.SphereNames.Count > 0 ? string.Join(", ", j.SphereNames.ToArray()) : "none"));
            }
            j.Step = Step.Colliders;
        }

        /// <summary>
        /// The collider guard's one rebuild for the whole system (a step of its own: 8-20 ms). Until now its <c>Rebuild</c>
        /// requests were held (<see cref="Job.ColliderBatch"/>). That is safe, M1-VERIFY: the guard's trackers already cover
        /// every slot body, hidden ones too (built from <c>FlightGlobals.Bodies</c> at its last rebuild), and hiding or showing
        /// a slot only switches GameObjects, never <c>Collider.enabled</c> (the reskinner's contract), so a shown body's
        /// colliders stay as the guard left them (disabled: 1e13 m out); its 4 Hz check keeps the scaled colliders by
        /// distance; and the apply makes no collider (only <c>PGRockMod</c> does, near a vessel on the ground).
        /// </summary>
        private static void RebuildColliders(Job j)
        {
            var sw = Stopwatch.StartNew();
            IDisposable batch = j.ColliderBatch;
            j.ColliderBatch = null;
            batch?.Dispose();
            j.MaxRebuildMs = Math.Max(j.MaxRebuildMs, sw.Elapsed.TotalMilliseconds);
            SystemLoader.LoadOutcome o = j.Outcome;
            GalaxyScenario sc = GalaxyScenario.Instance;
            j.ToRestore.AddRange(sc.Parked.Get(o.Star));
            o.ExpectedToRestore = j.ToRestore.Count;
            j.Index = 0;
            j.Step = Step.Restore;
            if (j.ToRestore.Count == 0) j.Step = Step.Record;
        }

        /// <summary>
        /// Restores one parked vessel of this system. A vessel that cannot come back stays parked (logged), as with
        /// <c>VesselParking.RestoreSystem</c>; that never fails the load.
        /// </summary>
        private static void RestoreOne(Job j)
        {
            SystemLoader.LoadOutcome o = j.Outcome;
            // In flight one a step (13-17 ms each); in the Tracking Station as many as fit in the budget (about 9 ms each), for the
            // reason ParkVessel gives.
            var sw = Stopwatch.StartNew();
            do
            {
                ConfigNode node = j.ToRestore[j.Index++];
                try
                {
                    if (VesselParking.Restore(node, GalaxyScenario.Instance) != null) o.Restored++;
                }
                catch (Exception e)
                {
                    Log.Error("Load: restoring " + VbidStamping.Label(node) + " threw; it stays parked: " + e);
                }
            } while (!j.Flight && j.Index < j.ToRestore.Count && sw.Elapsed.TotalMilliseconds < BudgetMs);
            if (j.Index < j.ToRestore.Count) return;
            if (o.Restored != o.ExpectedToRestore) Log.Error("Restored " + o.Restored + " of " + o.ExpectedToRestore + " parked vessels of " + o.Star);
            j.Step = Step.Record;
        }

        private static void Record(Job j)
        {
            GalaxyScenario.Instance.SetMaterialized(j.Group, j.System);
            j.Recorded = true;
            SkinApplier.EndSplit();
            ReleaseLooks(j);
            Log.Info("Skin [" + j.Why + "] system " + j.System.SystemId + " applied to " + j.System.Bodies.Count + " slots of group " + j.Group +
                     " in " + j.WorkMs.ToString("F0", CultureInfo.InvariantCulture) + " ms of work over " + j.Frames + " frames so far");
            j.Step = j.Flight ? Step.CommNet : Step.Done;
        }

        private static void CommNetReset(Job j)
        {
            try
            {
                j.CommNetReset = InFlightReskin.ResetCommNet();
            }
            catch (Exception e)
            {
                Log.Error("Load: the CommNet reset threw (the next scene builds the network again): " + e);
            }
            j.Step = Step.Done;
        }

        // ------------------------------------------------------------------ the end

        /// <summary>Before the park frame: nothing changed, the load just does not happen.</summary>
        private static void Refuse(Job j, string why)
        {
            j.Outcome.Error = why ?? "The load was refused.";
            j.FailedAt = j.Step;
            j.Step = Step.Failed;
        }

        /// <summary>A unit threw. After the park frame the group is rolled back (see the class summary).</summary>
        private static void Fail(Job j, Exception e)
        {
            SystemLoader.LoadOutcome o = j.Outcome;
            j.FailedAt = j.Step;
            Log.Error("Load: " + o.Name + " (" + o.Star + ") failed in its " + j.Step + " step (split load, slot " + j.SlotIndex + " of " + j.SlotsTotal +
                      ", stage " + (j.SlotStage + 1) + "): " + e);
            if (j.Touched && !j.Recorded) Rollback(j);
            else if (j.Recorded) Log.Error("Load: " + o.Name + " was already recorded in group " + j.Group + "; it stays loaded");
            if (!j.Recorded) o.Error = j.Touched ? "Loading " + o.Name + " failed; see the log." : "Loading " + o.Name + " failed before anything changed; see the log.";
            j.Step = j.Recorded ? Step.Done : Step.Failed;
        }

        /// <summary>
        /// Puts the group back to a state the save agrees with: vessels restored so far parked again, every slot of the group
        /// hidden and the group recorded empty (as <c>SkinApplier.Apply</c>'s own rollback); both systems' vessels wait in the
        /// save. The other group is not touched.
        /// </summary>
        private static void Rollback(Job j)
        {
            GalaxyScenario sc = GalaxyScenario.Instance;
            DropPrepared(j);
            try
            {
                int reparked = j.Flight ? VesselParking.ParkPoolVesselsInFlight(sc, FlightGlobals.ActiveVessel, j.Group, out _) : VesselParking.ParkPoolVessels(sc, j.Group);
                if (reparked > 0) Log.Warn("Load: " + reparked + " vessel(s) restored before the failure parked again");
                bool ok = SkinApplier.ParkGroup(sc, j.Group, j.Why + " rollback");
                Log.Error("Load: slot group " + j.Group + " hidden and recorded empty after the failed split load" + (ok ? "" : " (some slots failed to hide; see above)"));
            }
            catch (Exception e)
            {
                Log.Error("Load: the rollback of slot group " + j.Group + " threw: " + e);
            }
        }

        /// <summary>
        /// A scene change (or the game closing) in the middle: the job stops where it is. Nothing is rolled back: the scenario
        /// records the group empty from the park frame to the record frame, so the save the scene change wrote, and the next
        /// scene's pool check, agree on it (<c>SkinApplier.EnsureApplied</c> hides the half-applied group; vessels restored
        /// before are parked again by the vessel check). After the record frame the load counts as done.
        /// </summary>
        private static void Interrupt(Job j, string reason)
        {
            SystemLoader.LoadOutcome o = j.Outcome;
            if (j.Recorded)
            {
                Log.Warn("Load: " + o.Name + " was loaded; " + reason + " before the CommNet reset (the next scene builds the network)");
                j.Step = Step.Done;
            }
            else
            {
                j.FailedAt = j.Step;
                o.Error = "Loading " + o.Name + " stopped: " + reason + ".";
                Log.Warn("Load: split load of " + o.Name + " into slot group " + j.Group + " stopped in its " + j.Step + " step: " + reason +
                         (j.Touched ? "; the group is recorded empty, so the next scene hides it and both systems' vessels stay parked" : "; nothing had changed"));
                if (j.Touched) DropPrepared(j);
                j.Step = Step.Interrupted;
            }
            End(j);
        }

        private static void End(Job j)
        {
            SystemLoader.LoadOutcome o = j.Outcome;
            SkinApplier.EndSplit();
            ReleaseColliders(j);
            ReleaseLooks(j);
            Unlock();
            j.WallMs = j.Wall.Elapsed.TotalMilliseconds;
            j.EndFrame = Time.frameCount;
            j.Collections = GC.CollectionCount(0) - j.StartCollections;
            o.Ms = j.WorkMs;
            o.Frames = j.Frames;
            o.LongestWorkMs = j.MaxWorkMs;
            o.WallMs = j.WallMs;
            string split = "split over " + j.Frames + " frames (longest frame of work " + j.MaxWorkMs.ToString("F1", CultureInfo.InvariantCulture) + " ms at " +
                           (j.MaxWorkAt ?? "-") + ", wall " + j.WallMs.ToString("F0", CultureInfo.InvariantCulture) + " ms, terrain worker " +
                           j.TerrainWallMs.ToString("F0", CultureInfo.InvariantCulture) + " ms, longest collider rebuild " +
                           j.MaxRebuildMs.ToString("F1", CultureInfo.InvariantCulture) + " ms, " + j.Collections + " Mono collections (" +
                           j.CollectionsInWork + " in its work))";
            if (j.Step == Step.Done)
            {
                o.Error = null;
                if (j.Flight)
                    Log.Info("Load: " + o.Name + " (" + o.Star + ") loaded into slot group " + j.Group + " in flight in " + (long)j.WorkMs +
                             " ms; the vessel is in group " + SystemLoader.HereGroupForLoad() + "; was " + (o.Replaced?.ToString() ?? "none") + "; packed " +
                             o.Packed + ", parked " + o.Parked + " of " + o.ExpectedToPark + ", restored " + o.Restored + " of " + o.ExpectedToRestore + ", " +
                             o.SpheresReset + " spheres reset, CommNet reset " + j.CommNetReset +
                             (o.TargetsCleared != null ? ", cleared " + o.TargetsCleared : "") + "; " + split);
                else
                    Log.Info("Load: " + o.Name + " (" + o.Star + ") loaded into slot group " + j.Group + " in the Tracking Station in " + (long)j.WorkMs +
                             " ms (main thread, " + split + "); was " + (o.Replaced?.ToString() ?? "none") + "; parked " + o.Parked + " of " +
                             o.ExpectedToPark + ", restored " + o.Restored + " of " + o.ExpectedToRestore);
                SystemLoader.Notify(o);
            }
            else
                Log.Info("Load: " + o.Name + " (" + o.Star + ") not loaded into slot group " + j.Group + " (" + j.Step + " in its " + j.FailedAt + " step): " +
                         o.Error + "; parked " + o.Parked + " of " + o.ExpectedToPark + ", restored " + o.Restored + "; " + split);
            o.Pending = false;
            // The job stays as Last (dev readout): let go of what it held (terrain fields and scaled vertices, parked nodes,
            // the system when it was not recorded), so the leak watch sees them go.
            j.Terrain = null;
            j.Generating = null;
            j.Current = null;
            j.System = null;
            j.ToHide.Clear();
            j.Spheres.Clear();
            j.ToRestore.Clear();
            j.ParkLive.Clear();
            j.ParkProtos.Clear();
            j.ReplacedSystem = null;
            j.KeepFocus = null;
            Last = j;
            j.TailFrames = 1;
            tail = j;
            if (job == j) job = null;
        }

        private static void ReleaseColliders(Job j)
        {
            IDisposable batch = j.ColliderBatch;
            j.ColliderBatch = null;
            try { batch?.Dispose(); }
            catch (Exception e) { Log.Warn("Load: the collider guard's rebuild threw: " + e.Message); }
        }

        private static void ReleaseLooks(Job j)
        {
            IDisposable hold = j.LooksHold;
            j.LooksHold = null;
            try { hold?.Dispose(); }
            catch (Exception e) { Log.Warn("Load: starting the held texture jobs threw: " + e.Message); }
        }

        /// <summary>Forgets terrain handed to a slot whose apply did not finish (see <see cref="BodyReskinner.DropPrepared"/>).</summary>
        private static void DropPrepared(Job j)
        {
            if (!(SwapTransaction.Reskinner is BodyReskinner r) || j.System == null) return;
            foreach (SlotAssignment a in j.System.Bodies)
                if (!j.Assigned.Contains(a.Slot)) r.DropPrepared(PoolRegistry.Get(a.Slot));
        }

        private static BodyReskinner Reskinner() =>
            SwapTransaction.Reskinner as BodyReskinner ?? throw new InvalidOperationException("The re-skinner cannot apply a body in stages.");

        // ------------------------------------------------------------------ the group kept out of reach while half-applied

        /// <summary>
        /// While the group is half-applied: the map's focus and (flight) the vessel's target are kept off its bodies and vessels,
        /// as the park frame left them (map view and the Tracking Station would otherwise light, frame and measure from a
        /// half-built system).
        /// </summary>
        private static void KeepOff(Job j)
        {
            if (!j.Touched || j.Recorded) return;
            if (j.Flight)
            {
                Vessel active = FlightGlobals.ActiveVessel;
                if (active == null) return;
                string cleared = InFlightReskin.ClearPoolTargets(active, false, j.Group);
                if (cleared != null) Log.Info("Load: kept off slot group " + j.Group + " while it loads: " + cleared);
                return;
            }
            PlanetariumCamera cam = PlanetariumCamera.fetch;
            MapObject focus = cam != null ? cam.target : null;
            if (focus == null || !InGroup(focus, j.Group)) return;
            MapObject back = j.KeepFocus != null && !InGroup(j.KeepFocus, j.Group) ? j.KeepFocus : HomeFocus();
            if (back == null) return;
            cam.SetTarget(back);
            SayBusy();
        }

        private static bool InGroup(MapObject m, int group) =>
            m.celestialBody != null ? PoolRegistry.GroupOf(m.celestialBody) == group : m.vessel != null && VesselParking.InGroup(m.vessel, group);

        private static MapObject HomeFocus()
        {
            CelestialBody home = Planetarium.fetch != null ? Planetarium.fetch.Home : null;
            return home != null ? home.MapObject : null;
        }

        // ------------------------------------------------------------------ locks and the message

        private static void Lock(Job j)
        {
            // M1-VERIFY: the pause menu does not open while PAUSE is locked (PauseMenu.Update checks it; decompile), in flight and
            // in the Tracking Station; a TRACKINGSTATION_UI lock locks stock's Fly, Recover, Terminate and exit buttons
            // (SpaceTracking.onInputLocksModified -> lockUI).
            ControlTypes mask = ControlTypes.PAUSE;
            if (!j.Flight) mask |= ControlTypes.TRACKINGSTATION_UI;
            InputLockManager.SetControlLock(mask, LockId);
        }

        private static void Unlock() => InputLockManager.RemoveControlLock(LockId);

        /// <summary>The pause key while it is locked (it would do nothing without a word).</summary>
        private static void SayWhyOnKeys()
        {
            try
            {
                // ignoreInputLock: the binding's own lock mask may hold PAUSE, which this job locks. The galaxy map takes Escape
                // to close itself.
                if (GameSettings.PAUSE != null && GameSettings.PAUSE.GetKeyDown(true) && !GalaxyMap.GalaxyMapMode.IsOpen) SayBusy();
            }
            catch (Exception)
            {
                // The keys are only read for the message.
            }
        }

        /// <summary>Shows <see cref="BusyMessage"/> (at most every half second).</summary>
        internal static void SayBusy()
        {
            if (Time.unscaledTime - lastNoteAt < 0.5f) return;
            lastNoteAt = Time.unscaledTime;
            if (busyNote == null) busyNote = new ScreenMessage(BusyMessage, 3f, ScreenMessageStyle.UPPER_CENTER);
            ScreenMessages.RemoveMessage(busyNote);
            ScreenMessages.PostScreenMessage(busyNote);
        }

        /// <summary>A save or load refused because a split load runs (SplitLoadPatches): counted and said.</summary>
        internal static void Refused(string what)
        {
            if (job != null) job.SavesRefused++;
            Log.Info("Load: " + what + " refused while a split load runs");
            SayBusy();
        }

        /// <summary>A save written while a split load runs (by a path the locks do not cover): counted and logged, not refused.</summary>
        internal static void SavedDuring(string file)
        {
            Job j = job;
            if (j == null) return;
            j.SavesDuringJob++;
            Log.Warn("Load: '" + file + "' was saved during the split load of " + j.Outcome.Name + " (" + j.Step + " step); it holds slot group " +
                     j.Group + (j.Touched && !j.Recorded ? " empty and both systems' vessels parked" : " as it was before the load"));
        }
    }
}
