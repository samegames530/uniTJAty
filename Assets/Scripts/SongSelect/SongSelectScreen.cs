// SongSelectScreen.cs
// 曲選択画面。曲リスト(ホイール状)→ 難易度選択 → プレイシーンへ。
//
// 操作:  D / ↑ / ←  = 前    K / ↓ / →  = 次    F / J / Enter / Space = 決定    Esc = 戻る
//   曲リストで決定 → 難易度選択 → 決定でプレイ開始(譜面が1つだけの曲は即開始)

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace TjaPlayer
{
    // ------------------------------------------------------------
    // 入力
    // ------------------------------------------------------------

    internal enum SelectAction { None, Prev, Next, Confirm, Back }

    internal static class SelectInput
    {
        public static SelectAction Pressed()
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb == null) return SelectAction.None;

            if (kb.dKey.wasPressedThisFrame || kb.upArrowKey.wasPressedThisFrame || kb.leftArrowKey.wasPressedThisFrame)
                return SelectAction.Prev;
            if (kb.kKey.wasPressedThisFrame || kb.downArrowKey.wasPressedThisFrame || kb.rightArrowKey.wasPressedThisFrame)
                return SelectAction.Next;
            if (kb.fKey.wasPressedThisFrame || kb.jKey.wasPressedThisFrame ||
                kb.enterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame)
                return SelectAction.Confirm;
            if (kb.escapeKey.wasPressedThisFrame)
                return SelectAction.Back;
#elif ENABLE_LEGACY_INPUT_MANAGER
            if (Input.GetKeyDown(KeyCode.D) || Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.LeftArrow))
                return SelectAction.Prev;
            if (Input.GetKeyDown(KeyCode.K) || Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.RightArrow))
                return SelectAction.Next;
            if (Input.GetKeyDown(KeyCode.F) || Input.GetKeyDown(KeyCode.J) ||
                Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.Space))
                return SelectAction.Confirm;
            if (Input.GetKeyDown(KeyCode.Escape))
                return SelectAction.Back;
#endif
            return SelectAction.None;
        }

        /// <summary>押しっぱなしか(長押しで連続移動するため)</summary>
        public static bool IsHeld(SelectAction a)
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb == null) return false;
            if (a == SelectAction.Prev) return kb.dKey.isPressed || kb.upArrowKey.isPressed || kb.leftArrowKey.isPressed;
            if (a == SelectAction.Next) return kb.kKey.isPressed || kb.downArrowKey.isPressed || kb.rightArrowKey.isPressed;
#elif ENABLE_LEGACY_INPUT_MANAGER
            if (a == SelectAction.Prev) return Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.UpArrow) || Input.GetKey(KeyCode.LeftArrow);
            if (a == SelectAction.Next) return Input.GetKey(KeyCode.K) || Input.GetKey(KeyCode.DownArrow) || Input.GetKey(KeyCode.RightArrow);
#endif
            return false;
        }
    }

    // ------------------------------------------------------------
    // Inspector 用の小さなクラス
    // ------------------------------------------------------------

    /// <summary>難易度1つぶんの表示(アイコン・★の数・選択中の枠)</summary>
    [Serializable]
    public class CourseSlotView
    {
        public Image icon;
        [Tooltip("LEVEL の数字(任意)")]
        public TMP_Text levelText;
        [Tooltip("選択中だけ表示する枠など(任意)")]
        public GameObject selectedMark;
    }

    [Serializable]
    public class GenreColor
    {
        [Tooltip("TJAの GENRE: と同じ文字(大文字小文字は区別しない)")]
        public string genre;
        public Color color = Color.white;
    }

    // ------------------------------------------------------------
    // 本体
    // ------------------------------------------------------------

    public class SongSelectScreen : MonoBehaviour
    {
        enum Phase { Loading, Songs, Courses }

        [Header("曲リスト")]
        [Tooltip("StreamingAssets からの相対パス、または絶対パス")]
        [SerializeField] string songsFolder = "Songs";
        [SerializeField] SongSlotView slotPrefab;
        [Tooltip("曲の行を並べる親。アンカー・ピボットは中央にする")]
        [SerializeField] RectTransform slotRoot;
        [Tooltip("同時に表示する曲の数(奇数)")]
        [SerializeField] int visibleSlots = 9;
        [SerializeField] float slotSpacing = 110f;
        [Tooltip("選択中の曲から離れるほど右へずらす量(px)")]
        [SerializeField] float sideShiftX = 40f;
        [SerializeField] float minScale = 0.8f;
        [SerializeField] float minAlpha = 0.5f;
        [SerializeField] float slideSeconds = 0.12f;
        [SerializeField] float repeatDelay = 0.4f;
        [SerializeField] float repeatInterval = 0.07f;
        [SerializeField] Color defaultColor = Color.white;
        [SerializeField] GenreColor[] genreColors;
        [Tooltip("曲が1つも見つからないときに出すメッセージ(任意)")]
        [SerializeField] GameObject emptyMessage;

        [Header("曲情報")]
        [SerializeField] TMP_Text titleText;
        [SerializeField] TMP_Text subtitleText;
        [SerializeField] TMP_Text genreText;
        [SerializeField] TMP_Text bpmText;
        [SerializeField] string bpmFormat = "BPM {0}";

        [Header("難易度(Easy, Normal, Hard, Oni, Edit の順に5つ)")]
        [SerializeField] CourseSlotView[] courseSlots = new CourseSlotView[5];
        [Tooltip("表記の切り替えは CourseNameSettings.Style に従う")]
        [SerializeField] CourseSpriteSet originalSprites;
        [SerializeField] CourseSpriteSet tjaSprites;
        [Tooltip("譜面が無い難易度の表示の濃さ")]
        [SerializeField] float unavailableAlpha = 0.25f;
        [SerializeField] float selectedCourseScale = 1.15f;

        [Header("プレビュー")]
        [SerializeField] AudioSource previewSource;
        [Tooltip("選択が止まってから再生するまでの時間(秒)")]
        [SerializeField] float previewDelay = 0.4f;
        [SerializeField] float previewVolume = 0.8f;

        [Header("効果音")]
        [SerializeField] AudioSource se;
        [SerializeField] AudioClip moveSe;
        [SerializeField] AudioClip decideSe;
        [SerializeField] AudioClip backSe;

        [Header("シーン遷移")]
        [Tooltip("プレイ画面のシーン名(Build Settings に登録が必要)")]
        [SerializeField] string gameSceneName = "Game";
        [Tooltip("曲リストで Esc が押されたとき(タイトルへ戻るなど)")]
        public UnityEvent onBack;

        // --- 内部 ---
        readonly List<SongEntry> entries = new List<SongEntry>();
        readonly List<SongSlotView> slots = new List<SongSlotView>();
        Phase phase = Phase.Loading;
        int index;
        float anim;                   // 切り替え直後のスライド量(行単位)
        CourseType course = CourseType.Oni;

        SelectAction holdAction;
        float holdTimer;

        int previewToken;
        AudioClip previewClip;
        bool previewActive;

        // ------------------------------------------------------------
        // 初期化
        // ------------------------------------------------------------

        IEnumerator Start()
        {
            phase = Phase.Loading;
            if (emptyMessage != null) emptyMessage.SetActive(false);

            yield return SongLibrary.Scan(SongLibrary.ResolveRoot(songsFolder), entries);

            BuildSlots();

            if (entries.Count == 0)
            {
                if (emptyMessage != null) emptyMessage.SetActive(true);
                phase = Phase.Songs;
                yield break;
            }

            // プレイ後に戻ってきたときは、前に選んだ曲・難易度から再開する
            index = 0;
            if (ChartSelection.HasSelection)
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    if (string.Equals(entries[i].TjaPath, ChartSelection.TjaPath, StringComparison.OrdinalIgnoreCase))
                    {
                        index = i;
                        break;
                    }
                }
            }
            course = PickCourse(entries[index], ChartSelection.Course);

            RefreshSlots();
            RefreshInfo();
            RefreshCourses();
            SchedulePreview();

            phase = Phase.Songs;
        }

        void BuildSlots()
        {
            if (visibleSlots % 2 == 0) visibleSlots++;
            if (visibleSlots < 1) visibleSlots = 1;

            for (int i = 0; i < visibleSlots; i++)
            {
                var s = Instantiate(slotPrefab, slotRoot);
                var rt = s.Rect;
                rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
                slots.Add(s);
            }
        }

        void OnDestroy()
        {
            if (previewClip != null) Destroy(previewClip);
        }

        // ------------------------------------------------------------
        // 毎フレーム
        // ------------------------------------------------------------

        void Update()
        {
            if (phase == Phase.Loading) return;

            anim = Mathf.MoveTowards(anim, 0f, Time.unscaledDeltaTime / Mathf.Max(0.01f, slideSeconds));
            Layout();
            KeepPreviewLooping();

            if (entries.Count == 0)
            {
                if (SelectInput.Pressed() == SelectAction.Back) onBack.Invoke();
                return;
            }

            SelectAction pressed = SelectInput.Pressed();
            if (pressed != SelectAction.None)
            {
                Handle(pressed);
                bool repeatable = pressed == SelectAction.Prev || pressed == SelectAction.Next;
                holdAction = repeatable ? pressed : SelectAction.None;
                holdTimer = 0f;
            }
            else if (holdAction != SelectAction.None)
            {
                // 長押しで連続移動
                if (SelectInput.IsHeld(holdAction))
                {
                    holdTimer += Time.unscaledDeltaTime;
                    if (holdTimer >= repeatDelay)
                    {
                        Handle(holdAction);
                        holdTimer = repeatDelay - repeatInterval;
                    }
                }
                else
                {
                    holdAction = SelectAction.None;
                }
            }
        }

        void Handle(SelectAction a)
        {
            if (phase == Phase.Songs)
            {
                switch (a)
                {
                    case SelectAction.Prev: MoveSong(-1); break;
                    case SelectAction.Next: MoveSong(+1); break;
                    case SelectAction.Confirm: EnterCourses(); break;
                    case SelectAction.Back:
                        PlaySe(backSe);
                        onBack.Invoke();
                        break;
                }
            }
            else if (phase == Phase.Courses)
            {
                switch (a)
                {
                    case SelectAction.Prev: MoveCourse(-1); break;
                    case SelectAction.Next: MoveCourse(+1); break;
                    case SelectAction.Confirm: Launch(); break;
                    case SelectAction.Back:
                        PlaySe(backSe);
                        phase = Phase.Songs;
                        break;
                }
            }
        }

        // ------------------------------------------------------------
        // 曲の移動
        // ------------------------------------------------------------

        void MoveSong(int delta)
        {
            if (entries.Count <= 1) return;

            index = Wrap(index + delta, entries.Count);
            anim = Mathf.Clamp(anim + delta, -3f, 3f);
            course = PickCourse(entries[index], course);

            PlaySe(moveSe);
            RefreshSlots();
            RefreshInfo();
            RefreshCourses();
            SchedulePreview();
        }

        static int Wrap(int i, int n)
        {
            return ((i % n) + n) % n;
        }

        /// <summary>各行の内容(曲)を、選択中の曲を中心に割り当て直す</summary>
        void RefreshSlots()
        {
            int center = slots.Count / 2;

            for (int i = 0; i < slots.Count; i++)
            {
                int off = i - center;
                bool visible = entries.Count > 2 * Mathf.Abs(off);   // 同じ曲が重複して並ばないように
                slots[i].gameObject.SetActive(visible);
                if (!visible) continue;

                SongEntry e = entries[Wrap(index + off, entries.Count)];
                slots[i].Set(e, ColorFor(e.Song.Genre));
            }

            // 選択中の行がいちばん手前に来るように並べ替える
            for (int d = center; d >= 0; d--)
            {
                if (d != 0) slots[center - d].transform.SetAsLastSibling();
                if (d != 0) slots[center + d].transform.SetAsLastSibling();
            }
            slots[center].transform.SetAsLastSibling();
        }

        /// <summary>行の位置・大きさ・濃さ。切り替え直後は anim の分だけずらして滑らせる</summary>
        void Layout()
        {
            int center = slots.Count / 2;
            float falloff = Mathf.Max(1f, center);

            for (int i = 0; i < slots.Count; i++)
            {
                var s = slots[i];
                if (!s.gameObject.activeSelf) continue;

                float o = (i - center) + anim;
                float d = Mathf.Abs(o);
                float t = Mathf.Clamp01(d / falloff);

                s.Rect.anchoredPosition = new Vector2(d * sideShiftX, -o * slotSpacing);
                s.Rect.localScale = Vector3.one * Mathf.Lerp(1f, minScale, t);
                s.SetAlpha(Mathf.Lerp(1f, minAlpha, t));
            }
        }

        Color ColorFor(string genre)
        {
            if (genreColors != null && !string.IsNullOrEmpty(genre))
            {
                for (int i = 0; i < genreColors.Length; i++)
                {
                    if (string.Equals(genreColors[i].genre, genre, StringComparison.OrdinalIgnoreCase))
                        return genreColors[i].color;
                }
            }
            return defaultColor;
        }

        // ------------------------------------------------------------
        // 曲情報・難易度
        // ------------------------------------------------------------

        void RefreshInfo()
        {
            var song = entries[index].Song;
            TmpUtil.SetLabel(titleText, song.Title);
            TmpUtil.SetLabel(subtitleText, song.Subtitle);
            TmpUtil.SetLabel(genreText, song.Genre);

            if (bpmText != null)
                bpmText.text = string.Format(bpmFormat, Mathf.RoundToInt((float)song.Bpm));
        }

        void RefreshCourses()
        {
            var e = entries[index];
            var set = CourseNameSettings.Style == CourseNameStyle.Tja ? tjaSprites : originalSprites;

            for (int i = 0; i < courseSlots.Length; i++)
            {
                var cs = courseSlots[i];
                if (cs == null) continue;

                var type = (CourseType)i;
                bool has = e.Has(type);
                bool selected = has && type == course;

                if (cs.icon != null)
                {
                    cs.icon.sprite = set != null ? set.Get(type) : null;
                    cs.icon.enabled = cs.icon.sprite != null;

                    var c = cs.icon.color;
                    c.a = has ? 1f : unavailableAlpha;
                    cs.icon.color = c;

                    cs.icon.rectTransform.localScale = Vector3.one * (selected ? selectedCourseScale : 1f);
                }

                if (cs.levelText != null)
                {
                    cs.levelText.gameObject.SetActive(has);
                    if (has) cs.levelText.SetText("{0}", e.Get(type).Level);
                }

                if (cs.selectedMark != null) cs.selectedMark.SetActive(selected);
            }
        }

        /// <summary>希望の難易度があればそれを、無ければ一番近い難易度を選ぶ</summary>
        static CourseType PickCourse(SongEntry e, CourseType preferred)
        {
            if (e.Has(preferred)) return preferred;

            CourseType best = CourseType.Easy;
            int bestDist = int.MaxValue;
            foreach (var kv in e.Song.Courses)
            {
                int d = Mathf.Abs((int)kv.Key - (int)preferred);
                if (d < bestDist || (d == bestDist && (int)kv.Key < (int)best))
                {
                    best = kv.Key;
                    bestDist = d;
                }
            }
            return best;
        }

        void EnterCourses()
        {
            PlaySe(decideSe);

            // 譜面が1つだけなら選ぶ意味がないので、そのまま始める
            if (entries[index].Song.Courses.Count == 1)
            {
                Launch();
                return;
            }

            phase = Phase.Courses;
            RefreshCourses();
        }

        void MoveCourse(int delta)
        {
            var e = entries[index];
            int cur = (int)course;
            int count = Enum.GetValues(typeof(CourseType)).Length;

            for (int step = 1; step <= count; step++)
            {
                int next = Wrap(cur + delta * step, count);
                if (e.Has((CourseType)next))
                {
                    if (next != cur)
                    {
                        course = (CourseType)next;
                        PlaySe(moveSe);
                        RefreshCourses();
                    }
                    return;
                }
            }
        }

        void Launch()
        {
            ChartSelection.TjaPath = entries[index].TjaPath;
            ChartSelection.Course = course;

            previewToken++;   // 読み込み中のプレビューを無効にする
            if (previewSource != null) previewSource.Stop();

            SceneManager.LoadScene(gameSceneName);
        }

        // ------------------------------------------------------------
        // プレビュー再生
        // ------------------------------------------------------------

        /// <summary>選択が止まったら DEMOSTART の位置からプレビューを流す</summary>
        void SchedulePreview()
        {
            if (previewSource == null) return;

            previewToken++;
            previewActive = false;
            previewSource.Stop();

            StartCoroutine(PreviewRoutine(entries[index], previewToken));
        }

        IEnumerator PreviewRoutine(SongEntry e, int token)
        {
            yield return new WaitForSecondsRealtime(previewDelay);
            if (token != previewToken) yield break;   // 待っている間に別の曲へ移った

            string path = e.WavePath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) yield break;

            AudioClip clip;
            using (var req = UnityWebRequestMultimedia.GetAudioClip(
                       new Uri(path).AbsoluteUri, SongLibrary.GetAudioType(path)))
            {
                yield return req.SendWebRequest();
                if (token != previewToken || req.result != UnityWebRequest.Result.Success) yield break;
                clip = DownloadHandlerAudioClip.GetContent(req);
            }

            if (previewClip != null) Destroy(previewClip);
            previewClip = clip;

            previewSource.clip = clip;
            previewSource.loop = false;   // 終わったら DEMOSTART からやり直す(KeepPreviewLooping)
            previewSource.volume = previewVolume;
            PlayPreviewFromDemoStart(e);
            previewActive = true;
        }

        SongEntry PreviewEntry { get { return entries.Count > 0 ? entries[index] : null; } }

        void PlayPreviewFromDemoStart(SongEntry e)
        {
            float start = Mathf.Clamp((float)e.Song.DemoStart, 0f, Mathf.Max(0f, previewClip.length - 1f));
            previewSource.time = start;
            previewSource.Play();
        }

        void KeepPreviewLooping()
        {
            if (!previewActive || previewSource == null || previewClip == null) return;
            if (previewSource.isPlaying) return;

            var e = PreviewEntry;
            if (e != null) PlayPreviewFromDemoStart(e);
        }

        void PlaySe(AudioClip clip)
        {
            if (se != null && clip != null) se.PlayOneShot(clip);
        }
    }
}
