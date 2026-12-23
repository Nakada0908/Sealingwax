#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public static class WaxSpoonFilmPlacementChecks
    {
        [MenuItem("シーリングワックス/検証/個別チェック/注ぎの膜シートを下地に配置（121）")]
        public static void Run()
        {
            var batch = new WaxBeadMelting();
            Require(batch.AddBatch(), "膜シート検証の仕込みに失敗しました。");
            DateTime created = new(2026, 12, 18, 0, 0, 0, DateTimeKind.Utc);
            WaxSpoonFilm first = WaxSpoonFilmChecks.CreateFixtureFilm(batch, WaxSpoonFilm.MediumSizeMinParticles,
                101, created);
            WaxSpoonFilm second = WaxSpoonFilmChecks.CreateFixtureFilm(batch, WaxSpoonFilm.LargeSizeMinParticles,
                102, created.AddSeconds(1));
            var stock = new WaxSpoonFilmStock();
            Require(first != null && second != null && stock.TryAdd(first)
                && stock.TryAdd(second) && stock.Count == 2,
                "検証用の膜シートを2枚在庫に入れられません。");
            Require(stock.TryTake(out WaxSpoonFilm taken) && ReferenceEquals(taken, first)
                && stock.Count == 1 && ReferenceEquals(stock.Sheets[0], second),
                "先に入れた膜シートを1枚取り出せません。");
            Require(stock.TryTake(out WaxSpoonFilm remaining) && ReferenceEquals(remaining, second)
                && stock.Count == 0 && !stock.TryTake(out WaxSpoonFilm empty) && empty == null,
                "在庫が空のときに取り出せるか、残りの膜が違います。");

            var sheet = new WaxSpoonFilmPlacement(taken, 0.25f,
                WaxThinSheetPlacement.DefaultThickness, WaxThinSheetPlacement.DefaultHeatingSeconds);
            Color expected = Color.black;
            foreach (WaxSpoonFilmColor part in taken.Colors)
                expected += WaxParticleColor.ToColor(part.Units) * part.Fraction;
            Require(ReferenceEquals(sheet.Film, first) && sheet.Film.MarbleSeed == 101
                && sheet.Size == first.Size && sheet.Film.Colors == first.Colors
                && Mathf.Approximately(sheet.SplitX, 0.25f)
                && Mathf.Approximately(sheet.Thickness, WaxThinSheetPlacement.DefaultThickness)
                && Vector4.Distance(sheet.ShaderColor, new Vector4(expected.r, expected.g, expected.b, 1f)) < 1e-6f
                && !sheet.IsHeating && !sheet.ReadyToPress && sheet.ShaderShape.z == 1f && sheet.ShaderShape.w == 0f,
                "膜シートの元データ、位置、厚さ、代表色を配置に保持できません。");

            Require(SystemInfo.supportsComputeShaders, "膜シートの加熱検証には Compute Shader が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            Require(sheet.TryStartHeating(fluid) && sheet.IsHeating && !sheet.ReadyToPress
                && !sheet.TryStartHeating(fluid), "膜シートの照射を開始できません。");
            int steps = Mathf.CeilToInt(sheet.HeatingSeconds / WaxFluidSimulation.StepSeconds);
            for (int i = 0; i < steps - 1; i++)
            {
                fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
                sheet.AdvanceHeating(fluid);
                Require(sheet.IsHeating && !sheet.ReadyToPress, "膜シートの照射が指定より早く終わりました。");
            }
            fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
            sheet.AdvanceHeating(fluid);
            Require(!sheet.IsHeating && sheet.ReadyToPress && sheet.ShaderShape.w == 1f
                && !sheet.TryStartHeating(fluid), "膜シートの照射から押印可能な状態に移れません。");
            Debug.Log("[121] PASS 膜シートの先入れ取り出し、元データと代表色の保持、エンボス加熱から押印可能状態への遷移");
        }
    }
}
#endif
