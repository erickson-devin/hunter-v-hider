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

        private void OnGUI()
        {
            if (!IsActive(out MatchManager mm, out ulong localClientId)) return;

            int alarms = mm.CountTraps(localClientId, TrapType.Alarm);
            int snares = mm.CountTraps(localClientId, TrapType.Snare);

            GUI.backgroundColor = new Color(0.12f, 0.06f, 0.08f, 0.95f);
            GUILayout.BeginArea(new Rect(20, Screen.height - 250, 380, 100), GUI.skin.box);

            GUILayout.Label("<size=14><b>TRAPS</b></size>");
            GUILayout.Label("<color=#FF8888><size=11>Aim with the cursor. Police cannot see traps until a snare is sprung.</size></color>");
            GUILayout.Space(4);
            GUILayout.Label($"<size=11>Tripwire <b>[Q]</b> {alarms}/{MatchManager.MaxAlarmsPerAssassin}    " +
                            $"Snare <b>[E]</b> {snares}/{MatchManager.MaxSnaresPerAssassin}    " +
                            $"Remove <b>[X]</b></size>");

            GUILayout.EndArea();
            GUI.backgroundColor = Color.white;
        }
    }
}
