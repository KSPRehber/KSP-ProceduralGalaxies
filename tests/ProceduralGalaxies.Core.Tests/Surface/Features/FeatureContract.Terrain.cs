using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Composition;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Surface.State;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface.Features
{
    /// <summary>
    /// The terrain half of the feature contract (surface features W6, plan "Test strategy"): on 20 bodies the feature is
    /// eligible on, its drawn record composes without problems, every raw height stays inside the field's raw bounds over
    /// 100,000 directions and the feature's probes, and a sample allocates nothing. A feature that composes nothing that can
    /// move a height (no height or substrate terms, no site lookups, nothing replaced) is checked over 2,000 directions.
    /// </summary>
    public abstract partial class FeatureContract<T> where T : FeatureDef
    {
        protected const int TerrainBodies = 20, TerrainDirections = 100_000, QuietDirections = 2_000;

        [Fact]
        public void Terrain_ComposesInsideItsBounds_WithoutAllocation()
        {
            FeatureDef d = Def;
            List<(PlanetState State, SurfaceSpec Surface)> bodies = FeatureSurfaces.Eligible(d, TerrainBodies);
            if (ExpectEligibleInSample) Assert.True(bodies.Count == TerrainBodies, d + " is eligible on " + bodies.Count + " mapped bodies of the sample");
            var fail = new string?[bodies.Count];
            Parallel.For(0, bodies.Count, b =>
            {
                var (s, surface) = bodies[b];
                BodyCharacter c = NaturalCharacter(s);
                FeatureRecord r = DrawOn(s, c, d.Info.Signature ? RecordFlags.Signature : RecordFlags.None);
                var field = new TerrainField(FeatureSurfaces.WithRecord(surface, s, d, c, r), Registry);
                fail[b] = TerrainProblem(field, d, s.Id.ToString());
            });
            for (int b = 0; b < fail.Length; b++) Assert.True(fail[b] == null, fail[b]);
        }

        /// <summary>Why <paramref name="field"/> breaks the terrain contract, or null.</summary>
        internal static string? TerrainProblem(TerrainField field, FeatureDef d, string body)
        {
            TerrainPipeline? p = field.Pipeline;
            if (p == null) return d + " on " + body + ": no pipeline";
            if (field.CompositionProblems.Count > 0) return d + " on " + body + ": " + string.Join("; ", field.CompositionProblems);
            if (p.FeatureCount != 1) return d + " on " + body + ": " + p.FeatureCount + " features composed";
            double lo = field.RawMinM, hi = field.RawMaxM;
            if (!(lo <= hi) || double.IsInfinity(lo) || double.IsInfinity(hi)) return d + " on " + body + ": raw bounds " + lo + ".." + hi;
            bool moves = p.HeightCount > 0 || p.SubstrateCount > 0 || p.SitesOf(SiteRole.Provinces) != null || p.SitesOf(SiteRole.Units) != null ||
                         p.SitesOf(SiteRole.Plates) != null || p.ReplacedTerms != Legacy.None;
            int n = moves ? TerrainDirections : QuietDirections;
            var probes = new List<(double X, double Y, double Z)>(field.FeatureProbes());
            for (int i = 0; i < n + probes.Count; i++)
            {
                double x, y, z;
                if (i < n) SurfaceGenerator.FibonacciDirection(i, n, out x, out y, out z);
                else (x, y, z) = probes[i - n];
                double h = field.RawHeightM(x, y, z);
                if (!(h >= lo && h <= hi))
                    return d + " on " + body + ": raw height " + h.ToString("R") + " outside " + lo.ToString("R") + ".." + hi.ToString("R") + " at (" + x + ", " + y + ", " + z +
                           ")" + (i >= n ? " (probe)" : "") + "; " + p;
            }
            // No allocation per sample (the plan's budget). First calls may allocate while the runtime compiles and initialises
            // (tier-0 code, on-stack replacement), so a pass of 2,000 samples must come out at 0 within five passes: an
            // allocation per sample shows in every pass.
            long allocated = -1;
            for (int pass = 0; pass < 5 && allocated != 0; pass++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 2000; i++) Touch(field, i, 2000);
                allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            }
            return allocated == 0 ? null : d + " on " + body + ": " + allocated + " bytes allocated in each of five passes of 2,000 samples";
        }

        private static void Touch(TerrainField f, int i, int n)
        {
            SurfaceGenerator.FibonacciDirection(i, n, out double x, out double y, out double z);
            f.Sample(x, y, z, out GroundMaterial _);
            f.Sample(x, y, z);
            f.Height(x, y, z);
        }
    }
}
