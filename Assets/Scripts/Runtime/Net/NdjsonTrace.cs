using System;
using System.Globalization;
using System.Text;

namespace Tarsiege.Networking
{
    /// <summary>
    /// Formats one newline-delimited-JSON trace record.
    ///
    /// A session trace is read by machines — a diff between a host's log and a client's,
    /// a CI job asserting an event arrived — so the format is fixed rather than pretty:
    /// <c>t</c> first, <c>ev</c> second, then the supplied fields in the order given.
    /// Two runs that see the same events produce byte-identical lines, which is the whole
    /// point; a log you cannot diff tells you a run differed but not where.
    ///
    /// Everything is written in the invariant culture. A tester running under de-DE would
    /// otherwise emit <c>"t":1,5</c>, which is not a number followed by a value — it is a
    /// malformed record that only fails on their machine.
    ///
    /// This produces a string and nothing else: no file handles, no UnityEngine, no clock.
    /// The caller owns the timebase (hence <c>monotonicSeconds</c> as a parameter) and the
    /// destination, so this stays testable and safe to call off the main thread.
    /// </summary>
    public static class NdjsonTrace
    {
        /// <summary>Property name carrying the timestamp. Always first.</summary>
        public const string TimeKey = "t";

        /// <summary>Property name carrying the event name. Always second.</summary>
        public const string EventKey = "ev";

        /// <summary>
        /// Builds a single trace record with no trailing newline — the caller joins records,
        /// because whoever owns the stream owns its line endings.
        /// </summary>
        /// <param name="monotonicSeconds">
        /// Seconds from a monotonic source. Must be finite; a NaN timestamp would serialise
        /// to a token no JSON reader accepts and poison the whole file.
        /// </param>
        /// <param name="eventName">Non-empty event name, written as <c>ev</c>.</param>
        /// <param name="fields">
        /// Extra properties in output order. Values may be null, string, char, bool, any
        /// integer primitive, float, double or decimal.
        /// </param>
        /// <exception cref="ArgumentException">
        /// The event name or any key is null or empty, a float/double is not finite, or a
        /// value's type has no unambiguous JSON spelling. Bad input fails loudly here rather
        /// than writing a line that a reader will reject hours later, and every message names
        /// the offending key.
        /// </exception>
        public static string Line(double monotonicSeconds, string eventName, params (string Key, object Value)[] fields)
        {
            if (string.IsNullOrEmpty(eventName))
                throw new ArgumentException("eventName must be a non-empty string.", nameof(eventName));

            if (double.IsNaN(monotonicSeconds) || double.IsInfinity(monotonicSeconds))
                throw new ArgumentException(
                    "Field '" + TimeKey + "' must be a finite number but was " + Describe(monotonicSeconds) + ".",
                    nameof(monotonicSeconds));

            var sb = new StringBuilder(64);

            sb.Append('{');
            AppendString(sb, TimeKey);
            sb.Append(':').Append(monotonicSeconds.ToString("R", CultureInfo.InvariantCulture));

            sb.Append(',');
            AppendString(sb, EventKey);
            sb.Append(':');
            AppendString(sb, eventName);

            if (fields != null)
            {
                for (int i = 0; i < fields.Length; i++)
                {
                    string key = fields[i].Key;
                    if (string.IsNullOrEmpty(key))
                        throw new ArgumentException(
                            "fields[" + i.ToString(CultureInfo.InvariantCulture) + "] has a null or empty key.",
                            nameof(fields));

                    sb.Append(',');
                    AppendString(sb, key);
                    sb.Append(':');
                    AppendValue(sb, key, fields[i].Value);
                }
            }

            sb.Append('}');
            return sb.ToString();
        }

        static void AppendValue(StringBuilder sb, string key, object value)
        {
            switch (value)
            {
                case null:
                    sb.Append("null");
                    break;

                case string text:
                    AppendString(sb, text);
                    break;

                case bool flag:
                    // Not flag.ToString(): that yields "True", which JSON does not define.
                    sb.Append(flag ? "true" : "false");
                    break;

                case char c:
                    // A char is a character, not a code point to be printed as a number.
                    AppendString(sb, c.ToString());
                    break;

                case sbyte v:
                    sb.Append(v.ToString(CultureInfo.InvariantCulture));
                    break;

                case byte v:
                    sb.Append(v.ToString(CultureInfo.InvariantCulture));
                    break;

                case short v:
                    sb.Append(v.ToString(CultureInfo.InvariantCulture));
                    break;

                case ushort v:
                    sb.Append(v.ToString(CultureInfo.InvariantCulture));
                    break;

                case int v:
                    sb.Append(v.ToString(CultureInfo.InvariantCulture));
                    break;

                case uint v:
                    sb.Append(v.ToString(CultureInfo.InvariantCulture));
                    break;

                case long v:
                    sb.Append(v.ToString(CultureInfo.InvariantCulture));
                    break;

                case ulong v:
                    sb.Append(v.ToString(CultureInfo.InvariantCulture));
                    break;

                case float v:
                    if (float.IsNaN(v) || float.IsInfinity(v)) throw NonFinite(key, Describe(v));
                    // "R" round-trips; the default on some runtimes is G15 and quietly
                    // loses the last digits of a value someone will later want to diff.
                    sb.Append(v.ToString("R", CultureInfo.InvariantCulture));
                    break;

                case double v:
                    if (double.IsNaN(v) || double.IsInfinity(v)) throw NonFinite(key, Describe(v));
                    sb.Append(v.ToString("R", CultureInfo.InvariantCulture));
                    break;

                case decimal v:
                    sb.Append(v.ToString(CultureInfo.InvariantCulture));
                    break;

                default:
                    // Enums, DateTime, Vector3, arbitrary objects: each has several plausible
                    // spellings and picking one silently would bake an accident into the log
                    // format. The caller converts, so the choice stays visible in their code.
                    throw new ArgumentException(
                        "Field '" + key + "' has unsupported value type '" + value.GetType().FullName +
                        "'. Convert it to a string, bool, integer, float, double or decimal first.",
                        nameof(value));
            }
        }

        /// <summary>
        /// Writes a JSON string literal, escaping every character JSON requires: the quote
        /// and backslash, the short forms for backspace/formfeed/newline/return/tab, and
        /// \u00xx for the remaining C0 controls. Non-ASCII is emitted as-is — NDJSON is
        /// UTF-8 and escaping it would only make the trace harder to read.
        ///
        /// This is also the injection boundary. Event names and field values come from
        /// gameplay, so a value containing a quote and a brace must not be able to end the
        /// object early and forge a second record.
        /// </summary>
        static void AppendString(StringBuilder sb, string value)
        {
            sb.Append('"');

            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < ' ')
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else
                            sb.Append(c);
                        break;
                }
            }

            sb.Append('"');
        }

        static ArgumentException NonFinite(string key, string description) => new ArgumentException(
            "Field '" + key + "' must be a finite number but was " + description + ".", "fields");

        static string Describe(double value) =>
            double.IsNaN(value) ? "NaN" :
            double.IsPositiveInfinity(value) ? "Infinity" :
            "-Infinity";

        static string Describe(float value) =>
            float.IsNaN(value) ? "NaN" :
            float.IsPositiveInfinity(value) ? "Infinity" :
            "-Infinity";
    }
}
