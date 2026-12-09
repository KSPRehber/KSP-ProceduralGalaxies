#if PG_AGENT_BRIDGE
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using KSPAchievements;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Sky;
using ProceduralGalaxies.Core.Travel;
using ProceduralGalaxies.Persistence;
using ProceduralGalaxies.PhysicsFixes;
using ProceduralGalaxies.Pool;
using ProceduralGalaxies.Stars;
using ProceduralGalaxies.Swap;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// P4 step 0 probes (docs/p4-plan.md step 0, P0.1-P0.8; docs/research/25-inflight-travel.md §4.4-4.5, P0.9-P0.16), on
    /// the agent bridge, driven by <c>tools/ingame/p4step0.py</c>. Dev only: it moves vessels, skips time, re-skins the pool
    /// in flight and writes saves. Every route logs what it did and refuses (<c>{ok:false, reason}</c>) in the wrong scene.
    /// Body values are strings or numbers; booleans are "true"/"false".
    /// <list type="bullet">
    /// <item>GET /travel/probe/state: scene, clock, every vessel (loaded, packed, REF, situation, distance from where its
    /// orbit says it is), the active vessel (star, origin distance, attitude, patches, warp limits, exit status), the
    /// dominant body and reverse chain, <c>overrideOrbit</c>, the unpack hold and its countdown, Krakensbane's frame velocity,
    /// the floating-origin and terrain-shader offsets, per shown slot its PQS state and CommNet occluder radius, Scatterer.</item>
    /// <item>GET /travel/probe/world: clock and saved clock, alarms, contracts, space objects (P0.2).</item>
    /// <item>GET /travel/probe/roster: crew with status, respawn time, flight and career logs, XP with and without pool
    /// entries (P0.5, P0.6).</item>
    /// <item>GET /travel/probe/last: the last teleport, reskin, trip, reload and switch, with the times the host measured
    /// afterwards (unpack, scene load), the origin track after the last teleport (distance from the world origin per frame,
    /// origin shifts), and the recent events (SOI changes, rails, vessel destroys, scene loads).</item>
    /// <item>GET /travel/probe/nodes: the active vessel's maneuver nodes (P0.3).</item>
    /// <item>POST /travel/probe/pack {hold}: every loaded vessel on rails, then the unpack hold (physics ticks).</item>
    /// <item>POST /travel/probe/skip {dt | ut, force, driftPerUt}: <c>Planetarium.SetUniversalTime</c>; in flight only with
    /// every loaded vessel packed unless <c>force</c>. Keeps each vessel's orbit for /skip-check.</item>
    /// <item>GET /travel/probe/skip-check: every vessel against its pre-skip orbit propagated to now (SMA, ECC, position), each
    /// with a class (drift within a budget relative to orbit size and UT, or a named error) and the failures listed.</item>
    /// <item>POST /travel/probe/alarms {offsets: "s,s,...", clear, vessel}: raw stock alarms at now + offset (no pause, no message);
    /// with vessel true they belong to the active vessel (its persistentId), as stock's vessel alarms do.</item>
    /// <item>POST /travel/probe/rewrite {pid, orbit: arrival|keep, arrival params, sit, rot: keep|reset|write, target:
    /// keep|clear|&lt;body&gt;, maneuver: "x,y,z"|clear, maneuverDt, save}: Tracking Station. Rewrites a vessel's VESSEL node
    /// (D5 ORBIT values from Core, REF, PG_BODY, sit, rot, TARGET, FLIGHTPLAN) and loads it again (P0.1, P0.3, P0.4, P0.7).</item>
    /// <item>POST /travel/probe/orbit-check {pid}: the vessel's orbit against Core's propagation of the values last written
    /// for it, at five times (P0.1, P0.11, P0.13).</item>
    /// <item>POST /travel/probe/node {axes | dv: "x,y,z", dtS, keep, clear, force}: stock maneuver nodes with unit ΔV and how
    /// the velocity changes at the node time against radial-out, orbit normal and prograde (P0.3); refuses on a degenerate orbit.</item>
    /// <item>POST /travel/probe/teleport {to: proxy|kerbol, shape: arrival|circular|escape, body, altitudeM, inclinationDeg,
    /// meanAnomalyDeg, arrival params, afterSwap, hold, watchS, recentre: none|driver|setOffset|precise, legacyPack}:
    /// <c>SetShipOrbit</c> in flight (A1), then <c>FrameSafety.AfterSwap</c> (P0.7, P0.11).</item>
    /// <item>POST /travel/probe/prepare {star}: generates a system on a worker for the in-flight re-skin.</item>
    /// <item>POST /travel/probe/reskin-inflight {star, split, splitDelayFrames, pqsReset, commnetReset, failAt, recover}:
    /// flight, vessel outside the pool system: backup protos, park, apply, ResetAndWait, restore, CommNet reset (P0.9, P0.10,
    /// P0.16).</item>
    /// <item>POST /travel/probe/reload {orbit: arrival|keep, arrival params, dt, rot: write|reset|keep, force}: variant C, the
    /// soft flight reload onto an edited proto (P0.13); refuses unless the traveller is in orbit above the air and the
    /// rotating-frame altitude and stock is clear to save.</item>
    /// <item>POST /travel/probe/switch {pid}: stock's switch to an unloaded vessel, timed (baseline for P0.13).</item>
    /// <item>POST /travel/probe/hire {count, trait}: new crew through the stock roster (career: hired applicants).</item>
    /// <item>POST /travel/probe/trip {star | "kerbol", mode: scene|reload, dt, holdRadiusM, split, failAt, recover,
    /// ignoreGate, arrival params}: the whole in-flight trip with the gate, the hop out of L, the re-skin and the insertion
    /// (P0.14, P0.15, P0.8).</item>
    /// <item>POST /travel/probe/stash {pid}, /unstash {pid}: a crewed pool vessel taken out of the flight state and out of
    /// PARKED (kept in memory and in pg-travelprobe-stash.cfg), and put back (P0.5).</item>
    /// <item>POST /travel/probe/progress {body, action: read|reach|complete, part, all}: progress nodes of pool slots (P0.6).</item>
    /// <item>POST /travel/probe/crew-log {kerbal, type, target, archive}: a flight-log entry, archived (P0.6).</item>
    /// <item>POST /travel/probe/rename {pid, name}: names a test vessel, so /remove-vessels can find it later.</item>
    /// <item>POST /travel/probe/reset: clears a stuck busy flag or pending arrival.</item>
    /// <item>POST /travel/probe/contracts {accept}: accepts the first offered contracts (career, P0.2's contract check).</item>
    /// <item>POST /travel/probe/quicksave {name}: stock's quicksave (F5) in flight, start scene FLIGHT (P0.9, P0.15).</item>
    /// <item>POST /travel/probe/f9 {name}: stock's quickload into flight (F9) of a quicksave made in flight (P0.15).</item>
    /// </list>
    /// Arrival parameters (rewrite, teleport, reload, trip): <c>to</c> (proxy | kerbol; default the other star),
    /// <c>aim</c> (planner | direct; direct when <c>ecc</c> is given), <c>rEntry</c> (m, 5e11), <c>vInf</c> (m/s, 5000),
    /// <c>periapsisM</c> (the planner's preferred periapsis), <c>ecc</c> (direct: sets v∞ from the periapsis), <c>dir</c>
    /// ("x,y,z" incoming direction in the destination's frame; default the galactic direction between the two stars).
    /// </summary>
    internal static class TravelProbe
    {
        private const string Prefix = "/travel/probe/";
        private const string BackupSave = "pg-before-trip";
        private const string StashFile = "pg-travelprobe-stash.cfg";

        public static object Dispatch(string method, string path, IDictionary<string, object> body)
        {
            if (path == null || !path.StartsWith(Prefix, StringComparison.Ordinal)) return null;
            string key = method + " " + path;
            try
            {
                TravelProbeHost.Ensure();
                switch (key)
                {
                    case "GET /travel/probe/state": return State();
                    case "GET /travel/probe/clock": return Clock();
                    case "GET /travel/probe/world": return World();
                    case "GET /travel/probe/roster": return Roster();
                    case "GET /travel/probe/last": return Last();
                    case "GET /travel/probe/nodes": return Nodes();
                    case "POST /travel/probe/pack": return Pack(body);
                    case "POST /travel/probe/skip": return Skip(body);
                    case "GET /travel/probe/skip-check": return SkipCheck();
                    case "POST /travel/probe/alarms": return Alarms(body);
                    case "POST /travel/probe/rewrite": return Rewrite(body);
                    case "POST /travel/probe/orbit-check": return OrbitCheck(body);
                    case "POST /travel/probe/node": return Node(body);
                    case "POST /travel/probe/teleport": return Teleport(body);
                    case "POST /travel/probe/prepare": return Prepare(body);
                    case "POST /travel/probe/reskin-inflight": return StartRun(body, false);
                    case "POST /travel/probe/trip": return StartRun(body, true);
                    case "POST /travel/probe/reload": return Reload(body);
                    case "POST /travel/probe/switch": return Switch(body);
                    case "POST /travel/probe/stash": return Stash(body);
                    case "POST /travel/probe/unstash": return Unstash(body);
                    case "POST /travel/probe/progress": return Progress(body);
                    case "POST /travel/probe/crew-log": return CrewLog(body);
                    case "POST /travel/probe/rename": return Rename(body);
                    case "POST /travel/probe/reset": return Reset();
                    case "POST /travel/probe/contracts": return AcceptContracts(body);
                    case "POST /travel/probe/f9": return QuickLoad(body);
                    case "POST /travel/probe/quicksave": return QuickSave(body);
                    case "POST /travel/probe/hire": return Hire(body);
                    default: return null;
                }
            }
            catch (Exception e)
            {
                Log.Error("Travel probe " + key + " threw: " + e);
                return Refuse(e.GetType().Name + ": " + e.Message);
            }
        }

        // ================================================================== reads

        /// <summary>
        /// GET /travel/probe/clock: the UT and the host's physics tick count read together, the warp rate and fixed step, so
        /// a script can measure the clock's step per tick at any UT (research 26 test T1).
        /// </summary>
        private static object Clock()
        {
            TravelProbeHost h = TravelProbeHost.Instance;
            return new Dictionary<string, object>
            {
                { "ok", h != null }, { "ut", Planetarium.GetUniversalTime() }, { "tick", h != null ? h.FixedTicks : -1 },
                { "warpRate", TimeWarp.CurrentRate }, { "fixedDeltaTime", Time.fixedDeltaTime },
            };
        }

        private static object State()
        {
            var d = Ok("state");
            d["scene"] = HighLogic.LoadedScene.ToString();
            d["ut"] = Now;
            d["savedUt"] = HighLogic.CurrentGame?.flightState?.universalTime;
            d["busy"] = busy;
            GalaxyScenario sc = GalaxyScenario.Instance;
            d["currentSystem"] = sc?.CurrentSystem?.ToString();
            d["parkedCount"] = sc?.Parked.Count;
            d["revertBlocked"] = sc?.RevertBlocked;
            d["overrideOrbit"] = FlightGlobals.overrideOrbit;
            d["unpackHold"] = UnpackHold();
            d["dominantBody"] = HighLogic.LoadedSceneIsFlight ? Name(SafeDominantBody()) : null;
            var reverse = new List<object>();
            if (FlightGlobals.Bodies != null)
                foreach (CelestialBody b in FlightGlobals.Bodies)
                    if (b != null && b.orbitDriver != null && b.orbitDriver.reverse) reverse.Add(b.bodyName);
            d["reverseChain"] = reverse;
            d["frameVel"] = FrameVel();
            d["originOffset"] = FloatingOrigin.fetch != null ? Vec(FloatingOrigin.Offset) : null;
            d["terrainShaderOffset"] = FloatingOrigin.fetch != null ? (object)FloatingOrigin.TerrainShaderOffset.magnitude : null;
            d["warpRate"] = TimeWarp.fetch != null ? (object)TimeWarp.CurrentRate : null;
            d["star"] = new Dictionary<string, object>
            {
                { "sceneStar", Name(ActiveStar.ForScene()) },
                { "sunLightTarget", Sun.Instance != null ? Name(Sun.Instance.sun) : null },
                { "sunBody", Name(FlightIntegrator.sunBody) },
            };
            var vessels = new List<object>();
            if (FlightGlobals.Vessels != null)
                foreach (Vessel v in FlightGlobals.Vessels)
                    if (v != null && vessels.Count < 80) vessels.Add(VesselRow(v));
            d["vessels"] = vessels;
            d["active"] = HighLogic.LoadedSceneIsFlight && FlightGlobals.ActiveVessel != null ? ActiveRow(FlightGlobals.ActiveVessel) : null;
            var slots = new List<object>();
            foreach (PoolSlot s in PoolRegistry.Slots)
                if (!s.IsParked && s.Body != null) slots.Add(SlotRow(s));
            d["slots"] = slots;
            d["scatterer"] = new Dictionary<string, object>
            {
                { "present", Compat.ScattererAtmo.Present }, { "active", Compat.ScattererAtmo.Active }, { "atmos", Compat.ScattererAtmo.AtmoCount },
                { "failure", Compat.ScattererAtmo.Failure },
            };
            d["commNet"] = CommNet.CommNetNetwork.Initialized;
            return d;
        }

        private static Dictionary<string, object> VesselRow(Vessel v)
        {
            Orbit o = v.orbitDriver != null ? v.orbit : null;
            CelestialBody body = o?.referenceBody;
            var d = new Dictionary<string, object>
            {
                { "pid", Pid(v) }, { "persistentId", v.persistentId }, { "name", Shown(v.vesselName) }, { "type", v.vesselType.ToString() },
                { "loaded", v.loaded }, { "packed", v.packed }, { "situation", v.situation.ToString() },
                { "mainBody", Name(body) }, { "ref", body != null ? body.flightGlobalsIndex : -1 }, { "star", body != null ? Name(ActiveStar.StarOf(body)) : null },
                { "poolSlot", PoolRegistry.Find(body)?.Definition.InternalName },
                { "sma", o?.semiMajorAxis }, { "ecc", o?.eccentricity },
                { "protoRef", v.protoVessel?.orbitSnapShot?.ReferenceBodyIndex },
                { "crew", v.loaded ? v.GetCrewCount() : v.protoVessel?.GetVesselCrew()?.Count },
                // P4 step 8: where a landed vessel stands and how many parts it has, loaded or not (the exit test's "where it was").
                { "lat", v.latitude }, { "lon", v.longitude }, { "alt", v.altitude },
                { "partCount", v.loaded && v.parts != null ? v.parts.Count : v.protoVessel?.protoPartSnapshots?.Count },
            };
            if (o != null && body != null && !v.LandedOrSplashed)
            {
                // Where the vessel is drawn against where its orbit puts it now (world axes = the orbit's .xzy).
                Vector3d actual = v.GetWorldPos3D() - body.position;
                d["orbitPosErrM"] = (actual - o.getRelativePositionAtUT(Now).xzy).magnitude;
            }
            return d;
        }

        private static Dictionary<string, object> ActiveRow(Vessel v)
        {
            var d = VesselRow(v);
            CelestialBody body = v.mainBody;
            CelestialBody star = ActiveStar.ForVessel(v);
            d["vesselStar"] = Name(star);
            d["worldDistance"] = (double)v.transform.position.magnitude;
            d["altitude"] = v.altitude;
            d["parts"] = v.parts != null ? v.parts.Count : 0;
            d["geeForce"] = v.geeForce;
            d["rotation"] = Quat(v.transform.rotation);
            d["srfRelRotation"] = Quat(v.srfRelRotation);
            var crewNames = new List<string>();
            foreach (ProtoCrewMember c in v.GetVesselCrew()) crewNames.Add(c.name);
            d["crewNames"] = crewNames;
            // P4 step 7 (O15, stock CommNet): the vessel's link and control.
            try
            {
                CommNet.CommNetVessel cn = v.connection as CommNet.CommNetVessel;
                d["commNet"] = cn == null ? null : new Dictionary<string, object>
                {
                    { "connected", cn.IsConnected }, { "home", cn.IsConnectedHome }, { "control", cn.ControlState.ToString() },
                    { "signal", cn.SignalStrength }, { "hops", cn.ControlPath != null ? cn.ControlPath.Count : 0 },
                    { "enabled", HighLogic.CurrentGame?.Parameters?.CustomParams<CommNet.CommNetParams>()?.enableGroundStations },
                    { "network", CommNet.CommNetScenario.CommNetEnabled },
                };
            }
            catch (Exception ex)
            {
                d["commNet"] = "failed: " + ex.Message;
            }
            if (Expected.TryGetValue(v.id, out Expectation e))
            {
                if (e.Rot.HasValue) d["rotErrDeg"] = (double)Quaternion.Angle(v.srfRelRotation, e.Rot.Value);
                if (e.WorldAttitude.HasValue) d["attitudeErrDeg"] = (double)Quaternion.Angle(v.transform.rotation, e.WorldAttitude.Value);
            }
            Orbit o = v.orbit;
            if (o != null)
            {
                // Angle between the vessel's nose (transform.up) and prograde: a sanity check of the attitude after a move.
                Vector3d prograde = o.getOrbitalVelocityAtUT(Now).xzy;
                if (prograde.sqrMagnitude > 0) d["noseToProgradeDeg"] = Vector3d.Angle(v.transform.up, prograde);
                d["orbit"] = OrbitRow(o);
            }
            d["orbitOriginDistanceM"] = OrbitOriginDistance(v);
            // Each optional block is guarded: a broken orbit (NaN state) made ExitDetector throw and the whole route refuse in
            // the first P0.11 run, which is where "parts: 26 of None" came from.
            Guarded(d, "frame", () => FrameRow(v));
            ITargetable t = FlightGlobals.fetch != null ? FlightGlobals.fetch.VesselTarget : null;
            d["target"] = t != null ? t.GetName() : null;
            Guarded(d, "patchesInfo", () => PatchRows(v, d));
            Guarded(d, "warpInfo", () => WarpRows(v, body, d));
            Guarded(d, "exit", () => Exit(v, star));
            return d;
        }

        private static void Guarded(Dictionary<string, object> d, string key, Func<object> read)
        {
            try
            {
                object value = read();
                if (value != null) d[key] = value;
            }
            catch (Exception e)
            {
                d[key + "Error"] = e.GetType().Name + ": " + e.Message;
            }
        }

        /// <summary>
        /// Where the vessel is against its body's air and rotating frame, whether stock would save now, and whether its orbit
        /// is degenerate (near-radial: prograde within ~25° of radial, which breaks stock's patched conics).
        /// </summary>
        private static Dictionary<string, object> FrameRow(Vessel v)
        {
            CelestialBody b = v.mainBody;
            if (b == null) return null;
            double rotAlt = b.rotates ? b.inverseRotThresholdAltitude : 0;
            var d = new Dictionary<string, object>
            {
                { "atmosphereDepth", b.atmosphere ? b.atmosphereDepth : 0 }, { "inAtmosphere", b.atmosphere && v.altitude < b.atmosphereDepth },
                { "rotatingFrameAltitude", rotAlt }, { "aboveRotatingFrame", !b.rotates || v.altitude > rotAlt },
                { "refFrameIsRotating", FlightGlobals.RefFrameIsRotating },
                { "clearToSave", FlightGlobals.ClearToSave(false).ToString() },
                { "orbitDriverMode", v.orbitDriver != null ? v.orbitDriver.updateMode.ToString() : null },
                { "landed", v.Landed }, { "splashed", v.Splashed },
            };
            Orbit o = v.orbit;
            if (o != null)
            {
                Vector3d r = o.getRelativePositionAtUT(Now), vel = o.getOrbitalVelocityAtUT(Now);
                double radialDot = r.sqrMagnitude > 0 && vel.sqrMagnitude > 0 ? Vector3d.Dot(r.normalized, vel.normalized) : double.NaN;
                d["peA"] = o.PeA;
                d["apA"] = o.eccentricity < 1 ? (object)o.ApA : null;
                d["radialDot"] = radialDot;
                d["nearRadial"] = !(Math.Abs(radialDot) < 0.9);
                d["periapsisClearOfAir"] = o.PeR > b.Radius + (b.atmosphere ? b.atmosphereDepth : 0);
            }
            return d;
        }

        private static object PatchRows(Vessel v, Dictionary<string, object> d)
        {
            PatchedConicSolver solver = v.patchedConicSolver;
            if (solver != null)
            {
                var patches = new List<object>();
                if (solver.patches != null)
                    foreach (Orbit p in solver.patches)
                        if (p != null && p.activePatch && patches.Count < 160)
                            patches.Add(new Dictionary<string, object>
                            {
                                { "body", Name(p.referenceBody) }, { "start", p.patchStartTransition.ToString() }, { "end", p.patchEndTransition.ToString() },
                                { "startUT", p.StartUT }, { "endUT", p.EndUT }, { "ecc", p.eccentricity }, { "peR", p.PeR },
                                { "encounter", Name(p.closestEncounterBody) }, { "encounterLevel", p.closestEncounterLevel.ToString() },
                            });
                d["patches"] = patches;
                d["patchLimit"] = GameSettings.CONIC_PATCH_LIMIT;
                d["patchesAhead"] = solver.patchesAhead;
                d["morePatchesAhead"] = solver.MorePatchesAhead;
                d["maxTotalPatches"] = solver.maxTotalPatches;
                d["maneuverNodes"] = solver.maneuverNodes != null ? solver.maneuverNodes.Count : 0;
            }
            return null;
        }

        private static object WarpRows(Vessel v, CelestialBody body, Dictionary<string, object> d)
        {
            if (TimeWarp.fetch != null && body != null)
            {
                var rates = new List<object>();
                float[] w = TimeWarp.fetch.warpRates;
                for (int i = 0; w != null && i < w.Length; i++)
                {
                    double limit = TimeWarp.fetch.GetAltitudeLimit(i, body);
                    rates.Add(new Dictionary<string, object> { { "rate", w[i] }, { "altitudeLimit", limit }, { "allowed", v.altitude > limit } });
                }
                d["warpRates"] = rates;
                d["maxWarpIndex"] = TimeWarp.fetch.GetMaxRateForAltitude(v.altitude, body);
            }
            return null;
        }

        /// <summary>
        /// How far the world origin is from where the vessel's orbit puts it (double state: reference body position + orbit
        /// driver position − CoM offset, as OrbitDriver.updateFromParameters places it). Its transform can differ from this in
        /// the frame of an orbit set (float rounding of a ~1e13 m position, see <see cref="DoTeleport"/>).
        /// </summary>
        internal static double? OrbitOriginDistance(Vessel v) =>
            PreciseFloatingOrigin.TryGetVesselWorldPosition(v, out Vector3d p) ? p.magnitude : (double?)null;

        /// <summary>The vessel's state about its star (Core's ExitDetector, the gate's cruise row input).</summary>
        private static Dictionary<string, object> Exit(Vessel v, CelestialBody star)
        {
            if (v.orbit == null || star == null) return null;
            double ut = Now;
            Vector3d r = v.orbit.getRelativePositionAtUT(ut), vel = v.orbit.getOrbitalVelocityAtUT(ut);
            CelestialBody b = v.mainBody;
            for (int i = 0; b != null && b != star && b.orbit != null && i < 16; i++)
            {
                r += b.orbit.getRelativePositionAtUT(ut);
                vel += b.orbit.getOrbitalVelocityAtUT(ut);
                b = b.referenceBody;
            }
            if (b != star) return null;
            ExitStatus s = ExitDetector.Evaluate(new Double3(r.x, r.y, r.z), new Double3(vel.x, vel.y, vel.z), star.gravParameter, ut, new TravelSettings());
            return new Dictionary<string, object>
            {
                { "state", s.State.ToString() }, { "distanceM", s.DistanceM }, { "isEscaping", s.IsEscaping }, { "timeToExitS", s.TimeToExitS },
                { "radialSpeedMps", s.RadialSpeedMps },
            };
        }

        private static Dictionary<string, object> OrbitRow(Orbit o) => new Dictionary<string, object>
        {
            { "body", Name(o.referenceBody) }, { "ref", o.referenceBody != null ? o.referenceBody.flightGlobalsIndex : -1 },
            { "sma", o.semiMajorAxis }, { "ecc", o.eccentricity }, { "inc", o.inclination }, { "lan", o.LAN }, { "argPe", o.argumentOfPeriapsis },
            { "mEp", o.meanAnomalyAtEpoch }, { "epoch", o.epoch }, { "peR", o.PeR }, { "radius", o.getRelativePositionAtUT(Now).magnitude },
        };

        private static Dictionary<string, object> SlotRow(PoolSlot s)
        {
            CelestialBody b = s.Body;
            var d = new Dictionary<string, object>
            {
                { "slot", s.Definition.Slot }, { "internalName", s.Definition.InternalName }, { "live", s.CurrentId?.ToString() },
                { "displayName", b.displayName }, { "radius", b.Radius }, { "atmosphere", b.atmosphere }, { "isStar", b.isStar },
            };
            PQS pqs = b.pqsController;
            if (pqs != null)
                d["pqs"] = new Dictionary<string, object>
                {
                    { "started", pqs.isStarted }, { "alive", pqs.isAlive }, { "active", pqs.isActive }, { "quads", pqs.quads != null },
                    { "inPqsArray", BodyReskinner.InPqsArray(pqs) },
                };
            d["occluder"] = Occluder(b);
            return d;
        }

        private static readonly FieldInfo CommNetOccluderField =
            typeof(CommNet.CommNetBody).GetField("occluder", BindingFlags.NonPublic | BindingFlags.Instance);

        /// <summary>
        /// The CommNet occluder stock built for a body (research 25 §1.5): its X radius against what <c>CreateOccluder</c>
        /// would build now from the body's current radius. M1-VERIFY: field names from the 1.12.5 decompile
        /// (<c>CommNetBody.occluder</c>, <c>OccluderHorizonCulling.radiusXRecip</c>).
        /// </summary>
        private static Dictionary<string, object> Occluder(CelestialBody b)
        {
            var cnb = b.GetComponent<CommNet.CommNetBody>();
            if (cnb == null) return null;
            object occ = CommNetOccluderField != null ? CommNetOccluderField.GetValue(cnb) : null;
            double? radius = null;
            if (occ != null)
            {
                FieldInfo f = null;
                for (Type t = occ.GetType(); t != null && f == null; t = t.BaseType)
                    f = t.GetField("radiusXRecip", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
                if (f != null && f.GetValue(occ) is double recip && recip != 0) radius = 1 / recip;
            }
            double multiplier = 1;
            if (HighLogic.CurrentGame?.Parameters != null)
            {
                var p = HighLogic.CurrentGame.Parameters.CustomParams<CommNet.CommNetParams>();
                if (p != null) multiplier = b.atmosphere ? p.occlusionMultiplierAtm : p.occlusionMultiplierVac;
            }
            double expected = b.Radius * b.scaledRadiusHorizonMultiplier * multiplier * b.scaledElipRadMult.x;
            return new Dictionary<string, object>
            {
                { "type", occ?.GetType().Name }, { "radius", radius }, { "expected", expected },
                { "matches", radius.HasValue && Math.Abs(radius.Value - expected) <= 1e-6 * Math.Max(1, expected) },
            };
        }

        private static object World()
        {
            var d = Ok("world");
            d["scene"] = HighLogic.LoadedScene.ToString();
            d["mode"] = HighLogic.CurrentGame?.Mode.ToString();
            d["ut"] = Now;
            d["savedUt"] = HighLogic.CurrentGame?.flightState?.universalTime;
            // P4 step 7: World Firsts pay per system (O12).
            d["funds"] = Funding.Instance != null ? (object)Funding.Instance.Funds : null;
            d["science"] = ResearchAndDevelopment.Instance != null ? (object)ResearchAndDevelopment.Instance.Science : null;
            d["reputation"] = Reputation.Instance != null ? (object)Reputation.Instance.reputation : null;
            var alarms = new List<object>();
            if (AlarmClockScenario.Instance != null && AlarmClockScenario.Instance.alarms != null)
                foreach (AlarmTypeBase a in AlarmClockScenario.Instance.alarms.Values)
                    alarms.Add(new Dictionary<string, object>
                    {
                        { "id", a.Id }, { "title", a.title }, { "ut", a.ut }, { "triggered", a.Triggered }, { "actioned", a.Actioned },
                        { "type", a.TypeName }, { "timeToAlarm", a.TimeToAlarm }, { "vesselId", a.vesselId },
                    });
            d["alarms"] = alarms;
            var contracts = new List<object>();
            if (Contracts.ContractSystem.Instance != null)
                foreach (Contracts.Contract c in Contracts.ContractSystem.Instance.Contracts)
                    contracts.Add(new Dictionary<string, object>
                    {
                        { "title", c.Title }, { "state", c.ContractState.ToString() }, { "deadline", c.DateDeadline }, { "expire", c.DateExpire },
                    });
            d["contracts"] = contracts;
            var objects = new List<object>();
            if (FlightGlobals.Vessels != null)
                foreach (Vessel v in FlightGlobals.Vessels)
                    if (v != null && v.vesselType == VesselType.SpaceObject) objects.Add(v.vesselName);
            d["spaceObjects"] = objects;
            d["spaceObjectCount"] = objects.Count;
            return d;
        }

        private static object Roster()
        {
            KerbalRoster roster = HighLogic.CurrentGame?.CrewRoster;
            if (roster == null) return Refuse("No game loaded.");
            var list = new List<object>();
            foreach (ProtoCrewMember c in roster.Crew) list.Add(CrewRow(c));
            var d = Ok("roster");
            d["crew"] = list;
            d["ut"] = Now;
            d["stashed"] = Stashed.Count;
            return d;
        }

        private static Dictionary<string, object> CrewRow(ProtoCrewMember c)
        {
            var noPool = new FlightLog();
            var career = new List<object>();
            foreach (FlightLog.Entry e in c.careerLog.Entries)
            {
                career.Add(e.flight + " " + e.type + " " + e.target);
                if (e.target == null || !e.target.StartsWith("PGSlot", StringComparison.Ordinal)) noPool.AddEntry(e);
            }
            var flight = new List<object>();
            foreach (FlightLog.Entry e in c.flightLog.Entries) flight.Add(e.flight + " " + e.type + " " + e.target);
            return new Dictionary<string, object>
            {
                { "name", c.name }, { "status", c.rosterStatus.ToString() }, { "type", c.type.ToString() }, { "trait", c.trait },
                { "experienceLevel", c.experienceLevel }, { "experience", c.experience }, { "respawnUT", c.UTaR }, { "inactive", c.inactive },
                { "careerLog", career }, { "flightLog", flight },
                { "xpCalculated", KerbalRoster.CalculateExperience(c.careerLog) },
                { "xpWithoutPoolEntries", KerbalRoster.CalculateExperience(noPool) },
            };
        }

        private static object Last()
        {
            TravelProbeHost h = TravelProbeHost.Instance;
            var d = Ok("last");
            d["busy"] = busy;
            d["teleport"] = h.LastTeleport;
            d["watch"] = h.WatchResult;
            d["originTrack"] = h.OriginTrack;
            d["reskin"] = h.LastReskin;
            d["trip"] = h.LastTrip;
            d["arrival"] = h.LastArrival;
            d["pendingArrival"] = h.Pending != null ? h.Pending.Kind : null;
            d["soiEvents"] = h.SoiEvents;
            d["events"] = new List<object>(h.Events);
            return d;
        }

        private static object Nodes()
        {
            if (!HighLogic.LoadedSceneIsFlight || FlightGlobals.ActiveVessel == null) return Refuse("Only in flight, with an active vessel.");
            PatchedConicSolver solver = FlightGlobals.ActiveVessel.patchedConicSolver;
            if (solver == null) return Refuse("The active vessel has no patched-conic solver.");
            var list = new List<object>();
            foreach (ManeuverNode n in solver.maneuverNodes)
                list.Add(new Dictionary<string, object> { { "ut", n.UT }, { "dv", Vec(n.DeltaV) } });
            var d = Ok(list.Count + " maneuver nodes");
            d["nodes"] = list;
            d["ut"] = Now;
            return d;
        }

        // ================================================================== pack, skip, alarms

        private static object Pack(IDictionary<string, object> body)
        {
            if (!HighLogic.LoadedSceneIsFlight) return Refuse("Only in flight.");
            if (busy != null) return Refuse("Busy: " + busy);
            int hold = (int)Num(body, "hold", FrameSafety.DefaultUnpackHoldFrames);
            List<object> packed = PackAll(hold);
            Log.Info("Travel probe: packed " + packed.Count + " loaded vessels, unpack hold " + hold + " ticks");
            var d = Ok("Packed " + packed.Count + " vessels, hold " + hold);
            d["packed"] = packed;
            d["unpackHold"] = UnpackHold();
            return d;
        }

        /// <summary>
        /// Every loaded vessel on rails, then the unpack hold. M1-VERIFY: <c>Vessel.GoOnRails()</c> on loaded vessels at 1× is
        /// what <c>FlightGlobals.PrepForOrbitSet</c> does (decompile, research 25 §2.2); the hold counts physics ticks, and a
        /// later call overwrites an earlier one (§2.2).
        /// </summary>
        private static List<object> PackAll(int hold, Vessel except = null)
        {
            var packed = new List<object>();
            foreach (Vessel v in FlightGlobals.VesselsLoaded.ToArray())
                if (v != null && !v.packed && v != except)
                {
                    v.GoOnRails();
                    packed.Add(Shown(v.vesselName));
                }
            FrameSafety.HoldVesselUnpack(hold);
            return packed;
        }

        /// <summary>
        /// On the ground (landed, splashed or on the launch site). <c>GoOnRails</c> on such a vessel sets its OrbitDriver to IDLE
        /// (Assembly-CSharp:Vessel.cs GoOnRails), and IDLE keeps rebuilding the orbit from the kinematic rigidbody
        /// (OrbitDriver.TrackRigidbody: velocity = the body's rotating-frame velocity, so "at rest"). Packing it before
        /// SetShipOrbit is what broke the first P0.3/P0.7/P0.11/P0.12 runs: see <see cref="DoTeleport"/>.
        /// </summary>
        private static bool OnGround(Vessel v) => v.LandedOrSplashed || v.situation == Vessel.Situations.PRELAUNCH;

        private sealed class VesselSnap
        {
            public string Name, Situation, Kind;
            public Orbit Orbit;
            public CelestialBody Body;
            public bool Packed, Loaded, Landed;
            public double Lat, Lon, Alt;
        }

        /// <summary>
        /// What a vessel's orbit should do over a long skip: "stable" (closed, inside its SOI, periapsis above the air or the
        /// surface: must stay on the same orbit), "escaping" (hyperbolic or apoapsis beyond the SOI: may leave for the parent
        /// body), "unstable" (periapsis in the air or below the surface: stock may crash or delete it), "landed", "none".
        /// </summary>
        private static string OrbitKind(Vessel v)
        {
            if (v.LandedOrSplashed) return "landed";
            Orbit o = v.orbit;
            CelestialBody b = v.mainBody;
            if (o == null || b == null) return "none";
            double soi = b.sphereOfInfluence;
            if (!(o.eccentricity < 1) || (!double.IsInfinity(soi) && o.ApR >= soi)) return "escaping";
            if (o.PeR <= b.Radius + (b.atmosphere ? b.atmosphereDepth : 0)) return "unstable";
            return "stable";
        }

        private static readonly Dictionary<Guid, VesselSnap> skipSnaps = new Dictionary<Guid, VesselSnap>();
        private static double skipFrom = double.NaN, skipTo = double.NaN;
        private static Dictionary<string, object> skipWorldBefore;

        /// <summary>
        /// The along-track clock error /skip-check accepts as UT-precision drift, per second of UT (default 1e-10: 1.1 s at
        /// UT 1.1e10, 0.09 s at 100 years). Set with <c>POST skip {driftPerUt}</c>.
        /// </summary>
        private static double driftPerUt = 1e-10;

        private static object Skip(IDictionary<string, object> body)
        {
            GameScenes scene = HighLogic.LoadedScene;
            if (scene != GameScenes.TRACKSTATION && scene != GameScenes.SPACECENTER && scene != GameScenes.FLIGHT)
                return Refuse("Only in the Tracking Station, the Space Center or flight (scene is " + scene + ").");
            if (busy != null) return Refuse("Busy: " + busy);
            if (Planetarium.fetch == null) return Refuse("No Planetarium here.");
            double now = Now;
            double target = Str(body, "ut") != null ? Num(body, "ut", now) : now + Num(body, "dt", 0);
            if (double.IsNaN(target) || double.IsInfinity(target) || !(target > now)) return Refuse("Give dt > 0 or an absolute ut after now (" + now + ").");
            double drift = Num(body, "driftPerUt", driftPerUt);
            if (!(drift >= 0) || double.IsInfinity(drift)) return Refuse("driftPerUt must be a finite number >= 0.");
            var unpacked = new List<object>();
            if (HighLogic.LoadedSceneIsFlight)
            {
                TimeWarp.SetRate(0, true);
                foreach (Vessel v in FlightGlobals.VesselsLoaded)
                    if (v != null && !v.packed) unpacked.Add(Shown(v.vesselName));
                if (unpacked.Count > 0 && !Bool(body, "force", false))
                    return Refuse("Loaded vessels are not packed (" + string.Join(", ", ToStrings(unpacked)) + "): call /travel/probe/pack first, " +
                                  "or pass force=true to measure the unpacked case (research 25 §3.2).");
            }
            driftPerUt = drift;
            skipSnaps.Clear();
            foreach (Vessel v in FlightGlobals.Vessels)
            {
                if (v == null || v.orbitDriver == null || v.orbit == null) continue;
                skipSnaps[v.id] = new VesselSnap
                {
                    Name = Shown(v.vesselName), Orbit = new Orbit(v.orbit), Body = v.mainBody, Packed = v.packed, Loaded = v.loaded,
                    Landed = v.LandedOrSplashed, Lat = v.latitude, Lon = v.longitude, Alt = v.altitude, Situation = v.situation.ToString(),
                    Kind = OrbitKind(v),
                };
            }
            skipWorldBefore = (Dictionary<string, object>)World();
            skipFrom = now;
            skipTo = target;
            // M1-VERIFY: SetUniversalTime only sets the clock (Assembly-CSharp:Planetarium.cs:542-560); the next tick places every
            // body and every packed or unloaded vessel at the new time (research 25 §3.2). Probe P0.2 / P0.12.
            Planetarium.SetUniversalTime(target);
            Log.Info("Travel probe: skipped the clock from " + now.ToString("R", CultureInfo.InvariantCulture) + " to " +
                     target.ToString("R", CultureInfo.InvariantCulture) + " in " + scene + " (" + skipSnaps.Count + " vessels, " + unpacked.Count + " unpacked)");
            var d = Ok("Skipped " + (target - now).ToString("G6", CultureInfo.InvariantCulture) + " s");
            d["from"] = now;
            d["to"] = target;
            d["vessels"] = skipSnaps.Count;
            d["unpacked"] = unpacked;
            d["utNow"] = Now;
            d["driftPerUt"] = driftPerUt;
            return d;
        }

        /// <summary>One unit in the last place of <paramref name="x"/> (a double).</summary>
        private static double Ulp(double x)
        {
            x = Math.Abs(x);
            if (!(x > 0) || double.IsInfinity(x)) return double.Epsilon;
            return Math.Pow(2, Math.Floor(Math.Log(x, 2)) - 52);
        }

        /// <summary>
        /// Every vessel against its pre-skip state, each with a class:
        /// <list type="bullet">
        /// <item>passing: "exact" (under 1 m from where its pre-skip orbit puts it), "drift" (within the precision budget),
        /// "landed" (latitude, longitude and altitude kept), "soiExpected" (an escaping orbit that left for the parent body);</item>
        /// <item>failing: "gone", "landedMoved", "soiUnexpected" (any other change of body), "situation" (changed on a stable or
        /// escaping orbit), "elements" (SMA or ECC changed by more than 1e-9), "position" (beyond the budget);</item>
        /// <item>not counted: "unstable" and "goneUnstable" (periapsis in the air or below the surface before the skip: stock may
        /// crash or delete it, which says nothing about the skip).</item>
        /// </list>
        /// Precision budget: max(1 m, 1e-9 × |SMA|) + speed × max(1e-6 s, driftPerUt × UT). The row also gives the error as
        /// time along the orbit (posErrS) and in units of the last place of UT (utUlps), so drift from the clock's precision
        /// can be told from a wrong orbit.
        /// </summary>
        private static object SkipCheck()
        {
            if (double.IsNaN(skipTo)) return Refuse("No skip recorded; call /travel/probe/skip first.");
            double now = Now, ulp = Ulp(now), clockTol = Math.Max(1e-6, driftPerUt * Math.Abs(now));
            var rows = new List<object>();
            var failed = new List<object>();
            var classes = new Dictionary<string, object>();
            bool packedPass = true, loadedPass = true;
            int gone = 0;
            Dictionary<string, object> worst = null;
            foreach (KeyValuePair<Guid, VesselSnap> kv in skipSnaps)
            {
                VesselSnap s = kv.Value;
                Vessel v = FindVessel(kv.Key);
                var reasons = new List<object>();
                var r = new Dictionary<string, object>
                {
                    { "pid", kv.Key.ToString("N") }, { "name", s.Name }, { "packedAtSkip", s.Packed }, { "loadedAtSkip", s.Loaded },
                    { "orbitKind", s.Kind }, { "bodyBefore", Name(s.Body) }, { "situationBefore", s.Situation },
                };
                string cls;
                bool counted = true;
                if (v == null)
                {
                    gone++;
                    r["gone"] = true;
                    cls = s.Kind == "unstable" ? "goneUnstable" : "gone";
                    counted = cls == "gone";
                    if (counted) reasons.Add("gone");
                }
                else
                {
                    r["bodyNow"] = Name(v.mainBody);
                    r["packedNow"] = v.packed;
                    r["situation"] = v.situation.ToString();
                    if (s.Landed)
                    {
                        double dLat = v.latitude - s.Lat, dLon = ((v.longitude - s.Lon) % 360 + 540) % 360 - 180, dAlt = v.altitude - s.Alt;
                        r["dLatDeg"] = dLat;
                        r["dLonDeg"] = dLon;
                        r["dAltM"] = dAlt;
                        bool kept = Math.Abs(dLat) < 1e-6 && Math.Abs(dLon) < 1e-6 && Math.Abs(dAlt) < 0.5 && v.mainBody == s.Body;
                        cls = kept ? "landed" : "landedMoved";
                        if (!kept) reasons.Add("moved: dLat " + dLat.ToString("G3", CultureInfo.InvariantCulture) + " deg, dLon " +
                                               dLon.ToString("G3", CultureInfo.InvariantCulture) + " deg, dAlt " + dAlt.ToString("G3", CultureInfo.InvariantCulture) + " m");
                    }
                    else if (v.mainBody != s.Body)
                    {
                        bool expected = s.Kind == "escaping" && s.Body != null && v.mainBody == s.Body.referenceBody;
                        cls = expected ? "soiExpected" : "soiUnexpected";
                        if (s.Kind == "unstable") counted = false;
                        else if (!expected) reasons.Add("body " + Name(s.Body) + " -> " + Name(v.mainBody));
                    }
                    else
                    {
                        Orbit o = v.orbit, p = s.Orbit;
                        double dSma = Math.Abs(o.semiMajorAxis - p.semiMajorAxis) / Math.Max(1, Math.Abs(p.semiMajorAxis));
                        double dEcc = Math.Abs(o.eccentricity - p.eccentricity);
                        r["dSmaRel"] = dSma;
                        r["dEcc"] = dEcc;
                        Vector3d actual = v.GetWorldPos3D() - v.mainBody.position;
                        Vector3d expected = p.getRelativePositionAtUT(now).xzy;
                        double err = (actual - expected).magnitude, speed = p.getOrbitalVelocityAtUT(now).magnitude;
                        double budget = Math.Max(1.0, 1e-9 * Math.Abs(p.semiMajorAxis)) + speed * clockTol;
                        r["posErrM"] = err;
                        r["posErrS"] = speed > 0 ? err / speed : 0;
                        r["utUlps"] = speed > 0 ? err / speed / ulp : 0;
                        r["budgetM"] = budget;
                        r["speedMps"] = speed;
                        if (v.situation.ToString() != s.Situation) reasons.Add("situation " + s.Situation + " -> " + v.situation);
                        if (dSma > 1e-9 || dEcc > 1e-9)
                            reasons.Add("elements: dSmaRel " + dSma.ToString("G3", CultureInfo.InvariantCulture) + ", dEcc " + dEcc.ToString("G3", CultureInfo.InvariantCulture));
                        if (!(err <= budget))
                            reasons.Add("position " + err.ToString("G4", CultureInfo.InvariantCulture) + " m > budget " + budget.ToString("G4", CultureInfo.InvariantCulture) + " m");
                        if (s.Kind == "unstable")
                        {
                            cls = "unstable";
                            counted = false;
                        }
                        else if (reasons.Count == 0) cls = err < 1 ? "exact" : "drift";
                        else
                        {
                            // The first reason names the class: situation, elements, then position.
                            string first = (string)reasons[0];
                            cls = first.StartsWith("situation", StringComparison.Ordinal) ? "situation"
                                : first.StartsWith("elements", StringComparison.Ordinal) ? "elements" : "position";
                        }
                        if (counted && (worst == null || err / Math.Max(budget, 1e-300) > (double)worst["ofBudget"]))
                            worst = new Dictionary<string, object>
                            {
                                { "name", s.Name }, { "posErrM", err }, { "budgetM", budget }, { "posErrS", r["posErrS"] }, { "ofBudget", err / Math.Max(budget, 1e-300) },
                            };
                    }
                }
                bool pass = !counted || reasons.Count == 0;
                r["class"] = cls;
                r["counted"] = counted;
                r["reasons"] = reasons;
                r["pass"] = pass;
                classes[cls] = (classes.TryGetValue(cls, out object n) ? (int)n : 0) + 1;
                if (!pass)
                {
                    failed.Add(new Dictionary<string, object>
                    {
                        { "name", s.Name }, { "pid", r["pid"] }, { "class", cls }, { "reasons", reasons }, { "loadedAtSkip", s.Loaded },
                        { "posErrM", r.TryGetValue("posErrM", out object e) ? e : null }, { "budgetM", r.TryGetValue("budgetM", out object b) ? b : null },
                    });
                    if (s.Loaded) loadedPass = false;
                    if (s.Packed || !s.Loaded) packedPass = false;
                }
                rows.Add(r);
            }
            var d = Ok("skip check");
            d["from"] = skipFrom;
            d["to"] = skipTo;
            d["ut"] = now;
            d["savedUt"] = HighLogic.CurrentGame?.flightState?.universalTime;
            d["vessels"] = rows;
            d["gone"] = gone;
            d["failed"] = failed;
            d["classes"] = classes;
            d["packedPass"] = packedPass;
            d["loadedPass"] = loadedPass;
            d["worstDrift"] = worst;
            d["budget"] = new Dictionary<string, object>
            {
                { "driftPerUt", driftPerUt }, { "clockToleranceS", clockTol }, { "utUlpS", ulp },
                { "formula", "max(1 m, 1e-9*|SMA|) + speed*max(1e-6 s, driftPerUt*UT)" },
            };
            d["worldBefore"] = skipWorldBefore;
            d["worldNow"] = World();
            return d;
        }

        private static object Alarms(IDictionary<string, object> body)
        {
            if (AlarmClockScenario.Instance == null) return Refuse("No alarm clock in this scene.");
            int removed = 0;
            if (Bool(body, "clear", true))
            {
                var old = new List<AlarmTypeBase>();
                foreach (AlarmTypeBase a in AlarmClockScenario.Instance.alarms.Values)
                    if (a.title != null && a.title.StartsWith("PG probe", StringComparison.Ordinal)) old.Add(a);
                foreach (AlarmTypeBase a in old)
                    if (AlarmClockScenario.DeleteAlarm(a)) removed++;
            }
            var made = new List<object>();
            string offsets = Str(body, "offsets") ?? "";
            foreach (string part in offsets.Split(','))
            {
                if (part.Trim().Length == 0) continue;
                if (!double.TryParse(part.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double off)) return Refuse("Bad offset '" + part + "'.");
                // No pause, no message and no warp kill: an alarm that fires in the skip must not block the bridge.
                bool own = Bool(body, "vessel", false) && FlightGlobals.ActiveVessel != null;
                var alarm = new AlarmTypeRaw
                {
                    title = "PG probe +" + off.ToString("G6", CultureInfo.InvariantCulture) + " s" + (own ? " (vessel)" : ""),
                    ut = Now + off,
                    actions = new AlarmActions(AlarmActions.WarpEnum.DoNothing, AlarmActions.MessageEnum.No, false, false),
                };
                if (own)
                {
                    alarm.vesselId = FlightGlobals.ActiveVessel.persistentId;
                    alarm.vesselName = FlightGlobals.ActiveVessel.vesselName;
                }
                bool ok = AlarmClockScenario.AddAlarm(alarm);
                made.Add(new Dictionary<string, object> { { "title", alarm.title }, { "ut", alarm.ut }, { "added", ok }, { "id", alarm.Id }, { "vesselId", alarm.vesselId } });
            }
            Log.Info("Travel probe: removed " + removed + " probe alarms, added " + made.Count);
            var d = Ok("Alarms: removed " + removed + ", added " + made.Count);
            d["added"] = made;
            return d;
        }

        // ================================================================== arrival orbits

        private sealed class Expectation
        {
            public KspOrbitValues Values;
            public int RefIndex;
            public double TimeToPeriapsisS;
            public string What;
            public Quaternion? Rot;
            public Quaternion? WorldAttitude;
        }

        /// <summary>The ORBIT values last written for a vessel (by pid), for /orbit-check and the attitude readouts.</summary>
        private static readonly Dictionary<Guid, Expectation> Expected = new Dictionary<Guid, Expectation>();

        private sealed class Arrival
        {
            public CelestialBody Star;
            public string To;
            public int RefIndex;
            public ArrivalPlan Plan;
            public KspOrbitValues Values;
            public ArrivalReference Reference;
            public Vbid ReferenceBody;
            public string Aim;
            public TripPlan Trip;
            public TripRoute Route;
            public string DirectionSource;

            public Dictionary<string, object> Describe() => new Dictionary<string, object>
            {
                { "to", To }, { "star", Name(Star) }, { "ref", RefIndex }, { "aim", Aim }, { "reference", Reference.ToString() },
                { "referenceBody", ReferenceBody?.ToString() }, { "values", Values.ToString() }, { "sma", Values.SemiMajorAxisM },
                { "ecc", Values.Eccentricity }, { "entryRadiusM", Plan.EntryRadiusM }, { "periapsisM", Plan.PeriapsisRadiusM },
                { "vInf", Plan.ExcessSpeedMps }, { "timeToPeriapsisS", Plan.TimeToPeriapsisS }, { "captureDvMps", Plan.CaptureDeltaVMps },
                { "incoming", Vec(Plan.IncomingDirection) }, { "directionSource", DirectionSource },
                { "clearance", Trip != null ? (object)(Trip.Clearance.IsClear ? "clear" : Trip.Clearance.Warning) : null },
                { "warnings", Trip != null ? new List<object>(Trip.Warnings) : null },
            };
        }

        /// <summary>
        /// The arrival hyperbola at <paramref name="epochUt"/> (see the class summary for the parameters). Planner: Core's
        /// <see cref="TripPlanner"/> with a jump that arrives at the epoch and the destination's real bodies (clearance), then
        /// <see cref="ArrivalOrbit.FromPlan"/>. Direct: <see cref="ArrivalAiming.Aim"/> with the live star's μ, then
        /// <see cref="ArrivalOrbit.FromElements"/>. <paramref name="route"/> (a trip's departure route) fixes the origin,
        /// destination and reference.
        /// </summary>
        private static Arrival BuildArrival(IDictionary<string, object> body, double epochUt, CelestialBody from, out string why, TripRoute route = null)
        {
            why = null;
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc == null || !sc.IsInitialized)
            {
                why = "No galaxy in this save.";
                return null;
            }
            Vbid home = HomeSystem.Id(sc.Seed);
            string to = (Str(body, "to") ?? "").ToLowerInvariant();
            if (route != null) to = route.ArrivalReference == ArrivalReference.HomeStar ? "kerbol" : "proxy";
            if (to == "") to = from != null && Proxy != null && ActiveStar.StarOf(from) == Proxy ? "kerbol" : "proxy";
            CelestialBody star;
            Vbid origin, dest;
            ArrivalReference reference;
            if (to == "proxy")
            {
                star = Proxy;
                if (star == null || sc.CurrentSystem == null)
                {
                    why = "The pool shows no system (the ProxyStar is hidden): load one first.";
                    return null;
                }
                origin = route?.Origin ?? home;
                dest = sc.CurrentSystem;
                reference = ArrivalReference.ProxyStar;
            }
            else if (to == "kerbol" || to == "home" || to == "sun")
            {
                to = "kerbol";
                star = ActiveStar.Kerbol;
                origin = route?.Origin ?? sc.CurrentSystem;
                dest = home;
                reference = ArrivalReference.HomeStar;
            }
            else
            {
                why = "to must be proxy or kerbol.";
                return null;
            }

            var defaults = new TravelSettings();
            double rEntry = Num(body, "rEntry", defaults.EntryRadiusM);
            double q = Num(body, "periapsisM", defaults.PreferredPeriapsisM);
            double vInf = Num(body, "vInf", defaults.ArrivalExcessSpeedMps);
            string eccText = Str(body, "ecc");
            string aim = (Str(body, "aim") ?? (eccText != null ? "direct" : "planner")).ToLowerInvariant();
            var parameters = new GalaxyParameters(densityPerMille: sc.DensityPerMille);
            var a = new Arrival { Star = star, To = to, RefIndex = star.flightGlobalsIndex, Aim = aim, Reference = reference, ReferenceBody = dest };

            if (aim == "direct")
            {
                double mu = star.gravParameter;
                if (eccText != null)
                {
                    double e = Num(body, "ecc", 1.3);
                    if (!(e > 1)) { why = "ecc must be above 1 (a hyperbola)."; return null; }
                    vInf = Math.Sqrt((e - 1) * mu / q);
                }
                if (!(q > star.Radius) || !(rEntry > 2 * q)) { why = "Need star radius < periapsisM < rEntry / 2."; return null; }
                Double3 dir = ParseDir(Str(body, "dir"), out bool parsed);
                if (parsed) a.DirectionSource = "dir";
                else dir = Incoming(sc, origin, dest, parameters, out a.DirectionSource);
                a.Plan = ArrivalAiming.Aim(mu, vInf, dir, q, rEntry, epochUt);
                a.Values = ArrivalOrbit.FromElements(a.Plan.Elements, reference, dest).Values;
            }
            else if (aim == "planner")
            {
                if (origin == null)
                {
                    why = "A trip home needs a loaded system as the origin.";
                    return null;
                }
                if (!(q < rEntry)) { why = "periapsisM must be below rEntry."; return null; }
                var settings = new TravelSettings(arrivalExcessSpeedMps: vInf, entryRadiusM: rEntry, preferredPeriapsisM: q);
                if (route == null)
                {
                    // P4 step 0's probe works on group 0 alone, as one loaded system (SkinApplier.LoadGroup).
                    route = TripRoute.Classify(origin, dest, new[] { sc.CurrentSystem }, SkinApplier.LoadGroup);
                    if (route.IsRefused) { why = "Route refused: " + route.RefusalReason; return null; }
                }
                TripStar destStar = to == "proxy" ? ProxyTripStar(sc, parameters) : HomeTripStar(sc, parameters);
                var planner = new TripPlanner(settings, parameters);
                // A jump that arrives at the epoch: the departure is one jump duration earlier.
                TripPlan trip = planner.Plan(TravelMode.Jump, origin, PositionOf(sc, origin, parameters), destStar, epochUt - settings.JumpDurationS);
                if (!trip.IsValid) { why = "Plan refused: " + string.Join(" ", ToStrings(trip.Issues)); return null; }
                a.Trip = trip;
                a.Route = route;
                a.Plan = trip.Arrival;
                a.DirectionSource = "planner (galactic)";
                ArrivalOrbit orbit = ArrivalOrbit.FromPlan(trip.Arrival, route);
                a.Values = orbit.Values;
                a.Reference = orbit.Reference;
                a.ReferenceBody = orbit.ReferenceBody;
            }
            else
            {
                why = "aim must be planner or direct.";
                return null;
            }
            // The planner's arrival UT is departure + duration, which can differ from the epoch by an ulp: re-epoch exactly.
            a.Values = ReEpoch(a.Values, star.gravParameter, epochUt);
            return a;
        }

        private static Double3 ParseDir(string text, out bool parsed)
        {
            parsed = false;
            if (string.IsNullOrEmpty(text)) return Double3.UnitX;
            string[] p = text.Split(',');
            if (p.Length != 3) return Double3.UnitX;
            var v = new double[3];
            for (int i = 0; i < 3; i++)
                if (!double.TryParse(p[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v[i])) return Double3.UnitX;
            var d = new Double3(v[0], v[1], v[2]);
            if (!(d.Length > 0)) return Double3.UnitX;
            parsed = true;
            return d / d.Length;
        }

        /// <summary>The galactic direction from the origin star to the destination, in the destination's frame (as TripPlanner).</summary>
        private static Double3 Incoming(GalaxyScenario sc, Vbid origin, Vbid dest, GalaxyParameters p, out string source)
        {
            if (origin != null && dest != null && !origin.Equals(dest))
            {
                var (dx, dy, dz) = PositionOf(sc, origin, p).DeltaTo(PositionOf(sc, dest, p), p);
                var delta = new Double3(dx, dy, dz);
                double len = delta.Length;
                if (len > 0)
                {
                    source = "galactic";
                    return SkyFrame.GalacticToSystem(delta / len, SkyFrame.ForSystem(dest));
                }
            }
            source = "default +x";
            return Double3.UnitX;
        }

        private static GalaxyPosition PositionOf(GalaxyScenario sc, Vbid star, GalaxyParameters p) =>
            Core.Systems.GalaxyObjects.PositionOf(new SectorGenerator(sc.Seed, p), star);

        /// <summary>The loaded system as a trip destination, from its stored specs (P4 step 1 note 3).</summary>
        private static TripStar ProxyTripStar(GalaxyScenario sc, GalaxyParameters p)
        {
            var specs = new List<KspBodySpec>();
            foreach (SlotAssignment s in sc.Materialized.Bodies) specs.Add(s.Spec);
            return TripStar.FromSpecs(specs[0], PositionOf(sc, sc.Materialized.SystemId, p), specs, PoolLayout.ProxySphereOfInfluenceFor(sc.Materialized.SystemId));
        }

        /// <summary>Home as a trip destination: Kerbol with an infinite SOI and every stock body from KSP's own orbits, parents first.</summary>
        private static TripStar HomeTripStar(GalaxyScenario sc, GalaxyParameters p)
        {
            CelestialBody sun = ActiveStar.Kerbol;
            var bodies = new List<ArrivalBody>();
            var index = new Dictionary<CelestialBody, int>();
            var queue = new Queue<CelestialBody>();
            foreach (CelestialBody c in sun.orbitingBodies) queue.Enqueue(c);
            double inner = double.PositiveInfinity, outer = 0;
            while (queue.Count > 0)
            {
                CelestialBody b = queue.Dequeue();
                if (b == null || b.orbit == null || PoolRegistry.IsPoolBody(b)) continue;
                int parent = -1;
                if (b.referenceBody != sun && !index.TryGetValue(b.referenceBody, out parent)) continue;
                Orbit o = b.orbit;
                var values = new KspOrbitValues(o.semiMajorAxis, o.eccentricity, o.inclination, o.argumentOfPeriapsis, o.LAN, o.meanAnomalyAtEpoch, o.epoch);
                index[b] = bodies.Count;
                bodies.Add(ArrivalBody.FromKsp(b.bodyName, parent, values, b.referenceBody.gravParameter, b.sphereOfInfluence));
                if (parent == -1)
                {
                    inner = Math.Min(inner, o.PeR);
                    outer = Math.Max(outer, o.ApR);
                }
                foreach (CelestialBody c in b.orbitingBodies) queue.Enqueue(c);
            }
            if (double.IsPositiveInfinity(inner)) inner = 0;
            return new TripStar(HomeSystem.Id(sc.Seed), HomeSystem.Position(p), sun.gravParameter, sun.Radius, double.PositiveInfinity, inner, outer,
                "Kerbol", bodies);
        }

        /// <summary>The same orbit with its epoch moved to <paramref name="ut"/> (mean anomaly advanced by n·Δt, KSP's convention).</summary>
        private static KspOrbitValues ReEpoch(KspOrbitValues v, double mu, double ut)
        {
            if (v.EpochS == ut) return v;
            double a = Math.Abs(v.SemiMajorAxisM);
            double m = v.MeanAnomalyAtEpochRad + Math.Sqrt(mu / (a * a * a)) * (ut - v.EpochS);
            if (!v.IsHyperbolic) m = Math.IEEERemainder(m, 2 * Math.PI);
            return new KspOrbitValues(v.SemiMajorAxisM, v.Eccentricity, v.InclinationDeg, v.ArgPeriapsisDeg, v.AscendingNodeDeg, m, ut);
        }

        // ================================================================== orbit comparison

        /// <summary>
        /// A live KSP orbit against Core's propagation of <paramref name="written"/> (with the live reference body's μ, so only
        /// the conventions are compared) at five UTs from the epoch: 0, ¼, ½, 1 and 1½ of the time to periapsis (or of a day).
        /// Mapping "zup" is the P5 step 6 frame mapping (Core vector = <c>Planetarium.Zup.LocalToWorld(getRelativePositionAtUT)</c>);
        /// "raw" and "xzy" are recorded for diagnosis. Pass: zup position and velocity relative errors below 1e-9.
        /// </summary>
        private static Dictionary<string, object> Compare(Orbit o, KspOrbitValues written, int refIndex, double ttp)
        {
            double mu = o.referenceBody.gravParameter;
            KeplerElements core = written.ToElements(mu);
            double t0 = written.EpochS;
            double span = ttp > 0 && !double.IsInfinity(ttp) && !double.IsNaN(ttp) ? ttp : 21600;
            double[] uts = { t0, t0 + 0.25 * span, t0 + 0.5 * span, t0 + span, t0 + 1.5 * span };
            double maxPos = 0, maxVel = 0, maxRaw = 0, maxXzy = 0;
            var rows = new List<object>();
            foreach (double ut in uts)
            {
                Vector3d rel = o.getRelativePositionAtUT(ut), vel = o.getOrbitalVelocityAtUT(ut);
                Vector3d pZup = Planetarium.Zup.LocalToWorld(rel), vZup = Planetarium.Zup.LocalToWorld(vel);
                StateVector s = core.StateAt(ut);
                var cp = new Vector3d(s.Position.X, s.Position.Y, s.Position.Z);
                var cv = new Vector3d(s.Velocity.X, s.Velocity.Y, s.Velocity.Z);
                double ep = (pZup - cp).magnitude / Math.Max(1e-300, cp.magnitude);
                double ev = (vZup - cv).magnitude / Math.Max(1e-300, cv.magnitude);
                double eRaw = (rel - cp).magnitude / Math.Max(1e-300, cp.magnitude);
                double eXzy = (rel.xzy - cp).magnitude / Math.Max(1e-300, cp.magnitude);
                maxPos = Math.Max(maxPos, ep);
                maxVel = Math.Max(maxVel, ev);
                maxRaw = Math.Max(maxRaw, eRaw);
                maxXzy = Math.Max(maxXzy, eXzy);
                rows.Add(new Dictionary<string, object> { { "ut", ut }, { "radius", cp.magnitude }, { "posRel", ep }, { "velRel", ev } });
            }
            double lanDiff = AngleDiff(o.LAN, written.AscendingNodeDeg), argDiff = AngleDiff(o.argumentOfPeriapsis, written.ArgPeriapsisDeg);
            return new Dictionary<string, object>
            {
                { "pass", maxPos < 1e-9 && maxVel < 1e-9 }, { "maxPosRel", maxPos }, { "maxVelRel", maxVel },
                { "maxPosRelRaw", maxRaw }, { "maxPosRelXzy", maxXzy }, { "rows", rows },
                { "refMatches", o.referenceBody.flightGlobalsIndex == refIndex }, { "body", Name(o.referenceBody) },
                { "muLive", mu },
                { "elements", new Dictionary<string, object>
                    {
                        { "smaRel", Math.Abs(o.semiMajorAxis - written.SemiMajorAxisM) / Math.Abs(written.SemiMajorAxisM) },
                        { "ecc", Math.Abs(o.eccentricity - written.Eccentricity) }, { "incDeg", Math.Abs(o.inclination - written.InclinationDeg) },
                        { "lanDeg", lanDiff }, { "argPeDeg", argDiff }, { "mEp", o.meanAnomalyAtEpoch - written.MeanAnomalyAtEpochRad },
                        { "epoch", o.epoch - written.EpochS }, { "kspEpoch", o.epoch }, { "kspMEp", o.meanAnomalyAtEpoch },
                    }
                },
            };
        }

        private static double AngleDiff(double a, double b)
        {
            double d = ((a - b) % 360 + 540) % 360 - 180;
            return Math.Abs(d);
        }

        private static object OrbitCheck(IDictionary<string, object> body)
        {
            if (!TryGuid(Str(body, "pid"), out Guid pid))
            {
                if (HighLogic.LoadedSceneIsFlight && FlightGlobals.ActiveVessel != null) pid = FlightGlobals.ActiveVessel.id;
                else return Refuse("pid is required outside flight.");
            }
            Vessel v = FindVessel(pid);
            if (v == null || v.orbitDriver == null) return Refuse("No vessel with pid " + pid.ToString("N") + " in this scene.");
            if (!Expected.TryGetValue(pid, out Expectation e)) return Refuse("No orbit was written for this vessel in this session.");
            var d = Ok("orbit check of " + Shown(v.vesselName) + " (" + e.What + ")");
            d["scene"] = HighLogic.LoadedScene.ToString();
            d["packed"] = v.packed;
            d["situation"] = v.situation.ToString();
            d["written"] = e.Values.ToString();
            d["orbit"] = OrbitRow(v.orbit);
            d["check"] = Compare(v.orbit, e.Values, e.RefIndex, e.TimeToPeriapsisS);
            if (e.Rot.HasValue) d["rotErrDeg"] = (double)Quaternion.Angle(v.srfRelRotation, e.Rot.Value);
            if (e.WorldAttitude.HasValue) d["attitudeErrDeg"] = (double)Quaternion.Angle(v.transform.rotation, e.WorldAttitude.Value);
            return d;
        }

        // ================================================================== rewriting a VESSEL node (Tracking Station, reload)

        private sealed class NodeEdit
        {
            public Arrival Arrival;
            public string Sit;
            public string Rot = "keep";
            public CelestialBody OldBody;
            public Quaternion OldRot;
            public Quaternion? WorldAttitude;
            public double NewUt;
            public string Target = "keep";
            public string Maneuver;
            public double ManeuverUt;
        }

        /// <summary>
        /// Edits a VESSEL node as P4 step 2's insertion will: ORBIT from <see cref="KspOrbitValues.ToValues"/> with REF, then
        /// <see cref="VbidStamping.Stamp(ConfigNode, int, string)"/>; sit, landed, splashed, landedAt; rot; TARGET; FLIGHTPLAN.
        /// Returns what it wrote; <paramref name="writtenRot"/> is the new <c>rot</c> when it changed.
        /// </summary>
        private static Dictionary<string, object> EditVesselNode(ConfigNode node, NodeEdit e, string label, out Quaternion? writtenRot)
        {
            writtenRot = null;
            var d = new Dictionary<string, object>();
            CelestialBody newBody = e.OldBody;
            if (e.Arrival != null)
            {
                ConfigNode orbit = node.GetNode("ORBIT") ?? node.AddNode("ORBIT");
                foreach (KeyValuePair<string, string> kv in e.Arrival.Values.ToValues(e.Arrival.RefIndex)) orbit.SetValue(kv.Key, kv.Value, true);
                string stamp = VbidStamping.Stamp(orbit, e.Arrival.RefIndex, label);
                string want = e.Arrival.Reference == ArrivalReference.HomeStar ? VbidStamping.StockPrefix + e.Arrival.Star.bodyName : e.Arrival.ReferenceBody?.ToString();
                d["stamp"] = stamp;
                d["stampExpected"] = want;
                d["stampMatches"] = stamp == want;
                string sit = string.IsNullOrEmpty(e.Sit) || e.Sit == "auto" ? (e.Arrival.Values.IsHyperbolic ? "ESCAPING" : "ORBITING") : e.Sit;
                node.SetValue("sit", sit, true);
                node.SetValue("landed", "False", true);
                node.SetValue("splashed", "False", true);
                node.SetValue("landedAt", "", true);
                if (node.HasValue("displaylandedAt")) node.SetValue("displaylandedAt", "", true);
                d["sit"] = sit;
                newBody = e.Arrival.Star;
            }
            else if (!string.IsNullOrEmpty(e.Sit) && e.Sit != "auto")
            {
                node.SetValue("sit", e.Sit, true);
                d["sit"] = e.Sit;
            }

            switch (e.Rot)
            {
                case "reset":
                    writtenRot = Quaternion.identity;
                    break;
                case "write":
                    // The world attitude kept across the change of body: rot is relative to the body's transform
                    // (Assembly-CSharp:ProtoVessel.cs:2672-2673, KSPCF #166), at the time the vessel will load.
                    Quaternion world = e.WorldAttitude ?? (e.OldBody != null ? e.OldBody.bodyTransform.rotation * e.OldRot : e.OldRot);
                    writtenRot = Quaternion.Inverse(BodyRotationAt(newBody, e.NewUt)) * world;
                    break;
            }
            if (writtenRot.HasValue) node.SetValue("rot", KSPUtil.WriteQuaternion(writtenRot.Value), true);
            d["rot"] = e.Rot;

            if (e.Target == "clear") node.RemoveNodes("TARGET");
            else if (e.Target != null && e.Target != "keep")
            {
                node.RemoveNodes("TARGET");
                ConfigNode t = node.AddNode("TARGET");
                t.AddValue("type", "CelestialBody");
                t.AddValue("tgtId", e.Target);
            }
            d["target"] = e.Target;

            if (e.Maneuver != null)
            {
                node.RemoveNodes("FLIGHTPLAN");
                ConfigNode fp = node.AddNode("FLIGHTPLAN");
                if (e.Maneuver != "clear")
                {
                    ConfigNode m = fp.AddNode("MANEUVER");
                    m.AddValue("UT", e.ManeuverUt.ToString("R", CultureInfo.InvariantCulture));
                    m.AddValue("dV", e.Maneuver);
                }
                d["maneuver"] = e.Maneuver;
                d["maneuverUt"] = e.ManeuverUt;
            }
            return d;
        }

        /// <summary>
        /// The same edits as <see cref="EditVesselNode"/>, on a ProtoVessel object (variant C: the traveller's proto from
        /// <c>Game.Updated()</c>): orbit snapshot and REF, situation, landed flags, rotation, no target, an empty flight plan.
        /// </summary>
        private static Dictionary<string, object> EditProto(ProtoVessel pv, NodeEdit e, out Quaternion? writtenRot)
        {
            writtenRot = null;
            var d = new Dictionary<string, object>();
            CelestialBody newBody = e.OldBody;
            if (e.Arrival != null)
            {
                KspOrbitValues v = e.Arrival.Values;
                OrbitSnapshot o = pv.orbitSnapShot;
                o.semiMajorAxis = v.SemiMajorAxisM;
                o.eccentricity = v.Eccentricity;
                o.inclination = v.InclinationDeg;
                o.argOfPeriapsis = v.ArgPeriapsisDeg;
                o.LAN = v.AscendingNodeDeg;
                o.meanAnomalyAtEpoch = v.MeanAnomalyAtEpochRad;
                o.epoch = v.EpochS;
                o.ReferenceBodyIndex = e.Arrival.RefIndex;
                pv.situation = v.IsHyperbolic ? Vessel.Situations.ESCAPING : Vessel.Situations.ORBITING;
                pv.landed = false;
                pv.splashed = false;
                pv.landedAt = "";
                d["sit"] = pv.situation.ToString();
                d["ref"] = e.Arrival.RefIndex;
                newBody = e.Arrival.Star;
            }
            if (e.Rot == "reset") writtenRot = Quaternion.identity;
            else if (e.Rot == "write") writtenRot = Quaternion.Inverse(BodyRotationAt(newBody, e.NewUt)) * (e.WorldAttitude ?? pv.rotation);
            if (writtenRot.HasValue) pv.rotation = writtenRot.Value;
            d["rot"] = e.Rot;
            if (e.Target == "clear") pv.targetInfo = new ProtoTargetInfo();
            d["target"] = e.Target;
            if (e.Maneuver == "clear") pv.flightPlan = new ConfigNode("FLIGHTPLAN");
            d["maneuver"] = e.Maneuver;
            return d;
        }

        /// <summary>
        /// A body's transform rotation at <paramref name="ut"/>, as <c>CelestialBody.CBUpdate</c> sets it outside the rotating
        /// frame. M1-VERIFY: copied from the decompile (rotationAngle from initialRotation and the period,
        /// <c>PlanetaryFrame(0, 90, angle - InverseRotAngle).Rotation.swizzle</c>); assumes the body is not the rotating frame.
        /// </summary>
        private static Quaternion BodyRotationAt(CelestialBody b, double ut)
        {
            if (b == null) return Quaternion.identity;
            if (Math.Abs(ut - Now) < 1e-6 || !b.rotates) return b.bodyTransform.rotation;
            double period = b.tidallyLocked && b.orbit != null ? b.orbit.period : b.rotationPeriod;
            if (!(period > 0) || double.IsInfinity(period)) return b.bodyTransform.rotation;
            double angle = (b.initialRotation + 360.0 / period * ut) % 360.0;
            double direct = (angle - Planetarium.InverseRotAngle) % 360.0;
            var frame = new Planetarium.CelestialFrame();
            Planetarium.CelestialFrame.PlanetaryFrame(0.0, 90.0, direct, ref frame);
            return frame.Rotation.swizzle;
        }

        private static NodeEdit ReadEdit(IDictionary<string, object> body)
        {
            var e = new NodeEdit
            {
                Sit = Str(body, "sit"),
                Rot = (Str(body, "rot") ?? "keep").ToLowerInvariant(),
                Target = Str(body, "target") ?? "keep",
                Maneuver = Str(body, "maneuver"),
            };
            if (e.Sit != null && e.Sit != "auto")
            {
                try { e.Sit = ((Vessel.Situations)Enum.Parse(typeof(Vessel.Situations), e.Sit, true)).ToString(); }
                catch (ArgumentException) { e.Sit = "invalid:" + e.Sit; }
            }
            return e;
        }

        private static object Rewrite(IDictionary<string, object> body)
        {
            if (HighLogic.LoadedScene != GameScenes.TRACKSTATION) return Refuse("Only in the Tracking Station (scene is " + HighLogic.LoadedScene + ").");
            if (busy != null) return Refuse("Busy: " + busy);
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc == null) return Refuse("GalaxyScenario is not loaded.");
            if (SwapTransaction.Instance != null && SwapTransaction.Instance.Busy) return Refuse("A swap is running.");
            if (!TryGuid(Str(body, "pid"), out Guid pid)) return Refuse("pid is required.");
            FlightState state = HighLogic.CurrentGame.flightState;
            ProtoVessel pv = state.protoVessels.Find(p => p.vesselID == pid);
            if (pv == null) return Refuse("No vessel with pid " + pid.ToString("N") + " in the flight state.");
            if (pv.vesselRef != null && pv.vesselRef.loaded) return Refuse("The vessel is loaded.");
            NodeEdit e = ReadEdit(body);
            if (e.Sit != null && e.Sit.StartsWith("invalid:", StringComparison.Ordinal)) return Refuse("Unknown sit '" + e.Sit.Substring(8) + "'.");
            if (e.Rot != "keep" && e.Rot != "reset" && e.Rot != "write") return Refuse("rot must be keep, reset or write.");
            double now = Now;
            e.NewUt = now;
            e.OldBody = VbidStamping.BodyAt(pv.orbitSnapShot != null ? pv.orbitSnapShot.ReferenceBodyIndex : -1);
            e.OldRot = pv.rotation;
            e.ManeuverUt = now + Num(body, "maneuverDt", 1200);
            string orbitMode = (Str(body, "orbit") ?? "arrival").ToLowerInvariant();
            if (orbitMode == "arrival")
            {
                e.Arrival = BuildArrival(body, now, e.OldBody, out string why);
                if (e.Arrival == null) return Refuse(why);
            }
            else if (orbitMode != "keep") return Refuse("orbit must be arrival or keep.");

            string label = "'" + Shown(pv.vesselName) + "' (pid " + pid.ToString("N") + ")";
            // Verified in M1: ProtoVessel.Save(node) serialises unloaded vessels (VesselParking.cs:34-37).
            var node = new ConfigNode("VESSEL");
            pv.Save(node);
            var d = Ok("Rewrote " + label);
            d["before"] = new Dictionary<string, object>
            {
                { "sit", node.GetValue("sit") }, { "ref", pv.orbitSnapShot?.ReferenceBodyIndex }, { "body", Name(e.OldBody) },
                { "stamp", node.GetNode("ORBIT")?.GetValue(VbidStamping.KeyBody) }, { "rot", node.GetValue("rot") },
                { "target", node.GetNode("TARGET")?.GetValue("tgtId") ?? node.GetNode("TARGET")?.GetValue("vesselID") },
            };
            d["edit"] = EditVesselNode(node, e, label, out Quaternion? rot);
            if (e.Arrival != null) d["arrival"] = e.Arrival.Describe();

            var partIds = new List<string>();
            foreach (ConfigNode part in node.GetNodes("PART")) partIds.Add(part.GetValue("persistentId"));
            ProtoVessel fresh = Replace(pv, node, e.Arrival != null ? e.Arrival.RefIndex : -1, out string problem);
            if (fresh == null) return Refuse(problem);
            int partIdsKept = 0;
            for (int i = 0; i < fresh.protoPartSnapshots.Count && i < partIds.Count; i++)
                if (fresh.protoPartSnapshots[i].persistentId.ToString(CultureInfo.InvariantCulture) == partIds[i]) partIdsKept++;
            // M1-VERIFY: part persistentIds of a vessel removed and loaded again in the same frame (collision checks).
            d["partIdsKept"] = partIdsKept + " of " + partIds.Count;
            Vessel v = fresh.vesselRef;
            d["pidKept"] = fresh.vesselID == pid;
            d["persistentIdKept"] = problem == null;
            d["loadedSituation"] = v != null ? v.situation.ToString() : null;
            d["loadedRef"] = fresh.orbitSnapShot?.ReferenceBodyIndex;
            if (e.Arrival != null)
            {
                Expected[pid] = new Expectation
                {
                    Values = e.Arrival.Values, RefIndex = e.Arrival.RefIndex, TimeToPeriapsisS = e.Arrival.Plan.TimeToPeriapsisS, What = "rewrite " + e.Arrival.To,
                    Rot = rot,
                };
                if (v != null && v.orbitDriver != null) d["check"] = Compare(v.orbit, e.Arrival.Values, e.Arrival.RefIndex, e.Arrival.Plan.TimeToPeriapsisS);
            }
            else if (rot.HasValue)
            {
                if (!Expected.TryGetValue(pid, out Expectation x)) Expected[pid] = x = new Expectation { What = "rewrite rot" };
                x.Rot = rot;
            }
            if (Bool(body, "save", true))
                d["saved"] = GamePersistence.SaveGame("persistent", HighLogic.SaveFolder, SaveMode.OVERWRITE);
            Log.Info("Travel probe: rewrote " + label + " in the Tracking Station: " + (e.Arrival != null ? e.Arrival.Values + " REF " + e.Arrival.RefIndex : "orbit kept") +
                     ", sit " + node.GetValue("sit") + ", rot " + e.Rot + ", target " + e.Target + ", maneuver " + (e.Maneuver ?? "kept"));
            return d;
        }

        /// <summary>
        /// Takes <paramref name="pv"/> out of the flight state and loads <paramref name="node"/> in its place, in the same
        /// frame. The removal is parking's (VesselParking.cs:53-68) and the load is restoring's (VesselParking.cs:135-145);
        /// VesselParking has no public "replace one vessel" call, so the two steps are repeated here for the probe.
        /// Returns null with a reason on failure; <paramref name="problem"/> is non-null when the persistentId changed.
        /// </summary>
        private static ProtoVessel Replace(ProtoVessel pv, ConfigNode node, int refIndex, out string problem)
        {
            problem = null;
            FlightState state = HighLogic.CurrentGame.flightState;
            Guid pid = pv.vesselID;
            uint persistentId = pv.persistentId;
            state.protoVessels.Remove(pv);
            Vessel old = pv.vesselRef;
            if (old != null)
            {
                // M1-VERIFY (as VesselParking.Park): removing an unloaded Vessel without Die(). RemoveVessel frees its persistentId.
                FlightGlobals.RemoveVessel(old);
                old.DestroyVesselComponents();
                UnityEngine.Object.Destroy(old.gameObject);
            }
            var fresh = new ProtoVessel(node, HighLogic.CurrentGame);
            VbidStamping.Forget(pid);
            if (refIndex >= 0 && fresh.orbitSnapShot != null) fresh.orbitSnapShot.ReferenceBodyIndex = refIndex;
            fresh.Load(state);
            if (!state.protoVessels.Contains(fresh)) state.protoVessels.Add(fresh);
            if (fresh.vesselID != pid) Log.Error("Travel probe: the rewritten vessel has a new pid " + fresh.vesselID.ToString("N"));
            if (fresh.persistentId != persistentId)
            {
                // M1-VERIFY: persistentId may be reassigned on a collision (research 03 quirk 17).
                problem = "persistentId changed from " + persistentId + " to " + fresh.persistentId;
                Log.Error("Travel probe: " + problem);
            }
            return fresh;
        }

        // ================================================================== maneuver nodes (P0.3)

        /// <summary>
        /// P0.3: stock nodes with unit ΔV along x, y, z, each measured at the node's own time: the velocity change from the
        /// patch to the next patch at the node UT, projected on radial-out (r̂), the orbit normal (r × v and stock's
        /// <c>GetOrbitNormal</c>), prograde (v̂) and the in-plane direction normal to prograde on the radial-out side (v × h,
        /// equal to r̂ on a circular orbit). Decompile (PatchedConicSolver.cs:859-866): world ΔV =
        /// <c>LookRotation(v, Cross(-r, v)) * DeltaV</c> on the xzy vectors, so x = v × h (+radial out on a circular orbit),
        /// y = +orbit normal, z = +prograde. Refuses on a degenerate orbit (eccentricity ≥ 0.9 or prograde within 25° of
        /// radial: stock's patched conics return NaN there), unless force=true.
        /// </summary>
        private static object Node(IDictionary<string, object> body)
        {
            if (!HighLogic.LoadedSceneIsFlight || FlightGlobals.ActiveVessel == null) return Refuse("Only in flight, with an active vessel.");
            if (busy != null) return Refuse("Busy: " + busy);
            Vessel v = FlightGlobals.ActiveVessel;
            PatchedConicSolver solver = v.patchedConicSolver;
            if (solver == null) return Refuse("The active vessel has no patched-conic solver (maneuver nodes are not available).");
            if (solver.maneuverNodes.Count > 0)
            {
                if (!Bool(body, "clear", false)) return Refuse("The vessel has " + solver.maneuverNodes.Count + " maneuver nodes; pass clear=true to delete them first.");
                while (solver.maneuverNodes.Count > 0) solver.RemoveManeuverNode(solver.maneuverNodes[0]);
            }
            string dvText = Str(body, "dv");
            if (dvText != null && !Bool(body, "axes", false) && KSPUtil.ParseVector3d(dvText).sqrMagnitude == 0)
                return Ok("Nodes cleared"); // dv 0,0,0: only the clean-up above
            double ut = Now + Num(body, "dtS", 600);
            Dictionary<string, object> before = NodeFrame(v.orbit, ut);
            if ((bool)before["degenerate"] && !Bool(body, "force", false))
            {
                var no = Refuse("The orbit is degenerate at the node time (eccentricity " + Convert.ToString(before["ecc"], CultureInfo.InvariantCulture) +
                                ", flight-path angle " + Convert.ToString(before["flightPathDeg"], CultureInfo.InvariantCulture) +
                                " deg): radial and prograde nearly coincide and stock's patched conics return NaN. Put the vessel on a circular orbit first, or pass force=true.");
                no["orbitAtNode"] = before;
                return no;
            }
            var list = new List<Vector3d>();
            if (dvText == null || Bool(body, "axes", false))
            {
                list.Add(new Vector3d(1, 0, 0));
                list.Add(new Vector3d(0, 1, 0));
                list.Add(new Vector3d(0, 0, 1));
            }
            else list.Add(KSPUtil.ParseVector3d(dvText));
            bool keep = Bool(body, "keep", false);
            var rows = new List<object>();
            foreach (Vector3d dv in list)
            {
                // As stock's gizmo does (Assembly-CSharp:ManeuverNode.cs:40-46): set DeltaV, then UpdateFlightPlan.
                ManeuverNode node = solver.AddManeuverNode(ut);
                node.DeltaV = dv;
                solver.UpdateFlightPlan();
                double nodeUt = node.UT;
                var row = new Dictionary<string, object> { { "dv", Vec(dv) }, { "ut", nodeUt } };
                Orbit patch = node.patch, next = node.nextPatch;
                if (patch == null || next == null) row["error"] = "no patch or next patch";
                else
                {
                    // Both orbits at the node time, in the orbit frame (zup): the change is what the node does to the velocity.
                    Vector3d r = patch.getRelativePositionAtUT(nodeUt), vel = patch.getOrbitalVelocityAtUT(nodeUt);
                    Vector3d delta = next.getOrbitalVelocityAtUT(nodeUt) - vel;
                    Vector3d radial = r.normalized, prograde = vel.normalized, h = Vector3d.Cross(r, vel).normalized;
                    Vector3d inPlaneOut = Vector3d.Cross(vel, h).normalized;
                    Vector3d kspNormal = patch.GetOrbitNormal().normalized;
                    Vector3d u = delta.normalized;
                    Vector3d burn = node.GetBurnVector(patch);
                    row["deltaMps"] = delta.magnitude;
                    row["deltaPositionM"] = (next.getRelativePositionAtUT(nodeUt) - r).magnitude;
                    // Components in m/s along each axis at the node (a unit ΔV along one axis gives ±1 there and 0 elsewhere).
                    row["components"] = new Dictionary<string, object>
                    {
                        { "radialOut", Vector3d.Dot(delta, radial) }, { "inPlaneOut", Vector3d.Dot(delta, inPlaneOut) },
                        { "orbitNormal", Vector3d.Dot(delta, kspNormal) }, { "rxv", Vector3d.Dot(delta, h) }, { "prograde", Vector3d.Dot(delta, prograde) },
                    };
                    row["dotRadialOut"] = Vector3d.Dot(u, radial);
                    row["dotInPlaneOut"] = Vector3d.Dot(u, inPlaneOut);
                    row["dotPrograde"] = Vector3d.Dot(u, prograde);
                    row["dotRxV"] = Vector3d.Dot(u, h);
                    row["dotOrbitNormal"] = Vector3d.Dot(u, kspNormal);
                    row["burnMps"] = burn.magnitude;
                    row["burnVsDeltaDeg"] = Vector3d.Angle(burn, delta.xzy);
                    row["axis"] = Axis(u, radial, prograde, kspNormal);
                    row["orbitAtNode"] = NodeFrame(patch, nodeUt);
                }
                rows.Add(row);
                if (!keep) solver.RemoveManeuverNode(node);
            }
            Log.Info("Travel probe: " + rows.Count + " maneuver node(s) at UT " + ut.ToString("R", CultureInfo.InvariantCulture) + (keep ? ", kept" : ", removed"));
            var d = Ok(rows.Count + " nodes");
            d["rows"] = rows;
            d["orbit"] = OrbitRow(v.orbit);
            d["orbitAtNode"] = before;
            return d;
        }

        /// <summary>The orbit at <paramref name="ut"/>: eccentricity, flight-path angle and whether it is too degenerate for nodes.</summary>
        private static Dictionary<string, object> NodeFrame(Orbit o, double ut)
        {
            Vector3d r = o.getRelativePositionAtUT(ut), vel = o.getOrbitalVelocityAtUT(ut);
            double dot = r.sqrMagnitude > 0 && vel.sqrMagnitude > 0 ? Vector3d.Dot(r.normalized, vel.normalized) : double.NaN;
            double fpa = Math.Asin(Math.Max(-1, Math.Min(1, dot))) * 180 / Math.PI;
            return new Dictionary<string, object>
            {
                { "body", Name(o.referenceBody) }, { "ecc", o.eccentricity }, { "sma", o.semiMajorAxis }, { "radius", r.magnitude }, { "speed", vel.magnitude },
                { "flightPathDeg", fpa }, { "degenerate", !(o.eccentricity < 0.9) || !(Math.Abs(fpa) < 65) || double.IsNaN(dot) },
            };
        }

        private static string Axis(Vector3d u, Vector3d radial, Vector3d prograde, Vector3d normal)
        {
            double r = Vector3d.Dot(u, radial), p = Vector3d.Dot(u, prograde), n = Vector3d.Dot(u, normal);
            if (Math.Abs(p) > 0.999 && Math.Abs(r) > 0.999) return "ambiguous (radial = prograde: degenerate orbit)";
            if (Math.Abs(r) > 0.999) return r > 0 ? "+radialOut" : "-radialOut (radial in)";
            if (Math.Abs(p) > 0.999) return p > 0 ? "+prograde" : "-prograde";
            if (Math.Abs(n) > 0.999) return n > 0 ? "+orbitNormal" : "-orbitNormal (antinormal)";
            return "mixed";
        }

        // ================================================================== teleport (P0.7, P0.11)

        /// <summary>
        /// The teleport route. Optional body values beyond the class summary: <c>recentre</c> (none | driver | setOffset | precise,
        /// see <see cref="Recentre"/>) and <c>legacyPack</c> (true: pack every loaded vessel first, even the landed active one,
        /// and do not repair its OrbitDriver mode: the order of the first runs, for comparison only).
        /// </summary>
        private static double Atanh(double x) => 0.5 * Math.Log((1 + x) / (1 - x));

        private static object Teleport(IDictionary<string, object> body)
        {
            if (!HighLogic.LoadedSceneIsFlight || FlightGlobals.ActiveVessel == null) return Refuse("Only in flight, with an active vessel.");
            if (busy != null) return Refuse("Busy: " + busy);
            if (SwapTransaction.Instance != null && SwapTransaction.Instance.Busy) return Refuse("A swap is running.");
            Vessel v = FlightGlobals.ActiveVessel;
            string recentre = (Str(body, "recentre") ?? "none").ToLowerInvariant();
            if (recentre != "none" && recentre != "driver" && recentre != "setoffset" && recentre != "precise")
                return Refuse("recentre must be none, driver, setOffset or precise.");
            bool legacyPack = Bool(body, "legacyPack", false);
            TimeWarp.SetRate(0, true); // verified in M1
            string shape = (Str(body, "shape") ?? "arrival").ToLowerInvariant();
            int hold = (int)Num(body, "hold", FrameSafety.DefaultUnpackHoldFrames);
            var d = Ok("teleport");
            bool onGround = OnGround(v);
            d["activeOnGround"] = onGround;
            d["legacyPack"] = legacyPack;
            // Stock's order (FlightGlobals.PrepForOrbitSet): clear Landed, then GoOnRails, so the OrbitDriver goes to UPDATE. Packing
            // a landed active vessel before SetShipOrbit leaves it IDLE (see OnGround): SetShipOrbit then packs nothing and the
            // first tick rebuilds the orbit "at rest" (the radial orbits of the first runs). So a vessel on the ground is left
            // for SetShipOrbit to pack.
            d["packed"] = PackAll(hold, onGround && !legacyPack ? v : null);
            if (Bool(body, "clearTarget", true)) d["targetCleared"] = ClearTarget();
            Arrival a = null;
            CelestialBody circle = null;
            double radius = 0;
            if (shape == "circular")
            {
                circle = BodyByName(Str(body, "body")) ?? ActiveStar.Kerbol;
                radius = Str(body, "radiusM") != null ? Num(body, "radiusM", 0) : circle.Radius + Num(body, "altitudeM", 150000);
                if (!(radius > circle.Radius) || radius >= circle.sphereOfInfluence) return Refuse("The radius must be above " + circle.bodyName + "'s surface and inside its SOI.");
            }
            else if (shape == "arrival")
            {
                a = BuildArrival(body, Now, v.mainBody, out string why);
                if (a == null) return Refuse(why);
                d["arrival"] = a.Describe();
            }
            else if (shape == "escape")
            {
                // P4 step 3: an escape hyperbola from a star (default: the vessel's), outbound at radiusM, with periapsis periapsisM
                // and excess speed vInfMps: a = -mu / v^2, e = 1 + rp v^2 / mu, true anomaly from the radius, hyperbolic mean anomaly.
                circle = BodyByName(Str(body, "body")) ?? ActiveStar.ForVessel(v);
                double mu = circle.gravParameter, rp = Num(body, "periapsisM", 1.5e10), vInf = Num(body, "vInfMps", 5000), r = Num(body, "radiusM", 2e10);
                if (!(rp > circle.Radius) || !(vInf > 0) || !(r >= rp) || r >= circle.sphereOfInfluence)
                    return Refuse("An escape needs periapsisM above the surface, vInfMps > 0 and periapsisM <= radiusM inside the SOI.");
                double sma = -mu / (vInf * vInf), ecc = 1 + rp * vInf * vInf / mu, semiLatus = sma * (1 - ecc * ecc);
                double nu = Math.Acos(Math.Max(-1, Math.Min(1, (semiLatus / r - 1) / ecc)));
                double f = 2 * Atanh(Math.Sqrt((ecc - 1) / (ecc + 1)) * Math.Tan(nu / 2));
                double meanAnomaly = ecc * Math.Sinh(f) - f;
                d["escape"] = new Dictionary<string, object>
                {
                    { "body", circle.bodyName }, { "sma", sma }, { "ecc", ecc }, { "periapsisM", rp }, { "vInfMps", vInf }, { "radiusM", r },
                    { "trueAnomalyDeg", nu * 180 / Math.PI }, { "meanAnomaly", meanAnomaly },
                };
                foreach (KeyValuePair<string, object> kv in DoTeleport(v, null, circle, sma, Num(body, "inclinationDeg", 30), meanAnomaly * 180 / Math.PI,
                             Bool(body, "afterSwap", true), hold, Num(body, "watchS", 60), recentre, !legacyPack, ecc))
                    d[kv.Key] = kv.Value;
            }
            else if (shape == "ellipse")
            {
                // P4 step 7 (problem 8): an ellipse about a body (default the vessel's), periapsisRadiusM and apoapsisRadiusM from
                // its centre, at meanAnomalyDeg (default 180: apoapsis). A periapsis under the surface makes a suborbital path
                // that starts in free fall, so stock lets the game be saved there (out of any atmosphere).
                circle = BodyByName(Str(body, "body")) ?? v.mainBody;
                double ra = Num(body, "apoapsisRadiusM", 1.6 * circle.Radius), rp = Num(body, "periapsisRadiusM", 0.5 * circle.Radius);
                if (!(rp > 0) || !(ra >= rp) || ra >= circle.sphereOfInfluence)
                    return Refuse("An ellipse needs 0 < periapsisRadiusM <= apoapsisRadiusM inside the SOI.");
                double sma = (ra + rp) / 2, ecc = (ra - rp) / (ra + rp);
                d["ellipse"] = new Dictionary<string, object> { { "body", circle.bodyName }, { "sma", sma }, { "ecc", ecc }, { "periapsisRadiusM", rp }, { "apoapsisRadiusM", ra } };
                foreach (KeyValuePair<string, object> kv in DoTeleport(v, null, circle, sma, Num(body, "inclinationDeg", 0), Num(body, "meanAnomalyDeg", 180),
                             Bool(body, "afterSwap", true), hold, Num(body, "watchS", 60), recentre, !legacyPack, ecc))
                    d[kv.Key] = kv.Value;
            }
            else if (shape == "gap")
            {
                // P4 step 8 (O19d: crossing the gap by flying is allowed): a straight pass across a ProxyStar's SOI boundary.
                // inbound: on a Kerbol orbit distanceM from the star (default 1.05 SOI), coming from Kerbol's side at speedMps
                // relative to the star, aimed to miss it by missM (default 0.25 SOI). outbound: inside the SOI (default 0.95 SOI),
                // on the far side, moving away from Kerbol. The state is set as Kepler elements through SetShipOrbit.
                CelestialBody star = BodyByName(Str(body, "body")) ?? PoolRegistry.ProxyOf((int)Num(body, "group", 0))?.Body;
                if (star == null || star.orbit == null || star.referenceBody == null) return Refuse("No ProxyStar to fly to.");
                string dir = (Str(body, "direction") ?? "inbound").ToLowerInvariant();
                if (dir != "inbound" && dir != "outbound") return Refuse("direction must be inbound or outbound.");
                double soi = star.sphereOfInfluence, now = Now;
                double dist = Num(body, "distanceM", dir == "inbound" ? 1.05 * soi : 0.95 * soi);
                double miss = Num(body, "missM", 0.25 * soi), speed = Num(body, "speedMps", 20000);
                if (!(miss >= 0) || !(dist > miss) || !(speed > 0) || (dir == "inbound" ? dist <= soi : dist >= soi))
                    return Refuse("inbound needs distanceM beyond the SOI, outbound inside it; missM < distanceM; speedMps > 0.");
                Vector3d starPos = star.orbit.getRelativePositionAtUT(now), starVel = star.orbit.getOrbitalVelocityAtUT(now);
                Vector3d u = starPos.normalized;
                Vector3d w = Vector3d.Cross(u, new Vector3d(0, 0, 1));
                if (w.magnitude < 1e-6) w = Vector3d.Cross(u, new Vector3d(0, 1, 0));
                w = w.normalized;
                double along = Math.Sqrt(dist * dist - miss * miss);
                Vector3d rel = (dir == "inbound" ? -along : along) * u + miss * w, relVel = speed * u;
                CelestialBody reference = dir == "inbound" ? star.referenceBody : star;
                Vector3d pos = dir == "inbound" ? starPos + rel : rel, vel = dir == "inbound" ? starVel + relVel : relVel;
                var o = new Orbit();
                o.UpdateFromStateVectors(pos, vel, reference, now);
                circle = reference;
                d["gap"] = new Dictionary<string, object>
                {
                    { "star", star.bodyName }, { "reference", reference.bodyName }, { "direction", dir }, { "soiM", soi }, { "distanceM", dist },
                    { "missM", miss }, { "speedMps", speed }, { "sma", o.semiMajorAxis }, { "ecc", o.eccentricity }, { "inc", o.inclination },
                    { "lan", o.LAN }, { "argPe", o.argumentOfPeriapsis }, { "meanAnomaly", o.meanAnomalyAtEpoch },
                    { "secondsToBoundary", Math.Abs(dist - soi) / speed },
                };
                foreach (KeyValuePair<string, object> kv in DoTeleport(v, null, reference, o.semiMajorAxis, o.inclination, o.meanAnomalyAtEpoch * 180 / Math.PI,
                             Bool(body, "afterSwap", true), hold, Num(body, "watchS", 60), recentre, !legacyPack, o.eccentricity, o.LAN, o.argumentOfPeriapsis))
                    d[kv.Key] = kv.Value;
            }
            else if (shape == "state")
            {
                // Deep-sky step 8 (dsstep8.py, the flare): a position and velocity relative to a body, in the orbit frame
                // (Orbit.getRelativePositionAtUT's axes), as POST /centre/behind computes them.
                circle = BodyByName(Str(body, "body"));
                if (circle == null) return Refuse("No body '" + Str(body, "body") + "'.");
                var pos = new Vector3d(Num(body, "px", 0), Num(body, "py", 0), Num(body, "pz", 0));
                var vel = new Vector3d(Num(body, "vx", 0), Num(body, "vy", 0), Num(body, "vz", 0));
                if (!(pos.magnitude > circle.Radius) || pos.magnitude >= circle.sphereOfInfluence)
                    return Refuse("The position must be above " + circle.bodyName + "'s surface and inside its SOI.");
                var o = new Orbit();
                o.UpdateFromStateVectors(pos, vel, circle, Now);
                d["state"] = new Dictionary<string, object>
                {
                    { "body", circle.bodyName }, { "sma", o.semiMajorAxis }, { "ecc", o.eccentricity }, { "inc", o.inclination },
                    { "lan", o.LAN }, { "argPe", o.argumentOfPeriapsis }, { "meanAnomaly", o.meanAnomalyAtEpoch },
                };
                foreach (KeyValuePair<string, object> kv in DoTeleport(v, null, circle, o.semiMajorAxis, o.inclination, o.meanAnomalyAtEpoch * 180 / Math.PI,
                             Bool(body, "afterSwap", true), hold, Num(body, "watchS", 60), recentre, !legacyPack, o.eccentricity, o.LAN, o.argumentOfPeriapsis))
                    d[kv.Key] = kv.Value;
            }
            else return Refuse("shape must be arrival, circular, escape, ellipse, gap or state.");
            if (shape != "escape" && shape != "ellipse" && shape != "gap" && shape != "state")
                foreach (KeyValuePair<string, object> kv in DoTeleport(v, a, circle, radius, Num(body, "inclinationDeg", 0), Num(body, "meanAnomalyDeg", 0),
                             Bool(body, "afterSwap", true), hold, Num(body, "watchS", 60), recentre, !legacyPack))
                    d[kv.Key] = kv.Value;
            d["message"] = "Teleported " + Shown(v.vesselName) + " to " + (a != null ? "an arrival hyperbola about " + a.Star.bodyName
                               : shape == "escape" ? "an escape hyperbola from " + circle.bodyName
                               : shape == "ellipse" ? "an ellipse about " + circle.bodyName
                               : shape == "gap" ? "a pass across a ProxyStar's SOI, about " + circle.bodyName : circle.bodyName + " at " + radius + " m") +
                           (recentre != "none" ? ", recentre " + recentre : "");
            TravelProbeHost.Instance.LastTeleport = d;
            return d;
        }

        /// <summary>
        /// research 25 §3.1 A1 steps 3-4: <c>SetShipOrbit</c> onto the arrival values (or a circular orbit), then
        /// <c>FrameSafety.AfterSwap</c>, so its 120-tick hold is the one that counts (§2.2). Records what happened in the same
        /// frame (SOI events, the star), and starts the host's watch of the unpack and of the origin distance.
        /// <para>Origin distance in the same frame (the "origin" readings of the first P0.11 runs, 34-290 km): PostOrbitSet's
        /// <c>updateFromParameters</c> puts the vessel's float transform at ~1e13 m (one float step there is 2^20 m ≈ 1 Mm), then
        /// the origin shift (PreciseFloatingOrigin's redirect to the double position) moves every vessel by
        /// <c>transform.position - offset</c>, so the transform keeps the float rounding of the ~1e13 m position while the
        /// double state (<see cref="OrbitOriginDistance"/>) is at the origin. The host's origin track shows what the next ticks
        /// do; <paramref name="recentre"/> tries a call right away.</para>
        /// <para><paramref name="fixDriver"/>: after SetShipOrbit, a packed vessel whose OrbitDriver is not in UPDATE mode (packed while
        /// landed) is set to UPDATE, as GoOnRails would have done for a vessel in flight.</para>
        /// </summary>
        private static Dictionary<string, object> DoTeleport(Vessel v, Arrival a, CelestialBody circle, double radius, double incDeg, double mnaDeg,
            bool afterSwap, int hold, double watchS, string recentre = "none", bool fixDriver = true, double ecc = 0, double lanDeg = 0, double argPeDeg = 0)
        {
            TravelProbeHost h = TravelProbeHost.Instance;
            var d = new Dictionary<string, object>();
            CelestialBody before = v.mainBody;
            int soiBefore = h.SoiEvents, eventsBefore = h.EventCount;
            d["partsBefore"] = v.parts != null ? v.parts.Count : 0;
            d["before"] = new Dictionary<string, object>
            {
                { "situation", v.situation.ToString() }, { "landed", v.Landed }, { "splashed", v.Splashed }, { "packed", v.packed },
                { "orbitDriverMode", v.orbitDriver != null ? v.orbitDriver.updateMode.ToString() : null },
                { "originDistanceM", (double)v.transform.position.magnitude }, { "orbitOriginDistanceM", OrbitOriginDistance(v) },
            };
            var sw = Stopwatch.StartNew();
            if (a != null)
            {
                // M1-VERIFY: a negative sma passes SetShipOrbit's Math.Min(0.99 SOI, sma) clamp, so a hyperbola can be set this way
                // (Assembly-CSharp:FlightGlobals.cs:2793-2818); the epoch is "now", which the values already are.
                KspOrbitValues val = a.Values;
                FlightGlobals.fetch.SetShipOrbit(a.RefIndex, val.Eccentricity, val.SemiMajorAxisM, val.InclinationDeg, val.AscendingNodeDeg,
                    val.MeanAnomalyAtEpochRad, val.ArgPeriapsisDeg, 0);
                Expected[v.id] = new Expectation { Values = val, RefIndex = a.RefIndex, TimeToPeriapsisS = a.Plan.TimeToPeriapsisS, What = "teleport " + a.To };
            }
            else
            {
                // radius is the semi-major axis: a circle (ecc 0), or a hyperbola's negative one (the escape shape).
                FlightGlobals.fetch.SetShipOrbit(circle.flightGlobalsIndex, ecc, radius, incDeg, lanDeg, mnaDeg * Math.PI / 180, argPeDeg, 0);
                Expected.Remove(v.id);
            }
            d["setOrbitMs"] = sw.Elapsed.TotalMilliseconds;
            OrbitDriver.UpdateMode mode = v.orbitDriver.updateMode;
            if (fixDriver && v.packed && mode != OrbitDriver.UpdateMode.UPDATE)
            {
                // Decompile: OrbitDriver.UpdateOrbit in IDLE runs TrackRigidbody, which for a kinematic (packed) rigidbody takes the
                // velocity as the body's rotating-frame velocity, i.e. the vessel at rest at the new radius.
                v.orbitDriver.SetOrbitMode(OrbitDriver.UpdateMode.UPDATE);
                d["orbitDriverModeFixed"] = mode.ToString() + " -> UPDATE";
                Log.Warn("Travel probe: " + Shown(v.vesselName) + " was packed with its OrbitDriver in " + mode + " (packed while landed); set to UPDATE after SetShipOrbit");
            }
            d["sameFrame"] = new Dictionary<string, object>
            {
                { "soiEvents", h.SoiEvents - soiBefore }, { "events", h.EventsSince(eventsBefore) }, { "from", Name(before) }, { "to", Name(v.mainBody) },
                { "sunLightTarget", Sun.Instance != null ? Name(Sun.Instance.sun) : null }, { "sunBody", Name(FlightIntegrator.sunBody) },
                { "sceneStar", Name(ActiveStar.ForScene()) }, { "vesselStar", Name(ActiveStar.ForVessel(v)) },
                { "overrideOrbit", FlightGlobals.overrideOrbit }, { "worldDistance", (double)v.transform.position.magnitude },
                { "orbitOriginDistanceM", OrbitOriginDistance(v) }, { "frameVel", FrameVel() },
                { "unpackHold", UnpackHold() }, { "orbitDriverMode", mode.ToString() }, { "landed", v.Landed }, { "packed", v.packed },
            };
            if (afterSwap) FrameSafety.AfterSwap(hold);
            d["afterSwap"] = afterSwap;
            d["after"] = new Dictionary<string, object>
            {
                { "worldDistance", (double)v.transform.position.magnitude }, { "orbitOriginDistanceM", OrbitOriginDistance(v) }, { "frameVel", FrameVel() },
                { "terrainShaderOffset", FloatingOrigin.fetch != null ? (object)FloatingOrigin.TerrainShaderOffset.magnitude : null },
                { "unpackHold", UnpackHold() }, { "packed", v.packed }, { "orbitDriverMode", v.orbitDriver.updateMode.ToString() },
            };
            if (recentre != null && recentre != "none") d["recentre"] = Recentre(v, recentre);
            d["orbit"] = OrbitRow(v.orbit);
            if (a != null) d["check"] = Compare(v.orbit, a.Values, a.RefIndex, a.Plan.TimeToPeriapsisS);
            d["totalMs"] = sw.Elapsed.TotalMilliseconds;
            h.Watch(v, watchS);
            h.TrackOrigin(v);
            Log.Info("Travel probe: SetShipOrbit " + Shown(v.vesselName) + " " + Name(before) + " -> " + Name(v.mainBody) +
                     (a != null ? " on " + a.Values : " circular r=" + radius) + " in " + sw.ElapsedMilliseconds + " ms; afterSwap " + afterSwap +
                     "; origin distance " + ((double)v.transform.position.magnitude).ToString("0.###", CultureInfo.InvariantCulture) + " m (transform), " +
                     (OrbitOriginDistance(v) ?? double.NaN).ToString("0.###", CultureInfo.InvariantCulture) + " m (orbit)");
            return d;
        }

        /// <summary>
        /// Candidate calls to put the vessel on the world origin right after the teleport (for step 2), each measured before and
        /// after in the same frame (transform and orbit distances, origin shifts fired, Krakensbane, the other loaded vessels):
        /// <list type="bullet">
        /// <item>driver: <c>orbitDriver.updateFromParameters()</c>: places the packed vessel from its double orbit state against
        /// the bodies, which the precise shift already moved. No origin shift. What the next tick does anyway for a packed vessel
        /// in UPDATE mode.</item>
        /// <item>setOffset: stock <c>FloatingOrigin.SetOffset(transform.position)</c> (as unpatched PostOrbitSet, and as
        /// FloatingOrigin.FixedUpdate does for an active vessel beyond its 500 m threshold): moves every body by the float error,
        /// every vessel by its transform; TerrainShaderOffset grows by the shift; fires onFloatingOriginShift. Expected: the
        /// transform at 0 but the orbit state off by the same error.</item>
        /// <item>precise: <c>FrameSafety.PreciseOriginResetToActiveVessel()</c> again (SetOffset to the double position, terrain
        /// shader reset, far-collider check). Expected: a near-zero shift that leaves the transform where it was.</item>
        /// </list>
        /// FloatingOrigin.ResetOffset (the context-menu call) recentres on "LaunchPad_spawn" and is not a candidate.
        /// </summary>
        private static Dictionary<string, object> Recentre(Vessel v, string mode)
        {
            TravelProbeHost h = TravelProbeHost.Instance;
            var r = new Dictionary<string, object> { { "mode", mode } };
            int shiftsBefore = h.OriginShiftCount;
            r["before"] = OriginSample(v);
            var sw = Stopwatch.StartNew();
            switch (mode)
            {
                case "driver":
                    v.orbitDriver.updateFromParameters();
                    break;
                case "setoffset":
                    FloatingOrigin.SetOffset(v.transform.position);
                    break;
                case "precise":
                    r["called"] = FrameSafety.PreciseOriginResetToActiveVessel();
                    break;
            }
            r["ms"] = sw.Elapsed.TotalMilliseconds;
            r["after"] = OriginSample(v);
            r["originShifts"] = h.OriginShiftCount - shiftsBefore;
            r["lastShiftM"] = h.OriginShiftCount > shiftsBefore ? (object)h.LastShiftM : null;
            r["frameVel"] = FrameVel();
            r["terrainShaderOffset"] = FloatingOrigin.fetch != null ? (object)FloatingOrigin.TerrainShaderOffset.magnitude : null;
            r["originOffset"] = FloatingOrigin.fetch != null ? (object)FloatingOrigin.Offset.magnitude : null;
            var others = new List<object>();
            foreach (Vessel o in FlightGlobals.VesselsLoaded)
                if (o != null && o != v && others.Count < 10)
                    others.Add(new Dictionary<string, object> { { "name", Shown(o.vesselName) }, { "sample", OriginSample(o) } });
            r["otherLoaded"] = others;
            Log.Info("Travel probe: recentre " + mode + " on " + Shown(v.vesselName) + ": transform " +
                     Convert.ToString(((Dictionary<string, object>)r["before"])["originDistanceM"], CultureInfo.InvariantCulture) + " -> " +
                     Convert.ToString(((Dictionary<string, object>)r["after"])["originDistanceM"], CultureInfo.InvariantCulture) + " m, orbit " +
                     Convert.ToString(((Dictionary<string, object>)r["before"])["orbitOriginDistanceM"], CultureInfo.InvariantCulture) + " -> " +
                     Convert.ToString(((Dictionary<string, object>)r["after"])["orbitOriginDistanceM"], CultureInfo.InvariantCulture) + " m, " +
                     r["originShifts"] + " origin shift(s)");
            return r;
        }

        /// <summary>The vessel's distance from the world origin: its transform, and where its double orbit state puts it.</summary>
        internal static Dictionary<string, object> OriginSample(Vessel v) => new Dictionary<string, object>
        {
            { "originDistanceM", (double)v.transform.position.magnitude }, { "orbitOriginDistanceM", OrbitOriginDistance(v) }, { "packed", v.packed },
        };

        /// <summary>Clears the active vessel's target (research 25 §1.3: it may point at a parked vessel or a hidden body).</summary>
        private static string ClearTarget()
        {
            ITargetable t = FlightGlobals.fetch != null ? FlightGlobals.fetch.VesselTarget : null;
            if (t == null) return null;
            string name = t.GetName();
            FlightGlobals.fetch.SetVesselTarget(null, true);
            Log.Info("Travel probe: cleared the target " + name);
            return name;
        }

        // ================================================================== in-flight re-skin and trips (P0.9, P0.10, P0.14, P0.15)

        private static Vbid preparedStar;
        private static Task<MaterializeSpec> prepared;

        private static object Prepare(IDictionary<string, object> body)
        {
            string text = Str(body, "star");
            if (text == null || !Vbid.TryParse(text, out Vbid star)) return Refuse("star (a star VBID) is required.");
            MaterializeSpec spec = Prepared(star, out Dictionary<string, object> pending);
            if (spec == null) return pending;
            var d = Ok("Prepared " + spec.Source.DisplayName);
            d["bodies"] = spec.Bodies.Count;
            return d;
        }

        /// <summary>The system generated on a worker by <see cref="SystemLoader.Prepare"/>; a pending refusal until it is done.</summary>
        private static MaterializeSpec Prepared(Vbid star, out Dictionary<string, object> pending)
        {
            pending = null;
            if (prepared == null || !star.Equals(preparedStar))
            {
                preparedStar = star;
                prepared = SystemLoader.Prepare(star);
                Log.Info("Travel probe: preparing " + star + " on a worker");
            }
            if (!prepared.IsCompleted)
            {
                pending = Refuse("Preparing " + star + " on a worker; call again.");
                pending["pending"] = true;
                return null;
            }
            if (prepared.IsFaulted || prepared.IsCanceled)
            {
                Exception e = prepared.Exception;
                prepared = null;
                pending = Refuse("Preparing " + star + " failed: " + (e != null ? e.GetBaseException().Message : "cancelled"));
                return null;
            }
            return prepared.Result;
        }

        private sealed class InjectedFailure : Exception
        {
            public InjectedFailure(string at) : base("Injected failure at " + at) { }
        }

        private static object StartRun(IDictionary<string, object> body, bool trip)
        {
            if (!HighLogic.LoadedSceneIsFlight || FlightGlobals.ActiveVessel == null) return Refuse("Only in flight, with an active vessel.");
            if (busy != null) return Refuse("Busy: " + busy);
            if (SwapTransaction.Instance != null && SwapTransaction.Instance.Busy) return Refuse("A swap is running.");
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc == null || !sc.IsInitialized) return Refuse("No galaxy in this save.");
            if (!PoolRegistry.IsReady) return Refuse("The body pool is not ready.");
            var run = new TripRun(sc, FlightGlobals.ActiveVessel, body, trip);
            return run.Start();
        }

        private static string busy;

        internal static void ClearBusy() => busy = null;

        /// <summary>Clears a stuck busy flag and a pending arrival (after a failed scene load or a probe that threw).</summary>
        private static object Reset()
        {
            string was = busy;
            busy = null;
            TravelProbeHost.Instance.Pending = null;
            prepared = null;
            Log.Info("Travel probe: reset (was busy: " + (was ?? "no") + ")");
            var d = Ok("Reset");
            d["wasBusy"] = was;
            return d;
        }

        /// <summary>
        /// One in-flight re-skin (/reskin-inflight) or one whole trip (/trip), research 25 §3.1 (A) and §3.3 (C). Order:
        /// gate → backup save (pg-before-trip) → warp 1×, pack, clear target → hop out of L (trips only) → BackupVessel on every
        /// unloaded vessel → park → apply (one frame, or one slot per frame) → ResetAndWait → restore → CommNet reset → insert
        /// the traveller: scene (skip + SetShipOrbit + AfterSwap + commit save) or reload (edit the proto + commit save +
        /// StartAndFocusVessel). An injected or real failure rolls back by loading the backup (§3.5) when recover=backup.
        /// </summary>
        private sealed class TripRun
        {
            private readonly GalaxyScenario sc;
            private readonly Vessel traveller;
            private readonly IDictionary<string, object> body;
            private readonly bool isTrip;
            private readonly Dictionary<string, object> result = new Dictionary<string, object>();
            private readonly Dictionary<string, object> ms = new Dictionary<string, object>();
            private readonly Stopwatch total = new Stopwatch();
            private readonly Stopwatch step = new Stopwatch();
            private string mode, failAt, recover, phase = "start";
            private bool reskin, split, pqsReset, commnetReset;
            private int splitDelay;
            private double dt;
            private Vbid destination;
            private TripRoute route;
            private MaterializeSpec spec;
            private string backupFile;
            private int backupIndex = -1;
            private double smaBefore, eccBefore;
            private CelestialBody bodyBefore;

            public TripRun(GalaxyScenario sc, Vessel traveller, IDictionary<string, object> body, bool isTrip)
            {
                this.sc = sc;
                this.traveller = traveller;
                this.body = body;
                this.isTrip = isTrip;
            }

            private string Label => isTrip ? "trip" : "reskin";

            public object Start()
            {
                string starText = Str(body, "star");
                if (starText == null) return Refuse("star is required (a star VBID, or kerbol for a trip home).");
                Vbid home = HomeSystem.Id(sc.Seed);
                if (starText.Equals("kerbol", StringComparison.OrdinalIgnoreCase) || starText.Equals("home", StringComparison.OrdinalIgnoreCase)) destination = home;
                else if (!Vbid.TryParse(starText, out destination)) return Refuse("Bad star VBID '" + starText + "'.");
                mode = (Str(body, "mode") ?? (isTrip ? "scene" : "none")).ToLowerInvariant();
                if (isTrip && mode != "scene" && mode != "reload") return Refuse("mode must be scene or reload.");
                failAt = (Str(body, "failAt") ?? "").ToLowerInvariant();
                recover = (Str(body, "recover") ?? (failAt != "" || isTrip ? "backup" : "none")).ToLowerInvariant();
                split = Bool(body, "split", false);
                splitDelay = Math.Max(0, (int)Num(body, "splitDelayFrames", 0));
                pqsReset = Bool(body, "pqsReset", mode != "reload");
                commnetReset = Bool(body, "commnetReset", mode != "reload");
                dt = Num(body, "dt", 0);
                if (dt < 0 || double.IsNaN(dt) || double.IsInfinity(dt)) return Refuse("dt must be a finite number >= 0.");

                CelestialBody star = ActiveStar.ForVessel(traveller);
                bool inPool = PoolRegistry.Find(star) != null;
                Vbid origin = inPool ? sc.CurrentSystem : home;
                if (isTrip)
                {
                    // P4 step 0's probe works on group 0 alone, as one loaded system: an L -> G trip re-skins L's group, with the hop.
                    route = TripRoute.Classify(origin, destination, new[] { sc.CurrentSystem }, SkinApplier.LoadGroup);
                    result["route"] = route.ToString();
                    result["kind"] = route.Kind.ToString();
                    if (route.IsRefused) return Refuse("Trip refused: " + route.RefusalReason);
                    reskin = route.Reskins;
                    Dictionary<string, object> gate = Gate(out bool canTravel);
                    result["gate"] = gate;
                    if (!canTravel && !Bool(body, "ignoreGate", false))
                    {
                        var r = Refuse("The gate refuses the trip: " + string.Join(" ", ToStrings((List<object>)gate["blocking"])));
                        r["gate"] = gate;
                        return r;
                    }
                }
                else
                {
                    if (HomeSystem.IsHome(destination)) return Refuse("Kerbol is not on the pool.");
                    if (destination.Equals(sc.CurrentSystem) && !Bool(body, "force", false)) return Refuse("That system is already loaded (force=true re-applies it).");
                    if (inPool) return Refuse("The active vessel is in the loaded system (" + star.bodyName + "): the re-skin needs it outside (BodyReskinner.CheckQuiet). Use /trip, which hops out first.");
                    reskin = true;
                }
                foreach (Vessel v in FlightGlobals.VesselsLoaded)
                    if (v != null && v != traveller && PoolRegistry.Find(ActiveStar.StarOf(v.mainBody)) != null && reskin && !isTrip)
                        return Refuse("A loaded vessel is in the pool system: " + Shown(v.vesselName));
                if (reskin)
                {
                    spec = Prepared(destination, out Dictionary<string, object> pending);
                    if (spec == null) return pending;
                    foreach (MaterializeIssue i in spec.Issues)
                        if (i.Severity == IssueSeverity.Invalid) return Refuse(spec.Source.DisplayName + " maps with an invalid value: " + i.Message);
                    prepared = null; // the next run prepares again (surface pins may change with parking)
                }

                busy = Label;
                total.Start();
                result["label"] = Label;
                result["destination"] = destination.ToString();
                result["mode"] = mode;
                result["split"] = split;
                result["failAt"] = failAt;
                result["recover"] = recover;
                result["ms"] = ms;
                result["traveller"] = Pid(traveller);
                result["origin"] = Name(traveller.mainBody);
                bodyBefore = traveller.mainBody;
                smaBefore = traveller.orbit.semiMajorAxis;
                eccBefore = traveller.orbit.eccentricity;
                Log.Info("Travel probe " + Label + ": " + Shown(traveller.vesselName) + " from " + Name(traveller.mainBody) + " to " + destination +
                         " (mode " + mode + ", split " + split + ", failAt '" + failAt + "', recover " + recover + ")");
                try
                {
                    Begin();
                    if (reskin)
                    {
                        // P4 step 0's probe stays on group 0 (SkinApplier.LoadGroup), as trips do until double pool step 5.
                        MaterializedSystem sys = SkinApplier.Build(destination, spec.Bodies, spec.Profile.Name, SkinApplier.LoadGroup);
                        if (sys == null) throw new InvalidOperationException("The system could not be assigned to the body pool.");
                        if (split)
                        {
                            phase = "apply";
                            result["running"] = true;
                            TravelProbeHost.Instance.StartCoroutine(ApplySplit(sys));
                            return Report(true, "Split apply started; poll /travel/probe/last");
                        }
                        Time("apply", () =>
                        {
                            if (!SkinApplier.Apply(sc, SkinApplier.LoadGroup, sys, "travel probe"))
                                throw new InvalidOperationException("SkinApplier.Apply failed (the group's slots were parked) or was refused; see the log.");
                            Fail("apply");
                        });
                    }
                    AfterApply();
                }
                catch (Exception e)
                {
                    Failed(e);
                }
                return Report(!result.ContainsKey("failed"), null);
            }

            private Dictionary<string, object> Gate(out bool canTravel)
            {
                var settings = new TravelSettings();
                var near = new List<object>();
                foreach (Vessel v in FlightGlobals.VesselsLoaded)
                    if (v != null && v != traveller && (v.GetWorldPos3D() - traveller.GetWorldPos3D()).magnitude <= settings.NearbyVesselRangeM)
                        near.Add(Shown(v.vesselName));
                CelestialBody b = traveller.mainBody;
                var input = new TravelGateInput
                {
                    Mode = TravelMode.Jump,
                    HasDestination = true,
                    DestinationName = destination.ToString(),
                    Landed = traveller.Landed,
                    Splashed = traveller.Splashed,
                    InAtmosphere = b != null && b.atmosphere && traveller.altitude < b.atmosphereDepth,
                    WarpRate = TimeWarp.CurrentRate,
                    ManeuverNodeCount = traveller.patchedConicSolver != null ? traveller.patchedConicSolver.maneuverNodes.Count : 0,
                    NearbyLoadedVesselCount = near.Count,
                    OrbitsCurrentStar = b != null && b.isStar,
                    ReferenceBodyName = b != null && !b.isStar ? b.bodyName : null,
                };
                TravelGateResult r = TravelGate.Evaluate(input, settings);
                var rows = new List<object>();
                foreach (TravelCheck c in r.Checks)
                    rows.Add(new Dictionary<string, object> { { "id", c.Id.ToString() }, { "label", c.Label }, { "passed", c.Passed }, { "detail", c.Detail } });
                var blocking = new List<object>(r.BlockingReasons);
                // Owner answer 2026-12-04 (research 25 §4.6 q5): the traveller must be above its body's rotating-frame altitude.
                // Not in Core's gate yet; checked here so the probes start trips the way the gate will allow them.
                double rotAlt = b != null && b.rotates ? b.inverseRotThresholdAltitude : 0;
                bool above = b == null || !b.rotates || traveller.altitude > rotAlt;
                rows.Add(new Dictionary<string, object>
                {
                    { "id", "AboveRotatingFrame" }, { "label", "Above " + (b != null ? b.bodyName : "?") + "'s rotating-frame altitude" }, { "passed", above },
                    { "detail", "altitude " + traveller.altitude.ToString("0", CultureInfo.InvariantCulture) + " m, threshold " + rotAlt.ToString("0", CultureInfo.InvariantCulture) + " m" },
                });
                if (!above) blocking.Add("Climb above " + rotAlt.ToString("0", CultureInfo.InvariantCulture) + " m first.");
                canTravel = r.CanTravel && above;
                return new Dictionary<string, object>
                {
                    { "canTravel", canTravel }, { "rows", rows }, { "blocking", blocking }, { "nearbyVessels", near },
                };
            }

            private void Begin()
            {
                TimeWarp.SetRate(0, true); // verified in M1: drops out of rails warp before the save
                if (recover == "backup" || isTrip)
                    Time("backupSave", () =>
                    {
                        // D7 / research 25 §3.5: the pre-trip copy is both the player's undo and the failure path. SaveGame(string...)
                        // runs CurrentGame.Updated(), so the flight state now holds fresh protos (BackupVessel on every vessel).
                        backupFile = GamePersistence.SaveGame(BackupSave, HighLogic.SaveFolder, SaveMode.OVERWRITE);
                        backupIndex = HighLogic.CurrentGame.flightState.protoVessels.FindIndex(p => p.vesselID == traveller.id);
                        result["backup"] = backupFile;
                        result["backupIndex"] = backupIndex;
                    });
                Time("pack", () =>
                {
                    result["packed"] = PackAll(FrameSafety.DefaultUnpackHoldFrames);
                    result["targetCleared"] = ClearTarget();
                });
                if (!reskin) return;
                if (PoolRegistry.Find(ActiveStar.ForVessel(traveller)) != null)
                    Time("hop", () =>
                    {
                        // research 25 §3.1 A2 L → G: a holding orbit about Kerbol outside every SOI, for one frame.
                        double r = Num(body, "holdRadiusM", 5e11);
                        TravelProbeHost h = TravelProbeHost.Instance;
                        int before = h.EventCount;
                        FlightGlobals.fetch.SetShipOrbit(ActiveStar.Kerbol.flightGlobalsIndex, 0, r, 0, 0, 0, 0, 0);
                        result["hop"] = new Dictionary<string, object> { { "radiusM", r }, { "events", h.EventsSince(before) }, { "mainBody", Name(traveller.mainBody) } };
                    });
                Time("backupProtos", () =>
                {
                    // research 25 §1.3: protos go stale in flight; BackupVessel copies the live orbit into an unloaded vessel's proto.
                    int n = 0, missing = 0;
                    List<ProtoVessel> protos = HighLogic.CurrentGame.flightState.protoVessels;
                    foreach (Vessel v in FlightGlobals.Vessels)
                    {
                        if (v == null || v.loaded) continue;
                        v.BackupVessel();
                        n++;
                        if (!protos.Contains(v.protoVessel)) missing++;
                    }
                    result["protosBackedUp"] = n;
                    result["protosNotInFlightState"] = missing;
                });
                Time("park", () =>
                {
                    int toPark = SystemLoader.VesselsToPark(SkinApplier.LoadGroup).Count;
                    result["parked"] = VesselParking.ParkPoolVessels(sc, SkinApplier.LoadGroup);
                    result["expectedToPark"] = toPark;
                    Fail("park");
                });
            }

            /// <summary>
            /// The re-skin split over frames (research 25 §3.1 risks: "apply one slot per frame"). SkinApplier.ApplyAll does the same
            /// per-slot work in one call and is private, so this probe-only copy repeats its steps: terrain preparation, each
            /// slot's <c>reskinner.Apply</c>, unassigned slots hidden children first, <c>SetMaterialized</c>.
            /// </summary>
            private IEnumerator ApplySplit(MaterializedSystem sys)
            {
                Exception error = null;
                var sw = Stopwatch.StartNew();
                var perSlot = new List<object>();
                var assigned = new HashSet<int>();
                int frames = 0;
                IDisposable looks = ScaledLooks.Hold();
                try
                {
                    error = Guard(() =>
                    {
                        FrameSafety.HoldVesselUnpack();
                        FrameSafety.ClearStaleInverseRotation(SkinApplier.LoadGroup);
                        if (SwapTransaction.RequireReskinner() is BodyReskinner prep) TerrainPrep.Prepare(sc, sys, prep);
                    });
                    for (int i = 0; error == null && i < sys.Bodies.Count; i++)
                    {
                        SlotAssignment a = sys.Bodies[i];
                        int index = i;
                        error = Guard(() =>
                        {
                            if (failAt == "apply-half" && index == sys.Bodies.Count / 2) throw new InjectedFailure("apply-half");
                            PoolSlot slot = PoolRegistry.Get(a.Slot);
                            var one = Stopwatch.StartNew();
                            FrameSafety.HoldVesselUnpack();
                            using (FarColliderGuard.Batch()) SwapTransaction.RequireReskinner().Apply(slot, a.Spec);
                            slot.CurrentId = a.Spec.Id;
                            assigned.Add(a.Slot);
                            perSlot.Add(slot.Definition.InternalName + " " + one.ElapsedMilliseconds + " ms");
                        });
                        if (error != null) break;
                        for (int k = 0; k <= splitDelay; k++)
                        {
                            frames++;
                            yield return null;
                        }
                        if (!HighLogic.LoadedSceneIsFlight) error = new InvalidOperationException("Left flight during the split apply.");
                    }
                    if (error == null)
                        error = Guard(() =>
                        {
                            IBodyReskinner r = SwapTransaction.RequireReskinner();
                            IReadOnlyList<PoolSlot> own = PoolRegistry.SlotsOf(SkinApplier.LoadGroup);
                            for (int i = own.Count - 1; i >= 0; i--)
                            {
                                PoolSlot slot = own[i];
                                if (assigned.Contains(slot.Definition.Slot) || slot.IsParked) continue;
                                using (FarColliderGuard.Batch()) r.Park(slot);
                                slot.CurrentId = null;
                            }
                            sc.SetMaterialized(SkinApplier.LoadGroup, sys);
                        });
                }
                finally
                {
                    looks.Dispose();
                }
                ms["applySplitWall"] = sw.ElapsedMilliseconds;
                result["splitFrames"] = frames;
                result["perSlot"] = perSlot;
                result.Remove("running");
                if (error == null) error = Guard(AfterApply);
                if (error != null)
                {
                    if (phase == "apply" && HighLogic.LoadedSceneIsFlight)
                        Guard(() => SkinApplier.ParkGroup(sc, SkinApplier.LoadGroup, "travel probe rollback")); // as SkinApplier does on a failed apply
                    Failed(error);
                }
                Report(!result.ContainsKey("failed"), null);
            }

            private void AfterApply()
            {
                if (reskin)
                {
                    if (pqsReset)
                        Time("pqsReset", () =>
                        {
                            // research 25 §1.2 item 4: a fresh wait on every shown sphere, as stock does at each flight start.
                            // M1-VERIFY: ResetAndWait() on a far sphere in flight brings the terrain up when the vessel arrives (P0.10).
                            int n = 0;
                            foreach (PoolSlot s in PoolRegistry.SlotsOf(SkinApplier.LoadGroup))
                                if (!s.IsParked && s.Body != null && s.Body.pqsController != null && s.Body.pqsController.gameObject.activeInHierarchy)
                                {
                                    s.Body.pqsController.ResetAndWait();
                                    n++;
                                }
                            result["pqsReset"] = n;
                        });
                    Time("restore", () =>
                    {
                        result["restored"] = sc.CurrentSystem != null ? VesselParking.RestoreSystem(sc.CurrentSystem, sc) : 0;
                        Fail("restore");
                    });
                    if (commnetReset)
                        Time("commnetReset", () =>
                        {
                            // research 25 §1.5. M1-VERIFY: CommNetNetwork.Reset() rebuilds every occluder from the bodies' current radii.
                            if (CommNet.CommNetNetwork.Initialized) CommNet.CommNetNetwork.Reset();
                            result["commnetReset"] = CommNet.CommNetNetwork.Initialized;
                        });
                    result["loadedNow"] = sc.CurrentSystem?.ToString();
                }
                phase = "insert";
                result["travellerAfterReskin"] = new Dictionary<string, object>
                {
                    { "body", Name(traveller.mainBody) }, { "packed", traveller.packed },
                    { "smaRel", Math.Abs(traveller.orbit.semiMajorAxis - smaBefore) / Math.Abs(smaBefore) },
                    { "ecc", Math.Abs(traveller.orbit.eccentricity - eccBefore) }, { "sameBody", traveller.mainBody == bodyBefore },
                };
                if (!isTrip) return;
                if (mode == "scene") Insert();
                else Time("reload", () =>
                {
                    Fail("commit");
                    double newUt = Now + dt;
                    Arrival a = BuildArrival(body, newUt, traveller.mainBody, out string why, route);
                    if (a == null) throw new InvalidOperationException(why);
                    result["arrival"] = a.Describe();
                    result["reload"] = ReloadOnto(traveller, a, newUt, Str(body, "rot") ?? "write", "trip");
                    phase = "reloading";
                });
            }

            /// <summary>research 25 §3.1 A1 steps 3-5: skip the clock and, in the same frame, SetShipOrbit; AfterSwap; commit save.</summary>
            private void Insert()
            {
                Time("insert", () =>
                {
                    double now = Now;
                    if (dt > 0)
                    {
                        // M1-VERIFY: with every vessel packed, the in-flight skip is one large rails step (research 25 §3.2).
                        Planetarium.SetUniversalTime(now + dt);
                        now = Now;
                        result["skippedTo"] = now;
                    }
                    Arrival a = BuildArrival(body, now, traveller.mainBody, out string why, route);
                    if (a == null) throw new InvalidOperationException(why);
                    result["arrival"] = a.Describe();
                    result["teleport"] = DoTeleport(traveller, a, null, 0, 0, 0, true, FrameSafety.DefaultUnpackHoldFrames, Num(body, "watchS", 60));
                    if (a.Trip != null && route != null)
                        result["travellerRecord"] = Values(Traveller.Start(Pid(traveller), traveller.vesselName, a.Trip, route).ToValues());
                });
                Time("commit", () =>
                {
                    Fail("commit");
                    // D8: revert is blocked after a trip (SwapTransaction.BlockRevertIfNeeded re-asserts it on the next flight start).
                    sc.RevertBlocked = true;
                    FlightDriver.CanRevertToPostInit = false;
                    FlightDriver.CanRevertToPrelaunch = false;
                    result["committed"] = GamePersistence.SaveGame("persistent", HighLogic.SaveFolder, SaveMode.OVERWRITE);
                });
                phase = "done";
            }

            private void Fail(string here)
            {
                if (failAt == here) throw new InjectedFailure(here);
            }

            private void Time(string name, Action action)
            {
                phase = name;
                step.Reset();
                step.Start();
                action();
                ms[name] = step.Elapsed.TotalMilliseconds;
            }

            private static Exception Guard(Action action)
            {
                try
                {
                    action();
                    return null;
                }
                catch (Exception e)
                {
                    return e;
                }
            }

            private void Failed(Exception e)
            {
                result["failed"] = e.GetType().Name + ": " + e.Message;
                result["failedAt"] = phase;
                result["injected"] = e is InjectedFailure;
                if (e is InjectedFailure) Log.Warn("Travel probe " + Label + ": " + e.Message);
                else Log.Error("Travel probe " + Label + " failed at " + phase + ": " + e);
                if (recover == "backup" && backupFile != null && backupIndex >= 0 && HighLogic.LoadedSceneIsFlight)
                {
                    // research 25 §3.5: drop the half-changed state and load the pre-trip backup.
                    result["recovering"] = backupFile;
                    TravelProbeHost.Instance.Pending = new PendingArrival
                    {
                        Kind = "recover", Pid = traveller.id, PersistentId = traveller.persistentId, NewUt = double.NaN, AfterSwap = true, Clock = Stopwatch.StartNew(),
                    };
                    busy = "recovering";
                    Log.Warn("Travel probe " + Label + ": loading the backup '" + backupFile + "' on vessel index " + backupIndex);
                    // M1-VERIFY: the string overload reads saves/<folder>/<file>.sfs (Assembly-CSharp:FlightDriver.cs:1141-1147).
                    FlightDriver.StartAndFocusVessel(backupFile, backupIndex);
                }
            }

            private object Report(bool ok, string message)
            {
                ms["total"] = total.Elapsed.TotalMilliseconds;
                result["ok"] = ok;
                result["phase"] = phase;
                result["message"] = message ?? (ok ? Label + " done" : Label + " failed at " + result["failedAt"]);
                if (!result.ContainsKey("running") && busy == Label && phase != "reloading") busy = null;
                result["slots"] = SlotsSummary();
                if (isTrip) TravelProbeHost.Instance.LastTrip = result;
                else TravelProbeHost.Instance.LastReskin = result;
                Log.Info("Travel probe " + Label + ": " + result["message"] + " (" + ms["total"] + " ms)");
                return result;
            }
        }

        private static List<object> SlotsSummary()
        {
            var list = new List<object>();
            foreach (PoolSlot s in PoolRegistry.Slots)
            {
                if (s.IsParked || s.Body == null) continue;
                PQS p = s.Body.pqsController;
                list.Add(s.Definition.InternalName + (p == null ? "" : " pqs started " + p.isStarted + " alive " + p.isAlive + " active " + p.isActive));
            }
            return list;
        }

        private static Dictionary<string, object> Values(IReadOnlyList<KeyValuePair<string, string>> values)
        {
            var d = new Dictionary<string, object>();
            foreach (KeyValuePair<string, string> kv in values) d[kv.Key] = kv.Value;
            return d;
        }

        // ================================================================== soft reload (P0.13) and the stock switch

        internal sealed class PendingArrival
        {
            public string Kind;
            public Guid Pid;
            public uint PersistentId;
            public double NewUt;
            public bool AfterSwap;
            public Stopwatch Clock;
            public Quaternion? Rot;
            public Quaternion? WorldAttitude;
        }

        private static object Reload(IDictionary<string, object> body)
        {
            if (!HighLogic.LoadedSceneIsFlight || FlightGlobals.ActiveVessel == null) return Refuse("Only in flight, with an active vessel.");
            if (busy != null) return Refuse("Busy: " + busy);
            if (SwapTransaction.Instance != null && SwapTransaction.Instance.Busy) return Refuse("A swap is running.");
            Vessel v = FlightGlobals.ActiveVessel;
            double dt = Num(body, "dt", 0);
            if (dt < 0 || double.IsNaN(dt) || double.IsInfinity(dt)) return Refuse("dt must be a finite number >= 0.");
            string rot = (Str(body, "rot") ?? "write").ToLowerInvariant();
            if (rot != "keep" && rot != "reset" && rot != "write") return Refuse("rot must be keep, reset or write.");
            Dictionary<string, object> pre = Preflight(v, out string notReady);
            if (notReady != null && !Bool(body, "force", false))
            {
                var no = Refuse("The traveller is not ready for a reload: " + notReady + " Put it in orbit above the air and above the rotating-frame altitude (or pass force=true).");
                no["preflight"] = pre;
                return no;
            }
            TimeWarp.SetRate(0, true);
            List<object> packed = PackAll(FrameSafety.DefaultUnpackHoldFrames);
            string cleared = ClearTarget();
            double newUt = Now + dt;
            Arrival a = null;
            if ((Str(body, "orbit") ?? "arrival").ToLowerInvariant() == "arrival")
            {
                a = BuildArrival(body, newUt, v.mainBody, out string why);
                if (a == null) return Refuse(why);
            }
            Dictionary<string, object> d = ReloadOnto(v, a, newUt, rot, "reload");
            d["preflight"] = pre;
            d["packed"] = packed;
            d["targetCleared"] = cleared;
            if (a != null) d["arrival"] = a.Describe();
            return d;
        }

        /// <summary>
        /// research 25 §3.3 (C) steps 3-5: <c>Game.Updated()</c>, the traveller's proto edited through its VESSEL node (ORBIT for
        /// D5, sit, rot for the new body, no TARGET, no FLIGHTPLAN), the clock carried in <c>flightState.universalTime</c>, the
        /// commit save, then <c>FlightDriver.StartAndFocusVessel(game, index)</c>. The host finishes on the flight's GUI ready.
        /// </summary>
        private static Dictionary<string, object> ReloadOnto(Vessel v, Arrival a, double newUt, string rot, string kind)
        {
            GalaxyScenario sc = GalaxyScenario.Instance;
            Guid pid = v.id;
            Quaternion world = v.transform.rotation;
            CelestialBody oldBody = v.mainBody;
            Quaternion oldRot = v.srfRelRotation;
            var clock = Stopwatch.StartNew();
            if (sc != null) sc.RevertBlocked = true; // captured by Updated() below
            // M1-VERIFY: Game.Updated() in flight rebuilds the flight state from the live vessels (BackupVessel; a loaded vessel gets
            // a new ProtoVessel) and captures every scenario (Assembly-CSharp:Game.cs:1450-1515).
            Game game = HighLogic.CurrentGame.Updated();
            int index = game.flightState.protoVessels.FindIndex(p => p.vesselID == pid);
            if (index < 0) throw new InvalidOperationException("The traveller is not in the updated flight state.");
            // The proto itself is edited, not rebuilt from a VESSEL node: a ProtoVessel built from a node while the live vessel
            // still exists gets a new persistentId (FlightGlobals.CheckVesselpersistentId finds the live one, decompile). The
            // save's onProtoVesselSave hook writes PG_BODY from the new REF (VbidStamping).
            ProtoVessel pv = game.flightState.protoVessels[index];
            string label = "'" + Shown(v.vesselName) + "' (pid " + pid.ToString("N") + ")";
            var e = new NodeEdit { Arrival = a, Sit = "auto", Rot = rot, OldBody = oldBody, OldRot = oldRot, WorldAttitude = world, NewUt = newUt, Target = "clear", Maneuver = "clear" };
            var d = Ok("Reloading onto " + label);
            d["edit"] = EditProto(pv, e, out Quaternion? writtenRot);
            // M1-VERIFY: flight start sets the clock from the cached game's flightState.universalTime (Assembly-CSharp:FlightDriver.cs:340).
            game.flightState.universalTime = newUt;
            string saved = GamePersistence.SaveGame(game, "persistent", HighLogic.SaveFolder, SaveMode.OVERWRITE);
            d["committed"] = saved;
            d["index"] = index;
            d["newUt"] = newUt;
            d["prepMs"] = clock.Elapsed.TotalMilliseconds;
            if (a != null)
                Expected[pid] = new Expectation
                {
                    Values = a.Values, RefIndex = a.RefIndex, TimeToPeriapsisS = a.Plan.TimeToPeriapsisS, What = kind + " " + a.To, Rot = writtenRot,
                    WorldAttitude = rot == "write" ? world : (Quaternion?)null,
                };
            TravelProbeHost.Instance.Pending = new PendingArrival
            {
                Kind = kind, Pid = pid, PersistentId = v.persistentId, NewUt = newUt, AfterSwap = true, Clock = clock, Rot = writtenRot,
                WorldAttitude = rot == "write" ? world : (Quaternion?)null,
            };
            busy = kind;
            Log.Info("Travel probe: " + kind + " onto " + label + " at index " + index + ", UT " + newUt.ToString("R", CultureInfo.InvariantCulture) +
                     (a != null ? ", " + a.Values + " REF " + a.RefIndex : ", orbit kept") + ", rot " + rot + "; saved '" + saved + "'");
            FlightDriver.StartAndFocusVessel(game, index);
            return d;
        }

        private static object Switch(IDictionary<string, object> body)
        {
            if (!HighLogic.LoadedSceneIsFlight || FlightGlobals.ActiveVessel == null) return Refuse("Only in flight, with an active vessel.");
            if (busy != null) return Refuse("Busy: " + busy);
            if (!TryGuid(Str(body, "pid"), out Guid pid)) return Refuse("pid is required.");
            Vessel v = FindVessel(pid);
            if (v == null) return Refuse("No vessel with that pid.");
            if (v.loaded) return Refuse("That vessel is loaded; the baseline needs an unloaded one (stock then reloads the scene).");
            Vessel from = FlightGlobals.ActiveVessel;
            var target = new Dictionary<string, object>
            {
                { "name", Shown(v.vesselName) }, { "situation", v.situation.ToString() }, { "mainBody", Name(v.mainBody) },
                { "distanceM", (v.GetWorldPos3D() - from.GetWorldPos3D()).magnitude },
            };
            // Stock refuses a switch unless it is clear to save (FlightGlobals.setActiveVessel), and then only shows a message.
            ClearToSaveStatus clear = FlightGlobals.ClearToSave(false);
            if (clear != ClearToSaveStatus.CLEAR)
            {
                var no = Refuse("Stock would refuse the switch: not clear to save (" + clear + ").");
                no["preflight"] = FrameRow(from);
                no["target"] = target;
                return no;
            }
            TravelProbeHost.Instance.Pending = new PendingArrival { Kind = "switch", Pid = pid, PersistentId = v.persistentId, NewUt = double.NaN, Clock = Stopwatch.StartNew() };
            busy = "switch";
            Log.Info("Travel probe: stock switch to the unloaded vessel " + Shown(v.vesselName));
            // Stock: save persistent, then StartAndFocusVessel(CurrentGame.Updated(), index) (Assembly-CSharp:FlightGlobals.cs:2649-2654).
            if (!FlightGlobals.SetActiveVessel(v))
            {
                busy = null;
                TravelProbeHost.Instance.Pending = null;
                return Refuse("Stock refused the switch.");
            }
            var d = Ok("Switching to " + Shown(v.vesselName) + "; poll /travel/probe/last");
            d["target"] = target;
            return d;
        }

        /// <summary>
        /// The traveller's state before a reload (P0.13): in orbit, above the air, above the rotating-frame altitude, clear to
        /// save. <paramref name="notReady"/> names what fails, or is null.
        /// </summary>
        private static Dictionary<string, object> Preflight(Vessel v, out string notReady)
        {
            Dictionary<string, object> d = FrameRow(v) ?? new Dictionary<string, object>();
            d["situation"] = v.situation.ToString();
            d["altitude"] = v.altitude;
            var problems = new List<string>();
            if (v.situation != Vessel.Situations.ORBITING && v.situation != Vessel.Situations.ESCAPING) problems.Add("situation " + v.situation + ".");
            if (d.TryGetValue("inAtmosphere", out object air) && air is bool inAir && inAir) problems.Add("in the atmosphere.");
            if (d.TryGetValue("periapsisClearOfAir", out object pe) && pe is bool clearPe && !clearPe) problems.Add("periapsis in the air or below the surface.");
            if (d.TryGetValue("aboveRotatingFrame", out object rot) && rot is bool above && !above)
                problems.Add("below the rotating-frame altitude (" + Convert.ToString(d["rotatingFrameAltitude"], CultureInfo.InvariantCulture) + " m).");
            ClearToSaveStatus clear = FlightGlobals.ClearToSave(false);
            if (clear != ClearToSaveStatus.CLEAR) problems.Add("not clear to save (" + clear + ").");
            notReady = problems.Count > 0 ? string.Join(" ", problems.ToArray()) : null;
            d["ready"] = notReady == null;
            return d;
        }

        /// <summary>
        /// New crew through the stock roster (P0.12raw and the crewed set-ups need a free kerbal): sandbox games
        /// <c>KerbalRoster.GetNewKerbal(Crew)</c>; career games an applicant hired with <c>HireApplicant</c>, the Astronaut
        /// Complex path (it fires OnCrewmemberHired, so the hire is charged). Optional <c>trait</c> (Pilot, Engineer, Scientist).
        /// </summary>
        private static object Hire(IDictionary<string, object> body)
        {
            KerbalRoster roster = HighLogic.CurrentGame?.CrewRoster;
            if (roster == null) return Refuse("No game loaded.");
            int count = Math.Max(1, Math.Min(8, (int)Num(body, "count", 1)));
            string trait = Str(body, "trait");
            bool career = HighLogic.CurrentGame.Mode == Game.Modes.CAREER;
            var hired = new List<object>();
            for (int i = 0; i < count; i++)
            {
                ProtoCrewMember c;
                if (career)
                {
                    c = roster.GetNewKerbal(ProtoCrewMember.KerbalType.Applicant);
                    roster.HireApplicant(c);
                }
                else c = roster.GetNewKerbal(ProtoCrewMember.KerbalType.Crew);
                if (!string.IsNullOrEmpty(trait)) KerbalRoster.SetExperienceTrait(c, trait);
                c.rosterStatus = ProtoCrewMember.RosterStatus.Available;
                hired.Add(CrewRow(c));
            }
            Log.Info("Travel probe: hired " + hired.Count + " crew (" + (career ? "career applicants" : "new kerbals") + (trait != null ? ", " + trait : "") + ")");
            var d = Ok("Hired " + hired.Count);
            d["hired"] = hired;
            return d;
        }

        /// <summary>Called by the host on the flight's GUI ready after a reload, a switch or a recovery.</summary>
        internal static Dictionary<string, object> FinishArrival(PendingArrival p)
        {
            busy = null;
            Vessel v = FlightGlobals.ActiveVessel;
            var d = new Dictionary<string, object>
            {
                { "kind", p.Kind }, { "loadMs", p.Clock.Elapsed.TotalMilliseconds }, { "ut", Now }, { "plannedUt", double.IsNaN(p.NewUt) ? (object)null : p.NewUt },
                { "utMinusPlan", double.IsNaN(p.NewUt) ? (object)null : Now - p.NewUt },
                { "activePid", v != null ? Pid(v) : null }, { "pidMatches", v != null && v.id == p.Pid },
                { "persistentIdMatches", v != null && v.persistentId == p.PersistentId },
            };
            if (v != null)
            {
                if (p.AfterSwap)
                {
                    FrameSafety.AfterSwap();
                    // Verified in M1: stock listeners tolerate from == to (SwapTransaction.FireSoiChanged).
                    if (v.mainBody != null) GameEvents.onVesselSOIChanged.Fire(new GameEvents.HostedFromToAction<Vessel, CelestialBody>(v, v.mainBody, v.mainBody));
                }
                d["mainBody"] = Name(v.mainBody);
                d["vesselStar"] = Name(ActiveStar.ForVessel(v));
                d["situation"] = v.situation.ToString();
                d["packed"] = v.packed;
                d["worldDistance"] = (double)v.transform.position.magnitude;
                if (p.Rot.HasValue) d["rotErrDeg"] = (double)Quaternion.Angle(v.srfRelRotation, p.Rot.Value);
                if (p.WorldAttitude.HasValue) d["attitudeErrDeg"] = (double)Quaternion.Angle(v.transform.rotation, p.WorldAttitude.Value);
                if (Expected.TryGetValue(v.id, out Expectation e) && v.orbitDriver != null && p.Kind != "recover" && p.Kind != "switch")
                    d["check"] = Compare(v.orbit, e.Values, e.RefIndex, e.TimeToPeriapsisS);
                TravelProbeHost.Instance.Watch(v, 60, p.Clock);
            }
            d["slots"] = SlotsSummary();
            d["currentSystem"] = GalaxyScenario.Instance?.CurrentSystem?.ToString();
            Log.Info("Travel probe: " + p.Kind + " arrived on " + (v != null ? Shown(v.vesselName) : "nothing") + " after " + p.Clock.ElapsedMilliseconds + " ms");
            return d;
        }

        /// <summary>
        /// F5 as stock's <c>QuickSaveLoad.doSave</c> does it (decompile): <c>Updated()</c>, start scene FLIGHT, save, start scene
        /// back. Without the FLIGHT start scene, F9 of the file goes to the Space Center (the bridge's own save does not set it).
        /// </summary>
        private static object QuickSave(IDictionary<string, object> body)
        {
            if (!HighLogic.LoadedSceneIsFlight) return Refuse("Only in flight (F5).");
            if (busy != null) return Refuse("Busy: " + busy);
            string name = Str(body, "name") ?? "quicksave";
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name == "persistent") return Refuse("Give a plain file name other than persistent.");
            ClearToSaveStatus clear = FlightGlobals.ClearToSave();
            if (clear != ClearToSaveStatus.CLEAR) return Refuse("Not clear to save: " + clear);
            GameEvents.onGameAboutToQuicksave.Fire();
            Game game = HighLogic.CurrentGame.Updated();
            game.startScene = GameScenes.FLIGHT;
            string saved = GamePersistence.SaveGame(game, name, HighLogic.SaveFolder, SaveMode.OVERWRITE);
            game.startScene = GameScenes.SPACECENTER;
            Log.Info("Travel probe: quicksaved '" + saved + "' in flight");
            var d = Ok("Quicksaved '" + saved + "'");
            d["file"] = saved;
            d["ut"] = Now;
            return d;
        }

        /// <summary>
        /// F9 as stock's <c>QuickSaveLoad.onQuickloadPipelineFinished</c> does it (decompile): load the file, update the scenario
        /// modules, fire onGameStatePostLoad, then <c>StartAndFocusVessel(game, activeVesselIdx)</c>. M1-VERIFY: the upgrade
        /// pipeline stock runs first is skipped (same-version saves only).
        /// </summary>
        private static object QuickLoad(IDictionary<string, object> body)
        {
            if (!HighLogic.LoadedSceneIsFlight) return Refuse("Only in flight (F9).");
            if (busy != null) return Refuse("Busy: " + busy);
            string name = Str(body, "name") ?? "quicksave";
            ConfigNode node = GamePersistence.LoadSFSFile(name, HighLogic.SaveFolder);
            if (node == null) return Refuse("No save file '" + name + "' in " + HighLogic.SaveFolder + ".");
            Game game = GamePersistence.LoadGameCfg(node, name, true, false);
            if (game == null || game.flightState == null || !game.compatible) return Refuse("'" + name + "' did not load as a compatible game.");
            if (game.startScene != GameScenes.FLIGHT) return Refuse("'" + name + "' was not saved in flight (start scene " + game.startScene + ").");
            GamePersistence.UpdateScenarioModules(game);
            GameEvents.onGameStatePostLoad.Fire(node);
            int index = game.flightState.activeVesselIdx;
            ProtoVessel pv = index >= 0 && index < game.flightState.protoVessels.Count ? game.flightState.protoVessels[index] : null;
            TravelProbeHost.Instance.Pending = new PendingArrival
            {
                Kind = "f9", Pid = pv != null ? pv.vesselID : Guid.Empty, PersistentId = pv != null ? pv.persistentId : 0, NewUt = double.NaN, Clock = Stopwatch.StartNew(),
            };
            busy = "f9";
            Log.Info("Travel probe: F9 of '" + name + "' onto vessel index " + index);
            FlightDriver.StartAndFocusVessel(game, index);
            var d = Ok("Quickloading '" + name + "'; poll /travel/probe/last");
            d["index"] = index;
            d["vessel"] = pv != null ? Shown(pv.vesselName) : null;
            return d;
        }

        private static object AcceptContracts(IDictionary<string, object> body)
        {
            if (Contracts.ContractSystem.Instance == null) return Refuse("No contract system here (career games, after a save is loaded).");
            int want = (int)Num(body, "accept", 1), accepted = 0;
            foreach (Contracts.Contract c in Contracts.ContractSystem.Instance.Contracts.ToArray())
                if (accepted < want && c.ContractState == Contracts.Contract.State.Offered && c.Accept()) accepted++;
            Log.Info("Travel probe: accepted " + accepted + " contracts");
            var d = (Dictionary<string, object>)World();
            d["message"] = "Accepted " + accepted + " contracts";
            d["accepted"] = accepted;
            return d;
        }

        // ================================================================== away crew (P0.5)

        private static readonly Dictionary<Guid, ConfigNode> Stashed = new Dictionary<Guid, ConfigNode>();

        private static object Stash(IDictionary<string, object> body)
        {
            if (HighLogic.LoadedScene != GameScenes.TRACKSTATION) return Refuse("Only in the Tracking Station.");
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc == null) return Refuse("GalaxyScenario is not loaded.");
            if (!TryGuid(Str(body, "pid"), out Guid pid)) return Refuse("pid is required.");
            ProtoVessel pv = HighLogic.CurrentGame.flightState.protoVessels.Find(p => p.vesselID == pid);
            if (pv == null) return Refuse("No vessel with that pid in the flight state.");
            if (pv.orbitSnapShot == null || !PoolRegistry.IsPoolBody(VbidStamping.BodyAt(pv.orbitSnapShot.ReferenceBodyIndex)))
                return Refuse("Stash a vessel that orbits a pool body (it is taken out by parking, then out of PARKED).");
            // Parking takes it out of the flight state with its crew kept Assigned; taking the node out of PARKED leaves the crew
            // assigned to a vessel stock cannot see and AwayCrew does not know (p4-plan problem 2).
            ConfigNode node = VesselParking.Park(pv, sc);
            if (node == null) return Refuse("Parking refused; see the log.");
            Vbid.TryParse(node.GetNode("ORBIT").GetValue(VbidStamping.KeyBody), out Vbid bodyId);
            bool removed = sc.Parked.Remove(VbidStamping.SystemOf(bodyId), node);
            Stashed[pid] = node;
            WriteStashFile();
            var crew = AwayCrew.CrewOf(node);
            Log.Info("Travel probe: stashed " + VbidStamping.Label(node) + " outside PARKED with crew " + string.Join(", ", crew.ToArray()));
            var d = Ok("Stashed " + VbidStamping.Label(node));
            d["removedFromParked"] = removed;
            d["crew"] = new List<object>(crew);
            d["stashFile"] = StashPath();
            return d;
        }

        private static object Unstash(IDictionary<string, object> body)
        {
            if (HighLogic.LoadedScene != GameScenes.TRACKSTATION) return Refuse("Only in the Tracking Station.");
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc == null) return Refuse("GalaxyScenario is not loaded.");
            if (!TryGuid(Str(body, "pid"), out Guid pid) || !Stashed.TryGetValue(pid, out ConfigNode node)) return Refuse("No stashed vessel with that pid.");
            Vbid.TryParse(node.GetNode("ORBIT").GetValue(VbidStamping.KeyBody), out Vbid bodyId);
            Vbid system = VbidStamping.SystemOf(bodyId);
            sc.Parked.Add(system, node);
            ProtoVessel back = system != null && system.Equals(sc.CurrentSystem) ? VesselParking.Restore(node, sc) : null;
            Stashed.Remove(pid);
            WriteStashFile();
            Log.Info("Travel probe: unstashed " + VbidStamping.Label(node) + (back != null ? " into the flight state" : " into PARKED"));
            var d = Ok("Unstashed " + VbidStamping.Label(node));
            d["restored"] = back != null;
            return d;
        }

        private static string StashPath() => Path.Combine(Path.Combine(KSPUtil.ApplicationRootPath, "saves"), Path.Combine(HighLogic.SaveFolder ?? "", StashFile));

        /// <summary>Keeps stashed vessels on disk too, so a crash does not lose them (load the file by hand if needed).</summary>
        private static void WriteStashFile()
        {
            try
            {
                var root = new ConfigNode();
                ConfigNode stash = root.AddNode("PG_TRAVELPROBE_STASH");
                foreach (ConfigNode n in Stashed.Values) stash.AddNode(n.CreateCopy());
                root.Save(StashPath());
            }
            catch (Exception e)
            {
                Log.Warn("Travel probe: could not write the stash file: " + e.Message);
            }
        }

        // ================================================================== progress and XP (P0.6)

        private static object Progress(IDictionary<string, object> body)
        {
            ProgressTracking pt = ProgressTracking.Instance;
            if (pt == null) return Refuse("No ProgressTracking in this game or scene (career and science games).");
            string name = Str(body, "body");
            string action = (Str(body, "action") ?? "read").ToLowerInvariant();
            var d = Ok("progress");
            if (action != "read")
            {
                if (name == null) return Refuse("body is required to change progress.");
                CelestialBodySubtree tree = pt.GetBodyTree(name);
                if (tree == null) return Refuse("No progress tree for " + name + ".");
                ProgressNode n = Part(tree, (Str(body, "part") ?? "orbit").ToLowerInvariant());
                if (n == null) return Refuse("part must be flyby, orbit, landing, escape, suborbit or flight.");
                if (action == "reach") n.Reach();
                else if (action == "complete") n.Complete();
                else return Refuse("action must be read, reach or complete.");
                Log.Info("Travel probe: progress " + name + " " + (Str(body, "part") ?? "orbit") + " " + action);
                d["changed"] = name + " " + action;
            }
            bool all = Bool(body, "all", false);
            var rows = new List<object>();
            if (pt.celestialBodyNodes != null)
                foreach (CelestialBodySubtree t in pt.celestialBodyNodes)
                {
                    string b = t?.Body != null ? t.Body.bodyName : null;
                    if (b == null) continue;
                    if (name != null ? b != name : !all && !b.StartsWith("PGSlot", StringComparison.Ordinal)) continue;
                    rows.Add(new Dictionary<string, object>
                    {
                        { "body", b }, { "displayName", t.Body.displayName }, { "reached", t.IsReached }, { "complete", t.IsComplete },
                        { "flyby", Node(t.flyBy) }, { "orbit", Node(t.orbit) }, { "landing", Node(t.landing) }, { "escape", Node(t.escape) },
                        // P4 step 7: a tree swapped in by ProgressRecords must be the body's and in the achievement tree.
                        { "orbitVessel", RecordVessel(t.orbit) }, { "flybyVessel", RecordVessel(t.flyBy) },
                        { "bodyTree", ReferenceEquals(t.Body.progressTree, t) }, { "inTree", pt.achievementTree != null && pt.achievementTree.Contains(t) },
                    });
                }
            d["trees"] = rows;
            d["treeCount"] = pt.celestialBodyNodes != null ? pt.celestialBodyNodes.Length : 0;
            int achievementNodes = 0;
            if (pt.achievementTree != null)
                foreach (ProgressNode n in pt.achievementTree)
                    if (n is CelestialBodySubtree) achievementNodes++;
            d["achievementBodyTrees"] = achievementNodes;
            d["deployed"] = Persistence.ProgressRecords.Deployed;
            d["last"] = Persistence.ProgressRecords.Last;
            var parked = new List<object>();
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc != null)
                foreach (string system in sc.Parked.ProgressSystems)
                {
                    var bodies = new List<object>();
                    Vbid.TryParse(system, out Vbid sid);
                    foreach (KeyValuePair<string, ConfigNode> kv in sc.Parked.ProgressOf(sid))
                    {
                        ConfigNode tree = kv.Value.GetNode("TREE");
                        var parts = new List<string>();
                        if (tree != null)
                            foreach (ConfigNode n in tree.GetNodes()) parts.Add(n.name);
                        bodies.Add(new Dictionary<string, object>
                        {
                            { "id", kv.Key }, { "slot", kv.Value.GetValue("slot") }, { "parts", parts },
                            { "orbitVessel", tree?.GetNode("Orbit")?.GetNode("vessel")?.GetValue("name") },
                        });
                    }
                    parked.Add(new Dictionary<string, object> { { "system", system }, { "bodies", bodies } });
                }
            d["parked"] = parked;
            return d;
        }

        /// <summary>The vessel a progress record names (stock writes <c>vessel { name flag }</c> under a completed node), or null.</summary>
        private static string RecordVessel(ProgressNode n)
        {
            if (n == null || !n.IsReached) return null;
            var cn = new ConfigNode("n");
            n.Save(cn);
            return cn.GetNode("vessel")?.GetValue("name");
        }

        private static ProgressNode Part(CelestialBodySubtree t, string part)
        {
            switch (part)
            {
                case "flyby": return t.flyBy;
                case "orbit": return t.orbit;
                case "landing": return t.landing;
                case "escape": return t.escape;
                case "suborbit": return t.suborbit;
                case "flight": return t.flight;
                default: return null;
            }
        }

        private static string Node(ProgressNode n) => n == null ? null : (n.IsComplete ? "complete" : n.IsReached ? "reached" : "no");

        private static object CrewLog(IDictionary<string, object> body)
        {
            KerbalRoster roster = HighLogic.CurrentGame?.CrewRoster;
            if (roster == null) return Refuse("No game loaded.");
            string name = Str(body, "kerbal");
            ProtoCrewMember c = null;
            foreach (ProtoCrewMember m in roster.Crew)
                if (m.name == name) c = m;
            if (c == null) return Refuse("No crew member '" + name + "'.");
            string type = Str(body, "type") ?? "Orbit";
            string target = Str(body, "target");
            c.flightLog.AddEntry(type, target);
            if (Bool(body, "archive", true)) c.ArchiveFlightLog();
            Log.Info("Travel probe: flight log " + c.name + " += " + type + " " + target);
            var d = Ok("Logged " + type + " " + target + " for " + c.name);
            d["crew"] = CrewRow(c);
            return d;
        }

        private static object Rename(IDictionary<string, object> body)
        {
            string name = Str(body, "name");
            if (string.IsNullOrEmpty(name)) return Refuse("name is required.");
            Vessel v = TryGuid(Str(body, "pid"), out Guid pid) ? FindVessel(pid) : HighLogic.LoadedSceneIsFlight ? FlightGlobals.ActiveVessel : null;
            if (v == null) return Refuse("No such vessel (give pid outside flight).");
            string before = Shown(v.vesselName);
            v.vesselName = name;
            if (v.protoVessel != null) v.protoVessel.vesselName = name;
            Log.Info("Travel probe: renamed " + before + " to " + name);
            var d = Ok("Renamed " + before + " to " + name);
            d["pid"] = Pid(v);
            return d;
        }

        // ================================================================== plumbing

        private static readonly FieldInfo OpmFetch = typeof(OrbitPhysicsManager).GetField("fetch", BindingFlags.NonPublic | BindingFlags.Static);
        private static readonly FieldInfo OpmRelease = typeof(OrbitPhysicsManager).GetField("releaseUnpackIn", BindingFlags.NonPublic | BindingFlags.Instance);

        /// <summary>The unpack hold and its countdown (research 25 §2.2; private fields of the 1.12.5 decompile, M1-VERIFY).</summary>
        private static Dictionary<string, object> UnpackHold()
        {
            var opm = OpmFetch != null ? OpmFetch.GetValue(null) as OrbitPhysicsManager : null;
            if (opm == null) return null;
            return new Dictionary<string, object>
            {
                { "hold", opm.holdVesselUnpack }, { "releaseIn", OpmRelease != null ? OpmRelease.GetValue(opm) : null }, { "dominantBody", Name(opm.dominantBody) },
            };
        }

        private static CelestialBody SafeDominantBody()
        {
            try { return OrbitPhysicsManager.DominantBody; }
            catch (Exception) { return null; }
        }

        private static object FrameVel()
        {
            if (!HighLogic.LoadedSceneIsFlight) return null;
            try { return Krakensbane.GetFrameVelocity().magnitude; }
            catch (Exception) { return null; }
        }

        internal static double Now => Planetarium.fetch != null ? Planetarium.GetUniversalTime() : 0;

        private static CelestialBody Proxy
        {
            get
            {
                PoolSlot s = PoolRegistry.Get(0);
                return s != null && !s.IsParked ? s.Body : null;
            }
        }

        private static CelestialBody BodyByName(string name)
        {
            if (string.IsNullOrEmpty(name) || FlightGlobals.Bodies == null) return null;
            foreach (CelestialBody b in FlightGlobals.Bodies)
                if (b != null && (b.bodyName == name || b.displayName.Replace("^N", "") == name)) return b;
            return null;
        }

        private static Vessel FindVessel(Guid pid)
        {
            if (FlightGlobals.Vessels == null) return null;
            foreach (Vessel v in FlightGlobals.Vessels)
                if (v != null && v.id == pid) return v;
            return null;
        }

        private static bool TryGuid(string text, out Guid g)
        {
            g = Guid.Empty;
            if (string.IsNullOrEmpty(text)) return false;
            try
            {
                g = new Guid(text);
                return true;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        internal static string Name(CelestialBody b) => b != null ? b.bodyName : null;

        internal static string Pid(Vessel v) => v.id.ToString("N");

        internal static string Shown(string name) => name == null ? null : KSP.Localization.Localizer.Format(name);

        private static List<object> Vec(Vector3d v) => new List<object> { v.x, v.y, v.z };

        private static List<object> Vec(Double3 v) => new List<object> { v.X, v.Y, v.Z };

        private static List<object> Quat(Quaternion q) => new List<object> { (double)q.x, (double)q.y, (double)q.z, (double)q.w };

        private static string[] ToStrings(IEnumerable<object> items)
        {
            var list = new List<string>();
            foreach (object o in items) list.Add(Convert.ToString(o, CultureInfo.InvariantCulture));
            return list.ToArray();
        }

        private static string[] ToStrings(IReadOnlyList<string> items)
        {
            var list = new string[items.Count];
            for (int i = 0; i < items.Count; i++) list[i] = items[i];
            return list;
        }

        private static string Str(IDictionary<string, object> body, string key) =>
            body != null && body.TryGetValue(key, out object v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

        private static double Num(IDictionary<string, object> body, string key, double fallback) =>
            double.TryParse(Str(body, key), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;

        private static bool Bool(IDictionary<string, object> body, string key, bool fallback)
        {
            string s = Str(body, key);
            if (string.IsNullOrEmpty(s)) return fallback;
            return s.Equals("true", StringComparison.OrdinalIgnoreCase) || s == "1";
        }

        private static Dictionary<string, object> Ok(string message) => new Dictionary<string, object> { { "ok", true }, { "message", message } };

        private static Dictionary<string, object> Refuse(string reason) => new Dictionary<string, object> { { "ok", false }, { "reason", reason } };
    }

    /// <summary>
    /// Session host of the travel probes (created on the first probe call, lives across scenes): records SOI changes, rails
    /// changes, vessel destroys and scene loads; watches the unpack after a teleport or an arrival; runs the split apply;
    /// finishes a reload, switch or recovery on the flight's GUI ready. Its event handlers are instance methods (CLAUDE.md).
    /// </summary>
    internal sealed class TravelProbeHost : MonoBehaviour
    {
        internal static TravelProbeHost Instance { get; private set; }

        internal Dictionary<string, object> LastTeleport, LastReskin, LastTrip, LastArrival, WatchResult;
        internal TravelProbe.PendingArrival Pending;
        internal int SoiEvents;
        internal int EventCount;
        internal readonly List<object> Events = new List<object>();

        private int fixedTicks;
        private Guid watchPid;
        private bool watching, unpackSeen;
        private float watchUntil;
        private int watchStartTick, startParts;
        private Stopwatch watchClock;

        private EventData<GameEvents.HostedFromToAction<Vessel, CelestialBody>>.OnEvent soiHandler;
        private EventData<Vessel>.OnEvent offRailsHandler, onRailsHandler, destroyHandler;
        private EventData<GameScenes>.OnEvent sceneRequestHandler, guiReadyHandler;
        private EventData<Vector3d, Vector3d>.OnEvent originShiftHandler;

        internal static TravelProbeHost Ensure()
        {
            if (Instance == null)
            {
                var go = new GameObject("ProceduralGalaxies.TravelProbeHost");
                Instance = go.AddComponent<TravelProbeHost>();
            }
            return Instance;
        }

        private void Awake()
        {
            DontDestroyOnLoad(gameObject);
            soiHandler = OnSoi;
            offRailsHandler = OnOffRails;
            onRailsHandler = OnOnRails;
            destroyHandler = OnVesselDestroy;
            sceneRequestHandler = OnSceneRequested;
            guiReadyHandler = OnGuiReady;
            originShiftHandler = OnOriginShift;
            GameEvents.onVesselSOIChanged.Add(soiHandler);
            GameEvents.onVesselGoOffRails.Add(offRailsHandler);
            GameEvents.onVesselGoOnRails.Add(onRailsHandler);
            GameEvents.onVesselDestroy.Add(destroyHandler);
            GameEvents.onGameSceneLoadRequested.Add(sceneRequestHandler);
            GameEvents.onLevelWasLoadedGUIReady.Add(guiReadyHandler);
            GameEvents.onFloatingOriginShift.Add(originShiftHandler);
        }

        private void OnDestroy()
        {
            GameEvents.onVesselSOIChanged.Remove(soiHandler);
            GameEvents.onVesselGoOffRails.Remove(offRailsHandler);
            GameEvents.onVesselGoOnRails.Remove(onRailsHandler);
            GameEvents.onVesselDestroy.Remove(destroyHandler);
            GameEvents.onGameSceneLoadRequested.Remove(sceneRequestHandler);
            GameEvents.onLevelWasLoadedGUIReady.Remove(guiReadyHandler);
            GameEvents.onFloatingOriginShift.Remove(originShiftHandler);
            if (Instance == this) Instance = null;
        }

        private void FixedUpdate() => fixedTicks++;

        internal int FixedTicks => fixedTicks;

        private void Record(string kind, string text)
        {
            EventCount++;
            Events.Add(new Dictionary<string, object>
            {
                { "n", EventCount }, { "kind", kind }, { "text", text }, { "ut", TravelProbe.Now }, { "realtime", (double)Time.realtimeSinceStartup },
                { "tick", fixedTicks },
            });
            if (Events.Count > 60) Events.RemoveAt(0);
        }

        internal List<object> EventsSince(int count)
        {
            var list = new List<object>();
            foreach (object o in Events)
                if (o is Dictionary<string, object> d && (int)d["n"] > count) list.Add(d);
            return list;
        }

        private void OnSoi(GameEvents.HostedFromToAction<Vessel, CelestialBody> e)
        {
            SoiEvents++;
            Record("soi", (e.host != null ? TravelProbe.Shown(e.host.vesselName) : "?") + ": " + TravelProbe.Name(e.from) + " -> " + TravelProbe.Name(e.to));
        }

        private void OnOffRails(Vessel v)
        {
            if (v == null) return;
            Record("offRails", TravelProbe.Shown(v.vesselName));
            if (watching && !unpackSeen && v.id == watchPid)
            {
                unpackSeen = true;
                WatchResult["unpackMs"] = watchClock.Elapsed.TotalMilliseconds;
                WatchResult["unpackTicks"] = fixedTicks - watchStartTick;
                WatchResult["unpackUt"] = TravelProbe.Now;
            }
        }

        private void OnOnRails(Vessel v)
        {
            if (v != null) Record("onRails", TravelProbe.Shown(v.vesselName));
        }

        private void OnVesselDestroy(Vessel v)
        {
            if (v != null) Record("destroy", TravelProbe.Shown(v.vesselName));
        }

        private void OnSceneRequested(GameScenes scene) => Record("sceneRequested", scene.ToString());

        private void OnGuiReady(GameScenes scene)
        {
            Record("guiReady", scene.ToString());
            if (Pending == null) return;
            if (scene != GameScenes.FLIGHT)
            {
                LastArrival = new Dictionary<string, object> { { "kind", Pending.Kind }, { "error", "scene " + scene + " loaded instead of flight" } };
                Pending = null;
                TravelProbe.ClearBusy();
                return;
            }
            TravelProbe.PendingArrival p = Pending;
            Pending = null;
            try
            {
                LastArrival = TravelProbe.FinishArrival(p);
            }
            catch (Exception e)
            {
                Log.Error("Travel probe: finishing the arrival threw: " + e);
                LastArrival = new Dictionary<string, object> { { "kind", p.Kind }, { "error", e.Message } };
                TravelProbe.ClearBusy();
            }
        }

        /// <summary>
        /// Watches <paramref name="v"/> for <paramref name="seconds"/>: when it unpacks (ms and physics ticks since the
        /// teleport or the start of the reload), the largest g-force and the fewest parts after that.
        /// </summary>
        internal void Watch(Vessel v, double seconds, Stopwatch clock = null)
        {
            watchPid = v.id;
            watching = true;
            unpackSeen = !v.packed && clock == null;
            watchUntil = Time.realtimeSinceStartup + (float)seconds;
            watchStartTick = fixedTicks;
            watchClock = clock ?? Stopwatch.StartNew();
            startParts = v.parts != null ? v.parts.Count : 0;
            WatchResult = new Dictionary<string, object>
            {
                { "vessel", TravelProbe.Shown(v.vesselName) }, { "partsAtStart", startParts }, { "minParts", startParts }, { "maxGeeAfterUnpack", 0.0 },
                { "packedAtStart", v.packed }, { "done", false },
            };
        }

        // ------------------------------------------------------------------ origin track (P0.11)

        internal int OriginShiftCount;
        internal double LastShiftM;
        internal Dictionary<string, object> OriginTrack;
        private List<object> originSamples, originShifts;
        private Guid originPid;
        private bool originDone, originUnpackSeen;
        private int originStartTick, originFrame, originAfterUnpack;
        private double originMaxFromTick2, orbitMaxFromTick2;

        /// <summary>
        /// Follows the active vessel's distance from the world origin after a teleport: every frame for the first 10 frames,
        /// at the unpack and 5 frames after it (transform and double orbit position, physics ticks since the teleport), and
        /// every floating-origin shift in that time (onFloatingOriginShift). Read in Update, after the frame's physics ticks.
        /// </summary>
        internal void TrackOrigin(Vessel v)
        {
            originPid = v.id;
            originDone = false;
            originUnpackSeen = !v.packed;
            originStartTick = fixedTicks;
            originFrame = 0;
            originAfterUnpack = 0;
            originMaxFromTick2 = 0;
            orbitMaxFromTick2 = 0;
            originSamples = new List<object>();
            originShifts = new List<object>();
            OriginTrack = new Dictionary<string, object>
            {
                { "vessel", TravelProbe.Shown(v.vesselName) }, { "sameFrame", TravelProbe.OriginSample(v) }, { "samples", originSamples },
                { "shifts", originShifts }, { "done", false },
            };
        }

        private void OnOriginShift(Vector3d offset, Vector3d nonFrame)
        {
            OriginShiftCount++;
            LastShiftM = offset.magnitude;
            if (originShifts != null && !originDone && originShifts.Count < 40)
                originShifts.Add(new Dictionary<string, object>
                {
                    { "frame", originFrame }, { "ticks", fixedTicks - originStartTick }, { "offsetM", offset.magnitude }, { "nonFrameM", nonFrame.magnitude },
                });
        }

        private void UpdateOriginTrack()
        {
            if (OriginTrack == null || originDone) return;
            Vessel v = HighLogic.LoadedSceneIsFlight ? FlightGlobals.ActiveVessel : null;
            if (v == null || v.id != originPid)
            {
                originDone = true;
                OriginTrack["done"] = true;
                OriginTrack["endReason"] = v == null ? "no active vessel" : "another vessel is active";
                return;
            }
            originFrame++;
            int ticks = fixedTicks - originStartTick;
            Dictionary<string, object> s = TravelProbe.OriginSample(v);
            s["frame"] = originFrame;
            s["ticks"] = ticks;
            bool keep = originFrame <= 10;
            if (ticks >= 2)
            {
                originMaxFromTick2 = Math.Max(originMaxFromTick2, (double)s["originDistanceM"]);
                if (s["orbitOriginDistanceM"] is double od) orbitMaxFromTick2 = Math.Max(orbitMaxFromTick2, od);
                OriginTrack["maxOriginDistanceFromTick2M"] = originMaxFromTick2;
                OriginTrack["maxOrbitOriginDistanceFromTick2M"] = orbitMaxFromTick2;
            }
            if (!originUnpackSeen && !v.packed)
            {
                originUnpackSeen = true;
                OriginTrack["atUnpack"] = s;
                keep = true;
            }
            else if (originUnpackSeen && ++originAfterUnpack == 5)
            {
                OriginTrack["afterUnpack5Frames"] = s;
                keep = true;
                originDone = true;
                OriginTrack["done"] = true;
                OriginTrack["endReason"] = "5 frames after the unpack";
            }
            if (keep && originSamples.Count < 30) originSamples.Add(s);
            if (!originDone && originFrame > 20000)
            {
                originDone = true;
                OriginTrack["done"] = true;
                OriginTrack["endReason"] = "frame limit";
            }
        }

        private void Update()
        {
            UpdateOriginTrack();
            if (!watching) return;
            Vessel v = HighLogic.LoadedSceneIsFlight ? FlightGlobals.ActiveVessel : null;
            if (v == null || v.id != watchPid || Time.realtimeSinceStartup > watchUntil)
            {
                watching = false;
                WatchResult["done"] = true;
                WatchResult["endReason"] = v == null ? "no active vessel" : v.id != watchPid ? "another vessel is active" : "time";
                return;
            }
            if (!unpackSeen && !v.packed)
            {
                unpackSeen = true;
                WatchResult["unpackMs"] = watchClock.Elapsed.TotalMilliseconds;
                WatchResult["unpackTicks"] = fixedTicks - watchStartTick;
            }
            if (!unpackSeen) return;
            int parts = v.parts != null ? v.parts.Count : 0;
            if (parts < (int)WatchResult["minParts"]) WatchResult["minParts"] = parts;
            if (v.geeForce > (double)WatchResult["maxGeeAfterUnpack"]) WatchResult["maxGeeAfterUnpack"] = v.geeForce;
        }
    }
}
#endif
