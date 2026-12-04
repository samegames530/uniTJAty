// ChartGauge.cs
// クリアゲージ。内部は 0〜10000 の整数で管理する。
//
// ・良(Great含む)を1としたとき、可・不可は難易度ごとの割合で増減する
// ・1ノーツあたりの増加量は、譜面の総ノーツ数と難易度から決まる
//     基本増加量 = 10000 / (総ノーツ数 × MAXになる良の割合)
//     → 良が総ノーツの75%(初期値)に達した時点で、ゲージが MAX(10000)になる
// ・連打・風船はゲージに影響しない
// ・クリアラインは難易度ごとに設定(Inspector で変更可)

using System;
using UnityEngine;

namespace TjaPlayer
{
    /// <summary>難易度ごとのゲージの増減とクリアライン</summary>
    [Serializable]
    public class GaugeRule
    {
        public CourseType course;
        [Tooltip("可の増加量(良を1とした割合)")]
        public float okRatio = 0.75f;
        [Tooltip("不可の増減量(良を1とした割合。マイナスで減る)")]
        public float badRatio = -0.5f;
        [Tooltip("ゲージがこの値以上でクリア(0〜10000)")]
        public int clearLine = 6000;
        [Tooltip("良(Great含む)が総ノーツのこの割合に達したとき、ゲージがちょうどMAX(10000)になる。\n" +
                 "他のノーツの増減は含めない、良だけでの計算")]
        [Range(0.1f, 1f)]
        public float fullGaugeGoodRatio = 0.75f;
    }

    /// <summary>現在のコンボ数による増加量の倍率(任意)</summary>
    [Serializable]
    public class GaugeComboTier
    {
        [Tooltip("このコンボ数以上でこの倍率")]
        public int minCombo;
        public float multiplier = 1f;
    }

    public class ChartGauge : MonoBehaviour
    {
        public const int MaxGauge = 10000;

        [SerializeField] ChartPlayer player;
        [SerializeField] ChartJudge judge;

        [Header("難易度ごとの設定")]
        [SerializeField]
        GaugeRule[] rules =
        {
            new GaugeRule { course = CourseType.Easy,   okRatio = 0.75f, badRatio = -0.5f,  clearLine = 6000 },
            new GaugeRule { course = CourseType.Normal, okRatio = 0.75f, badRatio = -0.75f, clearLine = 7000 },
            new GaugeRule { course = CourseType.Hard,   okRatio = 0.75f, badRatio = -1f,    clearLine = 7000 },
            new GaugeRule { course = CourseType.Oni,    okRatio = 0.5f,  badRatio = -2f,    clearLine = 8000 },
            new GaugeRule { course = CourseType.Edit,   okRatio = 0.5f,  badRatio = -2f,    clearLine = 8000 },
        };

        [Header("調整")]
        [Tooltip("全体の増加量の倍率(微調整用)。通常は1のままでよい")]
        [SerializeField] float gainScale = 1f;
        [Tooltip("現在のコンボ数による増加量の倍率。初期値(0以上で1倍)なら影響しない。\n" +
                 "全部良のときの合計が変わらないよう自動で正規化される")]
        [SerializeField]
        GaugeComboTier[] comboTiers =
        {
            new GaugeComboTier { minCombo = 0, multiplier = 1f },
        };

        // --- 公開 ---
        public int Gauge { get; private set; }                       // 0〜10000
        public float Ratio { get { return Gauge / (float)MaxGauge; } }
        public int ClearLine { get { return rule != null ? rule.clearLine : 0; } }
        public bool IsCleared { get { return rule != null && Gauge >= rule.clearLine; } }

        /// <summary>ゲージが変わったときに呼ばれる(引数は新しい値)</summary>
        public event Action<int> Changed;

        // --- 内部 ---
        GaugeRule rule;
        double exact;           // 小数を含む実際の値(整数に丸めて誤差が溜まらないようにする)
        double baseGain;        // 良1つぶんの増加量
        bool ready;

        void OnEnable()
        {
            if (judge != null) judge.OnJudged += OnJudged;
        }

        void OnDisable()
        {
            if (judge != null) judge.OnJudged -= OnJudged;
        }

        void Update()
        {
            // 難易度が分かった時点でクリアラインを使えるようにする(マーカー表示用)
            EnsureRule();
        }

        // ------------------------------------------------------------

        void EnsureRule()
        {
            if (rule != null || player == null || player.CourseData == null) return;

            var course = player.CourseData.Course;
            for (int i = 0; i < rules.Length; i++)
            {
                if (rules[i].course == course)
                {
                    rule = rules[i];
                    return;
                }
            }

            // 設定が無い難易度は、いちばん厳しい設定で代用する
            rule = new GaugeRule { course = course, okRatio = 0.5f, badRatio = -2f, clearLine = 8000 };
        }

        bool EnsureReady()
        {
            if (ready) return true;

            EnsureRule();
            if (rule == null || judge == null || judge.TotalHitNotes <= 0) return false;

            // 全部を良・フルコンボで叩いたときの倍率の合計。これで 10000 を割る
            double sum = 0;
            for (int combo = 1; combo <= judge.TotalHitNotes; combo++)
                sum += ComboMultiplier(combo);

            // 良が総ノーツの fullGaugeGoodRatio に達したところで MAX になるようにする
            double full = rule.fullGaugeGoodRatio > 0 ? rule.fullGaugeGoodRatio : 1.0;
            baseGain = sum > 0 ? MaxGauge * (double)gainScale / (sum * full) : 0;
            ready = true;
            return true;
        }

        float ComboMultiplier(int combo)
        {
            float m = 1f;
            int best = -1;
            for (int i = 0; i < comboTiers.Length; i++)
            {
                if (combo >= comboTiers[i].minCombo && comboTiers[i].minCombo > best)
                {
                    best = comboTiers[i].minCombo;
                    m = comboTiers[i].multiplier;
                }
            }
            return m;
        }

        void OnJudged(JudgeEvent e)
        {
            if (!EnsureReady()) return;

            // judge.Combo は、この判定を反映したあとの値
            double delta;
            switch (e.Result)
            {
                case JudgeResult.Great:
                case JudgeResult.Good:
                    delta = baseGain * ComboMultiplier(judge.Combo);
                    break;
                case JudgeResult.Ok:
                    delta = baseGain * rule.okRatio * ComboMultiplier(judge.Combo);
                    break;
                default:   // 不可(見逃し・色違い)
                    delta = baseGain * rule.badRatio;
                    break;
            }

            exact = Math.Max(0.0, Math.Min(MaxGauge, exact + delta));

            int value = (int)Math.Round(exact);
            if (value != Gauge)
            {
                Gauge = value;
                if (Changed != null) Changed(Gauge);
            }
        }
    }
}
