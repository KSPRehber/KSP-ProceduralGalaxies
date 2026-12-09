using System;
using System.Collections.Generic;
using HarmonyLib;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;
using ProceduralGalaxies.Pool;
using ProceduralGalaxies.Swap;
using UnityEngine;

namespace ProceduralGalaxies.Flight
{
    /// <summary>Where a star is for flying: its body when loaded, else its real position in the live layout. Main thread.</summary>
    internal static class StarPlaces
    {
        /// <summary>The live body showing <paramref name="star"/>'s system (Kerbol for home), or null when it is not loaded.</summary>
        internal static CelestialBody BodyOf(Vbid star)
        {
            if (star == null || FlightGlobals.Bodies == null || FlightGlobals.Bodies.Count == 0) return null;
            if (HomeSystem.IsHome(star)) return FlightGlobals.Bodies[0];
            GalaxyScenario sc = GalaxyScenario.Instance;
            int g = sc != null ? sc.GroupShowing(star) : -1;
            if (g < 0) return null;
            CelestialBody b = InFlightReskin.ProxyStar(g);
            return b != null && star.Equals(InFlightReskin.ProxyStarShows(g)) ? b : null;
        }

        internal static bool IsLoaded(Vbid star) => BodyOf(star) != null;

        /// <summary>Unity world position of the star now: its body's when loaded, else its place in the layout (FD16).</summary>
        internal static bool WorldPosition(Vbid star, out Vector3d world)
        {
            CelestialBody b = BodyOf(star);
            if (b != null)
            {
                world = b.position;
                return true;
            }
            return OriginRoot.WorldOfStar(star, out world);
        }

        /// <summary>True when the root is anchored on <paramref name="star"/> (its positions are exact there).</summary>
        internal static bool RootOn(Vbid star)
        {
            Vbid on = OriginRoot.Anchor?.Star;
            return on != null && on.Equals(star);
        }

        /// <summary>True when <paramref name="v"/>'s main body is <paramref name="star"/> or one of its planets or moons.</summary>
        internal static bool InSystemOf(Vessel v, Vbid star)
        {
            if (v == null || v.mainBody == null || star == null || OriginRoot.IsOrigin(v.mainBody)) return false;
            Vbid id = OriginRoot.IdOf(OriginRoot.StarFor(v.mainBody));
            return id != null && id.Equals(star);
        }

        private static readonly Dictionary<string, string> names = new Dictionary<string, string>();

        /// <summary>
        /// The star's shown name: the loaded system's, else the player's name for it or its generated system name (generated
        /// once per star and kept), else its catalogue name.
        /// </summary>
        internal static string NameOf(Vbid star)
        {
            if (star == null) return "a star";
            if (HomeSystem.IsHome(star)) return TrackingStation.TrackingSource.HomeName();
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc != null && sc.IsLoaded(star))
            {
                string live = SystemLoader.NameOf(star);
                names[star.ToString()] = live;
                return live;
            }
            UI.GalaxyContext ctx = UI.GalaxyContext.Get();
            string key = star.ToString();
            if (!names.TryGetValue(key, out string generated))
            {
                generated = key;
                try
                {
                    // Generated stars and the galactic centre through the shared resolver (deep-sky plan DS9); home is Kerbol.
                    if (HomeSystem.IsHome(star)) generated = "Kerbol";
                    else if (ctx != null && star.Seed == ctx.Seed && Core.Systems.GalaxyObjects.TryStar(ctx.Stars, star, out StarRecord record) && record != null)
                        generated = Core.Systems.GalaxyObjects.CatalogName(record, ctx.Regions);
                }
                catch (Exception e)
                {
                    Log.Warn("Flight: naming " + key + " failed: " + e.Message);
                }
                names[key] = generated;
            }
            return ctx != null ? ctx.Edits.DisplayName(star, generated) : generated;
        }
    }

    /// <summary>
    /// A stock target for a star that is not loaded (docs/flying-plan.md FD11, probe F0.9): an empty point kept at the
    /// star's real position. Stock holds it as the vessel's target and the navball shows its marker, and SAS Target hold
    /// turns the ship to it; stock's map view draws nothing for it (<see cref="StarTargetMarker"/> does), and stock does not
    /// save it, so the flight record sets it again at every flight start (F0.9). One per scene. Main thread.
    /// </summary>
    internal sealed class StarTarget : MonoBehaviour, ITargetable
    {
        internal static StarTarget Current { get; private set; }

        internal Vbid Star { get; private set; }

        private string displayName = "";
        private Vector3d world;
        private bool placed;

        /// <summary>The target for <paramref name="star"/>, made or moved.</summary>
        internal static StarTarget For(Vbid star)
        {
            if (Current == null)
            {
                var go = new GameObject("PGStarTarget");
                Current = go.AddComponent<StarTarget>();
            }
            if (!star.Equals(Current.Star))
            {
                Current.Star = star;
                Current.displayName = StarPlaces.NameOf(star);
            }
            Current.Place();
            return Current;
        }

        internal static void Remove()
        {
            if (Current != null) Destroy(Current.gameObject);
            Current = null;
        }

        /// <summary>The target's world position now (moved with the floating origin every frame).</summary>
        internal Vector3d WorldPosition
        {
            get
            {
                if (!placed) Place();
                return world;
            }
        }

        private void Place()
        {
            placed = Star != null && OriginRoot.WorldOfStar(Star, out world);
            if (placed) transform.position = world;
        }

        private void LateUpdate() => Place();

        private void OnDestroy()
        {
            if (Current == this) Current = null;
        }

        public Transform GetTransform() => transform;
        public Vector3 GetObtVelocity() => Vector3.zero;
        public Vector3 GetSrfVelocity() => Vector3.zero;
        public Vector3 GetFwdVector() => Vector3.forward;
        public Vessel GetVessel() => null;
        public string GetName() => displayName;
        public string GetDisplayName() => displayName;
        public Orbit GetOrbit() => null;
        public OrbitDriver GetOrbitDriver() => null;
        public VesselTargetModes GetTargetingMode() => VesselTargetModes.Direction;
        public bool GetActiveTargetable() => false;
    }

    /// <summary>
    /// Keeps our target through stock's per-frame check. M1-VERIFY (seen in game, fly4 2026-12-09):
    /// <c>FlightGlobals.UpdateInformation</c> drops a target whose <c>GetOrbitDriver()</c> equals the main body's; the root
    /// (PGOrigin) has no orbit driver, so in the gap our null driver matched and stock cleared the target every frame (F0.9
    /// passed inside Kerbol's SOI, where the main body has one). This pair refuses only that automatic clear and only while
    /// our live <see cref="StarTarget"/> is the target; a player's own clear, or any other target, goes through.
    /// </summary>
    [HarmonyPatch(typeof(FlightGlobals), "UpdateInformation")]
    internal static class StarTarget_InStockCheck
    {
        internal static bool Inside;

        private static void Prefix() => Inside = true;

        private static void Finalizer() => Inside = false;
    }

    /// <summary>See <see cref="StarTarget_InStockCheck"/>.</summary>
    [HarmonyPatch(typeof(FlightGlobals), nameof(FlightGlobals.SetVesselTarget))]
    internal static class StarTarget_KeepOnStockClear
    {
        /// <summary>Dev: how many automatic clears were refused.</summary>
        internal static int Refused;

        private static bool Prefix(ITargetable tgt)
        {
            if (tgt != null || !StarTarget_InStockCheck.Inside) return true;
            FlightGlobals f = FlightGlobals.fetch;
            StarTarget ours = f != null ? f.VesselTarget as StarTarget : null;
            if (ours == null) return true;   // Unity null too: a destroyed target is cleared as stock means to
            Refused++;
            return false;
        }
    }

    /// <summary>
    /// Our own map-view marker for a recorded star that is not loaded (F0.9: stock draws none for a custom target): a ring with
    /// the star's name and distance, at the star's real direction, in flight map view; held at the screen's edge, on the
    /// star's side, while the star is off screen or behind the camera. Draws nothing when the active vessel has no flight
    /// record or its star is loaded (stock's own icon shows a loaded star). Main thread.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    internal sealed class StarTargetMarker : MonoBehaviour
    {
        internal const float SizePx = 18;

        private static Texture2D tex;
        private GUIStyle label;

        /// <summary>Dev: the marker drawn on the last repaint (star, screen x, y from the top, held at the edge), or null.</summary>
        internal static (string star, float x, float y, bool edge)? Last { get; private set; }

        internal static int Repaints { get; private set; }

        // UI-VERIFY: an 18 px ring with the name and the distance under it reads as a destination on KSP's map.
        // No GUILayout here: Unity skips the layout pass for this behaviour (the marker is drawn with GUI.DrawTexture/Label).
        private void Awake() => useGUILayout = false;

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            Last = null;
            if (!MapView.MapIsEnabled || GalaxyMap.GalaxyMapMode.IsOpen) return;
            Vessel v = FlightGlobals.ActiveVessel;
            Core.Flight.FlightRecord r = FlightRecords.For(v);
            if (r == null || StarPlaces.IsLoaded(r.Star)) return;
            Camera cam = PlanetariumCamera.Camera;
            if (cam == null || !OriginRoot.WorldOfStar(r.Star, out Vector3d world)) return;
            Vector3 screen = cam.WorldToScreenPoint(ScaledSpace.LocalToScaledSpace(world));
            if (float.IsNaN(screen.x) || float.IsNaN(screen.y) || float.IsNaN(screen.z)) return;
            float size = SizePx * Mathf.Max(0.5f, GameSettings.UI_SCALE);
            float w = Screen.width, h = Screen.height;
            float x = screen.x, y = h - screen.y;
            bool edge = !(screen.z > 0) || x < size || y < size || x > w - size || y > h - size;
            if (edge)
            {
                // A point behind the camera projects mirrored through the centre; then held on the edge along its direction.
                float cx = w / 2f, cy = h / 2f;
                float dx = x - cx, dy = y - cy;
                if (!(screen.z > 0)) { dx = -dx; dy = -dy; }
                if (Mathf.Abs(dx) < 1e-3f && Mathf.Abs(dy) < 1e-3f) dy = 1f;
                float k = Mathf.Min(Mathf.Abs(dx) > 1e-3f ? (cx - size) / Mathf.Abs(dx) : float.MaxValue,
                                    Mathf.Abs(dy) > 1e-3f ? (cy - size) / Mathf.Abs(dy) : float.MaxValue);
                x = cx + dx * k;
                y = cy + dy * k;
            }
            // UI-VERIFY: the ring held at the edge, at half strength, reads as "this way" rather than "here".
            Color was = GUI.color;
            if (edge) GUI.color = new Color(1f, 1f, 1f, 0.6f);
            GUI.DrawTexture(new Rect(x - size / 2f, y - size / 2f, size, size), Marker());
            GUI.color = was;
            if (label == null)
                label = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.UpperCenter, fontSize = Mathf.RoundToInt(12 * Mathf.Max(0.5f, GameSettings.UI_SCALE)) };
            label.normal.textColor = new Color(0.95f, 0.85f, 0.45f, 0.95f);
            double d = (world - v.GetWorldPos3D()).magnitude;
            string text = StarPlaces.NameOf(r.Star) + "\n" + Core.Flight.FlightText.Distance(d);
            // The label under the ring, or above it at the bottom edge; kept on screen.
            float lx = Mathf.Clamp(x - 120f, 0f, Mathf.Max(0f, w - 240f));
            float ly = y + size / 2f + 1f;
            if (ly + 36f > h) ly = y - size / 2f - 37f;
            GUI.Label(new Rect(lx, ly, 240, 40), text, label);
            Last = (r.Star.ToString(), x, y, edge);
            Repaints++;
        }

        /// <summary>A thin warm ring with a dot, anti-aliased (48 px).</summary>
        private static Texture2D Marker()
        {
            if (tex != null) return tex;
            const int n = 48;
            float r = n / 2f;
            var ring = new Color(0.95f, 0.8f, 0.35f, 0.95f);
            var px = new Color[n * n];
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    float d = Mathf.Sqrt((i + 0.5f - r) * (i + 0.5f - r) + (j + 0.5f - r) * (j + 0.5f - r));
                    float a = Mathf.Clamp01(1.5f - Mathf.Abs(d - (r - 3f)) / 1.5f) + Mathf.Clamp01(4f - d) * 0.9f;
                    Color c = ring;
                    c.a *= Mathf.Clamp01(a);
                    px[j * n + i] = c;
                }
            tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "PG star target map marker", wrapMode = TextureWrapMode.Clamp };
            tex.SetPixels(px);
            tex.Apply(false, true);
            return tex;
        }
    }
}
