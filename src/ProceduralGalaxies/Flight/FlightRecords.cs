using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Flight;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Pool;
using UnityEngine;

namespace ProceduralGalaxies.Flight
{
    /// <summary>
    /// The save's flight records (docs/flying-plan.md FD8): which vessel flies to which star. Written by "Point at target"
    /// (and step 5's drive card); saved in <see cref="GalaxyScenario"/> as <c>FLIGHTS { FLIGHT { ... } }</c>; cleared when the
    /// vessel reaches the star's system, is recovered or is destroyed. A record keeps the star's system: loading another
    /// system into its group warns (and is never refused), and the approach guard loads it again when the ship gets near.
    /// Main thread.
    /// </summary>
    internal static class FlightRecords
    {
        internal const string NodeName = "FLIGHTS";
        private const string RecordNode = "FLIGHT";

        private static readonly FlightRecordBook book = new FlightRecordBook();

        internal static FlightRecordBook Book => book;

        /// <summary>Raised when a record is written or removed (the Travel tab and the guard listen).</summary>
        internal static event Action Changed;

        /// <summary>The last records removed and why (dev readout).</summary>
        internal static readonly List<string> Cleared = new List<string>();

        internal static string Key(Guid id) => id.ToString("N");

        internal static FlightRecord For(Vessel v) => v == null ? null : book.For(Key(v.id));

        internal static FlightRecord For(Guid id) => book.For(Key(id));

        /// <summary>Records that <paramref name="v"/> flies to <paramref name="star"/> (one record per vessel; a new one replaces it).</summary>
        internal static FlightRecord Point(Vessel v, Vbid star, string source, string drive = null)
        {
            if (v == null || star == null) return null;
            FlightRecord old = For(v);
            string keepDrive = drive ?? (old != null && old.Star.Equals(star) ? old.Drive : null);
            var r = new FlightRecord(Key(v.id), ShownName(v), star, Planetarium.GetUniversalTime(), double.NaN, source, keepDrive);
            book.Set(r);
            Log.Info("Flight records: '" + r.VesselName + "' flies to " + StarPlaces.NameOf(star) + " (" + star + ", " + source + ")" +
                     (old != null && !old.Star.Equals(star) ? "; was " + old.Star : ""));
            Changed?.Invoke();
            return r;
        }

        /// <summary>The drive state kept with <paramref name="v"/>'s record (FD13 adapters and the dev drive); false without a record.</summary>
        internal static bool SetDrive(Vessel v, string drive)
        {
            FlightRecord r = For(v);
            if (r == null) return false;
            if (r.Drive == drive) return true;
            book.Set(r.WithDrive(drive));
            Changed?.Invoke();
            return true;
        }

        internal static FlightRecord Remove(Guid id, string why)
        {
            FlightRecord r = book.Remove(Key(id));
            if (r != null) Removed(r, why);
            return r;
        }

        private static void Removed(FlightRecord r, string why)
        {
            string line = "'" + r.VesselName + "' to " + r.Star + ": " + why;
            Cleared.Add(line);
            if (Cleared.Count > 20) Cleared.RemoveAt(0);
            Log.Info("Flight records: cleared " + line);
            Changed?.Invoke();
        }

        /// <summary>The shown names of the vessels flying to <paramref name="system"/>, except <paramref name="except"/>.</summary>
        internal static List<string> ShipsKeeping(Vbid system, Guid except = default)
        {
            var names = new List<string>();
            if (system == null) return names;
            foreach (FlightRecord r in book.KeptBy(system, except == Guid.Empty ? null : Key(except)))
                names.Add(r.VesselName);
            return names;
        }

        /// <summary>FD8: the warning for a load that takes the place of <paramref name="system"/>, or null when no ship flies there.</summary>
        internal static string KeptWarning(Vbid system, Guid except = default) =>
            FlightText.KeptWarning(ShipsKeeping(system, except), StarPlaces.NameOf(system));

        /// <summary>True when a flight record keeps <paramref name="system"/> (other than <paramref name="except"/>'s).</summary>
        internal static bool Keeps(Vbid system, Guid except = default) =>
            system != null && book.KeptBy(system, except == Guid.Empty ? null : Key(except)).Count > 0;

        /// <summary>
        /// Drops records whose vessel is gone from the game (recovered, destroyed or merged by docking while we did not see
        /// it). Run when a scene is ready, so the flight state and the live vessels agree.
        /// </summary>
        internal static void Prune(string why)
        {
            if (book.Count == 0) return;
            var alive = new HashSet<string>();
            List<ProtoVessel> protos = HighLogic.CurrentGame?.flightState?.protoVessels;
            if (protos != null) foreach (ProtoVessel pv in protos) if (pv != null) alive.Add(Key(pv.vesselID));
            if (FlightGlobals.Vessels != null) foreach (Vessel v in FlightGlobals.Vessels) if (v != null) alive.Add(Key(v.id));
            if (alive.Count == 0) return; // nothing known yet: keep everything
            foreach (FlightRecord r in book.Prune(alive.Contains)) Removed(r, "vessel gone (" + why + ")");
        }

        internal static void Load(ConfigNode scenario)
        {
            book.Clear();
            ConfigNode node = scenario?.GetNode(NodeName);
            if (node == null) return;
            int bad = 0;
            foreach (ConfigNode n in node.GetNodes(RecordNode))
            {
                var values = new List<KeyValuePair<string, string>>();
                foreach (ConfigNode.Value v in n.values) values.Add(new KeyValuePair<string, string>(v.name, v.value));
                if (FlightRecord.TryRead(values, out FlightRecord r)) book.Set(r);
                else bad++;
            }
            if (bad > 0) Log.Warn("Flight records: " + bad + " unreadable record(s) skipped.");
            if (book.Count > 0) Log.Info("Flight records: " + book.Count + " loaded.");
            Changed?.Invoke();
        }

        internal static void Save(ConfigNode scenario)
        {
            if (book.Count == 0) return;
            ConfigNode node = scenario.AddNode(NodeName);
            foreach (FlightRecord r in book.All)
            {
                ConfigNode n = node.AddNode(RecordNode);
                foreach (KeyValuePair<string, string> kv in r.ToValues()) n.AddValue(kv.Key, kv.Value);
            }
        }

        /// <summary>A vessel's shown name (stock craft names are #autoLOC tags).</summary>
        internal static string ShownName(Vessel v) => v == null ? "" : KSP.Localization.Localizer.Format(v.vesselName);

        /// <summary>FD7 arrival: clears <paramref name="v"/>'s record when it is in its star's system now; true when it did.</summary>
        internal static bool ClearIfArrived(Vessel v, string why)
        {
            FlightRecord r = For(v);
            if (r == null || !StarPlaces.InSystemOf(v, r.Star)) return false;
            Remove(v.id, "arrived (" + why + ")");
            return true;
        }
    }

    /// <summary>
    /// Keeps the flight records in step with the game: arrival (SOI entry into the star's system, or a flight starting
    /// there), recovery, destruction, renames, and the prune when a scene is ready. Instance handlers (CLAUDE.md).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class FlightRecordKeeper : MonoBehaviour
    {
        private void Awake()
        {
            DontDestroyOnLoad(gameObject);
            GameEvents.onVesselSOIChanged.Add(OnSoi);
            GameEvents.onVesselRecovered.Add(OnRecovered);
            GameEvents.onVesselTerminated.Add(OnTerminated);
            GameEvents.onVesselWillDestroy.Add(OnWillDestroy);
            GameEvents.onVesselRename.Add(OnRename);
            GameEvents.onLevelWasLoadedGUIReady.Add(OnScene);
            GameEvents.onFlightReady.Add(OnFlightReady);
        }

        private void OnDestroy()
        {
            GameEvents.onVesselSOIChanged.Remove(OnSoi);
            GameEvents.onVesselRecovered.Remove(OnRecovered);
            GameEvents.onVesselTerminated.Remove(OnTerminated);
            GameEvents.onVesselWillDestroy.Remove(OnWillDestroy);
            GameEvents.onVesselRename.Remove(OnRename);
            GameEvents.onLevelWasLoadedGUIReady.Remove(OnScene);
            GameEvents.onFlightReady.Remove(OnFlightReady);
        }

        private void OnSoi(GameEvents.HostedFromToAction<Vessel, CelestialBody> e)
        {
            if (e.host != null) FlightRecords.ClearIfArrived(e.host, "entered " + e.to?.bodyName);
        }

        private void OnRecovered(ProtoVessel pv, bool quick)
        {
            if (pv != null) FlightRecords.Remove(pv.vesselID, "recovered");
        }

        private void OnTerminated(ProtoVessel pv)
        {
            if (pv != null) FlightRecords.Remove(pv.vesselID, "terminated");
        }

        /// <summary>
        /// A vessel destroyed in flight (crashed). Scene changes destroy every Vessel too, so only a dead one counts; anything
        /// missed (a docking merge) goes at the next prune.
        /// </summary>
        private void OnWillDestroy(Vessel v)
        {
            // M1-VERIFY: Vessel.Die sets state DEAD before onVesselWillDestroy; a scene change destroys vessels without it.
            if (v == null || !HighLogic.LoadedSceneIsFlight || v.state != Vessel.State.DEAD || FlightRecords.For(v) == null) return;
            FlightRecords.Remove(v.id, "destroyed");
        }

        private void OnRename(GameEvents.HostedFromToAction<Vessel, string> e)
        {
            FlightRecord r = FlightRecords.For(e.host);
            if (r != null) FlightRecords.Book.Set(r.WithName(FlightRecords.ShownName(e.host)));
        }

        private void OnScene(GameScenes scene)
        {
            if (scene == GameScenes.FLIGHT || scene == GameScenes.TRACKSTATION || scene == GameScenes.SPACECENTER)
                FlightRecords.Prune(scene.ToString());
        }

        private void OnFlightReady()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v != null) FlightRecords.ClearIfArrived(v, "flight start");
        }
    }
}
