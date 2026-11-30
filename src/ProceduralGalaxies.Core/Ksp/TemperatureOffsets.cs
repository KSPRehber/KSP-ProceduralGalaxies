using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Determinism;

namespace ProceduralGalaxies.Core.Ksp
{
    /// <summary>
    /// Builds a body's <see cref="KspTemperatureOffsets"/> from its air: thin air swings more between day and night and
    /// between equator and poles, slow rotation lengthens the day's swing, axial tilt makes seasons, and an eccentric
    /// orbit warms the body at periapsis. The curves keep the area-weighted mean at the base temperature, so the
    /// generated surface temperature stays the average, and never take the air below half of it. Amplitudes are taste,
    /// scaled from Kerbin-like values (about 20 K pole to equator, 10 K day to night).
    /// </summary>
    internal static class TemperatureOffsets
    {
        private const double KerbinPressureKPa = 101.325;
        private const double KerbinDayS = 21_600;

        public static KspTemperatureOffsets For(double baseTempK, double pressureKPa, double rotationPeriodS, bool tidallyLocked,
            double axialTiltRad, double eccentricity, double depthM)
        {
            // Contrast: 1 for Kerbin's air, larger in thin air, smaller under a thick blanket.
            double k = DetMath.Clamp(DetMath.Pow(KerbinPressureKPa / Math.Max(pressureKPa, 0.1), 0.3), 0.3, 3);
            double dayFactor = tidallyLocked ? 2 : DetMath.Clamp(DetMath.Pow(Math.Max(rotationPeriodS, 1) / KerbinDayS, 0.25), 0.7, 2);

            double latAmp = 22 * k;                               // pole-to-equator scale
            double dayAmp = 10 * k * dayFactor;                   // full-day warming
            double seasonAmp = 30 * k * Math.Abs(DetMath.Sin(axialTiltRad));
            double eccAmp = Math.Min(1, k);

            // Shapes over |latitude| 0, 30, 60, 90 degrees.
            double[] lat = { 0, 30, 60, 90 };
            double[] biasShape = { 0.40, 0.25, -0.15, -0.60 };
            double[] dayShape = { 1.0, 0.9, 0.65, 0.4 };

            // Area-weighted mean of bias + half a day (the day factor averages about 0.5), removed from the bias.
            double mean = 0, weight = 0;
            for (int d = -90; d <= 90; d += 5)
            {
                double w = DetMath.Cos(d * DetMath.Pi / 180);
                double a = Math.Abs(d);
                mean += w * (latAmp * Interp(lat, biasShape, a) + 0.5 * dayAmp * Interp(lat, dayShape, a));
                weight += w;
            }
            mean /= weight;

            double pe = 1 - eccentricity, ap = 1 + eccentricity;
            double eccLow = baseTempK * (DetMath.Sqrt(1 / ap) - 1) * eccAmp; // coldest, at apoapsis (≤ 0)
            double coldest = latAmp * biasShape[3] - mean - seasonAmp + eccLow;
            double floor = -0.5 * baseTempK;
            double s = coldest < floor ? floor / coldest : 1;      // shrink every swing if the air would get too cold
            latAmp *= s;
            dayAmp *= s;
            seasonAmp *= s;
            eccAmp *= s;
            mean *= s;

            var latitudeBias = new List<CurveKey>();
            var latitudeSunMult = new List<CurveKey>();
            var axialSunMult = new List<CurveKey>();
            double[] signed = { -90, -60, -30, 0, 30, 60, 90 };
            var biasValues = new double[signed.Length];
            var dayValues = new double[signed.Length];
            var axialValues = new double[signed.Length];
            for (int i = 0; i < signed.Length; i++)
            {
                double a = Math.Abs(signed[i]);
                biasValues[i] = latAmp * Interp(lat, biasShape, a) - mean;
                dayValues[i] = dayAmp * Interp(lat, dayShape, a);
                axialValues[i] = seasonAmp * signed[i] / 90;      // north warm when the season bias is positive
            }
            Linear(signed, biasValues, latitudeBias);
            Linear(signed, dayValues, latitudeSunMult);
            Linear(signed, axialValues, axialSunMult);

            var axialSunBias = new List<CurveKey>();
            Linear(new double[] { 0, 90, 180, 270, 360 }, new double[] { 0, 1, 0, -1, 0 }, axialSunBias);

            var altitudeSunMult = new List<CurveKey>();
            double top = Math.Max(depthM, 1);
            Linear(new[] { 0, 0.5 * top, top }, new double[] { 1, 0.5, 0 }, altitudeSunMult);

            // Equilibrium temperature ∝ r^-½; x = 0 at periapsis, 1 at apoapsis.
            var eccTimes = new double[] { 0, 0.25, 0.5, 0.75, 1 };
            var eccValues = new double[eccTimes.Length];
            for (int i = 0; i < eccTimes.Length; i++)
            {
                double r = pe + (ap - pe) * eccTimes[i];
                eccValues[i] = baseTempK * (DetMath.Sqrt(1 / r) - 1) * eccAmp;
            }
            var eccentricityBias = new List<CurveKey>();
            Linear(eccTimes, eccValues, eccentricityBias);

            return new KspTemperatureOffsets(latitudeBias, latitudeSunMult, axialSunBias, axialSunMult, altitudeSunMult, eccentricityBias);
        }

        /// <summary>Piecewise-linear interpolation over ascending <paramref name="x"/>.</summary>
        private static double Interp(double[] x, double[] y, double v)
        {
            if (v <= x[0]) return y[0];
            for (int i = 1; i < x.Length; i++)
                if (v <= x[i]) return y[i - 1] + (y[i] - y[i - 1]) * (v - x[i - 1]) / (x[i] - x[i - 1]);
            return y[y.Length - 1];
        }

        /// <summary>Keys with tangents set to the neighbouring slopes, so KSP's Hermite curve stays close to the lines.</summary>
        private static void Linear(double[] x, double[] y, List<CurveKey> into)
        {
            for (int i = 0; i < x.Length; i++)
            {
                double inSlope = i > 0 ? (y[i] - y[i - 1]) / (x[i] - x[i - 1]) : 0;
                double outSlope = i < x.Length - 1 ? (y[i + 1] - y[i]) / (x[i + 1] - x[i]) : 0;
                if (i == 0) inSlope = outSlope;
                if (i == x.Length - 1) outSlope = inSlope;
                into.Add(new CurveKey(x[i], y[i], inSlope, outSlope));
            }
        }
    }
}
