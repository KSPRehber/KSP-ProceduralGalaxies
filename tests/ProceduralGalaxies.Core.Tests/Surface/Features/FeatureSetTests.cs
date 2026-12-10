using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.GoldenCheck;
using ProceduralGalaxies.GoldenCheck.Stubs;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface.Features
{
    /// <summary>The stored feature set (SFD6): codec node FEATURESET, <c>Scaled</c>, <c>Problem</c>, digest and the <c>SurfaceSpec</c> plumbing.</summary>
    public class FeatureSetTests
    {
        private static readonly double NegZero = BitConverter.Int64BitsToDouble(unchecked((long)0x8000_0000_0000_0000UL));
        private static readonly double NanPayload = BitConverter.Int64BitsToDouble(0x7FF8_0000_0000_1234L);
        private static readonly double NegNanPayload = BitConverter.Int64BitsToDouble(unchecked((long)0xFFF4_0000_0000_0001UL));
        private static readonly double Sub = BitConverter.Int64BitsToDouble(1);

        private static BodyCharacter Character(Busyness b = Busyness.Moderate, MareClass mare = MareClass.Partial, double fraction = 0.12) =>
            new BodyCharacter(b, Theme.Mare, Contrast.High, ReliefCharacter.Rounded, PaletteFamily.Basaltic, mare, fraction);

        private static FeatureRecord Record(int number, RecordFlags flags, params (double Value, ParamScale Scale)[] values) =>
            new FeatureRecord(number, flags, 0x1234_5678_9ABC_DEF0UL ^ (ulong)number, values.Select(v => v.Value).ToArray(), values.Select(v => v.Scale).ToArray());

        private static FeatureSet Valid() =>
            new FeatureSet(Character(), new[]
            {
                Record(55, RecordFlags.Signature, (0.6, ParamScale.Direction), (0.8, ParamScale.Direction), (0, ParamScale.Direction), (250_000, ParamScale.Length),
                    (-3000, ParamScale.Height)),
                Record(12, RecordFlags.None, (7, ParamScale.Count), (0.25, ParamScale.None), (40, ParamScale.RadialHeight)),
                Record(3, RecordFlags.Default),
            });

        private static List<KeyValuePair<string, string>> Pairs(FeatureSet set) =>
            FeatureSetCodec.Encode(set).Select(l => new KeyValuePair<string, string>(l.Key, l.Value)).ToList();

        private static FeatureSet RoundTrip(FeatureSet set)
        {
            Assert.True(FeatureSetCodec.TryDecode(Pairs(set), out FeatureSet back, out string error), error);
            return back;
        }

        [Fact]
        public void Records_AreKeptInNumberOrder()
        {
            FeatureSet s = Valid();
            Assert.Equal(new[] { 3, 12, 55 }, s.Records.Select(r => r.Number).ToArray());
            Assert.Equal(new List<int> { 55 }, s.Signatures());
            Assert.NotNull(s.Find(12));
            Assert.Null(s.Find(13));
            Assert.Null(s.Problem(FeatureSet.FirstVersion, 1e6));
        }

        [Fact]
        public void Codec_RoundTripsBitExactly()
        {
            FeatureSet s = Valid();
            FeatureSet back = RoundTrip(s);
            Assert.Equal(s, back);
            Assert.Equal(s.Digest(7), back.Digest(7));
            Assert.Equal(Pairs(s), Pairs(back));
            // The comment names the feature when a registry is given, and never breaks a ConfigNode line.
            var named = FeatureSetCodec.Encode(s, n => n == 55 ? "Multi-ring {basin} // x" : null);
            Assert.Contains("Multi-ring (basin) / x", named[3].Comment);
            foreach (var line in named)
            {
                Assert.DoesNotContain("{", line.Comment);
                Assert.DoesNotContain("//", line.Comment);
                Assert.DoesNotContain("\n", line.Value);
            }
        }

        /// <summary>Values selection never makes (the in-game codec probe's edge body carries the same set).</summary>
        [Fact]
        public void Codec_RoundTripsEdgeValues()
        {
            var character = new BodyCharacter((Busyness)255, (Theme)uint.MaxValue, 0, (ReliefCharacter)200, (PaletteFamily)255, (MareClass)7, NegNanPayload);
            var odd = new FeatureRecord(int.MaxValue, (RecordFlags)255, ulong.MaxValue,
                new[] { NegZero, NanPayload, NegNanPayload, Sub, -Sub, double.PositiveInfinity, double.NegativeInfinity, double.MaxValue, double.Epsilon, 1.0 / 3 },
                new[] { ParamScale.None, ParamScale.Length, ParamScale.Height, ParamScale.RadialHeight, ParamScale.Direction, ParamScale.Direction,
                        ParamScale.Direction, ParamScale.Count, ParamScale.Count, ParamScale.None });
            var empty = new FeatureRecord(0, RecordFlags.None, 0, new double[0], new ParamScale[0]);
            var set = new FeatureSet(character, new[] { odd, empty });
            FeatureSet back = RoundTrip(set);
            Assert.Equal(set, back);
            Assert.Equal(BitConverter.DoubleToInt64Bits(NanPayload), BitConverter.DoubleToInt64Bits(back.Records[1][1]));
            Assert.Equal(BitConverter.DoubleToInt64Bits(NegZero), BitConverter.DoubleToInt64Bits(back.Records[1][0]));
            Assert.NotNull(set.Problem(FeatureSet.FirstVersion, 1e6));
        }

        [Fact]
        public void Codec_RoundTripsEveryStubSelection()
        {
            int sets = 0;
            foreach (SystemSelection sel in FeatureSample.Selections(FeatureStubs.Registry))
                foreach (BodySelection b in sel.Bodies)
                {
                    if (!b.Features.Any) continue;
                    FeatureSet back = RoundTrip(b.Features);
                    Assert.Equal(b.Features, back);
                    Assert.Equal(b.Features.Digest(0), back.Digest(0));
                    sets++;
                }
            Assert.True(sets > 10_000, sets + " sets");
        }

        [Theory]
        [InlineData("records without a character line", "record", "901,0,0x0000000000000001,n,0x3FF0000000000000")]
        [InlineData("bad character", "character", "1,2,3")]
        [InlineData("bad character", "character", "1,2,3,4,5,6,notadouble")]
        [InlineData("seed", "record", "901,0,12,n,0x3FF0000000000000")]
        [InlineData("value count", "record", "901,0,0x0000000000000001,nn,0x3FF0000000000000")]
        [InlineData("scale letter", "record", "901,0,0x0000000000000001,q,0x3FF0000000000000")]
        [InlineData("number", "record", "-901,0,0x0000000000000001,n,0x3FF0000000000000")]
        [InlineData("flags", "record", "901,256,0x0000000000000001,n,0x3FF0000000000000")]
        [InlineData("value 0", "record", "901,0,0x0000000000000001,n,abc")]
        [InlineData("fields", "record", "901,0")]
        public void Codec_RefusesBadLines(string why, string key, string value)
        {
            var pairs = new List<KeyValuePair<string, string>>();
            if (key == "record" && why != "records without a character line")
                pairs.Add(new KeyValuePair<string, string>("character", "1,1,2,1,1,0,0x0000000000000000"));
            pairs.Add(new KeyValuePair<string, string>(key, value));
            Assert.False(FeatureSetCodec.TryDecode(pairs, out FeatureSet set, out string error));
            Assert.Contains(why, error);
            Assert.Same(FeatureSet.None, set);
        }

        [Fact]
        public void Codec_RefusesTwoCharacterLinesAndIgnoresUnknownKeys()
        {
            var pairs = Pairs(Valid());
            pairs.Insert(1, new KeyValuePair<string, string>("note", "a later unit's key"));
            Assert.True(FeatureSetCodec.TryDecode(pairs, out FeatureSet back, out _));
            Assert.Equal(Valid(), back);
            pairs.Add(new KeyValuePair<string, string>("character", pairs[0].Value));
            Assert.False(FeatureSetCodec.TryDecode(pairs, out _, out string error));
            Assert.Contains("two character lines", error);
        }

        [Fact]
        public void None_WritesNothingAndChangesNoDigest()
        {
            Assert.False(FeatureSet.None.Any);
            Assert.Empty(FeatureSetCodec.Encode(FeatureSet.None));
            Assert.True(FeatureSetCodec.TryDecode(new List<KeyValuePair<string, string>>(), out FeatureSet none, out _));
            Assert.Same(FeatureSet.None, none);
            Assert.Equal(12345UL, FeatureSet.None.Digest(12345UL));
            Assert.Equal(0, FeatureSet.None.StoredBytes());
            for (int v = 1; v <= 9; v++) Assert.Null(FeatureSet.None.Problem(v, 1e6));
            Assert.Equal(FeatureSet.None, new FeatureSet(BodyCharacter.None, new FeatureRecord[0]));
            Assert.NotEqual(Valid().Digest(1), FeatureSet.None.Digest(1));
        }

        [Fact]
        public void Problem_CatchesEachDefect()
        {
            const double max = 1e6;
            Assert.Contains("version", Valid().Problem(4, max));
            Assert.NotNull(new FeatureSet(BodyCharacter.None, new[] { Record(3, RecordFlags.None) }).Problem(5, max));
            Assert.NotNull(new FeatureSet(Character(Busyness.None), new FeatureRecord[0]).Problem(5, max));
            Assert.NotNull(new FeatureSet(Character(mare: MareClass.NoMaria, fraction: 0.2), new FeatureRecord[0]).Problem(5, max));
            Assert.NotNull(new FeatureSet(Character(), new[] { Record(3, RecordFlags.None), Record(3, RecordFlags.None) }).Problem(5, max));
            Assert.NotNull(new FeatureSet(Character(), new[] { Record(1000, RecordFlags.None) }).Problem(5, max));
            Assert.NotNull(new FeatureSet(Character(), new[] { Record(3, (RecordFlags)64) }).Problem(5, max));
            Assert.NotNull(new FeatureSet(Character(), new[] { Record(3, RecordFlags.None, (double.NaN, ParamScale.None)) }).Problem(5, max));
            Assert.NotNull(new FeatureSet(Character(), new[] { Record(3, RecordFlags.None, (2e6, ParamScale.Height)) }).Problem(5, max));
            Assert.NotNull(new FeatureSet(Character(), new[] { Record(3, RecordFlags.None, (2e6, ParamScale.RadialHeight)) }).Problem(5, max));
            Assert.NotNull(new FeatureSet(Character(), new[] { Record(3, RecordFlags.None, (2e9, ParamScale.Length)) }).Problem(5, max));
            Assert.NotNull(new FeatureSet(Character(), new[] { Record(3, RecordFlags.None, (2.5, ParamScale.Count)) }).Problem(5, max));
            Assert.NotNull(new FeatureSet(Character(), new[] { Record(3, RecordFlags.None, (-1, ParamScale.Count)) }).Problem(5, max));
            Assert.NotNull(new FeatureSet(Character(), new[] { Record(3, RecordFlags.None, (1, ParamScale.Direction), (0, ParamScale.Direction)) }).Problem(5, max));
            Assert.NotNull(new FeatureSet(Character(), new[]
            {
                Record(3, RecordFlags.None, (1, ParamScale.Direction), (1, ParamScale.Direction), (0, ParamScale.Direction)),
            }).Problem(5, max));
            Assert.NotNull(new FeatureSet(Character(), new[] { Record(3, RecordFlags.None, (1, (ParamScale)9)) }).Problem(5, max));
            var many = Enumerable.Range(1, FeatureSet.MaxRecords + 1).Select(n => Record(n, RecordFlags.None)).ToArray();
            Assert.NotNull(new FeatureSet(Character(), many).Problem(5, max));
            Assert.Null(new FeatureSet(Character(), many.Take(FeatureSet.MaxRecords)).Problem(5, max));
        }

        [Fact]
        public void Scaled_ScalesTheDeclaredKindsOnly()
        {
            FeatureSet s = Valid();
            Assert.Equal(s, s.Scaled(1));
            Assert.Equal(s, s.Scaled(1, 1));
            FeatureSet t = s.Scaled(0.5, 4);
            Assert.Equal(s.Character, t.Character);
            FeatureRecord a = s.Find(55)!, b = t.Find(55)!;
            Assert.Equal(new[] { 0.6, 0.8, 0, 1_000_000, -1500 }, b.Values.ToArray());
            Assert.Equal(a.Seed, b.Seed);
            Assert.Equal(a.Flags, b.Flags);
            FeatureRecord c = t.Find(12)!;
            Assert.Equal(new[] { 7, 0.25, 80 }, c.Values.ToArray()); // radial height: × length × height
            Assert.Null(t.Problem(FeatureSet.FirstVersion, 1e6));
            Assert.Same(FeatureSet.None, FeatureSet.None.Scaled(0.5, 2));
        }

        [Fact]
        public void Writer_BuildsWhatItIsTold()
        {
            FeatureWriter w = FeatureWriter.ForTest(77, RecordFlags.Signature, 99);
            Assert.True(w.IsSignature);
            w.Direction(0, 3, 4).Length(1e5).Height(-200).RadialHeight(5).Count(12).Param(0.5).Instance(1, 0, 0, 30);
            FeatureRecord r = w.ToRecord();
            Assert.Equal(12, r.Count);
            Assert.Equal(0.6, r[1], 15);
            Assert.Equal(0.8, r[2], 15);
            Assert.Equal(ParamScale.Direction, r.ScaleOf(0));
            Assert.Equal(ParamScale.Count, r.ScaleOf(6));
            Assert.Equal(ParamScale.None, r.ScaleOf(7));
            Assert.Null(r.Problem(1e6));
            Assert.Throws<ArgumentException>(() => FeatureWriter.ForTest(1).Param(1, ParamScale.Direction));
            Assert.ThrowsAny<ArgumentException>(() => FeatureWriter.ForTest(1).Count(-1));
            Assert.Throws<ArgumentException>(() => FeatureWriter.ForTest(1).Direction(0, 0, 0));
        }

        /// <summary>SurfaceSpec carries the set: generated specs (versions 1-4) hold none, a copy with a set keeps every other field, and an empty set changes no digest.</summary>
        [Fact]
        public void SurfaceSpec_CarriesTheSet()
        {
            int surfaces = 0;
            foreach (var (_, spec) in Golden.SystemsForSurfaces().Take(12))
                foreach (var (_, surface) in SurfaceDigest.Surfaces(spec))
                {
                    surfaces++;
                    Assert.Same(FeatureSet.None, surface.FeatureSet);
                    SurfaceSpec same = FeatureSpecs.With(surface, FeatureSet.None);
                    Assert.Equal(SurfaceDigest.Of(surface), SurfaceDigest.Of(same));
                    SurfaceSpec with = FeatureSpecs.With(surface, Valid());
                    foreach (PropertyInfo p in typeof(SurfaceSpec).GetProperties())
                    {
                        if (p.Name == nameof(SurfaceSpec.FeatureSet)) continue;
                        Assert.Equal(p.GetValue(surface), p.GetValue(with));
                    }
                    Assert.Same(surface.Features, with.Features);
                    Assert.Same(surface.Landforms, with.Landforms);
                    Assert.NotEqual(SurfaceDigest.Of(surface), SurfaceDigest.Of(with));
                    Assert.True(surface.IsValid(out _));
                    Assert.False(with.IsValid(out string reason)); // version 4 holds no features
                    Assert.StartsWith("feature set", reason);
                }
            Assert.True(surfaces > 10);
        }
    }
}
