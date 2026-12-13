// P3 research tool: pictures of generated planet surfaces (SurfaceGenerator + TerrainField), so terrain and colours can
// be judged without starting KSP. Scans stars around a sector, picks a few bodies of each solid kind, and writes per
// body an equirectangular map, a globe view and a biome map, plus one contact sheet per kind and index.txt.
// Usage: tools/research/README.md.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Systems;

internal static class Program
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static readonly BodyKind[] SolidKinds =
        { BodyKind.Rocky, BodyKind.Ocean, BodyKind.Lava, BodyKind.Ice, BodyKind.Moon, BodyKind.IcyMoon };

    /// <summary>Candidates gathered per kind for each body drawn. Scanning is cheap; rare variants (oxygen) need many.</summary>
    private const int CandidatesPerPick = 10;
    private const int SheetColumns = 4;
    private const double ReferenceRadiusM = 600_000;

    /// <summary>Flat tint drawn over water (sRGB), and how much of it covers the seabed colour.</summary>
    internal static readonly Vec Water = new Vec(0.09, 0.22, 0.42);
    internal const double WaterTint = 0.7;
    internal static readonly Vec Background = new Vec(0.03, 0.03, 0.04);

    internal sealed class Options
    {
        public string OutDir = "";
        public ulong Seed = 0x92678FBC1719A9CBUL; // the "Kerbal" seed
        public SectorCoord Sector = new SectorCoord(420, 0, 0);
        public int PerKind = 8;
        public double Exaggeration = 8;
        public int MapWidth = 1024;
        public int GlobeSize = 384;
        public int MaxStars = 20_000;
        public List<BodyKind> Kinds = new List<BodyKind>(SolidKinds);
        /// <summary>Above 0: draw this many bodies per surface style (looks phase B2) instead of per kind.</summary>
        public int PerStyle;
        /// <summary>Looks phase B5: ground detail sheets per family and per style instead of planets.</summary>
        public bool Ground;
        public int GroundSize = GroundTextures.DefaultSize;
        /// <summary>Looks phase B6: one sheet per landform candidate (dune seas, mesas, rifts, rayed craters, vents, lava lakes).</summary>
        public bool Landforms;
        /// <summary>With <see cref="Landforms"/>: draw only these sheets (dunes, mesas, rifts, rays, vents, lavalakes); empty = all.</summary>
        public List<string> LandformOnly = new List<string>();
        /// <summary>With <see cref="Landforms"/>: far views at true relief with haze (orbit globe, low orbit, far and near obliques) instead.</summary>
        public bool Realism;
        /// <summary>Ground texture scale check: a ground plane from several heights, old tiling against fixed sizes.</summary>
        public bool GroundZoom;
        /// <summary>Surface features W5: before-and-after sheets for these SF numbers ("SF-901" or "901").</summary>
        public List<string> Features = new List<string>();
        /// <summary>With <see cref="Features"/>: the stub registry (SF 901+) instead of the Core one.</summary>
        public bool Stubs;
        /// <summary>With <see cref="Features"/>: the surface version selection runs at.</summary>
        public int FeatureVersion = ProceduralGalaxies.Core.Surface.Features.FeatureSet.FirstVersion;
        /// <summary>Surface features W5: two surface versions to compare per kind (empty: off).</summary>
        public int[] CompareVersions = Array.Empty<int>();
    }

    internal sealed class Candidate
    {
        public Candidate(BodyData body, KspBodySpec ksp, string systemName, StarSystemData? system = null)
        {
            Body = body;
            Ksp = ksp;
            SystemName = systemName;
            System = system;
        }

        /// <summary>What changes the look besides the dice: KSP atmosphere (erodes craters, caps relief) and oxygen (vegetation).</summary>
        public string Variant => Ksp.Atmosphere == null ? "airless" : Body.Atmosphere?.HasOxygen == true ? "oxygen" : "atmosphere";

        public BodyData Body { get; }
        public KspBodySpec Ksp { get; }
        public string SystemName { get; }
        /// <summary>The generated system (for the planet state of surface version 5 and later), when the scan kept it.</summary>
        public StarSystemData? System { get; }
    }

    /// <summary>Area-weighted facts measured over the map pixels.</summary>
    private sealed class MapStats
    {
        public double MinM = double.MaxValue, MaxM = double.MinValue;
        public double Area, WaterArea, ClampLowArea, ClampHighArea;
        public double[] BiomeArea = Array.Empty<double>();
    }

    private static int Main(string[] args)
    {
        Options o;
        try
        {
            o = Parse(args);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e.Message);
            Console.Error.WriteLine("usage: TerrainPreview <outDir> [--per-kind 8] [--exaggeration 8] [--map-width 1024] [--globe-size 384]");
            Console.Error.WriteLine("                      [--seed 0x92678FBC1719A9CB] [--sector 420,0,0] [--max-stars 20000] [--kinds Ocean,Lava] [--per-style 4]");
            Console.Error.WriteLine("                      [--ground] [--ground-size 1024] [--landforms] [--landform-only mesas,rifts] [--realism] [--ground-zoom]");
            Console.Error.WriteLine("                      [--feature SF-901,SF-903 [--stubs] [--feature-version 5]] [--compare 3,4]");
            return 2;
        }
        Directory.CreateDirectory(o.OutDir);
        if (o.GroundZoom)
        {
            var zoom = new StringBuilder();
            GroundZoom.Write(o.OutDir, o.GroundSize, zoom);
            File.WriteAllText(Path.Combine(o.OutDir, "index.txt"), zoom.ToString());
            Console.WriteLine("wrote " + Path.GetFullPath(o.OutDir));
            return 0;
        }

        if (o.Features.Count > 0)
        {
            var sheets = new StringBuilder();
            sheets.AppendLine("TerrainPreview: feature before-and-after sheets");
            sheets.AppendLine("command: TerrainPreview " + string.Join(" ", args));
            FeatureSheets.WriteFeatures(o, sheets);
            File.WriteAllText(Path.Combine(o.OutDir, "index.txt"), sheets.ToString());
            Console.WriteLine("wrote " + Path.GetFullPath(o.OutDir));
            return 0;
        }

        var watch = System.Diagnostics.Stopwatch.StartNew();
        Dictionary<BodyKind, List<Candidate>> found = Scan(o, out int stars);
        Console.WriteLine($"scanned {stars} stars in {watch.Elapsed.TotalSeconds:0.0} s: " +
                          string.Join(", ", found.Select(kv => $"{kv.Key} {kv.Value.Count}")));

        var index = new StringBuilder();
        index.AppendLine("TerrainPreview: generated surfaces (SurfaceGenerator.Version " + SurfaceGenerator.Version + ")");
        index.AppendLine("command: TerrainPreview " + string.Join(" ", args));
        index.AppendLine($"seed 0x{o.Seed:X16}, start sector {o.Sector}, {stars} stars scanned; hillshade exaggeration {Fmt(o.Exaggeration, "0.##")}x at a 600 km radius");
        index.AppendLine("Maps: equirectangular, longitude -180..180 left to right (east is right), north up, centre = longitude 0.");
        index.AppendLine("Globes: orthographic, centred on latitude 20 N, longitude 0, lit from the upper left.");
        index.AppendLine("Bodies of each kind: the first candidates found are split into airless / atmosphere / oxygen, each variant");
        index.AppendLine("gets an equal share, spread over its radii (smallest first). The number in the corner of each sheet cell");
        index.AppendLine("is the body number below. \"At clamp\" is the share of the map at the spec's height bounds (flattened peaks/pits).");
        index.AppendLine("Biome map colours: " + string.Join(", ", BiomeColors.Select(kv => kv.Key + " " + Hex(kv.Value))));
        index.AppendLine();

        if (o.CompareVersions.Length == 2)
        {
            FeatureSheets.WriteCompare(o, found, index);
            File.WriteAllText(Path.Combine(o.OutDir, "index.txt"), index.ToString());
            Console.WriteLine("wrote " + Path.GetFullPath(o.OutDir));
            return 0;
        }

        if (o.Landforms)
        {
            LandformSheets.Write(o, found.Values.SelectMany(l => l).ToList(), index);
            File.WriteAllText(Path.Combine(o.OutDir, "index.txt"), index.ToString());
            Console.WriteLine("wrote " + Path.GetFullPath(o.OutDir));
            return 0;
        }

        if (o.Ground)
        {
            var all = found.Values.SelectMany(l => l).ToList();
            var specs = new SurfaceSpec?[all.Count];
            Parallel.For(0, all.Count, i => specs[i] = SurfaceGenerator.Generate(all[i].Body, all[i].Ksp));
            GroundSheets.Write(o.OutDir, o.GroundSize, specs.Where(s => s != null).Select(s => s!).ToList(), index);
            File.WriteAllText(Path.Combine(o.OutDir, "index.txt"), index.ToString());
            Console.WriteLine("wrote " + Path.GetFullPath(o.OutDir));
            return 0;
        }

        if (o.PerStyle > 0)
        {
            ByStyle(o, found, index);
            File.WriteAllText(Path.Combine(o.OutDir, "index.txt"), index.ToString());
            Console.WriteLine("wrote " + Path.GetFullPath(o.OutDir));
            return 0;
        }

        foreach (BodyKind kind in o.Kinds)
        {
            List<Candidate> picked = Pick(found[kind], o.PerKind);
            string kindName = kind.ToString().ToLowerInvariant();
            index.AppendLine($"== {kind}: {picked.Count} bodies (of {found[kind].Count} candidates), sheet-{kindName}.png ==");
            index.AppendLine();
            var globes = new List<Image>();
            for (int n = 0; n < picked.Count; n++)
            {
                Candidate c = picked[n];
                string name = $"{kindName}-{n + 1:00}";
                SurfaceSpec? spec = SurfaceGenerator.Generate(c.Body, c.Ksp);
                if (spec == null)
                {
                    index.AppendLine($"{name}: no surface (SurfaceGenerator returned null)");
                    continue;
                }
                var field = new TerrainField(spec);
                watch.Restart();
                double k = SlopeScale(o.Exaggeration, spec.RadiusM);
                MapStats stats = RenderMaps(field, o.MapWidth, k, out Image map, out Image biomes);
                Image globe = RenderGlobe(field, o.GlobeSize, k);
                Png.Write(Path.Combine(o.OutDir, name + "-map.png"), map);
                Png.Write(Path.Combine(o.OutDir, name + "-biomes.png"), biomes);
                Png.Write(Path.Combine(o.OutDir, name + "-globe.png"), globe);
                globes.Add(globe);
                Console.WriteLine($"{name}  {c.Body.Id}  r {c.Ksp.RadiusM / 1000:0} km  {watch.Elapsed.TotalSeconds:0.0} s");
                Describe(index, name, n + 1, c, field, stats, k);
            }
            if (globes.Count > 0)
            {
                Image sheet = ContactSheet(globes);
                Png.Write(Path.Combine(o.OutDir, $"sheet-{kindName}.png"), sheet);
            }
        }

        File.WriteAllText(Path.Combine(o.OutDir, "index.txt"), index.ToString());
        Console.WriteLine("wrote " + Path.GetFullPath(o.OutDir));
        return 0;
    }

    /// <summary>Looks phase B2: the style counts per kind over every candidate, and one contact sheet per style.</summary>
    private static void ByStyle(Options o, Dictionary<BodyKind, List<Candidate>> found, StringBuilder index)
    {
        var all = found.Values.SelectMany(l => l).ToList();
        var specs = new SurfaceSpec?[all.Count];
        Parallel.For(0, all.Count, i => specs[i] = SurfaceGenerator.Generate(all[i].Body, all[i].Ksp));
        index.AppendLine("== Styles per kind, over " + all.Count + " candidates ==");
        foreach (var g in all.Select((c, i) => (c, s: specs[i])).Where(t => t.s != null).GroupBy(t => t.c.Body.Kind))
            index.AppendLine(g.Key + ": " + string.Join(", ", g.GroupBy(t => t.s!.Style).OrderByDescending(x => x.Count())
                .Select(x => x.Key + " " + x.Count())));
        index.AppendLine();
        foreach (SurfaceStyle style in Enum.GetValues(typeof(SurfaceStyle)))
        {
            List<int> ids = Enumerable.Range(0, all.Count).Where(i => specs[i]?.Style == style).OrderBy(i => all[i].Ksp.RadiusM).ToList();
            if (ids.Count == 0) { index.AppendLine("== " + style + ": none =="); continue; }
            int n = Math.Min(o.PerStyle, ids.Count);
            var pick = Enumerable.Range(0, n).Select(k => ids[n == 1 ? ids.Count / 2 : (int)Math.Round(k * (ids.Count - 1) / (double)(n - 1))]).Distinct().ToList();
            string styleName = style.ToString().ToLowerInvariant();
            index.AppendLine($"== {style}: {pick.Count} bodies (of {ids.Count}), sheet-style-{styleName}.png ==");
            var globes = new List<Image>();
            for (int k = 0; k < pick.Count; k++)
            {
                Candidate c = all[pick[k]];
                var field = new TerrainField(specs[pick[k]]!);
                double sk = SlopeScale(o.Exaggeration, field.Spec.RadiusM);
                MapStats stats = RenderMaps(field, o.MapWidth, sk, out Image map, out Image biomes);
                Image globe = RenderGlobe(field, o.GlobeSize, sk);
                string name = $"style-{styleName}-{k + 1:00}";
                Png.Write(Path.Combine(o.OutDir, name + "-map.png"), map);
                Png.Write(Path.Combine(o.OutDir, name + "-globe.png"), globe);
                globes.Add(globe);
                Describe(index, name, k + 1, c, field, stats, sk);
            }
            Png.Write(Path.Combine(o.OutDir, $"sheet-style-{styleName}.png"), ContactSheet(globes));
            Console.WriteLine(style + ": " + pick.Count + " of " + ids.Count);
        }

        // Looks phase B4: the mod's own clouds, four bodies of each cloud kind.
        var withClouds = Enumerable.Range(0, all.Count).Select(i => (i, look: CloudLook.For(all[i].Ksp))).Where(t => t.look != null && specs[t.i] != null).ToList();
        index.AppendLine("== Clouds over " + all.Count + " candidates: " + string.Join(", ", withClouds.GroupBy(t => t.look!.Kind).Select(g => g.Key + " " + g.Count())) + " ==");
        foreach (var g in withClouds.GroupBy(t => t.look!.Kind))
        {
            var globes = new List<Image>();
            foreach (var (i, look) in g.Take(o.PerStyle))
            {
                var field = new TerrainField(specs[i]!);
                const int cw = 1024;
                byte[] map = CloudLook.Build(look!, cw);
                var cl = new Clouds { Map = map, W = cw, H = cw / 2, Color = new Vec(look!.Color.R, look.Color.G, look.Color.B), Opacity = look.Opacity };
                globes.Add(RenderGlobe(field, o.GlobeSize, SlopeScale(o.Exaggeration, field.Spec.RadiusM), null, 1, cl));
                index.AppendLine($"clouds-{g.Key}: {all[i].Body.Id} {field.Spec.Kind} {all[i].Ksp.Atmosphere!.PressureSeaLevelKPa:0.#} kPa {all[i].Ksp.Atmosphere!.TemperatureSeaLevelK:0} K, cover {look.Coverage:0.00}");
            }
            Png.Write(Path.Combine(o.OutDir, $"sheet-clouds-{g.Key.ToString().ToLowerInvariant()}.png"), ContactSheet(globes));
        }

        // Looks phase B3: bodies with each feature type.
        var types = new (string Name, Func<SurfaceFeatures, int> Count)[]
            { ("volcanoes", f => f.VolcanoCount), ("basins", f => f.BasinCount), ("canyons", f => f.CanyonCount) };
        index.AppendLine("== Features over " + all.Count + " candidates: " + string.Join(", ", types.Select(t =>
            t.Name + " on " + specs.Count(x => x != null && t.Count(x.Features) > 0))) + " ==");
        foreach (var t in types)
        {
            List<int> ids = Enumerable.Range(0, all.Count).Where(i => specs[i] != null && t.Count(specs[i]!.Features) > 0).ToList();
            var globes = new List<Image>();
            for (int k = 0; k < Math.Min(o.PerStyle, ids.Count); k++)
            {
                SurfaceSpec spec = specs[ids[k * ids.Count / Math.Min(o.PerStyle, ids.Count)]]!;
                var field = new TerrainField(spec);
                double sk = SlopeScale(o.Exaggeration, spec.RadiusM);
                RenderMaps(field, o.MapWidth, sk, out Image map, out Image biomes);
                string name = $"feature-{t.Name}-{k + 1:00}";
                Png.Write(Path.Combine(o.OutDir, name + "-map.png"), map);
                Png.Write(Path.Combine(o.OutDir, name + "-biomes.png"), biomes);
                globes.Add(RenderGlobe(field, o.GlobeSize, sk));
                int skip = t.Name == "volcanoes" ? 0 : t.Name == "basins" ? 2 * spec.Features.VolcanoCount
                    : 2 * (spec.Features.VolcanoCount + spec.Features.BasinCount);
                var (fx, fy, fz) = field.FeatureProbes().Skip(skip).First();
                globes.Add(RenderGlobe(field, o.GlobeSize, sk, new Vec(fx, fy, fz), t.Name == "basins" ? 1.6 : 3));
                index.AppendLine(name + ": " + spec.Kind + " " + spec.Style + ", " + spec.Features + ", biomes " + string.Join(", ", field.Biomes));
            }
            if (globes.Count > 0) Png.Write(Path.Combine(o.OutDir, $"sheet-feature-{t.Name}.png"), ContactSheet(globes));
        }
    }

    // ---- finding bodies ----

    private static Dictionary<BodyKind, List<Candidate>> Scan(Options o, out int stars)
    {
        GalaxyParameters p = GalaxyParameters.Default;
        var sectors = new SectorGenerator(o.Seed, p);
        var systems = new SystemGenerator(p);
        var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default);
        var found = o.Kinds.ToDictionary(k => k, _ => new List<Candidate>());
        int want = o.PerKind * CandidatesPerPick;
        stars = 0;
        foreach (SectorCoord sc in SectorsAround(o.Sector, 40))
        {
            int count = sectors.StarCount(sc);
            for (int i = 0; i < count; i++)
            {
                if (stars >= o.MaxStars || found.Values.All(l => l.Count >= want)) return found;
                stars++;
                StarSystemData sys = systems.Generate(sectors.GenerateStar(sc, i));
                MaterializeSpec spec = mapper.Map(sys);
                var byId = new Dictionary<string, BodyData>();
                foreach (BodyData planet in sys.Planets)
                {
                    byId[planet.Id.ToString()] = planet;
                    foreach (BodyData moon in planet.Moons) byId[moon.Id.ToString()] = moon;
                }
                // Only bodies the mapper keeps: those are the ones KSP would show.
                foreach (KspBodySpec b in spec.Bodies)
                {
                    if (b.IsStar || !b.HasSolidSurface) continue;
                    if (!byId.TryGetValue(b.Id.ToString(), out BodyData? body)) continue;
                    if (found.TryGetValue(body.Kind, out List<Candidate>? list) && list.Count < want)
                        list.Add(new Candidate(body, b, sys.DisplayName, sys));
                }
            }
        }
        return found;
    }

    /// <summary>The start sector, then square rings around it in its galactic plane layer.</summary>
    internal static IEnumerable<SectorCoord> SectorsAround(SectorCoord s, int maxRing)
    {
        yield return s;
        for (int r = 1; r <= maxRing; r++)
            for (int dx = -r; dx <= r; dx++)
                for (int dy = -r; dy <= r; dy++)
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) == r)
                        yield return new SectorCoord(s.X + dx, s.Y + dy, s.Z);
    }

    /// <summary>
    /// <paramref name="n"/> candidates: an equal share for each variant (airless, atmosphere, oxygen) that occurs, so a
    /// rare variant still shows up, and within a variant spread evenly over the KSP radii, smallest first.
    /// </summary>
    internal static List<Candidate> Pick(List<Candidate> candidates, int n)
    {
        List<List<Candidate>> groups = candidates.GroupBy(c => c.Variant).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => g.OrderBy(c => c.Ksp.RadiusM).ToList()).ToList();
        var quota = new int[groups.Count];
        for (int left = n, given = 1; left > 0 && given > 0;)
        {
            given = 0;
            for (int g = 0; g < groups.Count && left > 0; g++)
                if (quota[g] < groups[g].Count) { quota[g]++; left--; given++; }
        }
        var picked = new List<Candidate>();
        for (int g = 0; g < groups.Count; g++) picked.AddRange(Spread(groups[g], quota[g]));
        return picked;
    }

    private static IEnumerable<Candidate> Spread(List<Candidate> sorted, int n)
    {
        if (n <= 0) yield break;
        if (n == 1)
        {
            yield return sorted[sorted.Count / 2];
            yield break;
        }
        for (int i = 0; i < n; i++) yield return sorted[(int)Math.Round(i * (sorted.Count - 1) / (double)(n - 1))];
    }

    // ---- rendering ----

    /// <summary>
    /// Equirectangular colour map with a hillshade (light from the north-west, 45° up) and a flat biome map, both
    /// <see cref="Options.MapWidth"/> × half that. Pixel centres never sit on ±180° or a pole, and the height gradient
    /// comes from samples around the 3D direction, so the map has no seam.
    /// </summary>
    private static MapStats RenderMaps(TerrainField field, int width, double exaggeration, out Image map, out Image biomes)
    {
        int w = width, h = w / 2;
        var colorImg = new Image(w, h);
        var biomeImg = new Image(w, h);
        SurfaceSpec spec = field.Spec;
        double eps = Math.PI / h; // one pixel of latitude
        var light = new Vec(-0.5, 0.5, Math.Sqrt(0.5)); // east, north, up
        Vec[] biomeColors = field.Biomes.Select(BiomeColor).ToArray();
        var rows = new MapStats[h];

        Parallel.For(0, h, j =>
        {
            var st = new MapStats { BiomeArea = new double[field.Biomes.Count] };
            double lat = Math.PI / 2 - (j + 0.5) * Math.PI / h;
            double cosLat = Math.Cos(lat), sinLat = Math.Sin(lat);
            for (int i = 0; i < w; i++)
            {
                double lon = -Math.PI + (i + 0.5) * 2 * Math.PI / w;
                var d = new Vec(cosLat * Math.Cos(lon), sinLat, cosLat * Math.Sin(lon));
                SurfaceSample s = field.Sample(d.X, d.Y, d.Z);
                bool water = spec.HasOcean && s.Height < 0;
                var c = new Vec(s.R, s.G, s.B);
                if (water)
                {
                    c = Vec.Lerp(c, Water, WaterTint);
                }
                else
                {
                    Vec n = Normal(field, d, eps, exaggeration, out Vec east, out Vec north);
                    double shade = (n.Dot(east) * light.X + n.Dot(north) * light.Y + n.Dot(d) * light.Z) / light.Z; // flat = 1
                    c *= 0.25 + 0.75 * Math.Clamp(shade, 0, 2);
                }
                colorImg.Set(i, j, c.X, c.Y, c.Z);
                Vec b = s.Biome >= 0 ? biomeColors[s.Biome] : new Vec(1, 0, 1);
                biomeImg.Set(i, j, b.X, b.Y, b.Z);

                st.Area += cosLat;
                if (water) st.WaterArea += cosLat;
                if (s.Height <= spec.MinHeightM + 0.5) st.ClampLowArea += cosLat;
                if (s.Height >= spec.MaxHeightM - 0.5) st.ClampHighArea += cosLat;
                if (s.Biome >= 0) st.BiomeArea[s.Biome] += cosLat;
                st.MinM = Math.Min(st.MinM, s.Height);
                st.MaxM = Math.Max(st.MaxM, s.Height);
            }
            rows[j] = st;
        });

        var total = new MapStats { BiomeArea = new double[field.Biomes.Count] };
        foreach (MapStats r in rows)
        {
            total.Area += r.Area;
            total.WaterArea += r.WaterArea;
            total.ClampLowArea += r.ClampLowArea;
            total.ClampHighArea += r.ClampHighArea;
            total.MinM = Math.Min(total.MinM, r.MinM);
            total.MaxM = Math.Max(total.MaxM, r.MaxM);
            for (int b = 0; b < total.BiomeArea.Length; b++) total.BiomeArea[b] += r.BiomeArea[b];
        }
        map = colorImg;
        biomes = biomeImg;
        return total;
    }

    /// <summary>
    /// Orthographic globe centred on latitude 20° N, longitude 0, north up and east to the right (as KSP shows it),
    /// lit by a distant light from the upper left; shading is done in linear light.
    /// </summary>
    /// <summary>A cloud cover map for <see cref="RenderGlobe"/>: level 0 of <see cref="CloudLook.Build"/>.</summary>
    internal sealed class Clouds
    {
        public byte[] Map = Array.Empty<byte>();
        public int W, H;
        public Vec Color;
        public double Opacity;

        public double At(Vec d)
        {
            double theta = Math.Atan2(d.X, d.Z);
            if (theta < 0) theta += 2 * Math.PI;
            int i = Math.Min(W - 1, (int)(theta / (2 * Math.PI) * W));
            int j = Math.Min(H - 1, Math.Max(0, (int)((Math.Asin(Math.Clamp(d.Y, -1, 1)) / Math.PI + 0.5) * H)));
            return Map[j * W + i] / 255.0 * Opacity;
        }
    }

    internal static Image RenderGlobe(TerrainField field, int size, double exaggeration, Vec? at = null, double zoom = 1, Clouds? clouds = null)
    {
        var img = new Image(size, size);
        SurfaceSpec spec = field.Spec;
        double half = size / 2.0, rad = half * 0.94 * zoom;
        Vec centre = at ?? Dir(20 * Math.PI / 180, 0);
        Frame(centre, out Vec e0, out Vec n0);
        Vec light = new Vec(-0.62, 0.34, 0.71).Normalized(); // view space: right, up, toward the viewer
        double eps = 1 / rad; // one pixel at the disc centre, in radians

        Parallel.For(0, size, py =>
        {
            for (int px = 0; px < size; px++)
            {
                double u = (px + 0.5 - half) / rad, v = (half - py - 0.5) / rad; // zoomed: rad spans more than the image
                double dist = Math.Sqrt(u * u + v * v);
                double cover = Math.Clamp((1 - dist) * rad + 0.5, 0, 1); // anti-aliased limb
                if (cover <= 0)
                {
                    img.Set(px, py, Background.X, Background.Y, Background.Z);
                    continue;
                }
                if (dist > 0.999)
                {
                    u *= 0.999 / dist;
                    v *= 0.999 / dist;
                }
                double wz = Math.Sqrt(Math.Max(0, 1 - u * u - v * v));
                Vec d = (e0 * u + n0 * v + centre * wz).Normalized();
                SurfaceSample s = field.Sample(d.X, d.Y, d.Z);
                bool water = spec.HasOcean && s.Height < 0;
                var c = new Vec(s.R, s.G, s.B);
                Vec n = d;
                if (water) c = Vec.Lerp(c, Water, WaterTint);
                else n = Normal(field, d, eps, exaggeration, out _, out _);

                double sphere = u * light.X + v * light.Y + wz * light.Z;
                double lambert = Math.Max(0, n.Dot(e0) * light.X + n.Dot(n0) * light.Y + n.Dot(centre) * light.Z);
                lambert *= Math.Clamp(sphere * 10, 0, 1); // no lit slopes past the terminator
                double k = 0.03 + 1.1 * lambert;
                Vec lit = new Vec(ToSrgb(ToLinear(c.X) * k), ToSrgb(ToLinear(c.Y) * k), ToSrgb(ToLinear(c.Z) * k));
                if (clouds != null)
                {
                    double a = clouds.At(d), ks = 0.03 + 1.1 * Math.Max(0, (sphere + 0.1) / 1.1);
                    var cc = new Vec(ToSrgb(ToLinear(clouds.Color.X) * ks), ToSrgb(ToLinear(clouds.Color.Y) * ks), ToSrgb(ToLinear(clouds.Color.Z) * ks));
                    lit = Vec.Lerp(lit, cc, a);
                }
                Vec outC = Vec.Lerp(Background, lit, cover);
                img.Set(px, py, outC.X, outC.Y, outC.Z);
            }
        });
        return img;
    }

    internal static Image ContactSheet(List<Image> globes)
    {
        int tile = globes[0].Width;
        int cols = Math.Min(SheetColumns, globes.Count), rows = (globes.Count + cols - 1) / cols;
        var sheet = new Image(cols * tile, rows * tile);
        for (int i = 0; i < globes.Count; i++)
        {
            int x = i % cols * tile, y = i / cols * tile;
            sheet.Blit(globes[i], x, y);
            sheet.DrawNumber(x + 4, y + 4, i + 1, 4);
        }
        return sheet;
    }

    /// <summary>
    /// Slope exaggeration for a body: <paramref name="exaggeration"/> at a 600 km radius (Kerbin), scaled with the
    /// radius so that the shading reads the same metres of relief per pixel on every body size, but never below true
    /// slopes (1). Without the scaling a 30 km moon with 3 km relief turns black at the exaggeration a 700 km planet needs.
    /// </summary>
    internal static double SlopeScale(double exaggeration, double radiusM) => Math.Max(1, exaggeration * radiusM / ReferenceRadiusM);

    /// <summary>
    /// Terrain normal at unit direction <paramref name="d"/> (body frame), from heights <paramref name="eps"/> radians
    /// east, west, north and south, with slopes scaled by <paramref name="exaggeration"/>.
    /// </summary>
    internal static Vec Normal(TerrainField f, Vec d, double eps, double exaggeration, out Vec east, out Vec north)
    {
        Frame(d, out east, out north);
        double step = 2 * eps * f.Spec.RadiusM;
        double gE = (Height(f, d + east * eps) - Height(f, d - east * eps)) / step;
        double gN = (Height(f, d + north * eps) - Height(f, d - north * eps)) / step;
        return (d - (east * gE + north * gN) * exaggeration).Normalized();
    }

    internal static double Height(TerrainField f, Vec v)
    {
        Vec u = v.Normalized();
        return f.Height(u.X, u.Y, u.Z);
    }

    /// <summary>Unit direction at latitude/longitude (radians): latitude = asin(y), longitude = atan2(z, x).</summary>
    internal static Vec Dir(double lat, double lon) =>
        new Vec(Math.Cos(lat) * Math.Cos(lon), Math.Sin(lat), Math.Cos(lat) * Math.Sin(lon));

    /// <summary>Local east (increasing longitude) and north at unit direction <paramref name="d"/>.</summary>
    internal static void Frame(Vec d, out Vec east, out Vec north)
    {
        double r = Math.Sqrt(d.X * d.X + d.Z * d.Z); // cos latitude
        if (r < 1e-9)
        {
            east = new Vec(0, 0, 1);
            north = new Vec(-Math.Sign(d.Y), 0, 0);
            return;
        }
        east = new Vec(-d.Z / r, 0, d.X / r);
        north = new Vec(-d.Y * d.X / r, r, -d.Y * d.Z / r);
    }

    internal static double ToLinear(double c) => Math.Pow(Math.Clamp(c, 0, 1), 2.2);
    internal static double ToSrgb(double c) => Math.Pow(Math.Clamp(c, 0, 1), 1 / 2.2);

    // ---- biome colours ----

    private static readonly Dictionary<string, Vec> BiomeColors = new Dictionary<string, Vec>
    {
        ["Water"] = Rgb(40, 90, 200),
        ["Shores"] = Rgb(235, 215, 140),
        ["Polar Ice"] = Rgb(245, 248, 255),
        ["Polar Frost"] = Rgb(200, 225, 240),
        ["Craters"] = Rgb(120, 70, 160),
        ["Mountains"] = Rgb(150, 55, 40),
        ["Ridges"] = Rgb(150, 55, 40),
        ["Lowlands"] = Rgb(60, 150, 70),
        ["Lava Plains"] = Rgb(60, 150, 70),
        ["Ice Plains"] = Rgb(60, 150, 70),
        ["Midlands"] = Rgb(205, 185, 60),
        ["Basalt Fields"] = Rgb(205, 185, 60),
        ["Highlands"] = Rgb(215, 120, 40),
    };

    private static Vec BiomeColor(string name) => BiomeColors.TryGetValue(name, out Vec c) ? c : Rgb(255, 0, 255);

    private static Vec Rgb(int r, int g, int b) => new Vec(r / 255.0, g / 255.0, b / 255.0);

    private static string Hex(Vec c) =>
        "#" + ((int)Math.Round(c.X * 255)).ToString("X2", Inv) + ((int)Math.Round(c.Y * 255)).ToString("X2", Inv) +
        ((int)Math.Round(c.Z * 255)).ToString("X2", Inv);

    // ---- index.txt ----

    private static void Describe(StringBuilder sb, string name, int number, Candidate c, TerrainField field, MapStats st, double slopeScale)
    {
        SurfaceSpec s = field.Spec;
        KspBodySpec k = c.Ksp;
        string role = c.Body.Id.Depth >= 2 ? "moon" : "planet";
        sb.AppendLine($"{name} (cell {number})  {c.Body.Kind} {role}, {c.Variant}  \"{c.Body.DisplayName}\" in {c.SystemName}  {c.Body.Id}");
        string atm = k.Atmosphere == null
            ? "no"
            : $"yes ({Fmt(k.Atmosphere.PressureSeaLevelKPa, "0.##")} kPa, {Fmt(k.Atmosphere.DepthM / 1000, "0.#")} km deep" +
              (k.Atmosphere.ContainsOxygen ? ", oxygen)" : ")");
        sb.AppendLine($"  radius {Fmt(k.RadiusM / 1000, "0.#")} km, gravity {Fmt(k.GeeAsl, "0.###")} g, atmosphere {atm}, " +
                      $"T_eq {Fmt(c.Body.EquilibriumTempK, "0")} K; slopes drawn x{Fmt(slopeScale, "0.#")}");
        sb.AppendLine($"  heights: spec {Fmt(s.MinHeightM, "0")} .. {Fmt(s.MaxHeightM, "0")} m, map {Fmt(st.MinM, "0")} .. {Fmt(st.MaxM, "0")} m, " +
                      $"bands {Fmt(s.BandLowM, "0")} .. {Fmt(s.BandHighM, "0")} m; at clamp: {Pct(st.ClampLowArea, st.Area, "0.00")} low, " +
                      $"{Pct(st.ClampHighArea, st.Area, "0.00")} high" + (s.HasOcean ? $"; water {Pct(st.WaterArea, st.Area)} of area" : ""));
        sb.AppendLine($"  terrain: continents f {Fmt(s.ContinentFrequency, "0.00")} x{s.ContinentOctaves} gain {Fmt(s.ContinentGain, "0.00")} " +
                      $"amp {Fmt(s.ContinentAmplitudeM, "0")} m; " +
                      (s.HasMountains
                          ? $"mountains amp {Fmt(s.MountainAmplitudeM, "0")} m x{s.MountainOctaves} above {Fmt(s.MountainThreshold, "0.00")}; "
                          : "no mountains; ") +
                      (s.HasCraters
                          ? $"craters {s.CraterScales} scales, presence {Fmt(s.CraterPresence, "0.00")}, depth x{Fmt(s.CraterDepthScale, "0.00")}; "
                          : "no craters; ") +
                      (s.HasPolarCaps ? $"polar caps above |sin lat| {Fmt(s.PolarCapStart, "0.00")}" : "no polar caps") +
                      $"; accent {Fmt(s.AccentAmount, "0.00")}");
        var biomes = new List<string>();
        for (int b = 0; b < field.Biomes.Count; b++) biomes.Add($"{field.Biomes[b]} {Pct(st.BiomeArea[b], st.Area)}");
        sb.AppendLine("  biomes: " + string.Join(", ", biomes));
        sb.AppendLine($"  files: {name}-map.png {name}-globe.png {name}-biomes.png");
        sb.AppendLine();
    }

    private static string Fmt(double v, string format) => v.ToString(format, Inv);
    private static string Pct(double part, double whole, string format = "0.0") =>
        (whole > 0 ? 100 * part / whole : 0).ToString(format, Inv) + "%";

    // ---- command line ----

    private static Options Parse(string[] args)
    {
        var o = new Options();
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            if (!a.StartsWith("--", StringComparison.Ordinal))
            {
                if (o.OutDir.Length > 0) throw new ArgumentException("more than one output folder given");
                o.OutDir = a;
                continue;
            }
            if (a == "--ground")
            {
                o.Ground = true;
                continue;
            }
            if (a == "--landforms")
            {
                o.Landforms = true;
                continue;
            }
            if (a == "--realism")
            {
                o.Realism = true;
                continue;
            }
            if (a == "--ground-zoom")
            {
                o.GroundZoom = true;
                continue;
            }
            if (a == "--stubs")
            {
                o.Stubs = true;
                continue;
            }
            if (i + 1 >= args.Length) throw new ArgumentException(a + " needs a value");
            string v = args[++i];
            switch (a)
            {
                case "--per-kind": o.PerKind = int.Parse(v, Inv); break;
                case "--exaggeration": o.Exaggeration = double.Parse(v, Inv); break;
                case "--map-width": o.MapWidth = int.Parse(v, Inv) / 2 * 2; break;
                case "--globe-size": o.GlobeSize = int.Parse(v, Inv); break;
                case "--max-stars": o.MaxStars = int.Parse(v, Inv); break;
                case "--per-style": o.PerStyle = int.Parse(v, Inv); break;
                case "--ground-size": o.GroundSize = int.Parse(v, Inv); break;
                case "--seed":
                    o.Seed = v.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                        ? ulong.Parse(v.Substring(2), NumberStyles.HexNumber, Inv)
                        : ulong.Parse(v, Inv);
                    break;
                case "--sector":
                    long[] p = v.Split(',').Select(t => long.Parse(t, Inv)).ToArray();
                    if (p.Length != 3) throw new ArgumentException("--sector wants x,y,z");
                    o.Sector = new SectorCoord(p[0], p[1], p[2]);
                    break;
                case "--feature": o.Features = v.Split(',').Select(t => t.Trim()).Where(t => t.Length > 0).ToList(); break;
                case "--feature-version": o.FeatureVersion = int.Parse(v, Inv); break;
                case "--compare":
                    o.CompareVersions = v.Split(',').Select(t => int.Parse(t.Trim(), Inv)).ToArray();
                    if (o.CompareVersions.Length != 2) throw new ArgumentException("--compare wants two versions, A,B");
                    break;
                case "--landform-only": o.LandformOnly = v.Split(',').Select(t => t.Trim().ToLowerInvariant()).ToList(); break;
                case "--kinds":
                    o.Kinds = v.Split(',').Select(t => Enum.Parse<BodyKind>(t.Trim(), ignoreCase: true)).ToList();
                    if (o.Kinds.Any(k => !SolidKinds.Contains(k))) throw new ArgumentException("--kinds takes solid kinds only: " + string.Join(",", SolidKinds));
                    break;
                default: throw new ArgumentException("unknown option " + a);
            }
        }
        if (o.OutDir.Length == 0) throw new ArgumentException("no output folder given");
        if (o.PerKind < 1 || o.MapWidth < 16 || o.GlobeSize < 16) throw new ArgumentException("sizes and counts must be positive");
        return o;
    }
}

internal readonly struct Vec
{
    public readonly double X, Y, Z;

    public Vec(double x, double y, double z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    public static Vec operator +(Vec a, Vec b) => new Vec(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vec operator -(Vec a, Vec b) => new Vec(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Vec operator *(Vec a, double k) => new Vec(a.X * k, a.Y * k, a.Z * k);
    public double Dot(Vec b) => X * b.X + Y * b.Y + Z * b.Z;
    public Vec Normalized() => this * (1 / Math.Sqrt(Dot(this)));
    public static Vec Lerp(Vec a, Vec b, double t) => a + (b - a) * t;
}
