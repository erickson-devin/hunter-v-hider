using Unity.Netcode;
using UnityEngine;
using HunterVsHider.Managers;
using HunterVsHider.Map;

namespace HunterVsHider.Player
{
    /// <summary>
    /// Lets the local Assassin drag cover around in the prep god view. Local only: it shows a ghost and
    /// asks the server (MatchManager.MovePropServerRpc) on release; the real prop moves when the server's
    /// list change arrives. Creates itself at runtime, so no scene setup is needed.
    /// </summary>
    [DefaultExecutionOrder(-50)] // Before AssassinPlacementController reads WantsPointer in the same frame.
    public class PropDragController : MonoBehaviour
    {
        private static PropDragController _instance;
        private static float messageUntil;
        private static string message;

        /// <summary>True while the local Assassin is dragging a prop or has the cursor over one in PrepPhase.</summary>
        public static bool WantsPointer { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            _instance = null;
            WantsPointer = false;
            messageUntil = 0f;
            message = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (_instance != null || Object.FindAnyObjectByType<PropDragController>() != null) return;
            var go = new GameObject("_PropDragController");
            DontDestroyOnLoad(go);
            go.AddComponent<PropDragController>();
        }

        /// <summary>Called on the client whose move the server refused.</summary>
        public static void NotifyRejected(int index)
        {
            ShowMessage("Move rejected (blocked, near a spawn, or seals an area)");
            Debug.Log($"[PropDragController] Server rejected the move of prop {index}.");
        }

        private static void ShowMessage(string text)
        {
            message = text;
            messageUntil = Time.unscaledTime + MessageSeconds;
        }

        private const float MessageSeconds = 3f;
        private const float RayDistance = 1000f;
        private static readonly Color ValidColor = new Color(0.1f, 1f, 0.3f, 0.45f);
        private static readonly Color InvalidColor = new Color(1f, 0.15f, 0.15f, 0.45f);

        private MapProp dragged;
        private Vector3 grabOffset;
        private Vector3 ghostPosition;
        private float ghostYaw;
        private bool ghostValid;

        private GameObject ghost;
        private Material ghostMaterial;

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
            if (_instance == this)
            {
                _instance = null;
                WantsPointer = false;
            }
            if (ghost != null) Destroy(ghost);
            if (ghostMaterial != null) Destroy(ghostMaterial);
        }

        private void Update()
        {
            if (!IsLocalAssassinInPrep())
            {
                CancelDrag();
                WantsPointer = false;
                return;
            }

            Camera cam = Camera.main;
            if (cam == null || HunterVsHider.UI.GameInput.Blocked)
            {
                CancelDrag();
                WantsPointer = false;
                return;
            }

            Ray ray = cam.ScreenPointToRay(Input.mousePosition);

            // The map was regenerated under the cursor.
            if (dragged == null && ghost != null && ghost.activeSelf) CancelDrag();

            if (dragged != null)
            {
                UpdateDrag(ray);
                WantsPointer = true;
                return;
            }

            MapProp hovered = FindHoveredProp(ray);
            WantsPointer = hovered != null;

            if (hovered != null && Input.GetMouseButtonDown(0))
            {
                BeginDrag(hovered, ray);
            }
        }

        private static bool IsLocalAssassinInPrep()
        {
            MatchManager mm = MatchManager.Instance;
            if (mm == null || !mm.IsSpawned || mm.CurrentState != MatchState.PrepPhase) return false;

            NetworkManager nm = NetworkManager.Singleton;
            if (nm == null || nm.LocalClient == null || nm.LocalClient.PlayerObject == null) return false;
            var state = nm.LocalClient.PlayerObject.GetComponent<PlayerNetworkState>();
            return state != null && state.Role == PlayerRole.Assassin;
        }

        private static MapProp FindHoveredProp(Ray ray)
        {
            var eventSystem = UnityEngine.EventSystems.EventSystem.current;
            if (eventSystem != null && eventSystem.IsPointerOverGameObject()) return null;

            if (!Physics.Raycast(ray, out RaycastHit hit, RayDistance, 1 << MapProps.ObstacleLayer, QueryTriggerInteraction.Ignore)) return null;
            return hit.collider.GetComponentInParent<MapProp>(); // walls have none
        }

        private static bool TryGetFloorPoint(Ray ray, out Vector3 point)
        {
            Plane floorPlane = new Plane(Vector3.up, Vector3.zero);
            if (floorPlane.Raycast(ray, out float enter))
            {
                point = ray.GetPoint(enter);
                return true;
            }
            point = Vector3.zero;
            return false;
        }

        private void BeginDrag(MapProp prop, Ray ray)
        {
            dragged = prop;
            ghostYaw = prop.CurrentYaw;
            ghostPosition = prop.CurrentPosition;

            // Keep the grabbed spot under the cursor instead of snapping the centre to it.
            grabOffset = Vector3.zero;
            if (TryGetFloorPoint(ray, out Vector3 point))
            {
                grabOffset = new Vector3(prop.CurrentPosition.x - point.x, 0f, prop.CurrentPosition.z - point.z);
                if (grabOffset.magnitude > 2f) grabOffset = Vector3.zero;
            }

            EnsureGhost();
            ghost.SetActive(true);
            RefreshGhost();
        }

        private void UpdateDrag(Ray ray)
        {
            if (Input.GetMouseButtonDown(1))
            {
                CancelDrag();
                return;
            }

            if (Input.GetKeyDown(KeyCode.R))
            {
                ghostYaw = ghostYaw == 0f ? 90f : 0f;
            }

            if (TryGetFloorPoint(ray, out Vector3 point))
            {
                ghostPosition = new Vector3(point.x + grabOffset.x, MapProps.PropCentreY, point.z + grabOffset.z);
            }
            RefreshGhost();

            if (Input.GetMouseButton(0)) return;

            // Released.
            MapProp prop = dragged;
            Vector3 dropPosition = ghostPosition;
            float dropYaw = ghostYaw;
            bool valid = ghostValid;
            CancelDrag();

            Vector3 delta = dropPosition - prop.CurrentPosition;
            delta.y = 0f;
            bool unchanged = delta.sqrMagnitude < 0.01f && dropYaw == prop.CurrentYaw;
            if (unchanged) return;

            if (!valid)
            {
                // Same wall/arena test the server runs first, so there is nothing to ask.
                ShowMessage("Can't place cover there.");
                return;
            }

            MatchManager mm = MatchManager.Instance;
            if (mm != null && mm.IsSpawned)
            {
                mm.MovePropServerRpc(prop.Index, dropPosition, dropYaw);
            }
        }

        private void CancelDrag()
        {
            dragged = null;
            if (ghost != null && ghost.activeSelf) ghost.SetActive(false);
        }

        private void RefreshGhost()
        {
            if (dragged == null || ghost == null) return;

            MatchManager mm = MatchManager.Instance;
            int mapSize = mm != null && mm.SelectedMapSize > 0 ? mm.SelectedMapSize : 50;

            ghostValid = MapProps.IsInsideArena(dragged.Footprint, ghostPosition, ghostYaw, mapSize) &&
                         MapProps.IsPoseClear(dragged, ghostPosition, ghostYaw);

            // A little larger than the prop so the two never z-fight when they overlap.
            ghost.transform.SetPositionAndRotation(
                new Vector3(ghostPosition.x, MapProps.PropCentreY + 0.05f, ghostPosition.z),
                Quaternion.Euler(0f, ghostYaw, 0f));
            ghost.transform.localScale = new Vector3(dragged.Footprint.x + 0.06f, MapProps.PropHeight + 0.1f, dragged.Footprint.y + 0.06f);

            if (ghostMaterial != null) ghostMaterial.color = ghostValid ? ValidColor : InvalidColor;
        }

        private void EnsureGhost()
        {
            if (ghost != null) return;

            ghost = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ghost.name = "PropDrag_Ghost";
            ghost.layer = 2; // Ignore Raycast
            ghost.transform.SetParent(transform, false);

            var col = ghost.GetComponent<Collider>();
            if (col != null)
            {
                col.enabled = false; // Destroy is deferred; it must not block this frame's checks.
                Destroy(col);
            }

            Shader shader = Shader.Find("Sprites/Default");
            if (shader != null)
            {
                ghostMaterial = new Material(shader);
            }
            else
            {
                shader = Shader.Find("Standard");
                if (shader != null)
                {
                    ghostMaterial = new Material(shader);
                    ghostMaterial.SetFloat("_Mode", 3f);
                    ghostMaterial.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                    ghostMaterial.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                    ghostMaterial.SetInt("_ZWrite", 0);
                    ghostMaterial.DisableKeyword("_ALPHATEST_ON");
                    ghostMaterial.EnableKeyword("_ALPHABLEND_ON");
                    ghostMaterial.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                    ghostMaterial.renderQueue = 3000;
                }
            }

            var rend = ghost.GetComponent<MeshRenderer>();
            if (rend != null)
            {
                if (ghostMaterial != null)
                {
                    ghostMaterial.color = ValidColor;
                    rend.sharedMaterial = ghostMaterial;
                }
                rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                rend.receiveShadows = false;
            }

            ghost.SetActive(false);
        }

        /// <summary>One rich-text line about the drag in progress or the last refused move, for UI/PrepScreen. Empty when there is nothing to say.</summary>
        public static string StatusLine
        {
            get
            {
                if (!string.IsNullOrEmpty(message) && Time.unscaledTime < messageUntil) return "<color=#FF5A5A>" + message + "</color>";
                if (_instance == null || _instance.dragged == null) return string.Empty;
                return _instance.ghostValid ? "<color=#4DD980>Release to place</color>" : "<color=#FF5A5A>Blocked here</color>";
            }
        }
    }
}
