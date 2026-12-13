using System;
using ProceduralGalaxies.Core.Ksp;

namespace ProceduralGalaxies.Core.Surface.Variety
{
    /// <summary>
    /// The frozen L1-v4, L2-v4 and L3-v4 look keys (research 30 §8.5): what the 2026-12-09 variety audit called a body's
    /// "look" at each level of detail. Frozen: the same text is computed from every later surface version, so a later key
    /// (L3-v5 and on) can add dimensions but the v4 numbers can never be met by narrowing these. Never change a key's
    /// text or its thresholds; add a new key class instead.
    /// <list type="bullet">
    /// <item>L1: body kind × surface style ("Moon/Classic").</item>
    /// <item>L2: L1 + ocean, polar caps, cloud kind (<see cref="CloudLook.For(Ksp.KspBodySpec)"/>, "None" without clouds), glow.</item>
    /// <item>L3: L2 + mountains, crater regime (none, sparse below 0.15 presence, moderate below 0.4, heavy), the three
    /// B3 feature flags (V volcano, B basin, C canyon) and the six B6 landform flags (D dunes, M mesas, R rifts, Y rayed
    /// craters, N vent fields, L lava lakes).</item>
    /// </list>
    /// Pure functions of the stored <see cref="SurfaceSpec"/> and the cloud kind; no allocation beyond the returned string.
    /// </summary>
    public static class LookKeyV4
    {
        /// <summary>The cloud name of a body without a cloud layer.</summary>
        public const string NoCloud = "None";

        /// <summary>The L1-v4 key, also the audit's "class": body kind × surface style.</summary>
        public static string Class(SurfaceSpec s)
        {
            if (s == null) throw new ArgumentNullException(nameof(s));
            return KindName(s.Kind) + "/" + StyleName(s.Style);
        }

        /// <summary>The L1-v4 key (same as <see cref="Class"/>).</summary>
        public static string L1(SurfaceSpec s) => Class(s);

        /// <summary>The L2-v4 key.</summary>
        public static string L2(SurfaceSpec s, CloudLook? cloud) =>
            Class(s) + " ocean=" + Bit(s.HasOcean) + " caps=" + Bit(s.HasPolarCaps) + " cloud=" + CloudName(cloud) + " glow=" + Bit(s.Glows);

        /// <summary>The L3-v4 key.</summary>
        public static string L3(SurfaceSpec s, CloudLook? cloud) =>
            L2(s, cloud) + " mtn=" + Bit(s.HasMountains) + " craters=" + CraterRegime(s) + " feat=" + FeatureFlags(s) + " land=" + LandformFlags(s);

        /// <summary>The L3-v4 key of a mapped body, or null when it has no surface (giants).</summary>
        public static string? L3(KspBodySpec ksp)
        {
            if (ksp == null) throw new ArgumentNullException(nameof(ksp));
            SurfaceSpec? s = ksp.Appearance?.Surface;
            return s == null ? null : L3(s, CloudLook.For(ksp));
        }

        /// <summary>The cloud part of L2: the cloud kind's name, or <see cref="NoCloud"/>.</summary>
        public static string CloudName(CloudLook? cloud) => cloud == null ? NoCloud : CloudKindName(cloud.Kind);

        /// <summary>Crater regime: none, sparse (presence below 0.15), moderate (below 0.4) or heavy.</summary>
        public static string CraterRegime(SurfaceSpec s) =>
            !s.HasCraters ? "none" : s.CraterPresence < 0.15 ? "sparse" : s.CraterPresence < 0.4 ? "moderate" : "heavy";

        /// <summary>The B3 feature flags: V volcano, B basin, C canyon, "-" where absent.</summary>
        public static string FeatureFlags(SurfaceSpec s) =>
            new string(new[]
            {
                s.Features.VolcanoCount > 0 ? 'V' : '-',
                s.Features.BasinCount > 0 ? 'B' : '-',
                s.Features.CanyonCount > 0 ? 'C' : '-',
            });

        /// <summary>The B6 landform flags: D dunes, M mesas, R rifts, Y rayed craters, N vent fields, L lava lakes.</summary>
        public static string LandformFlags(SurfaceSpec s) =>
            new string(new[]
            {
                s.Landforms.DuneFieldCount > 0 ? 'D' : '-',
                s.Landforms.MesaFieldCount > 0 ? 'M' : '-',
                s.Landforms.RiftCount > 0 ? 'R' : '-',
                s.Landforms.RayCraterCount > 0 ? 'Y' : '-',
                s.Landforms.VentFieldCount > 0 ? 'N' : '-',
                s.Landforms.LavaLakeCount > 0 ? 'L' : '-',
            });

        private static string Bit(bool b) => b ? "1" : "0";

        // Version-4 names spelled out rather than Enum.ToString(), so renaming an enum member can never change a frozen key;
        // members added later take their enum name.
        private static string KindName(Systems.BodyKind k)
        {
            switch (k)
            {
                case Systems.BodyKind.Lava: return "Lava";
                case Systems.BodyKind.Rocky: return "Rocky";
                case Systems.BodyKind.Ocean: return "Ocean";
                case Systems.BodyKind.Ice: return "Ice";
                case Systems.BodyKind.MiniNeptune: return "MiniNeptune";
                case Systems.BodyKind.IceGiant: return "IceGiant";
                case Systems.BodyKind.GasGiant: return "GasGiant";
                case Systems.BodyKind.HotJupiter: return "HotJupiter";
                case Systems.BodyKind.Moon: return "Moon";
                case Systems.BodyKind.IcyMoon: return "IcyMoon";
                default: return k.ToString();
            }
        }

        private static string StyleName(SurfaceStyle s)
        {
            switch (s)
            {
                case SurfaceStyle.Classic: return "Classic";
                case SurfaceStyle.IronRed: return "IronRed";
                case SurfaceStyle.Desert: return "Desert";
                case SurfaceStyle.Carbon: return "Carbon";
                case SurfaceStyle.Sulfur: return "Sulfur";
                case SurfaceStyle.Nitrogen: return "Nitrogen";
                case SurfaceStyle.TigerStripes: return "TigerStripes";
                case SurfaceStyle.Archipelago: return "Archipelago";
                case SurfaceStyle.DarkRubble: return "DarkRubble";
                default: return s.ToString();
            }
        }

        /// <summary>Cloud kinds of <see cref="CloudLook"/> version 2 spelled out; a later kind takes its enum name.</summary>
        private static string CloudKindName(CloudKind k)
        {
            switch (k)
            {
                case CloudKind.Wet: return "Wet";
                case CloudKind.Deck: return "Deck";
                case CloudKind.Haze: return "Haze";
                case CloudKind.Wisps: return "Wisps";
                case CloudKind.Scattered: return "Scattered";
                default: return k.ToString();
            }
        }
    }
}
