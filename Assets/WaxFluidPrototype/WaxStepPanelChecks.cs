#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public sealed partial class WaxFluidDemo
    {
        internal static IEnumerable<object> RunStepPanelChecks(
            Action<string> onJudgmentLine, Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("実プレイの工程パネル・操作の結線・外す条件", 0f) == true)
                yield break;

            var host = new GameObject("368 step panel check") { hideFlags = HideFlags.HideAndDontSave };
            host.SetActive(false);
            try
            {
                var demo = host.AddComponent<WaxFluidDemo>();
                WaxPlayUiActions actions = demo.BuildPlayUiActions();
                Require(actions.StartPress == demo.PlayUiStartPress && actions.RaiseHead == demo.PlayUiRaiseHead,
                    "368 押印または剥離の操作が既存メソッドに結線されていません。");
                Require(actions.CyclePressSpeed == demo.CyclePressSpeed && actions.CycleGap == demo.CycleGap,
                    "368 押す速さまたは最小隙間の切替が既存メソッドに結線されていません。");

                // 実行時のボタンを通して呼び出し先を確認し、物理シミュレーションは起動しない。
                int presses = 0;
                int releases = 0;
                actions.StartPress = () => presses++;
                actions.RaiseHead = () => releases++;
                using var ui = new WaxPlayCanvasUi(host.transform, actions);
                var snapshot = new WaxPlayUiSnapshot
                {
                    IsMeltingMode = true,
                    LoadedBeadCount = 2,
                    MaxBeadCount = WaxBeadMelting.MaximumBeads,
                    CanLoadMoreBeads = true,
                    HasLoadableTrayLot = true,
                    IsSpoonAtWork = true,
                    SpoonTemperature = 65f,
                    MeltFraction = 0.5f,
                };

                SyncStepPanel(ui, snapshot, WaxWorkStep.LoadBeads);
                SyncStepPanel(ui, snapshot, WaxWorkStep.Melt);
                Require(!ui.HasAnyHeatingButtonInPlayCanvas() && ui.MeltMoveToFurnaceButton.interactable,
                    "368 加熱ボタンが残っているか、炉へ移動できません。");
                Require(ui.CurrentMeltStatusText.Contains("自動で加熱") && ui.CurrentMeltStatusText.Contains($"{snapshot.SpoonTemperature:F1}℃")
                    && ui.CurrentMeltStatusText.Contains("溶融"), "368 溶かす状態の表示が不足しています。");
                snapshot.IsSpoonAtWork = false;
                snapshot.IsSpoonOverFurnace = true;
                snapshot.IsHeating = true;
                ui.Sync(snapshot);
                Require(!ui.MeltMoveToFurnaceButton.interactable && ui.CurrentMeltStatusText.Contains("自動加熱中"),
                    "368 炉上で移動ボタンまたは自動加熱表示が不正です。");

                snapshot.IsHeating = false;
                snapshot.IsSpoonOverFurnace = false;
                snapshot.IsSpoonAtWork = true;
                snapshot.CanTiltSpoon = true;
                snapshot.SpoonTiltDegrees = 15f;
                snapshot.NormalPouredCount = 120;
                GameObject pour = SyncStepPanel(ui, snapshot, WaxWorkStep.Pour);
                Require(pour.GetComponentsInChildren<WaxUiHoldButton>(true).Length == 2
                    && FindStepButton(pour, WaxOperationGuide.TiltIncreaseButtonLabel).interactable
                    && FindStepButton(pour, "Q 傾き－（長押し）").interactable,
                    "368 注ぐ工程の長押し操作が不足しています。");
                string hint = pour.transform.Find("Actions/KeyboardHint").GetComponent<Text>().text;
                Require(hint.Contains("E") && hint.Contains("Q") && hint.Contains("Z")
                    && StepStatus(pour).Contains($"{snapshot.SpoonTiltDegrees:F1}°") && StepStatus(pour).Contains("120粒子"),
                    "368 注ぐ工程のキー案内または状態表示が不足しています。");

                snapshot.HeadName = "検証用ヘッド";
                GameObject press = SyncStepPanel(ui, snapshot, WaxWorkStep.Press);
                Button pressButton = FindStepButton(press, WaxOperationGuide.HeadPressButtonLabel);
                Require(!pressButton.interactable && StepStatus(press).Contains(snapshot.HeadName),
                    "368 押印不可時のボタンまたはヘッド名が不正です。");
                snapshot.CanStartPress = true;
                snapshot.CanSwitchToStamp = true;
                ui.Sync(snapshot);
                Require(pressButton.interactable, "368 押印可能時にボタンが無効です。");
                pressButton.onClick.Invoke();
                Require(presses == 1 && releases == 0, "368 押すボタンの呼び出し先が不正です。");

                snapshot.IsMeltingMode = false;
                snapshot.IsPressed = true;
                snapshot.CanStartPress = false;
                snapshot.PouredTemperature = 45f;
                snapshot.ReleaseSolidification = "全体固化 90%／ヘッド接触層の固化 95%";
                GameObject cool = SyncStepPanel(ui, snapshot, WaxWorkStep.Cool);
                Require(cool.GetComponentsInChildren<Button>(true).Length == 0
                    && StepStatus(cool).Contains($"{snapshot.PouredTemperature:F1}℃") && StepStatus(cool).Contains(snapshot.ReleaseSolidification),
                    "368 冷やす工程の待機表示が不正です。");
                snapshot.CanReleaseHead = true;
                ui.Sync(snapshot);
                Require(StepStatus(cool).Contains("「外す」"), "368 外せる状態で次工程の案内がありません。");

                snapshot.CanReleaseHead = false;
                snapshot.CanRaiseHead = true;
                GameObject release = SyncStepPanel(ui, snapshot, WaxWorkStep.Release);
                Button raiseButton = FindStepButton(release, WaxOperationGuide.HeadRaiseButtonLabel);
                Require(!raiseButton.interactable && StepStatus(release).Contains("まだ冷えていません"),
                    "368 CanReleaseHead が偽のときの外すボタンまたは理由表示が不正です。");
                snapshot.CanReleaseHead = true;
                ui.Sync(snapshot);
                Require(raiseButton.interactable && StepStatus(release).Contains("外せます"),
                    "368 外せる状態でボタンまたは状態表示が不正です。");
                raiseButton.onClick.Invoke();
                Require(releases == 1 && presses == 1, "368 外すボタンの呼び出し先が不正です。");
                snapshot.IsPressed = false;
                snapshot.CanRaiseHead = false;
                snapshot.CanFinishPiece = true;
                ui.Sync(snapshot);
                Require(!raiseButton.interactable && FindStepButton(release, WaxOperationGuide.FinishPieceButtonLabel).interactable,
                    "368 剥離後の完成品確定ボタンが不正です。");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
            onJudgmentLine?.Invoke("PASS 368 工程パネルの排他表示・自動加熱・注ぐ操作・押印と剥離の結線・冷却待機・外す条件");
        }

        private static GameObject SyncStepPanel(WaxPlayCanvasUi ui, WaxPlayUiSnapshot snapshot, WaxWorkStep step)
        {
            snapshot.WorkStep = step;
            snapshot.ActiveState = WaxPlayCanvasUi.ResolveActivePanelState(step, false);
            ui.Sync(snapshot);
            GameObject panel = ui.GetStepPanel(snapshot.ActiveState);
            Require(panel.activeSelf && ui.ActiveStepPanelCount() == 1, $"368 {step} のパネルが単独で有効になっていません。");
            return panel;
        }

        private static Button FindStepButton(GameObject panel, string label)
        {
            foreach (Button button in panel.GetComponentsInChildren<Button>(true))
                if (button.GetComponentInChildren<Text>(true).text == label) return button;
            throw new InvalidOperationException($"368 {panel.name} に「{label}」がありません。");
        }

        private static string StepStatus(GameObject panel) => panel.transform.Find("Status").GetComponent<Text>().text;
    }
}
#endif
