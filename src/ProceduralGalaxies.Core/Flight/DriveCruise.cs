using System;
using System.Collections.Generic;
using System.Globalization;

namespace ProceduralGalaxies.Core.Flight
{
    /// <summary>
    /// A warp engine's locked cruise, kept across a save (flying plan step 5, "saving while engaged"). Blueshift adds its
    /// cruise velocity to the ship's orbit while time warp runs and takes it off again at 1×, but does not save that it did:
    /// a save made mid-cruise loads as a ship with the cruise velocity in its orbit and nothing to take it off. The mod saves
    /// the velocity here and gives it back to the engine on load, so the engine takes it off as it would have. Pure.
    /// </summary>
    public sealed class DriveCruise
    {
        public DriveCruise(string vesselId, uint partFlightId, double x, double y, double z, double speedC)
        {
            VesselId = vesselId ?? throw new ArgumentNullException(nameof(vesselId));
            PartFlightId = partFlightId;
            X = x;
            Y = y;
            Z = z;
            SpeedC = speedC;
        }

        /// <summary>The vessel's id ("N" format, as flight records keep it).</summary>
        public string VesselId { get; }

        /// <summary>The engine part's flight id (stable across saves).</summary>
        public uint PartFlightId { get; }

        /// <summary>The cruise velocity added to the orbit, in the orbit's own frame (m/s).</summary>
        public double X { get; }

        public double Y { get; }

        public double Z { get; }

        /// <summary>The cruise speed in c, for the log.</summary>
        public double SpeedC { get; }

        public double Magnitude => Math.Sqrt(X * X + Y * Y + Z * Z);

        public List<KeyValuePair<string, string>> ToValues() => new List<KeyValuePair<string, string>>
        {
            new KeyValuePair<string, string>("vessel", VesselId),
            new KeyValuePair<string, string>("part", PartFlightId.ToString(CultureInfo.InvariantCulture)),
            new KeyValuePair<string, string>("vel", Exact(X) + "," + Exact(Y) + "," + Exact(Z)),
            new KeyValuePair<string, string>("speedC", Exact(SpeedC)),
        };

        /// <summary>Reads <see cref="ToValues"/> back; false when a value is missing or not finite.</summary>
        public static bool TryRead(IEnumerable<KeyValuePair<string, string>> values, out DriveCruise? cruise)
        {
            cruise = null;
            string? vessel = null, part = null, vel = null, speed = null;
            foreach (KeyValuePair<string, string> kv in values)
            {
                switch (kv.Key)
                {
                    case "vessel": vessel = kv.Value; break;
                    case "part": part = kv.Value; break;
                    case "vel": vel = kv.Value; break;
                    case "speedC": speed = kv.Value; break;
                }
            }
            if (string.IsNullOrEmpty(vessel) || part == null || vel == null) return false;
            if (!uint.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out uint flightId)) return false;
            string[] p = vel.Split(',');
            if (p.Length != 3) return false;
            if (!Parse(p[0], out double x) || !Parse(p[1], out double y) || !Parse(p[2], out double z)) return false;
            double s = speed != null && Parse(speed, out double sp) ? sp : double.NaN;
            cruise = new DriveCruise(vessel!, flightId, x, y, z, s);
            return true;
        }

        private static bool Parse(string s, out double v) =>
            double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !double.IsNaN(v) && !double.IsInfinity(v);

        // "G17" round-trips on both .NET Framework (KSP's Mono profile) and .NET Core.
        private static string Exact(double v) => v.ToString("G17", CultureInfo.InvariantCulture);
    }
}
