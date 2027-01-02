#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxTutorialChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                var state = new WaxProductState();
                var transactions = new WaxProductTransactions(state, save);

                Require(!WaxTutorial.TryCompleteTutorial(state, transactions, 1) &&
                    !state.TutorialCompleted && !state.FirstGrantDone && state.UnlockedColourIds.Count == 0,
                    "235b 初期化前のチュートリアル完了を拒否できませんでした。");
                onJudgmentLine?.Invoke("PASS 235b 初期化前のチュートリアル完了を拒否");

                Require(WaxTutorial.TryInitializeNewGame(state, transactions, 1) &&
                    state.UnlockedColourIds.SetEquals(new[] { "red", "gold" }) &&
                    state.MoneyYen == 500 && !state.TutorialCompleted && !state.FirstGrantDone,
                    "235b 初期化後の色・所持金・フラグが一致しません。");
                onJudgmentLine?.Invoke("PASS 235b 赤・金のみ解放、所持金500円、チュートリアル未完了");

                Require(!WaxTutorial.TryInitializeNewGame(state, transactions, 2) && state.MoneyYen == 500,
                    "235b 別の取引IDで再初期化されました。");
                Require(!WaxTutorial.TryInitializeNewGame(state, transactions, 1) && state.MoneyYen == 500,
                    "235b 同じ取引IDの再送で再初期化されました。");
                onJudgmentLine?.Invoke("PASS 235b 再初期化と同じ取引IDの再送を拒否し、所持金を保持");

                var expectedColours = new[]
                {
                    "red", "gold", "white", "blue", "green", "black", "pink", "purple", "orange", "brown",
                    "yellow", "lightblue", "yellowgreen", "mint", "gray", "cream", "navy",
                };
                Require(WaxTutorial.TryCompleteTutorial(state, transactions, 2) &&
                    state.TutorialCompleted && state.FirstGrantDone && state.UnlockedColourIds.SetEquals(expectedColours),
                    "235b チュートリアル完了後のフラグ・解放色が一致しません。");
                onJudgmentLine?.Invoke("PASS 235b チュートリアル完了と初回付与を記録し、合計17色を解放");

                Require(!WaxTutorial.TryCompleteTutorial(state, transactions, 3),
                    "235b 2回目のチュートリアル完了を拒否できませんでした。");
                onJudgmentLine?.Invoke("PASS 235b 2回目のチュートリアル完了を拒否");

                var loaded = save.Load();
                Require(loaded.TutorialCompleted && loaded.FirstGrantDone &&
                    loaded.UnlockedColourIds.SetEquals(expectedColours),
                    "235b 保存・読込後のフラグ・解放色が一致しません。");
                onJudgmentLine?.Invoke("PASS 235b 保存・読込後も完了・初回付与のフラグと17色を保持");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
            yield break;
        }
    }
}
#endif
