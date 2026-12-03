using UnityEngine;

namespace HunterVsHider.Player
{
    /// <summary>
    /// Replaces the placeholder capsule with a top-down character sprite lying flat on the ground.
    /// The sprite follows the player's role (Police / Assassin / unassigned) and swaps to a "down"
    /// pose when eliminated. Purely visual and local: it reads networked state, never writes it.
    /// Added at runtime by PlayerNetworkState.OnNetworkSpawn, so the prefab needs no wiring.
    /// Art comes from Resources/Sprites/Characters (drawn by Tools/Art/generate_character_sprites.py).
    /// </summary>
    public class PlayerSpriteVisual : MonoBehaviour
    {
        private const string ResourceFolder = "Sprites/Characters/";

        /// <summary>
        /// Local height of a living player's sprite: just under the 3D weapon (WeaponHolder sits at the
        /// root), so the gun rests in the drawn hands. On the floor instead, the tilted camera would
        /// show the weapon floating away from the body.
        /// </summary>
        private const float StandingLocalY = -0.15f;

        /// <summary>Local height of an eliminated player's sprite: on the floor. The root is 1 m up.</summary>
        private const float DownLocalY = -0.94f;

        /// <summary>
        /// Drawn larger than life (2.1 m across for a 1 m capsule) so a figure is readable from the
        /// tactical camera 20 m up.
        /// </summary>
        private const float VisualScale = 1.3f;

        /// <summary>Bodies are drawn slightly muted so they read as out of the fight.</summary>
        private static readonly Color DownTint = new Color(0.72f, 0.72f, 0.76f, 1f);

        private PlayerNetworkState networkState;
        private HealthComponent health;
        private SpriteRenderer spriteRenderer;
        private MeshRenderer capsuleRenderer;
        private Transform weaponHolder;

        private Sprite police, assassin, unassigned, policeDown, assassinDown;
        private bool spritesAvailable;

        private PlayerRole shownRole = (PlayerRole)(-1);
        private bool shownAlive = true;

        public static PlayerSpriteVisual Ensure(GameObject player)
        {
            var visual = player.GetComponent<PlayerSpriteVisual>();
            return visual != null ? visual : player.AddComponent<PlayerSpriteVisual>();
        }

        private void Awake()
        {
            networkState = GetComponent<PlayerNetworkState>();
            health = GetComponent<HealthComponent>();

            police = Resources.Load<Sprite>(ResourceFolder + "police");
            assassin = Resources.Load<Sprite>(ResourceFolder + "assassin");
            unassigned = Resources.Load<Sprite>(ResourceFolder + "unassigned");
            policeDown = Resources.Load<Sprite>(ResourceFolder + "police_down");
            assassinDown = Resources.Load<Sprite>(ResourceFolder + "assassin_down");
            spritesAvailable = police != null && assassin != null;

            if (!spritesAvailable)
            {
                // Keep the capsule rather than leave the player invisible.
                Debug.LogWarning("[PlayerSpriteVisual] Character sprites missing from Resources/Sprites/Characters; keeping the capsule.");
                enabled = false;
                return;
            }

            var spriteObject = new GameObject("CharacterSprite");
            spriteObject.layer = gameObject.layer;
            spriteObject.transform.SetParent(transform, false);
            // Lay the sprite flat: image-up becomes the player's forward (+Z).
            spriteObject.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            spriteObject.transform.localPosition = new Vector3(0f, StandingLocalY, 0f);
            spriteObject.transform.localScale = Vector3.one * VisualScale;

            spriteRenderer = spriteObject.AddComponent<SpriteRenderer>();
            spriteRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            spriteRenderer.receiveShadows = false;

            // Hide the capsule without touching Renderer.enabled, which PlayerVisibilityManager
            // drives every frame to show and hide players by line of sight.
            capsuleRenderer = GetComponent<MeshRenderer>();
            if (capsuleRenderer != null) capsuleRenderer.forceRenderingOff = true;

            Refresh(force: true);
        }

        private void OnDestroy()
        {
            if (capsuleRenderer != null) capsuleRenderer.forceRenderingOff = false;
        }

        private void LateUpdate()
        {
            if (!spritesAvailable) return;

            Refresh(force: false);
        }

        private void Refresh(bool force)
        {
            PlayerRole role = networkState != null ? networkState.Role : PlayerRole.Unassigned;
            bool alive = health == null || health.IsAlive.Value;
            if (!force && role == shownRole && alive == shownAlive) return;

            shownRole = role;
            shownAlive = alive;
            spriteRenderer.sprite = Pick(role, alive);
            spriteRenderer.color = alive ? Color.white : DownTint;
            spriteRenderer.transform.localPosition = new Vector3(0f, alive ? StandingLocalY : DownLocalY, 0f);
            // A body holds nothing. forceRenderingOff leaves Renderer.enabled and SetActive to the
            // weapon and visibility code that already drive them.
            // Looked up each time because the weapon block is created after spawn (UpdateWeaponVisual).
            if (weaponHolder == null) weaponHolder = transform.Find("WeaponHolder");
            if (weaponHolder != null)
            {
                var weaponRenderers = weaponHolder.GetComponentsInChildren<MeshRenderer>(true);
                for (int i = 0; i < weaponRenderers.Length; i++)
                {
                    weaponRenderers[i].forceRenderingOff = !alive;
                }
            }

            // Bodies draw under the living so a spectated teammate is never hidden by a corpse.
            spriteRenderer.sortingOrder = alive ? 1 : 0;
        }

        private Sprite Pick(PlayerRole role, bool alive)
        {
            if (role == PlayerRole.Assassin)
            {
                return !alive && assassinDown != null ? assassinDown : assassin;
            }
            if (role == PlayerRole.Police)
            {
                return !alive && policeDown != null ? policeDown : police;
            }
            if (!alive && policeDown != null) return policeDown;
            return unassigned != null ? unassigned : police;
        }
    }
}
