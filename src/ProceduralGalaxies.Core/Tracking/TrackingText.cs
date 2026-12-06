// Display code, not generation: Math.* is fine here (docs/determinism.md applies to generation paths only).
using System;
using System.Globalization;

namespace ProceduralGalaxies.Core.Tracking
{
    /// <summary>
    /// The Tracking Station list's copy (docs/ui/ui-design.md §11 and its Tracking Station exception): star tags, "left KSP
    /// 2 h ago", the parked status prefix, Fly's note and the notice after a load. Pure and thread-safe.
    /// </summary>
    public static class TrackingText
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>Separator inside a status line ("Parked · Landed at ...").</summary>
        public const string Dot = " · ";

        /// <summary>
        /// How long ago, in the largest whole unit of KSP's clock: "just now" under a minute, then "5 min ago", "2 h ago",
        /// "3 d ago", "2 y ago". <paramref name="daySeconds"/> and <paramref name="yearSeconds"/> are KSP's (6 h and 426 d with
        /// Kerbin time, 24 h and 365 d with Earth time). A negative or unknown span (a quickload to before the park) reads
        /// "just now".
        /// </summary>
        public static string Ago(double seconds, double daySeconds, double yearSeconds)
        {
            if (double.IsNaN(seconds) || seconds < 60) return "just now";
            if (double.IsInfinity(seconds)) return "long ago";
            if (!(daySeconds > 3600)) daySeconds = 6 * 3600;
            if (!(yearSeconds > daySeconds)) yearSeconds = 426 * daySeconds;
            if (seconds < 3600) return Whole(seconds / 60) + " min ago";
            if (seconds < daySeconds) return Whole(seconds / 3600) + " h ago";
            if (seconds < yearSeconds) return Whole(seconds / daySeconds) + " d ago";
            return Whole(seconds / yearSeconds) + " y ago";
        }

        private static string Whole(double x) => Math.Floor(x).ToString("0", Inv);

        /// <summary>A star bar's tag: "home", "in KSP", or "parked, left KSP 2 h ago" ("parked" when the time is unknown).</summary>
        public static string StarTag(StarPlace place, double leftUt, double nowUt, double daySeconds, double yearSeconds)
        {
            switch (place)
            {
                case StarPlace.Home: return "home";
                case StarPlace.Loaded: return "in KSP";
                default:
                    return double.IsNaN(leftUt) || double.IsNaN(nowUt) ? "parked" : "parked, left KSP " + Ago(nowUt - leftUt, daySeconds, yearSeconds);
            }
        }

        /// <summary>A parked vessel's status line: "Parked · Landed at PG 420.0.-2-300 c".</summary>
        public static string ParkedStatus(string status) => string.IsNullOrEmpty(status) ? "Parked" : "Parked" + Dot + status;

        /// <summary>The first letter in upper case (stock's "landed at &lt;&lt;1&gt;&gt;" reads "Landed at ..." in the list).</summary>
        public static string Capitalize(string text)
        {
            if (string.IsNullOrEmpty(text) || !char.IsLower(text[0])) return text ?? "";
            return char.ToUpperInvariant(text[0]) + text.Substring(1);
        }

        /// <summary>"1 vessel", "3 vessels".</summary>
        public static string VesselCount(int n) => n.ToString("N0", Inv) + (n == 1 ? " vessel" : " vessels");

        /// <summary>
        /// The green line under a selected parked vessel: what Fly does first. <paramref name="leaving"/> is the generated
        /// system that would leave KSP (null when the pool has a free place for it), with <paramref name="leavingVessels"/>
        /// vessels that would be parked.
        /// </summary>
        public static string FlyNote(string system, string? leaving, int leavingVessels)
        {
            if (string.IsNullOrEmpty(leaving)) return "Fly loads " + system + " first, into the free slot.";
            if (leavingVessels <= 0) return "Fly loads " + system + " first, in place of " + leaving + ".";
            return "Fly loads " + system + " first, in place of " + leaving + "; " +
                   (leavingVessels == 1 ? "its vessel is parked." : "its " + leavingVessels.ToString("N0", Inv) + " vessels are parked.");
        }

        /// <summary>
        /// The notice after a load parked vessels (docs/double-pool-plan.md §8 Q3): "X left KSP; its N vessels are parked and
        /// come back when you load it again." Null when nothing was parked.
        /// </summary>
        public static string? ParkedNotice(string system, int parked)
        {
            if (parked <= 0) return null;
            return parked == 1
                ? system + " left KSP; its vessel is parked and comes back when you load it again."
                : system + " left KSP; its " + parked.ToString("N0", Inv) + " vessels are parked and come back when you load it again.";
        }
    }
}
