using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Shows total motion (mm), a short verdict, motion-free time and an MRI illustration
/// that gets more blurred the more the patient moved.
/// Uses the same budget as MotionBar, so bar budget and verdict always agree.
/// Place on ResultsCanvas.
///
/// Image setup: a blurred MRI image with the sharp version stretched on top of it.
/// The sharp image fades out: 0 motion = sharp, full budget or more = fully blurred.
/// </summary>
public class ResultsScreen : MonoBehaviour
{
    [SerializeField] TMP_Text scoreText;
    [SerializeField] TMP_Text verdictText;
    [SerializeField] TMP_Text detailText;

    [Header("MRI illustration")]
    [Tooltip("The SHARP image, placed on top of the blurred one.")]
    [SerializeField] Image sharpImage;
    [Tooltip("Seconds for the image to go from sharp to its final blur. 0 = instant.")]
    [SerializeField] float revealSeconds = 2f;

    public void Show(HeadMotionTracker t, float budgetMm)
    {
        float frac = budgetMm > 0f ? t.TotalMotionMm / budgetMm : 0f;

        scoreText.text = $"{t.TotalMotionMm:F1} mm";
        verdictText.text =
            frac < 0.33f ? "Very still – well done!" :
            frac < 0.66f ? "Good, with a little movement" :
            frac < 1f    ? "A lot of movement" :
                           "Too much movement – the image could become blurry";
        detailText.text = $"You were still {t.MotionFreeFraction:P0} of the time";

        if (sharpImage != null)
        {
            StopAllCoroutines();
            StartCoroutine(Reveal(1f - Mathf.Clamp01(frac)));
        }
    }

    IEnumerator Reveal(float targetAlpha)
    {
        SetSharpAlpha(1f); // start sharp
        if (revealSeconds > 0f)
        {
            yield return new WaitForSecondsRealtime(0.5f); // let the patient see the sharp image first
            for (float e = 0f; e < revealSeconds; e += Time.unscaledDeltaTime)
            {
                SetSharpAlpha(Mathf.Lerp(1f, targetAlpha, e / revealSeconds));
                yield return null;
            }
        }
        SetSharpAlpha(targetAlpha);
    }

    void SetSharpAlpha(float a)
    {
        var c = sharpImage.color;
        c.a = a;
        sharpImage.color = c;
    }
}
