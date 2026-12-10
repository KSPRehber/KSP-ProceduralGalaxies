using System;

namespace ProceduralGalaxies.Core.Surface.Features
{
    /// <summary>
    /// Declares one feature generator (plan SFD3): the research 30 SF number, its name and what the registry and the
    /// pipeline need to know without running it. One class per SF entry, in its own file under
    /// <c>Surface/Features/&lt;Group&gt;/SFnnn&lt;Name&gt;.cs</c>, deriving from <see cref="FeatureDef"/>:
    /// <code>
    /// [Feature(189, "Bright ejecta blankets and ray-centred albedo units", Since = 5, Stage = Stage.Constructs,
    ///          Band = Band.Landform, Signature = true, Cost = CostClass.Cap, Channels = Channels.Colour, Themes = Theme.Ray)]
    /// internal sealed class SF189BrightEjecta : FeatureDef { ... }
    /// </code>
    /// Everything here is written to <c>tests/golden/features.txt</c>; once the feature's wave merges to <c>main</c> the
    /// declaration is frozen (a later change is gated inside the feature's own file).
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class FeatureAttribute : Attribute
    {
        /// <summary>Lowest SF number.</summary>
        public const int MinNumber = 1;
        /// <summary>Highest SF number of a real feature (research 30 numbers SF-01 to SF-202; room to grow).</summary>
        public const int MaxNumber = 899;
        /// <summary>SF numbers 900-999 are test stubs: never registered from the Core assembly.</summary>
        public const int FirstStubNumber = 900, MaxStubNumber = 999;

        public FeatureAttribute(int number, string name)
        {
            Number = number;
            Name = name ?? "";
        }

        /// <summary>The research 30 SF number: the feature's identity in saves, streams and the manifest. Never reused.</summary>
        public int Number { get; }

        /// <summary>The research 30 entry name.</summary>
        public string Name { get; }

        /// <summary>The first surface version that may select the feature (the wave's <c>SurfaceGenerator.Version</c>).</summary>
        public int Since { get; set; } = FeatureSet.FirstVersion;

        /// <summary>Where the feature's terms sit in the composition order; the registry sorts by stage, then number.</summary>
        public Stage Stage { get; set; } = Stage.Constructs;

        public Band Band { get; set; } = Band.Landform;

        /// <summary>How it is chosen: rolled and budgeted, or a regime default.</summary>
        public Role Role { get; set; } = Role.Optional;

        /// <summary>The default rarity tier among eligible bodies (<see cref="FeatureDef.Rarity"/> may refine it per body).</summary>
        public Tier Tier { get; set; } = Tier.Common;

        /// <summary>A signature (hero) candidate for the system pass (research 30 §8.3).</summary>
        public bool Signature { get; set; }

        public CostClass Cost { get; set; } = CostClass.Spec;

        public Channels Channels { get; set; } = Channels.None;

        /// <summary>The dominant themes that favour this feature (any of them).</summary>
        public Theme Themes { get; set; } = Theme.None;

        /// <summary>Legacy terrain terms the pipeline skips when the feature is selected (W6).</summary>
        public Legacy Replaces { get; set; } = Legacy.None;
    }
}
