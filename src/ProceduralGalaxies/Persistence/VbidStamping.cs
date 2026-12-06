using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Pool;
using UnityEngine;

namespace ProceduralGalaxies.Persistence
{
    /// <summary>
    /// Writes a stable body identity next to every vessel's <c>ORBIT/REF</c> index on save, and turns it back into the
    /// right <c>flightGlobalsIndex</c> on load (docs/research/03-persistence.md §2.2, §5). Unlike Kopernicus' IDENT hook,
    /// a miss is never silent: it is logged as an error, and pool vessels that cannot be confirmed against the save's
    /// slot map are parked by <see cref="Reconcile"/> instead of being left on whatever body now sits in the slot.
    /// <para>Keys written into <c>VESSEL/ORBIT</c>:</para>
    /// <list type="bullet">
    /// <item><c>PG_BODY = &lt;VBID&gt;</c> for a pool body, or <c>PG_BODY = stock/&lt;bodyName&gt;</c> for a stock body.</item>
    /// <item><c>PG_SLOT = &lt;slot number&gt;</c> for a pool body (the slot it was in when saved).</item>
    /// </list>
    /// A landed vessel has no separate body field in 1.12 saves: <c>lat/lon/alt</c> are relative to <c>ORBIT.REF</c>, and
    /// <c>landedAt</c> holds a site/biome string (research 03 §2.1), so stamping ORBIT covers landed vessels too.
    /// </summary>
    public static class VbidStamping
    {
        public const string KeyBody = "PG_BODY";
        public const string KeySlot = "PG_SLOT";
        public const string StockPrefix = "stock/";

        /// <summary>A pool vessel whose REF was resolved at ProtoVessel load and still has to be checked against the save's slot map.</summary>
        internal sealed class PendingCheck
        {
            public Guid Pid;
            public string Name;
            public Vbid Body;
            public int Slot;
        }

        private static readonly List<PendingCheck> pending = new List<PendingCheck>();

        // Kept as instances so Remove really removes them (research 03 quirk 11). Bound to a Sink object, not to the
        // static methods: KSP's EvtDelegate reads evt.Target.GetType(), so a static handler throws NullReferenceException
        // inside GameEvents.Add and nothing is subscribed (seen in the first M1 run).
        private static readonly Sink sink = new Sink();
        private static readonly EventData<GameEvents.FromToAction<ProtoVessel, ConfigNode>>.OnEvent saveHandler = sink.OnSave;
        private static readonly EventData<GameEvents.FromToAction<ProtoVessel, ConfigNode>>.OnEvent loadHandler = sink.OnLoad;

        private sealed class Sink
        {
            public void OnSave(GameEvents.FromToAction<ProtoVessel, ConfigNode> data) => OnProtoVesselSave(data);
            public void OnLoad(GameEvents.FromToAction<ProtoVessel, ConfigNode> data) => OnProtoVesselLoad(data);
        }
        private static bool registered;

        /// <summary>The stamp each vessel was built with (from the ProtoVessel constructor's node), by vessel pid.</summary>
        private static readonly Dictionary<Guid, LoadedStamp> loadedStamps = new Dictionary<Guid, LoadedStamp>();

        private struct LoadedStamp
        {
            public string Body;
            public int Slot;
        }

        /// <summary>The Game whose Save is running (set by <see cref="VbidStamping_GameSave"/>), or null outside Game.Save.</summary>
        internal static Game SavingGame;

        /// <summary>
        /// Above 0 while a game's flight state is built from its save (<see cref="VbidStamping_FlightStateLoad"/>): every
        /// ProtoVessel of a game load is made there. Outside it a ProtoVessel is built in scene (a restore, a mod's stored node).
        /// </summary>
        internal static int LoadingFlightState;

        public static void Register()
        {
            if (registered) return;
            GameEvents.onProtoVesselSave.Add(saveHandler);
            GameEvents.onProtoVesselLoad.Add(loadHandler);
            registered = true;
            Log.Info("VBID stamping registered on onProtoVesselSave/onProtoVesselLoad");
        }

        public static void Unregister()
        {
            if (!registered) return;
            GameEvents.onProtoVesselSave.Remove(saveHandler);
            GameEvents.onProtoVesselLoad.Remove(loadHandler);
            registered = false;
        }

        internal static int PendingCount => pending.Count;

        /// <summary>Drops queued checks without acting on them (save with an incompatible pool layout).</summary>
        internal static void DiscardPending() => pending.Clear();

        // ------------------------------------------------------------------ save

        private static void OnProtoVesselSave(GameEvents.FromToAction<ProtoVessel, ConfigNode> data)
        {
            try
            {
                // Verified in M1: data.to is the VESSEL node and holds ORBIT when this fires (the stamps appear in saves).
                if (data.to == null) return;
                ConfigNode orbit = data.to.GetNode("ORBIT");
                string label = Label(data.to);
                if (orbit == null)
                {
                    Log.Error("Vessel " + label + " saved without an ORBIT node; body identity not stamped");
                    return;
                }
                int refIndex = data.from?.orbitSnapShot != null ? data.from.orbitSnapShot.ReferenceBodyIndex : ReadRef(orbit);
                Guid pid = data.from != null ? data.from.vesselID : ReadPid(data.to);
                Stamp(orbit, refIndex, label, pid, PoolShowsSavingGame());
            }
            catch (Exception e)
            {
                Log.Error("onProtoVesselSave stamping failed: " + e);
            }
        }

        /// <summary>
        /// True when the pool's live skin belongs to the game being saved. Outside Game.Save (vessel parking, other mods
        /// backing up a live vessel) the caller is in-scene code, so the live scenario's pool counts.
        /// </summary>
        private static bool PoolShowsSavingGame()
        {
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc == null) return false;
            return SavingGame == null || ReferenceEquals(sc.LoadedFor, SavingGame);
        }

        /// <summary>Writes PG_BODY/PG_SLOT for the body at <paramref name="refIndex"/>. Returns the stamped identity, or null.</summary>
        public static string Stamp(ConfigNode orbit, int refIndex, string label) => Stamp(orbit, refIndex, label, Guid.Empty, true);

        /// <summary>
        /// As <see cref="Stamp(ConfigNode, int, string)"/>. When <paramref name="poolIsThisGame"/> is false (the pool shows
        /// another save's system, or nothing yet), or the slot is hidden, a pool vessel keeps the stamp it was loaded with,
        /// if that stamp names the same slot: the live pool says nothing about this vessel's body then.
        /// </summary>
        internal static string Stamp(ConfigNode orbit, int refIndex, string label, Guid pid, bool poolIsThisGame)
        {
            CelestialBody body = BodyAt(refIndex);
            if (body == null)
            {
                Log.Error("Vessel " + label + " has ORBIT.REF = " + refIndex + ", which is not a body index (" +
                          (FlightGlobals.Bodies?.Count ?? 0) + " bodies); not stamped");
                return null;
            }

            PoolSlot slot = PoolRegistry.Find(body);
            if (slot == null)
            {
                string id = StockPrefix + body.bodyName;
                orbit.SetValue(KeyBody, id, true);
                orbit.RemoveValue(KeySlot);
                return id;
            }

            orbit.SetValue(KeySlot, slot.Definition.Slot.ToString(CultureInfo.InvariantCulture), true);
            if (!poolIsThisGame || slot.CurrentId == null)
            {
                if (pid != Guid.Empty && loadedStamps.TryGetValue(pid, out LoadedStamp kept) && kept.Slot == slot.Definition.Slot &&
                    kept.Body != null)
                {
                    orbit.SetValue(KeyBody, kept.Body, true);
                    return kept.Body;
                }
            }
            if (!poolIsThisGame)
            {
                // Never take the identity from a pool that shows another game: a missing stamp parks the vessel on load,
                // a wrong one re-homes it onto the wrong body.
                orbit.RemoveValue(KeyBody);
                Log.Error("Vessel " + label + " in slot " + slot.Definition.InternalName + " was saved before its game's pool was loaded, " +
                          "and no stamp was kept from its load. Saved with PG_SLOT only; it will be parked on load.");
                return null;
            }
            if (slot.CurrentId == null)
            {
                // A vessel around a hidden slot should be impossible (slots are parked only after their vessels are).
                orbit.RemoveValue(KeyBody);
                Log.Error("Vessel " + label + " references pool slot " + slot.Definition.InternalName +
                          ", which is parked (shows no virtual body). Saved with PG_SLOT only; it will be parked on load.");
                return null;
            }

            string vbid = slot.CurrentId.ToString();
            orbit.SetValue(KeyBody, vbid, true);
            return vbid;
        }

        // ------------------------------------------------------------------ load

        private static void OnProtoVesselLoad(GameEvents.FromToAction<ProtoVessel, ConfigNode> data)
        {
            try
            {
                if (data.to == null) return;
                ConfigNode orbit = data.to.GetNode("ORBIT");
                if (orbit == null) return;
                RememberLoadedStamp(data.to, orbit);
                int resolved = Resolve(data.to, orbit, true);
                if (resolved < 0) return;

                orbit.SetValue("REF", resolved.ToString(CultureInfo.InvariantCulture), true);
                // Verified in M1: the event fires at the start of the constructor, before ORBIT is read, so the node edit takes
                // effect; the snapshot write covers callers that fire it after construction.
                if (data.from?.orbitSnapShot != null) data.from.orbitSnapShot.ReferenceBodyIndex = resolved;
            }
            catch (Exception e)
            {
                Log.Error("onProtoVesselLoad resolve failed: " + e);
            }
        }

        /// <summary>
        /// Resolves a VESSEL node's stamped body to a flightGlobalsIndex. Returns -1 when there is no stamp (vanilla save)
        /// or nothing sensible can be set; every miss is logged as an error. With <paramref name="track"/>, pool
        /// vessels are queued for <see cref="Reconcile"/>.
        /// </summary>
        internal static int Resolve(ConfigNode vessel, ConfigNode orbit, bool track)
        {
            string label = Label(vessel);
            string id = orbit.GetValue(KeyBody);
            string slotText = orbit.GetValue(KeySlot);
            int currentRef = ReadRef(orbit);

            if (id == null && slotText == null)
            {
                // Unstamped: a vanilla save, or a vessel another mod built from a node. Fine unless it points into the pool.
                CelestialBody b = BodyAt(currentRef);
                if (b != null && PoolRegistry.IsPoolBody(b))
                    Log.Error("Vessel " + label + " points at pool slot " + b.bodyName + " (REF " + currentRef +
                              ") but carries no PG_BODY stamp; its body cannot be confirmed");
                return -1;
            }

            if (id != null && id.StartsWith(StockPrefix, StringComparison.Ordinal))
            {
                string name = id.Substring(StockPrefix.Length);
                CelestialBody stock = FindStock(name);
                if (stock == null)
                {
                    Log.Error("Vessel " + label + " orbits stock body '" + name + "', which does not exist. REF " + currentRef +
                              " left unchanged; do not fly this vessel before checking the save.");
                    return -1;
                }
                if (stock.flightGlobalsIndex != currentRef)
                    Log.Warn("Vessel " + label + ": REF " + currentRef + " re-pointed to " + name + " (" + stock.flightGlobalsIndex + ")");
                return stock.flightGlobalsIndex;
            }

            Guid pid = ReadPid(vessel);
            int savedSlot = -1;
            if (slotText != null) int.TryParse(slotText, NumberStyles.None, CultureInfo.InvariantCulture, out savedSlot);

            if (id == null || !Vbid.TryParse(id, out Vbid vbid))
            {
                Log.Error("Vessel " + label + " has an unreadable body stamp '" + (id ?? "<none>") + "' (slot " + savedSlot +
                          "); it will be parked when the save's slot map is checked");
                if (track) pending.Add(new PendingCheck { Pid = pid, Name = label, Body = null, Slot = savedSlot });
                return -1;
            }

            // While a game loads: 1) the slot it was saved in (provisional until Reconcile, which checks it against the save's
            // own slot map once the save's skins are applied); 2) without a usable saved slot, the slot showing this VBID right
            // now. The saved slot comes first because of the double pool: one system can sit in group 0 in one save and in group
            // 1 in another, and while a save's vessels load the live pool still shows the previous save's skins, so "the slot
            // showing it now" can be in the wrong group.
            // In scene (double pool step 4: loads move systems between groups within a session) the live pool is this game's,
            // so the slot showing the VBID now comes first, and the saved slot only without one: a ProtoVessel built from an
            // older node (a mod storing vessel nodes) then follows its system into the group that shows it now.
            // With one group the two always agree: a save stamps the slot its skin uses.
            PoolSlot saved = savedSlot >= 0 ? PoolRegistry.Get(savedSlot) : null;
            PoolSlot showing = PoolRegistry.FindShowing(vbid);
            PoolSlot slot = LoadingFlightState > 0 ? (saved?.Body != null ? saved : showing) : (showing?.Body != null ? showing : saved);
            if (slot?.Body == null)
            {
                Log.Error("Vessel " + label + " orbits " + vbid + " but no pool slot can hold it (saved slot " + savedSlot +
                          ", pool ready: " + PoolRegistry.IsReady + "). REF " + currentRef + " left unchanged; it will be parked.");
                if (track) pending.Add(new PendingCheck { Pid = pid, Name = label, Body = vbid, Slot = savedSlot });
                return -1;
            }

            if (track) pending.Add(new PendingCheck { Pid = pid, Name = label, Body = vbid, Slot = slot.Definition.Slot });
            return slot.Body.flightGlobalsIndex;
        }

        /// <summary>
        /// Parks every pool vessel resolved since the last check by its stamped body, whatever slot it names: used when a
        /// save's pool layout is incompatible, so slot numbers no longer mean the same bodies. A vessel without a usable
        /// stamp (saves from before stamping) cannot be parked and is reported.
        /// </summary>
        internal static void ParkAllPending(GalaxyScenario scenario)
        {
            var checks = new List<PendingCheck>(pending);
            pending.Clear();
            // A vessel is resolved more than once while a game loads (its ProtoVessel, then again), so it was queued and
            // counted twice ("20 confirmed" for 10 vessels). Keep its last check only.
            var seen = new HashSet<Guid>();
            for (int i = checks.Count - 1; i >= 0; i--)
                if (!seen.Add(checks[i].Pid)) checks.RemoveAt(i);
            FlightState state = HighLogic.CurrentGame?.flightState;
            if (state == null) return;
            int parked = 0, lost = 0;
            foreach (PendingCheck c in checks)
            {
                ProtoVessel pv = state.protoVessels.Find(v => v.vesselID == c.Pid);
                if (pv == null) continue;
                if (c.Body != null && VesselParking.Park(pv, scenario, c.Body) != null) parked++;
                else
                {
                    lost++;
                    Log.Error("Vessel " + c.Name + " in an old pool slot has no usable body stamp; it stays in the flight state with REF " +
                              (pv.orbitSnapShot?.ReferenceBodyIndex ?? -1) + ". Check it before flying.");
                }
            }
            Log.Info("Pool layout migration: " + parked + " vessel(s) parked, " + lost + " without a stamp");
        }

        /// <summary>Drops the pending check for a vessel whose REF was set explicitly (vessel restore).</summary>
        internal static void Forget(Guid pid) => pending.RemoveAll(p => p.Pid == pid);

        /// <summary>The last <see cref="Reconcile"/> that checked vessels: confirmed per slot group, and parked (dev readout).</summary>
        internal static int[] LastConfirmedByGroup { get; private set; } = new int[0];
        internal static int LastParked { get; private set; }
        internal static double LastCheckUt { get; private set; } = double.NaN;

        /// <summary>
        /// Checks every pool vessel resolved since the last call against the save's slot map (each slot against its own
        /// group's map), after the scenario has re-applied the stored skins. Vessels whose body is not where the save says
        /// are parked (with an error), never left on the wrong body. Entries for vessels not in the current game (save
        /// previews) are discarded.
        /// </summary>
        internal static void Reconcile(GalaxyScenario scenario)
        {
            if (pending.Count == 0) return;
            var checks = new List<PendingCheck>(pending);
            pending.Clear();
            // A vessel is resolved more than once while a game loads (its ProtoVessel, then again), so it was queued and
            // counted twice ("20 confirmed" for 10 vessels). Keep its last check only.
            var seen = new HashSet<Guid>();
            for (int i = checks.Count - 1; i >= 0; i--)
                if (!seen.Add(checks[i].Pid)) checks.RemoveAt(i);

            FlightState state = HighLogic.CurrentGame?.flightState;
            if (state == null) return;

            int ok = 0, parked = 0;
            var byGroup = new int[PoolRegistry.GroupCount];
            foreach (PendingCheck c in checks)
            {
                ProtoVessel pv = state.protoVessels.Find(v => v.vesselID == c.Pid);
                if (pv == null) continue;

                Vbid expected = scenario.SlotVbid(c.Slot);
                PoolSlot slot = PoolRegistry.Get(c.Slot);
                bool match = c.Body != null && c.Body.Equals(expected) && slot?.Body != null &&
                             c.Body.Equals(slot.CurrentId) && pv.orbitSnapShot != null &&
                             pv.orbitSnapShot.ReferenceBodyIndex == slot.Body.flightGlobalsIndex;
                if (match)
                {
                    ok++;
                    int g = slot.Definition.Group;
                    if (g >= 0 && g < byGroup.Length) byGroup[g]++;
                    continue;
                }

                Log.Error("Vessel " + c.Name + " expected " + (c.Body?.ToString() ?? "<unknown>") + " in slot " + c.Slot +
                          ", but the save's slot map shows " + (expected?.ToString() ?? "<parked>") + ". Parking it instead of re-homing it.");
                if (c.Body != null && VesselParking.Park(pv, scenario, c.Body) != null) parked++;
                else Log.Error("Vessel " + c.Name + " could not be parked (no usable body identity); left in flight state with REF " +
                               (pv.orbitSnapShot?.ReferenceBodyIndex ?? -1));
            }
            Log.Info("Pool vessel check: " + ok + " confirmed, " + parked + " parked" +
                     (byGroup.Length > 1 ? " (confirmed by group: " + string.Join(", ", Array.ConvertAll(byGroup, n => n.ToString())) + ")" : ""));
            LastConfirmedByGroup = byGroup;
            LastParked = parked;
            LastCheckUt = Planetarium.fetch != null ? Planetarium.GetUniversalTime() : double.NaN;
        }

        /// <summary>Keeps the pool stamp a VESSEL node was built with, so saves made before the pool shows this game keep it.</summary>
        private static void RememberLoadedStamp(ConfigNode vessel, ConfigNode orbit)
        {
            Guid pid = ReadPid(vessel);
            if (pid == Guid.Empty) return;
            string body = orbit.GetValue(KeyBody);
            string slotText = orbit.GetValue(KeySlot);
            if (body == null || slotText == null || body.StartsWith(StockPrefix, StringComparison.Ordinal) ||
                !int.TryParse(slotText, NumberStyles.None, CultureInfo.InvariantCulture, out int slot))
            {
                loadedStamps.Remove(pid);
                return;
            }
            loadedStamps[pid] = new LoadedStamp { Body = body, Slot = slot };
        }

        // ------------------------------------------------------------------ helpers

        internal static CelestialBody BodyAt(int index)
        {
            List<CelestialBody> bodies = FlightGlobals.Bodies;
            if (bodies == null) return null;
            if (index >= 0 && index < bodies.Count && bodies[index] != null && bodies[index].flightGlobalsIndex == index)
                return bodies[index];
            foreach (CelestialBody b in bodies)
                if (b != null && b.flightGlobalsIndex == index) return b;
            return null;
        }

        private static CelestialBody FindStock(string bodyName)
        {
            List<CelestialBody> bodies = FlightGlobals.Bodies;
            if (bodies == null) return null;
            foreach (CelestialBody b in bodies)
                if (b != null && b.bodyName == bodyName && !PoolRegistry.IsPoolBody(b)) return b;
            return null;
        }

        internal static int ReadRef(ConfigNode orbit)
        {
            string text = orbit?.GetValue("REF");
            return text != null && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int r) ? r : -1;
        }

        internal static Guid ReadPid(ConfigNode vessel)
        {
            string text = vessel?.GetValue("pid");
            if (text == null) return Guid.Empty;
            try
            {
                return new Guid(text);
            }
            catch (FormatException)
            {
                return Guid.Empty;
            }
        }

        internal static string Label(ConfigNode vessel) =>
            "'" + (vessel?.GetValue("name") ?? "?") + "' (pid " + (vessel?.GetValue("pid") ?? "?") + ")";

        /// <summary>The star VBID (system id) of any body VBID.</summary>
        public static Vbid SystemOf(Vbid body) => body == null ? null : new Vbid(body.Seed, body.Sector, body.StarIndex);
    }

    /// <summary>Registers the stamping hooks once, before the main menu can load a save.</summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class VbidStampingAddon : MonoBehaviour
    {
        private void Awake()
        {
            DontDestroyOnLoad(gameObject);
            VbidStamping.Register();
        }

        private void OnDestroy() => VbidStamping.Unregister();
    }

    /// <summary>
    /// Records which Game is being saved, so <see cref="VbidStamping"/> knows whether the pool's live skin is that game's.
    /// Game.Save(ConfigNode) is the one path every save takes (GamePersistence.SaveGame, GameBackup).
    /// </summary>
    [HarmonyPatch(typeof(Game), nameof(Game.Save), typeof(ConfigNode))]
    internal static class VbidStamping_GameSave
    {
        private static void Prefix(Game __instance, out Game __state)
        {
            __state = VbidStamping.SavingGame;
            VbidStamping.SavingGame = __instance;
        }

        private static void Finalizer(Game __state) => VbidStamping.SavingGame = __state;
    }

    /// <summary>
    /// Marks the building of a game's flight state from its save (decompile: <c>FlightState(ConfigNode, Game)</c> makes every
    /// ProtoVessel of <c>Game</c>'s load, FlightState.cs:421), so <see cref="VbidStamping.Resolve"/> knows the live pool may
    /// still show another save's skins (<see cref="VbidStamping.LoadingFlightState"/>).
    /// M1-VERIFY: the constructor patch applies on KSP's Harmony and Mono (no constructor is patched elsewhere in this mod),
    /// and a quickload, a scene change through the persistent save and the main menu's load all pass through it (the
    /// "Pool vessel check" after each should confirm every vessel, as before).
    /// </summary>
    [HarmonyPatch(typeof(FlightState), MethodType.Constructor, typeof(ConfigNode), typeof(Game))]
    internal static class VbidStamping_FlightStateLoad
    {
        private static void Prefix() => VbidStamping.LoadingFlightState++;

        private static void Finalizer() => VbidStamping.LoadingFlightState--;
    }
}
