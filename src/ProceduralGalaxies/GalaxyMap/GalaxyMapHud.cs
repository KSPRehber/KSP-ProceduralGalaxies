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
    /// "Home" and "Close" bottom-right with the scale readout, a hover label at the cursor, and rings with labels on the
    /// current system and the selected star. Built and destroyed with the map.
    /// </summary>
    internal sealed class GalaxyMapHud : IDisposable
    {
        private const int Ring = 22;
        private readonly GalaxyMapMode mode;
        private readonly GameObject root;
        private readonly Canvas canvas;
        private readonly Lbl scale, status, hover, selectedLabel, currentLabel;
        private readonly El selectedRing, currentRing, hoverBox;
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

            // Markers first, so the panel draws over them.
            currentRing = Marker(top, "Current", Theme.Primary);
            currentLabel = MarkerLabel(currentRing, Theme.Primary);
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

            if (!Equals(mode.Selected, describedSelection))
            {
                describedSelection = mode.Selected;
                selectedLabel.Text = mode.Selected != null ? mode.Describe(mode.Selected).Name : "";
            }
        }

        /// <summary>Moves the markers and the hover label to their screen positions (after the camera moved).</summary>
        public void Place(MapCameraSnapshot cam)
        {
            float k = canvas.scaleFactor > 0 ? canvas.scaleFactor : 1;
            if (hoverBox.Go.activeSelf)
            {
                Vector2 m = Input.mousePosition;
                hoverBox.Rt.anchoredPosition = new Vector2(m.x / k + 14, m.y / k - 34);
            }

            GalaxyPosition? current = mode.CurrentSystemPosition();
            PlaceRing(cam, currentRing, current, k);
            if (current != null && currentRing.Go.activeSelf)
            {
                GalaxyScenario sc = GalaxyScenario.Instance;
                Vbid id = sc?.CurrentSystem;
                currentLabel.Text = id == null || Core.Sky.HomeSystem.IsHome(id) ? "Kerbol (current)" : mode.Describe(id).Name + " (current)";
            }

            GalaxyPosition? selected = null;
            if (mode.Selected != null) selected = mode.Describe(mode.Selected).Position;
            PlaceRing(cam, selectedRing, selected, k);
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

        /// <summary>Distances: "0.42 ly", "18.3 ly", "1 240 ly", "26 900 ly".</summary>
        internal static string Fmt(double ly)
        {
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
