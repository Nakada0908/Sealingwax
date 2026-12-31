using System;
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

        private bool encyclopediaOpen;
        private WaxModelEncyclopedia encyclopedia;
        private Vector2 encyclopediaScroll;
        private GUIStyle encyclopediaRowStyle;
        private GUIContent[] encyclopediaRows;
        private WaxModelEntry displayedEntry;
        private Texture2D encyclopediaThumbnail;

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
                displayedEntry = null;
                encyclopediaThumbnail = null;
            }
        }

        private void DrawEncyclopediaPanel()
        {
            GUILayout.Label("図鑑", statusStyle);
            GUILayout.BeginHorizontal();
            GUILayout.Label("シリーズ名・ピース名");
            string query = GUILayout.TextField(encyclopedia.Query, GUILayout.ExpandWidth(true));
            if (GUILayout.Button("×", HeadClearButtonOptions)) query = "";
            GUILayout.EndHorizontal();

            int tab = encyclopedia.Category.HasValue
                ? Array.IndexOf(EncyclopediaCategories, encyclopedia.Category.Value) + 1 : 0;
            tab = GUILayout.Toolbar(tab, EncyclopediaTabs, panelSkin.button);
            WaxModelCategory? category = tab == 0 ? null : EncyclopediaCategories[tab - 1];

            var results = encyclopedia.Results;
            GUILayout.Label($"{results.Count}件", statusStyle);
            encyclopediaRows ??= results.Select(entry => new GUIContent(
                $"{entry.Number}　{WaxModelCatalog.CategoryLabel(entry.Category)}　{entry.Series} ／ {entry.Name}")).ToArray();
            WaxModelEntry clicked = null;
            encyclopediaScroll = GUILayout.BeginScrollView(encyclopediaScroll, GUILayout.Height(410f));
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
                encyclopediaRows = null;
                encyclopediaScroll = Vector2.zero;
            }
        }

        private void DrawEncyclopediaDetail()
        {
            var entry = encyclopedia.Selected;
            if (entry != displayedEntry)
            {
                displayedEntry = entry;
                encyclopediaThumbnail = entry == null ? null : WaxModelCatalog.LoadThumbnail(entry.Number);
            }
            if (entry == null) return;

            GUILayout.Space(8f);
            GUILayout.Label($"{entry.Number}　{WaxModelCatalog.CategoryLabel(entry.Category)}", statusStyle);
            GUILayout.Label($"シリーズ　{entry.Series}", wrappedLabelStyle);
            GUILayout.Label($"ピース　{entry.Name}", wrappedLabelStyle);
            if (entry.SizeMm is Vector3 size)
                GUILayout.Label($"寸法　{size.x:0.##} × {size.y:0.##} × {size.z:0.##} mm");
            GUILayout.Label($"GLB　{entry.Glb}", wrappedLabelStyle);
            if (encyclopediaThumbnail != null)
            {
                Rect preview = GUILayoutUtility.GetRect(0f, 300f, GUILayout.ExpandWidth(true));
                GUI.DrawTexture(preview, encyclopediaThumbnail, ScaleMode.ScaleToFit);
            }
        }
    }
}
