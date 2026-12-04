using Unity.Netcode;
using UnityEngine;
using HunterVsHider.Managers;

namespace HunterVsHider.Player
{
    /// <summary>
    /// Local-only. Lets an Assassin place and remove traps from the prep-phase god view.
    /// It only sends requests; MatchManager validates and owns the trap list.
    /// </summary>
    public class TrapPlacementController : MonoBehaviour
    {
        private static TrapPlacementController _instance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            _instance = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (_instance != null || Object.FindAnyObjectByType<TrapPlacementController>() != null) return;
            var go = new GameObject("_TrapPlacementController");
            DontDestroyOnLoad(go);
            go.AddComponent<TrapPlacementController>();
        }

        private const float RemovePickRadius = 1.5f;

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }
            _instance = this;
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        private void Update()
        {
            if (!IsActive(out MatchManager mm, out ulong localClientId)) return;
            if (HunterVsHider.UI.GameInput.Blocked) return;

            bool placeAlarm = Input.GetKeyDown(KeyCode.Q);
            bool placeSnare = Input.GetKeyDown(KeyCode.E);
            bool remove = Input.GetKeyDown(KeyCode.X);
            if (!placeAlarm && !placeSnare && !remove) return;

            if (!TryGetCursorPoint(out Vector3 cursor)) return;

            if (placeAlarm)
            {
                mm.PlaceTrapServerRpc(TrapType.Alarm, cursor);
            }
            else if (placeSnare)
            {
                mm.PlaceTrapServerRpc(TrapType.Snare, cursor);
            }
            else if (TryFindOwnTrapNear(mm, localClientId, cursor, out ushort trapId))
            {
                mm.RemoveTrapServerRpc(trapId);
            }
        }

        private static bool IsActive(out MatchManager mm, out ulong localClientId)
        {
            localClientId = 0;
            mm = MatchManager.Instance;
            if (mm == null || !mm.IsSpawned || mm.CurrentState != MatchState.PrepPhase) return false;

            var nm = NetworkManager.Singleton;
            if (nm == null || nm.LocalClient == null || nm.LocalClient.PlayerObject == null) return false;

            var state = nm.LocalClient.PlayerObject.GetComponent<PlayerNetworkState>();
            if (state == null || state.Role != PlayerRole.Assassin) return false;

            localClientId = nm.LocalClientId;
            return true;
        }

        private static bool TryGetCursorPoint(out Vector3 point)
        {
            point = Vector3.zero;
            Camera cam = Camera.main;
            if (cam == null) return false;

            Ray ray = cam.ScreenPointToRay(Input.mousePosition);
            Plane floorPlane = new Plane(Vector3.up, Vector3.zero);
            if (!floorPlane.Raycast(ray, out float enter)) return false;

            Vector3 hit = ray.GetPoint(enter);
            point = new Vector3(hit.x, 0f, hit.z);
            return true;
        }

        private static bool TryFindOwnTrapNear(MatchManager mm, ulong localClientId, Vector3 cursor, out ushort trapId)
        {
            trapId = 0;
            bool found = false;
            float bestSqr = RemovePickRadius * RemovePickRadius;

            int count = mm.TrapCount;
            for (int i = 0; i < count; i++)
            {
                TrapState trap = mm.GetTrap(i);
                if (trap.ownerClientId != localClientId) continue;

                float dx = trap.x - cursor.x;
                float dz = trap.z - cursor.z;
                float sqr = dx * dx + dz * dz;
                if (sqr > bestSqr) continue;

                bestSqr = sqr;
                trapId = trap.id;
                found = true;
            }
            return found;
        }
    }
}
