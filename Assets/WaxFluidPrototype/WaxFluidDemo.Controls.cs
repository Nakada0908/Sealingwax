using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Sealingwax.Prototype
{
    // Operation panels for head release, surface finishing, melting, thermal settings and reheating.
    public sealed partial class WaxFluidDemo
    {
        private readonly PanelText<float> releaseThresholdText = new();
        private readonly PanelText<(double time, bool paused)> meltingElapsedText = new();
        private readonly PanelText<float> stirringSpeedText = new();
        private readonly PanelText<int> stirrerShapeText = new();
        private readonly PanelText<float> spoonTiltText = new();
        private readonly PanelText<float> pourOffsetText = new();
        private readonly PanelText<string> selectedWaxText = new();
        private readonly PanelText<float> temperatureLimitText = new();
        private readonly PanelText<float> heatingExchangeText = new();
        private readonly PanelText<float> baseInitialText = new();
        private readonly PanelText<float> baseCapacityText = new();
        private readonly PanelText<float> baseCoolingText = new();
        private readonly PanelText<float> airCoolingText = new();
        private readonly PanelText<float> bulkCoolingText = new();
        private readonly PanelText<float> marbleCoolingText = new();
        private readonly PanelText<float> siliconeCoolingText = new();
        private readonly PanelText<float> headCoolingText = new();
        private readonly PanelText<float> spoonDampingText = new();
        private readonly PanelText<float> colorDiffusionText = new();
        private readonly PanelText<float> colorStirringExchangeText = new();
        private readonly PanelText<float> stirMixScaleText = new();
        private readonly PanelText<float> pourMixScaleText = new();
        private readonly PanelText<float> rodGripScaleText = new();
        private readonly PanelText<float> spatulaGripScaleText = new();
        private readonly PanelText<float> addedGlitterAmountText = new();
        private readonly PanelText<float> glitterBrightnessText = new();
        private readonly PanelText<float> glitterTransmissionDepthText = new();
        private readonly PanelText<float> glitterAuroraShiftText = new();
        private readonly PanelText<(bool custom, float x, float z, bool selecting)> dropPositionText = new();
        private readonly int[] selectedBeadCounts = DefaultBeadCounts();
        private readonly List<(int palette, Vector2? origin)> selectedBeads = DefaultSelectedBeads();
        private readonly PanelText<(decimal residue, decimal mixed)> mixedStockText = new();
        private readonly PanelText<decimal> sealMeltActionText = new();
        private readonly PanelText<decimal> sealMeltResultText = new();
        private readonly PanelText<int> thinSheetBeadsText = new();
        private readonly PanelText<double> embossElapsedText = new();
        private readonly PanelText<double> rimHeaterElapsedText = new();
        private readonly PanelText<(int kind, int size, bool consumed)> sheetPlacementStatusText = new();
        private readonly PanelText<(int residue, int size, int destination, int normal)> spoonFilmResidueDebugText = new();
        private readonly PanelText<int> addBeadsButtonText = new();
        private readonly PanelText<int> beadCountTotalText = new();
        private readonly PanelText<(int palette, int count)>[] beadCountPaletteText =
            new PanelText<(int palette, int count)>[WaxParticleColor.PaletteCount];
        private readonly PanelText<int> openInventoryButtonText = new();
        private readonly PanelText<string> selectedSheetColorText = new();
        private readonly PanelText<string> poolFilmPlaceButtonText = new();
        private readonly PanelText<(int size, bool consumed)> poolFilmPlacedText = new();
        private readonly PanelText<(int size, int colors)> thinSheetTargetText = new();
        private readonly PanelText<int> thinSheetStockText = new();
        private readonly PanelText<int> debugAddSheetText = new();
        private readonly int[] cachedBeadPaletteIndices = new int[WaxBeadMelting.MaximumBeads];
        private int cachedBeadPaletteCount = -1;
        private string cachedBeadPaletteText;
        private string spoonPeelMessage;
        private readonly PanelText<int> spoonContentsHeaderText = new();
        private readonly PanelText<(string title, string name)> spoonModelListHeaderText = new();
        private readonly PanelText<(string title, string name)> handleModelListHeaderText = new();
        private readonly PanelText<(string title, string name)> matModelListHeaderText = new();
        private readonly Dictionary<string, string> equippedSuffixLabels = new();
        private readonly Dictionary<string, string> selectedSuffixLabels = new();
        private static readonly string[] BulkLoadButtonLabels = BuildBulkLoadButtonLabels();
        private bool spoonListOpen;
        private bool handleListOpen;
        private bool matListOpen;

        private static string[] BuildBulkLoadButtonLabels()
        {
            var labels = new string[WaxBeadMelting.MaximumBeads + 1];
            labels[0] = "まとめて";
            for (int i = 1; i <= WaxBeadMelting.MaximumBeads; i++)
                labels[i] = $"まとめて（{i}粒）";
            return labels;
        }

        private static string GetSuffixedLabel(Dictionary<string, string> cache, string name, string suffix)
        {
            if (!cache.TryGetValue(name, out string label))
            {
                label = name + suffix;
                cache.Add(name, label);
            }
            return label;
        }
        private readonly System.Text.StringBuilder paletteTextBuilder = new();
        private int SelectedBeadTotal
        {
            get
            {
                int total = 0;
                foreach (int count in selectedBeadCounts) total += count;
                return total;
            }
        }

        private static int[] DefaultBeadCounts()
        {
            var counts = new int[WaxParticleColor.PaletteCount];
            foreach (int palette in WaxParticleColor.DefaultBeadPaletteIndices) counts[palette]++;
            return counts;
        }

        private static List<(int palette, Vector2? origin)> DefaultSelectedBeads()
        {
            var list = new List<(int palette, Vector2? origin)>(WaxBeadMelting.MaximumBeads);
            foreach (int palette in WaxParticleColor.DefaultBeadPaletteIndices)
                list.Add((palette, null));
            return list;
        }

        private void AddSelectedBead(int palette)
        {
            if (SelectedBeadTotal >= WaxBeadMelting.MaximumBeads) return;
            selectedBeadCounts[palette]++;
            Vector2? origin = dropPointXZ is Vector2 target
                ? WaxMeltingStage.ApplyDropJitter(target, dropJitterSequence++)
                : (Vector2?)null;
            selectedBeads.Add((palette, origin));
        }

        private void RemoveSelectedBead(int palette)
        {
            if (selectedBeadCounts[palette] <= 0) return;
            selectedBeadCounts[palette]--;
            for (int i = selectedBeads.Count - 1; i >= 0; i--)
            {
                if (selectedBeads[i].palette != palette) continue;
                selectedBeads.RemoveAt(i);
                return;
            }
        }

        private static double RoundDisplayTime(float time) => System.Math.Round(time, 1);

        private string imprintMeasurement;

        private void DrawHeadReleaseControls()
        {
            GUILayout.BeginHorizontal();
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && densityRenderer.PlacedSheetReadyToPress;
            if (DrawButton(pressed ? WaxOperationGuide.HeadRaiseButtonLabel : WaxOperationGuide.HeadPressButtonLabel)) TogglePress();
            GUI.enabled = enabled && pressed && fullPressAt >= 0f;
            if (DrawButton(WaxOperationGuide.CoolKeepPressedButtonLabel))
            {
                paused = false;
                accumulator = 0f;
                showHead = true;
                ResetMeasurements();
            }
            GUI.enabled = enabled;
            GUILayout.EndHorizontal();
            float threshold = DrawTuningSlider(releaseThresholdText.Get(fluid.HeadReleaseSolidFraction,
                static v => $"{v:P0}"), fluid.HeadReleaseSolidFraction, 0f, 1f);
            fluid.SetHeadReleaseSolidFraction(Mathf.Round(threshold * 100f) / 100f);
            GUI.enabled = enabled && !pressed && !releasing && fullPressAt >= 0f && fluid.CanReleaseHead;
            if (DrawButton("固まった刻印の凹凸を計測"))
            {
                // Only read back positions on explicit request, after cooling and release.
                var profile = WaxImprintProfile.Read(fluid, cutImprintOffset ?? stampOffset, cutImprintTilt * Mathf.Deg2Rad);
                imprintMeasurement = profile.Summary;
            }
            GUI.enabled = enabled;
            if (imprintMeasurement != null) DrawLabel(imprintMeasurement);
        }

        private WaxFurnace SelectedFurnace => electricFurnaceUnlocked && furnace == WaxFurnace.Electric
            ? WaxFurnace.Electric : WaxFurnace.Candle;

        private void ApplyFurnaceSelection()
        {
            WaxFurnace selected = SelectedFurnace;
            if (fluid.Furnace == selected) return;
            fluid.SetFurnace(selected);
            ResetMeasurements();
        }

        private void ApplySpoonSelection()
        {
            bool selected = FluorineSpoonSelected;
            if (fluid.FluorineSpoon == selected) return;
            fluid.SetFluorineSpoon(selected);
        }

        private void DrawSpoonControls()
        {
            DrawSpoonModelList();
            bool enabled = GUI.enabled;
            GUILayout.BeginHorizontal();
            if (DrawButton(FluorineSpoonSelected ? "普通のスプーン" : "普通のスプーン（選択中）"))
            {
                useFluorineSpoon = false;
                ApplySpoonSelection();
            }
            GUI.enabled = enabled && fluorineSpoonUnlocked;
            string label = !fluorineSpoonUnlocked ? "フッ素加工スプーン（未解放）"
                : FluorineSpoonSelected ? "フッ素加工スプーン（選択中）" : "フッ素加工スプーン";
            if (DrawButton(label))
            {
                useFluorineSpoon = true;
                ApplySpoonSelection();
            }
            GUI.enabled = enabled;
            GUILayout.EndHorizontal();
            if (DrawButton(spoonWallAdhesionEnabled ? "こびりつき ON（切り替え）" : "こびりつき OFF（切り替え）"))
            {
                spoonWallAdhesionEnabled = !spoonWallAdhesionEnabled;
                fluid.SetSpoonWallAdhesionEnabled(spoonWallAdhesionEnabled);
            }
            if (DrawButton(showSpoonFilm ? "スプーンの膜表示 ON（切り替え）" : "スプーンの膜表示 OFF（切り替え）"))
            {
                showSpoonFilm = !showSpoonFilm;
                ApplySpoonFilmVisibility();
            }
            if (DrawButton(containerWallEnabled ? "容器の壁 ON（切り替え）" : "容器の壁 OFF（切り替え）"))
            {
                containerWallEnabled = !containerWallEnabled;
                fluid.SetContainerWallEnabled(containerWallEnabled);
            }
            if (DrawButton(pourScanEnabled ? "注ぎ走査 ON（切り替え）" : "注ぎ走査 OFF（切り替え）"))
            {
                pourScanEnabled = !pourScanEnabled;
                fluid.SetPourScanEnabled(pourScanEnabled);
                if (!pourScanEnabled && (pourScanElapsed != 0f || pourScanOffset != Vector2.zero))
                {
                    pourScanElapsed = 0f;
                    pourScanOffset = Vector2.zero;
                    if (meltingMode) fluid.SetSpoonPose(spoonTiltDegrees, pourOffset, spoonOffsetZ,
                        spoonStationMotion.Offset);
                }
            }
            DrawPoolFilmControls();
            DrawMixedStock();
            if (lastSealMeltReturnGrams is decimal returned)
                DrawLabel(sealMeltResultText.Get(returned, static grams => grams == 0m
                    ? "全量が混合ストックに収まらないため、封蝋を残しました。"
                    : $"封蝋を溶かして {grams:F1}g を混合ストックに戻しました。"), wrappedLabelStyle);
        }

        private T DrawEquipmentModelList<T>(
            string listTitle,
            IReadOnlyList<T> models,
            T equipped,
            PanelText<(string title, string name)> headerText,
            Func<T, string> getName,
            Dictionary<string, string> activeSuffixCache,
            string activeSuffix,
            ref bool isOpen,
            [CallerFilePath] string file = "",
            [CallerLineNumber] int line = 0) where T : class
        {
            string equippedName = getName(equipped);
            string header = headerText.Get((listTitle, equippedName),
                static v => $"{v.title}（{v.name}）");
            if (DrawButton(header, file, line)) isOpen = !isOpen;
            if (!isOpen) return null;

            T clicked = null;
            bool enabled = GUI.enabled;
            for (int i = 0; i < models.Count; i++)
            {
                T model = models[i];
                bool isEquipped = model == equipped;
                GUI.enabled = enabled && !isEquipped;
                string name = getName(model);
                string buttonLabel = isEquipped ? GetSuffixedLabel(activeSuffixCache, name, activeSuffix) : name;
                if (GUILayout.Button(buttonLabel))
                    clicked = model;
            }
            GUI.enabled = enabled;
            return clicked;
        }

        private void DrawSpoonModelList()
        {
            var clicked = DrawEquipmentModelList(
                "スプーン一覧",
                WaxSpoonModelCatalog.All,
                WaxSpoonModelCatalog.EquippedModel(productState),
                spoonModelListHeaderText,
                static m => m.DisplayName,
                equippedSuffixLabels,
                "（装備中）",
                ref spoonListOpen);
            if (clicked == null) return;

            long id = productState.NextTransactionId++;
            if (!WaxSpoonModelCatalog.TryEquip(productState, productTransactions, id, clicked)) return;
            if (finishTransactionId == id) finishTransactionId = productState.NextTransactionId;
            meltingStage.ApplySpoonModel(clicked);
            spoonListOpen = false;
        }

        private void DrawHandleModelList()
        {
            var clicked = DrawEquipmentModelList(
                "ハンドル一覧",
                WaxHandleModelCatalog.All,
                WaxHandleModelCatalog.EquippedModel(productState),
                handleModelListHeaderText,
                static m => m.DisplayName,
                equippedSuffixLabels,
                "（装備中）",
                ref handleListOpen);
            if (clicked == null) return;

            long id = productState.NextTransactionId++;
            if (!WaxHandleModelCatalog.TryEquip(productState, productTransactions, id, clicked)) return;
            if (finishTransactionId == id) finishTransactionId = productState.NextTransactionId;
            workbenchStage?.ApplyStampHandleModel(clicked);
            handleListOpen = false;
        }

        private void DrawMatModelList()
        {
            var clicked = DrawEquipmentModelList(
                "マット一覧",
                WaxMatModelCatalog.All,
                WaxMatModelCatalog.EquippedModel(productState),
                matModelListHeaderText,
                static m => m.DisplayName,
                selectedSuffixLabels,
                "（選択中）",
                ref matListOpen);
            if (clicked == null) return;

            long id = productState.NextTransactionId++;
            if (!WaxMatModelCatalog.TryEquip(productState, productTransactions, id, clicked)) return;
            if (finishTransactionId == id) finishTransactionId = productState.NextTransactionId;
            workbenchStage?.ApplyMatModel(clicked);
            matListOpen = false;
        }

        private void DrawUnsoldSealControls()
        {
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && CanMeltUnsoldSeal;
            if (DrawButton(sealMeltActionText.Get(WaxThinSheetStock.SealReturnGrams(FluorineSpoonSelected),
                static grams => $"売れ残りの封蝋を溶かして再利用（{grams:F1}g 回収）"))) MeltUnsoldSeal();
            GUI.enabled = enabled;
            DrawLabel(fluid.IsPresetWax ? "試験プリセットの蝋は実在庫へ回収できません。"
                : "1.5g の封蝋を押し切り、冷やしてヘッドを上げると再利用できます。", wrappedLabelStyle);
        }

        private void DrawMeltingControls()
        {
            bool previousEnabled = GUI.enabled;
            GUILayout.BeginHorizontal();
            GUI.enabled = previousEnabled && !spoonStationMotion.IsMoving
                && spoonStationMotion.Station != WaxSpoonStation.Furnace && spoonTiltDegrees == 0f;
            if (DrawButton(WaxOperationGuide.MoveToFurnaceButtonLabel)) MoveSpoonTo(WaxSpoonStation.Furnace);
            GUI.enabled = previousEnabled && !spoonStationMotion.IsMoving
                && spoonStationMotion.Station != WaxSpoonStation.Mould && spoonTiltDegrees == 0f;
            if (DrawButton("型へ移動")) MoveSpoonTo(WaxSpoonStation.Mould);
            GUI.enabled = previousEnabled && !spoonStationMotion.IsMoving
                && spoonStationMotion.Station != WaxSpoonStation.Work && spoonTiltDegrees == 0f;
            if (DrawButton(WaxOperationGuide.MoveToWorkButtonLabel)) MoveSpoonTo(WaxSpoonStation.Work);
            GUI.enabled = previousEnabled;
            GUILayout.EndHorizontal();
            if (spoonStationMotion.IsMoving) DrawLabel("スプーン移動中");
            GUI.enabled = previousEnabled && !spoonStationMotion.IsMoving;
            bool operationsEnabled = GUI.enabled;
            GUILayout.BeginHorizontal();
            if (DrawButton(fluid.Furnace == WaxFurnace.Candle ? "ろうそく炉（選択中）" : "ろうそく炉"))
            {
                furnace = WaxFurnace.Candle;
                ApplyFurnaceSelection();
            }
            GUI.enabled = operationsEnabled && electricFurnaceUnlocked;
            string electricLabel = !electricFurnaceUnlocked ? "電気炉（未解放）"
                : fluid.Furnace == WaxFurnace.Electric ? "電気炉（選択中）" : "電気炉";
            if (DrawButton(electricLabel))
            {
                furnace = WaxFurnace.Electric;
                ApplyFurnaceSelection();
            }
            GUI.enabled = operationsEnabled;
            GUILayout.EndHorizontal();
            DrawLabel("ビーズ5粒＝1シール分 1.5g（1粒0.3g）。投入は最大8粒。");
            DrawTray();
            if (!beadMelting.HasTrayBeads && beadMelting.HasBatch && beadMelting.MixedColorUnits.HasValue)
            {
                DrawLabel("初期色：混合ストックの均一色");
            }
            else if (!beadMelting.HasTrayBeads && beadMelting.HasBatch)
            {
                DrawLabel(GetBeadPaletteText(), wrappedLabelStyle);
            }
            GUI.enabled = operationsEnabled && !beadMelting.HasBatch;
            DrawDropPositionControls();
            DrawBeadCountControls();
            DrawLabel(addedGlitterAmountText.Get(addedGlitterGrams, static grams => $"追加ラメ（1回 {grams:F3} g）"));
            GUILayout.BeginHorizontal();
            DrawAddedGlitterChoice(WaxGlitterKind.None, "なし", "なし（選択中）");
            DrawAddedGlitterChoice(WaxGlitterKind.Gold, "金", "金（選択中）");
            DrawAddedGlitterChoice(WaxGlitterKind.Silver, "銀", "銀（選択中）");
            DrawAddedGlitterChoice(WaxGlitterKind.Aurora, "オーロラ", "オーロラ（選択中）");
            GUILayout.EndHorizontal();
            int selectedBeadTotal = SelectedBeadTotal;
            GUI.enabled = operationsEnabled && !beadMelting.HasBatch && selectedBeadTotal > 0
                && waxKindStock.CanConsume(fluid.Kind, selectedBeadTotal)
                && selectedBeadTotal * fluid.PortionsPerBead <= fluid.Capacity - fluid.Count;
            if (DrawButton(addBeadsButtonText.Get(selectedBeadTotal, static total => $"ビーズを入れる（{total}粒）")) && PrepareBeadBatch())
            {
                UpdateTrialPresentation();
                ResetMeasurements();
            }
            GUI.enabled = operationsEnabled && !beadMelting.HasBatch && thinSheetStock.CanPrepareMixedBatch
                && fluid.BatchParticleCount <= fluid.Capacity - fluid.Count;
            if (DrawButton("混合ストックから仕込む（1.5g）") && PrepareBeadBatch(useMixedStock: true))
            {
                UpdateTrialPresentation();
                ResetMeasurements();
            }
            if (IsRealPlayAutoHeatingTarget)
            {
                DrawLabel(beadMelting.Heating
                    ? "加熱：自動ON（溶かす工程・炉の上）"
                    : "加熱：自動OFF（溶かす工程で炉へ移動すると自動ON）", wrappedLabelStyle);
            }
            else
            {
                GUI.enabled = operationsEnabled && beadMelting.HasBatch && (beadMelting.Heating || SpoonOverFurnace);
                if (DrawButton(beadMelting.Heating ? "加熱を止める" : WaxOperationGuide.StartHeatingButtonLabel))
                {
                    if (beadMelting.Heating)
                        StopSpoonHeating();
                    else
                        StartSpoonHeating();
                    ResetMeasurements();
                }
            }
            GUI.enabled = operationsEnabled;
            DrawLabel("皿からは最大8粒まで追加できます。入れ直すときはリセット。");
            DrawLabel(meltingElapsedText.Get((RoundDisplayTime(simulatedTime), paused),
                static v => $"経過 {v.time:F1}秒{(v.paused ? "（一時停止中）" : "")}"));
            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            DrawLabel(stirrerShapeText.Get((int)fluid.StirrerShape, static shape =>
                shape == (int)WaxStirrerShape.Spatula ? "道具：へら" : "道具：棒"), useValueWidth: true);
            if (DrawButton(fluid.StirrerShape == WaxStirrerShape.Spatula ? "棒に切替" : "へらに切替"))
            {
                ToggleStirrerShape();
            }
            GUILayout.EndHorizontal();
            if (!IsAtelierRealPlayUiTarget)
            {
                GUILayout.BeginHorizontal();
                if (DrawButton(stirring ? "C 混ぜるのを止める" : "C 混ぜる"))
                {
                    ToggleStirring();
                }
                if (DrawButton("混ぜる速さを切り替え"))
                {
                    CycleStirringSpeed();
                }
                GUILayout.EndHorizontal();
                DrawLabel(stirringSpeedText.Get(stirringSpeed, static v => $"混ぜる速さ {v:F2} rad/s"));
                SetStirringSpeed(GUILayout.HorizontalSlider(stirringSpeed, MinimumStirringSpeed, MaximumStirringSpeed));
            }
            GUI.enabled = operationsEnabled && spoonStationMotion.Station != WaxSpoonStation.Furnace;
            DrawLabel(spoonTiltText.Get(spoonTiltDegrees, static v => $"スプーンの傾き（仮）：{v:F0}°"));
            GUILayout.BeginHorizontal();
            bool decrease = GUILayout.RepeatButton("Q 傾き－（長押し）");
            bool increase = GUILayout.RepeatButton(WaxOperationGuide.TiltIncreaseButtonLabel);
            bool level = DrawButton("Z 水平に戻す");
            // RepeatButton はボタンを離したイベントでも true を返すため、長押しは再描画時だけ扱う。
            if (level || Event.current.type == EventType.Repaint)
                HandleSpoonTilt(decrease, increase, level);
            GUILayout.EndHorizontal();
            DrawLabel(pourOffsetText.Get(pourOffset, static v => $"注ぐ位置のずらし（仮）：{v:F0}mm"));
            GUILayout.BeginHorizontal();
            if (DrawButton("A 注ぐ位置を左へ"))
            {
                AdjustSpoon(0f, -PourOffsetStep);
            }
            if (DrawButton("D 注ぐ位置を右へ"))
            {
                AdjustSpoon(0f, PourOffsetStep);
            }
            GUILayout.EndHorizontal();
            GUI.enabled = operationsEnabled;
            DrawLabel("Q／E を離すと角度を保ちます。角度と時間で量を調整し、Z で水平に戻すと注ぎが止まります。", wrappedLabelStyle);
            DrawSpoonPeelControls();
            GUILayout.Space(4f);
            GUI.enabled = previousEnabled;
            DrawMouldControls();
        }

        private readonly List<(long id, string label, Texture2D chip, int bulk)> trayRows = new();
        private readonly List<(string label, Texture2D chip)> spoonRows = new();

        private string BeadSummary(string shapeId, IReadOnlyDictionary<WaxKind, decimal> ratios, Color color)
        {
            string kind = WaxKindLabel(fluid.Kind);
            if (ratios != null)
            {
                int positiveCount = 0;
                WaxKind dominantKind = default;
                decimal dominantRatio = 0m;
                foreach (var pair in ratios)
                {
                    if (pair.Value <= 0m) continue;
                    positiveCount++;
                    if (positiveCount == 1
                        || pair.Value > dominantRatio
                        || (pair.Value == dominantRatio && pair.Key < dominantKind))
                    {
                        dominantKind = pair.Key;
                        dominantRatio = pair.Value;
                    }
                }
                if (positiveCount > 0) kind = WaxKindLabel(dominantKind);
                if (positiveCount > 1) kind = $"混合（主成分：{kind}）";
            }
            return $"{MouldName(shapeId)}／{kind}／#{ColorUtility.ToHtmlStringRGB(color.gamma)}";
        }

        private void DrawTray()
        {
            // 入れ切ったロットも、次の Layout までは同じ位置に描画する。
            if (Event.current.type == EventType.Layout)
            {
                trayRows.Clear();
                foreach (var lot in productState.Lots)
                {
                    decimal remaining = WaxWorkshopAdapter.AvailableBeads(lot);
                    if (remaining < 1m) continue;
                    Color color = lot.MeanColor;
                    string summary = BeadSummary(lot.ShapeId, lot.KindRatios, color);
                    int bulk = WaxWorkshopAdapter.TrayLoadCount(lot, beadMelting, true);
                    trayRows.Add((lot.LotId, $"#{lot.LotId}　{summary}　残り{remaining}粒", GetLotChip(color), bulk));
                }
                spoonRows.Clear();
                for (int bead = 0; bead < beadMelting.LoadedBeadCount; bead++)
                {
                    Color color = WaxParticleColor.ToColor(beadMelting.ColorUnitsForBead(bead));
                    string summary = BeadSummary(beadMelting.ShapeIdForBead(bead), beadMelting.KindRatiosForBead(bead), color);
                    spoonRows.Add((summary, GetLotChip(color)));
                }
            }

            DrawLabel(spoonContentsHeaderText.Get(spoonRows.Count,
                static count => $"スプーンの中身　{count}/{WaxBeadMelting.MaximumBeads}粒"), statusStyle);
            for (int i = 0; i < spoonRows.Count; i++)
                DrawBeadSummary(spoonRows[i].label, spoonRows[i].chip, i);
            DrawLabel("皿", statusStyle);
            bool enabled = GUI.enabled;
            bool full = spoonRows.Count >= WaxBeadMelting.MaximumBeads;
            if (full) DrawLabel("スプーンが満杯です（最大8粒）。");
            if (trayRows.Count == 0) DrawLabel("投入できる在庫がありません。");
            int capacity = fluid.Capacity - fluid.Count - beadMelting.RemainingPortions;
            for (int i = 0; i < trayRows.Count; i++)
            {
                var (id, label, chip, bulk) = trayRows[i];
                DrawBeadSummary(label, chip, i + WaxBeadMelting.MaximumBeads);
                GUILayout.BeginHorizontal();
                GUI.enabled = enabled && fluid.SpoonActive && !full && bulk > 0 && capacity >= fluid.PortionsPerBead;
                if (DrawButton(WaxOperationGuide.LoadSingleBeadButtonLabel)) LoadFromTray(id, bulk: false);
                GUI.enabled = GUI.enabled && capacity >= bulk * fluid.PortionsPerBead;
                if (DrawButton(bulk > 0 && bulk < BulkLoadButtonLabels.Length
                    ? BulkLoadButtonLabels[bulk] : bulk > 0 ? $"まとめて（{bulk}粒）" : BulkLoadButtonLabels[0]))
                    LoadFromTray(id, bulk: true);
                GUILayout.EndHorizontal();
                GUI.enabled = enabled;
            }
        }

        private void DrawBeadSummary(string label, Texture2D chip, int index)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(chip, InventoryChipOptions);
            DrawLabel(label, wrappedLabelStyle, index: index);
            GUILayout.EndHorizontal();
        }

        private void LoadFromTray(long lotId, bool bulk, Vector2? placementXZ = null)
        {
            int start = beadMelting.LoadedBeadCount;
            if (!CommitWorkshopTransaction(id => WaxWorkshopAdapter.TryLoadFromTray(
                productState, productTransactions, id, lotId, beadMelting, fluid.Kind, bulk))) return;
            if (start == 0)
            {
                ClearSpoonResidueRecord();
                beadReturnMessage = null;
                selectingDropPosition = false;
                escapePit = WaxEscapePit.Prepare(unchecked(++pitBatchSeed), escapePitChance);
                pouredPit = default;
            }
            if (placementXZ is Vector2 targetXZ)
            {
                Vector2 clamped = WaxMeltingStage.ClampDropPoint(targetXZ);
                for (int bead = start; bead < beadMelting.LoadedBeadCount; bead++)
                {
                    beadMelting.TrySetBeadEmissionOrigin(bead, clamped);
                    meltingStage.PlaceBeadAt(beadMelting, bead, clamped);
                }
            }
            else
            {
                meltingStage.BeginBeadDrop(beadMelting, start);
            }
            UpdateTrialPresentation();
            ResetMeasurements();
        }

        private void DrawDropPositionControls()
        {
            bool custom = dropPointXZ.HasValue;
            float x = dropPointXZ.HasValue ? dropPointXZ.Value.x : 0f;
            float z = dropPointXZ.HasValue ? dropPointXZ.Value.y : 0f;
            DrawLabel(dropPositionText.Get((custom, x, z, selectingDropPosition), static v =>
                (v.custom ? $"投入位置：X {v.x:F1}mm / Z {v.z:F1}mm" : "投入位置：中央（既定）")
                + (v.selecting ? "［スプーン上をクリック］" : "")), wrappedLabelStyle);
            GUILayout.BeginHorizontal();
            if (DrawButton(selectingDropPosition ? "スプーン上をクリック（解除）" : "投入位置を指定"))
                selectingDropPosition = !selectingDropPosition;
            if (DrawButton("投入位置を中央に戻す"))
            {
                dropPointXZ = null;
                selectingDropPosition = false;
                UpdateTrialPresentation();
            }
            GUILayout.EndHorizontal();
        }

        private string GetBeadPaletteText()
        {
            int count = beadMelting.ActiveBeadCount;
            bool unchanged = cachedBeadPaletteText != null && cachedBeadPaletteCount == count;
            if (unchanged)
            {
                for (int bead = 0; bead < count; bead++)
                {
                    if (cachedBeadPaletteIndices[bead] != beadMelting.BeadPaletteIndex(bead))
                    {
                        unchanged = false;
                        break;
                    }
                }
            }
            if (unchanged) return cachedBeadPaletteText;

            paletteTextBuilder.Clear();
            paletteTextBuilder.Append("ビーズの初期色：");
            for (int bead = 0; bead < count; bead++)
            {
                int palette = beadMelting.BeadPaletteIndex(bead);
                cachedBeadPaletteIndices[bead] = palette;
                if (bead > 0) paletteTextBuilder.Append('・');
                paletteTextBuilder.Append(WaxParticleColor.PaletteName(palette));
            }
            paletteTextBuilder.Append("（同じ物性）");
            cachedBeadPaletteCount = count;
            cachedBeadPaletteText = paletteTextBuilder.ToString();
            return cachedBeadPaletteText;
        }

        private void DrawBeadCountControls()
        {
            int selectedBeadTotal = SelectedBeadTotal;
            DrawLabel(beadCountTotalText.Get(selectedBeadTotal,
                static total => $"色ごとの粒数　合計 {total}/{WaxBeadMelting.MaximumBeads}粒"));
            bool enabled = GUI.enabled;
            for (int palette = 0; palette < WaxParticleColor.PaletteCount; palette++)
            {
                GUILayout.BeginHorizontal();
                beadCountPaletteText[palette] ??= new();
                DrawLabel(beadCountPaletteText[palette].Get((palette, selectedBeadCounts[palette]),
                    static v => $"{WaxParticleColor.PaletteName(v.palette)}　{v.count}粒"),
                    useValueWidth: true, index: palette);
                GUI.enabled = enabled && selectedBeadCounts[palette] > 0;
                if (DrawButton("－"))
                {
                    RemoveSelectedBead(palette);
                    selectedBeadTotal = SelectedBeadTotal;
                }
                GUI.enabled = enabled && selectedBeadTotal < WaxBeadMelting.MaximumBeads;
                if (DrawButton("＋"))
                {
                    AddSelectedBead(palette);
                    selectedBeadTotal = SelectedBeadTotal;
                }
                GUI.enabled = enabled;
                GUILayout.EndHorizontal();
            }
        }

        private string SpoonFilmResidueDebugText
        {
            get
            {
                if (!lastSpoonFilmResidueCount.HasValue) return null;
                int sizeKey = lastSpoonFilmSize.HasValue ? (int)lastSpoonFilmSize.Value : -1;
                return spoonFilmResidueDebugText.Get(
                    (lastSpoonFilmResidueCount.Value, sizeKey, (int)lastSpoonResidueDestination, lastSpoonNormalPouredCount),
                    static v =>
                    {
                        string residue = $"【残量デバッグ】注ぎ完了時残量 {v.residue:N0} 粒子";
                        if (v.destination == (int)SpoonResidueDestination.MixedStock)
                            return $"{residue} → 混合ストックへ回収";
                        if (v.normal <= 0)
                            return $"{residue} → 通常注ぎなしのため生成なし";
                        if (v.size < 0)
                            return $"{residue} → 下限（Standard換算 {WaxSpoonFilm.MinResidueParticles}粒子・暫定）未満のため生成なし";
                        var resolved = (WaxSheetSize)v.size;
                        string sizeLabel = $"{WaxSheetSizes.Label(resolved)}({WaxSheetSizes.DiameterMm(resolved):F0}mm)";
                        return v.destination == (int)SpoonResidueDestination.Sheet
                            ? $"{residue} → シート生成：{sizeLabel}（在庫へ追加）"
                            : $"{residue} → {sizeLabel}（在庫上限 {WaxSpoonFilmStock.Capacity}枚のため追加せず）";
                    });
            }
        }

        private void DrawSpoonPeelControls()
        {
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && CanCompleteSpoonFilm;
            if (DrawButton("注ぎ完了（残量からシート生成）")) CompleteSpoonFilm();
            GUI.enabled = enabled;
            if (SpoonFilmResidueDebugText is string residueDebug)
                DrawLabel(residueDebug, wrappedLabelStyle);
            if (DrawButton(openInventoryButtonText.Get(spoonFilmStock.Count,
                static count => $"Tab インベントリを開く（シート {count}/{WaxSpoonFilmStock.Capacity}枚）")))
                ToggleInventory();
            GUI.enabled = enabled && CanCollectSpoonPeel;
            if (DrawButton("道具でスプーンの固化蝋を削り取って混合へ")) CollectSpoonPeel();
            GUI.enabled = enabled;
        }

        private string SheetPlacementStatusText
        {
            get
            {
                if (SheetReturnBlocked)
                    return "シート配置：配置中（在庫満杯のため返却できません）";
                if (densityRenderer?.PoolFilmSheet is WaxPoolFilmPlacement pool)
                {
                    return sheetPlacementStatusText.Get((3, (int)pool.Size, pool.Consumed), static v =>
                        v.consumed
                            ? $"シート配置：押印済み（池の上の膜・{WaxSheetSizes.Label((WaxSheetSize)v.size)}）"
                            : $"シート配置：配置中（池の上の膜・{WaxSheetSizes.Label((WaxSheetSize)v.size)}）");
                }
                if (densityRenderer?.SpoonFilmSheet is WaxSpoonFilmPlacement filmSheet)
                {
                    return sheetPlacementStatusText.Get((2, (int)filmSheet.Size, false), static v =>
                        $"シート配置：配置中（注ぎの膜シート・{WaxSheetSizes.Label((WaxSheetSize)v.size)}）");
                }
                if (densityRenderer?.ThinSheet is WaxThinSheetPlacement thin)
                {
                    bool hasSize = thin.Size.HasValue;
                    WaxSheetSize activeSize = thin.Size ?? sheetSize;
                    return sheetPlacementStatusText.Get((hasSize ? 1 : 4, (int)activeSize, false), static v =>
                        v.kind == 1
                            ? $"シート配置：配置中（ペラペラ・{WaxSheetSizes.Label((WaxSheetSize)v.size)}）"
                            : "シート配置：配置中（ペラペラ）");
                }
                WaxSpoonFilm target = ActiveTargetSpoonFilm;
                if (target != null)
                {
                    return sheetPlacementStatusText.Get((5, (int)target.Size, false), static v =>
                        $"シート配置：未配置（配置対象：{WaxSheetSizes.Label((WaxSheetSize)v.size)}・Tab で選択）");
                }
                return sheetPlacementStatusText.Get((0, -1, false), static _ =>
                    "シート配置：未配置（シート在庫なし・Tab でインベントリ）");
            }
        }

        private void DrawSheetColorControls()
        {
            const int buttonsPerRow = 3;
            int selectedSheetColor = WaxParticleColor.ClampPaletteIndex(thinSheetColorIndex);
            for (int rowStart = 0; rowStart < WaxParticleColor.PaletteCount; rowStart += buttonsPerRow)
            {
                GUILayout.BeginHorizontal();
                int rowEnd = Mathf.Min(rowStart + buttonsPerRow, WaxParticleColor.PaletteCount);
                for (int i = rowStart; i < rowEnd; i++)
                {
                    string name = WaxParticleColor.PaletteName(i);
                    if (DrawButton(selectedSheetColor == i ? selectedSheetColorText.Get(name, static n => $"{n}（選択中）") : name))
                    {
                        thinSheetColorIndex = i;
                        selectedInventoryThinSheetPalette = null;
                        selectedInventoryThinSheetSlot = null;
                    }
                }
                GUILayout.EndHorizontal();
            }
        }

        private void DrawPoolFilmControls()
        {
            if (meltingMode) return;
            WaxPoolFilmPlacement placed = densityRenderer.PoolFilmSheet;
            if (placed == null && (spoonFilmStock.Count == 0 || fluid.IsSolidificationTrial
                || !HasUnpressedPouredPool)) return;

            bool enabled = GUI.enabled;
            if (placed == null)
            {
                WaxSpoonFilm target = ActiveTargetSpoonFilm;
                string sizeLabel = target != null ? WaxSheetSizes.Label(target.Size) : "なし";
                GUI.enabled = enabled && CanPlacePoolFilm;
                string label = densityRenderer.HasUnderlaySheet
                    ? "膜を池に載せる（全面・下敷き配置中は不可）"
                    : poolFilmPlaceButtonText.Get(sizeLabel, static size => $"膜を池に載せる（全面・対象：{size}／Tab で変更）");
                if (DrawButton(label)) PlacePoolFilm();
                GUI.enabled = enabled;
            }
            else if (!placed.Consumed)
            {
                DrawLabel(poolFilmPlacedText.Get(((int)placed.Size, false), static v =>
                    $"池の上の膜（全面）：{WaxSheetSizes.Label((WaxSheetSize)v.size)}（{WaxSheetSizes.DiameterMm((WaxSheetSize)v.size):F0}mm・押印で上面に反映／押印前なら戻せます）"), wrappedLabelStyle);
                GUI.enabled = enabled && CanReturnPoolFilm;
                if (DrawButton("膜を戻す")) ReturnPoolFilm();
                GUI.enabled = enabled;
            }
            else
            {
                DrawLabel(poolFilmPlacedText.Get(((int)placed.Size, true), static v =>
                    $"池の上の膜（全面）：押印済み（{WaxSheetSizes.Label((WaxSheetSize)v.size)} {WaxSheetSizes.DiameterMm((WaxSheetSize)v.size):F0}mm）"));
            }
        }

        private void DrawThinSheetControls()
        {
            DrawLabel("09-5 ペラペラとエンボスヒーター");
            WaxSpoonFilm targetFilm = ActiveTargetSpoonFilm;
            string targetSummary = targetFilm != null
                ? thinSheetTargetText.Get(((int)targetFilm.Size, targetFilm.Colors.Length), static v =>
                    $"配置対象：{WaxSheetSizes.Label((WaxSheetSize)v.size)}（{WaxSheetSizes.DiameterMm((WaxSheetSize)v.size):F0}mm・色{v.colors}種）")
                : "配置対象：なし";
            DrawLabel(targetSummary, wrappedLabelStyle);
            if (DrawButton(openInventoryButtonText.Get(spoonFilmStock.Count,
                static count => $"Tab インベントリを開く（シート {count}/{WaxSpoonFilmStock.Capacity}枚）")))
                ToggleInventory();
            bool enabled = GUI.enabled;
            int selectedSheetColor = WaxParticleColor.ClampPaletteIndex(thinSheetColorIndex);
            if (!thinSheetKitUnlocked)
            {
                DrawLabel("旧ペラペラキットは未解放です。");
                DrawSheetColorControls();
            }
            else
            {
                DrawLabel(thinSheetStockText.Get(thinSheetStock.Count, static count =>
                    $"旧ペラペラ在庫 {count}/{WaxThinSheetStock.Capacity}枚（Tab インベントリで確認）"), wrappedLabelStyle);
                DrawSheetColorControls();
                thinSheetBeads = Mathf.RoundToInt(DrawTuningSlider(thinSheetBeadsText.Get(thinSheetBeads,
                    static v => $"ビーズ {v}粒 → {v - 1}枚"), thinSheetBeads, 1f, WaxThinSheetStock.MaxBeads));
                GUI.enabled = enabled && CanMakeThinSheet;
                if (DrawButton("フッ素加工面でペラペラを作る")) TryMakeThinSheet();
                GUI.enabled = enabled;
            }
            GUI.enabled = enabled && CanAddDebugSpoonFilmSheet;
            DrawLabel(debugAddSheetText.Get(selectedSheetColor, static color =>
                $"【デバッグ】シート追加（色：{WaxParticleColor.PaletteName(color)}）"));
            GUILayout.BeginHorizontal();
            if (DrawButton("小 16mm")) AddDebugSpoonFilmSheet(WaxSheetSize.Small);
            if (DrawButton("中 22mm")) AddDebugSpoonFilmSheet(WaxSheetSize.Medium);
            if (DrawButton("大 28mm")) AddDebugSpoonFilmSheet(WaxSheetSize.Large);
            GUILayout.EndHorizontal();
            GUI.enabled = enabled;
            WaxThinSheetPlacement sheet = densityRenderer.ThinSheet;
            WaxSpoonFilmPlacement filmSheet = densityRenderer.SpoonFilmSheet;
            bool isHeating = sheet?.IsHeating ?? filmSheet?.IsHeating ?? false;
            bool readyToPress = sheet?.ReadyToPress ?? filmSheet?.ReadyToPress ?? false;
            float elapsedSeconds = sheet?.ElapsedSeconds ?? filmSheet?.ElapsedSeconds ?? 0f;
            bool hasUnderlay = densityRenderer.HasUnderlaySheet;
            if (thinSheetKitUnlocked)
            {
                GUI.enabled = enabled && CanPlaceThinSheet;
                if (DrawButton("下地にペラペラを載せる（全面）")) PlaceThinSheet();
            }
            GUI.enabled = enabled && CanPlaceSpoonFilmSheet;
            if (DrawButton("注ぎの膜シートを下地に載せる（全面）")) PlaceSpoonFilmSheet();
            GUI.enabled = enabled && CanReturnUnderlay;
            if (DrawButton("下地シートを戻す")) ReturnUnderlay();
            GUI.enabled = enabled && densityRenderer.HasUnderlaySheet && !isHeating && !readyToPress;
            if (DrawButton("エンボスヒーターで照射する")
                && (sheet?.TryStartHeating(fluid) ?? filmSheet?.TryStartHeating(fluid)) == true)
            {
                InvalidateSurfaceDetails();
                paused = false;
                accumulator = 0f;
                ShowSurfaceCoatings();
            }
            GUI.enabled = enabled && CanInstantEmbossHeatForDebug;
            if (DrawButton("【デバッグ】エンボス即時加熱（一瞬で溶融）"))
                InstantEmbossHeatForDebug();
            GUI.enabled = enabled;
            if (hasUnderlay)
            {
                DrawLabel(readyToPress ? "照射完了。Space で押印できます。"
                    : isHeating ? embossElapsedText.Get(RoundDisplayTime(elapsedSeconds), static v => $"照射中 {v:F1}秒")
                    : filmSheet != null ? "注ぎの膜シートを載せました。エンボスヒーターで温めてから押印します。"
                    : "ペラペラを載せました。エンボスヒーターで温めてから押印します。");
            }
            else if (densityRenderer.HasPoolFilm) DrawLabel("池の上に膜を載せているため、下敷きは同時に使えません。", wrappedLabelStyle);
            else if (densityRenderer.Error != null) DrawLabel(densityRenderer.Error, wrappedLabelStyle);
            else if (!fluid.HasPouredInitialState) DrawLabel("押印前の注いだ蝋に載せられます。");
        }

        private bool CanUseRimEmbossHeater => thinSheetKitUnlocked && !meltingMode && pressed && fullPressAt >= 0f
            && !releasing && !DoublePressActive && !ShowingCutBuffers && fluid.ReheatSide == 0
            && !densityRenderer.HasPlacedSheet && fluid.Count > 0;

        private void DrawEmbossHeaterControls()
        {
            DrawLabel("エンボスヒーター（フチ気泡除去）");
            if (!thinSheetKitUnlocked)
            {
                DrawLabel("エンボスヒーターは未解放です。");
                return;
            }
            bool ready = CanUseRimEmbossHeater;
            bool active = fluid.RimEmbossHeaterActive;
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && (ready || active);
            if (DrawButton(active ? "フチのエンボスヒーターを止める" : "スタンプを押したままフチに当てる"))
            {
                if (active)
                {
                    fluid.SetRimEmbossHeater(false);
                    ResetMeasurements();
                }
                else if (ready)
                {
                    fluid.SetRimEmbossHeater(true, stampOffset);
                    InvalidateSurfaceDetails();
                    paused = false;
                    accumulator = 0f;
                    ResetMeasurements();
                }
            }
            GUI.enabled = enabled;
            if (active)
            {
                DrawLabel(rimHeaterElapsedText.Get(RoundDisplayTime(fluid.RimHeaterElapsedSeconds),
                    static v => $"フチ照射中 {v:F1}秒"));
                if (fluid.RimHeaterElapsedSeconds >= 0.8f || fluid.BoilBubbleCount > 0)
                    DrawLabel("過熱警告（焦げ相当）：当てすぎるとフチが再溶融し、沸騰気泡が発生します。", wrappedLabelStyle);
            }
            else if (!ready)
            {
                DrawLabel("スタンプを押し切ったままにすると、フチに熱風を当てられます。", wrappedLabelStyle);
            }
            else
            {
                DrawLabel("フチ表面の気泡を消します。当てすぎると再溶融・沸騰します。", wrappedLabelStyle);
            }
            DrawLabel(fluid.EmbossHeaterUsed
                ? "このシールでヒーター使用済み（気泡ゲート基本 1/30）"
                : "ヒーター未使用（気泡ゲート基本 1/20）", wrappedLabelStyle);
        }

        private void DrawMixedStock()
        {
            DrawLabel(mixedStockText.Get((thinSheetStock.BatchResidueGrams, thinSheetStock.MixedGrams), static v =>
                $"混合ストック {v.mixed:F3}/{WaxThinSheetStock.MixedCapacityGrams:F0}g（ペラペラ1回分の残り {WaxBeadMelting.GramsPerBead:F1}g／累計 {v.residue:F3}g）"), wrappedLabelStyle);
        }

        private void DrawAddedGlitterChoice(WaxGlitterKind kind, string label, string selectedLabel,
            [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        {
            if (DrawButton(addedGlitterKind == kind ? selectedLabel : label, file, line)) addedGlitterKind = kind;
        }

        private void DrawGlitterReflectionControls()
        {
            float strength = densityRenderer.GlitterBrightness;
            float depth = densityRenderer.GlitterTransmissionDepth;
            float aurora = densityRenderer.GlitterAuroraShift;
            strength = DrawTuningSlider(glitterBrightnessText.Get(strength, static v => $"ラメの反射の強さ {v:F2}"), strength, 0f, 1f);
            depth = DrawTuningSlider(glitterTransmissionDepthText.Get(depth, static v => $"内部のラメが透ける深さ {v:F2} mm"),
                depth, 0f, WaxGlitter.MaxTransmissionDepth);
            aurora = DrawTuningSlider(glitterAuroraShiftText.Get(aurora, static v => $"オーロラの色変化 {v:F2}"), aurora, 0f, 1f);
            if (strength == densityRenderer.GlitterBrightness && depth == densityRenderer.GlitterTransmissionDepth
                && aurora == densityRenderer.GlitterAuroraShift) return;
            densityRenderer.GlitterBrightness = strength;
            densityRenderer.GlitterTransmissionDepth = depth;
            densityRenderer.GlitterAuroraShift = aurora;
            ResetMeasurements();
        }

        private bool CanMakeThinSheet => thinSheetKitUnlocked && thinSheetStock.CanMake(thinSheetBeads)
            && waxKindStock.CanConsume(fluid.Kind, thinSheetBeads);

        private bool TryMakeThinSheet()
        {
            if (!CanMakeThinSheet || !thinSheetStock.TryMake(thinSheetColorIndex, thinSheetBeads)) return false;
            waxKindStock.Consume(fluid.Kind, thinSheetBeads);
            return true;
        }

        private bool PrepareBeadBatch(bool useMixedStock = false)
        {
            if (beadMelting.HasBatch || !fluid.SpoonActive) return false;
            int required = useMixedStock ? fluid.BatchParticleCount : SelectedBeadTotal * fluid.PortionsPerBead;
            if (required <= 0 || required > fluid.Capacity - fluid.Count) return false;
            if (!useMixedStock && !waxKindStock.CanConsume(fluid.Kind, SelectedBeadTotal)) return false;
            WaxGlitterBlend blend = useMixedStock ? default : fluid.Kind switch
            {
                WaxKind.Runny => runnyGlitter,
                WaxKind.Tenacious => tenaciousGlitter,
                WaxKind.GlitterTenacious => glitterTenaciousBlend,
                WaxKind.Sunflower or WaxKind.GlueGun => default,
                _ => throw new System.ArgumentOutOfRangeException(nameof(fluid.Kind))
            };
            bool prepared;
            if (useMixedStock)
            {
                prepared = thinSheetStock.TryPrepareMixedBatch(beadMelting, addedGlitterKind, addedGlitterGrams, reserveReturn: true);
            }
            else
            {
                ExpandSelectedBeads(out int[] paletteIndices, out Vector2?[] emissionOrigins);
                prepared = beadMelting.AddBatch(blend, addedGlitterKind, addedGlitterGrams,
                    paletteIndices: paletteIndices, emissionOrigins: emissionOrigins);
            }
            if (!prepared) return false;
            ClearSpoonResidueRecord();
            preparedWaxKind = fluid.Kind;
            beadReturnMessage = null;
            if (!useMixedStock)
                waxKindStock.Consume(fluid.Kind, beadMelting.ActiveBeadCount);
            selectingDropPosition = false;
            meltingStage.BeginBeadDrop(beadMelting);
            escapePit = WaxEscapePit.Prepare(unchecked(++pitBatchSeed), escapePitChance);
            pouredPit = default;
            if (densityRenderer.Error == null && (blend.UnitsPerBead != Vector3Int.zero
                || (addedGlitterKind != WaxGlitterKind.None && addedGlitterGrams > 0f)))
            {
                useDensityRaymarch = true;
                surfaceMode = true;
            }
            return true;
        }

        private void ExpandSelectedBeads(out int[] paletteIndices, out Vector2?[] emissionOrigins)
        {
            int count = selectedBeads.Count;
            paletteIndices = new int[count];
            bool hasCustomOrigin = false;
            for (int i = 0; i < count; i++)
            {
                paletteIndices[i] = selectedBeads[i].palette;
                if (selectedBeads[i].origin.HasValue) hasCustomOrigin = true;
            }
            if (!hasCustomOrigin)
            {
                emissionOrigins = null;
                return;
            }
            emissionOrigins = new Vector2?[count];
            for (int i = 0; i < count; i++)
                emissionOrigins[i] = selectedBeads[i].origin;
        }

        private void DrawWaxKindButton(WaxKind kind, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        {
            string label = WaxKindLabel(kind);
            if (fluid.Kind == kind) label = selectedWaxText.Get(label, static name => $"{name}（選択中）");
            if (DrawButton(label, file, line)) SelectWaxKind(kind);
        }

        private void DrawThermalControls()
        {
            DrawLabel("05-1 温度と粘度（すべて仮設定）");
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && CanSelectWaxKind;
            GUILayout.BeginHorizontal();
            DrawWaxKindButton(WaxKind.Runny);
            DrawWaxKindButton(WaxKind.Tenacious);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            DrawWaxKindButton(WaxKind.GlitterTenacious);
            DrawWaxKindButton(WaxKind.Sunflower);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            DrawWaxKindButton(WaxKind.GlueGun);
            GUILayout.EndHorizontal();
            GUI.enabled = enabled;
            GUILayout.BeginHorizontal();
            if (DrawButton(fluid.BaseKind == WaxBaseKind.Marble ? "大理石（選択中）" : "大理石"))
                SelectBaseKind(WaxBaseKind.Marble);
            if (DrawButton(fluid.BaseKind == WaxBaseKind.SiliconeMat ? "シリコンマット（選択中）" : "シリコンマット"))
                SelectBaseKind(WaxBaseKind.SiliconeMat);
            GUILayout.EndHorizontal();
            float temperatureLimit = DrawTuningSlider(temperatureLimitText.Get(fluid.TemperatureLimit,
                static v => $"温度上限 {v:F1}℃"), fluid.TemperatureLimit, WaxThermalModel.InitialWaxTemperature,
                WaxThermalModel.MaximumTemperatureLimit);
            if (temperatureLimit != fluid.TemperatureLimit)
            {
                fluid.SetTemperatureLimit(temperatureLimit);
                beadMelting.TemperatureLimit = fluid.TemperatureLimit;
                ResetMeasurements();
            }
            if (meltingMode && WaxThermalModel.SpoonEquilibrium(fluid.TemperatureLimit) <= fluid.MeltingTemperature)
                DrawLabel("この上限では融点に届きません。温度上限を上げてください。", wrappedLabelStyle);
            DrawCoolingControls();
            if (meltingMode)
            {
                float heating = DrawTuningSlider(heatingExchangeText.Get(beadMelting.HeatingExchange,
                    static v => $"スプーン加熱速度 {v:F2}/秒"), beadMelting.HeatingExchange, 0.35f, 0.9f);
                float damping = DrawTuningSlider(spoonDampingText.Get(fluid.SpoonCorrectionDamping,
                    static v => $"粒子補正の減衰 {v:F2}"), fluid.SpoonCorrectionDamping, 0f, 1f);
                if (heating != beadMelting.HeatingExchange || damping != fluid.SpoonCorrectionDamping)
                {
                    beadMelting.HeatingExchange = heating;
                    fluid.SetSpoonCorrectionDamping(damping);
                    ResetMeasurements();
                }
            }
            float diffusion = DrawTuningSlider(colorDiffusionText.Get(fluid.ColorDiffusion,
                static v => $"色の拡散 {v:F3}/秒"), fluid.ColorDiffusion, 0f, 0.10f);
            float stirring = DrawTuningSlider(colorStirringExchangeText.Get(fluid.ColorStirringExchange,
                static v => $"撹拌時の色交換（加算） {v:F2}/秒"), fluid.ColorStirringExchange, 0f, 12f);
            if (diffusion != fluid.ColorDiffusion || stirring != fluid.ColorStirringExchange)
            {
                fluid.SetColorExchange(diffusion, stirring);
                ResetMeasurements();
            }
            float stirMixScale = SnapMixScale(DrawTuningSlider(stirMixScaleText.Get(fluid.StirMixScale,
                static v => $"スプーン内混色倍率 {v:F2}倍"), fluid.StirMixScale,
                WaxParticleColor.MinMixScale, WaxParticleColor.MaxMixScale));
            float pourMixScale = SnapMixScale(DrawTuningSlider(pourMixScaleText.Get(fluid.PourMixScale,
                static v => $"注ぎ・池混色倍率 {v:F2}倍"), fluid.PourMixScale,
                WaxParticleColor.MinMixScale, WaxParticleColor.MaxMixScale));
            if (stirMixScale != fluid.StirMixScale || pourMixScale != fluid.PourMixScale)
            {
                fluid.SetColorMixScales(stirMixScale, pourMixScale);
                ResetMeasurements();
            }
            float rodGripScale = SnapStirrerGripScale(DrawTuningSlider(rodGripScaleText.Get(fluid.RodGripScale,
                static v => $"棒の掴み倍率 {v:F2}倍"), fluid.RodGripScale,
                WaxFluidSimulation.MinStirrerGripScale, WaxFluidSimulation.MaxStirrerGripScale));
            float spatulaGripScale = SnapStirrerGripScale(DrawTuningSlider(spatulaGripScaleText.Get(fluid.SpatulaGripScale,
                static v => $"へらの掴み倍率 {v:F2}倍"), fluid.SpatulaGripScale,
                WaxFluidSimulation.MinStirrerGripScale, WaxFluidSimulation.MaxStirrerGripScale));
            if (rodGripScale != fluid.RodGripScale || spatulaGripScale != fluid.SpatulaGripScale)
            {
                fluid.SetStirrerGripScales(rodGripScale, spatulaGripScale);
                ResetMeasurements();
            }
        }

        private void DrawCoolingControls()
        {
            bool fresh = fluid.FreshPourCooling;
            float conduction = fluid.HeatConduction;
            if (DrawButton(fresh ? "注いだ後の冷却緩和（オン）" : "注いだ後の冷却緩和（オフ）"))
                fresh = !fresh;
            DrawLabel("オンにするとヘッドが近づくまで冷却を緩めます。", wrappedLabelStyle);
            GUILayout.BeginHorizontal();
            DrawLabel("粒子間熱伝導 /秒");
            if (DrawButton(conduction == 0f ? "● 0" : "0")) conduction = 0f;
            if (DrawButton(conduction == 0.5f ? "● 0.5" : "0.5")) conduction = 0.5f;
            if (DrawButton(conduction == 1f ? "● 1.0" : "1.0")) conduction = 1f;
            GUILayout.EndHorizontal();
            if (fresh != fluid.FreshPourCooling || conduction != fluid.HeatConduction)
            {
                fluid.SetHeatTransfer(fresh, conduction);
                ResetMeasurements();
            }
            float initial = DrawTuningSlider(baseInitialText.Get(fluid.BaseInitialTemperature,
                static v => $"台の初温 {v:F1}℃"), fluid.BaseInitialTemperature,
                WaxThermalModel.AmbientTemperature, WaxThermalModel.InitialWaxTemperature);
            float ratio = DrawTuningSlider(baseCapacityText.Get(fluid.BaseCapacityRatio,
                static v => $"台の熱容量（蝋1.5g比） {v:F2}倍"), fluid.BaseCapacityRatio, 0.5f, 4f);
            float cooling = DrawTuningSlider(baseCoolingText.Get(fluid.BaseCooling,
                static v => $"台の放熱 {v:F3}/秒"), fluid.BaseCooling, 0f, 0.1f);
            if (initial != fluid.BaseInitialTemperature || ratio != fluid.BaseCapacityRatio || cooling != fluid.BaseCooling)
            {
                fluid.SetBaseThermal(initial, ratio, cooling);
                ResetMeasurements();
            }
            DrawLabel("初温・台の種類を変えると台は初温に戻ります。次の仕込みへ切り替えると台の熱を引き継ぎます。", wrappedLabelStyle);
            const float minimum = WaxThermalModel.MinimumCoolingRate;
            const float maximum = WaxThermalModel.MaximumCoolingRate;
            float air = DrawTuningSlider(airCoolingText.Get(fluid.AirCooling,
                static v => $"外気に触れる蝋の冷却 {v:F2}/秒"), fluid.AirCooling, fluid.BulkCooling, maximum);
            float bulk = DrawTuningSlider(bulkCoolingText.Get(fluid.BulkCooling,
                static v => $"蝋の内部の冷却 {v:F2}/秒"), fluid.BulkCooling, minimum, air);
            float marble = DrawTuningSlider(marbleCoolingText.Get(fluid.MarbleExchange,
                static v => $"大理石との接触冷却 {v:F2}/秒"), fluid.MarbleExchange, 0f, maximum);
            float silicone = DrawTuningSlider(siliconeCoolingText.Get(fluid.SiliconeMatExchange,
                static v => $"シリコンマットとの接触冷却 {v:F2}/秒"), fluid.SiliconeMatExchange, 0f, maximum);
            float head = DrawTuningSlider(headCoolingText.Get(fluid.HeadExchange,
                static v => $"ヘッドとの接触冷却 {v:F2}/秒"), fluid.HeadExchange, 0f, maximum);
            if (air == fluid.AirCooling && bulk == fluid.BulkCooling && marble == fluid.MarbleExchange
                && silicone == fluid.SiliconeMatExchange && head == fluid.HeadExchange) return;
            fluid.SetCoolingRates(air, bulk, marble, silicone, head);
            ResetMeasurements();
        }

        private float DrawTuningSlider(string label, float value, float minimum, float maximum,
            [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        {
            GUILayout.BeginHorizontal();
            DrawLabel(label, useValueWidth: true, file: file, line: line);
            value = GUILayout.HorizontalSlider(value, minimum, maximum);
            GUILayout.EndHorizontal();
            return value;
        }

        private static float SnapMixScale(float value)
        {
            float inverseStep = Mathf.Round(1f / WaxParticleColor.MixScaleStep);
            return Mathf.Clamp(Mathf.Round(value * inverseStep) / inverseStep,
                WaxParticleColor.MinMixScale, WaxParticleColor.MaxMixScale);
        }

        private static float SnapStirrerGripScale(float value)
        {
            float inverseStep = Mathf.Round(1f / WaxFluidSimulation.StirrerGripScaleStep);
            return Mathf.Clamp(Mathf.Round(value * inverseStep) / inverseStep,
                WaxFluidSimulation.MinStirrerGripScale, WaxFluidSimulation.MaxStirrerGripScale);
        }

#if UNITY_EDITOR
        private void DrawSolidificationControls()
        {
            DrawLabel("05-2 固まり方（仮設定）");
            if (DrawButton("単色の固化蝋を用意（赤1.5g・片面試験）") && !SheetReturnBlocked
                && CancelMouldCastIfActive() && TryReturnUnmeltedBeads())
            {
                beadMelting.Reset();
                meltingMode = false;
                fluid.ResetSolidificationTrial();
                stampTiltDegrees = 0f;
                stampOffset = 0f;
                gapIndex = 0;
                grooveWidthIndex = 0;
                fluid.SetGrooveWidth(GrooveWidths[grooveWidthIndex]);
                UpdateGrooveGuide();
                ResetTrial();
                if (SurfaceDisplayError == null) surfaceMode = true;
            }
            DrawReheatButtons();
            DrawLabel("世界の中心で左右を分け、注いだ蝋だけを照射。");
            DrawLabel("片面を温める→押す→加熱を止めて再開→冷やす。");
            DrawLabel("待ち時間比較：十分／少量で、待ってから押す。");
        }
#endif

        private void DrawReheatButtons()
        {
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && !densityRenderer.HasPlacedSheet;
            GUILayout.BeginHorizontal();
            if (DrawButton(fluid.ReheatSide < 0 ? "左半分を加熱中" : "左半分を温める")) StartReheating(-1);
            if (DrawButton(fluid.ReheatSide > 0 ? "右半分を加熱中" : "右半分を温める")) StartReheating(1);
            if (DrawButton("温め直しを止める"))
            {
                fluid.SetReheating(0);
                ResetMeasurements();
            }
            GUILayout.EndHorizontal();
            GUI.enabled = enabled;
        }
    }
}
