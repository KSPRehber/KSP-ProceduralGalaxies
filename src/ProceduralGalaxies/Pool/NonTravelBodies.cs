using System.Globalization;
using ProceduralGalaxies.Core.Ksp;

namespace ProceduralGalaxies.Pool
{
    /// <summary>
    /// Bodies in KSP's body list that are not places to go (owner, 2026-12-08): the invisible root <c>PGOrigin</c> and every
    /// pool slot that is parked: unused slots of a loaded system and every slot of a group showing no system. They must stay
    /// in <c>FlightGlobals.Bodies</c> (saves reference bodies by index), so lists that offer bodies to the player or to
    /// other mods filter them with <see cref="Is"/>: the cheat menu (<c>StockFixes/CheatMenuBodies</c>), Blueshift
    /// (<c>Compat/BlueshiftBodies</c>) and MechJeb (<c>Compat/MechJebBodies</c>). Parked slots also get a display name that
    /// says what they are (<see cref="UnusedName"/>), set by <see cref="BodyReskinner.Park"/>; a slot that shows a system
    /// again gets its body's name back from the apply. Main thread only.
    /// </summary>
    internal static class NonTravelBodies
    {
        /// <summary>True for the root and for parked pool slots. Null and stock bodies: false.</summary>
        internal static bool Is(CelestialBody body)
        {
            if (body == null) return false;
            if (OriginRoot.IsOrigin(body)) return true;
            PoolSlot slot = PoolRegistry.Find(body);
            return slot != null && slot.IsParked;
        }

        /// <summary>The display name of a parked slot: "PG unused slot 03" for PGSlot03, "PG unused slot 41" for PGSlot41.</summary>
        internal static string UnusedName(SlotDefinition definition) => "PG unused slot " + definition.Slot.ToString("00", CultureInfo.InvariantCulture) + "^N";
    }
}
