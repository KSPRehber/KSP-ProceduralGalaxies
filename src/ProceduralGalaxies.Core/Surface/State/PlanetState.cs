using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface.State
{
    /// <summary>
    /// The planet state layer (surface features plan SFD1, research 30 §3): one physically derived description of a body
    /// that every surface feature reads, so features agree with each other and the variety comes from the inputs rather
    /// than from dice. PS-01 to PS-28 and SF-168, computed from generated data only.
    /// <para>Rules (research 30 §3.1):</para>
    /// <list type="bullet">
    /// <item>Inputs are <see cref="StarSystemData"/>, <see cref="StarSystemData.Planets"/> and each planet's moons in fixed id
    /// order: never the mapped or dropped lists, <c>PoolLimits</c> or slot assignment, so a body's state never depends on the
    /// pool.</item>
    /// <item>New randomness comes from new tagged streams only (<see cref="StateStreams"/>); nothing is drawn in
    /// <see cref="SystemGenerator"/>.</item>
    /// <item>The state never contradicts a stored physical value: kind, pressure, temperature, molar mass, oxygen, radius and
    /// gravity are given and the state explains them. Internal corrections (the damped eccentricity) stay here and are never
    /// written to <see cref="BodyData"/> or <c>KspBodySpec</c>.</item>
    /// <item>Real values for physics (real radius, rotation and density); KSP sizes are for drawing, in <c>Generate</c>.</item>
    /// <item>Only <see cref="Determinism.DetMath"/>; per-body work is O(1) and the system pass O(bodies²) on at most a few
    /// dozen bodies.</item>
    /// <item>Frozen per surface version: no surface version reads the state yet (versions 1-4 never do). From the first version
    /// that reads it (<see cref="FirstReadingVersion"/>), every formula it reads is frozen with that version and later changes
    /// sit behind <c>SurfaceVersion &gt;= n</c> checks. There is no separate state version.</item>
    /// </list>
    /// <para>Instances are immutable outside Core. Arrays returned by properties are copies-free views: do not modify them.</para>
    /// </summary>
    public sealed class PlanetState
    {
        /// <summary>
        /// The first surface version whose <c>SurfaceGenerator.Generate</c> reads the state (wave 1). Until that version ships,
        /// the formulas here may change freely; versions below it ignore the state entirely.
        /// </summary>
        public const int FirstReadingVersion = 5;

        /// <summary>Earth's present surface heat flow, W/m² (activity index reference, PS-08).</summary>
        public const double EarthHeatFlowWm2 = 0.087;

        internal PlanetState(Vbid id, BodyKind kind, Vbid? parentId, int surfaceVersion)
        {
            Id = id;
            Kind = kind;
            ParentId = parentId;
            SurfaceVersion = surfaceVersion;
        }

        // ------------------------------------------------------------------ identity

        public Vbid Id { get; }
        public BodyKind Kind { get; }
        /// <summary>The planet a moon orbits; null for planets.</summary>
        public Vbid? ParentId { get; }
        public bool IsMoon => ParentId != null;
        /// <summary>The surface version the state was computed for.</summary>
        public int SurfaceVersion { get; }
        public bool HasSolidSurface => Kind != BodyKind.GasGiant && Kind != BodyKind.HotJupiter && Kind != BodyKind.IceGiant && Kind != BodyKind.MiniNeptune;
        /// <summary>
        /// Water at work on the surface ("water" in Table A, clouds and cycles): a PS-12 inventory of
        /// <see cref="WaterInventory.Wet"/> or <see cref="WaterInventory.IceRich"/>, outside carbon-rich systems. There the icy
        /// bodies keep their ices (<see cref="Water"/> stays IceRich), but no water clouds, cycle or liquid (F26, SF-152).
        /// </summary>
        public bool HasWater => (Water == WaterInventory.Wet || Water == WaterInventory.IceRich) && (Theme & SystemTheme.CarbonRich) == 0;
        /// <summary>Ice and IcyMoon: bodies whose crust is water ice.</summary>
        public bool IsIcy => Kind == BodyKind.Ice || Kind == BodyKind.IcyMoon;
        /// <summary>The body has a stored atmosphere (KSP air).</summary>
        public bool HasAir { get; internal set; }
        /// <summary>Surface temperature used by the rules: the stored atmosphere temperature with air, T_eq without (§5).</summary>
        public double SurfaceTemperatureK { get; internal set; }
        /// <summary>Stored surface pressure, kPa (0 when airless).</summary>
        public double PressureKPa { get; internal set; }
        /// <summary>Stored molar mass of the air, kg/mol (0 when airless).</summary>
        public double MolarMass { get; internal set; }
        /// <summary>The stored oxygen flag.</summary>
        public bool HasOxygen { get; internal set; }
        public double EquilibriumTempK { get; internal set; }
        public double MassEarth { get; internal set; }
        public double RadiusKm { get; internal set; }
        /// <summary>System age, Gyr.</summary>
        public double AgeGyr { get; internal set; }

        // ------------------------------------------------------------------ PS-01 to PS-04 (Bulk)

        /// <summary>PS-01: insolation relative to Earth's, host plus an orbiting companion.</summary>
        public double InsolationEarth { get; internal set; }
        /// <summary>PS-01: the orbiting companion's share of the insolation, relative to Earth's (0 without one).</summary>
        public double CompanionInsolationEarth { get; internal set; }
        /// <summary>PS-01: the mass the planets orbit (the primary plus a contact companion), solar masses.</summary>
        public double HostMassSolar { get; internal set; }
        /// <summary>PS-01: the primary's spectral class (life: complex life mostly around K and G hosts, SQ2).</summary>
        public SpectralClass HostClass { get; internal set; }
        /// <summary>PS-01: the host's effective temperature, K (the daylight colour).</summary>
        public double HostTemperatureK { get; internal set; }
        /// <summary>PS-01: the orbiting companion's effective temperature, K, when its light counts (0 otherwise).</summary>
        public double CompanionTemperatureK { get; internal set; }
        /// <summary>
        /// PS-01: absorbed stellar flux, W/m², S × 1361 × (1 − albedo) / 4 with the stored albedo. Descriptive only: the
        /// runaway and tidal-Venus tests use insolation (§5.1), since the stored albedo is random and not tied to clouds.
        /// </summary>
        public double AbsorbedFluxWm2 { get; internal set; }
        /// <summary>Distance of the orbit around the star (the parent's for moons), AU.</summary>
        public double StarDistanceAu { get; internal set; }
        /// <summary>PS-02: bulk density, kg/m³.</summary>
        public double DensityKgM3 { get; internal set; }
        /// <summary>PS-02: escape velocity, m/s.</summary>
        public double EscapeVelocityMs { get; internal set; }
        /// <summary>PS-02: real surface gravity, m/s².</summary>
        public double GravityMs2 { get; internal set; }
        /// <summary>PS-02: distance from the cosmic shoreline, 4 log v_esc + 0.5 − log S (positive: air is held).</summary>
        public double ShorelineMargin { get; internal set; }
        /// <summary>PS-03: orbit over the zero-age frost line.</summary>
        public double FrostLineRatio { get; internal set; }
        /// <summary>PS-03.</summary>
        public FormationZone Zone { get; internal set; }
        /// <summary>PS-04: core (iron) mass fraction.</summary>
        public double CoreMassFraction { get; internal set; }
        /// <summary>PS-04: silicate mass fraction.</summary>
        public double SilicateFraction { get; internal set; }
        /// <summary>PS-04: water mass fraction.</summary>
        public double WaterFraction { get; internal set; }
        /// <summary>PS-04: carbon mass fraction.</summary>
        public double CarbonFraction { get; internal set; }

        // ------------------------------------------------------------------ PS-05 to PS-08 (HeatAndTides)

        /// <summary>PS-05: radiogenic heat flow at the system age, W/m².</summary>
        public double RadiogenicFluxWm2 { get; internal set; }
        /// <summary>PS-05: secular cooling flow, W/m².</summary>
        public double SecularFluxWm2 { get; internal set; }
        /// <summary>PS-06: tidal heat flow from the tide raiser (parent or star), W/m², capped at the energy limit.</summary>
        public double TidalFluxWm2 { get; internal set; }
        /// <summary>SF-168: heat flow from the tides a big moon raises on its planet, W/m² (planets only).</summary>
        public double PartnerTidalFluxWm2 { get; internal set; }
        /// <summary>The generated (free) eccentricity of the body's own orbit, as stored; never changed by the state.</summary>
        public double StoredEccentricity { get; internal set; }
        /// <summary>PS-06: eccentricity used for tidal heating: forced plus the damped free part. Never written to the body.</summary>
        public double EffectiveEccentricity { get; internal set; }
        /// <summary>PS-07: eccentricity forced by resonances (0 when none).</summary>
        public double ForcedEccentricity { get; internal set; }
        /// <summary>PS-06: free-eccentricity damping time, Gyr.</summary>
        public double EccentricityDampingGyr { get; internal set; }
        /// <summary>PS-06: tidal Love number k2 / quality factor Q used.</summary>
        public double LoveOverQ { get; internal set; }
        /// <summary>PS-06: the tidal response branch (cold, warm, molten, ocean shell).</summary>
        public TidalBranch TidalBranch { get; internal set; }
        /// <summary>PS-07: sibling resonances the body takes part in (2:1 or 3:2 within the window).</summary>
        public int ResonanceCount { get; internal set; }
        /// <summary>PS-07: true when the body is the inner member of at least one resonance.</summary>
        public bool ResonanceInner { get; internal set; }
        /// <summary>PS-08: total heat flow q = radiogenic + secular + tidal + partner tides, W/m².</summary>
        public double HeatFlowWm2 { get; internal set; }
        /// <summary>PS-08: activity index log10(q / q⊕).</summary>
        public double ActivityIndex { get; internal set; }

        // ------------------------------------------------------------------ PS-09 to PS-11, PS-24 (Regimes)

        /// <summary>PS-09.</summary>
        public TectonicRegime Regime { get; internal set; }
        /// <summary>
        /// PS-09: water at work at the surface as open water or an ice-lidded sea (the Ocean kind, or a Wet inventory in the
        /// conditions of Table A's wet rows A7 and A8): the regime tree's "wet" branch, where plates are likely (research 30
        /// §3.3). Bodies without it take the dry draw (<see cref="Volatiles.PlateWater"/>).
        /// </summary>
        public bool PlateWater { get; internal set; }
        /// <summary>PS-10: a past regime, one step hotter by draw (fossil terrain).</summary>
        public TectonicRegime PastRegime { get; internal set; }
        /// <summary>Share of the day side above the solidus under the melt rule (§4.13): 0 to 1.</summary>
        public double MeltDayShare { get; internal set; }
        /// <summary>PS-11: global resurfacing age, Gyr.</summary>
        public double ResurfacingAgeGyr { get; internal set; }
        /// <summary>PS-11: age units, oldest first: age in Gyr.</summary>
        public IReadOnlyList<double> UnitAgesGyr { get; internal set; } = Array.Empty<double>();
        /// <summary>PS-11: how each unit was resurfaced.</summary>
        public IReadOnlyList<ResurfacingType> UnitTypes { get; internal set; } = Array.Empty<ResurfacingType>();
        /// <summary>PS-11: each unit's share of the surface (they sum to 1).</summary>
        public IReadOnlyList<double> UnitShares { get; internal set; } = Array.Empty<double>();
        /// <summary>PS-24: an ocean under the ice shell (icy kinds).</summary>
        public bool SubsurfaceOcean { get; internal set; }
        /// <summary>PS-24: ice-shell thickness, km (the whole water layer when frozen through; 0 for rocky kinds).</summary>
        public double ShellThicknessKm { get; internal set; }

        // ------------------------------------------------------------------ PS-12 to PS-17 (Volatiles, AirTable)

        /// <summary>PS-12.</summary>
        public WaterInventory Water { get; internal set; }
        /// <summary>PS-12: water volume over basin volume (log-uniform draw; above 1 floods every basin).</summary>
        public double WaterToBasinRatio { get; internal set; }
        /// <summary>PS-12: wet in the past (relict channels allowed).</summary>
        public bool PastWet { get; internal set; }
        /// <summary>PS-13: mixing ratios by <see cref="Gas"/> (all 0 when airless).</summary>
        public IReadOnlyList<double> Mix { get; internal set; } = Array.Empty<double>();
        /// <summary>PS-14: phase of each <see cref="Volatile"/> at the surface.</summary>
        public IReadOnlyList<Phase> Phases { get; internal set; } = Array.Empty<Phase>();
        /// <summary>PS-14: the one dominant surface liquid.</summary>
        public LiquidKind Liquid { get; internal set; }
        /// <summary>PS-14: the main gas is colder than its own saturation (N2 or CO2 collapse).</summary>
        public bool MainGasCollapsed { get; internal set; }
        /// <summary>PS-14: methane at Raoult saturation over a CH4-C2H6-N2 liquid (Titan-like air).</summary>
        public bool MethaneSaturated { get; internal set; }
        /// <summary>PS-14: effective volatile atmosphere of retained N2, CO or CH4 ice on stored-airless bodies, Pa.</summary>
        public double EffectiveVolatilePressurePa { get; internal set; }
        /// <summary>PS-14: N2 (and CO) ice retained by the Jeans-type rule (§5.2).</summary>
        public bool NitrogenRetained { get; internal set; }
        /// <summary>PS-14: CH4 ice retained by the Jeans-type rule.</summary>
        public bool MethaneRetained { get; internal set; }
        /// <summary>PS-14: water ice in polar cold traps on an airless body (SF-98).</summary>
        public bool ColdTrapIce { get; internal set; }
        /// <summary>PS-15: share of basins the dominant liquid floods when it is painted (no ocean slot).</summary>
        public double LiquidCoverage { get; internal set; }
        /// <summary>PS-16: a condensable cycle exists.</summary>
        public bool HasCycle { get; internal set; }
        /// <summary>PS-16: the cycling species (meaningful when <see cref="HasCycle"/>).</summary>
        public Volatile CycleSpecies { get; internal set; }
        /// <summary>PS-16.</summary>
        public Precipitation Precipitation { get; internal set; }
        /// <summary>PS-16: cycle strength, 0 to 1 (insolation × liquid share × warmth).</summary>
        public double CycleStrength { get; internal set; }
        /// <summary>PS-17.</summary>
        public Aerosols Aerosols { get; internal set; }
        /// <summary>PS-17: tholin haze optical depth (continuous in CH4 × UV / g).</summary>
        public double HazeOpticalDepth { get; internal set; }
        /// <summary>Table A row (research 30 §5.1), first match in evaluation order.</summary>
        public AirRow AirRow { get; internal set; }
        /// <summary>Every Table A row whose conditions the body meets (coverage test).</summary>
        public AirRowSet AirRowsMatched { get; internal set; }
        /// <summary>Insolation past the Kopparapu runaway edge for the host's T_eff (star-locked bonus included).</summary>
        public bool PastRunaway { get; internal set; }
        /// <summary>The runaway edge used, relative to Earth's insolation.</summary>
        public double RunawayLimitEarth { get; internal set; }
        /// <summary>
        /// Tidal Venus: below the runaway limit in insolation, carried over it by a tide of at least
        /// <see cref="Volatiles.TidalVenusMinTideWm2"/> (S_eff / S_run + q_tide / 300 W/m² ≥ 1; never the stored albedo).
        /// </summary>
        public bool TidalVenus { get; internal set; }
        /// <summary>A volcanic sulfur supply (an active regime).</summary>
        public bool SulfurSupply { get; internal set; }
        /// <summary>
        /// PS-13: the air is oxidising (methane under 1 %): sulfate hazes and acid decks need it (F7). S8 forms in reducing air or
        /// under strong volcanism, and tholin in methane air; neither forms with oxygen (F7).
        /// </summary>
        public bool Oxidising { get; internal set; }
        /// <summary>PS-14: the dominant liquid is a brine or ammonia-water below 273 K (counts as water).</summary>
        public bool LiquidIsBrine { get; internal set; }
        /// <summary>
        /// PS-14: the vents of a heat-pipe or magma body feed lava lakes and sulfur flows (SF-41; F20 gates them on heat). They
        /// count as the surface liquid (<see cref="Liquid"/> Sulfur) only on airless bodies without effective volatile air
        /// (Table A A1, the low-volatility-melt exemption); under air they are volcanic features, not a sea or pond.
        /// </summary>
        public bool VentPonds { get; internal set; }

        // ------------------------------------------------------------------ PS-18 to PS-21 (Seasons, Climate)

        /// <summary>PS-18.</summary>
        public LockKind Lock { get; internal set; }
        /// <summary>PS-18: a star-locked planet in Cassini state 2 keeps its tilt (rare).</summary>
        public bool CassiniState2 { get; internal set; }
        /// <summary>PS-18: obliquity relative to the star that sets the seasons, radians. Internal: KSP keeps the stored tilt.</summary>
        public double EffectiveObliquityRad { get; internal set; }
        /// <summary>PS-18: season amplitude, 0 to 1, from tilt and eccentricity, damped by oceans and thick air.</summary>
        public double SeasonAmplitude { get; internal set; }
        /// <summary>PS-18: real orbital period around the star (the parent's for moons), s. Consumers convert with the scale profile.</summary>
        public double YearS { get; internal set; }
        /// <summary>Real sidereal rotation period, s (stored).</summary>
        public double RotationPeriodS { get; internal set; }
        /// <summary>PS-19: edge of the Hadley cell, degrees of latitude (90 = one cell; 0 when airless).</summary>
        public double HadleyEdgeDeg { get; internal set; }
        /// <summary>PS-19: jets from equator to pole, ½√(aΩ/U) with U = 50 m/s.</summary>
        public double JetNumber { get; internal set; }
        /// <summary>PS-19: slow rotator with thick air.</summary>
        public bool Superrotating { get; internal set; }
        /// <summary>PS-19: substellar, terminator and night zones (star-locked).</summary>
        public bool DayNightZones { get; internal set; }
        /// <summary>PS-20: equator-to-pole contrast factor k = (101.3 / P)^0.3, as KSP's temperature curves use.</summary>
        public double EquatorPoleContrast { get; internal set; }
        /// <summary>PS-20: dry adiabatic lapse rate, K/km.</summary>
        public double LapseRateKPerKm { get; internal set; }
        /// <summary>PS-20: annual mean insolation at the pole over the global mean.</summary>
        public double PolarInsolationRatio { get; internal set; }
        /// <summary>PS-20: annual mean insolation at the equator over the global mean.</summary>
        public double EquatorInsolationRatio { get; internal set; }
        /// <summary>
        /// PS-20: the winter cold pole, K (caps and frost cycles are judged against it, F19). With air, the surface temperature
        /// less k × (15 K + 30 K × |sin ε|) with KSP's contrast k (<see cref="EquatorPoleContrast"/>), never under half of it;
        /// without air, T_eq × (annual polar insolation ratio)^¼ (no heat transport).
        /// </summary>
        public double ColdPoleK { get; internal set; }
        /// <summary>PS-21.</summary>
        public WindPattern Winds { get; internal set; }
        /// <summary>PS-21: wind bands from pole to pole.</summary>
        public int WindBands { get; internal set; }

        // ------------------------------------------------------------------ PS-22 to PS-25 (Fields)

        /// <summary>PS-22: an active dynamo.</summary>
        public bool Dynamo { get; internal set; }
        /// <summary>PS-22: field strength relative to Earth's (0 without a dynamo).</summary>
        public double FieldStrengthEarth { get; internal set; }
        /// <summary>PS-22: a multipolar field (ice giants).</summary>
        public bool Multipolar { get; internal set; }
        /// <summary>PS-23: the host star is magnetically active (flares).</summary>
        public bool HostActive { get; internal set; }
        /// <summary>PS-23: flare index, 0 to 1.</summary>
        public double FlareIndex { get; internal set; }
        /// <summary>PS-25: longitude facing the parent, degrees (moons; by convention 0, leading hemisphere centred on +90).</summary>
        public double SubParentLongitudeDeg { get; internal set; }
        /// <summary>PS-25: the moon orbits inside its parent's magnetic field.</summary>
        public bool InsideParentField { get; internal set; }
        /// <summary>PS-25: dark dust supply on the leading face (rings, debris), 0 to 1.</summary>
        public double DustSupply { get; internal set; }
        /// <summary>SF-137: the moon's winter pole can trap gas escaping from its parent (polar stains).</summary>
        public bool PolarStains { get; internal set; }

        // ------------------------------------------------------------------ PS-26 to PS-28 (Life, Archetypes)

        /// <summary>PS-26: the highest tier the gates of §5.7 allow (before the rare roll).</summary>
        public LifeTier LifeGate { get; internal set; }
        /// <summary>PS-26: the biosphere tier.</summary>
        public LifeTier Life { get; internal set; }
        /// <summary>SF-170.</summary>
        public Pigment Pigment { get; internal set; }
        /// <summary>SF-164: the stored oxygen is abiotic (host-mass split).</summary>
        public bool AbioticOxygen { get; internal set; }
        /// <summary>PS-26: an oxygen world whose gates would allow an oxygen biosphere (before the abiotic split by host).</summary>
        public bool OxygenBiosphereAllowed { get; internal set; }
        /// <summary>PS-27: nearest archetypes, best first (soft priors only).</summary>
        public IReadOnlyList<Archetype> Archetypes { get; internal set; } = Array.Empty<Archetype>();
        /// <summary>PS-27: weights of <see cref="Archetypes"/>, 0 to 1.</summary>
        public IReadOnlyList<double> ArchetypeWeights { get; internal set; } = Array.Empty<double>();
        /// <summary>PS-28.</summary>
        public SystemTheme Theme { get; internal set; }
        /// <summary>PS-28: the system's C/O ratio.</summary>
        public double CarbonToOxygen { get; internal set; }
        /// <summary>PS-26: the body's life timing factor f, log-uniform in 0.5-2 (each gate's age × f).</summary>
        public double LifeAgeFactor { get; internal set; }

        // ------------------------------------------------------------------ SF-168 (HeatAndTides)

        /// <summary>SF-168: the planet's most massive moon (null for moons and moonless planets).</summary>
        public Vbid? PartnerId { get; internal set; }
        /// <summary>SF-168: the partner's mass over the body's.</summary>
        public double PartnerMassRatio { get; internal set; }
        /// <summary>SF-168: time for the partner to despin the planet, Gyr.</summary>
        public double PartnerDespinGyr { get; internal set; }
        /// <summary>SF-168: the despin time is shorter than the system age.</summary>
        public bool PartnerLocked { get; internal set; }
        /// <summary>
        /// SF-168: the stored rotation also equals the partner's period, so the partner really hangs fixed in KSP's sky. The
        /// stored rotation is never changed, so a facing-hemisphere bias needs this, not <see cref="PartnerLocked"/>.
        /// </summary>
        public bool PartnerFacingFixed { get; internal set; }
        /// <summary>SF-168: ocean tidal range from the partner relative to the Moon's on Earth.</summary>
        public double TidalRangeEarth { get; internal set; }

        // ------------------------------------------------------------------ the system pass (SystemState)

        /// <summary>Rank by heat flow among the bodies orbiting the same parent (0 = hottest): the tidal-heat gradient.</summary>
        public int SiblingHeatRank { get; internal set; }
        /// <summary>Bodies orbiting the same parent (or the star), this one included.</summary>
        public int SiblingCount { get; internal set; }
        /// <summary>Index among siblings of the same regime, in id order (signatures are drawn without replacement there).</summary>
        public int RegimeGroupIndex { get; internal set; }
        /// <summary>Siblings sharing this body's regime, this one included.</summary>
        public int RegimeGroupSize { get; internal set; }
        /// <summary>Solid bodies orbiting the same parent (or the star), this one included.</summary>
        public int SolidSiblingCount { get; internal set; }

        // ------------------------------------------------------------------

        /// <summary>The mixing ratio of <paramref name="gas"/> (0 when airless).</summary>
        public double MixOf(Gas gas) => Mix.Count > (int)gas ? Mix[(int)gas] : 0;

        /// <summary>The phase of <paramref name="v"/>.</summary>
        public Phase PhaseOf(Volatile v) => Phases.Count > (int)v ? Phases[(int)v] : Phase.Absent;

        /// <summary>The best archetype (weight 1 means every need met), or <see cref="Archetype.None"/>.</summary>
        public Archetype TopArchetype => Archetypes.Count > 0 ? Archetypes[0] : Archetype.None;

        /// <summary>The weight of <paramref name="a"/> among the kept archetypes (0 when not kept).</summary>
        public double ArchetypeWeight(Archetype a)
        {
            for (int i = 0; i < Archetypes.Count; i++)
                if (Archetypes[i] == a) return ArchetypeWeights[i];
            return 0;
        }

        /// <summary>
        /// Computes the state of body <paramref name="bodyId"/> of <paramref name="sys"/> for terrain rules
        /// <paramref name="surfaceVersion"/>. It runs the whole system pass; use <see cref="SystemState.Compute(StarSystemData, int)"/>
        /// once per system when several bodies are needed.
        /// </summary>
        public static PlanetState Compute(StarSystemData sys, Vbid bodyId, int surfaceVersion) =>
            SystemState.Compute(sys, surfaceVersion).For(bodyId) ?? throw new ArgumentException("No body " + bodyId + " in the system.", nameof(bodyId));

        /// <summary>
        /// Every value in a fixed order: <paramref name="number"/> for doubles, <paramref name="text"/> for everything else
        /// (enum names, integers, flags), so <see cref="Describe"/> and <see cref="Digest"/> can never disagree on what a state
        /// holds.
        /// </summary>
        internal void Visit(Action<string, double> number, Action<string, string> text)
        {
            void D(string name, double v) => number(name, v);
            void S(string name, object v) => text(name, Convert.ToString(v, CultureInfo.InvariantCulture) ?? "");
            S("id", Id); S("kind", Kind); S("v", SurfaceVersion); S("air", HasAir); D("ts", SurfaceTemperatureK); D("p", PressureKPa);
            D("mu", MolarMass); S("o2", HasOxygen); D("teq", EquilibriumTempK); D("m", MassEarth); D("r", RadiusKm); D("ageSys", AgeGyr);
            D("S", InsolationEarth); D("Sc", CompanionInsolationEarth); S("cls", HostClass); D("Mh", HostMassSolar); D("Th", HostTemperatureK); D("Tc", CompanionTemperatureK);
            D("abs", AbsorbedFluxWm2); D("dist", StarDistanceAu); D("rho", DensityKgM3); D("vesc", EscapeVelocityMs); D("g", GravityMs2);
            D("shore", ShorelineMargin); D("x", FrostLineRatio); S("zone", Zone); D("cmf", CoreMassFraction); D("sil", SilicateFraction);
            D("h2o", WaterFraction); D("c", CarbonFraction); D("qr", RadiogenicFluxWm2); D("qs", SecularFluxWm2); D("qt", TidalFluxWm2);
            D("qp", PartnerTidalFluxWm2); D("e0", StoredEccentricity); D("e", EffectiveEccentricity); D("ef", ForcedEccentricity); D("tau", EccentricityDampingGyr);
            D("k2q", LoveOverQ); S("branch", TidalBranch); S("res", ResonanceCount); S("resIn", ResonanceInner); D("q", HeatFlowWm2);
            D("A", ActivityIndex); S("plateWater", PlateWater); S("regime", Regime); S("past", PastRegime); D("melt", MeltDayShare); D("age", ResurfacingAgeGyr);
            for (int i = 0; i < UnitAgesGyr.Count; i++)
            {
                D("u" + i + "age", UnitAgesGyr[i]);
                S("u" + i + "type", UnitTypes[i]);
                D("u" + i + "share", UnitShares[i]);
            }
            S("ocean", SubsurfaceOcean); D("shell", ShellThicknessKm); S("water", Water); D("wb", WaterToBasinRatio); S("pastWet", PastWet);
            for (int i = 0; i < Mix.Count; i++) D("mix" + (Gas)i, Mix[i]);
            S("oxid", Oxidising);
            for (int i = 0; i < Phases.Count; i++) S("ph" + (Volatile)i, Phases[i]);
            S("liquid", Liquid); S("brine", LiquidIsBrine); S("vents", VentPonds); S("collapse", MainGasCollapsed); S("ch4sat", MethaneSaturated);
            D("pvol", EffectiveVolatilePressurePa); S("n2ret", NitrogenRetained); S("ch4ret", MethaneRetained); S("trap", ColdTrapIce);
            D("cover", LiquidCoverage); S("cycle", HasCycle ? CycleSpecies.ToString() : "-"); S("precip", Precipitation); D("cyc", CycleStrength);
            S("aero", Aerosols); D("haze", HazeOpticalDepth); S("row", AirRow); S("rows", (int)AirRowsMatched.Bits); S("runaway", PastRunaway);
            D("srun", RunawayLimitEarth); S("tvenus", TidalVenus); S("sulfur", SulfurSupply); S("lock", Lock); S("cassini2", CassiniState2);
            D("obl", EffectiveObliquityRad); D("season", SeasonAmplitude); D("year", YearS); D("rot", RotationPeriodS); D("hadley", HadleyEdgeDeg);
            D("jets", JetNumber); S("superrot", Superrotating); S("zones", DayNightZones); D("kpole", EquatorPoleContrast);
            D("lapse", LapseRateKPerKm); D("ipole", PolarInsolationRatio); D("ieq", EquatorInsolationRatio); D("tpole", ColdPoleK); S("winds", Winds);
            S("bands", WindBands); S("dynamo", Dynamo); D("B", FieldStrengthEarth); S("multi", Multipolar); S("active", HostActive);
            D("flare", FlareIndex); D("subp", SubParentLongitudeDeg); S("inField", InsideParentField); D("dust", DustSupply);
            S("stains", PolarStains); S("lifeGate", LifeGate); S("life", Life); D("lifeF", LifeAgeFactor); S("pigment", Pigment);
            S("abiotic", AbioticOxygen); S("o2bio", OxygenBiosphereAllowed);
            for (int i = 0; i < Archetypes.Count; i++)
            {
                S("arch" + i, Archetypes[i]);
                D("archW" + i, ArchetypeWeights[i]);
            }
            S("theme", Theme); D("co", CarbonToOxygen); S("partner", PartnerId?.ToString() ?? "-"); D("pm", PartnerMassRatio);
            D("despin", PartnerDespinGyr); S("plock", PartnerLocked); S("pfix", PartnerFacingFixed); D("tide", TidalRangeEarth);
            S("rank", SiblingHeatRank); S("sibs", SiblingCount); S("solidSibs", SolidSiblingCount); S("rgi", RegimeGroupIndex);
            S("rgs", RegimeGroupSize);
        }

        /// <summary>
        /// Every value as <c>name=value;</c> in a fixed order, doubles with round-trip formatting: for reading and for test
        /// equality on one runtime. Use <see cref="Digest"/> to compare runtimes (formatting of doubles differs between them).
        /// </summary>
        public string Describe()
        {
            var sb = new StringBuilder();
            Visit((n, v) => sb.Append(n).Append('=').Append(v.ToString("R", CultureInfo.InvariantCulture)).Append(';'),
                (n, v) => sb.Append(n).Append('=').Append(v).Append(';'));
            return sb.ToString();
        }

        /// <summary>A 64-bit digest of every value, doubles by their bits: equal on every runtime when the state is bit-identical.</summary>
        public ulong Digest()
        {
            ulong h = 0x5354_4154_4500_0001UL;
            Visit((n, v) => h = AddressHash.Combine(Text(h, n), (ulong)BitConverter.DoubleToInt64Bits(v)), (n, v) => h = Text(Text(h, n), v));
            return h;
        }

        private static ulong Text(ulong h, string s)
        {
            foreach (char c in s) h = AddressHash.Combine(h, (ulong)c);
            return AddressHash.Combine(h, 0xFFFFUL);
        }

        public override string ToString() => Id + " " + Kind + " " + Regime + " " + AirRow;
    }

    /// <summary>How the body answers the tides (PS-06): k2/Q by thermal state.</summary>
    public enum TidalBranch : byte
    {
        /// <summary>Cold rock or frozen ice: k2 from rigidity, Q about 100.</summary>
        Cold = 0,
        /// <summary>Warm rock: Q about 30.</summary>
        Warm = 1,
        /// <summary>Partly molten (heat-pipe bodies): Io's calibration, k2/Q = 0.015.</summary>
        Molten = 2,
        /// <summary>An ice shell decoupled by an ocean: Io's and Europa's calibration, k2/Q = 0.015.</summary>
        OceanShell = 3,
    }

    /// <summary>A set of Table A rows (bit <c>1 &lt;&lt; row</c>).</summary>
    public readonly struct AirRowSet : IEquatable<AirRowSet>
    {
        public AirRowSet(uint bits) => Bits = bits;

        public uint Bits { get; }
        public bool IsEmpty => Bits == 0;
        public bool Contains(AirRow row) => (Bits & (1u << (int)row)) != 0;
        public AirRowSet With(AirRow row) => new AirRowSet(Bits | (1u << (int)row));
        public bool Equals(AirRowSet other) => Bits == other.Bits;
        public override bool Equals(object? obj) => obj is AirRowSet o && Equals(o);
        public override int GetHashCode() => (int)Bits;

        public override string ToString()
        {
            var sb = new StringBuilder();
            for (int r = 1; r <= 17; r++)
                if (Contains((AirRow)r)) sb.Append(sb.Length > 0 ? "," : "").Append((AirRow)r);
            return sb.ToString();
        }
    }
}
