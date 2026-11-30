using ProceduralGalaxies.Core.Ksp;

namespace ProceduralGalaxies.Pool
{
    /// <summary>
    /// Applies a KSP-unit body spec to a pool slot's live CelestialBody, or hides it.
    /// Implemented by <c>BodyReskinner</c>. Call only from the main thread, during a quiet point
    /// (Tracking Station, no vessel orbiting or near the slot): docs/research/01-body-creation.md §5.2.
    /// </summary>
    public interface IBodyReskinner
    {
        /// <summary>Shows <paramref name="spec"/> in the slot: physical values, orbit, SOI/Hill, atmosphere, PQS, scaled mesh, map caches.</summary>
        void Apply(PoolSlot slot, KspBodySpec spec);

        /// <summary>Hides the slot (research 01 §5.3: SOI and Hill 0, removed from parent's orbitingBodies, targets and map, inactive).</summary>
        void Park(PoolSlot slot);
    }
}
