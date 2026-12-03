using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Systems;
using Xunit;
using Xunit.Abstractions;

namespace ProceduralGalaxies.Core.Tests.Systems
{
    /// <summary>P5 step 7: rings through the mapper (edges, clearances, hot Jupiters) and their looks.</summary>
    public class RingTests
    {
        private readonly ITestOutputHelper _out;
        public RingTests(ITestOutputHelper output) => _out = output;

        /// <summary>Systems with at least one ringed planet, with their mapping, generated once.</summary>
        private static readonly Lazy<List<(StarSystemData Sys, MaterializeSpec Spec)>> Ringed = new Lazy<List<(StarSystemData, MaterializeSpec)>>(() =>
        {
            var list = new List<(StarSystemData, MaterializeSpec)>();
            var gen = new SystemGenerator(GalaxyParameters.Default);
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default);
            foreach (ulong seed in new[] { 0x92678FBC1719A9CBUL, 0xDEADBEEFUL })
                foreach (var sector in new[] { new SectorCoord(420, 0, 0), new SectorCoord(100, -50, 3), new SectorCoord(30, 20, 0) })
                {
                    var stars = new SectorGenerator(seed, GalaxyParameters.Default);
                    int n = Math.Min(400, stars.StarCount(sector));
                    for (int i = 0; i < n; i++)
                    {
                        StarSystemData sys = gen.Generate(stars.GenerateStar(sector, i));
                        if (sys.Planets.Any(p => p.Rings != null)) list.Add((sys, mapper.Map(sys)));
                    }
                }
            return list;
        });

        [Fact]
        public void MappedRings_KeepClearOfTheAtmosphereAndTheMoons()
        {
            int generated = 0, mapped = 0, hot = 0, squeezed = 0, adjusted = 0;
            var styles = new Dictionary<RingStyle, int>();
            foreach (var (sys, spec) in Ringed.Value)
            {
                Assert.DoesNotContain(spec.Issues, i => i.Severity == IssueSeverity.Invalid);
                foreach (BodyData p in sys.Planets.Where(p => p.Rings != null))
                {
                    generated++;
                    KspBodySpec? b = spec.Bodies.FirstOrDefault(x => x.Id.Equals(p.Id));
                    bool droppedRing = spec.Issues.Any(i => i.Id.Equals(p.Id) && i.Severity == IssueSeverity.Dropped && i.Message.StartsWith("Rings left out"));
                    if (p.Kind == BodyKind.HotJupiter)
                    {
                        hot++;
                        if (b != null) Assert.True(droppedRing, "a hot Jupiter's rings were not reported");
                        if (b != null) Assert.Null(b.Appearance?.Ring);
                        continue;
                    }
                    if (b == null) continue; // the planet itself did not fit
                    RingLook? ring = b.Appearance?.Ring;
                    if (ring == null)
                    {
                        Assert.True(droppedRing, p.Id + ": rings vanished without an issue");
                        squeezed++;
                        continue;
                    }
                    mapped++;
                    styles[ring.Style] = styles.TryGetValue(ring.Style, out int c) ? c + 1 : 1;
                    double atm = b.Atmosphere?.DepthM ?? 0;
                    Assert.True(ring.InnerRadiusM >= b.RadiusM + atm + KspMapper.RingAtmosphereClearance * b.RadiusM - 1e-6);
                    Assert.True(ring.OuterRadiusM >= ring.InnerRadiusM * KspMapper.MinRingWidthRatio - 1e-6);
                    foreach (KspBodySpec m in spec.Bodies.Where(m => m.Parent != null && m.Parent.Equals(p.Id)))
                        Assert.True(ring.OuterRadiusM < m.Orbit!.PeriapsisM - m.SphereOfInfluenceM, p.Id + ": ring reaches " + m.Id);
                    bool moved = spec.Issues.Any(i => i.Id.Equals(p.Id) && i.Message.StartsWith("Ring "));
                    if (moved) adjusted++;
                    else
                    {
                        // Untouched edges keep their place in planet radii, as the moons do.
                        Assert.Equal(p.Rings!.InnerRadiusM / p.RadiusM, ring.InnerRadiusM / b.RadiusM, 9);
                        Assert.Equal(p.Rings.OuterRadiusM / p.RadiusM, ring.OuterRadiusM / b.RadiusM, 9);
                    }
                    Assert.True(ring.Opacity > 0 && ring.Opacity <= 1);
                }
            }
            _out.WriteLine($"{Ringed.Value.Count} systems: {generated} ringed planets generated, {mapped} mapped ({adjusted} adjusted), " +
                           $"{hot} hot Jupiters, {squeezed} with no room; styles " + string.Join(", ", styles.Select(kv => kv.Key + " " + kv.Value)));
            Assert.True(mapped > 50, "mapped rings " + mapped);
            Assert.True(styles.Count == 3, "every ring style shows up");
        }

        [Fact]
        public void RingStyle_FollowsTemperatureAndKind()
        {
            foreach (var (sys, spec) in Ringed.Value)
                foreach (KspBodySpec b in spec.Bodies.Where(b => b.Appearance?.Ring != null))
                {
                    BodyData p = sys.Planets.First(x => x.Id.Equals(b.Id));
                    RingStyle expected = p.EquilibriumTempK >= RingLook.IceBelowK ? RingStyle.Dusty
                        : p.Kind == BodyKind.IceGiant ? RingStyle.Ringlets : RingStyle.Bands;
                    Assert.Equal(expected, b.Appearance!.Ring!.Style);
                }
        }

        [Fact]
        public void Profile_IsDeterministic_SoftEdged_AndPeaksAtTheOpacity()
        {
            int checkedRings = 0;
            foreach (var (_, spec) in Ringed.Value)
                foreach (KspBodySpec b in spec.Bodies.Where(b => b.Appearance?.Ring != null))
                {
                    RingLook ring = b.Appearance!.Ring!;
                    byte[] a = ring.Profile(), again = ring.Profile();
                    Assert.Equal(RingLook.ProfileSamples * 4, a.Length);
                    Assert.Equal(a, again);
                    int n = RingLook.ProfileSamples;
                    Assert.True(a[3] < 40 && a[4 * (n - 1) + 3] < 40, "hard edge");
                    int peak = 0;
                    for (int i = 0; i < n; i++) peak = Math.Max(peak, a[4 * i + 3]);
                    Assert.True(peak <= Math.Round(ring.Opacity * 255) + 1, "peak " + peak + " above the opacity " + ring.Opacity);
                    if (peak < 0.5 * ring.Opacity * 255)
                    {
                        var sb = new System.Text.StringBuilder();
                        for (int i = 0; i < n; i += 8) sb.Append(a[4 * i + 3]).Append(' ');
                        _out.WriteLine(ring.Style + " " + b.Id + " peak " + peak + ": " + sb);
                    }
                    Assert.True(peak >= 0.5 * ring.Opacity * 255, "peak " + peak + " far below the opacity " + ring.Opacity);
                    checkedRings++;
                }
            Assert.True(checkedRings > 50);
        }

        [Fact]
        public void MapperWithoutAppearance_AddsNoRings()
        {
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default, appearance: false);
            foreach (var (sys, _) in Ringed.Value.Take(30))
                Assert.DoesNotContain(mapper.Map(sys).Bodies, b => b.Appearance?.Ring != null);
        }
    }
}
