using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine.SceneManagement;

namespace ProceduralGalaxies.StockFixes
{
    /// <summary>
    /// Two stock leaks (KSP 1.12.5) that keep whole flight scenes alive, cleaned up at scene switches. Found 2026-12-05 while
    /// tracing the P4 trip leak (docs/looks-plan.md, "Mono heap size"; every vessel a trip restored stayed alive).
    /// <list type="bullet">
    /// <item><b>PartSet subscriptions.</b> Every <c>PartSet</c> constructor calls <c>HookEvents</c>, which subscribes to
    /// <c>GameEvents.onPartResourceFlowStateChange</c> and <c>onPartResourceFlowModeChange</c>; only its finalizer unsubscribes
    /// (Assembly-CSharp:PartSet.cs:88-150, 1588-1598). The subscription keeps the PartSet reachable, so the finalizer never
    /// runs: every PartSet stays alive for the session, and with it its vessel (<c>PartSet.vessel</c>) or its parts
    /// (<c>targetParts</c>). <c>Vessel.Load</c> and every resource-set rebuild make new ones (<c>Vessel.UpdateResourceSets</c>,
    /// <c>BuildCrossfeedPartSets</c>, Vessel.cs:4087, 10588-10750), so each flight scene leaves its loaded vessels behind,
    /// the traveller of a trip included. A leaked Vessel keeps its CommNet node (<c>Vessel.connection.Comm</c>), whose
    /// <c>Net</c> is that scene's network as it was when the scene ended: its node list, and through each node's callbacks
    /// (<c>CommNode.OnNetworkPreUpdate</c> → <c>CommNetVessel</c> → <c>vessel</c>) every vessel of the scene and its
    /// ProtoVessel. After a trip's reload that is every vessel the trip restored. In-flight re-skins without a reload leave
    /// nothing because the live network keeps running and drops its references to removed nodes. M1-VERIFY: this chain is
    /// read from the decompile and fits the census (per round of trips: 11 restored = 10 of L plus 1 of G, 2 parked = one
    /// per frozen departure network, through <c>Net.nodeLinkEnum</c>); the leak scan had not shown it because it did not
    /// walk the fields of collection subclasses, and <c>CommNode</c> is a Dictionary.
    /// <para>Fix: when a Space Center, Editor, Flight or Tracking Station scene unloads, remove the subscription of every
    /// PartSet whose owner is destroyed (its vessel, or all its parts), and suppress its finalizer: once collectible its
    /// finalizer would call <c>EventData.Remove</c> on the finalizer thread, on a list the main thread uses. KSP Community
    /// Fixes does the same in its MemoryLeaks patch (removing every PartSet subscriber at scene unload); with both installed
    /// the second sweep finds nothing.</para></item>
    /// <item><b>FlightDriver.FlightStateCache.</b> A static that holds the Game of the last flight start, the whole save
    /// (<c>Game.config</c>) and its flight state included. Stock clears it only when a flight started from a cached Game
    /// ends (FlightDriver.cs:1039-1062) and in the main menu (MainMenu.cs:242), so after a flight started from a file it
    /// stays for the rest of the session: the last flight's ProtoVessels, the ones an in-flight re-skin restored among them,
    /// survive the change to the Tracking Station. Fix: null it when the Space Center, Tracking Station, Editor or main
    /// menu loads. Only flight reads it (FlightDriver.Start, the reverts, ShipConstruction.AssembleForLaunch during flight
    /// start; StartAndFocusVessel(Game) sets it again right before loading flight). KSP Community Fixes does the same.</item>
    /// <item><b>FlightIntegrator.ActiveVesselFI.</b> A static the active vessel's integrator sets (FlightIntegrator.cs:1196)
    /// and nothing clears, so after a flight it holds the last active vessel and, through its CommNet node as above, that
    /// scene's network. Stock never reads it. Fix: null it at scene unload once its integrator is destroyed. KSP Community
    /// Fixes does the same from FlightIntegrator.OnDestroy.</item>
    /// <item><b>AlarmTypeManeuver subscriptions</b> (P4-1): every scene's alarm clock makes one, which subscribes to
    /// <c>onManeuverAdded</c> and <c>onManeuverRemoved</c> for good and keeps the last maneuver node's vessel, one old
    /// traveller per trip. Fix: <see cref="AlarmManeuverLeak.Sweep"/> at scene unload.</item>
    /// </list>
    /// </summary>
    internal static class SceneSwitchLeaks
    {
        /// <summary>Dev switches (POST /leak-fixes), to compare with and without each fix in one session.</summary>
        internal static bool SweepPartSets = true;
        internal static bool ClearFlightStateCache = true;
        internal static bool ClearActiveVesselFI = true;
        internal static bool SweepDeadHandlers = true;

        /// <summary>Dead GameEvents and TimingManager handlers removed so far (<see cref="DeadHandlerSweep"/>).</summary>
        internal static int DeadHandlersRemoved { get; private set; }

        /// <summary>PartSet subscriptions removed so far, and by the last sweep.</summary>
        internal static int PartSetsRemoved { get; private set; }
        internal static int LastSweepRemoved { get; private set; }
        internal static int LastSweepKept { get; private set; }

        private static bool registered;

        private static readonly AccessTools.FieldRef<PartSet, Vessel> SetVessel = AccessTools.FieldRefAccess<PartSet, Vessel>("vessel");
        private static readonly AccessTools.FieldRef<PartSet, ShipConstruct> SetShip = AccessTools.FieldRefAccess<PartSet, ShipConstruct>("ship");
        private static readonly AccessTools.FieldRef<PartSet, HashSet<Part>> SetParts = AccessTools.FieldRefAccess<PartSet, HashSet<Part>>("targetParts");

        /// <summary>Hooks Unity's scene events once (Bootstrap). Static handlers are fine here: these are Unity events, not GameEvents.</summary>
        internal static void Register()
        {
            if (registered) return;
            SceneManager.sceneUnloaded += OnSceneUnloaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            registered = true;
        }

        private static void OnSceneUnloaded(Scene scene)
        {
            // KSP's build indices are its GameScenes values (HighLogic.LoadScene loads (int)scene).
            GameScenes s = (GameScenes)scene.buildIndex;
            if (s != GameScenes.SPACECENTER && s != GameScenes.EDITOR && s != GameScenes.FLIGHT && s != GameScenes.TRACKSTATION) return;
            // M1-VERIFY: Unity raises sceneUnloaded after the scene's objects are destroyed (so their vessels and parts read
            // as null here) and before the next scene's vessels build PartSets. KSP's buffered load unloads the scene by
            // loading "loadingBuffer" first (HighLogic.bufferedLoad), which leaves a gap in any case.
            if (SweepPartSets) Sweep("unloaded " + s);
            if (ClearActiveVesselFI) ClearDeadFlightIntegrator();
            AlarmManeuverLeak.Sweep("unloaded " + s);
            if (SweepDeadHandlers)
            {
                (int ev, int tm) = DeadHandlerSweep.Run();
                DeadHandlersRemoved += ev + tm;
                if (ev + tm > 0) Log.Info("Dead handler sweep (unloaded " + s + "): removed " + ev + " GameEvents and " + tm + " TimingManager handlers of destroyed objects");
            }
        }

        /// <summary>Nulls FlightIntegrator.ActiveVesselFI when its integrator is destroyed. Returns true when it did.</summary>
        internal static bool ClearDeadFlightIntegrator()
        {
            FlightIntegrator fi = FlightIntegrator.ActiveVesselFI;
            if (ReferenceEquals(fi, null) || fi != null) return false; // none, or alive
            FlightIntegrator.ActiveVesselFI = null;
            return true;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            GameScenes s = (GameScenes)scene.buildIndex;
            if (!ClearFlightStateCache || FlightDriver.FlightStateCache == null) return;
            if (s != GameScenes.MAINMENU && s != GameScenes.SPACECENTER && s != GameScenes.TRACKSTATION && s != GameScenes.EDITOR) return;
            FlightDriver.FlightStateCache = null;
        }

        /// <summary>
        /// Removes the subscriptions of PartSets whose owner is destroyed. Safe at any time on the main thread (a PartSet of a
        /// live vessel or part is kept); the scene-unload call is the one that matters. Returns how many were removed.
        /// </summary>
        internal static int Sweep(string why)
        {
            int kept = 0, removed = 0;
            try
            {
                removed += Sweep(GameEvents.onPartResourceFlowStateChange, ref kept);
                removed += Sweep(GameEvents.onPartResourceFlowModeChange, ref kept);
            }
            catch (Exception e)
            {
                Log.Warn("PartSet leak sweep failed (" + why + "): " + e.Message);
            }
            PartSetsRemoved += removed;
            LastSweepRemoved = removed;
            LastSweepKept = kept;
            if (removed > 0) Log.Info("PartSet leak sweep (" + why + "): removed " + removed + " subscriptions of destroyed vessels' PartSets, kept " + kept);
            return removed;
        }

        private static int Sweep<T>(EventData<T> evt, ref int kept)
        {
            // EventData<T>.events is private: a List<EvtDelegate>, each with public fields evt and originator (= evt.Target),
            // Assembly-CSharp:EventData.cs. Read by reflection: the stripped reference assemblies have no publicizer.
            FieldInfo eventsField = typeof(EventData<T>).GetField("events", BindingFlags.Instance | BindingFlags.NonPublic);
            if (!(eventsField?.GetValue(evt) is IList list)) return 0;
            var dead = new List<EventData<T>.OnEvent>();
            foreach (object item in list)
            {
                if (item == null) continue;
                Type it = item.GetType();
                if (!(it.GetField("originator")?.GetValue(item) is PartSet set)) continue;
                if (!OwnerDestroyed(set))
                {
                    kept++;
                    continue;
                }
                if (it.GetField("evt")?.GetValue(item) is EventData<T>.OnEvent handler) dead.Add(handler);
                // Its finalizer would Remove from this list on the finalizer thread.
                GC.SuppressFinalize(set);
            }
            foreach (EventData<T>.OnEvent handler in dead) evt.Remove(handler);
            return dead.Count;
        }

        /// <summary>
        /// True when the PartSet's owner is gone: its vessel is destroyed, or every part it lists is. A set with no vessel and
        /// no parts is kept (it may still be filled).
        /// </summary>
        private static bool OwnerDestroyed(PartSet set)
        {
            Vessel v = SetVessel(set);
            if (!ReferenceEquals(v, null)) return v == null; // Unity's null: destroyed
            ShipConstruct ship = SetShip(set);
            if (ship != null) return AllDestroyed(ship.parts);
            HashSet<Part> parts = SetParts(set);
            return parts != null && AllDestroyed(parts);
        }

        private static bool AllDestroyed(IEnumerable<Part> parts)
        {
            if (parts == null) return false;
            bool any = false;
            foreach (Part p in parts)
            {
                if (ReferenceEquals(p, null)) continue;
                if (p != null) return false;
                any = true;
            }
            return any;
        }
    }
}
