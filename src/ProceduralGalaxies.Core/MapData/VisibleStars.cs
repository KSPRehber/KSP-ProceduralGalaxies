using System;
using System.Collections.Generic;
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
    }

    /// <summary>
    /// Builds the visible-star list for a camera: generates resolved sectors (cached per sector as positions,
    /// absolute magnitudes and colours), then keeps the brightest N by apparent magnitude. Sectors are visited
    /// nearest first and skipped when their brightest star at their nearest point cannot qualify, so a move
    /// costs roughly one log per star in nearby sectors. Thread-safe: run it on a worker thread with
    /// <see cref="RunAsync"/>, re-running when the origin moves noticeably or <see cref="LodFrame.Changed"/>.
    /// </summary>
    public sealed class VisibleStarQuery
    {
        private readonly SectorGenerator _generator;
        private readonly StarEstimateMode _mode;
        private readonly int _maxCached;
        private readonly object _lock = new object();
        private readonly Dictionary<SectorCoord, LinkedListNode<SectorPhotometry>> _cache = new Dictionary<SectorCoord, LinkedListNode<SectorPhotometry>>();
        private readonly LinkedList<SectorPhotometry> _lru = new LinkedList<SectorPhotometry>();

        public VisibleStarQuery(SectorGenerator generator, StarEstimateMode mode = StarEstimateMode.Evolved, int maxCachedSectors = 512)
        {
            _generator = generator ?? throw new ArgumentNullException(nameof(generator));
            if (maxCachedSectors < 1) throw new ArgumentOutOfRangeException(nameof(maxCachedSectors));
            _mode = mode;
            _maxCached = maxCachedSectors;
        }

        public int CachedSectors
        {
            get { lock (_lock) return _cache.Count; }
        }

        public void ClearCache()
        {
            lock (_lock)
            {
                _cache.Clear();
                _lru.Clear();
            }
        }

        /// <summary>Runs <see cref="Run"/> on a thread-pool thread.</summary>
        public Task<VisibleStarList> RunAsync(VisibleStarRequest request, CancellationToken cancellation = default) =>
            Task.Factory.StartNew(() => Run(request, cancellation), cancellation, TaskCreationOptions.DenyChildAttach, TaskScheduler.Default);

        /// <summary>Synchronous query; call it from a worker thread. Throws <see cref="OperationCanceledException"/> when cancelled.</summary>
        public VisibleStarList Run(VisibleStarRequest request, CancellationToken cancellation = default)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            GalaxyParameters p = _generator.Parameters;
            double size = p.SectorSizeLy;
            GalaxyPosition o = request.Origin;
            int n = request.MaxCount;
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
            var used = new List<SectorPhotometry>();
            long tested = 0;
            int skipped = 0;
            if (n > 0)
            {
                foreach (var (dmin, s) in order)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (_generator.ExpectedStarCountQ16(s) <= 0) continue;
                    SectorPhotometry sp = GetSector(s);
                    if (sp.Count == 0) continue;
                    double best = Photometry.ApparentMagnitude(sp.MinAbsMag, dmin);
                    if (best > request.LimitingMagnitude || (heap.Full && best >= heap.WorstMagnitude))
                    {
                        skipped++;
                        continue;
                    }

                    int slot = used.Count;
                    used.Add(sp);
                    var (bx, by, bz) = o.DeltaTo(new GalaxyPosition(s, 0, 0, 0), p);
                    // Stars are sorted brightest first: stop once even the nearest point of the sector cannot make the cut.
                    double modulusMin = Photometry.DistanceModulus(dmin);
                    for (int i = 0; i < sp.Count; i++)
                    {
                        double bound = sp.AbsMag[i] + modulusMin;
                        if (bound > request.LimitingMagnitude || (heap.Full && bound >= heap.WorstMagnitude)) break;
                        double dx = bx + sp.X[i] * 0.001, dy = by + sp.Y[i] * 0.001, dz = bz + sp.Z[i] * 0.001;
                        double d2 = dx * dx + dy * dy + dz * dz;
                        if (d2 < minD2) continue;
                        tested++;
                        double m = Photometry.ApparentMagnitudeFromDistanceSquared(sp.AbsMag[i], d2);
                        if (m > request.LimitingMagnitude) continue;
                        heap.Offer(m, slot, i);
                    }
                }
            }

            var entries = heap.SortedAscending();
            var stars = new VisibleStar[entries.Length];
            for (int k = 0; k < entries.Length; k++)
            {
                var (m, slot, i) = entries[k];
                SectorPhotometry sp = used[slot];
                var (bx, by, bz) = o.DeltaTo(new GalaxyPosition(sp.Sector, 0, 0, 0), p);
                var v = new Double3(bx + sp.X[i] * 0.001, by + sp.Y[i] * 0.001, bz + sp.Z[i] * 0.001);
                double d = v.Length;
                stars[k] = new VisibleStar(v / d, (float)m, sp.ColorOf(i), new Vbid(_generator.Seed, sp.Sector, sp.Index[i]), d);
            }
            return new VisibleStarList(o, stars, tested, skipped);
        }

        private SectorPhotometry GetSector(SectorCoord s)
        {
            lock (_lock)
            {
                if (_cache.TryGetValue(s, out var node))
                {
                    _lru.Remove(node);
                    _lru.AddFirst(node);
                    return node.Value;
                }
            }
            SectorPhotometry built = SectorPhotometry.Build(_generator, s, _mode);
            lock (_lock)
            {
                if (_cache.TryGetValue(s, out var node)) return node.Value; // another thread won
                _cache[s] = _lru.AddFirst(built);
                while (_cache.Count > _maxCached)
                {
                    var last = _lru.Last!;
                    _lru.RemoveLast();
                    _cache.Remove(last.Value.Sector);
                }
            }
            return built;
        }

        private static double Outside(double v, double size) => v < 0 ? -v : v > size ? v - size : 0;

        /// <summary>Max-heap on magnitude holding the brightest <c>capacity</c> candidates.</summary>
        private sealed class BrightestHeap
        {
            private readonly int _capacity;
            private readonly List<(double m, int slot, int i)> _h;

            public BrightestHeap(int capacity)
            {
                _capacity = capacity;
                _h = new List<(double, int, int)>(Math.Min(capacity, 1 << 16));
            }

            public bool Full => _h.Count >= _capacity;
            public double WorstMagnitude => _h.Count > 0 ? _h[0].m : double.PositiveInfinity;

            public void Offer(double m, int slot, int i)
            {
                if (_capacity == 0) return;
                if (_h.Count < _capacity)
                {
                    _h.Add((m, slot, i));
                    SiftUp(_h.Count - 1);
                }
                else if (m < _h[0].m)
                {
                    _h[0] = (m, slot, i);
                    SiftDown(0);
                }
            }

            public (double m, int slot, int i)[] SortedAscending()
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

    /// <summary>
    /// Compact per-sector photometry: emitting stars only, sorted brightest (lowest absolute V magnitude) first,
    /// positions in milli-ly, packed 8-bit colours.
    /// </summary>
    internal sealed class SectorPhotometry
    {
        private SectorPhotometry(SectorCoord sector, int[] index, int[] x, int[] y, int[] z, float[] absMag, uint[] rgb)
        {
            Sector = sector;
            Index = index;
            X = x;
            Y = y;
            Z = z;
            AbsMag = absMag;
            Rgb = rgb;
            Count = index.Length;
            MinAbsMag = Count > 0 ? absMag[0] : double.PositiveInfinity;
        }

        public SectorCoord Sector { get; }
        public int Count { get; }
        public int[] Index { get; }
        public int[] X { get; }
        public int[] Y { get; }
        public int[] Z { get; }
        public float[] AbsMag { get; }
        public uint[] Rgb { get; }

        /// <summary>Brightest absolute magnitude in the sector (the float value, so it never exceeds a star's).</summary>
        public double MinAbsMag { get; }

        public SrgbColor ColorOf(int i)
        {
            uint c = Rgb[i];
            return new SrgbColor(((c >> 16) & 0xFF) / 255f, ((c >> 8) & 0xFF) / 255f, (c & 0xFF) / 255f);
        }

        public static SectorPhotometry Build(SectorGenerator generator, SectorCoord sector, StarEstimateMode mode)
        {
            int count = generator.StarCount(sector);
            GalaxyParameters p = generator.Parameters;
            var stars = new StarRecord[count];
            var mags = new float[count];
            var colours = new uint[count];
            var perm = new int[count];
            int k = 0;
            for (int i = 0; i < count; i++)
            {
                StarRecord star = generator.GenerateStar(sector, i);
                StarEstimate e = mode == StarEstimateMode.Evolved ? StarEstimate.Evolved(star, p) : StarEstimate.MainSequence(star);
                if (double.IsPositiveInfinity(e.AbsoluteMagnitudeV)) continue; // black holes: no sprite
                SrgbColor c = e.Color;
                stars[k] = star;
                mags[k] = (float)e.AbsoluteMagnitudeV;
                colours[k] = (uint)(Byte(c.R) << 16 | Byte(c.G) << 8 | Byte(c.B));
                perm[k] = k;
                k++;
            }
            var keys = new float[k];
            Array.Copy(mags, keys, k);
            Array.Resize(ref perm, k);
            Array.Sort(keys, perm);

            var index = new int[k];
            var x = new int[k];
            var y = new int[k];
            var z = new int[k];
            var rgb = new uint[k];
            for (int j = 0; j < k; j++)
            {
                StarRecord star = stars[perm[j]];
                index[j] = star.Id.StarIndex;
                x[j] = star.LocalMilliLyX;
                y[j] = star.LocalMilliLyY;
                z[j] = star.LocalMilliLyZ;
                rgb[j] = colours[perm[j]];
            }
            return new SectorPhotometry(sector, index, x, y, z, keys, rgb);
        }

        private static int Byte(float c) => (int)Math.Round(Math.Max(0, Math.Min(1, c)) * 255);
    }
}
