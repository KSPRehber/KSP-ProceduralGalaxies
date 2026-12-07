using System.Collections.Generic;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Systems;
using UnityEngine;

namespace ProceduralGalaxies.Pool
{
    /// <summary>
    /// Close-up ground detail per kind on stock shaders (docs/p5-plan.md step 1, research 20 §1.5).
    /// <para>Every pool slot's PQS quality fields point at its template's shared materials (Duna's or Laythe's), so an
    /// airless moon wore Duna's dune ripples and red fog ramp. Every non-Kerbin stock body uses the same terrain shaders,
    /// so a slot can instead use copies of a <b>donor</b> body's three quality materials, chosen by kind: Mun's regolith
    /// for moons, Vall's ice for icy moons, Moho's dark rock for lava. The detail textures are stock assets already in
    /// memory, so only the material copies cost anything.</para>
    /// <para>The detail texture multiplies our vertex colour (P5 step 0, probe G2), so donors are neutral where they can be.
    /// On each copy: the height bands match our field's alpha, <c>AERIAL_ON</c> only with an atmosphere, and the fog ramp
    /// is generated from the body's sky colour. Park puts the template's materials back and destroys ours. Never edit the
    /// donor's or the template's materials: other bodies share them.</para>
    /// </summary>
    internal static class SlotTerrainMaterials
    {
        /// <summary>
        /// Donor stock bodies per kind; the surface seed picks one when there are several. Taste: revisit after P5. Eeloo is
        /// not a donor: its materials set no texturing keywords and its low quality is a five-band shader, so the ground
        /// showed only our vertex colour (P5 step 1).
        /// </summary>
        private static readonly Dictionary<BodyKind, string[]> Airless = new Dictionary<BodyKind, string[]>
        {
            { BodyKind.Moon, new[] { "Mun", "Tylo", "Ike" } },
            { BodyKind.IcyMoon, new[] { "Vall", "Minmus" } },
            { BodyKind.Ice, new[] { "Vall", "Minmus" } },
            { BodyKind.Lava, new[] { "Moho" } },
            { BodyKind.Rocky, new[] { "Dres", "Mun" } },
            { BodyKind.Ocean, new[] { "Laythe" } },
        };

        private static readonly Dictionary<BodyKind, string[]> WithAir = new Dictionary<BodyKind, string[]>
        {
            { BodyKind.Moon, new[] { "Dres", "Duna" } },
            { BodyKind.IcyMoon, new[] { "Vall", "Minmus" } },
            { BodyKind.Ice, new[] { "Vall", "Minmus" } },
            { BodyKind.Lava, new[] { "Moho" } },
            { BodyKind.Rocky, new[] { "Duna", "Dres" } },
            { BodyKind.Ocean, new[] { "Laythe" } },
        };

        /// <summary>Fog ramp brightness at u = k/8, from Duna's stock ramp (sky colour at u = 0, black from u ≈ 0.75).</summary>
        private static readonly float[] FogFalloff = { 1f, 0.91f, 0.71f, 0.36f, 0.13f, 0.04f, 0.01f, 0f, 0f };

        /// <summary>The materials a slot had from its template, and what we made in their place.</summary>
        internal sealed class State
        {
            public bool Captured;
            public Material Low, Medium, High, Ultra, Fallback;
            public float TemplateGlobalDensity;
            public string Donor;
            public readonly List<Object> Ours = new List<Object>();
        }

        /// <summary>The donor stock body for a surface, or null to keep the template's materials.</summary>
        internal static string DonorFor(SurfaceSpec surface, bool hasAtmosphere)
        {
            if (surface == null) return null;
            Dictionary<BodyKind, string[]> table = hasAtmosphere ? WithAir : Airless;
            if (!table.TryGetValue(surface.Kind, out string[] names) || names.Length == 0) return null;
            return names[(int)(surface.Seed % (ulong)names.Length)];
        }

        /// <summary>
        /// Gives <paramref name="pqs"/> copies of <paramref name="donorName"/>'s quality materials, set up for this body.
        /// Call before <c>RebuildSphere</c>, which hands the new surface material to every quad. Main thread.
        /// </summary>
        internal static bool Apply(PQS pqs, State st, string donorName, KspBodySpec spec, string slotName)
        {
            PQS donor = donorName != null ? FlightGlobals.GetBodyByName(donorName)?.pqsController : null;
            if (donor == null || donor.highQualitySurfaceMaterial == null)
            {
                if (donorName != null) Log.Warn("Terrain " + slotName + ": donor " + donorName + " has no terrain materials; template materials kept.");
                Restore(pqs, st);
                return false;
            }
            Capture(pqs, st);
            bool air = spec.Atmosphere != null;
            AtmosphereLook sky = spec.Appearance?.Atmosphere;
            Texture2D fog = air ? FogRamp(sky != null ? sky.SkyColor : new SurfaceColor(0.5, 0.6, 0.8), slotName) : null;

            var made = new List<Object>();
            if (fog != null) made.Add(fog);
            Material Copy(Material source)
            {
                if (source == null) return null;
                var m = new Material(source) { name = source.name + " (PG " + slotName + ")" };
                m.CopyKeywordsFrom(source);
                SetBands(m, source);
                if (air)
                {
                    Keyword(m, "AERIAL_ON", "AERIAL_OFF");
                    if (m.HasProperty("_fogColorRamp")) m.SetTexture("_fogColorRamp", fog);
                    if (m.HasProperty("_globalDensity")) m.SetFloat("_globalDensity", st.TemplateGlobalDensity);
                }
                else Keyword(m, "AERIAL_OFF", "AERIAL_ON");
                made.Add(m);
                return m;
            }

            Material replaced = pqs.surfaceMaterial;
            pqs.lowQualitySurfaceMaterial = Copy(donor.lowQualitySurfaceMaterial);
            pqs.mediumQualitySurfaceMaterial = Copy(donor.mediumQualitySurfaceMaterial);
            pqs.highQualitySurfaceMaterial = Copy(donor.highQualitySurfaceMaterial);
            pqs.ultraQualitySurfaceMaterial = Copy(donor.ultraQualitySurfaceMaterial);
            pqs.fallbackMaterial = Copy(donor.fallbackMaterial);
            // Looks B5: our ground shader in high and ultra when it is available; the donor stays in low and medium.
            Material ground = GroundMaterials.Create(spec.Appearance?.Surface, slotName);
            if (ground != null)
            {
                // The same aerial fog inputs as the donor copies: keyword by air, the generated ramp, the template density.
                if (air)
                {
                    Keyword(ground, "AERIAL_ON", "AERIAL_OFF");
                    ground.SetTexture("_fogColorRamp", fog);
                    ground.SetFloat("_globalDensity", st.TemplateGlobalDensity);
                }
                else Keyword(ground, "AERIAL_OFF", "AERIAL_ON");
                pqs.highQualitySurfaceMaterial = ground;
                pqs.ultraQualitySurfaceMaterial = ground;
                made.Add(ground);
            }
            GroundMaterials.Track(pqs, ground != null ? spec.Appearance?.Surface : null);
            pqs.ApplyTerrainShaderSettings(); // clones the pick for this graphics setting into surfaceMaterial
            DestroyReplaced(replaced, pqs, st);
            foreach (Object o in st.Ours) if (o != null) Object.Destroy(o);
            st.Ours.Clear();
            st.Ours.AddRange(made);
            st.Donor = donorName;
            return true;
        }

        /// <summary>Puts the template's materials back and destroys ours (slot parked, or no surface). Main thread.</summary>
        internal static void Restore(PQS pqs, State st)
        {
            GroundMaterials.Track(pqs, null);
            if (!st.Captured || st.Donor == null) return;
            Material replaced = pqs.surfaceMaterial;
            pqs.lowQualitySurfaceMaterial = st.Low;
            pqs.mediumQualitySurfaceMaterial = st.Medium;
            pqs.highQualitySurfaceMaterial = st.High;
            pqs.ultraQualitySurfaceMaterial = st.Ultra;
            pqs.fallbackMaterial = st.Fallback;
            pqs.ApplyTerrainShaderSettings();
            DestroyReplaced(replaced, pqs, st);
            foreach (Object o in st.Ours) if (o != null) Object.Destroy(o);
            st.Ours.Clear();
            st.Donor = null;
        }

        private static void Capture(PQS pqs, State st)
        {
            if (st.Captured) return;
            st.Low = pqs.lowQualitySurfaceMaterial;
            st.Medium = pqs.mediumQualitySurfaceMaterial;
            st.High = pqs.highQualitySurfaceMaterial;
            st.Ultra = pqs.ultraQualitySurfaceMaterial;
            st.Fallback = pqs.fallbackMaterial;
            Material sm = pqs.surfaceMaterial;
            st.TemplateGlobalDensity = sm != null && sm.HasProperty("_globalDensity") ? sm.GetFloat("_globalDensity") : -5e-6f;
            st.Captured = true;
        }

        /// <summary>
        /// <c>ApplyTerrainShaderSettings</c> leaves the previous surface material behind. It is a per-slot clone (stock's
        /// from <c>PQS.Start</c>, or ours), never a shared asset, unless it is one of the quality fields themselves.
        /// </summary>
        private static void DestroyReplaced(Material replaced, PQS pqs, State st)
        {
            if (replaced == null || replaced == pqs.surfaceMaterial) return;
            if (replaced == st.Low || replaced == st.Medium || replaced == st.High || replaced == st.Ultra || replaced == st.Fallback) return;
            if (st.Ours.Contains(replaced)) return; // destroyed with the rest of ours
            Object.Destroy(replaced);
        }

        /// <summary>
        /// Our field's vertex alpha runs 0 (lowest ground) to 1 (highest). The low band covers the bottom quarter; a
        /// donor with a high-band texture (ice caps, snow) gets the top tenth. Taste: revisit after P5.
        /// </summary>
        private static void SetBands(Material m, Material source)
        {
            bool high = source.IsKeywordEnabled("HIGH_TEXTURING_ON") || (source.HasProperty("_highTex") && source.GetTexture("_highTex") != null);
            Set(m, "_lowStart", 0f);
            Set(m, "_lowEnd", 0.25f);
            Set(m, "_highStart", high ? 0.8f : 1f);
            Set(m, "_highEnd", high ? 0.95f : 1f);
        }

        private static void Set(Material m, string name, float value)
        {
            if (m.HasProperty(name)) m.SetFloat(name, value);
        }

        private static void Keyword(Material m, string on, string off)
        {
            m.DisableKeyword(off);
            m.EnableKeyword(on);
        }

        /// <summary>The terrain fog ramp: the sky colour at u = 0 fading to black, shaped like Duna's stock ramp.</summary>
        private static Texture2D FogRamp(SurfaceColor sky, string slotName)
        {
            const int w = 256, h = 4;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = slotName + "_fog", wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[w * h];
            for (int x = 0; x < w; x++)
            {
                float u = x / (float)(w - 1) * 8f;
                int i = Mathf.Min((int)u, FogFalloff.Length - 2);
                float f = Mathf.Lerp(FogFalloff[i], FogFalloff[i + 1], u - i);
                var c = new Color32((byte)(sky.R * f * 255), (byte)(sky.G * f * 255), (byte)(sky.B * f * 255), 255);
                for (int y = 0; y < h; y++) px[y * w + x] = c;
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }
    }
}
