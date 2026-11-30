namespace ProceduralGalaxies.Core.Model
{
    public enum RegionKind
    {
        Core,
        Arm,
        Rift,
        OuterRim,
        Halo,
        Void,
    }

    public enum RegionBand
    {
        None,
        Inner,
        Middle,
        Outer,
    }

    /// <summary>A named part of the galaxy, as the galaxy map and lists label it.</summary>
    public sealed class GalacticRegion
    {
        public GalacticRegion(RegionKind kind, int armIndex, int secondArmIndex, RegionBand band, string name, string designation)
        {
            Kind = kind;
            ArmIndex = armIndex;
            SecondArmIndex = secondArmIndex;
            Band = band;
            Name = name;
            Designation = designation;
        }

        public RegionKind Kind { get; }
        /// <summary>Arm for <see cref="RegionKind.Arm"/>; inner-side arm for <see cref="RegionKind.Rift"/>; otherwise −1.</summary>
        public int ArmIndex { get; }
        /// <summary>Other arm bounding a <see cref="RegionKind.Rift"/>; otherwise −1.</summary>
        public int SecondArmIndex { get; }
        public RegionBand Band { get; }
        /// <summary>Generated proper name, e.g. "Kerdun Arm" or "Kerdun–Velas Rift".</summary>
        public string Name { get; }
        /// <summary>Plain catalogue label, e.g. "Arm II, outer" or "Core".</summary>
        public string Designation { get; }

        /// <summary>"Kerdun Arm, outer reach" style label for lists.</summary>
        public string FullName => Band == RegionBand.None ? Name : Name + ", " + BandWord(Band) + " reach";

        private static string BandWord(RegionBand b) => b == RegionBand.Inner ? "inner" : b == RegionBand.Middle ? "middle" : "outer";

        public override string ToString() => FullName;
    }
}
