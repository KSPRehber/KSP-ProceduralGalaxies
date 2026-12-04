using System;
using ProceduralGalaxies.Core.Orbits;

namespace ProceduralGalaxies.Core.Travel
{
    /// <summary>
    /// The pre-aimed arrival hyperbola (research 09 §6 step 3, §7): the traveller is re-inserted at the entry radius
    /// inside the target star's SOI on a hyperbola whose periapsis and excess velocity are chosen, so stock KSP never
    /// has to predict across interstellar range. Frame: the Core orbit frame of <see cref="KeplerElements"/> centred on
    /// the target star (right-handed, +z north). The plugin writes the arrival as orbital elements
    /// (<see cref="ArrivalOrbit"/>, decision D5), whose angles need no conversion; state vectors would need <c>.xzy</c> and
    /// the frame's rotation (<c>Planetarium.Zup</c>).
    /// </summary>
    public sealed class ArrivalPlan
    {
        internal ArrivalPlan(StateVector entry, double entryUt, KeplerElements elements, Double3 incomingDirection, Double3 planeNormal,
            double periapsisRadiusM, double excessSpeedMps, double timeToPeriapsisS, double captureDeltaVMps)
        {
            Entry = entry;
            EntryUt = entryUt;
            Elements = elements;
            IncomingDirection = incomingDirection;
            PlaneNormal = planeNormal;
            PeriapsisRadiusM = periapsisRadiusM;
            ExcessSpeedMps = excessSpeedMps;
            TimeToPeriapsisS = timeToPeriapsisS;
            CaptureDeltaVMps = captureDeltaVMps;
        }

        /// <summary>
        /// State relative to the target star at <see cref="EntryUt"/> (Core frame). Stored in the traveller record; the
        /// plugin inserts the vessel from <see cref="Elements"/> through <see cref="ArrivalOrbit"/>.
        /// </summary>
        public StateVector Entry { get; }

        /// <summary>UT of the entry state (= the trip's arrival UT). The orbit is epoched here: this is the re-epoch.</summary>
        public double EntryUt { get; }

        /// <summary>Osculating elements of <see cref="Entry"/> at <see cref="EntryUt"/>.</summary>
        public KeplerElements Elements { get; }

        /// <summary>Unit direction of the incoming asymptote (direction of motion far from the star) = the travel direction.</summary>
        public Double3 IncomingDirection { get; }

        /// <summary>Unit angular-momentum direction of the hyperbola.</summary>
        public Double3 PlaneNormal { get; }

        public double EntryRadiusM => Entry.Position.Length;
        public double PeriapsisRadiusM { get; }
        public double ExcessSpeedMps { get; }

        /// <summary>Coast time from entry to periapsis (s).</summary>
        public double TimeToPeriapsisS { get; }

        public double PeriapsisUt => EntryUt + TimeToPeriapsisS;

        /// <summary>Burn at periapsis to circularize there (m/s): √(v∞² + 2μ/q) − √(μ/q). Informative physics, not a cost.</summary>
        public double CaptureDeltaVMps { get; }
    }

    public static class ArrivalAiming
    {
        /// <summary>
        /// Builds the entry state of the hyperbola with excess speed v∞, periapsis radius q and incoming asymptote
        /// direction û, at radius R before periapsis. The orbit plane contains û and is the one closest to the
        /// reference plane of <paramref name="planeNormalHint"/> (default +z, so the arrival is as equatorial and
        /// prograde as the travel direction allows).
        /// <para>Math: e = 1 + q·v∞²/μ, p = q(1 + e). In the plane, with ŝ = Ŵ × û, the perifocal axes are
        /// P̂ = û/e − (√(e²−1)/e)·ŝ and Q̂ = (√(e²−1)/e)·û + ŝ/e (the incoming asymptote is at ν = −arccos(−1/e)).
        /// The inbound true anomaly at R is ν = −arccos((p/R − 1)/e); then r = R(cos ν P̂ + sin ν Q̂) and
        /// v = √(μ/p)(−sin ν P̂ + (e + cos ν) Q̂).</para>
        /// </summary>
        public static ArrivalPlan Aim(double mu, double excessSpeedMps, Double3 incomingDirection, double periapsisRadiusM, double entryRadiusM,
            double entryUt, Double3? planeNormalHint = null)
        {
            if (!(mu > 0) || double.IsInfinity(mu)) throw new ArgumentOutOfRangeException(nameof(mu));
            if (!(excessSpeedMps > 0) || double.IsInfinity(excessSpeedMps)) throw new ArgumentOutOfRangeException(nameof(excessSpeedMps));
            if (!(periapsisRadiusM > 0) || double.IsInfinity(periapsisRadiusM)) throw new ArgumentOutOfRangeException(nameof(periapsisRadiusM));
            if (!(entryRadiusM > periapsisRadiusM) || double.IsInfinity(entryRadiusM))
                throw new ArgumentOutOfRangeException(nameof(entryRadiusM), "Entry radius must be finite and above the periapsis.");
            if (double.IsNaN(entryUt) || double.IsInfinity(entryUt)) throw new ArgumentOutOfRangeException(nameof(entryUt));
            Double3 u = incomingDirection.Normalized();
            if (!(u.Length > 0.5) || double.IsNaN(u.X) || double.IsNaN(u.Y) || double.IsNaN(u.Z))
                throw new ArgumentOutOfRangeException(nameof(incomingDirection), "Direction must be non-zero and finite.");

            Double3 w = PlaneNormal(u, planeNormalHint ?? Double3.UnitZ);
            Double3 s = Double3.Cross(w, u);

            double q = periapsisRadiusM, r = entryRadiusM;
            double k = q * excessSpeedMps * excessSpeedMps / mu;        // e − 1
            double e = 1.0 + k;
            double c = 1.0 / e;
            double sn = Math.Sqrt(k * (e + 1.0)) / e;                   // √(e² − 1)/e without cancellation
            Double3 pHat = c * u - sn * s;
            Double3 qHat = sn * u + c * s;

            double p = q * (1.0 + e);
            // e·cos ν = p/R − 1 = (q(1 + e) − R)/R
            double cosNu = Math.Max(-1.0, Math.Min(1.0, (q * (1.0 + e) - r) / (r * e)));
            double sinNu = -Math.Sqrt(Math.Max(0.0, (1.0 - cosNu) * (1.0 + cosNu))); // inbound: ν < 0

            Double3 pos = r * (cosNu * pHat + sinNu * qHat);
            double vScale = Math.Sqrt(mu / p);
            Double3 vel = vScale * (-sinNu * pHat + (e + cosNu) * qHat);
            var entry = new StateVector(pos, vel);

            KeplerElements el = KeplerElements.FromState(entry, mu, entryUt);
            double ttp = OrbitTiming.TimeToPeriapsis(el, entryUt);
            double vp = Math.Sqrt(excessSpeedMps * excessSpeedMps + 2.0 * mu / q);
            double capture = vp - Math.Sqrt(mu / q);
            return new ArrivalPlan(entry, entryUt, el, u, w, q, excessSpeedMps, ttp, capture);
        }

        /// <summary>Unit normal ⊥ <paramref name="u"/> closest to <paramref name="hint"/>; falls back to +x, then +y, when parallel.</summary>
        internal static Double3 PlaneNormal(Double3 u, Double3 hint)
        {
            Double3[] candidates = { hint.Normalized(), Double3.UnitX, Double3.UnitY };
            foreach (Double3 h in candidates)
            {
                Double3 w0 = h - Double3.Dot(h, u) * u;
                double l = w0.Length;
                if (l > 1e-6) return w0 / l;
            }
            throw new InvalidOperationException("No plane normal found."); // unreachable for a unit u
        }
    }
}
