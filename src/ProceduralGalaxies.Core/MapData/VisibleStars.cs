using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;

namespace ProceduralGalaxies.Core.MapData
{
    /// <summary>One star as seen from the camera origin.</summary>
    public readonly struct VisibleStar
    {
        public VisibleStar(Double3 direction, float apparentMagnitude, SrgbColor color, Vbid id, double distanceLy)
        {
            Direction = direction;
            ApparentMagnitude = apparentMagnitude;
            Color = color;
            Id = id;
            DistanceLy = distanceLy;
        }

        /// <summary>Unit vector from the origin, in galactic axes (+X, +Y in the disc plane, +Z galactic north).</summary>
        public Double3 Direction { get; }

        /// <summary>Apparent V magnitude from the origin.</summary>
        public float ApparentMagnitude { get; }

        public SrgbColor Color { get; }
        public Vbid Id { get; }
        public double DistanceLy { get; }
    }

    /// <summary>Which luminosity estimate the query uses per star.</summary>
    public enum StarEstimateMode
    {
        /// <summary><see cref="StarEstimate.Evolved"/>: matches the generated system's primary (giants, remnants). Default.</summary>
        Evolved,
        /// <summary><see cref="StarEstimate.MainSequence(StarRecord)"/>: mass only, a little cheaper.</summary>
        MainSequence,
    }

    /// <summary>Input of <see cref="VisibleStarQuery"/>. Immutable (the sector list is copied).</summary>
    public sealed class VisibleStarRequest
    {
        public VisibleStarRequest(GalaxyPosition origin, IEnumerable<SectorCoord> sectors, double limitingMagnitude, int maxCount,
            double minDistanceLy = 1e-3)
        {
            if (sectors == null) throw new ArgumentNullException(nameof(sectors));
            if (double.IsNaN(limitingMagnitude)) throw new ArgumentOutOfRangeException(nameof(limitingMagnitude));
            if (maxCount < 0) throw new ArgumentOutOfRangeException(nameof(maxCount));
            if (!(minDistanceLy >= 0)) throw new ArgumentOutOfRangeException(nameof(minDistanceLy));
            Origin = origin;
            var unique = new HashSet<SectorCoord>(sectors);
            var copy = new SectorCoord[unique.Count];
            unique.CopyTo(copy);
            Sectors = copy;
            LimitingMagnitude = limitingMagnitude;
            MaxCount = maxCount;
            MinDistanceLy = minDistanceLy;
        }

        /// <summary>Camera position (map focus, or the current system for the sky).</summary>
        public GalaxyPosition Origin { get; }

        /// <summary>The resolved sectors, e.g. <see cref="LodFrame.ResolvedSectors"/>.</summary>
        public IReadOnlyList<SectorCoord> Sectors { get; }

        public double LimitingMagnitude { get; }
        public int MaxCount { get; }

        /// <summary>Stars closer than this are skipped (the current system, drawn as real bodies).</summary>
        public double MinDistanceLy { get; }
    }

    /// <summary>Output of <see cref="VisibleStarQuery"/>.</summary>
    public sealed class VisibleStarList
    {
        internal VisibleStarList(GalaxyPosition origin, VisibleStar[] stars, long starsTested, int sectorsSkipped)
        {
            Origin = origin;
            Stars = stars;
            StarsTested = starsTested;
            SectorsSkipped = sectorsSkipped;
        }

        public GalaxyPosition Origin { get; }

        /// <summary>The brightest stars at or above the limiting magnitude, brightest first, at most MaxCount.</summary>
        public IReadOnlyList<VisibleStar> Stars { get; }

        /// <summary>Stars whose magnitude was computed (diagnostics).</summary>
        public long StarsTested { get; }

        /// <summary>Sectors skipped because even their brightest star could not make the list (diagnostics).</summary>
        public int SectorsSkipped { get; }

        /// <summary>
        /// This list with <paramref name="extra"/> added in brightness order (brightest first), for a star sector generation
        /// does not produce, such as Kerbol in a generated system's sky. The list may then hold one more than its request's
        /// maximum. A star already listed (same VBID) is not added twice.
        /// </summary>
        public VisibleStarList With(VisibleStar extra)
        {
            foreach (VisibleStar s in Stars)
                if (s.Id != null && s.Id.Equals(extra.Id)) return this;
            var stars = new VisibleStar[Stars.Count + 1];
            int at = 0;
            while (at < Stars.Count && Stars[at].ApparentMagnitude <= extra.ApparentMagnitude) at++;
            for (int i = 0; i < at; i++) stars[i] = Stars[i];
            stars[at] = extra;
            for (int i = at; i < Stars.Count; i++) stars[i + 1] = Stars[i];
            return new VisibleStarList(Origin, stars, StarsTested, SectorsSkipped);
        }
    }

    /// <summary>Settings of a <see cref="VisibleStarQuery"/>, read once by its constructor.</summary>
    public sealed class VisibleStarQueryOptions
    {
        /// <summary>64 MiB: a 256 ly sky at home (729 sectors, about 23 MB) with room to spare. A 512 ly sky is about 150 MB.</summary>
        public const long DefaultMaxCacheBytes = 64L << 20;

        public StarEstimateMode Mode { get; set; } = StarEstimateMode.Evolved;

        /// <summary>
        /// Photometry kept between runs, in bytes (<see cref="SectorPhotometry.SizeBytes"/>); least recently used sectors go
        /// first. 0 keeps nothing, for a sky that is built once. A run never depends on the cache: it holds the sectors it is
        /// scanning, so any budget gives the same result.
        /// </summary>
        public long MaxCacheBytes { get; set; } = DefaultMaxCacheBytes;

        /// <summary>Optional cap on cached sectors, on top of <see cref="MaxCacheBytes"/>. At least 1.</summary>
        public int MaxCachedSectors { get; set; } = int.MaxValue;

        /// <summary>
        /// Threads that build sectors at once, the calling thread included: 0 means <see cref="DefaultDegreeOfParallelism"/>,
        /// 1 builds on the calling thread only. Extra threads come from the thread pool.
        /// </summary>
        public int MaxDegreeOfParallelism { get; set; }

        /// <summary>Two threads less than the machine has (at least 1), so the game's main and render threads keep a core each.</summary>
        public static int DefaultDegreeOfParallelism => Math.Max(1, Environment.ProcessorCount - 2);
    }

    /// <summary>
    /// Builds the visible-star list for a camera: generates resolved sectors (<see cref="SectorPhotometry"/>: positions,
    /// absolute magnitudes and colours, cached in a byte-bounded LRU), then keeps the brightest N by apparent magnitude.
    /// Missing sectors are built in parallel on pool threads with reused buffers, a batch at a time; each batch is then
    /// scanned in order on the calling thread, so the result does not depend on the thread count or the cache. Sectors are
    /// visited nearest first and skipped when their brightest star at their nearest point cannot qualify, so a move costs
    /// roughly one log per star in nearby sectors. Thread-safe: run it on a worker thread with <see cref="RunAsync"/>,
    /// re-running when the origin moves noticeably or <see cref="LodFrame.Changed"/>.
    /// </summary>
    public sealed class VisibleStarQuery
    {
        private readonly SectorGenerator _generator;
        private readonly StarEstimateMode _mode;
        private readonly long _maxBytes;
        private readonly int _maxSectors;
        private readonly int _parallelism;
        private readonly object _lock = new object();
        private readonly Dictionary<SectorCoord, LinkedListNode<SectorPhotometry>> _cache = new Dictionary<SectorCoord, LinkedListNode<SectorPhotometry>>();
        private readonly LinkedList<SectorPhotometry> _lru = new LinkedList<SectorPhotometry>();
        private readonly Stack<SectorPhotometry.Scratch> _scratch = new Stack<SectorPhotometry.Scratch>();
        private long _cachedBytes;

        /// <summary>
        /// A query with the default byte budget (<see cref="VisibleStarQueryOptions.DefaultMaxCacheBytes"/>) and thread count.
        /// <paramref name="maxCachedSectors"/> optionally caps the cache by sector count as well.
        /// </summary>
        public VisibleStarQuery(SectorGenerator generator, StarEstimateMode mode = StarEstimateMode.Evolved, int maxCachedSectors = int.MaxValue)
            : this(generator, OptionsFor(mode, maxCachedSectors))
        {
        }

        public VisibleStarQuery(SectorGenerator generator, VisibleStarQueryOptions options)
        {
            _generator = generator ?? throw new ArgumentNullException(nameof(generator));
            if (options == null) throw new ArgumentNullException(nameof(options));
            if (options.MaxCacheBytes < 0) throw new ArgumentOutOfRangeException(nameof(options), "MaxCacheBytes must not be negative.");
            if (options.MaxCachedSectors < 1) throw new ArgumentOutOfRangeException(nameof(options), "MaxCachedSectors must be at least 1.");
            if (options.MaxDegreeOfParallelism < 0) throw new ArgumentOutOfRangeException(nameof(options), "MaxDegreeOfParallelism must not be negative.");
            _mode = options.Mode;
            _maxBytes = options.MaxCacheBytes;
            _maxSectors = options.MaxCachedSectors;
            _parallelism = options.MaxDegreeOfParallelism > 0 ? options.MaxDegreeOfParallelism : VisibleStarQueryOptions.DefaultDegreeOfParallelism;
        }

        private static VisibleStarQueryOptions OptionsFor(StarEstimateMode mode, int maxCachedSectors)
        {
            if (maxCachedSectors < 1) throw new ArgumentOutOfRangeException(nameof(maxCachedSectors));
            return new VisibleStarQueryOptions { Mode = mode, MaxCachedSectors = maxCachedSectors };
        }

        public SectorGenerator Generator => _generator;
        public StarEstimateMode Mode => _mode;
        public long MaxCacheBytes => _maxBytes;
        public int MaxDegreeOfParallelism => _parallelism;

        public int CachedSectors
        {
            get { lock (_lock) return _cache.Count; }
        }

        /// <summary>Bytes held by the cache (sum of <see cref="SectorPhotometry.SizeBytes"/>).</summary>
        public long CachedBytes
        {
            get { lock (_lock) return _cachedBytes; }
        }

        /// <summary>Drops the cached sectors and the build buffers.</summary>
        public void ClearCache()
        {
            lock (_lock)
            {
                _cache.Clear();
                _lru.Clear();
                _cachedBytes = 0;
                _scratch.Clear();
            }
        }

        /// <summary>One sector's photometry, from the cache or built on the calling thread. Thread-safe.</summary>
        public SectorPhotometry GetSector(SectorCoord sector)
        {
            lock (_lock)
                if (TryGetCached(sector, out SectorPhotometry? cached)) return cached!;
            SectorPhotometry.Scratch scratch = RentScratch();
            try
            {
                return Insert(SectorPhotometry.Build(_generator, sector, _mode, scratch));
            }
            finally
            {
                ReturnScratch(scratch);
            }
        }

        /// <summary>
        /// Photometry of several sectors, in the order given, building the missing ones in parallel (up to
        /// <see cref="MaxDegreeOfParallelism"/> threads, the calling thread included). Thread-safe; call it from a worker.
        /// Throws <see cref="OperationCanceledException"/> when cancelled.
        /// </summary>
        public SectorPhotometry[] GetSectors(IReadOnlyList<SectorCoord> sectors, CancellationToken cancellation = default)
        {
            if (sectors == null) throw new ArgumentNullException(nameof(sectors));
            var result = new SectorPhotometry[sectors.Count];
            Fill(sectors, 0, sectors.Count, result, cancellation);
            return result;
        }

        /// <summary>Runs <see cref="Run"/> on a thread-pool thread.</summary>
        public Task<VisibleStarList> RunAsync(VisibleStarRequest request, CancellationToken cancellation = default) =>
            Task.Factory.StartNew(() => Run(request, cancellation), cancellation, TaskCreationOptions.DenyChildAttach, TaskScheduler.Default);

        /// <summary>Synchronous query; call it from a worker thread. Throws <see cref="OperationCanceledException"/> when cancelled.</summary>
        public VisibleStarList Run(VisibleStarRequest request, CancellationToken cancellation = default)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            cancellation.ThrowIfCancellationRequested();
            GalaxyParameters p = _generator.Parameters;
            double size = p.SectorSizeLy;
            GalaxyPosition o = request.Origin;
            int n = request.MaxCount;
            double limit = request.LimitingMagnitude;
            double minD2 = request.MinDistanceLy * request.MinDistanceLy;

            // Visit sectors nearest first, so the list fills with bright stars early and later sectors prune.
            var order = new List<(double dmin, SectorCoord s)>(request.Sectors.Count);
            foreach (SectorCoord s in request.Sectors)
            {
                var (cx, cy, cz) = o.DeltaTo(new GalaxyPosition(s, 0, 0, 0), p); // origin -> sector corner
                double ox = Outside(-cx, size), oy = Outside(-cy, size), oz = Outside(-cz, size);
                order.Add((Math.Sqrt(ox * ox + oy * oy + oz * oz), s));
            }
            order.Sort((a, b) => a.dmin.CompareTo(b.dmin));

            var heap = new BrightestHeap(n);
            var found = new List<Found>();
            long tested = 0;
            int skipped = 0;
            if (n > 0)
            {
                var sectors = new List<SectorCoord>(order.Count);
                var nearest = new List<double>(order.Count);
                foreach (var (dmin, s) in order)
                {
                    if (_generator.ExpectedStarCountQ16(s) <= 0) continue;
                    sectors.Add(s);
                    nearest.Add(dmin);
                }

                // Build a batch in parallel, then scan it in visiting order here: the same scan as on one thread, so the
                // same pruning, the same heap and the same ties. Only the batch is held, not every sector of the run.
                int batch = Math.Max(64, 16 * _parallelism);
                var built = new SectorPhotometry[Math.Min(batch, sectors.Count)];
                int slots = 0;
                for (int start = 0; start < sectors.Count; start += batch)
                {
                    int len = Math.Min(batch, sectors.Count - start);
                    Fill(sectors, start, len, built, cancellation);
                    for (int j = 0; j < len; j++)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        SectorPhotometry sp = built[j];
                        built[j] = null!;
                        if (sp.Count == 0) continue;
                        double dmin = nearest[start + j];
                        double best = Photometry.ApparentMagnitude(sp.MinAbsoluteMagnitude, dmin);
                        if (best > limit || (heap.Full && best >= heap.WorstMagnitude))
                        {
                            skipped++;
                            continue;
                        }

                        int slot = slots++;
                        var (bx, by, bz) = o.DeltaTo(new GalaxyPosition(sp.Sector, 0, 0, 0), p);
                        // Stars are sorted brightest first: stop once even the nearest point of the sector cannot make the cut.
                        double modulusMin = Photometry.DistanceModulus(dmin);
                        float[] absMag = sp.AbsMag;
                        int[] xs = sp.X, ys = sp.Y, zs = sp.Z;
                        for (int i = 0; i < absMag.Length; i++)
                        {
                            double bound = absMag[i] + modulusMin;
                            if (bound > limit || (heap.Full && bound >= heap.WorstMagnitude)) break;
                            double dx = bx + xs[i] * 0.001, dy = by + ys[i] * 0.001, dz = bz + zs[i] * 0.001;
                            double d2 = dx * dx + dy * dy + dz * dz;
                            if (d2 < minD2) continue;
                            tested++;
                            double m = Photometry.ApparentMagnitudeFromDistanceSquared(absMag[i], d2);
                            if (m > limit) continue;
                            if (heap.Offer(m, slot, i, found.Count))
                                found.Add(new Found(dx, dy, dz, sp.Sector, sp.Index[i], sp.Rgb[i]));
                        }
                    }
                }
            }

            var entries = heap.SortedAscending();
            var stars = new VisibleStar[entries.Length];
            for (int k = 0; k < entries.Length; k++)
            {
                var (m, _, _, f) = entries[k];
                Found star = found[f];
                var v = new Double3(star.X, star.Y, star.Z);
                double d = v.Length;
                stars[k] = new VisibleStar(v / d, (float)m, SectorPhotometry.Unpack(star.Rgb), new Vbid(_generator.Seed, star.Sector, star.Index), d);
            }
            return new VisibleStarList(o, stars, tested, skipped);
        }

        /// <summary>Fills <paramref name="into"/>[0, count) with sectors[start, start + count), building misses in parallel.</summary>
        private void Fill(IReadOnlyList<SectorCoord> sectors, int start, int count, SectorPhotometry[] into, CancellationToken cancellation)
        {
            var missing = new List<int>();
            lock (_lock)
            {
                for (int j = 0; j < count; j++)
                {
                    if (TryGetCached(sectors[start + j], out SectorPhotometry? cached)) into[j] = cached!;
                    else missing.Add(j);
                }
            }
            if (missing.Count == 0) return;
            cancellation.ThrowIfCancellationRequested();

            int threads = Math.Min(_parallelism, missing.Count);
            if (threads <= 1)
            {
                SectorPhotometry.Scratch scratch = RentScratch();
                try
                {
                    foreach (int j in missing)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        into[j] = Insert(SectorPhotometry.Build(_generator, sectors[start + j], _mode, scratch));
                    }
                }
                finally
                {
                    ReturnScratch(scratch);
                }
                return;
            }

            var options = new ParallelOptions { MaxDegreeOfParallelism = threads, CancellationToken = cancellation };
            try
            {
                Parallel.For(0, missing.Count, options, RentScratch, (m, _, scratch) =>
                {
                    int j = missing[m];
                    into[j] = Insert(SectorPhotometry.Build(_generator, sectors[start + j], _mode, scratch));
                    return scratch;
                }, ReturnScratch);
            }
            catch (AggregateException e) when (e.InnerExceptions.Count == 1)
            {
                ExceptionDispatchInfo.Capture(e.InnerExceptions[0]).Throw();
                throw;
            }
        }

        /// <summary>Caller holds <see cref="_lock"/>.</summary>
        private bool TryGetCached(SectorCoord s, out SectorPhotometry? photometry)
        {
            if (_cache.TryGetValue(s, out var node))
            {
                _lru.Remove(node);
                _lru.AddFirst(node);
                photometry = node.Value;
                return true;
            }
            photometry = null;
            return false;
        }

        private SectorPhotometry Insert(SectorPhotometry built)
        {
            lock (_lock)
            {
                if (TryGetCached(built.Sector, out SectorPhotometry? other)) return other!; // another thread won
                _cache[built.Sector] = _lru.AddFirst(built);
                _cachedBytes += built.SizeBytes;
                while (_lru.Count > 0 && (_cachedBytes > _maxBytes || _cache.Count > _maxSectors))
                {
                    SectorPhotometry last = _lru.Last!.Value;
                    _lru.RemoveLast();
                    _cache.Remove(last.Sector);
                    _cachedBytes -= last.SizeBytes;
                }
            }
            return built;
        }

        private SectorPhotometry.Scratch RentScratch()
        {
            lock (_lock)
                if (_scratch.Count > 0) return _scratch.Pop();
            return new SectorPhotometry.Scratch();
        }

        private void ReturnScratch(SectorPhotometry.Scratch scratch)
        {
            lock (_lock) _scratch.Push(scratch);
        }

        private static double Outside(double v, double size) => v < 0 ? -v : v > size ? v - size : 0;

        /// <summary>A star that entered the heap: what the result needs once its sector is gone.</summary>
        private readonly struct Found
        {
            public Found(double x, double y, double z, SectorCoord sector, int index, uint rgb)
            {
                X = x;
                Y = y;
                Z = z;
                Sector = sector;
                Index = index;
                Rgb = rgb;
            }

            public readonly double X, Y, Z;
            public readonly SectorCoord Sector;
            public readonly int Index;
            public readonly uint Rgb;
        }

        /// <summary>Max-heap on magnitude holding the brightest <c>capacity</c> candidates.</summary>
        private sealed class BrightestHeap
        {
            private readonly int _capacity;
            private readonly List<(double m, int slot, int i, int found)> _h;

            public BrightestHeap(int capacity)
            {
                _capacity = capacity;
                _h = new List<(double, int, int, int)>(Math.Min(capacity, 1 << 16));
            }

            public bool Full => _h.Count >= _capacity;
            public double WorstMagnitude => _h.Count > 0 ? _h[0].m : double.PositiveInfinity;

            /// <summary>True when the candidate entered the heap.</summary>
            public bool Offer(double m, int slot, int i, int found)
            {
                if (_capacity == 0) return false;
                if (_h.Count < _capacity)
                {
                    _h.Add((m, slot, i, found));
                    SiftUp(_h.Count - 1);
                    return true;
                }
                if (m < _h[0].m)
                {
                    _h[0] = (m, slot, i, found);
                    SiftDown(0);
                    return true;
                }
                return false;
            }

            /// <summary>Brightest first; ties by the sector's visiting order, then by place in the sector.</summary>
            public (double m, int slot, int i, int found)[] SortedAscending()
            {
                var a = _h.ToArray();
                Array.Sort(a, (x, y) =>
                {
                    int c = x.m.CompareTo(y.m);
                    if (c != 0) return c;
                    c = x.slot.CompareTo(y.slot);
                    return c != 0 ? c : x.i.CompareTo(y.i);
                });
                return a;
            }

            private void SiftUp(int k)
            {
                while (k > 0)
                {
                    int parent = (k - 1) >> 1;
                    if (_h[parent].m >= _h[k].m) break;
                    (_h[parent], _h[k]) = (_h[k], _h[parent]);
                    k = parent;
                }
            }

            private void SiftDown(int k)
            {
                int count = _h.Count;
                while (true)
                {
                    int l = 2 * k + 1, r = l + 1, big = k;
                    if (l < count && _h[l].m > _h[big].m) big = l;
                    if (r < count && _h[r].m > _h[big].m) big = r;
                    if (big == k) return;
                    (_h[big], _h[k]) = (_h[k], _h[big]);
                    k = big;
                }
            }
        }
    }
}
