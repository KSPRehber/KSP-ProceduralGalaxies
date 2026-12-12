using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.GoldenCheck;

namespace ProceduralGalaxies.Core.Tests.Surface.Hooks
{
    /// <summary>
    /// Digests of every cosmetic output the hooks are wired into (surface features W7), over the golden bodies: the cloud
    /// layer and its three maps, the scatter style, a few ground-map blocks and the glow decision. The expected values were
    /// taken on sf-integration a95b3cb, before the hooks existed, so a test that compares them proves the wiring changes no
    /// cosmetic output.
    /// </summary>
    internal static class CosmeticBaseline
    {
        /// <summary>Every golden body with a surface: its mapped spec and its surface.</summary>
        public static IEnumerable<(KspBodySpec Ksp, SurfaceSpec Surface)> Bodies()
        {
            foreach (var (_, spec) in Golden.SystemsForSurfaces())
                foreach (var (k, s) in SurfaceDigest.Surfaces(spec))
                    yield return (k, s);
        }

        public sealed class Digest
        {
            private ulong _h = 0xCBF29CE484222325UL;

            public ulong Value => _h;

            public void Add(ulong v)
            {
                for (int i = 0; i < 8; i++)
                {
                    _h ^= (v >> (8 * i)) & 0xFF;
                    _h *= 0x100000001B3UL;
                }
            }

            public void Add(double v) => Add((ulong)BitConverter.DoubleToInt64Bits(v));
            public void Add(float v) => Add((ulong)(uint)BitConverter.SingleToInt32Bits(v));
            public void Add(bool v) => Add(v ? 1UL : 0UL);
            public void Add(int v) => Add((ulong)(long)v);

            public void Add(byte[] bytes)
            {
                Add(bytes.Length);
                foreach (byte b in bytes)
                {
                    _h ^= b;
                    _h *= 0x100000001B3UL;
                }
            }

            public void Add(float[] values)
            {
                Add(values.Length);
                foreach (float v in values) Add(v);
            }

            public void Add(SurfaceColor c)
            {
                Add(c.R);
                Add(c.G);
                Add(c.B);
            }
        }

        private static void Cloud(Digest d, CloudLook? c)
        {
            d.Add(c != null);
            if (c == null) return;
            d.Add(c.Seed);
            d.Add((int)c.Kind);
            d.Add(c.Coverage);
            d.Add(c.AltitudeM);
            d.Add(c.Color);
            d.Add(c.Opacity);
            d.Add(c.Banding);
            d.Add(c.Polar);
            d.Add(c.Streak);
            d.Add(c.Softness);
            d.Add(c.ShadeDepth);
            d.Add(c.FullCover);
            Cloud(d, c.Upper);
        }

        /// <summary>The cloud layers' parameters, and the cover, shade and type maps at width 64 of every tenth layer.</summary>
        public static ulong Clouds()
        {
            var d = new Digest();
            int n = 0;
            foreach (var (k, _) in Bodies())
            {
                CloudLook? c = CloudLook.For(k);
                Cloud(d, c);
                if (c == null || n++ % 10 != 0) continue;
                d.Add(CloudLook.Build(c, 64));
                d.Add(CloudLook.BuildTypes(c, 64));
                if (c.FullCover) d.Add(CloudLook.BuildShade(c, 64));
                if (c.Upper != null) d.Add(CloudLook.Build(c.Upper, 64));
            }
            return d.Value;
        }

        /// <summary>The scatter style of every body.</summary>
        public static ulong Scatter()
        {
            var d = new Digest();
            foreach (var (_, s) in Bodies())
            {
                ScatterStyle? st = ScatterRules.For(s);
                d.Add(st != null);
                if (st == null) continue;
                d.Add((int)st.Asset);
                d.Add(st.Tint);
                d.Add(st.Density);
            }
            return d.Value;
        }

        /// <summary>
        /// The glow decision of every body through the wired path PGGlowMod reads (<see cref="Core.Surface.Hooks.GlowLook.For(SurfaceSpec)"/>):
        /// its glow, digested as the spec's was before the wiring, so the pinned value is the same. <paramref name="colouredOrMoved"/>
        /// counts bodies whose wired glow differs from the spec's or carries a colour (PGGlowMod would then leave the lava
        /// colour): 0 for every body before version 5.
        /// </summary>
        public static ulong Glow(out int colouredOrMoved)
        {
            var d = new Digest();
            colouredOrMoved = 0;
            foreach (var (_, s) in Bodies())
            {
                Core.Surface.Hooks.GlowLook g = Core.Surface.Hooks.GlowLook.For(s);
                d.Add(g.Glows);
                if (g.Glows != s.Glows || g.Color.HasValue) colouredOrMoved++;
            }
            return d.Value;
        }

        /// <summary>
        /// Two ground-map blocks (8 × 8 at level 0, one sample per texel; 8 × 8 at level 3, supersampled) of every fifth body,
        /// under a direction that moves with the body: every texel's colour, strata, normal, weights and height.
        /// </summary>
        public static ulong GroundMap()
        {
            var d = new Digest();
            var settings = new GroundMapSettings(64, 8, 4, 2);
            int n = 0;
            foreach (var (_, s) in Bodies())
            {
                if (n++ % 5 != 0) continue;
                var field = new TerrainField(s);
                int face = n % 6;
                foreach (int level in new[] { 0, 3 })
                {
                    GroundMapTile t = Core.Surface.GroundMap.Bake(field, settings, new GroundMapRect(face, level, -4 + n % 7, -4 - n % 5, 8, 8));
                    d.Add(t.ColourStrata);
                    d.Add(t.Normal);
                    d.Add(t.Weights);
                    d.Add(t.Heights);
                    d.Add(t.StrataScaleM);
                }
            }
            return d.Value;
        }
    }
}
