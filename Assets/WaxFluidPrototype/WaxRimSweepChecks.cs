#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;
using Debug = UnityEngine.Debug;

namespace Sealingwax.Prototype
{
    // 項目148：B-5 スイープ基盤（計測のみ・ソルバ既定値変更なし）。
    // B-5 条件3（5粒・待ち0秒、Fine 0.50mm、Tenacious、押印1.8mm）を基準に、
    // 項目149〜153で扱う各つまみを1軸ずつ振る（OFAT）スイープを基準＋軸1〜軸6のメニューへ分割し、
    // 各メニューを Tick 駆動で実行して [B-5S 計測]（ケースごと1行）と [B-5S まとめ]（軸タグ付き）を出力する。
    // 一時上書きしたパラメータはケース完了・中断・例外のいずれでも必ず現行値へ復元する。
    public static class WaxRimSweepChecks
    {
        private const string MenuBaseline = "シーリングワックス/検証/過去の検証/148スイープ/スイープ：基準（148）";
        private const string MenuAxis1 = "シーリングワックス/検証/過去の検証/148スイープ/スイープ：軸1 粘度補正倍率（148）";
        private const string MenuAxis2 = "シーリングワックス/検証/過去の検証/148スイープ/スイープ：軸2 粘度補正下限（148）";
        private const string MenuAxis3 = "シーリングワックス/検証/過去の検証/148スイープ/スイープ：軸3 濡れ広がり（148）";
        private const string MenuAxis4 = "シーリングワックス/検証/過去の検証/148スイープ/スイープ：軸4 スプーン減衰（148）";
        private const string MenuAxis5 = "シーリングワックス/検証/過去の検証/148スイープ/スイープ：軸5 注ぎ走査（148）";
        private const string MenuAxis6 = "シーリングワックス/検証/過去の検証/148スイープ/スイープ：軸6 押印ブースト（148）";
        private const string MenuAxis7a = "シーリングワックス/検証/過去の検証/148スイープ/スイープ：軸7a 濡れ押印窓のみ（148）";
        private const string MenuAxis7b = "シーリングワックス/検証/過去の検証/148スイープ/スイープ：軸7b 濡れ押印前のみ（148）";
        private const string Tag = "B-5S";
        private const float PhaseWettingSpread = 0.18f;
        private const int Axis7Repeats = 3;

        // 基準再現チェック用の B-5 条件3 既測値（動作改善設計-2026-12-20.md §1）
        private const double RefFinalRimBandRmsMm = 0.339;
        private const double RefOuterProfileHeightMm = 1.351;
        private const double RefGrainHfRmsMm = 0.159;
        private const int OuterProfileBandIndex = 4; // "11.5-12.5"

        private static IEnumerator<object> activeRun;

        private readonly struct SweepCase
        {
            public readonly string Axis;
            public readonly string LevelLabel;
            public readonly Action<WaxFluidSimulation> ApplyOverride;
            public readonly Func<float, Vector2> PourOffsetForElapsed;
            public readonly bool IsBaseline;
            public readonly Action<WaxFluidSimulation, bool, float> OnBeforePressStep;
            public readonly Action<WaxFluidSimulation, float> OnAfterPress;

            public SweepCase(
                string axis,
                string levelLabel,
                Action<WaxFluidSimulation> applyOverride = null,
                Func<float, Vector2> pourOffsetForElapsed = null,
                bool isBaseline = false,
                Action<WaxFluidSimulation, bool, float> onBeforePressStep = null,
                Action<WaxFluidSimulation, float> onAfterPress = null)
            {
                Axis = axis;
                LevelLabel = levelLabel;
                ApplyOverride = applyOverride;
                PourOffsetForElapsed = pourOffsetForElapsed;
                IsBaseline = isBaseline;
                OnBeforePressStep = onBeforePressStep;
                OnAfterPress = onAfterPress;
            }
        }

        private readonly struct SweepRow
        {
            public readonly SweepCase Case;
            public readonly WaxRimConditionChecks.ConditionResult Result;

            public SweepRow(SweepCase sweepCase, WaxRimConditionChecks.ConditionResult result)
            {
                Case = sweepCase;
                Result = result;
            }
        }

        private static SweepCase[] BuildBaselineCases()
        {
            bool defaultScanEnabled = WaxFluidSimulation.DefaultPourScanEnabled;
            bool defaultBoostEnabled = WaxFluidSimulation.DefaultPressWindowBoostEnabled;
            string baselineLabel = "現行("
                + "1.00x/"
                + WaxFluidSimulation.DefaultViscosityCorrectionFloor.ToString("F2", CultureInfo.InvariantCulture) + "/"
                + WaxFluidSimulation.DefaultWettingSpread.ToString("F2", CultureInfo.InvariantCulture) + "/"
                + "0.45/" + (defaultScanEnabled ? "ON" : "OFF") + "/" + (defaultBoostEnabled ? "ON" : "OFF") + ")";

            // 全軸の現行水準を共有する基準ケース（B-5 条件3 の再現確認を兼ねる）
            return new[]
            {
                new SweepCase("基準", baselineLabel, isBaseline: true),
            };
        }

        private static SweepCase[] BuildAxis1Cases()
        {
            float baseViscRef = WaxFluidSimulation.DefaultViscosityCorrectionReference;
            float ref088 = baseViscRef * 0.88f;
            float ref150 = baseViscRef * 1.50f;

            // 軸1: 粘度補正スケール（μ_ref 倍率）— 現行 1.00x は基準メニューに含む
            return new[]
            {
                new SweepCase("μ_ref倍率",
                    "0.88x(" + ref088.ToString("F3", CultureInfo.InvariantCulture) + ")",
                    fluid => fluid.SetViscosityCorrectionReference(ref088)),
                new SweepCase("μ_ref倍率",
                    "1.50x(" + ref150.ToString("F3", CultureInfo.InvariantCulture) + ")",
                    fluid => fluid.SetViscosityCorrectionReference(ref150)),
            };
        }

        private static SweepCase[] BuildAxis2Cases()
        {
            // 軸2: 粘度補正の下限 — 現行 0.25 は基準メニューに含む
            return new[]
            {
                new SweepCase("粘度補正下限", "0.50",
                    fluid => fluid.SetViscosityCorrectionFloor(0.50f)),
                new SweepCase("粘度補正下限", "0.75",
                    fluid => fluid.SetViscosityCorrectionFloor(0.75f)),
            };
        }

        private static SweepCase[] BuildAxis3Cases()
        {
            // 軸3: 濡れ広がり _WettingSpread — 現行 0.06 は基準メニューに含む
            return new[]
            {
                new SweepCase("濡れ広がり", "0.12",
                    fluid => fluid.SetWettingSpread(0.12f)),
                new SweepCase("濡れ広がり", "0.18",
                    fluid => fluid.SetWettingSpread(0.18f)),
            };
        }

        private static SweepCase[] BuildAxis4Cases()
        {
            // 軸4: SpoonCorrectionDamping — 現行 0.45 は基準メニューに含む
            return new[]
            {
                new SweepCase("Spoon減衰", "0.375",
                    fluid => fluid.SetSpoonCorrectionDamping(0.375f)),
                new SweepCase("Spoon減衰", "0.30",
                    fluid => fluid.SetSpoonCorrectionDamping(0.30f)),
            };
        }

        private static SweepCase[] BuildAxis5Cases()
        {
            bool defaultScanEnabled = WaxFluidSimulation.DefaultPourScanEnabled;

            // 軸5: 注ぎ位置分散 — 基準ケースの既定水準に対する対照水準（既定 ON 時は固定 OFF、既定 OFF 時は円走査 ON）
            return new[]
            {
                defaultScanEnabled
                    ? new SweepCase("注ぎ位置分散", "OFF(固定)",
                        pourOffsetForElapsed: static _ => Vector2.zero)
                    : new SweepCase("注ぎ位置分散", "ON(円走査r=" + WaxFluidSimulation.PourScanRadiusMm.ToString("F1", CultureInfo.InvariantCulture) + "mm)",
                        pourOffsetForElapsed: static elapsed => WaxFluidSimulation.ComputePourScanOffset(Mathf.Min(75f, 80f * elapsed), elapsed, enabled: true)),
            };
        }

        private static SweepCase[] BuildAxis6Cases()
        {
            bool defaultBoostEnabled = WaxFluidSimulation.DefaultPressWindowBoostEnabled;

            // 軸6: 押印ウィンドウ限定ブースト（項目150）— 基準ケースの既定水準に対する対照水準
            return new[]
            {
                defaultBoostEnabled
                    ? new SweepCase("押印ブースト",
                        "OFF(通常" + WaxFluidSimulation.Iterations.ToString(CultureInfo.InvariantCulture) + "回/"
                            + WaxFluidSimulation.DefaultViscosityCorrectionFloor.ToString("F2", CultureInfo.InvariantCulture) + ")",
                        fluid => fluid.SetPressWindowBoostEnabled(false))
                    : new SweepCase("押印ブースト",
                        "ON(" + WaxFluidSimulation.PressWindowBoostIterations.ToString(CultureInfo.InvariantCulture) + "回/"
                            + WaxFluidSimulation.PressWindowViscosityCorrectionFloor.ToString("F2", CultureInfo.InvariantCulture) + ")",
                        fluid => fluid.SetPressWindowBoostEnabled(true)),
            };
        }

        private static SweepCase[] BuildAxis7aCases()
        {
            string baseLabel = WaxFluidSimulation.DefaultWettingSpread.ToString("F2", CultureInfo.InvariantCulture);
            string highLabel = PhaseWettingSpread.ToString("F2", CultureInfo.InvariantCulture);
            var cases = new SweepCase[Axis7Repeats];
            for (int i = 0; i < Axis7Repeats; i++)
            {
                cases[i] = new SweepCase(
                    "濡れ押印窓のみ",
                    $"{baseLabel}→窓{highLabel}→{baseLabel} (#{(i + 1).ToString(CultureInfo.InvariantCulture)}/{Axis7Repeats.ToString(CultureInfo.InvariantCulture)})",
                    onBeforePressStep: static (fluid, inPressWindow, baseWetting) =>
                    {
                        float target = inPressWindow ? PhaseWettingSpread : baseWetting;
                        if (fluid.WettingSpread != target) fluid.SetWettingSpread(target);
                    },
                    onAfterPress: static (fluid, baseWetting) =>
                    {
                        if (fluid.WettingSpread != baseWetting) fluid.SetWettingSpread(baseWetting);
                    });
            }
            return cases;
        }

        private static SweepCase[] BuildAxis7bCases()
        {
            string baseLabel = WaxFluidSimulation.DefaultWettingSpread.ToString("F2", CultureInfo.InvariantCulture);
            string highLabel = PhaseWettingSpread.ToString("F2", CultureInfo.InvariantCulture);
            var cases = new SweepCase[Axis7Repeats];
            for (int i = 0; i < Axis7Repeats; i++)
            {
                cases[i] = new SweepCase(
                    "濡れ押印前のみ",
                    $"{highLabel}→窓{baseLabel} (#{(i + 1).ToString(CultureInfo.InvariantCulture)}/{Axis7Repeats.ToString(CultureInfo.InvariantCulture)})",
                    applyOverride: static fluid => fluid.SetWettingSpread(PhaseWettingSpread),
                    onBeforePressStep: static (fluid, inPressWindow, baseWetting) =>
                    {
                        if (inPressWindow && fluid.WettingSpread != baseWetting)
                            fluid.SetWettingSpread(baseWetting);
                    },
                    onAfterPress: static (fluid, baseWetting) =>
                    {
                        if (fluid.WettingSpread != baseWetting) fluid.SetWettingSpread(baseWetting);
                    });
            }
            return cases;
        }

        internal static bool IsRunning => activeRun != null;

        private static bool CanRun() =>
            activeRun == null && !WaxRimConditionChecks.IsRunning && !EditorApplication.isPlayingOrWillChangePlaymode;

        [MenuItem(MenuBaseline, true)]
        private static bool CanRunBaseline() => CanRun();

        [MenuItem(MenuBaseline)]
        public static void RunBaseline() => StartSweep("基準", BuildBaselineCases());

        [MenuItem(MenuAxis1, true)]
        private static bool CanRunAxis1() => CanRun();

        [MenuItem(MenuAxis1)]
        public static void RunAxis1() => StartSweep("軸1 粘度補正倍率", BuildAxis1Cases());

        [MenuItem(MenuAxis2, true)]
        private static bool CanRunAxis2() => CanRun();

        [MenuItem(MenuAxis2)]
        public static void RunAxis2() => StartSweep("軸2 粘度補正下限", BuildAxis2Cases());

        [MenuItem(MenuAxis3, true)]
        private static bool CanRunAxis3() => CanRun();

        [MenuItem(MenuAxis3)]
        public static void RunAxis3() => StartSweep("軸3 濡れ広がり", BuildAxis3Cases());

        [MenuItem(MenuAxis4, true)]
        private static bool CanRunAxis4() => CanRun();

        [MenuItem(MenuAxis4)]
        public static void RunAxis4() => StartSweep("軸4 スプーン減衰", BuildAxis4Cases());

        [MenuItem(MenuAxis5, true)]
        private static bool CanRunAxis5() => CanRun();

        [MenuItem(MenuAxis5)]
        public static void RunAxis5() => StartSweep("軸5 注ぎ走査", BuildAxis5Cases());

        [MenuItem(MenuAxis6, true)]
        private static bool CanRunAxis6() => CanRun();

        [MenuItem(MenuAxis6)]
        public static void RunAxis6() => StartSweep("軸6 押印ブースト", BuildAxis6Cases());

        [MenuItem(MenuAxis7a, true)]
        private static bool CanRunAxis7a() => CanRun();

        [MenuItem(MenuAxis7a)]
        public static void RunAxis7a() => StartSweep("軸7a 濡れ押印窓のみ", BuildAxis7aCases(), includeMedianRow: true);

        [MenuItem(MenuAxis7b, true)]
        private static bool CanRunAxis7b() => CanRun();

        [MenuItem(MenuAxis7b)]
        public static void RunAxis7b() => StartSweep("軸7b 濡れ押印前のみ", BuildAxis7bCases(), includeMedianRow: true);

        private static void StartSweep(string groupLabel, SweepCase[] cases, bool includeMedianRow = false)
        {
            if (!CanRun()) return;
            Require(!EditorApplication.isPlayingOrWillChangePlaymode,
                $"[{Tag}] Play 停止中に実行してください。");
            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsAsyncGPUReadback,
                $"[{Tag}] Compute Shader と GPU 読み戻しが必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(shader != null && lit != null, $"[{Tag}] 流体またはスプーンのシェーダーが見つかりません。");

            WaxRimConditionChecks.ConditionSpec spec = WaxRimConditionChecks.Condition3;
            Debug.Log($"[{Tag}] スイープ開始 [{groupLabel}]: 条件={spec.Label} 計{cases.Length.ToString(CultureInfo.InvariantCulture)}ケース（Tick駆動）");

            activeRun = RunSweep(spec, groupLabel, cases, shader, lit, includeMedianRow).GetEnumerator();
            EditorApplication.update += Tick;
            AssemblyReloadEvents.beforeAssemblyReload += Stop;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        private static void Tick()
        {
            try
            {
                if (activeRun == null || !activeRun.MoveNext()) Stop();
            }
            catch (Exception error)
            {
                Stop();
                Debug.LogException(error);
            }
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode)
            {
                Debug.Log($"[{Tag}] PlayMode 切替のためスイープを安全に中断しました。");
                Stop();
            }
        }

        private static void Stop()
        {
            EditorApplication.update -= Tick;
            AssemblyReloadEvents.beforeAssemblyReload -= Stop;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            var current = activeRun;
            activeRun = null;
            try
            {
                current?.Dispose();
            }
            finally
            {
                if (!Application.isBatchMode) EditorUtility.ClearProgressBar();
            }
        }

        private static IEnumerable<object> RunSweep(
            WaxRimConditionChecks.ConditionSpec spec,
            string groupLabel,
            SweepCase[] cases,
            ComputeShader shader,
            Shader lit,
            bool includeMedianRow)
        {
            var tickWatch = Stopwatch.StartNew();
            var directions = new Vector2[WaxRimConditionChecks.Sections];
            for (int i = 0; i < directions.Length; i++)
            {
                float rad = 2f * Mathf.PI * i / directions.Length;
                directions[i] = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad));
            }

            var rows = new List<SweepRow>(cases.Length);
            for (int c = 0; c < cases.Length; c++)
            {
                SweepCase sweepCase = cases[c];
                string title = $"B-5 スイープ [{groupLabel}] ({c + 1}/{cases.Length}: {sweepCase.Axis}={sweepCase.LevelLabel})";

                float origViscRef = 0f;
                float origViscFloor = 0f;
                float origWetting = 0f;
                float origDamping = 0f;
                bool origPressWindowBoost = true;
                bool captured = false;

                var overrides = new WaxRimConditionChecks.SingleConditionOverrides(
                    tag: Tag,
                    title: title,
                    apply: fluid =>
                    {
                        origViscRef = fluid.ViscosityCorrectionReference;
                        origViscFloor = fluid.ViscosityCorrectionFloor;
                        origWetting = fluid.WettingSpread;
                        origDamping = fluid.SpoonCorrectionDamping;
                        origPressWindowBoost = fluid.PressWindowBoostEnabled;
                        captured = true;
                        sweepCase.ApplyOverride?.Invoke(fluid);
                    },
                    restore: fluid =>
                    {
                        if (!captured) return;
                        fluid.SetViscosityCorrectionReference(origViscRef);
                        fluid.SetViscosityCorrectionFloor(origViscFloor);
                        fluid.SetWettingSpread(origWetting);
                        fluid.SetSpoonCorrectionDamping(origDamping);
                        fluid.SetPressWindowBoostEnabled(origPressWindowBoost);
                        fluid.SetSpoonPose(0f, 0f, 0f);
                    },
                    pourOffsetForElapsed: sweepCase.PourOffsetForElapsed,
                    onBeforePressStep: sweepCase.OnBeforePressStep != null
                        ? (fluid, inPressWindow) =>
                        {
                            if (!captured) return;
                            sweepCase.OnBeforePressStep(fluid, inPressWindow, origWetting);
                        }
                        : null,
                    onAfterPress: sweepCase.OnAfterPress != null
                        ? fluid =>
                        {
                            if (!captured) return;
                            sweepCase.OnAfterPress(fluid, origWetting);
                        }
                        : null);

                WaxRimConditionChecks.ConditionResult? result = null;
                foreach (object _ in WaxRimConditionChecks.RunSingleCondition(
                    c, cases.Length, spec, shader, lit, directions, tickWatch, r => result = r, overrides))
                {
                    yield return null;
                }

                if (!result.HasValue) yield break;

                var row = new SweepRow(sweepCase, result.Value);
                rows.Add(row);
                Debug.Log(FormatCaseLine(row));

                // ケース単位の GPU 解放・キュー消化のため1フレーム譲る
                yield return null;
                tickWatch.Restart();
            }

            Debug.Log(FormatSummaryTable(spec, groupLabel, rows, includeMedianRow));
        }

        private static string FormatCaseLine(SweepRow row)
        {
            WaxRimConditionChecks.ConditionResult r = row.Result;
            double[] bm = r.Profile.BandMeans;
            double outerH = bm != null && bm.Length > OuterProfileBandIndex ? bm[OuterProfileBandIndex] : double.NaN;
            return "[B-5S 計測] 軸=" + row.Case.Axis
                + " 水準=" + row.Case.LevelLabel
                + " 条件=" + r.Spec.Label
                + " 粒子数=" + r.ParticleCount.ToString(CultureInfo.InvariantCulture)
                + " 実gap=" + F(r.ActualGapMm, "F2") + "mm"
                + " 押印step=" + r.PressSteps.ToString(CultureInfo.InvariantCulture)
                + "(boost=" + r.PressBoostSteps.ToString(CultureInfo.InvariantCulture) + ")"
                + " 成形=" + r.FormingOutcome
                + " 離型可=" + (r.ReleaseReady ? "Y" : "N")
                + " | ふち帯(10-12.5mm)最終:RMS=" + F(r.FinalRimBand.Rms) + "mm Max-Min=" + F(r.FinalRimBand.MaxMinusMin) + "mm(有効" + r.FinalRimBand.Valid.ToString(CultureInfo.InvariantCulture) + "/" + WaxRimConditionChecks.Sections.ToString(CultureInfo.InvariantCulture) + ")"
                + " 段0:RMS=" + F(r.Stage0RimBand.Rms) + "mm Max-Min=" + F(r.Stage0RimBand.MaxMinusMin) + "mm(有効" + r.Stage0RimBand.Valid.ToString(CultureInfo.InvariantCulture) + "/" + WaxRimConditionChecks.Sections.ToString(CultureInfo.InvariantCulture) + ")"
                + " | 最外帯H(11.5-12.5)=" + F(outerH) + "mm"
                + " 半径プロファイル(0-5/5-8/8-10/10-11.5/11.5-12.5mm)="
                + F(bm[0]) + "/" + F(bm[1]) + "/" + F(bm[2]) + "/" + F(bm[3]) + "/" + F(bm[4]) + "mm"
                + " ふち角r(半減)=" + F(r.Profile.HalfHeightRadius, "F2") + "mm"
                + " | 肩HF_RMS([127])H=" + F(r.Shoulder.HShoulderHighRms) + "mm R=" + F(r.Shoulder.RShoulderHighRms) + "mm"
                + " | グレイン([120])平均R=" + F(r.Grain.MeanRadius, "F2") + "mm HF_RMS=" + F(r.Grain.HighRms) + "mm";
        }

        private static string FormatSummaryTable(
            WaxRimConditionChecks.ConditionSpec spec,
            string groupLabel,
            List<SweepRow> rows,
            bool includeMedianRow)
        {
            var sb = new StringBuilder(3072);
            sb.AppendLine("[B-5S まとめ] [" + groupLabel + "] Fine 0.50mm / 押印1.8mm 条件=" + spec.Label
                + " " + rows.Count.ToString(CultureInfo.InvariantCulture) + "ケース（単位: mm）");

            for (int i = 0; i < rows.Count; i++)
            {
                if (!rows[i].Case.IsBaseline) continue;
                WaxRimConditionChecks.ConditionResult b = rows[i].Result;
                double outerH = b.Profile.BandMeans != null && b.Profile.BandMeans.Length > OuterProfileBandIndex
                    ? b.Profile.BandMeans[OuterProfileBandIndex]
                    : double.NaN;
                sb.AppendLine("基準再現(既測比±10%目安): "
                    + "最終帯RMS=" + F(b.FinalRimBand.Rms) + " vs " + F(RefFinalRimBandRmsMm)
                    + "(" + FormatDeltaPct(b.FinalRimBand.Rms, RefFinalRimBandRmsMm) + ") | "
                    + "最外帯H=" + F(outerH) + " vs " + F(RefOuterProfileHeightMm)
                    + "(" + FormatDeltaPct(outerH, RefOuterProfileHeightMm) + ") | "
                    + "グレインHF_RMS=" + F(b.Grain.HighRms) + " vs " + F(RefGrainHfRmsMm)
                    + "(" + FormatDeltaPct(b.Grain.HighRms, RefGrainHfRmsMm) + ")");
                break;
            }

            sb.AppendLine("軸 | 水準 | 条件 | 押印step(boost) | 最終帯RMS | 最終帯Max-Min | 段0帯RMS | 段0帯Max-Min | 最外帯H(11.5-12.5) | H(0-5/5-8/8-10/10-11.5/11.5-12.5) | ふち角r(半減) | 肩H_HF_RMS[127] | 肩R_HF_RMS[127] | グレインHF_RMS[120] | 平均R[120]");
            for (int i = 0; i < rows.Count; i++)
            {
                SweepRow row = rows[i];
                WaxRimConditionChecks.ConditionResult r = row.Result;
                double[] bm = r.Profile.BandMeans;
                double outerH = bm != null && bm.Length > OuterProfileBandIndex ? bm[OuterProfileBandIndex] : double.NaN;
                sb.AppendLine(
                    row.Case.Axis
                    + " | " + row.Case.LevelLabel
                    + " | " + r.Spec.Label
                    + " | " + r.PressSteps.ToString(CultureInfo.InvariantCulture)
                        + "(" + r.PressBoostSteps.ToString(CultureInfo.InvariantCulture) + ")"
                    + " | " + F(r.FinalRimBand.Rms)
                    + " | " + F(r.FinalRimBand.MaxMinusMin)
                    + " | " + F(r.Stage0RimBand.Rms)
                    + " | " + F(r.Stage0RimBand.MaxMinusMin)
                    + " | " + F(outerH)
                    + " | " + F(bm[0]) + "/" + F(bm[1]) + "/" + F(bm[2]) + "/" + F(bm[3]) + "/" + F(bm[4])
                    + " | " + F(r.Profile.HalfHeightRadius, "F2")
                    + " | " + F(r.Shoulder.HShoulderHighRms)
                    + " | " + F(r.Shoulder.RShoulderHighRms)
                    + " | " + F(r.Grain.HighRms)
                    + " | " + F(r.Grain.MeanRadius, "F2"));
            }

            if (includeMedianRow && rows.Count > 0)
            {
                sb.AppendLine(
                    rows[0].Case.Axis
                    + " | 中央値(n=" + rows.Count.ToString(CultureInfo.InvariantCulture) + ")"
                    + " | " + spec.Label
                    + " | " + F(Median(rows, static r => r.PressSteps), "F0")
                        + "(" + F(Median(rows, static r => r.PressBoostSteps), "F0") + ")"
                    + " | " + F(Median(rows, static r => r.FinalRimBand.Rms))
                    + " | " + F(Median(rows, static r => r.FinalRimBand.MaxMinusMin))
                    + " | " + F(Median(rows, static r => r.Stage0RimBand.Rms))
                    + " | " + F(Median(rows, static r => r.Stage0RimBand.MaxMinusMin))
                    + " | " + F(Median(rows, static r => BandMean(r, OuterProfileBandIndex)))
                    + " | " + F(Median(rows, static r => BandMean(r, 0)))
                        + "/" + F(Median(rows, static r => BandMean(r, 1)))
                        + "/" + F(Median(rows, static r => BandMean(r, 2)))
                        + "/" + F(Median(rows, static r => BandMean(r, 3)))
                        + "/" + F(Median(rows, static r => BandMean(r, 4)))
                    + " | " + F(Median(rows, static r => r.Profile.HalfHeightRadius), "F2")
                    + " | " + F(Median(rows, static r => r.Shoulder.HShoulderHighRms))
                    + " | " + F(Median(rows, static r => r.Shoulder.RShoulderHighRms))
                    + " | " + F(Median(rows, static r => r.Grain.HighRms))
                    + " | " + F(Median(rows, static r => r.Grain.MeanRadius), "F2"));
            }
            return sb.ToString();
        }

        private static double BandMean(WaxRimConditionChecks.ConditionResult r, int bandIndex)
        {
            double[] bm = r.Profile.BandMeans;
            return bm != null && bandIndex >= 0 && bandIndex < bm.Length ? bm[bandIndex] : double.NaN;
        }

        private static double Median(List<SweepRow> rows, Func<WaxRimConditionChecks.ConditionResult, double> selector)
        {
            var values = new List<double>(rows.Count);
            for (int i = 0; i < rows.Count; i++)
            {
                double v = selector(rows[i].Result);
                if (double.IsFinite(v)) values.Add(v);
            }
            if (values.Count == 0) return double.NaN;
            values.Sort();
            int mid = values.Count / 2;
            return (values.Count & 1) == 1 ? values[mid] : 0.5d * (values[mid - 1] + values[mid]);
        }

        private static string FormatDeltaPct(double measured, double reference)
        {
            if (!double.IsFinite(measured) || !double.IsFinite(reference) || reference == 0d)
                return "NA";
            double pct = (measured - reference) / reference * 100d;
            return (pct >= 0d ? "+" : "") + pct.ToString("F1", CultureInfo.InvariantCulture) + "%";
        }

        private static string F(float value, string format = "F3") =>
            float.IsFinite(value) ? value.ToString(format, CultureInfo.InvariantCulture) : "NA";

        private static string F(double value, string format = "F3") =>
            double.IsFinite(value) ? value.ToString(format, CultureInfo.InvariantCulture) : "NA";
    }
}
#endif
