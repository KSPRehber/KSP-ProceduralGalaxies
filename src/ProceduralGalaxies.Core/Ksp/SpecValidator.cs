using System;
using System.Collections.Generic;
using System.Globalization;

namespace ProceduralGalaxies.Core.Ksp
{
    /// <summary>One broken rule in a finished <see cref="MaterializeSpec"/>.</summary>
    public sealed class SpecViolation
    {
        public SpecViolation(string bodyId, string rule, string detail)
        {
            BodyId = bodyId;
            Rule = rule;
            Detail = detail;
        }

        public string BodyId { get; }
        /// <summary>Short stable rule name, for counting ("soi-nesting", "periapsis-inside-parent"...).</summary>
        public string Rule { get; }
        public string Detail { get; }
        public override string ToString() => Rule + " " + BodyId + ": " + Detail;
    }

    /// <summary>
    /// Checks a finished <see cref="MaterializeSpec"/> against KSP's constraints, independently of how
    /// <see cref="KspMapper"/> built it (P3 "validation pass", docs/research/00-SUMMARY.md §8). The mapper
    /// clamps and drops to stay inside these rules; this re-derives each rule from the output, so a mapper bug
    /// shows up as a violation instead of a broken body in game. An empty result means the spec is safe to apply.
    /// Pure and thread-safe.
    /// </summary>
    public static class SpecValidator
    {
        /// <summary>Clearance between a periapsis and the parent's surface or atmosphere top, metres.</summary>
        public const double PeriapsisClearanceM = 10_000;

        public static IReadOnlyList<SpecViolation> Check(MaterializeSpec spec, PoolLimits pool)
        {
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            if (pool == null) throw new ArgumentNullException(nameof(pool));
            var v = new List<SpecViolation>();
            var byId = new Dictionary<string, KspBodySpec>(StringComparer.Ordinal);
            var children = new Dictionary<string, List<KspBodySpec>>(StringComparer.Ordinal);
            int planets = 0, moons = 0, roots = 0;

            foreach (KspBodySpec b in spec.Bodies)
            {
                string id = b.Id.ToString();
                if (byId.ContainsKey(id)) v.Add(new SpecViolation(id, "duplicate-id", "Body appears twice."));
                byId[id] = b;
                if (b.Parent == null) roots++;
                else
                {
                    string pid = b.Parent.ToString();
                    if (!byId.ContainsKey(pid)) v.Add(new SpecViolation(id, "parent-order", "Parent " + pid + " is missing or listed after the body."));
                    if (!children.TryGetValue(pid, out var list)) children[pid] = list = new List<KspBodySpec>();
                    list.Add(b);
                }
                if (b.Role == KspBodyRole.Planet) planets++;
                if (b.Role == KspBodyRole.Moon) moons++;
                CheckBody(b, v);
            }

            if (roots != 1 || spec.Bodies.Count == 0 || spec.Bodies[0].Role != KspBodyRole.Star || spec.Bodies[0].Parent != null)
                v.Add(new SpecViolation(spec.Bodies.Count > 0 ? spec.Bodies[0].Id.ToString() : "-", "root", "The first body must be the only root, and a star."));
            if (planets > pool.MaxPlanets) v.Add(new SpecViolation("-", "pool-planets", Fmt("{0} planets for {1} slots.", planets, pool.MaxPlanets)));
            if (moons > pool.MaxMoons) v.Add(new SpecViolation("-", "pool-moons", Fmt("{0} moons for {1} slots.", moons, pool.MaxMoons)));
            if (spec.Bodies.Count > 0 && spec.Bodies[0].SphereOfInfluenceM > pool.ProxySphereOfInfluenceM * (1 + 1e-9))
                v.Add(new SpecViolation(spec.Bodies[0].Id.ToString(), "proxy-soi", "Star SOI is larger than the ProxyStar slot allows."));

            foreach (var kv in children)
            {
                if (!byId.TryGetValue(kv.Key, out KspBodySpec? parent)) continue;
                var list = kv.Value;
                double parentTop = parent.RadiusM + (parent.Atmosphere?.DepthM ?? 0);
                double limit = parent.Role == KspBodyRole.Star ? 0.9 * parent.SphereOfInfluenceM : KspMapper.MoonSoiFraction * parent.SphereOfInfluenceM;
                int perParent = 0;
                foreach (var c in list)
                {
                    if (c.Role == KspBodyRole.Moon) perParent++;
                    if (c.Orbit == null) continue;
                    if (c.Orbit.PeriapsisM - c.SphereOfInfluenceM < parentTop + PeriapsisClearanceM)
                        v.Add(new SpecViolation(c.Id.ToString(), "periapsis-inside-parent", Fmt("Periapsis {0:0} m minus SOI {1:0} m reaches the parent ({2:0} m).", c.Orbit.PeriapsisM, c.SphereOfInfluenceM, parentTop)));
                    if (c.Orbit.ApoapsisM + c.SphereOfInfluenceM > limit * (1 + 1e-9))
                        v.Add(new SpecViolation(c.Id.ToString(), "soi-nesting", Fmt("Apoapsis {0:0} m plus SOI {1:0} m passes {2:0} m of the parent's SOI.", c.Orbit.ApoapsisM, c.SphereOfInfluenceM, limit)));
                }
                if (perParent > pool.MaxMoonsPerPlanet)
                    v.Add(new SpecViolation(kv.Key, "pool-moons-per-planet", Fmt("{0} moons for {1} slots.", perParent, pool.MaxMoonsPerPlanet)));

                // Siblings' spheres of influence must never touch: sort by periapsis and compare neighbours.
                var sorted = new List<KspBodySpec>();
                foreach (var c in list) if (c.Orbit != null) sorted.Add(c);
                sorted.Sort((a, b) => a.Orbit!.PeriapsisM.CompareTo(b.Orbit!.PeriapsisM));
                for (int i = 1; i < sorted.Count; i++)
                {
                    var inner = sorted[i - 1];
                    var outer = sorted[i];
                    double gap = (outer.Orbit!.PeriapsisM - outer.SphereOfInfluenceM) - (inner.Orbit!.ApoapsisM + inner.SphereOfInfluenceM);
                    if (gap < 0)
                        v.Add(new SpecViolation(outer.Id.ToString(), "soi-overlap", Fmt("SOI overlaps {0} by {1:0} m.", inner.Id, -gap)));
                }
            }
            return v;
        }

        private static void CheckBody(KspBodySpec b, List<SpecViolation> v)
        {
            string id = b.Id.ToString();
            void Bad(string rule, string detail) => v.Add(new SpecViolation(id, rule, detail));

            if (!Finite(b.RadiusM) || !Finite(b.GravParameter) || !Finite(b.RotationPeriodS) || !Finite(b.SphereOfInfluenceM))
            {
                Bad("not-finite", "Radius, GM, rotation or SOI is NaN or infinite.");
                return;
            }
            if (b.RadiusM < KspMapper.MinRadiusM) Bad("radius", Fmt("Radius {0:0} m is below {1:0} m.", b.RadiusM, KspMapper.MinRadiusM));
            if (b.GravParameter <= 0) Bad("gm", "GM must be positive.");
            if (b.RotationPeriodS <= 0) Bad("rotation", "Rotation period must be positive.");

            if (!b.IsStar)
            {
                double max = b.HasSolidSurface ? KspMapper.MaxSolidRadiusM : KspMapper.MaxGiantRadiusM;
                if (b.RadiusM > max) Bad("radius", Fmt("Radius {0:0} m is above {1:0} m.", b.RadiusM, max));
                double gee = b.GeeAsl, maxGee = b.HasSolidSurface ? KspMapper.MaxSolidGee : KspMapper.MaxGiantGee;
                if (gee < KspMapper.MinGee * (1 - 1e-9) || gee > maxGee * (1 + 1e-9)) Bad("gravity", Fmt("Surface gravity {0:0.####} g is outside {1}–{2} g.", gee, KspMapper.MinGee, maxGee));
                if (b.Orbit == null) Bad("orbit-missing", "Only the root star may have no orbit.");
            }

            if (b.Orbit != null)
            {
                var o = b.Orbit;
                if (!(o.SemiMajorAxisM > 0) || !Finite(o.SemiMajorAxisM)) Bad("orbit", "Semi-major axis must be positive and finite.");
                if (!(o.Eccentricity >= 0 && o.Eccentricity < 1)) Bad("orbit", Fmt("Eccentricity {0} is not in [0, 1).", o.Eccentricity));
                if (!(o.PeriodS > 0) || !Finite(o.PeriodS)) Bad("orbit", "Orbital period must be positive and finite.");
                if (!(o.InclinationDeg >= 0 && o.InclinationDeg <= 180)) Bad("orbit", Fmt("Inclination {0}° is not in [0, 180].", o.InclinationDeg));
            }

            double surfaceTop = b.RadiusM + (b.Atmosphere?.DepthM ?? 0);
            if (!b.IsStar && b.SphereOfInfluenceM < surfaceTop + PeriapsisClearanceM)
                Bad("soi-too-small", Fmt("SOI {0:0} m does not clear the body and atmosphere ({1:0} m).", b.SphereOfInfluenceM, surfaceTop));

            if (b.Atmosphere != null)
            {
                var a = b.Atmosphere;
                if (!(a.DepthM > 0)) Bad("atmosphere", "Atmosphere depth must be positive.");
                var p = a.PressureCurve;
                if (p.Count < 2 || p[0].Time != 0 || p[p.Count - 1].Value != 0 || Math.Abs(p[p.Count - 1].Time - a.DepthM) > 1e-6)
                    Bad("pressure-curve", "Pressure curve must run from 0 to the atmosphere top and end at 0 kPa.");
                for (int i = 1; i < p.Count; i++)
                    if (p[i].Time <= p[i - 1].Time || p[i].Value > p[i - 1].Value) { Bad("pressure-curve", "Pressure must fall with altitude."); break; }
                if (b.InverseRotThresholdAltitudeM < a.DepthM) Bad("thresholds", "Inverse-rotation switch is inside the atmosphere.");
                if (b.FlyingAltitudeThresholdM <= 0 || b.FlyingAltitudeThresholdM >= a.DepthM) Bad("thresholds", "Flying high/low boundary must lie inside the atmosphere.");
            }

            // Synchronous orbit above the atmosphere, or KSP's frame switch and rotating frame disagree.
            if (!b.IsStar && b.GravParameter > 0 && b.RotationPeriodS > 0)
            {
                double rSync = Determinism.DetMath.Cbrt(b.GravParameter * b.RotationPeriodS * b.RotationPeriodS / (4 * Determinism.DetMath.Pi * Determinism.DetMath.Pi));
                if (rSync < surfaceTop * (1 - 1e-6)) Bad("synchronous-orbit", Fmt("Synchronous orbit {0:0} m is inside the atmosphere top {1:0} m.", rSync, surfaceTop));
            }

            if (!b.IsStar)
            {
                if (b.SpaceAltitudeThresholdM <= (b.Atmosphere?.DepthM ?? 0) && b.Atmosphere != null) Bad("thresholds", "Space high/low boundary is inside the atmosphere.");
                if (b.SpaceAltitudeThresholdM >= b.SphereOfInfluenceM - b.RadiusM) Bad("thresholds", "Space high/low boundary is outside the SOI.");
            }

            var w = b.TimeWarpAltitudeLimits;
            if (w == null || w.Length != 8) Bad("warp", "Time warp needs eight altitude limits.");
            else
            {
                if (w[0] != 0) Bad("warp", "The first warp limit must be 0.");
                for (int i = 1; i < w.Length; i++)
                    if (w[i] < w[i - 1]) { Bad("warp", "Warp limits must not decrease."); break; }
                if (b.Atmosphere != null && w[1] < b.Atmosphere.DepthM) Bad("warp", "On-rails warp would be allowed inside the atmosphere.");
                if (!b.IsStar && w[7] >= b.SphereOfInfluenceM - b.RadiusM) Bad("warp", "Highest warp limit is outside the SOI.");
            }
        }

        private static bool Finite(double x) => !double.IsNaN(x) && !double.IsInfinity(x);

        private static string Fmt(string format, params object[] args) => string.Format(CultureInfo.InvariantCulture, format, args);
    }
}
