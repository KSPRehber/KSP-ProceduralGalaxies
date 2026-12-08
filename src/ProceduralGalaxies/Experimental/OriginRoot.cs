using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using KSPAchievements;
using ProceduralGalaxies.Pool;
using UnityEngine;

namespace ProceduralGalaxies.Experimental
{
    /// <summary>
    /// EXPERIMENT exp-root (2026-12-08, research 29 option c). A placeholder root body, <c>PGOrigin</c>, is added at startup:
    /// Kerbol and both ProxyStars become its children, so Kerbol is no longer the root of KSP's body tree. Moving "the
    /// origin" means re-laying out the origin's children at a scene change (<see cref="Move"/>), so whatever the player is
    /// near sits close to the coordinate origin and the rest (Kerbol included) can be far away.
    /// <para>Off unless the environment variable <c>PG_ORIGIN_ROOT=1</c> is set before KSP starts. Saves made with it hold
    /// vessels around a body index that does not exist without it: test saves only.</para>
    /// <para>Stock assumes in several places that <c>Planetarium.fetch.Sun</c> is the root of the tree. It stays Kerbol here
    /// (150 contract, Sentinel and comet uses read it as "the Sun"), and four places are patched instead (decompile of the
    /// Almost-Stock 1.12.5 Assembly-CSharp):
    /// <list type="bullet">
    /// <item><c>Planetarium.FixedUpdate</c> and <c>UpdateCBs</c> start <c>FindRootBody</c> from <c>Sun</c>: from Kerbol
    /// the origin's other children would never be updated. Patched to start from the origin.</item>
    /// <item><c>Planetarium.FrameIsRotating</c> walks the tree from <c>Sun</c>: same patch.</item>
    /// <item><c>CelestialBody.CBUpdate</c> walks parents until one whose parent is <c>Planetarium.fetch.Sun</c> (the solar
    /// day): from any body outside Kerbol's subtree, and from Kerbol itself, that loop never ends (the root is its own
    /// parent). Patched to stop at the body's own star, or at the root.</item>
    /// <item><c>FlightGlobals.getMainBody(Vector3d)</c> searches SOIs from <c>bodies[0]</c> (Kerbol): positions in a
    /// generated system would resolve to Kerbol. Patched to search from the origin.</item>
    /// </list></para>
    /// </summary>
    internal static class OriginRoot
    {
        internal const string BodyName = "PGOrigin";

        /// <summary>Every child of the origin sits this far from it in the default layout, and the anchor after a move.</summary>
        internal const double RingRadiusM = 1e13;

        internal static readonly bool Enabled = Environment.GetEnvironmentVariable("PG_ORIGIN_ROOT") == "1";

        /// <summary>
        /// The origin's gravitational parameter: small, so orbits about it are frozen (period about 2e5 KSP years at
        /// 1e13 m) yet ships in the gap still have a body to orbit. <c>PG_ORIGIN_MU</c> overrides it.
        /// </summary>
        internal static readonly double Mu = ReadDouble("PG_ORIGIN_MU", 1e15, 1, 1e20);

        private const double OriginRadiusM = 1000;

        /// <summary>The live origin body, once spawned.</summary>
        internal static CelestialBody Body { get; private set; }

        internal static PSystemBody Prefab { get; private set; }

        internal static bool PatchesOk { get; private set; }

        /// <summary>Which body the last layout anchors on ("Kerbol", a ProxyStar's name, or "default").</summary>
        internal static string Anchor { get; private set; } = "default";

        /// <summary>Changes with every layout; saved with the game so a scene load re-applies only a different layout.</summary>
        internal static string LayoutId { get; private set; } = "default";

        internal static string Last { get; private set; }

        internal static bool IsOrigin(CelestialBody body) => body != null && Body != null && body == Body;

        // ------------------------------------------------------------------ startup

        /// <summary>
        /// Prefab time (inside <c>PoolInjector.Inject</c>, after the slots): patch stock, clone Kerbol's prefab as the
        /// origin, make it the prefab root with Kerbol under it. Returns the origin's prefab, or null when off or failed
        /// (then nothing changed and the pool lays out as before).
        /// </summary>
        internal static PSystemBody Inject(PSystemManager mgr, PSystemBody kerbol, Transform holder, int index)
        {
            if (!Enabled) return null;
            try
            {
                InstallPatches();
                if (!PatchesOk)
                {
                    Log.Error("OriginRoot: stock patches did not all apply; the origin is not added.");
                    return null;
                }
                PSystemBody pb = CloneRoot(kerbol, holder);
                CelestialBody cb = pb.celestialBody;
                cb.bodyName = BodyName;
                cb.gameObject.name = BodyName;
                cb.transform.name = BodyName;
                cb.bodyDisplayName = "Origin^N";
                cb.bodyAdjectiveDisplayName = "Origin^N";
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
                if (pb.scaledVersion != null)
                    foreach (ScaledSun ss in pb.scaledVersion.GetComponentsInChildren<ScaledSun>(true))
                        UnityEngine.Object.DestroyImmediate(ss);

                // Kerbol becomes a child: it needs an orbit driver and renderer like any non-root prefab body
                // (PSystemManager.SpawnBody reads the renderer's colours and destroys it).
                CelestialBody k = kerbol.celestialBody;
                OrbitDriver kd = k.gameObject.GetComponent<OrbitDriver>() ?? k.gameObject.AddComponent<OrbitDriver>();
                OrbitRenderer kr = k.gameObject.GetComponent<OrbitRenderer>() ?? k.gameObject.AddComponent<OrbitRenderer>();
                kr.orbitColor = new Color(1f, 0.85f, 0.4f, 1f);
                kr.nodeColor = new Color(1f, 0.85f, 0.4f, 1f);
                kd.updateMode = OrbitDriver.UpdateMode.UPDATE;
                kd.celestialBody = k;
                // Default layout: Kerbol at mean anomaly pi/2 on the ring, ProxyStars at 0 and pi (PoolLayout phases), all
                // on one circle about the origin so they turn together and keep their distances.
                kd.orbit = new Orbit(0, 0, RingRadiusM, 0, 0, Math.PI / 2, 0, cb);
                kd.referenceBody = cb;
                kerbol.orbitDriver = kd;
                kerbol.orbitRenderer = kr;
                k.sphereOfInfluence = PoolLayout.ProxySphereOfInfluenceM;
                k.hillSphere = PoolLayout.ProxySphereOfInfluenceM;

                pb.children = new List<PSystemBody> { kerbol };
                mgr.systemPrefab.rootBody = pb;
                Prefab = pb;
                Log.Warn("OriginRoot: EXPERIMENT on: '" + BodyName + "' (index " + index + ", mu " + F(Mu) + ") is the root; Kerbol orbits it at " +
                         F(RingRadiusM) + " m.");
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

        /// <summary>After spawn (OnPSystemReady): find the live origin and point stock's "Sun" back at Kerbol.</summary>
        internal static void AfterSpawn(CelestialBody kerbol)
        {
            if (Prefab == null) return;
            foreach (CelestialBody b in FlightGlobals.Bodies)
                if (b != null && b.bodyName == BodyName) Body = b;
            if (Body == null)
            {
                Log.Error("OriginRoot: the origin did not spawn.");
                return;
            }
            Keep(kerbol, "spawn");
            Log.Warn("OriginRoot: live origin " + Body.bodyName + " index " + Body.flightGlobalsIndex + "; Kerbol orbits " +
                     (kerbol.referenceBody != null ? kerbol.referenceBody.bodyName : "null") + "; root of tree " + TreeRoot(Planetarium.fetch)?.bodyName);
        }

        /// <summary>The settings stock reset at spawn or recomputes: Sun, flare, Kerbol's SOI, the origin hidden.</summary>
        internal static void Keep(CelestialBody kerbol, string when)
        {
            if (Body == null || kerbol == null) return;
            var fixedList = new List<string>();
            if (Planetarium.fetch != null && Planetarium.fetch.Sun != kerbol) { Planetarium.fetch.Sun = kerbol; fixedList.Add("Planetarium.Sun"); }
            PSystemManager mgr = PSystemManager.Instance;
            if (mgr != null && mgr.sun != null && mgr.sun.sun == Body) { mgr.sun.sun = kerbol; fixedList.Add("Sun.sun"); }
            if (mgr != null && mgr.sunFlare != null && mgr.sunFlare.sun == Body) { mgr.sunFlare.sun = kerbol; fixedList.Add("SunFlare.sun"); }
            if (Sun.Instance != null && Sun.Instance.sun == Body) { Sun.Instance.sun = kerbol; fixedList.Add("Sun.Instance.sun"); }
            if (kerbol.sphereOfInfluence != PoolLayout.ProxySphereOfInfluenceM)
            {
                fixedList.Add("Kerbol SOI " + F(kerbol.sphereOfInfluence));
                kerbol.sphereOfInfluence = PoolLayout.ProxySphereOfInfluenceM;
                kerbol.hillSphere = PoolLayout.ProxySphereOfInfluenceM;
            }
            if (!double.IsPositiveInfinity(Body.sphereOfInfluence)) { Body.sphereOfInfluence = double.PositiveInfinity; fixedList.Add("origin SOI"); }
            if (Body.scaledBody != null)
                foreach (Renderer r in Body.scaledBody.GetComponentsInChildren<Renderer>(true))
                    if (r.enabled) { r.enabled = false; if (!fixedList.Contains("origin hidden")) fixedList.Add("origin hidden"); }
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

        /// <summary>The body the planetarium's update starts from: the origin when it exists, else stock's Sun.</summary>
        public static CelestialBody TreeRoot(Planetarium p) => Body != null ? Body : p != null ? p.Sun : null;

        /// <summary>
        /// Where CBUpdate's solar-day walk stops for <paramref name="body"/>: its first star ancestor, or the root. With no
        /// origin it is stock's <c>Planetarium.fetch.Sun</c>.
        /// </summary>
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
            var h = new Harmony("ProceduralGalaxies.Experimental.OriginRoot");
            var sunToRoot = new HarmonyMethod(AccessTools.Method(typeof(OriginRoot), nameof(SunToRootTranspiler)));
            h.Patch(AccessTools.Method(typeof(Planetarium), "FixedUpdate"), transpiler: sunToRoot);
            h.Patch(AccessTools.Method(typeof(Planetarium), nameof(Planetarium.UpdateCBs)), transpiler: sunToRoot);
            h.Patch(AccessTools.Method(typeof(Planetarium), nameof(Planetarium.FrameIsRotating)), transpiler: sunToRoot);
            h.Patch(AccessTools.Method(typeof(CelestialBody), nameof(CelestialBody.CBUpdate)),
                transpiler: new HarmonyMethod(AccessTools.Method(typeof(OriginRoot), nameof(SolarDayTranspiler))));
            MethodInfo inSoiMethod = AccessTools.Method(typeof(FlightGlobals), "inSOI");
            inSoi = inSoiMethod != null ? AccessTools.MethodDelegate<Func<Vector3d, CelestialBody, CelestialBody>>(inSoiMethod) : null;
            h.Patch(AccessTools.Method(typeof(FlightGlobals), nameof(FlightGlobals.getMainBody), new[] { typeof(Vector3d) }),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(OriginRoot), nameof(GetMainBodyPrefix))));
            int fixedUpdate = Count("Planetarium.FixedUpdate"), update = Count("Planetarium.UpdateCBs"), rotating = Count("Planetarium.FrameIsRotating"),
                solar = Count("CelestialBody.CBUpdate");
            PatchesOk = fixedUpdate >= 1 && update >= 1 && rotating >= 1 && solar == 1 && inSoi != null;
            Log.Warn("OriginRoot: patches FixedUpdate " + fixedUpdate + ", UpdateCBs " + update + ", FrameIsRotating " + rotating + ", CBUpdate " + solar +
                     ", inSOI " + (inSoi != null) + " -> " + (PatchesOk ? "ok" : "NOT OK"));
        }

        private static int Count(string key) => replaced.TryGetValue(key, out int n) ? n : 0;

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

        // ------------------------------------------------------------------ the origin move

        /// <summary>The origin's direct children that carry a system: Kerbol and the ProxyStars (shown or not).</summary>
        internal static List<CelestialBody> Stars()
        {
            var list = new List<CelestialBody>();
            if (Body == null) return list;
            CelestialBody kerbol = FlightGlobals.Bodies[0];
            list.Add(kerbol);
            foreach (PoolSlot s in PoolRegistry.Slots)
                if (s.Definition.Role == Core.Ksp.SlotRole.ProxyStar && s.Body != null) list.Add(s.Body);
            return list;
        }

        /// <summary>Why a move cannot run now, or null.</summary>
        internal static string WhyNotMove()
        {
            if (Body == null) return "The origin experiment is off (set PG_ORIGIN_ROOT=1 before KSP starts).";
            if (HighLogic.LoadedScene != GameScenes.TRACKSTATION) return "Moves run in the Tracking Station only.";
            return null;
        }

        /// <summary>
        /// Re-lays out the origin's children: <paramref name="anchor"/> goes to (0, <see cref="RingRadiusM"/>, 0) about the
        /// origin; Kerbol and group 0's star are put <paramref name="distanceM"/> apart (null: as now) along their current
        /// direction; every other star keeps its offset from the body it was laid out with; ships in the gap (orbiting the
        /// origin) keep their offset and velocity relative to their nearest star. Bodies get circular orbits about the
        /// origin (their speeds are a few m/s at most). Tracking Station only. Returns a summary.
        /// </summary>
        internal static string Move(CelestialBody anchor, double? distanceM)
        {
            string why = WhyNotMove();
            if (why != null) return why;
            CelestialBody kerbol = FlightGlobals.Bodies[0];
            PoolSlot s0 = PoolRegistry.ProxyOf(0);
            CelestialBody star0 = s0?.Body;
            if (anchor == null || star0 == null) return "No anchor or no group 0 star.";
            double ut = Planetarium.GetUniversalTime();
            List<CelestialBody> stars = Stars();
            var oldPos = new Dictionary<CelestialBody, Vector3d>();
            var oldVel = new Dictionary<CelestialBody, Vector3d>();
            foreach (CelestialBody s in stars)
            {
                if (s.orbit == null || s.referenceBody != Body) return s.bodyName + " does not orbit the origin.";
                oldPos[s] = s.orbit.getRelativePositionAtUT(ut);
                oldVel[s] = s.orbit.getOrbitalVelocityAtUT(ut);
            }

            // Offsets from Kerbol, with group 0's star scaled to the asked distance and every other star kept relative to it.
            var offset = new Dictionary<CelestialBody, Vector3d>();
            Vector3d k0 = oldPos[star0] - oldPos[kerbol];
            Vector3d k0New = distanceM.HasValue ? k0.normalized * distanceM.Value : k0;
            foreach (CelestialBody s in stars)
            {
                if (s == kerbol) offset[s] = Vector3d.zero;
                else if (s == star0) offset[s] = k0New;
                else offset[s] = k0New + (oldPos[s] - oldPos[star0]);
            }
            Vector3d anchorAt = new Vector3d(0, RingRadiusM, 0);
            Vector3d shift = anchorAt - offset[anchor];
            var newPos = new Dictionary<CelestialBody, Vector3d>();
            var lines = new List<string>();
            foreach (CelestialBody s in stars)
            {
                newPos[s] = shift + offset[s];
                if (newPos[s].magnitude < 0.5 * RingRadiusM)
                    lines.Add("warning: " + s.bodyName + " only " + F(newPos[s].magnitude) + " m from the origin");
            }

            // Ships in the gap: keep their place relative to their nearest star (before the move).
            int ships = 0;
            var shipMoves = new List<KeyValuePair<Vessel, KeyValuePair<Vector3d, Vector3d>>>();
            foreach (Vessel v in FlightGlobals.Vessels)
            {
                if (v == null || v.orbit == null || v.orbit.referenceBody != Body) continue;
                Vector3d p = v.orbit.getRelativePositionAtUT(ut);
                Vector3d vel = v.orbit.getOrbitalVelocityAtUT(ut);
                CelestialBody near = null;
                double best = double.PositiveInfinity;
                foreach (CelestialBody s in stars)
                {
                    double d = (p - oldPos[s]).magnitude;
                    if (d < best) { best = d; near = s; }
                }
                Vector3d np = newPos[near] + (p - oldPos[near]);
                Vector3d nv = Circular(newPos[near]) + (vel - oldVel[near]);
                shipMoves.Add(new KeyValuePair<Vessel, KeyValuePair<Vector3d, Vector3d>>(v, new KeyValuePair<Vector3d, Vector3d>(np, nv)));
                ships++;
            }

            foreach (CelestialBody s in stars)
            {
                s.orbit.UpdateFromStateVectors(newPos[s], Circular(newPos[s]), Body, ut);
                s.orbitDriver.updateFromParameters();
                lines.Add(s.bodyName + " at " + F(newPos[s].magnitude) + " m from the origin, " + F((newPos[s] - newPos[anchor]).magnitude) + " m from the anchor");
            }
            foreach (var m in shipMoves)
            {
                Vessel v = m.Key;
                v.orbit.UpdateFromStateVectors(m.Value.Key, m.Value.Value, Body, ut);
                if (v.orbitDriver != null) v.orbitDriver.updateFromParameters();
                if (v.protoVessel != null) v.protoVessel.orbitSnapShot = new OrbitSnapshot(v.orbit);
            }
            Planetarium.fetch.UpdateCBs();
            Anchor = anchor.bodyName;
            LayoutId = Guid.NewGuid().ToString("N");
            Last = "anchor " + Anchor + (distanceM.HasValue ? ", Kerbol to " + star0.bodyName + " " + F(distanceM.Value) + " m" : "") + ", " + ships +
                   " ship(s) in the gap carried; " + string.Join("; ", lines.ToArray());
            Log.Warn("OriginRoot: move: " + Last);
            return Last;
        }

        /// <summary>A circular velocity about the origin for a body at <paramref name="pos"/> (zup frame).</summary>
        internal static Vector3d Circular(Vector3d pos)
        {
            double r = pos.magnitude;
            if (!(r > 0)) return Vector3d.zero;
            Vector3d dir = Vector3d.Cross(new Vector3d(0, 0, 1), pos / r);
            if (dir.magnitude < 1e-9) dir = new Vector3d(1, 0, 0);
            return dir.normalized * Math.Sqrt(Mu / r);
        }

        // ------------------------------------------------------------------ persistence (the layout travels with the save)

        internal static void SaveLayout(ConfigNode node)
        {
            if (Body == null) return;
            node.SetValue("layoutId", LayoutId, true);
            node.SetValue("anchor", Anchor, true);
            foreach (CelestialBody s in Stars())
            {
                if (s.orbit == null) continue;
                Orbit o = s.orbit;
                ConfigNode b = node.AddNode("BODY");
                b.AddValue("name", s.bodyName);
                b.AddValue("sma", R(o.semiMajorAxis));
                b.AddValue("ecc", R(o.eccentricity));
                b.AddValue("inc", R(o.inclination));
                b.AddValue("lan", R(o.LAN));
                b.AddValue("argPe", R(o.argumentOfPeriapsis));
                b.AddValue("mEp", R(o.meanAnomalyAtEpoch));
                b.AddValue("epoch", R(o.epoch));
            }
        }

        /// <summary>The game whose layout is live: scene changes keep the Game object, a load (F9, main menu) makes a new one.</summary>
        private static Game appliedFor;

        internal static void LoadLayout(ConfigNode node)
        {
            if (Body == null) return;
            // A scene change within one game: the layout is already live (a move since the last save must not be undone).
            if (HighLogic.CurrentGame != null && ReferenceEquals(HighLogic.CurrentGame, appliedFor)) return;
            appliedFor = HighLogic.CurrentGame;
            string id = node != null ? node.GetValue("layoutId") : null;
            if (id == null) id = "default";
            if (id == LayoutId) return;
            int applied = 0;
            if (node != null)
                foreach (ConfigNode b in node.GetNodes("BODY"))
                {
                    CelestialBody s = Stars().Find(x => x.bodyName == b.GetValue("name"));
                    if (s == null || s.orbit == null) continue;
                    s.orbit.SetOrbit(D(b, "inc"), D(b, "ecc"), D(b, "sma"), D(b, "lan"), D(b, "argPe"), D(b, "mEp"), D(b, "epoch"), Body);
                    s.orbit.Init();
                    s.orbitDriver.updateFromParameters();
                    applied++;
                }
            if (applied == 0) DefaultLayout();
            if (Planetarium.fetch != null) Planetarium.fetch.UpdateCBs();
            Anchor = node != null ? node.GetValue("anchor") ?? "default" : "default";
            LayoutId = id;
            Log.Warn("OriginRoot: layout " + id + " applied (" + (applied > 0 ? applied + " bodies from the save" : "default") + ").");
        }

        /// <summary>Kerbol at mean anomaly pi/2 on the ring, each ProxyStar at its PoolLayout phase.</summary>
        private static void DefaultLayout()
        {
            foreach (CelestialBody s in Stars())
            {
                if (s.orbit == null) continue;
                PoolSlot slot = PoolRegistry.Find(s);
                double ma = slot == null ? Math.PI / 2 : PoolLayout.ProxyPhaseRad(slot.Definition.Group);
                s.orbit.SetOrbit(0, 0, RingRadiusM, 0, 0, ma, 0, Body);
                s.orbit.Init();
                s.orbitDriver.updateFromParameters();
            }
        }

        private static double D(ConfigNode n, string key) =>
            double.Parse(n.GetValue(key), NumberStyles.Float, CultureInfo.InvariantCulture);

        private static string R(double v) => v.ToString("R", CultureInfo.InvariantCulture);

        internal static string F(double v) => v.ToString("G4", CultureInfo.InvariantCulture);

        private static double ReadDouble(string name, double fallback, double min, double max)
        {
            string text = Environment.GetEnvironmentVariable(name);
            if (string.IsNullOrEmpty(text)) return fallback;
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && d >= min && d <= max ? d : fallback;
        }
    }

    /// <summary>Re-asserts what stock resets (Sun, Kerbol's SOI, the origin hidden) at each scene and every few seconds.</summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class OriginRootKeeper : MonoBehaviour
    {
        private float next;

        private void Awake()
        {
            DontDestroyOnLoad(gameObject);
            if (OriginRoot.Enabled) GameEvents.onLevelWasLoadedGUIReady.Add(OnScene);
        }

        private void OnDestroy()
        {
            GameEvents.onLevelWasLoadedGUIReady.Remove(OnScene);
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

    /// <summary>Saves the origin layout with the game and applies it on load (a different layout only).</summary>
    [KSPScenario(ScenarioCreationOptions.AddToAllGames, GameScenes.SPACECENTER, GameScenes.FLIGHT, GameScenes.TRACKSTATION, GameScenes.EDITOR)]
    public sealed class OriginLayoutScenario : ScenarioModule
    {
        public override void OnSave(ConfigNode node)
        {
            if (OriginRoot.Body != null) OriginRoot.SaveLayout(node);
        }

        public override void OnLoad(ConfigNode node)
        {
            if (OriginRoot.Body != null) OriginRoot.LoadLayout(node);
        }
    }
}
