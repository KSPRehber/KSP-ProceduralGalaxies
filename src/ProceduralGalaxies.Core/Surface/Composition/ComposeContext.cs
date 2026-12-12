using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Surface.Features;

namespace ProceduralGalaxies.Core.Surface.Composition
{
    /// <summary>
    /// What a feature sees while it composes its terms (<see cref="FeatureDef.Compose"/>), once per body when the body's
    /// <see cref="TerrainField"/> is built: the spec, its feature set and character, placement helpers that read today's
    /// terrain, and the calls that add terms, reserve marks and register site sets. Features compose in registry order
    /// (stage, then SF number), so a feature reads the site sets of features of earlier stages.
    /// <para>Composition runs on whatever thread builds the field (the main thread in <c>TerrainPrep</c>): keep it within the
    /// constructor budget (1 ms per body under Mono for everything) and deterministic (draw only from the record's seed).</para>
    /// </summary>
    public sealed class ComposeContext
    {
        private readonly TerrainField _field;
        private readonly List<string> _problems = new List<string>();
        private readonly SiteSet?[] _sites = new SiteSet?[3];
        private readonly bool[] _lookUp = new bool[3];
        private readonly List<(Term Term, int Order)> _staged = new List<(Term, int)>();
        private readonly List<(Term Term, int Order)> _terms = new List<(Term, int)>();
        private int _marks, _order;
        private FeatureDef? _feature;
        private FeatureRecord? _record;
        private SiteSet?[]? _stagedSites;

        internal ComposeContext(TerrainField field, SurfaceSpec spec)
        {
            _field = field;
            Spec = spec;
        }

        public SurfaceSpec Spec { get; }

        /// <summary>The terrain rules version (5 or later: versions 1-4 never compose).</summary>
        public int Version => Spec.Version;

        /// <summary>
        /// KSP radius in metres. Lengths on the terrain are KSP metres, and so are the records' values: the spec holds the set
        /// scaled from the real body by the radius ratio and the relief fit (<see cref="FeatureSet.Scaled"/>, research 30 §4.0).
        /// </summary>
        public double RadiusM => Spec.RadiusM;

        public FeatureSet Features => Spec.FeatureSet;

        public BodyCharacter Character => Spec.FeatureSet.Character;

        /// <summary>The feature composing now.</summary>
        public FeatureDef Feature => _feature ?? throw new InvalidOperationException("no feature is composing");

        /// <summary>Its record on this body.</summary>
        public FeatureRecord Record => _record ?? throw new InvalidOperationException("no feature is composing");

        /// <summary>A seed for the composing feature's terms: its record's seed combined with <paramref name="tag"/>.</summary>
        public ulong Seed(ulong tag) => AddressHash.Combine(Record.Seed, tag);

        /// <summary>
        /// Today's continent value at unit direction (x, y, z), -1 to 1 (before any substrate term): the large-scale relief
        /// that places lows and highs (dune seas in the lows, mesas on eroded uplands).
        /// </summary>
        public double ContinentValue(double x, double y, double z) => _field.ContinentValueAt(x, y, z);

        /// <summary>
        /// Today's raw terrain height at unit direction (x, y, z), in the metres height terms work in (before the sea-level
        /// offset): every legacy term included, replaced ones too, no feature terms, not clamped. For fill levels and
        /// placement against the ground around. Only while composing.
        /// </summary>
        public double LegacyRawHeight(double x, double y, double z) => _field.LegacyRawHeightAt(x, y, z);

        /// <summary>Today's raw bounds (every legacy term, no feature terms): only while composing.</summary>
        public double LegacyRawMinM => _field.LegacyRawBound(false);

        /// <summary>Today's highest raw height: only while composing.</summary>
        public double LegacyRawMaxM => _field.LegacyRawBound(true);

        /// <summary>
        /// Reserves one of the 12 <see cref="FeatureMarks"/> slots for the composing feature; -1 when none is left (the slot then
        /// reads 0 and ignores writes, and the field lists a composition problem). Slots go in composition order.
        /// </summary>
        public int Mark()
        {
            if (_feature == null) throw new InvalidOperationException("no feature is composing");
            if (_marks >= FeatureMarks.Slots)
            {
                _problems.Add(_feature + ": no mark slot left (" + FeatureMarks.Slots + " in use)");
                return -1;
            }
            return _marks++;
        }

        public void Add(SubstrateTerm term) => Keep(term);
        public void Add(HeightTerm term) => Keep(term);
        public void Add(ColourTerm term) => Keep(term);
        public void Add(BiomeTerm term) => Keep(term);
        public void Add(MaterialTerm term) => Keep(term);
        public void Add(GlowTerm term) => Keep(term);

        /// <summary>
        /// Registers the body's site set for <paramref name="role"/> (one per role per body). With <paramref name="lookUp"/>
        /// the pipeline finds the sites at each vertex's direction into <see cref="FieldContext.Provinces"/> (or Units, Plates)
        /// before any substrate term runs; without it the registering feature's substrate term looks them up itself (at a
        /// warped position, say).
        /// </summary>
        public void Sites(SiteRole role, SiteSet set, bool lookUp = true)
        {
            if (set == null) throw new ArgumentNullException(nameof(set));
            if (_feature == null) throw new InvalidOperationException("no feature is composing");
            int r = (int)role;
            if (r < 0 || r >= _sites.Length) throw new ArgumentOutOfRangeException(nameof(role));
            if (_sites[r] != null || (_stagedSites != null && _stagedSites[r] != null))
                throw new InvalidOperationException("the " + role + " site set is already registered");
            _stagedSites ??= new SiteSet?[_sites.Length];
            _stagedSites[r] = set;
            _lookUp[r] = lookUp;
        }

        /// <summary>The site set registered for <paramref name="role"/> by an earlier feature, or null.</summary>
        public SiteSet? SitesOf(SiteRole role) => (int)role >= 0 && (int)role < _sites.Length ? _sites[(int)role] : null;

        private void Keep(Term term)
        {
            if (term == null) throw new ArgumentNullException(nameof(term));
            if (_feature == null) throw new InvalidOperationException("no feature is composing");
            _staged.Add((term, _order++));
        }

        // ---- driven by TerrainPipeline ----

        internal IReadOnlyList<string> Problems => _problems;
        internal int MarksUsed => _marks;
        internal IReadOnlyList<(Term Term, int Order)> Terms => _terms;
        internal SiteSet? SiteOf(int role) => _sites[role];
        internal bool LooksUp(int role) => _lookUp[role];

        internal void Problem(string text) => _problems.Add(text);

        internal void Begin(FeatureDef feature, FeatureRecord record)
        {
            _feature = feature;
            _record = record;
            _staged.Clear();
            _stagedSites = null;
        }

        /// <summary>Keeps what the feature added.</summary>
        internal void Commit()
        {
            _terms.AddRange(_staged);
            if (_stagedSites != null)
                for (int r = 0; r < _sites.Length; r++)
                    if (_stagedSites[r] != null) _sites[r] = _stagedSites[r];
            End();
        }

        /// <summary>Drops what the feature added (it failed); its mark slots stay reserved, unused.</summary>
        internal void Discard()
        {
            if (_stagedSites != null)
                for (int r = 0; r < _lookUp.Length; r++)
                    if (_stagedSites[r] != null) _lookUp[r] = false;
            End();
        }

        private void End()
        {
            _staged.Clear();
            _stagedSites = null;
            _feature = null;
            _record = null;
        }
    }
}
