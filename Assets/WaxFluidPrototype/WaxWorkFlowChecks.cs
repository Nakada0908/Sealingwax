#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxWorkFlowChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("作業の流れ（6ステップ）", 0f) == true) yield break;

            CheckInitialStateAndLabels(onJudgmentLine);
            CheckFullCycleAndNextRound(onJudgmentLine);
            CheckNoAdvanceWhenUnmet(onJudgmentLine);
            CheckResetFromEveryStep(onJudgmentLine);
            CheckUnexpectedSequences(onJudgmentLine);
        }

        private static void CheckInitialStateAndLabels(Action<string> onJudgmentLine)
        {
            var flow = new WaxWorkFlow();
            Require(flow.CurrentStep == WaxWorkStep.LoadBeads,
                $"296 初期ステップが LoadBeads ではありません: {flow.CurrentStep}");
            Require(flow.CurrentLabel == "入れる",
                $"296 初期ラベルが「入れる」ではありません: {flow.CurrentLabel}");

            string[] expectedLabels = { "入れる", "溶かす", "注ぐ", "押す", "冷やす", "外す" };
            Require(WaxWorkFlow.StepCount == expectedLabels.Length,
                $"296 StepCount が {expectedLabels.Length} ではありません: {WaxWorkFlow.StepCount}");

            for (int i = 0; i < expectedLabels.Length; i++)
            {
                var step = (WaxWorkStep)i;
                Require(WaxWorkFlow.Label(step) == expectedLabels[i],
                    $"296 ステップ {i} のラベルが不一致です: {WaxWorkFlow.Label(step)}");
                Require(!string.IsNullOrWhiteSpace(WaxWorkFlow.Hint(step)),
                    $"296 ステップ {step} のヒントが空です。");
                Require(!flow.IsCompleted(step),
                    $"296 初期状態でステップ {step} が完了扱いになっています。");
            }

            onJudgmentLine?.Invoke("PASS 296 初期状態は「入れる」で、6ステップのラベルとヒントが揃っている");
        }

        private static void CheckFullCycleAndNextRound(Action<string> onJudgmentLine)
        {
            var flow = new WaxWorkFlow();

            flow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 5, allSpoonWaxMelted: false, hasPouredPool: false,
                pressExecuted: false, canReleaseHead: false, pieceFinished: false));
            Require(flow.CurrentStep == WaxWorkStep.Melt && flow.IsCompleted(WaxWorkStep.LoadBeads)
                && !flow.IsCompleted(WaxWorkStep.Melt),
                $"296 入れる→溶かす に遷移しませんでした: {flow.CurrentStep}");

            flow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 5, allSpoonWaxMelted: true, hasPouredPool: false,
                pressExecuted: false, canReleaseHead: false, pieceFinished: false));
            Require(flow.CurrentStep == WaxWorkStep.Pour && flow.IsCompleted(WaxWorkStep.Melt),
                $"296 溶かす→注ぐ に遷移しませんでした: {flow.CurrentStep}");

            flow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 5, allSpoonWaxMelted: true, hasPouredPool: true,
                pressExecuted: false, canReleaseHead: false, pieceFinished: false));
            Require(flow.CurrentStep == WaxWorkStep.Press && flow.IsCompleted(WaxWorkStep.Pour),
                $"296 注ぐ→押す に遷移しませんでした: {flow.CurrentStep}");

            flow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 0, allSpoonWaxMelted: false, hasPouredPool: true,
                pressExecuted: true, canReleaseHead: false, pieceFinished: false));
            Require(flow.CurrentStep == WaxWorkStep.Cool && flow.IsCompleted(WaxWorkStep.Press),
                $"296 押す→冷やす に遷移しませんでした: {flow.CurrentStep}");

            flow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 0, allSpoonWaxMelted: false, hasPouredPool: true,
                pressExecuted: true, canReleaseHead: true, pieceFinished: false));
            Require(flow.CurrentStep == WaxWorkStep.Release && flow.IsCompleted(WaxWorkStep.Cool)
                && !flow.IsCompleted(WaxWorkStep.Release),
                $"296 冷やす→外す に遷移しませんでした: {flow.CurrentStep}");

            flow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 0, allSpoonWaxMelted: false, hasPouredPool: false,
                pressExecuted: false, canReleaseHead: false, pieceFinished: true));
            Require(flow.CurrentStep == WaxWorkStep.LoadBeads && !flow.IsCompleted(WaxWorkStep.LoadBeads),
                $"296 外す→入れる（完成品確定）に戻りませんでした: {flow.CurrentStep}");

            // 2周目も再び「溶かす」へ進めること。
            flow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 1, allSpoonWaxMelted: false, hasPouredPool: false,
                pressExecuted: false, canReleaseHead: false, pieceFinished: false));
            Require(flow.CurrentStep == WaxWorkStep.Melt,
                $"296 2周目で 入れる→溶かす に遷移しませんでした: {flow.CurrentStep}");

            onJudgmentLine?.Invoke("PASS 296 6ステップ一巡・完成品確定での「入れる」復帰・2周目遷移");
        }

        private static void CheckNoAdvanceWhenUnmet(Action<string> onJudgmentLine)
        {
            var flow = new WaxWorkFlow();

            // 入れる: ビーズ0のまま融解/離型フラグだけ立っても進まない。
            flow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 0, allSpoonWaxMelted: true, hasPouredPool: false,
                pressExecuted: false, canReleaseHead: true, pieceFinished: false));
            Require(flow.CurrentStep == WaxWorkStep.LoadBeads,
                $"296 条件未達（ビーズ0）で「入れる」から進みました: {flow.CurrentStep}");

            // 溶かす: 未融解のままでは進まない。
            flow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 1, allSpoonWaxMelted: false, hasPouredPool: false,
                pressExecuted: false, canReleaseHead: false, pieceFinished: false));
            Require(flow.CurrentStep == WaxWorkStep.Melt,
                $"296 「溶かす」へ遷移しませんでした: {flow.CurrentStep}");
            flow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 3, allSpoonWaxMelted: false, hasPouredPool: false,
                pressExecuted: false, canReleaseHead: true, pieceFinished: false));
            Require(flow.CurrentStep == WaxWorkStep.Melt,
                $"296 条件未達（未融解）で「溶かす」から進みました: {flow.CurrentStep}");

            // 注ぐ: プール無しでは進まない。
            flow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 3, allSpoonWaxMelted: true, hasPouredPool: false,
                pressExecuted: false, canReleaseHead: false, pieceFinished: false));
            Require(flow.CurrentStep == WaxWorkStep.Pour,
                $"296 「注ぐ」へ遷移しませんでした: {flow.CurrentStep}");
            flow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 3, allSpoonWaxMelted: true, hasPouredPool: false,
                pressExecuted: false, canReleaseHead: true, pieceFinished: false));
            Require(flow.CurrentStep == WaxWorkStep.Pour,
                $"296 条件未達（プール無し）で「注ぐ」から進みました: {flow.CurrentStep}");

            // 押す: 押印未実行では CanReleaseHead が true でも進まない。
            flow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 3, allSpoonWaxMelted: true, hasPouredPool: true,
                pressExecuted: false, canReleaseHead: true, pieceFinished: false));
            Require(flow.CurrentStep == WaxWorkStep.Press,
                $"296 条件未達（押印未実行・押す前の冷却）で「押す」から進みました: {flow.CurrentStep}");

            // 冷やす: 外せない状態では進まない。
            flow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 0, allSpoonWaxMelted: false, hasPouredPool: true,
                pressExecuted: true, canReleaseHead: false, pieceFinished: false));
            Require(flow.CurrentStep == WaxWorkStep.Cool,
                $"296 「冷やす」へ遷移しませんでした: {flow.CurrentStep}");
            flow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 0, allSpoonWaxMelted: false, hasPouredPool: true,
                pressExecuted: true, canReleaseHead: false, pieceFinished: false));
            Require(flow.CurrentStep == WaxWorkStep.Cool,
                $"296 条件未達（離型不可）で「冷やす」から進みました: {flow.CurrentStep}");

            // 外す: 完成品未確定では「入れる」に戻らない。
            flow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 0, allSpoonWaxMelted: false, hasPouredPool: true,
                pressExecuted: true, canReleaseHead: true, pieceFinished: false));
            Require(flow.CurrentStep == WaxWorkStep.Release,
                $"296 「外す」へ遷移しませんでした: {flow.CurrentStep}");
            flow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 0, allSpoonWaxMelted: false, hasPouredPool: true,
                pressExecuted: true, canReleaseHead: true, pieceFinished: false));
            Require(flow.CurrentStep == WaxWorkStep.Release,
                $"296 条件未達（完成品未確定）で「外す」から進みました: {flow.CurrentStep}");

            onJudgmentLine?.Invoke("PASS 296 各ステップで条件未達のスナップショットでは進まない");
        }

        private static void CheckResetFromEveryStep(Action<string> onJudgmentLine)
        {
            var steps = new[]
            {
                WaxWorkStep.Melt,
                WaxWorkStep.Pour,
                WaxWorkStep.Press,
                WaxWorkStep.Cool,
                WaxWorkStep.Release,
            };

            foreach (var target in steps)
            {
                var flow = AdvanceTo(target);
                Require(flow.CurrentStep == target,
                    $"296 リセット検証の前提ステップ {target} へ到達できませんでした: {flow.CurrentStep}");
                flow.Reset();
                Require(flow.CurrentStep == WaxWorkStep.LoadBeads,
                    $"296 ステップ {target} からのリセットで「入れる」に戻りませんでした: {flow.CurrentStep}");
            }

            onJudgmentLine?.Invoke("PASS 296 全ステップから Reset() で「入れる」に戻る");
        }

        private static void CheckUnexpectedSequences(Action<string> onJudgmentLine)
        {
            // 負のビーズ数は 0 に丸められ、誤遷移せず例外も出ない。
            var flow = new WaxWorkFlow();
            var negativeSnapshot = new WaxWorkFlowSnapshot(
                spoonBeadCount: -5, allSpoonWaxMelted: false, hasPouredPool: false,
                pressExecuted: false, canReleaseHead: false, pieceFinished: false);
            Require(negativeSnapshot.SpoonBeadCount == 0,
                $"296 負のビーズ数が 0 に丸められませんでした: {negativeSnapshot.SpoonBeadCount}");
            flow.Observe(negativeSnapshot);
            Require(flow.CurrentStep == WaxWorkStep.LoadBeads,
                $"296 負のビーズ数で状態が変化しました: {flow.CurrentStep}");

            // 溶かし中・注ぐ状態でのビーズ追加や空スナップショットでも例外なく維持する。
            flow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 2, allSpoonWaxMelted: false, hasPouredPool: false,
                pressExecuted: false, canReleaseHead: false, pieceFinished: false));
            flow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 5, allSpoonWaxMelted: false, hasPouredPool: false,
                pressExecuted: false, canReleaseHead: false, pieceFinished: false));
            Require(flow.CurrentStep == WaxWorkStep.Melt,
                $"296 溶かし中のビーズ追加でステップが崩れました: {flow.CurrentStep}");

            flow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 5, allSpoonWaxMelted: true, hasPouredPool: false,
                pressExecuted: false, canReleaseHead: false, pieceFinished: false));
            flow.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 8, allSpoonWaxMelted: false, hasPouredPool: false,
                pressExecuted: false, canReleaseHead: false, pieceFinished: false));
            Require(flow.CurrentStep == WaxWorkStep.Pour,
                $"296 注ぐ状態でのビーズ追加で不要に巻き戻りました: {flow.CurrentStep}");

            // 途中からプール存在・押印完了が来た場合でも実態へ追従する。
            var jumpToPress = new WaxWorkFlow();
            jumpToPress.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 0, allSpoonWaxMelted: false, hasPouredPool: true,
                pressExecuted: false, canReleaseHead: true, pieceFinished: false));
            Require(jumpToPress.CurrentStep == WaxWorkStep.Press,
                $"296 プール存在のみでの追従先が「押す」ではありません: {jumpToPress.CurrentStep}");

            var jumpToRelease = new WaxWorkFlow();
            jumpToRelease.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 0, allSpoonWaxMelted: false, hasPouredPool: true,
                pressExecuted: true, canReleaseHead: true, pieceFinished: false));
            Require(jumpToRelease.CurrentStep == WaxWorkStep.Release,
                $"296 押印済み・離型可での追従先が「外す」ではありません: {jumpToRelease.CurrentStep}");

            // 途中ステップで完成品確定が来ても「入れる」に戻る。
            var finishMidway = AdvanceTo(WaxWorkStep.Press);
            finishMidway.Observe(new WaxWorkFlowSnapshot(
                spoonBeadCount: 0, allSpoonWaxMelted: false, hasPouredPool: false,
                pressExecuted: false, canReleaseHead: false, pieceFinished: true));
            Require(finishMidway.CurrentStep == WaxWorkStep.LoadBeads,
                $"296 途中ステップでの完成品確定で「入れる」に戻りませんでした: {finishMidway.CurrentStep}");

            // 全ステップ外から突然のリセット。
            jumpToRelease.Reset();
            Require(jumpToRelease.CurrentStep == WaxWorkStep.LoadBeads,
                $"296 追従後のリセットで「入れる」に戻りませんでした: {jumpToRelease.CurrentStep}");

            onJudgmentLine?.Invoke("PASS 296 想定外のスナップショット列でも例外なく動作し、追従・復帰を保証");
        }

        private static WaxWorkFlow AdvanceTo(WaxWorkStep target)
        {
            var flow = new WaxWorkFlow();
            if (target == WaxWorkStep.LoadBeads) return flow;

            flow.Observe(new WaxWorkFlowSnapshot(5, false, false, false, false, false));
            if (target == WaxWorkStep.Melt) return flow;

            flow.Observe(new WaxWorkFlowSnapshot(5, true, false, false, false, false));
            if (target == WaxWorkStep.Pour) return flow;

            flow.Observe(new WaxWorkFlowSnapshot(5, true, true, false, false, false));
            if (target == WaxWorkStep.Press) return flow;

            flow.Observe(new WaxWorkFlowSnapshot(0, false, true, true, false, false));
            if (target == WaxWorkStep.Cool) return flow;

            flow.Observe(new WaxWorkFlowSnapshot(0, false, true, true, true, false));
            return flow;
        }
    }
}
#endif
