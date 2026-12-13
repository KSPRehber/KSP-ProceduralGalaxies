using System;
using ProceduralGalaxies.Core.Surface.Features;

namespace ProceduralGalaxies.Core.Surface.Composition
{
    /// <summary>
    /// Specs for testing and previewing the composition pipeline before the surface version that uses it ships: a stored
    /// spec with another terms version and feature set, every other field the same. A spec above
    /// <see cref="SurfaceGenerator.Version"/> is not <see cref="SurfaceSpec.IsValid"/> (no save can hold it), but a
    /// <see cref="TerrainField"/> evaluates it, which is what the wave-0 tests, the pipeline bench and previews need.
    /// </summary>
    public static class PipelineSpecs
    {
        /// <summary>A copy of <paramref name="s"/> at terms version <paramref name="version"/> holding <paramref name="set"/> (null: none).</summary>
        public static SurfaceSpec WithVersion(SurfaceSpec s, int version, FeatureSet? set = null)
        {
            if (s == null) throw new ArgumentNullException(nameof(s));
            return new SurfaceSpec(version, s.Kind, s.Seed, s.RadiusM, s.ContinentFrequency, s.ContinentOctaves, s.ContinentGain, s.ContinentAmplitudeM,
                s.MountainFrequency, s.MountainOctaves, s.MountainAmplitudeM, s.MountainThreshold, s.CraterFrequency, s.CraterScales, s.CraterPresence,
                s.CraterDepthScale, s.SeaLevelOffsetM, s.HasOcean, s.PolarCapStart, s.LowColor, s.MidColor, s.HighColor, s.AccentColor, s.PolarColor,
                s.SeabedColor, s.AccentAmount, s.MinHeightM, s.MaxHeightM, s.BandLowM, s.BandHighM, s.BiomeMask, s.Style, s.Features, s.Landforms,
                set ?? FeatureSet.None);
        }
    }
}
