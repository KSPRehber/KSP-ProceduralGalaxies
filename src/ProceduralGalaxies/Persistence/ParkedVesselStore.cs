using System.Collections.Generic;
using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.Persistence
{
    /// <summary>
    /// VESSEL nodes taken out of the flight state, grouped by the system (star VBID) they belong to.
    /// Save format: <c>PARKED { SYSTEM { id = &lt;star VBID&gt;  VESSEL { ... ORBIT { PG_BODY PG_SLOT, no REF } } } }</c>.
    /// The ORBIT REF is removed while parked: a parked vessel is identified only by its VBID-relative orbit.
    /// </summary>
    public sealed class ParkedVesselStore
    {
        public const string NodeName = "PARKED";
        private const string SystemNode = "SYSTEM";

        private readonly Dictionary<string, List<ConfigNode>> bySystem = new Dictionary<string, List<ConfigNode>>();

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
            if (list.Count == 0) bySystem.Remove(system.ToString());
            return removed;
        }

        public void Save(ConfigNode parent)
        {
            if (bySystem.Count == 0) return;
            ConfigNode root = parent.AddNode(NodeName);
            foreach (var kv in bySystem)
            {
                ConfigNode sys = root.AddNode(SystemNode);
                sys.AddValue("id", kv.Key);
                foreach (ConfigNode v in kv.Value) sys.AddNode(v.CreateCopy());
            }
        }

        public void Load(ConfigNode parent)
        {
            bySystem.Clear();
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
                    continue;
                }
                foreach (ConfigNode v in sys.GetNodes("VESSEL")) Add(id, v.CreateCopy());
            }
        }
    }
}
