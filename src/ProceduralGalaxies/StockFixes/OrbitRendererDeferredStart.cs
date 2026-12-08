using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace ProceduralGalaxies.StockFixes
{
    /// <summary>
    /// R10 (real-scale step 2): an orbit renderer whose GameObject first becomes active in a scene without a map view (the
    /// Space Center, the editors, the main menu) runs stock's <c>OrbitRenderer.Start</c> there, and
    /// <c>OrbitRendererBase.MakeLine</c> throws on <c>MapView.OrbitLinesMaterial</c> (null without a map view). The renderer
    /// is left half built for the rest of the session: no map object, no nodes. Pool bodies are hidden by deactivating their
    /// GameObjects and shown again by activating them, so a slot that was hidden before its renderer ever started starts it
    /// wherever it is first shown; with the moving root that happened at the Space Center on every save load (663 exceptions
    /// in one career run, 27 on a sandbox load).
    /// <para>The prefix leaves such a Start for later, and the first scene with a map view runs it, once the GameObject is
    /// active. Until then the renderer draws nothing: <c>DrawOrbit</c> returns without a line and <c>DrawNodes</c> without
    /// attached nodes. Stock's own path is untouched: with a map view, or before scaled space exists (stock's Start returns
    /// early then), the original runs.</para>
    /// M1-VERIFY: Unity counts a Start skipped by a Harmony prefix as called and never calls it again; the map view exists in
    /// the Tracking Station and in flight only (decompile 1.12.5: <c>MapView.OrbitLinesMaterial</c> is null when
    /// <c>MapView.fetch</c> is).
    /// </summary>
    [HarmonyPatch(typeof(OrbitRenderer), "Start")]
    internal static class OrbitRendererDeferredStart
    {
        private static readonly List<OrbitRenderer> deferred = new List<OrbitRenderer>();
        private static readonly MethodInfo StartMethod = AccessTools.Method(typeof(OrbitRenderer), "Start");
        private static bool running;

        /// <summary>Renderers waiting for a scene with a map view (dev routes).</summary>
        internal static int Waiting => deferred.Count;

        /// <summary>Starts left for later this session, and starts run later (dev routes).</summary>
        internal static int DeferredTotal { get; private set; }
        internal static int RunTotal { get; private set; }

        private static bool Prefix(OrbitRenderer __instance)
        {
            if (running || __instance == null || MapView.fetch != null || ScaledSpace.Instance == null) return true;
            if (!deferred.Contains(__instance))
            {
                deferred.Add(__instance);
                DeferredTotal++;
            }
            return false;
        }

        /// <summary>Runs the left-over Starts of active renderers once a map view exists. Cheap when nothing waits.</summary>
        internal static void RunDeferred()
        {
            if (deferred.Count == 0 || MapView.fetch == null || StartMethod == null) return;
            running = true;
            try
            {
                for (int i = deferred.Count - 1; i >= 0; i--)
                {
                    OrbitRenderer r = deferred[i];
                    if (r == null) { deferred.RemoveAt(i); continue; }
                    // A hidden body's renderer waits until it is shown: a line made now would be drawn once and stay.
                    if (!r.gameObject.activeInHierarchy) continue;
                    deferred.RemoveAt(i);
                    try
                    {
                        StartMethod.Invoke(r, null);
                        RunTotal++;
                    }
                    catch (Exception e)
                    {
                        Log.Warn("OrbitRendererDeferredStart: " + r.name + "'s orbit renderer did not start: " + (e.InnerException ?? e).Message);
                    }
                }
            }
            finally
            {
                running = false;
            }
        }
    }

    /// <summary>Runs <see cref="OrbitRendererDeferredStart.RunDeferred"/> in every scene; it does nothing without a map view.</summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    internal sealed class OrbitRendererDeferredStartRunner : MonoBehaviour
    {
        private void LateUpdate() => OrbitRendererDeferredStart.RunDeferred();
    }
}
