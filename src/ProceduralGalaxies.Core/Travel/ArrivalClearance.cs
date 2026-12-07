using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;

namespace ProceduralGalaxies.Core.Travel
{
    /// <summary>
    /// A body of the destination system that the arrival must keep clear of: a planet, moon or companion star, with its
    /// orbit about its parent and its sphere of influence. Immutable.
    /// </summary>
    public sealed class ArrivalBody
    {
        public ArrivalBody(string name, int parentIndex, KeplerElements orbit, double sphereOfInfluenceM, Vbid? id = null,
            double gravParameter = double.NaN, double radiusM = double.NaN)
        {
            if (parentIndex < -1) throw new ArgumentOutOfRangeException(nameof(parentIndex));
            if (!(sphereOfInfluenceM > 0) || double.IsInfinity(sphereOfInfluenceM)) throw new ArgumentOutOfRangeException(nameof(sphereOfInfluenceM));
            if (orbit.GravitationalParameter <= 0) throw new ArgumentOutOfRangeException(nameof(orbit), "The orbit has no gravitational parameter.");
            Name = name ?? "";
            ParentIndex = parentIndex;
            Orbit = orbit;
            SphereOfInfluenceM = sphereOfInfluenceM;
            Id = id;
            GravParameter = gravParameter;
            RadiusM = radiusM;
        }

        /// <summary>
        /// From KSP's own orbit values (for home, the plugin reads <c>CelestialBody.orbit</c>: <c>semiMajorAxis</c>,
        /// <c>eccentricity</c>, <c>inclination</c>, <c>argumentOfPeriapsis</c>, <c>LAN</c>, <c>meanAnomalyAtEpoch</c>,
        /// <c>epoch</c>) and the parent's gravitational parameter, which is what KSP propagates with.
        /// </summary>
        public static ArrivalBody FromKsp(string name, int parentIndex, KspOrbitValues orbit, double parentGravParameter, double sphereOfInfluenceM,
            Vbid? id = null, double gravParameter = double.NaN, double radiusM = double.NaN) =>
            new ArrivalBody(name, parentIndex, orbit.ToElements(parentGravParameter), sphereOfInfluenceM, id, gravParameter, radiusM);

        /// <summary>
        /// Every body of a mapped system that has an orbit, parents first: planets and the companion orbit
        /// <paramref name="star"/> (parent index −1), moons orbit an earlier entry. The orbit uses the parent's gravitational
        /// parameter, KSP's period convention (docs/p5-plan.md step 6). Bodies whose parent is not listed are left out.
        /// </summary>
        public static IReadOnlyList<ArrivalBody> FromSpecs(KspBodySpec star, IEnumerable<KspBodySpec>? bodies)
        {
            if (star == null) throw new ArgumentNullException(nameof(star));
            var result = new List<ArrivalBody>();
            if (bodies == null) return result;
            var index = new Dictionary<Vbid, int>();
            var mu = new List<double>();
            foreach (KspBodySpec b in bodies)
            {
                if (b == null || b.Orbit == null || b.Parent == null || b.Id.Equals(star.Id) || index.ContainsKey(b.Id)) continue;
                int parent;
                double parentMu;
                if (b.Parent.Equals(star.Id))
                {
                    parent = -1;
                    parentMu = star.GravParameter;
                }
                else if (index.TryGetValue(b.Parent, out parent)) parentMu = mu[parent];
                else continue;
                KspOrbitSpec o = b.Orbit;
                if (!(o.SemiMajorAxisM > 0) || !(o.Eccentricity >= 0) || !(o.Eccentricity < 1) || !(b.SphereOfInfluenceM > 0) ||
                    double.IsInfinity(b.SphereOfInfluenceM))
                    continue;
                var values = new KspOrbitValues(o.SemiMajorAxisM, o.Eccentricity, o.InclinationDeg, o.ArgPeriapsisDeg, o.AscendingNodeDeg,
                    o.MeanAnomalyAtEpochRad, o.EpochS);
                index.Add(b.Id, result.Count);
                mu.Add(b.GravParameter);
                result.Add(FromKsp(b.DisplayName, parent, values, parentMu, b.SphereOfInfluenceM, b.Id, b.GravParameter, b.RadiusM));
            }
            return result;
        }

        public string Name { get; }

        /// <summary>Index of the parent in the same list, or −1 for the destination star.</summary>
        public int ParentIndex { get; }

        /// <summary>The orbit about the parent (Core frame, the parent's gravitational parameter).</summary>
        public KeplerElements Orbit { get; }

        public double SphereOfInfluenceM { get; }
        public Vbid? Id { get; }

        /// <summary>The body's own gravitational parameter (m³/s²) and radius (m); NaN when not given ("Arrive at a planet" needs them).</summary>
        public double GravParameter { get; }
        public double RadiusM { get; }

        /// <summary>Fastest speed about the parent (m/s): the speed at periapsis, √(μ(1 + e)/q).</summary>
        internal double MaxSpeedMps => Math.Sqrt(Orbit.GravitationalParameter * (1 + Orbit.Eccentricity) / Orbit.PeriapsisRadius);
    }

    /// <summary>What the clearance check found for the chosen arrival.</summary>
    public sealed class ArrivalClearanceReport
    {
        internal ArrivalClearanceReport(bool checkedBodies, bool isClear, double turnDeg, int planesTried, int blockerIndex, string? blockerName,
            double blockerTimeS, int defaultPlaneBlockerIndex)
        {
            Checked = checkedBodies;
            IsClear = isClear;
            TurnDeg = turnDeg;
            PlanesTried = planesTried;
            BlockerIndex = blockerIndex;
            BlockerName = blockerName;
            BlockerTimeAfterEntryS = blockerTimeS;
            DefaultPlaneBlockerIndex = defaultPlaneBlockerIndex;
        }

        /// <summary>No bodies were given (or there are none): nothing was checked.</summary>
        public static ArrivalClearanceReport NotChecked { get; } = new ArrivalClearanceReport(false, true, 0, 0, -1, null, double.NaN, -1);

        /// <summary>True when bodies were checked.</summary>
        public bool Checked { get; }

        /// <summary>True when the chosen arrival is clear of every sphere of influence (or nothing was checked).</summary>
        public bool IsClear { get; }

        /// <summary>
        /// How far the hyperbola's plane was turned about the incoming direction (degrees, in (−180, 180]): 0 for the default
        /// plane (as equatorial and prograde as the travel direction allows).
        /// </summary>
        public double TurnDeg { get; }

        public int PlanesTried { get; }

        /// <summary>When not clear, the body whose sphere of influence the chosen arrival enters (index into the list); else −1.</summary>
        public int BlockerIndex { get; }

        public string? BlockerName { get; }

        /// <summary>When not clear, the time after entry when the path enters that sphere (s; 0 = it arrives inside); else NaN.</summary>
        public double BlockerTimeAfterEntryS { get; }

        /// <summary>The body that blocked the default plane, or −1 when it was clear (for logs).</summary>
        public int DefaultPlaneBlockerIndex { get; }

        /// <summary>The warning for the confirm window and the estimate, or null when clear.</summary>
        public string? Warning
        {
            get
            {
                if (IsClear) return null;
                string name = string.IsNullOrEmpty(BlockerName) ? "a planet" : BlockerName!;
                return BlockerTimeAfterEntryS <= 0
                    ? "You arrive inside " + name + "'s sphere of influence."
                    : "You enter " + name + "'s sphere of influence " + TravelFormat.Duration(BlockerTimeAfterEntryS) + " after you arrive.";
            }
        }
    }

    /// <summary>
    /// Keeps the arrival clear of the destination's planets (docs/p4-plan.md problem 5): from the entry point for
    /// <see cref="TravelSettings.ArrivalClearanceS"/> (or until periapsis, if sooner) the path must stay out of every body's
    /// sphere of influence, enlarged by <see cref="TravelSettings.ArrivalClearanceMarginFraction"/>. If the default plane
    /// does not, the hyperbola's plane is turned about the incoming direction in steps of <see cref="TurnStepDeg"/>
    /// (+15°, −15°, +30°, … 180°) until one is clear: the incoming direction, periapsis and excess speed never change.
    /// <para>The search walks forward in time with steps no body can close faster than (distance to the enlarged sphere
    /// divided by the largest closing speed), so a crossing is never stepped over; near a sphere the step is held at 1 % of
    /// its enlarged radius, which can let the path touch at most 1 % inside the margin, never the sphere itself.</para>
    /// </summary>
    public static class ArrivalClearance
    {
        public const double TurnStepDeg = 15;

        /// <summary>Hard cap on time steps per body and plane; reaching it counts as blocked (conservative).</summary>
        internal const int MaxSteps = 200_000;

        /// <summary>
        /// Aims the arrival as <see cref="ArrivalAiming.Aim"/> does and, when <paramref name="bodies"/> are given, turns the
        /// plane until the path is clear. When no plane is clear, the one whose path stays clear longest is used (the default
        /// plane on a tie) and the report says which body is in the way.
        /// </summary>
        public static ArrivalPlan AimClear(double mu, double excessSpeedMps, Double3 incomingDirection, double periapsisRadiusM, double entryRadiusM,
            double entryUt, IReadOnlyList<ArrivalBody>? bodies, TravelSettings settings, out ArrivalClearanceReport report)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            ArrivalPlan first = ArrivalAiming.Aim(mu, excessSpeedMps, incomingDirection, periapsisRadiusM, entryRadiusM, entryUt);
            if (bodies == null || bodies.Count == 0)
            {
                report = ArrivalClearanceReport.NotChecked;
                return first;
            }
            Validate(bodies);

            ClearanceHit hit = FirstHit(first, bodies, settings.ArrivalClearanceS, settings.ArrivalClearanceMarginFraction);
            if (hit.Index < 0)
            {
                report = new ArrivalClearanceReport(true, true, 0, 1, -1, null, double.NaN, -1);
                return first;
            }

            Double3 u = first.IncomingDirection;
            Double3 w0 = first.PlaneNormal;
            Double3 s0 = Double3.Cross(u, w0);
            ArrivalPlan best = first;
            ClearanceHit bestHit = hit;
            double bestTurn = 0;
            int tried = 1;
            int steps = (int)Math.Round(180 / TurnStepDeg);
            for (int k = 1; k <= steps; k++)
                foreach (int sign in k == steps ? new[] { 1 } : new[] { 1, -1 })
                {
                    double turnDeg = sign * k * TurnStepDeg;
                    double a = turnDeg * (Math.PI / 180);
                    // Rodrigues about û for a vector ⊥ û; DetMath because the entry state is stored in the save.
                    Double3 hint = DetMath.Cos(a) * w0 + DetMath.Sin(a) * s0;
                    // The caller's direction, not u: Aim normalizes it the same way, so the incoming direction is bit-identical.
                    ArrivalPlan plan = ArrivalAiming.Aim(mu, excessSpeedMps, incomingDirection, periapsisRadiusM, entryRadiusM, entryUt, hint);
                    ClearanceHit h = FirstHit(plan, bodies, settings.ArrivalClearanceS, settings.ArrivalClearanceMarginFraction);
                    tried++;
                    if (h.Index < 0)
                    {
                        report = new ArrivalClearanceReport(true, true, turnDeg, tried, -1, null, double.NaN, hit.Index);
                        return plan;
                    }
                    if (h.TimeS > bestHit.TimeS)
                    {
                        best = plan;
                        bestHit = h;
                        bestTurn = turnDeg;
                    }
                }
            report = new ArrivalClearanceReport(true, false, bestTurn, tried, bestHit.Index, bodies[bestHit.Index].Name, bestHit.TimeS, hit.Index);
            return best;
        }

        /// <summary>
        /// The first body whose enlarged sphere of influence the path of <paramref name="plan"/> enters within
        /// <paramref name="windowS"/> after entry (or before periapsis, if sooner), and when; <see cref="ClearanceHit.Index"/>
        /// −1 when the path is clear. A moon whose whole reach lies inside its parent's enlarged sphere is covered by the
        /// parent's check and skipped.
        /// </summary>
        public static ClearanceHit FirstHit(ArrivalPlan plan, IReadOnlyList<ArrivalBody> bodies, double windowS, double marginFraction)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            if (bodies == null) throw new ArgumentNullException(nameof(bodies));
            if (!(windowS >= 0) || double.IsInfinity(windowS)) throw new ArgumentOutOfRangeException(nameof(windowS));
            if (!(marginFraction >= 0) || double.IsInfinity(marginFraction)) throw new ArgumentOutOfRangeException(nameof(marginFraction));
            Validate(bodies);
            int n = bodies.Count;
            if (n == 0) return ClearanceHit.None;

            double t0 = plan.EntryUt;
            double window = plan.TimeToPeriapsisS > 0 ? Math.Min(windowS, plan.TimeToPeriapsisS) : windowS;
            KeplerElements vessel = plan.Elements;
            // Inbound and before periapsis, the speed only grows: its largest value is at the end of the window.
            double vesselMax = Math.Max(plan.Entry.Velocity.Length, vessel.StateAt(t0 + window).Velocity.Length);

            var pad = new double[n];
            var chainSpeed = new double[n];
            var covered = new bool[n];
            for (int i = 0; i < n; i++)
            {
                ArrivalBody b = bodies[i];
                pad[i] = b.SphereOfInfluenceM * (1 + marginFraction);
                chainSpeed[i] = b.MaxSpeedMps + (b.ParentIndex >= 0 ? chainSpeed[b.ParentIndex] : 0);
                if (b.ParentIndex >= 0)
                {
                    double reach = b.Orbit.ApoapsisRadius + pad[i];
                    covered[i] = reach <= pad[b.ParentIndex];
                }
            }

            ClearanceHit first = ClearanceHit.None;
            for (int i = 0; i < n; i++)
            {
                if (covered[i]) continue;
                double closing = vesselMax + chainSpeed[i];
                double minStep = 0.01 * pad[i] / closing;
                double t = 0;
                for (int step = 0; ; step++)
                {
                    if (step >= MaxSteps)
                    {
                        first = Earlier(first, new ClearanceHit(i, t));
                        break;
                    }
                    if (first.Index >= 0 && t >= first.TimeS) break; // an earlier hit is already known
                    double ut = t0 + t;
                    Double3 d = vessel.StateAt(ut).Position - BodyPosition(bodies, i, ut);
                    double gap = d.Length - pad[i];
                    if (gap <= 0)
                    {
                        first = Earlier(first, new ClearanceHit(i, t));
                        break;
                    }
                    if (t >= window) break;
                    t = Math.Min(window, t + Math.Max(minStep, gap / closing));
                }
            }
            return first;
        }

        private static ClearanceHit Earlier(ClearanceHit a, ClearanceHit b) => a.Index < 0 || b.TimeS < a.TimeS ? b : a;

        /// <summary>Position of body <paramref name="i"/> relative to the star at <paramref name="ut"/>: its own plus its parents'.</summary>
        private static Double3 BodyPosition(IReadOnlyList<ArrivalBody> bodies, int i, double ut)
        {
            Double3 p = Double3.Zero;
            for (int k = i; k >= 0; k = bodies[k].ParentIndex) p += bodies[k].Orbit.StateAt(ut).Position;
            return p;
        }

        private static void Validate(IReadOnlyList<ArrivalBody> bodies)
        {
            for (int i = 0; i < bodies.Count; i++)
            {
                ArrivalBody b = bodies[i] ?? throw new ArgumentException("Body " + i + " is null.", nameof(bodies));
                if (b.ParentIndex >= i)
                    throw new ArgumentException("Body " + i + " (" + b.Name + ") must come after its parent " + b.ParentIndex + ".", nameof(bodies));
            }
        }
    }

    /// <summary>A body whose enlarged sphere of influence the arrival path enters, and when.</summary>
    public readonly struct ClearanceHit
    {
        public ClearanceHit(int index, double timeS)
        {
            Index = index;
            TimeS = timeS;
        }

        public static ClearanceHit None => new ClearanceHit(-1, double.NaN);

        /// <summary>Index into the body list, or −1 when the path is clear.</summary>
        public int Index { get; }

        /// <summary>Time after entry (s) when the path enters the sphere; 0 when it starts inside; NaN when clear.</summary>
        public double TimeS { get; }
    }
}
