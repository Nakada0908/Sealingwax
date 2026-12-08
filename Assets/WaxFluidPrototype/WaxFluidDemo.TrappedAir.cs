using UnityEngine;

namespace Sealingwax.Prototype
{
    public sealed partial class WaxFluidDemo
    {
        private void StartTrappedAirTrial(bool closed)
        {
            meltingMode = false;
            lowAmount = false;
            stampTiltDegrees = 0f;
            stampOffset = 0f;
            grooveWidthIndex = gapIndex = 0;
            pressSpeedIndex = 1;
            fluid.SetWaxKind(WaxKind.Runny);
            fluid.SetBaseKind(WaxBaseKind.Marble);
            fluid.ResetTrappedAirTrial(closed);
            UpdateGrooveGuide();
            ResetTrial();
            TogglePress();
        }

        private void ResetTrappedAirMeasurements()
        {
            nextAirMeasurementTime = 0f;
            if (!meltingMode && fluid.IsTrappedAirTrial)
            {
                // 入口が蝋で塞がり、天井付近には空気がある瞬間を両試験で同じように採取する。
                stampHeight = AirTrialStartHeight;
                paused = true;
                MeasureTrappedAirNow();
                SaveCutMissingCells();
            }
        }

        private void UpdateTrappedAirMeasurements()
        {
            if (meltingMode || paused || simulatedTime < nextAirMeasurementTime) return;
            MeasureTrappedAirNow();
        }

        private void MeasureTrappedAirNow()
        {
            fluid.MeasureTrappedAir(stampHeight < RaisedStampHeight, stampHeight,
                stampTiltDegrees * Mathf.Deg2Rad, stampOffset);
            if (pressed) SaveCutMissingCells();
            nextAirMeasurementTime = simulatedTime + AirMeasurementInterval;
        }

        private void SaveCutMissingCells()
        {
            // ヘッドを上げた後も、押印中に計測した欠けの位置を切り出しに使う。
            cutMissingCells = fluid.CaptureCutMissingCells(stampHeight, stampTiltDegrees * Mathf.Deg2Rad, stampOffset);
        }

        private void RecordTrappedAirTrial()
        {
            // 比較ボタンの標準設定から変えた試験は、同一条件の履歴に混ぜない。
            if (!fluid.IsTrappedAirTrial || grooveWidthIndex != 0 || gapIndex != 0 || stampTiltDegrees != 0f
                || stampOffset != 0f || pressSpeedIndex != 1 || fluid.Kind != WaxKind.Runny
                || fluid.BaseKind != WaxBaseKind.Marble || fluid.ReheatSide != 0) return;
            string record = $"有効 {fluid.TrappedAir.FillFraction:P1}／粒子のみ {fluid.TrappedAir.RawFillFraction:P1}／"
                + $"空気 {fluid.TrappedAir.AirVolume:F1}mm³／{fluid.Count * WaxBeadMelting.GramsPerParticle:F3}g";
            if (fluid.ClosedGrooveEnds) lastClosedAirRecord = record;
            else lastOpenAirRecord = record;
            Debug.Log($"[06-1 比較試験・仮] {(fluid.ClosedGrooveEnds ? "閉塞" : "開放")}：{record}\n"
                + "同じ1.5gの制御配置。空気の欠けは計測表示に反映し、粒子の位置・量・色は変更しません。", this);
        }

        private void DrawTrappedAirControls(GUIStyle wrappedLabelStyle)
        {
            GUILayout.Label("06-1 溝の空気（仮・計測表示方式）");
            if (GUILayout.Button(fluid.ClosedGrooveEnds ? "空気の逃げ道：閉塞（切替・リセット）" : "空気の逃げ道：開放（切替・リセット）"))
            {
                fluid.SetClosedGrooveEnds(!fluid.ClosedGrooveEnds);
                ResetTrial();
            }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("開放試験を再生（1.5g）")) StartTrappedAirTrial(false);
            if (GUILayout.Button("閉塞試験を再生（1.5g）")) StartTrappedAirTrial(true);
            GUILayout.EndHorizontal();
            GUILayout.Label("比較ボタンは同じ配置・幅3mm・隙間2.3mm・水平・普通の速さで押します。", wrappedLabelStyle);
        }

        private void DrawTrappedAirStatus(GUIStyle wrappedLabelStyle, bool compact = false)
        {
            WaxTrappedAir air = fluid.TrappedAir;
            GUILayout.Label($"06-1 空気の逃げ道：{(fluid.ClosedGrooveEnds ? "両端を閉塞" : "両端を開放")}（仮）");
            if (!air.HasSample)
            {
                GUILayout.Label("ヘッドを下げると溝の充填と閉じ込め空気を計測します。", wrappedLabelStyle);
                return;
            }
            GUILayout.Label($"溝の有効充填率 {air.FillFraction:P1}／粒子だけの充填率 {air.RawFillFraction:P1}", wrappedLabelStyle);
            Vector3 center = air.AirLocalCenter;
            GUILayout.Label(air.AirVolume > 0f
                ? $"閉じ込め空気 {air.AirVolume:F1}mm³／重心 横{center.x:F1}・長手{center.z:F1}・深さ{center.y:F1}mm"
                : "閉じ込め空気 0.0mm³（外気への経路あり、または空気なし）", wrappedLabelStyle);
            if (compact) return;
            GUILayout.Label("欠けの場所：長手方向の負側→正側。深さは溝の入口から天井へ。体積・充填率は仮。", wrappedLabelStyle);
            for (int section = 0; section < WaxTrappedAir.Sections; section++)
            {
                float start = -WaxFluidSimulation.StampRadius + 2f * WaxFluidSimulation.StampRadius * section / WaxTrappedAir.Sections;
                float end = start + 2f * WaxFluidSimulation.StampRadius / WaxTrappedAir.Sections;
                GUILayout.Label($"区画{section + 1}（長手{start:F1}～{end:F1}mm）：{air.SectionFill(section):P1}／空気 {air.SectionAir(section):F1}mm³");
            }
            GUILayout.Label("両端のふたは計測モデル内の境界。空気区画を有効充填から除外し、粒子と表面形状は変更しません。", wrappedLabelStyle);
            GUILayout.Label("閉鎖時の空気を半分に仮圧縮して保持。約0.2計算秒ごとの同期計測は負荷に含まれます。", wrappedLabelStyle);
            GUILayout.Label($"直近の同量比較・開放：{lastOpenAirRecord ?? "未実施"}\n閉塞：{lastClosedAirRecord ?? "未実施"}", wrappedLabelStyle);
        }
    }
}
