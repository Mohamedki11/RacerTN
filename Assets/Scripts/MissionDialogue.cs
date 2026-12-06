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
    [SerializeField] float gapSeconds = 0.35f;

    readonly Queue<MissionLine> queue = new Queue<MissionLine>();
    AudioSource voice;
    MissionLine current;
    float timeLeft, gapLeft;

    void Awake()
    {
        Instance = this;
        voice = gameObject.AddComponent<AudioSource>();
        voice.playOnAwake = false;
        voice.spatialBlend = 0f;
        voice.volume = voiceVolume;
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
    public static bool Busy => Instance != null && (Instance.current != null || Instance.queue.Count > 0 || Instance.gapLeft > 0f);

    /// <summary>True while a recorded voice clip is playing (the other sounds duck under it).</summary>
    public static bool VoicePlaying => Instance != null && Instance.voice != null && Instance.voice.isPlaying;

    public static void Stop()
    {
        if (Instance != null) Instance.Clear();
    }

    void Clear()
    {
        queue.Clear();
        current = null;
        gapLeft = 0f;
        if (voice != null) voice.Stop();
    }

    void Update()
    {
        if (AudioListener.pause) return;               // pause menu open: freeze
        float dt = Time.unscaledDeltaTime;             // also works on the result screen (time stopped)

        if (current != null)
        {
            timeLeft -= dt;
            if (timeLeft > 0f) return;
            current = null;
            gapLeft = gapSeconds;
        }
        if (gapLeft > 0f) { gapLeft -= dt; return; }
        if (queue.Count == 0) return;

        current = queue.Dequeue();
        float len = current.voice != null
            ? current.voice.length + 0.25f
            : Mathf.Max(minSeconds, (current.text != null ? current.text.Length : 0) * secondsPerChar);
        if (current.voice != null) { voice.clip = current.voice; voice.Play(); }
        timeLeft = len;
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
