// ChartJudge.cs
// 入力・判定(良/可/不可)・コンボ・スコア・連打・風船
//
// 操作: ドン = F / J   カッ = D / K
// ChartPlayer と同じオブジェクト(または別オブジェクト)に付けて、Player を割り当てる。

using System;
using System.Collections.Generic;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace TjaPlayer
{
    public enum HitType { Don, Ka }

    public enum JudgeResult { Great, Good, Ok, Bad }

    /// <summary>スコアの計算方式</summary>
    public enum ScoreMode
    {
        Standard = 0,   // SCOREINIT + SCOREDIFF × コンボ倍率。ゴーゴー中は1.2倍
        Static = 1      // 1ノーツの点数が固定(SCOREDIFFを0として扱う)。ゴーゴーのボーナスなし
    }

    /// <summary>スコア方式の設定。PlayerPrefs に保存される(設定画面から変更する用)</summary>
    public static class ScoreModeSettings
    {
        const string Key = "ScoreMode";

        public static ScoreMode Mode
        {
            get { return (ScoreMode)PlayerPrefs.GetInt(Key, (int)ScoreMode.Standard); }
            set
            {
                PlayerPrefs.SetInt(Key, (int)value);
                PlayerPrefs.Save();
            }
        }
    }

    public struct JudgeEvent
    {
        public int Index;            // ChartPlayer.Notes 内のインデックス
        public TjaNote Note;
        public JudgeResult Result;
        public double Error;         // 秒。+ なら遅い。未入力のミスは NaN
        public bool IsMiss { get { return double.IsNaN(Error); } }
    }

    /// <summary>キー入力。Input System / 旧 Input Manager のどちらでも動く</summary>
    internal static class JudgeInput
    {
        public static void Poll(List<HitType> buffer)
        {
            buffer.Clear();
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb == null) return;
            if (kb.fKey.wasPressedThisFrame) buffer.Add(HitType.Don);
            if (kb.jKey.wasPressedThisFrame) buffer.Add(HitType.Don);
            if (kb.dKey.wasPressedThisFrame) buffer.Add(HitType.Ka);
            if (kb.kKey.wasPressedThisFrame) buffer.Add(HitType.Ka);
#elif ENABLE_LEGACY_INPUT_MANAGER
            if (Input.GetKeyDown(KeyCode.F)) buffer.Add(HitType.Don);
            if (Input.GetKeyDown(KeyCode.J)) buffer.Add(HitType.Don);
            if (Input.GetKeyDown(KeyCode.D)) buffer.Add(HitType.Ka);
            if (Input.GetKeyDown(KeyCode.K)) buffer.Add(HitType.Ka);
#endif
        }
    }

    // ChartPlayer(order 0)がSongTimeを更新したあとに実行する
    [DefaultExecutionOrder(100)]
    public class ChartJudge : MonoBehaviour
    {
        [SerializeField] ChartPlayer player;

        [Header("スコア")]
        [Tooltip("Standard: コンボ数でSCOREDIFFが増え、ゴーゴー中は1.2倍\n" +
                 "Static: 1ノーツの点数が固定(SCOREDIFFを0として扱う)。ゴーゴーのボーナスなし")]
        [SerializeField] ScoreMode scoreMode = ScoreMode.Standard;
        [Tooltip("オンなら ScoreModeSettings(設定画面の値)を使う。オフなら上の Score Mode を使う")]
        [SerializeField] bool followScoreSettings = true;

        [Header("判定幅(ms)  ※アーケード準拠の初期値")]
        [Tooltip("良の上の判定(Great)。得点は良と同じ。オフなら良として扱う")]
        [SerializeField] bool useGreat = true;
        [Tooltip("Greatの判定幅(ms)。良の判定幅より大きくしても、良の幅までに丸められる")]
        [SerializeField] float greatMs = 16f;
        [SerializeField] float goodMs = 25.025f;
        [SerializeField] float okMs = 75.075f;
        [SerializeField] float badMs = 108.442f;
        [Tooltip("ノーツと違う色を判定幅内で叩いたら不可にする")]
        [SerializeField] bool wrongColorIsBad = true;
        [Tooltip("大音符の両手打ちとみなす2発目の猶予")]
        [SerializeField] float bigNoteWindowMs = 50f;
        [Tooltip("入力遅延の補正(ms)。+ にすると判定が早く扱われる")]
        [SerializeField] float inputOffsetMs = 0f;

        [Header("連打・風船")]
        [SerializeField] int rollPoints = 100;
        [SerializeField] int bigRollPoints = 200;
        [SerializeField] int balloonHitPoints = 300;
        [SerializeField] int balloonBreakPoints = 5000;
        [Tooltip("オフならドン(面)だけで風船が割れる")]
        [SerializeField] bool balloonAcceptsRim = false;

        [Header("効果音")]
        [SerializeField] AudioSource se;
        [SerializeField] AudioClip donSe;
        [SerializeField] AudioClip kaSe;

        [Header("デバッグ")]
        [SerializeField] bool autoPlay = false;
        [SerializeField] float autoRollPerSecond = 15f;
        [SerializeField] bool showDebugGui = true;

        // --- 公開(HUDから参照) ---
        public int Score { get; private set; }
        public int Combo { get; private set; }
        public int MaxCombo { get; private set; }
        public int GreatCount { get; private set; }
        public int GoodCount { get; private set; }
        public int OkCount { get; private set; }
        public int BadCount { get; private set; }     // 見逃し + 色違い
        public int TotalHitNotes { get; private set; }   // ドン/カッの総数
        public int RollCount { get; private set; }    // 連打の総打数

        public event Action<JudgeEvent> OnJudged;
        public event Action<HitType> OnDrumHit;              // 打つたびに(太鼓のアニメ用)
        public event Action<TjaNote, int> OnRollHit;         // (連打ノーツ, この連打の打数)
        public event Action<TjaNote, int> OnBalloonHit;      // (風船ノーツ, 現在の打数)
        public event Action<TjaNote> OnBalloonBroken;

        // --- 内部 ---
        IReadOnlyList<TjaNote> notes;
        bool[] done;
        int cursor;                     // 未処理の最初のノーツ
        bool initialized;
        int scoreInit, scoreDiff;
        ScoreMode activeMode = ScoreMode.Standard;

        /// <summary>この演奏で使っているスコア方式</summary>
        public ScoreMode ActiveScoreMode { get { return activeMode; } }

        int longIndex = -1;             // 連打・風船の打数を数えている対象
        int longHits;
        bool balloonBroken;

        int pendingBig = -1;            // 大音符の2発目待ち
        double pendingBigTime;
        HitType pendingBigType;
        int pendingBigPoints;
        int lastPoints;

        int autoIndex;
        int autoLongIndex = -1;
        double autoNextRoll;

        JudgeEvent lastEvent;
        bool hasLastEvent;
        readonly List<HitType> inputBuffer = new List<HitType>();

        // ------------------------------------------------------------
        // 初期化
        // ------------------------------------------------------------

        void Initialize()
        {
            notes = player.Notes;
            done = new bool[notes.Count];

            TotalHitNotes = 0;
            for (int i = 0; i < notes.Count; i++)
                if (notes[i].IsHitNote) TotalHitNotes++;
            cursor = 0;

            var c = player.CourseData;
            scoreInit = c != null ? c.ScoreInit : 0;
            scoreDiff = c != null ? c.ScoreDiff : 0;
            if (scoreInit == 0 && scoreDiff == 0)
            {
                // 指定がない譜面用の仮の値
                scoreInit = 1000;
                scoreDiff = 200;
            }

            Score = Combo = MaxCombo = GreatCount = GoodCount = OkCount = BadCount = RollCount = 0;
            activeMode = followScoreSettings ? ScoreModeSettings.Mode : scoreMode;
            if (activeMode == ScoreMode.Static)
            {
                // SCOREINIT の2つ目の値(真打用の固定点)があればそれを使う。無ければ1つ目の値
                int fixedPoints = (c != null && c.ScoreInitStatic > 0) ? c.ScoreInitStatic : scoreInit;
                scoreInit = fixedPoints > 0 ? fixedPoints : 1000;
            }

            initialized = true;
        }

        // ------------------------------------------------------------
        // 毎フレーム
        // ------------------------------------------------------------

        void Update()
        {
            if (player == null || !player.IsPlaying) return;
            if (!initialized) Initialize();

            double t = player.SongTime;

            if (autoPlay)
            {
                AutoPlay(t);
            }
            else
            {
                JudgeInput.Poll(inputBuffer);
                double hitTime = t - inputOffsetMs * 0.001;
                for (int i = 0; i < inputBuffer.Count; i++) Hit(inputBuffer[i], hitTime);
            }

            Advance(t);
        }

        /// <summary>時刻 t までに判定幅を過ぎたノーツを見逃しにして、cursor を進める</summary>
        void Advance(double t)
        {
            double bad = badMs * 0.001;

            while (cursor < notes.Count)
            {
                var n = notes[cursor];

                if (done[cursor]) { cursor++; continue; }

                if (n.IsHitNote)
                {
                    if (t - n.Time > bad)
                    {
                        Finish(cursor, JudgeResult.Bad, double.NaN);   // 見逃し(ノーツは流れ続ける)
                        cursor++;
                        continue;
                    }
                    break;
                }

                // 連打・風船: 終了時刻を過ぎたら次へ
                if (t > n.EndTime)
                {
                    done[cursor] = true;
                    cursor++;
                    continue;
                }
                break;
            }
        }

        // ------------------------------------------------------------
        // 打撃
        // ------------------------------------------------------------

        void Hit(HitType type, double t)
        {
            PlaySe(type);
            if (OnDrumHit != null) OnDrumHit(type);

            Advance(t);

            // 大音符の2発目(両手打ち)
            if (pendingBig >= 0)
            {
                if (t - pendingBigTime <= bigNoteWindowMs * 0.001)
                {
                    if (type == pendingBigType)
                    {
                        Score += pendingBigPoints;   // 大音符は小音符の2倍
                        pendingBig = -1;
                        return;
                    }
                }
                else
                {
                    pendingBig = -1;
                }
            }

            if (cursor >= notes.Count) return;
            var n = notes[cursor];

            if (n.IsHitNote)
                HitNote(type, t, cursor, n);
            else if (t >= n.Time && t <= n.EndTime)
                HitLong(type, cursor, n);
        }

        void HitNote(HitType type, double t, int index, TjaNote n)
        {
            double err = t - n.Time;
            double abs = Math.Abs(err);

            if (abs > badMs * 0.001) return;   // 早すぎる打撃は無視

            bool noteIsDon = n.Type == NoteType.Don || n.Type == NoteType.DonBig;
            bool colorOk = noteIsDon == (type == HitType.Don);

            JudgeResult r;
            if (!colorOk)
            {
                if (!wrongColorIsBad) return;
                r = JudgeResult.Bad;
            }
            else if (useGreat && abs <= Math.Min(greatMs, goodMs) * 0.001) r = JudgeResult.Great;
            else if (abs <= goodMs * 0.001) r = JudgeResult.Good;
            else if (abs <= okMs * 0.001) r = JudgeResult.Ok;
            else r = JudgeResult.Bad;

            Finish(index, r, err);

            if (colorOk && r != JudgeResult.Bad && n.IsBig)
            {
                pendingBig = index;
                pendingBigTime = t;
                pendingBigType = type;
                pendingBigPoints = lastPoints;
            }
        }

        void HitLong(HitType type, int index, TjaNote n)
        {
            if (longIndex != index)
            {
                longIndex = index;
                longHits = 0;
                balloonBroken = false;
            }

            if (n.IsRoll)
            {
                longHits++;
                RollCount++;
                Score += n.IsBig ? bigRollPoints : rollPoints;
                if (OnRollHit != null) OnRollHit(n, longHits);
            }
            else if (n.IsBalloon)
            {
                if (balloonBroken) return;
                if (type == HitType.Ka && !balloonAcceptsRim) return;

                longHits++;
                RollCount++;
                Score += balloonHitPoints;
                if (OnBalloonHit != null) OnBalloonHit(n, longHits);

                if (longHits >= n.BalloonCount)
                {
                    balloonBroken = true;
                    Score += balloonBreakPoints;
                    done[index] = true;
                    player.HideNote(index);
                    if (OnBalloonBroken != null) OnBalloonBroken(n);
                }
            }
        }

        /// <summary>ノーツ1個の判定を確定する(コンボ・スコア・イベント)</summary>
        void Finish(int index, JudgeResult r, double err)
        {
            var n = notes[index];
            done[index] = true;
            lastPoints = 0;

            if (r == JudgeResult.Bad)
            {
                Combo = 0;
                BadCount++;
            }
            else
            {
                Combo++;
                if (Combo > MaxCombo) MaxCombo = Combo;
                if (r == JudgeResult.Great) GreatCount++;
                else if (r == JudgeResult.Good) GoodCount++;
                else OkCount++;

                lastPoints = CalcPoints(n, r);
                Score += lastPoints;
            }

            // 叩いたノーツは消す(見逃しは流れ続ける)
            if (!double.IsNaN(err)) player.HideNote(index);

            lastEvent = new JudgeEvent { Index = index, Note = n, Result = r, Error = err };
            hasLastEvent = true;
            if (OnJudged != null) OnJudged(lastEvent);
        }

        /// <summary>
        /// 1ノーツの得点(10点単位で切り捨て)。可は半分。
        ///   Standard: SCOREINIT + SCOREDIFF × コンボ倍率、ゴーゴー中は1.2倍
        ///   Static  : SCOREINIT で固定。コンボ・ゴーゴーの影響を受けない
        /// コンボ数はこのノーツを叩いたあとの値で数える。
        /// </summary>
        int CalcPoints(TjaNote n, JudgeResult r)
        {
            double p;
            if (activeMode == ScoreMode.Static)
            {
                p = scoreInit;
            }
            else
            {
                p = scoreInit + (double)scoreDiff * ComboMultiplier(Combo);
                if (n.Gogo) p *= 1.2;
            }

            if (r == JudgeResult.Ok) p *= 0.5;
            return (int)(p / 10.0) * 10;
        }

        /// <summary>
        /// コンボ数に応じた SCOREDIFF の倍率。
        ///   1〜9    : 0倍(SCOREINIT のみ)
        ///   10〜29  : 1倍
        ///   30〜49  : 2倍
        ///   50〜99  : 4倍
        ///   100〜   : 8倍
        /// </summary>
        static int ComboMultiplier(int combo)
        {
            if (combo >= 100) return 8;
            if (combo >= 50) return 4;
            if (combo >= 30) return 2;
            if (combo >= 10) return 1;
            return 0;
        }

        void PlaySe(HitType type)
        {
            if (se == null) return;
            var clip = type == HitType.Don ? donSe : kaSe;
            if (clip != null) se.PlayOneShot(clip);
        }

        // ------------------------------------------------------------
        // オートプレイ(動作確認用)
        // ------------------------------------------------------------

        void AutoPlay(double t)
        {
            // 通常ノーツ: 時刻ぴったりに叩く
            while (autoIndex < notes.Count && notes[autoIndex].Time <= t)
            {
                var n = notes[autoIndex];
                if (n.IsHitNote)
                {
                    bool don = n.Type == NoteType.Don || n.Type == NoteType.DonBig;
                    var type = don ? HitType.Don : HitType.Ka;
                    Hit(type, n.Time);
                    if (n.IsBig) Hit(type, n.Time);   // 大音符は両手打ち
                }
                autoIndex++;
            }

            // 連打・風船: 一定間隔で叩き続ける
            Advance(t);
            if (cursor < notes.Count)
            {
                var n = notes[cursor];
                if (!n.IsHitNote && t >= n.Time)
                {
                    if (autoLongIndex != cursor)
                    {
                        autoLongIndex = cursor;
                        autoNextRoll = n.Time;
                    }
                    double step = 1.0 / Math.Max(1f, autoRollPerSecond);
                    while (autoNextRoll <= t && autoNextRoll <= n.EndTime)
                    {
                        Hit(HitType.Don, autoNextRoll);
                        autoNextRoll += step;
                    }
                }
            }
        }

        // ------------------------------------------------------------
        // 確認用の簡易表示(TextMeshProのHUDを作るまでの仮)
        // ------------------------------------------------------------

        void OnGUI()
        {
            if (!showDebugGui || !initialized) return;

            var style = new GUIStyle(GUI.skin.label) { fontSize = 22 };
            string last = "-";
            if (hasLastEvent)
            {
                string name = lastEvent.Result == JudgeResult.Great ? "GREAT" :
                              lastEvent.Result == JudgeResult.Good ? "良" :
                              lastEvent.Result == JudgeResult.Ok ? "可" : "不可";
                last = lastEvent.IsMiss
                    ? name + " (見逃し)"
                    : string.Format("{0} ({1:+0.0;-0.0}ms)", name, lastEvent.Error * 1000.0);
            }

            GUI.Label(new Rect(20, 20, 600, 200),
                string.Format("Score {0}\nCombo {1}  (Max {2})\nGreat {3}  良 {4}  可 {5}  不可 {6}\n連打 {7}\n{8}",
                    Score, Combo, MaxCombo, GreatCount, GoodCount, OkCount, BadCount, RollCount, last),
                style);
        }
    }
}
