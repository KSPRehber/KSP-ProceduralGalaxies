using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.Core.Sky
{
    /// <summary>
    /// Tuning of the far-tier bake. Immutable. Resolutions are sizes; everything else is a taste or model value
    /// (UNVERIFIED in game) and feeds <see cref="FarSkyKey.SettingsDigest"/>.
    /// </summary>
    public sealed class FarSkySettings
    {
        public FarSkySettings(
            int faceResolution = 2048,
            int diffuseResolution = 256,
            double diffuseGain = 8.0,
            double pointLimitMagnitude = 10.0,
            double dustMagPerKly = 0.3,
            double dustScaleHeightFraction = 0.4,
            double dustScaleLengthFraction = 1.5,
            double dustArmPower = 2.0,
            double dustPatchiness = 0.9,
            double dustPatchScaleLy = 1500,
            double cloudSearchRadiusLy = 3000,
            int planeGridSize = 768,
            int maxPointCandidates = 12_000_000,
            bool includeDiffuse = true,
            bool includePoints = true,
            bool dither = true,
            int maxDegreeOfParallelism = -1)
        {
            if (faceResolution < 8 || faceResolution > 4096 || (faceResolution & (faceResolution - 1)) != 0)
                throw new ArgumentOutOfRangeException(nameof(faceResolution), "A power of two from 8 to 4096.");
            if (diffuseResolution < 2 || diffuseResolution > faceResolution) throw new ArgumentOutOfRangeException(nameof(diffuseResolution));
            if (!(diffuseGain >= 0) || double.IsInfinity(diffuseGain)) throw new ArgumentOutOfRangeException(nameof(diffuseGain));
            if (double.IsNaN(pointLimitMagnitude) || double.IsPositiveInfinity(pointLimitMagnitude)) throw new ArgumentOutOfRangeException(nameof(pointLimitMagnitude));
            if (!(dustMagPerKly >= 0) || double.IsInfinity(dustMagPerKly)) throw new ArgumentOutOfRangeException(nameof(dustMagPerKly));
            if (!(dustScaleHeightFraction > 0) || !(dustScaleLengthFraction > 0)) throw new ArgumentOutOfRangeException(nameof(dustScaleHeightFraction));
            if (!(dustArmPower >= 0) || !(dustPatchiness >= 0) || !(dustPatchScaleLy > 0)) throw new ArgumentOutOfRangeException(nameof(dustPatchiness));
            if (!(cloudSearchRadiusLy >= 0)) throw new ArgumentOutOfRangeException(nameof(cloudSearchRadiusLy));
            if (planeGridSize < 16 || planeGridSize > 4096) throw new ArgumentOutOfRangeException(nameof(planeGridSize));
            if (maxPointCandidates < 1000) throw new ArgumentOutOfRangeException(nameof(maxPointCandidates));
            if (maxDegreeOfParallelism == 0 || maxDegreeOfParallelism < -1) throw new ArgumentOutOfRangeException(nameof(maxDegreeOfParallelism));
            FaceResolution = faceResolution;
            DiffuseResolution = diffuseResolution;
            DiffuseGain = diffuseGain;
            PointLimitMagnitude = pointLimitMagnitude;
            DustMagPerKly = dustMagPerKly;
            DustScaleHeightFraction = dustScaleHeightFraction;
            DustScaleLengthFraction = dustScaleLengthFraction;
            DustArmPower = dustArmPower;
            DustPatchiness = dustPatchiness;
            DustPatchScaleLy = dustPatchScaleLy;
            CloudSearchRadiusLy = cloudSearchRadiusLy;
            PlaneGridSize = planeGridSize;
            MaxPointCandidates = maxPointCandidates;
            IncludeDiffuse = includeDiffuse;
            IncludePoints = includePoints;
            Dither = dither;
            MaxDegreeOfParallelism = maxDegreeOfParallelism;
        }

        public static FarSkySettings Default { get; } = new FarSkySettings();

        /// <summary>Texels across one face of the output (a power of two). 2048² BC1 with mips: 2.8 MB per face.</summary>
        public int FaceResolution { get; }

        /// <summary>Cells across one face for the smooth light, which is integrated at the cell corners and upsampled.</summary>
        public int DiffuseResolution { get; }

        /// <summary>Taste: multiplies the diffuse light only (1 = the same exposure as the stars).</summary>
        public double DiffuseGain { get; }

        /// <summary>
        /// Stars brighter than this apparent magnitude (before dust) are baked as points; fainter ones are part of the
        /// diffuse light. <see cref="double.NegativeInfinity"/> puts all light into the diffuse term. Lowered in dense
        /// regions by <see cref="MaxPointCandidates"/> (<see cref="FarSkyStats.PointLimitMagnitude"/> reports the value used).
        /// Points fainter than about 10.5 sink into the band and BC1's 5-bit channels.
        /// </summary>
        public double PointLimitMagnitude { get; }

        /// <summary>V extinction per 1000 ly in the galactic plane at home's galactocentric radius, before arm and patch modulation.</summary>
        public double DustMagPerKly { get; }

        /// <summary>Dust scale height as a fraction of the star disc's.</summary>
        public double DustScaleHeightFraction { get; }

        /// <summary>Dust scale length as a fraction of the star disc's.</summary>
        public double DustScaleLengthFraction { get; }

        /// <summary>Dust follows the spiral-arm density factor raised to this power (0: no arm structure).</summary>
        public double DustArmPower { get; }

        /// <summary>Taste: depth of the seeded dust patches (0: smooth dust).</summary>
        public double DustPatchiness { get; }

        /// <summary>Taste: size of one dust patch, ly.</summary>
        public double DustPatchScaleLy { get; }

        /// <summary>How far the dark-cloud hook is asked to look, ly.</summary>
        public double CloudSearchRadiusLy { get; }

        /// <summary>Cells across the galaxy of the per-seed plane grid (star density and dust at z = 0).</summary>
        public int PlaneGridSize { get; }

        /// <summary>
        /// Work cap: when more candidate stars than this are expected (dense regions toward the core), the point limit is
        /// lowered and their light goes into the diffuse term. Home expects about 10 million at the defaults (about a
        /// third become points, 28 bytes each).
        /// </summary>
        public int MaxPointCandidates { get; }

        public bool IncludeDiffuse { get; }

        /// <summary>False leaves the point stars out entirely (a debug view: their light is not moved to the diffuse term).</summary>
        public bool IncludePoints { get; }

        /// <summary>Hash-based ±½ LSB dither before 8-bit quantisation, against banding in the dark band edges.</summary>
        public bool Dither { get; }

        /// <summary>Worker threads per stage; −1 uses every core.</summary>
        public int MaxDegreeOfParallelism { get; }

        /// <summary>A digest of every value that changes the bake.</summary>
        public ulong Digest()
        {
            ulong h = 0x4641_5253_4B59_0001UL; // "FARSKY"
            h = AddressHash.Combine(h, (ulong)FaceResolution);
            h = AddressHash.Combine(h, (ulong)DiffuseResolution);
            foreach (double v in new[]
                     {
                         DiffuseGain, PointLimitMagnitude, DustMagPerKly, DustScaleHeightFraction, DustScaleLengthFraction,
                         DustArmPower, DustPatchiness, DustPatchScaleLy, CloudSearchRadiusLy,
                     })
                h = AddressHash.Combine(h, BitConverter.DoubleToInt64Bits(v));
            h = AddressHash.Combine(h, (ulong)PlaneGridSize);
            h = AddressHash.Combine(h, (ulong)MaxPointCandidates);
            h = AddressHash.Combine(h, (IncludeDiffuse ? 1UL : 0) | (IncludePoints ? 2UL : 0) | (Dither ? 4UL : 0));
            return h;
        }

        /// <summary>A digest of the values the per-seed model grid depends on.</summary>
        internal ulong ModelDigest()
        {
            ulong h = 0x4641_5253_4B59_0002UL;
            foreach (double v in new[] { DustMagPerKly, DustScaleHeightFraction, DustScaleLengthFraction, DustArmPower, DustPatchiness, DustPatchScaleLy })
                h = AddressHash.Combine(h, BitConverter.DoubleToInt64Bits(v));
            return AddressHash.Combine(h, (ulong)PlaneGridSize);
        }
    }

    /// <summary>An absorbing cloud (dark nebula) for the far tier: a soft sphere seen as a screen at its centre's distance.</summary>
    public readonly struct FarSkyCloud
    {
        public FarSkyCloud(GalaxyPosition centre, double radiusLy, double opacity)
        {
            if (!(radiusLy > 0)) throw new ArgumentOutOfRangeException(nameof(radiusLy));
            if (!(opacity >= 0 && opacity <= 1)) throw new ArgumentOutOfRangeException(nameof(opacity));
            Centre = centre;
            RadiusLy = radiusLy;
            Opacity = opacity;
        }

        public GalaxyPosition Centre { get; }
        public double RadiusLy { get; }

        /// <summary>Fraction of the V light behind the cloud's centre that it blocks, 0–1 (<c>DeepSkyObject.Opacity</c>).</summary>
        public double Opacity { get; }
    }

    /// <summary>
    /// Hook for dark-nebula opacity. Implemented outside the far tier (for example over a deep-sky query); called once
    /// per bake on the bake's worker thread, so it must be thread-safe.
    /// </summary>
    public interface IFarSkyClouds
    {
        /// <summary>Bump when the clouds an implementation returns change; it feeds the cache key.</summary>
        int Version { get; }

        /// <summary>Absorbing clouds whose centres lie within <paramref name="radiusLy"/> of <paramref name="viewer"/>.</summary>
        IReadOnlyList<FarSkyCloud> CloudsNear(GalaxyPosition viewer, double radiusLy);
    }

    /// <summary>Input of <see cref="FarSkyBaker"/>. Immutable.</summary>
    public sealed class FarSkyRequest
    {
        public FarSkyRequest(ulong seed, GalaxyParameters galaxy, GalaxyPosition viewer, SkyRotation rotation, double resolveRadiusLy,
            SpriteMapping sprites, FarSkySettings? settings = null, IFarSkyClouds? clouds = null)
        {
            if (!(resolveRadiusLy >= 0) || double.IsInfinity(resolveRadiusLy)) throw new ArgumentOutOfRangeException(nameof(resolveRadiusLy));
            Seed = seed;
            Galaxy = galaxy ?? throw new ArgumentNullException(nameof(galaxy));
            Viewer = viewer;
            Rotation = rotation;
            ResolveRadiusLy = resolveRadiusLy;
            Sprites = sprites ?? throw new ArgumentNullException(nameof(sprites));
            Settings = settings ?? FarSkySettings.Default;
            Clouds = clouds;
            Key = FarSkyKey.For(this);
        }

        public ulong Seed { get; }
        public GalaxyParameters Galaxy { get; }

        /// <summary>Where the sky is seen from: the current system. The bake is exact for this point.</summary>
        public GalaxyPosition Viewer { get; }

        /// <summary><c>R_sys</c> (<see cref="SkyFrame.ForSystem"/>). <see cref="SkyRotation.Identity"/> bakes in swizzled galactic axes.</summary>
        public SkyRotation Rotation { get; }

        /// <summary>Stars brighter than the sprite limit within this distance are the near tier's; the far tier leaves them out.</summary>
        public double ResolveRadiusLy { get; }

        /// <summary>The near tier's sprite mapping: its limit and its energy curve (<see cref="SkyExposure.SpriteEnergy"/>).</summary>
        public SpriteMapping Sprites { get; }

        public FarSkySettings Settings { get; }
        public IFarSkyClouds? Clouds { get; }
        public FarSkyKey Key { get; }
    }

    /// <summary>
    /// Identifies a bake for the plugin's cache: seed, density, the bake cell holding the viewer (about 512 ly, a block
    /// of whole sectors), the system rotation, the face resolution, <see cref="BakerVersion"/>, and a digest of
    /// everything else that shapes the bake (the other galaxy parameters, resolve radius, sprite mapping, settings, the
    /// cloud hook's version). A bake is exact for its own viewer. Viewers in the same cell see nearly the same far
    /// sky (the band changes over thousands of light-years, and the baked stars are anchored in galactic space), so a
    /// bake may be reused within its cell when systems share a rotation, e.g. bakes made with
    /// <see cref="SkyRotation.Identity"/> drawn on quads that the plugin rotates by <c>R_sys</c>.
    /// </summary>
    public readonly struct FarSkyKey : IEquatable<FarSkyKey>
    {
        /// <summary>Bump when the baker's output changes for the same inputs.</summary>
        public const int BakerVersion = 1;

        /// <summary>Target edge of a bake cell, ly; the cell is the nearest whole number of sectors.</summary>
        public const int BakeCellLy = 512;

        public FarSkyKey(ulong seed, int densityPerMille, CellCoord cell, SkyRotation rotation, int faceResolution, int version, ulong settingsDigest)
        {
            Seed = seed;
            DensityPerMille = densityPerMille;
            Cell = cell;
            Rotation = rotation;
            FaceResolution = faceResolution;
            Version = version;
            SettingsDigest = settingsDigest;
        }

        public ulong Seed { get; }
        public int DensityPerMille { get; }
        public CellCoord Cell { get; }
        public SkyRotation Rotation { get; }
        public int FaceResolution { get; }
        public int Version { get; }
        public ulong SettingsDigest { get; }

        /// <summary>Sectors along one edge of a bake cell.</summary>
        public static int SectorsPerCell(GalaxyParameters galaxy) =>
            Math.Max(1, (int)Math.Round((double)BakeCellLy / (galaxy ?? throw new ArgumentNullException(nameof(galaxy))).SectorSizeLy));

        /// <summary>The bake cell holding a position.</summary>
        public static CellCoord CellOf(GalaxyPosition position, GalaxyParameters galaxy)
        {
            int n = SectorsPerCell(galaxy);
            SectorCoord s = position.Sector;
            return new CellCoord(CloudGrid.FloorDiv(s.X, n), CloudGrid.FloorDiv(s.Y, n), CloudGrid.FloorDiv(s.Z, n));
        }

        /// <summary>The centre of a bake cell (a viewer for a bake meant to be shared exactly).</summary>
        public static GalaxyPosition CentreOf(CellCoord cell, GalaxyParameters galaxy)
        {
            int n = SectorsPerCell(galaxy);
            double h = n * (double)galaxy.SectorSizeLy / 2;
            return new GalaxyPosition(new SectorCoord(cell.X * n, cell.Y * n, cell.Z * n), 0, 0, 0).Offset(h, h, h, galaxy);
        }

        internal static FarSkyKey For(FarSkyRequest r)
        {
            GalaxyParameters p = r.Galaxy;
            ulong h = 0x4641_5253_4B59_0003UL;
            foreach (long v in new long[]
                     {
                         p.SectorSizeLy, p.DiscScaleLengthLy, p.DiscScaleHeightLy, p.CentralDensityMicroPerLy3, p.MaxRadiusLy, p.MaxStarsPerSector,
                         p.ArmCount, p.ArmPitchDeciDeg, p.ArmContrastPerMille, p.ArmWidthMilliRad, p.ArmStartRadiusLy, p.BulgeRadiusLy,
                     })
                h = AddressHash.Combine(h, v);
            h = AddressHash.Combine(h, BitConverter.DoubleToInt64Bits(r.ResolveRadiusLy));
            SpriteMapping s = r.Sprites;
            foreach (double v in new[] { s.LimitingMagnitude, s.FadeMagnitudes, s.SaturationMagnitude, s.MinSizePx, s.MaxSizePx })
                h = AddressHash.Combine(h, BitConverter.DoubleToInt64Bits(v));
            h = AddressHash.Combine(h, r.Settings.Digest());
            h = AddressHash.Combine(h, r.Clouds == null ? 0UL : 0x1_0000_0000UL | (uint)r.Clouds.Version);
            return new FarSkyKey(r.Seed, p.DensityPerMille, CellOf(r.Viewer, p), r.Rotation, r.Settings.FaceResolution, BakerVersion, h);
        }

        /// <summary>A file-name-safe text form: <c>farsky1-SEED-DENSITY-X.Y.Z-ROTATION-RES-DIGEST</c> (hex).</summary>
        public override string ToString()
        {
            ulong rot = AddressHash.Combine(AddressHash.Combine(AddressHash.Combine(AddressHash.Combine(0x524F54UL,
                BitConverter.DoubleToInt64Bits(Rotation.X)), BitConverter.DoubleToInt64Bits(Rotation.Y)),
                BitConverter.DoubleToInt64Bits(Rotation.Z)), BitConverter.DoubleToInt64Bits(Rotation.W));
            return string.Format(CultureInfo.InvariantCulture, "farsky{0}-{1:X16}-{2}-{3}.{4}.{5}-{6:X16}-{7}-{8:X16}", Version, Seed, DensityPerMille,
                Cell.X, Cell.Y, Cell.Z, rot, FaceResolution, SettingsDigest);
        }

        public bool Equals(FarSkyKey o) =>
            Seed == o.Seed && DensityPerMille == o.DensityPerMille && Cell == o.Cell && Rotation.Equals(o.Rotation) &&
            FaceResolution == o.FaceResolution && Version == o.Version && SettingsDigest == o.SettingsDigest;

        public override bool Equals(object? obj) => obj is FarSkyKey k && Equals(k);

        public override int GetHashCode()
        {
            unchecked
            {
                ulong h = AddressHash.Combine(Seed, SettingsDigest);
                h = AddressHash.Combine(h, Cell.X);
                h = AddressHash.Combine(h, Cell.Y);
                h = AddressHash.Combine(h, Cell.Z);
                return (int)h ^ (int)(h >> 32) ^ Rotation.GetHashCode() ^ FaceResolution ^ DensityPerMille * 31;
            }
        }

        public static bool operator ==(FarSkyKey a, FarSkyKey b) => a.Equals(b);
        public static bool operator !=(FarSkyKey a, FarSkyKey b) => !a.Equals(b);
    }
}
