using System.Collections.Generic;
using ProceduralGalaxies.Core.Browse;
using ProceduralGalaxies.Core.Delta;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.Core.Tests.Browse
{
    internal static class BrowseFixture
    {
        public const ulong Seed = 0xC0FFEE;
        public static readonly GalaxyParameters P = GalaxyParameters.Default;
        public static readonly SectorGenerator Gen = new SectorGenerator(Seed, P);
        public static readonly RegionMap Regions = new RegionMap(Seed, P);

        /// <summary>A mid-disc sector of modest size (fast tests).</summary>
        public static readonly SectorCoord Outer = new SectorCoord(120, 0, 0);

        /// <summary>A sector next to the core: about 20 000 stars at default density.</summary>
        public static readonly SectorCoord Dense = new SectorCoord(0, 0, 0);

        private static readonly Dictionary<SectorCoord, SectorStars> Cache = new Dictionary<SectorCoord, SectorStars>();

        public static SectorStars Sector(SectorCoord s)
        {
            lock (Cache)
            {
                if (!Cache.TryGetValue(s, out var stars)) Cache[s] = stars = SectorStars.Generate(Gen, s, Regions);
                return stars;
            }
        }

        public static BrowseOrigin OriginAt(SectorStars sector, int index) => BrowseOrigin.AtStar(sector[index], P);

        public static BrowseEdits Edits(params (Vbid id, string? name, bool fav)[] edits)
        {
            var layer = new DeltaLayer();
            foreach (var (id, name, fav) in edits)
            {
                if (name != null) layer.Rename(id, name);
                if (fav) layer.SetFavorite(id, true);
            }
            return BrowseEdits.Capture(layer);
        }
    }
}
