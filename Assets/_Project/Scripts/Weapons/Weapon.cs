using System.Collections;
using UnityEngine;

namespace HunterVsHider.Weapons
{
    public class Weapon : MonoBehaviour
    {
        [Header("Configuration")]
        public WeaponData weaponData;

        [Header("References")]
        [SerializeField] protected Transform muzzlePoint;

        [Header("Audio Settings")]
        [SerializeField] protected AudioClip fireSFX;
        [SerializeField] protected AudioClip reloadSFX;
        [SerializeField] protected AudioClip dryFireSFX;
        [SerializeField] protected AudioClip impactSFX;

        protected AudioSource audioSource;
        protected int currentAmmo;
        protected float nextTimeToFire = 0f;
        protected bool isReloading = false;

        public int CurrentAmmo => currentAmmo;
        public int currentMagazineAmmo { get => currentAmmo; set => currentAmmo = value; }
        public int MaxAmmo => (weaponData != null) ? weaponData.maxAmmo : 30;
        public int maxMagazineAmmo => MaxAmmo;
        public bool IsInfiniteAmmo => (weaponData != null) && weaponData.isInfiniteAmmo;
        public bool CanReload => (weaponData != null) && weaponData.canReload && !weaponData.isInfiniteAmmo;
        public bool IsReloading => isReloading;
        public WeaponType Type => (weaponData != null) ? weaponData.weaponType : WeaponType.Firearm;
        public Transform MuzzlePoint => muzzlePoint != null ? muzzlePoint : transform;

        public AudioClip FireSFX
        {
            get
            {
                if (weaponData != null)
                {
                    if (weaponData.fireSound != null) return weaponData.fireSound;
                    if (weaponData.attackSFX != null) return weaponData.attackSFX;
                }
                return fireSFX;
            }
        }

        protected virtual void Awake()
        {
            InitializeAudio();
            InitializeAmmo();
        }

        protected virtual void Start()
        {
            if (muzzlePoint == null)
            {
                muzzlePoint = transform.Find("MuzzlePoint");
                if (muzzlePoint == null) muzzlePoint = transform;
            }
        }

        public void InitializeAmmo()
        {
            currentAmmo = (weaponData != null) ? weaponData.maxAmmo : 30;
            isReloading = false;
        }

        public virtual void ResetWeaponState()
        {
            StopAllCoroutines();
            isReloading = false;
            if (weaponData != null)
            {
                weaponData.isInfiniteReserve = true;
                currentAmmo = weaponData.maxAmmo;
            }
            else
            {
                currentAmmo = MaxAmmo;
            }
            InitializeAudio();
            Debug.Log($"[Weapon] ResetWeaponState on {gameObject.name}: currentMagazineAmmo = {currentAmmo}/{MaxAmmo}, isReloading = false, infiniteReserve = true.");
        }

        public virtual void InitializeAudio()
        {
            audioSource = GetComponent<AudioSource>();
            if (audioSource == null)
            {
                audioSource = gameObject.AddComponent<AudioSource>();
            }
            audioSource.playOnAwake = false;
            audioSource.spatialBlend = 0.0f; // Ensure audible 2D/pan audio for player
            audioSource.volume = 1.0f;

            if (weaponData != null)
            {
                if (weaponData.fireSound != null) fireSFX = weaponData.fireSound;
                else if (weaponData.attackSFX != null) fireSFX = weaponData.attackSFX;

                if (weaponData.reloadSFX != null) reloadSFX = weaponData.reloadSFX;
                if (weaponData.dryFireSFX != null) dryFireSFX = weaponData.dryFireSFX;
                if (weaponData.impactSFX != null) impactSFX = weaponData.impactSFX;
            }
        }

        /// <summary>
        /// Local feedback for the player holding the weapon. A clip assigned on the weapon or its data
        /// wins; otherwise the shared game sound is used (Effects/GameAudio). Other clients hear the
        /// attack through GameAudio.PlayAttack once the server has accepted it.
        /// </summary>
        protected void PlayLocal(AudioClip assigned, HunterVsHider.Effects.Sfx fallback, float volume)
        {
            if (audioSource == null) return;
            AudioClip clip = assigned != null ? assigned : HunterVsHider.Effects.GameAudio.Clip(fallback);
            if (clip != null) audioSource.PlayOneShot(clip, volume);
        }

        protected void PlayLocalAttack(float volume)
        {
            PlayLocal(FireSFX, HunterVsHider.Effects.GameAudio.AttackSfx(weaponData), volume);
        }

        protected virtual void OnDisable()
        {
            StopAllCoroutines();
            isReloading = false;
        }

        public virtual void TryFire()
        {
            Shoot();
        }

        /// <summary>
        /// Tells the server this weapon attacked. The client never decides damage: the server checks the
        /// request and does its own hit test (PlayerWeaponManager.RequestAttackServerRpc). Everything
        /// else in the Execute* methods is local feedback only (sound, ammo counter, debug rays).
        /// Call it AFTER the local feedback: on the host the request runs at once, and a kill removes
        /// the victim's collider before a later local ray could find it.
        /// </summary>
        protected void RequestServerAttack(Vector3 direction)
        {
            var manager = GetComponentInParent<HunterVsHider.Player.PlayerWeaponManager>();
            if (manager != null) manager.RequestAttack(this, direction);
        }

        public virtual void Shoot()
        {
            if (isReloading) return;

            var health = GetComponentInParent<HunterVsHider.Player.HealthComponent>();
            if (health != null && !health.IsAlive.Value) return;

            WeaponType wType = (weaponData != null) ? weaponData.weaponType : WeaponType.Firearm;

            switch (wType)
            {
                case WeaponType.Melee:
                    ExecuteMeleeSlash();
                    break;
                case WeaponType.Throwable:
                    ExecuteThrowableLaunch();
                    break;
                case WeaponType.Firearm:
                default:
                    ExecuteFirearmShot();
                    break;
            }
        }

        protected virtual void ExecuteMeleeSlash()
        {
            float rate = (weaponData != null) ? weaponData.fireRate : 0.5f;
            if (Time.time < nextTimeToFire) return;
            nextTimeToFire = Time.time + rate;

            PlayLocalAttack(0.7f);

            Vector3 forward = transform.root.forward;

            // The hit sound comes back with the server's result (GameAudio.PlayAttack).
            RequestServerAttack(forward);
        }

        protected virtual void ExecuteThrowableLaunch()
        {
            if (currentAmmo <= 0 && MaxAmmo > 0)
            {
                PlayLocal(dryFireSFX, HunterVsHider.Effects.Sfx.DryFire, 0.5f);
                return;
            }

            float rate = (weaponData != null) ? weaponData.fireRate : 0.5f;
            if (Time.time < nextTimeToFire) return;
            nextTimeToFire = Time.time + rate;

            PlayLocalAttack(0.8f);

            if (!IsInfiniteAmmo && MaxAmmo > 0)
            {
                currentAmmo--;
            }

            Vector3 origin = (muzzlePoint != null) ? muzzlePoint.position : transform.position;
            Vector3 forward = transform.root.forward;

            RequestServerAttack(forward);

            Debug.DrawRay(origin, forward * ((weaponData != null) ? weaponData.maxRange : 15.0f), Color.yellow, 1.0f);
        }

        protected virtual void ExecuteFirearmShot()
        {
            if (currentAmmo <= 0 && MaxAmmo > 0)
            {
                PlayLocal(dryFireSFX, HunterVsHider.Effects.Sfx.DryFire, 0.5f);
                return;
            }

            float rate = (weaponData != null) ? weaponData.fireRate : 0.15f;
            if (Time.time < nextTimeToFire) return;
            nextTimeToFire = Time.time + rate;

            PlayLocalAttack(0.8f);

            if (!IsInfiniteAmmo && MaxAmmo > 0)
            {
                currentAmmo--;
            }

            Vector3 forward = (muzzlePoint != null) ? muzzlePoint.forward : transform.forward;

            // One request per trigger pull; the server rolls its own pellet spread.
            RequestServerAttack(forward);
        }

        public virtual void Reload()
        {
            if (!gameObject.activeInHierarchy) return;
            if (!CanReload || isReloading || currentAmmo >= MaxAmmo)
            {
                return;
            }

            StartCoroutine(ReloadCoroutine());
        }

        public void CancelReload()
        {
            StopAllCoroutines();
            isReloading = false;
        }

        public void ResetReloadState()
        {
            StopAllCoroutines();
            isReloading = false;
        }

        protected virtual IEnumerator ReloadCoroutine()
        {
            isReloading = true;

            PlayLocal(reloadSFX, HunterVsHider.Effects.Sfx.Reload, 0.7f);

            float time = (weaponData != null) ? weaponData.reloadTime : 1.5f;
            yield return new WaitForSeconds(time);

            // With infinite reserves (isInfiniteReserve = true), magazines always fill to 100% capacity
            currentAmmo = MaxAmmo;
            isReloading = false;
        }
    }
}
