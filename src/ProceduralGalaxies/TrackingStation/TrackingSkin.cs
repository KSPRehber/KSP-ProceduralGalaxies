using System;
using KSP.UI.Screens;
using UnityEngine;
using UnityEngine.UI;

namespace ProceduralGalaxies.TrackingStation
{
    /// <summary>
    /// The Tracking Station list's look (docs/ui/ui-design.md, "Exception: the Tracking Station vessel list"): KSP's own IMGUI
    /// skin (<c>HighLogic.Skin</c>: grey bevel buttons, white text) for the header, and stock's own list row sprites, vessel-type
    /// icons and text colours taken from stock's row prefab (<c>SpaceTracking.listItemPrefab</c>, a TrackingStationWidget),
    /// so the rows read as stock's. Anything not found falls back to the skin's box. Built once per scene; main thread.
    /// </summary>
    internal sealed class TrackingSkin : IDisposable
    {
        public GUISkin Skin;
        public GUIStyle Name, Status, StarName, StarTag, BodyLabel, HeaderLabel, Picker, Option, Scope, ScopeOn, InfoName, InfoStatus,
            InfoNote, Empty, BoxTitle, BoxButton, StarBar;

        public Sprite RowBackground, RowSelected, RowHover;
        public Color RowTint = Color.white, RowHoverTint = new Color(1, 1, 1, 0.85f), RowSelectedTint = Color.white;
        public Sprite[] TypeIcons;
        public Color IconColor = Color.white;
        public Texture2D Dot;

        /// <summary>Height of a vessel row, from stock's row prefab when it has one.</summary>
        public float RowHeight = 44;

        public const float StarBarHeight = 24, BodyLabelHeight = 20;

        internal static TrackingSkin Build(SpaceTracking st)
        {
            var s = new TrackingSkin { Skin = HighLogic.Skin };
            GUISkin k = s.Skin;
            Color nameColor = Color.white, statusColor = new Color(0.72f, 0.72f, 0.72f);
            int nameSize = 13, statusSize = 11;

            TrackingStationWidget prefab = st != null ? st.listItemPrefab : null;
            if (prefab != null)
            {
                try
                {
                    // UI-VERIFY: the row background is the toggle's target graphic, the selection its checkmark graphic, and the
                    // hover a sprite swap or a colour tint (whichever the prefab uses).
                    Toggle t = prefab.toggle;
                    if (t != null)
                    {
                        s.RowBackground = (t.targetGraphic as Image)?.sprite;
                        if (t.targetGraphic != null) s.RowTint = t.targetGraphic.color * t.colors.normalColor;
                        s.RowSelected = (t.graphic as Image)?.sprite;
                        if (t.graphic != null) s.RowSelectedTint = t.graphic.color;
                        if (t.transition == Selectable.Transition.SpriteSwap) s.RowHover = t.spriteState.highlightedSprite;
                        else if (t.transition == Selectable.Transition.ColorTint && t.targetGraphic != null)
                            s.RowHoverTint = t.targetGraphic.color * t.colors.highlightedColor;
                    }
                    if (prefab.textName != null)
                    {
                        nameColor = prefab.textName.color;
                        nameSize = Mathf.Clamp(Mathf.RoundToInt(prefab.textName.fontSize), 11, 16);
                    }
                    if (prefab.textStatus != null)
                    {
                        statusColor = prefab.textStatus.color;
                        statusSize = Mathf.Clamp(Mathf.RoundToInt(prefab.textStatus.fontSize), 9, 14);
                    }
                    s.TypeIcons = StockTracking.TypeIcons(prefab.iconSprite);
                    Image icon = StockTracking.IconImage(prefab.iconSprite);
                    if (icon != null) s.IconColor = icon.color;
                    var le = prefab.GetComponent<LayoutElement>();
                    float h = le != null ? Mathf.Max(le.preferredHeight, le.minHeight) : 0;
                    if (h <= 0) h = ((RectTransform)prefab.transform).rect.height;
                    if (h >= 28 && h <= 80) s.RowHeight = h;
                }
                catch (Exception e)
                {
                    Log.Warn("Tracking Station: reading stock's list row look failed (" + e.Message + "); using KSP's skin only.");
                }
            }
            Log.Info("Tracking Station list look: row " + (s.RowBackground != null ? s.RowBackground.name : "skin box") + ", selected " +
                     (s.RowSelected != null ? s.RowSelected.name : "tint") + ", " + (s.TypeIcons?.Length ?? 0) + " type icons, row height " + s.RowHeight);

            s.Name = Text(k.label, nameSize, nameColor, FontStyle.Normal);
            s.Status = Text(k.label, statusSize, statusColor, FontStyle.Normal);
            s.StarName = Text(k.label, 13, Color.white, FontStyle.Bold);
            s.StarTag = Text(k.label, 11, new Color(0.78f, 0.78f, 0.78f), FontStyle.Normal);
            s.StarTag.alignment = TextAnchor.MiddleRight;
            s.BodyLabel = Text(k.label, 11, new Color(0.8f, 0.85f, 0.9f), FontStyle.Normal);
            s.HeaderLabel = Text(k.label, 11, new Color(0.85f, 0.85f, 0.85f), FontStyle.Normal);
            s.InfoName = Text(k.label, 13, Color.white, FontStyle.Bold);
            s.InfoStatus = Text(k.label, 11, statusColor, FontStyle.Normal);
            s.InfoNote = Text(k.label, 11, new Color(0.55f, 0.9f, 0.35f), FontStyle.Normal);
            s.InfoNote.wordWrap = true;
            s.InfoNote.alignment = TextAnchor.UpperLeft;
            s.Empty = Text(k.label, 11, new Color(0.7f, 0.7f, 0.7f), FontStyle.Normal);
            s.Empty.wordWrap = true;
            s.Empty.alignment = TextAnchor.UpperLeft;
            s.BoxTitle = Text(k.label, 12, Color.white, FontStyle.Bold);

            s.Picker = new GUIStyle(k.button) { alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip, wordWrap = false, fontSize = 12 };
            s.Option = new GUIStyle(k.button) { alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip, wordWrap = false, fontSize = 12 };
            s.Scope = new GUIStyle(k.button) { clipping = TextClipping.Clip, wordWrap = false, fontSize = 12 };
            s.ScopeOn = new GUIStyle(s.Scope);
            s.ScopeOn.normal = s.ScopeOn.hover = k.button.active; // pressed look for the chosen scope
            s.BoxButton = new GUIStyle(k.button) { alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip, wordWrap = false, fontSize = 12 };
            s.StarBar = new GUIStyle(k.box) { padding = new RectOffset(0, 0, 0, 0), margin = new RectOffset(0, 0, 0, 0) };

            s.Dot = MakeDot(16);
            return s;
        }

        private static GUIStyle Text(GUIStyle from, int size, Color color, FontStyle style)
        {
            var g = new GUIStyle(from)
            {
                fontSize = size,
                fontStyle = style,
                wordWrap = false,
                clipping = TextClipping.Clip,
                alignment = TextAnchor.MiddleLeft,
                richText = false,
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0),
            };
            g.normal.textColor = g.hover.textColor = g.active.textColor = color;
            return g;
        }

        private static Texture2D MakeDot(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.ARGB32, false) { name = "PG_TrackingDot", hideFlags = HideFlags.HideAndDontSave };
            float r = size / 2f;
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float d = Mathf.Sqrt((x + 0.5f - r) * (x + 0.5f - r) + (y + 0.5f - r) * (y + 0.5f - r));
                    px[y * size + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(r - 0.5f - d + 0.5f) * 255));
                }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }

        /// <summary>Stock's icon for a vessel type (its list's index rule: types past the array use index 2, Unknown).</summary>
        public Sprite IconFor(int vesselType)
        {
            if (TypeIcons == null || TypeIcons.Length == 0) return null;
            return vesselType >= 0 && vesselType < TypeIcons.Length ? TypeIcons[vesselType] : TypeIcons[Math.Min(2, TypeIcons.Length - 1)];
        }

        /// <summary>A sprite in a rect (aspect kept, centred), tinted; for icons.</summary>
        public static void DrawIcon(Rect r, Sprite sprite, Color tint)
        {
            if (sprite == null || sprite.texture == null) return;
            Rect uv;
            if (!TryUv(sprite, out uv, out Rect tr)) return;
            float aspect = tr.height > 0 ? tr.width / tr.height : 1;
            float w = r.width, h = r.height;
            if (w / h > aspect) w = h * aspect;
            else h = w / aspect;
            var at = new Rect(r.x + (r.width - w) / 2, r.y + (r.height - h) / 2, w, h);
            Color old = GUI.color;
            GUI.color = old * tint;
            GUI.DrawTextureWithTexCoords(at, sprite.texture, uv, true);
            GUI.color = old;
        }

        /// <summary>A sprite stretched over a rect, nine-sliced by its border as uGUI's sliced Image draws it; false when it cannot be drawn.</summary>
        public static bool DrawSliced(Rect r, Sprite sprite, Color tint)
        {
            if (sprite == null || sprite.texture == null) return false;
            if (!TryUv(sprite, out Rect uv, out Rect tr)) return false;
            Texture2D tex = sprite.texture;
            Vector4 b = sprite.border; // left, bottom, right, top (pixels)
            Color old = GUI.color;
            GUI.color = old * tint;
            if (b == Vector4.zero)
            {
                GUI.DrawTextureWithTexCoords(r, tex, uv, true);
                GUI.color = old;
                return true;
            }
            float l = Mathf.Min(b.x, r.width / 2), rt = Mathf.Min(b.z, r.width / 2);
            float top = Mathf.Min(b.w, r.height / 2), bottom = Mathf.Min(b.y, r.height / 2);
            float tw = tex.width, th = tex.height;
            float u0 = tr.xMin / tw, u1 = (tr.xMin + b.x) / tw, u2 = (tr.xMax - b.z) / tw, u3 = tr.xMax / tw;
            float v0 = tr.yMin / th, v1 = (tr.yMin + b.y) / th, v2 = (tr.yMax - b.w) / th, v3 = tr.yMax / th;
            float x0 = r.xMin, x1 = r.xMin + l, x2 = r.xMax - rt, x3 = r.xMax;
            float y0 = r.yMin, y1 = r.yMin + top, y2 = r.yMax - bottom, y3 = r.yMax;
            // Screen rows top to bottom map to texture rows top to bottom (v3 → v0).
            Piece(tex, x0, y0, x1, y1, u0, v2, u1, v3);
            Piece(tex, x1, y0, x2, y1, u1, v2, u2, v3);
            Piece(tex, x2, y0, x3, y1, u2, v2, u3, v3);
            Piece(tex, x0, y1, x1, y2, u0, v1, u1, v2);
            Piece(tex, x1, y1, x2, y2, u1, v1, u2, v2);
            Piece(tex, x2, y1, x3, y2, u2, v1, u3, v2);
            Piece(tex, x0, y2, x1, y3, u0, v0, u1, v1);
            Piece(tex, x1, y2, x2, y3, u1, v0, u2, v1);
            Piece(tex, x2, y2, x3, y3, u2, v0, u3, v1);
            GUI.color = old;
            return true;
        }

        private static void Piece(Texture2D tex, float x0, float y0, float x1, float y1, float u0, float v0, float u1, float v1)
        {
            if (x1 - x0 <= 0 || y1 - y0 <= 0) return;
            GUI.DrawTextureWithTexCoords(Rect.MinMaxRect(x0, y0, x1, y1), tex, Rect.MinMaxRect(u0, v0, u1, v1), true);
        }

        private struct SpriteUv
        {
            public bool Ok;
            public Rect Uv, TextureRect;
        }

        // Per sprite, worked out once: OnGUI draws every visible row every repaint.
        private static readonly System.Collections.Generic.Dictionary<Sprite, SpriteUv> uvCache =
            new System.Collections.Generic.Dictionary<Sprite, SpriteUv>();

        private static bool TryUv(Sprite sprite, out Rect uv, out Rect textureRect)
        {
            if (!uvCache.TryGetValue(sprite, out SpriteUv c))
            {
                try
                {
                    Rect tr = sprite.textureRect; // throws for tightly packed atlas sprites
                    Texture2D tex = sprite.texture;
                    c = new SpriteUv { Ok = true, TextureRect = tr, Uv = new Rect(tr.x / tex.width, tr.y / tex.height, tr.width / tex.width, tr.height / tex.height) };
                }
                catch (Exception e)
                {
                    Log.Warn("Tracking Station: sprite " + sprite.name + " cannot be drawn (" + e.Message + ")");
                    c = new SpriteUv { Ok = false };
                }
                uvCache[sprite] = c;
            }
            uv = c.Uv;
            textureRect = c.TextureRect;
            return c.Ok;
        }

        public void Dispose()
        {
            if (Dot != null) UnityEngine.Object.Destroy(Dot);
            Dot = null;
            uvCache.Clear();
        }
    }
}
