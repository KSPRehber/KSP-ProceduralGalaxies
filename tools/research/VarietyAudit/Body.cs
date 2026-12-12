// Variety audit: one solid body's recorded surface choices, its frozen look keys, a few measured "seen from orbit" numbers
// (384 directions, as the 2026-12-09 audit measured them) and, for the descriptor subset, its SurfaceDescriptor.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Variety;
using ProceduralGalaxies.Core.Systems;

internal sealed class Body
{
    // identity
    public int SystemNo;   // seed index × 1,000,000 + sample number: unique per sampled system
    public int SeedIdx;
    public long Sample;
    public string Sector = "";
    public int StarIndex;
    public string Id = "";
    public string Role = "";
    public string StarClass = "";
    public string StarKind = "";
    public double AgeGyr, FeH;

    // body inputs
    public string Kind = "";
    public double TeqK, Albedo, RadiusKm, Gee, PressureKPa, AtmTempK, MolarMass;
    public bool HasAtm, Oxygen, TidallyLocked;
    public double RotationH, AxialTiltDeg;

    // SurfaceSpec
    public string Style = "";
    public bool HasOcean, HasMountains, HasCraters, HasCaps, Glows;
    public int ContOct, MtnOct, CraterScales, BiomeMask, BiomeCount;
    public double CraterPresence, CraterDepth, CapStart, Accent, ContFreq, ContGain, MtnThreshold, ContAmp, MtnAmp, SpanM, BandSpanM, SeaOffsetM;
    public int Volcanoes, Basins, Canyons;
    public double VolcanoH, BasinD, CanyonD;
    public int Dunes, Mesas, Rifts, Rays, Vents, Lakes;
    public bool DarkFans;
    public double LowR, LowG, LowB, MidR, MidG, MidB, HighR, HighG, HighB, AccR, AccG, AccB;

    // derived looks
    public string GLow = "", GMid = "", GHigh = "", GSteep = "";
    public double GTile, GContrast, GGrain;
    public int GTurns;
    public bool GMirror;
    public string ScatterAsset = "";
    public double ScatterDensity;
    public string Cloud = "";
    public double CloudCover, CloudOpacity, CloudR, CloudG, CloudB, CloudBanding, CloudStreak;
    public bool CloudFull;
    public double SkyR, SkyG, SkyB;
    public string ScatterSkyMode = "";

    // measured over Fibonacci directions
    public double SurfL, SurfA, SurfB, LumStd, WaterFrac, CapFrac, GlowFrac;
    public double OrbitL, OrbitA, OrbitB;
    public double ReliefStdM;
    public double CraterFreq, MtnFreqRatio, PolarR, PolarG, PolarB, SeabedR, SeabedG, SeabedB;

    // frozen keys (Core: LookKeyV4) and the descriptor (Core: SurfaceDescriptor), when measured
    public string ClassKey = "", L2Key = "", L3Key = "";
    public SurfaceDescriptor? Descriptor;
    public int Cluster = -1, OrbitCluster = -1;

    // --v5 (W8): the frozen L3-v5 key and class, and the planet state at version 5 projected (V5.cs)
    public string V5Key = "", V5Class = "";
    public bool HasState, ProjHidden;
    public string ProjRegime = "", ProjClass = "", ProjAge = "", ProjAir = "", ProjLiquid = "", ProjArchetype = "", ProjRow = "", ProjL3 = "";
    public double ProjTempK;

    private const int MeasureDirs = 384;
    private static readonly double[] WaterTint = { 0.09, 0.22, 0.42 };

    public static Body Measure(SampledStar r, StarSystemData sys, VarietyBody vb, int descriptorDirections)
    {
        KspBodySpec ks = vb.Ksp;
        BodyData b = vb.Body;
        SurfaceSpec s = vb.Surface;
        var o = new Body
        {
            SystemNo = r.SeedIndex * 1_000_000 + (int)r.Sample,
            SeedIdx = r.SeedIndex,
            Sample = r.Sample,
            Sector = r.Sector.X + "," + r.Sector.Y + "," + r.Sector.Z,
            StarIndex = r.Index,
            Id = b.Id.ToString(),
            Role = b.Id.Depth >= 2 ? "moon" : "planet",
            StarClass = sys.Star.SpectralClass.ToString(),
            StarKind = sys.Primary.Kind.ToString(),
            AgeGyr = sys.AgeGyr,
            FeH = sys.MetallicityFeH,
            Kind = b.Kind.ToString(),
            TeqK = b.EquilibriumTempK,
            Albedo = b.Albedo,
            RadiusKm = ks.RadiusM / 1000,
            Gee = ks.GeeAsl,
            HasAtm = ks.Atmosphere != null,
            PressureKPa = ks.Atmosphere?.PressureSeaLevelKPa ?? 0,
            AtmTempK = ks.Atmosphere?.TemperatureSeaLevelK ?? 0,
            MolarMass = ks.Atmosphere?.MolarMass ?? 0,
            Oxygen = ks.Atmosphere?.ContainsOxygen == true,
            TidallyLocked = ks.TidallyLocked,
            RotationH = ks.RotationPeriodS / 3600,
            AxialTiltDeg = ks.AxialTiltDeg,

            Style = s.Style.ToString(),
            HasOcean = s.HasOcean,
            HasMountains = s.HasMountains,
            HasCraters = s.HasCraters,
            HasCaps = s.HasPolarCaps,
            Glows = s.Glows,
            ContOct = s.ContinentOctaves,
            MtnOct = s.MountainOctaves,
            CraterScales = s.CraterScales,
            BiomeMask = s.BiomeMask,
            CraterPresence = s.HasCraters ? s.CraterPresence : 0,
            CraterDepth = s.HasCraters ? s.CraterDepthScale : 0,
            CapStart = s.PolarCapStart,
            Accent = s.AccentAmount,
            ContFreq = s.ContinentFrequency,
            ContGain = s.ContinentGain,
            MtnThreshold = s.MountainThreshold,
            ContAmp = s.ContinentAmplitudeM,
            MtnAmp = s.MountainAmplitudeM,
            SpanM = s.MaxHeightM - s.MinHeightM,
            BandSpanM = s.BandHighM - s.BandLowM,
            SeaOffsetM = s.SeaLevelOffsetM,
            Volcanoes = s.Features.VolcanoCount,
            Basins = s.Features.BasinCount,
            Canyons = s.Features.CanyonCount,
            VolcanoH = s.Features.VolcanoHeightM,
            BasinD = s.Features.BasinDepthM,
            CanyonD = s.Features.CanyonDepthM,
            Dunes = s.Landforms.DuneFieldCount,
            Mesas = s.Landforms.MesaFieldCount,
            Rifts = s.Landforms.RiftCount,
            Rays = s.Landforms.RayCraterCount,
            Vents = s.Landforms.VentFieldCount,
            Lakes = s.Landforms.LavaLakeCount,
            DarkFans = s.Landforms.VentDarkFans,
            LowR = s.LowColor.R, LowG = s.LowColor.G, LowB = s.LowColor.B,
            MidR = s.MidColor.R, MidG = s.MidColor.G, MidB = s.MidColor.B,
            HighR = s.HighColor.R, HighG = s.HighColor.G, HighB = s.HighColor.B,
            AccR = s.AccentColor.R, AccG = s.AccentColor.G, AccB = s.AccentColor.B,
            CraterFreq = s.CraterFrequency,
            MtnFreqRatio = s.MountainFrequency / s.ContinentFrequency,
            PolarR = s.PolarColor.R, PolarG = s.PolarColor.G, PolarB = s.PolarColor.B,
            SeabedR = s.SeabedColor.R, SeabedG = s.SeabedColor.G, SeabedB = s.SeabedColor.B,
        };
        int bc = 0;
        for (int m = s.BiomeMask; m != 0; m &= m - 1) bc++;
        o.BiomeCount = bc;

        GroundLook g = GroundLook.For(s);
        o.GLow = g.Low.ToString();
        o.GMid = g.Mid.ToString();
        o.GHigh = g.High.ToString();
        o.GSteep = g.Steep.ToString();
        o.GTile = g.TileM;
        o.GTurns = g.QuarterTurns;
        o.GMirror = g.Mirrored;
        o.GContrast = g.Contrast;
        o.GGrain = g.Grain;

        ScatterStyle? sc = ScatterRules.For(s);
        o.ScatterAsset = sc?.Asset.ToString() ?? "None";
        o.ScatterDensity = sc?.Density ?? 0;

        CloudLook? cl = vb.Cloud;
        o.ClassKey = LookKeyV4.Class(s);
        o.L2Key = LookKeyV4.L2(s, cl);
        o.L3Key = LookKeyV4.L3(s, cl);
        if (descriptorDirections > 0) o.Descriptor = SurfaceDescriptor.Measure(s, cl, descriptorDirections);
        o.Cloud = cl?.Kind.ToString() ?? "None";
        if (cl != null)
        {
            o.CloudCover = cl.Coverage;
            o.CloudOpacity = cl.Opacity;
            o.CloudR = cl.Color.R;
            o.CloudG = cl.Color.G;
            o.CloudB = cl.Color.B;
            o.CloudBanding = cl.Banding;
            o.CloudStreak = cl.Streak;
            o.CloudFull = cl.FullCover;
        }
        AtmosphereLook? sky = ks.Appearance?.Atmosphere;
        if (sky != null)
        {
            o.SkyR = sky.SkyColor.R;
            o.SkyG = sky.SkyColor.G;
            o.SkyB = sky.SkyColor.B;
        }
        ScatterSky? ss = ScatterSky.For(ks);
        o.ScatterSkyMode = ss == null ? "None" : ss.MieG > 0.72 ? "Hazy" : "Clear";

        // Seen from orbit: area-weighted mean colour over Fibonacci directions (water tinted as TerrainPreview tints it),
        // then the cloud layer laid over it at coverage x opacity.
        var field = new TerrainField(s);
        double lr = 0, lg = 0, lb = 0, lum = 0, lum2 = 0, water = 0, cap = 0, glow = 0, h1 = 0, h2 = 0;
        for (int i = 0; i < MeasureDirs; i++)
        {
            SurfaceGenerator.FibonacciDirection(i, MeasureDirs, out double x, out double y, out double z);
            SurfaceSample p = field.Sample(x, y, z);
            double cr = p.R, cg = p.G, cb = p.B;
            if (s.HasOcean && p.Height < 0)
            {
                water++;
                cr += (WaterTint[0] - cr) * 0.7;
                cg += (WaterTint[1] - cg) * 0.7;
                cb += (WaterTint[2] - cb) * 0.7;
            }
            double ar = Color.Lin(cr), ag = Color.Lin(cg), ab = Color.Lin(cb);
            lr += ar;
            lg += ag;
            lb += ab;
            double y1 = 0.2126 * ar + 0.7152 * ag + 0.0722 * ab;
            lum += y1;
            lum2 += y1 * y1;
            if (p.Glow > 0.05f) glow++;
            h1 += p.Height;
            h2 += p.Height * p.Height;
            if (s.HasPolarCaps)
            {
                double lat = Math.Abs(y);
                if (lat > s.PolarCapStart) cap++;
            }
        }
        double nn = MeasureDirs;
        lr /= nn;
        lg /= nn;
        lb /= nn;
        double meanLum = lum / nn;
        o.LumStd = Math.Sqrt(Math.Max(0, lum2 / nn - meanLum * meanLum)) / Math.Max(1e-6, meanLum);
        o.WaterFrac = water / nn;
        o.CapFrac = cap / nn;
        o.GlowFrac = glow / nn;
        double hm = h1 / nn;
        o.ReliefStdM = Math.Sqrt(Math.Max(0, h2 / nn - hm * hm));
        Color.ToLab(lr, lg, lb, out o.SurfL, out o.SurfA, out o.SurfB);
        if (cl != null)
        {
            double a = cl.Coverage * cl.Opacity;
            lr += (Color.Lin(cl.Color.R) - lr) * a;
            lg += (Color.Lin(cl.Color.G) - lg) * a;
            lb += (Color.Lin(cl.Color.B) - lb) * a;
        }
        Color.ToLab(lr, lg, lb, out o.OrbitL, out o.OrbitA, out o.OrbitB);
        return o;
    }

    // ---- CSV ----

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string Header =>
        "seedIdx,sample,sector,starIndex,id,role,starClass,starKind,ageGyr,feh,kind,teqK,albedo,radiusKm,gee,hasAtm,pressureKPa,atmTempK,molarMass,oxygen," +
        "tidallyLocked,rotationH,axialTiltDeg,style,hasOcean,hasMountains,hasCraters,hasCaps,glows,contOct,mtnOct,craterScales,biomeMask,biomeCount," +
        "craterPresence,craterDepth,capStart,accent,contFreq,contGain,mtnThreshold,contAmp,mtnAmp,spanM,bandSpanM,seaOffsetM," +
        "volcanoes,basins,canyons,volcanoH,basinD,canyonD,dunes,mesas,rifts,rays,vents,lakes,darkFans," +
        "lowR,lowG,lowB,midR,midG,midB,highR,highG,highB,accR,accG,accB," +
        "gLow,gMid,gHigh,gSteep,gTile,gTurns,gMirror,gContrast,gGrain,scatterAsset,scatterDensity," +
        "cloud,cloudCover,cloudOpacity,cloudR,cloudG,cloudB,cloudBanding,cloudStreak,cloudFull,skyR,skyG,skyB,scatterSky," +
        "surfL,surfA,surfB,lumStd,waterFrac,capFrac,glowFrac,orbitL,orbitA,orbitB,reliefStdM,craterFreq,mtnFreqRatio,polarR,polarG,polarB,seabedR,seabedG,seabedB";

    public string Csv()
    {
        var sb = new StringBuilder();
        void A(object v)
        {
            if (sb.Length > 0) sb.Append(',');
            sb.Append(v switch
            {
                double d => d.ToString("G6", Inv),
                bool bo => bo ? "1" : "0",
                string st => st.Contains(',') ? "\"" + st + "\"" : st,
                _ => Convert.ToString(v, Inv),
            });
        }
        foreach (object v in new object[]
                 {
                     SeedIdx, Sample, Sector, StarIndex, Id, Role, StarClass, StarKind, AgeGyr, FeH, Kind, TeqK, Albedo, RadiusKm, Gee, HasAtm, PressureKPa,
                     AtmTempK, MolarMass, Oxygen, TidallyLocked, RotationH, AxialTiltDeg, Style, HasOcean, HasMountains, HasCraters, HasCaps, Glows,
                     ContOct, MtnOct, CraterScales, BiomeMask, BiomeCount, CraterPresence, CraterDepth, CapStart, Accent, ContFreq, ContGain,
                     MtnThreshold, ContAmp, MtnAmp, SpanM, BandSpanM, SeaOffsetM, Volcanoes, Basins, Canyons, VolcanoH, BasinD, CanyonD, Dunes,
                     Mesas, Rifts, Rays, Vents, Lakes, DarkFans, LowR, LowG, LowB, MidR, MidG, MidB, HighR, HighG, HighB, AccR, AccG, AccB,
                     GLow, GMid, GHigh, GSteep, GTile, GTurns, GMirror, GContrast, GGrain, ScatterAsset, ScatterDensity, Cloud, CloudCover,
                     CloudOpacity, CloudR, CloudG, CloudB, CloudBanding, CloudStreak, CloudFull, SkyR, SkyG, SkyB, ScatterSkyMode, SurfL, SurfA,
                     SurfB, LumStd, WaterFrac, CapFrac, GlowFrac, OrbitL, OrbitA, OrbitB, ReliefStdM, CraterFreq, MtnFreqRatio, PolarR, PolarG, PolarB,
                     SeabedR, SeabedG, SeabedB,
                 })
            A(v);
        return sb.ToString();
    }
    // ---- descriptor CSV (bodies with a descriptor) ----

    public static string DescriptorHeader
    {
        get
        {
            var h = new List<string> { "systemNo", "id", "class", "cluster" };
            h.AddRange(SurfaceDescriptor.VectorNames);
            for (int l = 0; l <= SurfaceDescriptor.MaxDegree; l++) h.Add("hPow" + l.ToString(Inv));
            for (int l = 0; l <= SurfaceDescriptor.MaxDegree; l++) h.Add("aPow" + l.ToString(Inv));
            for (int k = 0; k < SurfaceDescriptor.DominantCount; k++)
                h.AddRange(new[] { "dom" + k + "L", "dom" + k + "A", "dom" + k + "B", "dom" + k + "Share" });
            return string.Join(",", h);
        }
    }

    public string DescriptorCsv()
    {
        SurfaceDescriptor d = Descriptor!;
        var sb = new StringBuilder();
        sb.Append(SystemNo.ToString(Inv)).Append(',').Append(Id).Append(',').Append(ClassKey).Append(',').Append(Cluster.ToString(Inv));
        foreach (double v in d.Vector()) sb.Append(',').Append(v.ToString("G6", Inv));
        foreach (double v in d.HeightPower) sb.Append(',').Append(v.ToString("G6", Inv));
        foreach (double v in d.AlbedoPower) sb.Append(',').Append(v.ToString("G6", Inv));
        for (int k = 0; k < SurfaceDescriptor.DominantCount; k++)
        {
            if (k < d.Dominant.Count)
            {
                DominantColour c = d.Dominant[k];
                sb.Append(',').Append(c.L.ToString("G5", Inv)).Append(',').Append(c.A.ToString("G5", Inv)).Append(',')
                    .Append(c.B.ToString("G5", Inv)).Append(',').Append(c.Share.ToString("G5", Inv));
            }
            else sb.Append(",,,,");
        }
        return sb.ToString();
    }
}

internal static class Color
{
    public static double Lin(double c)
    {
        c = c < 0 ? 0 : c > 1 ? 1 : c;
        return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }

    public static double Srgb(double c)
    {
        c = c < 0 ? 0 : c > 1 ? 1 : c;
        return c <= 0.0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055;
    }

    /// <summary>Linear sRGB (D65) to CIELAB.</summary>
    public static void ToLab(double r, double g, double b, out double L, out double A, out double B)
    {
        double x = (0.4124 * r + 0.3576 * g + 0.1805 * b) / 0.95047;
        double y = 0.2126 * r + 0.7152 * g + 0.0722 * b;
        double z = (0.0193 * r + 0.1192 * g + 0.9505 * b) / 1.08883;
        static double F(double t) => t > 0.008856 ? Math.Cbrt(t) : 7.787 * t + 16.0 / 116;
        double fx = F(x), fy = F(y), fz = F(z);
        L = 116 * fy - 16;
        A = 500 * (fx - fy);
        B = 200 * (fy - fz);
    }

    /// <summary>A coarse colour-name bucket from Lab: lightness band and hue sector (grey when chroma is low).</summary>
    public static string Bucket(double L, double a, double b)
    {
        double chroma = Math.Sqrt(a * a + b * b);
        string light = L < 25 ? "dark" : L < 45 ? "dim" : L < 65 ? "mid" : L < 80 ? "light" : "bright";
        if (chroma < 6) return light + " grey";
        double hue = Math.Atan2(b, a) * 180 / Math.PI;
        if (hue < 0) hue += 360;
        string name = hue < 30 ? "red" : hue < 60 ? "orange" : hue < 85 ? "tan/yellow" : hue < 110 ? "yellow" : hue < 170 ? "green" :
            hue < 220 ? "cyan" : hue < 290 ? "blue" : hue < 330 ? "purple" : "red";
        string sat = chroma < 15 ? " (muted)" : chroma < 35 ? "" : " (vivid)";
        return light + " " + name + sat;
    }
}
