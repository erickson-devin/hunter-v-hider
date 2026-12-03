using UnityEngine;

namespace HunterVsHider.Player
{
    /// <summary>
    /// Replaces the placeholder capsule with a top-down character sprite lying flat on the ground.
    /// The sprite follows the player's role (Police / Assassin / unassigned) and swaps to a "down"
    /// pose when eliminated. Purely visual and local: it reads networked state, never writes it.
    /// Added at runtime by PlayerNetworkState.OnNetworkSpawn, so the prefab needs no wiring.
    /// Art comes from Resources/Sprites/Characters (drawn by Tools/Art/generate_character_sprites.py).
    /// It also draws the held weapon as a sprite (Resources/Sprites/Weapons, generate_weapon_sprites.py),
    /// chosen from the role and PlayerNetworkState.selectedWeaponID.
    /// </summary>
    public class PlayerSpriteVisual : MonoBehaviour
    {
        private const string ResourceFolder = "Sprites/Characters/";
        private const string WeaponFolder = "Sprites/Weapons/";

        /// <summary>The weapon sits just above the character sprite so it is never hidden by the body.</summary>
        private const float WeaponHeightAboveBody = 0.05f;

        /// <summary>
        /// Where the drawn hands are, in player-local metres (x right, z forward): Police hold a gun
        /// two-handed on the centre line, the Assassin holds a blade in the right hand.
        /// </summary>
        private static readonly Vector2 PoliceHands = new Vector2(0f, 0.62f);
        private static readonly Vector2 AssassinHand = new Vector2(0.41f, 0.50f);

        private struct WeaponPose
        {
            public Sprite sprite;
            public float length;       // world metres from butt / pommel to muzzle / tip
            public float gripFromBack; // metres from the back of the weapon to where it is held
        }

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
        private SpriteRenderer weaponRenderer;
        private Sprite rifle, shotgun, pistol, knife, throwingKnife;
        private int shownWeapon = int.MinValue;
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

            rifle = Resources.Load<Sprite>(WeaponFolder + "rifle");
            shotgun = Resources.Load<Sprite>(WeaponFolder + "shotgun");
            pistol = Resources.Load<Sprite>(WeaponFolder + "pistol");
            knife = Resources.Load<Sprite>(WeaponFolder + "knife");
            throwingKnife = Resources.Load<Sprite>(WeaponFolder + "throwing_knife");
            HasWeaponSprites = spritesAvailable && rifle != null && shotgun != null && pistol != null &&
                               knife != null && throwingKnife != null;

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

            if (HasWeaponSprites)
            {
                var weaponObject = new GameObject("WeaponSprite");
                weaponObject.layer = gameObject.layer;
                weaponObject.transform.SetParent(transform, false);
                weaponObject.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                weaponRenderer = weaponObject.AddComponent<SpriteRenderer>();
                weaponRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                weaponRenderer.receiveShadows = false;
                weaponRenderer.sortingOrder = 2;
            }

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
            int weaponId = networkState != null ? networkState.selectedWeaponID.Value : 0;
            if (!force && role == shownRole && alive == shownAlive && weaponId == shownWeapon) return;

            shownRole = role;
            shownAlive = alive;
            shownWeapon = weaponId;
            RefreshWeapon(role, weaponId, alive);
            spriteRenderer.sprite = Pick(role, alive);
            spriteRenderer.color = alive ? Color.white : DownTint;
            spriteRenderer.transform.localPosition = new Vector3(0f, alive ? StandingLocalY : DownLocalY, 0f);
            // The prefab's placeholder gun meshes are replaced by the weapon sprite, and a body holds
            // nothing either way. forceRenderingOff leaves Renderer.enabled and SetActive to the weapon
            // and visibility code that already drive them (PlayerVisibilityManager re-enables renderers).
            // Looked up each time because the fallback weapon block is created after spawn (UpdateWeaponVisual).
            if (weaponHolder == null) weaponHolder = transform.Find("WeaponHolder");
            if (weaponHolder != null)
            {
                var weaponRenderers = weaponHolder.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < weaponRenderers.Length; i++)
                {
                    weaponRenderers[i].forceRenderingOff = HasWeaponSprites || !alive;
                }
            }

            // Bodies draw under the living so a spectated teammate is never hidden by a corpse.
            spriteRenderer.sortingOrder = alive ? 1 : 0;
        }

        /// <summary>True when the weapon is drawn as a sprite, so the placeholder 3D block is not needed.</summary>
        public bool HasWeaponSprites { get; private set; }

        private void RefreshWeapon(PlayerRole role, int weaponId, bool alive)
        {
            if (weaponRenderer == null) return;

            bool isAssassin = role == PlayerRole.Assassin;
            WeaponPose pose = PickWeapon(isAssassin, weaponId);
            Vector2 hand = isAssassin ? AssassinHand : PoliceHands;

            // Every weapon sprite points image-up and fills its canvas, so scale sets its length.
            float spriteLength = pose.sprite.bounds.size.y;
            weaponRenderer.sprite = pose.sprite;
            weaponRenderer.transform.localScale = Vector3.one * (pose.length / spriteLength);
            // Slide the weapon forward so the grip, not its centre, sits in the hand.
            float centreZ = hand.y + pose.length * 0.5f - pose.gripFromBack;
            weaponRenderer.transform.localPosition = new Vector3(hand.x, StandingLocalY + WeaponHeightAboveBody, centreZ);
            weaponRenderer.forceRenderingOff = !alive; // a body holds nothing
        }

        private WeaponPose PickWeapon(bool isAssassin, int weaponId)
        {
            // Lengths are drawn larger than life to match the oversized character (VisualScale).
            if (isAssassin)
            {
                return weaponId == 0
                    ? new WeaponPose { sprite = knife, length = 0.75f, gripFromBack = 0.14f }
                    : new WeaponPose { sprite = throwingKnife, length = 0.6f, gripFromBack = 0.12f };
            }

            switch (weaponId)
            {
                case 1: return new WeaponPose { sprite = shotgun, length = 1.35f, gripFromBack = 0.55f };
                case 2: return new WeaponPose { sprite = pistol, length = 0.5f, gripFromBack = 0.1f };
                default: return new WeaponPose { sprite = rifle, length = 1.5f, gripFromBack = 0.6f };
            }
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
