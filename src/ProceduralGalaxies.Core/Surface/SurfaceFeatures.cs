using System;

namespace ProceduralGalaxies.Core.Surface
{
    /// <summary>
    /// Large terrain features of a surface (looks phase B3, <c>docs/looks-plan.md</c>): shield volcanoes with summit
    /// calderas, impact basins with ring mountains, and canyon systems (a long trough with branches). Only the counts and
    /// base sizes are stored; <see cref="TerrainField"/> places each feature from the surface seed, so the stored inputs
    /// stay small. Version 1 surfaces have none.
    /// </summary>
    public sealed class SurfaceFeatures
    {
        /// <summary>Most features of one type on a body.</summary>
        public const int MaxCount = 6;

        public static readonly SurfaceFeatures None = new SurfaceFeatures(0, 0, 0, 0, 0, 0);

        public SurfaceFeatures(int volcanoCount, double volcanoHeightM, int basinCount, double basinDepthM, int canyonCount, double canyonDepthM)
        {
            VolcanoCount = volcanoCount;
            VolcanoHeightM = volcanoHeightM;
            BasinCount = basinCount;
            BasinDepthM = basinDepthM;
            CanyonCount = canyonCount;
            CanyonDepthM = canyonDepthM;
        }

        /// <summary>Shield volcanoes; each is 0.6–1.2 × <see cref="VolcanoHeightM"/> tall.</summary>
        public int VolcanoCount { get; }
        public double VolcanoHeightM { get; }
        /// <summary>Impact basins; each floor is 0.6–1.2 × <see cref="BasinDepthM"/> deep at its centre.</summary>
        public int BasinCount { get; }
        public double BasinDepthM { get; }
        /// <summary>Canyon systems (one main trough and 2–4 branches each); each 0.6–1.2 × <see cref="CanyonDepthM"/> deep.</summary>
        public int CanyonCount { get; }
        public double CanyonDepthM { get; }

        public bool Any => VolcanoCount > 0 || BasinCount > 0 || CanyonCount > 0;

        /// <summary>The same features with every height scaled by <paramref name="s"/> (fitting the relief under the air).</summary>
        public SurfaceFeatures Scaled(double s) =>
            Any ? new SurfaceFeatures(VolcanoCount, VolcanoHeightM * s, BasinCount, BasinDepthM * s, CanyonCount, CanyonDepthM * s) : this;

        internal bool IsValid(double maxAmplitudeM)
        {
            return Count(VolcanoCount, VolcanoHeightM) && Count(BasinCount, BasinDepthM) && Count(CanyonCount, CanyonDepthM);

            bool Count(int n, double m) => n >= 0 && n <= MaxCount && !double.IsNaN(m) && m >= 0 && m <= maxAmplitudeM && (n == 0 || m > 0);
        }

        public bool Equals(SurfaceFeatures? o) =>
            o != null && VolcanoCount == o.VolcanoCount && VolcanoHeightM.Equals(o.VolcanoHeightM) && BasinCount == o.BasinCount &&
            BasinDepthM.Equals(o.BasinDepthM) && CanyonCount == o.CanyonCount && CanyonDepthM.Equals(o.CanyonDepthM);

        public override string ToString() =>
            FormattableString.Invariant($"volcanoes {VolcanoCount} × {VolcanoHeightM:0} m, basins {BasinCount} × {BasinDepthM:0} m, canyons {CanyonCount} × {CanyonDepthM:0} m");
    }
}
