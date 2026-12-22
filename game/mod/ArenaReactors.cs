using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using HeavyMetalMachines;
using HeavyMetalMachines.Combat;
using HeavyMetalMachines.Infra.Context;
using HeavyMetalMachines.Match;
using Pocketverse;
using UnityEngine;

namespace HmmReborn
{
    /// <summary>
    /// Custom arena mode (--reborn-reactors): spawns 3 destroyable/capturable Reactors (EMP, Shock, Corrosive)
    /// around the arena center during BombDelivery. Destroying a reactor applies a short area-of-effect status debuff
    /// to nearby enemy cars using the game's native StatusKind modifiers:
    /// - EMP: Disarmed + Jammed (blocks weapons & gadgets for 2.5s)
    /// - Shock: Oiled + Blind (dizzy / loss of control & vision for 2.0s)
    /// - Corrosive: HpUnhealable + SpeedBoostDisarmed (anti-heal & no nitro for 3.5s)
    /// On: the API's Game:Reactors. The match server gets --reborn-reactors and is the only one that applies the
    /// effects; the players' game learns it from GET /launcher ("reactors") and runs the same capture math on the cars
    /// it sees, so a reactor disappears and comes back on everyone's screen without a network message of its own.
    /// </summary>
    public class ArenaReactors : MonoBehaviour
    {
        public enum ReactorKind { Emp, Shock, Corrosive }

        private class ReactorNode
        {
            public ReactorKind Kind;
            public string Name;
            public string EffectText; // shown in chat to who was hit
            public string AssetFile;
            public Color GlowColor;
            public StatusKind Status;
            public float Duration;
            public Vector3 Offset;

            public float Hp = MaxHp;
            public float RespawnTimer;
            public GameObject Root;
            public GameObject Core;
            public GameObject Billboard;
            public GameObject Progress;
            public Light Light;
        }

        private const float MaxHp = 600f;
        private const float CaptureRadius = 13f;
        private const float CaptureDps = 280f; // one car alone: ~2.1 s; each extra car +35%
        private const float EffectRadius = 38f;
        private const float RespawnSeconds = 75f;

        private readonly List<ReactorNode> _nodes = new List<ReactorNode>();
        private Vector3 _arenaOrigin;
        private bool _spawned;
        private float _lastTime;
        // Server: from its command line. Players: asked to the API once per game start (null = not answered yet).
        private static bool? _enabled;

        public static void Attach(HMMHub hub)
        {
            if (Entry.ServerMode && !Entry.Reactors) return;
            if (Entry.Headless && !Entry.ServerMode) return;
            if (hub.GetComponent<ArenaReactors>() == null) hub.gameObject.AddComponent<ArenaReactors>();
            if (Entry.ServerMode) { _enabled = true; Log.Info("arena reactors enabled (--reborn-reactors)"); }
        }

        private void Start()
        {
            if (!Entry.ServerMode && _enabled == null) StartCoroutine(AskApi());
        }

        /// <summary>Players: is the reactors mode on? (GET /launcher, public). Off when the API can't be reached.</summary>
        private IEnumerator AskApi()
        {
            UnityEngine.Networking.UnityWebRequest req = null;
            try { req = ArenaHubStore.Begin("GET", "/launcher"); }
            catch (Exception e) { Log.Info("arena reactors: no API (" + e.Message + ")"); _enabled = false; yield break; }
            using (req)
            {
                yield return req.SendWebRequest();
                string text = null;
                try { text = ArenaHubStore.Finish(req); } catch (Exception e) { Log.Info("arena reactors: " + e.Message); }
                _enabled = text != null && text.Replace(" ", "").IndexOf("\"reactors\":true", StringComparison.OrdinalIgnoreCase) >= 0;
                Log.Info("arena reactors " + (_enabled == true ? "on (server)" : "off"));
            }
        }

        private void Update()
        {
            if (_enabled != true) return;
            HMMHub hub = GameHubBehaviour.Hub;
            if (hub == null || hub.Players == null || hub.State.Current == null) return;
            if (hub.State.Current.StateKind != GameState.GameStateKind.Game)
            {
                if (_spawned) ClearNodes();
                return;
            }
            if (hub.BombManager == null || hub.BombManager.CurrentBombGameState != BombScoreboardState.BombDelivery)
                return;

            try
            {
                if (!_spawned) SpawnAll(hub);
                float now = Time.unscaledTime;
                float dt = _lastTime > 0f ? Mathf.Min(0.25f, now - _lastTime) : 0.016f;
                _lastTime = now;
                TickNodes(hub, dt);
            }
            catch (Exception e)
            {
                Log.Error("arena reactors tick failed: " + e);
            }
        }

        private void SpawnAll(HMMHub hub)
        {
            _arenaOrigin = hub.BombManager.BombMovement != null
                ? hub.BombManager.BombMovement.transform.position
                : Vector3.zero;

            _nodes.Clear();
            _nodes.Add(new ReactorNode
            {
                Kind = ReactorKind.Emp,
                Name = "Reator EMP",
                AssetFile = "reactor-emp.png",
                GlowColor = new Color(0.15f, 0.85f, 1f),
                Status = StatusKind.Disarmed | StatusKind.Jammed,
                Duration = 2.5f,
                EffectText = "sem armas e sem habilidades",
                Offset = new Vector3(0f, 0f, 34f),
            });
            _nodes.Add(new ReactorNode
            {
                Kind = ReactorKind.Shock,
                Name = "Reator de Choque",
                AssetFile = "reactor-shock.png",
                GlowColor = new Color(0.85f, 0.25f, 1f),
                Status = StatusKind.Oiled | StatusKind.Blind,
                Duration = 2.0f,
                EffectText = "tonto e sem visão",
                Offset = new Vector3(-30f, 0f, -24f),
            });
            _nodes.Add(new ReactorNode
            {
                Kind = ReactorKind.Corrosive,
                Name = "Reator Corrosivo",
                AssetFile = "reactor-corrosive.png",
                GlowColor = new Color(0.35f, 1f, 0.25f),
                Status = StatusKind.HpUnhealable | StatusKind.SpeedBoostDisarmed,
                Duration = 3.5f,
                EffectText = "sem cura e sem nitro",
                Offset = new Vector3(30f, 0f, -24f),
            });

            // Marked first: a failure while drawing must not make Update spawn them again every frame.
            _spawned = true;
            foreach (ReactorNode n in _nodes)
            {
                if (Entry.Headless) continue;
                try { BuildVisual(n); }
                catch (Exception e)
                {
                    Log.Error($"reactor visual failed ({n.Name}): {e.Message}");
                    if (n.Root != null) Destroy(n.Root);
                    n.Root = null; n.Core = null; n.Billboard = null; n.Light = null;
                }
            }
            _lastTime = Time.unscaledTime;
            Log.Info($"arena reactors spawned around {_arenaOrigin}");
        }

        private void TickNodes(HMMHub hub, float dt)
        {
            foreach (ReactorNode n in _nodes)
            {
                Vector3 pos = _arenaOrigin + n.Offset;

                if (n.RespawnTimer > 0f)
                {
                    n.RespawnTimer = Mathf.Max(0f, n.RespawnTimer - dt);
                    if (n.RespawnTimer <= 0f)
                    {
                        n.Hp = MaxHp;
                        SetActiveVisual(n, true);
                        Log.Info($"reactor respawned: {n.Name}");
                    }
                    continue;
                }

                if (n.Billboard != null && Camera.main != null)
                    n.Billboard.transform.rotation = Camera.main.transform.rotation;
                if (n.Core != null)
                    n.Core.transform.Rotate(0f, 55f * dt, 0f, Space.Self);

                // Count alive cars (the players' game sees the same cars and runs the same math, for the visuals) contesting within CaptureRadius
                int redCount = 0, blueCount = 0;
                foreach (PlayerData p in hub.Players.PlayersAndBots)
                {
                    CombatObject c = GetAliveCombat(p);
                    if (c == null) continue;
                    float dist = Vector3.Distance(c.transform.position, pos);
                    if (dist > CaptureRadius) continue;
                    if (c.Team == TeamKind.Red) redCount++;
                    else if (c.Team == TeamKind.Blue) blueCount++;
                }

                // Uncontested team damages/overloads the reactor
                TeamKind? attackerTeam = null;
                int attackers = 0;
                if (redCount > 0 && blueCount == 0) { attackerTeam = TeamKind.Red; attackers = redCount; }
                else if (blueCount > 0 && redCount == 0) { attackerTeam = TeamKind.Blue; attackers = blueCount; }

                if (attackerTeam.HasValue)
                {
                    float mult = 1f + 0.35f * (attackers - 1);
                    n.Hp -= CaptureDps * mult * dt;
                    if (n.Hp <= 0f)
                    {
                        TriggerExplosion(hub, n, pos, attackerTeam.Value);
                    }
                }
                else if (n.Hp < MaxHp && redCount == 0 && blueCount == 0)
                {
                    n.Hp = Mathf.Min(MaxHp, n.Hp + 120f * dt);
                }
                ShowProgress(n);
            }
        }

        private static void TriggerExplosion(HMMHub hub, ReactorNode n, Vector3 pos, TeamKind attackerTeam)
        {
            n.Hp = 0f;
            n.RespawnTimer = RespawnSeconds;
            SetActiveVisual(n, false);

            if (!Entry.ServerMode) // players: only the visual changes; the server applies the effect
            {
                Log.Info($"reactor destroyed (visual): {n.Name} by {attackerTeam}");
                return;
            }

            TeamKind victimTeam = attackerTeam == TeamKind.Red ? TeamKind.Blue : TeamKind.Red;
            int hitCount = 0;
            try
            {
                string team = attackerTeam == TeamKind.Blue ? "Azul" : "Vermelho";
                CarSwap.SayAll(hub.Chat, $"[ffcc00]{n.Name} ativado pelo time {team}! Inimigos perto ficam {n.EffectText} por {n.Duration:0.#}s.[-]");
            }
            catch (Exception e) { Log.Error("reactor chat failed: " + e.Message); }

            foreach (PlayerData p in hub.Players.PlayersAndBots)
            {
                CombatObject c = GetAliveCombat(p);
                if (c == null || c.Team != victimTeam || c.Controller == null) continue;
                if (Vector3.Distance(c.transform.position, pos) > EffectRadius) continue;

                var info = new ModifierInfo
                {
                    Effect = EffectKind.None,
                    Status = n.Status,
                    LifeTime = n.Duration,
                    Amount = 0f,
                };
                c.Controller.AddModifier(new ModifierData(info), null, -1, false);
                hitCount++;
                if (!p.IsBot)
                {
                    try { CarSwap.Say(hub.Chat, p, $"[ffcc00]Você foi atingido pelo {n.Name}: {n.EffectText} por {n.Duration:0.#}s![-]"); }
                    catch (Exception e) { Log.Error("reactor chat failed: " + e.Message); }
                }
            }

            Log.Info($"reactor destroyed: {n.Name} by {attackerTeam} -> applied {n.Status} ({n.Duration}s) to {hitCount} {victimTeam} cars");
        }

        private static CombatObject GetAliveCombat(PlayerData p)
        {
            if (p == null || p.CharacterInstance == null) return null;
            CombatObject c = p.CharacterInstance.GetBitComponent<CombatObject>();
            if (c == null || c.Data == null || !c.IsAlive() || c.Data.HP <= 0f) return null;
            return c;
        }

        // The game's build strips most built-in shaders ("Standard", "Unlit/Texture" are gone: a primitive's default
        // material draws magenta). These are always shipped for sprites and UI.
        private static Shader _shader;
        private static bool _shaderSearched;
        private static Shader VisualShader()
        {
            if (_shaderSearched) return _shader;
            _shaderSearched = true;
            foreach (string name in new[] { "Sprites/Default", "UI/Default", "Unlit/Color", "Legacy Shaders/Diffuse" })
            {
                _shader = Shader.Find(name);
                if (_shader != null) break;
            }
            Log.Info("arena reactors: shader " + (_shader != null ? _shader.name : "none (no visuals)"));
            return _shader;
        }

        private static GameObject Part(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 scale, Material mat)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            var col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);
            var rend = go.GetComponent<Renderer>();
            if (rend != null) { rend.sharedMaterial = mat; rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; }
            return go;
        }

        private void BuildVisual(ReactorNode n)
        {
            Shader shader = VisualShader();
            if (shader == null) return; // no shader that draws: better nothing than magenta

            var root = new GameObject("HmmReactor_" + n.Kind);
            root.transform.position = _arenaOrigin + n.Offset;
            n.Root = root;

            // Capture area on the ground: a flat translucent disc of CaptureRadius.
            var ring = new Color(n.GlowColor.r, n.GlowColor.g, n.GlowColor.b, 0.22f);
            Part(PrimitiveType.Cylinder, "Area", root.transform, new Vector3(0f, 0.15f, 0f),
                new Vector3(CaptureRadius * 2f, 0.01f, CaptureRadius * 2f), new Material(shader) { color = ring });
            var fill = new Color(n.GlowColor.r, n.GlowColor.g, n.GlowColor.b, 0.6f);
            n.Progress = Part(PrimitiveType.Cylinder, "Progress", root.transform, new Vector3(0f, 0.2f, 0f),
                new Vector3(0.01f, 0.012f, 0.01f), new Material(shader) { color = fill });
            n.Progress.SetActive(false);

            var lightGo = new GameObject("GlowLight");
            lightGo.transform.SetParent(root.transform, false);
            lightGo.transform.localPosition = new Vector3(0f, 4f, 0f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = n.GlowColor;
            light.range = 22f;
            light.intensity = 2.6f;
            n.Light = light;

            // The reactor itself: its picture (transparent background) facing the camera, standing on the ground.
            Texture2D tex = LoadEmbeddedTexture(n.AssetFile);
            if (tex != null)
            {
                tex.wrapMode = TextureWrapMode.Clamp;
                var iconMat = new Material(shader) { mainTexture = tex, color = Color.white };
                n.Billboard = Part(PrimitiveType.Quad, "Reactor", root.transform, new Vector3(0f, 5f, 0f), new Vector3(10f, 10f, 1f), iconMat);
            }
            else
            {
                n.Core = Part(PrimitiveType.Sphere, "Core", root.transform, new Vector3(0f, 2.8f, 0f), new Vector3(3f, 3f, 3f), new Material(shader) { color = n.GlowColor });
            }
        }

        /// <summary>Capture progress: a brighter disc grows from the center as the reactor loses HP.</summary>
        private static void ShowProgress(ReactorNode n)
        {
            if (n.Progress == null) return;
            float f = Mathf.Clamp01(1f - n.Hp / MaxHp);
            bool show = f > 0.01f;
            if (n.Progress.activeSelf != show) n.Progress.SetActive(show);
            if (show) n.Progress.transform.localScale = new Vector3(CaptureRadius * 2f * f, 0.012f, CaptureRadius * 2f * f);
        }

        private static void SetActiveVisual(ReactorNode n, bool active)
        {
            if (n.Root != null) n.Root.SetActive(active);
        }

        private static Texture2D LoadEmbeddedTexture(string file)
        {
            try
            {
                using (Stream s = typeof(ArenaReactors).Assembly.GetManifestResourceStream("HmmReborn.reactors." + file))
                {
                    if (s == null) return null;
                    byte[] data = new byte[s.Length];
                    int read = 0;
                    while (read < data.Length)
                    {
                        int r = s.Read(data, read, data.Length - read);
                        if (r <= 0) break;
                        read += r;
                    }
                    var t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    ImageConversion.LoadImage(t, data);
                    return t;
                }
            }
            catch
            {
                return null;
            }
        }

        private void ClearNodes()
        {
            foreach (ReactorNode n in _nodes)
            {
                if (n.Root != null) Destroy(n.Root);
            }
            _nodes.Clear();
            _spawned = false;
        }
    }
}
