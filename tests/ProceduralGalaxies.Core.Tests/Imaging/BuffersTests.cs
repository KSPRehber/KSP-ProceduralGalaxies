using System.Linq;
using ProceduralGalaxies.Core.Imaging;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.Core.Tests.Surface;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Imaging
{
    /// <summary>
    /// The texture builders' scratch pool (double pool step 7): arrays come back for reuse, and a build from reused (dirty)
    /// arrays gives the same maps as a build from fresh ones, so no builder reads an element it did not write.
    /// </summary>
    public class BuffersTests
    {
        [Fact]
        public void ReturnedArrays_AreReused_UpToTheLimit_SmallOnesNever()
        {
            // An odd length no builder uses, so other tests running at the same time do not take these.
            const int n = Buffers.MinLength + 12345;
            var a = new byte[n];
            Buffers.Return(a);
            Assert.Same(a, Buffers.Bytes(n));
            Assert.NotSame(a, Buffers.Bytes(n)); // taken: a fresh one

            var kept = Enumerable.Range(0, Buffers.KeepPerLength + 2).Select(_ => new double[n]).ToList();
            foreach (double[] d in kept) Buffers.Return(d);
            var back = Enumerable.Range(0, Buffers.KeepPerLength + 2).Select(_ => Buffers.Doubles(n)).ToList();
            Assert.Equal(Buffers.KeepPerLength, back.Count(d => kept.Contains(d)));

            var small = new float[100];
            Buffers.Return(small);
            Assert.NotSame(small, Buffers.Floats(100));
        }

        [Fact]
        public void BuildsFromReusedScratch_EqualBuildsFromFresh()
        {
            var bodies = SurfaceBodies.All.Take(2).Select(b => new TerrainField(SurfaceGenerator.Generate(b.Body, b.Ksp)!)).ToList();
            const int w = 512; // 512 × 256: the scratch arrays are long enough to be pooled
            SurfaceTextureData first = SurfaceTextures.Build(bodies[0], w);
            SurfaceTextures.Build(bodies[1], w); // leaves its own values in the pooled scratch
            SurfaceTextureData again = SurfaceTextures.Build(bodies[0], w);
            Assert.Equal(first.Color, again.Color);
            Assert.Equal(first.Normal, again.Normal);

            byte[] giant = GiantLook.Build(Id(1), BodyKind.GasGiant, 140, w).PatternDxt1;
            GiantLook.Build(Id(2), BodyKind.IceGiant, 60, w);
            Assert.Equal(giant, GiantLook.Build(Id(1), BodyKind.GasGiant, 140, w).PatternDxt1);

            var looks = SurfaceBodies.All.Select(b => CloudLook.For(b.Ksp)).Where(c => c != null).Take(2).ToList();
            Assert.True(looks.Count == 2, "two bodies with clouds in the sample");
            byte[] cover = CloudLook.Build(looks[0]!, w), shade = CloudLook.BuildShade(looks[0]!, w);
            CloudLook.Build(looks[1]!, w);
            CloudLook.BuildShade(looks[1]!, w);
            Assert.Equal(cover, CloudLook.Build(looks[0]!, w));
            Assert.Equal(shade, CloudLook.BuildShade(looks[0]!, w));
        }

        private static Core.Model.Vbid Id(int planet) => new Core.Model.Vbid(0x92678FBC1719A9CBUL, new Core.Model.SectorCoord(420, 0, 0), 7).Child(planet);
    }
}
