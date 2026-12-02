using System;
using System.IO;
using ProceduralGalaxies.Core.Map;
using ProceduralGalaxies.GoldenCheck;

namespace ProceduralGalaxies.Core.Tests.Map
{
    /// <summary>
    /// Writes map images as PNG files for review (dev aid, not an assertion). Files go to
    /// <c>$TMPDIR/ProceduralGalaxies-previews</c> (the system temp folder when TMPDIR is unset).
    /// </summary>
    internal static class MapPreview
    {
        internal static string Directory
        {
            get
            {
                string dir = Path.Combine(Path.GetTempPath(), "ProceduralGalaxies-previews");
                System.IO.Directory.CreateDirectory(dir);
                return dir;
            }
        }

        /// <summary>
        /// Saves one level of a galaxy image as an RGB PNG with galactic +Y at the top (PNG rows run top-down, the texture's
        /// bottom-up), so it shows the galaxy as seen from galactic north. Returns the path.
        /// </summary>
        internal static string SaveGalaxy(GalaxyImageData image, string name, int mip = 0)
        {
            int n = image.MipSize(mip), offset = image.MipOffset(mip);
            var flipped = new byte[4 * n * n];
            for (int row = 0; row < n; row++)
                Buffer.BlockCopy(image.Rgba, offset + 4 * n * row, flipped, 4 * n * (n - 1 - row), 4 * n);
            string path = Path.Combine(Directory, name + ".png");
            FarSkyBench.WritePng(path, flipped, n, n);
            return path;
        }
    }
}
