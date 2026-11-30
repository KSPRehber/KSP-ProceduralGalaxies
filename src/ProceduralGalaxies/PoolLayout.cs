namespace ProceduralGalaxies
{
    /// <summary>
    /// Layout of the body pool appended to the stock system at PSystemSpawn (milestone M1).
    /// Saves record the version; any change to slot count or order must bump it, because vessel
    /// ORBIT nodes reference bodies by flightGlobalsIndex.
    /// </summary>
    internal static class PoolLayout
    {
        /// <summary>0 = no pool yet (P0). M1 introduces version 1.</summary>
        public const int Version = 0;
    }
}
