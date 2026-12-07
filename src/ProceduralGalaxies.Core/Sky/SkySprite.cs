// Sky sprites are display code, not seeded generation: docs/determinism.md does not apply, and nothing here is golden.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.DeepSky;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;

namespace ProceduralGalaxies.Core.Sky
{
    /// <summary>How a sky sprite is drawn.</summary>
    public enum SkySpriteBlend
    {
        /// <summary>Adds light (emission and reflection nebulae, clusters, remnants): <c>Blend One One</c>.</summary>
        Additive = 0,
        /// <summary>
        /// Blocks light (dark nebulae): multiplies what is behind it by its transmission (<c>Blend Zero SrcColor</c> with the
        /// transmission as output). Drawn after the far tier and before the additive sprites and stars, which Core dims
        /// itself when they lie behind the cloud.
        /// </summary>
        Absorb = 1,
    }

    /// <summary>
    /// The radial profile every sky sprite uses, so the shader and Core agree on how much light a sprite adds or blocks.
    /// <para><c>r</c> is the angle from the sprite's centre divided by its angular radius. The shape is
    /// <c>s(r) = (1 − r²)²</c> inside the disc and 0 outside: 1 at the centre, smooth at the edge, mean 1/3 over the disc.
    /// An additive sprite's linear pixel value is <c>colour × intensity × s(r) / (1/3)</c>, so its mean over the disc is
    /// the intensity. An absorbing sprite's transmission is <c>1 − opacity × s(r)</c>.</para>
    /// <para>On the quad (see <see cref="SkySpriteMesh"/>), <c>r = atan(|corner| · tan θ) / θ</c>; for small sprites
    /// <c>r ≈ |corner|</c>. Areas are small-angle: a disc of angular radius θ covers <c>π tan² θ</c> sr.</para>
    /// </summary>
    public static class SkySpriteProfile
    {
        /// <summary>Mean of <see cref="Shape"/> over the disc.</summary>
        public const double MeanShape = 1.0 / 3;

        public static double Shape(double r)
        {
            if (double.IsNaN(r)) return 0;
            double r2 = r * r;
            if (!(r2 < 1)) return 0;
            double u = 1 - r2;
            return u * u;
        }

        /// <summary>Linear pixel value (per unit of colour) of an additive sprite of mean <paramref name="intensity"/> at <paramref name="r"/>.</summary>
        public static double EmitterPixel(double intensity, double r) => intensity * Shape(r) / MeanShape;

        /// <summary>Fraction of the light behind an absorbing sprite that passes at <paramref name="r"/>.</summary>
        public static double AbsorberTransmission(double opacity, double r) => 1 - opacity * Shape(r);

        /// <summary>The normalised radius <c>r</c> at quad corner coordinates (the shader's formula).</summary>
        public static double RadiusAtCorner(double cornerX, double cornerY, double angularRadiusRad)
        {
            if (!(angularRadiusRad > 0)) throw new ArgumentOutOfRangeException(nameof(angularRadiusRad));
            return Math.Atan(Math.Sqrt(cornerX * cornerX + cornerY * cornerY) * Math.Tan(angularRadiusRad)) / angularRadiusRad;
        }
    }

    /// <summary>
    /// A nebula or cluster as seen from one viewpoint: direction, angular size and brightness on the sky's one exposure
    /// scale (<see cref="SkyExposure"/>). Immutable.
    /// </summary>
    public sealed class SkySprite
    {
        internal SkySprite(DeepSkyObject source, Double3 direction, double distanceLy, double trueAngularRadiusRad,
            double angularRadiusRad, bool viewerInside, double magnitude, double energy, double surfaceBrightness, double transmission,
            double intensity, float linearR, float linearG, float linearB)
        {
            Source = source;
            Direction = direction;
            DistanceLy = distanceLy;
            TrueAngularRadiusRad = trueAngularRadiusRad;
            AngularRadiusRad = angularRadiusRad;
            ViewerInside = viewerInside;
            Magnitude = magnitude;
            Energy = energy;
            SurfaceBrightness = surfaceBrightness;
            Transmission = transmission;
            Intensity = intensity;
            LinearR = linearR;
            LinearG = linearG;
            LinearB = linearB;
        }

        public DeepSkyObject Source { get; }
        public DeepSkyKind Kind => Source.Kind;
        public SkySpriteBlend Blend => Source.Kind == DeepSkyKind.DarkNebula ? SkySpriteBlend.Absorb : SkySpriteBlend.Additive;

        /// <summary>Unit vector from the viewpoint to the centre, galactic axes.</summary>
        public Double3 Direction { get; }
        public double DistanceLy { get; }

        /// <summary><c>atan(R / d)</c>; π/2 at the centre.</summary>
        public double TrueAngularRadiusRad { get; }

        /// <summary>
        /// The drawn angular radius: the true one, clamped to the options' maximum (the viewer is close or inside) and, for
        /// additive sprites, raised to the minimum (a distant object keeps its total light on a small disc).
        /// </summary>
        public double AngularRadiusRad { get; }

        /// <summary>The viewpoint lies inside the object (distance ≤ radius).</summary>
        public bool ViewerInside { get; }

        /// <summary>Integrated apparent V magnitude (+∞ for dark nebulae).</summary>
        public double Magnitude { get; }

        /// <summary>Total light in full-white pixels: <c>SkyExposure.PointEnergy(Magnitude)</c>. Before extinction.</summary>
        public double Energy { get; }

        /// <summary>
        /// Mean energy per steradian over the true disc, <c>Energy / (π tan² θ)</c>. It does not depend on distance, so it
        /// stays finite up close and inside.
        /// </summary>
        public double SurfaceBrightness { get; }

        /// <summary>The fraction of the sprite's light that dark nebulae in front of it let through (1 for none).</summary>
        public double Transmission { get; }

        /// <summary>
        /// Additive sprites: the mean linear pixel value over the drawn disc,
        /// <c>SkyExposure.RadianceToPixel(SurfaceBrightness) × Transmission</c>, raised when the disc was enlarged to the
        /// minimum so the total stays <c>Energy × Transmission</c>. Absorbing sprites: 0.
        /// </summary>
        public double Intensity { get; }

        /// <summary>Peak blocked fraction of an absorbing sprite (the dark nebula's opacity); 0 for additive sprites.</summary>
        public double Opacity => Blend == SkySpriteBlend.Absorb ? Source.Opacity : 0;

        /// <summary>The object's colour in linear light (largest channel 1 for light; the dust colour for dark nebulae).</summary>
        public float LinearR { get; }
        public float LinearG { get; }
        public float LinearB { get; }

        /// <summary>Total drawn light in full-white pixels (<c>Energy × Transmission</c> unless clamped to the maximum size).</summary>
        public double DrawnEnergy => Intensity * Math.PI * Square(Math.Tan(AngularRadiusRad)) / SkyExposure.ReferencePixelSolidAngle;

        internal SkySprite WithTransmission(double transmission) => new SkySprite(Source, Direction, DistanceLy, TrueAngularRadiusRad,
            AngularRadiusRad, ViewerInside, Magnitude, Energy, SurfaceBrightness, transmission, Intensity / Transmission * transmission,
            LinearR, LinearG, LinearB);

        private static double Square(double x) => x * x;
    }

    /// <summary>Options for <see cref="SkySpriteBuilder"/>. Immutable.</summary>
    public sealed class SkySpriteOptions
    {
        public SkySpriteOptions(double radiusLy = 1024, bool includeGlobularClusters = true, double minAngularRadiusPx = 1,
            double maxAngularRadiusDeg = 60, double minIntensity = 1.0 / 1024, int maxAdditive = 2048, int maxAbsorbing = 512)
        {
            if (!(radiusLy >= 0) || double.IsInfinity(radiusLy)) throw new ArgumentOutOfRangeException(nameof(radiusLy));
            if (!(minAngularRadiusPx > 0)) throw new ArgumentOutOfRangeException(nameof(minAngularRadiusPx));
            if (!(maxAngularRadiusDeg > 0 && maxAngularRadiusDeg < 80)) throw new ArgumentOutOfRangeException(nameof(maxAngularRadiusDeg));
            if (!(minAngularRadiusPx * SkyExposure.ReferencePixelRadians < maxAngularRadiusDeg * Math.PI / 180))
                throw new ArgumentOutOfRangeException(nameof(minAngularRadiusPx));
            if (!(minIntensity >= 0)) throw new ArgumentOutOfRangeException(nameof(minIntensity));
            if (maxAdditive < 0) throw new ArgumentOutOfRangeException(nameof(maxAdditive));
            if (maxAbsorbing < 0) throw new ArgumentOutOfRangeException(nameof(maxAbsorbing));
            RadiusLy = radiusLy;
            IncludeGlobularClusters = includeGlobularClusters;
            MinAngularRadiusPx = minAngularRadiusPx;
            MaxAngularRadiusDeg = maxAngularRadiusDeg;
            MinIntensity = minIntensity;
            MaxAdditive = maxAdditive;
            MaxAbsorbing = maxAbsorbing;
        }

        /// <summary>
        /// Objects with any part within this distance are drawn (globular clusters at any distance). Their centres can lie
        /// up to <see cref="DeepSkyGenerator.MaxRadiusLy"/> further out, so sectors are scanned to that margin.
        /// </summary>
        public double RadiusLy { get; }

        /// <summary>Adds the galaxy's globular clusters (about 150, any distance) to the field objects.</summary>
        public bool IncludeGlobularClusters { get; }

        /// <summary>
        /// Smallest drawn angular radius, in reference pixels (<see cref="SkyExposure.ReferencePixelRadians"/>). Smaller
        /// additive objects are drawn at this size with the same total light; smaller dark nebulae are dropped.
        /// </summary>
        public double MinAngularRadiusPx { get; }

        /// <summary>
        /// Largest drawn angular radius. The quad lies on the plane tangent to the sky at the centre, so it must stay well
        /// below 90°; at 60° its corners reach √7 ≈ 2.65 sky radii, inside the galaxy camera's far plane (20) for a sky
        /// radius of 4 (research 18 §3.5, §7.2). Closer and surrounding objects keep their surface brightness.
        /// </summary>
        public double MaxAngularRadiusDeg { get; }

        public double MinAngularRadiusRad => MinAngularRadiusPx * SkyExposure.ReferencePixelRadians;
        public double MaxAngularRadiusRad => MaxAngularRadiusDeg * Math.PI / 180;

        /// <summary>Additive sprites whose mean linear pixel value (after extinction) is below this are dropped.</summary>
        public double MinIntensity { get; }

        /// <summary>At most this many additive sprites, the brightest (most drawn light) first.</summary>
        public int MaxAdditive { get; }

        /// <summary>At most this many absorbing sprites, the nearest first.</summary>
        public int MaxAbsorbing { get; }

        public static SkySpriteOptions Default { get; } = new SkySpriteOptions();
    }

    /// <summary>
    /// The sky sprites of one viewpoint: absorbing sprites first (nearest first), then additive ones (brightest first).
    /// Also answers how much dust lies in front of a point (<see cref="Transmission"/>), which <see cref="SkyStarPacker"/>
    /// uses to dim stars behind dark nebulae. Immutable and thread-safe.
    /// </summary>
    public sealed class SkySpriteSet
    {
        private readonly double[] _absDir;   // xyz per absorber, galactic
        private readonly double[] _absDist;
        private readonly double[] _absCos;   // cos of the drawn angular radius
        private readonly double[] _absTheta;
        private readonly double[] _absOpacity;

        internal SkySpriteSet(GalaxyPosition origin, SpriteMapping exposure, SkySprite[] sprites, int absorbing, int sectorsScanned,
            int objectsConsidered)
        {
            Origin = origin;
            Exposure = exposure;
            Sprites = sprites;
            AbsorberCount = absorbing;
            SectorsScanned = sectorsScanned;
            ObjectsConsidered = objectsConsidered;
            _absDir = new double[3 * absorbing];
            _absDist = new double[absorbing];
            _absCos = new double[absorbing];
            _absTheta = new double[absorbing];
            _absOpacity = new double[absorbing];
            for (int k = 0; k < absorbing; k++)
            {
                SkySprite a = sprites[k];
                _absDir[3 * k] = a.Direction.X;
                _absDir[3 * k + 1] = a.Direction.Y;
                _absDir[3 * k + 2] = a.Direction.Z;
                _absDist[k] = a.DistanceLy;
                _absTheta[k] = a.AngularRadiusRad;
                _absCos[k] = Math.Cos(a.AngularRadiusRad);
                _absOpacity[k] = a.Opacity;
            }
        }

        public GalaxyPosition Origin { get; }

        /// <summary>The sprite mapping whose exposure the intensities use (the stars' mapping).</summary>
        public SpriteMapping Exposure { get; }

        /// <summary>Absorbing sprites (indices 0 … AbsorberCount − 1), then additive ones.</summary>
        public IReadOnlyList<SkySprite> Sprites { get; }

        public int AbsorberCount { get; }
        public int AdditiveCount => Sprites.Count - AbsorberCount;

        /// <summary>Sectors whose field objects were generated (diagnostics; 0 for <see cref="SkySpriteBuilder.FromObjects"/>).</summary>
        public int SectorsScanned { get; }

        /// <summary>Objects measured before culling (diagnostics).</summary>
        public int ObjectsConsidered { get; }

        /// <summary>
        /// The fraction of light from a point at <paramref name="distanceLy"/> along the galactic unit direction
        /// <paramref name="direction"/> that the absorbing sprites let through: the product of
        /// <see cref="SkySpriteProfile.AbsorberTransmission"/> over every dark nebula nearer than the point (by centre
        /// distance) whose drawn disc covers the direction. 1 when nothing is in the way.
        /// </summary>
        public double Transmission(Double3 direction, double distanceLy)
        {
            double t = 1;
            for (int k = 0; k < _absDist.Length; k++)
            {
                if (!(_absDist[k] < distanceLy)) continue;
                double ax = _absDir[3 * k], ay = _absDir[3 * k + 1], az = _absDir[3 * k + 2];
                double dot = ax * direction.X + ay * direction.Y + az * direction.Z;
                if (dot < _absCos[k]) continue;
                double cx = ay * direction.Z - az * direction.Y, cy = az * direction.X - ax * direction.Z, cz = ax * direction.Y - ay * direction.X;
                double angle = Math.Atan2(Math.Sqrt(cx * cx + cy * cy + cz * cz), dot);
                t *= SkySpriteProfile.AbsorberTransmission(_absOpacity[k], angle / _absTheta[k]);
            }
            return t;
        }
    }

    /// <summary>
    /// Nebula and cluster sprites for the sky (docs/p5-plan.md decision 4, research 18 §5.3 item 6): the view-dependent
    /// step after <see cref="DeepSkyGenerator"/>. Angular radius <c>atan(R / d)</c>; total light from the object's
    /// luminosity, taken as visual (V-band) output in solar units, at its distance; surface brightness = light / area on
    /// the <see cref="SkyExposure"/> scale; dark nebulae get their opacity. Pure and thread-safe: run it on a worker.
    /// </summary>
    public static class SkySpriteBuilder
    {
        /// <summary>Absolute V magnitude of the Sun.</summary>
        public const double SolarAbsoluteVisualMagnitude = 4.83;

        /// <summary>
        /// Sprites for the sky at <paramref name="origin"/>: field objects (<see cref="DeepSkyGenerator.GenerateField"/>, no
        /// stars generated) from every sector within <c>RadiusLy + DeepSkyGenerator.MaxRadiusLy</c>, the globular
        /// clusters, and <paramref name="extra"/> objects (for example planetary nebulae and remnants from
        /// <see cref="DeepSkyGenerator.Generate"/> of resolved sectors; duplicates by address are dropped).
        /// </summary>
        public static SkySpriteSet Build(DeepSkyGenerator generator, GalaxyPosition origin, SkySpriteOptions? options = null,
            SpriteMapping? exposure = null, IEnumerable<DeepSkyObject>? extra = null, CancellationToken cancellation = default)
        {
            if (generator == null) throw new ArgumentNullException(nameof(generator));
            SkySpriteOptions o = options ?? SkySpriteOptions.Default;
            GalaxyParameters p = generator.Parameters;
            var objects = new List<DeepSkyObject>();
            List<SectorCoord> sectors = SectorsWithin(origin, o.RadiusLy + DeepSkyGenerator.MaxRadiusLy, p);
            for (int i = 0; i < sectors.Count; i++)
            {
                if ((i & 1023) == 0) cancellation.ThrowIfCancellationRequested();
                objects.AddRange(generator.GenerateField(sectors[i]));
            }
            if (o.IncludeGlobularClusters) objects.AddRange(generator.GlobularClusters);
            if (extra != null) objects.AddRange(extra);
            return Assemble(objects, origin, p, o, exposure ?? SpriteMapping.Default, sectors.Count, cancellation);
        }

        /// <summary>Runs <see cref="Build"/> on a thread-pool thread.</summary>
        public static Task<SkySpriteSet> BuildAsync(DeepSkyGenerator generator, GalaxyPosition origin, SkySpriteOptions? options = null,
            SpriteMapping? exposure = null, IEnumerable<DeepSkyObject>? extra = null, CancellationToken cancellation = default) =>
            Task.Factory.StartNew(() => Build(generator, origin, options, exposure, extra, cancellation), cancellation,
                TaskCreationOptions.DenyChildAttach, TaskScheduler.Default);

        /// <summary>
        /// Sprites from a given object list: duplicates by address dropped, objects other than globular clusters kept when
        /// any part lies within <see cref="SkySpriteOptions.RadiusLy"/>, then measured, culled and ordered like
        /// <see cref="Build"/>.
        /// </summary>
        public static SkySpriteSet FromObjects(IEnumerable<DeepSkyObject> objects, GalaxyPosition origin, GalaxyParameters parameters,
            SkySpriteOptions? options = null, SpriteMapping? exposure = null)
        {
            if (objects == null) throw new ArgumentNullException(nameof(objects));
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            return Assemble(new List<DeepSkyObject>(objects), origin, parameters, options ?? SkySpriteOptions.Default,
                exposure ?? SpriteMapping.Default, 0, default);
        }

        /// <summary>One object as seen from <paramref name="origin"/>, before culling and extinction (transmission 1).</summary>
        public static SkySprite Measure(DeepSkyObject obj, GalaxyPosition origin, GalaxyParameters parameters, SpriteMapping? exposure = null,
            SkySpriteOptions? options = null)
        {
            if (obj == null) throw new ArgumentNullException(nameof(obj));
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            SpriteMapping map = exposure ?? SpriteMapping.Default;
            SkySpriteOptions o = options ?? SkySpriteOptions.Default;

            var (dx, dy, dz) = origin.DeltaTo(obj.Position, parameters);
            double d = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            Double3 dir = d > 0 ? new Double3(dx / d, dy / d, dz / d) : Double3.UnitZ;
            double radius = obj.RadiusLy;
            bool inside = d <= radius;
            double thetaTrue = d > 0 ? Math.Atan(radius / d) : Math.PI / 2;
            double thetaMin = o.MinAngularRadiusRad, thetaMax = o.MaxAngularRadiusRad;
            var (lr, lg, lb) = obj.Color.ToLinear();

            double magnitude = double.PositiveInfinity, energy = 0, surface = 0, intensity = 0, theta;
            if (obj.Kind == DeepSkyKind.DarkNebula)
                theta = Math.Min(thetaTrue, thetaMax);
            else
            {
                theta = Math.Max(thetaMin, Math.Min(thetaTrue, thetaMax));
                if (obj.LuminositySolar > 0 && radius > 0)
                {
                    double absolute = SolarAbsoluteVisualMagnitude - 2.5 * Math.Log10(obj.LuminositySolar);
                    magnitude = Photometry.ApparentMagnitude(absolute, d);
                    energy = SkyExposure.PointEnergy(magnitude, map);
                    // Energy × d² does not depend on distance: the energy at 1 ly over the disc's area at 1 ly.
                    surface = SkyExposure.PointEnergy(Photometry.ApparentMagnitude(absolute, 1), map) / (Math.PI * radius * radius);
                    intensity = thetaTrue < thetaMin
                        ? SkyExposure.RadianceToPixel(energy / (Math.PI * Square(Math.Tan(thetaMin))))
                        : SkyExposure.RadianceToPixel(surface);
                }
            }
            return new SkySprite(obj, dir, d, thetaTrue, theta, inside, magnitude, energy, surface, 1, intensity,
                (float)lr, (float)lg, (float)lb);
        }

        /// <summary>
        /// The sectors any part of which lies within <paramref name="reachLy"/> of <paramref name="origin"/>, in a fixed
        /// order (z, then y, then x ascending).
        /// </summary>
        public static List<SectorCoord> SectorsWithin(GalaxyPosition origin, double reachLy, GalaxyParameters parameters)
        {
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            if (!(reachLy >= 0) || double.IsInfinity(reachLy)) throw new ArgumentOutOfRangeException(nameof(reachLy));
            double size = parameters.SectorSizeLy;
            long n = (long)Math.Ceiling(reachLy / size) + 1;
            double reach2 = reachLy * reachLy;
            var result = new List<SectorCoord>();
            SectorCoord c = origin.Sector;
            for (long z = -n; z <= n; z++)
            for (long y = -n; y <= n; y++)
            for (long x = -n; x <= n; x++)
            {
                var s = new SectorCoord(c.X + x, c.Y + y, c.Z + z);
                var (cx, cy, cz) = origin.DeltaTo(new GalaxyPosition(s, 0, 0, 0), parameters); // origin -> sector corner
                double ox = Outside(-cx, size), oy = Outside(-cy, size), oz = Outside(-cz, size);
                if (ox * ox + oy * oy + oz * oz <= reach2) result.Add(s);
            }
            return result;
        }

        private static SkySpriteSet Assemble(List<DeepSkyObject> objects, GalaxyPosition origin, GalaxyParameters p, SkySpriteOptions o,
            SpriteMapping map, int sectorsScanned, CancellationToken cancellation)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var absorbing = new List<SkySprite>();
            var additive = new List<SkySprite>();
            int considered = 0;
            for (int i = 0; i < objects.Count; i++)
            {
                if ((i & 1023) == 0) cancellation.ThrowIfCancellationRequested();
                DeepSkyObject obj = objects[i];
                if (obj == null || !seen.Add(obj.Address)) continue;
                SkySprite s = Measure(obj, origin, p, map, o);
                if (obj.Kind != DeepSkyKind.GlobularCluster && s.DistanceLy - obj.RadiusLy > o.RadiusLy) continue;
                considered++;
                if (s.Blend == SkySpriteBlend.Absorb)
                {
                    if (s.Opacity > 0 && s.TrueAngularRadiusRad >= o.MinAngularRadiusRad) absorbing.Add(s);
                }
                else if (s.Energy > 0) additive.Add(s);
            }

            absorbing.Sort((a, b) =>
            {
                int c = a.DistanceLy.CompareTo(b.DistanceLy);
                return c != 0 ? c : string.CompareOrdinal(a.Source.Address, b.Source.Address);
            });
            if (absorbing.Count > o.MaxAbsorbing) absorbing.RemoveRange(o.MaxAbsorbing, absorbing.Count - o.MaxAbsorbing);

            // Dim additive sprites behind the kept dark nebulae, at their centres.
            var dust = new SkySpriteSet(origin, map, absorbing.ToArray(), absorbing.Count, 0, 0);
            var lit = new List<SkySprite>(additive.Count);
            foreach (SkySprite s in additive)
            {
                double t = dust.AbsorberCount > 0 ? dust.Transmission(s.Direction, s.DistanceLy) : 1;
                SkySprite seenThrough = t < 1 ? s.WithTransmission(t) : s;
                if (seenThrough.Intensity >= o.MinIntensity && seenThrough.Intensity > 0) lit.Add(seenThrough);
            }
            lit.Sort((a, b) =>
            {
                int c = b.DrawnEnergy.CompareTo(a.DrawnEnergy);
                return c != 0 ? c : string.CompareOrdinal(a.Source.Address, b.Source.Address);
            });
            if (lit.Count > o.MaxAdditive) lit.RemoveRange(o.MaxAdditive, lit.Count - o.MaxAdditive);

            var all = new SkySprite[absorbing.Count + lit.Count];
            absorbing.CopyTo(all, 0);
            lit.CopyTo(all, absorbing.Count);
            return new SkySpriteSet(origin, map, all, absorbing.Count, sectorsScanned, considered);
        }

        private static double Outside(double v, double size) => v < 0 ? -v : v > size ? v - size : 0;

        private static double Square(double x) => x * x;
    }
}
