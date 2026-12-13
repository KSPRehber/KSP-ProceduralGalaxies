using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ProceduralGalaxies.Core.Determinism;

namespace ProceduralGalaxies.Core.Surface.Features
{
    /// <summary>
    /// One selected feature on one body, as stored in its <see cref="FeatureSet"/> (plan SFD6): the SF number, why it is
    /// there, a seed for its terms, and its parameters in the order the feature's <see cref="FeatureDef.Draw"/> wrote them,
    /// each with a <see cref="ParamScale"/>. Self-describing, so scaling, validation, the codec and the digest never need
    /// the feature's code. Immutable.
    /// </summary>
    public sealed class FeatureRecord : IEquatable<FeatureRecord>
    {
        /// <summary>Most values in one record (a province set of about 40 seeds × 5 values fits).</summary>
        public const int MaxValues = 256;

        private readonly double[] _values;
        private readonly ParamScale[] _scales;

        public FeatureRecord(int number, RecordFlags flags, ulong seed, IReadOnlyList<double> values, IReadOnlyList<ParamScale> scales)
        {
            if (values == null) throw new ArgumentNullException(nameof(values));
            if (scales == null) throw new ArgumentNullException(nameof(scales));
            if (values.Count != scales.Count) throw new ArgumentException("one scale per value", nameof(scales));
            Number = number;
            Flags = flags;
            Seed = seed;
            _values = new double[values.Count];
            _scales = new ParamScale[scales.Count];
            for (int i = 0; i < _values.Length; i++)
            {
                _values[i] = values[i];
                _scales[i] = scales[i];
            }
        }

        /// <summary>The research 30 SF number.</summary>
        public int Number { get; }
        public RecordFlags Flags { get; }
        /// <summary>A seed for the feature's terms (noise, placement), from its parameter stream.</summary>
        public ulong Seed { get; }
        public int Count => _values.Length;
        public double this[int i] => _values[i];
        public ParamScale ScaleOf(int i) => _scales[i];
        public IReadOnlyList<double> Values => _values;
        public IReadOnlyList<ParamScale> Scales => _scales;

        public bool IsSignature => (Flags & RecordFlags.Signature) != 0;

        /// <summary>
        /// The same record with every <see cref="ParamScale.Length"/> value × <paramref name="lengthFactor"/>, every
        /// <see cref="ParamScale.Height"/> value × <paramref name="heightFactor"/> and every
        /// <see cref="ParamScale.RadialHeight"/> value × both. Directions, counts and pure numbers are unchanged.
        /// </summary>
        public FeatureRecord Scaled(double heightFactor, double lengthFactor)
        {
            var v = new double[_values.Length];
            for (int i = 0; i < v.Length; i++)
            {
                double x = _values[i];
                switch (_scales[i])
                {
                    case ParamScale.Length: x *= lengthFactor; break;
                    case ParamScale.Height: x *= heightFactor; break;
                    case ParamScale.RadialHeight: x = x * lengthFactor * heightFactor; break;
                }
                v[i] = x;
            }
            return new FeatureRecord(Number, Flags, Seed, v, _scales);
        }

        /// <summary>Why the record is invalid, or null. <paramref name="maxAmplitudeM"/> bounds heights as <see cref="SurfaceSpec.IsValid"/> does.</summary>
        public string? Problem(double maxAmplitudeM)
        {
            if (Number < FeatureAttribute.MinNumber || Number > FeatureAttribute.MaxStubNumber) return "number";
            if ((Flags & ~RecordFlags.All) != 0) return "flags";
            if (_values.Length > MaxValues) return "too many values";
            for (int i = 0; i < _values.Length; i++)
            {
                double x = _values[i];
                if (double.IsNaN(x) || double.IsInfinity(x)) return "value " + i.ToString(CultureInfo.InvariantCulture) + " not finite";
                switch (_scales[i])
                {
                    case ParamScale.None:
                        break;
                    case ParamScale.Length:
                        if (Math.Abs(x) > 1e9) return "length " + i.ToString(CultureInfo.InvariantCulture);
                        break;
                    case ParamScale.Height:
                    case ParamScale.RadialHeight:
                        if (Math.Abs(x) > maxAmplitudeM) return "height " + i.ToString(CultureInfo.InvariantCulture);
                        break;
                    case ParamScale.Count:
                        if (x < 0 || x > 1e6 || x != Math.Floor(x)) return "count " + i.ToString(CultureInfo.InvariantCulture);
                        break;
                    case ParamScale.Direction:
                        if (i + 2 >= _values.Length || _scales[i + 1] != ParamScale.Direction || _scales[i + 2] != ParamScale.Direction)
                            return "direction " + i.ToString(CultureInfo.InvariantCulture) + " not three values";
                        double n = x * x + _values[i + 1] * _values[i + 1] + _values[i + 2] * _values[i + 2];
                        if (double.IsNaN(n) || Math.Abs(n - 1) > 1e-9) return "direction " + i.ToString(CultureInfo.InvariantCulture) + " not a unit vector";
                        i += 2;
                        break;
                    default:
                        return "scale " + i.ToString(CultureInfo.InvariantCulture);
                }
            }
            return null;
        }

        /// <summary>Bitwise equality of every field (as the save codec's <c>Differences</c> compares).</summary>
        public bool Equals(FeatureRecord? o)
        {
            if (o == null || o.Number != Number || o.Flags != Flags || o.Seed != Seed || o._values.Length != _values.Length) return false;
            for (int i = 0; i < _values.Length; i++)
                if (_scales[i] != o._scales[i] || BitConverter.DoubleToInt64Bits(_values[i]) != BitConverter.DoubleToInt64Bits(o._values[i])) return false;
            return true;
        }

        public override bool Equals(object? obj) => obj is FeatureRecord r && Equals(r);

        public override int GetHashCode() => Number ^ (int)Seed ^ (_values.Length << 16);

        /// <summary>Folds the record into <paramref name="h"/>, doubles by their bits.</summary>
        public ulong Digest(ulong h)
        {
            h = AddressHash.Combine(h, (ulong)Number);
            h = AddressHash.Combine(h, (ulong)Flags);
            h = AddressHash.Combine(h, Seed);
            h = AddressHash.Combine(h, (ulong)_values.Length);
            for (int i = 0; i < _values.Length; i++)
            {
                h = AddressHash.Combine(h, (ulong)_scales[i]);
                h = AddressHash.Combine(h, (ulong)BitConverter.DoubleToInt64Bits(_values[i]));
            }
            return h;
        }

        public override string ToString()
        {
            var sb = new StringBuilder();
            sb.Append("SF-").Append(Number.ToString("000", CultureInfo.InvariantCulture));
            if (Flags != RecordFlags.None) sb.Append(" [").Append(Flags.ToString()).Append(']');
            sb.Append(" (");
            for (int i = 0; i < _values.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(FeatureSetCodec.ScaleLetter(_scales[i])).Append(' ').Append(_values[i].ToString("G6", CultureInfo.InvariantCulture));
            }
            return sb.Append(')').ToString();
        }
    }
}
