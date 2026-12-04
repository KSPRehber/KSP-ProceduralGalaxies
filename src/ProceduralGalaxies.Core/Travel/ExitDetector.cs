using System;
using ProceduralGalaxies.Core.Orbits;

namespace ProceduralGalaxies.Core.Travel
{
    public enum ExitState
    {
        /// <summary>Beyond the exit radius and moving outward: the vessel has left the system.</summary>
        Exited,
        /// <summary>Inside the exit radius (or beyond it but falling back in); its orbit reaches the exit radius outbound later.</summary>
        WillExit,
        /// <summary>Its current orbit never reaches the exit radius outbound (bound with apoapsis below it).</summary>
        WillNotExit,
    }

    public readonly struct ExitStatus
    {
        public ExitStatus(ExitState state, double distanceM, double radialSpeedMps, bool isEscaping, double timeToExitS, double apoapsisM)
        {
            State = state;
            DistanceM = distanceM;
            RadialSpeedMps = radialSpeedMps;
            IsEscaping = isEscaping;
            TimeToExitS = timeToExitS;
            ApoapsisM = apoapsisM;
        }

        public ExitState State { get; }
        public bool HasExited => State == ExitState.Exited;

        /// <summary>Distance from the star (m).</summary>
        public double DistanceM { get; }

        /// <summary>Speed away from the star (m/s); negative when falling in.</summary>
        public double RadialSpeedMps { get; }

        /// <summary>True when the orbit is open (specific energy ≥ 0): the vessel escapes the star.</summary>
        public bool IsEscaping { get; }

        /// <summary>Time until the outbound crossing of the exit radius (s): 0 once exited, +∞ when it never comes, NaN if unknown.</summary>
        public double TimeToExitS { get; }

        /// <summary>Apoapsis radius (m); +∞ for open orbits, NaN if unknown.</summary>
        public double ApoapsisM { get; }
    }

    /// <summary>
    /// Decides when a cruising vessel has left its system (research 09 §4 option B step 1: r &gt; R_exit and outbound),
    /// and how long until it will, in closed form from the osculating orbit about the current star
    /// (<see cref="OrbitTiming.TimeFromPeriapsisToRadius"/>; accurate for extreme hyperbolas).
    /// </summary>
    public static class ExitDetector
    {
        /// <summary>
        /// <paramref name="position"/> and <paramref name="velocity"/> are relative to the current star (Core orbit frame or
        /// any consistent frame: only lengths and dot products are used), <paramref name="starMu"/> is its gravitational
        /// parameter and <paramref name="ut"/> the time of the state.
        /// </summary>
        public static ExitStatus Evaluate(Double3 position, Double3 velocity, double starMu, double ut, TravelSettings settings) =>
            Evaluate(position, velocity, starMu, ut, settings?.ExitRadiusM ?? throw new ArgumentNullException(nameof(settings)));

        public static ExitStatus Evaluate(Double3 position, Double3 velocity, double starMu, double ut, double exitRadiusM)
        {
            if (!(starMu > 0) || double.IsInfinity(starMu)) throw new ArgumentOutOfRangeException(nameof(starMu));
            if (!(exitRadiusM > 0)) throw new ArgumentOutOfRangeException(nameof(exitRadiusM));
            double r = position.Length;
            if (!(r > 0) || double.IsInfinity(r)) throw new ArgumentOutOfRangeException(nameof(position));
            double radial = Double3.Dot(position, velocity) / r;
            var state = new StateVector(position, velocity);
            bool escaping = state.SpecificEnergy(starMu) >= 0;

            if (r >= exitRadiusM && radial >= 0)
                return new ExitStatus(ExitState.Exited, r, radial, escaping, 0, escaping ? double.PositiveInfinity : double.NaN);

            KeplerElements el;
            try
            {
                el = KeplerElements.FromState(state, starMu, ut);
            }
            catch (ArgumentOutOfRangeException)
            {
                // Rectilinear motion (zero angular momentum): only the sign of the radial speed and the energy are known.
                ExitState guess = escaping && radial >= 0 ? ExitState.WillExit : ExitState.WillNotExit;
                return new ExitStatus(guess, r, radial, escaping, double.NaN, double.NaN);
            }

            double apo = el.ApoapsisRadius;
            double tau = OrbitTiming.TimeFromPeriapsisToRadius(el, exitRadiusM);
            if (double.IsNaN(tau))
                return new ExitStatus(ExitState.WillNotExit, r, radial, escaping, double.PositiveInfinity, apo);

            double since = el.TimeSincePeriapsis(ut);
            double t;
            if (since <= tau) t = tau - since;                              // outbound crossing still ahead on this pass
            else if (el.IsElliptic) t = el.Period - since + tau;            // next revolution (rare: beyond R_exit falling back)
            else t = double.PositiveInfinity;                               // open and past it: unreachable since radial < 0 here
            return new ExitStatus(ExitState.WillExit, r, radial, escaping, Math.Max(0, t), apo);
        }

        /// <summary>
        /// The coast a cruise adds to the trip time under the exit rule (O9, <see cref="TravelSettings.CruiseFromEscapeOrbit"/>):
        /// 0 at or beyond the exit radius; inside it, on an escape orbit and with the rule on, the time until the outbound
        /// crossing; NaN when a cruise cannot start from this state (a closed orbit inside the exit radius, the rule off, or
        /// the crossing time unknown).
        /// </summary>
        public static double CruiseCoastS(ExitStatus status, TravelSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            return CruiseCoastS(status.DistanceM, status.IsEscaping, status.TimeToExitS, settings);
        }

        internal static double CruiseCoastS(double distanceM, bool isEscaping, double timeToExitS, TravelSettings settings)
        {
            if (distanceM >= settings.ExitRadiusM) return 0;
            if (!settings.CruiseFromEscapeOrbit || !isEscaping) return double.NaN;
            return timeToExitS >= 0 && !double.IsInfinity(timeToExitS) ? timeToExitS : double.NaN;
        }
    }
}
