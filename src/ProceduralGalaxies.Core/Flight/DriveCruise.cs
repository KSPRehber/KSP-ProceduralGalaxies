using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ProceduralGalaxies.Core.Flight
{
    /// <summary>
    /// A warp engine's locked cruise, kept across a save (flying plan step 5, "saving while engaged"). Blueshift adds its
    /// cruise velocity to the ship's orbit while time warp runs and takes it off again at 1×, but does not save that it did:
    /// a save made mid-cruise loads as a ship with the cruise velocity in its orbit and nothing to take it off. The mod saves
    /// the cruise and the ship's own velocity here and, on load, gives the ship its own velocity back (or, about another
    /// body, takes the cruise off). Vectors are in KSP's fixed frame (the planetarium's world side), not the orbit's local
    /// one, which turns with the planetarium's inverse rotation and is not the same after a load. Pure.
    /// </summary>
    public sealed class DriveCruise
    {
        public DriveCruise(string vesselId, uint partFlightId, double x, double y, double z, double speedC)
            : this(vesselId, partFlightId, x, y, z, speedC, double.NaN, double.NaN, double.NaN, null)
        {
        }

        public DriveCruise(string vesselId, uint partFlightId, double x, double y, double z, double speedC,
            double ownX, double ownY, double ownZ, string? body)
        {
            VesselId = vesselId ?? throw new ArgumentNullException(nameof(vesselId));
            PartFlightId = partFlightId;
            X = x;
            Y = y;
            Z = z;
            SpeedC = speedC;
            OwnX = ownX;
            OwnY = ownY;
            OwnZ = ownZ;
            Body = string.IsNullOrEmpty(body) ? null : body;
        }

        /// <summary>The vessel's id ("N" format, as flight records keep it).</summary>
        public string VesselId { get; }

        /// <summary>The engine part's flight id (stable across saves).</summary>
        public uint PartFlightId { get; }

        /// <summary>The cruise velocity added to the orbit, in KSP's fixed frame (m/s).</summary>
        public double X { get; }

        public double Y { get; }

        public double Z { get; }

        /// <summary>The cruise speed in c, for the log.</summary>
        public double SpeedC { get; }

        public double Magnitude => Math.Sqrt(X * X + Y * Y + Z * Z);

        /// <summary>The ship's own velocity at the save (the orbit's less the cruise), fixed frame, m/s; NaN when not saved.</summary>
        public double OwnX { get; }

        public double OwnY { get; }

        public double OwnZ { get; }

        /// <summary>The body the ship orbited at the save (its own velocity is relative to it); null when not saved.</summary>
        public string? Body { get; }

        /// <summary>The own velocity and its body were saved and are finite.</summary>
        public bool HasOwn => Body != null && Finite(OwnX) && Finite(OwnY) && Finite(OwnZ);

        public List<KeyValuePair<string, string>> ToValues() => new List<KeyValuePair<string, string>>
        {
            new KeyValuePair<string, string>("vessel", VesselId),
            new KeyValuePair<string, string>("part", PartFlightId.ToString(CultureInfo.InvariantCulture)),
            new KeyValuePair<string, string>("vel", Exact(X) + "," + Exact(Y) + "," + Exact(Z)),
            new KeyValuePair<string, string>("speedC", Exact(SpeedC)),
        }.Concat(HasOwn
            ? new[]
            {
                new KeyValuePair<string, string>("own", Exact(OwnX) + "," + Exact(OwnY) + "," + Exact(OwnZ)),
                new KeyValuePair<string, string>("body", Body!),
            }
            : new KeyValuePair<string, string>[0]).ToList();

        /// <summary>Reads <see cref="ToValues"/> back; false when a value is missing or not finite.</summary>
        public static bool TryRead(IEnumerable<KeyValuePair<string, string>> values, out DriveCruise? cruise)
        {
            cruise = null;
            string? vessel = null, part = null, vel = null, speed = null, own = null, body = null;
            foreach (KeyValuePair<string, string> kv in values)
            {
                switch (kv.Key)
                {
                    case "vessel": vessel = kv.Value; break;
                    case "part": part = kv.Value; break;
                    case "vel": vel = kv.Value; break;
                    case "speedC": speed = kv.Value; break;
                    case "own": own = kv.Value; break;
                    case "body": body = kv.Value; break;
                }
            }
            if (string.IsNullOrEmpty(vessel) || part == null || vel == null) return false;
            if (!uint.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out uint flightId)) return false;
            if (!Vector(vel, out double x, out double y, out double z)) return false;
            double s = speed != null && Parse(speed, out double sp) ? sp : double.NaN;
            // The own velocity is optional: without it (or unreadable) the cruise is taken off instead.
            double ox = double.NaN, oy = double.NaN, oz = double.NaN;
            if (own == null || !Vector(own, out ox, out oy, out oz)) body = null;
            cruise = new DriveCruise(vessel!, flightId, x, y, z, s, ox, oy, oz, body);
            return true;
        }

        private static bool Vector(string text, out double x, out double y, out double z)
        {
            x = y = z = double.NaN;
            string[] p = text.Split(',');
            return p.Length == 3 && Parse(p[0], out x) && Parse(p[1], out y) && Parse(p[2], out z);
        }

        private static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        private static bool Parse(string s, out double v) =>
            double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !double.IsNaN(v) && !double.IsInfinity(v);

        // "G17" round-trips on both .NET Framework (KSP's Mono profile) and .NET Core.
        private static string Exact(double v) => v.ToString("G17", CultureInfo.InvariantCulture);
    }
}
