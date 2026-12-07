using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Astro;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;

namespace ProceduralGalaxies.Core.Travel
{
    /// <summary>The destination star values the planner needs, in KSP units (as materialized into the ProxyStar slot).</summary>
    public sealed class TripStar
    {
        public TripStar(Vbid id, GalaxyPosition position, double gravParameter, double radiusM, double sphereOfInfluenceM,
            double planetZoneInnerM = 0, double planetZoneOuterM = 0, string? name = null, IReadOnlyList<ArrivalBody>? bodies = null)
        {
            if (!(gravParameter > 0) || double.IsInfinity(gravParameter)) throw new ArgumentOutOfRangeException(nameof(gravParameter));
            if (!(radiusM > 0) || double.IsInfinity(radiusM)) throw new ArgumentOutOfRangeException(nameof(radiusM));
            if (!(sphereOfInfluenceM > radiusM)) throw new ArgumentOutOfRangeException(nameof(sphereOfInfluenceM));
            if (!(planetZoneInnerM >= 0) || !(planetZoneOuterM >= planetZoneInnerM) || double.IsInfinity(planetZoneOuterM))
                throw new ArgumentOutOfRangeException(nameof(planetZoneOuterM), "Planet zone must be 0 <= inner <= outer < infinity.");
            Id = id ?? throw new ArgumentNullException(nameof(id));
            Position = position;
            GravParameter = gravParameter;
            RadiusM = radiusM;
            SphereOfInfluenceM = sphereOfInfluenceM;
            PlanetZoneInnerM = planetZoneInnerM;
            PlanetZoneOuterM = planetZoneOuterM;
            Name = name;
            Bodies = bodies ?? Array.Empty<ArrivalBody>();
        }

        /// <summary>
        /// From the materialized star spec and its planets: the planet zone spans the lowest planet periapsis to the highest
        /// planet apoapsis, and every orbiting body becomes an <see cref="ArrivalBody"/> for the clearance check.
        /// <paramref name="sphereOfInfluenceM"/> overrides the spec's SOI (pass the ProxyStar SOI, or +∞ for the root star).
        /// </summary>
        public static TripStar FromSpecs(KspBodySpec star, GalaxyPosition position, IEnumerable<KspBodySpec>? bodies = null,
            double? sphereOfInfluenceM = null)
        {
            if (star == null) throw new ArgumentNullException(nameof(star));
            double inner = double.PositiveInfinity, outer = 0;
            if (bodies != null)
                foreach (KspBodySpec b in bodies)
                {
                    if (b.Role != KspBodyRole.Planet || b.Orbit == null) continue;
                    inner = Math.Min(inner, b.Orbit.PeriapsisM);
                    outer = Math.Max(outer, b.Orbit.ApoapsisM);
                }
            if (double.IsPositiveInfinity(inner)) inner = 0;
            return new TripStar(star.Id, position, star.GravParameter, star.RadiusM, sphereOfInfluenceM ?? star.SphereOfInfluenceM,
                inner, outer, star.DisplayName, ArrivalBody.FromSpecs(star, bodies));
        }

        public Vbid Id { get; }
        public GalaxyPosition Position { get; }
        public double GravParameter { get; }
        public double RadiusM { get; }

        /// <summary>The star's SOI (m): the ProxyStar's explicit SOI, or +∞ for the root.</summary>
        public double SphereOfInfluenceM { get; }

        /// <summary>Lowest planet periapsis (m); 0 with <see cref="PlanetZoneOuterM"/> 0 when the system has no planets.</summary>
        public double PlanetZoneInnerM { get; }

        /// <summary>Highest planet apoapsis (m).</summary>
        public double PlanetZoneOuterM { get; }

        public bool HasPlanetZone => PlanetZoneOuterM > 0;
        public string? Name { get; }

        /// <summary>
        /// The bodies the arrival must keep clear of (parents first; empty when unknown). For home the plugin builds them from
        /// KSP's own orbits with <see cref="ArrivalBody.FromKsp"/>.
        /// </summary>
        public IReadOnlyList<ArrivalBody> Bodies { get; }
    }

    /// <summary>Everything the Travel screen and the swap need for one trip.</summary>
    public sealed class TripPlan
    {
        internal TripPlan(TravelMode mode, Vbid origin, TripStar destination, double distanceLy, double travelDistanceM, double cruiseSpeedMps,
            double exitCoastS, double interstellarDurationS, double departureUt, double departureDeltaVMps, double arrivalDeltaVMps,
            ArrivalPlan? arrival, ArrivalClearanceReport clearance, IReadOnlyList<string> issues, IReadOnlyList<string> warnings,
            TargetedArrival? target = null)
        {
            Clearance = clearance;
            ExitCoastS = exitCoastS;
            InterstellarDurationS = interstellarDurationS;
            Target = target;
            ArrivalDelayS = target != null ? target.DelayS : 0;
            double durationS = exitCoastS + interstellarDurationS + ArrivalDelayS;
            Mode = mode;
            Origin = origin;
            Destination = destination;
            DistanceLy = distanceLy;
            TravelDistanceM = travelDistanceM;
            CruiseSpeedMps = cruiseSpeedMps;
            DurationS = durationS;
            DepartureUt = departureUt;
            DepartureDeltaVMps = departureDeltaVMps;
            ArrivalDeltaVMps = arrivalDeltaVMps;
            Arrival = arrival;
            Issues = issues;
            Warnings = warnings;
        }

        public TravelMode Mode { get; }
        public Vbid Origin { get; }
        public TripStar Destination { get; }

        /// <summary>Star-to-star distance (real ly, for display).</summary>
        public double DistanceLy { get; }

        /// <summary>Distance used for travel time (m): real distance × <see cref="TravelSettings.InterstellarDistanceScale"/>.</summary>
        public double TravelDistanceM { get; }

        /// <summary>Cruise speed (m/s); NaN for a jump.</summary>
        public double CruiseSpeedMps { get; }

        /// <summary>
        /// UT skipped by the trip (s): "Travel time" for a cruise, "Time skipped" for a jump:
        /// <see cref="ExitCoastS"/> + <see cref="InterstellarDurationS"/> + <see cref="ArrivalDelayS"/>.
        /// </summary>
        public double DurationS { get; }

        /// <summary>
        /// The coast from the vessel's position out to the exit radius that a cruise adds (s, O9): 0 when it starts beyond
        /// the exit radius, and always 0 for a jump.
        /// </summary>
        public double ExitCoastS { get; }

        /// <summary>The star-to-star part of <see cref="DurationS"/> (s): distance / cruise speed, or the jump's fixed time.</summary>
        public double InterstellarDurationS { get; }

        /// <summary>"Arrive at a planet" (P4 step 6): the aimed arrival, or null for the usual arrival at the star.</summary>
        public TargetedArrival? Target { get; }

        /// <summary>The wait added so the planet is at the meeting point (s; part of <see cref="DurationS"/>, 0 without a target).</summary>
        public double ArrivalDelayS { get; }

        public double DepartureUt { get; }
        public double ArrivalUt => DepartureUt + DurationS;
        public double DepartureDeltaVMps { get; }
        public double ArrivalDeltaVMps { get; }

        /// <summary>The pre-aimed arrival; null only when the plan failed before aiming.</summary>
        public ArrivalPlan? Arrival { get; }

        /// <summary>What the clearance check found (<see cref="ArrivalClearanceReport.NotChecked"/> without destination bodies).</summary>
        public ArrivalClearanceReport Clearance { get; }

        /// <summary>Blocking problems (user-facing). Empty when the trip can be taken.</summary>
        public IReadOnlyList<string> Issues { get; }

        public IReadOnlyList<string> Warnings { get; }
        public bool IsValid => Issues.Count == 0 && Arrival != null;
    }

    /// <summary>
    /// Distance, duration, arrival UT and the pre-aimed arrival hyperbola for a trip (research 09 §6 step 3).
    /// <para>Frame convention (P5, <see cref="Sky.SkyFrame"/>): each system's orbit frame is turned from the galactic axes
    /// by its own <c>R_sys</c>, the same rotation the sky uses. The incoming asymptote is the galactic travel direction in
    /// the destination's frame, so a traveller arrives from where its origin star appears in the destination's sky.</para>
    /// </summary>
    public sealed class TripPlanner
    {
        /// <summary>A cruise's issue when its coast to the exit radius is not known (the gate's cruise row says why).</summary>
        public const string CoastUnknownIssue = "The time to reach the exit radius is not known.";

        /// <summary>A cruise's issue when the vessel's orbit never reaches the exit radius (the gate's cruise row says why).</summary>
        public const string CoastNeverIssue = "The vessel's orbit never reaches the exit radius.";

        private readonly TravelSettings _settings;
        private readonly GalaxyParameters _galaxy;

        public TripPlanner(TravelSettings settings, GalaxyParameters galaxy)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _galaxy = galaxy ?? throw new ArgumentNullException(nameof(galaxy));
        }

        public TravelSettings Settings => _settings;

        /// <summary>
        /// How close to the star an arrival aimed at <paramref name="body"/> may pass: the usual safe distance
        /// (<see cref="TravelSettings.MinPeriapsisStarRadii"/>), or half the planet's own closest distance when the planet orbits
        /// inside it (compact systems), never under two star radii.
        /// </summary>
        public static double TargetFloorM(TripStar destination, ArrivalBody body, TravelSettings s) =>
            Math.Max(2 * destination.RadiusM, Math.Min(s.MinPeriapsisStarRadii * destination.RadiusM, 0.5 * body.Orbit.PeriapsisRadius));

        /// <summary>UT skipped by a trip of <paramref name="distanceLy"/> real light-years in <paramref name="mode"/> (s).</summary>
        public double DurationFor(TravelMode mode, double distanceLy)
        {
            if (mode == TravelMode.Jump) return _settings.JumpDurationS;
            return distanceLy * _settings.InterstellarDistanceScale * Units.LightYear / _settings.CruiseSpeedMps;
        }

        /// <summary>
        /// Plans a trip from the star at <paramref name="originPosition"/> to <paramref name="destination"/>, leaving at
        /// <paramref name="departureUt"/> (the UT of the swap). <paramref name="requestedPeriapsisM"/> overrides the
        /// preferred arrival periapsis (still clamped to the safe range). <paramref name="exitCoastS"/> is a cruise's coast
        /// from the vessel's position out to the exit radius (O9: <see cref="TravelGateResult.ExitCoastS"/> or
        /// <see cref="ExitDetector.CruiseCoastS(ExitStatus, TravelSettings)"/>); it is added to the trip time and the UT
        /// checks. NaN, negative or infinite blocks a cruise. Jumps ignore it.
        /// </summary>
        public TripPlan Plan(TravelMode mode, Vbid origin, GalaxyPosition originPosition, TripStar destination, double departureUt,
            double? requestedPeriapsisM = null, double exitCoastS = 0, ArrivalTarget? target = null)
        {
            if (origin == null) throw new ArgumentNullException(nameof(origin));
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            var issues = new List<string>();
            var warnings = new List<string>();
            TravelSettings s = _settings;
            string destName = string.IsNullOrEmpty(destination.Name) ? "the destination" : destination.Name!;

            if (double.IsNaN(departureUt) || double.IsInfinity(departureUt) || departureUt < 0)
                issues.Add("The departure time is not valid.");
            if (origin.Equals(destination.Id))
                issues.Add("The destination is the system you are in.");

            var (dx, dy, dz) = originPosition.DeltaTo(destination.Position, _galaxy);
            var delta = new Double3(dx, dy, dz);
            double distanceLy = delta.Length;
            if (!(distanceLy > 0))
                issues.Add("The destination is at the same position as the current star.");
            if (mode == TravelMode.Jump && distanceLy > s.JumpMaxRangeLy)
                issues.Add(destName + " is " + TravelFormat.LightYears(distanceLy) + " away; a jump reaches " +
                           TravelFormat.LightYears(s.JumpMaxRangeLy) + ".");

            double travelM = distanceLy * s.InterstellarDistanceScale * Units.LightYear;
            double coast = 0;
            if (mode == TravelMode.Cruise)
            {
                if (double.IsNaN(exitCoastS) || exitCoastS < 0)
                    issues.Add(CoastUnknownIssue);
                else if (double.IsInfinity(exitCoastS))
                    issues.Add(CoastNeverIssue);
                else
                    coast = exitCoastS;
            }
            double interstellar = DurationFor(mode, distanceLy);
            double duration = coast + interstellar;

            // "Arrive at a planet" (P4 step 6): aimed first, since its delay joins the trip's time for the limits below.
            TargetedArrival? targeted = null;
            if (target != null && distanceLy > 0)
            {
                int bi = target.IndexIn(destination.Bodies);
                if (bi < 0)
                    issues.Add((target.Name ?? "That body") + " is not a planet of " + destName + ".");
                else
                {
                    ArrivalBody body = destination.Bodies[bi];
                    if (double.IsNaN(body.GravParameter) || double.IsNaN(body.RadiusM))
                        issues.Add(body.Name + "'s size and gravity are not known, so the arrival cannot be aimed at it.");
                    else
                    {
                        Double3 incomingT = Sky.SkyFrame.GalacticToSystem(delta / distanceLy, Sky.SkyFrame.ForSystem(destination.Id));
                        double alt = target.AltitudeM ?? ArrivalTarget.DefaultAltitudeFraction * body.RadiusM;
                        targeted = ArrivalTargeting.Aim(destination.GravParameter, incomingT, body, body.GravParameter, body.RadiusM, alt,
                            s.EntryRadiusM, departureUt + duration, Math.Max(TravelSettings.MinimumExcessSpeedMps, s.ArrivalExcessSpeedMps),
                            TravelSettings.MinimumExcessSpeedMps, out string? why, TargetFloorM(destination, body, s));
                        if (targeted == null) issues.Add(why ?? "The arrival cannot be aimed at " + body.Name + ".");
                        else duration += targeted.DelayS;
                    }
                }
            }
            double cruise = mode == TravelMode.Cruise ? s.CruiseSpeedMps : double.NaN;
            if (duration > s.MaxTripDurationS)
                issues.Add("The trip would skip " + TravelFormat.Duration(duration) + "; the limit is " + TravelFormat.Duration(s.MaxTripDurationS) + ".");
            double arrivalUt = departureUt + duration;
            if (arrivalUt > s.MaxUniversalTimeS)
                issues.Add("Arrival would be at " + TravelFormat.Date(arrivalUt) + ", past the game's time limit of " +
                           TravelFormat.Date(s.MaxUniversalTimeS) + ".");

            // --- Entry radius inside the target SOI ---------------------------------------------------------------
            double entryR = s.EntryRadiusM;
            double soiLimit = (1 - s.EntrySoiMarginFraction) * destination.SphereOfInfluenceM;
            if (entryR >= soiLimit)
                issues.Add("The entry radius " + TravelFormat.Distance(entryR) + " is not inside " + destName + "'s sphere of influence (" +
                           TravelFormat.Distance(destination.SphereOfInfluenceM) + ") with margin.");
            if (destination.HasPlanetZone && entryR < destination.PlanetZoneOuterM)
                warnings.Add("You arrive inside the orbit of the outermost planet.");

            // --- Periapsis: outside the star, inside the planet zone ----------------------------------------------
            double qMin = s.MinPeriapsisStarRadii * destination.RadiusM;
            double qMax = 0.5 * entryR;
            double q = requestedPeriapsisM ?? s.PreferredPeriapsisM;
            if (!(q > 0) || double.IsInfinity(q)) q = s.PreferredPeriapsisM;
            if (destination.HasPlanetZone) q = Math.Max(destination.PlanetZoneInnerM, Math.Min(destination.PlanetZoneOuterM, q));
            if (q < qMin) q = qMin;
            if (q > qMax)
            {
                q = qMax;
                // An arrival aimed at a planet has its own periapsis (the planet's distance): no warning about this one.
                if (targeted == null) warnings.Add("The arrival periapsis is limited to half the entry radius.");
            }
            if (qMin > qMax)
                issues.Add("The entry radius is too close to " + destName + " for a safe arrival.");

            double excess = Math.Max(TravelSettings.MinimumExcessSpeedMps, s.ArrivalExcessSpeedMps);

            ArrivalPlan? arrival = null;
            ArrivalClearanceReport clearance = ArrivalClearanceReport.NotChecked;
            if (targeted != null)
            {
                arrival = targeted.Plan;
                // The path is meant to enter the target's sphere: check it against every other body.
                IReadOnlyList<ArrivalBody> others = ArrivalTargeting.Without(destination.Bodies, target!.IndexIn(destination.Bodies));
                if (others.Count > 0)
                {
                    ClearanceHit hit = ArrivalClearance.FirstHit(arrival, others, s.ArrivalClearanceS, s.ArrivalClearanceMarginFraction);
                    clearance = new ArrivalClearanceReport(true, hit.Index < 0, 0, 1, hit.Index, hit.Index >= 0 ? others[hit.Index].Name : null,
                        hit.Index >= 0 ? hit.TimeS : double.NaN, hit.Index);
                    if (hit.Index >= 0)
                        warnings.Add("On the way to " + targeted.PlanetName + " the path passes close to " + others[hit.Index].Name + ".");
                }
                if (arrival.PeriapsisUt > s.MaxUniversalTimeS)
                    warnings.Add("The meeting with " + targeted.PlanetName + " is after the game's time limit.");
                double safe = s.MinPeriapsisStarRadii * destination.RadiusM;
                if (arrival.PeriapsisRadiusM < safe)
                    warnings.Add("The path passes " + TravelFormat.Distance(arrival.PeriapsisRadiusM) + " from " + destName + ", closer than an arrival " +
                                 "at the star would (" + TravelFormat.Distance(safe) + "): " + targeted.PlanetName + " orbits close to it, where the heat is strong.");
            }
            else if (distanceLy > 0 && !double.IsNaN(arrivalUt) && !double.IsInfinity(arrivalUt) && entryR > q)
            {
                Double3 incoming = Sky.SkyFrame.GalacticToSystem(delta / distanceLy, Sky.SkyFrame.ForSystem(destination.Id));
                // Problem 5: keep the entry point and the first part of the hyperbola clear of every sphere of influence.
                arrival = ArrivalClearance.AimClear(destination.GravParameter, excess, incoming, q, entryR, arrivalUt, destination.Bodies, s,
                    out clearance);
                if (clearance.Warning != null) warnings.Add(clearance.Warning);
                if (arrival.PeriapsisUt > s.MaxUniversalTimeS)
                    warnings.Add("Periapsis is after the game's time limit; you would coast for " + TravelFormat.Duration(arrival.TimeToPeriapsisS) + ".");
            }

            return new TripPlan(mode, origin, destination, distanceLy, travelM, cruise, coast, interstellar, departureUt,
                s.DepartureDeltaVCostMps, s.ArrivalDeltaVCostMps, arrival, clearance, issues, warnings, targeted);
        }
    }
}
