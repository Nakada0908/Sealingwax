#if UNITY_EDITOR
using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using static Sealingwax.Prototype.WaxShopLayout;

namespace Sealingwax.Prototype
{
    internal static class WaxShopSceneBuilder
    {
        internal const string ScenePath = "Assets/_Sealingwax/Scenes/Shop.unity";
        private const string Materials = "Assets/WaxFluidPrototype/LayoutMarkers/";

        [MenuItem("シーリングワックス/レイアウト/ショップを再生成")]
        private static void Rebuild()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Build(scene);
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new InvalidOperationException("Shop シーンを保存できません。");

            EditorBuildSettings.scenes = EditorBuildSettings.scenes
                .Where(item => item.path != ScenePath)
                .Append(new EditorBuildSettingsScene(ScenePath, true)).ToArray();
        }

        internal static void Build(Scene scene)
        {
            var floor = AssetDatabase.LoadAssetAtPath<Material>(Materials + "LayoutReference_Floor.mat");
            var wood = AssetDatabase.LoadAssetAtPath<Material>(Materials + "LayoutReference_Desk.mat");
            var root = new GameObject("Shop");
            SceneManager.MoveGameObjectToScene(root, scene);
            root.AddComponent<WaxShopController>();
            var room = root.transform;
            Box(room, "床", new(0f, -WallThickness / 2, 0f), new(RoomWidth, WallThickness, RoomDepth), floor);
            float y = RoomHeight / 2;
            float x = (RoomWidth + WallThickness) / 2;
            float z = (RoomDepth + WallThickness) / 2;
            Vector3 side = new(WallThickness, RoomHeight, RoomDepth);
            Vector3 end = new(RoomWidth + 2 * WallThickness, RoomHeight, WallThickness);
            Box(room, "左壁", new(-x, y, 0f), side, floor);
            Box(room, "右壁", new(x, y, 0f), side, floor);
            Box(room, "奥壁", new(0f, y, z), end, floor);
            Box(room, "入口側壁", new(0f, y, -z), end, floor);

            for (int i = 0; i < Counters.Length; i++)
                Box(room, Counters[i], CounterCenter(i), CounterSize, wood);
            for (int i = 0; i < ToolShelves.Length; i++)
                Shelf(room, ToolShelves[i], true, i, wood);
            for (int i = 0; i < WaxShelves.Length; i++)
                Shelf(room, WaxShelves[i], false, i, wood);

            var table = Child(room, TableName, new(0f, 0f, TableZ));
            Box(table, "台", Vector3.up * (TableHeight / 2), TableSize, wood);
            var camera = Child(room, CameraName, new(0f, WaxFirstPersonInteractions.EyeHeightFromFloorMm, SpawnZ));
            camera.gameObject.tag = "MainCamera";
            camera.localRotation = Quaternion.Euler(InitialPitch, 0f, 0f);
            var view = camera.gameObject.AddComponent<Camera>();
            view.nearClipPlane = WaxFirstPersonInteractions.FirstPersonNearClipMm;
            view.farClipPlane = WaxFirstPersonInteractions.FirstPersonFarClipMm;
            view.fieldOfView = WaxFirstPersonInteractions.FirstPersonFovDegrees;
            var light = Child(room, "店内照明", Vector3.zero);
            light.localRotation = Quaternion.Euler(55f, -30f, 0f);
            var source = light.gameObject.AddComponent<Light>();
            source.type = LightType.Directional;
            source.intensity = 1.2f;
        }

        private static void Shelf(Transform room, string name, bool tools, int index, Material wood)
        {
            var shelf = Child(room, name, ShelfOrigin(tools, index));
            Vector3 size = tools ? ToolShelfSize : WaxShelfSize;
            int columns = tools ? ToolColumns : WaxColumns;
            float back = (size.x - BoardThickness) / 2 * (tools ? -1f : 1f);
            Box(shelf, "背板", new(back, ShelfHeight / 2, 0f), new(BoardThickness, ShelfHeight, size.z), wood);
            float pitch = (size.z - BoardThickness) / columns;
            for (int col = 0; col <= columns; col++)
                Box(shelf, $"仕切り{col}", new(0f, ShelfHeight / 2, (col - columns / 2f) * pitch),
                    new(size.x, ShelfHeight, BoardThickness), wood);
            float rise = (ShelfHeight - BoardThickness) / ShelfRows;
            for (int row = 0; row <= ShelfRows; row++)
                Box(shelf, $"棚板{row}", new(0f, row * rise + BoardThickness / 2, 0f),
                    new(size.x, BoardThickness, size.z), wood);
        }

        private static Transform Child(Transform parent, string name, Vector3 position)
        {
            var child = new GameObject(name).transform;
            child.SetParent(parent, false);
            child.localPosition = position;
            return child;
        }

        private static void Box(Transform parent, string name, Vector3 center, Vector3 size, Material material)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name;
            box.transform.SetParent(parent, false);
            box.transform.localPosition = center;
            box.transform.localScale = size;
            box.GetComponent<Renderer>().sharedMaterial = material;
            UnityEngine.Object.DestroyImmediate(box.GetComponent<Collider>());
        }
    }
}
#endif
