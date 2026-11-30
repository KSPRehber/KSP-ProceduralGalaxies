using System;
using System.Collections.Generic;
using System.Threading;
using ProceduralGalaxies.Core.Browse;
using ProceduralGalaxies.Core.Model;
using UnityEngine;

namespace ProceduralGalaxies.UI
{
    /// <summary>
    /// The Favorites tab (ui-design §6.4): every favourite star and body, grouped by sector, with a live distance;
    /// a click opens the shared <see cref="DetailPane"/>. Not virtualized: the delta layer is small.
    ///
    /// Threading: <see cref="FavoritesView.Build"/> runs on the thread pool — it generates each favourite's star
    /// and, for bodies, its system — from a BrowseEdits copy, the generators and the origin captured on the main
    /// thread. The result returns through <see cref="LatestResult{T}"/>; only then are the rows rebuilt, on the
    /// main thread, inside this panel's own scroll content (the panel itself rebuilds only for selection/layout).
    ///
    /// Per tick: one origin state and one StarMotion + LiveCell per favourite row; labels change only when the
    /// quantised distance does.
    /// </summary>
    internal sealed class FavoritesPanel : SidebarPanel
    {
        private sealed class RowLive
        {
            public FavoriteRow Row;
            public Lbl Distance;
            public readonly LiveCell Cell = new LiveCell(LiveFormat.LightYears);
        }

        private readonly LatestResult<FavoritesView> results = new LatestResult<FavoritesView>();
        private readonly LiveTickCounter counter = new LiveTickCounter();
        private readonly List<RowLive> live = new List<RowLive>();
        private readonly DetailPane detail;

        private GalaxyContext ctx;
        private bool builtWithGalaxy;
        private FavoriteKindFilter kind = FavoriteKindFilter.All;
        private FavoriteSort sort = FavoriteSort.Distance;
        private Vbid selected;

        private FavoritesView view;
        private bool loading;
        private int viewEdits = -1, viewOrigin = -1;
        private string workerError;
        private float nextTick;

        private El rows;
        private El chips;
        private Lbl savedLabel;

        public FavoritesPanel()
        {
            detail = new DetailPane(() => Owner, CloseDetail, "favdetail:");
        }

        public override string Title => "Favorites";

        internal override bool WantsWide => builtWithGalaxy && selected != null;

        protected override void Rebuild()
        {
            rows = chips = null;
            savedLabel = null;
            live.Clear();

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
            var head = UIF.Box(col, "Head").Row(Theme.Space2).H(26);
            UIF.Label(head, "Favorites", Theme.FontBase).Bold();
            UIF.Grow(head);
            savedLabel = UIF.Muted(head, view != null ? view.SavedText : "");

            chips = UIF.Box(col, "Chips").Row(Theme.Space1).H(24);
            BuildChips();

            UIF.ScrollView(col, out El content, "favorites").Flex(1f, 1f);
            rows = content;
            BuildRows();

            UIF.Muted(col, ctx.OriginLabel).Ellipsis().E.H(16);
        }

        private void BuildChips()
        {
            if (chips == null) return;
            chips.ClearChildren();
            Chip(chips, "All", kind == FavoriteKindFilter.All, () => SetKind(FavoriteKindFilter.All)).E.W(56);
            Chip(chips, "Stars", kind == FavoriteKindFilter.Stars, () => SetKind(FavoriteKindFilter.Stars)).E.W(56);
            Chip(chips, "Bodies", kind == FavoriteKindFilter.Bodies, () => SetKind(FavoriteKindFilter.Bodies)).E.W(64);
            UIF.Grow(chips);
            Chip(chips, "Distance", sort == FavoriteSort.Distance, () => SetSort(FavoriteSort.Distance)).E.W(72);
            Chip(chips, "Name", sort == FavoriteSort.Name, () => SetSort(FavoriteSort.Name)).E.W(56);
        }

        private static Btn Chip(El parent, string text, bool on, Action onClick)
        {
            var b = UIF.Button(parent, text, onClick, on ? BtnStyle.Selected : BtnStyle.Ghost, 24, 0);
            b.Label.Size(Theme.FontXs);
            if (!on) b.Label.Color(Theme.MutedForeground);
            return b;
        }

        /// <summary>(Re)fill the scroll content from <see cref="view"/>. Main thread; a few dozen widgets.</summary>
        private void BuildRows()
        {
            if (rows == null || rows.Go == null) return;
            rows.ClearChildren();
            live.Clear();
            if (savedLabel != null) savedLabel.Set(view != null ? view.SavedText : "");

            if (view == null)
            {
                UIF.Muted(rows, loading ? "Loading" : "", Theme.FontSm);
                return;
            }

            if (view.VisibleCount == 0)
                UIF.Notice(rows, "No favorites here yet.", "Use the star on any row, or the Favorite switch on a detail page.");

            foreach (var group in view.Groups)
            {
                var gh = UIF.Box(rows, "GroupHeader").Row(Theme.Space2).Pad(Theme.Space2, Theme.Space2, 0, 0).H(24);
                UIF.Muted(gh, group.Header).Bold();
                UIF.Grow(gh);
                UIF.Muted(gh, BrowseFormat.Count(group.Rows.Count));

                var card = UIF.Card(rows, "Group").Column(0);
                for (int i = 0; i < group.Rows.Count; i++)
                {
                    if (i > 0) UIF.Divider(card);
                    BuildRow(card, group.Rows[i]);
                }
            }

            if (view.HiddenText != null) UIF.Muted(rows, view.HiddenText).Body();

            // Fill the distances now, not on the next tick.
            nextTick = 0f;
        }

        private void BuildRow(El card, FavoriteRow r)
        {
            bool isSel = selected != null && selected.Equals(r.Id);
            Vbid id = r.Id;
            var row = UIF.ClickableRow(card, () => Select(id), isSel)
                         .Row(Theme.Space2).Pad(Theme.Space2, Theme.Space2, 0, 0).ChildAlign(TextAnchor.MiddleLeft).H(44);

            Color pip = r.BodyKind.HasValue ? DetailPane.BodyColor(r.BodyKind.Value) : GalaxyPalette.Star(r.Star.SpectralClass);
            UIF.Node(row, "Pip").Dot(pip, 8).Raycast(false);

            var text = UIF.Box(row, "Text").Column(2).PrefW(0).Flex(1f);
            UIF.Label(text, r.Name, Theme.FontSm, isSel ? Theme.AccentForeground : (Color?)null).Bold(isSel).Ellipsis();
            UIF.Muted(text, r.SubLine).Ellipsis();

            var nums = UIF.Box(row, "Numbers").Column(2).W(110);
            var dist = UIF.Label(nums, "", Theme.FontSm).Align(TextAlign.Right);
            UIF.Muted(nums, r.Sector.ToString()).Align(TextAlign.Right);

            string name = r.Name;
            UIF.IconButton(row, Sprites.Star(Theme.Primary, 14), () => Unfavorite(id, name), BtnStyle.Ghost, 24, 14);

            live.Add(new RowLive { Row = r, Distance = dist });
            // UI-VERIFY: a 44 px ClickableRow with a Row group of Column children; the two-line text column must
            // keep both Ellipsis labels at full line height (MinH-not-H rule from Lbl.Ellipsis).
        }

        // ── Actions ─────────────────────────────────────────────────────────

        private void SetKind(FavoriteKindFilter k)
        {
            if (k == kind) return;
            kind = k;
            BuildChips();
            RequestView();
        }

        private void SetSort(FavoriteSort s)
        {
            if (s == sort) return;
            sort = s;
            BuildChips();
            RequestView();
        }

        private void Select(Vbid id)
        {
            if (ctx == null || id == null) return;
            bool wasWide = selected != null;
            selected = id;
            detail.Show(ctx, id);
            if (!wasWide) MarkDirty();
            else BuildRows(); // move the outline; the list is a few dozen rows
        }

        private void CloseDetail()
        {
            selected = null;
            detail.Clear();
            MarkDirty();
        }

        private void Unfavorite(Vbid id, string name)
        {
            if (ctx?.Layer == null) return;
            var o = EditActions.SetFavorite(ctx.Layer, id, false, name);
            // The layer change bumps the context's revision and Poll re-requests the view.
            if (o.Changed && o.ToastTitle != null) Owner?.Toast(o.ToastTitle, o.ToastMessage ?? "");
        }

        // ── Worker ──────────────────────────────────────────────────────────

        private void RequestView()
        {
            if (ctx == null) return;
            viewEdits = ctx.EditsRevision;
            viewOrigin = ctx.OriginRevision;
            loading = true;

            long gen = results.Request();
            var edits = ctx.Edits;
            var stars = ctx.Stars;
            var systems = ctx.Systems;
            var origin = ctx.Origin;
            var model = ctx.Model;
            var k = kind;
            var s = sort;
            double ut = GalaxyContext.Ut;

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    if (gen != results.Current) return;
                    results.Offer(gen, FavoritesView.Build(edits, stars, systems, k, s, origin, model, ut));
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
                Log.Error("Favorites build failed: " + err);
                loading = false;
            }

            if (SyncContext() || ctx == null) return;

            if (ctx.EditsRevision != viewEdits || ctx.OriginRevision != viewOrigin) RequestView();

            if (results.TryTake(out FavoritesView next) && next != null)
            {
                loading = false;
                view = next;
                // A rebuild of the rows would not touch a text field (there is none in the list), so no typing
                // deferral is needed here; the detail pane defers its own.
                BuildRows();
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
            selected = null;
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
            var origin = ctx.Origin.StateAt(ctx.Model, ut);
            var v = view;
            if (v != null)
            {
                // The view was built against this origin unless a rebuild is in flight; its distances use the
                // view's model, the same one the context hands out.
                foreach (var r in live)
                {
                    bool changed = counter.Track(r.Cell.Update(v.Live(r.Row, origin, ut).DistanceLy));
                    if (changed) r.Distance.Set(r.Cell.Text);
                }
            }
            detail.Tick(origin, ut, counter);
            counter.EndTick();
        }

        internal override void OnShown()
        {
            if (ctx != null && view == null && !loading) RequestView();
        }
    }
}
