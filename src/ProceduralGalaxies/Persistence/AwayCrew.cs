using System.Collections.Generic;
using HarmonyLib;

namespace ProceduralGalaxies.Persistence
{
    /// <summary>
    /// Kerbals aboard parked vessels ("away crew", 00-SUMMARY P4, research 03 §6) stay <c>Assigned</c>.
    /// <para>
    /// Stock's <c>KerbalRoster.ValidateAssignments</c>, run by every <c>Game.Updated()</c> (each save, F5, flight start),
    /// marks an Assigned kerbal who is in no flightState vessel as Missing with a 2000 s respawn timer.
    /// <c>ProtoCrewMember.CheckRespawnTimer</c> (scene load, Astronaut Complex, editor auto-crew) then makes them Available
    /// while they are still aboard the parked vessel, so they can fly another ship and exist twice once it is restored;
    /// with respawn off it kills them instead. The first M1 run showed the respawn. The postfix below puts away crew back to
    /// Assigned after every validation, so they are never Missing and the respawn timer never applies.
    /// </para>
    /// <para>
    /// The Astronaut Complex lists Assigned crew from flightState vessels, so away crew are counted on its Assigned tab but
    /// not listed. Without the mod, stock's rule applies: away crew go Missing and respawn at home, and the parked vessel
    /// (kept in the GalaxyScenario node, which stock preserves) still names them.
    /// </para>
    /// </summary>
    internal static class AwayCrew
    {
        /// <summary>Crew names in a VESSEL node (PART/crew values).</summary>
        internal static List<string> CrewOf(ConfigNode vessel)
        {
            var names = new List<string>();
            if (vessel == null) return names;
            foreach (ConfigNode part in vessel.GetNodes("PART"))
                foreach (string c in part.GetValues("crew"))
                    if (!string.IsNullOrEmpty(c)) names.Add(c);
            return names;
        }

        /// <summary>
        /// Names of the kerbals aboard <paramref name="game"/>'s parked vessels: from the live scenario when it was loaded
        /// for this game, else from the game's own saved GalaxyScenario node.
        /// </summary>
        internal static HashSet<string> Names(Game game)
        {
            var names = new HashSet<string>();
            if (game == null) return names;
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc != null && ReferenceEquals(sc.LoadedFor, game))
            {
                foreach (ConfigNode v in sc.Parked.AllVessels)
                    foreach (string n in CrewOf(v)) names.Add(n);
                return names;
            }
            if (game.scenarios == null) return names;
            foreach (ProtoScenarioModule p in game.scenarios)
            {
                if (p == null || p.moduleName != nameof(GalaxyScenario)) continue;
                foreach (ConfigNode v in ParkedVesselStore.VesselNodes(p.GetData()))
                    foreach (string n in CrewOf(v)) names.Add(n);
            }
            return names;
        }

        /// <summary>Status and respawn time of away crew before stock's validation, to undo what it changes.</summary>
        internal sealed class Before
        {
            public HashSet<string> Away;
            public Dictionary<string, KeyValuePair<ProtoCrewMember.RosterStatus, double>> State;
        }

        internal static Before Capture(KerbalRoster roster, Game game)
        {
            HashSet<string> away = Names(game);
            if (away.Count == 0) return null;
            var state = new Dictionary<string, KeyValuePair<ProtoCrewMember.RosterStatus, double>>();
            foreach (string n in away)
            {
                ProtoCrewMember c = roster[n];
                if (c != null) state[n] = new KeyValuePair<ProtoCrewMember.RosterStatus, double>(c.rosterStatus, c.UTaR);
            }
            return new Before { Away = away, State = state };
        }

        internal static void KeepAssigned(KerbalRoster roster, Game game, Before before)
        {
            if (before == null) return;
            var aboard = new HashSet<string>();
            if (game?.flightState?.protoVessels != null)
                foreach (ProtoVessel pv in game.flightState.protoVessels)
                    foreach (ProtoCrewMember c in pv.GetVesselCrew())
                        aboard.Add(c.name);

            var changed = new List<string>();
            foreach (string n in before.Away)
            {
                ProtoCrewMember c = roster[n];
                if (c == null)
                {
                    Log.Warn("Away crew: '" + n + "' is aboard a parked vessel but not in the roster");
                    continue;
                }
                if (aboard.Contains(n))
                {
                    Log.Error("Away crew: " + n + " is aboard a parked vessel and a vessel in the flight state; left " + c.rosterStatus);
                    continue;
                }
                if (c.rosterStatus == ProtoCrewMember.RosterStatus.Assigned || c.rosterStatus == ProtoCrewMember.RosterStatus.Dead) continue;

                // Undo StartRespawnPeriod: keep the respawn time the kerbal had while Assigned (none for a status this fix
                // repairs from an older save).
                bool wasAssigned = before.State.TryGetValue(n, out var prev) && prev.Key == ProtoCrewMember.RosterStatus.Assigned;
                changed.Add(n + " (was " + c.rosterStatus + ")");
                c.rosterStatus = ProtoCrewMember.RosterStatus.Assigned;
                c.UTaR = wasAssigned ? prev.Value : 0;
            }
            if (changed.Count > 0) Log.Info("Away crew kept Assigned (aboard parked vessels): " + string.Join(", ", changed.ToArray()));
        }
    }

    /// <summary>See <see cref="AwayCrew"/>. KerbalRoster.ValidateAssignments(Game) is public in 1.12.5.</summary>
    [HarmonyPatch(typeof(KerbalRoster), nameof(KerbalRoster.ValidateAssignments))]
    internal static class AwayCrew_ValidateAssignments
    {
        // Never let this break stock's validation, which runs on every save.
        private static void Prefix(KerbalRoster __instance, [HarmonyArgument(0)] Game game, out AwayCrew.Before __state)
        {
            __state = null;
            try
            {
                __state = AwayCrew.Capture(__instance, game);
            }
            catch (System.Exception e)
            {
                Log.Error("Away crew: reading parked crew failed: " + e);
            }
        }

        private static void Postfix(KerbalRoster __instance, [HarmonyArgument(0)] Game game, AwayCrew.Before __state)
        {
            try
            {
                AwayCrew.KeepAssigned(__instance, game, __state);
            }
            catch (System.Exception e)
            {
                Log.Error("Away crew: keeping parked crew Assigned failed: " + e);
            }
        }
    }
}
