using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace HmmReborn
{
    /// <summary>
    /// Text in Russo One, the lobby's font, for IMGUI screens shown before the game has its own fonts loaded (the login).
    /// Unity 2018 can't load a .ttf at runtime, so assets/make-login-assets.py draws every glyph into an atlas
    /// (login/font-NAME.png + .json, embedded) and this draws a string glyph by glyph at any height.
    /// </summary>
    public class GameFont
    {
        [Serializable] private class Glyph { public int c, x, y, w, h; public float ox, oy, a; }
        [Serializable] private class Data { public int size, ascent, descent, cap, w, h; public Glyph[] glyphs; }

        private static readonly Dictionary<string, GameFont> Cache = new Dictionary<string, GameFont>();
        private readonly Data _d;
        private readonly Texture2D _tex;
        private readonly Dictionary<char, Glyph> _g = new Dictionary<char, Glyph>();

        public static GameFont Regular => Get("regular");
        public static GameFont Oblique => Get("oblique");

        private static GameFont Get(string name)
        {
            GameFont f;
            if (!Cache.TryGetValue(name, out f)) Cache[name] = f = Load(name);
            return f;
        }

        private GameFont(Data d, Texture2D tex)
        {
            _d = d;
            _tex = tex;
            foreach (Glyph g in d.glyphs) _g[(char)g.c] = g;
        }

        private static byte[] Resource(string file)
        {
            using (Stream s = typeof(GameFont).Assembly.GetManifestResourceStream("HmmReborn.login." + file))
            {
                if (s == null) return null;
                var data = new byte[s.Length];
                int read = 0;
                while (read < data.Length) { int r = s.Read(data, read, data.Length - read); if (r <= 0) break; read += r; }
                return data;
            }
        }

        private static GameFont Load(string name)
        {
            try
            {
                byte[] json = Resource("font-" + name + ".json"), png = Resource("font-" + name + ".png");
                if (json == null || png == null) { Log.Error("font " + name + ": missing"); return null; }
                Data d = Parse(System.Text.Encoding.UTF8.GetString(json));
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                ImageConversion.LoadImage(tex, png);
                tex.filterMode = FilterMode.Trilinear;
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.anisoLevel = 4;
                return new GameFont(d, tex);
            }
            catch (Exception e) { Log.Error("font " + name + ": " + e); return null; }
        }

        // The atlas description is flat numbers only; read with regexes (JsonUtility gave null here before the game loads).
        private static Data Parse(string json)
        {
            var d = new Data();
            int i = json.IndexOf("\"glyphs\"", StringComparison.Ordinal);
            string head = i < 0 ? json : json.Substring(0, i);
            d.size = (int)Num(head, "size"); d.ascent = (int)Num(head, "ascent"); d.descent = (int)Num(head, "descent");
            d.cap = (int)Num(head, "cap"); d.w = (int)Num(head, "w"); d.h = (int)Num(head, "h");
            var list = new List<Glyph>();
            if (i >= 0)
                foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(json.Substring(i), @"\{[^{}]*\}"))
                {
                    string o = m.Value;
                    list.Add(new Glyph
                    {
                        c = (int)Num(o, "c"), x = (int)Num(o, "x"), y = (int)Num(o, "y"), w = (int)Num(o, "w"), h = (int)Num(o, "h"),
                        ox = Num(o, "ox"), oy = Num(o, "oy"), a = Num(o, "a"),
                    });
                }
            d.glyphs = list.ToArray();
            if (d.size <= 0 || d.w <= 0 || d.glyphs.Length == 0) throw new Exception("bad atlas description");
            return d;
        }

        private static float Num(string json, string key)
        {
            var m = System.Text.RegularExpressions.Regex.Match(json, "\"" + key + @"""\s*:\s*(-?[0-9.eE+-]+)");
            return m.Success ? float.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0f;
        }

        private Glyph Of(char c)
        {
            Glyph g;
            return _g.TryGetValue(c, out g) ? g : (_g.TryGetValue('?', out g) ? g : null);
        }

        /// <summary>Width of the text at this height (height = the font's em size in pixels).</summary>
        public float Width(string text, float size)
        {
            if (string.IsNullOrEmpty(text)) return 0f;
            float k = size / _d.size, w = 0f;
            foreach (char c in text) { Glyph g = Of(c); if (g != null) w += g.a * k; }
            return w;
        }

        /// <summary>
        /// Draws one line. (x, y) is where the capital letters' middle lands: align 0 = x is the left edge, 0.5 = centered,
        /// 1 = right edge. Returns the width.
        /// </summary>
        public float Draw(string text, float x, float y, float size, Color color, float align = 0f)
        {
            if (string.IsNullOrEmpty(text) || Event.current.type != EventType.Repaint) return Width(text, size);
            float k = size / _d.size;
            float width = Width(text, size);
            float pen = x - width * align;
            float top = y - (_d.cap + _d.ascent) * 0.5f * k; // the line's top, so the cap height is centered on y
            Color old = GUI.color;
            GUI.color = color;
            foreach (char c in text)
            {
                Glyph g = Of(c);
                if (g == null) continue;
                if (g.w > 0)
                    GUI.DrawTextureWithTexCoords(new Rect(pen + g.ox * k, top + g.oy * k, g.w * k, g.h * k), _tex,
                        new Rect((float)g.x / _d.w, 1f - (float)(g.y + g.h) / _d.h, (float)g.w / _d.w, (float)g.h / _d.h));
                pen += g.a * k;
            }
            GUI.color = old;
            return width;
        }

        /// <summary>Like Draw, with a soft dark shadow under it (the lobby's titles).</summary>
        public float DrawShadow(string text, float x, float y, float size, Color color, float align = 0f)
        {
            float d = Mathf.Max(1f, size * 0.06f);
            Draw(text, x + d, y + d, size, new Color(0f, 0f, 0f, color.a * 0.6f), align);
            return Draw(text, x, y, size, color, align);
        }

        /// <summary>Wraps text into lines no wider than maxWidth.</summary>
        public List<string> Wrap(string text, float size, float maxWidth)
        {
            var lines = new List<string>();
            foreach (string para in (text ?? "").Split('\n'))
            {
                string line = "";
                foreach (string word in para.Split(' '))
                {
                    string t = line.Length == 0 ? word : line + " " + word;
                    if (line.Length > 0 && Width(t, size) > maxWidth) { lines.Add(line); line = word; }
                    else line = t;
                }
                lines.Add(line);
            }
            return lines;
        }
    }
}
