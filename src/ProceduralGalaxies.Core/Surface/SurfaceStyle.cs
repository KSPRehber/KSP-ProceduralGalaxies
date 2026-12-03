namespace ProceduralGalaxies.Core.Surface
{
    /// <summary>
    /// The look of a solid surface within its kind (looks phase B2, <c>docs/looks-plan.md</c>). Picked by
    /// <see cref="SurfaceGenerator"/> from the kind, temperature, air and a draw, and stored with the surface.
    /// <see cref="Classic"/> is the look every version 1 surface has, evaluated exactly as before.
    /// </summary>
    public enum SurfaceStyle
    {
        /// <summary>The kind's original look (P3).</summary>
        Classic = 0,
        /// <summary>Rocky: rust-red plains with darker maria (Mars-like).</summary>
        IronRed = 1,
        /// <summary>Rocky: pale sand, low relief, dark rocky uplands.</summary>
        Desert = 2,
        /// <summary>Rocky or moon: very dark carbon-rich ground with paler dust in the lowlands.</summary>
        Carbon = 3,
        /// <summary>Rocky or moon: sulfur-yellow plains with dark, faintly glowing volcanic calderas (Io-like).</summary>
        Sulfur = 4,
        /// <summary>Icy: bright nitrogen plains in the lowlands, tholin-red uplands (Pluto-like).</summary>
        Nitrogen = 5,
        /// <summary>Icy: clean white ice with long blue fractures near the south pole (Enceladus-like).</summary>
        TigerStripes = 6,
        /// <summary>Ocean: a high sea over most of the world, land in scattered islands.</summary>
        Archipelago = 7,
        /// <summary>Moon: dark, rough, heavily cratered captured rock.</summary>
        DarkRubble = 8,
    }
}
