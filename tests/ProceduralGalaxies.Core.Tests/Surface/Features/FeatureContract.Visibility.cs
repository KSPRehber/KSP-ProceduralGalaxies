using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Composition;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Surface.Variety;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface.Features
{
    /// <summary>
    /// The feature contract's visibility part (surface features W8; research 30 §8.5: a flag of the L3-v5 key counts "only
    /// when the feature passes a visibility threshold seen from orbit"): a signature that shows in the ground (height,
    /// colour, glow or a liquid) changes at least <see cref="LookKeyV5.SignatureMinSphereShare"/> of the sphere visibly
    /// (<see cref="LookKeyV5.ChangedShare"/>) on each of the sampled eligible bodies (<see cref="VisibilityBodies"/>, one
    /// parameter draw each). It is a sample, not a proof for every body: a feature whose size is drawn from a wide range
    /// should keep its smallest draw above the threshold by construction. A signature that also shows in the air is held to
    /// the same on the sampled bodies whose ground is seen (today's clouds do not hide it): on a hidden body the key counts
    /// it through the air, which wave 3 measures.
    /// </summary>
    public abstract partial class FeatureContract<T>
    {
        protected const int VisibilityBodies = 5, VisibilityDirections = 20_000;

        /// <summary>
        /// Whether the visibility fact applies (<see cref="FeatureVisibility.GroundProofApplies"/>): real signature features
        /// with a ground channel, with or without the air. The selection stubs paint nothing; a stub that paints may opt in
        /// to show the check.
        /// </summary>
        protected virtual bool ExpectVisibleFromOrbit => FeatureVisibility.GroundProofApplies(Declaration);

        [Fact]
        public void Signature_VisibleFromOrbit()
        {
            if (!ExpectVisibleFromOrbit) return;
            FeatureDef d = Def;
            List<(PlanetState State, SurfaceSpec Surface)> bodies = FeatureSurfaces.Eligible(d, VisibilityBodies);
            if (ExpectEligibleInSample) Assert.True(bodies.Count > 0, d + " is eligible on no mapped body of the sample");
            if ((d.Info.Channels & Channels.Air) != 0) bodies = bodies.Where(b => !FeatureVisibility.HiddenFromOrbit(b.State)).ToList();
            var share = new double[bodies.Count];
            Parallel.For(0, bodies.Count, b =>
            {
                var (s, surface) = bodies[b];
                BodyCharacter c = NaturalCharacter(s);
                FeatureRecord r = DrawOn(s, c, RecordFlags.Signature);
                SurfaceSpec with = FeatureSurfaces.WithRecord(surface, s, d, c, r);
                SurfaceSpec without = PipelineSpecs.WithVersion(surface, with.Version, new FeatureSet(c, Array.Empty<FeatureRecord>()));
                share[b] = LookKeyV5.ChangedShare(new TerrainField(with, Registry), new TerrainField(without, Registry), surface.RadiusM, VisibilityDirections);
            });
            for (int b = 0; b < bodies.Count; b++)
                Assert.True(share[b] >= LookKeyV5.SignatureMinSphereShare,
                    d + " on " + bodies[b].State.Id + " changes " + share[b] + " of the sphere visibly, under " + LookKeyV5.SignatureMinSphereShare +
                    ": too small to count as a signature from orbit");
        }
    }

    /// <summary>The visibility part's helpers: which declarations it applies to, and whether a sampled body's ground is seen.</summary>
    internal static class FeatureVisibility
    {
        /// <summary>The channels seen on the ground from orbit.</summary>
        public const Channels Ground = Channels.Height | Channels.Colour | Channels.Glow | Channels.Liquid;

        private static readonly KspMapper Mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default, appearance: true);
        private static readonly Dictionary<Vbid, bool> Hidden = new Dictionary<Vbid, bool>();

        /// <summary>Real (not stub) signature features with a ground channel, whether or not they also show in the air.</summary>
        public static bool GroundProofApplies(FeatureAttribute a) =>
            a.Signature && a.Number < FeatureAttribute.FirstStubNumber && (a.Channels & Ground) != 0;

        /// <summary>
        /// Whether today's clouds hide the ground of sampled body <paramref name="s"/> (<see cref="LookKeyV5.Hidden"/> of its
        /// mapped body's <see cref="CloudLook"/>, as the L3-v5 key reads it); false for a body the pool leaves out. Each
        /// system is mapped once.
        /// </summary>
        public static bool HiddenFromOrbit(PlanetState s)
        {
            lock (Hidden)
            {
                if (Hidden.TryGetValue(s.Id, out bool known)) return known;
                foreach (SystemState sys in FeatureSample.Systems)
                {
                    if (sys.For(s.Id) == null) continue;
                    foreach (KspBodySpec b in Mapper.Map(sys.System).Bodies)
                        if (b.HasSolidSurface) Hidden[b.Id] = LookKeyV5.Hidden(CloudLook.For(b));
                    break;
                }
                if (!Hidden.ContainsKey(s.Id)) Hidden[s.Id] = false;
                return Hidden[s.Id];
            }
        }
    }
}
