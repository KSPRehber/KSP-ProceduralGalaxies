using System;

namespace ProceduralGalaxies.Core.MapData
{
    /// <summary>How one star sprite is drawn: opacity and on-screen diameter in pixels.</summary>
    public readonly struct SpriteAppearance
    {
        public SpriteAppearance(float alpha, float sizePx)
        {
            Alpha = alpha;
            SizePx = sizePx;
        }

        /// <summary>0 means not drawn.</summary>
        public float Alpha { get; }
        public float SizePx { get; }
        public bool Visible => Alpha > 0;
    }

    /// <summary>
    /// Maps apparent magnitude to sprite alpha and size (research 04 §4.1: 1–3 px quads with sub-pixel alpha).
    /// Stars fainter than <see cref="LimitingMagnitude"/> are invisible. Over the faintest <see cref="FadeMagnitudes"/>
    /// they fade in at <see cref="MinSizePx"/>; brighter stars are fully opaque and grow log-linearly in magnitude up
    /// to <see cref="MaxSizePx"/> at <see cref="SaturationMagnitude"/>. Immutable and thread-safe.
    /// </summary>
    public sealed class SpriteMapping
    {
        public SpriteMapping(double limitingMagnitude = 6.5, double fadeMagnitudes = 1.5, double saturationMagnitude = -1.5,
            float minSizePx = 1f, float maxSizePx = 3f)
        {
            if (double.IsNaN(limitingMagnitude) || double.IsInfinity(limitingMagnitude)) throw new ArgumentOutOfRangeException(nameof(limitingMagnitude));
            if (!(fadeMagnitudes > 0)) throw new ArgumentOutOfRangeException(nameof(fadeMagnitudes));
            if (!(saturationMagnitude < limitingMagnitude - fadeMagnitudes)) throw new ArgumentOutOfRangeException(nameof(saturationMagnitude));
            if (!(minSizePx > 0) || !(maxSizePx >= minSizePx)) throw new ArgumentOutOfRangeException(nameof(maxSizePx));
            LimitingMagnitude = limitingMagnitude;
            FadeMagnitudes = fadeMagnitudes;
            SaturationMagnitude = saturationMagnitude;
            MinSizePx = minSizePx;
            MaxSizePx = maxSizePx;
        }

        public double LimitingMagnitude { get; }
        public double FadeMagnitudes { get; }
        public double SaturationMagnitude { get; }
        public float MinSizePx { get; }
        public float MaxSizePx { get; }

        public static SpriteMapping Default { get; } = new SpriteMapping();

        /// <summary>A copy with another limiting magnitude (e.g. a telescope or "faint stars" setting), shifting the whole curve.</summary>
        public SpriteMapping WithLimitingMagnitude(double limitingMagnitude)
        {
            double shift = limitingMagnitude - LimitingMagnitude;
            return new SpriteMapping(limitingMagnitude, FadeMagnitudes, SaturationMagnitude + shift, MinSizePx, MaxSizePx);
        }

        public SpriteAppearance Map(double apparentMagnitude)
        {
            if (double.IsNaN(apparentMagnitude) || apparentMagnitude >= LimitingMagnitude) return default;
            double above = LimitingMagnitude - apparentMagnitude;
            if (above < FadeMagnitudes) return new SpriteAppearance((float)(above / FadeMagnitudes), MinSizePx);
            double t = (LimitingMagnitude - FadeMagnitudes - apparentMagnitude) / (LimitingMagnitude - FadeMagnitudes - SaturationMagnitude);
            t = Math.Min(1, t);
            return new SpriteAppearance(1f, (float)(MinSizePx + (MaxSizePx - MinSizePx) * t));
        }
    }
}
