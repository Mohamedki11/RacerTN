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
    [Tooltip("The cutscene lasts until its lines are finished, even if the shots are shorter (the last shot holds).")]
    public bool waitForLines = true;
    [Tooltip("Brake the player's car to a stop while the cutscene plays.")]
    public bool stopCar = true;
    public bool letterbox = true;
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

        var cam = Camera.main;
        var chase = cam != null ? cam.GetComponent<ChaseCamera>() : null;
        if (chase != null) chase.enabled = false;
        var car = PlayerCar.Find();

        onStart?.Invoke();
        if (lines != null && lines.Length > 0) MissionDialogue.Play(lines, false);

        float startedAt = Time.time;
        for (int i = 0; i < shots.Length && !skip; i++)
        {
            var s = shots[i];
            if (s == null || s.from == null) continue;
            s.onShot?.Invoke();
            float t = 0f, len = Mathf.Max(0.05f, s.seconds);
            bool lastShot = i == shots.Length - 1;
            while (!skip)
            {
                if (current != this) yield break;        // stopped from outside (mission failed, restarted...)
                t += Time.deltaTime;
                float k = Mathf.Clamp01(t / len);
                k = k * k * (3f - 2f * k);
                if (cam != null) PlaceCamera(cam.transform, s, k, car);
                CheckSkip(startedAt);
                // the last shot holds until the lines are done
                if (t >= len && !(lastShot && waitForLines && MissionDialogue.Busy)) break;
                yield return null;
            }
        }
        // no shots: just wait for the lines
        while (!skip && waitForLines && MissionDialogue.Busy)
        {
            if (current != this) yield break;
            CheckSkip(startedAt);
            yield return null;
        }

        if (skip) MissionDialogue.Stop();
        Finish();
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
