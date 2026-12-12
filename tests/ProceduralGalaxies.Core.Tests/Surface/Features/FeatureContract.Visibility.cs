using System;
using System.Collections.Generic;
using System.Threading.Tasks;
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
    /// (<see cref="LookKeyV5.ChangedShare"/>) on every body it is drawn on, so the key never counts a signature nobody sees.
    /// </summary>
    public abstract partial class FeatureContract<T>
    {
        protected const int VisibilityBodies = 5, VisibilityDirections = 20_000;

        /// <summary>
        /// Whether the visibility fact applies: real signature features that show in the ground. The selection stubs paint
        /// nothing; a stub that paints may opt in to prove the check.
        /// </summary>
        protected virtual bool ExpectVisibleFromOrbit
        {
            get
            {
                FeatureAttribute a = Declaration;
                const Channels Ground = Channels.Height | Channels.Colour | Channels.Glow | Channels.Liquid;
                return a.Signature && a.Number < FeatureAttribute.FirstStubNumber && (a.Channels & Ground) != 0 && (a.Channels & Channels.Air) == 0;
            }
        }

        [Fact]
        public void Signature_VisibleFromOrbit()
        {
            if (!ExpectVisibleFromOrbit) return;
            FeatureDef d = Def;
            List<(PlanetState State, SurfaceSpec Surface)> bodies = FeatureSurfaces.Eligible(d, VisibilityBodies);
            if (ExpectEligibleInSample) Assert.True(bodies.Count > 0, d + " is eligible on no mapped body of the sample");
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
}
