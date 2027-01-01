#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    // 項目341：密度レイマーチの透視投影対応（描画選択・レイ構築・境界ボックス交差）。
    internal static class WaxRaymarchPerspectiveChecks
    {
        private const float DirTolerance = 1e-4f;
        private const float PosTolerance = 1e-3f;
        private const float IntervalTolerance = 1e-3f;

        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("密度レイマーチ透視対応（描画選択・レイ構築・境界ボックス交差）", 0f) == true)
                yield break;

            CheckRendererSelection(onJudgmentLine);
            CheckRayConstruction(onJudgmentLine);
            CheckBoundingBoxIntersection(onJudgmentLine);
            yield return null;
        }

        private static void CheckRendererSelection(Action<string> onJudgmentLine)
        {
            var host = new GameObject("341 selection camera") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var camera = host.AddComponent<Camera>();

                // 透視投影＋レイマーチ有効 → 密度レイマーチ
                camera.orthographic = false;
                var (surfPerspOn, densPerspOn) = WaxFluidDemo.ResolveSurfaceRenderers(
                    surfaceMode: true, useDensityRaymarch: true, camera: camera, isActiveAndEnabled: true);
                Require(densPerspOn && !surfPerspOn,
                    $"341 透視投影＋レイマーチ有効で密度レイマーチが選ばれません: density={densPerspOn}, surface={surfPerspOn}");

                // 平行投影＋レイマーチ有効 → 従来どおり密度レイマーチ
                camera.orthographic = true;
                var (surfOrthoOn, densOrthoOn) = WaxFluidDemo.ResolveSurfaceRenderers(
                    surfaceMode: true, useDensityRaymarch: true, camera: camera, isActiveAndEnabled: true);
                Require(densOrthoOn && !surfOrthoOn,
                    $"341 平行投影＋レイマーチ有効で密度レイマーチが選ばれません: density={densOrthoOn}, surface={surfOrthoOn}");

                // レイマーチ無効時（透視・平行とも）→ 表面描画へフォールバック
                camera.orthographic = false;
                var (surfPerspOff, densPerspOff) = WaxFluidDemo.ResolveSurfaceRenderers(
                    surfaceMode: true, useDensityRaymarch: false, camera: camera, isActiveAndEnabled: true);
                Require(!densPerspOff && surfPerspOff,
                    $"341 透視投影＋レイマーチ無効で表面描画にフォールバックしません: density={densPerspOff}, surface={surfPerspOff}");

                camera.orthographic = true;
                var (surfOrthoOff, densOrthoOff) = WaxFluidDemo.ResolveSurfaceRenderers(
                    surfaceMode: true, useDensityRaymarch: false, camera: camera, isActiveAndEnabled: true);
                Require(!densOrthoOff && surfOrthoOff,
                    $"341 平行投影＋レイマーチ無効で表面描画にフォールバックしません: density={densOrthoOff}, surface={surfOrthoOff}");

                // surfaceMode 無効 / camera == null / isActiveAndEnabled == false
                var (surfModeOff, densModeOff) = WaxFluidDemo.ResolveSurfaceRenderers(
                    surfaceMode: false, useDensityRaymarch: true, camera: camera, isActiveAndEnabled: true);
                Require(!surfModeOff && !densModeOff,
                    $"341 surfaceMode=false で描画が有効になっています: density={densModeOff}, surface={surfModeOff}");

                var (surfNoCam, densNoCam) = WaxFluidDemo.ResolveSurfaceRenderers(
                    surfaceMode: true, useDensityRaymarch: true, camera: null, isActiveAndEnabled: true);
                Require(!densNoCam && surfNoCam,
                    $"341 camera=null で密度レイマーチが有効になっています: density={densNoCam}, surface={surfNoCam}");

                var (surfInactive, densInactive) = WaxFluidDemo.ResolveSurfaceRenderers(
                    surfaceMode: true, useDensityRaymarch: true, camera: camera, isActiveAndEnabled: false);
                Require(!surfInactive && !densInactive,
                    $"341 isActiveAndEnabled=false で描画が有効になっています: density={densInactive}, surface={surfInactive}");

                onJudgmentLine?.Invoke("PASS 341 描画選択（透視/平行＋有効→レイマーチ、無効→表面描画、null/非表示ガード）");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        private static void CheckRayConstruction(Action<string> onJudgmentLine)
        {
            var host = new GameObject("341 ray camera") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var camera = host.AddComponent<Camera>();
                Vector2[] clipPoints =
                {
                    new(0f, 0f),
                    new(-1f, -1f),
                    new(1f, -1f),
                    new(-1f, 1f),
                    new(1f, 1f),
                };

                // 透視投影：FOV 58° / 16:9 および FOV 45° / 4:3
                (float fov, float aspect, Vector3 pos, Quaternion rot)[] perspConfigs =
                {
                    (58f, 16f / 9f, new Vector3(-35f, 165f, -210f), Quaternion.Euler(32f, 18f, 0f)),
                    (45f, 4f / 3f, new Vector3(48f, 92f, -140f), Quaternion.Euler(20f, -28f, 0f)),
                };
                for (int c = 0; c < perspConfigs.Length; c++)
                {
                    var (fov, aspect, pos, rot) = perspConfigs[c];
                    camera.orthographic = false;
                    camera.fieldOfView = fov;
                    camera.aspect = aspect;
                    camera.nearClipPlane = 5f;
                    camera.farClipPlane = 10000f;
                    camera.transform.SetPositionAndRotation(pos, rot);

                    Matrix4x4 view = camera.worldToCameraMatrix;
                    Matrix4x4 proj = camera.projectionMatrix;
                    Matrix4x4 invVP = (proj * view).inverse;
                    float tanHalfV = Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad);
                    float tanHalfH = tanHalfV * aspect;

                    for (int i = 0; i < clipPoints.Length; i++)
                    {
                        Vector2 ndc = clipPoints[i];
                        var (origin, dir) = WaxDensityFieldRenderer.BuildRay(
                            ndc, perspective: true, pos, view, proj, invVP, -1f);

                        Require(Vector3.Distance(origin, pos) <= PosTolerance,
                            $"341 透視レイ原点がカメラ位置と一致しません: cfg={c}, ndc={ndc}, origin={origin}, pos={pos}");
                        Require(Mathf.Abs(dir.magnitude - 1f) <= DirTolerance,
                            $"341 透視レイ方向が単位ベクトルではありません: cfg={c}, ndc={ndc}, len={dir.magnitude}");

                        Vector3 analyticDir = (camera.transform.forward
                            + camera.transform.right * (ndc.x * tanHalfH)
                            + camera.transform.up * (ndc.y * tanHalfV)).normalized;
                        Require(Vector3.Distance(dir, analyticDir) <= DirTolerance,
                            $"341 透視レイ方向が解析方向と不一致です: cfg={c}, ndc={ndc}, dir={dir}, expected={analyticDir}");

                        Vector2 viewport = ndc * 0.5f + new Vector2(0.5f, 0.5f);
                        Ray unityRay = camera.ViewportPointToRay(new Vector3(viewport.x, viewport.y, 0f));
                        Require(Vector3.Distance(dir, unityRay.direction.normalized) <= DirTolerance,
                            $"341 透視レイ方向が ViewportPointToRay と不一致です: cfg={c}, ndc={ndc}, dir={dir}, unity={unityRay.direction}");

                        // GPU 射影行列（Y 反転あり/なし）での往復一致（プラットフォーム不変性）
                        Vector3 worldProbe = pos + analyticDir * 120f;
                        for (int flip = 0; flip < 2; flip++)
                        {
                            bool renderIntoTexture = flip == 1;
                            Matrix4x4 gpuProj = GL.GetGPUProjectionMatrix(proj, renderIntoTexture);
                            Matrix4x4 gpuInvVP = (gpuProj * view).inverse;
                            Vector4 clipH = (gpuProj * view) * new Vector4(worldProbe.x, worldProbe.y, worldProbe.z, 1f);
                            Vector2 gpuNdc = new(clipH.x / clipH.w, clipH.y / clipH.w);
                            var (_, gpuDir) = WaxDensityFieldRenderer.BuildRay(
                                gpuNdc, perspective: true, pos, view, gpuProj, gpuInvVP, -1f);
                            Require(Vector3.Distance(gpuDir, analyticDir) <= DirTolerance,
                                $"341 GPU射影(renderIntoTexture={renderIntoTexture})でレイ方向が復元できません: cfg={c}, ndc={ndc}, gpuDir={gpuDir}, expected={analyticDir}");
                        }
                    }
                }

                // 平行投影：従来式（-viewMatrix.GetRow(2) と逆 VP ニア面）との一致
                camera.orthographic = true;
                camera.orthographicSize = 32f;
                camera.aspect = 16f / 9f;
                camera.nearClipPlane = 0.1f;
                camera.farClipPlane = 200f;
                camera.transform.SetPositionAndRotation(new Vector3(58f, 52f, -72f), Quaternion.identity);
                camera.transform.LookAt(new Vector3(0f, 5f, 0f));

                Matrix4x4 oView = camera.worldToCameraMatrix;
                Matrix4x4 oProj = camera.projectionMatrix;
                Matrix4x4 oInvVP = (oProj * oView).inverse;
                Vector3 legacyForward = new(-oView.m20, -oView.m21, -oView.m22);
                for (int i = 0; i < clipPoints.Length; i++)
                {
                    Vector2 ndc = clipPoints[i];
                    var (origin, dir) = WaxDensityFieldRenderer.BuildRay(
                        ndc, perspective: false, camera.transform.position, oView, oProj, oInvVP, -1f);
                    Require(Vector3.Distance(dir, legacyForward) <= DirTolerance,
                        $"341 平行投影レイ方向が従来式と一致しません: ndc={ndc}, dir={dir}, legacy={legacyForward}");
                    Require(Vector3.Distance(dir, camera.transform.forward) <= DirTolerance,
                        $"341 平行投影レイ方向が camera.forward と一致しません: ndc={ndc}");

                    Vector2 viewport = ndc * 0.5f + new Vector2(0.5f, 0.5f);
                    Ray unityRay = camera.ViewportPointToRay(new Vector3(viewport.x, viewport.y, 0f));
                    Require(Vector3.Distance(origin, unityRay.origin) <= PosTolerance,
                        $"341 平行投影レイ原点が ViewportPointToRay と一致しません: ndc={ndc}, origin={origin}, unity={unityRay.origin}");
                }

                onJudgmentLine?.Invoke("PASS 341 レイ構築（透視四隅・中央・Y反転GPU射影往復・平行投影従来式一致）");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        private static void CheckBoundingBoxIntersection(Action<string> onJudgmentLine)
        {
            var size = new Vector3(128f, 96f, 128f);

            // 正面貫通
            Vector2 hitFront = WaxDensityFieldRenderer.ComputeRayInterval(
                new Vector3(64f, 48f, -20f), Vector3.forward, size, 1000f);
            Require(Mathf.Abs(hitFront.x - 20f) <= IntervalTolerance
                && Mathf.Abs(hitFront.y - 148f) <= IntervalTolerance,
                $"341 正面貫通の entry/exit が不正です: {hitFront}");

            // 斜め貫通：進入点・退出点が AABB 境界上にあること
            Vector3 diagOrigin = new(-10f, -10f, -10f);
            Vector3 diagDir = new Vector3(1f, 0.75f, 1f).normalized;
            Vector2 hitDiag = WaxDensityFieldRenderer.ComputeRayInterval(diagOrigin, diagDir, size, 1000f);
            Require(hitDiag.x > 0f && hitDiag.y > hitDiag.x,
                $"341 斜め貫通が交差しませんでした: {hitDiag}");
            Vector3 enterPt = diagOrigin + diagDir * hitDiag.x;
            Vector3 leavePt = diagOrigin + diagDir * hitDiag.y;
            Require(enterPt.x >= -IntervalTolerance && enterPt.x <= size.x + IntervalTolerance
                && enterPt.y >= -IntervalTolerance && enterPt.y <= size.y + IntervalTolerance
                && enterPt.z >= -IntervalTolerance && enterPt.z <= size.z + IntervalTolerance
                && Mathf.Min(Mathf.Abs(enterPt.x), Mathf.Min(Mathf.Abs(enterPt.y), Mathf.Abs(enterPt.z))) <= IntervalTolerance,
                $"341 斜め貫通の進入点が AABB 境界上にありません: {enterPt}");
            Require(Mathf.Min(Mathf.Abs(leavePt.x - size.x), Mathf.Min(Mathf.Abs(leavePt.y - size.y), Mathf.Abs(leavePt.z - size.z))) <= IntervalTolerance,
                $"341 斜め貫通の退出点が AABB 境界上にありません: {leavePt}");

            // ボックス外れ
            Vector2 miss = WaxDensityFieldRenderer.ComputeRayInterval(
                new Vector3(200f, 48f, -20f), Vector3.forward, size, 1000f);
            Require(miss.x > miss.y, $"341 ボックス外れで entry <= exit です: {miss}");

            // 軸平行（真上からの平行投影・X/Z 成分 0）
            Vector2 topDown = WaxDensityFieldRenderer.ComputeRayInterval(
                new Vector3(64f, 150f, 64f), Vector3.down, size, 1000f);
            Require(Mathf.Abs(topDown.x - 54f) <= IntervalTolerance
                && Mathf.Abs(topDown.y - 150f) <= IntervalTolerance,
                $"341 真上軸平行レイの entry/exit が不正です: {topDown}");

            // ボックス内部原点
            Vector2 inside = WaxDensityFieldRenderer.ComputeRayInterval(
                new Vector3(64f, 48f, 64f), Vector3.forward, size, 1000f);
            Require(inside.x == 0f && Mathf.Abs(inside.y - 64f) <= IntervalTolerance,
                $"341 内部原点の entry/exit が不正です: {inside}");

            // farLimit 超過
            Vector2 tooFar = WaxDensityFieldRenderer.ComputeRayInterval(
                new Vector3(64f, 48f, -20f), Vector3.forward, size, 10f);
            Require(tooFar.x > tooFar.y, $"341 farLimit 超過で entry <= exit です: {tooFar}");

            // 透視区間：near クランプ（ボックス内部が near より手前）
            Vector2 perspInside = WaxDensityFieldRenderer.ComputePerspectiveRayInterval(
                new Vector3(64f, 48f, 64f), Vector3.forward, Vector3.forward, size,
                nearClip: 5f, farClip: 1000f, voxelSize: 0.5f);
            Require(Mathf.Abs(perspInside.x - 10f) <= IntervalTolerance
                && Mathf.Abs(perspInside.y - 64f) <= IntervalTolerance,
                $"341 透視 near クランプが不正です: {perspInside}");

            // 透視区間：ボックス全体が near より手前
            Vector2 perspBeforeNear = WaxDensityFieldRenderer.ComputePerspectiveRayInterval(
                new Vector3(64f, 48f, -20f), Vector3.forward, Vector3.forward, size,
                nearClip: 200f, farClip: 1000f, voxelSize: 0.5f);
            Require(perspBeforeNear.x > perspBeforeNear.y,
                $"341 透視 near 手前ボックスで entry <= exit です: {perspBeforeNear}");

            // 透視区間：farClip 超過
            Vector2 perspTooFar = WaxDensityFieldRenderer.ComputePerspectiveRayInterval(
                new Vector3(64f, 48f, -100f), Vector3.forward, Vector3.forward, size,
                nearClip: 5f, farClip: 40f, voxelSize: 0.5f);
            Require(perspTooFar.x > perspTooFar.y,
                $"341 透視 farClip 超過で entry <= exit です: {perspTooFar}");

            // 透視区間：斜めレイ（cosAngle 補正）
            Vector3 obliqueDir = new Vector3(0.3f, 0f, 1f).normalized;
            float cosA = Vector3.Dot(obliqueDir, Vector3.forward);
            Vector2 perspOblique = WaxDensityFieldRenderer.ComputePerspectiveRayInterval(
                new Vector3(64f, 48f, 64f), obliqueDir, Vector3.forward, size,
                nearClip: 5f, farClip: 1000f, voxelSize: 0.5f);
            float expectedNearVoxel = (5f / cosA) / 0.5f;
            Require(Mathf.Abs(perspOblique.x - expectedNearVoxel) <= IntervalTolerance
                && perspOblique.y > perspOblique.x,
                $"341 透視斜めレイの nearVoxel が不正です: {perspOblique} vs {expectedNearVoxel}");

            onJudgmentLine?.Invoke("PASS 341 境界ボックス交差（正面・斜め・外れ・軸平行・内部・near/farクランプ）");
        }
    }
}
#endif
