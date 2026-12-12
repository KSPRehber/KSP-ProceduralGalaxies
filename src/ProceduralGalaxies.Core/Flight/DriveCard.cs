using System;
using System.Globalization;
using ProceduralGalaxies.Core.Travel;

namespace ProceduralGalaxies.Core.Flight
{
    /// <summary>Where the approach guard drops a drive out for a destination (docs/flying-plan.md FD7, FD12).</summary>
    public enum DropOutKind
    {
        /// <summary>The ship is in the star's system already, or nothing is known: no drop-out.</summary>
        None,

        /// <summary>The star is not loaded (or the root is elsewhere): the drive stops at the approach radius, where the star loads.</summary>
        ApproachRadius,

        /// <summary>The star is loaded and the root is on it: the drive stops at the edge of its sphere of influence (FD12).</summary>
        SoiEdge,
    }

    /// <summary>
    /// The Travel tab's drive card (flying plan step 5): distance, where the drive drops out, and the arrival there at the
    /// drive's current and top speed, in game time and in real time at the current warp rate. Arrival means the drop-out
    /// point; the guard's slow-down near it (FD22) adds a few real seconds that the card does not count. Pure.
    /// </summary>
    public readonly struct DriveCard
    {
        private DriveCard(DropOutKind kind, double distanceM, double stopRadiusM, double toDropOutM, double speedC, double topSpeedC, double warpRate)
        {
            Kind = kind;
            DistanceM = distanceM;
            StopRadiusM = stopRadiusM;
            ToDropOutM = toDropOutM;
            SpeedC = speedC;
            TopSpeedC = topSpeedC;
            WarpRate = warpRate;
        }

        public DropOutKind Kind { get; }

        /// <summary>From the ship to the star's centre, metres; NaN when unknown.</summary>
        public double DistanceM { get; }

        /// <summary>The drop-out radius about the star (the approach radius or the SOI), metres; NaN for none.</summary>
        public double StopRadiusM { get; }

        /// <summary>Distance left to the drop-out point, metres (0 inside it).</summary>
        public double ToDropOutM { get; }

        /// <summary>The drive's speed now, in c (0 when it is not engaged).</summary>
        public double SpeedC { get; }

        /// <summary>The drive's top speed in interstellar space, in c; NaN when the drive cannot tell.</summary>
        public double TopSpeedC { get; }

        /// <summary>The time warp rate in effect (1 or more).</summary>
        public double WarpRate { get; }

        /// <summary>Game seconds to the drop-out point at the current speed; +infinity when the drive is not moving the ship.</summary>
        public double GameSecondsNow => Seconds(SpeedC);

        /// <summary>Game seconds to the drop-out point at top speed; NaN when the top speed is unknown.</summary>
        public double GameSecondsTop => double.IsNaN(TopSpeedC) ? double.NaN : Seconds(TopSpeedC);

        /// <summary>Real seconds to the drop-out point at the current speed and warp rate.</summary>
        public double RealSecondsNow => GameSecondsNow / WarpRate;

        /// <summary>Real seconds to the drop-out point at top speed and the current warp rate.</summary>
        public double RealSecondsTop => GameSecondsTop / WarpRate;

        private double Seconds(double speedC)
        {
            if (double.IsNaN(ToDropOutM)) return double.NaN;
            if (ToDropOutM <= 0) return 0;
            if (!(speedC > 0)) return double.PositiveInfinity;
            return ToDropOutM / (speedC * FlightConstants.SpeedOfLight);
        }

        /// <summary>
        /// The card for a ship <paramref name="distanceM"/> from a star with the given SOI. <paramref name="starReady"/>: the star
        /// is loaded and the root is on it (the drive stops at the SOI edge), else it stops at the approach radius.
        /// </summary>
        public static DriveCard For(double distanceM, double sphereOfInfluenceM, bool starReady, bool inStarSystem, double speedC, double topSpeedC,
            double warpRate)
        {
            double rate = warpRate >= 1 ? warpRate : 1;
            double speed = double.IsNaN(speedC) || speedC < 0 ? 0 : speedC;
            double top = topSpeedC > 0 ? topSpeedC : double.NaN;
            if (inStarSystem || double.IsNaN(distanceM) || !(sphereOfInfluenceM > 0))
                return new DriveCard(DropOutKind.None, distanceM, double.NaN, double.NaN, speed, top, rate);
            // The drive is engaged for the card's purpose: the stop it would get (FD12 at a ready star, else the approach radius).
            double stop = ApproachGuardRules.StopRadiusM(starReady, true, sphereOfInfluenceM);
            DropOutKind kind = starReady ? DropOutKind.SoiEdge : DropOutKind.ApproachRadius;
            return new DriveCard(kind, distanceM, stop, Math.Max(0, distanceM - stop), speed, top, rate);
        }
    }

    /// <summary>The drive card's text (docs/ui/ui-design.md §11: plain and direct). Pure.</summary>
    public static class DriveText
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>A warp rate as the game shows it: <c>100,000×</c>.</summary>
        public static string Rate(double rate) => rate.ToString("#,0.##", Inv) + "×";

        /// <summary>"3d 4h 12m (37s real at 100,000×)", "not moving" or "-".</summary>
        public static string Arrival(double gameSeconds, double realSeconds, double warpRate)
        {
            if (double.IsNaN(gameSeconds)) return "-";
            if (double.IsPositiveInfinity(gameSeconds)) return "Not moving";
            if (gameSeconds <= 0) return "Now";
            return TravelFormat.Duration(gameSeconds) + " (" + TravelFormat.Duration(Math.Max(1, realSeconds)) + " real at " + Rate(warpRate) + ")";
        }

        /// <summary>The drop-out cell: "Edge of Ilos's SOI" or "0.042 ly out, to load Ilos".</summary>
        public static string DropOut(DriveCard card, string starName)
        {
            string star = string.IsNullOrEmpty(starName) ? "the star" : starName;
            switch (card.Kind)
            {
                case DropOutKind.SoiEdge: return "Edge of " + star + "'s SOI";
                case DropOutKind.ApproachRadius: return FlightText.Distance(card.StopRadiusM) + " out, to load " + star;
                default: return "-";
            }
        }

        /// <summary>The card's explanation of the stop (FD12), or null when there is none.</summary>
        public static string? StopLine(DriveCard card, string starName)
        {
            string star = string.IsNullOrEmpty(starName) ? "the star" : starName;
            switch (card.Kind)
            {
                case DropOutKind.SoiEdge:
                    return "The drive drops out at the edge of " + star + "'s sphere of influence, " + FlightText.Distance(card.StopRadiusM) +
                           " from the star, and time warp goes to 1×. Engage it again to fly in.";
                case DropOutKind.ApproachRadius:
                    return "The drive drops out " + FlightText.Distance(card.StopRadiusM) + " from " + star + " while " + star +
                           " loads into KSP, then again at the edge of its sphere of influence.";
                default:
                    return null;
            }
        }

        /// <summary>The drive's state line: "Blueshift warp engine: engaged, 30 c (top 30 c)." or "...: off (top 1.52 c)."</summary>
        public static string State(string driveName, bool engaged, bool courseLocked, double speedC, double topSpeedC)
        {
            string name = string.IsNullOrEmpty(driveName) ? "Warp drive" : driveName;
            string? top = topSpeedC > 0 ? "top " + TravelFormat.FractionOfC(topSpeedC) : null;
            if (!engaged) return name + ": off" + (top != null ? " (" + top + ")." : ".");
            return name + ": engaged at " + TravelFormat.FractionOfC(Math.Max(0, speedC)) + (courseLocked ? ", course locked" : "") +
                   (top != null ? " (" + top + ")." : ".");
        }
    }
}
