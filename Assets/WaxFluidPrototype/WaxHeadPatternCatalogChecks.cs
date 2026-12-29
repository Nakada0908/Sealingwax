#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxHeadPatternCatalogChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("量産柄ヘッドのカタログと購入・装備", 0f) == true) yield break;

            CheckCatalog();
            onJudgmentLine?.Invoke("PASS 241b ヘッド193件と柄リソース190件の件数・重複");

            Require(WaxHeadCatalog.Find("pattern-001") == null &&
                WaxHeadCatalog.Find("pattern-003") == null &&
                WaxHeadCatalog.Find("pattern-011") == null &&
                WaxHeadCatalog.Find("pattern-hoshimachi-tsuki") != null &&
                WaxHeadCatalog.Find("pattern-goben-no-ume") != null &&
                WaxHeadCatalog.Find("pattern-tabibito-no-rashinban") != null,
                "241b 代表柄3点のヘッドIDが不一致です。");
            CheckPattern("pattern-002", "朝凪の山");
            CheckPattern("pattern-190", "風切るスケート"); // 289 で pattern-051〜190 を日本語名化したため更新
            onJudgmentLine?.Invoke("PASS 241b 代表柄3点と量産柄の先頭・末尾の検索");

            CheckPurchaseAndEquip();
            onJudgmentLine?.Invoke("PASS 241b pattern-002 の購入と装備");
            yield return null;
        }

        internal static IEnumerable<object> RunModelHeads(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("モデルヘッドの柄読み込みと装備切り替え", 0f) == true) yield break;
            var models = new[]
            {
                (id: "model-029", name: "蜂", depthMm: 0.60f),
                (id: "model-035", name: "ペガサス", depthMm: 0.60f),
                (id: "model-047", name: "バラ窓", depthMm: 0.56f),
            };
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "278 流体ソルバーが見つかりません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            WaxStampHead generated = null;
            try
            {
                var state = new WaxProductState { MoneyYen = 2700 };
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                var transactions = new WaxProductTransactions(state, save);
                foreach (var model in models)
                {
                    var head = WaxHeadCatalog.Find(model.id);
                    Require(head != null && head.DisplayName == model.name && head.PatternResource == model.id &&
                        head.RadiusMm == WaxStampHeightfield.Radius && head.PriceYen == 900 && !head.IsDefaultOwned,
                        $"278 ヘッド定義が不一致です: {model.id}");
                    Require(WaxHeadPurchase.TryBuyHead(state, transactions, state.NextTransactionId++, model.id) &&
                        state.OwnedHeadIds.Contains(model.id) &&
                        WaxHeadPurchase.TryEquipHead(state, transactions, state.NextTransactionId++, model.id) &&
                        WaxHeadCatalog.EquippedDefinition(state) == head,
                        $"278 購入・所持・装備に失敗しました: {model.id}");

                    var stamp = WaxHeadPatternLoader.LoadPatternHead(head, out var nextGenerated);
                    try
                    {
                        Require(stamp != null && WaxStampHeightfield.IsCompatible(stamp.Heightfield),
                            $"278 柄を読み込めません: {model.id}");
                        CheckModelDimensions(stamp, model.depthMm);
                        fluid.SetStampMode(WaxStampMode.Product, stamp);
                        Require(fluid.ActiveStampHead == stamp && fluid.ActiveStampHeightfield == stamp.Heightfield,
                            $"278 成形用のヘッドを切り替えられません: {model.id}");
                    }
                    finally
                    {
                        WaxStampHead.DestroyGenerated(generated);
                        generated = nextGenerated;
                    }
                    onJudgmentLine?.Invoke($"PASS 278 {model.name} 柄読み込み・寸法・購入・装備切り替え");
                    yield return null;
                }
            }
            finally
            {
                WaxStampHead.DestroyGenerated(generated);
                Directory.Delete(directory, true);
            }
        }

        private static void CheckModelDimensions(WaxStampHead stamp, float expectedDepthMm)
        {
            const float tolerance = WaxStampHeightfield.DepthUnit;
            Require(stamp.MaximumDepth > 0f && stamp.MaximumDepth <= WaxHeadPatternData.PatternMaxDepthMm + tolerance &&
                Mathf.Abs(stamp.MaximumDepth - expectedDepthMm) <= tolerance,
                $"278 最大深さが不一致です: {stamp.DisplayName} {stamp.MaximumDepth}mm");

            const int size = WaxStampHeightfield.Size;
            const float radius = WaxStampHeightfield.Radius;
            var pixels = stamp.Heightfield.GetPixelData<ushort>(0);
            for (int z = 0; z < size; z++)
            for (int x = 0; x < size; x++)
            {
                if (pixels[z * size + x] != 0 && WaxStampHeightfield.TexelCenter(x, z).sqrMagnitude >= radius * radius)
                    throw new InvalidDataException($"278 柄が半径の外にあります: {stamp.DisplayName} ({x}, {z})");
            }
        }

        private static void CheckCatalog()
        {
            Require(WaxHeadCatalog.Original.Count == 193, "241b ヘッドの総数が193件ではありません。");
            var headIds = new HashSet<string>();
            var resources = new HashSet<string>();
            foreach (var head in WaxHeadCatalog.Original)
            {
                Require(headIds.Add(head.HeadId), $"241b ヘッドIDが重複しています: {head.HeadId}");
                if (string.IsNullOrEmpty(head.PatternResource)) continue;
                Require(resources.Add(head.PatternResource), $"241b 柄リソースが重複しています: {head.PatternResource}");
            }
            Require(resources.Count == 190, "241b 柄リソースの総数が190件ではありません。");
        }

        private static void CheckPattern(string slug, string displayName)
        {
            var head = WaxHeadCatalog.Find(slug);
            Require(head != null && head.DisplayName == displayName && head.PatternResource == slug &&
                head.RadiusMm == 12.5f && head.PriceYen == 1500 && !head.IsDefaultOwned,
                $"241b {slug} のヘッド定義が不一致です。");
        }

        private static void CheckPurchaseAndEquip()
        {
            const string headId = "pattern-002";
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                var state = new WaxProductState { MoneyYen = 1500 };
                var transactions = new WaxProductTransactions(state, save);
                Require(WaxHeadPurchase.TryBuyHead(state, transactions, 1, headId) &&
                    state.MoneyYen == 0 && state.OwnedHeadIds.Contains(headId),
                    "241b pattern-002 の購入に失敗しました。");
                Require(WaxHeadPurchase.TryEquipHead(state, transactions, 2, headId) &&
                    state.EquippedHeadId == headId && WaxHeadCatalog.EquippedDefinition(state).HeadId == headId,
                    "241b pattern-002 の装備に失敗しました。");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }
    }
}
#endif
