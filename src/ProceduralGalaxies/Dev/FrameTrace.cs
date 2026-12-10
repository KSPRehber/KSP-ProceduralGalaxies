#if PG_AGENT_BRIDGE
using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Pool;
using UnityEngine;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// R36 (a drive cruise drawn flipping every frame): the active vessel's orbit and frame, one sample per frame.
    /// <c>POST /trace/start {frames}</c> starts a recording (at most 2,000 frames); <c>GET /trace</c> returns it. Each sample:
    /// the warp rate, packed, main body, the orbit's elements and whether it was rewritten since the last frame, the
    /// position and velocity relative to the main body as unit vectors in KSP's fixed frame and in world space, how
    /// radial the course is, the local up the navball uses, the ship's rotation, the frame flags and the root's anchor.
    /// </summary>
    internal sealed class FrameTrace : MonoBehaviour
    {
        private static FrameTrace instance;
        private static readonly List<Dictionary<string, object>> samples = new List<Dictionary<string, object>>();
        private static int left;
        private static Orbit lastOrbit;
        private static double lastEpoch = double.NaN, lastMna = double.NaN;

        public static object Dispatch(string method, string path, IDictionary<string, object> body)
        {
            switch (method + " " + path)
            {
                case "POST /trace/start": return Start(body);
                case "GET /trace": return Get();
                case "GET /cruise": return Flight.CruiseView.Readout();
                case "POST /cruise": return Switch(body);
                default: return null;
            }
        }

        private static object Start(IDictionary<string, object> body)
        {
            if (!HighLogic.LoadedSceneIsFlight || FlightGlobals.ActiveVessel == null)
                return new Dictionary<string, object> { { "ok", false }, { "reason", "Only in flight." } };
            int n = 120;
            if (body != null && body.TryGetValue("frames", out object f) && f != null)
                int.TryParse(Convert.ToString(f, CultureInfo.InvariantCulture), out n);
            samples.Clear();
            left = Math.Max(1, Math.Min(2000, n));
            lastOrbit = null;
            lastEpoch = lastMna = double.NaN;
            navNorth = lastNavNorth = null;
            ballNorth = ballLast = null;
            ball = null;
            if (instance == null) instance = new GameObject("PG FrameTrace").AddComponent<FrameTrace>();
            return new Dictionary<string, object> { { "ok", true }, { "frames", left } };
        }

        /// <summary>POST /cruise {off: true|false}: R36's fixes off (stock's navball and lines, no cue) for the before pictures.</summary>
        private static object Switch(IDictionary<string, object> body)
        {
            if (body != null && body.TryGetValue("off", out object o) && o != null)
            {
                bool off = Convert.ToString(o, CultureInfo.InvariantCulture) == "true";
                Flight.CruiseView.DevOff = off;
                StockFixes.NavBallRootNorth.DevOff = off;
            }
            Dictionary<string, object> d = Flight.CruiseView.Readout();
            d["off"] = Flight.CruiseView.DevOff;
            return d;
        }

        private static object Get() =>
            new Dictionary<string, object> { { "ok", true }, { "left", left }, { "samples", new List<Dictionary<string, object>>(samples) } };

        private void LateUpdate()
        {
            if (left <= 0) return;
            Vessel v = FlightGlobals.ActiveVessel;
            if (!HighLogic.LoadedSceneIsFlight || v == null || v.orbit == null) return;
            left--;
            try
            {
                samples.Add(Sample(v));
            }
            catch (Exception e)
            {
                samples.Add(new Dictionary<string, object> { { "error", e.GetType().Name + ": " + e.Message + " @ " + e.StackTrace } });
            }
        }

        private void OnDestroy()
        {
            if (instance == this) instance = null;
        }

        private static Dictionary<string, object> Sample(Vessel v)
        {
            var d = new Dictionary<string, object> { { "frame", Time.frameCount } };
            Part("orbit", d, () => OrbitPart(v, d));
            Part("frame", d, () => FramePart(v, d));
            Part("navball", d, () => NavPart(v, d));
            Part("camera", d, () => CameraPart(d));
            Part("origin", d, () => OriginPart(d));
            Part("cruise", d, () => CruisePart(d));
            return d;
        }

        /// <summary>One group of readings; an exception is kept under the group's name with its stack, and the rest go on.</summary>
        private static void Part(string name, Dictionary<string, object> d, Action read)
        {
            try
            {
                read();
            }
            catch (Exception e)
            {
                d["error." + name] = e.GetType().Name + ": " + e.Message + " @ " + e.StackTrace;
            }
        }

        private static void OrbitPart(Vessel v, Dictionary<string, object> d)
        {
            Orbit o = v.orbit;
            CelestialBody b = o.referenceBody;
            double ut = Planetarium.GetUniversalTime();
            bool rewritten = !ReferenceEquals(o, lastOrbit) || o.epoch != lastEpoch || o.meanAnomalyAtEpoch != lastMna;
            lastOrbit = o;
            lastEpoch = o.epoch;
            lastMna = o.meanAnomalyAtEpoch;
            Vector3d rel = o.getRelativePositionAtUT(ut), vel = o.getOrbitalVelocityAtUT(ut);
            double sin = rel.magnitude > 0 && vel.magnitude > 0 ? Vector3d.Cross(rel, vel).magnitude / (rel.magnitude * vel.magnitude) : double.NaN;
            d["ut"] = ut;
            d["rate"] = TimeWarp.CurrentRate;
            d["packed"] = v.packed;
            d["mainBody"] = b != null ? b.bodyName : null;
            d["rewritten"] = rewritten;
            d["sma"] = o.semiMajorAxis;
            d["ecc"] = o.eccentricity;
            d["inc"] = o.inclination;
            d["lan"] = o.LAN;
            d["argPe"] = o.argumentOfPeriapsis;
            d["epoch"] = o.epoch;
            d["mna"] = o.meanAnomalyAtEpoch;
            d["trueAnomaly"] = o.trueAnomaly;
            d["r"] = rel.magnitude;
            d["v"] = vel.magnitude;
            d["sinCourse"] = sin;
            d["posLocal"] = U(rel);
            d["velLocal"] = U(vel);
            d["comdMag"] = v.CoMD.magnitude;
            d["bodyPosMag"] = b != null ? b.position.magnitude : double.NaN;
            d["inverseRotation"] = b != null && b.inverseRotation;
            d["anchor"] = OriginRoot.Anchor != null ? OriginRoot.Anchor.ToString() : null;
        }

        private static void FramePart(Vessel v, Dictionary<string, object> d)
        {
            double ut = Planetarium.GetUniversalTime();
            Vector3d rel = v.orbit.getRelativePositionAtUT(ut), vel = v.orbit.getOrbitalVelocityAtUT(ut);
            d["posFixed"] = U(Planetarium.Zup.LocalToWorld(rel));
            d["velFixed"] = U(Planetarium.Zup.LocalToWorld(vel));
            Quaternion inv = Quaternion.Inverse(Planetarium.Rotation);
            d["rotFixed"] = Q(inv * v.transform.rotation);
            d["refRotFixed"] = Q(inv * v.ReferenceTransform.rotation);
            d["planetariumRot"] = Q(Planetarium.Rotation);
        }

        private static void NavPart(Vessel v, Dictionary<string, object> d)
        {
            CelestialBody b = v.orbit.referenceBody;
            d["navNorthFixed"] = NavNorth(v, b);
            d["navNorthTurnDeg"] = lastNavNorth.HasValue && navNorth.HasValue ? Vector3.Angle(lastNavNorth.Value, navNorth.Value) : -1f;
            d["navUpFixed"] = NavUp(v, b);
            // R36 fix: the north the navball actually shows (its rotation with the attitude taken off), and its heading text.
            if (ball == null) ball = UnityEngine.Object.FindObjectOfType<KSP.UI.Screens.Flight.NavBall>();
            ballLast = ballNorth;
            ballNorth = null;
            if (ball == null || ball.navBall == null) return;
            Vector3 north = (Quaternion.Inverse(ball.attitudeGymbal) * ball.navBall.rotation) * Vector3.forward;
            Vector3 f = Quaternion.Inverse(Planetarium.Rotation) * north;
            ballNorth = f;
            d["ballNorthFixed"] = new List<double> { f.x, f.y, f.z };
            d["ballNorthTurnDeg"] = ballLast.HasValue ? Vector3.Angle(ballLast.Value, f) : -1f;
            d["ballHeading"] = ball.headingText != null ? ball.headingText.text : null;
            // The main body's axis on the plane under the ship, in doubles (the north both stock and the fix mean).
            if (b != null && v.ReferenceTransform != null)
            {
                Vector3d up = ((Vector3d)v.ReferenceTransform.position - b.position).normalized;
                Vector3d axis = b.transform.up;
                Vector3d n = axis - up * Vector3d.Dot(axis, up);
                if (n.magnitude > 1e-9)
                    d["axisNorthVsBallDeg"] = Vector3.Angle(Quaternion.Inverse(Planetarium.Rotation) * (Vector3)n.normalized, f);
            }
            d["ballPatchApplied"] = StockFixes.NavBallRootNorth.Applied;
            d["ballPatchFrame"] = StockFixes.NavBallRootNorth.LastFrame;
        }

        private static KSP.UI.Screens.Flight.NavBall ball;
        private static Vector3? ballNorth, ballLast;

        private static void CruisePart(Dictionary<string, object> d)
        {
            Dictionary<string, object> r = Flight.CruiseView.Readout();
            foreach (string k in new[] { "cruising", "linesSkipped", "patchesSkipped", "markerPasses", "iconsLimited", "drawFrames", "drawnView",
                                         "lineShown", "markerShown", "markerAtEdge", "shipPx", "endPx", "markerPx", "starName", "missM", "alongM", "enters" })
                if (r.TryGetValue(k, out object x)) d["cruise." + k] = x;
            Vessel v = FlightGlobals.ActiveVessel;
            d["map"] = MapView.MapIsEnabled;
            if (v == null) return;
            // The stock lines' state: the active vessel's patched conics and orbit line, the target's orbit line.
            PatchedConicRenderer pcr = v.patchedConicRenderer;
            int vectors = 0;
            if (pcr != null && pcr.patchRenders != null) foreach (PatchRendering pr in pcr.patchRenders) if (pr != null && pr.enabled) vectors++;
            d["lines.patchVectors"] = vectors;
            d["lines.vesselLine"] = v.orbitRenderer != null && v.orbitRenderer.OrbitLine != null && v.orbitRenderer.OrbitLine.active;
            ITargetable t = FlightGlobals.fetch != null ? FlightGlobals.fetch.VesselTarget : null;
            OrbitDriver od = t?.GetOrbitDriver();
            d["lines.target"] = t?.GetName();
            d["lines.targetLine"] = od != null && od.Renderer != null && od.Renderer.OrbitLine != null ? (object)od.Renderer.OrbitLine.active : null;
        }

        private static void CameraPart(Dictionary<string, object> d)
        {
            FlightCamera c = FlightCamera.fetch;
            if (c == null) return;
            d["camRotFixed"] = Q(Quaternion.Inverse(Planetarium.Rotation) * c.transform.rotation);
            d["camMode"] = c.mode.ToString();
            d["camFoR"] = c.FoRMode.ToString();
        }

        private static void OriginPart(Dictionary<string, object> d)
        {
            d["krakensbane"] = Krakensbane.GetFrameVelocity().magnitude;
            d["originOffset"] = FloatingOrigin.Offset.magnitude;
        }

        private static Vector3? navNorth, lastNavNorth;

        /// <summary>The navball's north as stock's <c>NavBall.Update</c> computes it (a float vector), turned into KSP's fixed frame.</summary>
        private static List<double> NavNorth(Vessel v, CelestialBody b)
        {
            lastNavNorth = navNorth;
            navNorth = null;
            if (b == null) return null;
            Transform t = v.ReferenceTransform;
            Vector3 north = Vector3.ProjectOnPlane(b.position + (Vector3d)b.transform.up * b.Radius - t.position, (t.position - b.position).normalized).normalized;
            Vector3 fixedNorth = Quaternion.Inverse(Planetarium.Rotation) * north;
            navNorth = fixedNorth;
            return new List<double> { fixedNorth.x, fixedNorth.y, fixedNorth.z };
        }

        private static List<double> NavUp(Vessel v, CelestialBody b)
        {
            if (b == null) return null;
            Vector3 up = (v.ReferenceTransform.position - b.position).normalized;
            Vector3 f = Quaternion.Inverse(Planetarium.Rotation) * up;
            return new List<double> { f.x, f.y, f.z };
        }

        private static List<double> Q(Quaternion q) => new List<double> { q.x, q.y, q.z, q.w };

        private static List<double> U(Vector3d x)
        {
            double m = x.magnitude;
            return m > 0 ? new List<double> { x.x / m, x.y / m, x.z / m } : new List<double> { 0, 0, 0 };
        }
    }
}
#endif
