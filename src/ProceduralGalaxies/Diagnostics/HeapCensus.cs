#if PG_AGENT_BRIDGE
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

namespace ProceduralGalaxies.Diagnostics
{
    /// <summary>
    /// Dev builds only: a census of the managed objects reachable from the roots a reflection walk can see (static fields of
    /// every loaded assembly and of the closed generic types met on the way, every live Unity object, the targets of Mono's
    /// strong GC handles), by type and estimated size, with the large arrays and the path that first reached each, and the
    /// bytes first reached from each root. Next to Mono's used heap it separates retention through references (the census
    /// grows with "used") from retention the walk cannot see (a conservatively scanned stack or heap word keeping a block,
    /// or small-object pages kept part full: "used" grows, the census does not).
    /// <para>With <see cref="Query.Heap"/> it then reads Mono's heap blocks (<see cref="Walker"/>'s heap scan): every large
    /// object the collector kept that the walk did not reach, and with <see cref="Query.Holders"/> the words that point
    /// into each. In P4-1 (2026-12-12) that showed most of Mono's growth per trip: dropped arrays of many MB (the far
    /// sky's buffers, texture scratch) kept by stray words in stock's dictionaries and hash sets, whose entries put a hash
    /// next to a small index (the 64-bit word reads as an address in the heap, which Wine places at 16-28 GB).</para>
    /// <para>Sizes are estimates: a 16-byte header plus the fields, arrays exactly (32-byte header), strings 20 + 2 per
    /// char. Run it in a session kept for scans: the visited set alone takes some hundreds of MB, which stays in Mono's heap
    /// size. Main thread; queued like the holder scan (<see cref="LeakScanDriver"/> runs it).</para>
    /// </summary>
    internal static class HeapCensus
    {
        internal sealed class Query
        {
            /// <summary>Arrays at least this big are listed with their path.</summary>
            public long BigBytes = 1L << 20;
            /// <summary>Also walk from the targets of Mono's strong GC handles (coroutines, pinned buffers, native callbacks).</summary>
            public bool Handles = true;
            /// <summary>Also walk the statics of mscorlib, System.*, Mono.*, Unity.* and UnityEngine.*.</summary>
            public bool System = true;
            public int TopTypes = 150;
            public int TopRoots = 100;
            public int TopBig = 80;
            /// <summary>Path labels kept per object (deeper paths are cut).</summary>
            public int PathDepth = 40;
            /// <summary>
            /// Also scan Mono's heap blocks (<see cref="HeapScan"/>): every object the collector keeps, reached by the walk
            /// or not, by type; large objects one by one.
            /// </summary>
            public bool Heap;
            /// <summary>The collector's block size (bdwgc HBLKSIZE); objects over half of it get blocks of their own.</summary>
            public int Hblk = 4096;
            /// <summary>Record the address of every reached object (not only the large ones), to tell reached holders from others.</summary>
            public bool AllAddresses;
            /// <summary>Search the words of every object with references for values inside the unreached large objects.</summary>
            public bool Holders;
        }

        private static Query pending;
        private static Dictionary<string, object> last;

        public static Dictionary<string, object> Request(Query q)
        {
            pending = q;
            last = null;
            return new Dictionary<string, object> { { "ok", true }, { "queued", true } };
        }

        public static Dictionary<string, object> Result() =>
            last ?? new Dictionary<string, object> { { "ok", true }, { "pending", pending != null } };

        /// <summary>Runs a queued census (from the dev driver's Update). Main thread.</summary>
        public static void RunPending()
        {
            if (pending == null) return;
            Query q = pending;
            pending = null;
            var walker = new Walker(q);
            try { last = walker.Run(); }
            catch (Exception e) { last = new Dictionary<string, object> { { "ok", false }, { "reason", e.ToString() } }; }
            finally { walker.Release(); }
            GC.Collect();
        }

        // ------------------------------------------------------------------ Mono's strong GC handles

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void HandleTargetFunc(IntPtr target, IntPtr userData);

        private const string MonoDll = "mono-2.0-bdwgc.dll";

        [DllImport(MonoDll, CallingConvention = CallingConvention.Cdecl)]
        private static extern void mono_unity_gc_handles_foreach_get_target(HandleTargetFunc func, IntPtr userData);

        [DllImport(MonoDll, CallingConvention = CallingConvention.Cdecl)]
        private static extern uint mono_gchandle_new(IntPtr obj, int pinned);

        [DllImport(MonoDll, CallingConvention = CallingConvention.Cdecl)]
        private static extern void mono_gchandle_free(uint handle);

        [DllImport(MonoDll, CallingConvention = CallingConvention.Cdecl)]
        private static extern void mono_unity_gc_disable();

        [DllImport(MonoDll, CallingConvention = CallingConvention.Cdecl)]
        private static extern void mono_unity_gc_enable();

        [DllImport(MonoDll, CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr mono_gchandle_get_target(uint handle);

        [DllImport(MonoDll, CallingConvention = CallingConvention.Cdecl)]
        private static extern uint mono_object_get_size(IntPtr obj);

        /// <summary>bdwgc's GC_foreach_heap_section through Unity's wrapper: one call per run of blocks in use, with a
        /// pointer to {start, size}.</summary>
        [DllImport(MonoDll, CallingConvention = CallingConvention.Cdecl)]
        private static extern void mono_unity_gc_heap_foreach(HandleTargetFunc func, IntPtr userData);

        private static readonly long[] chunkStarts = new long[1 << 17], chunkSizes = new long[1 << 17];
        private static int chunkCount;
        private static readonly HandleTargetFunc OnHeapChunk = CollectHeapChunk;

        // No allocation: called with the collector's structures being walked.
        private static void CollectHeapChunk(IntPtr chunk, IntPtr userData)
        {
            if (chunkCount < chunkStarts.Length)
            {
                chunkStarts[chunkCount] = Marshal.ReadInt64(chunk);
                chunkSizes[chunkCount] = Marshal.ReadInt64(chunk, 8);
            }
            chunkCount++;
        }

        /// <summary>The object's address (Mono never moves objects with Boehm), through a GC handle of our own; 0 if unavailable.</summary>
        private static long Addr(object o)
        {
            GCHandle h = GCHandle.Alloc(o);
            try { return mono_gchandle_get_target((uint)GCHandle.ToIntPtr(h).ToInt64()).ToInt64(); }
            finally { h.Free(); }
        }

        private static IntPtr[] handleTargets;
        private static int handleCount;
        // Kept in a static so the native side never calls a collected delegate.
        private static readonly HandleTargetFunc OnHandleTarget = CollectHandleTarget;

        // Called by Mono with its handle table locked: no allocation here, only a store into the preallocated array.
        private static void CollectHandleTarget(IntPtr target, IntPtr userData)
        {
            if (target == IntPtr.Zero) return;
            if (handleCount < handleTargets.Length) handleTargets[handleCount] = target;
            handleCount++;
        }

        /// <summary>The objects Mono's strong (normal and pinned) GC handles keep, or null when the runtime does not offer them.</summary>
        private static List<object> HandleTargets(out string error)
        {
            error = null;
            handleTargets = new IntPtr[1 << 21];
            handleCount = 0;
            var list = new List<object>();
            bool disabled = false;
            try
            {
                mono_unity_gc_disable();
                disabled = true;
                mono_unity_gc_handles_foreach_get_target(OnHandleTarget, IntPtr.Zero);
                int n = Math.Min(handleCount, handleTargets.Length);
                for (int i = 0; i < n; i++)
                {
                    // A handle of our own turns the raw pointer into a reference (GCHandle's value is Mono's handle number).
                    uint h = mono_gchandle_new(handleTargets[i], 0);
                    if (h == 0) continue;
                    try
                    {
                        object o = GCHandle.FromIntPtr(new IntPtr(h)).Target;
                        if (o != null) list.Add(o);
                    }
                    finally { mono_gchandle_free(h); }
                }
                if (handleCount > handleTargets.Length) error = "only the first " + handleTargets.Length + " of " + handleCount + " handles read";
            }
            catch (Exception e)
            {
                error = e.GetType().Name + ": " + e.Message;
                return null;
            }
            finally
            {
                if (disabled) mono_unity_gc_enable();
                handleTargets = null;
            }
            return list;
        }

        // ------------------------------------------------------------------ the walk

        /// <summary>A reference to follow: a field, or a reference field inside a struct field (a chain of fields).</summary>
        private struct Slot
        {
            public FieldInfo[] Chain;
            public string Label;
        }

        private sealed class TypeRow
        {
            public string Name;
            public bool IsArray, IsString, Opaque;
            public long Shallow;          // class: header + fields; array: element size
            public Slot[] Slots;          // class: references to follow; array of structs: per element
            public bool ElemRef;          // array of references
            public long Count, Bytes;
            // Heap scan: one instance (for the vtable), the exact instance size, and what the scan found.
            public object Sample;
            public long Exact;
            public bool Atomic;           // no references: the collector never scans its words
            public long SmallCount, SmallBytes, HeapSmallCount, HeapSmallBytes, HeapLargeCount, HeapLargeBytes, LargeUnreachedCount, LargeUnreachedBytes;
        }

        private struct Frame
        {
            public object O;
            public string Label;
            public int Depth;
        }

        private sealed class RefEq : IEqualityComparer<object>
        {
            public static readonly RefEq Instance = new RefEq();
            public new bool Equals(object a, object b) => ReferenceEquals(a, b);
            public int GetHashCode(object o) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o);
        }

        private sealed class Walker
        {
            private readonly Query q;
            private readonly HashSet<object> visited = new HashSet<object>(RefEq.Instance);
            private readonly Dictionary<Type, TypeRow> rows = new Dictionary<Type, TypeRow>();
            private readonly Dictionary<Type, Slot[]> structSlots = new Dictionary<Type, Slot[]>();
            private readonly Dictionary<Type, long> structSizes = new Dictionary<Type, long>();
            private readonly List<Frame> stack = new List<Frame>();
            private readonly string[] labels;
            private readonly HashSet<Type> genericSeen = new HashSet<Type>();
            private readonly HashSet<Type> genericDone = new HashSet<Type>();
            private readonly Dictionary<string, long[]> byRoot = new Dictionary<string, long[]>(StringComparer.Ordinal); // objects, bytes
            private readonly List<object[]> big = new List<object[]>(); // type, length, bytes, path
            private readonly HashSet<long> reachedAddr = new HashSet<long>();
            private Dictionary<string, object> heapReport;
            private long rootObjects, rootBytes, objects, bytes;
            private int readErrors;

            public Walker(Query q)
            {
                this.q = q;
                labels = new string[Math.Max(4, q.PathDepth)];
            }

            /// <summary>
            /// Empties the walk's collections. The visited set's arrays hold a reference to every object of the heap and many
            /// words that read as addresses; dropped as they are, a stray word keeping them would keep the whole heap of that
            /// moment, old scenes included (seen in P4-1: old vessels 6 → 31 after a census).
            /// </summary>
            public void Release()
            {
                visited.Clear();
                visited.TrimExcess();
                stack.Clear();
                stack.TrimExcess();
                foreach (TypeRow r in rows.Values) r.Sample = null;
                rows.Clear();
                structSlots.Clear();
                genericSeen.Clear();
                genericDone.Clear();
                big.Clear();
                reachedAddr.Clear();
                reachedAddr.TrimExcess();
                vtables?.Clear();
                vtableSamples.Clear();
                Array.Clear(labels, 0, labels.Length);
            }

            public Dictionary<string, object> Run()
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                long usedBefore = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong();
                long heapBefore = UnityEngine.Profiling.Profiler.GetMonoHeapSizeLong();
                var sw = Stopwatch.StartNew();

                // Handles first, read before the walk allocates: their targets are walked last (most are Unity objects'
                // wrappers, reached again below with a better label).
                List<object> handles = null;
                string handleError = null;
                if (q.Handles) handles = HandleTargets(out handleError);
                long handleMs = sw.ElapsedMilliseconds;

                // 1. Static fields.
                int statics = 0;
                foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    string an = asm.GetName().Name;
                    if (!q.System && IsSystemAssembly(an)) continue;
                    Type[] types;
                    try { types = asm.GetTypes(); }
                    catch (ReflectionTypeLoadException ex) { types = ex.Types; }
                    foreach (Type t in types)
                        if (t != null && !t.ContainsGenericParameters) statics += WalkStatics(t, an + ":");
                }

                // 2. Every Unity object (live MonoBehaviours and ScriptableObjects carry managed fields; the rest only a pointer).
                int unityObjects = 0;
                foreach (UnityEngine.Object uo in UnityEngine.Resources.FindObjectsOfTypeAll(typeof(UnityEngine.Object)))
                {
                    if (ReferenceEquals(uo, null)) continue;
                    unityObjects++;
                    WalkRoot(uo, "unity:" + uo.GetType().FullName);
                }

                // 3. Closed generic types' statics (met as object or base types), until no new ones turn up.
                int generics = WalkGenericStatics();

                // 4. What only a GC handle keeps.
                int handleRoots = 0;
                if (handles != null)
                {
                    foreach (object o in handles)
                    {
                        if (visited.Contains(o)) continue;
                        handleRoots++;
                        WalkRoot(o, "handle:" + o.GetType().FullName);
                    }
                    generics += WalkGenericStatics();
                }
                handles = null;

                long usedNow = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong();
                if (q.Heap)
                {
                    // The census's own structures (the visited set alone is tens of MB) under a root of their own, so the
                    // heap scan does not count them as unreached.
                    try
                    {
                        RegisterVtables();
                        WalkRoot(this, "(census itself)");
                        heapReport = HeapScan();
                    }
                    catch (Exception e) { heapReport = new Dictionary<string, object> { { "ok", false }, { "reason", e.ToString() } }; }
                }
                return Report(usedBefore, heapBefore, usedNow, statics, unityObjects, generics, handleRoots, handleError, handleMs, sw.ElapsedMilliseconds);
            }

            private int WalkStatics(Type t, string prefix)
            {
                FieldInfo[] fs;
                try { fs = t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly); }
                catch (Exception) { return 0; }
                int n = 0;
                foreach (FieldInfo f in fs)
                {
                    if (f.IsLiteral || !Followable(f.FieldType)) continue;
                    object v;
                    try { v = f.GetValue(null); }
                    catch (Exception) { continue; }
                    n++;
                    if (v == null) continue;
                    string label = prefix + Pretty(t) + "." + f.Name;
                    if (f.FieldType.IsValueType)
                    {
                        // A static struct: its reference fields are the roots.
                        foreach (Slot s in StructSlots(f.FieldType, 0)) WalkRoot(Read(v, s.Chain), label + "." + s.Label);
                    }
                    else WalkRoot(v, label);
                }
                return n;
            }

            private int WalkGenericStatics()
            {
                int n = 0;
                for (int pass = 0; pass < 10; pass++)
                {
                    var todo = new List<Type>();
                    foreach (Type g in genericSeen)
                        if (!genericDone.Contains(g)) todo.Add(g);
                    if (todo.Count == 0) break;
                    foreach (Type g in todo)
                    {
                        genericDone.Add(g);
                        // These types have instances (or derived ones), so their static constructors have run.
                        if (WalkStatics(g, "generic:") > 0) n++;
                    }
                }
                return n;
            }

            private void WalkRoot(object root, string label)
            {
                if (root == null || !visited.Add(root)) return;
                rootObjects = 0;
                rootBytes = 0;
                stack.Add(new Frame { O = root, Label = label, Depth = 0 });
                while (stack.Count > 0)
                {
                    Frame f = stack[stack.Count - 1];
                    stack.RemoveAt(stack.Count - 1);
                    if (f.Depth < labels.Length) labels[f.Depth] = f.Label;
                    Visit(f.O, f.Depth);
                }
                if (!byRoot.TryGetValue(label, out long[] r)) byRoot[label] = r = new long[3];
                r[0] += rootObjects;
                r[1] += rootBytes;
                r[2]++;
            }

            private void Push(object o, string label, int depth)
            {
                if (o == null || !visited.Add(o)) return;
                stack.Add(new Frame { O = o, Label = label, Depth = depth });
            }

            private void Visit(object o, int depth)
            {
                Type t = o.GetType();
                TypeRow row = Row(t);
                long size;
                Array arr = null;
                if (row.IsString) size = Align8(20 + 2L * ((string)o).Length + 2);
                else if (row.IsArray)
                {
                    arr = (Array)o;
                    size = Align8(32 + (arr.Rank > 1 ? 16L * arr.Rank : 0) + arr.LongLength * row.Shallow);
                }
                else size = row.Shallow;
                row.Count++;
                row.Bytes += size;
                if (q.Heap)
                {
                    if (row.Sample == null) row.Sample = o;
                    bool large = size > q.Hblk / 2;
                    if (!large)
                    {
                        row.SmallCount++;
                        row.SmallBytes += size;
                    }
                    if (large || q.AllAddresses)
                    {
                        long a = Addr(o);
                        if (a != 0) reachedAddr.Add(a);
                    }
                }
                rootObjects++;
                rootBytes += size;
                objects++;
                bytes += size;
                if (arr != null && size >= q.BigBytes)
                    big.Add(new object[] { row.Name, arr.LongLength, size, Path(depth) });
                if (row.Opaque) return;
                int d = depth + 1;
                if (arr != null)
                {
                    if (row.ElemRef)
                    {
                        if (o is object[] oa)
                            for (int i = 0; i < oa.Length; i++) Push(oa[i], "[]", d);
                        else
                            foreach (object item in arr) Push(item, "[]", d);
                    }
                    else if (row.Slots != null && row.Slots.Length > 0)
                    {
                        foreach (object item in arr)
                            foreach (Slot s in row.Slots) Push(Read(item, s.Chain), s.Label, d);
                    }
                    return;
                }
                if (row.Slots == null) return;
                foreach (Slot s in row.Slots) Push(Read(o, s.Chain), s.Label, d);
            }

            private object Read(object o, FieldInfo[] chain)
            {
                try
                {
                    object v = o;
                    for (int i = 0; i < chain.Length && v != null; i++) v = chain[i].GetValue(v);
                    return v;
                }
                catch (Exception)
                {
                    readErrors++;
                    return null;
                }
            }

            private string Path(int depth)
            {
                int n = Math.Min(depth + 1, labels.Length);
                return string.Join(".", labels, 0, n) + (depth + 1 > labels.Length ? ".…" : "");
            }

            private TypeRow Row(Type t)
            {
                if (rows.TryGetValue(t, out TypeRow row)) return row;
                row = new TypeRow { Name = Pretty(t) };
                if (t == typeof(string)) row.IsString = true;
                else if (t.IsArray)
                {
                    row.IsArray = true;
                    Type et = t.GetElementType();
                    if (!et.IsValueType && !et.IsPointer)
                    {
                        row.Shallow = IntPtr.Size;
                        row.ElemRef = true;
                    }
                    else
                    {
                        row.Shallow = FieldSize(et);
                        if (!et.IsPrimitive && !et.IsEnum && !et.IsPointer)
                        {
                            Slot[] ss = StructSlots(et, 0);
                            if (ss.Length > 0)
                            {
                                row.Slots = new Slot[ss.Length];
                                for (int i = 0; i < ss.Length; i++) row.Slots[i] = new Slot { Chain = ss[i].Chain, Label = "[]." + ss[i].Label };
                            }
                        }
                    }
                }
                else
                {
                    // Reflection objects hold runtime caches; counted, not followed.
                    row.Opaque = typeof(Type).IsAssignableFrom(t) || typeof(MemberInfo).IsAssignableFrom(t) || typeof(Assembly).IsAssignableFrom(t) ||
                                 typeof(Module).IsAssignableFrom(t) || t == typeof(Pointer) || typeof(ParameterInfo).IsAssignableFrom(t);
                    long size = 2 * IntPtr.Size;
                    var slots = new List<Slot>();
                    for (Type bt = t; bt != null && bt != typeof(object); bt = bt.BaseType)
                    {
                        NoteGeneric(bt);
                        FieldInfo[] fs;
                        try { fs = bt.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly); }
                        catch (Exception) { continue; }
                        foreach (FieldInfo f in fs)
                        {
                            Type ft = f.FieldType;
                            size = AlignField(size, ft) + FieldSize(ft);
                            if (!Followable(ft)) continue;
                            if (ft.IsValueType)
                            {
                                foreach (Slot s in StructSlots(ft, 0))
                                {
                                    var chain = new FieldInfo[s.Chain.Length + 1];
                                    chain[0] = f;
                                    Array.Copy(s.Chain, 0, chain, 1, s.Chain.Length);
                                    slots.Add(new Slot { Chain = chain, Label = f.Name + "." + s.Label });
                                }
                            }
                            else slots.Add(new Slot { Chain = new[] { f }, Label = f.Name });
                        }
                    }
                    row.Shallow = Align8(size);
                    row.Slots = slots.ToArray();
                }
                row.Atomic = row.IsString || (row.IsArray ? !row.ElemRef && (row.Slots == null || row.Slots.Length == 0) : row.Slots == null || row.Slots.Length == 0);
                rows[t] = row;
                return row;
            }

            private void NoteGeneric(Type t)
            {
                if (t.IsGenericType && !t.ContainsGenericParameters) genericSeen.Add(t);
            }

            /// <summary>The reference fields inside a struct, nested structs flattened.</summary>
            private Slot[] StructSlots(Type vt, int nest)
            {
                if (structSlots.TryGetValue(vt, out Slot[] ss)) return ss;
                var list = new List<Slot>();
                if (nest < 8 && !vt.IsPrimitive && !vt.IsEnum)
                {
                    NoteGeneric(vt);
                    FieldInfo[] fs;
                    try { fs = vt.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly); }
                    catch (Exception) { fs = new FieldInfo[0]; }
                    foreach (FieldInfo f in fs)
                    {
                        Type ft = f.FieldType;
                        if (!Followable(ft)) continue;
                        if (ft.IsValueType)
                        {
                            if (ft == vt) continue;
                            foreach (Slot s in StructSlots(ft, nest + 1))
                            {
                                var chain = new FieldInfo[s.Chain.Length + 1];
                                chain[0] = f;
                                Array.Copy(s.Chain, 0, chain, 1, s.Chain.Length);
                                list.Add(new Slot { Chain = chain, Label = f.Name + "." + s.Label });
                            }
                        }
                        else list.Add(new Slot { Chain = new[] { f }, Label = f.Name });
                    }
                }
                ss = list.ToArray();
                structSlots[vt] = ss;
                return ss;
            }

            private long FieldSize(Type ft)
            {
                if (!ft.IsValueType || ft.IsPointer) return IntPtr.Size;
                if (ft.IsEnum) ft = Enum.GetUnderlyingType(ft);
                if (ft.IsPrimitive)
                {
                    if (ft == typeof(bool) || ft == typeof(byte) || ft == typeof(sbyte)) return 1;
                    if (ft == typeof(char) || ft == typeof(short) || ft == typeof(ushort)) return 2;
                    if (ft == typeof(int) || ft == typeof(uint) || ft == typeof(float)) return 4;
                    return 8;
                }
                if (ft == typeof(decimal)) return 16;
                if (structSizes.TryGetValue(ft, out long s)) return s;
                structSizes[ft] = 8; // recursion guard
                long size = 0, align = 1;
                FieldInfo[] fs;
                try { fs = ft.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly); }
                catch (Exception) { fs = new FieldInfo[0]; }
                foreach (FieldInfo f in fs)
                {
                    long fsz = FieldSize(f.FieldType);
                    long fa = Math.Min(fsz, 8);
                    if (fa > align) align = fa;
                    size = AlignField(size, f.FieldType) + fsz;
                }
                if (size == 0) size = 1;
                size = (size + align - 1) / align * align;
                structSizes[ft] = size;
                return size;
            }

            private long AlignField(long offset, Type ft)
            {
                long a = Math.Min(FieldSize(ft), 8);
                if (a <= 1) return offset;
                return (offset + a - 1) / a * a;
            }

            // ------------------------------------------------------------------ heap scan

            private Dictionary<long, TypeRow> vtables;
            private long vtMin, vtMax;
            private readonly List<object> vtableSamples = new List<object>();

            private void AddVtable(object sample, TypeRow r)
            {
                long a = Addr(sample);
                if (a == 0) return;
                long v = Marshal.ReadInt64(new IntPtr(a));
                if (v == 0 || vtables.ContainsKey(v)) return;
                vtables[v] = r;
                vtableSamples.Add(sample);
                if (v < vtMin) vtMin = v;
                if (v > vtMax) vtMax = v;
                if (!r.IsArray && !r.IsString) r.Exact = mono_object_get_size(new IntPtr(a));
            }

            /// <summary>
            /// The vtables to recognise objects by: every type the walk met, and a one-dimensional array of every type in the
            /// loaded assemblies and every type met (garbage arrays are often of types nothing reachable holds).
            /// </summary>
            private void RegisterVtables()
            {
                vtables = new Dictionary<long, TypeRow>(1 << 16);
                vtMin = long.MaxValue;
                vtMax = 0;
                foreach (TypeRow r in new List<TypeRow>(rows.Values))
                    if (r.Sample != null) AddVtable(r.Sample, r);
                var elementTypes = new List<Type>(rows.Keys);
                foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type[] types;
                    try { types = asm.GetTypes(); }
                    catch (ReflectionTypeLoadException ex) { types = ex.Types; }
                    catch (Exception) { continue; }
                    foreach (Type t in types) if (t != null) elementTypes.Add(t);
                }
                foreach (Type t in elementTypes)
                {
                    if (t.IsArray || t.IsPointer || t.IsByRef || t.ContainsGenericParameters || t == typeof(void)) continue;
                    if (t.IsAbstract && t.IsSealed && !t.IsValueType) continue; // static classes
                    if (t.Name == "TypedReference" || t.Name == "ArgIterator" || t.Name == "RuntimeArgumentHandle") continue;
                    try
                    {
                        Array arr = Array.CreateInstance(t, 0);
                        TypeRow r = Row(arr.GetType());
                        AddVtable(arr, r);
                    }
                    catch (Exception) { }
                }
            }

            private TypeRow KnownAt(long a)
            {
                long w = Marshal.ReadInt64(new IntPtr(a));
                return w >= vtMin && w <= vtMax && vtables.TryGetValue(w, out TypeRow r) ? r : null;
            }

            /// <summary>The object's size at <paramref name="a"/> as Mono lays it out, or -1 when the header makes no sense.</summary>
            private static long SizeAt(long a, TypeRow r, long room)
            {
                long size;
                if (r.IsString)
                {
                    int len = Marshal.ReadInt32(new IntPtr(a + 16));
                    size = len < 0 ? -1 : Align8(20 + 2L * len + 2);
                }
                else if (r.IsArray)
                {
                    if (Marshal.ReadInt64(new IntPtr(a + 16)) != 0) return -1; // a vector has no bounds
                    long len = Marshal.ReadInt64(new IntPtr(a + 24));
                    size = len < 0 || len > int.MaxValue ? -1 : 32 + len * r.Shallow;
                }
                else size = r.Exact > 0 ? r.Exact : r.Shallow;
                return size > room ? -1 : size;
            }

            private struct Found
            {
                public long Addr, Size;
                public TypeRow Row;
            }

            private delegate void ObjectFunc(long addr, long size, TypeRow row, bool large);

            private delegate void UnknownFunc(long blockStart, long blockEnd);

            /// <summary>
            /// Every object in the chunks: a block starting with a large object (over half a block, at most what is left of the
            /// chunk) is that object and the blocks it spans; any other block holds small objects of one size class, found at
            /// 16-byte granules by their vtable. Blocks where nothing is recognised go to <paramref name="unknown"/>.
            /// </summary>
            private void ForEachObject(int chunks, ObjectFunc obj, UnknownFunc unknown)
            {
                int hblk = q.Hblk;
                for (int c = 0; c < chunks; c++)
                {
                    long a = chunkStarts[c], end = a + chunkSizes[c];
                    while (a < end)
                    {
                        TypeRow r = KnownAt(a);
                        long size = r != null ? SizeAt(a, r, end - a) : -1;
                        if (size > hblk / 2)
                        {
                            obj(a, size, r, true);
                            a += Math.Min((size + hblk - 1) / hblk * hblk, end - a);
                            continue;
                        }
                        long blockEnd = Math.Min(a + hblk, end);
                        int found = 0;
                        for (long p = a; p < blockEnd;)
                        {
                            TypeRow r2 = KnownAt(p);
                            long sz = r2 != null ? SizeAt(p, r2, blockEnd - p) : -1;
                            if (sz <= 0)
                            {
                                p += 16;
                                continue;
                            }
                            obj(p, sz, r2, false);
                            found++;
                            p += (sz + 15) / 16 * 16;
                        }
                        if (found == 0) unknown(a, blockEnd);
                        a += hblk;
                    }
                }
            }

            /// <summary>
            /// Every object in the collector's blocks in use (bdwgc via mono_unity_gc_heap_foreach). After a full collection
            /// a large object is in the heap only if the collector marked it (bdwgc frees unmarked large objects at once), so
            /// a large object the walk did not reach is kept by something the walk cannot see: a conservatively scanned word
            /// (a thread's stack, an array of references or structs, an object without a precise layout, a root area) or
            /// native code. Small blocks also hold dead objects not yet swept, so their counts are an upper bound. With
            /// <see cref="Query.Holders"/> a second pass reads every word of every object with references, and of every
            /// block nothing was recognised in, for values inside those large objects: the candidates that keep them.
            /// </summary>
            private Dictionary<string, object> HeapScan()
            {
                const double Mb = 1048576.0;
                var sw = Stopwatch.StartNew();
                int hblk = q.Hblk;
                long n4 = 0, n8 = 0, nLarge = 0;
                foreach (long a in reachedAddr)
                {
                    nLarge++;
                    if ((a & 4095) == 0) n4++;
                    if ((a & 8191) == 0) n8++;
                }

                var largeUnreached = new List<Found>(4096);
                long largeBytes = 0, largeReachedBytes = 0, largeUnreachedBytes = 0, smallFound = 0, unknownBlocks = 0, holderMs = 0;
                var holderGroups = new Dictionary<string, long[]>(StringComparer.Ordinal); // words, bytes of targets
                var unknownFirst = new Dictionary<long, int>();
                var samples = new List<object>();
                int chunks;
                mono_unity_gc_disable();
                try
                {
                    chunkCount = 0;
                    mono_unity_gc_heap_foreach(OnHeapChunk, IntPtr.Zero);
                    chunks = Math.Min(chunkCount, chunkStarts.Length);
                    ForEachObject(chunks, (a, size, r, large) =>
                    {
                        if (large)
                        {
                            long span = (size + hblk - 1) / hblk * hblk;
                            r.HeapLargeCount++;
                            r.HeapLargeBytes += size;
                            largeBytes += span;
                            if (reachedAddr.Contains(a)) largeReachedBytes += span;
                            else
                            {
                                largeUnreachedBytes += span;
                                r.LargeUnreachedCount++;
                                r.LargeUnreachedBytes += size;
                                largeUnreached.Add(new Found { Addr = a, Size = size, Row = r });
                            }
                        }
                        else
                        {
                            r.HeapSmallCount++;
                            r.HeapSmallBytes += size;
                            smallFound += size;
                        }
                    }, (b, e) =>
                    {
                        unknownBlocks++;
                        long w = Marshal.ReadInt64(new IntPtr(b));
                        unknownFirst.TryGetValue(w, out int k);
                        if (unknownFirst.Count < 50000 || k > 0) unknownFirst[w] = k + 1;
                    });

                    largeUnreached.Sort((x, y) => y.Size.CompareTo(x.Size));
                    for (int i = 0; i < largeUnreached.Count && i < 40; i++)
                    {
                        Found f = largeUnreached[i];
                        var sb = new System.Text.StringBuilder();
                        long dataAt = f.Addr + (f.Row.IsString ? 20 : f.Row.IsArray ? 32 : 16);
                        for (int k = 0; k < 32; k++) sb.Append(Marshal.ReadByte(new IntPtr(dataAt + k)).ToString("x2"));
                        samples.Add(new object[] { "0x" + f.Addr.ToString("x"), f.Row.Name, Math.Round(f.Size / Mb, 3), sb.ToString() });
                    }

                    // Second pass: which words point inside an unreached large object.
                    if (q.Holders && largeUnreached.Count > 0)
                    {
                        var hsw = Stopwatch.StartNew();
                        largeUnreached.Sort((x, y) => x.Addr.CompareTo(y.Addr));
                        var starts = new long[largeUnreached.Count];
                        for (int i = 0; i < starts.Length; i++) starts[i] = largeUnreached[i].Addr;
                        long tMin = starts[0], tMax = starts[starts.Length - 1] + largeUnreached[starts.Length - 1].Size;
                        var heldBy = new string[starts.Length];
                        void Words(long from, long to, string holder, long holderAddr)
                        {
                            for (long x = from; x + 8 <= to; x += 8)
                            {
                                long w = Marshal.ReadInt64(new IntPtr(x));
                                if (w < tMin || w >= tMax) continue;
                                int i = Array.BinarySearch(starts, w);
                                if (i < 0) i = ~i - 1;
                                if (i < 0 || w >= starts[i] + largeUnreached[i].Size || holderAddr == starts[i]) continue;
                                string key = largeUnreached[i].Row.Name + " <- " + holder + (w == starts[i] ? " (start)" : " (interior)");
                                if (!holderGroups.TryGetValue(key, out long[] g)) holderGroups[key] = g = new long[2];
                                g[0]++;
                                if (heldBy[i] == null)
                                {
                                    heldBy[i] = key;
                                    g[1] += largeUnreached[i].Size;
                                }
                            }
                        }
                        ForEachObject(chunks, (a, size, r, large) =>
                        {
                            if (r.Atomic) return;
                            string state = large || q.AllAddresses ? (reachedAddr.Contains(a) ? "reached" : "unreached") : "?";
                            Words(a + 16, a + size, r.Name + " (" + state + (large ? ", large" : "") + ")", a);
                        }, (b, e) => Words(b, e, "(block of unknown content)", -1));
                        int noHolder = 0;
                        long noHolderBytes = 0;
                        for (int i = 0; i < heldBy.Length; i++)
                            if (heldBy[i] == null)
                            {
                                noHolder++;
                                noHolderBytes += largeUnreached[i].Size;
                            }
                        holderGroups["(no word in the heap: a stack, a root outside it or native code)"] = new long[] { noHolder, noHolderBytes };
                        holderMs = hsw.ElapsedMilliseconds;
                    }
                }
                finally { mono_unity_gc_enable(); }

                var groups = new Dictionary<string, long[]>(StringComparer.Ordinal);
                foreach (Found f in largeUnreached)
                {
                    string key = f.Row.Name + "[" + (f.Row.IsArray ? ((f.Size - 32) / Math.Max(1, f.Row.Shallow)).ToString() : f.Size.ToString()) + "]";
                    if (!groups.TryGetValue(key, out long[] g)) groups[key] = g = new long[2];
                    g[0]++;
                    g[1] += f.Size;
                }

                var rl = new List<TypeRow>(rows.Values);
                rl.Sort((x, y) => (y.HeapSmallBytes - y.SmallBytes).CompareTo(x.HeapSmallBytes - x.SmallBytes));
                var smallTypes = new List<object>();
                for (int i = 0; i < rl.Count && i < 80; i++)
                {
                    TypeRow r = rl[i];
                    if (r.HeapSmallBytes <= r.SmallBytes) break;
                    smallTypes.Add(new object[] { r.Name, r.HeapSmallCount, Math.Round(r.HeapSmallBytes / Mb, 2), r.SmallCount, Math.Round(r.SmallBytes / Mb, 2) });
                }
                rl.Sort((x, y) => y.LargeUnreachedBytes.CompareTo(x.LargeUnreachedBytes));
                var largeTypes = new List<object>();
                for (int i = 0; i < rl.Count && i < 30; i++)
                {
                    TypeRow r = rl[i];
                    if (r.LargeUnreachedBytes == 0) break;
                    largeTypes.Add(new object[] { r.Name, r.LargeUnreachedCount, Math.Round(r.LargeUnreachedBytes / Mb, 2), r.HeapLargeCount, Math.Round(r.HeapLargeBytes / Mb, 2) });
                }
                var uf = new List<KeyValuePair<long, int>>(unknownFirst);
                uf.Sort((x, y) => y.Value.CompareTo(x.Value));
                var unknownWords = new List<object>();
                for (int i = 0; i < uf.Count && i < 12; i++) unknownWords.Add(uf[i].Value + " x 0x" + uf[i].Key.ToString("x"));

                return new Dictionary<string, object>
                {
                    { "ok", true }, { "ms", sw.ElapsedMilliseconds }, { "holderMs", holderMs }, { "hblk", hblk }, { "vtables", vtables.Count },
                    { "chunks", chunkCount }, { "chunkMb", Math.Round(SumChunks(chunks) / Mb, 1) },
                    { "reachedLarge", nLarge }, { "aligned4k", nLarge > 0 ? Math.Round((double)n4 / nLarge, 3) : 0 },
                    { "aligned8k", nLarge > 0 ? Math.Round((double)n8 / nLarge, 3) : 0 },
                    { "largeMb", Math.Round(largeBytes / Mb, 1) }, { "largeReachedMb", Math.Round(largeReachedBytes / Mb, 1) },
                    { "largeUnreachedMb", Math.Round(largeUnreachedBytes / Mb, 1) }, { "largeUnreachedCount", largeUnreached.Count },
                    { "smallFoundMb", Math.Round(smallFound / Mb, 1) }, { "unknownBlocks", unknownBlocks },
                    { "unknownBlocksMb", Math.Round(unknownBlocks * (double)hblk / Mb, 1) }, { "unknownFirstWords", unknownWords },
                    { "unreachedLarge", Top(groups, 60) }, { "unreachedLargeTypes", largeTypes }, { "unreachedSamples", samples },
                    { "smallTypes", smallTypes }, { "holders", Top(holderGroups, 80) },
                };
            }

            private static long SumChunks(int chunks)
            {
                long s = 0;
                for (int c = 0; c < chunks; c++) s += chunkSizes[c];
                return s;
            }

            private static List<object> Top(Dictionary<string, long[]> groups, int max)
            {
                var gl = new List<KeyValuePair<string, long[]>>(groups);
                gl.Sort((x, y) => y.Value[1] != x.Value[1] ? y.Value[1].CompareTo(x.Value[1]) : y.Value[0].CompareTo(x.Value[0]));
                var list = new List<object>();
                for (int i = 0; i < gl.Count && i < max; i++) list.Add(new object[] { gl[i].Value[0], Math.Round(gl[i].Value[1] / 1048576.0, 2), gl[i].Key });
                return list;
            }

            private Dictionary<string, object> Report(long usedBefore, long heapBefore, long usedNow, int statics, int unityObjects, int generics,
                                                      int handleRoots, string handleError, long handleMs, long ms)
            {
                const double Mb = 1048576.0;
                var typeList = new List<TypeRow>(rows.Values);
                typeList.Sort((a, b) => b.Bytes.CompareTo(a.Bytes));
                var types = new List<object>();
                for (int i = 0; i < typeList.Count && i < q.TopTypes; i++)
                {
                    TypeRow r = typeList[i];
                    if (r.Count == 0) break;
                    types.Add(new object[] { r.Name, r.Count, Math.Round(r.Bytes / Mb, 3) });
                }
                // Also by count: many small objects can matter as much (ConfigNode values, boxed structs).
                typeList.Sort((a, b) => b.Count.CompareTo(a.Count));
                var byCount = new List<object>();
                for (int i = 0; i < typeList.Count && i < 60; i++)
                    byCount.Add(new object[] { typeList[i].Name, typeList[i].Count, Math.Round(typeList[i].Bytes / Mb, 3) });

                var rootList = new List<KeyValuePair<string, long[]>>(byRoot);
                rootList.Sort((a, b) => b.Value[1].CompareTo(a.Value[1]));
                var roots = new List<object>();
                for (int i = 0; i < rootList.Count && i < q.TopRoots; i++)
                    roots.Add(new object[] { rootList[i].Key, rootList[i].Value[2], rootList[i].Value[0], Math.Round(rootList[i].Value[1] / Mb, 3) });

                // Large arrays by type and path (an array per body or per trip shows as a count), then the largest single ones.
                var groups = new Dictionary<string, long[]>(StringComparer.Ordinal);
                foreach (object[] b in big)
                {
                    string key = b[0] + "  " + b[3];
                    if (!groups.TryGetValue(key, out long[] g)) groups[key] = g = new long[2];
                    g[0]++;
                    g[1] += (long)b[2];
                }
                var groupList = new List<KeyValuePair<string, long[]>>(groups);
                groupList.Sort((a, b) => b.Value[1].CompareTo(a.Value[1]));
                var bigGroups = new List<object>();
                for (int i = 0; i < groupList.Count && i < q.TopBig; i++)
                    bigGroups.Add(new object[] { groupList[i].Value[0], Math.Round(groupList[i].Value[1] / Mb, 2), groupList[i].Key });
                long bigBytes = 0;
                foreach (object[] b in big) bigBytes += (long)b[2];

                return new Dictionary<string, object>
                {
                    { "ok", true }, { "ms", ms }, { "handleMs", handleMs },
                    { "monoUsedMb", Math.Round(usedBefore / Mb, 1) }, { "monoHeapMb", Math.Round(heapBefore / Mb, 1) },
                    { "monoUsedAfterWalkMb", Math.Round(usedNow / Mb, 1) },
                    { "reachedObjects", objects }, { "reachedMb", Math.Round(bytes / Mb, 1) },
                    { "unreachedMb", Math.Round((usedBefore - bytes) / Mb, 1) },
                    { "bigArrays", big.Count }, { "bigArraysMb", Math.Round(bigBytes / Mb, 1) },
                    { "staticFields", statics }, { "unityObjects", unityObjects }, { "genericTypes", generics },
                    { "handleRoots", handleRoots }, { "handleError", handleError }, { "readErrors", readErrors },
                    { "types", types }, { "typesByCount", byCount }, { "roots", roots }, { "big", bigGroups }, { "heap", heapReport },
                };
            }
        }

        private static long Align8(long n) => (n + 7) & ~7L;

        private static bool IsSystemAssembly(string an) =>
            an == "mscorlib" || an == "netstandard" || an.StartsWith("System", StringComparison.Ordinal) || an.StartsWith("Mono.", StringComparison.Ordinal) ||
            an.StartsWith("Unity.", StringComparison.Ordinal) || an.StartsWith("UnityEngine", StringComparison.Ordinal);

        /// <summary>Fields that can hold references: not primitives, enums, strings' chars, pointers or by-refs.</summary>
        private static bool Followable(Type t) =>
            !(t.IsPrimitive || t.IsEnum || t.IsPointer || t.IsByRef || t == typeof(IntPtr) || t == typeof(UIntPtr) || t.ContainsGenericParameters ||
              t.Name == "TypedReference" || t.Name == "RuntimeArgumentHandle");

        private static string Pretty(Type t)
        {
            if (t.IsArray) return Pretty(t.GetElementType()) + "[" + new string(',', t.GetArrayRank() - 1) + "]";
            if (!t.IsGenericType) return t.FullName ?? t.Name;
            string name = t.FullName ?? t.Name;
            int cut = name.IndexOf('`');
            if (cut >= 0) name = name.Substring(0, cut);
            var args = new List<string>();
            foreach (Type a in t.GetGenericArguments()) args.Add(Pretty(a));
            return name + "<" + string.Join(",", args.ToArray()) + ">";
        }
    }
}
#endif
