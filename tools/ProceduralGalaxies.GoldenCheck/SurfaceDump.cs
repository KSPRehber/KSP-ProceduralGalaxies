using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.Core.Terrain;

namespace ProceduralGalaxies.GoldenCheck
{
    /// <summary>
    /// --surfaces &lt;seed hex&gt; &lt;x.y.z&gt; &lt;first star&gt; &lt;count&gt; &lt;out dir&gt; [width]: writes colour, lit relief and normal
    /// maps (PNG) for every solid planet and moon the mapper keeps in those systems.
    /// </summary>
    public static class SurfaceDump
    {
        public static int Command(string[] args)
        {
            var c = CultureInfo.InvariantCulture;
            ulong seed = ulong.Parse(args[1], NumberStyles.AllowHexSpecifier, c);
            if (!SectorCoord.TryParse(args[2], out SectorCoord sector)) throw new ArgumentException("bad sector " + args[2]);
            int first = int.Parse(args[3], c), count = int.Parse(args[4], c);
            string dir = args[5];
            int width = args.Length > 6 ? int.Parse(args[6], c) : 512;
            Directory.CreateDirectory(dir);

            var gen = new SectorGenerator(seed, GalaxyParameters.Default);
            var systems = new SystemGenerator(GalaxyParameters.Default);
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default);
            for (int i = first; i < first + count; i++)
            {
                var sys = systems.Generate(gen.GenerateStar(sector, i));
                var spec = mapper.Map(sys);
                foreach (var body in sys.Planets.SelectMany(p => new[] { p }.Concat(p.Moons)))
                {
                    var b = spec.Bodies.FirstOrDefault(x => x.Id.Equals(body.Id));
                    if (b == null || !body.HasSolidSurface) continue;
                    var sw = Stopwatch.StartNew();
                    var terrain = TerrainModel.Create(b.Id, b.Surface!.Style, b.RadiusM);
                    var maps = SurfaceMaps.Build(terrain, b.Id, b.Surface, width);
                    string name = Path.Combine(dir, body.Id.ToString().Substring(body.Id.ToString().IndexOf("/S", StringComparison.Ordinal) + 2).Replace('/', '_'));
                    Png.Write(name + "_color.png", maps.Width, maps.Height, maps.Color);
                    Png.Write(name + "_lit.png", maps.Width, maps.Height, Lit(maps));
                    Png.Write(name + "_normal.png", maps.Width, maps.Height, maps.Normal);
                    Console.WriteLine(string.Format(c, "{0,-36} {1,-11} {2,-12} R={3,7:0.0} km relief {4,6:0} to {5,6:0} m{6}  {7} ms",
                        body.DisplayName, body.Kind, terrain.Style, b.RadiusM / 1000, terrain.MinHeightM, terrain.MaxHeightM,
                        terrain.HasOcean ? string.Format(c, " sea {0:0}%", terrain.SeaFraction * 100) : "", sw.ElapsedMilliseconds));
                }
            }
            return 0;
        }

        /// <summary>Colour lit by a low sun from the north-west, for eyeballing relief.</summary>
        private static byte[] Lit(SurfaceMaps m)
        {
            var o = new byte[m.Color.Length];
            double lx = -0.5, ly = 0.5, lz = 0.7, ll = Math.Sqrt(lx * lx + ly * ly + lz * lz);
            lx /= ll; ly /= ll; lz /= ll;
            for (int i = 0; i < m.Width * m.Height; i++)
            {
                double nx = m.Normal[i * 4] / 127.5 - 1, ny = m.Normal[i * 4 + 1] / 127.5 - 1, nz = m.Normal[i * 4 + 2] / 127.5 - 1;
                double sea = m.Color[i * 4 + 3] == 0 ? 1 : 0;
                double light = sea > 0 ? 1 : Math.Max(0.15, (nx * lx + ny * ly + nz * lz) / lz);
                for (int k = 0; k < 3; k++) o[i * 4 + k] = (byte)Math.Min(255, m.Color[i * 4 + k] * light);
                o[i * 4 + 3] = 255;
            }
            return o;
        }
    }
}
