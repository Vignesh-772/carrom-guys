// One drain's telemetry as the JSON array TelemetryBridge.apply reads: a
// whole frame's events, keys, breadcrumbs and reports cross JNI as one string
// in one call, instead of a call each. The shape is contract with
// TelemetryBridge.java:
//
//   {"op":"config","analytics":true,"crashes":true,"user":"…"|null}
//   {"op":"event","name":"…","params":{"k":"text","n":5,"x":1.5}}
//   {"op":"prop","name":"…","value":"…"|null}
//   {"op":"key","k":"…","v":"…"}
//   {"op":"log","m":"…"}
//   {"op":"nonfatal","type":"…","message":"…","frames":[["Type","Method","File"|null,12]],"keys":{"k":"v"}}
//
// Longs are written as integers and doubles always with a point or an
// exponent, so org.json reads each back as the type Firebase was meant to get.
//
// Pure managed code: a test reads the batch the bridge would get.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Carrom.Game
{
    public sealed class TelemetryBatch : ITelemetrySink
    {
        readonly StringBuilder _json = new StringBuilder(1024);
        int _ops;

        public int Count => _ops;

        /// <summary>The batch so far and a fresh start; null when there is nothing to send.</summary>
        public string Take()
        {
            if (_ops == 0) return null;
            string batch = "[" + _json + "]";
            _json.Clear();
            _ops = 0;
            return batch;
        }

        public void Configure(bool analytics, bool crashes, string userId)
        {
            Begin("config");
            _json.Append(",\"analytics\":").Append(analytics ? "true" : "false");
            _json.Append(",\"crashes\":").Append(crashes ? "true" : "false");
            _json.Append(",\"user\":");
            String(_json, userId);
            End();
        }

        public void Event(string name, IReadOnlyList<KeyValuePair<string, object>> parameters)
        {
            Begin("event");
            _json.Append(",\"name\":");
            String(_json, name);
            _json.Append(",\"params\":{");
            if (parameters != null)
                for (int i = 0; i < parameters.Count; i++)
                {
                    if (i > 0) _json.Append(',');
                    String(_json, parameters[i].Key);
                    _json.Append(':');
                    Value(_json, parameters[i].Value);
                }
            _json.Append('}');
            End();
        }

        public void UserProperty(string name, string value)
        {
            Begin("prop");
            _json.Append(",\"name\":");
            String(_json, name);
            _json.Append(",\"value\":");
            String(_json, value);
            End();
        }

        public void Key(string key, string value)
        {
            Begin("key");
            _json.Append(",\"k\":");
            String(_json, key);
            _json.Append(",\"v\":");
            String(_json, value ?? "");
            End();
        }

        public void Log(string line)
        {
            Begin("log");
            _json.Append(",\"m\":");
            String(_json, line ?? "");
            End();
        }

        public void NonFatal(NonFatalReport report)
        {
            if (report == null) return;
            if (_ops > 0) _json.Append(',');
            Write(_json, report);
            _ops++;
        }

        public void Flush()
        {
        }

        /// <summary>A one-report batch, for a send that cannot wait for the main thread.</summary>
        public static string Single(NonFatalReport report)
        {
            var sb = new StringBuilder(512).Append('[');
            Write(sb, report);
            return sb.Append(']').ToString();
        }

        static void Write(StringBuilder sb, NonFatalReport report)
        {
            sb.Append("{\"op\":\"nonfatal\",\"type\":");
            String(sb, report.Type);
            sb.Append(",\"message\":");
            String(sb, report.Message ?? "");
            sb.Append(",\"frames\":[");
            if (report.Frames != null)
                for (int i = 0; i < report.Frames.Count; i++)
                {
                    var f = report.Frames[i];
                    if (i > 0) sb.Append(',');
                    sb.Append('[');
                    String(sb, f.Type);
                    sb.Append(',');
                    String(sb, f.Method);
                    sb.Append(',');
                    String(sb, f.File);
                    sb.Append(',').Append(f.Line.ToString(CultureInfo.InvariantCulture)).Append(']');
                }
            sb.Append("],\"keys\":{");
            if (report.Keys != null)
            {
                bool first = true;
                foreach (var kv in report.Keys)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    String(sb, kv.Key);
                    sb.Append(':');
                    String(sb, kv.Value ?? "");
                }
            }
            sb.Append("}}");
        }

        void Begin(string op)
        {
            if (_ops > 0) _json.Append(',');
            _json.Append("{\"op\":\"").Append(op).Append('"');
        }

        void End()
        {
            _json.Append('}');
            _ops++;
        }

        static void Value(StringBuilder sb, object v)
        {
            switch (v)
            {
                case long l:
                    sb.Append(l.ToString(CultureInfo.InvariantCulture));
                    break;
                case double d:
                    if (double.IsNaN(d) || double.IsInfinity(d))
                    {
                        sb.Append("0.0");
                        break;
                    }
                    string text = d.ToString("R", CultureInfo.InvariantCulture);
                    sb.Append(text);
                    if (text.IndexOf('.') < 0 && text.IndexOf('E') < 0) sb.Append(".0");
                    break;
                default:
                    String(sb, v as string ?? Convert.ToString(v, CultureInfo.InvariantCulture));
                    break;
            }
        }

        /// <summary>A JSON string literal, or null.</summary>
        public static void String(StringBuilder sb, string s)
        {
            if (s == null)
            {
                sb.Append("null");
                return;
            }
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20 || c == (char)0x2028 || c == (char)0x2029) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }
    }
}
