using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Sealingwax.Prototype
{
    // 調合専用画面（IMGUI）。背景の作業場セットは操作せず、既存ドメインへそのまま結線する。
    public sealed partial class WaxFluidDemo
    {
        private readonly WaxBlendingSession blendingSession = new();
        private readonly WaxHueRingPickerState blendingTargetPickerState = new(WaxParticleColor.Red);
        private bool cameraConfiguredForBlending;
        private WaxInventorySort blendingLotSort = WaxInventorySort.Hue;
        private readonly List<WaxLot> blendingOrderedLots = new();
        private readonly Dictionary<long, string> blendingGramInputs = new();
        private string blendingTargetHexInput = "";
        private string blendingRecipeNameInput = "";
        private Vector2 blendingLotsScroll;
        private Vector2 blendingRightScroll;
        private GUIContent blendingGuideContent;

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
            SyncBlendingHexInputFromTarget();
            blendingTargetPickerState.SyncFromRgb(blendingSession.TargetColor);
            if (playMode.IsSeatedFirstPerson) EnterSeatedBlendingCamera();
            cameraConfiguredForBlending = true;
            PositionCamera();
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
            const float leftWidth = 460f;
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
            GUILayout.Label($"所持金 {productState.MoneyYen:N0}円", statusStyle, InventoryChipLabelOptions);
            GUILayout.Space(8f);
            if (GUILayout.Button("作業場へ戻る (Esc)", GUILayout.Width(160f), GUILayout.Height(26f)))
                requestExit = true;
            GUILayout.EndHorizontal();

            blendingGuideContent ??= new GUIContent(WaxOperationGuide.FormatAtelierNextAction(WaxAtelierGuideState.Blending));
            GUILayout.Label(blendingGuideContent, wrappedLabelStyle);
            if (!string.IsNullOrEmpty(blendingSession.StatusMessage))
            {
                GUILayout.Label(blendingSession.StatusMessage, wrappedLabelStyle);
            }

            GUILayout.Space(6f);
            GUILayout.BeginHorizontal();

            GUILayout.BeginVertical(GUILayout.Width(leftWidth));
            DrawBlendingLotsColumn();
            GUILayout.EndVertical();

            GUILayout.Space(columnGap);

            GUILayout.BeginVertical(GUILayout.ExpandWidth(true));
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
            DrawBlendingSortButton("色相", WaxInventorySort.Hue);
            DrawBlendingSortButton("量", WaxInventorySort.Amount);
            DrawBlendingSortButton("最近", WaxInventorySort.Recent);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("選択クリア", GUILayout.Width(84f)))
            {
                blendingSession.ClearSelection();
                blendingGramInputs.Clear();
                blendingSession.StatusMessage = "選択をクリアしました。";
            }
            GUILayout.EndHorizontal();

            // 同じフレームの Layout / Repaint 間で一覧の件数・順序を固定する。
            if (Event.current.type == EventType.Layout)
            {
                blendingSession.PruneSelection(productState);
                WaxInventoryQuery.SortInto(productState.Lots, blendingLotSort, blendingOrderedLots);
            }

            long pendingToggleLotId = 0;
            long pendingAdjustLotId = 0;
            decimal pendingAdjustDelta = 0m;
            long pendingFullLotId = 0;
            long pendingApplyLotId = 0;
            decimal pendingApplyGrams = 0m;
            bool pendingInvalidGram = false;

            blendingLotsScroll = GUILayout.BeginScrollView(blendingLotsScroll, GUILayout.Height(380f));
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
                if (GUILayout.Button(selected ? "[✓]" : "[ ]", GUILayout.Width(38f)))
                    pendingToggleLotId = lot.LotId;
                GUILayout.Label(GetLotChip(lot.MeanColor), InventoryChipOptions);
                string tags = "";
                if (lot.GlitterUnits > 0 && lot.GlitterKind != WaxGlitterKind.None) tags += " ラメ";
                if (lot.IsReuse) tags += " 再利用";
                GUILayout.Label($"#{lot.LotId} {MouldName(lot.ShapeId)} {lot.AmountGrams:0.###}g{tags}", statusStyle);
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
                    if (GUILayout.Button("-0.3", GUILayout.Width(46f)))
                    {
                        pendingAdjustLotId = lot.LotId;
                        pendingAdjustDelta = -WaxBeadMelting.GramsPerBead;
                    }
                    string edited = GUILayout.TextField(gramText, 12, GUILayout.Width(68f));
                    if (edited != gramText)
                    {
                        blendingGramInputs[lot.LotId] = edited;
                    }
                    if (GUILayout.Button("反映", GUILayout.Width(46f)))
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
                    if (GUILayout.Button("+0.3", GUILayout.Width(46f)))
                    {
                        pendingAdjustLotId = lot.LotId;
                        pendingAdjustDelta = WaxBeadMelting.GramsPerBead;
                    }
                    if (GUILayout.Button("全量", GUILayout.Width(46f)))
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
            GUILayout.Label($"選択中：{blendingSession.SelectedLotCount}ロット / 合計 {blendingSession.SelectedTotalGrams:0.###}g",
                statusStyle);

            GUILayout.Label("仕上がり形状", statusStyle);
            GUILayout.BeginHorizontal();
            string pendingShapeId = null;
            for (int i = 0; i < WaxShopCatalog.AllMoulds.Count; i++)
            {
                WaxMouldDefinition mould = WaxShopCatalog.AllMoulds[i];
                if (!mould.IsDefaultOwned && !productState.OwnedMouldIds.Contains(mould.MouldId)) continue;
                string label = MouldName(mould.MouldId);
                if (GUILayout.Button(blendingSession.SelectedShapeId == mould.MouldId ? $"【{label}】" : label))
                    pendingShapeId = mould.MouldId;
            }
            GUILayout.EndHorizontal();
            if (pendingShapeId != null) blendingSession.TrySetShape(productState, pendingShapeId);

            GUILayout.Space(4f);
            bool previousEnabled = GUI.enabled;
            GUI.enabled = previousEnabled && blendingSession.CanExecuteManualBlend(productState);
            if (GUILayout.Button(WaxOperationGuide.ExecuteBlendButtonLabel, GUILayout.Height(30f)))
            {
                long startId = productState.NextTransactionId;
                if (blendingSession.TryExecuteManualBlend(productState, productTransactions, out long resultLotId))
                {
                    SyncFinishTransactionId(startId);
                    blendingGramInputs.Clear();
                    WaxLot created = productState.FindLot(resultLotId);
                    blendingSession.StatusMessage = created != null
                        ? $"調合完了：ロット #{resultLotId}（{created.AmountGrams:0.###}g / {MouldName(created.ShapeId)}）"
                        : $"調合完了：ロット #{resultLotId}";
                }
                else
                {
                    blendingSession.StatusMessage = "調合を実行できませんでした。選択内容と残量を確認してください。";
                }
            }
            GUI.enabled = previousEnabled;
        }

        private void DrawBlendingSortButton(string label, WaxInventorySort mode)
        {
            if (GUILayout.Button(blendingLotSort == mode ? $"● {label}" : label, LotSortButtonOptions))
                blendingLotSort = mode;
        }

        private void DrawBlendingRightColumn()
        {
            blendingRightScroll = GUILayout.BeginScrollView(blendingRightScroll, GUILayout.Height(552f));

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
            GUILayout.BeginHorizontal();
            GUILayout.Label(GetLotChip(target), InventoryChipOptions);
            GUILayout.Label("色コード", InventoryChipLabelOptions);
            blendingTargetHexInput = GUILayout.TextField(blendingTargetHexInput, 10, GUILayout.Width(96f));
            if (GUILayout.Button("色コード適用", GUILayout.Width(96f)))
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

            float r = DrawBlendingColorSlider("R", target.r);
            float g = DrawBlendingColorSlider("G", target.g);
            float b = DrawBlendingColorSlider("B", target.b);
            if (r != target.r || g != target.g || b != target.b)
            {
                if (blendingSession.TrySetTargetColor(new Color(r, g, b, 1f)))
                {
                    SyncBlendingHexInputFromTarget();
                    blendingTargetPickerState.SyncFromRgb(blendingSession.TargetColor);
                }
            }

            GUILayout.BeginHorizontal();
            GUILayout.Label($"目標粒数：{blendingSession.GuidePieces}粒（{blendingSession.GuidePieces * WaxBeadMelting.GramsPerBead:0.#}g）",
                statusStyle);
            if (GUILayout.Button("-1", GUILayout.Width(38f)))
                blendingSession.SetGuidePieces(blendingSession.GuidePieces - 1);
            if (GUILayout.Button("+1", GUILayout.Width(38f)))
                blendingSession.SetGuidePieces(blendingSession.GuidePieces + 1);
            GUILayout.EndHorizontal();

            if (GUILayout.Button("ガイド計算", GUILayout.Height(26f)))
            {
                blendingSession.StatusMessage = blendingSession.TryRefreshGuide(productState)
                    ? "ガイドを計算しました。"
                    : "ガイドを計算できませんでした。目標色と粒数を確認してください。";
            }

            WaxBlendGuideResult guide = blendingSession.LastGuide;
            if (guide != null)
            {
                GUILayout.Space(4f);
                string classLabel = guide.Class switch
                {
                    WaxGuideClass.MakeableWithStock => "判定：在庫のみで調合可能",
                    WaxGuideClass.NeedsPurchase => "判定：不足色の購入が必要",
                    WaxGuideClass.IntegerInexact => "判定：粒数丸めにより色差あり",
                    _ => "判定：現在の素材では到達範囲外",
                };
                GUILayout.Label(classLabel, statusStyle);
                GUILayout.BeginHorizontal();
                GUILayout.Label(GetLotChip(guide.PredictedColour), InventoryChipOptions);
                GUILayout.Label($"予測色 / 色差 {guide.ColourDifference:F4}", wrappedLabelStyle);
                GUILayout.EndHorizontal();

                if (guide.Steps != null)
                {
                    for (int i = 0; i < guide.Steps.Count; i++)
                    {
                        WaxGuideStep step = guide.Steps[i];
                        if (step.LotId > 0)
                        {
                            GUILayout.Label($"・在庫 #{step.LotId}：{step.Pieces}粒（{step.Grams:0.###}g）", wrappedLabelStyle);
                        }
                        else
                        {
                            WaxShopCatalog.Sku sku = WaxShopCatalog.Find(step.ColourId);
                            string colourName = sku != null ? WaxParticleColor.PaletteName(sku.PaletteIndex) : step.ColourId;
                            long? price = WaxShopPurchase.PriceFor(step.ColourId, step.Pieces);
                            string priceText = price.HasValue ? $"{price.Value:N0}円" : "価格不明";
                            GUILayout.Label($"・購入 {colourName}：{step.Pieces}粒（{priceText}）", wrappedLabelStyle);
                        }
                    }
                }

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

        private float DrawBlendingColorSlider(string label, float value)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label($"{label} {value:F2}", GUILayout.Width(54f));
            float next = GUILayout.HorizontalSlider(value, 0f, 1f);
            GUILayout.EndHorizontal();
            return next;
        }

        private void DrawBlendingCustomColourSection()
        {
            GUILayout.BeginVertical(GUI.skin.box);
            long unitPrice = WaxCustomColourPurchase.PriceYenPerPiece;
            GUILayout.Label($"特注色の購入（目標色・1粒 {unitPrice:N0}円）", statusStyle);
            GUILayout.BeginHorizontal();
            GUILayout.Label($"粒数：{blendingSession.CustomColourPieces}粒", statusStyle);
            if (GUILayout.Button("-1", GUILayout.Width(38f)))
                blendingSession.SetCustomColourPieces(blendingSession.CustomColourPieces - 1);
            if (GUILayout.Button("+1", GUILayout.Width(38f)))
                blendingSession.SetCustomColourPieces(blendingSession.CustomColourPieces + 1);
            GUILayout.EndHorizontal();

            long totalYen = unitPrice * blendingSession.CustomColourPieces;
            bool previousEnabled = GUI.enabled;
            GUI.enabled = previousEnabled && blendingSession.CanBuyCustomColour(productState);
            if (GUILayout.Button($"特注色を購入（{totalYen:N0}円）", GUILayout.Height(26f)))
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
            GUILayout.Label($"レシピ（{productState.Recipes.Count}/{WaxRecipeBook.MaxRecipes}）", statusStyle);

            GUILayout.BeginHorizontal();
            blendingRecipeNameInput = GUILayout.TextField(blendingRecipeNameInput, 24);
            if (GUILayout.Button("目標色を保存", GUILayout.Width(104f)))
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
                if (GUILayout.Button("呼出", GUILayout.Width(48f))) pendingApplyIndex = i;
                if (GUILayout.Button("削除", GUILayout.Width(48f))) pendingDeleteIndex = i;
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
