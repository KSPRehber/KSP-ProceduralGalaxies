using System.Globalization;
using ProceduralGalaxies.Core.Surface;

namespace ProceduralGalaxies.Core.Ksp
{
    /// <summary>
    /// The rules a system is generated with: its terrain (<see cref="SurfaceGenerator.Version"/>) and its KSP mapping
    /// (<see cref="KspMapper.Version"/>). The ground under a parked vessel must never move, so a system with vessels parked on
    /// it is generated again with the pin it had when they were parked (the plugin's <c>SurfacePins</c>; save node
    /// <c>PARKED/SYSTEM</c>, values <c>surfaceVersion</c> and <c>mapperVersion</c>), and a stored system records the mapping
    /// rules it was mapped with (<c>MATERIALIZED</c>, value <c>mapperVersion</c>). Surface features plan, wave 0, W3.
    /// </summary>
    public readonly struct SystemPin
    {
        /// <summary>
        /// The mapping rules of a record saved before mapper versions were (surface features wave 0): version 5, which every
        /// system had been mapped with since the looks phase. Older rules are gone (<see cref="KspMapper.MinSupportedVersion"/>).
        /// </summary>
        public const int UnrecordedMapperVersion = 5;

        public SystemPin(int surfaceVersion, int mapperVersion)
        {
            SurfaceVersion = surfaceVersion;
            MapperVersion = mapperVersion;
        }

        /// <summary>The terrain rules (<see cref="SurfaceGenerator.Version"/>).</summary>
        public int SurfaceVersion { get; }

        /// <summary>The mapping rules (<see cref="KspMapper.Version"/>).</summary>
        public int MapperVersion { get; }

        /// <summary>Today's rules: what a system without parked vessels is generated with.</summary>
        public static SystemPin Current => new SystemPin(SurfaceGenerator.Version, KspMapper.Version);

        /// <summary>True when this build can generate with both versions.</summary>
        public bool IsSupported => SupportsSurface(SurfaceVersion) && KspMapper.Supports(MapperVersion);

        /// <summary>
        /// Each version this build cannot run (a save from a newer build, a damaged value) replaced by today's; a supported one
        /// is kept.
        /// </summary>
        public SystemPin OrCurrent() => new SystemPin(
            SupportsSurface(SurfaceVersion) ? SurfaceVersion : SurfaceGenerator.Version,
            KspMapper.Supports(MapperVersion) ? MapperVersion : KspMapper.Version);

        /// <summary>
        /// A saved <c>mapperVersion</c> value: its number, or <see cref="UnrecordedMapperVersion"/> when the record has none or it
        /// does not parse. An unsupported number is returned as it is (<see cref="OrCurrent"/> decides at use).
        /// </summary>
        public static int ReadMapperVersion(string? saved) =>
            int.TryParse(saved, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : UnrecordedMapperVersion;

        /// <summary>A mapper with surfaces and looks that generates at this pin (throws when <see cref="IsSupported"/> is false).</summary>
        public KspMapper Mapper(ScaleProfile scale, PoolLimits pool) =>
            new KspMapper(scale, pool, appearance: true, surfaceVersion: SurfaceVersion, mapperVersion: MapperVersion);

        public override string ToString() =>
            "surface " + SurfaceVersion.ToString(CultureInfo.InvariantCulture) + ", mapper " + MapperVersion.ToString(CultureInfo.InvariantCulture);

        private static bool SupportsSurface(int v) => v >= SurfaceGenerator.MinSupportedVersion && v <= SurfaceGenerator.Version;
    }
}
