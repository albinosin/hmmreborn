using System;
using System.Collections.Generic;
using UnityEngine;

namespace HmmReborn
{
    /// <summary>
    /// The game's JsonUtility (Unity 2018) leaves arrays of objects empty: this cuts the objects of "key":[{...},{...}] out
    /// of the text and reads each alone with JsonUtility (flat objects only).
    /// </summary>
    internal static class JsonArray
    {
        public static List<T> Read<T>(string json, string key)
        {
            var list = new List<T>();
            if (string.IsNullOrEmpty(json)) return list;
            int at = json.IndexOf("\"" + key + "\"", StringComparison.Ordinal);
            if (at < 0) return list;
            int open = json.IndexOf('[', at);
            if (open < 0) return list;
            int depth = 0, start = -1;
            bool inString = false;
            for (int i = open + 1; i < json.Length; i++)
            {
                char c = json[i];
                if (inString)
                {
                    if (c == '\\') i++;
                    else if (c == '"') inString = false;
                    continue;
                }
                if (c == '"') inString = true;
                else if (c == '{') { if (depth++ == 0) start = i; }
                else if (c == '}')
                {
                    if (--depth == 0 && start >= 0)
                    {
                        var item = JsonUtility.FromJson<T>(json.Substring(start, i - start + 1));
                        if (item != null) list.Add(item);
                        start = -1;
                    }
                }
                else if (c == ']' && depth == 0) break;
            }
            return list;
        }
    }
}
