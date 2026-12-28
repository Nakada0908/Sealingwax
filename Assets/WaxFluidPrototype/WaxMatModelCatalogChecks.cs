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
    internal static class WaxMatModelCatalogChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("マットのGLB読み込みと選択の保存・復元・フォールバック", 0f) == true) yield break;

            var mats = WaxMatModelCatalog.All;
            Require(mats.Count == 4 && mats[0] == WaxMatModelCatalog.Default &&
                mats[0].Id == WaxMatModelCatalog.DefaultId &&
                mats[0].DisplayName == "なし／標準の作業台" &&
                mats[0].ResourcePath == null,
                "281 既定マットまたはカタログ件数が不一致です。");

            var ids = new HashSet<string> { "006", "034", "046" };
            foreach (var mat in mats)
            {
                if (mat == WaxMatModelCatalog.Default) continue;
                Require(ids.Remove(mat.Id), $"281 マットのIDが不一致です: {mat.Id}");
                Require(mat.ThicknessMm > 0f && Mathf.Approximately(mat.OffsetMm.y, -mat.ThicknessMm),
                    $"281 マットの上面面一オフセットが不一致です: {mat.Id}");
                CheckModel(mat.ResourcePath);
            }
            Require(ids.Count == 0, "281 マットの必須IDが不足しています。");
            onJudgmentLine?.Invoke("PASS 281 マット3点のGLBとメッシュ読み込み・上面面一オフセット");
            yield return null;

            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                string path = Path.Combine(directory, WaxProductSave.FileName);
                var save = new WaxProductSave(path);
                var state = new WaxProductState { MoneyYen = 5000 };
                var transactions = new WaxProductTransactions(state, save);
                Require(WaxMatModelCatalog.EquippedModel(state) == WaxMatModelCatalog.Default,
                    "281 初期選択が既定（なし／標準の作業台）ではありません。");

                foreach (var mat in mats)
                {
                    Require(WaxMatModelCatalog.TryEquip(state, transactions, state.NextTransactionId++, mat) &&
                        WaxMatModelCatalog.EquippedModel(state) == mat,
                        $"281 マットを選択できません: {mat.Id}");
                    var loaded = save.Load();
                    Require(loaded.EquippedMatId == mat.Id &&
                        WaxMatModelCatalog.EquippedModel(loaded) == mat &&
                        loaded.MoneyYen == 5000,
                        $"281 マット選択または所持金を復元できません: {mat.Id}");
                }
                onJudgmentLine?.Invoke("PASS 281 全マットの選択切り替え・保存・再読込");

                var json = JObject.Parse(File.ReadAllText(path));
                Require(((JObject)json["State"]).Remove(nameof(WaxProductState.EquippedMatId)),
                    "281 検証用セーブからマット選択フィールドを削除できません。");
                File.WriteAllText(path, json.ToString());
                var legacy = save.Load();
                Require(legacy.MoneyYen == 5000 &&
                    legacy.EquippedMatId == WaxMatModelCatalog.DefaultId &&
                    WaxMatModelCatalog.EquippedModel(legacy) == WaxMatModelCatalog.Default,
                    "281 旧セーブを既定マット（なし／標準の作業台）で復元できません。");

                json = JObject.Parse(File.ReadAllText(path));
                ((JObject)json["State"])[nameof(WaxProductState.EquippedMatId)] = "unknown-mat";
                File.WriteAllText(path, json.ToString());
                var unknown = save.Load();
                Require(unknown.EquippedMatId == WaxMatModelCatalog.DefaultId &&
                    WaxMatModelCatalog.EquippedModel(unknown) == WaxMatModelCatalog.Default,
                    "281 不明なマットIDを既定マットにフォールバックできません。");
                onJudgmentLine?.Invoke("PASS 281 旧セーブ・不明IDから既定マット（なし／標準の作業台）を復元");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
            yield return null;

            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Require(lit != null, "281 検証用のシェーダーが見つかりません。");

            var parent = new GameObject("281 mat check");
            try
            {
                using var stage = new WaxWorkbenchStage(parent.transform, lit);
                Require(!stage.HasLoadedMatModel && stage.ShowsStandardWorkSurfaces,
                    "281 初期状態で標準の作業台が表示されていません。");

                foreach (var mat in mats)
                {
                    if (mat == WaxMatModelCatalog.Default) continue;
                    stage.ApplyMatModel(mat);
                    Require(stage.HasLoadedMatModel && !stage.ShowsStandardWorkSurfaces &&
                        stage.FurnaceLocalPosition == WaxWorkbenchStage.FurnaceSidePosition,
                        $"281 マット適用状態または炉座標が不正です: {mat.Id}");
                }

                var broken = new WaxMatModelDefinition("broken", "壊れたマット", "MatModels/missing_mat_281",
                    100f, 100f, 2.8f, new Vector3(0f, -2.8f, 0f), Quaternion.identity);
                stage.ApplyMatModel(broken);
                Require(!stage.HasLoadedMatModel && stage.ShowsStandardWorkSurfaces,
                    "281 GLB 読み込み失敗時にマットなし表示へフォールバックできません。");

                stage.ApplyMatModel(WaxMatModelCatalog.Default);
                Require(!stage.HasLoadedMatModel && stage.ShowsStandardWorkSurfaces,
                    "281 既定マットへ戻した際に標準の作業台へ復帰できません。");
                onJudgmentLine?.Invoke("PASS 281 作業台へのマット適用・GLB失敗時のフォールバック・標準作業台復帰");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(parent);
            }
        }

        private static void CheckModel(string resourcePath)
        {
            var prefab = Resources.Load<GameObject>(resourcePath);
            Require(prefab != null &&
                AssetDatabase.GetAssetPath(prefab) == $"Assets/WaxFluidPrototype/Resources/{resourcePath}.glb" &&
                prefab.GetComponentInChildren<MeshRenderer>() != null &&
                prefab.GetComponentInChildren<MeshFilter>()?.sharedMesh != null,
                $"281 GLB を読み込めません: {resourcePath}");
        }
    }
}
#endif
