#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public static class WaxCutPatternChecks
    {
        [MenuItem("シーリングワックス/検証/07-1 柄を切り出す")]
        public static void Run()
        {
            Require(SystemInfo.supportsComputeShaders, "検証には Compute Shader 対応環境が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            CheckCut(fluid);
            Debug.Log("07-1 合格：輪郭、未固化粒子の除外、凹凸・色の筋・閉塞の欠け・残留気泡の保持、質量・色の保存。");
        }

        private static void CheckCut(WaxFluidSimulation fluid)
        {
            // 仮の制御配置。斜めに押した溝の入口を塞ぎ、盛り上がりと赤・金の筋、未固化の箇所を用意する。
            const float center = 4f;
            const float degrees = 5f;
            const float height = WaxFluidDemo.AirTrialEndHeight;
            float tilt = degrees * Mathf.Deg2Rad;
            float width = WaxFluidSimulation.DefaultGrooveWidth;
            var grid = new WaxTrappedAir();
            grid.Sample(Array.Empty<Vector4>(), 0, width, false, height, tilt, center);
            var points = new List<Vector4>
            {
                new(center, height + 0.4f, 0f, 1f), // 帯内の盛り上がり
                new(center, 1f, 0f, 1f),            // 帯内の低い層
                new(center, 1f, 2f, 1f),            // 帯内の未固化蝋
                new(center + 3f, 1f, 0f, 1f),       // 円の中、帯の外
                new(center, 1f, 13f, 1f),           // 円の外、帯幅の中
                new(center + width * 0.5f, 1f, 0f, 1f) // 帯の境界
            };
            for (int i = 0; i < grid.SampleCount; i++)
            {
                Vector3 local = grid.LocalPoint(i);
                if (local.y > WaxFluidSimulation.GrooveDepth * 0.5f) continue;
                float mouthY = height + Mathf.Tan(tilt) * local.x - WaxFluidSimulation.Spacing * 0.5f;
                points.Add(new Vector4(center + local.x, mouthY, local.z, 1f));
            }

            var colors = new int[points.Count];
            var thermal = new Vector4[points.Count];
            for (int i = 0; i < points.Count; i++)
            {
                colors[i] = i % 2 == 0 ? WaxParticleColor.Units : 0;
                thermal[i] = i == 2 ? new Vector4(80f, 1f, 0f, 0f) : new Vector4(25f, 1f, 1f, 0f);
            }
            fluid.ResetMelting();
            Require(fluid.TryAppendParticles(points.ToArray(), points.Count, colors, 80f), "制御配置を用意できません。");
            Require(fluid.CutPattern(WaxCutPattern.Groove, center, width, Array.Empty<Vector3>()) == null,
                "溶かす試験で切り出せました。");
            Require(fluid.CapturePouredWax(), "試験用の蝋を押印へ引き継げません。");
            fluid.Reset();
            Require(fluid.CutPattern(WaxCutPattern.Groove, center, width, Array.Empty<Vector3>()) == null,
                "未固化の蝋だけで切り出せました。");
            fluid.ThermalState.SetData(thermal);

            var bubbles = new WaxBubble[WaxFluidSimulation.BubbleCapacity];
            foreach (int host in new[] { 0, 2, 3, 4 })
            {
                Vector4 p = points[host];
                bubbles[host] = new WaxBubble
                {
                    PositionRadius = new Vector4(p.x + 0.1f, p.y, p.z, 0.3f),
                    OffsetHost = new Vector4(0.1f, 0f, 0f, host),
                    State = new Vector4(host == 2 ? 1f : 2f, 1f, 0f, 1f)
                };
            }
            fluid.Bubbles.SetData(bubbles);
            fluid.SetClosedGrooveEnds(true);
            fluid.MeasureTrappedAir(true, height, tilt, center);
            Vector3[] cells = fluid.CaptureCutMissingCells(height, tilt, center);
            Require(cells.Length > 0 && fluid.TrappedAir.AirVolume > 0f, "閉塞による欠けを準備できません。");

            Vector4[] before = Positions(fluid);
            long redBefore = fluid.ReadColorTotals();
            var groove = fluid.CutPattern(WaxCutPattern.Groove, center, width, cells);
            var circle = fluid.CutPattern(WaxCutPattern.Circle, center, width, cells);
            Require(groove != null && circle != null, "固化した蝋を切り出せません。");
            Require(groove.InPart[0] && groove.InPart[1] && !groove.InPart[2] && !groove.InPart[3]
                && !groove.InPart[4] && groove.InPart[5] && circle.InPart[3] && !circle.InPart[4]
                && circle.PartCount == groove.PartCount + 1, "帯と円の輪郭、境界または未固化の判定が不正です。");
            Require(groove.Positions[0].y > groove.Positions[1].y && groove.RedUnits[0] != groove.RedUnits[1],
                "パーツの凹凸または色の筋が失われました。");
            Require(groove.MissingCells.Length == cells.Length, "帯内の閉塞による欠けが失われました。");
            for (int i = 0; i < cells.Length; i++)
                Require(groove.MissingCells[i].Equals(cells[i]), "欠けの位置が変わりました。");
            var narrower = fluid.CutPattern(WaxCutPattern.Groove, center, width / 3f, cells);
            Require(narrower != null && narrower.MissingCells.Length < cells.Length, "帯外の欠けが除外されません。");
            Require(groove.BubbleCount == 1 && groove.ContainsBubble(groove.Bubbles[0])
                && circle.BubbleCount == 2, "残留気泡が追従先の所属を引き継げません。");

            var actualThermal = new Vector4[points.Count];
            var actualColors = new int[points.Count];
            var actualBubbles = new WaxBubble[bubbles.Length];
            fluid.ThermalState.GetData(actualThermal, 0, 0, points.Count);
            fluid.RedUnits.GetData(actualColors, 0, 0, points.Count);
            fluid.Bubbles.GetData(actualBubbles);
            SameAll(before, Positions(fluid), "切り出しで元の位置が変わりました。");
            SameAll(before, groove.Positions, "切り出し記録の位置が変わりました。");
            SameAll(thermal, groove.ThermalState, "切り出し記録の固化状態または温度が変わりました。");
            SameAll(thermal, actualThermal, "元の固化状態または温度が変わりました。");
            int inside = 0, outside = 0;
            long insideRed = 0, outsideRed = 0;
            for (int i = 0; i < points.Count; i++)
            {
                Require(groove.RedUnits[i] == colors[i] && actualColors[i] == colors[i], "粒子ごとの色配合が変わりました。");
                if (groove.InPart[i]) { inside++; insideRed += groove.RedUnits[i]; }
                else { outside++; outsideRed += groove.RedUnits[i]; }
            }
            for (int i = 0; i < bubbles.Length; i++)
            {
                SameBubble(bubbles[i], groove.Bubbles[i]);
                SameBubble(bubbles[i], actualBubbles[i]);
            }
            Require(inside == groove.PartCount && inside + outside == fluid.Count && fluid.Count == points.Count,
                "切り出しで質量が変わりました。");
            Require(insideRed + outsideRed == redBefore && fluid.ReadColorTotals() == redBefore
                && (long)(inside + outside) * WaxParticleColor.Units - insideRed - outsideRed
                    == (long)points.Count * WaxParticleColor.Units - redBefore,
                "切り出しで赤または金の総量が変わりました。");
        }

        private static void SameBubble(WaxBubble expected, WaxBubble actual)
        {
            Same(expected.PositionRadius, actual.PositionRadius, "気泡の位置または半径が変わりました。");
            Same(expected.OffsetHost, actual.OffsetHost, "気泡の追従先または相対位置が変わりました。");
            Same(expected.State, actual.State, "気泡の状態が変わりました。");
        }
    }
}
#endif
