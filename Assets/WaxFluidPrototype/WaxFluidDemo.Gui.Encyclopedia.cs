using System;
using System.Collections.Generic;
using System.Linq;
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
        private static readonly GUILayoutOption[] EncyclopediaScrollOptions = { GUILayout.Height(410f) };
        private static readonly GUILayoutOption[] EncyclopediaPreviewButtonOptions = { GUILayout.Width(88f), GUILayout.Height(24f) };

        private bool encyclopediaOpen;
        private WaxModelEncyclopedia encyclopedia;
        private WaxEncyclopediaPreviewSession encyclopediaPreview;
        private bool draggingEncyclopediaPreview;
        private Rect lastEncyclopediaPreviewBarRect;
        private GUIStyle encyclopediaPreviewCenteredStyle;
        private GUIContent encyclopediaPreviewErrorContent;
        private GUIContent encyclopediaPreviewTitleContent;
        private bool IsEncyclopediaPreviewActive => encyclopediaPreview != null && encyclopediaPreview.IsActive;
        private Vector2 encyclopediaScroll;
        private GUIStyle encyclopediaRowStyle;
        private readonly Dictionary<int, GUIContent> encyclopediaRowContentCache = new();
        private readonly List<GUIContent> encyclopediaRows = new();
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
            encyclopediaScroll = GUILayout.BeginScrollView(encyclopediaScroll, EncyclopediaScrollOptions);
            for (int i = 0; i < results.Count; i++)
            {
                var entry = results[i];
                bool selected = entry == encyclopedia.Selected;
                if (GUILayout.Toggle(selected, encyclopediaRows[i], encyclopediaRowStyle) && !selected)
                    clicked = entry;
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
            encyclopediaRows.Clear();
            if (encyclopediaRows.Capacity < results.Count) encyclopediaRows.Capacity = results.Count;
            for (int i = 0; i < results.Count; i++)
                encyclopediaRows.Add(GetEncyclopediaRowContent(results[i]));
        }

        private GUIContent GetEncyclopediaRowContent(WaxModelEntry entry)
        {
            if (!encyclopediaRowContentCache.TryGetValue(entry.Number, out var content))
            {
                content = new GUIContent(
                    $"{entry.Number}　{WaxModelCatalog.CategoryLabel(entry.Category)}　{entry.Series} ／ {entry.Name}");
                encyclopediaRowContentCache.Add(entry.Number, content);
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
            if (GUILayout.Button(WaxEncyclopediaPreview.OpenButtonLabel, panelSkin.button, EncyclopediaPreviewButtonOptions))
                TryOpenEncyclopediaPreview(entry);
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

            displayedEntry = entry;
            encyclopediaPreviewErrorContent = null;
            encyclopediaThumbnail = WaxModelCatalog.LoadThumbnail(entry.Number);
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
            encyclopediaPreview ??= new WaxEncyclopediaPreviewSession();
            if (!encyclopediaPreview.TryOpen(entry, transform, demoCamera, litShader))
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
            draggingEncyclopediaPreview = false;
            if (encyclopediaPreview == null || !encyclopediaPreview.IsActive) return;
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
                GUILayout.Width(140f), GUILayout.Height(32f)))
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
            draggingEncyclopediaPreview = false;
            lastEncyclopediaPreviewBarRect = default;
            encyclopediaPreview?.Dispose();
            encyclopediaPreview = null;
        }
    }
}
