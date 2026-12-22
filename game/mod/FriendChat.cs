using System;
using System.Collections;
using System.Reflection;
using Assets.Standard_Assets.Scripts.HMM.PlotKids.Infra;
using Assets.Standard_Assets.Scripts.HMM.PlotKids.Social;
using ClientAPI.Chat;
using Pocketverse;
using UniRx;
using UnityEngine;

namespace HmmReborn
{
    /// <summary>
    /// Private chat between friends in the social panel, through the HmmReborn API (/chat). The game sent these over
    /// Hoplon's chat service, which is gone. Sending: ChatManager.SendMessageToUser / SendMessageToPlayer post to the API
    /// (the window already shows your own line). Receiving: a poll every 2 s hands new messages to
    /// ChatManager.OnChatMessageReceived, as the chat client did. Friends are known by "arenahub:id" (Friends.cs).
    /// </summary>
    public static class FriendChat
    {
        [Serializable] private class SendDto { public int toUserId; public string message; public string bag; }
        [Serializable] private class MsgDto { public long id; public int fromId; public string fromName; public string message; public string bag; }
        [Serializable] private class InboxDto { public long last; }

        private static readonly MethodInfo Received = typeof(ChatManager).GetMethod("OnChatMessageReceived", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static bool _polling;
        private static long _last = -1;

        /// <summary>Start of ChatManager.SendMessageToUser/Player: true = sent through the API (skip the dead chat client).</summary>
        public static bool Send(string toUniversalId, string message, string bag)
        {
            if (!ArenaHubStore.Active) return false;
            int to = IdOf(toUniversalId);
            if (to <= 0) { Log.Error("chat: unknown receiver " + toUniversalId); return true; }
            string body = JsonUtility.ToJson(new SendDto { toUserId = to, message = message ?? "", bag = bag ?? "" });
            MainThreadDispatcher.StartCoroutine(Friends.Call("POST", "/chat", body,
                _ => Log.Info("chat: sent to " + to),
                e => Log.Error("chat: send to " + to + ": " + e.Message)));
            return true;
        }

        /// <summary>Called while the friends list is in use (Friends.GetAll): keeps one poll running.</summary>
        public static void EnsurePolling()
        {
            if (_polling || !ArenaHubStore.Active) return;
            _polling = true;
            MainThreadDispatcher.StartCoroutine(Poll());
        }

        private static IEnumerator Poll()
        {
            while (ArenaHubStore.Active)
            {
                string text = null;
                yield return Friends.Call("GET", "/chat?after=" + _last, null, t => text = t, e => Log.Error("chat: inbox: " + e.Message));
                if (text != null)
                {
                    try
                    {
                        var box = JsonUtility.FromJson<InboxDto>(text);
                        foreach (var m in JsonArray.Read<MsgDto>(text, "messages")) Deliver(m);
                        if (box != null) _last = Math.Max(_last, box.last);
                    }
                    catch (Exception e) { Log.Error("chat: inbox parse: " + e.Message); }
                }
                yield return new WaitForSecondsRealtime(2f);
            }
            _polling = false;
        }

        private static void Deliver(MsgDto m)
        {
            var cm = ManagerController.Get<ChatManager>();
            if (cm == null || Received == null) { Log.Error("chat: no ChatManager for a message from " + m.fromId); return; }
            var msg = new ChatMessage
            {
                Message = m.message,
                Bag = string.IsNullOrEmpty(m.bag) ? "{}" : m.bag,
                PlayerName = m.fromName,
                SenderPlayerId = m.fromId,
                ChatMessageType = ChatMessageType.Private,
                FromUniversalId = "arenahub:" + m.fromId,
                ToUniversalId = GameHubBehaviour.Hub?.User?.UniversalId,
            };
            try
            {
                Received.Invoke(cm, new object[] { null, msg });
                Log.Info("chat: message from " + m.fromId);
            }
            catch (Exception e) { Log.Error("chat: deliver: " + (e.InnerException ?? e)); }
        }

        private static int IdOf(string universalId)
        {
            if (string.IsNullOrEmpty(universalId)) return 0;
            int i = universalId.LastIndexOf(':');
            int id;
            return int.TryParse(i >= 0 ? universalId.Substring(i + 1) : universalId, out id) ? id : 0;
        }
    }
}
