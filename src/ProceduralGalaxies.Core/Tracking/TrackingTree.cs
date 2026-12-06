using System;
using System.Collections.Generic;

namespace ProceduralGalaxies.Core.Tracking
{
    /// <summary>
    /// Builds the Tracking Station list (docs/double-pool-plan.md step 4b): every vessel, live and parked, grouped star →
    /// planet or moon → vessel, filtered by the header (star, body, scope) and by stock's type toggles, flattened into rows
    /// for a virtualized list. Pure; the plugin rebuilds it on events or a few times a second, never per frame.
    /// <para>Order: Kerbol, then loaded systems (by pool group), then parked systems, most recently left first. Bodies follow
    /// their place in the system (the star, then each planet followed by its moons); vessels sort by name. A star or body
    /// with no vessel left after filtering is not shown.</para>
    /// </summary>
    public static class TrackingTree
    {
        public static TrackingView Build(IReadOnlyList<TrackedStar> stars, IReadOnlyList<TrackedBody> bodies, IReadOnlyList<TrackedVessel> vessels,
            TrackingFilter? filter, double nowUt, double daySeconds, double yearSeconds)
        {
            filter ??= TrackingFilter.All;
            var starByKey = new Dictionary<string, TrackedStar>(StringComparer.Ordinal);
            foreach (TrackedStar s in stars) starByKey[s.Key] = s;
            var bodyByKey = new Dictionary<string, TrackedBody>(StringComparer.Ordinal);
            foreach (TrackedBody b in bodies) bodyByKey[b.Key] = b;

            // Every star and body that has any vessel (for the pickers), and the shown vessels by star and body.
            var anyStar = new HashSet<string>(StringComparer.Ordinal);
            var anyBody = new HashSet<string>(StringComparer.Ordinal);
            var shown = new Dictionary<string, Dictionary<string, List<TrackedVessel>>>(StringComparer.Ordinal);
            int shownCount = 0;
            foreach (TrackedVessel v in vessels)
            {
                // A vessel whose star or body the caller did not describe still shows, under its key.
                if (!starByKey.ContainsKey(v.StarKey)) starByKey[v.StarKey] = new TrackedStar(v.StarKey, v.StarKey, StarPlace.Parked);
                if (!bodyByKey.ContainsKey(v.BodyKey)) bodyByKey[v.BodyKey] = new TrackedBody(v.BodyKey, v.StarKey, v.BodyKey, null);
                anyStar.Add(v.StarKey);
                anyBody.Add(v.BodyKey);
                if (!Passes(v, filter)) continue;
                if (!shown.TryGetValue(v.StarKey, out var byBody)) shown[v.StarKey] = byBody = new Dictionary<string, List<TrackedVessel>>(StringComparer.Ordinal);
                if (!byBody.TryGetValue(v.BodyKey, out var list)) byBody[v.BodyKey] = list = new List<TrackedVessel>();
                list.Add(v);
                shownCount++;
            }

            var starOrder = new List<TrackedStar>();
            foreach (string k in anyStar) starOrder.Add(starByKey[k]);
            starOrder.Sort(CompareStars);

            var rows = new List<TrackingRow>();
            foreach (TrackedStar star in starOrder)
            {
                if (!shown.TryGetValue(star.Key, out var byBody)) continue;
                var bodyOrder = new List<TrackedBody>();
                int starCount = 0;
                foreach (var kv in byBody)
                {
                    bodyOrder.Add(bodyByKey[kv.Key]);
                    starCount += kv.Value.Count;
                }
                bodyOrder.Sort(CompareBodies);
                rows.Add(new TrackingRow(TrackingRowKind.Star, star, null, null, star.Name,
                    TrackingText.StarTag(star.Place, star.LeftUt, nowUt, daySeconds, yearSeconds), starCount));
                foreach (TrackedBody body in bodyOrder)
                {
                    List<TrackedVessel> list = byBody[body.Key];
                    list.Sort(CompareVessels);
                    rows.Add(new TrackingRow(TrackingRowKind.Body, star, body, null, body.Name, "", list.Count));
                    foreach (TrackedVessel v in list)
                        rows.Add(new TrackingRow(TrackingRowKind.Vessel, star, body, v, v.Name, v.Status, 0));
                }
            }

            var starOptions = new List<TrackingOption>();
            foreach (TrackedStar s in starOrder) starOptions.Add(new TrackingOption(s.Key, s.Name));

            var bodyList = new List<TrackedBody>();
            foreach (string k in anyBody)
            {
                TrackedBody b = bodyByKey[k];
                if (filter.StarKey == null || string.Equals(b.StarKey, filter.StarKey, StringComparison.Ordinal)) bodyList.Add(b);
            }
            var starRank = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < starOrder.Count; i++) starRank[starOrder[i].Key] = i;
            bodyList.Sort((a, b) =>
            {
                int ra = starRank.TryGetValue(a.StarKey, out int x) ? x : int.MaxValue;
                int rb = starRank.TryGetValue(b.StarKey, out int y) ? y : int.MaxValue;
                return ra != rb ? ra.CompareTo(rb) : CompareBodies(a, b);
            });
            var bodyOptions = new List<TrackingOption>();
            foreach (TrackedBody b in bodyList) bodyOptions.Add(new TrackingOption(b.Key, b.Name));

            return new TrackingView(rows, starOptions, bodyOptions, shownCount, vessels.Count);
        }

        /// <summary>The header's filters and stock's type toggles (<see cref="TrackedVessel.TypeShown"/>).</summary>
        public static bool Passes(TrackedVessel v, TrackingFilter filter)
        {
            if (!v.TypeShown) return false;
            if (filter.Scope == TrackingScope.InKsp && v.Parked) return false;
            if (filter.Scope == TrackingScope.Parked && !v.Parked) return false;
            if (filter.StarKey != null && !string.Equals(v.StarKey, filter.StarKey, StringComparison.Ordinal)) return false;
            if (filter.BodyKey != null && !string.Equals(v.BodyKey, filter.BodyKey, StringComparison.Ordinal)) return false;
            return true;
        }

        public static int CompareStars(TrackedStar a, TrackedStar b)
        {
            if (a.Place != b.Place) return ((int)a.Place).CompareTo((int)b.Place);
            if (a.Place == StarPlace.Loaded && a.LoadOrder != b.LoadOrder) return a.LoadOrder.CompareTo(b.LoadOrder);
            if (a.Place == StarPlace.Parked)
            {
                bool na = double.IsNaN(a.LeftUt), nb = double.IsNaN(b.LeftUt);
                if (na != nb) return na ? 1 : -1;
                if (!na && a.LeftUt != b.LeftUt) return b.LeftUt.CompareTo(a.LeftUt); // most recently left first
            }
            int c = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            return c != 0 ? c : string.CompareOrdinal(a.Key, b.Key);
        }

        public static int CompareBodies(TrackedBody a, TrackedBody b)
        {
            int n = Math.Min(a.Order.Length, b.Order.Length);
            for (int i = 0; i < n; i++)
                if (a.Order[i] != b.Order[i]) return a.Order[i].CompareTo(b.Order[i]);
            if (a.Order.Length != b.Order.Length) return a.Order.Length.CompareTo(b.Order.Length); // a planet before its moons
            int c = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            return c != 0 ? c : string.CompareOrdinal(a.Key, b.Key);
        }

        public static int CompareVessels(TrackedVessel a, TrackedVessel b)
        {
            int c = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            return c != 0 ? c : string.CompareOrdinal(a.Key, b.Key);
        }
    }
}
