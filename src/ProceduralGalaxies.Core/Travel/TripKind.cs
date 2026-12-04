using System;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;

namespace ProceduralGalaxies.Core.Travel
{
    /// <summary>
    /// What a trip does to the body pool (docs/p4-plan.md decision D2). The traveller record stores the name, never the
    /// number: never rename a member.
    /// </summary>
    public enum TripKind
    {
        /// <summary>The trip cannot be taken (same system, a star that is not a destination, an inconsistent origin).</summary>
        Refused = 0,

        /// <summary>
        /// No re-skin: the destination is home or the loaded system, so its bodies already exist. The traveller is inserted
        /// at the destination star; nothing is parked, and the loaded system stays loaded.
        /// </summary>
        Insert = 1,

        /// <summary>
        /// The destination is a generated system that is not loaded: the loaded system's vessels are parked (never the
        /// traveller, never home vessels), the pool is re-skinned to the destination, the destination's parked vessels are
        /// restored, then the traveller is inserted.
        /// </summary>
        ParkReskinInsert = 2,
    }

    /// <summary>Which star the arrival orbit's <c>REF</c> names (decision D5).</summary>
    public enum ArrivalReference
    {
        /// <summary>Kerbol, the root body: <c>REF = 0</c> (index 0 of <c>FlightGlobals.Bodies</c>).</summary>
        HomeStar = 0,

        /// <summary>The ProxyStar slot <c>PGSlot00</c>, which shows the destination: <c>REF</c> = that slot's body index.</summary>
        ProxyStar = 1,
    }

    /// <summary>
    /// The trip-kind decision for one trip (docs/p4-plan.md "What the pool does per trip", decisions D2 and D3), as plain
    /// data. Built by <see cref="Classify"/> from the vessel's system (its star: home when the vessel orbits Kerbol, the
    /// loaded system when it orbits the ProxyStar), the destination star and the loaded system. It does not depend on how
    /// the trip runs (in flight or through the Tracking Station, decision D1). Immutable.
    /// <para>The table, with L the loaded system and G another generated system:</para>
    /// <list type="table">
    /// <item>home → home, L → L: <see cref="TripKind.Refused"/> (same system).</item>
    /// <item>home → L, L → home: <see cref="TripKind.Insert"/>; a trip home keeps L loaded, so L's vessels stay.</item>
    /// <item>home → G, L → G: <see cref="TripKind.ParkReskinInsert"/>; L's vessels are parked (none when nothing is loaded).</item>
    /// </list>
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
        /// Refusal text when the vessel orbits a generated star that is not the loaded system. The plugin derives the
        /// vessel's system from the loaded system, so this means its inputs disagree; the trip is refused rather than guessed.
        /// </summary>
        public const string OriginNotLoadedReason = "The vessel's system is not the loaded system. Load it first.";

        private TripRoute(Vbid origin, Vbid destination, Vbid? loadedSystem, TripKind kind, string? refusalReason)
        {
            Origin = origin;
            Destination = destination;
            LoadedSystem = loadedSystem;
            Kind = kind;
            RefusalReason = refusalReason;
        }

        /// <summary>The vessel's system at departure (its star's VBID; <see cref="HomeSystem.Id"/> for Kerbol).</summary>
        public Vbid Origin { get; }

        /// <summary>The destination star.</summary>
        public Vbid Destination { get; }

        /// <summary>The system the pool shows at departure, or null when nothing generated is loaded.</summary>
        public Vbid? LoadedSystem { get; }

        public TripKind Kind { get; }

        /// <summary>Why the trip is refused (user-facing), or null when it is not.</summary>
        public string? RefusalReason { get; }

        public bool IsRefused => Kind == TripKind.Refused;
        public bool OriginIsHome => HomeSystem.IsHome(Origin);
        public bool DestinationIsHome => HomeSystem.IsHome(Destination);

        /// <summary>True when the pool is re-skinned to the destination.</summary>
        public bool Reskins => Kind == TripKind.ParkReskinInsert;

        /// <summary>
        /// The system whose vessels are parked before the re-skin (all of them except the traveller), or null when nothing is
        /// parked: Insert trips, and re-skins with nothing loaded.
        /// </summary>
        public Vbid? ParkedSystem => Reskins ? LoadedSystem : null;

        /// <summary>The system whose parked vessels are restored after the re-skin, or null for Insert trips.</summary>
        public Vbid? RestoredSystem => Reskins ? Destination : null;

        /// <summary>The loaded system after the trip (unchanged for Insert trips; null when nothing is loaded).</summary>
        public Vbid? LoadedAfter => IsRefused ? LoadedSystem : Reskins ? Destination : LoadedSystem;

        /// <summary>The star the arrival orbit's <c>REF</c> names: Kerbol for a trip home, the ProxyStar otherwise.</summary>
        public ArrivalReference ArrivalReference => DestinationIsHome ? ArrivalReference.HomeStar : ArrivalReference.ProxyStar;

        /// <summary>
        /// Decides the trip kind. <paramref name="origin"/> is the vessel's system (decision D3), <paramref name="destination"/>
        /// the destination star and <paramref name="loadedSystem"/> the loaded system (null when nothing generated is loaded,
        /// or pass <see cref="HomeSystem.Id"/>, which counts as nothing). Never throws for null ids other than the first two.
        /// </summary>
        public static TripRoute Classify(Vbid origin, Vbid destination, Vbid? loadedSystem)
        {
            if (origin == null) throw new ArgumentNullException(nameof(origin));
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            if (loadedSystem != null && HomeSystem.IsHome(loadedSystem)) loadedSystem = null;

            if (origin.Depth != 0) throw new ArgumentException("The origin must be a star (the vessel's system).", nameof(origin));
            if (destination.Depth != 0) return Refuse(origin, destination, loadedSystem, NotAStarReason);

            bool originHome = HomeSystem.IsHome(origin);
            bool destHome = HomeSystem.IsHome(destination);
            if (originHome && destHome) return Refuse(origin, destination, loadedSystem, SameSystemReason);
            if (destination.Seed != origin.Seed) return Refuse(origin, destination, loadedSystem, OtherGalaxyReason);
            if (!originHome && !origin.Equals(loadedSystem)) return Refuse(origin, destination, loadedSystem, OriginNotLoadedReason);
            if (origin.Equals(destination)) return Refuse(origin, destination, loadedSystem, SameSystemReason);

            // Home is never re-skinned (it is not on the pool), and the loaded system is already on it.
            TripKind kind = destHome || destination.Equals(loadedSystem) ? TripKind.Insert : TripKind.ParkReskinInsert;
            return new TripRoute(origin, destination, loadedSystem, kind, null);
        }

        private static TripRoute Refuse(Vbid origin, Vbid destination, Vbid? loaded, string reason) =>
            new TripRoute(origin, destination, loaded, TripKind.Refused, reason);

        public override string ToString() =>
            Kind + " " + Origin + " -> " + Destination + " (loaded " + (LoadedSystem?.ToString() ?? "none") + ")";
    }
}
