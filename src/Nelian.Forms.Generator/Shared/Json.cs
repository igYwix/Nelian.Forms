// Shared by Nelian.Forms.Generator (netstandard2.0) and Nelian.Forms.Design (linked source).
// A small JSON reader that keeps source offsets, so schema errors can point at the exact
// spot in the .pui.json file. System.Text.Json is not available to source generators.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Nelian.Forms.Schema
{
    internal enum JsonKind { Object, Array, String, Number, True, False, Null }

    internal sealed class JsonNode
    {
        public JsonKind Kind;
        public int Start;
        public int End;
        public string? Text;                       // String: unescaped value; Number: raw literal
        public List<KeyValuePair<JsonNode, JsonNode>>? Members; // Object: key node (String) -> value
        public List<JsonNode>? Items;              // Array

        public bool IsString => Kind == JsonKind.String;

        public JsonNode? this[string key]
        {
            get
            {
                if (Members == null) return null;
                foreach (var m in Members)
                    if (m.Key.Text == key) return m.Value;
                return null;
            }
        }

        public JsonNode? KeyNode(string key)
        {
            if (Members == null) return null;
            foreach (var m in Members)
                if (m.Key.Text == key) return m.Key;
            return null;
        }

        public double? Number =>
            Kind == JsonKind.Number && double.TryParse(Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : (double?)null;

        public bool? Bool => Kind == JsonKind.True ? true : Kind == JsonKind.False ? false : (bool?)null;
    }

    internal sealed class JsonException : Exception
    {
        public int Position { get; }
        public JsonException(string message, int position) : base(message) { Position = position; }
    }

    /// <summary>Strict JSON (RFC 8259) plus // and /* */ comments, which hand-edited schemas tend to grow.</summary>
    internal sealed class JsonReader
    {
        private readonly string _s;
        private int _i;
        private int _depth;

        private JsonReader(string s) { _s = s; }

        public static JsonNode Parse(string text)
        {
            var r = new JsonReader(text);
            r.Skip();
            var node = r.Value();
            r.Skip();
            if (r._i < text.Length)
                throw new JsonException("Unexpected text after the end of the document", r._i);
            return node;
        }

        private JsonNode Value()
        {
            if (_i >= _s.Length) throw new JsonException("Unexpected end of file", _i);
            char c = _s[_i];
            switch (c)
            {
                case '{': return Obj();
                case '[': return Arr();
                case '"': return Str();
                case 't': return Lit("true", JsonKind.True);
                case 'f': return Lit("false", JsonKind.False);
                case 'n': return Lit("null", JsonKind.Null);
                default:
                    if (c == '-' || (c >= '0' && c <= '9')) return Num();
                    throw new JsonException($"Unexpected character '{c}'", _i);
            }
        }

        private JsonNode Obj()
        {
            if (++_depth > 128) throw new JsonException("Nesting is too deep", _i);
            var n = new JsonNode { Kind = JsonKind.Object, Start = _i, Members = new List<KeyValuePair<JsonNode, JsonNode>>() };
            _i++;
            Skip();
            if (Peek() == '}') { _i++; n.End = _i; _depth--; return n; }
            while (true)
            {
                Skip();
                if (Peek() != '"') throw new JsonException("Expected a property name in double quotes", _i);
                var key = Str();
                Skip();
                Expect(':');
                Skip();
                var val = Value();
                n.Members.Add(new KeyValuePair<JsonNode, JsonNode>(key, val));
                Skip();
                char c = Peek();
                if (c == ',') { _i++; continue; }
                if (c == '}') { _i++; break; }
                throw new JsonException("Expected ',' or '}'", _i);
            }
            n.End = _i;
            _depth--;
            return n;
        }

        private JsonNode Arr()
        {
            if (++_depth > 128) throw new JsonException("Nesting is too deep", _i);
            var n = new JsonNode { Kind = JsonKind.Array, Start = _i, Items = new List<JsonNode>() };
            _i++;
            Skip();
            if (Peek() == ']') { _i++; n.End = _i; _depth--; return n; }
            while (true)
            {
                Skip();
                n.Items.Add(Value());
                Skip();
                char c = Peek();
                if (c == ',') { _i++; continue; }
                if (c == ']') { _i++; break; }
                throw new JsonException("Expected ',' or ']'", _i);
            }
            n.End = _i;
            _depth--;
            return n;
        }

        private JsonNode Str()
        {
            int start = _i;
            _i++;
            var sb = new StringBuilder();
            while (true)
            {
                if (_i >= _s.Length) throw new JsonException("Unterminated string", start);
                char c = _s[_i++];
                if (c == '"') break;
                if (c < 0x20) throw new JsonException("Control character in string", _i - 1);
                if (c != '\\') { sb.Append(c); continue; }
                if (_i >= _s.Length) throw new JsonException("Unterminated string", start);
                char e = _s[_i++];
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        if (_i + 4 > _s.Length || !int.TryParse(_s.Substring(_i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code))
                            throw new JsonException("Invalid \\u escape", _i - 2);
                        sb.Append((char)code);
                        _i += 4;
                        break;
                    default: throw new JsonException($"Invalid escape '\\{e}'", _i - 2);
                }
            }
            return new JsonNode { Kind = JsonKind.String, Start = start, End = _i, Text = sb.ToString() };
        }

        private JsonNode Num()
        {
            int start = _i;
            if (Peek() == '-') _i++;
            while (_i < _s.Length && (char.IsDigit(_s[_i]) || _s[_i] == '.' || _s[_i] == 'e' || _s[_i] == 'E' || _s[_i] == '+' || _s[_i] == '-')) _i++;
            string raw = _s.Substring(start, _i - start);
            if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                throw new JsonException($"Invalid number '{raw}'", start);
            return new JsonNode { Kind = JsonKind.Number, Start = start, End = _i, Text = raw };
        }

        private JsonNode Lit(string word, JsonKind kind)
        {
            if (string.CompareOrdinal(_s, _i, word, 0, word.Length) != 0)
                throw new JsonException("Unexpected token", _i);
            var n = new JsonNode { Kind = kind, Start = _i, End = _i + word.Length };
            _i += word.Length;
            return n;
        }

        private char Peek() => _i < _s.Length ? _s[_i] : '\0';

        private void Expect(char c)
        {
            if (Peek() != c) throw new JsonException($"Expected '{c}'", _i);
            _i++;
        }

        private void Skip()
        {
            while (_i < _s.Length)
            {
                char c = _s[_i];
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n' || c == '\uFEFF') { _i++; continue; }
                if (c == '/' && _i + 1 < _s.Length && _s[_i + 1] == '/')
                {
                    while (_i < _s.Length && _s[_i] != '\n') _i++;
                    continue;
                }
                if (c == '/' && _i + 1 < _s.Length && _s[_i + 1] == '*')
                {
                    int end = _s.IndexOf("*/", _i + 2, StringComparison.Ordinal);
                    if (end < 0) throw new JsonException("Unterminated comment", _i);
                    _i = end + 2;
                    continue;
                }
                break;
            }
        }
    }
}
