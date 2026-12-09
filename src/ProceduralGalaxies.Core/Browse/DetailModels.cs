using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Astro;
using ProceduralGalaxies.Core.Delta;
using ProceduralGalaxies.Core.Generation;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Orbits;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Browse
{
    /// <summary>Badge colour role; the panel maps it to theme / palette colours.</summary>
    public enum DetailBadgeStyle
    {
        /// <summary>Star colour of the class (GalaxyPalette).</summary>
        StarClass,
        /// <summary>Body-type pip colour.</summary>
        BodyKind,
        /// <summary>Primary green ("Current system").</summary>
        Primary,
        /// <summary>status-info blue ("Destination", "Preview").</summary>
        Info,
        /// <summary>Muted on Secondary ("Favorite", "Atmosphere").</summary>
        Neutral,
    }

    public sealed class DetailBadge
    {
        public DetailBadge(string text, DetailBadgeStyle style)
        {
            Text = text;
            Style = style;
        }

        public string Text { get; }
        public DetailBadgeStyle Style { get; }
    }

    /// <summary>One cell of a field grid: an upper-case label over a value. Live cells have an empty value and a slot.</summary>
    public sealed class DetailField
    {
        public DetailField(string label, string value)
        {
            Label = label;
            Value = value;
            LiveSlot = -1;
        }

        public DetailField(string label, LiveFormat format, int slot)
        {
            Label = label;
            Value = "";
            Live = format;
            LiveSlot = slot;
        }

        public string Label { get; }

        /// <summary>Static text; empty for live cells.</summary>
        public string Value { get; }

        /// <summary>Set for live cells: feed <see cref="DetailModel.FillLive"/>'s value at <see cref="LiveSlot"/> to a <see cref="LiveCell"/> of this format.</summary>
        public LiveFormat? Live { get; }

        public int LiveSlot { get; }
        public bool IsLive => LiveSlot >= 0;
    }

    /// <summary>A divider-separated block of the detail card, with an optional upper-case heading ("GALACTIC ORBIT").</summary>
    public sealed class DetailSection
    {
        public DetailSection(string? heading, IReadOnlyList<DetailField> fields)
        {
            Heading = heading;
            Fields = fields;
        }

        public string? Heading { get; }
        public IReadOnlyList<DetailField> Fields { get; }
    }

    /// <summary>
    /// What the detail pane shows for a star or a body (ui-design §6.2, §6.3): badges, title, catalogue-name line, rename
    /// block, favourite switch, field sections (some live) and the VBID strip. Immutable; rebuild after a rename or a
    /// favourite change. Per tick, call <see cref="FillLive"/> once and push each live field's value through its cell.
    /// </summary>
    public abstract class DetailModel
    {
        private protected DetailModel(Vbid id, string displayName, string catalogName, bool favorite, IReadOnlyList<DetailBadge> badges,
            IReadOnlyList<DetailSection> sections, string favoriteHint, string? contextLine, IReadOnlyList<string> notes, int liveSlots)
        {
            Id = id;
            Title = displayName;
            CatalogName = catalogName;
            IsFavorite = favorite;
            Badges = badges;
            Sections = sections;
            FavoriteHint = favoriteHint;
            ContextLine = contextLine;
            Notes = notes;
            LiveSlotCount = liveSlots;
        }

        public Vbid Id { get; }

        /// <summary>Text for the selectable VBID strip (and the Copy button).</summary>
        public string VbidText => Id.ToString();

        /// <summary>Display name (FontXl bold).</summary>
        public string Title { get; }

        public string CatalogName { get; }

        /// <summary>"Catalogue name PG 12.-3.0-17".</summary>
        public string CatalogueLine => "Catalogue name " + CatalogName;

        public bool IsRenamed => !string.Equals(Title, CatalogName, StringComparison.Ordinal);

        /// <summary>Rename field placeholder: the catalogue name.</summary>
        public string RenamePlaceholder => CatalogName;

        /// <summary>Initial rename field text: the custom name, or empty.</summary>
        public string RenameFieldText => IsRenamed ? Title : "";

        /// <summary>"Changes only the name you see. Saves, science and other mods keep using PG 12.-3.0-17."</summary>
        public string RenameHint => "Changes only the name you see. Saves, science and other mods keep using " + CatalogName + ".";

        /// <summary>Show the "Restore original name" button (the generated name: proper name, else catalogue name).</summary>
        public bool ShowUseCatalogueName => IsRenamed;

        public bool IsFavorite { get; }

        /// <summary>Hint under the Favorite switch.</summary>
        public string FavoriteHint { get; }

        /// <summary>Muted line in the header row ("Moon of Lantern", "Orbits PG 12.-3.0-17"); null for stars.</summary>
        public string? ContextLine { get; }

        public IReadOnlyList<DetailBadge> Badges { get; }
        public IReadOnlyList<DetailSection> Sections { get; }

        /// <summary>Mapper notes for a body; empty for stars.</summary>
        public IReadOnlyList<string> Notes { get; }

        /// <summary>Length of the array <see cref="FillLive"/> writes.</summary>
        public int LiveSlotCount { get; }

        /// <summary>Writes every live value at <paramref name="ut"/> into <paramref name="values"/> (length ≥ <see cref="LiveSlotCount"/>). Allocation-free.</summary>
        public abstract void FillLive(in GalacticState origin, double ut, double[] values);
    }

    /// <summary>Star detail (ui-design §6.2).</summary>
    public sealed class StarDetail : DetailModel
    {
        public const int SlotDistance = 0, SlotRelativeVelocity = 1, SlotRangeRate = 2, SlotGalacticLongitude = 3;

        private readonly GalacticOrbitModel _model;
        private readonly double _x, _y, _z;

        private StarDetail(StarRecord star, StarSystemData? system, string displayName, bool favorite, IReadOnlyList<DetailBadge> badges,
            IReadOnlyList<DetailSection> sections, GalacticOrbitModel model, double x, double y, double z, bool current, bool destination, string regionName)
            : base(star.Id, displayName, star.CatalogName, favorite, badges, sections, "Listed under Favorites.", null,
                Array.Empty<string>(), 4)
        {
            Star = star;
            System = system;
            _model = model;
            _x = x;
            _y = y;
            _z = z;
            IsCurrent = current;
            IsDestination = destination;
            RegionName = regionName;
        }

        public StarRecord Star { get; }
        public StarSystemData? System { get; }
        public bool IsCurrent { get; }
        public bool IsDestination { get; }
        public string RegionName { get; }

        /// <summary>Caption of the Primary travel button: null for the current system (no button).</summary>
        public string? TravelActionLabel => IsCurrent ? null : IsDestination ? "Open travel plan" : "Set as travel destination";

        /// <summary>Caption of the Secondary button.</summary>
        public string ViewSystemLabel => "View system";

        /// <summary>Builds the star detail. Thread-safe.</summary>
        /// <param name="star">The star.</param>
        /// <param name="system">Its generated system (for luminosity, temperature, planet counts, proper name); null falls back to the main-sequence model.</param>
        /// <param name="edits">Renames and favourites.</param>
        /// <param name="parameters">Galaxy parameters (sector size).</param>
        /// <param name="model">Galactic rotation.</param>
        /// <param name="regions">Names the region at the star; null leaves it out.</param>
        /// <param name="currentSystem">VBID of the current system, for the badge.</param>
        /// <param name="destination">VBID of the travel destination, for the badge.</param>
        public static StarDetail Build(StarRecord star, StarSystemData? system, BrowseEdits edits, GalaxyParameters parameters, GalacticOrbitModel model,
            RegionMap? regions = null, Vbid? currentSystem = null, Vbid? destination = null)
        {
            if (star == null) throw new ArgumentNullException(nameof(star));
            if (edits == null) throw new ArgumentNullException(nameof(edits));
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            if (model == null) throw new ArgumentNullException(nameof(model));

            var pos = GalaxyPosition.Of(star);
            var (x, y, z) = pos.Galactocentric(parameters);
            bool current = currentSystem != null && currentSystem.Equals(star.Id);
            bool dest = destination != null && destination.Equals(star.Id);
            BodyEdit? edit = edits.Get(star.Id);
            string name = edit?.CustomName ?? system?.DisplayName ?? star.CatalogName;
            bool fav = edit?.Favorite ?? false;

            StarKind? kind = system?.Primary.Kind;
            bool remnant = BrowseFormat.IsRemnant(kind);
            var badges = new List<DetailBadge>
            {
                new DetailBadge(BrowseFormat.StarBadge(star.SpectralClass, kind), remnant ? DetailBadgeStyle.Neutral : DetailBadgeStyle.StarClass),
            };
            if (current) badges.Add(new DetailBadge("Current system", DetailBadgeStyle.Primary));
            if (dest) badges.Add(new DetailBadge("Destination", DetailBadgeStyle.Info));
            if (fav) badges.Add(new DetailBadge("Favorite", DetailBadgeStyle.Neutral));

            double lum, temp;
            if (system != null)
            {
                lum = system.Primary.LuminositySolar;
                temp = system.Primary.TemperatureK;
            }
            else
            {
                lum = StellarModel.MainSequenceLuminosity(star.MassSolar);
                temp = StellarModel.Temperature(lum, StellarModel.MainSequenceRadius(star.MassSolar));
            }

            var main = new List<DetailField>
            {
                new DetailField("Distance", LiveFormat.LightYears, SlotDistance),
                new DetailField("Relative velocity", LiveFormat.KilometresPerSecond, SlotRelativeVelocity),
                new DetailField("Range rate", LiveFormat.RangeRate, SlotRangeRate),
                new DetailField("Mass", BrowseFormat.SolarMass(system?.Primary.MassSolar ?? star.MassSolar)),
                new DetailField("Luminosity", BrowseFormat.SolarLuminosity(lum)),
                new DetailField("Surface temperature", BrowseFormat.Kelvin(temp)),
            };
            // The galactic centre's black hole did not form from one star.
            if (remnant && !GalacticCentre.IsCentre(star.Id)) main.Add(new DetailField("Formed as", BrowseFormat.FormedAs(star.SpectralClass, star.MassSolar)));
            if (system != null)
            {
                int moons = 0;
                foreach (BodyData p in system.Planets) moons += p.Moons.Count;
                main.Add(new DetailField("System", BrowseFormat.PlanetsAndMoons(system.Planets.Count, moons)));
            }
            main.Add(new DetailField("Position in sector", BrowseFormat.Number(pos.LocalXLy, 3) + ", " + BrowseFormat.Number(pos.LocalYLy, 3) + ", " +
                                                           BrowseFormat.Number(pos.LocalZLy, 3) + " ly"));

            double r = Math.Sqrt(x * x + y * y);
            string region = regions?.Classify(x, y, z).FullName ?? "";
            var orbit = new List<DetailField>
            {
                new DetailField("Distance from core", BrowseFormat.Number(r, 1) + " ly"),
                new DetailField("Height above plane", BrowseFormat.SignedLightYears(z)),
                new DetailField("Orbital speed", BrowseFormat.KilometresPerSecond(model.CircularSpeedKms(r))),
                new DetailField("Galactic year", BrowseFormat.Megayears(model.GalacticYearMyr(r))),
                new DetailField("Galactic longitude", LiveFormat.Degrees6, SlotGalacticLongitude),
                new DetailField("Sector", star.Id.Sector.ToString()),
            };
            if (region.Length > 0) orbit.Add(new DetailField("Region", region));

            var sections = new[] { new DetailSection(null, main), new DetailSection("GALACTIC ORBIT", orbit) };
            return new StarDetail(star, system, name, fav, badges, sections, model, x, y, z, current, dest, region);
        }

        /// <summary>Live values of this star against <paramref name="origin"/>.</summary>
        public StarMotion Motion(in GalacticState origin, double ut) => StarMotion.Compute(_model, origin, _x, _y, _z, ut);

        public override void FillLive(in GalacticState origin, double ut, double[] values)
        {
            StarMotion m = Motion(origin, ut);
            values[SlotDistance] = m.DistanceLy;
            values[SlotRelativeVelocity] = m.RelativeSpeedKms;
            values[SlotRangeRate] = m.RangeRateKms;
            values[SlotGalacticLongitude] = m.Star.LongitudeDeg;
        }
    }

    /// <summary>Planet, moon or companion-star detail (ui-design §6.3, "Body detail").</summary>
    public sealed class BodyDetail : DetailModel
    {
        public const int SlotAltitude = 0, SlotOrbitalSpeed = 1, SlotTrueAnomaly = 2, SlotMeanAnomaly = 3, SlotTimeToPeriapsis = 4, SlotTimeToApoapsis = 5;

        private BodyDetail(SystemBodyRow row, string? context, IReadOnlyList<DetailBadge> badges, IReadOnlyList<DetailSection> sections)
            : base(row.Id, row.DisplayName, row.CatalogName, row.IsFavorite, badges, sections, "Listed under Favorites.", context, row.Notes, 6)
        {
            Row = row;
        }

        public SystemBodyRow Row { get; }

        /// <summary>Builds the detail of row <paramref name="id"/> of <paramref name="view"/>; null if the body is not a row.</summary>
        public static BodyDetail? Build(SystemView view, Vbid id)
        {
            if (view == null) throw new ArgumentNullException(nameof(view));
            int index = view.IndexOf(id);
            if (index < 0) return null;
            SystemBodyRow row = view.Rows[index];
            var s = row.Spec;

            var badges = new List<DetailBadge>
            {
                new DetailBadge(row.KindLabel, DetailBadgeStyle.BodyKind),
                new DetailBadge(row.HasAtmosphere ? "Atmosphere" : "No atmosphere", DetailBadgeStyle.Neutral),
            };
            if (row.IsFavorite) badges.Add(new DetailBadge("Favorite", DetailBadgeStyle.Neutral));

            string parent = view.ParentName(row);
            string context = row.Depth > 0 ? "Moon of " + parent : "Orbits " + parent;

            var orbit = new List<DetailField>
            {
                new DetailField("Altitude", LiveFormat.SystemDistance, SlotAltitude),
                new DetailField("Orbital speed", LiveFormat.MetresPerSecond, SlotOrbitalSpeed),
                new DetailField("True anomaly", LiveFormat.Degrees4, SlotTrueAnomaly),
                new DetailField("Mean anomaly", LiveFormat.Degrees4, SlotMeanAnomaly),
                new DetailField("Time to periapsis", LiveFormat.KspDuration, SlotTimeToPeriapsis),
                new DetailField("Time to apoapsis", LiveFormat.KspDuration, SlotTimeToApoapsis),
            };
            if (row.Orbit != null)
            {
                KeplerElements el = row.Orbit.Elements;
                double pr = row.Orbit.ParentRadiusM;
                orbit.Add(new DetailField("Period", BrowseFormat.KspDuration(el.Period)));
                orbit.Add(new DetailField("Eccentricity", BrowseFormat.Number(el.Eccentricity, 4)));
                orbit.Add(new DetailField("Semi-major axis", BrowseFormat.SystemDistance(el.SemiMajorAxis)));
                orbit.Add(new DetailField("Inclination", BrowseFormat.Degrees(row.Orbit.Spec.InclinationDeg, 2)));
                orbit.Add(new DetailField("Apoapsis", BrowseFormat.SystemDistance(el.ApoapsisRadius - pr)));
                orbit.Add(new DetailField("Periapsis", BrowseFormat.SystemDistance(el.PeriapsisRadius - pr)));
            }

            string atm = s.Atmosphere == null ? "None"
                : BrowseFormat.Atmospheres(s.Atmosphere.PressureSeaLevelKPa) + ", " + BrowseFormat.Kilometres(s.Atmosphere.DepthM);
            string rotation = s.TidallyLocked ? BrowseFormat.KspDuration(s.RotationPeriodS) + " (tidally locked)" : BrowseFormat.KspDuration(s.RotationPeriodS);
            var physical = new List<DetailField>
            {
                new DetailField("Radius", BrowseFormat.SystemDistance(s.RadiusM)),
                new DetailField("Surface gravity", BrowseFormat.SurfaceGravity(row.SurfaceGravity)),
                new DetailField("Atmosphere", atm),
                new DetailField("Sphere of influence", BrowseFormat.SystemDistance(s.SphereOfInfluenceM)),
                new DetailField("Rotation period", rotation),
                new DetailField("Gravitational parameter", BrowseFormat.GravParameter(s.GravParameter)),
            };

            var sections = new[] { new DetailSection("ORBIT (LIVE)", orbit), new DetailSection("PHYSICAL", physical) };
            return new BodyDetail(row, context, badges, sections);
        }

        /// <summary>Fills the live orbit values; NaN when the body has no orbit. The origin is unused (bodies are measured from their parent).</summary>
        public override void FillLive(in GalacticState origin, double ut, double[] values)
        {
            BodyOrbit? o = Row.Orbit;
            if (o == null)
            {
                for (int i = 0; i < LiveSlotCount; i++) values[i] = double.NaN;
                return;
            }
            LiveOrbitReadout r = o.ReadoutAt(ut);
            values[SlotAltitude] = r.Altitude;
            values[SlotOrbitalSpeed] = r.Speed;
            values[SlotTrueAnomaly] = BrowseFormat.ToDegrees360(r.TrueAnomaly);
            values[SlotMeanAnomaly] = o.MeanAnomalyDegAt(ut);
            values[SlotTimeToPeriapsis] = r.TimeToPeriapsis;
            values[SlotTimeToApoapsis] = r.TimeToApoapsis;
        }

        /// <summary>The live orbit values without an origin.</summary>
        public void FillLive(double ut, double[] values) => FillLive(default, ut, values);
    }

    /// <summary>Result of a rename or favourite action: what to show and the toast to raise.</summary>
    public sealed class EditOutcome
    {
        internal EditOutcome(bool changed, string displayName, string? toastTitle, string? toastMessage)
        {
            Changed = changed;
            DisplayName = displayName;
            ToastTitle = toastTitle;
            ToastMessage = toastMessage;
        }

        /// <summary>False when nothing changed (no toast, no rebuild needed).</summary>
        public bool Changed { get; }

        /// <summary>The name to show now. For a materialized body, the plugin also pushes it to <c>bodyDisplayName</c>.</summary>
        public string DisplayName { get; }

        public string? ToastTitle { get; }
        public string? ToastMessage { get; }
    }

    /// <summary>
    /// The rename and favourite flows of the detail pane and list rows, through <see cref="DeltaLayer"/> (which applies
    /// <see cref="NameSanitizer"/>). Main thread only, because the layer is. Re-capture <see cref="BrowseEdits"/> afterwards.
    /// </summary>
    public static class EditActions
    {
        /// <summary>
        /// Renames <paramref name="id"/>. Blank (or fully sanitized-away) input restores <paramref name="generatedName"/>.
        /// Toasts: "Renamed" / "PG 12.-3.0-42 is now Hjalmar's Star." or "Original name restored" / "Showing PG 12.-3.0-42 again."
        /// </summary>
        public static EditOutcome Rename(DeltaLayer layer, Vbid id, string? input, string generatedName)
        {
            if (layer == null) throw new ArgumentNullException(nameof(layer));
            if (id == null) throw new ArgumentNullException(nameof(id));
            string? before = layer.Get(id)?.CustomName;
            string beforeName = before ?? generatedName;
            string? clean = NameSanitizer.Clean(input);
            if (string.Equals(clean, before, StringComparison.Ordinal)) return new EditOutcome(false, beforeName, null, null);
            layer.Rename(id, clean);
            if (clean == null) return new EditOutcome(true, generatedName, "Original name restored", "Showing " + generatedName + " again.");
            return new EditOutcome(true, clean, "Renamed", beforeName + " is now " + clean + ".");
        }

        /// <summary>The "Restore original name" button.</summary>
        public static EditOutcome RestoreName(DeltaLayer layer, Vbid id, string generatedName) => Rename(layer, id, null, generatedName);

        /// <summary>Sets the favourite flag. Toasts "Added to favorites" / "Removed from favorites" with the name.</summary>
        public static EditOutcome SetFavorite(DeltaLayer layer, Vbid id, bool favorite, string displayName)
        {
            if (layer == null) throw new ArgumentNullException(nameof(layer));
            if (id == null) throw new ArgumentNullException(nameof(id));
            if (layer.IsFavorite(id) == favorite) return new EditOutcome(false, displayName, null, null);
            layer.SetFavorite(id, favorite);
            return new EditOutcome(true, displayName, favorite ? "Added to favorites" : "Removed from favorites", displayName);
        }

        /// <summary>The row star button.</summary>
        public static EditOutcome ToggleFavorite(DeltaLayer layer, Vbid id, string displayName) =>
            SetFavorite(layer, id, !(layer ?? throw new ArgumentNullException(nameof(layer))).IsFavorite(id), displayName);
    }
}
