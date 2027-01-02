using System;

namespace Sealingwax.Prototype
{
    internal enum WaxAtelierGuideState
    {
        LoadBeads = 0,
        Melt = 1,
        Pour = 2,
        Press = 3,
        Cool = 4,
        Release = 5,
        Blending = 6,
    }

    internal readonly struct WaxAtelierGuideEntry
    {
        internal readonly WaxAtelierGuideState State;
        internal readonly string StateLabel;
        internal readonly string ActionSummary;
        internal readonly string OperationText;
        internal readonly string PrimaryButtonLabel;

        internal string NextActionLine => $"次の操作：{ActionSummary}（{OperationText}）";

        internal WaxAtelierGuideEntry(
            WaxAtelierGuideState state,
            string stateLabel,
            string actionSummary,
            string operationText,
            string primaryButtonLabel)
        {
            State = state;
            StateLabel = stateLabel;
            ActionSummary = actionSummary;
            OperationText = operationText;
            PrimaryButtonLabel = primaryButtonLabel;
        }
    }

    // 項目342：アトリエ（6工程＋調合）およびショップの操作ガイド文言・実在UIボタン表記の集約。
    internal static class WaxOperationGuide
    {
        internal const int AtelierStateCount = 7;

        // 実在 UI ボタンの表示名（各描画コードからこの定数を参照し、表記ずれを防ぐ）。
        internal const string LoadSingleBeadButtonLabel = "1粒入れる";
        internal const string StartHeatingButtonLabel = "加熱する";
        internal const string MoveToFurnaceButtonLabel = "炉へ移動";
        internal const string ProceedToPourButtonLabel = "注ぐへ進む";
        internal const string MoveToWorkButtonLabel = "作業場所へ移動";
        internal const string TiltIncreaseButtonLabel = "E 傾き＋（長押し）";
        internal const string PlaceFrameButtonLabel = "フレームを置く";
        internal const string RemoveFrameButtonLabel = "フレームを外す";
        internal const string PressTrialButtonLabel = "押印試験";
        internal const string HeadPressButtonLabel = "Space ヘッドを押す";
        internal const string CoolKeepPressedButtonLabel = "下げたまま冷やす";
        internal const string HeadRaiseButtonLabel = "Space ヘッドを上げる";
        internal const string FinishPieceButtonLabel = "完成品として確定";
        internal const string ExecuteBlendButtonLabel = "選択した材料で調合を実行";
        internal const string UndoLastBlendButtonLabel = "1つ戻す";
        internal const string ClearBlendButtonLabel = "全部戻す";
        internal const string ShopCartButtonPrefix = "カート";
        internal const string ShopCheckoutButtonLabel = "会計する";
        internal const string ShopBuybackButtonLabel = "買い取り";
        internal const string ShopWaxOrderButtonLabel = "ワックス注文";
        internal const string ShopForgeButtonLabel = "鍛冶屋";
        internal const string ShopReturnToWorkshopButtonLabel = "工房に戻る";

        internal static readonly WaxAtelierGuideEntry[] AtelierEntries =
        {
            new(
                WaxAtelierGuideState.LoadBeads,
                WaxWorkFlow.Label(WaxWorkStep.LoadBeads),
                "スプーンにワックスを入れる",
                $"［{LoadSingleBeadButtonLabel}］を押す",
                LoadSingleBeadButtonLabel),
            new(
                WaxAtelierGuideState.Melt,
                WaxWorkFlow.Label(WaxWorkStep.Melt),
                "炉でワックスを溶かす",
                $"［{MoveToFurnaceButtonLabel}］を押す（炉の上で自動加熱）",
                MoveToFurnaceButtonLabel),
            new(
                WaxAtelierGuideState.Pour,
                WaxWorkFlow.Label(WaxWorkStep.Pour),
                "作業場所へ移ってスプーンを傾けて注ぐ",
                $"［{MoveToWorkButtonLabel}］→［{TiltIncreaseButtonLabel}］を押す",
                MoveToWorkButtonLabel),
            new(
                WaxAtelierGuideState.Press,
                WaxWorkFlow.Label(WaxWorkStep.Press),
                "押印してヘッドを下ろす",
                $"［{PressTrialButtonLabel}］→［{HeadPressButtonLabel}］を押す",
                HeadPressButtonLabel),
            new(
                WaxAtelierGuideState.Cool,
                WaxWorkFlow.Label(WaxWorkStep.Cool),
                "ヘッドを下げたまま外せるまで冷やす",
                $"「外す」に進んだら［{HeadRaiseButtonLabel}］を押す",
                HeadRaiseButtonLabel),
            new(
                WaxAtelierGuideState.Release,
                WaxWorkFlow.Label(WaxWorkStep.Release),
                "ヘッドを上げて完成品として確定する",
                $"［{HeadRaiseButtonLabel}］→［{FinishPieceButtonLabel}］を押す",
                HeadRaiseButtonLabel),
            new(
                WaxAtelierGuideState.Blending,
                "調合",
                "材料ロットを選んでください",
                $"選んだら［{ExecuteBlendButtonLabel}］を押す",
                ExecuteBlendButtonLabel),
        };

        internal static WaxAtelierGuideState ResolveAtelierState(WaxWorkStep step, bool isBlendingActive)
        {
            if (isBlendingActive) return WaxAtelierGuideState.Blending;
            return step switch
            {
                WaxWorkStep.LoadBeads => WaxAtelierGuideState.LoadBeads,
                WaxWorkStep.Melt => WaxAtelierGuideState.Melt,
                WaxWorkStep.Pour => WaxAtelierGuideState.Pour,
                WaxWorkStep.Press => WaxAtelierGuideState.Press,
                WaxWorkStep.Cool => WaxAtelierGuideState.Cool,
                WaxWorkStep.Release => WaxAtelierGuideState.Release,
                _ => throw new ArgumentOutOfRangeException(nameof(step), step, "未知の作業ステップです。"),
            };
        }

        internal static WaxAtelierGuideEntry GetAtelierGuide(WaxAtelierGuideState state)
        {
            for (int i = 0; i < AtelierEntries.Length; i++)
            {
                if (AtelierEntries[i].State == state) return AtelierEntries[i];
            }
            throw new ArgumentOutOfRangeException(nameof(state), state, "未知の操作ガイド状態です。");
        }

        internal static WaxAtelierGuideEntry GetAtelierGuide(WaxWorkStep step)
            => GetAtelierGuide(ResolveAtelierState(step, isBlendingActive: false));

        internal static string FormatAtelierNextAction(WaxAtelierGuideState state)
            => GetAtelierGuide(state).NextActionLine;

        internal static string FormatBlendingNextAction(bool hasAvailableLots, int selectedLotCount, bool canExecuteBlend)
        {
            if (!hasAvailableLots)
                return "次の操作：調合できる材料ロットがありません（ショップでワックスを購入してください）";
            if (selectedLotCount <= 0)
                return FormatAtelierNextAction(WaxAtelierGuideState.Blending);
            if (canExecuteBlend)
                return $"次の操作：結果を確認して確定できます（［{ExecuteBlendButtonLabel}］を押す／［{UndoLastBlendButtonLabel}］［{ClearBlendButtonLabel}］で取り消し）";
            return "次の操作：選択中の材料の残量と仕上がり形状を確認してください";
        }

        internal static string FormatAtelierNextAction(WaxWorkStep step)
            => GetAtelierGuide(step).NextActionLine;

        internal static string FormatAtelierNextAction(WaxWorkStep step, bool framePlaced)
        {
            string line = FormatAtelierNextAction(step);
            if (step == WaxWorkStep.Pour && !framePlaced)
                return $"{line}\n枠を使う場合は注ぐ前に［{PlaceFrameButtonLabel}］を押す";
            if (step == WaxWorkStep.Release && framePlaced)
                return $"次の操作：ヘッドを上げて枠を外す（［{HeadRaiseButtonLabel}］→［{RemoveFrameButtonLabel}］→［{FinishPieceButtonLabel}］を押す）";
            return line;
        }

        // 実プレイでは、工程内で操作が済んだら次に使える操作を案内する。
        internal static string FormatPlayNextAction(WaxPlayUiSnapshot snapshot)
        {
            switch (snapshot.WorkStep)
            {
                case WaxWorkStep.Melt:
                    if (snapshot.IsSpoonMoving) return "次の操作：スプーンの移動を待つ";
                    if (snapshot.AllSpoonWaxMelted || snapshot.IsSpoonOverFurnace)
                    {
                        string action = snapshot.IsSpatulaInserted ? "ドラッグで混ぜる" : "右のヘラをクリックして混ぜる";
                        return $"次の操作：{action}か［{ProceedToPourButtonLabel}］を押す";
                    }
                    if (snapshot.SpoonTiltDegrees > 0f) return "次の操作：スプーンを水平に戻してから炉へ移動する";
                    break;
                case WaxWorkStep.Pour:
                    if (snapshot.IsSpoonMoving) return "次の操作：スプーンの移動を待つ";
                    if (snapshot.IsAtMaxTilt) return "次の操作：Q で傾きを戻すか、Z で水平に戻す";
                    if (snapshot.CanTiltSpoon && snapshot.LoadedBeadCount > 0)
                    {
                        string line = $"次の操作：［{TiltIncreaseButtonLabel}］で注ぐ";
                        return snapshot.FramePlaced ? line : $"{line}\n枠を使う場合は注ぐ前に［{PlaceFrameButtonLabel}］を押す";
                    }
                    break;
                case WaxWorkStep.Press:
                    if (snapshot.IsPressed) return "次の操作：押印が終わるまで待つ";
                    if (snapshot.CanStartPress && !snapshot.IsMeltingMode)
                        return $"次の操作：［{HeadPressButtonLabel}］を押す";
                    if (snapshot.CanStartPress && snapshot.IsMeltingMode)
                        return $"次の操作：［{HeadPressButtonLabel}］を押すか、［{PressTrialButtonLabel}］で押し深さを選ぶ";
                    break;
                case WaxWorkStep.Cool:
                    if (snapshot.CanReleaseHead) return "次の操作：「外す」へ進む";
                    break;
                case WaxWorkStep.Release:
                    if (snapshot.IsPressed && (!snapshot.CanReleaseHead || !snapshot.CanRaiseHead))
                        return "次の操作：ヘッドを外せるまで待つ";
                    if (snapshot.IsReleasing) return "次の操作：ヘッドが上がるまで待つ";
                    if (!snapshot.IsPressed && snapshot.FramePlaced && snapshot.CanToggleFrame)
                        return $"次の操作：［{RemoveFrameButtonLabel}］を押す";
                    if (!snapshot.IsPressed && snapshot.CanFinishPiece)
                        return $"次の操作：［{FinishPieceButtonLabel}］を押す";
                    if (snapshot.HasReleasedImprint) return "次の操作：完成品を確定できる状態か確認する";
                    break;
            }
            return FormatAtelierNextAction(snapshot.WorkStep, snapshot.FramePlaced);
        }

        // ショップ操作ヒント。
        internal const string ShopReticleInspectActionText = "左クリックで詳しく見る";
        internal const string ShopPersistentHint = "WASD：移動｜Shift：ダッシュ｜左クリック：詳しく見る｜上部［カート］：カート";
        internal const string ShopCheckoutCounterHint = "会計はこちら（上部の［カート］から［会計する］／［買い取り］／［ワックス注文］を押す）";
        internal const string ShopForgeCounterHint = "鍛冶はこちら（上部の［鍛冶屋］を押す）";

        internal static string FormatShopReticleHint(string displayName, string priceLabel)
            => $"{displayName}　{priceLabel}\n{ShopReticleInspectActionText}";

        internal static string ResolveShopCounterHint(bool nearCheckout, bool nearForge)
        {
            if (nearCheckout) return ShopCheckoutCounterHint;
            if (nearForge) return ShopForgeCounterHint;
            return string.Empty;
        }
    }
}
