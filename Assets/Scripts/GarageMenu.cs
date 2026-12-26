using System.Reflection;
using UnityEngine;

/// <summary>
/// The buttons of the garage (Garage makes the 3D picture behind them). Opened from the pause menu.
/// Left: the name, the price and the numbers of the car. Right: its colours. Bottom: next car, buy, drive.
/// You can try colours on a car before you buy it. They are kept only if the car is yours.
/// Nothing to add to the scene.
/// </summary>
public static class GarageMenu
{
    static readonly Color Gold = new Color(1f, 0.8f, 0.3f), Grey = new Color(0.72f, 0.77f, 0.84f), Green = new Color(0.36f, 0.86f, 0.52f);
    static readonly Color Glass = new Color(0.04f, 0.06f, 0.1f, 0.84f), Blue = new Color(0.13f, 0.4f, 0.72f), Dull = new Color(0.2f, 0.24f, 0.3f);

    static int shown;                 // the car on the turntable
    static CarLook look;              // its colours
    static bool sure, changed, dragging;

    static CarManager Cars => CarManager.Instance;

    // ================================================================ open, close, next car

    public static void Open()
    {
        if (!Garage.Open()) return;
        changed = dragging = false;
        Show(Cars.Current);
    }

    public static void Close()
    {
        PutBack();
        if (changed) SaveSystem.Save();
        Garage.Close();
    }

    static void Show(int car)
    {
        shown = car;
        look = Cars.LookOf(car);
        sure = false;
        Garage.Instance.Show(Cars.CarOf(car));
    }

    static void Next(int step)
    {
        if (Cars.Count < 2) return;
        PutBack();
        Show((shown + step + Cars.Count) % Cars.Count);
    }

    // Colours you only tried on a car that is not yours go away again
    static void PutBack()
    {
        if (!Cars.Owns(shown)) CarLooks.Apply(Paint, Cars.LookOf(shown));
    }

    static CarPaint Paint => Cars.CarOf(shown).GetComponent<CarPaint>();

    static void Repaint()
    {
        CarLooks.Apply(Paint, look);
        Garage.Instance.Repaint();
        if (!Cars.Owns(shown)) return;
        Cars.SaveLook(look);
        changed = true;
    }

    // ================================================================ drawing

    /// <summary>Call every OnGUI. True = the player chose a car and drives away.</summary>
    public static bool Draw(Vector2 screen)
    {
        var all = new Rect(0f, 0f, screen.x, screen.y);
        GUI.DrawTexture(all, Garage.Instance.Picture, ScaleMode.StretchToFill, false);
        GuiKit.Dim(all, Garage.Instance.Dark);

        GuiKit.Text(new Rect(44f, 30f, 500f, 60f), "GARAGE", 46, Color.white, TextAnchor.MiddleLeft);
        GuiKit.Text(new Rect(screen.x - 444f, 30f, 400f, 60f), Dinars(GameState.Money), 42, Gold, TextAnchor.MiddleRight);

        CarPanel(new Rect(40f, 120f, 400f, 560f));
        if (Paint != null) PaintPanel(new Rect(screen.x - 440f, 120f, 400f, 740f));
        if (Button(new Rect(40f, 950f, 200f, 70f), "Back", Dull)) { Close(); return false; }

        bool drive = BottomBar(screen);
        if (drive) { Close(); return true; }
        Mouse();
        return false;
    }

    static void CarPanel(Rect p)
    {
        Box(p, Glass, 22f);
        bool mine = Cars.Owns(shown);
        string state = shown == Cars.Current ? "YOU DRIVE IT" : mine ? "YOURS" : "FOR SALE";
        Color c = mine ? Green : Gold;
        Box(new Rect(p.x + 28f, p.y + 28f, 190f, 38f), new Color(c.r, c.g, c.b, 0.2f), 19f);
        GuiKit.Text(new Rect(p.x + 28f, p.y + 28f, 190f, 38f), state, 21, c);
        GuiKit.Text(new Rect(p.x + 28f, p.y + 78f, 350f, 64f), Cars.NameOf(shown), 44, Color.white, TextAnchor.MiddleLeft);

        float hp = Number(shown, "horsepower"), to100 = SecondsTo100(shown);
        GuiKit.Text(new Rect(p.x + 28f, p.y + 138f, 350f, 34f), hp.ToString("0") + " hp    " + Number(shown, "mass").ToString("0") + " kg", 24, Grey, TextAnchor.MiddleLeft);

        int now = Cars.Current;
        Bar(p, 200f, "Top speed", Cars.TopSpeedOf(shown).ToString("0") + " km/h", Cars.TopSpeedOf(shown) / 280f, Cars.TopSpeedOf(now) / 280f);
        Bar(p, 280f, "0 to 100 km/h", to100.ToString("0.0") + " s", 3f / to100, 3f / SecondsTo100(now));
        Bar(p, 360f, "Handling", Points(Handling(shown)), Handling(shown), Handling(now));
        Bar(p, 440f, "Off road", Points(Number(shown, "offRoadSkill")), Number(shown, "offRoadSkill"), Number(now, "offRoadSkill"));
        if (shown != now)
        {
            Box(new Rect(p.x + 28f, p.y + 523f, 4f, 20f), Color.white, 2f);
            GuiKit.Text(new Rect(p.x + 42f, p.y + 515f, 330f, 34f), "= the car you drive now", 20, Grey, TextAnchor.MiddleLeft);
        }
    }

    // One number: its name, its value, a bar, and a white line where the car you drive now is
    static void Bar(Rect p, float y, string name, string value, float amount, float yours)
    {
        float x = p.x + 28f, w = p.width - 56f;
        GuiKit.Text(new Rect(x, p.y + y, w, 34f), name, 24, Grey, TextAnchor.MiddleLeft);
        GuiKit.Text(new Rect(x, p.y + y, w, 34f), value, 26, Color.white, TextAnchor.MiddleRight);
        Box(new Rect(x, p.y + y + 42f, w, 12f), new Color(1f, 1f, 1f, 0.13f), 6f);
        Box(new Rect(x, p.y + y + 42f, w * Mathf.Clamp(amount, 0.04f, 1f), 12f), Color.Lerp(Blue, Color.white, 0.2f), 6f);
        if (shown != Cars.Current) Box(new Rect(x + w * Mathf.Clamp01(yours) - 2f, p.y + y + 37f, 4f, 22f), Color.white, 2f);
    }

    static void PaintPanel(Rect p)
    {
        Box(p, Glass, 22f);
        float x = p.x + 28f, w = p.width - 56f;
        CarPaint car = Paint;

        Title(x, p.y + 22f, "PAINT");
        if (Circles(x, p.y + 64f, w, CarLooks.OriginalPaint(car), CarLooks.Paints, ref look.paint)) Repaint();
        Title(x, p.y + 192f, "FINISH");
        if (Choices(x, p.y + 234f, w, CarLooks.Finishes, 2, ref look.finish)) Repaint();
        Title(x, p.y + 378f, "RIMS");
        if (Circles(x, p.y + 420f, w, CarLooks.OriginalRims(car), CarLooks.Rims, ref look.rims)) Repaint();
        Title(x, p.y + 492f, "WINDOWS");
        if (Choices(x, p.y + 534f, w, CarLooks.Windows, 3, ref look.windows)) Repaint();

        bool original = look.paint < 0 && look.finish < 0 && look.rims < 0 && look.windows < 0;
        if (Button(new Rect(x, p.y + 622f, w, 56f), "Original look", Dull, !original))
        {
            look.paint = look.finish = look.rims = look.windows = -1;
            Repaint();
        }
        GuiKit.Text(new Rect(x, p.y + 690f, w, 32f), Cars.Owns(shown) ? "Free, and saved by itself" : "Just trying: buy the car to keep it", 20, Grey);
    }

    static bool BottomBar(Vector2 screen)
    {
        float mid = screen.x / 2f, y = 920f;
        bool mine = Cars.Owns(shown), driving = shown == Cars.Current;
        int price = Cars.PriceOf(shown), missing = price - GameState.Money;
        string no = Cars.WhyNot, text = "Buy for " + Dinars(price);
        if (driving) text = "You drive this car";
        else if (mine) text = "Drive this car";
        else if (missing > 0) text = Dinars(price);
        else if (sure) text = "Sure? Click again";

        // The line above the button says why it is off
        string why = driving ? "" : no != "" ? no : !mine && missing > 0 ? "You need " + Dinars(missing) + " more" : "";
        if (why != "") GuiKit.Text(new Rect(mid - 300f, y - 50f, 600f, 40f), why, 26, Gold);

        if (Cars.Count > 1)
        {
            if (Button(new Rect(mid - 290f, y, 80f, 84f), "<", Dull)) Next(-1);
            if (Button(new Rect(mid + 210f, y, 80f, 84f), ">", Dull)) Next(1);
        }
        Color colour = mine ? Blue : sure ? new Color(0.8f, 0.42f, 0.08f) : new Color(0.14f, 0.5f, 0.27f);
        if (Button(new Rect(mid - 195f, y, 390f, 84f), text, colour, why == "" && !driving))
        {
            if (mine) { Cars.Drive(shown); return true; }
            if (!sure) sure = true;                                  // the first click only asks
            else if (Cars.Buy(shown)) { sure = false; Repaint(); }   // the colours you tried come with it
        }

        for (int i = 0; i < Cars.Count; i++)                         // one dot per car
            Box(new Rect(mid + (i - (Cars.Count - 1) / 2f) * 26f - 6f, y + 98f, 12f, 12f), i == shown ? Color.white : new Color(1f, 1f, 1f, 0.3f), 6f);
        GuiKit.Text(new Rect(mid - 300f, y + 116f, 600f, 32f), "Drag to turn     Scroll to zoom", 20, Grey);
        return false;
    }

    // Drag anywhere that is not a button = turn the car. The arrow keys change the car.
    static void Mouse()
    {
        Event e = Event.current;
        if (e.type == EventType.MouseDown) dragging = true;
        else if (e.rawType == EventType.MouseUp) dragging = false;
        else if (e.type == EventType.MouseDrag && dragging) Garage.Instance.Turn(-e.delta.x * 0.35f);
        else if (e.type == EventType.ScrollWheel) Garage.Instance.Zoom(-e.delta.y * 0.06f);
        else if (e.type == EventType.KeyDown && e.keyCode == KeyCode.LeftArrow) Next(-1);
        else if (e.type == EventType.KeyDown && e.keyCode == KeyCode.RightArrow) Next(1);
        else return;
        if (e.type != EventType.Used) e.Use();
    }

    // ================================================================ the numbers of the car

    // Reads a number of the car's CarController (they are private there, so nobody can change them by accident)
    static float Number(int car, string field)
    {
        var c = Cars.CarOf(car).GetComponent<CarController>();
        var f = typeof(CarController).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic);
        return c != null && f != null ? (float)f.GetValue(c) : 0f;
    }

    // Drives the car in a straight line, on paper: the same engine and air formulas as CarController
    static float SecondsTo100(int car)
    {
        float mass = Mathf.Max(1f, Number(car, "mass")), top = Mathf.Max(5f, Cars.TopSpeedOf(car) / 3.6f);
        float power = Number(car, "horsepower") * 745.7f * 0.88f, pull = Number(car, "launchG") * mass * 9.81f;
        float speed = 0f, time = 0f;
        while (speed < 100f / 3.6f && time < 60f)
        {
            float force = Mathf.Min(pull, power / Mathf.Max(1f, speed)) - power / (top * top * top) * speed * speed;
            speed += force / mass * 0.02f;
            time += 0.02f;
        }
        return time;
    }

    static float Handling(int car) => Mathf.InverseLerp(0.55f, 1.15f, Number(car, "tyreGrip"));
    static string Points(float v) => Mathf.Max(1, Mathf.RoundToInt(v * 10f)) + " / 10";
    static string Dinars(int money) => money.ToString("N0") + " DT";

    // ================================================================ small drawing helpers

    static void Box(Rect r, Color c, float round) =>
        GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, c, 0f, round);

    static void Ring(Rect r, Color c, float thick) =>
        GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, c, thick, r.width / 2f);

    static void Title(float x, float y, string text) => GuiKit.Text(new Rect(x, y, 300f, 32f), text, 22, Grey, TextAnchor.MiddleLeft);

    static bool Button(Rect r, string text, Color c, bool on = true)
    {
        bool over = on && r.Contains(Event.current.mousePosition);
        Color back = over ? Color.Lerp(c, Color.white, 0.18f) : c;
        back.a = on ? 0.96f : 0.45f;
        Box(r, back, 16f);
        GuiKit.Text(r, text, 30, on ? Color.white : new Color(1f, 1f, 1f, 0.55f));
        return Click(r, on);
    }

    static bool Click(Rect r, bool on = true)
    {
        bool old = GUI.enabled;
        GUI.enabled = on;
        bool clicked = GUI.Button(r, "", GUIStyle.none);
        GUI.enabled = old;
        return clicked;
    }

    // Round colour buttons, seven in a row. The first one is the original colour (-1).
    static bool Circles(float x, float y, float w, Color original, Color[] colors, ref int chosen)
    {
        bool clicked = false;
        for (int i = -1; i < colors.Length; i++)
        {
            int n = i + 1;
            var r = new Rect(x + n % 7 * (w - 40f) / 6f, y + n / 7 * 56f, 40f, 40f);
            Box(r, i < 0 ? original : colors[i], 20f);
            Ring(r, new Color(1f, 1f, 1f, 0.35f), 2f);
            if (chosen == i) Ring(new Rect(r.x - 6f, r.y - 6f, 52f, 52f), Color.white, 3f);
            if (!Click(r) || chosen == i) continue;
            chosen = i;
            clicked = true;
        }
        return clicked;
    }

    // Buttons where one is chosen. Click the chosen one again = back to the original (-1).
    static bool Choices(float x, float y, float w, string[] names, int perRow, ref int chosen)
    {
        bool clicked = false;
        float one = (w - 10f * (perRow - 1)) / perRow;
        for (int i = 0; i < names.Length; i++)
        {
            var r = new Rect(x + i % perRow * (one + 10f), y + i / perRow * 62f, one, 52f);
            Box(r, chosen == i ? Blue : Dull, 14f);
            GuiKit.Text(r, names[i], 24, Color.white);
            if (!Click(r)) continue;
            chosen = chosen == i ? -1 : i;
            clicked = true;
        }
        return clicked;
    }
}
