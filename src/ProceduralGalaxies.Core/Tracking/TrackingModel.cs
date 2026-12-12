using System;
using System.Collections.Generic;

namespace ProceduralGalaxies.Core.Tracking
{
    /// <summary>
    /// Where a star's system is for KSP: Kerbol's (always loaded), loaded by the body pool, or parked in the save. <c>Space</c>:
    /// a star not in KSP that live ships in deep space are near (drifters, flying plan step 4).
    /// </summary>
    public enum StarPlace
    {
        Home = 0,
        Loaded = 1,
        Parked = 2,
        Space = 3,
    }

    /// <summary>The Tracking Station list's scope buttons: every vessel, the ones KSP has live, or the parked ones.</summary>
    public enum TrackingScope
    {
        All = 0,
        InKsp = 1,
        Parked = 2,
    }

    /// <summary>A star section of the Tracking Station list (docs/double-pool-plan.md step 4b).</summary>
    public sealed class TrackedStar
    {
        /// <param name="key">The star's VBID text (Kerbol's is <c>HomeSystem.Id(seed)</c>).</param>
        /// <param name="name">Display name.</param>
        /// <param name="place">Home, loaded or parked.</param>
        /// <param name="leftUt">For a parked system, the UT its vessels were parked at (it left KSP then); NaN when unknown or not parked.</param>
        /// <param name="loadOrder">Orders loaded systems among themselves (the pool group); 0 otherwise.</param>
        public TrackedStar(string key, string name, StarPlace place, double leftUt = double.NaN, int loadOrder = 0)
        {
            Key = key ?? throw new ArgumentNullException(nameof(key));
            Name = name ?? key;
            Place = place;
            LeftUt = leftUt;
            LoadOrder = loadOrder;
        }

        public string Key { get; }
        public string Name { get; }
        public StarPlace Place { get; }
        public double LeftUt { get; }
        public int LoadOrder { get; }
    }

    /// <summary>A planet, moon or star that vessels are at, under its star.</summary>
    public sealed class TrackedBody
    {
        private static readonly int[] NoOrder = new int[0];

        /// <param name="key">The body's VBID text, or <c>stock/&lt;bodyName&gt;</c> for Kerbol's bodies.</param>
        /// <param name="starKey">Its star's key.</param>
        /// <param name="name">Display name.</param>
        /// <param name="order">Its place in the system: empty for the star, [planet] for a planet, [planet, moon] for a moon.</param>
        public TrackedBody(string key, string starKey, string name, int[]? order)
        {
            Key = key ?? throw new ArgumentNullException(nameof(key));
            StarKey = starKey ?? throw new ArgumentNullException(nameof(starKey));
            Name = name ?? key;
            Order = order ?? NoOrder;
        }

        public string Key { get; }
        public string StarKey { get; }
        public string Name { get; }
        public int[] Order { get; }
    }

    /// <summary>One vessel of the list, live or parked, with its text already built.</summary>
    public sealed class TrackedVessel
    {
        /// <param name="key">The vessel's pid (32 hex digits); unique across live and parked vessels.</param>
        /// <param name="name">Display name.</param>
        /// <param name="vesselType">KSP's <c>VesselType</c> as an int (<see cref="TrackingTypes"/>).</param>
        /// <param name="starKey">Its star's key.</param>
        /// <param name="bodyKey">Its body's key.</param>
        /// <param name="parked">True when it is parked in the save rather than live in KSP.</param>
        /// <param name="status">The status line ("Orbiting Kerbin", or "Parked · Landed at ..." for a parked one).</param>
        /// <param name="typeShown">False when KSP's vessel-type toggles hide it.</param>
        /// <param name="tag">The plugin's object for it (a Vessel or a parked VESSEL node); opaque here.</param>
        public TrackedVessel(string key, string name, int vesselType, string starKey, string bodyKey, bool parked, string status, bool typeShown,
            object? tag = null)
        {
            Key = key ?? throw new ArgumentNullException(nameof(key));
            Name = name ?? "";
            VesselType = vesselType;
            StarKey = starKey ?? throw new ArgumentNullException(nameof(starKey));
            BodyKey = bodyKey ?? throw new ArgumentNullException(nameof(bodyKey));
            Parked = parked;
            Status = status ?? "";
            TypeShown = typeShown;
            Tag = tag;
        }

        public string Key { get; }
        public string Name { get; }
        public int VesselType { get; }
        public string StarKey { get; }
        public string BodyKey { get; }
        public bool Parked { get; }
        public string Status { get; }
        public bool TypeShown { get; }
        public object? Tag { get; }
    }

    /// <summary>The header's filters: a star (null = all), a planet or moon (null = all) and the scope.</summary>
    public sealed class TrackingFilter : IEquatable<TrackingFilter>
    {
        public static readonly TrackingFilter All = new TrackingFilter(null, null, TrackingScope.All);

        public TrackingFilter(string? starKey, string? bodyKey, TrackingScope scope)
        {
            StarKey = starKey;
            BodyKey = bodyKey;
            Scope = scope;
        }

        public string? StarKey { get; }
        public string? BodyKey { get; }
        public TrackingScope Scope { get; }

        public TrackingFilter WithStar(string? starKey) => new TrackingFilter(starKey, starKey == StarKey ? BodyKey : null, Scope);
        public TrackingFilter WithBody(string? bodyKey) => new TrackingFilter(StarKey, bodyKey, Scope);
        public TrackingFilter WithScope(TrackingScope scope) => new TrackingFilter(StarKey, BodyKey, scope);

        public bool Equals(TrackingFilter? other) =>
            other is not null && string.Equals(StarKey, other.StarKey, StringComparison.Ordinal) &&
            string.Equals(BodyKey, other.BodyKey, StringComparison.Ordinal) && Scope == other.Scope;

        public override bool Equals(object? obj) => Equals(obj as TrackingFilter);

        public override int GetHashCode() =>
            ((StarKey == null ? 0 : StringComparer.Ordinal.GetHashCode(StarKey)) * 31 +
             (BodyKey == null ? 0 : StringComparer.Ordinal.GetHashCode(BodyKey))) * 31 + (int)Scope;
    }

    public enum TrackingRowKind
    {
        Star = 0,
        Body = 1,
        Vessel = 2,
    }

    /// <summary>One row of the flattened tree: a star bar, a body label or a vessel.</summary>
    public sealed class TrackingRow
    {
        internal TrackingRow(TrackingRowKind kind, TrackedStar star, TrackedBody? body, TrackedVessel? vessel, string title, string detail, int count)
        {
            Kind = kind;
            Star = star;
            Body = body;
            Vessel = vessel;
            Title = title;
            Detail = detail;
            Count = count;
        }

        public TrackingRowKind Kind { get; }
        public TrackedStar Star { get; }
        public TrackedBody? Body { get; }
        public TrackedVessel? Vessel { get; }

        /// <summary>Star or body name, or the vessel's name.</summary>
        public string Title { get; }

        /// <summary>The star's tag ("home", "in KSP", "parked, left KSP 2 h ago"), the vessel's status, or "" for a body.</summary>
        public string Detail { get; }

        /// <summary>Vessels shown under a star or body row; 0 for a vessel row.</summary>
        public int Count { get; }
    }

    /// <summary>A choice of a header picker: a star, or a planet or moon.</summary>
    public sealed class TrackingOption
    {
        public TrackingOption(string key, string label)
        {
            Key = key;
            Label = label;
        }

        public string Key { get; }
        public string Label { get; }
    }

    /// <summary>What the list shows for one filter: the rows, the pickers' choices and counts.</summary>
    public sealed class TrackingView
    {
        internal TrackingView(List<TrackingRow> rows, List<TrackingOption> starOptions, List<TrackingOption> bodyOptions, int shown, int total)
        {
            Rows = rows;
            StarOptions = starOptions;
            BodyOptions = bodyOptions;
            ShownVessels = shown;
            TotalVessels = total;
        }

        public IReadOnlyList<TrackingRow> Rows { get; }

        /// <summary>Stars that have any vessel, in list order.</summary>
        public IReadOnlyList<TrackingOption> StarOptions { get; }

        /// <summary>Bodies with any vessel, of the filter's star (or of every star when none is picked), in list order.</summary>
        public IReadOnlyList<TrackingOption> BodyOptions { get; }

        /// <summary>Vessel rows shown.</summary>
        public int ShownVessels { get; }

        /// <summary>Every vessel given, before any filter.</summary>
        public int TotalVessels { get; }
    }
}
