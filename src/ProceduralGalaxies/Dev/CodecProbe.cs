#if PG_AGENT_BRIDGE
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.Persistence;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// Dev-only save codec check (P3): <c>POST /codec-roundtrip</c> maps generated systems in Core and passes every body
    /// through <see cref="BodySpecCodec"/> twice, on the saved node and through its text (<c>ToString</c>, then
    /// <c>ConfigNode.Parse</c>, as a save file goes). Each loaded spec is compared with the original field by field,
    /// bit-exactly (<see cref="BodySpecCodec.Differences"/>), and saving it again must write the same text. Each body
    /// with P3 data is also loaded with the P3 nodes removed, as a save from before P3 holds it. Two hand-made bodies
    /// carry values the generator never makes (NaN with a payload, infinities, −0, subnormals, an all-ones seed, odd
    /// names). Core objects and detached ConfigNodes only: no game state is touched.
    /// <para>Optional body: <c>seed</c> (hex with 0x, or decimal; pass it as a string), <c>sector</c> ("x,y,z"),
    /// <c>stars</c> (default 50; fewer if the sector has fewer). The stars checked are the first ones in the sector
    /// that bring ocean surfaces, moons with an atmosphere and giants (three of each), then the lowest-numbered others;
    /// the reply lists their indices and any kind still short (<c>pass</c> is then false).</para>
    /// </summary>
    internal static class CodecProbe
    {
        private const ulong DefaultSeed = 0x92678FBC1719A9CB;
        private const int DefaultStars = 50;
        private const int MaxStars = 2000;
        /// <summary>How far into the sector to look for stars that bring missing body kinds.</summary>
        private const int ScanLimit = 2000;
        /// <summary>Mapped bodies wanted of each kind: ocean surface, moon with an atmosphere, giant, sky, offsets.</summary>
        private const int Wanted = 3;
        private const int ReportedMismatches = 5;
        private const int ReportedFields = 8;

        internal static object Dispatch(string method, string path, IDictionary<string, object> body)
        {
            switch (method + " " + path)
            {
                case "POST /codec-roundtrip": return RoundTrip(body);
                default: return null;
            }
        }

        private static object RoundTrip(IDictionary<string, object> body)
        {
            ulong seed = DefaultSeed;
            string seedText = Str(body, "seed");
            if (seedText != null && !TryParseSeed(seedText, out seed)) return Refuse("bad seed '" + seedText + "'");
            var sector = new SectorCoord(420, 0, 0);
            string sectorText = Str(body, "sector");
            if (sectorText != null && !TryParseSector(sectorText, out sector)) return Refuse("bad sector '" + sectorText + "', expected x,y,z");
            int stars = DefaultStars;
            string starsText = Str(body, "stars");
            if (starsText != null && (!int.TryParse(starsText, NumberStyles.Integer, CultureInfo.InvariantCulture, out stars) ||
                                      stars < 1 || stars > MaxStars))
                return Refuse("stars must be a whole number from 1 to " + MaxStars);

            var total = Stopwatch.StartNew();
            var sectors = new SectorGenerator(seed, GalaxyParameters.Default);
            var systems = new SystemGenerator(GalaxyParameters.Default);
            var mapper = new KspMapper(ScaleProfile.Stock, PoolLimits.Default);
            int inSector = sectors.StarCount(sector);

            var generated = new Check();
            var mapErrors = new List<object>();
            var picked = new List<object>();
            var chosen = new HashSet<int>();
            var mapClock = new Stopwatch();

            void MapAndCheck(int index, StarSystemData sys)
            {
                chosen.Add(index);
                picked.Add(index);
                MaterializeSpec spec;
                mapClock.Start();
                try
                {
                    spec = mapper.Map(sys);
                }
                catch (Exception e)
                {
                    mapErrors.Add("star " + index + ": " + e.GetType().Name + ": " + e.Message);
                    return;
                }
                finally
                {
                    mapClock.Stop();
                }
                foreach (KspBodySpec b in spec.Bodies) generated.Body(b);
            }

            // First the stars that bring what is still short (ocean surfaces, moons with air, giants), scanning the sector
            // in order; then the lowest-numbered others, up to the requested count. Generating a system is cheap, mapping
            // it (terrain bounds) is not, so only chosen systems are mapped.
            int scanLimit = Math.Min(inSector, ScanLimit);
            for (int i = 0; i < scanLimit && chosen.Count < stars && Missing(generated).Count > 0; i++)
            {
                StarSystemData sys = systems.Generate(sectors.GenerateStar(sector, i));
                if (Offers(sys, generated)) MapAndCheck(i, sys);
            }
            for (int i = 0; i < inSector && chosen.Count < stars; i++)
                if (!chosen.Contains(i)) MapAndCheck(i, systems.Generate(sectors.GenerateStar(sector, i)));

            var edge = new Check();
            foreach (KspBodySpec b in EdgeBodies(seed, sector)) edge.Body(b);

            List<object> missing = Missing(generated);
            return new Dictionary<string, object>
            {
                { "ok", true },
                { "pass", generated.Clean && edge.Clean && mapErrors.Count == 0 && missing.Count == 0 && generated.Bodies > 0 },
                { "seed", "0x" + seed.ToString("X16", CultureInfo.InvariantCulture) },
                { "sector", sector.X + "," + sector.Y + "," + sector.Z },
                { "starsInSector", inSector },
                { "starsChecked", picked },
                { "mapErrors", mapErrors },
                { "missingCoverage", missing },
                { "generated", generated.Summary() },
                { "edge", edge.Summary() },
                { "mapMs", mapClock.ElapsedMilliseconds },
                { "codecMs", generated.Clock.ElapsedMilliseconds + edge.Clock.ElapsedMilliseconds },
                { "totalMs", total.ElapsedMilliseconds },
            };
        }

        private static List<object> Missing(Check c)
        {
            var missing = new List<object>();
            if (c.Oceans < Wanted) missing.Add("ocean surfaces: " + c.Oceans + " of " + Wanted);
            if (c.MoonsWithAtmosphere < Wanted) missing.Add("moons with an atmosphere: " + c.MoonsWithAtmosphere + " of " + Wanted);
            if (c.Giants < Wanted) missing.Add("giants: " + c.Giants + " of " + Wanted);
            if (c.Skies < Wanted) missing.Add("skies: " + c.Skies + " of " + Wanted);
            if (c.Offsets < Wanted) missing.Add("temperature offsets: " + c.Offsets + " of " + Wanted);
            if (c.Rings < Wanted) missing.Add("rings: " + c.Rings + " of " + Wanted);
            return missing;
        }

        /// <summary>Whether the generated system has a body of a kind the check has seen mapped too few times.</summary>
        private static bool Offers(StarSystemData sys, Check c)
        {
            foreach (BodyData p in sys.Planets)
            {
                if (c.Oceans < Wanted && p.Kind == BodyKind.Ocean) return true;
                if (c.Giants < Wanted && p.IsGiant) return true;
                if (c.Rings < Wanted && p.Rings != null) return true;
                if ((c.Skies < Wanted || c.Offsets < Wanted) && p.Atmosphere != null) return true;
                foreach (BodyData m in p.Moons)
                    if (c.MoonsWithAtmosphere < Wanted && m.Atmosphere != null) return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ checks

        private sealed class Check
        {
            public int Bodies, Mismatched, LoadErrors, ResaveChanged, LegacyChecked, LegacyFailures;
            public int Surfaces, Skies, Offsets, Oceans, MoonsWithAtmosphere, Giants, Rings;
            public readonly Stopwatch Clock = new Stopwatch();
            private readonly Dictionary<string, object> roles = new Dictionary<string, object>();
            private readonly List<object> first = new List<object>();
            private bool bad;

            public bool Clean => Mismatched == 0 && LoadErrors == 0 && ResaveChanged == 0 && LegacyFailures == 0;

            public void Body(KspBodySpec b)
            {
                Clock.Start();
                try
                {
                    Count(b);
                    bad = false;
                    ConfigNode node = BodySpecCodec.Save(b);
                    string text = node.ToString();
                    Pass("node", b, node, text);
                    ConfigNode parsed = ConfigNode.Parse(text)?.GetNode(BodySpecCodec.NodeName);
                    if (parsed == null)
                    {
                        LoadErrors++;
                        Report(b, "text", new List<string> { "no BODY node after ConfigNode.Parse" });
                    }
                    else
                    {
                        Pass("text", b, parsed, text);
                        Legacy(b, text);
                    }
                    if (bad) Mismatched++;
                }
                finally
                {
                    Clock.Stop();
                }
            }

            private void Count(KspBodySpec b)
            {
                Bodies++;
                string role = b.Role.ToString();
                roles[role] = (roles.TryGetValue(role, out object n) ? (int)n : 0) + 1;
                SurfaceSpec surface = b.Appearance?.Surface;
                if (surface != null) Surfaces++;
                if (surface != null && surface.HasOcean) Oceans++;
                if (b.Appearance?.Atmosphere != null) Skies++;
                if (b.Appearance?.Ring != null) Rings++;
                if (b.Atmosphere?.TemperatureOffsets != null) Offsets++;
                if (b.Role == KspBodyRole.Moon && b.Atmosphere != null) MoonsWithAtmosphere++;
                if (!b.IsStar && !b.HasSolidSurface) Giants++;
            }

            /// <summary>Loads <paramref name="node"/>, compares it with <paramref name="b"/>, and saves it again.</summary>
            private void Pass(string pass, KspBodySpec b, ConfigNode node, string text)
            {
                KspBodySpec back = BodySpecCodec.Load(node, out string error);
                if (back == null)
                {
                    LoadErrors++;
                    Report(b, pass, new List<string> { "load failed: " + error });
                    return;
                }
                List<string> diff = BodySpecCodec.Differences(b, back);
                if (diff.Count > 0)
                {
                    bad = true;
                    Report(b, pass, diff);
                }
                if (BodySpecCodec.Save(back).ToString() != text)
                {
                    ResaveChanged++;
                    Report(b, pass, new List<string> { "saving the loaded spec wrote different text" });
                }
            }

            /// <summary>A save from before P3: the same node without TEMPERATURE_OFFSETS, SURFACE and SKY.</summary>
            private void Legacy(KspBodySpec b, string text)
            {
                // A save from before P3: no surface, sky, temperature offsets or rings.
                bool hasP3 = b.Appearance?.Surface != null || b.Appearance?.Atmosphere != null || b.Atmosphere?.TemperatureOffsets != null;
                if (hasP3)
                {
                    LegacyChecked++;
                    ConfigNode old = ConfigNode.Parse(text).GetNode(BodySpecCodec.NodeName);
                    old.RemoveNodes("SURFACE");
                    old.RemoveNodes("SKY");
                    old.RemoveNodes("RING");
                    old.GetNode("ATMOSPHERE")?.RemoveNodes("TEMPERATURE_OFFSETS");
                    KspBodySpec back = BodySpecCodec.Load(old, out string error);
                    var problems = new List<string>();
                    if (back == null) problems.Add("load failed: " + error);
                    else
                    {
                        if (back.Appearance != null) problems.Add("appearance not null");
                        if (back.Atmosphere?.TemperatureOffsets != null) problems.Add("temperature offsets not null");
                        foreach (string field in BodySpecCodec.Differences(b, back))
                            if (field != "surface" && field != "sky" && field != "ring" && field != "atmosphere.temperatureOffsets") problems.Add(field);
                    }
                    if (problems.Count > 0)
                    {
                        LegacyFailures++;
                        Report(b, "legacy", problems);
                    }
                }

                // A save from P3 (before rings, step 7 of P5): everything but the ring comes back.
                if (b.Appearance?.Ring == null) return;
                LegacyChecked++;
                ConfigNode p3 = ConfigNode.Parse(text).GetNode(BodySpecCodec.NodeName);
                p3.RemoveNodes("RING");
                KspBodySpec noRing = BodySpecCodec.Load(p3, out string why);
                var issues = new List<string>();
                if (noRing == null) issues.Add("load failed: " + why);
                else
                {
                    if (noRing.Appearance?.Ring != null) issues.Add("ring not null");
                    foreach (string field in BodySpecCodec.Differences(b, noRing))
                        if (field != "ring") issues.Add(field);
                }
                if (issues.Count == 0) return;
                LegacyFailures++;
                Report(b, "legacy-p3", issues);
            }

            private void Report(KspBodySpec b, string pass, List<string> fields)
            {
                if (first.Count >= ReportedMismatches) return;
                var shown = new List<object>();
                for (int i = 0; i < fields.Count && i < ReportedFields; i++) shown.Add(fields[i]);
                first.Add(new Dictionary<string, object>
                {
                    { "body", b.Id.ToString() },
                    { "name", b.DisplayName },
                    { "pass", pass },
                    { "fields", shown },
                    { "fieldCount", fields.Count },
                });
            }

            public Dictionary<string, object> Summary() => new Dictionary<string, object>
            {
                { "bodiesChecked", Bodies },
                { "mismatches", Mismatched },
                { "loadErrors", LoadErrors },
                { "resaveChanged", ResaveChanged },
                { "legacyChecked", LegacyChecked },
                { "legacyFailures", LegacyFailures },
                { "firstMismatches", first },
                { "surfaces", Surfaces },
                { "skies", Skies },
                { "rings", Rings },
                { "temperatureOffsets", Offsets },
                { "oceanSurfaces", Oceans },
                { "moonsWithAtmosphere", MoonsWithAtmosphere },
                { "giants", Giants },
                { "roles", roles },
            };
        }

        // ------------------------------------------------------------------ hand-made bodies

        /// <summary>Values the generator never makes, to test the encoding itself; the specs need not be valid bodies.</summary>
        private static IEnumerable<KspBodySpec> EdgeBodies(ulong seed, SectorCoord sector)
        {
            double nan = BitConverter.Int64BitsToDouble(0x7FF8000000000123);              // quiet NaN with a payload
            double negNan = BitConverter.Int64BitsToDouble(unchecked((long)0xFFF8000000000000));
            double negZero = BitConverter.Int64BitsToDouble(unchecked((long)0x8000000000000000));
            double sub = BitConverter.Int64BitsToDouble(1);                                 // smallest subnormal
            double inf = double.PositiveInfinity, negInf = double.NegativeInfinity;

            var curve = new List<CurveKey>
            {
                new CurveKey(negZero, nan, inf, negInf),
                new CurveKey(sub, -sub, double.MaxValue, double.MinValue),
                new CurveKey(0.1, 1.0 / 3, -0.30000000000000004, negNan),
            };
            var single = new List<CurveKey> { new CurveKey(1, 2, 3, 4) };
            var empty = new List<CurveKey>();
            var offsets = new KspTemperatureOffsets(latitudeBias: curve, latitudeSunMult: empty, axialSunBias: single,
                axialSunMult: curve, altitudeSunMult: empty, eccentricityBias: single);
            var atmosphere = new KspAtmosphereSpec(negZero, sub, nan, 1e-300, -1, true, curve, single, offsets);

            var surface = new SurfaceSpec(
                version: int.MinValue,
                kind: BodyKind.IcyMoon,
                seed: ulong.MaxValue,
                radiusM: negZero,
                continentFrequency: nan,
                continentOctaves: int.MaxValue,
                continentGain: negNan,
                continentAmplitudeM: inf,
                mountainFrequency: negInf,
                mountainOctaves: -1,
                mountainAmplitudeM: sub,
                mountainThreshold: -sub,
                craterFrequency: double.MaxValue,
                craterScales: 0,
                craterPresence: double.MinValue,
                craterDepthScale: double.Epsilon,
                seaLevelOffsetM: -0.30000000000000004,
                hasOcean: true,
                polarCapStart: 1.0 / 3,
                lowColor: new SurfaceColor(negZero, nan, sub),
                midColor: new SurfaceColor(inf, negInf, negNan),
                highColor: new SurfaceColor(0.1, 0.2, 0.30000000000000004),
                accentColor: new SurfaceColor(1, 0, -1),
                polarColor: new SurfaceColor(double.MaxValue, double.MinValue, double.Epsilon),
                seabedColor: new SurfaceColor(2.0 / 3, 5e-324, 1e308),
                accentAmount: 0.7,
                minHeightM: -1e6,
                maxHeightM: 1e6,
                bandLowM: -12.5,
                bandHighM: 12.5,
                biomeMask: -1,
                featureSet: EdgeFeatureSet(negZero, nan, negNan, sub, inf, negInf));
            var sky = new AtmosphereLook(new SurfaceColor(nan, negZero, 1), inf, sub, negNan, 1.0000000000000002);

            var parent = new Vbid(seed, sector, 0, 1);
            yield return new KspBodySpec(new Vbid(seed, sector, 0, 1, 2), parent, KspBodyRole.Moon, "  Edge {moon} // a\tb\n ",
                BodyKind.IcyMoon, true, 600000.0000000001, sub, nan, true, negZero, new KspOrbitSpec(1e9, negZero, inf, negInf, nan, sub, 1e-300),
                double.MaxValue, inf, atmosphere, new[] { 0.0, negZero, sub, nan, inf, negInf, 1e308, -1e-308 }, negNan, 0.1, 0.2,
                new KspStarSpec(negZero, double.MaxValue, sub, StarKind.BlackHole), new BodyAppearance(surface, sky));

            // Sky without a surface, atmosphere without offsets, no parent, orbit or star, an empty warp list and a name
            // of blanks only.
            var plain = new KspAtmosphereSpec(70000, 101.325, 288.15, 0.0289644, 1.4, false, empty, empty);
            yield return new KspBodySpec(new Vbid(seed, sector, 0, 3), null, KspBodyRole.Planet, " \t ", BodyKind.GasGiant, false,
                6e7, 3.5e15, 36000, false, 3.1, null, 2.4e9, 2.5e9, plain, new double[0], 1e5, 1.8e5, 6e5, null,
                new BodyAppearance(null, sky));
        }

        /// <summary>
        /// A FEATURESET (surface features W5) with values selection never makes: out-of-range enum bytes, every theme bit,
        /// NaN with a payload, infinities, −0, subnormals, an all-ones seed, an empty record and the largest SF number.
        /// </summary>
        private static FeatureSet EdgeFeatureSet(double negZero, double nan, double negNan, double sub, double inf, double negInf)
        {
            var character = new BodyCharacter((Busyness)255, (Theme)uint.MaxValue, (Contrast)0, (ReliefCharacter)200, (PaletteFamily)255,
                (MareClass)7, negNan);
            var empty = new FeatureRecord(0, RecordFlags.None, 0, new double[0], new ParamScale[0]);
            var odd = new FeatureRecord(int.MaxValue, (RecordFlags)255, ulong.MaxValue,
                new[] { negZero, nan, negNan, sub, -sub, inf, negInf, double.MaxValue, double.Epsilon, 1.0 / 3 },
                new[] { ParamScale.None, ParamScale.Length, ParamScale.Height, ParamScale.RadialHeight, ParamScale.Direction, ParamScale.Direction,
                        ParamScale.Direction, ParamScale.Count, ParamScale.Count, ParamScale.None });
            var plain = new FeatureRecord(5, RecordFlags.Signature, 0x0123456789ABCDEFUL, new[] { 1500.0, -2.5 },
                new[] { ParamScale.Length, ParamScale.Height });
            return new FeatureSet(character, new[] { odd, plain, empty });
        }

        // ------------------------------------------------------------------ input

        private static bool TryParseSeed(string text, out ulong seed)
        {
            string s = text.Trim();
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                return ulong.TryParse(s.Substring(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out seed);
            return ulong.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out seed);
        }

        private static bool TryParseSector(string text, out SectorCoord sector)
        {
            sector = default(SectorCoord);
            string[] p = text.Split(',');
            if (p.Length != 3 ||
                !long.TryParse(p[0].Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long x) ||
                !long.TryParse(p[1].Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long y) ||
                !long.TryParse(p[2].Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long z))
                return false;
            sector = new SectorCoord(x, y, z);
            return true;
        }

        private static string Str(IDictionary<string, object> body, string key) =>
            body != null && body.TryGetValue(key, out object v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

        private static Dictionary<string, object> Refuse(string reason) =>
            new Dictionary<string, object> { { "ok", false }, { "reason", reason } };
    }
}
#endif
