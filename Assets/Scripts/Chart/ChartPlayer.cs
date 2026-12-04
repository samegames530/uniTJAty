// ChartPlayer.cs
// TJA譜面をdspTime基準でスクロール表示する(表示のみ。判定は未実装)
//
// 前提:
//   ・Orthographicカメラ、1ユニット = 100px(PPU 200の2倍素材 + Orthographic Size 5.4 なら 1920x1080)
//   ・ノーツ素材は SpriteRenderer で表示
//   ・連打の胴体スプライトは Pivot = Left(0, 0.5)、Mesh Type = Full Rect

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

namespace TjaPlayer
{
    [Serializable]
    public class NoteSkin
    {
        [Header("通常")]
        public Sprite don;
        public Sprite ka;
        public Sprite donBig;
        public Sprite kaBig;

        [Header("風船")]
        public Sprite balloon;
        [Tooltip("未設定なら風船を1.3倍で代用")]
        public Sprite kusudama;

        [Header("連打(小)")]
        public Sprite rollHead;
        public Sprite rollBody;
        public Sprite rollTail;

        [Header("連打(大)")]
        public Sprite rollBigHead;
        public Sprite rollBigBody;
        public Sprite rollBigTail;

        [Header("小節線")]
        public Sprite barLine;
    }

    /// <summary>ノーツ1個ぶんの表示オブジェクト(頭・胴体・尻尾)</summary>
    internal class NoteView
    {
        public readonly GameObject Root;
        public readonly SpriteRenderer Head, Body, Tail;

        public NoteView(Transform parent)
        {
            Root = new GameObject("Note");
            Root.transform.SetParent(parent, false);

            Head = Make("Head");
            Body = Make("Body");
            Tail = Make("Tail");

            // 胴体は横にタイル状に繰り返す(スプライトを割り当てる前に設定する)
            Body.drawMode = SpriteDrawMode.Tiled;
            Body.tileMode = SpriteTileMode.Continuous;

            Root.SetActive(false);
        }

        SpriteRenderer Make(string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(Root.transform, false);
            return go.AddComponent<SpriteRenderer>();
        }
    }

    [RequireComponent(typeof(AudioSource))]
    public class ChartPlayer : MonoBehaviour
    {
        [Header("Chart")]
        [Tooltip("絶対パス、または StreamingAssets からの相対パス")]
        [SerializeField] string tjaPath = "Songs/Sample/sample.tja";
        [Tooltip("曲選択で選んだ曲・難易度があれば、下の Tja Path / Course より優先する")]
        [SerializeField] bool useSelection = true;
        [SerializeField] CourseType course = CourseType.Oni;
        [SerializeField] BranchType branch = BranchType.Normal;
        [SerializeField] float leadInSeconds = 2f;
        [Tooltip("音ズレ補正(秒)。+で譜面が遅れて流れる")]
        [SerializeField] float audioOffsetSeconds = 0f;
        [Tooltip("音源の終わりから、終了とみなすまでの余裕(秒)。最後の見逃し判定を済ませるため")]
        [SerializeField] float finishMarginSeconds = 0.5f;

        [Header("Layout (1 unit = 100px)")]
        [Tooltip("判定円。このTransformのX/Yがノーツの判定位置・レーン中央になる")]
        [SerializeField] Transform judgeLine;
        [Tooltip("BPM120・SCROLL1.0 のときの1小節の長さ(ユニット)。12.8 = 1280px")]
        [SerializeField] float measureUnits = 12.8f;
        [SerializeField] float hiSpeed = 1f;
        [Tooltip("画面外にこれだけ余裕を持って生成・破棄する")]
        [SerializeField] float cullMargin = 1.5f;
        [Tooltip("これより先のノーツは処理しない")]
        [SerializeField] float maxLookaheadSeconds = 20f;

        [Header("Skin")]
        [SerializeField] NoteSkin skin;

        // --- 外部公開(判定側で使う) ---
        public double SongTime { get; private set; }   // 音源の再生位置(秒)。再生前はマイナス
        public bool IsPlaying { get; private set; }
        public bool IsFinished { get; private set; }
        public event Action Finished;                  // 曲の終了時に1回だけ呼ばれる
        public TjaSong Song { get; private set; }
        public IReadOnlyList<TjaNote> Notes { get { return notes; } }
        public TjaCourse CourseData { get; private set; }
        public IReadOnlyList<TjaGogoRange> GogoRanges { get { return gogoRanges; } }

        // --- 内部 ---
        AudioSource audioSource;
        List<TjaNote> notes = new List<TjaNote>();
        List<TjaBarLine> bars = new List<TjaBarLine>();
        List<TjaGogoRange> gogoRanges = new List<TjaGogoRange>();

        NoteView[] noteViews;
        bool[] noteHidden;       // 叩かれて消えたノーツ
        SpriteRenderer[] barViews;
        readonly Stack<NoteView> notePool = new Stack<NoteView>();
        readonly Stack<SpriteRenderer> barPool = new Stack<SpriteRenderer>();
        int noteCull, barCull;   // これより前のノーツ・小節線は処理済み

        double dspStart;
        double endTime;          // この時刻(音源基準の秒)で終了
        double lastDsp, lastReal, smoothedDsp;

        float camX, halfWidth;

        // ------------------------------------------------------------
        // 読み込み・開始
        // ------------------------------------------------------------

        void Awake()
        {
            audioSource = GetComponent<AudioSource>();
            audioSource.playOnAwake = false;
        }

        IEnumerator Start()
        {
            // 曲選択から来た場合は、その曲・難易度で始める(プレイシーン単体で試すときは Inspector の値)
            if (useSelection && ChartSelection.HasSelection)
            {
                tjaPath = ChartSelection.TjaPath;
                course = ChartSelection.Course;
            }

            // --- TJA ---
            string path = ResolvePath(tjaPath);
            if (!File.Exists(path))
            {
                Debug.LogError("TJAが見つかりません: " + path);
                yield break;
            }

            Song = TjaParser.Parse(File.ReadAllBytes(path));

            TjaCourse c;
            if (!Song.Courses.TryGetValue(course, out c))
            {
                Debug.LogError("指定の難易度がありません: " + course);
                yield break;
            }
            CourseData = c;
            notes = c.GetNotes(branch);
            bars = c.GetBarLines(branch);
            gogoRanges = c.GetGogoRanges(branch);

            // --- 音源 ---
            string wavePath = Path.Combine(Path.GetDirectoryName(path), Song.Wave);
            if (!File.Exists(wavePath))
            {
                Debug.LogError("音源が見つかりません: " + wavePath);
                yield break;
            }

            AudioClip clip;
            using (var req = UnityWebRequestMultimedia.GetAudioClip(
                       new Uri(wavePath).AbsoluteUri, GetAudioType(wavePath)))
            {
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogError("音源の読み込みに失敗: " + req.error);
                    yield break;
                }
                clip = DownloadHandlerAudioClip.GetContent(req);
            }

            // --- 表示の準備 ---
            var cam = Camera.main;
            camX = cam.transform.position.x;
            halfWidth = cam.orthographicSize * cam.aspect;

            noteViews = new NoteView[notes.Count];
            noteHidden = new bool[notes.Count];
            barViews = new SpriteRenderer[bars.Count];
            noteCull = barCull = 0;

            // --- 再生開始(dspTimeで予約) ---
            double first = 0;
            if (notes.Count > 0) first = Math.Min(first, notes[0].Time);
            if (bars.Count > 0) first = Math.Min(first, bars[0].Time);
            float lead = Mathf.Max(leadInSeconds, (float)(-first) + 1f);

            // 終了時刻 = 音源の長さと最後のノーツの終了の遅いほう + 余裕
            double lastEnd = clip.length;
            for (int i = 0; i < notes.Count; i++)
                if (notes[i].EndTime > lastEnd) lastEnd = notes[i].EndTime;
            endTime = lastEnd + finishMarginSeconds;
            IsFinished = false;

            audioSource.clip = clip;
            dspStart = AudioSettings.dspTime + lead;
            audioSource.PlayScheduled(dspStart);

            lastDsp = smoothedDsp = AudioSettings.dspTime;
            lastReal = Time.realtimeSinceStartupAsDouble;
            IsPlaying = true;
        }

        static string ResolvePath(string p)
        {
            return Path.IsPathRooted(p) ? p : Path.Combine(Application.streamingAssetsPath, p);
        }

        static AudioType GetAudioType(string path)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".ogg": return AudioType.OGGVORBIS;
                case ".wav": return AudioType.WAV;
                case ".mp3": return AudioType.MPEG;
                default: return AudioType.UNKNOWN;
            }
        }

        // ------------------------------------------------------------
        // 時刻
        // ------------------------------------------------------------

        /// <summary>
        /// dspTimeはオーディオバッファ単位(十数ms)で更新されるため、そのまま使うと表示がカクつく。
        /// 更新されない間は実時間で補間し、巻き戻りは防ぐ。
        /// </summary>
        double GetSmoothedDsp()
        {
            double dsp = AudioSettings.dspTime;
            double real = Time.realtimeSinceStartupAsDouble;

            if (dsp != lastDsp)
            {
                lastDsp = dsp;
                lastReal = real;
            }

            double est = lastDsp + (real - lastReal);
            if (est < smoothedDsp) est = smoothedDsp;
            smoothedDsp = est;
            return est;
        }

        // ------------------------------------------------------------
        // 毎フレーム
        // ------------------------------------------------------------

        void Update()
        {
            if (!IsPlaying || judgeLine == null) return;

            SongTime = GetSmoothedDsp() - dspStart - audioOffsetSeconds;

            if (!IsFinished && SongTime >= endTime)
            {
                IsFinished = true;
                if (Finished != null) Finished();
            }

            float judgeX = judgeLine.position.x;
            float y = judgeLine.position.y;
            float k = measureUnits / 240f * hiSpeed;      // 1秒・BPM*SCROLL=1 あたりの移動量
            float left = camX - halfWidth - cullMargin;
            float right = camX + halfWidth + cullMargin;

            UpdateBars(judgeX, y, k, left, right);
            UpdateNotes(judgeX, y, k, left, right);
        }

        /// <summary>1秒あたりの移動量(ユニット)。負のSCROLLは未対応(絶対値で扱う)</summary>
        static float Speed(double bpm, double scroll, float k)
        {
            return Mathf.Abs((float)(bpm * scroll)) * k;
        }

        // ------------------------------------------------------------
        // 小節線
        // ------------------------------------------------------------

        void UpdateBars(float judgeX, float y, float k, float left, float right)
        {
            for (int i = barCull; i < bars.Count; i++)
            {
                var b = bars[i];
                if (b.Time - SongTime > maxLookaheadSeconds) break;

                float x = judgeX + (float)(b.Time - SongTime) * Speed(b.Bpm, b.Scroll, k);

                if (x < left)
                {
                    ReleaseBar(i);
                    if (i == barCull) barCull++;
                    continue;
                }
                if (x > right)
                {
                    ReleaseBar(i);
                    continue;
                }

                if (barViews[i] == null) barViews[i] = AcquireBar();
                barViews[i].transform.position = new Vector3(x, y, 0f);
            }
        }

        SpriteRenderer AcquireBar()
        {
            SpriteRenderer sr;
            if (barPool.Count > 0)
            {
                sr = barPool.Pop();
            }
            else
            {
                var go = new GameObject("BarLine");
                go.transform.SetParent(transform, false);
                sr = go.AddComponent<SpriteRenderer>();
                sr.sprite = skin.barLine;
                sr.sortingOrder = 0;   // ノーツより奥
            }
            sr.gameObject.SetActive(true);
            return sr;
        }

        void ReleaseBar(int i)
        {
            var sr = barViews[i];
            if (sr == null) return;
            sr.gameObject.SetActive(false);
            barPool.Push(sr);
            barViews[i] = null;
        }

        // ------------------------------------------------------------
        // ノーツ
        // ------------------------------------------------------------

        void UpdateNotes(float judgeX, float y, float k, float left, float right)
        {
            for (int i = noteCull; i < notes.Count; i++)
            {
                var n = notes[i];
                if (n.Time - SongTime > maxLookaheadSeconds) break;

                if (noteHidden[i])
                {
                    if (i == noteCull) noteCull++;
                    continue;
                }

                float v = Speed(n.Bpm, n.Scroll, k);
                bool isLong = n.IsRoll || n.IsBalloon;

                float headX = judgeX + (float)(n.Time - SongTime) * v;
                float tailX = headX;

                if (isLong)
                {
                    tailX = judgeX + (float)(n.EndTime - SongTime) * v;
                    // 頭が判定円に着いたら、そこで止めて胴体を縮めていく
                    headX = Mathf.Min(Mathf.Max(headX, judgeX), tailX);
                }

                // 連打・風船は終了時刻で消える。通常ノーツは画面左端を出たら消える
                bool gone = isLong ? SongTime >= n.EndTime : headX < left;
                if (gone)
                {
                    ReleaseNote(i);
                    if (i == noteCull) noteCull++;
                    continue;
                }

                if (headX > right)
                {
                    ReleaseNote(i);
                    continue;
                }

                if (noteViews[i] == null)
                {
                    noteViews[i] = AcquireNote();
                    SetupView(noteViews[i], n);
                }

                // 時刻が早いノーツほど手前に描画する
                int order = Mathf.Max(100, 30000 - i * 4);
                PlaceView(noteViews[i], n, headX, tailX, y, order);
            }
        }

        NoteView AcquireNote()
        {
            var v = notePool.Count > 0 ? notePool.Pop() : new NoteView(transform);
            v.Root.SetActive(true);
            return v;
        }

        void ReleaseNote(int i)
        {
            var v = noteViews[i];
            if (v == null) return;
            v.Root.SetActive(false);
            notePool.Push(v);
            noteViews[i] = null;
        }

        /// <summary>叩かれたノーツを即座に消す(判定側から呼ぶ)</summary>
        public void HideNote(int index)
        {
            if (noteHidden == null || index < 0 || index >= noteHidden.Length) return;
            noteHidden[index] = true;
            ReleaseNote(index);
        }

        /// <summary>ノーツの種類に合わせてスプライトを割り当てる(取得直後に1回だけ)</summary>
        void SetupView(NoteView v, TjaNote n)
        {
            v.Body.enabled = false;
            v.Tail.enabled = false;
            v.Head.transform.localScale = Vector3.one;

            switch (n.Type)
            {
                case NoteType.Don: v.Head.sprite = skin.don; break;
                case NoteType.Ka: v.Head.sprite = skin.ka; break;
                case NoteType.DonBig: v.Head.sprite = skin.donBig; break;
                case NoteType.KaBig: v.Head.sprite = skin.kaBig; break;

                case NoteType.Balloon:
                    v.Head.sprite = skin.balloon;
                    break;
                case NoteType.Kusudama:
                    if (skin.kusudama != null)
                    {
                        v.Head.sprite = skin.kusudama;
                    }
                    else
                    {
                        v.Head.sprite = skin.balloon;
                        v.Head.transform.localScale = Vector3.one * 1.3f;
                    }
                    break;

                case NoteType.Roll:
                    v.Head.sprite = skin.rollHead;
                    v.Body.sprite = skin.rollBody;
                    v.Tail.sprite = skin.rollTail;
                    v.Body.enabled = v.Tail.enabled = true;
                    break;
                case NoteType.RollBig:
                    v.Head.sprite = skin.rollBigHead;
                    v.Body.sprite = skin.rollBigBody;
                    v.Tail.sprite = skin.rollBigTail;
                    v.Body.enabled = v.Tail.enabled = true;
                    break;
            }
        }

        void PlaceView(NoteView v, TjaNote n, float headX, float tailX, float y, int order)
        {
            v.Head.transform.position = new Vector3(headX, y, 0f);
            v.Head.sortingOrder = order + 1;

            if (!n.IsRoll) return;

            // 胴体: 頭の中心から尻尾の中心まで(Pivot左)
            v.Body.transform.position = new Vector3(headX, y, 0f);
            float h = v.Body.sprite != null ? v.Body.sprite.bounds.size.y : 1f;
            v.Body.size = new Vector2(Mathf.Max(0f, tailX - headX), h);
            v.Body.sortingOrder = order;

            v.Tail.transform.position = new Vector3(tailX, y, 0f);
            v.Tail.sortingOrder = order + 1;
        }
    }
}
