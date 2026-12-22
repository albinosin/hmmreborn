using System.Collections;
using UnityEngine;
using UnityEngine.Networking;

namespace HmmReborn
{
    /// <summary>
    /// One session per account: the API refused this game's token because the account signed in somewhere else
    /// ("session_replaced"). Forgets the login and shows a notice whose only button closes the game.
    /// </summary>
    public class SessionKicked : MonoBehaviour
    {
        private static SessionKicked _ui;
        private string _msg;

        internal static void Show(string msg)
        {
            if (_ui != null || Entry.ServerMode) return;
            Log.Info("session: replaced by another login, closing");
            ArenaHubStore.SignOut();
            GameLogin.Forget();
            var go = new GameObject("HmmReborn.SessionKicked");
            DontDestroyOnLoad(go);
            _ui = go.AddComponent<SessionKicked>();
            _ui._msg = string.IsNullOrEmpty(msg) ? "Sua conta entrou em outro computador." : msg;
        }

        private void OnGUI()
        {
            GUI.depth = -10000;
            float s = Mathf.Max(1f, Screen.height / 1080f);
            GUI.color = new Color(0f, 0f, 0f, 0.75f);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = Color.white;
            float w = 560 * s, h = 220 * s;
            var r = new Rect((Screen.width - w) / 2, (Screen.height - h) / 2, w, h);
            GUI.Box(r, "");
            GUI.Box(r, "");
            var title = new GUIStyle(GUI.skin.label) { fontSize = (int)(26 * s), alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, wordWrap = true };
            var body = new GUIStyle(GUI.skin.label) { fontSize = (int)(18 * s), alignment = TextAnchor.MiddleCenter, wordWrap = true };
            GUI.Label(new Rect(r.x + 20 * s, r.y + 18 * s, w - 40 * s, 40 * s), "Sessão encerrada", title);
            GUI.Label(new Rect(r.x + 20 * s, r.y + 64 * s, w - 40 * s, 70 * s), _msg + "\nSó um login por conta é permitido.", body);
            var btn = new GUIStyle(GUI.skin.button) { fontSize = (int)(20 * s) };
            if (GUI.Button(new Rect(r.x + (w - 220 * s) / 2, r.y + h - 66 * s, 220 * s, 46 * s), "Fechar o jogo", btn))
                Application.Quit();
        }
    }

    /// <summary>
    /// Keeps the account's session marked as in use on the API (a request every 10 s, so a second login is refused) and
    /// frees it when the game closes. A refused token shows SessionKicked (ArenaHubStore.Finish).
    /// </summary>
    public class SessionHeartbeat : MonoBehaviour
    {
        private static SessionHeartbeat _me;

        internal static void Begin()
        {
            if (_me != null || Entry.ServerMode) return;
            var go = new GameObject("HmmReborn.SessionHeartbeat");
            DontDestroyOnLoad(go);
            _me = go.AddComponent<SessionHeartbeat>();
        }

        private IEnumerator Start()
        {
            while (ArenaHubStore.Active)
            {
                yield return new WaitForSecondsRealtime(10f);
                if (!ArenaHubStore.Active) break;
                UnityWebRequest req = ArenaHubStore.Begin("GET", "/me");
                yield return req.SendWebRequest();
                try { ArenaHubStore.Finish(req); } catch (System.Exception e) { Log.Info("session: heartbeat: " + e.Message); }
                req.Dispose();
            }
        }

        private void OnApplicationQuit()
        {
            if (!ArenaHubStore.Active) return;
            try
            {
                var req = ArenaHubStore.Begin("POST", "/auth/logout", "{}");
                req.timeout = 2;
                var op = req.SendWebRequest();
                var until = System.DateTime.UtcNow.AddSeconds(1.5);
                while (!op.isDone && System.DateTime.UtcNow < until) System.Threading.Thread.Sleep(10);
                req.Dispose();
            }
            catch { }
        }
    }
}
