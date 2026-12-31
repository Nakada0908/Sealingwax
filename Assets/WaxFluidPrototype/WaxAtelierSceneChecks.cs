#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    // 項目312：本番アトリエシーン（ブートストラップ・机リファレンス上面とPlay時非表示）の検証。
    // マーカーの配置そのものはユーザーが調整する前提のため検証しない（316で撤廃。マーカー機構の検証は項目310が担う）。
    internal static class WaxAtelierSceneChecks
    {
        internal const string AtelierScenePath = "Assets/_Sealingwax/Scenes/Atelier.unity";
        internal const string TrialScenePath = "Assets/WaxFluidPrototype/WaxFluidTrial.unity";
        internal const string SetDefaultPlaySceneMenuPath = "シーリングワックス/レイアウト/実プレイを既定にする";
        internal const string BootstrapObjectName = "Wax Fluid Trial";
        private const float Tolerance = 1e-3f;

        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("Atelier シーンのアセット・ビルド設定・ブートストラップ確認", 0f) == true)
                yield break;

            SceneAsset sceneAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(AtelierScenePath);
            Require(sceneAsset != null, $"312 シーンアセットが見つかりません: {AtelierScenePath}");

            // 項目315 仕様変更（ユーザー決定）：Atelier を EditorBuildSettings の先頭（index 0）に有効登録する方針へ更新。
            EditorBuildSettingsScene[] buildScenes = EditorBuildSettings.scenes;
            Require(buildScenes != null && buildScenes.Length > 0,
                "312 EditorBuildSettings にシーンが1件も登録されていません。");
            Require(buildScenes[0].enabled
                && string.Equals(buildScenes[0].path, AtelierScenePath, StringComparison.OrdinalIgnoreCase),
                $"312 EditorBuildSettings の先頭（index 0）が有効な {AtelierScenePath} ではありません: "
                + $"path={buildScenes[0].path}, enabled={buildScenes[0].enabled}");

            Scene atelierScene = EditorSceneManager.OpenPreviewScene(AtelierScenePath);
            try
            {
                Require(atelierScene.IsValid() && atelierScene.isLoaded,
                    $"312 シーンを開けませんでした: {AtelierScenePath}");

                GameObject[] roots = atelierScene.GetRootGameObjects();
                GameObject bootstrap = FindActiveRoot(roots, BootstrapObjectName);
                Require(bootstrap != null, $"312 ルート「{BootstrapObjectName}」が見つからないか非アクティブです。");
                Require(Vector3.Distance(bootstrap.transform.position, Vector3.zero) <= Tolerance
                    && Quaternion.Angle(bootstrap.transform.rotation, Quaternion.identity) <= Tolerance
                    && Vector3.Distance(bootstrap.transform.lossyScale, Vector3.one) <= Tolerance,
                    "312 ブートストラップの Transform が原点・無回転・等倍 (1,1,1) ではありません。");

                WaxFluidDemo demo = bootstrap.GetComponent<WaxFluidDemo>();
                Require(demo != null, $"312 「{BootstrapObjectName}」に WaxFluidDemo が付いていません。");
                var serializedDemo = new SerializedObject(demo);
                RequireShaderRef(serializedDemo, "fluidShader");
                RequireShaderRef(serializedDemo, "particleShader");
                RequireShaderRef(serializedDemo, "litShader");

                onJudgmentLine?.Invoke($"PASS 312 アセット存在・BuildSettings先頭(index 0)登録済み・ブートストラップ({BootstrapObjectName})とシェーダー参照");
                yield return null;

                // マーカー配置の検証は行わない（316）。スナップショットは後段のステージ生成にのみ使う。
                WaxLayoutSnapshot resolved = WaxLayoutMarkers.ResolveFromScene(bootstrap.transform);

                if (reportProgress?.Invoke("机・床リファレンス寸法・上面一致・Play時非表示確認", 0.7f) == true)
                    yield break;

                GameObject deskRef = FindActiveRoot(roots, WaxLayoutMarkers.DeskReferenceName);
                Require(deskRef != null, $"312 ルート「{WaxLayoutMarkers.DeskReferenceName}」が見つからないか非アクティブです。");
                MeshRenderer deskRenderer = deskRef.GetComponent<MeshRenderer>();
                Require(deskRenderer != null && deskRenderer.enabled && deskRenderer.sharedMaterial != null,
                    $"312 「{WaxLayoutMarkers.DeskReferenceName}」の MeshRenderer / sharedMaterial が無効です。");
                Collider deskCollider = deskRef.GetComponent<Collider>();
                Require(deskCollider == null || !deskCollider.enabled,
                    $"312 「{WaxLayoutMarkers.DeskReferenceName}」の Collider が有効になっています。");

                Vector3 deskCenter = bootstrap.transform.InverseTransformPoint(deskRef.transform.position);
                Vector3 deskSize = RelativeAbsScale(deskRef.transform, bootstrap.transform);
                float deskTopY = deskCenter.y + deskSize.y * 0.5f;
                Vector3 expectedDeskSize = new(
                    WaxEnvironmentLayout.DeskWidthMm,
                    WaxEnvironmentLayout.DeskTopThicknessMm,
                    WaxEnvironmentLayout.DeskDepthMm);
                Require(Vector3.Distance(deskSize, expectedDeskSize) <= Tolerance,
                    $"312 机リファレンスの寸法が WaxEnvironmentLayout と不一致です: {deskSize} vs {expectedDeskSize}");
                Require(Mathf.Abs(deskCenter.x - WaxEnvironmentLayout.DeskCenterXZ.x) <= Tolerance
                    && Mathf.Abs(deskCenter.z - WaxEnvironmentLayout.DeskCenterXZ.y) <= Tolerance,
                    $"312 机リファレンスの中心XZが不一致です: ({deskCenter.x}, {deskCenter.z}) vs {WaxEnvironmentLayout.DeskCenterXZ}");
                float deskFrontZ = deskCenter.z - deskSize.z * 0.5f;
                float deskBackZ = deskCenter.z + deskSize.z * 0.5f;
                Require(Mathf.Abs(deskFrontZ - WaxEnvironmentLayout.DeskFrontEdgeZ) <= Tolerance
                    && Mathf.Abs(deskBackZ - WaxEnvironmentLayout.DeskBackEdgeZ) <= Tolerance,
                    $"312 机リファレンスの前後端Zが不一致です: [{deskFrontZ}, {deskBackZ}] vs [{WaxEnvironmentLayout.DeskFrontEdgeZ}, {WaxEnvironmentLayout.DeskBackEdgeZ}]");
                Require(Mathf.Abs(deskTopY - WaxEnvironmentLayout.DeskTopY) <= Tolerance,
                    $"312 机リファレンス上面Yが基準底面 (-2mm) と不一致です: {deskTopY} vs {WaxEnvironmentLayout.DeskTopY}");

                GameObject floorRef = FindActiveRoot(roots, WaxLayoutMarkers.FloorReferenceName);
                MeshRenderer floorRenderer = null;
                float floorTopY = 0f;
                if (floorRef != null)
                {
                    floorRenderer = floorRef.GetComponent<MeshRenderer>();
                    Require(floorRenderer != null && floorRenderer.enabled && floorRenderer.sharedMaterial != null,
                        $"312 「{WaxLayoutMarkers.FloorReferenceName}」の MeshRenderer / sharedMaterial が無効です。");
                    Collider floorCollider = floorRef.GetComponent<Collider>();
                    Require(floorCollider == null || !floorCollider.enabled,
                        $"312 「{WaxLayoutMarkers.FloorReferenceName}」の Collider が有効になっています。");

                    Vector3 floorCenter = bootstrap.transform.InverseTransformPoint(floorRef.transform.position);
                    Vector3 floorSize = RelativeAbsScale(floorRef.transform, bootstrap.transform);
                    floorTopY = floorCenter.y + floorSize.y * 0.5f;
                    Vector3 expectedFloorSize = new(
                        WaxEnvironmentLayout.RoomWidthMm + WaxEnvironmentLayout.RoomShellThicknessMm * 2f,
                        WaxEnvironmentLayout.RoomShellThicknessMm,
                        WaxEnvironmentLayout.RoomDepthMm + WaxEnvironmentLayout.RoomShellThicknessMm * 2f);
                    Require(Vector3.Distance(floorSize, expectedFloorSize) <= Tolerance,
                        $"312 床リファレンスの寸法が不一致です: {floorSize} vs {expectedFloorSize}");
                    Require(Mathf.Abs(floorCenter.x - WaxEnvironmentLayout.RoomCenterXZ.x) <= Tolerance
                        && Mathf.Abs(floorCenter.z - WaxEnvironmentLayout.RoomCenterXZ.y) <= Tolerance,
                        $"312 床リファレンスの中心XZが不一致です: ({floorCenter.x}, {floorCenter.z}) vs {WaxEnvironmentLayout.RoomCenterXZ}");
                    Require(Mathf.Abs(floorTopY - WaxEnvironmentLayout.FloorY) <= Tolerance,
                        $"312 床リファレンス上面Yが FloorY (-752mm) と不一致です: {floorTopY} vs {WaxEnvironmentLayout.FloorY}");
                }

                // Play 時非表示（リファレンスが非表示化され、Dispose 後に復元される）および実行時生成の机・床との一致を確認する。
                Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                Require(lit != null, "312 検証用シェーダーが見つかりません。");
                var tempParent = new GameObject("312 atelier hide check");
                SceneManager.MoveGameObjectToScene(tempParent, atelierScene);
                try
                {
                    using (var stage = new WaxWorkbenchStage(tempParent.transform, lit, resolved, hideMarkerRenderers: true))
                    {
                        Require(!deskRenderer.enabled,
                            $"312 Play相当(hideMarkerRenderers=true)で「{WaxLayoutMarkers.DeskReferenceName}」が非表示になっていません。");
                        if (floorRenderer != null)
                        {
                            Require(!floorRenderer.enabled,
                                $"312 Play相当(hideMarkerRenderers=true)で「{WaxLayoutMarkers.FloorReferenceName}」が非表示になっていません。");
                        }
                        Require(Mathf.Abs(stage.DeskTopWorldY - deskTopY) <= Tolerance,
                            $"312 実行時生成の机天板上面Yと机リファレンス上面Yが不一致です: {stage.DeskTopWorldY} vs {deskTopY}");
                        if (floorRef != null)
                        {
                            Require(Mathf.Abs(stage.FloorWorldY - floorTopY) <= Tolerance,
                                $"312 実行時生成の床上面Yと床リファレンス上面Yが不一致です: {stage.FloorWorldY} vs {floorTopY}");
                        }
                    }

                    Require(deskRenderer.enabled,
                        $"312 Dispose 後に「{WaxLayoutMarkers.DeskReferenceName}」の表示状態が復元されていません。");
                    if (floorRenderer != null)
                    {
                        Require(floorRenderer.enabled,
                            $"312 Dispose 後に「{WaxLayoutMarkers.FloorReferenceName}」の表示状態が復元されていません。");
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(tempParent);
                }

                string floorNote = floorRef != null ? $"・床リファレンス上面Y={floorTopY:F1}mm" : "";
                onJudgmentLine?.Invoke(
                    $"PASS 312 机リファレンス上面Y={deskTopY:F1}mm(基準底面一致)・寸法({deskSize.x:F0}x{deskSize.z:F0}mm){floorNote}・Play時非表示/復元一致");
            }
            finally
            {
                if (atelierScene.IsValid())
                    EditorSceneManager.ClosePreviewScene(atelierScene);
            }
        }

        // 項目315：デフォルト実プレイ化（BuildSettings 先頭が Atelier・試作シーン WaxFluidTrial の存続）の検証。
        internal static IEnumerable<object> RunDefaultRealPlayCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("BuildSettings 先頭と試作シーン存続確認", 0f) == true)
                yield break;

            SceneAsset atelierAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(AtelierScenePath);
            Require(atelierAsset != null, $"315 シーンアセットが見つかりません: {AtelierScenePath}");

            EditorBuildSettingsScene[] buildScenes = EditorBuildSettings.scenes;
            Require(buildScenes != null && buildScenes.Length > 0,
                "315 EditorBuildSettings にシーンが1件も登録されていません。");
            Require(buildScenes[0].enabled
                && string.Equals(buildScenes[0].path, AtelierScenePath, StringComparison.OrdinalIgnoreCase),
                $"315 EditorBuildSettings の先頭（index 0）が有効な {AtelierScenePath} ではありません: "
                + $"path={buildScenes[0].path}, enabled={buildScenes[0].enabled}");

            for (int i = 1; i < buildScenes.Length; i++)
            {
                Require(!string.Equals(buildScenes[i].path, AtelierScenePath, StringComparison.OrdinalIgnoreCase),
                    $"315 {AtelierScenePath} が EditorBuildSettings に重複登録されています（index {i}）。");
            }

            SceneAsset trialAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(TrialScenePath);
            Require(trialAsset != null, $"315 試作シーンが見つかりません: {TrialScenePath}");

            onJudgmentLine?.Invoke(
                $"PASS 315 BuildSettings先頭(index 0)=Atelier(有効)・全{buildScenes.Length}シーン登録維持・試作シーン({TrialScenePath})存在確認");
            yield break;
        }

        [MenuItem(SetDefaultPlaySceneMenuPath, true)]
        private static bool CanSetDefaultRealPlayStartScene() =>
            !EditorApplication.isPlayingOrWillChangePlaymode;

        [MenuItem(SetDefaultPlaySceneMenuPath)]
        private static void SetDefaultRealPlayStartScene()
        {
            SceneAsset atelierAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(AtelierScenePath);
            Require(atelierAsset != null, $"シーンアセットが見つかりません: {AtelierScenePath}");

            EditorSceneManager.playModeStartScene = atelierAsset;
            Debug.Log($"[実プレイ既定] EditorSceneManager.playModeStartScene を {AtelierScenePath} に設定しました（エディタのローカル設定であり ProjectSettings には永続化されません）。", atelierAsset);
        }

        private static GameObject FindActiveRoot(GameObject[] roots, string name)
        {
            for (int i = 0; i < roots.Length; i++)
            {
                GameObject go = roots[i];
                if (go != null && go.activeInHierarchy && go.name == name)
                    return go;
            }
            return null;
        }

        private static void RequireShaderRef(SerializedObject serializedDemo, string fieldName)
        {
            SerializedProperty prop = serializedDemo.FindProperty(fieldName);
            Require(prop != null && prop.objectReferenceValue != null,
                $"312 WaxFluidDemo.{fieldName} のシリアライズ参照が欠落しています。");
        }

        private static Vector3 RelativeAbsScale(Transform target, Transform relativeTo)
        {
            Vector3 lossy = target.lossyScale;
            Vector3 parentLossy = relativeTo.lossyScale;
            return new Vector3(
                Mathf.Abs(parentLossy.x) > 1e-6f ? Mathf.Abs(lossy.x) / Mathf.Abs(parentLossy.x) : Mathf.Abs(lossy.x),
                Mathf.Abs(parentLossy.y) > 1e-6f ? Mathf.Abs(lossy.y) / Mathf.Abs(parentLossy.y) : Mathf.Abs(lossy.y),
                Mathf.Abs(parentLossy.z) > 1e-6f ? Mathf.Abs(lossy.z) / Mathf.Abs(parentLossy.z) : Mathf.Abs(lossy.z));
        }
    }
}
#endif
