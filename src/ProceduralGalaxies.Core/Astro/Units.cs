namespace ProceduralGalaxies.Core.Astro
{
    /// <summary>Physical constants and reference values (SI). Generation works in real units; KSP scaling happens in the mapper.</summary>
    public static class Units
    {
        public const double G = 6.67430e-11;
        public const double G0 = 9.80665;              // standard gravity; the mapper uses this one constant everywhere
        public const double GasConstant = 8.314462618;
        public const double AU = 1.495978707e11;
        public const double LightYear = 9.4607304725808e15;
        public const double SolarMass = 1.98847e30;
        public const double SolarRadius = 6.957e8;
        public const double SolarLuminosity = 3.828e26;
        public const double SolarTeff = 5772;
        public const double EarthMass = 5.9722e24;
        public const double EarthRadius = 6.371e6;
        public const double JupiterMass = 1.89813e27;
        public const double EarthEscapeVelocity = 11186;
        public const double Day = 86400;
        public const double Year = 3.15576e7;          // Julian year
        public const double Gyr = 1e9 * Year;
    }
}
