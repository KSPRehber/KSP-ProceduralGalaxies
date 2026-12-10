using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface;

namespace ProceduralGalaxies.Persistence
{
    /// <summary>
    /// Which rules a system is generated with (<see cref="SystemPin"/>): terrain (<see cref="SurfaceGenerator.Version"/>, looks
    /// phase B2) and KSP mapping (<see cref="KspMapper.Version"/>, surface features wave 0, W3). The ground under a landed vessel
    /// must never change: a loaded system (either group) keeps its stored bodies, and a system with vessels parked on it is
    /// generated again with the rules they were parked on (<see cref="ParkedVesselStore"/>). Every other system gets today's
    /// rules. A version this build cannot run (a save from a newer build) falls back to today's, part by part.
    /// </summary>
    internal static class SurfacePins
    {
        /// <summary>
        /// The rules of a stored system: its surfaces' terrain version (they share one; today's when it has none) and the mapping
        /// rules it records (<see cref="MaterializedSystem.MapperVersion"/>).
        /// </summary>
        internal static SystemPin Of(MaterializedSystem sys)
        {
            int v = 0;
            if (sys?.Bodies != null)
                foreach (SlotAssignment b in sys.Bodies)
                {
                    SurfaceSpec s = b.Spec?.Appearance?.Surface;
                    if (s != null && s.Version > v) v = s.Version;
                }
            return new SystemPin(v, sys?.MapperVersion ?? KspMapper.Version).OrCurrent();
        }

        /// <summary>The rules to generate <paramref name="star"/>'s system with: the stored ones while a group shows it.</summary>
        internal static SystemPin For(GalaxyScenario sc, Vbid star)
        {
            if (sc == null || star == null) return SystemPin.Current;
            int group = sc.GroupShowing(star);
            if (group >= 0) return Of(sc.MaterializedIn(group));
            SystemPin? parked = sc.Parked.PinOf(star);
            return parked.HasValue ? parked.Value.OrCurrent() : SystemPin.Current;
        }
    }
}
