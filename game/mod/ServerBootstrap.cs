using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HeavyMetalMachines;
using HeavyMetalMachines.CharacterSelection.Server;
using HeavyMetalMachines.Frontend;
using HeavyMetalMachines.Localization;
using HeavyMetalMachines.Server;
using Pocketverse;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HmmReborn
{
    /// <summary>
    /// Turns the shipped client's starter scene into a headless match server at runtime. The developer's server scene
    /// (MainServer) was never shipped, but its project-context prefab and every server class were. Before Zenject
    /// installs the starter scene we swap the network role, add the server-only hub components, remove client UI, park
    /// the client states and build the server state chain plus its scene installers. Server only.
    /// The order of the steps below was found by trial against the Steam build; keep it.
    /// </summary>
    public static class ServerBootstrap
    {
        private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const string DeferredName = "HmmReborn_ServerComponents";

        private static bool _rewired;
        private static GameObject _deferred;

        /// <summary>From the first of SceneContext/HMMHub/StateMachine.Awake that finds the hub.</summary>
        public static void TryRewire(object caller)
        {
            if (!Entry.ServerMode || _rewired) return;
            string callerName = caller == null ? "?" : caller.GetType().Name;
            HMMHub hub = UnityEngine.Object.FindObjectOfType<HMMHub>();
            if (hub == null)
            {
                Log.Info("RewirePrefix from " + callerName + ": no hub yet (scene=" + SceneManager.GetActiveScene().name + ")");
                return;
            }
            // Exactly once, even when a step below throws (a half rewire must not be repeated by the next Awake).
            _rewired = true;
            Scene scene = hub.gameObject.scene;
            Log.Info("Rewire triggered by " + callerName + ".Awake in scene " + scene.name);

            SwapNetworkRole(hub);
            AddServerComponents(hub);
            StripClientObjects(hub, scene);
            StateMachine machine;
            ServerStates states = BuildStates(hub, scene, out machine);
            InstallSceneInstallers(scene, machine, states);
        }

        // ------------------------------------------------------------------ 1. network role

        private static void SwapNetworkRole(HMMHub hub)
        {
            NetworkServer server = hub.gameObject.AddComponent<NetworkServer>();
            hub.Net = server;
            NetworkClient client = hub.gameObject.GetComponent<NetworkClient>();
            if (client != null) UnityEngine.Object.DestroyImmediate(client);
            Log.Info("hub: NetworkClient -> NetworkServer");
        }

        // ------------------------------------------------------------------ 2. server-only hub components

        private static void AddServerComponents(HMMHub hub)
        {
            if (hub.OldAfkController == null)
            {
                hub.OldAfkController = hub.gameObject.AddComponent<AFKController>();
                Log.Info("hub: added AFKController");
            }

            // These need an initialised hub in Awake. The holder is inactive before anything is added, so their Awake
            // waits until ActivateDeferred (HMMHub.Start).
            _deferred = new GameObject(DeferredName);
            _deferred.SetActive(false);
            _deferred.transform.SetParent(hub.transform, false);
            if (hub.BotAIHub == null) hub.BotAIHub = AddDeferred<HeavyMetalMachines.BotAI.BotAIHub>("BotAIHub");
            if (hub.ScrapBank == null) hub.ScrapBank = AddDeferred<HeavyMetalMachines.Bank.ScrapBank>("ScrapBank");
            if (hub.SensorController == null) hub.SensorController = AddDeferred<HeavyMetalMachines.SensorSystem.HMMSensorController>("SensorController");

            // Bindings shared with the client read services from Hub.ClientApi; the real server only created it when it
            // connected to the backend. An idle one is enough; its BaseUrl comes once the config is injected.
            if (hub.ClientApi == null)
            {
                hub.ClientApi = new ClientAPI.SwordfishClientApi(false);
                Log.Info("hub: created idle SwordfishClientApi");
            }

            LogNullReferences(hub);
        }

        private static T AddDeferred<T>(string field) where T : Component
        {
            T c = _deferred.AddComponent<T>();
            Log.Info("hub: added " + typeof(T).Name + " as " + field + " (deferred)");
            return c;
        }

        /// <summary>Diagnostic only: every Unity reference on the hub that is still empty.</summary>
        private static void LogNullReferences(HMMHub hub)
        {
            var missing = new List<string>();
            for (Type t = hub.GetType(); t != null && t != typeof(MonoBehaviour); t = t.BaseType)
            {
                foreach (FieldInfo f in t.GetFields(AnyInstance | BindingFlags.DeclaredOnly))
                {
                    if (!typeof(UnityEngine.Object).IsAssignableFrom(f.FieldType)) continue;
                    var v = f.GetValue(hub) as UnityEngine.Object;
                    if (v == null) missing.Add(f.FieldType.Name + " " + f.Name);
                }
            }
            Log.Info("hub null references: " + string.Join(", ", missing.ToArray()));
        }

        // ------------------------------------------------------------------ 3. client-only objects

        private static readonly string[] ClientOnlyComponents =
        {
            "SwordfishStore",
            "HeavyMetalMachines.Frontend.HudWindowManager",
            "HeavyMetalMachines.Counselor.ClientCounselorController",
            "HeavyMetalMachines.Frontend.CursorManager",
            "HeavyMetalMachines.Audio.Music.MusicManager",
        };

        private static void StripClientObjects(HMMHub hub, Scene scene)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root != null && root.name == "UI Root (2D)")
                {
                    Log.Info("destroying client-only root: UI Root (2D)");
                    UnityEngine.Object.DestroyImmediate(root);
                }
            }
            Transform plotKids = hub.transform.Find("PlotKids_Controllers");
            if (plotKids != null)
            {
                Log.Info("destroying client-only hub child: PlotKids_Controllers");
                UnityEngine.Object.DestroyImmediate(plotKids.gameObject);
            }
            foreach (string name in ClientOnlyComponents)
            {
                Type t = FindType(name);
                if (t == null) { Log.Error("type not found: " + name); continue; }
                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    if (root == null) continue;
                    foreach (Component c in root.GetComponentsInChildren(t, true))
                    {
                        if (c == null) continue;
                        Log.Info("destroying client-only component " + name + " on " + c.gameObject.name);
                        UnityEngine.Object.DestroyImmediate(c);
                    }
                }
            }
        }

        // ------------------------------------------------------------------ 4. state machine

        private sealed class ServerStates
        {
            public ServerFinish Finish;
            public ServerGame Game;
            public LoadingState Loading;
            public PickModeServerSetup Pick;
            public CharacterSelectionServerState Selection;
            public ServerStartup Startup;
        }

        private static ServerStates BuildStates(HMMHub hub, Scene scene, out StateMachine machine)
        {
            machine = UnityEngine.Object.FindObjectOfType<StateMachine>();
            if (machine == null)
                machine = Resources.FindObjectsOfTypeAll<StateMachine>().FirstOrDefault(m => m.gameObject.scene == scene);
            if (machine == null) throw new InvalidOperationException("no StateMachine in the starter scene");

            // Park the client states on an inactive holder moved out of the scene (DontDestroyOnLoad), so the scene's
            // SceneContext never injects them (they need client-only bindings).
            var parking = new GameObject("HmmReborn_ClientStates");
            parking.SetActive(false);
            var parked = new List<string>();
            foreach (GameState s in machine.GetComponentsInChildren<GameState>(true))
            {
                s.transform.SetParent(parking.transform, false);
                parked.Add(s.gameObject.name);
            }
            UnityEngine.Object.DontDestroyOnLoad(parking);
            Log.Info("parked client states: " + string.Join(", ", parked.ToArray()));

            // Creation order matters: it is the order their Awakes can run later.
            var st = new ServerStates();
            st.Finish = NewState<ServerFinish>(machine, "ServerFinish", GameState.GameStateKind.GameWrapUp);
            st.Game = NewState<ServerGame>(machine, "ServerGame", GameState.GameStateKind.Game);
            st.Game.GameOver = st.Finish;
            st.Loading = NewState<LoadingState>(machine, "ServerLoading", GameState.GameStateKind.Loading);
            st.Loading.gameState = st.Game;
            st.Pick = NewState<PickModeServerSetup>(machine, "PickModeServerSetup", GameState.GameStateKind.Pick);
            st.Pick.loadingState = st.Loading;
            st.Selection = NewState<CharacterSelectionServerState>(machine, "CharacterSelectionServer", GameState.GameStateKind.Pick);
            st.Selection.gameObject.AddComponent<CharacterSelectionServerBehaviour>();
            st.Startup = NewState<ServerStartup>(machine, "ServerStartup", GameState.GameStateKind.Stater);
            st.Startup.ServerGameState = st.Game;
            st.Startup.ServerLoadingState = st.Loading;
            st.Startup.Relay = hub.gameObject.AddComponent<ServerRelay>();
            SetField(st.Startup, "_swordfishServices", FindSwordfishServices());

            machine.First = st.Startup;
            Log.Info("server states built; First=ServerStartup");
            return st;
        }

        /// <summary>
        /// The startup state talks to the services object for the match bookkeeping. Take the active one; failing that
        /// any loaded instance (it may sit on an inactive object). It can stay null: offline the startup copes without it.
        /// </summary>
        private static HeavyMetalMachines.Swordfish.SwordfishServices FindSwordfishServices()
        {
            var active = UnityEngine.Object.FindObjectOfType<HeavyMetalMachines.Swordfish.SwordfishServices>();
            if (active != null) return active;
            var any = Resources.FindObjectsOfTypeAll<HeavyMetalMachines.Swordfish.SwordfishServices>();
            if (any != null && any.Length > 0) return any[0];
            Log.Info("no SwordfishServices found; ServerStartup runs without one");
            return null;
        }

        private static T NewState<T>(StateMachine machine, string name, GameState.GameStateKind kind) where T : GameState
        {
            var go = new GameObject(name);
            go.SetActive(false);
            go.transform.SetParent(machine.transform, false);
            T state = go.AddComponent<T>();
            state.StateKind = kind;
            state.SceneReference = string.Empty; // no scene to load for a server state
            return state;
        }

        // ------------------------------------------------------------------ 5. scene installers

        private static void InstallSceneInstallers(Scene scene, StateMachine machine, ServerStates st)
        {
            Zenject.SceneContext context = UnityEngine.Object.FindObjectsOfType<Zenject.SceneContext>()
                .FirstOrDefault(c => c.gameObject.scene == scene);
            if (context == null) { Log.Error("no SceneContext in starter scene"); return; }

            List<Zenject.MonoInstaller> list = (context.Installers ?? Enumerable.Empty<Zenject.MonoInstaller>())
                .Where(i => !(i is ClientStateMachineInstaller)).ToList();

            var holder = new GameObject("HmmReborn_ServerInstallers");
            holder.SetActive(false);
            holder.transform.SetParent(context.transform, false);

            var stateInstaller = holder.AddComponent<ServerStateMachineInstaller>();
            SetField(stateInstaller, "_stateMachine", machine);
            SetField(stateInstaller, "_loadingState", st.Loading);
            var pickInstaller = holder.AddComponent<CharacterSelectionMainServerInstaller>();
            SetField(pickInstaller, "_legacyServerPickState", st.Pick);
            SetField(pickInstaller, "_characterSelectionServerState", st.Selection);
            list.Add(stateInstaller);
            list.Add(pickInstaller);
            list.Add(holder.AddComponent<HeavyMetalMachines.Infra.DependencyInjection.Installers.ServerApplicationInstaller>());
            list.Add(holder.AddComponent<ServerCompetitiveModeInstaller>());
            list.Add(holder.AddComponent<HeavyMetalMachines.Infra.DependencyInjection.Installers.Arena.ArenaModifierInstaller>());

            // Activate the holder first, then hand the list over (the order the server was proven to start with).
            holder.SetActive(true);
            context.Installers = list;
            Log.Info("scene installers: " + string.Join(", ", list.Select(i => i == null ? "null" : i.GetType().Name).ToArray()));
        }

        // ------------------------------------------------------------------ HMMHub.Start

        /// <summary>The hub is initialised and the config injected: wake the deferred components.</summary>
        public static void ActivateDeferred()
        {
            if (!Entry.ServerMode || _deferred == null || _deferred.activeSelf) return;
            _deferred.SetActive(true);
            HMMHub hub = GameHubBehaviour.Hub;
            string url = null;
            if (hub != null && hub.ClientApi != null && hub.Config != null)
            {
                url = hub.Config.GetValue(ConfigAccess.SFBaseUrl);
                hub.ClientApi.BaseUrl = url;
            }
            Log.Info("activated deferred server components; ClientApi.BaseUrl=" + url);
            LogArenas(hub);
        }

        // ArenaConfig and the index lookup are marked obsolete, but the index is exactly what ArenaIndex means.
#pragma warning disable 612, 618
        /// <summary>For humans choosing ArenaIndex: every arena with its index, scene and flags.</summary>
        private static void LogArenas(HMMHub hub)
        {
            try
            {
                if (hub == null || hub.ArenaConfig == null) return;
                var parts = new List<string>();
                int n = hub.ArenaConfig.GetNumberOfArenas();
                for (int i = 0; i < n; i++)
                {
                    var a = hub.ArenaConfig.GetArenaByIndex(i);
                    if (a == null) continue;
                    string flags = (a.IsTutorial ? ", tutorial" : "") + (a.IsCustomOnly ? ", custom" : "") + (a.IsOnCheatsEnabledOnly ? ", cheats" : "");
                    parts.Add(i + "=" + Language.Get(a.DraftName, TranslationContext.MainMenuGui) + "(" + a.SceneName + flags + ")");
                }
                Log.Info("arenas: " + string.Join(", ", parts.ToArray()));
            }
            catch (Exception e) { Log.Error("arena list failed: " + e.Message); }
        }
#pragma warning restore 612, 618

        // ------------------------------------------------------------------ helpers

        /// <summary>A missing private field means the game changed: fail loudly (the hook logs "Rewire failed").</summary>
        private static void SetField(object target, string name, object value)
        {
            FieldInfo f = null;
            for (Type t = target.GetType(); t != null && f == null; t = t.BaseType)
                f = t.GetField(name, AnyInstance | BindingFlags.DeclaredOnly);
            if (f == null) throw new MissingFieldException(target.GetType().FullName, name);
            f.SetValue(target, value);
        }

        internal static Type FindType(string fullName)
        {
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    Type t = a.GetType(fullName, false);
                    if (t != null) return t;
                }
                catch { }
            }
            return null;
        }
    }
}
