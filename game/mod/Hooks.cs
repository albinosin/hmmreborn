using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;
using HeavyMetalMachines;
using HeavyMetalMachines.BotAI;
using HeavyMetalMachines.Utils.Bezier;
using Pocketverse;

namespace HmmReborn
{
    /// <summary>
    /// Hooks the patcher splices into both the players' game and the match server. The patcher finds these methods by
    /// name, so names and signatures are a contract with game/patcher. Client-only and server-only hooks live in
    /// Hooks.Client.cs and Hooks.Server.cs.
    /// </summary>
    public static partial class Hooks
    {
        // ------------------------------------------------------------------ forwarders

        // Start of NetworkClient.OpenConnection / NetworkServer.StartServer: raise the timeout, never skip.
        public static bool NetTimeoutApply() => NetTimeout.Apply();

        public static float ScriptCooldown(float cooldown, object context) => Cooldowns.ScriptCooldown(cooldown, context);
        public static float ScaleAcceleration(float accel, object movement) => CarStats.ScaleAcceleration(accel, movement);
        public static float LevelHpMax(float level, object combatData) => CarStats.LevelHpMax(level, combatData);
        public static float ScaleDamage(float amount, object mod, object causer) => CarStats.ScaleDamage(amount, mod, causer);

        public static void CleanPathNodes(object nodes) => BotPath.Clean(nodes);

        public static void FixBombPath(object apd, object nodes, object data) =>
            BotNavGen.FixBombPath(apd as ApproximatedPathDistance, nodes as List<BotAINode>, data as ApproximatedPathDistanceData);

        // ------------------------------------------------------------------ server bootstrap

        // Argument of RedirectProjectContext.FindProjectContext: the server always takes the MainServer project context.
        public static string MapProjectContextScene(string sceneName)
        {
            if (!Entry.ServerMode) return sceneName;
            Log.Info("FindProjectContext(" + sceneName + ") -> MainServer");
            return "MainServer";
        }

        // Start of SceneContext.Awake, HMMHub.Awake and StateMachine.Awake: whichever runs first rewires the scene.
        public static void BeforeAwake(object self)
        {
            if (!Entry.ServerMode) return;
            try { ServerBootstrap.TryRewire(self); }
            catch (Exception e) { Log.Error("Rewire failed: " + e); }
        }

        // Replaces DiContainer.Inject(item) in LazyInstanceInjector.LazyInjectAll.
        public static void SafeInject(Zenject.DiContainer container, object item)
        {
            if (!Entry.ServerMode)
            {
                container.Inject(item);
                return;
            }
            // A server assembled from the client scene misses some bindings. Report each failure and keep injecting the
            // rest, so one run shows everything that is missing instead of stopping at the first.
            try { container.Inject(item); }
            catch (Exception e)
            {
                string msg = e is Zenject.ZenjectException ? e.Message : e.ToString();
                msg = msg ?? "";
                int cut = msg.IndexOf("Object graph", StringComparison.Ordinal);
                if (cut > 0) msg = msg.Substring(0, cut);
                msg = msg.Trim();
                if (msg.Length > 3000) msg = msg.Substring(0, 3000);
                Log.Error("inject failed for " + (item == null ? "null" : item.GetType().FullName) + ": " + msg);
            }
        }

        // ------------------------------------------------------------------ states and hub

        // Start of GameState.EnableState.
        public static void StateEnabled(object state)
        {
            try
            {
                var obj = state as UnityEngine.Object;
                Log.Info("STATE +" + (obj != null ? obj.name : "?") + " (" + (state == null ? "null" : state.GetType().Name) + ")");
            }
            catch { }

            Step("score target", ApplyScoreTarget);
            if (state is HeavyMetalMachines.Frontend.LoadingState) Step("car swap reset", CarSwap.OnLoadingStarted);
            Step("match end", () => MatchEnd.OnState(state));
            Step("store state", () => ArenaHubStore.OnState(state));
            if (state != null && state.GetType().Name.IndexOf("MainMenu", StringComparison.Ordinal) >= 0)
                Step("custom lobby menu", CustomLobby.OnMenu);
        }

        // The same override the game's tutorial uses for its own score.
        private static void ApplyScoreTarget()
        {
            if (Entry.ScoreTarget <= 0) return;
            HMMHub hub = GameHubBehaviour.Hub;
            var rules = hub == null || hub.BombManager == null ? null : hub.BombManager.Rules;
            if (rules == null || rules.BombScoreTarget == Entry.ScoreTarget) return;
            rules.BombScoreTarget = Entry.ScoreTarget;
            Log.Info("BombScoreTarget = " + Entry.ScoreTarget);
        }

        // Start of HMMHub.Start.
        public static void HubStart(object hubObj)
        {
            var hub = hubObj as HMMHub;
            if (Entry.ServerMode) Step("deferred server components", ServerBootstrap.ActivateDeferred);
            Step("hide windows", Entry.HideOwnWindows);
            if (hub == null) return;
            Step("watchdog", () => Watchdog.Attach(hub));
            Step("car swap", () => CarSwap.Attach(hub));
            Step("cosmetic mods", () => CosmeticMods.Attach(hub));
            Step("repair", () => OutOfCombatRepair.Attach(hub));
            Step("reactors", () => ArenaReactors.Attach(hub));
            Step("shop window", () => ShopWindow.Attach(hub));
            Step("match end", () => MatchEnd.Attach(hub));
            Step("skin list", () => CarChoice.WriteSkinListOnce(hub));
        }

        private static void Step(string what, Action a)
        {
            try { a(); }
            catch (Exception e) { Log.Error(what + " failed: " + e); }
        }

        // ------------------------------------------------------------------ small fixed hooks

        // Start of WindowsGameQuitHandler.Quit (reason as int) and ServerEmergencyQuit.Quit (-1).
        public static void LogQuit(int reason) =>
            Log.Info("QUIT requested reason=" + reason + " stack:" + Environment.NewLine + new StackTrace(1, false));

        // Start of StudioSystemExtensions.Initialize: no audio device for servers and muted test clients.
        public static void BeforeFmodInit(FMOD.Studio.System studio)
        {
            if (!Entry.Mute) return;
            try
            {
                FMOD.System core;
                FMOD.RESULT got = studio.getCoreSystem(out core);
                FMOD.RESULT set = core.setOutput(FMOD.OUTPUTTYPE.NOSOUND);
                Log.Info("FMOD muted (getCoreSystem=" + got + ", setOutput=" + set + ")");
            }
            catch (Exception e) { Log.Error("FMOD mute failed: " + e.Message); }
        }

        // WindowsPlatform.CheckSingleApplicationInstance: skipped and reported as passed, so servers and test clients
        // can share one PC.
        public static bool SkipSingleInstanceCheck() => true;

        // ScreenResolutionController.Awake and UnityInterface.GetDedicatedVideoMemorySize need a GPU.
        public static bool SkipWhenHeadless() => Entry.Headless;

        // ------------------------------------------------------------------ trace builds

        private const int TraceSize = 256;
        private static readonly string[] TraceRing = new string[TraceSize];
        private static int _traceNext;
        private static int _traceCount;
        private static int _traceThread = -1;

        /// <summary>Start of every instrumented game method (only in trace builds of the patcher).</summary>
        public static void Trace(string method)
        {
            int me = Thread.CurrentThread.ManagedThreadId;
            if (_traceThread == -1) Interlocked.CompareExchange(ref _traceThread, me, -1);
            if (_traceThread != me) return; // the ring only follows the main thread
            lock (TraceRing)
            {
                TraceRing[_traceNext] = method;
                _traceNext = (_traceNext + 1) % TraceSize;
                if (_traceCount < TraceSize) _traceCount++;
            }
        }

        /// <summary>The most recent traced methods, oldest first; empty when the build is not instrumented.</summary>
        public static string DumpTrace()
        {
            var sb = new StringBuilder();
            lock (TraceRing)
            {
                int start = (_traceNext - _traceCount + TraceSize) % TraceSize;
                for (int i = 0; i < _traceCount; i++)
                    sb.Append("  ").Append(TraceRing[(start + i) % TraceSize]).Append('\n');
            }
            return sb.ToString();
        }
    }
}
