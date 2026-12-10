using System;

namespace ProceduralGalaxies.Core.Surface.Features
{
    // The vocabulary of the feature registry (surface features plan SFD3-SFD6, research 30 §4.0 and §8). Every enum here is
    // stored (FEATURESET codec, golden manifest) or sorts the registry, so values are append-only: never renumber, never
    // reuse a value, add new members at the end.

    /// <summary>
    /// The fixed composition order (plan SFD5, "Composition order and masks"). The registry is sorted by stage, then by SF
    /// number, never by discovery order; features declare their stage and never decide order among themselves.
    /// </summary>
    public enum Stage : byte
    {
        /// <summary>0: the shared fields other terms read (continent value, provinces, unit ages, climate, plates).</summary>
        Substrate = 0,
        /// <summary>1: base relief recipes per province and the base palette.</summary>
        Base = 1,
        /// <summary>2: belts, rises, shields, chasmata, coronae, basins; feature colour units (maria, deposits, rays).</summary>
        Constructs = 2,
        /// <summary>3: crater populations, crater colour and ejecta.</summary>
        Craters = 3,
        /// <summary>4: maria and lava plains, cryolava, lakes, dune seas, ice sheets; weathering, slope and aspect.</summary>
        Fills = 4,
        /// <summary>5: scarps, wrinkle ridges, lineae, ridges; frost and caps.</summary>
        Overprints = 5,
        /// <summary>6: painted liquids, then life tints (colour only).</summary>
        LiquidsLife = 6,
        /// <summary>7: glow by temperature (colour only).</summary>
        Glow = 7,
        /// <summary>No per-vertex term: clouds, sky, scatter, ground map only, timed activity.</summary>
        Cosmetic = 8,
    }

    /// <summary>The scale band a feature owns (research 30 §8.1): at most one or two generators lead per band at any point.</summary>
    public enum Band : byte
    {
        /// <summary>Over about 3,000 km (real).</summary>
        Planet = 0,
        /// <summary>300-3,000 km.</summary>
        Province = 1,
        /// <summary>10-300 km: discrete features and signatures.</summary>
        Landform = 2,
        /// <summary>0.4-10 km.</summary>
        Local = 3,
        /// <summary>Under 400 m: ground map, shader, scatter.</summary>
        Micro = 4,
    }

    /// <summary>
    /// Rarity tier among the bodies that meet a feature's needs (research 30 §4.0): common ≥ 20 %, uncommon 5-20 %, rare
    /// 0.5-5 %, very rare 0.01-0.5 %, anomaly under 0.01 %. What a player meets is the absolute share, kept by the rarity
    /// ledger (§8.4).
    /// </summary>
    public enum Tier : byte
    {
        Common = 0,
        Uncommon = 1,
        Rare = 2,
        VeryRare = 3,
        Anomaly = 4,
    }

    /// <summary>A feature's verdict on a body (its "Needs" line and the R/X cells of research 30 §6.1).</summary>
    public enum Eligibility : byte
    {
        /// <summary>The body does not meet the needs (or an excluded condition holds).</summary>
        No = 0,
        Eligible = 1,
        /// <summary>Eligible, and a favoured condition (an F cell) holds: the weight doubles.</summary>
        Favoured = 2,
    }

    /// <summary>How a feature is chosen.</summary>
    public enum Role : byte
    {
        /// <summary>Rolled, scored and trimmed to the body's busyness budget.</summary>
        Optional = 0,
        /// <summary>
        /// A regime default (the crater population, a base recipe): taken whenever eligible and not excluded, outside the
        /// busyness budget (plan "Selection" step 5).
        /// </summary>
        Default = 1,
    }

    /// <summary>The generation technique (research 30 §4.0 "Gen"); the cost ledger lists FIELD and CAP items.</summary>
    public enum CostClass : byte
    {
        /// <summary>SPEC: a spec-level choice, no per-vertex work.</summary>
        Spec = 0,
        /// <summary>FIELD: a global per-vertex term.</summary>
        Field = 1,
        /// <summary>CAP: placed instances culled by a bounding cap (the landform pattern).</summary>
        Cap = 2,
        /// <summary>PTS: a cell-hashed point field (the CraterField pattern).</summary>
        Points = 3,
        /// <summary>CURVE: circles, cycloids, spirals, polylines on the sphere.</summary>
        Curve = 4,
        /// <summary>ORIENT: an oriented periodic pattern along a direction field.</summary>
        Orient = 5,
        /// <summary>MAP: a per-body map built on a worker thread.</summary>
        Map = 6,
        /// <summary>GMAP: ground map or shader only.</summary>
        GroundMap = 7,
        /// <summary>COS: a cosmetic layer (clouds, sky, particles, props).</summary>
        Cosmetic = 8,
    }

    /// <summary>The KSP channels a feature shows in (research 30 §4.0 "Ch").</summary>
    [Flags]
    public enum Channels : ushort
    {
        None = 0,
        /// <summary>H: height.</summary>
        Height = 1 << 0,
        /// <summary>C: vertex colour and the scaled map.</summary>
        Colour = 1 << 1,
        /// <summary>B: biome.</summary>
        Biome = 1 << 2,
        /// <summary>G: ground material, ground map or shader.</summary>
        Ground = 1 << 3,
        /// <summary>S: scatter props.</summary>
        Scatter = 1 << 4,
        /// <summary>L: liquid surface (the KSP ocean or painted).</summary>
        Liquid = 1 << 5,
        /// <summary>A: air (clouds, haze, sky).</summary>
        Air = 1 << 6,
        /// <summary>E: emissive glow.</summary>
        Glow = 1 << 7,
        /// <summary>T: timed activity.</summary>
        Timed = 1 << 8,
    }

    /// <summary>
    /// Today's terrain terms that a feature can replace (plan "Composition order and masks", legacy paths): when a feature
    /// that declares one is selected, the version-gated pipeline (W6) skips that legacy term. Versions 1-4 never see it.
    /// </summary>
    [Flags]
    public enum Legacy : uint
    {
        None = 0,
        /// <summary>The fBm continents.</summary>
        Continents = 1 << 0,
        /// <summary>The ridged ranges on high ground.</summary>
        RidgedRanges = 1 << 1,
        /// <summary>The CraterField scales.</summary>
        Craters = 1 << 2,
        /// <summary>B3 volcanoes.</summary>
        Volcanoes = 1 << 3,
        /// <summary>B3 basins.</summary>
        Basins = 1 << 4,
        /// <summary>B3 canyons.</summary>
        Canyons = 1 << 5,
        /// <summary>B6 dune seas.</summary>
        DuneSeas = 1 << 6,
        /// <summary>B6 mesas.</summary>
        Mesas = 1 << 7,
        /// <summary>B6 rift valleys.</summary>
        RiftValleys = 1 << 8,
        /// <summary>B6 rayed craters.</summary>
        RayedCraters = 1 << 9,
        /// <summary>B6 vent fields.</summary>
        FrostVents = 1 << 10,
        /// <summary>B6 lava lakes.</summary>
        LavaLakes = 1 << 11,
        /// <summary>The fixed per-style palette.</summary>
        StylePalette = 1 << 12,
        /// <summary>The polar caps from the equilibrium temperature.</summary>
        PolarCaps = 1 << 13,
    }

    /// <summary>
    /// The dominant theme of a body (research 30 §8.2): one of its regime's themes, drawn with the body character. It
    /// decides which feature family leads; a feature whose <see cref="FeatureAttribute.Themes"/> holds the body's theme gets
    /// its weight multiplied by <see cref="FeatureSelection.ThemeBoost"/>. Exactly one bit is set on a body.
    /// </summary>
    [Flags]
    public enum Theme : uint
    {
        None = 0,
        /// <summary>Impact-dominated: basins, giant craters, crater populations.</summary>
        Impact = 1u << 0,
        /// <summary>Maria and their colour units.</summary>
        Mare = 1u << 1,
        /// <summary>Lobate scarps and contraction.</summary>
        Scarp = 1u << 2,
        /// <summary>Ray systems and fresh ejecta.</summary>
        Ray = 1u << 3,
        /// <summary>Old relic terrain from a past regime.</summary>
        OldRelic = 1u << 4,
        /// <summary>Shields, rises, calderas.</summary>
        Volcanic = 1u << 5,
        /// <summary>Rifts, chasmata, graben.</summary>
        Rift = 1u << 6,
        /// <summary>A hemispheric dichotomy.</summary>
        Dichotomy = 1u << 7,
        /// <summary>Fold belts and plateaus.</summary>
        Belts = 1u << 8,
        /// <summary>Continents and shelves.</summary>
        Continents = 1u << 9,
        /// <summary>Island arcs.</summary>
        Arcs = 1u << 10,
        /// <summary>Hotspot chains.</summary>
        Hotspots = 1u << 11,
        /// <summary>Tesserae.</summary>
        Tessera = 1u << 12,
        /// <summary>Coronae.</summary>
        Corona = 1u << 13,
        /// <summary>Volcanic plains.</summary>
        Plains = 1u << 14,
        /// <summary>Paterae and lava lakes.</summary>
        Paterae = 1u << 15,
        /// <summary>Plume deposits and rings.</summary>
        Plumes = 1u << 16,
        /// <summary>Block mountains.</summary>
        Blocks = 1u << 17,
        /// <summary>Melt seas and crusts.</summary>
        Melt = 1u << 18,
        /// <summary>Lineae and cycloids.</summary>
        Lineae = 1u << 19,
        /// <summary>Chaos terrain.</summary>
        Chaos = 1u << 20,
        /// <summary>Ridges and double ridges.</summary>
        Ridges = 1u << 21,
        /// <summary>Grooved lanes.</summary>
        Grooves = 1u << 22,
        /// <summary>Cryovolcanic domes and plains.</summary>
        Cryovolcanic = 1u << 23,
        /// <summary>Palimpsests and relaxed basins.</summary>
        Palimpsest = 1u << 24,
        /// <summary>
        /// Smoothed, crater-poor relief: erosion and burial under air (research 30 §5.3 "smoothed, crater-poor relief (SF-02
        /// damping, SF-61): erosion by thick or wet air", forbidden on airless bodies, which keep their craters; §6.2: air
        /// above about 1 kPa erases rays). A theme of dead bodies and ice shells whose thick or wet air works the surface.
        /// </summary>
        Eroded = 1u << 25,
    }

    /// <summary>How busy a body is (research 30 §8.2): quiet about 45 %, moderate 40 %, busy 15 %.</summary>
    public enum Busyness : byte
    {
        /// <summary>No character (a surface without a feature set).</summary>
        None = 0,
        /// <summary>1-2 provinces, about 3 optional features, 0-1 signatures.</summary>
        Quiet = 1,
        /// <summary>3-12 provinces, about 6 optional features, 1-2 signatures.</summary>
        Moderate = 2,
        /// <summary>Up to about 40 provinces, about 12 optional features, 2-3 signatures.</summary>
        Busy = 3,
    }

    /// <summary>Albedo contrast (research 30 §8.2): palette spread, ray and mare strength, how much provinces differ in colour.</summary>
    public enum Contrast : byte
    {
        None = 0,
        Low = 1,
        Normal = 2,
        High = 3,
    }

    /// <summary>Relief character (research 30 §8.2, SF-188): sharp young, rounded old, tilted blocks, volcanic.</summary>
    public enum ReliefCharacter : byte
    {
        None = 0,
        Sharp = 1,
        Rounded = 2,
        Blocky = 3,
        Volcanic = 4,
    }

    /// <summary>
    /// Palette family (research 30 §8.2, SF-133): from composition, with a minority off-axis draw. Hue on airless rock stays
    /// within the range of real airless surfaces; the family picks which real range. The colours themselves are W13's (SF-133).
    /// </summary>
    public enum PaletteFamily : byte
    {
        None = 0,
        /// <summary>Dark grey basalt: the default rock.</summary>
        Basaltic = 1,
        /// <summary>Bright feldspathic highlands.</summary>
        Anorthositic = 2,
        /// <summary>Dark, metal-rich (high core fraction or an iron-rich system).</summary>
        IronRich = 3,
        /// <summary>Very dark carbonaceous ground (captured moons; every rocky body of a carbon-rich system, SF-152).</summary>
        Carbonaceous = 4,
        /// <summary>Rust-red ferric units (past water or oxygen).</summary>
        Oxidised = 5,
        /// <summary>Sulfur yellows and oranges (a volcanic sulfur supply only).</summary>
        Sulfurous = 6,
        /// <summary>Pale clays and salts (past water).</summary>
        Evaporite = 7,
        /// <summary>Bright, clean water ice (young or active ice; never in a carbon-rich system, F26).</summary>
        CleanIce = 8,
        /// <summary>Grey-brown water ice with rock and dust (never in a carbon-rich system, F26).</summary>
        DirtyIce = 9,
        /// <summary>Red-brown organics on ice (methane under UV).</summary>
        Tholin = 10,
        /// <summary>White to pink nitrogen, methane and CO frosts (retained volatile ices).</summary>
        VolatileIce = 11,
    }

    /// <summary>Mare fraction class on dead and stagnant lids (research 30 §8.2): none about 40 %, 5-20 % 40 %, a 30-60 % mare world 20 %.</summary>
    public enum MareClass : byte
    {
        /// <summary>Not a dead or stagnant lid (no mare dial).</summary>
        None = 0,
        NoMaria = 1,
        /// <summary>5-20 % of the surface.</summary>
        Partial = 2,
        /// <summary>A 30-60 % "mare world".</summary>
        MareWorld = 3,
    }

    /// <summary>
    /// How a stored parameter scales when the spec is scaled (plan SFD6): <see cref="FeatureSet.Scaled"/> multiplies lengths
    /// by the length factor (the KSP radius ratio) and heights by the height factor (fitting the relief under the air),
    /// so the generic code handles every feature without edits. Stored as one letter per value in the codec.
    /// </summary>
    public enum ParamScale : byte
    {
        /// <summary>A pure number (a share, a contrast, an angle): never scaled.</summary>
        None = 0,
        /// <summary>A horizontal length in metres: × the length factor.</summary>
        Length = 1,
        /// <summary>A height in metres: × the height factor.</summary>
        Height = 2,
        /// <summary>A height computed as a share of the radius: × both factors.</summary>
        RadialHeight = 3,
        /// <summary>One component of a unit vector; always written as three consecutive values; never scaled.</summary>
        Direction = 4,
        /// <summary>A non-negative integer count; never scaled.</summary>
        Count = 5,
    }

    /// <summary>Why a record is on a body.</summary>
    [Flags]
    public enum RecordFlags : byte
    {
        None = 0,
        /// <summary>A signature (hero) feature from the system pass: sized to read from orbit.</summary>
        Signature = 1 << 0,
        /// <summary>A signature taken to keep two bodies of one system from sharing a look (research 30 §8.3).</summary>
        Forced = 1 << 1,
        /// <summary>An anomaly-tier feature, taken outside the budget (kept when it is also a signature); W24's anomaly roll sets its extremes.</summary>
        Anomaly = 1 << 2,
        /// <summary>A regime default, outside the budget.</summary>
        Default = 1 << 3,
        All = Signature | Forced | Anomaly | Default,
    }
}
