using System;

namespace ProceduralGalaxies.Core.Surface
{
    /// <summary>
    /// The planet-fixed texture coordinate the ground shader tiles its detail textures on (research 24 §2.3, looks
    /// phase B5). Pure maths: the plugin writes it per vertex when a quad is built, and the tests check its seams here.
    /// <para><b>Why.</b> Stock terrain shaders sample their detail textures at the planet-relative vertex position, stored
    /// as float. A float near radius R steps by R·2⁻²³ to R·2⁻²⁴: 6 cm at 600 km, 25 cm at 3 000 km. A texture that
    /// tiles every metre or two is then sampled on a visible staircase.</para>
    /// <para><b>How.</b> Every tiling period the shader uses divides a period P (<see cref="PeriodFor"/>). Each quad
    /// subtracts a whole number of periods from its vertices, chosen from its own origin:
    /// <c>w = wrap(origin, P) + local</c> per axis, where <c>wrap(o, P) = o − floor(o / P)·P</c> lies in [0, P) and
    /// <c>local</c> is the vertex's quad-local offset (the PQS mesh's own vertex). Computed in double, stored as float.
    /// The vertex at planet position X then gets <c>w = X − k·P</c> with an integer k per axis and per quad: two quads that
    /// share an edge give it coordinates that differ by whole periods, which no texture of period P/2ⁿ can see. The values
    /// stay within [−h, P + h) for a quad of half-size h, so near the camera (max-level quads under 2 km across) they
    /// are under about 4 km and a float holds them to a quarter of a millimetre.</para>
    /// <para><b>Limits.</b> The tiling the shader picks by camera distance (<see cref="TileAt"/>) must stop growing at
    /// <see cref="ScaleSteps"/>, where the tile equals P; a larger tile would show the quad seams. Far quads are large, so
    /// their local offsets (and float steps) are large too, but their tiling is coarse and the detail has faded there.
    /// The coordinate is planet-fixed: it turns with the planet and needs no per-frame work.</para>
    /// </summary>
    public static class WrappedCoords
    {
        /// <summary>
        /// Doublings from the finest tile to the period: tiles <c>tile·2^k</c> for k = 0…<see cref="ScaleSteps"/>. With a
        /// 2 m finest tile the last step is a 2 km tile, which the shader reaches about 10 km away, where the ground detail
        /// has long faded to neutral.
        /// </summary>
        public const int ScaleSteps = 10;

        /// <summary>
        /// The wrap period P for a body whose finest detail tile is <paramref name="tileM"/> metres: <c>tile·2^ScaleSteps</c>.
        /// Every tile <see cref="TileAt"/> gives divides it exactly (a power-of-two multiple, exact in floating point).
        /// </summary>
        public static double PeriodFor(double tileM)
        {
            if (!(tileM > 0) || double.IsInfinity(tileM)) throw new ArgumentOutOfRangeException(nameof(tileM));
            return tileM * (1 << ScaleSteps);
        }

        /// <summary>The tile at scale step <paramref name="step"/> (0 = finest, <see cref="ScaleSteps"/> = the period).</summary>
        public static double TileAt(double tileM, int step)
        {
            if (step < 0 || step > ScaleSteps) throw new ArgumentOutOfRangeException(nameof(step));
            return tileM * (1 << step);
        }

        /// <summary>
        /// One axis of a quad origin (planet-relative, metres) wrapped into [0, <paramref name="periodM"/>):
        /// <c>o − floor(o / P)·P</c>. The plugin computes it once per quad, in double.
        /// </summary>
        public static double Wrap(double originM, double periodM)
        {
            double w = originM - Math.Floor(originM / periodM) * periodM;
            // The division can round across an integer, leaving w a hair below 0 or at P.
            if (w < 0) w += periodM;
            if (w >= periodM) w -= periodM;
            return w;
        }

        /// <summary>
        /// The coordinate of one vertex on one axis, as the mesh stores it: the quad's wrapped origin plus the vertex's
        /// quad-local offset, added in double and rounded once to float.
        /// </summary>
        public static float Vertex(double wrappedOriginM, double localM) => (float)(wrappedOriginM + localM);

        /// <summary>
        /// The whole periods one quad subtracts on one axis: <c>floor(o / P)</c>, the k of <c>w = X − k·P</c>. Two quads'
        /// coordinates for one point differ by (k₁ − k₂)·P.
        /// </summary>
        public static double PeriodsRemoved(double originM, double periodM) => (originM - Wrap(originM, periodM)) / periodM;

        /// <summary>
        /// Largest |coordinate| a quad with half-size <paramref name="quadHalfSizeM"/> (largest |local offset|) can carry:
        /// <c>P + h</c>.
        /// </summary>
        public static double MaxMagnitude(double periodM, double quadHalfSizeM) => periodM + quadHalfSizeM;

        /// <summary>
        /// Worst rounding error of a stored coordinate of magnitude below <paramref name="magnitudeM"/>: half the float step
        /// just under the next power of two p, whose step is p·2⁻²⁴ (float has a 24-bit significand).
        /// </summary>
        public static double FloatError(double magnitudeM)
        {
            double p = 1;
            while (p <= magnitudeM) p *= 2;
            return p / (1 << 24) * 0.5;
        }
    }
}
