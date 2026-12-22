using System;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using HeavyMetalMachines.Matches;
using HeavyMetalMachines.MatchMakingQueue.Infra;
using UniRx;
using UnityEngine;

namespace HmmReborn
{
    /// <summary>
    /// The game's "Treinamento" (Modos de Jogo) on ArenaHub. Offline, the training queue asked a dead matchmaking to
    /// create the match. Now (MatchmakingCustomTrainingQueueJoin.JoinTraining): the ArenaHub API starts a match of this
    /// player and bots, the client knocks the API's gatekeeper with the match ticket (so the server lets this PC in), waits
    /// for the server to come up and connects with the game's own IConnectToMatch, right from the menu.
    /// </summary>
    public static class Training
    {
        [Serializable]
        internal class TrainingDto
        {
            public int matchId, port;
            public string host, ticket, team, car, skin;
        }

        /// <summary>The match was joined from the menu: at its end the client goes back to the menu instead of quitting.</summary>
        public static bool FromMenu;

        /// <summary>Seconds a new match server takes to listen (it starts headless; ~6 s on a desktop).</summary>
        internal const float ServerBootSeconds = 10f;

        private static readonly FieldInfo ConnectField =
            typeof(HeavyMetalMachines.Matchmaking.Queue.MatchmakingCustomTrainingQueueJoin).GetField("_connectToMatch", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        /// <summary>Replaces JoinTraining when the ArenaHub launcher started the game; null = the game's own.</summary>
        public static UniRx.IObservable<Unit> Join(object queueJoin, string config)
        {
            if (!ArenaHubStore.Active || Entry.ServerMode) return null;
            try
            {
                // "MatchKind:<kind>:ArenaIndex:<n>" (TrainingSelectionScreenPresenter.GetArenaConfigurationString)
                System.Text.RegularExpressions.Match m = Regex.Match(config ?? "", @"ArenaIndex:(\d+)");
                int arena = m.Success ? int.Parse(m.Groups[1].Value) : 1;
                string car = ArenaHubStore.Setting("ARENAHUB_CAR"), skin = ArenaHubStore.Setting("ARENAHUB_SKIN") ?? "0";
                Log.Info($"ArenaHub training: arena {arena} ({config}), car {car ?? "default"} skin {skin}");
                string body = "{\"arena\":" + arena + (car != null ? ",\"car\":\"" + Esc(car) + "\"" : "") + ",\"skin\":\"" + Esc(skin) + "\"}";
                var t = JsonUtility.FromJson<TrainingDto>(ArenaHubStore.Request("POST", "/training", body));
                Entry.SetMatchChoice(t.car, t.skin, t.team);
                FromMenu = true;
                var connect = ConnectField?.GetValue(queueJoin) as IConnectToMatch;
                if (connect == null) throw new Exception("não achei a conexão de partida do jogo");
                Log.Info($"ArenaHub training: match {t.matchId} at {t.host}:{t.port}, knocking");

                return Observable.Start(() => Knock(t.host, t.port, t.ticket), Scheduler.ThreadPool)
                    .ObserveOnMainThread()
                    .SelectMany(ip =>
                    {
                        Log.Info($"ArenaHub training: let in, connecting to {ip}:{t.port} in {ServerBootSeconds} s");
                        Rejoin.Remember(t.host, t.port, t.ticket);
                        return Observable.Timer(TimeSpan.FromSeconds(ServerBootSeconds)).ObserveOnMainThread()
                            .SelectMany(_ => { JoinWatch.Start("ArenaHub training"); return connect.Connect(Build(t, arena, ip)); });
                    })
                    .Do(_ => Log.Info("ArenaHub training: connected"), e => Log.Error("ArenaHub training: " + e.Message));
            }
            catch (Exception e)
            {
                Log.Error("ArenaHub training failed: " + e.Message);
                return Observable.Throw<Unit>(e);
            }
        }

        internal static string Esc(string s) => s.Replace("\\", "").Replace("\"", "");

        /// <summary>"AHKNOCK1 ticket" to the gatekeeper until "AHOK1". Returns the server's IPv4. Throws when refused.</summary>
        internal static string Knock(string host, int port, string ticket)
        {
            IPAddress ip;
            if (!IPAddress.TryParse(host, out ip))
            {
                ip = null;
                foreach (var a in Dns.GetHostAddresses(host)) if (a.AddressFamily == AddressFamily.InterNetwork) { ip = a; break; }
                if (ip == null) throw new Exception("não achei o IP de " + host);
            }
            using (var udp = new UdpClient(AddressFamily.InterNetwork))
            {
                udp.Client.ReceiveTimeout = 1000;
                byte[] msg = Encoding.ASCII.GetBytes("AHKNOCK1 " + ticket);
                var to = new IPEndPoint(ip, port);
                for (int i = 0; i < 5; i++)
                {
                    udp.Send(msg, msg.Length, to);
                    try
                    {
                        var from = new IPEndPoint(IPAddress.Any, 0);
                        string answer = Encoding.ASCII.GetString(udp.Receive(ref from));
                        if (answer == "AHOK1") return ip.ToString();
                        if (answer == "AHNO1") throw new Exception("o servidor recusou a entrada");
                    }
                    catch (SocketException) { } // no answer yet
                }
            }
            throw new Exception("o servidor da partida não respondeu");
        }

        private static HeavyMetalMachines.Matches.Match Build(TrainingDto t, int arena, string ip)
        {
            object connection = new MatchConnection();
            Set(connection, "Host", ip);
            Set(connection, "Port", t.port);
            object match = new HeavyMetalMachines.Matches.Match();
            typeof(HeavyMetalMachines.Matches.Match).GetField("MatchId").SetValue(match, Guid.NewGuid().ToString());
            typeof(HeavyMetalMachines.Matches.Match).GetField("ArenaIndex").SetValue(match, arena);
            typeof(HeavyMetalMachines.Matches.Match).GetField("Connection").SetValue(match, connection);
            return (HeavyMetalMachines.Matches.Match)match;
        }

        private static void Set(object target, string property, object value)
        {
            var p = target.GetType().GetProperty(property, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            p.GetSetMethod(true).Invoke(target, new[] { value });
        }
    }
}
