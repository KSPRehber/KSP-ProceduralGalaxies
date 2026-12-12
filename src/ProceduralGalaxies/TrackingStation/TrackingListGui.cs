using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Tracking;
using ProceduralGalaxies.UI;
using UnityEngine;
using UnityEngine.UI;

namespace ProceduralGalaxies.TrackingStation
{
    /// <summary>
    /// Drawing of <see cref="TrackingList"/> (IMGUI in KSP's skin, ui-design's Tracking Station exception). Only the rows in
    /// view are drawn; every string drawn is built when the model is rebuilt (on events, at most once a second) or when the
    /// selection changes, never in OnGUI. Content is scaled by KSP's UI scale through GUI.matrix; the rect is stock's list's.
    /// </summary>
    internal sealed partial class TrackingList
    {
        private enum Picker
        {
            None,
            Star,
            Body,
        }

        private const float Pad = 4, LineH = 22, Gap = 3, LabelW = 92, ScrollBarW = 14, Indent = 6;
        private const int MaxOptionsShown = 10;

        // Geometry in GUI pixels (top-left origin), for the input lock.
        private Rect listPx, boxPx, overlayPx;
        private bool listValid, boxShown;
        private readonly Vector3[] corners = new Vector3[4];
        private Canvas sideCanvas;

        private float scroll, overlayScroll;
        private bool scrollToSelection;
        private Picker openPicker = Picker.None;

        // Per row, built with the view.
        private float[] rowTop = new float[0];
        private string[] rowCount = new string[0];
        private float[] tagWidth = new float[0];
        private float contentHeight;
        private int selectedRow = -1;
        private string starPickerText = "All stars", bodyPickerText = "All planets and moons", emptyText = "";
        private string infoName, infoStatus, infoNote;

        /// <summary>The note under the list (what Fly does for a parked selection), for the dev routes.</summary>
        internal string InfoNoteForDev => infoNote;
        private readonly GUIContent measure = new GUIContent();

        // The "Systems in KSP" box: Kerbol and the loaded generated systems.
        private readonly List<string> boxNames = new List<string>();
        private readonly List<CelestialBody> boxBodies = new List<CelestialBody>();

        private static readonly Color HomeDot = GalaxyPalette.ClassG, LoadedDot = new Color(0.45f, 0.85f, 0.4f), ParkedDot = new Color(0.6f, 0.6f, 0.6f);
        private static readonly Color Dim = new Color(1, 1, 1, 0.55f);

        private static float UiScale() => Mathf.Clamp(GameSettings.UI_SCALE, 0.5f, 3f);

        // ------------------------------------------------------------------ model → rows

        private void RebuildView()
        {
            viewDirty = false;
            double now = Planetarium.GetUniversalTime();
            double day = KSPUtil.dateTimeFormatter != null ? KSPUtil.dateTimeFormatter.Day : 6 * 3600;
            double year = KSPUtil.dateTimeFormatter != null ? KSPUtil.dateTimeFormatter.Year : 426 * 6 * 3600;
            view = TrackingTree.Build(source.Stars, source.Bodies, source.Vessels, filter, now, day, year);

            // A picked star or body that has no vessel any more goes back to "all".
            if (filter.StarKey != null && Find(view.StarOptions, filter.StarKey) == null) { filter = filter.WithStar(null); RebuildView(); return; }
            if (filter.BodyKey != null && Find(view.BodyOptions, filter.BodyKey) == null) { filter = filter.WithBody(null); RebuildView(); return; }

            int n = view.Rows.Count;
            if (rowTop.Length != n)
            {
                rowTop = new float[n];
                rowCount = new string[n];
                tagWidth = new float[n];
            }
            float y = 0;
            selectedRow = -1;
            for (int i = 0; i < n; i++)
            {
                TrackingRow r = view.Rows[i];
                rowTop[i] = y;
                y += Height(r);
                rowCount[i] = r.Kind == TrackingRowKind.Vessel ? null : r.Count.ToString(CultureInfo.InvariantCulture);
                tagWidth[i] = -1; // measured on first draw
                if (r.Kind == TrackingRowKind.Vessel && selectedKey != null && r.Vessel.Key == selectedKey) selectedRow = i;
            }
            contentHeight = y;

            starPickerText = filter.StarKey != null ? Find(view.StarOptions, filter.StarKey)?.Label ?? "?" : "All stars";
            bodyPickerText = filter.BodyKey != null ? Find(view.BodyOptions, filter.BodyKey)?.Label ?? "?" : "All planets and moons";
            emptyText = view.TotalVessels == 0 ? "No vessels." : "No vessels match these filters.";
            BuildInfo();
        }

        private static TrackingOption Find(IReadOnlyList<TrackingOption> options, string key)
        {
            foreach (TrackingOption o in options)
                if (o.Key == key) return o;
            return null;
        }

        private float Height(TrackingRow r) =>
            r.Kind == TrackingRowKind.Star ? TrackingSkin.StarBarHeight : r.Kind == TrackingRowKind.Body ? TrackingSkin.BodyLabelHeight : skin.RowHeight;

        /// <summary>The lines under the list: the selected vessel's name and status, and for a parked one what Fly does.</summary>
        private void BuildInfo()
        {
            infoName = infoStatus = infoNote = null;
            TrackedVessel sel = null;
            if (selectedKey != null)
                foreach (TrackedVessel v in source.Vessels)
                    if (v.Key == selectedKey) { sel = v; break; }
            if (sel == null) return;
            infoName = sel.Name;
            infoStatus = sel.Status;
            if (flyStage != 0) infoNote = "Loading " + flySystem + " into KSP";
            else if (sel.Parked && sel.Tag is ParkedVessel p)
            {
                if (LoadedSystems.Find(p.System) != null) infoNote = "Its body is not in KSP, so it stays parked.";
                else
                {
                    Leaving(p.System, out string leaving, out int count, out Vbid goes);
                    infoNote = TrackingText.FlyNote(source.SystemName(p.System), leaving, count);
                    // Flying plan FD8: ships flying to the system that would leave are named (a warning, not a refusal).
                    string kept = goes != null ? Flight.FlightRecords.KeptWarning(goes) : null;
                    if (kept != null) infoNote += " " + kept;
                }
            }
        }

        private void RefreshSystemsBox()
        {
            boxNames.Clear();
            boxBodies.Clear();
            if (Planetarium.fetch != null && Planetarium.fetch.Sun != null)
            {
                boxNames.Add(TrackingSource.HomeName());
                boxBodies.Add(Planetarium.fetch.Sun);
            }
            foreach (LoadedSystem s in LoadedSystems.All())
            {
                boxNames.Add(s.Name);
                boxBodies.Add(s.Body);
            }
        }

        // ------------------------------------------------------------------ geometry

        /// <summary>Stock's list rect on screen, in GUI pixels (top-left origin).</summary>
        private void UpdateRect()
        {
            listValid = false;
            ScrollRect sr = StockTracking.SideBar(st);
            if (sr == null) return;
            var rt = (RectTransform)sr.transform;
            rt.GetWorldCorners(corners);
            if (sideCanvas == null) sideCanvas = sr.GetComponentInParent<Canvas>();
            Canvas canvas = sideCanvas != null ? sideCanvas.rootCanvas : null;
            Camera cam = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            Vector2 bl = RectTransformUtility.WorldToScreenPoint(cam, corners[0]);
            Vector2 tr = RectTransformUtility.WorldToScreenPoint(cam, corners[2]);
            // UI-VERIFY: our list fills the scroll view's whole rect (stock's rows and scrollbar area), under the "Tracked
            // Objects" tab and above Fly / Recover / Terminate.
            listPx = Rect.MinMaxRect(bl.x, Screen.height - tr.y, tr.x, Screen.height - bl.y);
            listValid = listPx.width > 40 && listPx.height > 80;
        }

        // ------------------------------------------------------------------ drawing

        private void OnGUI()
        {
            if (!Shown || skin == null || view == null || !listValid) return;
            float scale = UiScale();
            Matrix4x4 oldMatrix = GUI.matrix;
            GUISkin oldSkin = GUI.skin;
            Color oldColor = GUI.color;
            GUI.skin = skin.Skin;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
            try
            {
                var list = new Rect(listPx.x / scale, listPx.y / scale, listPx.width / scale, listPx.height / scale);
                if (!CoveredByNavigator()) DrawList(list, scale);
                DrawSystemsBox(scale);
            }
            catch (Exception e)
            {
                Log.Error("Tracking Station list: drawing failed; stock's list is back for this scene: " + e);
                broken = true; // stock's list comes back rather than a broken one staying up
                SetActive(false);
            }
            finally
            {
                GUI.matrix = oldMatrix;
                GUI.skin = oldSkin;
                GUI.color = oldColor;
            }
        }

        /// <summary>
        /// True while the Galaxy Navigator's panel overlaps our list: IMGUI draws over every canvas, so the list would show
        /// through the panel. Stock's list was covered by the panel; ours steps aside the same way (the Systems in KSP box,
        /// on the other side, stays).
        /// </summary>
        internal bool CoveredByNavigator()
        {
            Rect? panel = NavigatorController.PanelGuiRect();
            return panel.HasValue && panel.Value.Overlaps(listPx);
        }

        private void DrawList(Rect r, float scale)
        {
            Event e = Event.current;
            bool busy = flyStage != 0;

            // Header: Star, Planet or moon, scope.
            float x = r.x + Pad, w = r.width - 2 * Pad, y = r.y + Pad;
            var starPick = new Rect(x + LabelW, y, w - LabelW, LineH);
            var bodyPick = new Rect(x + LabelW, y + LineH + Gap, w - LabelW, LineH);
            float scopeY = y + 2 * (LineH + Gap);
            float headerBottom = scopeY + LineH + Pad;

            // The open picker's choices overlap the rows: take its clicks first (rows are drawn before it).
            Rect overlay = default;
            IReadOnlyList<TrackingOption> options = null;
            if (openPicker != Picker.None)
            {
                options = openPicker == Picker.Star ? view.StarOptions : view.BodyOptions;
                Rect anchor = openPicker == Picker.Star ? starPick : bodyPick;
                int shownCount = Mathf.Min(options.Count + 1, MaxOptionsShown);
                overlay = new Rect(anchor.x, anchor.yMax + 1, anchor.width, shownCount * LineH);
                overlayPx = new Rect(overlay.x * scale, overlay.y * scale, overlay.width * scale, overlay.height * scale);
                if (e.type == EventType.MouseDown && !overlay.Contains(e.mousePosition) && !starPick.Contains(e.mousePosition) &&
                    !bodyPick.Contains(e.mousePosition))
                {
                    openPicker = Picker.None; // a click elsewhere closes it, and is used up when it lands on the list
                    if (r.Contains(e.mousePosition)) e.Use();
                    options = null;
                }
            }

            // The choices are drawn last, on top; until then, mouse events over them are hidden from the controls under them.
            EventType real = e.type;
            bool hideMouse = options != null && overlay.Contains(e.mousePosition) && (e.isMouse || e.type == EventType.ScrollWheel);
            if (hideMouse) e.type = EventType.Ignore;

            GUI.Label(new Rect(x, y, LabelW, LineH), "Star", skin.HeaderLabel);
            if (GUI.Button(starPick, starPickerText, skin.Picker) && !busy) Toggle(Picker.Star);
            GUI.Label(new Rect(x, y + LineH + Gap, LabelW, LineH), "Planet or moon", skin.HeaderLabel);
            if (GUI.Button(bodyPick, bodyPickerText, skin.Picker) && !busy) Toggle(Picker.Body);
            float sw = (w - 2 * Gap) / 3;
            ScopeButton(new Rect(x, scopeY, sw, LineH), "All", TrackingScope.All);
            ScopeButton(new Rect(x + sw + Gap, scopeY, sw, LineH), "In KSP", TrackingScope.InKsp);
            ScopeButton(new Rect(x + 2 * (sw + Gap), scopeY, sw, LineH), "Parked", TrackingScope.Parked);

            // Info under the list.
            float infoH = 0;
            if (infoName != null) infoH = 2 * Pad + 18 + 16 + (infoNote != null ? 30 : 0);
            var area = new Rect(r.x, headerBottom, r.width, Mathf.Max(0, r.yMax - headerBottom - infoH));
            DrawRows(area, e, options != null && overlay.Contains(e.mousePosition) || busy);
            if (infoName != null) DrawInfo(new Rect(r.x + Pad, area.yMax + Pad, r.width - 2 * Pad, infoH - 2 * Pad));

            if (hideMouse) e.type = real;
            if (options != null) DrawOptions(overlay, options, e);
        }

        private void Toggle(Picker p)
        {
            openPicker = openPicker == p ? Picker.None : p;
            overlayScroll = 0;
        }

        private void ScopeButton(Rect at, string text, TrackingScope scope)
        {
            bool on = filter.Scope == scope;
            if (GUI.Button(at, text, on ? skin.ScopeOn : skin.Scope) && !on && flyStage == 0) SetFilter(filter.WithScope(scope));
        }

        private void DrawRows(Rect area, Event e, bool inputBlocked)
        {
            float viewH = area.height;
            if (viewH <= 0) return;
            float maxScroll = Mathf.Max(0, contentHeight - viewH);
            bool bar = contentHeight > viewH;
            float rowW = area.width - (bar ? ScrollBarW : 0);

            if (e.type == EventType.ScrollWheel && area.Contains(e.mousePosition) && openPicker == Picker.None)
            {
                scroll += e.delta.y * 20; // UI-VERIFY: 20 px per wheel step, about half a row
                e.Use();
            }
            if (scrollToSelection && selectedRow >= 0)
            {
                float top = rowTop[selectedRow], bottom = top + skin.RowHeight;
                if (top < scroll) scroll = top;
                else if (bottom > scroll + viewH) scroll = bottom - viewH;
                scrollToSelection = false;
            }
            scroll = Mathf.Clamp(scroll, 0, maxScroll);

            if (view.Rows.Count == 0)
            {
                GUI.Label(new Rect(area.x + Pad + Indent, area.y + Pad, area.width - 2 * Pad - Indent, 40), emptyText, skin.Empty);
                return;
            }

            GUI.BeginGroup(area);
            int first = FirstVisible(scroll);
            Vector2 mouse = e.mousePosition;
            for (int i = first; i < view.Rows.Count && rowTop[i] - scroll < viewH; i++)
            {
                TrackingRow row = view.Rows[i];
                var at = new Rect(0, rowTop[i] - scroll, rowW, Height(row));
                switch (row.Kind)
                {
                    case TrackingRowKind.Star: DrawStar(at, row, i); break;
                    case TrackingRowKind.Body: DrawBody(at, row, i); break;
                    default:
                        DrawVessel(at, row, i, !inputBlocked && at.Contains(mouse));
                        if (!inputBlocked && e.type == EventType.MouseDown && e.button == 0 && at.Contains(mouse))
                        {
                            Click(row, e.clickCount);
                            e.Use();
                        }
                        break;
                }
            }
            GUI.EndGroup();
            if (bar)
                scroll = GUI.VerticalScrollbar(new Rect(area.xMax - ScrollBarW, area.y, ScrollBarW, viewH), scroll, viewH, 0, contentHeight);
        }

        private int FirstVisible(float y)
        {
            int lo = 0, hi = rowTop.Length - 1, best = 0;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (rowTop[mid] <= y)
                {
                    best = mid;
                    lo = mid + 1;
                }
                else hi = mid - 1;
            }
            return best;
        }

        private void DrawStar(Rect at, TrackingRow row, int i)
        {
            GUI.Box(at, GUIContent.none, skin.StarBar);
            Color dot = row.Star.Place == StarPlace.Home ? HomeDot : row.Star.Place == StarPlace.Loaded ? LoadedDot : ParkedDot;
            Color old = GUI.color;
            GUI.color = old * dot;
            GUI.DrawTexture(new Rect(at.x + 6, at.y + (at.height - 10) / 2, 10, 10), skin.Dot);
            GUI.color = old;
            if (tagWidth[i] < 0)
            {
                measure.text = row.Detail;
                tagWidth[i] = skin.StarTag.CalcSize(measure).x;
            }
            float tagW = Mathf.Min(tagWidth[i], at.width * 0.6f);
            float nameX = at.x + 22;
            GUI.Label(new Rect(nameX, at.y, at.xMax - 6 - tagW - 6 - nameX, at.height), row.Title, skin.StarName);
            GUI.Label(new Rect(at.xMax - 6 - tagW, at.y, tagW, at.height), row.Detail, skin.StarTag);
        }

        private void DrawBody(Rect at, TrackingRow row, int i)
        {
            GUI.Label(new Rect(at.x + Indent + 4, at.y + 2, at.width - Indent - 40, at.height - 2), row.Title, skin.BodyLabel);
            GUI.Label(new Rect(at.xMax - 34, at.y + 2, 28, at.height - 2), rowCount[i], skin.StarTag);
        }

        private void DrawVessel(Rect at, TrackingRow row, int i, bool hover)
        {
            var bg = new Rect(at.x + Indent, at.y + 1, at.width - Indent, at.height - 2);
            bool selected = i == selectedRow;
            bool drawn = TrackingSkin.DrawSliced(bg, skin.RowBackground, hover && skin.RowHover == null ? skin.RowHoverTint : skin.RowTint);
            if (!drawn) GUI.Box(bg, GUIContent.none, skin.Skin.box);
            if (hover && skin.RowHover != null) TrackingSkin.DrawSliced(bg, skin.RowHover, Color.white);
            // UI-VERIFY: stock's selected row is its toggle's checkmark graphic over the row; without it, the pressed button look.
            if (selected && !TrackingSkin.DrawSliced(bg, skin.RowSelected, skin.RowSelectedTint)) GUI.Box(bg, GUIContent.none, skin.ScopeOn);

            TrackedVessel v = row.Vessel;
            Color old = GUI.color;
            if (v.Parked) GUI.color = old * Dim; // parked rows greyed (owner's mockup)
            float icon = Mathf.Min(28, bg.height - 8);
            TrackingSkin.DrawIcon(new Rect(bg.x + 6, bg.y + (bg.height - icon) / 2, icon, icon), skin.IconFor(v.VesselType), skin.IconColor);
            float tx = bg.x + 6 + icon + 8, tw = bg.xMax - 6 - tx;
            float mid = bg.y + bg.height / 2;
            GUI.Label(new Rect(tx, mid - 18, tw, 18), v.Name, skin.Name);
            GUI.Label(new Rect(tx, mid, tw, 16), v.Status, skin.Status);
            GUI.color = old;
        }

        private void Click(TrackingRow row, int clicks)
        {
            if (flyStage != 0 || row.Vessel == null) return;
            TrackedVessel v = row.Vessel;
            if (v.Parked)
            {
                var p = v.Tag as ParkedVessel;
                bool again = parked != null && p != null && parked.Key == p.Key;
                if (clicks >= 2 && again) FlyParked(); // stock's list flies on a double-click on the selected row
                else SelectParked(p);
            }
            else
            {
                var vessel = v.Tag as Vessel;
                if (vessel == null) return;
                if (clicks >= 2 && st.SelectedVessel == vessel)
                {
                    StockTracking.Fly(st, vessel);
                    return;
                }
                SelectLive(vessel);
            }
            RebuildViewSelectionOnly();
        }

        /// <summary>The selection changed: the highlighted row and the info lines, without rebuilding the tree.</summary>
        private void RebuildViewSelectionOnly()
        {
            selectedRow = -1;
            if (selectedKey != null)
                for (int i = 0; i < view.Rows.Count; i++)
                    if (view.Rows[i].Kind == TrackingRowKind.Vessel && view.Rows[i].Vessel.Key == selectedKey) { selectedRow = i; break; }
            BuildInfo();
        }

        private void DrawInfo(Rect at)
        {
            GUI.Label(new Rect(at.x, at.y, at.width, 18), infoName, skin.InfoName);
            GUI.Label(new Rect(at.x, at.y + 18, at.width, 16), infoStatus, skin.InfoStatus);
            if (infoNote != null) GUI.Label(new Rect(at.x, at.y + 36, at.width, 30), infoNote, skin.InfoNote);
        }

        private void DrawOptions(Rect overlay, IReadOnlyList<TrackingOption> options, Event e)
        {
            GUI.Box(overlay, GUIContent.none, skin.Skin.box);
            int total = options.Count + 1;
            int shown = Mathf.Min(total, MaxOptionsShown);
            if (total > shown && e.type == EventType.ScrollWheel && overlay.Contains(e.mousePosition))
            {
                overlayScroll = Mathf.Clamp(overlayScroll + Mathf.Sign(e.delta.y), 0, total - shown);
                e.Use();
            }
            int start = Mathf.Clamp((int)overlayScroll, 0, total - shown);
            for (int k = 0; k < shown; k++)
            {
                int index = start + k; // 0 is "all"
                var at = new Rect(overlay.x, overlay.y + k * LineH, overlay.width, LineH);
                string label = index == 0 ? (openPicker == Picker.Star ? "All stars" : "All planets and moons") : options[index - 1].Label;
                if (!GUI.Button(at, label, skin.Option)) continue;
                string key = index == 0 ? null : options[index - 1].Key;
                SetFilter(openPicker == Picker.Star ? filter.WithStar(key) : filter.WithBody(key));
                openPicker = Picker.None;
                break;
            }
        }

        // ------------------------------------------------------------------ "Systems in KSP"

        /// <summary>
        /// A small box on the map with a button per system KSP has loaded (Kerbol and the generated ones,
        /// <see cref="LoadedSystems"/>); a button points the map camera at that star.
        /// </summary>
        private void DrawSystemsBox(float scale)
        {
            boxShown = boxNames.Count > 0;
            if (!boxShown) return;
            const float bw = 180, title = 22, btn = 24;
            float bh = Pad + title + boxNames.Count * (btn + Gap) + Pad;
            // UI-VERIFY: right edge of the map, below stock's top bar; clear of the time bar, the type toggles and the app launcher.
            var box = new Rect(Screen.width / scale - bw - 12, Screen.height / scale * 0.2f, bw, bh);
            boxPx = new Rect(box.x * scale, box.y * scale, box.width * scale, box.height * scale);
            GUI.Box(box, GUIContent.none, skin.Skin.box);
            GUI.Label(new Rect(box.x + 8, box.y + Pad, bw - 16, title), "Systems in KSP", skin.BoxTitle);
            for (int i = 0; i < boxNames.Count; i++)
            {
                var at = new Rect(box.x + Pad, box.y + Pad + title + i * (btn + Gap), bw - 2 * Pad, btn);
                if (GUI.Button(at, boxNames[i], skin.BoxButton) && flyStage == 0) FocusStar(boxBodies[i]);
            }
        }

        private static void FocusStar(CelestialBody star)
        {
            PlanetariumCamera cam = PlanetariumCamera.fetch;
            if (cam == null || star == null) return;
            // M1-VERIFY: a loaded system's ProxyStar is one of the map camera's targets (hidden slots are not; loaded ones are).
            if (cam.SetTarget(star) < 0) Log.Warn("Tracking Station: " + star.bodyName + " is not a map target");
        }
    }
}
