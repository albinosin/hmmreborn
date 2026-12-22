using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace HmmReborn
{
    /// <summary>
    /// A small, forgiving JSON reader for mod.json files written by hand: accepts // and /* */ comments and trailing
    /// commas. Objects become Dictionary&lt;string, object&gt; (keys case-insensitive), arrays List&lt;object&gt;,
    /// numbers double, plus string, bool and null. Throws FormatException with the line number on bad input.
    /// </summary>
    internal sealed class ModJson
    {
        private readonly string _s;
        private int _i;

        private ModJson(string s) { _s = s ?? ""; }

        public static object Parse(string text)
        {
            var p = new ModJson(text);
            if (p._s.Length > 0 && p._s[0] == '﻿') p._i = 1;
            object v = p.Value();
            p.Skip();
            if (p._i < p._s.Length) throw p.Error("unexpected text after the end");
            return v;
        }

        // ------------------------------------------------------------------ typed helpers

        public static string Str(Dictionary<string, object> o, string key)
        {
            object v;
            if (o == null || !o.TryGetValue(key, out v) || v == null) return null;
            if (v is double) return ((double)v).ToString(CultureInfo.InvariantCulture);
            if (v is bool) return (bool)v ? "true" : "false";
            return v as string;
        }

        public static bool Bool(Dictionary<string, object> o, string key, bool fallback)
        {
            object v;
            if (o == null || !o.TryGetValue(key, out v) || v == null) return fallback;
            if (v is bool) return (bool)v;
            string s = v as string;
            if (s != null && bool.TryParse(s.Trim(), out bool b)) return b;
            return fallback;
        }

        public static float Num(Dictionary<string, object> o, string key, float fallback)
        {
            object v;
            if (o == null || !o.TryGetValue(key, out v) || v == null) return fallback;
            if (v is double) return (float)(double)v;
            float f;
            return Entry.TryFloat(v as string, out f) ? f : fallback;
        }

        public static List<Dictionary<string, object>> Objects(Dictionary<string, object> o, string key)
        {
            var list = new List<Dictionary<string, object>>();
            object v;
            if (o == null || !o.TryGetValue(key, out v)) return list;
            var arr = v as List<object>;
            if (arr == null) return list;
            foreach (object item in arr)
            {
                var d = item as Dictionary<string, object>;
                if (d != null) list.Add(d);
            }
            return list;
        }

        // ------------------------------------------------------------------ parser

        private FormatException Error(string what)
        {
            int line = 1;
            for (int k = 0; k < _i && k < _s.Length; k++) if (_s[k] == '\n') line++;
            return new FormatException("line " + line + ": " + what);
        }

        private void Skip()
        {
            while (_i < _s.Length)
            {
                char c = _s[_i];
                if (char.IsWhiteSpace(c)) { _i++; continue; }
                if (c == '/' && _i + 1 < _s.Length && _s[_i + 1] == '/')
                {
                    while (_i < _s.Length && _s[_i] != '\n') _i++;
                    continue;
                }
                if (c == '/' && _i + 1 < _s.Length && _s[_i + 1] == '*')
                {
                    int end = _s.IndexOf("*/", _i + 2, StringComparison.Ordinal);
                    if (end < 0) throw Error("unclosed /* comment");
                    _i = end + 2;
                    continue;
                }
                break;
            }
        }

        private object Value()
        {
            Skip();
            if (_i >= _s.Length) throw Error("unexpected end of file");
            char c = _s[_i];
            if (c == '{') return Obj();
            if (c == '[') return Arr();
            if (c == '"') return Text();
            if (c == '-' || char.IsDigit(c)) return Number();
            if (Word("true")) return true;
            if (Word("false")) return false;
            if (Word("null")) return null;
            throw Error("unexpected '" + c + "'");
        }

        private bool Word(string w)
        {
            if (string.CompareOrdinal(_s, _i, w, 0, w.Length) != 0) return false;
            _i += w.Length;
            return true;
        }

        private Dictionary<string, object> Obj()
        {
            var d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            _i++; // {
            while (true)
            {
                Skip();
                if (_i >= _s.Length) throw Error("unclosed {");
                if (_s[_i] == '}') { _i++; return d; }
                if (_s[_i] != '"') throw Error("expected a \"key\"");
                string key = Text();
                Skip();
                if (_i >= _s.Length || _s[_i] != ':') throw Error("expected ':' after \"" + key + "\"");
                _i++;
                d[key] = Value();
                Skip();
                if (_i < _s.Length && _s[_i] == ',') { _i++; continue; }
                if (_i < _s.Length && _s[_i] == '}') { _i++; return d; }
                throw Error("expected ',' or '}'");
            }
        }

        private List<object> Arr()
        {
            var list = new List<object>();
            _i++; // [
            while (true)
            {
                Skip();
                if (_i >= _s.Length) throw Error("unclosed [");
                if (_s[_i] == ']') { _i++; return list; }
                list.Add(Value());
                Skip();
                if (_i < _s.Length && _s[_i] == ',') { _i++; continue; }
                if (_i < _s.Length && _s[_i] == ']') { _i++; return list; }
                throw Error("expected ',' or ']'");
            }
        }

        private string Text()
        {
            var sb = new StringBuilder();
            _i++; // opening quote
            while (_i < _s.Length)
            {
                char c = _s[_i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (_i >= _s.Length) break;
                char e = _s[_i++];
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'r': sb.Append('\r'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u':
                        if (_i + 4 > _s.Length) throw Error("bad \\u escape");
                        sb.Append((char)int.Parse(_s.Substring(_i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        _i += 4;
                        break;
                    default: sb.Append(e); break; // \" \\ \/ and anything else literally
                }
            }
            throw Error("unclosed string");
        }

        private double Number()
        {
            int start = _i;
            while (_i < _s.Length && "+-0123456789.eE".IndexOf(_s[_i]) >= 0) _i++;
            double d;
            if (!double.TryParse(_s.Substring(start, _i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                throw Error("bad number");
            return d;
        }
    }
}
