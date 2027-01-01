#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    // 項目342：操作ガイド（アトリエ6工程＋調合の対応表・外す工程の実在ボタン名・ショップのヒント定義）。
    internal static class WaxOperationGuideChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("操作ガイド（アトリエ対応表・外すボタン名・ショップヒント）", 0f) == true)
                yield break;

            CheckAtelierGuideTableCoverage(onJudgmentLine);
            CheckReleaseGuideContainsHeadRaiseButton(onJudgmentLine);
            CheckShopHints(onJudgmentLine);
        }

        private static void CheckAtelierGuideTableCoverage(Action<string> onJudgmentLine)
        {
            var entries = WaxOperationGuide.AtelierEntries;
            Require(entries != null && entries.Length == WaxOperationGuide.AtelierStateCount
                && WaxOperationGuide.AtelierStateCount == WaxWorkFlow.StepCount + 1,
                $"342 AtelierEntries の件数が 6工程＋調合（{WaxWorkFlow.StepCount + 1}）と一致しません: {entries?.Length ?? -1}");

            var seen = new HashSet<WaxAtelierGuideState>();
            for (int i = 0; i < entries.Length; i++)
            {
                var entry = entries[i];
                Require(seen.Add(entry.State),
                    $"342 AtelierEntries に状態 {entry.State} が重複しています。");
                Require(!string.IsNullOrWhiteSpace(entry.StateLabel),
                    $"342 状態 {entry.State} の StateLabel が空です。");
                Require(!string.IsNullOrWhiteSpace(entry.ActionSummary),
                    $"342 状態 {entry.State} の ActionSummary が空です。");
                Require(!string.IsNullOrWhiteSpace(entry.OperationText),
                    $"342 状態 {entry.State} の OperationText が空です。");
                Require(!string.IsNullOrWhiteSpace(entry.PrimaryButtonLabel),
                    $"342 状態 {entry.State} の PrimaryButtonLabel が空です。");
                string line = entry.NextActionLine;
                Require(!string.IsNullOrWhiteSpace(line)
                    && line.StartsWith("次の操作：", StringComparison.Ordinal)
                    && line.Contains($"［{entry.PrimaryButtonLabel}］"),
                    $"342 状態 {entry.State} の案内文形式または主ボタン表記が不正です: {line}");
            }

            foreach (WaxAtelierGuideState state in Enum.GetValues(typeof(WaxAtelierGuideState)))
            {
                Require(seen.Contains(state),
                    $"342 AtelierEntries に状態 {state} が含まれていません。");
                var resolved = WaxOperationGuide.GetAtelierGuide(state);
                Require(resolved.State == state
                    && WaxOperationGuide.FormatAtelierNextAction(state) == resolved.NextActionLine,
                    $"342 状態 {state} の取得・整形結果が一致しません。");
            }

            for (int i = 0; i < WaxWorkFlow.StepCount; i++)
            {
                var step = (WaxWorkStep)i;
                var guideState = WaxOperationGuide.ResolveAtelierState(step, isBlendingActive: false);
                var entry = WaxOperationGuide.GetAtelierGuide(guideState);
                Require(entry.StateLabel == WaxWorkFlow.Label(step),
                    $"342 ステップ {step} の StateLabel({entry.StateLabel}) が WaxWorkFlow.Label({WaxWorkFlow.Label(step)}) と一致しません。");
                Require(WaxOperationGuide.FormatAtelierNextAction(step) == entry.NextActionLine,
                    $"342 ステップ {step} の FormatAtelierNextAction が対応表と一致しません。");
                Require(WaxOperationGuide.ResolveAtelierState(step, isBlendingActive: true) == WaxAtelierGuideState.Blending,
                    $"342 ステップ {step}（調合中）が Blending に解決されません。");
            }

            var blendingEntry = WaxOperationGuide.GetAtelierGuide(WaxAtelierGuideState.Blending);
            Require(blendingEntry.StateLabel == "調合",
                $"342 Blending の StateLabel が「調合」ではありません: {blendingEntry.StateLabel}");

            bool unknownStepThrew = false;
            try
            {
                WaxOperationGuide.ResolveAtelierState((WaxWorkStep)999, isBlendingActive: false);
            }
            catch (ArgumentOutOfRangeException)
            {
                unknownStepThrew = true;
            }
            Require(unknownStepThrew, "342 未知の WaxWorkStep が ArgumentOutOfRangeException を投げませんでした。");

            bool unknownStateThrew = false;
            try
            {
                WaxOperationGuide.GetAtelierGuide((WaxAtelierGuideState)999);
            }
            catch (ArgumentOutOfRangeException)
            {
                unknownStateThrew = true;
            }
            Require(unknownStateThrew, "342 未知の WaxAtelierGuideState が ArgumentOutOfRangeException を投げませんでした。");

            onJudgmentLine?.Invoke("PASS 342 アトリエ6工程＋調合の全7状態に案内文・主ボタン表記が網羅され、未知値ガードが機能");
        }

        private static void CheckReleaseGuideContainsHeadRaiseButton(Action<string> onJudgmentLine)
        {
            Require(WaxOperationGuide.HeadRaiseButtonLabel == "Space ヘッドを上げる",
                $"342 ヘッドを上げるボタン名定数が実在表記と一致しません: {WaxOperationGuide.HeadRaiseButtonLabel}");
            Require(WaxOperationGuide.FinishPieceButtonLabel == "完成品として確定",
                $"342 完成品確定ボタン名定数が実在表記と一致しません: {WaxOperationGuide.FinishPieceButtonLabel}");

            var release = WaxOperationGuide.GetAtelierGuide(WaxWorkStep.Release);
            Require(release.PrimaryButtonLabel == WaxOperationGuide.HeadRaiseButtonLabel,
                $"342 外す工程の PrimaryButtonLabel が「{WaxOperationGuide.HeadRaiseButtonLabel}」ではありません: {release.PrimaryButtonLabel}");
            Require(release.NextActionLine.Contains(WaxOperationGuide.HeadRaiseButtonLabel)
                && release.NextActionLine.Contains(WaxOperationGuide.FinishPieceButtonLabel),
                $"342 外す工程の案内文にヘッド上昇・完成品確定ボタン名が含まれていません: {release.NextActionLine}");

            onJudgmentLine?.Invoke($"PASS 342 外す工程の案内文に実在ボタン名「{WaxOperationGuide.HeadRaiseButtonLabel}」「{WaxOperationGuide.FinishPieceButtonLabel}」を含む");
        }

        private static void CheckShopHints(Action<string> onJudgmentLine)
        {
            string reticleHint = WaxOperationGuide.FormatShopReticleHint("テスト商品", "500円");
            Require(reticleHint.Contains("テスト商品")
                && reticleHint.Contains("500円")
                && reticleHint.Contains("クリックで詳しく見る")
                && reticleHint.Contains(WaxOperationGuide.ShopReticleInspectActionText),
                $"342 レティクルヒントに商品名・価格・詳しく見る案内が不足しています: {reticleHint}");

            string persistent = WaxOperationGuide.ShopPersistentHint;
            Require(persistent.Contains("WASD")
                && persistent.Contains("Shift")
                && persistent.Contains("左クリック")
                && persistent.Contains("詳しく見る")
                && persistent.Contains(WaxOperationGuide.ShopCartButtonPrefix),
                $"342 ショップ常駐ヒントに必要な操作案内が不足しています: {persistent}");

            string checkoutHint = WaxOperationGuide.ShopCheckoutCounterHint;
            Require(checkoutHint.Contains("会計はこちら")
                && checkoutHint.Contains(WaxOperationGuide.ShopCartButtonPrefix)
                && checkoutHint.Contains(WaxOperationGuide.ShopCheckoutButtonLabel),
                $"342 会計カウンター接近ヒントが不正です: {checkoutHint}");

            string forgeHint = WaxOperationGuide.ShopForgeCounterHint;
            Require(forgeHint.Contains("鍛冶はこちら")
                && forgeHint.Contains(WaxOperationGuide.ShopForgeButtonLabel),
                $"342 鍛冶カウンター接近ヒントが不正です: {forgeHint}");

            Require(WaxOperationGuide.ResolveShopCounterHint(nearCheckout: true, nearForge: false) == checkoutHint
                && WaxOperationGuide.ResolveShopCounterHint(nearCheckout: true, nearForge: true) == checkoutHint
                && WaxOperationGuide.ResolveShopCounterHint(nearCheckout: false, nearForge: true) == forgeHint
                && WaxOperationGuide.ResolveShopCounterHint(nearCheckout: false, nearForge: false) == string.Empty,
                "342 ResolveShopCounterHint の判定が不正です。");

            Vector3 checkoutPos = WaxShopLayout.CounterCenter(WaxShopLayout.CheckoutCounterIndex);
            Vector3 forgePos = WaxShopLayout.CounterCenter(WaxShopLayout.ForgeCounterIndex);
            Vector3 spawnPos = new(0f, WaxFirstPersonInteractions.EyeHeightFromFloorMm, WaxShopLayout.SpawnZ);
            Require(WaxOperationGuide.ResolveShopCounterHint(
                    WaxShopLayout.IsNearCounter(checkoutPos, WaxShopLayout.CheckoutCounterIndex),
                    WaxShopLayout.IsNearCounter(checkoutPos, WaxShopLayout.ForgeCounterIndex)) == checkoutHint,
                "342 会計カウンター位置で会計ヒントが表示されません。");
            Require(WaxOperationGuide.ResolveShopCounterHint(
                    WaxShopLayout.IsNearCounter(forgePos, WaxShopLayout.CheckoutCounterIndex),
                    WaxShopLayout.IsNearCounter(forgePos, WaxShopLayout.ForgeCounterIndex)) == forgeHint,
                "342 鍛冶カウンター位置で鍛冶ヒントが表示されません。");
            Require(WaxOperationGuide.ResolveShopCounterHint(
                    WaxShopLayout.IsNearCounter(spawnPos, WaxShopLayout.CheckoutCounterIndex),
                    WaxShopLayout.IsNearCounter(spawnPos, WaxShopLayout.ForgeCounterIndex)) == string.Empty,
                "342 スポーン位置で不要なカウンターヒントが表示されています。");

            onJudgmentLine?.Invoke("PASS 342 ショップのレティクルヒント・常駐ヒント・会計/鍛冶カウンター接近ヒントの定義と距離判定連動");
        }
    }
}
#endif
