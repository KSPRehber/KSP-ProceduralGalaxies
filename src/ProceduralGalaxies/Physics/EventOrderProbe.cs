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
        private static bool subscribed;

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
            if (subscribed) return;
            subscribed = true;
            GameEvents.onGameStateLoad.Add(OnGameStateLoad);
            GameEvents.onGameStatePostLoad.Add(OnGameStatePostLoad);
            GameEvents.onGameStateCreated.Add(OnGameStateCreated);
            GameEvents.onGameNewStart.Add(OnGameNewStart);
            GameEvents.onProtoVesselLoad.Add(OnProtoVesselLoad);
            GameEvents.onGameSceneLoadRequested.Add(OnGameSceneLoadRequested);
            GameEvents.onLevelWasLoaded.Add(OnLevelWasLoaded);
            GameEvents.onLevelWasLoadedGUIReady.Add(OnLevelWasLoadedGUIReady);
            GameEvents.onFlightReady.Add(OnFlightReady);
            Mark("probe subscribed (Startup.Instantly)");
        }

        private void OnDestroy()
        {
            if (!subscribed) return;
            subscribed = false;
            GameEvents.onGameStateLoad.Remove(OnGameStateLoad);
            GameEvents.onGameStatePostLoad.Remove(OnGameStatePostLoad);
            GameEvents.onGameStateCreated.Remove(OnGameStateCreated);
            GameEvents.onGameNewStart.Remove(OnGameNewStart);
            GameEvents.onProtoVesselLoad.Remove(OnProtoVesselLoad);
            GameEvents.onGameSceneLoadRequested.Remove(OnGameSceneLoadRequested);
            GameEvents.onLevelWasLoaded.Remove(OnLevelWasLoaded);
            GameEvents.onLevelWasLoadedGUIReady.Remove(OnLevelWasLoadedGUIReady);
            GameEvents.onFlightReady.Remove(OnFlightReady);
        }

        private static string Describe(ConfigNode node) =>
            node == null ? "(null node)" : "node '" + node.name + "' (" + node.CountNodes + " subnodes, " + node.CountValues + " values)";

        private static void OnGameStateLoad(ConfigNode node) => Mark("onGameStateLoad: " + Describe(node));

        private static void OnGameStatePostLoad(ConfigNode node) => Mark("onGameStatePostLoad: " + Describe(node));

        private static void OnGameStateCreated(Game game) =>
            Mark("onGameStateCreated: " + (game != null ? "'" + game.Title + "'" : "(null game)"));

        private static void OnGameNewStart() => Mark("onGameNewStart");

        // M1-VERIFY: whether this fires inside new ProtoVessel(node, game) (research Q2); the log order answers it.
        private static void OnProtoVesselLoad(GameEvents.FromToAction<ProtoVessel, ConfigNode> data)
        {
            ProtoVessel pv = data.from;
            Mark("onProtoVesselLoad: " + (pv != null
                ? pv.vesselName + " (pid " + pv.persistentId.ToString(CultureInfo.InvariantCulture) + ")"
                : "(null ProtoVessel)"));
        }

        private static void OnGameSceneLoadRequested(GameScenes scene) => Mark("onGameSceneLoadRequested: -> " + scene);

        private static void OnLevelWasLoaded(GameScenes scene) => Mark("onLevelWasLoaded: " + scene);

        private static void OnLevelWasLoadedGUIReady(GameScenes scene) => Mark("onLevelWasLoadedGUIReady: " + scene);

        private static void OnFlightReady() => Mark("onFlightReady");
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
                // M1-VERIFY: PSystemManager.Instance is set before PSystemSpawn addons wake (Kopernicus relies on it).
                EventOrderProbe.Mark("PSystemManager.Instance is null at PSystemSpawn Awake; OnPSystemReady not hooked");
                return;
            }
            mgr.OnPSystemReady.Add(OnPSystemReady);
        }

        private static void OnPSystemReady()
        {
            int n = FlightGlobals.Bodies != null ? FlightGlobals.Bodies.Count : -1;
            EventOrderProbe.Mark("PSystemManager.OnPSystemReady: FlightGlobals.Bodies=" + n.ToString(CultureInfo.InvariantCulture));
            PSystemManager mgr = PSystemManager.Instance;
            if (mgr != null) mgr.OnPSystemReady.Remove(OnPSystemReady);
        }
    }
}
