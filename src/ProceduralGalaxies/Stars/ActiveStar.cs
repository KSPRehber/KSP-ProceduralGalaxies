using System;
using System.Collections.Generic;
using HarmonyLib;
using ProceduralGalaxies.Persistence;
using ProceduralGalaxies.PhysicsFixes;
using ProceduralGalaxies.Pool;
using UnityEngine;

namespace ProceduralGalaxies.Stars
{
    /// <summary>
    /// M2 (docs/m2-plan.md, research 11-13): the star a vessel's body orbits gives that vessel its flux, heating and
    /// solar power, and the active vessel's star lights the scene. Stock assumes Kerbol everywhere:
    /// <list type="bullet">
    /// <item><c>FlightIntegrator.sunBody</c> is static and reset to <c>Planetarium.fetch.Sun</c> in every Setup.</item>
    /// <item><c>PhysicsGlobals.solarLuminosity</c> (private) is recomputed from Kerbin's orbit in CalculateValues.</item>
    /// <item><c>ModuleDeployablePart.trackingBody</c> is set to <c>Planetarium.fetch.Sun</c> in every OnStart.</item>
    /// <item><c>Sun.sun</c> and <c>SunFlare.sun</c> are set to Kerbol once, at spawn.</item>
    /// </list>
    /// <c>Planetarium.fetch.Sun</c> itself stays Kerbol: it is the root of the body update tree.
    /// <c>PhysicsGlobals.SolarLuminosityAtHome</c> stays 1360: stock panels divide flux by it, so a per-star value would
    /// cancel luminosity out of panel output (research 12, 13).
    /// </summary>
    internal static class ActiveStar
    {
        private static readonly AccessTools.FieldRef<PhysicsGlobals, double> SolarLuminosityField =
            AccessTools.FieldRefAccess<PhysicsGlobals, double>("solarLuminosity");

        /// <summary>Kerbol's luminosity as stock last computed it (CalculateValues), restored when the active star is Kerbol.</summary>
        internal static double StockLuminosity { get; private set; } = double.NaN;

        /// <summary>The star whose luminosity <see cref="ApplyLuminosity"/> last wrote, for readouts.</summary>
        internal static CelestialBody LuminosityStar { get; private set; }

        /// <summary>The first <c>isStar</c> body up the <c>referenceBody</c> chain of <paramref name="body"/>; the root returns itself.</summary>
        internal static CelestialBody StarOf(CelestialBody body)
        {
            CelestialBody b = body;
            for (int i = 0; b != null && i < 64; i++)
            {
                if (b.isStar) return b;
                CelestialBody parent = b.referenceBody;
                if (parent == null || parent == b) break;
                b = parent;
            }
            return Kerbol;
        }

        /// <summary>
        /// The star of a vessel: the star its main body belongs to. Being an ancestor of (or equal to) the main body is
        /// required: stock thermal code throws when sunBody is not in the main body's parent chain and it has an
        /// atmosphere (research 12).
        /// </summary>
        internal static CelestialBody ForVessel(Vessel v) => v != null && v.mainBody != null ? StarFor(v.mainBody, v) : Kerbol;

        /// <summary>
        /// <see cref="StarOf"/>, except for a ship in the gap (orbiting the moving root): its nearest shown star (flying plan
        /// FD21), not Kerbol, which can be light-years away (stock's float <c>distanceToSun</c> turns to Infinity past
        /// 1.84e19 m). The root has no atmosphere, so a sun outside its parent chain does not trip stock's thermal code.
        /// </summary>
        private static CelestialBody StarFor(CelestialBody body, Vessel v)
        {
            if (v != null && Pool.OriginRoot.IsOrigin(body)) return Pool.OriginRoot.NearestShownStar(v.GetWorldPos3D()) ?? Kerbol;
            return StarOf(body);
        }

        private static readonly AccessTools.FieldRef<FlightIntegrator, CelestialBody> IntegratorMainBody =
            AccessTools.FieldRefAccess<FlightIntegrator, CelestialBody>("currentMainBody");

        /// <summary>
        /// The star for a FlightIntegrator's thermal pass. It must come from the integrator's own cached
        /// <c>currentMainBody</c>, which GetAtmoThermalStats is called on: right after an SOI change that cache can still
        /// be the old body while <c>vessel.mainBody</c> is already the new one, and a sunBody outside the cached body's
        /// parent chain throws in CelestialBody.GetBodyReferencing (seen in M2 after a teleport from Kerbin).
        /// </summary>
        internal static CelestialBody ForIntegrator(FlightIntegrator fi)
        {
            CelestialBody body = IntegratorMainBody(fi);
            if (body == null && fi.Vessel != null) body = fi.Vessel.mainBody;
            return body != null ? LightFor(body, StarFor(body, fi.Vessel)) : Kerbol;
        }

        /// <summary>
        /// The body whose light stands for <paramref name="star"/>'s system (deep-sky plan DS12, C4): the star itself, or,
        /// when it gives no light (a black hole), its group's shining companion star (<see cref="Core.Ksp.SystemLight"/>):
        /// S2 for the galactic centre. Kerbol, non-pool bodies and shining stars return themselves.
        /// </summary>
        internal static CelestialBody LightOf(CelestialBody star)
        {
            if (star == null || IsKerbol(star)) return star;
            PoolSlot slot = PoolRegistry.Find(star);
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (slot == null || sc == null) return star;
            Core.Ksp.KspBodySpec own = sc.SpecAt(slot.Definition.Slot);
            if (own?.Star == null || own.Star.LuminosityW > 0) return star; // it shines (SystemLight's rule): the usual case
            var specs = new List<Core.Ksp.KspBodySpec>();
            var bodies = new List<CelestialBody>();
            foreach (PoolSlot s in PoolRegistry.SlotsOf(slot.Definition.Group))
            {
                Core.Ksp.KspBodySpec spec = s.Body != null && s.Body.isStar ? sc.SpecAt(s.Definition.Slot) : null;
                if (spec?.Star == null) continue;
                specs.Add(spec);
                bodies.Add(s.Body);
            }
            Core.Ksp.KspBodySpec light = Core.Ksp.SystemLight.Source(specs);
            int i = light == null ? -1 : specs.IndexOf(light);
            return i >= 0 ? bodies[i] : star;
        }

        /// <summary>
        /// <see cref="LightOf"/> for a thermal pass around <paramref name="mainBody"/>: stock's GetBodyReferencing throws
        /// when the sun is outside the main body's parent chain and the body has an atmosphere (research 12), so such a
        /// body keeps its own (dark) star. The galactic centre has no atmosphere and nothing orbits it but S2.
        /// </summary>
        private static CelestialBody LightFor(CelestialBody mainBody, CelestialBody star)
        {
            CelestialBody light = LightOf(star);
            if (light == star || mainBody == null || !mainBody.atmosphere) return light;
            CelestialBody b = mainBody;
            for (int i = 0; b != null && i < 64; i++, b = b.referenceBody == b ? null : b.referenceBody)
                if (b == light) return light;
            return star;
        }

        internal static CelestialBody Kerbol => Planetarium.fetch != null ? Planetarium.fetch.Sun : null;

        internal static bool IsKerbol(CelestialBody star) => star == null || star == Kerbol;

        /// <summary>The scene's star: the active vessel's in flight, else Kerbol.</summary>
        internal static CelestialBody ForScene() =>
            HighLogic.LoadedSceneIsFlight && FlightGlobals.ActiveVessel != null ? ForVessel(FlightGlobals.ActiveVessel) : Kerbol;

        /// <summary>
        /// KSP-scale luminosity (W) of a pool star from its group's stored system; NaN when unknown (not a pool slot, or its
        /// group shows no system).
        /// </summary>
        internal static double LuminosityOf(CelestialBody star) => SpecOf(star)?.LuminosityW ?? double.NaN;

        /// <summary>
        /// The stored star spec of a pool star (null for Kerbol, a non-star, or a group showing no system). Each group's star
        /// is found in its own group's stored system (docs/double-pool-plan.md §4), so both loaded stars light, heat and
        /// power vessels from their own values.
        /// </summary>
        internal static Core.Ksp.KspStarSpec SpecOf(CelestialBody star) => BodySpecOf(star)?.Star;

        /// <summary>The stored body spec of a pool star (with its VBID), or null; see <see cref="SpecOf"/>.</summary>
        internal static Core.Ksp.KspBodySpec BodySpecOf(CelestialBody star)
        {
            if (IsKerbol(star)) return null;
            PoolSlot slot = PoolRegistry.Find(star);
            if (slot == null) return null;
            Core.Ksp.KspBodySpec spec = GalaxyScenario.Instance?.SpecAt(slot.Definition.Slot);
            return spec?.Star != null ? spec : null;
        }

        /// <summary>Called from the CalculateValues postfix: remembers stock's Kerbol value, then writes the scene star's.</summary>
        internal static void OnStockLuminosityComputed(PhysicsGlobals globals)
        {
            StockLuminosity = SolarLuminosityField(globals);
            ApplyLuminosity();
        }

        /// <summary>Writes <c>PhysicsGlobals.solarLuminosity</c> for the scene's star (stock's value for Kerbol).</summary>
        internal static void ApplyLuminosity()
        {
            PhysicsGlobals globals = PhysicsGlobals.Instance;
            if (globals == null) return;
            CelestialBody star = PhysicsSettings.StarPhysics ? LightOf(ForScene()) : Kerbol; // S2 for the galactic centre (DS12)
            double lum = IsKerbol(star) ? StockLuminosity : LuminosityOf(star);
            if (double.IsNaN(lum)) { lum = StockLuminosity; star = Kerbol; }
            if (double.IsNaN(lum)) return; // stock has not computed it yet
            // Never 0: MFI and stock divide by it in places (research 06 quirk 2).
            SolarLuminosityField(globals) = Math.Max(lum, 1e-13);
            LuminosityStar = star;
        }

        /// <summary>Points the tracking of a SUN-mode deployable part (solar panels, radiators) at its vessel's star.</summary>
        internal static void RetargetTracking(ModuleDeployablePart part)
        {
            if (part == null || part.vessel == null || part.trackingMode != ModuleDeployablePart.TrackingMode.SUN) return;
            CelestialBody star = PhysicsSettings.StarPhysics ? LightOf(ForVessel(part.vessel)) : Kerbol;
            if (star == null || part.trackingBody == star) return;
            part.trackingBody = star;
            part.GetTrackingBodyTransforms();
        }

        /// <summary>Re-points the scene: lights, luminosity, and the tracking of every loaded vessel's deployable parts.</summary>
        internal static void ApplyScene(string why)
        {
            if (!HighLogic.LoadedSceneIsFlight) return;
            CelestialBody star = PhysicsSettings.StarPhysics ? LightOf(ForScene()) : Kerbol; // S2 for the galactic centre (DS12)
            if (star == null) return;
            // Off: undo what the FlightIntegrator patches set (they stop running, so the static would stay).
            if (!PhysicsSettings.StarPhysics) FlightIntegrator.sunBody = Kerbol;
            if (Sun.Instance != null) Sun.Instance.sun = star;
            if (SunFlare.Instance != null) SunFlare.Instance.sun = star;
            ApplyLuminosity();
            StarLight.Apply(star, FlightGlobals.ActiveVessel);
            int retargeted = 0;
            foreach (Vessel v in FlightGlobals.VesselsLoaded)
                foreach (Part p in v.parts)
                    foreach (PartModule m in p.Modules)
                        if (m is ModuleDeployablePart dp && dp.trackingMode == ModuleDeployablePart.TrackingMode.SUN)
                        {
                            CelestialBody before = dp.trackingBody;
                            RetargetTracking(dp);
                            if (dp.trackingBody != before) retargeted++;
                        }
            Log.Info("Star: " + why + ": scene star " + star.bodyName + ", luminosity " +
                     (PhysicsGlobals.Instance != null ? PhysicsGlobals.SolarLuminosity.ToString("G4") : "?") + " W, " +
                     retargeted + " tracking parts re-pointed");
        }
    }

    /// <summary>Re-applies <see cref="ActiveStar.ApplyScene"/> when the active vessel, its SOI or the pool's skin changes.</summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public sealed class ActiveStarAddon : MonoBehaviour
    {
        private EventData<Vessel>.OnEvent vesselChange;
        private EventData<GameEvents.HostedFromToAction<Vessel, CelestialBody>>.OnEvent soiChanged;
        private EventVoid.OnEvent flightReady;
        private CelestialBody lastStar;

        private void Awake()
        {
            vesselChange = OnVesselChange;
            soiChanged = OnSoiChanged;
            flightReady = OnFlightReady;
            GameEvents.onVesselChange.Add(vesselChange);
            GameEvents.onVesselSOIChanged.Add(soiChanged);
            GameEvents.onFlightReady.Add(flightReady);
        }

        private void OnDestroy()
        {
            GameEvents.onVesselChange.Remove(vesselChange);
            GameEvents.onVesselSOIChanged.Remove(soiChanged);
            GameEvents.onFlightReady.Remove(flightReady);
        }

        private void OnVesselChange(Vessel v) => Apply("vessel change");
        private void OnSoiChanged(GameEvents.HostedFromToAction<Vessel, CelestialBody> e) => Apply("SOI change");
        private void OnFlightReady() => Apply("flight ready");

        /// <summary>Catches what no event reports: a re-skin, or the star setting toggled by dev tools.</summary>
        private void Update()
        {
            CelestialBody star = PhysicsSettings.StarPhysics ? ActiveStar.LightOf(ActiveStar.ForScene()) : ActiveStar.Kerbol;
            if (star != lastStar) Apply("star changed");
            // A companion's light (S2 at the galactic centre) moves through 0.46 % to 123 % of Kerbin's sunlight over its
            // orbit while the vessel stays put: the brightness follows it, once a second (DS12).
            else if (star != null && PhysicsSettings.StarPhysics && Time.unscaledTime >= nextRelight && star != ActiveStar.ForScene())
            {
                nextRelight = Time.unscaledTime + 1f;
                StarLight.Apply(star, FlightGlobals.ActiveVessel);
            }
        }

        private float nextRelight;

        private void Apply(string why)
        {
            try
            {
                ActiveStar.ApplyScene(why);
                lastStar = PhysicsSettings.StarPhysics ? ActiveStar.LightOf(ActiveStar.ForScene()) : ActiveStar.Kerbol;
            }
            catch (Exception e)
            {
                Log.Error("Star: applying the active star failed: " + e);
            }
        }
    }

    /// <summary>FlightIntegrator.Setup resets the static sunBody to Kerbol; set it to this vessel's star after it.</summary>
    [HarmonyPatch(typeof(FlightIntegrator), nameof(FlightIntegrator.Setup))]
    internal static class ActiveStar_FlightIntegratorSetup
    {
        private static void Postfix(FlightIntegrator __instance)
        {
            if (PhysicsSettings.StarPhysics) FlightIntegrator.sunBody = ActiveStar.ForIntegrator(__instance);
        }
    }

    /// <summary>sunBody is static and shared by every loaded vessel: set it to this vessel's star before its thermal pass.</summary>
    [HarmonyPatch(typeof(FlightIntegrator), nameof(FlightIntegrator.ThermoPrecalculate))]
    internal static class ActiveStar_ThermoPrecalculate
    {
        private static void Prefix(FlightIntegrator __instance)
        {
            if (PhysicsSettings.StarPhysics) FlightIntegrator.sunBody = ActiveStar.ForIntegrator(__instance);
        }
    }

    /// <summary>
    /// Stock recomputes solarLuminosity from Kerbin's orbit here on every OnFlightGlobalsReady. A postfix, not an event
    /// handler: EventData.Fire runs handlers newest first, so a later-added handler would run before stock's (research 12).
    /// </summary>
    [HarmonyPatch(typeof(PhysicsGlobals), nameof(PhysicsGlobals.CalculateValues))]
    internal static class ActiveStar_CalculateValues
    {
        private static void Postfix(PhysicsGlobals __instance)
        {
            try
            {
                ActiveStar.OnStockLuminosityComputed(__instance);
            }
            catch (Exception e)
            {
                Log.Error("Star: luminosity postfix failed: " + e);
            }
        }
    }

    /// <summary>OnStart sets trackingBody to Planetarium.fetch.Sun; point SUN-mode parts at their vessel's star after it.</summary>
    [HarmonyPatch]
    internal static class ActiveStar_DeployableOnStart
    {
        private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(ModuleDeployablePart), nameof(ModuleDeployablePart.OnStart));
            yield return AccessTools.Method(typeof(ModuleDeployableSolarPanel), nameof(ModuleDeployableSolarPanel.OnStart));
        }

        private static void Postfix(ModuleDeployablePart __instance)
        {
            try
            {
                ActiveStar.RetargetTracking(__instance);
            }
            catch (Exception e)
            {
                Log.Error("Star: re-pointing " + __instance?.part?.partInfo?.name + " failed: " + e.Message);
            }
        }
    }
}

namespace ProceduralGalaxies.Stars
{
    /// <summary>
    /// Stock measures a body's solar day against the orbit of its ancestor that circles Kerbol: for a pool body that is
    /// the ProxyStar's 1e13 m orbit, so the "solar day" collapses to the sidereal rotation and tidally locked worlds lose
    /// their endless day. Recompute it against the body's own star (research 12, H7). It feeds the day-night swing of
    /// vacuum-body temperatures. Pool bodies only; stars keep stock's value.
    /// </summary>
    [HarmonyLib.HarmonyPatch(typeof(CelestialBody), nameof(CelestialBody.CBUpdate))]
    internal static class ActiveStar_SolarDayLength
    {
        private static void Postfix(CelestialBody __instance)
        {
            CelestialBody b = __instance;
            if (b.isStar || !b.rotates || b.rotationPeriod == 0 || !Pool.PoolRegistry.IsPoolBody(b)) return;
            CelestialBody star = ActiveStar.StarOf(b);
            CelestialBody around = b;
            for (int i = 0; around != null && around.referenceBody != star && i < 16; i++) around = around.referenceBody;
            if (around == null || around.referenceBody != star || around.orbit == null || around.orbit.period == 0) return;
            double diff = around.orbit.period - b.rotationPeriod;
            b.solarDayLength = diff == 0 ? double.MaxValue : around.orbit.period * b.rotationPeriod / diff;
        }
    }
}
