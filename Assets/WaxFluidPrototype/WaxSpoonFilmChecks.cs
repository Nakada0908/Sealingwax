#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public static class WaxSpoonFilmChecks
    {
        [MenuItem("シーリングワックス/検証/115 注ぎの膜とシート在庫")]
        public static void Run()
        {
            var batch = new WaxBeadMelting();
            DateTime created = new(2026, 12, 18, 0, 0, 0, DateTimeKind.Utc);
            Require(WaxSpoonFilm.TryCreate(batch, WaxKind.Runny, 1, 0f, 1f, 50f, 42, created, true) == null,
                "仕込み前に膜が生成されました。");
            Require(batch.AddBatch(), "膜検証の仕込みに失敗しました。");
            Require(WaxSpoonFilm.TryCreate(batch, WaxKind.Runny, 0, 0f, 1f, 50f, 42, created, true) == null
                && WaxSpoonFilm.TryCreate(batch, WaxKind.Runny, 1, null, 1f, 50f, 42, created, true) == null
                && WaxSpoonFilm.TryCreate(batch, WaxKind.Runny, 1, 0f, null, 50f, 42, created, true) == null
                && WaxSpoonFilm.TryCreate(batch, WaxKind.Runny, 1, 0f, 1f, null, 42, created, true) == null
                && WaxSpoonFilm.TryCreate(batch, WaxKind.Runny, 1, 1f, 0f, 50f, 42, created, true) == null,
                "加熱停止・初流出・温度の記録がない注ぎで膜が生成されました。");

            float runnyThreshold = WaxThermalModel.SolidificationTemperature(WaxKind.Runny)
                + WaxSpoonFilm.NormalGradeSolidificationMarginCelsius;
            float tenaciousThreshold = WaxThermalModel.SolidificationTemperature(WaxKind.Tenacious)
                + WaxSpoonFilm.NormalGradeSolidificationMarginCelsius;
            float betweenKinds = (runnyThreshold + tenaciousThreshold) / 2f;
            WaxSpoonFilm Create(WaxKind kind, float temperature, int seed, bool fluorine = true) =>
                WaxSpoonFilm.TryCreate(batch, kind, 1, 0f, 1f, temperature, seed, created, fluorine);

            WaxSpoonFilm normal = Create(WaxKind.Runny, runnyThreshold - 0.01f, 43);
            WaxSpoonFilm atThreshold = Create(WaxKind.Runny, runnyThreshold, 44);
            WaxSpoonFilm thin = Create(WaxKind.Runny, runnyThreshold + 0.01f, 42);
            WaxSpoonFilm runnyAtSharedTemperature = Create(WaxKind.Runny, betweenKinds, 46);
            WaxSpoonFilm tenaciousAtSharedTemperature = Create(WaxKind.Tenacious, betweenKinds, 47);
            WaxSpoonFilm hotAfterLongDelay = WaxSpoonFilm.TryCreate(batch, WaxKind.Runny, 1,
                0f, 100f, runnyThreshold + 0.01f, 48, created, true);
            WaxSpoonFilm ordinary = Create(WaxKind.Runny, runnyThreshold - 0.01f, 45, false);
            // 項目115切り分け: 束ね検証を条件ごとに分割し、外れた条件がそのまま分かるようにする。
            Require(thin != null, "膜が生成されませんでした：thin");
            Require(normal != null, "膜が生成されませんでした：normal");
            Require(atThreshold != null, "膜が生成されませんでした：atThreshold");
            Require(runnyAtSharedTemperature != null, "膜が生成されませんでした：runnyAtShared");
            Require(tenaciousAtSharedTemperature != null, "膜が生成されませんでした：tenaciousAtShared");
            Require(hotAfterLongDelay != null, "膜が生成されませんでした：hotAfterLongDelay");
            Require(ordinary != null, "膜が生成されませんでした：ordinary");
            Require(thin.Grade == WaxSpoonFilmGrade.Thin, "膜の等級が一致しません：thin");
            Require(normal.Grade == WaxSpoonFilmGrade.Normal, "膜の等級が一致しません：normal");
            Require(atThreshold.Grade == WaxSpoonFilmGrade.Thin, "膜の等級が一致しません：atThreshold");
            Require(runnyAtSharedTemperature.Grade == WaxSpoonFilmGrade.Thin,
                "膜の等級が一致しません：runnyAtShared");
            Require(tenaciousAtSharedTemperature.Grade == WaxSpoonFilmGrade.Normal,
                "膜の等級が一致しません：tenaciousAtShared");
            Require(hotAfterLongDelay.Grade == WaxSpoonFilmGrade.Thin,
                "膜の等級が一致しません：hotAfterLongDelay");
            Require(normal.CreatedAtUtc == created, "膜の生成時刻が一致しません。");
            Require(normal.MarbleSeed == 43, "膜のシードが一致しません。");
            Require(Mathf.Approximately(normal.SpoonTemperatureAtFirstPour, runnyThreshold - 0.01f),
                "膜の初回注ぎ時スプーン温度が一致しません。");
            Require(normal.HeatingStopToFirstPourSeconds == 1f,
                "膜の加熱停止から初回注ぎまでの秒数が一致しません。");
            Require(normal.Colors.Length == 2, "膜の色数が一致しません。");
            Require(normal.Colors[0].Units == WaxParticleColor.RedUnits,
                "膜の色[0]が赤ではありません。");
            Require(Mathf.Approximately(normal.Colors[0].Fraction, 0.4f),
                "膜の色[0]の割合が0.4ではありません。");
            Require(normal.Colors[1].Units == WaxParticleColor.GoldUnits,
                "膜の色[1]が金ではありません。");
            Require(Mathf.Approximately(normal.Colors[1].Fraction, 0.6f),
                "膜の色[1]の割合が0.6ではありません。");

            var stock = new WaxSpoonFilmStock();
            Require(!stock.TryCollect(normal, false) && stock.Count == 0,
                "通常スプーンで膜が在庫に入りました。");
            Require(!stock.TryCollect(ordinary, true) && stock.Count == 0,
                "通常スプーンで生成した膜が、スプーン切替後に在庫に入りました。");
            for (int i = 0; i < WaxSpoonFilmStock.Capacity; i++)
                Require(stock.TryCollect(normal, true), "上限前にフッ素スプーンの膜を回収できません。");
            Require(stock.Count == WaxSpoonFilmStock.Capacity
                && !stock.TryCollect(thin, true) && stock.Count == WaxSpoonFilmStock.Capacity
                && ReferenceEquals(stock.Sheets[0], normal),
                "10枚上限か、注ぎごとの記録の保持に失敗しました。");
            Debug.Log("[115] PASS 膜の生成条件、等級切替、色構成、フッ素スプーンのみ回収、10枚上限");
        }
    }
}
#endif
