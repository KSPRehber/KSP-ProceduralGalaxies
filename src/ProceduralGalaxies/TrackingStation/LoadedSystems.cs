using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Pool;

namespace ProceduralGalaxies.TrackingStation
{
    /// <summary>A generated system KSP has loaded: its star, the pool's ProxyStar body showing it, and the pool group.</summary>
    internal sealed class LoadedSystem
    {
        internal LoadedSystem(Vbid star, CelestialBody body, int group)
        {
            Star = star;
            Body = body;
            Group = group;
        }

        public Vbid Star { get; }
        public CelestialBody Body { get; }
        public int Group { get; }

        /// <summary>The name KSP shows for the star (the generated one, without the grammar tag).</summary>
        public string Name => Body != null ? LoadedSystems.BodyName(Body) : Star.ToString();
    }

    /// <summary>
    /// The generated systems KSP has loaded, read from the body pool: one per slot group whose ProxyStar shows a star. Today
    /// that is group 0 only; when double pool step 2 loads systems into group 1, its ProxyStar shows a star the same way and
    /// the system appears here (and in the Tracking Station's list and "Systems in KSP" box) with no change. Main thread.
    /// </summary>
    internal static class LoadedSystems
    {
        internal static List<LoadedSystem> All()
        {
            var list = new List<LoadedSystem>();
            int loading = Swap.SplitLoad.LoadingGroup;
            for (int g = 0; g < PoolRegistry.GroupCount; g++)
            {
                // A group a split load is still applying (double pool step 7) is not loaded yet: the scenario records it empty.
                if (g == loading) continue;
                PoolSlot proxy = PoolRegistry.ProxyOf(g);
                if (proxy?.Body != null && proxy.CurrentId != null) list.Add(new LoadedSystem(proxy.CurrentId, proxy.Body, g));
            }
            return list;
        }

        /// <summary>The loaded system <paramref name="star"/>, or null when KSP does not have it loaded.</summary>
        internal static LoadedSystem Find(Vbid star)
        {
            if (star == null) return null;
            foreach (LoadedSystem s in All())
                if (s.Star.Equals(star)) return s;
            return null;
        }

        /// <summary>A KSP display name without its Lingoona grammar tag ("Kerbin^N" → "Kerbin").</summary>
        internal static string CleanName(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            int caret = name.IndexOf('^');
            return caret > 0 ? name.Substring(0, caret) : name;
        }

        /// <summary>A body's display name as KSP shows it, localized and without the grammar tag.</summary>
        internal static string BodyName(CelestialBody body)
        {
            if (body == null) return "?";
            try
            {
                return body.displayName.LocalizeRemoveGender();
            }
            catch (Exception)
            {
                return CleanName(body.displayName) ?? body.bodyName;
            }
        }
    }
}
