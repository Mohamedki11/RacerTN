using UnityEngine;

/// <summary>
/// One stop of a mission (a place to drive to). Put it on an empty child object of a mission (a MissionPickup).
/// Stops are visited in the order they appear in the Hierarchy. The last one finishes the mission.
/// Place it by hand (just move it in the Scene view), or click "Find places..." in its Inspector to link it to a real place.
/// If the object has no marker of its own, a glowing disc and a light beam are made for it.
/// </summary>
public class MissionStop : MonoBehaviour
{
    public enum CompleteWhen { Arrive, LinesFinished, Seconds }
    public enum CargoAction { Keep, Load, Unload }

    [Header("This leg (the drive TO this stop)")]
    [Tooltip("Arrive = drive into the circle. LinesFinished = the leg ends when 'Lines On Start' are done (no place needed). Seconds = after a time.")]
    public CompleteWhen completeWhen = CompleteWhen.Arrive;
    [Tooltip("For 'Seconds': how long this leg lasts.")]
    public float completeSeconds = 10f;
    [Tooltip("For 'Arrive': the leg also ends after this many seconds even if you never arrive (a safety net). 0 = wait until you arrive.")]
    public float orAfterSeconds = 0f;
    [Tooltip("-1 = keep the mission clock running as it is. 0 = no clock on this leg. More than 0 = a new clock of this many seconds.")]
    public float timer = -1f;
    [Tooltip("Speed cap in km/h on this leg (slow drive). 0 = no limit.")]
    public float speedLimitKmh = 0f;
    [Tooltip("Show the marker, beam and route line for this stop. Untick for invisible trigger points.")]
    public bool showMarker = true;
    [Tooltip("Lines that play when this leg starts (a phone call on the way).")]
    public MissionLine[] linesOnStart;
    [Tooltip("Seconds to wait before 'Lines On Start' play.")]
    public float linesDelay = 0f;

    [Tooltip("A small help line shown during this leg, e.g. 'W / S: drive   A / D: steer'. Good for the tutorial. Latin letters only.")]
    public string hint = "";

    [Tooltip("Change how loud the car and the world are on this leg (they fade there).")]
    public bool changeSoundLevels = false;
    [Range(0f, 1f)] public float carSound = 1f;      // engine and tyres
    [Range(0f, 1f)] public float worldSound = 1f;    // wind, sea, town

    public enum MusicChoice { Keep, CarMusic, Silence, MissionTrack }
    [Tooltip("When this leg starts. Keep = no change. Car Music = the normal music. Silence = no music. Mission Track = play the clip below.")]
    public MusicChoice music = MusicChoice.Keep;
    public AudioClip musicClip;
    public bool musicLoop = true;
    [Range(0f, 1f)] public float musicVolume = 0.6f;
    [Tooltip("Empty = the music starts with the leg. Put a VOICE clip of this leg here (like M1_43) and the music waits: " +
             "silence first, then it starts when that line is finished.")]
    public AudioClip musicAfterVoice;
    [Tooltip("The music fades out when you arrive here, before the cutscene and the arrival lines.")]
    public bool stopMusicOnArrive = false;

    [Header("On arrival")]
    [Tooltip("Name shown to the player. Leave empty to use the object's name.")]
    public string label = "";
    [Tooltip("How close (metres) you must get to count as arrived.")]
    public float radius = 10f;
    [Tooltip("Seconds added to the clock when you arrive here (ignored on the last stop).")]
    public float bonusSeconds = 0f;
    [Tooltip("Reaching this stop saves your progress: Retry then restarts from here (not from the pickup). Not used on the last stop.")]
    public bool isCheckpoint = false;
    [Tooltip("Lines played when you arrive.")]
    public MissionLine[] onArrive;
    [Tooltip("A cutscene that plays when you arrive (the clock is paused while it plays).")]
    public Cutscene cutscene;
    [Tooltip("Load = the cargo is now in the car (damage counts). Unload = it is delivered.")]
    public CargoAction cargo = CargoAction.Keep;
    [Tooltip("Money paid when this leg is done (e.g. 300 when Chokri pays). Shows '+300 DT' under your money. 0 = nothing.")]
    public int pay = 0;
    [Tooltip("Small text under the money banner, e.g. 'Chokri sent you the money'. Empty = 'Payment received'.")]
    public string payText = "";
    [Tooltip("Wait until all lines are finished before the next stop appears.")]
    public bool waitForLines = true;
    [Tooltip("Fade to black after arriving (for time jumps). Screen Text shows on the black screen.")]
    public bool fadeToBlack = false;
    [Tooltip("Text in the middle of the screen after arriving, e.g. 'That night' or 'Day 1 - 60 days left'. Latin letters only for now.")]
    public string screenText = "";
    [Tooltip("Change the time of day after arriving (0 to 24). -1 = leave it. With 'Fade To Black' it changes at once while the screen is black.")]
    public float setHour = -1f;

    [Header("Story (optional)")]
    [Tooltip("A phone text message (who it is from, what it says). Latin letters only for now.")]
    public string textFrom = "Unknown number";
    [TextArea(1, 3)] public string textMessage = "";
    public enum TextWhen { OnArrive, DuringLeg }
    [Tooltip("OnArrive = it comes in when you arrive here. DuringLeg = it comes in while you drive to this stop.")]
    public TextWhen textWhen = TextWhen.OnArrive;
    [Tooltip("For 'DuringLeg': seconds after the leg starts.")]
    public float textDelay = 5f;
    [Tooltip("How long the message stays on screen.")]
    public float textSeconds = 6f;
    public enum EndAs { NextLeg, StoryBust }
    [Tooltip("StoryBust = after this stop (its cutscene and lines) the mission ends as a scripted bust: cargo lost, no mission reward, " +
             "no retry. The mission still counts as done so the story goes on. Use it on the last leg of Mission 2.")]
    public EndAs endMission = EndAs.NextLeg;

    [Header("Linked place (set by the 'Find places...' button, only used in the editor)")]
    public string placeName = "";

    [Header("Look")]
    [Tooltip("Make a disc and a light beam automatically if this object has no marker of its own.")]
    public bool autoVisual = true;
    public Color color = new Color(1f, 0.8f, 0.15f);

    GameObject visual;

    public string DisplayName => string.IsNullOrEmpty(label) ? name : label;

    void Awake()
    {
        if (!autoVisual || GetComponentInChildren<Renderer>(true) != null) return;

        visual = new GameObject("StopVisual");
        visual.transform.SetParent(transform, false);

        var disc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        disc.name = "Marker";
        Destroy(disc.GetComponent<Collider>());
        disc.transform.SetParent(visual.transform, false);
        disc.transform.localPosition = new Vector3(0f, 0.1f, 0f);
        disc.transform.localScale = new Vector3(radius, 0.1f, radius);
        Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
        if (sh == null) sh = Shader.Find("Sprites/Default");
        var mat = new Material(sh);
        mat.color = color;
        disc.GetComponent<Renderer>().sharedMaterial = mat;

        var beam = visual.AddComponent<MissionBeam>();
        beam.color = color;
        visual.SetActive(false);
    }

    /// <summary>Show or hide this stop's marker.</summary>
    public void SetVisible(bool on)
    {
        if (visual != null) visual.SetActive(on && showMarker && completeWhen == CompleteWhen.Arrive);
    }

    void OnDrawGizmos()
    {
        Gizmos.color = new Color(1f, 0.8f, 0.15f);
        Gizmos.DrawWireSphere(transform.position, radius);
        Gizmos.DrawLine(transform.position, transform.position + Vector3.up * 8f);
    }
}
