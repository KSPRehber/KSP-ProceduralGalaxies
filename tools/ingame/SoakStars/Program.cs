using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;

// P3 step 7: 100 systems for the in-game soak. Seed "Kerbal", density 1000, sectors 417..448 along x (the home ring),
// stars in a fixed pseudo-random order. 60 F/G/K, then 40 others covering the hard cases. Mapping with the v2 pool.
if (args.Length > 0 && args[0] == "rocky") { Find.RockyWithAir(); return; }
ulong seed = 0x92678FBC1719A9CBUL;
var gen = new SectorGenerator(seed, GalaxyParameters.Default);
var sysGen = new SystemGenerator(GalaxyParameters.Default);
var quick = new KspMapper(ScaleProfile.Stock, PoolLimits.Default, appearance: false);
var rnd = new Random(1701);
var picked = new List<Dictionary<string, object>>();
var used = new HashSet<string>();
int fgk = 0;
var want = new Dictionary<string, int> { ["whiteDwarf"] = 6, ["brownDwarf"] = 6, ["companion"] = 8, ["ocean"] = 8, ["largest"] = 6, ["mDwarf"] = 6 };
var largest = new List<(int n, Dictionary<string, object> d)>();
for (int tries = 0; tries < 200000 && (fgk < 60 || want.Values.Any(v => v > 0)); tries++)
{
    var sector = new SectorCoord(417 + rnd.Next(32), rnd.Next(-3, 4), 0);
    int count = gen.StarCount(sector);
    if (count == 0) continue;
    var star = gen.GenerateStar(sector, rnd.Next(count));
    string id = star.Id.ToString();
    if (used.Contains(id)) continue;
    var sys = sysGen.Generate(star);
    var spec = quick.Map(sys);
    int planets = spec.Bodies.Count(b => b.Role == KspBodyRole.Planet);
    if (planets == 0) continue;
    bool companion = spec.Bodies.Any(b => b.Role == KspBodyRole.CompanionStar);
    bool ocean = sys.Planets.Any(p => p.Kind == BodyKind.Ocean) && spec.Bodies.Any(b => b.BodyKind == BodyKind.Ocean);
    string cls = star.SpectralClass.ToString();
    string kind = sys.Primary.Kind.ToString();
    string tag = null!;
    bool isFgk = star.SpectralClass is SpectralClass.F or SpectralClass.G or SpectralClass.K;
    if (kind == "WhiteDwarf" && want["whiteDwarf"] > 0) tag = "whiteDwarf";
    else if (kind == "BrownDwarf" && want["brownDwarf"] > 0) tag = "brownDwarf";
    else if (companion && want["companion"] > 0) tag = "companion";
    else if (ocean && want["ocean"] > 0) tag = "ocean";
    else if (cls == "M" && kind == "MainSequence" && want["mDwarf"] > 0) tag = "mDwarf";
    else if (isFgk && kind == "MainSequence" && fgk < 60) tag = "FGK";
    var d = new Dictionary<string, object> { ["star"] = id, ["class"] = cls, ["kind"] = kind, ["bodies"] = spec.Bodies.Count, ["planets"] = planets,
        ["moons"] = spec.Bodies.Count(b => b.Role == KspBodyRole.Moon), ["companion"] = companion, ["ocean"] = ocean };
    if (isFgk) largest.Add((spec.Bodies.Count, d));
    if (tag == null) continue;
    d["tag"] = tag; used.Add(id); picked.Add(d);
    if (tag == "FGK") fgk++; else want[tag]--;
}
foreach (var (n, d) in largest.OrderByDescending(x => x.n).Where(x => !used.Contains((string)x.d["star"])).Take(want["largest"]))
{
    d["tag"] = "largest"; used.Add((string)d["star"]); picked.Add(d);
}
Console.WriteLine(JsonSerializer.Serialize(picked));
Console.Error.WriteLine($"{picked.Count} systems: " + string.Join(", ", picked.GroupBy(p => p["tag"]).Select(g => g.Key + " " + g.Count())) +
    $"; bodies max {picked.Max(p => (int)p["bodies"])}, mean {picked.Average(p => (int)p["bodies"]):F1}");
