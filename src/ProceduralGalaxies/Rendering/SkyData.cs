using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using ProceduralGalaxies.Core.DeepSky;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;

namespace ProceduralGalaxies.Rendering
{
    /// <summary>
    /// Everything one system's sky needs, built on a worker from Core alone (docs/p5-plan.md step 4): the resolved stars,
    /// the nebula and cluster sprites (only with <see cref="SkySettings.Nebulae"/>), the constellation lines and the baked
    /// far tier. No Unity object is touched here; <see cref="SkyRenderer"/> uploads the result on the main thread.
    /// </summary>
    internal sealed class SkyData
    {
        public Vbid System;
        public GalaxyPosition Origin;
        public SkyRotation Rotation;
        public SkyStarMesh Stars;
        public AngularPicker Picker;
        /// <summary>The glowing sprites to draw; null when built without nebulae.</summary>
        public SkySpriteMesh Sprites;
        /// <summary>Whether this sky was built with nebula and cluster glows (<see cref="SkySettings.Nebulae"/> at the build).</summary>
        public bool Nebulae;
        public SkyConstellationLines Lines;
        public FarSkyBake Far;
        public SectorGenerator Generator;
        public double QueryMs, SpritesMs, PackMs, LinesMs, FarMs, TotalMs;
        public int VisibleStars;
        /// <summary>Whether Kerbol was added to this generated sky (FD11; false for home's own sky or when Kerbol is too faint).</summary>
        public bool HomeShown;

        /// <summary>Dark clouds this far out shape the far tier; beyond it they are too small to matter at 2k faces.</summary>
        private const double CloudSearchRadiusLy = 1000;

        /// <summary>Glows off: no additive sprites, no globular clusters. The dark clouds are chosen as with glows on.</summary>
        private static readonly SkySpriteOptions DarkCloudsOnly = new SkySpriteOptions(includeGlobularClusters: false, maxAdditive: 0);

        /// <summary>
        /// Builds the sky of <paramref name="system"/>. With <paramref name="nebulae"/> false no glowing sprite is measured or
        /// packed; the dark nebulae are still collected, because the star packer dims the stars behind them, so the stars
        /// look the same either way.
        /// </summary>
        public static SkyData Build(ulong seed, int densityPerMille, Vbid system, GalaxyPosition origin, bool nebulae, CancellationToken ct)
        {
            var total = Stopwatch.StartNew();
            var p = new GalaxyParameters(densityPerMille: densityPerMille);
            var gen = new SectorGenerator(seed, p);
            var deep = new DeepSkyGenerator(seed, p);
            var d = new SkyData { System = system, Origin = origin, Rotation = SkyFrame.ForSystem(system), Generator = gen, Nebulae = nebulae };
            SpriteMapping mapping = SpriteMapping.Default;

            var sw = Stopwatch.StartNew();
            int h = (int)Math.Ceiling(SkySettings.ResolveRadiusLy / p.SectorSizeLy);
            var sectors = new List<SectorCoord>();
            SectorCoord c = origin.Sector;
            for (long x = -h; x <= h; x++)
                for (long y = -h; y <= h; y++)
                    for (long z = -h; z <= h; z++)
                        sectors.Add(new SectorCoord(c.X + x, c.Y + y, c.Z + z));
            var query = new VisibleStarQuery(gen, new VisibleStarQueryOptions { MaxCacheBytes = 0 });
            VisibleStarList list = query.Run(new VisibleStarRequest(origin, sectors, mapping.LimitingMagnitude, SkySettings.MaxStars), ct);
            // FD11: Kerbol is not a generated star, so a generated system's sky gets it added where it is (its body is
            // there too, at its real position). Constellations keep the generated stars only, so their figures don't change.
            VisibleStarList drawn = list;
            if (!HomeSystem.IsHome(system))
            {
                VisibleStar? home = HomeSystem.SeenFrom(origin, seed, p, mapping.LimitingMagnitude);
                if (home.HasValue) drawn = list.With(home.Value);
            }
            d.VisibleStars = drawn.Stars.Count;
            d.HomeShown = drawn != list;
            d.QueryMs = sw.Elapsed.TotalMilliseconds;

            sw.Restart();
            // The absorbing (dark) sprites are kept and sorted on their own, so dropping the additive ones leaves the same
            // dark clouds: stars are dimmed identically with glows on or off.
            SkySpriteSet sprites = SkySpriteBuilder.Build(deep, origin, nebulae ? null : DarkCloudsOnly, cancellation: ct);
            d.SpritesMs = sw.Elapsed.TotalMilliseconds;

            sw.Restart();
            d.Stars = SkyStarPacker.Pack(drawn, d.Rotation, mapping, sprites, ct);
            d.Picker = d.Stars.CreatePicker();
            d.Sprites = nebulae ? SkySpriteMesh.Pack(sprites, d.Rotation) : null;
            d.PackMs = sw.Elapsed.TotalMilliseconds;

            sw.Restart();
            d.Lines = SkyConstellationLines.Build(ConstellationMap.Build(list, seed), list, d.Rotation);
            d.LinesMs = sw.Elapsed.TotalMilliseconds;

            ct.ThrowIfCancellationRequested();
            sw.Restart();
            var request = new FarSkyRequest(seed, p, origin, d.Rotation, SkySettings.ResolveRadiusLy, mapping,
                new FarSkySettings(faceResolution: SkySettings.FaceResolution, cloudSearchRadiusLy: CloudSearchRadiusLy), new DeepSkyClouds(deep, p));
            d.Far = FarSkyBaker.Bake(request, ct);
            d.FarMs = sw.Elapsed.TotalMilliseconds;
            d.TotalMs = total.Elapsed.TotalMilliseconds;
            return d;
        }
    }

    /// <summary>
    /// The far tier's dark clouds (<see cref="IFarSkyClouds"/>): dark nebulae from <see cref="DeepSkyGenerator.GenerateField"/>.
    /// They are baked into the far tier, and the resolved stars behind them are dimmed by the star packer; the absorbing
    /// sprites are not drawn, so nothing is dimmed twice (docs/p5-plan.md step 2, open item).
    /// </summary>
    internal sealed class DeepSkyClouds : IFarSkyClouds
    {
        private readonly DeepSkyGenerator deep;
        private readonly GalaxyParameters parameters;

        public DeepSkyClouds(DeepSkyGenerator deep, GalaxyParameters parameters)
        {
            this.deep = deep;
            this.parameters = parameters;
        }

        public int Version => 1;

        public IReadOnlyList<FarSkyCloud> CloudsNear(GalaxyPosition viewer, double radiusLy)
        {
            int h = (int)Math.Ceiling((radiusLy + DeepSkyGenerator.MaxRadiusLy) / parameters.SectorSizeLy);
            SectorCoord c = viewer.Sector;
            var slabs = new List<FarSkyCloud>[2 * h + 1];
            // One slab of sectors per task; the result is concatenated in slab order, so it does not depend on scheduling.
            System.Threading.Tasks.Parallel.For(0, slabs.Length, i =>
            {
                var found = new List<FarSkyCloud>();
                long x = i - h;
                for (long y = -h; y <= h; y++)
                    for (long z = -h; z <= h; z++)
                        foreach (DeepSkyObject o in deep.GenerateField(new SectorCoord(c.X + x, c.Y + y, c.Z + z)))
                        {
                            if (o.Kind != DeepSkyKind.DarkNebula || !(o.Opacity > 0)) continue;
                            var (dx, dy, dz) = viewer.DeltaTo(o.Position, parameters);
                            if (Math.Sqrt(dx * dx + dy * dy + dz * dz) - o.RadiusLy > radiusLy) continue;
                            found.Add(new FarSkyCloud(o.Position, o.RadiusLy, o.Opacity));
                        }
                slabs[i] = found;
            });
            var clouds = new List<FarSkyCloud>();
            foreach (List<FarSkyCloud> s in slabs) clouds.AddRange(s);
            return clouds;
        }
    }
}
