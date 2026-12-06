using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Stars;
using ProceduralGalaxies.Swap;
using UnityEngine;

namespace ProceduralGalaxies.Pool
{
    /// <summary>
    /// A loaded system nobody is in or looking at stops its bodies' per-frame visual work (docs/double-pool-plan.md step 6:
    /// a second loaded system cost 15-25 % of script time, mostly stock's per-body scaled-space components, research in
    /// tools/ingame/dpoolprof.py). A slot group is awake while the active vessel is in it, or while map view or the Tracking
    /// Station looks at one of its bodies or vessels; a trip, swap or split load in progress keeps every group awake. In a dormant group,
    /// every shown body that is not the star has these switched off (<c>Behaviour.enabled</c>): stock's
    /// <c>ScaledMovement</c> (it moves the scaled-space object every frame), <c>ScaledSpaceFader</c>, <c>MaterialSetDirection</c>,
    /// <c>AtmosphereFromGround</c>, our cloud, lava-glow and ring overlays, and its orbit renderer (after hiding its line
    /// and icons, as for a parked body). The bodies stay in KSP with their orbits, PQS and vessels; only their drawing
    /// pauses. All of it is 2e13 m from the camera and not drawn anyway.
    /// <para>Exactly what was switched off is switched on again: on waking, on a re-skin or park of that slot
    /// (<see cref="WakeSlot"/>, from <c>BodyReskinner</c>), on a scene change and when this addon goes. Left out on purpose:
    /// our PQS mods (they subscribe to settings events in OnEnable and already return early), <c>GasGiantMaterialControls</c>
    /// (its OnEnable reads the material again), the stars (their light and flares).</para>
    /// M1-VERIFY: KSP reads nothing from a paused ScaledMovement of a body 2e13 m away (map targeting goes through the
    /// planetarium camera, which wakes the group first); a woken body's scaled object is back in place in its first frame.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    internal sealed class DormantGroups : MonoBehaviour
    {
        /// <summary>Dev switch (POST /dormant): off wakes everything and keeps it awake.</summary>
        internal static bool Enabled = true;
        private const float RescanSeconds = 1f;

        private static readonly Dictionary<PoolSlot, List<Behaviour>> Asleep = new Dictionary<PoolSlot, List<Behaviour>>();
        private static readonly List<Behaviour> Scratch = new List<Behaviour>();
        private static float[] lastScan = new float[0];
        private static bool[] dormant = new bool[0];

        /// <summary>Per group: dormant now (dev readout).</summary>
        internal static bool IsDormant(int group) => group >= 0 && group < dormant.Length && dormant[group];

        /// <summary>Components switched off now, over every slot (dev readout).</summary>
        internal static int AsleepCount
        {
            get
            {
                int n = 0;
                foreach (var kv in Asleep) n += kv.Value.Count;
                return n;
            }
        }

        private void Update()
        {
            bool flight = HighLogic.LoadedSceneIsFlight, ts = HighLogic.LoadedScene == GameScenes.TRACKSTATION;
            if (!Enabled || !(flight || ts) || !PoolRegistry.IsReady || Busy())
            {
                if (Asleep.Count > 0) WakeAll();
                return;
            }
            int groups = PoolRegistry.GroupCount;
            if (lastScan.Length != groups)
            {
                lastScan = new float[groups];
                dormant = new bool[groups];
            }
            int vesselGroup = -1, mapGroup = -1;
            if (flight && FlightGlobals.ActiveVessel != null) vesselGroup = PoolRegistry.GroupOf(ActiveStar.ForVessel(FlightGlobals.ActiveVessel));
            if (ts || (flight && MapView.MapIsEnabled))
            {
                CelestialBody target = WhereYouAre.MapTargetBody();
                if (target != null) mapGroup = PoolRegistry.GroupOf(ActiveStar.StarOf(target));
            }
            float now = Time.unscaledTime;
            for (int g = 0; g < groups; g++)
            {
                bool sleep = g != vesselGroup && g != mapGroup;
                if (!sleep)
                {
                    if (dormant[g]) Wake(g);
                    continue;
                }
                // Asleep: switch off what came on since (a re-skin, a new overlay), once a second.
                if (!dormant[g] || now - lastScan[g] >= RescanSeconds)
                {
                    Sleep(g);
                    lastScan[g] = now;
                }
            }
        }

        private static bool Busy() =>
            (SwapTransaction.Instance != null && SwapTransaction.Instance.Busy) ||
            (TravelTransaction.Instance != null && TravelTransaction.Instance.Busy) ||
            SplitLoad.Busy; // double pool step 7: a group loads over many frames; nothing sleeps until it is done

        private static void Sleep(int group)
        {
            dormant[group] = true;
            foreach (PoolSlot slot in PoolRegistry.SlotsOf(group))
            {
                CelestialBody b = slot.Body;
                if (b == null || slot.IsParked || slot.Definition.Role == SlotRole.ProxyStar || b.scaledBody == null) continue;
                if (!Asleep.TryGetValue(slot, out List<Behaviour> list))
                {
                    list = new List<Behaviour>();
                    Asleep[slot] = list;
                }
                Scratch.Clear();
                b.scaledBody.GetComponentsInChildren(true, Scratch);
                foreach (Behaviour c in Scratch)
                    if (c != null && c.enabled && Pausable(c))
                    {
                        c.enabled = false;
                        list.Add(c);
                    }
                OrbitRendererBase r = BodyReskinner.RendererOf(b);
                if (r != null && r.enabled)
                {
                    BodyReskinner.HideMapDrawing(r);
                    r.enabled = false;
                    list.Add(r);
                }
            }
        }

        private static bool Pausable(Behaviour c) =>
            c is ScaledMovement || c is ScaledSpaceFader || c is MaterialSetDirection || c is AtmosphereFromGround ||
            c is CloudOverlay || c is GlowOverlay || c is PGRing;

        private static void Wake(int group)
        {
            dormant[group] = false;
            foreach (PoolSlot slot in PoolRegistry.SlotsOf(group)) WakeSlot(slot);
        }

        /// <summary>Switches on again what this slot had switched off (before a re-skin or park of it; on waking).</summary>
        internal static void WakeSlot(PoolSlot slot)
        {
            if (slot == null || !Asleep.TryGetValue(slot, out List<Behaviour> list)) return;
            foreach (Behaviour c in list)
                if (c != null) c.enabled = true;
            Asleep.Remove(slot);
        }

        internal static void WakeAll()
        {
            var slots = new List<PoolSlot>(Asleep.Keys);
            foreach (PoolSlot s in slots) WakeSlot(s);
            for (int g = 0; g < dormant.Length; g++) dormant[g] = false;
        }

        private void OnDestroy()
        {
            // Scaled bodies outlive scenes: nothing may stay switched off into the next one.
            try { WakeAll(); }
            catch (Exception e) { Log.Warn("Dormant groups: waking on scene end threw: " + e.Message); }
        }
    }
}
