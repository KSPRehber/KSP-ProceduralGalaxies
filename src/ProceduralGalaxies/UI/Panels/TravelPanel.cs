using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Sky;

namespace ProceduralGalaxies.UI
{
    /// <summary>
    /// The Travel tab (docs/ui/ui-design.md §6.5). Until trip planning (P4) it shows the travel destination set through
    /// the navigation service: its name and distance, with "Show on map" and "Clear destination".
    /// </summary>
    internal sealed class TravelPanel : SidebarPanel
    {
        public TravelPanel()
        {
            Navigation.DestinationChanged += _ => MarkDirty();
        }

        public override string Title => "Travel";

        /// <summary>The origin the distance was measured from: where you are changes in scene (double pool step 3).</summary>
        private int builtOrigin = -1;

        protected override void Poll()
        {
            var ctx = GalaxyContext.Get();
            if (ctx != null && ctx.OriginRevision != builtOrigin) MarkDirty();
        }

        protected override void Rebuild()
        {
            UIF.PanelHeader(Host, "Travel", null);
            var card = UIF.Card(Host, "Destination").Column(Theme.Space2).Pad(Theme.Space3);
            Vbid dest = Navigation.Destination;
            var ctx = GalaxyContext.Get();
            builtOrigin = ctx != null ? ctx.OriginRevision : -1;
            if (dest == null || ctx == null)
            {
                UIF.Label(card, "No destination", Theme.FontSm).Bold();
                UIF.Muted(card, "Pick a star in the Galaxy tab, on the galaxy map or in the sky, then choose Set as travel destination.").Body();
                return;
            }

            var star = ctx.Stars.GenerateStar(dest.Sector, dest.StarIndex);
            string name = ctx.Edits.DisplayName(dest, star.CatalogName);
            GalaxyPosition here = ctx.CurrentSystem != null && !HomeSystem.IsHome(ctx.CurrentSystem)
                ? GalaxyPosition.Of(ctx.Stars.GenerateStar(ctx.CurrentSystem.Sector, ctx.CurrentSystem.StarIndex))
                : HomeSystem.Position(ctx.Parameters);
            double ly = here.DistanceLy(GalaxyPosition.Of(star), ctx.Parameters);

            UIF.Muted(card, "Destination");
            UIF.Label(card, name, Theme.FontXl).Bold().Body();
            UIF.Muted(card, star.SpectralClass + " star, " + GalaxyMap.GalaxyMapHud.Fmt(ly) + " from where you are").Body();
            var row = UIF.Box(card, "Actions").Row(Theme.Space2).H(28);
            UIF.Button(row, "Show on map", () =>
            {
                string why = Navigation.ShowOnMap(dest);
                if (why != null) Owner?.Toast("Cannot open the map", why);
            }, BtnStyle.Secondary, 28).E.W(110);
            UIF.Button(row, "Clear destination", Navigation.ClearDestination, BtnStyle.Secondary, 28).E.W(140);
            UIF.Divider(card);
            UIF.Muted(card, "Trip planning comes in a later update.").Body();
        }
    }
}
