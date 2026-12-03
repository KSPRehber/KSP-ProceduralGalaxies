using System.Collections.Generic;
using ProceduralGalaxies.Core.Surface;
using UnityEngine;

namespace ProceduralGalaxies.Pool
{
    /// <summary>
    /// Stock scatter assets borrowed for pool scatter (docs/p5-plan.md step 8, research 20 §4.2): a boulder mesh and its
    /// material from a stock body's <c>PQSLandControl</c>, read once. Meshes and materials stay stock; slots get tinted
    /// copies of the material. Main thread only.
    /// </summary>
    internal static class ScatterAssets
    {
        internal sealed class Asset
        {
            public string Source;
            public Material Material;
            public Vector3[] Vertices, Normals;
            public Vector4[] Tangents;
            public Vector2[] Uv;
            public int[] Triangles;
            public float MinScale, MaxScale, VerticalOffset;
            /// <summary>Triangle indices for up to <see cref="ScatterRules.MaxPerQuad"/> copies, laid out copy after copy.</summary>
            public int[] Batched;
        }

        private static readonly Dictionary<ScatterAsset, Asset> Cache = new Dictionary<ScatterAsset, Asset>();

        /// <summary>The asset for <paramref name="kind"/>, or null when no stock body offers one (logged once).</summary>
        internal static Asset Get(ScatterAsset kind)
        {
            if (Cache.TryGetValue(kind, out Asset a)) return a;
            a = Find(kind);
            Cache[kind] = a;
            Log.Info("Scatter: " + kind + " asset " + (a != null ? "from " + a.Source + " (" + a.Vertices.Length + " vertices, scale " +
                     a.MinScale.ToString("F2") + "–" + a.MaxScale.ToString("F2") + ", " + (a.Material.shader != null ? a.Material.shader.name : "?") + ")" : "not found"));
            return a;
        }

        private static Asset Find(ScatterAsset kind)
        {
            string body = kind == ScatterAsset.IceRock ? "Minmus" : kind == ScatterAsset.DarkRock ? "Ike" : "Mun";
            string prefer = kind == ScatterAsset.IceRock ? "Ice" : null;
            Asset a = FromBody(body, prefer);
            if (a != null) return a;
            foreach (string other in new[] { "Mun", "Duna", "Ike", "Minmus" })
                if ((a = FromBody(other, null)) != null) return a;
            return null;
        }

        private static Asset FromBody(string bodyName, string prefer)
        {
            CelestialBody b = FlightGlobals.Bodies?.Find(x => x != null && x.bodyName == bodyName);
            if (b == null || b.pqsController == null || PoolRegistry.Find(b) != null) return null;
            foreach (PQSLandControl lc in b.pqsController.GetComponentsInChildren<PQSLandControl>(true))
            {
                if (lc.scatters == null) continue;
                PQSLandControl.LandClassScatter pick = null;
                foreach (PQSLandControl.LandClassScatter s in lc.scatters)
                {
                    if (s == null || s.baseMesh == null || s.material == null || !s.baseMesh.isReadable) continue;
                    if (pick == null || (prefer != null && s.scatterName != null && s.scatterName.Contains(prefer) && !pick.scatterName.Contains(prefer))) pick = s;
                }
                if (pick == null) continue;
                Mesh m = pick.baseMesh;
                var a = new Asset
                {
                    Source = bodyName + "/" + pick.scatterName,
                    Material = pick.material,
                    Vertices = m.vertices,
                    Normals = m.normals,
                    Tangents = m.tangents,
                    Uv = m.uv,
                    Triangles = m.triangles,
                    MinScale = pick.minScale,
                    MaxScale = pick.maxScale,
                    VerticalOffset = pick.verticalOffset,
                };
                if (a.Normals == null || a.Normals.Length != a.Vertices.Length) a.Normals = null;
                if (a.Tangents == null || a.Tangents.Length != a.Vertices.Length) a.Tangents = null;
                if (a.Uv == null || a.Uv.Length != a.Vertices.Length) a.Uv = new Vector2[a.Vertices.Length];
                int t = a.Triangles.Length, v = a.Vertices.Length;
                a.Batched = new int[t * ScatterRules.MaxPerQuad];
                for (int k = 0; k < ScatterRules.MaxPerQuad; k++)
                    for (int i = 0; i < t; i++) a.Batched[k * t + i] = a.Triangles[i] + k * v;
                return a;
            }
            return null;
        }
    }
}
