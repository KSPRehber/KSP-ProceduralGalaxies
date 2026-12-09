using System.Collections.Generic;
using ProceduralGalaxies.Core.Browse;
using ProceduralGalaxies.Core.Delta;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.UI
{
    /// <summary>
    /// What the browse panels share about the save's galaxy: the generators for its seed and density, a
    /// worker-readable copy of the delta layer, the origin distances are measured from, and a small cache of
    /// generated sectors. One per (seed, density); rebound to each scene's <see cref="GalaxyScenario"/>.
    ///
    /// Threading: everything here is touched on the main thread except <see cref="Sector"/> and the immutable
    /// members a worker is handed (<see cref="Stars"/>, <see cref="Systems"/>, <see cref="Regions"/>,
    /// <see cref="Mapper"/>, <see cref="Parameters"/>, <see cref="Model"/> and the <see cref="Edits"/> /
    /// <see cref="Origin"/> objects captured at request time). Those are pure Core types, safe on any thread.
    /// The live <see cref="DeltaLayer"/> is main-thread only and never leaves this class except for EditActions,
    /// which the panels call from button handlers (main thread).
    ///
    /// Not in the requested file list: added under UI/ because three panels and the detail pane need the same
    /// generator/edits/origin plumbing, and duplicating it three times would let them drift.
    /// </summary>
    internal sealed class GalaxyContext
    {
        /// <summary>The single muted line every panel shows when the save has no galaxy (ui-design §6).</summary>
        public const string NoGalaxyText = "This save has no galaxy yet. Visit the Space Center to create it.";

        /// <summary>
        /// Where distances are measured from at home (Kerbol's system): Kerbol's place in the galaxy, the centre of this
        /// sector (about 27 000 ly out in the disc; <see cref="Core.Sky.HomeSystem"/>).
        /// </summary>
        public static readonly SectorCoord FallbackSector = Core.Sky.HomeSystem.Sector;

        private const int SectorCacheSize = 6;

        private static GalaxyContext current;

        private DeltaLayer layer;
        private bool editsDirty = true;
        private Vbid originStar;
        /// <summary>The star <see cref="BuildOrigin"/> last ran for (null = home), so an unusable one is not rebuilt every frame.</summary>
        private Vbid originFor;
        private string originCatalogName = "";
        private bool originBuilt;

        // Sector cache: read and written by workers, hence the lock.
        private readonly object cacheGate = new object();
        private readonly Dictionary<SectorCoord, SectorStars> cache = new Dictionary<SectorCoord, SectorStars>();
        private readonly LinkedList<SectorCoord> lru = new LinkedList<SectorCoord>();

        private GalaxyContext(ulong seed, int densityPerMille)
        {
            Seed = seed;
            DensityPerMille = densityPerMille;
            Parameters = new GalaxyParameters(densityPerMille: densityPerMille);
            Stars = new SectorGenerator(seed, Parameters);
            Systems = new SystemGenerator(Parameters);
            Regions = new RegionMap(seed, Parameters);
            Mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default);
        }

        public ulong Seed { get; }
        public int DensityPerMille { get; }
        public GalaxyParameters Parameters { get; }
        public SectorGenerator Stars { get; }
        public SystemGenerator Systems { get; }
        public RegionMap Regions { get; }
        public KspMapper Mapper { get; }

        /// <summary>The galactic centre's mapper: the same, with its 5e13 m SOI (deep-sky plan DS11), so S2 is kept.</summary>
        private KspMapper centreMapper;

        /// <summary>
        /// The mapper for <paramref name="id"/>'s system (<see cref="GalaxyObjects.PoolFor"/>): <see cref="Mapper"/>, or the
        /// centre's own. Main thread; the mapper itself is safe to hand to a worker.
        /// </summary>
        public KspMapper MapperFor(Vbid id) =>
            !GalacticCentre.IsCentre(id) ? Mapper : centreMapper ?? (centreMapper = new KspMapper(ScaleProfile.Stock, GalaxyObjects.PoolFor(id, PoolLimits.Default)));

        public GalacticOrbitModel Model => GalacticOrbitModel.Default;

        /// <summary>The scenario's live layer, for EditActions. Main thread only.</summary>
        public DeltaLayer Layer => layer;

        /// <summary>Immutable copy of the layer, safe to hand to a worker. Re-captured after every change.</summary>
        public BrowseEdits Edits { get; private set; } = BrowseEdits.Empty;

        /// <summary>Bumped on every re-capture of <see cref="Edits"/>; panels compare it to know when to rebuild.</summary>
        public int EditsRevision { get; private set; }

        public BrowseOrigin Origin { get; private set; }

        /// <summary>Bumped whenever <see cref="Origin"/> changes (where you are changed: a trip, a vessel switch, the map's focus).</summary>
        public int OriginRevision { get; private set; }

        /// <summary>"Distances from Hjalmar's Star" or "Distances from the centre of sector 420.0.0".</summary>
        public string OriginLabel { get; private set; } = "";

        /// <summary>
        /// The star of the generated system you are in (<see cref="Pool.WhereYouAre"/>: the vessel's in flight, the map target's
        /// in map view and the Tracking Station), or null at home.
        /// </summary>
        public Vbid CurrentSystem => originStar;

        /// <summary>The sector the origin is in: the current system's, otherwise <see cref="FallbackSector"/>.</summary>
        public SectorCoord HomeSector { get; private set; } = FallbackSector;

        /// <summary>
        /// The context for the loaded save, or null when it has no galaxy yet. Main thread; cheap enough to call
        /// every frame (a few reference comparisons unless something changed).
        /// </summary>
        public static GalaxyContext Get()
        {
            var sc = GalaxyScenario.Instance;
            if (sc == null || !sc.IsInitialized) return null;

            if (current == null || current.Seed != sc.Seed || current.DensityPerMille != sc.DensityPerMille)
            {
                current?.Unbind();
                current = new GalaxyContext(sc.Seed, sc.DensityPerMille);
            }
            current.Bind(sc);
            return current;
        }

        /// <summary>Universal time for live values. Main thread.</summary>
        public static double Ut =>
            Planetarium.fetch != null ? Planetarium.GetUniversalTime() : (HighLogic.CurrentGame?.UniversalTime ?? 0.0);

        /// <summary>The one muted line of the no-galaxy state.</summary>
        public static void BuildNoGalaxy(El host) => UIF.Muted(host, NoGalaxyText, Theme.FontSm).Body();

        /// <summary>Region name at a sector's centre ("Kerdun Arm, outer reach"). Pure, cheap; main thread is fine.</summary>
        public string RegionName(SectorCoord sector) => Regions.Classify(sector).FullName;

        private SectorStars centreStars;

        /// <summary>
        /// The galactic centre as a one-row list source (deep-sky plan step 8): listed beside sector (0, 0, 0) and in
        /// searches. Thread-safe (built once; a race builds the same value twice).
        /// </summary>
        public SectorStars CentreStars => centreStars ?? (centreStars = SectorStars.ForCentre(Stars, Regions));

        /// <summary>
        /// The generated stars of a sector, from the cache or generated now. Thread-safe: call it on a worker
        /// (a core sector is ~20 000 stars and takes tens of milliseconds).
        /// </summary>
        public SectorStars Sector(SectorCoord sector)
        {
            lock (cacheGate)
            {
                if (cache.TryGetValue(sector, out var hit))
                {
                    lru.Remove(sector);
                    lru.AddFirst(sector);
                    return hit;
                }
            }

            // Outside the lock: two workers asking for the same new sector both generate it, which is wasted
            // work but correct (the result is deterministic), and nobody waits behind a 50 ms generation.
            var stars = SectorStars.Generate(Stars, sector, Regions);

            lock (cacheGate)
            {
                if (!cache.ContainsKey(sector))
                {
                    cache[sector] = stars;
                    lru.AddFirst(sector);
                    while (lru.Count > SectorCacheSize)
                    {
                        cache.Remove(lru.Last.Value);
                        lru.RemoveLast();
                    }
                }
            }
            return stars;
        }

        private void Bind(GalaxyScenario sc)
        {
            if (!ReferenceEquals(layer, sc.Edits))
            {
                if (layer != null) layer.Changed -= OnLayerChanged;
                layer = sc.Edits;
                layer.Changed += OnLayerChanged;
                editsDirty = true;
            }

            if (editsDirty)
            {
                editsDirty = false;
                Edits = BrowseEdits.Capture(layer);
                EditsRevision++;
                // The current star may just have been renamed.
                if (originStar != null) OriginLabel = "Distances from " + Edits.DisplayName(originStar, originCatalogName);
            }

            // Where you are (double pool step 3, P4's D3), not "the loaded system": with two systems loaded there is none, and
            // at home a loaded system is somewhere else. Every panel reads it through CurrentSystem (DetailPane, TravelPanel,
            // SystemPanel, GalaxyPanel). Home is null, as before any system was loaded.
            Vbid cs = Pool.WhereYouAre.System();
            if (cs != null && Core.Sky.HomeSystem.IsHome(cs)) cs = null;
            if (!originBuilt || !Equals(cs, originFor)) BuildOrigin(cs);
        }

        private void Unbind()
        {
            if (layer != null) layer.Changed -= OnLayerChanged;
            layer = null;
        }

        // DeltaLayer raises this from Rename/SetFavorite, which only ever run on the main thread.
        private void OnLayerChanged(Vbid id) => editsDirty = true;

        private void BuildOrigin(Vbid cs)
        {
            originBuilt = true;
            originFor = cs;
            OriginRevision++;

            // A generated star or the galactic centre (the shared resolver, deep-sky plan DS9).
            if (cs != null && cs.Depth == 0 && GalaxyObjects.TryStar(Stars, cs, out StarRecord star) && star != null)
            {
                originStar = cs;
                originCatalogName = GalaxyObjects.CatalogName(star, Regions);
                Origin = BrowseOrigin.AtStar(star, Parameters);
                HomeSector = cs.Sector;
                OriginLabel = "Distances from " + Edits.DisplayName(cs, originCatalogName);
                return;
            }

            // At home there is no generated star the player is "at" (Kerbol is not one), so distances are measured from the
            // centre of FallbackSector, co-moving with galactic rotation the way a home star would. The label says so
            // rather than pretending.
            originStar = null;
            Origin = BrowseOrigin.CoMoving(GalaxyPosition.CentreOf(FallbackSector, Parameters), Parameters);
            HomeSector = FallbackSector;
            OriginLabel = "Distances from the centre of sector " + FallbackSector;
        }
    }
}
