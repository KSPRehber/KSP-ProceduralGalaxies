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
        /// Assigns bodies to slots by role: star → ProxyStar slot, planets → planet slots under it (in order), moons → moon
        /// slots under their planet's slot. Companion stars and anything without a free slot are dropped (logged).
        /// </summary>
        public static MaterializedSystem Build(Vbid systemId, IReadOnlyList<KspBodySpec> bodies, string profile)
        {
            var used = new HashSet<int>();
            var slotOf = new Dictionary<Vbid, int>();
            var result = new List<SlotAssignment>();
            foreach (KspBodySpec spec in bodies)
            {
                SlotRole role;
                int parentSlot;
                switch (spec.Role)
                {
                    case KspBodyRole.Star:
                        role = SlotRole.ProxyStar;
                        parentSlot = -1;
                        break;
                    case KspBodyRole.Planet:
                    case KspBodyRole.Moon:
                        role = spec.Role == KspBodyRole.Planet ? SlotRole.Planet : SlotRole.Moon;
                        if (spec.Parent == null || !slotOf.TryGetValue(spec.Parent, out parentSlot))
                        {
                            Log.Warn("Skin " + systemId + ": " + spec.Id + " dropped, its parent has no slot");
                            continue;
                        }
                        break;
                    default:
                        Log.Warn("Skin " + systemId + ": " + spec.Role + " " + spec.Id + " dropped, the M1 pool has no slot for it");
                        continue;
                }

                SlotDefinition free = null;
                foreach (SlotDefinition d in PoolLayout.Slots)
                    if (d.Role == role && d.ParentSlot == parentSlot && !used.Contains(d.Slot))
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
                slotOf[spec.Id] = free.Slot;
                result.Add(new SlotAssignment(free.Slot, spec));
            }
            if (result.Count == 0 || result[0].Spec.Role != KspBodyRole.Star)
            {
                Log.Error("Skin " + systemId + ": no star assigned; nothing to materialize");
                return null;
            }
            return new MaterializedSystem(systemId, profile, GeneratorVersion.Current, result);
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
            bool ok = true;
            var assigned = new HashSet<int>();
            foreach (SlotAssignment a in system.Bodies)
            {
                PoolSlot slot = PoolRegistry.Get(a.Slot);
                assigned.Add(a.Slot);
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
            // Children first when hiding, so no visible body orbits a hidden parent.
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
            Log.Info("Skin [" + why + "] system " + system.SystemId + " applied to " + system.Bodies.Count + " slots in " +
                     total.ElapsedMilliseconds + " ms");
            return true;
        }

        /// <summary>Hides every slot and clears the scenario's current system.</summary>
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
