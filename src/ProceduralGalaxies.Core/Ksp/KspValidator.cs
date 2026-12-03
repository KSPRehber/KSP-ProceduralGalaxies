using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Surface;

namespace ProceduralGalaxies.Core.Ksp
{
    /// <summary>
    /// Every rule the plugin relies on when it materializes a mapped system (docs/p3-plan.md step 2). The mapper runs it
    /// on its own output; a problem means a mapper bug, reported as <see cref="IssueSeverity.Invalid"/>.
    /// </summary>
    public static class KspValidator
    {
        /// <summary>
        /// Problems in a mapped system, as readable lines; empty when it is valid. <paramref name="requireSurfaces"/> is
        /// false for specs mapped without appearance (statistics only).
        /// </summary>
        public static List<string> Check(IReadOnlyList<KspBodySpec> bodies, PoolLimits pool, bool requireSurfaces = true)
        {
            var problems = new List<string>();
            var byId = new Dictionary<string, KspBodySpec>();
            foreach (KspBodySpec b in bodies) byId[b.Id.ToString()] = b;

            int giants = 0, oceans = 0, solids = 0, moons = 0, companions = 0;
            foreach (KspBodySpec b in bodies)
            {
                void Fail(string what) => problems.Add(b.Id + ": " + what);

                if (!Positive(b.RadiusM)) Fail("radius " + N(b.RadiusM));
                if (!Positive(b.GravParameter)) Fail("gravitational parameter " + N(b.GravParameter));
                if (!Positive(b.RotationPeriodS)) Fail("rotation period " + N(b.RotationPeriodS));
                if (!(b.SphereOfInfluenceM > 0)) Fail("sphere of influence " + N(b.SphereOfInfluenceM));

                switch (b.Role)
                {
                    case KspBodyRole.Star: break;
                    case KspBodyRole.CompanionStar: companions++; break;
                    case KspBodyRole.Moon: moons++; break;
                    default:
                        bool ocean = b.Appearance?.Surface?.HasOcean == true;
                        if (b.HasSolidSurface == false) giants++;
                        else if (ocean) oceans++;
                        else solids++;
                        break;
                }

                double atm = b.Atmosphere?.DepthM ?? 0;
                if (b.Role != KspBodyRole.Star)
                {
                    if (b.RadiusM + atm + 10_000 > b.SphereOfInfluenceM) Fail("sphere of influence below the body and its atmosphere");
                    if (b.Orbit == null || b.Parent == null || !byId.TryGetValue(b.Parent.ToString(), out KspBodySpec? parent)) Fail("no parent orbit");
                    else
                    {
                        double room = b.Role == KspBodyRole.Moon ? KspMapper.MoonSoiFraction * parent.SphereOfInfluenceM : 0.9 * parent.SphereOfInfluenceM;
                        if (b.Orbit.ApoapsisM + b.SphereOfInfluenceM > room) Fail("orbit leaves the parent's sphere of influence");
                        if (b.Orbit.PeriapsisM - b.SphereOfInfluenceM < parent.RadiusM + (parent.Atmosphere?.DepthM ?? 0))
                            Fail("sphere of influence reaches into the parent");
                        if (!(b.Orbit.Eccentricity >= 0 && b.Orbit.Eccentricity < 1)) Fail("eccentricity " + N(b.Orbit.Eccentricity));
                    }
                }

                double[] warp = b.TimeWarpAltitudeLimits;
                if (warp == null || warp.Length != 8 || warp[0] != 0) Fail("time warp limits must be 8 values starting at 0");
                else
                    for (int i = 1; i < warp.Length; i++)
                        if (!(warp[i] >= warp[i - 1])) Fail("time warp limits not ascending at " + i);

                if (b.Atmosphere != null) CheckAtmosphere(b, Fail);

                SurfaceSpec? surface = b.Appearance?.Surface;
                if (requireSurfaces && b.HasSolidSurface && b.Role != KspBodyRole.Star && surface == null) Fail("solid body without a surface");
                if (surface != null)
                {
                    if (!surface.IsValid(out string why)) Fail("surface: " + why);
                    if (surface.MinHeightM <= -0.5 * b.RadiusM) Fail("terrain reaches the core");
                    if (atm > 0 && surface.MaxHeightM >= atm) Fail("terrain reaches the top of the atmosphere");
                    if (surface.MaxHeightM >= b.InverseRotThresholdAltitudeM) Fail("terrain rises above the frame-switch altitude");
                    if (surface.MaxHeightM >= b.SpaceAltitudeThresholdM) Fail("terrain rises into space");
                    if (surface.HasOcean && !(surface.MinHeightM < 0 && surface.MaxHeightM > 0)) Fail("ocean without sea floor or land");
                    if (Math.Abs(surface.RadiusM - b.RadiusM) > 0.5) Fail("surface made for another radius");
                }

                RingLook? ring = b.Appearance?.Ring;
                if (ring != null)
                {
                    if (b.Role != KspBodyRole.Planet) Fail("rings on a body that is not a planet");
                    if (!(ring.InnerRadiusM > b.RadiusM + atm)) Fail("ring inside the planet or its atmosphere");
                    if (!(ring.OuterRadiusM > ring.InnerRadiusM)) Fail("ring outer edge inside its inner edge");
                    if (!(ring.OuterRadiusM < KspMapper.MoonRoom(b, bodies))) Fail("ring reaches a moon's sphere of influence");
                    if (!(ring.Opacity > 0 && ring.Opacity <= 1)) Fail("ring opacity " + N(ring.Opacity));
                }
            }

            // Bodies sharing a parent must keep their SOI bands [periapsis − SOI, apoapsis + SOI] apart.
            var siblings = new Dictionary<string, List<KspBodySpec>>();
            foreach (KspBodySpec b in bodies)
                if (b.Parent != null && b.Orbit != null)
                {
                    string key = b.Parent.ToString();
                    if (!siblings.TryGetValue(key, out List<KspBodySpec>? list)) siblings[key] = list = new List<KspBodySpec>();
                    list.Add(b);
                }
            foreach (List<KspBodySpec> list in siblings.Values)
                for (int i = 0; i < list.Count; i++)
                    for (int j = i + 1; j < list.Count; j++)
                    {
                        KspBodySpec x = list[i], y = list[j];
                        bool apart = x.Orbit!.ApoapsisM + x.SphereOfInfluenceM <= y.Orbit!.PeriapsisM - y.SphereOfInfluenceM ||
                                     y.Orbit.ApoapsisM + y.SphereOfInfluenceM <= x.Orbit.PeriapsisM - x.SphereOfInfluenceM;
                        if (!apart) problems.Add(x.Id + " and " + y.Id + ": spheres of influence can meet");
                    }

            if (giants > pool.MaxGiantPlanets) problems.Add(giants + " giant planets for " + pool.MaxGiantPlanets + " slots");
            if (oceans > pool.MaxOceanPlanets) problems.Add(oceans + " ocean planets for " + pool.MaxOceanPlanets + " slots");
            if (solids > pool.MaxSolidPlanets) problems.Add(solids + " solid planets for " + pool.MaxSolidPlanets + " slots");
            if (moons > pool.MaxMoons) problems.Add(moons + " moons for " + pool.MaxMoons + " slots");
            if (companions > pool.MaxCompanions) problems.Add(companions + " companions for " + pool.MaxCompanions + " slots");
            return problems;
        }

        private static void CheckAtmosphere(KspBodySpec b, Action<string> fail)
        {
            KspAtmosphereSpec a = b.Atmosphere!;
            if (!Positive(a.DepthM)) fail("atmosphere depth " + N(a.DepthM));
            if (!Positive(a.PressureSeaLevelKPa)) fail("sea-level pressure " + N(a.PressureSeaLevelKPa));
            IReadOnlyList<CurveKey> p = a.PressureCurve;
            if (p.Count < 2 || p[0].Time != 0 || p[p.Count - 1].Time != a.DepthM || p[p.Count - 1].Value != 0) fail("pressure curve ends");
            for (int i = 1; i < p.Count; i++)
                if (!(p[i].Value < p[i - 1].Value) || !(p[i].Time > p[i - 1].Time)) fail("pressure curve not falling at key " + i);
            foreach (CurveKey t in a.TemperatureCurve)
                if (!Positive(t.Value)) fail("air temperature " + N(t.Value) + " K at " + N(t.Time) + " m");
            if (b.FlyingAltitudeThresholdM >= a.DepthM) fail("flying threshold above the atmosphere");
            if (b.InverseRotThresholdAltitudeM < a.DepthM) fail("frame switch inside the atmosphere");

            KspTemperatureOffsets? o = a.TemperatureOffsets;
            if (o == null) return;
            double coldest = Min(o.LatitudeBias) - Max(o.AxialSunMult) + Math.Min(0, Min(o.EccentricityBias));
            if (a.TemperatureSeaLevelK + coldest <= 0) fail("temperature offsets take the air below 0 K");
            foreach (IReadOnlyList<CurveKey> curve in new[] { o.LatitudeBias, o.LatitudeSunMult, o.AxialSunBias, o.AxialSunMult, o.AltitudeSunMult, o.EccentricityBias })
                foreach (CurveKey k in curve)
                    if (!Finite(k.Value) || !Finite(k.InTangent) || !Finite(k.OutTangent)) fail("temperature offset curve has a non-finite key");
        }

        private static double Min(IReadOnlyList<CurveKey> c)
        {
            double m = double.MaxValue;
            foreach (CurveKey k in c) m = Math.Min(m, k.Value);
            return c.Count == 0 ? 0 : m;
        }

        private static double Max(IReadOnlyList<CurveKey> c)
        {
            double m = double.MinValue;
            foreach (CurveKey k in c) m = Math.Max(m, Math.Abs(k.Value));
            return c.Count == 0 ? 0 : m;
        }

        private static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
        private static bool Positive(double v) => Finite(v) && v > 0;
        private static string N(double v) => v.ToString("G6", CultureInfo.InvariantCulture);
    }
}
