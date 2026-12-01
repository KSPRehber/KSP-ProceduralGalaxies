using System;
using System.Collections.Generic;
using ProceduralGalaxies.Core.Surface;
using UnityEngine;

namespace ProceduralGalaxies.Pool
{
    /// <summary>
    /// A pool slot's biome map, from the same <see cref="TerrainField"/> as its terrain (docs/p3-plan.md step 6, research
    /// 15 §6). Stock reads biomes three ways, and each one is served:
    /// <list type="bullet">
    /// <item><see cref="GetAtt"/> (science, resources, landed-at): answered exactly from the field.</item>
    /// <item><c>Attributes</c> (R&amp;D archive, resource summaries, ROC checks): the biomes that occur on this body, with
    /// display names filled in by hand (FormatLocalizationTags only runs in CelestialBody.Awake).</item>
    /// <item>The pixel data (<c>CompileToTexture</c>, the biome debug overlay, GetPixelColor): a low-resolution biome
    /// texture in stock's layout, x = (90° − longitude) / 360, y = 0.5 + latitude / π (the scaled-map layout, step 0).</item>
    /// </list>
    /// Biome names carry no underscores or digits: science subject IDs embed them with spaces removed.
    /// </summary>
    public sealed class PGBiomeMap : CBAttributeMapSO
    {
        public const int TextureWidth = 512, TextureHeight = 256;

        [NonSerialized] public TerrainField Field;

        private static readonly Dictionary<string, Color> Colors = new Dictionary<string, Color>
        {
            { "Water", new Color(0.10f, 0.25f, 0.70f) }, { "Shores", new Color(0.90f, 0.85f, 0.55f) },
            { "Polar Ice", Color.white }, { "Polar Frost", new Color(0.85f, 0.90f, 1f) },
            { "Craters", new Color(0.45f, 0.45f, 0.45f) }, { "Mountains", new Color(0.50f, 0.30f, 0.15f) },
            { "Ridges", new Color(0.55f, 0.35f, 0.60f) }, { "Lowlands", new Color(0.20f, 0.60f, 0.25f) },
            { "Ice Plains", new Color(0.55f, 0.85f, 0.90f) }, { "Lava Plains", new Color(0.80f, 0.20f, 0.05f) },
            { "Midlands", new Color(0.65f, 0.70f, 0.30f) }, { "Basalt Fields", new Color(0.35f, 0.20f, 0.20f) },
            { "Highlands", new Color(0.80f, 0.60f, 0.40f) },
        };

        /// <summary>
        /// Biome indices of the texture's pixels (row 0 at the bottom), from <paramref name="field"/>. Pure: runs on a worker.
        /// </summary>
        public static byte[] ComputeGrid(TerrainField field)
        {
            var grid = new byte[TextureWidth * TextureHeight];
            for (int j = 0; j < TextureHeight; j++)
            {
                double lat = ((j + 0.5) / TextureHeight - 0.5) * Math.PI;
                double cl = Math.Cos(lat), sl = Math.Sin(lat);
                for (int i = 0; i < TextureWidth; i++)
                {
                    double theta = (i + 0.5) / TextureWidth * 2 * Math.PI; // u·2π = atan2(x, z)
                    grid[j * TextureWidth + i] = (byte)field.Sample(cl * Math.Sin(theta), sl, cl * Math.Cos(theta)).Biome;
                }
            }
            return grid;
        }

        /// <summary>Builds the map for <paramref name="field"/> from a grid made by <see cref="ComputeGrid"/>. Main thread.</summary>
        public static PGBiomeMap Create(TerrainField field, byte[] grid, string bodyName)
        {
            var map = CreateInstance<PGBiomeMap>();
            map.name = bodyName + " biomes";
            map.Field = field;
            var attributes = new MapAttribute[field.Biomes.Count];
            for (int i = 0; i < attributes.Length; i++)
            {
                string biome = field.Biomes[i];
                attributes[i] = new MapAttribute
                {
                    name = biome, localizationTag = biome, displayname = biome, value = 1f,
                    mapColor = Colors.TryGetValue(biome, out Color c) ? c : Color.HSVToRGB(i / (float)attributes.Length, 0.6f, 0.8f),
                };
            }
            map.Attributes = attributes;
            map.exactSearch = false;
            map.nonExactThreshold = 0.05f;

            if (grid != null && grid.Length == TextureWidth * TextureHeight)
            {
                var tex = new Texture2D(TextureWidth, TextureHeight, TextureFormat.RGB24, false) { name = map.name };
                var px = new Color32[grid.Length];
                for (int k = 0; k < grid.Length; k++) px[k] = attributes[Math.Min(grid[k], attributes.Length - 1)].mapColor;
                tex.SetPixels32(px);
                tex.Apply(false, false);
                map.CreateMap(MapDepth.RGB, tex); // copies the pixels into the map's own data
                Destroy(tex);
            }
            return map;
        }

        /// <summary>Stock passes radians, in its latitude/longitude convention (x = cos lat cos lon, y = sin lat, z = cos lat sin lon).</summary>
        public override MapAttribute GetAtt(double lat, double lon)
        {
            TerrainField f = Field;
            if (f == null || Attributes == null || Attributes.Length == 0) return base.GetAtt(lat, lon);
            double cl = Math.Cos(lat);
            int i = f.Sample(cl * Math.Cos(lon), Math.Sin(lat), cl * Math.Sin(lon)).Biome;
            return Attributes[i < Attributes.Length ? i : Attributes.Length - 1];
        }
    }
}
