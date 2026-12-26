using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Video;

/// <summary>
/// The title screen. Put on an empty GameObject called "Menu" in the MainMenu scene.
/// Pages: Main, New Game confirmation, Settings, Graphics, Controls, Credits.
/// Uses GuiKit, so it looks like your pause menu.
/// Background: the video Assets/Game/Resources/MenuVideo.mp4 if it exists (made with RacerTN > Film For The Menu), or the picture, or black.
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

    enum Page { Main, ConfirmNew, Settings, Graphics, Controls, Credits }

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
    VideoPlayer video;  // null = no video in the project
    Texture2D shade;    // dark on the left, clear on the right

    void Start()
    {
        Time.timeScale = 1f;
        AudioListener.pause = false;
        Cursor.visible = true;
        Cursor.lockState = CursorLockMode.None;
        SaveSystem.Mode = StartMode.None;
        save = SaveSystem.Load();
        StartVideo();
    }

    void StartVideo()
    {
        var clip = Resources.Load<VideoClip>("MenuVideo");
        if (clip == null) return;
        video = gameObject.AddComponent<VideoPlayer>();
        video.clip = clip;
        video.isLooping = true;
        video.audioOutputMode = VideoAudioOutputMode.None;
        video.renderMode = VideoRenderMode.RenderTexture;
        video.targetTexture = new RenderTexture((int)clip.width, (int)clip.height, 0);
        video.Play();

        shade = new Texture2D(64, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (int i = 0; i < 64; i++) shade.SetPixel(i, 0, new Color(0f, 0f, 0f, Mathf.SmoothStep(0.85f, 0f, i / 40f)));
        shade.Apply();
    }

    void OnDestroy()
    {
        if (video != null) video.targetTexture.Release();
    }

    // The menu is on the left when there is a video, so you see the car. Without a video it stays in the middle.
    float Middle(Vector2 s) => video != null ? 500f : s.x / 2f;

    void DrawVideo(Rect full)
    {
        if (video.frame > 0) GUI.DrawTexture(full, video.targetTexture, ScaleMode.ScaleAndCrop, false);
        float toCut = Mathf.Min((float)video.time, (float)(video.length - video.time));       // seconds to the place where the loop starts again
        GuiKit.Dim(full, video.frame > 0 ? 1f - Mathf.Clamp01(toCut / 0.6f) : 1f);            // a short fade hides the jump
        if (page == Page.Main || page == Page.ConfirmNew) GUI.DrawTexture(full, shade);
        else GuiKit.Dim(full, 0.72f);                                                         // darker behind the settings, so you can read them
    }

    void Update()
    {
        var k = Keyboard.current;
        if (k != null && k.escapeKey.wasPressedThisFrame && page != Page.Main) GoBack();
    }

    void GoBack()
    {
        if (page == Page.Settings || page == Page.Graphics) SettingsManager.Save();
        page = page == Page.Graphics ? Page.Settings : Page.Main;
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

        if (video != null) DrawVideo(full);
        else if (background != null)
        {
            GUI.DrawTexture(full, background, ScaleMode.ScaleAndCrop);
            GuiKit.Dim(full, 0.5f);
        }

        switch (page)
        {
            case Page.Main: DrawMain(s); break;
            case Page.ConfirmNew: DrawConfirm(s); break;
            case Page.Settings: DrawSettings(s); break;
            case Page.Graphics: if (GraphicsMenu.Draw(s, s.x / 2f - GraphicsMenu.Width / 2f)) GoBack(); break;
            case Page.Controls: DrawControls(s); break;
            case Page.Credits: DrawCredits(s); break;
        }

        GuiKit.Text(new Rect(s.x - 330f, s.y - 60f, 300f, 40f), version, 22,
                    new Color(1f, 1f, 1f, 0.5f), TextAnchor.MiddleRight);
        GuiKit.End();
    }

    void DrawTitle(Vector2 s)
    {
        float cx = Middle(s);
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
        float x = Middle(s) - 200f, y = 360f;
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
                          save.MissionsCompleted + (save.MissionsCompleted == 1 ? " mission done" : " missions done");
            GuiKit.Text(new Rect(Middle(s) - 600f, 900f, 1200f, 40f), info, 26, Grey);
        }
    }

    void DrawConfirm(Vector2 s)
    {
        DrawTitle(s);
        float cx = Middle(s);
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

        // Low / Medium / High / Super High / Custom, on its own page
        if (GuiKit.Button(new Rect(cx - 200f, 600f, 400f, 70f), "Graphics", ViewSettings.Current != null)) page = Page.Graphics;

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
