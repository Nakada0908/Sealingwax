using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Sealingwax.Prototype
{
    public sealed partial class WaxFluidDemo
    {
        private static readonly WaxModelCategory[] EncyclopediaCategories =
            (WaxModelCategory[])Enum.GetValues(typeof(WaxModelCategory));
        private static readonly GUIContent[] EncyclopediaTabs = EncyclopediaCategories
            .Select(category => new GUIContent(WaxModelCatalog.CategoryLabel(category)))
            .Prepend(new GUIContent("全部")).ToArray();
        private static readonly GUILayoutOption[] EncyclopediaExpandWidthOptions = { GUILayout.ExpandWidth(true) };
        private const float EncyclopediaScrollHeight = 410f;
        private static readonly GUILayoutOption[] EncyclopediaScrollOptions = { GUILayout.Height(EncyclopediaScrollHeight) };
        private static readonly GUILayoutOption[] EncyclopediaCellOptions =
            { GUILayout.Width(WaxIconGrid.EncyclopediaCellWidth), GUILayout.Height(WaxIconGrid.EncyclopediaCellHeight) };
        private static readonly GUILayoutOption[] EncyclopediaPreviewButtonOptions = { GUILayout.Width(88f), GUILayout.Height(24f) };
        private static readonly GUILayoutOption[] EncyclopediaPreviewCloseButtonOptions = { GUILayout.Width(140f), GUILayout.Height(32f) };

        private bool encyclopediaOpen;
        private WaxModelEncyclopedia encyclopedia;
        private WaxEncyclopediaPreviewSession encyclopediaPreview;
        private int encyclopediaPreviewRequestId;
        private bool draggingEncyclopediaPreview;
        private Rect lastEncyclopediaPreviewBarRect;
        private GUIStyle encyclopediaPreviewCenteredStyle;
        private GUIContent encyclopediaPreviewErrorContent;
        private GUIContent encyclopediaPreviewTitleContent;
        private bool IsEncyclopediaPreviewActive => encyclopediaPreview != null && encyclopediaPreview.IsActive;
        private Vector2 encyclopediaScroll;
        private readonly Dictionary<int, GUIContent> encyclopediaCellContentCache = new();
        private readonly List<WaxEncyclopediaGridItem> encyclopediaGridItems = new();
        private IReadOnlyList<WaxModelEntry> cachedEncyclopediaResults;
        private GUIContent encyclopediaCountContent;
        private WaxModelEntry displayedEntry;
        private Texture2D encyclopediaThumbnail;
        private GUIContent encyclopediaDetailHeader;
        private GUIContent encyclopediaDetailSeries;
        private GUIContent encyclopediaDetailName;
        private GUIContent encyclopediaDetailSize;
        private GUIContent encyclopediaDetailGlb;

        private void ToggleEncyclopedia()
        {
            encyclopediaOpen = !encyclopediaOpen;
            GUI.FocusControl(null);
            if (encyclopediaOpen)
            {
                encyclopedia ??= new WaxModelEncyclopedia();
                CancelActivePointerTools();
            }
            else
            {
                CancelEncyclopediaPreviewImmediate();
                ClearEncyclopediaDetail();
            }
        }

        private void DrawEncyclopediaPanel()
        {
            GUILayout.Label("図鑑", statusStyle);
            GUILayout.BeginHorizontal();
            GUILayout.Label("シリーズ名・ピース名");
            string query = GUILayout.TextField(encyclopedia.Query, EncyclopediaExpandWidthOptions);
            if (GUILayout.Button("×", HeadClearButtonOptions)) query = "";
            GUILayout.EndHorizontal();

            int tab = encyclopedia.Category.HasValue
                ? Array.IndexOf(EncyclopediaCategories, encyclopedia.Category.Value) + 1 : 0;
            tab = GUILayout.Toolbar(tab, EncyclopediaTabs, panelSkin.button);
            WaxModelCategory? category = tab == 0 ? null : EncyclopediaCategories[tab - 1];

            var results = encyclopedia.Results;
            EnsureEncyclopediaListCache(results);
            GUILayout.Label(encyclopediaCountContent, statusStyle);
            WaxModelEntry clicked = null;
            const int columns = WaxIconGrid.EncyclopediaColumns;
            const float gap = WaxIconGrid.GridGap;
            const float rowHeight = WaxIconGrid.EncyclopediaCellHeight + gap;
            encyclopediaScroll = GUILayout.BeginScrollView(encyclopediaScroll, EncyclopediaScrollOptions);
            if (encyclopediaGridItems.Count == 0)
            {
                GUILayout.Label("条件に一致する項目がありません。", wrappedLabelStyle);
            }
            else
            {
                var (firstRow, lastRow, totalRows) = WaxIconGrid.ComputeVisibleRowRange(
                    encyclopediaGridItems.Count, columns, encyclopediaScroll.y, EncyclopediaScrollHeight, rowHeight);
                Color previousBackground = GUI.backgroundColor;
                Color previousContent = GUI.contentColor;
                GUILayout.Space(firstRow * rowHeight);
                for (int row = firstRow; row < lastRow; row++)
                {
                    GUILayout.BeginHorizontal();
                    int end = Mathf.Min((row + 1) * columns, encyclopediaGridItems.Count);
                    for (int index = row * columns; index < end; index++)
                    {
                        if (index > row * columns) GUILayout.Space(gap);
                        WaxEncyclopediaGridItem item = encyclopediaGridItems[index];
                        bool selected = item.Entry == encyclopedia.Selected;
                        if (selected)
                        {
                            GUI.backgroundColor = new Color(0.76f, 0.50f, 0.12f, 1f);
                            GUI.contentColor = Color.white;
                        }
                        else
                        {
                            GUI.backgroundColor = new Color(0.32f, 0.32f, 0.35f, 1f);
                            GUI.contentColor = Color.white;
                        }
                        Texture2D thumbnail = item.ResolveThumbnail(modelThumbnails);
                        if (DrawIconGridCell(GetEncyclopediaCellContent(item), thumbnail,
                            EncyclopediaCellOptions, WaxIconGrid.EncyclopediaThumbnailHeight) && !selected)
                        {
                            clicked = item.Entry;
                        }
                    }
                    GUILayout.EndHorizontal();
                    GUILayout.Space(gap);
                }
                GUILayout.Space((totalRows - lastRow) * rowHeight);
                GUI.backgroundColor = previousBackground;
                GUI.contentColor = previousContent;
            }
            GUILayout.EndScrollView();
            DrawEncyclopediaDetail();

            // 入力イベント中は現在の一覧と詳細を描き切り、次の Layout から表示を更新する。
            if (clicked != null) encyclopedia.Select(clicked.Number);
            if (query != encyclopedia.Query || category != encyclopedia.Category)
            {
                encyclopedia.Filter(query, category);
                encyclopediaScroll = Vector2.zero;
            }
        }

        private void EnsureEncyclopediaListCache(IReadOnlyList<WaxModelEntry> results)
        {
            if (cachedEncyclopediaResults == results) return;
            cachedEncyclopediaResults = results;
            encyclopediaCountContent = new GUIContent($"{results.Count}件");
            WaxIconGrid.FillEncyclopediaItems(results, encyclopediaGridItems);
        }

        private GUIContent GetEncyclopediaCellContent(WaxEncyclopediaGridItem item)
        {
            if (!encyclopediaCellContentCache.TryGetValue(item.CatalogNumber, out var content))
            {
                content = new GUIContent(item.Label);
                encyclopediaCellContentCache.Add(item.CatalogNumber, content);
            }
            else if (content.text != item.Label)
            {
                content.text = item.Label;
            }
            return content;
        }

        private void DrawEncyclopediaDetail()
        {
            var entry = encyclopedia.Selected;
            if (entry != displayedEntry) UpdateEncyclopediaDetailCache(entry);
            if (entry == null) return;

            GUILayout.Space(8f);
            GUILayout.BeginHorizontal();
            GUILayout.Label(encyclopediaDetailHeader, statusStyle, EncyclopediaExpandWidthOptions);
            bool previewLoading = encyclopediaPreview != null && encyclopediaPreview.IsLoading;
            bool prevGuiEnabled = GUI.enabled;
            if (previewLoading) GUI.enabled = false;
            if (GUILayout.Button(previewLoading ? "読込中..." : WaxEncyclopediaPreview.OpenButtonLabel,
                panelSkin.button, EncyclopediaPreviewButtonOptions))
            {
                TryOpenEncyclopediaPreview(entry);
            }
            GUI.enabled = prevGuiEnabled;
            GUILayout.EndHorizontal();
            if (encyclopediaPreviewErrorContent != null)
                GUILayout.Label(encyclopediaPreviewErrorContent, wrappedLabelStyle);
            GUILayout.Label(encyclopediaDetailSeries, wrappedLabelStyle);
            GUILayout.Label(encyclopediaDetailName, wrappedLabelStyle);
            if (encyclopediaDetailSize != null) GUILayout.Label(encyclopediaDetailSize);
            GUILayout.Label(encyclopediaDetailGlb, wrappedLabelStyle);
            if (encyclopediaThumbnail != null)
            {
                Rect preview = GUILayoutUtility.GetRect(0f, 300f, EncyclopediaExpandWidthOptions);
                GUI.DrawTexture(preview, encyclopediaThumbnail, ScaleMode.ScaleToFit);
            }
        }

        private void UpdateEncyclopediaDetailCache(WaxModelEntry entry)
        {
            if (entry == null)
            {
                ClearEncyclopediaDetail();
                return;
            }

            encyclopediaPreviewRequestId++;
            encyclopediaPreview?.CancelPendingLoad();
            displayedEntry = entry;
            encyclopediaPreviewErrorContent = null;
            encyclopediaThumbnail = modelThumbnails.Get(entry.Number);
            encyclopediaDetailHeader = new GUIContent($"{entry.Number}　{WaxModelCatalog.CategoryLabel(entry.Category)}");
            encyclopediaDetailSeries = new GUIContent($"シリーズ　{entry.Series}");
            encyclopediaDetailName = new GUIContent($"ピース　{entry.Name}");
            encyclopediaDetailSize = entry.SizeMm is Vector3 size
                ? new GUIContent($"寸法　{size.x:0.##} × {size.y:0.##} × {size.z:0.##} mm")
                : null;
            encyclopediaDetailGlb = new GUIContent($"GLB　{entry.Glb}");
        }

        private void ClearEncyclopediaDetail()
        {
            encyclopediaPreviewRequestId++;
            encyclopediaPreview?.CancelPendingLoad();
            displayedEntry = null;
            encyclopediaThumbnail = null;
            encyclopediaDetailHeader = null;
            encyclopediaDetailSeries = null;
            encyclopediaDetailName = null;
            encyclopediaDetailSize = null;
            encyclopediaDetailGlb = null;
            encyclopediaPreviewErrorContent = null;
        }

        private void TryOpenEncyclopediaPreview(WaxModelEntry entry)
        {
            _ = OpenEncyclopediaPreviewAsync(entry);
        }

        private async Task OpenEncyclopediaPreviewAsync(WaxModelEntry entry)
        {
            int requestId = ++encyclopediaPreviewRequestId;
            encyclopediaPreview ??= new WaxEncyclopediaPreviewSession();
            bool opened = await encyclopediaPreview.TryOpenAsync(entry, transform, demoCamera, litShader);
            if (this == null || requestId != encyclopediaPreviewRequestId || !encyclopediaOpen || displayedEntry != entry)
            {
                if (opened) encyclopediaPreview?.CancelImmediate();
                return;
            }
            if (!opened)
            {
                encyclopediaPreviewErrorContent = new GUIContent(
                    encyclopediaPreview.ErrorMessage ?? WaxEncyclopediaPreview.LoadFailedMessage);
                return;
            }

            encyclopediaPreviewErrorContent = null;
            encyclopediaPreviewTitleContent = new GUIContent(WaxEncyclopediaPreview.FormatItemLabel(entry));
            draggingEncyclopediaPreview = false;
            lastEncyclopediaPreviewBarRect = default;
            CancelActivePointerTools();
            SetFirstPersonCursorLock(false);
            if (surfaceRenderer != null) surfaceRenderer.Enabled = false;
            if (densityRenderer != null) densityRenderer.Enabled = false;
        }

        private void UpdateEncyclopediaPreview()
        {
            if (surfaceRenderer != null) surfaceRenderer.Enabled = false;
            if (densityRenderer != null) densityRenderer.Enabled = false;
            if (encyclopediaPreview == null || !encyclopediaPreview.IsActive) return;

            bool exited = encyclopediaPreview.Advance(Time.unscaledDeltaTime);
            if (exited)
            {
                RestoreAfterEncyclopediaPreviewExit();
                return;
            }

            var keys = Keyboard.current;
            if (keys != null && keys.escapeKey.wasPressedThisFrame
                && (encyclopediaPreview.IsInspecting || encyclopediaPreview.Phase == WaxShopInspectionPhase.Entering))
            {
                ExitEncyclopediaPreview();
                return;
            }

            if (!encyclopediaPreview.IsInspecting)
            {
                draggingEncyclopediaPreview = false;
                return;
            }

            var mouse = Mouse.current;
            if (mouse == null)
            {
                draggingEncyclopediaPreview = false;
                return;
            }

            if (mouse.leftButton.wasPressedThisFrame)
            {
                Vector2 screenPos = mouse.position.ReadValue();
                Vector2 guiPos = new(screenPos.x, Screen.height - screenPos.y);
                draggingEncyclopediaPreview = !(lastEncyclopediaPreviewBarRect.width > 0f
                    && lastEncyclopediaPreviewBarRect.height > 0f
                    && lastEncyclopediaPreviewBarRect.Contains(guiPos));
            }
            if (draggingEncyclopediaPreview && mouse.leftButton.isPressed)
                encyclopediaPreview.ApplyDrag(mouse.delta.ReadValue());
            if (mouse.leftButton.wasReleasedThisFrame || !mouse.leftButton.isPressed)
                draggingEncyclopediaPreview = false;
        }

        private void ExitEncyclopediaPreview()
        {
            draggingEncyclopediaPreview = false;
            if (encyclopediaPreview == null || !encyclopediaPreview.IsActive) return;
            encyclopediaPreview.BeginExit();
            if (!encyclopediaPreview.IsActive) RestoreAfterEncyclopediaPreviewExit();
        }

        private void CancelEncyclopediaPreviewImmediate()
        {
            encyclopediaPreviewRequestId++;
            draggingEncyclopediaPreview = false;
            if (encyclopediaPreview == null) return;
            encyclopediaPreview.CancelPendingLoad();
            if (!encyclopediaPreview.IsActive) return;
            encyclopediaPreview.CancelImmediate();
            RestoreAfterEncyclopediaPreviewExit();
        }

        private void RestoreAfterEncyclopediaPreviewExit()
        {
            draggingEncyclopediaPreview = false;
            lastEncyclopediaPreviewBarRect = default;
            if (surfaceRenderer != null && densityRenderer != null)
            {
                var (surfaceEnabled, densityEnabled) = ResolveSurfaceRenderers(
                    surfaceMode, useDensityRaymarch, demoCamera, isActiveAndEnabled);
                surfaceRenderer.Enabled = surfaceEnabled;
                densityRenderer.Enabled = densityEnabled;
            }
        }

        private void DrawEncyclopediaPreviewBar()
        {
            if (encyclopediaPreviewCenteredStyle == null)
            {
                encyclopediaPreviewCenteredStyle = new GUIStyle(panelSkin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    wordWrap = true,
                };
            }

            float panelWidth = Mathf.Min(560f, Screen.width - 24f);
            float panelHeight = 116f;
            float x = (Screen.width - panelWidth) * 0.5f;
            float y = Screen.height - panelHeight - 20f;
            lastEncyclopediaPreviewBarRect = new Rect(x, y, panelWidth, panelHeight);
            activeGuiPanelRects[0] = lastEncyclopediaPreviewBarRect;
            activeGuiPanelCount = 1;

            GUILayout.BeginArea(lastEncyclopediaPreviewBarRect, panelSkin.box);
            GUILayout.Space(6f);
            if (encyclopediaPreviewTitleContent != null)
                GUILayout.Label(encyclopediaPreviewTitleContent, encyclopediaPreviewCenteredStyle);
            GUILayout.Space(6f);
            GUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(WaxEncyclopediaPreview.CloseButtonLabel, panelSkin.button,
                EncyclopediaPreviewCloseButtonOptions))
            {
                ExitEncyclopediaPreview();
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.Label(WaxEncyclopediaPreview.DragHintLabel, encyclopediaPreviewCenteredStyle);
            GUILayout.EndArea();
        }

        private void ReleaseEncyclopediaPreviewResources()
        {
            encyclopediaPreviewRequestId++;
            draggingEncyclopediaPreview = false;
            lastEncyclopediaPreviewBarRect = default;
            encyclopediaPreview?.Dispose();
            encyclopediaPreview = null;
        }
    }
}
