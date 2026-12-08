using System;
using ProceduralGalaxies.Core.Map;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.UI;
using UnityEngine;
using UnityEngine.UI;

namespace ProceduralGalaxies.GalaxyMap
{
    /// <summary>
    /// The map's HUD (docs/ui/ui-design.md §7), on its own overlay canvas just under the navigator's: zoom, "Current",
    /// "Home" and "Close" bottom-right with the scale readout, a hover label at the cursor, and rings with labels on where
    /// you are, the destination and the selected star. A wider ring marks every system KSP has loaded (double pool Q9: it
    /// is not where you are, and it is why only those systems hand off to KSP's map). Built and destroyed with the map.
    /// </summary>
    internal sealed class GalaxyMapHud : IDisposable
    {
        private const int Ring = 22;
        private readonly GalaxyMapMode mode;
        private readonly GameObject root;
        private readonly Canvas canvas;
        private readonly Lbl scale, status, hover, selectedLabel, currentLabel, destinationLabel, systemLine, systemNote;
        private readonly El loadRow;
        private readonly El selectedRing, currentRing, destinationRing, hoverBox;
        /// <summary>One "loaded in KSP" marker per slot group (Q9), with the star it was last placed on and that star's position.</summary>
        private readonly El[] loadedRings;
        private readonly Vbid[] loadedFor;
        private readonly GalaxyPosition[] loadedAt;
        private const int LoadedRing = 32;
        private Vbid describedDestination;
        private Btn constellationsButton;
        private readonly El labelRoot;
        private readonly System.Collections.Generic.List<Lbl> labels = new System.Collections.Generic.List<Lbl>();
        private const int MaxLabels = 48;
        /// <summary>Vessel counts under stars with vessels (docs/double-pool-plan.md step 4b).</summary>
        private readonly System.Collections.Generic.List<Lbl> countLabels = new System.Collections.Generic.List<Lbl>();
        private const int MaxCounts = 16;
        private const int MaxIcons = 64;
        private const float IconSize = 18;
        private readonly System.Collections.Generic.List<Image> icons = new System.Collections.Generic.List<Image>();
        private El iconRoot;
        /// <summary>Black-hole markers (deep-sky plan B-3): a dark disc in a faint ring.</summary>
        internal const int MaxDarkMarkers = 48;
        private const float DarkMarkerSize = 12;
        private readonly System.Collections.Generic.List<Image> darkMarkers = new System.Collections.Generic.List<Image>();
        private El darkRoot;
        private static Sprite stockBodyIcon;
        private static bool stockIconSearched;

        /// <summary>
        /// KSP's own map icon for celestial bodies (index 6 of a map node's sprites, MapNode.GetIconIndex), taken from a live
        /// map node; null where there are none (the Space Center), and the HUD falls back to a ring.
        /// </summary>
        private static Sprite StockBodyIcon()
        {
            if (stockBodyIcon != null || stockIconSearched) return stockBodyIcon;
            stockIconSearched = true;
            var field = typeof(KSP.UI.Screens.Mapview.MapNode).GetField("iconSprites",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            foreach (KSP.UI.Screens.Mapview.MapNode node in Resources.FindObjectsOfTypeAll<KSP.UI.Screens.Mapview.MapNode>())
                if (field?.GetValue(node) is Sprite[] sprites && sprites.Length > 6 && sprites[6] != null) { stockBodyIcon = sprites[6]; break; }
            Log.Info("Galaxy map: KSP's body icon " + (stockBodyIcon != null ? "found" : "not found; rings instead"));
            return stockBodyIcon;
        }

        private void PlaceIcons(MapCameraSnapshot cam, System.Collections.Generic.List<(GalaxyPosition at, Color color)> list, float k)
        {
            if (iconRoot == null)
            {
                iconRoot = UIF.Node(new El(root), "Icons").IgnoreLayout().Raycast(false);
                iconRoot.Rt.anchorMin = iconRoot.Rt.anchorMax = iconRoot.Rt.pivot = Vector2.zero;
                iconRoot.Rt.SetAsFirstSibling();
            }
            int used = 0;
            foreach (var (at, color) in list)
            {
                if (used >= MaxIcons) break;
                if (!cam.Project(at, out double x, out double y, out _) || x < -20 || y < -20 || x > cam.ScreenWidthPx + 20 || y > cam.ScreenHeightPx + 20) continue;
                if (used == icons.Count)
                {
                    El e = UIF.Node(iconRoot, "Icon").IgnoreLayout().Raycast(false);
                    e.Rt.anchorMin = e.Rt.anchorMax = Vector2.zero;
                    e.Rt.pivot = new Vector2(0.5f, 0.5f);
                    e.Rt.sizeDelta = new Vector2(IconSize, IconSize);
                    Image img = e.Go.AddComponent<Image>();
                    img.raycastTarget = false;
                    Sprite s = StockBodyIcon();
                    if (s != null) img.sprite = s;
                    else Sprites.Bind(img, Sprites.Circle(new Color(0, 0, 0, 0), (int)IconSize, Color.white));
                    icons.Add(img);
                }
                Image icon = icons[used++];
                icon.color = color;
                icon.rectTransform.anchoredPosition = new Vector2((float)(x / k), (float)(y / k));
                if (!icon.gameObject.activeSelf) icon.gameObject.SetActive(true);
            }
            for (int i = used; i < icons.Count; i++) if (icons[i].gameObject.activeSelf) icons[i].gameObject.SetActive(false);
        }

        /// <summary>
        /// Black holes at their projected positions: a dark disc in a faint violet ring, so the ring reads as something
        /// that is there but gives no light; the rest of the pool hides. Under the other icons and labels.
        /// </summary>
        // UI-VERIFY: 12 px dark disc with a faint ring reads as "dark object here" over the star field and the bright core.
        private void PlaceDarkMarkers(System.Collections.Generic.List<MapDarkMarker> list, float k)
        {
            if (darkRoot == null)
            {
                darkRoot = UIF.Node(new El(root), "BlackHoles").IgnoreLayout().Raycast(false);
                darkRoot.Rt.anchorMin = darkRoot.Rt.anchorMax = darkRoot.Rt.pivot = Vector2.zero;
                darkRoot.Rt.SetAsFirstSibling();
            }
            int used = 0;
            if (list != null)
                foreach (MapDarkMarker m in list)
                {
                    if (used >= MaxDarkMarkers) break;
                    if (used == darkMarkers.Count)
                    {
                        El e = UIF.Node(darkRoot, "BlackHole").IgnoreLayout().Raycast(false);
                        e.Rt.anchorMin = e.Rt.anchorMax = Vector2.zero;
                        e.Rt.pivot = new Vector2(0.5f, 0.5f);
                        e.Rt.sizeDelta = new Vector2(DarkMarkerSize, DarkMarkerSize);
                        Image img = e.Go.AddComponent<Image>();
                        img.raycastTarget = false;
                        Sprites.Bind(img, Sprites.Circle(new Color(0.01f, 0.01f, 0.02f, 0.92f), (int)DarkMarkerSize, new Color(0.62f, 0.52f, 0.78f, 0.85f), 1));
                        darkMarkers.Add(img);
                    }
                    Image marker = darkMarkers[used++];
                    marker.rectTransform.anchoredPosition = new Vector2((float)(m.XPx / k), (float)(m.YPx / k));
                    if (!marker.gameObject.activeSelf) marker.gameObject.SetActive(true);
                }
            for (int i = used; i < darkMarkers.Count; i++) if (darkMarkers[i].gameObject.activeSelf) darkMarkers[i].gameObject.SetActive(false);
        }

        /// <summary>Dev: how many black-hole markers are on screen.</summary>
        internal int DarkMarkersShown()
        {
            int n = 0;
            foreach (Image i in darkMarkers) if (i.gameObject.activeSelf) n++;
            return n;
        }

        private void SyncToggles()
        {
            if (constellationsButton == null) return;
            constellationsButton.Label.Text = mode.ShowConstellations ? "Constellations on" : "Constellations off";
        }

        /// <summary>Labels at projected positions (system bodies, constellations, regions); the rest of the pool hides.</summary>
        private void PlaceLabels(MapCameraSnapshot cam, System.Collections.Generic.List<(string text, GalaxyPosition at, Color color)> list, float k) =>
            PlacePool(cam, list, k, labels, MaxLabels, 0);

        /// <summary>
        /// Labels from <paramref name="pool"/> at projected positions, <paramref name="dy"/> canvas units above (below when
        /// negative) the point; the rest of the pool hides.
        /// </summary>
        private void PlacePool(MapCameraSnapshot cam, System.Collections.Generic.List<(string text, GalaxyPosition at, Color color)> list, float k,
            System.Collections.Generic.List<Lbl> pool, int max, float dy)
        {
            int used = 0;
            foreach (var (text, at, color) in list)
            {
                if (used >= max) break;
                if (!cam.Project(at, out double x, out double y, out _) || x < 0 || y < 0 || x > cam.ScreenWidthPx || y > cam.ScreenHeightPx) continue;
                if (used == pool.Count)
                {
                    Lbl l = UIF.Label(labelRoot, "", Theme.FontXs);
                    l.E.IgnoreLayout();
                    l.E.Rt.anchorMin = l.E.Rt.anchorMax = Vector2.zero;
                    l.E.Rt.pivot = new Vector2(0, 0.5f);
                    l.E.Rt.sizeDelta = new Vector2(260, 18);
                    // A dark outline keeps names readable over the bright core and the arms.
                    var tmp = l.E.Go.GetComponent<TMPro.TextMeshProUGUI>();
                    if (tmp != null)
                    {
                        tmp.outlineWidth = 0.25f;
                        tmp.outlineColor = new Color32(0, 0, 0, 220);
                    }
                    pool.Add(l);
                }
                Lbl lbl = pool[used++];
                if (lbl.Text != text) lbl.Text = text;
                lbl.Color(color);
                lbl.E.Rt.anchoredPosition = new Vector2((float)(x / k) + 6, (float)(y / k) + dy);
                if (!lbl.E.Go.activeSelf) lbl.E.Go.SetActive(true);
            }
            for (int i = used; i < pool.Count; i++) if (pool[i].E.Go.activeSelf) pool[i].E.Go.SetActive(false);
        }
        private Vbid describedSelection;
        private Vbid describedHover;

        public GalaxyMapHud(GalaxyMapMode mode)
        {
            this.mode = mode;
            root = new GameObject("PG_GalaxyMapHud", typeof(RectTransform)) { layer = 5 };
            UnityEngine.Object.DontDestroyOnLoad(root);
            canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 99; // just under the navigator (100)
            canvas.additionalShaderChannels = AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.Normal |
                                              AdditionalCanvasShaderChannels.Tangent;
            var scaler = root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 1f;
            root.AddComponent<GraphicRaycaster>();
            El top = new El(root);

            // Markers first, so the panel draws over them. The loaded-in-KSP rings first of all: wider, around the others.
            // UI-VERIFY: a 32 px ring around the 22 px "you are here" ring reads as two marks, with its label below.
            int groups = Pool.PoolRegistry.GroupCount;
            loadedRings = new El[groups];
            loadedFor = new Vbid[groups];
            loadedAt = new GalaxyPosition[groups];
            Color loadedColor = Theme.Alpha(Theme.Status("info"), 0.85f);
            for (int g = 0; g < groups; g++)
            {
                El ring = UIF.Node(top, "Loaded " + g).Dot(new Color(0, 0, 0, 0), LoadedRing, loadedColor).Raycast(false);
                ring.IgnoreLayout();
                ring.Rt.sizeDelta = new Vector2(LoadedRing, LoadedRing);
                Pin(ring.Rt, new Vector2(0.5f, 0.5f));
                Lbl l = UIF.Label(ring, "Loaded in KSP", Theme.FontXs, loadedColor);
                l.E.IgnoreLayout();
                RectTransform rt = l.E.Rt;
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0);
                rt.pivot = new Vector2(0.5f, 1);
                rt.anchoredPosition = new Vector2(0, -2);
                rt.sizeDelta = new Vector2(120, 16);
                l.Align(TextAlign.Center);
                ring.Go.SetActive(false);
                loadedRings[g] = ring;
            }
            currentRing = Marker(top, "Current", Theme.Primary);
            currentLabel = MarkerLabel(currentRing, Theme.Primary);
            destinationRing = Marker(top, "Destination", GalaxyMapScene.RouteColor);
            destinationLabel = MarkerLabel(destinationRing, GalaxyMapScene.RouteColor);
            selectedRing = Marker(top, "Selected", Theme.Foreground);
            selectedLabel = MarkerLabel(selectedRing, Theme.Foreground);

            hoverBox = UIF.Node(top, "Hover").Bg(Theme.Alpha(Theme.Card, 0.9f), Theme.Radius, Theme.Border).Pad(8, 8, 4, 4).Row(0).Fit(true, true).Raycast(false);
            Pin(hoverBox.Rt, new Vector2(0, 0));
            hover = UIF.Label(hoverBox, "", Theme.FontSm);

            // Bottom-right panel, clear of the stock app launcher.
            El panel = UIF.Card(top, "Panel").Pad(10, 10, 8, 8).Column(6).Fit(true, true);
            RectTransform prt = panel.Rt;
            prt.anchorMin = prt.anchorMax = prt.pivot = new Vector2(1, 0);
            prt.anchoredPosition = new Vector2(-16, 64);
            El row = UIF.Box(panel, "Buttons").Row(6).Fit(true, true);
            UIF.Button(row, "Zoom out", () => mode.ZoomStep(-3)).E.W(84);
            UIF.Button(row, "Zoom in", () => mode.ZoomStep(3)).E.W(74);
            UIF.Button(row, "Current", mode.FlyCurrent).E.W(74);
            UIF.Button(row, "Home", mode.FlyHome).E.W(62);
            UIF.Button(row, "Close", () => mode.Close(true), BtnStyle.Primary).E.W(64);
            El row2 = UIF.Box(panel, "Toggles").Row(6).Fit(true, true);
            constellationsButton = UIF.Button(row2, "Constellations off", () => { mode.ShowConstellations = !mode.ShowConstellations; SyncToggles(); },
                BtnStyle.Ghost);
            constellationsButton.E.W(140);
            SyncToggles();
            labelRoot = UIF.Node(top, "Labels").IgnoreLayout().Raycast(false);
            labelRoot.Rt.anchorMin = labelRoot.Rt.anchorMax = labelRoot.Rt.pivot = Vector2.zero;
            labelRoot.Rt.SetAsFirstSibling();
            systemLine = UIF.Label(panel, "", Theme.FontSm);
            // Wrapped at the buttons' width: "Loading it replaces X; its N vessels will be parked." is longer than one row.
            // UI-VERIFY: the note wraps inside the panel and the panel keeps its width.
            systemNote = UIF.Muted(panel, "").Wrap();
            systemNote.E.W(380);
            // A system KSP can load now: one button (a double-click on its star does the same, step 7c).
            loadRow = UIF.Box(panel, "Load").Row(6).Fit(true, true);
            UIF.Button(loadRow, "Load into KSP", mode.LoadShown, BtnStyle.Primary).E.W(130);
            loadRow.Go.SetActive(false);
            // Nothing is asked before a load (owner, 2026-12-06): the note says what it would replace, a notice what it did.
            scale = UIF.Label(panel, "", Theme.FontSm);
            status = UIF.Muted(panel, "");
        }

        private static El Marker(El parent, string name, Color color)
        {
            El e = UIF.Node(parent, name).Dot(new Color(0, 0, 0, 0), Ring, color).Raycast(false);
            e.IgnoreLayout();
            e.Rt.sizeDelta = new Vector2(Ring, Ring);
            Pin(e.Rt, new Vector2(0.5f, 0.5f));
            e.Go.SetActive(false);
            return e;
        }

        private static Lbl MarkerLabel(El ring, Color color)
        {
            Lbl l = UIF.Label(ring, "", Theme.FontSm, color);
            l.E.IgnoreLayout();
            RectTransform rt = l.E.Rt;
            rt.anchorMin = rt.anchorMax = new Vector2(1, 0.5f);
            rt.pivot = new Vector2(0, 0.5f);
            rt.anchoredPosition = new Vector2(6, 0);
            rt.sizeDelta = new Vector2(400, 22);
            return l;
        }

        private static void Pin(RectTransform rt, Vector2 pivot)
        {
            rt.anchorMin = rt.anchorMax = Vector2.zero;
            rt.pivot = pivot;
        }

        /// <summary>Text that changes at most a few times a second.</summary>
        public void Tick()
        {
            GalaxyMapCamera v = mode.View;
            scale.Text = Fmt(v.ViewWidthLy) + " across";
            string line = mode.SystemLine();
            systemLine.Text = line ?? "";
            if (systemLine.E.Go.activeSelf != (line != null)) systemLine.E.Go.SetActive(line != null);
            bool loadable = mode.LoadableShown() != null;
            if (loadRow.Go.activeSelf != loadable) loadRow.Go.SetActive(loadable);
            string note = mode.SystemNote();
            systemNote.Text = note ?? "";
            if (systemNote.E.Go.activeSelf != (note != null)) systemNote.E.Go.SetActive(note != null);
            SyncToggles();
            FrameMessage f = mode.LastFrame;
            string s = mode.WorkerBusy ? "Loading" : "";
            if (mode.Scene.StarCount > 0) s += (s.Length > 0 ? " · " : "") + mode.Scene.StarCount.ToString("N0") + " stars";
            if (!mode.Scene.ImageReady) s = "Drawing the galaxy";
            status.Text = s;

            MapStarPick h = mode.Hovered;
            if (h.Found)
            {
                if (!h.Id.Equals(describedHover))
                {
                    var d = mode.Describe(h.Id);
                    hover.Text = d.Name + "  " + d.Class + "  " + Fmt(d.DistanceLy) + " away";
                    describedHover = h.Id;
                }
            }
            else describedHover = null;
            hoverBox.Go.SetActive(h.Found);

            if (!Equals(Navigation.Destination, describedDestination))
            {
                describedDestination = Navigation.Destination;
                destinationLabel.Text = describedDestination != null ? mode.Describe(describedDestination).Name + " (destination)" : "";
            }
            if (!Equals(mode.Selected, describedSelection))
            {
                describedSelection = mode.Selected;
                // A black hole draws no light: say what is there, so the ring does not look like a missing star.
                var sd = mode.Selected != null ? mode.Describe(mode.Selected) : null;
                selectedLabel.Text = sd == null ? "" : sd.Remnant != null ? sd.Name + " (" + sd.Remnant + ")" : sd.Name;
            }
        }

        /// <summary>Moves the markers and the hover label to their screen positions (after the camera moved).</summary>
        public void Place(MapCameraSnapshot cam, System.Collections.Generic.List<(string text, GalaxyPosition at, Color color)> labelList,
            System.Collections.Generic.List<(GalaxyPosition at, Color color)> iconList,
            System.Collections.Generic.List<(string text, GalaxyPosition at, Color color)> countList = null,
            System.Collections.Generic.List<MapDarkMarker> darkList = null)
        {
            float k = canvas.scaleFactor > 0 ? canvas.scaleFactor : 1;
            PlaceDarkMarkers(darkList, k);
            PlaceIcons(cam, iconList, k);
            PlaceLabels(cam, labelList, k);
            // UI-VERIFY: a vessel count sits just under its star, clear of the ring labels beside it.
            if (countList != null) PlacePool(cam, countList, k, countLabels, MaxCounts, -16);
            if (hoverBox.Go.activeSelf)
            {
                Vector2 m = Input.mousePosition;
                hoverBox.Rt.anchoredPosition = new Vector2(m.x / k + 14, m.y / k - 34);
            }

            // Where you are (double pool step 3): the vessel's system in flight, the map target's in the Tracking Station.
            GalaxyPosition? current = mode.HerePosition();
            PlaceRing(cam, currentRing, current, k);
            if (currentRing.Go.activeSelf)
            {
                Vbid id = Pool.WhereYouAre.System();
                string text = id == null || Core.Sky.HomeSystem.IsHome(id) ? "Kerbol (you are here)" : mode.Describe(id).Name + " (you are here)";
                if (currentLabel.Text != text) currentLabel.Text = text;
            }

            // Every system a slot group shows (Q9).
            GalaxyScenario sc = GalaxyScenario.Instance;
            for (int g = 0; g < loadedRings.Length; g++)
            {
                Vbid shown = sc != null ? sc.SystemIn(g) : null;
                if (shown != null && !shown.Equals(loadedFor[g]))
                {
                    loadedFor[g] = shown;
                    loadedAt[g] = mode.PositionOf(shown);
                }
                PlaceRing(cam, loadedRings[g], shown != null ? loadedAt[g] : (GalaxyPosition?)null, k);
            }

            GalaxyPosition? destination = null;
            if (Navigation.Destination != null) destination = mode.Describe(Navigation.Destination).Position;
            PlaceRing(cam, destinationRing, destination, k);

            GalaxyPosition? selected = null;
            if (mode.Selected != null) selected = mode.Describe(mode.Selected).Position;
            PlaceRing(cam, selectedRing, selected, k);
        }

        /// <summary>Dev: the systems whose "loaded in KSP" marker is on screen now.</summary>
        internal System.Collections.Generic.List<string> LoadedMarkersShown()
        {
            var list = new System.Collections.Generic.List<string>();
            for (int g = 0; g < loadedRings.Length; g++)
                if (loadedRings[g].Go.activeSelf && loadedFor[g] != null) list.Add(loadedFor[g].ToString());
            return list;
        }

        private static void PlaceRing(MapCameraSnapshot cam, El ring, GalaxyPosition? at, float k)
        {
            bool show = at != null && cam.Project(at.Value, out double x, out double y, out _) &&
                        x > -50 && y > -50 && x < cam.ScreenWidthPx + 50 && y < cam.ScreenHeightPx + 50;
            if (ring.Go.activeSelf != show) ring.Go.SetActive(show);
            if (!show) return;
            cam.Project(at.Value, out double px, out double py, out _);
            ring.Rt.anchoredPosition = new Vector2((float)(px / k), (float)(py / k));
        }

        /// <summary>Distances: "84,000 km", "2.6 AU", "0.42 ly", "18.3 ly", "1,240 ly", "26,900 ly".</summary>
        internal static string Fmt(double ly)
        {
            const double AuPerLy = 63241.077, KmPerLy = 9.4607304725808e12;
            if (ly * AuPerLy < 0.01) return (Math.Round(ly * KmPerLy / 1000) * 1000).ToString("N0") + " km";
            if (ly < 0.05) return (ly * AuPerLy).ToString(ly * AuPerLy < 10 ? "0.00" : "N0") + " AU";
            if (ly < 1) return ly.ToString("0.00") + " ly";
            if (ly < 100) return ly.ToString("0.0") + " ly";
            if (ly < 10000) return Math.Round(ly).ToString("N0") + " ly";
            return (Math.Round(ly / 100) * 100).ToString("N0") + " ly";
        }

        public void Dispose()
        {
            if (root != null) UnityEngine.Object.Destroy(root);
        }
    }
}
