using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface.Features
{
    /// <summary>
    /// The feature registry's random numbers (plan SFD4, research 30 §3.1 rule 3 and §8.4 "Streams"). Nothing is drawn in
    /// <see cref="SystemGenerator"/> or on the surface's stream 5: every body has a tagged base "FEATSEL" on
    /// <see cref="SystemGenerator.BodyHash"/>, and under it
    /// <list type="bullet">
    /// <item>the body character on <see cref="Character"/>, its redraws on the nested stream
    /// <c>Combine(Combine(base, Redraw), attempt)</c>;</item>
    /// <item>each feature's roll on <c>Combine(Combine(base, "SF"), number)</c>, its signature key on
    /// <c>Combine(Combine(base, "SFSIG"), number)</c> and its parameters on <c>Combine(Combine(base, "SFP"), number)</c>,</item>
    /// </list>
    /// so a feature's draws depend only on the body and its own SF number: adding a feature never reshuffles another's.
    /// Tags and sub-stream numbers are append-only, and a draw is only ever appended at the end of its stream.
    /// </summary>
    public static class FeatureStreams
    {
        /// <summary>"FEATSEL" in ASCII: the body-level base.</summary>
        public const ulong BodyTag = 0x4645_4154_5345_4C00UL;
        /// <summary>"SF": a feature's roll (presence, score jitter).</summary>
        public const ulong RollTag = 0x5346UL;
        /// <summary>"SFSIG": a feature's signature ordering key.</summary>
        public const ulong SignatureTag = 0x5346_5349_47UL;
        /// <summary>"SFP": a feature's parameters (<see cref="FeatureStream"/>).</summary>
        public const ulong ParamTag = 0x5346_50UL;
        /// <summary>"SEED": seeds handed out by <see cref="FeatureStream.NextSeed"/>.</summary>
        public const ulong SeedTag = 0x5345_4544UL;

        // Body sub-streams under the base (append only).
        /// <summary>The body character dials (attempt 0).</summary>
        public const ulong Character = 1;
        /// <summary>Character redraws for within-system distinctness: <c>Combine(Combine(base, Redraw), attempt)</c>.</summary>
        public const ulong Redraw = 2;
        /// <summary>The signature count roll.</summary>
        public const ulong SignatureCount = 3;

        /// <summary>The body-level base of the body with id <paramref name="id"/>.</summary>
        public static ulong BodyBase(Vbid id) => BodyBase(SystemGenerator.BodyHash(id));

        /// <summary>The body-level base of <paramref name="bodyHash"/> (<see cref="SystemGenerator.BodyHash"/>).</summary>
        public static ulong BodyBase(ulong bodyHash) => AddressHash.Combine(bodyHash, BodyTag);

        /// <summary>The hash of feature <paramref name="number"/>'s roll on a body.</summary>
        public static ulong Roll(ulong bodyBase, int number) => AddressHash.Combine(AddressHash.Combine(bodyBase, RollTag), (ulong)number);

        /// <summary>The hash of feature <paramref name="number"/>'s signature ordering key on a body.</summary>
        public static ulong SignatureKey(ulong bodyBase, int number) =>
            AddressHash.Combine(AddressHash.Combine(bodyBase, SignatureTag), (ulong)number);

        /// <summary>The hash of feature <paramref name="number"/>'s parameter stream on a body.</summary>
        public static ulong Params(ulong bodyBase, int number) => AddressHash.Combine(AddressHash.Combine(bodyBase, ParamTag), (ulong)number);

        /// <summary>The hash of a body sub-stream.</summary>
        public static ulong Sub(ulong bodyBase, ulong sub) => AddressHash.Combine(bodyBase, sub);

        /// <summary>The hash of character redraw <paramref name="attempt"/> (1, 2, ...).</summary>
        public static ulong RedrawOf(ulong bodyBase, int attempt) => AddressHash.Combine(AddressHash.Combine(bodyBase, Redraw), (ulong)attempt);
    }
}
