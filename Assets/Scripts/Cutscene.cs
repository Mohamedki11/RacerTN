using System.Collections;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;

/// <summary>
/// A small film: the player loses control, black bars slide in, the camera goes through a list of shots,
/// lines play, then control comes back and the chase camera glides back behind the car by itself.
/// Put it on an empty GameObject (anywhere). Shot points are empty GameObjects you place in the Scene view:
/// select one, move the Scene view to the view you want, then GameObject > Align With View.
/// Use it from a mission: a MissionStop's "Cutscene" (plays on arrival) or a MissionPickup's "Intro Cutscene".
/// "On Start" / "On End" let you switch things on and off without code (characters, lights, sounds).
/// </summary>
public class Cutscene : MonoBehaviour
{
    [System.Serializable]
    public class Shot
    {
        [Tooltip("Where the camera starts this shot.")]
        public Transform from;
        [Tooltip("Optional: the camera glides from 'From' to here during the shot.")]
        public Transform to;
        [Tooltip("How many of the cutscene's lines are spoken during this shot. The shot lasts until they are finished " +
                 "(measured from the voice clips). 0 = no talking in this shot.")]
        public int linesToPlay = 0;
        [Tooltip("Length of the shot. With Lines To Play, this is only a minimum (0 is fine).")]
        public float seconds = 3f;
        [Tooltip("Keep the camera pointed at the player's car instead of using the points' rotation.")]
        public bool lookAtCar = false;
        [Tooltip("Optional: keep the camera pointed at this object.")]
        public Transform lookAt;
        [Tooltip("Things that happen when this shot starts (a character walks away, lights blink, a sound plays...).")]
        public UnityEvent onShot;
    }

    public Shot[] shots = new Shot[0];
    [Tooltip("Lines that play during the cutscene.")]
    public MissionLine[] lines;
    [Tooltip("When the lines start. 0 = with the cutscene. 3 = when shot 3 starts. Not used if a shot has 'Lines To Play'.")]
    public int linesStartShot = 0;
    [Tooltip("Extra seconds to wait before the lines start (after the start, or after the shot above begins).")]
    public float linesDelay = 0f;
    [Tooltip("The cutscene lasts until its lines are finished, even if the shots are shorter (the last shot holds).")]
    public bool waitForLines = true;
    [Tooltip("Seconds before the first shot: the car brakes to a stop in the normal view while the black bars slide in.")]
    public float delayBefore = 1.2f;
    [Tooltip("Seconds the last shot stays on screen after everything is finished, before the game continues.")]
    public float holdAtEnd = 1.5f;
    [Tooltip("Brake the player's car to a stop while the cutscene plays.")]
    public bool stopCar = true;
    public bool letterbox = true;
    [Tooltip("Fade to black before the first shot and after the last one. Use it when the cutscene happens somewhere else (the hospital room).")]
    public bool fadeInOut = false;
    [Tooltip("Space or Enter skips it.")]
    public bool skippable = true;

    public UnityEvent onStart;
    public UnityEvent onEnd;

    /// <summary>True while any cutscene plays. CarInput, LookBack and the map read this.</summary>
    public static bool Active { get; private set; }
    /// <summary>True while the playing cutscene wants the car held still.</summary>
    public static bool HoldCar { get; private set; }

    static Cutscene current;
    static float bars;          // 0..1, the black bars
    bool skip;

    /// <summary>Plays the cutscene. Run it with StartCoroutine.</summary>
    public IEnumerator Play()
    {
        if (current != null) current.Finish();
        current = this;
        Active = true;
        HoldCar = stopCar;
        skip = false;

        // let the car brake to a stop first, in the normal view (the bars already slide in)
        float waited = 0f;
        while (waited < delayBefore && !skip)
        {
            if (current != this) yield break;
            waited += Time.deltaTime;
            yield return null;
        }

        var cam = Camera.main;
        var chase = cam != null ? cam.GetComponent<ChaseCamera>() : null;
        if (fadeInOut) yield return StartCoroutine(ScreenFader.FadeOut(0.7f));
        if (current != this) { if (fadeInOut) StartCoroutine(ScreenFader.FadeIn(0.3f)); yield break; }
        if (chase != null) chase.enabled = false;
        // the car stands still, so the camera can go back to exactly this view afterwards
        Vector3 viewPos = cam != null ? cam.transform.position : Vector3.zero;
        Quaternion viewRot = cam != null ? cam.transform.rotation : Quaternion.identity;
        if (fadeInOut) StartCoroutine(ScreenFader.FadeIn(0.9f));
        var car = PlayerCar.Find();

        onStart?.Invoke();

        // Lines per shot if any shot has "Lines To Play"; otherwise all lines start right away (old way).
        bool perShot = false;
        foreach (var s in shots) if (s != null && s.linesToPlay > 0) { perShot = true; break; }
        int nextLine = 0;

        float startedAt = Time.time;
        // "Lines Start Shot" / "Lines Delay": all lines together, but later
        bool linesWaiting = !perShot && lines != null && lines.Length > 0;
        float linesAt = linesStartShot <= 0 ? startedAt + linesDelay : float.MaxValue;
        if (linesWaiting && Time.time >= linesAt) { MissionDialogue.Play(lines, false); linesWaiting = false; }
        for (int i = 0; i < shots.Length && !skip; i++)
        {
            var s = shots[i];
            if (s == null || s.from == null) continue;
            s.onShot?.Invoke();
            float t = 0f, len = Mathf.Max(0.05f, s.seconds);
            bool lastShot = i == shots.Length - 1;
            if (linesWaiting && linesAt == float.MaxValue && i + 1 >= linesStartShot) linesAt = Time.time + linesDelay;

            // this shot's own lines
            bool shotTalks = false;
            if (perShot && s.linesToPlay > 0 && lines != null && nextLine < lines.Length)
            {
                int n = Mathf.Min(s.linesToPlay, lines.Length - nextLine);
                var part = new MissionLine[n];
                System.Array.Copy(lines, nextLine, part, 0, n);
                nextLine += n;
                MissionDialogue.Play(part, false);
                shotTalks = true;
                len = Mathf.Max(len, EstimateSeconds(part));   // a glide lasts as long as the talking
            }

            while (!skip)
            {
                if (current != this) yield break;        // stopped from outside (mission failed, restarted...)
                t += Time.deltaTime;
                float k = Mathf.Clamp01(t / len);
                k = k * k * (3f - 2f * k);
                if (cam != null) PlaceCamera(cam.transform, s, k, car);
                CheckSkip(startedAt);
                if (linesWaiting && Time.time >= linesAt) { MissionDialogue.Play(lines, false); linesWaiting = false; }
                bool talking = MissionDialogue.Busy || linesWaiting;
                bool linesDone = !shotTalks || !talking;
                // a shot with lines waits for them; the last shot holds until the lines are done
                if (t >= len && linesDone && !(lastShot && waitForLines && talking)) break;
                yield return null;
            }
        }

        // lines left over after the last shot: play them now (the last shot holds)
        if (!skip && perShot && lines != null && nextLine < lines.Length)
        {
            var rest = new MissionLine[lines.Length - nextLine];
            System.Array.Copy(lines, nextLine, rest, 0, rest.Length);
            MissionDialogue.Play(rest, false);
        }
        // no shots, or lines that have not started yet: wait for them
        if (linesAt == float.MaxValue) linesAt = Time.time;          // the chosen shot does not exist
        while (!skip && waitForLines && (MissionDialogue.Busy || linesWaiting))
        {
            if (current != this) yield break;
            if (linesWaiting && Time.time >= linesAt) { MissionDialogue.Play(lines, false); linesWaiting = false; }
            CheckSkip(startedAt);
            yield return null;
        }

        // hold the last view a moment so the ending isn't rushed
        Shot lastValid = null;
        for (int i = shots.Length - 1; i >= 0; i--)
            if (shots[i] != null && shots[i].from != null) { lastValid = shots[i]; break; }
        float held = 0f;
        while (!skip && held < holdAtEnd)
        {
            if (current != this) yield break;
            held += Time.deltaTime;
            if (cam != null && lastValid != null) PlaceCamera(cam.transform, lastValid, 1f, car);
            CheckSkip(startedAt);
            yield return null;
        }

        if (skip) MissionDialogue.Stop();
        if (fadeInOut)
        {
            yield return StartCoroutine(ScreenFader.FadeOut(0.7f));
            if (cam != null && current == this) cam.transform.SetPositionAndRotation(viewPos, viewRot);
            StartCoroutine(ScreenFader.FadeIn(0.9f));
        }
        Finish();
    }

    // Roughly how long some lines take: the voice clips plus a short gap (2 s if a line has no voice).
    static float EstimateSeconds(MissionLine[] part)
    {
        float sum = 0f;
        foreach (var l in part)
            sum += (l != null && l.voice != null ? l.voice.length : 2f) + 0.3f;
        return sum;
    }

    void CheckSkip(float startedAt)
    {
        if (!skippable || Time.time - startedAt < 0.4f) return;
        var k = Keyboard.current;
        if (k != null && (k.spaceKey.wasPressedThisFrame || k.enterKey.wasPressedThisFrame)) skip = true;
    }

    static void PlaceCamera(Transform cam, Shot s, float k, CarController car)
    {
        Vector3 pos = s.to != null ? Vector3.Lerp(s.from.position, s.to.position, k) : s.from.position;
        Quaternion rot = s.to != null ? Quaternion.Slerp(s.from.rotation, s.to.rotation, k) : s.from.rotation;
        Transform target = s.lookAt != null ? s.lookAt : (s.lookAtCar && car != null ? car.transform : null);
        if (target != null) rot = Quaternion.LookRotation(target.position + Vector3.up * 1f - pos, Vector3.up);
        cam.SetPositionAndRotation(pos, rot);
    }

    /// <summary>Ends the cutscene now (also used when a mission is aborted).</summary>
    public void Finish()
    {
        if (current != this) return;
        current = null;
        Active = false;
        HoldCar = false;
        var cam = Camera.main;
        var chase = cam != null ? cam.GetComponent<ChaseCamera>() : null;
        if (chase != null) chase.enabled = true;       // it glides back behind the car on its own
        onEnd?.Invoke();
    }

    /// <summary>Stops whatever cutscene is playing.</summary>
    public static void StopAny()
    {
        if (current != null) current.Finish();
    }

    void OnDisable() { if (current == this) Finish(); }

    // ---------------------------------------------------------------- black bars (drawn by the first Cutscene found)

    static Cutscene drawer;     // the one Cutscene that draws the bars for all of them

    void OnEnable() { if (drawer == null) drawer = this; }
    void OnDestroy() { if (drawer == this) drawer = null; }

    void Update()
    {
        if (drawer != this) return;
        bool want = Active && current != null && current.letterbox;
        bars = Mathf.MoveTowards(bars, want ? 1f : 0f, Time.unscaledDeltaTime / 0.4f);
    }

    void OnGUI()
    {
        if (drawer != this || bars <= 0.001f) return;
        GUI.depth = -800;
        float h = Screen.height * 0.11f * bars;
        Color old = GUI.color;
        GUI.color = Color.black;
        GUI.DrawTexture(new Rect(0, 0, Screen.width, h), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(0, Screen.height - h, Screen.width, h), Texture2D.whiteTexture);
        GUI.color = old;
    }

    void OnDrawGizmos()
    {
        if (shots == null) return;
        Gizmos.color = new Color(0.4f, 0.8f, 1f);
        foreach (var s in shots)
        {
            if (s == null || s.from == null) continue;
            Gizmos.DrawWireSphere(s.from.position, 0.6f);
            Gizmos.DrawRay(s.from.position, s.from.forward * 3f);
            if (s.to != null) Gizmos.DrawLine(s.from.position, s.to.position);
        }
    }
}
