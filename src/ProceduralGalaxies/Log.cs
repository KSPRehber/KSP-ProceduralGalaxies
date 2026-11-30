using UnityEngine;

namespace ProceduralGalaxies
{
    /// <summary>KSP.log helpers with a greppable prefix.</summary>
    internal static class Log
    {
        private const string Prefix = "[ProceduralGalaxies] ";

        public static void Info(string message) => Debug.Log(Prefix + message);

        public static void Warn(string message) => Debug.LogWarning(Prefix + message);

        public static void Error(string message) => Debug.LogError(Prefix + message);
    }
}
