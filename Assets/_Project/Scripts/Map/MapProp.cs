using UnityEngine;

namespace HunterVsHider.Map
{
    /// <summary>
    /// One piece of movable cover built by <see cref="MapProps"/>. Local data only: the pose is driven by
    /// MatchManager's networked override list, and <see cref="Index"/> is its id on the network.
    /// </summary>
    public class MapProp : MonoBehaviour
    {
        public int Index { get; private set; }

        /// <summary>Size on the floor in metres (x, z) at yaw 0.</summary>
        public Vector2 Footprint { get; private set; }

        public Vector3 DefaultPosition { get; private set; }
        public float DefaultYaw { get; private set; }

        public Vector3 CurrentPosition => transform.position;
        public float CurrentYaw { get; private set; }

        public bool IsAtDefault => CurrentYaw == DefaultYaw && (CurrentPosition - DefaultPosition).sqrMagnitude < 0.0001f;

        public void Initialise(int index, Vector2 footprint, Vector3 position, float yawDegrees)
        {
            Index = index;
            Footprint = footprint;
            DefaultPosition = position;
            DefaultYaw = yawDegrees;
            SetPose(position.x, position.z, yawDegrees);
        }

        /// <summary>Moves the prop. The caller is responsible for Physics.SyncTransforms().</summary>
        public void SetPose(float x, float z, float yawDegrees)
        {
            CurrentYaw = MapProps.SnapYaw(yawDegrees);
            transform.SetPositionAndRotation(new Vector3(x, MapProps.PropCentreY, z), Quaternion.Euler(0f, CurrentYaw, 0f));
        }
    }
}
