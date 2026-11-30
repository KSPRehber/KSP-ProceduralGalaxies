namespace ProceduralGalaxies
{
    /// <summary>
    /// "Procedural Galaxies" page in KSP's new-game difficulty settings. These values are read once, when the save's
    /// galaxy is created, and then locked into <see cref="GalaxyScenario"/>; changing them later has no effect on that save.
    /// KSP's settings page cannot take free text, so the seed itself is typed in the galaxy setup window shown on the
    /// first visit to the Space Center (or picked at random when <see cref="askForSeed"/> is off).
    /// </summary>
    public sealed class GalaxyGameParameters : GameParameters.CustomParameterNode
    {
        public override string Title => "Galaxy";
        public override string Section => "Procedural Galaxies";
        public override string DisplaySection => "Procedural Galaxies";
        public override int SectionOrder => 1;
        public override GameParameters.GameMode GameMode => GameParameters.GameMode.ANY;
        public override bool HasPresets => false;

        [GameParameters.CustomIntParameterUI("Star density (%)", minValue = 10, maxValue = 100, stepSize = 5, newGameOnly = true,
            toolTip = "Share of a realistic star count to generate. Lower values mean fewer, farther stars. Fixed for the life of the save.")]
        public int densityPercent = 100;

        [GameParameters.CustomParameterUI("Choose the galaxy seed", newGameOnly = true,
            toolTip = "On: type a seed (any text, or a 16-digit hex code) on your first visit to the Space Center. Off: use a random seed.")]
        public bool askForSeed = true;
    }
}
