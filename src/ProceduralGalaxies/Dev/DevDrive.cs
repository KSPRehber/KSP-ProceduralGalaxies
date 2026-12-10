#if PG_AGENT_BRIDGE
using System;
using System.Globalization;
using ProceduralGalaxies.Core.Flight;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Flight;
using ProceduralGalaxies.Pool;
using UnityEngine;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// A stand-in warp drive for flying plan step 4's tests until step 5 brings real ones: it gives the active ship a real
    /// velocity of <c>speed</c> toward a star on top of the ship's own (its base velocity), as probe F0.x did with
    /// <c>SetShipOrbit</c> about the root; disengaging gives the base velocity back, plus <c>keep</c> m/s toward the star (to
    /// carry the ship on into the SOI, as a real drive leaves it moving). Its state rides in the flight record
    /// (<see cref="FlightRecord.Drive"/>), so a save and reload mid-flight keeps it engaged. Only a ship in the gap (about
    /// the root). Main thread.
    /// </summary>
    internal sealed class DevDrive : IWarpDrive
    {
        internal static readonly DevDrive Instance = new DevDrive();
        private const string Prefix = "dev";

        private Guid vessel;
        private bool engaged;
        private double speedMps, keepMps;
        private Vector3d dir, baseVel;

        internal static double LastJumpM { get; private set; } = double.NaN;

        public string Name => "Dev drive";

        public bool IsEngaged(Vessel v) => engaged && v != null && v.id == vessel;

        public double TranslationSpeedMps(Vessel v) => 0; // a real velocity: the guard reads it from the orbit

        public bool Disengage(Vessel v, string why)
        {
            if (!IsEngaged(v)) return false;
            engaged = false;
            string err = SetVelocity(v, baseVel + dir * keepMps);
            Save(v);
            Log.Info("Dev drive: off on '" + v.vesselName + "' (" + why + "); kept " + keepMps.ToString("F0", CultureInfo.InvariantCulture) + " m/s toward the target" +
                     (err != null ? "; " + err : ""));
            return err == null;
        }

        internal Vector3d Direction => dir;
        internal double SpeedMps => speedMps;
        internal double KeepMps => keepMps;
        internal bool Engaged => engaged;

        /// <summary>Engages toward <paramref name="star"/>, aimed <paramref name="aimOffsetM"/> to the side of its centre; null when on.</summary>
        internal string Engage(Vessel v, Vbid star, double speed, double keep, double aimOffsetM)
        {
            if (v == null || OriginRoot.Body == null) return "Only in flight.";
            if (v.mainBody != OriginRoot.Body) return "Place the vessel in the gap first (it orbits " + v.mainBody?.bodyName + ").";
            if (!StarPlaces.WorldPosition(star, out Vector3d starWorld)) return "The star's place is not known.";
            double ut = Planetarium.GetUniversalTime();
            Vector3d pos = OriginRoot.ReadPos(v.orbit, ut);
            Vector3d at = V(OriginRoot.LayoutOfWorld(starWorld));
            Vector3d to = at - pos;
            Vector3d side = Vector3d.Cross(to, new Vector3d(0, 0, 1));
            if (side.sqrMagnitude < 1e-6 * to.sqrMagnitude) side = Vector3d.Cross(to, new Vector3d(1, 0, 0));
            Vector3d aim = at + side.normalized * aimOffsetM;
            if (!IsEngaged(v)) baseVel = OriginRoot.ReadVel(v.orbit, ut);
            dir = (aim - pos).normalized;
            speedMps = speed;
            keepMps = keep;
            vessel = v.id;
            engaged = true;
            FlightRecord r = FlightRecords.For(v);
            if (r == null || !r.Star.Equals(star)) FlightRecords.Point(v, star, FlightRecord.SourceDev);
            string err = SetVelocity(v, baseVel + dir * speedMps);
            if (err != null)
            {
                engaged = false;
                return err;
            }
            Save(v);
            WarpDrives.RaiseChanged(v);
            Log.Info("Dev drive: on for '" + v.vesselName + "' at " + (speed / FlightConstants.SpeedOfLight).ToString("F2", CultureInfo.InvariantCulture) + " c toward " +
                     star + " (" + to.magnitude.ToString("E4", CultureInfo.InvariantCulture) + " m), aimed " + aimOffsetM.ToString("E2", CultureInfo.InvariantCulture) + " m aside");
            return null;
        }

        /// <summary>
        /// R32 at BetterTimeWarp's rates: the drive's speed changed with time warp kept, as a real drive does under warp
        /// (Blueshift leaving a star's zone, KSPIE's speed buttons). On rails the vessel's orbit is rewritten in place (the ship
        /// keeps its place and its course), and the guard is told at once, as the drive watch tells it. Null when done.
        /// </summary>
        internal string SetSpeedKeepingWarp(Vessel v, double speed)
        {
            if (!IsEngaged(v)) return "The dev drive is off.";
            if (v != FlightGlobals.ActiveVessel || !v.packed || v.orbit == null || OriginRoot.Body == null) return "Only the active vessel on rails (under time warp).";
            double ut = Planetarium.GetUniversalTime();
            Vector3d pos = OriginRoot.ReadPos(v.orbit, ut);
            speedMps = speed;
            v.orbit.UpdateFromFixedVectors(pos, baseVel + dir * speedMps, OriginRoot.Body, ut);
            Save(v);
            WarpDrives.RaiseChanged(v);
            Log.Info("Dev drive: speed set to " + (speed / FlightConstants.SpeedOfLight).ToString("F2", CultureInfo.InvariantCulture) + " c under " +
                     TimeWarp.CurrentRate.ToString("0", CultureInfo.InvariantCulture) + "× (warp kept)");
            return null;
        }

        /// <summary>
        /// Sets the active vessel's velocity about the root, its place kept (<c>FlightGlobals.SetShipOrbit</c> with the
        /// elements of a temporary orbit, then the frame-safety reset, as probe F0.x). Null when done.
        /// </summary>
        internal static string SetVelocity(Vessel v, Vector3d vel)
        {
            CelestialBody root = OriginRoot.Body;
            if (v == null || root == null || v != FlightGlobals.ActiveVessel) return "Only the active vessel.";
            double ut = Planetarium.GetUniversalTime();
            Vector3d pos = OriginRoot.ReadPos(v.orbit, ut);
            return SetState(v, pos, vel, root, ut);
        }

        /// <summary>Puts the active vessel at <paramref name="pos"/> with <paramref name="vel"/> about <paramref name="reference"/> (layout frame).</summary>
        internal static string SetState(Vessel v, Vector3d pos, Vector3d vel, CelestialBody reference, double ut)
        {
            var o = new Orbit();
            o.UpdateFromFixedVectors(pos, vel, reference, ut);
            if (o.semiMajorAxis == 0 || double.IsNaN(o.semiMajorAxis) || double.IsNaN(o.eccentricity)) return "Orbit not finite: sma " + o.semiMajorAxis + ", ecc " + o.eccentricity;
            if (TimeWarp.CurrentRateIndex != 0) TimeWarp.SetRate(0, true, false);
            // M1-VERIFY (probe F0.x on exp-root): SetShipOrbit about the root takes a 30 c hyperbola without errors at 1× or on rails.
            FlightGlobals.fetch.SetShipOrbit(reference.flightGlobalsIndex, o.eccentricity, o.semiMajorAxis, o.inclination, o.LAN, o.meanAnomalyAtEpoch, o.argumentOfPeriapsis, 0);
            PhysicsFixes.FrameSafety.AfterSwap();
            LastJumpM = v.orbit != null ? (OriginRoot.ReadPos(v.orbit, ut) - pos).magnitude : double.NaN;
            return null;
        }

        /// <summary>Writes the state into the vessel's flight record (Engage writes a dev record when it has none).</summary>
        private void Save(Vessel v)
        {
            string text = string.Join(" ", new[]
            {
                Prefix, engaged ? "1" : "0", G(speedMps), G(keepMps), G(dir.x), G(dir.y), G(dir.z), G(baseVel.x), G(baseVel.y), G(baseVel.z),
            });
            FlightRecords.SetDrive(v, text);
        }

        /// <summary>At flight start: the state from the active vessel's record (a save and reload keeps the drive on).</summary>
        internal void Restore(Vessel v)
        {
            engaged = false;
            FlightRecord r = FlightRecords.For(v);
            if (r?.Drive == null) return;
            string[] p = r.Drive.Split(' ');
            if (p.Length != 10 || p[0] != Prefix) return;
            vessel = v.id;
            engaged = p[1] == "1";
            speedMps = D(p[2]);
            keepMps = D(p[3]);
            dir = new Vector3d(D(p[4]), D(p[5]), D(p[6]));
            baseVel = new Vector3d(D(p[7]), D(p[8]), D(p[9]));
            if (engaged) Log.Info("Dev drive: restored engaged for '" + v.vesselName + "' at " + (speedMps / FlightConstants.SpeedOfLight).ToString("F2", CultureInfo.InvariantCulture) + " c");
        }

        private static string G(double d) => d.ToString("R", CultureInfo.InvariantCulture);

        private static double D(string s) => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);

        private static Vector3d V(Core.Orbits.Double3 d) => new Vector3d(d.X, d.Y, d.Z);
    }

    /// <summary>Registers the dev drive and restores its state at each flight start (dev builds only).</summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    internal sealed class DevDriveHost : MonoBehaviour
    {
        private void Start()
        {
            WarpDrives.Register(DevDrive.Instance);
            GameEvents.onFlightReady.Add(OnReady);
            GameEvents.onVesselChange.Add(OnChange);
        }

        private void OnDestroy()
        {
            GameEvents.onFlightReady.Remove(OnReady);
            GameEvents.onVesselChange.Remove(OnChange);
        }

        private void OnReady() => DevDrive.Instance.Restore(FlightGlobals.ActiveVessel);

        private void OnChange(Vessel v) => DevDrive.Instance.Restore(v);
    }
}
#endif
