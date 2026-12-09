using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Astro;

namespace ProceduralGalaxies.Core.Ksp
{
    /// <summary>
    /// Which body lights a mapped system (docs/deep-sky-plan.md DS12). Normally the primary star. When the primary gives
    /// no light (a black hole) and an orbiting companion star was mapped, the companion is the light: the galactic
    /// centre's S2. Light from a companion next to a shining primary is not handled (no binary lighting yet). Data for
    /// the plugin's <c>ActiveStar</c> and <c>StarLight</c>; pure and thread-safe.
    /// </summary>
    public static class SystemLight
    {
        /// <summary>The body whose light the system's scenes use, or null when no star in it shines.</summary>
        public static KspBodySpec? Source(MaterializeSpec spec)
        {
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            return Source(spec.Bodies);
        }

        /// <summary>As <see cref="Source(MaterializeSpec)"/>, for the bodies of a system as stored (a slot group's specs).</summary>
        public static KspBodySpec? Source(IEnumerable<KspBodySpec> bodies)
        {
            if (bodies == null) throw new ArgumentNullException(nameof(bodies));
            KspBodySpec? primary = null, companion = null;
            foreach (KspBodySpec b in bodies)
            {
                if (b.Role == KspBodyRole.Star) primary = b;
                else if (b.Role == KspBodyRole.CompanionStar) companion = b;
            }
            if (Shines(primary)) return primary;
            return Shines(companion) ? companion : null;
        }

        /// <summary>True when the companion, not the primary, is the system's light.</summary>
        public static bool FromCompanion(MaterializeSpec spec) => Source(spec)?.Role == KspBodyRole.CompanionStar;

        /// <summary>
        /// Light from <paramref name="star"/> at <paramref name="distanceM"/> (KSP metres) as a fraction of the sunlight at
        /// Kerbin (the Sun's luminosity at Kerbin's distance under the same scale profile).
        /// </summary>
        public static double RelativeToKerbin(KspBodySpec star, ScaleProfile profile, double distanceM)
        {
            if (star?.Star == null) throw new ArgumentException("Not a star.", nameof(star));
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            if (!(distanceM > 0)) throw new ArgumentOutOfRangeException(nameof(distanceM));
            double sunW = Units.SolarLuminosity * profile.OrbitScale * profile.OrbitScale;
            double r = KspMapper.ReferenceDistanceM / distanceM;
            return star.Star.LuminosityW / sunW * r * r;
        }

        private static bool Shines(KspBodySpec? b) => b?.Star != null && b.Star.LuminosityW > 0;
    }
}
