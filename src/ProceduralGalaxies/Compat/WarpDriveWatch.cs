using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Flight;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Flight;
using ProceduralGalaxies.Swap;
using UnityEngine;

namespace ProceduralGalaxies.Compat
{
    /// <summary>
    /// The warp drive mods in flight (flying plan step 5: Blueshift, KSP Interstellar Extended, USI), one watch for all:
    /// <list type="bullet">
    /// <item>wakes the approach guard and the course watch when the active vessel's drive starts, stops or changes speed, or
    /// locks its course (the guard may sleep while the ship is slow);</item>
    /// <item>records the flight when a drive starts toward a targeted star without a record (FD12; with no target the course
    /// watch looks ahead instead, R19);</item>
    /// <item>Blueshift: rebuilds its zones at flight start and after each in-flight load, and gives saved cruises back at
    /// flight start and when a vessel goes off rails (<see cref="DriveCruises"/>, R20);</item>
    /// <item>KSPIE: a drive works only for the active vessel (R34). A ship that stops being the active vessel, a ship that
    /// is not the active one at flight start, and one that goes on rails while not active (still on rails a physics step
    /// later: KSPIE's own start and stop take a ship on and off rails at once) have their drive stopped (the warp velocity
    /// off, their own velocity kept). USI moves only the active vessel by itself.</item>
    /// </list>
    /// One per flight scene; a few field reads per physics step for the active vessel. Main thread.
    /// <para>Runs late in each physics step, after the drives' own, and just before the guard (R32 at BetterTimeWarp's
    /// rates): a speed a drive sets in its FixedUpdate is seen, and the warp cut, before the next step moves the ship.</para>
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    [DefaultExecutionOrder(ApproachGuard.ExecutionOrder - 1)]
    internal sealed class WarpDriveWatch : MonoBehaviour
    {
        private readonly List<IWarpDrive> watched = new List<IWarpDrive>();
        private readonly List<Vessel> notActive = new List<Vessel>();
        private Vessel last;
        private bool lastEngaged, lastLocked;
        private double lastSpeedC;
        private bool switched;

        internal static int Wakes { get; private set; }
        internal static string LastAutoRecord { get; private set; }

        private void Start()
        {
            foreach (IWarpDrive d in WarpDrives.All)
                if (d is BlueshiftDrive || d is KspieDrive || d is UsiDrive) watched.Add(d);
            if (watched.Count == 0)
            {
                enabled = false;
                return;
            }
            GameEvents.onFlightReady.Add(OnFlightReady);
            GameEvents.onVesselGoOffRails.Add(OnOffRails);
            GameEvents.onVesselGoOnRails.Add(OnOnRails);
            GameEvents.onVesselChange.Add(OnVesselChange);
            SystemLoader.Loaded += OnSystemLoaded;
        }

        private void OnDestroy()
        {
            GameEvents.onFlightReady.Remove(OnFlightReady);
            GameEvents.onVesselGoOffRails.Remove(OnOffRails);
            GameEvents.onVesselGoOnRails.Remove(OnOnRails);
            GameEvents.onVesselChange.Remove(OnVesselChange);
            SystemLoader.Loaded -= OnSystemLoaded;
        }

        private void OnFlightReady()
        {
            // The root and this scene's systems are in place: Blueshift built its zones at scene start, before the mod placed
            // them; build them again (cheap), then give saved cruises back.
            if (BlueshiftDrive.Instance != null)
            {
                BlueshiftDrive.Instance.RefreshZones("flight start");
                DriveCruises.ApplyAll("flight start");
            }
            KspieDrive.Instance?.StopAllBut(FlightGlobals.ActiveVessel, "not the active vessel at flight start");
        }

        private void OnOffRails(Vessel v)
        {
            if (BlueshiftDrive.Instance != null) DriveCruises.Apply(v, "loaded");
        }

        // The stops wait for the next physics step: not inside KSP's packing or its vessel switch.
        private void OnOnRails(Vessel v)
        {
            if (KspieDrive.Working && v != null && v != FlightGlobals.ActiveVessel && !notActive.Contains(v)) notActive.Add(v);
        }

        private void OnVesselChange(Vessel v) => switched = KspieDrive.Working;

        private void OnSystemLoaded(SystemLoader.LoadOutcome o) => BlueshiftDrive.Instance?.RefreshZones("loaded " + o?.Name);

        private void FixedUpdate()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null || !FlightGlobals.ready) return;
            StopNotActive(v);
            bool engaged = false, locked = false;
            double speed = 0;
            foreach (IWarpDrive d in watched)
            {
                try
                {
                    if (!d.IsEngaged(v)) continue;
                    engaged = true;
                    WarpDriveState s = d is IWarpDriveInfo info ? info.Read(v) : null;
                    locked |= s != null && s.CourseLocked;
                    speed = Math.Max(speed, s != null ? s.SpeedC : d.TranslationSpeedMps(v) / FlightConstants.SpeedOfLight);
                }
                catch (Exception e)
                {
                    WarpDrives.LogOnce(d, "watch", e);
                }
            }
            if (!engaged && !lastEngaged && v == last) return;
            bool changed = v != last || engaged != lastEngaged || locked != lastLocked ||
                           Math.Abs(speed - lastSpeedC) > 0.01 * Math.Max(Math.Abs(lastSpeedC), 1e-3);
            if (engaged && !lastEngaged && v == last) AutoRecord(v);
            last = v;
            lastEngaged = engaged;
            lastLocked = locked;
            lastSpeedC = speed;
            if (!changed) return;
            Wakes++;
            WarpDrives.RaiseChanged(v);
        }

        /// <summary>R34: KSPIE's drives on the ships that are not the active vessel (after a switch, or gone on rails), stopped.</summary>
        private void StopNotActive(Vessel active)
        {
            KspieDrive k = KspieDrive.Instance;
            if (k == null || (!switched && notActive.Count == 0)) return;
            if (switched)
            {
                switched = false;
                k.StopAllBut(active, "no longer the active vessel");
            }
            // A copy: KSPIE's stop takes a loaded ship on and off rails, which comes back here through OnOnRails. Only a ship
            // still on rails a step later: KSPIE's own start, stop and speed change take it on and off rails at once.
            var ships = new List<Vessel>(notActive);
            notActive.Clear();
            foreach (Vessel n in ships)
                if (n != null && n != active && n.packed) k.StopNotActive(n, "on rails, not the active vessel");
        }

        /// <summary>
        /// A drive started without a flight record: when the vessel's target is a star (its body, or the empty point of an
        /// unloaded one), the flight is recorded, so the guard stops the drive there (FD12). With no target star the course
        /// watch looks for one on the ship's course (R19).
        /// </summary>
        private static void AutoRecord(Vessel v)
        {
            if (FlightRecords.For(v) != null || FlightGlobals.fetch == null) return;
            ITargetable t = FlightGlobals.fetch.VesselTarget;
            Vbid star = null;
            if (t is StarTarget st) star = st.Star;
            else if (t is CelestialBody b && b.isStar) star = Pool.OriginRoot.IdOf(b);
            if (star == null || StarPlaces.InSystemOf(v, star)) return;
            FlightRecords.Point(v, star, FlightRecord.SourceDrive);
            LastAutoRecord = star + " for '" + v.vesselName + "'";
            Log.Info("Warp drives: engaged toward the target " + StarPlaces.NameOf(star) + "; flight recorded so the drive stops at its SOI edge.");
        }
    }
}
