using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using HeavyMetalMachines;
using Pocketverse;
using UnityEngine;

namespace HmmReborn
{
    /// <summary>
    /// Login screen inside the game, with the account created on the HmmReborn site, shown before the game loads anything:
    /// Infra.PreStart.Start (which loads the next scene and the game's own loading screen) waits here until the player signs
    /// in. The launcher only opens the game with ARENAHUB_API (no token). After the login the account name becomes the
    /// game's PlayerName (set at Starter.ContinueToNextState, once the hub exists) and the store, queue and profile use the
    /// token. The password is asked every time (no saved login), and the API refuses an account already signed in elsewhere.
    /// Images, the Russo One glyph atlases (GameFont) and the loading ring come from assets/login (embedded in the DLL).
    /// Drawn on a 1920x1080 canvas scaled to the window. After ENTRAR a "Conectando..." screen like the game's
    /// "Aguardando servidor..." covers it until the server answers.
    /// </summary>
    public class GameLogin : MonoBehaviour
    {
        private static GameLogin _ui;
        private static object _preStart;
        private static bool _passed;
        private static string _account;

        private string _user = "", _pass = "", _status = "";
        private bool _busy;
        private int _focus;           // 0 = user, 1 = password
        private float _busySince;
        private readonly Dictionary<string, Texture2D> _img = new Dictionary<string, Texture2D>();
        private Texture2D _white;

        private static string SessionFile => Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "hmmreborn-session.txt");

        [Serializable] private class LoginDto { public string token; }

        // ------------------------------------------------------------------ the gates

        /// <summary>Start of Infra.PreStart.Start: true = wait (the login is on screen; the game loads after it).</summary>
        public static bool BeforeLoad(object preStart)
        {
            if (_passed || Entry.ServerMode || !ArenaHubStore.NeedsLogin) return false;
            if (Array.Exists(Environment.GetCommandLineArgs(), a => a.Equals("DirectMatch=true", StringComparison.OrdinalIgnoreCase)))
                return false; // a launch straight into a match, not the menu
            _preStart = preStart;
            if (_ui == null)
            {
                var go = new GameObject("HmmReborn.GameLogin");
                DontDestroyOnLoad(go);
                _ui = go.AddComponent<GameLogin>();
            }
            Log.Info("login: waiting for the player (before loading)");
            return true;
        }

        /// <summary>Start of Starter.ContinueToNextState: the account name becomes the game's PlayerName. Never waits.</summary>
        public static bool AtStarter(object starter)
        {
            if (_account == null) return false;
            try { GameHubBehaviour.Hub.Config.SetValue(ConfigAccess.PlayerName, _account); }
            catch (Exception e) { Log.Error("login: PlayerName: " + e.Message); }
            return false;
        }

        private void Start()
        {
            DeleteSession(); // a token saved by older versions ("Lembrar")
        }

        private IEnumerator SignIn()
        {
            _busy = true;
            _busySince = Time.unscaledTime;
            _status = "";
            string body = "{\"username\":\"" + Training.Esc(_user.Trim()) + "\",\"password\":\"" + Training.Esc(_pass) + "\"}";
            var req = ArenaHubStore.Begin("POST", "/auth/login", body);
            yield return req.SendWebRequest();
            string text = null, error = null;
            try { text = ArenaHubStore.Finish(req); }
            catch (Exception e) { error = e.Message; }
            req.Dispose();
            if (error != null) { _busy = false; _status = error; _pass = ""; yield break; }
            string token = JsonUtility.FromJson<LoginDto>(text)?.token;
            if (string.IsNullOrEmpty(token)) { _busy = false; _status = "Resposta inválida do servidor."; yield break; }
            Pass(Field(text, "username") ?? _user.Trim(), token);
        }

        /// <summary>Signed in: the game starts loading (PreStart.Start again) with the original loading screen.</summary>
        private void Pass(string name, string token)
        {
            _passed = true;
            _account = name;
            ArenaHubStore.SignIn(token);
            SessionHeartbeat.Begin();
            Log.Info("login: signed in as " + name);
            object preStart = _preStart;
            _preStart = null;
            _ui = null;
            Destroy(gameObject);
            try
            {
                preStart?.GetType().GetMethod("Start", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    ?.Invoke(preStart, null);
            }
            catch (Exception e) { Log.Error("login: loading the game: " + (e.InnerException ?? e)); }
        }

        // ------------------------------------------------------------------ session file

        private static void DeleteSession()
        {
            try { if (File.Exists(SessionFile)) File.Delete(SessionFile); } catch { }
        }

        /// <summary>"Sair da conta" for later screens: forget the saved login.</summary>
        public static void Forget() => DeleteSession();

        private static string Field(string json, string name)
        {
            var m = Regex.Match(json ?? "", "\"" + name + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            return m.Success ? Regex.Unescape(m.Groups[1].Value) : null;
        }

        // ------------------------------------------------------------------ images

        private Texture2D Img(string file)
        {
            Texture2D t;
            if (_img.TryGetValue(file, out t)) return t;
            t = null;
            try
            {
                using (var s = typeof(GameLogin).Assembly.GetManifestResourceStream("HmmReborn.login." + file))
                {
                    if (s != null)
                    {
                        var data = new byte[s.Length];
                        int read = 0;
                        while (read < data.Length) read += s.Read(data, read, data.Length - read);
                        t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                        ImageConversion.LoadImage(t, data);
                        t.filterMode = FilterMode.Bilinear;
                    }
                    else Log.Error("login: missing image " + file);
                }
            }
            catch (Exception e) { Log.Error("login: image " + file + ": " + e.Message); }
            _img[file] = t;
            return t;
        }

        private void Fill(Rect r, Color c)
        {
            if (_white == null) { _white = new Texture2D(1, 1); _white.SetPixel(0, 0, Color.white); _white.Apply(); }
            Color old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, _white);
            GUI.color = old;
        }

        private void Frame(Rect r, Color c, float t = 1f)
        {
            Fill(new Rect(r.x, r.y, r.width, t), c);
            Fill(new Rect(r.x, r.yMax - t, r.width, t), c);
            Fill(new Rect(r.x, r.y, t, r.height), c);
            Fill(new Rect(r.xMax - t, r.y, t, r.height), c);
        }

        private static readonly Color Orange = new Color(0.93f, 0.42f, 0.05f), OrangeHot = new Color(1f, 0.55f, 0.15f);
        private static readonly Color Label = new Color(0.62f, 0.72f, 0.82f), Ink = new Color(0.93f, 0.95f, 1f);

        // Lobby-like button: flat color, lighter edge at the bottom, Russo One oblique caption.
        private bool Button(Rect r, string text, bool primary, bool enabled, Vector2 mouse)
        {
            bool hot = enabled && r.Contains(mouse);
            Color bg = primary ? (hot ? OrangeHot : Orange) : (hot ? new Color(0.28f, 0.3f, 0.36f) : new Color(0.17f, 0.18f, 0.22f));
            if (!enabled) bg.a = 0.45f;
            Fill(r, bg);
            Fill(new Rect(r.x, r.yMax - 3, r.width, 3), primary ? new Color(1f, 0.75f, 0.4f, enabled ? 0.9f : 0.3f) : new Color(1f, 1f, 1f, 0.12f));
            GameFont.Oblique?.Draw(text, r.center.x, r.center.y, 26, enabled ? Color.white : new Color(1, 1, 1, 0.5f), 0.5f);
            return enabled && Event.current.type == EventType.MouseDown && Event.current.button == 0 && r.Contains(mouse);
        }

        // A text field drawn by hand (the IMGUI one can't use the atlas font): click to focus, type, Backspace, Ctrl+V.
        private void Field(Rect r, int index, string value, bool secret, Vector2 mouse)
        {
            bool focused = _focus == index && !_busy;
            Fill(r, new Color(0.07f, 0.08f, 0.1f, 0.95f));
            Frame(r, focused ? Orange : (r.Contains(mouse) ? new Color(1, 1, 1, 0.3f) : new Color(1, 1, 1, 0.14f)), focused ? 2f : 1f);
            if (Event.current.type == EventType.MouseDown && r.Contains(mouse) && !_busy) { _focus = index; Event.current.Use(); }
            GameFont f = GameFont.Regular;
            if (f == null) return;
            string shown = secret ? new string('•', value.Length) : value;
            float max = r.width - 40, size = 24;
            while (shown.Length > 0 && f.Width(shown, size) > max) shown = shown.Substring(1); // keep the end in view
            float w = f.Draw(shown, r.x + 18, r.center.y, size, Ink);
            if (focused && (int)(Time.unscaledTime * 2f) % 2 == 0) Fill(new Rect(r.x + 20 + w, r.center.y - 13, 2, 26), Ink);
        }

        private void Keys()
        {
            Event e = Event.current;
            if (_busy || e.type != EventType.KeyDown) return;
            if (e.keyCode == KeyCode.Tab || e.keyCode == KeyCode.DownArrow || e.keyCode == KeyCode.UpArrow) { _focus = 1 - _focus; e.Use(); return; }
            if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)
            {
                e.Use();
                if (_focus == 0 && _pass.Length == 0) _focus = 1;
                else if (Ready) StartCoroutine(SignIn());
                return;
            }
            if (e.keyCode == KeyCode.Backspace)
            {
                if (_focus == 0 && _user.Length > 0) _user = e.control ? "" : _user.Substring(0, _user.Length - 1);
                if (_focus == 1 && _pass.Length > 0) _pass = e.control ? "" : _pass.Substring(0, _pass.Length - 1);
                e.Use();
                return;
            }
            if ((e.control || e.command) && e.keyCode == KeyCode.V) { Type(GUIUtility.systemCopyBuffer); e.Use(); return; }
            if (e.character >= ' ' && !e.control) { Type(e.character.ToString()); e.Use(); }
        }

        private void Type(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            text = text.Replace("\r", "").Replace("\n", "").Replace("\t", "");
            if (_focus == 0) _user = (_user + text).Length > 32 ? (_user + text).Substring(0, 32) : _user + text;
            else _pass = (_pass + text).Length > 64 ? (_pass + text).Substring(0, 64) : _pass + text;
        }

        private bool Ready => !_busy && _user.Trim().Length > 0 && _pass.Length > 0;

        // ------------------------------------------------------------------ drawing (IMGUI, before any game scene)

        private void OnGUI()
        {
            GUI.depth = -1000;
            float sw = Screen.width, sh = Screen.height;

            // wallpaper, filling the screen (cropped, not stretched)
            var wall = Img("wallpaper.jpg");
            if (wall != null)
            {
                float k = Mathf.Max(sw / wall.width, sh / wall.height);
                float ww = wall.width * k, wh = wall.height * k;
                GUI.DrawTexture(new Rect((sw - ww) / 2, (sh - wh) / 2, ww, wh), wall);
            }
            Fill(new Rect(0, 0, sw, sh), new Color(0.02f, 0.02f, 0.03f, 0.55f));

            // the rest on a 1920x1080 canvas, centered
            float s = sh / 1080f;
            Matrix4x4 screen = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(new Vector3((sw - 1920f * s) / 2f, 0f, 0f), Quaternion.identity, new Vector3(s, s, 1f));
            Vector2 mouse = Event.current.mousePosition;
            Keys();

            var logo = Img("logo.png");
            if (logo != null)
            {
                float lh = 270f, lw = lh * logo.width / logo.height;
                GUI.DrawTexture(new Rect(960 - lw / 2, 40, lw, lh), logo);
            }

            var box = new Rect(960 - 290, 330, 580, 470);
            Fill(box, new Color(0.04f, 0.045f, 0.06f, 0.88f));
            Frame(box, new Color(1, 1, 1, 0.08f));
            Fill(new Rect(box.x, box.y, box.width, 4), Orange);
            GameFont.Oblique?.DrawShadow("Entrar", box.x + 44, box.y + 58, 46, Color.white);
            GameFont.Regular?.Draw("Use a conta criada no site do HmmReborn", box.x + 46, box.y + 100, 17, Label);

            float x = box.x + 44, fw = box.width - 88;
            GameFont.Regular?.Draw("USUÁRIO", x, box.y + 148, 16, Label);
            Field(new Rect(x, box.y + 164, fw, 56), 0, _user, false, mouse);
            GameFont.Regular?.Draw("SENHA", x, box.y + 246, 16, Label);
            Field(new Rect(x, box.y + 262, fw, 56), 1, _pass, true, mouse);

            float bw = (fw - 16) / 2, by = box.y + 350;
            if (Button(new Rect(x, by, bw, 62), "ENTRAR", true, Ready, mouse)) { Event.current.Use(); StartCoroutine(SignIn()); }
            if (Button(new Rect(x + bw + 16, by, bw, 62), "SAIR DO JOGO", false, !_busy, mouse)) Application.Quit();

            GameFont f = GameFont.Regular;
            if (f != null)
            {
                if (_status.Length > 0)
                {
                    List<string> lines = f.Wrap(_status, 17, fw);
                    for (int i = 0; i < lines.Count && i < 2; i++)
                        f.Draw(lines[i], box.center.x, box.yMax - 34 + (i - (Mathf.Min(lines.Count, 2) - 1) * 0.5f) * 22, 17, new Color(1f, 0.72f, 0.4f), 0.5f);
                }
                else f.Draw("Ainda não tem conta? Crie a sua no site do HmmReborn.", box.center.x, box.yMax - 34, 16, new Color(1, 1, 1, 0.55f), 0.5f);
            }

            if (_busy) Connecting(screen, s);
            GUI.matrix = screen;
        }

        // The game's "Aguardando servidor..." screen: dark cover, a turning ring and the text under it.
        private void Connecting(Matrix4x4 screen, float s)
        {
            Matrix4x4 canvas = GUI.matrix;
            GUI.matrix = screen;
            Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(0f, 0f, 0f, Mathf.Clamp01((Time.unscaledTime - _busySince) * 6f) * 0.78f));
            GUI.matrix = canvas;
            var ring = Img("spinner.png");
            var c = new Vector2(960, 512);
            if (ring != null)
            {
                Matrix4x4 m = GUI.matrix;
                GUIUtility.RotateAroundPivot(Time.unscaledTime * 360f % 360f, c);
                GUI.DrawTexture(new Rect(c.x - 26, c.y - 26, 52, 52), ring);
                GUI.matrix = m;
            }
            GameFont f = GameFont.Oblique;
            if (f != null)
            {
                const string text = "Conectando";
                float left = 960 - f.Width(text + "...", 22) / 2;
                f.DrawShadow(text + new string('.', 1 + (int)(Time.unscaledTime * 2.5f) % 3), left, 572, 22, Color.white);
            }
        }
    }
}
