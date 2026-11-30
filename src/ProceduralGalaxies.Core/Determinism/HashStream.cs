namespace ProceduralGalaxies.Core.Determinism
{
    /// <summary>
    /// Stream identifiers, one per generated attribute. Values are part of the determinism
    /// contract: never renumber or reuse one. Append new streams at the end.
    /// </summary>
    public enum HashStream : ulong
    {
        SectorStarCount = 1,
        SectorStarCountRounding = 2,
        StarPositionX = 10,
        StarPositionY = 11,
        StarPositionZ = 12,
        StarMass = 13,
        StarSystemSeed = 14,
    }
}
