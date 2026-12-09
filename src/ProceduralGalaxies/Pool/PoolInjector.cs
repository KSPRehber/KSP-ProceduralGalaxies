using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using KSPAchievements;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.PhysicsFixes;
using UnityEngine;

namespace ProceduralGalaxies.Pool
{
    /// <summary>
    /// Appends the pool slots (<see cref="PoolLayout.Slots"/>) to the stock planetary-system prefab just before
    /// stock spawns it, then fixes them up in <c>OnPSystemReady</c> and parks them (docs/research/01-body-creation.md
    /// §1.1, §2.1, §2.5, §8.1; 00-SUMMARY §8 M1 step 1). Clean-room re-implementation of the behaviour of the
    /// Kopernicus Injector and TemplateLoader (LGPL-3; no code copied).
    ///
    /// Template choices:
    /// <list type="bullet">
    /// <item><b>ProxyStar = clone of the Sun's PSystemBody.</b> It brings the star scaled material,
    /// SunShaderController and coronas M2 needs, and Kopernicus multi-star packs prove Sun-template clones spawn
    /// as ordinary non-root bodies. It cannot become <c>Planetarium.fetch.Sun</c>: the clone gets an OrbitDriver
    /// (the root is the one body without one, 01 §1.2) and the light/flare objects live on PSystemManager, not
    /// on the body. The cloned <c>ScaledSun</c> singleton component is removed so it cannot replace Kerbol's.
    /// Both facts are checked in OnPSystemReady.</item>
    /// <item><b>Planet = clone of Duna</b>: solid surface, an atmosphere with its AFG shell (so atmosphere can be
    /// toggled without building an AFG), no ocean PQS, not the home world, no KSC.</item>
    /// <item><b>Moon = clone of Duna</b> too (9–21 % of moons have air, Ike has no AFG); ocean planets are Laythe clones,
    /// giants Jool clones, the companion star a second Sun clone (layout v2, docs/p3-plan.md decision 1).</item>
    /// <item><b>Two groups</b> (layout v3, docs/double-pool-plan.md §2): group 1 repeats group 0's slots under its own
    /// ProxyStar, on group 0's star orbit around Kerbol but half a turn on (<see cref="PoolLayout.SecondProxyPhaseRad"/>).
    /// Every slot of both groups is parked at OnPSystemReady.</item>
    /// </list>
    /// </summary>
    [KSPAddon(KSPAddon.Startup.PSystemSpawn, true)]
    public sealed class PoolInjector : MonoBehaviour
    {
        /// <summary>Placeholder planet orbit radius around the ProxyStar: far inside its SOI, harmless while parked.</summary>
        private const double PlaceholderPlanetSmaM = 1e10;

        private static readonly string[] OwnAssemblyPrefixes = { "Assembly-CSharp", "UnityEngine" };

        /// <summary>The shared reskinner the swap transaction must use (it holds the per-slot baselines and hidden state).</summary>
        public static BodyReskinner Reskinner { get; } = new BodyReskinner();

        /// <summary>True once the slots were appended to the prefab.</summary>
        public static bool Injected { get; private set; }

        /// <summary>True once every slot has a live body, a baseline and has been parked.</summary>
        public static bool Ready { get; private set; }

        /// <summary>Number of stock bodies before the pool (= flightGlobalsIndex of slot 0), or -1 before Awake.</summary>
        public static int StockBodyCount { get; private set; } = -1;

        public static int ExpectedIndex(SlotDefinition d) => StockBodyCount + d.Slot;

        private static Transform prefabHolder;
        private readonly Stopwatch sinceAwake = new Stopwatch();

        // ----------------------------------------------------------------------------------------------
        // PSystemSpawn: build the prefab clones
        // ----------------------------------------------------------------------------------------------

        private void Awake()
        {
            sinceAwake.Start();
            var sw = Stopwatch.StartNew();
            DontDestroyOnLoad(gameObject);

            foreach (string c in Bootstrap.Conflicts)
            {
                if (c.StartsWith("Kopernicus", StringComparison.Ordinal))
                {
                    Log.Error("Pool: Kopernicus is installed; pool injection skipped.");
                    return;
                }
            }

            PSystemManager mgr = PSystemManager.Instance;
            if (mgr == null || mgr.systemPrefab == null || mgr.systemPrefab.rootBody == null)
            {
                Log.Error("Pool: PSystemManager or its systemPrefab is missing at PSystemSpawn; pool injection skipped.");
                return;
            }

            try
            {
                Inject(mgr);
                mgr.OnPSystemReady.Add(OnPSystemReady);
                GameEvents.onLevelWasLoadedGUIReady.Add(OnLevelReady);
                Injected = true;
                Log.Info("Pool: injected " + PoolLayout.Slots.Count + " slot(s) in " + PoolLayout.GroupCount + " group(s) of " + PoolLayout.SlotsPerGroup +
                         " into the prefab in " + Ms(sw) + " (poolVersion " + PoolLayout.Version + ")");
            }
            catch (Exception e)
            {
                Log.Error("Pool: injection failed; the stock system spawns without the pool. " + e);
            }
        }

        private static void Inject(PSystemManager mgr)
        {
            var sw = Stopwatch.StartNew();
            PSystemBody root = mgr.systemPrefab.rootBody;
            var all = new List<PSystemBody>();
            Flatten(root, all);

            int maxIndex = -1;
            foreach (PSystemBody p in all) maxIndex = Math.Max(maxIndex, p.flightGlobalsIndex);
            StockBodyCount = all.Count;
            if (maxIndex != all.Count - 1)
                Log.Warn("Pool: stock prefab indices are not dense (count " + all.Count + ", max index " + maxIndex + "); pool starts at " + all.Count + ".");
            // Verified in M1 (decompile): PSystemManager.PostSetup sorts localBodies by flightGlobalsIndex, then fills FlightGlobals.Bodies.
            Log.Info("Pool: stock prefab has " + all.Count + " bodies; root '" + Name(root) + "'.");

            PSystemBody home = null, jool = null, duna = null, laythe = null;
            foreach (PSystemBody p in all)
            {
                if (p.celestialBody == null) continue;
                if (p.celestialBody.isHomeWorld) home = p;
                switch (p.celestialBody.bodyName)
                {
                    case "Jool": jool = p; break;
                    case "Duna": duna = p; break;
                    case "Laythe": laythe = p; break;
                }
            }
            if (duna == null) duna = FallbackPlanet(all, root, home);
            if (duna == null) throw new InvalidOperationException("no planet template found in the stock prefab");
            if (laythe == null) { Log.Warn("Pool: Laythe not found; ocean slots are Duna clones without an ocean."); laythe = duna; }
            if (jool == null) { Log.Warn("Pool: Jool not found; giant slots are Duna clones."); jool = duna; }

            // Reference geosphere for scaled-mesh generation (01 §3.2: Jool's mesh, sea level 1000 units).
            MeshFilter joolMesh = jool != null && jool.scaledVersion != null ? jool.scaledVersion.GetComponent<MeshFilter>() : null;
            Reskinner.ReferenceGeosphere = joolMesh != null ? joolMesh.sharedMesh : null;
            if (Reskinner.ReferenceGeosphere == null) Log.Warn("Pool: Jool's scaled mesh not found; scaled meshes fall back to the template's own mesh.");

            // Kerbin's ground material for bodies without one (01 §7.6, quirk 31).
            PhysicMaterial ground = null;
            if (home != null && home.pqsVersion != null)
            {
                var kc = home.pqsVersion.GetComponentInChildren<PQSMod_QuadMeshColliders>(true);
                ground = kc != null ? kc.physicsMaterial : null;
            }
            if (ground == null) Log.Warn("Pool: Kerbin's physics material not found; pool bodies keep their template's.");

            // The guard may have disabled colliders on objects we are about to copy (contract in FarColliderGuard).
            FarColliderGuard.RestoreAll();

            if (prefabHolder == null)
            {
                var holder = new GameObject("PGPoolPrefabs");
                holder.SetActive(false); // nothing under it runs Awake (01 §1.2)
                DontDestroyOnLoad(holder);
                prefabHolder = holder.transform;
            }

            // The moving root (flying plan step 2): a placeholder root, appended after the pool, takes Kerbol and the
            // ProxyStars as children. Null when its stock patches fail: then Kerbol stays the root, as before.
            PSystemBody origin = OriginRoot.Inject(mgr, root, prefabHolder, StockBodyCount + PoolLayout.Slots.Count);
            PSystemBody starParent = origin ?? root;

            var created = new Dictionary<int, PSystemBody>();
            foreach (SlotDefinition def in PoolLayout.Slots)
            {
                var one = Stopwatch.StartNew();
                PSystemBody parent = def.ParentSlot < 0 ? starParent : created[def.ParentSlot];
                PSystemBody template = def.IsStar ? root : def.Role == SlotRole.OceanPlanet ? laythe : def.Role == SlotRole.GiantPlanet ? jool : duna;
                PSystemBody clone = CloneTemplate(template, def);
                ConfigureClone(clone, def, parent, ground);
                parent.children.Add(clone); // appended last: apoapsis order is kept (01 §1.2), indices stay after stock
                created[def.Slot] = clone;
                Log.Info("Pool: prefab " + def.InternalName + " (" + def.Role + ") from '" + Name(template) + "' under '" + Name(parent) +
                         "', index " + clone.flightGlobalsIndex + ", " + Ms(one));
            }
            Log.Info("Pool: prefab build " + Ms(sw));
        }

        private static PSystemBody FallbackPlanet(List<PSystemBody> all, PSystemBody root, PSystemBody home)
        {
            foreach (PSystemBody p in all)
                if (p != root && p != home && p.celestialBody != null && p.pqsVersion != null && p.celestialBody.atmosphere && !p.celestialBody.ocean)
                {
                    Log.Warn("Pool: Duna not found; planet template is '" + Name(p) + "'.");
                    return p;
                }
            return null;
        }

        private static PSystemBody CloneTemplate(PSystemBody template, SlotDefinition def)
        {
            string name = def.InternalName;
            GameObject go = Instantiate(template.gameObject, prefabHolder, true);
            go.name = name;
            PSystemBody pb = go.GetComponent<PSystemBody>();

            // If the prefab tree is also a transform tree, the template's children came along; drop them.
            // M1-VERIFY: whether stock prefab PSystemBody GameObjects are nested (logged count).
            int dropped = 0;
            foreach (PSystemBody nested in go.GetComponentsInChildren<PSystemBody>(true))
            {
                if (nested == pb) continue;
                if (pb.celestialBody != null && pb.celestialBody.transform.IsChildOf(nested.transform)) continue;
                DestroyImmediate(nested.gameObject);
                dropped++;
            }
            if (dropped > 0) Log.Info("Pool: " + name + " dropped " + dropped + " nested template child bod(y/ies).");
            pb.children = new List<PSystemBody>();

            if (pb.celestialBody == null || pb.celestialBody == template.celestialBody)
                throw new InvalidOperationException(name + ": cloned PSystemBody does not own a cloned CelestialBody");

            // Scaled and PQS versions are separate roots in the prefab (01 §1.2) and must be cloned separately.
            if (template.scaledVersion != null)
            {
                pb.scaledVersion = Instantiate(template.scaledVersion, prefabHolder, true);
                pb.scaledVersion.name = name;
            }
            if (template.pqsVersion != null)
            {
                pb.pqsVersion = Instantiate(template.pqsVersion, prefabHolder, true);
                string templateName = template.celestialBody.bodyName;
                foreach (PQS p in pb.pqsVersion.GetComponentsInChildren<PQS>(true))
                {
                    // Stock finds terrain-detail presets by this name; SlotTerrainPreset maps the new name back.
                    string original = p.name.Replace("(Clone)", "");
                    p.name = original.Replace(templateName, name);
                    if (p.name != original) StockFixes.SlotTerrainPreset.TemplateByPqsName[p.name] = original;
                }
                pb.pqsVersion.name = name;
                pb.pqsVersion.gameObject.name = name;
            }
            else
            {
                pb.pqsVersion = null;
            }
            return pb;
        }

        private static void ConfigureClone(PSystemBody pb, SlotDefinition def, PSystemBody parent, PhysicMaterial ground)
        {
            CelestialBody cb = pb.celestialBody;
            string name = def.InternalName;

            // Frozen internal names (C3): bodyName, GameObject name, transform name. Display name is separate.
            cb.bodyName = name;
            cb.gameObject.name = name;
            cb.transform.name = name;
            cb.bodyDisplayName = name + "^N";
            cb.bodyAdjectiveDisplayName = name + "^N";
            cb.bodyDescription = string.Empty;
            cb.isHomeWorld = false;
            cb.isCometPerturber = false; // M1: keep the slots out of comet logic
            cb.orbitingBodies = new List<CelestialBody>();
            cb.pqsController = pb.pqsVersion;
            pb.planetariumCameraInitial = false;
            pb.flightGlobalsIndex = StockBodyCount + def.Slot;

            // Per-slot science params; Kopernicus builds a fresh progress tree for every template body.
            // M1-VERIFY: CelestialBodySubtree made on the prefab clone is remapped to the live body on spawn (checked in OnPSystemReady).
            cb.scienceValues = CopyScience(cb.scienceValues);
            cb.progressTree = new CelestialBodySubtree(cb);

            if (def.IsStar)
            {
                cb.isStar = true;
                if (def.Role == SlotRole.ProxyStar)
                {
                    // Through the one ProxyStar SOI rule (the galactic centre's exception, DS11); no system is assigned yet.
                    double soi = PoolLayout.ProxySphereOfInfluenceFor(null);
                    cb.sphereOfInfluence = soi;
                    cb.hillSphere = soi;
                }
                if (pb.scaledVersion != null)
                {
                    // Verified in M1: Planetarium.fetch.Sun stays Kerbol whether the ProxyStar slot is shown or hidden.
                    // ScaledSun is a singleton set in Awake; a second one could replace Kerbol's (M2 adds star lighting).
                    foreach (ScaledSun ss in pb.scaledVersion.GetComponentsInChildren<ScaledSun>(true))
                        DestroyImmediate(ss);
                }
            }
            else
            {
                cb.isStar = false;
            }

            // Orbit: Sun clone has no driver; add one like a from-scratch body (01 §2.2 step 4).
            if (pb.orbitDriver == null)
            {
                pb.orbitDriver = cb.gameObject.AddComponent<OrbitDriver>();
                pb.orbitRenderer = cb.gameObject.AddComponent<OrbitRenderer>();
                pb.orbitRenderer.orbitColor = new Color(1f, 0.85f, 0.4f, 1f);
                pb.orbitRenderer.nodeColor = new Color(1f, 0.85f, 0.4f, 1f);
            }
            pb.orbitDriver.updateMode = OrbitDriver.UpdateMode.UPDATE;
            pb.orbitDriver.celestialBody = cb;
            cb.orbitDriver = pb.orbitDriver;

            // Placeholder orbits, one per slot of a group so no two parked slots under one star share a position (they are
            // hidden right after spawn). By position in the group: group 0's are v2's, and group 1's mirror them under its
            // own star. The ProxyStars share one circular orbit around Kerbol, each group at its own mean anomaly.
            bool proxyStar = def.Role == SlotRole.ProxyStar;
            double sma = proxyStar ? PoolLayout.ProxyDistanceM : PlaceholderPlanetSmaM * (1 + 0.1 * (def.GroupSlot - 1));
            double meanAnomaly = proxyStar ? PoolLayout.ProxyPhaseRad(def.Group) : 0;
            CelestialBody parentCb = parent.celestialBody;
            var orbit = new Orbit(0, 0, sma, 0, 0, meanAnomaly, 0, parentCb);
            pb.orbitDriver.orbit = orbit;
            // Verified in M1: the live PGSlot01 orbits the live PGSlot00 (stock SpawnBody re-points the prefab orbit's referenceBody).
            pb.orbitDriver.referenceBody = parentCb;

            // Ground material (quirk 31): only where the template has none.
            if (pb.pqsVersion != null && ground != null)
                foreach (PQSMod_QuadMeshColliders qmc in pb.pqsVersion.GetComponentsInChildren<PQSMod_QuadMeshColliders>(true))
                    if (qmc.physicsMaterial == null) qmc.physicsMaterial = ground;

            StripStrays(pb.gameObject, name);
            if (pb.scaledVersion != null) StripStrays(pb.scaledVersion, name);
            if (pb.pqsVersion != null)
            {
                StripStrays(pb.pqsVersion.gameObject, name);
                StripAnomalies(pb.pqsVersion.gameObject, name);
                InstallTerrain(pb.pqsVersion, name);
            }
        }

        /// <summary>
        /// Mod types of the template's root sphere that stay on: activation and fades, colliders, shader UVs and globals,
        /// ocean coast detail and Breaking Ground surface features (research 15 §3.4, §10). Every other height or colour
        /// mod is switched off (never destroyed) and <see cref="PGTerrainMod"/> draws the terrain.
        /// </summary>
        private static readonly HashSet<string> KeptModTypes = new HashSet<string>
        {
            nameof(PQSMod_CelestialBodyTransform), nameof(PQSMod_QuadMeshColliders), nameof(PQSMod_UVPlanetRelativePosition),
            nameof(PQSMod_MaterialSetDirection), nameof(PQSMod_AerialPerspectiveMaterial), nameof(PQSMod_AltitudeUV),
            nameof(PQSMod_QuadEnhanceCoast), nameof(PQSROCControl), nameof(PQSMod_RemoveQuadMap), nameof(PGTerrainMod),
            nameof(PGScatterMod), nameof(PGPebbleMod), nameof(PGRockMod), nameof(PGGlowMod),
        };

        private static void InstallTerrain(PQS pqs, string name)
        {
            var off = new List<string>();
            foreach (PQSMod mod in pqs.GetComponentsInChildren<PQSMod>(true))
            {
                if (mod == null || OwnerSphere(mod) != pqs || KeptModTypes.Contains(mod.GetType().Name)) continue;
                if (mod.modEnabled) off.Add(mod.GetType().Name.Replace("PQSMod_", ""));
                mod.modEnabled = false;
            }
            var go = new GameObject("PGTerrain");
            go.layer = pqs.gameObject.layer;
            go.transform.parent = pqs.transform;
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            var terrain = go.AddComponent<PGTerrainMod>();
            terrain.sphere = pqs;
            terrain.order = PGTerrainMod.ModOrder;
            terrain.modEnabled = true;
            // Rocks (P5 step 8): our own scatter, driven by the same field; the template's LandControl stays off.
            var sgo = new GameObject("PGScatter");
            sgo.layer = pqs.gameObject.layer;
            sgo.transform.parent = pqs.transform;
            sgo.transform.localPosition = Vector3.zero;
            sgo.transform.localRotation = Quaternion.identity;
            var scatter = sgo.AddComponent<PGScatterMod>();
            scatter.sphere = pqs;
            scatter.order = PGScatterMod.ModOrder;
            scatter.modEnabled = true;
            // Near scatter (looks B5 step 6): small stones around the camera, from the same field.
            var pgo = new GameObject("PGPebbles");
            pgo.layer = pqs.gameObject.layer;
            pgo.transform.parent = pqs.transform;
            pgo.transform.localPosition = Vector3.zero;
            pgo.transform.localRotation = Quaternion.identity;
            var pebbles = pgo.AddComponent<PGPebbleMod>();
            pebbles.sphere = pqs;
            pebbles.order = PGPebbleMod.ModOrder;
            pebbles.modEnabled = true;
            // Rock fields (looks B5 step 7): cobbles to boulders in clustered fields, from the same field.
            var rgo = new GameObject("PGRocks");
            rgo.layer = pqs.gameObject.layer;
            rgo.transform.parent = pqs.transform;
            rgo.transform.localPosition = Vector3.zero;
            rgo.transform.localRotation = Quaternion.identity;
            var rocks = rgo.AddComponent<PGRockMod>();
            rocks.sphere = pqs;
            rocks.order = PGRockMod.ModOrder;
            rocks.modEnabled = true;
            // Lava glow close up (P5 step 9): an overlay material on the quads of lava worlds.
            var ggo = new GameObject("PGGlow");
            ggo.layer = pqs.gameObject.layer;
            ggo.transform.parent = pqs.transform;
            ggo.transform.localPosition = Vector3.zero;
            ggo.transform.localRotation = Quaternion.identity;
            var glow = ggo.AddComponent<PGGlowMod>();
            glow.sphere = pqs;
            glow.order = PGGlowMod.ModOrder;
            glow.modEnabled = true;
            Log.Info("Pool: " + name + " terrain mod installed; template mods off: " + string.Join(", ", off.ToArray()));
        }

        /// <summary>The sphere a mod belongs to: the nearest PQS above it (an ocean's mods belong to the ocean).</summary>
        private static PQS OwnerSphere(PQSMod mod)
        {
            for (Transform t = mod.transform; t != null; t = t.parent)
            {
                PQS q = t.GetComponent<PQS>();
                if (q != null) return q;
            }
            return null;
        }

        /// <summary>
        /// Removes the template's surface anomalies and decals (Duna has five, Laythe two; research 15 §10), which would
        /// otherwise sit on every generated planet, and switches off map-driven ocean cut-outs: Laythe's ocean removes its
        /// quads wherever Laythe has land, which would cut Laythe-shaped holes into a generated sea.
        /// </summary>
        private static void StripAnomalies(GameObject root, string name)
        {
            int n = 0;
            foreach (PQSCity city in root.GetComponentsInChildren<PQSCity>(true))
                if (city != null) { DestroyImmediate(city.gameObject); n++; }
            foreach (PQSCity2 city in root.GetComponentsInChildren<PQSCity2>(true))
                if (city != null) { DestroyImmediate(city.gameObject); n++; }
            foreach (PQSMod_MapDecal decal in root.GetComponentsInChildren<PQSMod_MapDecal>(true))
                if (decal != null) { DestroyImmediate(decal); n++; }
            foreach (PQSMod_MapDecalTangent decal in root.GetComponentsInChildren<PQSMod_MapDecalTangent>(true))
                if (decal != null) { DestroyImmediate(decal); n++; }
            int cut = 0;
            foreach (PQSMod_RemoveQuadMap rq in root.GetComponentsInChildren<PQSMod_RemoveQuadMap>(true))
                if (rq != null && rq.modEnabled) { rq.modEnabled = false; cut++; }
            if (n > 0 || cut > 0) Log.Info("Pool: " + name + " removed " + n + " anomaly/decal object(s), disabled " + cut + " ocean cut-out map(s).");
        }

        /// <summary>KittopiaTech RemoveStrays behaviour: no facilities, cameras or other mods' components on the clone.</summary>
        private static void StripStrays(GameObject root, string name)
        {
            int n = 0;
            foreach (SpaceCenter sc in root.GetComponentsInChildren<SpaceCenter>(true)) { DestroyImmediate(sc); n++; }
            foreach (PQSCity city in root.GetComponentsInChildren<PQSCity>(true))
                if (city != null && city.name == "KSC") { DestroyImmediate(city.gameObject); n++; }
            foreach (Camera cam in root.GetComponentsInChildren<Camera>(true))
                if (cam != null && cam.gameObject != root) { DestroyImmediate(cam.gameObject); n++; }
            foreach (MonoBehaviour mb in root.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb == null) continue;
                string asm = mb.GetType().Assembly.GetName().Name;
                bool own = false;
                foreach (string p in OwnAssemblyPrefixes) own |= asm.StartsWith(p, StringComparison.Ordinal);
                if (!own) { DestroyImmediate(mb); n++; }
            }
            if (n > 0) Log.Info("Pool: " + name + " stripped " + n + " stray object(s)/component(s) from '" + root.name + "'.");
        }

        private static CelestialBodyScienceParams CopyScience(CelestialBodyScienceParams src)
        {
            var c = new CelestialBodyScienceParams();
            if (src == null) return c;
            c.LandedDataValue = src.LandedDataValue;
            c.SplashedDataValue = src.SplashedDataValue;
            c.FlyingLowDataValue = src.FlyingLowDataValue;
            c.FlyingHighDataValue = src.FlyingHighDataValue;
            c.InSpaceLowDataValue = src.InSpaceLowDataValue;
            c.InSpaceHighDataValue = src.InSpaceHighDataValue;
            c.RecoveryValue = src.RecoveryValue;
            c.flyingAltitudeThreshold = src.flyingAltitudeThreshold;
            c.spaceAltitudeThreshold = src.spaceAltitudeThreshold;
            return c;
        }

        // ----------------------------------------------------------------------------------------------
        // OnPSystemReady: live fix-ups, then park
        // ----------------------------------------------------------------------------------------------

        private void OnPSystemReady()
        {
            var sw = Stopwatch.StartNew();
            Log.Info("Pool: OnPSystemReady " + sinceAwake.Elapsed.TotalMilliseconds.ToString("F0", CultureInfo.InvariantCulture) + " ms after PSystemSpawn Awake");
            try
            {
                FixUp();
            }
            catch (Exception e)
            {
                Log.Error("Pool: OnPSystemReady fix-ups failed; the pool is unusable this session. " + e);
            }
            Log.Info("Pool: OnPSystemReady done in " + Ms(sw) + ", ready=" + Ready);
        }

        private static void FixUp()
        {
            var step = Stopwatch.StartNew();
            List<CelestialBody> bodies = FlightGlobals.Bodies;
            if (bodies == null || bodies.Count == 0) throw new InvalidOperationException("FlightGlobals.Bodies is empty at OnPSystemReady");

            // 1. Find live bodies by frozen name.
            foreach (PoolSlot slot in PoolRegistry.Slots)
            {
                string n = slot.Definition.InternalName;
                CelestialBody found = null;
                foreach (CelestialBody b in bodies)
                    if (b != null && b.bodyName == n) { found = b; break; }
                if (found == null) { Log.Error("Pool: live body " + n + " not found."); continue; }
                if (found.transform.name != n || found.gameObject.name != n)
                    Log.Warn("Pool: " + n + " transform/GameObject name is '" + found.transform.name + "'/'" + found.gameObject.name + "'.");
                slot.Body = found;
            }
            Log.Info("Pool: fixup find bodies " + Ms(step)); step.Restart();

            // 2. Indices: FlightGlobals.Bodies order is the save's REF order (Kopernicus renumbers the same way).
            int renumbered = 0;
            for (int i = 0; i < bodies.Count; i++)
                if (bodies[i].flightGlobalsIndex != i) { Log.Warn("Pool: renumber " + bodies[i].bodyName + " " + bodies[i].flightGlobalsIndex + " -> " + i); bodies[i].flightGlobalsIndex = i; renumbered++; }
            bool indicesOk = true;
            foreach (PoolSlot slot in PoolRegistry.Slots)
            {
                if (slot.Body == null) { indicesOk = false; continue; }
                int expected = ExpectedIndex(slot.Definition);
                if (slot.Body.flightGlobalsIndex != expected)
                {
                    indicesOk = false;
                    Log.Error("Pool: " + slot.Definition.InternalName + " has index " + slot.Body.flightGlobalsIndex + ", layout expects " + expected +
                              ". Saves made with this layout are unsafe (poolVersion " + PoolLayout.Version + ").");
                }
            }
            Log.Info("Pool: fixup indices (" + bodies.Count + " bodies, " + renumbered + " renumbered, ok=" + indicesOk + ") " + Ms(step)); step.Restart();

            // 3. The root stays the Sun; ScaledSun stays Kerbol's.
            CelestialBody root = bodies[0];
            if (Planetarium.fetch != null)
            {
                if (Planetarium.fetch.Sun == null || PoolRegistry.IsPoolBody(Planetarium.fetch.Sun))
                {
                    Log.Error("Pool: Planetarium.fetch.Sun is '" + (Planetarium.fetch.Sun != null ? Planetarium.fetch.Sun.bodyName : "null") + "'; reset to " + root.bodyName + ".");
                    Planetarium.fetch.Sun = root;
                }
            }
            OriginRoot.AfterSpawn(root);
            CheckScaledSun(root);
            if (Sun.Instance != null && Sun.Instance.sun != null && PoolRegistry.IsPoolBody(Sun.Instance.sun))
                Log.Error("Pool: Sun.Instance.sun is a pool body.");

            // 4. Per-slot fix-ups.
            foreach (PoolSlot slot in PoolRegistry.Slots)
            {
                CelestialBody b = slot.Body;
                if (b == null) continue;
                FixSlot(slot, root);
            }
            Log.Info("Pool: fixup per-slot " + Ms(step)); step.Restart();

            // 5. Baselines (from the spawned template values), then park children first.
            foreach (PoolSlot slot in PoolRegistry.Slots)
                if (slot.Body != null) Reskinner.CaptureBaseline(slot);
            Log.Info("Pool: fixup baselines " + Ms(step)); step.Restart();

            if (!PoolRegistry.IsReady || !indicesOk)
            {
                Log.Error("Pool: not ready; slots are left as spawned and must not be used.");
                return;
            }

            for (int i = PoolRegistry.Slots.Count - 1; i >= 0; i--)
            {
                PoolSlot slot = PoolRegistry.Slots[i];
                if (!Reskinner.IsHidden(slot)) Reskinner.Park(slot);
            }
            BodyReskinner.RecomputeMapLimits();
            Log.Info("Pool: fixup park " + Ms(step));
            Ready = true;
        }

        private static void FixSlot(PoolSlot slot, CelestialBody root)
        {
            CelestialBody b = slot.Body;
            SlotDefinition def = slot.Definition;
            string n = def.InternalName;

            // Orbit parent as laid out (the ProxyStars orbit the moving root when it exists).
            CelestialBody parent = def.ParentSlot < 0 ? (OriginRoot.Body ?? root) : PoolRegistry.Get(def.ParentSlot)?.Body;
            if (b.orbitDriver == null || b.orbit == null)
            {
                Log.Error("Pool: " + n + " has no orbit after spawn.");
            }
            else
            {
                if (b.orbit.referenceBody != parent || b.orbitDriver.referenceBody != parent)
                {
                    Log.Warn("Pool: " + n + " orbits '" + (b.orbit.referenceBody != null ? b.orbit.referenceBody.bodyName : "null") + "', expected '" +
                             (parent != null ? parent.bodyName : "null") + "'; fixed.");
                    b.orbit.referenceBody = parent;
                    b.orbitDriver.referenceBody = parent;
                }
                // With the moving root every star is laid out at its real place (OriginRoot), not on one shared ring.
                bool laterStar = def.Role == SlotRole.ProxyStar && def.Group > 0 && OriginRoot.Body == null;
                if (laterStar) KeepOnFirstStarOrbit(slot);
                b.orbit.Init();
                b.orbit.UpdateFromUT(Planetarium.GetUniversalTime());
                if (laterStar) LogStarSeparation(slot);
            }
            if (parent != null && parent.orbitingBodies != null && !parent.orbitingBodies.Contains(b))
            {
                Log.Warn("Pool: " + n + " was not in " + parent.bodyName + ".orbitingBodies; added.");
                parent.orbitingBodies.Add(b);
            }

            // Jool clones: stock swaps the material by graphics setting in Awake (that already ran) and again whenever the
            // settings change, which would drop generated textures (research 16 §4). The chosen material stays.
            if (def.Role == SlotRole.GiantPlanet && b.scaledBody != null)
                foreach (MaterialBasedOnGraphicsSetting m in b.scaledBody.GetComponentsInChildren<MaterialBasedOnGraphicsSetting>(true))
                {
                    ScaledLooks.RegisterGiantMaterials(def.Slot, m);
                    Destroy(m);
                    Log.Info("Pool: " + n + " removed MaterialBasedOnGraphicsSetting after spawn.");
                }

            // Explicit SOI/Hill (stock may have computed its own from mass).
            if (def.Role == SlotRole.ProxyStar)
            {
                double soi = PoolLayout.ProxySphereOfInfluenceFor(slot.CurrentId); // the centre's exception (DS11); none assigned at spawn
                b.sphereOfInfluence = soi;
                b.hillSphere = soi;
                if (!b.isStar) Log.Warn("Pool: " + n + " lost isStar during spawn.");
            }
            else if (b.orbit != null && parent != null)
            {
                double a = b.orbit.semiMajorAxis;
                b.sphereOfInfluence = a * Math.Pow(b.Mass / parent.Mass, 0.4);
                b.hillSphere = a * (1 - b.orbit.eccentricity) * Math.Pow(b.Mass / (3 * (parent.Mass + b.Mass)), 1.0 / 3.0);
            }

            // Progress tree and science must be this body's own.
            if (b.progressTree == null || b.progressTree.Body != b)
            {
                Log.Warn("Pool: " + n + " progressTree " + (b.progressTree == null ? "missing" : "points at " + b.progressTree.Body?.bodyName) + "; rebuilt.");
                b.progressTree = new CelestialBodySubtree(b);
            }
            if (b.scienceValues == null) b.scienceValues = new CelestialBodyScienceParams();
            foreach (CelestialBody other in FlightGlobals.Bodies)
                if (other != b && ReferenceEquals(other.scienceValues, b.scienceValues))
                {
                    Log.Warn("Pool: " + n + " shared scienceValues with " + other.bodyName + "; copied.");
                    b.scienceValues = CopyScience(b.scienceValues);
                    break;
                }

            // Physics material on the live PQS (quirk 31).
            if (b.pqsController != null)
            {
                int missing = 0;
                foreach (PQSMod_QuadMeshColliders q in b.pqsController.GetComponentsInChildren<PQSMod_QuadMeshColliders>(true))
                    if (q.physicsMaterial == null) missing++;
                if (missing > 0) Log.Warn("Pool: " + n + " has " + missing + " collider mod(s) without a physics material after spawn.");
            }

            // Map wiring: MapObject and the orbit-renderer cache entry (01 §3.1 steps 7-8).
            if (b.MapObject == null && b.scaledBody != null)
            {
                ScaledMovement sm = b.scaledBody.GetComponent<ScaledMovement>();
                if (sm != null)
                {
                    sm.tgtRef = b.transform;
                    sm.celestialBody = b;
                    sm.orbit = b.orbit;
                    b.MapObject = sm;
                    Log.Warn("Pool: " + n + " had no MapObject; wired its ScaledMovement.");
                }
                else Log.Error("Pool: " + n + " has no ScaledMovement on its scaled body.");
            }
            if (!PSystemManager.OrbitRendererDataCache.ContainsKey(b))
            {
                // OrbitRendererBase field defaults; a zeroed entry draws nothing (zoom range 0-0). The re-skin sets colours.
                PSystemManager.OrbitRendererDataCache[b] = new OrbitRendererData(b)
                {
                    orbitColor = (Color.grey * 0.5f).A(1f),
                    lowerCamVsSmaRatio = 0.03f,
                    upperCamVsSmaRatio = 25f,
                };
                Log.Info("Pool: " + n + " had no OrbitRendererDataCache entry; added a default one.");
            }

            try { b.CBUpdate(); }
            catch (Exception e) { Log.Error("Pool: CBUpdate on " + n + " threw at spawn: " + e); }

            Log.Info("Pool: live " + n + " index=" + b.flightGlobalsIndex + " ref=" + (b.referenceBody != null ? b.referenceBody.bodyName : "null") +
                     " isStar=" + b.isStar + " R=" + b.Radius + " SOI=" + b.sphereOfInfluence + " pqs=" + (b.pqsController != null) +
                     " afg=" + (b.afg != null) + " mapObject=" + (b.MapObject != null));
        }

        /// <summary>
        /// A later group's ProxyStar must be on group 0's star orbit, <see cref="PoolLayout.ProxyPhaseRad"/> further along it,
        /// so the two stars keep their distance for ever. Group 0's star is the reference and is never changed here: vessels
        /// around it in existing saves depend on where it is. Runs after group 0's star was fixed up (slot order).
        /// M1-VERIFY: stock's spawn keeps the prefab orbit's mean anomaly at epoch (this logs a warning if it did not).
        /// </summary>
        private static void KeepOnFirstStarOrbit(PoolSlot slot)
        {
            SlotDefinition def = slot.Definition;
            Orbit o = slot.Body.orbit;
            Orbit first = PoolRegistry.ProxyOf(0)?.Body?.orbit;
            if (first == null)
            {
                Log.Error("Pool: " + def.InternalName + ": group 0's ProxyStar has no orbit; group " + def.Group + "'s star left as spawned.");
                return;
            }
            double want = first.meanAnomalyAtEpoch + PoolLayout.ProxyPhaseRad(def.Group) - PoolLayout.ProxyPhaseRad(0);
            want -= 2 * Math.PI * Math.Floor(want / (2 * Math.PI));
            double phaseError = Math.Abs(Math.IEEERemainder(o.meanAnomalyAtEpoch - want, 2 * Math.PI));
            bool same = Math.Abs(o.semiMajorAxis - first.semiMajorAxis) <= 1e-9 * first.semiMajorAxis &&
                        Math.Abs(o.eccentricity - first.eccentricity) <= 1e-12 && Math.Abs(o.inclination - first.inclination) <= 1e-9 &&
                        Math.Abs(o.LAN - first.LAN) <= 1e-9 && Math.Abs(o.argumentOfPeriapsis - first.argumentOfPeriapsis) <= 1e-9 &&
                        o.epoch == first.epoch && phaseError <= 1e-9;
            if (same) return;
            Log.Warn("Pool: " + def.InternalName + " spawned at sma " + o.semiMajorAxis.ToString("G6", CultureInfo.InvariantCulture) + " m, mean anomaly " +
                     o.meanAnomalyAtEpoch.ToString("F6", CultureInfo.InvariantCulture) + " rad, epoch " + o.epoch.ToString("G6", CultureInfo.InvariantCulture) +
                     "; put back on " + PoolRegistry.ProxyOf(0).Definition.InternalName + "'s orbit at mean anomaly " + want.ToString("F6", CultureInfo.InvariantCulture) + " rad.");
            o.SetOrbit(first.inclination, first.eccentricity, first.semiMajorAxis, first.LAN, first.argumentOfPeriapsis, want, first.epoch, o.referenceBody);
        }

        /// <summary>The distance between a later group's ProxyStar and group 0's, now (2 × the distance when opposite).</summary>
        private static void LogStarSeparation(PoolSlot slot)
        {
            Orbit first = PoolRegistry.ProxyOf(0)?.Body?.orbit;
            if (first == null) return;
            double ut = Planetarium.GetUniversalTime();
            double apart = (slot.Body.orbit.getRelativePositionAtUT(ut) - first.getRelativePositionAtUT(ut)).magnitude;
            double want = 2 * PoolLayout.ProxyDistanceM * Math.Sin(0.5 * Math.Abs(PoolLayout.ProxyPhaseRad(slot.Definition.Group) - PoolLayout.ProxyPhaseRad(0)));
            string text = "Pool: " + slot.Definition.InternalName + " is " + apart.ToString("G6", CultureInfo.InvariantCulture) + " m from " +
                          PoolRegistry.ProxyOf(0).Definition.InternalName + " (expected " + want.ToString("G6", CultureInfo.InvariantCulture) + " m)";
            if (Math.Abs(apart - want) > 1.0) Log.Warn(text + "; the stars are not where the layout puts them.");
            else Log.Info(text + ".");
        }

        private static void CheckScaledSun(CelestialBody root)
        {
            ScaledSun ss = ScaledSun.Instance;
            if (ss != null && root.scaledBody != null && ss.gameObject == root.scaledBody) return;
            Log.Warn("Pool: ScaledSun.Instance is " + (ss != null ? "'" + ss.gameObject.name + "'" : "null") + ", not the root's scaled body.");
            if (root.scaledBody == null) return;
            ScaledSun rootSs = root.scaledBody.GetComponent<ScaledSun>();
            if (rootSs == null) return;
            // M1-VERIFY: ScaledSun.Instance has a private setter; set through its exact backing field.
            FieldInfo f = typeof(ScaledSun).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
            if (f == null) { Log.Error("Pool: ScaledSun.<Instance>k__BackingField not found; cannot restore."); return; }
            f.SetValue(null, rootSs);
            Log.Warn("Pool: ScaledSun.Instance restored to " + root.bodyName + ".");
        }

        // ----------------------------------------------------------------------------------------------
        // Per scene
        // ----------------------------------------------------------------------------------------------

        private void OnLevelReady(GameScenes scene)
        {
            if (!Ready) return;
            var sw = Stopwatch.StartNew();
            try
            {
                Reskinner.EnforceParkedHidden();
                foreach (PoolSlot slot in PoolRegistry.Slots)
                {
                    int expected = ExpectedIndex(slot.Definition);
                    if (slot.Body == null || slot.Body.flightGlobalsIndex != expected || FlightGlobals.Bodies.IndexOf(slot.Body) != expected)
                        Log.Error("Pool: " + slot.Definition.InternalName + " index changed in " + scene + " (expected " + expected + ").");
                }
                BodyReskinner.RecomputeMapLimits();
                // P4 step 4: each vessel in one place (the flight state or one parked system).
                Persistence.VesselLedger.Check(scene.ToString());
            }
            catch (Exception e)
            {
                Log.Error("Pool: scene check failed in " + scene + ": " + e);
            }
            Log.Info("Pool: scene " + scene + " check " + Ms(sw));
        }

        private void OnDestroy()
        {
            PSystemManager.Instance?.OnPSystemReady.Remove(OnPSystemReady);
            GameEvents.onLevelWasLoadedGUIReady.Remove(OnLevelReady);
        }

        // ----------------------------------------------------------------------------------------------

        private static void Flatten(PSystemBody b, List<PSystemBody> into)
        {
            if (b == null) return;
            into.Add(b);
            if (b.children != null) foreach (PSystemBody c in b.children) Flatten(c, into);
        }

        private static string Name(PSystemBody p) => p.celestialBody != null ? p.celestialBody.bodyName : p.name;

        private static string Ms(Stopwatch sw) => sw.Elapsed.TotalMilliseconds.ToString("F1", CultureInfo.InvariantCulture) + " ms";
    }
}
