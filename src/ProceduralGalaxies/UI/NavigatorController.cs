// Adapted from Boundless Missions (GeneKerman/UI/Gui/SidebarController.cs) by its author; relicensed under MIT for KSP-ProceduralGalaxies.
/*
 * UI/NavigatorController.cs – The Galaxy Navigator window host.
 *
 * A trimmed copy of BM's SidebarController (docs/ui/ui-design.md §3). Kept: the
 * canvas build, the tab strip, the panel registry, the X-scale expand and the
 * master-detail widen, the header drag with its recentre button, the input locks,
 * the font/sprite recovery after scene loads, the FloatWindow layer and the toasts.
 * Dropped: BM's consent/update/suspension gates, limited mode, the image viewer
 * and the contract/notification routes. Changed: the panel's home is anchored to
 * the left edge (24 px margin) instead of the screen centre, because over the
 * galaxy map the centre is the thing being looked at.
 *
 * Built once and parented to a DontDestroyOnLoad GameObject (NavigatorHost), so
 * the hierarchy survives every scene change; only GPU resources die, and
 * Sprites.Refresh() puts those back.
 *
 * The open animation scales the panel's transform on X rather than animating its
 * width. A width animation would re-run the whole layout every frame of the
 * expand — and a layout squeezed to nearly zero makes every Ellipsis label render
 * nothing at all, so the panel would flash empty on the way out. Scaling is one
 * transform write and touches no layout.
 *
 * Five things here are load-bearing and easy to lose in a later refactor:
 *
 *  1. A Canvas renders independently of OnGUI, so `uiHidden` does nothing for
 *     it. Without SetHidden() on GameEvents.onHideUI the navigator appears in
 *     every screenshot, cinematic capture and F2 press.
 *  2. KSP's flight input reads raw Input, and a GraphicRaycaster only stops
 *     clicks reaching *other uGUI*. Without an InputLockManager lock, dragging
 *     on the panel rotates the camera underneath it.
 *  3. That lock must be released on close AND in Destroy(). A leaked control
 *     lock soft-bricks the player's game — it is the worst failure available
 *     here, and it outlives the mod's own UI.
 *  4. The navigator only exists in some scenes (Space Center, Tracking Station,
 *     Flight). Everywhere else the canvas is disabled, which also releases the
 *     locks (see ShouldRender).
 *  5. The expand runs off Time.unscaledDeltaTime in Tick(), not a coroutine, so
 *     a scene load mid-animation cannot strand the panel half-open.
 *
 * The panel is dragged by its header, and the offset is the *only* thing about
 * its placement that is the player's: everything else — the vertical stretch, the
 * left-edge pivot the expand grows out of, the resting width — is still computed.
 * ApplyExpand is therefore still the single writer of the transform, and the drag
 * moves a stored offset that it applies, rather than writing anchoredPosition
 * behind its back and being overwritten on the next frame something animates.
 *
 * Two consequences are worth keeping. The offset is clamped into the canvas on
 * every apply rather than only on release, because the *panel* changes size under
 * a fixed offset — the master-detail widen is 480px of growth that can push a
 * panel parked at the edge off screen — and a resolution change does it too.
 * And the way back is a button rather than a gesture: a panel dragged mostly off
 * screen still has its header, but hunting for the last few pixels of it is not a
 * recovery, so the recentre button appears beside the close button the moment the
 * panel is anywhere but home and takes it back in one click.
 *
 * The canvas also carries the draggable windows (UI/Framework/FloatWindow.cs), for
 * the flows that are read *against* the scene behind them rather than instead of
 * it — here, confirming a travel. They open and close independently of the panel,
 * and living here is what gives them all five of the above for nothing: the same
 * render gate, the same input lock (PointerOverSidebar asks every open window),
 * the same font and sprite recovery, and the same release-everything teardown.
 */

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

namespace ProceduralGalaxies.UI
{
    internal sealed class NavigatorController
    {
        // ── Geometry (px at the 1920x1080 reference resolution) ─────────────

        /// <summary>List-only width. The panel's resting size.</summary>
        private const float PanelWidth = 400f;

        /// <summary>
        /// Master-detail width, requested by a panel that has something selected
        /// (see SidebarPanel.WantsWide). Replacing the list with the detail wastes
        /// half the width and loses your place in the list.
        /// </summary>
        private const float PanelWideWidth = 880f;

        /// <summary>Gap between the panel's home and the left edge of the screen.</summary>
        private const float HomeMargin = 24f;

        private const float VerticalMargin = 24f;

        /// <summary>Same edge margin WindowDrag.Clamp keeps for the windows.</summary>
        private const float EdgeMargin = 12f;

        /// <summary>
        /// Long enough that the deceleration is actually visible. An exponential ease
        /// run in much less would spend almost all of it at full speed — the curve
        /// only reads as a curve if there is time to see it flatten.
        /// </summary>
        private const float ExpandSeconds = 0.25f;

        private const string LockId = "PG_Navigator";
        private const string TextLockId = "PG_NavigatorText";
        private const string PauseLockId = "PG_NavigatorPause";

        /// <summary>
        /// Everything the panel must stop from reaching the game while the pointer
        /// is on it. Deliberately not a blanket lock: the pause menu and the app
        /// launcher stay live, because locking the player out of their own escape
        /// menu because a window is open is worse than the click-through it fixes.
        /// MAP_UI is added over BM's mask for the flight map view (spec §9).
        /// </summary>
        private const ControlTypes LockMask =
            ControlTypes.ALL_SHIP_CONTROLS | ControlTypes.CAMERACONTROLS | ControlTypes.CAMERAMODES |
            ControlTypes.TIMEWARP | ControlTypes.EDITOR_LOCK | ControlTypes.EDITOR_UI |
            ControlTypes.KSC_ALL | ControlTypes.TRACKINGSTATION_ALL | ControlTypes.ACTIONS_ALL |
            ControlTypes.MAP_UI;

        /// <summary>
        /// Held only while a text box inside the navigator has focus, and everywhere
        /// on screen rather than over the panel — a keystroke has no cursor position.
        ///
        /// KEYBOARDINPUT is what KSP consults before a key means anything, and the
        /// quick-save pair is called out separately because those two are bound to
        /// bare keys: without this, typing a name in flight is also a quicksave, a
        /// map view and a stage.
        /// </summary>
        private const ControlTypes TextLockMask =
            LockMask | ControlTypes.KEYBOARDINPUT | ControlTypes.QUICKSAVE | ControlTypes.QUICKLOAD;

        // ── State ───────────────────────────────────────────────────────────
        private GameObject rootGo;
        private Canvas canvas;
        private RectTransform panelRect;
        private El contentHost;
        private readonly ToastHost toasts = new ToastHost();

        private bool built;
        private bool open;
        private float openAmount;       // 0 = closed, 1 = open
        private float currentWidth = PanelWidth;
        private bool hiddenByGame;      // F2 / capture in progress
        private bool lockHeld;
        private bool textLockHeld;
        private bool pauseLockHeld;     // Escape is ours while the panel is open
        private bool typing;            // a text box in the navigator has focus
        private bool dragLatch;         // a drag that started on the panel
        private float lastCanvasScale = -1f;

        /// <summary>
        /// Where the player has dragged the panel, as an offset from its home in
        /// canvas units. Zero is home, and the only value at which the recentre
        /// button is hidden.
        ///
        /// Session-scoped and deliberately not persisted: a stored position is the
        /// one kind of setting that can be wrong for a screen the player has since
        /// stopped using. FloatWindow keeps its remembered positions the same way,
        /// and for the same reason.
        /// </summary>
        private Vector2 panelOffset;

        /// <summary>The recentre glide is running. Cancelled by a drag, since the
        /// player grabbing the panel outranks an animation they started before.</summary>
        private bool recentering;

        /// <summary>Canvas units per second for that glide, fixed when it starts so
        /// the trip takes ExpandSeconds however far it has to travel — a speed
        /// derived from the *current* distance would decay and never arrive.</summary>
        private float recenterSpeed;

        private RectTransform canvasRect;
        private Vector2 lastCanvasSize = Vector2.zero;
        private Btn recenterBtn;

        /// <summary>Scene the labels were last rebuilt for. See RefreshTextAfterSceneChange.</summary>
        private GameScenes lastScene = GameScenes.LOADING;
        private int textRefreshTicks;

        /// <summary>Poll ticks' worth of text rebuilds after a scene change (six = ~3s).</summary>
        private const int TextRefreshTicks = 6;

        /// <summary>The font the labels on screen are drawn with. See UpdateAssets.</summary>
        private TMP_FontAsset fontInUse;
        private float nextAssetCheck;

        /// <summary>
        /// How often the font and the sprite cache are checked for having been
        /// destroyed. Twice a second: a scene load takes seconds, so this is well
        /// inside "before the player looks", and the check costs two comparisons.
        /// </summary>
        private const float AssetCheckSeconds = 0.5f;

        private readonly List<SidebarPanel> panels = new List<SidebarPanel>();
        private SidebarPanel active;
        private El tabStrip;

        /// <summary>
        /// Where the draggable windows live (see FloatWindow). A plain stretched
        /// element with no Image of its own, so it is invisible to raycasts and a
        /// click anywhere it does not have a window still reaches the panel or the
        /// game underneath.
        /// </summary>
        private El windowLayer;
        private readonly List<FloatWindow> windows = new List<FloatWindow>();

        public bool IsOpen => open;

        // ── Construction ────────────────────────────────────────────────────

        /// <summary>
        /// Build the canvas and the whole hierarchy. Called once from
        /// NavigatorHost.Start(); safe to call again (it no-ops).
        /// </summary>
        public void Build(Transform parent)
        {
            if (built) return;

            EnsureEventSystem();

            Current = this;
            rootGo = new GameObject("PG_Navigator", typeof(RectTransform));
            rootGo.layer = 5; // UI
            rootGo.transform.SetParent(parent, false);

            canvas = rootGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            // Above the game and KSP's own HUD, below its modal dialogs (which sit
            // in the high hundreds). Nudge this, don't redesign it, if something
            // covers the panel.
            canvas.sortingOrder = 100;

            // TMP's distance-field shader reads the glyph scale out of vertex channels
            // that a Canvas strips unless they are asked for. TMP only enables them
            // itself when it creates a sub-mesh (multi-material text: fallbacks,
            // sprites), which plain labels never do — so on a canvas built in code
            // they have to be set here, or the shader gets zeros and every glyph comes
            // out fully transparent: mesh present, material present, nothing on screen.
            canvas.additionalShaderChannels = AdditionalCanvasShaderChannels.TexCoord1 |
                                              AdditionalCanvasShaderChannels.Normal |
                                              AdditionalCanvasShaderChannels.Tangent;

            var scaler = rootGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            // Match height: a left-edge panel should keep its proportions on an
            // ultrawide rather than growing with the extra horizontal space.
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 1f;

            rootGo.AddComponent<GraphicRaycaster>();

            BuildHierarchy();

            built = true;
            ApplyExpand();
            // Remembered so a later frame can tell "this install has no TMP font" from
            // "the font we were using has just been destroyed" — see UpdateAssets.
            fontInUse = Theme.Font;

            Log.Info("Navigator canvas built.");
        }

        /// <summary>
        /// KSP always has an EventSystem; creating a second one breaks its own UI
        /// (Unity logs "Multiple EventSystems in scene" and input goes to one of
        /// them at random). Only create one if the game somehow has none.
        /// </summary>
        private static void EnsureEventSystem()
        {
            if (EventSystem.current != null) return;

            Log.Warn("No EventSystem found, creating one for the navigator.");
            var go = new GameObject("PG_EventSystem");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<EventSystem>();
            go.AddComponent<StandaloneInputModule>();
        }

        private void BuildHierarchy()
        {
            var root = new El(rootGo).Stretch();
            // The area the panel is clamped into. The canvas root rather than the
            // screen, so the drag is in the same units as anchoredPosition and the
            // CanvasScaler's mapping is already accounted for.
            canvasRect = root.Rt;

            BuildPanel(root);

            // Above the panel, below the toasts: a window is a second surface the
            // player arranges themselves, but a time-critical notice outranks it.
            windowLayer = UIF.Root("Windows", root.Rt).Stretch();

            // Last child of the root, so it paints over the panel and the windows — a
            // ScreenSpaceOverlay canvas draws in hierarchy order, and there is no
            // second Canvas here to give it a sortingOrder of its own.
            toasts.Build(root, this);
        }

        private void BuildPanel(El parent)
        {
            var panel = UIF.Root("Panel", parent.Rt);
            panelRect = panel.Rt;
            // Anchored to the screen's left edge and stretched vertically, with the
            // pivot on that edge: that pivot is what makes the X scale below grow the
            // panel out of the left edge rather than out of its middle.
            panelRect.anchorMin = new Vector2(0f, 0f);
            panelRect.anchorMax = new Vector2(0f, 1f);
            panelRect.pivot = new Vector2(0f, 0.5f);
            panelRect.sizeDelta = new Vector2(PanelWidth, -VerticalMargin * 2f);
            panelRect.anchoredPosition = Home;

            panel.Bg(Theme.PanelBackground, Theme.Radius, Theme.Border)
                 .Column(Theme.Space3)
                 .Pad(Theme.Space4);
            // The panel eats clicks so they never reach the game behind it. The
            // InputLockManager lock below covers what a raycast cannot (camera
            // drag, ship controls); this covers the rest.
            panel.Raycast(true);

            // ...which also means the panel background swallows wheel events that
            // would otherwise have found the list. Hand them down instead.
            panel.Go.AddComponent<ScrollForwarder>();

            // Header. Also the drag handle, which is why it is a raycast target at
            // all: a Box paints nothing and so receives no pointer events, and El
            // .Raycast is a no-op without an Image to set the flag on. The fill is
            // fully transparent — an Image with alpha 0 is still hit (the default
            // alphaHitTestMinimumThreshold is 0), so this buys the grab area without
            // painting a bar the design does not otherwise have.
            var header = UIF.Box(panel, "Header").Row(Theme.Space2).H(28)
                            .Fill(Theme.Alpha(Theme.Foreground, 0f));

            UIF.Label(header, "Galaxy Navigator", Theme.FontLg).Bold();
            UIF.Grow(header);

            // Left of the X, and hidden until the panel is actually away from home —
            // see UpdateRecentre, which also aims the arrow.
            recenterBtn = UIF.IconButton(header, RecenterIcon(), Recenter, BtnStyle.Ghost, 24, 13);
            recenterBtn.E.Active(false);

            UIF.Button(header, "X", () => SetOpen(false), BtnStyle.Ghost, 24).E.W(30);

            // Bound after the buttons so it is the header's own handler: uGUI hands a
            // drag to the nearest ancestor that takes one, and neither Button does,
            // so a drag begun on either of them moves the panel and only a genuine
            // click still clicks. FloatWindow's headers behave the same way.
            //
            // No clamp area: WindowDrag.Clamp assumes a centre-anchored rect, and this
            // panel is anchored left. OnPanelDragged clamps through ApplyExpand.
            header.Add<WindowDrag>().Bind(panelRect, null, null, OnPanelDragged);

            UIF.Divider(panel);

            // Panel switcher — only meaningful once there is more than one panel.
            // A Column of rows, not one Row: past four panels the captions no longer
            // fit a single strip (see RebuildTabStrip). No fixed height — the group
            // reports whatever its rows come to, one line or two.
            tabStrip = UIF.Box(panel, "Tabs").Column(Theme.Space1).Active(false);

            // Content fills whatever the header and switcher leave.
            contentHost = UIF.Box(panel, "Content").Column(0f).Flex(0f, 1f);
        }

        // ── Panels ──────────────────────────────────────────────────────────

        public void AddPanel(SidebarPanel panel)
        {
            if (!built || panel == null) return;

            panels.Add(panel);

            // Flex rather than Stretch: contentHost is a Column, so the host's size
            // is the group's to assign — flexibleHeight 1 is how a layout child asks
            // for the leftover space.
            var host = UIF.Box(contentHost, panel.Title).Column(0f).Flex(1f, 1f);
            panel.Attach(host, this);
            host.Active(false);

            RebuildTabStrip();

            if (active == null) Select(panel);
        }

        /// <summary>
        /// Mount a panel as a draggable window instead of as a tab. Built hidden;
        /// the panel opens it when something asks for it.
        /// </summary>
        public FloatWindow AddWindow(WindowPanel panel, float width, float height, Vector2 defaultOffset)
        {
            if (!built || panel == null) return null;

            var window = new FloatWindow(panel, width, height, defaultOffset);
            window.Build(windowLayer, this);
            windows.Add(window);
            return window;
        }

        /// <summary>The open window nearest the front, or null. Its z-order is its
        /// sibling index, which BringToFront maintains.</summary>
        private FloatWindow TopWindow()
        {
            FloatWindow top = null;
            foreach (var w in windows)
                if (w.IsOpen && (top == null || w.Depth > top.Depth)) top = w;
            return top;
        }

        private bool AnyWindowOpen => TopWindow() != null;

        /// <summary>The live navigator, for the galaxy map's Escape order (window, then panel, then map).</summary>
        internal static NavigatorController Current { get; private set; }
        private static int escapeFrame = -1;
        internal static bool HandledEscapeThisFrame => escapeFrame == Time.frameCount;
        internal static bool AnythingOpen => Current != null && (Current.open || Current.AnyWindowOpen);

        /// <summary>
        /// The navigator's panel on screen in GUI pixels (origin top left), or null when it is closed or not drawn. The
        /// Tracking Station's IMGUI list sits where the panel opens and IMGUI draws over every canvas, so the list steps
        /// aside while the panel covers it, as stock's list did under the panel.
        /// </summary>
        internal static Rect? PanelGuiRect()
        {
            NavigatorController n = Current;
            if (n == null || n.panelRect == null || n.canvas == null || !n.canvas.enabled) return null;
            if (!n.open && n.openAmount <= 0.001f) return null;
            var c = new Vector3[4];
            n.panelRect.GetWorldCorners(c);
            Vector2 bl = RectTransformUtility.WorldToScreenPoint(null, c[0]);
            Vector2 tr = RectTransformUtility.WorldToScreenPoint(null, c[2]);
            return Rect.MinMaxRect(bl.x, Screen.height - tr.y, tr.x, Screen.height - bl.y);
        }

        private void RebuildTabStrip()
        {
            var shown = panels;

            // One panel needs no switcher; the header already names the window.
            tabStrip.Active(shown.Count > 1);
            if (shown.Count <= 1) return;

            tabStrip.ClearChildren();

            // Wrap past four panels. Six tabs across 368px leaves each caption about
            // 60px, which truncates a long title to noise; split in half they get
            // 120px. A third row past eight for the same reason and at the same
            // threshold — nine over two rows is five in the top one, which is back
            // under 75px and truncating again. The rows cost 24px each and only the
            // row count changes, so this stays a property of how many tabs there are
            // rather than of which they are.
            int rows = shown.Count <= 4 ? 1 : shown.Count <= 8 ? 2 : 3;
            int perRow = (shown.Count + rows - 1) / rows;
            El row = null;

            for (int i = 0; i < shown.Count; i++)
            {
                var p = shown[i];
                var target = p;

                if (i % perRow == 0) row = UIF.Box(tabStrip, "TabRow").Row(Theme.Space2).H(24);

                // Equal shares of the row rather than a fixed width: a fixed width
                // would push the last button off the edge.
                var b = UIF.Button(row, p.Title, () => Select(target),
                                   ReferenceEquals(p, active) ? BtnStyle.Primary : BtnStyle.Ghost,
                                   24, Theme.Space1);
                // Ellipsis rather than overflow: a caption that no longer fits its
                // share of 368px would otherwise bleed across the buttons either side.
                b.Label.Size(Theme.FontXs).Ellipsis();
                b.E.PrefW(0).Flex(1f);
            }
        }

        private void Select(SidebarPanel panel)
        {
            if (panel == null) return;

            active = panel;
            foreach (var p in panels)
                p.SetVisible(ReferenceEquals(p, panel));

            panel.MarkDirty();
            RebuildTabStrip();
        }

        /// <summary>
        /// Switch to the first mounted panel of type <typeparamref name="T"/> — what a
        /// toast's click-through uses (arrival opens System, destination set opens
        /// Travel). Routed through Select so the panel gets its OnShown. Returns the
        /// panel, or null when none of that type is mounted.
        /// </summary>
        internal T ShowPanel<T>() where T : SidebarPanel
        {
            foreach (var p in panels)
            {
                var match = p as T;
                if (match == null) continue;

                Select(match);
                return match;
            }
            return null;
        }

        // ── Open / close ────────────────────────────────────────────────────

        public void Toggle() => SetOpen(!open);

        /// <summary>Opens the navigator on the Galaxy tab with this star or body's detail (navigation service).</summary>
        internal void ShowStar(Core.Model.Vbid id)
        {
            SetOpen(true);
            ShowPanel<GalaxyPanel>()?.Reveal(id);
        }

        public void SetOpen(bool value)
        {
            if (open == value) return;
            open = value;
            if (open) active?.MarkDirty();
        }

        /// <summary>
        /// The game hid its UI (F2, or a capture firing onHideUI). A Canvas gets
        /// none of OnGUI's `uiHidden` handling for free, so this is the only thing
        /// keeping the navigator out of screenshots.
        /// </summary>
        public void SetHidden(bool hidden)
        {
            hiddenByGame = hidden;
            if (hidden) ReleaseLock();
        }

        /// <summary>
        /// Raise a transient top-right toast. <paramref name="onClick"/>, when given,
        /// runs after the navigator is opened by a click on the toast — typically
        /// <c>() => ShowPanel&lt;SystemPanel&gt;()</c>.
        /// </summary>
        public void Toast(string title, string message, Action onClick = null)
            => toasts.Show(title, message, onClick);

        // ── Frame ───────────────────────────────────────────────────────────

        /// <summary>Called from NavigatorHost.Update(), every frame, in every scene.</summary>
        public void Tick()
        {
            if (!built || canvas == null) return;

            bool render = ShouldRender();
            if (canvas.enabled != render)
            {
                canvas.enabled = render;
                if (!render)
                {
                    ReleaseLock();
                    // A toast that spent the gate frozen mid-fade would flicker back
                    // on screen when it lifted.
                    toasts.Clear();
                }
            }
            if (!render) return;

            UpdatePixelDensity();
            UpdateAssets();
            UpdatePanelBounds();
            AnimateExpand();
            UpdateRecentre();
            toasts.Tick();
            UpdateInputLock();
            UpdateEscape();

            if (open && openAmount > 0.99f)
                active?.Tick();

            // Windows tick whether or not the panel itself is open: a flow in
            // progress is not a tab, and closing the panel must not freeze it.
            foreach (var w in windows) w.Tick();
        }

        /// <summary>
        /// Keep the generated sprites at the screen's resolution rather than the
        /// layout's. The CanvasScaler maps a 1920x1080 design onto the real window,
        /// so on anything taller than 1080 every sprite is magnified — which is what
        /// makes the whole panel look soft. Sprites regenerates at a higher density
        /// and the GPU downsamples instead.
        ///
        /// Polled rather than hooked: the scale factor changes on a resolution or
        /// window change, and KSP raises no event we can use for either.
        /// </summary>
        private void UpdatePixelDensity()
        {
            float scale = canvas.scaleFactor;
            if (Mathf.Approximately(scale, lastCanvasScale)) return;

            lastCanvasScale = scale;
            if (Sprites.SetPixelDensity(scale)) Sprites.Refresh();
        }

        /// <summary>
        /// Escape closes what is on top: the frontmost window if one is up, otherwise
        /// the panel.
        ///
        /// The lock is the whole design here. KSP's own Escape handler asks
        /// InputLockManager about ControlTypes.PAUSE, so holding that lock for exactly
        /// as long as the panel is open makes the key mean one thing at a time —
        /// closing does not also pause the game behind it, and a second press, with
        /// the lock gone, brings up the pause menu as usual. The panel being open is
        /// the entire condition, so there is no state to get out of step with, and
        /// ReleaseLock drops it on every path that takes the navigator off screen.
        ///
        /// While a text box has focus the key belongs to the box (Escape is how TMP
        /// cancels an edit), so the first press stops typing and the second closes.
        /// </summary>
        private void UpdateEscape()
        {
            // A window counts as "ours on screen" for exactly the same reason the
            // panel does: Escape has to close it without also pausing the game behind
            // it, and the lock is what makes the key mean one thing at a time.
            bool ours = open || AnyWindowOpen;
            if (ours != pauseLockHeld)
            {
                // At the Space Center, UISpaceCenter reads Escape itself and only KSC_UI stops it opening the pause menu
                // too (research 19 §2.5).
                if (ours) InputLockManager.SetControlLock(HighLogic.LoadedScene == GameScenes.SPACECENTER ? ControlTypes.PAUSE | ControlTypes.KSC_UI : ControlTypes.PAUSE, PauseLockId);
                else InputLockManager.RemoveControlLock(PauseLockId);
                pauseLockHeld = ours;
            }

            if (!ours || typing || !Input.GetKeyDown(KeyCode.Escape)) return;

            // Topmost first: the frontmost window, and the panel last — which is the
            // order they are stacked in.
            escapeFrame = Time.frameCount;
            var top = TopWindow();
            if (top != null) top.Hide();
            else SetOpen(false);
        }

        /// <summary>
        /// Notice that a scene load took our font or our textures, and put them back.
        ///
        /// This is a poll, and it has to be. OnSceneChange runs on
        /// GameEvents.onGameSceneLoadRequested — which fires when the load is
        /// *requested*, while everything is still alive: the sprite check finds
        /// nothing wrong, the font is not yet dead, and the panels helpfully rebuild
        /// themselves against assets that are about to be destroyed. Launching a
        /// craft left every label in BM's sidebar blank for exactly that reason, and
        /// no rebuild afterwards could fix it, since a rebuilt label asked for the
        /// same cached, dead font.
        ///
        /// The recovery is cheap because it is asked rarely and answered by two null
        /// comparisons; the expensive half (searching every loaded TMP asset) runs
        /// only when something is actually gone.
        /// </summary>
        private void UpdateAssets()
        {
            if (Time.unscaledTime < nextAssetCheck) return;
            nextAssetCheck = Time.unscaledTime + AssetCheckSeconds;

            // No-ops unless a texture went missing; it does the re-binding itself.
            if (Sprites.Lost) Sprites.Refresh();

            RefreshTextAfterSceneChange();

            // Nothing to lose on an install that never found a TMP font — those
            // panels are drawn with legacy Text and Unity's built-in Arial.
            if (Theme.NeverHadFont(fontInUse) || Theme.Alive(fontInUse)) return;

            Theme.InvalidateFont();
            var next = Theme.Font;
            // Leave fontInUse pointing at the dead asset when the search comes back
            // empty, so the next check tries again rather than giving up for the
            // session — the font may simply not be loaded yet this early in a scene.
            if (next == null) return;

            fontInUse = next;
            int moved = UIF.RefreshFont();
            Log.Info("Navigator font was lost across a scene load; " +
                     "re-applied to " + moved + " labels.");
        }

        /// <summary>
        /// Re-assert the labels' material and rebuild their meshes for a few seconds
        /// after the scene changes.
        ///
        /// The textless-after-launch bug was the font asset's *default* material being
        /// written to by something else in the game (Theme.FontMaterial has the story),
        /// and a private clone is the fix. This is the belt to that braces: whatever
        /// else a scene load can do to a label — a queued rebuild nothing serviced, a
        /// mesh cleared mid-load, our material assignment lost to a font swap —
        /// UIF.RefreshText undoes by re-pointing the material and generating the mesh
        /// synchronously (see the note there on why SetAllDirty alone cannot).
        ///
        /// A burst rather than one shot, because a KSP scene load is long and staged
        /// and nothing announces the moment it is safe. Six of them at the poll
        /// interval covers the first three seconds; the cost is a mesh rebuild per
        /// label, which is what TMP does every time the text changes anyway.
        /// </summary>
        private void RefreshTextAfterSceneChange()
        {
            if (HighLogic.LoadedScene != lastScene)
            {
                lastScene = HighLogic.LoadedScene;
                textRefreshTicks = TextRefreshTicks;
            }

            if (textRefreshTicks <= 0) return;
            textRefreshTicks--;

            // Re-assert the channels: this is the one canvas property TMP needs and
            // does not set for plain labels, and it costs nothing to say again.
            canvas.additionalShaderChannels = AdditionalCanvasShaderChannels.TexCoord1 |
                                              AdditionalCanvasShaderChannels.Normal |
                                              AdditionalCanvasShaderChannels.Tangent;

            UIF.RefreshText();

            // Flush uGUI's rebuild queue by hand. Generating a mesh (what RefreshText
            // does) and getting it *submitted in the right batch* are two different
            // steps, and the second one is the canvas's, not the label's.
            Canvas.ForceUpdateCanvases();
        }

        /// <summary>
        /// BM's gate cascade (consent, update, suspension) is gone; what is left is
        /// the game hiding its UI and the scenes the navigator exists in (spec §8).
        /// </summary>
        private bool ShouldRender()
        {
            if (hiddenByGame) return false;
            return SceneHasNavigator(HighLogic.LoadedScene);
        }

        /// <summary>The scenes the navigator exists in: Space Center, Tracking
        /// Station and Flight (map view included). Not the main menu, which has no
        /// save, and not the editors, whose input we must not fight.</summary>
        internal static bool SceneHasNavigator(GameScenes scene) =>
            scene == GameScenes.SPACECENTER || scene == GameScenes.TRACKSTATION ||
            scene == GameScenes.FLIGHT;

        private void AnimateExpand()
        {
            // Unscaled throughout: the panel must still animate during a time-warp
            // pause or while the game is paused at the space centre.
            float dt = Time.unscaledDeltaTime;

            float target = open ? 1f : 0f;
            bool moved = false;

            if (!Mathf.Approximately(openAmount, target))
            {
                openAmount = Mathf.MoveTowards(openAmount, target, dt / ExpandSeconds);
                moved = true;
            }

            // The panel widens to make room for a detail pane and narrows back when
            // the selection is cleared. Same duration as the expand, so a click that
            // does both reads as one motion. This one *is* a width change rather than
            // a scale: it is a change of resting size, so the layout has to re-run.
            float targetWidth = (active != null && active.WantsWide) ? PanelWideWidth : PanelWidth;
            if (!Mathf.Approximately(currentWidth, targetWidth))
            {
                float speed = (PanelWideWidth - PanelWidth) / ExpandSeconds;
                currentWidth = Mathf.MoveTowards(currentWidth, targetWidth, speed * dt);
                moved = true;
            }

            // The way home. Same duration as the expand and the widen, so a click
            // that happens to do two of the three still reads as one motion.
            if (recentering)
            {
                panelOffset = Vector2.MoveTowards(panelOffset, Vector2.zero, recenterSpeed * dt);
                if (panelOffset == Vector2.zero) recentering = false;
                moved = true;
            }

            if (moved) ApplyExpand();
        }

        /// <summary>
        /// Exponential ease-out: full speed on the first frame, decaying by half every
        /// tenth of the way through. 2^-10 leaves 0.1% at t=1, which is close enough to
        /// arrived that the clamp at the end is invisible — and the clamp has to be
        /// there, because the curve never actually reaches 1.
        /// </summary>
        private static float EaseOutExpo(float t)
            => t >= 1f ? 1f : 1f - Mathf.Pow(2f, -10f * t);

        /// <summary>The panel's resting anchoredPosition: HomeMargin in from the left
        /// edge, vertically centred between the margins.</summary>
        private static Vector2 Home => new Vector2(HomeMargin, 0f);

        private void ApplyExpand()
        {
            if (panelRect == null) return;

            panelRect.sizeDelta = new Vector2(currentWidth, -VerticalMargin * 2f);
            panelRect.anchoredPosition = Home + panelOffset;

            // Clamped on every apply, not only when the drag ends: the panel changes
            // size under a fixed offset — the master-detail widen is 480px of growth
            // — and so does the canvas, on a resolution or window change. Either can
            // push a panel parked near the edge off screen with its header out of
            // reach.
            ClampPanel();
            panelOffset = panelRect.anchoredPosition - Home;

            // X only, from a pivot on the panel's left edge, so it grows out of that
            // edge. Y is left at 1: scaling both axes would be a zoom, which is a
            // different gesture entirely.
            //
            // Closing replays the same curve backwards, which reads as an ease-*in* —
            // it holds near full width and then collapses. That asymmetry is wanted:
            // opening announces itself, closing gets out of the way.
            float scale = EaseOutExpo(openAmount);
            panelRect.localScale = new Vector3(scale, 1f, 1f);
        }

        /// <summary>
        /// WindowDrag.Clamp for a left-anchored, vertically stretched rect: keep the
        /// whole panel at least EdgeMargin inside the canvas on both axes.
        /// </summary>
        private void ClampPanel()
        {
            if (panelRect == null || canvasRect == null) return;

            Rect area = canvasRect.rect;
            float w = currentWidth;
            float h = panelRect.rect.height;

            float minX = EdgeMargin;
            float maxX = Mathf.Max(minX, area.width - w - EdgeMargin);
            float slackY = Mathf.Max(0f, (area.height - h) * 0.5f - EdgeMargin);

            var p = panelRect.anchoredPosition;
            panelRect.anchoredPosition = new Vector2(
                Mathf.Clamp(p.x, minX, maxX),
                Mathf.Clamp(p.y, -slackY, slackY));
        }

        // ── Dragging the panel ──────────────────────────────────────────────

        /// <summary>
        /// The header was dragged. WindowDrag has already moved the rect; this
        /// records where it landed, because ApplyExpand is the single writer of the
        /// transform and would otherwise put the panel back on the next frame
        /// anything animated. ApplyExpand also does the clamp WindowDrag was told
        /// not to (see BuildPanel).
        /// </summary>
        private void OnPanelDragged()
        {
            if (panelRect == null) return;
            panelOffset = panelRect.anchoredPosition - Home;
            // A hand on the panel outranks an animation the same hand started a
            // moment ago.
            recentering = false;
            ApplyExpand();
        }

        /// <summary>The recentre button's arrow, baked pointing up. UpdateRecentre
        /// turns it; the sprite itself is cached per (shape, size, colour), so the
        /// rotation costs nothing beyond one transform write.</summary>
        private static SpriteKey RecenterIcon() => Sprites.Arrow(Theme.Foreground, 13);

        /// <summary>
        /// Put the panel back home. A glide rather than a jump, and over the same
        /// ExpandSeconds as everything else here — the point of the button is to
        /// recover a panel that has been dragged somewhere unhelpful, and a panel that
        /// teleports leaves the player to work out that it was the same one.
        /// </summary>
        private void Recenter()
        {
            if (panelOffset == Vector2.zero) return;

            // Fixed at the start, so the trip takes ExpandSeconds however far it has
            // to go. A speed read from the *current* distance each frame is an
            // exponential decay, which never actually arrives.
            recenterSpeed = Mathf.Max(panelOffset.magnitude, 1f) / ExpandSeconds;
            recentering = true;
        }

        /// <summary>
        /// Re-apply the placement when the canvas itself changes size. The offset is
        /// stored, not derived, so nothing else notices that the space it was clamped
        /// into has shrunk — and a window resize is exactly how a panel parked at the
        /// right-hand edge ends up outside the screen.
        /// </summary>
        private void UpdatePanelBounds()
        {
            if (canvasRect == null) return;

            Vector2 size = canvasRect.rect.size;
            if (size == lastCanvasSize) return;

            lastCanvasSize = size;
            ApplyExpand();
        }

        /// <summary>
        /// Show the recentre button only while the panel is away from home, and aim
        /// its arrow the way the panel would travel to get back.
        /// </summary>
        private void UpdateRecentre()
        {
            if (recenterBtn == null) return;

            // A pixel of slack. A drag that ends a hair off home is home as far as
            // anyone can see, and a button that comes back for half a pixel of drift
            // reads as a flicker rather than as an offer.
            bool away = panelOffset.sqrMagnitude > 1f;
            if (recenterBtn.E.Go.activeSelf != away) recenterBtn.E.Active(away);
            if (!away) return;

            var icon = recenterBtn.Icon;
            if (icon == null) return;

            // BM aims at the screen centre, which is where its panel lives. Ours lives
            // at the left edge, so the heading is simply back along the offset —
            // canvas and screen axes share orientation on a ScreenSpaceOverlay canvas.
            Vector2 dir = -panelOffset;

            // The sprite points up, so its zero is at 90 degrees. Applied as a local
            // rotation, which the panel's X scale shears for the quarter-second of the
            // open animation — it is exact from the moment the panel has finished
            // arriving, which is the only time the player is aiming at anything.
            float angle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg - 90f;
            icon.Rt.localRotation = Quaternion.Euler(0f, 0f, angle);
        }

        // ── Input lock ──────────────────────────────────────────────────────

        private void UpdateInputLock()
        {
            UpdateTextLock();

            bool over = PointerOverSidebar();

            // Latch a drag that began on the panel, so dragging a scrollbar off the
            // panel's edge does not hand the rest of the drag to the camera.
            if (over && Input.GetMouseButtonDown(0)) dragLatch = true;
            if (!Input.GetMouseButton(0) && !Input.GetMouseButton(1) && !Input.GetMouseButton(2))
                dragLatch = false;

            // Locked only while the pointer is actually on the navigator. Locking for
            // as long as the panel is open would take the whole game away from the
            // player over a 400px strip.
            //
            // PointerOverSidebar answers false outright while closed, since a
            // scaled-to-nothing panel still has a rect that would otherwise take a
            // lock over a sliver of screen showing nothing.
            bool want = over || dragLatch;
            if (want == lockHeld) return;

            if (want) InputLockManager.SetControlLock(LockMask, LockId);
            else InputLockManager.RemoveControlLock(LockId);
            lockHeld = want;
        }

        /// <summary>
        /// True while a text box under our canvas has focus. Read from the
        /// EventSystem rather than reported by the field, because the field can be
        /// destroyed mid-edit — a rebuild, a scene change — and a lock that depended
        /// on a destroyed object calling back would be a leaked lock. The
        /// EventSystem's selection clears itself when its GameObject dies.
        /// </summary>
        internal bool IsTyping => typing;

        private void UpdateTextLock()
        {
            typing = TextFieldFocused();
            if (typing == textLockHeld) return;

            if (typing) InputLockManager.SetControlLock(TextLockMask, TextLockId);
            else InputLockManager.RemoveControlLock(TextLockId);
            textLockHeld = typing;
        }

        private bool TextFieldFocused()
        {
            var es = EventSystem.current;
            var sel = es == null ? null : es.currentSelectedGameObject;
            if (sel == null || rootGo == null) return false;
            // activeInHierarchy, not just non-null: switching tabs deactivates the
            // host without clearing the EventSystem's selection, and a lock that
            // waited for a callback from a deactivated field would never come back.
            if (!sel.activeInHierarchy) return false;
            if (!sel.transform.IsChildOf(rootGo.transform)) return false;

            var tmp = sel.GetComponent<TMP_InputField>();
            if (tmp != null) return tmp.isFocused;

            var legacy = sel.GetComponent<InputField>();
            return legacy != null && legacy.isFocused;
        }

        private bool PointerOverSidebar()
        {
            // A window is placed by the player and is open independently of the
            // panel, so it is asked before the closed check below for the same reason
            // the toasts are: dragging one must not also swing the flight camera.
            foreach (var w in windows)
                if (w.PointerOver()) return true;

            // Toasts live in the top-right corner whether or not the panel is open,
            // so this has to be asked before the closed check below — otherwise a
            // click meant for a toast also swings the flight camera.
            if (toasts.PointerOverToast()) return true;

            // Closed is closed. RectangleContainsScreenPoint answers for a rect whether
            // or not anything is drawn, and a scaled-to-nothing panel still has one —
            // so without this the mod would take a control lock over a sliver at the
            // screen's edge with nothing visible there.
            if (!open && openAmount <= 0.001f) return false;

            // Null camera: correct for a ScreenSpaceOverlay canvas. The X scale is
            // accounted for — the rect is transformed to screen space, so mid-expand
            // the hit area matches what is actually on screen.
            Vector2 mouse = Input.mousePosition;
            return panelRect != null
                && RectTransformUtility.RectangleContainsScreenPoint(panelRect, mouse, null);
        }

        /// <summary>
        /// Drop every lock. Called from every path that stops the navigator being on
        /// screen — hidden, canvas disabled, scene change, teardown — because a
        /// control lock outlives whatever took it.
        /// </summary>
        private void ReleaseLock()
        {
            // First, and unconditionally: of the three, this is the one whose leak the
            // player cannot work around. A stranded PAUSE lock means Escape does
            // nothing for the rest of the session — no pause menu, no way out to the
            // space centre, no quit.
            if (pauseLockHeld)
            {
                InputLockManager.RemoveControlLock(PauseLockId);
                pauseLockHeld = false;
            }

            if (textLockHeld)
            {
                InputLockManager.RemoveControlLock(TextLockId);
                textLockHeld = false;
                typing = false;
            }

            if (!lockHeld) return;
            InputLockManager.RemoveControlLock(LockId);
            lockHeld = false;
            dragLatch = false;
        }

        // ── Scene / teardown ────────────────────────────────────────────────

        /// <summary>
        /// A scene load is starting. The hierarchy survives (it hangs off the
        /// DontDestroyOnLoad object) but its textures do not, so regenerate and
        /// re-bind sprites rather than rebuilding the tree.
        ///
        /// This runs on onGameSceneLoadRequested, i.e. *before* anything has actually
        /// been destroyed, so it cannot be the whole recovery — it is the tidy-up for
        /// what we are leaving (the control lock). Putting back what the load takes
        /// is UpdateAssets, which polls afterwards.
        /// </summary>
        public void OnSceneChange()
        {
            Sprites.Refresh();
            // The lock belongs to the scene we are leaving. KSP clears locks across
            // some transitions and not others; dropping ours makes that irrelevant.
            ReleaseLock();
            foreach (var w in windows) w.OnSceneChange();
            foreach (var p in panels)
            {
                p.OnSceneChanged();
                p.MarkDirty();
            }
        }

        public void Destroy()
        {
            // Before anything else: a control lock outlives the GameObject that
            // took it, and a leaked one leaves the player unable to fly.
            ReleaseLock();
            if (Current == this) Current = null;
            toasts.Clear();

            // SetVisible(false) first, so a panel holding textures gets its OnHidden
            // and hands them back — Detach alone would strand them until KSP next
            // changed scene.
            foreach (var p in panels)
            {
                p.SetVisible(false);
                p.Detach();
            }
            panels.Clear();
            active = null;

            foreach (var w in windows) w.Destroy();
            windows.Clear();

            Sprites.ClearBindings();

            if (rootGo != null) UnityEngine.Object.Destroy(rootGo);
            rootGo = null;
            canvas = null;
            built = false;
        }
    }
}
