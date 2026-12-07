using System;
using System.Collections.Generic;
using HarmonyLib;
using KSPAchievements;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Pool;

namespace ProceduralGalaxies.Persistence
{
    /// <summary>
    /// Progress records per system (P4 step 7, owner O12: "per system"). Stock keeps one progress tree per body, named after
    /// the body (<c>SCENARIO ProgressTracking / Progress / PGSlot03 { Orbit {...} Landing {...} }</c>); a pool slot shows a
    /// different body in each system, so without this a slot's World Firsts would pay once across every system it shows.
    /// <para>When a slot group stops showing a system (<see cref="GalaxyScenario.SetMaterialized"/>), the trees of its
    /// bodies are kept in the save under the system (<see cref="ParkedVesselStore.ParkProgress"/>, keyed by body VBID, so
    /// the system may come back in either group), and every slot of the group gets an empty tree. When a group starts
    /// showing a system, the system's kept trees are put back on the slots its bodies now use. So the save's
    /// <c>Progress/PGSlotNN</c> nodes always hold the records of the systems loaded now, and <c>PARKED/SYSTEM/PROGRESS</c>
    /// those of the others.</para>
    /// <para>Two ways, by what exists when the group changes:
    /// <list type="bullet">
    /// <item>ProgressTracking is live (any scene of a running game): its tree objects are replaced. Stock builds a
    /// <see cref="CelestialBodySubtree"/> per body at scene start and loads it from the save; <c>ProgressNode.Load</c> can
    /// only set fields, never clear them, so the old object is stowed (its event handlers removed) and a new one takes its
    /// place in <c>celestialBodyNodes</c>, in the achievement tree and in <c>CelestialBody.progressTree</c>, and is deployed
    /// when stock's <c>Start</c> has already deployed the others.</item>
    /// <item>No live ProgressTracking (between scenes, or before it loads): the module's saved node is edited, which it
    /// loads from next.</item>
    /// </list></para>
    /// Main thread only.
    /// </summary>
    internal static class ProgressRecords
    {
        /// <summary>The ProgressTracking instance whose <c>Start</c> has deployed its tree (set by <see cref="StartPatch"/>).</summary>
        private static ProgressTracking deployed;

        private static readonly AccessTools.FieldRef<ProgressTree, List<ProgressNode>> TreeNodes =
            AccessTools.FieldRefAccess<ProgressTree, List<ProgressNode>>("nodes");

        /// <summary>What the last group change did, for the dev routes.</summary>
        internal static string Last { get; private set; }

        /// <summary>
        /// Called when <paramref name="group"/> changes from <paramref name="from"/> (null: it showed nothing) with
        /// <paramref name="fromMap"/> (slot to body VBID) to <paramref name="to"/> (null: it shows nothing now). Never throws:
        /// a failure is logged and the records stay as they were.
        /// </summary>
        internal static void SystemChanged(GalaxyScenario scenario, int group, Vbid from, IReadOnlyDictionary<int, Vbid> fromMap, MaterializedSystem to)
        {
            if (scenario == null || HighLogic.CurrentGame == null) return;
            try
            {
                var toMap = new Dictionary<int, Vbid>();
                if (to != null)
                    foreach (SlotAssignment a in to.Bodies) toMap[a.Slot] = a.Spec.Id;
                ProgressTracking pt = ProgressTracking.Instance;
                string how;
                int parked, restored, cleared;
                if (pt != null && pt.celestialBodyNodes != null && pt.achievementTree != null)
                {
                    Live(pt, scenario.Parked, group, from, fromMap, to?.SystemId, toMap, out parked, out restored, out cleared);
                    how = "live";
                }
                else
                {
                    ConfigNode progress = SavedProgress(create: to != null);
                    if (progress == null)
                    {
                        Last = "group " + group + ": no progress tracking in this game";
                        return;
                    }
                    Saved(progress, scenario.Parked, group, from, fromMap, to?.SystemId, toMap, out parked, out restored, out cleared);
                    how = "saved node";
                }
                Last = "group " + group + " " + (from?.ToString() ?? "empty") + " -> " + (to?.SystemId.ToString() ?? "empty") + " (" + how +
                       "): kept " + parked + ", restored " + restored + ", cleared " + cleared;
                if (parked + restored + cleared > 0) Log.Info("Progress: " + Last);
            }
            catch (Exception e)
            {
                Last = "group " + group + ": failed: " + e.Message;
                Log.Error("Progress: moving the records of slot group " + group + " failed; they stay on the slots: " + e);
            }
        }

        private static void Live(ProgressTracking pt, ParkedVesselStore store, int group, Vbid from, IReadOnlyDictionary<int, Vbid> fromMap,
            Vbid to, Dictionary<int, Vbid> toMap, out int parked, out int restored, out int cleared)
        {
            parked = restored = cleared = 0;
            List<ProgressNode> treeNodes = TreeNodes(pt.achievementTree);
            bool isDeployed = ReferenceEquals(deployed, pt);
            foreach (PoolSlot slot in PoolRegistry.SlotsOf(group))
            {
                CelestialBody body = slot.Body;
                if (body == null) continue;
                int index = Array.FindIndex(pt.celestialBodyNodes, t => t != null && t.Body == body);
                if (index < 0) continue;
                CelestialBodySubtree old = pt.celestialBodyNodes[index];
                Vbid leaving = fromMap != null && fromMap.TryGetValue(slot.Definition.Slot, out Vbid l) ? l : null;
                if (old.IsReached)
                {
                    var node = new ConfigNode(body.name);
                    old.Save(node);
                    if (from != null && leaving != null)
                    {
                        store.ParkProgress(from, leaving, body.name, node);
                        parked++;
                    }
                    else
                    {
                        cleared++;
                        Log.Warn("Progress: " + body.name + " had records but showed no body of " + (from?.ToString() ?? "a system") +
                                 "; they are dropped: " + Summary(node));
                    }
                }
                // M1-VERIFY: a tree object swapped in after Start is saved, iterated and reached like stock's own (the step 7
                // in-game test flies a vessel into orbit after a swap).
                var fresh = new CelestialBodySubtree(body); // sets body.progressTree
                Vbid coming = toMap.TryGetValue(slot.Definition.Slot, out Vbid c) ? c : null;
                ConfigNode kept = coming != null ? store.TakeProgress(to, coming) : null;
                if (kept != null)
                {
                    fresh.Load(kept);
                    restored++;
                }
                if (isDeployed) old.OnStow?.Invoke();
                pt.celestialBodyNodes[index] = fresh;
                int at = treeNodes.IndexOf(old);
                if (at >= 0) treeNodes[at] = fresh;
                else treeNodes.Add(fresh);
                if (isDeployed) fresh.OnDeploy?.Invoke();
            }
            // Parent and child links between body trees, as stock makes them at scene start (the bodies' orbits changed too).
            pt.celestialBodyHome?.LinkBodyHome(pt.celestialBodyNodes);
        }

        private static void Saved(ConfigNode progress, ParkedVesselStore store, int group, Vbid from, IReadOnlyDictionary<int, Vbid> fromMap,
            Vbid to, Dictionary<int, Vbid> toMap, out int parked, out int restored, out int cleared)
        {
            parked = restored = cleared = 0;
            foreach (PoolSlot slot in PoolRegistry.SlotsOf(group))
            {
                string name = slot.Body != null ? slot.Body.name : slot.Definition.InternalName;
                ConfigNode node = progress.GetNode(name);
                if (node != null)
                {
                    Vbid leaving = fromMap != null && fromMap.TryGetValue(slot.Definition.Slot, out Vbid l) ? l : null;
                    if (from != null && leaving != null)
                    {
                        store.ParkProgress(from, leaving, name, node);
                        parked++;
                    }
                    else
                    {
                        cleared++;
                        Log.Warn("Progress: " + name + " had records but showed no body of " + (from?.ToString() ?? "a system") +
                                 "; they are dropped: " + Summary(node));
                    }
                    progress.RemoveNodes(name);
                }
                Vbid coming = toMap.TryGetValue(slot.Definition.Slot, out Vbid c) ? c : null;
                ConfigNode kept = coming != null ? store.TakeProgress(to, coming) : null;
                if (kept != null)
                {
                    ConfigNode copy = kept.CreateCopy();
                    copy.name = name;
                    progress.AddNode(copy);
                    restored++;
                }
            }
        }

        /// <summary>
        /// The saved <c>Progress</c> node of the game's ProgressTracking module, or null when the game has none.
        /// M1-VERIFY: with no live instance, the module's <c>ProtoScenarioModule</c> data is what it loads from next.
        /// </summary>
        private static ConfigNode SavedProgress(bool create)
        {
            List<ProtoScenarioModule> scenarios = HighLogic.CurrentGame?.scenarios;
            if (scenarios == null) return null;
            foreach (ProtoScenarioModule m in scenarios)
            {
                if (m == null || m.moduleName != nameof(ProgressTracking)) continue;
                ConfigNode data = m.GetData();
                if (data == null) return null;
                ConfigNode p = data.GetNode("Progress");
                if (p == null && create) p = data.AddNode("Progress");
                return p ?? new ConfigNode("Progress");
            }
            return null;
        }

        private static string Summary(ConfigNode node)
        {
            var parts = new List<string>();
            foreach (ConfigNode n in node.GetNodes()) parts.Add(n.name);
            return parts.Count == 0 ? "reached" : string.Join(", ", parts.ToArray());
        }

        /// <summary>For the dev routes: whether the live instance has deployed its tree.</summary>
        internal static bool Deployed => ProgressTracking.Instance != null && ReferenceEquals(deployed, ProgressTracking.Instance);

        /// <summary>Stock deploys the whole achievement tree in <c>ProgressTracking.Start</c>; a tree swapped in after that is deployed by us.</summary>
        [HarmonyPatch(typeof(ProgressTracking), "Start")]
        private static class StartPatch
        {
            private static void Postfix(ProgressTracking __instance) => deployed = __instance;
        }

        /// <summary>Forgets the instance when stock destroys it, so its trees are not kept alive until the next scene's.</summary>
        [HarmonyPatch(typeof(ProgressTracking), "OnDestroy")]
        private static class DestroyPatch
        {
            private static void Postfix(ProgressTracking __instance)
            {
                if (ReferenceEquals(deployed, __instance)) deployed = null;
            }
        }
    }
}
