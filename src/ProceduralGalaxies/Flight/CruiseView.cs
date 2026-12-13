using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using ProceduralGalaxies.Core.Flight;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.Pool;
using UnityEngine;
using UnityEngine.Rendering;

namespace ProceduralGalaxies.Flight
{
    /// <summary>
    /// R36: the orbit lines at drive speed in the gap. Stock draws a ship's orbit about the root (a hyperbola with an
    /// eccentricity near 4e22 at 30 c) from float points 1e17 to 1e18 m apart, so the piece that passes the ship, its Ap/Pe
    /// and the target's AN/DN and closest-approach markers jump at every physics step. While the active vessel orbits the
    /// root and cruises at drive speed (<see cref="CourseCue.IsCruise"/>: a drive engaged, or over 1e7 m/s about the root),
    /// this hides the active vessel's orbit line and the target's (with their nodes and the target markers) in map view, and
    /// <see cref="CourseCueDraw"/> draws a straight course line and a closest-approach marker instead, in flight view and map
    /// view. Stock draws no orbit lines in flight view.
    /// <para>The lines are hidden by skipping stock's drawing while the cruise lasts (the patches below); no draw mode, filter
    /// or other map setting is changed, so stock draws them again, with the player's settings, at the next frame after the
    /// cruise ends: the drive off and the ship slowed, the SOI stop or a drop-out (the main body is no longer the root),
    /// another vessel made active, or a scene change.</para>
    /// <para>Costs nothing in a star system (one reference compare a frame); in the gap a drive check four times a second;
    /// while cruising a few vector sums a frame.</para> Main thread.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    internal sealed class CruiseView : MonoBehaviour
    {
        /// <summary>Real seconds between checks in the gap while not cruising.</summary>
        internal const float CheckSeconds = 0.25f;

        private const float LabelSeconds = 0.25f;
        private const float StarSeconds = 0.5f;

        // Read by the patches every frame: kept in statics so a skipped draw costs one field read.
        internal static bool Cruising { get; private set; }
        internal static Vessel Ship { get; private set; }
        private static Vessel targetVessel;
        private static CelestialBody targetBody;

        // ---- readouts (dev routes, the in-game test)
        internal static int Begins { get; private set; }
        internal static int Ends { get; private set; }
        internal static string LastBegin { get; private set; }
        internal static string LastEnd { get; private set; }
        internal static int LinesSkipped;
        internal static int PatchesSkipped;
        internal static int MarkerPasses;
        internal static int IconsLimited;

        /// <summary>What the cue shows now (computed each frame while cruising).</summary>
        internal static readonly Cue Now = new Cue();

        internal sealed class Cue
        {
            internal bool Valid;
            internal Vector3d DirectionWorld;    // unit, world axes
            internal double SpeedMps;
            internal Vbid Star;
            internal string StarName;
            internal string StarSource;          // "target", "flight", "course"
            internal CourseApproach Approach;
            internal bool HasStar;
            internal Vector3d ClosestOffsetWorld; // from the ship to the closest point, world axes, metres
            internal string Label;
        }

        private float nextCheck;
        private float nextLabel;
        private float nextStar;
        private Vbid starCached;
        private int starMoves = -1;
        private Double3 starLayout;
        private double starSoi;
        private bool starOk;
        private CourseCueDraw draw;

        private void Start()
        {
            draw = gameObject.AddComponent<CourseCueDraw>();
            draw.enabled = false;
            GameEvents.onGameSceneLoadRequested.Add(OnSceneLoad);
            GameEvents.onVesselChange.Add(OnVesselChange);
        }

        private void OnDestroy()
        {
            GameEvents.onGameSceneLoadRequested.Remove(OnSceneLoad);
            GameEvents.onVesselChange.Remove(OnVesselChange);
            End("the flight scene closed");
        }

        private void OnSceneLoad(GameScenes s) => End("scene change to " + s);

        private void OnVesselChange(Vessel v)
        {
            if (Cruising && v != Ship) End("another vessel is active");
            nextCheck = 0;
        }

        /// <summary>Dev only (the before pictures): stock's drawing stands, no cue.</summary>
        internal static bool DevOff;

        private void Update()
        {
            Vessel v = FlightGlobals.ready && !DevOff ? FlightGlobals.ActiveVessel : null;
            if (v == null || v.orbit == null || !OriginRoot.IsOrigin(v.mainBody))
            {
                if (Cruising) End(v == null ? "no active vessel" : "the main body is " + (v.mainBody != null ? v.mainBody.bodyName : "none"));
                return;
            }
            if (!Cruising && Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + CheckSeconds;
            if (Cruising && v != Ship) End("another vessel is active");
            try
            {
                double ut = Planetarium.GetUniversalTime();
                Vector3d vel = CourseWatch.CourseVelocity(v, ut);
                double speed = vel.magnitude;
                bool engaged = WarpDrives.EngagedOn(v) != null;
                if (!CourseCue.IsCruise(engaged, speed))
                {
                    if (Cruising) End("the drive is off and the ship is below drive speed (" + speed.ToString("E2", CultureInfo.InvariantCulture) + " m/s)");
                    return;
                }
                if (!Cruising) Begin(v, engaged, speed);
                Track(v, ut, vel, speed);
            }
            catch (Exception e)
            {
                Log.Error("Cruise view: the check threw: " + e);
                End("the check threw");
                nextCheck = Time.unscaledTime + 5f;
            }
        }

        private void Begin(Vessel v, bool engaged, double speed)
        {
            Cruising = true;
            Ship = v;
            Begins++;
            nextLabel = 0;
            nextStar = 0;
            LastBegin = "'" + v.vesselName + "' at " + speed.ToString("E3", CultureInfo.InvariantCulture) + " m/s" + (engaged ? ", drive engaged" : "");
            if (draw != null) draw.enabled = true;
            Log.Info("Cruise view: cruising (" + LastBegin + "): its orbit lines are hidden, the course line is drawn.");
        }

        private void End(string why)
        {
            if (!Cruising) return;
            Cruising = false;
            Ship = null;
            targetVessel = null;
            targetBody = null;
            Now.Valid = false;
            Ends++;
            LastEnd = why;
            if (draw != null) draw.enabled = false;
            Log.Info("Cruise view: the cruise ended (" + why + "): stock's orbit lines are back.");
        }

        /// <summary>The target, and the cue's numbers for this frame.</summary>
        private void Track(Vessel v, double ut, Vector3d vel, double speed)
        {
            ITargetable t = FlightGlobals.fetch != null ? FlightGlobals.fetch.VesselTarget : null;
            if (t is UnityEngine.Object o && o == null) t = null;   // destroyed
            targetVessel = t?.GetVessel();
            targetBody = t as CelestialBody;

            Cue c = Now;
            c.SpeedMps = speed;
            Vector3d dirLayout = speed > 0 ? vel / speed : Vector3d.zero;
            c.DirectionWorld = Planetarium.Zup.WorldToLocal(dirLayout).xzy;
            c.Valid = speed > 0;

            Vbid star = PickStar(v, t, out string source);
            if (star != null && !star.Equals(starCached)) nextStar = 0;
            if (star != null && (Time.unscaledTime >= nextStar || starMoves != OriginRoot.Moves || StarPlaces.IsLoaded(star)))
            {
                starCached = star;
                starMoves = OriginRoot.Moves;
                nextStar = Time.unscaledTime + StarSeconds;
                starOk = StarLayout(star, ut, out starLayout, out starSoi);
            }
            c.HasStar = star != null && starOk;
            if (!c.HasStar)
            {
                c.Star = null;
                c.Label = null;
                return;
            }
            Double3 p = D(OriginRoot.ReadPos(v.orbit, ut));
            c.Approach = CourseCue.Closest(p, D(vel), starLayout, starSoi);
            c.ClosestOffsetWorld = c.Approach.Ahead ? Planetarium.Zup.WorldToLocal(dirLayout * c.Approach.AlongM).xzy : Vector3d.zero;
            if (!star.Equals(c.Star) || Time.unscaledTime >= nextLabel)
            {
                nextLabel = Time.unscaledTime + LabelSeconds;
                c.Star = star;
                c.StarSource = source;
                c.StarName = StarPlaces.NameOf(star);
                c.Label = CourseCue.Label(c.StarName, c.Approach, TimeWarp.CurrentRate);
            }
        }

        /// <summary>The target's star (a star, or a body of a star's system), else the flight record's, else the course watch's (R19).</summary>
        private static Vbid PickStar(Vessel v, ITargetable t, out string source)
        {
            source = "target";
            if (t is StarTarget st && st.Star != null) return st.Star;
            if (t is CelestialBody b)
            {
                Vbid id = OriginRoot.IdOf(OriginRoot.StarFor(b));
                if (id != null) return id;
            }
            FlightRecord r = FlightRecords.For(v);
            source = "flight";
            if (r != null) return r.Star;
            r = CourseWatch.Held(v);
            source = "course";
            return r?.Star;
        }

        /// <summary>A star's place about the root in the layout frame and its sphere of influence; false when unknown.</summary>
        private static bool StarLayout(Vbid star, double ut, out Double3 layout, out double soi)
        {
            layout = default;
            soi = GalaxyObjects.SphereOfInfluenceM(star);
            CelestialBody b = StarPlaces.BodyOf(star);
            if (b != null && b.sphereOfInfluence > 0 && !double.IsInfinity(b.sphereOfInfluence)) soi = b.sphereOfInfluence;
            if (b != null && b.orbit != null && OriginRoot.IsOrigin(b.referenceBody))
            {
                layout = D(OriginRoot.ReadPos(b.orbit, ut));
                return true;
            }
            if (!StarPlaces.WorldPosition(star, out Vector3d world)) return false;
            layout = OriginRoot.LayoutOfWorld(world);
            return true;
        }

        private static Double3 D(Vector3d v) => new Double3(v.x, v.y, v.z);

        // ------------------------------------------------------------------ for the patches

        /// <summary>True while <paramref name="r"/> draws the cruising ship's orbit or its target's.</summary>
        internal static bool Hides(OrbitRendererBase r)
        {
            if (!Cruising || r == null) return false;
            if (r.vessel != null) return r.vessel == Ship || (targetVessel != null && r.vessel == targetVessel);
            return r.celestialBody != null && targetBody != null && r.celestialBody == targetBody;
        }

        /// <summary>For the dev routes and the in-game test.</summary>
        internal static Dictionary<string, object> Readout()
        {
            Cue c = Now;
            var d = new Dictionary<string, object>
            {
                { "cruising", Cruising }, { "ship", Ship != null ? Ship.vesselName : null }, { "begins", Begins }, { "ends", Ends },
                { "lastBegin", LastBegin }, { "lastEnd", LastEnd }, { "linesSkipped", LinesSkipped }, { "patchesSkipped", PatchesSkipped },
                { "markerPasses", MarkerPasses }, { "iconsLimited", IconsLimited },
                { "targetVessel", targetVessel != null ? targetVessel.vesselName : null }, { "targetBody", targetBody != null ? targetBody.bodyName : null },
            };
            if (Cruising && c.Valid)
            {
                d["speedMps"] = c.SpeedMps;
                d["directionWorld"] = new[] { c.DirectionWorld.x, c.DirectionWorld.y, c.DirectionWorld.z };
                d["hasStar"] = c.HasStar;
                if (c.HasStar)
                {
                    d["star"] = c.Star?.ToString();
                    d["starName"] = c.StarName;
                    d["starSource"] = c.StarSource;
                    d["alongM"] = c.Approach.AlongM;
                    d["missM"] = c.Approach.MissM;
                    d["soiM"] = c.Approach.SphereOfInfluenceM;
                    d["timeS"] = c.Approach.TimeS;
                    d["enters"] = c.Approach.Enters;
                    d["label"] = c.Label;
                }
            }
            CourseCueDraw.AddReadout(d);
            return d;
        }
    }

    /// <summary>
    /// R36: the course line and the closest-approach marker, drawn only while <see cref="CruiseView"/> reports a cruise (the
    /// behaviour is disabled otherwise, so it costs nothing). The line runs from the ship along its course velocity to the
    /// closest point to the star the cue names, or on to the vanishing point when there is none; the marker sits at the closest
    /// point with a short label (the star's name, the miss distance against its SOI, the time). Everything is worked out
    /// relative to the ship in double precision and projected through the camera that draws the view (the flight camera, or
    /// the map's camera in scaled space), so it holds still at any speed. Lines and the marker are drawn after that camera,
    /// under KSP's UI; the label with IMGUI. Hidden with the UI (F2) and while the galaxy map is open. Main thread.
    /// </summary>
    internal sealed class CourseCueDraw : MonoBehaviour
    {
        /// <summary>
        /// Stock's own blue for the active vessel's first orbit patch, as it looks on screen: what the hidden line would have
        /// been drawn in (the owner asked for KSP's orbit blue). The fallback, when the read fails, is the colour stock 1.12.5
        /// draws by default, sampled from its map view: RGB (0, 132, 140).
        /// </summary>
        internal static readonly Color StockOrbitBlue = new Color(0f, 0.518f, 0.549f, 1f);

        private const float LineWidthPx = 2f;
        private const float MarkerPx = 9f;

        // The line in the orbit's colour; the marker and the label in lighter tints of it, so they read against the dark sky
        // and the galaxy band. UI-VERIFY: the tints' readability in both views.
        private static Color lineColor = StockOrbitBlue, markerColor = Tint(StockOrbitBlue, 0.35f), labelColor = Tint(StockOrbitBlue, 0.6f);
        private static string colorSource = "default";
        private static Vessel colorFor;
        private static float nextColorRead;

        private static Color Tint(Color c, float towardWhite) => new Color(
            Mathf.Lerp(c.r, 1f, towardWhite), Mathf.Lerp(c.g, 1f, towardWhite), Mathf.Lerp(c.b, 1f, towardWhite), 0.95f);

        /// <summary>
        /// Reads the colour once a second (and for a new ship). M1-VERIFY (decompile 1.12.5): PatchedConicRenderer colours the
        /// active vessel's patch i with <c>MapView.PatchColors[i]</c> (<c>GetPatchColor</c>) through
        /// <c>PatchRendering.SetColor</c>, which keeps it as <c>nodeColor</c> and draws the line in <c>patchColor</c> = half of
        /// it (alpha kept) with MapView's additive orbit-line material, which doubles it again: on screen the line is
        /// <c>nodeColor</c>. So this takes the first patch's <c>nodeColor</c> (a mod that recolours orbits through
        /// <c>SetColor</c> or <c>MapView.PatchColors</c> is followed), else <c>MapView.PatchColors[0]</c>, else the default.
        /// </summary>
        private static void ReadColor(Vessel v)
        {
            if (v == colorFor && Time.unscaledTime < nextColorRead) return;
            colorFor = v;
            nextColorRead = Time.unscaledTime + 1f;
            Color c = StockOrbitBlue;
            string from = "default";
            try
            {
                List<PatchRendering> patches = v != null && v.patchedConicRenderer != null ? v.patchedConicRenderer.patchRenders : null;
                if (patches != null && patches.Count > 0 && patches[0] != null && patches[0].nodeColor.a > 0)
                {
                    c = patches[0].nodeColor;
                    from = "patch";
                }
                else if (MapView.fetch != null && MapView.PatchColors != null && MapView.PatchColors.Length > 0 && MapView.PatchColors[0].a > 0)
                {
                    c = MapView.PatchColors[0];
                    from = "MapView";
                }
            }
            catch (Exception e)
            {
                if (colorSource != "failed") Log.Warn("Course cue: reading stock's orbit colour failed; the default blue stands: " + e.Message);
                from = "failed";
            }
            c.a = 1f;
            lineColor = c;
            markerColor = Tint(c, 0.35f);
            labelColor = Tint(c, 0.6f);
            colorSource = from;
        }

        private static Material material;
        private static bool noShader;
        private GUIStyle label;
        private bool uiHidden;

        // The last frame drawn: for the label (OnGUI runs after the cameras) and the readouts.
        private static int drawnFrame = -1;
        private static string drawnView;
        private static Vector2 shipPx, endPx, markerPx;
        private static bool markerShown, markerAtEdge, lineShown;
        private static Rect labelRect;
        private static int frames;

        private void Awake() => useGUILayout = false;

        private void Start()
        {
            GameEvents.onHideUI.Add(OnHideUI);
            GameEvents.onShowUI.Add(OnShowUI);
        }

        private void OnDestroy()
        {
            GameEvents.onHideUI.Remove(OnHideUI);
            GameEvents.onShowUI.Remove(OnShowUI);
        }

        private void OnHideUI() => uiHidden = true;

        private void OnShowUI() => uiHidden = false;

        private void OnEnable() => Camera.onPostRender += OnCameraPostRender;

        private void OnDisable()
        {
            Camera.onPostRender -= OnCameraPostRender;
            drawnFrame = -1;
            // Runs when the cruise ends (draw.enabled = false) and when the flight scene unloads: drop the static reference,
            // or the last cruise's Vessel outlives its scene (2026-12-13 holder scan).
            colorFor = null;
        }

        /// <summary>The camera that draws the view now: the map's in map view, else the flight camera.</summary>
        private static Camera ViewCamera(out bool map)
        {
            map = MapView.MapIsEnabled;
            if (map) return PlanetariumCamera.Camera;
            return FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : null;
        }

        private void OnCameraPostRender(Camera cam)
        {
            if (cam == null || uiHidden || !CruiseView.Cruising || GalaxyMap.GalaxyMapMode.IsOpen) return;
            Camera want = ViewCamera(out bool map);
            if (cam != want) return;
            CruiseView.Cue c = CruiseView.Now;
            Vessel v = CruiseView.Ship;
            if (!c.Valid || v == null) return;
            try
            {
                Draw(cam, map, v, c);
            }
            catch (Exception e)
            {
                Log.Error("Course cue: drawing threw: " + e);
                enabled = false;
            }
        }

        private void Draw(Camera cam, bool map, Vessel v, CruiseView.Cue c)
        {
            // Positions relative to the camera, in the camera's space: world metres in flight view, scaled space on the map.
            double scale = map ? ScaledSpace.InverseScaleFactor : 1.0;
            Vector3d shipAt = map ? ScaledSpace.LocalToScaledSpace(v.CoMD) : v.CoMD;
            Vector3d eye = cam.transform.position;
            Quaternion toLocal = Quaternion.Inverse(cam.transform.rotation);
            Vector3d a = Local(toLocal, shipAt - eye);
            Vector3d dir = Local(toLocal, c.DirectionWorld);
            // To the closest point when it is ahead, else far enough that it projects onto the vanishing point.
            double reach = c.HasStar && c.Approach.Ahead ? c.Approach.AlongM * scale : 0;
            double far = Math.Max(reach, 1e7 * Math.Max(a.magnitude, 1.0));
            Vector3d b = a + dir * (reach > 0 ? reach : far);
            float near = cam.nearClipPlane * 1.01f;

            lineShown = Clip(ref a, ref b, near) && Project(cam, a, out shipPx) && Project(cam, b, out endPx);
            markerShown = false;
            if (c.HasStar && c.Approach.Ahead)
            {
                Vector3d m = Local(toLocal, shipAt - eye + c.ClosestOffsetWorld * scale);
                markerShown = Place(cam, m, out markerPx, out markerAtEdge);
            }

            if (material == null && !MakeMaterial()) return;
            ReadColor(v);
            GL.PushMatrix();
            material.SetPass(0);
            GL.LoadPixelMatrix();
            GL.Begin(GL.QUADS);
            float ui = Mathf.Max(0.5f, GameSettings.UI_SCALE);
            if (lineShown) Segment(shipPx, endPx, LineWidthPx * ui, lineColor);
            if (markerShown)
            {
                Color mc = markerColor;
                if (markerAtEdge) mc.a *= 0.6f;
                Diamond(markerPx, MarkerPx * ui, mc);
            }
            GL.End();
            GL.PopMatrix();
            drawnFrame = Time.frameCount;
            drawnView = map ? "map" : "flight";
            frames++;
        }

        private static Vector3d Local(Quaternion toLocal, Vector3d world)
        {
            // A rotation keeps the length; the float turn costs only relative precision (1e-7), not absolute.
            double len = world.magnitude;
            if (!(len > 0)) return Vector3d.zero;
            Vector3 unit = toLocal * (Vector3)(world / len);
            return new Vector3d(unit.x, unit.y, unit.z) * len;
        }

        /// <summary>Cuts the segment at the near plane (camera space, +z ahead); false when it is all behind.</summary>
        private static bool Clip(ref Vector3d a, ref Vector3d b, double near)
        {
            bool aIn = a.z >= near, bIn = b.z >= near;
            if (!aIn && !bIn) return false;
            if (aIn && bIn) return true;
            double t = (near - a.z) / (b.z - a.z);
            Vector3d cut = a + (b - a) * t;
            if (aIn) b = cut;
            else a = cut;
            return true;
        }

        /// <summary>A camera-space point (ahead of the near plane) to screen pixels.</summary>
        private static bool Project(Camera cam, Vector3d p, out Vector2 px)
        {
            px = default;
            // Scaled to a unit-ish length first: the projection only needs the direction.
            double len = p.magnitude;
            if (!(len > 0) || !(p.z > 0)) return false;
            Vector3d u = p / len;
            Vector4 clip = cam.projectionMatrix * new Vector4((float)u.x, (float)u.y, (float)-u.z, (float)(1.0 / len));
            if (!(clip.w > 0)) return false;
            Rect r = cam.pixelRect;
            px = new Vector2((clip.x / clip.w * 0.5f + 0.5f) * r.width + r.x, (clip.y / clip.w * 0.5f + 0.5f) * r.height + r.y);
            return !(float.IsNaN(px.x) || float.IsNaN(px.y) || float.IsInfinity(px.x) || float.IsInfinity(px.y));
        }

        /// <summary>The marker's place: on screen, or held at the edge on its side (as the star target's ring is).</summary>
        private static bool Place(Camera cam, Vector3d p, out Vector2 px, out bool edge)
        {
            Rect r = cam.pixelRect;
            float pad = MarkerPx * 2f;
            px = default;
            bool ahead = p.z > 0 && Project(cam, p, out px);
            if (!ahead)
            {
                // Behind the camera: held on the edge on the side it lies (where the course line leaves the screen).
                Vector3d q = new Vector3d(p.x, p.y, Math.Max(Math.Abs(p.z), 1e-6 * p.magnitude));
                if (!Project(cam, q, out px)) { edge = false; return false; }
            }
            edge = !ahead || px.x < r.x + pad || px.y < r.y + pad || px.x > r.xMax - pad || px.y > r.yMax - pad;
            if (!edge) return true;
            float cx = r.center.x, cy = r.center.y;
            float dx = px.x - cx, dy = px.y - cy;
            if (Mathf.Abs(dx) < 1e-3f && Mathf.Abs(dy) < 1e-3f) dy = -1f;
            float k = Mathf.Min(Mathf.Abs(dx) > 1e-3f ? (r.width / 2f - pad) / Mathf.Abs(dx) : float.MaxValue,
                                Mathf.Abs(dy) > 1e-3f ? (r.height / 2f - pad) / Mathf.Abs(dy) : float.MaxValue);
            px = new Vector2(cx + dx * k, cy + dy * k);
            return true;
        }

        private static void Segment(Vector2 a, Vector2 b, float width, Color color)
        {
            Vector2 d = b - a;
            float len = d.magnitude;
            if (!(len > 0.5f)) return;
            // Long segments (to the vanishing point) are cut to the screen's reach so the quad stays well conditioned.
            if (len > 1e5f)
            {
                b = a + d * (1e5f / len);
                d = b - a;
                len = 1e5f;
            }
            Vector2 n = new Vector2(-d.y, d.x) / len * (width / 2f);
            GL.Color(color);
            GL.Vertex3(a.x - n.x, a.y - n.y, 0);
            GL.Vertex3(a.x + n.x, a.y + n.y, 0);
            GL.Vertex3(b.x + n.x, b.y + n.y, 0);
            GL.Vertex3(b.x - n.x, b.y - n.y, 0);
        }

        private static void Diamond(Vector2 c, float size, Color color)
        {
            float s = size / 2f, t = Mathf.Max(1.5f, size / 4.5f);
            // An outline: four bars round the point, the point itself left clear.
            Segment(new Vector2(c.x, c.y + s), new Vector2(c.x + s, c.y), t, color);
            Segment(new Vector2(c.x + s, c.y), new Vector2(c.x, c.y - s), t, color);
            Segment(new Vector2(c.x, c.y - s), new Vector2(c.x - s, c.y), t, color);
            Segment(new Vector2(c.x - s, c.y), new Vector2(c.x, c.y + s), t, color);
        }

        private static bool MakeMaterial()
        {
            if (noShader) return false;
            // Unity's own debug shader, always in a build (also the rock collider shapes): plain colour, settable blending.
            Shader s = Shader.Find("Hidden/Internal-Colored");
            if (s == null)
            {
                noShader = true;
                Log.Warn("Course cue: Hidden/Internal-Colored not found; the course line is not drawn.");
                return false;
            }
            material = new Material(s) { name = "PG course cue", hideFlags = HideFlags.HideAndDontSave };
            material.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            material.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            material.SetInt("_Cull", (int)CullMode.Off);
            material.SetInt("_ZWrite", 0);
            material.SetInt("_ZTest", (int)CompareFunction.Always);
            return true;
        }

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            if (drawnFrame != Time.frameCount || !markerShown || uiHidden) return;
            string text = CruiseView.Now.Label;
            if (string.IsNullOrEmpty(text)) return;
            float ui = Mathf.Max(0.5f, GameSettings.UI_SCALE);
            if (label == null)
                label = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.UpperLeft, fontSize = Mathf.RoundToInt(12 * ui), wordWrap = false };
            label.normal.textColor = labelColor;
            if (!ReferenceEquals(text, sizedText))
            {
                sizedText = text;
                labelSize = label.CalcSize(new GUIContent(text)) + new Vector2(4, 2);
            }
            float w = labelSize.x, h = labelSize.y;
            float mx = markerPx.x, my = Screen.height - markerPx.y;   // from the top
            float m = MarkerPx * ui;
            bool hasRing = RingRect(ui, out Rect ring);
            Rect r = default;
            bool placed = false;
            if (!markerAtEdge)
            {
                // UI-VERIFY: beside the marker, right and below it, else left, else above: the first place that is on screen and
                // clear of KSP's own panels and of the star's ring and name (StarTargetMarker, map view).
                for (int i = 0; i < 4 && !placed; i++)
                {
                    r = new Rect(i % 2 == 0 ? mx + m : mx - m - w, i < 2 ? my + m * 0.5f : my - m * 0.5f - h, w, h);
                    placed = Clear(r, ui) && !(hasRing && r.Overlaps(ring));
                }
            }
            if (!placed)
            {
                // UI-VERIFY: with the marker held at the screen's edge (under KSP's toolbars as often as not), or no clear place
                // beside it, the label goes to the top left under the time and warp panel, where neither view puts anything;
                // to the top right, left of the app toolbar, when the marker or the star's ring is there.
                r = new Rect(10 * ui, 78 * ui, w, h);
                if (Near(r, mx, my, 2 * m) || (hasRing && r.Overlaps(ring))) r.x = Screen.width - w - 50 * ui;
            }
            r.x = Mathf.Clamp(r.x, 0, Mathf.Max(0, Screen.width - w));
            r.y = Mathf.Clamp(r.y, 0, Mathf.Max(0, Screen.height - h));
            labelRect = r;
            GUI.Label(r, text, label);
        }

        private string sizedText;
        private Vector2 labelSize;

        /// <summary>
        /// On screen and clear of KSP's own panels: the time and warp panel (top left), the altimeter (top centre, flight view),
        /// the navball (bottom centre), the staging stack (bottom left) and the app toolbar (right edge).
        /// </summary>
        private static bool Clear(Rect r, float ui)
        {
            float sw = Screen.width, sh = Screen.height;
            if (r.xMin < 0 || r.yMin < 0 || r.xMax > sw - 44 * ui || r.yMax > sh) return false;
            // UI-VERIFY: the panels' extents at UI scale 1 (KSP 1.12.5, 1024x576 and up), scaled with the UI.
            return !r.Overlaps(new Rect(0, 0, 345 * ui, 72 * ui))
                && !r.Overlaps(new Rect(sw / 2 - 160 * ui, 0, 330 * ui, 88 * ui))
                && !r.Overlaps(new Rect(sw / 2 - 150 * ui, sh - 255 * ui, 300 * ui, 255 * ui))
                && !r.Overlaps(new Rect(0, sh - 225 * ui, 190 * ui, 225 * ui));
        }

        /// <summary>The star ring StarTargetMarker drew last (map view), with its name and distance under it; false when none.</summary>
        private static bool RingRect(float ui, out Rect ring)
        {
            ring = default;
            var last = StarTargetMarker.Last;
            if (!MapView.MapIsEnabled || last == null) return false;
            float size = StarTargetMarker.SizePx * ui;
            ring = new Rect(last.Value.x - 120f, last.Value.y - size / 2f, 240f, size + 42f);
            return true;
        }

        private static bool Near(Rect r, float x, float y, float margin) =>
            x > r.xMin - margin && x < r.xMax + margin && y > r.yMin - margin && y < r.yMax + margin;

        internal static void AddReadout(Dictionary<string, object> d)
        {
            bool drawn = drawnFrame >= 0 && Time.frameCount - drawnFrame <= 1;
            d["drawFrames"] = frames;
            d["drawnThisFrame"] = drawn;
            d["drawnView"] = drawn ? drawnView : null;
            d["lineShown"] = drawn && lineShown;
            d["shipPx"] = new[] { shipPx.x, shipPx.y };
            d["endPx"] = new[] { endPx.x, endPx.y };
            d["markerShown"] = drawn && markerShown;
            d["markerAtEdge"] = markerAtEdge;
            d["markerPx"] = new[] { markerPx.x, markerPx.y };
            d["labelRect"] = new[] { labelRect.x, labelRect.y, labelRect.width, labelRect.height };
            d["noShader"] = noShader;
            d["colorSource"] = colorSource;
            d["lineColor"] = new[] { lineColor.r, lineColor.g, lineColor.b };
            try
            {
                List<PatchRendering> p = FlightGlobals.ActiveVessel?.patchedConicRenderer?.patchRenders;
                if (p != null && p.Count > 0 && p[0] != null)
                    d["stockPatchColor"] = new[] { p[0].patchColor.r, p[0].patchColor.g, p[0].patchColor.b, p[0].patchColor.a };
                Material m = MapView.OrbitLinesMaterial;
                d["stockLineShader"] = m != null && m.shader != null ? m.shader.name : null;
            }
            catch (Exception e)
            {
                d["stockColorError"] = e.Message;
            }
        }
    }

    // ---------------------------------------------------------------------- the stock drawing skipped while cruising

    /// <summary>
    /// R36: the cruising ship's and its target's orbit lines (<see cref="OrbitRenderer"/>: bodies, other vessels, and the
    /// active vessel's own when it has no patched conics) are not drawn. M1-VERIFY: stock's override sets
    /// <c>OrbitLine.active</c> and draws the spline in map view only (decompile 1.12.5, OrbitRenderer.DrawOrbit); with the
    /// line made inactive and the draw skipped nothing shows, and its next call after the cruise draws it as before.
    /// </summary>
    [HarmonyPatch(typeof(OrbitRenderer), "DrawOrbit")]
    internal static class CruiseView_OrbitLine
    {
        private static bool Prefix(OrbitRenderer __instance)
        {
            if (!CruiseView.Cruising || !CruiseView.Hides(__instance)) return true;
            if (__instance.OrbitLine != null && __instance.OrbitLine.active) __instance.OrbitLine.active = false;
            CruiseView.LinesSkipped++;
            return false;
        }
    }

    /// <summary>
    /// R36: those orbits' Ap, Pe, AN and DN nodes are not shown (their icon stays). M1-VERIFY: stock shows each node only
    /// when <c>GetCurrentDrawMode()</c> reaches its level (object icon at OBJ, Ap/Pe at OBJ_PE_AP, AN/DN at ALL).
    /// </summary>
    [HarmonyPatch(typeof(OrbitRendererBase), "GetCurrentDrawMode")]
    internal static class CruiseView_OrbitIcons
    {
        private static void Postfix(OrbitRendererBase __instance, ref OrbitRendererBase.DrawIcons __result)
        {
            if (__result <= OrbitRendererBase.DrawIcons.OBJ || !CruiseView.Cruising || !CruiseView.Hides(__instance)) return;
            __result = OrbitRendererBase.DrawIcons.OBJ;
            CruiseView.IconsLimited++;
        }
    }

    /// <summary>
    /// R36: the cruising ship's patched conics (its orbit and flight plan in map view, with their Ap/Pe nodes) are not drawn.
    /// M1-VERIFY: this is what stock's LateUpdate does itself in flight view (each patch's vector and nodes destroyed); after
    /// the cruise its next LateUpdate in map view makes them again (PatchRendering.UpdatePR: MakeVector when the vector is
    /// gone, which attaches the nodes).
    /// </summary>
    [HarmonyPatch(typeof(PatchedConicRenderer), "LateUpdate")]
    internal static class CruiseView_Patches
    {
        private static bool Prefix(PatchedConicRenderer __instance)
        {
            if (!CruiseView.Cruising || CruiseView.Ship == null || CruiseView.Ship.patchedConicRenderer != __instance) return true;
            Hide(__instance.patchRenders);
            Hide(__instance.flightPlanRenders);
            CruiseView.PatchesSkipped++;
            return false;
        }

        private static void Hide(List<PatchRendering> list)
        {
            if (list == null) return;
            foreach (PatchRendering pr in list)
            {
                if (pr == null) continue;
                pr.DestroyVector();
                pr.DestroyUINodes();
            }
        }
    }

    /// <summary>
    /// R36: the target markers (AN/DN against the target, closest approaches) of the cruising ship are not shown.
    /// M1-VERIFY: stock's UpdateNodesAndVectors (decompile 1.12.5) works out each marker, then draws the lines and updates
    /// the nodes; afterwards every marker but the cursor's is set invisible, its node updated and its line removed (stock
    /// makes the line again when it next shows the marker).
    /// </summary>
    [HarmonyPatch(typeof(OrbitTargeter), "UpdateNodesAndVectors")]
    internal static class CruiseView_TargetMarkers
    {
        // Made at first use, inside the try: a missing field turns this off instead of breaking stock's LateUpdate.
        private static AccessTools.FieldRef<OrbitTargeter, List<OrbitTargeter.Marker>> markers;
        private static AccessTools.FieldRef<OrbitTargeter, OrbitTargeter.CursorMarker> cursorMarker;
        private static bool failed;

        private static void Postfix(OrbitTargeter __instance)
        {
            if (failed || !CruiseView.Cruising || CruiseView.Ship == null || CruiseView.Ship.orbitTargeter != __instance) return;
            try
            {
                if (markers == null)
                {
                    markers = AccessTools.FieldRefAccess<OrbitTargeter, List<OrbitTargeter.Marker>>("markers");
                    cursorMarker = AccessTools.FieldRefAccess<OrbitTargeter, OrbitTargeter.CursorMarker>("cursorMarker");
                }
                List<OrbitTargeter.Marker> list = markers(__instance);
                if (list == null) return;
                OrbitTargeter.Marker cursor = cursorMarker(__instance);
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    OrbitTargeter.Marker m = list[i];
                    if (m == null || m == cursor) continue;
                    m.Update(false, false);
                    m.DestroyLine();
                    if (m.mn != null) m.NodeUpdate();
                }
                CruiseView.MarkerPasses++;
            }
            catch (Exception e)
            {
                failed = true;
                Log.Error("Cruise view: hiding the target markers failed; stock's stay from now on: " + e);
            }
        }
    }
}
