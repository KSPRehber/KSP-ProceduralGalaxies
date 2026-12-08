using System;
using System.Collections.Generic;
using System.Reflection;
using Contracts;
using FinePrint.Utilities;
using HarmonyLib;
using ProceduralGalaxies.Pool;
using SentinelMission;

namespace ProceduralGalaxies.Stars
{
    /// <summary>
    /// M2 §5 (docs/m2-plan.md): keeps the pool slots out of home-system contracts and Sentinel. The ProxyStar orbits
    /// Kerbol, so stock code that walks Kerbol's tree or the body list treats the slots as home-system bodies.
    /// <list type="bullet">
    /// <item><b>Shown</b> slots leak through Kerbol's <c>orbitingBodies</c> (solar extents, "next unreached" bodies,
    /// Grand Tour children).</item>
    /// <item><b>Hidden</b> slots still leak. They stay in <c>FlightGlobals.Bodies</c> and
    /// <c>PSystemManager.localBodies</c>, and the ProxyStar keeps its orbit, so its <c>referenceBody</c> is still Kerbol
    /// (Sentinel's inner/outer search). Their progress nodes also stay reached after a visit, so "reached body" contract
    /// lists include them.</item>
    /// </list>
    /// Policy for M2: no contract or Sentinel target is ever a pool body, shown or hidden, in either system. Whether
    /// foreign systems should get contracts is an open question for the owner (m2-plan); revisit these filters then.
    /// <para>
    /// Every patch here only removes pool bodies from a stock result or input and falls back to stock if it throws.
    /// The filtered methods are called only from contract and Sentinel code (checked across the 1.12.5 decompile).
    /// </para>
    /// <para>
    /// Not patched, on purpose:
    /// <list type="bullet">
    /// <item><c>FlightGlobals.GetCometPerturber</c>. It returns the first body with <c>isCometPerturber</c>. The slots
    /// have the flag cleared (PoolInjector) and come after every stock body. Its <c>GetMidSystemPlanet</c> fallback runs
    /// only when <c>FlightGlobals.fetch</c> is null, and it would throw on Kerbol's null orbit anyway.</item>
    /// <item>UI lists: the maneuver planner targets (<c>TransferTypeSimple.ValidCelestialBodies</c>), the alarm clock
    /// target list and the Delta-V app's body dropdown, which is mapped to <c>FlightGlobals.Bodies</c> by index.</item>
    /// <item>Count-based effects of hidden slots: <c>ProgressUtilities.GetProgressLevel</c> counts reached slots, and
    /// <c>ExplorationContract</c> compares reached bodies against <c>FlightGlobals.Bodies.Count / 2</c>.</item>
    /// <item><c>PartTest</c> with <c>useProgressForBodies = False</c> (stock launch clamps and escape tower). It lists
    /// every body, but their <c>_NotHome</c> situation constraint is 0, so a slot destination gets no situation.</item>
    /// </list>
    /// </para>
    /// </summary>
    // M1-VERIFY: a stock body (probably Jool) has isCometPerturber set, so comets never reach GetMidSystemPlanet and
    // FlightGlobals.GetCometPerturber() is never a slot (print its bodyName in pg /status with a system shown).
    internal static class HomeSystemGuards
    {
        /// <summary>Dev switch for before/after checks. When false, every patch here runs stock code unchanged.</summary>
        internal static bool Enabled = true;

        private static readonly Dictionary<string, int> hits = new Dictionary<string, int>();
        private static readonly HashSet<string> logged = new HashSet<string>();

        /// <summary>How often each guard has kept a pool body out, by site, for dev readouts.</summary>
        internal static IReadOnlyDictionary<string, int> Hits => hits;

        /// <summary>True for a pool slot body. If the lookup fails, the body counts as stock (stock behaviour).</summary>
        internal static bool IsPool(CelestialBody body)
        {
            try
            {
                return body != null && (PoolRegistry.IsPoolBody(body) || OriginRoot.IsOrigin(body));
            }
            catch (Exception e)
            {
                Failed("PoolRegistry.IsPoolBody", e);
                return false;
            }
        }

        /// <summary>Removes pool bodies from a list that stock just built for the caller.</summary>
        internal static void RemovePool(List<CelestialBody> list, string site)
        {
            if (list == null || list.Count == 0) return;
            int removed = list.RemoveAll(IsPool);
            if (removed > 0) Hit(site, removed);
        }

        internal static void Hit(string site, int count)
        {
            hits.TryGetValue(site, out int n);
            hits[site] = n + count;
            if (logged.Add("hit " + site))
                Log.Info("Home guard: kept pool bodies out of " + site + " (logged once; later hits are only counted).");
        }

        internal static void Failed(string site, Exception e)
        {
            if (logged.Add("fail " + site)) Log.Warn("Home guard " + site + " failed, stock code runs: " + e);
        }

        /// <summary>For Prepare(): warns once and skips the patch if its target method is missing.</summary>
        internal static bool Found(MethodBase method, string what)
        {
            if (method != null) return true;
            if (logged.Add("missing " + what)) Log.Warn("Home guard not applied: " + what + " not found.");
            return false;
        }
    }

    /// <summary>
    /// <c>CelestialUtilities.GetSolarExtents</c> returns the largest apoapsis among Kerbol's children. With the ProxyStar
    /// shown that is about <see cref="PoolLayout.ProxyDistanceM"/>. It feeds <c>OrbitUtilities.GenerateApsides</c> (every
    /// solar orbit that Satellite, Recover Asset, Vessel Repair and Orbital Construction contracts generate) and Sentinel's
    /// <c>GetMinimumOrbitalSpeed</c> (asteroid retrograde burn allowance). The prefix runs the same loop without pool bodies.
    /// </summary>
    [HarmonyPatch]
    internal static class HomeGuard_SolarExtents
    {
        private const string Site = "CelestialUtilities.GetSolarExtents";
        private static MethodBase target;

        private static bool Prepare()
        {
            target ??= AccessTools.Method(typeof(CelestialUtilities), nameof(CelestialUtilities.GetSolarExtents), Type.EmptyTypes);
            return HomeSystemGuards.Found(target, Site + "()");
        }

        private static MethodBase TargetMethod() => target;

        private static bool Prefix(ref double __result)
        {
            if (!HomeSystemGuards.Enabled) return true;
            try
            {
                List<CelestialBody> children = Planetarium.fetch.Sun.orbitingBodies;
                double extent = 0.0;
                bool skipped = false;
                for (int i = children.Count - 1; i >= 0; i--)
                {
                    CelestialBody b = children[i];
                    if (HomeSystemGuards.IsPool(b))
                    {
                        skipped = true;
                        continue;
                    }
                    Orbit o = b.orbit;
                    if (o != null && o.ApR > extent) extent = o.ApR;
                }
                if (!skipped) return true; // no slot among Kerbol's children (hidden): stock gives the same answer
                __result = extent;
                HomeSystemGuards.Hit(Site, 1);
                return false;
            }
            catch (Exception e)
            {
                HomeSystemGuards.Failed(Site, e);
                return true;
            }
        }
    }

    /// <summary>
    /// <c>SentinelUtilities.FindInnerAndOuterBodies(double SMA, ...)</c> finds the two bodies whose orbits bracket a
    /// solar SMA. It collects every body in <c>FlightGlobals.Bodies</c> whose <c>referenceBody</c> is Kerbol, so it picks
    /// up the ProxyStar even when the slot is hidden. A Sentinel beyond Eeloo then gets the ProxyStar as its outer body
    /// and spawns asteroids at its SMA ±10% (<c>SentinelScenario.SentinelAsteroidOrbit</c>). Every Sentinel inner/outer
    /// lookup (scan check, part menu, asteroid orbit, contract focus) goes through this overload.
    /// <para>
    /// The prefix runs the same search without pool bodies. One deliberate difference: for an SMA at or beyond the
    /// outermost planet, stock indexes past the end of its list and throws <c>ArgumentOutOfRangeException</c>. The prefix
    /// returns stock's own "no bracket" answer instead (false, Kerbol, outermost planet). Every caller handles false:
    /// the Sentinel cannot scan, and the asteroid orbit is left as is.
    /// </para>
    /// </summary>
    [HarmonyPatch]
    internal static class HomeGuard_SentinelBodies
    {
        private const string Site = "SentinelUtilities.FindInnerAndOuterBodies";
        private static MethodBase target;

        private static bool Prepare()
        {
            target ??= AccessTools.Method(typeof(SentinelUtilities), nameof(SentinelUtilities.FindInnerAndOuterBodies),
                new[] { typeof(double), typeof(CelestialBody).MakeByRefType(), typeof(CelestialBody).MakeByRefType() });
            return HomeSystemGuards.Found(target, Site + "(double, out CelestialBody, out CelestialBody)");
        }

        private static MethodBase TargetMethod() => target;

        private static bool Prefix(
            [HarmonyArgument(0)] double sma,
            [HarmonyArgument(1)] ref CelestialBody innerBody,
            [HarmonyArgument(2)] ref CelestialBody outerBody,
            ref bool __result)
        {
            if (!HomeSystemGuards.Enabled) return true;
            try
            {
                CelestialBody root = Planetarium.fetch.Sun;
                // Stock: a Dictionary keyed by SMA (Kerbol at 0), keys sorted. SortedList throws on a duplicate key
                // like stock's Dictionary.Add does; the catch then lets stock run and throw the same way.
                var bySma = new SortedList<double, CelestialBody>();
                bool skipped = false;
                List<CelestialBody> bodies = FlightGlobals.Bodies;
                for (int i = 0; i < bodies.Count; i++)
                {
                    CelestialBody b = bodies[i];
                    if (b == root)
                    {
                        bySma.Add(0.0, b);
                    }
                    else if (b.referenceBody == root)
                    {
                        if (HomeSystemGuards.IsPool(b))
                        {
                            skipped = true;
                            continue;
                        }
                        bySma.Add(b.orbit.semiMajorAxis, b);
                    }
                }
                // With the moving root no pool star orbits Kerbol, so nothing is skipped; the bounded search still runs,
                // because stock's own indexes past the end beyond the outermost planet (flying plan step 0, R5).
                IList<double> keys = bySma.Keys;
                IList<CelestialBody> values = bySma.Values;
                if (skipped) HomeSystemGuards.Hit(Site, 1);
                if (keys.Count == 0) return true;
                for (int j = 0; j + 1 < keys.Count; j++)
                {
                    if (keys[j] <= sma && keys[j + 1] > sma)
                    {
                        innerBody = values[j];
                        outerBody = values[j + 1];
                        __result = true;
                        return false;
                    }
                }
                innerBody = values[0];
                outerBody = values[values.Count - 1];
                __result = false;
                return false;
            }
            catch (Exception e)
            {
                HomeSystemGuards.Failed(Site, e);
                return true;
            }
        }
    }

    /// <summary>
    /// <c>ProgressUtilities.GetBodiesProgress</c> lists bodies from <c>FlightGlobals.Bodies</c> by progress state ("reached",
    /// "orbited", "landed"...). Almost every stock and FinePrint contract picks its target from it: Collect Science, Plant
    /// Flag, Satellite, Station, Base, ISRU, Survey, ARM, Tourism, Exploration, Grand Tour, Part Test, Recover Asset, the
    /// construction and repair contracts, and the Breaking Ground contracts. Once a slot has been reached it stays reached,
    /// so after the first foreign visit home contracts can target a slot that is hidden (SOI 0) or reskinned as another
    /// body. Stock builds a new list, so the postfix filters it in place. Only the three overloads that do the work are
    /// patched; the others call them.
    /// </summary>
    // M1-VERIFY: ProgressTracking records reach/orbit for the slots like any body (its per-body nodes come from
    // FlightGlobals.Bodies), so NodeReached("PGSlot01") stays true after one visit to any foreign system.
    [HarmonyPatch]
    internal static class HomeGuard_BodiesProgress
    {
        private const string Site = "ProgressUtilities.GetBodiesProgress";
        private static List<MethodBase> targets;

        private static bool Prepare()
        {
            if (targets == null)
            {
                targets = new List<MethodBase>();
                Type filter = typeof(Func<CelestialBody, bool>), list = typeof(List<CelestialBody>);
                Add(typeof(ProgressType), typeof(bool), typeof(bool), typeof(MannedStatus), filter, list);
                Add(typeof(ProgressType), typeof(bool), typeof(MannedStatus), filter, list);
                Add(typeof(bool), typeof(MannedStatus), filter, list);
            }
            return targets.Count > 0;
        }

        private static void Add(params Type[] parameters)
        {
            MethodInfo m = AccessTools.Method(typeof(ProgressUtilities), nameof(ProgressUtilities.GetBodiesProgress), parameters);
            if (HomeSystemGuards.Found(m, Site + "(" + parameters.Length + " parameters, first " + parameters[0].Name + ")"))
                targets.Add(m);
        }

        private static IEnumerable<MethodBase> TargetMethods() => targets;

        private static void Postfix(List<CelestialBody> __result)
        {
            if (!HomeSystemGuards.Enabled) return;
            try
            {
                HomeSystemGuards.RemovePool(__result, Site);
            }
            catch (Exception e)
            {
                HomeSystemGuards.Failed(Site, e);
            }
        }
    }

    /// <summary>
    /// <c>ProgressUtilities.GetNextUnreached(count, manned, where)</c> walks Kerbol's <c>orbitingBodies</c> depth first and
    /// returns the first <c>count</c> unreached bodies. With the ProxyStar shown, it and its planet are unreached children
    /// of Kerbol, so Exploration ("fly by"), Satellite, Station, Base, ISRU, ARM, Survey and Part Test contracts can offer
    /// them. The prefix wraps the caller's filter so pool bodies are skipped. A postfix would leave fewer than
    /// <c>count</c> results; with the wrapped filter the walk goes on to the next real body. The walk still descends into
    /// the slots' children, which the filter skips too.
    /// </summary>
    [HarmonyPatch]
    internal static class HomeGuard_NextUnreached
    {
        private const string Site = "ProgressUtilities.GetNextUnreached";
        private static MethodBase target;

        private static bool Prepare()
        {
            target ??= AccessTools.Method(typeof(ProgressUtilities), nameof(ProgressUtilities.GetNextUnreached),
                new[] { typeof(int), typeof(MannedStatus), typeof(Func<CelestialBody, bool>) });
            return HomeSystemGuards.Found(target, Site + "(int, MannedStatus, Func<CelestialBody, bool>)");
        }

        private static MethodBase TargetMethod() => target;

        private static void Prefix([HarmonyArgument(2)] ref Func<CelestialBody, bool> filter)
        {
            if (!HomeSystemGuards.Enabled) return;
            try
            {
                Func<CelestialBody, bool> stock = filter;
                filter = body =>
                {
                    if (HomeSystemGuards.IsPool(body))
                    {
                        HomeSystemGuards.Hit(Site, 1);
                        return false;
                    }
                    return stock == null || stock(body);
                };
            }
            catch (Exception e)
            {
                HomeSystemGuards.Failed(Site, e);
            }
        }
    }

    /// <summary>
    /// The protected static <c>Contract.GetBodies*</c> helpers. The bool-flag overloads read
    /// <c>PSystemManager.localBodies</c>, which includes hidden slots, and the <c>ProgressState</c> overloads walk the
    /// ProgressTracking body tree, which includes the slots if it was linked while they were shown. In stock only the
    /// Exceptional Sentinel contract calls one (<c>GetBodies_Reached</c>, then keeps bodies whose <c>referenceBody</c> is
    /// Kerbol), so a reached ProxyStar can become its focus. Contract mods subclassing <c>Contract</c> call the others.
    /// <c>GetBodies_NextUnreached</c> can return fewer than its depth after filtering; nothing in stock calls it.
    /// </summary>
    // M1-VERIFY: ProgressTracking links its body tree (CelestialBodySubtree.LinkBodyHome, from live orbitingBodies) when
    // the scenario loads, so the slots are in the tree only if a system was shown at that scene load.
    [HarmonyPatch]
    internal static class HomeGuard_ContractBodies
    {
        private const string Site = "Contract.GetBodies*";

        private static readonly string[] Names =
        {
            "GetBodies", "GetBodies_Reached", "GetBodies_NotReached", "GetBodies_InComplete", "GetBodies_Complete",
            "GetBodies_NextUnreached",
        };

        private static List<MethodBase> targets;

        private static bool Prepare()
        {
            if (targets == null)
            {
                targets = new List<MethodBase>();
                foreach (MethodInfo m in AccessTools.GetDeclaredMethods(typeof(Contract)))
                    if (m.IsStatic && m.ReturnType == typeof(List<CelestialBody>) && Array.IndexOf(Names, m.Name) >= 0)
                        targets.Add(m);
            }
            return HomeSystemGuards.Found(targets.Count > 0 ? targets[0] : null, Site + " (9 overloads in 1.12.5)");
        }

        private static IEnumerable<MethodBase> TargetMethods() => targets;

        private static void Postfix(List<CelestialBody> __result)
        {
            if (!HomeSystemGuards.Enabled) return;
            try
            {
                HomeSystemGuards.RemovePool(__result, Site);
            }
            catch (Exception e)
            {
                HomeSystemGuards.Failed(Site, e);
            }
        }
    }

    /// <summary>
    /// <c>CelestialUtilities.ChildrenOf(body)</c> returns all descendants through live <c>orbitingBodies</c>. Only Grand
    /// Tour calls it: with the ProxyStar shown, a Kerbol-focused fly-by tour lists the ProxyStar and its planet as
    /// targets. A slot with two or more children (later pool layouts) would also become a tour focus, through
    /// <c>GetFocusedChallenges</c>'s scan of <c>FlightGlobals.Bodies</c>. Removing slots from every result, including a
    /// slot's own children, covers both.
    /// </summary>
    [HarmonyPatch]
    internal static class HomeGuard_ChildrenOf
    {
        private const string Site = "CelestialUtilities.ChildrenOf";
        private static MethodBase target;

        private static bool Prepare()
        {
            target ??= AccessTools.Method(typeof(CelestialUtilities), nameof(CelestialUtilities.ChildrenOf), new[] { typeof(CelestialBody) });
            return HomeSystemGuards.Found(target, Site + "(CelestialBody)");
        }

        private static MethodBase TargetMethod() => target;

        private static void Postfix(List<CelestialBody> __result)
        {
            if (!HomeSystemGuards.Enabled) return;
            try
            {
                HomeSystemGuards.RemovePool(__result, Site);
            }
            catch (Exception e)
            {
                HomeSystemGuards.Failed(Site, e);
            }
        }
    }
}
