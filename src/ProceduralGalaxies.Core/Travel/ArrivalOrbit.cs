using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;

namespace ProceduralGalaxies.Core.Travel
{
    /// <summary>
    /// An orbit as the values of a KSP <c>VESSEL/ORBIT</c> node (<c>SMA ECC INC LPE LAN MNA EPH</c>), in KSP's units and
    /// conventions: semi-major axis in metres (negative for a hyperbola), inclination, argument of periapsis (<c>LPE</c>) and
    /// longitude of the ascending node in degrees, the mean anomaly at epoch in radians (for a hyperbola the unbounded
    /// hyperbolic mean anomaly e·sinh H − H, negative before periapsis), the epoch in seconds of universal time.
    /// <para>Stock loads the node through <c>new Orbit(INC, ECC, SMA, LAN, LPE, MNA, EPH, Bodies[REF])</c>
    /// (<c>Assembly-CSharp:OrbitSnapshot.cs:352-364</c>), the same values <c>BodyReskinner.ApplyOrbit</c> passes to
    /// <c>Orbit.SetOrbit</c> for generated bodies (<see cref="Ksp.KspOrbitSpec"/>). The angles are those of Core's
    /// <see cref="KeplerElements"/> frame (right-handed, +z north, Ω from +x), which P5 step 6 checked against KSP's orbit
    /// frame for 34 bodies: no <c>.xzy</c> swizzle and no rotation are involved.</para>
    /// <para>Canonical form: INC in [0, 180], LAN and LPE in [0, 360), MNA in [−π, π] for an ellipse. A parabola (e = 1) has no
    /// KSP form and is refused.</para>
    /// <para>M1-VERIFY: probe P0.1 (docs/p4-plan.md step 0) loads a hyperbolic ORBIT node written from these values and
    /// compares KSP's positions with <see cref="KeplerElements.StateAt"/>; KSP's hyperbolic mean anomaly is taken to be
    /// M = n·(t − tp) with n = √(μ/|a|³), as Core's.</para>
    /// </summary>
    public readonly struct KspOrbitValues : IEquatable<KspOrbitValues>
    {
        public const string KeySma = "SMA";
        public const string KeyEcc = "ECC";
        public const string KeyInc = "INC";
        public const string KeyLpe = "LPE";
        public const string KeyLan = "LAN";
        public const string KeyMna = "MNA";
        public const string KeyEph = "EPH";
        public const string KeyRef = "REF";

        private const double RadToDeg = 180.0 / Math.PI;
        private const double DegToRad = Math.PI / 180.0;

        public KspOrbitValues(double semiMajorAxisM, double eccentricity, double inclinationDeg, double argPeriapsisDeg,
            double ascendingNodeDeg, double meanAnomalyAtEpochRad, double epochS)
        {
            SemiMajorAxisM = semiMajorAxisM;
            Eccentricity = eccentricity;
            InclinationDeg = inclinationDeg;
            ArgPeriapsisDeg = argPeriapsisDeg;
            AscendingNodeDeg = ascendingNodeDeg;
            MeanAnomalyAtEpochRad = meanAnomalyAtEpochRad;
            EpochS = epochS;
        }

        /// <summary><c>SMA</c> (m): positive for an ellipse, negative for a hyperbola.</summary>
        public double SemiMajorAxisM { get; }

        /// <summary><c>ECC</c>.</summary>
        public double Eccentricity { get; }

        /// <summary><c>INC</c> (degrees).</summary>
        public double InclinationDeg { get; }

        /// <summary><c>LPE</c>, the argument of periapsis (degrees).</summary>
        public double ArgPeriapsisDeg { get; }

        /// <summary><c>LAN</c> (degrees).</summary>
        public double AscendingNodeDeg { get; }

        /// <summary><c>MNA</c>, the mean anomaly at <see cref="EpochS"/> (radians).</summary>
        public double MeanAnomalyAtEpochRad { get; }

        /// <summary><c>EPH</c> (s of universal time).</summary>
        public double EpochS { get; }

        public bool IsHyperbolic => Eccentricity > 1;

        /// <summary>Periapsis radius SMA·(1 − ECC) (m), as KSP computes it.</summary>
        public double PeriapsisM => SemiMajorAxisM * (1 - Eccentricity);

        /// <summary>
        /// The KSP values of <paramref name="elements"/>, in canonical form: an inclination outside [0, π] is folded back by
        /// turning Ω and ω half a turn (the same orbit), angles are wrapped, and an elliptic mean anomaly is wrapped into
        /// [−π, π]. Throws for a parabola (e = 1), which KSP cannot store.
        /// </summary>
        public static KspOrbitValues FromElements(KeplerElements elements)
        {
            double e = elements.Eccentricity;
            if (e == 1.0) throw new ArgumentOutOfRangeException(nameof(elements), "KSP cannot store a parabolic orbit (e = 1).");
            double sma = elements.PeriapsisRadius / (1.0 - e);

            // Rz(Ω)·Rx(−i)·Rz(ω) = Rz(Ω + π)·Rx(i)·Rz(ω + π): fold i into [0, π] without changing the orbit.
            double i = Math.IEEERemainder(elements.Inclination, 2 * Math.PI);
            double lan = elements.LongitudeOfAscendingNode, argPe = elements.ArgumentOfPeriapsis;
            if (i < 0)
            {
                i = -i;
                lan += Math.PI;
                argPe += Math.PI;
            }
            double incDeg = Math.Min(180.0, i * RadToDeg);
            if (incDeg == 0) incDeg = 0.0; // no "-0" in the save
            double m = elements.MeanAnomalyAtEpoch;
            if (e < 1.0) m = OrbitMath.WrapPi(m);
            return new KspOrbitValues(sma, e, incDeg, Wrap360(argPe * RadToDeg), Wrap360(lan * RadToDeg), m, elements.Epoch);
        }

        /// <summary>Core elements about a body with gravitational parameter <paramref name="mu"/> (the reference body's).</summary>
        public KeplerElements ToElements(double mu) =>
            KeplerElements.FromSemiMajorAxis(SemiMajorAxisM, Eccentricity, InclinationDeg * DegToRad, AscendingNodeDeg * DegToRad,
                ArgPeriapsisDeg * DegToRad, MeanAnomalyAtEpochRad, EpochS, mu);

        /// <summary>
        /// The ORBIT node's values in stock's order (<c>SMA ECC INC LPE LAN MNA EPH REF</c>), as invariant text that
        /// round-trips every double ("G17"). <paramref name="refIndex"/> is the reference body's index in
        /// <c>FlightGlobals.Bodies</c>. The plugin copies them with <c>node.SetValue(key, value, true)</c>.
        /// </summary>
        public IReadOnlyList<KeyValuePair<string, string>> ToValues(int refIndex)
        {
            if (refIndex < 0) throw new ArgumentOutOfRangeException(nameof(refIndex));
            return new[]
            {
                Kv(KeySma, Text(SemiMajorAxisM)),
                Kv(KeyEcc, Text(Eccentricity)),
                Kv(KeyInc, Text(InclinationDeg)),
                Kv(KeyLpe, Text(ArgPeriapsisDeg)),
                Kv(KeyLan, Text(AscendingNodeDeg)),
                Kv(KeyMna, Text(MeanAnomalyAtEpochRad)),
                Kv(KeyEph, Text(EpochS)),
                Kv(KeyRef, refIndex.ToString(CultureInfo.InvariantCulture)),
            };
        }

        /// <summary>
        /// Reads an ORBIT node's values (as <see cref="ToValues"/> or stock writes them). Other keys (<c>PG_BODY</c>, …) are
        /// ignored; a missing or unparsable value, a duplicate key, e = 1, a negative eccentricity or a semi-major axis whose
        /// sign does not match the eccentricity fails with a reason.
        /// </summary>
        public static bool TryFromValues(IEnumerable<KeyValuePair<string, string>> values, out KspOrbitValues orbit, out int refIndex,
            out string error)
        {
            orbit = default;
            refIndex = -1;
            if (values == null)
            {
                error = "No values.";
                return false;
            }
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> kv in values)
            {
                if (map.ContainsKey(kv.Key))
                {
                    error = "Duplicate key " + kv.Key + ".";
                    return false;
                }
                map[kv.Key] = kv.Value;
            }
            var d = new double[7];
            string[] keys = { KeySma, KeyEcc, KeyInc, KeyLpe, KeyLan, KeyMna, KeyEph };
            for (int k = 0; k < keys.Length; k++)
                if (!map.TryGetValue(keys[k], out string? s) || !double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d[k]) ||
                    double.IsNaN(d[k]) || double.IsInfinity(d[k]))
                {
                    error = "Missing or bad " + keys[k] + ".";
                    return false;
                }
            if (!map.TryGetValue(KeyRef, out string? r) || !int.TryParse(r, NumberStyles.None, CultureInfo.InvariantCulture, out refIndex))
            {
                refIndex = -1;
                error = "Missing or bad " + KeyRef + ".";
                return false;
            }
            double sma = d[0], e = d[1];
            if (!(e >= 0) || e == 1.0 || !(sma * (1 - e) > 0))
            {
                error = "SMA " + Text(sma) + " and ECC " + Text(e) + " do not describe an ellipse or a hyperbola.";
                return false;
            }
            orbit = new KspOrbitValues(sma, e, d[2], d[3], d[4], d[5], d[6]);
            error = "";
            return true;
        }

        private static double Wrap360(double deg)
        {
            double w = deg % 360.0; // exact (IEEE fmod), |w| < 360, sign of deg
            if (w < 0) w += 360.0;
            return w >= 360.0 || w == 0 ? 0.0 : w; // also turns -0 into 0
        }

        private static string Text(double v) => v.ToString("G17", CultureInfo.InvariantCulture);

        private static KeyValuePair<string, string> Kv(string k, string v) => new KeyValuePair<string, string>(k, v);

        public bool Equals(KspOrbitValues o) =>
            SemiMajorAxisM.Equals(o.SemiMajorAxisM) && Eccentricity.Equals(o.Eccentricity) && InclinationDeg.Equals(o.InclinationDeg) &&
            ArgPeriapsisDeg.Equals(o.ArgPeriapsisDeg) && AscendingNodeDeg.Equals(o.AscendingNodeDeg) &&
            MeanAnomalyAtEpochRad.Equals(o.MeanAnomalyAtEpochRad) && EpochS.Equals(o.EpochS);

        public override bool Equals(object? obj) => obj is KspOrbitValues o && Equals(o);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = SemiMajorAxisM.GetHashCode();
                h = h * 397 ^ Eccentricity.GetHashCode();
                h = h * 397 ^ InclinationDeg.GetHashCode();
                h = h * 397 ^ ArgPeriapsisDeg.GetHashCode();
                h = h * 397 ^ AscendingNodeDeg.GetHashCode();
                h = h * 397 ^ MeanAnomalyAtEpochRad.GetHashCode();
                return h * 397 ^ EpochS.GetHashCode();
            }
        }

        public override string ToString() => string.Format(CultureInfo.InvariantCulture,
            "SMA={0:R} ECC={1:R} INC={2:R} LPE={3:R} LAN={4:R} MNA={5:R} EPH={6:R}",
            SemiMajorAxisM, Eccentricity, InclinationDeg, ArgPeriapsisDeg, AscendingNodeDeg, MeanAnomalyAtEpochRad, EpochS);
    }

    /// <summary>
    /// The traveller's arrival orbit as the plugin writes it into the vessel's <c>ORBIT</c> node (docs/p4-plan.md decision
    /// D5): the <see cref="ArrivalPlan.Elements"/> as <see cref="KspOrbitValues"/>, epoched at the arrival UT, plus which star
    /// <c>REF</c> must name.
    /// <para><b>For the plugin (step 2, insertion):</b></para>
    /// <list type="number">
    /// <item><c>REF</c> = the index in <c>FlightGlobals.Bodies</c> of the star <see cref="Reference"/> names: 0 for Kerbol
    /// (<see cref="ArrivalReference.HomeStar"/>), <c>PGSlot00</c>'s <c>flightGlobalsIndex</c> for
    /// <see cref="ArrivalReference.ProxyStar"/>. Write the values with <see cref="KspOrbitValues.ToValues"/>.</item>
    /// <item>Stamp with <c>VbidStamping.Stamp(orbit, REF, label)</c>. For the ProxyStar the stamp (<c>PG_BODY</c>) must equal
    /// <see cref="ReferenceBody"/>, i.e. the pool shows the destination; otherwise do not insert.</item>
    /// <item><c>sit</c> = <see cref="SituationName"/>, <c>landed</c> and <c>splashed</c> False, <c>landedAt</c> empty.</item>
    /// </list>
    /// </summary>
    public sealed class ArrivalOrbit
    {
        private ArrivalOrbit(KspOrbitValues values, ArrivalReference reference, Vbid referenceBody)
        {
            Values = values;
            Reference = reference;
            ReferenceBody = referenceBody;
        }

        public KspOrbitValues Values { get; }

        /// <summary>Which star <c>REF</c> names.</summary>
        public ArrivalReference Reference { get; }

        /// <summary>The destination star: <c>PG_BODY</c> for the ProxyStar; the home id for Kerbol (stamped <c>stock/Sun</c>).</summary>
        public Vbid ReferenceBody { get; }

        /// <summary>
        /// The vessel's <c>sit</c> value: <c>ESCAPING</c> on a hyperbola (every arrival), <c>ORBITING</c> on an ellipse.
        /// M1-VERIFY: probe P0.4 checks whether stock corrects the situation on load.
        /// </summary>
        public string SituationName => Values.IsHyperbolic ? "ESCAPING" : "ORBITING";

        /// <summary>From explicit elements (epoched where they should be) and the reference star.</summary>
        public static ArrivalOrbit FromElements(KeplerElements elements, ArrivalReference reference, Vbid referenceBody) =>
            new ArrivalOrbit(KspOrbitValues.FromElements(elements), reference,
                referenceBody ?? throw new ArgumentNullException(nameof(referenceBody)));

        /// <summary>The ORBIT values of <paramref name="plan"/> for the trip <paramref name="route"/> (which must not be refused).</summary>
        public static ArrivalOrbit FromPlan(ArrivalPlan plan, TripRoute route)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            if (route == null) throw new ArgumentNullException(nameof(route));
            if (route.IsRefused) throw new ArgumentException("The trip is refused: " + route.RefusalReason, nameof(route));
            return FromElements(plan.Elements, route.ArrivalReference, route.Destination);
        }
    }
}
