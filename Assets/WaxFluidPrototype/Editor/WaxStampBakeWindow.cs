using System;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Sealingwax.Prototype
{
    internal sealed class WaxStampBakeWindow : EditorWindow
    {
        private const string PngMenu = WaxStampBaker.Menu + "選択した PNG から生成";
        private const string FbxMenu = WaxStampBaker.Menu + "選択した FBX／Prefab から生成";
        private static readonly string[] BottomLabels = { "自動", "−Y", "+Y", "−X", "+X", "−Z", "+Z" };

        [SerializeField] private Object source;
        [SerializeField] private float signedDepth = WaxStampTestPattern.Depth;
        [SerializeField] private WaxStampBottomDirection direction;
        private WaxStampBakePreview preview;
        private Texture2D previewTexture;
        private Vector2 scroll;

        [MenuItem(PngMenu)]
        private static void OpenPng() => OpenSelection();

        [MenuItem(FbxMenu)]
        private static void OpenFbx() => OpenSelection();

        private static void OpenSelection()
        {
            string path = AssetDatabase.GetAssetPath(Selection.activeObject);
            var window = GetWindow<WaxStampBakeWindow>();
            window.titleContent = new GUIContent("ヘッド生成");
            window.source = AssetDatabase.LoadMainAssetAtPath(path);
            var settings = WaxStampBakeSettings.Find(path);
            window.signedDepth = settings?.SignedDepth ?? WaxStampTestPattern.Depth;
            window.direction = settings?.BottomDirection ?? WaxStampBottomDirection.Auto;
            window.Refresh();
            window.Show();
        }

        [MenuItem(PngMenu, true)]
        private static bool PngSelected() => Selection.activeObject is Texture2D
            && WaxStampBakeSettings.IsPng(AssetDatabase.GetAssetPath(Selection.activeObject));

        [MenuItem(FbxMenu, true)]
        private static bool FbxSelected()
        {
            GameObject model = WaxStampBakeSettings.Model(AssetDatabase.GetAssetPath(Selection.activeObject));
            return model != null && model.GetComponent<WaxStampHead>() == null
                && model.GetComponentInChildren<MeshFilter>(true) != null;
        }

        internal void ShowSnowflake(WaxStampBakePreview result)
        {
            titleContent = new GUIContent("雪の結晶（製品）");
            source = null;
            ShowPreview(result);
            Show();
        }

        private void Refresh()
        {
            if (source == null) return;
            string path = AssetDatabase.GetAssetPath(source);
            WaxStampBakePreview result;
            try
            {
                result = WaxStampBakeSettings.Convert(path, signedDepth, direction);
            }
            catch (Exception error)
            {
                result = new WaxStampBakePreview();
                result.Fail(error.Message);
            }
            result.LogWarnings(source);
            ShowPreview(result);
        }

        private void ShowPreview(WaxStampBakePreview result)
        {
            if (previewTexture != null) DestroyImmediate(previewTexture);
            preview = result;
            previewTexture = result.MakePreviewTexture();
            Repaint();
        }

        private void OnDisable()
        {
            if (previewTexture != null) DestroyImmediate(previewTexture);
        }

        private void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            if (source != null)
            {
                string path = AssetDatabase.GetAssetPath(source);
                EditorGUILayout.LabelField(source.name, EditorStyles.boldLabel);
                EditorGUI.BeginChangeCheck();
                if (WaxStampBakeSettings.IsPng(path))
                    signedDepth = EditorGUILayout.Slider("符号付き最大深さ (mm)", signedDepth,
                        -WaxStampHeightfield.DepthRange, WaxStampHeightfield.DepthRange);
                else
                    direction = (WaxStampBottomDirection)EditorGUILayout.Popup("底面方向", (int)direction, BottomLabels);
                bool dirty = EditorGUI.EndChangeCheck();
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("プレビューを更新")) dirty = true;
                    using (new EditorGUI.DisabledScope(dirty || preview == null || !preview.CanBake))
                    {
                        if (GUILayout.Button("焼成"))
                        {
                            // The source may have been reimported since the window opened.
                            Refresh();
                            if (preview.CanBake) Save(path);
                        }
                    }
                }
                if (dirty) Refresh();
            }

            if (preview != null)
            {
                foreach (string warning in preview.Warnings)
                    EditorGUILayout.HelpBox(warning, preview.CanBake ? MessageType.Warning : MessageType.Error);
                if (previewTexture != null)
                {
                    Rect image = GUILayoutUtility.GetAspectRect(1f, GUILayout.MaxWidth(520f));
                    GUI.DrawTexture(image, previewTexture, ScaleMode.ScaleToFit);
                    EditorGUILayout.LabelField("+X →   +Z ↑    青緑の点は向き確認用");
                    DrawDepthScale();
                }
            }
            EditorGUILayout.EndScrollView();
        }

        private void Save(string path)
        {
            try
            {
                Selection.activeObject = WaxStampBakeSettings.Write(path, signedDepth, direction, preview).gameObject;
            }
            catch (Exception error)
            {
                Debug.LogException(error, source);
                EditorUtility.DisplayDialog("ヘッド生成", error.Message, "閉じる");
            }
        }

        private static void DrawDepthScale()
        {
            Rect scale = EditorGUILayout.GetControlRect(false, 14f, GUILayout.MaxWidth(520f));
            const int bands = 32;
            for (int i = 0; i < bands; i++)
            {
                float shade = i / (bands - 1f);
                EditorGUI.DrawRect(new Rect(scale.x + i * scale.width / bands, scale.y, scale.width / bands, scale.height),
                    new Color(shade, shade, shade));
            }
            using (new EditorGUILayout.HorizontalScope(GUILayout.MaxWidth(520f)))
            {
                EditorGUILayout.LabelField("0 mm", GUILayout.Width(48f));
                GUILayout.FlexibleSpace();
                EditorGUILayout.LabelField($"{WaxStampHeightfield.DepthRange:F1} mm", GUILayout.Width(48f));
            }
        }
    }
}
