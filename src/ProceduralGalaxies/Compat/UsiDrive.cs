using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using ProceduralGalaxies.Core.Flight;
using ProceduralGalaxies.Flight;
using ProceduralGalaxies.Pool;

namespace ProceduralGalaxies.Compat
{
    /// <summary>
    /// USI's Alcubierre drive (<c>WarpEngine.USI_ModuleWarpEngine</c>, USI WarpDrive; GPL-3) as a <see cref="IWarpDrive"/>
    /// (flying plan step 5c). Read for behaviour only; nothing is copied and nothing references it: every member is found by
    /// name at the main menu (<see cref="WarpDriveCompat"/>), and the first failure to find or use one turns the adapter off,
    /// logged once.
    /// <para>What USI WarpDrive 112.0.1 does (read from its release): the module sits on a part with a stock engine. While the
    /// engine is ignited and its throttle above <c>MinThrottle</c>, every physics step moves the active vessel by position
    /// (the floating origin's out-of-frame offset) along the part's up, at a speed set by the throttle, <c>WarpFactor</c>
    /// and a gravity brake from the main body and its parents up to the Sun; far from bodies a turbo multiplies it
    /// (<c>TurboFactor</c> × <c>TurboMult</c>). Nothing goes into the orbit, so there is nothing to save or take off. Below
    /// <c>MinAltitude</c> body radii it shuts the engine down. The speed is shown in <c>status</c>.</para>
    /// <para>In this galaxy its gravity brake walked from the main body up the parents until it met
    /// <c>FlightGlobals.Bodies[0]</c> (Kerbol), and threw at the root (no orbit) for any ship outside Kerbol's system, so the
    /// drive stopped moving at Kerbol's SOI edge (R31). A finalizer ends that walk at the root instead (the brake the walk
    /// added up so far).</para>
    /// Members used, on <c>WarpEngine.USI_ModuleWarpEngine</c>: <c>status</c>, <c>WarpFactor</c>, <c>TurboFactor</c>,
    /// <c>TurboMult</c>, <c>MinThrottle</c>, and for R31 <c>GravityBrake()</c> and <c>GravityBrakes</c>; the part's stock
    /// <c>ModuleEngines</c> (ignition, throttle). Main thread.
    /// </summary>
    internal sealed class UsiDrive : IWarpDrive, IWarpDriveInfo, IWarpDriveCourse
    {
        internal const string ModuleTypeName = "WarpEngine.USI_ModuleWarpEngine";
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        internal static UsiDrive Instance { get; private set; }

        /// <summary>Why the adapter is off (a member not found or a call that threw), or null while it works.</summary>
        internal static string Failure { get; private set; }

        internal static bool Working => Instance != null && Failure == null;

        /// <summary>R31's finalizer is in place.</summary>
        internal static bool BrakePatched { get; private set; }

        /// <summary>Physics steps whose gravity brake R31's finalizer ended at the root (dev routes).</summary>
        internal static long RootBrakes { get; private set; }

        /// <summary>Dev switch: off leaves USI's gravity brake as it is (R31's failure shows again).</summary>
        internal static bool BrakeFixEnabled = true;

        private readonly Type moduleType;
        private readonly FieldInfo status, warpFactor, turboFactor, turboMult, minThrottle;
        private static FieldInfo brakes;

        public string Name => "USI Alcubierre drive";

        private UsiDrive(Type module)
        {
            moduleType = module;
            if (!typeof(PartModule).IsAssignableFrom(module)) throw new MissingMemberException(ModuleTypeName + " is not a PartModule.");
            status = Field(module, "status", typeof(string));
            warpFactor = Field(module, "WarpFactor", typeof(float));
            turboFactor = Field(module, "TurboFactor", typeof(float));
            turboMult = Field(module, "TurboMult", typeof(float));
            minThrottle = Field(module, "MinThrottle", typeof(float));
        }

        private static FieldInfo Field(Type t, string name, Type type)
        {
            FieldInfo f = t.GetField(name, Any);
            if (f == null || (type != null && f.FieldType != type)) throw new MissingFieldException(t.FullName, name);
            return f;
        }

        /// <summary>Binds the adapter to USI's warp engine type; null (and <see cref="Failure"/> set, logged) when a member is missing.</summary>
        internal static UsiDrive Bind(Type module)
        {
            try
            {
                if (module == null) throw new TypeLoadException("USI's warp engine type was not found.");
                Instance = new UsiDrive(module);
                Failure = null;
                PatchBrake(module);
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
            Log.Error("USI drive: turned off after a reflection failure (" + Failure + "). Its Alcubierre drive is not guarded or stopped by the mod. " + inner);
        }

        // ------------------------------------------------------------------ modules

        private Guid cachedVessel;
        private int cachedParts = -1;
        private readonly List<PartModule> cached = new List<PartModule>();

        /// <summary>The vessel's USI warp engine modules (cached until its part count changes).</summary>
        private List<PartModule> Drives(Vessel v)
        {
            if (v == null || !v.loaded || v.parts == null)
            {
                cached.Clear();
                cachedParts = -1;
                return cached;
            }
            bool stale = v.id != cachedVessel || v.parts.Count != cachedParts;
            if (!stale)
                foreach (PartModule m in cached)
                    if (m == null || m.vessel != v) { stale = true; break; }
            if (!stale) return cached;
            cached.Clear();
            cachedVessel = v.id;
            cachedParts = v.parts.Count;
            foreach (Part p in v.parts)
                if (p != null && p.Modules != null)
                    foreach (PartModule m in p.Modules)
                        if (m != null && moduleType.IsInstanceOfType(m)) cached.Add(m);
            return cached;
        }

        private static ModuleEngines EngineOf(PartModule m) => m.part != null ? m.part.FindModuleImplementing<ModuleEngines>() : null;

        /// <summary>The throttle the engine runs at now, or the one asked for when higher (the engine follows it at its next step).</summary>
        private static float Throttle(ModuleEngines e)
        {
            Vessel v = e.vessel;
            float asked = v == FlightGlobals.ActiveVessel && FlightInputHandler.state != null ? FlightInputHandler.state.mainThrottle : v.ctrlState.mainThrottle;
            return Math.Max(e.currentThrottle, asked * (e.thrustPercentage / 100f));
        }

        /// <summary>One drive is engaged: its engine ignited and the throttle above the drive's minimum, so it moves the ship.</summary>
        private bool Engaged(PartModule m)
        {
            ModuleEngines e = EngineOf(m);
            return e != null && e.EngineIgnited && !e.flameout && Throttle(e) > (float)minThrottle.GetValue(m);
        }

        /// <summary>The speed the drive moved the ship at in its last step, in c (from its status line), else 0.</summary>
        private double SpeedC(PartModule m) =>
            DriveReadings.TryParseUsiStatus(status.GetValue(m) as string, out double c, out _) && c > 0 ? c : 0;

        // ------------------------------------------------------------------ IWarpDrive

        public bool IsFitted(Vessel v)
        {
            if (Failure != null) return false;
            try
            {
                return Drives(v).Count > 0;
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
                foreach (PartModule m in Drives(v))
                    if (Engaged(m)) return true;
                return false;
            }
            catch (Exception e)
            {
                Fail("IsEngaged", e);
                return false;
            }
        }

        /// <summary>USI moves the ship by position: its speed, from its status line, while engaged.</summary>
        public double TranslationSpeedMps(Vessel v)
        {
            if (Failure != null) return 0;
            try
            {
                double best = 0;
                foreach (PartModule m in Drives(v))
                    if (Engaged(m)) best = Math.Max(best, SpeedC(m));
                return best * FlightConstants.SpeedOfLight;
            }
            catch (Exception e)
            {
                Fail("TranslationSpeedMps", e);
                return 0;
            }
        }

        /// <summary>USI moves the active vessel along its own drive part's up (not the control part's): the first engaged one's.</summary>
        public Vector3d? TranslationDirection(Vessel v)
        {
            if (Failure != null) return null;
            foreach (PartModule m in Drives(v))
                if (Engaged(m)) return ((Vector3d)m.transform.up).normalized;
            return null;
        }

        /// <summary>
        /// Stops the drive the way the player does: the throttle to 0 (the engine's own too, so it stops this step). The engine
        /// stays ignited and the bubble deployed; nothing was in the orbit to take off.
        /// </summary>
        public bool Disengage(Vessel v, string why)
        {
            if (Failure != null) return false;
            try
            {
                bool any = false;
                foreach (PartModule m in Drives(v))
                {
                    ModuleEngines e = EngineOf(m);
                    if (e == null || !e.EngineIgnited) continue;
                    double c = SpeedC(m);
                    e.currentThrottle = 0f;
                    any = true;
                    Log.Info("USI drive: stopped at " + c.ToString("0.###", CultureInfo.InvariantCulture) + " c on '" + v.vesselName + "' (" + why + ").");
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

        public WarpDriveState Read(Vessel v)
        {
            if (Failure != null) return null;
            try
            {
                List<PartModule> drives = Drives(v);
                if (drives.Count == 0) return null;
                var s = new WarpDriveState { Name = Name };
                PartModule lead = drives[0];
                foreach (PartModule m in drives)
                {
                    if (!Engaged(m)) continue;
                    s.Engaged = true;
                    s.SpeedC = Math.Max(s.SpeedC, SpeedC(m));
                    lead = m;
                }
                string st = status.GetValue(lead) as string;
                ModuleEngines e = EngineOf(lead);
                if (e != null && e.flameout) s.Problem = "Flamed out.";
                else if (st != null && st.StartsWith("failsafe", StringComparison.OrdinalIgnoreCase)) s.Problem = "Needs higher altitude (" + st.Substring(st.IndexOf(':') + 1).Trim() + ").";
                s.TopSpeedC = DriveReadings.UsiTopSpeedC((float)warpFactor.GetValue(lead), (float)turboFactor.GetValue(lead), (float)turboMult.GetValue(lead));
                return s;
            }
            catch (Exception e)
            {
                Fail("Read", e);
                return null;
            }
        }

        // ------------------------------------------------------------------ dev routes

        /// <summary>For the dev routes: each drive's raw readings.</summary>
        internal List<Dictionary<string, object>> Raw(Vessel v)
        {
            var list = new List<Dictionary<string, object>>();
            if (Failure != null) return list;
            foreach (PartModule m in Drives(v))
            {
                ModuleEngines e = EngineOf(m);
                list.Add(new Dictionary<string, object>
                {
                    { "part", m.part.partInfo?.name }, { "flightId", m.part.flightID }, { "status", status.GetValue(m) as string }, { "engaged", Engaged(m) },
                    { "speedC", SpeedC(m) }, { "ignited", e != null && e.EngineIgnited }, { "flameout", e != null && e.flameout },
                    { "currentThrottle", e != null ? e.currentThrottle : -1f }, { "warpFactor", (float)warpFactor.GetValue(m) },
                    { "turboFactor", (float)turboFactor.GetValue(m) }, { "turboMult", (float)turboMult.GetValue(m) }, { "minThrottle", (float)minThrottle.GetValue(m) },
                    { "packed", v.packed },
                });
            }
            return list;
        }

        /// <summary>For the dev routes: the drive modules of the vessel.</summary>
        internal List<PartModule> ModulesOf(Vessel v) => Failure != null ? new List<PartModule>() : new List<PartModule>(Drives(v));

        // ------------------------------------------------------------------ R31: the gravity brake outside Kerbol's system

        private static void PatchBrake(Type module)
        {
            try
            {
                MethodInfo brake = module.GetMethod("GravityBrake", Any, null, Type.EmptyTypes, null);
                brakes = module.GetField("GravityBrakes", Any);
                if (brake == null || brakes == null || brakes.FieldType != typeof(double))
                {
                    Log.Warn("USI drive: its gravity brake was not found as expected; outside Kerbol's system the drive may not move (R31).");
                    return;
                }
                new Harmony("ProceduralGalaxies.Compat.Usi").Patch(brake, finalizer: new HarmonyMethod(typeof(UsiDrive), nameof(BrakeFinalizer)));
                BrakePatched = true;
            }
            catch (Exception e)
            {
                Log.Warn("USI drive: its gravity brake is left as it is (patching failed; outside Kerbol's system the drive may not move, R31): " + e.Message);
            }
        }

        /// <summary>
        /// USI's gravity brake adds up the pull of the active vessel's main body and its parents until it meets
        /// <c>FlightGlobals.Bodies[0]</c>; outside Kerbol's system the walk reaches the root, which has no orbit, and throws
        /// before its last step (the brake is one minus the sum). Here the walk ends at the root: the sum so far (the root's
        /// own term is about 1e-9 at a star's distance) becomes the brake, as the walk's last step would make it.
        /// </summary>
        private static Exception BrakeFinalizer(Exception __exception, object __instance)
        {
            if (__exception == null || !BrakeFixEnabled || !(__exception is NullReferenceException) || !ChainEndsAtRoot()) return __exception;
            try
            {
                double sum = (double)brakes.GetValue(__instance);
                brakes.SetValue(__instance, 1.0 - sum);
                RootBrakes++;
                return null;
            }
            catch (Exception)
            {
                return __exception;
            }
        }

        /// <summary>The active vessel's main body chain reaches the root (no orbit) before Kerbol.</summary>
        private static bool ChainEndsAtRoot()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            CelestialBody root = OriginRoot.Body;
            if (v == null || root == null || FlightGlobals.Bodies == null || FlightGlobals.Bodies.Count == 0) return false;
            CelestialBody sun = FlightGlobals.Bodies[0];
            int steps = 0;
            for (CelestialBody b = v.mainBody; b != null && steps < 32; b = b.orbit != null ? b.orbit.referenceBody : null, steps++)
            {
                if (b == sun) return false;
                if (b == root) return true;
            }
            return false;
        }
    }
}
