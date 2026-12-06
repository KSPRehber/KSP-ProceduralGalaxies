using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Pool;
using UnityEngine;

namespace ProceduralGalaxies.Compat
{
    /// <summary>
    /// Generated planets' clouds through EVE Redux (looks phase C, research 21 §8). A soft dependency: EVE is reached by
    /// reflection only, and without it nothing here runs.
    /// <list type="bullet">
    /// <item>Each pool slot with air offers its <see cref="CloudLook"/> and cover map (built on the texture worker by
    /// <see cref="ScaledLooks"/>). The map is registered in GameDatabase under one stable name per slot; later loads swap
    /// the texture inside that entry (KSPCommunityFixes caches lookups by name forever).</item>
    /// <item>Once the offers settle, the <c>EVE_CLOUDS</c> node of our stub file (<c>ProceduralGalaxies/Compat/EVE.cfg</c>)
    /// is rewritten with one layer per live slot, and EVE's clouds manager runs its public <c>Setup()</c>: it reads every
    /// <c>EVE_CLOUDS</c> config again and rebuilds all layers.</item>
    /// <item>The stub is emptied at every main menu, before EVE's own delayed setup, so EVE never looks for slot layers there.</item>
    /// <item>Any failure turns EVE support off for the session (EVE stops at the first bad node, which would cost every
    /// later body its clouds).</item>
    /// </list>
    /// While active, the mod's own cloud layer (<see cref="CloudLayerScaled"/>) is not drawn.
    /// </summary>
    internal static class EveClouds
    {
        private const string StubUrl = "ProceduralGalaxies/Compat/EVE";
        private const string TextureRoot = "ProceduralGalaxies/Generated/EVE/";
        /// <summary>Highest cloud layer EVE gets, as a share of the radius (taste; KSP's deep air would put decks at 3 %).</summary>
        private const double MaxAltitudeShare = 0.012;
        /// <summary>The clouds lap the body once every this many of its days, as our own layer does.</summary>
        private const double DaysPerLap = 8;
        private const float SettleSeconds = 0.75f;

        private sealed class Offer
        {
            public Vbid Id;
            public CloudLook Look;
            public byte[] Map;
            public byte[] Types; // the volumetric build's cloud-type map, or null
            public byte[] Shade, Upper; // full-cover kinds: the deck's shade map and the streak layer's cover map, or null
            public int Width;
        }

        private static readonly Dictionary<int, Offer> Offers = new Dictionary<int, Offer>();
        private static readonly Dictionary<string, GameDatabase.TextureInfo> Registered = new Dictionary<string, GameDatabase.TextureInfo>();
        private static readonly List<Texture2D> Retired = new List<Texture2D>();
        private static bool detected, present, volumetricBuild, failed, dirty;
        private static Type managerType;
        private static float lastChange;
        private static string lastEmitted = "";

        /// <summary>EVE Redux is installed (detected once).</summary>
        internal static bool Present
        {
            get
            {
                if (!detected) Detect();
                return present;
            }
        }

        /// <summary>Generated clouds go to EVE (it is installed and nothing has failed this session).</summary>
        internal static bool Active => Present && !failed;

        /// <summary>Whether a raymarched layer is written for clouds of <paramref name="kind"/> (volumetric build only; taste).</summary>
        internal static bool WantsVolume(CloudKind kind) =>
            Active && volumetricBuild && (kind == CloudKind.Wet || kind == CloudKind.Scattered || kind == CloudKind.Deck);

        internal static bool VolumetricBuild => Present && volumetricBuild;

        /// <summary>Layers written in the last emit, and why EVE support stopped (null while fine).</summary>
        internal static int LayerCount { get; private set; }
        internal static string Failure { get; private set; }
        internal static double LastSetupMs { get; private set; }

        private static void Detect()
        {
            detected = true;
            foreach (AssemblyLoader.LoadedAssembly a in AssemblyLoader.loadedAssemblies)
            {
                if (a?.assembly == null || a.name != "Atmosphere") continue;
                managerType = a.assembly.GetType("Atmosphere.CloudsManager");
                volumetricBuild = a.assembly.GetType("Atmosphere.CloudsRaymarchedVolume") != null;
            }
            present = managerType != null;
            if (present) Log.Info("EVE: clouds manager found" + (volumetricBuild ? " (volumetric build)" : "") + "; generated planets get EVE cloud layers.");
        }

        /// <summary>A slot's clouds are ready (main thread). Null <paramref name="look"/> or map withdraws the slot.</summary>
        internal static void Set(PoolSlot slot, Vbid id, CloudLook look, byte[] map, byte[] types, int width, byte[] shade = null, byte[] upper = null)
        {
            if (slot == null || !Active) return;
            if (look == null || map == null) Remove(slot);
            else
            {
                Offers[slot.Definition.Slot] = new Offer { Id = id, Look = look, Map = map, Types = types, Width = width, Shade = shade, Upper = upper };
                Touch();
            }
        }

        internal static void Remove(PoolSlot slot)
        {
            if (slot != null && Offers.Remove(slot.Definition.Slot)) Touch();
        }

        private static void Touch()
        {
            dirty = true;
            lastChange = Time.unscaledTime;
        }

        /// <summary>Main menu: forget the offers and empty the stub before EVE reads its configs.</summary>
        internal static void ResetForMainMenu()
        {
            Offers.Clear();
            dirty = false;
            lastEmitted = "";
            if (!Present) return;
            UrlDir.UrlConfig stub = Stub();
            if (stub != null && stub.config.CountNodes > 0)
            {
                stub.config.ClearNodes();
                Log.Info("EVE: stub emptied for the main menu.");
            }
        }

        /// <summary>Emits once the offers have settled (called every frame by <see cref="EveCloudsDriver"/>).</summary>
        internal static void Tick()
        {
            if (!dirty || !Active || Time.unscaledTime - lastChange < SettleSeconds) return;
            // A split load (double pool step 7) offers its slots one per frame or so, and may wait on a worker longer than the
            // settle time: emit (EVE's Setup rebuilds every layer) once, after it.
            if (Swap.SplitLoad.Busy) return;
            GameScenes s = HighLogic.LoadedScene;
            if (s != GameScenes.SPACECENTER && s != GameScenes.TRACKSTATION && s != GameScenes.FLIGHT) return;
            dirty = false;
            Emit();
        }

        private static UrlDir.UrlConfig Stub()
        {
            foreach (UrlDir.UrlConfig c in GameDatabase.Instance.GetConfigs("EVE_CLOUDS"))
                if (c?.parent != null && c.parent.url == StubUrl) return c;
            return null;
        }

        private static void Emit()
        {
            UrlDir.UrlConfig stub = Stub();
            if (stub == null)
            {
                Fail("the stub " + StubUrl + ".cfg is missing from GameData");
                return;
            }
            var nodes = new List<ConfigNode>();
            var keys = new List<string>();
            foreach (KeyValuePair<int, Offer> kv in Offers)
            {
                PoolSlot slot = PoolRegistry.Get(kv.Key);
                Offer o = kv.Value;
                CelestialBody b = slot?.Body;
                if (b == null || slot.IsParked || !o.Id.Equals(slot.CurrentId) || !b.atmosphere) continue;
                string url = TextureRoot + b.bodyName + "/cover";
                // The volumetric build samples the maps on the CPU too (coverage under the camera): keep them readable there.
                Register(url, o.Map, o.Width, volumetricBuild);
                string typesUrl = null;
                if (o.Types != null && WantsVolume(o.Look.Kind))
                {
                    typesUrl = TextureRoot + b.bodyName + "/types";
                    Register(typesUrl, o.Types, o.Width, true);
                }
                if (typesUrl == null && o.Look.FullCover && o.Shade != null)
                {
                    // Full-cover kinds in 2D (looks B4 version 2): an opaque deck coloured by its shade map, a streak layer above.
                    string deckUrl = TextureRoot + b.bodyName + "/deck";
                    RegisterShade(deckUrl, o.Shade, o.Width, o.Look.ShadeDepth);
                    nodes.Add(Layer(b, o.Look, deckUrl, null, colourMap: true, daysPerLap: DaysPerLap * 1.5));
                    if (o.Look.Upper != null && o.Upper != null)
                    {
                        string upperUrl = TextureRoot + b.bodyName + "/upper";
                        Register(upperUrl, o.Upper, o.Width, false);
                        nodes.Add(Layer(b, o.Look.Upper, upperUrl, null, daysPerLap: DaysPerLap * 0.6));
                    }
                }
                else nodes.Add(Layer(b, o.Look, url, typesUrl));
                keys.Add(b.bodyName + ":" + o.Id + ":" + CloudLook.Version);
            }
            keys.Sort(StringComparer.Ordinal);
            string signature = string.Join("|", keys.ToArray());
            stub.config.ClearNodes();
            foreach (ConfigNode n in nodes) stub.config.AddNode(n);
            LayerCount = nodes.Count;
            if (signature == lastEmitted) return; // same layers as EVE already has
            if (Setup()) lastEmitted = signature;
            foreach (Texture2D t in Retired) if (t != null) UnityEngine.Object.Destroy(t);
            Retired.Clear();
        }

        private static ConfigNode Layer(CelestialBody b, CloudLook look, string url, string typesUrl, bool colourMap = false,
                                        double daysPerLap = DaysPerLap)
        {
            double alt = Math.Min(look.AltitudeM, MaxAltitudeShare * b.Radius);
            double day = b.rotationPeriod > 0 ? b.rotationPeriod : 21600;
            double speed = 2 * Math.PI * (b.Radius + alt) / (daysPerLap * day);
            var n = new ConfigNode("OBJECT");
            n.AddValue("name", "Generated clouds");
            n.AddValue("body", b.bodyName);
            n.AddValue("altitude", F(alt));
            n.AddValue("speed", "0," + F(speed) + ",0");
            ConfigNode settings = n.AddNode("settings");
            // EVE reads colours as 0–255.
            settings.AddValue("_Color", F(255 * look.Color.R) + "," + F(255 * look.Color.G) + "," + F(255 * look.Color.B) + "," + F(255 * look.Opacity));
            ConfigNode tex = settings.AddNode("_MainTex");
            tex.AddValue("value", url);
            if (!colourMap)
            {
                tex.AddValue("type", "AlphaMap");
                tex.AddValue("alphaMask", "ALPHAMAP_R");
            }
            ConfigNode layer = n.AddNode("layer2D");
            layer.AddNode("macroCloudMaterial");
            layer.AddNode("shadowMaterial").AddValue("_ShadowFactor", F(0.5 * look.Opacity));
            if (typesUrl != null) n.AddNode(Volume(b, look, url, typesUrl));
            return n;
        }

        /// <summary>
        /// The volumetric build's raymarched layer (EVE 3.x <c>layerRaymarchedVolumeV5</c>, field meanings from its MIT
        /// source): our cover and type maps, and cloud types placed as shares of the KSP atmosphere depth. First pass, taste.
        /// </summary>
        private static ConfigNode Volume(CelestialBody b, CloudLook look, string url, string typesUrl)
        {
            double d = b.atmosphereDepth > 0 ? b.atmosphereDepth : 50_000;
            var v = new ConfigNode("layerRaymarchedVolumeV5");
            v.AddValue("color", F(255 * look.Color.R) + "," + F(255 * look.Color.G) + "," + F(255 * look.Color.B) + ",255");
            // From the 2D shell to the volume: start and finish of the fade, by camera altitude (stock Kerbin-like shares of R).
            v.AddValue("scaledFadeStartAltitude", F(0.05 * b.Radius));
            v.AddValue("scaledFadeEndAltitude", F(0.09 * b.Radius));
            v.AddNode("raymarchingSettings");
            v.AddNode("lightVolumeSettings");
            v.AddNode("phaseFunctions");
            ConfigNode noise = v.AddNode("noise");
            noise.AddValue("erosionDepth", "0.7");
            noise.AddNode("worley").AddValue("spherical", "0");
            ConfigNode cover = v.AddNode("coverageMap");
            cover.AddValue("value", url);
            cover.AddValue("type", "AlphaMap");
            cover.AddValue("alphaMask", "ALPHAMAP_R");
            ConfigNode types = v.AddNode("cloudTypeMap");
            types.AddValue("value", typesUrl);
            types.AddValue("type", "AlphaMap");
            types.AddValue("alphaMask", "ALPHAMAP_R");
            ConfigNode list = v.AddNode("cloudTypes");
            if (look.Kind == CloudKind.Deck)
                CloudType(list, "Deck", 0.06 * d, 0.16 * d, 0.04, 4000, new[] { "0 0.9", "0.85 1", "1 0" }, new[] { "0 1", "1 1" });
            else
            {
                double density = look.Kind == CloudKind.Wet ? 0.08 : 0.06;
                CloudType(list, "Low cumulus", 0.02 * d, 0.06 * d, density, 1500, new[] { "0 1", "0.5 0.85", "1 0" }, new[] { "0 0.6", "1 1" });
                CloudType(list, "Towering cumulus", 0.02 * d, 0.12 * d, density * 1.25, 2500, new[] { "0 1", "0.3 0.9", "1 0" }, new[] { "0 0.8", "1 1" });
            }
            return v;
        }

        private static void CloudType(ConfigNode list, string name, double min, double max, double density, double tiling, string[] coverage, string[] dens)
        {
            ConfigNode t = list.AddNode("Item");
            t.AddValue("typeName", name);
            t.AddValue("minAltitude", F(min));
            t.AddValue("maxAltitude", F(max));
            t.AddValue("interpolateCloudHeights", "True");
            t.AddValue("density", F(density));
            t.AddValue("baseNoiseTiling", F(tiling));
            t.AddValue("noiseEdgeHardness", "0.2");
            ConfigNode c = t.AddNode("coverageCurve");
            foreach (string k in coverage) c.AddValue("key", k);
            ConfigNode dn = t.AddNode("densityCurve");
            foreach (string k in dens) dn.AddValue("key", k);
        }

        /// <summary>The cover map under <paramref name="url"/>: registered once, its texture swapped on later loads.</summary>
        private static void Register(string url, byte[] map, int width, bool readable)
        {
            var tex = new Texture2D(width, width / 2, TextureFormat.R8, true, true)
            {
                name = url, wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp, anisoLevel = 4,
            };
            tex.LoadRawTextureData(map);
            tex.Apply(false, !readable);
            if (Registered.TryGetValue(url, out GameDatabase.TextureInfo info))
            {
                if (info.texture != null) Retired.Add(info.texture);
                info.texture = tex;
                return;
            }
            info = new GameDatabase.TextureInfo(null, tex, false, readable, false) { name = url };
            GameDatabase.Instance.databaseTexture.Add(info);
            Registered[url] = info;
        }

        /// <summary>
        /// A full-cover deck's colour map under <paramref name="url"/>: RGBA, grey = 1 - depth × (1 - shade), opaque, with the
        /// shade map's mip chain; EVE multiplies it by the layer colour.
        /// </summary>
        private static void RegisterShade(string url, byte[] shade, int width, double depth)
        {
            var rgba = new byte[shade.Length * 4];
            for (int k = 0; k < shade.Length; k++)
            {
                byte g = (byte)(255 * (1 - depth * (1 - shade[k] / 255.0)) + 0.5);
                rgba[4 * k] = g;
                rgba[4 * k + 1] = g;
                rgba[4 * k + 2] = g;
                rgba[4 * k + 3] = 255;
            }
            var tex = new Texture2D(width, width / 2, TextureFormat.RGBA32, true, false)
            {
                name = url, wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp, anisoLevel = 4,
            };
            tex.LoadRawTextureData(rgba);
            tex.Apply(false, true);
            if (Registered.TryGetValue(url, out GameDatabase.TextureInfo info))
            {
                if (info.texture != null) Retired.Add(info.texture);
                info.texture = tex;
                return;
            }
            info = new GameDatabase.TextureInfo(null, tex, false, false, false) { name = url };
            GameDatabase.Instance.databaseTexture.Add(info);
            Registered[url] = info;
        }

        /// <summary>Runs EVE's clouds manager <c>Setup()</c>: it re-reads every EVE_CLOUDS config and rebuilds all layers.</summary>
        private static bool Setup()
        {
            try
            {
                FieldInfo f = managerType.BaseType?.GetField("instance", BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Public);
                object manager = f?.GetValue(null);
                MethodInfo setup = managerType.GetMethod("Setup", BindingFlags.Public | BindingFlags.Instance);
                if (manager == null || setup == null)
                {
                    Fail("EVE's clouds manager is not set up (no instance or Setup)");
                    return false;
                }
                var sw = System.Diagnostics.Stopwatch.StartNew();
                setup.Invoke(manager, null);
                LastSetupMs = sw.Elapsed.TotalMilliseconds;
                Log.Info("EVE: " + LayerCount + " generated cloud layers applied in " + LastSetupMs.ToString("F0", CultureInfo.InvariantCulture) + " ms.");
                return true;
            }
            catch (TargetInvocationException e)
            {
                Fail("EVE's Setup failed: " + (e.InnerException?.InnerException?.Message ?? e.InnerException?.Message ?? e.Message));
            }
            catch (Exception e)
            {
                Fail("EVE's Setup could not be called: " + e.Message);
            }
            return false;
        }

        private static void Fail(string why)
        {
            failed = true;
            Failure = why;
            Log.Error("EVE: " + why + ". EVE cloud layers for generated planets are off for this session; the mod's own layers come back as systems load.");
            UrlDir.UrlConfig stub = Stub();
            if (stub != null) stub.config.ClearNodes();
        }

        private static string F(double v) => v.ToString("R", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Drives the visual-mod emitters (<see cref="EveClouds"/>, <see cref="ScattererAtmo"/>): resets their stubs at the
    /// main menu, switches Scatterer's slot entries per scene, emits EVE layers when offers settle.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.EveryScene, false)]
    public sealed class EveCloudsDriver : MonoBehaviour
    {
        private void Awake()
        {
            if (HighLogic.LoadedScene != GameScenes.MAINMENU) return;
            EveClouds.ResetForMainMenu();
            ScattererAtmo.ResetForMainMenu();
        }

        private void Start() => ScattererAtmo.OnSceneStart();

        private void Update() => EveClouds.Tick();
    }
}
