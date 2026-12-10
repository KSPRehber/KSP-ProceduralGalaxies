using System;
using System.Globalization;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface.Features
{
    /// <summary>
    /// The body character (research 30 §8.2): a few dials drawn before any feature is chosen, on the body's own tagged
    /// stream (<see cref="FeatureStreams.Character"/>), skewed or bimodal so that extremes happen. Busyness sets the
    /// budgets, the dominant theme which family leads, contrast and relief character the recipes, the palette family the
    /// colour units, the mare fraction the maria of dead and stagnant lids. Stored in the <see cref="FeatureSet"/>.
    /// <para>Every value is a pure function of the planet state and the body's hash. Until surface version 5 ships, the
    /// draws may be tuned (W12, W13, W14 read them); after that they are frozen with version 5 (plan "Versioning").</para>
    /// </summary>
    public readonly struct BodyCharacter : IEquatable<BodyCharacter>
    {
        /// <summary>Busyness shares (research 30 §8.2): quiet about 45 %, moderate 40 %, busy 15 %.</summary>
        public const double QuietShare = 0.45, ModerateShare = 0.40;
        /// <summary>Contrast shares: low 25 %, normal 50 %, high 25 %.</summary>
        public const double LowContrastShare = 0.25, HighContrastShare = 0.25;
        /// <summary>The minority off-axis palette draw (research 30 §8.2): a family allowed by physics, not by composition.</summary>
        public const double OffAxisPaletteShare = 0.2;
        /// <summary>
        /// Mare classes (research 30 §8.2): none 40 %, 5-20 % 40 %, mare world 20 %, on every dead or stagnant lid where maria
        /// can form (SF-44: volcanism now or in the past, <see cref="Themes.MareCapable"/>); a dead lid that never had
        /// volcanism has none. Over all dead lids the share without maria is therefore higher (owner decision, census lines
        /// <c>mare.DL.*</c> and <c>mare.capable.*</c>).
        /// </summary>
        public const double NoMariaShare = 0.4, PartialMariaShare = 0.4;

        /// <summary>No character: a surface without a feature set (versions 1-4, bodies without a solid surface).</summary>
        public static readonly BodyCharacter None = default;

        public BodyCharacter(Busyness busyness, Theme theme, Contrast contrast, ReliefCharacter relief, PaletteFamily palette, MareClass mare,
            double mareFraction)
        {
            Busyness = busyness;
            Theme = theme;
            Contrast = contrast;
            Relief = relief;
            Palette = palette;
            Mare = mare;
            MareFraction = mareFraction;
        }

        public Busyness Busyness { get; }
        /// <summary>The dominant theme: one of the themes the body can lead with (<see cref="Themes.Of(PlanetState)"/>), one bit.</summary>
        public Theme Theme { get; }
        public Contrast Contrast { get; }
        public ReliefCharacter Relief { get; }
        public PaletteFamily Palette { get; }
        public MareClass Mare { get; }
        /// <summary>Share of the surface under maria, 0 to 1 (0 without the dial or in <see cref="MareClass.NoMaria"/>).</summary>
        public double MareFraction { get; }

        public bool IsSet => Busyness != Busyness.None;

        /// <summary>The optional-feature budget of <see cref="Busyness"/>.</summary>
        public int Budget => FeatureSelection.BudgetOf(Busyness);

        public BodyCharacter With(Busyness busyness, PaletteFamily palette) =>
            new BodyCharacter(busyness, Theme, Contrast, Relief, palette, Mare, MareFraction);

        /// <summary>Why the character is invalid, or null.</summary>
        public string? Problem()
        {
            if (!IsSet)
                return Theme == Theme.None && Contrast == Contrast.None && Relief == ReliefCharacter.None && Palette == PaletteFamily.None &&
                       Mare == MareClass.None && BitConverter.DoubleToInt64Bits(MareFraction) == 0
                    ? null
                    : "character without busyness";
            if (Busyness > Busyness.Busy) return "busyness";
            uint t = (uint)Theme;
            if (t == 0 || (t & (t - 1)) != 0 || t > (uint)Theme.Eroded) return "theme";
            if (Contrast == Contrast.None || Contrast > Contrast.High) return "contrast";
            if (Relief == ReliefCharacter.None || Relief > ReliefCharacter.Volcanic) return "relief";
            if (Palette == PaletteFamily.None || Palette > PaletteFamily.VolatileIce) return "palette";
            if (Mare > MareClass.MareWorld) return "mare class";
            if (double.IsNaN(MareFraction) || MareFraction < 0 || MareFraction > 1) return "mare fraction";
            if ((Mare == MareClass.None || Mare == MareClass.NoMaria) && MareFraction != 0) return "mare fraction without maria";
            return null;
        }

        public bool Equals(BodyCharacter o) =>
            Busyness == o.Busyness && Theme == o.Theme && Contrast == o.Contrast && Relief == o.Relief && Palette == o.Palette && Mare == o.Mare &&
            BitConverter.DoubleToInt64Bits(MareFraction) == BitConverter.DoubleToInt64Bits(o.MareFraction);

        public override bool Equals(object? obj) => obj is BodyCharacter c && Equals(c);

        public override int GetHashCode() => (int)Busyness | (int)Palette << 4 | (int)Relief << 8 | (int)Contrast << 12 | (int)Mare << 16;

        /// <summary>Folds the character into <paramref name="h"/>.</summary>
        public ulong Digest(ulong h)
        {
            h = AddressHash.Combine(h, (ulong)Busyness | (ulong)Contrast << 8 | (ulong)Relief << 16 | (ulong)Palette << 24 | (ulong)Mare << 32);
            h = AddressHash.Combine(h, (ulong)Theme);
            return AddressHash.Combine(h, (ulong)BitConverter.DoubleToInt64Bits(MareFraction));
        }

        public override string ToString() =>
            !IsSet
                ? "none"
                : Busyness + " " + Theme + ", " + Contrast + " contrast, " + Relief + ", " + Palette +
                  (Mare == MareClass.None ? "" : ", maria " + Mare + " " + MareFraction.ToString("0.00", CultureInfo.InvariantCulture));

        // ------------------------------------------------------------------ drawing

        /// <summary>
        /// The character of a body (attempt 0): eight draws in a fixed order on <see cref="FeatureStreams.Character"/>, all
        /// drawn whether used or not.
        /// </summary>
        public static BodyCharacter Draw(PlanetState s, ulong bodyBase)
        {
            if (s == null) throw new ArgumentNullException(nameof(s));
            var d = new Draw(FeatureStreams.Sub(bodyBase, FeatureStreams.Character));
            double busyRoll = d.Uniform();
            double themeRoll = d.Uniform();
            double contrastRoll = d.Uniform();
            double reliefRoll = d.Uniform();
            double axisRoll = d.Uniform();
            double paletteRoll = d.Uniform();
            double mareRoll = d.Uniform();
            double mareAmountRoll = d.Uniform();

            Busyness busy = BusynessOf(busyRoll);
            Theme theme = Themes.Pick(s, themeRoll);
            Contrast contrast = contrastRoll < LowContrastShare ? Contrast.Low : contrastRoll < 1 - HighContrastShare ? Contrast.Normal : Contrast.High;
            ReliefCharacter relief = ReliefOf(s, reliefRoll);
            PaletteFamily palette = axisRoll < OffAxisPaletteShare ? Palettes.OffAxis(s, paletteRoll) : Palettes.OnAxis(s);
            MareClass mare = MareOf(s, theme, mareRoll);
            double fraction = mare == MareClass.Partial ? 0.05 + 0.15 * mareAmountRoll : mare == MareClass.MareWorld ? 0.3 + 0.3 * mareAmountRoll : 0;
            return new BodyCharacter(busy, theme, contrast, relief, palette, mare, fraction);
        }

        /// <summary>
        /// Redraw <paramref name="attempt"/> (1, 2, ...) for within-system distinctness (research 30 §8.3): busyness and palette
        /// family only, on their own sub-stream; the palette is another family the body's physics allows.
        /// </summary>
        public static BodyCharacter Redraw(PlanetState s, BodyCharacter c, ulong bodyBase, int attempt)
        {
            var d = new Draw(FeatureStreams.RedrawOf(bodyBase, attempt));
            double busyRoll = d.Uniform();
            double paletteRoll = d.Uniform();
            return c.With(BusynessOf(busyRoll), Palettes.Other(s, c.Palette, paletteRoll));
        }

        internal static Busyness BusynessOf(double roll) =>
            roll < QuietShare ? Busyness.Quiet : roll < QuietShare + ModerateShare ? Busyness.Moderate : Busyness.Busy;

        /// <summary>
        /// The mare dial (DL and SL only; SF-44). A dead lid without volcanism now or in the past (<see cref="Themes.MareCapable"/>:
        /// it never left the dead lid, PS-10, and has impact units only, PS-11) has no maria. On the other dead lids the theme
        /// correlates with the dial (§6.2: strong maria with few scarps): a mare theme never has none, a scarp theme never a
        /// mare world, and the other themes take the rest, solved per body from its own theme shares
        /// (<see cref="Themes.Share"/>) so that every mare-capable dead lid has the 40/40/20 split whichever themes its state allows.
        /// Where the mare theme holds more than 0.4 of the body's theme weight (its state removes impact and most other themes),
        /// the mare theme's own split moves to keep the mare-world share at 0.2 and the other themes take no mare world; where
        /// it holds more than 0.6 (no other theme can give the 0.4 without maria) the split is the nearest the theme
        /// correlation allows: every other theme without maria (census line <c>mare.capable.*</c>).
        /// </summary>
        internal static MareClass MareOf(PlanetState s, Theme theme, double roll)
        {
            double none, partial;
            if (s.Regime == TectonicRegime.DeadLid)
            {
                if (!Themes.MareCapable(s)) return MareClass.NoMaria;
                double wm = Themes.Share(s, Theme.Mare), ws = Themes.Share(s, Theme.Scarp), wo = 1 - wm - ws;
                if (wm <= 0.4)
                {
                    if (theme == Theme.Mare) { none = 0; partial = 0.5; }
                    else if (theme == Theme.Scarp) { none = 0.6; partial = 0.4; }
                    else
                    {
                        // Solve the remaining themes' split so the body's class shares are 40/40/20.
                        none = DetMath.Clamp((NoMariaShare - ws * 0.6) / wo, 0, 1);
                        partial = DetMath.Clamp((PartialMariaShare - wm * 0.5 - ws * 0.4) / wo, 0, 1 - none);
                    }
                }
                else if (theme == Theme.Mare)
                {
                    none = 0;
                    partial = 1 - (1 - NoMariaShare - PartialMariaShare) / wm; // mare world 0.2 / wm: the body's whole 0.2
                }
                else
                {
                    none = DetMath.Clamp(NoMariaShare / (1 - wm), 0, 1); // the 0.4 without maria from every other theme alike
                    partial = 1 - none;
                }
            }
            else if (s.Regime == TectonicRegime.StagnantLid)
            {
                none = NoMariaShare;
                partial = PartialMariaShare;
            }
            else return MareClass.None;
            return roll < none ? MareClass.NoMaria : roll < none + partial ? MareClass.Partial : MareClass.MareWorld;
        }

        /// <summary>
        /// Relief character (SF-188): a base split per regime, then age and erosion: young surfaces (resurfacing under 1 Gyr)
        /// favour sharp relief, old ones (over 3 Gyr) and eroding air or liquids favour rounded relief. A magma surface is
        /// rounded (melt seas and crusts; SF-35 excludes shields on MO), dead bodies have no volcanic relief left.
        /// </summary>
        internal static ReliefCharacter ReliefOf(PlanetState s, double roll)
        {
            double sharp, rounded, blocky, volcanic;
            switch (s.Regime)
            {
                case TectonicRegime.MagmaSurface: sharp = 0; rounded = 1; blocky = 0; volcanic = 0; break; // melt seas and crusts: no shields (SF-35 excludes MO)
                case TectonicRegime.HeatPipe: sharp = 0; rounded = 0; blocky = 0.5; volcanic = 0.5; break;
                case TectonicRegime.MobileLid: sharp = 0.4; rounded = 0.4; blocky = 0.1; volcanic = 0.1; break;
                case TectonicRegime.Episodic:
                case TectonicRegime.Squishy:
                case TectonicRegime.Sluggish: sharp = 0.15; rounded = 0.2; blocky = 0.35; volcanic = 0.3; break;
                case TectonicRegime.StagnantLid: sharp = 0.2; rounded = 0.2; blocky = 0.15; volcanic = 0.45; break;
                case TectonicRegime.IceShellTidal:
                case TectonicRegime.IceShellConvective: sharp = 0.4; rounded = 0.25; blocky = 0.35; volcanic = 0; break;
                default: sharp = 0.2; rounded = 0.5; blocky = 0.3; volcanic = 0; break; // DL, ID: no volcanic relief left
            }
            double age = s.ResurfacingAgeGyr;
            if (age < 1)
            {
                sharp *= 2;
                rounded *= 0.5;
            }
            else if (age > 3)
            {
                sharp *= 0.6;
                rounded *= 1.5;
            }
            if (s.PressureKPa > 100 || s.HasCycle) rounded *= 1.5;
            double total = sharp + rounded + blocky + volcanic;
            double u = roll * total;
            if (u < sharp) return ReliefCharacter.Sharp;
            u -= sharp;
            if (u < rounded) return ReliefCharacter.Rounded;
            u -= rounded;
            if (u < blocky || volcanic <= 0) return ReliefCharacter.Blocky;
            return ReliefCharacter.Volcanic;
        }

        /// <summary>True for the body kinds whose crust is water ice.</summary>
        internal static bool IcyKind(BodyKind k) => k == BodyKind.Ice || k == BodyKind.IcyMoon;
    }
}
