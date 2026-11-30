using UnityEngine;

namespace ProceduralGalaxies.UI
{
    /// <summary>
    /// The stock-toolbar icon, drawn in code (docs/ui/ui-design.md §10): a Primary
    /// rounded square with a two-armed PrimaryForeground spiral, matching the mockup's
    /// launcher. Coverage is super-sampled 4x4 per pixel so the edges are smooth.
    /// </summary>
    internal static class ToolbarIcon
    {
        public const int Size = 38;

        private const int Samples = 4;
        private const float Corner = 8f;      // rounded-square corner radius, px
        private const float Inset = 1f;       // gap between the square and the texture edge
        private const float CoreRadius = 3.2f;
        private const float ArmInner = 2.5f;
        private const float ArmOuter = 15f;
        private const float Winding = 0.3f;   // log-spiral b: theta = ln(r) / b

        public static Texture2D Create()
        {
            var tex = new Texture2D(Size, Size, TextureFormat.ARGB32, false)
            {
                name = "PG_ToolbarIcon",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                // Kept across Resources.UnloadUnusedAssets on scene loads; the button
                // holds the only reference and a stock unload would blank it.
                hideFlags = HideFlags.DontUnloadUnusedAsset,
            };

            Color bg = Theme.Primary;
            Color fg = Theme.PrimaryForeground;
            var pixels = new Color[Size * Size];
            float step = 1f / Samples;

            for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                int inSquare = 0, inGlyph = 0;
                for (int sy = 0; sy < Samples; sy++)
                for (int sx = 0; sx < Samples; sx++)
                {
                    float px = x + (sx + 0.5f) * step;
                    float py = y + (sy + 0.5f) * step;
                    if (!InRoundedSquare(px, py)) continue;
                    inSquare++;
                    if (InSpiral(px - Size * 0.5f, py - Size * 0.5f)) inGlyph++;
                }

                float n = Samples * Samples;
                float a = inSquare / n;
                float g = inSquare == 0 ? 0f : inGlyph / (float)inSquare;
                Color c = Color.Lerp(bg, fg, g);
                c.a = a;
                pixels[y * Size + x] = c;
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            return tex;
        }

        private static bool InRoundedSquare(float px, float py)
        {
            float half = Size * 0.5f - Inset;
            float qx = Mathf.Abs(px - Size * 0.5f) - (half - Corner);
            float qy = Mathf.Abs(py - Size * 0.5f) - (half - Corner);
            float outside = new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude;
            float inside = Mathf.Min(Mathf.Max(qx, qy), 0f);
            return outside + inside - Corner <= 0f;
        }

        /// <summary>A bright core plus two logarithmic arms that taper outwards.</summary>
        private static bool InSpiral(float dx, float dy)
        {
            float r = Mathf.Sqrt(dx * dx + dy * dy);
            if (r <= CoreRadius) return true;
            if (r < ArmInner || r > ArmOuter) return false;

            float theta = Mathf.Atan2(dy, dx);
            float armTheta = Mathf.Log(r) / Winding;
            float halfWidth = Mathf.Lerp(1.9f, 0.7f, (r - ArmInner) / (ArmOuter - ArmInner));

            for (int arm = 0; arm < 2; arm++)
            {
                float d = Mathf.DeltaAngle((theta) * Mathf.Rad2Deg,
                                           (armTheta + arm * Mathf.PI) * Mathf.Rad2Deg) * Mathf.Deg2Rad;
                if (Mathf.Abs(d) * r <= halfWidth) return true;
            }
            return false;
        }
    }
}
