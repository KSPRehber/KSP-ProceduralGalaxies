using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;

namespace ProceduralGalaxies.Core.Travel
{
    /// <summary>
    /// Lifecycle of a data-only traveller. Departing → Cruising (cruise) or Jumping (jump) → Arriving → Arrived;
    /// any non-terminal phase may go to Aborted.
    /// </summary>
    public enum TravelPhase
    {
        /// <summary>Gate passed and the swap started; the vessel is being saved and parked. UT not advanced yet.</summary>
        Departing,
        /// <summary>Cruise: UT is being (or has been) advanced; the vessel exists only as this record.</summary>
        Cruising,
        /// <summary>Jump: as Cruising, with the jump's small UT advance.</summary>
        Jumping,
        /// <summary>The pool is re-skinned to the destination and the vessel is being re-injected at the entry state.</summary>
        Arriving,
        /// <summary>The vessel flies in the destination system. Terminal.</summary>
        Arrived,
        /// <summary>The trip was cancelled or the swap failed. Terminal.</summary>
        Aborted,
    }

    /// <summary>
    /// Serialisable, data-only state of a vessel between systems (research 09 §4 option B step 2). Immutable: phase
    /// changes return a new instance. The entry state is stored bit-exactly (docs/determinism.md rule 7), so
    /// re-injection never depends on re-planning. No KSP types: the plugin copies <see cref="ToValues"/> into a
    /// ConfigNode and back.
    /// </summary>
    public sealed class Traveller
    {
        public const int FormatVersion = 1;

        public Traveller(string vesselPid, Vbid origin, Vbid destination, TravelMode mode, TravelPhase phase, double departureUt, double arrivalUt,
            double distanceLy, StateVector entryState)
        {
            if (string.IsNullOrEmpty(vesselPid) || vesselPid.IndexOfAny(new[] { '\n', '\r', '=' }) >= 0 || vesselPid.Trim() != vesselPid)
                throw new ArgumentException("Vessel pid must be non-empty, single-line, untrimmed text without '='.", nameof(vesselPid));
            if (double.IsNaN(departureUt) || double.IsInfinity(departureUt)) throw new ArgumentOutOfRangeException(nameof(departureUt));
            if (!(arrivalUt >= departureUt) || double.IsInfinity(arrivalUt)) throw new ArgumentOutOfRangeException(nameof(arrivalUt));
            if (!IsValidTransitPhase(mode, phase)) throw new ArgumentException("Phase " + phase + " does not belong to a " + mode + ".", nameof(phase));
            VesselPid = vesselPid;
            Origin = origin ?? throw new ArgumentNullException(nameof(origin));
            Destination = destination ?? throw new ArgumentNullException(nameof(destination));
            Mode = mode;
            Phase = phase;
            DepartureUt = departureUt;
            ArrivalUt = arrivalUt;
            DistanceLy = distanceLy;
            EntryState = entryState;
        }

        /// <summary>A new traveller in <see cref="TravelPhase.Departing"/> from a valid plan.</summary>
        public static Traveller Start(string vesselPid, TripPlan plan)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            if (!plan.IsValid) throw new ArgumentException("The plan has blocking issues: " + string.Join(" ", plan.Issues), nameof(plan));
            return new Traveller(vesselPid, plan.Origin, plan.Destination.Id, plan.Mode, TravelPhase.Departing, plan.DepartureUt, plan.ArrivalUt,
                plan.DistanceLy, plan.Arrival!.Entry);
        }

        /// <summary>The vessel's persistent id as text (the plugin uses <c>Guid.ToString("N")</c>).</summary>
        public string VesselPid { get; }

        public Vbid Origin { get; }
        public Vbid Destination { get; }
        public TravelMode Mode { get; }
        public TravelPhase Phase { get; }
        public double DepartureUt { get; }
        public double ArrivalUt { get; }
        public double DistanceLy { get; }

        /// <summary>Arrival state relative to the destination star at <see cref="ArrivalUt"/> (Core orbit frame).</summary>
        public StateVector EntryState { get; }

        public double DurationS => ArrivalUt - DepartureUt;
        public bool IsTerminal => Phase == TravelPhase.Arrived || Phase == TravelPhase.Aborted;

        /// <summary>The in-transit phase for this traveller's mode.</summary>
        public TravelPhase TransitPhase => Mode == TravelMode.Cruise ? TravelPhase.Cruising : TravelPhase.Jumping;

        /// <summary>Fraction of the trip done at <paramref name="ut"/>, in [0, 1]; 1 for a zero-length trip once departed.</summary>
        public double Progress(double ut)
        {
            if (double.IsNaN(ut)) return 0;
            double d = DurationS;
            if (d <= 0) return ut >= DepartureUt ? 1 : 0;
            double f = (ut - DepartureUt) / d;
            return f < 0 ? 0 : f > 1 ? 1 : f;
        }

        public double ElapsedS(double ut) => Math.Max(0, Math.Min(ut, ArrivalUt) - DepartureUt);
        public double RemainingS(double ut) => Math.Max(0, ArrivalUt - Math.Max(ut, DepartureUt));

        public bool CanMoveTo(TravelPhase next)
        {
            if (IsTerminal) return false;
            if (next == TravelPhase.Aborted) return true;
            switch (Phase)
            {
                case TravelPhase.Departing: return next == TransitPhase;
                case TravelPhase.Cruising:
                case TravelPhase.Jumping: return next == TravelPhase.Arriving;
                case TravelPhase.Arriving: return next == TravelPhase.Arrived;
                default: return false;
            }
        }

        /// <summary>The same traveller in <paramref name="next"/>; throws if the transition is not allowed.</summary>
        public Traveller MoveTo(TravelPhase next)
        {
            if (!CanMoveTo(next)) throw new InvalidOperationException("Cannot move a traveller from " + Phase + " to " + next + ".");
            return new Traveller(VesselPid, Origin, Destination, Mode, next, DepartureUt, ArrivalUt, DistanceLy, EntryState);
        }

        private static bool IsValidTransitPhase(TravelMode mode, TravelPhase phase) =>
            !(mode == TravelMode.Cruise && phase == TravelPhase.Jumping) && !(mode == TravelMode.Jump && phase == TravelPhase.Cruising);

        // ------------------------------------------------------------------ serialisation

        /// <summary>Ordered key/value pairs for a ConfigNode (<c>node.AddValue(k, v)</c>). Doubles are bit patterns.</summary>
        public IReadOnlyList<KeyValuePair<string, string>> ToValues()
        {
            var inv = CultureInfo.InvariantCulture;
            return new[]
            {
                Kv("version", FormatVersion.ToString(inv)),
                Kv("vesselPid", VesselPid),
                Kv("origin", Origin.ToString()),
                Kv("destination", Destination.ToString()),
                Kv("mode", Mode.ToString()),
                Kv("phase", Phase.ToString()),
                Kv("departureUT", DoubleCodec.ToBits(DepartureUt)),
                Kv("arrivalUT", DoubleCodec.ToBits(ArrivalUt)),
                Kv("distanceLy", DoubleCodec.ToBits(DistanceLy)),
                Kv("entryPosition", Vec(EntryState.Position)),
                Kv("entryVelocity", Vec(EntryState.Velocity)),
            };
        }

        /// <summary>"key = value" lines, the body of a ConfigNode.</summary>
        public string ToConfigText()
        {
            var sb = new StringBuilder(512);
            foreach (KeyValuePair<string, string> kv in ToValues()) sb.Append(kv.Key).Append(" = ").Append(kv.Value).Append('\n');
            return sb.ToString();
        }

        /// <summary>Parses <see cref="ToConfigText"/> output; blank lines and <c>//</c> comments are ignored.</summary>
        public static bool TryFromConfigText(string? text, out Traveller? traveller, out string error)
        {
            traveller = null;
            if (text == null)
            {
                error = "No text.";
                return false;
            }
            var values = new List<KeyValuePair<string, string>>();
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal)) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0)
                {
                    error = "Malformed line: " + line;
                    return false;
                }
                values.Add(Kv(line.Substring(0, eq).Trim(), line.Substring(eq + 1).Trim()));
            }
            return TryFromValues(values, out traveller, out error);
        }

        public static Traveller FromConfigText(string text) =>
            TryFromConfigText(text, out Traveller? t, out string error) ? t! : throw new FormatException(error);

        /// <summary>Reads the pairs written by <see cref="ToValues"/>; unknown keys are ignored, duplicate keys rejected.</summary>
        public static bool TryFromValues(IEnumerable<KeyValuePair<string, string>> values, out Traveller? traveller, out string error)
        {
            traveller = null;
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

            if (!map.TryGetValue("version", out string? ver) || !int.TryParse(ver, NumberStyles.None, CultureInfo.InvariantCulture, out int version))
            {
                error = "Missing or bad version.";
                return false;
            }
            if (version < 1 || version > FormatVersion)
            {
                error = "Unsupported traveller version " + version + ".";
                return false;
            }
            if (!map.TryGetValue("vesselPid", out string? pid) || pid.Length == 0) return Fail("vesselPid", out error);
            if (!map.TryGetValue("origin", out string? o) || !Vbid.TryParse(o, out Vbid? origin)) return Fail("origin", out error);
            if (!map.TryGetValue("destination", out string? d) || !Vbid.TryParse(d, out Vbid? destination)) return Fail("destination", out error);
            if (!TryEnum(map, "mode", out TravelMode mode)) return Fail("mode", out error);
            if (!TryEnum(map, "phase", out TravelPhase phase)) return Fail("phase", out error);
            if (!TryDouble(map, "departureUT", out double dep)) return Fail("departureUT", out error);
            if (!TryDouble(map, "arrivalUT", out double arr)) return Fail("arrivalUT", out error);
            if (!TryDouble(map, "distanceLy", out double dist)) return Fail("distanceLy", out error);
            if (!TryVec(map, "entryPosition", out Double3 pos)) return Fail("entryPosition", out error);
            if (!TryVec(map, "entryVelocity", out Double3 vel)) return Fail("entryVelocity", out error);
            try
            {
                traveller = new Traveller(pid, origin!, destination!, mode, phase, dep, arr, dist, new StateVector(pos, vel));
            }
            catch (ArgumentException e)
            {
                error = e.Message;
                return false;
            }
            error = "";
            return true;
        }

        private static bool Fail(string key, out string error)
        {
            error = "Missing or bad " + key + ".";
            return false;
        }

        private static bool TryEnum<T>(Dictionary<string, string> map, string key, out T value) where T : struct
        {
            value = default;
            if (!map.TryGetValue(key, out string? s)) return false;
            // Names only: reject numbers so a renumbered enum can never be misread.
            if (s.Length == 0 || !char.IsLetter(s[0])) return false;
            return Enum.TryParse(s, false, out value) && Enum.IsDefined(typeof(T), value) && value.ToString() == s;
        }

        private static bool TryDouble(Dictionary<string, string> map, string key, out double value)
        {
            value = 0;
            return map.TryGetValue(key, out string? s) && DoubleCodec.TryParse(s, out value);
        }

        private static bool TryVec(Dictionary<string, string> map, string key, out Double3 value)
        {
            value = default;
            if (!map.TryGetValue(key, out string? s)) return false;
            string[] p = s.Split(',');
            if (p.Length != 3) return false;
            if (!DoubleCodec.TryParse(p[0], out double x) || !DoubleCodec.TryParse(p[1], out double y) || !DoubleCodec.TryParse(p[2], out double z))
                return false;
            value = new Double3(x, y, z);
            return true;
        }

        private static string Vec(Double3 v) => DoubleCodec.ToBits(v.X) + "," + DoubleCodec.ToBits(v.Y) + "," + DoubleCodec.ToBits(v.Z);

        private static KeyValuePair<string, string> Kv(string k, string v) => new KeyValuePair<string, string>(k, v);
    }
}
