using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using KSPAchievements;
using ProceduralGalaxies.Core.Flight;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Sky;
using UnityEngine;

namespace ProceduralGalaxies.Pool
{
    /// <summary>
    /// The moving root (docs/flying-plan.md step 2, FD14–FD21; research 29 "Experiment: moving the root"). A placeholder root
    /// body, <c>PGOrigin</c>, is appended to the body list at startup (never reordering indices: <c>PoolLayout.Version</c> 4).
    /// Kerbol and every ProxyStar are its children. Each shown star sits at its real galactic position relative to an
    /// anchor (<see cref="LayoutAnchor"/>: the player's star, or in deep space a point), placed by Core's
    /// <see cref="GalaxyLayout"/> at (0, <see cref="FlightConstants.RingRadiusM"/>, 0) about the root; so whatever the player is
    /// near sits close to the coordinate origin and light-years can separate the rest. The root moves (the anchor changes)
    /// only at a scene change (FD17).
    /// <para>Stock assumes in several places that <c>Planetarium.fetch.Sun</c> is the root of the tree. It stays Kerbol (150
    /// contract, Sentinel and comet uses read it as "the Sun"), and four places are patched instead (decompile of the
    /// Almost-Stock 1.12.5 Assembly-CSharp): <c>Planetarium.FixedUpdate</c>, <c>UpdateCBs</c> and <c>FrameIsRotating</c> start
    /// from <c>Sun</c> (patched to start from the root); <c>CelestialBody.CBUpdate</c>'s solar-day walk would never end outside
    /// Kerbol's subtree (stops at the body's own star or the root); <c>FlightGlobals.getMainBody(Vector3d)</c> searches from
    /// <c>bodies[0]</c> (from the root). Sentinel's walk is patched in <c>StockFixes/SentinelRootWalk.cs</c>.</para>
    /// <para><b>Frames.</b> The layout frame is home's system frame (right-handed, +z home's north). Orbits are written with
    /// <c>Orbit.UpdateFromFixedVectors</c>, whose vectors are in the frame the orbital elements use (inclination about +z),
    /// and read back with <c>Planetarium.Zup.LocalToWorld</c> of the relative state, so both sides use one frame.
    /// M1-VERIFY: that this element frame is the frame the sky is drawn in (checked by <c>GET /origin/axis</c>).</para>
    /// Main thread only.
    /// </summary>
    internal static class OriginRoot
    {
        internal const string BodyName = "PGOrigin";

        /// <summary>The root's gravitational parameter (<see cref="FlightConstants.RootMu"/>).</summary>
        internal const double Mu = FlightConstants.RootMu;

        /// <summary>Saved with the layout; a save without it (made before the root) is migrated on load (FD14).</summary>
        internal const int PlacementVersion = 1;

        private const double OriginRadiusM = 1000;

        /// <summary>Hidden star slots (a group showing nothing) wait this far beyond the anchor, one step apart per group.</summary>
        private const double ParkingM = 1e17;

        internal static CelestialBody Body { get; private set; }

        internal static PSystemBody Prefab { get; private set; }

        internal static bool PatchesOk { get; private set; }

        /// <summary>The live anchor; null until a game's layout is applied (then the home star).</summary>
        internal static LayoutAnchor Anchor { get; private set; }

        internal static string Last { get; private set; }

        /// <summary>Ships moved by the last migration of a save made before the root (FD14), for the dev routes.</summary>
        internal static int LastMigrated { get; private set; } = -1;

        internal static bool IsOrigin(CelestialBody body) => body != null && Body != null && body == Body;

        // ------------------------------------------------------------------ the galaxy (positions)

        private static ulong seed;
        private static GalaxyParameters galaxy;
        private static readonly Dictionary<string, GalaxyPosition> positions = new Dictionary<string, GalaxyPosition>();

        /// <summary>Seed and parameters from the live scenario, else from the save being loaded (<see cref="ReadGameNode"/>).</summary>
        private static bool Context()
        {
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc != null && sc.IsInitialized) SetContext(sc.Seed, sc.DensityPerMille);
            return galaxy != null;
        }

        private static void SetContext(ulong s, int density)
        {
            if (galaxy != null && s == seed && galaxy.DensityPerMille == density) return;
            seed = s;
            galaxy = new GalaxyParameters(densityPerMille: density);
            positions.Clear();
        }

        internal static Vbid HomeId => HomeSystem.Id(seed);

        internal static GalaxyPosition PositionOf(Vbid id)
        {
            string key = id.ToString();
            if (positions.TryGetValue(key, out GalaxyPosition p)) return p;
            p = Core.Systems.GalaxyObjects.PositionOf(new SectorGenerator(seed, galaxy), id); // home, the galactic centre, generated stars (DS9)
            positions[key] = p;
            return p;
        }

        internal static LayoutAnchor HomeAnchor => LayoutAnchor.OnStar(HomeId, PositionOf(HomeId));

        internal static LayoutAnchor HomeAnchorOrNull() => Context() ? HomeAnchor : null;

        internal static LayoutAnchor AnchorOnStar(Vbid star) => star != null && Context() ? LayoutAnchor.OnStar(star, PositionOf(star)) : null;

        internal static GalaxyLayout Layout(LayoutAnchor anchor) => new GalaxyLayout(galaxy, anchor ?? HomeAnchor);

        // ------------------------------------------------------------------ startup

        /// <summary>
        /// Prefab time (inside <c>PoolInjector.Inject</c>, after the slots): patch stock, clone Kerbol's prefab as the root,
        /// make it the prefab root with Kerbol under it. Returns the root's prefab, or null when it failed (then nothing changed
        /// and the pool lays out as before, with Kerbol as the root).
        /// </summary>
        internal static PSystemBody Inject(PSystemManager mgr, PSystemBody kerbol, Transform holder, int index)
        {
            try
            {
                InstallPatches();
                if (!PatchesOk)
                {
                    Log.Error("OriginRoot: stock patches did not all apply; the root is not added and Kerbol stays the root.");
                    return null;
                }
                PSystemBody pb = CloneRoot(kerbol, holder);
                CelestialBody cb = pb.celestialBody;
                cb.bodyName = BodyName;
                cb.gameObject.name = BodyName;
                cb.transform.name = BodyName;
                cb.bodyDisplayName = "Deep space^N";
                cb.bodyAdjectiveDisplayName = "Deep space^N";
                cb.bodyDescription = string.Empty;
                cb.isHomeWorld = false;
                cb.isCometPerturber = false;
                cb.isStar = false;
                cb.atmosphere = false;
                cb.ocean = false;
                cb.orbitingBodies = new List<CelestialBody>();
                cb.pqsController = null;
                cb.Radius = OriginRadiusM;
                cb.GeeASL = Mu / (OriginRadiusM * OriginRadiusM * PhysicsGlobals.GravitationalAcceleration);
                cb.gravParameter = Mu;
                cb.Mass = Mu / 6.67408E-11;
                cb.sphereOfInfluence = double.PositiveInfinity;
                cb.hillSphere = double.PositiveInfinity;
                cb.scienceValues = new CelestialBodyScienceParams();
                cb.progressTree = new CelestialBodySubtree(cb);
                pb.pqsVersion = null;
                pb.planetariumCameraInitial = false;
                pb.flightGlobalsIndex = index;
                if (pb.scaledVersion != null) StripScaled(pb.scaledVersion);

                // Kerbol becomes a child: it needs an orbit driver and renderer like any non-root prefab body
                // (PSystemManager.SpawnBody reads the renderer's colours and destroys it).
                CelestialBody k = kerbol.celestialBody;
                OrbitDriver kd = k.gameObject.GetComponent<OrbitDriver>() ?? k.gameObject.AddComponent<OrbitDriver>();
                OrbitRenderer kr = k.gameObject.GetComponent<OrbitRenderer>() ?? k.gameObject.AddComponent<OrbitRenderer>();
                kr.orbitColor = new Color(1f, 0.85f, 0.4f, 1f);
                kr.nodeColor = new Color(1f, 0.85f, 0.4f, 1f);
                kd.updateMode = OrbitDriver.UpdateMode.UPDATE;
                kd.celestialBody = k;
                // Until a game's layout is applied: Kerbol at the anchor place, the ProxyStars at their spawn spots.
                kd.orbit = new Orbit(0, 0, FlightConstants.RingRadiusM, 0, 0, Math.PI / 2, 0, cb);
                kd.referenceBody = cb;
                kerbol.orbitDriver = kd;
                kerbol.orbitRenderer = kr;
                k.sphereOfInfluence = FlightConstants.KerbolSoiM;
                k.hillSphere = FlightConstants.KerbolSoiM;

                pb.children = new List<PSystemBody> { kerbol };
                mgr.systemPrefab.rootBody = pb;
                Prefab = pb;
                Log.Info("OriginRoot: '" + BodyName + "' (index " + index + ", mu " + F(Mu) + ") is the root; Kerbol and the ProxyStars orbit it.");
                return pb;
            }
            catch (Exception e)
            {
                Log.Error("OriginRoot: injection failed; Kerbol stays the root. " + e);
                mgr.systemPrefab.rootBody = kerbol;
                Prefab = null;
                return null;
            }
        }

        private static PSystemBody CloneRoot(PSystemBody template, Transform holder)
        {
            GameObject go = UnityEngine.Object.Instantiate(template.gameObject, holder, true);
            go.name = BodyName;
            PSystemBody pb = go.GetComponent<PSystemBody>();
            foreach (PSystemBody nested in go.GetComponentsInChildren<PSystemBody>(true))
            {
                if (nested == pb) continue;
                if (pb.celestialBody != null && pb.celestialBody.transform.IsChildOf(nested.transform)) continue;
                UnityEngine.Object.DestroyImmediate(nested.gameObject);
            }
            pb.children = new List<PSystemBody>();
            if (pb.celestialBody == null || pb.celestialBody == template.celestialBody)
                throw new InvalidOperationException("the cloned PSystemBody does not own a cloned CelestialBody");
            if (template.scaledVersion != null)
            {
                pb.scaledVersion = UnityEngine.Object.Instantiate(template.scaledVersion, holder, true);
                pb.scaledVersion.name = BodyName;
            }
            foreach (OrbitDriver d in pb.celestialBody.gameObject.GetComponents<OrbitDriver>()) UnityEngine.Object.DestroyImmediate(d);
            foreach (OrbitRenderer r in pb.celestialBody.gameObject.GetComponents<OrbitRenderer>()) UnityEngine.Object.DestroyImmediate(r);
            pb.orbitDriver = null;
            pb.orbitRenderer = null;
            return pb;
        }

        /// <summary>
        /// The root's scaled object is a clone of Kerbol's, which carries the sun's look: two corona children whose
        /// <c>SunCoronas</c> turn to face the scaled camera (stock's spawn hands them the camera, PSystemManager.SpawnBody), a
        /// shader controller and lights. At the coordinate origin, where the root sits, a corona can be exactly at the camera:
        /// Unity logged "Look rotation viewing vector is zero" in pairs at every scene with the root, and a Space Center
        /// load crashed natively once (flying plan step 2, Fly-2, 2026-12-08). The root shows nothing, so everything but the
        /// object itself (and its mesh, for the map object) goes.
        /// </summary>
        private static void StripScaled(GameObject scaled)
        {
            for (int i = scaled.transform.childCount - 1; i >= 0; i--)
                UnityEngine.Object.DestroyImmediate(scaled.transform.GetChild(i).gameObject);
            foreach (Component c in scaled.GetComponents<Component>())
            {
                if (c == null || c is Transform || c is MeshFilter) continue;
                if (c is Renderer r) { r.enabled = false; continue; }
                UnityEngine.Object.DestroyImmediate(c);
            }
        }

        /// <summary>After spawn (OnPSystemReady): find the live root and point stock's "Sun" back at Kerbol.</summary>
        internal static void AfterSpawn(CelestialBody kerbol)
        {
            if (Prefab == null) return;
            foreach (CelestialBody b in FlightGlobals.Bodies)
                if (b != null && b.bodyName == BodyName) Body = b;
            if (Body == null)
            {
                Log.Error("OriginRoot: the root did not spawn.");
                return;
            }
            Keep(kerbol, "spawn");
            // R8, at its source: Kerbin's orbit is reversed already when the bodies spawn (stock's own state for a tree
            // rooted at Kerbol), and stock's one body update before the main menu (PSystemSetup.SetupSystem, a few frames
            // after this) starts where Planetarium.FindRootBody ends. With Kerbol not reversed under the root, that update
            // started at the root and skipped Kerbin's branch: Kerbin, Mun and Minmus reached the main menu with empty
            // BodyFrames (Fly-3, Dev/R8Probe after that update: "empty [Kerbin,Mun,Minmus] reversed [Kerbin]").
            // Completing the chain here lets stock's update reach them as it always did, whatever scene comes first;
            // FramesBeforeSpaceCentre stays as the second line of defence for the Space Center.
            // M1-VERIFY: Kerbin's OrbitDriver.reverse is true at OnPSystemReady, and SetupSystem's UpdateCBs runs after it
            // (decompile 1.12.5: PSystemSetup.SetupSystem yields three frames before the update).
            CompleteReverse("spawn");
            Log.Info("OriginRoot: live root " + Body.bodyName + " index " + Body.flightGlobalsIndex + "; Kerbol orbits " +
                     (kerbol.referenceBody != null ? kerbol.referenceBody.bodyName : "null") + "; root of tree " + TreeRoot(Planetarium.fetch)?.bodyName);
        }

        /// <summary>What stock resets at spawn or recomputes: Sun, flare, Kerbol's SOI (FD20), the root hidden.</summary>
        internal static void Keep(CelestialBody kerbol, string when)
        {
            if (Body == null || kerbol == null) return;
            var fixedList = new List<string>();
            if (Planetarium.fetch != null && Planetarium.fetch.Sun != kerbol) { Planetarium.fetch.Sun = kerbol; fixedList.Add("Planetarium.Sun"); }
            PSystemManager mgr = PSystemManager.Instance;
            if (mgr != null && mgr.sun != null && mgr.sun.sun == Body) { mgr.sun.sun = kerbol; fixedList.Add("Sun.sun"); }
            if (mgr != null && mgr.sunFlare != null && mgr.sunFlare.sun == Body) { mgr.sunFlare.sun = kerbol; fixedList.Add("SunFlare.sun"); }
            if (Sun.Instance != null && Sun.Instance.sun == Body) { Sun.Instance.sun = kerbol; fixedList.Add("Sun.Instance.sun"); }
            if (kerbol.sphereOfInfluence != FlightConstants.KerbolSoiM)
            {
                fixedList.Add("Kerbol SOI " + F(kerbol.sphereOfInfluence));
                kerbol.sphereOfInfluence = FlightConstants.KerbolSoiM;
                kerbol.hillSphere = FlightConstants.KerbolSoiM;
            }
            if (!double.IsPositiveInfinity(Body.sphereOfInfluence)) { Body.sphereOfInfluence = double.PositiveInfinity; fixedList.Add("root SOI"); }
            if (Body.scaledBody != null)
                foreach (Renderer r in Body.scaledBody.GetComponentsInChildren<Renderer>(true))
                    if (r.enabled) { r.enabled = false; if (!fixedList.Contains("root hidden")) fixedList.Add("root hidden"); }
            if (fixedList.Count > 0) Log.Info("OriginRoot: " + when + ": " + string.Join(", ", fixedList.ToArray()));
        }

        // ------------------------------------------------------------------ patches

        private static readonly FieldInfo SunField = AccessTools.Field(typeof(Planetarium), nameof(Planetarium.Sun));
        private static readonly FieldInfo FetchField = AccessTools.Field(typeof(Planetarium), nameof(Planetarium.fetch));
        private static readonly MethodInfo TreeRootMethod = AccessTools.Method(typeof(OriginRoot), nameof(TreeRoot));
        private static readonly MethodInfo SolarDayStopMethod = AccessTools.Method(typeof(OriginRoot), nameof(SolarDayStop));
        private static Func<Vector3d, CelestialBody, CelestialBody> inSoi;
        private static readonly Dictionary<string, int> replaced = new Dictionary<string, int>();
        private static bool installed;

        internal static IReadOnlyDictionary<string, int> Replaced => replaced;

        /// <summary>The body the planetarium's update starts from: the root when it exists, else stock's Sun.</summary>
        public static CelestialBody TreeRoot(Planetarium p) => Body != null ? Body : p != null ? p.Sun : null;

        /// <summary>Where CBUpdate's solar-day walk stops for <paramref name="body"/>: its first star ancestor, or the root.</summary>
        public static CelestialBody SolarDayStop(CelestialBody body)
        {
            Planetarium p = Planetarium.fetch;
            if (Body == null) return p != null ? p.Sun : null;
            if (body == null) return Body;
            CelestialBody b = body.referenceBody;
            for (int i = 0; b != null && i < 64; i++)
            {
                if (b.isStar) return b;
                CelestialBody parent = b.referenceBody;
                if (parent == null || parent == b) return b;
                b = parent;
            }
            return Body;
        }

        private static void InstallPatches()
        {
            if (installed) return;
            installed = true;
            var h = new Harmony("ProceduralGalaxies.OriginRoot");
            var sunToRoot = new HarmonyMethod(AccessTools.Method(typeof(OriginRoot), nameof(SunToRootTranspiler)));
            // M1-VERIFY: these three start their body walk from Planetarium.Sun (decompile 1.12.5).
            h.Patch(AccessTools.Method(typeof(Planetarium), "FixedUpdate"), transpiler: sunToRoot);
            h.Patch(AccessTools.Method(typeof(Planetarium), nameof(Planetarium.UpdateCBs)), transpiler: sunToRoot);
            h.Patch(AccessTools.Method(typeof(Planetarium), nameof(Planetarium.FrameIsRotating)), transpiler: sunToRoot);
            h.Patch(AccessTools.Method(typeof(CelestialBody), nameof(CelestialBody.CBUpdate)),
                transpiler: new HarmonyMethod(AccessTools.Method(typeof(OriginRoot), nameof(SolarDayTranspiler))));
            MethodInfo inSoiMethod = AccessTools.Method(typeof(FlightGlobals), "inSOI");
            inSoi = inSoiMethod != null ? AccessTools.MethodDelegate<Func<Vector3d, CelestialBody, CelestialBody>>(inSoiMethod) : null;
            h.Patch(AccessTools.Method(typeof(FlightGlobals), nameof(FlightGlobals.getMainBody), new[] { typeof(Vector3d) }),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(OriginRoot), nameof(GetMainBodyPrefix))));
            // R22: on-rails vessels' SOI test in each body's own frame (not part of PatchesOk: without it the root works, as before).
            OriginSoi.Install(h);
            h.Patch(AccessTools.Method(typeof(FlightState), nameof(FlightState.Load)),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(OriginRoot), nameof(FlightStateLoadPrefix))));
            // R8: the Space Center reverses the home body's orbit alone (below).
            MethodInfo setSpaceCentre = AccessTools.Method(typeof(PSystemSetup), "SetSpaceCentre");
            if (setSpaceCentre != null)
                h.Patch(setSpaceCentre, prefix: new HarmonyMethod(AccessTools.Method(typeof(OriginRoot), nameof(FramesBeforeSpaceCentre))),
                    postfix: new HarmonyMethod(AccessTools.Method(typeof(OriginRoot), nameof(ReverseUpToRoot))));
            else Log.Error("OriginRoot: PSystemSetup.SetSpaceCentre not found; the Space Center's body frame is not completed.");
            int fixedUpdate = Count("Planetarium.FixedUpdate"), update = Count("Planetarium.UpdateCBs"), rotating = Count("Planetarium.FrameIsRotating"),
                solar = Count("CelestialBody.CBUpdate");
            PatchesOk = fixedUpdate >= 1 && update >= 1 && rotating >= 1 && solar == 1 && inSoi != null;
            (PatchesOk ? (Action<string>)Log.Info : Log.Error)("OriginRoot: patches FixedUpdate " + fixedUpdate + ", UpdateCBs " + update +
                ", FrameIsRotating " + rotating + ", CBUpdate " + solar + ", inSOI " + (inSoi != null) + " -> " + (PatchesOk ? "ok" : "NOT OK"));
        }

        private static int Count(string key) => replaced.TryGetValue(key, out int n) ? n : 0;

        /// <summary>
        /// R8, the crash itself: a Space Center loaded straight from the main menu crashed natively in Unity's directional
        /// shadow culling (<c>CullDirectionalShadows</c>, 5 of 5 on Fly-2, and on Root-1 too with a fresh save). The KSC
        /// camera's pivot is a stock <c>SurfaceObject</c> on Kerbin that, three frames after the scene starts, reads its
        /// latitude, longitude and altitude through <c>CelestialBody.GetLatLonAlt</c>, which maps the offset through the
        /// body's <c>BodyFrame</c>. With the root, no body update had reached Kerbin before the Space Center: the one at
        /// startup started from the root and skipped Kerbin's branch, whose orbit is reversed at spawn while Kerbol's was not
        /// (see <see cref="AfterSpawn"/>, which now completes that chain), and the main menu's planetarium is paused.
        /// Kerbin's BodyFrame was still all zeros, and SetSpaceCentre gives Kerbin inverse rotation, under which <c>CBUpdate</c> updates
        /// <c>Planetarium.Zup</c> instead of the BodyFrame. So the pivot read altitude -600 km (lat 0, lon 0), was put at
        /// Kerbin's centre, the camera's height from <c>PQS.GetSurfaceHeight</c> of a zero direction was NaN, every camera
        /// went to NaN two frames later, and the shadow culling read through garbage indices. A Space Center reached
        /// through the Tracking Station did not crash because the Tracking Station's own updates had filled the frames.
        /// This runs one ordinary update of every body (from the root) just before the setup, so each BodyFrame and place
        /// is current. M1-VERIFY: stock relies on an earlier update having set the home body's BodyFrame (decompile 1.12.5:
        /// CelestialBody.CBUpdate sets BodyFrame only when <c>!inverseRotation</c>; SurfaceObject.Start reads it).
        /// </summary>
        public static void FramesBeforeSpaceCentre()
        {
            if (Body == null || Planetarium.fetch == null) return;
            try
            {
                Planetarium.fetch.UpdateCBs();
                CelestialBody home = FlightGlobals.GetHomeBody();
                bool ok = home != null && home.BodyFrame.X.sqrMagnitude > 0.5;
                (ok ? (Action<string>)Log.Info : Log.Warn)("OriginRoot: Space Center: bodies updated before the setup (R8); home frame " + (ok ? "set" : "STILL EMPTY") + ".");
            }
            catch (Exception e)
            {
                Log.Error("OriginRoot: the body update before the Space Center failed: " + e);
            }
        }

        /// <summary>
        /// R8: stock's Space Center setup (<c>PSystemSetup.SetSpaceCentre</c>) clears every orbit's reverse flag and sets it on
        /// the home body's orbit alone, because Kerbol, its parent, used to be the root and had no orbit. With the root above
        /// Kerbol, Kerbin stayed reversed while Kerbol did not: <c>Planetarium.FindRootBody</c> stops at the first child that is
        /// not reversed, so the update started at the root and never reached Kerbin's branch. Kerbin and its moons kept stale
        /// places: the root sat on Kerbin and Kerbol 1e13 m from Kerbin instead of 1.4e10 m (the crash itself is
        /// <see cref="FramesBeforeSpaceCentre"/>). This completes the chain up to the root, as stock's own
        /// <c>OrbitPhysicsManager.SetReverseOrbit</c> does in flight.
        /// M1-VERIFY: SetSpaceCentre is the only place that sets <c>orbitDriver.reverse</c> directly (decompile 1.12.5:
        /// PSystemSetup; flight goes through OrbitPhysicsManager.SetDominantBody, which walks up every parent with an orbit).
        /// </summary>
        public static void ReverseUpToRoot() => CompleteReverse("Space Center");

        /// <summary>Sets <c>reverse</c> on every parent orbit between a reversed body and the root.</summary>
        private static void CompleteReverse(string when)
        {
            if (Body == null || FlightGlobals.Bodies == null) return;
            int set = 0;
            foreach (CelestialBody b in FlightGlobals.Bodies)
            {
                if (b == null || b.orbitDriver == null || !b.orbitDriver.reverse) continue;
                for (CelestialBody p = b.referenceBody; p != null && p != Body && p.orbitDriver != null; p = p.referenceBody)
                    if (!p.orbitDriver.reverse) { p.orbitDriver.reverse = true; set++; }
            }
            if (set > 0) Log.Info("OriginRoot: " + when + ": reversed " + set + " parent orbit(s) up to the root (R8).");
        }

        private static IEnumerable<CodeInstruction> SunToRootTranspiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            string key = original.DeclaringType?.Name + "." + original.Name;
            int n = 0;
            var list = new List<CodeInstruction>();
            foreach (CodeInstruction ci in instructions)
            {
                if (ci.opcode == OpCodes.Ldfld && Equals(ci.operand, SunField))
                {
                    var call = new CodeInstruction(OpCodes.Call, TreeRootMethod);
                    call.labels.AddRange(ci.labels);
                    call.blocks.AddRange(ci.blocks);
                    list.Add(call);
                    n++;
                }
                else list.Add(ci);
            }
            replaced[key] = n;
            return list;
        }

        private static IEnumerable<CodeInstruction> SolarDayTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            var list = new List<CodeInstruction>(instructions);
            int n = 0;
            for (int i = 0; i + 1 < list.Count; i++)
            {
                if (list[i].opcode == OpCodes.Ldsfld && Equals(list[i].operand, FetchField) &&
                    list[i + 1].opcode == OpCodes.Ldfld && Equals(list[i + 1].operand, SunField))
                {
                    var self = new CodeInstruction(OpCodes.Ldarg_0);
                    self.labels.AddRange(list[i].labels);
                    self.blocks.AddRange(list[i].blocks);
                    var call = new CodeInstruction(OpCodes.Call, SolarDayStopMethod);
                    call.labels.AddRange(list[i + 1].labels);
                    call.blocks.AddRange(list[i + 1].blocks);
                    list[i] = self;
                    list[i + 1] = call;
                    n++;
                }
            }
            replaced["CelestialBody.CBUpdate"] = n;
            return list;
        }

        private static bool GetMainBodyPrefix(Vector3d refPos, ref CelestialBody __result)
        {
            if (Body == null || inSoi == null) return true;
            __result = inSoi(refPos, Body);
            return false;
        }

        /// <summary>
        /// FD17 and FD14 before a game's vessels are built: the save's own layout first (migrating a save made before the
        /// root), then the scene's rule: home for the Space Center and the editors; in flight, the star of the vessel that
        /// will be active (home for a new launch; for a ship in the gap, its nearest star or itself, FD18).
        /// M1-VERIFY: FlightState.Load runs before the scene builds vessels from it (exp-root: Space Center, editors, flight).
        /// </summary>
        private static void FlightStateLoadPrefix(FlightState __instance)
        {
            if (Body == null) return;
            try
            {
                GameScenes scene = HighLogic.LoadedScene;
                Game game = scene == GameScenes.FLIGHT && FlightDriver.FlightStateCache != null ? FlightDriver.FlightStateCache : HighLogic.CurrentGame;
                // The clock is not the save's yet (Planetarium keeps the previous game's UT until the scene starts): place
                // everything at the flight state's own time, or the stars drift by their slow orbits' speed times the gap.
                double ut = __instance.universalTime;
                ApplyLayoutOf(game, __instance.protoVessels, ut);
                if (scene == GameScenes.SPACECENTER || scene == GameScenes.EDITOR)
                {
                    MoveTo(HomeAnchor, __instance.protoVessels, scene + " load", ut);
                    return;
                }
                if (scene != GameScenes.FLIGHT) return;
                LayoutAnchor anchor = HomeAnchor;
                ProtoVessel anchorProto = null;
                bool launch = FlightDriver.StartupBehaviour == FlightDriver.StartupBehaviours.NEW_FROM_FILE ||
                              FlightDriver.StartupBehaviour == FlightDriver.StartupBehaviours.NEW_FROM_CRAFT_NODE;
                Guid request = selfAnchorRequest;
                selfAnchorRequest = Guid.Empty;
                if (!launch)
                {
                    int idx = FlightDriver.FocusVesselAfterLoad >= 0 && FlightDriver.FocusVesselAfterLoad < __instance.protoVessels.Count
                        ? FlightDriver.FocusVesselAfterLoad : __instance.activeVesselIdx;
                    if (idx >= 0 && idx < __instance.protoVessels.Count)
                    {
                        ProtoVessel pv = __instance.protoVessels[idx];
                        string how;
                        LayoutAnchor own = request != Guid.Empty && request == pv.vesselID ? SelfAnchorFor(pv.orbitSnapShot, ut, pv.vesselID) : null;
                        if (own != null) how = "re-anchored on the ship as asked (FD18)";
                        else own = AnchorForSnapshot(pv.orbitSnapShot, out how, ut, pv.vesselID);
                        anchor = own ?? CurrentAnchor;
                        // FD18: a ship that is itself the anchor sits at the anchor place exactly, and the ships nearer to it than
                        // to any star keep their place relative to it (a formation stays exact).
                        if (own != null && own.IsPoint) anchorProto = pv;
                        Log.Info("OriginRoot: flight start: vessel " + idx + " '" + pv.vesselName + "' (" + FlightDriver.StartupBehaviour + "): " + how);
                    }
                }
                MoveTo(anchor, __instance.protoVessels, "flight start", ut, anchorProto);
            }
            catch (Exception e)
            {
                Log.Error("OriginRoot: the rule at load failed: " + e);
            }
        }

        // ------------------------------------------------------------------ stars and frames

        internal static LayoutAnchor CurrentAnchor => Anchor ?? (Context() ? HomeAnchor : null);

        /// <summary>Kerbol and every ProxyStar (shown or not): the root's children that carry a system.</summary>
        internal static List<CelestialBody> Stars()
        {
            var list = new List<CelestialBody>();
            if (Body == null) return list;
            list.Add(FlightGlobals.Bodies[0]);
            foreach (PoolSlot s in PoolRegistry.Slots)
                if (s.Definition.Role == SlotRole.ProxyStar && s.Body != null) list.Add(s.Body);
            return list;
        }

        /// <summary>The system a star body shows: home for Kerbol, a ProxyStar's star id, or null for a hidden slot.</summary>
        internal static Vbid IdOf(CelestialBody star)
        {
            if (star == null) return null;
            if (FlightGlobals.Bodies.Count > 0 && star == FlightGlobals.Bodies[0]) return HomeId;
            PoolSlot slot = PoolRegistry.Find(star);
            return slot != null && !slot.IsParked && slot.Definition.Role == SlotRole.ProxyStar ? slot.CurrentId : null;
        }

        /// <summary>The star of a body (the body itself for a star), or null for the root.</summary>
        internal static CelestialBody StarFor(CelestialBody b)
        {
            for (int i = 0; b != null && i < 64; i++)
            {
                if (b == Body) return null;
                if (b.isStar) return b;
                CelestialBody parent = b.referenceBody;
                if (parent == null || parent == b) return null;
                b = parent;
            }
            return null;
        }

        /// <summary>The shown star nearest a world position (Unity frame), for FD21's sun body in the gap.</summary>
        internal static CelestialBody NearestShownStar(Vector3d worldPos)
        {
            CelestialBody best = null;
            double d = double.PositiveInfinity;
            foreach (CelestialBody s in Stars())
            {
                if (IdOf(s) == null) continue;
                double x = (s.position - worldPos).sqrMagnitude;
                if (x < d) { d = x; best = s; }
            }
            return best;
        }

        internal static Vector3d ReadPos(Orbit o, double ut) => Planetarium.Zup.LocalToWorld(o.getRelativePositionAtUT(ut));

        internal static Vector3d ReadVel(Orbit o, double ut) => Planetarium.Zup.LocalToWorld(o.getOrbitalVelocityAtUT(ut));

        private static Vector3d V(Double3 d) => new Vector3d(d.X, d.Y, d.Z);

        private static Double3 D(Vector3d v) => new Double3(v.x, v.y, v.z);

        /// <summary>
        /// A circular, prograde velocity about the root for a body at <paramref name="pos"/> (element frame, +z north): Core's
        /// <see cref="GalaxyLayout.CircularVelocityMps"/>, so the stars and the point records kept against them (R28) agree.
        /// </summary>
        internal static Vector3d Circular(Vector3d pos) => V(GalaxyLayout.CircularVelocityMps(D(pos)));

        /// <summary>Where a star should sit in <paramref name="layout"/> (element frame); hidden slots wait at a parking place.</summary>
        private static Vector3d TargetOf(CelestialBody star, GalaxyLayout layout)
        {
            Vbid id = IdOf(star);
            if (id != null) return V(layout.PositionM(PositionOf(id)));
            PoolSlot slot = PoolRegistry.Find(star);
            int g = slot != null ? slot.Definition.Group : 0;
            return V(GalaxyLayout.AnchorPositionM) + new Vector3d(0, 0, ParkingM * (1 + g));
        }

        private static readonly Dictionary<CelestialBody, double> placedUt = new Dictionary<CelestialBody, double>();

        private static void PlaceStar(CelestialBody s, Vector3d pos, double ut)
        {
            s.orbit.UpdateFromFixedVectors(pos, Circular(pos), Body, ut);
            s.orbitDriver.updateFromParameters();
            placedUt[s] = ut;
        }

        /// <summary>
        /// How far a star may be from its target and still be where its layout put it: its slow orbit about the root since
        /// it was placed (speed times the time since), plus what an orbit can hold that far out (positions from orbital
        /// elements come back to about 1e-15 of the distance: 1.3 km for L's star 1.32e18 m out, step 2's first run), plus
        /// a metre.
        /// </summary>
        internal static double DriftAllowanceM(CelestialBody s, double ut)
        {
            if (s?.orbit == null) return 1.0;
            double precision = ReadPos(s.orbit, ut).magnitude * 1e-14;
            if (!placedUt.TryGetValue(s, out double at)) return precision + 1.0;
            return ReadVel(s.orbit, ut).magnitude * Math.Abs(ut - at) * 1.001 + precision + 1.0;
        }

        /// <summary>The shown stars as Core layout stars, at their live positions (for capturing gap ships).</summary>
        private static List<LayoutStar> LiveStars(double ut, Dictionary<Vbid, Double3> velocities)
        {
            var list = new List<LayoutStar>();
            foreach (CelestialBody s in Stars())
            {
                Vbid id = IdOf(s);
                if (id == null || s.orbit == null) continue;
                list.Add(new LayoutStar(id, PositionOf(id), D(ReadPos(s.orbit, ut)), s.sphereOfInfluence));
                velocities[id] = D(ReadVel(s.orbit, ut));
            }
            return list;
        }

        private static List<LayoutStar> TargetStars(GalaxyLayout layout, Dictionary<Vbid, Double3> velocities)
        {
            var list = new List<LayoutStar>();
            foreach (CelestialBody s in Stars())
            {
                Vbid id = IdOf(s);
                if (id == null) continue;
                Double3 p = layout.PositionM(PositionOf(id));
                list.Add(new LayoutStar(id, PositionOf(id), p, s.sphereOfInfluence));
                velocities[id] = D(Circular(V(p)));
            }
            return list;
        }

        // ------------------------------------------------------------------ the root move

        /// <summary>Why a move cannot run now from the dev route, or null.</summary>
        internal static string WhyNotMove()
        {
            if (Body == null) return "The root does not exist (its stock patches failed at startup; see the log).";
            if (HighLogic.LoadedScene != GameScenes.TRACKSTATION) return "Moves run in the Tracking Station only.";
            if (!Context()) return "No galaxy in this game yet.";
            return null;
        }

        /// <summary>
        /// FD17: the root moves to <paramref name="anchor"/> (stars at their real positions about it), unless it is there
        /// already. Only while no vessel is loaded (a scene start, the Tracking Station). Gap ships, live or in
        /// <paramref name="protos"/>, keep their offset and velocity relative to their nearest star.
        /// </summary>
        internal static string MoveTo(LayoutAnchor anchor, List<ProtoVessel> protos, string why, double? ut = null, ProtoVessel anchorProto = null,
            Vessel anchorShip = null)
        {
            if (Body == null || anchor == null || !Context()) return null;
            if (anchor.Equals(Anchor) && anchorProto == null) return null;
            if (FlightGlobals.VesselsLoaded != null && FlightGlobals.VesselsLoaded.Count > 0)
            {
                Log.Warn("OriginRoot: " + why + ": not moved to " + anchor + ": " + FlightGlobals.VesselsLoaded.Count + " vessel(s) loaded.");
                return null;
            }
            string r = Relayout(anchor, protos, anchorShip, ut, anchorProto);
            Log.Info("OriginRoot: rule (" + why + "): " + r);
            return r;
        }

        /// <summary>
        /// A gap ship's exact place relative to its star, kept while its orbit is the one written for it. A ship parked near
        /// a star far from the root is stored there to the root's double step (256 m at 1.3e18 m, step 2's first run), so
        /// every move of the root away and back would round it again, and two ships parked close together could end up
        /// overlapping. While the written orbit is untouched (nobody flew the ship), the next move uses this record instead.
        /// </summary>
        private sealed class GapRecord
        {
            public CarriedShip Ship;
            public double Ut;
            public double[] Written;
        }

        private static readonly Dictionary<Guid, GapRecord> gapRecords = new Dictionary<Guid, GapRecord>();

        private static double[] Key(Orbit o) =>
            new[] { o.semiMajorAxis, o.eccentricity, o.inclination, o.LAN, o.argumentOfPeriapsis, o.meanAnomalyAtEpoch, o.epoch };

        private static double[] Key(OrbitSnapshot o) =>
            new[] { o.semiMajorAxis, o.eccentricity, o.inclination, o.LAN, o.argOfPeriapsis, o.meanAnomalyAtEpoch, o.epoch };

        private static bool Same(double[] a, double[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (!(Math.Abs(a[i] - b[i]) <= 1e-9 * Math.Max(1.0, Math.Abs(a[i])))) return false;
            return true;
        }

        /// <summary>
        /// The record for a gap ship whose orbit is still the one written, on a star still shown or on a point (R23); else
        /// null.
        /// </summary>
        private static GapRecord Kept(Guid id, double[] now)
        {
            if (!gapRecords.TryGetValue(id, out GapRecord r) || !Same(r.Written, now)) return null;
            if (r.Ship.Point != null) return r;
            if (r.Ship.Reference == null) return null;
            foreach (CelestialBody s in Stars())
                if (r.Ship.Reference.Equals(IdOf(s))) return r;
            return null;
        }

        /// <summary>
        /// A gap ship's record if it may carry the ship now (<see cref="Kept"/>, and still naming its nearest reference in the
        /// live layout), moved on in a straight line to <paramref name="ut"/>; else null.
        /// </summary>
        private static CarriedShip OwnRecord(Guid id, double[] now, Double3 shipPositionM, List<LayoutStar> stars, double ut)
        {
            if (id == Guid.Empty) return null;
            GapRecord r = Kept(id, now);
            if (r == null || !GapCarry.StillReferenced(r.Ship, shipPositionM, stars, Anchor != null ? Layout(Anchor) : null)) return null;
            return GapCarry.Advance(r.Ship, ut - r.Ut);
        }

        /// <summary>
        /// How long the ships placed by the last move have been moving with their stars' speeds about the root (STATUS R28):
        /// every move writes every gap record at its own time, so the latest record's time is when the live layout's ships
        /// were placed (saved with the records, so it holds across a reload). Zero without records.
        /// </summary>
        private static double FrameAgeS(double ut)
        {
            double laid = double.NegativeInfinity;
            foreach (GapRecord r in gapRecords.Values)
                if (r.Ut > laid) laid = r.Ut;
            return laid > double.NegativeInfinity && ut > laid ? ut - laid : 0;
        }

        /// <summary>
        /// A gap ship's exact place as a point (its record's star or point plus its offset, moved on to now), for the dev
        /// routes: two ships' spacing read from it holds even while the root is far from them (R23). Null without a usable record.
        /// </summary>
        internal static LayoutAnchor ExactPointOf(Guid id)
        {
            if (Body == null || !Context() || !gapRecords.TryGetValue(id, out GapRecord r)) return null;
            double ut = Planetarium.GetUniversalTime();
            var vel = new Dictionary<Vbid, Double3>();
            return GapCarry.PointOf(GapCarry.Advance(r.Ship, ut - r.Ut), LiveStars(ut, vel));
        }

        /// <summary>A gap record as text (reference, age, offset), for the dev routes; null without one.</summary>
        internal static string RecordText(Guid id, double[] orbitKey)
        {
            if (!gapRecords.TryGetValue(id, out GapRecord r)) return null;
            string reference = r.Ship.Reference != null ? "star " + r.Ship.Reference : r.Ship.Point != null ? r.Ship.Point.ToString() : "anchor";
            if (r.Ship.Point != null)
                reference += r.Ship.VelocityStar != null ? "; velocity relative to " + r.Ship.VelocityStar : "; velocity about the root";
            return reference + "; captured or written at UT " + F(r.Ut) + "; offset " + r.Ship.RelativePositionM + " m; " +
                   (orbitKey != null && Same(r.Written, orbitKey) ? "orbit as written" : "orbit changed since");
        }

        internal static double[] OrbitKey(Orbit o) => o != null ? Key(o) : null;

        /// <summary>A shown star's state about the root at <paramref name="ut"/> (once the stars are placed).</summary>
        private static bool StarState(Vbid id, double ut, out Vector3d pos, out Vector3d vel)
        {
            pos = vel = Vector3d.zero;
            foreach (CelestialBody s in Stars())
            {
                if (s.orbit == null || !id.Equals(IdOf(s))) continue;
                pos = ReadPos(s.orbit, ut);
                vel = ReadVel(s.orbit, ut);
                return true;
            }
            return false;
        }

        /// <summary>
        /// Lays every star out about <paramref name="anchor"/> and carries the gap ships. <paramref name="anchorShip"/> (live)
        /// or <paramref name="anchorProto"/> (in the flight state): an FD18 re-anchor on that ship; it goes to the anchor place,
        /// and the ships nearer to it than to a star (with no exact record) keep their place relative to it.
        /// <para>R23: every other gap ship is carried by its exact record while it has one (<see cref="GapCarry.UseRecord"/>);
        /// captured again otherwise, against its nearest star or, when the old layout is anchored on a point nearer to it, that
        /// point. Records on a point and the anchor ship's own record are kept like star ones, so a ship near a far point anchor
        /// keeps its place through the Tracking Station, the Space Center and a reload as it does near a star.</para>
        /// </summary>
        internal static string Relayout(LayoutAnchor anchor, List<ProtoVessel> protos, Vessel anchorShip, double? atUt = null, ProtoVessel anchorProto = null)
        {
            double ut = atUt ?? Planetarium.GetUniversalTime();
            var oldVel = new Dictionary<Vbid, Double3>();
            List<LayoutStar> oldStars = LiveStars(ut, oldVel);
            if (oldStars.Count == 0) return "No shown star.";
            // The layout the ships are read in (null before a game's first layout) and its anchor if a point: that point sits
            // at the anchor place, where ships are read exactly, so ships near it are carried with it.
            GalaxyLayout oldLayout = Anchor != null ? Layout(Anchor) : null;
            LayoutAnchor oldPoint = Anchor != null && Anchor.IsPoint ? Anchor : null;
            GalaxyLayout layout = Layout(anchor);
            LayoutAnchor newPoint = anchor.IsPoint ? anchor : null;
            var newVel = new Dictionary<Vbid, Double3>();
            List<LayoutStar> newStars = TargetStars(layout, newVel);
            double frameAge = FrameAgeS(ut);   // before the records are written again below (R28)

            RootState? anchorState = null;
            double[] anchorKey = null;
            Guid anchorId = Guid.Empty;
            if (anchorShip != null && anchorShip.orbit != null && anchorShip.orbit.referenceBody == Body)
            {
                anchorState = new RootState(D(ReadPos(anchorShip.orbit, ut)), D(ReadVel(anchorShip.orbit, ut)));
                anchorKey = Key(anchorShip.orbit);
                anchorId = anchorShip.id;
                anchorProto = null;
            }
            else if (anchorProto?.orbitSnapShot != null && anchorProto.orbitSnapShot.ReferenceBodyIndex == Body.flightGlobalsIndex)
            {
                Orbit ao = SnapshotOrbit(anchorProto.orbitSnapShot, Body);
                anchorState = new RootState(D(ReadPos(ao, ut)), D(ReadVel(ao, ut)));
                anchorKey = Key(anchorProto.orbitSnapShot);
                anchorId = anchorProto.vesselID;
                anchorShip = null;
            }
            else
            {
                anchorProto = null;
                anchorShip = null;
            }
            if (anchorState.HasValue)
            {
                // The anchor ship's velocity from its exact record when it has one: an orbit about a root far away holds the
                // velocity less well than the record (R23).
                CarriedShip own = OwnRecord(anchorId, anchorKey, anchorState.Value.PositionM, oldStars, ut);
                if (own != null && (own.Point != null || own.Reference != null))
                {
                    Double3 v = own.Point != null ? GapCarry.FrameVelocity(own, oldLayout) + own.RelativeVelocityMps
                        : (oldVel.TryGetValue(own.Reference, out Double3 sv) ? sv : Double3.Zero) + own.RelativeVelocityMps;
                    anchorState = new RootState(anchorState.Value.PositionM, v);
                }
            }

            // Gap ships: live vessels orbiting the root, then flight-state snapshots not yet vessels.
            var live = new List<KeyValuePair<Vessel, GapRecord>>();
            var liveIds = new HashSet<Guid>();
            foreach (Vessel v in FlightGlobals.Vessels)
            {
                if (v == null || v.orbit == null || v.orbit.referenceBody != Body) continue;
                liveIds.Add(v.id);
                var st = new RootState(D(ReadPos(v.orbit, ut)), D(ReadVel(v.orbit, ut)));
                bool isAnchor = anchorShip != null && v == anchorShip;
                GapRecord rec = isAnchor ? null : Kept(v.id, Key(v.orbit));
                if (rec != null && !GapCarry.UseRecord(rec.Ship, false, st.PositionM, oldStars, oldLayout)) rec = null;   // R12, R23
                if (rec != null) { live.Add(new KeyValuePair<Vessel, GapRecord>(v, rec)); continue; }
                string sid = v.id.ToString("N");
                CarriedShip c = isAnchor ? GapCarry.CaptureAsAnchor(sid, anchorState.Value, newPoint, oldStars, oldVel, oldLayout)
                    : anchorState.HasValue ? GapCarry.CaptureWithAnchorShip(sid, st, anchorState.Value, oldStars, oldVel, newPoint, oldPoint, oldLayout, frameAge)
                    : GapCarry.Capture(sid, st, oldStars, oldVel, oldPoint, oldLayout, frameAge);
                live.Add(new KeyValuePair<Vessel, GapRecord>(v, new GapRecord { Ship = c, Ut = ut }));
            }
            var snaps = new List<KeyValuePair<ProtoVessel, GapRecord>>();
            if (protos != null)
                foreach (ProtoVessel pv in protos)
                {
                    if (pv == null || pv.orbitSnapShot == null || pv.orbitSnapShot.ReferenceBodyIndex != Body.flightGlobalsIndex || liveIds.Contains(pv.vesselID)) continue;
                    Orbit o = SnapshotOrbit(pv.orbitSnapShot, Body);
                    var st = new RootState(D(ReadPos(o, ut)), D(ReadVel(o, ut)));
                    bool isAnchor = anchorProto != null && pv == anchorProto;
                    GapRecord rec = isAnchor ? null : Kept(pv.vesselID, Key(pv.orbitSnapShot));
                    if (rec != null && !GapCarry.UseRecord(rec.Ship, false, st.PositionM, oldStars, oldLayout)) rec = null;   // R12, R23
                    if (rec != null) { snaps.Add(new KeyValuePair<ProtoVessel, GapRecord>(pv, rec)); continue; }
                    string sid = pv.vesselID.ToString("N");
                    CarriedShip c = isAnchor ? GapCarry.CaptureAsAnchor(sid, anchorState.Value, newPoint, oldStars, oldVel, oldLayout)
                        : anchorState.HasValue ? GapCarry.CaptureWithAnchorShip(sid, st, anchorState.Value, oldStars, oldVel, newPoint, oldPoint, oldLayout, frameAge)
                        : GapCarry.Capture(sid, st, oldStars, oldVel, oldPoint, oldLayout, frameAge);
                    snaps.Add(new KeyValuePair<ProtoVessel, GapRecord>(pv, new GapRecord { Ship = c, Ut = ut }));
                }

            var lines = new List<string>();
            foreach (CelestialBody s in Stars())
            {
                if (s.orbit == null) continue;
                Vector3d target = TargetOf(s, layout);
                PlaceStar(s, target, ut);
                if (IdOf(s) != null) lines.Add(s.bodyName + " " + F(target.magnitude) + " m from the root");
            }
            int kept = 0;
            foreach (var kv in live)
            {
                Vessel v = kv.Key;
                WriteCarried(kv.Value, v.orbit, layout, newStars, newVel, ut, v.id, ref kept);
                if (v.orbitDriver != null) v.orbitDriver.updateFromParameters();
                if (v.protoVessel != null) v.protoVessel.orbitSnapShot = new OrbitSnapshot(v.orbit);
            }
            foreach (var kv in snaps)
            {
                var o = new Orbit();
                WriteCarried(kv.Value, o, layout, newStars, newVel, ut, kv.Key.vesselID, ref kept);
                kv.Key.orbitSnapShot = new OrbitSnapshot(o);
            }
            if (Planetarium.fetch != null) Planetarium.fetch.UpdateCBs();
            Anchor = anchor;
            Last = "anchor " + anchor + (anchorProto != null ? " (on '" + anchorProto.vesselName + "')" : anchorShip != null ? " (on '" + anchorShip.vesselName + "')" : "") +
                   "; " + live.Count + " gap ship(s) carried live, " + snaps.Count + " in a flight state (" + kept +
                   " from their exact records); " + string.Join("; ", lines.ToArray());
            Moves++;
            Log.Info("OriginRoot: layout: " + Last);
            return Last;
        }

        /// <summary>
        /// Writes a carried gap ship into <paramref name="o"/>: a star-referenced record moved on in a straight line to the
        /// move's time and written relative to the star's newly placed state then (exact however far the star is from the
        /// root); an anchor-ship one by Core's GapCarry. The orbit written is remembered, so the next move can tell whether
        /// anyone flew the ship since.
        /// R12: a kept record used to be written at its own capture time against the star's new orbit propagated back to it;
        /// the star circles the root, so that put the ship off by r·θ²/2 (θ the angle the star turns in between).
        /// R23: a point-referenced record is moved on the same way and written at the point's place in the new layout (a
        /// point does not move), so it is exact while the new anchor shares the point's base and keeps its relative values
        /// wherever the root goes.
        /// </summary>
        private static void WriteCarried(GapRecord r, Orbit o, GalaxyLayout layout, List<LayoutStar> newStars, Dictionary<Vbid, Double3> newVel, double ut, Guid id,
            ref int kept)
        {
            if (r.Ship.Reference != null && StarState(r.Ship.Reference, ut, out Vector3d sp, out Vector3d sv))
            {
                CarriedShip c = GapCarry.Advance(r.Ship, ut - r.Ut);
                o.UpdateFromFixedVectors(sp + V(c.RelativePositionM), sv + V(c.RelativeVelocityMps), Body, ut);
                if (r.Ut != ut) kept++;
                r = new GapRecord { Ship = c, Ut = ut };
            }
            else if (r.Ship.Point != null)
            {
                CarriedShip c = GapCarry.Advance(r.Ship, ut - r.Ut);
                // R28: the velocity relative to the record's star, at that star's speed about the root in the new layout.
                o.UpdateFromFixedVectors(V(layout.PointM(c.Point, c.RelativePositionM)), V(GapCarry.FrameVelocity(c, layout) + c.RelativeVelocityMps), Body, ut);
                if (r.Ut != ut) kept++;
                r = new GapRecord { Ship = c, Ut = ut };
            }
            else
            {
                RootState n = GapCarry.Apply(r.Ship, newStars, newVel);
                o.UpdateFromFixedVectors(V(n.PositionM), V(n.VelocityMps), Body, ut);
                r = new GapRecord { Ship = r.Ship, Ut = ut };
            }
            r.Written = Key(o);
            gapRecords[id] = r;
        }

        /// <summary>
        /// The anchor's stars re-placed for the current anchor: after a group shows another system (FD16), so the new star
        /// sits at its real place. Stars within <see cref="DriftAllowanceM"/> of their target (where their slow orbit has taken
        /// them since they were placed) are left alone, so this is safe in flight while the anchor does not change.
        /// </summary>
        internal static void PlaceAll(string why)
        {
            if (Body == null || Anchor == null || !Context()) return;
            double ut = Planetarium.GetUniversalTime();
            GalaxyLayout layout = Layout(Anchor);
            var moved = new List<string>();
            foreach (CelestialBody s in Stars())
            {
                if (s.orbit == null) continue;
                Vector3d target = TargetOf(s, layout);
                if ((ReadPos(s.orbit, ut) - target).magnitude <= DriftAllowanceM(s, ut)) continue;
                PlaceStar(s, target, ut);
                moved.Add(s.bodyName + " " + F(target.magnitude) + " m");
            }
            if (moved.Count == 0) return;
            if (Planetarium.fetch != null) Planetarium.fetch.UpdateCBs();
            Log.Info("OriginRoot: placed (" + why + "): " + string.Join(", ", moved.ToArray()));
        }

        /// <summary>
        /// The anchor for a vessel from its saved orbit: its star's system; for a ship in the gap the nearest shown star, or
        /// the ship itself (FD18) when it is farther than <see cref="FlightConstants.DeepSpaceReanchorM"/> from that star. The
        /// ship's own point comes from its exact record when it has one (<paramref name="id"/>), else from the live point
        /// anchor when it is nearer than every star, else from the nearest star (<see cref="GapCarry.SelfAnchor"/>, R23).
        /// </summary>
        internal static LayoutAnchor AnchorForSnapshot(OrbitSnapshot snap, out string how, double? atUt = null, Guid id = default)
        {
            how = "no orbit";
            if (snap == null || !Context()) return null;
            int idx = snap.ReferenceBodyIndex;
            CelestialBody body = idx >= 0 && idx < FlightGlobals.Bodies.Count ? FlightGlobals.Bodies[idx] : null;
            if (body == null) return null;
            if (body != Body)
            {
                CelestialBody star = StarFor(body);
                Vbid starId = IdOf(star);
                how = "in " + (star != null ? star.bodyName : "?") + "'s system";
                return starId != null ? AnchorOnStar(starId) : null;
            }
            double ut = atUt ?? Planetarium.GetUniversalTime();
            Orbit o = SnapshotOrbit(snap, Body);
            var ship = new RootState(D(ReadPos(o, ut)), D(ReadVel(o, ut)));
            var vel = new Dictionary<Vbid, Double3>();
            List<LayoutStar> stars = LiveStars(ut, vel);
            LayoutStar near = GapCarry.Nearest(stars, ship.PositionM, out double d);
            if (near == null) return null;
            if (d <= FlightConstants.DeepSpaceReanchorM)
            {
                how = "in the gap, " + F(d) + " m from " + near.Id + ": anchored there";
                return AnchorOnStar(near.Id);
            }
            CarriedShip own = OwnRecord(id, Key(snap), ship.PositionM, stars, ut);
            how = "in deep space, " + F(d) + " m from the nearest star: anchored on the ship (FD18" + (own != null ? ", from its exact record" : "") + ")";
            return GapCarry.SelfAnchor(Layout(CurrentAnchor), ship, stars, own, FrameAgeS(ut));
        }

        /// <summary>FD18 on request ("Re-anchor here"): a point anchor on a gap ship's saved state; null when it is not in the gap.</summary>
        internal static LayoutAnchor SelfAnchorFor(OrbitSnapshot snap, double ut, Guid id = default)
        {
            if (Body == null || snap == null || snap.ReferenceBodyIndex != Body.flightGlobalsIndex || !Context()) return null;
            Orbit o = SnapshotOrbit(snap, Body);
            var ship = new RootState(D(ReadPos(o, ut)), D(ReadVel(o, ut)));
            var vel = new Dictionary<Vbid, Double3>();
            List<LayoutStar> stars = LiveStars(ut, vel);
            return GapCarry.SelfAnchor(Layout(CurrentAnchor), ship, stars, OwnRecord(id, Key(snap), ship.PositionM, stars, ut), FrameAgeS(ut));
        }

        private static Guid selfAnchorRequest;

        /// <summary>
        /// FD18, "Re-anchor here": the next flight start anchors the root on this vessel (it sits at the anchor place, and ships
        /// near it keep their place relative to it), whatever its distance from the stars. Used once.
        /// </summary>
        internal static void RequestSelfAnchor(Guid vesselId) => selfAnchorRequest = vesselId;

        /// <summary>Root moves done this session (dev readout).</summary>
        internal static int Moves { get; private set; }

        /// <summary>
        /// Where a star is in Unity's world frame now, loaded or not: its place in the live layout (FD16) about the root.
        /// Positions in the layout frame are turned into an orbit's relative frame by <c>Planetarium.Zup.WorldToLocal</c> and
        /// into world axes by <c>xzy</c>, as <c>Orbit.getPositionAtUT</c> does (decompile 1.12.5:
        /// Orbit.getPositionFromTrueAnomaly). Checked in game against loaded stars' bodies (<c>GET /fly4</c>, "starCheck").
        /// </summary>
        internal static bool WorldOfStar(Vbid id, out Vector3d world)
        {
            world = Vector3d.zero;
            if (Body == null || id == null || !Context()) return false;
            LayoutAnchor anchor = CurrentAnchor;
            if (anchor == null) return false;
            Double3 p = Layout(anchor).PositionM(PositionOf(id));
            world = Body.position + Planetarium.Zup.WorldToLocal(V(p)).xzy;
            return true;
        }

        /// <summary>A world position as a place about the root in the layout frame (the inverse of <see cref="WorldOfStar"/>).</summary>
        internal static Double3 LayoutOfWorld(Vector3d world) => D(Planetarium.Zup.LocalToWorld((world - Body.position).xzy));

        /// <summary>The galactic position of a place about the root (layout frame), by the live layout; false without one.</summary>
        internal static bool GalacticOfLayout(Double3 positionM, out GalaxyPosition galactic)
        {
            galactic = default;
            if (Body == null || !Context() || CurrentAnchor == null) return false;
            galactic = Layout(CurrentAnchor).GalacticOf(positionM);
            return true;
        }

        /// <summary>The live game's galaxy parameters, or null without a galaxy.</summary>
        internal static GalaxyParameters Galaxy => Context() ? galaxy : null;

        /// <summary>The live game's seed (valid when <see cref="Galaxy"/> is not null).</summary>
        internal static ulong GalaxySeed => seed;

        /// <summary>A star's galactic position (home or a generated star), or false without a galaxy.</summary>
        internal static bool TryPositionOf(Vbid id, out GalaxyPosition position)
        {
            position = default;
            if (id == null || !Context()) return false;
            position = PositionOf(id);
            return true;
        }

        private static Orbit SnapshotOrbit(OrbitSnapshot snap, CelestialBody reference)
        {
            Orbit o = snap.Load();
            o.referenceBody = reference;
            o.Init();
            return o;
        }

        // ------------------------------------------------------------------ persistence (GalaxyScenario's LAYOUT node)

        internal const string LayoutNode = "LAYOUT";

        /// <summary>The game whose layout is live: scene changes keep the Game object, a load (F9, main menu) makes a new one.</summary>
        private static Game appliedFor;

        internal static void SaveLayout(ConfigNode scenarioNode)
        {
            if (Body == null || Anchor == null) return;
            ConfigNode n = scenarioNode.AddNode(LayoutNode);
            n.AddValue("placementVersion", PlacementVersion);
            n.AddValue("anchor", Anchor.ToText());
            foreach (var kv in gapRecords)
            {
                GapRecord r = kv.Value;
                if ((r.Ship.Reference == null && r.Ship.Point == null) || r.Written == null) continue;
                ConfigNode g = n.AddNode("GAP");
                g.AddValue("id", kv.Key.ToString("N"));
                // R23: a record on a point saves the point's line in place of the star (older builds skip such a record and
                // carry that ship from its orbit).
                if (r.Ship.Reference != null) g.AddValue("star", r.Ship.Reference.ToString());
                else g.AddValue("point", r.Ship.Point.ToText());
                // R28: the star a point record's velocity is kept against (without it the velocity is about the root).
                if (r.Ship.VelocityStar != null) g.AddValue("vstar", r.Ship.VelocityStar.ToString());
                g.AddValue("ut", R(r.Ut));
                Double3 rp = r.Ship.RelativePositionM, rv = r.Ship.RelativeVelocityMps;
                g.AddValue("rel", R(rp.X) + " " + R(rp.Y) + " " + R(rp.Z) + " " + R(rv.X) + " " + R(rv.Y) + " " + R(rv.Z));
                var w = new List<string>();
                foreach (double x in r.Written) w.Add(R(x));
                g.AddValue("written", string.Join(" ", w.ToArray()));
            }
        }

        private static string R(double v) => v.ToString("R", CultureInfo.InvariantCulture);

        private static void LoadGapRecords(ConfigNode layout)
        {
            gapRecords.Clear();
            if (layout == null) return;
            foreach (ConfigNode g in layout.GetNodes("GAP"))
            {
                try
                {
                    var id = new Guid(g.GetValue("id"));
                    double ut = double.Parse(g.GetValue("ut"), NumberStyles.Float, CultureInfo.InvariantCulture);
                    double[] rel = Doubles(g.GetValue("rel"), 6), written = Doubles(g.GetValue("written"), 7);
                    if (rel == null || written == null) continue;
                    Double3 rp = new Double3(rel[0], rel[1], rel[2]), rv = new Double3(rel[3], rel[4], rel[5]);
                    CarriedShip ship;
                    string starText = g.GetValue("star"), pointText = g.GetValue("point");
                    if (starText != null)
                    {
                        if (!Vbid.TryParse(starText, out Vbid star) || star == null) continue;
                        ship = new CarriedShip(id.ToString("N"), star, rp, rv);
                    }
                    else if (pointText != null && LayoutAnchor.TryParse(pointText, out LayoutAnchor point) && point != null && point.IsPoint)
                    {
                        string vstarText = g.GetValue("vstar");
                        if (vstarText != null && Vbid.TryParse(vstarText, out Vbid vstar) && vstar != null)
                            ship = new CarriedShip(id.ToString("N"), point, rp, rv, vstar, PositionOf(vstar));
                        else
                            ship = new CarriedShip(id.ToString("N"), point, rp, rv);
                    }
                    else continue;
                    gapRecords[id] = new GapRecord { Ship = ship, Ut = ut, Written = written };
                }
                catch (Exception e)
                {
                    Log.Warn("OriginRoot: a saved gap record does not read (" + e.Message + "); that ship is carried from its orbit.");
                }
            }
        }

        private static double[] Doubles(string text, int n)
        {
            if (text == null) return null;
            string[] parts = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != n) return null;
            var d = new double[n];
            for (int i = 0; i < n; i++)
                if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out d[i])) return null;
            return d;
        }

        /// <summary>From <c>GalaxyScenario.OnLoad</c>: the game's layout, when FlightState.Load did not apply it already.</summary>
        internal static void OnScenarioLoad(ConfigNode scenarioNode)
        {
            if (Body == null || HighLogic.CurrentGame == null || ReferenceEquals(HighLogic.CurrentGame, appliedFor)) return;
            FlightState fs = HighLogic.CurrentGame.flightState;
            ApplyLayout(HighLogic.CurrentGame, scenarioNode, fs?.protoVessels, fs != null ? fs.universalTime : Planetarium.GetUniversalTime());
        }

        /// <summary>A game's own saved layout, if it is not the live one yet (a load, F9, a scene's first FlightState.Load).</summary>
        internal static void ApplyLayoutOf(Game game, List<ProtoVessel> protos, double ut)
        {
            if (Body == null || game == null || ReferenceEquals(game, appliedFor)) return;
            ApplyLayout(game, ReadGameNode(game), protos, ut);
        }

        /// <summary>The GalaxyScenario node of a game being loaded (before the scenario runs); sets the galaxy context.</summary>
        private static ConfigNode ReadGameNode(Game game)
        {
            if (game?.scenarios == null) return null;
            foreach (ProtoScenarioModule m in game.scenarios)
            {
                if (m == null || m.moduleName != nameof(GalaxyScenario)) continue;
                ConfigNode node = m.GetData();
                string seedText = node?.GetValue("seed");
                if (seedText != null && ulong.TryParse(seedText, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong s))
                {
                    int density = 1000;
                    string dt = node.GetValue("densityPerMille");
                    if (dt != null) int.TryParse(dt, NumberStyles.Integer, CultureInfo.InvariantCulture, out density);
                    SetContext(s, density);
                }
                return node;
            }
            return null;
        }

        private static void ApplyLayout(Game game, ConfigNode scenarioNode, List<ProtoVessel> protos, double ut)
        {
            appliedFor = game;
            if (!Context()) return;
            ConfigNode layout = scenarioNode?.GetNode(LayoutNode);
            LoadGapRecords(layout);
            LayoutAnchor anchor = null;
            if (layout != null && !LayoutAnchor.TryParse(layout.GetValue("anchor"), out anchor))
                Log.Error("OriginRoot: the save's layout anchor '" + layout.GetValue("anchor") + "' does not parse; anchoring on home.");
            if (layout == null)
            {
                // FD14: a save made before the root. Stars to their real places about home; old drifters re-placed by their star.
                Anchor = null;
                LastMigrated = Migrate(protos, ut);
                Relayout(HomeAnchor, null, null, ut);
                Log.Info("OriginRoot: save made before the root: migrated (" + LastMigrated + " ship(s) in the gap re-placed).");
                return;
            }
            Anchor = null;
            Relayout(anchor ?? HomeAnchor, null, null, ut);
            Log.Info("OriginRoot: the save's layout applied: " + Anchor);
        }

        /// <summary>
        /// FD14: in a save made before the root, Kerbol was the root and each group's ProxyStar orbited it 1e13 m out
        /// (<see cref="PoolLayout.ProxyDistanceM"/>, at its group's phase). Ships orbiting Kerbol beyond its SOI (old drifters)
        /// keep their offset and velocity relative to the nearest of those old places, and are written about the root with
        /// the stars at their real places about home. Ships inside a star's SOI keep their star-relative orbits.
        /// </summary>
        private static int Migrate(List<ProtoVessel> protos, double ut)
        {
            if (protos == null) return 0;
            CelestialBody kerbol = FlightGlobals.Bodies[0];
            var oldPos = new Dictionary<CelestialBody, Vector3d> { { kerbol, Vector3d.zero } };
            var oldVel = new Dictionary<CelestialBody, Vector3d> { { kerbol, Vector3d.zero } };
            foreach (CelestialBody s in Stars())
            {
                PoolSlot slot = PoolRegistry.Find(s);
                if (slot == null || IdOf(s) == null) continue;
                var o = new Orbit(0, 0, PoolLayout.ProxyDistanceM, 0, 0, PoolLayout.ProxyPhaseRad(slot.Definition.Group), 0, kerbol);
                o.Init();
                oldPos[s] = ReadPos(o, ut);
                oldVel[s] = ReadVel(o, ut);
            }
            GalaxyLayout layout = Layout(HomeAnchor);
            int n = 0;
            foreach (ProtoVessel pv in protos)
            {
                if (pv?.orbitSnapShot == null || pv.orbitSnapShot.ReferenceBodyIndex != 0) continue;
                Orbit o = SnapshotOrbit(pv.orbitSnapShot, kerbol);
                Vector3d p = ReadPos(o, ut), v = ReadVel(o, ut);
                if (p.magnitude <= FlightConstants.KerbolSoiM) continue;
                CelestialBody near = null;
                double best = double.PositiveInfinity;
                foreach (var kv in oldPos)
                {
                    double d = (p - kv.Value).magnitude;
                    if (d < best) { best = d; near = kv.Key; }
                }
                Vector3d target = TargetOf(near, layout);
                var no = new Orbit();
                no.UpdateFromFixedVectors(target + (p - oldPos[near]), Circular(target) + (v - oldVel[near]), Body, ut);
                pv.orbitSnapShot = new OrbitSnapshot(no);
                n++;
                Log.Info("OriginRoot: migrated '" + pv.vesselName + "' (" + F(best) + " m from " + near.bodyName + "'s old place).");
            }
            return n;
        }

        internal static string F(double v) => v.ToString("G4", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// FD17 in the Space Center, the editors and the Tracking Station, and the settings stock resets (Sun, Kerbol's SOI, the
    /// root hidden), re-asserted at each scene and every few seconds.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class OriginRootKeeper : MonoBehaviour
    {
        private float next;

        private void Awake()
        {
            DontDestroyOnLoad(gameObject);
            GameEvents.onLevelWasLoadedGUIReady.Add(OnScene);
            GameEvents.onLevelWasLoaded.Add(OnLevel);
            GameEvents.onPlanetariumTargetChanged.Add(OnTarget);
            GameEvents.onGameSceneLoadRequested.Add(OnRequested);
        }

        private void OnDestroy()
        {
            GameEvents.onLevelWasLoadedGUIReady.Remove(OnScene);
            GameEvents.onLevelWasLoaded.Remove(OnLevel);
            GameEvents.onPlanetariumTargetChanged.Remove(OnTarget);
            GameEvents.onGameSceneLoadRequested.Remove(OnRequested);
        }

        /// <summary>
        /// Going to the Space Center or an editor, home becomes the anchor before the scene loads (no vessel loaded). From a
        /// point anchor, the ships near it (the anchor ship among them) are carried with that point or by their exact records,
        /// not against a star light-years away (R23), so they need no anchor ship here.
        /// </summary>
        private void OnRequested(GameScenes scene)
        {
            if (OriginRoot.Body == null) return;
            if (scene == GameScenes.SPACECENTER || scene == GameScenes.EDITOR)
                OriginRoot.MoveTo(OriginRoot.HomeAnchorOrNull(), HighLogic.CurrentGame?.flightState?.protoVessels, "going to " + scene);
        }

        private void OnLevel(GameScenes scene)
        {
            if (OriginRoot.Body == null) return;
            if (scene == GameScenes.SPACECENTER || scene == GameScenes.EDITOR)
                OriginRoot.MoveTo(OriginRoot.HomeAnchorOrNull(), HighLogic.CurrentGame?.flightState?.protoVessels, scene.ToString());
            else if (scene == GameScenes.TRACKSTATION && PlanetariumCamera.fetch != null)
                OnTarget(PlanetariumCamera.fetch.target);
        }

        /// <summary>FD17 and R3: in the Tracking Station the root moves to the focused system (no vessel is loaded there).</summary>
        private void OnTarget(MapObject target)
        {
            if (OriginRoot.Body == null || target == null || HighLogic.LoadedScene != GameScenes.TRACKSTATION || OriginRoot.HomeAnchorOrNull() == null) return;
            CelestialBody body = target.celestialBody != null ? target.celestialBody : target.vessel != null ? target.vessel.mainBody : null;
            if (body == null) return;
            LayoutAnchor anchor;
            Vessel anchorShip = null;
            if (OriginRoot.IsOrigin(body) && target.vessel != null && target.vessel.protoVessel != null)
            {
                anchor = OriginRoot.AnchorForSnapshot(target.vessel.protoVessel.orbitSnapShot, out _, null, target.vessel.id);
                // R23: a ship in deep space becomes the anchor (FD18) as at flight start: it goes to the anchor place, and the
                // ships near it keep their place relative to it.
                if (anchor != null && anchor.IsPoint) anchorShip = target.vessel;
            }
            else
            {
                Vbid id = OriginRoot.IdOf(OriginRoot.StarFor(body));
                anchor = id != null ? OriginRoot.AnchorOnStar(id) : null;
            }
            if (anchor != null)
                OriginRoot.MoveTo(anchor, HighLogic.CurrentGame?.flightState?.protoVessels, "Tracking Station focus " + body.bodyName, null, null, anchorShip);
        }

        private void OnScene(GameScenes scene)
        {
            if (OriginRoot.Body != null && FlightGlobals.Bodies != null && FlightGlobals.Bodies.Count > 0)
                OriginRoot.Keep(FlightGlobals.Bodies[0], scene.ToString());
        }

        private void Update()
        {
            if (OriginRoot.Body == null || Time.realtimeSinceStartup < next) return;
            next = Time.realtimeSinceStartup + 5f;
            if (FlightGlobals.Bodies != null && FlightGlobals.Bodies.Count > 0) OriginRoot.Keep(FlightGlobals.Bodies[0], "check");
        }
    }
}
