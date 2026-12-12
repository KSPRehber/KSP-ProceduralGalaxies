using System;
using System.Collections.Generic;

namespace ProceduralGalaxies.Flight
{
    /// <summary>
    /// A warp drive the mod can stop (docs/flying-plan.md FD12, FD13; step 5 fills in one adapter per drive mod: Blueshift,
    /// KSP Interstellar Extended, USI). Step 4 defines the hook only; a dev drive (<c>Dev/DevDrive</c>) implements it for
    /// the tests until step 5. Main thread only.
    /// </summary>
    internal interface IWarpDrive
    {
        /// <summary>Shown in logs and messages ("Blueshift warp engine").</summary>
        string Name { get; }

        /// <summary>True when the drive is engaged on <paramref name="v"/>.</summary>
        bool IsEngaged(Vessel v);

        /// <summary>
        /// How fast the drive moves the ship beyond its own orbital velocity, m/s: a drive that moves the ship by position
        /// (Blueshift) reports its speed here; one that gives the ship a real velocity reports 0, since the guard reads that
        /// velocity from the orbit.
        /// </summary>
        double TranslationSpeedMps(Vessel v);

        /// <summary>Stops the drive on <paramref name="v"/>; false when it could not. <paramref name="why"/> goes to the log.</summary>
        bool Disengage(Vessel v, string why);
    }

    /// <summary>
    /// What a drive adapter can tell beyond <see cref="IWarpDrive"/> (step 5: the drive card and the gate row). Optional: a
    /// drive without it counts as fitted only while engaged, with no speed known.
    /// </summary>
    internal interface IWarpDriveInfo
    {
        /// <summary>True when <paramref name="v"/> carries this drive (engaged or not).</summary>
        bool IsFitted(Vessel v);

        /// <summary>The state for the card and the gate; null when the vessel does not carry the drive.</summary>
        WarpDriveState Read(Vessel v);
    }

    /// <summary>
    /// For a drive that moves the ship by position: the direction it moves it, when that is not the control part's up (USI
    /// moves the active vessel along its own part's up). Optional; the course watch (R19) takes the control part's up without it.
    /// </summary>
    internal interface IWarpDriveCourse
    {
        /// <summary>The unit direction in world space the drive moves <paramref name="v"/> now, or null when unknown.</summary>
        Vector3d? TranslationDirection(Vessel v);
    }

    /// <summary>One vessel's warp drive as the card and the gate show it.</summary>
    internal sealed class WarpDriveState
    {
        internal string Name;
        internal bool Engaged;

        /// <summary>The drive cruises through time warp with its velocity in the orbit (Blueshift's "course locked").</summary>
        internal bool CourseLocked;

        /// <summary>Speed now, in c (0 when not moving the ship).</summary>
        internal double SpeedC;

        /// <summary>Top speed in interstellar space at full throttle, in c; NaN when unknown.</summary>
        internal double TopSpeedC = double.NaN;

        /// <summary>A short reason the drive cannot move the ship now ("needs altitude"), or null.</summary>
        internal string Problem;
    }

    /// <summary>The registered drive adapters, and the guard's way to ask them (FD13: drives off for the mod's own actions).</summary>
    internal static class WarpDrives
    {
        private static readonly List<IWarpDrive> drives = new List<IWarpDrive>();

        /// <summary>Raised when a drive is engaged, changes speed or stops (the approach guard wakes up).</summary>
        internal static event Action<Vessel> Changed;

        internal static IReadOnlyList<IWarpDrive> All => drives;

        internal static void Register(IWarpDrive drive)
        {
            if (drive == null || drives.Contains(drive)) return;
            drives.Add(drive);
            Log.Info("Warp drives: " + drive.Name + " registered.");
        }

        internal static void Unregister(IWarpDrive drive) => drives.Remove(drive);

        /// <summary>The first engaged drive on <paramref name="v"/>, or null. An adapter that throws is skipped (and logged once).</summary>
        internal static IWarpDrive EngagedOn(Vessel v)
        {
            if (v == null) return null;
            foreach (IWarpDrive d in drives)
            {
                try
                {
                    if (d.IsEngaged(v)) return d;
                }
                catch (Exception e)
                {
                    LogOnce(d, "IsEngaged", e);
                }
            }
            return null;
        }

        /// <summary>Extra speed from engaged drives that move the ship by position (0 for none).</summary>
        internal static double TranslationSpeedMps(Vessel v)
        {
            IWarpDrive d = EngagedOn(v);
            if (d == null) return 0;
            try
            {
                double s = d.TranslationSpeedMps(v);
                return double.IsNaN(s) || s < 0 ? 0 : s;
            }
            catch (Exception e)
            {
                LogOnce(d, "TranslationSpeedMps", e);
                return 0;
            }
        }

        /// <summary>The engaged drive's direction of travel by position (<see cref="IWarpDriveCourse"/>), or null when it gives none.</summary>
        internal static Vector3d? TranslationDirection(Vessel v)
        {
            if (!(EngagedOn(v) is IWarpDriveCourse d)) return null;
            try
            {
                Vector3d? dir = d.TranslationDirection(v);
                return dir.HasValue && dir.Value.sqrMagnitude > 0.5 ? dir : null;
            }
            catch (Exception e)
            {
                LogOnce((IWarpDrive)d, "TranslationDirection", e);
                return null;
            }
        }

        /// <summary>
        /// The drive fitted to <paramref name="v"/> (the engaged one first), or null for none. An adapter that throws is skipped
        /// (and logged once).
        /// </summary>
        internal static WarpDriveState Describe(Vessel v)
        {
            if (v == null) return null;
            WarpDriveState fitted = null;
            foreach (IWarpDrive d in drives)
            {
                try
                {
                    WarpDriveState s;
                    if (d is IWarpDriveInfo info)
                    {
                        if (!info.IsFitted(v)) continue;
                        s = info.Read(v);
                    }
                    else
                        s = d.IsEngaged(v) ? new WarpDriveState { Name = d.Name, Engaged = true, SpeedC = d.TranslationSpeedMps(v) / Core.Flight.FlightConstants.SpeedOfLight } : null;
                    if (s == null) continue;
                    if (s.Engaged) return s;
                    if (fitted == null) fitted = s;
                }
                catch (Exception e)
                {
                    LogOnce(d, "Describe", e);
                }
            }
            return fitted;
        }

        /// <summary>FD12, FD13: stops every engaged drive on <paramref name="v"/>; the names of those stopped.</summary>
        internal static List<string> DisengageAll(Vessel v, string why)
        {
            var stopped = new List<string>();
            if (v == null) return stopped;
            foreach (IWarpDrive d in drives)
            {
                try
                {
                    if (!d.IsEngaged(v)) continue;
                    if (d.Disengage(v, why)) stopped.Add(d.Name);
                    else Log.Warn("Warp drives: " + d.Name + " did not disengage on '" + v.vesselName + "' (" + why + ").");
                }
                catch (Exception e)
                {
                    LogOnce(d, "Disengage", e);
                }
            }
            if (stopped.Count > 0)
            {
                Log.Info("Warp drives: disengaged " + string.Join(", ", stopped.ToArray()) + " on '" + v.vesselName + "' (" + why + ").");
                RaiseChanged(v);
            }
            return stopped;
        }

        internal static void RaiseChanged(Vessel v) => Changed?.Invoke(v);

        private static readonly HashSet<string> logged = new HashSet<string>();

        internal static void LogOnce(IWarpDrive d, string what, Exception e)
        {
            if (logged.Add(d.Name + what)) Log.Error("Warp drives: " + d.Name + "." + what + " threw: " + e);
        }
    }
}
