using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// P (or Esc) opens / closes the pause menu. Stops time and all audio.
/// Put on an empty GameObject called "Systems".
/// </summary>
public class PauseMenu : MonoBehaviour
{
    bool open;
    bool choosingCar;                                  // the "Change car" page
    bool graphics;                                     // the "Graphics" page

    void Start() => GameState.SetPaused(false);   // make sure we always start unpaused

    void Update()
    {
        var k = Keyboard.current;
        if (k == null) return;

        if (k.pKey.wasPressedThisFrame || k.escapeKey.wasPressedThisFrame)
        {
            if (open && choosingCar) choosingCar = false;   // back to the first page
            else if (open && graphics) CloseGraphics();
            else if (open) Resume();
            else if (!GameState.Paused) Open();    // ignore if the result screen is showing
        }
    }

    void Open()
    {
        open = true;
        choosingCar = graphics = false;
        GameState.SetPaused(true, true);
    }

    void CloseGraphics()
    {
        graphics = false;
        SettingsManager.Save();
    }

    void Resume()
    {
        open = false;
        GameState.SetPaused(false);
    }

    void OnGUI()
    {
        if (!open) return;
        GUI.depth = -10;                                   // draw on top of the HUD
        Vector2 screen = GuiKit.Begin();

        if (graphics)                                      // on the right, the game stays visible so you see every change
        {
            var side = new Rect(screen.x - GraphicsMenu.Width - 60f, 0f, GraphicsMenu.Width + 60f, screen.y);
            GuiKit.Dim(side, 0.78f);
            if (GraphicsMenu.Draw(screen, side.x + 30f)) CloseGraphics();
            GuiKit.End();
            return;
        }

        GuiKit.Dim(new Rect(0, 0, screen.x, screen.y), 0.65f);

        if (choosingCar)
        {
            CarPage(screen);
            GuiKit.End();
            return;
        }

        GuiKit.Text(new Rect(screen.x / 2 - 300, 250, 600, 100), "PAUSED", 80, Color.white);

        float x = screen.x / 2 - 200;
        var mm = MissionManager.Instance;
        bool canRestart = mm != null && mm.State == MissionState.Active;

        if (GuiKit.Button(new Rect(x, 400, 400, 70), "Resume (P)"))
            Resume();

        if (GuiKit.Button(new Rect(x, 490, 400, 70), "Restart mission", canRestart))
        {
            Resume();
            mm.RestartMission();
        }

        var garage = CarManager.Instance;
        if (GuiKit.Button(new Rect(x, 580, 400, 70), "Change car", garage != null && garage.Count > 1))
            choosingCar = true;

        if (GuiKit.Button(new Rect(x, 670, 400, 70), "Graphics", ViewSettings.Current != null))
            graphics = true;

        if (GuiKit.Button(new Rect(x, 760, 400, 70), "Quit to Menu"))
        {
            open = false;                              // hide this menu while the screen fades
            SaveSystem.Save();
            SceneLoader.Load(SceneLoader.MenuScene);   // the loader un-pauses the game by itself
        }

        if (GuiKit.Button(new Rect(x, 850, 400, 70), "Quit to Desktop"))
        {
            GameState.SetPaused(false);
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        GuiKit.End();
    }

    void CarPage(Vector2 screen)
    {
        var garage = CarManager.Instance;
        if (garage == null) { choosingCar = false; return; }

        GuiKit.Text(new Rect(screen.x / 2 - 400, 170, 800, 90), "CHOOSE YOUR CAR", 64, Color.white);
        string no = garage.WhyNot;
        if (no != "") GuiKit.Text(new Rect(screen.x / 2 - 400, 260, 800, 50), no, 30, new Color(1f, 0.72f, 0.25f));

        float x = screen.x / 2 - 300, y = 330;
        for (int i = 0; i < garage.Count; i++, y += 85)
        {
            bool mine = i == garage.Current;
            string text = garage.NameOf(i) + (mine ? "   (driving)" : "   " + Mathf.RoundToInt(garage.TopSpeedOf(i)) + " km/h");
            if (GuiKit.Button(new Rect(x, y, 600, 70), text, !mine && no == ""))
            {
                Resume();
                garage.Drive(i);
            }
        }
        if (GuiKit.Button(new Rect(x, y + 25, 600, 70), "Back")) choosingCar = false;
    }
}
