using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Surface;
using ProceduralGalaxies.Core.Surface.Composition;
using ProceduralGalaxies.Core.Surface.Features;
using ProceduralGalaxies.Core.Surface.State;
using ProceduralGalaxies.GoldenCheck.Terms;
using Xunit;
using Xunit.Abstractions;

namespace ProceduralGalaxies.Core.Tests.Surface.Composition
{
    public class ReviewRimBreachTests
    {
        private readonly ITestOutputHelper _out;
        public ReviewRimBreachTests(ITestOutputHelper o) => _out = o;

        private static readonly FeatureRegistry Local = FeatureRegistry.Build(new[] { typeof(Pit996) });

        private static (double X, double Y, double Z) Around(in LandformInfo i, double angle, double turn)
        {
            double cx = i.X, cy = i.Y, cz = i.Z, e1x = i.Tx, e1y = i.Ty, e1z = i.Tz;
            double e2x = cy * e1z - cz * e1y, e2y = cz * e1x - cx * e1z, e2z = cx * e1y - cy * e1x;
            double ca = Math.Cos(turn), sa = Math.Sin(turn), cr = Math.Cos(angle), sr = Math.Sin(angle);
            double x = cr * cx + sr * (ca * e1x + sa * e2x), y = cr * cy + sr * (ca * e1y + sa * e2y), z = cr * cz + sr * (ca * e1z + sa * e2z);
            double n = Math.Sqrt(x * x + y * y + z * z);
            return (x / n, y / n, z / n);
        }

        private static double RingLow(TerrainField f, in LandformInfo i, double angle, int n)
        {
            double low = double.PositiveInfinity;
            for (int k = 0; k < n; k++)
            {
                var (x, y, z) = Around(i, angle, k * 2 * Math.PI / n);
                low = Math.Min(low, f.RawHeightM(x, y, z));
            }
            return low;
        }

        [Fact]
        public void NarrowPitOnRimBetweenRimPoints()
        {
            var fail = new List<string>();
            int cases = 0;
            double worst = 0;
            string worstLabel = "";
            IReadOnlyList<SurfaceSpec> golden = GoldenSurfaces.Specs;
            for (int b = 0; b < golden.Count; b++)
            {
                SurfaceSpec s = golden[b];
                if (s.Landforms.Kinds == 0) continue;
                var v4 = new TerrainField(s);
                foreach (LandformInfo i in v4.PlacedLandforms)
                {
                    if (i.Kind != LandformKinds.LavaLakes) continue;
                    double rc = i.ScaleM / s.RadiusM;
                    double surface4 = v4.RawHeightM(i.X, i.Y, i.Z), floor4 = surface4 - v4.LavaDepthAt(i.X, i.Y, i.Z);
                    double low4 = RingLow(v4, i, rc, 1440);
                    var (px, py, pz) = Around(i, rc, Math.PI / 16); // on the rim, halfway between rim points 0 and 1
                    double cap = 2 * Math.Sin(0.5 * 0.12 * rc); // pit 0.12 Rc in radius (rim points are 0.196 Rc away), flat floor within 0.08 Rc
                    double pitFloor = floor4 - 50;
                    FeatureRecord r = FeatureWriter.ForTest(996).Direction(px, py, pz).Param(cap).Param(pitFloor).ToRecord();
                    var f = new TerrainField(PipelineSpecs.WithVersion(s, FeatureSet.FirstVersion, new FeatureSet(TermStubs.Character, new List<FeatureRecord> { r })), Local);
                    Assert.Empty(f.CompositionProblems);
                    double depth = f.LavaDepthAt(i.X, i.Y, i.Z), surface = f.RawHeightM(i.X, i.Y, i.Z);
                    double low = RingLow(f, i, rc, 1440);
                    double notchGround = f.RawHeightM(px, py, pz);
                    cases++;
                    _out.WriteLine("b" + b + " depth " + depth.ToString("F1") + " surface " + surface.ToString("F1") + " s4 " + surface4.ToString("F1") + " floor4 " + floor4.ToString("F1") + " notch " + notchGround.ToString("F1") + " low " + low.ToString("F1") + " low4 " + low4.ToString("F1") + " listed " + f.LavaLakes.Count);
                    if (depth <= 0) continue;
                    double over = surface - low - Math.Max(0, surface4 - low4);
                    string label = "golden body " + b + " (" + s.Kind + "/" + s.Style + ") seed " + s.Seed + ", lake at (" + i.X.ToString("R", CultureInfo.InvariantCulture) + "," + i.Y.ToString("R", CultureInfo.InvariantCulture) + "," + i.Z.ToString("R", CultureInfo.InvariantCulture) + ") rc " + rc.ToString("R", CultureInfo.InvariantCulture) +
                                   ": lava " + depth.ToString("F1") + " m deep, surface " + surface.ToString("F1") + " (v4 " + surface4.ToString("F1") + "), dense rim low " + low.ToString("F1") +
                                   " (v4 " + low4.ToString("F1") + "), ground in the rim breach " + notchGround.ToString("F1") + ", over " + over.ToString("F1") + " m";
                    if (over > 1)
                    {
                        fail.Add(label);
                        if (over > worst) { worst = over; worstLabel = label; }
                    }
                }
            }
            _out.WriteLine(cases + " lakes with a rim pit, " + fail.Count + " keep lava above the breach; worst: " + worstLabel);
            foreach (string l in fail) _out.WriteLine(l);
            Assert.True(fail.Count == 0, fail.Count + " of " + cases + "; worst " + worstLabel);
        }

        private abstract class LocalFeature : FeatureDef
        {
            public override Eligibility Needs(PlanetState s) => Eligibility.No;
            public override void Draw(PlanetState s, BodyCharacter c, ref FeatureStream r, FeatureWriter w) { }
        }

        [Feature(996, "Review rim pit", Stage = Stage.Constructs)]
        private sealed class Pit996 : LocalFeature
        {
            public override void Compose(FeatureRecord record, ComposeContext context) => context.Add(new Pit(record, context.LegacyRawMaxM - record[4] + 1));
        }

        private sealed class Pit : HeightTerm
        {
            private readonly double X, Y, Z, R, _floor, _rise;
            public Pit(FeatureRecord r, double rise) : base(Stage.Constructs, HeightBounds.Min(r[4], r[4] + rise))
            {
                X = r[0]; Y = r[1]; Z = r[2]; R = r[3];
                SetCap(X, Y, Z, 1 - 0.5 * R * R);
                _floor = r[4];
                _rise = rise;
            }
            public override double Apply(ref FieldContext c, double h)
            {
                double d = 2 - 2 * (c.X * X + c.Y * Y + c.Z * Z);
                double s = Math.Sqrt(d > 0 ? d : 0) / R;
                double v = _floor + _rise * (1 - TermStubs.Smooth(3 * (1 - s)));
                return v < h ? v : h;
            }
            public override HeightChange Change(in TermRegion region, double low, double high) => ChangeFromBounds(low, high);
        }
    }
}
