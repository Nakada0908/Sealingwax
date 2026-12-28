#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxHandleModelCatalogChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("ハンドル・モデルヘッドのGLBと装備", 0f) == true) yield break;

            var handles = WaxHandleModelCatalog.All;
            Require(handles.Count == 8 && handles[0] == WaxHandleModelCatalog.Default &&
                handles[0].DisplayName == "標準ハンドル" && handles[0].ResourcePath == null,
                "280 標準ハンドルまたはカタログ件数が不一致です。");
            var handleIds = new HashSet<string> { "003", "009", "015", "020", "032", "038", "044" };
            foreach (var handle in handles)
            {
                if (handle == WaxHandleModelCatalog.Default) continue;
                Require(handleIds.Remove(handle.Id), $"280 ハンドルのIDが不一致です: {handle.Id}");
                CheckModel(handle.ResourcePath);
            }
            Require(handleIds.Count == 0, "280 ハンドルの必須IDが不足しています。");
            onJudgmentLine?.Invoke("PASS 280 ハンドル7点のGLBとメッシュ読み込み");

            var headModels = WaxHeadModelCatalog.All;
            Require(headModels.Count == 3, "280 モデルヘッド見た目の件数が不一致です。");
            var headIds = new HashSet<string> { "model-029", "model-035", "model-047" };
            foreach (var headModel in headModels)
            {
                Require(headIds.Remove(headModel.HeadId), $"280 モデルヘッドのIDが不一致です: {headModel.HeadId}");
                Require(WaxHeadCatalog.Find(headModel.HeadId) != null,
                    $"280 モデルヘッドが WaxHeadCatalog に見つかりません: {headModel.HeadId}");
                Require(Mathf.Approximately(headModel.HandleMountHeightMm, WaxHeadModelCatalog.DefaultHandleMountHeightMm),
                    $"280 モデルヘッドの取付面高さが不一致です: {headModel.HeadId}");
                CheckModel(headModel.ResourcePath);
            }
            Require(headIds.Count == 0 &&
                WaxHeadModelCatalog.Find("default") == null &&
                WaxHeadModelCatalog.Find("pattern-002") == null &&
                WaxHeadModelCatalog.Find("unknown") == null,
                "280 非モデルヘッドの見た目解決が null になりません。");
            onJudgmentLine?.Invoke("PASS 280 モデルヘッド3点のGLBとメッシュ読み込み・非モデルヘッドのnull解決");
            yield return null;

            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                string path = Path.Combine(directory, WaxProductSave.FileName);
                var save = new WaxProductSave(path);
                var state = new WaxProductState { MoneyYen = 5000 };
                var transactions = new WaxProductTransactions(state, save);
                Require(WaxHandleModelCatalog.EquippedModel(state) == WaxHandleModelCatalog.Default &&
                    WaxHeadModelCatalog.EquippedModel(state) == null,
                    "280 初期装備が標準ハンドル＋従来ヘッド表示ではありません。");

                foreach (var handle in handles)
                {
                    Require(WaxHandleModelCatalog.TryEquip(state, transactions, state.NextTransactionId++, handle) &&
                        WaxHandleModelCatalog.EquippedModel(state) == handle,
                        $"280 ハンドルを装備できません: {handle.Id}");
                    var loaded = save.Load();
                    Require(loaded.EquippedHandleId == handle.Id &&
                        WaxHandleModelCatalog.EquippedModel(loaded) == handle &&
                        loaded.MoneyYen == 5000,
                        $"280 ハンドル装備または所持金を復元できません: {handle.Id}");
                }
                onJudgmentLine?.Invoke("PASS 280 全ハンドルの装備切り替え・保存・再読込");

                var json = JObject.Parse(File.ReadAllText(path));
                Require(((JObject)json["State"]).Remove(nameof(WaxProductState.EquippedHandleId)),
                    "280 検証用セーブからハンドル装備フィールドを削除できません。");
                File.WriteAllText(path, json.ToString());
                var legacy = save.Load();
                Require(legacy.MoneyYen == 5000 &&
                    legacy.EquippedHandleId == WaxHandleModelCatalog.DefaultId &&
                    WaxHandleModelCatalog.EquippedModel(legacy) == WaxHandleModelCatalog.Default &&
                    WaxHeadCatalog.EquippedDefinition(legacy) == WaxHeadCatalog.Default &&
                    WaxHeadModelCatalog.EquippedModel(legacy) == null,
                    "280 旧セーブを標準ハンドル＋従来ヘッド表示で復元できません。");

                json = JObject.Parse(File.ReadAllText(path));
                ((JObject)json["State"])[nameof(WaxProductState.EquippedHandleId)] = "unknown-handle";
                File.WriteAllText(path, json.ToString());
                var unknown = save.Load();
                Require(unknown.EquippedHandleId == WaxHandleModelCatalog.DefaultId &&
                    WaxHandleModelCatalog.EquippedModel(unknown) == WaxHandleModelCatalog.Default,
                    "280 不明なハンドルIDを標準ハンドルにフォールバックできません。");
                onJudgmentLine?.Invoke("PASS 280 旧セーブ・不明IDから標準ハンドル＋従来ヘッド表示を復元");

                foreach (var headModel in headModels)
                {
                    Require(WaxHeadPurchase.TryBuyHead(state, transactions, state.NextTransactionId++, headModel.HeadId) &&
                        WaxHeadPurchase.TryEquipHead(state, transactions, state.NextTransactionId++, headModel.HeadId) &&
                        WaxHeadModelCatalog.EquippedModel(state) == headModel,
                        $"280 モデルヘッドを装備・解決できません: {headModel.HeadId}");
                    var loaded = save.Load();
                    Require(WaxHeadModelCatalog.EquippedModel(loaded) == headModel,
                        $"280 再読込後のモデルヘッド見た目解決が一致しません: {headModel.HeadId}");
                }
                Require(WaxHeadPurchase.TryEquipHead(state, transactions, state.NextTransactionId++, WaxHeadCatalog.Default.HeadId) &&
                    WaxHeadModelCatalog.EquippedModel(state) == null,
                    "280 既定ヘッドへ戻した際にモデルヘッド見た目が解除されません。");
                onJudgmentLine?.Invoke("PASS 280 モデルヘッド3点の装備時GLB解決・再読込・解除");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        private static void CheckModel(string resourcePath)
        {
            var prefab = Resources.Load<GameObject>(resourcePath);
            Require(prefab != null &&
                AssetDatabase.GetAssetPath(prefab) == $"Assets/WaxFluidPrototype/Resources/{resourcePath}.glb" &&
                prefab.GetComponentInChildren<MeshRenderer>() != null &&
                prefab.GetComponentInChildren<MeshFilter>()?.sharedMesh != null,
                $"280 GLB を読み込めません: {resourcePath}");
        }
    }
}
#endif
