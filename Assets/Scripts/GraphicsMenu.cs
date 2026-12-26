using UnityEngine;

/// <summary>
/// The Graphics page: Low, Medium, High, Super High, and Custom where the player moves everything.
/// The main menu (Settings) and the pause menu both draw this same page. Nothing to add to a scene.
/// The numbers of the levels are in ViewSettings.cs (Fill). The choice is remembered on the player's PC.
/// </summary>
public static class GraphicsMenu
{
    public const float Width = 860f;

    static readonly Color Gold = new Color(1f, 0.85f, 0.3f);
    static readonly Color Grey = new Color(0.8f, 0.8f, 0.8f);

    static readonly ViewSettings.Preset[] Order =
    {
        ViewSettings.Preset.Low, ViewSettings.Preset.Medium, ViewSettings.Preset.High, ViewSettings.Preset.SuperHigh, ViewSettings.Preset.MyOwn,
    };
    static readonly string[] Names = { "Low", "Medium", "High", "Super High", "Custom" };
    static readonly float[] Wide = { 130f, 165f, 130f, 225f, 170f };
    static readonly string[] About =
    {
        "Smooth on weak computers. Still the same trees, sea and sky.",
        "The best mix for a laptop.",
        "Full sharpness, far trees, grass and shadows. Needs a good graphics card.",
        "Everything as far and as sharp as it goes. For a strong gaming PC.",
        "Your own numbers. Move anything you like.",
    };

    // The rows, in the order of ViewSettings.Numbers
    class Row
    {
        public int number; public string label; public float min, max, step; public string unit;
        public Row(int number, string label, float min, float max, float step, string unit)
        { this.number = number; this.label = label; this.min = min; this.max = max; this.step = step; this.unit = unit; }
    }

    static readonly Row[] Rows =
    {
        new Row(8,  "Sharpness",          0.5f,   2f,     0.05f, "%"),
        new Row(0,  "Full 3D trees up to", 10f,   300f,   5f,    "m"),
        new Row(1,  "Trees visible up to", 80f,   2000f,  20f,   "m"),
        new Row(2,  "Grass distance",      0f,    250f,   5f,    "m"),
        new Row(3,  "Grass amount",        0f,    1f,     0.05f, "%"),
        new Row(4,  "Shadow distance",     10f,   300f,   5f,    "m"),
        new Row(9,  "Shadow sharpness",    1f,    3f,     1f,    "of 3"),
        new Row(5,  "Shadow smoothness",   2f,    4f,     1f,    "of 4"),
        new Row(6,  "Ground detail",       50f,   2000f,  25f,   "m"),
        new Row(7,  "Hill detail",         1f,    30f,    1f,    "hill"),
        new Row(10, "World distance",      1000f, 12000f, 250f,  "m"),
    };

    /// <summary>Call between GuiKit.Begin and GuiKit.End. x = left side of the page. Returns true when Back is pressed.</summary>
    public static bool Draw(Vector2 screen, float x)
    {
        var v = ViewSettings.Current;
        if (v == null) return true;

        GuiKit.Text(new Rect(x, 40f, Width, 80f), "GRAPHICS", 60, Gold);

        // the five levels
        int now = System.Array.IndexOf(Order, v.preset);
        float bx = x;
        for (int i = 0; i < Order.Length; i++)
        {
            Color old = GUI.backgroundColor;
            if (i == now) GUI.backgroundColor = Gold;
            if (GuiKit.Button(new Rect(bx, 140f, Wide[i], 64f), Names[i]) && i != now) ViewSettings.Choose(Order[i]);
            GUI.backgroundColor = old;
            bx += Wide[i] + 10f;
        }
        now = System.Array.IndexOf(Order, v.preset);
        GuiKit.Text(new Rect(x, 212f, Width, 40f), About[Mathf.Max(0, now)], 24, Grey);

        // the numbers: fixed for a level, free in Custom
        bool custom = v.preset == ViewSettings.Preset.MyOwn;
        var n = v.Numbers;
        bool moved = false;
        float y = 268f;
        foreach (var r in Rows)
        {
            GuiKit.Text(new Rect(x, y, 330f, 46f), r.label, 28, custom ? Color.white : Grey, TextAnchor.MiddleLeft);
            bool on = GUI.enabled;
            GUI.enabled = custom;
            float value = n[r.number];
            // Hill detail is "how simple" inside Unity. Here right is always better, like the other rows.
            float shown = r.unit == "hill" ? r.max + r.min - value : value;
            float to = GUI.HorizontalSlider(new Rect(x + 340f, y + 16f, 370f, 20f), shown, r.min, r.max);
            GUI.enabled = on;
            if (custom && !Mathf.Approximately(to, shown))
            {
                to = Mathf.Clamp(Mathf.Round(to / r.step) * r.step, r.min, r.max);
                shown = to;
                n[r.number] = r.unit == "hill" ? r.max + r.min - to : to;
                moved = true;
            }
            GuiKit.Text(new Rect(x + 725f, y, 135f, 46f), Shown(r, shown), 26, custom ? Gold : Grey, TextAnchor.MiddleLeft);
            y += 50f;
        }
        if (moved)
        {
            v.Numbers = n;                       // the game takes it within half a second
            ViewSettings.SaveCustom(n);
        }

        if (!custom)
        {
            if (GuiKit.Button(new Rect(x, 840f, Width, 56f), "Copy these numbers to Custom and change them"))
            {
                ViewSettings.SaveCustom(n);
                ViewSettings.Choose(ViewSettings.Preset.MyOwn);
            }
        }

        if (GuiKit.Button(new Rect(x, 930f, 270f, 70f), "Show fps: " + (v.showFps ? "ON" : "OFF"))) ViewSettings.ShowFps(!v.showFps);
        if (GuiKit.Button(new Rect(x + 285f, 930f, 300f, 70f), "Speed blur: " + (SpeedFeel.BlurOn ? "ON" : "OFF"))) SpeedFeel.BlurOn = !SpeedFeel.BlurOn;
        return GuiKit.Button(new Rect(x + 600f, 930f, 260f, 70f), "Back (Esc)");
    }

    static string Shown(Row r, float v)
    {
        switch (r.unit)
        {
            case "%": return Mathf.RoundToInt(v * 100f) + "%";
            case "m": return Mathf.RoundToInt(v) + " m";
            case "hill": return Mathf.RoundToInt(v) + " of 30";
            default: return Mathf.RoundToInt(v) + " " + r.unit;
        }
    }
}
