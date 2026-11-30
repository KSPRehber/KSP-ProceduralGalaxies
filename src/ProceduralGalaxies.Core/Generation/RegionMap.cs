using System;
using ProceduralGalaxies.Core.Determinism;
using ProceduralGalaxies.Core.Model;
using ProceduralGalaxies.Core.Systems;

namespace ProceduralGalaxies.Core.Generation
{
    /// <summary>
    /// Names regions of the galaxy (core, spiral arms, the rifts between them, halo, outer rim) from the same
    /// arm geometry that shapes star density. Arm and core names are generated from the galaxy seed, so every
    /// galaxy has its own. Pure, thread-safe and deterministic.
    /// </summary>
    public sealed class RegionMap
    {
        private const ulong RegionStream = 0x5245_4749_4F4E_0000UL; // "REGION"

        private static readonly string[] Roman = { "I", "II", "III", "IV", "V", "VI", "VII", "VIII" };

        private readonly GalaxyParameters _p;
        private readonly SpiralArms _arms;
        private readonly string[] _armNames;
        private readonly string _coreName;

        public RegionMap(ulong seed, GalaxyParameters parameters)
        {
            _p = parameters ?? throw new ArgumentNullException(nameof(parameters));
            _arms = new SpiralArms(parameters);
            _armNames = new string[parameters.ArmCount];
            for (int j = 0; j < _armNames.Length; j++)
            {
                // Re-draw on collision so two arms never share a name.
                for (int attempt = 0; ; attempt++)
                {
                    var d = new Draw(AddressHash.Of(seed, RegionStream, (ulong)j, (ulong)attempt));
                    string name = Names.ProperName(ref d);
                    if (Array.IndexOf(_armNames, name, 0, j) < 0 || attempt > 16)
                    {
                        _armNames[j] = name;
                        break;
                    }
                }
            }
            var cd = new Draw(AddressHash.Of(seed, RegionStream, 0xC0DEUL));
            _coreName = Names.ProperName(ref cd);
        }

        public string ArmName(int arm) => _armNames[arm];

        public string CoreName => _coreName;

        /// <summary>Region at the centre of a sector.</summary>
        public GalacticRegion Classify(SectorCoord sector)
        {
            double half = _p.SectorSizeLy / 2.0;
            return Classify(sector.X * (double)_p.SectorSizeLy + half, sector.Y * (double)_p.SectorSizeLy + half,
                sector.Z * (double)_p.SectorSizeLy + half);
        }

        /// <summary>Region at a galactocentric position in light-years (+Z is galactic north).</summary>
        public GalacticRegion Classify(double xLy, double yLy, double zLy)
        {
            double r = DetMath.Sqrt(xLy * xLy + yLy * yLy);
            double az = Math.Abs(zLy);

            if (r < _p.BulgeRadiusLy && az < _p.BulgeRadiusLy)
                return new GalacticRegion(RegionKind.Core, -1, -1, RegionBand.None, _coreName + " Core", "Core");

            if (r > _p.MaxRadiusLy)
                return new GalacticRegion(RegionKind.Void, -1, -1, RegionBand.None, "Intergalactic space", "Void");

            if (az > 3.0 * _p.DiscScaleHeightLy)
            {
                string side = zLy > 0 ? "north" : "south";
                return new GalacticRegion(RegionKind.Halo, -1, -1, RegionBand.None, _coreName + " Halo, " + side, "Halo, " + side);
            }

            if (r > 0.85 * _p.MaxRadiusLy)
                return new GalacticRegion(RegionKind.OuterRim, -1, -1, RegionBand.None, "Outer Rim", "Outer Rim");

            RegionBand band = r < 0.4 * _p.MaxRadiusLy ? RegionBand.Inner : r < 0.65 * _p.MaxRadiusLy ? RegionBand.Middle : RegionBand.Outer;
            string bandWord = band == RegionBand.Inner ? "inner" : band == RegionBand.Middle ? "middle" : "outer";

            if (_p.ArmCount == 0 || r < _p.ArmStartRadiusLy)
                return new GalacticRegion(RegionKind.Rift, -1, -1, band, _coreName + " Disc", "Disc, " + bandWord);

            var (arm, offset) = _arms.Nearest(xLy, yLy);
            if (_arms.IsInArm(offset))
                return new GalacticRegion(RegionKind.Arm, arm, -1, band, _armNames[arm] + " Arm", "Arm " + Numeral(arm) + ", " + bandWord);

            int other = ((offset > 0 ? arm + 1 : arm - 1) % _p.ArmCount + _p.ArmCount) % _p.ArmCount;
            int a = Math.Min(arm, other), b = Math.Max(arm, other);
            if (_p.ArmCount == 1) b = a;
            string riftName = a == b ? _armNames[a] + " Rift" : _armNames[a] + "–" + _armNames[b] + " Rift";
            return new GalacticRegion(RegionKind.Rift, a, b, band, riftName, "Rift " + Numeral(a) + "/" + Numeral(b) + ", " + bandWord);
        }

        private static string Numeral(int i) => i >= 0 && i < Roman.Length ? Roman[i] : (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
