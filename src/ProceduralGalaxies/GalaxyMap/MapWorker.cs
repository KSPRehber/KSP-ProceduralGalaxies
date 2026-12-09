using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using ProceduralGalaxies.Core.DeepSky;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Sky;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Map;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using UnityEngine;

namespace ProceduralGalaxies.GalaxyMap
{
    /// <summary>What the map shows for one camera state (docs/p5-plan.md step 5).</summary>
    internal sealed class MapRequest
    {
        public int Id;
        public GalaxyPosition Focus;
        public double ViewWidthLy;
        /// <summary>Star sectors and stand-in blocks the main thread already holds; the worker sends only the others.</summary>
        public HashSet<long> HeldSectors, HeldClouds;
    }

    /// <summary>
    /// The map's vertex: position relative to its batch, colour, uv0 (corner x, corner y, magnitude or radius, intensity).
    /// Fields in Unity's attribute order (Position, Color, TexCoord0): Unity reorders a layout given otherwise, and the
    /// interleaved data would then no longer match it.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct MapVertex
    {
        public Vector3 Position;
        public Color32 Color;
        public Vector4 Uv;
    }

    internal enum MapLayer { Stars, CloudPoints, DeepSky }

    /// <summary>One mesh, built as interleaved vertices on the worker so the main thread only copies it.</summary>
    internal sealed class MeshMessage
    {
        public int Request;
        public MapLayer Layer;
        /// <summary>Stars: the sector's key. Other layers: the piece number.</summary>
        public long Key;
        public SectorCoord Origin;
        public MapVertex[] Vertices;
        public int[] Indices;
        /// <summary>Index count per submesh, in order (sprites: additive, absorbing).</summary>
        public int[] SubmeshCounts;
        /// <summary>Stand-in level (<see cref="MapWorker.Levels"/>).</summary>
        public int Level;
    }

    /// <summary>A generated star's system for the map's system view.</summary>
    internal sealed class SystemMessage
    {
        public Vbid StarId;
        public MapSystemGeometry Geometry;
        public MaterializeSpec Spec;
        public double StarTemperatureK;
        public string Failure;
    }

    /// <summary>A body's colour map for its globe on the map: DXT data with mips (DXT5 for rocky bodies, DXT1 for giants).</summary>
    internal sealed class BodyTextureMessage
    {
        public Vbid Id;
        public byte[] Data;
        public int Width, Height;
        public bool Dxt5;
        /// <summary>A close-up texture (step 7b) for the body that fills the view, not its everyday one.</summary>
        public bool CloseUp;
        public double Ms;
        public string Failure;
    }

    /// <summary>Constellation figures, seen from home, as 3D lines.</summary>
    internal sealed class ConstellationMessage
    {
        public MapConstellationLines Lines;
        public string Failure;
    }

    /// <summary>The end of a request: what to keep, the sectors to pick from, and which layers were rebuilt.</summary>
    internal sealed class FrameMessage
    {
        public int Request;
        public HashSet<long> NeededSectors, NeededClouds;
        public List<SectorPhotometry> Resolved;
        /// <summary>Where the real stars are: the stand-ins leave a hole there. Radius 0 when no stars are resolved.</summary>
        public GalaxyPosition ResolveFocus;
        public double ResolveRadiusLy;
        public long ExpectedStars;
        /// <summary>Layers whose pieces this request replaced (an empty replacement clears the layer).</summary>
        public readonly List<MapLayer> Replaced = new List<MapLayer>();
        public double Ms;
        public string Timings;
    }

    /// <summary>
    /// The map's one worker thread. Requests are latest-wins: a new one abandons the one in progress at the next check.
    /// It reads Core only; the main thread uploads the results (<see cref="GalaxyMapScene"/>).
    /// </summary>
    internal sealed class MapWorker : IDisposable
    {
        /// <summary>Stars are resolved when the view is at most this wide.</summary>
        public const double StarsMaxViewLy = 800;
        /// <summary>Stand-in stars per cloud cell: a coarse level for wide views and a fine one closer in.</summary>
        internal sealed class CloudLevel
        {
            public int Index, SectorsPerCell, PointsPerCell;
            public string Name;
            public double MinViewLy, MaxViewLy, RadiusPerView, MinRadiusLy, MaxRadiusLy;
        }

        internal static readonly CloudLevel[] Levels =
        {
            new CloudLevel { Index = 0, Name = "coarse", SectorsPerCell = 8, PointsPerCell = 14, MinViewLy = 900, MaxViewLy = 20000,
                             RadiusPerView = 0.8, MinRadiusLy = 2048, MaxRadiusLy = 4096 },
            new CloudLevel { Index = 1, Name = "fine", SectorsPerCell = 2, PointsPerCell = 12, MinViewLy = 0, MaxViewLy = 3200,
                             RadiusPerView = 1.0, MinRadiusLy = 512, MaxRadiusLy = 1536 },
        };

        /// <summary>Cells per block edge: a block is 4³ cells, one mesh.</summary>
        private const int BlockCells = 4;
        /// <summary>Blocks further than this from the plane are skipped (density below 2 % of the plane's).</summary>
        private const double MaxBlockHeightLy = 4000;
        /// <summary>Deep-sky objects of the field (nebulae, open clusters) are built up to this view width.</summary>
        public const double DeepSkyMaxViewLy = 6000;
        public const long StarBudget = 250_000;
        private const long PhotometryCacheBytes = 48L << 20;

        private readonly SectorGenerator generator;
        private readonly DeepSkyGenerator deep;
        private readonly RegionMap regions;
        private readonly GalaxyParameters parameters;
        private readonly ulong seed;
        private readonly Thread thread;
        private readonly AutoResetEvent wake = new AutoResetEvent(false);
        private readonly object gate = new object();
        private MapRequest pending;
        private volatile int latest;
        private volatile bool stopping;

        private readonly Dictionary<SectorCoord, LinkedListNode<SectorPhotometry>> photometry = new Dictionary<SectorCoord, LinkedListNode<SectorPhotometry>>();
        private readonly LinkedList<SectorPhotometry> lru = new LinkedList<SectorPhotometry>();
        private long cachedBytes;
        /// <summary>Cloud cells are kept across map sessions (they are small and slow to compute cold).</summary>
        private static readonly Dictionary<string, CloudAggregator> aggregators = new Dictionary<string, CloudAggregator>();
        private string deepKey;

        public readonly ConcurrentQueue<object> Results = new ConcurrentQueue<object>();
        public volatile GalaxyImageData Image;
        /// <summary>The volumetric galaxy's layers (deep-sky plan step 5), baked after the image.</summary>
        public volatile VolumeMessage Volume;
        public volatile string Failure;

        public MapWorker(ulong seed, GalaxyParameters parameters, GalaxyImageData image, VolumeMessage volume = null)
        {
            this.seed = seed;
            this.parameters = parameters;
            Image = image;
            Volume = volume;
            generator = new SectorGenerator(seed, parameters);
            deep = new DeepSkyGenerator(seed, parameters);
            regions = new RegionMap(seed, parameters);
            thread = new Thread(Run) { IsBackground = true, Name = "PG galaxy map", Priority = System.Threading.ThreadPriority.BelowNormal };
            thread.Start();
        }

        public SectorGenerator Generator => generator;
        public DeepSkyGenerator Deep => deep;
        public GalaxyParameters Parameters => parameters;

        public void Submit(MapRequest request)
        {
            lock (gate) pending = request;
            latest = request.Id;
            wake.Set();
        }

        public void Dispose()
        {
            stopping = true;
            wake.Set();
        }

        private readonly ConcurrentQueue<Action> jobs = new ConcurrentQueue<Action>();

        /// <summary>Builds a generated star's system (generator, KSP mapping, map geometry) between map requests.</summary>
        /// <remarks><c>surfaceVersion</c>: the terrain rules the system would load with (<see cref="Persistence.SurfacePins"/>).</remarks>
        public void RequestSystem(Vbid star, int surfaceVersion = Core.Surface.SurfaceGenerator.Version)
        {
            jobs.Enqueue(() =>
            {
                var m = new SystemMessage { StarId = star };
                try
                {
                    // Generated stars and the galactic centre through the shared resolver, each with its pool limits (DS9, DS11).
                    if (!GalaxyObjects.TrySystem(generator, new SystemGenerator(parameters), new RegionMap(generator.Seed, parameters), star, out StarSystemData sys) || sys == null)
                        sys = new SystemGenerator(parameters).Generate(generator.GenerateStar(star.Sector, star.StarIndex));
                    MaterializeSpec spec = new KspMapper(ScaleProfile.Stock, GalaxyObjects.PoolFor(star, PoolLimits.Default), surfaceVersion: surfaceVersion).Map(sys);
                    m.Spec = spec;
                    m.Geometry = GeometryFor(spec, star);
                    KspBodySpec primary = spec.Bodies.Count > 0 ? spec.Bodies[0] : null;
                    m.StarTemperatureK = primary?.Star != null ? primary.Star.TemperatureK : 5800;
                }
                catch (Exception e)
                {
                    m.Failure = e.Message;
                    Log.Error("Galaxy map: system of " + star + " failed: " + e);
                }
                Results.Enqueue(m);
            });
            wake.Set();
        }

        /// <summary>
        /// A generated system's map geometry with KSP's periods. KSP's Orbit.period is 2π√(a³/μ) with the parent's μ alone,
        /// while the mapper's period counts the body's mass too; over days a fast moon drifts tens of degrees (step 6
        /// system check). With KSP's period the preview matches what the game shows once the system is materialized.
        /// </summary>
        internal static MapSystemGeometry GeometryFor(MaterializeSpec spec, Vbid star)
        {
            IReadOnlyList<KspBodySpec> bodies = spec.Bodies;
            var inputs = new List<MapSystemInput>();
            var index = new Dictionary<Vbid, int>();
            var mu = new Dictionary<Vbid, double>();
            KspBodySpec primary = bodies.Count > 0 ? bodies[0] : null;
            if (primary != null) mu[primary.Id] = primary.GravParameter;
            for (int k = 1; k < bodies.Count; k++)
            {
                KspBodySpec b = bodies[k];
                mu[b.Id] = b.GravParameter;
                if (b.Orbit == null || b.Parent == null) continue;
                int parent;
                if (primary != null && b.Parent.Equals(primary.Id)) parent = -1;
                else if (!index.TryGetValue(b.Parent, out parent)) continue;
                MapSystemInput input = MapSystemInput.FromSpec(b, parent);
                if (mu.TryGetValue(b.Parent, out double gm) && gm > 0 && b.Orbit.SemiMajorAxisM > 0)
                    input.PeriodS = 2 * Math.PI * Math.Sqrt(Math.Pow(b.Orbit.SemiMajorAxisM, 3) / gm);
                index[b.Id] = inputs.Count;
                inputs.Add(input);
            }
            return MapSystemGeometry.Build(inputs, star, primary?.DisplayName ?? star.ToString(), primary?.RadiusM ?? 0, SkyFrame.ForSystem(star));
        }

        /// <summary>The width of a globe's colour map on the map (the pool's are 1024–2048; the map shows globes small).</summary>
        public const int BodyTextureWidth = 512;

        /// <summary>
        /// Builds a generated body's colour map with the same Core builders the pool uses (P3): the surface's terrain and
        /// colours for a rocky body, the bands for a giant (at least <see cref="Core.Surface.GiantLook.BaseWidth"/>). The
        /// everyday one is narrow and quick and runs on the map thread; a close-up (step 7b: <paramref name="width"/> above
        /// it) takes seconds, so it runs on the thread pool and the map keeps updating meanwhile.
        /// </summary>
        public void RequestBodyTexture(Vbid id, KspBodySpec spec, int width = BodyTextureWidth, bool closeUp = false)
        {
            Action build = () =>
            {
                var m = new BodyTextureMessage { Id = id, CloseUp = closeUp };
                var sw = Stopwatch.StartNew();
                try
                {
                    Core.Surface.SurfaceSpec surface = spec.Appearance?.Surface;
                    if (!spec.HasSolidSurface && spec.BodyKind != null)
                    {
                        double temperature = spec.Atmosphere?.TemperatureSeaLevelK ?? 150;
                        int w = Math.Max(width, Core.Surface.GiantLook.BaseWidth);
                        Core.Surface.GiantLookData g = Core.Surface.GiantLook.Build(id, spec.BodyKind.Value, temperature, w);
                        m.Data = Pool.ScaledLooks.BakeBands(g);
                        m.Width = g.Width;
                        m.Height = g.Height;
                    }
                    else if (surface != null)
                    {
                        Core.Surface.SurfaceTextureData tex = Core.Surface.SurfaceTextures.Build(new Core.Surface.TerrainField(surface), width, normals: false);
                        m.Data = tex.Color;
                        m.Width = tex.Width;
                        m.Height = tex.Height;
                        m.Dxt5 = true;
                    }
                    else m.Failure = "no look";
                }
                catch (Exception e)
                {
                    m.Failure = e.Message;
                    Log.Error("Galaxy map: texture of " + id + " failed: " + e);
                }
                m.Ms = sw.Elapsed.TotalMilliseconds;
                Results.Enqueue(m);
            };
            if (closeUp)
            {
                System.Threading.Tasks.Task.Run(build);
                return;
            }
            jobs.Enqueue(build);
            wake.Set();
        }

        /// <summary>Builds the constellation figures from home's sky (as the sky does), once.</summary>
        public void RequestConstellations()
        {
            jobs.Enqueue(() =>
            {
                var m = new ConstellationMessage();
                try
                {
                    var sw = Stopwatch.StartNew();
                    GalaxyPosition home = HomeSystem.Position(parameters);
                    int h = (int)Math.Ceiling(Rendering.SkySettings.ResolveRadiusLy / parameters.SectorSizeLy);
                    var sectors = new List<SectorCoord>();
                    for (long x = -h; x <= h; x++)
                        for (long y = -h; y <= h; y++)
                            for (long z = -h; z <= h; z++)
                                sectors.Add(new SectorCoord(home.Sector.X + x, home.Sector.Y + y, home.Sector.Z + z));
                    var query = new VisibleStarQuery(generator, new VisibleStarQueryOptions { MaxCacheBytes = 0 });
                    VisibleStarList list = query.Run(new VisibleStarRequest(home, sectors, SpriteMapping.Default.LimitingMagnitude,
                        Rendering.SkySettings.MaxStars), CancellationToken.None);
                    ConstellationMap map = ConstellationMap.Build(list, seed);
                    m.Lines = MapConstellationLines.Build(map, generator, home.Sector);
                    Log.Info("Galaxy map: " + m.Lines.Labels.Count + " constellations, " + m.Lines.SegmentCount + " lines, in " + sw.ElapsedMilliseconds + " ms");
                }
                catch (Exception e)
                {
                    m.Failure = e.Message;
                    Log.Error("Galaxy map: constellations failed: " + e);
                }
                Results.Enqueue(m);
            });
            wake.Set();
        }

        private bool Stale(MapRequest r) => stopping || r.Id != latest;

        private void Run()
        {
            try
            {
                var sw = Stopwatch.StartNew();
                if (Image == null)
                {
                    Image = GalaxyImageBaker.Bake(seed, parameters, 1024);
                    Log.Info("Galaxy map: galaxy image baked in " + sw.ElapsedMilliseconds + " ms");
                }
            }
            catch (Exception e)
            {
                Failure = "image: " + e.Message;
                Log.Error("Galaxy map: galaxy image failed: " + e);
            }
            try
            {
                if (Volume == null && !stopping)
                {
                    var sw = Stopwatch.StartNew();
                    Volume = VolumeMessage.Bake(seed, parameters);
                    Log.Info("Galaxy map: volume layers baked in " + sw.ElapsedMilliseconds + " ms");
                }
            }
            catch (Exception e)
            {
                Failure = "volume: " + e.Message;
                Log.Error("Galaxy map: volume layers failed: " + e);
            }
            while (!stopping)
            {
                wake.WaitOne(500);
                while (!stopping && jobs.TryDequeue(out Action job)) job();
                MapRequest r;
                lock (gate) { r = pending; pending = null; }
                if (r == null || stopping) continue;
                try { Build(r); }
                catch (Exception e)
                {
                    Failure = e.Message;
                    Log.Error("Galaxy map: worker failed: " + e);
                }
            }
        }

        private void Build(MapRequest r)
        {
            var total = Stopwatch.StartNew();
            var t = new System.Text.StringBuilder();
            var frame = new FrameMessage
            {
                Request = r.Id, NeededSectors = new HashSet<long>(), NeededClouds = new HashSet<long>(), Resolved = new List<SectorPhotometry>(),
                ResolveFocus = r.Focus,
            };

            // Stars: the budgeted resolve set, nearest first, one mesh per sector.
            if (r.ViewWidthLy <= StarsMaxViewLy)
            {
                var sw = Stopwatch.StartNew();
                ResolveSet set = ResolveBudget.Select(generator, r.Focus, r.ViewWidthLy, StarBudget);
                frame.ResolveRadiusLy = set.RadiusLy;
                frame.ResolveFocus = set.Focus;
                frame.ExpectedStars = set.ExpectedStars;
                int built = 0;
                foreach (SectorCoord s in set.Sectors)
                {
                    if (Stale(r)) return;
                    long key = SectorKey(s);
                    frame.NeededSectors.Add(key);
                    SectorPhotometry p = Photometry(s);
                    frame.Resolved.Add(p);
                    if (p.Count == 0 || (r.HeldSectors != null && r.HeldSectors.Contains(key))) continue;
                    MapStarChunk c = MapStarChunk.Pack(new[] { p }, s, parameters);
                    Results.Enqueue(Message(r.Id, MapLayer.Stars, key, s, c.Positions, c.Uv0, c.Colors, c.Indices, null));
                    built++;
                }
                t.Append("stars " + set.Sectors.Count + " sectors (" + built + " new), r " + set.RadiusLy.ToString("F0") + " ly, " + sw.ElapsedMilliseconds + " ms; ");
            }

            // Stand-in stars: points per cloud cell, in blocks of 4³ cells at two scales, kept by the main thread so a zoom
            // only builds the blocks it lacks (P5 step 5, owner feedback: no pop-in, no gap where real stars end).
            foreach (CloudLevel level in Levels)
            {
                if (r.ViewWidthLy < level.MinViewLy || r.ViewWidthLy > level.MaxViewLy) continue;
                var sw = Stopwatch.StartNew();
                CloudAggregator agg = Aggregator(level.SectorsPerCell);
                CloudGrid grid = agg.Grid;
                double blockLy = BlockCells * grid.CellSizeLy;
                double radius = Math.Min(Math.Max(level.RadiusPerView * r.ViewWidthLy, level.MinRadiusLy), level.MaxRadiusLy);
                int built = 0, points = 0, needed = 0;
                foreach (CellCoord block in BlocksWithin(grid, r.Focus, radius))
                {
                    if (Stale(r)) return;
                    long key = BlockKey(level.SectorsPerCell, block);
                    frame.NeededClouds.Add(key);
                    needed++;
                    if (r.HeldClouds != null && r.HeldClouds.Contains(key)) continue;
                    var cells = new List<CloudCellInfo>(BlockCells * BlockCells * BlockCells);
                    for (int i = 0; i < BlockCells; i++)
                        for (int j = 0; j < BlockCells; j++)
                            for (int k = 0; k < BlockCells; k++)
                            {
                                CloudCellInfo info = agg.Get(new CellCoord(block.X * BlockCells + i, block.Y * BlockCells + j, block.Z * BlockCells + k));
                                if (!info.IsEmpty) cells.Add(info);
                            }
                    SectorCoord origin = grid.FirstSector(new CellCoord(block.X * BlockCells, block.Y * BlockCells, block.Z * BlockCells));
                    MapCloudPoints cp = MapCloudPoints.Build(cells, grid, origin, seed, level.PointsPerCell);
                    MeshMessage m = Message(r.Id, MapLayer.CloudPoints, key, origin, cp.Positions, cp.Uv0, cp.Colors, cp.Indices, null);
                    m.Level = level.Index;
                    Results.Enqueue(m);
                    points += cp.PointCount;
                    built++;
                }
                t.Append(level.Name + " stand-ins " + needed + " blocks (" + built + " new, " + points + " points, " + grid.CellSizeLy + " ly cells, r " +
                         radius.ToString("F0") + " ly), " + sw.ElapsedMilliseconds + " ms; ");
            }

            // Deep-sky objects of the field near the focus (globular clusters are drawn separately, at every scale).
            if (r.ViewWidthLy <= DeepSkyMaxViewLy)
            {
                double radius = Math.Min(Math.Max(0.75 * r.ViewWidthLy, 128), 768);
                string key = r.Focus.Sector.X / 4 + "," + r.Focus.Sector.Y / 4 + "," + r.Focus.Sector.Z / 4 + ":" + Math.Round(Math.Log(radius, 1.5));
                if (key != deepKey)
                {
                    var sw = Stopwatch.StartNew();
                    List<MapSprite> sprites = DeepField(r, radius);
                    if (sprites == null) return;
                    MapSpriteMesh dm = MapSpriteMesh.Pack(sprites, r.Focus.Sector, parameters);
                    Results.Enqueue(Message(r.Id, MapLayer.DeepSky, 0, dm.Origin, dm.Positions, dm.Uv0, dm.Colors, Concat(dm.AdditiveIndices, dm.AbsorbingIndices),
                        new[] { dm.AdditiveIndices.Length, dm.AbsorbingIndices.Length }));
                    frame.Replaced.Add(MapLayer.DeepSky);
                    deepKey = key;
                    t.Append("deep sky " + sprites.Count + " within " + radius.ToString("F0") + " ly, " + sw.ElapsedMilliseconds + " ms; ");
                }
            }
            else if (deepKey != null)
            {
                frame.Replaced.Add(MapLayer.DeepSky);
                deepKey = null;
            }

            if (Stale(r)) return;
            frame.Ms = total.Elapsed.TotalMilliseconds;
            frame.Timings = t.ToString();
            Results.Enqueue(frame);
        }

        /// <summary>Interleaves Core's flat arrays into the map's vertex struct.</summary>
        internal static MeshMessage Message(int request, MapLayer layer, long key, SectorCoord origin, float[] pos, float[] uv, byte[] col, int[] indices, int[] submeshes)
        {
            int n = pos.Length / 3;
            var v = new MapVertex[n];
            for (int i = 0; i < n; i++)
            {
                v[i].Position = new Vector3(pos[3 * i], pos[3 * i + 1], pos[3 * i + 2]);
                v[i].Uv = new Vector4(uv[4 * i], uv[4 * i + 1], uv[4 * i + 2], uv[4 * i + 3]);
                v[i].Color = new Color32(col[4 * i], col[4 * i + 1], col[4 * i + 2], col[4 * i + 3]);
            }
            return new MeshMessage
            {
                Request = request, Layer = layer, Key = key, Origin = origin, Vertices = v, Indices = indices,
                SubmeshCounts = submeshes ?? new[] { indices.Length },
            };
        }

        private static int[] Concat(int[] a, int[] b)
        {
            var c = new int[a.Length + b.Length];
            Array.Copy(a, c, a.Length);
            Array.Copy(b, 0, c, a.Length, b.Length);
            return c;
        }

        private List<MapSprite> DeepField(MapRequest r, double radiusLy)
        {
            int h = (int)Math.Ceiling((radiusLy + DeepSkyGenerator.MaxRadiusLy) / parameters.SectorSizeLy);
            SectorCoord c = r.Focus.Sector;
            var slabs = new List<MapSprite>[2 * h + 1];
            System.Threading.Tasks.Parallel.For(0, slabs.Length, i =>
            {
                var found = new List<MapSprite>();
                long x = i - h;
                for (long y = -h; y <= h; y++)
                    for (long z = -h; z <= h; z++)
                    {
                        var s = new SectorCoord(c.X + x, c.Y + y, c.Z + z);
                        if (generator.ExpectedStarCountQ16(s) == 0) continue;
                        foreach (DeepSkyObject o in deep.GenerateField(s))
                        {
                            var (dx, dy, dz) = r.Focus.DeltaTo(o.Position, parameters);
                            if (Math.Sqrt(dx * dx + dy * dy + dz * dz) - o.RadiusLy > radiusLy) continue;
                            found.Add(MapSprites.FromDeepSky(o));
                        }
                    }
                slabs[i] = found;
            });
            if (Stale(r)) return null;
            var all = new List<MapSprite>();
            foreach (List<MapSprite> s in slabs) all.AddRange(s);
            return all;
        }

        private CloudAggregator Aggregator(int sectorsPerCell)
        {
            string key = seed + "/" + parameters.DensityPerMille + "/" + sectorsPerCell;
            lock (aggregators)
            {
                if (!aggregators.TryGetValue(key, out CloudAggregator a))
                    aggregators[key] = a = new CloudAggregator(generator, regions, new CloudGrid(parameters, sectorsPerCell));
                return a;
            }
        }

        /// <summary>Blocks of 4³ cells whose box comes within <paramref name="radiusLy"/> of the focus, nearest first.</summary>
        private List<CellCoord> BlocksWithin(CloudGrid grid, GalaxyPosition focus, double radiusLy)
        {
            double blockLy = BlockCells * grid.CellSizeLy;
            CellCoord fc = grid.CellOf(focus);
            long bx = FloorDiv(fc.X, BlockCells), by = FloorDiv(fc.Y, BlockCells), bz = FloorDiv(fc.Z, BlockCells);
            int h = (int)Math.Ceiling(radiusLy / blockLy) + 1;
            var found = new List<(double d, CellCoord b)>();
            for (long x = bx - h; x <= bx + h; x++)
                for (long y = by - h; y <= by + h; y++)
                    for (long z = bz - h; z <= bz + h; z++)
                    {
                        var block = new CellCoord(x, y, z);
                        SectorCoord first = grid.FirstSector(new CellCoord(x * BlockCells, y * BlockCells, z * BlockCells));
                        var (dx, dy, dz) = focus.DeltaTo(new GalaxyPosition(first, 0, 0, 0), parameters);
                        double nx = Nearest(dx, blockLy), ny = Nearest(dy, blockLy), nz = Nearest(dz, blockLy);
                        double d = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                        if (d > radiusLy) continue;
                        // The block's height range: skip it when it lies wholly far above or below the plane.
                        double z0 = first.Z * (double)parameters.SectorSizeLy, z1 = z0 + blockLy;
                        if (z0 > MaxBlockHeightLy || z1 < -MaxBlockHeightLy) continue;
                        found.Add((d, block));
                    }
            found.Sort((a, b) => a.d != b.d ? a.d.CompareTo(b.d) : CompareCells(a.b, b.b));
            var list = new List<CellCoord>(found.Count);
            foreach (var f in found) list.Add(f.b);
            return list;
        }

        /// <summary>Distance along one axis from the focus to a box that starts <paramref name="toCorner"/> away and is <paramref name="size"/> long.</summary>
        private static double Nearest(double toCorner, double size) => toCorner > 0 ? toCorner : toCorner + size < 0 ? -(toCorner + size) : 0;

        private static int CompareCells(CellCoord a, CellCoord b)
        {
            int c = a.X.CompareTo(b.X);
            if (c != 0) return c;
            c = a.Y.CompareTo(b.Y);
            return c != 0 ? c : a.Z.CompareTo(b.Z);
        }

        private static long FloorDiv(long a, long n) => a >= 0 ? a / n : -((-a + n - 1) / n);

        internal static long BlockKey(int sectorsPerCell, CellCoord block)
        {
            ulong h = 14695981039346656037UL;
            foreach (long v in new[] { sectorsPerCell, block.X, block.Y, block.Z })
                for (int i = 0; i < 8; i++) { h ^= (byte)(v >> (8 * i)); h *= 1099511628211UL; }
            return (long)h;
        }

        private SectorPhotometry Photometry(SectorCoord s)
        {
            if (photometry.TryGetValue(s, out LinkedListNode<SectorPhotometry> node))
            {
                lru.Remove(node);
                lru.AddFirst(node);
                return node.Value;
            }
            SectorPhotometry p = SectorPhotometry.Build(generator, s);
            photometry[s] = lru.AddFirst(p);
            cachedBytes += p.SizeBytes;
            while (cachedBytes > PhotometryCacheBytes && lru.Count > 1)
            {
                SectorPhotometry old = lru.Last.Value;
                lru.RemoveLast();
                photometry.Remove(old.Sector);
                cachedBytes -= old.SizeBytes;
            }
            return p;
        }

        /// <summary>FNV-1a over a sector's coordinates.</summary>
        internal static long SectorKey(SectorCoord s)
        {
            ulong h = 14695981039346656037UL;
            foreach (long v in new[] { s.X, s.Y, s.Z })
                for (int i = 0; i < 8; i++) { h ^= (byte)(v >> (8 * i)); h *= 1099511628211UL; }
            return (long)h;
        }
    }

    /// <summary>
    /// The volumetric galaxy ready for upload (deep-sky plan step 5): both layers as half-float mip chains, the 3D noise, and
    /// the profile's constants. The float layers are dropped once packed.
    /// </summary>
    internal sealed class VolumeMessage
    {
        public const int LayerSize = 1024, NoiseSize = 32;

        public int Size;
        public double HalfWidthLy, DiscHeightLy, YoungHeightLy, DustHeightLy, BulgeRadiusLy, BulgeHeightLy, BulgeShare, SlabHalfHeightLy;
        public ushort[][] DiscMips, YoungMips;
        public byte[] Noise;

        internal static VolumeMessage Bake(ulong seed, GalaxyParameters parameters)
        {
            GalaxyVolumeData v = GalaxyVolumeBaker.Bake(seed, parameters, LayerSize);
            return new VolumeMessage
            {
                Size = v.Size, HalfWidthLy = v.HalfWidthLy, DiscHeightLy = v.DiscHeightLy, YoungHeightLy = v.YoungHeightLy,
                DustHeightLy = v.DustHeightLy, BulgeRadiusLy = v.BulgeRadiusLy, BulgeHeightLy = v.BulgeHeightLy, BulgeShare = v.BulgeShare,
                SlabHalfHeightLy = v.SlabHalfHeightLy,
                DiscMips = GalaxyVolumeData.HalfMips(v.Disc, v.Size), YoungMips = GalaxyVolumeData.HalfMips(v.Young, v.Size),
                Noise = GalaxyVolumeNoise.Bake(seed, NoiseSize),
            };
        }
    }
}
