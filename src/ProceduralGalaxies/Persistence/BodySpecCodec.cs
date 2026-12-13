using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Persistence
{
    /// <summary>
    /// Saves a <see cref="KspBodySpec"/> into a <c>BODY</c> ConfigNode and reads it back bit-exactly: every double is
    /// written as its IEEE bit pattern (<see cref="DoubleCodec.ToBits"/>) with the readable value as a comment.
    /// Materialized values are stored, not regenerated (research 00 §4), so a generator change cannot move a body
    /// under a parked vessel.
    /// <para>Layout: <c>BODY</c> holds the body's values and the child nodes <c>BODY_ORBIT</c>, <c>ATMOSPHERE</c> (with
    /// <c>TEMPERATURE_OFFSETS</c>), <c>STAR</c>, <c>SURFACE</c> (<see cref="SurfaceSpec"/>), <c>SKY</c>
    /// (<see cref="AtmosphereLook"/>) and <c>RING</c> (<see cref="RingLook"/>). Each child node is written only when its
    /// object exists, so a save made before P3 (no <c>TEMPERATURE_OFFSETS</c>, <c>SURFACE</c> or <c>SKY</c>) or P5 (no
    /// <c>RING</c>) loads with those left null. Integers are invariant
    /// decimal, the surface seed is hex, enums are names, and a colour is three bit patterns.</para>
    /// <para>Objects with many parameters of one type are rebuilt with named arguments, so a reordered constructor fails
    /// to compile instead of loading values into the wrong fields.</para>
    /// </summary>
    public static class BodySpecCodec
    {
        public const string NodeName = "BODY";

        // ------------------------------------------------------------------ save

        public static ConfigNode Save(KspBodySpec s)
        {
            var n = new ConfigNode(NodeName);
            n.AddValue("id", s.Id.ToString());
            if (s.Parent != null) n.AddValue("parent", s.Parent.ToString());
            n.AddValue("role", s.Role.ToString());
            n.AddValue("displayName", SafeText(s.DisplayName));
            if (s.BodyKind.HasValue) n.AddValue("bodyKind", s.BodyKind.Value.ToString());
            n.AddValue("hasSolidSurface", s.HasSolidSurface);
            D(n, "radius", s.RadiusM);
            D(n, "gravParameter", s.GravParameter);
            D(n, "rotationPeriod", s.RotationPeriodS);
            n.AddValue("tidallyLocked", s.TidallyLocked);
            D(n, "axialTilt", s.AxialTiltDeg);
            D(n, "sphereOfInfluence", s.SphereOfInfluenceM);
            D(n, "hillSphere", s.HillSphereM);
            n.AddValue("timeWarpAltitudeLimits", JoinBits(s.TimeWarpAltitudeLimits));
            D(n, "inverseRotThresholdAltitude", s.InverseRotThresholdAltitudeM);
            D(n, "flyingAltitudeThreshold", s.FlyingAltitudeThresholdM);
            D(n, "spaceAltitudeThreshold", s.SpaceAltitudeThresholdM);

            if (s.Orbit != null)
            {
                ConfigNode o = n.AddNode("BODY_ORBIT");
                D(o, "sma", s.Orbit.SemiMajorAxisM);
                D(o, "ecc", s.Orbit.Eccentricity);
                D(o, "inc", s.Orbit.InclinationDeg);
                D(o, "lan", s.Orbit.AscendingNodeDeg);
                D(o, "argPe", s.Orbit.ArgPeriapsisDeg);
                D(o, "meanAnomalyAtEpoch", s.Orbit.MeanAnomalyAtEpochRad);
                D(o, "period", s.Orbit.PeriodS);
            }

            if (s.Atmosphere != null)
            {
                KspAtmosphereSpec a = s.Atmosphere;
                ConfigNode an = n.AddNode("ATMOSPHERE");
                D(an, "depth", a.DepthM);
                D(an, "pressureSeaLevel", a.PressureSeaLevelKPa);
                D(an, "temperatureSeaLevel", a.TemperatureSeaLevelK);
                D(an, "molarMass", a.MolarMass);
                D(an, "adiabaticIndex", a.AdiabaticIndex);
                an.AddValue("containsOxygen", a.ContainsOxygen);
                Keys(an, "pressureKey", a.PressureCurve);
                Keys(an, "temperatureKey", a.TemperatureCurve);
                if (a.TemperatureOffsets != null)
                {
                    KspTemperatureOffsets t = a.TemperatureOffsets;
                    ConfigNode tn = an.AddNode("TEMPERATURE_OFFSETS");
                    Keys(tn, "latitudeBiasKey", t.LatitudeBias);
                    Keys(tn, "latitudeSunMultKey", t.LatitudeSunMult);
                    Keys(tn, "axialSunBiasKey", t.AxialSunBias);
                    Keys(tn, "axialSunMultKey", t.AxialSunMult);
                    Keys(tn, "altitudeSunMultKey", t.AltitudeSunMult);
                    Keys(tn, "eccentricityBiasKey", t.EccentricityBias);
                }
            }

            if (s.Star != null)
            {
                ConfigNode sn = n.AddNode("STAR");
                D(sn, "temperature", s.Star.TemperatureK);
                D(sn, "luminosity", s.Star.LuminosityW);
                D(sn, "fluxAtReference", s.Star.FluxAtReferenceWm2);
                sn.AddValue("kind", s.Star.Kind.ToString());
            }

            if (s.Appearance?.Surface != null) SaveSurface(n.AddNode("SURFACE"), s.Appearance.Surface);
            if (s.Appearance?.Atmosphere != null) SaveSky(n.AddNode("SKY"), s.Appearance.Atmosphere);
            if (s.Appearance?.Ring != null) SaveRing(n.AddNode("RING"), s.Appearance.Ring);
            return n;
        }

        private static void SaveSurface(ConfigNode n, SurfaceSpec f)
        {
            n.AddValue("version", Invariant(f.Version));
            n.AddValue("kind", f.Kind.ToString());
            n.AddValue("seed", Hex(f.Seed));
            D(n, "radius", f.RadiusM);
            D(n, "continentFrequency", f.ContinentFrequency);
            n.AddValue("continentOctaves", Invariant(f.ContinentOctaves));
            D(n, "continentGain", f.ContinentGain);
            D(n, "continentAmplitude", f.ContinentAmplitudeM);
            D(n, "mountainFrequency", f.MountainFrequency);
            n.AddValue("mountainOctaves", Invariant(f.MountainOctaves));
            D(n, "mountainAmplitude", f.MountainAmplitudeM);
            D(n, "mountainThreshold", f.MountainThreshold);
            D(n, "craterFrequency", f.CraterFrequency);
            n.AddValue("craterScales", Invariant(f.CraterScales));
            D(n, "craterPresence", f.CraterPresence);
            D(n, "craterDepthScale", f.CraterDepthScale);
            D(n, "seaLevelOffset", f.SeaLevelOffsetM);
            n.AddValue("hasOcean", f.HasOcean);
            D(n, "polarCapStart", f.PolarCapStart);
            Rgb(n, "lowColor", f.LowColor);
            Rgb(n, "midColor", f.MidColor);
            Rgb(n, "highColor", f.HighColor);
            Rgb(n, "accentColor", f.AccentColor);
            Rgb(n, "polarColor", f.PolarColor);
            Rgb(n, "seabedColor", f.SeabedColor);
            D(n, "accentAmount", f.AccentAmount);
            D(n, "minHeight", f.MinHeightM);
            D(n, "maxHeight", f.MaxHeightM);
            D(n, "bandLow", f.BandLowM);
            D(n, "bandHigh", f.BandHighM);
            n.AddValue("biomeMask", Invariant(f.BiomeMask));
            n.AddValue("style", f.Style.ToString());
            SurfaceFeatures x = f.Features;
            if (x.Any)
            {
                ConfigNode fx = n.AddNode("FEATURES");
                fx.AddValue("volcanoes", Invariant(x.VolcanoCount));
                D(fx, "volcanoHeight", x.VolcanoHeightM);
                fx.AddValue("basins", Invariant(x.BasinCount));
                D(fx, "basinDepth", x.BasinDepthM);
                fx.AddValue("canyons", Invariant(x.CanyonCount));
                D(fx, "canyonDepth", x.CanyonDepthM);
            }
            SurfaceLandforms lf = f.Landforms;
            if (lf.Any) // looks phase B6 candidates; surfaces without them write nothing
            {
                ConfigNode ln = n.AddNode("LANDFORMS");
                ln.AddValue("duneFields", Invariant(lf.DuneFieldCount));
                D(ln, "duneHeight", lf.DuneHeightM);
                ln.AddValue("mesaFields", Invariant(lf.MesaFieldCount));
                D(ln, "mesaHeight", lf.MesaHeightM);
                ln.AddValue("rifts", Invariant(lf.RiftCount));
                D(ln, "riftDepth", lf.RiftDepthM);
                ln.AddValue("rayCraters", Invariant(lf.RayCraterCount));
                D(ln, "rayCraterRadius", lf.RayCraterRadiusM);
                D(ln, "rayCraterDepth", lf.RayCraterDepthM);
                ln.AddValue("ventFields", Invariant(lf.VentFieldCount));
                D(ln, "ventDepth", lf.VentDepthM);
                ln.AddValue("ventDarkFans", lf.VentDarkFans);
                ln.AddValue("lavaLakes", Invariant(lf.LavaLakeCount));
                D(ln, "lavaLakeFill", lf.LavaLakeFill);
            }
            // Surface features W5: the selected features and the body character (version 5 and later); none writes nothing.
            if (f.FeatureSet.Any)
            {
                ConfigNode fs = n.AddNode(FeatureSetCodec.NodeName);
                foreach (var (key, value, comment) in FeatureSetCodec.Encode(f.FeatureSet))
                    fs.AddValue(key, value, comment);
            }
        }

        private static void SaveSky(ConfigNode n, AtmosphereLook sky)
        {
            Rgb(n, "skyColor", sky.SkyColor);
            D(n, "waveLengthR", sky.WaveLengthR);
            D(n, "waveLengthG", sky.WaveLengthG);
            D(n, "waveLengthB", sky.WaveLengthB);
            D(n, "scaleToApply", sky.ScaleToApply);
            n.AddValue("rules", Invariant(sky.RulesVersion));
        }

        private static void SaveRing(ConfigNode n, RingLook ring)
        {
            D(n, "inner", ring.InnerRadiusM);
            D(n, "outer", ring.OuterRadiusM);
            Rgb(n, "color", ring.Color);
            D(n, "opacity", ring.Opacity);
            D(n, "forwardScatter", ring.ForwardScatter);
            n.AddValue("style", ring.Style.ToString());
            n.AddValue("seed", Hex(ring.Seed));
        }

        // ------------------------------------------------------------------ load

        /// <summary>Rebuilds a spec from a <c>BODY</c> node. Returns null and sets <paramref name="error"/> on any problem.</summary>
        public static KspBodySpec Load(ConfigNode n, out string error)
        {
            error = null;
            try
            {
                if (!Vbid.TryParse(n.GetValue("id"), out Vbid id)) return Fail("bad id '" + n.GetValue("id") + "'", out error);
                Vbid parent = null;
                string parentText = n.GetValue("parent");
                if (parentText != null && !Vbid.TryParse(parentText, out parent)) return Fail("bad parent '" + parentText + "'", out error);
                if (!TryEnum(n.GetValue("role"), out KspBodyRole role)) return Fail("bad role", out error);
                BodyKind? kind = null;
                string kindText = n.GetValue("bodyKind");
                if (kindText != null)
                {
                    if (!TryEnum(kindText, out BodyKind k)) return Fail("bad bodyKind '" + kindText + "'", out error);
                    kind = k;
                }

                var r = new Reader(n);
                bool solid = r.Bool("hasSolidSurface");
                double radius = r.D("radius"), gm = r.D("gravParameter"), rot = r.D("rotationPeriod");
                bool locked = r.Bool("tidallyLocked");
                double tilt = r.D("axialTilt"), soi = r.D("sphereOfInfluence"), hill = r.D("hillSphere");
                double[] warp = r.Doubles("timeWarpAltitudeLimits");
                double invRot = r.D("inverseRotThresholdAltitude"), flying = r.D("flyingAltitudeThreshold"), space = r.D("spaceAltitudeThreshold");

                KspOrbitSpec orbit = null;
                ConfigNode on = n.GetNode("BODY_ORBIT");
                if (on != null)
                {
                    var o = new Reader(on);
                    orbit = new KspOrbitSpec(o.D("sma"), o.D("ecc"), o.D("inc"), o.D("lan"), o.D("argPe"), o.D("meanAnomalyAtEpoch"), o.D("period"));
                    r.Merge(o);
                }

                KspAtmosphereSpec atmo = null;
                ConfigNode an = n.GetNode("ATMOSPHERE");
                if (an != null)
                {
                    var a = new Reader(an);
                    KspTemperatureOffsets offsets = null;
                    ConfigNode tn = an.GetNode("TEMPERATURE_OFFSETS");
                    if (tn != null)
                    {
                        var t = new Reader(tn);
                        offsets = new KspTemperatureOffsets(
                            latitudeBias: t.Curve("latitudeBiasKey"),
                            latitudeSunMult: t.Curve("latitudeSunMultKey"),
                            axialSunBias: t.Curve("axialSunBiasKey"),
                            axialSunMult: t.Curve("axialSunMultKey"),
                            altitudeSunMult: t.Curve("altitudeSunMultKey"),
                            eccentricityBias: t.Curve("eccentricityBiasKey"));
                        a.Merge(t);
                    }
                    atmo = new KspAtmosphereSpec(a.D("depth"), a.D("pressureSeaLevel"), a.D("temperatureSeaLevel"), a.D("molarMass"),
                        a.D("adiabaticIndex"), a.Bool("containsOxygen"), a.Curve("pressureKey"), a.Curve("temperatureKey"),
                        temperatureOffsets: offsets);
                    r.Merge(a);
                }

                KspStarSpec star = null;
                ConfigNode sn = n.GetNode("STAR");
                if (sn != null)
                {
                    var st = new Reader(sn);
                    if (!TryEnum(sn.GetValue("kind"), out StarKind starKind)) return Fail("bad star kind", out error);
                    star = new KspStarSpec(st.D("temperature"), st.D("luminosity"), st.D("fluxAtReference"), starKind);
                    r.Merge(st);
                }

                SurfaceSpec surface = null;
                ConfigNode fn = n.GetNode("SURFACE");
                if (fn != null)
                {
                    string surfaceKindText = fn.GetValue("kind");
                    if (!TryEnum(surfaceKindText, out BodyKind surfaceKind)) return Fail("bad surface kind '" + surfaceKindText + "'", out error);
                    // Saved before the looks phase (B2): no style, which is Classic.
                    string surfaceStyleText = fn.GetValue("style");
                    SurfaceStyle surfaceStyle = SurfaceStyle.Classic;
                    if (surfaceStyleText != null && !TryEnum(surfaceStyleText, out surfaceStyle)) return Fail("bad surface style '" + surfaceStyleText + "'", out error);
                    // Saved before the looks phase (B3): no FEATURES, which is none.
                    SurfaceFeatures features = SurfaceFeatures.None;
                    ConfigNode fxn = fn.GetNode("FEATURES");
                    if (fxn != null)
                    {
                        var fx = new Reader(fxn);
                        features = new SurfaceFeatures(fx.Int("volcanoes"), fx.D("volcanoHeight"), fx.Int("basins"), fx.D("basinDepth"),
                            fx.Int("canyons"), fx.D("canyonDepth"));
                        r.Merge(fx);
                    }
                    // Saved without landform candidates (looks phase B6): no LANDFORMS, which is none.
                    SurfaceLandforms landforms = SurfaceLandforms.None;
                    ConfigNode lfn = fn.GetNode("LANDFORMS");
                    if (lfn != null)
                    {
                        var lx = new Reader(lfn);
                        landforms = new SurfaceLandforms(lx.Int("duneFields"), lx.D("duneHeight"), lx.Int("mesaFields"), lx.D("mesaHeight"),
                            lx.Int("rifts"), lx.D("riftDepth"), lx.Int("rayCraters"), lx.D("rayCraterRadius"), lx.D("rayCraterDepth"),
                            lx.Int("ventFields"), lx.D("ventDepth"), lx.Bool("ventDarkFans"), lx.Int("lavaLakes"), lx.D("lavaLakeFill"));
                        r.Merge(lx);
                    }
                    // Saved before surface features (version 5): no FEATURESET, which is none.
                    FeatureSet featureSet = FeatureSet.None;
                    ConfigNode fsn = fn.GetNode(FeatureSetCodec.NodeName);
                    if (fsn != null)
                    {
                        var pairs = new List<KeyValuePair<string, string>>();
                        foreach (ConfigNode.Value v in fsn.values) pairs.Add(new KeyValuePair<string, string>(v.name, v.value));
                        if (!FeatureSetCodec.TryDecode(pairs, out featureSet, out string featureError))
                            return Fail("bad " + FeatureSetCodec.NodeName + ": " + featureError, out error);
                    }
                    var f = new Reader(fn);
                    surface = new SurfaceSpec(
                        version: f.Int("version"),
                        kind: surfaceKind,
                        seed: f.Hex("seed"),
                        radiusM: f.D("radius"),
                        continentFrequency: f.D("continentFrequency"),
                        continentOctaves: f.Int("continentOctaves"),
                        continentGain: f.D("continentGain"),
                        continentAmplitudeM: f.D("continentAmplitude"),
                        mountainFrequency: f.D("mountainFrequency"),
                        mountainOctaves: f.Int("mountainOctaves"),
                        mountainAmplitudeM: f.D("mountainAmplitude"),
                        mountainThreshold: f.D("mountainThreshold"),
                        craterFrequency: f.D("craterFrequency"),
                        craterScales: f.Int("craterScales"),
                        craterPresence: f.D("craterPresence"),
                        craterDepthScale: f.D("craterDepthScale"),
                        seaLevelOffsetM: f.D("seaLevelOffset"),
                        hasOcean: f.Bool("hasOcean"),
                        polarCapStart: f.D("polarCapStart"),
                        lowColor: f.Rgb("lowColor"),
                        midColor: f.Rgb("midColor"),
                        highColor: f.Rgb("highColor"),
                        accentColor: f.Rgb("accentColor"),
                        polarColor: f.Rgb("polarColor"),
                        seabedColor: f.Rgb("seabedColor"),
                        accentAmount: f.D("accentAmount"),
                        minHeightM: f.D("minHeight"),
                        maxHeightM: f.D("maxHeight"),
                        bandLowM: f.D("bandLow"),
                        bandHighM: f.D("bandHigh"),
                        biomeMask: f.Int("biomeMask"),
                        style: surfaceStyle,
                        features: features,
                        landforms: landforms,
                        featureSet: featureSet);
                    r.Merge(f);
                }

                AtmosphereLook sky = null;
                ConfigNode kn = n.GetNode("SKY");
                if (kn != null)
                {
                    var sk = new Reader(kn);
                    sky = new AtmosphereLook(
                        skyColor: sk.Rgb("skyColor"),
                        waveLengthR: sk.D("waveLengthR"),
                        waveLengthG: sk.D("waveLengthG"),
                        waveLengthB: sk.D("waveLengthB"),
                        scaleToApply: sk.D("scaleToApply"),
                        // Saved before the dust rules: rules 1, upgraded once here (the sky is cosmetic; the ground is not touched).
                        rulesVersion: kn.HasValue("rules") ? sk.Int("rules") : 1);
                    r.Merge(sk);
                    sky = AtmosphereLook.Upgrade(sky, kind, atmo, surface);
                }

                RingLook ring = null;
                ConfigNode gn = n.GetNode("RING");
                if (gn != null)
                {
                    var rg = new Reader(gn);
                    if (!TryEnum(gn.GetValue("style"), out RingStyle style)) return Fail("RING: bad style '" + gn.GetValue("style") + "'", out error);
                    ring = new RingLook(
                        innerRadiusM: rg.D("inner"),
                        outerRadiusM: rg.D("outer"),
                        color: rg.Rgb("color"),
                        opacity: rg.D("opacity"),
                        forwardScatter: rg.D("forwardScatter"),
                        style: style,
                        seed: rg.Hex("seed"));
                    r.Merge(rg);
                }

                if (r.Error != null) return Fail(r.Error, out error);

                BodyAppearance appearance = surface != null || sky != null || ring != null ? new BodyAppearance(surface, sky, ring) : null;
                return new KspBodySpec(id, parent, role, n.GetValue("displayName") ?? id.ToString(), kind, solid, radius, gm, rot,
                    locked, tilt, orbit, soi, hill, atmo, warp, invRot, flying, space, star, appearance: appearance);
            }
            catch (Exception e)
            {
                error = e.GetType().Name + ": " + e.Message;
                return null;
            }
        }

        /// <summary>
        /// True when two specs match field by field, bit-exactly (<see cref="Differences"/>), and encode to the same node
        /// text.
        /// </summary>
        public static bool SameBits(KspBodySpec a, KspBodySpec b) =>
            a != null && b != null && Differences(a, b).Count == 0 && Save(a).ToString() == Save(b).ToString();

        /// <summary>
        /// The fields in which two specs differ, compared on the Core objects (not through this codec) and bit-exactly
        /// for doubles: names such as <c>radius</c>, <c>surface.lowColor.g</c> or
        /// <c>atmosphere.temperatureOffsets.latitudeBias[2].value</c>. Empty when they match. Two pairs count as equal
        /// because the codec stores them alike: display names that are equal after <see cref="SafeText"/>, and an
        /// appearance with neither surface nor sky against no appearance.
        /// </summary>
        public static List<string> Differences(KspBodySpec a, KspBodySpec b)
        {
            var d = new Diff();
            if (a == null || b == null)
            {
                d.Same("spec", a == null && b == null);
                return d.Names;
            }
            d.Same("id", Equals(a.Id, b.Id));
            d.Same("parent", Equals(a.Parent, b.Parent));
            d.Same("role", a.Role == b.Role);
            d.Same("displayName", SafeText(a.DisplayName) == SafeText(b.DisplayName));
            d.Same("bodyKind", a.BodyKind == b.BodyKind);
            d.Same("hasSolidSurface", a.HasSolidSurface == b.HasSolidSurface);
            d.D("radius", a.RadiusM, b.RadiusM);
            d.D("gravParameter", a.GravParameter, b.GravParameter);
            d.D("rotationPeriod", a.RotationPeriodS, b.RotationPeriodS);
            d.Same("tidallyLocked", a.TidallyLocked == b.TidallyLocked);
            d.D("axialTilt", a.AxialTiltDeg, b.AxialTiltDeg);
            d.D("sphereOfInfluence", a.SphereOfInfluenceM, b.SphereOfInfluenceM);
            d.D("hillSphere", a.HillSphereM, b.HillSphereM);
            d.Doubles("timeWarpAltitudeLimits", a.TimeWarpAltitudeLimits, b.TimeWarpAltitudeLimits);
            d.D("inverseRotThresholdAltitude", a.InverseRotThresholdAltitudeM, b.InverseRotThresholdAltitudeM);
            d.D("flyingAltitudeThreshold", a.FlyingAltitudeThresholdM, b.FlyingAltitudeThresholdM);
            d.D("spaceAltitudeThreshold", a.SpaceAltitudeThresholdM, b.SpaceAltitudeThresholdM);

            if (d.Both("orbit", a.Orbit, b.Orbit))
            {
                KspOrbitSpec x = a.Orbit, y = b.Orbit;
                d.D("orbit.sma", x.SemiMajorAxisM, y.SemiMajorAxisM);
                d.D("orbit.ecc", x.Eccentricity, y.Eccentricity);
                d.D("orbit.inc", x.InclinationDeg, y.InclinationDeg);
                d.D("orbit.lan", x.AscendingNodeDeg, y.AscendingNodeDeg);
                d.D("orbit.argPe", x.ArgPeriapsisDeg, y.ArgPeriapsisDeg);
                d.D("orbit.meanAnomalyAtEpoch", x.MeanAnomalyAtEpochRad, y.MeanAnomalyAtEpochRad);
                d.D("orbit.period", x.PeriodS, y.PeriodS);
            }

            if (d.Both("atmosphere", a.Atmosphere, b.Atmosphere))
            {
                KspAtmosphereSpec x = a.Atmosphere, y = b.Atmosphere;
                d.D("atmosphere.depth", x.DepthM, y.DepthM);
                d.D("atmosphere.pressureSeaLevel", x.PressureSeaLevelKPa, y.PressureSeaLevelKPa);
                d.D("atmosphere.temperatureSeaLevel", x.TemperatureSeaLevelK, y.TemperatureSeaLevelK);
                d.D("atmosphere.molarMass", x.MolarMass, y.MolarMass);
                d.D("atmosphere.adiabaticIndex", x.AdiabaticIndex, y.AdiabaticIndex);
                d.Same("atmosphere.containsOxygen", x.ContainsOxygen == y.ContainsOxygen);
                d.Curve("atmosphere.pressure", x.PressureCurve, y.PressureCurve);
                d.Curve("atmosphere.temperature", x.TemperatureCurve, y.TemperatureCurve);
                if (d.Both("atmosphere.temperatureOffsets", x.TemperatureOffsets, y.TemperatureOffsets))
                {
                    KspTemperatureOffsets p = x.TemperatureOffsets, q = y.TemperatureOffsets;
                    d.Curve("atmosphere.temperatureOffsets.latitudeBias", p.LatitudeBias, q.LatitudeBias);
                    d.Curve("atmosphere.temperatureOffsets.latitudeSunMult", p.LatitudeSunMult, q.LatitudeSunMult);
                    d.Curve("atmosphere.temperatureOffsets.axialSunBias", p.AxialSunBias, q.AxialSunBias);
                    d.Curve("atmosphere.temperatureOffsets.axialSunMult", p.AxialSunMult, q.AxialSunMult);
                    d.Curve("atmosphere.temperatureOffsets.altitudeSunMult", p.AltitudeSunMult, q.AltitudeSunMult);
                    d.Curve("atmosphere.temperatureOffsets.eccentricityBias", p.EccentricityBias, q.EccentricityBias);
                }
            }

            if (d.Both("star", a.Star, b.Star))
            {
                d.D("star.temperature", a.Star.TemperatureK, b.Star.TemperatureK);
                d.D("star.luminosity", a.Star.LuminosityW, b.Star.LuminosityW);
                d.D("star.fluxAtReference", a.Star.FluxAtReferenceWm2, b.Star.FluxAtReferenceWm2);
                d.Same("star.kind", a.Star.Kind == b.Star.Kind);
            }

            if (d.Both("surface", a.Appearance?.Surface, b.Appearance?.Surface))
            {
                SurfaceSpec x = a.Appearance.Surface, y = b.Appearance.Surface;
                d.Same("surface.version", x.Version == y.Version);
                d.Same("surface.kind", x.Kind == y.Kind);
                d.Same("surface.seed", x.Seed == y.Seed);
                d.D("surface.radius", x.RadiusM, y.RadiusM);
                d.D("surface.continentFrequency", x.ContinentFrequency, y.ContinentFrequency);
                d.Same("surface.continentOctaves", x.ContinentOctaves == y.ContinentOctaves);
                d.D("surface.continentGain", x.ContinentGain, y.ContinentGain);
                d.D("surface.continentAmplitude", x.ContinentAmplitudeM, y.ContinentAmplitudeM);
                d.D("surface.mountainFrequency", x.MountainFrequency, y.MountainFrequency);
                d.Same("surface.mountainOctaves", x.MountainOctaves == y.MountainOctaves);
                d.D("surface.mountainAmplitude", x.MountainAmplitudeM, y.MountainAmplitudeM);
                d.D("surface.mountainThreshold", x.MountainThreshold, y.MountainThreshold);
                d.D("surface.craterFrequency", x.CraterFrequency, y.CraterFrequency);
                d.Same("surface.craterScales", x.CraterScales == y.CraterScales);
                d.D("surface.craterPresence", x.CraterPresence, y.CraterPresence);
                d.D("surface.craterDepthScale", x.CraterDepthScale, y.CraterDepthScale);
                d.D("surface.seaLevelOffset", x.SeaLevelOffsetM, y.SeaLevelOffsetM);
                d.Same("surface.hasOcean", x.HasOcean == y.HasOcean);
                d.D("surface.polarCapStart", x.PolarCapStart, y.PolarCapStart);
                d.Rgb("surface.lowColor", x.LowColor, y.LowColor);
                d.Rgb("surface.midColor", x.MidColor, y.MidColor);
                d.Rgb("surface.highColor", x.HighColor, y.HighColor);
                d.Rgb("surface.accentColor", x.AccentColor, y.AccentColor);
                d.Rgb("surface.polarColor", x.PolarColor, y.PolarColor);
                d.Rgb("surface.seabedColor", x.SeabedColor, y.SeabedColor);
                d.D("surface.accentAmount", x.AccentAmount, y.AccentAmount);
                d.D("surface.minHeight", x.MinHeightM, y.MinHeightM);
                d.D("surface.maxHeight", x.MaxHeightM, y.MaxHeightM);
                d.D("surface.bandLow", x.BandLowM, y.BandLowM);
                d.D("surface.bandHigh", x.BandHighM, y.BandHighM);
                d.Same("surface.biomeMask", x.BiomeMask == y.BiomeMask);
                d.Same("surface.style", x.Style == y.Style);
                d.Same("surface.features", x.Features.Equals(y.Features));
                d.Same("surface.landforms", x.Landforms.Equals(y.Landforms));
                d.Same("surface.featureSet", x.FeatureSet.Equals(y.FeatureSet));
            }

            if (d.Both("sky", a.Appearance?.Atmosphere, b.Appearance?.Atmosphere))
            {
                AtmosphereLook x = a.Appearance.Atmosphere, y = b.Appearance.Atmosphere;
                d.Rgb("sky.skyColor", x.SkyColor, y.SkyColor);
                d.D("sky.waveLengthR", x.WaveLengthR, y.WaveLengthR);
                d.D("sky.waveLengthG", x.WaveLengthG, y.WaveLengthG);
                d.D("sky.waveLengthB", x.WaveLengthB, y.WaveLengthB);
                d.D("sky.scaleToApply", x.ScaleToApply, y.ScaleToApply);
                d.Same("sky.rules", x.RulesVersion == y.RulesVersion);
            }

            if (d.Both("ring", a.Appearance?.Ring, b.Appearance?.Ring))
            {
                RingLook x = a.Appearance.Ring, y = b.Appearance.Ring;
                d.D("ring.inner", x.InnerRadiusM, y.InnerRadiusM);
                d.D("ring.outer", x.OuterRadiusM, y.OuterRadiusM);
                d.Rgb("ring.color", x.Color, y.Color);
                d.D("ring.opacity", x.Opacity, y.Opacity);
                d.D("ring.forwardScatter", x.ForwardScatter, y.ForwardScatter);
                d.Same("ring.style", x.Style == y.Style);
                d.Same("ring.seed", x.Seed == y.Seed);
            }
            return d.Names;
        }

        // ------------------------------------------------------------------ helpers

        private static KspBodySpec Fail(string message, out string error)
        {
            error = message;
            return null;
        }

        private static void D(ConfigNode n, string key, double value) =>
            n.AddValue(key, DoubleCodec.ToBits(value), DoubleCodec.ToReadable(value));

        private static void Keys(ConfigNode n, string key, IReadOnlyList<CurveKey> curve)
        {
            foreach (CurveKey k in curve) n.AddValue(key, JoinBits(k.Time, k.Value, k.InTangent, k.OutTangent));
        }

        /// <summary>A colour as three bit patterns, with the rounded colour as a comment.</summary>
        private static void Rgb(ConfigNode n, string key, SurfaceColor c) => n.AddValue(key, JoinBits(c.R, c.G, c.B), c.ToString());

        private static string Hex(ulong value) => "0x" + value.ToString("X16", CultureInfo.InvariantCulture);

        private static string JoinBits(params double[] values)
        {
            var parts = new string[values.Length];
            for (int i = 0; i < values.Length; i++) parts[i] = DoubleCodec.ToBits(values[i]);
            return string.Join(",", parts);
        }

        private static bool TryEnum<T>(string text, out T value) where T : struct
        {
            value = default(T);
            if (string.IsNullOrEmpty(text) || !Enum.IsDefined(typeof(T), text)) return false;
            value = (T)Enum.Parse(typeof(T), text);
            return true;
        }

        /// <summary>
        /// ConfigNode values cannot hold braces, newlines or "//" (comment start); ConfigNode turns tabs into spaces and
        /// a save file trims values, so this does too, and a loaded name equals the sanitised one.
        /// </summary>
        internal static string SafeText(string text)
        {
            if (string.IsNullOrEmpty(text)) return "?";
            string s = text.Replace("{", "(").Replace("}", ")").Replace("\r", " ").Replace("\n", " ").Replace("\t", " ");
            while (s.Contains("//")) s = s.Replace("//", "/");
            s = s.Trim();
            return s.Length == 0 ? "?" : s;
        }

        private sealed class Reader
        {
            private readonly ConfigNode node;

            public Reader(ConfigNode node) => this.node = node;

            public string Error { get; private set; }

            public void Merge(Reader other)
            {
                if (Error == null) Error = other.Error;
            }

            public double D(string key)
            {
                if (DoubleCodec.TryParse(node.GetValue(key), out double v)) return v;
                Error = Error ?? "missing or bad value '" + key + "' in " + node.name;
                return double.NaN;
            }

            public int Int(string key)
            {
                string text = node.GetValue(key);
                if (text != null && int.TryParse(text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int v)) return v;
                Error = Error ?? "missing or bad integer '" + key + "' in " + node.name;
                return 0;
            }

            /// <summary>A <c>0x</c>-prefixed hex <see cref="ulong"/>, as <see cref="BodySpecCodec.Hex"/> writes it.</summary>
            public ulong Hex(string key)
            {
                string text = node.GetValue(key)?.Trim();
                if (text != null && text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
                    ulong.TryParse(text.Substring(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong v)) return v;
                Error = Error ?? "missing or bad hex value '" + key + "' in " + node.name;
                return 0;
            }

            public SurfaceColor Rgb(string key)
            {
                string[] p = node.GetValue(key)?.Split(',');
                if (p != null && p.Length == 3 && DoubleCodec.TryParse(p[0], out double r) && DoubleCodec.TryParse(p[1], out double g) &&
                    DoubleCodec.TryParse(p[2], out double b)) return new SurfaceColor(r, g, b);
                Error = Error ?? "missing or bad colour '" + key + "' in " + node.name;
                return new SurfaceColor(double.NaN, double.NaN, double.NaN);
            }

            public bool Bool(string key)
            {
                string text = node.GetValue(key);
                if (text != null && bool.TryParse(text, out bool b)) return b;
                Error = Error ?? "missing or bad bool '" + key + "' in " + node.name;
                return false;
            }

            public double[] Doubles(string key)
            {
                string text = node.GetValue(key);
                if (text == null)
                {
                    Error = Error ?? "missing '" + key + "'";
                    return new double[0];
                }
                if (text.Trim().Length == 0) return new double[0]; // JoinBits of an empty array
                string[] parts = text.Split(',');
                var values = new double[parts.Length];
                for (int i = 0; i < parts.Length; i++)
                    if (!DoubleCodec.TryParse(parts[i], out values[i])) Error = Error ?? "bad number in '" + key + "'";
                return values;
            }

            public IReadOnlyList<CurveKey> Curve(string key)
            {
                var keys = new List<CurveKey>();
                foreach (string text in node.GetValues(key))
                {
                    string[] p = text.Split(',');
                    if (p.Length != 4 || !DoubleCodec.TryParse(p[0], out double t) || !DoubleCodec.TryParse(p[1], out double v) ||
                        !DoubleCodec.TryParse(p[2], out double i) || !DoubleCodec.TryParse(p[3], out double o))
                    {
                        Error = Error ?? "bad curve key in '" + key + "': " + text;
                        continue;
                    }
                    keys.Add(new CurveKey(t, v, i, o));
                }
                return keys;
            }
        }

        /// <summary>Collects the names of differing fields for <see cref="Differences"/>.</summary>
        private sealed class Diff
        {
            public readonly List<string> Names = new List<string>();

            public void Same(string name, bool equal)
            {
                if (!equal) Names.Add(name);
            }

            public void D(string name, double a, double b) =>
                Same(name, BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b));

            /// <summary>True when both are set (compare their fields next); notes a difference when only one is.</summary>
            public bool Both(string name, object a, object b)
            {
                Same(name, (a == null) == (b == null));
                return a != null && b != null;
            }

            public void Rgb(string name, SurfaceColor a, SurfaceColor b)
            {
                D(name + ".r", a.R, b.R);
                D(name + ".g", a.G, b.G);
                D(name + ".b", a.B, b.B);
            }

            public void Doubles(string name, double[] a, double[] b)
            {
                if (!Both(name, a, b)) return;
                if (a.Length != b.Length)
                {
                    Names.Add(name + ".length");
                    return;
                }
                for (int i = 0; i < a.Length; i++) D(name + "[" + Invariant(i) + "]", a[i], b[i]);
            }

            public void Curve(string name, IReadOnlyList<CurveKey> a, IReadOnlyList<CurveKey> b)
            {
                if (!Both(name, a, b)) return;
                if (a.Count != b.Count)
                {
                    Names.Add(name + ".count");
                    return;
                }
                for (int i = 0; i < a.Count; i++)
                {
                    string key = name + "[" + Invariant(i) + "].";
                    D(key + "time", a[i].Time, b[i].Time);
                    D(key + "value", a[i].Value, b[i].Value);
                    D(key + "inTangent", a[i].InTangent, b[i].InTangent);
                    D(key + "outTangent", a[i].OutTangent, b[i].OutTangent);
                }
            }
        }

        internal static string Invariant(int value) => value.ToString(CultureInfo.InvariantCulture);
    }
}
