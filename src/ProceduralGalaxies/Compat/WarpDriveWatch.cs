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
    /// The drives of flying plan steps 5b and 5c (KSP Interstellar Extended, USI) in flight: what <see cref="BlueshiftFlight"/>
    /// does for Blueshift. Wakes the approach guard when a drive starts, stops or changes speed (the guard may sleep while
    /// the ship is slow), and records the flight when a drive starts toward a targeted star without a record (FD12; with no
    /// target star nothing guards the flight, R19). Neither drive keeps zones or a state the mod must save. One per flight
    /// scene; a few field reads per physics step for the active vessel. Main thread.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    internal sealed class WarpDriveWatch : MonoBehaviour
    {
        private readonly List<IWarpDrive> watched = new List<IWarpDrive>();
        private Vessel last;
        private bool lastEngaged;
        private double lastSpeedC;

        internal static int Wakes { get; private set; }
        internal static string LastAutoRecord { get; private set; }

        private void Start()
        {
            foreach (IWarpDrive d in WarpDrives.All)
                if (d is KspieDrive || d is UsiDrive) watched.Add(d);
            if (watched.Count == 0) enabled = false;
        }

        private void FixedUpdate()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null || !FlightGlobals.ready) return;
            bool engaged = false;
            double speed = 0;
            foreach (IWarpDrive d in watched)
            {
                try
                {
                    if (!d.IsEngaged(v)) continue;
                    engaged = true;
                    WarpDriveState s = d is IWarpDriveInfo info ? info.Read(v) : null;
                    speed = Math.Max(speed, s != null ? s.SpeedC : d.TranslationSpeedMps(v) / FlightConstants.SpeedOfLight);
                }
                catch (Exception e)
                {
                    WarpDrives.LogOnce(d, "watch", e);
                }
            }
            if (!engaged && !lastEngaged && v == last) return;
            bool changed = v != last || engaged != lastEngaged || Math.Abs(speed - lastSpeedC) > 0.01 * Math.Max(Math.Abs(lastSpeedC), 1e-3);
            if (engaged && !lastEngaged && v == last) AutoRecord(v);
            last = v;
            lastEngaged = engaged;
            lastSpeedC = speed;
            if (!changed) return;
            Wakes++;
            WarpDrives.RaiseChanged(v);
        }

        /// <summary>
        /// A drive started without a flight record: when the vessel's target is a star (its body, or the empty point of an
        /// unloaded one), the flight is recorded, so the guard stops the drive there (FD12), as for Blueshift.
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
