using System;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Terrain
{
    /// <summary>Which family of landforms a surface gets.</summary>
    public enum TerrainStyle
    {
        /// <summary>Airless rock: overlapping craters on rolling plains (the Mun).</summary>
        Cratered,
        /// <summary>Airless ice: craters cut by long cracks and ridges.</summary>
        IcyCratered,
        /// <summary>Rock under an atmosphere: continents and mountain ranges, worn-down craters (Duna).</summary>
        Weathered,
        /// <summary>Weathered terrain partly under a sea.</summary>
        Oceanic,
        /// <summary>Ice under an atmosphere: smooth plains, pressure ridges, few craters.</summary>
        Glacial,
        /// <summary>Hot rock: lava plains, volcanic cones with calderas, rugged highlands.</summary>
        Volcanic,
    }

    /// <summary>
    /// Surface height of one generated body, in KSP metres above its datum radius, for any direction from its centre.
    /// <para>Physics depends on this (landed vessels, terrain colliders), so it must give the same bits on every machine:
    /// it is built only from <see cref="Noise"/> and <see cref="DetMath"/>, all parameters come from the body's
    /// address hash, and the whole model is a pure function. Safe to call from any thread.</para>
    /// <para>For an <see cref="TerrainStyle.Oceanic"/> body the sea is at height 0 (KSP's ocean sits at the datum radius).</para>
    /// </summary>
    public sealed class TerrainModel
    {
        private const ulong Stream = 0x5445_5252_4149_4E00UL; // "TERRAIN"
        private const int SurveyPoints = 4096;

        private readonly ulong _seed;
        private readonly double _amp;
        private readonly double _continentFreq, _continentWeight;
        private readonly double _mountainFreq, _mountainWeight, _mountainCoverage;
        private readonly double _detailWeight;
        private readonly CraterLayer[] _craters;
        private readonly CraterLayer? _volcanoes;
        private readonly double _offset;

        private TerrainModel(ulong seed, TerrainStyle style, double radiusM, double seaFraction)
        {
            _seed = seed;
            Style = style;
            RadiusM = radiusM;
            var d = new Draw(AddressHash.Combine(seed, 1));
            double ampRoll = d.Range(0.8, 1.25);
            double freqRoll = d.Range(0.8, 1.3);
            double mountainRoll = d.Range(0.7, 1.3);
            double coverageRoll = d.Range(-0.15, 0.15);
            double craterRoll = d.Range(0.6, 1.4);

            // Relief grows more slowly than radius, so small bodies are relatively rougher (Gilly vs Kerbin).
            // Kerbin-sized (600 km): ~7 km; Mun-sized (200 km): ~3.8 km; 15 km rock: ~0.8 km (UNVERIFIED feel).
            _amp = 2.5 * DetMath.Pow(radiusM, 0.6) * ampRoll;

            // continent frequency and weight, mountain frequency and weight, mountain coverage, fine detail (UNVERIFIED look)
            (double cf, double cw, double mf, double mw, double coverage, double detail) p;
            switch (style)
            {
                case TerrainStyle.Cratered:
                    p = (1.4, 0.35, 3.0, 0.15, 0.2, 0.06);
                    _craters = Layers(craterRoll, 1.0, 1.0);
                    break;
                case TerrainStyle.IcyCratered:
                    p = (1.2, 0.2, 5.0, 0.3, 0.6, 0.05);
                    _craters = Layers(craterRoll * 0.6, 0.8, 0.8);
                    break;
                case TerrainStyle.Weathered:
                case TerrainStyle.Oceanic:
                    p = (1.1, 0.6, 2.5, 0.55, 0.35, 0.08);
                    _craters = Layers(craterRoll * 0.15, 0.35, 0.5);
                    break;
                case TerrainStyle.Glacial:
                    p = (1.0, 0.3, 4.0, 0.25, 0.4, 0.04);
                    _craters = Layers(craterRoll * 0.1, 0.3, 0.4);
                    break;
                default: // Volcanic
                    p = (1.3, 0.4, 3.5, 0.35, 0.45, 0.08);
                    _craters = Layers(craterRoll * 0.25, 0.6, 0.6);
                    _volcanoes = new CraterLayer(0.35, 0.7, 0.18, 0.4, 1, 0, true);
                    break;
            }
            _continentFreq = p.cf * freqRoll;
            _continentWeight = p.cw;
            _mountainFreq = p.mf * freqRoll;
            _mountainWeight = p.mw * mountainRoll;
            _mountainCoverage = DetMath.Clamp(p.coverage + coverageRoll, 0.05, 0.9);
            _detailWeight = p.detail;

            // Survey the sphere once: height range for PQS bounds, and the sea offset for ocean worlds.
            var heights = new double[SurveyPoints];
            for (int i = 0; i < SurveyPoints; i++)
            {
                var (x, y, z) = Fibonacci(i, SurveyPoints);
                heights[i] = Raw(x, y, z);
            }
            Array.Sort(heights);
            _offset = style == TerrainStyle.Oceanic ? -heights[(int)(DetMath.Clamp(seaFraction, 0.05, 0.95) * (SurveyPoints - 1))] : 0;
            SeaFraction = style == TerrainStyle.Oceanic ? seaFraction : 0;
            ColorLowM = heights[SurveyPoints / 50] + _offset;
            ColorHighM = heights[SurveyPoints - 1 - SurveyPoints / 50] + _offset;
            // Sampled extremes widened by what the survey can miss between its points: one crater floor below
            // (a crater is at most 0.6 × amplitude deep) and one rim, or one volcano, above.
            MinHeightM = heights[0] + _offset - 0.75 * _amp;
            MaxHeightM = heights[SurveyPoints - 1] + _offset + (style == TerrainStyle.Volcanic ? 1.1 : 0.3) * _amp;
        }

        public TerrainStyle Style { get; }
        public double RadiusM { get; }
        /// <summary>Fraction of the surface below sea level; 0 without a sea.</summary>
        public double SeaFraction { get; }
        public bool HasOcean => Style == TerrainStyle.Oceanic;
        /// <summary>Conservative height range, metres, for PQS bounds and texture normalisation.</summary>
        public double MinHeightM { get; }
        public double MaxHeightM { get; }
        /// <summary>2nd and 98th percentile heights: the range colour ramps span, so a few deep craters do not flatten them.</summary>
        public double ColorLowM { get; }
        public double ColorHighM { get; }
        /// <summary>Typical relief scale, metres.</summary>
        public double AmplitudeM => _amp;

        /// <summary>
        /// The terrain for a generated planet or moon at its KSP radius, or null for bodies without a solid surface.
        /// </summary>
        public static TerrainModel? For(BodyData body, double kspRadiusM)
        {
            if (body == null) throw new ArgumentNullException(nameof(body));
            if (!body.HasSolidSurface) return null;
            return Create(body.Id, StyleOf(body), kspRadiusM);
        }

        /// <summary>
        /// The same terrain from what a save stores (the body's address, style and KSP radius), without the generator.
        /// </summary>
        public static TerrainModel Create(Vbid id, TerrainStyle style, double kspRadiusM)
        {
            if (id == null) throw new ArgumentNullException(nameof(id));
            if (!(kspRadiusM > 0)) throw new ArgumentOutOfRangeException(nameof(kspRadiusM));
            ulong seed = BodySeed(id);
            var d = new Draw(AddressHash.Combine(seed, 2));
            double seaRoll = d.Range(0.35, 0.8);
            return new TerrainModel(seed, style, kspRadiusM, seaRoll);
        }

        /// <summary>Surface pressure from which a body counts as having air (weathering, frost caps).</summary>
        public const double AirPressureKPa = 5;

        public static TerrainStyle StyleOf(BodyData body)
        {
            double pressure = body.Atmosphere?.SurfacePressureKPa ?? 0;
            bool air = pressure >= AirPressureKPa;
            return body.Kind switch
            {
                BodyKind.Lava => TerrainStyle.Volcanic,
                BodyKind.Ocean => TerrainStyle.Oceanic,
                BodyKind.Ice or BodyKind.IcyMoon => air ? TerrainStyle.Glacial : TerrainStyle.IcyCratered,
                _ => air ? TerrainStyle.Weathered : TerrainStyle.Cratered,
            };
        }

        /// <summary>Height in metres above the datum radius for a unit direction from the body's centre (body-fixed axes).</summary>
        public double Height(double x, double y, double z) => Raw(x, y, z) + _offset;

        private double Raw(double x, double y, double z)
        {
            double cf = _continentFreq;
            double h = _continentWeight * Noise.Fbm(_seed + 11, x * cf, y * cf, z * cf, 6);

            // Mountains only where a low-frequency mask is high, so ranges cluster instead of covering everything.
            double mask = Noise.Fbm(_seed + 23, x * 0.8, y * 0.8, z * 0.8, 3) * 0.5 + 0.5;
            double t = (mask - (1 - _mountainCoverage)) / 0.15;
            if (t > 0)
            {
                double m = t >= 1 ? 1 : t * t * (3 - 2 * t);
                double mf = _mountainFreq;
                h += m * _mountainWeight * Noise.Ridged(_seed + 37, x * mf, y * mf, z * mf, 5);
            }

            h += _detailWeight * Noise.Fbm(_seed + 53, x * 24, y * 24, z * 24, 3);
            h *= _amp;

            for (int i = 0; i < _craters.Length; i++) h += _craters[i].Sample(_seed + 101 + (ulong)i * 17, x, y, z, RadiusM, _amp);
            if (_volcanoes != null) h += _volcanoes.Sample(_seed + 997, x, y, z, RadiusM, _amp);
            return h;
        }

        private static CraterLayer[] Layers(double density, double depthScale, double rimScale)
        {
            // Cell size on the unit sphere, crater chance per cell, radius as a fraction of the cell (UNVERIFIED look).
            return new[]
            {
                new CraterLayer(0.30, 0.40 * density, 0.2, 0.35, depthScale, rimScale, false),
                new CraterLayer(0.12, 0.36 * density, 0.12, 0.35, depthScale, rimScale, false),
                new CraterLayer(0.05, 0.28 * density, 0.12, 0.35, depthScale, rimScale, false),
                new CraterLayer(0.02, 0.20 * density, 0.12, 0.3, depthScale * 0.7, rimScale, false),
            };
        }

        /// <summary>Points spread evenly over the unit sphere (golden-angle spiral).</summary>
        public static (double x, double y, double z) Fibonacci(int i, int n)
        {
            double z = 1 - (2.0 * i + 1) / n;
            double r = DetMath.Sqrt(Math.Max(0, 1 - z * z));
            double a = i * 2.399963229728653; // golden angle
            return (r * DetMath.Cos(a), r * DetMath.Sin(a), z);
        }

        public static ulong BodySeed(Vbid id)
        {
            ulong h = Stream;
            foreach (char c in id.ToString()) h = AddressHash.Combine(h, (ulong)c);
            return h;
        }

        /// <summary>
        /// One scale of craters (or volcanic cones). Space is cut into cubic cells; each cell may hold one feature
        /// whose centre is a jittered point in the cell pushed onto the sphere. A sample looks at the 27 cells around it.
        /// <para>No seams: a feature's centre moves at most <see cref="Shell"/> cells when pushed onto the sphere, and it
        /// reaches at most 0.7 cells, so any feature that touches a point started less than one cell away on every
        /// axis and sits in one of the 27 cells searched. Without both limits the terrain would jump at cell borders.</para>
        /// </summary>
        private sealed class CraterLayer
        {
            private readonly double _cell, _chance, _rMin, _rMax, _depth, _rim;
            private readonly bool _cone;
            private const double Shell = 0.25;

            public CraterLayer(double cell, double chance, double rMin, double rMax, double depthScale, double rimScale, bool cone)
            {
                _cell = cell;
                _chance = chance;
                _rMin = rMin;
                _rMax = rMax;
                _depth = depthScale;
                _rim = rimScale;
                _cone = cone;
                if ((cone ? rMax : 2 * rMax) > 0.7 + 1e-12) throw new ArgumentOutOfRangeException(nameof(rMax), "A feature may reach at most 0.7 cells.");
            }

            public double Sample(ulong seed, double x, double y, double z, double bodyRadiusM, double amp)
            {
                if (_chance <= 0) return 0;
                double inv = 1 / _cell;
                long cx = (long)DetMath.Floor(x * inv), cy = (long)DetMath.Floor(y * inv), cz = (long)DetMath.Floor(z * inv);
                double total = 0;
                for (long i = cx - 1; i <= cx + 1; i++)
                    for (long j = cy - 1; j <= cy + 1; j++)
                        for (long k = cz - 1; k <= cz + 1; k++)
                        {
                            ulong h = Noise.Hash(seed, i, j, k);
                            if (Noise.Unit(h) >= _chance) continue;
                            ulong h1 = AddressHash.Combine(h, 1), h2 = AddressHash.Combine(h, 2), h3 = AddressHash.Combine(h, 3), h4 = AddressHash.Combine(h, 4);
                            double px = (i + Noise.Unit(h1)) * _cell, py = (j + Noise.Unit(h2)) * _cell, pz = (k + Noise.Unit(h3)) * _cell;
                            double len = DetMath.Sqrt(px * px + py * py + pz * pz);
                            // Only cells whose point is near the surface hold a feature (see the class note on seams).
                            if (len < 1 - Shell * _cell || len > 1 + Shell * _cell) continue;
                            px /= len; py /= len; pz /= len;
                            double radius = _cell * (_rMin + (_rMax - _rMin) * Noise.Unit(h4));
                            double ddx = x - px, ddy = y - py, ddz = z - pz;
                            double dist2 = ddx * ddx + ddy * ddy + ddz * ddz;
                            double reach = _cone ? radius : 2 * radius;
                            if (dist2 >= reach * reach) continue;
                            double dd = DetMath.Sqrt(dist2) / radius;
                            // Depth follows crater size (a tenth of the diameter, shallower than real simple craters so
                            // they stay drivable), capped by the body's relief so large basins stay plausible.
                            double depth = Math.Min(0.2 * radius * bodyRadiusM, 0.6 * amp) * _depth;
                            total += _cone ? Cone(dd, depth) : Bowl(dd, depth, _rim);
                        }
                return total;
            }

            /// <summary>Bowl with a raised rim: −depth at the centre, +rim at the edge, fading out by twice the radius.</summary>
            private static double Bowl(double d, double depth, double rimScale)
            {
                double rim = 0.25 * depth * rimScale;
                if (d < 1)
                {
                    double d2 = d * d;
                    return depth * (d2 - 1) + rim * d2 * d2;
                }
                double t = d - 1; // 0..1
                double s = t * t * (3 - 2 * t);
                return rim * (1 - s);
            }

            /// <summary>Shield volcano: a broad cone with a summit caldera.</summary>
            private static double Cone(double d, double height)
            {
                double u = 1 - d;
                double cone = 1.6 * height * u * u;
                double caldera = d < 0.12 ? -0.5 * height * (1 - d / 0.12) : 0;
                return cone + caldera;
            }
        }
    }
}
