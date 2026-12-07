using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Browse
{
    /// <summary>
    /// A body's KSP orbit as Kepler elements about its parent, for live readouts (ui-design §5.3: "closed form inline
    /// for the visible handful"). Built from <see cref="KspOrbitSpec"/> with the parent's gravitational parameter, as
    /// KSP's own <c>Orbit</c> will propagate it. Immutable and thread-safe.
    /// </summary>
    public sealed class BodyOrbit
    {
        private const double Deg = Math.PI / 180.0;

        private BodyOrbit(KeplerElements elements, double parentRadiusM, KspOrbitSpec spec)
        {
            Elements = elements;
            ParentRadiusM = parentRadiusM;
            Spec = spec;
        }

        public KeplerElements Elements { get; }

        /// <summary>Radius of the parent body, so altitudes are above its surface.</summary>
        public double ParentRadiusM { get; }

        public KspOrbitSpec Spec { get; }

        /// <summary>Null when the orbit is missing or not a closed ellipse.</summary>
        public static BodyOrbit? From(KspOrbitSpec? orbit, double parentGravParameter, double parentRadiusM)
        {
            if (orbit == null || !(orbit.SemiMajorAxisM > 0) || !(orbit.Eccentricity >= 0) || !(orbit.Eccentricity < 1) || !(parentGravParameter > 0))
                return null;
            var el = KeplerElements.FromSemiMajorAxis(orbit.SemiMajorAxisM, orbit.Eccentricity, orbit.InclinationDeg * Deg,
                orbit.AscendingNodeDeg * Deg, orbit.ArgPeriapsisDeg * Deg, orbit.MeanAnomalyAtEpochRad, orbit.EpochS, parentGravParameter);
            return new BodyOrbit(el, parentRadiusM, orbit);
        }

        /// <summary>Altitude, speed, true anomaly, time to Pe/Ap and period at <paramref name="ut"/>.</summary>
        public LiveOrbitReadout ReadoutAt(double ut) => LiveOrbitReadout.Compute(Elements, ut, ParentRadiusM);

        /// <summary>Mean anomaly in degrees, [0, 360).</summary>
        public double MeanAnomalyDegAt(double ut) => BrowseFormat.ToDegrees360(Elements.MeanAnomalyAt(ut));

        /// <summary>True anomaly in degrees, [0, 360).</summary>
        public double TrueAnomalyDegAt(double ut) => BrowseFormat.ToDegrees360(Elements.TrueAnomalyAt(ut));
    }

    /// <summary>One row of the System body list: a planet, a moon (indented under its planet) or an orbiting companion star.</summary>
    public sealed class SystemBodyRow
    {
        internal SystemBodyRow(KspBodySpec spec, BodyData? data, int depth, string displayName, string catalogName, bool favorite,
            BodyOrbit? orbit, IReadOnlyList<string> notes)
        {
            Spec = spec;
            Data = data;
            Depth = depth;
            DisplayName = displayName;
            CatalogName = catalogName;
            IsFavorite = favorite;
            Orbit = orbit;
            Notes = notes;
        }

        public KspBodySpec Spec { get; }

        /// <summary>The real-unit generated body (null for the companion star).</summary>
        public BodyData? Data { get; }

        public Vbid Id => Spec.Id;
        public Vbid? ParentId => Spec.Parent;
        public KspBodyRole Role => Spec.Role;
        public BodyKind? Kind => Spec.BodyKind;

        /// <summary>Indent level: 0 for planets and the companion, 1 for moons (18 px each in the panel).</summary>
        public int Depth { get; }

        public string DisplayName { get; }

        /// <summary>The generated name ("PG 12.-3.0-17 c II", or a proper name the generator gave), shown as "Catalogue name ...".</summary>
        public string CatalogName { get; }

        public bool IsRenamed => !string.Equals(DisplayName, CatalogName, StringComparison.Ordinal);
        public bool IsFavorite { get; }

        /// <summary>"Rocky", "Gas giant", "Moon", "Companion star"...</summary>
        public string KindLabel => Spec.IsStar ? "Companion star" : Kind.HasValue ? BrowseFormat.BodyKindLabel(Kind.Value) : "Body";

        public bool HasAtmosphere => Spec.Atmosphere != null;

        /// <summary>Pressure at datum in standard atmospheres (0 without an atmosphere).</summary>
        public double SurfacePressureAtm => Spec.Atmosphere == null ? 0 : Spec.Atmosphere.PressureSeaLevelKPa / 101.325;

        /// <summary>Atmosphere height (m), 0 without an atmosphere.</summary>
        public double AtmosphereDepthM => Spec.Atmosphere?.DepthM ?? 0;

        /// <summary>Surface gravity in m/s² (KSP values, after the mapper's clamps).</summary>
        public double SurfaceGravity => Spec.GeeAsl * Astro.Units.G0;

        /// <summary>Surface gravity in g.</summary>
        public double SurfaceGravityG => Spec.GeeAsl;

        public double Eccentricity => Spec.Orbit?.Eccentricity ?? 0;

        /// <summary>The mapper's adjustments for this body ("Surface gravity 3.4 g clamped to 3 g."), shown as notes.</summary>
        public IReadOnlyList<string> Notes { get; }

        /// <summary>Null when the body has no usable orbit.</summary>
        public BodyOrbit? Orbit { get; }

        /// <summary>Secondary line: "Rocky · 0.76 atm · 11.72 m/s² · e 0.126" ("no atm" without an atmosphere).</summary>
        public string SubLine =>
            KindLabel + BrowseFormat.Dot + (HasAtmosphere ? BrowseFormat.Number(SurfacePressureAtm, 2) + " atm" : "no atm") + BrowseFormat.Dot +
            BrowseFormat.Acceleration(SurfaceGravity) + BrowseFormat.Dot + "e " + BrowseFormat.Number(Eccentricity, 3);
    }

    /// <summary>
    /// The System tab's model (ui-design §6.3): the star's header line and the body tree from a mapped system, planets in
    /// order from the star, each followed by its moons. Bodies the mapper dropped are not rows; their reasons are in
    /// <see cref="Notes"/>. <see cref="Build"/> is pure and thread-safe; rebuild after a rename or favourite change.
    /// </summary>
    public sealed class SystemView
    {
        private readonly SystemBodyRow[] _rows;

        private SystemView(StarSystemData system, MaterializeSpec spec, string displayName, bool starFavorite, SystemBodyRow[] rows,
            IReadOnlyList<string> notes, int planets, int moons)
        {
            System = system;
            Spec = spec;
            DisplayName = displayName;
            IsStarFavorite = starFavorite;
            _rows = rows;
            Notes = notes;
            PlanetCount = planets;
            MoonCount = moons;
        }

        public StarSystemData System { get; }
        public MaterializeSpec Spec { get; }
        public Vbid StarId => System.Star.Id;

        /// <summary>The star's display name: rename, else the generated proper name, else the catalogue name.</summary>
        public string DisplayName { get; }

        public string CatalogName => System.Star.CatalogName;
        public bool IsStarFavorite { get; }
        public SpectralClass Class => System.Star.SpectralClass;

        /// <summary>What the star is now (a remnant for old massive stars).</summary>
        public StarKind Kind => System.Primary.Kind;

        /// <summary>
        /// Header sub-line: "PG 12.-3.0-17 · 0.71 Msun", with the star's mass now; a remnant adds what it formed as
        /// ("PG 421.-1.1-378 · 8.18 Msun · formed as an O star of 27.25 Msun").
        /// </summary>
        public string HeaderLine => CatalogName + BrowseFormat.Dot + BrowseFormat.SolarMass(System.Primary.MassSolar) +
            (BrowseFormat.IsRemnant(Kind) ? BrowseFormat.Dot + "formed as " + BrowseFormat.FormedAs(Class, System.Star.MassSolar) : "");

        public int PlanetCount { get; }
        public int MoonCount { get; }

        /// <summary>"6 planets, 9 moons" (bodies that are rows).</summary>
        public string CountsText => BrowseFormat.PlanetsAndMoons(PlanetCount, MoonCount);

        public IReadOnlyList<SystemBodyRow> Rows => _rows;

        /// <summary>System-level notes: bodies the mapper left out, with the reason.</summary>
        public IReadOnlyList<string> Notes { get; }

        /// <summary>Row position of a body, or −1.</summary>
        public int IndexOf(Vbid id)
        {
            for (int i = 0; i < _rows.Length; i++)
                if (_rows[i].Id.Equals(id)) return i;
            return -1;
        }

        /// <summary>Display name of the row's parent (the star for planets), for "Moon of X" / "Orbits X".</summary>
        public string ParentName(SystemBodyRow row)
        {
            if (row.ParentId == null || row.ParentId.Equals(StarId)) return DisplayName;
            int p = IndexOf(row.ParentId);
            return p >= 0 ? _rows[p].DisplayName : DisplayName;
        }

        /// <summary>
        /// Builds the view. <paramref name="spec"/> must come from <see cref="KspMapper.Map"/> of <paramref name="system"/>.
        /// </summary>
        public static SystemView Build(StarSystemData system, MaterializeSpec spec, BrowseEdits edits)
        {
            if (system == null) throw new ArgumentNullException(nameof(system));
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            if (edits == null) throw new ArgumentNullException(nameof(edits));

            var data = new Dictionary<Vbid, BodyData>();
            foreach (BodyData p in system.Planets)
            {
                data[p.Id] = p;
                foreach (BodyData m in p.Moons) data[m.Id] = m;
            }
            var specs = new Dictionary<Vbid, KspBodySpec>();
            foreach (KspBodySpec b in spec.Bodies) specs[b.Id] = b;

            var issuesById = new Dictionary<Vbid, List<string>>();
            var notes = new List<string>();
            foreach (MaterializeIssue issue in spec.Issues)
            {
                if (specs.ContainsKey(issue.Id))
                {
                    if (!issuesById.TryGetValue(issue.Id, out var list)) issuesById[issue.Id] = list = new List<string>();
                    list.Add(issue.Message);
                }
                else
                {
                    string name = data.TryGetValue(issue.Id, out BodyData? d) ? edits.DisplayName(issue.Id, d.DisplayName) : issue.Id.ToString();
                    notes.Add(name + ": " + issue.Message);
                }
            }

            string starName = edits.DisplayName(system.Star.Id, system.DisplayName);
            var rows = new List<SystemBodyRow>();
            int planets = 0, moons = 0;

            foreach (KspBodySpec b in spec.Bodies)
            {
                if (b.Role == KspBodyRole.CompanionStar)
                    rows.Add(MakeRow(b, null, 0, b.DisplayName, specs, issuesById, edits));
            }
            foreach (KspBodySpec planet in spec.Bodies)
            {
                if (planet.Role != KspBodyRole.Planet) continue;
                data.TryGetValue(planet.Id, out BodyData? pd);
                rows.Add(MakeRow(planet, pd, 0, pd?.DisplayName ?? planet.DisplayName, specs, issuesById, edits));
                planets++;
                foreach (KspBodySpec moon in spec.Bodies)
                {
                    if (moon.Role != KspBodyRole.Moon || moon.Parent == null || !moon.Parent.Equals(planet.Id)) continue;
                    data.TryGetValue(moon.Id, out BodyData? md);
                    rows.Add(MakeRow(moon, md, 1, md?.DisplayName ?? moon.DisplayName, specs, issuesById, edits));
                    moons++;
                }
            }
            return new SystemView(system, spec, starName, edits.IsFavorite(system.Star.Id), rows.ToArray(), notes, planets, moons);
        }

        private static SystemBodyRow MakeRow(KspBodySpec b, BodyData? data, int depth, string generatedName, Dictionary<Vbid, KspBodySpec> specs,
            Dictionary<Vbid, List<string>> issues, BrowseEdits edits)
        {
            BodyOrbit? orbit = null;
            if (b.Parent != null && specs.TryGetValue(b.Parent, out KspBodySpec? parent))
            {
                // A companion orbits the barycentre with the pair's mass in its orbit spec; planets and moons use the parent's GM, as KSP does.
                orbit = BodyOrbit.From(b.Orbit, b.Role == KspBodyRole.CompanionStar ? parent.GravParameter + b.GravParameter : parent.GravParameter, parent.RadiusM);
            }
            IReadOnlyList<string> notes = issues.TryGetValue(b.Id, out var list) ? list.ToArray() : Array.Empty<string>();
            return new SystemBodyRow(b, data, depth, edits.DisplayName(b.Id, generatedName), generatedName, edits.IsFavorite(b.Id), orbit, notes);
        }
    }
}
