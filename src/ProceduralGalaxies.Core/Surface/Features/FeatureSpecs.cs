using System;

namespace ProceduralGalaxies.Core.Surface.Features
{
    /// <summary>Helpers that put a <see cref="FeatureSet"/> on a <see cref="SurfaceSpec"/> (tests, previews, the wave heads).</summary>
    public static class FeatureSpecs
    {
        /// <summary>A copy of <paramref name="s"/> with <paramref name="set"/> as its feature set; every other field is the same.</summary>
        public static SurfaceSpec With(SurfaceSpec s, FeatureSet set)
        {
            if (s == null) throw new ArgumentNullException(nameof(s));
            if (set == null) throw new ArgumentNullException(nameof(set));
            return new SurfaceSpec(s.Version, s.Kind, s.Seed, s.RadiusM, s.ContinentFrequency, s.ContinentOctaves, s.ContinentGain, s.ContinentAmplitudeM,
                s.MountainFrequency, s.MountainOctaves, s.MountainAmplitudeM, s.MountainThreshold, s.CraterFrequency, s.CraterScales, s.CraterPresence,
                s.CraterDepthScale, s.SeaLevelOffsetM, s.HasOcean, s.PolarCapStart, s.LowColor, s.MidColor, s.HighColor, s.AccentColor, s.PolarColor,
                s.SeabedColor, s.AccentAmount, s.MinHeightM, s.MaxHeightM, s.BandLowM, s.BandHighM, s.BiomeMask, s.Style, s.Features, s.Landforms, set);
        }
    }
}
