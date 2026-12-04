using UnityEngine;
using Unity.Netcode;
using HunterVsHider.Weapons;
using HunterVsHider.Vision;

namespace HunterVsHider.Player
{
    public class PlayerWeaponManager : NetworkBehaviour
    {
        [Header("Equipped Weapon Slots (0: Primary/Rifle, 1: Shotgun, 2: Pistol)")]
        public Weapon[] weaponSlots = new Weapon[3];

        [Header("Networked Projectile Prefabs")]
        public GameObject throwingKnifePrefab;

        private Weapon activeWeapon;
        private int activeSlotIndex = 0;
        private PlayerNetworkState playerNetworkState;

        public Weapon ActiveWeapon => activeWeapon;
        public int ActiveSlotIndex => activeSlotIndex;

        // Legacy compatibility properties
        public Weapon slot1Weapon => (weaponSlots != null && weaponSlots.Length > 0) ? weaponSlots[0] : null;
        public Weapon slot2Weapon => (weaponSlots != null && weaponSlots.Length > 1) ? weaponSlots[1] : null;

        public Gun ActiveGun => activeWeapon as Gun;
        public Transform ActiveMuzzlePoint => activeWeapon != null ? activeWeapon.MuzzlePoint : null;

        private void Awake()
        {
            playerNetworkState = GetComponent<PlayerNetworkState>();
            EnsureWeaponHolderAndWeapons();
        }

        private void Start()
        {
            InitializeLoadoutForCurrentRole();
        }

        public void EnsureWeaponHolderAndWeapons()
        {
            Transform holder = transform.Find("WeaponHolder");
            if (holder == null)
            {
                GameObject holderObj = new GameObject("WeaponHolder");
                holderObj.transform.SetParent(transform, false);
                holderObj.transform.localPosition = new Vector3(0.25f, 0.5f, 0.4f);
                holder = holderObj.transform;
            }

            if (weaponSlots == null || weaponSlots.Length != 3)
            {
                weaponSlots = new Weapon[3];
            }
        }

        public void InitializeLoadoutForCurrentRole()
        {
            PlayerRole currentRole = PlayerRole.Police;
            if (playerNetworkState != null && playerNetworkState.Role != PlayerRole.Unassigned)
            {
                currentRole = playerNetworkState.Role;
            }

            SetupRoleLoadout(currentRole);
        }

        public void SetupRoleLoadout(PlayerRole role)
        {
            Transform holder = transform.Find("WeaponHolder");
            if (holder == null)
            {
                EnsureWeaponHolderAndWeapons();
                holder = transform.Find("WeaponHolder");
            }

            if (role == PlayerRole.Assassin)
            {
                SetupAssassinWeapons(holder);
            }
            else
            {
                SetupPoliceWeapons(holder);
            }

            // Default equip Slot 0
            EquipSlot(0);
        }

        private void SetupAssassinWeapons(Transform holder)
        {
            weaponSlots = new Weapon[3];

            // 1. Slot 0 (Key 1): Slash Knife (Melee, Infinite)
            Transform knifeTrans = holder.Find("Weapon_SlashKnife");
            if (knifeTrans == null)
            {
                GameObject knifeObj = new GameObject("Weapon_SlashKnife");
                knifeObj.transform.SetParent(holder, false);
                knifeTrans = knifeObj.transform;
            }

            Weapon slashKnife = knifeTrans.GetComponent<Weapon>();
            if (slashKnife == null) slashKnife = knifeTrans.gameObject.AddComponent<Weapon>();

            WeaponData knifeData = ScriptableObject.CreateInstance<WeaponData>();
            knifeData.weaponName = "Slash Knife";
            knifeData.weaponType = WeaponType.Melee;
            knifeData.baseDamage = 100f; // Assassin Melee 100 HP
            knifeData.damage = 100f;
            knifeData.meleeRange = 1.8f;
            knifeData.maxRange = 1.8f;
            knifeData.meleeArcAngle = 90f;
            knifeData.fireRate = 0.5f;
            knifeData.viewAngle = 360f;
            knifeData.viewDistance = 12f;
            knifeData.requiresLineOfSightMultiplier = false;
            knifeData.isInfiniteAmmo = true;
            knifeData.canReload = false;
            slashKnife.weaponData = knifeData;
            slashKnife.InitializeAmmo();

            weaponSlots[0] = slashKnife;

            // 2. Slot 1 (Key 2): Throwing Knives (Throwable, 25 Knives, Non-reloadable)
            Transform throwTrans = holder.Find("Weapon_ThrowingKnives");
            if (throwTrans == null)
            {
                GameObject throwObj = new GameObject("Weapon_ThrowingKnives");
                throwObj.transform.SetParent(holder, false);
                throwTrans = throwObj.transform;
            }

            Weapon throwingKnives = throwTrans.GetComponent<Weapon>();
            if (throwingKnives == null) throwingKnives = throwTrans.gameObject.AddComponent<Weapon>();

            WeaponData throwData = ScriptableObject.CreateInstance<WeaponData>();
            throwData.weaponName = "Throwing Knives";
            throwData.weaponType = WeaponType.Throwable;
            throwData.baseDamage = 10f; // Throwing Knife 10 HP
            throwData.damage = 10f;
            throwData.maxRange = 15f;
            throwData.range = 15f;
            throwData.projectileSpeed = 22.0f;
            throwData.fireRate = 0.4f;
            throwData.maxAmmo = 25;
            throwData.viewAngle = 360f;
            throwData.viewDistance = 12f;
            throwData.requiresLineOfSightMultiplier = false;
            throwData.isInfiniteAmmo = false;
            throwData.canReload = false;
            throwingKnives.weaponData = throwData;
            throwingKnives.InitializeAmmo();

            weaponSlots[1] = throwingKnives;
            weaponSlots[2] = null;

            Debug.Log("[PlayerWeaponManager] Configured Assassin Loadout: Slot 0 (Slash Knife - 100 HP), Slot 1 (Throwing Knives - 10 HP x25).");
        }

        private void SetupPoliceWeapons(Transform holder)
        {
            weaponSlots = CreatePoliceWeaponSlots(holder);
        }

        private Weapon[] CreatePoliceWeaponSlots(Transform holder)
        {
            Weapon[] slots = new Weapon[3];

            // 1. Slot 0 (Key 1): Tactical Rifle (Narrow beam, Long range)
            Transform rifleTrans = holder.Find("Gun_Rifle");
            if (rifleTrans == null) rifleTrans = holder.Find("Weapon_Rifle");
            if (rifleTrans == null)
            {
                GameObject rifleObj = new GameObject("Gun_Rifle");
                rifleObj.transform.SetParent(holder, false);
                rifleTrans = rifleObj.transform;
            }

            Weapon rifle = rifleTrans.GetComponent<Weapon>();
            if (rifle == null) rifle = rifleTrans.gameObject.AddComponent<Gun>();

            WeaponData rifleData = ScriptableObject.CreateInstance<WeaponData>();
            rifleData.weaponName = "Tactical Rifle";
            rifleData.weaponType = WeaponType.Firearm;
            rifleData.baseDamage = 20f; // Police Gun 20 HP
            rifleData.damage = 20f;
            rifleData.maxRange = 30f;
            rifleData.range = 30f;
            rifleData.fireRate = 0.12f;
            rifleData.maxAmmo = 30;
            rifleData.reloadTime = 2.0f;
            rifleData.viewAngle = 45.0f;
            rifleData.viewDistance = 24.0f;
            rifleData.requiresLineOfSightMultiplier = true;
            rifleData.isInfiniteReserve = true;
            rifleData.canReload = true;
            rifle.weaponData = rifleData;
            rifle.InitializeAudio();
            rifle.InitializeAmmo();

            slots[0] = rifle;

            // 2. Slot 1 (Key 2): Combat Shotgun (Flood light, CQC Wide spread)
            Transform shotgunTrans = holder.Find("Gun_Shotgun");
            if (shotgunTrans == null) shotgunTrans = holder.Find("Weapon_Shotgun");
            if (shotgunTrans == null)
            {
                GameObject shotgunObj = new GameObject("Gun_Shotgun");
                shotgunObj.transform.SetParent(holder, false);
                shotgunTrans = shotgunObj.transform;
            }

            Weapon shotgun = shotgunTrans.GetComponent<Weapon>();
            if (shotgun == null) shotgun = shotgunTrans.gameObject.AddComponent<Gun>();

            WeaponData shotgunData = ScriptableObject.CreateInstance<WeaponData>();
            shotgunData.weaponName = "Combat Shotgun";
            shotgunData.weaponType = WeaponType.Firearm;
            shotgunData.baseDamage = 20f; // 20 HP
            shotgunData.damage = 20f;
            shotgunData.pellets = 1;
            shotgunData.maxRange = 30f;
            shotgunData.range = 30f;
            shotgunData.fireRate = 0.7f;
            shotgunData.maxAmmo = 8;
            shotgunData.reloadTime = 2.5f;
            shotgunData.viewAngle = 110.0f;
            shotgunData.viewDistance = 10.0f;
            shotgunData.requiresLineOfSightMultiplier = true;
            shotgunData.isInfiniteReserve = true;
            shotgunData.canReload = true;
            shotgun.weaponData = shotgunData;
            shotgun.InitializeAudio();
            shotgun.InitializeAmmo();

            slots[1] = shotgun;

            // 3. Slot 2 (Key 3): Pistol (Balanced tactical cone)
            Transform pistolTrans = holder.Find("Gun_Pistol");
            if (pistolTrans == null) pistolTrans = holder.Find("Weapon_Pistol");
            if (pistolTrans == null)
            {
                GameObject pistolObj = new GameObject("Gun_Pistol");
                pistolObj.transform.SetParent(holder, false);
                pistolTrans = pistolObj.transform;
            }

            Weapon pistol = pistolTrans.GetComponent<Weapon>();
            if (pistol == null) pistol = pistolTrans.gameObject.AddComponent<Gun>();

            WeaponData pistolData = ScriptableObject.CreateInstance<WeaponData>();
            pistolData.weaponName = "Pistol";
            pistolData.weaponType = WeaponType.Firearm;
            pistolData.baseDamage = 20f; // 20 HP
            pistolData.damage = 20f;
            pistolData.maxRange = 30f;
            pistolData.range = 30f;
            pistolData.fireRate = 0.22f;
            pistolData.maxAmmo = 15;
            pistolData.reloadTime = 1.4f;
            pistolData.viewAngle = 75.0f;
            pistolData.viewDistance = 16.0f;
            pistolData.requiresLineOfSightMultiplier = true;
            pistolData.isInfiniteReserve = true;
            pistolData.canReload = true;
            pistol.weaponData = pistolData;
            pistol.InitializeAudio();
            pistol.InitializeAmmo();

            slots[2] = pistol;

            weaponSlots = slots;
            ResetAllWeaponStates();

            Debug.Log("[PlayerWeaponManager] Configured Police Loadout: Slot 0 (Rifle - 20 HP / 30m), Slot 1 (Shotgun - 20 HP / 30m), Slot 2 (Pistol - 20 HP / 30m).");
            return slots;
        }

        public void HideAllWeaponVisuals()
        {
            if (weaponSlots == null) return;
            for (int i = 0; i < weaponSlots.Length; i++)
            {
                if (weaponSlots[i] != null)
                {
                    weaponSlots[i].gameObject.SetActive(false);
                }
            }
        }

        public void ShowActiveWeaponVisual()
        {
            if (activeWeapon != null)
            {
                activeWeapon.gameObject.SetActive(true);
            }
        }

        /// <summary>
        /// Resets state on all equipped weapons: cancels any active reload coroutines, resets isReloading to false,
        /// restores currentMagazineAmmo to maximum capacity, and enforces infinite reserves.
        /// </summary>
        public void ResetAllWeaponStates()
        {
            if (weaponSlots == null) return;

            for (int i = 0; i < weaponSlots.Length; i++)
            {
                Weapon weapon = weaponSlots[i];
                if (weapon != null)
                {
                    weapon.ResetWeaponState();
                }
            }

            ResetServerAttackState();

            Debug.Log($"[PlayerWeaponManager] ResetAllWeaponStates executed: all equipped weapons reset to max magazine capacity with infinite reserves and reload coroutines cancelled.");
        }

        #region Server-authoritative attacks

        // A client sends only its intent: which slot it fired and in which direction.
        // The server decides everything else. It takes the weapon stats from its own copy of this
        // player's loadout (every peer builds the same loadout from the role), limits the rate of
        // fire and the ammunition, and does the hit test itself from where IT sees the attacker:
        // the client is never asked where the attack starts. There is no lag compensation, so hits
        // are judged against where the server sees both players.

        /// <summary>Attacks allowed back to back before the fire-rate limit bites. Absorbs network jitter.</summary>
        private const float AttackBurstAllowance = 2f;

        /// <summary>A pause in all firing of this fraction of the reload time counts as a reload on the server.</summary>
        private const float ReloadTolerance = 0.8f;

        /// <summary>
        /// The slash is measured from the player's centre on the server; the held blade sits about this
        /// far in front of it, so the reach matches what the attacker sees.
        /// </summary>
        private const float MeleeReachFromCentre = 0.5f;

        private const int SlotCount = 3;

        // One fire-rate budget shared by every slot, so swapping weapons cannot multiply the rate of fire.
        private float serverAttackTokens;
        private float serverLastTokenTime;
        private float serverLastAttackTime;
        private readonly int[] serverAmmo = new int[SlotCount];

        private static readonly RaycastHit[] hitBuffer = new RaycastHit[32];
        private static readonly Collider[] overlapBuffer = new Collider[32];
        private static readonly System.Collections.Generic.List<HealthComponent> meleeVictims =
            new System.Collections.Generic.List<HealthComponent>();
        private static readonly System.Collections.Generic.IComparer<RaycastHit> hitDistanceComparer =
            System.Collections.Generic.Comparer<RaycastHit>.Create((a, b) => a.distance.CompareTo(b.distance));

        private void ResetServerAttackState()
        {
            serverAttackTokens = AttackBurstAllowance;
            serverLastTokenTime = 0f;
            serverLastAttackTime = 0f;
            for (int i = 0; i < SlotCount; i++)
            {
                Weapon weapon = (weaponSlots != null && i < weaponSlots.Length) ? weaponSlots[i] : null;
                serverAmmo[i] = (weapon != null && weapon.weaponData != null) ? weapon.weaponData.maxAmmo : 0;
            }
        }

        public int GetSlotIndex(Weapon weapon)
        {
            if (weapon == null || weaponSlots == null) return -1;
            for (int i = 0; i < weaponSlots.Length; i++)
            {
                if (weaponSlots[i] == weapon) return i;
            }
            return -1;
        }

        /// <summary>Owner-side entry point, called by Weapon when it fires.</summary>
        public void RequestAttack(Weapon weapon, Vector3 direction)
        {
            if (!IsSpawned || !IsOwner) return;

            int slot = GetSlotIndex(weapon);
            if (slot < 0) return;

            RequestAttackServerRpc(slot, direction);
        }

        [Rpc(SendTo.Server)]
        private void RequestAttackServerRpc(int slotIndex, Vector3 direction, RpcParams rpcParams = default)
        {
            // Only the player's own client may attack as that player.
            if (rpcParams.Receive.SenderClientId != OwnerClientId) return;

            var match = HunterVsHider.Managers.MatchManager.Instance;
            if (match != null && match.CurrentState != HunterVsHider.Managers.MatchState.CombatPhase) return;

            var ownHealth = GetComponent<HealthComponent>();
            if (ownHealth != null && !ownHealth.IsAlive.Value) return;

            // Someone who joined mid-round is parked without a role until the next one.
            var ownState = GetComponent<PlayerNetworkState>();
            if (ownState != null && ownState.Role == PlayerRole.Unassigned) return;

            if (weaponSlots == null || slotIndex < 0 || slotIndex >= weaponSlots.Length || slotIndex >= SlotCount) return;
            Weapon weapon = weaponSlots[slotIndex];
            if (weapon == null || weapon.weaponData == null) return;
            WeaponData data = weapon.weaponData;

            if (!IsFinite(direction)) return;
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.0001f) return;
            direction.Normalize();

            if (!ConsumeServerAttack(slotIndex, data)) return;

            // Every attack starts at the centre of the attacker as the server sees it. That cannot be
            // pushed through a wall or toward a victim, and a target standing against the muzzle is
            // still in front of the ray (the attacker's own colliders are skipped).
            Vector3 origin = transform.position;
            int wallMask = LayerMask.GetMask("Obstacle", "ObstacleHigh");

            // Where each ray or slash ended, for the effects every client draws. Bit i of hitMask = ends[i] is a player.
            Vector3[] ends;
            int hitMask = 0;

            switch (data.weaponType)
            {
                case WeaponType.Melee:
                    ends = ServerMeleeSlash(origin, direction, data, wallMask);
                    hitMask = (1 << ends.Length) - 1;
                    break;

                case WeaponType.Throwable:
                    ends = new Vector3[1];
                    if (ServerHitscan(origin, direction, data.maxRange, data.baseDamage, out ends[0])) hitMask = 1;
                    break;

                default:
                    int pellets = Mathf.Clamp(data.pellets, 1, 16);
                    ends = new Vector3[pellets];
                    for (int p = 0; p < pellets; p++)
                    {
                        Vector3 shotDirection = direction;
                        if (pellets > 1 && data.spreadAngle > 0.01f)
                        {
                            float yaw = Random.Range(-data.spreadAngle, data.spreadAngle) * 0.5f;
                            shotDirection = Quaternion.AngleAxis(yaw, Vector3.up) * direction;
                        }
                        if (ServerHitscan(origin, shotDirection, data.maxRange, data.baseDamage, out ends[p])) hitMask |= 1 << p;
                    }
                    break;
            }

            AttackEffectsClientRpc((byte)data.weaponType, (byte)slotIndex, origin, direction, ends, hitMask);

            // Attacking is loud: the other team gets a ping (MatchManager.Noise).
            if (match != null) match.ServerReportAttackNoise(this, origin);
        }

        /// <summary>
        /// Cosmetic only: the sound of the attack, and the tracers, muzzle flash, slash arc, thrown knife and
        /// hit sparks, on every client. The slot says which weapon it was (every peer builds the same loadout).
        /// </summary>
        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void AttackEffectsClientRpc(byte weaponType, byte slot, Vector3 origin, Vector3 direction, Vector3[] ends, int hitMask)
        {
            WeaponData data = (weaponSlots != null && slot < weaponSlots.Length && weaponSlots[slot] != null)
                ? weaponSlots[slot].weaponData
                : null;

            // Sound does not depend on seeing the attacker; the visuals do.
            HunterVsHider.Effects.GameAudio.PlayAttack(this, data, (WeaponType)weaponType, origin, ends, hitMask);
            HunterVsHider.Effects.CombatEffects.PlayAttack(this, (WeaponType)weaponType, origin, direction, ends, hitMask);
        }

        /// <summary>
        /// Server-side fire-rate and ammunition bookkeeping. Returns false when this attack is not allowed.
        /// The fire rate is a token bucket: on average one attack per fireRate seconds, with a small burst
        /// so two shots that arrive bunched together by the network are both accepted. The bucket is shared
        /// by all slots and refills at the pace of the weapon being fired, so the best a client can do by
        /// switching weapons is the rate of its fastest one.
        /// </summary>
        private bool ConsumeServerAttack(int slot, WeaponData data)
        {
            float now = Time.time;
            float interval = Mathf.Max(0.02f, data.fireRate);

            serverAttackTokens = Mathf.Min(AttackBurstAllowance,
                serverAttackTokens + (now - serverLastTokenTime) / interval);
            serverLastTokenTime = now;
            if (serverAttackTokens < 1f) return false;

            bool usesAmmo = data.weaponType != WeaponType.Melee && !data.isInfiniteAmmo && data.maxAmmo > 0;
            if (usesAmmo)
            {
                // Reloading is local to the client. The server grants a full magazine after a pause in
                // ALL firing long enough to have been a reload, which is the most a real reload could give
                // (a real reload is cancelled by switching weapons, so firing another slot is not a pause).
                if (data.canReload && now - serverLastAttackTime >= data.reloadTime * ReloadTolerance)
                {
                    serverAmmo[slot] = data.maxAmmo;
                }
                if (serverAmmo[slot] <= 0) return false;
                serverAmmo[slot]--;
            }

            serverAttackTokens -= 1f;
            serverLastAttackTime = now;
            return true;
        }

        /// <summary>The first thing the ray meets takes the shot: a wall stops it, a player is damaged.</summary>
        /// <returns>True when a player took the shot. <paramref name="end"/> is where the ray stopped.</returns>
        private bool ServerHitscan(Vector3 origin, Vector3 direction, float range, float damage, out Vector3 end)
        {
            end = origin + direction * Mathf.Max(0f, range);
            int mask = ~LayerMask.GetMask("Ignore Raycast", "UI");
            int count = Physics.RaycastNonAlloc(origin, direction, hitBuffer, Mathf.Max(0f, range), mask, QueryTriggerInteraction.Ignore);
            System.Array.Sort(hitBuffer, 0, count, hitDistanceComparer);

            for (int i = 0; i < count; i++)
            {
                Collider col = hitBuffer[i].collider;
                if (col == null || col.transform.IsChildOf(transform)) continue; // never the shooter

                end = hitBuffer[i].point;
                var target = col.GetComponentInParent<HealthComponent>();
                if (target != null)
                {
                    target.ApplyDamageServerSide(damage, OwnerClientId);
                    Debug.Log($"[PlayerWeaponManager] Client {OwnerClientId} hit client {target.OwnerClientId} for {damage}.");
                    return true;
                }
                return false;
            }
            return false;
        }

        /// <summary>Damages every player inside the slash arc that is not behind a wall.</summary>
        /// <returns>The position of every player the slash hit.</returns>
        private Vector3[] ServerMeleeSlash(Vector3 origin, Vector3 direction, WeaponData data, int wallMask)
        {
            int mask = ~LayerMask.GetMask("Ignore Raycast", "UI");
            float reach = Mathf.Max(0f, data.meleeRange) + MeleeReachFromCentre;
            int count = Physics.OverlapSphereNonAlloc(origin, reach, overlapBuffer, mask, QueryTriggerInteraction.Ignore);

            meleeVictims.Clear();
            for (int i = 0; i < count; i++)
            {
                Collider col = overlapBuffer[i];
                if (col == null || col.transform.IsChildOf(transform)) continue;

                var target = col.GetComponentInParent<HealthComponent>();
                if (target == null || meleeVictims.Contains(target)) continue;

                Vector3 toTarget = target.transform.position - origin;
                toTarget.y = 0f;
                bool inArc = toTarget.magnitude <= 0.05f ||
                             Vector3.Angle(direction, toTarget) <= data.meleeArcAngle * 0.5f;
                if (!inArc) continue;

                Vector3 targetPoint = new Vector3(target.transform.position.x, origin.y, target.transform.position.z);
                if (Physics.Linecast(origin, targetPoint, wallMask, QueryTriggerInteraction.Ignore)) continue;

                meleeVictims.Add(target);
            }

            Vector3[] victimPositions = new Vector3[meleeVictims.Count];
            for (int i = 0; i < meleeVictims.Count; i++)
            {
                victimPositions[i] = meleeVictims[i].transform.position;
                meleeVictims[i].ApplyDamageServerSide(data.baseDamage, OwnerClientId);
                Debug.Log($"[PlayerWeaponManager] Client {OwnerClientId} slashed client {meleeVictims[i].OwnerClientId} for {data.baseDamage}.");
            }
            meleeVictims.Clear();
            return victimPositions;
        }

        private static bool IsFinite(Vector3 v)
        {
            return !(float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z) ||
                     float.IsInfinity(v.x) || float.IsInfinity(v.y) || float.IsInfinity(v.z));
        }

        #endregion

        private void Update()
        {
            // If dead, block all weapon input
            var health = GetComponent<HealthComponent>();
            if (health != null && !health.IsAlive.Value) return;

            // If networked, only accept input from the owning client
            var netObj = GetComponent<Unity.Netcode.NetworkObject>();
            if (netObj != null && netObj.IsSpawned && !netObj.IsOwner) return;

            // A menu is open or the player is typing.
            if (HunterVsHider.UI.GameInput.Blocked) return;

            // 3-Weapon Slot Swapping
            if (Input.GetKeyDown(KeyCode.Alpha1))
            {
                EquipSlot(0);
            }
            else if (Input.GetKeyDown(KeyCode.Alpha2))
            {
                EquipSlot(1);
            }
            else if (Input.GetKeyDown(KeyCode.Alpha3))
            {
                EquipSlot(2);
            }

            if (activeWeapon == null) return;

            // Firing & Reloading Input
            if ((Input.GetButton("Fire1") || Input.GetMouseButton(0)) && !HunterVsHider.UI.UIKit.IsPointerOverUI())
            {
                activeWeapon.Shoot();
            }

            if (Input.GetKeyDown(KeyCode.R))
            {
                activeWeapon.Reload();
            }
        }

        public void EquipSlot(int slotIndex)
        {
            if (weaponSlots == null || slotIndex < 0 || slotIndex >= weaponSlots.Length) return;
            Weapon targetWeapon = weaponSlots[slotIndex];
            if (targetWeapon == null) return;

            activeSlotIndex = slotIndex;

            // 1. Cancel and stop reload on all outgoing weapons BEFORE deactivating them
            for (int i = 0; i < weaponSlots.Length; i++)
            {
                if (weaponSlots[i] != null && i != slotIndex)
                {
                    weaponSlots[i].CancelReload();
                    weaponSlots[i].gameObject.SetActive(false);
                }
            }

            // 2. Activate target weapon FIRST before any operations
            targetWeapon.gameObject.SetActive(true);
            targetWeapon.ResetReloadState();

            activeWeapon = targetWeapon;
            Debug.Log($"[PlayerWeaponManager] Equipped Slot {slotIndex}: {activeWeapon.weaponData?.weaponName ?? activeWeapon.name}");

            // 3. Notify dynamic vision cone for smooth real-time FOV transition (Police only)
            if (playerNetworkState == null || playerNetworkState.Role == PlayerRole.Police)
            {
                if (activeWeapon.weaponData != null)
                {
                    var dynamicFov = GetComponentInChildren<DynamicFOV>();
                    if (dynamicFov != null)
                    {
                        dynamicFov.UpdateWeaponVisionProfile(activeWeapon.weaponData.viewAngle, activeWeapon.weaponData.viewDistance, 0.2f);
                    }
                }
            }

            // 4. Sync visual model ID to network observers
            if (playerNetworkState != null && playerNetworkState.IsOwner)
            {
                playerNetworkState.CmdSelectWeapon(slotIndex);
            }
        }

        // Backward compatibility helpers
        public void EquipSlot1() => EquipSlot(0);
        public void EquipSlot2() => EquipSlot(1);
    }
}
