using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using TMPro;
using HunterVsHider.Map;
using HunterVsHider.Managers;

namespace HunterVsHider.EditorScripts
{
    public class SetupTaskMapGenerator
    {
        [MenuItem("Tools/Hunter v Hider/Setup Map Generator")]
        public static void ExecuteSetup()
        {
            if (ParrelSync.ClonesManager.IsClone()) return;
            if (Application.isPlaying) return;

            string scenePath = "Assets/_Project/Scenes/Tactical_Main.unity";
            Scene activeScene = EditorSceneManager.GetActiveScene();
            if (activeScene.path != scenePath)
            {
                activeScene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            }

            if (!activeScene.IsValid())
            {
                Debug.LogError($"[SetupTaskMapGenerator] Could not open scene {scenePath}!");
                return;
            }

            bool anyChanged = false;

            // 1. Setup MapGenerator in Zone_CombatArena
            GameObject combatArena = GameObject.Find("Zone_CombatArena");
            if (combatArena == null)
            {
                combatArena = new GameObject("Zone_CombatArena");
                anyChanged = true;
            }

            Transform mapGenTrans = combatArena.transform.Find("MapGenerator");
            GameObject mapGenObj = (mapGenTrans != null) ? mapGenTrans.gameObject : null;
            if (mapGenObj == null)
            {
                mapGenObj = new GameObject("MapGenerator");
                mapGenObj.transform.SetParent(combatArena.transform, false);
                mapGenObj.transform.localPosition = Vector3.zero;
                mapGenObj.transform.localRotation = Quaternion.identity;
                mapGenObj.transform.localScale = Vector3.one;
                anyChanged = true;
            }

            MapGenerator mapGen = mapGenObj.GetComponent<MapGenerator>();
            if (mapGen == null)
            {
                mapGen = mapGenObj.AddComponent<MapGenerator>();
                anyChanged = true;
            }

            Transform envTrans = mapGenObj.transform.Find("GeneratedEnvironment");
            if (envTrans == null)
            {
                GameObject envObj = new GameObject("GeneratedEnvironment");
                envObj.transform.SetParent(mapGenObj.transform, false);
                envObj.transform.localPosition = Vector3.zero;
                envObj.transform.localRotation = Quaternion.identity;
                envObj.transform.localScale = Vector3.one;
                mapGen.generatedEnvironment = envObj.transform;
                anyChanged = true;
            }
            else
            {
                mapGen.generatedEnvironment = envTrans;
            }

            EditorUtility.SetDirty(mapGen);

            if (anyChanged)
            {
                EditorSceneManager.MarkSceneDirty(activeScene);
                EditorSceneManager.SaveScene(activeScene);
                AssetDatabase.SaveAssets();
                Debug.Log("[SetupTaskMapGenerator] Setup complete! MapGenerator configured and saved in Tactical_Main.");
            }

            EditorApplication.delayCall -= ExecuteSetup;
        }
    }
}
