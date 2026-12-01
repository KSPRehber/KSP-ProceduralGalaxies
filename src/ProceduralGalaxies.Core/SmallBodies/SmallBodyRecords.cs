using System.Collections.Generic;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.SmallBodies
{
    /// <summary>Where an asteroid lives in its system.</summary>
    public enum AsteroidGroup
    {
        /// <summary>The belt inside the first gas giant (like the main belt).</summary>
        InnerBelt,
        /// <summary>The belt outside the last giant (like the Kuiper belt).</summary>
        OuterBelt,
        /// <summary>Co-orbital with the largest giant, about 60° ahead of or behind it (L4/L5).</summary>
        Trojan,
    }

    /// <summary>Broad taxonomic class, which sets density and albedo.</summary>
    public enum AsteroidComposition
    {
        /// <summary>C-type: dark, carbon-rich, common near the frost line.</summary>
        Carbonaceous,
        /// <summary>S-type: stony, common in the warm inner belt.</summary>
        Silicaceous,
        /// <summary>M-type: metallic, rare and dense.</summary>
        Metallic,
        /// <summary>Ice and rock, beyond the frost line.</summary>
        Icy,
    }

    public enum CometFamily
    {
        /// <summary>Short-period comet whose aphelion sits near a giant planet's orbit (Jupiter-family).</summary>
        ShortPeriod,
        /// <summary>Long-period comet from the far reservoir: very eccentric, any inclination.</summary>
        LongPeriod,
    }

    /// <summary>
    /// KSP space-object size class for spawnable asteroids and comets. Stock asteroids use A–E, comets A–F.
    /// M1-VERIFY: stock comet size classes and how they map onto <c>DiscoverableObjectsUtil</c>'s spawn arguments.
    /// </summary>
    public enum SpaceObjectClass
    {
        A,
        B,
        C,
        D,
        E,
        F,
    }

    /// <summary>A named asteroid or dwarf planet, in real units. Orbits are around the system primary.</summary>
    public sealed class AsteroidData
    {
        public AsteroidData(string address, string name, AsteroidGroup group, AsteroidComposition composition, bool isDwarfPlanet,
            double diameterM, double massKg, double albedo, double rotationPeriodS, OrbitData orbit)
        {
            Address = address;
            Name = name;
            Group = group;
            Composition = composition;
            IsDwarfPlanet = isDwarfPlanet;
            DiameterM = diameterM;
            MassKg = massKg;
            Albedo = albedo;
            RotationPeriodS = rotationPeriodS;
            Orbit = orbit;
        }

        /// <summary>Stable address: the star's VBID, then "#A" and the asteroid's rank in the system.</summary>
        public string Address { get; }
        public string Name { get; }
        public AsteroidGroup Group { get; }
        public AsteroidComposition Composition { get; }
        /// <summary>Large enough to be round. A candidate for a pool body later, not a KSP space object.</summary>
        public bool IsDwarfPlanet { get; }
        public double DiameterM { get; }
        public double MassKg { get; }
        public double Albedo { get; }
        public double RotationPeriodS { get; }
        public OrbitData Orbit { get; }
    }

    /// <summary>A named comet, in real units. Orbit is around the system primary.</summary>
    public sealed class CometData
    {
        public CometData(string address, string name, CometFamily family, double nucleusDiameterM, double massKg,
            double rotationPeriodS, double activityRadiusM, OrbitData orbit)
        {
            Address = address;
            Name = name;
            Family = family;
            NucleusDiameterM = nucleusDiameterM;
            MassKg = massKg;
            RotationPeriodS = rotationPeriodS;
            ActivityRadiusM = activityRadiusM;
            Orbit = orbit;
        }

        /// <summary>Stable address: the star's VBID, then "#C" and the comet's index.</summary>
        public string Address { get; }
        public string Name { get; }
        public CometFamily Family { get; }
        public double NucleusDiameterM { get; }
        public double MassKg { get; }
        public double RotationPeriodS { get; }
        /// <summary>Distance from the star inside which water ice sublimates and the comet grows a coma and tail.</summary>
        public double ActivityRadiusM { get; }
        public OrbitData Orbit { get; }

        /// <summary>True when the comet comes close enough to the star to grow a tail.</summary>
        public bool BecomesActive => Orbit.PeriapsisM < ActivityRadiusM;
    }

    /// <summary>
    /// One spawnable space object (an unnamed asteroid or comet for KSP to create as a vessel), drawn from an
    /// endless index-addressed stream so the spawner can ask for object N without generating 0..N-1.
    /// </summary>
    public sealed class SpaceObjectData
    {
        public SpaceObjectData(string address, bool isComet, AsteroidGroup group, CometFamily family, AsteroidComposition composition,
            SpaceObjectClass sizeClass, OrbitData orbit)
        {
            Address = address;
            IsComet = isComet;
            Group = group;
            Family = family;
            Composition = composition;
            SizeClass = sizeClass;
            Orbit = orbit;
        }

        /// <summary>Stable address: the star's VBID, then "#a" (asteroid) or "#c" (comet) and the stream index.</summary>
        public string Address { get; }
        public bool IsComet { get; }
        /// <summary>Asteroids only.</summary>
        public AsteroidGroup Group { get; }
        /// <summary>Comets only.</summary>
        public CometFamily Family { get; }
        /// <summary>Asteroids only; comets are always <see cref="AsteroidComposition.Icy"/>.</summary>
        public AsteroidComposition Composition { get; }
        public SpaceObjectClass SizeClass { get; }
        public OrbitData Orbit { get; }
    }

    /// <summary>The named small bodies of one system.</summary>
    public sealed class SmallBodyCatalog
    {
        public SmallBodyCatalog(IReadOnlyList<AsteroidData> asteroids, IReadOnlyList<CometData> comets)
        {
            Asteroids = asteroids;
            Comets = comets;
        }

        /// <summary>Largest first.</summary>
        public IReadOnlyList<AsteroidData> Asteroids { get; }
        public IReadOnlyList<CometData> Comets { get; }
    }
}
