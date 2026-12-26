#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxClockScreenChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("共通時計と画面遷移", 0f) == true) yield break;

            var state = new WaxProductState();
            Require(state.GameTimeSeconds == 0 && WaxGameClock.DayIndex(state) == 1 &&
                state.CurrentScreen == WaxScreenId.Workshop && state.ClockRunning,
                "247a 時計または画面の初期状態が不一致です。");
            Require(WaxGameClock.Advance(state, 599) && state.GameTimeSeconds == 599 &&
                WaxGameClock.DayIndex(state) == 1, "247a 599秒時点で1日目ではありません。");
            Require(WaxGameClock.Advance(state, 1) && state.GameTimeSeconds == 600 &&
                WaxGameClock.DayIndex(state) == 2, "247a 600秒時点で2日目ではありません。");
            onJudgmentLine?.Invoke("PASS 247a 初期状態と日付の切り替え");

            WaxGameClock.SetRunning(state, false);
            Require(!WaxGameClock.Advance(state, 600) && state.GameTimeSeconds == 600,
                "247a 停止中の進行を拒否できませんでした。");
            WaxGameClock.SetRunning(state, true);
            Require(WaxGameClock.Advance(state, 1) && state.GameTimeSeconds == 601,
                "247a 再開後に時計が進みませんでした。");
            Require(!WaxGameClock.Advance(state, 0) && state.GameTimeSeconds == 601,
                "247a 0秒の進行を拒否できませんでした。");
            Require(!WaxGameClock.Advance(state, -5) && state.GameTimeSeconds == 601,
                "247a 負の秒数の進行を拒否できませんでした。");
            onJudgmentLine?.Invoke("PASS 247a 停止・再開と0秒以下の進行の拒否");

            Require(WaxScreenFlow.TryGoTo(state, WaxScreenId.Shop) && state.CurrentScreen == WaxScreenId.Shop,
                "247a 工房から店へ移動できませんでした。");
            Require(!WaxScreenFlow.TryGoTo(state, WaxScreenId.Shop) && state.CurrentScreen == WaxScreenId.Shop,
                "247a 同じ画面への移動を拒否できませんでした。");
            Require(WaxScreenFlow.TryGoTo(state, WaxScreenId.Blending) &&
                state.CurrentScreen == WaxScreenId.Blending, "247a 店から調合へ移動できませんでした。");
            onJudgmentLine?.Invoke("PASS 247a 画面遷移と同じ画面への移動の拒否");

            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                WaxGameClock.SetRunning(state, false);
                save.Save(state);
                var loaded = save.Load();
                Require(loaded.GameTimeSeconds == 601 && !loaded.ClockRunning &&
                    loaded.CurrentScreen == WaxScreenId.Blending,
                    "247a 読込後の時刻、運行状態または現在の画面が不一致です。");
                onJudgmentLine?.Invoke("PASS 247a 時刻・運行状態・現在の画面の保存と読込");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }
    }
}
#endif
