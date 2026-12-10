using System.Collections.Generic;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.Persistence
{
    /// <summary>
    /// VESSEL nodes taken out of the flight state, grouped by the system (star VBID) they belong to.
    /// Save format: <c>PARKED { SYSTEM { id = &lt;star VBID&gt;  surfaceVersion = n  mapperVersion = m  VESSEL { ... ORBIT { PG_BODY
    /// PG_SLOT, no REF } } } }</c>. The ORBIT REF is removed while parked: a parked vessel is identified only by its VBID-relative
    /// orbit. <c>surfaceVersion</c> and <c>mapperVersion</c> are the terrain and KSP mapping rules the system had when its vessels
    /// were parked (<see cref="SystemPin"/>, <see cref="SurfacePins"/>); systems parked before the first existed (looks phase B2)
    /// read as surface version 1, before the second (surface features wave 0, W3) as mapper version 5
    /// (<see cref="SystemPin.UnrecordedMapperVersion"/>).
    /// <para>Since P4 step 7 (owner O12, "per system") a SYSTEM node also keeps the progress records of the system's bodies
    /// while it is not loaded: <c>PROGRESS { BODY { id = &lt;body VBID&gt;  slot = PGSlotNN  TREE { stock's
    /// Progress/&lt;body&gt; node } } }</c> (<see cref="ProgressRecords"/>). A system can have progress and no vessels.</para>
    /// </summary>
    public sealed class ParkedVesselStore
    {
        public const string NodeName = "PARKED";
        private const string SystemNode = "SYSTEM";

        private readonly Dictionary<string, List<ConfigNode>> bySystem = new Dictionary<string, List<ConfigNode>>();
        private readonly Dictionary<string, SystemPin> pins = new Dictionary<string, SystemPin>();
        private readonly Dictionary<string, Dictionary<string, ConfigNode>> progress = new Dictionary<string, Dictionary<string, ConfigNode>>();
        private const string ProgressNode = "PROGRESS";
        private const string BodyNode = "BODY";

        /// <summary>
        /// The terrain and mapping rules <paramref name="system"/>'s parked vessels were parked on (as recorded: possibly a version
        /// this build cannot run, see <see cref="SystemPin.OrCurrent"/>), or null when none are parked there.
        /// </summary>
        public SystemPin? PinOf(Vbid system) =>
            system != null && bySystem.ContainsKey(system.ToString()) && pins.TryGetValue(system.ToString(), out SystemPin p) ? p : (SystemPin?)null;

        /// <summary>Records the rules of <paramref name="system"/> unless some are already recorded for its parked vessels.</summary>
        public void Pin(Vbid system, SystemPin pin)
        {
            if (system != null && !pins.ContainsKey(system.ToString())) pins[system.ToString()] = pin;
        }

        public int Count
        {
            get
            {
                int n = 0;
                foreach (var list in bySystem.Values) n += list.Count;
                return n;
            }
        }

        public IEnumerable<string> Systems => bySystem.Keys;

        /// <summary>Every parked VESSEL node, all systems.</summary>
        public IEnumerable<ConfigNode> AllVessels
        {
            get
            {
                foreach (List<ConfigNode> list in bySystem.Values)
                    foreach (ConfigNode v in list) yield return v;
            }
        }

        /// <summary>Every parked VESSEL node in a saved scenario node (the format <see cref="Save"/> writes), unparsed.</summary>
        public static IEnumerable<ConfigNode> VesselNodes(ConfigNode parent)
        {
            ConfigNode root = parent?.GetNode(NodeName);
            if (root == null) yield break;
            foreach (ConfigNode sys in root.GetNodes(SystemNode))
                foreach (ConfigNode v in sys.GetNodes("VESSEL")) yield return v;
        }

        public void Add(Vbid system, ConfigNode vessel)
        {
            string key = system.ToString();
            if (!bySystem.TryGetValue(key, out List<ConfigNode> list)) bySystem[key] = list = new List<ConfigNode>();
            list.Add(vessel);
        }

        /// <summary>The parked vessels of a system (live list; do not modify while iterating a restore).</summary>
        public IReadOnlyList<ConfigNode> Get(Vbid system) =>
            system != null && bySystem.TryGetValue(system.ToString(), out List<ConfigNode> list) ? list : (IReadOnlyList<ConfigNode>)new ConfigNode[0];

        public bool Remove(Vbid system, ConfigNode vessel)
        {
            if (system == null || !bySystem.TryGetValue(system.ToString(), out List<ConfigNode> list)) return false;
            bool removed = list.Remove(vessel);
            if (list.Count == 0)
            {
                bySystem.Remove(system.ToString());
                pins.Remove(system.ToString());
            }
            return removed;
        }

        // ------------------------------------------------------------------ progress records (P4 step 7, O12)

        /// <summary>Systems that have parked progress records.</summary>
        public IEnumerable<string> ProgressSystems => progress.Keys;

        /// <summary>How many bodies of <paramref name="system"/> have parked progress records.</summary>
        public int ProgressCount(Vbid system) =>
            system != null && progress.TryGetValue(system.ToString(), out Dictionary<string, ConfigNode> b) ? b.Count : 0;

        /// <summary>The parked records of <paramref name="system"/>: body VBID to its <c>BODY</c> node (live; read only).</summary>
        public IReadOnlyDictionary<string, ConfigNode> ProgressOf(Vbid system) =>
            system != null && progress.TryGetValue(system.ToString(), out Dictionary<string, ConfigNode> b)
                ? b
                : (IReadOnlyDictionary<string, ConfigNode>)new Dictionary<string, ConfigNode>();

        /// <summary>
        /// Keeps <paramref name="tree"/> (stock's node for one body, as <c>ProgressNode.Save</c> writes it) as the record of
        /// <paramref name="body"/> in <paramref name="system"/>, replacing an older one. <paramref name="slot"/> is the slot it
        /// was shown in, for people reading the save.
        /// </summary>
        public void ParkProgress(Vbid system, Vbid body, string slot, ConfigNode tree)
        {
            if (system == null || body == null || tree == null) return;
            string key = system.ToString();
            if (!progress.TryGetValue(key, out Dictionary<string, ConfigNode> bodies)) progress[key] = bodies = new Dictionary<string, ConfigNode>();
            var node = new ConfigNode(BodyNode);
            node.AddValue("id", body.ToString());
            if (!string.IsNullOrEmpty(slot)) node.AddValue("slot", slot);
            ConfigNode copy = tree.CreateCopy();
            copy.name = "TREE";
            node.AddNode(copy);
            bodies[body.ToString()] = node;
        }

        /// <summary>
        /// Takes the record of <paramref name="body"/> in <paramref name="system"/> out of the store and returns its stock node
        /// (the <c>TREE</c>), or null when there is none.
        /// </summary>
        public ConfigNode TakeProgress(Vbid system, Vbid body)
        {
            if (system == null || body == null || !progress.TryGetValue(system.ToString(), out Dictionary<string, ConfigNode> bodies)) return null;
            if (!bodies.TryGetValue(body.ToString(), out ConfigNode node)) return null;
            bodies.Remove(body.ToString());
            if (bodies.Count == 0) progress.Remove(system.ToString());
            return node.GetNode("TREE");
        }

        public void Save(ConfigNode parent)
        {
            if (bySystem.Count == 0 && progress.Count == 0) return;
            ConfigNode root = parent.AddNode(NodeName);
            var keys = new List<string>(bySystem.Keys);
            foreach (string k in progress.Keys)
                if (!bySystem.ContainsKey(k)) keys.Add(k);
            foreach (string key in keys)
            {
                ConfigNode sys = root.AddNode(SystemNode);
                sys.AddValue("id", key);
                if (pins.TryGetValue(key, out SystemPin pinned))
                {
                    sys.AddValue("surfaceVersion", pinned.SurfaceVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    sys.AddValue("mapperVersion", pinned.MapperVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
                if (bySystem.TryGetValue(key, out List<ConfigNode> vessels))
                    foreach (ConfigNode v in vessels) sys.AddNode(v.CreateCopy());
                if (progress.TryGetValue(key, out Dictionary<string, ConfigNode> bodies) && bodies.Count > 0)
                {
                    ConfigNode p = sys.AddNode(ProgressNode);
                    foreach (ConfigNode b in bodies.Values) p.AddNode(b.CreateCopy());
                }
            }
        }

        private void LoadProgress(string key, ConfigNode sys)
        {
            foreach (ConfigNode p in sys.GetNodes(ProgressNode))
                foreach (ConfigNode b in p.GetNodes(BodyNode))
                {
                    string id = b.GetValue("id");
                    if (string.IsNullOrEmpty(id)) continue;
                    if (!progress.TryGetValue(key, out Dictionary<string, ConfigNode> bodies)) progress[key] = bodies = new Dictionary<string, ConfigNode>();
                    bodies[id] = b.CreateCopy();
                }
        }

        public void Load(ConfigNode parent)
        {
            bySystem.Clear();
            pins.Clear();
            progress.Clear();
            ConfigNode root = parent.GetNode(NodeName);
            if (root == null) return;
            foreach (ConfigNode sys in root.GetNodes(SystemNode))
            {
                if (!Vbid.TryParse(sys.GetValue("id"), out Vbid id))
                {
                    Log.Error("PARKED: system with bad id '" + sys.GetValue("id") + "' and " + sys.GetNodes("VESSEL").Length +
                              " vessels kept verbatim but unusable");
                    // Keep the data under its raw key so it is written back unchanged rather than lost.
                    bySystem[sys.GetValue("id") ?? "?"] = new List<ConfigNode>();
                    foreach (ConfigNode v in sys.GetNodes("VESSEL")) bySystem[sys.GetValue("id") ?? "?"].Add(v.CreateCopy());
                    LoadProgress(sys.GetValue("id") ?? "?", sys);
                    continue;
                }
                foreach (ConfigNode v in sys.GetNodes("VESSEL")) Add(id, v.CreateCopy());
                LoadProgress(id.ToString(), sys);
                // Parked before surface versions were recorded: the terrain then was version 1; before mapper versions were: the
                // mapping then was version 5, which every system had been mapped with since. A system with only progress records
                // pins nothing: its vessels, when parked later, pin the rules of that time.
                if (sys.GetNodes("VESSEL").Length > 0)
                    Pin(id, new SystemPin(
                        int.TryParse(sys.GetValue("surfaceVersion"), System.Globalization.NumberStyles.Integer,
                            System.Globalization.CultureInfo.InvariantCulture, out int pinned) ? pinned : 1,
                        SystemPin.ReadMapperVersion(sys.GetValue("mapperVersion"))));
            }
        }
    }
}
