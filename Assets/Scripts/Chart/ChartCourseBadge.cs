// ChartCourseBadge.cs
// 現在の譜面の難易度をスプライトで表示する(UI の Image を使う)。
// コース名は「オリジナル」と「TJA準拠」の2種類を設定で切り替えられる。
//
//   オリジナル : NOVICE / ADVANCED / EXPERT / ONI / ONI+
//   TJA準拠    : EASY   / NORMAL   / HARD   / ONI / URAONI
//
// 設定画面などから切り替えるには:
//   CourseNameSettings.Style = CourseNameStyle.Tja;

using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TjaPlayer
{
    public enum CourseNameStyle
    {
        Original = 0,   // NOVICE, ADVANCED, EXPERT, ONI, ONI+
        Tja = 1         // EASY, NORMAL, HARD, ONI, URAONI
    }

    /// <summary>コース名の表記設定。PlayerPrefs に保存され、変更時にイベントが飛ぶ</summary>
    public static class CourseNameSettings
    {
        const string Key = "CourseNameStyle";

        public static event Action<CourseNameStyle> Changed;

        public static CourseNameStyle Style
        {
            get { return (CourseNameStyle)PlayerPrefs.GetInt(Key, (int)CourseNameStyle.Original); }
            set
            {
                if (Style == value) return;
                PlayerPrefs.SetInt(Key, (int)value);
                PlayerPrefs.Save();
                if (Changed != null) Changed(value);
            }
        }
    }

    /// <summary>1つの表記ぶんのスプライト一式</summary>
    [Serializable]
    public class CourseSpriteSet
    {
        [Tooltip("Original: NOVICE / TJA: EASY")]
        public Sprite easy;
        [Tooltip("Original: ADVANCED / TJA: NORMAL")]
        public Sprite normal;
        [Tooltip("Original: EXPERT / TJA: HARD")]
        public Sprite hard;
        [Tooltip("ONI(両方の表記で同じスプライトを割り当ててよい)")]
        public Sprite oni;
        [Tooltip("Original: ONI+ / TJA: URAONI  (COURSE:Edit / Ura)")]
        public Sprite edit;

        public Sprite Get(CourseType type)
        {
            switch (type)
            {
                case CourseType.Easy: return easy;
                case CourseType.Normal: return normal;
                case CourseType.Hard: return hard;
                case CourseType.Oni: return oni;
                case CourseType.Edit: return edit;
                default: return null;
            }
        }
    }

    public class ChartCourseBadge : MonoBehaviour
    {
        [SerializeField] ChartPlayer player;
        [SerializeField] Image badge;

        [Header("コース名のスプライト")]
        [SerializeField] CourseSpriteSet originalSprites;
        [SerializeField] CourseSpriteSet tjaSprites;

        [Header("オプション")]
        [Tooltip("CourseNameSettings の設定に従う。オフなら SetStyle() で手動指定")]
        [SerializeField] bool followSettings = true;
        [Tooltip("スプライト本来のサイズに合わせる。オフなら Image に設定したサイズのまま")]
        [SerializeField] bool useNativeSize = true;
        [Tooltip("★の数(LEVEL)を表示するテキスト。不要なら空のままでよい")]
        [SerializeField] TMP_Text levelText;

        CourseNameStyle style = CourseNameStyle.Original;
        TjaCourse course;   // 読み込み済みの譜面。null の間は非表示

        void OnEnable()
        {
            if (followSettings)
            {
                style = CourseNameSettings.Style;
                CourseNameSettings.Changed += OnStyleChanged;
            }
        }

        void OnDisable()
        {
            CourseNameSettings.Changed -= OnStyleChanged;
        }

        void Start()
        {
            // 譜面を読み込むまで隠しておく
            if (badge != null) badge.enabled = false;
            if (levelText != null) levelText.gameObject.SetActive(false);
        }

        void Update()
        {
            if (course != null) return;
            if (player == null || player.CourseData == null) return;

            course = player.CourseData;
            Refresh();
        }

        void OnStyleChanged(CourseNameStyle s)
        {
            style = s;
            Refresh();
        }

        /// <summary>表記を手動で切り替える(Follow Settings をオフにした場合など)</summary>
        public void SetStyle(CourseNameStyle s)
        {
            style = s;
            Refresh();
        }

        void Refresh()
        {
            if (course == null) return;

            if (badge != null)
            {
                var set = style == CourseNameStyle.Tja ? tjaSprites : originalSprites;
                Sprite s = set.Get(course.Course);
                badge.sprite = s;
                badge.enabled = s != null;
                if (s != null && useNativeSize) badge.SetNativeSize();
            }

            if (levelText != null)
            {
                levelText.gameObject.SetActive(true);
                levelText.SetText("{0}", course.Level);
            }
        }
    }
}
