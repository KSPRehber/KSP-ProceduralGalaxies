using ProceduralGalaxies.Core.Determinism;

namespace ProceduralGalaxies.Core.Generation
{
    /// <summary>
    /// Logarithmic spiral arm geometry (research 10 §2.2): arm j's centre line is θ = ln(R/R0)/tan φ + 2πj/m.
    /// Shared by the density model and the region map so the map labels match where stars actually are.
    /// All math is <see cref="DetMath"/>, so the result is identical on every platform.
    /// </summary>
    public sealed class SpiralArms
    {
        private readonly GalaxyParameters _p;
        private readonly double _invTanPitch;
        private readonly double _sigma;
        private readonly double _period;
        private readonly double _meanProfile;

        public SpiralArms(GalaxyParameters parameters)
        {
            _p = parameters;
            double pitch = parameters.ArmPitchDeciDeg / 10.0 * DetMath.Pi / 180;
            _invTanPitch = DetMath.Cos(pitch) / DetMath.Sin(pitch);
            _sigma = parameters.ArmWidthMilliRad / 1000.0;
            _period = parameters.ArmCount > 0 ? DetMath.TwoPi / parameters.ArmCount : DetMath.TwoPi;
            // Mean of the Gaussian profile over one arm period, so arms move stars around without adding any.
            _meanProfile = parameters.ArmCount > 0 ? _sigma * DetMath.Sqrt(DetMath.TwoPi) / _period : 0;
        }

        public int Count => _p.ArmCount;

        /// <summary>
        /// Nearest arm to a point in the galactic plane, and the signed angular offset from its centre line
        /// in (−period/2, period/2]. Positive offsets lie ahead of the arm in the direction of increasing θ.
        /// </summary>
        public (int arm, double offsetRad) Nearest(double xLy, double yLy)
        {
            if (_p.ArmCount == 0) return (-1, DetMath.Pi);
            double r = DetMath.Sqrt(xLy * xLy + yLy * yLy);
            if (r < 1) r = 1;
            double theta = DetMath.Atan2(yLy, xLy);
            double phase = theta - DetMath.Log(r / _p.ArmStartRadiusLy) * _invTanPitch;
            // Reduce the phase into [0, 2π) then find the arm whose centre is closest.
            double turns = DetMath.Floor(phase / DetMath.TwoPi);
            phase -= turns * DetMath.TwoPi;
            double k = DetMath.Floor(phase / _period + 0.5);
            double offset = phase - k * _period;
            int arm = (int)k % _p.ArmCount;
            return (arm, offset);
        }

        /// <summary>
        /// Density multiplier at a point: 1 + A·(g − ḡ), where g is the Gaussian arm profile and ḡ its ring average.
        /// Fades in over 3000 ly past <see cref="GalaxyParameters.ArmStartRadiusLy"/>; never below 0.1.
        /// </summary>
        public double DensityFactor(double xLy, double yLy)
        {
            if (_p.ArmCount == 0 || _p.ArmContrastPerMille == 0) return 1;
            double r = DetMath.Sqrt(xLy * xLy + yLy * yLy);
            double fade = DetMath.Clamp((r - _p.ArmStartRadiusLy) / 3000, 0, 1);
            if (fade == 0) return 1;
            var (_, offset) = Nearest(xLy, yLy);
            double g = DetMath.Exp(-offset * offset / (2 * _sigma * _sigma));
            double factor = 1 + fade * (_p.ArmContrastPerMille / 1000.0) * (g - _meanProfile);
            return factor < 0.1 ? 0.1 : factor;
        }

        /// <summary>True when the point is within 1.2 σ of an arm's centre line (what the map calls "in the arm").</summary>
        public bool IsInArm(double offsetRad) => offsetRad * offsetRad < 1.44 * _sigma * _sigma;
    }
}
