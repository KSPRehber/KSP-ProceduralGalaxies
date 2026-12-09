using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Browse
{
    public enum FavoriteKindFilter
    {
        All,
        Stars,
        Bodies,
    }

    public enum FavoriteSort
    {
        Distance,
        Name,
    }

    /// <summary>One favourite star or body with its name resolved.</summary>
    public sealed class FavoriteRow
    {
        internal FavoriteRow(Vbid id, StarRecord star, string name, string subLine, BodyKind? bodyKind, double distanceLy, double x, double y, double z)
        {
            Id = id;
            Star = star;
            Name = name;
            SubLine = subLine;
            BodyKind = bodyKind;
            DistanceLy = distanceLy;
            X = x;
            Y = y;
            Z = z;
        }

        public Vbid Id { get; }
        public bool IsBody => Id.Depth > 0;

        /// <summary>The star itself, or the star the body belongs to.</summary>
        public StarRecord Star { get; }

        public SectorCoord Sector => Id.Sector;

        /// <summary>Display name (renames applied).</summary>
        public string Name { get; }

        /// <summary>"Star · G · 1.02 Msun" or "Gas giant · Lantern".</summary>
        public string SubLine { get; }

        /// <summary>For the body-type pip; null for stars (use <see cref="StarRecord.SpectralClass"/>).</summary>
        public BodyKind? BodyKind { get; }

        /// <summary>Distance of the star from the origin at the build's UT (ly).</summary>
        public double DistanceLy { get; }

        internal double X { get; }
        internal double Y { get; }
        internal double Z { get; }
    }

    /// <summary>A sector group: header row ("SECTOR 12.-3.0", count) over a card of rows.</summary>
    public sealed class FavoriteGroup
    {
        internal FavoriteGroup(SectorCoord sector, IReadOnlyList<FavoriteRow> rows)
        {
            Sector = sector;
            Rows = rows;
        }

        public SectorCoord Sector { get; }
        public string Header => BrowseFormat.SectorHeader(Sector);
        public IReadOnlyList<FavoriteRow> Rows { get; }
    }

    /// <summary>
    /// The Favorites tab's model (ui-design §6.4): favourites from the delta layer, names resolved by generating only the
    /// stars (and, for body favourites, the systems) they need, grouped by sector. Favourites whose star or body does not
    /// exist at the current density, or that belong to another galaxy seed, stay in the save and are only counted in
    /// <see cref="HiddenCount"/>. <see cref="Build"/> is pure and thread-safe.
    /// </summary>
    public sealed class FavoritesView
    {
        /// <summary>Orbit index KspMapper gives an orbiting companion star (<c>star.Child(99)</c>).</summary>
        internal const int CompanionChildIndex = 99;

        private FavoritesView(IReadOnlyList<FavoriteGroup> groups, int saved, int hidden, int visible, GalacticOrbitModel model)
        {
            Groups = groups;
            SavedCount = saved;
            HiddenCount = hidden;
            VisibleCount = visible;
            Model = model;
        }

        public IReadOnlyList<FavoriteGroup> Groups { get; }

        /// <summary>All favourites in the save ("N saved").</summary>
        public int SavedCount { get; }

        /// <summary>Favourites that cannot be shown (see the type remarks).</summary>
        public int HiddenCount { get; }

        /// <summary>Rows shown after the kind filter.</summary>
        public int VisibleCount { get; }

        public GalacticOrbitModel Model { get; }

        /// <summary>"4 saved".</summary>
        public string SavedText => BrowseFormat.Count(SavedCount) + " saved";

        /// <summary>The muted line about hidden favourites, or null when none are hidden.</summary>
        public string? HiddenText => HiddenCount == 0 ? null
            : HiddenCount == 1 ? "1 favorite is hidden because the star no longer exists at the current density."
            : BrowseFormat.Count(HiddenCount) + " favorites are hidden because the star no longer exists at the current density.";

        /// <summary>Live distance of a row's star from the origin state at <paramref name="ut"/>.</summary>
        public StarMotion Live(FavoriteRow row, in GalacticState origin, double ut) => StarMotion.Compute(Model, origin, row.X, row.Y, row.Z, ut);

        /// <summary>Builds the view.</summary>
        /// <param name="edits">Favourites and renames captured on the main thread.</param>
        /// <param name="stars">Generator of the current galaxy (its seed decides which favourites belong here).</param>
        /// <param name="systems">Generates systems for body favourites and stars' proper names; null skips both (body favourites are then hidden).</param>
        /// <param name="kind">Chip filter.</param>
        /// <param name="sort">Within groups; groups follow their first row.</param>
        /// <param name="origin">Distances are measured from here.</param>
        /// <param name="model">Galactic rotation.</param>
        /// <param name="ut">Universal time (s).</param>
        public static FavoritesView Build(BrowseEdits edits, SectorGenerator stars, SystemGenerator? systems, FavoriteKindFilter kind, FavoriteSort sort,
            BrowseOrigin origin, GalacticOrbitModel model, double ut)
        {
            if (edits == null) throw new ArgumentNullException(nameof(edits));
            if (stars == null) throw new ArgumentNullException(nameof(stars));
            if (origin == null) throw new ArgumentNullException(nameof(origin));
            if (model == null) throw new ArgumentNullException(nameof(model));

            GalaxyParameters p = stars.Parameters;
            GalacticState o = origin.StateAt(model, ut);
            var counts = new Dictionary<SectorCoord, int>();
            var systemCache = new Dictionary<Vbid, StarSystemData>();
            var rows = new List<FavoriteRow>();
            int hidden = 0;

            foreach (Vbid id in edits.Favorites)
            {
                if (id.Seed != stars.Seed)
                {
                    hidden++;
                    continue;
                }
                // Generated stars by their sector's count (kept per sector); the special systems through the resolver (DS9): the
                // galactic centre is listed, home (stock Kerbol, not a listed star) is not.
                bool exists;
                if (GalaxyObjects.IsSpecial(id)) exists = GalaxyObjects.KindOf(stars, id) == GalaxyObjectKind.Centre;
                else
                {
                    if (!counts.TryGetValue(id.Sector, out int count)) counts[id.Sector] = count = stars.StarCount(id.Sector);
                    exists = id.StarIndex < count;
                }
                if (!exists)
                {
                    hidden++;
                    continue;
                }
                bool isBody = id.Depth > 0;
                if (isBody ? kind == FavoriteKindFilter.Stars : kind == FavoriteKindFilter.Bodies)
                {
                    // Still check existence so the hidden count does not depend on the chip.
                    if (isBody && Resolve(id, stars, systems, systemCache, edits) == null) hidden++;
                    continue;
                }
                FavoriteRow? row = Resolve(id, stars, systems, systemCache, edits);
                if (row == null)
                {
                    hidden++;
                    continue;
                }
                var motion = StarMotion.Compute(model, o, row.X, row.Y, row.Z, ut);
                rows.Add(new FavoriteRow(row.Id, row.Star, row.Name, row.SubLine, row.BodyKind, motion.DistanceLy, row.X, row.Y, row.Z));
            }

            rows.Sort((a, b) =>
            {
                int c = sort == FavoriteSort.Name ? NaturalComparer.Compare(a.Name, b.Name) : a.DistanceLy.CompareTo(b.DistanceLy);
                return c != 0 ? c : string.CompareOrdinal(a.Id.ToString(), b.Id.ToString());
            });

            var order = new List<SectorCoord>();
            var bySector = new Dictionary<SectorCoord, List<FavoriteRow>>();
            foreach (FavoriteRow r in rows)
            {
                if (!bySector.TryGetValue(r.Sector, out var list))
                {
                    bySector[r.Sector] = list = new List<FavoriteRow>();
                    order.Add(r.Sector);
                }
                list.Add(r);
            }
            var groups = new List<FavoriteGroup>(order.Count);
            foreach (SectorCoord s in order) groups.Add(new FavoriteGroup(s, bySector[s].ToArray()));
            return new FavoritesView(groups, edits.Favorites.Count, hidden, rows.Count, model);
        }

        private static FavoriteRow? Resolve(Vbid id, SectorGenerator stars, SystemGenerator? systems, Dictionary<Vbid, StarSystemData> cache,
            BrowseEdits edits)
        {
            StarSystemData? system = null;
            if (!GalaxyObjects.TryStar(stars, id, out StarRecord? found) || found == null) return null;
            StarRecord star = found;
            bool centre = GalacticCentre.IsCentre(id);
            RegionMap? regions = centre ? new RegionMap(stars.Seed, stars.Parameters) : null;
            var (x, y, z) = GalaxyPosition.Of(star).Galactocentric(stars.Parameters);
            if (systems != null && !cache.TryGetValue(star.Id, out system))
            {
                system = centre ? GalacticCentre.System(stars.Seed, regions!) : systems.Generate(star);
                cache[star.Id] = system;
            }
            string starName = edits.DisplayName(star.Id, system?.DisplayName ?? (regions != null ? GalaxyObjects.CatalogName(star, regions) : star.CatalogName));
            if (id.Depth == 0)
            {
                string sub = centre
                    ? BrowseFormat.StarBadge(star.SpectralClass, StarKind.BlackHole) + BrowseFormat.Dot + BrowseFormat.SolarMass(star.MassSolar)
                    : "Star" + BrowseFormat.Dot + BrowseFormat.ClassShort(star.SpectralClass) + BrowseFormat.Dot + BrowseFormat.SolarMass(star.MassSolar);
                return new FavoriteRow(id, star, starName, sub, null, 0, x, y, z);
            }
            if (system == null) return null;
            if (id.Depth == 1 && id.OrbitIndex(0) == CompanionChildIndex && system.Companion != null && system.Companion.Layout == CompanionLayout.Orbiting)
                return new FavoriteRow(id, star, edits.DisplayName(id, system.DisplayName + " B"), "Companion star" + BrowseFormat.Dot + starName, null, 0, x, y, z);
            BodyData? body = FindBody(system, id);
            if (body == null) return null;
            return new FavoriteRow(id, star, edits.DisplayName(id, body.DisplayName), BrowseFormat.BodyKindLabel(body.Kind) + BrowseFormat.Dot + starName,
                body.Kind, 0, x, y, z);
        }

        /// <summary>Finds a planet or moon of <paramref name="system"/> by VBID, or null.</summary>
        public static BodyData? FindBody(StarSystemData system, Vbid id)
        {
            if (system == null || id == null || id.Depth == 0 || id.Depth > 2) return null;
            foreach (BodyData p in system.Planets)
            {
                if (id.Depth == 1 && p.Id.Equals(id)) return p;
                if (id.Depth == 2 && p.Id.OrbitIndex(0) == id.OrbitIndex(0))
                    foreach (BodyData m in p.Moons)
                        if (m.Id.Equals(id)) return m;
            }
            return null;
        }
    }
}
