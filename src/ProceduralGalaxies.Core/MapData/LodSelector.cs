using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Model;

namespace ProceduralGalaxies.Core.MapData
{
    /// <summary>How a cloud cell is drawn (ui-design §7, research 04 §4.1).</summary>
    public enum LodTier
    {
        /// <summary>Too far or too zoomed out: covered by the galaxy-scale clouds / baked cubemap, nothing per cell.</summary>
        Galaxy,
        /// <summary>One soft cloud from <see cref="CloudCellInfo"/>.</summary>
        Cloud,
        /// <summary>Individual star sprites from <see cref="VisibleStarQuery"/>.</summary>
        Stars,
        /// <summary>Resolved stars, and this cell holds the current system, which is drawn as real bodies.</summary>
        CurrentSystem,
    }

    /// <summary>Distances and view widths that switch tiers. Defaults follow the mockup's "Draw as clouds beyond 2048 ly" and "Resolve stars within 256 ly".</summary>
    public sealed class LodSettings
    {
        public LodSettings(double cloudBeyondLy = 2048, double resolveWithinLy = 256, double resolveMaxViewWidthLy = 400,
            double currentSystemMaxViewWidthLy = 0.05, double hysteresis = 0.15)
        {
            if (!(cloudBeyondLy > 0)) throw new ArgumentOutOfRangeException(nameof(cloudBeyondLy));
            if (!(resolveWithinLy >= 0)) throw new ArgumentOutOfRangeException(nameof(resolveWithinLy));
            if (!(resolveMaxViewWidthLy > 0)) throw new ArgumentOutOfRangeException(nameof(resolveMaxViewWidthLy));
            if (!(currentSystemMaxViewWidthLy > 0)) throw new ArgumentOutOfRangeException(nameof(currentSystemMaxViewWidthLy));
            if (!(hysteresis >= 0 && hysteresis < 0.9)) throw new ArgumentOutOfRangeException(nameof(hysteresis));
            CloudBeyondLy = cloudBeyondLy;
            ResolveWithinLy = resolveWithinLy;
            ResolveMaxViewWidthLy = resolveMaxViewWidthLy;
            CurrentSystemMaxViewWidthLy = currentSystemMaxViewWidthLy;
            Hysteresis = hysteresis;
        }

        /// <summary>Cells farther than this from the focus (or any cell while the view is wider than this) are <see cref="LodTier.Galaxy"/>.</summary>
        public double CloudBeyondLy { get; }

        /// <summary>Cells within this distance of the focus resolve into stars, if the view is narrow enough.</summary>
        public double ResolveWithinLy { get; }

        /// <summary>Stars resolve only while the view is at most this wide (ly across the screen). Use 0 view width for an in-flight sky.</summary>
        public double ResolveMaxViewWidthLy { get; }

        /// <summary>The current system's cell becomes <see cref="LodTier.CurrentSystem"/> once the view is at most this wide.</summary>
        public double CurrentSystemMaxViewWidthLy { get; }

        /// <summary>
        /// Fractional dead band around every threshold: a cell moves to a finer tier at threshold × (1 − h) and back
        /// only beyond threshold × (1 + h), so a camera hovering at a boundary does not make it flicker.
        /// </summary>
        public double Hysteresis { get; }
    }

    /// <summary>One cell's tier in a <see cref="LodFrame"/>.</summary>
    public readonly struct CellLod
    {
        public CellLod(CellCoord cell, LodTier tier)
        {
            Cell = cell;
            Tier = tier;
        }

        public CellCoord Cell { get; }
        public LodTier Tier { get; }
    }

    /// <summary>Result of <see cref="LodSelector.Update"/>.</summary>
    public sealed class LodFrame
    {
        internal LodFrame(List<CellLod> cells, HashSet<SectorCoord> resolved, bool changed)
        {
            Cells = cells;
            ResolvedSectors = resolved;
            Changed = changed;
        }

        /// <summary>Every candidate cell finer than <see cref="LodTier.Galaxy"/>.</summary>
        public IReadOnlyList<CellLod> Cells { get; }

        /// <summary>Sectors of the Stars and CurrentSystem cells: pass to <see cref="VisibleStarRequest"/>.</summary>
        public IReadOnlyCollection<SectorCoord> ResolvedSectors { get; }

        /// <summary>True when any cell changed tier since the previous update (time to re-run the visible-star query).</summary>
        public bool Changed { get; }
    }

    /// <summary>
    /// Camera-dependent tier selection with hysteresis. Keeps each cell's previous tier, so call it from one thread
    /// (the renderer's update, e.g. at 10 Hz or when the camera moved). Use a small grid (1–2 sectors per cell) when
    /// its Stars cells feed the visible-star query; a cell's tier never skips the hysteresis band.
    /// </summary>
    public sealed class LodSelector
    {
        private Dictionary<CellCoord, LodTier> _previous = new Dictionary<CellCoord, LodTier>();

        public LodSelector(CloudGrid grid, LodSettings settings)
        {
            Grid = grid ?? throw new ArgumentNullException(nameof(grid));
            Settings = settings ?? throw new ArgumentNullException(nameof(settings));
        }

        public CloudGrid Grid { get; }
        public LodSettings Settings { get; }

        /// <summary>Cells worth passing to <see cref="Update"/>: all within the cloud distance (plus the hysteresis band) of the focus.</summary>
        public List<CellCoord> CandidateCells(GalaxyPosition focus) =>
            Grid.CellsWithin(focus, Settings.CloudBeyondLy * (1 + Settings.Hysteresis));

        /// <summary>Tier of one cell given its previous tier. Pure.</summary>
        public LodTier Select(LodTier previous, double distanceLy, double viewWidthLy, bool holdsCurrentSystem)
        {
            LodSettings s = Settings;
            if (!Within(distanceLy, s.CloudBeyondLy, previous >= LodTier.Cloud) || !Within(viewWidthLy, s.CloudBeyondLy, previous >= LodTier.Cloud))
                return LodTier.Galaxy;
            bool stars = previous >= LodTier.Stars;
            if (!Within(distanceLy, s.ResolveWithinLy, stars) || !Within(viewWidthLy, s.ResolveMaxViewWidthLy, stars))
                return LodTier.Cloud;
            if (holdsCurrentSystem && Within(viewWidthLy, s.CurrentSystemMaxViewWidthLy, previous == LodTier.CurrentSystem))
                return LodTier.CurrentSystem;
            return LodTier.Stars;
        }

        /// <summary>
        /// Selects tiers for the candidate cells. <paramref name="viewWidthLy"/> is how many light-years the screen spans
        /// (0 for a sky seen from inside a system). <paramref name="currentSystem"/> is where the active vessel's system is, if any.
        /// </summary>
        public LodFrame Update(GalaxyPosition focus, double viewWidthLy, IEnumerable<CellCoord> candidates, GalaxyPosition? currentSystem = null)
        {
            if (candidates == null) throw new ArgumentNullException(nameof(candidates));
            CellCoord? currentCell = currentSystem.HasValue ? Grid.CellOf(currentSystem.Value) : (CellCoord?)null;
            var next = new Dictionary<CellCoord, LodTier>();
            var cells = new List<CellLod>();
            var resolved = new HashSet<SectorCoord>();
            bool changed = false;
            foreach (CellCoord c in candidates)
            {
                if (next.ContainsKey(c)) continue;
                _previous.TryGetValue(c, out LodTier prev); // missing = Galaxy
                LodTier t = Select(prev, Grid.DistanceToCellLy(focus, c), viewWidthLy, currentCell == c);
                if (t != prev) changed = true;
                if (t == LodTier.Galaxy) continue;
                next[c] = t;
                cells.Add(new CellLod(c, t));
                if (t >= LodTier.Stars)
                    foreach (SectorCoord s in Grid.Sectors(c)) resolved.Add(s);
            }
            foreach (var kv in _previous)
                if (!next.ContainsKey(kv.Key)) { changed = true; break; } // a cell dropped out of the candidates
            _previous = next;
            return new LodFrame(cells, resolved, changed);
        }

        /// <summary>Forgets all previous tiers (e.g. after a jump or a settings change).</summary>
        public void Reset() => _previous = new Dictionary<CellCoord, LodTier>();

        private bool Within(double value, double threshold, bool alreadyInside) =>
            value <= threshold * (alreadyInside ? 1 + Settings.Hysteresis : 1 - Settings.Hysteresis);
    }
}
