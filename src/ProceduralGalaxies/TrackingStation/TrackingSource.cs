using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using KSP.Localization;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;
using ProceduralGalaxies.Core.Tracking;
using ProceduralGalaxies.Persistence;
using ProceduralGalaxies.Pool;

namespace ProceduralGalaxies.TrackingStation
{
    /// <summary>A parked vessel read from its VESSEL node in the save's <c>PARKED/SYSTEM</c> (read-only).</summary>
    internal sealed class ParkedVessel
    {
        public ConfigNode Node;
        public Vbid Body, System;
        public Guid Pid;
        public string Key, Name, LandedAt, DisplayLandedAt;
        public int Type, Discovery;
        public TrackingSituation Situation;
        public double ParkedUt = double.NaN;

        public bool Owned => Discovery == TrackingTypes.DiscoveryOwned;

        /// <summary>Null when the node names no readable body (it then cannot be listed under a system).</summary>
        internal static ParkedVessel Read(ConfigNode node)
        {
            ConfigNode orbit = node?.GetNode("ORBIT");
            if (orbit == null || !Vbid.TryParse(orbit.GetValue(VbidStamping.KeyBody), out Vbid body)) return null;
            var p = new ParkedVessel
            {
                Node = node,
                Body = body,
                System = VbidStamping.SystemOf(body),
                Pid = VbidStamping.ReadPid(node),
                Type = TrackingTypes.ParseVesselType(node.GetValue("type")),
                Situation = TrackingTypes.ParseSituation(node.GetValue("sit")),
                LandedAt = node.GetValue("landedAt") ?? "",
                DisplayLandedAt = node.GetValue("displaylandedAt") ?? "",
                Discovery = TrackingTypes.DiscoveryOwned,
            };
            p.Key = p.Pid != Guid.Empty ? p.Pid.ToString("N") : "parked-" + (node.GetValue("persistentId") ?? node.GetValue("name") ?? "?");
            string name = node.GetValue("name") ?? "";
            try
            {
                p.Name = Localizer.Format(name); // stock craft names can be #autoLOC tags
            }
            catch (Exception)
            {
                p.Name = name;
            }
            if (double.TryParse(node.GetValue("PG_PARKED_UT"), NumberStyles.Float, CultureInfo.InvariantCulture, out double ut)) p.ParkedUt = ut;
            ConfigNode discovery = node.GetNode("DISCOVERY");
            int state = TrackingTypes.DiscoveryOwned;
            if (discovery != null && discovery.TryGetValue("state", ref state)) p.Discovery = state;
            return p;
        }
    }

    /// <summary>
    /// Names of parked systems' bodies, generated on a worker from the save's seed (Core only) and kept for the scene. Until a
    /// system is generated, its bodies read as their catalogue designation (<see cref="TrackingNames.CatalogName"/>).
    /// Main thread, except the generation task.
    /// </summary>
    internal sealed class SystemNames
    {
        private readonly Dictionary<string, Dictionary<string, string>> done = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        private readonly Dictionary<string, Task<Dictionary<string, string>>> pending =
            new Dictionary<string, Task<Dictionary<string, string>>>(StringComparer.Ordinal);
        private readonly List<string> finished = new List<string>();

        internal string Name(Vbid id)
        {
            if (id == null) return "?";
            Vbid system = VbidStamping.SystemOf(id);
            string key = system.ToString();
            if (done.TryGetValue(key, out Dictionary<string, string> names))
                return names != null && names.TryGetValue(id.ToString(), out string n) ? n : TrackingNames.CatalogName(id);
            if (!pending.ContainsKey(key)) Start(system, key);
            return TrackingNames.CatalogName(id);
        }

        private void Start(Vbid system, string key)
        {
            UI.GalaxyContext ctx = UI.GalaxyContext.Get();
            // Generated stars and the galactic centre through the shared resolver (deep-sky plan DS9); home has stock names.
            Core.Systems.GalaxyObjectKind kind = ctx != null ? Core.Systems.GalaxyObjects.KindOf(ctx.Stars, system) : Core.Systems.GalaxyObjectKind.Unknown;
            if (kind != Core.Systems.GalaxyObjectKind.Generated && kind != Core.Systems.GalaxyObjectKind.Centre)
            {
                done[key] = null; // not this galaxy's star: designations only
                return;
            }
            Core.Generation.SectorGenerator stars = ctx.Stars;
            Core.Systems.SystemGenerator systems = ctx.Systems;
            Core.Generation.RegionMap regions = ctx.Regions;
            pending[key] = Task.Run(() => Core.Systems.GalaxyObjects.TrySystem(stars, systems, regions, system, out Core.Systems.StarSystemData sys) && sys != null
                ? TrackingNames.Collect(sys) : null);
        }

        /// <summary>Takes finished generations; true when any finished (names changed).</summary>
        internal bool Poll()
        {
            if (pending.Count == 0) return false;
            finished.Clear();
            foreach (var kv in pending)
                if (kv.Value.IsCompleted) finished.Add(kv.Key);
            foreach (string key in finished)
            {
                Task<Dictionary<string, string>> t = pending[key];
                pending.Remove(key);
                if (t.IsFaulted) Log.Warn("Tracking Station: naming " + key + " failed: " + t.Exception?.GetBaseException().Message);
                done[key] = t.IsFaulted ? null : t.Result;
            }
            return finished.Count > 0;
        }
    }

    /// <summary>
    /// Builds the Core inputs of the Tracking Station list (<see cref="TrackingTree"/>) from KSP: every live vessel stock's
    /// list would show (state vectors known, <c>SpaceTracking.buildVesselsList</c>), typed by stock's own filter, and every
    /// parked vessel of the save, typed by the same rules (<see cref="TrackingTypes"/>). Stars and bodies are keyed by VBID
    /// text; Kerbol by <c>HomeSystem.Id(seed)</c> and its bodies by <c>stock/&lt;bodyName&gt;</c>, as vessel stamps write them.
    /// Names are the ones KSP shows: live bodies' display names, and for parked ones the generated names. Main thread.
    /// </summary>
    internal sealed class TrackingSource
    {
        internal readonly List<TrackedStar> Stars = new List<TrackedStar>();
        internal readonly List<TrackedBody> Bodies = new List<TrackedBody>();
        internal readonly List<TrackedVessel> Vessels = new List<TrackedVessel>();

        private readonly Dictionary<string, TrackedStar> starByKey = new Dictionary<string, TrackedStar>(StringComparer.Ordinal);
        private readonly Dictionary<string, TrackedBody> bodyByKey = new Dictionary<string, TrackedBody>(StringComparer.Ordinal);
        private readonly Dictionary<CelestialBody, TrackedBody> liveBodies = new Dictionary<CelestialBody, TrackedBody>();
        private readonly Dictionary<ConfigNode, ParkedVessel> parkedCache = new Dictionary<ConfigNode, ParkedVessel>();
        private readonly HashSet<ConfigNode> seen = new HashSet<ConfigNode>();
        private readonly List<ConfigNode> stale = new List<ConfigNode>();
        private readonly SystemNames names = new SystemNames();

        /// <summary>Kerbol's star key.</summary>
        internal string HomeKey { get; private set; } = "home";

        internal bool PollNames() => names.Poll();

        /// <summary>The display name of a system's star: the loaded star's, or the generated one.</summary>
        internal string SystemName(Vbid system)
        {
            if (system == null) return "?";
            if (HomeSystem.IsHome(system)) return HomeName();
            LoadedSystem loaded = LoadedSystems.Find(system);
            return loaded != null ? loaded.Name : names.Name(system);
        }

        internal static string HomeName() =>
            Planetarium.fetch != null && Planetarium.fetch.Sun != null ? LoadedSystems.BodyName(Planetarium.fetch.Sun) : "Kerbol";

        internal static string HomeKeyFor(GalaxyScenario sc) => sc != null && sc.IsInitialized ? HomeSystem.Id(sc.Seed).ToString() : "home";

        internal void Refresh(GalaxyScenario sc, double nowUt)
        {
            Stars.Clear();
            Bodies.Clear();
            Vessels.Clear();
            starByKey.Clear();
            bodyByKey.Clear();
            liveBodies.Clear();
            HomeKey = HomeKeyFor(sc);
            // Stock's toggles; without its filter bar, stock shows every type (CheckAgainstFilter), and so do we.
            int typeFilter = MapViewFiltering.Instance != null ? (int)MapViewFiltering.vesselTypeFilter : -1;

            AddStar(new TrackedStar(HomeKey, HomeName(), StarPlace.Home));
            foreach (LoadedSystem s in LoadedSystems.All())
                AddStar(new TrackedStar(s.Star.ToString(), s.Name, StarPlace.Loaded, double.NaN, s.Group));

            if (FlightGlobals.Vessels != null)
                foreach (Vessel v in FlightGlobals.Vessels)
                {
                    if (v == null || v.mainBody == null || v.DiscoveryInfo == null) continue;
                    if (!v.DiscoveryInfo.HaveKnowledgeAbout(DiscoveryLevels.StateVectors)) continue; // stock lists only these
                    // Flying plan step 4: a ship in deep space is listed under the star it is near ("Near Ilos").
                    string drifting = null;
                    TrackedBody body = OriginRoot.IsOrigin(v.mainBody) ? DrifterBody(v, out drifting) : null;
                    if (body == null) body = LiveBody(v.mainBody);
                    bool shown;
                    try
                    {
                        shown = MapViewFiltering.CheckAgainstFilter(v);
                    }
                    catch (Exception)
                    {
                        shown = true;
                    }
                    Vessels.Add(new TrackedVessel(v.id.ToString("N"), VesselName(v), (int)v.vesselType, body.StarKey, body.Key, false, drifting ?? LiveStatus(v), shown, v));
                }

            if (sc != null)
            {
                seen.Clear();
                var leftUt = new Dictionary<string, double>(StringComparer.Ordinal);
                foreach (ConfigNode node in sc.Parked.AllVessels)
                {
                    seen.Add(node);
                    if (!parkedCache.TryGetValue(node, out ParkedVessel p)) parkedCache[node] = p = ParkedVessel.Read(node);
                    if (p == null || !TrackingTypes.Tracked(p.Discovery)) continue;
                    string starKey = p.System.ToString();
                    if (!double.IsNaN(p.ParkedUt) && (!leftUt.TryGetValue(starKey, out double t) || p.ParkedUt > t)) leftUt[starKey] = p.ParkedUt;
                    TrackedBody body = ParkedBody(p.Body, starKey);
                    bool shown = TrackingTypes.Shows(p.Type, TrackingTypes.AppearanceKnown(p.Discovery), typeFilter);
                    Vessels.Add(new TrackedVessel(p.Key, p.Name, p.Type, starKey, body.Key, true, TrackingText.ParkedStatus(ParkedStatus(p)), shown, p));
                }
                stale.Clear();
                foreach (ConfigNode n in parkedCache.Keys)
                    if (!seen.Contains(n)) stale.Add(n);
                foreach (ConfigNode n in stale) parkedCache.Remove(n);
                foreach (var kv in leftUt)
                    if (!starByKey.ContainsKey(kv.Key) && Vbid.TryParse(kv.Key, out Vbid sys))
                        AddStar(new TrackedStar(kv.Key, names.Name(sys), StarPlace.Parked, kv.Value));
                // Systems whose parked vessels carry no park time.
                foreach (TrackedVessel v in Vessels)
                    if (v.Parked && !starByKey.ContainsKey(v.StarKey) && Vbid.TryParse(v.StarKey, out Vbid sys2))
                        AddStar(new TrackedStar(v.StarKey, names.Name(sys2), StarPlace.Parked));
            }
        }

        /// <summary>The parked vessel with list key <paramref name="key"/> (its pid), or null.</summary>
        internal ParkedVessel FindParked(string key)
        {
            if (key == null) return null;
            foreach (ParkedVessel p in parkedCache.Values)
                if (p != null && p.Key == key) return p;
            return null;
        }

        private void AddStar(TrackedStar s)
        {
            if (starByKey.ContainsKey(s.Key)) return;
            starByKey[s.Key] = s;
            Stars.Add(s);
        }

        private TrackedBody AddBody(TrackedBody b)
        {
            if (bodyByKey.TryGetValue(b.Key, out TrackedBody have)) return have;
            bodyByKey[b.Key] = b;
            Bodies.Add(b);
            return b;
        }

        private TrackedBody LiveBody(CelestialBody body)
        {
            if (liveBodies.TryGetValue(body, out TrackedBody known)) return known;
            TrackedBody b;
            PoolSlot slot = PoolRegistry.Find(body);
            if (slot == null)
                b = AddBody(new TrackedBody("stock/" + body.bodyName, HomeKey, LoadedSystems.BodyName(body), StockOrder(body)));
            else if (slot.CurrentId != null)
            {
                string starKey = VbidStamping.SystemOf(slot.CurrentId).ToString();
                if (!starByKey.ContainsKey(starKey))
                    AddStar(new TrackedStar(starKey, names.Name(VbidStamping.SystemOf(slot.CurrentId)), StarPlace.Loaded, double.NaN, slot.Definition.Group));
                b = AddBody(new TrackedBody(slot.CurrentId.ToString(), starKey, LoadedSystems.BodyName(body), TrackingNames.Order(slot.CurrentId)));
            }
            else
            {
                // A hidden slot holds no vessels (they are parked before it is hidden); listed apart if one ever does.
                AddStar(new TrackedStar("hidden", "Hidden pool slots", StarPlace.Parked));
                b = AddBody(new TrackedBody("slot/" + body.bodyName, "hidden", body.bodyName, null));
            }
            liveBodies[body] = b;
            return b;
        }

        /// <summary>The order that lists "Near X" after the star's own bodies.</summary>
        private static readonly int[] NearOrder = { int.MaxValue };

        /// <summary>
        /// A drifter's row: "Near X" under the star it is nearest (<see cref="Flight.Drifters"/>), the star added as not in KSP
        /// when it is not loaded; its status says how far. Null when no star is known (it is then listed under Kerbol's root).
        /// </summary>
        private TrackedBody DrifterBody(Vessel v, out string status)
        {
            status = null;
            Flight.Drifters.Near near = Flight.Drifters.For(v);
            if (!near.Known) return null;
            string starKey = HomeSystem.IsHome(near.Star) ? HomeKey : near.Star.ToString();
            string name = SystemName(near.Star);
            if (!starByKey.ContainsKey(starKey))
            {
                LoadedSystem loaded = LoadedSystems.Find(near.Star);
                AddStar(loaded != null ? new TrackedStar(starKey, loaded.Name, StarPlace.Loaded, double.NaN, loaded.Group)
                    : new TrackedStar(starKey, name, StarPlace.Space));
            }
            status = Core.Flight.FlightText.DeepSpaceStatus(name, near.DistanceM);
            return AddBody(new TrackedBody("near/" + starKey, starKey, Core.Flight.FlightText.NearStar(name), NearOrder));
        }

        private TrackedBody ParkedBody(Vbid body, string starKey)
        {
            string key = body.ToString();
            if (bodyByKey.TryGetValue(key, out TrackedBody have)) return have;
            return AddBody(new TrackedBody(key, starKey, names.Name(body), TrackingNames.Order(body)));
        }

        /// <summary>A stock body's place in Kerbol's system: its index among its parent's children by orbit size, up to the star.</summary>
        private static int[] StockOrder(CelestialBody body)
        {
            var path = new List<int>();
            CelestialBody b = body;
            for (int depth = 0; b != null && !b.isStar && depth < 16; depth++)
            {
                CelestialBody parent = b.referenceBody;
                if (parent == null || parent == b) break;
                int rank = 0;
                double sma = b.orbit != null ? b.orbit.semiMajorAxis : 0;
                foreach (CelestialBody sibling in parent.orbitingBodies)
                    if (sibling != null && sibling != b && sibling.orbit != null && sibling.orbit.semiMajorAxis < sma) rank++;
                path.Insert(0, rank);
                b = parent;
            }
            return path.ToArray();
        }

        private static string VesselName(Vessel v)
        {
            try
            {
                return v.DiscoveryInfo.displayName.Value; // what stock's list row shows
            }
            catch (Exception)
            {
                return v.GetDisplayName();
            }
        }

        /// <summary>The status line stock's list row shows (TrackingStationWidget.Update): "At Kerbin" for a flag, else the situation.</summary>
        private static string LiveStatus(Vessel v)
        {
            try
            {
                string s = v.vesselType == VesselType.Flag && v.DiscoveryInfo.Level == DiscoveryLevels.Owned
                    ? Localizer.Format("#autoLOC_200035", v.mainBody.displayName)
                    : Vessel.GetSituationString(v);
                return TrackingText.Capitalize(s);
            }
            catch (Exception)
            {
                return "";
            }
        }

        /// <summary>A parked vessel's situation in stock's words (Vessel.GetSituationString), with its body's generated name.</summary>
        private string ParkedStatus(ParkedVessel p)
        {
            string body = names.Name(p.Body);
            try
            {
                if (p.Type == TrackingTypes.Flag && p.Owned) return TrackingText.Capitalize(Localizer.Format("#autoLOC_200035", body));
                string s;
                switch (p.Situation)
                {
                    case TrackingSituation.Orbiting: s = Localizer.Format("#autoLOC_145788", body); break;
                    case TrackingSituation.Escaping: s = Localizer.Format("#autoLOC_145791", body); break;
                    case TrackingSituation.Landed: s = Localizer.Format("#autoLOC_6100012", LandedPlace(p, body)); break;
                    case TrackingSituation.Splashed: s = Localizer.Format("#autoLOC_6100016", LandedPlace(p, body)); break;
                    case TrackingSituation.Prelaunch: s = Localizer.Format("#autoLOC_145785"); break;
                    case TrackingSituation.Flying: s = Localizer.Format("#autoLOC_145801"); break;
                    case TrackingSituation.SubOrbital: s = Localizer.Format("#autoLOC_145790"); break;
                    case TrackingSituation.Docked: s = Localizer.Format("#autoLOC_145792"); break;
                    default: s = Localizer.Format("#autoLOC_145793"); break;
                }
                return TrackingText.Capitalize(s);
            }
            catch (Exception)
            {
                return p.Situation + " " + body;
            }
        }

        /// <summary>Where a landed vessel is, as stock says it: the tagged place when there is one, else the body.</summary>
        private static string LandedPlace(ParkedVessel p, string body)
        {
            if (string.IsNullOrEmpty(p.LandedAt)) return body;
            if (!string.IsNullOrEmpty(p.DisplayLandedAt)) return Localizer.Format(p.DisplayLandedAt);
            try
            {
                return ResearchAndDevelopment.GetMiniBiomedisplayNameByScienceID(Vessel.GetLandedAtString(p.LandedAt), true);
            }
            catch (Exception)
            {
                return p.LandedAt;
            }
        }
    }
}
