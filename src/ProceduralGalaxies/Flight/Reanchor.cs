using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using ProceduralGalaxies.Core.Flight;
using ProceduralGalaxies.Pool;
using UnityEngine;

namespace ProceduralGalaxies.Flight
{
    /// <summary>
    /// FD18 in flight (docs/flying-plan.md step 4, STATUS R6): a ship far out in the gap (more than 1e16 m from the root,
    /// where a position's double spacing passes 2 m) re-anchors the root on itself by a flight reload, so the ships near it
    /// keep exact places (2 mm). Offered as "Re-anchor here" in the Travel tab; automatic before a second vessel is undocked
    /// (the undock waits for the reload and then runs), and once another vessel is loaded near the active one there.
    /// Main thread.
    /// </summary>
    internal static class Reanchor
    {
        /// <summary>The active vessel's distance from the root when it is in the gap; NaN otherwise.</summary>
        internal static double FromRootM(Vessel v)
        {
            if (v == null || v.orbit == null || OriginRoot.Body == null || v.mainBody != OriginRoot.Body) return double.NaN;
            return OriginRoot.ReadPos(v.orbit, Planetarium.GetUniversalTime()).magnitude;
        }

        /// <summary>True when "Re-anchor here" is offered for <paramref name="v"/> (in the gap, more than 1e16 m from the root).</summary>
        internal static bool Offered(Vessel v)
        {
            double r = FromRootM(v);
            return ReanchorRules.Offer(!double.IsNaN(r), r);
        }

        /// <summary>Why "Re-anchor here" cannot run now, or null.</summary>
        internal static string WhyNot(Vessel v)
        {
            if (v == null) return "Only in flight.";
            if (!Offered(v)) return "Only far out in deep space (more than " + FlightText.Distance(FlightConstants.DeepSpaceReanchorM) + " from the frame's centre).";
            return FlightReload.WhyNot(v);
        }

        /// <summary>Re-anchors on <paramref name="v"/> by reload; null when it started, else why not.</summary>
        internal static string Now(Vessel v, string why)
        {
            string no = WhyNot(v);
            if (no != null) return no;
            double r = FromRootM(v);
            ScreenMessages.PostScreenMessage("Re-anchoring on " + FlightRecords.ShownName(v) + ": reloading flight.", 4f, ScreenMessageStyle.UPPER_CENTER);
            Log.Info("Re-anchor: on '" + v.vesselName + "' " + r.ToString("E4", CultureInfo.InvariantCulture) + " m from the root (" + why + "); spacing there " +
                     ReanchorRules.StepAtM(r).ToString("F3", CultureInfo.InvariantCulture) + " m");
            Count++;
            LastWhy = why;
            return FlightReload.Start(v, "re-anchor (" + why + ")", null, selfAnchor: true);
        }

        internal static int Count { get; private set; }
        internal static string LastWhy { get; private set; }

        // ---- the undock that waits for the reload

        /// <summary>An undock held back for the re-anchor: the vessel, the part (persistentId) and the action.</summary>
        internal sealed class Held
        {
            public Guid Vessel;
            public uint Part;
            public string Action;
            public float At;
        }

        internal static Held Pending { get; set; }

        /// <summary>The last held undock's outcome (dev readout).</summary>
        internal static string LastHeld { get; set; }

        /// <summary>
        /// Called by the undock prefixes: true when the undock may go on now; false when it waits for a re-anchor first (the
        /// reload has started, and the undock runs after it).
        /// </summary>
        internal static bool AllowUndock(Part part, string action)
        {
            if (part == null || part.vessel == null || part.vessel != FlightGlobals.ActiveVessel) return true;
            if (Running) return true; // our own resumed undock
            Vessel v = part.vessel;
            if (!Offered(v)) return true;
            string why = FlightReload.WhyNot(v);
            if (why != null)
            {
                Log.Warn("Re-anchor: '" + v.vesselName + "' undocks far out without a re-anchor: " + why);
                return true;
            }
            Pending = new Held { Vessel = v.id, Part = part.persistentId, Action = action, At = Time.realtimeSinceStartup };
            string err = Now(v, "before " + action);
            if (err != null)
            {
                Pending = null;
                Log.Warn("Re-anchor: could not re-anchor before " + action + ": " + err);
                return true;
            }
            return false;
        }

        internal static bool Running { get; set; }
    }

    /// <summary>
    /// Runs the held undock after the re-anchor, and the automatic re-anchor once another vessel is loaded near the active
    /// one far out in the gap (FD18). One per flight scene.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    internal sealed class ReanchorWatch : MonoBehaviour
    {
        /// <summary>How long the near vessel must have been loaded, and the throttle closed, before the automatic re-anchor.</summary>
        internal const float SettleSeconds = 2f;

        /// <summary>How near a loaded vessel counts (stock's default unpack range is 2.3 km; the load range is 2.5 km).</summary>
        internal const double NearM = 2500;

        private float settledSince = -1;
        private float nextCheck;
        internal static string LastAuto { get; private set; }

        private void Start() => StartCoroutine(ResumeHeld());

        private IEnumerator ResumeHeld()
        {
            Reanchor.Held h = Reanchor.Pending;
            if (h == null) yield break;
            Reanchor.Pending = null;
            // Wait for the vessel to be placed and off rails (a reload starts it packed).
            float until = Time.realtimeSinceStartup + 20f;
            Vessel v = null;
            while (Time.realtimeSinceStartup < until)
            {
                v = FlightGlobals.ActiveVessel;
                if (FlightGlobals.ready && v != null && v.id == h.Vessel && !v.packed) break;
                yield return null;
            }
            for (int i = 0; i < 25; i++) yield return null; // half a second more for the joints to settle
            Part p = v != null && v.id == h.Vessel ? v.parts.Find(x => x.persistentId == h.Part) : null;
            ModuleDockingNode node = p != null ? p.FindModuleImplementing<ModuleDockingNode>() : null;
            if (node == null)
            {
                Reanchor.LastHeld = h.Action + ": the docking port was not found after the reload";
                ScreenMessages.PostScreenMessage("Re-anchored. Undock again to finish.", 5f, ScreenMessageStyle.UPPER_CENTER);
                Log.Warn("Re-anchor: " + Reanchor.LastHeld);
                yield break;
            }
            Reanchor.Running = true;
            try
            {
                if (h.Action == "Undock") node.Undock();
                else if (h.Action == "UndockSameVessel") node.UndockSameVessel();
                else node.Decouple();
                Reanchor.LastHeld = h.Action + " run after the re-anchor";
                Log.Info("Re-anchor: " + Reanchor.LastHeld + " on part " + h.Part);
            }
            catch (Exception e)
            {
                Reanchor.LastHeld = h.Action + " failed after the re-anchor: " + e.Message;
                Log.Error("Re-anchor: " + Reanchor.LastHeld);
                ScreenMessages.PostScreenMessage("Re-anchored. Undock again to finish.", 5f, ScreenMessageStyle.UPPER_CENTER);
            }
            finally
            {
                Reanchor.Running = false;
            }
        }

        private void Update()
        {
            if (Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + 0.25f;
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null || !FlightGlobals.ready || !Reanchor.Offered(v))
            {
                settledSince = -1;
                return;
            }
            Vessel near = NearVessel(v);
            bool calm = near != null && !v.packed && TimeWarp.CurrentRateIndex == 0 && v.ctrlState != null && v.ctrlState.mainThrottle <= 0.001f &&
                        WarpDrives.EngagedOn(v) == null && FlightReload.WhyNot(v) == null;
            if (!calm)
            {
                settledSince = -1;
                return;
            }
            if (settledSince < 0) settledSince = Time.unscaledTime;
            if (Time.unscaledTime - settledSince < SettleSeconds) return;
            settledSince = -1;
            LastAuto = "'" + near.vesselName + "' " + (near.GetWorldPos3D() - v.GetWorldPos3D()).magnitude.ToString("F0", CultureInfo.InvariantCulture) + " m away";
            string why = Reanchor.Now(v, "vessel near: " + near.vesselName);
            if (why != null) Log.Warn("Re-anchor: automatic re-anchor refused: " + why);
        }

        /// <summary>A loaded vessel (not debris, not a flag) within <see cref="NearM"/> of <paramref name="v"/>, or null.</summary>
        internal static Vessel NearVessel(Vessel v)
        {
            List<Vessel> loaded = FlightGlobals.VesselsLoaded;
            if (loaded == null) return null;
            Vector3d at = v.GetWorldPos3D();
            foreach (Vessel o in loaded)
            {
                if (o == null || o == v || o.vesselType == VesselType.Debris || o.vesselType == VesselType.Flag || o.vesselType == VesselType.SpaceObject) continue;
                if ((o.GetWorldPos3D() - at).magnitude <= NearM) return o;
            }
            return null;
        }
    }

    /// <summary>
    /// FD18: an undock far out in the gap waits for a re-anchor (<see cref="Reanchor.AllowUndock"/>): the reload runs first,
    /// then the same port undocks. Skipping the KSPEvent leaves the ports docked (decompile 1.12.5: ModuleDockingNode.Undock,
    /// UndockSameVessel and Decouple each do their whole work in the method).
    /// </summary>
    [HarmonyPatch(typeof(ModuleDockingNode), nameof(ModuleDockingNode.Undock))]
    internal static class Reanchor_Undock
    {
        private static bool Prefix(ModuleDockingNode __instance) => Reanchor.AllowUndock(__instance.part, "Undock");
    }

    [HarmonyPatch(typeof(ModuleDockingNode), nameof(ModuleDockingNode.UndockSameVessel))]
    internal static class Reanchor_UndockSameVessel
    {
        private static bool Prefix(ModuleDockingNode __instance) => Reanchor.AllowUndock(__instance.part, "UndockSameVessel");
    }

    [HarmonyPatch(typeof(ModuleDockingNode), nameof(ModuleDockingNode.Decouple))]
    internal static class Reanchor_Decouple
    {
        private static bool Prefix(ModuleDockingNode __instance) => Reanchor.AllowUndock(__instance.part, "Decouple");
    }
}
