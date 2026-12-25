using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// The title screen. Put on an empty GameObject called "Menu" in the MainMenu scene.
/// Pages: Main, New Game confirmation, Settings, Controls, Credits.
/// Uses GuiKit, so it looks like your pause menu.
/// </summary>
public class MainMenu : MonoBehaviour
{
    [SerializeField] string title = "KANATRIYA";
    [SerializeField] string subtitle = "Tunisian racing and smuggling";
    [SerializeField] string version = "v0.1";

    [Tooltip("Optional. A screenshot of your game looks great here.")]
    [SerializeField] Texture2D background;

    [TextArea(12, 30)]
    [SerializeField] string creditLines =
        "A game by Mohamed Ali Ben Ghrib\n\n" +
        "Map data: (c) OpenStreetMap contributors (ODbL)\n" +
        "Characters: Microsoft Rocketbox (MIT), Mixamo\n" +
        "3D assets and textures: Kenney, Quaternius, ambientCG, rgsdev (CC0)\n\n" +
        "MUSIC\n" +
        "Kistol, omfgdude, beardalaxy, tebruno99, Joth  (OpenGameArt, CC0)\n" +
        "music_for_videos, lnplusmusic, sub_clair, tunetank  (Pixabay)\n\n" +
        "SOUNDS\n" +
        "Sea: straget    Birds: vdr3    Crickets: sengjinn  (Freesound, CC0)\n" +
        "Gravel: mpuffenbarger    Engine: milankovanda  (Freesound)\n" +
        "Wind: dragon-studio    Diesel: freesound_community  (Pixabay)";

    enum Page { Main, ConfirmNew, Settings, Controls, Credits }

    static readonly Color Gold = new Color(1f, 0.85f, 0.3f);
    static readonly Color Grey = new Color(0.85f, 0.85f, 0.85f);

    // The letters come from the player's own keyboard: Z Q S D on AZERTY, W A S D on QWERTY
    static string[][] ControlRows()
    {
        var k = Keyboard.current;
        string up = k != null ? k.wKey.displayName : "W", down = k != null ? k.sKey.displayName : "S";
        string left = k != null ? k.aKey.displayName : "A", right = k != null ? k.dKey.displayName : "D";
        return new[]
        {
            new[] { up + " " + down + "   or arrows", "Drive / brake and reverse" },
            new[] { left + " " + right + "   or arrows", "Steer" },
            new[] { "Space",          "Handbrake" },
            new[] { "E",              "Start a mission (at a green or yellow light)" },
            new[] { "Tab",            "Map" },
            new[] { "X (hold)",       "Look behind" },
            new[] { "R",              "Put the car back (press twice: back to the road)" },
            new[] { "T",              "Show / hide the GPS line" },
            new[] { "K    N",         "Music on / off,  next track" },
            new[] { "Space or Enter", "Skip a scene" },
            new[] { "P or Esc",       "Pause, restart the mission, change car" },
        };
    }

    Page page;
    SaveData save;      // the existing save, or null

    void Start()
    {
        Time.timeScale = 1f;
        AudioListener.pause = false;
        Cursor.visible = true;
        Cursor.lockState = CursorLockMode.None;
        SaveSystem.Mode = StartMode.None;
        save = SaveSystem.Load();
    }

    void Update()
    {
        var k = Keyboard.current;
        if (k != null && k.escapeKey.wasPressedThisFrame && page != Page.Main) GoBack();
    }

    void GoBack()
    {
        if (page == Page.Settings) SettingsManager.Save();
        page = Page.Main;
    }

    void StartGame(StartMode mode)
    {
        SaveSystem.Mode = mode;
        SceneLoader.Load(SceneLoader.GameScene);
    }

    static void QuitGame()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    // ---------------------------------------------------------------- drawing

    void OnGUI()
    {
        GUI.depth = 0;
        Vector2 s = GuiKit.Begin();
        var full = new Rect(0f, 0f, s.x, s.y);

        if (background != null)
        {
            GUI.DrawTexture(full, background, ScaleMode.ScaleAndCrop);
            GuiKit.Dim(full, 0.5f);
        }

        switch (page)
        {
            case Page.Main: DrawMain(s); break;
            case Page.ConfirmNew: DrawConfirm(s); break;
            case Page.Settings: DrawSettings(s); break;
            case Page.Controls: DrawControls(s); break;
            case Page.Credits: DrawCredits(s); break;
        }

        GuiKit.Text(new Rect(s.x - 330f, s.y - 60f, 300f, 40f), version, 22,
                    new Color(1f, 1f, 1f, 0.5f), TextAnchor.MiddleRight);
        GuiKit.End();
    }

    void DrawTitle(Vector2 s)
    {
        float cx = s.x / 2f;
        GuiKit.Text(new Rect(cx - 600f, 110f, 1200f, 140f), title, 120, Gold);
        GuiKit.Text(new Rect(cx - 600f, 245f, 1200f, 50f), subtitle, 32, Color.white);
    }

    void DrawHeader(Vector2 s, string text)
    {
        GuiKit.Text(new Rect(s.x / 2f - 400f, 130f, 800f, 100f), text, 72, Gold);
    }

    void DrawBack(Vector2 s)
    {
        if (GuiKit.Button(new Rect(s.x / 2f - 150f, 900f, 300f, 70f), "Back (Esc)")) GoBack();
    }

    void DrawMain(Vector2 s)
    {
        DrawTitle(s);
        float x = s.x / 2f - 200f, y = 360f;
        bool free = !SceneLoader.Busy;

        if (GuiKit.Button(new Rect(x, y, 400f, 70f), "Continue", free && save != null))
            StartGame(StartMode.Continue);
        y += 84f;

        if (GuiKit.Button(new Rect(x, y, 400f, 70f), "New Game", free))
        {
            if (save != null) page = Page.ConfirmNew;
            else StartGame(StartMode.NewGame);
        }
        y += 84f;

        if (GuiKit.Button(new Rect(x, y, 400f, 70f), "Settings", free)) page = Page.Settings;
        y += 84f;
        if (GuiKit.Button(new Rect(x, y, 400f, 70f), "Controls", free)) page = Page.Controls;
        y += 84f;
        if (GuiKit.Button(new Rect(x, y, 400f, 70f), "Credits", free)) page = Page.Credits;
        y += 84f;
        if (GuiKit.Button(new Rect(x, y, 400f, 70f), "Quit", free)) QuitGame();

        if (save != null)
        {
            string info = "Saved game:  " + save.money.ToString("N0") + " DT   |   " +
                          PlayTime(save.playTime) + " played   |   " +
                          save.MissionsCompleted + " missions done";
            GuiKit.Text(new Rect(s.x / 2f - 600f, 900f, 1200f, 40f), info, 26, Grey);
        }
    }

    void DrawConfirm(Vector2 s)
    {
        DrawTitle(s);
        float cx = s.x / 2f;
        GuiKit.Text(new Rect(cx - 600f, 400f, 1200f, 60f), "A saved game already exists.", 40, Color.white);
        GuiKit.Text(new Rect(cx - 600f, 460f, 1200f, 60f), "Starting a new game will replace it.", 34, Grey);

        if (GuiKit.Button(new Rect(cx - 320f, 580f, 300f, 80f), "Start new game", !SceneLoader.Busy))
            StartGame(StartMode.NewGame);
        if (GuiKit.Button(new Rect(cx + 20f, 580f, 300f, 80f), "Cancel"))
            page = Page.Main;
    }

    void DrawSettings(Vector2 s)
    {
        float cx = s.x / 2f;
        DrawHeader(s, "SETTINGS");

        float master = Slider(cx, 290f, "Master volume", SettingsManager.Master);
        if (!Mathf.Approximately(master, SettingsManager.Master)) SettingsManager.Master = master;

        float music = Slider(cx, 360f, "Music volume", SettingsManager.Music);
        if (!Mathf.Approximately(music, SettingsManager.Music)) SettingsManager.Music = music;

        float engine = Slider(cx, 430f, "Engine volume", SettingsManager.Engine);
        if (!Mathf.Approximately(engine, SettingsManager.Engine)) SettingsManager.Engine = engine;

        float ambience = Slider(cx, 500f, "Ambience volume", SettingsManager.Ambience);
        if (!Mathf.Approximately(ambience, SettingsManager.Ambience)) SettingsManager.Ambience = ambience;

        // Quality: < name >
        string[] names = QualitySettings.names;
        int q = Mathf.Clamp(SettingsManager.Quality, 0, names.Length - 1);
        GuiKit.Text(new Rect(cx - 450f, 590f, 450f, 60f), "Quality", 34, Color.white, TextAnchor.MiddleLeft);
        if (GuiKit.Button(new Rect(cx + 20f, 590f, 70f, 60f), "<"))
            SettingsManager.Quality = (q - 1 + names.Length) % names.Length;
        GuiKit.Text(new Rect(cx + 100f, 590f, 240f, 60f), names[q], 32, Gold);
        if (GuiKit.Button(new Rect(cx + 350f, 590f, 70f, 60f), ">"))
            SettingsManager.Quality = (q + 1) % names.Length;

        // Fullscreen
        if (GuiKit.Button(new Rect(cx - 200f, 690f, 400f, 70f),
                          "Fullscreen: " + (SettingsManager.Fullscreen ? "ON" : "OFF")))
            SettingsManager.Fullscreen = !SettingsManager.Fullscreen;

        DrawBack(s);
    }

    float Slider(float cx, float y, string label, float value)
    {
        GuiKit.Text(new Rect(cx - 450f, y, 450f, 60f), label, 34, Color.white, TextAnchor.MiddleLeft);
        float v = GUI.HorizontalSlider(new Rect(cx + 20f, y + 24f, 330f, 20f), value, 0f, 1f);
        GuiKit.Text(new Rect(cx + 370f, y, 100f, 60f), Mathf.RoundToInt(v * 100f) + "%", 30, Gold, TextAnchor.MiddleLeft);
        return v;
    }

    void DrawControls(Vector2 s)
    {
        float cx = s.x / 2f;
        DrawHeader(s, "CONTROLS");
        var rows = ControlRows();
        for (int i = 0; i < rows.Length; i++)
        {
            float y = 290f + i * 52f;
            GuiKit.Text(new Rect(cx - 520f, y, 480f, 50f), rows[i][0], 32, Gold, TextAnchor.MiddleRight);
            GuiKit.Text(new Rect(cx - 10f, y, 850f, 50f), rows[i][1], 32, Color.white, TextAnchor.MiddleLeft);
        }
        DrawBack(s);
    }

    void DrawCredits(Vector2 s)
    {
        DrawHeader(s, "CREDITS");
        GuiKit.Text(new Rect(s.x / 2f - 700f, 235f, 1400f, 660f), creditLines, 26, Color.white, TextAnchor.UpperCenter);
        DrawBack(s);
    }

    static string PlayTime(float seconds)
    {
        int minutes = Mathf.FloorToInt(seconds / 60f);
        return minutes >= 60 ? (minutes / 60) + " h " + (minutes % 60) + " min" : minutes + " min";
    }
}
