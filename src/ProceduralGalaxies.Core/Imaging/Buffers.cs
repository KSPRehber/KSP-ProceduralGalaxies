using System.Collections.Generic;

namespace ProceduralGalaxies.Core.Imaging
{
    /// <summary>
    /// Large scratch arrays the texture builders reuse instead of allocating new ones for every body (double pool step 7). A
    /// 2048-wide body with a cloud deck allocated about 100 MB of scratch (colour, heights, normals, cloud noise in doubles,
    /// mip levels); a system's texture jobs allocated several hundred MB within seconds, faster than KSP's incremental
    /// collector works, which then stopped every thread for 50-200 ms. Only the scratch is kept here: what a builder returns
    /// is the caller's.
    /// <para>A rented array holds whatever its last user left in it: every caller writes each element before reading it.
    /// Arrays are kept by exact length, at most <see cref="KeepPerLength"/> of each (the far sky's six faces at once; two
    /// texture jobs at a time, each with up to two of a length alive at once); smaller ones than <see cref="MinLength"/> are
    /// plain allocations. Thread-safe.</para>
    /// <para>The plugin keeps them for good (P4-1). It used to call <see cref="Trim"/> once the texture jobs had been idle a
    /// while, but KSP's Mono collector is conservative: a dropped array of many MB is often kept anyway by some stray word
    /// that happens to point into it (a hash and an index side by side in a dictionary entry read as an address in the
    /// heap), and the next system's jobs allocate new ones. Measured in game, such dropped scratch and the far sky's
    /// buffers were most of Mono's growth per trip.</para>
    /// </summary>
    public static class Buffers
    {
        /// <summary>Arrays shorter than this are allocated and dropped as before.</summary>
        public const int MinLength = 1 << 16;

        /// <summary>Most arrays of one length and type kept for reuse.</summary>
        public const int KeepPerLength = 6;

        private static readonly object Gate = new object();
        private static readonly Dictionary<int, Stack<byte[]>> ByteArrays = new Dictionary<int, Stack<byte[]>>();
        private static readonly Dictionary<int, Stack<float[]>> FloatArrays = new Dictionary<int, Stack<float[]>>();
        private static readonly Dictionary<int, Stack<double[]>> DoubleArrays = new Dictionary<int, Stack<double[]>>();
        private static long held, reused, made;

        /// <summary>Off: every rent allocates and nothing is kept (as before the pool).</summary>
        public static bool Enabled { get; set; } = true;

        /// <summary>Bytes held for reuse now.</summary>
        public static long HeldBytes { get { lock (Gate) return held; } }

        /// <summary>Rents served from the pool, and allocated, since start (a readout).</summary>
        public static long Reused { get { lock (Gate) return reused; } }

        public static long Made { get { lock (Gate) return made; } }

        /// <summary>A byte array of exactly <paramref name="length"/>; its contents are undefined.</summary>
        public static byte[] Bytes(int length) => Rent(ByteArrays, length, 1);

        /// <summary>A float array of exactly <paramref name="length"/>; its contents are undefined.</summary>
        public static float[] Floats(int length) => Rent(FloatArrays, length, 4);

        /// <summary>A double array of exactly <paramref name="length"/>; its contents are undefined.</summary>
        public static double[] Doubles(int length) => Rent(DoubleArrays, length, 8);

        /// <summary>Gives <paramref name="array"/> back for reuse; the caller must not touch it again. Null is ignored.</summary>
        public static void Return(byte[]? array) => Give(ByteArrays, array, 1);

        public static void Return(float[]? array) => Give(FloatArrays, array, 4);

        public static void Return(double[]? array) => Give(DoubleArrays, array, 8);

        /// <summary>Drops every kept array (the collector takes them, unless a stray word keeps one: see the class notes).</summary>
        public static void Trim()
        {
            lock (Gate)
            {
                ByteArrays.Clear();
                FloatArrays.Clear();
                DoubleArrays.Clear();
                held = 0;
            }
        }

        private static T[] Rent<T>(Dictionary<int, Stack<T[]>> pool, int length, int size)
        {
            if (length >= MinLength && Enabled)
                lock (Gate)
                {
                    if (pool.TryGetValue(length, out Stack<T[]>? stack) && stack.Count > 0)
                    {
                        held -= (long)length * size;
                        reused++;
                        return stack.Pop();
                    }
                    made++;
                }
            return new T[length];
        }

        private static void Give<T>(Dictionary<int, Stack<T[]>> pool, T[]? array, int size)
        {
            if (array == null || array.Length < MinLength || !Enabled) return;
            lock (Gate)
            {
                if (!pool.TryGetValue(array.Length, out Stack<T[]>? stack)) pool[array.Length] = stack = new Stack<T[]>();
                if (stack.Count >= KeepPerLength) return;
                stack.Push(array);
                held += (long)array.Length * size;
            }
        }
    }
}
