using System;
using System.Globalization;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Travel;

namespace ProceduralGalaxies.Core.Flight
{
    /// <summary>Where a straight course passes a star at its closest (R36's course cue).</summary>
    public readonly struct CourseApproach
    {
        public CourseApproach(double alongM, double timeS, double missM, double sphereOfInfluenceM)
        {
            AlongM = alongM;
            TimeS = timeS;
            MissM = missM;
            SphereOfInfluenceM = sphereOfInfluenceM;
        }

        /// <summary>Distance along the course to the closest point, metres; 0 or less when the star is behind the ship.</summary>
        public double AlongM { get; }

        /// <summary>Game seconds to the closest point at the present speed; NaN when the star is behind or the ship is still.</summary>
        public double TimeS { get; }

        /// <summary>How far the course passes from the star's centre at its closest (the distance now when it is behind), metres.</summary>
        public double MissM { get; }

        public double SphereOfInfluenceM { get; }

        /// <summary>The closest point is still ahead.</summary>
        public bool Ahead => AlongM > 0 && !double.IsNaN(TimeS);

        /// <summary>The course ahead passes inside the star's sphere of influence, so the guard stops there (FD12, R19).</summary>
        public bool Enters => Ahead && MissM < SphereOfInfluenceM;
    }

    /// <summary>
    /// R36: what replaces the orbit lines at drive speed in the gap. Stock draws a ship's orbit about the root (a hyperbola with
    /// an eccentricity near 4e22 at 30 c) from float points 1e17 m apart, so the lines and their markers jump at every
    /// physics step; the mod hides them while the ship cruises and draws a straight course line with a closest-approach marker
    /// instead (Flight/CruiseView.cs). Pure.
    /// </summary>
    public static class CourseCue
    {
        /// <summary>
        /// Speed about the root above which a ship counts as cruising at drive speed even with no drive engaged, m/s (0.033 c).
        /// No rocket comes near it: a fast interplanetary ship makes 1e4 to 1e5 m/s (the dev routes' fastest keeps 1e5), and
        /// stars move about the root at 10 m/s or less. The slowest drive step (KSP Interstellar Extended's 0.001 c,
        /// 3e5 m/s) is under it, but that drive is engaged, which counts on its own.
        /// </summary>
        public const double DriveSpeedMps = 1e7;

        /// <summary>True when the ship cruises at drive speed: a drive engaged, or a speed about the root over <see cref="DriveSpeedMps"/>.</summary>
        public static bool IsCruise(bool driveEngaged, double speedMps) =>
            driveEngaged || (!double.IsNaN(speedMps) && Math.Abs(speedMps) > DriveSpeedMps);

        /// <summary>
        /// Where the straight course from <paramref name="shipM"/> at <paramref name="velocityMps"/> passes closest to a star at
        /// <paramref name="starM"/> (one frame for all three; the star's own motion, 10 m/s or less, is left out).
        /// </summary>
        public static CourseApproach Closest(Double3 shipM, Double3 velocityMps, Double3 starM, double sphereOfInfluenceM)
        {
            Double3 m = starM - shipM;
            double speed = velocityMps.Length;
            if (!(speed > 0) || double.IsInfinity(speed)) return new CourseApproach(0, double.NaN, m.Length, sphereOfInfluenceM);
            Double3 d = velocityMps / speed;
            double along = Double3.Dot(m, d);
            if (!(along > 0)) return new CourseApproach(along, double.NaN, m.Length, sphereOfInfluenceM);
            double miss = (m - d * along).Length;
            return new CourseApproach(along, along / speed, miss, sphereOfInfluenceM);
        }

        /// <summary>
        /// The marker's label, three plain lines, the verdict first: "Ilos: will enter its SOI" or "Ilos: will miss its SOI
        /// by 22,400.0 Gm"; where the course passes it ("passes 310.0 Gm from it (SOI 4,000.0 Gm)"); and when ("closest in
        /// 41d 2h 3m, 36s at 100,000x"). Behind the ship: "Ilos: moving away, 1.204 ly now". With no sphere of influence
        /// known, the name alone on the first line.
        /// </summary>
        public static string Label(string starName, CourseApproach a, double warpRate)
        {
            string name = string.IsNullOrEmpty(starName) ? "A star" : starName;
            if (!a.Ahead) return name + ": moving away, " + FlightText.Distance(a.MissM) + " now";
            bool soiKnown = a.SphereOfInfluenceM > 0 && !double.IsInfinity(a.SphereOfInfluenceM);
            string first = !soiKnown ? name
                : a.Enters ? name + ": will enter its SOI"
                : name + ": will miss its SOI by " + FlightText.Distance(a.MissM - a.SphereOfInfluenceM);
            string passes = "passes " + FlightText.Distance(a.MissM) + " from it" + (soiKnown ? " (SOI " + FlightText.Distance(a.SphereOfInfluenceM) + ")" : "");
            string when = "closest in " + TravelFormat.Duration(a.TimeS);
            if (warpRate > 1.001 && !double.IsInfinity(warpRate))
                when += ", " + TravelFormat.Duration(a.TimeS / warpRate) + " at " + warpRate.ToString("#,0", CultureInfo.InvariantCulture) + "x";
            return first + "\n" + passes + "\n" + when;
        }
    }
}
