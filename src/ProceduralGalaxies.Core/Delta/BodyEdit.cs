namespace ProceduralGalaxies.Core.Delta
{
    /// <summary>The player's changes to one star or body. Everything else comes from the seed.</summary>
    public sealed class BodyEdit
    {
        public BodyEdit(string? customName, bool favorite)
        {
            CustomName = customName;
            Favorite = favorite;
        }

        public string? CustomName { get; }
        public bool Favorite { get; }

        public bool IsEmpty => CustomName == null && !Favorite;
    }
}
