using System;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface.State
{
    /// <summary>
    /// What <see cref="SurfaceGenerator.Generate"/> may read besides the body and its KSP mapping (plan SFD2): the generated
    /// system the body belongs to, and through it the planet state. <c>KspMapper.Map</c> makes one per system and hands it
    /// to every body it maps, so the galaxy map's <c>MapWorker</c>, loads and every tool get the same state.
    /// <para>It holds the generated <see cref="StarSystemData"/> only, never the mapper's lists or pool limits, so nothing
    /// read through it can depend on the pool. The state is computed on first use and kept: surface versions 1-4 never ask
    /// for it, so mapping at those versions costs one small object per system and changes nothing.</para>
    /// <para>Not thread-safe: one mapping call owns it.</para>
    /// </summary>
    public sealed class SurfaceContext
    {
        private SystemState? _state;

        public SurfaceContext(StarSystemData system) => System = system ?? throw new ArgumentNullException(nameof(system));

        /// <summary>The generated system (real units, every body, in id order).</summary>
        public StarSystemData System { get; }

        /// <summary>True once the state has been computed (tests: versions 1-4 never compute it).</summary>
        public bool StateComputed => _state != null;

        /// <summary>The state of every body of the system for terrain rules <paramref name="surfaceVersion"/>, computed once.</summary>
        public SystemState StateFor(int surfaceVersion)
        {
            if (_state == null || _state.SurfaceVersion != surfaceVersion) _state = SystemState.Compute(System, surfaceVersion);
            return _state;
        }

        /// <summary>The state of body <paramref name="id"/>, or null when the system holds no such body.</summary>
        public PlanetState? StateOf(Vbid id, int surfaceVersion) => StateFor(surfaceVersion).For(id);
    }
}
