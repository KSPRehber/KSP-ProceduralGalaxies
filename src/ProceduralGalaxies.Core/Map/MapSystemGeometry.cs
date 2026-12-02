// Map geometry is display code, not seeded generation: Math.* is fine here (docs/determinism.md applies to generation
// paths only), and nothing here is golden.
using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Sky;

namespace ProceduralGalaxies.Core.Map
{
    /// <summary>
    /// One orbiting body as plain values, for <see cref="MapSystemGeometry.Build(IReadOnlyList{MapSystemInput}, Vbid?, string, double, SkyRotation, int)"/>.
    /// The plugin fills it from KSP's own <c>CelestialBody.orbit</c> for the home system (Kerbol and the stock planets are
    /// not generated); <see cref="FromSpec"/> fills it from a <see cref="KspBodySpec"/>. The elements use KSP's convention,
    /// which is the convention of <see cref="KspOrbitSpec"/> (see <see cref="MapSystemGeometry"/>): metres, degrees, the mean
    /// anomaly in radians, seconds.
    /// </summary>
    public sealed class MapSystemInput
    {
        /// <summary>Null for stock bodies.</summary>
        public Vbid? Id;

        public string Name = "";

        /// <summary>Index of the parent in the same input list, or −1 for the primary star.</summary>
        public int ParentIndex = -1;

        /// <summary>A companion star.</summary>
        public bool IsStar;

        public double RadiusM;

        /// <summary>KSP <c>orbit.semiMajorAxis</c>.</summary>
        public double SemiMajorAxisM;

        /// <summary>KSP <c>orbit.eccentricity</c>. Only 0 ≤ e &lt; 1 is drawn and placed.</summary>
        public double Eccentricity;

        /// <summary>KSP <c>orbit.inclination</c>.</summary>
        public double InclinationDeg;

        /// <summary>KSP <c>orbit.LAN</c>.</summary>
        public double AscendingNodeDeg;

        /// <summary>KSP <c>orbit.argumentOfPeriapsis</c>.</summary>
        public double ArgPeriapsisDeg;

        /// <summary>KSP <c>orbit.meanAnomalyAtEpoch</c>.</summary>
        public double MeanAnomalyAtEpochRad;

        /// <summary>KSP <c>orbit.epoch</c>.</summary>
        public double EpochS;

        /// <summary>KSP <c>orbit.period</c>.</summary>
        public double PeriodS;

        /// <summary>Optional: copied to <see cref="MapSystemBody.Spec"/>.</summary>
        public KspBodySpec? Spec;

        /// <summary>The values of a mapped body that has an orbit.</summary>
        public static MapSystemInput FromSpec(KspBodySpec spec, int parentIndex)
        {
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            KspOrbitSpec o = spec.Orbit ?? throw new ArgumentException("The body has no orbit.", nameof(spec));
            return new MapSystemInput
            {
                Id = spec.Id,
                Name = spec.DisplayName,
                ParentIndex = parentIndex,
                IsStar = spec.IsStar,
                RadiusM = spec.RadiusM,
                SemiMajorAxisM = o.SemiMajorAxisM,
                Eccentricity = o.Eccentricity,
                InclinationDeg = o.InclinationDeg,
                AscendingNodeDeg = o.AscendingNodeDeg,
                ArgPeriapsisDeg = o.ArgPeriapsisDeg,
                MeanAnomalyAtEpochRad = o.MeanAnomalyAtEpochRad,
                EpochS = o.EpochS,
                PeriodS = o.PeriodS,
                Spec = spec,
            };
        }
    }

    /// <summary>A planet, moon or companion star of a <see cref="MapSystemGeometry"/>. Immutable by contract.</summary>
    public sealed class MapSystemBody
    {
        internal MapSystemBody(Vbid? id, string displayName, int parentIndex, int depth, bool isStar, double radiusLy, KspBodySpec? spec,
            float[] orbitLine, double semiMajorAxisLy, double eccentricity, double periodS, bool isClosed, Double3 axisP, Double3 axisQ,
            double semiMinorAxisLy, double meanAnomalyAtEpochRad, double epochS)
        {
            AxisP = axisP;
            AxisQ = axisQ;
            SemiMinorAxisLy = semiMinorAxisLy;
            MeanAnomalyAtEpochRad = meanAnomalyAtEpochRad;
            EpochS = epochS;
            Id = id;
            DisplayName = displayName;
            ParentIndex = parentIndex;
            Depth = depth;
            IsStar = isStar;
            RadiusLy = radiusLy;
            Spec = spec;
            OrbitLine = orbitLine;
            SemiMajorAxisLy = semiMajorAxisLy;
            Eccentricity = eccentricity;
            PeriodS = periodS;
            IsClosed = isClosed;
        }

        /// <summary>Null for stock bodies (built from plain inputs).</summary>
        public Vbid? Id { get; }

        public string DisplayName { get; }

        /// <summary>Index of the parent in <see cref="MapSystemGeometry.Bodies"/>, or −1 for the primary star.</summary>
        public int ParentIndex { get; }

        /// <summary>1 for a body orbiting the primary (planets, a companion star), 2 for a moon, and so on.</summary>
        public int Depth { get; }

        /// <summary>A companion star.</summary>
        public bool IsStar { get; }

        public double RadiusLy { get; }

        /// <summary>The mapped body, or null for stock bodies.</summary>
        public KspBodySpec? Spec { get; }

        /// <summary>
        /// The orbit about the parent as a closed polyline: 3 floats per vertex (x, y, z in galactic axes, light-years,
        /// relative to the parent's centre), <see cref="MapSystemGeometry.Segments"/> vertices at equal steps of eccentric
        /// anomaly from periapsis in the direction of motion. The last vertex joins the first (it is not repeated). Empty
        /// when the orbit is not a closed ellipse (<see cref="IsClosed"/>). Never write to it.
        /// </summary>
        public float[] OrbitLine { get; }

        public double SemiMajorAxisLy { get; }
        public double Eccentricity { get; }
        public double PeriapsisLy => SemiMajorAxisLy * (1 - Eccentricity);
        public double ApoapsisLy => SemiMajorAxisLy * (1 + Eccentricity);
        public double PeriodS { get; }

        /// <summary>
        /// True when the elements describe a closed ellipse (a &gt; 0, 0 ≤ e &lt; 1, a positive period, finite angles).
        /// Otherwise the body has no orbit line and its positions are NaN.
        /// </summary>
        public bool IsClosed { get; }

        // Perifocal axes in galactic axes (unit): periapsis direction and 90° ahead of it in the direction of motion.
        internal readonly Double3 AxisP;
        internal readonly Double3 AxisQ;
        internal readonly double SemiMinorAxisLy;
        internal readonly double MeanAnomalyAtEpochRad;
        internal readonly double EpochS;
    }

    /// <summary>
    /// A star system on the galaxy map at its true size (docs/p5-plan.md step 6, "the system on the map"): the orbits of its
    /// planets, moons and companion as closed polylines, and the bodies' positions at any time from their Keplerian
    /// elements. Every length is in light-years in galactic axes, relative to the primary star (or, for
    /// <see cref="MapSystemBody.OrbitLine"/> and <see cref="RelativePositionLy"/>, to the body's parent); the plugin adds the
    /// star's place on the map in double (<see cref="GalaxyPosition.DeltaTo"/>), so a system 59 000 ly from the centre is
    /// as steady as one at the origin. Lengths are the KSP lengths the game flies (the mapped metres), divided by
    /// <see cref="Astro.Units.LightYear"/>. Build on a worker; immutable and thread-safe.
    /// <para><b>The system frame</b> is KSP's inertial frame ("Zup", research 18 §4.1): right-handed, +z north (the
    /// primary's spin axis; KSP bodies have no axial tilt, so every body spins about it), the x-y plane the primary's
    /// equator, and +x KSP's reference direction, the inertial frame's x axis. In Unity world axes, with the frame not
    /// inverse-rotating, +x is world +X, +y is world +Z and +z is world +Y: a frame vector c is the world vector
    /// (c.x, c.z, c.y), and in general world = <c>Planetarium.Rotation</c> · (c.x, c.z, c.y). A system-frame vector becomes
    /// galactic through <see cref="SkyFrame.SystemToGalactic"/> with the system's rotation (<see cref="SkyFrame.ForSystem"/>,
    /// or <see cref="SkyFrame.Home"/> for Kerbol).</para>
    /// <para><b>The elements</b> are KSP's (the values <c>Orbit.SetOrbit</c> takes and <c>CelestialBody.orbit</c> holds):
    /// <list type="bullet">
    /// <item>Ω (<c>LAN</c>, <see cref="KspOrbitSpec.AscendingNodeDeg"/>): the angle in the equator plane from +x to the
    /// ascending node, counterclockwise seen from +z (from +x toward +y).</item>
    /// <item>i (<c>inclination</c>): the angle between +z and the orbit's angular momentum, a rotation about the node line;
    /// a prograde equatorial orbit has i = 0.</item>
    /// <item>ω (<c>argumentOfPeriapsis</c>): the angle in the orbit plane from the ascending node to periapsis, in the
    /// direction of motion.</item>
    /// <item>M = M0 + 2π (ut − epoch) / period, with M0 = <c>meanAnomalyAtEpoch</c> (radians) and the epoch in seconds of
    /// universal time; E solves Kepler's equation M = E − e sin E (<see cref="KeplerSolver.SolveElliptic"/>).</item>
    /// </list>
    /// The position about the parent is r = a (cos E − e) P + a √(1 − e²) sin E Q, where P and Q are the x and y axes turned
    /// by R = Rz(Ω) · Rx(i) · Rz(ω) (rotations right-handed, applied right to left: ω about z, then i about x, then Ω about
    /// z). That puts periapsis at P = (cos Ω cos ω − sin Ω cos i sin ω, sin Ω cos ω + cos Ω cos i sin ω, sin i sin ω) and the
    /// angular momentum along (sin i sin Ω, −sin i cos Ω, cos i).</para>
    /// <para>M1-VERIFY: KSP is taken to place its orbits this way in the Zup frame (research 18 §4.1: the elements are
    /// defined in Zup; Core's <see cref="KeplerElements"/> uses the same convention and the tests check against it). In
    /// game, <see cref="RelativePositionLy"/> × 1 ly, turned back with <see cref="SkyFrame.GalacticToSystem"/>, should equal
    /// the inertial vector of <c>body.position − parent.position</c>: undo <c>Planetarium.Rotation</c>, then swap y and z.</para>
    /// <para>M1-VERIFY: KSP propagates with its own <c>orbit.period</c>, from the parent's GM alone, while
    /// <see cref="KspOrbitSpec.PeriodS"/> uses the parent's and the body's GM together (BodyReskinner warns when they
    /// differ). For an exact match in game over long times, build from KSP's period.</para>
    /// </summary>
    public sealed class MapSystemGeometry
    {
        private const double Deg = Math.PI / 180;
        private const double TwoPi = 2 * Math.PI;
        private const double LightYearM = Astro.Units.LightYear;

        private readonly MapSystemBody[] _bodies;

        private MapSystemGeometry(Vbid? starId, string starName, double starRadiusLy, SkyRotation frame, int segments, MapSystemBody[] bodies)
        {
            StarId = starId;
            StarName = starName;
            StarRadiusLy = starRadiusLy;
            SystemFrame = frame;
            Segments = segments;
            _bodies = bodies;
            double extent = 0;
            foreach (MapSystemBody b in bodies)
                if (b.ParentIndex < 0 && b.IsClosed && b.ApoapsisLy > extent) extent = b.ApoapsisLy;
            ExtentLy = extent;
        }

        /// <summary>The primary star. Null when the plugin builds the home system from plain inputs without one.</summary>
        public Vbid? StarId { get; }

        public string StarName { get; }
        public double StarRadiusLy { get; }

        /// <summary>The galactic-to-system rotation the geometry was built with.</summary>
        public SkyRotation SystemFrame { get; }

        /// <summary>Vertices per orbit line.</summary>
        public int Segments { get; }

        /// <summary>The orbiting bodies (see the Build overloads for which ones and in what order).</summary>
        public IReadOnlyList<MapSystemBody> Bodies => _bodies;

        /// <summary>The largest apoapsis of a body orbiting the primary, light-years; 0 when nothing orbits it.</summary>
        public double ExtentLy { get; }

        /// <summary>
        /// A mapped system: every body of <see cref="MaterializeSpec.Bodies"/> except the primary (the first), in spec order,
        /// that has an orbit. A body whose parent is neither the primary nor an earlier body kept here is left out (KspMapper
        /// lists parents first, so none is). Throws on fewer than 3 segments.
        /// </summary>
        public static MapSystemGeometry Build(MaterializeSpec spec, SkyRotation systemFrame, int segments = 128)
        {
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            if (spec.Bodies == null || spec.Bodies.Count == 0) throw new ArgumentException("The spec has no bodies.", nameof(spec));
            KspBodySpec primary = spec.Bodies[0] ?? throw new ArgumentException("The primary is null.", nameof(spec));
            var inputs = new List<MapSystemInput>();
            var index = new Dictionary<Vbid, int>();
            for (int i = 1; i < spec.Bodies.Count; i++)
            {
                KspBodySpec b = spec.Bodies[i];
                if (b?.Orbit == null || b.Parent == null) continue;
                int parent;
                if (b.Parent.Equals(primary.Id)) parent = -1;
                else if (!index.TryGetValue(b.Parent, out parent)) continue;
                if (!index.ContainsKey(b.Id)) index.Add(b.Id, inputs.Count);
                inputs.Add(MapSystemInput.FromSpec(b, parent));
            }
            return Build(inputs, primary.Id, primary.DisplayName, primary.RadiusM, systemFrame, segments);
        }

        /// <summary>
        /// A system from plain values (the home system, from KSP's own orbits): one body per input, in input order, with
        /// <see cref="MapSystemInput.ParentIndex"/> into the same list. Throws on a parent index out of range, a body that is
        /// its own ancestor, or fewer than 3 segments. Orbits that are not closed ellipses are kept without an orbit line.
        /// </summary>
        public static MapSystemGeometry Build(IReadOnlyList<MapSystemInput> bodies, Vbid? starId, string starName, double starRadiusM,
            SkyRotation systemFrame, int segments = 128)
        {
            if (bodies == null) throw new ArgumentNullException(nameof(bodies));
            if (segments < 3) throw new ArgumentOutOfRangeException(nameof(segments), "An orbit line needs at least 3 vertices.");
            int n = bodies.Count;
            for (int i = 0; i < n; i++)
            {
                MapSystemInput b = bodies[i] ?? throw new ArgumentException("Body " + i + " is null.", nameof(bodies));
                if (b.ParentIndex < -1 || b.ParentIndex >= n || b.ParentIndex == i)
                    throw new ArgumentException("Body " + i + " has parent index " + b.ParentIndex + ".", nameof(bodies));
            }

            var result = new MapSystemBody[n];
            for (int i = 0; i < n; i++)
            {
                MapSystemInput b = bodies[i];
                int depth = 1;
                for (int p = b.ParentIndex; p >= 0; p = bodies[p].ParentIndex)
                    if (++depth > n) throw new ArgumentException("Body " + i + " is its own ancestor.", nameof(bodies));
                result[i] = Body(b, depth, systemFrame, segments);
            }
            return new MapSystemGeometry(starId, starName ?? "", starRadiusM / LightYearM, systemFrame, segments, result);
        }

        /// <summary>
        /// Position of body <paramref name="body"/> relative to its parent at universal time <paramref name="ut"/> (seconds),
        /// galactic axes, light-years (see the class remarks for the formula). NaN when its orbit is not closed.
        /// </summary>
        public (double x, double y, double z) RelativePositionLy(int body, double ut)
        {
            if ((uint)body >= (uint)_bodies.Length) throw new ArgumentOutOfRangeException(nameof(body));
            MapSystemBody b = _bodies[body];
            if (!b.IsClosed || double.IsNaN(ut) || double.IsInfinity(ut)) return (double.NaN, double.NaN, double.NaN);
            // Whole orbits drop out first, so a late UT keeps its precision and one period later is exactly the same point.
            double orbits = (ut - b.EpochS) / b.PeriodS;
            orbits -= Math.Floor(orbits);
            double e = b.Eccentricity;
            double ecc = KeplerSolver.SolveElliptic(b.MeanAnomalyAtEpochRad + TwoPi * orbits, e);
            double x = b.SemiMajorAxisLy * (Math.Cos(ecc) - e), y = b.SemiMinorAxisLy * Math.Sin(ecc);
            Double3 p = b.AxisP, q = b.AxisQ;
            return (x * p.X + y * q.X, x * p.Y + y * q.Y, x * p.Z + y * q.Z);
        }

        /// <summary>
        /// Where body <paramref name="body"/> is along its orbit line at <paramref name="ut"/>: its eccentric anomaly as a
        /// fraction of a turn in [0, 1), from periapsis in the direction of motion. The orbit line's vertices are at equal
        /// steps of eccentric anomaly from periapsis, so vertex k of n sits at k/n: the map fades the line by this (P5 step 6c).
        /// NaN when the orbit is not closed.
        /// </summary>
        public double OrbitPhase(int body, double ut)
        {
            if ((uint)body >= (uint)_bodies.Length) throw new ArgumentOutOfRangeException(nameof(body));
            MapSystemBody b = _bodies[body];
            if (!b.IsClosed || double.IsNaN(ut) || double.IsInfinity(ut)) return double.NaN;
            double orbits = (ut - b.EpochS) / b.PeriodS;
            orbits -= Math.Floor(orbits);
            double ecc = KeplerSolver.SolveElliptic(b.MeanAnomalyAtEpochRad + TwoPi * orbits, b.Eccentricity);
            double f = ecc / TwoPi;
            return f - Math.Floor(f);
        }

        /// <summary>
        /// Position of body <paramref name="body"/> relative to the primary star at <paramref name="ut"/>: its own position
        /// plus its parents' up the chain. Galactic axes, light-years; NaN when any orbit on the chain is not closed.
        /// </summary>
        public (double x, double y, double z) PositionLy(int body, double ut)
        {
            if ((uint)body >= (uint)_bodies.Length) throw new ArgumentOutOfRangeException(nameof(body));
            double x = 0, y = 0, z = 0;
            for (int i = body; i >= 0; i = _bodies[i].ParentIndex)
            {
                var (dx, dy, dz) = RelativePositionLy(i, ut);
                x += dx;
                y += dy;
                z += dz;
            }
            return (x, y, z);
        }

        private static MapSystemBody Body(MapSystemInput b, int depth, SkyRotation frame, int segments)
        {
            double a = b.SemiMajorAxisM / LightYearM, e = b.Eccentricity;
            bool closed = a > 0 && !double.IsInfinity(a) && e >= 0 && e < 1 && b.PeriodS > 0 && !double.IsInfinity(b.PeriodS) &&
                          IsFinite(b.InclinationDeg) && IsFinite(b.AscendingNodeDeg) && IsFinite(b.ArgPeriapsisDeg) &&
                          IsFinite(b.MeanAnomalyAtEpochRad) && IsFinite(b.EpochS);
            double semiMinor = closed ? a * Math.Sqrt((1 - e) * (1 + e)) : double.NaN;
            Double3 axisP = default, axisQ = default;
            float[] line;
            if (closed)
            {
                double ci = Math.Cos(b.InclinationDeg * Deg), si = Math.Sin(b.InclinationDeg * Deg);
                double cn = Math.Cos(b.AscendingNodeDeg * Deg), sn = Math.Sin(b.AscendingNodeDeg * Deg);
                double cw = Math.Cos(b.ArgPeriapsisDeg * Deg), sw = Math.Sin(b.ArgPeriapsisDeg * Deg);
                // Rz(Ω) · Rx(i) · Rz(ω) applied to the x and y axes, in the system frame.
                // M1-VERIFY: KSP's own orbits (CelestialBody.orbit, Orbit.SetOrbit) follow this convention in its Zup frame.
                var p = new Double3(cn * cw - sn * ci * sw, sn * cw + cn * ci * sw, si * sw);
                var q = new Double3(-cn * sw - sn * ci * cw, -sn * sw + cn * ci * cw, si * cw);
                axisP = SkyFrame.SystemToGalactic(p, frame);
                axisQ = SkyFrame.SystemToGalactic(q, frame);
                line = new float[3 * segments];
                for (int k = 0; k < segments; k++)
                {
                    double ecc = TwoPi * k / segments;
                    double x = a * (Math.Cos(ecc) - e), y = semiMinor * Math.Sin(ecc);
                    line[3 * k] = (float)(x * axisP.X + y * axisQ.X);
                    line[3 * k + 1] = (float)(x * axisP.Y + y * axisQ.Y);
                    line[3 * k + 2] = (float)(x * axisP.Z + y * axisQ.Z);
                }
            }
            else line = new float[0];
            return new MapSystemBody(b.Id, b.Name ?? "", b.ParentIndex, depth, b.IsStar, b.RadiusM / LightYearM, b.Spec, line,
                a, e, b.PeriodS, closed, axisP, axisQ, semiMinor, b.MeanAnomalyAtEpochRad, b.EpochS);
        }

        private static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
    }
}
