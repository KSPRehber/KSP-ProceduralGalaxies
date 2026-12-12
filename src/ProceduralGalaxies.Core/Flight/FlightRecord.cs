using System;
using System.Collections.Generic;
using System.Globalization;
using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.Core.Flight
{
    /// <summary>
    /// A flight record (docs/flying-plan.md FD8, step 4): a ship and the star it is flying to. Written when the player points
    /// the ship at a star (and by step 5's drive card), saved with the game, cleared when the ship reaches the star's SOI.
    /// A record keeps nothing loaded (FD8: not a reservation): the star loads early when a slot group is free, or on
    /// approach (FD7). Immutable; the With* methods return changed copies.
    /// </summary>
    public sealed class FlightRecord
    {
        public FlightRecord(string vesselId, string vesselName, Vbid star, double createdUt, double plannedArrivalUt = double.NaN,
            string source = SourcePoint, string? drive = null)
        {
            if (string.IsNullOrEmpty(vesselId)) throw new ArgumentException("A record needs a vessel id.", nameof(vesselId));
            VesselId = vesselId;
            VesselName = vesselName ?? "";
            Star = star ?? throw new ArgumentNullException(nameof(star));
            CreatedUt = createdUt;
            PlannedArrivalUt = plannedArrivalUt;
            Source = string.IsNullOrEmpty(source) ? SourcePoint : source;
            Drive = string.IsNullOrEmpty(drive) ? null : drive;
        }

        /// <summary>Written by the Travel tab's "Point at target".</summary>
        public const string SourcePoint = "point";

        /// <summary>Written by a drive card (step 5).</summary>
        public const string SourceDrive = "drive";

        /// <summary>Written by a dev route.</summary>
        public const string SourceDev = "dev";

        /// <summary>
        /// Never saved or kept in the book: the approach guard's stand-in for a star found on the ship's course when no record
        /// names one (R19).
        /// </summary>
        public const string SourceCourse = "course";

        /// <summary>The vessel's id (its Guid as 32 hex digits, "N").</summary>
        public string VesselId { get; }

        /// <summary>The vessel's shown name when the record was written or last refreshed (for the kept-group warning).</summary>
        public string VesselName { get; }

        /// <summary>The star the ship is flying to.</summary>
        public Vbid Star { get; }

        public double CreatedUt { get; }

        /// <summary>The planned arrival (a drive's estimate); NaN when not known.</summary>
        public double PlannedArrivalUt { get; }

        /// <summary>Who wrote it: <see cref="SourcePoint"/>, <see cref="SourceDrive"/> or <see cref="SourceDev"/>.</summary>
        public string Source { get; }

        /// <summary>
        /// A drive adapter's own state for this flight (step 5: which drive, its speed, a locked course), as one line it reads
        /// back itself; null when no drive wrote one. Opaque here.
        /// </summary>
        public string? Drive { get; }

        public FlightRecord WithName(string name) => new FlightRecord(VesselId, name, Star, CreatedUt, PlannedArrivalUt, Source, Drive);

        public FlightRecord WithDrive(string? drive) => new FlightRecord(VesselId, VesselName, Star, CreatedUt, PlannedArrivalUt, Source, drive);

        public FlightRecord WithArrival(double ut) => new FlightRecord(VesselId, VesselName, Star, CreatedUt, ut, Source, Drive);

        /// <summary>The record as key/value pairs for the save (<c>GalaxyScenario</c>'s FLIGHTS node), doubles with all their bits.</summary>
        public List<KeyValuePair<string, string>> ToValues()
        {
            var v = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("vessel", VesselId),
                new KeyValuePair<string, string>("name", VesselName),
                new KeyValuePair<string, string>("star", Star.ToString()),
                new KeyValuePair<string, string>("created", Exact(CreatedUt)),
                new KeyValuePair<string, string>("source", Source),
            };
            if (!double.IsNaN(PlannedArrivalUt)) v.Add(new KeyValuePair<string, string>("arrival", Exact(PlannedArrivalUt)));
            if (Drive != null) v.Add(new KeyValuePair<string, string>("drive", Drive));
            return v;
        }

        /// <summary>Reads <see cref="ToValues"/> back; false (and null) when the vessel or star is missing or unreadable.</summary>
        public static bool TryRead(IEnumerable<KeyValuePair<string, string>> values, out FlightRecord? record)
        {
            record = null;
            if (values == null) return false;
            string? vessel = null, name = null, star = null, created = null, arrival = null, source = null, drive = null;
            foreach (KeyValuePair<string, string> kv in values)
            {
                switch (kv.Key)
                {
                    case "vessel": vessel = kv.Value; break;
                    case "name": name = kv.Value; break;
                    case "star": star = kv.Value; break;
                    case "created": created = kv.Value; break;
                    case "arrival": arrival = kv.Value; break;
                    case "source": source = kv.Value; break;
                    case "drive": drive = kv.Value; break;
                }
            }
            if (string.IsNullOrEmpty(vessel) || !Vbid.TryParse(star, out Vbid? id) || id == null) return false;
            record = new FlightRecord(vessel!, name ?? "", id, Num(created, 0), Num(arrival, double.NaN), source ?? SourcePoint, drive);
            return true;
        }

        private static double Num(string? s, double fallback) =>
            s != null && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : fallback;

        // "R" round-trips on .NET Core; on .NET Framework (KSP's Mono profile) "G17" is the reliable one.
        private static string Exact(double v) => v.ToString("G17", CultureInfo.InvariantCulture);

        public override string ToString() => VesselName + " (" + VesselId + ") to " + Star;
    }

    /// <summary>
    /// The save's flight records: at most one per vessel (pointing a ship at another star replaces its record). Main thread
    /// in the plugin; the book itself is plain and pure.
    /// </summary>
    public sealed class FlightRecordBook
    {
        private readonly List<FlightRecord> records = new List<FlightRecord>();

        /// <summary>Bumped on every change, so views that cache what they show know to rebuild.</summary>
        public int Revision { get; private set; }

        public IReadOnlyList<FlightRecord> All => records;

        public int Count => records.Count;

        /// <summary>The record of <paramref name="vesselId"/>, or null.</summary>
        public FlightRecord? For(string? vesselId)
        {
            if (vesselId == null) return null;
            foreach (FlightRecord r in records)
                if (string.Equals(r.VesselId, vesselId, StringComparison.Ordinal)) return r;
            return null;
        }

        /// <summary>Writes <paramref name="record"/>, replacing the vessel's earlier one; returns the replaced record or null.</summary>
        public FlightRecord? Set(FlightRecord record)
        {
            if (record == null) throw new ArgumentNullException(nameof(record));
            for (int i = 0; i < records.Count; i++)
            {
                if (!string.Equals(records[i].VesselId, record.VesselId, StringComparison.Ordinal)) continue;
                FlightRecord old = records[i];
                records[i] = record;
                Revision++;
                return old;
            }
            records.Add(record);
            Revision++;
            return null;
        }

        /// <summary>Removes the vessel's record; the removed one, or null.</summary>
        public FlightRecord? Remove(string? vesselId)
        {
            if (vesselId == null) return null;
            for (int i = 0; i < records.Count; i++)
            {
                if (!string.Equals(records[i].VesselId, vesselId, StringComparison.Ordinal)) continue;
                FlightRecord old = records[i];
                records.RemoveAt(i);
                Revision++;
                return old;
            }
            return null;
        }

        public void Clear()
        {
            if (records.Count == 0) return;
            records.Clear();
            Revision++;
        }

        /// <summary>
        /// FD8: the records naming <paramref name="system"/> (its group is "kept": loading something else there warns),
        /// except <paramref name="exceptVesselId"/>'s, oldest first.
        /// </summary>
        public List<FlightRecord> KeptBy(Vbid? system, string? exceptVesselId = null)
        {
            var list = new List<FlightRecord>();
            if (system == null) return list;
            foreach (FlightRecord r in records)
                if (r.Star.Equals(system) && !string.Equals(r.VesselId, exceptVesselId, StringComparison.Ordinal)) list.Add(r);
            return list;
        }

        /// <summary>Drops records whose vessel no longer exists (recovered, destroyed); the dropped ones.</summary>
        public List<FlightRecord> Prune(Func<string, bool> vesselExists)
        {
            if (vesselExists == null) throw new ArgumentNullException(nameof(vesselExists));
            var dropped = new List<FlightRecord>();
            for (int i = records.Count - 1; i >= 0; i--)
            {
                if (vesselExists(records[i].VesselId)) continue;
                dropped.Add(records[i]);
                records.RemoveAt(i);
            }
            if (dropped.Count > 0) Revision++;
            return dropped;
        }
    }

    /// <summary>Player-facing copy for flight records (docs/ui/ui-design.md §11: plain and direct). Pure.</summary>
    public static class FlightText
    {
        /// <summary>
        /// FD8's warning before (or after) a load takes the place of a system ships are flying to: "Kerbal X is flying to
        /// Ilos. If Ilos leaves KSP now, it loads again when Kerbal X gets near." Null when no ship is named.
        /// </summary>
        public static string? KeptWarning(IReadOnlyList<string> shipNames, string systemName)
        {
            if (shipNames == null || shipNames.Count == 0) return null;
            string sys = string.IsNullOrEmpty(systemName) ? "that system" : systemName;
            if (shipNames.Count == 1)
                return shipNames[0] + " is flying to " + sys + ". If " + sys + " leaves KSP now, it loads again when " + shipNames[0] + " gets near.";
            string who = shipNames.Count == 2
                ? shipNames[0] + " and " + shipNames[1]
                : shipNames[0] + " and " + (shipNames.Count - 1).ToString(CultureInfo.InvariantCulture) + " other ships";
            return who + " are flying to " + sys + ". If " + sys + " leaves KSP now, it loads again when one of them gets near.";
        }

        /// <summary>The Tracking Station's row for ships in deep space near a star (drifters): "Near Ilos".</summary>
        public static string NearStar(string starName) => "Near " + (string.IsNullOrEmpty(starName) ? "a star" : starName);

        /// <summary>A drifter's status line: "In deep space, 0.421 ly from Ilos" (in-system units under 0.01 ly).</summary>
        public static string DeepSpaceStatus(string starName, double distanceM)
        {
            string star = string.IsNullOrEmpty(starName) ? "the nearest star" : starName;
            return "In deep space, " + Distance(distanceM) + " from " + star;
        }

        /// <summary>A distance for flight lines: light years from 0.01 ly, in-system units below.</summary>
        public static string Distance(double distanceM)
        {
            double ly = distanceM / FlightConstants.MetresPerLy;
            if (ly >= 0.01) return Travel.TravelFormat.LightYears(ly);
            // Between stars a tenth of a gigametre is plenty (the trip formatter's four decimals are for in-system).
            if (Math.Abs(distanceM) >= 1e9) return (distanceM / 1e9).ToString("#,0.0", CultureInfo.InvariantCulture) + " Gm";
            return Travel.TravelFormat.Distance(distanceM);
        }

        /// <summary>The Travel tab's line for a recorded flight: "Kerbal X is flying to Ilos."</summary>
        public static string Flying(string shipName, string starName) =>
            (string.IsNullOrEmpty(shipName) ? "This vessel" : shipName) + " is flying to " + (string.IsNullOrEmpty(starName) ? "a star" : starName) + ".";

        // R19: a star found on the ship's course (no flight record names it), so the player learns why the warp stops.

        private static string Star(string starName) => string.IsNullOrEmpty(starName) ? "a star" : starName;

        /// <summary>The guard starts lowering warp for a star on the course: "Slowing time warp: your course crosses Ilos's sphere of influence."</summary>
        public static string CourseSlowing(string starName) => "Slowing time warp: your course crosses " + Star(starName) + "'s sphere of influence.";

        /// <summary>
        /// The stop at the approach radius of a star on the course, before it loads: "Warp drive stopped: your course crosses
        /// Ilos's sphere of influence. Loading Ilos into KSP." (time warp alone: "Time warp stopped: ...").
        /// </summary>
        public static string CourseLoading(string starName, bool drive) =>
            (drive ? "Warp drive stopped" : "Time warp stopped") + ": your course crosses " + Star(starName) + "'s sphere of influence. Loading " +
            Star(starName) + " into KSP.";

        /// <summary>The stop at the SOI edge of a star on the course (FD12): "Warp drive stopped at the edge of Ilos: your course enters its sphere of influence."</summary>
        public static string CourseStopAtSoi(string starName) => "Warp drive stopped at the edge of " + Star(starName) + ": your course enters its sphere of influence.";
    }
}
