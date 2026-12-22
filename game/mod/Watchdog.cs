using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using HeavyMetalMachines;
using Pocketverse;
using UnityEngine;

namespace HmmReborn
{
    /// <summary>
    /// Diagnostics (status line on change, ping, freeze detection) plus the shared once-a-second tick that the other
    /// components hang on. The game's own logs are buffered; this one gives an immediate trace.
    /// </summary>
    public class Watchdog : MonoBehaviour
    {
        private static Thread _mainThread;
        private static volatile int _frame;
        private static bool _monitorStarted;

        private float _nextSecond;
        private int _seconds;
        private string _lastStatus;

        public static void Attach(HMMHub hub)
        {
            if (hub == null || hub.gameObject.GetComponent<Watchdog>() != null) return;
            hub.gameObject.AddComponent<Watchdog>();
            _mainThread = Thread.CurrentThread;
            if (_monitorStarted) return;
            _monitorStarted = true;
            var t = new Thread(FreezeMonitor) { IsBackground = true, Name = "HmmReborn.FreezeMonitor" };
            t.Start();
        }

        private void Update()
        {
            _frame = Time.frameCount;
            HMMHub hub = GameHubBehaviour.Hub;
            Guard("spray tick", () => SprayPick.Tick(hub));

            if (Time.unscaledTime < _nextSecond) return;
            _nextSecond = Time.unscaledTime + 1f;
            _seconds++;

            Guard("hide windows", Entry.HideOwnWindows);
            // Each component gets its own guard: one failing tick must not starve the others.
            Guard("pass table", () => PassTable.Tick(hub));
            Guard("free items", FreeItems.Tick);
            Guard("store catalog", StoreCatalog.Tick);
            Guard("mission table", () => MissionTable.Tick(hub));
            Guard("abandon check", () => MatchEnd.CheckAbandon(hub));
            Guard("periodic stats", () => MatchEnd.PeriodicStats(hub));
            Guard("emotes", () => Emotes.Tick(hub));
            Guard("ball speed", () => BallSpeed.Tick(hub));
            Guard("spray server tick", () => SprayPick.ServerTick(hub));
            Guard("upgrade shop", () => UpgradeShop.Tick(hub));

            if (_seconds % 10 == 0) Guard("ping", () => Ping(hub));

            string status;
            try { status = Status(hub); }
            catch (Exception e) { status = "status error: " + e.Message; }
            if (status != _lastStatus)
            {
                _lastStatus = status;
                Log.Info("WATCH " + status);
            }
        }

        private static void Guard(string what, Action a)
        {
            try { a(); }
            catch (Exception e) { Log.Error(what + ": " + e.Message); }
        }

        private static void Ping(HMMHub hub)
        {
            var client = hub == null ? null : hub.Net as NetworkClient;
            if (client == null || !client.IsConnected()) return;
            Log.Info("PING rtt=" + client.GetPing().ToString("0", CultureInfo.InvariantCulture) + "ms");
        }

        private static string Status(HMMHub hub)
        {
            if (hub == null) return "no hub";
            string net;
            var client = hub.Net as NetworkClient;
            var server = hub.Net as NetworkServer;
            if (client != null) net = "client:" + client.State;
            else if (server != null) net = "server:clients=" + server.ConnectedClientsCount;
            else net = "net:?";
            return net
                + " clockSync=" + Safe(() => hub.Clock.IsSynchronized)
                + " match=" + Safe(() => hub.Match.State)
                + " kind=" + Safe(() => hub.Match.Kind)
                + " players=" + Safe(() => hub.Players.Players.Count)
                + " bots=" + Safe(() => hub.Players.Bots.Count)
                + " state=" + Safe(() => hub.State.Current.name)
                + " waitingServer=" + Safe(() => hub.User.HackIsWaitingForMatchServerConnection);
        }

        /// <summary>Null anywhere along the chain prints as empty.</summary>
        private static string Safe<T>(Func<T> get)
        {
            try
            {
                object v = get();
                return v == null ? "" : v.ToString();
            }
            catch (NullReferenceException) { return ""; }
        }

        // ------------------------------------------------------------------ freeze monitor

        private static void FreezeMonitor()
        {
            int last = _frame;
            int stuck = 0;
            while (true)
            {
                Thread.Sleep(1000);
                try
                {
                    int now = _frame;
                    if (now != last)
                    {
                        if (stuck >= 5) Log.Info("UNFROZE after " + stuck + "s, frame " + last + " -> " + now);
                        last = now;
                        stuck = 0;
                        continue;
                    }
                    stuck++;
                    if (stuck == 5 || (stuck > 5 && stuck % 15 == 0))
                        Log.Error("FREEZE main thread stuck " + stuck + "s at frame " + now + ":\n" + MainStack()
                                  + "\nlast traced methods (oldest first):\n" + Hooks.DumpTrace());
                }
                catch
                {
                    // the monitor must survive anything
                }
            }
        }

        /// <summary>
        /// The main thread's stack while it is stuck. On this Mono profile another thread's stack can only be read while
        /// that thread is suspended; there is no other way to learn where it hangs (the trace ring only exists in
        /// instrumented builds). To keep the risk small: nothing that takes a lock of ours runs while it is suspended,
        /// the stack is read on a helper thread with a time limit (if reading blocks on something the frozen thread
        /// holds, we give up), and the thread is always resumed. This only runs after 5 s without a single frame.
        /// </summary>
        private static string MainStack()
        {
            Thread main = _mainThread;
            if (main == null) return "stack capture failed: main thread unknown";
            string result = null;
            Exception error = null;
#pragma warning disable 618 // Suspend/Resume and StackTrace(Thread) are obsolete but the only option on .NET 3.5 Mono
            bool suspended = false;
            try
            {
                main.Suspend();
                suspended = true;
                var reader = new Thread(() =>
                {
                    try { result = new StackTrace(main, false).ToString(); }
                    catch (Exception e) { error = e; }
                }) { IsBackground = true, Name = "HmmReborn.StackReader" };
                reader.Start();
                if (!reader.Join(2000)) error = new TimeoutException("reading the stack took too long");
            }
            catch (Exception e) { error = e; }
            finally
            {
                if (suspended)
                {
                    try { main.Resume(); } catch { }
                }
            }
#pragma warning restore 618
            if (result != null) return result;
            return "stack capture failed: " + (error == null ? "unknown" : error.Message);
        }
    }
}
