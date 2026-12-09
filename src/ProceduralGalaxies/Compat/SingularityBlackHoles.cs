using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Sky;
using ProceduralGalaxies.Core.Systems;
using ProceduralGalaxies.Pool;
using ProceduralGalaxies.Rendering;
using UnityEngine;

namespace ProceduralGalaxies.Compat
{
    /// <summary>
    /// Black-hole stars drawn through Singularity (github.com/LGhassen/Singularity, MIT; docs/deep-sky-plan.md step 4,
    /// decisions DS4 and DS5). A soft dependency: Singularity is reached by reflection only, and without it, or after the
    /// first failure (one log line), black holes keep their plain black look (<see cref="ScaledLooks.RecolorStar"/>).
    /// <para>Singularity binds its objects by name once per scene, from its configs. Pool star slots are black holes only
    /// while a black-hole system is loaded, so this class does at runtime what Singularity's own <c>AddSingularityObject</c>
    /// does at scene start (<c>Singularity.cs:184-210</c> at 3034093): add a <c>SingularityObject</c> to the slot's
    /// scaled-space object, add it to <c>Singularity.Instance.loadedObjects</c> and call its public <c>Init(ConfigNode)</c>.
    /// To take it off: out of <c>loadedObjects</c> first (Singularity walks that list every frame it renders), then destroy
    /// the component, whose <c>OnDestroy</c> removes its lensing sphere and shows the body's mesh again.</para>
    /// <list type="bullet">
    /// <item>Size: the true one (owner question Q4). Singularity's horizon is 30 km × √gravity
    /// (<c>SingularityObject.cs:65</c>: √gravity × 5 scaled units), so gravity = (R / 30 km)² puts it on the body's
    /// radius; its lensing sphere is 24 times that. A 10 km black hole lenses within 240 km.</item>
    /// <item>No accretion disc unless <see cref="SkySettings.AccretionDiscs"/> (Q3); then a dim generated one
    /// (<see cref="AccretionDiscTexture"/>) from 3 to 15 horizon radii. The galactic centre always gets one, from 3 to 20 radii:
    /// faint in the eye look, bright in the photo look (<see cref="SkySettings.PhotoLook"/>; deep-sky plan DS13).</item>
    /// <item>Attached only while the camera is in the black hole's slot group (the same view star the sky follows): each
    /// object allocates a cube render texture at Singularity's <c>objectCubemapResolution</c> (about 185 MB at its default
    /// 2048) when it is made, and the lensing shows only within a few hundred km anyway.</item>
    /// <item>The sky it bends is a copy Singularity captures five fixed updates into a scene, before our sky has finished
    /// uploading, and never again. Whenever the sky shown changes while an object is attached, the copy is captured again
    /// into Singularity's own cubemap the way Singularity does it (<c>Singularity.cs:124-152</c>: the stock fade colour white,
    /// the cube at its initial rotation, <c>galaxyCamera.RenderToCubemap</c>), with our sky's fade taken off too.</item>
    /// <item>Attaches wait a frame after a removal: the removed object's <c>OnDestroy</c> shows the body's mesh at the end of
    /// the frame, which would undo the new object's hiding.</item>
    /// </list>
    /// Main thread only.
    /// </summary>
    internal static class SingularityBlackHoles
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private const string DiscFolder = "ProceduralGalaxies/PluginData/BlackHoles/";
        private static readonly string DiscRelativePath = DiscFolder + AccretionDiscTexture.Dim.FileName;

        private static bool detected, present, failed;
        private static Type mainType, objectType;
        private static PropertyInfo instanceProperty;
        private static FieldInfo loadedObjectsField, galaxyCubemapField, cubeBlockField, bufferRendererField, enclosingRadiusField;
        private static MethodInfo initMethod;
        private static readonly FieldInfo CubeRenderers =
            typeof(GalaxyCubeControl).GetField("cubeRenderers", BindingFlags.Instance | BindingFlags.NonPublic);

        private sealed class Entry
        {
            public PoolSlot Slot;
            public double RadiusM;
            public Component Object;
            public float Gravity;
            public int NotBeforeFrame;
            /// <summary>The galactic centre (deep-sky step 8): always a disc, by the look (DS13).</summary>
            public bool Centre;
            /// <summary>The disc image given at the last attach (path under GameData), or null for none.</summary>
            public string DiscPath;
        }

        /// <summary>Black-hole star slots now, by slot index; attached or waiting.</summary>
        private static readonly Dictionary<int, Entry> Wanted = new Dictionary<int, Entry>();
        private static readonly List<Entry> Scratch = new List<Entry>();
        private static string capturedKey;
        private static bool captureWanted, captureForced;

        /// <summary>Dev (probe D0.2): off leaves Singularity's own sky copy, to compare it with ours. Always true in play.</summary>
        internal static bool AutoCapture = true;

        /// <summary>Dev (B-5): the brightness the sky is captured at, as a multiple of the full fade (1 = as Singularity does it).</summary>
        internal static float CaptureGain = 1f;

        /// <summary>Dev (B-5): a disc image path under GameData to use instead of ours (null: ours).</summary>
        internal static string DiscPathOverride;

        internal static int Attaches { get; private set; }
        internal static int Detaches { get; private set; }
        internal static int Captures { get; private set; }
        internal static double LastCaptureMs { get; private set; }
        internal static string Failure { get; private set; }

        internal static bool Present
        {
            get
            {
                if (!detected) Detect();
                return present;
            }
        }

        /// <summary>Singularity is installed, nothing failed, and the setting is on.</summary>
        internal static bool Active => Present && !failed && SkySettings.BlackHoleLensing;

        private static void Detect()
        {
            detected = true;
            foreach (AssemblyLoader.LoadedAssembly a in AssemblyLoader.loadedAssemblies)
                if (a?.assembly != null && a.name == "Singularity")
                {
                    mainType = a.assembly.GetType("Singularity.Singularity");
                    objectType = a.assembly.GetType("Singularity.SingularityObject");
                }
            if (mainType == null || objectType == null) return;
            const BindingFlags Pub = BindingFlags.Public | BindingFlags.Instance, Any = Pub | BindingFlags.NonPublic;
            // M1-VERIFY: Singularity 0.994 (3034093) member names; any missing one switches this off with one log line.
            instanceProperty = mainType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static);
            loadedObjectsField = mainType.GetField("loadedObjects", Pub);
            galaxyCubemapField = mainType.GetField("galaxyCubemap", Pub);
            cubeBlockField = mainType.GetField("galaxyCubeControlMPB", Pub);
            bufferRendererField = mainType.GetField("scaledSceneBufferRenderer", Pub);
            initMethod = objectType.GetMethod("Init", Pub, null, new[] { typeof(ConfigNode) }, null);
            enclosingRadiusField = objectType.GetField("enclosingMeshRadius", Any);
            present = true;
            if (instanceProperty == null || loadedObjectsField == null || galaxyCubemapField == null || bufferRendererField == null || initMethod == null)
            {
                Fail("Singularity's API is not the one this build knows (Instance, loadedObjects, galaxyCubemap, scaledSceneBufferRenderer, Init)");
                return;
            }
            Log.Info("Singularity: found; black-hole stars of generated systems get its lensing" + (SkySettings.AccretionDiscs ? " and a dim disc." : " (no disc)."));
        }

        // ------------------------------------------------------------------ from the re-skin

        /// <summary>A star slot now shows <paramref name="spec"/> (from <see cref="ScaledLooks.RecolorStar"/>).</summary>
        internal static void Set(PoolSlot slot, KspBodySpec spec)
        {
            if (slot == null) return;
            Remove(slot);
            if (spec?.Star == null || spec.Star.Kind != StarKind.BlackHole || !Present || failed) return;
            Wanted[slot.Definition.Slot] = new Entry { Slot = slot, RadiusM = spec.RadiusM, NotBeforeFrame = Time.frameCount + 1, Centre = GalacticCentre.IsCentre(spec.Id) };
        }

        /// <summary>True while Singularity draws the slot's black hole (its lensing and disc replace the plain look).</summary>
        internal static bool IsAttached(PoolSlot slot) =>
            slot != null && Wanted.TryGetValue(slot.Definition.Slot, out Entry e) && (e.Object as UnityEngine.Object) != null;

        /// <summary>
        /// The radius in scaled units of the sphere Singularity lenses within (its <c>enclosingMeshRadius</c>), or NaN when the
        /// slot is not attached or the field is unknown. <see cref="BlackHoleFlare"/> fades the flare's lensing out at its edge.
        /// </summary>
        internal static double LensingRadiusScaled(PoolSlot slot)
        {
            if (enclosingRadiusField == null || slot == null || !Wanted.TryGetValue(slot.Definition.Slot, out Entry e) || (e.Object as UnityEngine.Object) == null)
                return double.NaN;
            try { return Convert.ToDouble(enclosingRadiusField.GetValue(e.Object), Inv); }
            catch (Exception) { return double.NaN; }
        }

        /// <summary>The slot is parked or shows something else (from <see cref="ScaledLooks.Restore"/>).</summary>
        internal static void Remove(PoolSlot slot)
        {
            if (slot == null || !Wanted.TryGetValue(slot.Definition.Slot, out Entry e)) return;
            Wanted.Remove(slot.Definition.Slot);
            Detach(e);
        }

        /// <summary>Main menu: no game, no black holes (Singularity's own objects die with its scene).</summary>
        internal static void ResetForMainMenu()
        {
            foreach (Entry e in Wanted.Values) Detach(e);
            Wanted.Clear();
            capturedKey = null;
        }

        // ------------------------------------------------------------------ every frame

        /// <summary>Attaches and detaches by where the camera is (driver's Update).</summary>
        internal static void Tick()
        {
            if (Wanted.Count == 0 || failed) return;
            GameScenes s = HighLogic.LoadedScene;
            bool scene = s == GameScenes.FLIGHT || s == GameScenes.TRACKSTATION;
            object inst = scene && Active ? ReadyInstance() : null;
            CelestialBody view = scene ? SkyRenderer.ViewStar() : null;
            int viewGroup = view != null ? PoolRegistry.GroupOf(view) : -1;
            Scratch.Clear();
            Scratch.AddRange(Wanted.Values);
            foreach (Entry e in Scratch)
            {
                bool want = inst != null && viewGroup >= 0 && e.Slot.Definition.Group == viewGroup;
                bool has = (e.Object as UnityEngine.Object) != null;
                if (has && !want)
                {
                    Detach(e);
                    e.NotBeforeFrame = Time.frameCount + 1;
                }
                else if (!has && want && Time.frameCount > e.NotBeforeFrame)
                {
                    e.Object = null;
                    Attach(e, inst);
                    if (failed) return;
                }
            }
        }

        /// <summary>Captures Singularity's sky copy again when the sky shown changed (driver's LateUpdate).</summary>
        internal static void LateTick()
        {
            if (failed || Attached == 0) return;
            string key = SkyRenderer.ShownKey;
            if (!captureWanted && (key == capturedKey || !AutoCapture)) return;
            if (!AutoCapture && captureWanted && !captureForced) { captureWanted = false; return; }
            object inst = ReadyInstance();
            if (inst == null) return;
            Capture(inst);
            capturedKey = key;
            captureWanted = captureForced = false;
        }

        private static int Attached
        {
            get
            {
                int n = 0;
                foreach (Entry e in Wanted.Values) if ((e.Object as UnityEngine.Object) != null) n++;
                return n;
            }
        }

        // ------------------------------------------------------------------ Singularity's side

        /// <summary>Singularity's instance once its scene init is done (sky copy and scene buffer made), else null.</summary>
        private static object ReadyInstance()
        {
            try
            {
                object inst = instanceProperty.GetValue(null, null);
                if ((inst as UnityEngine.Object) == null) return null; // none yet, or last scene's (destroyed)
                if (galaxyCubemapField.GetValue(inst) == null || (bufferRendererField.GetValue(inst) as UnityEngine.Object) == null) return null;
                return inst;
            }
            catch (Exception e)
            {
                Fail("reading Singularity's state threw: " + e.Message);
                return null;
            }
        }

        private static void Attach(Entry e, object inst)
        {
            GameObject scaled = e.Slot.Body != null ? e.Slot.Body.scaledBody : null;
            if (scaled == null || !scaled.activeInHierarchy) return;
            Component c = null;
            IList list = null;
            try
            {
                float gravity = GravityFor(e.RadiusM);
                var cn = new ConfigNode("Singularity_object");
                cn.AddValue("name", e.Slot.Definition.InternalName); // Singularity's label; it names the sphere "<name> singularity"
                cn.AddValue("gravity", gravity.ToString("R", Inv));
                cn.AddValue("hideCelestialBody", "True");
                cn.AddValue("scaleEnclosingMesh", "1");
                cn.AddValue("depthWrite", "True");
                e.DiscPath = AddDisc(cn, e.RadiusM, DiscFor(e));
                list = (IList)loadedObjectsField.GetValue(inst);
                c = scaled.AddComponent(objectType);
                list.Add(c);
                initMethod.Invoke(c, new object[] { cn });
                // Singularity's lensing sphere is a primitive whose collider it destroys at the end of the frame; until then
                // stock's sunlight raycast (FlightIntegrator.CalculateSunBodyFlux, scaled-space layer) can hit it and throws on
                // its missing ScaledMovement (seen once, attaching in flight). Switch it off at once.
                // M1-VERIFY: the sphere is the scaled object's child named "<name> singularity" (SingularityObject.cs:193-201).
                Transform sphere = scaled.transform.Find(e.Slot.Definition.InternalName + " singularity");
                Collider col = sphere != null ? sphere.GetComponent<Collider>() : null;
                if (col != null) col.enabled = false;
                e.Object = c;
                e.Gravity = gravity;
                Attaches++;
                captureWanted = true;
                Log.Info("Singularity: " + e.Slot.Definition.InternalName + " is a black hole of radius " + e.RadiusM.ToString("F0", Inv) + " m (gravity " +
                         gravity.ToString("G4", Inv) + ", lensing within " + (24 * e.RadiusM / 1000).ToString("F0", Inv) + " km).");
            }
            catch (Exception ex)
            {
                if (c != null)
                {
                    list?.Remove(c);
                    UnityEngine.Object.Destroy(c);
                }
                Fail("attaching to " + e.Slot.Definition.InternalName + " threw: " + (ex.InnerException ?? ex).Message);
            }
        }

        private static void Detach(Entry e)
        {
            Component c = e.Object;
            e.Object = null;
            if ((c as UnityEngine.Object) == null) return; // never attached, or gone with the last scene's Singularity
            try
            {
                object inst = instanceProperty?.GetValue(null, null);
                if ((inst as UnityEngine.Object) != null) ((IList)loadedObjectsField.GetValue(inst)).Remove(c);
            }
            catch (Exception ex) { Log.Warn("Singularity: taking " + e.Slot.Definition.InternalName + " out of its list threw: " + ex.Message); }
            UnityEngine.Object.Destroy(c);
            Detaches++;
        }

        /// <summary>Singularity's gravity for a horizon of <paramref name="radiusM"/> (its horizon is 30 km × √gravity).</summary>
        internal static float GravityFor(double radiusM)
        {
            double r = Math.Max(radiusM, 1) / 30000.0;
            return (float)(r * r);
        }

        /// <summary>
        /// The disc a black hole gets: the galactic centre always one, by the look (deep-sky plan DS13: a faint glow by eye,
        /// the bright ring in the photo look); a generated black hole the dim one when <see cref="SkySettings.AccretionDiscs"/>.
        /// </summary>
        private static AccretionDiscTexture.Look DiscFor(Entry e) =>
            e.Centre ? (SkySettings.PhotoLook ? AccretionDiscTexture.CentrePhoto : AccretionDiscTexture.CentreEye)
            : SkySettings.AccretionDiscs ? AccretionDiscTexture.Dim : null;

        /// <summary>Adds the disc to <paramref name="cn"/>; returns the image's path under GameData, or null for no disc.</summary>
        private static string AddDisc(ConfigNode cn, double radiusM, AccretionDiscTexture.Look look)
        {
            if (look == null || !EnsureDiscTexture(look)) return null;
            string path = DiscPathOverride ?? DiscFolder + look.FileName;
            cn.AddValue("useAccretionDisk", "True");
            cn.AddValue("accretionDiskTexturePath", path);
            cn.AddValue("useRadialTextureMapping", "True");
            cn.AddValue("accretionDiskNormal", "0,1,0");
            cn.AddValue("accretionDiskInnerRadius", (3 * radiusM).ToString("R", Inv)); // metres: the innermost stable orbit
            cn.AddValue("accretionDiskOuterRadius", (3 * look.RadiusRatio * radiusM).ToString("R", Inv));
            cn.AddValue("accretionDiskRotationSpeed", "6");
            return path;
        }

        /// <summary>Writes a generated disc image once per install (Singularity loads it from a path under GameData).</summary>
        private static bool EnsureDiscTexture(AccretionDiscTexture.Look look)
        {
            string path = Path.Combine(KSPUtil.ApplicationRootPath, "GameData", DiscFolder + look.FileName);
            if (File.Exists(path)) return true;
            Texture2D t = null;
            try
            {
                const int W = 256, H = 64;
                t = new Texture2D(W, H, TextureFormat.RGBA32, false);
                t.LoadRawTextureData(AccretionDiscTexture.Build(look, W, H));
                t.Apply(false);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, t.EncodeToPNG());
                Log.Info("Singularity: wrote the accretion disc image " + path);
                return true;
            }
            catch (Exception e)
            {
                Log.Warn("Singularity: could not write the accretion disc image (" + e.Message + "); no disc.");
                return false;
            }
            finally
            {
                if (t != null) UnityEngine.Object.Destroy(t);
            }
        }

        /// <summary>Captures the sky into Singularity's own cubemap again, as Singularity does at scene start.</summary>
        private static void Capture(object inst)
        {
            if (!(galaxyCubemapField.GetValue(inst) is Cubemap cube)) return;
            GalaxyCubeControl g = GalaxyCubeControl.Instance;
            ScaledCamera sc = ScaledCamera.Instance;
            if (g == null || sc == null || sc.galaxyCamera == null) return;
            var block = cubeBlockField?.GetValue(inst) as MaterialPropertyBlock;
            var faces = CubeRenderers?.GetValue(g) as Renderer[];
            Color old = block != null ? block.GetColor("_Color") : Color.white;
            Quaternion rotation = g.transform.rotation;
            var w = Stopwatch.StartNew();
            try
            {
                if (block != null && faces != null)
                {
                    block.SetColor("_Color", Color.white);
                    foreach (Renderer r in faces) if (r != null) r.SetPropertyBlock(block);
                }
                g.transform.rotation = g.initRot;
                SkyRenderer.WithFullFade(() => sc.galaxyCamera.RenderToCubemap(cube), CaptureGain);
                Captures++;
            }
            catch (Exception e)
            {
                Log.Warn("Singularity: capturing the sky again threw: " + e.Message);
            }
            finally
            {
                g.transform.rotation = rotation;
                if (block != null && faces != null)
                {
                    block.SetColor("_Color", old);
                    foreach (Renderer r in faces) if (r != null) r.SetPropertyBlock(block);
                }
                LastCaptureMs = w.Elapsed.TotalMilliseconds;
            }
        }

        private static void Fail(string why)
        {
            failed = true;
            Failure = why;
            Log.Error("Singularity: " + why + ". Black holes keep their plain black look for this session.");
            foreach (Entry e in Wanted.Values) Detach(e);
        }

        // ------------------------------------------------------------------ dev readout

        /// <summary>Dev: the galaxy fade colour Singularity's material multiplies the sky copy by.</summary>
        private static string ShaderFade(object singularityObject)
        {
            try
            {
                FieldInfo f = singularityObject.GetType().GetField("singularityMaterial", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                return f?.GetValue(singularityObject) is Material m && m.HasProperty("galaxyFadeColor") ? m.GetColor("galaxyFadeColor").ToString() : null;
            }
            catch (Exception) { return null; }
        }

        internal static Dictionary<string, object> Status()
        {
            object inst = Present && !failed ? ReadyInstance() : null;
            int listed = -1;
            try { if (inst != null) listed = ((IList)loadedObjectsField.GetValue(inst)).Count; }
            catch (Exception) { listed = -2; }
            var slots = new List<object>();
            foreach (Entry e in Wanted.Values)
            {
                bool attached = (e.Object as UnityEngine.Object) != null;
                MeshRenderer mr = e.Slot.Body != null && e.Slot.Body.scaledBody != null ? e.Slot.Body.scaledBody.GetComponent<MeshRenderer>() : null;
                object enclosing = null;
                try { if (attached && enclosingRadiusField != null) enclosing = enclosingRadiusField.GetValue(e.Object); }
                catch (Exception) { enclosing = null; }
                slots.Add(new Dictionary<string, object>
                {
                    { "slot", e.Slot.Definition.InternalName }, { "group", e.Slot.Definition.Group }, { "radiusM", e.RadiusM },
                    { "attached", attached }, { "gravity", attached ? (object)e.Gravity : null }, { "enclosingScaled", enclosing },
                    { "scaledMeshShown", mr != null ? (object)mr.enabled : null },
                    { "shaderFade", attached ? ShaderFade(e.Object) : null },
                    { "centre", e.Centre }, { "disc", e.DiscPath },
                });
            }
            int spheres = 0;
            if (ScaledSpace.Instance != null)
                foreach (Transform t in ScaledSpace.Instance.GetComponentsInChildren<Transform>(true))
                    if (t.name.EndsWith(" singularity", StringComparison.Ordinal)) spheres++;
            CelestialBody view = SkyRenderer.ViewStar();
            return new Dictionary<string, object>
            {
                { "present", Present }, { "active", Active }, { "failure", Failure }, { "ready", inst != null },
                { "lensing", SkySettings.BlackHoleLensing }, { "discs", SkySettings.AccretionDiscs }, { "photoLook", SkySettings.PhotoLook },
                { "loadedObjects", listed }, { "spheres", spheres }, { "slots", slots },
                { "viewStar", view != null ? view.bodyName : null }, { "viewGroup", view != null ? PoolRegistry.GroupOf(view) : -1 },
                { "attaches", Attaches }, { "detaches", Detaches }, { "captures", Captures }, { "lastCaptureMs", LastCaptureMs },
                { "capturedKey", capturedKey }, { "shownKey", SkyRenderer.ShownKey }, { "autoCapture", AutoCapture },
                { "captureGain", CaptureGain }, { "discPath", DiscPathOverride ?? DiscRelativePath }, { "skyFade", SkyRenderer.Fade.ToString() },
                { "objectCubemapResolution", inst != null ? ReadInt(inst, "objectCubemapResolution") : null },
                { "galaxyCubemapResolution", inst != null ? ReadInt(inst, "galaxyCubemapResolution") : null },
            };
        }

        private static object ReadInt(object inst, string field)
        {
            try { return mainType.GetField(field, BindingFlags.Public | BindingFlags.Instance)?.GetValue(inst); }
            catch (Exception) { return null; }
        }

        /// <summary>Dev: capture the sky copy again on the next frame.</summary>
        internal static void RequestCapture() => captureWanted = captureForced = true;

        /// <summary>Takes every object off, to be attached again next frame with the settings as they are now.</summary>
        internal static void ReattachAll()
        {
            foreach (Entry e in Wanted.Values)
            {
                Detach(e);
                e.NotBeforeFrame = Time.frameCount + 1;
            }
        }
    }

    /// <summary>Drives <see cref="SingularityBlackHoles"/> each frame and resets it at the main menu.</summary>
    [KSPAddon(KSPAddon.Startup.EveryScene, false)]
    internal sealed class SingularityBlackHolesDriver : MonoBehaviour
    {
        private void Awake()
        {
            if (HighLogic.LoadedScene == GameScenes.MAINMENU) SingularityBlackHoles.ResetForMainMenu();
        }

        private void Update() => SingularityBlackHoles.Tick();

        private void LateUpdate() => SingularityBlackHoles.LateTick();
    }
}
