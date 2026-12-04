using System.Linq;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Systems;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface
{
    public class DustySkyTests
    {
        [Fact]
        public void RustAndSandWorlds_HaveWarmSkies_GreyAndVersion1WorldsKeepTheGasColour()
        {
            var stars = new SectorGenerator(0x92678FBC1719A9CBUL, GalaxyParameters.Default);
            var systems = new SystemGenerator(GalaxyParameters.Default);
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default);
            var old = new KspMapper(ScaleProfile.Stock, PoolLimits.Default, surfaceVersion: 1);
            var sector = new SectorCoord(420, 0, 0);
            int dusty = 0;
            for (int i = 0; i < 200; i++)
            {
                StarSystemData sys = systems.Generate(stars.GenerateStar(sector, i));
                var byId = new Dictionary<string, BodyData>();
                foreach (BodyData p in sys.Planets) { byId[p.Id.ToString()] = p; foreach (BodyData m in p.Moons) byId[m.Id.ToString()] = m; }
                var v1 = new Dictionary<string, AtmosphereLook?>();
                foreach (KspBodySpec k in old.Map(sys).Bodies) v1[k.Id.ToString()] = k.Appearance?.Atmosphere;
                foreach (KspBodySpec k in mapper.Map(sys).Bodies)
                {
                    AtmosphereLook? sky = k.Appearance?.Atmosphere;
                    SurfaceSpec? s = k.Appearance?.Surface;
                    if (sky == null || s == null || !byId.TryGetValue(k.Id.ToString(), out BodyData? b) || b.Atmosphere!.HasOxygen) continue;
                    bool rust = s.Style == SurfaceStyle.IronRed || s.Style == SurfaceStyle.Desert;
                    if (rust && (b.Kind == BodyKind.Rocky || b.Kind == BodyKind.Moon))
                    {
                        // No blue tint: warm, or at most a faint cool white under very thick air.
                        Assert.True(sky.SkyColor.B - sky.SkyColor.R < 0.05, k.DisplayName + " (" + s.Style + ") has a blue sky");
                        dusty++;
                    }
                    if (s.Style == SurfaceStyle.Classic || b.Kind == BodyKind.Ice || b.Kind == BodyKind.Ocean)
                    {
                        // Grey ground and other kinds: the sky is as before; version 1 surfaces never take dust.
                        AtmosphereLook? before = v1[k.Id.ToString()];
                        if (b.Kind != BodyKind.Rocky && b.Kind != BodyKind.Moon) Assert.Equal(before!.SkyColor, sky.SkyColor);
                    }
                    Assert.Equal(AtmosphereLook.WaveLength(sky.SkyColor.R), sky.WaveLengthR);
                }
                foreach (KspBodySpec k in old.Map(sys).Bodies)
                {
                    SurfaceSpec? s = k.Appearance?.Surface;
                    if (s != null) Assert.Equal(1, s.Version);
                }
            }
            Assert.True(dusty > 10, dusty + " rust or sand worlds with air");
        }

        [Fact]
        public void StoredSkies_AreUpgradedOnce_AndCurrentOnesAreLeftAlone()
        {
            var stars = new SectorGenerator(0x92678FBC1719A9CBUL, GalaxyParameters.Default);
            var systems = new SystemGenerator(GalaxyParameters.Default);
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default);
            // PG 420.0.0-0 c: rust ground under 122 kPa of nitrogen, blue under rules 1.
            KspBodySpec c = mapper.Map(systems.Generate(stars.GenerateStar(new SectorCoord(420, 0, 0), 0))).Bodies.First(b => b.DisplayName == "PG 420.0.0-0 c");
            AtmosphereLook now = c.Appearance!.Atmosphere!;
            Assert.Equal(AtmosphereLook.Rules, now.RulesVersion);
            Assert.Same(now, AtmosphereLook.Upgrade(now, c.BodyKind, c.Atmosphere, c.Appearance.Surface));
            var blue = new SurfaceColor(0.43, 0.61, 1.0);
            var old = new AtmosphereLook(blue, AtmosphereLook.WaveLength(blue.R), AtmosphereLook.WaveLength(blue.G), AtmosphereLook.WaveLength(blue.B),
                now.ScaleToApply, rulesVersion: 1);
            AtmosphereLook up = AtmosphereLook.Upgrade(old, c.BodyKind, c.Atmosphere, c.Appearance.Surface);
            Assert.Equal(AtmosphereLook.Rules, up.RulesVersion);
            Assert.True(up.SkyColor.R > up.SkyColor.B, "still blue after the upgrade");
            Assert.Equal(AtmosphereLook.WaveLength(up.SkyColor.B), up.WaveLengthB);
            Assert.Same(up, AtmosphereLook.Upgrade(up, c.BodyKind, c.Atmosphere, c.Appearance.Surface));
        }
    }
}
