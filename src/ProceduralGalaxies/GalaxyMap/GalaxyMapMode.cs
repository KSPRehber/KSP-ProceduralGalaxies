using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Map;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;
using ProceduralGalaxies.Core.Surface;
using KSP.UI;
using ProceduralGalaxies.Swap;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;

namespace ProceduralGalaxies.GalaxyMap
{
    /// <summary>
    /// The galaxy map: our own full-screen mode (docs/p5-plan.md decision 6, research 19 §2.9) in the Tracking Station, flight
    /// and the Space Center.
    /// <list type="bullet">
    /// <item>A camera named "PG Galaxy Map Camera" just below KSP's UI camera, clearing to near black, drawing through one
    /// command buffer (<see cref="GalaxyMapScene"/>).</item>
    /// <item>Its own lock, "PG_GalaxyMap", for as long as it is open. The world cameras behind it are suspended and
    /// restored; in flight it leaves stock map view first and returns to it.</item>
    /// <item>Closed by the HUD button, Escape (after the navigator's own windows and panel), the hotkey, and forced closed on
    /// every scene change, so the lock never survives one.</item>
    /// </list>
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    internal sealed partial class GalaxyMapMode : MonoBehaviour
    {
        public const string LockId = "PG_GalaxyMap";
        private const float DragThresholdPx = 4;
        private const float DoubleClickS = 0.35f;
        private const float PickRadiusPx = 8;

        internal static GalaxyMapMode Instance { get; private set; }
        internal static bool IsOpen => Instance != null && Instance.open;

        private bool open;
        private GameObject cameraGo;
        private Camera cam;
        private CommandBuffer commands;
        private readonly List<Camera> suspended = new List<Camera>();
        private bool leftMapView;
        private MapWorker worker;
        private GalaxyMapScene scene;
        private GalaxyMapHud hud;
        private GalaxyMapCamera view;
        private ulong workerSeed;
        private int workerDensity = -1;

        private int requestId;
        private GalaxyPosition requestedFocus;
        private double requestedWidth;
        private float nextRequest;
        private bool workerBusy;
        private List<SectorPhotometry> resolved = new List<SectorPhotometry>();
        private FrameMessage lastFrame;

        // Input state.
        private Vector2 pressAt, lastMouse;
        private bool leftDown, panning, middleDown, rightDown;
        private float lastClickTime = -10;
        private Vector2 lastClickAt;
        private float nextHover;
        private double pendingZoom;
        private Vector2 zoomAnchor;
        private const double ZoomEaseRate = 16;

        internal MapStarPick Hovered { get; private set; } = MapStarPick.None;
        /// <summary>The navigation service's selection: the map draws a ring on it.</summary>
        internal Vbid Selected => Navigation.Selected;
        private Vbid routeFrom, routeTo;
        internal double Exposure { get; set; }

        // ------------------------------------------------------------------ lifecycle

        private void Awake()
        {
            if (Instance != null) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            GameEvents.onGameSceneLoadRequested.Add(OnSceneLoadRequested);
        }

        private void OnDestroy()
        {
            if (Instance != this) return;
            GameEvents.onGameSceneLoadRequested.Remove(OnSceneLoadRequested);
            Close(false);
            Instance = null;
        }

        private void OnSceneLoadRequested(GameScenes next) => Close(false);

        internal static bool SceneAllowsMap(GameScenes s) =>
            s == GameScenes.SPACECENTER || s == GameScenes.TRACKSTATION || s == GameScenes.FLIGHT;

        /// <summary>Why the map cannot open now, or null when it can.</summary>
        internal static string CannotOpen()
        {
            if (!SceneAllowsMap(HighLogic.LoadedScene)) return "The galaxy map opens at the Space Center, in the Tracking Station and in flight.";
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc == null || !sc.IsInitialized) return "No galaxy in this save.";
            if (!GalaxyMapScene.ShadersReady()) return "The map shaders did not load: " + (Rendering.ShaderLibrary.Problem ?? "unsupported on this graphics API") + ".";
            if (SwapTransaction.Instance != null && SwapTransaction.Instance.Busy) return "A system change is in progress.";
            if (TravelTransaction.Instance != null && TravelTransaction.Instance.Busy) return "A trip is in progress.";
            if (FlightDriver.Pause) return "The game is paused.";
            return null;
        }

        internal static void Toggle()
        {
            if (Instance == null) return;
            if (Instance.open) Instance.Close(true);
            else Instance.Open();
        }

        internal string Open()
        {
            if (open) return null;
            string why = CannotOpen();
            if (why != null) { Log.Warn("Galaxy map: not opened: " + why); return why; }
            GalaxyScenario sc = GalaxyScenario.Instance;

            if (HighLogic.LoadedSceneIsFlight)
            {
                if (MapView.MapIsEnabled) { MapView.ExitMapView(); leftMapView = true; }
                CameraManager cm = CameraManager.Instance;
                if (cm != null && (cm.currentCameraMode == CameraManager.CameraMode.IVA || cm.currentCameraMode == CameraManager.CameraMode.Internal))
                    cm.SetCameraFlight();
            }
            InputLockManager.SetControlLock(LockMask(HighLogic.LoadedScene), LockId);

            var p = new GalaxyParameters(densityPerMille: sc.DensityPerMille);
            if (workerSeed != sc.Seed || workerDensity != sc.DensityPerMille)
            {
                // Another galaxy: forget the camera and the baked image.
                workerSeed = sc.Seed;
                workerDensity = sc.DensityPerMille;
                view = null;
                cachedImage = null;
                cachedVolume = null;
            }
            worker = new MapWorker(sc.Seed, p, cachedImage, cachedVolume);
            scene = new GalaxyMapScene(p);
            scene.SetGlobulars(GlobularMesh(worker));
            if (view == null)
            {
                view = new GalaxyMapCamera(p, new GalaxyPosition(new SectorCoord(0, 0, 0), 0, 0, 0), 130_000);
                view.PitchRad = Math.PI / 2;
            }

            Camera ui = UIMasterController.Instance != null ? UIMasterController.Instance.uiCamera : null;
            cameraGo = new GameObject("PG Galaxy Map Camera");
            cam = cameraGo.AddComponent<Camera>();
            cam.depth = (ui != null ? ui.depth : 90) - 1;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.008f, 0.008f, 0.016f, 1);
            cam.cullingMask = 0;
            // No mouse events from this camera: Unity's own mouse-event pass casts a ray from every camera when the mouse
            // moves, and it logged "Screen position out of view frustum" for ours (step 6c).
            cam.eventMask = 0;
            cam.allowHDR = false;
            cam.allowMSAA = false;
            cam.useOcclusionCulling = false;
            commands = new CommandBuffer { name = "PG galaxy map" };
            cam.AddCommandBuffer(CameraEvent.AfterForwardAlpha, commands);

            suspended.Clear();
            foreach (Camera c in Camera.allCameras)
                if (c != cam && c != ui && c.targetTexture == null && c.depth < cam.depth && c.enabled) { c.enabled = false; suspended.Add(c); }

            HideStockMapIcons(true);
            hud = new GalaxyMapHud(this);
            pendingZoom = 0;
            scene.SetHomeStar(HomeSystem.Position(p), StarColorOf(5772));
            regionLabels = MapRegionLabels.Build(new RegionMap(sc.Seed, p), p);
            scene.ShowConstellations = showConstellations;
            if (showConstellations) worker.RequestConstellations();
            open = true;
            requestedWidth = -1;
            nextRequest = 0;
            Log.Info("Galaxy map: opened in " + HighLogic.LoadedScene + "; suspended " + suspended.Count + " cameras");
            return null;
        }

        /// <summary>Closes the map. <paramref name="returnToMapView"/> is false on scene changes, when there is nothing to return to.</summary>
        internal void Close(bool returnToMapView)
        {
            if (!open) return;
            open = false;
            foreach (Camera c in suspended) if (c != null) c.enabled = true;
            suspended.Clear();
            HideStockMapIcons(false);
            InputLockManager.RemoveControlLock(LockId);
            if (cam != null && commands != null) cam.RemoveCommandBuffer(CameraEvent.AfterForwardAlpha, commands);
            commands?.Release();
            commands = null;
            if (cameraGo != null) Destroy(cameraGo);
            cameraGo = null;
            cam = null;
            scene?.Dispose();
            scene = null;
            hud?.Dispose();
            hud = null;
            resolved = new List<SectorPhotometry>();
            lastFrame = null;
            routeFrom = routeTo = null;
            pendingZoom = 0;
            systemTarget = null;
            systemTargetIsHome = false;
            pendingSystem = null;
            constellationLabels = null;
            Unlock();
            pendingFlyInto = null;
            enteredFromStock = false;
            rollHint = null;
            foreach (Texture2D tex in bodyTextures.Values) if (tex != null) Destroy(tex);
            bodyTextures.Clear();
            DropCloseUp(false);
            CancelLoad();
            requestedTextures.Clear();
            workerBusy = false;
            Hovered = MapStarPick.None;
            // The worker keeps its photometry cache only while the map is open (step 5: memory freed on close). The galaxy
            // image bytes stay with it, so reopening does not bake again.
            worker?.Dispose();
            GalaxyImageData image = worker?.Image;
            VolumeMessage volume = worker?.Volume;
            worker = null;
            cachedImage = image ?? cachedImage;
            cachedVolume = volume ?? cachedVolume;
            if (returnToMapView && leftMapView && HighLogic.LoadedSceneIsFlight) MapView.EnterMapView();
            leftMapView = false;
            Log.Info("Galaxy map: closed");
        }

        private static GalaxyImageData cachedImage;
        private static VolumeMessage cachedVolume;

        internal static ControlTypes LockMask(GameScenes scene)
        {
            ControlTypes m = ControlTypes.CAMERACONTROLS | ControlTypes.CAMERAMODES | ControlTypes.MAP_UI | ControlTypes.MAP_TOGGLE |
                             ControlTypes.TARGETING | ControlTypes.VESSEL_SWITCHING | ControlTypes.PAUSE;
            switch (scene)
            {
                case GameScenes.FLIGHT: m |= ControlTypes.ALL_SHIP_CONTROLS; break;
                case GameScenes.SPACECENTER: m |= ControlTypes.KSC_UI | ControlTypes.KSC_FACILITIES; break;
                case GameScenes.TRACKSTATION: m |= ControlTypes.TRACKINGSTATION_UI; break;
            }
            return m;
        }

        private static MeshMessage GlobularMesh(MapWorker w)
        {
            var sprites = new List<MapSprite>();
            foreach (var g in w.Deep.GlobularClusters) sprites.Add(MapSprites.FromGlobular(g));
            MapSpriteMesh m = MapSpriteMesh.Pack(sprites, new SectorCoord(0, 0, 0), w.Parameters);
            return MapWorker.Message(0, MapLayer.DeepSky, 0, m.Origin, m.Positions, m.Uv0, m.Colors, m.AdditiveIndices, null);
        }

        /// <summary>
        /// Stock map icons (vessels, the launch site) live on their own canvas under KSP's main canvas and would float over
        /// the galaxy: switched off while the map is open, in the scenes where they exist.
        /// </summary>
        private void HideStockMapIcons(bool hide)
        {
            if (hide)
            {
                if (HighLogic.LoadedScene != GameScenes.TRACKSTATION && !HighLogic.LoadedSceneIsFlight) return;
                Transform t = KSP.UI.Screens.Mapview.MapViewCanvasUtil.NodeContainer;
                Canvas c = t != null ? t.GetComponent<Canvas>() : null;
                if (c != null && c.enabled) { c.enabled = false; hiddenIcons = c; }
            }
            else
            {
                if (hiddenIcons != null) hiddenIcons.enabled = true;
                hiddenIcons = null;
            }
        }

        private Canvas hiddenIcons;

        // ------------------------------------------------------------------ per frame

        private void Update()
        {
            if (!open)
            {
                if (HotkeyPressed() && CannotOpen() == null) Open();
                else WatchStockZoomOut();
                return;
            }
            if (HotkeyPressed() || EscapePressed()) { Close(true); return; }

            view.SetScreen(Screen.width, Screen.height);
            HandleInput();
            view.Update(Time.unscaledDeltaTime);
            UpdateRoll(Time.unscaledDeltaTime);
            FollowLock();
            UpdateLoad();
            if (ReturnToStockMapIfZoomedIn()) return;

            if (!scene.ImageReady && worker.Image != null) scene.SetImage(worker.Image);
            if (!scene.VolumeReady && worker.Volume != null) scene.SetVolume(worker.Volume);
            while (worker.Results.TryDequeue(out object m))
            {
                if (m is SystemMessage sm) OnSystem(sm);
                else if (m is BodyTextureMessage bt) OnBodyTexture(bt);
                else if (m is ConstellationMessage cm) OnConstellations(cm);
                else scene.Accept(m);
            }
            foreach (FrameMessage f in scene.Upload())
            {
                if (f.Request != requestId) continue;
                resolved = f.Resolved;
                lastFrame = f;
                workerBusy = false;
                Log.Info("Galaxy map: frame " + f.Request + " in " + f.Ms.ToString("F0") + " ms: " + f.Timings);
            }
            MaybeRequest();
            UpdateRoute();
            UpdateSystemView();
            RequestVisibleTextures();
            HoverPick();
            hud.Tick();
        }

        private void LateUpdate()
        {
            if (!open || cam == null) return;
            // Something re-enabled a world camera behind us: switch it off again and say so.
            foreach (Camera c in suspended)
                if (c != null && c.enabled) { c.enabled = false; Log.Warn("Galaxy map: " + c.name + " was re-enabled; suspended it again."); }

            MapCameraSnapshot s = view.Snapshot();
            // World units stay light-years; the view matrix scales them by the camera distance, so camera space is in units of
            // that distance and the near plane is a sane 0.001 even at system scale (a near plane of 1e-11 ly broke Unity's
            // screen-to-ray maths: "Screen position out of view frustum" every frame). Projection is unchanged by the scale.
            float k = (float)(1 / Math.Max(s.DistanceLy, 1e-15));
            var w2c = Matrix4x4.identity;
            w2c.SetRow(0, new Vector4((float)s.Right.x * k, (float)s.Right.y * k, (float)s.Right.z * k, 0));
            w2c.SetRow(1, new Vector4((float)s.Up.x * k, (float)s.Up.y * k, (float)s.Up.z * k, 0));
            w2c.SetRow(2, new Vector4((float)-s.Forward.x * k, (float)-s.Forward.y * k, (float)-s.Forward.z * k, 0));
            w2c.SetRow(3, new Vector4(0, 0, 0, 1));
            cam.worldToCameraMatrix = w2c;
            cam.fieldOfView = (float)(s.VerticalFovRad * 180 / Math.PI);
            // A modest far plane (a million near planes): the map's shaders pin depth mid-range, so nothing is clipped at
            // the far end, and a huge far/near ratio made Unity's screen-to-ray maths fail at system scale.
            cam.nearClipPlane = (float)(s.NearLy * k);
            cam.farClipPlane = cam.nearClipPlane * 1e6f;
            scene.System?.Advance(Planetarium.GetUniversalTime());
            scene.Record(commands, s, GalaxyMapScene.Fades.For(view.ViewWidthLy), Exposure, view.ViewWidthLy);
            hud.Place(s, Labels(), Icons(s), VesselCountLabels(), DarkMarkers(s));
        }

        private bool HotkeyPressed() =>
            Input.GetKeyDown(KeyCode.G) && GameSettings.MODIFIER_KEY.GetKey(true) && !TypingInUi();

        /// <summary>Escape closes the map only when the navigator has nothing of its own open (window, then panel, then map).</summary>
        private bool EscapePressed() =>
            Input.GetKeyDown(KeyCode.Escape) && !TypingInUi() && !UI.NavigatorController.HandledEscapeThisFrame && !UI.NavigatorController.AnythingOpen;

        private static bool TypingInUi()
        {
            GameObject sel = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            return sel != null && sel.GetComponent<TMPro.TMP_InputField>() != null;
        }

        // ------------------------------------------------------------------ requests

        private void MaybeRequest()
        {
            if (Time.unscaledTime < nextRequest) return;
            double w = view.ViewWidthLy;
            bool changed = requestedWidth < 0;
            if (!changed)
            {
                double ratio = w / requestedWidth;
                var (dx, dy, dz) = requestedFocus.DeltaTo(view.Focus, view.Parameters);
                double moved = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                changed = ratio > 1.25 || ratio < 0.8 || moved > 0.15 * w;
            }
            if (!changed) return;
            requestId++;
            requestedFocus = view.Focus;
            requestedWidth = w;
            worker.Submit(new MapRequest { Id = requestId, Focus = view.Focus, ViewWidthLy = w, HeldSectors = scene.HeldSectors(), HeldClouds = scene.HeldClouds() });
            workerBusy = true;
            nextRequest = Time.unscaledTime + 0.15f;
        }

        // ------------------------------------------------------------------ input

        private static bool PointerOverUi() => EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();

        private void HandleInput()
        {
            Vector2 mouse = Input.mousePosition;
            bool overUi = PointerOverUi();

            // The wheel sets a zoom target that the view eases toward (about 70 ms to close most of the gap), about the
            // point under the cursor where the wheel last turned.
            // Only while KSP has focus: under Proton a wheel turned over the unfocused window still arrives.
            float wheel = Application.isFocused ? Input.GetAxis("Mouse ScrollWheel") : 0;
            if (wheel != 0 && !overUi)
            {
                pendingZoom += wheel * 10;
                // Locked on something: zoom toward it (it sits at the focus, the screen centre), so it cannot drift away.
                zoomAnchor = lockKind != LockKind.None ? new Vector2(Screen.width / 2f, Screen.height / 2f) : mouse;
            }
            if (Math.Abs(pendingZoom) > 1e-4)
            {
                double step = pendingZoom * (1 - Math.Exp(-Time.unscaledDeltaTime * ZoomEaseRate));
                if (Math.Abs(pendingZoom - step) < 1e-3) step = pendingZoom;
                view.ZoomAbout(zoomAnchor.x, zoomAnchor.y, step);
                pendingZoom -= step;
            }
            if (GameSettings.ZOOM_IN.GetKey(true)) view.ZoomAbout(Screen.width / 2f, Screen.height / 2f, 3 * Time.unscaledDeltaTime);
            if (GameSettings.ZOOM_OUT.GetKey(true)) view.ZoomAbout(Screen.width / 2f, Screen.height / 2f, -3 * Time.unscaledDeltaTime);

            // Right-drag orbits.
            if (Input.GetMouseButtonDown(1) && !overUi) { rightDown = true; lastMouse = mouse; }
            if (rightDown)
            {
                if (!Input.GetMouseButton(1)) rightDown = false;
                // Vertical as in KSP's map (owner: the Y axis was inverted): the view follows the mouse.
                else if (mouse != lastMouse) { view.Orbit(mouse.x - lastMouse.x, lastMouse.y - mouse.y); lastMouse = mouse; }
            }

            // Middle-drag pans at once.
            if (Input.GetMouseButtonDown(2) && !overUi) { middleDown = true; lastMouse = mouse; }
            if (middleDown)
            {
                if (!Input.GetMouseButton(2)) middleDown = false;
                else if (mouse != lastMouse) { Unlock(); view.Pan(lastMouse.x, lastMouse.y, mouse.x, mouse.y); lastMouse = mouse; }
            }

            // Left: a click selects, a double-click flies there, a drag past 4 px pans.
            if (Input.GetMouseButtonDown(0) && !overUi) { leftDown = true; panning = false; pressAt = lastMouse = mouse; }
            if (!leftDown) return;
            if (Input.GetMouseButton(0))
            {
                if (!panning && (mouse - pressAt).magnitude > DragThresholdPx) panning = true;
                if (panning && mouse != lastMouse) { Unlock(); view.Pan(lastMouse.x, lastMouse.y, mouse.x, mouse.y); lastMouse = mouse; }
                return;
            }
            leftDown = false;
            if (panning) return;
            bool doubleClick = Time.unscaledTime - lastClickTime < DoubleClickS && (mouse - lastClickAt).magnitude < 6;
            lastClickTime = Time.unscaledTime;
            lastClickAt = mouse;
            ClickAt(mouse, doubleClick);
        }

        internal void ClickAt(Vector2 at, bool doubleClick)
        {
            MapCameraSnapshot s = view.Snapshot();
            int body = PickBody(s, at);
            // The system's own star wins over a planet only when it is nearer the cursor (an inner planet can sit within
            // the pick radius of its star).
            if (body >= 0 && SystemStarUnder(s, at, out _) && StarDistancePx(s, at) < BodyDistancePx(s, at, body)) body = -1;
            if (body >= 0)
            {
                MapSystemView sys = scene.System;
                Vbid id = sys.Geometry.Bodies[body].Id;
                // Generated bodies open their detail; stock bodies (home) have no VBID and are only flown to.
                if (id != null) Navigation.Select(id, "map", true);
                if (doubleClick) FlyToBody(body);
                Log.Info("Galaxy map: picked body " + sys.Geometry.Bodies[body].DisplayName + (doubleClick ? " (fly to)" : ""));
                return;
            }
            // The galactic centre's marker wins over the core's stars around it (it is picked below, with the black holes).
            MapStarPick pick = PickCentre(s, at) != null ? MapStarPick.None : Pick(s, at);
            if (pick.Found)
            {
                Navigation.Select(pick.Id, "map", true);
                Prefetch(pick.Id);
                if (doubleClick)
                {
                    // From afar, to the star's neighbourhood; once close, straight to its planets.
                    if (view.ViewWidthLy > IntoSystemBelowLy) { LockStar(pick.Id); Fly(pick.Sector.Position(pick.Index), 30); }
                    else FlyIntoSystem(pick.Id);
                    RequestLoad(pick.Id); // and into KSP, where it can be (step 7c)
                }
                Log.Info("Galaxy map: selected " + pick.Id + (doubleClick ? " (fly to)" : ""));
                return;
            }
            MapDarkMarker? dark = PickDark(s, at);
            if (dark != null)
            {
                Vbid id = dark.Value.Id;
                Navigation.Select(id, "map", true);
                Prefetch(id);
                if (doubleClick)
                {
                    if (view.ViewWidthLy > IntoSystemBelowLy) { LockStar(id); Fly(dark.Value.Position, 30); }
                    else FlyIntoSystem(id);
                    RequestLoad(id);
                }
                Log.Info("Galaxy map: selected black hole " + id + (doubleClick ? " (fly to)" : ""));
                return;
            }
            if (HomeUnder(s, at))
            {
                if (doubleClick) FlyIntoHome();
                return;
            }
            // Zoomed into a system the star field has faded, so the system's own star is picked here: a click selects it,
            // a double-click loads it into KSP (owner: it "didn't load in as stock map" from inside the system).
            if (SystemStarUnder(s, at, out Vbid systemStar))
            {
                Navigation.Select(systemStar, "map", true);
                if (doubleClick) RequestLoad(systemStar);
                Log.Info("Galaxy map: picked the system's star " + systemStar + (doubleClick ? " (load)" : ""));
                return;
            }
            if (!doubleClick) { Navigation.Select(null, "map", false); return; }
            if (s.IntersectHorizontalPlane(at.x, at.y, view.Focus, out GalaxyPosition hit))
            {
                Unlock();
                Fly(hit, view.ViewWidthLy > 3000 ? 1200 : view.ViewWidthLy / 3);
            }
        }

        /// <summary>Dev: the shown system's bodies (index, name) and whether each has a colour map yet.</summary>
        internal List<string> SystemBodies()
        {
            var list = new List<string>();
            MapSystemView sys = scene?.System;
            if (sys == null) return list;
            for (int i = 0; i < sys.Geometry.Bodies.Count; i++)
                list.Add(i + " " + sys.Geometry.Bodies[i].DisplayName + (sys.HasTexture(i) ? " (texture)" : "") +
                         " r=" + (sys.Geometry.Bodies[i].RadiusLy * 9.4607304725808e15 / 1000).ToString("F0") + "km");
            return list;
        }

        /// <summary>
        /// Black-hole markers show only in views at most this wide: the stars they would show beside grow with the view,
        /// and at 400 ly the rule already marked the 48 the HUD keeps. The selected one keeps its selection ring at any width.
        /// </summary>
        internal const double DarkMarkersMaxViewWidthLy = 120;

        /// <summary>
        /// Black holes give no light, so the star tier never draws them: the HUD marks the ones a Sun-like star would show
        /// at (deep-sky plan B-3), in views up to <see cref="DarkMarkersMaxViewWidthLy"/> wide. Nearest first.
        /// </summary>
        internal List<MapDarkMarker> DarkMarkers(MapCameraSnapshot s)
        {
            List<MapDarkMarker> list = resolved.Count == 0 || view.ViewWidthLy > DarkMarkersMaxViewWidthLy ||
                                       GalaxyMapScene.Fades.For(view.ViewWidthLy).Stars < 0.05f
                ? new List<MapDarkMarker>()
                : MapScreenPicker.DarkMarkers(s, resolved, GalaxyMapScene.StarLimit(s.DistanceLy, Exposure), GalaxyMapHud.MaxDarkMarkers);
            AddSystemDarkStar(s, list);
            AddCentreMarker(s, list); // at every width, as home's star (deep-sky step 8)
            return list;
        }

        /// <summary>
        /// The shown system's black hole keeps its marker at every zoom, at the system view's exact star position (owner,
        /// 2026-12-08: "black holes do not have the ease of view orbs on them, they fade away"). The sector data stores dark
        /// positions to 0.001 ly (<c>SectorPhotometry.DarkPosition</c>), about 30 AU off at system scale, so that marker slid off
        /// the system and off screen as the view narrowed; and the system view draws a black hole's star black on black. This
        /// one replaces the coarse marker for the same black hole while the system view exists.
        /// </summary>
        /// <summary>Dev switch (<c>POST /gmap/dark-marker</c>): off restores the old behaviour for comparison pictures.</summary>
        internal static bool SystemDarkMarker = true;

        private void AddSystemDarkStar(MapCameraSnapshot s, List<MapDarkMarker> list)
        {
            if (!SystemDarkMarker) return;
            MapSystemView sys = scene?.System;
            if (sys == null || !sys.DarkStar || sys.StarId == null || view.ViewWidthLy > DarkMarkersMaxViewWidthLy) return;
            list.RemoveAll(m => sys.StarId.Equals(m.Id));
            if (!s.Project(sys.StarPosition, out double x, out double y, out double depth)) return;
            if (x < -20 || y < -20 || x > s.ScreenWidthPx + 20 || y > s.ScreenHeightPx + 20) return;
            list.Insert(0, new MapDarkMarker(sys.StarId, sys.StarPosition, x, y, depth, Math.Max(depth, 0)));
            if (list.Count > GalaxyMapHud.MaxDarkMarkers) list.RemoveRange(GalaxyMapHud.MaxDarkMarkers, list.Count - GalaxyMapHud.MaxDarkMarkers);
        }

        /// <summary>The marked black hole under the cursor, if any (the same rule as <see cref="DarkMarkers"/>).</summary>
        internal MapDarkMarker? PickDark(MapCameraSnapshot s, Vector2 at)
        {
            MapDarkMarker? centre = PickCentre(s, at); // marked at every width (deep-sky step 8)
            if (centre != null) return centre;
            if (resolved.Count == 0 || view.ViewWidthLy > DarkMarkersMaxViewWidthLy || GalaxyMapScene.Fades.For(view.ViewWidthLy).Stars < 0.05f) return null;
            return MapScreenPicker.PickDark(s, resolved, at.x, at.y, GalaxyMapScene.StarLimit(s.DistanceLy, Exposure), PickRadiusPx);
        }

        internal MapStarPick Pick(MapCameraSnapshot s, Vector2 at)
        {
            if (resolved.Count == 0 || GalaxyMapScene.Fades.For(view.ViewWidthLy).Stars < 0.05f) return MapStarPick.None;
            return MapScreenPicker.Pick(s, resolved, at.x, at.y, GalaxyMapScene.StarLimit(s.DistanceLy, Exposure), PickRadiusPx);
        }

        private void HoverPick()
        {
            if (Time.unscaledTime < nextHover) return;
            nextHover = Time.unscaledTime + 0.1f;
            Hovered = PointerOverUi() || rightDown || panning ? MapStarPick.None : Pick(view.Snapshot(), Input.mousePosition);
        }

        // ------------------------------------------------------------------ HUD actions

        internal GalaxyMapCamera View => view;
        internal GalaxyMapScene Scene => scene;

        /// <summary>Dev: GPU time of the volume's march for the current view (see <see cref="GalaxyMapScene.BenchMarch"/>).</summary>
        internal Dictionary<string, object> BenchVolume(int width, int height, int repeats) =>
            open && scene != null ? scene.BenchMarch(view.Snapshot(), view.ViewWidthLy, GalaxyMapScene.Fades.For(view.ViewWidthLy), width, height, repeats) : null;
        internal FrameMessage LastFrame => lastFrame;
        internal bool WorkerBusy => workerBusy;
        internal int ResolvedSectors => resolved.Count;
        internal List<SectorPhotometry> Resolved => resolved;

        internal void ZoomStep(double notches) => view.ZoomAbout(Screen.width / 2f, Screen.height / 2f, notches);

        /// <summary>Flies to a star (or a body's star) from wherever the view is: "Show on map".</summary>
        /// <summary>"Show on map": a star flies to its neighbourhood; a body flies into its system and onto the body.</summary>
        internal void FlyToStar(Vbid id)
        {
            if (!open || id == null) return;
            var star = new Vbid(id.Seed, id.Sector, id.StarIndex);
            // Show on map also loads the system into KSP where it can be (owner: "auto loads on view on map"). Nothing is asked
            // (owner, 2026-12-06): a load that parks vessels says so afterwards, and when it cannot load the note says why.
            RequestLoad(star);
            if (id.Depth > 0)
            {
                pendingBodyFocus = id;
                FlyIntoSystem(star);
                return;
            }
            Prefetch(star);
            LockStar(star);
            Fly(StarPosition(star), Math.Min(view.ViewWidthLy, 30));
        }

        /// <summary>The dashed route from where you are to the destination, rebuilt when either changes.</summary>
        private void UpdateRoute()
        {
            Vbid to = Navigation.Destination;
            // The route starts where you are (double pool step 3, P4's D3), as do FlyCurrent, HerePosition and the distances.
            Vbid from = Pool.WhereYouAre.System();
            if (Equals(to, routeTo) && Equals(from, routeFrom)) return;
            routeTo = to;
            routeFrom = from;
            if (to == null || from == null) { scene.SetRoute(null, null); return; }
            GalaxyPosition a = PositionOf(from);
            GalaxyPosition b = StarPosition(to);
            scene.SetRoute(a, b);
        }

        // ------------------------------------------------------------------ the system view, constellations, labels

        private Vbid systemTarget, pendingSystem;
        private bool systemTargetIsHome;
        private float nextSystemCheck;
        private IReadOnlyList<MapLabel> regionLabels, constellationLabels;
        private static bool showConstellations;
        private const double SystemSearchLy = 0.3;

        internal bool ShowConstellations
        {
            get => showConstellations;
            set
            {
                showConstellations = value;
                if (scene == null) return;
                scene.ShowConstellations = value;
                if (value && !scene.HasConstellations) worker.RequestConstellations();
            }
        }

        private static Color StarColorOf(double temperatureK)
        {
            SrgbColor c = StarColor.FromTemperature(temperatureK);
            return new Color(c.R, c.G, c.B, 1);
        }

        /// <summary>
        /// A star's colour by its kind as well as its temperature (<c>StarColor.For</c>): a
        /// black hole is black, as its galaxy-map marker shows it, not the colour table's 1 000 K end that its 0 K would give.
        /// </summary>
        private static Color StarColorOf(KspStarSpec star)
        {
            if (star == null) return StarColorOf(5800);
            SrgbColor c = StarColor.For(star.Kind, star.TemperatureK);
            return new Color(c.R, c.G, c.B, 1);
        }

        /// <summary>A system view's star when it gives no light: drawn black, with the HUD's dark marker over it.</summary>
        private static readonly Color DarkStarColor = new Color(0, 0, 0, 1);

        /// <summary>
        /// Whether <paramref name="star"/> gives no light, decided by kind on every path (owner, 2026-12-08: a black hole's orb
        /// was orange on one path and black on another): its spec's kind when there is one, else its sector's list of
        /// black holes (deep-sky B-3), never its temperature (0 K reads as the colour table's warm end).
        /// </summary>
        private bool IsDarkStar(Vbid star, KspStarSpec spec)
        {
            if (spec != null) return !StarColor.Emits(spec.Kind);
            if (star == null) return false;
            foreach (SectorPhotometry sp in resolved)
            {
                if (sp == null || sp.DarkCount == 0 || !sp.Sector.Equals(star.Sector)) continue;
                for (int i = 0; i < sp.DarkCount; i++)
                    if (star.Equals(sp.DarkIdOf(i))) return true;
            }
            return false;
        }

        /// <summary>
        /// At 4 Hz while the view is narrow: the star the focus is on (home, or the nearest resolved star within 0.3 ly)
        /// gets its system drawn. A generated system is built on the worker; home's comes from KSP's own bodies.
        /// </summary>
        private void UpdateSystemView()
        {
            // A view drawn from KSP's bodies whose system has left KSP since (a load from the Tracking Station list or a dev
            // route replaced its slot group): its bodies now show another system, so build it again. And a generated view of a
            // system loaded since: build it from KSP's bodies, so it hands off to KSP's map.
            MapSystemView drawn = scene.System;
            if (drawn != null && !drawn.IsHome && (drawn.KspStar != null) != (IsLoaded(drawn.StarId) && Pool.PoolRegistry.FindShowing(drawn.StarId) != null))
            {
                if (drawn.KspStar != null)
                {
                    drawn.Dispose();
                    scene.System = null;
                }
                systemTarget = null;
                pendingSystem = null;
                nextSystemCheck = 0;
            }
            if (view.ViewWidthLy > MapSystemView.FadeStartLy * 3)
            {
                if (scene.System != null) { scene.System.Dispose(); scene.System = null; }
                rollHint = null;
                systemTarget = null;
                systemTargetIsHome = false;
                pendingSystem = null;
                return;
            }
            if (view.ViewWidthLy > MapSystemView.FadeStartLy * 1.5 || Time.unscaledTime < nextSystemCheck) return;
            nextSystemCheck = Time.unscaledTime + 0.25f;

            GalaxyPosition home = HomeSystem.Position(view.Parameters);
            if (view.Focus.DistanceLy(home, view.Parameters) < SystemSearchLy)
            {
                if (!systemTargetIsHome) ShowHomeSystem(home);
                return;
            }
            Vbid nearest = NearestStar(view.Focus, SystemSearchLy);
            if (nearest == null || nearest.Equals(systemTarget) || nearest.Equals(pendingSystem)) return;
            // A system KSP has loaded (either slot group, double pool step 4): KSP's own orbits of the pool bodies, so the map
            // matches the game exactly and zooming in hands over to KSP's map.
            if (IsLoaded(nearest) && ShowLoadedSystem(nearest)) return;
            if (knownSystems.TryGetValue(nearest, out SystemMessage known)) { ShowGenerated(known); return; }
            pendingSystem = nearest;
            worker.RequestSystem(nearest, Persistence.SurfacePins.For(GalaxyScenario.Instance, nearest));
        }

        private Vbid NearestStar(GalaxyPosition at, double withinLy)
        {
            Vbid best = null;
            double bestD = withinLy;
            foreach (SectorPhotometry s in resolved)
            {
                var (cx, cy, cz) = at.DeltaTo(new GalaxyPosition(s.Sector, 0, 0, 0), view.Parameters);
                double size = view.Parameters.SectorSizeLy;
                double nx = cx > 0 ? cx : cx + size < 0 ? -(cx + size) : 0, ny = cy > 0 ? cy : cy + size < 0 ? -(cy + size) : 0,
                       nz = cz > 0 ? cz : cz + size < 0 ? -(cz + size) : 0;
                if (nx * nx + ny * ny + nz * nz > bestD * bestD) continue;
                for (int i = 0; i < s.Count; i++)
                {
                    double d = at.DistanceLy(s.Position(i), view.Parameters);
                    if (d < bestD) { bestD = d; best = s.IdOf(i); }
                }
                // Black holes are kept apart from the drawn stars (deep-sky B-3), so without this a black hole's system was
                // never chosen: zooming into one showed nothing and never handed over to KSP's map (owner, 2026-12-08).
                for (int i = 0; i < s.DarkCount; i++)
                {
                    double d = at.DistanceLy(s.DarkPosition(i), view.Parameters);
                    if (d < bestD) { bestD = d; best = s.DarkIdOf(i); }
                }
            }
            NearestCentre(at, ref best, ref bestD); // the galactic centre is in no sector's photometry (deep-sky step 8)
            return best;
        }

        private void OnSystem(SystemMessage m)
        {
            if (m.Geometry != null)
            {
                if (knownSystems.Count > 128) knownSystems.Clear();
                knownSystems[m.StarId] = m;
            }
            if (m.StarId.Equals(pendingFlyInto))
            {
                pendingFlyInto = null;
                if (m.Geometry != null && lockKind == LockKind.Star && m.StarId.Equals(lockStar)) Fly(StarPosition(m.StarId), SystemFrameWidth(m.Geometry));
            }
            if (!m.StarId.Equals(pendingSystem)) return;
            pendingSystem = null;
            if (m.Geometry == null) return;
            ShowGenerated(m);
        }

        private void ShowGenerated(SystemMessage m)
        {
            var colors = new Color[m.Geometry.Bodies.Count];
            for (int i = 0; i < colors.Length; i++)
            {
                MapSystemBody b = m.Geometry.Bodies[i];
                colors[i] = b.IsStar && b.Spec?.Star != null ? StarColorOf(b.Spec.Star)
                          : b.Spec != null ? Pool.BodyReskinner.BodyColor(b.Spec) : Color.grey;
            }
            GalaxyPosition at = StarPosition(m.StarId);
            scene.System?.Dispose();
            KspStarSpec primary = m.Spec != null && m.Spec.Bodies.Count > 0 ? m.Spec.Bodies[0].Star : null;
            bool dark = IsDarkStar(m.StarId, primary);
            Color starColor = dark ? DarkStarColor : primary != null ? StarColorOf(primary) : StarColorOf(m.StarTemperatureK);
            scene.System = new MapSystemView(m.Geometry, m.StarId, false, at, starColor, colors, view.Parameters) { DarkStar = dark };
            for (int i = 0; i < m.Geometry.Bodies.Count; i++) ApplyGeneratedLook(scene.System, i);
            systemTarget = m.StarId;
            systemTargetIsHome = false;
            Log.Info("Galaxy map: system view of " + m.StarId + " (" + m.Geometry.Bodies.Count + " bodies)");
            SystemShown();
        }

        /// <summary>Home's system from KSP's own bodies: Kerbol's children that are not pool bodies.</summary>
        private void ShowHomeSystem(GalaxyPosition home)
        {
            CelestialBody sun = Planetarium.fetch != null ? Planetarium.fetch.Sun : null;
            if (sun == null) return;
            MapSystemGeometry geo = KspSystem(sun, SkyFrame.Home, b => Pool.PoolRegistry.Find(b) == null, null, out Color[] colors, out List<CelestialBody> bodies);
            scene.System?.Dispose();
            scene.System = new MapSystemView(geo, null, true, home, StarColorOf(5772), colors, view.Parameters)
            {
                KspStar = sun, KspBodies = bodies.ToArray(),
            };
            ApplyKspLooks(scene.System, bodies);
            systemTarget = null;
            systemTargetIsHome = true;
            pendingSystem = null;
            Log.Info("Galaxy map: system view of home (" + geo.Bodies.Count + " bodies)");
            SystemShown();
        }

        /// <summary>
        /// A loaded system (either slot group) from the pool bodies' KSP orbits, with their VBIDs. False when its star is not
        /// found.
        /// </summary>
        private bool ShowLoadedSystem(Vbid star)
        {
            GalaxyScenario sc = GalaxyScenario.Instance;
            CelestialBody root = null;
            foreach (Pool.PoolSlot slot in Pool.PoolRegistry.Slots)
                if (!slot.IsParked && slot.Body != null && star.Equals(sc.SlotVbid(slot.Definition.Slot))) { root = slot.Body; break; }
            if (root == null) return false;
            MapSystemGeometry geo = KspSystem(root, SkyFrame.ForSystem(star), b => Pool.PoolRegistry.Find(b) is Pool.PoolSlot s && !s.IsParked,
                b => Pool.PoolRegistry.Find(b) is Pool.PoolSlot s ? sc.SlotVbid(s.Definition.Slot) : null, out Color[] colors, out List<CelestialBody> bodies);
            var at = StarPosition(star);
            // The star's colour from its temperature, as for any other star (its scaled material's emissive colour is white).
            KspBodySpec starSpec = PoolSpec(root);
            bool dark = IsDarkStar(star, starSpec?.Star);
            Color starColor = dark ? DarkStarColor : StarColorOf(starSpec?.Star);
            scene.System?.Dispose();
            scene.System = new MapSystemView(geo, star, false, at, starColor, colors, view.Parameters)
            {
                KspStar = root, KspBodies = bodies.ToArray(), DarkStar = dark,
            };
            ApplyKspLooks(scene.System, bodies);
            systemTarget = star;
            systemTargetIsHome = false;
            pendingSystem = null;
            Log.Info("Galaxy map: system view of the loaded system " + star + " (" + geo.Bodies.Count + " bodies, KSP orbits, slot group " +
                     Pool.PoolRegistry.GroupOf(root) + ")");
            SystemShown();
            return true;
        }

        /// <summary>
        /// A KSP body tree as map geometry: the root's children that pass <paramref name="keep"/>, parents first. Pool bodies
        /// carry their materialized spec (for their generated looks); <paramref name="bodies"/> lists the KSP bodies in order.
        /// </summary>
        private static MapSystemGeometry KspSystem(CelestialBody root, SkyRotation frame, Func<CelestialBody, bool> keep, Func<CelestialBody, Vbid> idOf,
            out Color[] colors) => KspSystem(root, frame, keep, idOf, out colors, out _);

        private static MapSystemGeometry KspSystem(CelestialBody root, SkyRotation frame, Func<CelestialBody, bool> keep, Func<CelestialBody, Vbid> idOf,
            out Color[] colors, out List<CelestialBody> bodies)
        {
            var inputs = new List<MapSystemInput>();
            var cols = new List<Color>();
            bodies = new List<CelestialBody>();
            var queue = new Queue<(CelestialBody body, int parent)>();
            foreach (CelestialBody c in root.orbitingBodies) queue.Enqueue((c, -1));
            while (queue.Count > 0)
            {
                var (b, parent) = queue.Dequeue();
                if (b == null || b.orbit == null || !keep(b)) continue;
                Orbit o = b.orbit;
                inputs.Add(new MapSystemInput
                {
                    Id = idOf?.Invoke(b), Name = b.displayName.LocalizeRemoveGender(), ParentIndex = parent, IsStar = b.isStar, RadiusM = b.Radius,
                    SemiMajorAxisM = o.semiMajorAxis, Eccentricity = o.eccentricity, InclinationDeg = o.inclination, AscendingNodeDeg = o.LAN,
                    ArgPeriapsisDeg = o.argumentOfPeriapsis, MeanAnomalyAtEpochRad = o.meanAnomalyAtEpoch, EpochS = o.epoch, PeriodS = o.period,
                    Spec = PoolSpec(b),
                });
                bodies.Add(b);
                cols.Add(StockColor(b));
                int index = inputs.Count - 1;
                foreach (CelestialBody c in b.orbitingBodies) queue.Enqueue((c, index));
            }
            colors = cols.ToArray();
            return MapSystemGeometry.Build(inputs, idOf?.Invoke(root), root.displayName.LocalizeRemoveGender(), root.Radius, frame);
        }

        private static Color StockColor(CelestialBody b)
        {
            if (PSystemManager.OrbitRendererDataCache != null && PSystemManager.OrbitRendererDataCache.TryGetValue(b, out OrbitRendererData d) && d != null)
            {
                Color c = d.orbitColor;
                float m = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
                if (m > 1e-3f) return new Color(c.r / m, c.g / m, c.b / m, 1);
            }
            return Color.grey;
        }

        private void OnConstellations(ConstellationMessage m)
        {
            if (m.Lines == null) return;
            scene.SetConstellations(m.Lines);
            constellationLabels = m.Lines.Labels;
        }

        /// <summary>Labels to draw this frame: system bodies, constellation names, region names, each in its zoom range.</summary>
        internal List<(string text, GalaxyPosition at, Color color)> Labels()
        {
            var list = new List<(string, GalaxyPosition, Color)>();
            double w = view.ViewWidthLy;
            MapSystemView sys = scene.System;
            if (sys != null && sys.FadeFor(w) > 0.3f)
                foreach (var l in sys.Labels(w / Math.Max(1, Screen.width), 24)) list.Add(l);
            if (showConstellations && constellationLabels != null && w > 30 && w < 8000)
                foreach (MapLabel l in constellationLabels) list.Add((l.Text, l.Position, new Color(0.45f, 0.58f, 0.85f, 1)));
            if (regionLabels != null && w > 25000)
                foreach (MapLabel l in regionLabels) list.Add((l.Text, l.Position, new Color(0.85f, 0.85f, 0.9f, 0.9f)));
            AddCentreLabel(list, w);
            return list;
        }

        private int countsRevision = -1;
        private readonly List<(string text, GalaxyPosition at, Color color)> countLabels = new List<(string, GalaxyPosition, Color)>();
        private static readonly List<(string text, GalaxyPosition at, Color color)> NoCounts = new List<(string, GalaxyPosition, Color)>();
        private static readonly Color CountColor = new Color(0.75f, 0.85f, 0.75f, 0.95f);

        /// <summary>
        /// "3 vessels" under each star whose system holds vessels, live or parked (docs/double-pool-plan.md step 4b;
        /// <see cref="TrackingStation.VesselCensus"/>). Hidden once a system's own view is up (its bodies are labelled then).
        /// </summary>
        internal List<(string text, GalaxyPosition at, Color color)> VesselCountLabels()
        {
            IReadOnlyDictionary<string, int> counts = TrackingStation.VesselCensus.Counts();
            if (TrackingStation.VesselCensus.Revision != countsRevision && worker != null)
            {
                countsRevision = TrackingStation.VesselCensus.Revision;
                countLabels.Clear();
                foreach (var kv in counts)
                {
                    if (kv.Value <= 0 || !Vbid.TryParse(kv.Key, out Vbid id)) continue;
                    GalaxyPosition at;
                    if (HomeSystem.IsHome(id)) at = HomeSystem.Position(view.Parameters);
                    else if (Core.Systems.GalaxyObjects.TryPosition(worker.Generator, id, out GalaxyPosition found)) at = found; // generated stars and the galactic centre (DS9)
                    else continue;
                    countLabels.Add((Core.Tracking.TrackingText.VesselCount(kv.Value), at, CountColor));
                }
            }
            MapSystemView sys = scene?.System;
            return sys != null && sys.FadeFor(view.ViewWidthLy) > 0.3f ? NoCounts : countLabels;
        }

        /// <summary>The system body under the cursor (index into the system view), or −1.</summary>
        private double StarDistancePx(MapCameraSnapshot s, Vector2 at)
        {
            MapSystemView sys = scene.System;
            if (sys == null || !s.Project(sys.StarPosition, out double x, out double y, out _)) return double.MaxValue;
            return Math.Sqrt((x - at.x) * (x - at.x) + (y - at.y) * (y - at.y));
        }

        private double BodyDistancePx(MapCameraSnapshot s, Vector2 at, int i)
        {
            MapSystemView sys = scene.System;
            if (sys == null || !s.Project(sys.BodyPosition(i), out double x, out double y, out _)) return double.MaxValue;
            return Math.Sqrt((x - at.x) * (x - at.x) + (y - at.y) * (y - at.y));
        }

        /// <summary>The shown system's star under the cursor (its point or globe), for systems other than home.</summary>
        private bool SystemStarUnder(MapCameraSnapshot s, Vector2 at, out Vbid star)
        {
            star = null;
            MapSystemView sys = scene.System;
            if (sys == null || sys.IsHome || sys.StarId == null || sys.FadeFor(view.ViewWidthLy) < 0.5f) return false;
            if (!s.Project(sys.StarPosition, out double x, out double y, out _)) return false;
            double d = Math.Sqrt((x - at.x) * (x - at.x) + (y - at.y) * (y - at.y));
            if (d > Math.Max(PickRadiusPx, sys.StarRadiusPx(s))) return false;
            star = sys.StarId;
            return true;
        }

        private int PickBody(MapCameraSnapshot s, Vector2 at)
        {
            MapSystemView sys = scene.System;
            if (sys == null || sys.FadeFor(view.ViewWidthLy) < 0.5f) return -1;
            int best = -1;
            double bestD = 10;
            for (int i = 0; i < sys.Geometry.Bodies.Count; i++)
            {
                if (!s.Project(sys.BodyPosition(i), out double x, out double y, out _)) continue;
                double d = Math.Sqrt((x - at.x) * (x - at.x) + (y - at.y) * (y - at.y));
                if (d < bestD) { bestD = d; best = i; }
            }
            return best;
        }

        // ------------------------------------------------------------------ lock-on and flying into systems (step 6b)

        private enum LockKind { None, Star, Home, Body }
        private LockKind lockKind;
        private Vbid lockStar, lockBodyId, pendingFlyInto, pendingBodyFocus;
        private int lockBodyIndex = -1;
        private bool lockSystemIsHome;
        private string lockBodyName;
        private readonly Dictionary<Vbid, SystemMessage> knownSystems = new Dictionary<Vbid, SystemMessage>();
        /// <summary>A double-click on a star at a view narrower than this flies straight to its planets.</summary>
        private const double IntoSystemBelowLy = 40;
        /// <summary>The view used while a system is still being built.</summary>
        private const double DefaultSystemWidthLy = 4e-4;

        /// <summary>Releases the lock-on (a pan does; the dev view route does when it moves the camera).</summary>
        internal void Unlock()
        {
            lockKind = LockKind.None;
            lockBodyIndex = -1;
            lockBodyId = null;
            lockBodyName = null;
        }

        private void LockStar(Vbid star)
        {
            // Moving on to another star drops a load of the last one that has not been applied yet.
            if (loadStar != null && !loadStar.Equals(star)) CancelLoad();
            Unlock();
            lockKind = LockKind.Star;
            lockStar = star;
        }

        private void Fly(GalaxyPosition to, double widthLy)
        {
            pendingZoom = 0;
            view.FlyTo(to, widthLy);
        }

        private GalaxyPosition StarPosition(Vbid star) => Core.Systems.GalaxyObjects.PositionOf(worker.Generator, star); // home, the galactic centre, generated stars (DS9)

        /// <summary>Builds a star's system in the background (on selection), so a later double-click knows its scale.</summary>
        private void Prefetch(Vbid star)
        {
            if (star == null || star.Depth != 0 || knownSystems.ContainsKey(star) || IsLoaded(star)) return;
            worker.RequestSystem(star, Persistence.SurfacePins.For(GalaxyScenario.Instance, star));
        }

        /// <summary>A view that frames a system's planets; a planetless star gets its neighbourhood instead.</summary>
        private static double SystemFrameWidth(MapSystemGeometry geo) =>
            geo.Bodies.Count == 0 || geo.ExtentLy <= 0 ? 0.5 : Math.Max(Math.Min(40 * geo.ExtentLy, 0.02), 1e-6);

        private void FlyIntoSystem(Vbid star)
        {
            LockStar(star);
            double width = DefaultSystemWidthLy;
            if (IsLoaded(star) && scene.System != null && Equals(scene.System.StarId, star))
                width = SystemFrameWidth(scene.System.Geometry);
            else if (knownSystems.TryGetValue(star, out SystemMessage known) && known.Geometry != null) width = SystemFrameWidth(known.Geometry);
            else if (!IsLoaded(star)) { pendingFlyInto = star; worker.RequestSystem(star, Persistence.SurfacePins.For(GalaxyScenario.Instance, star)); }
            Fly(StarPosition(star), width);
        }

        private void FlyIntoHome()
        {
            Unlock();
            lockKind = LockKind.Home;
            double width = DefaultSystemWidthLy / 10;
            if (scene.System != null && scene.System.IsHome) width = SystemFrameWidth(scene.System.Geometry);
            Fly(HomeSystem.Position(view.Parameters), width);
        }

        internal void FlyToBody(int i)
        {
            MapSystemView sys = scene.System;
            if (sys == null || i < 0 || i >= sys.Geometry.Bodies.Count) return;
            Unlock();
            lockKind = LockKind.Body;
            lockBodyIndex = i;
            lockBodyId = sys.Geometry.Bodies[i].Id;
            lockBodyName = sys.Geometry.Bodies[i].DisplayName;
            lockStar = sys.StarId;
            lockSystemIsHome = sys.IsHome;
            Fly(sys.BodyPosition(i), sys.FrameWidthLy(i));
        }

        /// <summary>A system view just appeared: fly on to a body waiting for it ("Show on map" on a planet).</summary>
        private void SystemShown()
        {
            if (pendingBodyFocus == null || scene.System == null) return;
            MapSystemGeometry geo = scene.System.Geometry;
            for (int i = 0; i < geo.Bodies.Count; i++)
                if (pendingBodyFocus.Equals(geo.Bodies[i].Id))
                {
                    pendingBodyFocus = null;
                    scene.System.Advance(Planetarium.GetUniversalTime());
                    FlyToBody(i);
                    return;
                }
        }

        private bool LockedPosition(out GalaxyPosition p)
        {
            p = default;
            switch (lockKind)
            {
                case LockKind.Star: p = StarPosition(lockStar); return true;
                case LockKind.Home: p = HomeSystem.Position(view.Parameters); return true;
                case LockKind.Body:
                    MapSystemView sys = scene.System;
                    if (sys == null || lockBodyIndex >= sys.Geometry.Bodies.Count) return false;
                    if (sys.IsHome != lockSystemIsHome || (!sys.IsHome && !Equals(sys.StarId, lockStar))) return false;
                    p = sys.BodyPosition(lockBodyIndex);
                    return true;
            }
            return false;
        }

        /// <summary>Keeps the focus on the locked star or body (bodies move) once a flight has landed.</summary>
        private void FollowLock()
        {
            if (lockKind == LockKind.None || view.IsFlying) return;
            if (LockedPosition(out GalaxyPosition p)) view.Focus = p;
        }

        /// <summary>Kerbol under the cursor (it is not a generated star, so the star picker cannot find it).</summary>
        private bool HomeUnder(MapCameraSnapshot s, Vector2 at) =>
            s.Project(HomeSystem.Position(view.Parameters), out double x, out double y, out _) &&
            Math.Sqrt((x - at.x) * (x - at.x) + (y - at.y) * (y - at.y)) < PickRadiusPx &&
            GalaxyMapScene.Fades.For(view.ViewWidthLy).Stars > 0.05f;

        /// <summary>The HUD's system line: the system at the focus with its planets and moons, or "no planets".</summary>
        internal string SystemLine()
        {
            MapSystemGeometry geo = null;
            string name = null;
            MapSystemView sys = scene?.System;
            if (sys != null && sys.FadeFor(view.ViewWidthLy) > 0.05f)
            {
                geo = sys.Geometry;
                name = sys.IsHome ? "Kerbol" : Describe(sys.StarId).Name;
            }
            else if (lockKind == LockKind.Star && view.ViewWidthLy < IntoSystemBelowLy && knownSystems.TryGetValue(lockStar, out SystemMessage m) && m.Geometry != null)
            {
                geo = m.Geometry;
                name = Describe(lockStar).Name;
            }
            if (geo == null) return null;
            int planets = 0, moons = 0, stars = 0;
            foreach (MapSystemBody b in geo.Bodies)
            {
                if (b.IsStar) stars++;
                else if (b.Depth <= 1) planets++;
                else moons++;
            }
            if (planets == 0 && moons == 0) return name + ": no planets" + (stars > 0 ? ", " + Plural(stars, "companion star") : "");
            return name + ": " + Plural(planets, "planet") + (moons > 0 ? ", " + Plural(moons, "moon") : "") + (stars > 0 ? ", " + Plural(stars, "companion star") : "");
        }

        private static string Plural(int n, string word) => n + " " + word + (n == 1 ? "" : "s");

        /// <summary>
        /// Under the system line: what KSP can do with the shown system (owner: "map switch didn't seem to happen?"). Nothing
        /// for a loaded one (home, either slot group's); for another, that it is loading, or how to load it and what it would
        /// take the place of, or why it cannot be loaded here. A load's outcome shows for a few seconds.
        /// </summary>
        internal string SystemNote()
        {
            if (loadMessage != null && Time.unscaledTime < loadMessageUntil) return loadMessage;
            if (SystemLine() == null) return null;
            MapSystemView sys = scene?.System;
            bool shown = sys != null && sys.FadeFor(view.ViewWidthLy) > 0.05f;
            if (shown && (sys.IsHome || sys.KspStar != null)) return null;
            Vbid star = shown ? sys.StarId : lockStar;
            if (star == null || IsLoaded(star)) return null;
            if (star.Equals(loadStar) || (loadPending != null && star.Equals(loadPending.Star))) return "Loading into KSP…";
            string why = Swap.SystemLoader.WhyNot(star);
            if (why != null) return "Not in KSP yet. " + why;
            // Said before, never asked (owner, 2026-12-06): which loaded system would leave KSP.
            string replaces = Swap.SystemLoader.ReplacesText(star);
            return replaces == null ? "Not in KSP yet." : "Not in KSP yet. " + replaces;
        }

        /// <summary>The shown system when it can be loaded into KSP now (the HUD's Load into KSP button), else null.</summary>
        internal Vbid LoadableShown()
        {
            if (loadStar != null || loadPending != null || SystemLine() == null) return null;
            MapSystemView sys = scene?.System;
            bool shown = sys != null && sys.FadeFor(view.ViewWidthLy) > 0.05f;
            if (shown && (sys.IsHome || sys.KspStar != null)) return null;
            Vbid star = shown ? sys.StarId : lockStar;
            if (star == null || IsLoaded(star)) return null;
            return Swap.SystemLoader.WhyNot(star) == null ? star : null;
        }

        /// <summary>The HUD's Load into KSP button.</summary>
        internal void LoadShown() => RequestLoad(LoadableShown());

        // ------------------------------------------------------------------ loading a system into KSP (step 7c)

        private Vbid loadStar;
        private System.Threading.Tasks.Task<MaterializeSpec> loadTask;
        private string loadMessage;
        private float loadMessageUntil;

        /// <summary>True when some slot group shows <paramref name="star"/>'s system (double pool: either group).</summary>
        private static bool IsLoaded(Vbid star) => star != null && GalaxyScenario.Instance != null && GalaxyScenario.Instance.IsLoaded(star);

        /// <summary>
        /// A double-click on a star that KSP can load (not already loaded; see <see cref="Swap.SystemLoader.WhyNot"/>) starts
        /// generating it on a worker. It is applied once the fly-in lands, without asking (owner, 2026-12-06): a load that
        /// parks vessels says so in a notice afterwards (<see cref="Swap.SystemLoader.Load"/>).
        /// </summary>
        private void RequestLoad(Vbid star)
        {
            if (star == null || star.Equals(loadStar)) return;
            if (IsLoaded(star) || HomeSystem.IsHome(star)) return; // already in KSP: the hand-off shows it
            if (Swap.SystemLoader.WhyNot(star) != null) return; // the note says why
            loadStar = star;
            loadTask = Swap.SystemLoader.Prepare(star);
            Log.Info("Galaxy map: preparing " + star + " to load into KSP (" + (Swap.SystemLoader.ReplacesText(star) ?? "replaces nothing") + ")");
        }

        private void UpdateLoad()
        {
            if (loadPending != null)
            {
                // A split load (double pool step 7) runs over the next frames; its line comes when it is done.
                if (loadPending.Pending) return;
                Swap.SystemLoader.LoadOutcome done = loadPending;
                string doneName = loadPendingName;
                loadPending = null;
                LoadDone(done, doneName);
                return;
            }
            if (loadTask == null || !loadTask.IsCompleted) return;
            if (loadTask.IsFaulted || loadTask.Result == null)
            {
                Log.Error("Galaxy map: generating " + loadStar + " failed: " + loadTask.Exception?.GetBaseException().Message);
                ShowLoadMessage("Could not generate " + Describe(loadStar).Name + ".");
                CancelLoad();
                return;
            }
            if (view.IsFlying) return; // still flying in (the apply freezes a few frames' time)
            MaterializeSpec spec = loadTask.Result;
            string name = Describe(loadStar).Name;
            CancelLoad();
            Swap.SystemLoader.LoadOutcome o = Swap.SystemLoader.Load(spec);
            if (o.Pending)
            {
                loadPending = o;
                loadPendingName = name;
                return;
            }
            LoadDone(o, name);
        }

        private void LoadDone(Swap.SystemLoader.LoadOutcome o, string name)
        {
            if (!o.Ok) { ShowLoadMessage(o.Error); return; }
            // The notice (a toast) names what left and its parked vessels; the HUD's line just says it.
            ShowLoadMessage(name + " is loaded in KSP." + (o.Replaced != null ? " " + o.ReplacedName + " left KSP." : ""));
            // Show it from KSP's own orbits now, so zooming in on a planet hands over to KSP's map.
            systemTarget = null;
            systemTargetIsHome = false;
            pendingSystem = null;
            nextSystemCheck = 0;
        }

        /// <summary>The map's own load while it runs as a split load (double pool step 7), and the shown name; null otherwise.</summary>
        private Swap.SystemLoader.LoadOutcome loadPending;
        private string loadPendingName;

        private void ShowLoadMessage(string text)
        {
            loadMessage = text;
            loadMessageUntil = Time.unscaledTime + 5;
        }

        /// <summary>
        /// Drops a load not applied yet. A split load already running goes on (it cannot be stopped half-way); the map only
        /// stops waiting for its line (the loader's notice still comes).
        /// </summary>
        internal void CancelLoad()
        {
            loadStar = null;
            loadTask = null;
            loadPending = null;
        }

        /// <summary>Dev: the pending load, as "VBID ready|preparing|loading", or null.</summary>
        internal string LoadStatus => loadPending != null ? loadPending.Star + " loading" : loadStar == null ? null
            : loadStar + " " + (loadTask != null && loadTask.IsCompleted ? "ready" : "preparing");

        // ------------------------------------------------------------------ the roll (step 6d)

        /// <summary>
        /// Zoomed in on a system, the camera orbits the system's north as KSP's map does, so the picture keeps its roll across
        /// a hand-off: it rolls from galactic north to the system's as the view narrows from <see cref="RollFromLy"/> to
        /// <see cref="RollFullLy"/> (KSP's furthest map zoom is narrower still), keeping the view direction.
        /// </summary>
        private const double RollFromLy = MapSystemView.FadeStartLy, RollFullLy = MapSystemView.FadeStartLy / 4;
        /// <summary>Per second: the camera's frame closes this much of the gap to the target in log terms (snappy, not instant).</summary>
        private const double RollRate = 8;

        /// <summary>The frame of the system to roll to while no system view is up yet (KSP's map's on a hand-off, a dev jump's).</summary>
        private MapFrame? rollHint;

        /// <summary>How far the camera has rolled to a system's north at this width: 0 above RollFromLy, 1 below RollFullLy.</summary>
        internal static double RollWeight(double widthLy)
        {
            double t = Math.Log(RollFromLy / widthLy) / Math.Log(RollFromLy / RollFullLy);
            t = Math.Max(0, Math.Min(1, t));
            return t * t * (3 - 2 * t);
        }

        private MapFrame RollTarget(double widthLy)
        {
            MapFrame? sys = scene?.System != null ? MapFrame.Of(scene.System.Geometry.SystemFrame) : rollHint;
            return sys.HasValue ? MapFrame.Galactic.Toward(sys.Value, RollWeight(widthLy)) : MapFrame.Galactic;
        }

        private void UpdateRoll(double dt)
        {
            MapFrame target = RollTarget(view.ViewWidthLy);
            MapFrame now = view.Frame;
            double angle = now.AngleTo(target);
            if (angle == 0) return;
            view.SetFrame(angle < 1e-6 ? target : now.Toward(target, 1 - Math.Exp(-RollRate * Math.Max(0, dt))));
        }

        /// <summary>
        /// Dev: a jump to a system's surroundings <paramref name="widthLy"/> wide rolls at once, so a heading and pitch given
        /// with it are measured from that system's north (null: the galactic frame, for jumps away from any system).
        /// </summary>
        internal void RollForJump(SkyRotation? system, double widthLy, bool keepView)
        {
            rollHint = system.HasValue ? MapFrame.Of(system.Value) : (MapFrame?)null;
            MapFrame? sys = rollHint;
            view.SetFrame(sys.HasValue ? MapFrame.Galactic.Toward(sys.Value, RollWeight(widthLy)) : MapFrame.Galactic, keepView);
        }

        // ------------------------------------------------------------------ the hand-off with KSP's map view (step 6b)

        private bool enteredFromStock;
        private int handoffNotches;
        private float handoffUntil;

        private static bool StockMapShowing() =>
            HighLogic.LoadedScene == GameScenes.TRACKSTATION || (HighLogic.LoadedSceneIsFlight && MapView.MapIsEnabled);

        /// <summary>The width KSP's map shows at its furthest zoom, in light-years.</summary>
        private static double StockMaxWidthLy(PlanetariumCamera pc)
        {
            Camera c = PlanetariumCamera.Camera;
            float vfov = c != null ? c.fieldOfView : 60f;
            float aspect = c != null && c.pixelHeight > 0 ? (float)c.pixelWidth / c.pixelHeight : 16f / 9f;
            double hfov = Camera.VerticalToHorizontalFieldOfView(vfov, aspect) * Math.PI / 180;
            double meters = pc.maxDistance * ScaledSpace.ScaleFactor;
            return 2 * meters * Math.Tan(hfov / 2) / 9.4607304725808e15;
        }

        /// <summary>Two notches out at KSP's furthest map zoom open the galaxy map on the current system.</summary>
        private void WatchStockZoomOut()
        {
            if (!MapSettings.Handoff || !StockMapShowing() || CannotOpen() != null) return;
            PlanetariumCamera pc = PlanetariumCamera.fetch;
            if (pc == null || !pc.enabled) return;
            float wheel = Application.isFocused ? Input.GetAxis("Mouse ScrollWheel") : 0;
            if (Time.unscaledTime > handoffUntil) handoffNotches = 0;
            if (wheel >= 0 || PointerOverUi() || InputLockManager.IsLocked(ControlTypes.CAMERACONTROLS)) return;
            if (pc.Distance < pc.maxDistance * 0.97f) { handoffNotches = 0; return; }
            handoffNotches++;
            handoffUntil = Time.unscaledTime + 0.8f;
            if (handoffNotches >= 2) { handoffNotches = 0; OpenFromStockMap(pc); }
        }

        /// <summary>
        /// The system KSP's map is looking at: the star above its target (a body, or a vessel's main body). A pool star means
        /// the system its slot group shows; anything else is home. (A vessel on Kerbin's pad is at home even while another
        /// system is materialized.) Returns null for home.
        /// </summary>
        private static Vbid StockMapSystem()
        {
            PlanetariumCamera pc = PlanetariumCamera.fetch;
            MapObject t = pc != null ? pc.target : null;
            CelestialBody b = t != null ? (t.celestialBody != null ? t.celestialBody : t.vessel != null ? t.vessel.mainBody : null) : null;
            if (b == null && FlightGlobals.ActiveVessel != null) b = FlightGlobals.ActiveVessel.mainBody;
            for (int i = 0; b != null && !b.isStar && i < 8; i++) b = b.referenceBody;
            int group = Pool.PoolRegistry.GroupOf(b);
            if (group < 0) return null;
            Vbid current = GalaxyScenario.Instance?.SystemIn(group);
            return current != null && !HomeSystem.IsHome(current) ? current : null;
        }

        /// <summary>The system frame of the system KSP's map shows (home: the home frame).</summary>
        private static SkyRotation CurrentFrame()
        {
            Vbid sys = StockMapSystem();
            return sys == null ? SkyFrame.Home : SkyFrame.ForSystem(sys);
        }

        /// <summary>A world direction (KSP) in galactic axes: undo Zup, then the system frame (step 6 convention).</summary>
        private static Core.Orbits.Double3 WorldToGalactic(Vector3d w, SkyRotation frame)
        {
            Vector3d e = Planetarium.Zup.LocalToWorld(new Vector3d(w.x, w.z, w.y));
            return SkyFrame.SystemToGalactic(new Core.Orbits.Double3(e.x, e.y, e.z), frame);
        }

        private static Vector3d GalacticToWorld(Core.Orbits.Double3 g, SkyRotation frame)
        {
            Core.Orbits.Double3 e = SkyFrame.GalacticToSystem(g, frame);
            Vector3d rel = Planetarium.Zup.WorldToLocal(new Vector3d(e.X, e.Y, e.Z));
            return new Vector3d(rel.x, rel.z, rel.y);
        }

        /// <summary>Dev: the hand-off out of KSP's map, as two wheel notches at its furthest zoom would do.</summary>
        internal string HandoffOut()
        {
            if (open) return "The galaxy map is already open.";
            if (!StockMapShowing()) return "KSP's map is not showing.";
            PlanetariumCamera pc = PlanetariumCamera.fetch;
            if (pc == null) return "No map camera.";
            pc.SetDistance(pc.maxDistance);
            OpenFromStockMap(pc);
            return open ? null : "The galaxy map did not open.";
        }

        /// <summary>Dev: zooming back in below KSP's furthest map zoom, as the wheel would. Returns why not, or null.</summary>
        internal string HandoffIn()
        {
            if (!open) return "The galaxy map is not open.";
            PlanetariumCamera pc = PlanetariumCamera.fetch;
            if (pc == null) return "No map camera.";
            view.StopFlying();
            // Locked on a loaded planet: just past its framing width; otherwise just below KSP's furthest zoom.
            MapSystemView sys = scene.System;
            if (lockKind == LockKind.Body && sys != null && lockBodyIndex >= 0 && lockBodyIndex < sys.Geometry.Bodies.Count)
                view.ViewWidthLy = sys.FrameWidthLy(lockBodyIndex) * 0.8;
            else view.ViewWidthLy = StockMaxWidthLy(pc) * 0.95;
            pendingZoom = 0.5;
            return ReturnToStockMapIfZoomedIn() ? null : "Not handed back (is a loaded system shown?).";
        }

        /// <summary>
        /// Dev: the view direction and screen up now, in KSP world axes (the galaxy map's when open, else KSP's map
        /// camera's).
        /// </summary>
        internal static void ViewAxesWorld(out Vector3d forward, out Vector3d up)
        {
            if (Instance != null && Instance.open)
            {
                // In the frame of the system the galaxy map shows (what a hand-off uses), else of the one KSP's map shows.
                MapCameraSnapshot s = Instance.view.Snapshot();
                MapSystemView sys = Instance.scene?.System;
                SkyRotation frame = sys != null && sys.KspStar != null ? sys.Geometry.SystemFrame : CurrentFrame();
                forward = GalacticToWorld(new Core.Orbits.Double3(s.Forward.x, s.Forward.y, s.Forward.z), frame);
                up = GalacticToWorld(new Core.Orbits.Double3(s.Up.x, s.Up.y, s.Up.z), frame);
                return;
            }
            Camera c = PlanetariumCamera.Camera;
            forward = c != null ? (Vector3d)c.transform.forward : Vector3d.zero;
            up = c != null ? (Vector3d)c.transform.up : Vector3d.zero;
        }

        private void OpenFromStockMap(PlanetariumCamera pc)
        {
            Camera c = PlanetariumCamera.Camera;
            Vector3 fw = c != null ? c.transform.forward : Vector3.forward;
            Vector3 up = c != null ? c.transform.up : Vector3.up;
            double width = StockMaxWidthLy(pc);
            if (Open() != null) return;
            SkyRotation frame = CurrentFrame();
            Core.Orbits.Double3 f = WorldToGalactic(new Vector3d(fw.x, fw.y, fw.z), frame);
            Core.Orbits.Double3 u = WorldToGalactic(new Vector3d(up.x, up.y, up.z), frame);
            // In the system's frame (its north up, as KSP's map has it), facing the way KSP's map camera faced (step 6d).
            view.StopFlying();
            rollHint = MapFrame.Of(frame);
            view.SetFrame(MapFrame.Galactic.Toward(rollHint.Value, RollWeight(width)), keepView: false);
            view.LookAlong((f.X, f.Y, f.Z), (u.X, u.Y, u.Z));
            Vbid sys = StockMapSystem();
            if (sys == null) { Unlock(); lockKind = LockKind.Home; view.Focus = HomeSystem.Position(view.Parameters); }
            else { LockStar(sys); view.Focus = StarPosition(sys); }
            view.ViewWidthLy = width;
            enteredFromStock = true;
            Log.Info("Galaxy map: opened from KSP's map at " + GalaxyMapHud.Fmt(width) + " across");
        }

        /// <summary>
        /// Zooming in on a system KSP has loaded (home, or either slot group's) returns to KSP's map view, facing the same way:
        /// locked on one of its planets, below the planet's framing width, focused on that planet at the same width
        /// (step 6d); otherwise below the width of KSP's furthest map zoom, at that zoom, retargeted to the system's star
        /// when KSP's map was looking at another system.
        /// </summary>
        private bool ReturnToStockMapIfZoomedIn()
        {
            if (!MapSettings.Handoff || pendingZoom <= 0 || view.IsFlying) return false;
            if (HighLogic.LoadedScene != GameScenes.TRACKSTATION && !HighLogic.LoadedSceneIsFlight) return false;
            PlanetariumCamera pc = PlanetariumCamera.fetch;
            MapSystemView sys = scene.System;
            if (pc == null || sys == null || sys.KspStar == null) return false; // not a system KSP has loaded
            CelestialBody target = null;
            double width;
            bool onBody = lockKind == LockKind.Body && LockedPosition(out _) && sys.KspBodies != null && lockBodyIndex < sys.KspBodies.Length;
            if (onBody)
            {
                // Just past where a double-click lands, so the fly-in itself never hands off.
                if (view.ViewWidthLy > 0.85 * sys.FrameWidthLy(lockBodyIndex)) return false;
                target = sys.KspBodies[lockBodyIndex];
                width = view.ViewWidthLy;
            }
            else
            {
                // Clearly below the switch width (3 %), so a map just opened at that width does not bounce straight back.
                if (view.ViewWidthLy > 0.97 * StockMaxWidthLy(pc)) return false;
                Vbid stockSystem = StockMapSystem();
                bool sameSystem = stockSystem == null ? sys.IsHome : Equals(sys.StarId, stockSystem);
                if (!sameSystem) target = sys.KspStar;
                width = -1;
            }
            MapCameraSnapshot s = view.Snapshot();
            Vector3d fw = GalacticToWorld(new Core.Orbits.Double3(s.Forward.x, s.Forward.y, s.Forward.z), sys.Geometry.SystemFrame);
            Close(true);
            if (HighLogic.LoadedSceneIsFlight && !MapView.MapIsEnabled) MapView.EnterMapView();
            if (target != null && target.MapObject != null) pc.SetTarget(target.MapObject);
            // KSP's map camera: pivot = AngleAxis(camHdg + InverseRotAngle, up), then pitch about the camera's right axis;
            // the camera looks along (sin h cos p, −sin p, cos h cos p). Checked in game (step 6b: within 0.04°).
            double p = Math.Asin(Math.Max(-1, Math.Min(1, -fw.y)));
            double h = Math.Atan2(fw.x, fw.z) - Planetarium.InverseRotAngle * Math.PI / 180;
            pc.camHdg = (float)h;
            pc.camPitch = Mathf.Clamp((float)p, pc.minPitch, pc.maxPitch);
            float distance = pc.maxDistance;
            if (width > 0)
            {
                // The same width: KSP's camera distance (scaled units) for a view this wide.
                Camera c = PlanetariumCamera.Camera;
                float vfov = c != null ? c.fieldOfView : 60f;
                float aspect = c != null && c.pixelHeight > 0 ? (float)c.pixelWidth / c.pixelHeight : 16f / 9f;
                double hfov = Camera.VerticalToHorizontalFieldOfView(vfov, aspect) * Math.PI / 180;
                double meters = width * 9.4607304725808e15 / (2 * Math.Tan(hfov / 2));
                distance = Mathf.Clamp((float)(meters / ScaledSpace.ScaleFactor), pc.minDistance, pc.maxDistance);
            }
            pc.SetDistance(distance);
            SyncStockOrbitLines(target != null ? target : StockFocusBody(pc), distance);
            Log.Info("Galaxy map: back to KSP's map view" + (target != null ? ", focused on " + target.bodyName : ""));
            return true;
        }

        private static readonly System.Reflection.FieldInfo LineOpacityField =
            typeof(OrbitRendererBase).GetField("lineOpacity", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        private static CelestialBody StockFocusBody(PlanetariumCamera pc)
        {
            MapObject t = pc != null ? pc.target : null;
            return t == null ? null : t.celestialBody != null ? t.celestialBody : t.orbit?.referenceBody;
        }

        /// <summary>
        /// Stock fades each orbit line in or out at a quarter per second as it enters or leaves its visible range, so after
        /// a hand-off KSP's map took about four seconds to show the lines the galaxy map had just drawn (owner: "orbit
        /// lines ... fading away on entry"). Set each line straight to where stock's fade is heading, for the new focus and
        /// distance: the two maps then show the same lines at once.
        /// </summary>
        private static void SyncStockOrbitLines(CelestialBody focus, float distance)
        {
            if (focus == null || LineOpacityField == null || FlightGlobals.Bodies == null) return;
            foreach (CelestialBody b in FlightGlobals.Bodies)
            {
                OrbitRendererBase r = b != null && b.orbitDriver != null ? b.orbitDriver.Renderer : null;
                Orbit o = b != null ? b.orbit : null;
                if (r == null || o == null || !b.gameObject.activeInHierarchy) continue;
                bool shown;
                if (b == focus) shown = true; // stock keeps the focused body's own line at full opacity
                else
                {
                    double ratio = distance / (Math.Abs(o.semiMajorAxis) * ScaledSpace.InverseScaleFactor);
                    shown = r.IsRenderableOrbit(o, focus) && ratio > r.lowerCamVsSmaRatio && ratio < r.upperCamVsSmaRatio;
                }
                LineOpacityField.SetValue(r, shown ? 1f : 0f);
            }
        }

        // ------------------------------------------------------------------ globes in KSP's style (step 6c)

        /// <summary>Generated colour maps, by body, for this map session (destroyed on close).</summary>
        private readonly Dictionary<Vbid, Texture2D> bodyTextures = new Dictionary<Vbid, Texture2D>();
        private readonly HashSet<Vbid> requestedTextures = new HashSet<Vbid>();
        private float nextTextureCheck;

        /// <summary>A pool body's materialized spec (its generated looks, from its own group's system), or null for stock bodies.</summary>
        private static KspBodySpec PoolSpec(CelestialBody b)
        {
            Pool.PoolSlot slot = Pool.PoolRegistry.Find(b);
            return slot != null ? GalaxyScenario.Instance?.SpecAt(slot.Definition.Slot) : null;
        }

        /// <summary>
        /// Looks of KSP's own bodies: their scaled-space colour map (stock's textures, or the colour map the pool generated),
        /// and a rim where they have an atmosphere. A giant whose material shows only its grey band pattern gets a generated
        /// colour map instead (requested when it is seen).
        /// </summary>
        private void ApplyKspLooks(MapSystemView sys, List<CelestialBody> bodies)
        {
            for (int i = 0; i < bodies.Count && i < sys.Geometry.Bodies.Count; i++)
            {
                CelestialBody b = bodies[i];
                Texture tex = null;
                Renderer r = b.scaledBody != null ? b.scaledBody.GetComponent<Renderer>() : null;
                if (r != null && r.sharedMaterial != null && r.sharedMaterial.HasProperty("_MainTex")) tex = r.sharedMaterial.mainTexture;
                if (tex != null && tex.name.EndsWith("_bands", StringComparison.Ordinal)) tex = null;
                Color rim = b.atmosphere ? Rim(Color.Lerp(sys.BodyColor(i), Color.white, 0.35f)) : Color.clear;
                KspBodySpec gs = PoolSpec(b);
                if (b.atmosphere && gs?.BodyKind != null && GiantLook.IsGiant(gs.BodyKind.Value) && gs.Atmosphere != null)
                    rim = Rim(ToColor(GiantLook.RimColor(gs.Id, gs.BodyKind.Value, gs.Atmosphere.TemperatureSeaLevelK)));
                sys.SetLook(i, tex, rim);
                // The orbit line's visible range, as KSP's own renderer has it (step 7c fix: the same lines on both maps).
                OrbitRendererBase or = b.orbitDriver != null ? b.orbitDriver.Renderer : null;
                if (or != null) sys.SetOrbitRange(i, or.lowerCamVsSmaRatio, or.upperCamVsSmaRatio);
                Vbid id = sys.Geometry.Bodies[i].Id;
                if (tex == null && id != null && bodyTextures.TryGetValue(id, out Texture2D made)) sys.SetLook(i, made, rim);
            }
        }

        private static Color Rim(Color c) => new Color(c.r, c.g, c.b, 0.8f);

        private static Color ToColor(SurfaceColor c) => new Color((float)c.R, (float)c.G, (float)c.B);

        /// <summary>A generated body's look: its colour map once built, and a rim in its sky colour.</summary>
        private void ApplyGeneratedLook(MapSystemView sys, int i)
        {
            MapSystemBody b = sys.Geometry.Bodies[i];
            KspBodySpec spec = b.Spec;
            Color rim = Color.clear;
            if (spec?.Atmosphere != null)
            {
                var sky = spec.Appearance?.Atmosphere?.SkyColor;
                rim = sky != null ? Rim(new Color((float)sky.Value.R, (float)sky.Value.G, (float)sky.Value.B)) : Rim(Color.Lerp(sys.BodyColor(i), Color.white, 0.35f));
                if (spec.BodyKind != null && GiantLook.IsGiant(spec.BodyKind.Value))
                    rim = Rim(ToColor(GiantLook.RimColor(spec.Id, spec.BodyKind.Value, spec.Atmosphere.TemperatureSeaLevelK)));
            }
            Texture tex = b.Id != null && b.Id.Equals(closeUpId) && closeUpTexture != null ? closeUpTexture
                        : b.Id != null && bodyTextures.TryGetValue(b.Id, out Texture2D made) ? made : null;
            sys.SetLook(i, tex, rim);
        }

        /// <summary>At 4 Hz: colour maps for the globes now big enough to see that have none yet, built on the worker.</summary>
        private void RequestVisibleTextures()
        {
            MapSystemView sys = scene.System;
            if (sys == null || Time.unscaledTime < nextTextureCheck || sys.FadeFor(view.ViewWidthLy) < 0.3f) return;
            nextTextureCheck = Time.unscaledTime + 0.25f;
            MapCameraSnapshot s = view.Snapshot();
            for (int i = 0; i < sys.Geometry.Bodies.Count; i++)
            {
                MapSystemBody b = sys.Geometry.Bodies[i];
                if (sys.HasTexture(i) || b.Id == null || b.Spec == null || b.IsStar || requestedTextures.Contains(b.Id)) continue;
                if (sys.RadiusPx(s, i) < 2) continue;
                requestedTextures.Add(b.Id);
                worker.RequestBodyTexture(b.Id, b.Spec);
            }
            UpdateCloseUp(sys, s);
        }

        // ------------------------------------------------------------------ close-up textures (step 7b)

        /// <summary>A globe this many pixels in radius gets a 2048-wide colour map, and from the larger one a 4096-wide one.</summary>
        private const float CloseUp2048Px = 110, CloseUp4096Px = 450;
        /// <summary>A close-up is dropped once its globe shrinks below this share of the radius that called for it.</summary>
        private const float CloseUpKeep = 0.6f;

        private Vbid closeUpId, closeUpPendingId;
        private int closeUpWidth, closeUpPendingWidth;
        private Texture2D closeUpTexture;
        private Texture closeUpReplaced;

        /// <summary>
        /// The one body whose globe fills the view gets a sharper colour map than everyday globes (512 wide for generated
        /// bodies, KSP's own for loaded ones): 2048, then 4096 wide, built off the map thread. Only one at a time (11 MB at
        /// most); dropped when it shrinks or another body takes over, and the everyday map comes back.
        /// </summary>
        private void UpdateCloseUp(MapSystemView sys, MapCameraSnapshot s)
        {
            int best = -1;
            float bestPx = 0;
            for (int i = 0; i < sys.Geometry.Bodies.Count; i++)
            {
                MapSystemBody b = sys.Geometry.Bodies[i];
                if (b.Id == null || b.Spec == null || b.IsStar) continue;
                float px = sys.RadiusPx(s, i);
                if (px > bestPx) { bestPx = px; best = i; }
            }
            Vbid id = best >= 0 ? sys.Geometry.Bodies[best].Id : null;
            int index = closeUpId != null ? IndexOf(sys, closeUpId) : -1;
            if (closeUpId != null && index < 0) DropCloseUp(false); // another system now

            int wanted = bestPx >= CloseUp4096Px ? 4096 : bestPx >= CloseUp2048Px ? 2048 : 0;
            // Never step down, only out: keep what is there until the globe is well below the size that asks for a close-up.
            if (id != null && id.Equals(closeUpId) && bestPx >= CloseUp2048Px * CloseUpKeep) wanted = Math.Max(wanted, closeUpWidth);
            if (wanted > 0 && wanted <= EverydayWidth(sys, best)) wanted = 0;
            if (wanted == 0)
            {
                if (closeUpId != null) DropCloseUp(true);
                closeUpPendingId = null;
                return;
            }
            if (id.Equals(closeUpId) && closeUpWidth >= wanted) return;
            if (id.Equals(closeUpPendingId) && closeUpPendingWidth >= wanted) return;
            closeUpPendingId = id;
            closeUpPendingWidth = wanted;
            worker.RequestBodyTexture(id, sys.Geometry.Bodies[best].Spec, wanted, closeUp: true);
            Log.Info("Galaxy map: close-up texture " + wanted + " wide requested for " + sys.Geometry.Bodies[best].DisplayName +
                     " (" + bestPx.ToString("F0") + " px radius)");
        }

        /// <summary>How wide the globe's everyday colour map is: KSP's scaled one for loaded bodies, else the map's own.</summary>
        private static int EverydayWidth(MapSystemView sys, int i)
        {
            KspBodySpec spec = sys.Geometry.Bodies[i].Spec;
            if (spec != null && !spec.HasSolidSurface) return Core.Surface.GiantLook.BaseWidth;
            if (sys.KspStar != null) return spec != null ? Core.Surface.SurfaceTextures.WidthFor(spec.RadiusM) : 2048;
            return MapWorker.BodyTextureWidth;
        }

        private static int IndexOf(MapSystemView sys, Vbid id)
        {
            for (int i = 0; i < sys.Geometry.Bodies.Count; i++) if (id.Equals(sys.Geometry.Bodies[i].Id)) return i;
            return -1;
        }

        private void OnCloseUp(BodyTextureMessage m)
        {
            MapSystemView sys = scene?.System;
            int i = sys != null ? IndexOf(sys, m.Id) : -1;
            if (m.Data == null || !m.Id.Equals(closeUpPendingId) || m.Width < closeUpPendingWidth || i < 0) return; // no longer wanted
            var tex = new Texture2D(m.Width, m.Height, m.Dxt5 ? TextureFormat.DXT5 : TextureFormat.DXT1, true)
            {
                name = "PG map close-up " + m.Id, wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp, anisoLevel = 4,
            };
            tex.LoadRawTextureData(m.Data);
            tex.Apply(false, true);
            if (closeUpId != null && !closeUpId.Equals(m.Id)) DropCloseUp(true);
            if (closeUpId == null) closeUpReplaced = sys.TextureOf(i);
            if (closeUpTexture != null) Destroy(closeUpTexture);
            closeUpId = m.Id;
            closeUpWidth = m.Width;
            closeUpTexture = tex;
            closeUpPendingId = null;
            sys.SetTexture(i, tex);
            Log.Info("Galaxy map: close-up texture " + m.Width + "x" + m.Height + " of " + sys.Geometry.Bodies[i].DisplayName + " in, built in " +
                     m.Ms.ToString("F0") + " ms");
        }

        /// <summary>Puts the everyday colour map back (when <paramref name="restore"/>) and frees the close-up one.</summary>
        private void DropCloseUp(bool restore)
        {
            if (closeUpId != null && restore)
            {
                MapSystemView sys = scene?.System;
                int i = sys != null ? IndexOf(sys, closeUpId) : -1;
                if (i >= 0)
                {
                    // A generated body's everyday map may have arrived meanwhile.
                    Texture back = bodyTextures.TryGetValue(closeUpId, out Texture2D made) && made != null ? made : closeUpReplaced;
                    sys.SetTexture(i, back);
                }
            }
            if (closeUpTexture != null) Destroy(closeUpTexture);
            closeUpTexture = null;
            closeUpReplaced = null;
            closeUpId = null;
            closeUpWidth = 0;
            closeUpPendingId = null;
        }

        /// <summary>Dev: the close-up texture now, as "VBID width", or null.</summary>
        internal string CloseUpStatus => closeUpId != null ? closeUpId + " " + closeUpWidth : null;

        private void OnBodyTexture(BodyTextureMessage m)
        {
            if (m.CloseUp) { OnCloseUp(m); return; }
            if (m.Data == null) return;
            var tex = new Texture2D(m.Width, m.Height, m.Dxt5 ? TextureFormat.DXT5 : TextureFormat.DXT1, true)
            {
                name = "PG map globe " + m.Id, wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp, anisoLevel = 2,
            };
            tex.LoadRawTextureData(m.Data);
            tex.Apply(false, true);
            if (bodyTextures.TryGetValue(m.Id, out Texture2D old) && old != null) Destroy(old);
            bodyTextures[m.Id] = tex;
            MapSystemView sys = scene?.System;
            if (sys != null)
                for (int i = 0; i < sys.Geometry.Bodies.Count; i++)
                    if (m.Id.Equals(sys.Geometry.Bodies[i].Id))
                    {
                        if (sys.Geometry.Bodies[i].Spec != null) ApplyGeneratedLook(sys, i);
                        else sys.SetLook(i, tex, Color.clear);
                    }
            Log.Info("Galaxy map: globe texture of " + m.Id + " built in " + m.Ms.ToString("F0") + " ms");
        }

        /// <summary>Map icons for the HUD: bodies too small to see as globes, at their positions, in their colours.</summary>
        internal List<(GalaxyPosition at, Color color)> Icons(MapCameraSnapshot s)
        {
            var list = new List<(GalaxyPosition, Color)>();
            MapSystemView sys = scene?.System;
            if (sys == null || sys.FadeFor(view.ViewWidthLy) < 0.3f) return list;
            for (int i = 0; i < sys.Geometry.Bodies.Count; i++)
                if (sys.Icon(s, i)) list.Add((sys.BodyPosition(i), sys.BodyColor(i)));
            return list;
        }

        /// <summary>The HUD's Home: into Kerbol's system.</summary>
        internal void FlyHome() => FlyIntoHome();

        /// <summary>The HUD's Current: into the system you are in (<see cref="Pool.WhereYouAre"/>).</summary>
        internal void FlyCurrent()
        {
            Vbid here = Pool.WhereYouAre.System();
            if (here == null || HomeSystem.IsHome(here)) FlyIntoHome();
            else FlyIntoSystem(here);
        }

        /// <summary>Where you are on the map (double pool step 3): your system's star, or home.</summary>
        internal GalaxyPosition HerePosition() => PositionOf(Pool.WhereYouAre.System());

        /// <summary>A star's position (home's for home or null).</summary>
        internal GalaxyPosition PositionOf(Vbid star) =>
            star == null || HomeSystem.IsHome(star) ? HomeSystem.Position(view.Parameters) : StarPosition(star);

        internal StarRecordInfo Describe(Vbid id)
        {
            if (id == null || worker == null) return null;
            if (Core.Systems.GalacticCentre.IsCentre(id)) return DescribeCentre(); // deep-sky step 8
            var star = worker.Generator.GenerateStar(id.Sector, id.StarIndex);
            GalaxyPosition here = HerePosition();
            // What it is now, as the map draws it: an old massive star may be a remnant (a black hole draws no light).
            Core.Systems.StarKind kind = Core.MapData.StarEstimate.Evolved(star, view.Parameters).Kind;
            return new StarRecordInfo
            {
                Name = star.CatalogName,
                Class = Core.Browse.BrowseFormat.IsRemnant(kind) ? Core.Browse.BrowseFormat.StarBadge(star.SpectralClass, kind) : star.SpectralClass.ToString(),
                Remnant = Core.Browse.BrowseFormat.IsRemnant(kind) ? Core.Browse.BrowseFormat.StarBadge(star.SpectralClass, kind).ToLowerInvariant() : null,
                Position = GalaxyPosition.Of(star),
                DistanceLy = here.DistanceLy(GalaxyPosition.Of(star), view.Parameters),
            };
        }

        internal sealed class StarRecordInfo
        {
            public string Name, Class;
            /// <summary>"black hole", "white dwarf" or "neutron star" for a remnant, else null.</summary>
            public string Remnant;
            public GalaxyPosition Position;
            public double DistanceLy;
        }

        // ------------------------------------------------------------------ dev readout

        internal static Dictionary<string, object> Status()
        {
            GalaxyMapMode m = Instance;
            var d = new Dictionary<string, object> { { "ok", true }, { "open", IsOpen }, { "cannotOpen", CannotOpen() } };
            // The last load notice is the loader's, not the map's: reported with the map closed too (a load can close it).
            d["lastNotice"] = Swap.SystemLoader.LastNotice;
            d["lastNoticeAgeS"] = Swap.SystemLoader.LastNotice != null ? (object)(Time.unscaledTime - Swap.SystemLoader.LastNoticeAt) : null;
            // KSP's own map: the black-hole markers drawn there (owner, 2026-12-08), with the galaxy map closed too.
            var kspDark = new List<object>();
            foreach (var k in DarkStarMapMarkers.Last)
                kspDark.Add(new Dictionary<string, object> { { "slot", k.slot }, { "x", k.x }, { "y", k.y }, { "alpha", k.alpha } });
            d["kspBlackHoleMarkers"] = kspDark;
            if (m == null || !m.open) return d;
            d["focus"] = m.view.Focus.ToString();
            d["viewWidthLy"] = m.view.ViewWidthLy;
            d["headingDeg"] = m.view.HeadingRad * 180 / Math.PI;
            d["pitchDeg"] = m.view.PitchRad * 180 / Math.PI;
            d["rollDeg"] = m.view.Frame.AngleTo(MapFrame.Galactic) * 180 / Math.PI; // the camera frame's turn from galactic (step 6d)
            d["closeUp"] = m.CloseUpStatus;
            d["flying"] = m.view.IsFlying;
            d["imageReady"] = m.scene.ImageReady;
            d["volume"] = new Dictionary<string, object>
            {
                { "setting", MapSettings.Volume }, { "ready", m.scene.VolumeReady }, { "drawn", m.scene.VolumeDrawn },
                { "shader", Rendering.ShaderLibrary.IsSupported("ProceduralGalaxies/MapVolume") }, { "steps", MapSettings.VolumeSteps },
                { "laneDust", MapSettings.VolumeLaneDust }, { "diffuseDust", MapSettings.VolumeDiffuseDust }, { "noise", MapSettings.VolumeNoise }, { "nearExposure", MapSettings.VolumeNearExposure },
                { "holeLy", m.scene.VolumeHoleLy }, { "fade", m.scene.VolumeFade }, { "graphics", SystemInfo.graphicsDeviceType.ToString() },
            };
            d["chunks"] = m.scene.ChunkCount;
            d["standInBlocks"] = m.scene.CloudBlocks;
            d["stars"] = m.scene.StarCount;
            d["resolvedSectors"] = m.resolved.Count;
            // Busy also while the map's own load runs as a split load (double pool step 7), so the scripts' settle waits for it.
            d["workerBusy"] = m.workerBusy || m.loadPending != null;
            d["splitLoad"] = Swap.SplitLoad.Busy;
            d["workerFailure"] = m.worker?.Failure;
            d["lastFrame"] = m.lastFrame == null ? null : new Dictionary<string, object>
            {
                { "request", m.lastFrame.Request }, { "ms", m.lastFrame.Ms }, { "timings", m.lastFrame.Timings },
                { "radiusLy", m.lastFrame.ResolveRadiusLy }, { "expectedStars", m.lastFrame.ExpectedStars },
            };
            d["maxUploadMs"] = m.scene.MaxUploadMs;
            d["maxSingleMeshMs"] = m.scene.MaxSingleMeshMs;
            d["pendingUploads"] = m.scene.PendingUploads;
            d["stockIconsHidden"] = m.hiddenIcons != null;
            d["suspended"] = m.suspended.ConvertAll(c => c != null ? c.name : "(destroyed)");
            d["locks"] = string.Join(",", new List<string>(InputLockManager.lockStack.Keys));
            d["hovered"] = m.Hovered.Found ? m.Hovered.Id.ToString() : null;
            d["selected"] = m.Selected?.ToString();
            d["destination"] = Navigation.Destination?.ToString();
            d["systemView"] = m.scene.System == null ? null : (m.scene.System.IsHome ? "home" : m.scene.System.StarId?.ToString());
            // Drawn from KSP's bodies (a loaded system or home: zooming in hands off to KSP's map), and their slot group.
            d["systemViewFromKsp"] = m.scene.System != null && m.scene.System.KspStar != null;
            d["systemViewGroup"] = m.scene.System?.KspStar != null ? Pool.PoolRegistry.GroupOf(m.scene.System.KspStar) : -1;
            d["systemBodies"] = m.scene.System?.Geometry.Bodies.Count;
            d["systemDarkStar"] = m.scene.System?.DarkStar;
            d["systemStarColor"] = m.scene.System == null ? null : ColorUtility.ToHtmlStringRGB(m.scene.System.StarColor);
            d["systemFade"] = m.scene.System?.FadeFor(m.view.ViewWidthLy);
            d["constellations"] = m.scene.HasConstellations;
            d["lock"] = m.lockKind.ToString() + (m.lockKind == LockKind.Body ? " " + m.lockBodyName : m.lockKind == LockKind.Star ? " " + m.lockStar : "");
            d["systemLine"] = m.SystemLine();
            d["systemNote"] = m.SystemNote();
            d["load"] = m.LoadStatus;
            d["here"] = Pool.WhereYouAre.System()?.ToString();
            d["hereGroup"] = Pool.WhereYouAre.Group();
            d["routeFrom"] = m.routeFrom?.ToString();
            d["loadedMarkers"] = m.hud?.LoadedMarkersShown();
            d["blackHoleMarkers"] = m.hud?.DarkMarkersShown();
            var dark = new List<object>();
            foreach (MapDarkMarker dm in m.DarkMarkers(m.view.Snapshot()))
            {
                if (dark.Count >= 8) break;
                dark.Add(new Dictionary<string, object> { { "id", dm.Id.ToString() }, { "x", dm.XPx }, { "y", dm.YPx }, { "distanceLy", dm.DistanceLy } });
            }
            d["blackHoles"] = dark;
            d["enteredFromStock"] = m.enteredFromStock;
            d["handoff"] = MapSettings.Handoff;
            d["route"] = m.routeTo != null;
            d["leftMapView"] = m.leftMapView;
            return d;
        }
    }
}
