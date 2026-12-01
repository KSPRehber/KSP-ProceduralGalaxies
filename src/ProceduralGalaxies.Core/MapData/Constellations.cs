using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.MapData
{
    /// <summary>One star of a constellation figure.</summary>
    public readonly struct ConstellationStar
    {
        public ConstellationStar(Vbid id, string designation, Double3 direction, float apparentMagnitude)
        {
            Id = id;
            Designation = designation;
            Direction = direction;
            ApparentMagnitude = apparentMagnitude;
        }

        public Vbid Id { get; }
        /// <summary>Greek letter in figure order (the anchor is Alpha), then the constellation name: "Alpha Dramo".</summary>
        public string Designation { get; }
        /// <summary>Unit vector from the viewpoint the constellations were built from.</summary>
        public Double3 Direction { get; }
        public float ApparentMagnitude { get; }
    }

    /// <summary>A named star pattern: its figure stars (brightest first) and the lines joining them.</summary>
    public sealed class Constellation
    {
        internal Constellation(int index, string name, string figure, ConstellationStar[] stars, (int a, int b)[] lines, Double3 centre)
        {
            Index = index;
            Name = name;
            Figure = figure;
            Stars = stars;
            Lines = lines;
            Centre = centre;
        }

        /// <summary>Position in <see cref="ConstellationMap.Constellations"/>.</summary>
        public int Index { get; }
        public string Name { get; }
        /// <summary>What the pattern is said to show, e.g. "the Kraken".</summary>
        public string Figure { get; }
        /// <summary>Figure stars: Stars[0] is the anchor the constellation is named from, the rest brightest first.</summary>
        public IReadOnlyList<ConstellationStar> Stars { get; }
        /// <summary>Pairs of indices into <see cref="Stars"/> to draw as lines.</summary>
        public IReadOnlyList<(int a, int b)> Lines { get; }
        /// <summary>Unit vector to the middle of the figure, for placing the label.</summary>
        public Double3 Centre { get; }

        public string DisplayName => Name + " (" + Figure + ")";
    }

    /// <summary>Options for <see cref="ConstellationMap.Build"/>.</summary>
    public sealed class ConstellationOptions
    {
        public ConstellationOptions(double minAnchorSeparationDeg = 18, int maxStarsPerFigure = 8, double figureMagnitudeRange = 2.5,
            int minStarsPerFigure = 3, double figureMagnitudeLimit = 4.5)
        {
            if (!(minAnchorSeparationDeg > 0 && minAnchorSeparationDeg < 90)) throw new ArgumentOutOfRangeException(nameof(minAnchorSeparationDeg));
            if (minStarsPerFigure < 2) throw new ArgumentOutOfRangeException(nameof(minStarsPerFigure));
            if (maxStarsPerFigure < minStarsPerFigure) throw new ArgumentOutOfRangeException(nameof(maxStarsPerFigure));
            if (!(figureMagnitudeRange >= 0)) throw new ArgumentOutOfRangeException(nameof(figureMagnitudeRange));
            MinAnchorSeparationDeg = minAnchorSeparationDeg;
            MaxStarsPerFigure = maxStarsPerFigure;
            FigureMagnitudeRange = figureMagnitudeRange;
            MinStarsPerFigure = minStarsPerFigure;
            FigureMagnitudeLimit = figureMagnitudeLimit;
        }

        /// <summary>Two constellations' brightest stars are at least this far apart. 18° gives about 90 over the whole sky.</summary>
        public double MinAnchorSeparationDeg { get; }
        public int MaxStarsPerFigure { get; }
        /// <summary>
        /// Figure stars are at most this many magnitudes fainter than the anchor, or at most
        /// <see cref="FigureMagnitudeLimit"/>, whichever is fainter (so a very bright anchor still gets a figure).
        /// </summary>
        public double FigureMagnitudeRange { get; }
        public double FigureMagnitudeLimit { get; }
        /// <summary>Regions with fewer figure stars than this keep their stars but draw no figure (an empty patch of sky).</summary>
        public int MinStarsPerFigure { get; }

        public static ConstellationOptions Default { get; } = new ConstellationOptions();
    }

    /// <summary>
    /// Constellations as seen from one viewpoint (normally the home system). The sky is split around well-spaced
    /// bright anchor stars: every visible star belongs to the region of the nearest anchor, and each region's
    /// brightest stars are joined by a minimum spanning tree, sometimes closed into a loop. Names and figures come
    /// from the galaxy seed and the anchor's address, so a constellation keeps its name even if a faint member changes.
    /// <para>Seen from elsewhere the same stars spread apart: draw the figure from <see cref="Constellation.Stars"/>' IDs
    /// to show the home constellations distorting as the player travels.</para>
    /// <para>Uses only + − × ÷ and comparisons on the input, and orders ties by address, so the same visible-star list
    /// gives the same constellations everywhere. The input comes from <see cref="VisibleStarQuery"/> (display maths),
    /// so these are display data, not part of the generator contract.</para>
    /// </summary>
    public sealed class ConstellationMap
    {
        private const ulong NameStream = 0x434F_4E53_5400_0000UL; // "CONST"

        private static readonly string[] Greek =
        {
            "Alpha", "Beta", "Gamma", "Delta", "Epsilon", "Zeta", "Eta", "Theta", "Iota", "Kappa", "Lambda", "Mu",
        };

        private static readonly string[] Figures =
        {
            "the Kraken", "the Rocket", "the Lander", "the Wrench", "the Parachute", "the Booster", "the Strut",
            "the Capsule", "the Ladder", "the Antenna", "the Fuel Tank", "the Wheel", "the Snack", "the Helmet",
            "the Explorer", "the Engineer", "the Pilot", "the Scientist", "the Comet", "the Ring", "the Lantern",
            "the Hammer", "the Serpent", "the Whale", "the Crow", "the Crown", "the Arch", "the Anvil", "the Harp",
            "the Twins", "the Spider", "the Gate", "the Torch", "the Owl", "the Fox", "the Bell",
        };

        private readonly Constellation[] _constellations;
        private readonly Double3[] _anchors;
        private readonly Dictionary<Vbid, int> _membership;

        private ConstellationMap(GalaxyPosition viewpoint, Constellation[] constellations, Double3[] anchors, Dictionary<Vbid, int> membership)
        {
            Viewpoint = viewpoint;
            _constellations = constellations;
            _anchors = anchors;
            _membership = membership;
        }

        /// <summary>Where the sky was seen from.</summary>
        public GalaxyPosition Viewpoint { get; }

        /// <summary>Includes constellations without a figure (fewer than the minimum stars), whose Lines are empty.</summary>
        public IReadOnlyList<Constellation> Constellations => _constellations;

        /// <summary>The constellation a visible star from the build input belongs to, or null.</summary>
        public Constellation? Of(Vbid star) => star != null && _membership.TryGetValue(star, out int i) ? _constellations[i] : null;

        /// <summary>The constellation whose region contains a direction (unit vector from the viewpoint).</summary>
        public Constellation? At(Double3 direction)
        {
            int best = Nearest(_anchors, direction);
            return best < 0 ? null : _constellations[best];
        }

        public static ConstellationMap Build(VisibleStarList sky, ulong galaxySeed, ConstellationOptions? options = null)
        {
            if (sky == null) throw new ArgumentNullException(nameof(sky));
            var o = options ?? ConstellationOptions.Default;

            // Brightest first; ties by address so the order never depends on the input order.
            var stars = new VisibleStar[sky.Stars.Count];
            for (int i = 0; i < stars.Length; i++) stars[i] = sky.Stars[i];
            Array.Sort(stars, CompareBrightness);

            // 1. Anchors: greedy, brightest first, at least the minimum separation from every earlier anchor.
            double cosSep = DetMath.Cos(o.MinAnchorSeparationDeg * DetMath.Pi / 180);
            var anchorStars = new List<int>();
            var anchorDirs = new List<Double3>();
            for (int i = 0; i < stars.Length; i++)
            {
                bool clear = true;
                foreach (var a in anchorDirs)
                    if (Double3.Dot(a, stars[i].Direction) > cosSep) { clear = false; break; }
                if (!clear) continue;
                anchorStars.Add(i);
                anchorDirs.Add(stars[i].Direction);
            }
            var anchors = anchorDirs.ToArray();

            // 2. Regions: every star joins its nearest anchor. Stars stay brightest first inside each region.
            var regions = new List<int>[anchors.Length];
            for (int k = 0; k < regions.Length; k++) regions[k] = new List<int>();
            for (int i = 0; i < stars.Length; i++) regions[Nearest(anchors, stars[i].Direction)].Add(i);

            // 3. Figures, names and designations.
            var result = new Constellation[anchors.Length];
            var membership = new Dictionary<Vbid, int>(stars.Length);
            var usedNames = new HashSet<string>(StringComparer.Ordinal);
            for (int k = 0; k < anchors.Length; k++)
            {
                VisibleStar anchor = stars[anchorStars[k]];
                // The anchor leads the figure even when a brighter star blocked by an earlier anchor fell in this region.
                var figure = new List<int>(o.MaxStarsPerFigure) { anchorStars[k] };
                double faintest = Math.Max(anchor.ApparentMagnitude + o.FigureMagnitudeRange, o.FigureMagnitudeLimit);
                foreach (int i in regions[k])
                {
                    if (figure.Count >= o.MaxStarsPerFigure) break;
                    if (i == anchorStars[k]) continue;
                    if (stars[i].ApparentMagnitude <= faintest) figure.Add(i);
                }

                var d = new Draw(AddressHash.Combine(Hash(anchor.Id, galaxySeed), NameStream));
                string figureName = Figures[d.Int(0, Figures.Length - 1)];
                bool closeLoop = d.Chance(0.4);
                string name = UniqueName(ref d, usedNames); // last: a name clash re-draws

                var members = new ConstellationStar[figure.Count];
                Double3 sum = Double3.Zero;
                for (int m = 0; m < figure.Count; m++)
                {
                    VisibleStar s = stars[figure[m]];
                    string letter = m < Greek.Length ? Greek[m] : (m + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    members[m] = new ConstellationStar(s.Id, letter + " " + name, s.Direction, s.ApparentMagnitude);
                    sum += s.Direction;
                }
                var lines = members.Length >= o.MinStarsPerFigure ? Figure(members, closeLoop) : Array.Empty<(int, int)>();
                Double3 centre = sum.LengthSquared > 0 ? sum.Normalized() : anchor.Direction;
                result[k] = new Constellation(k, name, figureName, members, lines, centre);
                foreach (int i in regions[k]) membership[stars[i].Id] = k;
            }

            return new ConstellationMap(sky.Origin, result, anchors, membership);
        }

        /// <summary>
        /// Minimum spanning tree by angular distance (Prim, from the brightest star), plus optionally the shortest
        /// extra line that closes a loop when it is no longer than the longest tree line.
        /// </summary>
        private static (int a, int b)[] Figure(ConstellationStar[] s, bool closeLoop)
        {
            int n = s.Length;
            var inTree = new bool[n];
            var bestDot = new double[n];
            var bestFrom = new int[n];
            var lines = new List<(int, int)>(n);
            inTree[0] = true;
            for (int i = 1; i < n; i++)
            {
                bestDot[i] = Double3.Dot(s[0].Direction, s[i].Direction);
                bestFrom[i] = 0;
            }
            double longest = 1; // as a dot product: smaller is longer
            for (int step = 1; step < n; step++)
            {
                int next = -1;
                for (int i = 1; i < n; i++)
                    if (!inTree[i] && (next < 0 || bestDot[i] > bestDot[next])) next = i;
                inTree[next] = true;
                lines.Add((Math.Min(bestFrom[next], next), Math.Max(bestFrom[next], next)));
                if (bestDot[next] < longest) longest = bestDot[next];
                for (int i = 1; i < n; i++)
                {
                    if (inTree[i]) continue;
                    double dot = Double3.Dot(s[next].Direction, s[i].Direction);
                    if (dot > bestDot[i]) { bestDot[i] = dot; bestFrom[i] = next; }
                }
            }

            if (closeLoop && n >= 4)
            {
                int ba = -1, bb = -1;
                double bd = double.NegativeInfinity;
                for (int a = 0; a < n; a++)
                    for (int b = a + 1; b < n; b++)
                    {
                        if (lines.Contains((a, b))) continue;
                        double dot = Double3.Dot(s[a].Direction, s[b].Direction);
                        if (dot > bd) { bd = dot; ba = a; bb = b; }
                    }
                if (ba >= 0 && bd >= longest) lines.Add((ba, bb));
            }
            return lines.ToArray();
        }

        private static int Nearest(Double3[] anchors, Double3 direction)
        {
            int best = -1;
            double bestDot = double.NegativeInfinity;
            for (int k = 0; k < anchors.Length; k++)
            {
                double dot = Double3.Dot(anchors[k], direction);
                if (dot > bestDot) { bestDot = dot; best = k; }
            }
            return best;
        }

        private static string UniqueName(ref Draw d, HashSet<string> used)
        {
            for (int attempt = 0; ; attempt++)
            {
                string name = Names.ProperName(ref d);
                if (used.Add(name)) return name;
                if (attempt >= 8)
                {
                    string numbered = name + " " + (used.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    used.Add(numbered);
                    return numbered;
                }
            }
        }

        private static int CompareBrightness(VisibleStar a, VisibleStar b)
        {
            int c = a.ApparentMagnitude.CompareTo(b.ApparentMagnitude);
            return c != 0 ? c : string.CompareOrdinal(a.Id.ToString(), b.Id.ToString());
        }

        private static ulong Hash(Vbid id, ulong seed)
        {
            ulong h = SplitMix64.Mix(seed);
            foreach (char c in id.ToString()) h = AddressHash.Combine(h, (ulong)c);
            return h;
        }
    }
}
