using System;
using ProceduralGalaxies.Core.Ksp;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Surface.Rules
{
    /// <summary>
    /// What a generated solid body shows (surface features W7): the facts the look-level consistency rules
    /// (<see cref="LookRules"/>) and the 2026-12-09 audit's flags (<see cref="AuditFlags"/>) judge, read from the mapped spec,
    /// the stored surface, its cloud layer and its ground families, never from the code that chose them. The planet state
    /// says what the body is; these facts say what a player sees. Measurement only: nothing in generation reads this class.
    /// </summary>
    public sealed class LookFacts
    {
        private LookFacts(Vbid id, BodyCharacter character)
        {
            Id = id;
            Character = character;
        }

        public Vbid Id { get; }
        public BodyKind Kind { get; private set; }
        public SurfaceStyle Style { get; private set; }
        /// <summary>A moon (address depth 2 or more), as the audit's "role".</summary>
        public bool IsMoon { get; private set; }
        /// <summary>The surface version the look was generated with.</summary>
        public int SurfaceVersion { get; private set; }

        // ------------------------------------------------------------------ the air as stored for KSP
        public bool HasAir { get; private set; }
        public double PressureKPa { get; private set; }
        /// <summary>The surface temperature as the mapper gives it: KSP's sea-level temperature with air, T_eq without (research 30 §5).</summary>
        public double SurfaceTemperatureK { get; private set; }
        public double EquilibriumTempK { get; private set; }
        /// <summary>The stored air holds oxygen.</summary>
        public bool Oxygen { get; private set; }

        // ------------------------------------------------------------------ the surface
        /// <summary>A KSP ocean (the stored sea, open water as shown today).</summary>
        public bool Ocean { get; private set; }
        /// <summary>
        /// The KSP ocean is shown under an ice lid (research 30 §5.2 rule 3: a cold stored Ocean-kind sea keeps its KSP ocean
        /// and takes an ice lid, A7). False on every body today: no surface version draws a lid. TODO(W33, SF-85 and SF-86:
        /// sea ice, shelves and snowball worlds): set it from the stored lid when that wave draws one, so that F1.ocean holds
        /// on the A7 ocean worlds that show it.
        /// </summary>
        public bool OceanIceLid { get; private set; }
        public bool PolarCaps { get; private set; }
        /// <summary>The terrain glows (lava worlds, the Sulfur style, lava lakes: <see cref="SurfaceSpec.Glows"/>).</summary>
        public bool Glows { get; private set; }
        public int LavaLakes { get; private set; }
        public int VentFields { get; private set; }
        public int DuneFields { get; private set; }
        public int RayCraters { get; private set; }
        public bool Craters { get; private set; }
        /// <summary>Crater presence (0 without craters); "heavy" from 0.4 (the frozen L3-v4 key's crater regime).</summary>
        public double CraterPresence { get; private set; }
        /// <summary>
        /// The oxygen palette's green accent (an Ocean kind of the Classic or Archipelago style under oxygen air): land plants
        /// as a colour (research 30 §3.4, "oxygen means a fixed green").
        /// </summary>
        public bool GreenTint { get; private set; }
        public GroundFamily GroundLow { get; private set; }
        public GroundFamily GroundMid { get; private set; }
        public GroundFamily GroundHigh { get; private set; }
        public GroundFamily GroundSteep { get; private set; }
        /// <summary>The stored body character (version 5 and later; <see cref="BodyCharacter.None"/> before).</summary>
        public BodyCharacter Character { get; }

        // ------------------------------------------------------------------ the air as shown
        /// <summary>The cloud layer's kind, or null without one.</summary>
        public CloudKind? Cloud { get; private set; }
        /// <summary>Share of the sphere under cloud (0 without a layer).</summary>
        public double CloudCover { get; private set; }
        /// <summary>A full-cover deck or haze (<see cref="CloudLook.FullCover"/>).</summary>
        public bool CloudFullCover { get; private set; }
        /// <summary>How strongly latitude belts shape the layer.</summary>
        public double CloudBanding { get; private set; }
        /// <summary>The stored sky colour, or null.</summary>
        public SurfaceColor? Sky { get; private set; }

        /// <summary>The heavy crater regime of the frozen L3-v4 key (presence 0.4 or more).</summary>
        public const double DenseCraterPresence = 0.4;

        /// <summary>Whether the ground shows <paramref name="f"/> in its low, mid or high band (the audit's reading; steep faces are rock).</summary>
        public bool Shows(GroundFamily f) => GroundLow == f || GroundMid == f || GroundHigh == f;

        /// <summary>Dense craters (the heavy regime of the L3-v4 key).</summary>
        public bool DenseCraters => Craters && CraterPresence >= DenseCraterPresence;

        /// <summary>
        /// The facts of a mapped solid body: <paramref name="ksp"/> as mapped, <paramref name="body"/> its generated data,
        /// <paramref name="surface"/> its stored surface and <paramref name="cloud"/> its cloud layer (<see cref="CloudLook.For(Ksp.KspBodySpec)"/>).
        /// </summary>
        public static LookFacts Of(KspBodySpec ksp, BodyData body, SurfaceSpec surface, CloudLook? cloud)
        {
            if (ksp == null) throw new ArgumentNullException(nameof(ksp));
            if (body == null) throw new ArgumentNullException(nameof(body));
            if (surface == null) throw new ArgumentNullException(nameof(surface));
            KspAtmosphereSpec? atm = ksp.Atmosphere;
            GroundLook g = GroundLook.For(surface);
            bool oxygen = atm?.ContainsOxygen == true;
            var f = new LookFacts(ksp.Id, surface.FeatureSet.Character)
            {
                Kind = surface.Kind,
                Style = surface.Style,
                IsMoon = body.Id.Depth >= 2,
                SurfaceVersion = surface.Version,
                HasAir = atm != null,
                PressureKPa = atm?.PressureSeaLevelKPa ?? 0,
                SurfaceTemperatureK = atm != null ? atm.TemperatureSeaLevelK : body.EquilibriumTempK,
                EquilibriumTempK = body.EquilibriumTempK,
                Oxygen = oxygen,
                Ocean = surface.HasOcean,
                OceanIceLid = false, // no surface version draws a lid yet (W33)
                PolarCaps = surface.HasPolarCaps,
                Glows = surface.Glows,
                LavaLakes = surface.Landforms.LavaLakeCount,
                VentFields = surface.Landforms.VentFieldCount,
                DuneFields = surface.Landforms.DuneFieldCount,
                RayCraters = surface.Landforms.RayCraterCount,
                Craters = surface.HasCraters,
                CraterPresence = surface.HasCraters ? surface.CraterPresence : 0,
                GreenTint = surface.Kind == BodyKind.Ocean && (surface.Style == SurfaceStyle.Classic || surface.Style == SurfaceStyle.Archipelago) &&
                            body.Atmosphere?.HasOxygen == true,
                GroundLow = g.Low,
                GroundMid = g.Mid,
                GroundHigh = g.High,
                GroundSteep = g.Steep,
                Cloud = cloud?.Kind,
                CloudCover = cloud?.Coverage ?? 0,
                CloudFullCover = cloud?.FullCover == true,
                CloudBanding = cloud?.Banding ?? 0,
                Sky = ksp.Appearance?.Atmosphere?.SkyColor,
            };
            return f;
        }

        public override string ToString() =>
            Id + " " + Kind + "/" + Style + (IsMoon ? " moon" : "") + (HasAir ? " " + PressureKPa.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " kPa" : " airless") +
            " " + SurfaceTemperatureK.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " K (Teq " +
            EquilibriumTempK.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " K) cloud " + (Cloud?.ToString() ?? "none") +
            (Ocean ? " ocean" : "") + (PolarCaps ? " caps" : "") + (Glows ? " glows" : "") + (DuneFields > 0 ? " dunes" : "") +
            " ground " + GroundLow + "/" + GroundMid + "/" + GroundHigh;
    }
}
