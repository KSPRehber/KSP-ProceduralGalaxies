using System;
using System.Globalization;
using System.Threading;

namespace ProceduralGalaxies.Core.Browse
{
    /// <summary>How a live value is quantised and written. Each format matches a <see cref="BrowseFormat"/> method.</summary>
    public enum LiveFormat
    {
        /// <summary><see cref="BrowseFormat.LightYears"/>: 0.001 / 0.01 / 1 ly steps by magnitude.</summary>
        LightYears,
        /// <summary><see cref="BrowseFormat.KilometresPerSecond"/>: 0.1 km/s steps under 1 000, then 1 km/s.</summary>
        KilometresPerSecond,
        /// <summary><see cref="BrowseFormat.RangeRate"/>: signed km/s with "receding" / "closing".</summary>
        RangeRate,
        /// <summary><see cref="BrowseFormat.SystemDistance"/>: 100 m / 1 km / 100 km steps (km / Mm / Gm).</summary>
        SystemDistance,
        /// <summary><see cref="BrowseFormat.MetresPerSecond"/>: 0.1 m/s steps.</summary>
        MetresPerSecond,
        /// <summary>Degrees with 2 decimals.</summary>
        Degrees2,
        /// <summary>Degrees with 4 decimals (anomalies).</summary>
        Degrees4,
        /// <summary>Degrees with 6 decimals (galactic longitude, which moves very slowly).</summary>
        Degrees6,
        /// <summary><see cref="BrowseFormat.KspDuration"/>, quantised to the smallest unit shown.</summary>
        KspDuration,
        /// <summary><see cref="BrowseFormat.KspDate"/>, whole seconds.</summary>
        KspDate,
    }

    /// <summary>
    /// Quantises live values to the resolution their text shows (ui-design §5.3). The text is a pure function of the key,
    /// so "key unchanged" means "text unchanged". Pure and thread-safe.
    /// </summary>
    public static class LiveQuantizer
    {
        private const long KeyNaN = long.MinValue;
        private const long KeyPosInf = long.MinValue + 1;
        private const long KeyNegInf = long.MinValue + 2;
        private const double MaxUnits = 1e15; // keeps (units * 4 + band) inside a long

        /// <summary>The quantised key of <paramref name="value"/> in <paramref name="format"/>.</summary>
        public static long Key(LiveFormat format, double value)
        {
            if (double.IsNaN(value)) return KeyNaN;
            if (double.IsPositiveInfinity(value)) return KeyPosInf;
            if (double.IsNegativeInfinity(value)) return KeyNegInf;
            double a = Math.Abs(value);
            switch (format)
            {
                case LiveFormat.LightYears:
                    return a < 10 ? Pack(value * 1000, 0) : a < 1000 ? Pack(value * 100, 1) : Pack(value, 2);
                case LiveFormat.KilometresPerSecond:
                case LiveFormat.RangeRate:
                    return a < 1000 ? Pack(value * 10, 0) : Pack(value, 1);
                case LiveFormat.SystemDistance:
                    return a < 1e6 ? Pack(value / 100, 0) : a < 1e9 ? Pack(value / 1e3, 1) : Pack(value / 1e5, 2);
                case LiveFormat.MetresPerSecond:
                    return Pack(value * 10, 0);
                case LiveFormat.Degrees2:
                    return Pack(value * 100, 0);
                case LiveFormat.Degrees4:
                    return Pack(value * 1e4, 0);
                case LiveFormat.Degrees6:
                    return Pack(value * 1e6, 0);
                case LiveFormat.KspDuration:
                {
                    double s = Math.Round(a, MidpointRounding.AwayFromZero);
                    double sign = value < 0 && s > 0 ? -1 : 1;
                    if (s >= BrowseFormat.KspYearSeconds) return PackFloor(sign, s / 3600, 2);
                    if (s >= 3600) return PackFloor(sign, s / 60, 1);
                    return PackFloor(sign, s, 0);
                }
                case LiveFormat.KspDate:
                    return PackFloor(1, Math.Max(0, value), 0);
                default:
                    throw new ArgumentOutOfRangeException(nameof(format));
            }
        }

        /// <summary>The text for a key produced by <see cref="Key"/> with the same format.</summary>
        public static string Text(LiveFormat format, long key)
        {
            if (key == KeyNaN || key == KeyPosInf || key == KeyNegInf) return BrowseFormat.NotAvailable;
            long units = key >> 2;
            int band = (int)(key & 3);
            switch (format)
            {
                case LiveFormat.LightYears:
                    return band == 0 ? BrowseFormat.Number(units / 1000.0, 3) + " ly"
                        : band == 1 ? BrowseFormat.Number(units / 100.0, 2) + " ly"
                        : BrowseFormat.Number(units, 0) + " ly";
                case LiveFormat.KilometresPerSecond:
                    return band == 0 ? BrowseFormat.Number(units / 10.0, 1) + " km/s" : BrowseFormat.Number(units, 0) + " km/s";
                case LiveFormat.RangeRate:
                {
                    string mag = band == 0 ? BrowseFormat.Number(Math.Abs(units) / 10.0, 1) + " km/s" : BrowseFormat.Number(Math.Abs(units), 0) + " km/s";
                    return units == 0 ? mag : (units > 0 ? "receding " : "closing ") + mag;
                }
                case LiveFormat.SystemDistance:
                    return band == 0 ? BrowseFormat.Number(units / 10.0, 1) + " km"
                        : band == 1 ? BrowseFormat.Number(units / 1000.0, 3) + " Mm"
                        : BrowseFormat.Number(units / 1e4, 4) + " Gm";
                case LiveFormat.MetresPerSecond:
                    return BrowseFormat.Number(units / 10.0, 1) + " m/s";
                case LiveFormat.Degrees2:
                    return BrowseFormat.Degrees(units / 100.0, 2);
                case LiveFormat.Degrees4:
                    return BrowseFormat.Degrees(units / 1e4, 4);
                case LiveFormat.Degrees6:
                    return BrowseFormat.Degrees(units / 1e6, 6);
                case LiveFormat.KspDuration:
                {
                    long unitSeconds = band == 2 ? 3600 : band == 1 ? 60 : 1;
                    return (units < 0 ? "-" : "") + BrowseFormat.DurationParts(Math.Abs(units) * unitSeconds);
                }
                case LiveFormat.KspDate:
                    return BrowseFormat.DateParts(units);
                default:
                    throw new ArgumentOutOfRangeException(nameof(format));
            }
        }

        /// <summary>Formats a value through its key (exactly what a <see cref="LiveCell"/> would show).</summary>
        public static string Format(LiveFormat format, double value) => Text(format, Key(format, value));

        private static long Pack(double scaled, int band)
        {
            double r = Math.Round(scaled, MidpointRounding.AwayFromZero);
            if (r > MaxUnits) r = MaxUnits;
            if (r < -MaxUnits) r = -MaxUnits;
            return (long)r * 4 + band;
        }

        private static long PackFloor(double sign, double units, int band)
        {
            double f = Math.Min(Math.Floor(units), MaxUnits);
            return (long)(sign * f) * 4 + band;
        }
    }

    /// <summary>
    /// One live text cell of a pooled row or a detail field: caches the last quantised value and reports whether the label
    /// must be rewritten (change-only writes, ui-design §5.3). Formatting happens only on a change, so the quiet case costs
    /// one quantisation and allocates nothing. Not thread-safe: one cell belongs to one label on the main thread.
    /// </summary>
    public sealed class LiveCell
    {
        private long _key;
        private bool _has;
        private string _text = "";

        /// <param name="format">How values are quantised and written.</param>
        /// <param name="prefix">Fixed text written before the value, e.g. "ν " for a true-anomaly column.</param>
        public LiveCell(LiveFormat format, string? prefix = null)
        {
            Format = format;
            Prefix = prefix ?? "";
        }

        public LiveFormat Format { get; }
        public string Prefix { get; }

        /// <summary>The text for the last value passed to <see cref="Update"/> (empty before the first update).</summary>
        public string Text => _text;

        /// <summary>Quantises <paramref name="value"/>; returns true (and refreshes <see cref="Text"/>) only when the label must change.</summary>
        public bool Update(double value)
        {
            long key = LiveQuantizer.Key(Format, value);
            if (_has && key == _key) return false;
            _key = key;
            _has = true;
            _text = Prefix.Length == 0 ? LiveQuantizer.Text(Format, key) : Prefix + LiveQuantizer.Text(Format, key);
            return true;
        }

        /// <summary>Forgets the cached value, so the next <see cref="Update"/> writes. Call when a pooled row is rebound.</summary>
        public void Invalidate()
        {
            _has = false;
        }
    }

    /// <summary>
    /// Counts live cells per tick for the debug footer ("Live 5 Hz · 3 of 32 visible values rewritten last tick").
    /// Main thread only.
    /// </summary>
    public sealed class LiveTickCounter
    {
        private int _rewritten;
        private int _cells;

        public int LastRewritten { get; private set; }
        public int LastCells { get; private set; }

        /// <summary>Records one cell; returns <paramref name="rewritten"/> so it can wrap <see cref="LiveCell.Update"/>.</summary>
        public bool Track(bool rewritten)
        {
            _cells++;
            if (rewritten) _rewritten++;
            return rewritten;
        }

        /// <summary>Publishes this tick's counts to <see cref="LastRewritten"/> / <see cref="LastCells"/> and resets.</summary>
        public void EndTick()
        {
            LastRewritten = _rewritten;
            LastCells = _cells;
            _rewritten = 0;
            _cells = 0;
        }

        public string FooterText(int hz) =>
            "Live " + hz.ToString(CultureInfo.InvariantCulture) + " Hz" + BrowseFormat.Dot + LastRewritten.ToString(CultureInfo.InvariantCulture) +
            " of " + LastCells.ToString(CultureInfo.InvariantCulture) + " visible values rewritten last tick";
    }

    /// <summary>
    /// Hands the newest worker result to the main thread and drops stale ones (ui-design §5.2 generation token).
    /// The main thread calls <see cref="Request"/> whenever inputs change and passes the token to the worker; the worker
    /// calls <see cref="Offer"/>; the panel's poll calls <see cref="TryTake"/>. Thread-safe.
    /// </summary>
    public sealed class LatestResult<T> where T : class
    {
        private long _current;
        private T? _pending;
        private long _pendingGeneration;
        private readonly object _gate = new object();

        /// <summary>The token of the newest request.</summary>
        public long Current => Interlocked.Read(ref _current);

        /// <summary>Starts a new request; results of older requests are dropped from now on.</summary>
        public long Request() => Interlocked.Increment(ref _current);

        /// <summary>Offers a result. Returns false (and drops it) when a newer request exists.</summary>
        public bool Offer(long generation, T result)
        {
            lock (_gate)
            {
                if (generation != Interlocked.Read(ref _current)) return false;
                _pending = result;
                _pendingGeneration = generation;
                return true;
            }
        }

        /// <summary>Takes the pending result once, if it is still current.</summary>
        public bool TryTake(out T? result)
        {
            lock (_gate)
            {
                result = null;
                if (_pending == null) return false;
                bool current = _pendingGeneration == Interlocked.Read(ref _current);
                if (current) result = _pending;
                _pending = null;
                return current;
            }
        }
    }
}
