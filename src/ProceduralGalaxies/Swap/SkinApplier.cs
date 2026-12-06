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
    /// Puts a system onto the pool slots through <see cref="SwapTransaction.Reskinner"/> and records it in the scenario.
    /// Main thread only, at a quiet point (Tracking Station; no vessel orbiting or near a re-skinned slot).
    /// </summary>
    public static class SkinApplier
    {
        /// <summary>
        /// The slot group systems are applied to. Double pool step 2: the group becomes a parameter (the there group, or
        /// an empty one); until then everything loads into group 0 and group 1 stays parked (docs/double-pool-plan.md §7).
        /// </summary>
        internal const int Group = 0;

        /// <summary>
        /// Assigns bodies to slots by archetype (layout v2): star → ProxyStar slot, companion → companion slot, giants →
        /// giant slots, ocean worlds (a surface with an ocean) → ocean slots, other planets → solid planet slots, moons →
        /// any moon slot (re-parented to their planet's slot when applied). Bodies are taken in mapping order, so parents
        /// come before their moons; anything without a free slot or a placed parent is dropped (logged). The mapper
        /// already fits the system to <see cref="PoolLayout.Limits"/>, so drops here mean a layout/limits mismatch.
        /// Slots come from one group only (<see cref="Group"/>): the limits count one group, and a system is shown by one.
        /// </summary>
        public static MaterializedSystem Build(Vbid systemId, IReadOnlyList<KspBodySpec> bodies, string profile)
        {
            var used = new HashSet<int>();
            var placed = new HashSet<Vbid>();
            var result = new List<SlotAssignment>();
            foreach (KspBodySpec spec in bodies)
            {
                SlotRole role = RoleFor(spec);
                if (spec.Role != KspBodyRole.Star && (spec.Parent == null || !placed.Contains(spec.Parent)))
                {
                    Log.Warn("Skin " + systemId + ": " + spec.Id + " dropped, its parent has no slot");
                    continue;
                }
                SlotDefinition free = null;
                // Double pool step 2: the caller names the group.
                foreach (SlotDefinition d in PoolLayout.Slots)
                    if (d.Group == Group && d.Role == role && !used.Contains(d.Slot))
                    {
                        free = d;
                        break;
                    }
                if (free == null)
                {
                    Log.Warn("Skin " + systemId + ": no free " + role + " slot for " + spec.Id + "; dropped");
                    continue;
                }
                used.Add(free.Slot);
                placed.Add(spec.Id);
                result.Add(new SlotAssignment(free.Slot, spec));
            }
            if (result.Count == 0 || result[0].Spec.Role != KspBodyRole.Star)
            {
                Log.Error("Skin " + systemId + ": no star assigned; nothing to materialize");
                return null;
            }
            return new MaterializedSystem(systemId, profile, GeneratorVersion.Current, result);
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
        /// Applies <paramref name="system"/> to the pool (parking every other slot) and records it as the scenario's
        /// current system. Returns false if any slot failed; the scenario then still records what was attempted.
        /// </summary>
        public static bool Apply(GalaxyScenario scenario, MaterializedSystem system, string why)
        {
            IBodyReskinner reskinner = SwapTransaction.RequireReskinner();
            if (!PoolRegistry.IsReady) throw new InvalidOperationException("Pool slots have no live bodies (injection failed?)");

            // Physics agent: keep vessels packed and clear stale inverseRotation before bodies move under them.
            FrameSafety.HoldVesselUnpack();
            FrameSafety.ClearStaleInverseRotation();

            var total = Stopwatch.StartNew();
            Diagnostics.LeakWatch.NextSwap();
            Diagnostics.LeakWatch.Track(system, "swap.system");
            foreach (SlotAssignment a in system.Bodies) Diagnostics.LeakWatch.Track(a.Spec, "swap.bodySpec");
            bool ok;
            using (ScaledLooks.Hold()) // textures start building once every slot is applied
            using (FarColliderGuard.Batch()) // one collider rebuild for the whole system, before this call returns
                ok = ApplyAll(scenario, system, why, reskinner, total);
            if (ok)
                Log.Info("Skin [" + why + "] system " + system.SystemId + " applied to " + system.Bodies.Count + " slots in " +
                         total.ElapsedMilliseconds + " ms");
            return ok;
        }

        private static bool ApplyAll(GalaxyScenario scenario, MaterializedSystem system, string why, IBodyReskinner reskinner, Stopwatch total)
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
                if (slot == null || slot.Definition.Group != Group)
                {
                    // A stored system from another layout (or a PG_POOL_* override): never put it on a slot of another group,
                    // which nothing else here would park or check. Double pool step 2: the group comes from the save.
                    ok = false;
                    Log.Error("Skin [" + why + "] slot " + a.Slot + " <- " + a.Spec.Id + " refused: " +
                              (slot == null ? "no such slot" : slot.Definition.InternalName + " is in group " + slot.Definition.Group) + ".");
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
            // Children first when hiding, so no visible body orbits a hidden parent. Every slot outside the system is hidden,
            // in any group: group 1 is always parked in this step, so this only ever parks group 0's. Double pool step 2:
            // park only the applied group's slots, or this hides the other loaded system.
            for (int i = PoolRegistry.Slots.Count - 1; i >= 0; i--)
            {
                PoolSlot slot = PoolRegistry.Slots[i];
                if (assigned.Contains(slot.Definition.Slot) || slot.IsParked) continue;
                ok &= ParkSlot(reskinner, slot, why);
            }
            if (!ok)
            {
                // Never record a system the slots do not actually show: hide everything and record "parked", so the save,
                // the slot map and the live bodies agree (vessels referencing the slots are then parked by Reconcile).
                Log.Error("Skin [" + why + "] system " + system.SystemId + " failed after " + total.ElapsedMilliseconds +
                          " ms; parking every slot so the save stays consistent");
                ParkAll(scenario, why + " rollback");
                return false;
            }
            scenario.SetMaterialized(system);
            return true;
        }

        /// <summary>
        /// Hides every slot and clears the scenario's current system. Double pool step 2: per group (a failed apply must not
        /// hide the other loaded system); today group 1 is parked anyway.
        /// </summary>
        public static bool ParkAll(GalaxyScenario scenario, string why)
        {
            IBodyReskinner reskinner = SwapTransaction.RequireReskinner();
            bool ok = true;
            for (int i = PoolRegistry.Slots.Count - 1; i >= 0; i--)
                if (!PoolRegistry.Slots[i].IsParked) ok &= ParkSlot(reskinner, PoolRegistry.Slots[i], why);
            scenario.SetMaterialized(null);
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
        /// Called from <see cref="GalaxyScenario"/>.OnLoad: makes the live slots show what this save says. Within one session
        /// the skin survives scene changes, so this normally finds nothing to do; it re-skins after loading another save.
        /// </summary>
        public static void EnsureApplied(GalaxyScenario scenario)
        {
            MaterializedSystem want = scenario.Materialized;
            bool mismatch = false;
            // Every slot of every group: the save maps group 0 only, so group 1's slots are expected parked, and one found
            // shown is parked by the re-apply. Double pool step 2: one stored system per group, applied per group.
            foreach (PoolSlot slot in PoolRegistry.Slots)
            {
                Vbid expected = scenario.SlotVbid(slot.Definition.Slot);
                bool same = expected == null ? slot.IsParked : expected.Equals(slot.CurrentId);
                if (!same) mismatch = true;
            }
            if (!mismatch) return;

            if (want == null && scenario.SlotMap.Count > 0)
            {
                Log.Error("Save has a slot map but no readable stored system; leaving the pool as it is");
                return;
            }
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
                if (want == null) ParkAll(scenario, "load");
                else Apply(scenario, want, "load");
            }
            catch (Exception e)
            {
                Log.Error("Re-applying the stored skin failed: " + e);
            }
            finally
            {
                if (body != null) body.AllowWithVessels = previous;
            }
        }
    }
}
