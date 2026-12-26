using UnityEngine;

/// <summary>
/// A round speedometer at the bottom right: a ring of small bars that light up with the speed,
/// the speed in the middle, and the story speed limit marked in orange.
/// It only shows the player's car (not the police). Put it on the Systems object.
/// </summary>
public class Speedometer : MonoBehaviour
{
    [SerializeField] float radius = 118f;              // in 1920x1080 screen units
    [SerializeField] float margin = 36f;
    [SerializeField] float dialMaxKmh = 0f;            // 0 = the car's top speed
    [SerializeField] int segments = 46;

    static readonly Color Lit = new Color(1f, 1f, 1f, 0.95f);
    static readonly Color Hot = new Color(1f, 0.42f, 0.25f, 1f);
    static readonly Color Dim = new Color(1f, 1f, 1f, 0.14f);
    static readonly Color Limit = new Color(1f, 0.72f, 0.25f, 1f);

    CarController car;
    Texture2D disc;
    GUIStyle big, small;
    float shown;                                      // smoothed speed, so the needle does not flicker

    void Start()
    {
        disc = new Texture2D(256, 256, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var px = new Color[256 * 256];
        for (int y = 0; y < 256; y++)
            for (int x = 0; x < 256; x++)
            {
                float d = Vector2.Distance(new Vector2(x, y), new Vector2(127.5f, 127.5f)) / 127.5f;
                float a = Mathf.Clamp01((1f - d) * 40f);                  // soft edge
                a *= Mathf.Lerp(0.85f, 0.6f, d);                           // a little darker in the middle
                px[y * 256 + x] = new Color(1f, 1f, 1f, a);
            }
        disc.SetPixels(px);
        disc.Apply();
    }

    void Update()
    {
        if (car == null) car = PlayerCar.Find();
        if (car != null) shown = Mathf.Lerp(shown, car.SpeedKmh, 1f - Mathf.Exp(-10f * Time.unscaledDeltaTime));
    }

    void OnGUI()
    {
        if (car == null || Cutscene.Active || WorldMap.Active || GameState.Paused || MissionHUD.Shown <= 0f) return;
        GUI.depth = 1;
        Vector2 screen = GuiKit.Begin();
        GUI.matrix = GUI.matrix * Matrix4x4.Translate(new Vector3(0f, MissionHUD.Slide(420f), 0f));     // slides in after the opening

        if (big == null)
        {
            big = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, fontSize = 60 };
            small = new GUIStyle(big) { fontSize = 18, fontStyle = FontStyle.Normal };
        }

        Vector2 c = new Vector2(screen.x - margin - radius, screen.y - margin - radius);
        float maxKmh = dialMaxKmh > 0f ? dialMaxKmh : Mathf.Max(60f, car.TopSpeedKmh);
        float frac = Mathf.Clamp01(shown / maxKmh);

        // Dark disc behind
        Color old = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, 0.55f);
        GUI.DrawTexture(new Rect(c.x - radius, c.y - radius, radius * 2f, radius * 2f), disc);

        // The ring of bars, from bottom-left (-135 degrees) to bottom-right (+135)
        float limitFrac = car.SpeedLimitKmh > 0f ? Mathf.Clamp01(car.SpeedLimitKmh / maxKmh) : -1f;
        int limitSeg = limitFrac >= 0f ? Mathf.RoundToInt(limitFrac * (segments - 1)) : -1;
        Matrix4x4 saved = GUI.matrix;
        for (int i = 0; i < segments; i++)
        {
            float t = i / (float)(segments - 1);
            float angle = -135f + 270f * t;
            bool on = frac >= t && shown > 0.5f;
            bool isLimit = i == limitSeg;
            float len = isLimit ? 24f : (i % 5 == 0 ? 18f : 13f);
            float wid = isLimit ? 6f : 4f;
            GUI.color = isLimit ? Limit : on ? Color.Lerp(Lit, Hot, Mathf.Pow(t, 2.2f)) : Dim;
            // rotate around the centre in screen units (RotateAroundPivot gets this wrong when the GUI is scaled)
            GUI.matrix = saved * Matrix4x4.TRS(new Vector3(c.x, c.y, 0f), Quaternion.Euler(0f, 0f, angle), Vector3.one)
                               * Matrix4x4.TRS(new Vector3(-c.x, -c.y, 0f), Quaternion.identity, Vector3.one);
            GUI.DrawTexture(new Rect(c.x - wid / 2f, c.y - radius + 10f, wid, len), Texture2D.whiteTexture);
        }
        GUI.matrix = saved;

        // Speed in the middle
        bool over = car.SpeedLimitKmh > 0f && shown > car.SpeedLimitKmh + 2f;
        GUI.color = Color.white;
        big.normal.textColor = new Color(0f, 0f, 0f, 0.6f);
        string kmh = Mathf.RoundToInt(shown).ToString();
        GUI.Label(new Rect(c.x - 80 + 2, c.y - 40 + 2, 160, 70), kmh, big);
        big.normal.textColor = over ? Limit : Color.white;
        GUI.Label(new Rect(c.x - 80, c.y - 40, 160, 70), kmh, big);

        small.normal.textColor = new Color(0.8f, 0.8f, 0.8f);
        GUI.Label(new Rect(c.x - 60, c.y + 22, 120, 26), "km/h", small);
        if (car.SpeedLimitKmh > 0f)
        {
            small.normal.textColor = Limit;
            GUI.Label(new Rect(c.x - 60, c.y + 48, 120, 26), "max " + Mathf.RoundToInt(car.SpeedLimitKmh), small);
        }

        GUI.color = old;
        GuiKit.End();
    }
}
