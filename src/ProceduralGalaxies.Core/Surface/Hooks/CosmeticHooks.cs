using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Surface.Features;

namespace ProceduralGalaxies.Core.Surface.Hooks
{
    /// <summary>
    /// A feature's change to the ground map (surface features W7): called for every ground-map sample of a body that holds
    /// the feature, after the terrain field's own colour and material, so it may tint the sample and move material weight
    /// (frost, fines, crust, rock). Cosmetic: heights and biomes are the field's and never change here. Called from the
    /// ground map's worker threads: implementations must be stateless (or immutable) and draw only from their own record.
    /// </summary>
    public interface IGroundTerm
    {
        /// <summary>Adjusts one sample at unit direction (<paramref name="x"/>, <paramref name="y"/>, <paramref name="z"/>).</summary>
        void Apply(double x, double y, double z, ref SurfaceSample sample, ref GroundMaterial material);
    }

    /// <summary>
    /// A feature's change to the body's rock scatter (<see cref="ScatterRules"/>): gets the style so far (null: no rocks)
    /// and returns the style to use. Cosmetic: scatter has no colliders and no golden.
    /// </summary>
    public interface IScatterRule
    {
        ScatterStyle? Apply(ScatterStyle? style, SurfaceSpec spec);
    }

    /// <summary>
    /// A feature's change to what the air shows (<see cref="CloudLook"/>): gets the cloud layer so far (null: none) and
    /// returns the layer to draw. Cosmetic: the stored atmosphere (pressure, temperature, oxygen) never changes here.
    /// </summary>
    public interface IAirContribution
    {
        CloudLook? Apply(CloudLook? clouds, KspBodySpec spec);
    }

    /// <summary>A feature's change to the terrain glow overlay (<see cref="GlowLook"/>): gets the glow so far, returns the glow to draw.</summary>
    public interface IGlowContribution
    {
        GlowLook Apply(GlowLook glow, SurfaceSpec spec);
    }

    /// <summary>
    /// The terrain glow overlay of a body close up (PGGlowMod): whether it glows (today: <see cref="SurfaceSpec.Glows"/>,
    /// lava worlds, the Sulfur style and lava lakes) and in what colour (null: the renderer's lava colour).
    /// </summary>
    public readonly struct GlowLook : IEquatable<GlowLook>
    {
        public GlowLook(bool glows, SurfaceColor? color)
        {
            Glows = glows;
            Color = color;
        }

        public bool Glows { get; }
        /// <summary>The overlay colour, or null for the renderer's own lava colour.</summary>
        public SurfaceColor? Color { get; }

        /// <summary>Today's glow of <paramref name="spec"/>, then the hooks of its features (none before version 5).</summary>
        public static GlowLook For(SurfaceSpec spec)
        {
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            return For(spec, CosmeticHooks.For(spec));
        }

        /// <summary>The same with <paramref name="hooks"/>' glow contributions (tests and tools resolve them from stub registries).</summary>
        public static GlowLook For(SurfaceSpec spec, CosmeticHooks hooks)
        {
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            if (hooks == null) throw new ArgumentNullException(nameof(hooks));
            return hooks.Glow(new GlowLook(spec.Glows, null), spec);
        }

        public bool Equals(GlowLook other) => Glows == other.Glows && Nullable.Equals(Color, other.Color);
        public override bool Equals(object? obj) => obj is GlowLook g && Equals(g);
        public override int GetHashCode() => Glows ? 1 : 0;
    }

    /// <summary>
    /// Where a feature hands in its cosmetic hooks (<see cref="FeatureDef.Cosmetics"/>): one context per body, filled in
    /// registry order (stage, then SF number).
    /// </summary>
    public sealed class CosmeticContext
    {
        private List<IGroundTerm>? _ground;
        private List<IScatterRule>? _scatter;
        private List<IAirContribution>? _air;
        private List<IGlowContribution>? _glow;

        internal CosmeticContext(SurfaceSpec spec) => Spec = spec;

        /// <summary>The body's stored surface (version 5 or later).</summary>
        public SurfaceSpec Spec { get; }

        public void Add(IGroundTerm term) => (_ground ??= new List<IGroundTerm>()).Add(term ?? throw new ArgumentNullException(nameof(term)));
        public void Add(IScatterRule rule) => (_scatter ??= new List<IScatterRule>()).Add(rule ?? throw new ArgumentNullException(nameof(rule)));
        public void Add(IAirContribution air) => (_air ??= new List<IAirContribution>()).Add(air ?? throw new ArgumentNullException(nameof(air)));
        public void Add(IGlowContribution glow) => (_glow ??= new List<IGlowContribution>()).Add(glow ?? throw new ArgumentNullException(nameof(glow)));

        internal bool Any => _ground != null || _scatter != null || _air != null || _glow != null;

        internal CosmeticHooks Build() => Any
            ? new CosmeticHooks(Array(_ground), Array(_scatter), Array(_air), Array(_glow))
            : CosmeticHooks.None;

        private static T[] Array<T>(List<T>? list) => list == null ? System.Array.Empty<T>() : list.ToArray();
    }

    /// <summary>
    /// The cosmetic hooks of one body (surface features W7): the ground-map terms, scatter rules, air contributions and glow
    /// contributions its selected features hand in (<see cref="FeatureDef.Cosmetics"/>). The ground map, the cloud look, the
    /// scatter rules and the glow overlay ask for them and apply them after their own result; with no hooks (every body
    /// before surface version 5, and every body while the registry holds no feature that adds one) they return their own
    /// result unchanged, so the wiring changes no output. Hooks never change heights, biomes or anything a save reads.
    /// </summary>
    public sealed class CosmeticHooks
    {
        // Holds only non-empty resolutions (For never stores None, the common case: every body before version 5, and every
        // body while the Core registry holds no feature with cosmetic hooks), so the table stays empty until a feature adds one.
        // M1-VERIFY: Unity 2019.4's Mono (KSP 1.12) runs the Boehm collector, and stock Mono 6.12 on Boehm keeps
        // ConditionalWeakTable keys alive (the W7 review measured 20,000 64 KB keys kept, 1,329 MB; sgen kept none). If Unity's
        // fork does the same, every spec cached here lives for the session: before a feature hands in cosmetic hooks, move this
        // cache to a lazily set field on SurfaceSpec (shared-file request of surface features W7) or clear it on system switch.
        private static readonly ConditionalWeakTable<SurfaceSpec, CosmeticHooks> DefaultCache = new ConditionalWeakTable<SurfaceSpec, CosmeticHooks>();

        /// <summary>No hooks.</summary>
        public static CosmeticHooks None { get; } = new CosmeticHooks(System.Array.Empty<IGroundTerm>(), System.Array.Empty<IScatterRule>(),
            System.Array.Empty<IAirContribution>(), System.Array.Empty<IGlowContribution>());

        internal CosmeticHooks(IGroundTerm[] ground, IScatterRule[] scatter, IAirContribution[] air, IGlowContribution[] glow)
        {
            GroundTerms = ground;
            ScatterRules = scatter;
            AirContributions = air;
            GlowContributions = glow;
        }

        public IReadOnlyList<IGroundTerm> GroundTerms { get; }
        public IReadOnlyList<IScatterRule> ScatterRules { get; }
        public IReadOnlyList<IAirContribution> AirContributions { get; }
        public IReadOnlyList<IGlowContribution> GlowContributions { get; }

        public bool IsEmpty => GroundTerms.Count == 0 && ScatterRules.Count == 0 && AirContributions.Count == 0 && GlowContributions.Count == 0;

        /// <summary>
        /// Problems met while resolving (a feature that threw in <see cref="FeatureDef.Cosmetics"/> adds nothing; a body never
        /// fails to draw because of one feature). Empty for <see cref="None"/>.
        /// </summary>
        public IReadOnlyList<string> Problems { get; private set; } = System.Array.Empty<string>();

        /// <summary>
        /// The hooks of <paramref name="spec"/> with the Core registry (<see cref="FeatureRegistry.Default"/>): non-empty hooks
        /// are cached per spec; <see cref="None"/> is never cached (resolving it again walks the registry and stores nothing).
        /// </summary>
        public static CosmeticHooks For(SurfaceSpec? spec)
        {
            if (spec == null || spec.Version < FeatureSet.FirstVersion || spec.FeatureSet.Records.Count == 0) return None;
            if (DefaultCache.TryGetValue(spec, out CosmeticHooks? cached)) return cached;
            CosmeticHooks hooks = Resolve(spec, FeatureRegistry.Default);
            if (ReferenceEquals(hooks, None)) return hooks;
            return DefaultCache.GetValue(spec, _ => hooks); // a racing thread's equal resolution may win; either is the body's
        }

        /// <summary>Whether <see cref="For"/> holds <paramref name="spec"/>'s hooks in its cache (tests).</summary>
        internal static bool IsCached(SurfaceSpec spec) => DefaultCache.TryGetValue(spec, out _);

        /// <summary>The hooks of <paramref name="spec"/> with <paramref name="registry"/> (tests and tools pass stub registries); not cached.</summary>
        public static CosmeticHooks Resolve(SurfaceSpec spec, FeatureRegistry registry)
        {
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            if (registry == null) throw new ArgumentNullException(nameof(registry));
            if (spec.Version < FeatureSet.FirstVersion) return None;
            FeatureSet set = spec.FeatureSet;
            if (set.Records.Count == 0) return None;
            var context = new CosmeticContext(spec);
            List<string>? problems = null;
            foreach (FeatureDef def in registry.Features) // stage, then SF number, as the terrain pipeline composes
            {
                FeatureRecord? r = set.Find(def.Number);
                if (r == null || def.Info.Since > spec.Version) continue;
                try
                {
                    def.Cosmetics(r, context);
                }
                catch (Exception e) when (!(e is OutOfMemoryException))
                {
                    (problems ??= new List<string>()).Add(def + " failed to add its cosmetic hooks: " + e.GetType().Name + ": " + e.Message);
                }
            }
            CosmeticHooks hooks = context.Build();
            if (problems == null) return hooks;
            if (ReferenceEquals(hooks, None)) hooks = new CosmeticHooks(System.Array.Empty<IGroundTerm>(), System.Array.Empty<IScatterRule>(),
                System.Array.Empty<IAirContribution>(), System.Array.Empty<IGlowContribution>());
            hooks.Problems = problems.AsReadOnly();
            return hooks;
        }

        /// <summary>The ground terms as an array for the ground map's inner loop, or null when there are none.</summary>
        internal IGroundTerm[]? GroundOrNull => GroundTerms.Count == 0 ? null : (IGroundTerm[])GroundTerms;

        /// <summary>Applies the ground terms to one sample, in order.</summary>
        public void Ground(double x, double y, double z, ref SurfaceSample sample, ref GroundMaterial material)
        {
            for (int i = 0; i < GroundTerms.Count; i++) GroundTerms[i].Apply(x, y, z, ref sample, ref material);
        }

        /// <summary><paramref name="style"/> through the scatter rules, in order (unchanged without any).</summary>
        public ScatterStyle? Scatter(ScatterStyle? style, SurfaceSpec spec)
        {
            for (int i = 0; i < ScatterRules.Count; i++) style = ScatterRules[i].Apply(style, spec);
            return style;
        }

        /// <summary><paramref name="clouds"/> through the air contributions, in order (unchanged without any).</summary>
        public CloudLook? Air(CloudLook? clouds, KspBodySpec spec)
        {
            for (int i = 0; i < AirContributions.Count; i++) clouds = AirContributions[i].Apply(clouds, spec);
            return clouds;
        }

        /// <summary><paramref name="glow"/> through the glow contributions, in order (unchanged without any).</summary>
        public GlowLook Glow(GlowLook glow, SurfaceSpec spec)
        {
            for (int i = 0; i < GlowContributions.Count; i++) glow = GlowContributions[i].Apply(glow, spec);
            return glow;
        }
    }
}
