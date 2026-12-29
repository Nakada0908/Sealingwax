#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxFirstPersonPlayChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("実プレイモード切替・対象対応表・ステップ連動ヒント", 0f) == true) yield break;

            CheckPlayModeTransitions(onJudgmentLine);
            CheckTargetActionBindings(onJudgmentLine);
            CheckStepLinkedPrompts(onJudgmentLine);
            CheckFirstPersonBoundsAndConstants(onJudgmentLine);
        }

        private static void CheckPlayModeTransitions(Action<string> onJudgmentLine)
        {
            Require(WaxPlayModeState.ModeCount == 3,
                $"299 ModeCount が 3 ではありません: {WaxPlayModeState.ModeCount}");
            Require(WaxPlayModeState.Label(WaxPlayMode.PressTrial) == "押印試験",
                $"299 PressTrial ラベルが不一致です: {WaxPlayModeState.Label(WaxPlayMode.PressTrial)}");
            Require(WaxPlayModeState.Label(WaxPlayMode.MeltingTrial) == "溶かす試験",
                $"299 MeltingTrial ラベルが不一致です: {WaxPlayModeState.Label(WaxPlayMode.MeltingTrial)}");
            Require(WaxPlayModeState.Label(WaxPlayMode.FirstPersonPlay) == "実プレイ",
                $"299 FirstPersonPlay ラベルが不一致です: {WaxPlayModeState.Label(WaxPlayMode.FirstPersonPlay)}");

            var state = new WaxPlayModeState();
            Require(state.Current == WaxPlayMode.PressTrial && !state.IsFirstPerson,
                $"299 初期モードが PressTrial ではありません: {state.Current}");
            Require(!state.TryTransitionTo(WaxPlayMode.PressTrial),
                "299 同モード PressTrial への遷移が false になりませんでした。");

            Require(state.TryTransitionTo(WaxPlayMode.FirstPersonPlay)
                && state.Current == WaxPlayMode.FirstPersonPlay
                && state.IsFirstPerson,
                $"299 PressTrial → FirstPersonPlay へ遷移できませんでした: {state.Current}");
            Require(!state.TryTransitionTo(WaxPlayMode.FirstPersonPlay),
                "299 同モード FirstPersonPlay への遷移が false になりませんでした。");

            Require(state.TryTransitionTo(WaxPlayMode.MeltingTrial)
                && state.Current == WaxPlayMode.MeltingTrial
                && !state.IsFirstPerson,
                $"299 FirstPersonPlay → MeltingTrial へ戻れませんでした: {state.Current}");
            Require(state.TryTransitionTo(WaxPlayMode.FirstPersonPlay)
                && state.IsFirstPerson,
                $"299 MeltingTrial → FirstPersonPlay へ遷移できませんでした: {state.Current}");
            Require(state.TryTransitionTo(WaxPlayMode.PressTrial)
                && state.Current == WaxPlayMode.PressTrial
                && !state.IsFirstPerson,
                $"299 FirstPersonPlay → PressTrial へ戻れませんでした: {state.Current}");

            bool unknownThrew = false;
            try
            {
                state.TryTransitionTo((WaxPlayMode)999);
            }
            catch (ArgumentOutOfRangeException)
            {
                unknownThrew = true;
            }
            Require(unknownThrew, "299 未知の WaxPlayMode への遷移が例外を投げませんでした。");

            onJudgmentLine?.Invoke("PASS 299 実プレイモード列挙・遷移・冪等性・未知値ガード");
        }

        private static void CheckTargetActionBindings(Action<string> onJudgmentLine)
        {
            var bindings = WaxFirstPersonInteractions.Bindings;
            Require(bindings != null && bindings.Length >= 4,
                "299 対象→操作の対応表に必須4種が足りません。");

            var seen = new HashSet<WaxInteractTarget>();
            for (int i = 0; i < bindings.Length; i++)
            {
                var entry = bindings[i];
                Require(entry.Target != WaxInteractTarget.None,
                    "299 対応表に None が含まれています。");
                Require(seen.Add(entry.Target),
                    $"299 対応表に対象 {entry.Target} が重複登録されています。");
                Require(!string.IsNullOrWhiteSpace(entry.DisplayName),
                    $"299 対象 {entry.Target} の表示名が空です。");
            }

            (WaxInteractTarget target, WaxInteractAction expected)[] required =
            {
                (WaxInteractTarget.TrayOrSpoon, WaxInteractAction.LoadBead),
                (WaxInteractTarget.WorkMat, WaxInteractAction.StartPress),
                (WaxInteractTarget.StampHead, WaxInteractAction.ReleaseHead),
                (WaxInteractTarget.ResetStation, WaxInteractAction.Reset),
                (WaxInteractTarget.Furnace, WaxInteractAction.None),
            };
            for (int i = 0; i < required.Length; i++)
            {
                var (target, expected) = required[i];
                Require(WaxFirstPersonInteractions.TryGetBinding(target, out var binding),
                    $"299 対応表に対象 {target} が存在しません。");
                Require(binding.Action == expected && WaxFirstPersonInteractions.ActionFor(target) == expected,
                    $"299 対象 {target} の操作が想定({expected})と異なります: {binding.Action}");
            }

            WaxInteractTarget[] unknownTargets =
            {
                WaxInteractTarget.None,
                (WaxInteractTarget)999,
                (WaxInteractTarget)(-1),
            };
            var context = new WaxInteractContext(
                WaxWorkStep.LoadBeads, canLoadBead: true, hasPouredWax: true,
                isHeadPressed: true, canReleaseHead: true, canReset: true);
            for (int i = 0; i < unknownTargets.Length; i++)
            {
                var unknown = unknownTargets[i];
                Require(!WaxFirstPersonInteractions.TryGetBinding(unknown, out _),
                    $"299 未知の対象 {unknown} で TryGetBinding が true になりました。");
                Require(WaxFirstPersonInteractions.ActionFor(unknown) == WaxInteractAction.None,
                    $"299 未知の対象 {unknown} で操作なしになりませんでした。");
                WaxTargetPrompt prompt = WaxFirstPersonInteractions.ResolvePrompt(unknown, context);
                Require(!prompt.HasTarget && prompt.ExecutableAction == WaxInteractAction.None,
                    $"299 未知の対象 {unknown} のプロンプトが空になりませんでした。");
            }

            onJudgmentLine?.Invoke("PASS 299 対象→操作の対応表が必須4種を含み、未知の対象では操作なし");
        }

        private static void CheckStepLinkedPrompts(Action<string> onJudgmentLine)
        {
            // トレイ／スプーン × 入れる（装填可）
            WaxTargetPrompt loadOk = WaxFirstPersonInteractions.ResolvePrompt(
                WaxInteractTarget.TrayOrSpoon,
                new WaxInteractContext(WaxWorkStep.LoadBeads, true, false, false, false, true));
            Require(loadOk.HasTarget
                && loadOk.ExecutableAction == WaxInteractAction.LoadBead
                && loadOk.ActionText.Contains("E：ワックスを1粒入れる"),
                $"299 トレイ×入れる(可)のヒントが不正です: {loadOk.FormatSingleLine()}");

            // トレイ／スプーン × 入れる（装填不可）
            WaxTargetPrompt loadNg = WaxFirstPersonInteractions.ResolvePrompt(
                WaxInteractTarget.TrayOrSpoon,
                new WaxInteractContext(WaxWorkStep.LoadBeads, false, false, false, false, true));
            Require(loadNg.HasTarget && loadNg.ExecutableAction == WaxInteractAction.None,
                $"299 トレイ×入れる(不可)で操作が実行可能になっています: {loadNg.FormatSingleLine()}");

            // トレイ／スプーン × 注ぐ（連続操作は E 化せずパネル案内）
            WaxTargetPrompt spoonPour = WaxFirstPersonInteractions.ResolvePrompt(
                WaxInteractTarget.TrayOrSpoon,
                new WaxInteractContext(WaxWorkStep.Pour, true, false, false, false, true));
            Require(spoonPour.HasTarget
                && spoonPour.ExecutableAction == WaxInteractAction.None
                && spoonPour.ActionText.Contains("パネルで調整"),
                $"299 スプーン×注ぐがパネル調整ヒントになりませんでした: {spoonPour.FormatSingleLine()}");

            // 作業マット × 押す（蝋あり・未押印）
            WaxTargetPrompt matPress = WaxFirstPersonInteractions.ResolvePrompt(
                WaxInteractTarget.WorkMat,
                new WaxInteractContext(WaxWorkStep.Press, false, true, false, false, true));
            Require(matPress.HasTarget
                && matPress.ExecutableAction == WaxInteractAction.StartPress
                && matPress.ActionText.Contains("E：押す"),
                $"299 作業マット×押す(蝋あり)のヒントが不正です: {matPress.FormatSingleLine()}");

            // 作業マット × 入れる（蝋なし）
            WaxTargetPrompt matEmpty = WaxFirstPersonInteractions.ResolvePrompt(
                WaxInteractTarget.WorkMat,
                new WaxInteractContext(WaxWorkStep.LoadBeads, false, false, false, false, true));
            Require(matEmpty.HasTarget && matEmpty.ExecutableAction == WaxInteractAction.None,
                $"299 作業マット×蝋なしで操作が実行可能になっています: {matEmpty.FormatSingleLine()}");

            // ヘッド × 冷やす（押印中・離型不可）
            WaxTargetPrompt headCool = WaxFirstPersonInteractions.ResolvePrompt(
                WaxInteractTarget.StampHead,
                new WaxInteractContext(WaxWorkStep.Cool, false, true, true, false, true));
            Require(headCool.HasTarget && headCool.ExecutableAction == WaxInteractAction.None,
                $"299 ヘッド×冷やす(離型不可)で操作が実行可能になっています: {headCool.FormatSingleLine()}");

            // ヘッド × 外す（押印中・離型可）
            WaxTargetPrompt headRelease = WaxFirstPersonInteractions.ResolvePrompt(
                WaxInteractTarget.StampHead,
                new WaxInteractContext(WaxWorkStep.Release, false, true, true, true, true));
            Require(headRelease.HasTarget
                && headRelease.ExecutableAction == WaxInteractAction.ReleaseHead
                && headRelease.ActionText.Contains("E：ヘッドを外す"),
                $"299 ヘッド×外す(離型可)のヒントが不正です: {headRelease.FormatSingleLine()}");

            // ヘッド × 押す（未押印）
            WaxTargetPrompt headIdle = WaxFirstPersonInteractions.ResolvePrompt(
                WaxInteractTarget.StampHead,
                new WaxInteractContext(WaxWorkStep.Press, false, true, false, false, true));
            Require(headIdle.HasTarget
                && headIdle.ExecutableAction == WaxInteractAction.None
                && headIdle.ActionText.Contains("パネルで調整"),
                $"299 ヘッド×未押印がパネル調整ヒントになりませんでした: {headIdle.FormatSingleLine()}");

            // リセット台 × リセット可
            WaxTargetPrompt resetOk = WaxFirstPersonInteractions.ResolvePrompt(
                WaxInteractTarget.ResetStation,
                new WaxInteractContext(WaxWorkStep.Melt, false, false, false, false, true));
            Require(resetOk.HasTarget
                && resetOk.ExecutableAction == WaxInteractAction.Reset
                && resetOk.ActionText.Contains("E：リセット"),
                $"299 リセット台のヒントが不正です: {resetOk.FormatSingleLine()}");

            // 炉 × 溶かす（パネル案内）
            WaxTargetPrompt furnaceMelt = WaxFirstPersonInteractions.ResolvePrompt(
                WaxInteractTarget.Furnace,
                new WaxInteractContext(WaxWorkStep.Melt, false, false, false, false, true));
            Require(furnaceMelt.HasTarget
                && furnaceMelt.ExecutableAction == WaxInteractAction.None
                && furnaceMelt.ActionText.Contains("パネルで調整"),
                $"299 炉×溶かすがパネル調整ヒントになりませんでした: {furnaceMelt.FormatSingleLine()}");

            onJudgmentLine?.Invoke("PASS 299 流れのステップと対象の組み合わせでヒント文言と実行可否が決まる");
        }

        private static void CheckFirstPersonBoundsAndConstants(Action<string> onJudgmentLine)
        {
            Require(WaxFirstPersonInteractions.EyeHeightMm > 0f,
                $"299 EyeHeightMm が正ではありません: {WaxFirstPersonInteractions.EyeHeightMm}");
            Require(WaxFirstPersonInteractions.InteractionReachMm > 0f,
                $"299 InteractionReachMm が正ではありません: {WaxFirstPersonInteractions.InteractionReachMm}");

            Rect room = WaxPlayerMovement.RoomBounds;
            Vector2[] probes =
            {
                WaxPlayerMovement.DefaultPosition,
                WaxFirstPersonInteractions.WorkbenchCoreObstacle.center,
                WaxFirstPersonInteractions.FurnaceObstacle.center,
                new(room.xMin - 20f, room.yMin - 20f),
                new(room.xMax + 20f, room.yMax + 20f),
            };
            for (int i = 0; i < probes.Length; i++)
            {
                Vector2 clamped = WaxFirstPersonInteractions.ClampFirstPersonPosition(probes[i]);
                Require(clamped.x >= room.xMin && clamped.x <= room.xMax
                    && clamped.y >= room.yMin && clamped.y <= room.yMax,
                    $"299 一人称クランプ結果が部屋の範囲外です: {probes[i]} -> {clamped}");
                Require(!WaxFirstPersonInteractions.IsStrictlyInside(clamped, WaxFirstPersonInteractions.WorkbenchCoreObstacle),
                    $"299 一人称クランプ結果が作業台中心にめり込んでいます: {probes[i]} -> {clamped}");
                Require(!WaxFirstPersonInteractions.IsStrictlyInside(clamped, WaxFirstPersonInteractions.FurnaceObstacle),
                    $"299 一人称クランプ結果が炉にめり込んでいます: {probes[i]} -> {clamped}");
            }

            Vector2 defaultClamped = WaxFirstPersonInteractions.ClampFirstPersonPosition(WaxPlayerMovement.DefaultPosition);
            Require(defaultClamped == WaxPlayerMovement.DefaultPosition,
                $"299 初期位置が一人称の移動可能範囲外です: {WaxPlayerMovement.DefaultPosition} -> {defaultClamped}");

            onJudgmentLine?.Invoke("PASS 299 一人称視点定数・移動範囲・障害物押し出しの整合");
        }
    }
}
#endif
