using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Terrain;
using ProceduralGalaxies.PhysicsFixes;
using UnityEngine;

namespace ProceduralGalaxies.Pool
{
    /// <summary>
    /// Re-skins and parks pool slots on live CelestialBodies (docs/research/01-body-creation.md §3.2, §5;
    /// 00-SUMMARY §3 "Body pool" order; 07-mapview-ui.md §1.4, §7.2). Main thread only.
    ///
    /// Apply order (00-SUMMARY feasibility table, 01 §5.1):
    ///  1 guard (quiet point)            2 radius + gravity (Radius first, every conversion uses it)
    ///  3 rotation                       4 derived thresholds (warp, science, inverse rotation, PQS fade, AFG)
    ///  5 atmosphere                     6 orbit (SetOrbit/Init/UpdateFromUT, orbitingBodies)
    ///  7 CBUpdate                       8 explicit SOI/Hill (after CBUpdate so nothing overwrites them)
    ///  9 unpark (activate, lists, targets, Planetarium.Orbits)
    /// 10 PQS parameter + RebuildSphere  11 scaled mesh at the new radius
    /// 12 display name                   13 map caches (OrbitRendererDataCache, renderer, targets order, maxDistance)
    /// 14 final CBUpdate, warp-limit reset, FarColliderGuard.Rebuild
    ///
    /// Every write is relative to a per-slot baseline captured once from the template clone in OnPSystemReady,
    /// so applying twice (or A then B then A) gives the same result as applying once.
    /// </summary>
    public sealed class BodyReskinner : IBodyReskinner
    {
        /// <summary>Jool's scaled-space radius: stock scaled meshes have sea level at 1000 units for this body radius (Kopernicus R_JOOL convention).</summary>
        private const double ReferenceRadiusM = 6_000_000.0;
        private const float ReferenceMeshRadius = 1000f;
        /// <summary>Below this radius scaled meshes go black (critique C4; Kopernicus SCALED_MESH_RESCALE_RADIUS).</summary>
        private const double MinScaledRadiusM = 600.0;
        private const float ScaledSpaceFactor = 6000f;
        private const double GasConstant = 8.314462618;

        private static readonly FieldInfo OrbitRendererDataNodeColor =
            typeof(OrbitRendererData).GetField("nodeColor", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private readonly Dictionary<int, SlotState> states = new Dictionary<int, SlotState>();

        /// <summary>
        /// When false (default) Apply and Park refuse a slot that a Vessel in the scene orbits or sits on
        /// (research 01 §5.2: never re-skin anyone's mainBody). The load path that re-applies a recorded
        /// system before vessels are re-created (00-SUMMARY quirk 34) may set it, and then owns re-initialising
        /// those vessels' orbits.
        /// </summary>
        public bool AllowWithVessels { get; set; }

        /// <summary>The scaled-space reference geosphere (Jool's mesh), captured by the injector from the prefab.</summary>
        internal Mesh ReferenceGeosphere { get; set; }

        /// <summary>Whether the slot is currently hidden (independent of PoolSlot.CurrentId: a fresh slot is unassigned but not yet hidden).</summary>
        public bool IsHidden(PoolSlot slot) => slot != null && State(slot).Hidden;

        // ------------------------------------------------------------------------------------------------
        // Baseline
        // ------------------------------------------------------------------------------------------------

        /// <summary>Records the template values every later write is scaled from. Called once by the injector per slot.</summary>
        internal void CaptureBaseline(PoolSlot slot)
        {
            CelestialBody b = slot.Body;
            var s = State(slot);
            s.TemplateRadius = b.Radius;
            s.MinOrbitalDistance = b.minOrbitalDistance;
            s.TemplateHasAtmosphere = b.atmosphere;
            if (b.scaledBody != null)
            {
                s.ScaledLocalScale = b.scaledBody.transform.localScale;
                var mf = b.scaledBody.GetComponent<MeshFilter>();
                s.TemplateScaledMesh = mf != null ? mf.sharedMesh : null;
                var col = b.scaledBody.GetComponent<SphereCollider>();
                s.ScaledColliderRadius = col != null ? col.radius : ReferenceMeshRadius;
            }

            AtmosphereFromGround afg = b.afg != null ? b.afg : (b.scaledBody != null ? b.scaledBody.GetComponentInChildren<AtmosphereFromGround>(true) : null);
            s.Afg = afg;
            if (afg != null)
            {
                s.AfgInner = afg.innerRadius;
                s.AfgOuter = afg.outerRadius;
            }

            PQS pqs = b.pqsController;
            if (pqs != null)
            {
                s.PqsRadius = pqs.radius;
                var cbt = pqs.GetComponentInChildren<PQSMod_CelestialBodyTransform>(true);
                s.Cbt = cbt;
                if (cbt != null)
                {
                    s.CbtDeactivate = cbt.deactivateAltitude;
                    s.CbtHqDeactivate = cbt.highQualityShaderDeactivateAltitude;
                    if (cbt.planetFade != null)
                    {
                        s.FadeStart = cbt.planetFade.fadeStart;
                        s.FadeEnd = cbt.planetFade.fadeEnd;
                        s.FadeHqStart = cbt.planetFade.highQualityShaderFadeStart;
                        s.FadeHqEnd = cbt.planetFade.highQualityShaderFadeEnd;
                    }
                }

                s.HeightMaps = pqs.GetComponentsInChildren<PQSMod_VertexHeightMap>(true);
                s.HeightMapDeformity = new double[s.HeightMaps.Length];
                for (int i = 0; i < s.HeightMaps.Length; i++) s.HeightMapDeformity[i] = s.HeightMaps[i].heightMapDeformity;
                s.Simplex = pqs.GetComponentInChildren<PQSMod_VertexSimplexHeight>(true);
                s.Noise = pqs.GetComponentInChildren<PQSMod_VertexHeightNoise>(true);
                if (s.Simplex != null) s.TemplateSeed = s.Simplex.seed;
                else if (s.Noise != null) s.TemplateSeed = s.Noise.seed;
            }

            OrbitRendererBase r = b.orbitDriver != null ? b.orbitDriver.Renderer : null;
            if (r == null && b.orbitDriver != null) r = b.orbitDriver.GetComponent<OrbitRendererBase>();
            s.Renderer = r;
            if (r != null)
            {
                s.DrawMode = r.drawMode;
                s.DrawIcons = r.drawIcons;
                s.OrbitColor = r.orbitColor;
                s.NodeColor = r.nodeColor;
                s.LowerRatio = r.lowerCamVsSmaRatio;
                s.UpperRatio = r.upperCamVsSmaRatio;
            }
            else
            {
                // M1-VERIFY: OrbitDriver.Renderer is assigned by stock at spawn (it is null in the prefab). M1: it was still null
                // at startup for both slots ("no orbit renderer at baseline") but present in later scenes.
                Log.Warn("Pool: " + Name(slot) + " has no orbit renderer at baseline; map orbit refresh will be skipped.");
            }

            Log.Info("Pool: baseline " + Name(slot) + " R=" + F(s.TemplateRadius) + " pqsR=" + F(s.PqsRadius) +
                     " heightMaps=" + (s.HeightMaps?.Length ?? 0) + " simplex=" + (s.Simplex != null) + " noise=" + (s.Noise != null) +
                     " afg=" + (afg != null) + " scale=" + s.ScaledLocalScale + " drawMode=" + s.DrawMode);
        }

        // ------------------------------------------------------------------------------------------------
        // Apply
        // ------------------------------------------------------------------------------------------------

        public void Apply(PoolSlot slot, KspBodySpec spec)
        {
            if (slot == null) throw new ArgumentNullException(nameof(slot));
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            CelestialBody b = slot.Body;
            if (b == null) throw new InvalidOperationException("Pool slot " + slot.Definition.InternalName + " has no live body (injection failed?).");
            SlotState s = State(slot);
            var total = Stopwatch.StartNew();
            var phase = new PhaseTimer(Name(slot) + " Apply " + spec.Id);

            // 1. Guard ------------------------------------------------------------------------------------
            CheckQuiet(slot, "Apply");
            bool isProxy = PoolLayout.IsStar(slot.Definition.Role);
            if (isProxy != spec.IsStar)
                Log.Warn("Pool: " + Name(slot) + " role " + slot.Definition.Role + " receives spec role " + spec.Role + ".");
            phase.Mark("guard");

            // 2. Radius and gravity: Radius first; GM authoritative, the rest derived from it -----------------
            double radius = spec.RadiusM;
            if (!isProxy && radius < MinScaledRadiusM)
                Log.Warn("Pool: " + Name(slot) + " radius " + F(radius) + " m is below " + MinScaledRadiusM + " m; the scaled body may render black (critique C4).");
            double ratio = s.TemplateRadius > 0 ? radius / s.TemplateRadius : 1.0;
            b.Radius = radius;
            b.gravParameter = spec.GravParameter;
            b.gMagnitudeAtCenter = spec.GravParameter;
            b.Mass = spec.MassKg;
            b.GeeASL = spec.GeeAsl;
            b.SurfaceArea = 4.0 * Math.PI * radius * radius;
            b.Density = spec.MassKg / (4.0 / 3.0 * Math.PI * radius * radius * radius);
            b.hasSolidSurface = spec.HasSolidSurface;
            b.isStar = spec.IsStar;
            // M1-VERIFY: CelestialBody.SetupConstants() (public, body unknown) is not called: it may recompute
            // gravity from GeeASL with a different G. All gravity fields are written explicitly instead.
            phase.Mark("radius+gravity");

            // 3. Rotation (Start converted solarRotationPeriod once; it will not run again) --------------------
            double period = spec.RotationPeriodS;
            b.solarRotationPeriod = false;
            b.tidallyLocked = spec.TidallyLocked;
            b.rotates = period > 0 && !double.IsInfinity(period);
            if (b.rotates)
            {
                b.rotationPeriod = period;
                b.rotPeriodRecip = 1.0 / period;
                b.angularV = 2.0 * Math.PI / period;
                // M1-VERIFY: Start() derives angularV/rotPeriodRecip from rotationPeriod once; CBUpdate is assumed
                // to read rotationPeriod (tidal lock: rotationPeriod = orbit.period) but not to refresh angularV.
            }
            if (spec.AxialTiltDeg != 0)
                Log.Info("Pool: " + Name(slot) + " axial tilt " + F(spec.AxialTiltDeg) + " deg ignored (KSP bodies have no axial tilt).");
            if (spec.TidallyLocked && spec.Orbit != null && spec.Orbit.InclinationDeg > 90)
                Log.Warn("Pool: " + Name(slot) + " is tidally locked on a retrograde orbit; stock CBUpdate spins it the wrong way (01 §7.4).");
            phase.Mark("rotation");

            // 4. Derived thresholds ---------------------------------------------------------------------------
            b.inverseRotThresholdAltitude = (float)spec.InverseRotThresholdAltitudeM;
            if (spec.TimeWarpAltitudeLimits != null && spec.TimeWarpAltitudeLimits.Length > 0)
            {
                var limits = new float[spec.TimeWarpAltitudeLimits.Length];
                for (int i = 0; i < limits.Length; i++) limits[i] = (float)spec.TimeWarpAltitudeLimits[i];
                if (b.timeWarpAltitudeLimits != null && b.timeWarpAltitudeLimits.Length != limits.Length)
                    Log.Warn("Pool: " + Name(slot) + " warp limit count " + limits.Length + " differs from stock " + b.timeWarpAltitudeLimits.Length + " (02 Q9).");
                b.timeWarpAltitudeLimits = limits; // fresh array: never mutate one shared with the template
            }
            if (b.scienceValues == null) b.scienceValues = new CelestialBodyScienceParams();
            b.scienceValues.flyingAltitudeThreshold = (float)spec.FlyingAltitudeThresholdM;
            b.scienceValues.spaceAltitudeThreshold = (float)spec.SpaceAltitudeThresholdM;
            // M1-VERIFY: minOrbitalDistance gates PQS subdivision (BurstPQS reads it in flight); scaled with radius.
            b.minOrbitalDistance = s.MinOrbitalDistance * ratio;
            if (s.Cbt != null)
            {
                s.Cbt.deactivateAltitude = s.CbtDeactivate * ratio;
                s.Cbt.highQualityShaderDeactivateAltitude = s.CbtHqDeactivate * ratio;
                if (s.Cbt.planetFade != null)
                {
                    s.Cbt.planetFade.fadeStart = (float)(s.FadeStart * ratio);
                    s.Cbt.planetFade.fadeEnd = (float)(s.FadeEnd * ratio);
                    s.Cbt.planetFade.highQualityShaderFadeStart = (float)(s.FadeHqStart * ratio);
                    s.Cbt.planetFade.highQualityShaderFadeEnd = (float)(s.FadeHqEnd * ratio);
                }
            }
            phase.Mark("thresholds");

            // 5. Atmosphere ---------------------------------------------------------------------------------
            ApplyAtmosphere(slot, s, spec, ratio);
            phase.Mark("atmosphere");

            // 6. Orbit --------------------------------------------------------------------------------------
            CelestialBody parent = ResolveParent(slot, spec);
            ApplyOrbit(slot, spec, parent);
            phase.Mark("orbit");

            // 7. CBUpdate -----------------------------------------------------------------------------------
            SafeCBUpdate(b);
            phase.Mark("CBUpdate");

            // 8. Explicit SOI / Hill ------------------------------------------------------------------------
            ApplySoi(slot, spec);
            phase.Mark("SOI/Hill");

            // 9. Unpark -------------------------------------------------------------------------------------
            if (s.Hidden) Show(slot, parent);
            else SyncParent(b, parent);
            phase.Mark("unpark");

            // 10. PQS ---------------------------------------------------------------------------------------
            double rebuildMs = ApplyPqs(slot, s, spec, ratio);
            phase.Mark("PQS");

            // 11. Scaled mesh ---------------------------------------------------------------------------------
            double meshMs = ApplyScaled(slot, s, spec, ratio);
            phase.Mark("scaled mesh");

            // 12. Display name only (C3: bodyName / name / transform.name stay PGSlotNN) ----------------------
            string display = string.IsNullOrEmpty(spec.DisplayName) ? slot.Definition.InternalName : spec.DisplayName;
            if (!display.Contains("^")) display += "^N";
            b.bodyDisplayName = display;
            b.bodyAdjectiveDisplayName = display;
            if (b.bodyName != slot.Definition.InternalName)
                Log.Error("Pool: " + Name(slot) + " bodyName drifted to '" + b.bodyName + "'.");
            phase.Mark("names");

            // 13. Map caches ----------------------------------------------------------------------------------
            RefreshMap(slot, s, true);
            RecomputeMapLimits();
            phase.Mark("map caches");

            // 14. Final --------------------------------------------------------------------------------------
            if (isProxy) ReinitChildOrbits(b);
            SafeCBUpdate(b);
            ResetWarpLimits(b);
            FarColliderGuard.Rebuild();
            slot.CurrentId = spec.Id;
            phase.Mark("final");

            Log.Info("Pool: Apply " + Name(slot) + " <- " + spec.Id + " '" + spec.DisplayName + "' R=" + F(radius) + " GM=" + F(spec.GravParameter) +
                     " SOI=" + F(b.sphereOfInfluence) + " ref=" + (b.referenceBody != null ? b.referenceBody.bodyName : "null") +
                     " RebuildSphere=" + rebuildMs.ToString("F1", CultureInfo.InvariantCulture) + " ms scaledMesh=" +
                     meshMs.ToString("F1", CultureInfo.InvariantCulture) + " ms total=" + total.Elapsed.TotalMilliseconds.ToString("F1", CultureInfo.InvariantCulture) + " ms");
            Log.Info("Pool: " + phase);
        }

        // ------------------------------------------------------------------------------------------------
        // Park
        // ------------------------------------------------------------------------------------------------

        public void Park(PoolSlot slot)
        {
            if (slot == null) throw new ArgumentNullException(nameof(slot));
            CelestialBody b = slot.Body;
            if (b == null) throw new InvalidOperationException("Pool slot " + slot.Definition.InternalName + " has no live body.");
            SlotState s = State(slot);
            var phase = new PhaseTimer(Name(slot) + " Park");

            CheckQuiet(slot, "Park");

            // Children first (R10, Kittopia refuses bodies that still have moons).
            foreach (PoolSlot child in PoolRegistry.Slots)
                if (child.Definition.ParentSlot == slot.Definition.Slot && child.Body != null && !State(child).Hidden)
                    Park(child);
            phase.Mark("children");

            if (!s.Hidden)
            {
                Hide(slot);
                phase.Mark("hide");
            }
            else
            {
                EnforceHidden(slot, s);
                phase.Mark("already hidden");
            }

            RecomputeMapLimits();
            FarColliderGuard.Rebuild();
            slot.CurrentId = null;
            phase.Mark("final");
            Log.Info("Pool: " + phase);
        }

        /// <summary>
        /// Re-hides every parked slot. Called on each scene's GUI-ready event, because stock may rebuild
        /// map targets or renderer states per scene (07 §1.2, UNVERIFIED). Logs whether anything had come back.
        /// </summary>
        public void EnforceParkedHidden()
        {
            // Verified in M1: stock does not re-add inactive bodies to PlanetariumCamera.targets / Planetarium.Orbits on scene
            // changes (the warning never fired); the check stays as a guard.
            foreach (PoolSlot slot in PoolRegistry.Slots)
            {
                if (slot.Body == null) continue;
                SlotState s = State(slot);
                if (s.Hidden) EnforceHidden(slot, s);
            }
        }

        // ------------------------------------------------------------------------------------------------
        // Steps
        // ------------------------------------------------------------------------------------------------

        private void CheckQuiet(PoolSlot slot, string what)
        {
            CelestialBody b = slot.Body;
            var offenders = new StringBuilder();
            if (FlightGlobals.fetch == null) return; // before the first scene (PSystemSpawn): no vessels exist
            List<Vessel> vessels = FlightGlobals.Vessels;
            if (vessels != null)
            {
                foreach (Vessel v in vessels)
                {
                    if (v == null) continue;
                    CelestialBody m = v.mainBody;
                    if (m != null && IsInSubtree(m, b)) offenders.Append(v.vesselName).Append(v.loaded ? " (loaded)" : "").Append("; ");
                }
            }
            if (offenders.Length > 0)
            {
                string msg = "Pool: " + what + " " + Name(slot) + " while vessels orbit it: " + offenders;
                if (!AllowWithVessels)
                {
                    Log.Error(msg + " Refused (research 01 §5.2).");
                    throw new InvalidOperationException(msg);
                }
                Log.Warn(msg + " Allowed by AllowWithVessels; caller must re-init their orbits.");
            }

            var flightState = HighLogic.CurrentGame?.flightState;
            if (flightState?.protoVessels != null)
            {
                int n = 0;
                foreach (ProtoVessel pv in flightState.protoVessels)
                    if (pv?.orbitSnapShot != null && pv.orbitSnapShot.ReferenceBodyIndex == b.flightGlobalsIndex) n++;
                if (n > 0) Log.Warn("Pool: " + what + " " + Name(slot) + ": " + n + " ProtoVessel(s) in flightState reference index " + b.flightGlobalsIndex + ".");
            }

            if (FlightGlobals.ActiveVessel != null && FlightGlobals.ActiveVessel.mainBody != null && IsInSubtree(FlightGlobals.ActiveVessel.mainBody, b) && !AllowWithVessels)
                throw new InvalidOperationException("Pool: the active vessel is in " + Name(slot) + "'s SOI.");
        }

        private static bool IsInSubtree(CelestialBody body, CelestialBody ancestor)
        {
            for (CelestialBody c = body; c != null; c = c.referenceBody == c ? null : c.referenceBody)
            {
                if (c == ancestor) return true;
                if (c.orbitDriver == null) break;
            }
            return false;
        }

        private static void ApplyAtmosphere(PoolSlot slot, SlotState s, KspBodySpec spec, double ratio)
        {
            CelestialBody b = slot.Body;
            KspAtmosphereSpec atm = spec.Atmosphere;
            if (atm == null)
            {
                b.atmosphere = false;
                b.atmosphereDepth = 0;
                b.atmDensityASL = 0;
                b.atmPressureASL = 0;
                if (s.Afg != null && s.Afg.gameObject.activeSelf) s.Afg.gameObject.SetActive(false);
                return;
            }

            if (!s.TemplateHasAtmosphere)
                Log.Warn("Pool: " + Name(slot) + " template has no atmosphere; physics atmosphere set but no AFG to show it.");

            b.atmosphere = true;
            b.atmosphereDepth = atm.DepthM;
            b.atmosphereContainsOxygen = atm.ContainsOxygen;
            b.atmospherePressureSeaLevel = atm.PressureSeaLevelKPa;
            b.atmosphereTemperatureSeaLevel = atm.TemperatureSeaLevelK;
            b.atmosphereMolarMass = atm.MolarMass;
            b.atmosphereAdiabaticIndex = atm.AdiabaticIndex;
            // Ideal gas at sea level; Pa = kPa * 1000.
            b.atmDensityASL = atm.TemperatureSeaLevelK > 0 ? atm.PressureSeaLevelKPa * 1000.0 * atm.MolarMass / (GasConstant * atm.TemperatureSeaLevelK) : 0;
            // M1-VERIFY: unit of atmPressureASL (stock Kerbin shows 101.325 kPa or 1 atm?). Written in kPa like atmospherePressureSeaLevel.
            b.atmPressureASL = atm.PressureSeaLevelKPa;

            b.atmosphereUsePressureCurve = true;
            b.atmospherePressureCurveIsNormalized = false;
            b.atmospherePressureCurve = BuildCurve(atm.PressureCurve);
            b.atmosphereUseTemperatureCurve = true;
            b.atmosphereTemperatureCurveIsNormalized = false;
            b.atmosphereTemperatureCurve = BuildCurve(atm.TemperatureCurve);
            // The sun-multiplier, latitude and axial bias curves stay the template's (spec has none yet; quirk 32).

            if (s.Afg != null)
            {
                if (!s.Afg.gameObject.activeSelf) s.Afg.gameObject.SetActive(true);
                // Inner/outer radius are in scaled units and follow the body radius; derived members recomputed
                // the way Kopernicus' AFG loader does after an edit.
                // M1-VERIFY: stock may overwrite AFG values on scene load (Kopernicus AtmosphereFixer re-applies for 0.5 s).
                AtmosphereFromGround afg = s.Afg;
                afg.innerRadius = (float)(s.AfgInner * ratio);
                afg.outerRadius = (float)(s.AfgOuter * ratio);
                afg.outerRadius2 = afg.outerRadius * afg.outerRadius;
                afg.innerRadius2 = afg.innerRadius * afg.innerRadius;
                float shell = afg.outerRadius - afg.innerRadius;
                if (shell > 0) afg.scale = 1f / shell;
                if (afg.scaleDepth != 0) afg.scaleOverScaleDepth = afg.scale / afg.scaleDepth;
            }
        }

        private static FloatCurve BuildCurve(IReadOnlyList<CurveKey> keys)
        {
            var c = new FloatCurve();
            if (keys != null)
                foreach (CurveKey k in keys)
                    c.Add((float)k.Time, (float)k.Value, (float)k.InTangent, (float)k.OutTangent);
            return c;
        }

        private static CelestialBody ResolveParent(PoolSlot slot, KspBodySpec spec)
        {
            CelestialBody b = slot.Body;
            if (slot.Definition.ParentSlot < 0)
                return b.referenceBody; // ProxyStar: keep Kerbol (root)

            PoolSlot p = null;
            if (spec.Parent != null) p = PoolRegistry.FindShowing(spec.Parent);
            if (p == null)
            {
                p = PoolRegistry.Get(slot.Definition.ParentSlot);
                if (spec.Parent != null)
                    Log.Warn("Pool: parent " + spec.Parent + " of " + spec.Id + " is not shown in any slot; using slot " + slot.Definition.ParentSlot + ". Apply the parent first.");
            }
            if (p == null || p.Body == null) throw new InvalidOperationException("Pool: no live parent for " + Name(slot) + ".");
            if (p.IsParked)
                throw new InvalidOperationException("Pool: parent slot " + p.Definition.InternalName + " of " + Name(slot) + " is parked; apply the parent first.");
            if (p.Definition.Slot != slot.Definition.ParentSlot)
                Log.Warn("Pool: " + Name(slot) + " re-parented across slots (layout parent " + slot.Definition.ParentSlot + ", now " + p.Definition.Slot + ").");
            return p.Body;
        }

        private static void ApplyOrbit(PoolSlot slot, KspBodySpec spec, CelestialBody parent)
        {
            CelestialBody b = slot.Body;
            OrbitDriver driver = b.orbitDriver;
            if (driver == null) throw new InvalidOperationException("Pool: " + Name(slot) + " has no OrbitDriver.");
            if (driver.orbit == null) driver.orbit = new Orbit();
            Orbit o = driver.orbit;
            double ut = Planetarium.GetUniversalTime();

            KspOrbitSpec os = spec.Orbit;
            if (os != null)
            {
                // M1-VERIFY: argument order of SetOrbit/the 8-arg ctor (inc deg, e, sma, LAN deg, argPe deg, mEp rad, epoch s, body);
                // KspOrbitSpec was written to that mapping (research 10 §8, UNVERIFIED). SetOrbit keeps the same Orbit
                // object, which ScaledMovement.orbit and the renderer already reference.
                o.SetOrbit(os.InclinationDeg, os.Eccentricity, os.SemiMajorAxisM, os.AscendingNodeDeg, os.ArgPeriapsisDeg,
                    os.MeanAnomalyAtEpochRad, os.EpochS, parent);
            }
            else if (o.referenceBody != parent)
            {
                Log.Warn("Pool: " + Name(slot) + " orbit reference was " + (o.referenceBody != null ? o.referenceBody.bodyName : "null") + "; restoring it.");
                o.referenceBody = parent;
            }
            driver.referenceBody = parent;
            driver.celestialBody = b;
            o.Init();
            o.UpdateFromUT(ut);

            if (os != null && os.PeriodS > 0 && Math.Abs(o.period - os.PeriodS) > 1e-6 * os.PeriodS)
                Log.Warn("Pool: " + Name(slot) + " stock period " + F(o.period) + " s differs from spec " + F(os.PeriodS) + " s (convention, quirk 29).");
        }

        private static void ReinitChildOrbits(CelestialBody star)
        {
            // Children's derived orbit values (period, meanMotion) depend on the parent's GM (01 §7.7).
            double ut = Planetarium.GetUniversalTime();
            foreach (PoolSlot s in PoolRegistry.Slots)
            {
                CelestialBody c = s.Body;
                if (c == null || c == star || c.orbitDriver?.orbit == null || c.orbit.referenceBody != star) continue;
                c.orbit.Init();
                c.orbit.UpdateFromUT(ut);
                SafeCBUpdate(c);
            }
        }

        private static void ApplySoi(PoolSlot slot, KspBodySpec spec)
        {
            CelestialBody b = slot.Body;
            double soi = spec.SphereOfInfluenceM;
            double hill = spec.HillSphereM;
            if (slot.Definition.Role == SlotRole.ProxyStar)
            {
                if (!(soi > 0) || soi > PoolLayout.ProxySphereOfInfluenceM)
                {
                    Log.Warn("Pool: ProxyStar SOI " + F(soi) + " clamped to " + F(PoolLayout.ProxySphereOfInfluenceM) + ".");
                    soi = PoolLayout.ProxySphereOfInfluenceM;
                }
            }
            if (double.IsInfinity(hill) || double.IsNaN(hill) || hill <= 0)
            {
                // M1-VERIFY: what stock reads hillSphere for; an infinite value on a non-root body is avoided.
                hill = soi;
            }
            b.sphereOfInfluence = soi;
            b.hillSphere = hill;
        }

        private double ApplyPqs(PoolSlot slot, SlotState s, KspBodySpec spec, double ratio)
        {
            CelestialBody b = slot.Body;
            PQS pqs = b.pqsController;
            if (pqs == null) return 0;

            pqs.radius = b.Radius;

            if (ApplyTerrain(slot, s, spec)) return RebuildTimed(slot, pqs, "generated terrain " + spec.Surface.Style);

            // No terrain data (a save from before terrain generation): the template's terrain, as in M1.
            // Relief stays proportional to radius.
            if (s.HeightMaps != null)
                for (int i = 0; i < s.HeightMaps.Length; i++)
                    if (s.HeightMaps[i] != null) s.HeightMaps[i].heightMapDeformity = s.HeightMapDeformity[i] * ratio;

            // The one M1 terrain parameter: a noise seed derived from the VBID. Deterministic: SplitMix64 over
            // the canonical id text (never string.GetHashCode).
            int seed = SeedFor(spec);
            if (s.Simplex != null) s.Simplex.seed = seed;
            else if (s.Noise != null) s.Noise.seed = seed;
            else Log.Warn("Pool: " + Name(slot) + " template PQS has no simplex/noise height mod; only radius changes.");

            return RebuildTimed(slot, pqs, "template terrain, seed " + seed);
        }

        private static double RebuildTimed(PoolSlot slot, PQS pqs, string what)
        {
            if (!pqs.gameObject.activeInHierarchy)
            {
                Log.Warn("Pool: " + Name(slot) + " PQS GameObject inactive; RebuildSphere skipped.");
                return 0;
            }

            // Verified in M1: RebuildSphere on a sphere that is not the active one only resets it. Nothing started it again
            // until the slot was in PSystemSetup.pqsArray (SyncPqsArray); see also BuildScaledMesh's reset.
            var sw = Stopwatch.StartNew();
            try
            {
                pqs.RebuildSphere();
            }
            catch (Exception e)
            {
                Log.Error("Pool: RebuildSphere on " + Name(slot) + " threw: " + e);
            }
            double ms = sw.Elapsed.TotalMilliseconds;
            Log.Info("Pool: M1 cost RebuildSphere " + Name(slot) + " = " + ms.ToString("F2", CultureInfo.InvariantCulture) + " ms (" + what + ", R " + F(pqs.radius) + ")");
            return ms;
        }

        /// <summary>
        /// Height and colour PQSMods of the templates, switched off while our terrain runs. Matched by type name, so a
        /// stock mod we did not list keeps running and shows in the log line below.
        /// M1-VERIFY: the full list of height and colour mods on Duna's and Ike's PQS; everything else is kept (colliders,
        /// UVs, fade, material direction).
        /// </summary>
        private static readonly string[] TemplateTerrainMods =
        {
            "Height", "VertexPlanet", "Crater", "Voronoi", "MapDecal", "Flatten", "VertexColor", "HeightColor", "LandControl",
            "SimplexNoiseColor", "SmoothLatitude", "VertexNoise", "TangentTextureRanges",
        };

        /// <summary>
        /// Shows the spec's generated terrain on the slot's PQS: our <see cref="PGTerrainMod"/> on, the template's height
        /// and colour mods off. Returns false (and restores the template's mods) when the spec has no terrain data.
        /// </summary>
        private bool ApplyTerrain(PoolSlot slot, SlotState s, KspBodySpec spec)
        {
            PQS pqs = slot.Body.pqsController;
            if (s.TerrainMod == null) s.TerrainMod = pqs.GetComponentInChildren<PGTerrainMod>(true);
            if (spec.Surface == null || s.TerrainMod == null)
            {
                if (spec.Surface != null) Log.Warn("Pool: " + Name(slot) + " has no PGTerrain mod; showing the template's terrain.");
                s.TerrainMod?.Clear();
                RestoreTemplateMods(s);
                return false;
            }

            if (s.DisabledTemplateMods == null)
            {
                s.DisabledTemplateMods = new List<PQSMod>();
                var kept = new List<string>();
                foreach (PQSMod m in pqs.GetComponentsInChildren<PQSMod>(true))
                {
                    if (m == s.TerrainMod || m.transform.parent != pqs.transform) continue; // only this sphere's own mods
                    string type = m.GetType().Name;
                    bool terrain = false;
                    foreach (string key in TemplateTerrainMods) terrain |= type.IndexOf(key, StringComparison.Ordinal) >= 0;
                    if (terrain && m.modEnabled) s.DisabledTemplateMods.Add(m);
                    else kept.Add(type + (m.modEnabled ? "" : " (off)"));
                }
                var off = new List<string>();
                foreach (PQSMod m in s.DisabledTemplateMods) off.Add(m.GetType().Name);
                Log.Info("Pool: " + Name(slot) + " terrain mods switched off: " + string.Join(", ", off.ToArray()) + "; kept: " + string.Join(", ", kept.ToArray()));
            }
            foreach (PQSMod m in s.DisabledTemplateMods) m.modEnabled = false;

            var sw = Stopwatch.StartNew();
            TerrainModel model = TerrainModel.Create(spec.Id, spec.Surface.Style, spec.RadiusM);
            var palette = new SurfacePalette(model, spec.Id, spec.Surface);
            // M1-VERIFY: CelestialBody.ocean and an ocean PQS exist only on ocean templates; Duna and Ike clones have neither.
            bool clamp = model.HasOcean && !slot.Body.ocean;
            s.TerrainMod.Show(model, palette, clamp);
            Log.Info("Pool: " + Name(slot) + " terrain " + model.Style + " relief " + F(model.MinHeightM) + " to " + F(model.MaxHeightM) + " m" +
                     (model.HasOcean ? (clamp ? ", sea shown as a flat shore (no ocean on this slot)" : ", sea") : "") + " in " +
                     sw.Elapsed.TotalMilliseconds.ToString("F1", CultureInfo.InvariantCulture) + " ms");
            return true;
        }

        private static void RestoreTemplateMods(SlotState s)
        {
            if (s.DisabledTemplateMods == null) return;
            foreach (PQSMod m in s.DisabledTemplateMods) if (m != null) m.modEnabled = true;
        }

        private static int SeedFor(KspBodySpec spec)
        {
            ulong h = 0x9E3779B97F4A7C15UL;
            string text = spec.Id.ToString();
            foreach (char c in text) h = Core.Determinism.AddressHash.Combine(h, (ulong)c);
            return (int)Core.Determinism.AddressHash.High32(h);
        }

        private double ApplyScaled(PoolSlot slot, SlotState s, KspBodySpec spec, double ratio)
        {
            CelestialBody b = slot.Body;
            GameObject scaled = b.scaledBody;
            if (scaled == null) return 0;
            var sw = Stopwatch.StartNew();

            PQS pqs = b.pqsController;
            if (pqs == null || b.isStar)
            {
                // Star (or PQS-less) slot: keep the template mesh, scale the transform from the baseline.
                scaled.transform.localScale = s.ScaledLocalScale * (float)ratio;
                return sw.Elapsed.TotalMilliseconds;
            }

            Mesh reference = ReferenceGeosphere != null ? ReferenceGeosphere : s.TemplateScaledMesh;
            if (reference == null)
            {
                Log.Error("Pool: no reference geosphere for " + Name(slot) + "; scaled mesh not regenerated.");
                return 0;
            }

            Mesh mesh = BuildScaledMesh(slot, reference, pqs);
            float meshRadius = ReferenceMeshRadius;
            if (b.Radius < MinScaledRadiusM)
            {
                // Unit-radius mesh keeps the transform scale invertible for tiny bodies (critique C4).
                Vector3[] v = mesh.vertices;
                for (int i = 0; i < v.Length; i++) v[i] *= 1f / ReferenceMeshRadius;
                mesh.vertices = v;
                mesh.RecalculateBounds();
                meshRadius = 1f;
            }

            var mf = scaled.GetComponent<MeshFilter>();
            if (mf != null)
            {
                Mesh old = mf.sharedMesh;
                mf.sharedMesh = mesh;
                if (old != null && old == s.GeneratedMesh) UnityEngine.Object.Destroy(old); // only ours, never the template's shared mesh
            }
            s.GeneratedMesh = mesh;

            // M1-VERIFY: stock scaled transforms use localScale = R / 6e6 with a 1000-unit mesh (Kopernicus R_JOOL convention).
            float scale = (float)(b.Radius / ReferenceRadiusM * (ReferenceMeshRadius / meshRadius));
            scaled.transform.localScale = new Vector3(scale, scale, scale);
            var col = scaled.GetComponent<SphereCollider>();
            if (col != null) col.radius = meshRadius;
            if (s.Afg != null && meshRadius != ReferenceMeshRadius)
                Log.Warn("Pool: " + Name(slot) + " uses a unit scaled mesh; its AFG shell mesh was not rescaled.");

            ApplyScaledTextures(slot, s, spec);

            double ms = sw.Elapsed.TotalMilliseconds;
            Log.Info("Pool: M1 cost scaled mesh " + Name(slot) + " = " + ms.ToString("F2", CultureInfo.InvariantCulture) + " ms (" + mesh.vertexCount + " verts, scale " + scale + ")");
            return ms;
        }

        /// <summary>Width of the generated map-view textures (height is half). 1024 builds in about a second on four cores.</summary>
        public const int ScaledTextureWidth = 1024;

        /// <summary>
        /// Puts generated colour and normal maps on the slot's scaled-space material, or the template's back when the spec
        /// has no terrain data. Destroys only textures it made itself.
        /// M1-VERIFY: the scaled shader's texture names (_MainTex, _BumpMap) and how the reference geosphere's UVs map
        /// longitude (seam position and direction).
        /// PERF: built on the main thread during the swap; move to a worker thread ahead of the swap if it shows in timings.
        /// </summary>
        private static void ApplyScaledTextures(PoolSlot slot, SlotState s, KspBodySpec spec)
        {
            var renderer = slot.Body.scaledBody != null ? slot.Body.scaledBody.GetComponent<MeshRenderer>() : null;
            if (renderer == null) return;
            Material mat = renderer.material; // per-slot instance, so the template's shared material is untouched
            if (!s.TexturesCaptured)
            {
                s.TemplateMainTex = mat.HasProperty("_MainTex") ? mat.GetTexture("_MainTex") : null;
                s.TemplateBumpMap = mat.HasProperty("_BumpMap") ? mat.GetTexture("_BumpMap") : null;
                s.TexturesCaptured = true;
            }

            Texture main = s.TemplateMainTex, bump = s.TemplateBumpMap;
            Texture2D newMain = null, newBump = null;
            if (spec.Surface != null)
            {
                var sw = Stopwatch.StartNew();
                TerrainModel model = TerrainModel.Create(spec.Id, spec.Surface.Style, spec.RadiusM);
                SurfaceMaps maps = SurfaceMaps.Build(model, spec.Id, spec.Surface, ScaledTextureWidth);
                newMain = Upload(maps.Color, maps.Width, maps.Height, false, slot.Definition.InternalName + "_color");
                newBump = Upload(maps.Normal, maps.Width, maps.Height, true, slot.Definition.InternalName + "_normal");
                main = newMain;
                bump = newBump;
                Log.Info("Pool: " + Name(slot) + " scaled textures " + maps.Width + "x" + maps.Height + " in " +
                         sw.Elapsed.TotalMilliseconds.ToString("F0", CultureInfo.InvariantCulture) + " ms");
            }
            if (main != null && mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", main);
            if (bump != null && mat.HasProperty("_BumpMap")) mat.SetTexture("_BumpMap", bump);

            if (s.GeneratedMainTex != null) UnityEngine.Object.Destroy(s.GeneratedMainTex);
            if (s.GeneratedBumpMap != null) UnityEngine.Object.Destroy(s.GeneratedBumpMap);
            s.GeneratedMainTex = newMain;
            s.GeneratedBumpMap = newBump;
        }

        /// <summary>RGBA32 rows from the north pole down, flipped into Unity's bottom-up texture layout.</summary>
        private static Texture2D Upload(byte[] rgba, int width, int height, bool linear, string name)
        {
            var flipped = new byte[rgba.Length];
            int row = width * 4;
            for (int y = 0; y < height; y++) Buffer.BlockCopy(rgba, y * row, flipped, (height - 1 - y) * row, row);
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, true, linear) { name = name, wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp };
            tex.LoadRawTextureData(flipped);
            tex.Apply(true, true); // mipmaps, then free the CPU copy
            return tex;
        }

        /// <summary>
        /// Clean-room equivalent of the behaviour of Kopernicus ComputeScaledSpaceMesh on a live PQS: run every
        /// enabled direct-child PQSMod's height function over the reference geosphere's vertex directions.
        /// </summary>
        private static Mesh BuildScaledMesh(PoolSlot slot, Mesh reference, PQS pqs)
        {
            CelestialBody b = slot.Body;
            var mesh = new Mesh();
            if (reference.vertexCount > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32; // before triangles
            Vector3[] verts = reference.vertices;
            Vector2[] uv = reference.uv;
            mesh.vertices = verts;
            mesh.triangles = reference.triangles;
            mesh.uv = uv;
            mesh.normals = reference.normals;
            mesh.tangents = reference.tangents;
            mesh.name = slot.Definition.InternalName + "_scaled";

            var mods = new List<PQSMod>(pqs.GetComponentsInChildren<PQSMod>(true));
            mods.Sort((x, y) => x.order.CompareTo(y.order));
            var disabled = new List<PQSMod>();
            foreach (PQSMod m in mods)
            {
                // Only mods directly under this sphere (not the ocean's or a child sphere's).
                if (m.transform.parent != pqs.transform)
                {
                    if (m.modEnabled) disabled.Add(m);
                    m.modEnabled = false;
                }
            }

            double toScaled = ReferenceMeshRadius / b.Radius;
            bool started = false;
            try
            {
                // StartUpSphere (StartSphere(force: true)) sets the mods up for OnVertexBuildHeight. It also marks the sphere
                // alive, and in flight (where the sphere has a target) builds quads and starts its update coroutine, so
                // the finally block must reset it (see there). Flagged before the call: if StartUpSphere throws after
                // marking the sphere alive, the reset is still needed.
                started = true;
                pqs.StartUpSphere();
                pqs.isBuildingMaps = true;
                var data = new PQS.VertexBuildData();
                for (int i = 0; i < verts.Length; i++)
                {
                    Vector3 dir = verts[i].normalized;
                    data.directionFromCenter = dir;
                    data.vertHeight = b.Radius;
                    data.u = i < uv.Length ? uv[i].x : 0;
                    data.v = i < uv.Length ? uv[i].y : 0;
                    foreach (PQSMod m in mods)
                        if (m.modEnabled) m.OnVertexBuildHeight(data);
                    if (pqs.mapOcean && data.vertHeight < b.Radius) data.vertHeight = b.Radius;
                    verts[i] = dir * (float)(data.vertHeight * toScaled);
                }
                mesh.vertices = verts;
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                mesh.RecalculateTangents();
            }
            catch (Exception e)
            {
                Log.Error("Pool: scaled mesh generation for " + Name(slot) + " failed, using a smooth sphere: " + e);
                Vector3[] smooth = reference.vertices;
                mesh.vertices = smooth;
                mesh.RecalculateBounds();
            }
            finally
            {
                pqs.isBuildingMaps = false;
                // Nested mods back on first: the reset below runs Mod_OnSphereStart at once (ResetAndWait's first step).
                foreach (PQSMod m in disabled) m.modEnabled = true;
                // Not DeactivateSphere: the sphere was never active, so that is a no-op, and it would stay isAlive with
                // quads == null (RebuildSphere just destroyed them). PQS.ActivateSphere builds quads only when !isAlive,
                // so the next activation threw in PQS.SetVisible, no terrain appeared, and a vessel landed on the slot
                // "crashed through terrain" (first M1 landing test, after a swap). Leave it as stock's
                // PSystemSetup.SetPQSActive leaves every body that is not the vessel's: ResetAndWait, whose coroutine
                // lets PQSMod_CelestialBodyTransform.OnSphereStart bring it alive once it becomes the main body.
                if (started)
                {
                    if (pqs.gameObject.activeInHierarchy) pqs.ResetAndWait();
                    else pqs.ResetSphere();
                }
            }
            return mesh;
        }

        // ------------------------------------------------------------------------------------------------
        // Show / hide (research 01 §3.1 Kittopia Delete recipe, reversed for unpark)
        // ------------------------------------------------------------------------------------------------

        private void Hide(PoolSlot slot)
        {
            CelestialBody b = slot.Body;
            SlotState s = State(slot);

            foreach (CelestialBody other in FlightGlobals.Bodies) other.orbitingBodies?.Remove(b);

            PSystemManager mgr = PSystemManager.Instance;
            if (mgr != null)
            {
                // Never remove a slot from localBodies: if KSP rebuilds FlightGlobals.Bodies from it on a scene load,
                // every later body would shift index and every saved ORBIT REF would point at the wrong body
                // (research 07: "deleted" bodies stay in FlightGlobals.Bodies). The slot stays listed and is hidden
                // by SOI/Hill 0, orbitingBodies, targets and an inactive GameObject instead.
                // M1-VERIFY: a listed-but-inactive body is tolerated by every scene (map, Tracking Station, CommNet, contracts).
                if (b.scaledBody != null) mgr.scaledBodies.Remove(b.scaledBody);
            }

            PlanetariumCamera cam = PlanetariumCamera.fetch;
            if (cam != null && b.MapObject != null)
            {
                if (cam.target == b.MapObject)
                {
                    CelestialBody fallback = Planetarium.fetch != null && Planetarium.fetch.Home != null ? Planetarium.fetch.Home : b.referenceBody;
                    if (fallback != null && fallback.MapObject != null) cam.SetTarget(fallback.MapObject);
                }
                cam.targets.Remove(b.MapObject);
            }

            if (b.orbitDriver != null) Planetarium.Orbits.Remove(b.orbitDriver);
            OrbitRendererBase r = s.Renderer;
            if (r != null)
            {
                r.drawMode = OrbitRendererBase.DrawMode.OFF;
                r.drawIcons = OrbitRendererBase.DrawIcons.NONE;
            }

            // "Nothing finds it as a main body any more."
            b.sphereOfInfluence = 0;
            b.hillSphere = 0;

            // Colliders: hidden through GameObject state only (FarColliderGuard owns Collider.enabled).
            if (b.scaledBody != null) b.scaledBody.SetActive(false);
            b.gameObject.SetActive(false);
            SyncPqsArray(slot, false);
            s.Hidden = true;
            Log.Info("Pool: hid " + Name(slot) + " (index " + b.flightGlobalsIndex + ")");
        }

        private void EnforceHidden(PoolSlot slot, SlotState s)
        {
            CelestialBody b = slot.Body;
            var back = new StringBuilder();
            PlanetariumCamera cam = PlanetariumCamera.fetch;
            if (cam != null && b.MapObject != null && cam.targets.Remove(b.MapObject)) back.Append("targets ");
            if (b.orbitDriver != null && Planetarium.Orbits.Remove(b.orbitDriver)) back.Append("Planetarium.Orbits ");
            foreach (CelestialBody other in FlightGlobals.Bodies)
                if (other.orbitingBodies != null && other.orbitingBodies.Remove(b)) back.Append("orbitingBodies(" + other.bodyName + ") ");
            if (s.Renderer != null && s.Renderer.drawMode != OrbitRendererBase.DrawMode.OFF)
            {
                s.Renderer.drawMode = OrbitRendererBase.DrawMode.OFF;
                s.Renderer.drawIcons = OrbitRendererBase.DrawIcons.NONE;
                back.Append("renderer ");
            }
            if (b.sphereOfInfluence != 0 || b.hillSphere != 0) { b.sphereOfInfluence = b.hillSphere = 0; back.Append("SOI "); }
            if (b.scaledBody != null && b.scaledBody.activeSelf) { b.scaledBody.SetActive(false); back.Append("scaled "); }
            if (b.gameObject.activeSelf) { b.gameObject.SetActive(false); back.Append("body "); }
            if (SyncPqsArray(slot, false)) back.Append("pqsArray ");
            if (back.Length > 0)
                Log.Warn("Pool: parked " + Name(slot) + " had come back in scene " + HighLogic.LoadedScene + ": " + back + "-> hidden again.");
        }

        private void Show(PoolSlot slot, CelestialBody parent)
        {
            CelestialBody b = slot.Body;
            SlotState s = State(slot);

            // Save/restore SpaceCenter.Instance around activation (01 §7.14).
            SpaceCenter sc = SpaceCenter.Instance;
            b.gameObject.SetActive(true);
            if (b.scaledBody != null) b.scaledBody.SetActive(true);
            if (SpaceCenter.Instance != sc)
            {
                Log.Warn("Pool: activating " + Name(slot) + " changed SpaceCenter.Instance; restored.");
                SpaceCenter.Instance = sc;
            }

            PSystemManager mgr = PSystemManager.Instance;
            if (mgr != null)
            {
                if (b.scaledBody != null && !mgr.scaledBodies.Contains(b.scaledBody))
                    InsertScaled(mgr.scaledBodies, b.scaledBody);
            }

            SyncParent(b, parent);
            SyncPqsArray(slot, true);

            // M1-VERIFY: Planetarium.Orbits order does not matter on re-add (01 §5.3 open point); inserted by index.
            if (b.orbitDriver != null && !Planetarium.Orbits.Contains(b.orbitDriver))
                InsertByIndex(Planetarium.Orbits, b.orbitDriver, d => d.celestialBody != null ? d.celestialBody.flightGlobalsIndex : int.MaxValue);

            s.Hidden = false;
            Log.Info("Pool: showed " + Name(slot) + " under " + (parent != null ? parent.bodyName : "null"));
        }

        private static readonly PqsArrayAccess PqsArray = new PqsArrayAccess();

        /// <summary>
        /// Puts the slot's PQS spheres into (or takes them out of) <c>PSystemSetup.pqsArray</c>. Stock fills that array
        /// once, at startup, with FindObjectsOfType, which skips inactive objects, and the pool slots are hidden by then.
        /// Flight, the Space Center and the editors then run <c>SetPQSActive</c> over the array on scene start (the
        /// Tracking Station does not): ForceStart for the focus body, ResetAndWait for the rest. A shown slot left out of it never gets either, so its terrain only appeared by accident (first M1
        /// landing test). Returns true if the array changed.
        /// </summary>
        internal static bool SyncPqsArray(PoolSlot slot, bool include)
        {
            PSystemSetup setup = PSystemSetup.Instance;
            CelestialBody b = slot.Body;
            if (setup == null || b == null) return false;
            PQS[] current = PqsArray.Get(setup);
            if (current == null) return false; // SetupSystem has not run yet; it will find the slot if it is shown then
            var list = new List<PQS>(current);
            bool changed = false;
            foreach (PQS p in b.GetComponentsInChildren<PQS>(true))
            {
                if (include && !list.Contains(p)) { list.Add(p); changed = true; }
                else if (!include && list.Remove(p)) changed = true;
            }
            if (changed) PqsArray.Set(setup, list.ToArray());
            return changed;
        }

        /// <summary>Access to the internal <c>PSystemSetup.pqsArray</c> (1.12.5).</summary>
        internal sealed class PqsArrayAccess
        {
            private readonly FieldInfo field = typeof(PSystemSetup).GetField("pqsArray", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

            public PQS[] Get(PSystemSetup setup)
            {
                if (field == null)
                {
                    Log.Error("Pool: PSystemSetup.pqsArray not found; pool slot terrain will not be activated by stock");
                    return null;
                }
                return (PQS[])field.GetValue(setup);
            }

            public void Set(PSystemSetup setup, PQS[] value) => field?.SetValue(setup, value);

            public bool Contains(PQS pqs)
            {
                PSystemSetup setup = PSystemSetup.Instance;
                PQS[] a = setup != null && field != null ? (PQS[])field.GetValue(setup) : null;
                return a != null && Array.IndexOf(a, pqs) >= 0;
            }
        }

        internal static bool InPqsArray(PQS pqs) => pqs != null && PqsArray.Contains(pqs);

        private static void InsertByIndex<T>(List<T> list, T item, Func<T, int> key)
        {
            int k = key(item);
            int at = list.Count;
            for (int i = 0; i < list.Count; i++)
                if (list[i] != null && key(list[i]) > k) { at = i; break; }
            list.Insert(at, item);
        }

        private static void InsertScaled(List<GameObject> list, GameObject scaled)
        {
            int Key(GameObject go)
            {
                foreach (CelestialBody c in FlightGlobals.Bodies) if (c.scaledBody == go) return c.flightGlobalsIndex;
                return int.MaxValue;
            }
            InsertByIndex(list, scaled, Key);
        }

        private static void SyncParent(CelestialBody b, CelestialBody parent)
        {
            if (parent == null) return;
            foreach (CelestialBody other in FlightGlobals.Bodies)
                if (other != parent) other.orbitingBodies?.Remove(b);
            if (parent.orbitingBodies == null) parent.orbitingBodies = new List<CelestialBody>();
            if (!parent.orbitingBodies.Contains(b)) parent.orbitingBodies.Add(b);
        }

        // ------------------------------------------------------------------------------------------------
        // Map caches
        // ------------------------------------------------------------------------------------------------

        private static void RefreshMap(PoolSlot slot, SlotState s, bool visible)
        {
            CelestialBody b = slot.Body;
            OrbitRendererBase r = s.Renderer;
            if (r != null)
            {
                r.orbitColor = s.OrbitColor;
                r.nodeColor = s.NodeColor;
                r.lowerCamVsSmaRatio = s.LowerRatio;
                r.upperCamVsSmaRatio = s.UpperRatio;
                if (visible)
                {
                    r.drawMode = s.DrawMode == OrbitRendererBase.DrawMode.OFF ? OrbitRendererBase.DrawMode.REDRAW_AND_RECALCULATE : s.DrawMode;
                    r.drawIcons = s.DrawIcons == OrbitRendererBase.DrawIcons.NONE ? OrbitRendererBase.DrawIcons.ALL : s.DrawIcons;
                }
                try { r.RefreshMapObject(); }
                catch (Exception e) { Log.Warn("Pool: RefreshMapObject on " + Name(slot) + " threw: " + e.Message); }
            }

            // 07 §1.4: update the cache entry, not only the live renderer. Whether stock re-reads it is UNVERIFIED.
            var data = new OrbitRendererData(b)
            {
                orbitColor = s.OrbitColor,
                lowerCamVsSmaRatio = s.LowerRatio,
                upperCamVsSmaRatio = s.UpperRatio,
            };
            if (OrbitRendererDataNodeColor != null) OrbitRendererDataNodeColor.SetValue(data, s.NodeColor);
            else Log.Warn("Pool: OrbitRendererData.nodeColor not found by reflection; node colour left default.");
            PSystemManager.OrbitRendererDataCache[b] = data;

            // MapObject wiring (Kittopia Create step 7) and targets membership/order (depth-first after the parent).
            MapObject mo = b.MapObject;
            if (mo == null && b.scaledBody != null)
            {
                mo = b.scaledBody.GetComponent<ScaledMovement>();
                if (mo != null) { b.MapObject = mo; Log.Warn("Pool: " + Name(slot) + " MapObject was null; re-wired from ScaledMovement."); }
            }
            PlanetariumCamera cam = PlanetariumCamera.fetch;
            if (cam == null || mo == null || !visible) return;
            cam.targets.Remove(mo);
            int at = cam.targets.Count;
            CelestialBody parent = b.referenceBody;
            int pi = parent != null && parent.MapObject != null ? cam.targets.IndexOf(parent.MapObject) : -1;
            if (pi >= 0)
            {
                at = pi + 1;
                while (at < cam.targets.Count && cam.targets[at] != null && cam.targets[at].celestialBody != null &&
                       IsInSubtree(cam.targets[at].celestialBody, parent) && cam.targets[at].celestialBody != parent)
                    at++;
            }
            cam.targets.Insert(at, mo);
        }

        private static float stockMaxDistance;

        /// <summary>
        /// Recomputes PlanetariumCamera.maxDistance the way Kopernicus does at spawn: 3 x the largest apoapsis of the
        /// root's visible direct children, in scaled units, cast to float (07 §1.2, §6.3). Nobody else maintains it.
        /// Never below the stock value seen on the first call: with every slot hidden the map must zoom out as far as
        /// stock (the first M1 run showed 3 x Eeloo's apoapsis is 5.7e7, under stock's 1e8).
        /// </summary>
        public static void RecomputeMapLimits()
        {
            PlanetariumCamera cam = PlanetariumCamera.fetch;
            if (cam == null || FlightGlobals.Bodies == null || FlightGlobals.Bodies.Count == 0) return;
            if (stockMaxDistance <= 0f) stockMaxDistance = cam.maxDistance;
            CelestialBody root = FlightGlobals.Bodies[0];
            double max = root.Radius * 100.0;
            if (root.orbitingBodies != null)
                foreach (CelestialBody c in root.orbitingBodies)
                    if (c != null && c.orbit != null && c.gameObject.activeSelf)
                        max = Math.Max(max, c.orbit.semiMajorAxis * (1.0 + c.orbit.eccentricity));
            float factor = ScaledSpace.Instance != null ? ScaledSpace.Instance.scaleFactor : ScaledSpaceFactor;
            float before = cam.maxDistance;
            cam.maxDistance = Math.Max(stockMaxDistance, (float)(max * 3.0 / factor));
            if (Math.Abs(before - cam.maxDistance) > 1e-3f * Math.Max(1f, before))
                Log.Info("Pool: PlanetariumCamera.maxDistance " + before + " -> " + cam.maxDistance + " (max apoapsis " + F(max) + " m)");
        }

        // ------------------------------------------------------------------------------------------------
        // Helpers
        // ------------------------------------------------------------------------------------------------

        private static void SafeCBUpdate(CelestialBody b)
        {
            try { b.CBUpdate(); }
            catch (Exception e) { Log.Error("Pool: CBUpdate on " + b.bodyName + " threw: " + e); }
        }

        private static void ResetWarpLimits(CelestialBody b)
        {
            // Verified in M1 (quirk 18: NRE outside flight): resetTimeWarpLimits rewrites timeWarpAltitudeLimits, so ours
            // are put back (logged as "spec values restored").
            if (TimeWarp.fetch == null || b.timeWarpAltitudeLimits == null) return;
            float[] ours = (float[])b.timeWarpAltitudeLimits.Clone();
            try { b.resetTimeWarpLimits(); }
            catch (Exception e) { Log.Warn("Pool: resetTimeWarpLimits on " + b.bodyName + " threw: " + e.Message); return; }
            bool same = b.timeWarpAltitudeLimits != null && b.timeWarpAltitudeLimits.Length == ours.Length;
            for (int i = 0; same && i < ours.Length; i++) same = b.timeWarpAltitudeLimits[i] == ours[i];
            if (!same)
            {
                Log.Warn("Pool: resetTimeWarpLimits rewrote " + b.bodyName + "'s warp limits; spec values restored.");
                b.timeWarpAltitudeLimits = ours;
            }
        }

        private SlotState State(PoolSlot slot)
        {
            if (!states.TryGetValue(slot.Definition.Slot, out SlotState s))
            {
                s = new SlotState();
                states.Add(slot.Definition.Slot, s);
            }
            return s;
        }

        private static string Name(PoolSlot slot) => slot.Definition.InternalName;

        private static string F(double v) => v.ToString("G6", CultureInfo.InvariantCulture);

        /// <summary>Template values and runtime state of one slot.</summary>
        private sealed class SlotState
        {
            public bool Hidden;
            public double TemplateRadius;
            public double PqsRadius;
            public double MinOrbitalDistance;
            public bool TemplateHasAtmosphere;
            public Vector3 ScaledLocalScale = Vector3.one;
            public float ScaledColliderRadius;
            public Mesh TemplateScaledMesh;
            public Mesh GeneratedMesh;
            public AtmosphereFromGround Afg;
            public float AfgInner, AfgOuter;
            public PQSMod_CelestialBodyTransform Cbt;
            public double CbtDeactivate, CbtHqDeactivate;
            public float FadeStart, FadeEnd, FadeHqStart, FadeHqEnd;
            public PQSMod_VertexHeightMap[] HeightMaps;
            public double[] HeightMapDeformity;
            public PQSMod_VertexSimplexHeight Simplex;
            public PQSMod_VertexHeightNoise Noise;
            public PGTerrainMod TerrainMod;
            public List<PQSMod> DisabledTemplateMods;
            public bool TexturesCaptured;
            public Texture TemplateMainTex, TemplateBumpMap;
            public Texture2D GeneratedMainTex, GeneratedBumpMap;
            public int TemplateSeed;
            public OrbitRendererBase Renderer;
            public OrbitRendererBase.DrawMode DrawMode;
            public OrbitRendererBase.DrawIcons DrawIcons;
            public Color OrbitColor, NodeColor;
            public float LowerRatio, UpperRatio;
        }

        /// <summary>Accumulates per-phase timings for one log line.</summary>
        private sealed class PhaseTimer
        {
            private readonly Stopwatch sw = Stopwatch.StartNew();
            private readonly StringBuilder sb;
            private double last;

            public PhaseTimer(string what) => sb = new StringBuilder("timings " + what + ":");

            public void Mark(string phase)
            {
                double now = sw.Elapsed.TotalMilliseconds;
                sb.Append(' ').Append(phase).Append('=').Append((now - last).ToString("F2", CultureInfo.InvariantCulture)).Append("ms");
                last = now;
            }

            public override string ToString() => sb + " total=" + sw.Elapsed.TotalMilliseconds.ToString("F2", CultureInfo.InvariantCulture) + "ms";
        }
    }
}
