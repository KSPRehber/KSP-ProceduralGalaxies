using System;
using System.Collections.Generic;
using System.Globalization;

namespace ProceduralGalaxies.Core.Travel
{
    /// <summary>
    /// Plain snapshot of everything the gate needs (research 09 §6 step 1, ui-design §6.5 check table). The plugin fills
    /// it from the active vessel every tick; this module never touches KSP.
    /// </summary>
    public sealed class TravelGateInput
    {
        public TravelMode Mode { get; set; }

        /// <summary>True when a destination star is selected.</summary>
        public bool HasDestination { get; set; }

        /// <summary>True when the selected destination is the system the vessel is in now.</summary>
        public bool DestinationIsCurrentSystem { get; set; }

        /// <summary>False when the destination exists but cannot be travelled to (e.g. it failed to materialize).</summary>
        public bool DestinationValid { get; set; } = true;

        /// <summary>Why the destination is invalid (shown verbatim); used only when <see cref="DestinationValid"/> is false.</summary>
        public string? DestinationProblem { get; set; }

        /// <summary>Destination name for messages; may be null.</summary>
        public string? DestinationName { get; set; }

        /// <summary>Name of the current star, for messages ("2.1 Gm from Hjalmar's Star").</summary>
        public string? CurrentStarName { get; set; }

        public bool Landed { get; set; }
        public bool Splashed { get; set; }
        public bool InAtmosphere { get; set; }

        /// <summary>The vessel's altitude above its reference body's surface (m); NaN when unknown.</summary>
        public double AltitudeM { get; set; } = double.NaN;

        /// <summary>
        /// The altitude below which KSP moves the vessel with its reference body's rotation (KSP's
        /// <c>CelestialBody.inverseRotThresholdAltitude</c>; 0 when the body does not rotate). A trip starts only above it
        /// (owner, 2026-12-04, research 25 §4.6). NaN, the default, leaves the row out: callers that do not know KSP's
        /// value get the five rows they had before.
        /// </summary>
        public double RotatingFrameAltitudeM { get; set; } = double.NaN;

        /// <summary><c>TimeWarp.CurrentRate</c>: 1 means no warp.</summary>
        public double WarpRate { get; set; } = 1;

        public int ManeuverNodeCount { get; set; }

        /// <summary>Other loaded, undocked vessels within <see cref="TravelSettings.NearbyVesselRangeM"/>.</summary>
        public int NearbyLoadedVesselCount { get; set; }

        /// <summary>True when the vessel's reference body is the current star (required for a cruise).</summary>
        public bool OrbitsCurrentStar { get; set; }

        /// <summary>Name of the vessel's current reference body when it is not the star, for messages.</summary>
        public string? ReferenceBodyName { get; set; }

        /// <summary>Distance from the current star's centre (m).</summary>
        public double DistanceFromStarM { get; set; }

        /// <summary>
        /// True when the vessel's orbit about the current star is open (<see cref="ExitStatus.IsEscaping"/>). Used by the
        /// cruise row under <see cref="TravelSettings.CruiseFromEscapeOrbit"/> (O9).
        /// </summary>
        public bool IsEscaping { get; set; }

        /// <summary>Time until the outbound crossing of the exit radius (s, <see cref="ExitStatus.TimeToExitS"/>); NaN when unknown.</summary>
        public double TimeToExitS { get; set; } = double.NaN;

        /// <summary>Other vessels in the current system that will be parked in the save (warning only).</summary>
        public int VesselsToParkCount { get; set; }

        /// <summary>
        /// Name of the star whose vessels are parked (the loaded system, <see cref="TripRoute.ParkedSystem"/>), for the
        /// parking warning; null means the current star. They differ on a trip from home to a system that is not loaded.
        /// </summary>
        public string? ParkedSystemName { get; set; }

        /// <summary>Distance to the destination (ly), for the jump range check; NaN when unknown.</summary>
        public double DestinationDistanceLy { get; set; } = double.NaN;

        /// <summary>
        /// The warp drive fitted to the vessel ("Blueshift warp engine"), or null for none: the "Warp drive off" row is present
        /// only when one is fitted (docs/flying-plan.md FD13).
        /// </summary>
        public string? WarpDriveName { get; set; }

        /// <summary>The fitted warp drive is moving the ship (or about to: throttle up), so a trip must wait for it to stop.</summary>
        public bool WarpDriveEngaged { get; set; }

        /// <summary>The drive's course is locked (it cruises through time warp); for the row's detail only.</summary>
        public bool WarpDriveCourseLocked { get; set; }

        /// <summary>
        /// Copies the <see cref="ExitDetector"/> result
        /// (the vessel's state about the current star) into <see cref="DistanceFromStarM"/>, <see cref="IsEscaping"/> and
        /// <see cref="TimeToExitS"/>.
        /// </summary>
        public void ApplyExitStatus(ExitStatus status)
        {
            DistanceFromStarM = status.DistanceM;
            IsEscaping = status.IsEscaping;
            TimeToExitS = status.TimeToExitS;
        }
    }

    /// <summary>Identifies a checklist row (stable, for the UI's pass/fail signature).</summary>
    public enum TravelCheckId
    {
        NotLanded = 0,
        NotInAtmosphere = 1,
        WarpAtOne = 2,
        NoManeuverNodes = 3,
        NoNearbyVessels = 4,
        /// <summary>The cruise row: beyond the exit radius, or (O9) on an escape orbit. Its label says which rule is on.</summary>
        BeyondExitRadius = 5,
        /// <summary>
        /// Above the reference body's rotating-frame altitude (<see cref="TravelGateInput.RotatingFrameAltitudeM"/>); only
        /// present when that value is known.
        /// </summary>
        AboveRotatingFrame = 6,
        /// <summary>
        /// The vessel's warp drive is not engaged (flying plan FD13); only present when a drive is fitted
        /// (<see cref="TravelGateInput.WarpDriveName"/>).
        /// </summary>
        WarpDriveOff = 7,
    }

    /// <summary>One "Before you go" row: label, pass/fail, muted detail line and an optional fix button.</summary>
    public sealed class TravelCheck
    {
        public TravelCheck(TravelCheckId id, string label, bool passed, string detail, string? fixLabel)
        {
            Id = id;
            Label = label;
            Passed = passed;
            Detail = detail;
            FixLabel = fixLabel;
        }

        public TravelCheckId Id { get; }
        public string Label { get; }
        public bool Passed { get; }
        public string Detail { get; }

        /// <summary>Caption of the fix button ("Set 1×", "Delete nodes") when failed and fixable; otherwise null.</summary>
        public string? FixLabel { get; }
    }

    public sealed class TravelGateResult
    {
        internal TravelGateResult(IReadOnlyList<TravelCheck> checks, IReadOnlyList<string> blocking, IReadOnlyList<string> warnings,
            string actionCaption, string confirmLabel, int signature, double exitCoastS)
        {
            Checks = checks;
            BlockingReasons = blocking;
            Warnings = warnings;
            ActionCaption = actionCaption;
            ConfirmLabel = confirmLabel;
            Signature = signature;
            ExitCoastS = exitCoastS;
        }

        /// <summary>
        /// For a cruise, the coast to the exit radius the trip adds (s, O9): 0 beyond the exit radius, the time to reach it on
        /// an escape orbit, NaN when the cruise row fails. Pass it to <see cref="TripPlanner.Plan"/>. 0 for a jump.
        /// </summary>
        public double ExitCoastS { get; }

        /// <summary>
        /// The checklist rows in display order (the altitude row only when its threshold is known, the exit-radius row only
        /// for a cruise).
        /// </summary>
        public IReadOnlyList<TravelCheck> Checks { get; }

        /// <summary>Everything that stops the trip, as user-facing sentences. Empty when the trip may start.</summary>
        public IReadOnlyList<string> BlockingReasons { get; }

        /// <summary>Things the player should know but that do not block.</summary>
        public IReadOnlyList<string> Warnings { get; }

        public bool CanTravel => BlockingReasons.Count == 0;

        /// <summary>
        /// "Review trip" when allowed; otherwise the disabled button's reason: "Choose a destination first" or
        /// "Resolve the checks above" (ui-design §6.5, §11).
        /// </summary>
        public string ActionCaption { get; }

        /// <summary>The confirm window's primary button: "Engage cruise" or "Engage jump".</summary>
        public string ConfirmLabel { get; }

        /// <summary>
        /// Pass/fail signature: the UI re-renders the section only when this changes. Bit (2·id) set = row present,
        /// bit (2·id + 1) = row passed; bit 30 = destination ok.
        /// </summary>
        public int Signature { get; }
    }

    /// <summary>Pure precondition check for starting a trip (research 09 §6 step 1; ui-design §6.5).</summary>
    public static class TravelGate
    {
        /// <summary>The cruise row's fix when the orbit reaches the exit radius later: stock's warp to that moment.</summary>
        public const string WarpToExitLabel = "Warp to the exit radius";

        /// <summary>The "Warp drive off" row's fix: stops the drive (flying plan FD13).</summary>
        public const string DisengageLabel = "Disengage";

        public const string ReviewCaption = "Review trip";
        public const string ChooseDestinationCaption = "Choose a destination first";
        public const string ResolveChecksCaption = "Resolve the checks above";

        public static TravelGateResult Evaluate(TravelGateInput input, TravelSettings settings)
        {
            if (input == null) throw new ArgumentNullException(nameof(input));
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            var inv = CultureInfo.InvariantCulture;
            var checks = new List<TravelCheck>(7);
            var blocking = new List<string>();
            var warnings = new List<string>();
            string star = string.IsNullOrEmpty(input.CurrentStarName) ? "the star" : input.CurrentStarName!;

            // --- Destination (shown in the Selection row, not the checklist) -----------------------------------
            bool destinationOk = true;
            if (!input.HasDestination)
            {
                destinationOk = false;
                blocking.Add("Choose a destination first.");
            }
            else if (input.DestinationIsCurrentSystem)
            {
                destinationOk = false;
                blocking.Add("The destination is the system you are in.");
            }
            else if (!input.DestinationValid)
            {
                destinationOk = false;
                blocking.Add(string.IsNullOrEmpty(input.DestinationProblem) ? "The destination cannot be reached." : input.DestinationProblem!);
            }
            else if (input.Mode == TravelMode.Jump && input.DestinationDistanceLy > settings.JumpMaxRangeLy)
            {
                destinationOk = false;
                blocking.Add("The destination is " + TravelFormat.LightYears(input.DestinationDistanceLy) + " away; a jump reaches " +
                             TravelFormat.LightYears(settings.JumpMaxRangeLy) + ".");
            }

            // --- Checklist ----------------------------------------------------------------------------------------
            bool landedOk = !input.Landed && !input.Splashed;
            Add(checks, blocking, new TravelCheck(TravelCheckId.NotLanded, "Not landed or splashed down", landedOk,
                input.Landed ? "The vessel is landed. Take off first." : input.Splashed ? "The vessel is splashed down. Take off first." : "In flight.",
                null));

            Add(checks, blocking, new TravelCheck(TravelCheckId.NotInAtmosphere, "Not in an atmosphere", !input.InAtmosphere,
                input.InAtmosphere ? "Climb above the atmosphere first." : "Outside any atmosphere.", null));

            double minAlt = input.RotatingFrameAltitudeM;
            if (!double.IsNaN(minAlt))
            {
                double alt = input.AltitudeM;
                bool known = !double.IsNaN(alt);
                bool above = minAlt <= 0 || (known && alt > minAlt);
                string detail = minAlt <= 0 ? "No minimum altitude here."
                    : !known ? "The vessel's altitude is not known."
                    : above ? "Altitude " + TravelFormat.Distance(alt) + "; the minimum here is " + TravelFormat.Distance(minAlt) + "."
                    : "Altitude " + TravelFormat.Distance(alt) + ". Climb above " + TravelFormat.Distance(minAlt) + " first.";
                Add(checks, blocking, new TravelCheck(TravelCheckId.AboveRotatingFrame, "Above the minimum altitude", above, detail, null));
            }

            bool warpOk = input.WarpRate <= 1.0 + 1e-9;
            Add(checks, blocking, new TravelCheck(TravelCheckId.WarpAtOne, "Time warp at 1×", warpOk,
                warpOk ? "No time warp." : "Time warp is at " + input.WarpRate.ToString("#,0.##", inv) + "×.", warpOk ? null : "Set 1×"));

            // Flying plan FD13: a trip reloads flight and moves the ship; a warp drive must not be moving it then.
            if (!string.IsNullOrEmpty(input.WarpDriveName))
            {
                bool off = !input.WarpDriveEngaged;
                string drive = input.WarpDriveName!;
                string detail = off
                    ? "The " + drive + " is not engaged."
                    : "The " + drive + " is engaged" + (input.WarpDriveCourseLocked ? " with its course locked" : "") + ". Disengage it first.";
                Add(checks, blocking, new TravelCheck(TravelCheckId.WarpDriveOff, "Warp drive off", off, detail, off ? null : DisengageLabel));
            }

            int nodes = Math.Max(0, input.ManeuverNodeCount);
            Add(checks, blocking, new TravelCheck(TravelCheckId.NoManeuverNodes, "No maneuver nodes", nodes == 0,
                nodes == 0 ? "No nodes planned." : Plural(nodes, "maneuver node is", "maneuver nodes are") + " planned.",
                nodes == 0 ? null : "Delete nodes"));

            int near = Math.Max(0, input.NearbyLoadedVesselCount);
            string range = TravelFormat.Distance(settings.NearbyVesselRangeM);
            Add(checks, blocking, new TravelCheck(TravelCheckId.NoNearbyVessels, "No other loaded vessels within " + range, near == 0,
                near == 0 ? "No vessels nearby." : Plural(near, "other vessel is", "other vessels are") + " loaded within " + range + ". Move away or dock first.",
                null));

            double exitCoast = 0;
            if (input.Mode == TravelMode.Cruise)
            {
                double d = input.DistanceFromStarM;
                bool far = d >= settings.ExitRadiusM;
                bool rule = settings.CruiseFromEscapeOrbit;
                exitCoast = input.OrbitsCurrentStar
                    ? ExitDetector.CruiseCoastS(d, input.IsEscaping, input.TimeToExitS, settings)
                    : double.NaN;
                bool ok = !double.IsNaN(exitCoast);
                string detail;
                if (!input.OrbitsCurrentStar)
                    detail = "Leave " + (string.IsNullOrEmpty(input.ReferenceBodyName) ? "the planet" : input.ReferenceBodyName) +
                             "'s sphere of influence first; the exit radius is " + TravelFormat.Distance(settings.ExitRadiusM) + " from " + star + ".";
                else if (far)
                    detail = TravelFormat.Distance(d) + " from " + star + ", beyond the exit radius.";
                else if (ok)
                    detail = "On an escape orbit, " + TravelFormat.Distance(d) + " from " + star + ". Reaching the exit radius takes " +
                             TravelFormat.Duration(exitCoast) + ", added to the travel time.";
                else if (rule && input.IsEscaping)
                    detail = "On an escape orbit, but the time to reach the exit radius is not known.";
                else
                    detail = TravelFormat.Distance(d) + " from " + star + "; the exit radius is " + TravelFormat.Distance(settings.ExitRadiusM) + ".";
                string label = rule ? "On an escape orbit or beyond the exit radius" : "Beyond the exit radius";
                // An orbit that crosses the exit radius later can be warped there (P4 step 3, TravelTransaction.WarpToExit).
                bool warpable = !ok && input.OrbitsCurrentStar && !far && input.TimeToExitS > 0 && !double.IsInfinity(input.TimeToExitS);
                Add(checks, blocking, new TravelCheck(TravelCheckId.BeyondExitRadius, label, ok, detail, warpable ? WarpToExitLabel : null));
            }

            // --- Warnings -----------------------------------------------------------------------------------------
            if (input.VesselsToParkCount > 0)
                warnings.Add(Plural(input.VesselsToParkCount, "other vessel", "other vessels") + " around " +
                             (string.IsNullOrEmpty(input.ParkedSystemName) ? star : input.ParkedSystemName) + " will be parked in the save.");
            warnings.Add("Revert to launch is not available after this.");

            int signature = destinationOk ? 1 << 30 : 0;
            foreach (TravelCheck c in checks)
            {
                signature |= 1 << (2 * (int)c.Id);
                if (c.Passed) signature |= 1 << (2 * (int)c.Id + 1);
            }

            string caption = !input.HasDestination ? ChooseDestinationCaption : blocking.Count > 0 ? ResolveChecksCaption : ReviewCaption;
            return new TravelGateResult(checks, blocking, warnings, caption, ConfirmLabel(input.Mode), signature, exitCoast);
        }

        /// <summary>"Engage cruise" / "Engage jump".</summary>
        public static string ConfirmLabel(TravelMode mode) => mode == TravelMode.Cruise ? "Engage cruise" : "Engage jump";

        private static void Add(List<TravelCheck> checks, List<string> blocking, TravelCheck check)
        {
            checks.Add(check);
            if (!check.Passed) blocking.Add(check.Detail);
        }

        private static string Plural(int n, string one, string many) =>
            n.ToString(CultureInfo.InvariantCulture) + " " + (n == 1 ? one : many);
    }
}
