using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using ProceduralGalaxies.Core.Flight;
using ProceduralGalaxies.Flight;

namespace ProceduralGalaxies.Compat
{
    /// <summary>
    /// KSP Interstellar Extended's Alcubierre drive as a <see cref="IWarpDrive"/> (flying plan step 5b). KSPIE (FreeThinker
    /// and others; its own licence) is read for behaviour only; nothing is copied and nothing references it: every member is
    /// found by name at the main menu (<see cref="WarpDriveCompat"/>), and the first failure to find or use one turns the
    /// adapter off, logged once.
    /// <para>What KSPIE 1.29.6 does (read from its release): <c>AlcubierreDrive</c> is a part module; one drive per vessel is
    /// the master (<c>IsSlave</c> false), the others add their strength. The player charges it (<c>StartCharging</c>: exotic
    /// matter from power), then activates it: the warp velocity (<c>_headingAct</c>, the part's up times c times the selected
    /// speed, <c>existing_warp_speed</c>, a step of its <c>_engineThrottle</c> table) is added to the vessel's orbit, at 1×
    /// and under time warp alike, and <c>IsEnabled</c> is set. It does not stop by itself when time warp changes. A change of
    /// speed or heading swaps the old warp velocity for the new one. <c>DeactivateWarpDrive(bool)</c> takes it off again; the
    /// "controlled" form (its own button, its drop-outs near bodies) then matches the target's velocity or a circular orbit.
    /// <c>IsEnabled</c>, <c>existing_warp_speed</c> and the warp velocity (<c>serialisedwarpvector</c>) are saved with the part,
    /// so a ship saved under warp loads still warping and can be stopped as usual (no saved cruise of the mod's own needed).
    /// It drops out near bodies by itself (one frame's step plus a margin from the nearest body); it keeps no zones.</para>
    /// <para>The mod adds: R30 (its controlled stop with a target that has no orbit made uncontrolled), R33 (the saved warp
    /// velocity kept in KSP's fixed frame) and R34 (a drive works only for the active vessel: the others are stopped, by
    /// <see cref="WarpDriveWatch"/> in flight and <see cref="CruiseKeeper"/> in the Space Center and the Tracking Station).</para>
    /// Members used, on <c>FNPlugin.Propulsion.AlcubierreDrive</c>: <c>IsEnabled</c>, <c>IsSlave</c>, <c>existing_warp_speed</c>,
    /// <c>selected_factor</c>, <c>_engineThrottle</c>, <c>maximumAllowedWarpThrotle</c>, <c>warpToMassRatio</c>,
    /// <c>driveStatus</c>, <c>_stablePowerSupply</c>, <c>GetPowerRequirementForWarp(double)</c> (top speed for the power on
    /// board) and <c>DeactivateWarpDrive(bool)</c> (the "uncontrolled" form: the warp velocity taken off, the ship keeps its own).
    /// Main thread.
    /// </summary>
    internal sealed class KspieDrive : IWarpDrive, IWarpDriveInfo
    {
        internal const string ModuleTypeName = "FNPlugin.Propulsion.AlcubierreDrive";
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        internal static KspieDrive Instance { get; private set; }

        /// <summary>Why the adapter is off (a member not found or a call that threw), or null while it works.</summary>
        internal static string Failure { get; private set; }

        internal static bool Working => Instance != null && Failure == null;

        /// <summary>The guard for KSPIE's own "controlled" stop with a target that has no orbit is in place (R30).</summary>
        internal static bool StopGuardPatched { get; private set; }

        /// <summary>Times the guard turned KSPIE's own controlled stop into an uncontrolled one (R30), for the dev routes.</summary>
        internal static int StopsGuarded { get; private set; }

        /// <summary>Dev switch: off leaves KSPIE's controlled stop as it is (R30's failure shows again).</summary>
        internal static bool StopGuardEnabled = true;

        /// <summary>The save and load hooks that keep KSPIE's saved warp velocity in KSP's fixed frame are in place (R33).</summary>
        internal static bool FramesPatched { get; private set; }

        /// <summary>Dev switch: off leaves KSPIE's saved warp velocity as KSPIE reads it (R33's failure shows again).</summary>
        internal static bool FrameFixEnabled = true;

        /// <summary>Warp velocities turned into the current frame at a drive's start, and the last angle turned (degrees), for the dev routes.</summary>
        internal static int FramesTurned { get; private set; }
        internal static double LastTurnDeg { get; private set; } = double.NaN;

        private readonly Type moduleType;
        private readonly FieldInfo enabled, slave, existingSpeed, selectedFactor, table, maxAllowed, massRatio, status, stablePower, heading, charging, exotic, exoticNeeded, serialised;
        private readonly MethodInfo powerFor, deactivate;

        public string Name => "KSPIE Alcubierre drive";

        private KspieDrive(Type module)
        {
            moduleType = module;
            if (!typeof(PartModule).IsAssignableFrom(module)) throw new MissingMemberException(ModuleTypeName + " is not a PartModule.");
            enabled = Field(module, "IsEnabled", typeof(bool));
            slave = Field(module, "IsSlave", typeof(bool));
            existingSpeed = Field(module, "existing_warp_speed", typeof(double));
            selectedFactor = Field(module, "selected_factor", typeof(int));
            table = Field(module, "_engineThrottle", typeof(double[]));
            maxAllowed = Field(module, "maximumAllowedWarpThrotle", typeof(double));
            massRatio = Field(module, "warpToMassRatio", typeof(double));
            status = Field(module, "driveStatus", typeof(string));
            stablePower = Field(module, "_stablePowerSupply", typeof(double));
            heading = Field(module, "_headingAct", typeof(Vector3d));
            charging = Field(module, "IsCharging", typeof(bool));
            exotic = Field(module, "_currentExoticMatter", typeof(double));
            exoticNeeded = Field(module, "exotic_power_required", typeof(double));
            serialised = Field(module, "serialisedwarpvector", typeof(string));
            powerFor = Method(module, "GetPowerRequirementForWarp", typeof(double), typeof(double));
            deactivate = Method(module, "DeactivateWarpDrive", typeof(void), typeof(bool));
        }

        private static FieldInfo Field(Type t, string name, Type type)
        {
            FieldInfo f = t.GetField(name, Any);
            if (f == null || (type != null && f.FieldType != type)) throw new MissingFieldException(t.FullName, name);
            return f;
        }

        private static MethodInfo Method(Type t, string name, Type returns, params Type[] args)
        {
            MethodInfo m = t.GetMethod(name, Any, null, args, null);
            if (m == null || (returns != null && m.ReturnType != returns)) throw new MissingMethodException(t.FullName, name);
            return m;
        }

        /// <summary>Binds the adapter to KSPIE's drive type; null (and <see cref="Failure"/> set, logged) when a member is missing.</summary>
        internal static KspieDrive Bind(Type module)
        {
            try
            {
                if (module == null) throw new TypeLoadException("KSPIE's Alcubierre drive type was not found.");
                Instance = new KspieDrive(module);
                Failure = null;
                PatchStopGuard(Instance.deactivate);
                PatchFrames(module);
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
            Log.Error("KSPIE drive: turned off after a reflection failure (" + Failure + "). Its Alcubierre drive is not guarded or stopped by the mod. " + inner);
        }

        // ------------------------------------------------------------------ modules

        private Guid cachedVessel;
        private int cachedParts = -1;
        private readonly List<PartModule> cached = new List<PartModule>();

        /// <summary>The vessel's Alcubierre drive modules (cached until its part count changes).</summary>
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

        private bool Enabled(PartModule m) => (bool)enabled.GetValue(m);

        /// <summary>The master drive (the one that holds the warp state), else the first.</summary>
        private PartModule Master(List<PartModule> drives)
        {
            foreach (PartModule m in drives)
                if (!(bool)slave.GetValue(m)) return m;
            return drives.Count > 0 ? drives[0] : null;
        }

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
                    if (Enabled(m)) return true;
                return false;
            }
            catch (Exception e)
            {
                Fail("IsEngaged", e);
                return false;
            }
        }

        /// <summary>KSPIE puts its warp velocity into the orbit, where the guard reads it: 0.</summary>
        public double TranslationSpeedMps(Vessel v) => 0;

        /// <summary>
        /// Stops the drive with KSPIE's own "uncontrolled" stop: its warp velocity is taken off the orbit and the ship keeps the
        /// velocity it has of its own (the controlled stop would match a target's velocity or a circular orbit, which in the gap
        /// is no stop at all). The drive must be charged again before the next start, as after any KSPIE stop.
        /// </summary>
        public bool Disengage(Vessel v, string why)
        {
            if (Failure != null) return false;
            try
            {
                bool any = false;
                foreach (PartModule m in new List<PartModule>(Drives(v)))
                {
                    if (!Enabled(m)) continue;
                    double c = (double)existingSpeed.GetValue(m);
                    deactivate.Invoke(m, new object[] { false });
                    any = true;
                    Log.Info("KSPIE drive: " + c.ToString("0.###", CultureInfo.InvariantCulture) + " c taken off '" + v.vesselName + "' (" + why + ").");
                }
                return any;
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
                List<PartModule> drives = Drives(v);
                if (drives.Count == 0) return null;
                PartModule master = Master(drives);
                var s = new WarpDriveState { Name = Name };
                foreach (PartModule m in drives)
                {
                    if (!Enabled(m)) continue;
                    s.Engaged = true;
                    s.SpeedC = Math.Max(s.SpeedC, (double)existingSpeed.GetValue(m));
                }
                if (!s.Engaged) s.Problem = Problem(master);
                s.TopSpeedC = TopSpeedC(v, master);
                return s;
            }
            catch (Exception e)
            {
                Fail("Read", e);
                return null;
            }
        }

        /// <summary>
        /// Why the drive cannot start now, or null when it is charged: too heavy, charging (how far), or not charged. KSPIE's own
        /// status line is not used (it reads "Charging: 0.00%" for a drive nobody charges, and it is translated).
        /// </summary>
        private string Problem(PartModule master)
        {
            double ratio = (double)massRatio.GetValue(master);
            if (ratio > 0 && ratio < 1) return "Too heavy for its warp strength.";
            double have = (double)exotic.GetValue(master), half = 0.5 * (double)exoticNeeded.GetValue(master);
            if (half <= 0 || have >= 0.999 * half) return null;
            if ((bool)charging.GetValue(master))
                return "Charging (" + Math.Min(100.0, 100.0 * have / half).ToString("0", CultureInfo.InvariantCulture) + " %).";
            return "Not charged: \"Start Charging\" first.";
        }

        /// <summary>
        /// The top speed far from every body: the highest step of KSPIE's speed table whose power (its own requirement) the
        /// ship's stable power supply covers, the last step with infinite electricity. Near a body KSPIE caps the speed lower
        /// (<c>maximumAllowedWarpThrotle</c>); out in the gap that cap is far above the table. Once a second per vessel.
        /// </summary>
        private double TopSpeedC(Vessel v, PartModule master)
        {
            if (v.id == topVessel && UnityEngine.Time.unscaledTime - topAt < 1f) return topC;
            double[] steps = (double[])table.GetValue(master);
            double supply = CheatOptions.InfiniteElectricity ? double.PositiveInfinity : (double)stablePower.GetValue(master);
            topC = DriveReadings.HighestAffordable(steps, f => (double)powerFor.Invoke(master, new object[] { f }), supply);
            topVessel = v.id;
            topAt = UnityEngine.Time.unscaledTime;
            return topC;
        }

        // ------------------------------------------------------------------ dev routes

        /// <summary>For the dev routes: each drive's raw readings.</summary>
        internal List<Dictionary<string, object>> Raw(Vessel v)
        {
            var list = new List<Dictionary<string, object>>();
            if (Failure != null) return list;
            foreach (PartModule m in Drives(v))
            {
                Vector3d h = (Vector3d)heading.GetValue(m);
                list.Add(new Dictionary<string, object>
                {
                    { "part", m.part.partInfo?.name }, { "flightId", m.part.flightID }, { "enabled", Enabled(m) }, { "slave", (bool)slave.GetValue(m) },
                    { "speedC", (double)existingSpeed.GetValue(m) }, { "selected", (int)selectedFactor.GetValue(m) },
                    { "maxAllowedC", (double)maxAllowed.GetValue(m) }, { "massRatio", (double)massRatio.GetValue(m) }, { "status", status.GetValue(m) as string },
                    { "stablePower", (double)stablePower.GetValue(m) }, { "headingC", h.magnitude / FlightConstants.SpeedOfLight },
                    { "heading", new List<double> { h.x, h.y, h.z } },
                    { "charging", (bool)charging.GetValue(m) }, { "exotic", (double)exotic.GetValue(m) }, { "exoticNeeded", (double)exoticNeeded.GetValue(m) },
                });
            }
            return list;
        }

        /// <summary>
        /// For the dev routes: the master drive's selected speed set to the table step nearest <paramref name="speedC"/>, never
        /// above KSPIE's own cap for the distance to the nearest body (<c>maximumAllowedWarpThrotle</c>): KSPIE checks its drop-out
        /// distance with the selected step before it caps it, so a step above the cap near Kerbin dropped the ship out at once
        /// (found in game). KSPIE swaps the warp velocity at its next physics step. The step chosen, or NaN.
        /// </summary>
        internal double SelectSpeed(Vessel v, double speedC)
        {
            if (Failure != null) return double.NaN;
            PartModule master = Master(Drives(v));
            if (master == null) return double.NaN;
            double[] steps = (double[])table.GetValue(master);
            int i = DriveReadings.StepUnderCap(steps, speedC, (double)maxAllowed.GetValue(master));
            if (i < 0) return double.NaN;
            selectedFactor.SetValue(master, i);
            return steps[i];
        }

        /// <summary>
        /// For the dev routes: the ship's own velocity under warp, the orbit's less the warp velocity of the engaged drive
        /// (both in the orbit's frame), m/s; the orbit's speed when the drive is off; NaN without an orbit.
        /// </summary>
        internal double OwnSpeedMps(Vessel v)
        {
            if (Failure != null || v == null || v.orbit == null) return double.NaN;
            Vector3d vel = v.orbit.getOrbitalVelocityAtUT(Planetarium.GetUniversalTime());
            foreach (PartModule m in Drives(v))
                if (Enabled(m)) return (vel - (Vector3d)heading.GetValue(m)).magnitude;
            return vel.magnitude;
        }

        /// <summary>For the dev routes: the master drive module (KSPIE's own events are called on it by name).</summary>
        internal PartModule MasterOf(Vessel v) => Failure != null ? null : Master(Drives(v));

        // ------------------------------------------------------------------ R30: KSPIE's own stop with a target that has no orbit

        /// <summary>
        /// KSPIE's controlled stop (its "Deactivate" button, its drop-out near a body) matches the target's velocity:
        /// it first zeroes the ship's orbital velocity, then reads <c>VesselTarget.GetOrbit()</c>. The mod's target for an
        /// unloaded star (<see cref="StarTarget"/>) has no orbit, so the stop threw halfway and left the ship at rest relative
        /// to its main body (R30). With such a target the stop is made uncontrolled instead: the warp velocity comes off and
        /// the ship keeps its own. A failure to patch is logged; the adapter still works.
        /// </summary>
        private static void PatchStopGuard(MethodInfo deactivate)
        {
            try
            {
                new Harmony("ProceduralGalaxies.Compat.Kspie").Patch(deactivate, prefix: new HarmonyMethod(typeof(KspieDrive), nameof(DeactivatePrefix)));
                StopGuardPatched = true;
            }
            catch (Exception e)
            {
                Log.Warn("KSPIE drive: its controlled stop is left as it is (patching failed): " + e.Message);
            }
        }

        private static void DeactivatePrefix(ref bool controlled)
        {
            if (!controlled || !StopGuardEnabled || FlightGlobals.fetch == null) return;
            ITargetable t = FlightGlobals.fetch.VesselTarget;
            if (t == null || t.GetOrbit() != null) return;
            controlled = false;
            StopsGuarded++;
            Log.Info("KSPIE drive: its stop with the target '" + t.GetDisplayName() + "' (no orbit to match) made uncontrolled: the warp velocity taken off, the ship keeps its own (R30).");
        }

        // ------------------------------------------------------------------ R33: the saved warp velocity in KSP's fixed frame

        private const string FixedKey = "pgWarpFixed";
        private static readonly Dictionary<PartModule, Vector3d> pendingFixed = new Dictionary<PartModule, Vector3d>();

        /// <summary>
        /// KSPIE keeps the warp velocity it added to the orbit as a vector in the orbit's local frame, and saves it so. That
        /// frame turns with the planetarium's inverse rotation (<c>Planetarium.Zup</c> is built from its angle): a load resets
        /// the angle, and Kerbin turns it in the Space Center and the Tracking Station. A ship saved under warp and flown again
        /// from the Tracking Station got its warp velocity back turned by that angle, so the stop took the wrong vector off and
        /// left the ship with the warp speed times the angle (1.2e7 m/s, 0.04 c, at 32 c; found in game, R33). The mod saves
        /// the vector in the fixed frame beside KSPIE's own value (<c>pgWarpFixed</c> in the drive's module node) and turns it
        /// into the frame of the moment when the drive starts. A save without that value is read as KSPIE reads it.
        /// <c>PartModule.Save</c> and <c>Load</c> are patched for every module (a type test each; KSPIE's drive overrides
        /// neither), KSPIE's <c>OnStart</c> for its drive. A failure to patch is logged; the adapter still works.
        /// </summary>
        private static void PatchFrames(Type module)
        {
            try
            {
                const BindingFlags pub = BindingFlags.Instance | BindingFlags.Public;
                MethodInfo save = typeof(PartModule).GetMethod("Save", pub, null, new[] { typeof(ConfigNode) }, null);
                MethodInfo load = typeof(PartModule).GetMethod("Load", pub, null, new[] { typeof(ConfigNode) }, null);
                MethodInfo start = module.GetMethod("OnStart", pub | BindingFlags.DeclaredOnly, null, new[] { typeof(PartModule.StartState) }, null);
                if (save == null || load == null || start == null)
                {
                    Log.Warn("KSPIE drive: its saved warp velocity is left as KSPIE reads it (a method to patch was not found; R33).");
                    return;
                }
                var h = new Harmony("ProceduralGalaxies.Compat.Kspie");
                h.Patch(save, postfix: new HarmonyMethod(typeof(KspieDrive), nameof(SavePostfix)));
                h.Patch(load, postfix: new HarmonyMethod(typeof(KspieDrive), nameof(LoadPostfix)));
                h.Patch(start, postfix: new HarmonyMethod(typeof(KspieDrive), nameof(StartPostfix)));
                FramesPatched = true;
            }
            catch (Exception e)
            {
                Log.Warn("KSPIE drive: its saved warp velocity is left as KSPIE reads it (patching failed; R33): " + e.Message);
            }
        }

        private static void SavePostfix(PartModule __instance, ConfigNode __0)
        {
            KspieDrive d = Instance;
            if (d == null || Failure != null || __0 == null || __instance == null || !d.moduleType.IsInstanceOfType(__instance)) return;
            try
            {
                if (!(bool)d.enabled.GetValue(__instance)) return;
                // M1-VERIFY: KSPIE adds _headingAct to orbit.vel, which is in Planetarium.Zup's local frame (as Blueshift's cruise).
                Vector3d fixedV = Planetarium.Zup.LocalToWorld((Vector3d)d.heading.GetValue(__instance));
                __0.SetValue(FixedKey, ConfigNode.WriteVector(fixedV), true);
            }
            catch (Exception e)
            {
                Fail("saving the warp velocity", e);
            }
        }

        private static void LoadPostfix(PartModule __instance, ConfigNode __0)
        {
            KspieDrive d = Instance;
            if (d == null || Failure != null || __0 == null || __instance == null || !d.moduleType.IsInstanceOfType(__instance)) return;
            string s = __0.GetValue(FixedKey);
            if (string.IsNullOrEmpty(s)) pendingFixed.Remove(__instance);
            else
            {
                ForgetDestroyed();
                pendingFixed[__instance] = ConfigNode.ParseVector3D(s);
            }
        }

        /// <summary>
        /// Drops the entries of drives destroyed before their <c>OnStart</c> (their vessel unloaded or parked as it loaded):
        /// the key holds its part and vessel, so a left-over entry would keep them alive for the session (R42).
        /// </summary>
        private static void ForgetDestroyed()
        {
            List<PartModule> dead = null;
            foreach (PartModule m in pendingFixed.Keys)
                if (m == null) (dead ?? (dead = new List<PartModule>())).Add(m);
            if (dead != null)
                foreach (PartModule m in dead) pendingFixed.Remove(m);
        }

        private static void StartPostfix(PartModule __instance)
        {
            KspieDrive d = Instance;
            if (d == null || __instance == null || !pendingFixed.TryGetValue(__instance, out Vector3d fixedV)) return;
            pendingFixed.Remove(__instance);
            if (Failure != null || !FrameFixEnabled) return;
            try
            {
                if (!(bool)d.enabled.GetValue(__instance)) return;
                Vector3d was = (Vector3d)d.heading.GetValue(__instance);
                Vector3d now = Planetarium.Zup.WorldToLocal(fixedV);
                double cos = was.magnitude > 0 && now.magnitude > 0 ? Vector3d.Dot(was, now) / (was.magnitude * now.magnitude) : 1;
                double deg = Math.Acos(Math.Max(-1, Math.Min(1, cos))) * 180.0 / Math.PI;
                d.heading.SetValue(__instance, now);
                d.serialised.SetValue(__instance, ConfigNode.WriteVector(now));
                FramesTurned++;
                LastTurnDeg = deg;
                Log.Info("KSPIE drive: the saved warp velocity of '" + __instance.vessel?.vesselName + "' turned " + deg.ToString("0.######", CultureInfo.InvariantCulture) +
                         " degrees into the frame of now (R33).");
            }
            catch (Exception e)
            {
                Fail("restoring the warp velocity", e);
            }
        }

        // ------------------------------------------------------------------ R34: a drive works only for the active vessel

        /// <summary>Drives stopped because their ship was not the active vessel (R34), and the last one, for the dev routes.</summary>
        internal static int OffNotActive { get; private set; }
        internal static string LastOffNotActive { get; private set; }

        /// <summary>
        /// R34: a drive works only for the active vessel, the rule Blueshift's cruises follow (R20). KSPIE keeps warping a ship
        /// that is not the active one (switched away from, or seen in the Tracking Station or the Space Center): its warp
        /// velocity is in the orbit and nothing guards it there. Every ship but <paramref name="active"/> (null: every ship)
        /// with a drive on is stopped: a loaded one by KSPIE's own uncontrolled stop, an unloaded one in its saved part state.
        /// The count stopped.
        /// </summary>
        internal int StopAllBut(Vessel active, string why)
        {
            if (Failure != null || FlightGlobals.Vessels == null) return 0;
            int n = 0;
            foreach (Vessel v in new List<Vessel>(FlightGlobals.Vessels))
                if (v != null && v != active && StopNotActive(v, why)) n++;
            return n;
        }

        /// <summary>R34 for one ship that is not the active vessel; true when a drive was on and is now off.</summary>
        internal bool StopNotActive(Vessel v, string why)
        {
            if (Failure != null || v == null) return false;
            bool stopped = v.loaded ? Disengage(v, why + ", R34") : StopUnloaded(v, why);
            if (stopped)
            {
                OffNotActive++;
                LastOffNotActive = v.vesselName + " (" + why + ")";
            }
            return stopped;
        }

        /// <summary>
        /// An unloaded ship's drive stopped in its saved part state: the warp velocity taken off its orbit (from the fixed-frame
        /// value R33 saves, else KSPIE's own vector), every drive of the ship saved off with no warp velocity, as KSPIE's
        /// uncontrolled stop leaves it. The ship keeps its own velocity.
        /// </summary>
        private bool StopUnloaded(Vessel v, string why)
        {
            ProtoVessel pv = v.protoVessel;
            if (pv?.protoPartSnapshots == null || v.orbit == null || v.orbit.referenceBody == null) return false;
            try
            {
                string name = moduleType.Name;
                var nodes = new List<ConfigNode>();
                ConfigNode master = null;
                foreach (ProtoPartSnapshot p in pv.protoPartSnapshots)
                {
                    if (p?.modules == null) continue;
                    foreach (ProtoPartModuleSnapshot m in p.modules)
                    {
                        if (m?.moduleValues == null || m.moduleName != name) continue;
                        nodes.Add(m.moduleValues);
                        if (master == null && IsTrue(m.moduleValues, "IsEnabled") && !IsTrue(m.moduleValues, "IsSlave")) master = m.moduleValues;
                    }
                }
                if (master == null) return false;
                string fixedText = master.GetValue(FixedKey), localText = master.GetValue("serialisedwarpvector");
                Vector3d warp;
                string frame;
                if (!string.IsNullOrEmpty(fixedText))
                {
                    warp = Planetarium.Zup.WorldToLocal(ConfigNode.ParseVector3D(fixedText));
                    frame = "from KSP's fixed frame";
                }
                else if (!string.IsNullOrEmpty(localText))
                {
                    warp = ConfigNode.ParseVector3D(localText);
                    frame = "as KSPIE saved it";
                }
                else return false;
                Orbit o = v.orbit;
                double ut = Planetarium.GetUniversalTime();
                Vector3d pos = o.getRelativePositionAtUT(ut);
                Vector3d vel = o.getOrbitalVelocityAtUT(ut);
                // M1-VERIFY: as DriveCruises gives a cruise back (R20): the unloaded vessel's orbit is saved from v.orbit.
                o.UpdateFromStateVectors(pos, vel - warp, o.referenceBody, ut);
                foreach (ConfigNode n in nodes)
                {
                    n.SetValue("IsEnabled", "False", true);
                    n.SetValue("serialisedwarpvector", ConfigNode.WriteVector(Vector3d.zero), true);
                    n.RemoveValues(FixedKey);
                }
                Log.Info("KSPIE drive: " + (warp.magnitude / FlightConstants.SpeedOfLight).ToString("0.###", CultureInfo.InvariantCulture) + " c taken off '" +
                         v.vesselName + "' (" + why + ", R34; its warp velocity " + frame + "); it keeps its own " +
                         (vel - warp).magnitude.ToString("0.###", CultureInfo.InvariantCulture) + " m/s about " + o.referenceBody.bodyName + ".");
                return true;
            }
            catch (Exception e)
            {
                Fail("stopping an unloaded ship's drive", e);
                return false;
            }
        }

        private static bool IsTrue(ConfigNode n, string key) => bool.TryParse(n.GetValue(key), out bool b) && b;

        /// <summary>For the dev routes: whether a ship (loaded or not) has a KSPIE drive on; null when it has no drive.</summary>
        internal bool? DriveOn(Vessel v)
        {
            if (Failure != null || v == null) return null;
            if (v.loaded) return Drives(v).Count > 0 ? IsEngaged(v) : (bool?)null;
            bool any = false, on = false;
            if (v.protoVessel?.protoPartSnapshots != null)
                foreach (ProtoPartSnapshot p in v.protoVessel.protoPartSnapshots)
                    if (p?.modules != null)
                        foreach (ProtoPartModuleSnapshot m in p.modules)
                            if (m?.moduleValues != null && m.moduleName == moduleType.Name)
                            {
                                any = true;
                                on |= IsTrue(m.moduleValues, "IsEnabled");
                            }
            return any ? on : (bool?)null;
        }
    }
}
