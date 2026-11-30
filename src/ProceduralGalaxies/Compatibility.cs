using System.Collections.Generic;
using System.Linq;

namespace ProceduralGalaxies
{
    /// <summary>
    /// Detects mods the design cannot coexist with (docs/research/00-SUMMARY.md):
    /// Kopernicus replaces the same planetary-system prefab we extend, and Principia fixes its
    /// body tree once per session, so it cannot follow re-skinned pool bodies.
    /// </summary>
    internal static class Compatibility
    {
        private static readonly Dictionary<string, string> Conflicts = new Dictionary<string, string>
        {
            { "Kopernicus", "Kopernicus replaces the planetary system that ProceduralGalaxies builds on." },
            { "ksp_plugin_adapter", "Principia cannot follow bodies that change at runtime." },
        };

        public static List<string> FindConflicts() =>
            AssemblyLoader.loadedAssemblies
                .Where(a => Conflicts.ContainsKey(a.name))
                .Select(a => a.name + ": " + Conflicts[a.name])
                .Distinct()
                .ToList();
    }
}
