#if PG_AGENT_BRIDGE
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.Profiling;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// Dev routes for the memory growth per trip (P4-1):
    /// <list type="bullet">
    /// <item>GET /mem {gc: true}: Mono's used and reserved heap (after a full collection when asked), the collection count,
    /// Unity's totals, and per Unity object type the count and the estimated native size (textures from their size and
    /// format, meshes from their vertex and index counts), with the texture names that repeat most. Cheap: safe between trips.</item>
    /// <item>POST /heap-census {bigMb, handles, system, topTypes, topRoots, topBig, heap, hblk, holders, allAddresses}: queues a
    /// census of the managed objects reachable from statics, Unity objects and GC handles, and with heap: true a scan of the
    /// collector's blocks for what it keeps that the walk did not reach (<see cref="Diagnostics.HeapCensus"/>); GET
    /// /heap-census returns it. Slow and leaves hundreds of MB in Mono's heap size: run it in a session kept for scans.</item>
    /// </list>
    /// </summary>
    internal static class MemProbe
    {
        public static object Dispatch(string method, string path, IDictionary<string, object> body)
        {
            switch (method + " " + path)
            {
                case "GET /mem": return Mem(body);
                case "POST /mem": return Mem(body);
                case "POST /heap-census": return Diagnostics.HeapCensus.Request(CensusQuery(body));
                case "GET /heap-census": return Diagnostics.HeapCensus.Result();
                default: return null;
            }
        }

        private static readonly Type[] Kinds =
        {
            typeof(Texture2D), typeof(Cubemap), typeof(RenderTexture), typeof(Texture3D), typeof(Texture2DArray), typeof(Mesh), typeof(Material),
            typeof(Shader), typeof(Sprite), typeof(GameObject), typeof(Transform), typeof(MonoBehaviour), typeof(ScriptableObject),
            typeof(AudioClip), typeof(AnimationClip), typeof(Font), typeof(PQ), typeof(PQS), typeof(PQSMod), typeof(Vessel), typeof(Part),
            typeof(PartModule), typeof(CelestialBody), typeof(OrbitDriver), typeof(MapObject),
        };

        private static object Mem(IDictionary<string, object> body)
        {
            if (Str(body, "gc") == "true")
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            }
            const double Mb = 1048576.0;
            var kinds = new Dictionary<string, object>();
            var texNames = new Dictionary<string, int>(StringComparer.Ordinal);
            var matNames = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (Type k in Kinds)
            {
                UnityEngine.Object[] all = Resources.FindObjectsOfTypeAll(k);
                long est = 0, profiled = 0;
                int readable = 0;
                foreach (UnityEngine.Object o in all)
                {
                    switch (o)
                    {
                        case Texture2D t:
                            est += TextureBytes(t.width, t.height, 1, t.format, t.mipmapCount);
                            if (t.isReadable) readable++;
                            string n = string.IsNullOrEmpty(t.name) ? "(no name)" : t.name;
                            texNames.TryGetValue(n, out int c);
                            texNames[n] = c + 1;
                            break;
                        case Cubemap cm:
                            est += 6 * TextureBytes(cm.width, cm.height, 1, cm.format, cm.mipmapCount);
                            break;
                        case RenderTexture rt:
                            est += (long)rt.width * rt.height * Math.Max(1, rt.volumeDepth) * 4;
                            break;
                        case Material mat:
                            string mn = string.IsNullOrEmpty(mat.name) ? "(no name)" : mat.name;
                            matNames.TryGetValue(mn, out int mc);
                            matNames[mn] = mc + 1;
                            break;
                        case Mesh m:
                            est += (long)m.vertexCount * 48 + (m.isReadable ? (long)m.vertexCount * 48 : 0);
                            if (m.isReadable) readable++;
                            break;
                    }
                    if (k == typeof(Texture2D) || k == typeof(Mesh) || k == typeof(Cubemap) || k == typeof(RenderTexture) || k == typeof(Material))
                        profiled += Profiler.GetRuntimeMemorySizeLong(o);
                }
                var row = new Dictionary<string, object> { { "n", all.Length } };
                if (est > 0) row["estMb"] = Math.Round(est / Mb, 1);
                if (profiled > 0) row["profilerMb"] = Math.Round(profiled / Mb, 1);
                if (readable > 0) row["readable"] = readable;
                kinds[k.Name] = row;
            }
            List<object> top = Repeated(texNames, 25), topMaterials = Repeated(matNames, 40);
            return new Dictionary<string, object>
            {
                { "ok", true }, { "scene", HighLogic.LoadedScene.ToString() },
                { "monoUsedMb", Math.Round(Profiler.GetMonoUsedSizeLong() / Mb, 1) }, { "monoHeapMb", Math.Round(Profiler.GetMonoHeapSizeLong() / Mb, 1) },
                { "gcCount", GC.CollectionCount(0) },
                { "unityAllocatedMb", Math.Round(Profiler.GetTotalAllocatedMemoryLong() / Mb, 1) },
                { "unityReservedMb", Math.Round(Profiler.GetTotalReservedMemoryLong() / Mb, 1) },
                { "gfxDriverMb", Math.Round(Profiler.GetAllocatedMemoryForGraphicsDriver() / Mb, 1) },
                { "kinds", kinds }, { "repeatedTextures", top }, { "repeatedMaterials", topMaterials },
            };
        }

        private static List<object> Repeated(Dictionary<string, int> names, int max)
        {
            var repeated = new List<KeyValuePair<string, int>>();
            foreach (var kv in names)
                if (kv.Value >= 3) repeated.Add(kv);
            repeated.Sort((a, b) => b.Value.CompareTo(a.Value));
            var top = new List<object>();
            for (int i = 0; i < repeated.Count && i < max; i++) top.Add(repeated[i].Value + " " + repeated[i].Key);
            return top;
        }

        private static long TextureBytes(int w, int h, int d, TextureFormat f, int mips)
        {
            double bpp;
            switch (f)
            {
                case TextureFormat.DXT1: case TextureFormat.BC4: case TextureFormat.ETC_RGB4: bpp = 0.5; break;
                case TextureFormat.DXT5: case TextureFormat.BC5: case TextureFormat.BC7: case TextureFormat.BC6H: bpp = 1; break;
                case TextureFormat.Alpha8: case TextureFormat.R8: bpp = 1; break;
                case TextureFormat.RGB24: bpp = 3; break;
                case TextureFormat.RG16: case TextureFormat.R16: case TextureFormat.RGB565: case TextureFormat.ARGB4444: case TextureFormat.RGBA4444: case TextureFormat.RHalf: bpp = 2; break;
                case TextureFormat.RGBAHalf: case TextureFormat.RGFloat: bpp = 8; break;
                case TextureFormat.RGBAFloat: bpp = 16; break;
                default: bpp = 4; break;
            }
            double b = (double)w * h * d * bpp;
            if (mips > 1) b *= 4.0 / 3.0;
            return (long)b;
        }

        private static Diagnostics.HeapCensus.Query CensusQuery(IDictionary<string, object> body)
        {
            var q = new Diagnostics.HeapCensus.Query();
            if (Str(body, "bigMb") is string s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double mb)) q.BigBytes = (long)(mb * 1048576);
            if (Str(body, "handles") != null) q.Handles = Str(body, "handles") == "true";
            if (Str(body, "system") != null) q.System = Str(body, "system") == "true";
            if (Int(body, "topTypes") is int tt) q.TopTypes = tt;
            if (Int(body, "topRoots") is int tr) q.TopRoots = tr;
            if (Int(body, "topBig") is int tb) q.TopBig = tb;
            q.Heap = Str(body, "heap") == "true";
            q.Holders = Str(body, "holders") == "true";
            q.AllAddresses = Str(body, "allAddresses") == "true";
            if (Int(body, "hblk") is int hb) q.Hblk = hb;
            return q;
        }

        private static string Str(IDictionary<string, object> body, string key) =>
            body != null && body.TryGetValue(key, out object v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

        private static int? Int(IDictionary<string, object> body, string key) =>
            Str(body, key) is string s && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : (int?)null;
    }
}
#endif
