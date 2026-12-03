using System.Collections.Generic;
using UnityEngine;

namespace HunterVsHider.Map
{
    /// <summary>
    /// Dresses the gray-box map in tile textures. Purely visual and local: it swaps materials and adds
    /// collider-less floor quads, so it cannot change generation, collision or line of sight.
    /// Textures come from Resources/Tiles (drawn by Tools/Art/generate_map_tiles.py) and are mapped in
    /// world space by the HunterVsHider/WorldTiled shader, so one material fits walls of any length.
    /// If the shader or a texture is missing, the original flat-colour materials are left alone.
    /// </summary>
    public static class MapTileVisuals
    {
        /// <summary>World metres covered by one repeat of a tile texture (each holds a 2x2 slab grid).</summary>
        public const float TileSize = 2f;

        /// <summary>Room floors sit just above the arena floor so they never z-fight with it.</summary>
        private const float RoomFloorHeight = 0.02f;

        private const string RoomFloorContainerName = "GeneratedRoomFloors";

        private static bool loaded;
        private static Material wallMaterial, arenaFloorMaterial, roomFloorMaterial, stagingFloorMaterial;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            loaded = false;
            wallMaterial = arenaFloorMaterial = roomFloorMaterial = stagingFloorMaterial = null;
        }

        /// <summary>Tiled wall material, or null when the tile art is unavailable.</summary>
        public static Material WallMaterial
        {
            get
            {
                EnsureLoaded();
                return wallMaterial;
            }
        }

        private static void EnsureLoaded()
        {
            if (loaded) return;
            loaded = true;

            Shader shader = Resources.Load<Shader>("Shaders/WorldTiled");
            if (shader == null)
            {
                Debug.LogWarning("[MapTileVisuals] Resources/Shaders/WorldTiled missing; keeping flat-colour map materials.");
                return;
            }

            Texture2D wallTop = Resources.Load<Texture2D>("Tiles/wall_top");
            Texture2D wallSide = Resources.Load<Texture2D>("Tiles/wall_side");
            wallMaterial = Build(shader, "Mat_Tile_Wall", wallTop, wallSide);
            arenaFloorMaterial = Build(shader, "Mat_Tile_ArenaFloor", Resources.Load<Texture2D>("Tiles/floor_concrete"), null);
            roomFloorMaterial = Build(shader, "Mat_Tile_RoomFloor", Resources.Load<Texture2D>("Tiles/floor_room"), null);
            stagingFloorMaterial = Build(shader, "Mat_Tile_StagingFloor", Resources.Load<Texture2D>("Tiles/floor_staging"), null);
        }

        private static Material Build(Shader shader, string name, Texture2D top, Texture2D side)
        {
            if (top == null)
            {
                Debug.LogWarning($"[MapTileVisuals] Tile texture for {name} missing from Resources/Tiles; keeping its flat colour.");
                return null;
            }

            var mat = new Material(shader) { name = name };
            mat.SetTexture("_MainTex", top);
            mat.SetTexture("_SideTex", side != null ? side : top);
            mat.SetFloat("_TileSize", TileSize);
            return mat;
        }

        /// <summary>
        /// Retextures the hand-placed scene geometry (arena floor, lobby and staging floors, perimeter
        /// walls). They are found by the flat-colour material they shipped with, so it is safe to call
        /// repeatedly. Play mode only, so nothing is ever written into the scene asset.
        /// </summary>
        public static void ApplyToScene()
        {
            if (!Application.isPlaying) return;
            EnsureLoaded();

            var renderers = Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include);
            for (int i = 0; i < renderers.Length; i++)
            {
                Material current = renderers[i].sharedMaterial;
                if (current == null) continue;

                Material replacement = null;
                switch (current.name)
                {
                    case "Mat_TacticalWall": replacement = wallMaterial; break;
                    case "Mat_TacticalFloor": replacement = arenaFloorMaterial; break;
                    case "Mat_DarkGray":
                    case "DarkGrayFloor": replacement = stagingFloorMaterial; break;
                }
                if (replacement != null) renderers[i].sharedMaterial = replacement;
            }
        }

        /// <summary>
        /// Lays a plank floor in every generated room so rooms read differently from corridors.
        /// The quads live in their own container beside GeneratedEnvironment, because the minimap
        /// treats every child of GeneratedEnvironment as a wall.
        /// </summary>
        public static void BuildRoomFloors(Transform mapRoot, IList<MapGenerator.TacticalRoom> rooms)
        {
            if (!Application.isPlaying || mapRoot == null) return;
            EnsureLoaded();

            Transform container = mapRoot.Find(RoomFloorContainerName);
            if (container != null)
            {
                for (int i = container.childCount - 1; i >= 0; i--) Object.Destroy(container.GetChild(i).gameObject);
            }
            if (roomFloorMaterial == null || rooms == null) return;

            if (container == null)
            {
                container = new GameObject(RoomFloorContainerName).transform;
                container.SetParent(mapRoot, false);
            }

            int groundLayer = LayerMask.NameToLayer("Ground");
            if (groundLayer == -1) groundLayer = 9;

            for (int i = 0; i < rooms.Count; i++)
            {
                Rect b = rooms[i].bounds;
                GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                quad.name = $"RoomFloor_{rooms[i].id:D3}";
                var col = quad.GetComponent<Collider>();
                if (col != null) Object.Destroy(col);

                quad.layer = groundLayer;
                quad.transform.SetParent(container, false);
                quad.transform.position = new Vector3(b.center.x, RoomFloorHeight, b.center.y);
                quad.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                quad.transform.localScale = new Vector3(b.width, b.height, 1f);

                var rend = quad.GetComponent<MeshRenderer>();
                rend.sharedMaterial = roomFloorMaterial;
                rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                rend.receiveShadows = true;
            }
        }
    }
}
