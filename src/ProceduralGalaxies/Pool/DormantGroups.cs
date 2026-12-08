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
    /// and icons, as for a parked body), and the scaled object's renderers are hidden (R13: a scaled object nothing moves
    /// any more stays where it was while stock re-places scaled space around the camera, so it was drawn in view). The
    /// bodies stay in KSP with their orbits, PQS and vessels; only their drawing pauses. At real scale the system is
    /// light-years from the camera, so nothing visible is lost; the sky draws its star.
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

        /// <summary>
        /// R13 (owner, 2026-12-08: "loaded system's marker stays fixed to screen on tracking station"): also hide the scaled
        /// renderers of a dormant group's bodies. With <c>ScaledMovement</c> off, a body's scaled object keeps its last
        /// position while stock re-places scaled space around the camera every frame, so the object was drawn at a stale spot
        /// in front of the camera instead of where its body is (light-years away at real scale, where it is invisible anyway).
        /// Dev switch: <c>POST /dormant {hideRenderers}</c>.
        /// </summary>
        internal static bool HideRenderers = true;
        private const float RescanSeconds = 1f;

        private static readonly Dictionary<PoolSlot, List<Behaviour>> Asleep = new Dictionary<PoolSlot, List<Behaviour>>();
        private static readonly Dictionary<PoolSlot, List<Renderer>> Hidden = new Dictionary<PoolSlot, List<Renderer>>();
        private static readonly List<Behaviour> Scratch = new List<Behaviour>();
        private static readonly List<Renderer> RendererScratch = new List<Renderer>();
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
                if (!HideRenderers) continue;
                if (!Hidden.TryGetValue(slot, out List<Renderer> hidden))
                {
                    hidden = new List<Renderer>();
                    Hidden[slot] = hidden;
                }
                RendererScratch.Clear();
                b.scaledBody.GetComponentsInChildren(true, RendererScratch);
                foreach (Renderer x in RendererScratch)
                    if (x != null && x.enabled)
                    {
                        x.enabled = false;
                        hidden.Add(x);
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
            if (slot == null) return;
            if (Asleep.TryGetValue(slot, out List<Behaviour> list))
            {
                foreach (Behaviour c in list)
                    if (c != null) c.enabled = true;
                Asleep.Remove(slot);
            }
            if (Hidden.TryGetValue(slot, out List<Renderer> hidden))
            {
                foreach (Renderer x in hidden)
                    if (x != null) x.enabled = true;
                Hidden.Remove(slot);
            }
        }

        internal static void WakeAll()
        {
            var slots = new HashSet<PoolSlot>(Asleep.Keys);
            slots.UnionWith(Hidden.Keys);
            foreach (PoolSlot s in slots) WakeSlot(s);
            for (int g = 0; g < dormant.Length; g++) dormant[g] = false;
        }

        /// <summary>Renderers hidden now, over every slot (dev readout).</summary>
        internal static int HiddenCount
        {
            get
            {
                int n = 0;
                foreach (var kv in Hidden) n += kv.Value.Count;
                return n;
            }
        }

        /// <summary>
        /// Dev readout (R13): each asleep body's scaled object, where stock would place it now
        /// (<c>ScaledSpace.LocalToScaledSpace</c>), where it actually is, and where it falls on the scaled camera's screen.
        /// </summary>
        internal static List<object> FrozenReport()
        {
            var rows = new List<object>();
            Camera cam = ScaledCamera.Instance != null ? ScaledCamera.Instance.cam : null;
            foreach (PoolSlot slot in Asleep.Keys)
            {
                CelestialBody b = slot.Body;
                if (b == null || b.scaledBody == null) continue;
                Vector3 at = b.scaledBody.transform.position;
                Vector3d want = ScaledSpace.LocalToScaledSpace(b.position);
                var row = new Dictionary<string, object>
                {
                    { "slot", slot.Definition.InternalName }, { "name", b.displayName },
                    { "actual", at.ToString("G4") }, { "expected", ((Vector3)want).ToString("G4") },
                    { "offBy", (want - (Vector3d)at).magnitude },
                    { "rendererHidden", Hidden.ContainsKey(slot) },
                };
                if (cam != null)
                {
                    Vector3 sp = cam.WorldToScreenPoint(at);
                    row["screen"] = sp.ToString("F0");
                    row["fromCamera"] = (at - cam.transform.position).magnitude;
                }
                rows.Add(row);
            }
            return rows;
        }

        private void OnDestroy()
        {
            // Scaled bodies outlive scenes: nothing may stay switched off into the next one.
            try { WakeAll(); }
            catch (Exception e) { Log.Warn("Dormant groups: waking on scene end threw: " + e.Message); }
        }
    }
}
