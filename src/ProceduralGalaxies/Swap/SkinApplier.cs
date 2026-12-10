using System;
using System.Collections.Generic;
using System.Diagnostics;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Persistence;
using ProceduralGalaxies.PhysicsFixes;
using ProceduralGalaxies.Pool;

namespace ProceduralGalaxies.Swap
{
    /// <summary>
    /// Puts a system onto one slot group through <see cref="SwapTransaction.Reskinner"/> and records it in the scenario.
    /// Main thread only, at a quiet point (Tracking Station; no vessel orbiting or near a re-skinned slot).
    /// <para>Double pool (docs/double-pool-plan.md §2-§3): everything here acts on one group, and never touches the other:
    /// the apply parks only its own group's unused slots, a failed apply hides only its own group, and a system the other
    /// group shows is refused (DP4).</para>
    /// </summary>
    public static class SkinApplier
    {
        /// <summary>
        /// The group the M1 debug swap (<see cref="SwapTransaction"/>, <c>SwapDebugWindow</c>) and P4 step 0's travel probe
        /// re-skin, on purpose: they test one group. The galaxy map's loads choose theirs since double pool step 4
        /// (<see cref="SystemLoader.GroupFor"/>), trips since step 5 (<see cref="SystemLoader.GroupForTrip"/>).
        /// </summary>
        internal const int LoadGroup = 0;

        /// <summary>
        /// Assigns bodies to slots of <paramref name="group"/> by archetype (layout v2's roles in every group): star →
        /// ProxyStar slot, companion → companion slot, giants → giant slots, ocean worlds (a surface with an ocean) → ocean
        /// slots, other planets → solid planet slots, moons → any moon slot (re-parented to their planet's slot when applied).
        /// Bodies are taken in mapping order, so parents come before their moons; anything without a free slot or a placed
        /// parent is dropped (logged). The mapper already fits the system to <see cref="PoolLayout.Limits"/>, which counts
        /// one group, so drops here mean a layout/limits mismatch. Null when the group does not exist or gets no star. The
        /// result records <paramref name="spec"/>'s mapping rules (<see cref="MaterializeSpec.MapperVersion"/>), which vessels
        /// parked from it later are pinned to.
        /// </summary>
        public static MaterializedSystem Build(Vbid systemId, MaterializeSpec spec, int group)
        {
            IReadOnlyList<KspBodySpec> bodies = spec.Bodies;
            if (PoolRegistry.SlotsOf(group).Count == 0)
            {
                Log.Error("Skin " + systemId + ": this build has no slot group " + group + "; nothing to materialize");
                return null;
            }
            var used = new HashSet<int>();
            var placed = new HashSet<Vbid>();
            var result = new List<SlotAssignment>();
            foreach (KspBodySpec body in bodies)
            {
                SlotRole role = RoleFor(body);
                if (body.Role != KspBodyRole.Star && (body.Parent == null || !placed.Contains(body.Parent)))
                {
                    Log.Warn("Skin " + systemId + ": " + body.Id + " dropped, its parent has no slot");
                    continue;
                }
                SlotDefinition free = null;
                foreach (PoolSlot s in PoolRegistry.SlotsOf(group))
                    if (s.Definition.Role == role && !used.Contains(s.Definition.Slot))
                    {
                        free = s.Definition;
                        break;
                    }
                if (free == null)
                {
                    Log.Warn("Skin " + systemId + ": no free " + role + " slot in group " + group + " for " + body.Id + "; dropped");
                    continue;
                }
                used.Add(free.Slot);
                placed.Add(body.Id);
                result.Add(new SlotAssignment(free.Slot, body));
            }
            if (result.Count == 0 || result[0].Spec.Role != KspBodyRole.Star)
            {
                Log.Error("Skin " + systemId + ": no star assigned; nothing to materialize");
                return null;
            }
            return new MaterializedSystem(systemId, spec.Profile.Name, GeneratorVersion.Current, spec.MapperVersion, result);
        }

        /// <summary>The slot archetype a mapped body needs.</summary>
        public static SlotRole RoleFor(KspBodySpec spec)
        {
            switch (spec.Role)
            {
                case KspBodyRole.Star: return SlotRole.ProxyStar;
                case KspBodyRole.CompanionStar: return SlotRole.CompanionStar;
                case KspBodyRole.Moon: return SlotRole.Moon;
                default:
                    if (!spec.HasSolidSurface) return SlotRole.GiantPlanet;
                    return spec.Appearance?.Surface?.HasOcean == true ? SlotRole.OceanPlanet : SlotRole.Planet;
            }
        }

        /// <summary>
        /// Applies <paramref name="system"/> to <paramref name="group"/> (parking the group's other slots) and records it as
        /// what the group shows. The other group is never touched. Returns false, with nothing changed, for a system the other
        /// group shows (DP4: callers check <see cref="GalaxyScenario.WhyNotShow"/> before parking anything); and false when a
        /// slot failed, after hiding the whole group and recording it empty, so save, slot map and live bodies agree.
        /// </summary>
        public static bool Apply(GalaxyScenario scenario, int group, MaterializedSystem system, string why)
        {
            IBodyReskinner reskinner = SwapTransaction.RequireReskinner();
            if (!PoolRegistry.IsReady) throw new InvalidOperationException("Pool slots have no live bodies (injection failed?)");
            string refused = WhyNotApply(scenario, group, system);
            if (refused != null)
            {
                Log.Error("Skin [" + why + "] system " + system?.SystemId + " refused for group " + group + ": " + refused);
                return false;
            }

            // Physics agent: keep vessels packed and clear stale inverseRotation before bodies move under them.
            FrameSafety.HoldVesselUnpack();
            FrameSafety.ClearStaleInverseRotation(group);

            var total = Stopwatch.StartNew();
            Diagnostics.LeakWatch.NextSwap();
            Diagnostics.LeakWatch.Track(system, "swap.system");
            foreach (SlotAssignment a in system.Bodies) Diagnostics.LeakWatch.Track(a.Spec, "swap.bodySpec");
            bool ok;
            applying = system;
            applyingGroup = group;
            try
            {
                using (ScaledLooks.Hold()) // textures start building once every slot is applied
                using (FarColliderGuard.Batch()) // one collider rebuild for the whole system, before this call returns
                    ok = ApplyAll(scenario, group, system, why, reskinner, total);
            }
            finally
            {
                applying = null;
                applyingGroup = -1;
            }
            if (ok)
                Log.Info("Skin [" + why + "] system " + system.SystemId + " applied to " + system.Bodies.Count + " slots of group " + group +
                         " in " + total.ElapsedMilliseconds + " ms");
            return ok;
        }

        /// <summary>
        /// Why <paramref name="group"/> cannot take <paramref name="system"/>, or null: no such group, or the system is shown by
        /// another group, in the save or on the live slots (DP4).
        /// </summary>
        internal static string WhyNotApply(GalaxyScenario scenario, int group, MaterializedSystem system) =>
            system == null ? "no system" : WhyNotLoad(scenario, group, system.SystemId);

        /// <summary>
        /// Why <paramref name="group"/> cannot take <paramref name="star"/>'s system, or null (the checks of
        /// <see cref="Apply"/>). Callers ask before they park the group's vessels: a refused apply changes nothing, so vessels
        /// parked first would stay parked while their system is still shown.
        /// </summary>
        internal static string WhyNotLoad(GalaxyScenario scenario, int group, Vbid star)
        {
            if (PoolRegistry.SlotsOf(group).Count == 0) return "this build has no slot group " + group;
            string why = scenario.WhyNotShow(group, star);
            if (why != null) return why;
            foreach (PoolSlot s in PoolRegistry.Slots)
                if (s.Definition.Group != group && s.CurrentId != null && star.Equals(VbidStamping.SystemOf(s.CurrentId)))
                    return s.Definition.InternalName + " in group " + s.Definition.Group + " shows " + s.CurrentId;
            return null;
        }

        private static MaterializedSystem applying;
        private static int applyingGroup = -1;

        /// <summary>
        /// The split load (double pool step 7, <see cref="SplitLoad"/>) applies <paramref name="system"/> to
        /// <paramref name="group"/> over many frames: from its park frame to its record frame, <see cref="StarSpecOf"/> answers
        /// with this system, as during <see cref="Apply"/>. Also starts the leak watch's swap, as <see cref="Apply"/> does.
        /// </summary>
        internal static void BeginSplit(int group, MaterializedSystem system)
        {
            Diagnostics.LeakWatch.NextSwap();
            Diagnostics.LeakWatch.Track(system, "swap.system");
            foreach (SlotAssignment a in system.Bodies) Diagnostics.LeakWatch.Track(a.Spec, "swap.bodySpec");
            applying = system;
            applyingGroup = group;
        }

        /// <summary>Ends <see cref="BeginSplit"/> (the split load recorded the system, failed or stopped).</summary>
        internal static void EndSplit()
        {
            applying = null;
            applyingGroup = -1;
        }

        /// <summary>Hides one slot (the split load's unused slots, children first), as <see cref="Apply"/> does; false when it threw.</summary>
        internal static bool ParkOne(PoolSlot slot, string why) => ParkSlot(SwapTransaction.RequireReskinner(), slot, why);

        /// <summary>
        /// The spec of the star <paramref name="group"/> shows: the system being applied to it right now (slots are re-skinned
        /// before the scenario records the system), else the one the scenario records. Null when the group shows none.
        /// </summary>
        internal static KspBodySpec StarSpecOf(int group)
        {
            MaterializedSystem sys = applying != null && applyingGroup == group ? applying : GalaxyScenario.Instance?.MaterializedIn(group);
            KspBodySpec star = sys != null && sys.Bodies.Count > 0 ? sys.Bodies[0].Spec : null;
            return star?.Star != null ? star : null;
        }

        private static bool ApplyAll(GalaxyScenario scenario, int group, MaterializedSystem system, string why, IBodyReskinner reskinner, Stopwatch total)
        {
            // Terrain fields and scaled meshes for every solid body first (worker threads), then the slots.
            if (reskinner is BodyReskinner prep)
            {
                try { TerrainPrep.Prepare(scenario, system, prep); }
                catch (Exception e) { Log.Error("Skin [" + why + "] terrain preparation failed; surfaces will be smooth: " + e); }
            }
            bool ok = true;
            var assigned = new HashSet<int>();
            foreach (SlotAssignment a in system.Bodies)
            {
                PoolSlot slot = PoolRegistry.Get(a.Slot);
                assigned.Add(a.Slot);
                if (slot == null || slot.Definition.Group != group)
                {
                    // A stored system from another layout (or a PG_POOL_* override): never put it on a slot of another group,
                    // which this apply would not park or check.
                    ok = false;
                    Log.Error("Skin [" + why + "] slot " + a.Slot + " <- " + a.Spec.Id + " refused: " +
                              (slot == null ? "no such slot" : slot.Definition.InternalName + " is in group " + slot.Definition.Group +
                                                               ", not " + group) + ".");
                    continue;
                }
                var sw = Stopwatch.StartNew();
                try
                {
                    reskinner.Apply(slot, a.Spec);
                    slot.CurrentId = a.Spec.Id;
                    Log.Info("Skin [" + why + "] " + slot.Definition.InternalName + " <- " + a.Spec.Id + " '" + a.Spec.DisplayName +
                             "' R=" + a.Spec.RadiusM.ToString("0") + " m GM=" + a.Spec.GravParameter.ToString("G6") + " in " + sw.ElapsedMilliseconds + " ms");
                }
                catch (Exception e)
                {
                    ok = false;
                    Log.Error("Skin [" + why + "] " + slot.Definition.InternalName + " <- " + a.Spec.Id + " failed after " +
                              sw.ElapsedMilliseconds + " ms: " + e);
                }
            }
            // Children first when hiding, so no visible body orbits a hidden parent. Only this group's slots: the other group
            // may show a loaded system, with vessels in it.
            IReadOnlyList<PoolSlot> own = PoolRegistry.SlotsOf(group);
            for (int i = own.Count - 1; i >= 0; i--)
            {
                PoolSlot slot = own[i];
                if (assigned.Contains(slot.Definition.Slot) || slot.IsParked) continue;
                ok &= ParkSlot(reskinner, slot, why);
            }
            if (!ok)
            {
                // Never record a system the slots do not actually show: hide the group and record it empty, so the save, the
                // slot map and the live bodies agree (vessels referencing its slots are then parked by Reconcile). The other
                // group keeps its system.
                Log.Error("Skin [" + why + "] system " + system.SystemId + " failed after " + total.ElapsedMilliseconds +
                          " ms; parking every slot of group " + group + " so the save stays consistent");
                ParkGroup(scenario, group, why + " rollback");
                return false;
            }
            scenario.SetMaterialized(group, system);
            return true;
        }

        /// <summary>Hides every slot of <paramref name="group"/> and records it empty. The other group is not touched.</summary>
        public static bool ParkGroup(GalaxyScenario scenario, int group, string why)
        {
            bool ok = ParkSlots(group, why);
            scenario.SetMaterialized(group, null);
            return ok;
        }

        /// <summary>Hides every shown slot of <paramref name="group"/>, children first, without touching the scenario.</summary>
        private static bool ParkSlots(int group, string why)
        {
            IBodyReskinner reskinner = SwapTransaction.RequireReskinner();
            IReadOnlyList<PoolSlot> own = PoolRegistry.SlotsOf(group);
            bool ok = true;
            for (int i = own.Count - 1; i >= 0; i--)
                if (!own[i].IsParked) ok &= ParkSlot(reskinner, own[i], why);
            return ok;
        }

        private static bool ParkSlot(IBodyReskinner reskinner, PoolSlot slot, string why)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                reskinner.Park(slot);
                slot.CurrentId = null;
                Log.Info("Skin [" + why + "] " + slot.Definition.InternalName + " parked in " + sw.ElapsedMilliseconds + " ms");
                return true;
            }
            catch (Exception e)
            {
                Log.Error("Skin [" + why + "] parking " + slot.Definition.InternalName + " failed: " + e);
                return false;
            }
        }

        /// <summary>
        /// Called from <see cref="GalaxyScenario"/>.OnLoad: makes the live slots of each group show what this save says. Within
        /// one session the skins survive scene changes, so this normally finds nothing to do; it re-skins the groups that
        /// differ after loading another save (or F9 across a load). A group this build did not inject (<c>PG_POOL_GROUPS</c>)
        /// has no slots and is never applied; its saved state is written back as it was.
        /// </summary>
        public static void EnsureApplied(GalaxyScenario scenario)
        {
            var differ = new List<int>();
            for (int g = 0; g < PoolRegistry.GroupCount; g++)
                foreach (PoolSlot slot in PoolRegistry.SlotsOf(g))
                {
                    Vbid expected = scenario.SlotVbid(slot.Definition.Slot);
                    if (expected == null ? slot.IsParked : expected.Equals(slot.CurrentId)) continue;
                    differ.Add(g);
                    break;
                }
            if (differ.Count == 0) return;

            if (SwapTransaction.Reskinner == null)
            {
                Log.Error("Pool skin differs from this save but SwapTransaction.Reskinner is not set; bodies are WRONG for this save");
                return;
            }
            if (!PoolRegistry.IsReady)
            {
                Log.Error("Pool skin differs from this save but the pool slots are not ready");
                return;
            }
            if (HighLogic.LoadedSceneIsFlight)
                // M1-VERIFY: re-skinning during FLIGHT scenario load (F9 across a swap) before vessels unpack.
                Log.Warn("Re-skinning the pool during FLIGHT load (quickload across a swap?)");

            // The vessels already in this save were stored against this very skin, so the "no vessels in the SOI"
            // guard (meant for swaps) must not refuse it; otherwise the skin is skipped and Reconcile parks them.
            var body = SwapTransaction.Reskinner as BodyReskinner;
            bool previous = body != null && body.AllowWithVessels;
            if (body != null) body.AllowWithVessels = true;
            try
            {
                // First hide a group whose live system this save puts in another group (switching between saves that hold
                // one system in different groups): otherwise that system would be shown twice while the groups are
                // re-applied, and the apply refuses it (DP4).
                var hidden = new HashSet<int>();
                foreach (int g in differ)
                    foreach (PoolSlot slot in PoolRegistry.SlotsOf(g))
                    {
                        int wanted = slot.CurrentId != null ? scenario.GroupShowing(VbidStamping.SystemOf(slot.CurrentId)) : -1;
                        if (wanted < 0 || wanted == g) continue;
                        Log.Info("Pool: group " + g + " shows " + VbidStamping.SystemOf(slot.CurrentId) + ", which this save puts in group " +
                                 wanted + "; hiding group " + g + " first");
                        ParkSlots(g, "load");
                        hidden.Add(g);
                        break;
                    }
                foreach (int g in differ)
                {
                    MaterializedSystem want = scenario.MaterializedIn(g);
                    if (want == null && scenario.SlotMapOf(g).Count > 0)
                    {
                        Log.Error("Save has a slot map for group " + g + " but no readable stored system; leaving that group " +
                                  (hidden.Contains(g) ? "hidden (its vessels will be parked)" : "as it is"));
                        continue;
                    }
                    try
                    {
                        if (want == null) ParkGroup(scenario, g, "load");
                        else Apply(scenario, g, want, "load");
                    }
                    catch (Exception e)
                    {
                        Log.Error("Re-applying the stored skin of group " + g + " failed: " + e);
                    }
                }
            }
            finally
            {
                if (body != null) body.AllowWithVessels = previous;
            }
        }
    }
}
