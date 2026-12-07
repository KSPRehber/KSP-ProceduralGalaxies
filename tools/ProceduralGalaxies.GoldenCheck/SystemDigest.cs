using System;
using ProceduralGalaxies.Core.DeepSky;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.SmallBodies;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.GoldenCheck
{
    /// <summary>Bit-exact digests of generated systems and of their KSP mapping.</summary>
    public static class SystemDigest
    {
        public static ulong Of(StarSystemData s)
        {
            ulong h = 0x5359_5354_454D_0001UL;
            h = Str(h, s.DisplayName);
            h = D(h, s.AgeGyr);
            h = D(h, s.MetallicityFeH);
            h = Star(h, s.Primary);
            if (s.Companion != null)
            {
                h = AddressHash.Combine(h, (ulong)s.Companion.Layout);
                h = Star(h, s.Companion.Physics);
                h = Orbit(h, s.Companion.Orbit);
            }
            foreach (var p in s.Planets) h = Body(h, p);
            foreach (var b in s.Belts)
            {
                h = Str(h, b.Name);
                h = D(h, b.InnerM);
                h = D(h, b.OuterM);
            }
            return h;
        }

        public static ulong Of(SmallBodyCatalog c)
        {
            ulong h = 0x534D_414C_4C00_0001UL;
            foreach (var a in c.Asteroids)
            {
                h = Str(h, a.Address);
                h = Str(h, a.Name);
                h = AddressHash.Combine(h, (ulong)a.Group);
                h = AddressHash.Combine(h, (ulong)a.Composition);
                h = AddressHash.Combine(h, a.IsDwarfPlanet ? 1UL : 0UL);
                h = D(h, a.DiameterM);
                h = D(h, a.MassKg);
                h = D(h, a.Albedo);
                h = D(h, a.RotationPeriodS);
                h = Orbit(h, a.Orbit);
            }
            foreach (var k in c.Comets)
            {
                h = Str(h, k.Address);
                h = Str(h, k.Name);
                h = AddressHash.Combine(h, (ulong)k.Family);
                h = D(h, k.NucleusDiameterM);
                h = D(h, k.MassKg);
                h = D(h, k.RotationPeriodS);
                h = D(h, k.ActivityRadiusM);
                h = Orbit(h, k.Orbit);
            }
            return h;
        }

        public static ulong Of(SpaceObjectData? o)
        {
            if (o == null) return 0;
            ulong h = 0x534D_414C_4C00_0002UL;
            h = Str(h, o.Address);
            h = AddressHash.Combine(h, o.IsComet ? 1UL : 0UL);
            h = AddressHash.Combine(h, (ulong)o.Group);
            h = AddressHash.Combine(h, (ulong)o.Family);
            h = AddressHash.Combine(h, (ulong)o.Composition);
            h = AddressHash.Combine(h, (ulong)o.SizeClass);
            return Orbit(h, o.Orbit);
        }

        public static ulong Of(System.Collections.Generic.IEnumerable<DeepSkyObject> objects)
        {
            ulong h = 0x4445_4550_534B_0001UL;
            foreach (var o in objects)
            {
                h = Str(h, o.Address);
                h = Str(h, o.Name);
                h = AddressHash.Combine(h, (ulong)o.Kind);
                h = Str(h, o.Position.Sector.ToString());
                h = D(h, o.Position.LocalXLy);
                h = D(h, o.Position.LocalYLy);
                h = D(h, o.Position.LocalZLy);
                h = D(h, o.RadiusLy);
                h = D(h, o.LuminositySolar);
                h = D(h, o.Color.R);
                h = D(h, o.Color.G);
                h = D(h, o.Color.B);
                h = D(h, o.Opacity);
                h = D(h, o.AgeYears);
                h = AddressHash.Combine(h, (long)o.MemberCount);
                h = Str(h, o.HostStar?.ToString() ?? "");
                h = AddressHash.Combine(h, o.HostKind.HasValue ? (ulong)o.HostKind.Value + 1 : 0UL);
                h = D(h, o.PulsarPeriodS);
            }
            return h;
        }

        public static ulong Of(MaterializeSpec m)
        {
            ulong h = 0x4B53_5053_5045_0001UL;
            foreach (var b in m.Bodies)
            {
                h = Str(h, b.Id.ToString());
                h = AddressHash.Combine(h, (ulong)b.Role);
                h = D(h, b.RadiusM);
                h = D(h, b.GravParameter);
                h = D(h, b.RotationPeriodS);
                h = D(h, b.SphereOfInfluenceM);
                h = D(h, b.HillSphereM);
                h = D(h, b.InverseRotThresholdAltitudeM);
                h = D(h, b.SpaceAltitudeThresholdM);
                foreach (double w in b.TimeWarpAltitudeLimits) h = D(h, w);
                if (b.Orbit != null)
                {
                    h = D(h, b.Orbit.SemiMajorAxisM);
                    h = D(h, b.Orbit.Eccentricity);
                    h = D(h, b.Orbit.InclinationDeg);
                    h = D(h, b.Orbit.PeriodS);
                }
                if (b.Atmosphere != null)
                {
                    h = D(h, b.Atmosphere.DepthM);
                    foreach (var k in b.Atmosphere.PressureCurve)
                    {
                        h = D(h, k.Value);
                        h = D(h, k.OutTangent);
                    }
                    var t = b.Atmosphere.TemperatureOffsets;
                    if (t != null)
                        foreach (var curve in new[] { t.LatitudeBias, t.LatitudeSunMult, t.AxialSunBias, t.AxialSunMult, t.AltitudeSunMult, t.EccentricityBias })
                            foreach (var k in curve)
                            {
                                h = D(h, k.Time);
                                h = D(h, k.Value);
                                h = D(h, k.OutTangent);
                            }
                }
                var sky = b.Appearance?.Atmosphere;
                if (sky != null)
                {
                    h = D(h, sky.WaveLengthR);
                    h = D(h, sky.WaveLengthG);
                    h = D(h, sky.WaveLengthB);
                    h = D(h, sky.ScaleToApply);
                }
                if (b.Appearance?.Surface != null) h = D(h, b.Appearance.Surface.MaxHeightM);
                var ring = b.Appearance?.Ring;
                if (ring != null) // the mapped edges and the stored look; the radial profile is cosmetic and left out
                {
                    h = D(h, ring.InnerRadiusM);
                    h = D(h, ring.OuterRadiusM);
                    h = D(h, ring.Opacity);
                    h = AddressHash.Combine(h, (ulong)ring.Style);
                    h = AddressHash.Combine(h, ring.Seed);
                }
                if (b.Star != null) h = D(h, b.Star.FluxAtReferenceWm2);
            }
            foreach (var issue in m.Issues) h = Str(h, issue.ToString());
            return h;
        }

        private static ulong Body(ulong h, BodyData b)
        {
            h = Str(h, b.Id.ToString());
            h = Str(h, b.DisplayName);
            h = AddressHash.Combine(h, (ulong)b.Kind);
            h = D(h, b.MassKg);
            h = D(h, b.RadiusM);
            h = D(h, b.Albedo);
            h = D(h, b.EquilibriumTempK);
            h = D(h, b.RotationPeriodS);
            h = D(h, b.AxialTiltRad);
            h = AddressHash.Combine(h, b.TidallyLocked ? 1UL : 0UL);
            h = Orbit(h, b.Orbit);
            if (b.Atmosphere != null)
            {
                h = D(h, b.Atmosphere.SurfacePressureKPa);
                h = D(h, b.Atmosphere.SurfaceTemperatureK);
                h = D(h, b.Atmosphere.ScaleHeightM);
                h = AddressHash.Combine(h, b.Atmosphere.HasOxygen ? 1UL : 0UL);
            }
            if (b.Rings != null)
            {
                h = D(h, b.Rings.InnerRadiusM);
                h = D(h, b.Rings.OuterRadiusM);
                h = AddressHash.Combine(h, b.Rings.ColorSeed);
            }
            foreach (var m in b.Moons) h = Body(h, m);
            return h;
        }

        private static ulong Star(ulong h, StarPhysics p)
        {
            h = AddressHash.Combine(h, (ulong)p.Kind);
            h = D(h, p.MassSolar);
            h = D(h, p.RadiusSolar);
            h = D(h, p.LuminositySolar);
            return D(h, p.TemperatureK);
        }

        private static ulong Orbit(ulong h, OrbitData o)
        {
            h = D(h, o.SemiMajorAxisM);
            h = D(h, o.Eccentricity);
            h = D(h, o.InclinationRad);
            h = D(h, o.AscendingNodeRad);
            h = D(h, o.ArgPeriapsisRad);
            return D(h, o.MeanAnomalyAtEpochRad);
        }

        private static ulong D(ulong h, double v) => AddressHash.Combine(h, BitConverter.DoubleToInt64Bits(v));

        private static ulong Str(ulong h, string s)
        {
            foreach (char c in s) h = AddressHash.Combine(h, (ulong)c);
            return AddressHash.Combine(h, (ulong)s.Length);
        }
    }
}
