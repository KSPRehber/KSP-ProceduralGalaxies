using System;
using System.Text;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Persistence;
using ProceduralGalaxies.PhysicsFixes;
using ProceduralGalaxies.Pool;
using UnityEngine;

namespace ProceduralGalaxies.Swap
{
    /// <summary>
    /// Developer switch for the pool debug tools. On when the environment variable <c>PG_DEBUG</c> is "1"/"true", or when
    /// any GameData .cfg holds <c>PG_DEBUG { enabled = true }</c>.
    /// </summary>
    public static class DebugFlag
    {
        private static bool? cached;

        public static bool Enabled
        {
            get
            {
                if (cached.HasValue) return cached.Value;
                bool on = false;
                string env = Environment.GetEnvironmentVariable("PG_DEBUG");
                if (env == "1" || string.Equals(env, "true", StringComparison.OrdinalIgnoreCase)) on = true;
                if (GameDatabase.Instance == null || !GameDatabase.Instance.IsReady()) return on; // ask again later
                foreach (ConfigNode n in GameDatabase.Instance.GetConfigNodes("PG_DEBUG"))
                {
                    bool v = false;
                    if (n.TryGetValue("enabled", ref v) && v) on = true;
                }
                cached = on;
                if (on) Log.Info("PG_DEBUG is on: pool debug window available (mod key + P)");
                return on;
            }
        }
    }

    /// <summary>
    /// Dev-only IMGUI window for the M1 pool spike, toggled with the KSP modifier key (Alt on Windows, right Shift on
    /// Linux) + P while <see cref="DebugFlag"/> is on. Not player UI: the uGUI navigator is the real interface.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public sealed class SwapDebugWindow : MonoBehaviour
    {
        private const int WindowId = 0x50474442; // "PGDB"
        private static bool visible;
        private Rect rect = new Rect(80, 80, 460, 10);
        private bool showSlotMap;
        private string status = "";

        private void Update()
        {
            if (!DebugFlag.Enabled) return;
            if (GameSettings.MODIFIER_KEY.GetKey(false) && Input.GetKeyDown(KeyCode.P)) visible = !visible;
        }

        private void OnGUI()
        {
            if (!visible || !DebugFlag.Enabled) return;
            rect = GUILayout.Window(WindowId, rect, Draw, "ProceduralGalaxies pool debug", GUILayout.Width(460));
        }

        private void Draw(int id)
        {
            GalaxyScenario sc = GalaxyScenario.Instance;
            SwapTransaction tx = SwapTransaction.Instance;
            GUILayout.Label("Scene " + HighLogic.LoadedScene + " | pool ready " + PoolRegistry.IsReady + " | reskinner " +
                            (SwapTransaction.Reskinner != null ? "set" : "NOT SET"));
            GUILayout.Label("System " + (sc?.CurrentSystem?.ToString() ?? "<none>") + " | parked vessels " + (sc?.Parked.Count ?? 0) +
                            " | revert blocked " + (sc?.RevertBlocked ?? false));
            if (tx != null) GUILayout.Label("Swap: " + tx.Step + (tx.LastMessage.Length > 0 ? " - " + tx.LastMessage : ""));

            if (HighLogic.LoadedSceneIsFlight)
            {
                string why = SwapTransaction.CheckTraveller(SwapMode.SwapABA);
                GUI.enabled = why == null;
                if (GUILayout.Button("Swap A→B→A")) StartSwap(SwapMode.SwapABA);
                GUI.enabled = SwapTransaction.CheckTraveller(SwapMode.ParkRestore) == null;
                if (GUILayout.Button("Park/restore active vessel")) StartSwap(SwapMode.ParkRestore);
                GUI.enabled = true;
                if (why != null) GUILayout.Label("Swap unavailable: " + why);

                var planet = Pool.PoolRegistry.Get(1);
                GUI.enabled = planet?.Body != null && !planet.IsParked && FlightGlobals.ActiveVessel != null;
                if (GUILayout.Button("Put active vessel in orbit of the planet slot"))
                    Guard(() => status = PutInSlotOrbit(planet));
                if (GUILayout.Button("Land active vessel on the planet slot"))
                    Guard(() => status = LandOnSlot(planet, 7, 23, 10)); // off the equator/0° meridian quad seams
                GUI.enabled = true;
            }
            else if (HighLogic.LoadedScene == GameScenes.TRACKSTATION && sc != null)
            {
                GUI.enabled = tx == null || !tx.Busy;
                if (GUILayout.Button(sc.CurrentSystem == null ? "Materialize test system A" : "Materialize another test system"))
                    Guard(() => status = MaterializeTest(sc));
                if (GUILayout.Button("Park vessels at pool slots"))
                    Guard(() => status = "Parked " + VesselParking.ParkPoolVessels(sc, SkinApplier.LoadGroup)); // the M1 window stays on group 0
                GUI.enabled = sc.CurrentSystem != null && (tx == null || !tx.Busy);
                if (GUILayout.Button("Restore parked vessels of current system"))
                    Guard(() => status = "Restored " + VesselParking.RestoreSystem(sc.CurrentSystem, sc));
                GUI.enabled = true;
            }

            if (HighLogic.LoadedSceneIsFlight)
            {
                CelestialBody star = Stars.ActiveStar.ForScene();
                GUILayout.Label("Star physics " + (PhysicsSettings.StarPhysics ? "on" : "off") + " | scene star " + star?.bodyName +
                                " | sunBody " + FlightIntegrator.sunBody?.bodyName + " | flux " +
                                (FlightGlobals.ActiveVessel != null ? FlightGlobals.ActiveVessel.solarFlux.ToString("G4") : "-") + " W/m2");
                if (GUILayout.Button(PhysicsSettings.StarPhysics ? "Turn star physics off (light and heat from Kerbol)" : "Turn star physics on"))
                    Guard(() =>
                    {
                        PhysicsSettings.StarPhysicsOverride = !PhysicsSettings.StarPhysics;
                        Stars.ActiveStar.ApplyScene("debug window");
                    });
            }

            if (GUILayout.Button(showSlotMap ? "Hide slot map" : "Show slot map")) showSlotMap = !showSlotMap;
            if (showSlotMap) GUILayout.Label(SlotMapText(sc));
            if (status.Length > 0) GUILayout.Label(status);
            GUI.DragWindow();
        }

        // Not named Start: Unity treats Start as its own message and logs "Start() can not take parameters".
        private void StartSwap(SwapMode mode)
        {
            if (SwapTransaction.Instance == null) status = "SwapTransaction addon missing";
            else if (!SwapTransaction.Instance.TryStart(mode, out string reason)) status = "Not started: " + reason;
        }

        private void Guard(Action action)
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                status = e.GetType().Name + ": " + e.Message;
                Log.Error("Debug window action failed: " + e);
            }
        }

        /// <summary>
        /// Shared with the dev agent-bridge routes (Dev/AgentBridgeHost.cs): loads <paramref name="star"/>'s system (or the first
        /// test system with <paramref name="want"/>) into slot group <paramref name="group"/>, parking that group's vessels
        /// first and restoring the new system's. The other group is not touched; a system it shows is refused (DP4), and a
        /// test system is never one it shows. Returns the status line; throws for a refusal.
        /// </summary>
        internal static string MaterializeTest(GalaxyScenario sc, TestSystems.Want want = TestSystems.Want.AnyPlanet, Vbid star = null, int group = 0)
        {
            if (PoolRegistry.SlotsOf(group).Count == 0) throw new InvalidOperationException("This build has no slot group " + group + ".");
            if (star != null && SkinApplier.WhyNotLoad(sc, group, star) is string refused) throw new InvalidOperationException(refused);
            Vbid other = null;
            for (int g = 0; g < sc.GroupCount; g++) if (g != group && sc.SystemIn(g) != null) other = sc.SystemIn(g);
            MaterializeSpec spec = star != null ? TestSystems.Regenerate(star, sc.DensityPerMille, SurfacePins.For(sc, star))
                : TestSystems.Find(sc.Seed, sc.DensityPerMille, sc.SystemIn(group), want, other);
            if (spec == null) return "No test system found";
            foreach (MaterializeIssue i in spec.Issues)
                if (i.Severity == IssueSeverity.Invalid) return "Refused: " + spec.Source.Star.Id + " maps with an invalid value: " + i;
            if (SkinApplier.WhyNotLoad(sc, group, spec.Source.Star.Id) is string refusedFound) throw new InvalidOperationException(refusedFound);
            // Only safe with no vessel around the group's slots; park them first so they are not dragged onto the new bodies.
            int parked = VesselParking.ParkPoolVessels(sc, group);
            MaterializedSystem sys = SkinApplier.Build(spec.Source.Star.Id, spec.Bodies, spec.Profile.Name, group);
            bool ok = sys != null && SkinApplier.Apply(sc, group, sys, "debug");
            Vbid now = sc.SystemIn(group);
            int restored = now != null ? VesselParking.RestoreSystem(now, sc) : 0;
            return (ok ? "Materialized " : "Errors materializing ") + spec.Source.DisplayName + (group != 0 ? " in group " + group : "") +
                   "; parked " + parked + ", restored " + restored;
        }

        /// <summary>
        /// Test helper for M1 step 4: circular equatorial orbit 2 radii above the planet slot's centre (clear of any
        /// atmosphere), using the same stock call as the Alt+F12 cheat menu's Set Orbit.
        /// Verified in M1: works for a pool body (orbit tests and 25+ swaps, no Kraken).
        /// </summary>
        internal static string PutInSlotOrbit(Pool.PoolSlot slot, double altitude = -1, double inclinationDeg = 0, double meanAnomalyDeg = 0)
        {
            CelestialBody body = slot.Body;
            // Default: 2 radii from the centre, clear of any atmosphere. With an altitude, a circular orbit there (inside
            // the air if asked: drag then slows the vessel, which is the point of an atmosphere check).
            double sma = altitude >= 0 ? body.Radius + altitude : Math.Max(body.Radius * 2, body.Radius + body.atmosphereDepth + 20_000);
            if (sma >= body.sphereOfInfluence) return "Planet slot SOI is too small for a test orbit.";
            FlightGlobals.fetch.SetShipOrbit(body.flightGlobalsIndex, 0, sma, inclinationDeg, 0, meanAnomalyDeg * Math.PI / 180, 0, 0);
            return "Set orbit: " + (sma - body.Radius) / 1000 + " km above " + body.bodyName + (inclinationDeg != 0 ? ", inclination " + inclinationDeg + " deg" : "");
        }

        /// <summary>
        /// Test helper for M1 steps 4 and 7: puts the active vessel <paramref name="height"/> m above the terrain at
        /// <paramref name="lat"/>/<paramref name="lon"/> on the slot and eases it down, using the same stock call as the
        /// Alt+F12 cheat menu's Set Position (upright, never under water).
        /// Verified in M1, after the PostOrbitSet floating-origin fix: a rover and a lander land and stay put.
        /// </summary>
        internal static string LandOnSlot(Pool.PoolSlot slot, double lat, double lon, double height)
        {
            CelestialBody body = slot.Body;
            FlightGlobals.fetch.SetVesselPosition(body.flightGlobalsIndex, lat, lon, height, 0, 0, true, true);
            return "Set position: " + height + " m above the terrain at " + lat + ", " + lon + " on " + body.bodyName + ", easing down";
        }

        private static string SlotMapText(GalaxyScenario sc)
        {
            var sb = new StringBuilder();
            foreach (PoolSlot s in PoolRegistry.Slots)
            {
                sb.Append(s.Definition.InternalName).Append(" [").Append(s.Definition.Role).Append("] index ")
                  .Append(s.Body != null ? s.Body.flightGlobalsIndex.ToString() : "-")
                  .Append("\n  live:  ").Append(s.CurrentId?.ToString() ?? "<parked>")
                  .Append("\n  saved: ").Append(sc?.SlotVbid(s.Definition.Slot)?.ToString() ?? "<parked>");
                if (s.Body != null)
                    sb.Append("\n  R ").Append(s.Body.Radius.ToString("0")).Append(" m, GM ").Append(s.Body.gravParameter.ToString("G6"))
                      .Append(", SOI ").Append(s.Body.sphereOfInfluence.ToString("G4"));
                sb.Append('\n');
            }
            return sb.ToString().TrimEnd();
        }
    }
}
