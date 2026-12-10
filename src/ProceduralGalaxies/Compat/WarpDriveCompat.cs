using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Flight;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Flight;
using ProceduralGalaxies.Swap;
using UnityEngine;

namespace ProceduralGalaxies.Compat
{
    /// <summary>
    /// Finds warp drive mods at the main menu by type name (flying plan step 5): Blueshift's <c>Blueshift.WBIWarpEngine</c>
    /// (adapter <see cref="BlueshiftDrive"/>, step 5a), KSP Interstellar Extended's <c>FNPlugin.Propulsion.AlcubierreDrive</c>
    /// (<see cref="KspieDrive"/>, 5b) and USI's <c>WarpEngine.USI_ModuleWarpEngine</c> (<see cref="UsiDrive"/>, 5c). Soft: no
    /// assembly reference, nothing copied.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    internal sealed class WarpDriveCompat : MonoBehaviour
    {
        internal const string KspieTypeName = "FNPlugin.Propulsion.AlcubierreDrive";
        internal const string UsiTypeName = "WarpEngine.USI_ModuleWarpEngine";

        /// <summary>What was found, for the dev routes and the log: type name, then "adapter", "logged only" or the failure.</summary>
        internal static readonly Dictionary<string, string> Found = new Dictionary<string, string>();

        private void Start()
        {
            Type engine = Find(BlueshiftDrive.EngineTypeName);
            if (engine != null)
            {
                BlueshiftDrive d = BlueshiftDrive.Bind(engine, Find("Blueshift.BlueshiftScenario"));
                if (d != null)
                {
                    WarpDrives.Register(d);
                    Found[BlueshiftDrive.EngineTypeName] = "adapter";
                    Log.Info("Warp drives: Blueshift found (" + engine.Assembly.GetName().Version + "); its warp engine stops at a destination's SOI edge and before the mod's own actions.");
                }
                else
                    Found[BlueshiftDrive.EngineTypeName] = "off: " + BlueshiftDrive.Failure;
            }
            Type kspie = Find(KspieTypeName);
            if (kspie != null) Register(KspieTypeName, kspie, KspieDrive.Bind(kspie), () => KspieDrive.Failure);
            Type usi = Find(UsiTypeName);
            if (usi != null) Register(UsiTypeName, usi, UsiDrive.Bind(usi), () => UsiDrive.Failure);
        }

        /// <summary>Steps 5b and 5c: an adapter bound by reflection is registered; one that failed is logged (by its Bind) and left off.</summary>
        private static void Register(string typeName, Type t, IWarpDrive drive, Func<string> failure)
        {
            string version = t.Assembly.GetName().Name + " " + t.Assembly.GetName().Version;
            if (drive == null)
            {
                Found[typeName] = "off: " + failure();
                return;
            }
            WarpDrives.Register(drive);
            Found[typeName] = "adapter";
            Log.Info("Warp drives: " + drive.Name + " found (" + version + "); it stops at a destination's SOI edge and before the mod's own actions.");
        }

        private static Type Find(string fullName)
        {
            foreach (AssemblyLoader.LoadedAssembly a in AssemblyLoader.loadedAssemblies)
            {
                if (a?.assembly == null) continue;
                try
                {
                    Type t = a.assembly.GetType(fullName, false);
                    if (t != null) return t;
                }
                catch (Exception e)
                {
                    Log.Warn("Warp drives: looking for " + fullName + " in " + a.name + " failed: " + e.Message);
                }
            }
            return null;
        }
    }

    /// <summary>
    /// Blueshift in flight (step 5a): wakes the approach guard when the drive starts, stops or changes speed; records the
    /// flight when the drive starts toward a targeted star; gives saved cruises back on load (<see cref="DriveCruises"/>);
    /// refreshes Blueshift's zones after a system loads in flight. One per flight scene; costs a few field reads per physics
    /// step for the active vessel. Main thread.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    internal sealed class BlueshiftFlight : MonoBehaviour
    {
        private Vessel last;
        private bool lastEngaged, lastLocked;
        private double lastSpeedC;

        internal static int Wakes { get; private set; }
        internal static string LastAutoRecord { get; private set; }

        private void Start()
        {
            if (BlueshiftDrive.Instance == null)
            {
                enabled = false;
                return;
            }
            GameEvents.onFlightReady.Add(OnFlightReady);
            GameEvents.onVesselGoOffRails.Add(OnOffRails);
            SystemLoader.Loaded += OnSystemLoaded;
        }

        private void OnDestroy()
        {
            GameEvents.onFlightReady.Remove(OnFlightReady);
            GameEvents.onVesselGoOffRails.Remove(OnOffRails);
            SystemLoader.Loaded -= OnSystemLoaded;
        }

        private void OnFlightReady()
        {
            // The root and this scene's systems are in place: Blueshift built its zones at scene start, before the mod placed
            // them; build them again (cheap), then give saved cruises back.
            BlueshiftDrive.Instance?.RefreshZones("flight start");
            DriveCruises.ApplyAll("flight start");
        }

        private void OnOffRails(Vessel v) => DriveCruises.Apply(v, "loaded");

        private void OnSystemLoaded(SystemLoader.LoadOutcome o) => BlueshiftDrive.Instance?.RefreshZones("loaded " + o?.Name);

        private void FixedUpdate()
        {
            BlueshiftDrive d = BlueshiftDrive.Instance;
            Vessel v = FlightGlobals.ActiveVessel;
            if (d == null || !BlueshiftDrive.Working || v == null || !FlightGlobals.ready) return;
            bool engaged = d.IsEngaged(v);
            if (!engaged && !lastEngaged && v == last) return;
            WarpDriveState s = engaged ? d.Read(v) : null;
            bool locked = s != null && s.CourseLocked;
            double speed = s != null ? s.SpeedC : 0;
            bool changed = v != last || engaged != lastEngaged || locked != lastLocked ||
                           Math.Abs(speed - lastSpeedC) > 0.01 * Math.Max(Math.Abs(lastSpeedC), 1e-3);
            if (engaged && !lastEngaged && v == last) AutoRecord(v);
            last = v;
            lastEngaged = engaged;
            lastLocked = locked;
            lastSpeedC = speed;
            if (!changed) return;
            Wakes++;
            WarpDrives.RaiseChanged(v);
        }

        /// <summary>
        /// The drive started without a flight record: when the vessel's target is a star (its body, or the empty point of an
        /// unloaded one), the flight is recorded, so the guard stops the drive there (FD12). Without a target star nothing
        /// guards the flight (R19).
        /// </summary>
        private static void AutoRecord(Vessel v)
        {
            if (FlightRecords.For(v) != null || FlightGlobals.fetch == null) return;
            ITargetable t = FlightGlobals.fetch.VesselTarget;
            Vbid star = null;
            if (t is StarTarget st) star = st.Star;
            else if (t is CelestialBody b && b.isStar) star = Pool.OriginRoot.IdOf(b);
            if (star == null || StarPlaces.InSystemOf(v, star)) return;
            FlightRecords.Point(v, star, FlightRecord.SourceDrive);
            LastAutoRecord = star + " for '" + v.vesselName + "'";
            Log.Info("Blueshift drive: engaged toward the target " + StarPlaces.NameOf(star) + "; flight recorded so the drive stops at its SOI edge.");
        }
    }

    /// <summary>
    /// The Space Center and the Tracking Station: saved cruises given back to vessels there too (R20), so a ship saved under
    /// Blueshift's warp does not fly on at 30 c through the scenes where nothing guards it. Once per scene, after the scene's
    /// vessels and the root are in place. Main thread.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    internal sealed class CruiseKeeper : MonoBehaviour
    {
        private void Start()
        {
            GameScenes scene = HighLogic.LoadedScene;
            if (scene != GameScenes.SPACECENTER && scene != GameScenes.TRACKSTATION)
            {
                Destroy(this);
                return;
            }
            if (DriveCruises.Pending.Count > 0) StartCoroutine(GiveBack(scene));
        }

        private IEnumerator GiveBack(GameScenes scene)
        {
            // The scene's vessels exist after its first frames; the root's relayout runs at scene start too.
            float until = Time.realtimeSinceStartup + 5f;
            while ((FlightGlobals.Vessels == null || FlightGlobals.Vessels.Count == 0) && Time.realtimeSinceStartup < until) yield return null;
            for (int i = 0; i < 10; i++) yield return null;
            DriveCruises.ApplyAll(scene == GameScenes.TRACKSTATION ? "Tracking Station" : "Space Center");
        }
    }

    /// <summary>
    /// Locked cruises kept across a save (step 5, saving while engaged; <see cref="DriveCruise"/>). Saved with the galaxy
    /// scenario; on load each vessel gets its own velocity back: in flight at flight start (or when it goes off rails), in the
    /// Space Center and the Tracking Station by <see cref="CruiseKeeper"/>. Main thread.
    /// </summary>
    internal static class DriveCruises
    {
        private const string NodeName = "WARP_CRUISES";
        private const string CruiseNode = "CRUISE";

        /// <summary>Saved cruises not yet given back (their vessels not loaded since), by vessel id.</summary>
        private static readonly List<DriveCruise> pending = new List<DriveCruise>();

        internal static IReadOnlyList<DriveCruise> Pending => pending;
        internal static int Restored { get; private set; }
        internal static string LastRestore { get; private set; }

        internal static void Load(ConfigNode scenario)
        {
            pending.Clear();
            ConfigNode node = scenario?.GetNode(NodeName);
            if (node == null) return;
            foreach (ConfigNode n in node.GetNodes(CruiseNode))
            {
                var values = new List<KeyValuePair<string, string>>();
                foreach (ConfigNode.Value v in n.values) values.Add(new KeyValuePair<string, string>(v.name, v.value));
                if (DriveCruise.TryRead(values, out DriveCruise c)) pending.Add(c);
                else Log.Warn("Warp drives: an unreadable saved cruise skipped.");
            }
            if (pending.Count > 0) Log.Info("Warp drives: " + pending.Count + " saved cruise(s) to give back when their vessels load.");
        }

        /// <summary>The cruises to save: those still pending for vessels not loaded now, and the live ones.</summary>
        internal static void Save(ConfigNode scenario)
        {
            var all = new List<DriveCruise>();
            var loaded = new HashSet<string>();
            if (HighLogic.LoadedSceneIsFlight && FlightGlobals.VesselsLoaded != null)
                foreach (Vessel v in FlightGlobals.VesselsLoaded) loaded.Add(FlightRecords.Key(v.id));
            foreach (DriveCruise c in pending)
                if (!loaded.Contains(c.VesselId) && VesselExists(c.VesselId)) all.Add(c);
            if (HighLogic.LoadedSceneIsFlight && BlueshiftDrive.Working) all.AddRange(BlueshiftDrive.Instance.Capture());
            if (all.Count == 0) return;
            ConfigNode node = scenario.AddNode(NodeName);
            foreach (DriveCruise c in all)
            {
                ConfigNode n = node.AddNode(CruiseNode);
                foreach (KeyValuePair<string, string> kv in c.ToValues()) n.AddValue(kv.Key, kv.Value);
            }
            Log.Info("Warp drives: " + all.Count + " locked cruise(s) saved.");
        }

        private static bool VesselExists(string key)
        {
            if (FlightGlobals.fetch == null || FlightGlobals.Vessels == null || FlightGlobals.Vessels.Count == 0) return true;
            foreach (Vessel v in FlightGlobals.Vessels)
                if (v != null && FlightRecords.Key(v.id) == key) return true;
            return false;
        }

        /// <summary>The last cruise given back: how far the loaded orbit's velocity was from the saved one (m/s; NaN when unknown).</summary>
        internal static double LastOffMps { get; private set; } = double.NaN;

        /// <summary>Every pending cruise whose vessel exists in this scene (loaded or not, R20), given back now.</summary>
        internal static void ApplyAll(string why)
        {
            if (pending.Count == 0 || FlightGlobals.Vessels == null) return;
            foreach (Vessel v in new List<Vessel>(FlightGlobals.Vessels)) Apply(v, why);
        }

        /// <summary>
        /// Gives <paramref name="v"/> its own velocity back: the saved own velocity when it orbits the body it orbited at the
        /// save, else its orbit's velocity less the saved cruise. Loaded or not; a loaded engine's cruise state is cleared.
        /// </summary>
        internal static void Apply(Vessel v, string why)
        {
            if (v == null || pending.Count == 0 || v.orbit == null || v.orbit.referenceBody == null) return;
            string key = FlightRecords.Key(v.id);
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                DriveCruise c = pending[i];
                if (c.VesselId != key) continue;
                pending.RemoveAt(i);
                string how;
                try
                {
                    how = Give(v, c);
                }
                catch (Exception e)
                {
                    Log.Error("Warp drives: giving '" + v.vesselName + "' its own velocity back failed; its orbit keeps the cruise velocity: " + e);
                    continue;
                }
                BlueshiftDrive.Instance?.ClearCruise(v, c.PartFlightId);
                Restored++;
                LastRestore = v.vesselName + ": " + (c.Magnitude / FlightConstants.SpeedOfLight).ToString("0.###", CultureInfo.InvariantCulture) + " c, " + how;
                Log.Info("Warp drives: the saved cruise of '" + v.vesselName + "' taken off its orbit (" + why + "): " + LastRestore + ".");
                if (v.loaded) WarpDrives.RaiseChanged(v);
            }
        }

        /// <summary>
        /// R25: for a ship in the gap, the cruise also keeps the own velocity relative to the nearest shown star (fixed frame),
        /// as the mod's carry keeps gap ships when the root moves (<c>GapCarry</c>). <paramref name="own"/> is the own
        /// velocity about the root (fixed frame). Other ships: <paramref name="c"/> as it is.
        /// </summary>
        internal static DriveCruise WithNearestStar(DriveCruise c, Vessel v, Vector3d own, double ut)
        {
            if (v?.orbit == null || !Pool.OriginRoot.IsOrigin(v.orbit.referenceBody)) return c;
            CelestialBody star = Pool.OriginRoot.NearestShownStar(v.GetWorldPos3D());
            Vbid id = Pool.OriginRoot.IdOf(star);
            if (id == null || star.orbit == null || !Pool.OriginRoot.IsOrigin(star.referenceBody)) return c;
            Vector3d rel = own - Pool.OriginRoot.ReadVel(star.orbit, ut);
            return c.WithReference(id.ToString(), rel.x, rel.y, rel.z);
        }

        /// <summary>A shown star's velocity about the root now (fixed frame), by its VBID text; false when it is not shown.</summary>
        private static bool ShownStarVelocity(string star, double ut, out Vector3d vel, out string name)
        {
            vel = Vector3d.zero;
            name = null;
            if (!Vbid.TryParse(star, out Vbid id) || id == null) return false;
            CelestialBody b = StarPlaces.BodyOf(id);
            if (b == null || b.orbit == null || !Pool.OriginRoot.IsOrigin(b.referenceBody)) return false;
            vel = Pool.OriginRoot.ReadVel(b.orbit, ut);
            name = StarPlaces.NameOf(id);
            return true;
        }

        private static string Give(Vessel v, DriveCruise c)
        {
            Orbit o = v.orbit;
            double ut = Planetarium.GetUniversalTime();
            Vector3d pos = o.getRelativePositionAtUT(ut);
            Vector3d vel = o.getOrbitalVelocityAtUT(ut);
            Vector3d cruise = Planetarium.Zup.WorldToLocal(new Vector3d(c.X, c.Y, c.Z));
            Vector3d target;
            string how;
            if (c.HasRelative && c.HasOwn && o.referenceBody.bodyName == c.Body && Pool.OriginRoot.IsOrigin(o.referenceBody) &&
                ShownStarVelocity(c.ReferenceStar, ut, out Vector3d starVel, out string starName))
            {
                // R25: a ship in the gap gets its own velocity relative to the star it was nearest at the save, in this scene's
                // frame: the same frame the carry gave its orbit when the root moved (the Tracking Station, the Space Center).
                Vector3d own = Planetarium.Zup.WorldToLocal(starVel + new Vector3d(c.RelativeX, c.RelativeY, c.RelativeZ));
                target = own;
                LastOffMps = (vel - (own + cruise)).magnitude;
                how = "own velocity " + target.magnitude.ToString("0.#", CultureInfo.InvariantCulture) + " m/s back, relative to " + starName +
                      " (the loaded orbit was " + LastOffMps.ToString("G4", CultureInfo.InvariantCulture) + " m/s off the saved one)";
            }
            else if (c.HasOwn && o.referenceBody.bodyName == c.Body)
            {
                // About the body it orbited at the save: exact while that frame is the same. For a gap ship saved without a
                // star (before R25's fix) the root's frame may differ from the save's by a star's velocity about the root.
                Vector3d own = Planetarium.Zup.WorldToLocal(new Vector3d(c.OwnX, c.OwnY, c.OwnZ));
                target = own;
                LastOffMps = (vel - (own + cruise)).magnitude;
                how = "own velocity " + target.magnitude.ToString("0.#", CultureInfo.InvariantCulture) + " m/s back (the loaded orbit was " +
                      LastOffMps.ToString("G4", CultureInfo.InvariantCulture) + " m/s off the saved one)";
            }
            else
            {
                target = vel - cruise;
                LastOffMps = double.NaN;
                how = "cruise taken off about " + o.referenceBody.bodyName + (c.Body != null ? " (saved about " + c.Body + ")" : "") + ", " +
                      target.magnitude.ToString("0.#", CultureInfo.InvariantCulture) + " m/s left";
            }
            // An unpacked vessel's orbit follows its physics: on rails for the change, as Blueshift itself does.
            bool unpacked = v.loaded && !v.packed;
            if (unpacked) v.GoOnRails();
            o.UpdateFromStateVectors(pos, target, o.referenceBody, ut);
            if (unpacked) v.GoOffRails();
            return how;
        }
    }
}
