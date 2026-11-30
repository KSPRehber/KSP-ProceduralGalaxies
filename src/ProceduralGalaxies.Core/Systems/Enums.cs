namespace ProceduralGalaxies.Core.Systems
{
    public enum StarKind
    {
        MainSequence,
        Giant,
        WhiteDwarf,
        NeutronStar,
        BlackHole,
        BrownDwarf,
    }

    public enum BodyKind
    {
        Lava,
        Rocky,
        Ocean,
        Ice,
        MiniNeptune,
        IceGiant,
        GasGiant,
        HotJupiter,
        Moon,
        IcyMoon,
    }

    /// <summary>How a companion star is represented (docs/research/10-astro-generation.md §3.5).</summary>
    public enum CompanionLayout
    {
        /// <summary>Period of days: physics treats the pair as one mass; the second star is visual only.</summary>
        Contact,
        /// <summary>The companion is a star body orbiting the primary; planets stay well inside its periastron.</summary>
        Orbiting,
        /// <summary>Over ~1000 AU: effectively its own system, not materialized with this one.</summary>
        Wide,
    }
}
