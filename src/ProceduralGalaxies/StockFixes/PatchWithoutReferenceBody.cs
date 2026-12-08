using HarmonyLib;

namespace ProceduralGalaxies.StockFixes
{
    /// <summary>
    /// Stock <c>PatchedConics._CalculatePatch</c> checks <c>p.referenceBody != null</c> in its encounter loop but then reads
    /// <c>p.referenceBody.sphereOfInfluence</c> in its escape check without one, so a patch with no reference body throws
    /// a NullReferenceException (logged by stock's own catch). With the moving root that happened once on a Jump home in
    /// real-scale step 2's regressions (<c>fly2.py</c> round 2, <c>trips.GToHome.jump</c>), as the traveller's orbit was
    /// written on arrival: a patch was solved in the frame its orbit had no body yet. A patch with no body cannot be solved
    /// anyway: it ends there as a final patch, as stock's own start of the method sets it, and the next solve (a frame later,
    /// with the body set) is ordinary.
    /// M1-VERIFY: <c>_CalculatePatch</c>'s result tells the solver whether another patch follows (decompile 1.12.5:
    /// <c>PatchedConicSolver</c> stops adding patches when it is false).
    /// </summary>
    [HarmonyPatch(typeof(PatchedConics), nameof(PatchedConics._CalculatePatch))]
    internal static class PatchWithoutReferenceBody
    {
        private static int logged;

        private static bool Prefix(Orbit p, Orbit nextPatch, ref bool __result)
        {
            if (p == null || p.referenceBody != null) return true;
            p.activePatch = true;
            p.nextPatch = nextPatch;
            p.patchEndTransition = Orbit.PatchTransitionType.FINAL;
            p.closestEncounterLevel = Orbit.EncounterSolutionLevel.NONE;
            p.numClosePoints = 0;
            __result = false;
            if (logged++ < 3) Log.Warn("PatchWithoutReferenceBody: a patch with no reference body ended as final (stock would throw).");
            return false;
        }
    }
}
