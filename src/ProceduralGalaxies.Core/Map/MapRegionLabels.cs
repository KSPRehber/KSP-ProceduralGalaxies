// Map labels are display data, not seeded generation, and nothing here is golden. DetMath keeps them identical on every
// platform all the same.
using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.Core.Map
{
    /// <summary>
    /// Names for the whole-galaxy view (docs/p5-plan.md step 6): the core at the centre and each spiral arm on its crest, in
    /// the galactic plane (z = 0). Deterministic, pure and thread-safe.
    /// </summary>
    public static class MapRegionLabels
    {
        /// <summary>Outer arm labels sit this far out, as a fraction of <see cref="GalaxyParameters.MaxRadiusLy"/>.</summary>
        public const double OuterRadiusFraction = 0.55;

        /// <summary>Inner arm labels sit this far out, as a fraction of <see cref="GalaxyParameters.MaxRadiusLy"/>.</summary>
        public const double InnerRadiusFraction = 0.3;

        /// <summary>An inner arm label is left out when it would land this close to another label, light-years.</summary>
        public const double MinSeparationLy = 8000;

        /// <summary>
        /// The core's name (<see cref="RegionMap.Classify(double, double, double)"/> at the centre, e.g. "Kerdun Core"), then
        /// one label per arm on its crest at <see cref="OuterRadiusFraction"/> of the radius, then a second per arm at
        /// <see cref="InnerRadiusFraction"/> where it lands at least <see cref="MinSeparationLy"/> from every earlier label.
        /// Arm labels read as the region map names the arm there ("Velas Arm"). On the crest of arm j the arm phase
        /// θ − ln(R / ArmStartRadius) / tan(pitch) equals 2πj / ArmCount, so <see cref="SpiralArms.Nearest"/> gives arm j with
        /// offset 0. A radius outside the arms (inside <see cref="GalaxyParameters.ArmStartRadiusLy"/> or in the outer rim
        /// beyond 0.85 of the radius) moves to the middle of the arms' span, or the arm labels are left out when there is no
        /// span. <paramref name="regions"/> must be built with the same <paramref name="parameters"/>.
        /// </summary>
        public static IReadOnlyList<MapLabel> Build(RegionMap regions, GalaxyParameters parameters)
        {
            if (regions == null) throw new ArgumentNullException(nameof(regions));
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            var labels = new List<MapLabel>();
            var points = new List<(double x, double y)>();

            GalacticRegion core = regions.Classify(0, 0, 0);
            labels.Add(new MapLabel(core.Name, At(0, 0, parameters), MapLabelKind.Core));
            points.Add((0, 0));

            int count = parameters.ArmCount;
            double start = parameters.ArmStartRadiusLy, rim = 0.85 * parameters.MaxRadiusLy;
            if (count == 0 || !(rim > start)) return labels;
            double outer = Inside(OuterRadiusFraction * parameters.MaxRadiusLy, start, rim);
            double pitch = parameters.ArmPitchDeciDeg / 10.0 * DetMath.Pi / 180;
            double invTanPitch = DetMath.Cos(pitch) / DetMath.Sin(pitch);

            for (int arm = 0; arm < count; arm++)
            {
                var (x, y) = Crest(arm, outer, count, parameters, invTanPitch);
                labels.Add(new MapLabel(ArmText(regions, arm, x, y), At(x, y, parameters), MapLabelKind.Arm));
                points.Add((x, y));
            }

            double inner = InnerRadiusFraction * parameters.MaxRadiusLy;
            if (!(inner > start && inner < rim)) return labels;
            for (int arm = 0; arm < count; arm++)
            {
                var (x, y) = Crest(arm, inner, count, parameters, invTanPitch);
                bool clear = true;
                foreach (var (px, py) in points)
                {
                    double dx = x - px, dy = y - py;
                    if (dx * dx + dy * dy < MinSeparationLy * MinSeparationLy)
                    {
                        clear = false;
                        break;
                    }
                }
                if (!clear) continue;
                labels.Add(new MapLabel(ArmText(regions, arm, x, y), At(x, y, parameters), MapLabelKind.Arm));
                points.Add((x, y));
            }
            return labels;
        }

        /// <summary>Galactocentric (x, y) of arm <paramref name="arm"/>'s crest at radius <paramref name="radiusLy"/>, light-years.</summary>
        public static (double x, double y) Crest(int arm, double radiusLy, GalaxyParameters parameters)
        {
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            if (arm < 0 || arm >= parameters.ArmCount) throw new ArgumentOutOfRangeException(nameof(arm));
            if (!(radiusLy > 0)) throw new ArgumentOutOfRangeException(nameof(radiusLy));
            double pitch = parameters.ArmPitchDeciDeg / 10.0 * DetMath.Pi / 180;
            return Crest(arm, radiusLy, parameters.ArmCount, parameters, DetMath.Cos(pitch) / DetMath.Sin(pitch));
        }

        private static (double x, double y) Crest(int arm, double r, int count, GalaxyParameters p, double invTanPitch)
        {
            // SpiralArms.Nearest: phase = θ − ln(R / R0) / tan(pitch), and arm j's centre line is phase = 2πj / count.
            double theta = arm * (DetMath.TwoPi / count) + DetMath.Log(r / p.ArmStartRadiusLy) * invTanPitch;
            return (r * DetMath.Cos(theta), r * DetMath.Sin(theta));
        }

        private static string ArmText(RegionMap regions, int arm, double x, double y)
        {
            GalacticRegion here = regions.Classify(x, y, 0);
            return here.Kind == RegionKind.Arm && here.ArmIndex == arm ? here.Name : regions.ArmName(arm) + " Arm";
        }

        private static double Inside(double r, double start, double rim) => r > start && r < rim ? r : (start + rim) / 2;

        /// <summary>A galactocentric point in the plane (the centre is the corner of sector (0, 0, 0)).</summary>
        private static GalaxyPosition At(double x, double y, GalaxyParameters p) =>
            new GalaxyPosition(new SectorCoord(0, 0, 0), 0, 0, 0).Offset(x, y, 0, p);
    }
}
