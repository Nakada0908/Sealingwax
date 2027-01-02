using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Sealingwax.Prototype
{
    // 調合専用画面（IMGUI）。背景の作業場セットは操作せず、既存ドメインへそのまま結線する。
    public sealed partial class WaxFluidDemo
    {
        private static readonly GUILayoutOption[] BlendingExitButtonOptions = { GUILayout.Width(160f), GUILayout.Height(26f) };
        private static readonly GUILayoutOption[] BlendingLeftColumnOptions = { GUILayout.Width(460f) };
        private static readonly GUILayoutOption[] BlendingExpandWidthOptions = { GUILayout.ExpandWidth(true) };
        private static readonly GUILayoutOption[] BlendingClearButtonOptions = { GUILayout.Width(84f) };
        private static readonly GUILayoutOption[] BlendingLotsScrollOptions = { GUILayout.Height(210f) };
        private static readonly GUILayoutOption[] BlendingSelectedScrollOptions = { GUILayout.Height(76f) };
        private static readonly GUILayoutOption[] BlendingRightScrollOptions = { GUILayout.Height(552f) };
        private static readonly GUILayoutOption[] BlendingCheckButtonOptions = { GUILayout.Width(38f) };
        private static readonly GUILayoutOption[] BlendingGramStepButtonOptions = { GUILayout.Width(46f) };
        private static readonly GUILayoutOption[] BlendingGramInputOptions = { GUILayout.Width(68f) };
        private static readonly GUILayoutOption[] BlendingExecuteButtonOptions = { GUILayout.Height(30f) };
        private static readonly GUILayoutOption[] BlendingUndoClearButtonOptions = { GUILayout.Height(26f) };
        private static readonly GUILayoutOption[] BlendingPreviewSwatchOptions = { GUILayout.Width(56f), GUILayout.Height(56f) };
        private static readonly GUILayoutOption[] BlendingTargetSwatchOptions = { GUILayout.Width(40f), GUILayout.Height(40f) };
        private static readonly GUILayoutOption[] BlendingHexInputOptions = { GUILayout.Width(96f) };
        private static readonly GUILayoutOption[] BlendingActionButtonHeightOptions = { GUILayout.Height(26f) };
        private static readonly GUILayoutOption[] BlendingColorSliderLabelOptions = { GUILayout.Width(54f) };
        private static readonly GUILayoutOption[] BlendingSaveRecipeButtonOptions = { GUILayout.Width(104f) };
        private static readonly GUILayoutOption[] BlendingRecipeRowButtonOptions = { GUILayout.Width(48f) };

        private readonly WaxBlendingSession blendingSession = new();
        private readonly WaxHueRingPickerState blendingTargetPickerState = new(WaxParticleColor.Red);
        private bool cameraConfiguredForBlending;
        private WaxInventorySort blendingLotSort = WaxInventorySort.Hue;
        private readonly List<WaxLot> blendingOrderedLots = new();
        private readonly List<string> blendingLotRowLabels = new();
        private readonly List<WaxBlendingMaterialItem> blendingSelectedMaterials = new();
        private readonly List<string> blendingSelectedRowLabels = new();
        private readonly Dictionary<long, string> blendingGramInputs = new();
        private readonly PanelText<long> blendingMoneyText = new();
        private readonly PanelText<(int count, decimal grams)> blendingSelectionSummaryText = new();
        private readonly PanelText<int> blendingGuidePiecesText = new();
        private readonly PanelText<long> blendingCustomHeaderText = new();
        private readonly PanelText<int> blendingCustomPiecesText = new();
        private readonly PanelText<long> blendingCustomTotalText = new();
        private readonly PanelText<int> blendingRecipeHeaderText = new();
        private readonly PanelText<float>[] blendingColorSliderTexts = { new(), new(), new() };
        private WaxBlendingResultPreview cachedBlendingPreview;
        private string cachedBlendingNextActionLine = "";
        private Color cachedTargetStatusColor;
        private int cachedTargetStatusPieces;
        private int cachedTargetStatusUnlockedCount = -1;
        private int cachedTargetStatusLotCount = -1;
        private WaxBlendingTargetColorStatus cachedTargetColorStatus;
        private bool hasCachedTargetColorStatus;
        private WaxBlendGuideResult cachedBlendingGuide;
        private string cachedBlendingGuideClassLabel;
        private string cachedBlendingGuideDiffLabel;
        private readonly List<string> cachedBlendingGuideStepLabels = new();
        private string blendingTargetHexInput = "";
        private string blendingRecipeNameInput = "";
        private Vector2 blendingLotsScroll;
        private Vector2 blendingSelectedScroll;
        private Vector2 blendingRightScroll;

        private bool IsBlendingScreenOpen => WaxBlendingMode.IsActive(productState);

        private void SyncBlendingHexInputFromTarget()
            => blendingTargetHexInput = WaxBlendingSession.FormatHex(blendingSession.TargetColor);

        private bool TryEnterBlendingScreen()
        {
            if (productState == null || !blendingSession.TryEnter(productState)) return false;
            inventoryOpen = false;
            furnaceListOpen = false;
            listedHeads = null;
            closeView = false;
            CancelActivePointerTools();
            SetFirstPersonCursorLock(false);
            blendingGramInputs.Clear();
            cachedBlendingPreview = null;
            cachedBlendingNextActionLine = "";
            hasCachedTargetColorStatus = false;
            SyncBlendingHexInputFromTarget();
            blendingTargetPickerState.SyncFromRgb(blendingSession.TargetColor);
            if (playMode.IsSeatedFirstPerson) EnterSeatedBlendingCamera();
            cameraConfiguredForBlending = true;
            PositionCamera();
            SyncAutoHeating();
            SyncPlayCanvasUi();
            return true;
        }

        private bool TryExitBlendingScreen()
        {
            if (productState == null || !blendingSession.TryExit(productState)) return false;
            blendingGramInputs.Clear();
            blendingTargetPickerState.EndDrag();
            if (playMode.IsSeatedFirstPerson) ExitSeatedBlendingCamera();
            cameraConfiguredForBlending = false;
            PositionCamera();
            SyncAutoHeating();
            SyncPlayCanvasUi();
            return true;
        }

        private void SyncFinishTransactionId(long startTransactionId)
        {
            if (finishTransactionId >= startTransactionId && finishTransactionId < productState.NextTransactionId)
                finishTransactionId = productState.NextTransactionId;
        }

        private void DrawBlendingScreen()
        {
            EnsureInventoryResources();
            if (string.IsNullOrEmpty(blendingTargetHexInput)) SyncBlendingHexInputFromTarget();

            const float width = 960f;
            const float height = 660f;
            const float columnGap = 14f;
            float scale = Mathf.Min(1f, Mathf.Min(Screen.width / (width + 32f), Screen.height / (height + 32f)));
            Matrix4x4 previousMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f)) * previousMatrix;

            float screenW = Screen.width / scale;
            float screenH = Screen.height / scale;
            // 作業場セットが背景として見えるよう薄めのオーバーレイにとどめる。
            DrawSolidRect(new Rect(0f, 0f, screenW, screenH), new Color(0f, 0f, 0f, 0.28f));

            float x = (screenW - width) * 0.5f;
            float y = (screenH - height) * 0.5f;
            Rect windowRect = new(x, y, width, height);
            activeGuiPanelRects[0] = new Rect(x * scale, y * scale, width * scale, height * scale);
            activeGuiPanelCount = 1;

            GUI.Box(windowRect, GUIContent.none);
            GUILayout.BeginArea(new Rect(x + 16f, y + 12f, width - 32f, height - 24f));

            bool requestExit = false;
            GUILayout.BeginHorizontal();
            GUILayout.Label("調合（専用画面）", inventoryDetailTitleStyle);
            GUILayout.FlexibleSpace();
            GUILayout.Label(blendingMoneyText.Get(productState.MoneyYen, static yen => $"所持金 {yen:N0}円"),
                statusStyle, InventoryChipLabelOptions);
            GUILayout.Space(8f);
            if (GUILayout.Button("作業場へ戻る (Esc)", BlendingExitButtonOptions))
                requestExit = true;
            GUILayout.EndHorizontal();

            if (Event.current.type == EventType.Layout)
            {
                blendingSession.PruneSelection(productState);
                blendingSession.EnsureValidShape(productState);
                cachedBlendingNextActionLine = blendingSession.FormatNextAction(productState);
                blendingSession.CopySelectedMaterials(productState, blendingSelectedMaterials);
                blendingSelectedRowLabels.Clear();
                if (blendingSelectedRowLabels.Capacity < blendingSelectedMaterials.Count)
                    blendingSelectedRowLabels.Capacity = blendingSelectedMaterials.Count;
                for (int i = 0; i < blendingSelectedMaterials.Count; i++)
                    blendingSelectedRowLabels.Add(blendingSelectedMaterials[i].FormatLine());
                cachedBlendingPreview = blendingSession.TryBuildManualBlendPreview(productState, out WaxBlendingResultPreview preview)
                    ? preview
                    : null;
            }
            if (string.IsNullOrEmpty(cachedBlendingNextActionLine))
                cachedBlendingNextActionLine = blendingSession.FormatNextAction(productState);
            GUILayout.Label(cachedBlendingNextActionLine, wrappedLabelStyle);
            if (!string.IsNullOrEmpty(blendingSession.StatusMessage))
            {
                GUILayout.Label(blendingSession.StatusMessage, wrappedLabelStyle);
            }

            GUILayout.Space(6f);
            GUILayout.BeginHorizontal();

            GUILayout.BeginVertical(BlendingLeftColumnOptions);
            DrawBlendingLotsColumn();
            GUILayout.EndVertical();

            GUILayout.Space(columnGap);

            GUILayout.BeginVertical(BlendingExpandWidthOptions);
            DrawBlendingRightColumn();
            GUILayout.EndVertical();

            GUILayout.EndHorizontal();
            GUILayout.EndArea();
            GUI.matrix = previousMatrix;

            if (requestExit) TryExitBlendingScreen();
        }

        private void DrawBlendingLotsColumn()
        {
            GUILayout.Label("在庫ロットから材料を選択", statusStyle);

            GUILayout.BeginHorizontal();
            DrawBlendingSortButton("色相", "● 色相", WaxInventorySort.Hue);
            DrawBlendingSortButton("量", "● 量", WaxInventorySort.Amount);
            DrawBlendingSortButton("最近", "● 最近", WaxInventorySort.Recent);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(WaxOperationGuide.ClearBlendButtonLabel, BlendingClearButtonOptions))
            {
                blendingSession.ClearSelection();
                blendingGramInputs.Clear();
                blendingSession.StatusMessage = "選択を全部戻しました。";
            }
            GUILayout.EndHorizontal();

            // 同じフレームの Layout / Repaint 間で一覧の件数・順序を固定する。
            if (Event.current.type == EventType.Layout)
            {
                WaxInventoryQuery.SortInto(productState.Lots, blendingLotSort, blendingOrderedLots);
                blendingLotRowLabels.Clear();
                if (blendingLotRowLabels.Capacity < blendingOrderedLots.Count)
                    blendingLotRowLabels.Capacity = blendingOrderedLots.Count;
                for (int i = 0; i < blendingOrderedLots.Count; i++)
                {
                    WaxLot lot = blendingOrderedLots[i];
                    string colorName = WaxBlendingPresentation.DescribeColorName(lot.MeanColor);
                    string kindLabel = WaxBlendingPresentation.FormatKindRatios(lot.KindRatios);
                    string tags = "";
                    if (lot.GlitterUnits > 0 && lot.GlitterKind != WaxGlitterKind.None) tags += " ラメ";
                    if (lot.IsReuse) tags += " 再利用";
                    blendingLotRowLabels.Add($"#{lot.LotId} {colorName} / {MouldName(lot.ShapeId)} / {kindLabel} / {lot.AmountGrams:0.###}g{tags}");
                }
            }

            long pendingToggleLotId = 0;
            long pendingAdjustLotId = 0;
            decimal pendingAdjustDelta = 0m;
            long pendingFullLotId = 0;
            long pendingApplyLotId = 0;
            decimal pendingApplyGrams = 0m;
            bool pendingInvalidGram = false;

            blendingLotsScroll = GUILayout.BeginScrollView(blendingLotsScroll, BlendingLotsScrollOptions);
            if (blendingOrderedLots.Count == 0)
            {
                GUILayout.Label("在庫ロットがありません。", wrappedLabelStyle);
            }
            for (int i = 0; i < blendingOrderedLots.Count; i++)
            {
                WaxLot lot = blendingOrderedLots[i];
                bool selected = blendingSession.TryGetSelectedGrams(lot.LotId, out decimal selectedGrams);
                GUILayout.BeginVertical(GUI.skin.box);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(selected ? "[✓]" : "[ ]", BlendingCheckButtonOptions))
                    pendingToggleLotId = lot.LotId;
                GUILayout.Label(GetLotChip(lot.MeanColor), InventoryChipOptions);
                GUILayout.Label(blendingLotRowLabels[i], statusStyle);
                GUILayout.EndHorizontal();

                if (selected)
                {
                    if (!blendingGramInputs.TryGetValue(lot.LotId, out string gramText))
                    {
                        gramText = selectedGrams.ToString("0.###", CultureInfo.InvariantCulture);
                        blendingGramInputs[lot.LotId] = gramText;
                    }
                    GUILayout.BeginHorizontal();
                    GUILayout.Label("使用量(g)", InventoryChipLabelOptions);
                    if (GUILayout.Button("-0.3", BlendingGramStepButtonOptions))
                    {
                        pendingAdjustLotId = lot.LotId;
                        pendingAdjustDelta = -WaxBeadMelting.GramsPerBead;
                    }
                    string edited = GUILayout.TextField(gramText, 12, BlendingGramInputOptions);
                    if (edited != gramText)
                    {
                        blendingGramInputs[lot.LotId] = edited;
                    }
                    if (GUILayout.Button("反映", BlendingGramStepButtonOptions))
                    {
                        if (decimal.TryParse(edited, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture,
                            out decimal parsed) && parsed >= 0m)
                        {
                            pendingApplyLotId = lot.LotId;
                            pendingApplyGrams = parsed;
                        }
                        else
                        {
                            pendingInvalidGram = true;
                        }
                    }
                    if (GUILayout.Button("+0.3", BlendingGramStepButtonOptions))
                    {
                        pendingAdjustLotId = lot.LotId;
                        pendingAdjustDelta = WaxBeadMelting.GramsPerBead;
                    }
                    if (GUILayout.Button("全量", BlendingGramStepButtonOptions))
                        pendingFullLotId = lot.LotId;
                    GUILayout.EndHorizontal();
                }
                GUILayout.EndVertical();
            }
            GUILayout.EndScrollView();

            if (pendingToggleLotId != 0)
            {
                blendingSession.ToggleLot(productState, pendingToggleLotId);
                if (blendingSession.TryGetSelectedGrams(pendingToggleLotId, out decimal grams))
                    blendingGramInputs[pendingToggleLotId] = grams.ToString("0.###", CultureInfo.InvariantCulture);
                else
                    blendingGramInputs.Remove(pendingToggleLotId);
            }
            if (pendingAdjustLotId != 0)
            {
                blendingSession.TryAdjustLotGrams(productState, pendingAdjustLotId, pendingAdjustDelta);
                if (blendingSession.TryGetSelectedGrams(pendingAdjustLotId, out decimal grams))
                    blendingGramInputs[pendingAdjustLotId] = grams.ToString("0.###", CultureInfo.InvariantCulture);
                else
                    blendingGramInputs.Remove(pendingAdjustLotId);
            }
            if (pendingFullLotId != 0)
            {
                blendingSession.TrySelectFullLot(productState, pendingFullLotId);
                if (blendingSession.TryGetSelectedGrams(pendingFullLotId, out decimal grams))
                    blendingGramInputs[pendingFullLotId] = grams.ToString("0.###", CultureInfo.InvariantCulture);
            }
            if (pendingApplyLotId != 0)
            {
                blendingSession.TrySelectLot(productState, pendingApplyLotId, pendingApplyGrams);
                if (blendingSession.TryGetSelectedGrams(pendingApplyLotId, out decimal grams))
                    blendingGramInputs[pendingApplyLotId] = grams.ToString("0.###", CultureInfo.InvariantCulture);
                else
                    blendingGramInputs.Remove(pendingApplyLotId);
            }
            if (pendingInvalidGram)
            {
                blendingSession.StatusMessage = "使用量は0以上の数値で入力してください。";
            }

            GUILayout.Space(4f);
            // 現在の状態（項目389-1）
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label(blendingSelectionSummaryText.Get(
                (blendingSession.SelectedLotCount, blendingSession.SelectedTotalGrams),
                static v => WaxBlendingPresentation.FormatSelectedStateHeader(v.count, v.grams)),
                statusStyle);
            if (blendingSelectedMaterials.Count == 0)
            {
                GUILayout.Label("まだ材料が選ばれていません。", wrappedLabelStyle);
            }
            else
            {
                blendingSelectedScroll = GUILayout.BeginScrollView(blendingSelectedScroll, BlendingSelectedScrollOptions);
                for (int i = 0; i < blendingSelectedMaterials.Count; i++)
                {
                    GUILayout.BeginHorizontal();
                    GUILayout.Label(GetLotChip(blendingSelectedMaterials[i].Color), InventoryChipOptions);
                    GUILayout.Label(blendingSelectedRowLabels[i], wrappedLabelStyle);
                    GUILayout.EndHorizontal();
                }
                GUILayout.EndScrollView();
            }
            GUILayout.EndVertical();

            GUILayout.Label("仕上がり形状", statusStyle);
            GUILayout.BeginHorizontal();
            string pendingShapeId = null;
            for (int i = 0; i < WaxShopCatalog.AllMoulds.Count; i++)
            {
                WaxMouldDefinition mould = WaxShopCatalog.AllMoulds[i];
                if (!mould.IsDefaultOwned && !productState.OwnedMouldIds.Contains(mould.MouldId)) continue;
                string buttonLabel = blendingSession.SelectedShapeId == mould.MouldId
                    ? MouldSelectedName(mould.MouldId)
                    : MouldName(mould.MouldId);
                if (GUILayout.Button(buttonLabel))
                    pendingShapeId = mould.MouldId;
            }
            GUILayout.EndHorizontal();
            if (pendingShapeId != null) blendingSession.TrySetShape(productState, pendingShapeId);

            // 仕上がり予測＋確定と取り消し（項目389-2 / 389-4）
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.BeginHorizontal();
            Color previewSwatch = cachedBlendingPreview != null ? cachedBlendingPreview.PredictedColor : new Color(0.18f, 0.18f, 0.2f, 1f);
            DrawBlendingLargeSwatch(previewSwatch, BlendingPreviewSwatchOptions);
            GUILayout.Space(8f);
            GUILayout.BeginVertical();
            if (cachedBlendingPreview != null)
            {
                GUILayout.Label($"{cachedBlendingPreview.ColorName}（{cachedBlendingPreview.HexCode}）", inventoryDetailTitleStyle);
                GUILayout.Label(cachedBlendingPreview.GamutLabel, wrappedLabelStyle);
                GUILayout.Label(cachedBlendingPreview.ConfirmResultLine, wrappedLabelStyle);
            }
            else
            {
                GUILayout.Label("未選択", inventoryDetailTitleStyle);
                GUILayout.Label(WaxBlendingPresentation.FormatEmptyResultLine(), wrappedLabelStyle);
            }
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            bool previousEnabled = GUI.enabled;
            GUI.enabled = previousEnabled && blendingSession.CanExecuteManualBlend(productState);
            if (GUILayout.Button(WaxOperationGuide.ExecuteBlendButtonLabel, BlendingExecuteButtonOptions))
            {
                TryExecuteManualBlendFromUi();
            }
            GUILayout.BeginHorizontal();
            GUI.enabled = previousEnabled && blendingSession.CanUndoLastSelection;
            if (GUILayout.Button(WaxOperationGuide.UndoLastBlendButtonLabel, BlendingUndoClearButtonOptions))
            {
                if (blendingSession.TryUndoLastSelection(out long removedLotId))
                {
                    blendingGramInputs.Remove(removedLotId);
                    blendingSession.StatusMessage = $"直前の材料（#{removedLotId}）を取り消しました。";
                }
            }
            GUI.enabled = previousEnabled && blendingSession.SelectedLotCount > 0;
            if (GUILayout.Button(WaxOperationGuide.ClearBlendButtonLabel, BlendingUndoClearButtonOptions))
            {
                blendingSession.ClearSelection();
                blendingGramInputs.Clear();
                blendingSession.StatusMessage = "選択を全部戻しました。";
            }
            GUILayout.EndHorizontal();
            GUI.enabled = previousEnabled;
            GUILayout.EndVertical();
        }

        private bool TryExecuteManualBlendFromUi()
        {
            if (productState == null || !blendingSession.CanExecuteManualBlend(productState))
                return false;
            long startId = productState.NextTransactionId;
            if (blendingSession.TryExecuteManualBlend(productState, productTransactions, out long resultLotId))
            {
                SyncFinishTransactionId(startId);
                blendingGramInputs.Clear();
                WaxLot created = productState.FindLot(resultLotId);
                blendingSession.StatusMessage = created != null
                    ? $"調合完了：ロット #{resultLotId}（{created.AmountGrams:0.###}g / {MouldName(created.ShapeId)}）"
                    : $"調合完了：ロット #{resultLotId}";
                SyncPlayCanvasUi();
                return true;
            }
            blendingSession.StatusMessage = "調合を実行できませんでした。選択内容と残量を確認してください。";
            SyncPlayCanvasUi();
            return false;
        }

        private void DrawBlendingSortButton(string label, string selectedLabel, WaxInventorySort mode)
        {
            if (GUILayout.Button(blendingLotSort == mode ? selectedLabel : label, LotSortButtonOptions))
                blendingLotSort = mode;
        }

        private void DrawBlendingRightColumn()
        {
            blendingRightScroll = GUILayout.BeginScrollView(blendingRightScroll, BlendingRightScrollOptions);

            DrawBlendingGuideSection();
            GUILayout.Space(10f);
            DrawBlendingCustomColourSection();
            GUILayout.Space(10f);
            DrawBlendingRecipeSection();

            GUILayout.EndScrollView();
        }

        private void DrawBlendingGuideSection()
        {
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label("目標色とガイド", statusStyle);

            Color target = blendingSession.TargetColor;
            EnsureBlendingTargetStatusCache(target);
            GUILayout.BeginHorizontal();
            DrawBlendingLargeSwatch(target, BlendingTargetSwatchOptions);
            GUILayout.Space(6f);
            GUILayout.BeginVertical();
            if (hasCachedTargetColorStatus)
            {
                GUILayout.Label($"{cachedTargetColorStatus.ColorName}（{cachedTargetColorStatus.HexCode}）", statusStyle);
                GUILayout.Label(cachedTargetColorStatus.GamutLabel, wrappedLabelStyle);
            }
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label("色コード", InventoryChipLabelOptions);
            blendingTargetHexInput = GUILayout.TextField(blendingTargetHexInput, 10, BlendingHexInputOptions);
            if (GUILayout.Button("色コード適用", BlendingHexInputOptions))
            {
                if (blendingSession.TrySetTargetColorFromHex(blendingTargetHexInput))
                {
                    SyncBlendingHexInputFromTarget();
                    blendingTargetPickerState.SyncFromRgb(blendingSession.TargetColor);
                    blendingSession.StatusMessage = "目標色を更新しました。";
                }
                else
                {
                    blendingSession.StatusMessage = "色コードは #RRGGBB または RRGGBB で入力してください。";
                }
            }
            GUILayout.EndHorizontal();

            blendingTargetPickerState.SyncFromRgb(blendingSession.TargetColor);
            if (hueRingPicker.Draw(blendingTargetPickerState, labelStyle: GUI.skin.label))
            {
                if (blendingSession.TrySetTargetColor(blendingTargetPickerState.CurrentColor))
                    SyncBlendingHexInputFromTarget();
            }

            float r = DrawBlendingColorSlider(0, target.r);
            float g = DrawBlendingColorSlider(1, target.g);
            float b = DrawBlendingColorSlider(2, target.b);
            if (r != target.r || g != target.g || b != target.b)
            {
                if (blendingSession.TrySetTargetColor(new Color(r, g, b, 1f)))
                {
                    SyncBlendingHexInputFromTarget();
                    blendingTargetPickerState.SyncFromRgb(blendingSession.TargetColor);
                }
            }

            GUILayout.BeginHorizontal();
            GUILayout.Label(blendingGuidePiecesText.Get(blendingSession.GuidePieces,
                static pieces => $"目標粒数：{pieces}粒（{pieces * WaxBeadMelting.GramsPerBead:0.#}g）"),
                statusStyle);
            if (GUILayout.Button("-1", BlendingCheckButtonOptions))
                blendingSession.SetGuidePieces(blendingSession.GuidePieces - 1);
            if (GUILayout.Button("+1", BlendingCheckButtonOptions))
                blendingSession.SetGuidePieces(blendingSession.GuidePieces + 1);
            GUILayout.EndHorizontal();

            if (GUILayout.Button("ガイド計算", BlendingActionButtonHeightOptions))
            {
                blendingSession.StatusMessage = blendingSession.TryRefreshGuide(productState)
                    ? "ガイドを計算しました。"
                    : "ガイドを計算できませんでした。目標色と粒数を確認してください。";
            }

            WaxBlendGuideResult guide = blendingSession.LastGuide;
            if (guide != null)
            {
                EnsureBlendingGuideCache(guide);
                GUILayout.Space(4f);
                GUILayout.Label(cachedBlendingGuideClassLabel, statusStyle);
                GUILayout.BeginHorizontal();
                GUILayout.Label(GetLotChip(guide.PredictedColour), InventoryChipOptions);
                GUILayout.Label(cachedBlendingGuideDiffLabel, wrappedLabelStyle);
                GUILayout.EndHorizontal();

                for (int i = 0; i < cachedBlendingGuideStepLabels.Count; i++)
                    GUILayout.Label(cachedBlendingGuideStepLabels[i], wrappedLabelStyle);

                GUILayout.BeginHorizontal();
                if (GUILayout.Button("在庫分を選択へ反映"))
                {
                    if (blendingSession.TryApplyGuideStockToSelection(productState))
                    {
                        blendingGramInputs.Clear();
                        blendingSession.StatusMessage = "ガイドの在庫分を選択へ反映しました。";
                    }
                    else
                    {
                        blendingSession.StatusMessage = "反映できる在庫ステップがありません。";
                    }
                }
                if (GUILayout.Button("ガイド通りに調合実行"))
                {
                    long startId = productState.NextTransactionId;
                    if (blendingSession.TryExecuteGuide(productState, productTransactions, out long resultLotId))
                    {
                        SyncFinishTransactionId(startId);
                        blendingGramInputs.Clear();
                        WaxLot created = productState.FindLot(resultLotId);
                        blendingSession.StatusMessage = created != null
                            ? $"ガイド調合完了：ロット #{resultLotId}（{created.AmountGrams:0.###}g）"
                            : $"ガイド調合完了：ロット #{resultLotId}";
                    }
                    else
                    {
                        blendingSession.StatusMessage = "ガイド調合に失敗しました。残高・在庫・解放色を確認してください。";
                    }
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.EndVertical();
        }

        private void DrawBlendingLargeSwatch(Color linearColor, GUILayoutOption[] options)
        {
            Rect swatchRect = GUILayoutUtility.GetRect(GUIContent.none, GUIStyle.none, options);
            DrawSolidRect(swatchRect, new Color(0.85f, 0.78f, 0.62f, 0.85f));
            Rect inner = new(swatchRect.x + 2f, swatchRect.y + 2f, swatchRect.width - 4f, swatchRect.height - 4f);
            Color srgb = linearColor.gamma;
            srgb.a = 1f;
            DrawSolidRect(inner, srgb);
        }

        private void EnsureBlendingTargetStatusCache(Color target)
        {
            int unlockedCount = productState != null ? productState.UnlockedColourIds.Count : 0;
            int lotCount = productState != null ? productState.Lots.Count : 0;
            if (hasCachedTargetColorStatus
                && cachedTargetStatusColor == target
                && cachedTargetStatusPieces == blendingSession.GuidePieces
                && cachedTargetStatusUnlockedCount == unlockedCount
                && cachedTargetStatusLotCount == lotCount)
            {
                return;
            }
            cachedTargetStatusColor = target;
            cachedTargetStatusPieces = blendingSession.GuidePieces;
            cachedTargetStatusUnlockedCount = unlockedCount;
            cachedTargetStatusLotCount = lotCount;
            hasCachedTargetColorStatus = blendingSession.TryEvaluateTargetColorStatus(productState, out cachedTargetColorStatus);
        }

        private void EnsureBlendingGuideCache(WaxBlendGuideResult guide)
        {
            if (ReferenceEquals(cachedBlendingGuide, guide)) return;
            cachedBlendingGuide = guide;
            cachedBlendingGuideClassLabel = guide.Class switch
            {
                WaxGuideClass.MakeableWithStock => "判定：在庫のみで調合可能",
                WaxGuideClass.NeedsPurchase => "判定：不足色の購入が必要",
                WaxGuideClass.IntegerInexact => "判定：粒数丸めにより色差あり",
                _ => "判定：現在の素材では到達範囲外",
            };
            cachedBlendingGuideDiffLabel = $"予測色 / 色差 {guide.ColourDifference:F4}";
            cachedBlendingGuideStepLabels.Clear();
            if (guide.Steps == null) return;
            for (int i = 0; i < guide.Steps.Count; i++)
            {
                WaxGuideStep step = guide.Steps[i];
                if (step.LotId > 0)
                {
                    cachedBlendingGuideStepLabels.Add($"・在庫 #{step.LotId}：{step.Pieces}粒（{step.Grams:0.###}g）");
                }
                else
                {
                    WaxShopCatalog.Sku sku = WaxShopCatalog.Find(step.ColourId);
                    string colourName = sku != null ? WaxParticleColor.PaletteName(sku.PaletteIndex) : step.ColourId;
                    long? price = WaxShopPurchase.PriceForPieces(step.ColourId, step.Pieces);
                    string priceText = price.HasValue ? $"{price.Value:N0}円" : "価格不明";
                    cachedBlendingGuideStepLabels.Add($"・購入 {colourName}：{step.Pieces}粒（{priceText}）");
                }
            }
        }

        private float DrawBlendingColorSlider(int channelIndex, float value)
        {
            GUILayout.BeginHorizontal();
            string text = channelIndex switch
            {
                0 => blendingColorSliderTexts[0].Get(value, static v => $"R {v:F2}"),
                1 => blendingColorSliderTexts[1].Get(value, static v => $"G {v:F2}"),
                _ => blendingColorSliderTexts[2].Get(value, static v => $"B {v:F2}"),
            };
            GUILayout.Label(text, BlendingColorSliderLabelOptions);
            float next = GUILayout.HorizontalSlider(value, 0f, 1f);
            GUILayout.EndHorizontal();
            return next;
        }

        private void DrawBlendingCustomColourSection()
        {
            GUILayout.BeginVertical(GUI.skin.box);
            long unitPrice = WaxCustomColourPurchase.PriceYenPerPiece;
            GUILayout.Label(blendingCustomHeaderText.Get(unitPrice,
                static price => $"特注色の購入（目標色・1粒 {price:N0}円）"), statusStyle);
            GUILayout.BeginHorizontal();
            GUILayout.Label(blendingCustomPiecesText.Get(blendingSession.CustomColourPieces,
                static pieces => $"粒数：{pieces}粒"), statusStyle);
            if (GUILayout.Button("-1", BlendingCheckButtonOptions))
                blendingSession.SetCustomColourPieces(blendingSession.CustomColourPieces - 1);
            if (GUILayout.Button("+1", BlendingCheckButtonOptions))
                blendingSession.SetCustomColourPieces(blendingSession.CustomColourPieces + 1);
            GUILayout.EndHorizontal();

            long totalYen = unitPrice * blendingSession.CustomColourPieces;
            bool previousEnabled = GUI.enabled;
            GUI.enabled = previousEnabled && blendingSession.CanBuyCustomColour(productState);
            if (GUILayout.Button(blendingCustomTotalText.Get(totalYen,
                static total => $"特注色を購入（{total:N0}円）"), BlendingActionButtonHeightOptions))
            {
                long startId = productState.NextTransactionId;
                if (blendingSession.TryBuyCustomColour(productState, productTransactions))
                {
                    SyncFinishTransactionId(startId);
                    blendingSession.StatusMessage = $"特注色を {blendingSession.CustomColourPieces}粒 購入しました。";
                }
                else
                {
                    blendingSession.StatusMessage = "特注色を購入できませんでした。色と残高を確認してください。";
                }
            }
            GUI.enabled = previousEnabled;
            GUILayout.EndVertical();
        }

        private void DrawBlendingRecipeSection()
        {
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label(blendingRecipeHeaderText.Get(productState.Recipes.Count,
                static count => $"レシピ（{count}/{WaxRecipeBook.MaxRecipes}）"), statusStyle);

            GUILayout.BeginHorizontal();
            blendingRecipeNameInput = GUILayout.TextField(blendingRecipeNameInput, 24);
            if (GUILayout.Button("目標色を保存", BlendingSaveRecipeButtonOptions))
            {
                long startId = productState.NextTransactionId;
                if (blendingSession.TrySaveRecipe(productState, productTransactions, blendingRecipeNameInput))
                {
                    SyncFinishTransactionId(startId);
                    blendingSession.StatusMessage = $"レシピ「{blendingRecipeNameInput}」を保存しました。";
                    blendingRecipeNameInput = "";
                }
                else
                {
                    blendingSession.StatusMessage = "レシピを保存できませんでした。名前・上限件数・目標色を確認してください。";
                }
            }
            GUILayout.EndHorizontal();

            int pendingApplyIndex = -1;
            int pendingDeleteIndex = -1;
            for (int i = 0; i < productState.Recipes.Count; i++)
            {
                WaxRecipe recipe = productState.Recipes[i];
                Color swatch = recipe.ParticleCount > 0
                    ? recipe.ColourTotals.MeanColor(recipe.ParticleCount)
                    : Color.black;
                GUILayout.BeginHorizontal();
                GUILayout.Label(GetLotChip(swatch), InventoryChipOptions);
                GUILayout.Label(recipe.Name, statusStyle);
                if (GUILayout.Button("呼出", BlendingRecipeRowButtonOptions)) pendingApplyIndex = i;
                if (GUILayout.Button("削除", BlendingRecipeRowButtonOptions)) pendingDeleteIndex = i;
                GUILayout.EndHorizontal();
            }

            if (pendingApplyIndex >= 0)
            {
                if (blendingSession.TryApplyRecipe(productState, pendingApplyIndex))
                {
                    SyncBlendingHexInputFromTarget();
                    blendingTargetPickerState.SyncFromRgb(blendingSession.TargetColor);
                    blendingSession.StatusMessage = $"レシピ「{productState.Recipes[pendingApplyIndex].Name}」を呼び出しました。";
                }
                else
                {
                    blendingSession.StatusMessage = "レシピを呼び出せませんでした。";
                }
            }
            if (pendingDeleteIndex >= 0)
            {
                long startId = productState.NextTransactionId;
                if (blendingSession.TryDeleteRecipe(productState, productTransactions, pendingDeleteIndex))
                {
                    SyncFinishTransactionId(startId);
                    blendingSession.StatusMessage = "レシピを削除しました。";
                }
                else
                {
                    blendingSession.StatusMessage = "レシピを削除できませんでした。";
                }
            }
            GUILayout.EndVertical();
        }
    }
}
