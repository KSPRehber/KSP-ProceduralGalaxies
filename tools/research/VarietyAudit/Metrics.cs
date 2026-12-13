// Variety audit: the per-body labels the scorecard and the report share: the audit's seven archetypes, its consistency
// flags (the 2026-12-09 thresholds; Core.Surface.Rules.AuditFlags holds the same flags as data with the F1-F30 rules that
// remove them, and RuleCheckTests checks both give the scorecard's flagged shares), colour cells and buckets.
using System;
using ProceduralGalaxies.Core.Surface.Variety;

internal static class Metrics
{
    /// <summary>Surface temperature as the mapper gives it: KSP sea-level temperature with air, T_eq without.</summary>
    public static double Ts(Body b) => b.HasAtm ? b.AtmTempK : b.TeqK;

    private static double Chroma(Body b) => Math.Sqrt(b.OrbitA * b.OrbitA + b.OrbitB * b.OrbitB);

    /// <summary>The audit's seven archetypes in order; a body takes the first that matches.</summary>
    public static readonly (string Name, Func<Body, bool> Is)[] Archetypes =
    {
        ("haze ball", b => b.Cloud == "Haze"),
        ("pale deck", b => b.Cloud == "Deck"),
        ("grey cratered airless ball", b => !b.HasAtm && Chroma(b) < 8 && b.CraterPresence >= 0.15 && !b.Glows && b.OrbitL < 75),
        ("white icy cratered ball", b => !b.HasAtm && b.OrbitL >= 75),
        ("rust-orange world", b => (b.Style == "IronRed" || (b.Kind == "Rocky" && b.Style == "Classic" && b.MidR - b.MidB > 0.15)) && b.Cloud != "Haze" && b.Cloud != "Deck"),
        ("yellow sulfur world", b => b.Style == "Sulfur" && b.Cloud != "Haze" && b.Cloud != "Deck"),
        ("visible ocean", b => b.HasOcean && b.Cloud != "Deck" && b.Cloud != "Haze"),
    };

    /// <summary>The first archetype a body matches, or "other".</summary>
    public static string Archetype(Body b)
    {
        foreach (var (name, isA) in Archetypes)
            if (isA(b)) return name;
        return "other";
    }

    public static bool GreyBall(Body b) => Archetypes[2].Is(b);
    public static bool Hidden(Body b) => b.Cloud == "Haze" || b.Cloud == "Deck";
    public static bool VisibleLiquid(Body b) => b.HasOcean && !Hidden(b);

    private static bool Family(Body b, string f) => b.GLow == f || b.GMid == f || b.GHigh == f;

    /// <summary>The audit's union of consistency flags (scripts/flags.py, 15.5 % at version 4).</summary>
    public static bool Flagged(Body b) =>
        FlaggedStrict(b) ||
        (b.HasOcean && Hidden(b)) ||
        (b.HasAtm && Ts(b) >= 250 && Ts(b) <= 330 && b.PressureKPa >= 10 && b.PressureKPa < 300 && b.Cloud != "Wet") ||
        (b.Dunes > 0 && b.PressureKPa < 1);

    /// <summary>The strict flags: frost above 63 K, decks below 200 K, caps above 300 K, cold glowing moons, oceans out of range.</summary>
    public static bool FlaggedStrict(Body b) =>
        (Family(b, "NitrogenFrost") && Ts(b) > 63) ||
        (b.Cloud == "Deck" && Ts(b) < 200) ||
        (b.HasCaps && Ts(b) > 300) ||
        (b.Glows && b.Role == "moon" && !b.HasAtm && b.TeqK < 100) ||
        (b.HasOcean && (Ts(b) < 273 || Ts(b) > 373));

    /// <summary>The 5 × 5 × 5 CIELAB cell of the colour seen from orbit (the audit's 370 cells).</summary>
    public static string OrbitLabCell(Body b) =>
        ((int)Math.Floor(b.OrbitL / 5)) + ":" + ((int)Math.Floor(b.OrbitA / 5)) + ":" + ((int)Math.Floor(b.OrbitB / 5));

    /// <summary>The OKLab cell of the descriptor's orbit colour (ΔL 0.05, Δa = Δb 0.02), or null without a descriptor.</summary>
    public static string? OrbitOkCell(Body b)
    {
        SurfaceDescriptor? d = b.Descriptor;
        if (d == null) return null;
        return ((int)Math.Floor(d.OrbitMean[0] / 0.05)) + ":" + ((int)Math.Floor(d.OrbitMean[1] / 0.02)) + ":" + ((int)Math.Floor(d.OrbitMean[2] / 0.02));
    }
}
