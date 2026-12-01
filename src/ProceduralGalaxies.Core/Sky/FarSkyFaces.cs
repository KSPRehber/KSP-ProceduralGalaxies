using System;
using ProceduralGalaxies.Core.Orbits;

namespace ProceduralGalaxies.Core.Sky
{
    /// <summary>The six far-tier faces, numbered like Unity's <c>CubemapFace</c>.</summary>
    public enum FarSkyFace
    {
        PositiveX = 0,
        NegativeX = 1,
        PositiveY = 2,
        NegativeY = 3,
        PositiveZ = 4,
        NegativeZ = 5,
    }

    /// <summary>
    /// Face convention of the far tier. Directions are in the sky cube's local axes (Unity axes, y up), as the plugin
    /// stores them: <c>cube = SkyFrame.ToCube(R_sys · g)</c> for a galactic direction <c>g</c>.
    /// <para><b>Faces</b> are numbered and oriented like a hardware cube map (the OpenGL / Direct3D table, which Unity
    /// samples with <c>texCUBE</c>). On face <c>f</c>, face coordinates <c>sc, tc</c> run from −1 to 1 and the texel
    /// at column <c>i</c>, memory row <c>j</c> of an <c>n</c>-texel face has <c>sc = 2(i + ½)/n − 1</c>,
    /// <c>tc = 2(j + ½)/n − 1</c>. Its (unnormalised) direction is:</para>
    /// <list type="table">
    /// <item><term>+X (0)</term><description>( 1, −tc, −sc)</description></item>
    /// <item><term>−X (1)</term><description>(−1, −tc,  sc)</description></item>
    /// <item><term>+Y (2)</term><description>( sc,  1,  tc)</description></item>
    /// <item><term>−Y (3)</term><description>( sc, −1, −tc)</description></item>
    /// <item><term>+Z (4)</term><description>( sc, −tc,  1)</description></item>
    /// <item><term>−Z (5)</term><description>(−sc, −tc, −1)</description></item>
    /// </list>
    /// <para>So column 0 is the left edge and memory row 0 the top edge of each face seen from inside the cube with
    /// cube-local +Y up (for ±Y: seen with −Z or +Z up). Row 0 is the first row of the face's data, which
    /// <see cref="Imaging.Dxt"/> and <c>LoadRawTextureData</c> treat as v = 0. As six textured quads: texture u = s =
    /// (sc + 1)/2 and v = t = (tc + 1)/2 must land on <see cref="Direction(FarSkyFace, double, double)"/>.
    /// As a Unity <c>Cubemap</c>: the data is in Direct3D order (row 0 = tc = −1), copied face by face.
    /// M1-VERIFY: Unity's row order for <c>Cubemap</c> uploads (<c>SetPixelData</c> / <c>CopyTexture</c> from a
    /// Texture2D) is assumed to be this Direct3D order; flip rows if a face shows upside down.</para>
    /// </summary>
    public static class FarSkyFaces
    {
        public const int Count = 6;

        /// <summary>The cube-local direction (not normalised) of face coordinates <paramref name="sc"/>, <paramref name="tc"/> in [−1, 1].</summary>
        public static Double3 Direction(FarSkyFace face, double sc, double tc)
        {
            Direction((int)face, sc, tc, out double x, out double y, out double z);
            return new Double3(x, y, z);
        }

        internal static void Direction(int face, double sc, double tc, out double x, out double y, out double z)
        {
            switch (face)
            {
                case 0: x = 1; y = -tc; z = -sc; break;
                case 1: x = -1; y = -tc; z = sc; break;
                case 2: x = sc; y = 1; z = tc; break;
                case 3: x = sc; y = -1; z = -tc; break;
                case 4: x = sc; y = -tc; z = 1; break;
                case 5: x = -sc; y = -tc; z = -1; break;
                default: throw new ArgumentOutOfRangeException(nameof(face));
            }
        }

        /// <summary>Unit cube-local direction of the centre of texel (<paramref name="column"/>, <paramref name="row"/>).</summary>
        public static Double3 TexelDirection(FarSkyFace face, int column, int row, int resolution)
        {
            if (resolution <= 0) throw new ArgumentOutOfRangeException(nameof(resolution));
            double sc = 2.0 * (column + 0.5) / resolution - 1, tc = 2.0 * (row + 0.5) / resolution - 1;
            return Direction(face, sc, tc).Normalized();
        }

        /// <summary>
        /// The face a cube-local direction falls on, and its face coordinates in [−1, 1]. Ties between axes go to X,
        /// then Y. The direction need not be normalised but must not be zero.
        /// </summary>
        public static FarSkyFace Locate(Double3 direction, out double sc, out double tc) =>
            (FarSkyFace)Locate(direction.X, direction.Y, direction.Z, out sc, out tc);

        internal static int Locate(double x, double y, double z, out double sc, out double tc)
        {
            double ax = Math.Abs(x), ay = Math.Abs(y), az = Math.Abs(z);
            if (ax >= ay && ax >= az)
            {
                if (!(ax > 0)) throw new ArgumentException("Zero or NaN direction.");
                tc = -y / ax;
                if (x > 0) { sc = -z / ax; return 0; }
                sc = z / ax;
                return 1;
            }
            if (ay >= az)
            {
                sc = x / ay;
                if (y > 0) { tc = z / ay; return 2; }
                tc = -z / ay;
                return 3;
            }
            tc = -y / az;
            if (z > 0) { sc = x / az; return 4; }
            sc = -x / az;
            return 5;
        }

        /// <summary>Solid angle (sr) of a texel centred at face coordinates (<paramref name="sc"/>, <paramref name="tc"/>) on an <paramref name="resolution"/>-texel face.</summary>
        public static double TexelSolidAngle(double sc, double tc, int resolution)
        {
            double a = 2.0 / resolution, r2 = 1 + sc * sc + tc * tc;
            return a * a / (r2 * Math.Sqrt(r2));
        }

        /// <summary>A galactic direction in cube-local axes: <c>ToCube(R_sys · g)</c>.</summary>
        public static Double3 GalacticToCube(Double3 galactic, SkyRotation system) =>
            SkyFrame.ToCube(SkyFrame.GalacticToSystem(galactic, system));

        /// <summary>A cube-local direction back in galactic axes (the swap of y and z is its own inverse).</summary>
        public static Double3 CubeToGalactic(Double3 cube, SkyRotation system) =>
            SkyFrame.SystemToGalactic(SkyFrame.ToCube(cube), system);
    }
}
