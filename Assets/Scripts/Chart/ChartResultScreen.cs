// ChartResultScreen.cs
// リザルト画面。ChartFlow から Show() で呼ぶか、
// リザルト専用シーンに置いて「Show From Last On Start」をオンにする。

using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

namespace TjaPlayer
{
    public class ChartResultScreen : MonoBehaviour
    {
        [Tooltip("表示/非表示を切り替えるパネル全体。同じシーンで使う場合は最初は非アクティブにしておく")]
        [SerializeField] GameObject root;

        [Header("テキスト")]
        [SerializeField] TMP_Text titleText;
        [SerializeField] TMP_Text subtitleText;
        [SerializeField] TMP_Text scoreText;
        [SerializeField] TMP_Text greatText;
        [SerializeField] TMP_Text goodText;
        [SerializeField] TMP_Text okText;
        [SerializeField] TMP_Text badText;
        [SerializeField] TMP_Text rollText;
        [SerializeField] TMP_Text maxComboText;

        [Header("クリアゲージ")]
        [Tooltip("ゲージの最終値(%)。ゲージが無いときは非表示")]
        [SerializeField] TMP_Text gaugeText;
        [Tooltip("クリア / 未クリアの表示。ゲージが無いときは非表示")]
        [SerializeField] TMP_Text clearText;
        [SerializeField] string clearLabel = "CLEAR";
        [SerializeField] string failedLabel = "FAILED";
        [SerializeField] Color clearColor = new Color(1f, 0.85f, 0.2f);
        [SerializeField] Color failedColor = new Color(0.6f, 0.65f, 0.8f);
        [Tooltip("全良 / フルコンボの表示(該当しなければ非表示)")]
        [SerializeField] TMP_Text awardText;
        [SerializeField] string allGoodLabel = "全良";
        [SerializeField] string fullComboLabel = "フルコンボ";

        [Header("演出・操作")]
        [Tooltip("スコアが0から結果の値まで増える時間(秒)")]
        [SerializeField] float scoreCountUpSeconds = 1.5f;
        [Tooltip("表示直後はこの時間だけ入力を受け付けない(連打の持ち越し防止)")]
        [SerializeField] float inputLockSeconds = 1f;
        [Tooltip("専用シーンで使う場合: 開始時に ChartResultData.Last を表示する")]
        [SerializeField] bool showFromLastOnStart = false;

        [Header("シーン遷移")]
        [Tooltip("決定キーを押したときに移動するシーン名(Build Settings に登録が必要)。空なら移動しない")]
        [SerializeField] string songSelectSceneName = "SongSelect";

        [Tooltip("ドン/カッのキー(F/J/D/K)が押されたときに、シーン移動に加えて呼ばれる(任意)")]
        public UnityEvent onContinue;

        ChartResultData data;
        bool shown;
        float timer;
        int lastScoreText = -1;
        readonly System.Collections.Generic.List<HitType> input = new System.Collections.Generic.List<HitType>();

        void Start()
        {
            if (showFromLastOnStart && ChartResultData.Last != null)
            {
                Show(ChartResultData.Last);
            }
        }

        public void Show(ChartResultData result)
        {
            data = result;
            shown = true;
            timer = 0f;
            lastScoreText = -1;

            if (root != null) root.SetActive(true);

            SetLabel(titleText, result.Title);
            SetLabel(subtitleText, result.Subtitle);

            SetNumber(greatText, result.GreatCount);
            SetNumber(goodText, result.GoodCount);
            SetNumber(okText, result.OkCount);
            SetNumber(badText, result.BadCount);
            SetNumber(rollText, result.RollCount);
            SetNumber(maxComboText, result.MaxCombo);

            // ゲージ: 10000 = 100%
            if (gaugeText != null)
            {
                gaugeText.gameObject.SetActive(result.HasGauge);
                if (result.HasGauge) gaugeText.SetText("{0}%", result.Gauge / 100);
            }
            if (clearText != null)
            {
                string label = !result.HasGauge ? "" : (result.IsCleared ? clearLabel : failedLabel);
                SetLabel(clearText, label);
                if (result.HasGauge) clearText.color = result.IsCleared ? clearColor : failedColor;
            }
            SetNumber(scoreText, 0);

            if (awardText != null)
            {
                string label = result.IsAllGood ? allGoodLabel :
                               result.IsFullCombo ? fullComboLabel : "";
                SetLabel(awardText, label);
            }
        }

        void Update()
        {
            if (!shown) return;

            timer += Time.deltaTime;

            // スコアのカウントアップ(最初は速く、終わりに向かってゆっくり)
            if (scoreText != null)
            {
                float t = scoreCountUpSeconds <= 0f ? 1f : Mathf.Clamp01(timer / scoreCountUpSeconds);
                float eased = 1f - (1f - t) * (1f - t);
                int v = (int)(data.Score * eased);
                if (t >= 1f) v = data.Score;
                if (v != lastScoreText)
                {
                    lastScoreText = v;
                    scoreText.SetText("{0}", v);
                }
            }

            // 決定入力
            if (timer >= inputLockSeconds)
            {
                JudgeInput.Poll(input);
                if (input.Count > 0)
                {
                    shown = false;   // 二重に呼ばない
                    onContinue.Invoke();
                    GoToSongSelect();
                }
            }
        }

        /// <summary>曲選択シーンへ戻る(ボタンなどからも呼べる)</summary>
        public void GoToSongSelect()
        {
            if (string.IsNullOrEmpty(songSelectSceneName)) return;
            SceneManager.LoadScene(songSelectSceneName);
        }

        // ------------------------------------------------------------

        static void SetNumber(TMP_Text text, int value)
        {
            if (text != null) text.SetText("{0}", value);
        }

        /// <summary>文字を設定する。空なら非表示にする(Dynamicフォントは先に文字を生成する)</summary>
        static void SetLabel(TMP_Text text, string value)
        {
            if (text == null) return;

            bool has = !string.IsNullOrEmpty(value);
            text.gameObject.SetActive(has);
            if (!has) return;

            if (text.font != null)
            {
                string missing;
                text.font.TryAddCharacters(value, out missing);
            }
            text.text = value;
        }
    }
}
