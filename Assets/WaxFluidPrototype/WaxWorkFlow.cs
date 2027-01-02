using System;

namespace Sealingwax.Prototype
{
    internal enum WaxWorkStep
    {
        LoadBeads,
        Melt,
        Pour,
        Press,
        Cool,
        Release,
    }

    internal readonly struct WaxWorkFlowSnapshot
    {
        internal readonly int SpoonBeadCount;
        internal readonly bool AllSpoonWaxMelted;
        internal readonly bool HasPouredPool;
        internal readonly bool PressExecuted;
        internal readonly bool CanReleaseHead;
        internal readonly bool PieceFinished;

        internal WaxWorkFlowSnapshot(
            int spoonBeadCount,
            bool allSpoonWaxMelted,
            bool hasPouredPool,
            bool pressExecuted,
            bool canReleaseHead,
            bool pieceFinished)
        {
            SpoonBeadCount = spoonBeadCount > 0 ? spoonBeadCount : 0;
            AllSpoonWaxMelted = allSpoonWaxMelted;
            HasPouredPool = hasPouredPool;
            PressExecuted = pressExecuted;
            CanReleaseHead = canReleaseHead;
            PieceFinished = pieceFinished;
        }
    }

    // 自由プレイを妨げず、6ステップの進み具合だけを観測・誘導するステートマシン。
    internal sealed class WaxWorkFlow
    {
        internal const int StepCount = 6;

        internal WaxWorkStep CurrentStep { get; private set; } = WaxWorkStep.LoadBeads;
        internal string CurrentLabel => Label(CurrentStep);
        internal string CurrentHint => Hint(CurrentStep);

        internal static string Label(WaxWorkStep step) => step switch
        {
            WaxWorkStep.LoadBeads => "入れる",
            WaxWorkStep.Melt => "溶かす",
            WaxWorkStep.Pour => "注ぐ",
            WaxWorkStep.Press => "押す",
            WaxWorkStep.Cool => "冷やす",
            WaxWorkStep.Release => "外す",
            _ => throw new ArgumentOutOfRangeException(nameof(step), step, "未知の作業ステップです。"),
        };

        internal static string Hint(WaxWorkStep step) => step switch
        {
            WaxWorkStep.LoadBeads => "スプーンにワックスを入れる",
            WaxWorkStep.Melt => "炉で温めて全部溶かす",
            WaxWorkStep.Pour => "作業場所へ移ってスプーンを傾けて注ぐ",
            WaxWorkStep.Press => "押印試験でヘッドを下ろして押す",
            WaxWorkStep.Cool => "ヘッドを下げたまま外せるまで冷やす",
            WaxWorkStep.Release => "ヘッドを上げて完成品として確定する",
            _ => throw new ArgumentOutOfRangeException(nameof(step), step, "未知の作業ステップです。"),
        };

        internal bool IsCompleted(WaxWorkStep step) => step < CurrentStep;

        internal void Reset() => CurrentStep = WaxWorkStep.LoadBeads;

        internal bool ProceedToPour()
        {
            if (CurrentStep != WaxWorkStep.Melt) return false;
            CurrentStep = WaxWorkStep.Pour;
            return true;
        }

        internal WaxWorkStep Observe(WaxWorkFlowSnapshot snapshot, bool holdMeltStep = false)
        {
            // 完成品確定は常に次の1枚（入れる）へ戻す。
            if (snapshot.PieceFinished)
            {
                CurrentStep = WaxWorkStep.LoadBeads;
                return CurrentStep;
            }

            // 自由プレイで途中を飛び越えても実態に追いつく（無理に巻き戻さない）。
            // 押す前の冷却（CanReleaseHead のみ true）では冷やす／外すへ誤遷移させない。
            if (CurrentStep < WaxWorkStep.Cool && snapshot.PressExecuted)
                CurrentStep = WaxWorkStep.Cool;
            else if (CurrentStep < WaxWorkStep.Press && snapshot.HasPouredPool)
                CurrentStep = WaxWorkStep.Press;

            while (true)
            {
                WaxWorkStep next = CurrentStep switch
                {
                    WaxWorkStep.LoadBeads => snapshot.SpoonBeadCount > 0 ? WaxWorkStep.Melt : CurrentStep,
                    WaxWorkStep.Melt => !holdMeltStep && snapshot.AllSpoonWaxMelted ? WaxWorkStep.Pour : CurrentStep,
                    WaxWorkStep.Pour => snapshot.HasPouredPool ? WaxWorkStep.Press : CurrentStep,
                    WaxWorkStep.Press => snapshot.PressExecuted ? WaxWorkStep.Cool : CurrentStep,
                    WaxWorkStep.Cool => snapshot.CanReleaseHead ? WaxWorkStep.Release : CurrentStep,
                    _ => CurrentStep,
                };
                if (next == CurrentStep) break;
                CurrentStep = next;
            }

            return CurrentStep;
        }
    }
}
