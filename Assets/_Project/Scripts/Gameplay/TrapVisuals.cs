using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using HunterVsHider.Managers;
using HunterVsHider.Player;

namespace HunterVsHider.Gameplay
{
    /// <summary>
    /// Local-only. Draws MatchManager's trap list as flat floor sprites. An Assassin sees every trap;
    /// everyone else sees only snares that have been sprung. Nothing here is networked.
    /// </summary>
    public class TrapVisuals : MonoBehaviour
    {
        private static TrapVisuals _instance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            _instance = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (_instance != null || Object.FindAnyObjectByType<TrapVisuals>() != null) return;
            var go = new GameObject("_TrapVisuals");
            DontDestroyOnLoad(go);
            go.AddComponent<TrapVisuals>();
        }

        private const float RefreshInterval = 0.25f;
        private const float TrapWorldWidth = 1.5f;
        private const float TrapHeight = 0.06f;
        private const int TrapSortingOrder = -5;

        private readonly List<SpriteRenderer> pool = new List<SpriteRenderer>();
        private readonly List<Object> ownedAssets = new List<Object>();

        private Sprite alarmSprite;
        private Sprite snareSprite;
        private Sprite snareSprungSprite;

        private MatchManager subscribed;
        private bool dirty = true;
        private float nextRefreshTime;

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }
            _instance = this;

            alarmSprite = LoadSprite("Sprites/Traps/alarm", new Color(1f, 0.75f, 0.1f));
            snareSprite = LoadSprite("Sprites/Traps/snare", new Color(0.85f, 0.2f, 0.2f));
            snareSprungSprite = LoadSprite("Sprites/Traps/snare_sprung", new Color(0.55f, 0.55f, 0.55f));
        }

        private void OnDestroy()
        {
            Unsubscribe();
            for (int i = 0; i < ownedAssets.Count; i++)
            {
                if (ownedAssets[i] != null) Destroy(ownedAssets[i]);
            }
            ownedAssets.Clear();
            if (_instance == this) _instance = null;
        }

        private void Update()
        {
            MatchManager mm = MatchManager.Instance;
            if (!ReferenceEquals(mm, subscribed))
            {
                Unsubscribe();
                if (mm != null)
                {
                    mm.OnTrapsChanged += HandleTrapsChanged;
                    subscribed = mm;
                }
                dirty = true;
            }

            if (!dirty && Time.unscaledTime < nextRefreshTime) return;
            dirty = false;
            nextRefreshTime = Time.unscaledTime + RefreshInterval;
            Refresh(mm);
        }

        private void HandleTrapsChanged()
        {
            dirty = true;
        }

        private void Unsubscribe()
        {
            // The MatchManager may already be destroyed; the C# object still holds the event.
            if (!ReferenceEquals(subscribed, null))
            {
                subscribed.OnTrapsChanged -= HandleTrapsChanged;
            }
            subscribed = null;
        }

        private void Refresh(MatchManager mm)
        {
            int used = 0;

            if (mm != null && mm.IsSpawned)
            {
                bool seesAll = GetLocalRole() == PlayerRole.Assassin;
                int count = mm.TrapCount;

                for (int i = 0; i < count; i++)
                {
                    TrapState trap = mm.GetTrap(i);
                    bool sprungSnare = trap.type == TrapType.Snare && trap.sprung;
                    if (!seesAll && !sprungSnare) continue;

                    Sprite sprite = trap.type == TrapType.Alarm
                        ? alarmSprite
                        : (trap.sprung ? snareSprungSprite : snareSprite);

                    SpriteRenderer rend = GetPooled(used++);
                    if (rend.sprite != sprite)
                    {
                        rend.sprite = sprite;
                        float width = sprite != null ? sprite.bounds.size.x : 0f;
                        float scale = width > 0.0001f ? TrapWorldWidth / width : 1f;
                        rend.transform.localScale = new Vector3(scale, scale, 1f);
                    }
                    rend.transform.position = new Vector3(trap.x, TrapHeight, trap.z);
                    if (!rend.gameObject.activeSelf) rend.gameObject.SetActive(true);
                }
            }

            for (int i = used; i < pool.Count; i++)
            {
                if (pool[i] != null && pool[i].gameObject.activeSelf) pool[i].gameObject.SetActive(false);
            }
        }

        private SpriteRenderer GetPooled(int index)
        {
            while (pool.Count <= index) pool.Add(null);

            if (pool[index] == null)
            {
                var go = new GameObject("Trap_" + index);
                go.transform.SetParent(transform, false);
                go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                var rend = go.AddComponent<SpriteRenderer>();
                rend.sortingOrder = TrapSortingOrder;
                rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                rend.receiveShadows = false;
                pool[index] = rend;
            }
            return pool[index];
        }

        private static PlayerRole GetLocalRole()
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || nm.LocalClient == null || nm.LocalClient.PlayerObject == null) return PlayerRole.Unassigned;
            var state = nm.LocalClient.PlayerObject.GetComponent<PlayerNetworkState>();
            return state != null ? state.Role : PlayerRole.Unassigned;
        }

        private Sprite LoadSprite(string resourcePath, Color fallbackColor)
        {
            Sprite sprite = Resources.Load<Sprite>(resourcePath);
            return sprite != null ? sprite : CreateFallbackSprite(fallbackColor);
        }

        // Art missing: a plain coloured disc the same 0.8 m size as the real sprites.
        private Sprite CreateFallbackSprite(Color color)
        {
            const int size = 32;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;

            var pixels = new Color32[size * size];
            Color32 fill = color;
            Color32 clear = new Color32(0, 0, 0, 0);
            float centre = (size - 1) * 0.5f;
            float outer = size * 0.5f - 1f;
            float inner = outer * 0.55f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - centre;
                    float dy = y - centre;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    pixels[y * size + x] = (d <= outer && d >= inner) ? fill : clear;
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply();

            Sprite sprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), size / 0.8f, 0, SpriteMeshType.FullRect);
            ownedAssets.Add(tex);
            ownedAssets.Add(sprite);
            return sprite;
        }
    }
}
