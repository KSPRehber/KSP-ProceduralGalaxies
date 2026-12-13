using System;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface
{
    /// <summary>An sRGB colour with channels in 0–1, as terrain vertex colours use it.</summary>
    public readonly struct SurfaceColor : IEquatable<SurfaceColor>
    {
        public readonly double R, G, B;

        public SurfaceColor(double r, double g, double b)
        {
            R = r;
            G = g;
            B = b;
        }

        public SurfaceColor Scaled(double k) => new SurfaceColor(Clamp01(R * k), Clamp01(G * k), Clamp01(B * k));

        public static SurfaceColor Lerp(SurfaceColor a, SurfaceColor b, double t) =>
            new SurfaceColor(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t);

        public bool Equals(SurfaceColor o) => R.Equals(o.R) && G.Equals(o.G) && B.Equals(o.B);
        public override bool Equals(object? obj) => obj is SurfaceColor c && Equals(c);
        public override int GetHashCode() => R.GetHashCode() ^ (G.GetHashCode() * 397) ^ (B.GetHashCode() * 7919);
        public override string ToString() => "(" + R.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + ", " +
                                             G.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + ", " +
                                             B.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + ")";

        private static double Clamp01(double v) => v < 0 ? 0 : (v > 1 ? 1 : v);
    }

    /// <summary>
    /// Everything that shapes one solid body's surface: terrain, colours and biome rules. Built by
    /// <see cref="SurfaceGenerator"/> and stored in the save with the body, so a materialized body keeps its terrain
    /// inputs (docs/determinism.md rule 7). <see cref="TerrainField"/> is a pure function of this spec.
    /// Heights are in KSP metres above the body radius (KSP's sea level).
    /// </summary>
    public sealed class SurfaceSpec
    {
        public SurfaceSpec(int version, BodyKind kind, ulong seed, double radiusM,
            double continentFrequency, int continentOctaves, double continentGain, double continentAmplitudeM,
            double mountainFrequency, int mountainOctaves, double mountainAmplitudeM, double mountainThreshold,
            double craterFrequency, int craterScales, double craterPresence, double craterDepthScale,
            double seaLevelOffsetM, bool hasOcean, double polarCapStart,
            SurfaceColor lowColor, SurfaceColor midColor, SurfaceColor highColor, SurfaceColor accentColor, SurfaceColor polarColor,
            SurfaceColor seabedColor, double accentAmount,
            double minHeightM, double maxHeightM, double bandLowM, double bandHighM, int biomeMask,
            SurfaceStyle style = SurfaceStyle.Classic, SurfaceFeatures? features = null, SurfaceLandforms? landforms = null,
            Features.FeatureSet? featureSet = null)
        {
            Style = style;
            Features = features ?? SurfaceFeatures.None;
            Landforms = landforms ?? SurfaceLandforms.None;
            FeatureSet = featureSet ?? Surface.Features.FeatureSet.None;
            BiomeMask = biomeMask;
            Version = version;
            Kind = kind;
            Seed = seed;
            RadiusM = radiusM;
            ContinentFrequency = continentFrequency;
            ContinentOctaves = continentOctaves;
            ContinentGain = continentGain;
            ContinentAmplitudeM = continentAmplitudeM;
            MountainFrequency = mountainFrequency;
            MountainOctaves = mountainOctaves;
            MountainAmplitudeM = mountainAmplitudeM;
            MountainThreshold = mountainThreshold;
            CraterFrequency = craterFrequency;
            CraterScales = craterScales;
            CraterPresence = craterPresence;
            CraterDepthScale = craterDepthScale;
            SeaLevelOffsetM = seaLevelOffsetM;
            HasOcean = hasOcean;
            PolarCapStart = polarCapStart;
            LowColor = lowColor;
            MidColor = midColor;
            HighColor = highColor;
            AccentColor = accentColor;
            PolarColor = polarColor;
            SeabedColor = seabedColor;
            AccentAmount = accentAmount;
            MinHeightM = minHeightM;
            MaxHeightM = maxHeightM;
            BandLowM = bandLowM;
            BandHighM = bandHighM;
        }

        /// <summary>Terrain rules version (<see cref="SurfaceGenerator.Version"/>) the spec was made with.</summary>
        public int Version { get; }
        public BodyKind Kind { get; }
        /// <summary>Seed of every noise and crater field on this body.</summary>
        public ulong Seed { get; }
        public double RadiusM { get; }

        /// <summary>Base frequency of the large-scale relief, in cycles per unit length on the unit sphere.</summary>
        public double ContinentFrequency { get; }
        public int ContinentOctaves { get; }
        public double ContinentGain { get; }
        /// <summary>Height of the large-scale relief at noise ±1, in metres.</summary>
        public double ContinentAmplitudeM { get; }

        public double MountainFrequency { get; }
        public int MountainOctaves { get; }
        /// <summary>Height of a full ridge, in metres. 0 = no mountain ranges.</summary>
        public double MountainAmplitudeM { get; }
        /// <summary>Large-scale relief value (−1…1) above which ranges rise.</summary>
        public double MountainThreshold { get; }

        /// <summary>Cell frequency of the largest crater scale; each further scale is 3× finer. 0 scales = no craters.</summary>
        public double CraterFrequency { get; }
        public int CraterScales { get; }
        /// <summary>Probability that a cell of the largest scale holds a crater; finer scales are denser.</summary>
        public double CraterPresence { get; }
        /// <summary>Multiplier on crater depth (1 = the stock depth/diameter ratios).</summary>
        public double CraterDepthScale { get; }

        /// <summary>Added to every height so the ocean surface (if any) sits at the body radius.</summary>
        public double SeaLevelOffsetM { get; }
        public bool HasOcean { get; }
        /// <summary>|sin latitude| above which the polar cap begins; 1 or more = no cap.</summary>
        public double PolarCapStart { get; }

        public SurfaceColor LowColor { get; }
        public SurfaceColor MidColor { get; }
        public SurfaceColor HighColor { get; }
        /// <summary>Kind-specific accent: lava flows, vegetation, crater rays, icy lineae.</summary>
        public SurfaceColor AccentColor { get; }
        public SurfaceColor PolarColor { get; }
        public SurfaceColor SeabedColor { get; }
        /// <summary>How much of the surface shows the accent colour, 0–1.</summary>
        public double AccentAmount { get; }

        /// <summary>Lower bound of every height (metres): the sampled minimum less a margin; the field clamps to it.</summary>
        public double MinHeightM { get; }
        /// <summary>Upper bound of every height (metres): the sampled maximum plus a margin; the field clamps to it.</summary>
        public double MaxHeightM { get; }
        /// <summary>Height mapped to vertex alpha 0 (the shader's low detail band); about the 2nd percentile.</summary>
        public double BandLowM { get; }
        /// <summary>Height mapped to vertex alpha 1 (the shader's high band); about the 98th percentile.</summary>
        public double BandHighM { get; }

        /// <summary>
        /// Whether a <see cref="TerrainField"/> can be built from this spec without throwing and with finite heights.
        /// Specs come back from save files, so the plugin checks this before handing one to PQS (a mod that throws
        /// makes PQS rebuild the sphere every frame, research 15 §3.3).
        /// </summary>
        public bool IsValid(out string reason)
        {
            const double maxFrequency = 1e4, maxAmplitudeM = 1e6;
            reason = "";
            // Every version this build can evaluate stays valid, so a stored surface (and the ground under a landed vessel)
            // never changes when the generator moves on: version 1 is the Classic style.
            if (Version < SurfaceGenerator.MinSupportedVersion || Version > SurfaceGenerator.Version)
                reason = "terrain version " + Version.ToString(System.Globalization.CultureInfo.InvariantCulture) + ", this build reads " +
                         SurfaceGenerator.MinSupportedVersion.ToString(System.Globalization.CultureInfo.InvariantCulture) + "–" +
                         SurfaceGenerator.Version.ToString(System.Globalization.CultureInfo.InvariantCulture);
            else if (!Enum.IsDefined(typeof(SurfaceStyle), Style) || (Version < 2 && Style != SurfaceStyle.Classic)) reason = "style";
            else if (!Features.IsValid(maxAmplitudeM) || (Version < 2 && Features.Any)) reason = "features";
            else if (!Landforms.IsValid(maxAmplitudeM) || (Landforms.Kinds & ~SurfaceGenerator.LandformsAt(Version)) != 0 ||
                     Landforms.LavaLakeCount > Features.VolcanoCount)
                reason = "landforms"; // none before version 3; mesas, rifts and vent fields only from version 4
            else if (FeatureSet.Problem(Version, maxAmplitudeM) is string featureProblem)
                reason = "feature set: " + featureProblem; // none before version 5 (surface features W5)
            else if (!InRange(RadiusM, 1, 1e9)) reason = "radius";
            else if (!InRange(ContinentFrequency, 1e-6, maxFrequency) || ContinentOctaves < 1 || ContinentOctaves > 12 ||
                     !InRange(ContinentGain, 0, 1) || !InRange(ContinentAmplitudeM, 0, maxAmplitudeM)) reason = "continents";
            else if (MountainOctaves < 0 || MountainOctaves > 12 || !InRange(MountainAmplitudeM, 0, maxAmplitudeM) ||
                     !InRange(MountainThreshold, -2, 2) || (HasMountains && !InRange(MountainFrequency, 1e-6, maxFrequency))) reason = "mountains";
            else if (CraterScales < 0 || CraterScales > 6 || !InRange(CraterPresence, 0, 1) || !InRange(CraterDepthScale, 0, 10) ||
                     (HasCraters && !InRange(CraterFrequency, 1e-6, maxFrequency))) reason = "craters";
            else if (!InRange(SeaLevelOffsetM, -maxAmplitudeM, maxAmplitudeM) || !InRange(PolarCapStart, -2, 2) || !InRange(AccentAmount, 0, 1))
                reason = "offsets";
            else if (!InRange(MinHeightM, -maxAmplitudeM, maxAmplitudeM) || !InRange(MaxHeightM, -maxAmplitudeM, maxAmplitudeM) ||
                     MinHeightM >= MaxHeightM) reason = "height bounds";
            else if (!Finite(BandLowM) || !Finite(BandHighM) || BandLowM >= BandHighM) reason = "height bands";
            else if (!Color(LowColor) || !Color(MidColor) || !Color(HighColor) || !Color(AccentColor) || !Color(PolarColor) || !Color(SeabedColor))
                reason = "colours";
            return reason.Length == 0;
        }

        private static bool Color(SurfaceColor c) => InRange(c.R, 0, 1) && InRange(c.G, 0, 1) && InRange(c.B, 0, 1);
        private static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
        private static bool Positive(double v) => Finite(v) && v > 0;
        private static bool InRange(double v, double min, double max) => Finite(v) && v >= min && v <= max;

        /// <summary>
        /// Biome categories that occur on this body (bit = <see cref="BiomeCategory"/>), found by sampling. Lowlands,
        /// Midlands and Highlands are always listed; a point that falls in an unlisted category takes its height band's.
        /// </summary>
        public int BiomeMask { get; }

        /// <summary>The surface style (looks phase B2); <see cref="SurfaceStyle.Classic"/> for version 1 surfaces.</summary>
        public SurfaceStyle Style { get; }

        /// <summary>Volcanoes, basins and canyons (looks phase B3); <see cref="SurfaceFeatures.None"/> for version 1 surfaces.</summary>
        public SurfaceFeatures Features { get; }

        /// <summary>
        /// Landforms (looks phase B6): from version 3 dune seas, rayed craters and lava lakes, from version 4 also mesas, rift
        /// valleys and vent fields (<see cref="SurfaceGenerator.LandformsAt"/>); <see cref="SurfaceLandforms.None"/> before.
        /// </summary>
        public SurfaceLandforms Landforms { get; }

        /// <summary>
        /// The selected features and the body character (surface features plan SFD6, W5): stored as the FEATURESET node.
        /// <see cref="Surface.Features.FeatureSet.None"/> before version 5, and whenever absent.
        /// </summary>
        public Features.FeatureSet FeatureSet { get; }

        /// <summary>
        /// The body's resolved cosmetic hooks (surface features W7), set once by <see cref="Hooks.CosmeticHooks.For"/> when they
        /// are not empty (the first resolution is kept; every resolution of a spec is equal). A cache, not part of the spec: it
        /// lives exactly as long as the spec, stays out of the codec, <see cref="IsValid"/> and the golden digest, and a copy
        /// made with the constructor (a scaled or re-versioned spec) starts empty.
        /// </summary>
        internal Hooks.CosmeticHooks? CosmeticHooksCache;

        /// <summary>True when <see cref="SurfaceSample.Glow"/> can be above zero: lava worlds, sulfur calderas and lava lakes.</summary>
        public bool Glows => Kind == BodyKind.Lava || Style == SurfaceStyle.Sulfur || Landforms.LavaLakeCount > 0;

        public bool HasMountains => MountainAmplitudeM > 0 && MountainOctaves > 0;
        public bool HasCraters => CraterScales > 0 && CraterPresence > 0 && CraterDepthScale > 0;
        public bool HasPolarCaps => PolarCapStart < 1;
    }
}
