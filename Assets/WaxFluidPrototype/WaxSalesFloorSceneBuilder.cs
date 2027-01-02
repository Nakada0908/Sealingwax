#if UNITY_EDITOR
using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using static Sealingwax.Prototype.WaxRoomLayout;

namespace Sealingwax.Prototype
{
    // 項目380：売り場（自分の店）シーンのビルダー。
    internal static class WaxSalesFloorSceneBuilder
    {
        internal const string ScenePath = SalesFloorScenePath;

        [MenuItem("シーリングワックス/レイアウト/売り場を再生成")]
        private static void Rebuild()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            try
            {
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                Build(scene);
                AssetDatabase.SaveAssets();
                if (!EditorSceneManager.SaveScene(scene, ScenePath))
                    throw new InvalidOperationException("SalesFloor シーンを保存できません。");

                var others = EditorBuildSettings.scenes
                    .Where(item => item.path != ScenePath)
                    .ToList();
                others.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
                EditorBuildSettings.scenes = others.ToArray();
            }
            catch (Exception error)
            {
                Debug.LogException(error);
            }
        }

        internal static void Build(Scene scene)
        {
            var root = new GameObject(SalesFloorSceneName);
            SceneManager.MoveGameObjectToScene(root, scene);
            var controller = root.AddComponent<WaxSalesFloorController>();

            var cameraObj = new GameObject(SalesFloorCameraName);
            cameraObj.tag = "MainCamera";
            cameraObj.transform.SetParent(root.transform, false);
            cameraObj.transform.localPosition = new Vector3(
                SalesFloorInitialSpawnXZ.x,
                WaxFirstPersonInteractions.EyeHeightFromFloorMm,
                SalesFloorInitialSpawnXZ.y);
            cameraObj.transform.localRotation = Quaternion.Euler(12f, 180f, 0f);
            var camera = cameraObj.AddComponent<Camera>();
            camera.nearClipPlane = WaxFirstPersonInteractions.FirstPersonNearClipMm;
            camera.farClipPlane = WaxFirstPersonInteractions.FirstPersonFarClipMm;
            camera.fieldOfView = WaxFirstPersonInteractions.FirstPersonFovDegrees;

            var lightObj = new GameObject("店内照明");
            lightObj.transform.SetParent(root.transform, false);
            lightObj.transform.localRotation = Quaternion.Euler(52f, -30f, 0f);
            var light = lightObj.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;

            controller.EnsureSceneStructure();
        }
    }
}
#endif
