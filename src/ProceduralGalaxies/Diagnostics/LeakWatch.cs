using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;

namespace ProceduralGalaxies.Diagnostics
{
    /// <summary>
    /// Dev-build leak census (the Mono heap growth noted in docs/looks-plan.md, "Mono heap size"): a weak reference to each
    /// object of interest, tagged by kind and stamped with the swap and the scene that made it, so the agent bridge can
    /// count which are still alive after a full collection. Objects from earlier swaps or scenes that stay alive are the
    /// leak. The tracking calls compile away unless <c>PG_AGENT_BRIDGE</c> is defined, so in other builds the census is
    /// empty. Any thread.
    /// <para>Tags: <c>parking.*</c> (VesselParking), <c>trip.*</c> (TravelTransaction), <c>commnet.network</c>
    /// (InFlightReskin), and per scene (LeakScanDriver): <c>scene.game</c>, <c>scene.vessel</c> / <c>scene.proto</c> (every
    /// vessel created from a ProtoVessel or launched, and its proto), <c>scene.commNetwork</c>, <c>stock.partSet</c> (every
    /// PartSet that subscribes to GameEvents).</para>
    /// </summary>
    internal static class LeakWatch
    {
        private struct Entry
        {
            public WeakReference Ref;
            public string Tag;
            public int Swap;
            public int Scene;
        }

        private static readonly object Gate = new object();
        private static readonly List<Entry> Entries = new List<Entry>();
        private static int swap, scene;

        /// <summary>Remembers <paramref name="o"/> under <paramref name="tag"/>, stamped with the current swap and scene numbers.</summary>
        [Conditional("PG_AGENT_BRIDGE")]
        public static void Track(object o, string tag)
        {
            if (o == null) return;
            lock (Gate)
            {
                Entries.Add(new Entry { Ref = new WeakReference(o), Tag = tag, Swap = swap, Scene = scene });
                if (Entries.Count % 8192 == 0) Entries.RemoveAll(e => !e.Ref.IsAlive);
            }
        }

        /// <summary>
        /// As <see cref="Track"/>, unless <paramref name="o"/> is already tracked under <paramref name="tag"/> (one Game serves
        /// several flight scenes after reloads; one traveller makes several trips in a scene). A linear search: rare objects only.
        /// </summary>
        [Conditional("PG_AGENT_BRIDGE")]
        public static void TrackOnce(object o, string tag)
        {
            if (o == null) return;
            lock (Gate)
            {
                foreach (Entry e in Entries)
                    if (e.Tag == tag && ReferenceEquals(e.Ref.Target, o)) return;
                Entries.Add(new Entry { Ref = new WeakReference(o), Tag = tag, Swap = swap, Scene = scene });
            }
        }

        /// <summary>Starts a new swap number (called as a system is applied).</summary>
        [Conditional("PG_AGENT_BRIDGE")]
        public static void NextSwap()
        {
            lock (Gate) swap++;
        }

        /// <summary>Starts a new scene number (called once per scene load).</summary>
        [Conditional("PG_AGENT_BRIDGE")]
        public static void NextScene()
        {
            lock (Gate) scene++;
        }

        /// <summary>
        /// Collects fully, then per tag: objects alive, of which made before the current swap and before the current scene,
        /// and their size (arrays exactly; other objects by the arrays they hold, one level deep). Main thread (it blocks for
        /// the collection).
        /// </summary>
        public static Dictionary<string, object> Census()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            var byTag = new SortedDictionary<string, long[]>(StringComparer.Ordinal); // alive, olderSwap, bytes, olderSwapBytes, olderScene
            int currentSwap, currentScene, tracked;
            lock (Gate)
            {
                Entries.RemoveAll(e => !e.Ref.IsAlive);
                currentSwap = swap;
                currentScene = scene;
                tracked = Entries.Count;
                foreach (Entry e in Entries)
                {
                    object o = e.Ref.Target;
                    if (o == null) continue;
                    if (!byTag.TryGetValue(e.Tag, out long[] row)) byTag[e.Tag] = row = new long[5];
                    long bytes = SizeOf(o);
                    row[0]++;
                    row[2] += bytes;
                    if (e.Swap < currentSwap)
                    {
                        row[1]++;
                        row[3] += bytes;
                    }
                    if (e.Scene < currentScene) row[4]++;
                }
            }
            var tags = new Dictionary<string, object>();
            foreach (var kv in byTag)
                tags[kv.Key] = new Dictionary<string, object>
                {
                    { "alive", kv.Value[0] }, { "fromEarlierSwaps", kv.Value[1] }, { "fromEarlierScenes", kv.Value[4] },
                    { "mb", Math.Round(kv.Value[2] / 1048576.0, 2) }, { "mbFromEarlierSwaps", Math.Round(kv.Value[3] / 1048576.0, 2) },
                };
            return new Dictionary<string, object>
            {
                { "ok", true }, { "swap", currentSwap }, { "scene", currentScene }, { "tracked", tracked }, { "tags", tags },
                { "monoUsedMb", Math.Round(UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong() / 1048576.0, 1) },
            };
        }

        /// <summary>What a holder scan looks for and from where (POST /leak-holders).</summary>
        internal sealed class HolderQuery
        {
            /// <summary>The tags whose objects count as stale (subject to <see cref="Scope"/>).</summary>
            public ICollection<string> Tags = new HashSet<string>();
            /// <summary>"swaps": made before the current swap (the original census); "scenes": before the current scene; "all".</summary>
            public string Scope = "swaps";
            /// <summary>Steps from the static fields, the live MonoBehaviours / ScriptableObjects and the closed-generic statics.</summary>
            public int Depth = 6;
            /// <summary>Steps from the explicit roots: the current Game, FlightDriver.FlightStateCache, the trip and scenario objects, tagged roots.</summary>
            public int GameDepth = 12;
            /// <summary>Also walk the static fields of mscorlib, System.*, Mono.*, Unity.*, Harmony and MonoMod.</summary>
            public bool System;
            /// <summary>Tracked objects of these tags (in scope) walked as extra roots, e.g. old vessels: which stale objects they hold.</summary>
            public ICollection<string> RootTags;
            public int MaxSteps = 80000000;
        }

        private static HolderQuery pending;
        private static Dictionary<string, object> lastHolders;

        /// <summary>Queues a <see cref="Holders"/> scan for the next frame (it can take longer than a bridge request may).</summary>
        public static Dictionary<string, object> RequestHolders(HolderQuery q)
        {
            pending = q;
            lastHolders = null;
            return new Dictionary<string, object> { { "ok", true }, { "queued", true } };
        }

        /// <summary>The last queued scan's result, or "pending".</summary>
        public static Dictionary<string, object> HoldersResult() =>
            lastHolders ?? new Dictionary<string, object> { { "ok", true }, { "pending", pending != null } };

        /// <summary>Runs a queued scan (from the dev driver's Update). Main thread.</summary>
        public static void RunPending()
        {
            if (pending == null) return;
            HolderQuery q = pending;
            pending = null;
            try { lastHolders = Holders(q); }
            catch (Exception e) { lastHolders = new Dictionary<string, object> { { "ok", false }, { "reason", e.ToString() } }; }
        }

        private static bool InScope(Entry e, string scope, int currentSwap, int currentScene) =>
            scope == "all" || (scope == "scenes" ? e.Scene < currentScene : e.Swap < currentSwap);

        /// <summary>
        /// Who still holds the stale objects of <see cref="HolderQuery.Tags"/>: walks the static fields of the loaded game and
        /// mod assemblies, every live MonoBehaviour and ScriptableObject, the static fields of every closed generic type met on
        /// the way, then the explicit roots, and reports the paths that end at a stale object, with counts, plus the stale
        /// objects no path reached. Slow; dev only. Main thread.
        /// <para>Blind spots that remain: objects held only by Unity's native side (a running coroutine's iterator, delegates
        /// passed to native code), thread stacks, closed generic types never met on the way, and paths longer than the
        /// depths.</para>
        /// </summary>
        public static Dictionary<string, object> Holders(HolderQuery q)
        {
            var w = new Walker(q.MaxSteps);
            var roots = new List<KeyValuePair<string, object>>();
            lock (Gate)
                foreach (Entry e in Entries)
                {
                    if (!(e.Ref.Target is object o) || !InScope(e, q.Scope, swap, scene)) continue;
                    if (q.Tags.Contains(e.Tag)) w.AddStale(o, e.Tag);
                    else if (q.RootTags != null && q.RootTags.Contains(e.Tag)) roots.Add(new KeyValuePair<string, object>("tagged:" + e.Tag + "(" + Describe(o) + ")", o));
                }
            var sw = Stopwatch.StartNew();

            // 1. Static fields of the loaded assemblies.
            int fields = 0;
            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                string an = asm.GetName().Name;
                if (!q.System && (IsBclName(an) || an.StartsWith("Unity.", StringComparison.Ordinal) || an.Contains("Harmony") ||
                                  an.StartsWith("MonoMod", StringComparison.Ordinal))) continue;
                Type[] types;
                try { types = asm.GetTypes(); }
                catch (ReflectionTypeLoadException ex) { types = ex.Types; }
                foreach (Type t in types)
                    if (t != null && !t.ContainsGenericParameters) fields += w.WalkStatics(t, an + ":" + t.FullName, q.Depth);
            }

            // 2. Objects of the scene are held by Unity, not by any static field: every live MonoBehaviour and ScriptableObject.
            int behaviours = 0;
            var sceneObjects = new List<UnityEngine.Object>(UnityEngine.Resources.FindObjectsOfTypeAll(typeof(UnityEngine.MonoBehaviour)));
            sceneObjects.AddRange(UnityEngine.Resources.FindObjectsOfTypeAll(typeof(UnityEngine.ScriptableObject)));
            foreach (UnityEngine.Object uo in sceneObjects)
            {
                if (uo == null) continue;
                behaviours++;
                w.Walk(uo, "scene:" + uo.GetType().FullName, q.Depth);
            }

            // 3. Static fields of closed generic types: Assembly.GetTypes() lists only open definitions, so a static such as
            // CommNet.Network.Node<CommNetwork, CommNode, CommLink, CommPath>.linkEnumerator is reachable only from the closed
            // types met while walking (as an object's type or base type). Their statics may lead to more such types.
            int genericTypes = w.WalkGenericStatics(q.Depth);

            // 4. Explicit roots, deeper: the current Game (its roster and crew too), the flight start's cached Game, the trip and
            // scenario objects that outlive scenes, and the tagged roots asked for.
            var explicitRoots = new List<KeyValuePair<string, object>>
            {
                new KeyValuePair<string, object>("game:HighLogic.CurrentGame", HighLogic.CurrentGame),
                new KeyValuePair<string, object>("game:FlightDriver.FlightStateCache", FlightDriver.FlightStateCache),
                new KeyValuePair<string, object>("game:TravelTransaction", Swap.TravelTransaction.Instance),
                new KeyValuePair<string, object>("game:GalaxyScenario", GalaxyScenario.Instance),
            };
            explicitRoots.AddRange(roots);
            foreach (var kv in explicitRoots) w.Walk(kv.Value, kv.Key, q.GameDepth);
            genericTypes += w.WalkGenericStatics(q.Depth);

            return w.Report(q, fields, behaviours, genericTypes, roots.Count, sw.ElapsedMilliseconds);
        }

        /// <summary>One holder scan's state.</summary>
        private sealed class Walker
        {
            private readonly HashSet<object> stale = new HashSet<object>(RefEq.Instance);
            private readonly Dictionary<object, string> staleTag = new Dictionary<object, string>(RefEq.Instance);
            private readonly HashSet<object> reached = new HashSet<object>(RefEq.Instance);
            private readonly Dictionary<string, int> found = new Dictionary<string, int>(StringComparer.Ordinal);
            // The most steps left with which each object was walked: walked again only when reached with more (closer to a
            // root, or from a deeper root).
            private readonly Dictionary<object, int> visited = new Dictionary<object, int>(RefEq.Instance);
            private readonly HashSet<Type> genericSeen = new HashSet<Type>();
            private readonly HashSet<Type> genericDone = new HashSet<Type>();
            private readonly Dictionary<Type, FieldInfo[]> instanceFields = new Dictionary<Type, FieldInfo[]>();
            private readonly long maxSteps;
            private long steps;
            private bool capped;

            public Walker(long maxSteps) => this.maxSteps = maxSteps;

            public void AddStale(object o, string tag)
            {
                if (stale.Add(o)) staleTag[o] = tag;
            }

            /// <summary>Walks the static fields of <paramref name="t"/>; returns how many were read.</summary>
            public int WalkStatics(Type t, string prefix, int depth)
            {
                FieldInfo[] fs;
                try { fs = t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly); }
                catch (Exception) { return 0; }
                int n = 0;
                foreach (FieldInfo f in fs)
                {
                    if (f.IsLiteral || !Walkable(f.FieldType)) continue;
                    object v;
                    try { v = f.GetValue(null); }
                    catch (Exception) { continue; }
                    n++;
                    Walk(v, prefix + "." + f.Name, depth);
                }
                return n;
            }

            /// <summary>Walks the statics of the closed generic types met so far, until no new ones turn up. Returns how many types.</summary>
            public int WalkGenericStatics(int depth)
            {
                int n = 0;
                for (int pass = 0; pass < 8; pass++)
                {
                    var todo = new List<Type>();
                    foreach (Type g in genericSeen)
                        if (!genericDone.Contains(g)) todo.Add(g);
                    if (todo.Count == 0) break;
                    foreach (Type g in todo)
                    {
                        genericDone.Add(g);
                        // These types have instances (or derived ones), so their static constructors have run: reading
                        // a static here starts nothing new.
                        if (WalkStatics(g, "generic:" + Pretty(g), depth) > 0) n++;
                    }
                }
                return n;
            }

            public void Walk(object o, string path, int remaining)
            {
                if (o == null) return;
                if (stale.Contains(o))
                {
                    string key = path + " -> " + o.GetType().Name;
                    found.TryGetValue(key, out int c);
                    found[key] = c + 1;
                    reached.Add(o);
                    return;
                }
                Type t = o.GetType();
                if (remaining <= 0 || t.IsPrimitive || t.IsEnum || o is string || o is Type || o is MemberInfo || o is Assembly || o is Pointer) return;
                if (visited.TryGetValue(o, out int had) && had >= remaining) return;
                visited[o] = remaining;
                if (++steps > maxSteps)
                {
                    capped = true;
                    return;
                }
                int r = remaining - 1;
                bool items = false;
                switch (o)
                {
                    case IDictionary dict:
                        try
                        {
                            foreach (DictionaryEntry kv in dict)
                            {
                                Walk(kv.Key, path + "{key}", r);
                                Walk(kv.Value, path + "{value}", r);
                            }
                        }
                        catch (Exception) { }
                        items = true;
                        break;
                    case Array arr:
                        if (arr.GetType().GetElementType() is Type et && (et.IsPrimitive || et.IsEnum)) return;
                        foreach (object item in arr) Walk(item, path + "[]", r);
                        return;
                    case ICollection coll:
                        try { foreach (object item in coll) Walk(item, path + "[]", r); }
                        catch (Exception) { }
                        items = true;
                        break;
                }
                for (Type bt = t; bt != null && bt != typeof(object) && bt != typeof(UnityEngine.Object); bt = bt.BaseType)
                {
                    // A BCL collection's internals were walked as its items. A subclass declared elsewhere can add fields of its
                    // own, which the first scans never read: CommNet's CommNode is a Dictionary of its links that also holds
                    // its network (Net), its path state and the callbacks bound to its CommNetVessel.
                    if (items && IsBcl(bt)) break;
                    NoteGeneric(bt);
                    foreach (FieldInfo f in InstanceFields(bt))
                    {
                        object v;
                        try { v = f.GetValue(o); }
                        catch (Exception) { continue; }
                        Walk(v, path + "." + f.Name, r);
                    }
                }
            }

            private void NoteGeneric(Type t)
            {
                if (t.IsGenericType && !t.ContainsGenericParameters && !IsBcl(t)) genericSeen.Add(t);
            }

            private FieldInfo[] InstanceFields(Type bt)
            {
                if (instanceFields.TryGetValue(bt, out FieldInfo[] fs)) return fs;
                var list = new List<FieldInfo>();
                try
                {
                    foreach (FieldInfo f in bt.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                        if (Walkable(f.FieldType)) list.Add(f);
                }
                catch (Exception) { }
                return instanceFields[bt] = list.ToArray();
            }

            public Dictionary<string, object> Report(HolderQuery q, int fields, int behaviours, int genericTypes, int taggedRoots, long ms)
            {
                var paths = new List<KeyValuePair<string, int>>(found);
                paths.Sort((a, b) => b.Value.CompareTo(a.Value));
                var top = new List<object>();
                for (int i = 0; i < paths.Count && i < 80; i++) top.Add(paths[i].Value + "  " + paths[i].Key);
                var byTag = new SortedDictionary<string, int[]>(StringComparer.Ordinal); // stale, reached
                var unreached = new List<object>();
                foreach (object o in stale)
                {
                    string tag = staleTag[o];
                    if (!byTag.TryGetValue(tag, out int[] row)) byTag[tag] = row = new int[2];
                    row[0]++;
                    if (reached.Contains(o)) row[1]++;
                    else if (unreached.Count < 30) unreached.Add(tag + ": " + Describe(o));
                }
                var tags = new Dictionary<string, object>();
                foreach (var kv in byTag) tags[kv.Key] = new Dictionary<string, object> { { "stale", kv.Value[0] }, { "reached", kv.Value[1] } };
                return new Dictionary<string, object>
                {
                    { "ok", true }, { "scope", q.Scope }, { "depth", q.Depth }, { "gameDepth", q.GameDepth }, { "system", q.System },
                    { "stale", stale.Count }, { "reached", reached.Count }, { "tags", tags }, { "unreached", unreached },
                    { "staticFields", fields }, { "behaviours", behaviours }, { "genericTypes", genericTypes }, { "taggedRoots", taggedRoots },
                    { "steps", steps }, { "capped", capped }, { "ms", ms }, { "paths", top },
                };
            }
        }

        /// <summary>A short label for a tracked object (unreached list, tagged roots). Reads fields only, so destroyed Unity objects are fine.</summary>
        private static string Describe(object o)
        {
            switch (o)
            {
                case Vessel v: return "Vessel '" + v.vesselName + "' " + v.id.ToString("N").Substring(0, 8) + (v == null ? " (destroyed)" : "");
                case ProtoVessel pv: return "ProtoVessel '" + pv.vesselName + "' " + pv.vesselID.ToString("N").Substring(0, 8);
                case Game g: return "Game '" + g.Title + "' #" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(g);
                default: return o.GetType().Name + " #" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o);
            }
        }

        private static readonly Dictionary<Assembly, bool> BclAssemblies = new Dictionary<Assembly, bool>();

        /// <summary>mscorlib, System.*, Mono.*: the runtime's own types.</summary>
        private static bool IsBcl(Type t)
        {
            Assembly a = t.Assembly;
            if (!BclAssemblies.TryGetValue(a, out bool bcl)) BclAssemblies[a] = bcl = IsBclName(a.GetName().Name);
            return bcl;
        }

        private static bool IsBclName(string an) =>
            an == "mscorlib" || an == "netstandard" || an.StartsWith("System", StringComparison.Ordinal) || an.StartsWith("Mono.", StringComparison.Ordinal);

        /// <summary>"Node&lt;CommNetwork,CommNode,CommLink,CommPath&gt;" instead of the assembly-qualified generic name.</summary>
        private static string Pretty(Type t)
        {
            if (!t.IsGenericType) return t.FullName ?? t.Name;
            string name = (t.FullName ?? t.Name);
            int cut = name.IndexOf('`');
            if (cut >= 0) name = name.Substring(0, cut);
            var args = new List<string>();
            foreach (Type a in t.GetGenericArguments()) args.Add(Pretty(a));
            return name + "<" + string.Join(",", args.ToArray()) + ">";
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
    /// <summary>
    /// Dev builds only: runs a queued <see cref="LeakWatch.RequestHolders"/> scan outside any bridge request, starts a scene
    /// number per scene, and tracks each scene's Game, vessels, ProtoVessels and CommNet network.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.EveryScene, false)]
    internal sealed class LeakScanDriver : UnityEngine.MonoBehaviour
    {
        // Strong references until this scene's driver is destroyed, only to track each vessel once.
        private readonly HashSet<Vessel> tracked = new HashSet<Vessel>();
        private EventData<Vessel>.OnEvent vesselCreated;
        private EventData<GameScenes>.OnEvent guiReady;

        private void Awake()
        {
            LeakWatch.NextScene();
            vesselCreated = OnVesselCreated;
            guiReady = OnGuiReady;
            GameEvents.onVesselCreate.Add(vesselCreated);
            GameEvents.onLevelWasLoadedGUIReady.Add(guiReady);
        }

        private void Start() => LeakWatch.TrackOnce(HighLogic.CurrentGame, "scene.game");

        private void OnDestroy()
        {
            GameEvents.onVesselCreate.Remove(vesselCreated);
            GameEvents.onLevelWasLoadedGUIReady.Remove(guiReady);
            tracked.Clear();
        }

        private void Update()
        {
            LeakWatch.RunPending();
            HeapCensus.RunPending();
        }

        private void OnVesselCreated(Vessel v) => TrackVessel(v);

        /// <summary>The vessels made before this driver existed (flight start loads them in FlightDriver.Start), and the network.</summary>
        private void OnGuiReady(GameScenes s)
        {
            // FlightGlobals.Vessels reads FlightGlobals.fetch, which does not exist at the main menu.
            if (FlightGlobals.fetch != null && FlightGlobals.Vessels != null)
                foreach (Vessel v in FlightGlobals.Vessels) TrackVessel(v);
            if (CommNet.CommNetNetwork.Instance != null && CommNet.CommNetNetwork.Instance.CommNet != null) LeakWatch.TrackOnce(CommNet.CommNetNetwork.Instance.CommNet, "scene.commNetwork");
        }

        private void TrackVessel(Vessel v)
        {
            if (v == null || !tracked.Add(v)) return;
            LeakWatch.Track(v, "scene.vessel");
            LeakWatch.Track(v.protoVessel, "scene.proto");
        }
    }

    /// <summary>Dev builds only: tracks every PartSet as it subscribes to GameEvents (StockFixes.SceneSwitchLeaks).</summary>
    [HarmonyLib.HarmonyPatch(typeof(PartSet), nameof(PartSet.HookEvents))]
    internal static class LeakWatchPartSets
    {
        private static void Postfix(PartSet __instance) => LeakWatch.Track(__instance, "stock.partSet");
    }
#endif
}
