using System;

// Namespace is deliberately not "ProceduralGalaxies.Physics": that would shadow UnityEngine.Physics
// (Physics.Raycast etc.) for every file in the ProceduralGalaxies.* namespaces.
namespace ProceduralGalaxies.PhysicsFixes
{
    /// <summary>
    /// Switches for the physics-safety ports. All default to on. Override with a node anywhere in GameData:
    /// <code>
    /// PG_PHYSICS
    /// {
    ///     disableFarColliders = true
    ///     preciseFloatingOrigin = true
    ///     clearStaleInverseRotation = true
    ///     eventOrderProbe = true
    /// }
    /// </code>
    /// Harmony patches are applied at Startup.Instantly, before GameDatabase exists, so every patch is always
    /// installed and checks its flag when it runs; a disabled flag falls through to stock behaviour.
    /// </summary>
    public static class PhysicsSettings
    {
        public const string NodeName = "PG_PHYSICS";

        private static bool loaded;
        private static bool disableFarColliders = true;
        private static bool preciseFloatingOrigin = true;
        private static bool clearStaleInverseRotation = true;
        private static bool eventOrderProbe = true;
        private static bool starPhysics = true;

        /// <summary>FarColliderGuard (research 02 Q6).</summary>
        public static bool DisableFarColliders { get { EnsureLoaded(); return disableFarColliders; } }

        /// <summary>Double-precision origin resets in PSystemSetup.Set* and FlightDriver.Start (research 02 Q1).</summary>
        public static bool PreciseFloatingOrigin { get { EnsureLoaded(); return preciseFloatingOrigin; } }

        /// <summary>Clear the outgoing dominant body's inverseRotation (research 02 Q4).</summary>
        public static bool ClearStaleInverseRotation { get { EnsureLoaded(); return clearStaleInverseRotation; } }

        /// <summary>"[PG event]" lines in KSP.log (00-SUMMARY §8 M1 step 6).</summary>
        public static bool EventOrderProbe { get { EnsureLoaded(); return eventOrderProbe; } }

        /// <summary>
        /// M2: the star a vessel's body orbits supplies its light, flux, heating and solar power (Stars/ActiveStar.cs).
        /// Off gives stock behaviour (Kerbol for everything). <see cref="StarPhysicsOverride"/> lets dev tools switch it
        /// at runtime for before/after measurements.
        /// </summary>
        public static bool StarPhysics { get { EnsureLoaded(); return StarPhysicsOverride ?? starPhysics; } }

        internal static bool? StarPhysicsOverride;

        /// <summary>Re-read the PG_PHYSICS node on next access (e.g. after a ModuleManager reload).</summary>
        public static void Invalidate() => loaded = false;

        private static void EnsureLoaded()
        {
            if (loaded) return;
            GameDatabase db = GameDatabase.Instance;
            if (db == null || !db.IsReady()) return; // keep defaults until the database is loaded
            loaded = true;
            try
            {
                foreach (ConfigNode node in db.GetConfigNodes(NodeName))
                {
                    node.TryGetValue("disableFarColliders", ref disableFarColliders);
                    node.TryGetValue("preciseFloatingOrigin", ref preciseFloatingOrigin);
                    node.TryGetValue("clearStaleInverseRotation", ref clearStaleInverseRotation);
                    node.TryGetValue("eventOrderProbe", ref eventOrderProbe);
                    node.TryGetValue("starPhysics", ref starPhysics);
                }
                Log.Info("Physics settings: disableFarColliders=" + disableFarColliders +
                         ", preciseFloatingOrigin=" + preciseFloatingOrigin +
                         ", clearStaleInverseRotation=" + clearStaleInverseRotation +
                         ", eventOrderProbe=" + eventOrderProbe + ", starPhysics=" + starPhysics);
            }
            catch (Exception e)
            {
                Log.Error("Reading " + NodeName + " failed, using defaults: " + e);
            }
        }
    }
}
