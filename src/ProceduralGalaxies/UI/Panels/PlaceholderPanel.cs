namespace ProceduralGalaxies.UI
{
    /// <summary>
    /// A tab with nothing behind it yet: a title card and a muted line saying so.
    /// The real panels replace these one milestone at a time (docs/ui/ui-design.md §6).
    /// </summary>
    internal abstract class PlaceholderPanel : SidebarPanel
    {
        /// <summary>The panel heading, which can differ from the short tab caption.</summary>
        protected abstract string Heading { get; }

        protected override void Rebuild()
        {
            UIF.PanelHeader(Host, Heading, null);

            var card = UIF.Card(Host, "Placeholder").Column(Theme.Space2).Pad(Theme.Space3);
            UIF.Label(card, Heading, Theme.FontSm).Bold();
            UIF.Muted(card, "Coming in a later milestone").Body();
        }
    }
}
