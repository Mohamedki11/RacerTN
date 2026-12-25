using System.Collections;
using UnityEngine;

/// <summary>
/// Fades the screen to black and back, and shows a line of text in the middle ("Day 1 - 60 days left", "That night").
/// Nothing to set up: it creates itself the first time it is used.
/// Note: the default font cannot draw Arabic, so screen texts are in Latin letters for now.
/// </summary>
public class ScreenFader : MonoBehaviour
{
    static ScreenFader instance;

    float black;                 // 0..1
    string text = "";
    float textAlpha;
    Coroutine textRoutine;
    GUIStyle style;

    /// <summary>True while the screen is (mostly) black: the car gets no input.</summary>
    public static bool Blocking => instance != null && instance.black > 0.5f;

    static ScreenFader Get()
    {
        if (instance == null)
        {
            var go = new GameObject("ScreenFader");
            instance = go.AddComponent<ScreenFader>();
        }
        return instance;
    }

    /// <summary>Fade to black (seconds), for use in a coroutine.</summary>
    public static IEnumerator FadeOut(float seconds) { return Get().FadeTo(1f, seconds); }

    /// <summary>Fade back from black.</summary>
    public static IEnumerator FadeIn(float seconds) { return Get().FadeTo(0f, seconds); }

    /// <summary>No black at all, right now.</summary>
    public static void Clear() { if (instance != null) instance.black = 0f; }

    /// <summary>Shows a text in the middle of the screen for a few seconds (fades in and out).</summary>
    public static void ShowText(string message, float seconds)
    {
        var f = Get();
        if (f.textRoutine != null) f.StopCoroutine(f.textRoutine);
        f.textRoutine = f.StartCoroutine(f.TextRoutine(message, seconds));
    }

    /// <summary>Same, but waits until the text is gone (for use in a coroutine).</summary>
    public static IEnumerator ShowTextAndWait(string message, float seconds)
    {
        ShowText(message, seconds);
        yield return new WaitForSeconds(seconds + 1.2f);
    }

    IEnumerator FadeTo(float target, float seconds)
    {
        float start = black;
        float t = 0f;
        while (t < seconds)
        {
            t += Time.unscaledDeltaTime;
            black = Mathf.Lerp(start, target, Mathf.Clamp01(t / Mathf.Max(0.01f, seconds)));
            yield return null;
        }
        black = target;
    }

    IEnumerator TextRoutine(string message, float seconds)
    {
        text = message;
        for (float t = 0f; t < 0.6f; t += Time.unscaledDeltaTime) { textAlpha = t / 0.6f; yield return null; }
        textAlpha = 1f;
        yield return new WaitForSecondsRealtime(seconds);
        for (float t = 0f; t < 0.6f; t += Time.unscaledDeltaTime) { textAlpha = 1f - t / 0.6f; yield return null; }
        textAlpha = 0f;
        textRoutine = null;
    }

    void OnGUI()
    {
        if (black <= 0.001f && textAlpha <= 0.001f) return;
        GUI.depth = -900;
        Color old = GUI.color;
        if (black > 0.001f)
        {
            GUI.color = new Color(0f, 0f, 0f, black);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
        }
        if (textAlpha > 0.001f && !string.IsNullOrEmpty(text))
        {
            if (style == null) style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, wordWrap = true };
            style.fontSize = Mathf.RoundToInt(Screen.height / 1080f * 46f);
            var r = new Rect(Screen.width * 0.1f, Screen.height * 0.42f, Screen.width * 0.8f, Screen.height * 0.16f);
            GUI.color = new Color(1f, 1f, 1f, textAlpha);
            style.normal.textColor = new Color(0f, 0f, 0f, 0.8f);
            GUI.Label(new Rect(r.x + 2, r.y + 2, r.width, r.height), text, style);
            style.normal.textColor = Color.white;
            GUI.Label(r, text, style);
        }
        GUI.color = old;
    }
}
