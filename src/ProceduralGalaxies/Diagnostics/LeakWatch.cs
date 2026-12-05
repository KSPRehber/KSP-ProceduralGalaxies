using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;

namespace ProceduralGalaxies.Diagnostics
{
    /// <summary>
    /// Dev-build leak census (the Mono heap growth noted in docs/looks-plan.md, "Open: Mono heap size"): a weak reference
    /// to each object a system swap produces, tagged by kind and by the swap that made it, so the agent bridge can count
    /// which are still alive after a full collection. Objects from earlier swaps that stay alive are the leak. The
    /// tracking calls compile away unless <c>PG_AGENT_BRIDGE</c> is defined, so in other builds the census is empty. Any
    /// thread.
    /// </summary>
    internal static class LeakWatch
    {
        private struct Entry
        {
            public WeakReference Ref;
            public string Tag;
            public int Swap;
        }

        private static readonly object Gate = new object();
        private static readonly List<Entry> Entries = new List<Entry>();
        private static int swap;

        /// <summary>Remembers <paramref name="o"/> under <paramref name="tag"/>, stamped with the current swap number.</summary>
        [Conditional("PG_AGENT_BRIDGE")]
        public static void Track(object o, string tag)
        {
            if (o == null) return;
            lock (Gate)
            {
                Entries.Add(new Entry { Ref = new WeakReference(o), Tag = tag, Swap = swap });
                if (Entries.Count % 8192 == 0) Entries.RemoveAll(e => !e.Ref.IsAlive);
            }
        }

        /// <summary>Starts a new swap number (called as a system is applied).</summary>
        [Conditional("PG_AGENT_BRIDGE")]
        public static void NextSwap()
        {
            lock (Gate) swap++;
        }

        /// <summary>
        /// Collects fully, then per tag: objects alive, of which made before the current swap, and their size (arrays
        /// exactly; other objects by the arrays they hold, one level deep). Main thread (it blocks for the collection).
        /// </summary>
        public static Dictionary<string, object> Census()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            var byTag = new SortedDictionary<string, long[]>(StringComparer.Ordinal); // alive, older, bytes, olderBytes
            int current, tracked;
            lock (Gate)
            {
                Entries.RemoveAll(e => !e.Ref.IsAlive);
                current = swap;
                tracked = Entries.Count;
                foreach (Entry e in Entries)
                {
                    object o = e.Ref.Target;
                    if (o == null) continue;
                    if (!byTag.TryGetValue(e.Tag, out long[] row)) byTag[e.Tag] = row = new long[4];
                    long bytes = SizeOf(o);
                    row[0]++;
                    row[2] += bytes;
                    if (e.Swap < current)
                    {
                        row[1]++;
                        row[3] += bytes;
                    }
                }
            }
            var tags = new Dictionary<string, object>();
            foreach (var kv in byTag)
                tags[kv.Key] = new Dictionary<string, object>
                {
                    { "alive", kv.Value[0] }, { "fromEarlierSwaps", kv.Value[1] },
                    { "mb", Math.Round(kv.Value[2] / 1048576.0, 2) }, { "mbFromEarlierSwaps", Math.Round(kv.Value[3] / 1048576.0, 2) },
                };
            return new Dictionary<string, object>
            {
                { "ok", true }, { "swap", current }, { "tracked", tracked }, { "tags", tags },
                { "monoUsedMb", Math.Round(UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong() / 1048576.0, 1) },
            };
        }

        private static ICollection<string> pendingTags;
        private static int pendingDepth;
        private static Dictionary<string, object> lastHolders;

        /// <summary>Queues a <see cref="Holders"/> scan for the next frame (it can take longer than a bridge request may).</summary>
        public static Dictionary<string, object> RequestHolders(ICollection<string> tags, int maxDepth)
        {
            pendingTags = tags;
            pendingDepth = maxDepth;
            lastHolders = null;
            return new Dictionary<string, object> { { "ok", true }, { "queued", true } };
        }

        /// <summary>The last queued scan's result, or "pending".</summary>
        public static Dictionary<string, object> HoldersResult() =>
            lastHolders ?? new Dictionary<string, object> { { "ok", true }, { "pending", pendingTags != null } };

        /// <summary>Runs a queued scan (from the dev driver's Update). Main thread.</summary>
        public static void RunPending()
        {
            if (pendingTags == null) return;
            ICollection<string> tags = pendingTags;
            pendingTags = null;
            try { lastHolders = Holders(tags, pendingDepth); }
            catch (Exception e) { lastHolders = new Dictionary<string, object> { { "ok", false }, { "reason", e.ToString() } }; }
        }

        /// <summary>
        /// Who still holds the objects tagged <paramref name="tags"/> that earlier swaps made: walks every static field of
        /// the loaded game and mod assemblies (collections, arrays and object fields, up to <paramref name="maxDepth"/>
        /// steps) and reports the paths that end at one of them, with counts. Slow; dev only. Main thread.
        /// </summary>
        public static Dictionary<string, object> Holders(ICollection<string> tags, int maxDepth)
        {
            var stale = new HashSet<object>(RefEq.Instance);
            lock (Gate)
                foreach (Entry e in Entries)
                    if (e.Swap < swap && tags.Contains(e.Tag) && e.Ref.Target is object o) stale.Add(o);
            var found = new Dictionary<string, int>(StringComparer.Ordinal);
            var visited = new Dictionary<object, int>(RefEq.Instance); // the shallowest depth each object was walked at
            int fields = 0, steps = 0;
            var sw = Stopwatch.StartNew();
            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                string an = asm.GetName().Name;
                if (an.StartsWith("System", StringComparison.Ordinal) || an.StartsWith("Mono.", StringComparison.Ordinal) ||
                    an == "mscorlib" || an.StartsWith("Unity.", StringComparison.Ordinal) || an.Contains("Harmony") ||
                    an.StartsWith("MonoMod", StringComparison.Ordinal)) continue;
                Type[] types;
                try { types = asm.GetTypes(); }
                catch (ReflectionTypeLoadException ex) { types = ex.Types; }
                foreach (Type t in types)
                {
                    if (t == null || t.ContainsGenericParameters) continue;
                    FieldInfo[] fs;
                    try { fs = t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly); }
                    catch (Exception) { continue; }
                    foreach (FieldInfo f in fs)
                    {
                        if (f.IsLiteral || !Walkable(f.FieldType)) continue;
                        object v;
                        try { v = f.GetValue(null); }
                        catch (Exception) { continue; }
                        fields++;
                        Walk(v, an + ":" + t.FullName + "." + f.Name, 0, maxDepth, stale, visited, found, ref steps);
                    }
                }
            }
            // Objects of the scene are held by Unity, not by any static field: walk every live MonoBehaviour and
            // ScriptableObject too.
            int behaviours = 0;
            var roots = new List<UnityEngine.Object>(UnityEngine.Resources.FindObjectsOfTypeAll(typeof(UnityEngine.MonoBehaviour)));
            roots.AddRange(UnityEngine.Resources.FindObjectsOfTypeAll(typeof(UnityEngine.ScriptableObject)));
            foreach (UnityEngine.Object uo in roots)
            {
                if (uo == null) continue;
                behaviours++;
                Walk(uo, "scene:" + uo.GetType().FullName, 0, maxDepth, stale, visited, found, ref steps);
            }
            var paths = new List<KeyValuePair<string, int>>(found);
            paths.Sort((a, b) => b.Value.CompareTo(a.Value));
            var top = new List<object>();
            for (int i = 0; i < paths.Count && i < 60; i++) top.Add(paths[i].Value + "  " + paths[i].Key);
            return new Dictionary<string, object>
            {
                { "ok", true }, { "stale", stale.Count }, { "staticFields", fields }, { "behaviours", behaviours }, { "steps", steps },
                { "ms", sw.ElapsedMilliseconds }, { "paths", top },
            };
        }

        private static void Walk(object o, string path, int depth, int maxDepth, HashSet<object> stale, Dictionary<object, int> visited,
                                 Dictionary<string, int> found, ref int steps)
        {
            if (o == null) return;
            if (stale.Contains(o))
            {
                string key = path + " -> " + o.GetType().Name;
                found.TryGetValue(key, out int n);
                found[key] = n + 1;
                return;
            }
            Type t = o.GetType();
            if (depth >= maxDepth || t.IsPrimitive || t.IsEnum || o is string || o is Type || o is MemberInfo || o is Assembly) return;
            // Walked before from as shallow a depth: nothing new below it. Reached closer to a root now: walk it again.
            if (visited.TryGetValue(o, out int seen) && seen <= depth) return;
            visited[o] = depth;
            if (++steps > 20000000) return;
            int d = depth + 1;
            switch (o)
            {
                case System.Collections.IDictionary dict:
                    try
                    {
                        foreach (System.Collections.DictionaryEntry kv in dict)
                        {
                            Walk(kv.Key, path + "{key}", d, maxDepth, stale, visited, found, ref steps);
                            Walk(kv.Value, path + "{value}", d, maxDepth, stale, visited, found, ref steps);
                        }
                    }
                    catch (Exception) { }
                    return;
                case Array arr:
                    if (arr.GetType().GetElementType() is Type et && (et.IsPrimitive || et.IsEnum)) return;
                    foreach (object item in arr) Walk(item, path + "[]", d, maxDepth, stale, visited, found, ref steps);
                    return;
                case System.Collections.ICollection coll:
                    try { foreach (object item in coll) Walk(item, path + "[]", d, maxDepth, stale, visited, found, ref steps); }
                    catch (Exception) { }
                    return;
            }
            for (Type bt = t; bt != null && bt != typeof(object) && bt != typeof(UnityEngine.Object); bt = bt.BaseType)
            {
                if (bt.Namespace != null && bt.Namespace.StartsWith("UnityEngine", StringComparison.Ordinal)) continue;
                foreach (FieldInfo f in bt.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (!Walkable(f.FieldType)) continue;
                    object v;
                    try { v = f.GetValue(o); }
                    catch (Exception) { continue; }
                    Walk(v, path + "." + f.Name, d, maxDepth, stale, visited, found, ref steps);
                }
            }
        }

        /// <summary>Fields worth reading: references and structs, never pointers (reading one through reflection crashes Mono).</summary>
        private static bool Walkable(Type t) =>
            !(t.IsPrimitive || t.IsEnum || t == typeof(string) || t.IsPointer || t.IsByRef || t == typeof(IntPtr) ||
              t == typeof(UIntPtr) || t.ContainsGenericParameters || t.Name == "TypedReference" || t.Name == "RuntimeArgumentHandle");

        private sealed class RefEq : IEqualityComparer<object>
        {
            public static readonly RefEq Instance = new RefEq();
            public new bool Equals(object a, object b) => ReferenceEquals(a, b);
            public int GetHashCode(object o) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o);
        }

        private static long SizeOf(object o)
        {
            if (o is Array a) return ArrayBytes(a);
            long sum = 0;
            for (Type t = o.GetType(); t != null && t != typeof(object); t = t.BaseType)
                foreach (FieldInfo f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    if (f.FieldType.IsArray && f.GetValue(o) is Array fa) sum += ArrayBytes(fa);
            return sum;
        }

        private static long ArrayBytes(Array a)
        {
            Type e = a.GetType().GetElementType();
            if (e != null && e.IsPrimitive) return Buffer.ByteLength(a);
            if (e != null && e.IsValueType)
            {
                try { return (long)a.Length * System.Runtime.InteropServices.Marshal.SizeOf(e); }
                catch (ArgumentException) { return (long)a.Length * 16; }
            }
            return (long)a.Length * IntPtr.Size;
        }
    }

#if PG_AGENT_BRIDGE
    /// <summary>Runs a queued <see cref="LeakWatch.RequestHolders"/> scan outside any bridge request (dev builds only).</summary>
    [KSPAddon(KSPAddon.Startup.EveryScene, false)]
    internal sealed class LeakScanDriver : UnityEngine.MonoBehaviour
    {
        private void Update() => LeakWatch.RunPending();
    }
#endif
}
