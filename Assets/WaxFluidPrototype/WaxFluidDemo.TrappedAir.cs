using UnityEngine;

namespace Sealingwax.Prototype
{
    public sealed partial class WaxFluidDemo
    {
        private readonly PanelText<(float fill, float rawFill, float volume, Vector3 center)> airSummaryText = new();
        private readonly PanelText<(int section, float fill, float volume)>[] airSectionText =
            new PanelText<(int section, float fill, float volume)>[WaxTrappedAir.Sections];
        private readonly PanelText<(string open, string closed)> airComparisonText = new();
        private readonly PanelText<float> airPressureText = new();

#if UNITY_EDITOR
        private void StartTrappedAirTrial(bool closed)
        {
            if (SheetReturnBlocked || !CancelMouldCastIfActive()) return;
            ReturnUnmeltedBeads();
            beadMelting.Reset();
            meltingMode = false;
            lowAmount = false;
            freeParticleCount = null;
            particleCountNotice = null;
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
#endif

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
            if (meltingMode || paused || fluid.UsesPatternStamp) return;
            bool sampleDue = simulatedTime >= nextAirMeasurementTime;
            if (!fluid.ClosedGrooveEnds && !fluid.IsTrappedAirTrial && SystemInfo.supportsAsyncGPUReadback)
            {
                if (fluid.UpdateOpenAirMeasurement(stampHeight < RaisedStampHeight, sampleDue,
                    stampHeight, stampTiltDegrees * Mathf.Deg2Rad, stampOffset))
                    nextAirMeasurementTime = simulatedTime + AirMeasurementInterval;
                return;
            }
            if (sampleDue) MeasureTrappedAirNow();
        }

        private void MeasureTrappedAirNow()
        {
            fluid.MeasureTrappedAir(stampHeight < RaisedStampHeight, stampHeight,
                stampTiltDegrees * Mathf.Deg2Rad, stampOffset);
            if (pressed && fullPressAt >= 0f && !blockedBySolid) SaveCutMissingCells();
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
                + $"空気 {fluid.TrappedAir.AirVolume:F1}mm³／空気圧の強さ {fluid.TrappedAirPressureStrength:F2}／"
                + $"{fluid.Count * fluid.ParticleGrams:F3}g";
            if (fluid.ClosedGrooveEnds) lastClosedAirRecord = record;
            else lastOpenAirRecord = record;
            Debug.Log($"[06-1 比較試験・仮] {(fluid.ClosedGrooveEnds ? "閉塞" : "開放")}：{record}", this);
        }

#if UNITY_EDITOR
        private void DrawTrappedAirControls(GUIStyle wrappedLabelStyle)
        {
            DrawLabel("06-1 溝の空気（仮）");
            if (DrawButton(fluid.ClosedGrooveEnds ? "空気の逃げ道：閉塞（切替・リセット）" : "空気の逃げ道：開放（切替・リセット）") && !SheetReturnBlocked)
            {
                fluid.SetClosedGrooveEnds(!fluid.ClosedGrooveEnds);
                ResetTrial();
            }
            float strength = fluid.TrappedAirPressureStrength;
            float pressure = DrawTuningSlider(airPressureText.Get(strength,
                static v => $"閉塞時の空気圧の強さ {v:F2}"), strength, 0f, 1f);
            if (pressure != strength)
            {
                fluid.SetTrappedAirPressureStrength(pressure);
                ResetMeasurements();
            }
            GUILayout.BeginHorizontal();
            if (DrawButton("開放試験を再生（1.5g）")) StartTrappedAirTrial(false);
            if (DrawButton("閉塞試験を再生（1.5g）")) StartTrappedAirTrial(true);
            GUILayout.EndHorizontal();
            DrawLabel("比較ボタンは同じ配置・幅3mm・隙間2.3mm・水平・普通の速さで押します。", wrappedLabelStyle);
        }
#endif

        private void DrawTrappedAirStatus(GUIStyle wrappedLabelStyle, bool compact = false)
        {
            WaxTrappedAir air = fluid.TrappedAir;
            DrawLabel(fluid.ClosedGrooveEnds ? "空気の逃げ道：溝の両端を閉塞（06-1・仮）"
                : "空気の逃げ道：溝の両端を開放（06-1・仮）", compact ? null : statusStyle);
            if (!air.HasSample)
            {
                DrawLabel("ヘッドを下げると溝の充填と閉じ込め空気を計測します。", wrappedLabelStyle);
                return;
            }
            DrawLabel(airSummaryText.Get((air.FillFraction, air.RawFillFraction, air.AirVolume, air.AirLocalCenter),
                static v => $"溝の有効充填率 {v.fill:P1}／粒子だけの充填率 {v.rawFill:P1}\n"
                    + (v.volume > 0f
                        ? $"閉じ込め空気 {v.volume:F1}mm³／重心 横{v.center.x:F1}・長手{v.center.z:F1}・深さ{v.center.y:F1}mm"
                        : "閉じ込め空気 0.0mm³（外気への経路あり、または空気なし）")), wrappedLabelStyle);
            if (compact) return;
            DrawLabel("欠けの場所：長手方向の負側→正側。深さは溝の入口から天井へ。体積・充填率は仮。", wrappedLabelStyle);
            for (int section = 0; section < WaxTrappedAir.Sections; section++)
            {
                airSectionText[section] ??= new();
                DrawLabel(airSectionText[section].Get((section, air.SectionFill(section), air.SectionAir(section)), static v =>
                {
                    float start = -WaxFluidSimulation.StampRadius + 2f * WaxFluidSimulation.StampRadius * v.section / WaxTrappedAir.Sections;
                    float end = start + 2f * WaxFluidSimulation.StampRadius / WaxTrappedAir.Sections;
                    return $"区画{v.section + 1}（長手{start:F1}～{end:F1}mm）：{v.fill:P1}／空気 {v.volume:F1}mm³";
                }), index: section);
            }
            DrawLabel("閉塞して押している間は、採取済みの空気分布に沿って蝋が押し戻されます。有効充填率では空気区画を除きます。", wrappedLabelStyle);
            DrawLabel("閉鎖時の空気を半分に仮圧縮して保持。約0.2計算秒ごとの同期計測は負荷に含まれます。", wrappedLabelStyle);
            DrawLabel(airComparisonText.Get((lastOpenAirRecord, lastClosedAirRecord), static v =>
                $"直近の同量比較・開放：{v.open ?? "未実施"}\n閉塞：{v.closed ?? "未実施"}"), wrappedLabelStyle);
        }
    }
}
