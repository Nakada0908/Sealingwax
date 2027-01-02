using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using GLTFast;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sealingwax.Prototype
{
    internal sealed class WaxMouldPlateDisplay
    {
        internal static readonly IReadOnlyDictionary<string, string> Files = new Dictionary<string, string>
        {
            [WaxShopCatalog.ShapeId] = "wax_mold_octagon_513.glb",
            ["sphere"] = "wax_mold_sphere_514.glb",
            ["heart"] = "wax_mold_heart_515.glb",
            ["star"] = "wax_mold_star_516.glb",
            ["sunflower"] = "wax_mold_sunflower_517.glb",
            ["duck"] = "wax_mold_duck_518.glb",
            ["paw"] = "wax_mold_paw_519.glb",
        };

        internal const string DefaultShapeId = WaxShopCatalog.ShapeId;
        internal const float FrontOffsetMm = 70f;
        private readonly Transform workbench;
        private readonly Vector3 platePosition;
        private string requestedShape;
        private int revision;
        private GltfImport loadedModel;
        internal string RequestedShapeId => requestedShape;
        internal GameObject VisiblePlate { get; private set; }
        internal Task Loading { get; private set; } = Task.CompletedTask;

        internal WaxMouldPlateDisplay(Transform workbench, Vector3 mouldCenter)
        {
            this.workbench = workbench;
            // 型のマーカーによる縮尺を継承せず、天板上で空洞枠と作業面を避ける。
            platePosition = new Vector3(mouldCenter.x, WaxWorkbenchStage.DeskTopY, mouldCenter.z - FrontOffsetMm);
        }

        internal void Select(string shapeId)
        {
            string normalized = shapeId != null ? WaxShopCatalog.NormalizeShapeId(shapeId) : null;
            if (requestedShape == normalized) return;
            Clear();
            requestedShape = normalized;
            if (normalized != null && Files.TryGetValue(normalized, out string file))
                Loading = LoadAsync(file, revision);
        }

        private async Task LoadAsync(string file, int request)
        {
            GltfImport model = null;
            GameObject plate = null;
            try
            {
                model = await WaxModelCatalog.LoadGltfFromStreamingAssetsAsync($"WorkshopProps/{file}");
                if (model == null || request != revision || workbench == null) return;

                plate = new GameObject(file);
                plate.SetActive(false);
                plate.transform.SetParent(workbench, false);
                plate.transform.localPosition = platePosition;
                plate.transform.localScale = Vector3.one * WaxFurnaceModelCatalog.ModelScale;
                if (!await model.InstantiateMainSceneAsync(plate.transform) || request != revision || plate == null)
                    return;

                plate.SetActive(true);
                VisiblePlate = plate;
                loadedModel = model;
            }
            catch (Exception error)
            {
                if (request == revision)
                    Debug.LogWarning($"[型プレート] {file} の読み込みに失敗しました。{error.Message}");
            }
            finally
            {
                if (model != loadedModel)
                {
                    if (plate != null) CoreUtils.Destroy(plate);
                    model?.Dispose();
                }
            }
        }

        private void Clear()
        {
            revision++;
            if (VisiblePlate != null)
            {
                VisiblePlate.SetActive(false);
                CoreUtils.Destroy(VisiblePlate);
                VisiblePlate = null;
            }
            loadedModel?.Dispose();
            loadedModel = null;
            Loading = Task.CompletedTask;
        }

        internal void Dispose() => Clear();
    }
}
