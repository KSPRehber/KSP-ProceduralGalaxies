using System.Collections.Generic;
using HarmonyLib;
using KSP.UI.Screens.DebugToolbar.Screens.Cheats;
using ProceduralGalaxies.Pool;

namespace ProceduralGalaxies.StockFixes
{
    /// <summary>
    /// Keeps bodies that are not places to go (<see cref="NonTravelBodies"/>: the root and parked pool slots) out of the
    /// stock cheat menu's body pickers (Alt+F12, Cheats: Set Orbit and Set Position). Both screens step an index through
    /// <c>FlightGlobals.Bodies</c> with a back and a forward button (decompile 1.12.5: <c>SetOrbit</c>/<c>SetPosition</c>,
    /// private <c>selectedBody</c>, <c>OnBodyBackClick</c>/<c>OnBodyForwardClick</c>, then <c>SetSelectedBodyText</c>). The
    /// postfixes keep stepping the same way past non-travel bodies, and the set buttons refuse one that became non-travel
    /// after it was picked (a system unloaded with the menu open). The body list itself is untouched.
    /// M1-VERIFY: the two screens are the only cheat-menu body pickers in 1.12.5 (the old IMGUI <c>DebugToolbar</c>'s orbit
    /// editor is not reachable from Alt+F12; <c>CheatsCareer</c> and <c>HackGravity</c> iterate bodies without offering them).
    /// </summary>
    internal static class CheatMenuBodies
    {
        private static readonly AccessTools.FieldRef<SetOrbit, int> OrbitIndex = AccessTools.FieldRefAccess<SetOrbit, int>("selectedBody");
        private static readonly AccessTools.FieldRef<SetPosition, int> PositionIndex = AccessTools.FieldRefAccess<SetPosition, int>("selectedBody");

        /// <summary>From <paramref name="index"/>, the next body in <paramref name="step"/>'s direction that is a place to go.</summary>
        internal static int Skip(int index, int step)
        {
            var bodies = FlightGlobals.Bodies;
            if (bodies == null || bodies.Count == 0) return index;
            int count = bodies.Count;
            int i = ((index % count) + count) % count;
            for (int n = 0; n < count; n++)
            {
                if (!NonTravelBodies.Is(bodies[i])) return i;
                i = ((i + step) % count + count) % count;
            }
            return index; // every body non-travel: leave it
        }

        private static bool Refuse(CelestialBody body, string what)
        {
            if (!NonTravelBodies.Is(body)) return false;
            ScreenMessages.PostScreenMessage(what + ": " + body.bodyName + " is not a place to go; pick another body.", 4f, ScreenMessageStyle.UPPER_CENTER);
            return true;
        }

        [HarmonyPatch(typeof(SetOrbit), "OnBodyBackClick")]
        private static class OrbitBack
        {
            private static void Postfix(SetOrbit __instance)
            {
                OrbitIndex(__instance) = Skip(OrbitIndex(__instance), -1);
                Traverse.Create(__instance).Method("SetSelectedBodyText").GetValue();
            }
        }

        [HarmonyPatch(typeof(SetOrbit), "OnBodyForwardClick")]
        private static class OrbitForward
        {
            private static void Postfix(SetOrbit __instance)
            {
                OrbitIndex(__instance) = Skip(OrbitIndex(__instance), 1);
                Traverse.Create(__instance).Method("SetSelectedBodyText").GetValue();
            }
        }

        [HarmonyPatch(typeof(SetOrbit), "OnSetOrbitClick")]
        private static class OrbitSet
        {
            private static bool Prefix(SetOrbit __instance) => !Refuse(__instance.SelectedBody, "Set Orbit");
        }

        [HarmonyPatch(typeof(SetPosition), "OnBodyBackClick")]
        private static class PositionBack
        {
            private static void Postfix(SetPosition __instance)
            {
                PositionIndex(__instance) = Skip(PositionIndex(__instance), -1);
                Traverse.Create(__instance).Method("SetSelectedBodyText").GetValue();
                Traverse.Create(__instance).Method("CheckForHiddenElements").GetValue();
            }
        }

        [HarmonyPatch(typeof(SetPosition), "OnBodyForwardClick")]
        private static class PositionForward
        {
            private static void Postfix(SetPosition __instance)
            {
                PositionIndex(__instance) = Skip(PositionIndex(__instance), 1);
                Traverse.Create(__instance).Method("SetSelectedBodyText").GetValue();
                Traverse.Create(__instance).Method("CheckForHiddenElements").GetValue();
            }
        }

        [HarmonyPatch(typeof(SetPosition), "OnSetPositionClick")]
        private static class PositionSet
        {
            private static bool Prefix(SetPosition __instance) => !Refuse(__instance.SelectedBody, "Set Position");
        }

        /// <summary>For the dev route: the bodies the pickers can reach, in order (index, bodyName, displayName).</summary>
        internal static List<object[]> Reachable()
        {
            var list = new List<object[]>();
            var bodies = FlightGlobals.Bodies;
            if (bodies == null) return list;
            for (int i = 0; i < bodies.Count; i++)
                if (!NonTravelBodies.Is(bodies[i])) list.Add(new object[] { i, bodies[i].bodyName, bodies[i].displayName });
            return list;
        }
    }
}
