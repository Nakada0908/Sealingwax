using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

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

        private bool encyclopediaOpen;
        private WaxModelEncyclopedia encyclopedia;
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
            GUILayout.Label(encyclopediaDetailHeader, statusStyle);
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
        }
    }
}
