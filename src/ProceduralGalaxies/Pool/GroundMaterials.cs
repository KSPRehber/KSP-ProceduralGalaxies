using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Rendering;
using UnityEngine;

namespace ProceduralGalaxies.Pool
{
    /// <summary>
    /// Close-up ground for pool slots (looks phase B5 step 2, docs/research/24-ground-detail.md §4.1): our terrain shader
    /// <c>ProceduralGalaxies/TerrainPQS</c> in a slot's high and ultra quality materials, with the generated texture
    /// families of its <see cref="GroundLook"/>. Low and medium keep the stock donor (<see cref="SlotTerrainMaterials"/>),
    /// so Terrain Detail switches between the two, and a missing or unsupported shader falls back to the donor.
    /// <para>Textures are shared by family. Each is loaded from the disk cache (<c>PluginData/Ground</c>, by
    /// <see cref="GroundTextures.Version"/>) or built on a worker and written there, then uploaded on the main thread.
    /// A material made before its textures are ready shows neutral grey detail until they arrive; nothing is rebuilt.</para>
    /// </summary>
    internal static class GroundMaterials
    {
        private const string ShaderName = "ProceduralGalaxies/TerrainPQS";
        private const int Size = GroundTextures.DefaultSize;

        private sealed class FamilyTextures
        {
            public Texture2D AlbedoHeight, Normal;
            public bool Requested;
        }

        private static readonly Dictionary<GroundFamily, FamilyTextures> Families = new Dictionary<GroundFamily, FamilyTextures>();
        private static readonly ConcurrentQueue<GroundTextureData> Ready = new ConcurrentQueue<GroundTextureData>();

        // The large-scale texture every slot shares (GroundMacro), built or loaded once like the families.
        private static Texture2D macroAlbedo, macroNormal;
        private static bool macroRequested;
        private static readonly ConcurrentQueue<GroundMacroData> MacroReady = new ConcurrentQueue<GroundMacroData>();
        private static readonly Dictionary<PQS, GroundLook> Slots = new Dictionary<PQS, GroundLook>();

        /// <summary>Dev switch: false keeps the donor everywhere (for comparisons).</summary>
        internal static bool Enabled = true;

        internal static bool Available => Enabled && ShaderLibrary.Get(ShaderName) != null;

        internal static int LoadedFamilies
        {
            get
            {
                int n = 0;
                foreach (FamilyTextures f in Families.Values) if (f.AlbedoHeight != null) n++;
                return n;
            }
        }

        /// <summary>Our material for a surface, its textures requested; null when the shader is not available.</summary>
        internal static Material Create(SurfaceSpec surface, string slotName)
        {
            Shader shader = ShaderLibrary.Get(ShaderName);
            if (surface == null || shader == null || !Enabled) return null;
            GroundLook look = GroundLook.For(surface);
            var m = new Material(shader) { name = "PG ground " + slotName };
            m.SetFloat("_TileM", (float)look.TileM);
            m.SetFloat("_Tile2M", (float)look.Tile2M);
            m.SetFloat("_PeriodM", (float)look.PeriodM);
            m.SetFloat("_MacroTileM", (float)look.MacroTileM);
            m.SetFloat("_MacroMidTileM", (float)look.MacroMidTileM);
            m.SetFloat("_MacroFarTileM", (float)look.MacroFarTileM);
            m.SetFloat("_Contrast", (float)look.Contrast);
            m.SetFloat("_Grain", (float)look.Grain);
            m.SetFloat("_Turns", look.QuarterTurns);
            m.SetFloat("_Mirror", look.Mirrored ? 1 : 0);
            // Texture plan step 4: the band slot each ground map material moves its share to (none: the vector stays zero).
            m.SetVector("_FinesSlot", Slot(look.FinesSlot));
            m.SetVector("_CrustSlot", Slot(look.CrustSlot));
            m.SetVector("_FrostSlot", Slot(look.FrostSlot));
            foreach (GroundFamily f in look.Families) Request(f);
            RequestMacro();
            SetTextures(m, look);
            return m;
        }

        private static Vector4 Slot(int slot) =>
            slot == 0 ? new Vector4(1, 0, 0, 0) : slot == 1 ? new Vector4(0, 1, 0, 0) : slot == 2 ? new Vector4(0, 0, 1, 0) : Vector4.zero;

        /// <summary>The slot's PQS now uses <paramref name="surface"/>'s ground (for texture arrivals); null forgets it.</summary>
        internal static void Track(PQS pqs, SurfaceSpec surface)
        {
            if (pqs == null) return;
            if (surface == null) Slots.Remove(pqs);
            else Diagnostics.LeakWatch.Track(Slots[pqs] = GroundLook.For(surface), "ground.look");
        }

        /// <summary>Uploads finished families and hands them to every tracked slot's materials (main thread).</summary>
        internal static void Tick()
        {
            bool any = false;
            while (Ready.TryDequeue(out GroundTextureData d))
            {
                FamilyTextures f = Families[d.Family];
                f.AlbedoHeight = Upload(d.AlbedoHeight, d.Size, false, "PG ground " + d.Family);
                f.Normal = Upload(d.Normal, d.Size, true, "PG ground " + d.Family + " normal");
                any = true;
            }
            while (MacroReady.TryDequeue(out GroundMacroData d))
            {
                macroAlbedo = Upload(d.AlbedoHeight, d.Size, false, "PG ground large-scale");
                macroNormal = Upload(d.Normal, d.Size, true, "PG ground large-scale normal");
                any = true;
            }
            if (!any) return;
            foreach (KeyValuePair<PQS, GroundLook> kv in Slots)
            {
                PQS pqs = kv.Key;
                if (pqs == null) continue;
                foreach (Material m in new[] { pqs.surfaceMaterial, pqs.highQualitySurfaceMaterial, pqs.ultraQualitySurfaceMaterial })
                    if (m != null && m.shader != null && m.shader.name == ShaderName) SetTextures(m, kv.Value);
            }
        }

        /// <summary>
        /// A family's textures for other materials (the rocks' detail, <see cref="PGRockMod"/>): requested on first ask,
        /// false until they are uploaded. Main thread.
        /// </summary>
        internal static bool TryGetFamily(GroundFamily family, out Texture2D albedoHeight, out Texture2D normal)
        {
            Request(family);
            FamilyTextures f = Families[family];
            albedoHeight = f.AlbedoHeight;
            normal = f.Normal;
            return albedoHeight != null && normal != null;
        }

        private static void SetTextures(Material m, GroundLook look)
        {
            Assign(m, "_LowTex", "_LowNrm", look.Low);
            Assign(m, "_MidTex", "_MidNrm", look.Mid);
            Assign(m, "_HighTex", "_HighNrm", look.High);
            Assign(m, "_SteepTex", "_SteepNrm", look.Steep);
            if (macroAlbedo != null)
            {
                m.SetTexture("_MacroTex", macroAlbedo);
                m.SetTexture("_MacroNrm", macroNormal);
            }
        }

        private static void RequestMacro()
        {
            if (macroRequested) return;
            macroRequested = true;
            string dir = CacheDirectory();
            Task.Run(() =>
            {
                try
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    int size = GroundMacro.DefaultSize;
                    string stem = Path.Combine(dir, "LargeScale-v" + GroundMacro.Version + "-" + size);
                    string a = stem + ".ah", n = stem + ".nrm";
                    GroundMacroData d;
                    bool cached = File.Exists(a) && File.Exists(n);
                    if (cached) d = new GroundMacroData(size, File.ReadAllBytes(a), File.ReadAllBytes(n));
                    else
                    {
                        d = GroundMacro.Build(size);
                        Directory.CreateDirectory(dir);
                        File.WriteAllBytes(a, d.AlbedoHeight);
                        File.WriteAllBytes(n, d.Normal);
                    }
                    MacroReady.Enqueue(d);
                    Log.Info("Ground: large-scale texture " + (cached ? "loaded from cache" : "built and cached") + " in " + sw.ElapsedMilliseconds + " ms");
                }
                catch (Exception e)
                {
                    Log.Error("Ground: large-scale texture failed: " + e.Message);
                }
            });
        }

        private static void Assign(Material m, string tex, string nrm, GroundFamily family)
        {
            if (!Families.TryGetValue(family, out FamilyTextures f) || f.AlbedoHeight == null) return;
            m.SetTexture(tex, f.AlbedoHeight);
            m.SetTexture(nrm, f.Normal);
        }

        private static void Request(GroundFamily family)
        {
            if (!Families.TryGetValue(family, out FamilyTextures f)) Families[family] = f = new FamilyTextures();
            if (f.Requested) return;
            f.Requested = true;
            string dir = CacheDirectory();
            Task.Run(() =>
            {
                try
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    string a = Path.Combine(dir, family + "-" + Size + ".ah"), n = Path.Combine(dir, family + "-" + Size + ".nrm");
                    GroundTextureData d;
                    bool cached = File.Exists(a) && File.Exists(n);
                    if (cached) d = new GroundTextureData(family, Size, File.ReadAllBytes(a), File.ReadAllBytes(n));
                    else
                    {
                        d = GroundTextures.Build(family, Size);
                        Directory.CreateDirectory(dir);
                        File.WriteAllBytes(a, d.AlbedoHeight);
                        File.WriteAllBytes(n, d.Normal);
                    }
                    Diagnostics.LeakWatch.Track(d, "ground.data");
                    Ready.Enqueue(d);
                    Log.Info("Ground: " + family + (cached ? " loaded from cache" : " built and cached") + " in " + sw.ElapsedMilliseconds + " ms");
                }
                catch (Exception e)
                {
                    Log.Error("Ground: " + family + " textures failed: " + e.Message);
                }
            });
        }

        private static string CacheDirectory() =>
            Path.Combine(KSPUtil.ApplicationRootPath, "GameData", "ProceduralGalaxies", "PluginData", "Ground", "v" + GroundTextures.Version);

        private static Texture2D Upload(byte[] data, int size, bool linear, string name)
        {
            var t = new Texture2D(size, size, TextureFormat.DXT5, true, linear) { name = name, wrapMode = TextureWrapMode.Repeat, anisoLevel = 8 };
            t.LoadRawTextureData(data);
            t.Apply(false, true);
            return t;
        }
    }

    /// <summary>Uploads ground textures as they finish (every scene).</summary>
    [KSPAddon(KSPAddon.Startup.EveryScene, false)]
    public sealed class GroundDriver : MonoBehaviour
    {
        private void Update() => GroundMaterials.Tick();
    }
}
