using System;
using System.Collections.Generic;
using System.Threading;
using ProceduralGalaxies.Core.Browse;
using ProceduralGalaxies.Core.Model;
using UnityEngine;
using UnityEngine.UI;

namespace ProceduralGalaxies.UI
{
    /// <summary>
    /// The Galaxy tab (ui-design §6.1): the stars of one sector in a <see cref="VirtualList{TRow}"/>, with search,
    /// class chips, a favourites-only filter, sort chips and a sector stepper; selecting a row opens the
    /// <see cref="DetailPane"/> on the right (WantsWide).
    ///
    /// Threading. A list build is a <see cref="StarListSnapshot"/>: every input — the query, the BrowseEdits copy
    /// (captured from the DeltaLayer on the main thread by GalaxyContext), the origin, UT and the sector — is read
    /// on the main thread in <see cref="RequestList"/>, then the thread pool generates the sector (through the
    /// context's cache) and filters/sorts it. The result returns through <see cref="LatestResult{T}"/> with a
    /// generation token, so typing five letters starts five builds and only the last one is shown. The worker
    /// touches no Unity or KSP object; exceptions are handed back as text and logged on the main thread.
    ///
    /// Per tick (4-10 Hz, Settings): one origin state, then for each *bound* slot one StarMotion and two LiveCell
    /// updates; a label is written only when the quantised value changed. Cost is O(visible rows), about
    /// 20 × 2 cells, regardless of the sector's 1 000-20 000 stars.
    /// </summary>
    internal sealed class GalaxyPanel : SidebarPanel
    {
        private const float RowHeight = 40f;

        /// <summary>Width of the distance / speed column (§5.1 "fixed 110 px").</summary>
        private const float NumberWidth = 110f;

        private static readonly SpectralClass[] Classes =
        {
            SpectralClass.BrownDwarf, SpectralClass.M, SpectralClass.K, SpectralClass.G,
            SpectralClass.F, SpectralClass.A, SpectralClass.B, SpectralClass.O,
        };

        /// <summary>One pooled row's widgets and live cells.</summary>
        private sealed class RowView
        {
            public Image Pip;
            public Lbl Name;
            public Lbl Sub;
            public Lbl Distance;
            public Lbl Speed;
            public GameObject StarOn;
            public GameObject StarOff;
            public readonly LiveCell DistanceCell = new LiveCell(LiveFormat.LightYears);
            public readonly LiveCell SpeedCell = new LiveCell(LiveFormat.KilometresPerSecond);
            public Vbid Id;
            public string DisplayName;
            public bool Favorite;
        }

        private readonly LatestResult<StarListSnapshot> results = new LatestResult<StarListSnapshot>();
        private readonly LiveTickCounter counter = new LiveTickCounter();
        private readonly DetailPane detail;

        private GalaxyContext ctx;
        private bool builtWithGalaxy;

        // What the list shows.
        private SectorCoord focus;
        private bool focusSet;
        private StarListQuery query = StarListQuery.Default;
        private string searchText = "";
        private Vbid selected;

        // Snapshot state.
        private StarListSnapshot snapshot;
        private bool loading;
        private bool resetScrollOnSwap;
        private bool revealOnSwap;
        private int listEdits = -1, listOrigin = -1, listSettings = -1;
        private string workerError;

        // Live tick.
        private float nextTick;
        private GalacticState liveOrigin;
        private double liveUt;
        private bool liveValid;

        // Widgets of the current build (null between rebuilds).
        private VirtualList<RowView> list;
        private Lbl countLabel;
        private Lbl emptyLabel;
        private Lbl footer;
        private Lbl hint;
        private El classChips;
        private El sortChips;
        private Fld search;
        private int lastFooterRewritten = -1, lastFooterCells = -1, lastFooterHz = -1;

        public GalaxyPanel()
        {
            detail = new DetailPane(() => Owner, CloseDetail, "detail:");
        }

        public override string Title => "Galaxy";

        internal override bool WantsWide => builtWithGalaxy && selected != null;

        private string ScrollKey => "galaxy:" + focus;

        // ── Build ───────────────────────────────────────────────────────────

        protected override void Rebuild()
        {
            list = null;
            countLabel = emptyLabel = footer = hint = null;
            classChips = sortChips = null;
            search = null;

            SyncContext();
            builtWithGalaxy = ctx != null;
            if (ctx == null)
            {
                GalaxyContext.BuildNoGalaxy(Host);
                return;
            }

            El listCol;
            if (selected != null)
            {
                // Master-detail: list at ContractsPanel's ListWidth, detail takes the rest (ui-design §6).
                // UI-VERIFY: the panel's ScrollForwarder resolves GetComponentInChildren<ScrollRect>(), i.e. this
                // list, so a wheel over the gaps of the detail header scrolls the list (§5.4). Wheel events over
                // either ScrollRect itself go to the right one; an explicit target needs a Framework change.
                var split = UIF.Box(Host, "Split").Row(Theme.Space3).Flex(1f, 1f);
                listCol = UIF.Box(split, "List").Column(Theme.Space2).PrefW(380).Flex(0f, 1f);
                BuildList(listCol);
                detail.Build(split);
            }
            else
            {
                listCol = UIF.Box(Host, "List").Column(Theme.Space2).Flex(1f, 1f);
                BuildList(listCol);
            }
        }

        private void BuildList(El col)
        {
            // Heading: the sector, and the way back to the origin's sector.
            var head = UIF.Box(col, "Head").Row(Theme.Space2).H(26);
            UIF.Label(head, BrowseFormat.SectorTitle(focus), Theme.FontBase).Bold().Ellipsis().E.PrefW(0).Flex(1f);
            UIF.Button(head, ctx.CurrentSystem != null ? "Current system" : "Origin sector", GoHome, BtnStyle.Ghost, 24).E.W(116);

            // Region name (the map's crumbs stand in for this once the galaxy map exists).
            var region = UIF.Box(col, "Region").Row(Theme.Space2).H(18);
            UIF.Muted(region, ctx.RegionName(focus)).Ellipsis().E.PrefW(0).Flex(1f);
            UIF.Muted(region, BrowseFormat.Count(ctx.Stars.StarCount(focus), "star", "stars"));

            BuildStepper(col);

            // Search + favourites-only.
            var searchRow = UIF.Box(col, "Search").Row(Theme.Space2).H(28);
            search = UIF.TextField(searchRow, searchText, "Search name or number, or paste a VBID", 28);
            search.E.PrefW(0).Flex(1f);
            search.OnChanged(OnSearchChanged).OnSubmit(OnSearchSubmit);
            BuildFavoritesOnly(searchRow);
            hint = UIF.Muted(col, "");
            hint.E.Active(false);

            classChips = UIF.Box(col, "Classes").Row(Theme.Space1).H(24);
            BuildClassChips();

            var sortRow = UIF.Box(col, "Sort").Row(Theme.Space1).H(24);
            UIF.Muted(sortRow, "Sort").E.W(28);
            sortChips = UIF.Box(sortRow, "Chips").Row(Theme.Space1).H(24);
            BuildSortChips();
            UIF.Grow(sortRow);
            countLabel = UIF.Muted(sortRow, "");

            // List host (BodyPicker-style ground) with a column header.
            var host = UIF.Box(col, "ListHost").Column(1).Pad(Theme.Space1)
                          .Bg(Theme.Alpha(Theme.Muted, 0.35f), Theme.RadiusSm, Theme.Border).Flex(0f, 1f);
            var colHead = UIF.Box(host, "ColumnHeader").Row(Theme.Space2).Pad(Theme.Space2, Theme.Space2 + 32 + 8, 0, 0).H(18);
            UIF.Muted(colHead, "STAR");
            UIF.Grow(colHead);
            UIF.Muted(colHead, "DISTANCE / V REL");
            UIF.Divider(host);

            list = new VirtualList<RowView>(host, RowHeight, ScrollKey, BuildRow, BindRow, OnRowClicked);
            list.View.Flex(1f, 1f);
            // Empty / loading line, over the list rather than in the flow, so it costs the list no height.
            emptyLabel = UIF.Muted(list.View, "", Theme.FontSm).Align(TextAlign.Center);
            RowPlace.Span(emptyLabel.E, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -40f), new Vector2(0f, -12f));

            var foot = UIF.Box(col, "Footer").Row(Theme.Space2).H(18);
            footer = UIF.Muted(foot, "");
            footer.Ellipsis().E.PrefW(0).Flex(1f);
            UIF.Muted(col, ctx.OriginLabel).Ellipsis().E.H(16);

            lastFooterRewritten = lastFooterCells = lastFooterHz = -1;

            if (snapshot != null && SnapshotMatchesFocus(snapshot))
                ApplySnapshotToList(list.RememberedOffset);
            else
                ShowLoading();
            UpdateHint();
        }

        private void BuildStepper(El col)
        {
            // Sector stepper: the galaxy map is the primary way between sectors (§6.1); until it exists, a
            // -/+ per axis. 24 + 56 + 24 per axis, three axes: about 330 px of the 368 px column.
            var row = UIF.Box(col, "Stepper").Row(Theme.Space1).H(24);
            Axis(row, "X", focus.X, d => new SectorCoord(focus.X + d, focus.Y, focus.Z));
            UIF.Grow(row);
            Axis(row, "Y", focus.Y, d => new SectorCoord(focus.X, focus.Y + d, focus.Z));
            UIF.Grow(row);
            Axis(row, "Z", focus.Z, d => new SectorCoord(focus.X, focus.Y, focus.Z + d));
        }

        private void Axis(El row, string name, long value, Func<int, SectorCoord> step)
        {
            UIF.Button(row, "-", () => Focus(step(-1)), BtnStyle.Ghost, 24, 0).E.W(24);
            UIF.Label(row, name + " " + value.ToString(System.Globalization.CultureInfo.InvariantCulture), Theme.FontSm, Theme.MutedForeground)
               .Align(TextAlign.Center).E.W(56);
            UIF.Button(row, "+", () => Focus(step(1)), BtnStyle.Ghost, 24, 0).E.W(24);
        }

        private void BuildFavoritesOnly(El row)
        {
            // Two buttons toggled rather than one rebuilt: rebuilding the row would destroy the search field.
            var on = UIF.IconButton(row, Sprites.Star(Theme.PrimaryForeground, 14), () => SetFavoritesOnly(false), BtnStyle.Primary, 28, 14);
            var off = UIF.IconButton(row, HollowStar(), () => SetFavoritesOnly(true), BtnStyle.Ghost, 28, 14);
            on.E.Active(query.FavoritesOnly);
            off.E.Active(!query.FavoritesOnly);
            favOnlyOn = on.E;
            favOnlyOff = off.E;
        }

        private El favOnlyOn, favOnlyOff;

        private void BuildClassChips()
        {
            if (classChips == null) return;
            classChips.ClearChildren();
            Chip(classChips, "All", query.Classes.IsAll, () => SetQuery(query.WithClasses(SpectralClassSet.All), true)).E.PrefW(0).Flex(1f);
            foreach (var c in Classes)
            {
                var cls = c;
                Chip(classChips, BrowseFormat.ClassShort(c), query.Classes.IsSelected(c),
                     () => SetQuery(query.WithClasses(query.Classes.Toggle(cls)), true)).E.PrefW(0).Flex(1f);
            }
            // UI-VERIFY: nine equal chips in 368 px are ~37 px each; "BD" at FontXs with hPad 0 should fit.
        }

        private void BuildSortChips()
        {
            if (sortChips == null) return;
            sortChips.ClearChildren();
            Chip(sortChips, "Distance", query.Sort == StarSortKey.Distance, () => SetQuery(query.WithSort(StarSortKey.Distance, false), true)).E.W(72);
            // Heaviest first: the interesting end of a mass sort.
            Chip(sortChips, "Mass", query.Sort == StarSortKey.Mass, () => SetQuery(query.WithSort(StarSortKey.Mass, true), true)).E.W(56);
            Chip(sortChips, "Name", query.Sort == StarSortKey.Name, () => SetQuery(query.WithSort(StarSortKey.Name, false), true)).E.W(56);
        }

        /// <summary>Segmented chip (§4): Selected when on, Ghost with a muted caption when off, FontXs.</summary>
        private static Btn Chip(El parent, string text, bool on, Action onClick)
        {
            var b = UIF.Button(parent, text, onClick, on ? BtnStyle.Selected : BtnStyle.Ghost, 24, 0);
            b.Label.Size(Theme.FontXs);
            if (!on) b.Label.Color(Theme.MutedForeground);
            return b;
        }

        internal static SpriteKey HollowStar() =>
            Sprites.Star(Theme.Alpha(Theme.MutedForeground, 0f), 14, Theme.MutedForeground, 2);

        // ── Rows ────────────────────────────────────────────────────────────

        private RowView BuildRow(El row)
        {
            var v = new RowView();
            const float right = 8f + 24f + 8f;              // star button and its margins
            const float text = right + NumberWidth + 8f;    // where the name column ends

            var pip = UIF.Node(row, "Pip");
            v.Pip = pip.Add<Image>();
            v.Pip.raycastTarget = false;
            // One white circle tinted per class, not one sprite per class: a tint is a colour write, a re-bind
            // would add a Sprites binding on every recycle. Bind resets color to white, so tint after it.
            Sprites.Bind(v.Pip, Sprites.Circle(Color.white, 8));
            RowPlace.Pin(pip, new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(8f, 8f));

            // Rects taller than a line on purpose: an Ellipsis label whose rect is shorter than one line renders
            // nothing (Lbl.Ellipsis). UI-VERIFY: 21 px for FontSm and 18 px for FontXs fit KSP's Noto Sans.
            v.Name = UIF.Label(row, "", Theme.FontSm).Ellipsis();
            RowPlace.Span(v.Name.E, Vector2.zero, Vector2.one, new Vector2(26f, 18f), new Vector2(-text, -1f));
            v.Sub = UIF.Muted(row, "").Ellipsis();
            RowPlace.Span(v.Sub.E, Vector2.zero, Vector2.one, new Vector2(26f, 1f), new Vector2(-text, -21f));

            v.Distance = UIF.Label(row, "", Theme.FontSm).Align(TextAlign.Right).Ellipsis();
            RowPlace.Span(v.Distance.E, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-(right + NumberWidth), 18f), new Vector2(-right, -1f));
            v.Speed = UIF.Muted(row, "").Align(TextAlign.Right).Ellipsis();
            RowPlace.Span(v.Speed.E, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-(right + NumberWidth), 1f), new Vector2(-right, -21f));
            // UI-VERIFY: Noto Sans SDF digits are equal-advance (§2.2); if not, set TMP_Text.monospace here.

            var star = UIF.IconButton(row, Sprites.Star(Theme.Primary, 14), () => ToggleRowFavorite(v), BtnStyle.Ghost, 24, 14);
            RowPlace.Pin(star.E, new Vector2(1f, 0.5f), new Vector2(-8f, 0f), new Vector2(24f, 24f));
            v.StarOn = star.Icon.Go;
            // The hollow star is a second icon toggled with SetActive, for the same reason as the pip tint.
            var hollow = UIF.Root("IconOff", star.E.Rt);
            RowPlace.Pin(hollow, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(14f, 14f));
            var img = hollow.Add<Image>();
            img.raycastTarget = false;
            Sprites.Bind(img, HollowStar());
            v.StarOff = hollow.Go;
            return v;
        }

        private void BindRow(RowView v, int index)
        {
            var snap = snapshot;
            if (snap == null || index >= snap.Count) return;
            StarRow r = snap.GetRow(index);
            v.Id = r.Id;
            v.DisplayName = r.DisplayName;
            v.Favorite = r.IsFavorite;

            bool isSel = list != null && index == list.SelectedIndex;
            v.Pip.color = GalaxyPalette.Star(r.Class);
            v.Name.Set(r.DisplayName).Color(isSel ? Theme.AccentForeground : Theme.Foreground).Bold(isSel);
            v.Sub.Set(r.IsCurrent ? "Current system" + BrowseFormat.Dot + r.SubLine : r.SubLine)
                 .Color(r.IsCurrent ? Theme.AccentForeground : Theme.MutedForeground);
            SetStar(v, r.IsFavorite);

            // Recycled: forget the previous star's values and write this one's now, so a bound row is never blank
            // until the next tick.
            v.DistanceCell.Invalidate();
            v.SpeedCell.Invalidate();
            if (!liveValid)
            {
                liveUt = GalaxyContext.Ut;
                liveOrigin = snap.OriginState(liveUt);
                liveValid = true;
            }
            UpdateLive(v, snap, index, liveOrigin, liveUt, null);
        }

        private static void SetStar(RowView v, bool fav)
        {
            if (v.StarOn.activeSelf != fav) v.StarOn.SetActive(fav);
            if (v.StarOff.activeSelf == fav) v.StarOff.SetActive(!fav);
        }

        private static void UpdateLive(RowView v, StarListSnapshot snap, int index, in GalacticState origin, double ut, LiveTickCounter c)
        {
            StarMotion m = snap.Live(index, origin, ut);
            bool d = v.DistanceCell.Update(m.DistanceLy);
            bool s = v.SpeedCell.Update(m.RelativeSpeedKms);
            if (c != null)
            {
                c.Track(d);
                c.Track(s);
            }
            if (d) v.Distance.Set(v.DistanceCell.Text);
            if (s) v.Speed.Set(v.SpeedCell.Text);
        }

        private void OnRowClicked(int index)
        {
            if (snapshot == null || index < 0 || index >= snapshot.Count) return;
            Select(snapshot.IdAt(index));
        }

        private void ToggleRowFavorite(RowView v)
        {
            if (ctx?.Layer == null || v.Id == null) return;
            var o = EditActions.ToggleFavorite(ctx.Layer, v.Id, v.DisplayName);
            if (!o.Changed) return;
            // Show it now; the snapshot rebuilt from the new edits confirms it a few frames later.
            v.Favorite = !v.Favorite;
            SetStar(v, v.Favorite);
            if (o.ToastTitle != null) Owner?.Toast(o.ToastTitle, o.ToastMessage ?? "");
        }

        // ── Selection and navigation ────────────────────────────────────────

        private void Select(Vbid id)
        {
            if (id == null || ctx == null) return;
            bool wasWide = selected != null;
            selected = id;
            revealOnSwap = true; // a jump or "Current system" lands on its row once the list is there
            detail.Show(ctx, id);
            if (!wasWide)
            {
                MarkDirty(); // the layout becomes master-detail
                return;
            }
            UpdateSelectionIndex(true); // clicked in the list: it is already on screen
            revealOnSwap = false;
        }

        /// <summary>Shows a star or body from elsewhere (the map, the sky): its sector in the list and its detail.</summary>
        internal void Reveal(Vbid id)
        {
            if (id == null) return;
            var now = GalaxyContext.Get();
            if (ctx == null || !ReferenceEquals(now, ctx)) { pendingReveal = id; return; } // applied once the context is in
            Focus(id.Sector);
            Select(id);
        }

        private Vbid pendingReveal;

        private void CloseDetail()
        {
            selected = null;
            detail.Clear();
            MarkDirty();
        }

        private void Focus(SectorCoord sector)
        {
            if (focusSet && sector == focus) return;
            focus = sector;
            focusSet = true;
            snapshot = null;
            resetScrollOnSwap = false; // a sector change restores that sector's own remembered offset
            RequestList();
            MarkDirty(); // heading, region and stepper change (§5.1: only a sector or tab change rebuilds)
        }

        private void GoHome()
        {
            if (ctx == null) return;
            Focus(ctx.HomeSector);
            if (ctx.CurrentSystem != null) Select(ctx.CurrentSystem);
        }

        private void SetFavoritesOnly(bool on)
        {
            favOnlyOn?.Active(on);
            favOnlyOff?.Active(!on);
            SetQuery(query.WithFavoritesOnly(on), true);
        }

        private void SetQuery(StarListQuery q, bool resetScroll)
        {
            query = q;
            resetScrollOnSwap = resetScroll;
            BuildClassChips();
            BuildSortChips();
            RequestList();
        }

        private void OnSearchChanged(string text)
        {
            searchText = text ?? "";
            UpdateHint();
            // A VBID or sector navigates on Enter instead of filtering (§5.2); while one is typed, the list keeps
            // its previous filter rather than flashing through partial matches of "G0123.../S12.-3.0/17".
            if (ctx != null && JumpTarget.TryParse(searchText, ctx.Seed, out _)) return;
            SetQuery(query.WithSearch(searchText), true);
        }

#if PG_AGENT_BRIDGE
        /// <summary>Dev (POST /centre/navigator): types <paramref name="text"/> into the search field, and presses Enter when asked.</summary>
        internal void DevSearch(string text, bool submit)
        {
            if (search != null) search.Text = text ?? ""; // fires OnSearchChanged, as typing does
            else OnSearchChanged(text);
            if (submit) OnSearchSubmit(text);
        }

        /// <summary>Dev: the rows of the list now (name, sub-line, VBID), at most <paramref name="max"/>.</summary>
        internal List<string[]> DevRows(int max)
        {
            var rows = new List<string[]>();
            StarListSnapshot s = snapshot;
            if (s == null) return rows;
            for (int i = 0; i < s.Count && rows.Count < max; i++)
            {
                StarRow r = s.GetRow(i);
                rows.Add(new[] { r.DisplayName, r.SubLine, r.Id.ToString() });
            }
            return rows;
        }

        /// <summary>Dev: the list row of <paramref name="id"/> and its name and sub-line, or null when it is not listed.</summary>
        internal string[] DevRowOf(Vbid id)
        {
            StarListSnapshot s = snapshot;
            int i = s == null || id == null ? -1 : s.IndexOf(id);
            if (i < 0) return null;
            StarRow r = s.GetRow(i);
            return new[] { i.ToString(System.Globalization.CultureInfo.InvariantCulture), r.DisplayName, r.SubLine, s.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) };
        }

        internal Vbid DevSelected => selected;
        internal SectorCoord DevFocus => focus;
#endif

        private void OnSearchSubmit(string text)
        {
            if (ctx == null || !JumpTarget.TryParse(text, ctx.Seed, out JumpTarget target) || target == null) return;

            if (target.Kind == JumpKind.OtherGalaxy)
            {
                Owner?.Toast("Not in this galaxy", "That VBID belongs to another galaxy seed.");
                return;
            }

            searchText = "";
            query = query.WithSearch("");
            if (search != null) search.Text = ""; // fires OnSearchChanged with "", which requests the list

            // A generated star or the galactic centre (the shared resolver, deep-sky plan DS9).
            Core.Systems.GalaxyObjectKind kind = target.StarId != null ? Core.Systems.GalaxyObjects.KindOf(ctx.Stars, target.StarId) : Core.Systems.GalaxyObjectKind.Unknown;
            if (target.Id != null && target.StarId != null && kind != Core.Systems.GalaxyObjectKind.Generated && kind != Core.Systems.GalaxyObjectKind.Centre)
            {
                Owner?.Toast("No such star", target.StarId + " does not exist at this save's star density.");
                Focus(target.Sector);
                return;
            }

            Focus(target.Sector);
            // A body opens its own detail; the list highlights its star.
            if (target.Id != null) Select(target.Id);
        }

        private void UpdateHint()
        {
            if (hint == null) return;
            string text = "";
            if (ctx != null && JumpTarget.TryParse(searchText, ctx.Seed, out JumpTarget t) && t != null)
            {
                text = t.Kind == JumpKind.OtherGalaxy ? "That VBID belongs to another galaxy."
                     : t.Kind == JumpKind.Sector ? "Press Enter to go to sector " + t.Sector + "."
                     : "Press Enter to open " + JumpName(t) + ".";
            }
            hint.Set(text);
            hint.E.Active(text.Length > 0);
        }

        /// <summary>
        /// Human name for a jump target: the star's rename or catalogue name ("PG 12.-3.0-17"); a planet or moon is
        /// named through its star ("a body of PG 12.-3.0-17") because its own name needs the whole system generated.
        /// </summary>
        private string JumpName(JumpTarget t)
        {
            Vbid star = t.StarId;
            if (star == null) return "it";
            string catalogue = "PG " + star.Sector + "-" + star.StarIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string starName = ctx?.Edits != null ? ctx.Edits.DisplayName(star, catalogue) : catalogue;
            if (t.Id == null || t.Id.Depth == 0) return starName;
            string bodyName = ctx?.Edits?.CustomName(t.Id);
            return bodyName ?? "a body of " + starName;
        }

        // ── Worker ──────────────────────────────────────────────────────────

        private void RequestList()
        {
            if (ctx == null) return;
            listEdits = ctx.EditsRevision;
            listOrigin = ctx.OriginRevision;
            listSettings = NavigatorSettings.Revision;

            var q = query.WithFavoritesFirst(NavigatorSettings.FavoritesFirst);
            if (JumpTarget.TryParse(q.Search, ctx.Seed, out _)) q = q.WithSearch("");

            // Main thread: capture everything the worker needs as immutable values.
            long gen = results.Request();
            var context = ctx;
            var edits = ctx.Edits;
            var origin = ctx.Origin;
            var model = ctx.Model;
            double ut = GalaxyContext.Ut;
            SectorCoord sector = focus;
            loading = true;
            if (snapshot == null) ShowLoading();

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    if (gen != results.Current) return; // superseded before it started
                    SectorStars stars = context.Sector(sector);
                    if (gen != results.Current) return;
                    // The galactic centre is listed with its own sector, and found by a search from any sector (deep-sky step 8).
                    SectorStars[] sources = sector == Core.Systems.GalacticCentre.Sector || q.Search.Length > 0
                        ? new[] { stars, context.CentreStars } : new[] { stars };
                    var snap = StarListSnapshot.Build(sources, q, edits, origin, model, ut, gen);
                    results.Offer(gen, snap);
                }
                catch (Exception e)
                {
                    Interlocked.Exchange(ref workerError, e.ToString());
                }
            });
        }

        private bool SnapshotMatchesFocus(StarListSnapshot s)
        {
            // The focused sector, perhaps with the galactic centre's own source beside it (RequestList).
            var sectors = s.Sectors;
            bool hasFocus = false;
            foreach (SectorCoord c in sectors)
            {
                if (c == focus) hasFocus = true;
                else if (c != Core.Systems.GalacticCentre.Sector) return false;
            }
            return hasFocus && sectors.Count <= 2;
        }

        private void ShowLoading()
        {
            // Labels only: SetCount(0) here would clamp, and so overwrite, the list's remembered offset.
            if (emptyLabel != null) emptyLabel.Set("Generating sector");
            if (countLabel != null) countLabel.Set("");
        }

        /// <summary>A new snapshot arrived: swap it in, keep the reader's place.</summary>
        private void Swap(StarListSnapshot next)
        {
            var prev = snapshot;
            float offset;
            if (list == null) offset = 0f;
            else if (resetScrollOnSwap) offset = 0f;
            else if (prev != null && prev.Count > 0 && SnapshotMatchesFocus(prev) && list.Count > 0)
            {
                // Stable scroll (§5.2): the first visible star stays at the same pixel if it is still listed.
                Vbid anchor = prev.IdAt(list.FirstVisibleIndex);
                float within = list.OffsetWithinFirst;
                int at = next.IndexOf(anchor);
                offset = at >= 0 ? at * RowHeight + within : list.Offset;
            }
            else offset = list.RememberedOffset;

            resetScrollOnSwap = false;
            snapshot = next;
            liveValid = false;
            ApplySnapshotToList(offset);
        }

        private void ApplySnapshotToList(float offset)
        {
            if (list == null || snapshot == null) return;
            list.SetCount(snapshot.Count, offset);
            UpdateSelectionIndex(!revealOnSwap);
            revealOnSwap = false;
            if (countLabel != null) countLabel.Set(snapshot.CountText);
            if (emptyLabel != null)
                emptyLabel.Set(snapshot.Count > 0 ? "" : snapshot.TotalStars == 0 ? "No stars in this sector." : "No stars match.");
        }

        private void UpdateSelectionIndex(bool quiet)
        {
            if (list == null || snapshot == null) return;
            Vbid star = selected == null ? null : selected.Depth == 0 ? selected : new Vbid(selected.Seed, selected.Sector, selected.StarIndex);
            // Linear in the row count, which is why it runs on swap and selection only, never per tick.
            int index = star == null ? -1 : snapshot.IndexOf(star);
            list.SetSelected(index);
            if (!quiet && index >= 0) list.Reveal(index);
        }

        // ── Frame ───────────────────────────────────────────────────────────

        protected override void Poll()
        {
            string err = Interlocked.Exchange(ref workerError, null);
            if (err != null)
            {
                Log.Error("Star list build failed: " + err);
                loading = false;
                if (emptyLabel != null) emptyLabel.Set("This sector could not be listed. See KSP.log.");
            }

            if (SyncContext()) return;
            if (ctx == null) return;

            if (ctx.EditsRevision != listEdits || ctx.OriginRevision != listOrigin || NavigatorSettings.Revision != listSettings)
                RequestList();

            if (results.TryTake(out StarListSnapshot next) && next != null)
            {
                loading = false;
                Swap(next);
            }

            list?.Update();
            detail.Poll(ctx);
            LiveTick();
        }

        /// <summary>
        /// Notice the galaxy appearing, going away or changing (another save). Returns true when the panel was
        /// marked dirty and the rest of this Poll should wait for the rebuild.
        /// </summary>
        private bool SyncContext()
        {
            var now = GalaxyContext.Get();
            if (ReferenceEquals(now, ctx))
            {
                if ((now != null) != builtWithGalaxy) { MarkDirty(); return true; }
                return false;
            }

            ctx = now;
            snapshot = null;
            selected = null;
            detail.Clear();
            focusSet = false;
            if (ctx != null)
            {
                focus = ctx.HomeSector;
                focusSet = true;
                RequestList();
                if (pendingReveal != null)
                {
                    Vbid id = pendingReveal;
                    pendingReveal = null;
                    Focus(id.Sector);
                    Select(id);
                }
            }
            MarkDirty();
            return true;
        }

        private void LiveTick()
        {
            float now = Time.unscaledTime;
            if (now < nextTick) return;
            int hz = NavigatorSettings.LiveHz;
            nextTick = now + 1f / hz;

            var snap = snapshot;
            double ut = GalaxyContext.Ut;
            var origin = ctx.Origin.StateAt(ctx.Model, ut);

            if (snap != null && list != null)
            {
                // The snapshot's origin is the one it was built with; until a rebuild for a new origin lands, its
                // rows keep measuring from that one, which is what their sort order means.
                liveOrigin = snap.OriginState(ut);
                liveUt = ut;
                liveValid = true;
                for (int s = 0; s < list.SlotCount; s++)
                {
                    int index = list.IndexOfSlot(s);
                    if (index < 0 || index >= snap.Count) continue;
                    UpdateLive(list.RowOfSlot(s), snap, index, liveOrigin, ut, counter);
                }
            }

            detail.Tick(origin, ut, counter);
            counter.EndTick();

            if (footer != null && (counter.LastRewritten != lastFooterRewritten || counter.LastCells != lastFooterCells || hz != lastFooterHz))
            {
                lastFooterRewritten = counter.LastRewritten;
                lastFooterCells = counter.LastCells;
                lastFooterHz = hz;
                footer.Set(counter.FooterText(hz));
            }
        }

        internal override void OnShown()
        {
            // Dirty already (SetVisible); make sure a list exists to show.
            if (ctx != null && snapshot == null && !loading) RequestList();
        }
    }
}
