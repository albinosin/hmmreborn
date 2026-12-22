using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using FMod;
using HeavyMetalMachines;
using HeavyMetalMachines.Match;
using HeavyMetalMachines.VFX;
using Pocketverse;
using UnityEngine;

namespace HmmReborn
{
    /// <summary>
    /// Sound replacement for cosmetic mods. Every sound of the game goes through three static methods of
    /// FMod.FMODAudioManager (verified: nothing else creates FMOD event instances):
    /// - PlayAtVolume(asset, Transform, volume, ignoreCleanup): events that follow an object and may loop (engine,
    ///   voice lines, gadget effects). The original event still plays, at volume 0, so the game keeps its handle and
    ///   decides when the sound ends; our clip loops while that muted event lives and stops when it stops.
    /// - PlayAtVolume(asset, Vector3, volume) and PlayOneShotAt(asset, Vector3, timeline): fire-and-forget one-shots at a
    ///   point. A replaced one is skipped and our clip plays once at that point.
    /// A sound belongs to a car when its transform is part of the car, or of an effect owned by the car; point sounds
    /// when played within <see cref="PointRadius"/> metres of the car. Matching is by substring of the FMOD event path
    /// and the game's asset name. Clips play on FMOD's own core system (the game owns the audio device through FMOD),
    /// 3D at the car with the event's distance range, scaled by the game's master and SFX/voice volume options.
    /// </summary>
    public static class CosmeticSounds
    {
        private const float PointRadius = 6f;
        private const int LinkFrames = 10; // frames to find the muted event of a follow sound before giving up

        private sealed class Voice
        {
            public FMOD.Channel Channel;
            public CosmeticMods.SoundRule Rule;
            public AudioEventAsset Asset;
            public Transform Follow;
            public Vector3 Position;
            public bool Loop;
            public float GameVolume;
            public bool IsVoiceOver;
            public FMODAudioManager.EventContainer Link;
            public int StartFrame;
            public object EngineOwner; // CarAudioController whose rpm drives the pitch
        }

        private static readonly List<Voice> Voices = new List<Voice>();
        private static readonly Dictionary<string, FMOD.Sound> SoundCache = new Dictionary<string, FMOD.Sound>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<int, string> AssetText = new Dictionary<int, string>();
        private static readonly FieldInfo EventListField = typeof(FMODAudioManager).GetField("_eventList", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo VfxTargetField = typeof(BaseVFX).GetField("_targetFXInfo", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo AudioDataField = typeof(HeavyMetalMachines.Audio.CarAudioController).GetField("_carAudioData", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo RpmField = typeof(HeavyMetalMachines.Audio.CarAudioController).GetField("rpm", BindingFlags.Instance | BindingFlags.NonPublic);
        private static bool _loggedCore;
        private static int _loopsEnded;
        private static float _nextStatus;

        // Per frame: car roots of the match.
        private static int _carsFrame = -1;
        private static readonly Dictionary<Transform, PlayerData> CarRoots = new Dictionary<Transform, PlayerData>();

        // ================================================================== hooks

        // Start of FMODAudioManager.PlayAtVolume(AudioEventAsset, Transform, float, bool): the volume argument.
        public static float PlayOnTransform(object assetObj, Transform target, float volume)
        {
            if (Entry.ServerMode) return volume;
            try
            {
                var asset = assetObj as AudioEventAsset;
                if (asset == null || (!CosmeticMods.AnySounds && !ModDump.Recording)) return volume;
                PlayerData car = CarOfTransform(target);
                if (car != null && !BelongsTo(asset, car)) car = null;
                ModDump.Heard(car, asset, "follow");
                CosmeticMods.SoundRule rule = Find(asset, car);
                if (rule == null) return volume;
                Voice v = Start(rule, asset, target, target != null ? target.position : Vector3.zero, volume, !asset.IsOneShot);
                if (v == null) return volume;
                if (v.Loop) v.EngineOwner = EngineOwnerOf(car, asset);
                return 0f; // the original keeps running, silent, so the game still controls its lifetime
            }
            catch (Exception e) { Log.Error("mods: sound hook failed: " + e.Message); return volume; }
        }

        // Start of FMODAudioManager.PlayAtVolume(AudioEventAsset, Vector3, float): true = replaced (original skipped).
        public static bool PlayAtPoint(object assetObj, Vector3 position, float volume) => Point(assetObj, position, volume);

        // Start of FMODAudioManager.PlayOneShotAt(AudioEventAsset, Vector3, int): true = replaced (original skipped).
        public static bool PlayOneShot(object assetObj, Vector3 position, int timelineMillis) => Point(assetObj, position, 1f);

        private static bool Point(object assetObj, Vector3 position, float volume)
        {
            if (Entry.ServerMode) return false;
            try
            {
                var asset = assetObj as AudioEventAsset;
                if (asset == null || (!CosmeticMods.AnySounds && !ModDump.Recording)) return false;
                PlayerData car = CarNear(position, asset);
                ModDump.Heard(car, asset, "point");
                CosmeticMods.SoundRule rule = Find(asset, car);
                if (rule == null) return false;
                return Start(rule, asset, null, position, volume, false) != null;
            }
            catch (Exception e) { Log.Error("mods: sound hook failed: " + e.Message); return false; }
        }

        // ================================================================== matching

        internal static string Describe(AudioEventAsset asset)
        {
            string text;
            int id = asset.GetInstanceID();
            if (!AssetText.TryGetValue(id, out text))
            {
                text = (asset.Path ?? "") + " | " + asset.name;
                AssetText[id] = text;
            }
            return text;
        }

        /// <summary>The winning sound rule for this asset on this car (later mods win), or null.</summary>
        private static CosmeticMods.SoundRule Find(AudioEventAsset asset, PlayerData car)
        {
            if (!CosmeticMods.AnySounds) return null;
            string text = Describe(asset).ToLowerInvariant();
            if (car != null && !BelongsTo(asset, car)) car = null;
            if (car == null)
            {
                // Count matches that no car owns, so /mods can say they are not supported.
                foreach (CosmeticMods.Mod m in CosmeticMods.Mods)
                    foreach (CosmeticMods.SoundRule r in m.Sounds)
                        if (text.Contains(r.Match)) r.Unattributed++;
                return null;
            }
            List<CosmeticMods.Mod> mods = CosmeticMods.ModsFor(car.CharacterId, CosmeticMods.SkinNumber(car));
            for (int i = mods.Count - 1; i >= 0; i--)
                for (int j = mods[i].Sounds.Count - 1; j >= 0; j--)
                {
                    CosmeticMods.SoundRule r = mods[i].Sounds[j];
                    if (r.Error == null && text.Contains(r.Match)) return r;
                }
            return null;
        }

        private static readonly Dictionary<int, string[]> CarNames = new Dictionary<int, string[]>();

        /// <summary>
        /// Car sounds live in a folder per car ("event:/SFX/Characters/CHAR11 - Doppler - Stingray/..."). A sound played on
        /// a car but filed under another car (an enemy's hit landing on it) is not this car's sound. Events outside such
        /// a folder (engines, collisions) belong to the car they play on.
        /// </summary>
        internal static bool BelongsTo(AudioEventAsset asset, PlayerData car)
        {
            string path = asset.Path ?? "";
            int at = path.IndexOf("/Characters/", StringComparison.OrdinalIgnoreCase);
            if (at < 0) return true;
            int start = at + "/Characters/".Length, end = path.IndexOf('/', start);
            string folder = CarChoice.Normalize(end < 0 ? path.Substring(start) : path.Substring(start, end - start));
            string[] names;
            if (!CarNames.TryGetValue(car.CharacterId, out names))
            {
                var coll = GameHubBehaviour.Hub == null ? null : GameHubBehaviour.Hub.InventoryColletion;
                Assets.ClientApiObjects.IItemType item;
                names = coll != null && coll.AllCharactersByCharacterId.TryGetValue(car.CharacterId, out item)
                    ? CarChoice.Names(item).Split('/') : new string[0];
                for (int i = 0; i < names.Length; i++) names[i] = CarChoice.Normalize(names[i]);
                CarNames[car.CharacterId] = names;
            }
            if (names.Length == 0) return true;
            foreach (string n in names) if (n.Length > 0 && folder.Contains(n)) return true;
            return false;
        }

        // ================================================================== which car

        private static void RefreshCars()
        {
            if (_carsFrame == Time.frameCount) return;
            _carsFrame = Time.frameCount;
            CarRoots.Clear();
            HMMHub hub = GameHubBehaviour.Hub;
            if (hub == null || hub.Players == null || hub.Players.PlayersAndBots == null) return;
            foreach (PlayerData p in hub.Players.PlayersAndBots)
                if (p != null && p.CharacterInstance != null) CarRoots[p.CharacterInstance.transform] = p;
        }

        internal static PlayerData CarOfTransform(Transform t)
        {
            if (t == null) return null;
            RefreshCars();
            if (CarRoots.Count == 0) return null;
            for (Transform x = t; x != null; x = x.parent)
            {
                PlayerData p;
                if (CarRoots.TryGetValue(x, out p)) return p;
            }
            // An effect object: its owner.
            BaseVFX vfx = t.GetComponentInParent<BaseVFX>();
            if (vfx != null && VfxTargetField != null)
            {
                object info = VfxTargetField.GetValue(vfx);
                var owner = info == null ? null : info.GetType().GetField("Owner").GetValue(info) as Identifiable;
                PlayerData p;
                if (owner != null && CarRoots.TryGetValue(owner.transform, out p)) return p;
            }
            return null;
        }

        /// <summary>The nearest car within PointRadius whose sound this can be (see BelongsTo).</summary>
        internal static PlayerData CarNear(Vector3 pos, AudioEventAsset asset)
        {
            RefreshCars();
            PlayerData best = null;
            float bestSqr = PointRadius * PointRadius;
            foreach (KeyValuePair<Transform, PlayerData> kv in CarRoots)
            {
                if (kv.Key == null) continue;
                float d = (kv.Key.position - pos).sqrMagnitude;
                if (d <= bestSqr && BelongsTo(asset, kv.Value)) { bestSqr = d; best = kv.Value; }
            }
            return best;
        }

        private static object EngineOwnerOf(PlayerData car, AudioEventAsset asset)
        {
            if (car == null || car.CharacterInstance == null || AudioDataField == null) return null;
            var ctl = car.CharacterInstance.GetBitComponent<HeavyMetalMachines.Audio.CarAudioController>();
            var data = ctl == null ? null : AudioDataField.GetValue(ctl) as HeavyMetalMachines.Audio.CarAudioData;
            return data != null && (data.Engine_Player == asset || data.Engine_Others == asset) ? ctl : null;
        }

        // ================================================================== playback

        private static bool Core(out FMOD.System core)
        {
            core = default(FMOD.System);
            if (!FMODAudioManager.StudioSystem.isValid()) return false;
            FMOD.RESULT r = FMODAudioManager.StudioSystem.getCoreSystem(out core);
            if (!_loggedCore)
            {
                _loggedCore = true;
                Log.Info("mods: FMOD core system " + r);
            }
            return r == FMOD.RESULT.OK;
        }

        private static Voice Start(CosmeticMods.SoundRule rule, AudioEventAsset asset, Transform follow, Vector3 pos, float gameVolume, bool loop)
        {
            FMOD.System core;
            if (!Core(out core)) return null;
            FMOD.Sound sound;
            if (!SoundCache.TryGetValue(rule.File, out sound))
            {
                FMOD.RESULT r = core.createSound(rule.File, FMOD.MODE._3D | FMOD.MODE.CREATESAMPLE | FMOD.MODE.LOOP_OFF, out sound);
                if (r != FMOD.RESULT.OK)
                {
                    rule.Error = "FMOD cannot open " + Path.GetFileName(rule.File) + " (" + r + ")";
                    Log.Error("mods: " + rule.Error);
                    return null;
                }
                SoundCache[rule.File] = sound;
            }
            FMOD.ChannelGroup master;
            core.getMasterChannelGroup(out master);
            FMOD.Channel ch;
            FMOD.RESULT played = core.playSound(sound, master, true, out ch);
            if (played != FMOD.RESULT.OK) { Log.Error("mods: playSound " + played); return null; }

            float min, max;
            Distances(asset, out min, out max);
            FMOD.MODE mode = (asset.Is3D ? FMOD.MODE._3D | FMOD.MODE._3D_LINEARSQUAREROLLOFF : FMOD.MODE._2D) | (loop ? FMOD.MODE.LOOP_NORMAL : FMOD.MODE.LOOP_OFF);
            ch.setMode(mode);
            if (loop) ch.setLoopCount(-1);
            if (asset.Is3D) ch.set3DMinMaxDistance(min, max);

            var v = new Voice
            {
                Channel = ch, Rule = rule, Asset = asset, Follow = follow, Position = pos, Loop = loop,
                GameVolume = gameVolume, StartFrame = Time.frameCount,
                IsVoiceOver = IsVoiceLine(asset),
            };
            UpdateVoice(v);
            ch.setPaused(false);
            Voices.Add(v);
            rule.Played++;
            if (rule.Played <= 3 || rule.Played % 50 == 0)
                Log.Info("mods: sound " + Path.GetFileName(rule.File) + " replaces " + Describe(asset) + (loop ? " (loop)" : "")
                         + (follow != null ? " on " + follow.name : " at " + pos) + " range " + min.ToString("0") + "-" + max.ToString("0") + " x" + rule.Played);
            return v;
        }

        /// <summary>Voice lines follow the voice-over volume slider, everything else the gameplay SFX slider.</summary>
        private static bool IsVoiceLine(AudioEventAsset asset)
        {
            string t = Describe(asset).ToLowerInvariant();
            return asset.Localizable || t.Contains("/vo/") || t.Contains("/vo_") || t.Contains("voiceover") || t.Contains("voice_over");
        }

        private static void Distances(AudioEventAsset asset, out float min, out float max)
        {
            min = asset.AudibleDistanceRange.x;
            max = asset.AudibleDistanceRange.y;
            if (max <= 0f)
            {
                try
                {
                    FMOD.Studio.EventDescription d = StudioSystemExtensions.GetEventDescription(FMODAudioManager.StudioSystem, asset.Id);
                    if (d.isValid()) { d.getMinimumDistance(out min); d.getMaximumDistance(out max); }
                }
                catch { }
            }
            if (max <= 0f) max = 50f;
            if (min <= 0f || min >= max) min = Mathf.Min(1f, max * 0.1f);
        }

        /// <summary>Position, volume and pitch of one playing clip; false when it should stop.</summary>
        private static bool UpdateVoice(Voice v)
        {
            if (v.Follow != null) v.Position = v.Follow.position;
            else if (v.Loop && !ReferenceEquals(v.Follow, null)) return false; // followed object destroyed
            var pos = new FMOD.VECTOR { x = v.Position.x, y = v.Position.y, z = v.Position.z };
            var vel = new FMOD.VECTOR();
            v.Channel.set3DAttributes(ref pos, ref vel);
            v.Channel.setVolume(v.Rule.Volume * v.GameVolume * OptionsVolume(v.IsVoiceOver));
            if (v.EngineOwner != null && v.Rule.PitchByRpm) v.Channel.setPitch(EnginePitch(v.EngineOwner));
            return true;
        }

        /// <summary>The game's own volume sliders (they drive FMOD VCAs our core channels do not pass through).</summary>
        private static float OptionsVolume(bool voiceOver)
        {
            try
            {
                HMMHub hub = GameHubBehaviour.Hub;
                var audio = hub == null || hub.Options == null ? null : hub.Options.Audio;
                if (audio == null) return 1f;
                return Mathf.Clamp01(audio.MasterVolume) * Mathf.Clamp01(voiceOver ? audio.VoiceOverVolume : audio.SfxGameplayVolume);
            }
            catch { return 1f; }
        }

        private static float EnginePitch(object ctl)
        {
            try
            {
                var data = AudioDataField.GetValue(ctl) as HeavyMetalMachines.Audio.CarAudioData;
                float rpm = (float)RpmField.GetValue(ctl);
                if (data == null || data.maxRPM <= data.minRPM) return 1f;
                float t = Mathf.Clamp01((rpm - data.minRPM) / (data.maxRPM - data.minRPM));
                return Mathf.Lerp(0.8f, 1.6f, t);
            }
            catch { return 1f; }
        }

        /// <summary>Every frame (CosmeticMods.LateUpdate): follow cars, end loops whose muted original ended.</summary>
        internal static void Tick()
        {
            if (Voices.Count == 0) return;
            MirrorListener();
            IList events = null;
            try { events = EventListField == null || FMODAudioManager.Instance == null ? null : EventListField.GetValue(FMODAudioManager.Instance) as IList; } catch { }
            for (int i = Voices.Count - 1; i >= 0; i--)
            {
                Voice v = Voices[i];
                bool playing;
                if (v.Channel.isPlaying(out playing) != FMOD.RESULT.OK || !playing) { Voices.RemoveAt(i); continue; }
                bool keep = UpdateVoice(v);
                if (keep && v.Loop) keep = OriginalAlive(v, events);
                if (!keep)
                {
                    v.Channel.stop();
                    Voices.RemoveAt(i);
                    if (v.Loop && ++_loopsEnded <= 5)
                        Log.Info("mods: loop " + Path.GetFileName(v.Rule.File) + " stopped with its original " + v.Asset.name
                                 + (v.Link == null ? " (original not found)" : "") + " after " + (Time.frameCount - v.StartFrame) + " frames");
                }
            }
            if (Voices.Count > 0 && Time.unscaledTime >= _nextStatus)
            {
                _nextStatus = Time.unscaledTime + 30f;
                Log.Info("mods: " + Status);
            }
        }

        /// <summary>A replaced loop lives exactly as long as the muted game event it stands for.</summary>
        private static bool OriginalAlive(Voice v, IList events)
        {
            if (events == null) return true;
            if (v.Link == null)
            {
                foreach (object o in events)
                {
                    var c = o as FMODAudioManager.EventContainer;
                    if (c == null || c.asset != v.Asset || c.transform != v.Follow || Linked(c)) continue;
                    v.Link = c;
                    break;
                }
                if (v.Link == null) return Time.frameCount - v.StartFrame < LinkFrames;
            }
            if (!events.Contains(v.Link) || !v.Link.evt.isValid()) return false;
            FMOD.Studio.PLAYBACK_STATE state;
            if (v.Link.evt.getPlaybackState(out state) != FMOD.RESULT.OK) return false;
            return state != FMOD.Studio.PLAYBACK_STATE.STOPPED && state != FMOD.Studio.PLAYBACK_STATE.STOPPING;
        }

        private static bool Linked(FMODAudioManager.EventContainer c)
        {
            foreach (Voice v in Voices) if (v.Link == c) return true;
            return false;
        }

        /// <summary>Core channels are panned against the core listener: keep it on the game's (Studio) listener.</summary>
        private static void MirrorListener()
        {
            FMOD.System core;
            if (!Core(out core)) return;
            FMOD.ATTRIBUTES_3D a;
            if (FMODAudioManager.StudioSystem.getListenerAttributes(0, out a) != FMOD.RESULT.OK) return;
            core.set3DListenerAttributes(0, ref a.position, ref a.velocity, ref a.forward, ref a.up);
        }

        /// <summary>Stops every replacement clip; with release, also frees the loaded files (mods reload).</summary>
        internal static void StopAll(bool release)
        {
            foreach (Voice v in Voices) v.Channel.stop();
            Voices.Clear();
            if (!release) return;
            foreach (FMOD.Sound s in SoundCache.Values) s.release();
            SoundCache.Clear();
        }

        /// <summary>One line for the log and /mods: what is playing now.</summary>
        internal static string Status
        {
            get
            {
                int loops = 0, linked = 0;
                foreach (Voice v in Voices) { if (v.Loop) loops++; if (v.Link != null) linked++; }
                return Voices.Count + " replacement clip(s) playing (" + loops + " loop(s), " + linked + " following a muted original), "
                       + _loopsEnded + " loop(s) ended with their original";
            }
        }
    }
}
