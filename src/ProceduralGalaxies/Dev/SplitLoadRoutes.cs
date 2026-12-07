#if PG_AGENT_BRIDGE
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using ProceduralGalaxies.Swap;

namespace ProceduralGalaxies.Dev
{
    /// <summary>
    /// Dev routes for the split load (docs/double-pool-plan.md step 7, <see cref="SplitLoad"/>; driven by tools/ingame/dpool.py
    /// split). Dev only (agent-bridge build). Refusals are <c>{ok:false, reason}</c>.
    /// <list type="bullet">
    /// <item>GET /split-load: the switch, the budget, and the running job and the last one: state (its step), slots done of
    /// total, frames, work per frame (ms, every frame), the longest frame of work and where, the longest frame interval while
    /// it ran, the wall time, the terrain worker's time, parked, restored, spheres reset, hidden slots, whether the active
    /// vessel was ever packed, saves refused and saves written during it, and its outcome (as POST /gmap/load replies).</item>
    /// <item>POST /split-load {mode: split | oneframe, budgetMs, delayFrames, textureWorkers, texturesPerFrame, scratchPool}: the
    /// switch (oneframe: loads in one frame, as before step 7), the work per frame, idle frames after each step (a test
    /// stretches a job with it), texture jobs built at once and texture pieces applied a
    /// frame (<c>ScaledLooks</c>). Not saved. GET also gives the collector's mode and the texture queue.</item>
    /// <item>POST /split-load/try-save {}: while a split load runs in flight only (refused otherwise, so it never saves): stock's
    /// quicksave (<c>QuickSaveLoad.QuickSave</c>, what F5 calls), whether it was refused and whether quicksave.sfs changed;
    /// and what stock's clear-to-save says now (the autosave and the ways out of flight ask it), with its message.</item>
    /// </list>
    /// Loads are started by POST /gmap/load {star, split: true} (MapProbe).
    /// </summary>
    internal static class SplitLoadRoutes
    {
        public static object Dispatch(string method, string path, IDictionary<string, object> body)
        {
            string key = method + " " + path;
            try
            {
                switch (key)
                {
                    case "GET /split-load": return Status();
                    case "POST /split-load": return Set(body);
                    case "POST /split-load/try-save": return TrySave();
                    default: return null;
                }
            }
            catch (Exception e)
            {
                Log.Error("Split load route " + key + " threw: " + e);
                return Refuse(e.GetType().Name + ": " + e.Message);
            }
        }

        private static Dictionary<string, object> Status()
        {
            var d = new Dictionary<string, object>
            {
                { "ok", true }, { "mode", SplitLoad.Enabled ? "split" : "oneframe" }, { "budgetMs", SplitLoad.BudgetMs },
                { "delayFrames", SplitLoad.DelayFrames }, { "busy", SplitLoad.Busy }, { "loadingGroup", SplitLoad.LoadingGroup },
                { "whyNot", SplitLoad.WhyNot() }, { "scene", HighLogic.LoadedScene.ToString() },
            };
            d["textures"] = new Dictionary<string, object>
            {
                { "workers", Pool.ScaledLooks.MaxWorkers }, { "perFrame", Pool.ScaledLooks.AppliesPerFrame }, { "running", Pool.ScaledLooks.RunningJobs },
                { "waiting", Pool.ScaledLooks.WaitingJobs }, { "finished", Pool.ScaledLooks.FinishedJobs },
                { "scratchHeldMB", Core.Imaging.Buffers.HeldBytes / (1024.0 * 1024.0) }, { "scratchReused", Core.Imaging.Buffers.Reused },
                { "scratchMade", Core.Imaging.Buffers.Made }, { "scratchPool", Core.Imaging.Buffers.Enabled },
            };
            d["collections"] = GC.CollectionCount(0);
            d["gcMode"] = UnityEngine.Scripting.GarbageCollector.GCMode.ToString();
            d["gcIncremental"] = UnityEngine.Scripting.GarbageCollector.isIncremental;
            d["job"] = Describe(SplitLoad.Current);
            d["last"] = Describe(SplitLoad.Last);
            return d;
        }

        private static object Set(IDictionary<string, object> body)
        {
            string mode = Str(body, "mode");
            if (mode != null)
            {
                if (mode == "split") SplitLoad.Enabled = true;
                else if (mode == "oneframe") SplitLoad.Enabled = false;
                else return Refuse("mode must be split or oneframe.");
            }
            if (Str(body, "budgetMs") != null)
            {
                if (!double.TryParse(Str(body, "budgetMs"), NumberStyles.Float, CultureInfo.InvariantCulture, out double ms) || ms < 0 || ms > 1000)
                    return Refuse("budgetMs must be 0 to 1000.");
                SplitLoad.BudgetMs = ms;
            }
            if (Str(body, "delayFrames") != null)
            {
                if (!int.TryParse(Str(body, "delayFrames"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) || n < 0 || n > 600)
                    return Refuse("delayFrames must be 0 to 600.");
                SplitLoad.DelayFrames = n;
            }
            if (Str(body, "scratchPool") != null) Core.Imaging.Buffers.Enabled = Str(body, "scratchPool") == "true";
            if (Str(body, "textureWorkers") != null)
            {
                if (!int.TryParse(Str(body, "textureWorkers"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) || n < 0 || n > 64)
                    return Refuse("textureWorkers must be 0 (no limit) to 64.");
                Pool.ScaledLooks.MaxWorkers = n;
            }
            if (Str(body, "texturesPerFrame") != null)
            {
                if (!int.TryParse(Str(body, "texturesPerFrame"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) || n < 0 || n > 64)
                    return Refuse("texturesPerFrame must be 0 (all) to 64.");
                Pool.ScaledLooks.AppliesPerFrame = n;
            }
            Log.Info("Dev: split load " + (SplitLoad.Enabled ? "on" : "off (one frame)") + ", budget " + SplitLoad.BudgetMs + " ms, " +
                     SplitLoad.DelayFrames + " idle frames after each step; texture jobs " + Pool.ScaledLooks.MaxWorkers + " at a time, " +
                     Pool.ScaledLooks.AppliesPerFrame + " applied a frame");
            return Status();
        }

        private static object TrySave()
        {
            SplitLoad.Job j = SplitLoad.Current;
            if (j == null) return Refuse("No split load is running; nothing was tried (it would save).");
            if (!HighLogic.LoadedSceneIsFlight || QuickSaveLoad.fetch == null) return Refuse("Only in flight.");
            string file = Path.Combine(KSPUtil.ApplicationRootPath, "saves", HighLogic.SaveFolder, "quicksave.sfs");
            DateTime before = File.Exists(file) ? File.GetLastWriteTimeUtc(file) : DateTime.MinValue;
            int refusedBefore = j.SavesRefused, savedBefore = j.SavesDuringJob;
            string step = j.Step.ToString();
            QuickSaveLoad.QuickSave();
            DateTime after = File.Exists(file) ? File.GetLastWriteTimeUtc(file) : DateTime.MinValue;
            ClearToSaveStatus clear = FlightGlobals.ClearToSave(false);
            return new Dictionary<string, object>
            {
                { "ok", true }, { "step", step }, { "busy", SplitLoad.Busy },
                { "quicksaveRefused", j.SavesRefused > refusedBefore }, { "quicksaveWritten", after != before },
                { "savesDuringJob", j.SavesDuringJob - savedBefore },
                { "clearToSave", clear.ToString() }, { "message", FlightGlobals.GetNotClearToSaveStatusReason(clear, "save") },
            };
        }

        private static Dictionary<string, object> Describe(SplitLoad.Job j)
        {
            if (j == null) return null;
            SystemLoader.LoadOutcome o = j.Outcome;
            var frames = new List<object>(j.FrameWorkMs.Count);
            foreach (float ms in j.FrameWorkMs) frames.Add(Math.Round(ms, 2));
            var units = new Dictionary<string, object>();
            foreach (var kv in j.UnitMaxMs) units[kv.Key] = Math.Round(kv.Value, 2);
            return new Dictionary<string, object>
            {
                { "state", j.Step.ToString() }, { "failedAt", j.Step == SplitLoad.Step.Failed || j.Step == SplitLoad.Step.Interrupted ? j.FailedAt.ToString() : null },
                { "star", o.Star?.ToString() }, { "name", o.Name }, { "group", j.Group }, { "flight", j.Flight }, { "scene", j.Scene.ToString() },
                { "slotsDone", j.Assigned.Count }, { "slotsTotal", j.SlotsTotal }, { "slotIndex", j.SlotIndex }, { "slotStage", j.SlotStage },
                { "hidden", j.Hidden }, { "units", j.Units }, { "frames", j.Frames }, { "workMs", j.WorkMs },
                { "maxWorkMs", j.MaxWorkMs }, { "maxWorkAt", j.MaxWorkAt }, { "longestFrameMs", j.LongestFrameMs }, { "longestFrameAt", j.LongestFrameAt },
                { "wallMs", j.Finished ? j.WallMs : j.Wall.Elapsed.TotalMilliseconds }, { "terrainWallMs", j.TerrainWallMs },
                { "frameWorkMs", frames }, { "unitMaxMs", units },
                { "touched", j.Touched }, { "recorded", j.Recorded }, { "commNetReset", j.CommNetReset },
                { "parked", o.Parked }, { "expectedToPark", o.ExpectedToPark }, { "restored", o.Restored }, { "expectedToRestore", o.ExpectedToRestore },
                { "spheresReset", o.SpheresReset }, { "targetsCleared", o.TargetsCleared },
                { "activePackedFrames", j.ActivePackedFrames }, { "warpRate", j.WarpRate },
                { "collections", j.Finished ? j.Collections : GC.CollectionCount(0) - j.StartCollections }, { "collectionsInWork", j.CollectionsInWork },
                { "maxRebuildMs", j.MaxRebuildMs }, { "longFrames", new List<object>(j.LongFrames) },
                { "startFrame", j.StartFrame }, { "endFrame", j.EndFrame },
                { "savesRefused", j.SavesRefused }, { "savesDuringJob", j.SavesDuringJob },
                { "error", o.Error }, { "outcome", MapProbe.Outcome(o) },
            };
        }

        private static string Str(IDictionary<string, object> body, string key) =>
            body != null && body.TryGetValue(key, out object v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

        private static Dictionary<string, object> Refuse(string reason) => new Dictionary<string, object> { { "ok", false }, { "reason", reason } };
    }
}
#endif
