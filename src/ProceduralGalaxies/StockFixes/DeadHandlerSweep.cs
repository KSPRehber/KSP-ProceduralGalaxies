using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

namespace ProceduralGalaxies.StockFixes
{
    /// <summary>
    /// Stock leak (KSP 1.12.5): many stock components subscribe to <c>GameEvents</c> or to <c>TimingManager</c>'s update
    /// delegates and never unsubscribe when they are destroyed, so every scene change leaves them, and through them their
    /// parts, vessels and ProtoVessels, alive for the session. Found 2026-12-05 by the leak scan after the PartSet and
    /// CommNet fixes (<see cref="SceneSwitchLeaks"/>): over P4 trips the old flight scenes' vessels were held through
    /// <c>OnEVAConstructionMode</c> (part modules), <c>onDeltaVAppAtmosphereChanged</c> (delta-v stage data),
    /// <c>onVesselChange</c>, <c>onVesselReferenceTransformSwitch</c> and <c>TimingManager</c>'s late update (scaled-space
    /// vessel objects), about 70 MB of Mono heap per round of four trips. Our reload trips add scene changes, so players
    /// without KSP Community Fixes (whose MemoryLeaks patch sweeps the same way) would feel it more.
    /// <para>
    /// The sweep, run when a scene unloads: every <c>BaseGameEvent</c> in a static field of <c>GameEvents</c> or its nested
    /// classes loses the handlers whose owner (<c>originator</c>, or the delegate's target) is a destroyed Unity object; every
    /// <c>TimingManager</c> update delegate (the manager's and its <c>timing*</c> stages') loses the entries whose target is
    /// one. A destroyed object can never be called usefully, so this removes nothing that works. Our own code, written from
    /// the stock types (Assembly-CSharp:EventData.cs, EventVoid.cs, TimingManager.cs); harmless next to KSPCF, whose sweep
    /// then finds less.
    /// </para>
    /// </summary>
    internal static class DeadHandlerSweep
    {
        private static List<object> events;

        /// <summary>Removes dead handlers now. Main thread, between scenes. Returns (GameEvents entries, timing entries) removed.</summary>
        internal static (int Events, int Timing) Run()
        {
            int ev = 0, tm = 0;
            try
            {
                if (events == null) events = FindEvents();
                foreach (object e in events) ev += SweepEvent(e);
            }
            catch (Exception ex)
            {
                Log.Warn("Dead handler sweep (GameEvents) failed: " + ex.Message);
            }
            try
            {
                tm = SweepTiming();
            }
            catch (Exception ex)
            {
                Log.Warn("Dead handler sweep (TimingManager) failed: " + ex.Message);
            }
            return (ev, tm);
        }

        /// <summary>Every event object in a static field of GameEvents or its nested classes (they live for the session).</summary>
        private static List<object> FindEvents()
        {
            var found = new List<object>();
            var seen = new HashSet<object>();
            void Scan(Type t)
            {
                foreach (FieldInfo f in t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (!typeof(BaseGameEvent).IsAssignableFrom(f.FieldType) && !f.FieldType.IsSubclassOf(typeof(BaseGameEvent))) continue;
                    object v = f.GetValue(null);
                    if (v != null && seen.Add(v)) found.Add(v);
                }
                foreach (Type nested in t.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)) Scan(nested);
            }
            Scan(typeof(GameEvents));
            return found;
        }

        private static bool Dead(object o) => o is UnityEngine.Object uo && !ReferenceEquals(uo, null) && uo == null;

        private static int SweepEvent(object e)
        {
            // EventVoid and EventData<…>: a private List<EvtDelegate> "events"; each entry has public fields evt and originator.
            FieldInfo f = e.GetType().GetField("events", BindingFlags.Instance | BindingFlags.NonPublic);
            if (!(f?.GetValue(e) is IList list) || list.Count == 0) return 0;
            int removed = 0;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                object item = list[i];
                if (item == null) continue;
                Type it = item.GetType();
                object originator = it.GetField("originator")?.GetValue(item);
                object target = (it.GetField("evt")?.GetValue(item) as Delegate)?.Target;
                if (Dead(originator) || Dead(target))
                {
                    list.RemoveAt(i);
                    removed++;
                }
            }
            return removed;
        }

        private static int SweepTiming()
        {
            PropertyInfo instance = typeof(TimingManager).GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            object manager = instance?.GetValue(null, null);
            if (manager == null) return 0;
            var owners = new List<object> { manager };
            foreach (FieldInfo f in typeof(TimingManager).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                if (typeof(UnityEngine.Component).IsAssignableFrom(f.FieldType) && f.GetValue(manager) is object stage) owners.Add(stage);
            int removed = 0;
            foreach (object owner in owners)
                foreach (PropertyInfo p in owner.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (!typeof(Delegate).IsAssignableFrom(p.PropertyType) || !p.CanRead || !p.CanWrite || p.GetIndexParameters().Length > 0) continue;
                    if (!(p.GetValue(owner, null) is Delegate d)) continue;
                    Delegate kept = d;
                    foreach (Delegate part in d.GetInvocationList())
                        if (Dead(part.Target))
                        {
                            kept = Delegate.Remove(kept, part);
                            removed++;
                        }
                    if (!ReferenceEquals(kept, d)) p.SetValue(owner, kept, null);
                }
            return removed;
        }
    }
}
