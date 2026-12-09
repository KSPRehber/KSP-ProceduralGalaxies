using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Surface;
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
                s.Fader = b.scaledBody.GetComponent<ScaledSpaceFader>();
                if (s.Fader != null)
                {
                    s.FaderStart = s.Fader.fadeStart;
                    s.FaderEnd = s.Fader.fadeEnd;
                    s.FaderHqStart = s.Fader.highQualityShaderFadeStart;
                    s.FaderHqEnd = s.Fader.highQualityShaderFadeEnd;
                }
            }

            AtmosphereFromGround afg = b.afg != null ? b.afg : (b.scaledBody != null ? b.scaledBody.GetComponentInChildren<AtmosphereFromGround>(true) : null);
            s.Afg = afg;
            if (afg != null)
            {
                s.AfgScaleToApply = afg.scaleToApply;
                s.AfgWaveLength = afg.waveLength;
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

                s.Terrain = pqs.GetComponentInChildren<PGTerrainMod>(true);
                s.Scatter = pqs.GetComponentInChildren<PGScatterMod>(true);
                s.Pebbles = pqs.GetComponentInChildren<PGPebbleMod>(true);
                s.Rocks = pqs.GetComponentInChildren<PGRockMod>(true);
                s.Glow = pqs.GetComponentInChildren<PGGlowMod>(true);
                if (s.Terrain == null) Log.Error("Pool: " + Name(slot) + " has no terrain mod; its surface stays a smooth sphere.");
                s.TemplateOcean = b.ocean;
                s.TemplateBiomeMap = b.BiomeMap;
            }

            // Orbit line baseline. There is no orbit renderer yet at startup: MapView.CreateOrbitRenderers adds a fresh one in
            // every map scene, and its Start reads colour and zoom range from PSystemManager.OrbitRendererDataCache, which
            // stock SpawnBody filled from the prefab's renderer. Take the baseline from that entry. (Before P5 step 4 it was
            // read from the missing renderer, so every re-skin wrote a black, zero-range entry and pool orbits never drew.)
            OrbitRendererData cached;
            if (PSystemManager.OrbitRendererDataCache != null && PSystemManager.OrbitRendererDataCache.TryGetValue(b, out cached) &&
                cached != null && cached.upperCamVsSmaRatio > cached.lowerCamVsSmaRatio)
            {
                s.OrbitColor = cached.orbitColor;
                s.NodeColor = OrbitRendererDataNodeColor != null ? (Color)OrbitRendererDataNodeColor.GetValue(cached) : cached.orbitColor;
                s.LowerRatio = cached.lowerCamVsSmaRatio;
                s.UpperRatio = cached.upperCamVsSmaRatio;
            }
            else
            {
                // OrbitRendererBase field defaults.
                s.NodeColor = Color.grey;
                s.OrbitColor = (Color.grey * 0.5f).A(1f);
                s.LowerRatio = 0.03f;
                s.UpperRatio = 25f;
                Log.Warn("Pool: " + Name(slot) + " has no usable orbit renderer cache entry; orbit line uses stock defaults.");
            }
            OrbitRendererBase r = RendererOf(b);
            s.DrawMode = r != null ? r.drawMode : OrbitRendererBase.DrawMode.REDRAW_AND_RECALCULATE;
            s.DrawIcons = r != null ? r.drawIcons : OrbitRendererBase.DrawIcons.ALL;

            Log.Info("Pool: baseline " + Name(slot) + " R=" + F(s.TemplateRadius) + " pqsR=" + F(s.PqsRadius) +
                     " terrainMod=" + (s.Terrain != null) +
                     " afg=" + (afg != null) + " scale=" + s.ScaledLocalScale + " drawMode=" + s.DrawMode);
        }

        // ------------------------------------------------------------------------------------------------
        // Apply
        // ------------------------------------------------------------------------------------------------

        public void Apply(PoolSlot slot, KspBodySpec spec)
        {
            SlotApply a = BeginApply(slot, spec);
            ApplyScaledStage(a);
            FinishApply(a);
        }

        /// <summary>
        /// One slot's apply in three stages (double pool step 7, <c>Swap.SplitLoad</c>): <see cref="BeginApply"/> (steps 1-10:
        /// the body, its physics, its parent, unpark and the PQS rebuild), <see cref="ApplyScaledStage"/> (11, the scaled mesh)
        /// and <see cref="FinishApply"/> (12-14: names, map caches, final). <see cref="Apply"/> runs the three in one call, in the
        /// same order as before. The split load runs them in separate frames: a solid body costs 27-31 ms in one (PQS 8-11 ms,
        /// scaled mesh about 13.5 ms, map caches 3.5-5 ms; KSP.log of 2026-12-06, S717 into group 1).
        /// <para>After <see cref="BeginApply"/> the body's physics is complete (radius, GM, orbit, SOI, shown, PQS). What is left
        /// is drawing and bookkeeping: the scaled mesh and its scale, the display name, the orbit line's colours, the map's zoom
        /// limit, a star's child orbits re-initialised from its new GM (its children are other slots of the group, which hold
        /// no vessels while a split load runs), warp limits, the collider guard's rebuild (the split load asks for one at the end
        /// of every frame that showed a slot) and <c>slot.CurrentId</c>. The stages run in order, one slot at a time: a moon's
        /// parent must be finished (its <c>CurrentId</c> set) before the moon begins.</para>
        /// </summary>
        internal sealed class SlotApply
        {
            internal SlotApply(PoolSlot slot, KspBodySpec spec, string what)
            {
                Slot = slot;
                Spec = spec;
                Phase = new PhaseTimer(what);
            }

            internal readonly PoolSlot Slot;
            internal readonly KspBodySpec Spec;
            internal readonly PhaseTimer Phase;
            internal SlotState S;
            internal double Ratio, Radius, RebuildMs, MeshMs;
            internal CelestialBody Parent;
            internal bool IsProxy;

            /// <summary>1 after <see cref="BeginApply"/>, 2 after <see cref="ApplyScaledStage"/>, 3 after <see cref="FinishApply"/>.</summary>
            internal int Stage;

            /// <summary>Main-thread time spent in the stages so far (the time between them is not counted).</summary>
            internal double WorkMs => Phase.ElapsedMs;
        }

        /// <summary>Steps 1-10 of <see cref="Apply"/> (see <see cref="SlotApply"/>). Throws as Apply does.</summary>
        internal SlotApply BeginApply(PoolSlot slot, KspBodySpec spec)
        {
            if (slot == null) throw new ArgumentNullException(nameof(slot));
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            CelestialBody b = slot.Body;
            if (b == null) throw new InvalidOperationException("Pool slot " + slot.Definition.InternalName + " has no live body (injection failed?).");
            DormantGroups.WakeSlot(slot); // the re-skin sets every component as it wants; the manager puts them to sleep again
            SlotState s = State(slot);
            var a = new SlotApply(slot, spec, Name(slot) + " Apply " + spec.Id) { S = s };
            PhaseTimer phase = a.Phase;

            // 1. Guard ------------------------------------------------------------------------------------
            CheckQuiet(slot, "Apply");
            bool isProxy = slot.Definition.Role == SlotRole.ProxyStar;
            if (slot.Definition.IsStar != spec.IsStar)
                Log.Warn("Pool: " + Name(slot) + " role " + slot.Definition.Role + " receives spec role " + spec.Role + ".");
            phase.Mark("guard");

            // 2. Radius and gravity: Radius first; GM authoritative, the rest derived from it -----------------
            double radius = spec.RadiusM;
            if (!slot.Definition.IsStar && radius < MinScaledRadiusM)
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
            if (s.Fader != null)
            {
                // Scaled-space fade distances are metres from the surface; they follow the radius like planetFade (research 16 §2.1).
                s.Fader.fadeStart = (float)(s.FaderStart * ratio);
                s.Fader.fadeEnd = (float)(s.FaderEnd * ratio);
                if (s.FaderHqStart > 0) s.Fader.highQualityShaderFadeStart = (float)(s.FaderHqStart * ratio);
                if (s.FaderHqEnd > 0) s.Fader.highQualityShaderFadeEnd = (float)(s.FaderHqEnd * ratio);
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
            a.RebuildMs = ApplyPqs(slot, s, spec, ratio);
            phase.Mark("PQS");

            a.Ratio = ratio;
            a.Radius = radius;
            a.Parent = parent;
            a.IsProxy = isProxy;
            a.Stage = 1;
            phase.Pause();
            return a;
        }

        /// <summary>Step 11 of <see cref="Apply"/>: the scaled mesh at the new radius (see <see cref="SlotApply"/>).</summary>
        internal void ApplyScaledStage(SlotApply a)
        {
            if (a == null || a.Stage != 1) throw new InvalidOperationException("Pool: the scaled-mesh stage needs a begun apply.");
            a.Phase.Resume();
            DormantGroups.WakeSlot(a.Slot);
            // 11. Scaled mesh ---------------------------------------------------------------------------------
            a.MeshMs = ApplyScaled(a.Slot, a.S, a.Ratio);
            a.Phase.Mark("scaled mesh");
            a.Stage = 2;
            a.Phase.Pause();
        }

        /// <summary>Steps 12-14 of <see cref="Apply"/>: names, map caches, final (see <see cref="SlotApply"/>).</summary>
        internal void FinishApply(SlotApply a)
        {
            if (a == null || a.Stage != 2) throw new InvalidOperationException("Pool: the final stage needs the scaled-mesh stage first.");
            a.Phase.Resume();
            PoolSlot slot = a.Slot;
            KspBodySpec spec = a.Spec;
            SlotState s = a.S;
            CelestialBody b = slot.Body;
            PhaseTimer phase = a.Phase;
            double radius = a.Radius, rebuildMs = a.RebuildMs, meshMs = a.MeshMs;
            bool isProxy = a.IsProxy;
            DormantGroups.WakeSlot(slot);

            // 12. Display name only (C3: bodyName / name / transform.name stay PGSlotNN) ----------------------
            string display = string.IsNullOrEmpty(spec.DisplayName) ? slot.Definition.InternalName : spec.DisplayName;
            if (!display.Contains("^")) display += "^N";
            b.bodyDisplayName = display;
            b.bodyAdjectiveDisplayName = display;
            if (b.bodyName != slot.Definition.InternalName)
                Log.Error("Pool: " + Name(slot) + " bodyName drifted to '" + b.bodyName + "'.");
            phase.Mark("names");

            // 13. Map caches ----------------------------------------------------------------------------------
            RefreshMap(slot, s, true, spec);
            RecomputeMapLimits();
            phase.Mark("map caches");

            // 14. Final --------------------------------------------------------------------------------------
            if (isProxy) ReinitChildOrbits(b);
            SafeCBUpdate(b);
            ResetWarpLimits(b);
            FarColliderGuard.Rebuild(); // deferred to the end while a whole system is applied
            slot.CurrentId = spec.Id;
            // Scaled-space textures follow from the same field, built off the main thread (step 5).
            if (s.HasPending && s.PendingField != null) ScaledLooks.Request(slot, spec, s.PendingField);
            else if (slot.Definition.Role == SlotRole.GiantPlanet && !spec.HasSolidSurface) ScaledLooks.RequestGiant(slot, spec);
            else if (slot.Definition.IsStar && spec.Star != null) ScaledLooks.RecolorStar(slot, spec);
            else ScaledLooks.Restore(slot);
            PlanetRings.Apply(slot, spec); // after the scaled mesh and its scale (step 7)
            s.HasPending = false;
            s.PendingField = null;
            s.PendingScaledVertices = null;
            s.PendingMedian = s.PendingMax = 0;
            phase.Mark("final");

            Log.Info("Pool: Apply " + Name(slot) + " <- " + spec.Id + " '" + spec.DisplayName + "' R=" + F(radius) + " GM=" + F(spec.GravParameter) +
                     " SOI=" + F(b.sphereOfInfluence) + " ref=" + (b.referenceBody != null ? b.referenceBody.bodyName : "null") +
                     " RebuildSphere=" + rebuildMs.ToString("F1", CultureInfo.InvariantCulture) + " ms scaledMesh=" +
                     meshMs.ToString("F1", CultureInfo.InvariantCulture) + " ms total=" + phase.ElapsedMs.ToString("F1", CultureInfo.InvariantCulture) + " ms");
            Log.Info("Pool: " + phase);
            a.Stage = 3;
            phase.Pause();
        }

        /// <summary>
        /// Forgets terrain handed to <paramref name="slot"/> by <see cref="PrepareTerrain"/> and not used yet. A split load that
        /// stops before a slot's apply finishes calls it, so a later apply of that slot (another system) never takes this
        /// system's ground.
        /// </summary>
        internal void DropPrepared(PoolSlot slot)
        {
            if (slot == null) return;
            SlotState s = State(slot);
            s.HasPending = false;
            s.PendingField = null;
            s.PendingScaledVertices = null;
            s.PendingMedian = s.PendingMax = 0;
        }

        // ------------------------------------------------------------------------------------------------
        // Park
        // ------------------------------------------------------------------------------------------------

        public void Park(PoolSlot slot)
        {
            if (slot == null) throw new ArgumentNullException(nameof(slot));
            CelestialBody b = slot.Body;
            if (b == null) throw new InvalidOperationException("Pool slot " + slot.Definition.InternalName + " has no live body.");
            DormantGroups.WakeSlot(slot);
            SlotState s = State(slot);
            var phase = new PhaseTimer(Name(slot) + " Park");

            CheckQuiet(slot, "Park");

            // Children first (R10, Kittopia refuses bodies that still have moons): the slots that orbit this one now, which
            // for a moon slot is the planet it was re-parented to, not its layout parent.
            foreach (PoolSlot child in PoolRegistry.Slots)
                if (child != slot && child.Body != null && !State(child).Hidden && child.Body.referenceBody == b)
                    Park(child);
            phase.Mark("children");

            PlanetRings.Remove(slot);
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
            // Say what it is in any list that still shows it (bodyName stays PGSlotNN, C3); Apply puts the shown body's name back.
            b.bodyDisplayName = NonTravelBodies.UnusedName(slot.Definition);
            b.bodyAdjectiveDisplayName = b.bodyDisplayName;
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
                else EnforceMapLooks(slot);
            }
        }

        /// <summary>
        /// A shown slot's orbit in KSP's map: its icon only, and no line for the ProxyStar (see RefreshMap). Re-applied on
        /// every scene: a system applied while a save loads can precede the scene's orbit renderers, which then come up
        /// with stock's defaults (seen in game: the ProxyStar's line around Kerbol was back after loading a save).
        /// </summary>
        private static void EnforceMapLooks(PoolSlot slot)
        {
            OrbitRendererBase r = RendererOf(slot.Body);
            if (r == null) return;
            r.drawIcons = OrbitRendererBase.DrawIcons.OBJ;
            if (slot.Definition.Role == SlotRole.ProxyStar && r.drawMode != OrbitRendererBase.DrawMode.OFF)
            {
                r.drawMode = OrbitRendererBase.DrawMode.OFF;
                Log.Info("Pool: " + Name(slot) + " orbit line around Kerbol hidden again for this scene.");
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
                // The flight reflection probe uses any non-null afg, active or not (research 16 §1.2).
                b.afg = null;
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

            // Latitude, day, season and orbit offsets (research 12 §5); without them the template's (Duna's) stay.
            KspTemperatureOffsets t = atm.TemperatureOffsets;
            if (t != null)
            {
                b.latitudeTemperatureBiasCurve = BuildCurve(t.LatitudeBias);
                b.latitudeTemperatureSunMultCurve = BuildCurve(t.LatitudeSunMult);
                b.axialTemperatureSunBiasCurve = BuildCurve(t.AxialSunBias);
                b.axialTemperatureSunMultCurve = BuildCurve(t.AxialSunMult);
                b.atmosphereTemperatureSunMultCurve = BuildCurve(t.AltitudeSunMult);
                b.eccentricityTemperatureBiasCurve = BuildCurve(t.EccentricityBias);
            }

            AtmosphereFromGround afg = s.Afg;
            if (afg == null) return;
            if (!afg.gameObject.activeSelf) afg.gameObject.SetActive(true);
            b.afg = afg;

            // The glow shell: scaleToApply sets its size, waveLength its colour. Writing the radii does nothing: the shader
            // gets them from UpdateAtmosphere(true), which recomputes every radius from the body radius (research 16 §5.5,
            // measured in P3 step 0: the shader kept Duna's shell until this call).
            AtmosphereLook look = spec.Appearance?.Atmosphere;
            afg.scaleToApply = look != null ? (float)look.ScaleToApply : s.AfgScaleToApply;
            afg.waveLength = look != null
                ? new Color((float)look.WaveLengthR, (float)look.WaveLengthG, (float)look.WaveLengthB, s.AfgWaveLength.a)
                : s.AfgWaveLength;
            if (afg.doScale && afg.scaleToApply > 0) afg.transform.localScale = Vector3.one * afg.scaleToApply;
            if (afg.KrESun != 0) // Start has run: it sets the scattering constants and the fields UpdateAtmosphere uses
            {
                try { afg.UpdateAtmosphere(true); }
                catch (Exception e) { Log.Error("Pool: " + Name(slot) + " AFG update failed: " + e.Message); }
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

            // The parent in the slot's own group: a system's bodies never span groups. DP4 keeps the system out of the other
            // group, so this is the slot a global search would find; searching the group alone means a mistake elsewhere
            // can never parent a body across groups.
            PoolSlot p = null;
            if (spec.Parent != null) p = PoolRegistry.FindShowing(spec.Parent, slot.Definition.Group);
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
            {
                string msg = "Pool: " + Name(slot) + " orbits " + p.Definition.InternalName + " (layout parent " + slot.Definition.ParentSlot + ").";
                if (slot.Definition.Role == SlotRole.Moon) Log.Info(msg);
                else Log.Warn(msg);
            }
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
                // 4e12 m for every star, the galactic centre's 5e13 m exception (deep-sky plan DS11, flying plan FD20).
                double cap = PoolLayout.ProxySphereOfInfluenceFor(spec.Id);
                if (!(soi > 0) || soi > cap)
                {
                    Log.Warn("Pool: ProxyStar SOI " + F(soi) + " clamped to " + F(cap) + ".");
                    soi = cap;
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
            // Child spheres (an ocean) sit at sea level, which is the body radius (research 15 §3.4).
            foreach (PQS child in pqs.GetComponentsInChildren<PQS>(true))
                if (child != pqs) child.radius = b.Radius;

            // The terrain: the field prepared for this body (stored surface, or regenerated), or a smooth sphere.
            TerrainField field = s.HasPending ? s.PendingField : null;
            if (!s.HasPending && spec.HasSolidSurface)
                Log.Warn("Pool: " + Name(slot) + " applied without prepared terrain; its surface is a smooth sphere.");
            if (s.Terrain != null) s.Terrain.Field = field;
            // Rock fields (looks B5 step 7) draw boulders too: the stock-boulder scatter (P5 step 8) stays off where they do.
            bool rockFields = s.Rocks != null && PGRockMod.Covers(field);
            if (s.Scatter != null) s.Scatter.Configure(rockFields ? null : field, Name(slot));
            if (s.Pebbles != null) s.Pebbles.Configure(field, Name(slot)); // near scatter (looks B5 step 6)
            if (s.Rocks != null) s.Rocks.Configure(field, Name(slot));
            if (s.Glow != null) s.Glow.Configure(field, Name(slot));       // lava glow close up (P5 step 9)
            // Biomes from the same field (step 6); without a field the template's map stays.
            SetBiomeMap(slot, s, field != null ? PGBiomeMap.Create(field, Name(slot)) : null);
            // Buoyancy, splashes and contracts read this flag; the ocean sphere only draws the water (research 15 §5).
            b.ocean = s.TemplateOcean && (field == null || field.Spec.HasOcean);
            // Close-up ground detail from a donor stock body by kind (P5 step 1); before RebuildSphere hands it to the quads.
            if (field != null)
                SlotTerrainMaterials.Apply(pqs, s.TerrainMaterials, SlotTerrainMaterials.DonorFor(field.Spec, spec.Atmosphere != null), spec, Name(slot));
            else SlotTerrainMaterials.Restore(pqs, s.TerrainMaterials);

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
            Log.Info("Pool: RebuildSphere " + Name(slot) + " = " + ms.ToString("F2", CultureInfo.InvariantCulture) + " ms (R " + F(pqs.radius) +
                     ", terrain " + (field != null ? field.Spec.Kind + " " + F(field.Spec.MinHeightM) + ".." + F(field.Spec.MaxHeightM) + " m" : "smooth") + ")");
            return ms;
        }

        private double ApplyScaled(PoolSlot slot, SlotState s, double ratio)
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

            Vector3[] shaped = s.HasPending ? s.PendingScaledVertices : null;
            Mesh mesh = BuildScaledMesh(slot, reference, shaped);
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
            // The vertex radii a cloud shell is sized from (CloudLayerScaled): measured on the terrain worker for a shaped mesh,
            // the reference sphere's otherwise; in this mesh's units.
            bool isShaped = shaped != null && shaped.Length == mesh.vertexCount && s.PendingMedian > 0;
            float unit = meshRadius / ReferenceMeshRadius;
            if (isShaped)
            {
                s.ShellMedian = s.PendingMedian * unit;
                s.ShellMax = s.PendingMax * unit;
            }
            else if (referenceMedian > 0 && reference == cachedReference)
            {
                s.ShellMedian = referenceMedian * unit;
                s.ShellMax = referenceMax * unit;
            }
            else s.ShellMedian = s.ShellMax = 0;

            // Verified in stock prefabs (research 16 §2.1): mesh radius × localScale = R / 6000 (1000-unit mesh, scale R / 6e6);
            // the Sun is the one exception, drawn at 0.917 R.
            float scale = (float)(b.Radius / ReferenceRadiusM * (ReferenceMeshRadius / meshRadius));
            scaled.transform.localScale = new Vector3(scale, scale, scale);
            var col = scaled.GetComponent<SphereCollider>();
            if (col != null) col.radius = meshRadius;
            if (s.Afg != null && meshRadius != ReferenceMeshRadius)
                Log.Warn("Pool: " + Name(slot) + " uses a unit scaled mesh; its AFG shell mesh was not rescaled.");

            double ms = sw.Elapsed.TotalMilliseconds;
            Log.Info("Pool: M1 cost scaled mesh " + Name(slot) + " = " + ms.ToString("F2", CultureInfo.InvariantCulture) + " ms (" + mesh.vertexCount + " verts, scale " + scale + ")");
            return ms;
        }

        /// <summary>
        /// The scaled-space mesh: the reference geosphere's triangles and UVs with vertices from
        /// <paramref name="vertices"/> (built off the main thread from the body's terrain field, see
        /// <c>Swap.TerrainPrep</c>), or the smooth reference sphere when there are none.
        /// </summary>
        private static Mesh cachedReference;
        private static int[] cachedTriangles;
        private static Vector2[] cachedUv;
        private static Vector3[] cachedNormals;
        private static Vector4[] cachedTangents;

        /// <summary>
        /// The reference geosphere's triangles and UVs when <paramref name="mesh"/> is a scaled mesh this class built from it
        /// (same topology), so a cloud shell can reuse them instead of copying them out of the mesh (each getter copies);
        /// false for any other mesh. Read only; main thread.
        /// </summary>
        internal static bool ReferenceTopology(Mesh mesh, out int[] triangles, out Vector2[] uv)
        {
            bool ours = mesh != null && cachedReference != null && cachedTriangles != null && cachedUv != null &&
                        mesh.vertexCount == cachedReference.vertexCount && mesh.name != null && mesh.name.EndsWith("_scaled", StringComparison.Ordinal);
            triangles = ours ? cachedTriangles : null;
            uv = ours ? cachedUv : null;
            return ours;
        }

        private static Mesh BuildScaledMesh(PoolSlot slot, Mesh reference, Vector3[] vertices)
        {
            var mesh = new Mesh();
            if (reference.vertexCount > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32; // before triangles
            bool shaped = vertices != null && vertices.Length == reference.vertexCount;
            if (reference != cachedReference)
            {
                // Mesh getters copy: read the reference's arrays once, not once per body.
                cachedReference = reference;
                cachedTriangles = reference.triangles;
                cachedUv = reference.uv;
                cachedNormals = reference.normals;
                cachedTangents = reference.tangents;
            }
            mesh.vertices = shaped ? vertices : reference.vertices;
            mesh.triangles = cachedTriangles;
            mesh.uv = cachedUv;
            mesh.name = slot.Definition.InternalName + "_scaled";
            if (shaped)
            {
                mesh.RecalculateNormals();
                mesh.RecalculateTangents();
            }
            else
            {
                mesh.normals = cachedNormals;
                mesh.tangents = cachedTangents;
            }
            mesh.RecalculateBounds();
            return mesh;
        }

        // ------------------------------------------------------------------------------------------------
        // Terrain preparation
        // ------------------------------------------------------------------------------------------------

        /// <summary>
        /// Hands the next <see cref="Apply"/> of <paramref name="slot"/> its terrain field and its scaled-mesh vertices
        /// (both may be null: a smooth sphere). Main thread.
        /// </summary>
        internal void PrepareTerrain(PoolSlot slot, TerrainField field, Vector3[] scaledVertices) => PrepareTerrain(slot, field, scaledVertices, 0, 0);

        /// <summary>
        /// As above, with the median and largest length of <paramref name="scaledVertices"/> (measured on the worker that made
        /// them), which size the body's cloud shells without sorting 16,000 lengths on the main thread (<see cref="ShellRadii"/>).
        /// </summary>
        internal void PrepareTerrain(PoolSlot slot, TerrainField field, Vector3[] scaledVertices, float median, float max)
        {
            SlotState s = State(slot);
            s.PendingField = field;
            s.PendingScaledVertices = scaledVertices;
            s.PendingMedian = scaledVertices != null ? median : 0;
            s.PendingMax = scaledVertices != null ? max : 0;
            s.HasPending = true;
        }

        /// <summary>The median and largest length of <paramref name="v"/>'s vectors (pure: worker threads).</summary>
        internal static void LengthStats(Vector3[] v, out float median, out float max)
        {
            median = max = 0;
            if (v == null || v.Length == 0) return;
            var lengths = new float[v.Length];
            for (int i = 0; i < v.Length; i++) lengths[i] = (float)Math.Sqrt(v[i].x * v[i].x + v[i].y * v[i].y + v[i].z * v[i].z);
            Array.Sort(lengths);
            median = lengths[lengths.Length / 2];
            max = lengths[lengths.Length - 1];
        }

        /// <summary>
        /// The median and largest vertex length of <paramref name="slot"/>'s scaled mesh when it is <paramref name="mesh"/> (ours,
        /// applied by <see cref="ApplyScaled"/>), in the mesh's units; false otherwise (the caller measures the mesh itself).
        /// </summary>
        internal bool ShellRadii(PoolSlot slot, Mesh mesh, out float median, out float max)
        {
            median = max = 0;
            if (slot == null || mesh == null) return false;
            SlotState s = State(slot);
            if (s.GeneratedMesh != mesh || !(s.ShellMedian > 0)) return false;
            median = s.ShellMedian;
            max = s.ShellMax;
            return true;
        }

        /// <summary>Installs <paramref name="map"/> (null: the template's) and destroys the generated map it replaces.</summary>
        private static void SetBiomeMap(PoolSlot slot, SlotState s, PGBiomeMap map)
        {
            CelestialBody b = slot.Body;
            if (b.BiomeMap is PGBiomeMap old && old != map) UnityEngine.Object.Destroy(old);
            b.BiomeMap = map != null ? map : s.TemplateBiomeMap;
        }

        /// <summary>Unit directions of the reference geosphere's vertices, read once on the main thread for worker jobs.</summary>
        internal Vector3[] ReferenceDirections()
        {
            if (referenceDirections == null && ReferenceGeosphere != null)
            {
                Vector3[] v = ReferenceGeosphere.vertices;
                LengthStats(v, out referenceMedian, out referenceMax);
                for (int i = 0; i < v.Length; i++) v[i] = v[i].normalized;
                referenceDirections = v;
            }
            return referenceDirections;
        }

        private Vector3[] referenceDirections;
        private static float referenceMedian, referenceMax;

        /// <summary>
        /// Subdivision levels to add to a slot sphere's preset (negative: remove): log2 of the slot's radius over its
        /// template's, so vertex spacing stays near the template's. <paramref name="pqsName"/> is a slot PQS name
        /// ("PGSlot05", "PGSlot10Ocean").
        /// </summary>
        internal static int LevelShiftFor(string pqsName)
        {
            if (pqsName == null || !pqsName.StartsWith("PGSlot", StringComparison.Ordinal) || pqsName.Length < 8) return 0;
            if (!int.TryParse(pqsName.Substring(6, 2), NumberStyles.None, CultureInfo.InvariantCulture, out int index)) return 0;
            PoolSlot slot = PoolRegistry.Get(index);
            if (slot?.Body == null) return 0;
            SlotState s = PoolInjector.Reskinner.State(slot);
            if (!(s.TemplateRadius > 0) || !(slot.Body.Radius > 0)) return 0;
            return (int)Math.Round(Math.Log(slot.Body.Radius / s.TemplateRadius, 2));
        }

        // ------------------------------------------------------------------------------------------------
        // Show / hide (research 01 §3.1 Kittopia Delete recipe, reversed for unpark)
        // ------------------------------------------------------------------------------------------------

        private void Hide(PoolSlot slot)
        {
            CelestialBody b = slot.Body;
            SlotState s = State(slot);
            if (s.Scatter != null) s.Scatter.Configure(null, Name(slot)); // no rocks on a parked slot
            if (s.Pebbles != null) s.Pebbles.Configure(null, Name(slot));
            if (s.Rocks != null) s.Rocks.Configure(null, Name(slot));
            if (s.Glow != null) s.Glow.Configure(null, Name(slot));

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
            OrbitRendererBase r = RendererOf(b);
            if (r != null)
            {
                r.drawMode = OrbitRendererBase.DrawMode.OFF;
                r.drawIcons = OrbitRendererBase.DrawIcons.NONE;
                HideMapDrawing(r);
            }

            // "Nothing finds it as a main body any more."
            b.sphereOfInfluence = 0;
            b.hillSphere = 0;

            ScaledLooks.Restore(slot);
            SetBiomeMap(slot, s, null);
            if (b.pqsController != null) SlotTerrainMaterials.Restore(b.pqsController, s.TerrainMaterials);
            // Give back the generated scaled mesh (about 2 MB each, research 17 §5): the template's shared mesh returns.
            if (s.GeneratedMesh != null && b.scaledBody != null)
            {
                var mf = b.scaledBody.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh == s.GeneratedMesh && s.TemplateScaledMesh != null) mf.sharedMesh = s.TemplateScaledMesh;
                UnityEngine.Object.Destroy(s.GeneratedMesh);
                s.GeneratedMesh = null;
                s.ShellMedian = s.ShellMax = 0;
            }

            // Colliders: hidden through GameObject state only (FarColliderGuard owns Collider.enabled).
            if (b.scaledBody != null) b.scaledBody.SetActive(false);
            b.gameObject.SetActive(false);
            SyncPqsArray(slot, false);
            s.Hidden = true;
            Log.Info("Pool: hid " + Name(slot) + " (index " + b.flightGlobalsIndex + ")");
        }

        /// <summary>
        /// Takes a hidden body's orbit line and map icons off the screen. Stock's orbit lines are Vectrosity lines drawn in
        /// screen space, and its map icons UI objects; only the renderer's own LateUpdate switches them off (OrbitRenderer
        /// sets <c>OrbitLine.active</c> each frame, DrawNodes hides the icons). A body hidden here goes inactive in the same
        /// frame, so its line and icon kept their last pixels for the rest of the scene, whatever the camera did (owner,
        /// 2026-12-05: a second set of orbits over the home system in the Tracking Station after systems were swapped
        /// there). Same cause as <see cref="ProxyOrbitLine"/>. Call after <c>drawIcons</c> is NONE. When the body is shown
        /// again its renderer brings both back itself. Returns whether the line was on.
        /// </summary>
        internal static bool HideMapDrawing(OrbitRendererBase r)
        {
            bool was = r.OrbitLine != null && r.OrbitLine.active;
            if (was) r.OrbitLine.active = false;
            try { DrawNodes?.Invoke(r, null); }
            catch (Exception e) { Log.Warn("Pool: hiding map icons of " + r.name + " threw: " + (e.InnerException ?? e)); }
            return was;
        }

        private static readonly System.Reflection.MethodInfo DrawNodes =
            typeof(OrbitRendererBase).GetMethod("DrawNodes", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        private void EnforceHidden(PoolSlot slot, SlotState s)
        {
            CelestialBody b = slot.Body;
            var back = new StringBuilder();
            PlanetariumCamera cam = PlanetariumCamera.fetch;
            if (cam != null && b.MapObject != null && cam.targets.Remove(b.MapObject)) back.Append("targets ");
            if (b.orbitDriver != null && Planetarium.Orbits.Remove(b.orbitDriver)) back.Append("Planetarium.Orbits ");
            foreach (CelestialBody other in FlightGlobals.Bodies)
                if (other.orbitingBodies != null && other.orbitingBodies.Remove(b)) back.Append("orbitingBodies(" + other.bodyName + ") ");
            OrbitRendererBase live = RendererOf(b);
            if (live != null && live.drawMode != OrbitRendererBase.DrawMode.OFF)
            {
                live.drawMode = OrbitRendererBase.DrawMode.OFF;
                live.drawIcons = OrbitRendererBase.DrawIcons.NONE;
                back.Append("renderer ");
            }
            if (live != null && live.OrbitLine != null && live.OrbitLine.active && HideMapDrawing(live)) back.Append("line ");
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

        /// <summary>
        /// The body's orbit renderer in the current scene, or null. MapView adds a new one in every map scene, so it is
        /// looked up each time rather than kept.
        /// </summary>
        internal static OrbitRendererBase RendererOf(CelestialBody b)
        {
            OrbitDriver d = b.orbitDriver;
            if (d == null) return null;
            if (d.Renderer != null) return d.Renderer;
            return d.GetComponent<OrbitRendererBase>();
        }

        /// <summary>
        /// Orbit line colours for a skin. A body with a surface takes the hue of its palette's mid colour; others (giants,
        /// companion stars) a hue from their id. Saturation is kept between 0.35 and 0.75 at full brightness, so the
        /// mostly grey rock palettes still give lines that tell bodies apart. The line is half the node colour, as stock
        /// <c>OrbitRendererBase.SetColor</c> does. Stars without an orbit spec keep the template's colours.
        /// </summary>
        private static void OrbitColors(SlotState s, KspBodySpec spec, out Color node, out Color line)
        {
            node = s.NodeColor;
            line = s.OrbitColor;
            if (spec == null || spec.Orbit == null) return;
            node = BodyColor(spec);
            line = (node * 0.5f).A(1f);
        }

        /// <summary>
        /// A generated body's map colour (orbit lines, map markers): the hue of its surface palette's mid colour, or one from
        /// its id for bodies without a surface, saturation 0.35–0.75 at full brightness. Shared by stock map view and the
        /// galaxy map so a body has one colour everywhere.
        /// </summary>
        internal static Color BodyColor(KspBodySpec spec)
        {
            SurfaceSpec surface = spec.Appearance != null ? spec.Appearance.Surface : null;
            float h, sat, v;
            if (surface != null)
            {
                SurfaceColor c = surface.MidColor;
                Color.RGBToHSV(new Color((float)c.R, (float)c.G, (float)c.B), out h, out sat, out v);
                sat = Mathf.Clamp(sat * 2f, 0.35f, 0.75f);
            }
            else
            {
                // FNV-1a over the id text: stable across runs (presentation only, not generation).
                uint hash = 2166136261;
                foreach (char ch in spec.Id.ToString()) { hash ^= ch; hash *= 16777619; }
                h = (hash % 360u) / 360f;
                sat = 0.5f;
            }
            return Color.HSVToRGB(h, sat, 1f);
        }

        private static void RefreshMap(PoolSlot slot, SlotState s, bool visible, KspBodySpec spec)
        {
            CelestialBody b = slot.Body;
            Color node, line;
            OrbitColors(s, spec, out node, out line);
            OrbitRendererBase r = RendererOf(b);
            if (r != null)
            {
                r.orbitColor = line;
                r.nodeColor = node;
                r.lowerCamVsSmaRatio = s.LowerRatio;
                r.upperCamVsSmaRatio = s.UpperRatio;
                if (visible)
                {
                    // The ProxyStar's orbit around Kerbol is how the pool places a system, not part of it: no line (owner:
                    // "this star system's orbiting a space center"; zoomed out, Kerbol and the KSC marker coincide). Its
                    // icon still draws: OrbitRendererBase draws nodes whatever the line mode.
                    bool proxy = slot.Definition.Role == SlotRole.ProxyStar;
                    r.drawMode = proxy ? OrbitRendererBase.DrawMode.OFF
                        : s.DrawMode == OrbitRendererBase.DrawMode.OFF ? OrbitRendererBase.DrawMode.REDRAW_AND_RECALCULATE : s.DrawMode;
                    // Bodies show their icon only, as stock's do (OrbitRendererBase's default OBJ). ALL added Ap, Pe, AN and DN
                    // markers to every orbit (owner: "so many asc and desc nodes").
                    r.drawIcons = OrbitRendererBase.DrawIcons.OBJ;
                }
                try { r.RefreshMapObject(); }
                catch (Exception e) { Log.Warn("Pool: RefreshMapObject on " + Name(slot) + " threw: " + e.Message); }
            }

            // 07 §1.4: update the cache entry, not only the live renderer. Whether stock re-reads it is UNVERIFIED.
            var data = new OrbitRendererData(b)
            {
                orbitColor = line,
                lowerCamVsSmaRatio = s.LowerRatio,
                upperCamVsSmaRatio = s.UpperRatio,
            };
            if (OrbitRendererDataNodeColor != null) OrbitRendererDataNodeColor.SetValue(data, node);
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
        /// root's visible direct children, in scaled units, cast to float (07 §1.2, §6.3). Nobody else maintains it. A pool
        /// star counts through its own children's orbits, not its placement orbit around Kerbol.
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
            // With the moving root the ProxyStars orbit it, not Kerbol: count them as before.
            var top = new List<CelestialBody>();
            if (root.orbitingBodies != null) top.AddRange(root.orbitingBodies);
            if (OriginRoot.Body != null && OriginRoot.Body.orbitingBodies != null)
                foreach (CelestialBody c in OriginRoot.Body.orbitingBodies)
                    if (c != root) top.Add(c);
                foreach (CelestialBody c in top)
                {
                    if (c == null || c.orbit == null || !c.gameObject.activeSelf) continue;
                    // A pool star's orbit around Kerbol only places its system: the zoom covers that system's own orbits
                    // instead. Counting the placement orbit (about 1e13 m) made the map's furthest zoom 50 times stock's,
                    // so a hand-off from the galaxy map landed where every planet's line had faded (owner, 2026-12-03).
                    PoolSlot ps = PoolRegistry.Find(c);
                    if (ps != null && ps.Definition.IsStar)
                    {
                        if (c.orbitingBodies != null)
                            foreach (CelestialBody p in c.orbitingBodies)
                                if (p != null && p.orbit != null && p.gameObject.activeSelf)
                                    max = Math.Max(max, p.orbit.semiMajorAxis * (1.0 + p.orbit.eccentricity));
                        continue;
                    }
                    max = Math.Max(max, c.orbit.semiMajorAxis * (1.0 + c.orbit.eccentricity));
                }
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

        /// <summary>Template values and runtime state of one slot (internal only for <see cref="SlotApply"/>).</summary>
        internal sealed class SlotState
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
            public float AfgScaleToApply;
            public Color AfgWaveLength;
            public ScaledSpaceFader Fader;
            public float FaderStart, FaderEnd, FaderHqStart, FaderHqEnd;
            public PQSMod_CelestialBodyTransform Cbt;
            public double CbtDeactivate, CbtHqDeactivate;
            public float FadeStart, FadeEnd, FadeHqStart, FadeHqEnd;
            public PGTerrainMod Terrain;
            public PGScatterMod Scatter;
            public PGPebbleMod Pebbles;
            public PGRockMod Rocks;
            public PGGlowMod Glow;
            public bool TemplateOcean;
            /// <summary>Set by <see cref="PrepareTerrain"/> for the next Apply; consumed (cleared) by it.</summary>
            public TerrainField PendingField;
            public Vector3[] PendingScaledVertices;
            public float PendingMedian, PendingMax;
            public bool HasPending;
            /// <summary>The applied scaled mesh's median and largest vertex length (its units); 0 when unknown.</summary>
            public float ShellMedian, ShellMax;
            public CBAttributeMapSO TemplateBiomeMap;
            public readonly SlotTerrainMaterials.State TerrainMaterials = new SlotTerrainMaterials.State();
            public OrbitRendererBase.DrawMode DrawMode;
            public OrbitRendererBase.DrawIcons DrawIcons;
            public Color OrbitColor, NodeColor;
            public float LowerRatio, UpperRatio;
        }

        /// <summary>
        /// Accumulates per-phase timings for one log line. <see cref="Pause"/> and <see cref="Resume"/> leave the time between a
        /// split apply's stages out (<see cref="SlotApply"/>).
        /// </summary>
        internal sealed class PhaseTimer
        {
            private readonly Stopwatch sw = Stopwatch.StartNew();
            private readonly StringBuilder sb;
            private double last;

            public PhaseTimer(string what) => sb = new StringBuilder("timings " + what + ":");

            public void Pause() => sw.Stop();

            public void Resume() => sw.Start();

            public double ElapsedMs => sw.Elapsed.TotalMilliseconds;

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
