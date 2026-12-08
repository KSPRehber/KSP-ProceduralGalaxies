using System;
using System.Reflection;
using HarmonyLib;
using SentinelMission;

namespace ProceduralGalaxies.StockFixes
{
    /// <summary>
    /// Stock <c>SentinelUtilities.FindInnerAndOuterBodies</c> (KSP 1.12.5, decompile) with the moving root
    /// (<c>Pool/OriginRoot.cs</c>; docs/flying-plan.md R5):
    /// <list type="bullet">
    /// <item>The <c>(double SMA)</c> overload lists the Sun and the bodies orbiting it by semi-major axis, then reads
    /// <c>list[j + 1]</c> for every <c>list[j] &lt;= SMA</c> without a bound check: an SMA beyond the outermost planet indexes
    /// past the end (<c>ArgumentOutOfRangeException</c>, flying plan step 0's R5 probe: a comet beyond Eeloo). Before the root
    /// the pool stars orbiting Kerbol 1e13 m out were in that list and hid the bug.</item>
    /// <item>The <c>(Vessel)</c> and <c>(Orbit)</c> overloads walk <c>referenceBody.orbit.referenceBody</c> up to the Sun: from
    /// a body outside Kerbol's tree (another system, or a ship in the gap orbiting the root) that walk reaches the root, whose
    /// orbit is null.</item>
    /// </list>
    /// The SMA overload's bound check lives in <c>HomeGuard_SentinelBodies</c> (Stars/HomeSystemGuards.cs), which patches
    /// that overload already. The prefixes here stop the walk at the root: outside Kerbol's tree they return false (no inner
    /// and outer planet), which every caller already handles; inside it they hand the SMA to the guarded overload.
    /// </summary>
    internal static class SentinelRootWalk
    {
        private static readonly Type ByRefBody = typeof(CelestialBody).MakeByRefType();

        /// <summary>The semi-major axis about the Sun of <paramref name="reference"/>'s chain, or NaN outside Kerbol's tree.</summary>
        internal static double SunSma(CelestialBody reference, double ownSma)
        {
            CelestialBody sun = Planetarium.fetch != null ? Planetarium.fetch.Sun : null;
            if (reference == null || reference == sun) return ownSma;
            CelestialBody b = reference;
            for (int i = 0; i < 64; i++)
            {
                CelestialBody parent = b.referenceBody;
                if (b.orbit == null || parent == null || parent == b) return double.NaN; // the root, or a star outside Kerbol's tree
                if (parent == sun) return b.orbit.semiMajorAxis;
                b = parent;
            }
            return double.NaN;
        }

        private static bool Outside(ref CelestialBody innerBody, ref CelestialBody outerBody, ref bool result)
        {
            innerBody = outerBody = Planetarium.fetch != null ? Planetarium.fetch.Sun : null;
            result = false;
            return false;
        }

        [HarmonyPatch]
        private static class ByOrbit
        {
            private static MethodBase TargetMethod() =>
                AccessTools.Method(typeof(SentinelUtilities), nameof(SentinelUtilities.FindInnerAndOuterBodies), new[] { typeof(Orbit), ByRefBody, ByRefBody });

            private static bool Prefix(Orbit o, ref CelestialBody innerBody, ref CelestialBody outerBody, ref bool __result)
            {
                if (o == null) return Outside(ref innerBody, ref outerBody, ref __result);
                double sma = SunSma(o.referenceBody, o.semiMajorAxis);
                if (double.IsNaN(sma)) return Outside(ref innerBody, ref outerBody, ref __result);
                __result = SentinelUtilities.FindInnerAndOuterBodies(sma, out innerBody, out outerBody);
                return false;
            }
        }

        [HarmonyPatch]
        private static class ByVessel
        {
            private static MethodBase TargetMethod() =>
                AccessTools.Method(typeof(SentinelUtilities), nameof(SentinelUtilities.FindInnerAndOuterBodies), new[] { typeof(Vessel), ByRefBody, ByRefBody });

            private static bool Prefix(Vessel v, ref CelestialBody innerBody, ref CelestialBody outerBody, ref bool __result)
            {
                if (v == null) return Outside(ref innerBody, ref outerBody, ref __result);
                double ownSma;
                CelestialBody reference;
                if (v.loaded || v.protoVessel == null)
                {
                    if (v.orbit == null) return Outside(ref innerBody, ref outerBody, ref __result);
                    ownSma = v.orbit.semiMajorAxis;
                    reference = v.orbit.referenceBody;
                }
                else
                {
                    OrbitSnapshot snap = v.protoVessel.orbitSnapShot;
                    int idx = snap != null ? snap.ReferenceBodyIndex : -1;
                    if (idx < 0 || idx >= FlightGlobals.Bodies.Count) return Outside(ref innerBody, ref outerBody, ref __result);
                    ownSma = snap.semiMajorAxis;
                    reference = FlightGlobals.Bodies[idx];
                }
                double sma = SunSma(reference, ownSma);
                if (double.IsNaN(sma)) return Outside(ref innerBody, ref outerBody, ref __result);
                __result = SentinelUtilities.FindInnerAndOuterBodies(sma, out innerBody, out outerBody);
                return false;
            }
        }
    }
}
