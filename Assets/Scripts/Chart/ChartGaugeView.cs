// ChartGaugeView.cs
// クリアゲージの表示。バー(Image の Filled)、クリアラインの印、クリア済みの色替え。

using UnityEngine;
using UnityEngine.UI;

namespace TjaPlayer
{
    public class ChartGaugeView : MonoBehaviour
    {
        [SerializeField] ChartGauge gauge;

        [Header("バー")]
        [Tooltip("Image Type を Filled、Fill Method を Horizontal にした Image。スプライトが必要")]
        [SerializeField] Image fillImage;
        [SerializeField] Color normalColor = new Color(1f, 0.55f, 0.1f);
        [SerializeField] Color clearedColor = new Color(1f, 0.9f, 0.2f);
        [Tooltip("1秒あたりに動かせる量(0〜1)。大きいほど素早く追従する")]
        [SerializeField] float fillSpeed = 2f;

        [Header("クリアライン")]
        [Tooltip("バーの子にした印(縦線など)。クリアラインの位置へ自動で動く")]
        [SerializeField] RectTransform clearMarker;

        [Header("クリア済み表示(任意)")]
        [Tooltip("クリアライン以上のときだけ表示する(魂のアイコンなど)")]
        [SerializeField] GameObject clearedMark;

        float shown;            // 表示中の割合(0〜1)
        bool markerPlaced;

        void Start()
        {
            if (fillImage != null) fillImage.fillAmount = 0f;
            if (clearedMark != null) clearedMark.SetActive(false);
        }

        void Update()
        {
            if (gauge == null) return;

            PlaceMarker();

            shown = Mathf.MoveTowards(shown, gauge.Ratio, fillSpeed * Time.deltaTime);

            if (fillImage != null)
            {
                fillImage.fillAmount = shown;
                fillImage.color = gauge.IsCleared ? clearedColor : normalColor;
            }

            if (clearedMark != null) clearedMark.SetActive(gauge.IsCleared);
        }

        /// <summary>クリアラインが分かったら、印を一度だけ置く</summary>
        void PlaceMarker()
        {
            if (markerPlaced || clearMarker == null || gauge.ClearLine <= 0) return;

            // 印はバーの子にして、アンカーのXでバー上の位置を決める
            float x = gauge.ClearLine / (float)ChartGauge.MaxGauge;
            clearMarker.anchorMin = new Vector2(x, clearMarker.anchorMin.y);
            clearMarker.anchorMax = new Vector2(x, clearMarker.anchorMax.y);
            clearMarker.anchoredPosition = new Vector2(0f, clearMarker.anchoredPosition.y);

            markerPlaced = true;
        }
    }
}
