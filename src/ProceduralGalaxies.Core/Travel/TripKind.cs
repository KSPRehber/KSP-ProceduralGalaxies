using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;

namespace ProceduralGalaxies.Core.Travel
{
    /// <summary>
    /// What a trip does to the body pool (docs/p4-plan.md decision D2; docs/double-pool-plan.md §5, DP7). The traveller record
    /// stores the name, never the number. Format 2 records wrote <c>ParkReskinInsert</c> for <see cref="ReskinInsert"/>
    /// (one loaded system, before the double pool); <see cref="Traveller"/> reads it as such.
    /// </summary>
    public enum TripKind
    {
        /// <summary>The trip cannot be taken (same system, a star that is not a destination, an inconsistent origin).</summary>
        Refused = 0,

        /// <summary>
        /// No re-skin: the destination is home or a system a slot group already shows, so its bodies exist. The traveller is
        /// inserted at the destination star; nothing is parked, and both loaded systems stay loaded.
        /// </summary>
        Insert = 1,

        /// <summary>
        /// The destination is a generated system no group shows: it is loaded into one group (the replaced group), whose
        /// system leaves KSP with its vessels parked (never the traveller, never home vessels); the destination's parked
        /// vessels are restored, then the traveller is inserted. The replaced group is never the traveller's own unless the
        /// layout has no other (<see cref="TripRoute.ReplacesOrigin"/>).
        /// </summary>
        ReskinInsert = 2,
    }

    /// <summary>Which star the arrival orbit's <c>REF</c> names (decision D5).</summary>
    public enum ArrivalReference
    {
        /// <summary>Kerbol, the root body: <c>REF = 0</c> (index 0 of <c>FlightGlobals.Bodies</c>).</summary>
        HomeStar = 0,

        /// <summary>
        /// The ProxyStar slot of the group that shows the destination (<c>PGSlot00</c> or <c>PGSlot40</c>): <c>REF</c> = that
        /// slot's body index. The plugin maps it to the group (<see cref="TripRoute.DestinationGroup"/>).
        /// </summary>
        ProxyStar = 1,
    }

    /// <summary>
    /// The trip-kind decision for one trip (docs/p4-plan.md decisions D2 and D3; docs/double-pool-plan.md §5 "Trip kinds",
    /// DP7), as plain data. Built by <see cref="Classify"/> from the vessel's system, the destination, the systems KSP shows
    /// (one per slot group) and the group a load of the destination would go into. It does not depend on how the trip runs
    /// (in flight or through the Tracking Station, decision D1). Immutable.
    /// <para>The table, with Y the traveller's system, X the system the other group shows and G a system no group shows:</para>
    /// <list type="table">
    /// <item>home → home, Y → Y: <see cref="TripKind.Refused"/> (same system).</item>
    /// <item>home → X, Y → X, Y → home: <see cref="TripKind.Insert"/>; both loaded systems stay, nothing is parked.</item>
    /// <item>home → G, Y → G: <see cref="TripKind.ReskinInsert"/> into the group the plugin's rule chose (never the
    /// traveller's; at home an empty group, else one holding no vessels, else the one loaded longer ago); its system's
    /// vessels are parked (none when it was empty). Y → G replaces X, with no hop.</item>
    /// </list>
    /// <para>The plan's shape was <c>Classify(origin, destination, here, there, replaced)</c>. At home both groups are
    /// "there", so the systems are given per group instead, as Core's <c>PoolGroups</c> takes them, and the replaced system
    /// as its group.</para>
    /// </summary>
    public sealed class TripRoute
    {
        /// <summary>Refusal text when the destination is the vessel's own system.</summary>
        public const string SameSystemReason = "The destination is the system you are in.";

        /// <summary>Refusal text when the destination is a body, not a star.</summary>
        public const string NotAStarReason = "Only a star can be a travel destination.";

        /// <summary>Refusal text when the destination's seed differs from the origin's.</summary>
        public const string OtherGalaxyReason = "That star belongs to another galaxy.";

        /// <summary>
        /// Refusal text when the vessel orbits a generated star no group shows. A vessel is only ever in a loaded system, so
        /// this means the plugin's inputs disagree; the trip is refused rather than guessed.
        /// </summary>
        public const string OriginNotLoadedReason = "The vessel's system is not loaded in KSP. Load it first.";

        /// <summary>Refusal text when the destination needs loading and no slot group can take it.</summary>
        public const string NoGroupReason = "KSP has no slot group to load the destination into.";

        private readonly Vbid?[] loaded;

        private TripRoute(Vbid origin, Vbid destination, Vbid?[] loaded, int hereGroup, int destinationGroup, TripKind kind, string? refusalReason)
        {
            Origin = origin;
            Destination = destination;
            this.loaded = loaded;
            HereGroup = hereGroup;
            DestinationGroup = destinationGroup;
            Kind = kind;
            RefusalReason = refusalReason;
        }

        /// <summary>The vessel's system at departure (its star's VBID; <see cref="HomeSystem.Id"/> for Kerbol).</summary>
        public Vbid Origin { get; }

        /// <summary>The destination star.</summary>
        public Vbid Destination { get; }

        public TripKind Kind { get; }

        /// <summary>Why the trip is refused (user-facing), or null when it is not.</summary>
        public string? RefusalReason { get; }

        /// <summary>The systems KSP showed at departure, one per slot group (null: the group was empty).</summary>
        public IReadOnlyList<Vbid?> LoadedBefore => loaded;

        /// <summary>The group showing the origin (the traveller's group, "here"); -1 at home or when refused for the origin.</summary>
        public int HereGroup { get; }

        /// <summary>
        /// The group that shows the destination at arrival: for an Insert the group showing it, for a re-skin the group
        /// replaced; -1 for a trip home and for refused trips.
        /// </summary>
        public int DestinationGroup { get; }

        public bool IsRefused => Kind == TripKind.Refused;
        public bool OriginIsHome => HomeSystem.IsHome(Origin);
        public bool DestinationIsHome => HomeSystem.IsHome(Destination);

        /// <summary>True when a slot group is re-skinned to the destination.</summary>
        public bool Reskins => Kind == TripKind.ReskinInsert;

        /// <summary>
        /// True when the re-skinned group is the traveller's own: only with a single slot group (or a test override that pins
        /// loads to it). The traveller must leave its system before the re-skin (the hop of research 25 §3.1 A2).
        /// </summary>
        public bool ReplacesOrigin => Reskins && HereGroup >= 0 && DestinationGroup == HereGroup;

        /// <summary>
        /// The group the trip uses: the group re-skinned, or for an Insert the group showing the destination, or for a trip
        /// home the group the traveller leaves. -1 for refused trips and for trips from home to home (refused anyway).
        /// </summary>
        public int TripGroup => IsRefused ? -1 : DestinationGroup >= 0 ? DestinationGroup : HereGroup;

        /// <summary>
        /// The system <see cref="TripGroup"/> showed at departure: the replaced system for a re-skin (null when the group was
        /// empty), the destination for an Insert into a generated system, the origin for a trip home. The traveller record's
        /// <c>loadedAtDeparture</c>.
        /// </summary>
        public Vbid? TripSystem => TripGroup >= 0 ? loaded[TripGroup] : null;

        /// <summary>
        /// The system the other group showed at departure (the traveller record's <c>otherAtDeparture</c>, format 3): the first
        /// loaded system outside <see cref="TripGroup"/>, or null. With two groups, the other group's system.
        /// </summary>
        public Vbid? OtherSystem
        {
            get
            {
                if (IsRefused) return null;
                for (int g = 0; g < loaded.Length; g++)
                    if (g != TripGroup && loaded[g] != null) return loaded[g];
                return null;
            }
        }

        /// <summary>
        /// The system whose vessels are parked before the re-skin (all of them except the traveller), or null when nothing is
        /// parked: Insert trips, and re-skins of an empty group.
        /// </summary>
        public Vbid? ParkedSystem => Reskins ? loaded[DestinationGroup] : null;

        /// <summary>The system whose parked vessels are restored after the re-skin, or null for Insert trips.</summary>
        public Vbid? RestoredSystem => Reskins ? Destination : null;

        /// <summary>The systems KSP shows after the trip, per group (a re-skin puts the destination in its group).</summary>
        public IReadOnlyList<Vbid?> LoadedAfter
        {
            get
            {
                var after = (Vbid?[])loaded.Clone();
                if (Reskins) after[DestinationGroup] = Destination;
                return after;
            }
        }

        /// <summary>The star the arrival orbit's <c>REF</c> names: Kerbol for a trip home, the destination group's ProxyStar otherwise.</summary>
        public ArrivalReference ArrivalReference => DestinationIsHome ? ArrivalReference.HomeStar : ArrivalReference.ProxyStar;

        /// <summary>
        /// Decides the trip kind.
        /// </summary>
        /// <param name="origin">The vessel's system (decision D3): its star's VBID, <see cref="HomeSystem.Id"/> for Kerbol.</param>
        /// <param name="destination">The destination star.</param>
        /// <param name="loaded">
        /// The systems KSP shows, index = slot group, null = an empty group (a home id counts as null). Copied.
        /// </param>
        /// <param name="replaceGroup">
        /// The group a load of the destination goes into (the plugin's rule, <c>PoolGroups.LoadGroupFor</c>), or -1 when no
        /// group can take it. Read only when the destination needs loading. May be the origin's group only when no other
        /// exists (<see cref="ReplacesOrigin"/>).
        /// </param>
        /// <exception cref="ArgumentNullException">A null origin, destination or list.</exception>
        /// <exception cref="ArgumentException">An origin that is a body, not a star.</exception>
        public static TripRoute Classify(Vbid origin, Vbid destination, IReadOnlyList<Vbid?> loaded, int replaceGroup)
        {
            if (origin == null) throw new ArgumentNullException(nameof(origin));
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            if (loaded == null) throw new ArgumentNullException(nameof(loaded));
            if (origin.Depth != 0) throw new ArgumentException("The origin must be a star (the vessel's system).", nameof(origin));
            var systems = new Vbid?[loaded.Count];
            for (int g = 0; g < systems.Length; g++)
                systems[g] = loaded[g] != null && HomeSystem.IsHome(loaded[g]!) ? null : loaded[g];

            bool originHome = HomeSystem.IsHome(origin);
            bool destHome = HomeSystem.IsHome(destination);
            int here = originHome ? -1 : GroupOf(systems, origin);
            if (destination.Depth != 0) return Refuse(origin, destination, systems, here, NotAStarReason);
            if (originHome && destHome) return Refuse(origin, destination, systems, here, SameSystemReason);
            if (destination.Seed != origin.Seed) return Refuse(origin, destination, systems, here, OtherGalaxyReason);
            if (!originHome && here < 0) return Refuse(origin, destination, systems, here, OriginNotLoadedReason);
            if (origin.Equals(destination)) return Refuse(origin, destination, systems, here, SameSystemReason);

            // Home is never re-skinned (it is not on the pool), and a loaded system is already on it.
            if (destHome) return new TripRoute(origin, destination, systems, here, -1, TripKind.Insert, null);
            int showing = GroupOf(systems, destination);
            if (showing >= 0) return new TripRoute(origin, destination, systems, here, showing, TripKind.Insert, null);
            if (replaceGroup < 0 || replaceGroup >= systems.Length) return Refuse(origin, destination, systems, here, NoGroupReason);
            return new TripRoute(origin, destination, systems, here, replaceGroup, TripKind.ReskinInsert, null);
        }

        private static int GroupOf(Vbid?[] systems, Vbid star)
        {
            for (int g = 0; g < systems.Length; g++)
                if (star.Equals(systems[g])) return g;
            return -1;
        }

        private static TripRoute Refuse(Vbid origin, Vbid destination, Vbid?[] loaded, int here, string reason) =>
            new TripRoute(origin, destination, loaded, here, -1, TripKind.Refused, reason);

        public override string ToString()
        {
            var parts = new string[loaded.Length];
            for (int g = 0; g < loaded.Length; g++) parts[g] = loaded[g]?.ToString() ?? "none";
            string groups = "loaded [" + string.Join(", ", parts) + "]";
            if (Reskins) groups += ", into group " + DestinationGroup + (ReplacesOrigin ? " (the traveller's own)" : "");
            else if (DestinationGroup >= 0) groups += ", in group " + DestinationGroup;
            return Kind + " " + Origin + " -> " + Destination + " (" + groups + ")";
        }
    }
}
