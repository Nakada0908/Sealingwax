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
    internal static class WaxSpoonModelCatalogChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("スプーン・へらのモデルと装備", 0f) == true) yield break;

            var models = WaxSpoonModelCatalog.All;
            Require(models.Count == 7 && models[0] == WaxSpoonModelCatalog.Default &&
                models[0].DisplayName == "標準スプーン" && models[0].ResourcePath == null,
                "279 標準スプーンまたはカタログ件数が不一致です。");
            var ids = new HashSet<string> { "002", "008", "014", "033", "039", "045" };
            foreach (var model in models)
            {
                if (model == WaxSpoonModelCatalog.Default) continue;
                Require(ids.Remove(model.Id), $"279 スプーンのIDが不一致です: {model.Id}");
                CheckModel(model);
            }
            CheckModel(WaxSpoonModelCatalog.Spatula);
            onJudgmentLine?.Invoke("PASS 279 スプーン6点・へら1点のGLBとメッシュ読み込み");
            yield return null;

            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                string path = Path.Combine(directory, WaxProductSave.FileName);
                var save = new WaxProductSave(path);
                var state = new WaxProductState { MoneyYen = 5000 };
                var transactions = new WaxProductTransactions(state, save);
                Require(WaxSpoonModelCatalog.EquippedModel(state) == WaxSpoonModelCatalog.Default,
                    "279 初期装備が標準スプーンではありません。");
                foreach (var model in models)
                {
                    Require(WaxSpoonModelCatalog.TryEquip(state, transactions, state.NextTransactionId++, model) &&
                        WaxSpoonModelCatalog.EquippedModel(state) == model,
                        $"279 装備できません: {model.Id}");
                    var loaded = save.Load();
                    Require(loaded.EquippedSpoonId == model.Id && WaxSpoonModelCatalog.EquippedModel(loaded) == model &&
                        loaded.MoneyYen == 5000, $"279 装備または所持金を復元できません: {model.Id}");
                }
                onJudgmentLine?.Invoke("PASS 279 全スプーンの装備切り替え・保存・再読込");

                var json = JObject.Parse(File.ReadAllText(path));
                Require(((JObject)json["State"]).Remove(nameof(WaxProductState.EquippedSpoonId)),
                    "279 検証用セーブから装備フィールドを削除できません。");
                File.WriteAllText(path, json.ToString());
                var legacy = save.Load();
                Require(legacy.MoneyYen == 5000 && legacy.EquippedSpoonId == WaxSpoonModelCatalog.DefaultId &&
                    WaxSpoonModelCatalog.EquippedModel(legacy) == WaxSpoonModelCatalog.Default,
                    "279 旧セーブを標準スプーンで復元できません。");
                onJudgmentLine?.Invoke("PASS 279 装備フィールドのない旧セーブから標準スプーンを復元");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        private static void CheckModel(WaxSpoonModelDefinition model)
        {
            var prefab = Resources.Load<GameObject>(model.ResourcePath);
            Require(prefab != null &&
                AssetDatabase.GetAssetPath(prefab) == $"Assets/WaxFluidPrototype/Resources/{model.ResourcePath}.glb" &&
                prefab.GetComponentInChildren<MeshFilter>()?.sharedMesh != null,
                $"279 GLB を読み込めません: {model.ResourcePath}");
        }
    }
}
#endif
