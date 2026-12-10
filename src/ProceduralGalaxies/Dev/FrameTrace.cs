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
            if (instance == null) instance = new GameObject("PG FrameTrace").AddComponent<FrameTrace>();
            return new Dictionary<string, object> { { "ok", true }, { "frames", left } };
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
                samples.Add(new Dictionary<string, object> { { "error", e.Message } });
            }
        }

        private void OnDestroy()
        {
            if (instance == this) instance = null;
        }

        private static Dictionary<string, object> Sample(Vessel v)
        {
            Orbit o = v.orbit;
            CelestialBody b = o.referenceBody;
            double ut = Planetarium.GetUniversalTime();
            bool rewritten = !ReferenceEquals(o, lastOrbit) || o.epoch != lastEpoch || o.meanAnomalyAtEpoch != lastMna;
            lastOrbit = o;
            lastEpoch = o.epoch;
            lastMna = o.meanAnomalyAtEpoch;
            Vector3d rel = o.getRelativePositionAtUT(ut), vel = o.getOrbitalVelocityAtUT(ut);
            Vector3d relFixed = Planetarium.Zup.LocalToWorld(rel), velFixed = Planetarium.Zup.LocalToWorld(vel);
            Vector3d upWorld = b != null ? (v.CoMD - b.position).normalized : Vector3d.zero;
            double sin = rel.magnitude > 0 && vel.magnitude > 0 ? Vector3d.Cross(rel, vel).magnitude / (rel.magnitude * vel.magnitude) : double.NaN;
            Quaternion rot = v.transform.rotation;
            Quaternion rotFixed = Quaternion.Inverse(Planetarium.Rotation) * rot;
            return new Dictionary<string, object>
            {
                { "frame", Time.frameCount }, { "ut", ut }, { "rate", TimeWarp.CurrentRate }, { "packed", v.packed }, { "mainBody", b?.bodyName },
                { "rewritten", rewritten }, { "sma", o.semiMajorAxis }, { "ecc", o.eccentricity }, { "inc", o.inclination }, { "lan", o.LAN },
                { "argPe", o.argumentOfPeriapsis }, { "epoch", o.epoch }, { "mna", o.meanAnomalyAtEpoch }, { "trueAnomaly", o.trueAnomaly },
                { "r", rel.magnitude }, { "v", vel.magnitude }, { "sinCourse", sin },
                { "posFixed", U(relFixed) }, { "velFixed", U(velFixed) }, { "posLocal", U(rel) },
                { "upWorld", U(upWorld) }, { "comdMag", v.CoMD.magnitude }, { "bodyPosMag", b != null ? b.position.magnitude : double.NaN },
                { "rotFixed", Q(rotFixed) },
                { "inverseRotation", b != null && b.inverseRotation }, { "planetariumRot", Planetarium.Rotation.eulerAngles.ToString() },
                { "anchor", OriginRoot.Anchor?.ToString() },
                { "refRotFixed", Q(Quaternion.Inverse(Planetarium.Rotation) * v.ReferenceTransform.rotation) },
                { "navNorthFixed", NavNorth(v, b) }, { "navNorthTurnDeg", lastNavNorth.HasValue && navNorth.HasValue ? Vector3.Angle(lastNavNorth.Value, navNorth.Value) : -1f },
                { "navUpFixed", NavUp(v, b) },
                { "camRotFixed", FlightCamera.fetch != null ? Q(Quaternion.Inverse(Planetarium.Rotation) * FlightCamera.fetch.transform.rotation) : null },
                { "camMode", FlightCamera.fetch != null ? FlightCamera.fetch.mode.ToString() : null }, { "camFoR", FlightCamera.fetch != null ? FlightCamera.fetch.FoRMode.ToString() : null },
                { "krakensbane", Krakensbane.GetFrameVelocity().magnitude }, { "originOffset", FloatingOrigin.Offset.magnitude },
            };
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
