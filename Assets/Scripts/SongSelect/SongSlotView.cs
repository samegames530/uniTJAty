// SongSlotView.cs
// 曲リストの1行ぶんの表示。プレハブに付けて、曲名・サブタイトル・背景を割り当てる。

using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TjaPlayer
{
    public class SongSlotView : MonoBehaviour
    {
        [SerializeField] TMP_Text titleText;
        [Tooltip("空のときは非表示になる(任意)")]
        [SerializeField] TMP_Text subtitleText;
        [Tooltip("ジャンルの色で塗る背景(任意)")]
        [SerializeField] Image background;

        RectTransform rect;
        CanvasGroup group;

        public RectTransform Rect
        {
            get
            {
                if (rect == null) rect = (RectTransform)transform;
                return rect;
            }
        }

        public void Set(SongEntry entry, Color genreColor)
        {
            TmpUtil.SetLabel(titleText, entry.Song.Title);
            TmpUtil.SetLabel(subtitleText, entry.Song.Subtitle);
            if (background != null) background.color = genreColor;
        }

        public void SetAlpha(float alpha)
        {
            if (group == null)
            {
                group = GetComponent<CanvasGroup>();
                if (group == null) group = gameObject.AddComponent<CanvasGroup>();
            }
            group.alpha = alpha;
        }
    }

    internal static class TmpUtil
    {
        /// <summary>文字を設定する。空なら非表示にする(Dynamicフォントは先に文字を生成する)</summary>
        public static void SetLabel(TMP_Text text, string value)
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
