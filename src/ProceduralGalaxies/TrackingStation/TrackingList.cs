using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using KSP.Localization;
using KSP.UI;
using KSP.UI.Screens;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Tracking;
using ProceduralGalaxies.Persistence;
using ProceduralGalaxies.Swap;
using ProceduralGalaxies.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ProceduralGalaxies.TrackingStation
{
    /// <summary>
    /// The Tracking Station's vessel list (docs/double-pool-plan.md step 4b; docs/ui/ui-design.md, "Exception: the Tracking
    /// Station vessel list"). Stock's screen stays: time bar, vessel-type toggles, the "Tracked Objects" tab, and Fly, Recover
    /// and Terminate. Only the list's content is ours, drawn with IMGUI in KSP's own skin in the rect of stock's list:
    /// every vessel, live and parked, as star → planet or moon → vessel, with Star, Planet-or-moon and scope filters and stock's
    /// type toggles (<c>MapViewFiltering</c>).
    /// <list type="bullet">
    /// <item><b>Stock's list</b> is hidden, not removed: a CanvasGroup on its content and scrollbar (alpha 0, no raycasts), so
    /// stock keeps building and selecting its own rows and its frame still blocks the map under it. Taking the group away
    /// brings it back (the Settings switch "Stock vessel list", the Mission tab, scene end).</item>
    /// <item><b>Selection:</b> a live vessel is selected in stock (<c>SpaceTracking.SetVessel</c>), so stock's Fly, Recover and
    /// Terminate act as before; a parked one clears stock's selection, and patches on stock's buttons
    /// (<see cref="SpaceTracking_Fly"/> and the others) turn Fly into "load its system, then stock's fly" and Terminate into
    /// "remove it from the parked store".</item>
    /// <item><b>Input:</b> a control lock while the pointer is over the list or the "Systems in KSP" box, released when it
    /// leaves, when the list hides and at scene end.</item>
    /// </list>
    /// </summary>
    [KSPAddon(KSPAddon.Startup.TrackingStation, false)]
    internal sealed partial class TrackingList : MonoBehaviour
    {
        internal static TrackingList Instance { get; private set; }

        private const string LockId = "PG_TrackingList";
        private const float RefreshSeconds = 1f;

        private SpaceTracking st;
        private TrackingSkin skin;
        private readonly TrackingSource source = new TrackingSource();
        private TrackingView view;
        private TrackingFilter filter = TrackingFilter.All;
        private bool sourceDirty = true, viewDirty = true;
        private float nextRefresh;
        private bool uiHidden, broken, leaving;
        private ControlTypes heldLock = ControlTypes.None;

        // Stock's list, hidden while ours shows.
        private CanvasGroup listGroup, barGroup;
        private bool listGroupAdded, barGroupAdded;
        private GroupState listSaved, barSaved;

        private struct GroupState
        {
            public float Alpha;
            public bool Interactable, BlocksRaycasts;
        }

        // Selection: a live vessel is stock's selection; a parked one is ours alone.
        private string selectedKey;
        private ParkedVessel parked;
        private Vessel lastStock, pendingSelect;
        private int pendingTries;

        // Fly on a parked vessel: 1 generating, 4 waiting for its split load (double pool step 7), 2 select, 3 fly.
        private int flyStage;
        private Task<MaterializeSpec> flyTask;
        private SystemLoader.LoadOutcome flyOutcome;
        private Guid flyPid;
        private string flyName, flySystem, flyLeaving;
        private int flyLeavingCount, flyWait;
        private Vessel flyVessel;

        private ParkedVessel terminating;

        /// <summary>Our list is in place of stock's (it may still be hidden by F2 or the galaxy map).</summary>
        internal bool Active { get; private set; }

        /// <summary>Our list is drawn now.</summary>
        internal bool Shown => Active && !uiHidden && !GalaxyMap.GalaxyMapMode.IsOpen;

        internal bool HasParkedSelection => Active && parked != null;
        internal ParkedVessel ParkedSelection => parked;
        internal string SelectedKey => selectedKey;
        internal TrackingView View => view;
        internal TrackingFilter Filter => filter;
        internal bool FlyBusy => flyStage != 0;

        private void Awake()
        {
            Instance = this;
            GameEvents.onVesselCreate.Add(OnVesselChanged);
            GameEvents.onVesselDestroy.Add(OnVesselChanged);
            GameEvents.onVesselRename.Add(OnVesselRenamed);
            GameEvents.onVesselSituationChange.Add(OnVesselSituation);
            GameEvents.onVesselSOIChanged.Add(OnVesselSoi);
            GameEvents.onKnowledgeChanged.Add(OnKnowledge);
            GameEvents.OnMapViewFiltersModified.Add(OnFilters);
            GameEvents.onHideUI.Add(OnHideUI);
            GameEvents.onShowUI.Add(OnShowUI);
            GameEvents.onGameSceneLoadRequested.Add(OnSceneLoadRequested);
        }

        private void OnDestroy()
        {
            GameEvents.onVesselCreate.Remove(OnVesselChanged);
            GameEvents.onVesselDestroy.Remove(OnVesselChanged);
            GameEvents.onVesselRename.Remove(OnVesselRenamed);
            GameEvents.onVesselSituationChange.Remove(OnVesselSituation);
            GameEvents.onVesselSOIChanged.Remove(OnVesselSoi);
            GameEvents.onKnowledgeChanged.Remove(OnKnowledge);
            GameEvents.OnMapViewFiltersModified.Remove(OnFilters);
            GameEvents.onHideUI.Remove(OnHideUI);
            GameEvents.onShowUI.Remove(OnShowUI);
            GameEvents.onGameSceneLoadRequested.Remove(OnSceneLoadRequested);
            ReleaseLock();
            RestoreStock();
            skin?.Dispose();
            skin = null;
            if (Instance == this) Instance = null;
        }

        private void OnDisable() => ReleaseLock();

        private void OnVesselChanged(Vessel v) => sourceDirty = true;
        private void OnVesselRenamed(GameEvents.HostedFromToAction<Vessel, string> e) => sourceDirty = true;
        private void OnVesselSituation(GameEvents.HostedFromToAction<Vessel, Vessel.Situations> e) => sourceDirty = true;
        private void OnVesselSoi(GameEvents.HostedFromToAction<Vessel, CelestialBody> e) => sourceDirty = true;
        private void OnKnowledge(GameEvents.HostedFromToAction<IDiscoverable, DiscoveryLevels> e) => sourceDirty = true;
        private void OnFilters(MapViewFiltering.VesselTypeFilter f) => sourceDirty = true;
        private void OnHideUI() => uiHidden = true;
        private void OnShowUI() => uiHidden = false;

        private void OnSceneLoadRequested(GameScenes scene)
        {
            leaving = true; // stays off for the frames until the scene is gone
            ReleaseLock();
        }

        // ------------------------------------------------------------------ frame

        private void Update()
        {
            st = SpaceTracking.Instance;
            UpdateFlyLater(); // stock's Fly that waited for a split load, whichever list shows
            bool want = WantActive();
            if (want != Active) SetActive(want);
            if (!Active)
            {
                ReleaseLock();
                return;
            }

            if (st.SelectedVessel != lastStock) OnStockSelection(st);
            // A parked selection whose clearing of stock's selection lost that frame's one SetVessel: clear it now.
            if (parked != null && st.SelectedVessel != null && pendingSelect == null) st.SetVessel(null, true);
            ApplyPendingSelection();
            UpdateFly();

            if (source.PollNames()) sourceDirty = true;
            if (Flight.Drifters.Poll()) sourceDirty = true; // a drifter's nearest star found (flying plan step 4)
            if (sourceDirty || Time.unscaledTime >= nextRefresh) RefreshSource();
            if (viewDirty) RebuildView();
            UpdateRect();
            UpdateLock();
        }

        private bool WantActive()
        {
            if (broken || leaving || st == null || !StockTracking.Ready || NavigatorSettings.StockVesselList) return false;
            if (HighLogic.CurrentGame == null || HighLogic.CurrentGame.Mode == Game.Modes.MISSION_BUILDER) return false;
            // The Tracked Objects tab (the Mission tab hides it); our CanvasGroup does not change this.
            if (st.listContainer == null || !st.listContainer.gameObject.activeInHierarchy) return false;
            return StockTracking.SideBar(st) != null;
        }

        private void SetActive(bool on)
        {
            Active = on;
            if (on)
            {
                if (skin == null) skin = TrackingSkin.Build(st);
                HideStock();
                lastStock = st.SelectedVessel;
                selectedKey = lastStock != null ? lastStock.id.ToString("N") : null;
                sourceDirty = true;
                Log.Info("Tracking Station: our vessel list is shown; stock's is hidden");
            }
            else
            {
                DropParkedSelection();
                pendingSelect = null;
                RestoreStock();
                ReleaseLock();
                Log.Info("Tracking Station: stock's vessel list is shown");
            }
        }

        private void RefreshSource()
        {
            double now = Planetarium.GetUniversalTime();
            source.Refresh(GalaxyScenario.Instance, now);
            sourceDirty = false;
            viewDirty = true;
            nextRefresh = Time.unscaledTime + RefreshSeconds;
            RefreshSystemsBox();

            // A system loaded here (galaxy map, Fly) restores vessels stock never heard of: let stock register them, so their map
            // icons and its SetVessel work.
            if (pendingSelect == null && flyStage == 0 && StockTracking.MissesAny(st))
            {
                Log.Info("Tracking Station: stock's list misses live vessels (a system was loaded here); rebuilding it");
                StockTracking.Rebuild(st);
            }

            if (parked != null)
            {
                ParkedVessel again = source.FindParked(parked.Key);
                if (again == null) DropParkedSelection(); // restored or terminated
                else parked = again;
            }
        }

        // ------------------------------------------------------------------ stock's list

        private void HideStock()
        {
            ScrollRect sr = StockTracking.SideBar(st);
            if (listGroup == null && st.listContainer != null) listGroup = Group(st.listContainer.gameObject, out listGroupAdded, out listSaved);
            if (barGroup == null && sr != null && sr.verticalScrollbar != null)
                barGroup = Group(sr.verticalScrollbar.gameObject, out barGroupAdded, out barSaved);
            Hide(listGroup);
            Hide(barGroup);
        }

        private static CanvasGroup Group(GameObject go, out bool added, out GroupState saved)
        {
            CanvasGroup g = go.GetComponent<CanvasGroup>();
            added = g == null;
            if (added) g = go.AddComponent<CanvasGroup>();
            saved = new GroupState { Alpha = g.alpha, Interactable = g.interactable, BlocksRaycasts = g.blocksRaycasts };
            return g;
        }

        private static void Hide(CanvasGroup g)
        {
            if (g == null) return;
            g.alpha = 0;
            g.interactable = false;
            g.blocksRaycasts = false;
        }

        private void RestoreStock()
        {
            Restore(ref listGroup, listGroupAdded, listSaved);
            Restore(ref barGroup, barGroupAdded, barSaved);
        }

        private static void Restore(ref CanvasGroup g, bool added, GroupState saved)
        {
            if (g == null) return;
            if (added) Destroy(g);
            else
            {
                g.alpha = saved.Alpha;
                g.interactable = saved.Interactable;
                g.blocksRaycasts = saved.BlocksRaycasts;
            }
            g = null;
        }

        // ------------------------------------------------------------------ selection

        /// <summary>
        /// Stock's selection changed (its SetVessel postfix, or seen in Update): a live vessel selected anywhere (our list, a map
        /// icon) replaces a parked selection. With a parked one kept, its buttons are set again (stock locks them for null).
        /// </summary>
        internal void OnStockSelection(SpaceTracking tracking)
        {
            if (!Active || tracking == null) return;
            Vessel now = tracking.SelectedVessel;
            if (now != null && now != lastStock)
            {
                parked = null;
                selectedKey = now.id.ToString("N");
                scrollToSelection = true;
                viewDirty = true;
            }
            else if (now == null && parked == null && pendingSelect == null && selectedKey != null)
            {
                selectedKey = null;
                viewDirty = true;
            }
            lastStock = now;
            if (parked != null) ApplyParkedButtons();
        }

        /// <summary>Selects a live vessel in stock, on the next frame as stock's own list does (RequestVessel).</summary>
        internal void SelectLive(Vessel v)
        {
            if (v == null || flyStage != 0) return;
            DropParkedSelection(); // stock's buttons stay locked until stock selects v
            selectedKey = v.id.ToString("N");
            pendingSelect = v;
            pendingTries = 0;
            viewDirty = true;
        }

        private void ApplyPendingSelection()
        {
            if (pendingSelect == null) return;
            Vessel v = pendingSelect;
            if (v == null || v.state == Vessel.State.DEAD)
            {
                pendingSelect = null;
                return;
            }
            if (st.SelectedVessel == v)
            {
                pendingSelect = null;
                return;
            }
            if (++pendingTries > 4)
            {
                Log.Warn("Tracking Station: could not select '" + v.vesselName + "' in stock's Tracking Station");
                pendingSelect = null;
                return;
            }
            if (!StockTracking.Knows(st, v))
            {
                StockTracking.Rebuild(st); // takes this frame's SetVessel; select on the next
                return;
            }
            // M1-VERIFY: SetVessel targets the camera at scaledTargets[v], the vessel's map object; a vessel restored in this
            // scene has one once stock's buildVesselsList registered it.
            if (!TrySetVessel(v)) pendingSelect = null;
        }

        /// <summary>Selects a parked vessel: stock's selection clears and Fly and Terminate act on it through our patches.</summary>
        internal void SelectParked(ParkedVessel p)
        {
            if (p == null || flyStage != 0) return;
            parked = p;
            selectedKey = p.Key;
            pendingSelect = null;
            viewDirty = true;
            if (st.SelectedVessel != null) st.SetVessel(null, true); // its postfix keeps the parked selection
            ApplyParkedButtons();
        }

        /// <summary>Selects the row with list key <paramref name="key"/> (a pid); false when no vessel has it.</summary>
        internal bool SelectByKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            string k = key.Replace("-", "").ToLowerInvariant();
            foreach (TrackedVessel v in source.Vessels)
                if (string.Equals(v.Key, k, StringComparison.OrdinalIgnoreCase))
                {
                    if (v.Parked) SelectParked(v.Tag as ParkedVessel);
                    else SelectLive(v.Tag as Vessel);
                    scrollToSelection = true;
                    return true;
                }
            return false;
        }

        private void DropParkedSelection()
        {
            if (parked == null) return;
            parked = null;
            if (selectedKey != null && (st == null || st.SelectedVessel == null)) selectedKey = null;
            viewDirty = true;
            if (st != null && st.SelectedVessel == null)
            {
                st.FlyButton.Lock();
                st.DeleteButton.Lock();
                st.RecoverButton.Lock();
            }
        }

        /// <summary>
        /// Stock's buttons for a parked selection: Fly when the game allows flying from here and it is ours, Terminate when the
        /// game allows it, Recover locked. Only while stock's own UI lock is off (a dialog open locks them all).
        /// </summary>
        internal void ApplyParkedButtons()
        {
            if (!Active || parked == null || st == null) return;
            if (!InputLockManager.IsUnlocked(ControlTypes.TRACKINGSTATION_UI)) return;
            GameParameters.TrackingStationParams p = HighLogic.CurrentGame?.Parameters?.TrackingStation;
            bool idle = flyStage == 0 && terminating == null;
            SetButton(st.FlyButton, idle && parked.Owned && (p == null || p.CanFlyVessel));
            SetButton(st.DeleteButton, idle && parked.Owned && (p == null || p.CanAbortVessel));
            if (st.RecoverButton != null)
            {
                st.RecoverButton.gameObject.SetActive(true);
                st.RecoverButton.Lock();
            }
            if (st.TrackButton != null)
            {
                st.TrackButton.gameObject.SetActive(false);
                st.TrackButton.Lock();
            }
            UIHoverToggler hover = st.DeleteButton != null ? st.DeleteButton.GetComponent<UIHoverToggler>() : null;
            if (hover != null) hover.SetText(Localizer.Format("#autoLOC_481507")); // "Terminate", as stock sets for its own vessels
        }

        private static void SetButton(Button b, bool on)
        {
            if (b == null) return;
            if (on) b.Unlock();
            else b.Lock();
        }

        // ------------------------------------------------------------------ Fly on a parked vessel

        /// <summary>
        /// Stock's Fly with a parked vessel selected (docs/double-pool-plan.md §8 Q3, no confirm): its system is generated on a
        /// worker and loaded through the galaxy map's Tracking Station path (<see cref="SystemLoader.Load(MaterializeSpec)"/>: the
        /// loaded system's vessels are parked, the pool re-skinned, this system's vessels restored; a split load since step 7,
        /// which Fly waits for), a notice says what left KSP, and the vessel, now live, is selected and flown with stock's own fly.
        /// </summary>
        internal void FlyParked()
        {
            if (flyStage != 0 || parked == null) return;
            ParkedVessel p = parked;
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (!p.Owned)
            {
                Message(Localizer.Format("#autoLOC_7003256", Localizer.Format("#autoLOC_7003258")));
                return;
            }
            string system = source.SystemName(p.System);
            if (LoadedSystems.Find(p.System) != null || (sc != null && sc.IsLoaded(p.System)))
            {
                // Its system is loaded but the vessel stayed parked: its body did not come back (see the load's log).
                Log.Error("Tracking Station: '" + p.Name + "' is parked although " + p.System + " is loaded; its body " + p.Body + " is not in KSP");
                Message(p.Name + " stays parked: its body is not in KSP. See KSP.log.");
                return;
            }
            string why = SystemLoader.WhyNot(p.System);
            if (why != null)
            {
                Message(why);
                return;
            }
            Leaving(p.System, out flyLeaving, out flyLeavingCount);
            flyName = p.Name;
            flySystem = system;
            flyPid = p.Pid;
            flyTask = SystemLoader.Prepare(p.System);
            flyStage = 1;
            SetButton(st.FlyButton, false);
            SetButton(st.DeleteButton, false);
            viewDirty = true;
            Log.Info("Tracking Station: Fly on parked '" + p.Name + "' (pid " + p.Key + "): loading " + system + " (" + p.System + ")" +
                     (flyLeaving != null ? "; " + flyLeaving + " leaves KSP with " + flyLeavingCount + " vessels" : ""));
            Message("Loading " + system + " into KSP", 3);
        }

        /// <summary>
        /// The generated system that loading <paramref name="system"/> would take out of KSP, and its vessels that would be parked;
        /// null when none would: <see cref="SystemLoader.GroupFor"/> picks the slot group (never the one the map looks at), and
        /// an empty group means nothing leaves.
        /// </summary>
        private static void Leaving(Vbid system, out string name, out int vessels) => Leaving(system, out name, out vessels, out _);

        private static void Leaving(Vbid system, out string name, out int vessels, out Vbid goes)
        {
            name = null;
            vessels = 0;
            goes = null;
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (sc == null || sc.IsLoaded(system)) return;
            int group = SystemLoader.GroupFor(system, out _);
            goes = group >= 0 ? sc.SystemIn(group) : null;
            if (goes == null) return;
            name = SystemLoader.NameOf(goes);
            vessels = SystemLoader.VesselsToPark(group).Count;
        }

        private void UpdateFly()
        {
            switch (flyStage)
            {
                case 1:
                    if (flyTask == null || !flyTask.IsCompleted) return;
                    if (flyTask.IsFaulted || flyTask.Result == null)
                    {
                        Log.Error("Tracking Station: generating " + flySystem + " failed: " + flyTask.Exception?.GetBaseException().Message);
                        EndFly("Could not generate " + flySystem + ".");
                        return;
                    }
                    string err;
                    SystemLoader.LoadOutcome outcome = null;
                    try
                    {
                        outcome = SystemLoader.Load(flyTask.Result);
                        err = outcome.Error;
                    }
                    catch (Exception e)
                    {
                        Log.Error("Tracking Station: loading " + flySystem + " threw: " + e);
                        err = "Loading " + flySystem + " failed. See KSP.log.";
                    }
                    flyTask = null;
                    if (outcome != null && outcome.Pending)
                    {
                        // A split load (double pool step 7): Fly waits for it, then flies.
                        flyOutcome = outcome;
                        flyStage = 4;
                        return;
                    }
                    AfterFlyLoad(outcome, err);
                    return;
                case 4:
                    if (flyOutcome == null || flyOutcome.Pending) return;
                    SystemLoader.LoadOutcome done = flyOutcome;
                    flyOutcome = null;
                    AfterFlyLoad(done, done.Error);
                    return;
                case 2:
                    // Stock registers restored vessels in buildVesselsList (here, or its own after the parked ones' destroy).
                    if (!StockTracking.Knows(st, flyVessel) && ++flyWait < 3)
                    {
                        StockTracking.Rebuild(st);
                        return;
                    }
                    selectedKey = flyVessel.id.ToString("N");
                    if (StockTracking.Knows(st, flyVessel)) TrySetVessel(flyVessel);
                    else Log.Warn("Tracking Station: stock does not know restored '" + flyVessel.vesselName + "'; flying it unselected");
                    flyStage = 3;
                    return;
                case 3:
                    Vessel v = flyVessel;
                    flyStage = 0;
                    flyVessel = null;
                    Log.Info("Tracking Station: flying '" + v.vesselName + "' with stock's fly");
                    try
                    {
                        // M1-VERIFY: stock's FlyVessel saves persistent and starts flight on FlightGlobals.Vessels.IndexOf(v); after
                        // the park and restore, the saved vessel order is FlightGlobals.Vessels' order (FlightState(), Game.Updated).
                        StockTracking.Fly(st, v);
                    }
                    catch (Exception e)
                    {
                        Log.Error("Tracking Station: stock's fly on '" + v.vesselName + "' threw: " + e);
                        Message(v.vesselName + " is loaded but could not be flown from here. Select it and press Fly.");
                    }
                    return;
            }
        }

        /// <summary>After the load Fly started (at once, or when its split load ends): the vessel, now live, is selected and flown.</summary>
        private void AfterFlyLoad(SystemLoader.LoadOutcome outcome, string err)
        {
            sourceDirty = true;
            if (err != null)
            {
                EndFly(err);
                return;
            }
            // The loader shows its own notice in this scene; flight shows it again once loaded.
            if (outcome?.Notice != null) TrackingNotice.Set(outcome.Notice);
            Log.Info("Tracking Station: loaded " + flySystem + " into group " + outcome?.Group +
                     (outcome?.ReplacedName != null ? "; " + outcome.ReplacedName + " left KSP, " + outcome.Parked + " vessels parked" : "") +
                     "; " + outcome?.Restored + " of " + outcome?.ExpectedToRestore + " restored" +
                     (outcome != null && outcome.Split ? " (split load, " + outcome.Frames + " frames)" : ""));
            flyVessel = FlightGlobals.FindVessel(flyPid);
            if (flyVessel == null)
            {
                Log.Error("Tracking Station: '" + flyName + "' (pid " + flyPid.ToString("N") + ") is not live after loading " + flySystem);
                EndFly(flyName + " did not come back from parking. See KSP.log.");
                return;
            }
            parked = null;
            flyWait = 0;
            if (!StockTracking.Knows(st, flyVessel)) StockTracking.Rebuild(st);
            flyStage = 2;
        }

        // ------------------------------------------------------------------ Fly while a split load runs

        /// <summary>
        /// Stock's Fly on a live vessel while a split load runs (double pool step 7; <see cref="SpaceTracking_FlyVessel"/>): the
        /// vessel is flown once the load is done. Not while our own Fly on a parked vessel waits for its load (that one flies).
        /// </summary>
        internal void FlyWhenLoaded(Vessel v)
        {
            if (v == null) return;
            if (flyStage != 0)
            {
                SplitLoad.Refused("Fly");
                return;
            }
            flyLaterPid = v.id;
            flyLaterName = v.vesselName;
            Log.Info("Tracking Station: Fly on '" + v.vesselName + "' waits for the split load");
            Message(SplitLoad.BusyMessage + " " + v.vesselName + " flies once it is loaded.", 4);
        }

        private Guid flyLaterPid;
        private string flyLaterName;

        private void UpdateFlyLater()
        {
            if (flyLaterPid == Guid.Empty || SplitLoad.Busy || st == null) return;
            Guid pid = flyLaterPid;
            string name = flyLaterName;
            flyLaterPid = Guid.Empty;
            Vessel v = FlightGlobals.FindVessel(pid);
            if (v == null)
            {
                // The load parked it: its system left KSP.
                Message(name + " was parked by the load; its system left KSP.");
                return;
            }
            Log.Info("Tracking Station: flying '" + v.vesselName + "' after the split load");
            try
            {
                StockTracking.Fly(st, v);
            }
            catch (Exception e)
            {
                Log.Error("Tracking Station: stock's fly on '" + v.vesselName + "' threw: " + e);
                Message(v.vesselName + " could not be flown from here. Select it and press Fly.");
            }
        }

        /// <summary>Stock's SetVessel, which throws for a vessel stock never registered; false when it threw.</summary>
        private bool TrySetVessel(Vessel v)
        {
            try
            {
                st.SetVessel(v, true);
                return true;
            }
            catch (Exception e)
            {
                Log.Warn("Tracking Station: stock's SetVessel('" + (v != null ? v.vesselName : "null") + "') threw: " + e.Message);
                return false;
            }
        }

        private void EndFly(string message)
        {
            flyStage = 0;
            flyTask = null;
            flyOutcome = null;
            flyVessel = null;
            viewDirty = true;
            if (message != null) Message(message);
            ApplyParkedButtons();
        }

        // ------------------------------------------------------------------ Terminate on a parked vessel

        /// <summary>Stock's Terminate with a parked vessel selected: stock's dialog and wording, then <see cref="OnTerminateConfirm"/>.</summary>
        internal void TerminateParked()
        {
            if (parked == null || flyStage != 0 || !parked.Owned) return;
            terminating = parked;
            StockTracking.LockUI(st);
            PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("TerminateMission", Localizer.Format("#autoLOC_481625"), Localizer.Format("#autoLOC_5050048"), HighLogic.UISkin,
                    new DialogGUIButton(Localizer.Format("#autoLOC_481626"), OnTerminateConfirm),
                    new DialogGUIButton(Localizer.Format("#autoLOC_481627"), OnTerminateDismiss)),
                false, HighLogic.UISkin).OnDismiss = OnTerminateDismiss;
        }

        /// <summary>
        /// Removes the parked vessel from the save's parked store; its crew start stock's respawn period, as stock's terminate
        /// does for a live vessel (OnVesselDeleteConfirm), and the game is saved as stock saves after a terminate.
        /// </summary>
        private void OnTerminateConfirm()
        {
            ParkedVessel p = terminating;
            terminating = null;
            GalaxyScenario sc = GalaxyScenario.Instance;
            if (p == null || sc == null) return;
            if (!sc.Parked.Remove(p.System, p.Node))
            {
                Log.Error("Tracking Station: terminating parked '" + p.Name + "': it is not in the parked store");
                Message(p.Name + " could not be terminated. See KSP.log.");
            }
            else
            {
                // M1-VERIFY: stock fires onVesselTerminated with the vessel's ProtoVessel; a parked vessel has none, so contracts and
                // other listeners do not hear of this termination.
                KerbalRoster roster = HighLogic.CurrentGame?.CrewRoster;
                foreach (string name in AwayCrew.CrewOf(p.Node))
                {
                    ProtoCrewMember c = roster?[name];
                    if (c == null || c.rosterStatus == ProtoCrewMember.RosterStatus.Dead) continue;
                    Debug.Log("Crewmember " + c.name + " is lost.");
                    c.StartRespawnPeriod();
                }
                Log.Info("Tracking Station: terminated parked vessel '" + p.Name + "' (pid " + p.Key + ") of " + p.System);
                if (parked == p) DropParkedSelection();
                sourceDirty = true;
                GamePersistence.SaveGame("persistent", HighLogic.SaveFolder, SaveMode.OVERWRITE);
            }
            StockTracking.DialogDismiss(st);
        }

        private void OnTerminateDismiss()
        {
            terminating = null;
            StockTracking.DialogDismiss(st);
        }

        // ------------------------------------------------------------------ filters (header and dev routes)

        internal void SetFilter(TrackingFilter f)
        {
            if (f == null || f.Equals(filter)) return;
            filter = f;
            scroll = 0;
            viewDirty = true;
        }

        /// <summary>Dev: the model and rows now rather than on the next frame.</summary>
        internal void RebuildNow()
        {
            if (!Active) return;
            if (sourceDirty) RefreshSource();
            RebuildView();
        }

        internal float ScrollForDev => scroll;

        /// <summary>
        /// Dev: stock's Fly button for the selection. A parked selection goes through the button's own listener, so the patch
        /// is what runs; a live selection still waiting for its frame is flown with stock's fly directly. Null when started.
        /// </summary>
        internal string FlyForDev()
        {
            if (!Active || st == null) return "Our list is not up.";
            if (flyStage != 0) return "Fly is already loading a system.";
            if (parked != null)
            {
                st.FlyButton.onClick.Invoke();
                return flyStage != 0 ? null : "Fly did not start for the parked vessel (see the screen message and KSP.log).";
            }
            if (pendingSelect != null)
            {
                StockTracking.Fly(st, pendingSelect);
                return null;
            }
            if (st.SelectedVessel == null) return "Nothing is selected.";
            st.FlyButton.onClick.Invoke();
            return null;
        }

        // ------------------------------------------------------------------ input lock

        /// <summary>
        /// Over the list: camera controls (scroll zoom, drag), plus map clicks when nothing of stock's is under the pointer
        /// (stock's own panel already takes map clicks; locking MAP_UI there would grey stock's type toggles, which lock on
        /// it). Over the "Systems in KSP" box, which sits on the map: both. TRACKINGSTATION_UI is never taken: stock locks its
        /// Fly, Recover and Terminate on it.
        /// </summary>
        private void UpdateLock()
        {
            ControlTypes want = ControlTypes.None;
            if (Shown)
            {
                Vector3 m = Input.mousePosition;
                var p = new Vector2(m.x, Screen.height - m.y);
                if (listValid && !CoveredByNavigator() && (listPx.Contains(p) || (openPicker != Picker.None && overlayPx.Contains(p))))
                {
                    want |= ControlTypes.CAMERACONTROLS;
                    if (EventSystem.current == null || !EventSystem.current.IsPointerOverGameObject()) want |= ControlTypes.MAP_UI;
                }
                if (boxShown && boxPx.Contains(p)) want |= ControlTypes.CAMERACONTROLS | ControlTypes.MAP_UI;
            }
            if (want == heldLock) return;
            InputLockManager.RemoveControlLock(LockId);
            if (want != ControlTypes.None) InputLockManager.SetControlLock(want, LockId);
            heldLock = want;
        }

        private void ReleaseLock()
        {
            if (heldLock == ControlTypes.None) return;
            InputLockManager.RemoveControlLock(LockId);
            heldLock = ControlTypes.None;
        }

        private static void Message(string text, float seconds = 5) =>
            ScreenMessages.PostScreenMessage(text, seconds, ScreenMessageStyle.UPPER_CENTER);
    }
}
