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
            Require(WaxSpoonFilm.TryCreate(batch, 1, 0f, 5f, 75f, 42, created, true) == null,
                "仕込み前に膜が生成されました。");
            Require(batch.AddBatch(), "膜検証の仕込みに失敗しました。");
            Require(WaxSpoonFilm.TryCreate(batch, 0, 0f, 5f, 75f, 42, created, true) == null
                && WaxSpoonFilm.TryCreate(batch, 1, null, 5f, 75f, 42, created, true) == null
                && WaxSpoonFilm.TryCreate(batch, 1, 0f, null, 75f, 42, created, true) == null
                && WaxSpoonFilm.TryCreate(batch, 1, 0f, 5f, null, 42, created, true) == null
                && WaxSpoonFilm.TryCreate(batch, 1, 5f, 4f, 75f, 42, created, true) == null,
                "加熱停止・初流出・温度の記録がない注ぎで膜が生成されました。");

            WaxSpoonFilm thin = WaxSpoonFilm.TryCreate(batch, 1, 0f,
                WaxSpoonFilm.NormalGradeDelaySeconds - 0.01f, 75f, 42, created, true);
            WaxSpoonFilm normal = WaxSpoonFilm.TryCreate(batch, 1, 0f,
                WaxSpoonFilm.NormalGradeDelaySeconds, 75f, 43, created, true);
            WaxSpoonFilm hot = WaxSpoonFilm.TryCreate(batch, 1, 0f,
                WaxSpoonFilm.NormalGradeDelaySeconds, WaxSpoonFilm.NormalGradeMaximumSpoonCelsius + 1f, 44, created, true);
            WaxSpoonFilm ordinary = WaxSpoonFilm.TryCreate(batch, 1, 0f,
                WaxSpoonFilm.NormalGradeDelaySeconds, 75f, 45, created, false);
            Require(thin != null && normal != null && hot != null
                && thin.Grade == WaxSpoonFilmGrade.Thin
                && normal.Grade == WaxSpoonFilmGrade.Normal
                && hot.Grade == WaxSpoonFilmGrade.Thin
                && normal.CreatedAtUtc == created && normal.MarbleSeed == 43
                && normal.Colors.Length == 2
                && normal.Colors[0].Units == WaxParticleColor.RedUnits
                && Mathf.Approximately(normal.Colors[0].Fraction, 0.4f)
                && normal.Colors[1].Units == WaxParticleColor.GoldUnits
                && Mathf.Approximately(normal.Colors[1].Fraction, 0.6f),
                "膜の等級・色割合・シード・生成時刻が一致しません。");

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
