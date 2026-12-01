using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;

namespace ProceduralGalaxies.GoldenCheck
{
    /// <summary>
    /// --bench-sky [-t threads] [half-width ly ...]: times <see cref="VisibleStarQuery"/> from home the way the sky builds
    /// it (P5 step 0, probe C): every sector in a cube of the given half-widths (default 256 and 512 ly) around Kerbol,
    /// stars to magnitude 6.5, seed 92678FBC1719A9CB at density 1000. Each half-width gets a fresh query with a cache big
    /// enough for it, so the first run is cold and the second warm. <c>-t 1</c> builds on one thread (the default is
    /// <see cref="VisibleStarQueryOptions.DefaultDegreeOfParallelism"/>). The list digest covers every star's VBID,
    /// magnitude, distance, direction and colour, and the photometry digest every cached sector of the first half-width:
    /// neither may change when only the speed changes.
    /// </summary>
    public static class SkyBench
    {
        private const ulong Seed = 0x92678FBC1719A9CBUL;
        private const double LimitingMagnitude = 6.5;
        private const int MaxCount = 100_000;

        public static int Run(string[] args)
        {
            var c = CultureInfo.InvariantCulture;
            var radii = new List<double>();
            int threads = 0;
            for (int i = 1; i < args.Length; i++)
            {
                if (args[i] == "-t" && i + 1 < args.Length) threads = int.Parse(args[++i], c);
                else radii.Add(double.Parse(args[i], c));
            }
            if (radii.Count == 0) radii.AddRange(new[] { 256.0, 512.0 });

            var parameters = new GalaxyParameters(densityPerMille: 1000);
            var gen = new SectorGenerator(Seed, parameters);
            GalaxyPosition origin = HomeSystem.Position(parameters);
            Console.WriteLine("runtime: " + Program.RuntimeName() + ", " + Environment.ProcessorCount + " logical processors, " +
                              (threads > 0 ? threads : VisibleStarQueryOptions.DefaultDegreeOfParallelism) + " build threads");
            Console.WriteLine("half-width  sectors  pass   ms       stars  tested    gc 0/1/2   alloc MB  cache MB  digest");
            ulong? photometry = null;
            foreach (double radius in radii)
            {
                int h = (int)Math.Ceiling(radius / parameters.SectorSizeLy);
                var sectors = new List<SectorCoord>();
                for (int x = -h; x <= h; x++)
                    for (int y = -h; y <= h; y++)
                        for (int z = -h; z <= h; z++)
                            sectors.Add(new SectorCoord(HomeSystem.Sector.X + x, HomeSystem.Sector.Y + y, HomeSystem.Sector.Z + z));
                var query = new VisibleStarQuery(gen, new VisibleStarQueryOptions { MaxCacheBytes = 1L << 30, MaxDegreeOfParallelism = threads });
                var request = new VisibleStarRequest(origin, sectors, LimitingMagnitude, MaxCount);
                for (int pass = 0; pass < 2; pass++)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
                    long alloc0 = AllocatedBytes();
                    var sw = Stopwatch.StartNew();
                    VisibleStarList list = query.Run(request);
                    double ms = sw.Elapsed.TotalMilliseconds;
                    long alloc = AllocatedBytes() - alloc0;
                    Console.WriteLine(string.Format(c, "{0,6} ly  {1,7}  {2}  {3,7:0}  {4,6}  {5,8}  {6,4}/{7}/{8}  {9,8}  {10,8:0.0}  {11:X16}",
                        radius, sectors.Count, pass == 0 ? "cold" : "warm", ms, list.Stars.Count, list.StarsTested,
                        GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1, GC.CollectionCount(2) - g2,
                        alloc0 < 0 ? "n/a" : (alloc / 1048576.0).ToString("0.0", c), query.CachedBytes / 1048576.0, Digest(list)));
                }
                photometry ??= Digest(query.GetSectors(sectors));
            }
            Console.WriteLine(string.Format(c, "photometry digest ({0} ly): {1:X16}", radii[0], photometry));
            return 0;
        }

        /// <summary>Every star of every sector, in order: index, position, magnitude bits and colour.</summary>
        private static ulong Digest(SectorPhotometry[] sectors)
        {
            ulong h = 0;
            foreach (SectorPhotometry sp in sectors)
            {
                h = AddressHash.Combine(h, (ulong)sp.Count);
                for (int i = 0; i < sp.Count; i++)
                {
                    h = AddressHash.Combine(h, (ulong)sp.StarIndex(i));
                    h = AddressHash.Combine(h, (ulong)sp.LocalMilliLyX(i));
                    h = AddressHash.Combine(h, (ulong)sp.LocalMilliLyY(i));
                    h = AddressHash.Combine(h, (ulong)sp.LocalMilliLyZ(i));
                    h = AddressHash.Combine(h, (ulong)BitConverter.ToInt32(BitConverter.GetBytes(sp.AbsoluteMagnitude(i)), 0));
                    h = AddressHash.Combine(h, (ulong)sp.PackedRgb(i));
                }
            }
            return h;
        }

        private static ulong Digest(VisibleStarList list)
        {
            ulong h = AddressHash.Combine(0UL, (ulong)list.Stars.Count);
            foreach (VisibleStar s in list.Stars)
            {
                h = AddressHash.Combine(h, (ulong)s.Id.StarIndex);
                h = AddressHash.Combine(h, s.Id.Sector.X);
                h = AddressHash.Combine(h, s.Id.Sector.Y);
                h = AddressHash.Combine(h, s.Id.Sector.Z);
                h = AddressHash.Combine(h, (ulong)BitConverter.ToInt32(BitConverter.GetBytes(s.ApparentMagnitude), 0));
                h = AddressHash.Combine(h, BitConverter.DoubleToInt64Bits(s.DistanceLy));
                h = AddressHash.Combine(h, BitConverter.DoubleToInt64Bits(s.Direction.X));
                h = AddressHash.Combine(h, BitConverter.DoubleToInt64Bits(s.Direction.Y));
                h = AddressHash.Combine(h, BitConverter.DoubleToInt64Bits(s.Direction.Z));
                h = AddressHash.Combine(h, (ulong)BitConverter.ToInt32(BitConverter.GetBytes(s.Color.R), 0));
                h = AddressHash.Combine(h, (ulong)BitConverter.ToInt32(BitConverter.GetBytes(s.Color.G), 0));
                h = AddressHash.Combine(h, (ulong)BitConverter.ToInt32(BitConverter.GetBytes(s.Color.B), 0));
            }
            return h;
        }

        /// <summary>Bytes allocated by this process so far, or -1 when the runtime cannot tell (.NET Framework, old Mono).</summary>
        private static long AllocatedBytes()
        {
            MethodInfo? m = typeof(GC).GetMethod("GetTotalAllocatedBytes", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(bool) }, null);
            if (m == null) return -1;
            try
            {
                return (long)m.Invoke(null, new object[] { true })!;
            }
            catch (TargetInvocationException)
            {
                return -1;
            }
        }
    }
}
