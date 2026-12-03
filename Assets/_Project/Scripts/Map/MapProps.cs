using System.Collections.Generic;
using UnityEngine;
using HunterVsHider.Managers;

namespace HunterVsHider.Map
{
    /// <summary>
    /// Movable cover (crates, cabinets). Every peer builds the same layout from the map seed, so a prop's
    /// index is its network id; MatchManager replicates only the poses the Assassin changed during prep.
    /// Props sit on the Obstacle layer, so they block vision and bullets exactly like walls.
    /// Play mode only: nothing is ever written into the scene asset.
    /// </summary>
    public static class MapProps
    {
        public const string ContainerName = "GeneratedProps";
        public const int ObstacleLayer = 7;
        public const float PropHeight = 2f;
        public const float PropCentreY = 1f;

        private const float RoomEdgeMargin = 1.2f;
        private const float MinPropGap = 0.8f;
        private const float MinAssassinSpawnDistance = 6f;
        private const float MinBreachDistance = 4f;
        private const int MaxPlacementAttempts = 12;
        private const float PositionStep = 0.05f;

        private const int ConnectivityMargin = 12;
        private const float ConnectivityProbeRadius = 0.5f; // the player capsule's radius: a gap it cannot pass is closed

        // x × z metres at yaw 0: crate, long crate, cabinet.
        private static readonly Vector2[] Catalogue =
        {
            new Vector2(1.2f, 1.2f),
            new Vector2(2.4f, 1.0f),
            new Vector2(0.8f, 1.8f),
        };

        private static readonly List<MapProp> props = new List<MapProp>();
        private static readonly Collider[] overlapBuffer = new Collider[16];
        private static Material propMaterial;

        private static bool[] blockedBefore, blockedAfter, reachedBefore, reachedAfter;
        private static int[] floodQueue;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            props.Clear();
            propMaterial = null;
            blockedBefore = blockedAfter = reachedBefore = reachedAfter = null;
            floodQueue = null;
        }

        public static IReadOnlyList<MapProp> Props => props;

        public static int BlockerMask => LayerMask.GetMask("Obstacle", "ObstacleHigh", "ObstacleLow");

        public static MapProp Get(int index)
        {
            if (index < 0 || index >= props.Count) return null;
            return props[index];
        }

        /// <summary>Yaw as the props use it: 0 or 90 (a box footprint looks the same at 180 and 270).</summary>
        public static float SnapYaw(float yawDegrees)
        {
            if (float.IsNaN(yawDegrees) || float.IsInfinity(yawDegrees)) return 0f;
            int quarterTurns = Mathf.RoundToInt(Mathf.Repeat(yawDegrees, 360f) / 90f);
            return (quarterTurns % 2) * 90f;
        }

        /// <summary>World-axis half extents (x, z) of a footprint at a snapped yaw.</summary>
        public static Vector2 HalfExtents(Vector2 footprint, float yawDegrees)
        {
            return SnapYaw(yawDegrees) == 0f
                ? new Vector2(footprint.x * 0.5f, footprint.y * 0.5f)
                : new Vector2(footprint.y * 0.5f, footprint.x * 0.5f);
        }

        /// <summary>Distance on the floor from a point to the nearest edge of a prop footprint (0 when inside).</summary>
        public static float DistanceToFootprint(Vector3 centre, Vector2 halfExtents, Vector3 point)
        {
            float dx = Mathf.Max(Mathf.Abs(point.x - centre.x) - halfExtents.x, 0f);
            float dz = Mathf.Max(Mathf.Abs(point.z - centre.z) - halfExtents.y, 0f);
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>Whole footprint inside the arena, 1 m clear of the perimeter.</summary>
        public static bool IsInsideArena(Vector2 footprint, Vector3 position, float yawDegrees, int mapSize)
        {
            Vector2 half = HalfExtents(footprint, yawDegrees);
            float limit = MapGenerator.ClampMapSize(mapSize) * 0.5f - 1f;
            return Mathf.Abs(position.x) + half.x <= limit && Mathf.Abs(position.z) + half.y <= limit;
        }

        /// <summary>True when the prop would touch no wall and no other prop at this pose. Physics query; same test on client (ghost) and server.</summary>
        public static bool IsPoseClear(MapProp prop, Vector3 position, float yawDegrees)
        {
            if (prop == null) return false;

            Vector3 halfExtents = new Vector3(prop.Footprint.x * 0.5f - 0.05f, PropHeight * 0.5f - 0.1f, prop.Footprint.y * 0.5f - 0.05f);
            int count = Physics.OverlapBoxNonAlloc(
                new Vector3(position.x, PropCentreY, position.z),
                halfExtents,
                overlapBuffer,
                Quaternion.Euler(0f, SnapYaw(yawDegrees), 0f),
                BlockerMask,
                QueryTriggerInteraction.Ignore);

            for (int i = 0; i < count; i++)
            {
                Collider hit = overlapBuffer[i];
                if (hit == null) continue;
                if (hit.GetComponentInParent<MapProp>() == prop) continue;
                return false;
            }
            return true;
        }

        /// <summary>
        /// Rebuilds the cover for a freshly generated map. Pure maths from the seed: no physics, no
        /// UnityEngine.Random, no hash-ordered iteration, because every peer must get identical indices.
        /// </summary>
        public static void Build(Transform mapRoot, List<MapGenerator.TacticalRoom> rooms, int seed, int mapSize)
        {
            if (!Application.isPlaying || mapRoot == null) return;

            props.Clear();

            Transform old = mapRoot.Find(ContainerName);
            if (old != null)
            {
                // Destroy is deferred to the end of the frame: take the old props out of physics and out of Find now.
                old.name = ContainerName + "_Old";
                old.gameObject.SetActive(false);
                Object.Destroy(old.gameObject);
            }

            Transform container = new GameObject(ContainerName).transform;
            container.SetParent(mapRoot, false);

            if (rooms != null)
            {
                mapSize = MapGenerator.ClampMapSize(mapSize);
                var rng = new System.Random(seed ^ 0x5EED);
                Vector3 assassinSpawn = MapGenerator.GetSafeAssassinSpawnPosition(mapSize);
                List<Vector3> breachSpawns = GridManager.GetBreachSpawnPositions(mapSize);
                Material material = GetMaterial();

                for (int r = 0; r < rooms.Count; r++)
                {
                    MapGenerator.TacticalRoom room = rooms[r];
                    if (room == null) continue;

                    int wanted = PropCountFor(room.Category);
                    for (int p = 0; p < wanted; p++)
                    {
                        TryPlaceProp(container, room.bounds, rng, assassinSpawn, breachSpawns, material);
                    }
                }
            }

            Physics.SyncTransforms();

            // A regenerated map or a late joiner picks up the moves that are already on the network.
            MatchManager mm = MatchManager.Instance;
            if (mm != null && mm.IsSpawned) mm.ApplyPropOverridesLocal();
        }

        private static int PropCountFor(MapGenerator.RoomCategory category)
        {
            switch (category)
            {
                case MapGenerator.RoomCategory.Small: return 1;
                case MapGenerator.RoomCategory.Medium: return 2;
                case MapGenerator.RoomCategory.Large: return 3;
                default: return 0; // Anchor rooms already have cover walls.
            }
        }

        private static void TryPlaceProp(Transform container, Rect bounds, System.Random rng, Vector3 assassinSpawn, List<Vector3> breachSpawns, Material material)
        {
            for (int attempt = 0; attempt < MaxPlacementAttempts; attempt++)
            {
                // Always draw the same four numbers per attempt so the stream does not depend on what fits.
                Vector2 footprint = Catalogue[rng.Next(Catalogue.Length)];
                float yaw = rng.Next(2) * 90f;
                float u = (float)rng.NextDouble();
                float v = (float)rng.NextDouble();

                Vector2 half = HalfExtents(footprint, yaw);
                float minX = bounds.xMin + RoomEdgeMargin + half.x;
                float maxX = bounds.xMax - RoomEdgeMargin - half.x;
                float minZ = bounds.yMin + RoomEdgeMargin + half.y;
                float maxZ = bounds.yMax - RoomEdgeMargin - half.y;
                if (maxX < minX || maxZ < minZ) continue;

                float x = Mathf.Round((minX + (maxX - minX) * u) / PositionStep) * PositionStep;
                float z = Mathf.Round((minZ + (maxZ - minZ) * v) / PositionStep) * PositionStep;
                Vector3 centre = new Vector3(x, PropCentreY, z);

                if (DistanceToFootprint(centre, half, assassinSpawn) < MinAssassinSpawnDistance) continue;

                bool blocked = false;
                if (breachSpawns != null)
                {
                    for (int i = 0; i < breachSpawns.Count && !blocked; i++)
                    {
                        blocked = DistanceToFootprint(centre, half, breachSpawns[i]) < MinBreachDistance;
                    }
                }
                for (int i = 0; i < props.Count && !blocked; i++)
                {
                    MapProp other = props[i];
                    Vector2 otherHalf = HalfExtents(other.Footprint, other.DefaultYaw);
                    float gapX = Mathf.Abs(x - other.DefaultPosition.x) - (half.x + otherHalf.x);
                    float gapZ = Mathf.Abs(z - other.DefaultPosition.z) - (half.y + otherHalf.y);
                    blocked = Mathf.Max(gapX, gapZ) < MinPropGap;
                }
                if (blocked) continue;

                CreateProp(container, props.Count, footprint, centre, yaw, material);
                return;
            }
        }

        private static void CreateProp(Transform container, int index, Vector2 footprint, Vector3 centre, float yaw, Material material)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube); // comes with the BoxCollider
            go.name = $"Prop_{index}";
            go.layer = ObstacleLayer;
            go.transform.SetParent(container, false);
            go.transform.localScale = new Vector3(footprint.x, PropHeight, footprint.y);

            var rend = go.GetComponent<MeshRenderer>();
            if (rend != null)
            {
                if (material != null) rend.sharedMaterial = material;
                rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                rend.receiveShadows = false;
            }

            var prop = go.AddComponent<MapProp>();
            prop.Initialise(index, footprint, centre, yaw);
            props.Add(prop);
        }

        private static Material GetMaterial()
        {
            if (propMaterial != null) return propMaterial;

            Shader shader = Shader.Find("Standard");
            if (shader == null) return null; // keep the primitive's default material

            propMaterial = new Material(shader) { name = "Mat_MapProp" };
            Texture2D texture = Resources.Load<Texture2D>("Tiles/crate_top");
            if (texture != null)
            {
                propMaterial.mainTexture = texture;
                propMaterial.color = Color.white;
            }
            else
            {
                propMaterial.color = new Color(0.45f, 0.30f, 0.16f);
            }
            propMaterial.SetFloat("_Glossiness", 0.1f);
            return propMaterial;
        }

        /// <summary>Moves a prop on this peer. Unknown indices are ignored (the map may not be built yet).</summary>
        public static void ApplyPose(int index, float x, float z, float yawDegrees, bool syncPhysics = true)
        {
            MapProp prop = Get(index);
            if (prop == null) return;
            if (float.IsNaN(x) || float.IsNaN(z) || float.IsInfinity(x) || float.IsInfinity(z)) return;

            prop.SetPose(x, z, yawDegrees);
            if (syncPhysics) Physics.SyncTransforms();
        }

        public static void ResetAllToDefault()
        {
            for (int i = 0; i < props.Count; i++)
            {
                MapProp prop = props[i];
                if (prop == null) continue;
                prop.SetPose(prop.DefaultPosition.x, prop.DefaultPosition.z, prop.DefaultYaw);
            }
            Physics.SyncTransforms();
        }

        /// <summary>
        /// Server-side drop check: would this move cut off floor that the Police can reach now?
        /// Flood-fills a 1 m grid from the breach rooms before and after the move. Every cell that was
        /// reachable and is still free must still be reachable. The prop is always put back.
        /// </summary>
        public static bool MoveKeepsMapConnected(MapProp prop, Vector3 newPos, float newYaw, int mapSize)
        {
            if (prop == null) return false;

            mapSize = MapGenerator.ClampMapSize(mapSize);
            int n = mapSize + ConnectivityMargin * 2;
            int total = n * n;
            float origin = -(mapSize * 0.5f) - ConnectivityMargin;
            EnsureBuffers(total);

            int mask = BlockerMask;
            Physics.SyncTransforms();

            for (int z = 0; z < n; z++)
            {
                for (int x = 0; x < n; x++)
                {
                    blockedBefore[z * n + x] = ProbeCell(x, z, origin, mask);
                }
            }

            List<Vector3> breachSpawns = GridManager.GetBreachSpawnPositions(mapSize);
            Flood(blockedBefore, reachedBefore, n, origin, breachSpawns);

            // Only the cells around the old and the new footprint can change.
            System.Array.Copy(blockedBefore, blockedAfter, total);
            float reach = Mathf.Max(prop.Footprint.x, prop.Footprint.y) * 0.5f + 1.5f;

            Transform t = prop.transform;
            Vector3 oldPos = t.position;
            Quaternion oldRot = t.rotation;
            try
            {
                t.SetPositionAndRotation(new Vector3(newPos.x, PropCentreY, newPos.z), Quaternion.Euler(0f, SnapYaw(newYaw), 0f));
                Physics.SyncTransforms();
                RescanRegion(blockedAfter, n, origin, mask, oldPos, reach);
                RescanRegion(blockedAfter, n, origin, mask, newPos, reach);
            }
            finally
            {
                t.SetPositionAndRotation(oldPos, oldRot);
                Physics.SyncTransforms();
            }

            Flood(blockedAfter, reachedAfter, n, origin, breachSpawns);

            for (int i = 0; i < total; i++)
            {
                if (reachedBefore[i] && !blockedAfter[i] && !reachedAfter[i]) return false;
            }
            return true;
        }

        private static void EnsureBuffers(int total)
        {
            if (blockedBefore != null && blockedBefore.Length >= total) return;
            blockedBefore = new bool[total];
            blockedAfter = new bool[total];
            reachedBefore = new bool[total];
            reachedAfter = new bool[total];
            floodQueue = new int[total];
        }

        private static bool ProbeCell(int x, int z, float origin, int mask)
        {
            return Physics.CheckSphere(new Vector3(origin + x + 0.5f, 1f, origin + z + 0.5f), ConnectivityProbeRadius, mask, QueryTriggerInteraction.Ignore);
        }

        private static void RescanRegion(bool[] blocked, int n, float origin, int mask, Vector3 centre, float reach)
        {
            int minX = Mathf.Clamp(Mathf.FloorToInt(centre.x - reach - origin), 0, n - 1);
            int maxX = Mathf.Clamp(Mathf.FloorToInt(centre.x + reach - origin), 0, n - 1);
            int minZ = Mathf.Clamp(Mathf.FloorToInt(centre.z - reach - origin), 0, n - 1);
            int maxZ = Mathf.Clamp(Mathf.FloorToInt(centre.z + reach - origin), 0, n - 1);

            for (int z = minZ; z <= maxZ; z++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    blocked[z * n + x] = ProbeCell(x, z, origin, mask);
                }
            }
        }

        private static void Flood(bool[] blocked, bool[] reached, int n, float origin, List<Vector3> seeds)
        {
            System.Array.Clear(reached, 0, n * n);
            int head = 0, tail = 0;

            if (seeds != null)
            {
                for (int s = 0; s < seeds.Count; s++)
                {
                    int sx = Mathf.FloorToInt(seeds[s].x - origin);
                    int sz = Mathf.FloorToInt(seeds[s].z - origin);
                    if (sx < 0 || sz < 0 || sx >= n || sz >= n) continue;

                    if (!blocked[sz * n + sx])
                    {
                        Enqueue(sz * n + sx, reached, ref tail);
                        continue;
                    }

                    // Something stands on the exact centre: start from the free cells around it.
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int x = sx + dx, z = sz + dz;
                            if (x < 0 || z < 0 || x >= n || z >= n) continue;
                            if (!blocked[z * n + x]) Enqueue(z * n + x, reached, ref tail);
                        }
                    }
                }
            }

            while (head < tail)
            {
                int cell = floodQueue[head++];
                int x = cell % n;
                int z = cell / n;

                if (x > 0 && !blocked[cell - 1]) Enqueue(cell - 1, reached, ref tail);
                if (x < n - 1 && !blocked[cell + 1]) Enqueue(cell + 1, reached, ref tail);
                if (z > 0 && !blocked[cell - n]) Enqueue(cell - n, reached, ref tail);
                if (z < n - 1 && !blocked[cell + n]) Enqueue(cell + n, reached, ref tail);
            }
        }

        private static void Enqueue(int cell, bool[] reached, ref int tail)
        {
            if (reached[cell]) return;
            reached[cell] = true;
            floodQueue[tail++] = cell;
        }
    }
}
