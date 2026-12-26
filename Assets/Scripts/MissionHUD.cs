using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Draws: money, "Press E" prompt, mission timer + distance + cargo bar, result screen and the minimap.
/// Put on the "Systems" GameObject.
/// </summary>
public class MissionHUD : MonoBehaviour
{
    public enum Corner { TopLeft, BottomLeft }

    [SerializeField] MinimapCamera minimap;
    [SerializeField] Corner minimapCorner = Corner.BottomLeft;
    [SerializeField] float minimapSize = 260f;
    [SerializeField] float margin = 30f;
    [Tooltip("The story opens with a clean picture: this many seconds of Mission 1 without map, money, speed, light beam and route line. Then they slide in. 0 = off.")]
    [SerializeField] float cleanOpeningSeconds = 12f;

    /// <summary>0 = the clean picture of the opening, 1 = everything is on the screen. Speedometer, light beam and route line read it.</summary>
    public static float Shown { get; private set; } = 1f;

    bool opening;
    float openingTime;
    MissionState lastState = MissionState.Idle;

    static readonly Color Gold = new Color(1f, 0.85f, 0.3f);

    void Awake() => Shown = 1f;
    void OnDestroy() => Shown = 1f;

    /// <summary>How far an element still has to slide, for something that comes in from 'distance' away.</summary>
    public static float Slide(float distance)
    {
        float rest = 1f - Shown;
        return distance * rest * rest * rest;
    }

    // Mission 1 from its first leg: nothing on the screen for some seconds. A restart from a checkpoint or a later leg starts normally.
    void UpdateOpening(MissionManager m)
    {
        MissionState state = m != null ? m.State : MissionState.Idle;
        if (state == MissionState.Active && lastState != MissionState.Active && cleanOpeningSeconds > 0f &&
            m.Current != null && m.Current.storyOrder == 1 && m.StopIndex == 0)
        {
            opening = true;
            openingTime = 0f;
            Shown = 0f;
        }
        lastState = state;

        if (opening)
        {
            if (!ScreenFader.Blocking && !GameState.Paused) openingTime += Time.deltaTime;    // counts from when the picture opens
            if (openingTime >= cleanOpeningSeconds || state != MissionState.Active) opening = false;
        }
        Shown = opening ? 0f : Mathf.MoveTowards(Shown, 1f, Time.unscaledDeltaTime / 1.6f);
    }

    void Update()
    {
        var m = MissionManager.Instance;
        UpdateOpening(m);
        var k = Keyboard.current;
        if (m == null || k == null || !m.IsFinished) return;

        // Result screen shortcuts
        if (k.enterKey.wasPressedThisFrame) m.Continue();
        else if (k.rKey.wasPressedThisFrame && !m.ScriptedBust) m.RestartMission();
    }

    void OnGUI()
    {
        if (Cutscene.Active) return;                    // cutscenes show only the picture and the subtitles
        GUI.depth = 0;
        Vector2 screen = GuiKit.Begin();
        var m = MissionManager.Instance;
        still = GUI.matrix;

        // Money (top right)
        if (Shown > 0f)
        {
            Move(-Slide(260f));
            GuiKit.Text(new Rect(screen.x - 330, 20, 300, 50), GameState.Money + " DT", 36, Gold, TextAnchor.MiddleRight);
            if (m != null) DrawStory(screen, m);
            Move(Slide(420f));
            DrawMinimap(screen);
            Move(0f);
        }
        if (m != null) DrawPay(screen, m);
        PhoneMessage.Draw(screen);

        if (m != null)
        {
            if (m.State == MissionState.Idle && m.Nearby != null) DrawPrompt(screen, m.Nearby);
            else if (m.State == MissionState.Active) DrawActive(screen, m);
            else if (m.IsFinished) DrawResult(screen, m);
        }

        GuiKit.End();
    }

    Matrix4x4 still;

    // Everything drawn after this is this much lower (or higher) on the screen
    void Move(float down) => GUI.matrix = still * Matrix4x4.Translate(new Vector3(0f, down, 0f));

    void DrawMinimap(Vector2 screen)
    {
        if (minimap == null || minimap.Texture == null) return;
        float y = minimapCorner == Corner.TopLeft ? margin : screen.y - minimapSize - margin;
        var r = new Rect(margin, y, minimapSize, minimapSize);

        GuiKit.Dim(new Rect(r.x - 4, r.y - 4, r.width + 8, r.height + 8), 0.9f);   // border
        GUI.DrawTexture(r, minimap.Texture, ScaleMode.StretchToFill, false);
        DrawClock(r);
    }

    // The time of day, on a small label glued to the minimap
    void DrawClock(Rect map)
    {
        var tod = TimeOfDay.Instance;
        if (tod == null) return;
        int minutes = Mathf.FloorToInt(Mathf.Repeat(tod.hour, 24f) * 60f);
        const float w = 92f, h = 36f;
        float y = minimapCorner == Corner.TopLeft ? map.yMax + 4f : map.y - 4f - h;
        var r = new Rect(map.x - 4f, y, w, h);
        GuiKit.Dim(r, 0.75f);
        // white by day, light blue at night
        Color c = Color.Lerp(new Color(0.6f, 0.78f, 1f), Color.white, tod.Daylight);
        GuiKit.Text(r, (minutes / 60).ToString("00") + ":" + (minutes % 60).ToString("00"), 26, c);
    }

    void DrawPrompt(Vector2 screen, MissionPickup p)
    {
        GuiKit.Text(new Rect(screen.x / 2 - 500, 740, 1000, 60), "Press E to start: " + p.title, 44, Color.white);
        GuiKit.Text(new Rect(screen.x / 2 - 500, 800, 1000, 40),
                    "Time limit " + FormatTime(p.timeLimit) + "  -  Reward up to " + p.reward + " DT", 28, Gold);
        if (!string.IsNullOrEmpty(p.description))
            GuiKit.Text(new Rect(screen.x / 2 - 500, 842, 1000, 40), p.description, 24, new Color(0.85f, 0.85f, 0.85f));
    }

    void DrawActive(Vector2 screen, MissionManager m)
    {
        // Tutorial / help line of this leg. Also in the clean opening: a new player must know the keys.
        if (!string.IsNullOrEmpty(m.CurrentHint))
        {
            // at the very bottom, under the subtitles, between the minimap and the speedometer
            var hr = new Rect(screen.x / 2 - 420, 1004, 840, 38);
            GuiKit.Dim(hr, 0.45f);
            GuiKit.Text(hr, m.CurrentHint, 22, new Color(0.92f, 0.92f, 0.92f));
        }
        if (Shown <= 0f) return;

        Move(-Slide(260f));
        DrawMission(screen, m);
        Move(0f);
    }

    void DrawMission(Vector2 screen, MissionManager m)
    {
        if (m.ClockRunning)
        {
            Color timeColor = m.TimeLeft < 10f ? new Color(1f, 0.3f, 0.25f) : Color.white;
            GuiKit.Text(new Rect(screen.x / 2 - 200, 20, 400, 80), FormatTime(m.TimeLeft), 64, timeColor);
        }
        GuiKit.Text(new Rect(screen.x / 2 - 300, 100, 600, 40), m.Current.title, 26, new Color(0.85f, 0.85f, 0.85f));

        // Road distance when the route line is available, otherwise straight-line distance
        if (m.Destination != null)
        {
            float shown = (RouteGuide.Instance != null && RouteGuide.Instance.RouteLength > 0f)
                          ? RouteGuide.Instance.RouteLength : m.Distance;
            string dist = shown >= 1000f ? (shown / 1000f).ToString("0.0") + " km"
                                         : Mathf.RoundToInt(shown) + " m";
            GuiKit.Text(new Rect(screen.x / 2 - 300, 135, 600, 50), dist, 36, Gold);
        }

        if (!m.CargoInCar) return;

        // Cargo health bar
        float h = Mathf.Clamp01(m.CargoLeft);
        var bar = new Rect(screen.x / 2 - 160, 192, 320, 18);
        Fill(new Rect(bar.x - 3, bar.y - 3, bar.width + 6, bar.height + 6), new Color(0f, 0f, 0f, 0.7f));
        Fill(new Rect(bar.x, bar.y, bar.width * h, bar.height),
             Color.Lerp(new Color(1f, 0.3f, 0.25f), new Color(0.4f, 1f, 0.5f), h));
        GuiKit.Text(new Rect(bar.x, bar.y + 22, bar.width, 30),
                    m.Current.cargoName + " " + Mathf.RoundToInt(h * 100f) + "%", 22, Color.white);
    }

    // Story line under the money: day, days left, and the treatment deposit (shown in story missions)
    void DrawStory(Vector2 screen, MissionManager m)
    {
        bool story = m.NextStoryOrder > 0 || (m.Current != null && m.Current.storyOrder > 0);
        if (!story) return;
        float x = screen.x - 330, w = 300;
        GuiKit.Text(new Rect(x, 62, w, 30), "Day " + DayClock.Day + "  -  " + DayClock.DaysLeft + " days left", 24,
                    DayClock.DaysLeft <= 10 ? new Color(1f, 0.35f, 0.3f) : new Color(1f, 0.6f, 0.5f), TextAnchor.MiddleRight);
        float f = Mathf.Clamp01(GameState.Money / (float)DayClock.Goal);
        var bar = new Rect(x + 60, 96, w - 60, 8);
        Fill(new Rect(bar.x - 2, bar.y - 2, bar.width + 4, bar.height + 4), new Color(0f, 0f, 0f, 0.6f));
        Fill(new Rect(bar.x, bar.y, bar.width * f, bar.height), Gold);
        GuiKit.Text(new Rect(x, 104, w, 26), GameState.Money.ToString("N0") + " / " + DayClock.Goal.ToString("N0") + " DT", 20,
                    new Color(0.9f, 0.9f, 0.9f), TextAnchor.MiddleRight);
    }

    // Big "+300 DT" banner in the middle of the screen when a leg pays you
    void DrawPay(Vector2 screen, MissionManager m)
    {
        const float show = 4f;
        float since = Time.unscaledTime - m.LastPayTime;
        if (m.LastPay <= 0 || since < 0f || since > show) return;

        float a = Mathf.Clamp01(since / 0.25f) * Mathf.Clamp01((show - since) / 0.6f);   // fade in, then out
        float pop = 1f + 0.15f * Mathf.Clamp01(1f - since / 0.3f);                       // small "pop" at the start
        var box = new Rect(screen.x / 2 - 320, 210, 640, 150);
        GuiKit.Dim(box, 0.55f * a);
        GuiKit.Text(new Rect(box.x, box.y + 8, box.width, 90), "+" + m.LastPay + " DT",
                    Mathf.RoundToInt(64 * pop), new Color(0.45f, 1f, 0.5f, a));
        GuiKit.Text(new Rect(box.x, box.y + 92, box.width, 44), m.LastPayText, 30, new Color(1f, 1f, 1f, a));
    }

    void DrawResult(Vector2 screen, MissionManager m)
    {
        bool win = m.State == MissionState.Success && !m.ScriptedBust;
        bool bust = m.ScriptedBust;

        GuiKit.Dim(new Rect(0, 0, screen.x, screen.y), 0.6f);
        var panel = new Rect(screen.x / 2 - 380, 250, 760, 480);
        GuiKit.Dim(panel, 0.8f);

        GuiKit.Text(new Rect(panel.x, panel.y + 30, panel.width, 100),
                    win ? "MISSION COMPLETE" : (bust ? "BUSTED" : "MISSION FAILED"), 64,
                    win ? new Color(0.4f, 1f, 0.5f) : new Color(1f, 0.35f, 0.3f));

        if (win)
        {
            if (m.FinishedWithClock)
                GuiKit.Text(new Rect(panel.x, panel.y + 150, panel.width, 50), "Time left: " + FormatTime(m.TimeLeft), 38, Color.white);
            GuiKit.Text(new Rect(panel.x, panel.y + 205, panel.width, 50), "Cargo: " + Mathf.RoundToInt(m.CargoLeft * 100f) + "%", 38, Color.white);
            GuiKit.Text(new Rect(panel.x, panel.y + 260, panel.width, 50), "Reward: +" + m.LastReward + " DT", 38, Gold);
            if (m.Current != null && m.Current.storyOrder > 0)
                GuiKit.Text(new Rect(panel.x, panel.y + 300, panel.width, 40), DayClock.DaysLeft + " days left", 30, new Color(1f, 0.55f, 0.45f));
        }
        else if (bust)
        {
            GuiKit.Text(new Rect(panel.x, panel.y + 150, panel.width, 50), "The cargo is lost", 38, Color.white);
            if (m.LastReward > 0)
                GuiKit.Text(new Rect(panel.x, panel.y + 205, panel.width, 50), "Earned on the way: +" + m.LastReward + " DT", 38, Gold);
            GuiKit.Text(new Rect(panel.x, panel.y + 260, panel.width, 50), DayClock.DaysLeft + " days left", 38, new Color(1f, 0.55f, 0.45f));
        }
        else
        {
            GuiKit.Text(new Rect(panel.x, panel.y + 170, panel.width, 50),
                        string.IsNullOrEmpty(m.FailReason) ? "Mission failed" : m.FailReason, 38, Color.white);
        }

        if (bust)
        {
            if (GuiKit.Button(new Rect(panel.x + 230, panel.y + 340, 300, 80), "Continue (Enter)", m.CanContinue)) m.Continue();
        }
        else
        {
            if (GuiKit.Button(new Rect(panel.x + 60, panel.y + 340, 300, 80), "Restart (R)")) m.RestartMission();
            if (GuiKit.Button(new Rect(panel.x + 400, panel.y + 340, 300, 80), "Continue (Enter)")) m.Continue();
        }
    }

    static void Fill(Rect r, Color c)
    {
        Color old = GUI.color;
        GUI.color = c;
        GUI.DrawTexture(r, Texture2D.whiteTexture);
        GUI.color = old;
    }

    static string FormatTime(float seconds)
    {
        int s = Mathf.CeilToInt(Mathf.Max(0f, seconds));
        return (s / 60) + ":" + (s % 60).ToString("00");
    }
}
