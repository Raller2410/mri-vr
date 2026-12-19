using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Video;

/// <summary>
/// Plays A_intro once, loops B_inside for the chosen duration, then plays C_outro once.
/// Place on the "Video Player" GameObject (same object as the VideoPlayer).
/// VideoPlayer: Render Mode = Render Texture (shown on the Skybox/Panoramic material, as today).
///
/// Testing:
///   - Untick Play Intro / Play Outro to skip those parts (menus and results still run as normal).
///   - Press N (editor and development builds only) to skip to the next part.
/// </summary>
public class VideoSequencer : MonoBehaviour
{
    [SerializeField] VideoPlayer player;
    [SerializeField] VideoClip intro, inside, outro;
    [Tooltip("Scanner sound, Loop = true, Play On Awake = false. Optional.")]
    [SerializeField] AudioSource scannerAudio;
    [SerializeField] GameManager gm;

    [Header("Testing")]
    [Tooltip("Untick to skip the intro video (A) for faster testing.")]
    [SerializeField] bool playIntro = true;
    [Tooltip("Untick to skip the outro video (C) for faster testing.")]
    [SerializeField] bool playOutro = true;
    [Tooltip("Key that skips to the next part (editor / development builds only).")]
    [SerializeField] Key skipKey = Key.N;

    Coroutine running;
    bool skipRequested;

    void Reset() => player = GetComponent<VideoPlayer>();

    void Awake() => player.playOnAwake = false;

    void Update()
    {
        // Debug.isDebugBuild is true in the editor and in development builds.
        if (!Debug.isDebugBuild) return;
        var kb = Keyboard.current;
        if (running != null && kb != null && kb[skipKey].wasPressedThisFrame) Skip();
    }

    /// <summary>Jump to the next part (A -> B -> C -> results).</summary>
    public void Skip() => skipRequested = true;

    public void Play(float insideSeconds)
    {
        if (running != null) StopCoroutine(running);
        skipRequested = false;
        running = StartCoroutine(Run(insideSeconds));
    }

    IEnumerator Run(float insideSeconds)
    {
        // A: into the scanner
        if (playIntro && intro != null)
        {
            yield return PlayClip(intro, false);
            yield return WaitForEnd();
        }

        // B: inside the bore, loops for the chosen time while motion is measured
        yield return PlayClip(inside, true);
        if (scannerAudio != null) scannerAudio.Play();
        gm.OnInsideStarted();
        float t = 0f;
        while (t < insideSeconds && !skipRequested)
        {
            t += Time.unscaledDeltaTime;
            yield return null;
        }
        skipRequested = false;
        if (scannerAudio != null) scannerAudio.Stop();
        gm.OnInsideEnded();

        // C: out of the scanner
        if (playOutro && outro != null)
        {
            yield return PlayClip(outro, false);
            yield return WaitForEnd();
        }

        player.Stop();
        running = null;
        gm.OnVideoFinished();
    }

    IEnumerator PlayClip(VideoClip clip, bool loop)
    {
        player.Stop();
        player.clip = clip;
        player.isLooping = loop;
        player.Prepare();
        while (!player.isPrepared) yield return null;
        player.Play();
    }

    IEnumerator WaitForEnd()
    {
        bool done = false;
        VideoPlayer.EventHandler handler = _ => done = true;
        player.loopPointReached += handler;
        while (!done && !skipRequested) yield return null;
        player.loopPointReached -= handler;
        skipRequested = false;
    }
}
