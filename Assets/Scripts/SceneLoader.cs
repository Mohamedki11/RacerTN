using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Changes scene with a fade to black and a loading bar.
/// Use: SceneLoader.Load("Map_SidiBouSaid");
/// It creates itself, nothing to add to a scene. It also fades the game in from black when it starts.
/// </summary>
public class SceneLoader : MonoBehaviour
{
    // Scene names. They must match the names in File > Build Profiles > Scene List.
    public const string MenuScene = "MainMenu";
    public const string GameScene = "Map_SidiBouSaid";

    static SceneLoader instance;

    float alpha;          // 0 = clear, 1 = fully black
    float progress;       // 0..1 loading bar
    bool showLoading;
    bool busy;

    public static bool Busy { get { return instance != null && instance.busy; } }

    // ---------------------------------------------------------------- public

    public static void Load(string sceneName)
    {
        Create();
        if (instance.busy) return;
        instance.StopAllCoroutines();
        instance.StartCoroutine(instance.Run(sceneName));
    }

    // ---------------------------------------------------------------- setup

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        Create();
        instance.alpha = 1f;                                   // start black...
        instance.StartCoroutine(instance.Fade(1f, 0f, 0.8f));  // ...and fade in
    }

    static void Create()
    {
        if (instance != null) return;
        var go = new GameObject("SceneLoader");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<SceneLoader>();
    }

    // ---------------------------------------------------------------- the loading steps

    IEnumerator Run(string sceneName)
    {
        busy = true;
        yield return Fade(alpha, 1f, 0.35f);

        showLoading = true;
        progress = 0f;
        AsyncOperation op = SceneManager.LoadSceneAsync(sceneName);
        if (op == null)
        {
            Debug.LogError("SceneLoader: scene '" + sceneName + "' is not in the Build Profiles Scene List.");
            showLoading = false;
            yield return Fade(1f, 0f, 0.35f);
            busy = false;
            yield break;
        }

        op.allowSceneActivation = false;
        while (op.progress < 0.9f)
        {
            progress = Mathf.Clamp01(op.progress / 0.9f);
            yield return null;
        }
        progress = 1f;
        yield return new WaitForSecondsRealtime(0.2f);

        GameState.SetPaused(false);          // never arrive in the next scene frozen
        op.allowSceneActivation = true;
        while (!op.isDone) yield return null;

        yield return new WaitForSecondsRealtime(0.4f);   // still black: the new scene sets itself up (car spawn, music)
        showLoading = false;
        yield return Fade(1f, 0f, 0.5f);
        busy = false;
    }

    IEnumerator Fade(float from, float to, float seconds)
    {
        float t = 0f;
        while (t < seconds)
        {
            t += Time.unscaledDeltaTime;
            alpha = Mathf.Lerp(from, to, Mathf.Clamp01(t / seconds));
            yield return null;
        }
        alpha = to;
    }

    // ---------------------------------------------------------------- drawing

    void OnGUI()
    {
        if (alpha <= 0.001f) return;
        GUI.depth = -1000;                      // on top of everything
        Vector2 s = GuiKit.Begin();
        GuiKit.Dim(new Rect(0f, 0f, s.x, s.y), alpha);

        if (showLoading)
        {
            GuiKit.Text(new Rect(s.x / 2f - 300f, 440f, 600f, 80f), "LOADING", 60, Color.white);

            var bar = new Rect(s.x / 2f - 300f, 540f, 600f, 16f);
            Fill(new Rect(bar.x - 3f, bar.y - 3f, bar.width + 6f, bar.height + 6f), new Color(1f, 1f, 1f, 0.25f));
            Fill(new Rect(bar.x, bar.y, bar.width * progress, bar.height), new Color(1f, 0.85f, 0.3f));
        }
        GuiKit.End();
    }

    static void Fill(Rect r, Color c)
    {
        Color old = GUI.color;
        GUI.color = c;
        GUI.DrawTexture(r, Texture2D.whiteTexture);
        GUI.color = old;
    }
}
