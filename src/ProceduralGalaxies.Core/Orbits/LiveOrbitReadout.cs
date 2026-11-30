// Orbit math (display and physics), NOT seeded generation. See docs/determinism.md: the generation
// determinism rules do not apply here. Nothing that feeds galaxy generation may use this namespace.
namespace ProceduralGalaxies.Core.Orbits
{
    /// <summary>
    /// The live values a body/vessel list row shows, computed purely from elements at a time t
    /// (never from Unity transforms; docs/research/02-physics-quirks.md, "Live UI"). Cheap enough to
    /// recompute every UI refresh; thread-safe.
    /// </summary>
    public readonly struct LiveOrbitReadout
    {
        /// <summary>Distance from the reference body's centre (m).</summary>
        public readonly double Radius;
        /// <summary>Radius minus the reference body's radius (m).</summary>
        public readonly double Altitude;
        /// <summary>Orbital speed relative to the reference body (m/s).</summary>
        public readonly double Speed;
        /// <summary>True anomaly (rad), in (−π, π].</summary>
        public readonly double TrueAnomaly;
        /// <summary>Time to the next periapsis (s); negative after periapsis on open orbits.</summary>
        public readonly double TimeToPeriapsis;
        /// <summary>Time to the next apoapsis (s); NaN on open orbits.</summary>
        public readonly double TimeToApoapsis;
        /// <summary>Period (s); +∞ on open orbits.</summary>
        public readonly double Period;
        /// <summary>Periapsis altitude above the body radius (m).</summary>
        public readonly double PeriapsisAltitude;
        /// <summary>Apoapsis altitude above the body radius (m); +∞ on open orbits.</summary>
        public readonly double ApoapsisAltitude;
        public readonly double Eccentricity;

        private LiveOrbitReadout(double radius, double altitude, double speed, double trueAnomaly, double timeToPeriapsis,
            double timeToApoapsis, double period, double periapsisAltitude, double apoapsisAltitude, double eccentricity)
        {
            Radius = radius;
            Altitude = altitude;
            Speed = speed;
            TrueAnomaly = trueAnomaly;
            TimeToPeriapsis = timeToPeriapsis;
            TimeToApoapsis = timeToApoapsis;
            Period = period;
            PeriapsisAltitude = periapsisAltitude;
            ApoapsisAltitude = apoapsisAltitude;
            Eccentricity = eccentricity;
        }

        /// <param name="elements">The orbit.</param>
        /// <param name="ut">Universal time (s).</param>
        /// <param name="bodyRadius">Radius of the reference body (m) for altitudes; 0 gives radii.</param>
        public static LiveOrbitReadout Compute(in KeplerElements elements, double ut, double bodyRadius)
        {
            StateVector s = elements.StateAt(ut);
            double r = s.Position.Length;
            return new LiveOrbitReadout(
                r,
                r - bodyRadius,
                s.Velocity.Length,
                elements.TrueAnomalyAt(ut),
                OrbitTiming.TimeToPeriapsis(elements, ut),
                OrbitTiming.TimeToApoapsis(elements, ut),
                elements.Period,
                elements.PeriapsisRadius - bodyRadius,
                elements.ApoapsisRadius - bodyRadius,
                elements.Eccentricity);
        }
    }
}
