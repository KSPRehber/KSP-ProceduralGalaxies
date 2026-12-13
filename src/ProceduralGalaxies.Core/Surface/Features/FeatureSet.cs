using System;
using System.Collections.Generic;
using System.Text;
using ProceduralGalaxies.Core.Determinism;

namespace ProceduralGalaxies.Core.Surface.Features
{
    /// <summary>
    /// The generic stored block of a surface's selected features (plan SFD6): the body character and one
    /// <see cref="FeatureRecord"/> per selected feature, in SF order. Every record declares how its values scale, so
    /// <see cref="Scaled"/>, <see cref="Equals(FeatureSet)"/>, <see cref="Problem"/>, the save codec (node FEATURESET,
    /// <see cref="FeatureSetCodec"/>) and the golden digest handle every feature without edits.
    /// <para>Absent means none: <see cref="None"/> is what every surface of versions 1-4 holds, and it adds nothing to the
    /// digest, the codec or the spec's equality, so those surfaces stay bit-identical.</para>
    /// </summary>
    public sealed class FeatureSet : IEquatable<FeatureSet>
    {
        /// <summary>The first surface version that may hold a feature set (wave 1).</summary>
        public const int FirstVersion = 5;
        /// <summary>
        /// Most records on one body: the busiest budget (12) plus three signatures, a forced one, regime defaults and
        /// anomalies, with room to spare.
        /// </summary>
        public const int MaxRecords = 48;

        /// <summary>No features and no character.</summary>
        public static readonly FeatureSet None = new FeatureSet(BodyCharacter.None, Array.Empty<FeatureRecord>());

        private readonly FeatureRecord[] _records;

        /// <summary>A set of <paramref name="records"/>, put in SF order (the order is part of the stored form).</summary>
        public FeatureSet(BodyCharacter character, IEnumerable<FeatureRecord> records)
        {
            if (records == null) throw new ArgumentNullException(nameof(records));
            Character = character;
            var list = new List<FeatureRecord>(records);
            foreach (FeatureRecord r in list)
                if (r == null) throw new ArgumentException("null record", nameof(records));
            // Insertion sort by number: stable and independent of the runtime's sort.
            for (int i = 1; i < list.Count; i++)
            {
                FeatureRecord x = list[i];
                int j = i - 1;
                while (j >= 0 && list[j].Number > x.Number)
                {
                    list[j + 1] = list[j];
                    j--;
                }
                list[j + 1] = x;
            }
            _records = list.ToArray();
        }

        public BodyCharacter Character { get; }

        /// <summary>The records, in SF order.</summary>
        public IReadOnlyList<FeatureRecord> Records => _records;

        public int Count => _records.Length;

        /// <summary>True when the set holds a character or a record (a stored FEATURESET node).</summary>
        public bool Any => !Character.Equals(BodyCharacter.None) || _records.Length > 0;

        /// <summary>The record of feature <paramref name="number"/>, or null.</summary>
        public FeatureRecord? Find(int number)
        {
            foreach (FeatureRecord r in _records)
                if (r.Number == number) return r;
            return null;
        }

        public bool Contains(int number) => Find(number) != null;

        /// <summary>The SF numbers of the signature records, in SF order.</summary>
        public List<int> Signatures()
        {
            var list = new List<int>();
            foreach (FeatureRecord r in _records)
                if (r.IsSignature) list.Add(r.Number);
            return list;
        }

        /// <summary>
        /// The same set with every record scaled (<see cref="FeatureRecord.Scaled"/>): heights × <paramref name="heightFactor"/>
        /// (the relief fitted under the air, as <see cref="SurfaceFeatures.Scaled"/> does) and lengths ×
        /// <paramref name="lengthFactor"/> (the KSP radius ratio: features are drawn on the real body, research 30 §4.0).
        /// </summary>
        public FeatureSet Scaled(double heightFactor, double lengthFactor = 1)
        {
            if (_records.Length == 0) return this;
            var r = new FeatureRecord[_records.Length];
            for (int i = 0; i < r.Length; i++) r[i] = _records[i].Scaled(heightFactor, lengthFactor);
            return new FeatureSet(Character, r);
        }

        /// <summary>
        /// Why the set cannot be stored or evaluated at terrain rules <paramref name="version"/>, or null. Versions before
        /// <see cref="FirstVersion"/> hold none; heights are bounded by <paramref name="maxAmplitudeM"/>.
        /// </summary>
        public string? Problem(int version, double maxAmplitudeM)
        {
            if (!Any) return null;
            if (version < FirstVersion) return "feature set before version " + FirstVersion;
            if (!Character.IsSet) return "records without a character";
            string? c = Character.Problem();
            if (c != null) return c;
            if (_records.Length > MaxRecords) return "too many records";
            for (int i = 0; i < _records.Length; i++)
            {
                if (i > 0 && _records[i].Number <= _records[i - 1].Number) return "duplicate SF-" + _records[i].Number;
                string? p = _records[i].Problem(maxAmplitudeM);
                if (p != null) return "SF-" + _records[i].Number + ": " + p;
            }
            return null;
        }

        /// <summary>Bitwise equality of the character and every record.</summary>
        public bool Equals(FeatureSet? o)
        {
            if (ReferenceEquals(this, o)) return true;
            if (o == null || !Character.Equals(o.Character) || o._records.Length != _records.Length) return false;
            for (int i = 0; i < _records.Length; i++)
                if (!_records[i].Equals(o._records[i])) return false;
            return true;
        }

        public override bool Equals(object? obj) => obj is FeatureSet s && Equals(s);

        public override int GetHashCode() => Character.GetHashCode() ^ (_records.Length << 24);

        /// <summary>
        /// Folds the set into <paramref name="h"/> (the golden surface digest). An empty set returns <paramref name="h"/>
        /// unchanged, so surfaces without features keep their digests.
        /// </summary>
        public ulong Digest(ulong h)
        {
            if (!Any) return h;
            h = AddressHash.Combine(h, 0x4645_4154_5345_5400UL); // "FEATSET"
            h = Character.Digest(h);
            h = AddressHash.Combine(h, (ulong)_records.Length);
            foreach (FeatureRecord r in _records) h = r.Digest(h);
            return h;
        }

        /// <summary>A rough size of the stored node in bytes (ConfigNode text: values as bit patterns, short comments).</summary>
        public int StoredBytes()
        {
            if (!Any) return 0;
            int n = 40 + 60; // node header and character line
            foreach (FeatureRecord r in _records) n += 50 + r.Count * 20;
            return n;
        }

        public override string ToString()
        {
            if (!Any) return "no features";
            var sb = new StringBuilder(Character.ToString());
            foreach (FeatureRecord r in _records) sb.Append("; ").Append(r);
            return sb.ToString();
        }
    }
}
