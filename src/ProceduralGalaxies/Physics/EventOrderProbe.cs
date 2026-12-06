using System.Globalization;
using UnityEngine;

namespace ProceduralGalaxies.PhysicsFixes
{
    /// <summary>
    /// M1 step 6 instrumentation (00-SUMMARY §8, risk R3, open question Q2): logs the order of the load-path events so
    /// KSP.log shows whether the skin can be applied before ProtoVessels are created.
    ///
    /// Each line looks like
    /// <c>[PG event] #12 frame=3456 rt=78.123s scene=SPACECENTER onProtoVesselLoad: Kerbal X (pid 1234)</c>.
    /// Grep KSP.log for "[PG event]". <see cref="Mark"/> lets other code (GalaxyScenario.OnLoad, the injector, the swap
    /// transaction) drop its own markers into the same sequence.
    ///
    /// Logged: onGameStateLoad, onGameStatePostLoad, onGameStateCreated, onGameNewStart, onProtoVesselLoad,
    /// onGameSceneLoadRequested, onLevelWasLoaded, onLevelWasLoadedGUIReady, onFlightReady,
    /// PSystemManager.OnPSystemReady, and the PSystemSpawn addon's Awake.
    /// Gated by <see cref="PhysicsSettings.EventOrderProbe"/> (default on for M1).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class EventOrderProbe : MonoBehaviour
    {
        public const string Prefix = "[PG event] ";
        private static int sequence;
        // The handlers are instance methods: KSP's EvtDelegate reads evt.Target.GetType(), so subscribing a static method
        // throws NullReferenceException inside GameEvents.Add and nothing is subscribed (seen in the first M1 run).
        private static EventOrderProbe owner;

        /// <summary>Logs a marker in the event sequence, e.g. <c>EventOrderProbe.Mark("GalaxyScenario.OnLoad")</c>.</summary>
        public static void Mark(string what)
        {
            // Settings are not readable before GameDatabase loads; log anyway until then (defaults are on).
            if (!PhysicsSettings.EventOrderProbe) return;
            sequence++;
            Debug.Log(Prefix + "#" + sequence.ToString(CultureInfo.InvariantCulture) +
                      " frame=" + Time.frameCount.ToString(CultureInfo.InvariantCulture) +
                      " rt=" + Time.realtimeSinceStartup.ToString("F3", CultureInfo.InvariantCulture) + "s" +
                      " scene=" + HighLogic.LoadedScene + " " + what);
        }

        private void Awake()
        {
            DontDestroyOnLoad(gameObject);
            if (owner != null) return;
            owner = this;
            GameEvents.onGameStateLoad.Add(OnGameStateLoad);
            GameEvents.onGameStatePostLoad.Add(OnGameStatePostLoad);
            GameEvents.onGameStateCreated.Add(OnGameStateCreated);
            GameEvents.onGameNewStart.Add(OnGameNewStart);
            GameEvents.onProtoVesselLoad.Add(OnProtoVesselLoad);
            GameEvents.onGameSceneLoadRequested.Add(OnGameSceneLoadRequested);
            GameEvents.onLevelWasLoaded.Add(OnSceneLoaded);
            GameEvents.onLevelWasLoadedGUIReady.Add(OnLevelWasLoadedGUIReady);
            GameEvents.onFlightReady.Add(OnFlightReady);
            Mark("probe subscribed (Startup.Instantly)");
        }

        private void OnDestroy()
        {
            if (owner != this) return;
            owner = null;
            GameEvents.onGameStateLoad.Remove(OnGameStateLoad);
            GameEvents.onGameStatePostLoad.Remove(OnGameStatePostLoad);
            GameEvents.onGameStateCreated.Remove(OnGameStateCreated);
            GameEvents.onGameNewStart.Remove(OnGameNewStart);
            GameEvents.onProtoVesselLoad.Remove(OnProtoVesselLoad);
            GameEvents.onGameSceneLoadRequested.Remove(OnGameSceneLoadRequested);
            GameEvents.onLevelWasLoaded.Remove(OnSceneLoaded);
            GameEvents.onLevelWasLoadedGUIReady.Remove(OnLevelWasLoadedGUIReady);
            GameEvents.onFlightReady.Remove(OnFlightReady);
        }

        private static string Describe(ConfigNode node) =>
            node == null ? "(null node)" : "node '" + node.name + "' (" + node.CountNodes + " subnodes, " + node.CountValues + " values)";

        private void OnGameStateLoad(ConfigNode node) => Mark("onGameStateLoad: " + Describe(node));

        private void OnGameStatePostLoad(ConfigNode node) => Mark("onGameStatePostLoad: " + Describe(node));

        private void OnGameStateCreated(Game game) =>
            Mark("onGameStateCreated: " + (game != null ? "'" + game.Title + "'" : "(null game)"));

        private void OnGameNewStart() => Mark("onGameNewStart");

        // Verified in M1: it fires at the start of the ProtoVessel(ConfigNode, Game) constructor, before any field is read
        // (so the name and pid are still empty), and again from ProtoVessel.Load with a null node.
        private void OnProtoVesselLoad(GameEvents.FromToAction<ProtoVessel, ConfigNode> data)
        {
            ProtoVessel pv = data.from;
            Mark("onProtoVesselLoad: " + (pv != null
                ? pv.vesselName + " (pid " + pv.persistentId.ToString(CultureInfo.InvariantCulture) + ")"
                : "(null ProtoVessel)"));
        }

        private void OnGameSceneLoadRequested(GameScenes scene) => Mark("onGameSceneLoadRequested: -> " + scene);

        // Not named OnLevelWasLoaded: Unity reserves that name for OnLevelWasLoaded(int) and logs a script error otherwise.
        private void OnSceneLoaded(GameScenes scene) => Mark("onLevelWasLoaded: " + scene);

        private void OnLevelWasLoadedGUIReady(GameScenes scene) => Mark("onLevelWasLoadedGUIReady: " + scene);

        private void OnFlightReady() => Mark("onFlightReady");
    }

    /// <summary>Hooks PSystemManager.OnPSystemReady, which only exists once the PSystemSpawn scene starts.</summary>
    [KSPAddon(KSPAddon.Startup.PSystemSpawn, true)]
    public sealed class EventOrderProbePSystemHook : MonoBehaviour
    {
        private void Awake()
        {
            EventOrderProbe.Mark("PSystemSpawn addon Awake");
            PSystemManager mgr = PSystemManager.Instance;
            if (mgr == null)
            {
                // Verified in M1: PSystemManager.Instance is set before PSystemSpawn addons wake.
                EventOrderProbe.Mark("PSystemManager.Instance is null at PSystemSpawn Awake; OnPSystemReady not hooked");
                return;
            }
            mgr.OnPSystemReady.Add(OnPSystemReady);
        }

        private void OnPSystemReady()
        {
            int n = FlightGlobals.Bodies != null ? FlightGlobals.Bodies.Count : -1;
            EventOrderProbe.Mark("PSystemManager.OnPSystemReady: FlightGlobals.Bodies=" + n.ToString(CultureInfo.InvariantCulture));
            PSystemManager mgr = PSystemManager.Instance;
            if (mgr != null) mgr.OnPSystemReady.Remove(OnPSystemReady);
        }
    }
}
