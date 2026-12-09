using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Browse
{
    /// <summary>
    /// The stars of one sector unpacked once into arrays (ui-design §5.2: "StarRecord values unpacked once"), plus their
    /// catalogue names and the sector's region. Build it on a worker thread when a sector is opened and cache it while the
    /// sector stays in view; every list query over the sector reuses it. Immutable and thread-safe after construction.
    /// A special system (the galactic centre, <see cref="ForCentre"/>) is a source of its own, listed beside the sectors.
    /// </summary>
    public sealed class SectorStars
    {
        internal readonly double[] X, Y, Z;     // galactocentric ly at UT 0
        internal readonly double[] MassSolar;
        internal readonly SpectralClass[] Class;
        internal readonly string[] CatalogNames;
        private readonly IReadOnlyList<StarRecord> _records;

        private SectorStars(ulong seed, SectorCoord sector, IReadOnlyList<StarRecord> records, GalaxyParameters p, GalacticRegion? region,
            string? specialName = null)
        {
            Seed = seed;
            Sector = sector;
            Parameters = p;
            Region = region;
            IsSpecial = specialName != null;
            _records = records;
            int n = records.Count;
            X = new double[n];
            Y = new double[n];
            Z = new double[n];
            MassSolar = new double[n];
            Class = new SpectralClass[n];
            CatalogNames = new string[n];
            double ox = sector.X * (double)p.SectorSizeLy, oy = sector.Y * (double)p.SectorSizeLy, oz = sector.Z * (double)p.SectorSizeLy;
            string prefix = "PG " + sector + "-";
            for (int i = 0; i < n; i++)
            {
                StarRecord r = records[i];
                if (r.Id.Sector != sector || (IsSpecial ? !GalaxyObjects.IsReservedIndex(r.Id.StarIndex) : r.Id.StarIndex != i))
                    throw new ArgumentException("Records must be the sector's stars in index order.", nameof(records));
                X[i] = ox + r.LocalMilliLyX / 1000.0;
                Y[i] = oy + r.LocalMilliLyY / 1000.0;
                Z[i] = oz + r.LocalMilliLyZ / 1000.0;
                MassSolar[i] = r.MassSolar;
                Class[i] = r.SpectralClass;
                CatalogNames[i] = specialName ?? prefix + i.ToString(CultureInfo.InvariantCulture);
            }
        }

        /// <summary>Generates the sector (thread-safe; call it on a worker). <paramref name="regions"/> names the sector's region.</summary>
        public static SectorStars Generate(SectorGenerator generator, SectorCoord sector, RegionMap? regions = null)
        {
            if (generator == null) throw new ArgumentNullException(nameof(generator));
            return new SectorStars(generator.Seed, sector, generator.Generate(sector), generator.Parameters, regions?.Classify(sector));
        }

        /// <summary>Wraps already generated records (index order, all from <paramref name="sector"/>).</summary>
        public static SectorStars FromRecords(ulong seed, SectorCoord sector, IReadOnlyList<StarRecord> records, GalaxyParameters parameters, GalacticRegion? region = null) =>
            new SectorStars(seed, sector, records ?? throw new ArgumentNullException(nameof(records)), parameters ?? throw new ArgumentNullException(nameof(parameters)), region);

        /// <summary>
        /// The galactic centre as a list source (docs/deep-sky-plan.md step 8): one row, named "&lt;core&gt; A*". Pass it
        /// to <see cref="StarListSnapshot.Build"/> with the sectors whenever the list should be able to show the centre (for
        /// example when sector (0, 0, 0) is listed, or for a search). It shows only while no class filter is set.
        /// </summary>
        public static SectorStars ForCentre(SectorGenerator generator, RegionMap regions)
        {
            if (generator == null) throw new ArgumentNullException(nameof(generator));
            if (regions == null) throw new ArgumentNullException(nameof(regions));
            return new SectorStars(generator.Seed, GalacticCentre.Sector, new[] { GalacticCentre.Record(generator.Seed) }, generator.Parameters,
                regions.Classify(GalacticCentre.Sector), GalacticCentre.Name(regions));
        }

        public ulong Seed { get; }
        public SectorCoord Sector { get; }
        public GalaxyParameters Parameters { get; }

        /// <summary>
        /// True for a special system's source (<see cref="ForCentre"/>): its rows are not the sector's generated stars, so a
        /// row's position and its star index differ (<see cref="StarIndexAt"/>), and its names are proper names.
        /// </summary>
        public bool IsSpecial { get; }

        /// <summary>Region at the sector centre (null when no <see cref="RegionMap"/> was given).</summary>
        public GalacticRegion? Region { get; }

        public int Count => _records.Count;

        public StarRecord this[int index] => _records[index];

        /// <summary>The star index of row <paramref name="index"/> (equal to it for a generated sector).</summary>
        public int StarIndexAt(int index) => _records[index].Id.StarIndex;

        public string CatalogName(int index) => CatalogNames[index];
    }
}
