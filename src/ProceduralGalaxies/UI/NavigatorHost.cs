using KSP.UI.Screens;
using UnityEngine;

namespace ProceduralGalaxies.UI
{
    /// <summary>
    /// Owns the navigator for the whole session: builds it once, ticks it every frame,
    /// and puts the stock toolbar button up in the scenes it exists in. Modelled on
    /// Boundless Missions' GeneKermanMod (KSPAddon at MainMenu, once, DontDestroyOnLoad,
    /// the canvas parented to this GameObject so it survives scene loads).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public sealed class NavigatorHost : MonoBehaviour
    {
        private const ApplicationLauncher.AppScenes ButtonScenes =
            ApplicationLauncher.AppScenes.SPACECENTER | ApplicationLauncher.AppScenes.TRACKSTATION |
            ApplicationLauncher.AppScenes.FLIGHT | ApplicationLauncher.AppScenes.MAPVIEW;

        private static NavigatorHost instance;

        private NavigatorController navigator;
        private ApplicationLauncherButton toolbarButton;
        private FloatWindow setupWindow;
        private Texture2D toolbarIcon;

        private void Awake()
        {
            if (instance != null && instance != this)
            {
                Destroy(this);
                return;
            }

            instance = this;
            DontDestroyOnLoad(gameObject);
        }

        private void Start()
        {
            if (instance != this) return;

            navigator = new NavigatorController();
            navigator.Build(transform);
            navigator.AddPanel(new GalaxyPanel());
            navigator.AddPanel(new SystemPanel());
            navigator.AddPanel(new FavoritesPanel());
            navigator.AddPanel(new TravelPanel());
            navigator.AddPanel(new SettingsPanel());
            setupWindow = navigator.AddWindow(new GalaxySetupPanel(), 380, 330, new Vector2(0, 120));
            // P4 step 5: right of centre, so the vessel stays in view while the trip is read.
            navigator.AddWindow(new TravelConfirmPanel(), 420, 560, new Vector2(260, 0));

            toolbarIcon = ToolbarIcon.Create();

            GameEvents.onGUIApplicationLauncherReady.Add(OnToolbarReady);
            GameEvents.onGUIApplicationLauncherUnreadifying.Add(OnToolbarUnreadifying);
            GameEvents.onGUIApplicationLauncherDestroyed.Add(OnToolbarDestroyed);
            GameEvents.onGameSceneLoadRequested.Add(OnSceneChange);
            GameEvents.onLevelWasLoadedGUIReady.Add(OnLevelReady);
            GameEvents.onHideUI.Add(OnHideUI);
            GameEvents.onShowUI.Add(OnShowUI);

            // The launcher may already be up (it is at the main menu, where this runs).
            if (ApplicationLauncher.Ready) OnToolbarReady();
        }

        private void Update()
        {
            navigator?.Tick();
            SyncButtonState();
        }

        private void OnDestroy()
        {
            if (instance != this) return;
            instance = null;

            GameEvents.onGUIApplicationLauncherReady.Remove(OnToolbarReady);
            GameEvents.onGUIApplicationLauncherUnreadifying.Remove(OnToolbarUnreadifying);
            GameEvents.onGUIApplicationLauncherDestroyed.Remove(OnToolbarDestroyed);
            GameEvents.onGameSceneLoadRequested.Remove(OnSceneChange);
            GameEvents.onLevelWasLoadedGUIReady.Remove(OnLevelReady);
            GameEvents.onHideUI.Remove(OnHideUI);
            GameEvents.onShowUI.Remove(OnShowUI);

            // Must run: Destroy() releases the InputLockManager locks, and a leaked
            // control lock outlives this GameObject and soft-bricks the save.
            navigator?.Destroy();
            navigator = null;
            RemoveToolbarButton();
        }

        // ── Game events ─────────────────────────────────────────────────────

        // A Canvas ignores `uiHidden`, so without these the window shows in screenshots.
        private void OnHideUI() => navigator?.SetHidden(true);
        private void OnShowUI() => navigator?.SetHidden(false);

        private void OnSceneChange(GameScenes scene) => navigator?.OnSceneChange();

        /// <summary>
        /// A new save that asked for a seed has no galaxy yet: offer the setup window in the Space Center.
        /// "Later" closes it; it comes back on the next Space Center visit until a galaxy exists.
        /// (Event order vs. ScenarioModule.OnLoad must be confirmed in M1, research 00 §8.)
        /// </summary>
        private void OnLevelReady(GameScenes scene)
        {
            if (scene != GameScenes.SPACECENTER || setupWindow == null) return;
            var scenario = GalaxyScenario.Instance;
            if (scenario != null && !scenario.IsInitialized) setupWindow.Show();
        }

        // ── Toolbar ─────────────────────────────────────────────────────────

        /// <summary>
        /// Fires on every scene's launcher spawn. The button is created once per
        /// launcher lifetime and removed on Unreadifying (docs/research/07 §12); the
        /// null check plus that removal is what keeps scene switches from stacking
        /// duplicate buttons.
        /// </summary>
        private void OnToolbarReady()
        {
            if (toolbarButton != null || ApplicationLauncher.Instance == null) return;
            if (toolbarIcon == null) toolbarIcon = ToolbarIcon.Create();

            // One callback for both states, as BM does: the button toggles, and
            // SyncButtonState keeps its highlight honest when the X closes the window.
            toolbarButton = ApplicationLauncher.Instance.AddModApplication(
                OnToolbarClick, OnToolbarClick,
                null, null, null, null,
                ButtonScenes,
                toolbarIcon);
        }

        private void OnToolbarUnreadifying(GameScenes scene) => RemoveToolbarButton();

        private void OnToolbarDestroyed() => RemoveToolbarButton();

        private void RemoveToolbarButton()
        {
            if (toolbarButton == null) return;
            if (ApplicationLauncher.Instance != null)
                ApplicationLauncher.Instance.RemoveModApplication(toolbarButton);
            toolbarButton = null;
        }

        private void OnToolbarClick() => navigator?.Toggle();

        /// <summary>
        /// Mirror the navigator's open state onto the button without firing its
        /// callbacks, so a window closed with X or Escape does not leave the button lit.
        /// </summary>
        private void SyncButtonState()
        {
            if (toolbarButton == null || navigator == null || toolbarButton.toggleButton == null) return;

            bool lit = toolbarButton.toggleButton.CurrentState == KSP.UI.UIRadioButton.State.True;
            if (lit == navigator.IsOpen) return;

            if (navigator.IsOpen) toolbarButton.SetTrue(false);
            else toolbarButton.SetFalse(false);
        }
    }
}
