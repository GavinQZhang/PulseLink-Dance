using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PulseLink.Core
{
    // JsonUtility is the serializer. This bounded validator preserves the old protocol's
    // missing-field, numeric-type and malformed-message rejection rather than trusting DTO defaults.
    internal static class StrictJson
    {
        internal sealed class Number
        {
            internal readonly string Text;
            internal Number(string text) { Text = text; }
        }
        internal static Dictionary<string, object> Object(string text, int maxLength = 4 * 1024 * 1024)
        {
            if (string.IsNullOrEmpty(text) || text.Length > maxLength) throw new FormatException("JSON size");
            var parser = new Parser(text); object value = parser.Value(0); parser.White();
            if (parser.Position != text.Length || !(value is Dictionary<string, object>)) throw new FormatException("JSON object required");
            return (Dictionary<string, object>)value;
        }
        internal static string String(Dictionary<string, object> data, string key)
        {
            object value; if (!data.TryGetValue(key, out value) || !(value is string)) throw new FormatException("Missing string: " + key);
            return (string)value;
        }
        internal static long Integer(Dictionary<string, object> data, string key)
        {
            object value; long result;
            if (!data.TryGetValue(key, out value) || !(value is Number) ||
                !long.TryParse(((Number)value).Text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out result)) throw new FormatException("Missing integer: " + key);
            return result;
        }
        internal static double Real(Dictionary<string, object> data, string key)
        {
            object value; if (!data.TryGetValue(key, out value)) throw new FormatException("Missing number: " + key);
            return Real(value);
        }
        internal static double Real(object value)
        {
            double result;
            if (!(value is Number) || !double.TryParse(((Number)value).Text, NumberStyles.Float, CultureInfo.InvariantCulture, out result) || !Numeric.Finite(result))
                throw new FormatException("Finite number required");
            return result;
        }
        internal static List<object> Array(Dictionary<string, object> data, string key)
        {
            object value; if (!data.TryGetValue(key, out value) || !(value is List<object>)) throw new FormatException("Missing array: " + key);
            return (List<object>)value;
        }
        sealed class Parser
        {
            readonly string text;
            internal int Position;
            internal Parser(string text) { this.text = text; }
            internal void White() { while (Position < text.Length && (text[Position] == ' ' || text[Position] == '\t' || text[Position] == '\n' || text[Position] == '\r')) Position++; }
            internal object Value(int depth)
            {
                if (depth > 24) throw new FormatException("JSON nesting");
                White(); if (Position >= text.Length) throw new FormatException("Unexpected end");
                char c = text[Position];
                if (c == '{') return Map(depth + 1);
                if (c == '[') return List(depth + 1);
                if (c == '"') return Quoted();
                if (c == '-' || (c >= '0' && c <= '9')) return ReadNumber();
                if (Literal("true")) return true;
                if (Literal("false")) return false;
                if (Literal("null")) return null;
                throw new FormatException("Invalid JSON value");
            }
            Dictionary<string, object> Map(int depth)
            {
                Position++; White(); var result = new Dictionary<string, object>(StringComparer.Ordinal);
                if (Take('}')) return result;
                while (true)
                {
                    White(); if (Position >= text.Length || text[Position] != '"') throw new FormatException("Object key required");
                    string key = Quoted(); White(); Require(':');
                    if (result.ContainsKey(key)) throw new FormatException("Duplicate key");
                    result.Add(key, Value(depth)); White(); if (Take('}')) return result; Require(',');
                }
            }
            List<object> List(int depth)
            {
                Position++; White(); var result = new List<object>(); if (Take(']')) return result;
                while (true) { result.Add(Value(depth)); White(); if (Take(']')) return result; Require(','); }
            }
            string Quoted()
            {
                Require('"'); var result = new StringBuilder();
                while (Position < text.Length)
                {
                    char c = text[Position++]; if (c == '"') return result.ToString();
                    if (c < 32) throw new FormatException("Control character");
                    if (c != '\\') { result.Append(c); continue; }
                    if (Position >= text.Length) throw new FormatException("String escape");
                    c = text[Position++];
                    switch (c)
                    {
                        case '"': case '\\': case '/': result.Append(c); break;
                        case 'b': result.Append('\b'); break;
                        case 'f': result.Append('\f'); break;
                        case 'n': result.Append('\n'); break;
                        case 'r': result.Append('\r'); break;
                        case 't': result.Append('\t'); break;
                        case 'u':
                            if (Position + 4 > text.Length) throw new FormatException("Unicode escape");
                            ushort code; if (!ushort.TryParse(text.Substring(Position, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out code)) throw new FormatException("Unicode escape");
                            result.Append((char)code); Position += 4; break;
                        default: throw new FormatException("String escape");
                    }
                }
                throw new FormatException("Unclosed string");
            }
            Number ReadNumber()
            {
                int start = Position; Take('-');
                if (Take('0')) { if (Digit()) throw new FormatException("Leading zero"); }
                else { if (!Digit()) throw new FormatException("Number required"); while (Digit()) Position++; }
                if (Take('.')) { if (!Digit()) throw new FormatException("Fraction required"); while (Digit()) Position++; }
                if (Take('e') || Take('E')) { if (!Take('+')) Take('-'); if (!Digit()) throw new FormatException("Exponent required"); while (Digit()) Position++; }
                return new Number(text.Substring(start, Position - start));
            }
            bool Digit() { return Position < text.Length && text[Position] >= '0' && text[Position] <= '9'; }
            bool Literal(string value)
            {
                if (Position + value.Length > text.Length || string.CompareOrdinal(text, Position, value, 0, value.Length) != 0) return false;
                Position += value.Length; return true;
            }
            bool Take(char value) { if (Position < text.Length && text[Position] == value) { Position++; return true; } return false; }
            void Require(char value) { if (!Take(value)) throw new FormatException("Expected " + value); }
        }
    }
}
