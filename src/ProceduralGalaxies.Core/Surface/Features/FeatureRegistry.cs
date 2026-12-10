using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using ProceduralGalaxies.Core.Determinism;

namespace ProceduralGalaxies.Core.Surface.Features
{
    /// <summary>
    /// Every registered feature (plan SFD3): collected by reflection from the classes that derive from
    /// <see cref="FeatureDef"/> and carry a <see cref="FeatureAttribute"/>, then <b>sorted by declared stage and SF number</b>,
    /// never by discovery order (reflection order is unspecified and differs between runtimes). Exclusions are made
    /// symmetric. The registry is immutable and safe to share across threads.
    /// <para><see cref="Default"/> holds the Core assembly's features (none in wave 0). Tests and tools build their own
    /// registries from stub types (<see cref="Build"/>); SF numbers 900-999 are reserved for stubs and refused in Core.</para>
    /// </summary>
    public sealed class FeatureRegistry
    {
        private static readonly Lazy<FeatureRegistry> DefaultRegistry =
            new Lazy<FeatureRegistry>(() => Build(Discover(typeof(FeatureDef).Assembly), allowStubs: false));

        private readonly FeatureDef[] _features;
        private readonly int[] _indexOf;          // SF number -> index in _features, -1 when absent
        private readonly int[][] _excludes;       // per index: SF numbers, sorted, symmetric
        private readonly int[][] _requires;       // per index: SF numbers, sorted
        private readonly bool[] _excludedPairs;   // index × index

        private FeatureRegistry(FeatureDef[] features, int[][] excludes, int[][] requires)
        {
            _features = features;
            _excludes = excludes;
            _requires = requires;
            _indexOf = new int[FeatureAttribute.MaxStubNumber + 1];
            for (int i = 0; i < _indexOf.Length; i++) _indexOf[i] = -1;
            for (int i = 0; i < features.Length; i++) _indexOf[features[i].Number] = i;
            int n = features.Length;
            _excludedPairs = new bool[n * n];
            for (int i = 0; i < n; i++)
                foreach (int other in excludes[i])
                {
                    int j = _indexOf[other];
                    if (j >= 0) _excludedPairs[i * n + j] = _excludedPairs[j * n + i] = true;
                }
        }

        /// <summary>The Core assembly's features, discovered once.</summary>
        public static FeatureRegistry Default => DefaultRegistry.Value;

        /// <summary>No features.</summary>
        public static FeatureRegistry Empty { get; } = Build(Array.Empty<Type>());

        /// <summary>The features, sorted by stage, then SF number.</summary>
        public IReadOnlyList<FeatureDef> Features => _features;

        public int Count => _features.Length;

        /// <summary>The index of feature <paramref name="number"/> in <see cref="Features"/>, or -1.</summary>
        public int IndexOf(int number) => number >= 0 && number < _indexOf.Length ? _indexOf[number] : -1;

        /// <summary>The feature with SF number <paramref name="number"/>, or null.</summary>
        public FeatureDef? Find(int number)
        {
            int i = IndexOf(number);
            return i < 0 ? null : _features[i];
        }

        /// <summary>The name of feature <paramref name="number"/>, or null (save comments, previews).</summary>
        public string? NameOf(int number) => Find(number)?.Info.Name;

        /// <summary>The SF numbers feature <paramref name="index"/> cannot share a body with (symmetric), sorted.</summary>
        public IReadOnlyList<int> ExcludesOf(int index) => _excludes[index];

        /// <summary>The SF numbers of which feature <paramref name="index"/> needs at least one, sorted.</summary>
        public IReadOnlyList<int> RequiresOf(int index) => _requires[index];

        /// <summary>True when the registered features at indices <paramref name="a"/> and <paramref name="b"/> exclude each other.</summary>
        public bool Excluded(int a, int b) => _excludedPairs[a * _features.Length + b];

        /// <summary>Concrete <see cref="FeatureDef"/> classes of <paramref name="assembly"/> (any order: <see cref="Build"/> sorts).</summary>
        public static List<Type> Discover(Assembly assembly)
        {
            if (assembly == null) throw new ArgumentNullException(nameof(assembly));
            Type?[] types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException e)
            {
                types = e.Types;
            }
            var list = new List<Type>();
            foreach (Type? t in types)
                if (t != null && !t.IsAbstract && typeof(FeatureDef).IsAssignableFrom(t)) list.Add(t);
            return list;
        }

        /// <summary>
        /// A registry of <paramref name="types"/>, in any order: each must be a concrete <see cref="FeatureDef"/> with one
        /// <see cref="FeatureAttribute"/> and a parameterless constructor. Throws on an invalid or duplicate declaration, so a
        /// broken feature fails the build's tests, not a player's load. <paramref name="allowStubs"/> admits SF 900-999.
        /// </summary>
        public static FeatureRegistry Build(IEnumerable<Type> types, bool allowStubs = true)
        {
            if (types == null) throw new ArgumentNullException(nameof(types));
            var defs = new List<FeatureDef>();
            foreach (Type t in types)
            {
                if (t == null) throw new ArgumentException("null type");
                if (t.IsAbstract || !typeof(FeatureDef).IsAssignableFrom(t)) throw new ArgumentException(t.FullName + " is not a concrete FeatureDef.");
                object[] attrs = t.GetCustomAttributes(typeof(FeatureAttribute), false);
                if (attrs.Length != 1) throw new ArgumentException(t.FullName + " needs exactly one [Feature] attribute.");
                var info = (FeatureAttribute)attrs[0];
                string? problem = Problem(info, allowStubs);
                if (problem != null) throw new ArgumentException(t.FullName + " (SF-" + info.Number.ToString(CultureInfo.InvariantCulture) + "): " + problem);
                FeatureDef def;
                try
                {
                    def = (FeatureDef)Activator.CreateInstance(t, nonPublic: true)!;
                }
                catch (MissingMethodException)
                {
                    throw new ArgumentException(t.FullName + " needs a parameterless constructor.");
                }
                def.Bind(info);
                defs.Add(def);
            }

            // Sorted by stage, then number: a total order, since numbers are unique (checked next).
            defs.Sort((a, b) =>
            {
                int c = a.Info.Stage.CompareTo(b.Info.Stage);
                return c != 0 ? c : a.Number.CompareTo(b.Number);
            });
            var seen = new Dictionary<int, FeatureDef>();
            foreach (FeatureDef d in defs)
            {
                if (seen.TryGetValue(d.Number, out FeatureDef? other))
                    throw new ArgumentException("SF-" + d.Number.ToString(CultureInfo.InvariantCulture) + " is declared twice: " + other.GetType().FullName + " and " + d.GetType().FullName);
                seen.Add(d.Number, d);
            }

            int n = defs.Count;
            var excludes = new List<int>[n];
            var requires = new int[n][];
            for (int i = 0; i < n; i++) excludes[i] = new List<int>();
            for (int i = 0; i < n; i++)
            {
                FeatureDef d = defs[i];
                foreach (int x in Numbers(d, d.Excludes, "Excludes"))
                {
                    Add(excludes[i], x);
                    foreach (FeatureDef o in defs)
                        if (o.Number == x) Add(excludes[defs.IndexOf(o)], d.Number);
                }
                var req = new List<int>();
                foreach (int x in Numbers(d, d.Requires, "Requires")) Add(req, x);
                requires[i] = Sorted(req);
            }
            var ex = new int[n][];
            for (int i = 0; i < n; i++)
            {
                ex[i] = Sorted(excludes[i]);
                foreach (int x in requires[i])
                    if (Array.BinarySearch(ex[i], x) >= 0)
                        throw new ArgumentException(defs[i] + " both requires and excludes SF-" + x.ToString(CultureInfo.InvariantCulture));
            }
            return new FeatureRegistry(defs.ToArray(), ex, requires);
        }

        /// <summary>Why a declaration is invalid, or null.</summary>
        public static string? Problem(FeatureAttribute a, bool allowStubs)
        {
            if (a == null) return "no attribute";
            bool stub = a.Number >= FeatureAttribute.FirstStubNumber && a.Number <= FeatureAttribute.MaxStubNumber;
            if (a.Number < FeatureAttribute.MinNumber || a.Number > FeatureAttribute.MaxStubNumber || (stub && !allowStubs))
                return "SF number out of range (" + FeatureAttribute.MinNumber + "-" + FeatureAttribute.MaxNumber + (allowStubs ? ", stubs 900-999" : "") + ")";
            if (string.IsNullOrEmpty(a.Name) || a.Name.Trim().Length != a.Name.Length) return "name";
            foreach (char ch in a.Name)
                if (ch == ',' || ch == '"' || ch == '{' || ch == '}' || ch == '/' || ch < ' ') return "name holds '" + ch + "'";
            if (a.Since < FeatureSet.FirstVersion) return "Since below " + FeatureSet.FirstVersion + " (versions 1-4 never hold features)";
            if (!Enum.IsDefined(typeof(Stage), a.Stage)) return "stage";
            if (!Enum.IsDefined(typeof(Band), a.Band)) return "band";
            if (!Enum.IsDefined(typeof(Role), a.Role)) return "role";
            if (!Enum.IsDefined(typeof(Tier), a.Tier)) return "tier";
            if (!Enum.IsDefined(typeof(CostClass), a.Cost)) return "cost";
            if (((uint)a.Channels & ~0x1FFu) != 0) return "channels";
            if (((uint)a.Themes & ~((uint)Theme.Palimpsest * 2 - 1)) != 0) return "themes";
            if (((uint)a.Replaces & ~((uint)Legacy.PolarCaps * 2 - 1)) != 0) return "replaces";
            if (a.Role == Role.Default && a.Signature) return "a regime default cannot be a signature";
            return null;
        }

        private static IEnumerable<int> Numbers(FeatureDef d, IReadOnlyList<int>? list, string what)
        {
            if (list == null) yield break;
            foreach (int x in list)
            {
                if (x == d.Number) throw new ArgumentException(d + " " + what + " itself.");
                if (x < FeatureAttribute.MinNumber || x > FeatureAttribute.MaxStubNumber) throw new ArgumentException(d + " " + what + " SF-" + x.ToString(CultureInfo.InvariantCulture) + ", out of range.");
                yield return x;
            }
        }

        private static void Add(List<int> list, int x)
        {
            if (!list.Contains(x)) list.Add(x);
        }

        private static int[] Sorted(List<int> list)
        {
            int[] a = list.ToArray();
            Array.Sort(a);
            return a;
        }

        /// <summary>A 64-bit digest of every declaration in registry order (the manifest's summary line).</summary>
        public ulong Digest()
        {
            ulong h = 0x5245_4749_5354_5259UL; // "REGISTRY"
            for (int i = 0; i < _features.Length; i++)
            {
                FeatureAttribute a = _features[i].Info;
                h = AddressHash.Combine(h, (ulong)a.Number);
                h = AddressHash.Combine(h, (ulong)(uint)a.Since | (ulong)a.Stage << 16 | (ulong)a.Band << 24 | (ulong)a.Role << 32 | (ulong)a.Tier << 40 |
                                           (ulong)a.Cost << 48 | (a.Signature ? 1UL << 56 : 0));
                h = AddressHash.Combine(h, (ulong)a.Channels | (ulong)a.Themes << 16);
                h = AddressHash.Combine(h, (ulong)a.Replaces);
                foreach (char c in a.Name) h = AddressHash.Combine(h, c);
                foreach (int x in _excludes[i]) h = AddressHash.Combine(h, 0x10000UL | (ulong)x);
                foreach (int x in _requires[i]) h = AddressHash.Combine(h, 0x20000UL | (ulong)x);
            }
            return h;
        }
    }
}
