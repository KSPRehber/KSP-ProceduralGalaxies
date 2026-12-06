using System;
using System.Collections;
using System.Globalization;
using System.Reflection;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.MapData;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Pool;

namespace ProceduralGalaxies.Compat
{
    /// <summary>
    /// Generated planets' skies through Scatterer (looks phase C, research 22 §8). A soft dependency: Scatterer is reached
    /// by reflection only, and without it nothing here runs.
    /// <list type="bullet">
    /// <item>At the main menu, every non-star pool slot gets an entry in Scatterer's planets list (switched off: load
    /// distance 0), so Scatterer binds the slots at each scene start. Sun: the ProxyStar slot of the slot's group
    /// (<c>PGSlot00</c> or <c>PGSlot40</c>); the flags research 22 §4 requires for a sun without its own scaled light.</item>
    /// <item>Whenever a slot is re-skinned, its <c>Atmo</c> node in our stub (<c>ProceduralGalaxies/Compat/Scatterer.cfg</c>)
    /// is written from <see cref="ScatterSky"/> at once (Scatterer drops a body for the scene if the node is missing
    /// when it loads), and its entry gets stock-like load distances.</item>
    /// <item>In the Tracking Station the entries stay off: a system swap there re-skins slots mid-scene, and Scatterer's
    /// cached meshes, radii and tables would go stale (research 22 §5). In flight a swap (a trip, or a load from the galaxy
    /// map) runs only while the active vessel is outside the loaded system, about 1e13 m from every slot, so no slot's
    /// effects are loaded when it happens and the entries can stay on (research 25 §1.2 item 5: "no swap near a loaded
    /// slot"). M1-VERIFY: that Scatterer reads the new Atmo node when such a body loads later in the same scene (P0.16
    /// looks run).</item>
    /// <item>No oceans yet (the stock ocean stays) and no tables pre-warmed: Scatterer builds a table on a planet's
    /// first visit and caches it on disk (about 20 MiB each).</item>
    /// </list>
    /// </summary>
    internal static class ScattererAtmo
    {
        private const string StubUrl = "ProceduralGalaxies/Compat/Scatterer";
        /// <summary>The star a slot's sky is lit by: its own group's ProxyStar (layout v3 has one per group).</summary>
        private static string SunSlot(PoolSlot s) => PoolRegistry.ProxyOf(s.Definition.Group)?.Definition.InternalName ?? "PGSlot00";

        private static bool detected, present, failed, entriesAdded;
        private static Type scattererType;

        internal static bool Present
        {
            get
            {
                if (!detected) Detect();
                return present;
            }
        }

        internal static bool Active => Present && !failed;
        internal static string Failure { get; private set; }
        internal static int AtmoCount => Stub()?.config.CountNodes ?? 0;

        private static void Detect()
        {
            detected = true;
            foreach (AssemblyLoader.LoadedAssembly a in AssemblyLoader.loadedAssemblies)
                if (a?.assembly != null && a.name == "Scatterer") scattererType = a.assembly.GetType("Scatterer.Scatterer");
            present = scattererType != null;
            if (present) Log.Info("Scatterer: found; generated planets with air get Scatterer skies (not in the Tracking Station).");
        }

        private static UrlDir.UrlConfig Stub()
        {
            foreach (UrlDir.UrlConfig c in GameDatabase.Instance.GetConfigs("Scatterer_atmosphere"))
                if (c?.parent != null && c.parent.url == StubUrl) return c;
            return null;
        }

        private static ConfigNode PlanetsList()
        {
            ConfigNode[] lists = GameDatabase.Instance.GetConfigNodes("Scatterer_planetsList");
            return lists.Length > 0 ? lists[0].GetNode("scattererCelestialBodies") : null;
        }

        /// <summary>Main menu: empty the stub, add (once) and switch off the slot entries.</summary>
        internal static void ResetForMainMenu()
        {
            if (!Active) return;
            UrlDir.UrlConfig stub = Stub();
            if (stub == null) { Fail("the stub " + StubUrl + ".cfg is missing from GameData"); return; }
            stub.config.ClearNodes();
            ConfigNode list = PlanetsList();
            if (list == null) { Fail("no Scatterer planets list (is a config pack installed?)"); return; }
            int added = 0;
            foreach (PoolSlot s in PoolRegistry.Slots)
            {
                if (s.Definition.IsStar) continue;
                ConfigNode item = Item(list, s.Definition.InternalName);
                if (item == null)
                {
                    item = list.AddNode("Item");
                    item.AddValue("celestialBodyName", s.Definition.InternalName);
                    item.AddValue("transformName", s.Definition.InternalName);
                    item.AddValue("loadDistance", "0");
                    item.AddValue("unloadDistance", "0");
                    item.AddValue("hasOcean", "False");
                    item.AddValue("flatScaledSpaceModel", "False");
                    item.AddValue("usesCloudIntegration", "False");
                    item.AddValue("cloudIntegrationUsesScattererSunColors", "True");
                    item.AddValue("mainSunCelestialBody", SunSlot(s));
                    item.AddValue("sunColor", "1,1,1");
                    item.AddValue("sunsUseIntensityCurves", "False");
                    item.AddNode("eclipseCasters");
                    added++;
                }
                Distances(item, 0);
            }
            entriesAdded = true;
            if (added > 0) Log.Info("Scatterer: " + added + " pool slot entries added to the planets list (off until a system loads).");
        }

        private static ConfigNode Item(ConfigNode list, string name)
        {
            foreach (ConfigNode i in list.GetNodes("Item"))
                if (i.GetValue("celestialBodyName") == name) return i;
            return null;
        }

        /// <summary>A slot now shows <paramref name="spec"/> (main thread, at re-skin).</summary>
        internal static void Set(PoolSlot slot, KspBodySpec spec)
        {
            if (slot == null || !Active || !entriesAdded || slot.Definition.IsStar) return;
            try
            {
                string name = slot.Definition.InternalName;
                ScatterSky sky = spec != null ? ScatterSky.For(spec) : null;
                UrlDir.UrlConfig stub = Stub();
                ConfigNode list = PlanetsList();
                if (stub == null || list == null) return;
                foreach (ConfigNode old in stub.config.GetNodes("Atmo"))
                    if (old.GetValue("name") == name) stub.config.RemoveNode(old);
                ConfigNode item = Item(list, name);
                if (sky == null)
                {
                    if (item != null) Distances(item, 0);
                    Live(name, 0, null);
                    return;
                }
                stub.config.AddNode(Atmo(name, sky));
                double load = Math.Max(1e8, 150 * spec.RadiusM);
                string sun = SunColor(slot.Definition.Group);
                if (item != null)
                {
                    Distances(item, load);
                    item.SetValue("sunColor", sun, true);
                    item.SetValue("usesCloudIntegration", EveClouds.Active ? "True" : "False", true);
                }
                Live(name, HighLogic.LoadedScene == GameScenes.TRACKSTATION ? 0 : load, sun);
            }
            catch (Exception e)
            {
                Fail("writing the sky of " + slot.Definition.InternalName + " failed: " + e.Message);
            }
        }

        internal static void Remove(PoolSlot slot) => Set(slot, null);

        /// <summary>Scene start: Scatterer has just parsed the planets list. Off in the Tracking Station, on elsewhere.</summary>
        internal static void OnSceneStart()
        {
            if (!Active || !entriesAdded) return;
            ConfigNode list = PlanetsList();
            if (list == null) return;
            bool ts = HighLogic.LoadedScene == GameScenes.TRACKSTATION;
            foreach (PoolSlot s in PoolRegistry.Slots)
            {
                if (s.Definition.IsStar) continue;
                ConfigNode item = Item(list, s.Definition.InternalName);
                double d = item != null && double.TryParse(item.GetValue("loadDistance"), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0;
                Live(s.Definition.InternalName, ts ? 0 : d, null);
            }
        }

        private static void Distances(ConfigNode item, double load)
        {
            item.SetValue("loadDistance", F(load), true);
            item.SetValue("unloadDistance", F(2 * load), true);
        }

        /// <summary>Sets a live planets-list entry's distances (and sun colour) when Scatterer is running.</summary>
        private static void Live(string name, double load, string sunColor)
        {
            object instance = scattererType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null, null);
            if (instance == null) return;
            object reader = instance.GetType().GetField("planetsConfigsReader")?.GetValue(instance);
            if (!(reader?.GetType().GetField("scattererCelestialBodies")?.GetValue(reader) is IList entries)) return;
            foreach (object e in entries)
            {
                Type t = e.GetType();
                if ((t.GetField("celestialBodyName")?.GetValue(e) as string) != name) continue;
                t.GetField("loadDistance")?.SetValue(e, (float)load);
                t.GetField("unloadDistance")?.SetValue(e, (float)(2 * load));
                if (sunColor != null)
                {
                    string[] p = sunColor.Split(',');
                    t.GetField("sunColor")?.SetValue(e, new UnityEngine.Color(P(p[0]), P(p[1]), P(p[2])));
                }
            }
        }

        private static ConfigNode Atmo(string name, ScatterSky sky)
        {
            var n = new ConfigNode("Atmo");
            n.AddValue("name", name);
            n.AddValue("atmosphereStartRadiusScale", "1");
            n.AddValue("HR", F(sky.RayleighHeightKm));
            n.AddValue("HM", F(sky.MieHeightKm));
            n.AddValue("m_betaR", V(sky.RayleighPerKm));
            n.AddValue("BETA_MSca", V(sky.MiePerKm));
            n.AddValue("m_mieG", F(sky.MieG));
            n.AddValue("averageGroundReflectance", F(sky.GroundReflectance));
            n.AddValue("multipleScattering", "True");
            n.AddValue("godrayStrength", "0.8");
            n.AddValue("flattenScaledSpaceMesh", "0"); // never swap our scaled mesh (research 22 §5)
            n.AddValue("rimBlend", "20");
            n.AddValue("rimpower", "600");
            n.AddValue("specR", "1");
            n.AddValue("specG", "1");
            n.AddValue("specB", "1");
            n.AddValue("shininess", "30");
            n.AddValue("adjustScaledTexture", "False"); // it would put the previous planet's texture back (research 22 §5)
            ConfigNode point = n.AddNode("configPoints").AddNode("Item");
            point.AddValue("altitude", "0");
            point.AddValue("skyExposure", F(sky.Exposure));
            point.AddValue("skyAlpha", "1");
            point.AddValue("skyExtinctionTint", "1");
            point.AddValue("scatteringExposure", F(sky.Exposure));
            point.AddValue("extinctionThickness", "1");
            point.AddValue("postProcessAlpha", "1");
            point.AddValue("postProcessDepth", "0");
            point.AddValue("extinctionTint", "0");
            return n;
        }

        /// <summary>
        /// The colour of the star lighting <paramref name="group"/>'s planets. <see cref="Set"/> runs while a system is being
        /// applied, before the scenario records it, so the star comes from the apply in progress when there is one (reading
        /// the scenario alone gave the previous system's star after a load).
        /// </summary>
        private static string SunColor(int group)
        {
            KspBodySpec star = Swap.SkinApplier.StarSpecOf(group);
            if (star?.Star == null) return "1,1,1";
            SrgbColor c = StarColor.FromTemperature(star.Star.TemperatureK);
            double m = Math.Max(c.R, Math.Max(c.G, c.B));
            return m > 0 ? F(c.R / m) + "," + F(c.G / m) + "," + F(c.B / m) : "1,1,1";
        }

        private static void Fail(string why)
        {
            failed = true;
            Failure = why;
            Log.Error("Scatterer: " + why + ". Scatterer skies for generated planets are off for this session.");
        }

        private static string F(double v) => v.ToString("R", CultureInfo.InvariantCulture);
        private static string V(double[] v) => F(v[0]) + "," + F(v[1]) + "," + F(v[2]);
        private static float P(string s) => float.Parse(s, CultureInfo.InvariantCulture);
    }
}
