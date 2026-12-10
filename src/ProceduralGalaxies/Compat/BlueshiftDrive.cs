using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using ProceduralGalaxies.Core.Flight;
using ProceduralGalaxies.Flight;

namespace ProceduralGalaxies.Compat
{
    /// <summary>
    /// Blueshift's warp engine as a <see cref="IWarpDrive"/> (flying plan step 5a). Blueshift (Angel-125, GPL-3) is read for
    /// behaviour only; nothing is copied and nothing references it: every member is found by name at the main menu
    /// (<see cref="WarpDriveCompat"/>), and the first failure to find or use one turns the adapter off, logged once.
    /// <para>What Blueshift 1.19.1 does (read from its release): <c>WBIWarpEngine</c> derives from <c>ModuleEnginesFX</c>.
    /// At 1× with the throttle up it moves the ship by position each physics step (<c>warpSpeed</c> c along the control
    /// part's up). Under time warp it "locks the course": the cruise velocity (<c>warpCruiseVector</c>) goes into the orbit
    /// (<c>lockedCourseAndSpeed</c>, <c>warpCruiseVelocityApplied</c>), and back at 1× it takes it off again
    /// (<c>cancelWarpCruiseVelocity</c>). It does not save the lock.</para>
    /// Members used, on <c>Blueshift.WBIWarpEngine</c>: <c>warpSpeed</c> (c now), <c>lockedCourseAndSpeed</c>,
    /// <c>warpCruiseVector</c>, <c>warpCruiseVelocityApplied</c>, <c>needsVelocityUpdate</c>, <c>warpFlameout</c>,
    /// <c>spatialLocation</c>, <c>absoluteMaxSpeed</c>, <c>CalculateBestSpeedSimulated()</c> (top speed at full throttle),
    /// <c>cancelWarpCruiseVelocity()</c>; and the stock <c>ModuleEngines.EngineIgnited</c> and <c>thrustPercentage</c>. On
    /// <c>Blueshift.BlueshiftScenario</c>: <c>shared</c>, <c>interstellarWarpSpeedMultiplier</c>, the caches <c>stars</c>,
    /// <c>planets</c>, <c>lastPlanets</c>, <c>lastPlanetByStar</c>, <c>solarSOIs</c>, and <c>GetEveryLastPlanet()</c>,
    /// <c>calculateSolarSOIs()</c> (the zone refresh). Main thread.
    /// </summary>
    internal sealed class BlueshiftDrive : IWarpDrive, IWarpDriveInfo
    {
        internal const string EngineTypeName = "Blueshift.WBIWarpEngine";
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        internal static BlueshiftDrive Instance { get; private set; }

        /// <summary>Why the adapter is off (a member not found or a call that threw), or null while it works.</summary>
        internal static string Failure { get; private set; }

        internal static bool Working => Instance != null && Failure == null;

        private readonly Type engineType;
        private readonly FieldInfo warpSpeed, locked, cruiseVector, cruiseApplied, needsUpdate, flameout, spatialLocation, absoluteMax;
        private readonly MethodInfo bestSpeed, cancelCruise;
        private readonly Type scenarioType;
        private readonly FieldInfo shared, multiplier;
        private readonly FieldInfo[] caches;
        private readonly MethodInfo everyLastPlanet, solarSois;
        private readonly FieldInfo solarSoiField;

        public string Name => "Blueshift warp engine";

        private BlueshiftDrive(Type engine, Type scenario)
        {
            engineType = engine;
            scenarioType = scenario;
            warpSpeed = Field(engine, "warpSpeed", typeof(float));
            locked = Field(engine, "lockedCourseAndSpeed", typeof(bool));
            cruiseVector = Field(engine, "warpCruiseVector", typeof(Vector3d));
            cruiseApplied = Field(engine, "warpCruiseVelocityApplied", typeof(bool));
            needsUpdate = Field(engine, "needsVelocityUpdate", typeof(bool));
            flameout = Field(engine, "warpFlameout", typeof(bool));
            spatialLocation = Field(engine, "spatialLocation", null);
            absoluteMax = Field(engine, "absoluteMaxSpeed", typeof(float));
            bestSpeed = Method(engine, "CalculateBestSpeedSimulated", typeof(float));
            cancelCruise = Method(engine, "cancelWarpCruiseVelocity", typeof(void));
            if (!typeof(ModuleEngines).IsAssignableFrom(engine)) throw new MissingMemberException(EngineTypeName + " is not a ModuleEngines.");
            shared = scenario.GetField("shared", AnyStatic) ?? throw new MissingFieldException(scenario.FullName, "shared");
            multiplier = scenario.GetField("interstellarWarpSpeedMultiplier", AnyStatic);
            if (multiplier == null || multiplier.FieldType != typeof(float)) throw new MissingFieldException(scenario.FullName, "interstellarWarpSpeedMultiplier");
            caches = new[]
            {
                Field(scenario, "stars", null), Field(scenario, "planets", null), Field(scenario, "lastPlanets", null),
                Field(scenario, "lastPlanetByStar", null),
            };
            solarSoiField = Field(scenario, "solarSOIs", null);
            everyLastPlanet = Method(scenario, "GetEveryLastPlanet", null);
            solarSois = Method(scenario, "calculateSolarSOIs", typeof(void));
        }

        private static FieldInfo Field(Type t, string name, Type type)
        {
            FieldInfo f = t.GetField(name, Any);
            if (f == null || (type != null && f.FieldType != type)) throw new MissingFieldException(t.FullName, name);
            return f;
        }

        private static MethodInfo Method(Type t, string name, Type returns)
        {
            MethodInfo m = t.GetMethod(name, Any, null, Type.EmptyTypes, null);
            if (m == null || (returns != null && m.ReturnType != returns)) throw new MissingMethodException(t.FullName, name);
            return m;
        }

        /// <summary>Binds the adapter to Blueshift's types; null (and <see cref="Failure"/> set, logged) when a member is missing.</summary>
        internal static BlueshiftDrive Bind(Type engine, Type scenario)
        {
            try
            {
                if (engine == null || scenario == null) throw new TypeLoadException("Blueshift's engine or scenario type was not found.");
                Instance = new BlueshiftDrive(engine, scenario);
                Failure = null;
                return Instance;
            }
            catch (Exception e)
            {
                Fail("binding", e);
                return null;
            }
        }

        private static void Fail(string what, Exception e)
        {
            if (Failure != null) return;
            Exception inner = e is TargetInvocationException t && t.InnerException != null ? t.InnerException : e;
            Failure = what + ": " + inner.GetType().Name + ": " + inner.Message;
            Log.Error("Blueshift drive: turned off after a reflection failure (" + Failure + "). Its warp engine is not guarded or stopped by the mod. " + inner);
        }

        // ------------------------------------------------------------------ modules

        private Guid cachedVessel;
        private int cachedParts = -1;
        private readonly List<ModuleEngines> cached = new List<ModuleEngines>();

        /// <summary>The vessel's Blueshift warp engine modules (cached until its part count changes).</summary>
        private List<ModuleEngines> Engines(Vessel v)
        {
            if (v == null || !v.loaded || v.parts == null)
            {
                cached.Clear();
                cachedParts = -1;
                return cached;
            }
            bool stale = v.id != cachedVessel || v.parts.Count != cachedParts;
            if (!stale)
                foreach (ModuleEngines m in cached)
                    if (m == null || m.vessel != v) { stale = true; break; }
            if (!stale) return cached;
            cached.Clear();
            cachedVessel = v.id;
            cachedParts = v.parts.Count;
            foreach (Part p in v.parts)
                if (p != null && p.Modules != null)
                    foreach (PartModule m in p.Modules)
                        if (m != null && engineType.IsInstanceOfType(m)) cached.Add((ModuleEngines)m);
            return cached;
        }

        private static float Throttle(ModuleEngines m)
        {
            Vessel v = m.vessel;
            float t = v == FlightGlobals.ActiveVessel && FlightInputHandler.state != null ? FlightInputHandler.state.mainThrottle : v.ctrlState.mainThrottle;
            return t * (m.thrustPercentage / 100f);
        }

        private bool Locked(ModuleEngines m) => (bool)locked.GetValue(m);

        /// <summary>One engine is engaged: ignited, and cruising locked or with the throttle up.</summary>
        private bool Engaged(ModuleEngines m) => m.EngineIgnited && (Locked(m) || Throttle(m) > 0f);

        // ------------------------------------------------------------------ IWarpDrive

        public bool IsFitted(Vessel v)
        {
            if (Failure != null) return false;
            try
            {
                return Engines(v).Count > 0;
            }
            catch (Exception e)
            {
                Fail("IsFitted", e);
                return false;
            }
        }

        public bool IsEngaged(Vessel v)
        {
            if (Failure != null) return false;
            try
            {
                foreach (ModuleEngines m in Engines(v))
                    if (Engaged(m)) return true;
                return false;
            }
            catch (Exception e)
            {
                Fail("IsEngaged", e);
                return false;
            }
        }

        /// <summary>
        /// At 1× Blueshift moves the ship by position (<c>warpSpeed</c> c); under a locked course the speed is in the orbit,
        /// where the guard reads it, so 0 then.
        /// </summary>
        public double TranslationSpeedMps(Vessel v)
        {
            if (Failure != null) return 0;
            try
            {
                double best = 0;
                foreach (ModuleEngines m in Engines(v))
                {
                    if (!m.EngineIgnited || Locked(m) || Throttle(m) <= 0f || (bool)flameout.GetValue(m)) continue;
                    best = Math.Max(best, (float)warpSpeed.GetValue(m));
                }
                return best * FlightConstants.SpeedOfLight;
            }
            catch (Exception e)
            {
                Fail("TranslationSpeedMps", e);
                return 0;
            }
        }

        /// <summary>
        /// Stops the engine as Blueshift's own brake and its end of warp do: a locked cruise is taken off the orbit
        /// (<c>cancelWarpCruiseVelocity</c>) and the lock released, then the throttle goes to 0. The engine stays ignited.
        /// </summary>
        public bool Disengage(Vessel v, string why)
        {
            if (Failure != null) return false;
            try
            {
                bool any = false;
                foreach (ModuleEngines m in Engines(v))
                {
                    if (!m.EngineIgnited) continue;
                    if (Locked(m) || (bool)cruiseApplied.GetValue(m))
                    {
                        Vector3d cruise = (Vector3d)cruiseVector.GetValue(m);
                        cancelCruise.Invoke(m, null);
                        locked.SetValue(m, false);
                        needsUpdate.SetValue(m, false);
                        Log.Info("Blueshift drive: cruise of " + (cruise.magnitude / FlightConstants.SpeedOfLight).ToString("0.###", CultureInfo.InvariantCulture) +
                                 " c taken off '" + v.vesselName + "' (" + why + ").");
                    }
                    any = true;
                }
                if (!any) return false;
                v.ctrlState.mainThrottle = 0f;
                if (v == FlightGlobals.ActiveVessel && FlightInputHandler.state != null) FlightInputHandler.state.mainThrottle = 0f;
                return true;
            }
            catch (Exception e)
            {
                Fail("Disengage", e);
                return false;
            }
        }

        private Guid topVessel;
        private float topAt = -10f;
        private double topC = double.NaN;

        public WarpDriveState Read(Vessel v)
        {
            if (Failure != null) return null;
            try
            {
                List<ModuleEngines> engines = Engines(v);
                if (engines.Count == 0) return null;
                var s = new WarpDriveState { Name = Name };
                ModuleEngines lead = engines[0];
                foreach (ModuleEngines m in engines)
                {
                    if (!Engaged(m)) continue;
                    s.Engaged = true;
                    s.CourseLocked |= Locked(m);
                    s.SpeedC = Math.Max(s.SpeedC, (float)warpSpeed.GetValue(m));
                    lead = m;
                }
                if (!s.Engaged) s.SpeedC = 0;
                if ((bool)flameout.GetValue(lead) && lead.EngineIgnited) s.Problem = string.IsNullOrEmpty(lead.statusL2) ? lead.status : lead.statusL2;
                s.TopSpeedC = TopSpeedC(v, lead);
                return s;
            }
            catch (Exception e)
            {
                Fail("Read", e);
                return null;
            }
        }

        /// <summary>
        /// Top speed in interstellar space at full throttle: Blueshift's own simulation (which restores the engine's state),
        /// times the interstellar multiplier when the ship is not out there now, capped by the part's absolute maximum. Once
        /// a second per vessel.
        /// </summary>
        private double TopSpeedC(Vessel v, ModuleEngines lead)
        {
            if (v.id == topVessel && UnityEngine.Time.unscaledTime - topAt < 1f) return topC;
            double best = (float)bestSpeed.Invoke(lead, null);
            string where = Convert.ToString(spatialLocation.GetValue(lead), CultureInfo.InvariantCulture);
            if (where != "Interstellar") best *= Multiplier;
            float cap = (float)absoluteMax.GetValue(lead);
            if (cap > 0 && cap < best) best = cap;
            topVessel = v.id;
            topAt = UnityEngine.Time.unscaledTime;
            topC = best > 0 ? best : double.NaN;
            return topC;
        }

        /// <summary>Blueshift's <c>interstellarWarpSpeedMultiplier</c> (its settings file's value, read at each scene start).</summary>
        internal float Multiplier
        {
            get => (float)multiplier.GetValue(null);
            set => multiplier.SetValue(null, value);
        }

        /// <summary>For the dev routes: one engine's raw readings.</summary>
        internal List<Dictionary<string, object>> Raw(Vessel v)
        {
            var list = new List<Dictionary<string, object>>();
            if (Failure != null) return list;
            foreach (ModuleEngines m in Engines(v))
            {
                Vector3d cv = (Vector3d)cruiseVector.GetValue(m);
                list.Add(new Dictionary<string, object>
                {
                    { "part", m.part.partInfo?.name }, { "flightId", m.part.flightID }, { "ignited", m.EngineIgnited }, { "throttle", Throttle(m) },
                    { "warpSpeed", (float)warpSpeed.GetValue(m) }, { "locked", Locked(m) }, { "cruiseApplied", (bool)cruiseApplied.GetValue(m) },
                    { "cruiseC", cv.magnitude / FlightConstants.SpeedOfLight }, { "flameout", (bool)flameout.GetValue(m) },
                    { "where", Convert.ToString(spatialLocation.GetValue(m), CultureInfo.InvariantCulture) }, { "status", m.status }, { "statusL2", m.statusL2 },
                });
            }
            return list;
        }

        // ------------------------------------------------------------------ the saved cruise (step 5: saving while engaged)

        /// <summary>The locked cruises on loaded vessels now, for the save.</summary>
        internal List<DriveCruise> Capture()
        {
            var list = new List<DriveCruise>();
            if (Failure != null || FlightGlobals.VesselsLoaded == null) return list;
            try
            {
                double ut = Planetarium.GetUniversalTime();
                foreach (Vessel v in FlightGlobals.VesselsLoaded)
                    foreach (ModuleEngines m in new List<ModuleEngines>(Engines(v)))
                    {
                        if (!(bool)cruiseApplied.GetValue(m) || v.orbit == null) continue;
                        // M1-VERIFY: Blueshift adds its cruise to orbit.vel in Planetarium.Zup's local frame (UpdateFromStateVectors
                        // takes local vectors). That frame turns with the planetarium's inverse rotation (Zup is built from
                        // inverseRotAngle), which a ship that sat on Kerbin's pad leaves non-zero and a load resets: a local
                        // vector taken off after a load missed by that angle (0.86 degrees, 0.45 c of 30 c in fly5's first save
                        // and reload). Saved in the fixed frame.
                        Vector3d cruiseLocal = (Vector3d)cruiseVector.GetValue(m);
                        Vector3d cruise = Planetarium.Zup.LocalToWorld(cruiseLocal);
                        Vector3d own = Planetarium.Zup.LocalToWorld(v.orbit.getOrbitalVelocityAtUT(ut) - cruiseLocal);
                        var c = new DriveCruise(FlightRecords.Key(v.id), m.part.flightID, cruise.x, cruise.y, cruise.z, (float)warpSpeed.GetValue(m),
                            own.x, own.y, own.z, v.orbit.referenceBody != null ? v.orbit.referenceBody.bodyName : null);
                        list.Add(DriveCruises.WithNearestStar(c, v, own, ut));
                    }
            }
            catch (Exception e)
            {
                Fail("Capture", e);
            }
            return list;
        }

        /// <summary>
        /// After the mod gave a loaded vessel its own velocity back (<see cref="DriveCruises"/>): the engine's cruise state as
        /// Blueshift leaves it at the end of time warp (no cruise applied, course unlocked). Throttle and ignition untouched.
        /// </summary>
        internal void ClearCruise(Vessel v, uint partFlightId)
        {
            if (Failure != null || v == null || !v.loaded) return;
            try
            {
                foreach (ModuleEngines m in Engines(v))
                {
                    if (m.part.flightID != partFlightId) continue;
                    cruiseVector.SetValue(m, Vector3d.zero);
                    cruiseApplied.SetValue(m, false);
                    locked.SetValue(m, false);
                    needsUpdate.SetValue(m, false);
                }
            }
            catch (Exception e)
            {
                Fail("ClearCruise", e);
            }
        }

        // ------------------------------------------------------------------ zones (F0.8)

        /// <summary>
        /// Blueshift's star list and its "solar SOIs" (the edge of interstellar space about each star) are built once per scene.
        /// After a system loads in flight they are rebuilt: the caches cleared, then its own <c>GetEveryLastPlanet</c> and
        /// <c>calculateSolarSOIs</c>. Null when done, else why not.
        /// </summary>
        internal string RefreshZones(string why)
        {
            if (Failure != null) return "The Blueshift drive adapter is off.";
            try
            {
                object sc = shared.GetValue(null);
                if (sc == null) return "No Blueshift scenario in this scene.";
                foreach (FieldInfo f in caches)
                {
                    object o = f.GetValue(sc);
                    if (o is IList l) l.Clear();
                    else if (o is IDictionary d) d.Clear();
                }
                everyLastPlanet.Invoke(sc, null);
                solarSois.Invoke(sc, null);
                int matched = MatchGeneratedZones(sc);
                RefreshCount++;
                Log.Info("Blueshift drive: zones refreshed (" + why + "): " + ZoneCount() + " stars, " + matched + " generated star(s) set to their sphere of influence.");
                return null;
            }
            catch (Exception e)
            {
                Fail("RefreshZones", e);
                return Failure;
            }
        }

        /// <summary>
        /// R26: Blueshift's zone about a star (its "solar SOI": interstellar speed beyond it) ends at the star's last planet
        /// times 1.1, which for a generated system is far inside our 4e12 m SOI (5.7e8 m for one slot): a throttle-up just
        /// after flying in kept interstellar speed and took the ship back out in seconds. For every shown generated star
        /// (the ProxyStars, the galactic centre's too; not Kerbol, whose zone stays Blueshift's own) the zone is set to the
        /// star's sphere of influence, so the drive runs at its in-system speed everywhere inside it and at interstellar
        /// speed outside, where the ship orbits the root. The count set.
        /// </summary>
        private int MatchGeneratedZones(object sc)
        {
            if (!(solarSoiField.GetValue(sc) is IDictionary zones)) return 0;
            int n = 0;
            CelestialBody home = FlightGlobals.Bodies != null && FlightGlobals.Bodies.Count > 0 ? FlightGlobals.Bodies[0] : null;
            foreach (CelestialBody star in Pool.OriginRoot.Stars())
            {
                if (star == null || star == home || Pool.OriginRoot.IdOf(star) == null || !zones.Contains(star)) continue;
                double soi = star.sphereOfInfluence;
                if (!(soi > 0) || double.IsInfinity(soi)) continue;
                zones[star] = soi;
                n++;
            }
            return n;
        }

        internal static int RefreshCount { get; private set; }

        private int ZoneCount() => shared.GetValue(null) is object sc && solarSoiField.GetValue(sc) is IDictionary d ? d.Count : -1;

        /// <summary>For the dev routes: Blueshift's solar SOIs by body name.</summary>
        internal Dictionary<string, object> Zones()
        {
            var z = new Dictionary<string, object>();
            if (Failure != null) return z;
            object sc = shared.GetValue(null);
            if (sc == null || !(solarSoiField.GetValue(sc) is IDictionary d)) return z;
            foreach (DictionaryEntry e in d)
                if (e.Key is CelestialBody b && b != null) z[b.bodyName] = e.Value;
            return z;
        }
    }
}
