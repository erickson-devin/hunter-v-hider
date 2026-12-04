using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using HunterVsHider.Managers;
using HunterVsHider.Player;
using HunterVsHider.Weapons;

namespace HunterVsHider.Effects
{
    public enum Sfx
    {
        RifleFire,
        ShotgunFire,
        PistolFire,
        Reload,
        DryFire,
        Slash,
        KnifeThrow,
        ImpactFlesh,
        ImpactWall,
        Footstep,
        TrapAlarm,
        SnareSnap,
        PrepTick,
        Breach,
        MatchWin,
        MatchLose
    }

    /// <summary>
    /// Every sound in the game goes through here. Clips are the WAV files in Resources/Audio, written by
    /// Tools/Audio/generate_sfx.py; a recording with the same file name replaces a generated one.
    ///
    /// Nothing here is networked. Each client decides what its own player hears from what it already
    /// knows (attack effects, replicated positions, match state):
    ///   - Attacks (gunfire, slashes, thrown knives, impacts): everyone, quieter with distance. Gunfire
    ///     never fades out completely.
    ///   - Footsteps: your own and your team's always. Assassins hear Police nearby. Police hear an
    ///     Assassin only when that Assassin sprints, which is the same rule as the noise ping.
    ///   - Match events (last seconds of prep, the breach, win and lose): everyone, not positional.
    ///
    /// Positional sounds are 2D sources with volume and pan worked out from the listener's player, not
    /// Unity's 3D rolloff: the AudioListener sits on a camera high above the map.
    /// </summary>
    public static class GameAudio
    {
        private const string ClipFolder = "Audio/";
        private const int FootstepVariants = 4;
        private const int VoiceCount = 20;

        private const float GunfireRange = 60f;
        private const float GunfireFloor = 0.12f;   // heard across the whole map
        private const float BladeRange = 18f;
        private const float ImpactRange = 24f;
        private const float TrapRange = 30f;

        private const float WalkStride = 1.5f;
        private const float SprintStride = 2.1f;
        private const float WalkRange = 14f;
        private const float SprintRange = 20f;
        private const float WalkVolume = 0.4f;
        private const float SprintVolume = 0.65f;
        private const float OwnStepVolume = 0.3f;
        /// <summary>Same threshold the server uses for the sprint noise ping (MatchManager.Noise).</summary>
        private const float SprintSpeed = 6.5f;
        private const float TeleportDistance = 2.5f;
        private const float PanDistance = 12f;
        private const float MaxPan = 0.8f;

        /// <summary>How many sounds have been started, and the last one. For checking the rules from the Editor.</summary>
        public static int PlayedCount { get; private set; }
        public static string LastPlayed { get; private set; } = string.Empty;

        private static Runner runner;
        private static bool isQuitting;
        private static readonly Dictionary<Sfx, AudioClip[]> clips = new Dictionary<Sfx, AudioClip[]>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            runner = null;
            isQuitting = false;
            clips.Clear();
            PlayedCount = 0;
            LastPlayed = string.Empty;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            GetRunner();
        }

        // ------------------------------------------------------------------ clips

        /// <summary>A clip for the sound (a random take when there are several), or null if the file is missing.</summary>
        public static AudioClip Clip(Sfx sfx)
        {
            if (!clips.TryGetValue(sfx, out AudioClip[] takes))
            {
                takes = Load(sfx);
                clips[sfx] = takes;
            }
            if (takes.Length == 0) return null;
            return takes[takes.Length == 1 ? 0 : Random.Range(0, takes.Length)];
        }

        private static AudioClip[] Load(Sfx sfx)
        {
            var found = new List<AudioClip>(FootstepVariants);
            if (sfx == Sfx.Footstep)
            {
                for (int i = 1; i <= FootstepVariants; i++) AddIfPresent(found, "footstep_" + i);
            }
            else
            {
                AddIfPresent(found, FileName(sfx));
            }
            if (found.Count == 0) Debug.LogWarning($"[GameAudio] No clip for {sfx} in Resources/{ClipFolder}. Run Tools/Audio/generate_sfx.py.");
            return found.ToArray();
        }

        private static void AddIfPresent(List<AudioClip> list, string fileName)
        {
            AudioClip clip = Resources.Load<AudioClip>(ClipFolder + fileName);
            if (clip != null) list.Add(clip);
        }

        private static string FileName(Sfx sfx)
        {
            switch (sfx)
            {
                case Sfx.RifleFire: return "rifle_fire";
                case Sfx.ShotgunFire: return "shotgun_fire";
                case Sfx.PistolFire: return "pistol_fire";
                case Sfx.Reload: return "reload";
                case Sfx.DryFire: return "dry_fire";
                case Sfx.Slash: return "slash";
                case Sfx.KnifeThrow: return "knife_throw";
                case Sfx.ImpactFlesh: return "impact_flesh";
                case Sfx.ImpactWall: return "impact_wall";
                case Sfx.TrapAlarm: return "trap_alarm";
                case Sfx.SnareSnap: return "snare_snap";
                case Sfx.PrepTick: return "prep_tick";
                case Sfx.Breach: return "breach";
                case Sfx.MatchWin: return "match_win";
                case Sfx.MatchLose: return "match_lose";
                default: return sfx.ToString();
            }
        }

        /// <summary>Which attack sound a weapon makes.</summary>
        public static Sfx AttackSfx(WeaponData data)
        {
            if (data == null) return Sfx.RifleFire;
            switch (data.weaponType)
            {
                case WeaponType.Melee: return Sfx.Slash;
                case WeaponType.Throwable: return Sfx.KnifeThrow;
            }
            // By name: the loadout is built in code (PlayerWeaponManager) and the shotgun fires one slug today.
            string name = data.weaponName ?? string.Empty;
            if (name.Contains("Shotgun") || data.pellets > 1) return Sfx.ShotgunFire;
            return name.Contains("Pistol") ? Sfx.PistolFire : Sfx.RifleFire;
        }

        // ------------------------------------------------------------------ playing

        /// <summary>Plays a sound at full volume with no position (match events, interface).</summary>
        public static void Play(Sfx sfx, float volume = 1f)
        {
            Runner r = GetRunner();
            AudioClip clip = Clip(sfx);
            if (r == null || clip == null) return;
            r.Emit(clip, volume, 0f, 1f, 0f);
        }

        /// <summary>
        /// Plays a sound that happened at a place in the world. It gets quieter towards <paramref name="range"/>
        /// and is not played beyond it, unless <paramref name="floor"/> keeps it audible everywhere.
        /// </summary>
        public static void PlayAt(Sfx sfx, Vector3 position, float volume, float range, float floor = 0f, float delay = 0f)
        {
            Runner r = GetRunner();
            if (r == null) return;

            Vector3 offset = position - EarPosition();
            offset.y = 0f;
            float distance = offset.magnitude;

            float near = 1f - Mathf.Clamp01(distance / Mathf.Max(0.01f, range));
            float loudness = Mathf.Max(near * near, floor);
            if (loudness <= 0.001f) return;

            AudioClip clip = Clip(sfx);
            if (clip == null) return;

            float pan = 0f;
            Camera cam = Camera.main;
            if (cam != null && distance > 0.01f)
            {
                Vector3 right = cam.transform.right;
                right.y = 0f;
                if (right.sqrMagnitude > 0.0001f)
                {
                    pan = Mathf.Clamp(Vector3.Dot(offset, right.normalized) / PanDistance, -MaxPan, MaxPan);
                }
            }

            r.Emit(clip, volume * loudness, pan, Random.Range(0.95f, 1.05f), delay);
        }

        /// <summary>
        /// The sound of an attack the server accepted. Called on every client beside the visual effects
        /// (PlayerWeaponManager.AttackEffectsClientRpc). Unlike those, it does not depend on seeing the
        /// attacker: attacks are loud. <paramref name="weapon"/> may be null; the type then picks the sound.
        /// </summary>
        public static void PlayAttack(PlayerWeaponManager attacker, WeaponData weapon, WeaponType type,
                                      Vector3 origin, Vector3[] ends, int hitMask)
        {
            int endCount = ends != null ? ends.Length : 0;

            // The attacker's own client already played the shot when the trigger was pulled (Weapon).
            bool isOwnAttack = attacker != null && attacker.IsOwner;
            if (!isOwnAttack)
            {
                Sfx fire = FireSfxFor(weapon, type, endCount);
                bool blade = type != WeaponType.Firearm;
                PlayAt(fire, origin, blade ? 0.7f : 0.9f, blade ? BladeRange : GunfireRange, blade ? 0f : GunfireFloor);
            }

            float delay = 0f;
            if (type == WeaponType.Throwable && endCount > 0)
            {
                delay = Vector3.Distance(origin, ends[0]) / CombatEffects.KnifeFlightSpeed;
            }

            // One impact per attack is enough: a shotgun's pellets land together.
            bool anyPlayerHit = false;
            Vector3 hitPoint = origin;
            for (int i = 0; i < endCount && i < 32; i++)
            {
                if ((hitMask & (1 << i)) == 0) continue;
                anyPlayerHit = true;
                hitPoint = ends[i];
                break;
            }

            if (anyPlayerHit)
            {
                PlayAt(Sfx.ImpactFlesh, hitPoint, 0.8f, ImpactRange, 0f, delay);
            }
            else if (endCount > 0 && type != WeaponType.Melee)
            {
                PlayAt(Sfx.ImpactWall, ends[0], 0.55f, ImpactRange, 0f, delay);
            }
        }

        public static void PlayTrapAlarm(Vector3 position) => PlayAt(Sfx.TrapAlarm, position, 0.7f, TrapRange, 0.35f);
        public static void PlaySnare(Vector3 position) => PlayAt(Sfx.SnareSnap, position, 0.9f, TrapRange);

        private static Sfx FireSfxFor(WeaponData weapon, WeaponType type, int endCount)
        {
            if (weapon != null && weapon.weaponType == type) return AttackSfx(weapon);

            switch (type)
            {
                case WeaponType.Melee: return Sfx.Slash;
                case WeaponType.Throwable: return Sfx.KnifeThrow;
            }
            return endCount > 1 ? Sfx.ShotgunFire : Sfx.RifleFire;
        }

        // ------------------------------------------------------------------ listener

        /// <summary>The player this client hears as: the spectated teammate while dead, otherwise its own.</summary>
        private static PlayerNetworkState ListeningPlayer()
        {
            SpectatorController spectator = SpectatorController.Instance;
            if (spectator != null && spectator.IsSpectating && spectator.CurrentTarget != null) return spectator.CurrentTarget;
            return PlayerNetworkState.Local;
        }

        private static Vector3 EarPosition()
        {
            PlayerNetworkState listener = ListeningPlayer();
            MatchManager match = MatchManager.Instance;

            // An Assassin scouting in prep looks at the map from above, away from their own body.
            bool scouting = listener != null && match != null && match.IsSpawned &&
                            match.CurrentState == MatchState.PrepPhase && listener.Role == PlayerRole.Assassin;

            if (listener != null && !scouting) return listener.transform.position;

            Camera cam = Camera.main;
            return cam != null ? cam.transform.position : Vector3.zero;
        }

        /// <summary>The footstep rule. <paramref name="sprinting"/> is judged from how fast this client sees the walker move.</summary>
        private static bool CanHearFootsteps(PlayerNetworkState listener, PlayerNetworkState walker, bool sprinting)
        {
            if (listener == null || walker == listener) return true;

            PlayerRole mine = listener.Role;
            PlayerRole theirs = walker.Role;
            if (mine == PlayerRole.Unassigned || theirs == PlayerRole.Unassigned) return true;   // lobby
            if (mine == theirs) return true;
            if (mine == PlayerRole.Assassin) return true;     // hiders track the hunters by ear
            return sprinting;                                 // Police hear only a sprinting Assassin
        }

        // ------------------------------------------------------------------ runner

        private static Runner GetRunner()
        {
            if (runner != null) return runner;
            if (isQuitting || !Application.isPlaying) return null;

            var go = new GameObject("_GameAudio");
            Object.DontDestroyOnLoad(go);
            runner = go.AddComponent<Runner>();
            return runner;
        }

        private sealed class Walker
        {
            public Vector3 lastPosition;
            public float travelled;
            public float speed;
        }

        private sealed class Runner : MonoBehaviour
        {
            private readonly AudioSource[] voices = new AudioSource[VoiceCount];
            private int nextVoice;

            private readonly Dictionary<PlayerNetworkState, Walker> walkers = new Dictionary<PlayerNetworkState, Walker>();
            private readonly List<PlayerNetworkState> stale = new List<PlayerNetworkState>();
            private PlayerNetworkState[] players = new PlayerNetworkState[0];
            private float nextPlayerScan;

            private MatchState lastState = MatchState.WaitingForPlayers;
            private bool hasState;
            private int lastTick = -1;

            private void Awake()
            {
                for (int i = 0; i < voices.Length; i++)
                {
                    AudioSource voice = gameObject.AddComponent<AudioSource>();
                    voice.playOnAwake = false;
                    voice.spatialBlend = 0f;
                    voice.loop = false;
                    voices[i] = voice;
                }
            }

            private void OnApplicationQuit()
            {
                isQuitting = true;
            }

            private void OnDestroy()
            {
                if (runner == this) runner = null;
            }

            public void Emit(AudioClip clip, float volume, float pan, float pitch, float delay)
            {
                if (clip == null) return;

                AudioSource voice = null;
                for (int i = 0; i < voices.Length; i++)
                {
                    AudioSource candidate = voices[(nextVoice + i) % voices.Length];
                    if (candidate.isPlaying) continue;
                    voice = candidate;
                    nextVoice = (nextVoice + i + 1) % voices.Length;
                    break;
                }
                if (voice == null)
                {
                    // Everything is busy: take the next one in turn, which is the oldest.
                    voice = voices[nextVoice];
                    nextVoice = (nextVoice + 1) % voices.Length;
                    voice.Stop();
                }

                PlayedCount++;
                LastPlayed = clip.name;

                voice.clip = clip;
                voice.volume = Mathf.Clamp01(volume);
                voice.panStereo = pan;
                voice.pitch = pitch;
                if (delay > 0.001f) voice.PlayDelayed(delay);
                else voice.Play();
            }

            private void Update()
            {
                NetworkManager nm = NetworkManager.Singleton;
                if (nm == null || !nm.IsListening)
                {
                    hasState = false;
                    lastTick = -1;
                    if (walkers.Count > 0) walkers.Clear();
                    return;
                }

                UpdateMatchEvents();
                UpdateFootsteps();
            }

            private void UpdateMatchEvents()
            {
                MatchManager match = MatchManager.Instance;
                if (match == null || !match.IsSpawned)
                {
                    hasState = false;
                    return;
                }

                MatchState state = match.CurrentState;
                if (!hasState)
                {
                    // First look at this session: someone who joins mid-round hears no stale event.
                    hasState = true;
                    lastState = state;
                }
                else if (state != lastState)
                {
                    if (state == MatchState.CombatPhase && lastState == MatchState.PrepPhase)
                    {
                        Play(Sfx.Breach, 0.9f);
                    }
                    else if (state == MatchState.MatchEnd)
                    {
                        Play(LocalSideWon(match) ? Sfx.MatchWin : Sfx.MatchLose, 0.8f);
                    }
                    lastState = state;
                }

                if (state == MatchState.PrepPhase)
                {
                    float remaining = match.PrepTimeRemaining;
                    int second = Mathf.CeilToInt(remaining);
                    if (remaining > 0f && second <= 5 && second != lastTick)
                    {
                        lastTick = second;
                        Play(Sfx.PrepTick, 0.7f);
                    }
                }
                else
                {
                    lastTick = -1;
                }
            }

            private static bool LocalSideWon(MatchManager match)
            {
                PlayerNetworkState local = PlayerNetworkState.Local;
                if (local == null || local.Role == PlayerRole.Unassigned) return true;   // an onlooker gets the fanfare
                if (match.Winner == MatchWinner.Police) return local.Role == PlayerRole.Police;
                if (match.Winner == MatchWinner.Assassin) return local.Role == PlayerRole.Assassin;
                return false;
            }

            private void UpdateFootsteps()
            {
                float dt = Time.deltaTime;
                if (dt <= 0f) return;

                if (Time.unscaledTime >= nextPlayerScan)
                {
                    nextPlayerScan = Time.unscaledTime + 0.5f;
                    players = FindObjectsByType<PlayerNetworkState>(FindObjectsInactive.Exclude);

                    stale.Clear();
                    foreach (var pair in walkers) if (pair.Key == null) stale.Add(pair.Key);
                    for (int i = 0; i < stale.Count; i++) walkers.Remove(stale[i]);
                }

                PlayerNetworkState listener = ListeningPlayer();

                for (int i = 0; i < players.Length; i++)
                {
                    PlayerNetworkState player = players[i];
                    if (player == null || !player.IsSpawned) continue;

                    Vector3 position = player.transform.position;
                    position.y = 0f;

                    if (!walkers.TryGetValue(player, out Walker walker))
                    {
                        walkers[player] = new Walker { lastPosition = position };
                        continue;
                    }

                    float moved = Vector3.Distance(position, walker.lastPosition);
                    walker.lastPosition = position;

                    if (moved > TeleportDistance)
                    {
                        walker.travelled = 0f;
                        walker.speed = 0f;
                        continue;
                    }

                    walker.speed = Mathf.Lerp(walker.speed, moved / dt, 1f - Mathf.Exp(-10f * dt));
                    if (walker.speed < 0.5f) continue;

                    bool sprinting = walker.speed > SprintSpeed;
                    walker.travelled += moved;
                    if (walker.travelled < (sprinting ? SprintStride : WalkStride)) continue;
                    walker.travelled = 0f;

                    HealthComponent health = player.GetComponent<HealthComponent>();
                    if (health != null && !health.IsAlive.Value) continue;
                    if (!CanHearFootsteps(listener, player, sprinting)) continue;

                    if (player == listener)
                    {
                        Emit(Clip(Sfx.Footstep), OwnStepVolume, 0f, Random.Range(0.94f, 1.06f), 0f);
                    }
                    else
                    {
                        PlayAt(Sfx.Footstep, player.transform.position, sprinting ? SprintVolume : WalkVolume,
                            sprinting ? SprintRange : WalkRange);
                    }
                }
            }
        }
    }
}
