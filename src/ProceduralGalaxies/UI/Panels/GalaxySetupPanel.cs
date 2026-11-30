using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.UI
{
    /// <summary>
    /// "Create this save's galaxy": shown once, on the first Space Center visit of a new save whose new-game
    /// settings asked for a seed (docs/ui/ui-design.md §12). Any text is a seed; a 16-digit hex code is used as is;
    /// blank picks one at random. Density comes from the new-game settings page. Neither can change afterwards.
    /// </summary>
    internal sealed class GalaxySetupPanel : WindowPanel
    {
        private string seedText = "";
        private Lbl seedCode;
        private Lbl seedHint;

        public override string Title => "Create this save's galaxy";

        private static int DensityPercent => GalaxyScenario.NewGameSettings()?.densityPercent ?? 100;

        protected override void Rebuild()
        {
            var col = UIF.Box(Host, "Setup").Column(Theme.Space2).Pad(Theme.Space3);

            UIF.Muted(col, "This happens once per save.").Body();
            UIF.Muted(col, "SEED");
            UIF.TextField(col, seedText, "Leave blank for a random galaxy")
               .OnChanged(t =>
               {
                   seedText = t ?? "";
                   UpdatePreview();
               })
               .OnSubmit(_ => Create());
            seedHint = UIF.Muted(col, "").Body();

            var grid = UIF.Box(col, "Values").Row(Theme.Space3);
            var codeCol = UIF.Box(grid, "Code").Column(Theme.Space1).Flex(1);
            UIF.Muted(codeCol, "Seed code");
            seedCode = UIF.Label(codeCol, "", Theme.FontSm);
            var densCol = UIF.Box(grid, "Density").Column(Theme.Space1).Flex(1);
            UIF.Muted(densCol, "Star density");
            UIF.Label(densCol, DensityPercent + "%", Theme.FontSm);

            UIF.Muted(col, "Star density comes from the new-game settings page. Neither can be changed later.").Body();

            var buttons = UIF.Box(col, "Buttons").Row(Theme.Space2).H(28);
            UIF.Button(buttons, "Create galaxy", Create, BtnStyle.Primary, 28).E.Flex(1);
            UIF.Button(buttons, "Later", CloseWindow, BtnStyle.Ghost, 28).E.Flex(1);

            UpdatePreview();
        }

        private void UpdatePreview()
        {
            bool hasSeed = GalaxySeed.TryParse(seedText, out ulong seed);
            seedCode?.Set(hasSeed ? GalaxySeed.Format(seed) : "Random");
            bool hex = System.Text.RegularExpressions.Regex.IsMatch(seedText.Trim(), "^(0[xX])?[0-9a-fA-F]{16}$");
            seedHint?.Set(hasSeed && hex
                ? "A 16-digit seed code is used exactly as typed."
                : "Any text works. The same text always makes the same galaxy.");
        }

        private void Create()
        {
            var scenario = GalaxyScenario.Instance;
            if (scenario == null || scenario.IsInitialized)
            {
                CloseWindow();
                return;
            }
            ulong seed = GalaxySeed.TryParse(seedText, out ulong parsed) ? parsed : GalaxySeed.Random();
            scenario.InitializeGalaxy(seed, DensityPercent * 10);
            Owner?.Toast("Galaxy created", "Seed " + GalaxySeed.Format(seed) + ", star density " + DensityPercent + "%.");
            CloseWindow();
        }
    }
}
