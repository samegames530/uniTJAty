// ChartHud.cs
// TextMeshPro によるコンボ・スコア・判定表示。ChartJudge の状態を読んで表示するだけ。

using System;
using TMPro;
using UnityEngine;

namespace TjaPlayer
{
    [Serializable]
    public class ComboTier
    {
        [Tooltip("このコンボ数以上でこの色")]
        public int minCombo;
        public Color color = Color.white;
    }

    // ChartJudge(order 100)の更新後に実行して、1フレーム遅れを防ぐ
    [DefaultExecutionOrder(200)]
    public class ChartHud : MonoBehaviour
    {
        [SerializeField] ChartJudge judge;

        [Header("曲名")]
        [Tooltip("曲名・サブタイトルの取得元")]
        [SerializeField] ChartPlayer player;
        [SerializeField] TMP_Text titleText;
        [Tooltip("TJAの SUBTITLE。空なら非表示(任意)")]
        [SerializeField] TMP_Text subtitleText;

        [Header("コンボ")]
        [SerializeField] TMP_Text comboText;
        [Tooltip("「コンボ」の文字など。コンボ数と同時に表示/非表示になる(任意)")]
        [SerializeField] GameObject comboLabel;
        [SerializeField] int minComboShown = 10;
        [Tooltip("コンボが増えた瞬間に一瞬大きくなる量")]
        [SerializeField] float punchScale = 0.15f;
        [SerializeField] float punchDuration = 0.1f;
        [SerializeField]
        ComboTier[] tiers =
        {
            new ComboTier { minCombo = 0,   color = Color.white },
            new ComboTier { minCombo = 50,  color = new Color(1f, 0.9f, 0.4f) },
            new ComboTier { minCombo = 100, color = new Color(1f, 0.6f, 0.15f) },
        };

        [Header("スコア")]
        [SerializeField] TMP_Text scoreText;
        [Tooltip("差の何倍/秒で追いつくか。大きいほど速くカウントアップする")]
        [SerializeField] float countUpSpeed = 12f;
        [SerializeField] float countUpMinPerSecond = 1000f;

        [Header("判定表示")]
        [SerializeField] TMP_Text judgeText;
        [Tooltip("この位置(通常は判定円)の上に表示する")]
        [SerializeField] Transform judgeAnchor;
        [Tooltip("判定円からの位置(Canvas上のpx)")]
        [SerializeField] Vector2 judgeOffset = new Vector2(0f, 120f);
        [SerializeField] string greatLabel = "GREAT";
        [SerializeField] string goodLabel = "良";
        [SerializeField] string okLabel = "可";
        [SerializeField] string badLabel = "不可";
        [SerializeField] Color greatColor = new Color(0.45f, 0.95f, 1f);
        [SerializeField] Color goodColor = new Color(1f, 0.75f, 0.1f);
        [SerializeField] Color okColor = Color.white;
        [SerializeField] Color badColor = new Color(0.45f, 0.55f, 1f);
        [SerializeField] float judgePopScale = 0.3f;
        [SerializeField] float judgePopTime = 0.08f;
        [SerializeField] float judgeHoldTime = 0.35f;
        [SerializeField] float judgeFadeTime = 0.15f;
        [Tooltip("表示中に上へ動く距離(px)")]
        [SerializeField] float judgeRise = 20f;

        // --- 内部 ---
        bool titleShown;
        int shownCombo;
        float punchTimer;

        float shownScore;
        int lastScoreText = -1;

        Vector2 judgeBasePos;
        float judgeTimer;
        bool judgeActive;
        Color judgeColor;

        // ------------------------------------------------------------
        // 初期化
        // ------------------------------------------------------------

        void OnEnable()
        {
            if (judge != null) judge.OnJudged += HandleJudged;
        }

        void OnDisable()
        {
            if (judge != null) judge.OnJudged -= HandleJudged;
        }

        void Start()
        {
            SetComboVisible(false);
            if (scoreText != null) scoreText.SetText("0");

            // 曲名は譜面の読み込みが終わってから出す
            if (titleText != null) titleText.gameObject.SetActive(false);
            if (subtitleText != null) subtitleText.gameObject.SetActive(false);

            if (judgeText != null)
            {
                judgeText.alpha = 0f;
                PositionJudgeText();
            }
        }

        /// <summary>判定円のワールド位置を Canvas 上の位置に変換して、判定表示を置く</summary>
        void PositionJudgeText()
        {
            var cam = Camera.main;
            var canvas = judgeText.GetComponentInParent<Canvas>();
            if (judgeAnchor == null || cam == null || canvas == null) return;

            canvas = canvas.rootCanvas;
            var canvasRect = (RectTransform)canvas.transform;
            var rt = judgeText.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);   // 中央基準で置く

            Vector3 screen = cam.WorldToScreenPoint(judgeAnchor.position);
            Camera uiCam = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;

            Vector2 local;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, screen, uiCam, out local))
            {
                judgeBasePos = local + judgeOffset;
                rt.anchoredPosition = judgeBasePos;
            }
        }

        // ------------------------------------------------------------
        // 毎フレーム
        // ------------------------------------------------------------

        void Update()
        {
            UpdateTitle();

            if (judge == null) return;
            UpdateCombo();
            UpdateScore();
            UpdateJudge();
        }

        // --- 曲名 ---

        void UpdateTitle()
        {
            if (titleShown || player == null || player.Song == null) return;
            titleShown = true;

            SetLabel(titleText, player.Song.Title);
            SetLabel(subtitleText, player.Song.Subtitle);
        }

        /// <summary>文字を設定して表示する。空なら非表示にする</summary>
        static void SetLabel(TMP_Text text, string value)
        {
            if (text == null) return;

            bool has = !string.IsNullOrEmpty(value);
            text.gameObject.SetActive(has);
            if (!has) return;

            // Dynamic のフォントアセットなら、表示前に文字を生成しておく(初回表示の引っかかり防止)
            if (text.font != null)
            {
                string missing;
                text.font.TryAddCharacters(value, out missing);
            }
            text.text = value;
        }

        // --- コンボ ---

        void UpdateCombo()
        {
            if (comboText == null) return;

            int combo = judge.Combo;
            if (combo != shownCombo)
            {
                if (combo > shownCombo) punchTimer = 0f;
                shownCombo = combo;

                bool show = combo >= minComboShown;
                SetComboVisible(show);
                if (show)
                {
                    comboText.SetText("{0}", combo);
                    comboText.color = TierColor(combo);
                }
            }

            // 増えた瞬間のポップ
            if (comboText.gameObject.activeSelf)
            {
                if (punchTimer < punchDuration) punchTimer += Time.deltaTime;
                float k = 1f - Mathf.Clamp01(punchTimer / punchDuration);
                comboText.rectTransform.localScale = Vector3.one * (1f + punchScale * k);
            }
        }

        void SetComboVisible(bool visible)
        {
            if (comboText != null) comboText.gameObject.SetActive(visible);
            if (comboLabel != null) comboLabel.SetActive(visible);
        }

        Color TierColor(int combo)
        {
            Color c = Color.white;
            int best = -1;
            for (int i = 0; i < tiers.Length; i++)
            {
                if (combo >= tiers[i].minCombo && tiers[i].minCombo > best)
                {
                    best = tiers[i].minCombo;
                    c = tiers[i].color;
                }
            }
            return c;
        }

        // --- スコア ---

        void UpdateScore()
        {
            if (scoreText == null) return;

            int target = judge.Score;
            if (target < shownScore)
            {
                shownScore = target;   // リスタート時など
            }
            else if (target > shownScore)
            {
                float diff = target - shownScore;
                float speed = Mathf.Max(diff * countUpSpeed, countUpMinPerSecond);
                shownScore = Mathf.MoveTowards(shownScore, target, speed * Time.deltaTime);
            }

            int v = (int)shownScore;
            if (v != lastScoreText)
            {
                lastScoreText = v;
                scoreText.SetText("{0}", v);   // 文字列を作らないのでGCが出ない
            }
        }

        // --- 判定表示 ---

        void HandleJudged(JudgeEvent e)
        {
            if (judgeText == null) return;

            switch (e.Result)
            {
                case JudgeResult.Great:
                    judgeText.SetText(greatLabel);
                    judgeColor = greatColor;
                    break;
                case JudgeResult.Good:
                    judgeText.SetText(goodLabel);
                    judgeColor = goodColor;
                    break;
                case JudgeResult.Ok:
                    judgeText.SetText(okLabel);
                    judgeColor = okColor;
                    break;
                default:
                    judgeText.SetText(badLabel);
                    judgeColor = badColor;
                    break;
            }

            judgeTimer = 0f;
            judgeActive = true;
        }

        void UpdateJudge()
        {
            if (judgeText == null || !judgeActive) return;

            judgeTimer += Time.deltaTime;
            float total = judgePopTime + judgeHoldTime + judgeFadeTime;

            if (judgeTimer >= total)
            {
                judgeActive = false;
                judgeText.alpha = 0f;
                return;
            }

            // ポップ: 大きい状態から通常サイズへ
            float pop = Mathf.Clamp01(judgeTimer / judgePopTime);
            float scale = 1f + judgePopScale * (1f - EaseOut(pop));
            judgeText.rectTransform.localScale = Vector3.one * scale;

            // ゆっくり上へ
            float rise = EaseOut(Mathf.Clamp01(judgeTimer / total)) * judgeRise;
            judgeText.rectTransform.anchoredPosition = judgeBasePos + new Vector2(0f, rise);

            // 最後の一定時間でフェードアウト
            float fadeStart = judgePopTime + judgeHoldTime;
            float alpha = judgeTimer < fadeStart ? 1f : 1f - (judgeTimer - fadeStart) / judgeFadeTime;

            var c = judgeColor;
            c.a = alpha;
            judgeText.color = c;
        }

        static float EaseOut(float t)
        {
            return 1f - (1f - t) * (1f - t);
        }
    }
}
