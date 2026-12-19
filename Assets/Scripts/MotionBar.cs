using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Bar in the top-right corner showing how much the head is moving RIGHT NOW.
/// Fill = recent motion (HeadMotionTracker.RecentRateMmPerSecond, same formula as the score)
/// relative to fullBarMmPerSecond. Drops back towards 0 when the patient lies still.
/// Green -> red as the bar fills. Place on MotionBarCanvas (child of Main Camera).
///
/// budgetMmPerMinute is only used for the result verdict (total motion vs. budget).
/// </summary>
public class MotionBar : MonoBehaviour
{
    [SerializeField] HeadMotionTracker tracker;
    [Tooltip("Image with Image Type = Filled, Fill Method = Horizontal, Fill Origin = Left.")]
    [SerializeField] Image fill;
    [Tooltip("Green (0) -> yellow (0.5) -> red (1).")]
    [SerializeField] Gradient colors;

    [Header("Bar (live)")]
    [Tooltip("Motion rate (mm/s) that fills the bar completely. Placeholder: calibrate with tests.")]
    [SerializeField] float fullBarMmPerSecond = 5f;
    [Tooltip("Higher = bar reacts faster. Only affects the display.")]
    [SerializeField] float smoothing = 8f;

    [Header("Result")]
    [Tooltip("Total motion budget in mm per minute, used for the result verdict. Placeholder.")]
    [SerializeField] float budgetMmPerMinute = 10f;

    public float MaxMm { get; private set; } = 1f;

    float shown;

    public void Begin(float minutes)
    {
        MaxMm = Mathf.Max(0.01f, budgetMmPerMinute * minutes);
        shown = 0f;
        Apply(0f);
        gameObject.SetActive(true);
    }

    void Update()
    {
        float target = Mathf.Clamp01(tracker.RecentRateMmPerSecond / Mathf.Max(0.01f, fullBarMmPerSecond));
        shown = Mathf.Lerp(shown, target, 1f - Mathf.Exp(-smoothing * Time.deltaTime));
        Apply(shown);
    }

    void Apply(float t)
    {
        fill.fillAmount = t;
        fill.color = colors.Evaluate(t);
    }
}
