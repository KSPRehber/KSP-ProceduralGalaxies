using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.Persistence
{
    /// <summary>One body of the materialized system and the pool slot that shows it.</summary>
    public sealed class SlotAssignment
    {
        public SlotAssignment(int slot, KspBodySpec spec)
        {
            Slot = slot;
            Spec = spec;
        }

        public int Slot { get; }
        public KspBodySpec Spec { get; }
    }

    /// <summary>
    /// The system currently shown by the pool, with the exact values applied to each slot, so the skin can be re-applied
    /// on load without regenerating (save node <c>MATERIALIZED</c>). <c>mapperVersion</c> is the KSP mapping rules its bodies
    /// were mapped with, which vessels parked from it are pinned to (<see cref="SurfacePins"/>); records saved before it
    /// (surface features wave 0, W3) read as <see cref="SystemPin.UnrecordedMapperVersion"/>.
    /// </summary>
    public sealed class MaterializedSystem
    {
        public const string NodeName = "MATERIALIZED";

        public MaterializedSystem(Vbid systemId, string profile, int generatorVersion, int mapperVersion, IReadOnlyList<SlotAssignment> bodies)
        {
            SystemId = systemId;
            Profile = profile;
            GeneratorVersion = generatorVersion;
            MapperVersion = mapperVersion;
            Bodies = bodies;
        }

        public Vbid SystemId { get; }
        public string Profile { get; }
        public int GeneratorVersion { get; }
        /// <summary>The KSP mapping rules (<see cref="KspMapper.Version"/>) its bodies were mapped with, as recorded.</summary>
        public int MapperVersion { get; }
        /// <summary>In apply order: parents before children.</summary>
        public IReadOnlyList<SlotAssignment> Bodies { get; }

        public ConfigNode Save()
        {
            var n = new ConfigNode(NodeName);
            n.AddValue("system", SystemId.ToString());
            n.AddValue("profile", Profile ?? "Stock");
            n.AddValue("generatorVersion", GeneratorVersion);
            n.AddValue("mapperVersion", MapperVersion);
            foreach (SlotAssignment a in Bodies)
            {
                ConfigNode b = BodySpecCodec.Save(a.Spec);
                b.AddValue("slot", a.Slot.ToString(CultureInfo.InvariantCulture));
                n.AddNode(b);
            }
            return n;
        }

        /// <summary>Reads a <c>MATERIALIZED</c> node; null (with every problem logged) if any body fails to decode.</summary>
        public static MaterializedSystem Load(ConfigNode n)
        {
            if (n == null) return null;
            if (!Vbid.TryParse(n.GetValue("system"), out Vbid system))
            {
                Log.Error("MATERIALIZED: bad system id '" + n.GetValue("system") + "'");
                return null;
            }
            int generatorVersion = 0;
            n.TryGetValue("generatorVersion", ref generatorVersion);
            int mapperVersion = SystemPin.ReadMapperVersion(n.GetValue("mapperVersion"));

            var bodies = new List<SlotAssignment>();
            bool ok = true;
            foreach (ConfigNode b in n.GetNodes(BodySpecCodec.NodeName))
            {
                int slot = -1;
                if (!b.TryGetValue("slot", ref slot) || slot < 0)
                {
                    Log.Error("MATERIALIZED " + system + ": body " + b.GetValue("id") + " has no slot");
                    ok = false;
                    continue;
                }
                KspBodySpec spec = BodySpecCodec.Load(b, out string error);
                if (spec == null)
                {
                    Log.Error("MATERIALIZED " + system + ": body " + b.GetValue("id") + " unreadable: " + error);
                    ok = false;
                    continue;
                }
                bodies.Add(new SlotAssignment(slot, spec));
            }
            return ok ? new MaterializedSystem(system, n.GetValue("profile"), generatorVersion, mapperVersion, bodies) : null;
        }
    }
}
