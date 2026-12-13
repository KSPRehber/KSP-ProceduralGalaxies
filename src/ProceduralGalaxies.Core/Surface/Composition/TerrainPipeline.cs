using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Surface.Features;

namespace ProceduralGalaxies.Core.Surface.Composition
{
    /// <summary>
    /// One body's composed terms (surface features plan SFD5, "Composition order and masks"; wave 0 unit W6): built once in
    /// the <see cref="TerrainField"/> constructor of a surface version 5 or later from the spec's <see cref="FeatureSet"/> and
    /// the registry, immutable after. The field runs it per vertex between today's legacy terms, stage by stage:
    /// <list type="number">
    /// <item>0 Substrate: the continent value, then the site lookups (provinces, units, plates), then substrate terms;</item>
    /// <item>1 Base: today's continents and ridged ranges, then base terms;</item>
    /// <item>2 Constructs: today's basins, volcanoes, canyons, mesas and rifts, then construct terms;</item>
    /// <item>3 Craters: today's crater scales, then crater terms;</item>
    /// <item>4 Fills: the sand of today's dune seas burying the small craters, then fill terms;</item>
    /// <item>5 Overprints: overprint terms;</item>
    /// <item>then today's younger landforms (dunes, vents, rayed craters, lava lakes, in today's order) on the composed ground:
    /// fresh craters, active lava, sand and vents are the youngest units on a body, younger than any mare, plain, mantle or
    /// overprint a feature adds (research 30 §5.6: rays fade within about 1 Gyr), so they lie on top, their levels read from
    /// that ground, and their marks always describe the final surface. A feature younger than one of them replaces it.</item>
    /// </list>
    /// Colour runs the same way (stages 1-7, see <c>TerrainComposed.cs</c>), then biomes by rank, glow and materials.
    /// <para>Terms are ordered by stage, then the registry's order (stage, SF number) of the feature that added them, then the
    /// order the feature added them in: never by discovery or allocation order. A legacy term is skipped when a selected
    /// feature declares that it replaces it (<see cref="FeatureAttribute.Replaces"/>).</para>
    /// <para>Versions 1-4 never build one: their fields run today's code unchanged.</para>
    /// </summary>
    public sealed class TerrainPipeline
    {
        /// <summary>Height stages: Base (1) to Overprints (5); colour stages: Base (1) to Glow (7).</summary>
        private const int StageCount = (int)Stage.Glow + 1;

        internal readonly Legacy Replaced;
        internal readonly SubstrateTerm[] Substrate;
        internal readonly HeightTerm[] Heights;
        /// <summary>Heights[HeightStart[s] .. HeightStart[s + 1]) run at stage s.</summary>
        internal readonly int[] HeightStart;
        /// <summary>The height terms of each stage (the same terms as <see cref="Heights"/>, one array per stage).</summary>
        internal readonly HeightTerm[][] StageHeights;
        internal readonly ColourTerm[] Colours;
        internal readonly int[] ColourStart;
        /// <summary>Biome claims, highest rank first (ties in composition order).</summary>
        internal readonly BiomeTerm[] Biomes;
        internal readonly MaterialTerm[] Materials;
        internal readonly GlowTerm[] Glows;
        internal readonly SiteSet? Provinces, Units, Plates;
        internal readonly bool LookUpProvinces, LookUpUnits, LookUpPlates;
        internal readonly bool HasSubstrate, HasHeights, HasColours;
        /// <summary>Bit s set: stage s has height terms (colour terms), so the field calls the stage only then.</summary>
        internal readonly int HeightStages, ColourStages;
        /// <summary>The colour stages run together after today's feature colours: Constructs, Craters and Fills.</summary>
        internal const int ConstructsToFills = (1 << (int)Stage.Constructs) | (1 << (int)Stage.Craters) | (1 << (int)Stage.Fills);
        /// <summary>Something composed can move a height: the field's heights go through the pipeline.</summary>
        internal readonly bool MovesHeights;
        /// <summary>Anything was composed or replaced: the field's samples go through the pipeline (else today's code runs).</summary>
        internal readonly bool Active;
        /// <summary>
        /// Nothing replaced and no substrate (no substrate term, no site lookup): the field's heights take the lean path, today's
        /// code with the height stages' hooks (<c>TerrainComposed.cs</c>, <c>RawHooked</c>). Set once at construction; only
        /// tests clear it (<see cref="UseGeneralPath"/>).
        /// </summary>
        internal bool Lean;
        /// <summary>
        /// Something composed acts on colour, biomes, glow or material (a term of those kinds, or the palette or polar caps
        /// replaced): samples go through the composed evaluation. Otherwise today's evaluation runs, with composed heights
        /// when <see cref="MovesHeights"/>, which then gives the same samples.
        /// </summary>
        internal readonly bool ColourSide;
        /// <summary>A feature reserved a mark slot: the field clears the marks for each vertex (a term writes only its own slots).</summary>
        internal readonly bool HasMarks;

        /// <summary>The legacy terms that make heights (the rest, the palette and the polar caps, only colour).</summary>
        internal const Legacy HeightTerms = Legacy.Continents | Legacy.RidgedRanges | Legacy.Craters | Legacy.Volcanoes | Legacy.Basins |
                                            Legacy.Canyons | Legacy.DuneSeas | Legacy.Mesas | Legacy.RiftValleys | Legacy.RayedCraters |
                                            Legacy.FrostVents | Legacy.LavaLakes;
        /// <summary>The legacy terms that only colour: the palette and the polar caps.</summary>
        internal const Legacy ColourTerms = Legacy.StylePalette | Legacy.PolarCaps;

        /// <summary>
        /// The legacy landforms (looks phase B6): mesas and rifts at stage 2 after today's constructs, the others after every
        /// feature height term (the dune seas' sand at stage 4, before the fills).
        /// </summary>
        internal const Legacy Landforms = Legacy.DuneSeas | Legacy.Mesas | Legacy.RiftValleys | Legacy.RayedCraters | Legacy.FrostVents |
                                          Legacy.LavaLakes;
        /// <summary>
        /// Something composed can move the ground today's landforms were placed on (a substrate term or site lookup, a height
        /// term at any stage, a replaced legacy height term other than a landform): their absolute levels are then read again
        /// from the composed ground (<c>TerrainComposed.cs</c>, <c>FollowLevels</c>).
        /// </summary>
        internal readonly bool MovesGround;
        /// <summary>The raw bounds through every stage (set once by the field that composed the pipeline).</summary>
        internal double RawMinM, RawMaxM;

        /// <summary>
        /// Per height term, the raw bounds of the heights it can meet (the stages before it): what its declared change is
        /// asked for (<see cref="HeightTerm.Change"/>). Set once by the field that composed the pipeline.
        /// </summary>
        internal readonly double[] HeightLow, HeightHigh;

        private readonly List<(double X, double Y, double Z)> _probes = new List<(double, double, double)>();
        private readonly List<string> _problems;
        private readonly int _biomeCategories;
        private readonly int _features, _marks;

        private static int _lastId;

        /// <summary>A number no other pipeline in the process has (the field's per-thread context is cleared when it changes).</summary>
        internal readonly int Id = System.Threading.Interlocked.Increment(ref _lastId);

        private TerrainPipeline(ComposeContext c, Legacy replaced, int features, int marks)
        {
            Replaced = replaced;
            _features = features;
            _marks = marks;
            _problems = new List<string>(c.Problems);
            var substrate = new List<SubstrateTerm>();
            var heights = new List<HeightTerm>[StageCount];
            var colours = new List<ColourTerm>[StageCount];
            for (int s = 0; s < StageCount; s++)
            {
                heights[s] = new List<HeightTerm>();
                colours[s] = new List<ColourTerm>();
            }
            var biomes = new List<BiomeTerm>();
            var materials = new List<MaterialTerm>();
            var glows = new List<GlowTerm>();
            // c.Terms is in composition order: features in registry order, each feature's terms in the order it added them.
            foreach (var (term, _) in c.Terms)
            {
                switch (term)
                {
                    case SubstrateTerm t:
                        substrate.Add(t);
                        break;
                    case HeightTerm t:
                        heights[(int)t.Stage].Add(t);
                        break;
                    case ColourTerm t:
                        colours[(int)t.Stage].Add(t);
                        break;
                    case BiomeTerm t:
                        biomes.Add(t);
                        break;
                    case MaterialTerm t:
                        materials.Add(t);
                        break;
                    case GlowTerm t:
                        glows.Add(t);
                        break;
                    default:
                        _problems.Add("unknown term type " + term.GetType().FullName);
                        break;
                }
            }
            Substrate = substrate.ToArray();
            Heights = Flatten(heights, out HeightStart);
            StageHeights = new HeightTerm[StageCount][];
            for (int st = 0; st < StageCount; st++) StageHeights[st] = heights[st].ToArray();
            HeightLow = new double[Heights.Length];
            HeightHigh = new double[Heights.Length];
            Colours = Flatten(colours, out ColourStart);
            // Highest rank first; a stable insertion sort keeps composition order among equal ranks.
            for (int i = 1; i < biomes.Count; i++)
            {
                BiomeTerm x = biomes[i];
                int j = i - 1;
                while (j >= 0 && biomes[j].Rank < x.Rank)
                {
                    biomes[j + 1] = biomes[j];
                    j--;
                }
                biomes[j + 1] = x;
            }
            Biomes = biomes.ToArray();
            foreach (BiomeTerm b in Biomes) _biomeCategories |= 1 << (int)b.Category;
            Materials = materials.ToArray();
            Glows = glows.ToArray();
            Provinces = c.SiteOf((int)SiteRole.Provinces);
            Units = c.SiteOf((int)SiteRole.Units);
            Plates = c.SiteOf((int)SiteRole.Plates);
            LookUpProvinces = Provinces != null && c.LooksUp((int)SiteRole.Provinces);
            LookUpUnits = Units != null && c.LooksUp((int)SiteRole.Units);
            LookUpPlates = Plates != null && c.LooksUp((int)SiteRole.Plates);
            HasSubstrate = Substrate.Length > 0 || LookUpProvinces || LookUpUnits || LookUpPlates;
            HasHeights = Heights.Length > 0;
            HasColours = Colours.Length > 0;
            for (int st = 0; st < StageCount; st++)
            {
                if (HeightStart[st + 1] > HeightStart[st]) HeightStages |= 1 << st;
                if (ColourStart[st + 1] > ColourStart[st]) ColourStages |= 1 << st;
            }
            MovesHeights = HasSubstrate || HasHeights || (replaced & HeightTerms) != 0;
            MovesGround = HasSubstrate || HasHeights || (replaced & HeightTerms & ~Landforms) != 0;
            Active = MovesHeights || HasColours || Biomes.Length > 0 || Materials.Length > 0 || Glows.Length > 0 || replaced != Legacy.None;
            Lean = replaced == Legacy.None && !HasSubstrate;
            ColourSide = HasColours || Biomes.Length > 0 || Materials.Length > 0 || Glows.Length > 0 || (replaced & ColourTerms) != 0;
            HasMarks = marks > 0;
            foreach (HeightTerm t in Heights) t.Probes(_probes);
            foreach (var p in _probes)
            {
                double n = p.X * p.X + p.Y * p.Y + p.Z * p.Z;
                if (double.IsNaN(n) || Math.Abs(n - 1) > 1e-6)
                {
                    _problems.Add("a probe is not a unit vector");
                    break;
                }
            }
        }

        /// <summary>
        /// The heights with the landforms <paramref name="skip"/> skipped (every landform, or the lava lakes), for reading the
        /// landforms' levels: with <paramref name="composed"/> this pipeline's substrate, site lookups, height terms of every
        /// stage and replacements (the ground today's younger landforms lie on); without, today's legacy terms alone (with
        /// every landform skipped, the field the levels were placed on). Never runs colours.
        /// </summary>
        private TerrainPipeline(TerrainPipeline p, bool composed, Legacy skip)
        {
            Replaced = (composed ? p.Replaced : Legacy.None) | skip;
            Substrate = composed ? p.Substrate : Array.Empty<SubstrateTerm>();
            Heights = p.Heights;
            HeightStart = p.HeightStart;
            StageHeights = p.StageHeights;
            HeightLow = p.HeightLow;
            HeightHigh = p.HeightHigh;
            HeightStages = composed ? p.HeightStages : 0;
            Colours = Array.Empty<ColourTerm>();
            ColourStart = new int[StageCount + 1];
            Biomes = Array.Empty<BiomeTerm>();
            Materials = Array.Empty<MaterialTerm>();
            Glows = Array.Empty<GlowTerm>();
            if (composed)
            {
                Provinces = p.Provinces;
                Units = p.Units;
                Plates = p.Plates;
                LookUpProvinces = p.LookUpProvinces;
                LookUpUnits = p.LookUpUnits;
                LookUpPlates = p.LookUpPlates;
            }
            HasSubstrate = Substrate.Length > 0 || LookUpProvinces || LookUpUnits || LookUpPlates;
            HasHeights = HeightStages != 0;
            MovesHeights = MovesGround = HasSubstrate || HasHeights || (Replaced & HeightTerms & ~Landforms) != 0;
            Active = true;
            Lean = Replaced == Legacy.None && !HasSubstrate;
            HasMarks = p.HasMarks;
            _problems = new List<string>();
            _features = p._features;
            _marks = p._marks;
        }

        /// <summary>
        /// Tests: the field's heights take the general path (<c>RawGeneral</c>) even where they could take the lean one, so the
        /// two can be compared bit for bit. Call it before the field is sampled; nothing else changes.
        /// </summary>
        internal void UseGeneralPath() => Lean = false;

        /// <summary>The composed ground without landforms (<see cref="TerrainPipeline(TerrainPipeline, bool, Legacy)"/>).</summary>
        internal TerrainPipeline WithoutLandforms() => new TerrainPipeline(this, true, Landforms);

        /// <summary>The composed ground the lava lakes lie on: every landform but the lakes, the youngest.</summary>
        internal TerrainPipeline WithoutLakes() => new TerrainPipeline(this, true, Legacy.LavaLakes);

        /// <summary>Today's ground the lava lakes lie on (with today's rayed craters' levels: read it before they move).</summary>
        internal TerrainPipeline TodayWithoutLakes() => new TerrainPipeline(this, false, Legacy.LavaLakes);

        /// <summary>
        /// The pipeline of <paramref name="spec"/> (version 5 or later) with <paramref name="registry"/>'s features. A
        /// feature that throws while composing, a record of a feature the registry does not hold, or one above its version,
        /// adds nothing and is listed in <see cref="Problems"/> (a body never fails to load because of one feature; the
        /// feature contract tests require no problems).
        /// </summary>
        internal static TerrainPipeline Compose(TerrainField field, SurfaceSpec spec, FeatureRegistry registry)
        {
            if (spec.Version < FeatureSet.FirstVersion) throw new ArgumentException("versions 1-4 never compose", nameof(spec));
            var c = new ComposeContext(field, spec);
            FeatureSet set = spec.FeatureSet;
            Legacy replaced = Legacy.None;
            int composed = 0;
            foreach (FeatureRecord r in set.Records)
                if (registry.Find(r.Number) == null) c.Problem("SF-" + r.Number + " is not in the registry");
            foreach (FeatureDef def in registry.Features) // stage, then SF number
            {
                FeatureRecord? r = set.Find(def.Number);
                if (r == null) continue;
                if (def.Info.Since > spec.Version)
                {
                    c.Problem(def + " is newer than surface version " + spec.Version);
                    continue;
                }
                c.Begin(def, r);
                try
                {
                    def.Compose(r, c);
                }
                catch (Exception e) when (!(e is OutOfMemoryException))
                {
                    c.Problem(def + " failed to compose: " + e.GetType().Name + ": " + e.Message);
                    c.Discard();
                    continue;
                }
                c.Commit();
                replaced |= def.Info.Replaces;
                composed++;
            }
            return new TerrainPipeline(c, Normalised(replaced), composed, c.MarksUsed);
        }

        internal void SetRawBounds(double lo, double hi)
        {
            RawMinM = lo;
            RawMaxM = hi;
        }

        /// <summary>Lists a problem found after composition (a term's declaration the field cannot use).</summary>
        internal void Problem(string why)
        {
            if (!_problems.Contains(why)) _problems.Add(why);
        }

        /// <summary>Caldera lava lakes sit in the volcanoes' calderas: replacing the volcanoes replaces them too.</summary>
        private static Legacy Normalised(Legacy r) => (r & Legacy.Volcanoes) != 0 ? r | Legacy.LavaLakes : r;

        private static T[] Flatten<T>(List<T>[] perStage, out int[] start)
        {
            start = new int[perStage.Length + 1];
            var all = new List<T>();
            for (int s = 0; s < perStage.Length; s++)
            {
                start[s] = all.Count;
                all.AddRange(perStage[s]);
            }
            start[perStage.Length] = all.Count;
            return all.ToArray();
        }

        /// <summary>Why the composition is incomplete (empty when every selected feature composed cleanly).</summary>
        public IReadOnlyList<string> Problems => _problems;

        /// <summary>Mark slots reserved.</summary>
        public int MarkCount => _marks;

        /// <summary>Features that composed.</summary>
        public int FeatureCount => _features;

        /// <summary>The legacy terms skipped on this body.</summary>
        public Legacy ReplacedTerms => Replaced;

        /// <summary>Terms of each kind (tests, previews, the census).</summary>
        public int SubstrateCount => Substrate.Length;
        public int HeightCount => Heights.Length;
        public int ColourCount => Colours.Length;
        public int BiomeCount => Biomes.Length;
        public int MaterialCount => Materials.Length;
        public int GlowCount => Glows.Length;

        /// <summary>The site set registered for <paramref name="role"/>, or null.</summary>
        public SiteSet? SitesOf(SiteRole role) => role == SiteRole.Provinces ? Provinces : role == SiteRole.Units ? Units : role == SiteRole.Plates ? Plates : null;

        /// <summary>Bytes held by the site sets and their cube maps.</summary>
        public int SiteBytes => (Provinces?.Bytes ?? 0) + (Units?.Bytes ?? 0) + (Plates?.Bytes ?? 0);

        /// <summary>The height terms' probes, in term order.</summary>
        public IReadOnlyList<(double X, double Y, double Z)> Probes => _probes;

        /// <summary>True when a biome term claims category <paramref name="c"/>.</summary>
        public bool Claims(BiomeCategory c) => (_biomeCategories & (1 << (int)c)) != 0;

        // ---- per vertex ----

        /// <summary>Stage 0 after the continent value: the site lookups, then the substrate terms; C clamped to [-1, 1].</summary>
        internal void RunSubstrate(ref FieldContext c)
        {
            if (LookUpProvinces) Provinces!.Find(c.X, c.Y, c.Z, ref c.Provinces);
            if (LookUpUnits) Units!.Find(c.X, c.Y, c.Z, ref c.Units);
            if (LookUpPlates) Plates!.Find(c.X, c.Y, c.Z, ref c.Plates);
            SubstrateTerm[] s = Substrate;
            for (int i = 0; i < s.Length; i++)
                if (s[i].Covers(c.X, c.Y, c.Z)) s[i].Apply(ref c);
            if (!(c.C >= -1)) c.C = -1; // NaN too
            else if (c.C > 1) c.C = 1;
        }

        /// <summary>The height terms of stage <paramref name="stage"/>.</summary>
        internal double RunHeights(int stage, ref FieldContext c, double h)
        {
            HeightTerm[] t = StageHeights[stage];
            for (int i = 0; i < t.Length; i++)
            {
                HeightTerm term = t[i];
                if (term.Covers(c.X, c.Y, c.Z)) h = term.Apply(ref c, h);
            }
            return h;
        }

        /// <summary>The colour terms of stages <paramref name="from"/> to <paramref name="to"/>.</summary>
        internal SurfaceColor RunColours(int from, int to, ref FieldContext c, SurfaceColor col)
        {
            ColourTerm[] t = Colours;
            for (int i = ColourStart[from], end = ColourStart[to + 1]; i < end; i++)
                if (t[i].Covers(c.X, c.Y, c.Z)) col = t[i].Apply(ref c, col);
            return col;
        }

        /// <summary>The biome claims ranked above <paramref name="rank"/>: the first that claims the point sets the category.</summary>
        internal bool RunBiomes(int rank, ref FieldContext c, ref BiomeCategory cat)
        {
            BiomeTerm[] t = Biomes;
            for (int i = 0; i < t.Length; i++)
            {
                if (t[i].Rank <= rank) return false;
                if (t[i].Covers(c.X, c.Y, c.Z) && t[i].Claims(ref c))
                {
                    cat = t[i].Category;
                    return true;
                }
            }
            return false;
        }

        internal double RunGlows(ref FieldContext c, double glow)
        {
            GlowTerm[] t = Glows;
            for (int i = 0; i < t.Length; i++)
                if (t[i].Covers(c.X, c.Y, c.Z)) glow = t[i].Apply(ref c, glow);
            return glow;
        }

        internal void RunMaterials(ref FieldContext c, ref GroundMaterial m)
        {
            MaterialTerm[] t = Materials;
            for (int i = 0; i < t.Length; i++)
                if (t[i].Covers(c.X, c.Y, c.Z)) t[i].Apply(ref c, ref m);
        }

        public override string ToString() =>
            FeatureCount + " features: " + SubstrateCount + " substrate, " + HeightCount + " height, " + ColourCount + " colour, " + BiomeCount +
            " biome, " + MaterialCount + " material, " + GlowCount + " glow terms; " + _marks + " marks; replaces " + Replaced +
            (Provinces != null ? "; provinces " + Provinces.Count : "") + (Units != null ? "; units " + Units.Count : "") +
            (Plates != null ? "; plates " + Plates.Count : "") + (_problems.Count > 0 ? "; " + _problems.Count + " problems" : "");
    }
}
