using UnityEngine;

/// <summary>
/// A phone text message that slides in on the right side of the screen ("Unknown number: Stop.").
/// Nothing to add to the scene: a MissionStop shows it (Text Message field), and the HUD draws it.
/// From code: PhoneMessage.Show("Unknown number", "Stop.");
/// </summary>
public static class PhoneMessage
{
    static string from = "", text = "";
    static float startTime = -99f, seconds = 6f;
    static AudioClip ding;
    static GUIStyle style;

    public static bool Visible => Time.unscaledTime - startTime < seconds;

    public static void Show(string sender, string message, float showSeconds = 6f)
    {
        if (string.IsNullOrEmpty(message)) return;
        from = string.IsNullOrEmpty(sender) ? "Unknown number" : sender;
        text = message;
        seconds = Mathf.Max(2f, showSeconds);
        startTime = Time.unscaledTime;
        PlayDing();
    }

    public static void Clear() { startTime = -99f; }

    /// <summary>Called by MissionHUD inside its OnGUI.</summary>
    public static void Draw(Vector2 screen)
    {
        float t = Time.unscaledTime - startTime;
        if (t < 0f || t > seconds) return;

        float slide = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / 0.35f));           // slides in from the right
        float fade = Mathf.Clamp01((seconds - t) / 0.5f);                            // fades out at the end
        float w = 470f;

        // long messages go on to a new line, and the box grows with them
        if (style == null) style = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, fontSize = 30, wordWrap = true, alignment = TextAnchor.UpperLeft };
        var content = new GUIContent(text);
        float textHeight = style.CalcHeight(content, w - 36f);
        float h = Mathf.Max(128f, textHeight + 56f);
        float x = Mathf.Lerp(screen.x + 10f, screen.x - w - 30f, slide);
        var r = new Rect(x, 150f, w, h);

        GuiKit.Dim(new Rect(r.x - 3, r.y - 3, r.width + 6, r.height + 6), 0.35f * fade);
        GuiKit.Dim(r, 0.82f * fade);
        GuiKit.Text(new Rect(r.x + 18, r.y + 8, r.width - 36, 30), "MESSAGE  -  " + from, 20, new Color(0.55f, 0.8f, 1f, fade), TextAnchor.MiddleLeft);
        var where = new Rect(r.x + 18, r.y + 42, w - 36f, textHeight + 4f);
        style.normal.textColor = new Color(0f, 0f, 0f, 0.8f * fade);                 // shadow
        GUI.Label(new Rect(where.x + 2, where.y + 2, where.width, where.height), content, style);
        style.normal.textColor = new Color(1f, 1f, 1f, fade);
        GUI.Label(where, content, style);
    }

    // A short two-tone "ding", made in code (no audio file needed)
    static void PlayDing()
    {
        if (ding == null)
        {
            const int rate = 44100;
            int n = (int)(rate * 0.45f);
            var data = new float[n];
            for (int i = 0; i < n; i++)
            {
                float tt = i / (float)rate;
                float f = tt < 0.18f ? 880f : 1175f;
                float env = Mathf.Exp(-tt * 7f) * Mathf.Clamp01(tt * 200f);
                data[i] = Mathf.Sin(2f * Mathf.PI * f * tt) * env * 0.35f;
            }
            ding = AudioClip.Create("PhoneDing", n, 1, rate, false);
            ding.SetData(data, 0);
        }
        Vector3 at = Camera.main != null ? Camera.main.transform.position : Vector3.zero;
        var go = new GameObject("PhoneDing");
        go.transform.position = at;
        var src = go.AddComponent<AudioSource>();
        src.clip = ding;
        src.spatialBlend = 0f;
        src.ignoreListenerPause = true;
        src.volume = 0.8f;
        src.Play();
        Object.Destroy(go, 1f);
    }
}
