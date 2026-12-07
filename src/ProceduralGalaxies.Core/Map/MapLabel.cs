// Map labels are display data, not seeded generation, and nothing here is golden.
using System;
using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.Core.Map
{
    /// <summary>What a <see cref="MapLabel"/> names, so the plugin can style and toggle each kind.</summary>
    public enum MapLabelKind
    {
        /// <summary>A constellation figure, at the mean position of its stars (<see cref="MapConstellationLines"/>).</summary>
        Constellation,
        /// <summary>A spiral arm, on its crest (<see cref="MapRegionLabels"/>).</summary>
        Arm,
        /// <summary>The galactic core, at the centre (<see cref="MapRegionLabels"/>).</summary>
        Core,
        /// <summary>Any other region (rifts, rim, halo); reserved.</summary>
        Region,
    }

    /// <summary>A text placed at a point of the galaxy on the map. Immutable.</summary>
    public readonly struct MapLabel
    {
        public MapLabel(string text, GalaxyPosition position, MapLabelKind kind)
        {
            Text = text ?? throw new ArgumentNullException(nameof(text));
            Position = position;
            Kind = kind;
        }

        public string Text { get; }

        /// <summary>Where the label is anchored: project it with the map camera each frame.</summary>
        public GalaxyPosition Position { get; }

        public MapLabelKind Kind { get; }

        public override string ToString() => Kind + " \"" + Text + "\" at " + Position;
    }
}
