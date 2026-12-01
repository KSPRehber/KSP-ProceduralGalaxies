namespace ProceduralGalaxies.Core.Determinism
{
    /// <summary>
    /// Version of the generation rules. Saves store the version they were created with.
    /// Bump it whenever any change alters generated output (tables, streams, formulas,
    /// default parameters), and regenerate the golden files.
    /// </summary>
    public static class GeneratorVersion
    {
        public const int Current = 2;
    }
}
