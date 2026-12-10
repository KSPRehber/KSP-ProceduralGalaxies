using System;
using System.Collections.Generic;
using System.Reflection;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Surface.State;
using Xunit;

namespace ProceduralGalaxies.Core.Tests.Surface.Features
{
    /// <summary>
    /// The feature contract (plan "Every unit"): every feature's test class derives from this with its own type, and the
    /// facts below run for it. Wave 0 (W5) provides the declaration, eligibility, determinism, version, codec,
    /// <c>Scaled</c>, exclusion and share parts; W6 adds the terrain parts (heights inside <c>RawMin</c>/<c>RawMax</c> over
    /// 100,000 directions on 20 bodies, no allocation per sample), W7 the continuity and slope walk, W8 the F rules and the
    /// rarity ledger tolerance, each as a further <c>partial</c> file of this class.
    /// <para>Usage: <c>public sealed class SF055Contract : FeatureContract&lt;MultiRingBasin&gt; { }</c>. A feature registered
    /// outside the Core registry (the stubs) overrides <see cref="Registry"/>.</para>
    /// </summary>
    public abstract partial class FeatureContract<T> where T : FeatureDef
    {
        /// <summary>The registry the feature lives in (the Core registry unless overridden).</summary>
        protected virtual FeatureRegistry Registry => FeatureRegistry.Default;

        /// <summary>Whether the sample must hold at least one eligible body (false only for features no sampled body can meet).</summary>
        protected virtual bool ExpectEligibleInSample => true;

        /// <summary>The feature's declaration, read from its type.</summary>
        protected static FeatureAttribute Declaration =>
            typeof(T).GetCustomAttribute<FeatureAttribute>(false) ?? throw new InvalidOperationException(typeof(T).Name + " has no [Feature].");

        /// <summary>The registered instance.</summary>
        protected FeatureDef Def
        {
            get
            {
                FeatureDef? d = Registry.Find(Declaration.Number);
                Assert.True(d != null, typeof(T).Name + " is not in the registry");
                Assert.IsType<T>(d);
                return d!;
            }
        }

        /// <summary>A character for drawing outside selection: the body's natural one.</summary>
        protected static BodyCharacter NaturalCharacter(PlanetState s) => BodyCharacter.Draw(s, FeatureStreams.BodyBase(s.Id));

        /// <summary>Draws the feature on <paramref name="s"/> as selection would (its own parameter stream).</summary>
        protected FeatureRecord DrawOn(PlanetState s, BodyCharacter c, RecordFlags flags = RecordFlags.None)
        {
            FeatureDef d = Def;
            ulong hash = FeatureStreams.Params(FeatureStreams.BodyBase(s.Id), d.Number);
            var stream = new FeatureStream(hash);
            FeatureWriter w = FeatureWriter.ForTest(d.Number, flags, Determinism.AddressHash.Combine(hash, FeatureStreams.SeedTag));
            d.Draw(s, c, ref stream, w);
            return w.ToRecord();
        }

        [Fact]
        public void Declaration_IsValidAndRegistered()
        {
            FeatureAttribute a = Declaration;
            bool stub = a.Number >= FeatureAttribute.FirstStubNumber;
            Assert.Null(FeatureRegistry.Problem(a, allowStubs: stub));
            Assert.Equal(a.Number, Def.Number);
            Assert.Same(Def, Registry.Features[Registry.IndexOf(a.Number)]);
            Assert.NotNull(typeof(T).GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null));
            // Stateless: no instance fields (instances are shared across threads).
            Assert.Empty(typeof(T).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly));
        }

        /// <summary>
        /// Eligibility is a hard veto: over the sample's selections no body whose needs are not met holds the feature, and the
        /// verdict is a pure function of the state (the same twice).
        /// </summary>
        [Fact]
        public void Eligibility_NeverViolated()
        {
            FeatureDef d = Def;
            int eligible = 0, held = 0;
            foreach (SystemSelection sel in FeatureSample.Selections(Registry))
                foreach (BodySelection b in sel.Bodies)
                {
                    if (!b.State.HasSolidSurface) continue;
                    Eligibility e = d.Needs(b.State);
                    Assert.Equal(e, d.Needs(b.State));
                    Assert.True(e == Eligibility.No || e == Eligibility.Eligible || e == Eligibility.Favoured, d + ": eligibility " + e);
                    if (e != Eligibility.No) eligible++;
                    if (!b.Features.Contains(d.Number)) continue;
                    held++;
                    Assert.True(e != Eligibility.No, d + " selected on " + b.Id + ", which does not meet its needs");
                }
            if (ExpectEligibleInSample) Assert.True(eligible > 0, d + " is eligible on no sampled body");
            Assert.True(held <= eligible);
        }

        /// <summary>
        /// Forced rolls: the feature drawn on every eligible sampled state (not only the ones that roll it) gives a valid record,
        /// the same twice (same state, same record), within the record limits.
        /// </summary>
        [Fact]
        public void Draw_OnEveryEligibleState_IsValidAndRepeatable()
        {
            FeatureDef d = Def;
            foreach (PlanetState s in FeatureSample.SolidBodies)
            {
                if (d.Needs(s) == Eligibility.No) continue;
                BodyCharacter c = NaturalCharacter(s);
                double chance = d.Chance(s), weight = d.Weight(s, c);
                Assert.True(chance >= 0 && chance <= 1, d + ": chance " + chance + " on " + s.Id);
                Assert.True(weight >= 0 && !double.IsInfinity(weight), d + ": weight " + weight + " on " + s.Id);
                FeatureRecord r = DrawOn(s, c, d.Info.Signature ? RecordFlags.Signature : RecordFlags.None);
                Assert.True(r.Problem(1e6) == null, d + " on " + s.Id + ": " + r.Problem(1e6) + " " + r);
                Assert.True(r.Count <= FeatureRecord.MaxValues);
                Assert.Equal(r, DrawOn(s, c, d.Info.Signature ? RecordFlags.Signature : RecordFlags.None));
            }
        }

        /// <summary>Surface versions below <c>Since</c> never hold the feature (versions 1-4 hold no features at all).</summary>
        [Fact]
        public void BelowSince_NothingSelected()
        {
            FeatureDef d = Def;
            int below = d.Info.Since - 1;
            IReadOnlyList<SystemState> systems = FeatureSample.Systems;
            for (int i = 0; i < Math.Min(400, systems.Count); i++)
            {
                SystemSelection sel = SystemSelection.Compute(SystemState.Compute(systems[i].System, below), Registry);
                foreach (BodySelection b in sel.Bodies)
                {
                    Assert.False(b.Features.Contains(d.Number), d + " selected at version " + below);
                    if (below < FeatureSet.FirstVersion) Assert.False(b.Features.Any);
                }
            }
        }

        /// <summary>The stored records survive the save codec bit-exactly, and <c>Scaled</c> scales exactly the declared kinds.</summary>
        [Fact]
        public void Records_RoundTripCodecAndScaled()
        {
            FeatureDef d = Def;
            int checkedRecords = 0;
            foreach (SystemSelection sel in FeatureSample.Selections(Registry))
                foreach (BodySelection b in sel.Bodies)
                {
                    FeatureRecord? r = b.Features.Find(d.Number);
                    if (r == null) continue;
                    checkedRecords++;
                    var one = new FeatureSet(b.Features.Character, new[] { r });
                    var lines = new List<KeyValuePair<string, string>>();
                    foreach (var (key, value, _) in FeatureSetCodec.Encode(one, Registry.NameOf)) lines.Add(new KeyValuePair<string, string>(key, value));
                    Assert.True(FeatureSetCodec.TryDecode(lines, out FeatureSet back, out string error), error);
                    Assert.Equal(one, back);
                    Assert.Equal(one.Digest(1), back.Digest(1));

                    Assert.Equal(r, r.Scaled(1, 1));
                    FeatureRecord s = r.Scaled(2, 3);
                    for (int i = 0; i < r.Count; i++)
                    {
                        double k = r.ScaleOf(i) == ParamScale.Length ? 3 : r.ScaleOf(i) == ParamScale.Height ? 2 : r.ScaleOf(i) == ParamScale.RadialHeight ? 6 : 1;
                        Assert.Equal(r[i] * k, s[i]);
                    }
                    if (checkedRecords >= 2000) return;
                }
        }

        /// <summary>Exclusions and requirements hold on every sampled body that holds the feature.</summary>
        [Fact]
        public void Exclusions_AndRequirements_Honoured()
        {
            FeatureDef d = Def;
            int index = Registry.IndexOf(d.Number);
            IReadOnlyList<int> excludes = Registry.ExcludesOf(index), requires = Registry.RequiresOf(index);
            foreach (SystemSelection sel in FeatureSample.Selections(Registry))
                foreach (BodySelection b in sel.Bodies)
                {
                    if (!b.Features.Contains(d.Number)) continue;
                    foreach (int x in excludes) Assert.False(b.Features.Contains(x), d + " shares " + b.Id + " with SF-" + x + ", which it excludes");
                    if (requires.Count == 0) continue;
                    bool met = false;
                    foreach (int x in requires) met |= b.Features.Contains(x);
                    Assert.True(met, d + " on " + b.Id + " without any of its requirements");
                }
        }

        /// <summary>
        /// A signature feature's share of its eligible bodies lies in its tier's band (research 30 §4.0,
        /// <see cref="FeatureSelection.TierBand"/>), per tier when <see cref="FeatureDef.Rarity"/> varies by body, within the
        /// census's binomial tolerance (<see cref="FeatureCensus.BandVerdict"/>). Only roll winners become signatures, so the
        /// share follows the chance; a forced signature (common to rare only) counts as held. W8's ledger partial extends the
        /// band to every feature.
        /// </summary>
        [Fact]
        public void SignatureShare_InsideItsTierBand()
        {
            FeatureDef d = Def;
            if (!d.Info.Signature) return;
            var eligible = new long[(int)Tier.Anomaly + 1];
            var held = new long[eligible.Length];
            foreach (SystemSelection sel in FeatureSample.Selections(Registry))
                foreach (BodySelection b in sel.Bodies)
                {
                    if (!b.State.HasSolidSurface || d.Needs(b.State) == Eligibility.No) continue;
                    int t = (int)d.Rarity(b.State);
                    eligible[t]++;
                    if (b.Features.Contains(d.Number)) held[t]++;
                }
            for (Tier t = Tier.Common; t <= Tier.Anomaly; t++)
            {
                FeatureSelection.TierBand(t, out double low, out double high);
                Assert.True(FeatureCensus.BandVerdict(t, eligible[(int)t], held[(int)t]) == 0,
                    d + " is held on " + held[(int)t] + " of " + eligible[(int)t] + " eligible " + t + " bodies, outside the band " + low + "-" + high);
            }
        }

        /// <summary>
        /// The feature's share of sampled solid bodies, eligible and selected (the census prints the same per SF line). The
        /// rarity ledger's tolerance (W8) is asserted by its partial; here the share must be a share, and a regime default
        /// with no exclusions or requirements is on every eligible body with a chance above 0.
        /// </summary>
        [Fact]
        public void Share_IsAShareOfEligibleBodies()
        {
            FeatureDef d = Def;
            int index = Registry.IndexOf(d.Number);
            bool plainDefault = d.Info.Role == Role.Default && Registry.ExcludesOf(index).Count == 0 && Registry.RequiresOf(index).Count == 0;
            long bodies = 0, eligible = 0, held = 0, defaultMissing = 0;
            foreach (SystemSelection sel in FeatureSample.Selections(Registry))
                foreach (BodySelection b in sel.Bodies)
                {
                    if (!b.State.HasSolidSurface) continue;
                    bodies++;
                    bool e = d.Needs(b.State) != Eligibility.No;
                    bool has = b.Features.Contains(d.Number);
                    if (e) eligible++;
                    if (has) held++;
                    if (plainDefault && e && d.Chance(b.State) > 0 && !has) defaultMissing++;
                }
            Assert.True(bodies > 10_000, "sample of " + bodies + " solid bodies");
            Assert.InRange(held / (double)bodies, 0, eligible / (double)bodies);
            Assert.Equal(0, defaultMissing);
        }
    }
}
