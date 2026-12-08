using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Pool;
using UnityEngine;

namespace ProceduralGalaxies.GalaxyMap
{
    /// <summary>
    /// A black hole's marker on KSP's own map (flight map view and the Tracking Station): the same dark disc in a faint violet
    /// ring that the galaxy map's HUD draws for black holes (deep-sky B-3), over every shown pool star that gives no light.
    /// <para>Owner, 2026-12-08: "black holes do not have the ease of view orbs on them rn, they fade away". Zooming into a
    /// black hole's system loaded in KSP hands the view over to KSP's map, where nothing marked it: the body is black, pool
    /// stars have no map icon, and Singularity's shadow is a few pixels until the camera is close. The galaxy map's marker
    /// went away with the galaxy map. This one sits at the same place and size, so the hand-over shows no change. With
    /// Singularity it gives way once the lensed shadow is larger on screen than the marker; without Singularity the black body
    /// is invisible against space, so it stays at every distance.</para>
    /// Main thread only. Slots are registered by <see cref="ScaledLooks"/> when a star's look is applied or restored.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    internal sealed class DarkStarMapMarkers : MonoBehaviour
    {
        /// <summary>The marker's size in UI pixels, as the galaxy map HUD's (<c>GalaxyMapHud.DarkMarkerSize</c>).</summary>
        internal const float SizePx = 12;

        /// <summary>With Singularity: the marker fades out as the shadow's apparent radius grows from this many pixels to twice as many.</summary>
        private const float GiveWayFromPx = 5;

        /// <summary>Singularity's shadow is about this many body radii across on screen (a Schwarzschild shadow: 2.6 R).</summary>
        private const float ShadowRadii = 2.6f;

        private static readonly HashSet<PoolSlot> dark = new HashSet<PoolSlot>();
        private static Texture2D tex;

        /// <summary>Dev: the markers drawn on the last repaint (slot name, screen x, y from the top, alpha).</summary>
        internal static readonly List<(string slot, float x, float y, float alpha)> Last = new List<(string, float, float, float)>();

        /// <summary>A star's look was applied to <paramref name="slot"/>: marked when it gives no light, unmarked otherwise.</summary>
        internal static void Set(PoolSlot slot, KspBodySpec spec)
        {
            if (slot == null) return;
            if (spec?.Star != null && !StarColor.Emits(spec.Star.Kind)) dark.Add(slot);
            else dark.Remove(slot);
        }

        /// <summary>The slot's look was restored (parked): no marker.</summary>
        internal static void Remove(PoolSlot slot)
        {
            if (slot != null) dark.Remove(slot);
        }

        private static bool MapShown =>
            (HighLogic.LoadedScene == GameScenes.TRACKSTATION || (HighLogic.LoadedSceneIsFlight && MapView.MapIsEnabled)) &&
            !GalaxyMapMode.IsOpen;

        // UI-VERIFY: a 12 px dark disc with a faint violet ring over KSP's map reads as the galaxy map's black-hole marker.
        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            Last.Clear();
            if (dark.Count == 0 || !MapShown) return;
            Camera cam = PlanetariumCamera.Camera;
            if (cam == null) return;
            float size = SizePx * Mathf.Max(0.5f, GameSettings.UI_SCALE);
            float focal = Screen.height / 2f / Mathf.Tan(cam.fieldOfView * Mathf.Deg2Rad / 2f);
            bool lensing = Compat.SingularityBlackHoles.Active;
            Texture2D t = Marker();
            foreach (PoolSlot slot in dark)
            {
                CelestialBody b = slot.Body;
                if (b == null || slot.IsParked || b.scaledBody == null || !b.scaledBody.activeInHierarchy) continue;
                Vector3 at = ScaledSpace.LocalToScaledSpace(b.position);
                Vector3 screen = cam.WorldToScreenPoint(at);
                if (!(screen.z > 0) || float.IsNaN(screen.x) || float.IsNaN(screen.y)) continue;
                // With Singularity its shadow takes over as it grows past the marker; without it the black body is invisible
                // against space, so the marker stays at every distance.
                float alpha = 1f;
                if (lensing)
                {
                    float shadowPx = (float)(b.Radius * ScaledSpace.InverseScaleFactor) / Math.Max(screen.z, 1e-6f) * focal * ShadowRadii;
                    alpha = 1f - Mathf.SmoothStep(0f, 1f, (shadowPx - GiveWayFromPx) / GiveWayFromPx);
                }
                if (alpha < 0.01f) continue;
                float x = screen.x, y = Screen.height - screen.y;
                if (x < -size || y < -size || x > Screen.width + size || y > Screen.height + size) continue;
                Color old = GUI.color;
                GUI.color = new Color(1, 1, 1, alpha);
                GUI.DrawTexture(new Rect(x - size / 2f, y - size / 2f, size, size), t);
                GUI.color = old;
                Last.Add((b.name, x, y, alpha));
            }
        }

        /// <summary>The marker: a dark disc with a thin violet ring, as the galaxy map HUD's (anti-aliased, 48 px).</summary>
        private static Texture2D Marker()
        {
            if (tex != null) return tex;
            const int n = 48;
            float r = n / 2f, ring = n / SizePx; // one HUD pixel of ring at the marker's size
            var fill = new Color(0.01f, 0.01f, 0.02f, 0.92f);
            var stroke = new Color(0.62f, 0.52f, 0.78f, 0.85f);
            var px = new Color[n * n];
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    float d = Mathf.Sqrt((i + 0.5f - r) * (i + 0.5f - r) + (j + 0.5f - r) * (j + 0.5f - r));
                    float outside = Mathf.Clamp01(d - (r - 1f));          // anti-aliased outer edge
                    float inRing = Mathf.Clamp01(d - (r - 1f - ring));    // 0 inside the fill, 1 in the ring
                    Color c = Color.Lerp(fill, stroke, inRing);
                    c.a *= 1f - outside;
                    px[j * n + i] = c;
                }
            tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "PG black-hole map marker", wrapMode = TextureWrapMode.Clamp };
            tex.SetPixels(px);
            tex.Apply(false, true);
            return tex;
        }
    }
}
