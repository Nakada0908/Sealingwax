#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public static class WaxSpoonStationChecks
    {
        [MenuItem("シーリングワックス/検証/個別チェック/ステーション移動（189）")]
        public static void Run()
        {
            foreach (object _ in RunCore()) { }
            Debug.Log("189 ステーション移動: PASS 3 / FAIL 0");
        }

        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine = null,
            Func<string, float, bool> reportProgress = null)
        {
            Require(SystemInfo.supportsComputeShaders, "189: Compute Shader 対応環境が必要です。");
            ComputeShader shader = AssetDatabase.LoadAssetAtPath<ComputeShader>(
                "Assets/WaxFluidPrototype/WaxFluid.compute");
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(shader != null && lit != null, "189: 流体または仮モデルのシェーダーが見つかりません。");

            var parent = new GameObject("189 station check");
            try
            {
                using var stage = new WaxWorkbenchStage(parent.transform, lit);
                foreach (WaxFurnace furnace in new[] { WaxFurnace.Candle, WaxFurnace.Electric })
                {
                    stage.Update(WaxBaseKind.Marble, furnace, false);
                    Require(stage.FurnaceLocalPosition == WaxWorkbenchStage.FurnaceSidePosition,
                        "炉が待機位置から移動しました。");
                    stage.Update(WaxBaseKind.SiliconeMat, furnace, true);
                    Require(stage.FurnaceLocalPosition == WaxWorkbenchStage.FurnaceSidePosition,
                        "加熱時に炉が移動しました。");
                }
                onJudgmentLine?.Invoke("PASS 炉は両方式・加熱の前後で固定");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(parent);
            }
            yield return null;

            var motion = new WaxSpoonStationMotion();
            var beads = new WaxBeadMelting();
            Require(!motion.CanHeat, "作業場所で加熱 gate が開いています。");
            beads.Heating = motion.CanHeat;
            beads.Step(1f, WaxKind.Runny, null);
            Require(Mathf.Approximately(beads.SpoonTemperature, WaxBeadMelting.AmbientTemperature),
                "作業場所でスプーンが加熱されました。");
            Require(motion.Start(WaxSpoonStation.Furnace) && !motion.CanHeat,
                "移動開始中の加熱 gate が正しくありません。");
            motion.Advance(WaxSpoonStationMotion.Duration * 0.25f);
            Require(motion.Offset.y > 0f && motion.Offset.x == 0f,
                "持ち上げ工程の姿勢が正しくありません。");
            motion.Advance(WaxSpoonStationMotion.Duration);
            Require(motion.CanHeat, "炉到着後に加熱 gate が開きません。");
            beads.Heating = motion.CanHeat;
            beads.Step(1f, WaxKind.Runny, null);
            Require(beads.SpoonTemperature > WaxBeadMelting.AmbientTemperature + 1f,
                "炉でスプーンが加熱されません。");
            float hot = beads.SpoonTemperature;
            Require(motion.Start(WaxSpoonStation.Work) && !motion.CanHeat,
                "帰路の加熱 gate が正しくありません。");
            motion.Advance(WaxSpoonStationMotion.Duration);
            beads.Heating = motion.CanHeat;
            beads.Step(1f, WaxKind.Runny, null);
            Require(beads.SpoonTemperature < hot, "作業場所で冷却されません。");
            onJudgmentLine?.Invoke("PASS 作業場所は非加熱、炉は加熱、帰路は冷却");
            yield return null;

            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            fluid.ResetMelting();
            float y = WaxFluidSimulation.SpoonBaseHeight + WaxFluidSimulation.ParticleRadius;
            var liquid = new[] { new Vector4(-2f, y + 0.4f, 0f, 0f),
                new Vector4(0f, y + 0.4f, 0f, 0f), new Vector4(2f, y + 0.4f, 0f, 0f) };
            Require(fluid.TryAppendParticles(liquid, liquid.Length), "確認用粒子を投入できません。");
            int before = fluid.Count - fluid.ReadPouredCount();
            motion.Reset();
            Require(motion.Start(WaxSpoonStation.Furnace), "炉への移動を開始できません。");
            Move(fluid, motion);
            Require(!motion.IsMoving && motion.Offset == WaxWorkbenchStage.FurnaceSpoonOffset,
                "炉ステーションの真上に到着しません。");
            Require(fluid.Count - fluid.ReadPouredCount() == before && fluid.ReadPouredCount() == 0,
                "炉への移動でスプーン内粒子数が変わりました。");
            Vector4[] atFurnace = Positions(fluid);
            foreach (Vector4 particle in atFurnace)
                Require(particle.x < WaxFluidSimulation.DomainMin.x && particle.w == 0f,
                    "炉でスプーン内粒子がトレイ端に押し戻されました。");
            Require(motion.Start(WaxSpoonStation.Work), "作業場所への移動を開始できません。");
            Move(fluid, motion);
            Require(!motion.IsMoving && motion.Offset == Vector3.zero && fluid.Count - fluid.ReadPouredCount() == before
                && fluid.ReadPouredCount() == 0, "作業場所への移動でスプーン内粒子数が変わりました。");
            onJudgmentLine?.Invoke($"PASS 往復移動でスプーン内 {before} 粒子を保持");
        }

        [MenuItem("シーリングワックス/検証/個別チェック/近傍探索グリッド範囲（197）")]
        public static void RunGridRange()
        {
            foreach (object _ in RunGridRangeCore(Debug.Log)) { }
        }

        internal static IEnumerable<object> RunGridRangeCore(Action<string> onJudgmentLine = null,
            Func<string, float, bool> reportProgress = null)
        {
            Require(SystemInfo.supportsComputeShaders, "197: Compute Shader 対応環境が必要です。");
            ComputeShader shader = AssetDatabase.LoadAssetAtPath<ComputeShader>(
                "Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "197: 流体ソルバーが見つかりません。");

            foreach (WaxParticleResolution resolution in new[] { WaxParticleResolution.Fine, WaxParticleResolution.Standard })
            {
                using var fluid = new WaxFluidSimulation(resolution);
                fluid.Initialize(shader);
                fluid.ResetMelting();
                float support = fluid.NeighborSupport;
                Vector3 gridMin = WaxFluidSimulation.GridMin;
                Vector3 gridMax = WaxFluidSimulation.GridMax;
                Vector3Int size = fluid.GridSize;
                Require(size == Vector3Int.CeilToInt((gridMax - gridMin) / support),
                    $"197 {resolution}: グリッド寸法が範囲と支持半径に一致していません。");
                Require(fluid.SurfaceCellHeads.count == 2 * size.x * size.y * size.z + 1,
                    $"197 {resolution}: cellHeads の要素数がグリッド寸法に一致していません。");
                Vector3 coveredMax = Vector3.Min(gridMax, gridMin + (Vector3)size * support);

                // 水平はスプーン半径、鉛直は実際の底面から縁までを支持半径分広げる。
                float radius = WaxFluidSimulation.SpoonRadius;
                float horizontal = radius + support;
                float rimHeight = WaxFluidSimulation.SpoonCurvature * radius * radius;
                foreach (WaxSpoonStation station in new[] { WaxSpoonStation.Work, WaxSpoonStation.Furnace })
                {
                    Vector3 offset = station == WaxSpoonStation.Furnace ? WaxWorkbenchStage.FurnaceSpoonOffset : Vector3.zero;
                    fluid.SetSpoonPose(0f, 0f, 0f, offset);
                    Vector3 center = fluid.SpoonToWorld.MultiplyPoint3x4(new Vector3(0f, WaxFluidSimulation.SpoonBaseHeight, 0f));
                    Vector3 min = center - new Vector3(horizontal, support, horizontal);
                    Vector3 max = center + new Vector3(horizontal, rimHeight + support, horizontal);
                    Require(min.x >= gridMin.x && min.y >= gridMin.y && min.z >= gridMin.z
                        && max.x <= coveredMax.x && max.y <= coveredMax.y && max.z <= coveredMax.z,
                        $"197 {resolution} {station}: スプーンと支持半径の余白がグリッド範囲外です。 {min}〜{max}");
                }
                onJudgmentLine?.Invoke($"PASS {resolution} 炉・作業場所のスプーンと支持半径の余白を収容（GridSize={size}）");
                yield return null;
            }
        }


        [MenuItem("シーリングワックス/検証/個別チェック/炉上のこぼれ廃棄（191b）")]
        public static void RunOutsideTraySpill()
        {
            foreach (object _ in RunOutsideTraySpillCore(Debug.Log)) { }
        }

        internal static IEnumerable<object> RunOutsideTraySpillCore(Action<string> onJudgmentLine = null,
            Func<string, float, bool> reportProgress = null)
        {
            Require(SystemInfo.supportsComputeShaders, "191b: Compute Shader 対応環境が必要です。");
            ComputeShader shader = AssetDatabase.LoadAssetAtPath<ComputeShader>(
                "Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "191b: 流体ソルバーが見つかりません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);

            foreach (bool wallEnabled in new[] { true, false })
            {
                fluid.ResetMelting();
                fluid.SetContainerWallEnabled(wallEnabled);
                fluid.SetSpoonPose(0f, 0f, 0f, WaxWorkbenchStage.FurnaceSpoonOffset);
                PrepareRimSpill(fluid);
                Vector4 before = Positions(fluid)[0];
                fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
                Vector4 released = Positions(fluid)[0];
                Require(released.w == WaxFluidSimulation.OutsideTrayParticle
                    && released.x < WaxFluidSimulation.DomainMin.x
                    && Vector3.Distance(before, released) < 2f,
                    $"壁={wallEnabled}: ID 0 が炉上で離脱しませんでした。before={before}, after={released}");
                Require(fluid.ReadPouredCount() == 0 && fluid.NormalPouredCount == 0
                    && fluid.SpilledCount == 0 && fluid.OutsideTrayCount == 1
                    && fluid.DiscardedCount == 0 && fluid.ActiveCount == 2 && fluid.SpoonParticleCount == 1,
                    "炉上離脱後のトレイ流出数またはスプーン残量が正しくありません。");
                RequireExcludedFromGrid(fluid);

                fluid.SetStirrer(false, Vector3.zero, Vector3.zero);
                Vector4 previous = released;
                int step = 0;
                while (previous.w != WaxFluidSimulation.DiscardedParticle && step < 240)
                {
                    fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
                    Vector4 particle = Positions(fluid)[0];
                    Require(particle.x < WaxFluidSimulation.DomainMin.x && particle.y < previous.y
                        && Vector3.Distance(previous, particle) < 2f,
                        $"壁={wallEnabled}: ID 0 の落下が不連続です。{previous} → {particle}");
                    if (particle.w != WaxFluidSimulation.DiscardedParticle)
                        Require(particle.w == WaxFluidSimulation.OutsideTrayParticle
                            && particle.y > WaxWorkbenchStage.DeskTopY, "机より上で落下状態が失われました。");
                    previous = particle;
                    step++;
                    if (step % 12 == 0)
                    {
                        if (reportProgress?.Invoke($"壁={wallEnabled} ID 0 落下中", ((wallEnabled ? 0f : 1f) + step / 240f) / 3f) == true)
                            yield break;
                        yield return null;
                    }
                }
                Require(previous.w == WaxFluidSimulation.DiscardedParticle
                    && previous.y <= WaxWorkbenchStage.DeskTopY && step < 240, "机の高さで廃棄されませんでした。");
                Require(fluid.ReadPouredCount() == 0 && fluid.NormalPouredCount == 0 && fluid.SpilledCount == 0
                    && fluid.OutsideTrayCount == 1 && fluid.DiscardedCount == 1
                    && fluid.ActiveCount == 1 && fluid.SpoonParticleCount == 1,
                    "廃棄後の粒子数または流出カウントが正しくありません。");
                RequireExcludedFromGrid(fluid);
                // The discarded ID stays retired when the spoon returns and the
                // grid is rebuilt. Batch capture must not transfer it to the tray.
                fluid.SetSpoonPose(0f, 0f);
                fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
                Vector4[] final = Positions(fluid);
                Same(previous, final[0], "廃棄された ID がスプーンに追従しました。");
                Require(final[1].w == 0f && fluid.ReadPouredCount() == 0
                    && fluid.DiscardedCount == 1 && !fluid.CapturePouredWax(),
                    "廃棄された蝋がトレイへ引き継がれました。");
                onJudgmentLine?.Invoke($"PASS 壁={wallEnabled} ID 0 は炉上から落下し {step} step で廃棄、トレイ流出0・スプーン残り1");
                yield return null;
            }

            fluid.ResetMelting();
            fluid.SetContainerWallEnabled(true);
            PrepareRimSpill(fluid);
            fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
            Require(Positions(fluid)[0].w == 1f && fluid.ReadPouredCount() == 1
                && fluid.NormalPouredCount == 0 && fluid.SpilledCount == 1
                && fluid.OutsideTrayCount == 0 && fluid.DiscardedCount == 0 && fluid.ActiveCount == 2,
                "トレイ domain 内のこぼれが廃棄されました。");
            fluid.SetStirrer(false, Vector3.zero, Vector3.zero);
            for (int step = 0; step < 120; step++)
            {
                fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
                if (step % 12 == 11)
                {
                    if (reportProgress?.Invoke("トレイ内のこぼれ着地", (2f + (step + 1) / 120f) / 3f) == true)
                        yield break;
                    yield return null;
                }
            }
            Vector4 landed = Positions(fluid)[0];
            Require(landed.w == 1f && landed.y >= WaxFluidSimulation.DomainMin.y
                && landed.y <= WaxFluidSimulation.DomainMin.y + fluid.CollisionRadius + 0.1f
                && fluid.ReadPouredCount() == 1 && fluid.CapturePouredWax(),
                "トレイ domain 内のこぼれが通常どおり着地・引き継ぎされません。");
            onJudgmentLine?.Invoke("PASS トレイ内のこぼれは通常どおり着地・引き継ぎ");
        }

        private static void PrepareRimSpill(WaxFluidSimulation fluid)
        {
            fluid.SetWaxKind(WaxKind.Runny);
            fluid.SetSpoonTemperature(fluid.TemperatureLimit);
            float limit = WaxFluidSimulation.SpoonRadius - fluid.CollisionRadius;
            float rimY = WaxFluidSimulation.SpoonBaseHeight
                + WaxFluidSimulation.SpoonCurvature * WaxFluidSimulation.SpoonRadius * WaxFluidSimulation.SpoonRadius;
            Vector3 local = new(-limit + 0.3f, rimY + WaxFluidSimulation.SpillRimHeightMargin + 0.8f, 0f);
            Vector3 target = fluid.SpoonToWorld.MultiplyPoint3x4(local);
            Vector3 control = fluid.SpoonToWorld.MultiplyPoint3x4(
                new Vector3(0f, WaxFluidSimulation.SpoonBaseHeight + fluid.CollisionRadius + 0.5f, 0f));
            var particles = new[] { new Vector4(target.x, target.y, target.z, 0f),
                new Vector4(control.x, control.y, control.z, 0f) };
            Require(fluid.TryAppendParticles(particles, particles.Length, temperature: fluid.TemperatureLimit),
                "こぼれ検証用の粒子を投入できません。");
            fluid.SetStirrer(true, new Vector3(local.x, 8f, local.z), new Vector3(-200f, 0f, 0f));
        }

        private static void RequireExcludedFromGrid(WaxFluidSimulation fluid)
        {
            Vector3Int size = fluid.GridSize;
            int cellCount = size.x * size.y * size.z;
            var heads = new int[2 * cellCount];
            var links = new int[fluid.Count];
            fluid.SurfaceCellHeads.GetData(heads, 0, 0, heads.Length);
            fluid.SurfaceNext.GetData(links, 0, 0, links.Length);
            Require(Array.IndexOf(heads, 0) < 0 && Array.IndexOf(links, 0) < 0,
                "炉上で離脱した ID 0 が近傍グリッドに残っています。");
        }

        private static void Move(WaxFluidSimulation fluid, WaxSpoonStationMotion motion)
        {
            int steps = 0;
            while (motion.IsMoving && steps < 50)
            {
                steps++;
                motion.Advance(WaxSpoonStationMotion.Duration / 48f);
                fluid.SetSpoonPose(0f, 0f, 0f, motion.Offset);
                fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
            }
            Require(!motion.IsMoving && steps <= 48, "48分割の移動時間で停止しません。");
        }
    }
}
#endif
