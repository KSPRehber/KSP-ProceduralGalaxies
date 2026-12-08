#if PG_AGENT_BRIDGE
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// Dev only: times every Unity message method (Update, LateUpdate, FixedUpdate, OnGUI, OnPreCull, OnWillRenderObject,
    /// OnRenderObject) of the MonoBehaviours in chosen assemblies, by a Harmony prefix and postfix on each, to find what a
    /// loaded second system costs per frame (docs/double-pool-plan.md step 6, the frame-time budget). KSP is a release
    /// player, so Unity's profiler is not available.
    /// <list type="bullet">
    /// <item>POST /perf/methods {action: start, assemblies?: "ProceduralGalaxies,Assembly-CSharp"}: patches, then counts from
    /// the next frame. Patching several thousand methods takes seconds; a method Harmony cannot patch is skipped and counted.
    /// </item>
    /// <item>GET /perf/methods {top?, sort?}: per method, by time (or with sort=max by its longest call): calls, ms per frame,
    /// µs per call, the longest call and its frame, over the frames since start (or since the last reset); the sum of the
    /// timed ms per frame. Nested calls count in both.</item>
    /// <item>POST /perf/methods {action: report, top?}: the same as GET. {action: reset}: zeroes the counters, patches kept.
    /// {action: stop}: unpatches.</item>
    /// </list>
    /// Also GET/POST /dormant {enabled}: the dormant-groups switch (Pool/DormantGroups.cs), for A/B frame times.
    /// The timing adds a few hundred ns per call: compare loaded against empty with the timer on in both.
    /// </summary>
    internal static class MethodTimer
    {
        private const string HarmonyId = "ProceduralGalaxies.Dev.MethodTimer";
        private static readonly string[] Messages = { "Update", "LateUpdate", "FixedUpdate", "OnGUI", "OnPreCull", "OnWillRenderObject", "OnRenderObject" };

        private static Harmony harmony;
        private static readonly Dictionary<MethodBase, int> Index = new Dictionary<MethodBase, int>();
        private static readonly List<MethodBase> Methods = new List<MethodBase>();
        private static long[] ticks = new long[0];
        private static long[] maxTicks = new long[0];
        private static int[] maxFrame = new int[0];
        private static int[] calls = new int[0];
        private static int startFrame, skipped;
        private static double patchMs;
        private static string assembliesUsed;

        public static object Dispatch(string method, string path, IDictionary<string, object> body)
        {
            if (path == "/dormant") return Dormant(method, body);
            if (path != "/perf/methods") return null;
            if (method == "GET") return Report(body);
            if (method != "POST") return null;
            string action = Str(body, "action") ?? "start";
            switch (action)
            {
                case "start": return Start(Str(body, "assemblies") ?? "ProceduralGalaxies,Assembly-CSharp");
                case "report": return Report(body);
                case "reset": Reset(); return Report(body);
                case "stop": Stop(); return new Dictionary<string, object> { { "ok", true }, { "stopped", true } };
                default: return new Dictionary<string, object> { { "ok", false }, { "reason", "action must be start, reset or stop" } };
            }
        }

        private static object Start(string assemblies)
        {
            Stop();
            var sw = Stopwatch.StartNew();
            harmony = new Harmony(HarmonyId);
            var names = new HashSet<string>(assemblies.Split(',').Select(a => a.Trim()).Where(a => a.Length > 0));
            var pre = new HarmonyMethod(typeof(MethodTimer).GetMethod(nameof(Pre), BindingFlags.Static | BindingFlags.NonPublic));
            var post = new HarmonyMethod(typeof(MethodTimer).GetMethod(nameof(Post), BindingFlags.Static | BindingFlags.NonPublic));
            skipped = 0;
            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (!names.Contains(asm.GetName().Name)) continue;
                Type[] types;
                try { types = asm.GetTypes(); }
                catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); }
                foreach (Type t in types)
                {
                    if (t == typeof(MethodTimer) || t.IsGenericTypeDefinition || t.ContainsGenericParameters || !typeof(MonoBehaviour).IsAssignableFrom(t)) continue;
                    foreach (string m in Messages)
                    {
                        MethodInfo mi = t.GetMethod(m, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
                        if (mi == null || mi.IsAbstract || mi.GetMethodBody() == null || Index.ContainsKey(mi)) continue;
                        try
                        {
                            Index[mi] = Methods.Count;
                            Methods.Add(mi);
                            harmony.Patch(mi, pre, post);
                        }
                        catch (Exception)
                        {
                            Index.Remove(mi);
                            Methods.RemoveAt(Methods.Count - 1);
                            skipped++;
                        }
                    }
                }
            }
            ticks = new long[Methods.Count];
            maxTicks = new long[Methods.Count];
            maxFrame = new int[Methods.Count];
            calls = new int[Methods.Count];
            patchMs = sw.Elapsed.TotalMilliseconds;
            assembliesUsed = string.Join(",", names.ToArray());
            Reset();
            Log.Info("MethodTimer: patched " + Methods.Count + " methods (" + skipped + " skipped) in " + patchMs.ToString("F0", CultureInfo.InvariantCulture) + " ms");
            return new Dictionary<string, object> { { "ok", true }, { "patched", Methods.Count }, { "skipped", skipped }, { "patchMs", patchMs }, { "assemblies", assembliesUsed } };
        }

        /// <summary>
        /// GET /dormant: whether dormant groups are on, each group's state, components switched off, scaled renderers hidden
        /// (R13) and where each asleep body's scaled object is. POST {enabled, hideRenderers}.
        /// </summary>
        private static object Dormant(string method, IDictionary<string, object> body)
        {
            if (method == "POST")
            {
                string e = Str(body, "enabled");
                if (e != null) Pool.DormantGroups.Enabled = e == "true" || e == "1";
                string h = Str(body, "hideRenderers");
                if (h != null)
                {
                    Pool.DormantGroups.HideRenderers = h == "true" || h == "1";
                    Pool.DormantGroups.WakeAll(); // sleeps again next frame with the new setting
                }
            }
            var groups = new List<object>();
            for (int g = 0; g < Pool.PoolRegistry.GroupCount; g++) groups.Add(Pool.DormantGroups.IsDormant(g));
            return new Dictionary<string, object>
            {
                { "ok", true }, { "enabled", Pool.DormantGroups.Enabled }, { "hideRenderers", Pool.DormantGroups.HideRenderers },
                { "dormant", groups }, { "asleep", Pool.DormantGroups.AsleepCount }, { "hidden", Pool.DormantGroups.HiddenCount },
                { "frozen", Pool.DormantGroups.FrozenReport() },
            };
        }

        private static void Reset()
        {
            Array.Clear(ticks, 0, ticks.Length);
            Array.Clear(maxTicks, 0, maxTicks.Length);
            Array.Clear(maxFrame, 0, maxFrame.Length);
            Array.Clear(calls, 0, calls.Length);
            startFrame = Time.frameCount;
        }

        private static void Stop()
        {
            if (harmony != null)
            {
                try { harmony.UnpatchAll(HarmonyId); }
                catch (Exception e) { Log.Warn("MethodTimer: unpatch threw: " + e.Message); }
            }
            harmony = null;
            Index.Clear();
            Methods.Clear();
            ticks = new long[0];
            maxTicks = new long[0];
            maxFrame = new int[0];
            calls = new int[0];
        }

        private static void Pre(out long __state) => __state = Stopwatch.GetTimestamp();

        private static void Post(long __state, MethodBase __originalMethod)
        {
            if (!Index.TryGetValue(__originalMethod, out int i) || i >= ticks.Length) return;
            long d = Stopwatch.GetTimestamp() - __state;
            ticks[i] += d;
            calls[i]++;
            if (d > maxTicks[i])
            {
                maxTicks[i] = d;
                maxFrame[i] = Time.frameCount;
            }
        }

        private static object Report(IDictionary<string, object> body)
        {
            int frames = Math.Max(1, Time.frameCount - startFrame);
            int top = (int)Num(body, "top", 400);
            double tickMs = 1000.0 / Stopwatch.Frequency;
            var rows = new List<(int i, double ms)>();
            double total = 0;
            for (int i = 0; i < Methods.Count; i++)
            {
                if (calls[i] == 0) continue;
                double ms = ticks[i] * tickMs;
                total += ms;
                rows.Add((i, ms));
            }
            if (Str(body, "sort") == "max") rows.Sort((a, b) => maxTicks[b.i].CompareTo(maxTicks[a.i]));
            else rows.Sort((a, b) => b.ms.CompareTo(a.ms));
            var list = new List<object>();
            foreach (var r in rows.Take(top))
            {
                MethodBase m = Methods[r.i];
                list.Add(new Dictionary<string, object>
                {
                    { "method", m.DeclaringType.FullName + "." + m.Name },
                    { "assembly", m.DeclaringType.Assembly.GetName().Name },
                    { "calls", calls[r.i] },
                    { "callsPerFrame", calls[r.i] / (double)frames },
                    { "msPerFrame", r.ms / frames },
                    { "usPerCall", r.ms * 1000.0 / calls[r.i] },
                    { "maxMs", maxTicks[r.i] * tickMs }, { "maxFrame", maxFrame[r.i] },
                });
            }
            return new Dictionary<string, object>
            {
                { "ok", true }, { "patched", Methods.Count }, { "skipped", skipped }, { "assemblies", assembliesUsed }, { "frames", frames },
                { "frameNow", Time.frameCount },
                { "timedMsPerFrame", total / frames }, { "methodsCalled", rows.Count }, { "rows", list },
            };
        }

        private static string Str(IDictionary<string, object> body, string key) =>
            body != null && body.TryGetValue(key, out object v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

        private static double Num(IDictionary<string, object> body, string key, double fallback)
        {
            string s = Str(body, key);
            return s != null && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : fallback;
        }
    }
}
#endif
