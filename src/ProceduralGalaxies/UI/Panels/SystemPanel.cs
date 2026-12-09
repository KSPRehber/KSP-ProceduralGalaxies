using System;
using System.Collections.Generic;
using System.Threading;
using ProceduralGalaxies.Core.Browse;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Systems;
using UnityEngine;

namespace ProceduralGalaxies.UI
{
    /// <summary>
    /// The System tab (ui-design §6.3): the current system's star and its body tree (planets in order from the star,
    /// each followed by its moons), with live altitude and true anomaly; a click opens the shared <see cref="DetailPane"/>.
    /// Any star can be previewed through <see cref="Preview"/> (the star detail's "View system" button).
    ///
    /// Threading: <see cref="SystemView.Build"/> runs on the thread pool from the generators and a BrowseEdits copy
    /// captured on the main thread; the result returns through <see cref="LatestResult{T}"/>. Rows are rebuilt on the main
    /// thread only when a new view lands.
    ///
    /// Not virtualized: a system has at most the pool's bodies (a few dozen rows), the same call FavoritesPanel makes.
    /// The current system is regenerated from its star, which matches what the save stores while the generator version
    /// is unchanged.
    /// </summary>
    internal sealed class SystemPanel : SidebarPanel
    {
        private const int IndentPx = 18;

        private sealed class RowLive
        {
            public SystemBodyRow Row;
            public Lbl Altitude, Anomaly;
            public readonly LiveCell AltitudeCell = new LiveCell(LiveFormat.SystemDistance);
            public readonly LiveCell AnomalyCell = new LiveCell(LiveFormat.Degrees4, "ν ");
        }

        private readonly LatestResult<SystemView> results = new LatestResult<SystemView>();
        private readonly LiveTickCounter counter = new LiveTickCounter();
        private readonly List<RowLive> live = new List<RowLive>();
        private readonly LiveCell utCell = new LiveCell(LiveFormat.KspDate);
        private readonly DetailPane detail;

        private GalaxyContext ctx;
        private bool builtWithGalaxy;
        private Vbid preview;          // a star being browsed, or null for the current system
        private Vbid shownStar;        // the star the view was requested for
        private Vbid selected;         // body (or star) open in the detail pane

        private SystemView view;
        private bool loading;
        private int viewEdits = -1;
        private string workerError;
        private float nextTick;

        private El rows;
        private Lbl utLabel;

        public SystemPanel()
        {
            detail = new DetailPane(() => Owner, CloseDetail, "sysdetail:");
        }

        public override string Title => "System";

        internal override bool WantsWide => builtWithGalaxy && selected != null;

        /// <summary>Browse <paramref name="star"/>'s system (from the star detail's "View system").</summary>
        internal void Preview(Vbid star)
        {
            if (star == null || star.Depth != 0) return;
            SyncContext();
            bool current = ctx != null && star.Equals(ctx.CurrentSystem);
            preview = current ? null : star;
            selected = null;
            detail.Clear();
            view = null;
            RequestView();
            MarkDirty();
        }

        /// <summary>The star whose system the tab shows: the preview, else the current system, else null.</summary>
        private Vbid Target => preview ?? ctx?.CurrentSystem;

        protected override void Rebuild()
        {
            rows = null;
            utLabel = null;
            live.Clear();

            SyncContext();
            builtWithGalaxy = ctx != null;
            if (ctx == null)
            {
                GalaxyContext.BuildNoGalaxy(Host);
                return;
            }

            if (Target == null)
            {
                UIF.PanelHeader(Host, "System", null);
                // Between systems (P4's data-only traveller) the spec's notice is "You are between systems. Cruising to
                // <name>. Bodies appear when you arrive." Until cruise exists, no generated system here means home (where you
                // are, double pool step 3: other systems may be loaded in KSP all the same).
                UIF.Notice(Host, "You are in the home system.",
                    "Kerbol's system stays stock. To browse another system, open a star in the Galaxy tab and choose View system.");
                return;
            }

            El listCol;
            if (selected != null)
            {
                var split = UIF.Box(Host, "Split").Row(Theme.Space3).Flex(1f, 1f);
                listCol = UIF.Box(split, "List").Column(Theme.Space2).PrefW(380).Flex(0f, 1f);
                BuildListColumn(listCol);
                detail.Build(split);
            }
            else
            {
                listCol = UIF.Box(Host, "List").Column(Theme.Space2).Flex(1f, 1f);
                BuildListColumn(listCol);
            }
        }

        private void BuildListColumn(El col)
        {
            SystemView v = view;
            bool isPreview = preview != null;

            // PanelHeader "<star display name>" + [Star details]
            var head = UIF.Box(col, "Head").Row(Theme.Space2).H(26);
            UIF.Label(head, v != null ? v.DisplayName : "System", Theme.FontBase).Bold().Ellipsis().E.PrefW(0).Flex(1f);
            Vbid star = Target;
            UIF.Button(head, "Star details", () => Select(star), BtnStyle.Ghost, 24).E.W(92);

            // Badge "Current system" / "Preview" · class badge · header line
            var badges = UIF.Box(col, "Badges").Row(Theme.Space2).H(22).ChildAlign(TextAnchor.MiddleLeft);
            if (isPreview) UIF.Badge(badges, "Preview", Theme.Status("info"));
            else UIF.Badge(badges, "Current system", Theme.Primary);
            if (v != null)
            {
                UIF.Badge(badges, BrowseFormat.StarBadge(v.Class, v.Kind), BrowseFormat.IsRemnant(v.Kind) ? Theme.MutedForeground : GalaxyPalette.Star(v.Class));
                UIF.Muted(badges, v.HeaderLine).Ellipsis().E.PrefW(0).Flex(1f);
            }

            if (isPreview)
            {
                UIF.Selection(col, "Viewing", v != null ? v.DisplayName : preview.ToString(), ClearPreview);
                UIF.Muted(col, "Generated from the seed for browsing. Nothing is loaded into the game until you travel there.").Body();
            }

            var counts = UIF.Box(col, "Counts").Row(Theme.Space2).H(22);
            UIF.Muted(counts, v != null ? BrowseFormat.PlanetsAndMoons(v.PlanetCount, v.MoonCount) : "");
            UIF.Grow(counts);
            utLabel = UIF.Muted(counts, utCell.Text);

            // ListHost header: BODY | ALTITUDE / TRUE ANOMALY
            var lh = UIF.Box(col, "ListHeader").Row(Theme.Space2).Pad(Theme.Space2, Theme.Space2, 0, 0).H(18);
            UIF.Muted(lh, "BODY");
            UIF.Grow(lh);
            UIF.Muted(lh, "ALTITUDE / TRUE ANOMALY").Align(TextAlign.Right);

            UIF.ScrollView(col, out El content, "system:" + (Target?.ToString() ?? "")).Flex(1f, 1f);
            rows = content;
            BuildRows();
        }

        /// <summary>(Re)fill the scroll content from <see cref="view"/>. Main thread; a few dozen widgets.</summary>
        private void BuildRows()
        {
            if (rows == null || rows.Go == null) return;
            rows.ClearChildren();
            live.Clear();

            SystemView v = view;
            if (v == null)
            {
                UIF.Muted(rows, loading ? "Loading" : "", Theme.FontSm);
                return;
            }

            if (v.Rows.Count == 0)
                UIF.Notice(rows, "This star has no planets.", "Some stars, especially small and old ones, form none.");

            var card = UIF.Card(rows, "Bodies").Column(0);
            for (int i = 0; i < v.Rows.Count; i++)
            {
                if (i > 0) UIF.Divider(card);
                BuildRow(card, v.Rows[i]);
            }

            // Bodies the mapper could not place (pool limits, orbits that do not fit KSP) are not rows; say so.
            if (v.Notes.Count > 0)
            {
                UIF.Muted(rows, BrowseFormat.Count(v.Notes.Count, "body is", "bodies are") + " not shown:").Body();
                foreach (string note in v.Notes) UIF.Muted(rows, note).Body();
            }

            nextTick = 0f; // fill the live values now, not on the next tick
        }

        private void BuildRow(El card, SystemBodyRow r)
        {
            bool isSel = selected != null && selected.Equals(r.Id);
            Vbid id = r.Id;
            var row = UIF.ClickableRow(card, () => Select(id), isSel)
                         .Row(Theme.Space2).Pad(Theme.Space2 + IndentPx * r.Depth, Theme.Space2, 0, 0).ChildAlign(TextAnchor.MiddleLeft).H(44);

            Color pip = r.Spec.IsStar ? Theme.Primary : r.Kind.HasValue ? DetailPane.BodyColor(r.Kind.Value) : GalaxyPalette.BodyMoon;
            UIF.Node(row, "Pip").Dot(pip, 8).Raycast(false);

            var text = UIF.Box(row, "Text").Column(2).PrefW(0).Flex(1f);
            UIF.Label(text, r.DisplayName, Theme.FontSm, isSel ? Theme.AccentForeground : (Color?)null).Bold(isSel).Ellipsis();
            UIF.Muted(text, r.SubLine).Ellipsis();

            var nums = UIF.Box(row, "Numbers").Column(2).W(110);
            var alt = UIF.Label(nums, "", Theme.FontSm).Align(TextAlign.Right);
            var anomaly = UIF.Muted(nums, "").Align(TextAlign.Right);

            string name = r.DisplayName;
            bool fav = ctx != null && ctx.Edits.IsFavorite(id);
            UIF.IconButton(row, Sprites.Star(fav ? Theme.Primary : Theme.MutedForeground, 14), () => ToggleFavorite(id, !fav, name), BtnStyle.Ghost, 24, 14);

            if (r.Orbit != null) live.Add(new RowLive { Row = r, Altitude = alt, Anomaly = anomaly });
            else alt.Set("—");
            // UI-VERIFY: moons indented 18 px per level through the row's left padding; the 110 px numbers column keeps
            // "3.3334 Gm" and "ν 359.9999°" on one line each.
        }

        // ── Actions ─────────────────────────────────────────────────────────

        private void Select(Vbid id)
        {
            if (ctx == null || id == null) return;
            bool wasWide = selected != null;
            selected = id;
            detail.Show(ctx, id);
            if (!wasWide) MarkDirty();
            else BuildRows(); // move the outline
        }

        private void CloseDetail()
        {
            selected = null;
            detail.Clear();
            MarkDirty();
        }

        private void ClearPreview()
        {
            preview = null;
            selected = null;
            detail.Clear();
            view = null;
            RequestView();
            MarkDirty();
        }

        private void ToggleFavorite(Vbid id, bool on, string name)
        {
            if (ctx?.Layer == null) return;
            var o = EditActions.SetFavorite(ctx.Layer, id, on, name);
            // The layer change bumps the context's revision and Poll re-requests the view, which rebuilds the stars.
            if (o.Changed && o.ToastTitle != null) Owner?.Toast(o.ToastTitle, o.ToastMessage ?? "");
        }

        // ── Worker ──────────────────────────────────────────────────────────

        private void RequestView()
        {
            if (ctx == null) return;
            Vbid star = Target;
            shownStar = star;
            viewEdits = ctx.EditsRevision;
            if (star == null)
            {
                results.Request(); // drop anything in flight
                view = null;
                loading = false;
                return;
            }
            // A generated star or the galactic centre (the shared resolver, deep-sky plan DS9).
            GalaxyObjectKind kind = GalaxyObjects.KindOf(ctx.Stars, star);
            if (kind != GalaxyObjectKind.Generated && kind != GalaxyObjectKind.Centre)
            {
                Log.Warn("System tab: " + star + " is not a star of this galaxy");
                view = null;
                loading = false;
                return;
            }

            loading = true;
            long gen = results.Request();
            var edits = ctx.Edits;
            var stars = ctx.Stars;
            var systems = ctx.Systems;
            var mapper = ctx.MapperFor(star);
            var regions = ctx.Regions;

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    if (gen != results.Current) return;
                    if (!GalaxyObjects.TrySystem(stars, systems, regions, star, out StarSystemData system) || system == null) return;
                    results.Offer(gen, SystemView.Build(system, mapper.Map(system), edits));
                }
                catch (Exception e)
                {
                    Interlocked.Exchange(ref workerError, e.ToString());
                }
            });
        }

        // ── Frame ───────────────────────────────────────────────────────────

        protected override void Poll()
        {
            string err = Interlocked.Exchange(ref workerError, null);
            if (err != null)
            {
                Log.Error("System view build failed: " + err);
                loading = false;
            }

            if (SyncContext() || ctx == null) return;

            // The current system changed (a swap, or a load), or the player renamed or favourited something.
            Vbid target = Target;
            bool targetChanged = target == null ? shownStar != null : !target.Equals(shownStar);
            if (targetChanged)
            {
                selected = null;
                detail.Clear();
                view = null;
                RequestView();
                MarkDirty();
                return;
            }
            if (ctx.EditsRevision != viewEdits) RequestView();

            if (results.TryTake(out SystemView next) && next != null)
            {
                loading = false;
                SystemView old = view;
                view = next;
                // The header carries the star name and counts, so the first view rebuilds the panel; later ones (renames,
                // favourites) only the rows, unless the star's own name changed.
                if (old == null || !string.Equals(old.DisplayName, next.DisplayName, StringComparison.Ordinal)) MarkDirty();
                else BuildRows();
            }

            detail.Poll(ctx);
            LiveTick();
        }

        private bool SyncContext()
        {
            var now = GalaxyContext.Get();
            if (ReferenceEquals(now, ctx))
            {
                if ((now != null) != builtWithGalaxy) { MarkDirty(); return true; }
                return false;
            }

            ctx = now;
            view = null;
            preview = null;
            selected = null;
            shownStar = null;
            detail.Clear();
            if (ctx != null) RequestView();
            MarkDirty();
            return true;
        }

        private void LiveTick()
        {
            float now = Time.unscaledTime;
            if (now < nextTick) return;
            int hz = NavigatorSettings.LiveHz;
            nextTick = now + 1f / hz;

            double ut = GalaxyContext.Ut;
            if (utLabel != null && counter.Track(utCell.Update(ut))) utLabel.Set(utCell.Text);
            foreach (var r in live)
            {
                LiveOrbitReadout o = r.Row.Orbit.ReadoutAt(ut);
                if (counter.Track(r.AltitudeCell.Update(o.Altitude))) r.Altitude.Set(r.AltitudeCell.Text);
                if (counter.Track(r.AnomalyCell.Update(BrowseFormat.ToDegrees360(o.TrueAnomaly)))) r.Anomaly.Set(r.AnomalyCell.Text);
            }
            detail.Tick(ctx.Origin.StateAt(ctx.Model, ut), ut, counter);
            counter.EndTick();
        }

        internal override void OnShown()
        {
            if (ctx != null && view == null && !loading) RequestView();
        }
    }
}
