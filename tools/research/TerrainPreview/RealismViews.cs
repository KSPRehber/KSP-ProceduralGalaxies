// Looks phase B6 realism pass: far views of the landforms at true relief, with aerial perspective by the body's air, so
// the owner can judge how they read from orbit and from high up (the landform sheets exaggerate slopes 2–8×, which
// makes everything look like a clay model). Uses only the public Core API, so the same views can be rendered against an
// older Core build for before/after comparisons.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ProceduralGalaxies.Core.Surface;

internal static partial class LandformSheets
{
    /// <summary>
    /// Air as seen from afar: vertical optical depth (ground to space), scale height in metres and the in-scattered
    /// colour (the sky colour, lit). Airless bodies have none. Taste, for previews only.
    /// </summary>
    private readonly struct Air
    {
        public Air(double tau0, double scaleM, Vec color)
        {
            Tau0 = tau0;
            ScaleM = scaleM;
            Color = color;
        }

        public readonly double Tau0, ScaleM;
        public readonly Vec Color;

        public bool Any => Tau0 > 1e-4;

        /// <summary>Optical depth of the straight path from altitude <paramref name="a0"/> to <paramref name="a1"/> over <paramref name="z"/> metres of ground.</summary>
        public double Path(double a0, double a1, double z, double radiusM)
        {
            if (!Any) return 0;
            double len = Math.Sqrt(z * z + (a1 - a0) * (a1 - a0)), sum = 0;
            const int n = 8;
            for (int i = 0; i < n; i++)
            {
                double s = (i + 0.5) / n, h = a0 * (1 - s) + a1 * s - z * z * s * (1 - s) / (2 * radiusM);
                sum += Math.Exp(-Math.Max(0, h) / ScaleM);
            }
            return Tau0 / ScaleM * len * sum / n;
        }

        public Vec Apply(Vec lit, double tau, double light) =>
            tau <= 0 ? lit : Vec.Lerp(lit, Color * light, 1 - Math.Exp(-tau));
    }

    private static Air AirOf(Program.Candidate c)
    {
        var atm = c.Ksp.Atmosphere;
        if (atm == null || atm.PressureSeaLevelKPa <= 0) return new Air(0, 1, new Vec(0, 0, 0));
        SurfaceColor sky = c.Ksp.Appearance?.Atmosphere?.SkyColor ?? new SurfaceColor(0.55, 0.65, 0.8);
        // About 0.35 at Kerbin's pressure (a clear day's haze), thinner on thin air, up to 4 on the thickest.
        double tau0 = Math.Min(4, 0.35 * Math.Pow(atm.PressureSeaLevelKPa / 100, 0.75));
        // Brighten the sky colour toward its haze: haze is paler than the zenith.
        var col = Vec.Lerp(new Vec(sky.R, sky.G, sky.B), new Vec(0.85, 0.87, 0.9), 0.35);
        return new Air(tau0, Math.Max(2000, atm.DepthM / 10), col);
    }

    /// <summary>
    /// One row of the realism sheet: the orbit globe at true relief (sun about 35° up over the landform), a low-orbit
    /// top-down view, a far oblique from tens of kilometres up looking toward the horizon, and a near oblique from a few
    /// kilometres up, both at true relief. All with haze by the body's air.
    /// </summary>
    private static Image[] RealismRow(Program.Options o, Def d, int row, Program.Candidate c, SurfaceSpec spec, bool forced, StringBuilder index)
    {
        var field = new TerrainField(spec);
        int g = o.GlobeSize;
        double R = spec.RadiusM;
        List<LandformInfo> mine = field.PlacedLandforms.Where(k => k.Kind == d.Kind).ToList();
        LandformInfo info = mine[0];
        var centre = new Vec(info.X, info.Y, info.Z);
        var tangent = new Vec(info.Tx, info.Ty, info.Tz);
        Air air = AirOf(c);

        Image orbit = OrbitGlobe(field, g, centre, air, 1);
        double regional = Math.Min(Math.PI * 0.9, Math.Max(2.2 * info.RadiusM / R, 60_000 / R));
        Image low = OrbitGlobe(field, g, centre, air, 2 / (0.94 * regional));
        Vec target = LocalTarget(field, d, info, centre, tangent);
        Vec fwd = ViewDirection(d, target, tangent);
        // Far: from 15–50 km up, far enough back to see the landform's extent, inside the horizon.
        double alt = Math.Clamp(0.08 * R, 15_000, 50_000);
        double horizon = Math.Sqrt(2 * R * alt);
        double back = Math.Min(2.5 * alt, 0.5 * horizon);
        double focal = g * 1.5 / (2 * Math.Tan(30 * Math.PI / 180));
        Image far = Perspective(field, centre, fwd, back, alt, 1, g * 3 / 2, g, air, 0.62 - back * focal / (2 * R * g));
        double nearBack = d.ObliqueDist * info.ScaleM;
        Image near = Perspective(field, target, fwd, nearBack, nearBack * 0.42, 1, g * 3 / 2, g, air, 0.55);

        string name = $"realism-{d.Name}-{row}";
        Png.Write(Path.Combine(o.OutDir, name + "-orbit.png"), orbit);
        Png.Write(Path.Combine(o.OutDir, name + "-low.png"), low);
        Png.Write(Path.Combine(o.OutDir, name + "-far.png"), far);
        Png.Write(Path.Combine(o.OutDir, name + "-near.png"), near);

        var k = c.Ksp;
        string atm = k.Atmosphere == null ? "airless" : $"{k.Atmosphere.PressureSeaLevelKPa.ToString("0.##", CultureInfo.InvariantCulture)} kPa air";
        index.AppendLine($"row {row}: {c.Body.Kind} {spec.Style}{(forced ? " (FORCED, this landform only)" : "")}, \"{c.Body.DisplayName}\" in {c.SystemName}, {c.Body.Id}");
        index.AppendLine($"  radius {R / 1000:0} km, {atm} (haze depth {air.Tau0:0.00}); landforms: {spec.Landforms}");
        foreach (LandformInfo m in mine)
            index.AppendLine($"  placed at lat {Math.Asin(Math.Clamp(m.Y, -1, 1)) * 180 / Math.PI:0.0}, lon {Math.Atan2(m.Z, m.X) * 180 / Math.PI:0.0}: {m.Detail}");
        index.AppendLine($"  orbit globe and low orbit ({regional * R / 1000:0} km across) at true relief; far view from {alt / 1000:0} km up, " +
                         $"{back / 1000:0} km back; near view from {nearBack * 0.42 / 1000:0.#} km up, {nearBack / 1000:0.#} km back; true relief, 60 deg wide");
        return new[] { orbit, low, far, near };
    }

    /// <summary>
    /// Orthographic globe (zoom 1: the whole body) at true slopes, lit by a sun about 35° above the horizon at the view
    /// centre, with haze thickening toward the limb and a glow beyond it where the body has air.
    /// </summary>
    private static Image OrbitGlobe(TerrainField field, int size, Vec centre, Air air, double zoom)
    {
        var img = new Image(size, size);
        SurfaceSpec spec = field.Spec;
        double R = spec.RadiusM, half = size / 2.0, rad = half * 0.94 * zoom;
        Program.Frame(centre, out Vec e0, out Vec n0);
        Vec light = new Vec(-0.72, 0.32, 0.57).Normalized(); // right, up, toward the viewer: about 35° up at the centre
        double eps = Math.Max(1 / rad, 200 / R);
        double shell = air.Any ? 6 * air.ScaleM / R : 0;
        Parallel.For(0, size, py =>
        {
            for (int px = 0; px < size; px++)
            {
                double u = (px + 0.5 - half) / rad, v = (half - py - 0.5) / rad;
                double dist = Math.Sqrt(u * u + v * v);
                Vec bg = Program.Background;
                if (dist >= 1)
                {
                    if (air.Any && dist < 1 + shell)
                    {
                        // Limb glow: a grazing path through the air at its lowest altitude.
                        double a = (dist - 1) * R, tau = air.Tau0 * Math.Sqrt(2 * Math.PI * R / air.ScaleM) * Math.Exp(-a / air.ScaleM);
                        double sun = Math.Clamp((u * light.X + v * light.Y) / dist + 0.25, 0, 1);
                        bg = Vec.Lerp(bg, air.Color * sun, Math.Min(1, 1 - Math.Exp(-tau)));
                    }
                    img.Set(px, py, bg.X, bg.Y, bg.Z);
                    continue;
                }
                double wz = Math.Sqrt(Math.Max(0, 1 - u * u - v * v));
                Vec dir = (e0 * u + n0 * v + centre * wz).Normalized();
                SurfaceSample s = field.Sample(dir.X, dir.Y, dir.Z);
                bool water = spec.HasOcean && s.Height < 0;
                var c = new Vec(s.R, s.G, s.B);
                Vec n = dir;
                if (water) c = Vec.Lerp(c, Program.Water, Program.WaterTint);
                else n = Program.Normal(field, dir, eps, 1, out _, out _);
                double sphere = u * light.X + v * light.Y + wz * light.Z;
                double lambert = Math.Max(0, n.Dot(e0) * light.X + n.Dot(n0) * light.Y + n.Dot(centre) * light.Z);
                lambert *= Math.Clamp(sphere * 10, 0, 1);
                double k = 0.02 + 1.15 * lambert / Math.Max(0.35, light.Z);
                var lit = new Vec(Program.ToSrgb(Program.ToLinear(c.X) * k), Program.ToSrgb(Program.ToLinear(c.Y) * k), Program.ToSrgb(Program.ToLinear(c.Z) * k));
                if (s.Glow > 0) lit = lit + new Vec(1.0, 0.45, 0.1) * (0.5 * s.Glow * (1 - Math.Clamp(sphere * 3, 0, 1)));
                double tauV = air.Any ? air.Tau0 * Math.Exp(-Math.Max(0, s.Height) / air.ScaleM) / Math.Max(wz, 0.04) : 0;
                lit = air.Apply(lit, tauV, Math.Clamp(sphere * 1.6 + 0.1, 0, 1));
                double cover = Math.Clamp((1 - dist) * rad + 0.5, 0, 1);
                Vec outC = Vec.Lerp(bg, lit, cover);
                img.Set(px, py, outC.X, outC.Y, outC.Z);
            }
        });
        return img;
    }

    /// <summary>
    /// Perspective view by column marching (near to far), the camera <paramref name="back"/> metres behind
    /// <paramref name="target"/> along <paramref name="fwd"/> and <paramref name="alt"/> metres above it, pitched so the
    /// target sits at <paramref name="targetRow"/> of the height. Heights times <paramref name="exag"/>, real curvature, sun
    /// 30° up from the left-front, haze along each ray by the body's air, a sky graded from the haze colour at the horizon.
    /// </summary>
    private static Image Perspective(TerrainField f, Vec target, Vec fwd, double back, double alt, double exag, int W, int H, Air air, double targetRow)
    {
        var img = new Image(W, H);
        double R = f.Spec.RadiusM;
        Vec up = target;
        fwd = (fwd - up * fwd.Dot(up)).Normalized();
        Vec right = Cross(fwd, up);
        double hT = f.Height(target.X, target.Y, target.Z) * exag;
        double camH = hT + alt;
        double focal = W / (2 * Math.Tan(30 * Math.PI / 180));
        double horizonRow = targetRow * H - alt / back * focal;
        double el = 30 * Math.PI / 180, az = -50 * Math.PI / 180;
        Vec sunLocal = new Vec(Math.Sin(az) * Math.Cos(el), Math.Cos(az) * Math.Cos(el), Math.Sin(el));
        var space = new Vec(0.02, 0.02, 0.03);
        double camAlt = Math.Max(0, camH / exag);
        Parallel.For(0, W, i =>
        {
            double tanPhi = (i + 0.5 - W / 2.0) / focal;
            int ybuf = H;
            double zNear = back * 0.05, zFar = Math.Min(back * 6, Math.Sqrt(2 * R * camAlt) * 1.6 + back);
            for (double z = zNear; z < zFar && ybuf > 0;)
            {
                double step = Math.Max(z * 0.003, 5);
                Vec off = right * (z * tanPhi) + fwd * (z - back);
                Vec p = (target + off * (1 / R)).Normalized();
                SurfaceSample s = f.Sample(p.X, p.Y, p.Z);
                bool water = f.Spec.HasOcean && s.Height < 0;
                double ground = water ? 0 : s.Height;
                double hY = ground * exag - z * z * (1 + tanPhi * tanPhi) / (2 * R);
                double y = horizonRow + (camH - hY) / z * focal;
                int yi = (int)Math.Ceiling(y);
                if (yi < ybuf)
                {
                    var c = new Vec(s.R, s.G, s.B);
                    Vec n = water ? p : Program.Normal(f, p, Math.Max(step, 30) / R, exag, out _, out _);
                    Vec sun = (right * sunLocal.X + fwd * sunLocal.Y + p * sunLocal.Z).Normalized();
                    double lambert = Math.Max(0, n.Dot(sun));
                    double k = 0.08 + 1.1 * lambert / Math.Sin(el) * 0.7;
                    if (water) c = Vec.Lerp(c, Program.Water, Program.WaterTint);
                    var lit = new Vec(Program.ToSrgb(Program.ToLinear(c.X) * k), Program.ToSrgb(Program.ToLinear(c.Y) * k), Program.ToSrgb(Program.ToLinear(c.Z) * k));
                    if (s.Glow > 0) lit = lit + new Vec(1.0, 0.45, 0.1) * (0.9 * s.Glow);
                    double dist = z * Math.Sqrt(1 + tanPhi * tanPhi);
                    lit = air.Apply(lit, air.Path(camAlt, Math.Max(0, ground), dist, R), 1);
                    for (int yy = Math.Max(0, yi); yy < ybuf; yy++) img.Set(i, yy, lit.X, lit.Y, lit.Z);
                    ybuf = Math.Max(0, yi);
                }
                z += step;
            }
            for (int yy = 0; yy < ybuf; yy++)
            {
                // Sky: the haze colour at the horizon fading to space above it (thin air: mostly space).
                double above = Math.Max(0, (horizonRow - yy) / H);
                double glow = air.Any ? (1 - Math.Exp(-air.Tau0 * 6)) * Math.Exp(-above * 6) : 0;
                Vec sky = Vec.Lerp(space, air.Color, Math.Clamp(glow, 0, 1));
                img.Set(i, yy, sky.X, sky.Y, sky.Z);
            }
        });
        return img;
    }
}
