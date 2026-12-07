using System;
using UnityEngine;

namespace ProceduralGalaxies.Pool
{
    /// <summary>Shared by the instanced ground scatter (<see cref="PGPebbleMod"/>, <see cref="PGRockMod"/>).</summary>
    internal static class InstancedDraw
    {
        /// <summary>Most instances in one <c>Graphics.DrawMeshInstanced</c> call.</summary>
        internal const int PageSize = 1023;

        /// <summary>Whether two transforms are exactly the same.</summary>
        internal static bool Same(ref Matrix4x4 a, ref Matrix4x4 b) =>
            a.m03 == b.m03 && a.m13 == b.m13 && a.m23 == b.m23 && SameTurn(ref a, ref b) &&
            a.m30 == b.m30 && a.m31 == b.m31 && a.m32 == b.m32 && a.m33 == b.m33;

        /// <summary>Whether two transforms turn and scale exactly alike (their translations may differ).</summary>
        internal static bool SameTurn(ref Matrix4x4 a, ref Matrix4x4 b) =>
            a.m00 == b.m00 && a.m01 == b.m01 && a.m02 == b.m02 && a.m10 == b.m10 && a.m11 == b.m11 && a.m12 == b.m12 &&
            a.m20 == b.m20 && a.m21 == b.m21 && a.m22 == b.m22;

        /// <summary>
        /// The most <paramref name="m"/>'s rotation-and-scale part stretches a length: its longest column when the columns
        /// are square to each other (a turn and a scale per axis, as a transform's matrix is), else the root of the sum of
        /// its squared entries, which is never less.
        /// </summary>
        internal static float Gain(ref Matrix4x4 m)
        {
            var x = new Vector3(m.m00, m.m10, m.m20);
            var y = new Vector3(m.m01, m.m11, m.m21);
            var z = new Vector3(m.m02, m.m12, m.m22);
            float lx = x.magnitude, ly = y.magnitude, lz = z.magnitude;
            const float Square = 1e-4f;
            if (Math.Abs(Vector3.Dot(x, y)) <= Square * lx * ly && Math.Abs(Vector3.Dot(y, z)) <= Square * ly * lz &&
                Math.Abs(Vector3.Dot(x, z)) <= Square * lx * lz)
                return Math.Max(lx, Math.Max(ly, lz)) * (1 + Square);
            return (float)Math.Sqrt(lx * lx + ly * ly + lz * lz);
        }

        /// <summary>
        /// Sets the first <paramref name="count"/> values of <paramref name="values"/> as a per-instance array of
        /// <paramref name="block"/>, in an array just long enough (the next power of two). The block copies the array in,
        /// and every <c>DrawMeshInstanced</c> copies the block: a page's full 1023 entries would be 16 KB copied per draw
        /// however few instances it holds. The shader reads only the first <paramref name="count"/>.
        /// </summary>
        internal static void SetVectorArray(MaterialPropertyBlock block, int id, Vector4[] values, int count)
        {
            Vector4[] s = Scratch(count);
            Array.Copy(values, s, count);
            block.SetVectorArray(id, s);
        }

        private static readonly Vector4[][] scratch = new Vector4[11][]; // lengths 1, 2, 4 … 1024

        private static Vector4[] Scratch(int count)
        {
            int k = 0;
            while ((1 << k) < count && k < scratch.Length - 1) k++;
            return scratch[k] ?? (scratch[k] = new Vector4[1 << k]);
        }
    }
}
