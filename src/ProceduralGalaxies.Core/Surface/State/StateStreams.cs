using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface.State
{
    /// <summary>
    /// The planet state's random numbers (research 30 §3.1 rule 3). Nothing is drawn in <see cref="SystemGenerator"/>: a body's
    /// rolls come from the tagged base "PLANST" on <see cref="SystemGenerator.BodyHash"/>, a system's from the tagged base
    /// "SYSST" on <see cref="Model.StarRecord.SystemSeed"/>, in the house style of the small bodies' "SMALL" base. Each group
    /// of state variables draws on its own sub-stream, all of its rolls in a fixed order whether used or not, so adding a
    /// roll to one group never shifts another group's draws. Sub-stream numbers are append-only, and a roll is only ever
    /// appended at the end of its group.
    /// </summary>
    public static class StateStreams
    {
        /// <summary>"PLANST" in ASCII: the body-level base.</summary>
        public const ulong BodyTag = 0x504C_414E_5354_0000UL;
        /// <summary>"SYSST" in ASCII: the system-level base.</summary>
        public const ulong SystemTag = 0x5359_5353_5400_0000UL;

        // Body sub-streams (append only).
        internal const ulong Composition = 1;
        internal const ulong Tides = 2;
        internal const ulong RegimeStream = 3;
        internal const ulong Volatiles = 4;
        internal const ulong Fields = 5;
        internal const ulong Life = 6;

        // System sub-streams (append only).
        internal const ulong SystemTheme = 1;

        /// <summary>The body-level base hash of <paramref name="bodyHash"/> (<see cref="SystemGenerator.BodyHash"/>).</summary>
        public static ulong BodyBase(ulong bodyHash) => AddressHash.Combine(bodyHash, BodyTag);

        /// <summary>The system-level base hash of a system seed.</summary>
        public static ulong SystemBase(ulong systemSeed) => AddressHash.Combine(systemSeed, SystemTag);

        internal static Draw BodyDraw(ulong bodyHash, ulong sub) => new Draw(AddressHash.Combine(BodyBase(bodyHash), sub));

        internal static Draw SystemDraw(ulong systemSeed, ulong sub) => new Draw(AddressHash.Combine(SystemBase(systemSeed), sub));
    }

    /// <summary>
    /// Every roll one body's state uses, drawn in a fixed order per group (<see cref="StateStreams"/>). Uniform rolls lie in
    /// [0, 1). Tests build their own (<see cref="Median"/>) so probe bodies are judged on physics, not on their hash.
    /// </summary>
    internal sealed class StateRolls
    {
        public const int MaxUnits = 5;

        // Composition (PS-04).
        public double CoreFraction;
        public double Water;
        public double Carbon;
        // Tides (PS-06, PS-07, PS-18).
        public double ForcedEccentricity;
        public double OceanBranch;
        public double CassiniState;
        // Regime (PS-09 to PS-11).
        public double Regime;
        public double PastRegime;
        public double PastKind;
        public double UnitCount;
        public double GlobalAge;
        public double[] UnitAge = new double[MaxUnits];
        public double[] UnitShare = new double[MaxUnits];
        // Volatiles (PS-12 to PS-15).
        public double Wet;
        public double WaterVolume;
        public double PastWet;
        public double MethanePresent;
        public double MethaneAmount;
        public double CarbonDioxideTrace;
        public double Coverage;
        // Fields (PS-22, PS-25).
        public double Dynamo;
        public double Dust;
        // Life (PS-26, SF-164, SF-170).
        public double Life;
        public double LifeAgeFactor;
        public double Abiotic;
        public double PigmentClass;
        public double PigmentVariant;

        /// <summary>The rolls of the body with hash <paramref name="bodyHash"/>.</summary>
        public static StateRolls Draw(ulong bodyHash)
        {
            var r = new StateRolls();
            Determinism.Draw d = StateStreams.BodyDraw(bodyHash, StateStreams.Composition);
            r.CoreFraction = d.Uniform();
            r.Water = d.Uniform();
            r.Carbon = d.Uniform();

            d = StateStreams.BodyDraw(bodyHash, StateStreams.Tides);
            r.ForcedEccentricity = d.Uniform();
            r.OceanBranch = d.Uniform();
            r.CassiniState = d.Uniform();

            d = StateStreams.BodyDraw(bodyHash, StateStreams.RegimeStream);
            r.Regime = d.Uniform();
            r.PastRegime = d.Uniform();
            r.PastKind = d.Uniform();
            r.UnitCount = d.Uniform();
            r.GlobalAge = d.Uniform();
            for (int i = 0; i < MaxUnits; i++) r.UnitAge[i] = d.Uniform();
            for (int i = 0; i < MaxUnits; i++) r.UnitShare[i] = d.Uniform();

            d = StateStreams.BodyDraw(bodyHash, StateStreams.Volatiles);
            r.Wet = d.Uniform();
            r.WaterVolume = d.Uniform();
            r.PastWet = d.Uniform();
            r.MethanePresent = d.Uniform();
            r.MethaneAmount = d.Uniform();
            r.CarbonDioxideTrace = d.Uniform();
            r.Coverage = d.Uniform();

            d = StateStreams.BodyDraw(bodyHash, StateStreams.Fields);
            r.Dynamo = d.Uniform();
            r.Dust = d.Uniform();

            d = StateStreams.BodyDraw(bodyHash, StateStreams.Life);
            r.Life = d.Uniform();
            r.LifeAgeFactor = d.Uniform();
            r.Abiotic = d.Uniform();
            r.PigmentClass = d.Uniform();
            r.PigmentVariant = d.Uniform();
            return r;
        }

        /// <summary>
        /// Every roll at 0.5, except life (never), the abiotic-oxygen roll (biotic) and the methane presence roll (present):
        /// probe bodies show the median case. Tests set single rolls where a probe's observed value is an input (Titan's
        /// methane, Io's forced eccentricity).
        /// </summary>
        public static StateRolls Median()
        {
            var r = new StateRolls
            {
                CoreFraction = 0.5, Water = 0.5, Carbon = 0.5, ForcedEccentricity = 0.5, OceanBranch = 0.5, CassiniState = 0.5,
                Regime = 0.5, PastRegime = 0.5, PastKind = 0.5, UnitCount = 0.5, GlobalAge = 0.5, Wet = 0.5, WaterVolume = 0.5,
                PastWet = 0.5, MethanePresent = 0, MethaneAmount = 0.5, CarbonDioxideTrace = 0.5, Coverage = 0.5, Dynamo = 0.5,
                Dust = 0.5, Life = 0.999, LifeAgeFactor = 0.5, Abiotic = 0.999, PigmentClass = 0.5, PigmentVariant = 0.5,
            };
            for (int i = 0; i < MaxUnits; i++)
            {
                r.UnitAge[i] = 0.5;
                r.UnitShare[i] = 0.5;
            }
            return r;
        }
    }

    /// <summary>The rolls of one system (PS-28), on the "SYSST" base, in a fixed order.</summary>
    internal sealed class SystemRolls
    {
        public double CarbonTheme;
        public double CarbonToOxygen;
        public double CarbonRichRatio;

        public static SystemRolls Draw(ulong systemSeed)
        {
            Determinism.Draw d = StateStreams.SystemDraw(systemSeed, StateStreams.SystemTheme);
            return new SystemRolls { CarbonTheme = d.Uniform(), CarbonToOxygen = d.Normal(), CarbonRichRatio = d.Uniform() };
        }

        /// <summary>A solar system: no carbon theme, solar C/O.</summary>
        public static SystemRolls Median() => new SystemRolls { CarbonTheme = 0.999, CarbonToOxygen = 0, CarbonRichRatio = 0.5 };
    }
}
