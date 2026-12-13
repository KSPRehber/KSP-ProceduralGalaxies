using System;

namespace ProceduralGalaxies.Core.Surface.State
{
    /// <summary>
    /// The tectonic regime of a solid body (PS-09, research 30 §3.3). Appended only: the census, the feature registry and
    /// stored specs refer to these values.
    /// </summary>
    public enum TectonicRegime : byte
    {
        /// <summary>No solid surface (giants).</summary>
        None = 0,
        /// <summary>MO: molten or crusted lava over most of the day side.</summary>
        MagmaSurface = 1,
        /// <summary>HP: heat leaves through volcanic conduits (Io).</summary>
        HeatPipe = 2,
        /// <summary>ML: plates sink at trenches (Earth).</summary>
        MobileLid = 3,
        /// <summary>EP: the lid founders globally from time to time (Venus, one reading).</summary>
        Episodic = 4,
        /// <summary>SQ: plutonic-squishy lid, intrusions keep it warm and weak.</summary>
        Squishy = 5,
        /// <summary>SG: sluggish, transitional.</summary>
        Sluggish = 6,
        /// <summary>SL: one rigid shell with volcanism through it (Mars).</summary>
        StagnantLid = 7,
        /// <summary>DL: volcanism has ended (Moon, Mercury).</summary>
        DeadLid = 8,
        /// <summary>IA-tidal: a tidally flexed ice shell over an ocean (Europa, Enceladus).</summary>
        IceShellTidal = 9,
        /// <summary>IA-convective: a warm convecting ice shell without daily flexing.</summary>
        IceShellConvective = 10,
        /// <summary>ID: a cold, thick, dead ice shell (Callisto).</summary>
        DeadIce = 11,
    }

    /// <summary>
    /// The rows of research 30 §5.1 Table A (clouds, hazes and sky follow the air), in their own numbering. Rows are
    /// evaluated in <see cref="AirTable.Order"/> and the first match wins.
    /// </summary>
    public enum AirRow : byte
    {
        /// <summary>No row matched (a coverage failure; giants also get it, they use Table B).</summary>
        None = 0,
        A1 = 1, A2 = 2, A3 = 3, A4 = 4, A5 = 5, A6 = 6, A7 = 7, A8 = 8, A9 = 9, A10 = 10, A11 = 11, A12 = 12,
        A13 = 13, A14 = 14, A15 = 15, A16 = 16, A17 = 17,
    }

    /// <summary>Volatiles whose phase the state tracks (PS-14).</summary>
    public enum Volatile : byte
    {
        H2O = 0,
        CO2 = 1,
        CH4 = 2,
        C2H6 = 3,
        NH3 = 4,
        N2 = 5,
        SO2 = 6,
        S = 7,
    }

    /// <summary>The phase of one volatile at the surface (PS-14).</summary>
    public enum Phase : byte
    {
        /// <summary>Not present at the surface.</summary>
        Absent = 0,
        Gas = 1,
        Liquid = 2,
        /// <summary>Solid: ice, frost or (sulfur) solid deposits.</summary>
        Ice = 3,
        /// <summary>Above the critical point: no sea surface, only denser murk.</summary>
        Supercritical = 4,
        /// <summary>Airless only: sublimating to a lag deposit (H2O at about 110-160 K).</summary>
        Lag = 5,
    }

    /// <summary>The one dominant surface liquid (§5.2 rule 2). Brines and ammonia-water count as water.</summary>
    public enum LiquidKind : byte
    {
        None = 0,
        Water = 1,
        /// <summary>Methane-ethane-nitrogen mixtures.</summary>
        Hydrocarbon = 2,
        CO2 = 3,
        N2 = 4,
        Sulfur = 5,
        Magma = 6,
    }

    /// <summary>Gases of the species mix (PS-13), as mixing ratios.</summary>
    public enum Gas : byte
    {
        N2 = 0,
        O2 = 1,
        CO2 = 2,
        CH4 = 3,
        Ar = 4,
        SO2 = 5,
    }

    /// <summary>Water inventory (PS-12).</summary>
    public enum WaterInventory : byte
    {
        /// <summary>No water at all (lava worlds, hot bodies).</summary>
        Dry = 0,
        /// <summary>Bound water and cold-trap ice only.</summary>
        Trace = 1,
        /// <summary>A surface inventory: oceans, lakes, ice caps, ground ice.</summary>
        Wet = 2,
        /// <summary>An ice-rich body (beyond the frost line): water is the crust.</summary>
        IceRich = 3,
    }

    /// <summary>Formation zone from the frost-line ratio (PS-03).</summary>
    public enum FormationZone : byte
    {
        /// <summary>Inside half the zero-age frost line.</summary>
        Inner = 0,
        /// <summary>Half the frost line to the frost line.</summary>
        Wet = 1,
        /// <summary>Beyond the frost line.</summary>
        IceRich = 2,
    }

    /// <summary>What a body's spin is locked to (PS-18).</summary>
    public enum LockKind : byte
    {
        None = 0,
        /// <summary>A planet locked to its star: obliquity ≈ 0 relative to the star (Cassini state 1).</summary>
        Star = 1,
        /// <summary>A moon locked to its planet: seasons from the parent's tilt plus the moon's inclination.</summary>
        Parent = 2,
    }

    /// <summary>How a unit was last resurfaced (PS-11).</summary>
    public enum ResurfacingType : byte
    {
        /// <summary>Old crust shaped by impacts only (highlands).</summary>
        Impact = 0,
        /// <summary>Lava plains (maria, flood basalts).</summary>
        Volcanic = 1,
        /// <summary>Tectonic renewal (plate sea floor, grooves, belts).</summary>
        Tectonic = 2,
        /// <summary>Cryolava and water-ice resurfacing.</summary>
        Cryovolcanic = 3,
        /// <summary>Sediments and mantles from air or liquids.</summary>
        Sedimentary = 4,
        /// <summary>Molten now (magma surfaces, heat-pipe lavas).</summary>
        Molten = 5,
    }

    /// <summary>Aerosol families present in the air (PS-17).</summary>
    [Flags]
    public enum Aerosols : byte
    {
        None = 0,
        /// <summary>Organic haze from CH4 and UV, without O2.</summary>
        Tholin = 1,
        /// <summary>Sulfuric acid from SO2 and water.</summary>
        Sulfate = 2,
        /// <summary>Elemental sulfur in reducing air or under strong volcanism.</summary>
        S8 = 4,
        /// <summary>Lifted dust on dry ground under thin to moderate air.</summary>
        Dust = 8,
    }

    /// <summary>Whether a condensable cycle rains or snows (PS-16).</summary>
    public enum Precipitation : byte
    {
        None = 0,
        Rain = 1,
        Snow = 2,
    }

    /// <summary>Wind directionality (PS-21).</summary>
    public enum WindPattern : byte
    {
        /// <summary>No air.</summary>
        None = 0,
        /// <summary>One prevailing flow: a single overturning cell or day-to-night flow on a star-locked body.</summary>
        One = 1,
        /// <summary>Trades and westerlies (Earth-like, one or two jets per hemisphere).</summary>
        Two = 2,
        /// <summary>Many alternating bands (fast rotators).</summary>
        Many = 3,
    }

    /// <summary>Biosphere tier (PS-26, research 30 §4.14). Tiers are not nested: L2 is anoxic surface life, L3 the oxygen biosphere.</summary>
    public enum LifeTier : byte
    {
        L0 = 0,
        /// <summary>Microbes, possibly only below the surface; nothing visible.</summary>
        L1 = 1,
        /// <summary>Anoxic surface life: mats and coloured ponds.</summary>
        L2 = 2,
        /// <summary>The oxygen biosphere: ocean blooms.</summary>
        L3 = 3,
        /// <summary>Complex marine life and low ground cover.</summary>
        L4 = 4,
        /// <summary>Forests and reefs.</summary>
        L5 = 5,
    }

    /// <summary>Photosynthetic pigment class of a living world (SF-170).</summary>
    public enum Pigment : byte
    {
        None = 0,
        TealGreen = 1,
        OrangeOchre = 2,
        Green = 3,
        Olive = 4,
        RustRed = 5,
        NearBlack = 6,
        Maroon = 7,
        /// <summary>Retinal pigments.</summary>
        Purple = 8,
        /// <summary>Halophile pink-red.</summary>
        PinkRed = 9,
    }

    /// <summary>
    /// Named archetypes (SF-143 to SF-168) as soft priors (PS-27). The number is the SF entry; the dead-lid and dead-ice
    /// recipes are regime defaults, not capped archetypes.
    /// </summary>
    public enum Archetype : byte
    {
        None = 0,
        Eyeball = 143,
        Terminator = 144,
        GlobalOcean = 145,
        Desert = 147,
        HotBareRock = 148,
        LavaWorld = 149,
        MagmaOcean = 150,
        IronWorld = 151,
        CarbonWorld = 152,
        VenusLike = 153,
        MarsLike = 154,
        TitanLike = 155,
        NitrogenCollapse = 156,
        CO2Collapse = 157,
        IoLike = 158,
        ActiveShell = 159,
        CallistoLike = 160,
        TritonLike = 161,
        PlutoLike = 162,
        DeadLidRock = 163,
        AbioticOxygen = 164,
        BinaryPartner = 168,
    }

    /// <summary>System themes (PS-28): correlate every body of one system.</summary>
    [Flags]
    public enum SystemTheme : byte
    {
        None = 0,
        /// <summary>C/O above 0.8: carbon worlds (at most about 1 in 1,000 systems by design).</summary>
        CarbonRich = 1,
        /// <summary>High [Fe/H].</summary>
        IronRich = 2,
        /// <summary>Under 1 Gyr: hot, active, few craters.</summary>
        Young = 4,
        /// <summary>8-12 Gyr: dead, saturated, weathered.</summary>
        OldHalo = 8,
    }
}
