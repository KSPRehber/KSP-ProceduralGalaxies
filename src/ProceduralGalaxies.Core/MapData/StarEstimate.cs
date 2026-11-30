using System;
using ProceduralGalaxies.Core.Astro;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.MapData
{
    /// <summary>
    /// What the map needs to draw one star (kind, luminosity, temperature, absolute V magnitude), without generating
    /// its planetary system. Immutable, thread-safe.
    /// </summary>
    public readonly struct StarEstimate
    {
        public StarEstimate(StarKind kind, double luminositySolar, double temperatureK)
        {
            Kind = kind;
            LuminositySolar = luminositySolar;
            TemperatureK = temperatureK;
            AbsoluteMagnitudeV = StarColor.Emits(kind) ? Photometry.AbsoluteVisualMagnitude(luminositySolar, temperatureK) : double.PositiveInfinity;
        }

        public StarKind Kind { get; }
        public double LuminositySolar { get; }
        public double TemperatureK { get; }

        /// <summary>Absolute visual magnitude; +∞ for objects that do not emit (black holes, zero luminosity).</summary>
        public double AbsoluteMagnitudeV { get; }

        public SrgbColor Color => StarColor.For(this);

        /// <summary>
        /// Main-sequence estimate from the star's mass alone (<see cref="StellarModel"/> zero-age relations; brown
        /// dwarfs at a nominal 1 Gyr). Cheapest, but massive stars that the system generator evolves into giants or
        /// remnants still show as bright main-sequence stars. Prefer <see cref="Evolved"/> for the map.
        /// </summary>
        public static StarEstimate MainSequence(StarRecord star)
        {
            if (star == null) throw new ArgumentNullException(nameof(star));
            return MainSequence(star.MassSolar);
        }

        /// <inheritdoc cref="MainSequence(StarRecord)"/>
        public static StarEstimate MainSequence(double massSolar)
        {
            if (massSolar < 0.08) return FromPhysics(StellarModel.Evolve(massSolar, 1.0, 1, 1));
            double l = StellarModel.MainSequenceLuminosity(massSolar);
            double r = StellarModel.MainSequenceRadius(massSolar);
            return new StarEstimate(StarKind.MainSequence, l, StellarModel.Temperature(l, r));
        }

        /// <summary>
        /// The primary star exactly as <see cref="SystemGenerator.Generate"/> evolves it (same age and giant draws from
        /// the system seed, same <see cref="StellarModel.Evolve"/>), at a fraction of the cost: no companion, planets
        /// or names. A contact companion's light is not included. Kept in step with SystemGenerator by a unit test.
        /// </summary>
        public static StarEstimate Evolved(StarRecord star, GalaxyParameters galaxy)
        {
            if (star == null) throw new ArgumentNullException(nameof(star));
            if (galaxy == null) throw new ArgumentNullException(nameof(galaxy));
            // Mirrors the first draws of SystemGenerator.Generate (StarStream = 1): age, [Fe/H], giant radius, giant luminosity.
            var d = new Draw(AddressHash.Combine(star.SystemSeed, 1UL));
            double heightLy = Math.Abs(star.Id.Sector.Z * (double)galaxy.SectorSizeLy + star.LocalMilliLyZ / 1000.0);
            double ageGyr = heightLy > 2000 ? d.Range(8, 12) : d.Range(0.1, 10);
            d.Normal(0, 0.2);
            double giantRadius = d.Range(5, 50);
            double giantLum = d.Range(10, 200);
            return FromPhysics(StellarModel.Evolve(star.MassSolar, ageGyr, giantRadius, giantLum));
        }

        /// <summary>From a generated system's star (exact values once the system exists).</summary>
        public static StarEstimate FromPhysics(StarPhysics physics)
        {
            if (physics == null) throw new ArgumentNullException(nameof(physics));
            return new StarEstimate(physics.Kind, physics.LuminositySolar, physics.TemperatureK);
        }
    }
}
