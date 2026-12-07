using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Sky;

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
    /// Serialisable, data-only state of a vessel between systems (research 09 §4 option B step 2; docs/p4-plan.md decision
    /// D4, the <c>TRAVELLER</c> node). Immutable: phase changes return a new instance. The entry state is stored bit-exactly
    /// (docs/determinism.md rule 7), so re-injection never depends on re-planning. No KSP types: the plugin copies
    /// <see cref="ToValues"/> into the <c>TRAVELLER</c> ConfigNode (<c>node.AddValue(key, value)</c>, in order, beside the
    /// traveller's <c>VESSEL</c> node) and reads it back with <see cref="TryFromValues"/> from <c>node.values</c>.
    /// <para><b>Format 2</b> (P4 step 1) adds <c>vesselName</c> (always written, may be empty), <c>kind</c> (written when
    /// known) and <c>loadedAtDeparture</c> (written when a generated system was loaded). Format 1 records stay readable: they
    /// have no name, an unknown kind and no loaded system. Unknown keys are ignored, so a later step may add optional keys
    /// (the transaction's <c>step</c>) without a new format.</para>
    /// <para><b>Format 3</b> (double pool step 5, docs/double-pool-plan.md §2 "The save node") adds <c>group</c>, the slot
    /// group the trip used (<see cref="TripRoute.TripGroup"/>), and <c>otherAtDeparture</c>, the system the other group showed
    /// (<see cref="TripRoute.OtherSystem"/>); both optional. <c>loadedAtDeparture</c> keeps meaning the system the trip used
    /// (<see cref="TripRoute.TripSystem"/>: what the re-skinned group showed, or the loaded end of an Insert), which is what
    /// format 2 wrote with one loaded system. The kind <see cref="TripKind.ReskinInsert"/> is written under that name; format
    /// 2's <c>ParkReskinInsert</c> reads as it. Format 1 and 2 records stay readable and have no group.</para>
    /// </summary>
    public sealed class Traveller
    {
        public const int FormatVersion = 3;

        /// <summary>The name format 2 wrote for <see cref="TripKind.ReskinInsert"/> (one loaded system: park it, re-skin, insert).</summary>
        public const string Format2ReskinName = "ParkReskinInsert";

        public Traveller(string vesselPid, Vbid origin, Vbid destination, TravelMode mode, TravelPhase phase, double departureUt, double arrivalUt,
            double distanceLy, StateVector entryState, string? vesselName = null, TripKind? kind = null, Vbid? loadedAtDeparture = null,
            Vbid? otherAtDeparture = null, int group = -1)
        {
            if (string.IsNullOrEmpty(vesselPid) || vesselPid.IndexOfAny(new[] { '\n', '\r', '=' }) >= 0 || vesselPid.Trim() != vesselPid)
                throw new ArgumentException("Vessel pid must be non-empty, single-line, untrimmed text without '='.", nameof(vesselPid));
            if (double.IsNaN(departureUt) || double.IsInfinity(departureUt)) throw new ArgumentOutOfRangeException(nameof(departureUt));
            if (!(arrivalUt >= departureUt) || double.IsInfinity(arrivalUt)) throw new ArgumentOutOfRangeException(nameof(arrivalUt));
            if (!IsValidTransitPhase(mode, phase)) throw new ArgumentException("Phase " + phase + " does not belong to a " + mode + ".", nameof(phase));
            if (kind == TripKind.Refused) throw new ArgumentException("A refused trip has no traveller.", nameof(kind));
            if (kind.HasValue && !Enum.IsDefined(typeof(TripKind), kind.Value)) throw new ArgumentOutOfRangeException(nameof(kind));
            if (loadedAtDeparture != null && loadedAtDeparture.Depth != 0)
                throw new ArgumentException("The loaded system must be a star.", nameof(loadedAtDeparture));
            if (otherAtDeparture != null && otherAtDeparture.Depth != 0)
                throw new ArgumentException("The other loaded system must be a star.", nameof(otherAtDeparture));
            if (group < -1) throw new ArgumentOutOfRangeException(nameof(group), "A slot group is 0 or more (-1: none).");
            VesselPid = vesselPid;
            VesselName = CleanName(vesselName);
            Kind = kind;
            LoadedAtDeparture = loadedAtDeparture != null && HomeSystem.IsHome(loadedAtDeparture) ? null : loadedAtDeparture;
            OtherAtDeparture = otherAtDeparture != null && HomeSystem.IsHome(otherAtDeparture) ? null : otherAtDeparture;
            Group = group;
            Origin = origin ?? throw new ArgumentNullException(nameof(origin));
            Destination = destination ?? throw new ArgumentNullException(nameof(destination));
            Mode = mode;
            Phase = phase;
            DepartureUt = departureUt;
            ArrivalUt = arrivalUt;
            DistanceLy = distanceLy;
            EntryState = entryState;
        }

        /// <summary>A new traveller in <see cref="TravelPhase.Departing"/> from a valid plan, with no name and an unknown kind.</summary>
        public static Traveller Start(string vesselPid, TripPlan plan)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            if (!plan.IsValid) throw new ArgumentException("The plan has blocking issues: " + string.Join(" ", plan.Issues), nameof(plan));
            return new Traveller(vesselPid, plan.Origin, plan.Destination.Id, plan.Mode, TravelPhase.Departing, plan.DepartureUt, plan.ArrivalUt,
                plan.DistanceLy, plan.Arrival!.Entry);
        }

        /// <summary>
        /// A new traveller in <see cref="TravelPhase.Departing"/> from a valid plan and its trip kind (decision D2), which must
        /// not be refused and must name the plan's origin and destination.
        /// </summary>
        public static Traveller Start(string vesselPid, string? vesselName, TripPlan plan, TripRoute route)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            if (route == null) throw new ArgumentNullException(nameof(route));
            if (!plan.IsValid) throw new ArgumentException("The plan has blocking issues: " + string.Join(" ", plan.Issues), nameof(plan));
            if (route.IsRefused) throw new ArgumentException("The trip is refused: " + route.RefusalReason, nameof(route));
            if (!route.Origin.Equals(plan.Origin) || !route.Destination.Equals(plan.Destination.Id))
                throw new ArgumentException("The trip kind was decided for another trip (" + route + ").", nameof(route));
            return new Traveller(vesselPid, plan.Origin, plan.Destination.Id, plan.Mode, TravelPhase.Departing, plan.DepartureUt, plan.ArrivalUt,
                plan.DistanceLy, plan.Arrival!.Entry, vesselName, route.Kind, route.TripSystem, route.OtherSystem, route.TripGroup);
        }

        /// <summary>The vessel's persistent id as text (the plugin uses <c>Guid.ToString("N")</c>).</summary>
        public string VesselPid { get; }

        /// <summary>
        /// The vessel's name when it left, for the Travel tab while it is between systems ("" when unknown). Single line,
        /// trimmed: control characters become spaces. The vessel's own <c>VESSEL</c> node keeps its real name.
        /// </summary>
        public string VesselName { get; }

        /// <summary>The trip kind (decision D2), or null when unknown (a format 1 record). Never <see cref="TripKind.Refused"/>.</summary>
        public TripKind? Kind { get; }

        /// <summary>
        /// The system the trip used, as its group showed it when the trip started (<see cref="TripRoute.TripSystem"/>), or null
        /// when that group was empty. With <see cref="Kind"/> it tells a resumed trip what to park
        /// (<see cref="TripKind.ReskinInsert"/>) or keep loaded. Format 2 wrote the one loaded system, which is the same thing.
        /// </summary>
        public Vbid? LoadedAtDeparture { get; }

        /// <summary>
        /// The system the other slot group showed when the trip started (<see cref="TripRoute.OtherSystem"/>), or null (empty,
        /// or a record older than format 3). A trip never changes it.
        /// </summary>
        public Vbid? OtherAtDeparture { get; }

        /// <summary>The slot group the trip used (<see cref="TripRoute.TripGroup"/>), or -1 (unknown: before format 3).</summary>
        public int Group { get; }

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
            return new Traveller(VesselPid, Origin, Destination, Mode, next, DepartureUt, ArrivalUt, DistanceLy, EntryState, VesselName, Kind,
                LoadedAtDeparture, OtherAtDeparture, Group);
        }

        private static string CleanName(string? name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            var chars = name!.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
                if (char.IsControl(chars[i])) chars[i] = ' ';
            return new string(chars).Trim();
        }

        private static bool IsValidTransitPhase(TravelMode mode, TravelPhase phase) =>
            !(mode == TravelMode.Cruise && phase == TravelPhase.Jumping) && !(mode == TravelMode.Jump && phase == TravelPhase.Cruising);

        // ------------------------------------------------------------------ serialisation

        /// <summary>
        /// Ordered key/value pairs for a ConfigNode (<c>node.AddValue(k, v)</c>), always in the current format: <c>version
        /// vesselPid vesselName origin destination mode phase [kind] [loadedAtDeparture] [otherAtDeparture] [group] departureUT
        /// arrivalUT distanceLy entryPosition entryVelocity</c>. Doubles are bit patterns; enums are names.
        /// </summary>
        public IReadOnlyList<KeyValuePair<string, string>> ToValues()
        {
            var inv = CultureInfo.InvariantCulture;
            var list = new List<KeyValuePair<string, string>>(14)
            {
                Kv("version", FormatVersion.ToString(inv)),
                Kv("vesselPid", VesselPid),
                Kv("vesselName", VesselName),
                Kv("origin", Origin.ToString()),
                Kv("destination", Destination.ToString()),
                Kv("mode", Mode.ToString()),
                Kv("phase", Phase.ToString()),
            };
            if (Kind.HasValue) list.Add(Kv("kind", Kind.Value.ToString()));
            if (LoadedAtDeparture != null) list.Add(Kv("loadedAtDeparture", LoadedAtDeparture.ToString()));
            if (OtherAtDeparture != null) list.Add(Kv("otherAtDeparture", OtherAtDeparture.ToString()));
            if (Group >= 0) list.Add(Kv("group", Group.ToString(inv)));
            list.Add(Kv("departureUT", DoubleCodec.ToBits(DepartureUt)));
            list.Add(Kv("arrivalUT", DoubleCodec.ToBits(ArrivalUt)));
            list.Add(Kv("distanceLy", DoubleCodec.ToBits(DistanceLy)));
            list.Add(Kv("entryPosition", Vec(EntryState.Position)));
            list.Add(Kv("entryVelocity", Vec(EntryState.Velocity)));
            return list;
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

        /// <summary>
        /// Reads the pairs written by <see cref="ToValues"/> (format 3) or by formats 1 and 2; unknown keys are ignored, duplicate
        /// keys rejected. Formats 2 and 3 require <c>vesselName</c>; <c>kind</c> and <c>loadedAtDeparture</c> are optional, and in
        /// format 3 <c>otherAtDeparture</c> and <c>group</c> too. Format 2's kind <c>ParkReskinInsert</c> reads as
        /// <see cref="TripKind.ReskinInsert"/>; format 3 names it <c>ReskinInsert</c> only.
        /// </summary>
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

            string name = "";
            TripKind? kind = null;
            Vbid? loaded = null, other = null;
            int group = -1;
            if (version >= 2)
            {
                if (!map.TryGetValue("vesselName", out string? n)) return Fail("vesselName", out error);
                name = n;
                if (map.TryGetValue("kind", out string? kindText))
                {
                    if (version == 2 && kindText == Format2ReskinName) kind = TripKind.ReskinInsert;
                    else if (version == 2 && kindText == nameof(TripKind.ReskinInsert)) return Fail("kind", out error); // format 3's name
                    else if (!TryEnum(map, "kind", out TripKind k) || k == TripKind.Refused) return Fail("kind", out error);
                    else kind = k;
                }
                if (map.TryGetValue("loadedAtDeparture", out string? l))
                {
                    if (!Vbid.TryParse(l, out loaded) || loaded!.Depth != 0) return Fail("loadedAtDeparture", out error);
                }
            }
            if (version >= 3)
            {
                if (map.TryGetValue("otherAtDeparture", out string? o3))
                {
                    if (!Vbid.TryParse(o3, out other) || other!.Depth != 0) return Fail("otherAtDeparture", out error);
                }
                if (map.TryGetValue("group", out string? g3) && !int.TryParse(g3, NumberStyles.None, CultureInfo.InvariantCulture, out group))
                    return Fail("group", out error);
            }
            try
            {
                traveller = new Traveller(pid, origin!, destination!, mode, phase, dep, arr, dist, new StateVector(pos, vel), name, kind, loaded, other,
                    group);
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
