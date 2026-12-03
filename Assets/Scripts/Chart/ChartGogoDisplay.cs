// ChartGogoDisplay.cs
// ゴーゴータイム中にレーン背景の光(スプライト)をフェードイン/アウトさせる。
// 区間は TJA の #GOGOSTART 〜 #GOGOEND から取得し、音源の再生位置で判定する。

using System;
using UnityEngine;

namespace TjaPlayer
{
    // ChartPlayer が SongTime を更新したあとに実行する
    [DefaultExecutionOrder(200)]
    public class ChartGogoDisplay : MonoBehaviour
    {
        [SerializeField] ChartPlayer player;

        [Header("表示するスプライト")]
        [Tooltip("ゴーゴー中だけ表示するレーン背景の光など。複数指定できる")]
        [SerializeField] SpriteRenderer[] glowSprites;

        [Header("フェード")]
        [SerializeField] float fadeInSeconds = 0.15f;
        [SerializeField] float fadeOutSeconds = 0.35f;

        /// <summary>現在ゴーゴータイム中か</summary>
        public bool IsGogo { get; private set; }

        /// <summary>切り替わった瞬間に呼ばれる(true=開始 / false=終了)。エフェクト用</summary>
        public event Action<bool> Changed;

        float[] maxAlpha;       // スプライト本来のアルファ(これを上限にする)
        float level;            // 0〜1 の表示の強さ
        float appliedLevel = -1f;

        void Awake()
        {
            int n = glowSprites != null ? glowSprites.Length : 0;
            maxAlpha = new float[n];
            for (int i = 0; i < n; i++)
            {
                if (glowSprites[i] != null) maxAlpha[i] = glowSprites[i].color.a;
            }
            ApplyLevel(0f);
        }

        void Update()
        {
            if (player == null || !player.IsPlaying) return;

            bool now = Evaluate(player.SongTime);
            if (now != IsGogo)
            {
                IsGogo = now;
                if (Changed != null) Changed(now);
            }

            float target = IsGogo ? 1f : 0f;
            float duration = IsGogo ? fadeInSeconds : fadeOutSeconds;
            level = duration <= 0f
                ? target
                : Mathf.MoveTowards(level, target, Time.deltaTime / duration);

            if (level != appliedLevel) ApplyLevel(level);
        }

        /// <summary>時刻 t がゴーゴー区間に入っているか</summary>
        bool Evaluate(double t)
        {
            var ranges = player.GogoRanges;
            for (int i = 0; i < ranges.Count; i++)
            {
                if (t >= ranges[i].Start && t < ranges[i].End) return true;
            }
            return false;
        }

        void ApplyLevel(float value)
        {
            appliedLevel = value;
            if (glowSprites == null) return;

            for (int i = 0; i < glowSprites.Length; i++)
            {
                var sr = glowSprites[i];
                if (sr == null) continue;

                var c = sr.color;
                c.a = maxAlpha[i] * value;
                sr.color = c;
            }
        }
    }
}
