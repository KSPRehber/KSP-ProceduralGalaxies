using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Persistence
{
    /// <summary>
    /// Saves a <see cref="KspBodySpec"/> into a <c>BODY</c> ConfigNode and reads it back bit-exactly: every double is
    /// written as its IEEE bit pattern (<see cref="DoubleCodec.ToBits"/>) with the readable value as a comment.
    /// Materialized values are stored, not regenerated (research 00 §4), so a generator change cannot move a body
    /// under a parked vessel.
    /// <para>KspBodySpec's constructor is internal to Core; it is reached by reflection here. If the signature changes,
    /// <see cref="Load"/> fails loudly and the caller falls back to regeneration.</para>
    /// </summary>
    public static class BodySpecCodec
    {
        public const string NodeName = "BODY";

        // ------------------------------------------------------------------ save

        public static ConfigNode Save(KspBodySpec s)
        {
            var n = new ConfigNode(NodeName);
            n.AddValue("id", s.Id.ToString());
            if (s.Parent != null) n.AddValue("parent", s.Parent.ToString());
            n.AddValue("role", s.Role.ToString());
            n.AddValue("displayName", SafeText(s.DisplayName));
            if (s.BodyKind.HasValue) n.AddValue("bodyKind", s.BodyKind.Value.ToString());
            n.AddValue("hasSolidSurface", s.HasSolidSurface);
            D(n, "radius", s.RadiusM);
            D(n, "gravParameter", s.GravParameter);
            D(n, "rotationPeriod", s.RotationPeriodS);
            n.AddValue("tidallyLocked", s.TidallyLocked);
            D(n, "axialTilt", s.AxialTiltDeg);
            D(n, "sphereOfInfluence", s.SphereOfInfluenceM);
            D(n, "hillSphere", s.HillSphereM);
            n.AddValue("timeWarpAltitudeLimits", JoinBits(s.TimeWarpAltitudeLimits));
            D(n, "inverseRotThresholdAltitude", s.InverseRotThresholdAltitudeM);
            D(n, "flyingAltitudeThreshold", s.FlyingAltitudeThresholdM);
            D(n, "spaceAltitudeThreshold", s.SpaceAltitudeThresholdM);

            if (s.Orbit != null)
            {
                ConfigNode o = n.AddNode("BODY_ORBIT");
                D(o, "sma", s.Orbit.SemiMajorAxisM);
                D(o, "ecc", s.Orbit.Eccentricity);
                D(o, "inc", s.Orbit.InclinationDeg);
                D(o, "lan", s.Orbit.AscendingNodeDeg);
                D(o, "argPe", s.Orbit.ArgPeriapsisDeg);
                D(o, "meanAnomalyAtEpoch", s.Orbit.MeanAnomalyAtEpochRad);
                D(o, "period", s.Orbit.PeriodS);
            }

            if (s.Atmosphere != null)
            {
                KspAtmosphereSpec a = s.Atmosphere;
                ConfigNode an = n.AddNode("ATMOSPHERE");
                D(an, "depth", a.DepthM);
                D(an, "pressureSeaLevel", a.PressureSeaLevelKPa);
                D(an, "temperatureSeaLevel", a.TemperatureSeaLevelK);
                D(an, "molarMass", a.MolarMass);
                D(an, "adiabaticIndex", a.AdiabaticIndex);
                an.AddValue("containsOxygen", a.ContainsOxygen);
                foreach (CurveKey k in a.PressureCurve) an.AddValue("pressureKey", JoinBits(k.Time, k.Value, k.InTangent, k.OutTangent));
                foreach (CurveKey k in a.TemperatureCurve) an.AddValue("temperatureKey", JoinBits(k.Time, k.Value, k.InTangent, k.OutTangent));
            }

            if (s.Star != null)
            {
                ConfigNode sn = n.AddNode("STAR");
                D(sn, "temperature", s.Star.TemperatureK);
                D(sn, "luminosity", s.Star.LuminosityW);
                D(sn, "fluxAtReference", s.Star.FluxAtReferenceWm2);
                sn.AddValue("kind", s.Star.Kind.ToString());
            }

            if (s.Surface != null)
            {
                ConfigNode fn = n.AddNode("SURFACE");
                fn.AddValue("style", s.Surface.Style.ToString());
                D(fn, "albedo", s.Surface.Albedo);
                D(fn, "temperature", s.Surface.TemperatureK);
                fn.AddValue("hasOxygen", s.Surface.HasOxygen);
                fn.AddValue("hasAir", s.Surface.HasAir);
            }
            return n;
        }

        // ------------------------------------------------------------------ load

        /// <summary>Rebuilds a spec from a <c>BODY</c> node. Returns null and sets <paramref name="error"/> on any problem.</summary>
        public static KspBodySpec Load(ConfigNode n, out string error)
        {
            error = null;
            try
            {
                if (!Vbid.TryParse(n.GetValue("id"), out Vbid id)) return Fail("bad id '" + n.GetValue("id") + "'", out error);
                Vbid parent = null;
                string parentText = n.GetValue("parent");
                if (parentText != null && !Vbid.TryParse(parentText, out parent)) return Fail("bad parent '" + parentText + "'", out error);
                if (!TryEnum(n.GetValue("role"), out KspBodyRole role)) return Fail("bad role", out error);
                BodyKind? kind = null;
                string kindText = n.GetValue("bodyKind");
                if (kindText != null)
                {
                    if (!TryEnum(kindText, out BodyKind k)) return Fail("bad bodyKind '" + kindText + "'", out error);
                    kind = k;
                }

                var r = new Reader(n);
                bool solid = r.Bool("hasSolidSurface");
                double radius = r.D("radius"), gm = r.D("gravParameter"), rot = r.D("rotationPeriod");
                bool locked = r.Bool("tidallyLocked");
                double tilt = r.D("axialTilt"), soi = r.D("sphereOfInfluence"), hill = r.D("hillSphere");
                double[] warp = r.Doubles("timeWarpAltitudeLimits");
                double invRot = r.D("inverseRotThresholdAltitude"), flying = r.D("flyingAltitudeThreshold"), space = r.D("spaceAltitudeThreshold");

                KspOrbitSpec orbit = null;
                ConfigNode on = n.GetNode("BODY_ORBIT");
                if (on != null)
                {
                    var o = new Reader(on);
                    orbit = new KspOrbitSpec(o.D("sma"), o.D("ecc"), o.D("inc"), o.D("lan"), o.D("argPe"), o.D("meanAnomalyAtEpoch"), o.D("period"));
                    r.Merge(o);
                }

                KspAtmosphereSpec atmo = null;
                ConfigNode an = n.GetNode("ATMOSPHERE");
                if (an != null)
                {
                    var a = new Reader(an);
                    atmo = new KspAtmosphereSpec(a.D("depth"), a.D("pressureSeaLevel"), a.D("temperatureSeaLevel"), a.D("molarMass"),
                        a.D("adiabaticIndex"), a.Bool("containsOxygen"), a.Curve("pressureKey"), a.Curve("temperatureKey"));
                    r.Merge(a);
                }

                KspStarSpec star = null;
                ConfigNode sn = n.GetNode("STAR");
                if (sn != null)
                {
                    var st = new Reader(sn);
                    if (!TryEnum(sn.GetValue("kind"), out StarKind starKind)) return Fail("bad star kind", out error);
                    star = new KspStarSpec(st.D("temperature"), st.D("luminosity"), st.D("fluxAtReference"), starKind);
                    r.Merge(st);
                }

                // Optional: saves from before terrain generation have no SURFACE node and keep their template terrain.
                KspSurfaceSpec surface = null;
                ConfigNode fn = n.GetNode("SURFACE");
                if (fn != null)
                {
                    var f = new Reader(fn);
                    if (!TryEnum(fn.GetValue("style"), out ProceduralGalaxies.Core.Terrain.TerrainStyle style)) return Fail("bad surface style", out error);
                    surface = new KspSurfaceSpec(style, f.D("albedo"), f.D("temperature"), f.Bool("hasOxygen"), f.Bool("hasAir"));
                    r.Merge(f);
                }

                if (r.Error != null) return Fail(r.Error, out error);

                return new KspBodySpec(id, parent, role, n.GetValue("displayName") ?? id.ToString(), kind, solid, radius, gm, rot,
                    locked, tilt, orbit, soi, hill, atmo, warp, invRot, flying, space, star, surface);
            }
            catch (Exception e)
            {
                error = e.GetType().Name + ": " + e.Message;
                return null;
            }
        }

        /// <summary>True when two specs encode to the same node text (bit-exact for every stored double).</summary>
        public static bool SameBits(KspBodySpec a, KspBodySpec b) =>
            a != null && b != null && Save(a).ToString() == Save(b).ToString();

        // ------------------------------------------------------------------ helpers

        private static KspBodySpec Fail(string message, out string error)
        {
            error = message;
            return null;
        }

        private static void D(ConfigNode n, string key, double value) =>
            n.AddValue(key, DoubleCodec.ToBits(value), DoubleCodec.ToReadable(value));

        private static string JoinBits(params double[] values)
        {
            var parts = new string[values.Length];
            for (int i = 0; i < values.Length; i++) parts[i] = DoubleCodec.ToBits(values[i]);
            return string.Join(",", parts);
        }

        private static bool TryEnum<T>(string text, out T value) where T : struct
        {
            value = default(T);
            if (string.IsNullOrEmpty(text) || !Enum.IsDefined(typeof(T), text)) return false;
            value = (T)Enum.Parse(typeof(T), text);
            return true;
        }

        /// <summary>ConfigNode values cannot hold braces, newlines or "//" (comment start).</summary>
        internal static string SafeText(string text)
        {
            if (string.IsNullOrEmpty(text)) return "?";
            string s = text.Replace("{", "(").Replace("}", ")").Replace("\r", " ").Replace("\n", " ");
            while (s.Contains("//")) s = s.Replace("//", "/");
            return s.Trim();
        }

        private sealed class Reader
        {
            private readonly ConfigNode node;

            public Reader(ConfigNode node) => this.node = node;

            public string Error { get; private set; }

            public void Merge(Reader other)
            {
                if (Error == null) Error = other.Error;
            }

            public double D(string key)
            {
                if (DoubleCodec.TryParse(node.GetValue(key), out double v)) return v;
                Error = Error ?? "missing or bad value '" + key + "' in " + node.name;
                return double.NaN;
            }

            public bool Bool(string key)
            {
                string text = node.GetValue(key);
                if (text != null && bool.TryParse(text, out bool b)) return b;
                Error = Error ?? "missing or bad bool '" + key + "' in " + node.name;
                return false;
            }

            public double[] Doubles(string key)
            {
                string text = node.GetValue(key);
                if (text == null)
                {
                    Error = Error ?? "missing '" + key + "'";
                    return new double[0];
                }
                string[] parts = text.Split(',');
                var values = new double[parts.Length];
                for (int i = 0; i < parts.Length; i++)
                    if (!DoubleCodec.TryParse(parts[i], out values[i])) Error = Error ?? "bad number in '" + key + "'";
                return values;
            }

            public IReadOnlyList<CurveKey> Curve(string key)
            {
                var keys = new List<CurveKey>();
                foreach (string text in node.GetValues(key))
                {
                    string[] p = text.Split(',');
                    if (p.Length != 4 || !DoubleCodec.TryParse(p[0], out double t) || !DoubleCodec.TryParse(p[1], out double v) ||
                        !DoubleCodec.TryParse(p[2], out double i) || !DoubleCodec.TryParse(p[3], out double o))
                    {
                        Error = Error ?? "bad curve key in '" + key + "': " + text;
                        continue;
                    }
                    keys.Add(new CurveKey(t, v, i, o));
                }
                return keys;
            }
        }

        internal static string Invariant(int value) => value.ToString(CultureInfo.InvariantCulture);
    }
}
