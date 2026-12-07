using System;

namespace ProceduralGalaxies.Core.Tracking
{
    /// <summary>A vessel's situation as a parked VESSEL node writes it (<c>sit = ORBITING</c>), KSP's <c>Vessel.Situations</c>.</summary>
    public enum TrackingSituation
    {
        Unknown = 0,
        Landed,
        Splashed,
        Prelaunch,
        Flying,
        SubOrbital,
        Orbiting,
        Escaping,
        Docked,
    }

    /// <summary>
    /// Stock's vessel-type rules, mirrored for parked vessels (which have no <c>Vessel</c> to ask). Values are KSP 1.12.5's
    /// <c>VesselType</c>, <c>MapViewFiltering.VesselTypeFilter</c> and <c>DiscoveryLevels</c> (decompile: VesselType.cs,
    /// MapViewFiltering.checkAgainstFilter, DiscoveryLevels.cs).
    /// </summary>
    public static class TrackingTypes
    {
        // VesselType
        public const int Debris = 0, SpaceObject = 1, Unknown = 2, Probe = 3, Relay = 4, Rover = 5, Lander = 6, Ship = 7, Plane = 8,
            Station = 9, Base = 10, Eva = 11, Flag = 12, DeployedScienceController = 13, DeployedSciencePart = 14, DroppedPart = 15,
            DeployedGroundPart = 16;

        // MapViewFiltering.VesselTypeFilter bits
        public const int FilterDebris = 1, FilterUnknown = 2, FilterSpaceObjects = 4, FilterProbes = 8, FilterRovers = 0x10,
            FilterLanders = 0x20, FilterShips = 0x40, FilterStations = 0x80, FilterBases = 0x100, FilterEvas = 0x200, FilterFlags = 0x400,
            FilterPlane = 0x800, FilterRelay = 0x1000, FilterDeployedScienceController = 0x4000;

        // DiscoveryLevels
        public const int DiscoveryStateVectors = 8, DiscoveryAppearance = 0x10, DiscoveryOwned = -1;

        /// <summary>
        /// Whether stock's type toggles show a vessel of <paramref name="vesselType"/> (stock's <c>checkAgainstFilter</c>): an
        /// object whose appearance is unknown counts as Unknown; deployed science parts never show; any type the filter has no
        /// bit for counts as Unknown.
        /// </summary>
        public static bool Shows(int vesselType, bool appearanceKnown, int filter)
        {
            int type = appearanceKnown ? vesselType : Unknown;
            switch (type)
            {
                case Debris: return (filter & FilterDebris) != 0;
                case SpaceObject: return (filter & FilterSpaceObjects) != 0;
                case Probe: return (filter & FilterProbes) != 0;
                case Rover: return (filter & FilterRovers) != 0;
                case Lander: return (filter & FilterLanders) != 0;
                case Ship: return (filter & FilterShips) != 0;
                case Station: return (filter & FilterStations) != 0;
                case Base: return (filter & FilterBases) != 0;
                case Eva: return (filter & FilterEvas) != 0;
                case Flag: return (filter & FilterFlags) != 0;
                case Plane: return (filter & FilterPlane) != 0;
                case Relay: return (filter & FilterRelay) != 0;
                case DeployedSciencePart: return false;
                case DeployedScienceController: return (filter & FilterDeployedScienceController) != 0;
                default: return (filter & FilterUnknown) != 0;
            }
        }

        /// <summary>Stock lists only objects whose state vectors are known (<c>SpaceTracking.buildVesselsList</c>).</summary>
        public static bool Tracked(int discoveryState) => discoveryState == DiscoveryOwned || (discoveryState & DiscoveryStateVectors) != 0;

        /// <summary>Whether an object's appearance (its type) is known.</summary>
        public static bool AppearanceKnown(int discoveryState) => discoveryState == DiscoveryOwned || (discoveryState & DiscoveryAppearance) != 0;

        /// <summary>
        /// Counted by the galaxy map's vessel counts: craft, EVAs, flags, deployed science controllers and unknown objects;
        /// not debris, space objects or the parts stock never lists on their own (deployed science and ground parts, dropped
        /// parts).
        /// </summary>
        public static bool CountsOnMap(int vesselType) =>
            vesselType != Debris && vesselType != SpaceObject && vesselType != DeployedSciencePart && vesselType != DroppedPart &&
            vesselType != DeployedGroundPart;

        /// <summary>Reads a VESSEL node's <c>sit</c> value (stock writes the enum name; an int is accepted too).</summary>
        public static TrackingSituation ParseSituation(string? sit)
        {
            if (string.IsNullOrEmpty(sit)) return TrackingSituation.Unknown;
            switch (sit!.Trim().ToUpperInvariant())
            {
                case "LANDED": case "1": return TrackingSituation.Landed;
                case "SPLASHED": case "2": return TrackingSituation.Splashed;
                case "PRELAUNCH": case "4": return TrackingSituation.Prelaunch;
                case "FLYING": case "8": return TrackingSituation.Flying;
                case "SUB_ORBITAL": case "16": return TrackingSituation.SubOrbital;
                case "ORBITING": case "32": return TrackingSituation.Orbiting;
                case "ESCAPING": case "64": return TrackingSituation.Escaping;
                case "DOCKED": case "128": return TrackingSituation.Docked;
                default: return TrackingSituation.Unknown;
            }
        }

        /// <summary>Reads a VESSEL node's <c>type</c> value (the <c>VesselType</c> name, or its int); Unknown when unreadable.</summary>
        public static int ParseVesselType(string? type)
        {
            if (string.IsNullOrEmpty(type)) return Unknown;
            string t = type!.Trim();
            if (int.TryParse(t, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int n))
                return n >= Debris && n <= DeployedGroundPart ? n : Unknown;
            for (int i = 0; i < Names.Length; i++)
                if (string.Equals(Names[i], t, StringComparison.OrdinalIgnoreCase)) return i;
            return Unknown;
        }

        private static readonly string[] Names =
        {
            "Debris", "SpaceObject", "Unknown", "Probe", "Relay", "Rover", "Lander", "Ship", "Plane", "Station", "Base", "EVA", "Flag",
            "DeployedScienceController", "DeployedSciencePart", "DroppedPart", "DeployedGroundPart",
        };
    }
}
