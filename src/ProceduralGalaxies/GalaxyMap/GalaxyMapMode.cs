using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Map;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;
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
    internal sealed class GalaxyMapMode : MonoBehaviour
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
        internal Vbid Selected { get; private set; }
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
            }
            worker = new MapWorker(sc.Seed, p, cachedImage);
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
            workerBusy = false;
            Hovered = MapStarPick.None;
            // The worker keeps its photometry cache only while the map is open (step 5: memory freed on close). The galaxy
            // image bytes stay with it, so reopening does not bake again.
            worker?.Dispose();
            GalaxyImageData image = worker?.Image;
            worker = null;
            cachedImage = image ?? cachedImage;
            if (returnToMapView && leftMapView && HighLogic.LoadedSceneIsFlight) MapView.EnterMapView();
            leftMapView = false;
            Log.Info("Galaxy map: closed");
        }

        private static GalaxyImageData cachedImage;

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
                return;
            }
            if (HotkeyPressed() || EscapePressed()) { Close(true); return; }

            view.SetScreen(Screen.width, Screen.height);
            HandleInput();
            view.Update(Time.unscaledDeltaTime);

            if (!scene.ImageReady && worker.Image != null) scene.SetImage(worker.Image);
            while (worker.Results.TryDequeue(out object m)) scene.Accept(m);
            foreach (FrameMessage f in scene.Upload())
            {
                if (f.Request != requestId) continue;
                resolved = f.Resolved;
                lastFrame = f;
                workerBusy = false;
                Log.Info("Galaxy map: frame " + f.Request + " in " + f.Ms.ToString("F0") + " ms: " + f.Timings);
            }
            MaybeRequest();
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
            var w2c = Matrix4x4.identity;
            w2c.SetRow(0, new Vector4((float)s.Right.x, (float)s.Right.y, (float)s.Right.z, 0));
            w2c.SetRow(1, new Vector4((float)s.Up.x, (float)s.Up.y, (float)s.Up.z, 0));
            w2c.SetRow(2, new Vector4((float)-s.Forward.x, (float)-s.Forward.y, (float)-s.Forward.z, 0));
            w2c.SetRow(3, new Vector4(0, 0, 0, 1));
            cam.worldToCameraMatrix = w2c;
            cam.fieldOfView = (float)(s.VerticalFovRad * 180 / Math.PI);
            cam.nearClipPlane = (float)s.NearLy;
            cam.farClipPlane = (float)s.FarLy;
            scene.Record(commands, s, GalaxyMapScene.Fades.For(view.ViewWidthLy), Exposure);
            hud.Place(s);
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
            float wheel = Input.GetAxis("Mouse ScrollWheel");
            if (wheel != 0 && !overUi) { pendingZoom += wheel * 10; zoomAnchor = mouse; }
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
                else if (mouse != lastMouse) { view.Orbit(mouse.x - lastMouse.x, mouse.y - lastMouse.y); lastMouse = mouse; }
            }

            // Middle-drag pans at once.
            if (Input.GetMouseButtonDown(2) && !overUi) { middleDown = true; lastMouse = mouse; }
            if (middleDown)
            {
                if (!Input.GetMouseButton(2)) middleDown = false;
                else if (mouse != lastMouse) { view.Pan(lastMouse.x, lastMouse.y, mouse.x, mouse.y); lastMouse = mouse; }
            }

            // Left: a click selects, a double-click flies there, a drag past 4 px pans.
            if (Input.GetMouseButtonDown(0) && !overUi) { leftDown = true; panning = false; pressAt = lastMouse = mouse; }
            if (!leftDown) return;
            if (Input.GetMouseButton(0))
            {
                if (!panning && (mouse - pressAt).magnitude > DragThresholdPx) panning = true;
                if (panning && mouse != lastMouse) { view.Pan(lastMouse.x, lastMouse.y, mouse.x, mouse.y); lastMouse = mouse; }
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
            MapStarPick pick = Pick(s, at);
            if (pick.Found)
            {
                Selected = pick.Id;
                if (doubleClick) { pendingZoom = 0; view.FlyTo(pick.Sector.Position(pick.Index), Math.Min(view.ViewWidthLy, 30)); }
                Log.Info("Galaxy map: selected " + pick.Id + (doubleClick ? " (fly to)" : ""));
                return;
            }
            if (!doubleClick) { Selected = null; return; }
            if (s.IntersectHorizontalPlane(at.x, at.y, view.Focus, out GalaxyPosition hit))
            {
                pendingZoom = 0;
                view.FlyTo(hit, view.ViewWidthLy > 3000 ? 1200 : view.ViewWidthLy / 3);
            }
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
        internal FrameMessage LastFrame => lastFrame;
        internal bool WorkerBusy => workerBusy;
        internal int ResolvedSectors => resolved.Count;
        internal List<SectorPhotometry> Resolved => resolved;

        internal void ZoomStep(double notches) => view.ZoomAbout(Screen.width / 2f, Screen.height / 2f, notches);

        internal void FlyHome()
        {
            pendingZoom = 0;
            view.FlyTo(HomeSystem.Position(view.Parameters), 200);
        }

        internal void FlyCurrent()
        {
            GalaxyPosition? p = CurrentSystemPosition();
            if (p != null) { pendingZoom = 0; view.FlyTo(p.Value, 200); }
        }

        internal GalaxyPosition? CurrentSystemPosition()
        {
            GalaxyScenario sc = GalaxyScenario.Instance;
            Vbid id = sc?.CurrentSystem;
            if (id == null || HomeSystem.IsHome(id)) return HomeSystem.Position(view.Parameters);
            return GalaxyPosition.Of(worker.Generator.GenerateStar(id.Sector, id.StarIndex));
        }

        internal StarRecordInfo Describe(Vbid id)
        {
            if (id == null || worker == null) return null;
            var star = worker.Generator.GenerateStar(id.Sector, id.StarIndex);
            GalaxyPosition here = CurrentSystemPosition() ?? HomeSystem.Position(view.Parameters);
            return new StarRecordInfo
            {
                Name = star.CatalogName,
                Class = star.SpectralClass.ToString(),
                Position = GalaxyPosition.Of(star),
                DistanceLy = here.DistanceLy(GalaxyPosition.Of(star), view.Parameters),
            };
        }

        internal sealed class StarRecordInfo
        {
            public string Name, Class;
            public GalaxyPosition Position;
            public double DistanceLy;
        }

        // ------------------------------------------------------------------ dev readout

        internal static Dictionary<string, object> Status()
        {
            GalaxyMapMode m = Instance;
            var d = new Dictionary<string, object> { { "ok", true }, { "open", IsOpen }, { "cannotOpen", CannotOpen() } };
            if (m == null || !m.open) return d;
            d["focus"] = m.view.Focus.ToString();
            d["viewWidthLy"] = m.view.ViewWidthLy;
            d["headingDeg"] = m.view.HeadingRad * 180 / Math.PI;
            d["pitchDeg"] = m.view.PitchRad * 180 / Math.PI;
            d["flying"] = m.view.IsFlying;
            d["imageReady"] = m.scene.ImageReady;
            d["chunks"] = m.scene.ChunkCount;
            d["standInBlocks"] = m.scene.CloudBlocks;
            d["stars"] = m.scene.StarCount;
            d["resolvedSectors"] = m.resolved.Count;
            d["workerBusy"] = m.workerBusy;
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
            d["leftMapView"] = m.leftMapView;
            return d;
        }
    }
}
