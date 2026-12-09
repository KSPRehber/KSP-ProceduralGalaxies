using System;
using System.Collections.Generic;
using System.Threading;
using ProceduralGalaxies.Core.Browse;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;
using TMPro;
using UnityEngine;

namespace ProceduralGalaxies.UI
{
    /// <summary>
    /// The star / body detail pane (ui-design §6.2, and §6.3 "Body detail"), shared by the Galaxy and Favorites
    /// panels. It owns its own subtree inside the panel's right-hand column and rebuilds only that, so a model
    /// arriving from the worker, a rename or a favourite toggle never rebuilds the list beside it.
    ///
    /// Threading: <see cref="Show"/> captures every input on the main thread (generators, the BrowseEdits copy,
    /// the current-system VBID) and builds the <see cref="DetailModel"/> on the thread pool — generating a star
    /// system and, for a body, mapping it with KspMapper. The result comes back through
    /// <see cref="LatestResult{T}"/>, so a stale build (the player clicked another star) is dropped. Nothing
    /// Unity or KSP is touched off the main thread.
    ///
    /// Live fields: <see cref="Tick"/> calls <see cref="DetailModel.FillLive"/> once and pushes each live slot
    /// through its <see cref="LiveCell"/>; a label is written only when its quantised value changed.
    /// </summary>
    internal sealed class DetailPane
    {
        private sealed class Result
        {
            public Vbid Id;
            public DetailModel Model;
            /// <summary>The name a blank rename restores (system proper name, or the catalogue name).</summary>
            public string GeneratedName;
            /// <summary>Set instead of Model when the star or body does not exist.</summary>
            public string Missing;
        }

        private sealed class LiveField
        {
            public Lbl Label;
            public LiveCell Cell;
            public int Slot;
        }

        private readonly Func<NavigatorController> owner;
        private readonly Action onBack;
        private readonly string scrollPrefix;
        private readonly LatestResult<Result> results = new LatestResult<Result>();
        private readonly List<LiveField> live = new List<LiveField>();

        private El root;
        private Result shown;
        private Result pending;
        private Vbid requested;
        private int requestedEdits = -1;
        private int requestedOrigin = -1;
        private int requestedDestination = -1;
        private bool loading;
        private double[] values = new double[8];
        private Fld renameField;
        private string workerError;

        /// <param name="owner">The navigator, for toasts and the typing state.</param>
        /// <param name="onBack">"&lt; Back": the panel drops its selection (and its wide layout).</param>
        /// <param name="scrollPrefix">Prefix of the detail scroll key, so each panel remembers its own.</param>
        public DetailPane(Func<NavigatorController> owner, Action onBack, string scrollPrefix)
        {
            this.owner = owner;
            this.onBack = onBack;
            this.scrollPrefix = scrollPrefix;
        }

        /// <summary>What the pane shows or is loading, or null.</summary>
        public Vbid Id => requested;

        /// <summary>Show a star or a body. Starts a worker build; the pane says "Loading" until it lands.</summary>
        public void Show(GalaxyContext ctx, Vbid id)
        {
            if (ctx == null || id == null) return;
            requested = id;
            Request(ctx);
            RebuildContent();
        }

        /// <summary>Forget the selection (Back, or the galaxy went away).</summary>
        public void Clear()
        {
            requested = null;
            shown = null;
            pending = null;
            results.Request(); // drop anything in flight
            loading = false;
            root = null;
            live.Clear();
        }

        /// <summary>Build into the panel's right-hand column. Called from the panel's Rebuild.</summary>
        public void Build(El parent)
        {
            root = UIF.Box(parent, "Detail").Column(Theme.Space2).Flex(1f, 1f);
            RebuildContent();
        }

        /// <summary>Per frame: pick up a finished build; re-request when the edits or the origin changed.</summary>
        public void Poll(GalaxyContext ctx)
        {
            string err = Interlocked.Exchange(ref workerError, null);
            if (err != null) Log.Error("Detail build failed: " + err);

            if (ctx == null || requested == null) return;

            if (ctx.EditsRevision != requestedEdits || ctx.OriginRevision != requestedOrigin || Navigation.DestinationRevision != requestedDestination)
                Request(ctx);

            if (results.TryTake(out Result r) && r != null && r.Id.Equals(requested))
            {
                loading = false;
                pending = r;
            }

            // A rebuild destroys the rename field mid-edit; wait for the player to finish typing (the same rule
            // SidebarPanel.Tick applies to whole panels).
            var nav = owner();
            if (pending != null && !(nav != null && nav.IsTyping))
            {
                shown = pending;
                pending = null;
                RebuildContent();
            }
        }

        /// <summary>Live tick: one FillLive, then change-only writes.</summary>
        public void Tick(in GalacticState origin, double ut, LiveTickCounter counter)
        {
            var model = shown?.Model;
            if (model == null || live.Count == 0 || root == null || root.Go == null) return;
            if (values.Length < model.LiveSlotCount) values = new double[model.LiveSlotCount];
            model.FillLive(origin, ut, values);
            foreach (var f in live)
            {
                bool changed = f.Cell.Update(values[f.Slot]);
                if (counter != null) counter.Track(changed);
                if (changed) f.Label.Set(f.Cell.Text);
            }
        }

        // ── Worker ──────────────────────────────────────────────────────────

        private void Request(GalaxyContext ctx)
        {
            requestedEdits = ctx.EditsRevision;
            requestedOrigin = ctx.OriginRevision;
            requestedDestination = Navigation.DestinationRevision;
            loading = true;

            // Captured here, on the main thread; the worker sees only immutable Core objects.
            long gen = results.Request();
            Vbid id = requested;
            var edits = ctx.Edits;
            var stars = ctx.Stars;
            var systems = ctx.Systems;
            var mapper = ctx.MapperFor(requested);
            var regions = ctx.Regions;
            var parameters = ctx.Parameters;
            var model = ctx.Model;
            Vbid currentSystem = ctx.CurrentSystem;
            Vbid destination = Navigation.Destination;
            ulong seed = ctx.Seed;

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    if (gen != results.Current) return; // superseded before it started
                    var r = BuildModel(id, seed, edits, stars, systems, mapper, regions, parameters, model, currentSystem, destination);
                    results.Offer(gen, r);
                }
                catch (Exception e)
                {
                    Interlocked.Exchange(ref workerError, e.ToString());
                }
            });
        }

        /// <summary>Worker thread. Pure Core calls only.</summary>
        private static Result BuildModel(Vbid id, ulong seed, BrowseEdits edits, Core.Generation.SectorGenerator stars, SystemGenerator systems,
            KspMapper mapper, Core.Generation.RegionMap regions, Core.Generation.GalaxyParameters parameters, GalacticOrbitModel model,
            Vbid currentSystem, Vbid destination)
        {
            var r = new Result { Id = id };
            if (id.Seed != seed)
            {
                r.Missing = "This belongs to another galaxy.";
                return r;
            }
            // Generated stars and the galactic centre through the shared resolver (deep-sky plan DS9).
            if (!GalaxyObjects.TryStar(stars, id, out StarRecord star) || star == null ||
                !GalaxyObjects.TrySystem(stars, systems, regions, id, out StarSystemData system) || system == null)
            {
                r.Missing = "This star does not exist at this save's star density.";
                return r;
            }

            if (id.Depth > 0)
            {
                var view = SystemView.Build(system, mapper.Map(system), edits);
                var body = BodyDetail.Build(view, id);
                if (body != null)
                {
                    r.Model = body;
                    // SystemView passes the generated name as the row's catalogue name.
                    r.GeneratedName = body.Row.CatalogName;
                    return r;
                }
                // Not a KSP body (the mapper dropped it): show its star instead of an empty pane.
            }

            r.Model = StarDetail.Build(star, system, edits, parameters, model, regions, currentSystem, destination);
            r.GeneratedName = system.DisplayName;
            return r;
        }

        // ── Building ────────────────────────────────────────────────────────

        private void RebuildContent()
        {
            // The panel may have rebuilt without the detail column (Back), destroying the old root.
            if (root == null || root.Go == null) return;
            root.ClearChildren();
            live.Clear();
            renameField = null;

            var head = UIF.Box(root, "Head").Row(Theme.Space2).H(26);
            UIF.Button(head, "< Back", () => onBack?.Invoke(), BtnStyle.Ghost, 24).E.W(62);
            UIF.Grow(head);

            var model = shown != null && requested != null && shown.Id.Equals(requested) ? shown.Model : null;
            if (model == null)
            {
                if (shown != null && shown.Missing != null && shown.Id.Equals(requested) && !loading)
                    UIF.Notice(root, shown.Missing, "It stays in the save in case the galaxy changes back.");
                else
                    UIF.Muted(root, "Loading", Theme.FontSm);
                return;
            }

            if (model.ContextLine != null)
                UIF.Muted(head, model.ContextLine).Ellipsis().E.PrefW(0).Flex(1f);

            UIF.ScrollView(root, out El body, scrollPrefix + model.VbidText).Flex(1f, 1f);
            var card = UIF.Card(body, "Card").Column(Theme.Space3).Pad(Theme.Space4);

            BuildBadges(card, model);

            var titles = UIF.Box(card, "Title").Column(2);
            UIF.Label(titles, model.Title, Theme.FontXl).Bold().Body();
            UIF.Muted(titles, model.CatalogueLine).Body();

            BuildRename(card, model);

            var ctx = GalaxyContext.Get();
            bool fav = ctx != null && ctx.Edits.IsFavorite(model.Id);
            Vbid id = model.Id;
            string title = model.Title;
            UIF.Switch(card, "Favorite", model.FavoriteHint, fav, on => SetFavorite(id, on, title));

            foreach (var section in model.Sections)
            {
                UIF.Divider(card);
                if (!string.IsNullOrEmpty(section.Heading)) UIF.Muted(card, section.Heading);
                BuildFieldGrid(card, section.Fields);
            }

            if (model.Notes.Count > 0)
            {
                UIF.Divider(card);
                foreach (var note in model.Notes) UIF.Muted(card, note).Body();
            }

            BuildVbidStrip(card, model.VbidText);

            // ui-design §6.2: [View system] [Show on map], then the travel action (navigation service, P5 step 6).
            BuildActions(card, model);

            // Fill the live cells now rather than on the next tick, so the fields are never blank.
            var c = GalaxyContext.Get();
            if (c != null)
            {
                double ut = GalaxyContext.Ut;
                Tick(c.Origin.StateAt(c.Model, ut), ut, null);
            }
        }

        private void BuildActions(El card, DetailModel model)
        {
            Vbid id = model.Id;
            Vbid starId = new Vbid(id.Seed, id.Sector, id.StarIndex);
            var actions = UIF.Box(card, "Actions").Row(Theme.Space2).H(28);
            if (model is StarDetail)
                UIF.Button(actions, "View system", () => owner()?.ShowPanel<SystemPanel>()?.Preview(starId), BtnStyle.Secondary, 28).E.W(110);
            UIF.Button(actions, "Show on map", () =>
            {
                string why = Navigation.ShowOnMap(id);
                if (why != null) owner()?.Toast("Cannot open the map", why);
            }, BtnStyle.Secondary, 28).E.W(110);

            if (!(model is StarDetail star) || star.TravelActionLabel == null) return;
            var travel = UIF.Box(card, "Travel").Row(Theme.Space2).H(28);
            if (star.IsDestination)
            {
                UIF.Button(travel, "Clear destination", () =>
                {
                    Navigation.ClearDestination();
                    owner()?.Toast("Destination cleared", "");
                }, BtnStyle.Secondary, 28).E.W(140);
            }
            else
            {
                string title = model.Title;
                UIF.Button(travel, "Set as travel destination", () =>
                {
                    string why = Navigation.SetDestination(starId);
                    if (why != null) owner()?.Toast("Not set", why);
                    else owner()?.Toast("Destination set", title + ". Travel planning comes with the next milestone.");
                }, BtnStyle.Primary, 28).E.W(190);
            }
        }

        private static void BuildBadges(El card, DetailModel model)
        {
            var row = UIF.Box(card, "Badges").Row(Theme.Space2).H(22);
            foreach (var b in model.Badges)
            {
                switch (b.Style)
                {
                    case DetailBadgeStyle.StarClass:
                        UIF.Badge(row, b.Text, model is StarDetail sd ? GalaxyPalette.Star(sd.Star.SpectralClass) : Theme.MutedForeground);
                        break;
                    case DetailBadgeStyle.BodyKind:
                        UIF.Badge(row, b.Text, model is BodyDetail bd && bd.Row.Kind.HasValue ? BodyColor(bd.Row.Kind.Value) : GalaxyPalette.BodyMoon);
                        break;
                    case DetailBadgeStyle.Primary:
                        UIF.Badge(row, b.Text, Theme.Primary);
                        break;
                    case DetailBadgeStyle.Info:
                        UIF.Badge(row, b.Text, Theme.Status("info"));
                        break;
                    default:
                        UIF.Badge(row, b.Text, Theme.MutedForeground, Theme.Secondary);
                        break;
                }
            }
            UIF.Grow(row);
        }

        private void BuildRename(El card, DetailModel model)
        {
            var ctx = GalaxyContext.Get();
            // Renamed means "has a custom name in the layer", not DetailModel.IsRenamed: a star with a generated
            // proper name differs from its catalogue name without the player having renamed anything.
            string custom = ctx?.Edits.CustomName(model.Id);

            var block = UIF.Box(card, "Rename").Column(Theme.Space1);
            UIF.Muted(block, "DISPLAY NAME");
            var row = UIF.Box(block, "Field").Row(Theme.Space2).H(30);
            renameField = UIF.TextField(row, custom ?? "", model.RenamePlaceholder, 30);
            renameField.E.PrefW(0).Flex(1f);
            var field = renameField;
            Vbid id = model.Id;
            renameField.OnSubmit(t => Rename(id, t));
            UIF.Button(row, "Rename", () => Rename(id, field.Text), BtnStyle.Primary, 30).E.W(76);
            UIF.Muted(block, model.RenameHint).Body();

            if (custom != null)
            {
                var again = UIF.Box(block, "Restore").Row(0).H(24);
                UIF.Button(again, "Restore original name", () => Rename(id, null), BtnStyle.Ghost, 24).E.W(170);
                UIF.Grow(again);
            }
        }

        private void BuildFieldGrid(El card, IReadOnlyList<DetailField> fields)
        {
            for (int i = 0; i < fields.Count; i += 2)
            {
                var row = UIF.Box(card, "Fields").Row(Theme.Space4).ChildAlign(TextAnchor.UpperLeft);
                BuildField(row, fields[i]);
                if (i + 1 < fields.Count) BuildField(row, fields[i + 1]);
                else UIF.Box(row, "Empty").PrefW(0).Flex(1f);
            }
        }

        private void BuildField(El row, DetailField f)
        {
            var cell = UIF.Box(row, "Field").Column(1).PrefW(0).Flex(1f);
            UIF.Muted(cell, f.Label.ToUpperInvariant()).Ellipsis();
            var value = UIF.Label(cell, f.Value, Theme.FontSm).Body();
            // UI-VERIFY: wrapped values inside a Row of two flexible Columns get their height from the width the
            // row assigned (the Column-then-measure order UIF.Lbl.Body relies on); confirm nothing clips.
            if (f.IsLive && f.Live.HasValue)
                live.Add(new LiveField { Label = value, Cell = new LiveCell(f.Live.Value), Slot = f.LiveSlot });
        }

        private void BuildVbidStrip(El card, string vbid)
        {
            var strip = UIF.Box(card, "Vbid").Column(Theme.Space1).Pad(Theme.Space2)
                           .Bg(Theme.Alpha(Theme.Muted, 0.5f), Theme.RadiusSm, Theme.Border);
            var head = UIF.Box(strip, "Head").Row(Theme.Space2).H(22);
            UIF.Muted(head, "VBID");
            UIF.Grow(head);
            UIF.Button(head, "Copy", () => Copy(vbid), BtnStyle.Ghost, 22, Theme.Space1).E.W(48);

            // A read-only field rather than a label, so the text can be selected with the mouse (§4 "Info strip").
            var text = UIF.TextField(strip, vbid, null, 24);
            var tmp = text.E.Go.GetComponent<TMP_InputField>();
            if (tmp != null)
            {
                tmp.readOnly = true;
                tmp.textComponent.fontSize = Theme.FontXs;
            }
            else
            {
                var legacy = text.E.Go.GetComponent<UnityEngine.UI.InputField>();
                if (legacy != null) legacy.readOnly = true;
            }
            // UI-VERIFY: a readOnly TMP_InputField still takes focus (so the navigator's text lock engages while
            // it is selected) and still allows drag-select + Ctrl+C on KSP's TMP build.
        }

        // ── Actions (main thread: button handlers) ──────────────────────────

        private void Rename(Vbid id, string text)
        {
            var ctx = GalaxyContext.Get();
            if (ctx?.Layer == null || shown == null || !id.Equals(shown.Model?.Id)) return;
            var outcome = EditActions.Rename(ctx.Layer, id, text, shown.GeneratedName);
            if (!outcome.Changed) return;
            Toast(outcome);
            // The layer's Changed event bumps the context's revision; Poll re-requests and rebuilds once the field
            // has lost focus. Nothing materialized is renamed here: pushing bodyDisplayName to a live CelestialBody
            // belongs to the swap code, which is out of this file's reach.
        }

        private void SetFavorite(Vbid id, bool on, string name)
        {
            var ctx = GalaxyContext.Get();
            if (ctx?.Layer == null) return;
            var outcome = EditActions.SetFavorite(ctx.Layer, id, on, name);
            if (outcome.Changed) Toast(outcome);
        }

        private void Copy(string text)
        {
            GUIUtility.systemCopyBuffer = text;
            owner()?.Toast("Copied", text);
        }

        private void Toast(EditOutcome outcome)
        {
            if (outcome.ToastTitle != null) owner()?.Toast(outcome.ToastTitle, outcome.ToastMessage ?? "");
        }

        /// <summary>Body-type pip colour (GalaxyPalette's four body tokens).</summary>
        public static Color BodyColor(BodyKind kind)
        {
            switch (kind)
            {
                case BodyKind.GasGiant:
                case BodyKind.HotJupiter:
                    return GalaxyPalette.BodyGas;
                case BodyKind.Ice:
                case BodyKind.IceGiant:
                case BodyKind.MiniNeptune:
                case BodyKind.IcyMoon:
                    return GalaxyPalette.BodyIce;
                case BodyKind.Moon:
                    return GalaxyPalette.BodyMoon;
                default:
                    return GalaxyPalette.BodyRocky;
            }
        }
    }
}
