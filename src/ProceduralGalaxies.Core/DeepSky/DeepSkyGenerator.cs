using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.DeepSky
{
    public enum DeepSkyKind
    {
        /// <summary>Glowing star-forming gas (H II region), red-pink. Spiral arms.</summary>
        EmissionNebula,
        /// <summary>Dust lit by nearby stars, blue. Spiral arms.</summary>
        ReflectionNebula,
        /// <summary>Cold dust that hides the stars behind it.</summary>
        DarkNebula,
        /// <summary>Shell thrown off by a dying star, around a white dwarf.</summary>
        PlanetaryNebula,
        /// <summary>Expanding debris of a supernova, around a neutron star or black hole.</summary>
        SupernovaRemnant,
        /// <summary>Young, loose group of stars in the disc.</summary>
        OpenCluster,
        /// <summary>Old, dense ball of stars in the halo and bulge.</summary>
        GlobularCluster,
    }

    /// <summary>A nebula or cluster. Display data for the map; clusters do not add generated stars.</summary>
    public sealed class DeepSkyObject
    {
        public DeepSkyObject(string address, DeepSkyKind kind, string name, GalaxyPosition position, double radiusLy, double luminositySolar,
            SrgbColor color, double opacity, double ageYears, int memberCount, Vbid? hostStar, StarKind? hostKind, double pulsarPeriodS)
        {
            Address = address;
            Kind = kind;
            Name = name;
            Position = position;
            RadiusLy = radiusLy;
            LuminositySolar = luminositySolar;
            Color = color;
            Opacity = opacity;
            AgeYears = ageYears;
            MemberCount = memberCount;
            HostStar = hostStar;
            HostKind = hostKind;
            PulsarPeriodS = pulsarPeriodS;
        }

        /// <summary>Stable address. Host-linked objects: the host's VBID plus "#PN" or "#SNR".</summary>
        public string Address { get; }
        public DeepSkyKind Kind { get; }
        public string Name { get; }
        /// <summary>Centre. The object can reach into neighbouring sectors (see <see cref="DeepSkyGenerator.MaxRadiusLy"/>).</summary>
        public GalaxyPosition Position { get; }
        public double RadiusLy { get; }
        /// <summary>Visible output in L☉ (0 for dark nebulae).</summary>
        public double LuminositySolar { get; }
        /// <summary>Tint, sRGB with the largest channel 1 (dark nebulae: the dust colour).</summary>
        public SrgbColor Color { get; }
        /// <summary>How much starlight behind it is blocked, 0–1. Non-zero only for dark nebulae.</summary>
        public double Opacity { get; }
        /// <summary>Years since the nebula formed or the star died; cluster age for clusters; 0 when not modelled.</summary>
        public double AgeYears { get; }
        /// <summary>Stars in a cluster; 0 for nebulae.</summary>
        public int MemberCount { get; }
        /// <summary>The generated star at the centre (planetary nebulae and supernova remnants), so the map can link to its system.</summary>
        public Vbid? HostStar { get; }
        public StarKind? HostKind { get; }
        /// <summary>Spin period of the pulsar at the centre of a supernova remnant; 0 when there is none.</summary>
        public double PulsarPeriodS { get; }

        public bool HasPulsar => PulsarPeriodS > 0;
    }

    /// <summary>
    /// Nebulae, supernova remnants and star clusters from the galaxy seed. Pure and thread-safe after construction.
    /// <list type="bullet">
    /// <item>Planetary nebulae and supernova remnants sit on real generated stars: a white dwarf, neutron star or black
    /// hole from <see cref="StarEstimate.Evolved"/> sometimes still has the cloud it made.</item>
    /// <item>Emission, reflection and dark nebulae and open clusters are scattered through the disc, mostly in the arms,
    /// at a rate that follows star density.</item>
    /// <item>Globular clusters are one galaxy-wide list (about 150) on a halo-like distribution.</item>
    /// </list>
    /// Rates are gameplay values tuned so several of each show within ~1000 ly (UNVERIFIED; real ones are rarer).
    /// <para>Determinism: own hash streams only, so star and system generation are unchanged; DetMath for all maths;
    /// one <see cref="Draw"/> per object with all draws made up front.</para>
    /// </summary>
    public sealed class DeepSkyGenerator
    {
        private const ulong StreamBase = 0x4445_4550_534B_0000UL; // "DEEPSK"
        private const ulong FieldStream = StreamBase + 1;
        private const ulong HostStream = StreamBase + 2;
        private const ulong GlobularStream = StreamBase + 3;

        /// <summary>No object reaches further than this from its centre, so a query needs this margin of neighbouring sectors.</summary>
        public const double MaxRadiusLy = 200;

        private const double LyPerParsec = 3.261563777;

        private readonly ulong _seed;
        private readonly GalaxyParameters _p;
        private readonly SectorGenerator _stars;
        private readonly RegionMap _regions;
        private readonly DeepSkyObject[] _globulars;
        private readonly Dictionary<SectorCoord, List<DeepSkyObject>> _globularsBySector = new Dictionary<SectorCoord, List<DeepSkyObject>>();

        public DeepSkyGenerator(ulong seed, GalaxyParameters parameters)
        {
            _seed = seed;
            _p = parameters ?? throw new ArgumentNullException(nameof(parameters));
            _stars = new SectorGenerator(seed, parameters);
            _regions = new RegionMap(seed, parameters);
            _globulars = BuildGlobulars();
            foreach (var g in _globulars)
            {
                if (!_globularsBySector.TryGetValue(g.Position.Sector, out var list))
                    _globularsBySector[g.Position.Sector] = list = new List<DeepSkyObject>(1);
                list.Add(g);
            }
        }

        /// <summary>Every globular cluster in the galaxy.</summary>
        public IReadOnlyList<DeepSkyObject> GlobularClusters => _globulars;

        public GalaxyParameters Parameters => _p;

        /// <summary>
        /// Objects centred in a sector: host-linked ones (in star order), then field nebulae and clusters, then
        /// globulars. Same seed and sector, same list. Generates the sector's stars, so run it on a worker thread.
        /// </summary>
        public IReadOnlyList<DeepSkyObject> Generate(SectorCoord sector)
        {
            var list = new List<DeepSkyObject>();
            AddHostLinked(sector, list);
            AddField(sector, list);
            if (_globularsBySector.TryGetValue(sector, out var globulars)) list.AddRange(globulars);
            return list;
        }

        /// <summary>
        /// Field objects centred in a sector: emission, reflection and dark nebulae and open clusters. Exactly the
        /// objects <see cref="Generate"/> lists between its host-linked objects and its globulars, in the same order,
        /// but without generating the sector's stars: microseconds per sector instead of milliseconds, so it suits
        /// wide queries (the sky's nebula sprites, the map's cloud tier). Planetary nebulae and supernova remnants
        /// need the stars (<see cref="Generate"/>); globulars are <see cref="GlobularClusters"/>.
        /// </summary>
        public IReadOnlyList<DeepSkyObject> GenerateField(SectorCoord sector)
        {
            var list = new List<DeepSkyObject>();
            AddField(sector, list);
            return list;
        }

        // --- planetary nebulae and supernova remnants ------------------------------------------------

        private void AddHostLinked(SectorCoord sector, List<DeepSkyObject> list)
        {
            int count = _stars.StarCount(sector);
            for (int i = 0; i < count; i++)
            {
                StarRecord star = _stars.GenerateStar(sector, i);
                // Stars below ~0.9 M☉ have not left the main sequence in the age of the galaxy: skip the estimate.
                if (star.MassSolar < 0.9) continue;
                StarKind kind = StarEstimate.Evolved(star, _p).Kind;
                if (kind != StarKind.WhiteDwarf && kind != StarKind.NeutronStar && kind != StarKind.BlackHole) continue;

                var d = new Draw(AddressHash.Combine(star.SystemSeed, HostStream));
                double chance = d.Uniform();
                double ageRoll = d.Uniform();
                double sizeRoll = d.Uniform();
                double lumRoll = d.Uniform();
                double tintRoll = d.Uniform();
                double pulsarRoll = d.Uniform();
                double periodRoll = d.Uniform();
                string proper = Names.ProperName(ref d);

                var position = GalaxyPosition.Of(star);
                if (kind == StarKind.WhiteDwarf)
                {
                    if (chance >= 6e-5) continue; // ~38 white dwarfs per solar-density sector: ~10 nebulae per 17³ sectors (UNVERIFIED)
                    double age = Lerp(1e3, 3e4, ageRoll, true);
                    double radius = Lerp(0.2, 2, sizeRoll, true);
                    list.Add(new DeepSkyObject(star.Id + "#PN", DeepSkyKind.PlanetaryNebula, proper + " Nebula", position, radius,
                        Lerp(100, 3000, lumRoll, true), Mix(Teal, Pink, 0.4 * tintRoll), 0, age, 0, star.Id, kind, 0));
                }
                else
                {
                    if (chance >= 5e-4) continue; // ~4 neutron stars and black holes per sector: ~10 remnants per 17³ sectors (UNVERIFIED)
                    double age = Lerp(300, 5e4, ageRoll, true);
                    // Sedov–Taylor blast wave: R ≈ 0.31 pc · (E₅₁/n)^⅕ · t_yr^⅖, with ±20 % for the surroundings.
                    double radius = 0.31 * DetMath.Pow(age, 0.4) * Lerp(0.8, 1.2, sizeRoll) * LyPerParsec;
                    // Fades roughly as 1/t once the blast slows (UNVERIFIED scale).
                    double lum = 1e4 * Lerp(0.5, 2, lumRoll) * 1000 / Math.Max(age, 1000);
                    bool pulsar = kind == StarKind.NeutronStar && pulsarRoll < 0.7;
                    list.Add(new DeepSkyObject(star.Id + "#SNR", DeepSkyKind.SupernovaRemnant, proper + " Remnant", position, radius,
                        lum, Mix(Red, Blue, 0.6 * tintRoll), 0, age, 0, star.Id, kind, pulsar ? Lerp(0.03, 1.5, periodRoll, true) : 0));
                }
            }
        }

        // --- field nebulae and open clusters --------------------------------------------------------

        private static readonly DeepSkyKind[] FieldKinds =
            { DeepSkyKind.EmissionNebula, DeepSkyKind.ReflectionNebula, DeepSkyKind.DarkNebula, DeepSkyKind.OpenCluster };

        private void AddField(SectorCoord sector, List<DeepSkyObject> list)
        {
            double density = DetMath.Clamp(_stars.ExpectedStarCountQ16(sector) / 65536.0 / 1000.0, 0, 4);
            if (density <= 0) return;
            RegionKind region = _regions.Classify(sector).Kind;

            foreach (DeepSkyKind kind in FieldKinds)
            {
                var d = new Draw(AddressHash.Combine(SectorHash(sector, FieldStream), (ulong)kind));
                double chance = d.Uniform();
                double x = d.Uniform(), y = d.Uniform(), z = d.Uniform();
                double sizeRoll = d.Uniform();
                double lumRoll = d.Uniform();
                double tintRoll = d.Uniform();
                double ageRoll = d.Uniform();
                double memberRoll = d.Uniform();
                string proper = Names.ProperName(ref d);

                if (chance >= Math.Min(0.9, BaseRate(kind) * RegionFactor(kind, region) * density)) continue;

                var position = new GalaxyPosition(sector, x * _p.SectorSizeLy, y * _p.SectorSizeLy, z * _p.SectorSizeLy);
                string address = "G" + _seed.ToString("X16", CultureInfo.InvariantCulture) + "/S" + sector + "/" + Code(kind);
                switch (kind)
                {
                    case DeepSkyKind.EmissionNebula:
                        list.Add(new DeepSkyObject(address, kind, proper + " Nebula", position, Lerp(5, 50, sizeRoll, true),
                            Lerp(1e3, 1e5, lumRoll, true), Mix(Pink, Teal, 0.3 * tintRoll), 0, Lerp(1e6, 1e7, ageRoll, true), 0, null, null, 0));
                        break;
                    case DeepSkyKind.ReflectionNebula:
                        list.Add(new DeepSkyObject(address, kind, proper + " Haze", position, Lerp(1, 8, sizeRoll, true),
                            Lerp(10, 500, lumRoll, true), Mix(Blue, White, 0.3 * tintRoll), 0, 0, 0, null, null, 0));
                        break;
                    case DeepSkyKind.DarkNebula:
                        list.Add(new DeepSkyObject(address, kind, proper + " Cloud", position, Lerp(2, 30, sizeRoll, true),
                            0, Mix(Dust, Black, 0.5 * tintRoll), Lerp(0.4, 0.95, lumRoll), 0, 0, null, null, 0));
                        break;
                    default:
                        int members = (int)Lerp(50, 1500, memberRoll, true);
                        list.Add(new DeepSkyObject(address, kind, proper + " Cluster", position, Lerp(2, 12, sizeRoll, true),
                            members * Lerp(0.5, 5, lumRoll, true), Mix(Blue, White, 0.5 + 0.5 * tintRoll), 0,
                            Lerp(1e7, 1e9, ageRoll, true), members, null, null, 0));
                        break;
                }
            }
        }

        /// <summary>Chance per sector at solar-neighbourhood density in an arm (UNVERIFIED gameplay rates).</summary>
        private static double BaseRate(DeepSkyKind kind) => kind switch
        {
            DeepSkyKind.EmissionNebula => 0.002,
            DeepSkyKind.ReflectionNebula => 0.0015,
            DeepSkyKind.DarkNebula => 0.003,
            _ => 0.003,
        };

        private static double RegionFactor(DeepSkyKind kind, RegionKind region) => region switch
        {
            RegionKind.Arm => 1,
            RegionKind.Rift => kind == DeepSkyKind.DarkNebula ? 0.6 : kind == DeepSkyKind.OpenCluster ? 0.5 : 0.3,
            RegionKind.Core => kind == DeepSkyKind.DarkNebula ? 1 : kind == DeepSkyKind.OpenCluster ? 0.3 : 0.5,
            RegionKind.OuterRim => 0.2,
            _ => 0,
        };

        private static string Code(DeepSkyKind kind) => kind switch
        {
            DeepSkyKind.EmissionNebula => "EN",
            DeepSkyKind.ReflectionNebula => "RN",
            DeepSkyKind.DarkNebula => "DN",
            DeepSkyKind.OpenCluster => "OC",
            DeepSkyKind.PlanetaryNebula => "PN",
            DeepSkyKind.SupernovaRemnant => "SNR",
            _ => "GC",
        };

        // --- globular clusters ------------------------------------------------------------------

        private DeepSkyObject[] BuildGlobulars()
        {
            var cd = new Draw(AddressHash.Of(_seed, GlobularStream));
            int count = cd.Int(120, 180);
            var result = new DeepSkyObject[count];
            double rMin = 1500, rMax = 1.5 * _p.MaxRadiusLy;
            double a = 1 / DetMath.Sqrt(rMin), b = 1 / DetMath.Sqrt(rMax);
            for (int k = 0; k < count; k++)
            {
                var d = new Draw(AddressHash.Of(_seed, GlobularStream, (ulong)k + 1));
                double rRoll = d.Uniform();
                double nx = d.Normal(), ny = d.Normal(), nz = d.Normal();
                double sizeRoll = d.Uniform();
                double memberRoll = d.Uniform();
                double ageRoll = d.Uniform();
                double tintRoll = d.Uniform();
                string proper = Names.ProperName(ref d);

                // Number per unit radius ∝ r^-1.5 between rMin and rMax (space density ∝ r^-3.5, like the Milky Way halo).
                double inv = a - rRoll * (a - b);
                double r = 1 / (inv * inv);
                double len = DetMath.Sqrt(nx * nx + ny * ny + nz * nz);
                if (len < 1e-9) { nx = 1; ny = 0; nz = 0; len = 1; }
                double gx = nx / len * r, gy = ny / len * r, gz = nz / len * r;

                int members = (int)Lerp(1e5, 1e6, memberRoll, true);
                double size = _p.SectorSizeLy;
                var sector = new SectorCoord((long)DetMath.Floor(gx / size), (long)DetMath.Floor(gy / size), (long)DetMath.Floor(gz / size));
                var position = new GalaxyPosition(sector, gx - sector.X * size, gy - sector.Y * size, gz - sector.Z * size);
                string address = "G" + _seed.ToString("X16", CultureInfo.InvariantCulture) + "/GC" + k.ToString(CultureInfo.InvariantCulture);
                result[k] = new DeepSkyObject(address, DeepSkyKind.GlobularCluster, proper + " Globular Cluster", position,
                    Lerp(30, 150, sizeRoll, true), members * 0.5, Mix(Gold, White, 0.4 * tintRoll), 0, Lerp(10e9, 13e9, ageRoll), members,
                    null, null, 0);
            }
            return result;
        }

        // --- helpers ------------------------------------------------------------------------------

        private static readonly SrgbColor Pink = new SrgbColor(1f, 0.35f, 0.45f);
        private static readonly SrgbColor Red = new SrgbColor(1f, 0.45f, 0.35f);
        private static readonly SrgbColor Teal = new SrgbColor(0.35f, 0.95f, 0.85f);
        private static readonly SrgbColor Blue = new SrgbColor(0.5f, 0.65f, 1f);
        private static readonly SrgbColor White = new SrgbColor(1f, 1f, 1f);
        private static readonly SrgbColor Gold = new SrgbColor(1f, 0.88f, 0.65f);
        private static readonly SrgbColor Dust = new SrgbColor(0.16f, 0.11f, 0.08f);
        private static readonly SrgbColor Black = new SrgbColor(0.05f, 0.05f, 0.05f);

        /// <summary>Linear blend, renormalised so the largest channel stays 1 for light (dust colours are left as blended).</summary>
        private static SrgbColor Mix(SrgbColor a, SrgbColor b, double t)
        {
            float r = (float)(a.R + (b.R - a.R) * t), g = (float)(a.G + (b.G - a.G) * t), bl = (float)(a.B + (b.B - a.B) * t);
            float max = Math.Max(r, Math.Max(g, bl));
            return max > 0.5f ? new SrgbColor(r / max, g / max, bl / max) : new SrgbColor(r, g, bl);
        }

        private ulong SectorHash(SectorCoord s, ulong stream)
        {
            ulong h = AddressHash.Of(_seed, stream);
            h = AddressHash.Combine(h, s.X);
            h = AddressHash.Combine(h, s.Y);
            return AddressHash.Combine(h, s.Z);
        }

        private static double Lerp(double min, double max, double t, bool log = false) =>
            log ? min * DetMath.Exp(DetMath.Log(max / min) * t) : min + (max - min) * t;
    }
}
