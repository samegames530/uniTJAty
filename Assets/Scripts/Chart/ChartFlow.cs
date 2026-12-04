// ChartFlow.cs
// 曲の終了を検知し、少し待ってからリザルトへ進む。
//   ・Result Scene Name が空     → 同じシーン内の ChartResultScreen を表示する
//   ・Result Scene Name を指定   → そのシーンへ移動する(結果は ChartResultData.Last で渡す)

using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TjaPlayer
{
    /// <summary>リザルトに渡す結果。シーンをまたぐときは Last に入れて受け渡す</summary>
    public class ChartResultData
    {
        public static ChartResultData Last;

        public string Title = "";
        public string Subtitle = "";
        public CourseType Course;
        public int Level;

        public int Score;
        public int GreatCount;
        public int GoodCount;
        public int OkCount;
        public int BadCount;
        public int RollCount;
        public int MaxCombo;
        public int TotalHitNotes;

        public bool HasGauge;        // ゲージがあるか(ChartFlow に ChartGauge を割り当てたとき)
        public int Gauge;            // 0〜10000
        public int ClearLine;
        public bool IsCleared;

        /// <summary>全良: 可も不可も無い</summary>
        public bool IsAllGood
        {
            get { return TotalHitNotes > 0 && OkCount == 0 && BadCount == 0; }
        }

        /// <summary>フルコンボ: 不可が無い(可はあってよい)</summary>
        public bool IsFullCombo
        {
            get { return TotalHitNotes > 0 && BadCount == 0; }
        }
    }

    public class ChartFlow : MonoBehaviour
    {
        [SerializeField] ChartPlayer player;
        [SerializeField] ChartJudge judge;
        [Tooltip("クリアゲージ。割り当てるとリザルトにクリア/未クリアが入る(任意)")]
        [SerializeField] ChartGauge gauge;

        [Header("リザルトへの移行")]
        [Tooltip("曲の終了からリザルトを出すまでの待ち時間(秒)")]
        [SerializeField] float waitSeconds = 3f;
        [Tooltip("空なら同じシーンの Result Screen を表示。指定するとそのシーンへ移動")]
        [SerializeField] string resultSceneName = "";
        [SerializeField] ChartResultScreen resultScreen;
        [Tooltip("リザルト表示時に隠すもの(HUDのCanvasなど)")]
        [SerializeField] GameObject[] hideOnResult;

        bool started;

        void OnEnable()
        {
            if (player != null) player.Finished += OnFinished;
        }

        void OnDisable()
        {
            if (player != null) player.Finished -= OnFinished;
        }

        void OnFinished()
        {
            if (started) return;
            started = true;

            // 終了後の打鍵は結果に影響させない
            if (judge != null) judge.enabled = false;

            StartCoroutine(Run());
        }

        IEnumerator Run()
        {
            yield return new WaitForSeconds(waitSeconds);

            var data = BuildResult();
            ChartResultData.Last = data;

            if (!string.IsNullOrEmpty(resultSceneName))
            {
                SceneManager.LoadScene(resultSceneName);
                yield break;
            }

            for (int i = 0; i < hideOnResult.Length; i++)
                if (hideOnResult[i] != null) hideOnResult[i].SetActive(false);

            if (resultScreen != null) resultScreen.Show(data);
        }

        ChartResultData BuildResult()
        {
            var course = player.CourseData;
            return new ChartResultData
            {
                Title = player.Song != null ? player.Song.Title : "",
                Subtitle = player.Song != null ? player.Song.Subtitle : "",
                Course = course != null ? course.Course : CourseType.Oni,
                Level = course != null ? course.Level : 0,

                Score = judge.Score,
                GreatCount = judge.GreatCount,
                GoodCount = judge.GoodCount,
                OkCount = judge.OkCount,
                BadCount = judge.BadCount,
                RollCount = judge.RollCount,
                MaxCombo = judge.MaxCombo,
                TotalHitNotes = judge.TotalHitNotes,

                HasGauge = gauge != null,
                Gauge = gauge != null ? gauge.Gauge : 0,
                ClearLine = gauge != null ? gauge.ClearLine : 0,
                IsCleared = gauge != null && gauge.IsCleared
            };
        }
    }
}
