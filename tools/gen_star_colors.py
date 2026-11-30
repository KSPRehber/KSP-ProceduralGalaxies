#!/usr/bin/env python3
"""Regenerates src/ProceduralGalaxies.Core/MapData/StarColorTable.g.cs, the star colour lookup table.

Method (docs/research/10-astro-generation.md section 3.6):
  1. Planck spectrum B(lambda, T) integrated against the CIE 1931 2-degree colour-matching functions
     (360-830 nm) gives the colour's XYZ.
  2. White point: the 5800 K blackbody (Charity's "D58"-style choice, so the Sun looks white). Its XYZ is
     adapted onto D65 with the Bradford transform, so a 5800 K star comes out as RGB (1, 1, 1).
  3. XYZ -> linear sRGB (IEC 61966-2-1 matrix), out-of-gamut negatives clipped to 0, scaled so the largest
     channel is 1, then sRGB-encoded (KSP renders in gamma space, so the table holds display values).

Entry i is the colour at T = 1000 K * 50^(i / 255), i.e. log-spaced from 1000 K to 50 000 K.

CIE data: by default the 5 nm sampling of the official CIE 1931 2-degree table (CVRL, ciexyz31_1.csv,
copied below). Pass --cie path/to/ciexyz31_1.csv to integrate the full 1 nm table instead, or --wyman to use the
Wyman, Sloan & Shirley (2013) multi-lobe analytic fit when no table is available. The 5 nm and 1 nm tables give
the same table to 4 decimals; the analytic fit is within about 0.005 per channel above 2000 K but noticeably
greener below 1500 K, so prefer the real table.

Usage: python3 tools/gen_star_colors.py [--cie FILE | --wyman] [--check]
"""
import argparse
import math
import os

# (wavelength nm, xbar, ybar, zbar), CIE 1931 2-degree standard observer, every 5 nm (CVRL ciexyz31_1.csv).
CIE_1931_2DEG_5NM = [
    (360, 0.0001299, 3.917e-06, 0.0006061),
    (365, 0.0002321, 6.965e-06, 0.001086),
    (370, 0.0004149, 1.239e-05, 0.001946),
    (375, 0.0007416, 2.202e-05, 0.003486),
    (380, 0.001368, 3.9e-05, 0.00645),
    (385, 0.002236, 6.4e-05, 0.01055),
    (390, 0.004243, 0.00012, 0.02005),
    (395, 0.00765, 0.000217, 0.03621),
    (400, 0.01431, 0.000396, 0.06785),
    (405, 0.02319, 0.00064, 0.1102),
    (410, 0.04351, 0.00121, 0.2074),
    (415, 0.07763, 0.00218, 0.3713),
    (420, 0.13438, 0.004, 0.6456),
    (425, 0.21477, 0.0073, 1.03905),
    (430, 0.2839, 0.0116, 1.3856),
    (435, 0.3285, 0.01684, 1.62296),
    (440, 0.34828, 0.023, 1.74706),
    (445, 0.34806, 0.0298, 1.7826),
    (450, 0.3362, 0.038, 1.77211),
    (455, 0.3187, 0.048, 1.7441),
    (460, 0.2908, 0.06, 1.6692),
    (465, 0.2511, 0.0739, 1.5281),
    (470, 0.19536, 0.09098, 1.28764),
    (475, 0.1421, 0.1126, 1.0419),
    (480, 0.09564, 0.13902, 0.81295),
    (485, 0.05795, 0.1693, 0.6162),
    (490, 0.03201, 0.20802, 0.46518),
    (495, 0.0147, 0.2586, 0.3533),
    (500, 0.0049, 0.323, 0.272),
    (505, 0.0024, 0.4073, 0.2123),
    (510, 0.0093, 0.503, 0.1582),
    (515, 0.0291, 0.6082, 0.1117),
    (520, 0.06327, 0.71, 0.07825),
    (525, 0.1096, 0.7932, 0.05725),
    (530, 0.1655, 0.862, 0.04216),
    (535, 0.22575, 0.91485, 0.02984),
    (540, 0.2904, 0.954, 0.0203),
    (545, 0.3597, 0.9803, 0.0134),
    (550, 0.43345, 0.99495, 0.00875),
    (555, 0.51205, 1, 0.00575),
    (560, 0.5945, 0.995, 0.0039),
    (565, 0.6784, 0.9786, 0.00275),
    (570, 0.7621, 0.952, 0.0021),
    (575, 0.8425, 0.9154, 0.0018),
    (580, 0.9163, 0.87, 0.00165),
    (585, 0.9786, 0.8163, 0.0014),
    (590, 1.0263, 0.757, 0.0011),
    (595, 1.0567, 0.6949, 0.001),
    (600, 1.0622, 0.631, 0.0008),
    (605, 1.0456, 0.5668, 0.0006),
    (610, 1.0026, 0.503, 0.00034),
    (615, 0.9384, 0.4412, 0.00024),
    (620, 0.85445, 0.381, 0.00019),
    (625, 0.7514, 0.321, 0.0001),
    (630, 0.6424, 0.265, 5e-05),
    (635, 0.5419, 0.217, 3e-05),
    (640, 0.4479, 0.175, 2e-05),
    (645, 0.3608, 0.1382, 1e-05),
    (650, 0.2835, 0.107, 0),
    (655, 0.2187, 0.0816, 0),
    (660, 0.1649, 0.061, 0),
    (665, 0.1212, 0.04458, 0),
    (670, 0.0874, 0.032, 0),
    (675, 0.0636, 0.0232, 0),
    (680, 0.04677, 0.017, 0),
    (685, 0.0329, 0.01192, 0),
    (690, 0.0227, 0.00821, 0),
    (695, 0.01584, 0.005723, 0),
    (700, 0.0113592, 0.004102, 0),
    (705, 0.00811092, 0.002929, 0),
    (710, 0.00579035, 0.002091, 0),
    (715, 0.00410946, 0.001484, 0),
    (720, 0.00289933, 0.001047, 0),
    (725, 0.00204919, 0.00074, 0),
    (730, 0.00143997, 0.00052, 0),
    (735, 0.000999949, 0.0003611, 0),
    (740, 0.000690079, 0.0002492, 0),
    (745, 0.000476021, 0.0001719, 0),
    (750, 0.000332301, 0.00012, 0),
    (755, 0.000234826, 8.48e-05, 0),
    (760, 0.000166151, 6e-05, 0),
    (765, 0.000117413, 4.24e-05, 0),
    (770, 8.30753e-05, 3e-05, 0),
    (775, 5.87065e-05, 2.12e-05, 0),
    (780, 4.15099e-05, 1.499e-05, 0),
    (785, 2.93533e-05, 1.06e-05, 0),
    (790, 2.06738e-05, 7.4657e-06, 0),
    (795, 1.45598e-05, 5.2578e-06, 0),
    (800, 1.0254e-05, 3.7029e-06, 0),
    (805, 7.22146e-06, 2.6078e-06, 0),
    (810, 5.08587e-06, 1.8366e-06, 0),
    (815, 3.58165e-06, 1.2934e-06, 0),
    (820, 2.52253e-06, 9.1093e-07, 0),
    (825, 1.77651e-06, 6.4153e-07, 0),
    (830, 1.25114e-06, 4.5181e-07, 0),
]

T_MIN, T_MAX, ENTRIES = 1000.0, 50000.0, 256
WHITE_T = 5800.0
C2 = 1.438776877e-2  # second radiation constant, m K

# Bradford cone response matrix and its inverse.
BRADFORD = [[0.8951, 0.2664, -0.1614], [-0.7502, 1.7135, 0.0367], [0.0389, -0.0685, 1.0296]]
BRADFORD_INV = [[0.9869929, -0.1470543, 0.1599627], [0.4323053, 0.5183603, 0.0492912], [-0.0085287, 0.0400428, 0.9684867]]
D65 = (0.95047, 1.0, 1.08883)
XYZ_TO_SRGB = [[3.2404542, -1.5371385, -0.4985314], [-0.9692660, 1.8760108, 0.0415560], [0.0556434, -0.2040259, 1.0572252]]


def mul(m, v):
    return tuple(m[r][0] * v[0] + m[r][1] * v[1] + m[r][2] * v[2] for r in range(3))


def wyman_cmf(nm):
    """Wyman, Sloan & Shirley 2013, multi-lobe piecewise Gaussian fit of the CIE 1931 2-degree CMFs."""
    def g(x, mu, s1, s2):
        t = (x - mu) / (s1 if x < mu else s2)
        return math.exp(-0.5 * t * t)
    x = 1.056 * g(nm, 599.8, 37.9, 31.0) + 0.362 * g(nm, 442.0, 16.0, 26.7) - 0.065 * g(nm, 501.1, 20.4, 26.2)
    y = 0.821 * g(nm, 568.8, 46.9, 40.5) + 0.286 * g(nm, 530.9, 16.3, 31.1)
    z = 1.217 * g(nm, 437.0, 11.8, 36.0) + 0.681 * g(nm, 459.0, 26.0, 13.8)
    return x, y, z


def load_cmfs(args):
    if args.wyman:
        return [(nm,) + wyman_cmf(nm) for nm in range(360, 831)]
    if args.cie:
        out = []
        with open(args.cie) as f:
            for line in f:
                p = line.strip().split(",")
                if len(p) >= 4:
                    out.append((float(p[0]), float(p[1]), float(p[2]), float(p[3])))
        return out
    return CIE_1931_2DEG_5NM


def planck(nm, t):
    lam = nm * 1e-9
    return 1.0 / (lam ** 5 * math.expm1(C2 / (lam * t)))


def xyz_of(t, cmfs):
    x = y = z = 0.0
    for nm, xb, yb, zb in cmfs:  # uniform spacing, so the step cancels in the normalisation
        b = planck(nm, t)
        x += b * xb
        y += b * yb
        z += b * zb
    return x / y, 1.0, z / y


def adaptation(white):
    src = mul(BRADFORD, white)
    dst = mul(BRADFORD, D65)
    scale = [[dst[i] / src[i] if i == j else 0.0 for j in range(3)] for i in range(3)]
    def m3(a, b):
        return [[sum(a[i][k] * b[k][j] for k in range(3)) for j in range(3)] for i in range(3)]
    return m3(BRADFORD_INV, m3(scale, BRADFORD))


def encode(c):
    return 12.92 * c if c <= 0.0031308 else 1.055 * c ** (1 / 2.4) - 0.055


def colour(t, cmfs, adapt):
    lin = mul(XYZ_TO_SRGB, mul(adapt, xyz_of(t, cmfs)))
    lin = [max(0.0, c) for c in lin]
    m = max(lin)
    return tuple(encode(c / m) for c in lin)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--cie", help="CIE 1931 2-degree CMF csv (wavelength,x,y,z), e.g. CVRL ciexyz31_1.csv")
    ap.add_argument("--wyman", action="store_true", help="use the Wyman-Sloan-Shirley 2013 analytic fit")
    ap.add_argument("--check", action="store_true", help="print sample colours instead of writing the table")
    args = ap.parse_args()
    cmfs = load_cmfs(args)
    adapt = adaptation(xyz_of(WHITE_T, cmfs))

    temps = [T_MIN * (T_MAX / T_MIN) ** (i / (ENTRIES - 1)) for i in range(ENTRIES)]
    table = [colour(t, cmfs, adapt) for t in temps]

    if args.check:
        for t in (1000, 2000, 3000, 4000, 5000, 5772, 5800, 6500, 10000, 20000, 50000):
            r, g, b = colour(t, cmfs, adapt)
            print("%6d K  %.4f %.4f %.4f  #%02X%02X%02X" % (t, r, g, b, round(r * 255), round(g * 255), round(b * 255)))
        return

    source = "Wyman-Sloan-Shirley 2013 fit" if args.wyman else ("CIE 1931 2-degree, " + ("1 nm" if args.cie else "5 nm"))
    lines = [
        "// <auto-generated>",
        "// Generated by tools/gen_star_colors.py. Do not edit by hand.",
        "// Blackbody colour, Planck x " + source + " CMFs, white point 5800 K (Bradford to D65), sRGB-encoded,",
        "// largest channel 1. Entry i is T = 1000 K * 50^(i/255); three floats (R, G, B) per entry.",
        "// </auto-generated>",
        "namespace ProceduralGalaxies.Core.MapData",
        "{",
        "    public static partial class StarColor",
        "    {",
        "        internal const int TableEntries = %d;" % ENTRIES,
        "        internal const double TableMinK = %.1f;" % T_MIN,
        "        internal const double TableMaxK = %.1f;" % T_MAX,
        "",
        "        internal static readonly float[] TableRgb =",
        "        {",
    ]
    for i, (t, (r, g, b)) in enumerate(zip(temps, table)):
        lines.append("            %.5ff, %.5ff, %.5ff, // %d: %.0f K" % (r, g, b, i, t))
    lines += ["        };", "    }", "}", ""]
    out = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "src", "ProceduralGalaxies.Core", "MapData", "StarColorTable.g.cs")
    with open(out, "w", newline="\n") as f:
        f.write("\n".join(lines))
    print("wrote", os.path.normpath(out))


if __name__ == "__main__":
    main()
