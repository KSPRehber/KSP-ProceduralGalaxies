using System;

namespace ProceduralGalaxies.Core.Surface
{
    /// <summary>
    /// The landforms of looks phase B6 (<c>docs/looks-plan.md</c>), as flags: which ones <see cref="SurfaceGenerator"/> may
    /// place on a body. Terrain version 3 places dune seas, rayed craters and lava lakes, version 4 all six
    /// (<see cref="SurfaceGenerator.LandformsAt"/>); earlier versions none.
    /// </summary>
    [Flags]
    public enum LandformKinds
    {
        None = 0,
        /// <summary>Fields of large crescent (barchan) or linear dunes in low basins, aligned to the prevailing wind.</summary>
        DuneSeas = 1 << 0,
        /// <summary>Flat-topped plateaus with terraced cliff walls and talus aprons, a few large mesas and scattered buttes.</summary>
        Mesas = 1 << 1,
        /// <summary>Long graben: two fault scarps, a flat lower floor, uplifted shoulders, in offset segments.</summary>
        RiftValleys = 1 << 2,
        /// <summary>Fresh craters with bright ejecta rays, raised rims, central peaks and secondary craterlet chains.</summary>
        RayedCraters = 1 << 3,
        /// <summary>Icy bodies: parallel fractures with raised flanks, vent pits and fan-shaped deposits.</summary>
        FrostVents = 1 << 4,
        /// <summary>Flat glowing lava lakes in some volcano calderas.</summary>
        LavaLakes = 1 << 5,
        All = DuneSeas | Mesas | RiftValleys | RayedCraters | FrostVents | LavaLakes,
    }

    /// <summary>
    /// Landforms of a surface (looks phase B6). Like <see cref="SurfaceFeatures"/>, only counts and base sizes are stored;
    /// <see cref="TerrainField"/> places each landform from the surface seed (streams 21–28, and 50–51 for the detail of
    /// mesas, rifts and vent fields).
    /// <see cref="None"/> leaves the terrain exactly as it was without them.
    /// </summary>
    public sealed class SurfaceLandforms
    {
        /// <summary>Most landforms of one type on a body.</summary>
        public const int MaxCount = 4;

        public static readonly SurfaceLandforms None = new SurfaceLandforms(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, false, 0, 0);

        public SurfaceLandforms(int duneFieldCount, double duneHeightM, int mesaFieldCount, double mesaHeightM, int riftCount, double riftDepthM,
            int rayCraterCount, double rayCraterRadiusM, double rayCraterDepthM, int ventFieldCount, double ventDepthM, bool ventDarkFans,
            int lavaLakeCount, double lavaLakeFill)
        {
            DuneFieldCount = duneFieldCount;
            DuneHeightM = duneHeightM;
            MesaFieldCount = mesaFieldCount;
            MesaHeightM = mesaHeightM;
            RiftCount = riftCount;
            RiftDepthM = riftDepthM;
            RayCraterCount = rayCraterCount;
            RayCraterRadiusM = rayCraterRadiusM;
            RayCraterDepthM = rayCraterDepthM;
            VentFieldCount = ventFieldCount;
            VentDepthM = ventDepthM;
            VentDarkFans = ventDarkFans;
            LavaLakeCount = lavaLakeCount;
            LavaLakeFill = lavaLakeFill;
        }

        /// <summary>Dune seas (ergs); each erg's dunes are 0.7–1.3 × <see cref="DuneHeightM"/> tall at their crests.</summary>
        public int DuneFieldCount { get; }
        public double DuneHeightM { get; }
        /// <summary>Mesa fields; each field's plateaus stand 0.7–1.3 × <see cref="MesaHeightM"/> above the plain.</summary>
        public int MesaFieldCount { get; }
        public double MesaHeightM { get; }
        /// <summary>Rift valleys; each floor is 0.7–1.2 × <see cref="RiftDepthM"/> below the surroundings.</summary>
        public int RiftCount { get; }
        public double RiftDepthM { get; }
        /// <summary>Fresh rayed craters; each is 0.45–1 × <see cref="RayCraterRadiusM"/> in radius, as deep in proportion.</summary>
        public int RayCraterCount { get; }
        public double RayCraterRadiusM { get; }
        /// <summary>Floor depth of a crater of <see cref="RayCraterRadiusM"/>, below its pre-impact surface.</summary>
        public double RayCraterDepthM { get; }
        /// <summary>Vent fields (parallel fractures with vents); each fracture trough is about <see cref="VentDepthM"/> deep.</summary>
        public int VentFieldCount { get; }
        public double VentDepthM { get; }
        /// <summary>True where the air blows the vents' plumes into dark fans (Triton); false for bright fallout (Enceladus).</summary>
        public bool VentDarkFans { get; }
        /// <summary>Volcano calderas holding a lava lake (at most the volcano count).</summary>
        public int LavaLakeCount { get; }
        /// <summary>How far up the caldera wall the lava stands, as a share of the caldera depth (0–1).</summary>
        public double LavaLakeFill { get; }

        public bool Any => DuneFieldCount > 0 || MesaFieldCount > 0 || RiftCount > 0 || RayCraterCount > 0 || VentFieldCount > 0 || LavaLakeCount > 0;

        /// <summary>The kinds present.</summary>
        public LandformKinds Kinds =>
            (DuneFieldCount > 0 ? LandformKinds.DuneSeas : 0) | (MesaFieldCount > 0 ? LandformKinds.Mesas : 0) |
            (RiftCount > 0 ? LandformKinds.RiftValleys : 0) | (RayCraterCount > 0 ? LandformKinds.RayedCraters : 0) |
            (VentFieldCount > 0 ? LandformKinds.FrostVents : 0) | (LavaLakeCount > 0 ? LandformKinds.LavaLakes : 0);

        /// <summary>The same landforms with every height scaled by <paramref name="s"/> (fitting the relief under the air).</summary>
        public SurfaceLandforms Scaled(double s) =>
            Any
                ? new SurfaceLandforms(DuneFieldCount, DuneHeightM * s, MesaFieldCount, MesaHeightM * s, RiftCount, RiftDepthM * s, RayCraterCount,
                    RayCraterRadiusM, RayCraterDepthM * s, VentFieldCount, VentDepthM * s, VentDarkFans, LavaLakeCount, LavaLakeFill)
                : this;

        internal bool IsValid(double maxAmplitudeM)
        {
            return Count(DuneFieldCount, DuneHeightM) && Count(MesaFieldCount, MesaHeightM) && Count(RiftCount, RiftDepthM) &&
                   Count(RayCraterCount, RayCraterDepthM) && Count(VentFieldCount, VentDepthM) &&
                   Size(RayCraterRadiusM, RayCraterCount) && LavaLakeCount >= 0 && LavaLakeCount <= MaxCount &&
                   !double.IsNaN(LavaLakeFill) && LavaLakeFill >= 0 && LavaLakeFill < 1 && (LavaLakeCount == 0 || LavaLakeFill > 0);

            bool Count(int n, double m) => n >= 0 && n <= MaxCount && !double.IsNaN(m) && m >= 0 && m <= maxAmplitudeM && (n == 0 || m > 0);
            bool Size(double m, int n) => !double.IsNaN(m) && m >= 0 && m <= 1e6 && (n == 0 || m >= 100);
        }

        public bool Equals(SurfaceLandforms? o) =>
            o != null && DuneFieldCount == o.DuneFieldCount && DuneHeightM.Equals(o.DuneHeightM) && MesaFieldCount == o.MesaFieldCount &&
            MesaHeightM.Equals(o.MesaHeightM) && RiftCount == o.RiftCount && RiftDepthM.Equals(o.RiftDepthM) && RayCraterCount == o.RayCraterCount &&
            RayCraterRadiusM.Equals(o.RayCraterRadiusM) && RayCraterDepthM.Equals(o.RayCraterDepthM) && VentFieldCount == o.VentFieldCount &&
            VentDepthM.Equals(o.VentDepthM) && VentDarkFans == o.VentDarkFans && LavaLakeCount == o.LavaLakeCount && LavaLakeFill.Equals(o.LavaLakeFill);

        public override string ToString() =>
            FormattableString.Invariant(
                $"dune seas {DuneFieldCount} × {DuneHeightM:0} m, mesa fields {MesaFieldCount} × {MesaHeightM:0} m, rifts {RiftCount} × {RiftDepthM:0} m, ") +
            FormattableString.Invariant(
                $"rayed craters {RayCraterCount} × r {RayCraterRadiusM / 1000:0.#} km {RayCraterDepthM:0} m deep, vent fields {VentFieldCount} × {VentDepthM:0} m") +
            (VentFieldCount > 0 ? (VentDarkFans ? " (dark fans)" : " (bright fans)") : "") +
            FormattableString.Invariant($", lava lakes {LavaLakeCount} (fill {LavaLakeFill:0.00})");
    }
}
