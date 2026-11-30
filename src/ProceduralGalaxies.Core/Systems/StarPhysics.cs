namespace ProceduralGalaxies.Core.Systems
{
    /// <summary>Physical state of a star at its current age, in solar units.</summary>
    public sealed class StarPhysics
    {
        public StarPhysics(StarKind kind, double massSolar, double radiusSolar, double luminositySolar, double temperatureK)
        {
            Kind = kind;
            MassSolar = massSolar;
            RadiusSolar = radiusSolar;
            LuminositySolar = luminositySolar;
            TemperatureK = temperatureK;
        }

        public StarKind Kind { get; }
        public double MassSolar { get; }
        public double RadiusSolar { get; }
        public double LuminositySolar { get; }
        public double TemperatureK { get; }
    }
}
