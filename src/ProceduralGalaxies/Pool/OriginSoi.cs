using System;
using System.Reflection;
using HarmonyLib;
using ProceduralGalaxies.Core.Flight;
using ProceduralGalaxies.Core.Orbits;

namespace ProceduralGalaxies.Pool
{
    /// <summary>
    /// R22, MG12: the sphere-of-influence test for vessels on rails in each body's own frame. Stock decides which body an
    /// on-rails vessel orbits each frame (<c>OrbitDriver.UpdateOrbit</c> in UPDATE mode → <c>CheckDominantBody(referenceBody.position
    /// + pos)</c> → <c>FlightGlobals.getMainBody</c>, from the root since <see cref="OriginRoot"/>, → <c>inSOI</c>: world
    /// position minus each body's world position, against its sphere). With the root D away from a system those world
    /// positions carry the root's double step (65-262 km at 1.5e21 m, up to 1.3e8 m at 1e24 m): a Gilly orbiter 6 km inside
    /// the sphere's edge was seen outside it with the root 3e20 m from Kerbol, and stock rewrote it into an Eve orbit for good;
    /// at 1e24 m every visit flipped 18 orbiters. The prefix makes the same decision (<see cref="SoiFrame"/>: from the root
    /// down, into the first child whose sphere holds the vessel, strictly inside) from the orbits' own relative positions,
    /// exact at any distance, and then does what stock does with it (<c>RecalculateOrbit</c>, which for an on-rails vessel
    /// finds the crossing time and rewrites the orbit from relative state vectors).
    /// <para>Loaded vessels keep stock's world test: they are near the active vessel, which the root's rule keeps near the
    /// root's anchor, where world positions are fine (and their <c>CoMD</c> is the physics position stock should judge).</para>
    /// <para>Bodies are read through their orbit drivers' <c>pos</c> (the relative position the driver last wrote, the same
    /// update that set <c>position</c>), so the test sees the bodies where stock's would, and costs no orbit solving.
    /// M1-VERIFY: <c>UpdateOrbit</c> is the only caller of <c>CheckDominantBody</c>, and in UPDATE mode it passes
    /// <c>referenceBody.position + pos</c> right after <c>updateFromParameters</c> (decompile 1.12.5); the prefix acts only on
    /// exactly that argument and leaves any other call to stock.</para>
    /// Main thread only.
    /// </summary>
    internal static class OriginSoi
    {
        /// <summary>Whether the prefix is in place (else stock's world test runs, R22 open).</summary>
        internal static bool Patched { get; private set; }

        /// <summary>Dev switch for comparisons in game: off, stock's world test decides as before. Never changed by the product.</summary>
        internal static bool Enabled = true;

        /// <summary>On-rails tests made here, since startup (dev readout).</summary>
        internal static long Checks;

        /// <summary>Changes of body decided here (stock then logs "On-Rails SOI Transition").</summary>
        internal static long Transitions;

        /// <summary>Tests left to stock because the vessel's body is not under the root (a broken tree).</summary>
        internal static long Fallbacks;

        internal static void Install(Harmony h)
        {
            try
            {
                MethodInfo m = AccessTools.Method(typeof(OrbitDriver), nameof(OrbitDriver.CheckDominantBody), new[] { typeof(Vector3d) });
                if (m == null)
                {
                    Log.Error("OriginSoi: OrbitDriver.CheckDominantBody(Vector3d) not found; on-rails SOI tests stay in world positions (R22).");
                    return;
                }
                h.Patch(m, prefix: new HarmonyMethod(AccessTools.Method(typeof(OriginSoi), nameof(CheckDominantBodyPrefix))));
                Patched = true;
                Log.Info("OriginSoi: on-rails SOI tests in each body's own frame (R22).");
            }
            catch (Exception e)
            {
                Log.Error("OriginSoi: the CheckDominantBody patch failed; on-rails SOI tests stay in world positions (R22). " + e);
            }
        }

        private static bool CheckDominantBodyPrefix(OrbitDriver __instance, Vector3d refPos, ref bool __result)
        {
            if (!Enabled) return true;
            CelestialBody main = MainBodyOnRails(__instance, refPos);
            if ((object)main == null) return true;
            Checks++;
            __result = false;
            if (!ReferenceEquals(main, __instance.orbit.referenceBody) && !FlightGlobals.overrideOrbit)
            {
                Transitions++;
                __instance.RecalculateOrbit(main);
                __result = true;
            }
            return false;
        }

        /// <summary>
        /// The body an on-rails vessel's driver is in the sphere of, from relative positions; null when this is not stock's
        /// on-rails call (<paramref name="refPos"/> other than <c>referenceBody.position + pos</c>), the driver is not a
        /// vessel's in UPDATE mode, or the body is not under the root.
        /// </summary>
        internal static CelestialBody MainBodyOnRails(OrbitDriver d, Vector3d refPos)
        {
            CelestialBody root = OriginRoot.Body;
            if ((object)root == null || (object)d == null || d.updateMode != OrbitDriver.UpdateMode.UPDATE || (object)d.vessel == null) return null;
            Orbit o = d.orbit;
            CelestialBody r = o?.referenceBody;
            if ((object)r == null) return null;
            Vector3d at = r.position + d.pos;
            if (at.x != refPos.x || at.y != refPos.y || at.z != refPos.z) return null;
            CelestialBody main = SoiFrame.MainBody<CelestialBody, BodyTree>(default, root, r, new Double3(d.pos.x, d.pos.y, d.pos.z));
            if ((object)main == null) Fallbacks++;
            return main;
        }

        /// <summary>KSP's bodies as <see cref="SoiFrame"/> reads them: parents and children, offsets from the orbit drivers.</summary>
        private struct BodyTree : ISoiTree<CelestialBody>
        {
            public CelestialBody Parent(CelestialBody body)
            {
                OrbitDriver d = body.orbitDriver;
                return d != null ? d.orbit?.referenceBody : null;
            }

            public int ChildCount(CelestialBody body) => body.orbitingBodies != null ? body.orbitingBodies.Count : 0;

            public CelestialBody Child(CelestialBody body, int index) => body.orbitingBodies[index];

            public Double3 OffsetFromParentM(CelestialBody body)
            {
                OrbitDriver d = body.orbitDriver;
                if ((object)d == null) return Double3.Zero;
                Vector3d p = d.pos;
                return new Double3(p.x, p.y, p.z);
            }

            public double SphereOfInfluenceM(CelestialBody body) => body.sphereOfInfluence;
        }
    }
}
