using System;
using ProceduralGalaxies.Core.Determinism;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Systems
{
    public class DetMathTests
    {
        [Fact]
        public void Log_MatchesSystemMath()
        {
            foreach (double x in new[] { 1e-300, 1e-10, 0.001, 0.5, 0.7071, 1, 1.4142, 2, 3, 10, 12345.678, 1e10, 1e300, double.Epsilon })
                Assert.True(Math.Abs(DetMath.Log(x) - Math.Log(x)) <= 4e-16 * Math.Max(1, Math.Abs(Math.Log(x))), "log " + x);
        }

        [Fact]
        public void Exp_MatchesSystemMath()
        {
            for (double x = -700; x <= 700; x += 13.37)
                Assert.True(Math.Abs(DetMath.Exp(x) / Math.Exp(x) - 1) < 1e-14, "exp " + x);
            Assert.Equal(1, DetMath.Exp(0));
            Assert.Equal(double.PositiveInfinity, DetMath.Exp(800));
            Assert.Equal(0, DetMath.Exp(-800));
        }

        [Fact]
        public void PowAndCbrt_MatchSystemMath()
        {
            foreach (double x in new[] { 1e-6, 0.08, 0.5, 1.3, 2, 55, 1e6 })
                foreach (double y in new[] { -2.5, -0.044, 0.279, 0.4, 0.589, 2.3, 3.5, 4 })
                    Assert.True(Math.Abs(DetMath.Pow(x, y) / Math.Pow(x, y) - 1) < 1e-13, x + "^" + y);
            foreach (double x in new[] { -27.0, 1e-9, 2, 1e20 })
                Assert.True(Math.Abs(DetMath.Cbrt(x) / Math.Cbrt(x) - 1) < 1e-15, "cbrt " + x);
        }

        [Fact]
        public void Draw_IsReproducibleAndInRange()
        {
            var a = new Draw(42);
            var b = new Draw(42);
            for (int i = 0; i < 1000; i++)
            {
                double u = a.Uniform();
                Assert.Equal(u, b.Uniform());
                Assert.InRange(u, 0, 1 - double.Epsilon);
            }
            var c = new Draw(7);
            for (int i = 0; i < 1000; i++) Assert.InRange(c.Int(3, 5), 3, 5);
        }
    }
}
