using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// Measures head movement from the VR headset pose at a fixed sample rate.
/// Attach to any GameObject and assign the Main Camera (under XR Origin) as "head".
///
/// Per sample i (all in mm), on the smoothed pose:
///   dTrans_i = |p_i - p_(i-1)|                         (Vector3.Distance)
///   dRot_i   = r * theta_i,  theta_i in radians         (Quaternion.Angle)
///   dM_i     = sqrt(dTrans_i^2 + dRot_i^2)
///   dM_i     = 0 if the speed dM_i * sampleRate is below deadbandMmPerSecond
///   M_total  = sum(dM_i)
///
/// Noise handling (summing tiny steps 30 times a second makes tracking jitter and
/// breathing add up to a lot of "motion"):
///   - smoothingSeconds: low-pass filter on the pose, removes tracking jitter.
///   - deadbandMmPerSecond: steps slower than this count as 0, removes breathing and
///     slow drift. Quick head movements still count fully.
/// Calibrate both from the CSV (dMotionRaw_mm vs dMotion_mm) with the patient lying still.
///
/// Recent motion = sum of dM_i over the last windowSeconds. It drops back to ~0
/// when the head is held still (used by MotionBar and for motion-free time).
/// A sample counts as "still" when recent motion <= stillThresholdMm.
/// Works with HeadSimulator.cs in the editor (no headset needed).
/// </summary>
public class HeadMotionTracker : MonoBehaviour
{
    [Header("Source")]
    [Tooltip("Main Camera under XR Origin. Local pose = tracking space, unaffected by moving the rig.")]
    [SerializeField] Transform head;

    [Header("Sampling")]
    [SerializeField, Range(5f, 90f)] float sampleRateHz = 30f;
    [SerializeField] bool startOnAwake = false;

    [Header("Metric")]
    [Tooltip("Radius used to convert rotation to arc length (mm). 57 mm per the notes.")]
    [SerializeField] float rotationRadiusMm = 57f;
    [Tooltip("Length of the sliding window for recent motion (s).")]
    [SerializeField] float windowSeconds = 1f;
    [Tooltip("Max motion within the window (mm) counted as 'still'. Calibrate against the noise floor.")]
    [SerializeField] float stillThresholdMm = 1f;

    [Header("Noise filtering")]
    [Tooltip("Time constant of the pose low-pass filter (s). 0 = off. Removes tracking jitter.")]
    [SerializeField, Range(0f, 1f)] float smoothingSeconds = 0.15f;
    [Tooltip("Movement slower than this (mm/s) counts as 0. Removes breathing/slow drift. 0 = off.")]
    [SerializeField] float deadbandMmPerSecond = 4f;

    [Header("Logging")]
    [SerializeField] bool writeCsv = true;

    // Results, readable by UI / dartboard
    public bool IsRecording { get; private set; }
    public float ElapsedSeconds { get; private set; }
    public float TotalTranslationMm { get; private set; }
    public float TotalRotationDeg { get; private set; }
    public float TotalMotionMm { get; private set; }
    public float TotalRawMotionMm { get; private set; }      // without deadband, for calibration
    public float LastStepMm { get; private set; }            // dM_i of the latest sample
    public float RecentMotionMm { get; private set; }        // sum of dM_i over the last windowSeconds
    public float RecentRateMmPerSecond => windowSeconds > 0f ? RecentMotionMm / windowSeconds : 0f;
    public float CurrentDisplacementMm { get; private set; } // vs. reference pose
    public Vector2 CurrentOffsetMm { get; private set; }     // 2D offset for dartboard (x = right, y = up)
    public float MotionFreeFraction => sampleCount > 0 ? (float)stillCount / sampleCount : 1f;
    public string LastCsvPath { get; private set; }

    Vector3 prevPos, refPos, filtPos;
    Quaternion prevRot, refRot, filtRot;
    float timer;
    int sampleCount, stillCount;
    StringBuilder csv;
    readonly Queue<float> recentSteps = new Queue<float>();
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture; // avoid Danish decimal commas in CSV

    void Awake()
    {
        if (head == null && Camera.main != null) head = Camera.main.transform;
    }

    void Start()
    {
        if (startOnAwake) StartRecording();
    }

    /// <summary>Call when the "scan" starts. Current pose becomes the reference (dartboard centre).</summary>
    public void StartRecording()
    {
        refPos = prevPos = filtPos = head.localPosition;
        refRot = prevRot = filtRot = head.localRotation;
        timer = 0f;
        ElapsedSeconds = 0f;
        TotalTranslationMm = TotalRotationDeg = TotalMotionMm = TotalRawMotionMm = 0f;
        LastStepMm = CurrentDisplacementMm = RecentMotionMm = 0f;
        recentSteps.Clear();
        CurrentOffsetMm = Vector2.zero;
        sampleCount = stillCount = 0;

        if (writeCsv)
        {
            csv = new StringBuilder();
            csv.AppendLine("t_s,x_mm,y_mm,z_mm,qx,qy,qz,qw,dTrans_mm,dRot_deg,dMotionRaw_mm,dMotion_mm,recent_mm,displacement_mm");
        }
        IsRecording = true;
    }

    /// <summary>Re-centre the dartboard without resetting the totals.</summary>
    public void Recenter()
    {
        refPos = filtPos;
        refRot = filtRot;
    }

    public void StopRecording()
    {
        if (!IsRecording) return;
        IsRecording = false;

        if (writeCsv && csv != null)
        {
            string file = $"headmotion_{System.DateTime.Now:yyyyMMdd_HHmmss}.csv";
            LastCsvPath = Path.Combine(Application.persistentDataPath, file);
            File.WriteAllText(LastCsvPath, csv.ToString());
            Debug.Log($"[HeadMotion] Saved {sampleCount} samples to {LastCsvPath}");
        }

        Debug.Log(string.Format(Inv,
            "[HeadMotion] {0:F1} s | translation {1:F2} mm | rotation {2:F2}° | total {3:F2} mm (raw {4:F2} mm) | motion-free {5:P0}",
            ElapsedSeconds, TotalTranslationMm, TotalRotationDeg, TotalMotionMm, TotalRawMotionMm, MotionFreeFraction));
    }

    void Update()
    {
        if (!IsRecording || head == null) return;

        ElapsedSeconds += Time.unscaledDeltaTime;
        timer += Time.unscaledDeltaTime;

        float interval = 1f / sampleRateHz;
        if (timer < interval) return;
        timer -= interval;
        if (timer > interval) timer = 0f; // after a frame drop: don't take several samples of the same pose

        Sample();
    }

    void Sample()
    {
        // --- Low-pass filter on the pose (removes tracking jitter) ---
        float a = smoothingSeconds > 0f ? 1f - Mathf.Exp(-(1f / sampleRateHz) / smoothingSeconds) : 1f;
        filtPos = Vector3.Lerp(filtPos, head.localPosition, a);
        filtRot = Quaternion.Slerp(filtRot, head.localRotation, a);
        Vector3 pos = filtPos;
        Quaternion rot = filtRot;

        // --- Frame-to-frame movement (the formulas in the notes) ---
        float dTransMm = Vector3.Distance(prevPos, pos) * 1000f;  // Unity units are metres
        float dThetaDeg = Quaternion.Angle(prevRot, rot);
        float dRotMm = rotationRadiusMm * dThetaDeg * Mathf.Deg2Rad; // s = r * theta (radians)
        float dMotionRawMm = Mathf.Sqrt(dTransMm * dTransMm + dRotMm * dRotMm);

        // --- Deadband: slow movement (breathing, drift) counts as 0 ---
        bool moving = dMotionRawMm * sampleRateHz > deadbandMmPerSecond;
        float dMotionMm = moving ? dMotionRawMm : 0f;

        TotalRawMotionMm += dMotionRawMm;
        if (moving)
        {
            TotalTranslationMm += dTransMm;
            TotalRotationDeg += dThetaDeg;
            TotalMotionMm += dMotionMm;
        }
        LastStepMm = dMotionMm;

        // --- Recent motion: sliding window over the last windowSeconds ---
        int windowSamples = Mathf.Max(1, Mathf.RoundToInt(windowSeconds * sampleRateHz));
        recentSteps.Enqueue(dMotionMm);
        float sum = RecentMotionMm + dMotionMm;
        while (recentSteps.Count > windowSamples) sum -= recentSteps.Dequeue();
        RecentMotionMm = Mathf.Max(0f, sum);

        sampleCount++;
        if (RecentMotionMm <= stillThresholdMm) stillCount++;

        // --- Displacement from reference pose (kept for analysis/CSV) ---
        float refTransMm = Vector3.Distance(refPos, pos) * 1000f;
        float refRotMm = rotationRadiusMm * Quaternion.Angle(refRot, rot) * Mathf.Deg2Rad;
        CurrentDisplacementMm = Mathf.Sqrt(refTransMm * refTransMm + refRotMm * refRotMm);

        // 2D offset in the reference frame: sideways/up translation + yaw/pitch as arc length
        Vector3 localDelta = Quaternion.Inverse(refRot) * (pos - refPos) * 1000f;
        Vector3 e = (Quaternion.Inverse(refRot) * rot).eulerAngles;
        float yaw = Mathf.DeltaAngle(0f, e.y);
        float pitch = Mathf.DeltaAngle(0f, e.x); // positive = looking down in Unity
        CurrentOffsetMm = new Vector2(
            localDelta.x + rotationRadiusMm * yaw * Mathf.Deg2Rad,
            localDelta.y - rotationRadiusMm * pitch * Mathf.Deg2Rad);

        if (csv != null)
        {
            Vector3 raw = head.localPosition;
            Quaternion rawRot = head.localRotation;
            csv.AppendLine(string.Format(Inv,
                "{0:F4},{1:F3},{2:F3},{3:F3},{4:F6},{5:F6},{6:F6},{7:F6},{8:F4},{9:F4},{10:F4},{11:F4},{12:F4},{13:F4}",
                ElapsedSeconds, raw.x * 1000f, raw.y * 1000f, raw.z * 1000f,
                rawRot.x, rawRot.y, rawRot.z, rawRot.w, dTransMm, dThetaDeg, dMotionRawMm, dMotionMm,
                RecentMotionMm, CurrentDisplacementMm));
        }

        prevPos = pos;
        prevRot = rot;
    }

    void OnDisable() => StopRecording();
}
