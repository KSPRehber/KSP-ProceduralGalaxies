using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface;

namespace ProceduralGalaxies.Persistence
{
    /// <summary>
    /// Which terrain rules (<see cref="SurfaceGenerator.Version"/>) a system is generated at (looks phase B2). The ground
    /// under a landed vessel must never change: a loaded system (either group) keeps its stored surfaces, and a system with vessels
    /// parked on it is generated again at the version they were parked on (<see cref="ParkedVesselStore"/>). Every other
    /// system gets the current rules.
    /// </summary>
    internal static class SurfacePins
    {
        /// <summary>The terrain version of a stored system: its surfaces' (they share one), or the current one when it has none.</summary>
        internal static int Of(MaterializedSystem sys)
        {
            int v = 0;
            if (sys?.Bodies != null)
                foreach (SlotAssignment b in sys.Bodies)
                {
                    SurfaceSpec s = b.Spec?.Appearance?.Surface;
                    if (s != null && s.Version > v) v = s.Version;
                }
            return Supported(v) ? v : SurfaceGenerator.Version;
        }

        /// <summary>The terrain version to generate <paramref name="star"/>'s system at: the stored one while a group shows it.</summary>
        internal static int For(GalaxyScenario sc, Vbid star)
        {
            if (sc == null || star == null) return SurfaceGenerator.Version;
            int group = sc.GroupShowing(star);
            if (group >= 0) return Of(sc.MaterializedIn(group));
            int? parked = sc.Parked.SurfaceVersionOf(star);
            return parked.HasValue && Supported(parked.Value) ? parked.Value : SurfaceGenerator.Version;
        }

        private static bool Supported(int v) => v >= SurfaceGenerator.MinSupportedVersion && v <= SurfaceGenerator.Version;
    }
}
