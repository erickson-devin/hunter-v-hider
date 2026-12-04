using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using HunterVsHider.Player;
using HunterVsHider.Weapons;

namespace HunterVsHider.Effects
{
    /// <summary>
    /// Purely visual attack feedback (muzzle flash, tracers, thrown knife, slash arc, impact sparks).
    /// Called on every client from PlayerWeaponManager.AttackEffectsClientRpc. Each client only draws
    /// what its own player could see, so an unseen attacker does not give away their position.
    /// </summary>
    public static class CombatEffects
    {
        private const string EffectFolder = "Sprites/Effects/";
        private const string KnifeSpritePath = "Sprites/Weapons/throwing_knife";

        private const float EffectHeight = 1.3f;
        private const int EffectSortingOrder = 10;

        private const float MuzzleOffset = 0.9f;
        private const float MuzzleFlashLength = 0.9f;
        private const float MuzzleFlashLife = 0.06f;
        private const float TracerWidth = 0.08f;
        private const float TracerLife = 0.09f;
        private const float SparkSize = 0.5f;
        private const float SparkLife = 0.15f;
        private const float KnifeLength = 0.6f;
        private const float KnifeSpeed = 45f;
        /// <summary>For GameAudio: the knife's impact sound waits for the flight.</summary>
        public const float KnifeFlightSpeed = KnifeSpeed;
        private const float KnifeSpinDegreesPerSecond = 1440f;
        private const float SlashOuterRadius = 2.3f;
        // The crescent's outer edge sits at 0.75 m of the sprite's 0.8 m half-size.
        private const float SlashSpriteRadiusFraction = 0.75f / 0.8f;
        private const float SlashLife = 0.18f;
        private const float SlashSweepDegrees = 25f;
        private const float SelfHitRadius = 1.2f;

        private enum Kind { Flash, Tracer, Spark, Knife, Slash }

        private sealed class Fx
        {
            public Transform transform;
            public SpriteRenderer renderer;
            public Kind kind;
            public float age;
            public float life;
            public float delay;
            public Vector3 from;
            public Vector3 to;
            public Vector3 baseScale;
            public Quaternion baseRotation;
        }

        private static Runner runner;
        private static bool isQuitting;
        private static bool spritesLoaded;
        private static Sprite muzzleFlashSprite;
        private static Sprite tracerSprite;
        private static Sprite slashArcSprite;
        private static Sprite hitSparkSprite;
        private static Sprite wallSparkSprite;
        private static Sprite knifeSprite;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            runner = null;
            isQuitting = false;
            spritesLoaded = false;
            muzzleFlashSprite = null;
            tracerSprite = null;
            slashArcSprite = null;
            hitSparkSprite = null;
            wallSparkSprite = null;
            knifeSprite = null;
        }

        /// <summary>
        /// Runs on every client (host and the attacker included) for every attack the server accepted. Visual only.
        /// </summary>
        public static void PlayAttack(PlayerWeaponManager attacker, WeaponType type,
                                      Vector3 origin, Vector3 direction, Vector3[] ends, int hitMask)
        {
            Runner r = GetRunner();
            if (r == null) return;
            LoadSprites();

            bool attackerVisible = IsAttackerVisible(attacker);
            int endCount = ends != null ? ends.Length : 0;

            direction.y = 0f;
            if (direction.sqrMagnitude < 0.0001f)
            {
                direction = attacker != null ? attacker.transform.forward : Vector3.forward;
                direction.y = 0f;
                if (direction.sqrMagnitude < 0.0001f) direction = Vector3.forward;
            }
            direction.Normalize();

            Vector3 flatOrigin = AtEffectHeight(origin);

            switch (type)
            {
                case WeaponType.Firearm:
                {
                    Vector3 muzzle = flatOrigin + direction * MuzzleOffset;
                    if (attackerVisible && muzzleFlashSprite != null)
                    {
                        r.Spawn(muzzleFlashSprite, Kind.Flash, muzzle, FlatRotation(direction),
                            UniformScaleForHeight(muzzleFlashSprite, MuzzleFlashLength), MuzzleFlashLife, 0f);
                    }

                    for (int i = 0; i < endCount; i++)
                    {
                        Vector3 end = AtEffectHeight(ends[i]);
                        if (attackerVisible && tracerSprite != null)
                        {
                            // A target closer than the muzzle point would draw the streak backwards.
                            Vector3 start = (end - flatOrigin).sqrMagnitude > (MuzzleOffset + 0.1f) * (MuzzleOffset + 0.1f)
                                ? muzzle
                                : flatOrigin;
                            SpawnTracer(r, start, end);
                        }
                        SpawnImpact(r, end, IsHit(hitMask, i), attackerVisible, 0f);
                    }
                    break;
                }

                case WeaponType.Throwable:
                {
                    if (endCount == 0) break;
                    Vector3 end = AtEffectHeight(ends[0]);
                    Vector3 path = end - flatOrigin;
                    float distance = path.magnitude;
                    float flightTime = distance / KnifeSpeed;

                    if (attackerVisible && knifeSprite != null && distance > 0.05f)
                    {
                        Fx knife = r.Spawn(knifeSprite, Kind.Knife, flatOrigin, FlatRotation(path / distance),
                            UniformScaleForHeight(knifeSprite, KnifeLength), flightTime, 0f);
                        knife.from = flatOrigin;
                        knife.to = end;
                    }
                    SpawnImpact(r, end, IsHit(hitMask, 0), attackerVisible, flightTime);
                    break;
                }

                case WeaponType.Melee:
                {
                    if (attackerVisible && slashArcSprite != null)
                    {
                        float spriteRadius = slashArcSprite.bounds.extents.y * SlashSpriteRadiusFraction;
                        float scale = spriteRadius > 0.0001f ? SlashOuterRadius / spriteRadius : 1f;
                        r.Spawn(slashArcSprite, Kind.Slash, flatOrigin, FlatRotation(direction),
                            new Vector3(scale, scale, 1f), SlashLife, 0f);
                    }

                    for (int i = 0; i < endCount; i++)
                    {
                        SpawnImpact(r, AtEffectHeight(ends[i]), true, attackerVisible, 0f);
                    }
                    break;
                }
            }
        }

        private static bool IsHit(int hitMask, int index)
        {
            return index < 32 && (hitMask & (1 << index)) != 0;
        }

        private static void SpawnTracer(Runner r, Vector3 start, Vector3 end)
        {
            Vector3 path = end - start;
            float distance = path.magnitude;
            if (distance < 0.05f) return;

            Vector3 size = tracerSprite.bounds.size;
            if (size.x < 0.0001f || size.y < 0.0001f) return;

            r.Spawn(tracerSprite, Kind.Tracer, (start + end) * 0.5f, FlatRotation(path / distance),
                new Vector3(TracerWidth / size.x, distance / size.y, 1f), TracerLife, 0f);
        }

        private static void SpawnImpact(Runner r, Vector3 position, bool hitPlayer, bool attackerVisible, float delay)
        {
            bool show = attackerVisible || (hitPlayer && IsNearLocalPlayer(position));
            if (!show) return;

            Sprite sprite = hitPlayer ? hitSparkSprite : wallSparkSprite;
            if (sprite == null) return;

            r.Spawn(sprite, Kind.Spark, position, Quaternion.Euler(90f, 0f, 0f),
                UniformScaleForHeight(sprite, SparkSize), SparkLife, delay);
        }

        private static bool IsAttackerVisible(PlayerWeaponManager attacker)
        {
            if (attacker == null) return false;
            if (attacker.IsOwner) return true;
            // PlayerVisibilityManager toggles Renderer.enabled on players this client cannot see.
            MeshRenderer capsule = attacker.GetComponent<MeshRenderer>();
            return capsule == null || capsule.enabled;
        }

        private static bool IsNearLocalPlayer(Vector3 position)
        {
            NetworkManager nm = NetworkManager.Singleton;
            if (nm == null || nm.LocalClient == null) return false;
            NetworkObject local = nm.LocalClient.PlayerObject;
            if (local == null) return false;

            Vector3 offset = local.transform.position - position;
            offset.y = 0f;
            return offset.sqrMagnitude <= SelfHitRadius * SelfHitRadius;
        }

        private static Vector3 AtEffectHeight(Vector3 position)
        {
            position.y = EffectHeight;
            return position;
        }

        /// <summary>Lays a sprite flat with its image-up pointing along the flat direction.</summary>
        private static Quaternion FlatRotation(Vector3 flatDirection)
        {
            return Quaternion.LookRotation(flatDirection, Vector3.up) * Quaternion.Euler(90f, 0f, 0f);
        }

        private static Vector3 UniformScaleForHeight(Sprite sprite, float worldHeight)
        {
            float height = sprite.bounds.size.y;
            float scale = height > 0.0001f ? worldHeight / height : 1f;
            return new Vector3(scale, scale, 1f);
        }

        private static void LoadSprites()
        {
            if (spritesLoaded) return;
            spritesLoaded = true;
            muzzleFlashSprite = Resources.Load<Sprite>(EffectFolder + "muzzle_flash");
            tracerSprite = Resources.Load<Sprite>(EffectFolder + "tracer");
            slashArcSprite = Resources.Load<Sprite>(EffectFolder + "slash_arc");
            hitSparkSprite = Resources.Load<Sprite>(EffectFolder + "hit_spark");
            wallSparkSprite = Resources.Load<Sprite>(EffectFolder + "wall_spark");
            knifeSprite = Resources.Load<Sprite>(KnifeSpritePath);
        }

        private static Runner GetRunner()
        {
            if (runner != null) return runner;
            if (isQuitting || !Application.isPlaying) return null;

            var go = new GameObject("_CombatEffects");
            Object.DontDestroyOnLoad(go);
            runner = go.AddComponent<Runner>();
            return runner;
        }

        private sealed class Runner : MonoBehaviour
        {
            private readonly List<Fx> active = new List<Fx>(32);
            private readonly Stack<Fx> free = new Stack<Fx>(32);

            private void OnApplicationQuit()
            {
                isQuitting = true;
            }

            private void OnDestroy()
            {
                if (runner == this) runner = null;
            }

            public Fx Spawn(Sprite sprite, Kind kind, Vector3 position, Quaternion rotation, Vector3 scale,
                            float life, float delay)
            {
                Fx fx = free.Count > 0 ? free.Pop() : Create();

                fx.kind = kind;
                fx.age = 0f;
                fx.life = Mathf.Max(life, 0.0001f);
                fx.delay = delay;
                fx.from = position;
                fx.to = position;
                fx.baseScale = scale;
                fx.baseRotation = rotation;

                fx.transform.SetPositionAndRotation(position, rotation);
                fx.transform.localScale = scale;
                fx.renderer.sprite = sprite;
                fx.renderer.color = Color.white;
                fx.renderer.enabled = delay <= 0f;
                fx.transform.gameObject.SetActive(true);
                // Pose the first frame now, so a slash does not show one frame unswept.
                Animate(fx, 0f);

                active.Add(fx);
                return fx;
            }

            private Fx Create()
            {
                var go = new GameObject("Effect");
                go.transform.SetParent(transform, false);
                var sr = go.AddComponent<SpriteRenderer>();
                sr.sortingOrder = EffectSortingOrder;
                sr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                sr.receiveShadows = false;
                return new Fx { transform = go.transform, renderer = sr };
            }

            private void Update()
            {
                float dt = Time.deltaTime;

                for (int i = active.Count - 1; i >= 0; i--)
                {
                    Fx fx = active[i];

                    if (fx.delay > 0f)
                    {
                        fx.delay -= dt;
                        if (fx.delay > 0f) continue;
                        fx.renderer.enabled = true;
                    }
                    else
                    {
                        fx.age += dt;
                    }

                    if (fx.age >= fx.life)
                    {
                        fx.transform.gameObject.SetActive(false);
                        int last = active.Count - 1;
                        active[i] = active[last];
                        active.RemoveAt(last);
                        free.Push(fx);
                        continue;
                    }

                    Animate(fx, fx.age / fx.life);
                }
            }

            private static void Animate(Fx fx, float t)
            {
                switch (fx.kind)
                {
                    case Kind.Flash:
                        fx.renderer.color = new Color(1f, 1f, 1f, 1f - 0.5f * t);
                        break;

                    case Kind.Tracer:
                        fx.renderer.color = new Color(1f, 1f, 1f, 1f - t);
                        break;

                    case Kind.Spark:
                        fx.transform.localScale = fx.baseScale * Mathf.Lerp(0.8f, 1.25f, t);
                        fx.renderer.color = new Color(1f, 1f, 1f, 1f - t);
                        break;

                    case Kind.Knife:
                        fx.transform.SetPositionAndRotation(
                            Vector3.Lerp(fx.from, fx.to, t),
                            Quaternion.AngleAxis(fx.age * KnifeSpinDegreesPerSecond, Vector3.up) * fx.baseRotation);
                        break;

                    case Kind.Slash:
                        fx.transform.rotation =
                            Quaternion.AngleAxis(Mathf.Lerp(-SlashSweepDegrees, SlashSweepDegrees, t), Vector3.up) * fx.baseRotation;
                        fx.transform.localScale = fx.baseScale * Mathf.Lerp(0.85f, 1f, t);
                        fx.renderer.color = new Color(1f, 1f, 1f, 1f - t * t);
                        break;
                }
            }
        }
    }
}
