using System.Collections.Generic;
using ProceduralGalaxies.Core.Ksp;
using UnityEngine;

namespace ProceduralGalaxies.Pool
{
    /// <summary>
    /// Keeps the ProxyStar's orbit line around Kerbol out of KSP's map (owner, 2026-12-03: "this star system's orbiting a
    /// space center"; zoomed out, Kerbol and the KSC marker sit at the centre of that orbit). The orbit is how the pool
    /// places a system, not part of it. Setting the renderer's draw mode to OFF is not enough: stock then only stops
    /// redrawing, and the Vectrosity line keeps its last shape on screen, so the line itself is switched off too, every
    /// frame (one renderer per group: nothing to measure). The star's icon still draws. Every group's ProxyStar is covered
    /// (layout v3: <c>PGSlot00</c> and <c>PGSlot40</c>); a parked one has its line switched off by the reskinner's Hide.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public sealed class ProxyOrbitLine : MonoBehaviour
    {
        // One log line per star per scene. A single "last logged" renderer would log every frame once two stars are shown.
        private readonly HashSet<OrbitRendererBase> logged = new HashSet<OrbitRendererBase>();

        private void LateUpdate()
        {
            // EXPERIMENT exp-root: Kerbol orbits the placeholder root; its line is a placement too.
            if (Experimental.OriginRoot.Body != null && FlightGlobals.Bodies.Count > 0) Hide(FlightGlobals.Bodies[0], "Kerbol");
            foreach (PoolSlot slot in PoolRegistry.Slots)
            {
                if (slot.Definition.Role != SlotRole.ProxyStar || slot.IsParked || slot.Body == null) continue;
                Hide(slot.Body, slot.Definition.InternalName);
            }
        }

        private void Hide(CelestialBody body, string name)
        {
            {
                OrbitDriver d = body.orbitDriver;
                OrbitRendererBase r = d == null ? null : d.Renderer != null ? d.Renderer : d.GetComponent<OrbitRendererBase>();
                if (r == null) return;
                if (r.drawMode != OrbitRendererBase.DrawMode.OFF) r.drawMode = OrbitRendererBase.DrawMode.OFF;
                if (r.OrbitLine != null && r.OrbitLine.active) r.OrbitLine.active = false;
                if (logged.Add(r))
                {
                    Log.Info("Pool: " + name + " orbit line kept off in " + HighLogic.LoadedScene + ".");
                }
            }
        }
    }
}
