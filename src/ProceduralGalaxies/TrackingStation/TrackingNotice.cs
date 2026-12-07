using UnityEngine;

namespace ProceduralGalaxies.TrackingStation
{
    /// <summary>
    /// Shows a Tracking Station notice again once flight has loaded: Fly on a parked vessel loads its system and starts flight
    /// at once, so the notice posted in the Tracking Station ("X left KSP; its N vessels are parked ...") goes with that scene.
    /// A notice set more than two minutes before this flight scene started is dropped (that Fly did not lead here).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    internal sealed class TrackingNotice : MonoBehaviour
    {
        private const float MaxAgeSeconds = 120, ShowAfterSeconds = 2;

        private static string pending;
        private static float setAt;
        private float startedAt;

        internal static void Set(string text)
        {
            pending = text;
            setAt = Time.realtimeSinceStartup;
        }

        private void Start()
        {
            startedAt = Time.realtimeSinceStartup;
            if (pending != null && startedAt - setAt > MaxAgeSeconds) pending = null;
            if (pending == null) enabled = false;
        }

        private void Update()
        {
            // After the loading screen and the first frames of flight, so the message is seen.
            if (pending == null || Time.realtimeSinceStartup - startedAt < ShowAfterSeconds || !FlightGlobals.ready) return;
            ScreenMessages.PostScreenMessage(pending, 8, ScreenMessageStyle.UPPER_CENTER);
            pending = null;
            enabled = false;
        }
    }
}
