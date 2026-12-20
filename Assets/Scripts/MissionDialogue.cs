using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Plays mission lines one after another: subtitle at the bottom + optional voice clip.
/// Put on the same "Systems" object as MissionManager (the example-mission tool does it for you).
/// Keep each line short (about 70 characters) so it fits on one row.
/// </summary>
public class MissionDialogue : MonoBehaviour
{
    public static MissionDialogue Instance { get; private set; }

    [SerializeField, Range(0f, 1f)] float voiceVolume = 1f;
    [Tooltip("Subtitle time per character when a line has no voice clip.")]
    [SerializeField] float secondsPerChar = 0.055f;
    [SerializeField] float minSeconds = 2.2f;
    [Tooltip("Pause between two lines, in seconds.\n" +
             "0.15 = natural conversation. Bigger = slower, calmer.\n" +
             "Negative = the next line starts BEFORE this one ends, so people cut each other off (try -0.3).")]
    [SerializeField, Range(-1.5f, 2f)] float gapSeconds = 0.15f;
    [Tooltip("With a negative gap, the next line never starts earlier than this many seconds into the current one.")]
    [SerializeField] float minSecondsBeforeNext = 0.4f;
    [Tooltip("How long a subtitle stays after its voice ends (if no other line replaces it).")]
    [SerializeField] float subtitleLinger = 0.25f;

    readonly Queue<MissionLine> queue = new Queue<MissionLine>();
    readonly AudioSource[] voices = new AudioSource[2];   // two, so lines can overlap
    int nextVoice;
    MissionLine current;
    float lineLeft;   // how long the current subtitle still shows
    float waitLeft;   // how long until the next line may start

    void Awake()
    {
        Instance = this;
        for (int i = 0; i < voices.Length; i++)
        {
            voices[i] = gameObject.AddComponent<AudioSource>();
            voices[i].playOnAwake = false;
            voices[i].spatialBlend = 0f;
            voices[i].volume = voiceVolume;
        }
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    /// <summary>Queue lines. replace = true drops whatever is still playing.</summary>
    public static void Play(MissionLine[] lines, bool replace = true)
    {
        if (Instance == null || lines == null) return;
        if (replace) Instance.Clear();
        foreach (var l in lines)
            if (l != null && (!string.IsNullOrEmpty(l.text) || l.voice != null))
                Instance.queue.Enqueue(l);
    }

    /// <summary>True while a line is playing or waiting in the queue.</summary>
    public static bool Busy => Instance != null &&
        (Instance.current != null || Instance.queue.Count > 0 || Instance.waitLeft > 0f || Instance.AnyVoicePlaying());

    /// <summary>True while a recorded voice clip is playing (the other sounds duck under it).</summary>
    public static bool VoicePlaying => Instance != null && Instance.AnyVoicePlaying();

    bool AnyVoicePlaying()
    {
        foreach (var v in voices) if (v != null && v.isPlaying) return true;
        return false;
    }

    public static void Stop()
    {
        if (Instance != null) Instance.Clear();
    }

    void Clear()
    {
        queue.Clear();
        current = null;
        lineLeft = 0f;
        waitLeft = 0f;
        foreach (var v in voices) if (v != null) v.Stop();
    }

    void Update()
    {
        if (AudioListener.pause) return;               // pause menu open: freeze
        float dt = Time.unscaledDeltaTime;             // also works on the result screen (time stopped)

        // the subtitle of the line that is playing
        if (current != null)
        {
            lineLeft -= dt;
            if (lineLeft <= 0f) current = null;
        }

        // wait until the next line may start (this can be before the current one ends)
        if (waitLeft > 0f)
        {
            waitLeft -= dt;
            if (waitLeft > 0f) return;
        }
        if (queue.Count == 0) return;

        // start the next line
        var line = queue.Dequeue();
        float len = line.voice != null
            ? line.voice.length
            : Mathf.Max(minSeconds, (line.text != null ? line.text.Length : 0) * secondsPerChar);

        if (line.voice != null)
        {
            var src = voices[nextVoice];
            nextVoice = (nextVoice + 1) % voices.Length;
            src.clip = line.voice;
            src.volume = voiceVolume;
            src.Play();
        }

        current = line;                                            // the new subtitle replaces the old one
        lineLeft = len + (line.voice != null ? subtitleLinger : 0f);
        waitLeft = Mathf.Max(minSecondsBeforeNext, len + gapSeconds);
    }

    GUIStyle textStyle, shadowStyle;

    void OnGUI()
    {
        if (current == null || string.IsNullOrEmpty(current.text)) return;
        GUI.depth = -5;                                // above the HUD, below the pause menu
        Vector2 screen = GuiKit.Begin();

        if (textStyle == null)
        {
            textStyle = new GUIStyle(GUI.skin.label) { fontSize = 30, wordWrap = true, alignment = TextAnchor.UpperLeft, fontStyle = FontStyle.Bold };
            textStyle.normal.textColor = Color.white;
            shadowStyle = new GUIStyle(textStyle);
            shadowStyle.normal.textColor = new Color(0f, 0f, 0f, 0.8f);
        }

        // Long lines wrap onto 2 or 3 rows; the box grows upward to fit, and the font shrinks a little if needed
        float boxW = 1120f, textW = boxW - 48f;
        int size = 30;
        textStyle.fontSize = size;
        float textH = textStyle.CalcHeight(new GUIContent(current.text), textW);
        while (textH > 120f && size > 22)
        {
            size -= 2;
            textStyle.fontSize = size;
            textH = textStyle.CalcHeight(new GUIContent(current.text), textW);
        }
        shadowStyle.fontSize = size;

        bool hasSpeaker = !string.IsNullOrEmpty(current.speaker);
        float top = hasSpeaker ? 40f : 14f;
        float boxH = top + textH + 16f;
        var r = new Rect(screen.x / 2 - boxW / 2, 944f - boxH, boxW, boxH);
        GuiKit.Dim(r, 0.6f);
        if (hasSpeaker)
            GuiKit.Text(new Rect(r.x + 24, r.y + 6, r.width - 48, 34), current.speaker, 24,
                        new Color(1f, 0.85f, 0.3f), TextAnchor.MiddleLeft);

        var tr = new Rect(r.x + 24, r.y + top, textW, textH);
        GUI.Label(new Rect(tr.x + 2, tr.y + 2, tr.width, tr.height), current.text, shadowStyle);
        GUI.Label(tr, current.text, textStyle);

        GuiKit.End();
    }
}
