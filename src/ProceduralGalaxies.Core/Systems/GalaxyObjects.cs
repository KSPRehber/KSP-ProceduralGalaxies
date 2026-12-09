using System;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;

namespace ProceduralGalaxies.Core.Systems
{
    /// <summary>What a star VBID stands for.</summary>
    public enum GalaxyObjectKind
    {
        /// <summary>Not a star of this galaxy: another seed, or a star index the sector does not hold.</summary>
        Unknown,
        /// <summary>A generated star.</summary>
        Generated,
        /// <summary>Kerbol (<see cref="HomeSystem"/>): stock bodies, no generated system.</summary>
        Home,
        /// <summary>The supermassive black hole at the galactic centre (<see cref="GalacticCentre"/>).</summary>
        Centre,
    }

    /// <summary>
    /// One lookup from a star VBID to its record, position and system, for generated stars and the special systems
    /// (home and the galactic centre) alike (docs/deep-sky-plan.md DS9). Use it instead of
    /// <c>GenerateStar(id.Sector, id.StarIndex)</c> after a <c>StarCount</c> check, so a new special system needs no change
    /// at the call sites. Works on any depth of VBID (a planet's VBID resolves its star). Pure and thread-safe.
    /// </summary>
    public static class GalaxyObjects
    {
        /// <summary>The lowest star index reserved for special systems; generated stars sit far below it.</summary>
        public const int FirstReservedIndex = GalacticCentre.StarIndex;

        /// <summary>True when <paramref name="starIndex"/> belongs to a special system, never to a generated star.</summary>
        public static bool IsReservedIndex(int starIndex) => starIndex >= FirstReservedIndex;

        /// <summary>The kind of star <paramref name="id"/> names, without generating anything but the sector's count.</summary>
        public static GalaxyObjectKind KindOf(SectorGenerator generator, Vbid? id)
        {
            if (generator == null) throw new ArgumentNullException(nameof(generator));
            if (id == null || id.Seed != generator.Seed) return GalaxyObjectKind.Unknown;
            if (HomeSystem.IsHome(id)) return GalaxyObjectKind.Home;
            if (GalacticCentre.IsCentre(id)) return GalaxyObjectKind.Centre;
            if (IsReservedIndex(id.StarIndex)) return GalaxyObjectKind.Unknown;
            return id.StarIndex < generator.StarCount(id.Sector) ? GalaxyObjectKind.Generated : GalaxyObjectKind.Unknown;
        }

        /// <summary>True for home and the centre (by VBID alone).</summary>
        public static bool IsSpecial(Vbid? id) => id != null && (HomeSystem.IsHome(id) || GalacticCentre.IsCentre(id));

        /// <summary>
        /// The star record of a generated star or of the centre. Home has none (it is stock Kerbol): false, as for an
        /// unknown VBID.
        /// </summary>
        public static bool TryStar(SectorGenerator generator, Vbid? id, out StarRecord? star)
        {
            star = null;
            switch (KindOf(generator, id))
            {
                case GalaxyObjectKind.Generated:
                    star = generator.GenerateStar(id!.Sector, id.StarIndex);
                    return true;
                case GalaxyObjectKind.Centre:
                    star = GalacticCentre.Record(generator.Seed);
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>Where a star sits: generated stars, home and the centre.</summary>
        public static bool TryPosition(SectorGenerator generator, Vbid? id, out GalaxyPosition position)
        {
            position = default;
            switch (KindOf(generator, id))
            {
                case GalaxyObjectKind.Generated:
                    position = GalaxyPosition.Of(generator.GenerateStar(id!.Sector, id.StarIndex));
                    return true;
                case GalaxyObjectKind.Home:
                    position = HomeSystem.Position(generator.Parameters);
                    return true;
                case GalaxyObjectKind.Centre:
                    position = GalacticCentre.Position();
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Where a star sits (<see cref="TryPosition"/>: generated stars, home, the centre). A VBID the galaxy does not hold
        /// (another density's star in an old save) falls back to its sector's generator, as every lookup did before the
        /// resolver, so nothing that worked before throws now.
        /// </summary>
        public static GalaxyPosition PositionOf(SectorGenerator generator, Vbid id)
        {
            if (generator == null) throw new ArgumentNullException(nameof(generator));
            if (id == null) throw new ArgumentNullException(nameof(id));
            if (TryPosition(generator, id, out GalaxyPosition at)) return at;
            // Special systems sit where they sit whatever the generator's seed.
            if (HomeSystem.IsHome(id)) return HomeSystem.Position(generator.Parameters);
            if (GalacticCentre.IsCentre(id)) return GalacticCentre.Position();
            return GalaxyPosition.Of(generator.GenerateStar(id.Sector, id.StarIndex));
        }

        /// <summary>
        /// The system in real units: generated by <paramref name="systems"/> for a generated star, built by
        /// <see cref="GalacticCentre.System"/> for the centre. Home has none (stock bodies): false.
        /// </summary>
        public static bool TrySystem(SectorGenerator generator, SystemGenerator systems, RegionMap regions, Vbid? id, out StarSystemData? system)
        {
            if (systems == null) throw new ArgumentNullException(nameof(systems));
            if (regions == null) throw new ArgumentNullException(nameof(regions));
            system = null;
            switch (KindOf(generator, id))
            {
                case GalaxyObjectKind.Generated:
                    system = systems.Generate(generator.GenerateStar(id!.Sector, id.StarIndex));
                    return true;
                case GalaxyObjectKind.Centre:
                    system = GalacticCentre.System(generator.Seed, regions);
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// The pool limits to map <paramref name="id"/>'s system with: <paramref name="basePool"/>, or for the centre the
        /// same with its larger sphere of influence (DS11). No other system maps differently.
        /// </summary>
        public static PoolLimits PoolFor(Vbid? id, PoolLimits basePool)
        {
            if (basePool == null) throw new ArgumentNullException(nameof(basePool));
            return GalacticCentre.IsCentre(id) ? GalacticCentre.Pool(basePool) : basePool;
        }

        /// <summary>
        /// A star's sphere of influence at real scale (flying plan FD20): the mapper's ProxyStar SOI for every star, the
        /// centre's 5e13 m exception (DS11), Kerbol's re-asserted value for home.
        /// </summary>
        public static double SphereOfInfluenceM(Vbid? id) =>
            GalacticCentre.IsCentre(id) ? GalacticCentre.SphereOfInfluenceM : id != null && HomeSystem.IsHome(id) ? Flight.FlightConstants.KerbolSoiM : Flight.FlightConstants.StarSoiM;

        /// <summary>
        /// The name a star is listed by before any rename: a generated star's catalogue designation ("PG 12.-3.0-42"), the
        /// centre's proper name ("&lt;core&gt; A*").
        /// </summary>
        public static string CatalogName(StarRecord star, RegionMap regions)
        {
            if (star == null) throw new ArgumentNullException(nameof(star));
            if (regions == null) throw new ArgumentNullException(nameof(regions));
            return GalacticCentre.IsCentre(star.Id) ? GalacticCentre.Name(regions) : star.CatalogName;
        }

        /// <summary>What a star is, in two or three words for a one-line description: "G star", or "Supermassive black hole".</summary>
        public static string KindText(StarRecord star)
        {
            if (star == null) throw new ArgumentNullException(nameof(star));
            return GalacticCentre.IsCentre(star.Id) ? "Supermassive black hole" : star.SpectralClass + " star";
        }
    }
}
