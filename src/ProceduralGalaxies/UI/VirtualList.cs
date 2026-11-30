using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace ProceduralGalaxies.UI
{
    /// <summary>
    /// A virtualized vertical list (ui-design §5.1): fixed row height, a pool of
    /// <c>ceil(viewport / rowHeight) + 4</c> rows recycled by <c>slot = index % pool</c>, a ScrollRect whose content
    /// is sized by hand (no LayoutGroup, no ContentSizeFitter), and the thin 6 px scrollbar from §4.
    ///
    /// The list rebuilds itself, not the panel: <see cref="SetCount"/> swaps the row count and rebinds only the
    /// visible slots; a slot is bound only when the index it shows changes. Rows are built once with UIF, so their
    /// sprites and labels are in Sprites' binding list and UIF's label registry and survive scene loads.
    ///
    /// Live values are the caller's: it walks <see cref="SlotCount"/> / <see cref="IndexOfSlot"/> /
    /// <see cref="RowOfSlot"/> on its own timer and writes only what changed.
    ///
    /// Main thread only, like every Unity object it holds.
    /// </summary>
    internal sealed class VirtualList<TRow> where TRow : class
    {
        /// <summary>Width of the scrollbar and the gutter reserved for it on the right.</summary>
        private const float BarWidth = 6f;
        private const float BarGutter = 8f;

        /// <summary>
        /// Smallest handle, as a fraction of the track. A 20 000-row list would otherwise get a handle of
        /// viewport/content ≈ 0.0007 of the track — less than a pixel, impossible to grab.
        /// </summary>
        private const float MinHandle = 0.06f;

        /// <summary>Rows bound above and below the visible window (two each side, §5.1).</summary>
        private const int Overscan = 2;

        private sealed class Slot
        {
            public El Root;
            public TRow Row;
            public GameObject Outline;
            public int Index = -1;
            public bool Active = true;
            public float Y = float.NaN;
        }

        /// <summary>Remembered offsets in pixels, per logical list (same idea as ScrollMemory, see below).</summary>
        private static readonly Dictionary<string, float> memory = new Dictionary<string, float>();

        private readonly float rowHeight;
        private readonly Func<El, TRow> build;
        private readonly Action<TRow, int> bind;
        private readonly Action<int> onClick;
        private readonly string key;
        private readonly List<Slot> pool = new List<Slot>();

        private readonly ScrollRect sr;
        private readonly RectTransform viewport;
        private readonly El content;
        private readonly Scrollbar bar;
        private bool barShown = true;
        private bool barGuard;

        private int count;
        private int selected = -1;
        private float pendingOffset = -1f;

        /// <summary>The element to size in the parent's layout (usually <c>.Flex(1, 1)</c>).</summary>
        public El View { get; }

        /// <param name="parent">Where the list goes (a Column; give <see cref="View"/> a flexible height).</param>
        /// <param name="rowHeight">Fixed row height in canvas px.</param>
        /// <param name="scrollKey">
        /// Logical identity for the remembered scroll offset ("galaxy:12.-3.0"). Not UIF.ScrollView's ScrollMemory:
        /// that one gives up after six frames of zero content height, and a list whose rows arrive from a worker
        /// 50-100 ms after the rebuild would be restored to the top every time.
        /// </param>
        /// <param name="build">Builds one pooled row's children into the given row root and returns its view object.</param>
        /// <param name="bind">Fills a row for a list index. Called only when the slot's index changes.</param>
        /// <param name="onClick">A click on the row (not on a button inside it), with the bound index.</param>
        public VirtualList(El parent, float rowHeight, string scrollKey, Func<El, TRow> build, Action<TRow, int> bind, Action<int> onClick)
        {
            this.rowHeight = rowHeight;
            this.build = build;
            this.bind = bind;
            this.onClick = onClick;
            key = scrollKey;

            View = UIF.Node(parent, "VirtualList");
            sr = View.Add<ScrollRect>();
            sr.horizontal = false;
            sr.vertical = true;
            sr.movementType = ScrollRect.MovementType.Clamped;
            sr.inertia = false;
            sr.scrollSensitivity = 24f; // UIF.ScrollView's value
            // Driven by hand in Update: ScrollRect's own scrollbar link sizes the handle to viewport/content with
            // no minimum (see MinHandle).
            sr.verticalScrollbar = null;

            var vp = UIF.Root("Viewport", View.Rt).Stretch(0, BarGutter, 0, 0);
            vp.Add<RectMask2D>();
            // Invisible raycast catcher, as in UIF.ScrollView: without it the wheel over a gap between rows falls
            // through to the panel ground, an ancestor, and never reaches this ScrollRect.
            var catcher = vp.Add<Image>();
            catcher.color = new Color(0f, 0f, 0f, 0f);
            catcher.raycastTarget = true;
            viewport = vp.Rt;

            content = UIF.Root("Content", vp.Rt);
            content.Rt.anchorMin = new Vector2(0f, 1f);
            content.Rt.anchorMax = new Vector2(1f, 1f);
            content.Rt.pivot = new Vector2(0.5f, 1f);
            content.Rt.offsetMin = Vector2.zero;
            content.Rt.offsetMax = Vector2.zero;
            content.Rt.sizeDelta = new Vector2(0f, 0f);

            sr.viewport = viewport;
            sr.content = content.Rt;
            sr.onValueChanged.AddListener(_ => Layout());

            // Thin scrollbar: no track, a 6 px Selected-grey handle (§4). Radius 3, not RadiusSm: a 6 px wide
            // 9-slice with 6 px corners has no middle to stretch.
            var barEl = UIF.Root("Scrollbar", View.Rt);
            barEl.Rt.anchorMin = new Vector2(1f, 0f);
            barEl.Rt.anchorMax = new Vector2(1f, 1f);
            barEl.Rt.pivot = new Vector2(1f, 0.5f);
            barEl.Rt.sizeDelta = new Vector2(BarWidth, 0f);
            barEl.Rt.anchoredPosition = Vector2.zero;
            var area = UIF.Root("SlidingArea", barEl.Rt).Stretch();
            var handle = UIF.Root("Handle", area.Rt).Bg(Theme.Selected, 3).Raycast(true);
            handle.Rt.sizeDelta = Vector2.zero;
            bar = barEl.Add<Scrollbar>();
            bar.handleRect = handle.Rt;
            bar.targetGraphic = handle.Image;
            bar.transition = Selectable.Transition.None;
            bar.direction = Scrollbar.Direction.BottomToTop;
            bar.onValueChanged.AddListener(OnBarMoved);
            // UI-VERIFY: Scrollbar drag on a 6 px handle with no track graphic; the handle is the only raycast
            // target, which should still route the drag to the Scrollbar (its parent chain).
        }

        public int Count => count;

        /// <summary>The highlighted index (2 px Primary outline), or -1.</summary>
        public int SelectedIndex => selected;

        public float RowHeight => rowHeight;

        // ── Slots, for the caller's live tick ───────────────────────────────

        public int SlotCount => pool.Count;

        /// <summary>The list index a slot shows, or -1 when it is parked.</summary>
        public int IndexOfSlot(int slot) => pool[slot].Active ? pool[slot].Index : -1;

        public TRow RowOfSlot(int slot) => pool[slot].Row;

        // ── Scroll position ─────────────────────────────────────────────────

        /// <summary>Current offset from the top, in pixels.</summary>
        public float Offset => pendingOffset >= 0f ? pendingOffset : Mathf.Max(0f, content.Rt.anchoredPosition.y);

        /// <summary>The first (partly) visible index; with <see cref="OffsetWithinFirst"/> it pins a row to a pixel.</summary>
        public int FirstVisibleIndex => Mathf.Clamp(Mathf.FloorToInt(Offset / rowHeight), 0, Mathf.Max(0, count - 1));

        public float OffsetWithinFirst => Offset - FirstVisibleIndex * rowHeight;

        /// <summary>The offset remembered for this list's key (0 when none).</summary>
        public float RememberedOffset => key != null && memory.TryGetValue(key, out float y) ? y : 0f;

        /// <summary>Drop the remembered offset for a key, so that list opens at the top next time.</summary>
        public static void Forget(string listKey)
        {
            if (listKey != null) memory.Remove(listKey);
        }

        /// <summary>
        /// Swap in a new row count and rebind every visible slot (the rows behind the indices may all be different).
        /// <paramref name="offset"/> is where to scroll to, in pixels; applied once the viewport has a height.
        /// </summary>
        public void SetCount(int newCount, float offset)
        {
            count = Mathf.Max(0, newCount);
            content.Rt.sizeDelta = new Vector2(0f, count * rowHeight);
            foreach (var s in pool) s.Index = -1;
            pendingOffset = Mathf.Max(0f, offset);
            ApplyPendingOffset();
            Layout();
        }

        /// <summary>Rebind every visible slot without changing the count (names or favourites changed).</summary>
        public void Rebind()
        {
            foreach (var s in pool) s.Index = -1;
            Layout();
        }

        /// <summary>Move the outline. Rebinds the two affected slots so the caller can restyle the name.</summary>
        public void SetSelected(int index)
        {
            if (index == selected) return;
            int old = selected;
            selected = index;
            foreach (var s in pool)
                if (s.Index >= 0 && (s.Index == old || s.Index == index)) s.Index = -1;
            Layout();
        }

        /// <summary>Scroll so <paramref name="index"/> is in view (centred), if it is not already.</summary>
        public void Reveal(int index)
        {
            if (index < 0 || index >= count) return;
            float view = viewport.rect.height;
            float top = index * rowHeight;
            float at = Offset;
            if (view > 0f && top >= at && top + rowHeight <= at + view) return;
            pendingOffset = Mathf.Max(0f, top - Mathf.Max(0f, view * 0.5f - rowHeight * 0.5f));
            ApplyPendingOffset();
            Layout();
        }

        /// <summary>
        /// Per frame, from the panel's Poll: grow the pool to the viewport, apply a deferred offset, drive the
        /// scrollbar. A handful of comparisons when nothing changed.
        /// </summary>
        public void Update()
        {
            float view = viewport.rect.height;
            if (view <= 0f) return; // not laid out yet (first frame after a rebuild)

            int need = Mathf.CeilToInt(view / rowHeight) + Overscan * 2;
            if (need > pool.Count)
            {
                while (pool.Count < need) pool.Add(MakeSlot());
                // The slot of index i is i % pool.Count, so every mapping just changed.
                foreach (var s in pool) s.Index = -1;
                Layout();
            }

            if (pendingOffset >= 0f)
            {
                ApplyPendingOffset();
                Layout();
            }

            UpdateBar(view);
        }

        // ── Internals ───────────────────────────────────────────────────────

        private void ApplyPendingOffset()
        {
            float view = viewport.rect.height;
            if (view <= 0f) return; // keep it pending: clamping against a zero viewport would lose it
            float max = Mathf.Max(0f, count * rowHeight - view);
            float y = Mathf.Clamp(pendingOffset, 0f, max);
            pendingOffset = -1f;
            var p = content.Rt.anchoredPosition;
            if (!Mathf.Approximately(p.y, y)) content.Rt.anchoredPosition = new Vector2(p.x, y);
            // UI-VERIFY: ScrollRect.Clamped re-clamps in its LateUpdate against its own bounds; a hand-set
            // anchoredPosition inside [0, content - viewport] should be left alone.
        }

        private void Layout()
        {
            // Not while empty: a list waiting for its first rows from a worker would record 0 over the offset
            // it is about to restore.
            if (key != null && pendingOffset < 0f && count > 0) memory[key] = Offset;

            int p = pool.Count;
            if (p == 0) return;

            int first = Mathf.Max(0, Mathf.FloorToInt(Offset / rowHeight) - Overscan);
            for (int i = first; i < first + p; i++)
            {
                var s = pool[i % p];
                if (i >= count)
                {
                    if (s.Active)
                    {
                        s.Root.Go.SetActive(false);
                        s.Active = false;
                    }
                    s.Index = -1;
                    continue;
                }

                if (!s.Active)
                {
                    s.Root.Go.SetActive(true);
                    s.Active = true;
                }

                if (s.Index == i) continue;
                s.Index = i;

                float y = -i * rowHeight;
                if (!Mathf.Approximately(s.Y, y))
                {
                    s.Y = y;
                    s.Root.Rt.anchoredPosition = new Vector2(0f, y);
                }

                bool sel = i == selected;
                if (s.Outline.activeSelf != sel) s.Outline.SetActive(sel);
                bind(s.Row, i);
            }
        }

        private Slot MakeSlot()
        {
            var slot = new Slot();
            // UIF.ClickableRow's sprites (rest transparent, hover Muted@.4, pressed Muted@.8) so pooled rows look
            // exactly like built ones. RadiusSm because these rows sit on the list host, not inside a card.
            slot.Root = UIF.ClickableRow(content, () => { if (slot.Index >= 0) onClick?.Invoke(slot.Index); }, false, Theme.RadiusSm);
            var rt = slot.Root.Rt;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.sizeDelta = new Vector2(0f, rowHeight);
            rt.anchoredPosition = new Vector2(0f, 0f);

            slot.Row = build(slot.Root);

            // Selection is a 2 px Primary@.85 outline (ui-design §2.1 "Row selected"). An overlay toggled with
            // SetActive rather than a sprite-state swap on the row: Sprites.Refresh re-applies each Image's
            // *original* binding after a scene load, so a swapped state would silently revert, and re-binding on
            // every selection change would grow the binding list. Last child, so it paints over the row's content.
            var outline = UIF.Root("Selected", rt).Stretch();
            var img = outline.Add<Image>();
            img.raycastTarget = false;
            Sprites.Bind(img, Sprites.Rounded(Theme.Alpha(Theme.Primary, 0f), Theme.RadiusSm,
                                              Theme.Alpha(Theme.Primary, 0.85f), Theme.BorderWidthSelected));
            slot.Outline = outline.Go;
            slot.Outline.SetActive(false);
            return slot;
        }

        private void UpdateBar(float view)
        {
            float total = count * rowHeight;
            bool need = total > view + 0.5f;
            if (need != barShown)
            {
                barShown = need;
                bar.gameObject.SetActive(need);
            }
            if (!need) return;

            float size = Mathf.Clamp(view / total, MinHandle, 1f);
            float value = 1f - Mathf.Clamp01(Offset / (total - view));
            barGuard = true;
            if (!Mathf.Approximately(bar.size, size)) bar.size = size;
            if (!Mathf.Approximately(bar.value, value)) bar.SetValueWithoutNotify(value);
            barGuard = false;
        }

        private void OnBarMoved(float value)
        {
            if (barGuard) return;
            float view = viewport.rect.height;
            float total = count * rowHeight;
            if (view <= 0f || total <= view) return;
            pendingOffset = (1f - Mathf.Clamp01(value)) * (total - view);
            ApplyPendingOffset();
            Layout();
        }
    }

    /// <summary>Anchor placement for pooled row children, which have no LayoutGroup to place them (§5.1).</summary>
    internal static class RowPlace
    {
        /// <summary>Stretch between the row's edges with pixel insets on each side, measured from the given anchors.</summary>
        public static void Span(El e, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            var rt = e.Rt;
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = offsetMin;
            rt.offsetMax = offsetMax;
        }

        /// <summary>A fixed-size box pinned at a point of the row (anchor = pivot), offset by <paramref name="pos"/>.</summary>
        public static void Pin(El e, Vector2 anchor, Vector2 pos, Vector2 size)
        {
            var rt = e.Rt;
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = anchor;
            rt.sizeDelta = size;
            rt.anchoredPosition = pos;
        }
    }
}
