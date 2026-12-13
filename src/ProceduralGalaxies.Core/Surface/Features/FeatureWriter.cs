using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Determinism;

namespace ProceduralGalaxies.Core.Surface.Features
{
    /// <summary>
    /// Collects one feature's seeded parameters into its <see cref="FeatureRecord"/> (<see cref="FeatureDef.Draw"/>). Every
    /// value carries its scaling kind, so the generic <see cref="FeatureSet.Scaled"/> works on it. Write the same values in
    /// the same order for the same inputs; geometry is computed on the real body (real radius, real gravity) and lengths
    /// are scaled to the KSP body later by the radius ratio (research 30 §4.0 "Sizes on KSP bodies: one rule").
    /// </summary>
    public sealed class FeatureWriter
    {
        private readonly List<double> _values = new List<double>();
        private readonly List<ParamScale> _scales = new List<ParamScale>();

        internal FeatureWriter(int number, RecordFlags flags, ulong seed)
        {
            Number = number;
            Flags = flags;
            Seed = seed;
        }

        /// <summary>A writer outside selection (tests, previews).</summary>
        public static FeatureWriter ForTest(int number, RecordFlags flags = RecordFlags.None, ulong seed = 0) => new FeatureWriter(number, flags, seed);

        public int Number { get; }
        public RecordFlags Flags { get; }
        /// <summary>The record's seed for the feature's terms (<see cref="FeatureRecord.Seed"/>).</summary>
        public ulong Seed { get; }

        /// <summary>The body's signature (hero) feature: size it to read from orbit (research 30 §8.3: at least 5-10 % of the radius).</summary>
        public bool IsSignature => (Flags & RecordFlags.Signature) != 0;

        /// <summary>Values written so far.</summary>
        public int Written => _values.Count;

        /// <summary>Writes one value with its scaling kind.</summary>
        public FeatureWriter Param(double value, ParamScale scale = ParamScale.None)
        {
            if (scale == ParamScale.Direction) throw new ArgumentException("write directions with Direction(x, y, z)", nameof(scale));
            if (scale == ParamScale.Count && (value < 0 || value != Math.Floor(value))) throw new ArgumentOutOfRangeException(nameof(value), "counts are non-negative integers");
            if (_values.Count >= FeatureRecord.MaxValues) throw new InvalidOperationException("more than " + FeatureRecord.MaxValues + " values in SF-" + Number);
            _values.Add(value);
            _scales.Add(scale);
            return this;
        }

        /// <summary>A horizontal length in metres on the real body.</summary>
        public FeatureWriter Length(double metres) => Param(metres, ParamScale.Length);

        /// <summary>A height in KSP metres (scaled when the relief is fitted under the air).</summary>
        public FeatureWriter Height(double metres) => Param(metres, ParamScale.Height);

        /// <summary>A height computed as a share of the real radius: scaled by the radius ratio and the relief fit.</summary>
        public FeatureWriter RadialHeight(double metres) => Param(metres, ParamScale.RadialHeight);

        public FeatureWriter Count(int n) => Param(n, ParamScale.Count);

        /// <summary>A unit vector (body frame), normalised here so the record is always valid.</summary>
        public FeatureWriter Direction(double x, double y, double z)
        {
            double n = DetMath.Sqrt(x * x + y * y + z * z);
            if (!(n > 1e-12) || double.IsInfinity(n)) throw new ArgumentException("not a direction");
            if (_values.Count + 3 > FeatureRecord.MaxValues) throw new InvalidOperationException("more than " + FeatureRecord.MaxValues + " values in SF-" + Number);
            _values.Add(x / n);
            _values.Add(y / n);
            _values.Add(z / n);
            _scales.Add(ParamScale.Direction);
            _scales.Add(ParamScale.Direction);
            _scales.Add(ParamScale.Direction);
            return this;
        }

        /// <summary>A placed instance: its centre direction and its radius in metres on the real body.</summary>
        public FeatureWriter Instance(double x, double y, double z, double radiusM) => Direction(x, y, z).Length(radiusM);

        internal FeatureRecord Build() => new FeatureRecord(Number, Flags, Seed, _values, _scales);

        /// <summary>The record written so far (tests, previews).</summary>
        public FeatureRecord ToRecord() => Build();
    }
}
