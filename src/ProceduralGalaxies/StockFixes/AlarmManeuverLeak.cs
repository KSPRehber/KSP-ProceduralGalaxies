using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace ProceduralGalaxies.StockFixes
{
    /// <summary>
    /// Stock leak (KSP 1.12.5): <c>AlarmTypeManeuver</c>'s constructor subscribes to <c>GameEvents.onManeuverAdded</c> and
    /// <c>onManeuverRemoved</c>, and nothing unsubscribes (Assembly-CSharp:AlarmTypeManeuver.cs, constructor). Every
    /// <c>AlarmClockScenario</c> makes one for its list of alarm types (<c>LoadTypes</c>, in every scene) and one per
    /// maneuver alarm it loads, so every scene leaves them subscribed for the session. Each keeps the maneuver nodes it
    /// listed (<c>nodes</c>, <c>maneuver</c>), and through their patched-conic solver the vessel they belong to, with its
    /// parts, ProtoVessel and CommNet node. Found 2026-12-12 (P4-1): each reload trip left its departing traveller alive,
    /// one Vessel per trip (the holder scan's path <c>GameEvents.onManeuverAdded.events[].originator.nodes[].solver
    /// .obtDriver.vessel</c>).
    /// <para>The alarm is a plain C# object, so <see cref="DeadHandlerSweep"/> (handlers of destroyed Unity objects) never
    /// drops it. Fix, when a scene unloads (<see cref="SceneSwitchLeaks"/>): drop the handlers whose owner is an
    /// <c>AlarmTypeManeuver</c> that the live <c>AlarmClockScenario</c> does not hold (in its alarms or its type list). The
    /// scenario is destroyed with its scene, so between scenes that is every one. An alarm a mod keeps outside the scenario
    /// would no longer refresh its node list when nodes change; stock keeps none.</para>
    /// </summary>
    internal static class AlarmManeuverLeak
    {
        /// <summary>Dev switch (POST /leak-fixes alarmManeuvers).</summary>
        internal static bool Enabled = true;

        /// <summary>Handlers removed so far, and by the last sweep, and kept by it (owned by the live scenario).</summary>
        internal static int Removed { get; private set; }
        internal static int LastRemoved { get; private set; }
        internal static int LastKept { get; private set; }

        private static readonly AccessTools.FieldRef<AlarmClockScenario, DictionaryValueList<Type, AlarmTypeBase>> TypeList =
            AccessTools.FieldRefAccess<AlarmClockScenario, DictionaryValueList<Type, AlarmTypeBase>>("alarmTypeList");

        /// <summary>Removes the handlers of maneuver alarms the live scenario does not hold. Main thread. Returns how many.</summary>
        internal static int Sweep(string why)
        {
            if (!Enabled) return 0;
            int removed = 0, kept = 0;
            try
            {
                HashSet<object> live = LiveAlarms();
                removed += Sweep(GameEvents.onManeuverAdded, live, ref kept);
                removed += Sweep(GameEvents.onManeuverRemoved, live, ref kept);
            }
            catch (Exception e)
            {
                Log.Warn("Maneuver alarm leak sweep failed (" + why + "): " + e.Message);
            }
            Removed += removed;
            LastRemoved = removed;
            LastKept = kept;
            if (removed > 0) Log.Info("Maneuver alarm leak sweep (" + why + "): removed " + removed + " handlers of old scenes' maneuver alarms, kept " + kept);
            return removed;
        }

        /// <summary>The alarm objects of the live AlarmClockScenario (none between scenes).</summary>
        private static HashSet<object> LiveAlarms()
        {
            var live = new HashSet<object>();
            AlarmClockScenario sc = AlarmClockScenario.Instance;
            if (sc == null) return live; // none, or destroyed with its scene
            if (sc.alarms != null)
                foreach (AlarmTypeBase a in sc.alarms.Values)
                    if (a != null) live.Add(a);
            DictionaryValueList<Type, AlarmTypeBase> types = TypeList(sc);
            if (types != null)
                foreach (AlarmTypeBase a in types.Values)
                    if (a != null) live.Add(a);
            return live;
        }

        private static int Sweep<T1, T2>(EventData<T1, T2> evt, HashSet<object> live, ref int kept)
        {
            // EventData<T1, T2>.events is private: a List<EvtDelegate>, each with public fields evt and originator (= the
            // handler's target), Assembly-CSharp:EventData.cs. Read by reflection, as DeadHandlerSweep does.
            FieldInfo eventsField = typeof(EventData<T1, T2>).GetField("events", BindingFlags.Instance | BindingFlags.NonPublic);
            if (!(eventsField?.GetValue(evt) is IList list)) return 0;
            int removed = 0;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                object item = list[i];
                if (item == null || !(item.GetType().GetField("originator")?.GetValue(item) is AlarmTypeManeuver alarm)) continue;
                if (live.Contains(alarm))
                {
                    kept++;
                    continue;
                }
                list.RemoveAt(i);
                removed++;
            }
            return removed;
        }
    }
}
