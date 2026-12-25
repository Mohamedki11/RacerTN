using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

[Serializable]
public class MapLabel
{
    public string name;
    public string kind;
    public Vector2 position;     // game meters: x = east, y = north (game Z)
    public int importance;       // 0..100
    public int tier;             // 0 = region (always shown), 1 = landmark, 2 = detail, 3 = only when zoomed all the way in
}

/// <summary>
/// The full-screen map (press M). The picture is made once by RacerTN > Map Baker, so it costs nothing while you drive.
/// Zoom with the mouse wheel (or + and -), move by dragging or with WASD / arrows, C centres on the car.
/// Bigger places show when zoomed out, small ones when zoomed in. Nothing here uses a camera: it is one image
/// that is cropped and scaled.
/// Put this on the Systems object (or any object). The Map Baker fills it in.
/// </summary>
public class WorldMap : MonoBehaviour
{
    [Header("Filled in by RacerTN > Map Baker")]
    public Texture2D mapTexture;
    public Vector2 worldMin = new Vector2(4000f, 4000f);
    public Vector2 worldMax = new Vector2(6000f, 6000f);
    public MapLabel[] labels = new MapLabel[0];

    [Header("Your own labels (the baker never touches these)")]
    [Tooltip("Add region names by hand, e.g. a big area name. Use tier 0 for a region.")]
    public MapLabel[] extraLabels = new MapLabel[0];

    [Header("Controls")]
    [Tooltip("The key that opens and closes the map. Careful: if this component is already in the scene, the value in the INSPECTOR wins over the one written here.")]
    [SerializeField] Key openKey = Key.M;
    [SerializeField] float minViewMeters = 120f;
    [Tooltip("Click a place on the map to drive there (the route line follows the roads).")]
    [SerializeField] bool clickToSetWaypoint = true;

    /// <summary>True while the map is on the screen. CarInput and the mission runner read this.</summary>
    public static bool Active { get; private set; }

    bool open;
    Vector2 center;
    float viewH = 700f;
    CarController player;
    MissionPickup[] pickups;
    readonly List<MapLabel> all = new List<MapLabel>();
    Texture2D dot, arrow;
    GUIStyle style;

    // mouse handling (done in OnGUI so nothing is missed while the game is frozen)
    bool dragging;
    Vector2 dragLast, pressPos;
    float dragDistance;

    // what you picked
    bool hasPick;
    Vector3 pickWorld;
    string pickName = "";
    float toastUntil;
    string toast = "";

    public bool IsOpen { get { return open; } }

    // Unity's simple text writes Arabic backwards, so those names are shown in Latin letters
    void Awake()
    {
        foreach (var l in labels) if (l != null) l.name = LatinNames.Convert(l.name);
        foreach (var l in extraLabels) if (l != null) l.name = LatinNames.Convert(l.name);
    }

    void Start()
    {
        all.AddRange(labels);
        foreach (var l in extraLabels) if (l != null && !string.IsNullOrEmpty(l.name)) all.Add(l);
        all.Sort((a, b) => b.importance.CompareTo(a.importance));
        pickups = FindObjectsByType<MissionPickup>(FindObjectsInactive.Include, FindObjectsSortMode.None);

        dot = MakeTexture(32, (x, y) =>
        {
            float d = Vector2.Distance(new Vector2(x, y), new Vector2(15.5f, 15.5f));
            return Mathf.Clamp01(15f - d);
        });
        arrow = MakeTexture(32, (x, y) =>
        {
            float t = y / 31f;                                  // an arrow pointing up
            return Mathf.Abs(x - 15.5f) <= Mathf.Lerp(13f, 0f, t) ? 1f : 0f;
        });
    }

    static Texture2D MakeTexture(int n, Func<int, int, float> alpha)
    {
        var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
        var px = new Color[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++) px[y * n + x] = new Color(1f, 1f, 1f, alpha(x, y));
        t.SetPixels(px);
        t.Apply();
        return t;
    }

    // ---------------------------------------------------------------- open and close

    void Update()
    {
        var k = Keyboard.current;
        if (k == null) return;

        // One key, one press: it opens the map, and the same key closes it.
        if (k[openKey].wasPressedThisFrame)
        {
            if (open) Close();
            else if (!GameState.Paused) Open();                  // the pause menu or a result screen comes first
            return;                                              // never move or zoom on the frame that opened it
        }
        if (!open) return;
        if (k.backspaceKey.wasPressedThisFrame) { Close(); return; }   // Esc is left alone for the pause menu

        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
        Vector2 move = Vector2.zero;
        if (k.leftArrowKey.isPressed || k.aKey.isPressed) move.x -= 1f;
        if (k.rightArrowKey.isPressed || k.dKey.isPressed) move.x += 1f;
        if (k.upArrowKey.isPressed || k.wKey.isPressed) move.y += 1f;
        if (k.downArrowKey.isPressed || k.sKey.isPressed) move.y -= 1f;
        if (move != Vector2.zero) Pan(move * viewH * 0.9f * dt);

        if (k.equalsKey.wasPressedThisFrame || k.numpadPlusKey.wasPressedThisFrame) ZoomAt(0.7f, 0.5f, 0.5f);
        if (k.minusKey.wasPressedThisFrame || k.numpadMinusKey.wasPressedThisFrame) ZoomAt(1.4f, 0.5f, 0.5f);
        if (k.cKey.wasPressedThisFrame) CenterOnPlayer();
        if (k.deleteKey.wasPressedThisFrame) ClearPick();
    }

    void Open()
    {
        open = true;
        Active = true;
        dragging = false;
        viewH = Mathf.Min(900f, worldMax.y - worldMin.y);
        CenterOnPlayer();

        var rg = RouteGuide.Instance;                            // show a waypoint set earlier
        hasPick = rg != null && rg.HasWaypoint;                  // a route that was finished is gone from the map too
        if (hasPick) { pickWorld = rg.Waypoint; pickName = rg.WaypointName; }

        GameState.SetPaused(true);                               // freezes the game AND the sound
    }

    void Close()
    {
        open = false;
        Active = false;
        dragging = false;
        GameState.SetPaused(false);
    }

    void OnDisable()
    {
        if (open) Close();
    }

    void Pan(Vector2 delta)
    {
        center += delta;
        center.x = Mathf.Clamp(center.x, worldMin.x, worldMax.x);
        center.y = Mathf.Clamp(center.y, worldMin.y, worldMax.y);
    }

    void ZoomAt(float factor, float mx01, float my01)
    {
        float W = Screen.width, H = Screen.height;
        float vw = viewH * W / H;
        Vector2 under = new Vector2(center.x + (mx01 - 0.5f) * vw, center.y + (my01 - 0.5f) * viewH);
        viewH = Mathf.Clamp(viewH * factor, minViewMeters, worldMax.y - worldMin.y);
        vw = viewH * W / H;
        center = new Vector2(under.x - (mx01 - 0.5f) * vw, under.y - (my01 - 0.5f) * viewH);
        center.x = Mathf.Clamp(center.x, worldMin.x, worldMax.x);
        center.y = Mathf.Clamp(center.y, worldMin.y, worldMax.y);
    }

    void CenterOnPlayer()
    {
        if (player == null) player = PlayerCar.Find();
        if (player != null) center = new Vector2(player.transform.position.x, player.transform.position.z);
    }

    // ---------------------------------------------------------------- mouse (handled inside OnGUI)

    void HandleMouse()
    {
        Event e = Event.current;
        float W = Screen.width, H = Screen.height;
        float scale = H / viewH;

        switch (e.type)
        {
            case EventType.MouseDown:
                if (e.button == 1) { ClearPick(); e.Use(); break; }
                dragging = true;
                dragLast = e.mousePosition;
                pressPos = e.mousePosition;
                dragDistance = 0f;
                e.Use();
                break;

            case EventType.MouseDrag:
                if (!dragging) break;
                Vector2 d = e.mousePosition - dragLast;
                dragLast = e.mousePosition;
                dragDistance += d.magnitude;
                Pan(new Vector2(-d.x / scale, d.y / scale));     // screen y goes down, world z goes up
                e.Use();
                break;

            case EventType.MouseUp:
                if (dragging && dragDistance < 8f) Click(pressPos, W, H, scale);
                dragging = false;
                e.Use();
                break;

            case EventType.ScrollWheel:
                ZoomAt(e.delta.y > 0f ? 1.25f : 0.8f, e.mousePosition.x / W, 1f - e.mousePosition.y / H);
                e.Use();
                break;
        }
    }

    void Click(Vector2 mouse, float W, float H, float scale)
    {
        if (!clickToSetWaypoint) return;

        float vw = viewH * W / H;
        float ox = center.x - vw * 0.5f, oz = center.y - viewH * 0.5f;
        Vector2 world = new Vector2(ox + mouse.x / scale, oz + (H - mouse.y) / scale);

        // If a place or a mission is close to the click, take that instead of the bare ground
        string label = "";
        float best = 26f / scale;                                // 26 pixels, turned into meters
        foreach (var l in all)
        {
            if (l.tier > ZoomTier()) continue;
            float dist = Vector2.Distance(l.position, world);
            if (dist < best) { best = dist; world = l.position; label = l.name; }
        }
        if (pickups != null)
            foreach (var p in pickups)
            {
                if (p == null) continue;
                Vector2 pp = new Vector2(p.transform.position.x, p.transform.position.z);
                float dist = Vector2.Distance(pp, world);
                if (dist < best) { best = dist; world = pp; label = p.name.Replace('_', ' '); }
            }

        float y = 0f;
        foreach (var t in Terrain.activeTerrains)
        {
            Vector3 tp = t.transform.position, ts = t.terrainData.size;
            if (world.x >= tp.x && world.x <= tp.x + ts.x && world.y >= tp.z && world.y <= tp.z + ts.z)
            { y = t.SampleHeight(new Vector3(world.x, 0f, world.y)) + tp.y; break; }
        }

        hasPick = true;
        pickWorld = new Vector3(world.x, y, world.y);
        pickName = label;

        var rg = RouteGuide.Instance;
        if (rg != null)
        {
            rg.SetWaypoint(pickWorld, label);
            Say(string.IsNullOrEmpty(label) ? "Route set" : "Route set: " + label);
        }
        else Say("No RouteGuide in the scene, so no route line.");
    }

    void ClearPick()
    {
        hasPick = false;
        pickName = "";
        if (RouteGuide.Instance != null) RouteGuide.Instance.ClearWaypoint();
        Say("Route cleared");
    }

    void Say(string text)
    {
        toast = text;
        toastUntil = Time.unscaledTime + 2.5f;
    }

    // ---------------------------------------------------------------- drawing

    int ZoomTier()
    {
        if (viewH > 1100f) return 0;
        if (viewH > 600f) return 1;
        if (viewH > 300f) return 2;
        return 3;
    }

    void OnGUI()
    {
        if (!open) return;
        GUI.depth = -1000;

        // Eat every click and key so nothing behind the map reacts to them
        if (Event.current.type != EventType.Repaint) { HandleMouse(); return; }

        float W = Screen.width, H = Screen.height;
        float vw = viewH * W / H;
        float ox = center.x - vw * 0.5f, oz = center.y - viewH * 0.5f;      // world position of the bottom-left of the screen
        float scale = H / viewH;                                           // pixels per meter
        float ui = H / 1080f;

        if (style == null)
        {
            style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleLeft, fontStyle = FontStyle.Bold, wordWrap = false, clipping = TextClipping.Overflow };
        }

        // Background (sea blue) and the map picture
        GUI.color = new Color(0.03f, 0.11f, 0.19f);
        GUI.DrawTexture(new Rect(0, 0, W, H), Texture2D.whiteTexture);
        GUI.color = Color.white;

        float x0 = Mathf.Max(ox, worldMin.x), x1 = Mathf.Min(ox + vw, worldMax.x);
        float z0 = Mathf.Max(oz, worldMin.y), z1 = Mathf.Min(oz + viewH, worldMax.y);
        if (mapTexture != null && x1 > x0 && z1 > z0)
        {
            float ww = worldMax.x - worldMin.x, wh = worldMax.y - worldMin.y;
            Rect screen = new Rect((x0 - ox) * scale, H - (z1 - oz) * scale, (x1 - x0) * scale, (z1 - z0) * scale);
            Rect uv = new Rect((x0 - worldMin.x) / ww, (z0 - worldMin.y) / wh, (x1 - x0) / ww, (z1 - z0) / wh);
            GUI.DrawTextureWithTexCoords(screen, mapTexture, uv);
        }

        // Labels, biggest first. A label is skipped when it would cover one already drawn.
        int zoomTier = ZoomTier();
        var placed = new List<Rect>();
        foreach (var l in all)
        {
            if (l.tier > zoomTier) continue;
            Vector2 sp = ToScreen(l.position, ox, oz, scale, H);
            if (sp.x < -100 || sp.x > W + 100 || sp.y < -50 || sp.y > H + 50) continue;

            int size = Mathf.RoundToInt((l.tier == 0 ? 30 : l.tier == 1 ? 20 : l.tier == 2 ? 16 : 14) * ui);
            style.fontSize = size;
            string text = l.tier == 0 ? l.name.ToUpperInvariant() : l.name;
            Vector2 ts = style.CalcSize(new GUIContent(text));
            float dotR = l.tier == 0 ? 0f : 4f * ui;

            Rect r = l.tier == 0
                ? new Rect(sp.x - ts.x * 0.5f, sp.y - ts.y * 0.5f, ts.x, ts.y)
                : new Rect(sp.x + dotR + 3f * ui, sp.y - ts.y * 0.5f, ts.x, ts.y);
            Rect test = new Rect(r.x - 4, r.y - 2, r.width + 8, r.height + 4);
            bool hit = false;
            foreach (var p in placed) if (p.Overlaps(test)) { hit = true; break; }
            if (hit) continue;
            placed.Add(test);

            if (dotR > 0f) DrawDot(sp, dotR, KindColor(l.kind));
            DrawText(r, text, l.tier == 0 ? new Color(0.10f, 0.20f, 0.30f) : new Color(0.15f, 0.15f, 0.18f));
        }

        // Missions that are open
        var mm = MissionManager.Instance;
        if (mm != null && pickups != null && mm.State == MissionState.Idle)
        {
            foreach (var p in pickups)
            {
                if (p == null || !mm.IsUnlocked(p)) continue;
                Vector2 sp = ToScreen(new Vector2(p.transform.position.x, p.transform.position.z), ox, oz, scale, H);
                bool story = p.storyOrder > 0;
                Color c = story ? new Color(1f, 0.78f, 0.1f) : new Color(0.25f, 0.8f, 0.35f);
                DrawDot(sp, 11f * ui, Color.white);
                DrawDot(sp, 8.5f * ui, c);
                style.fontSize = Mathf.RoundToInt(15 * ui);
                string t = (story ? "[" + p.storyOrder + "] " : "") + p.name.Replace('_', ' ');
                Vector2 ts = style.CalcSize(new GUIContent(t));
                DrawText(new Rect(sp.x + 14f * ui, sp.y - ts.y * 0.5f, ts.x, ts.y), t, new Color(0.35f, 0.22f, 0f));
            }
        }

        // The current objective (pulsing ring)
        if (mm != null && mm.State == MissionState.Active && mm.Destination != null)
        {
            Vector2 sp = ToScreen(new Vector2(mm.Destination.position.x, mm.Destination.position.z), ox, oz, scale, H);
            float pulse = 1f + 0.25f * Mathf.Sin(Time.unscaledTime * 5f);
            DrawDot(sp, 15f * ui * pulse, new Color(1f, 0.85f, 0.1f, 0.5f));
            DrawDot(sp, 9f * ui, Color.white);
            DrawDot(sp, 6.5f * ui, new Color(0.95f, 0.3f, 0.1f));
        }

        // The place you picked (where the route line goes)
        if (hasPick)
        {
            Vector2 sp = ToScreen(new Vector2(pickWorld.x, pickWorld.z), ox, oz, scale, H);
            DrawDot(sp, 13f * ui, new Color(0.1f, 0.75f, 1f, 0.45f));
            DrawDot(sp, 8f * ui, Color.white);
            DrawDot(sp, 5.5f * ui, new Color(0.1f, 0.55f, 0.95f));
            string pt = pickName;
            var rgd = RouteGuide.Instance;
            if (rgd != null && rgd.WaypointDistance >= 0f)
                pt = (string.IsNullOrEmpty(pt) ? "" : pt + " - ") + RouteGuide.FormatDistance(rgd.WaypointDistance);
            if (!string.IsNullOrEmpty(pt))
            {
                style.fontSize = Mathf.RoundToInt(16 * ui);
                Vector2 ts = style.CalcSize(new GUIContent(pt));
                DrawText(new Rect(sp.x - ts.x * 0.5f, sp.y + 12f * ui, ts.x, ts.y), pt, new Color(0.05f, 0.30f, 0.55f));
            }
        }

        // The car
        if (player == null) player = PlayerCar.Find();
        if (player != null)
        {
            Vector2 sp = ToScreen(new Vector2(player.transform.position.x, player.transform.position.z), ox, oz, scale, H);
            float s = 20f * ui;
            Matrix4x4 saved = GUI.matrix;
            GUIUtility.RotateAroundPivot(player.transform.eulerAngles.y, sp);
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(sp.x - s * 0.6f, sp.y - s * 0.6f, s * 1.2f, s * 1.2f), arrow);
            GUI.color = new Color(0.9f, 0.15f, 0.15f);
            GUI.DrawTexture(new Rect(sp.x - s * 0.45f, sp.y - s * 0.45f, s * 0.9f, s * 0.9f), arrow);
            GUI.matrix = saved;
            GUI.color = Color.white;
        }

        // Title and help
        style.fontSize = Mathf.RoundToInt(26 * ui);
        DrawText(new Rect(24 * ui, 16 * ui, 400, 40 * ui), "MAP", new Color(0.1f, 0.2f, 0.3f));
        style.fontSize = Mathf.RoundToInt(15 * ui);
        DrawText(new Rect(24 * ui, H - 34 * ui, 1200, 26 * ui),
                 "Drag or WASD: move     Wheel or + -: zoom     Left click: drive there     Right click: clear     C: find the car     "
                 + openKey + ": close", new Color(0.1f, 0.2f, 0.3f));

        if (Time.unscaledTime < toastUntil && !string.IsNullOrEmpty(toast))
        {
            style.fontSize = Mathf.RoundToInt(20 * ui);
            Vector2 ts = style.CalcSize(new GUIContent(toast));
            DrawText(new Rect((W - ts.x) * 0.5f, 22f * ui, ts.x, ts.y), toast, new Color(0.05f, 0.30f, 0.55f));
        }
    }

    static Vector2 ToScreen(Vector2 world, float ox, float oz, float scale, float H)
    {
        return new Vector2((world.x - ox) * scale, H - (world.y - oz) * scale);
    }

    void DrawDot(Vector2 p, float r, Color c)
    {
        GUI.color = c;
        GUI.DrawTexture(new Rect(p.x - r, p.y - r, r * 2f, r * 2f), dot);
        GUI.color = Color.white;
    }

    // White text with a dark halo, so it reads on any ground colour (the same look as most racing-game maps)
    void DrawText(Rect r, string text, Color color)
    {
        style.normal.textColor = new Color(0f, 0f, 0f, 0.85f);
        for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
                if (dx != 0 || dy != 0) GUI.Label(new Rect(r.x + dx * 1.5f, r.y + dy * 1.5f, r.width, r.height), text, style);
        style.normal.textColor = Color.Lerp(color, Color.white, 0.92f);
        GUI.Label(r, text, style);
    }

    static Color KindColor(string kind)
    {
        switch (kind)
        {
            case "cafe": case "restaurant": case "fast_food": return new Color(0.70f, 0.42f, 0.22f);
            case "hotel": return new Color(0.55f, 0.40f, 0.75f);
            case "viewpoint": case "attraction": case "historic": case "museum": return new Color(0.90f, 0.62f, 0.10f);
            case "marina": case "pier": case "breakwater": case "lighthouse": return new Color(0.20f, 0.50f, 0.80f);
            case "park": case "forest": case "beach": case "cemetery": return new Color(0.30f, 0.65f, 0.35f);
            case "police": return new Color(0.25f, 0.35f, 0.75f);
        }
        return new Color(0.45f, 0.48f, 0.52f);
    }
}

/// <summary>Turns an Arabic place name into Latin letters: known words are translated, the others are spelled out.</summary>
public static class LatinNames
{
    static readonly Dictionary<string, string> Words = new Dictionary<string, string>
    {
        { "مرسى", "Marina" }, { "ميناء", "Port" }, { "سيدي", "Sidi" }, { "بوسعيد", "Bou Said" }, { "بو", "Bou" }, { "سعيد", "Said" },
        { "أبو", "Abou" }, { "ابو", "Abou" }, { "قرطاج", "Carthage" }, { "أميلكار", "Amilcar" }, { "اميلكار", "Amilcar" }, { "تونس", "Tunis" }, { "المرسى", "La Marsa" },
        { "جامع", "Mosque" }, { "الجامع", "Mosque" }, { "مسجد", "Mosque" }, { "المسجد", "Mosque" }, { "زاوية", "Zaouia" }, { "مقبرة", "Cemetery" }, { "المقبرة", "Cemetery" },
        { "مقهى", "Cafe" }, { "قهوة", "Cafe" }, { "مطعم", "Restaurant" }, { "نزل", "Hotel" }, { "فندق", "Hotel" }, { "متحف", "Museum" }, { "قصر", "Palace" },
        { "مدرسة", "School" }, { "المدرسة", "School" }, { "معهد", "High School" }, { "جامعة", "University" }, { "كلية", "Faculty" }, { "روضة", "Kindergarten" }, { "مكتبة", "Library" },
        { "مستشفى", "Hospital" }, { "مصحة", "Clinic" }, { "صيدلية", "Pharmacy" }, { "بلدية", "Town Hall" }, { "بريد", "Post Office" }, { "البريد", "Post Office" },
        { "محطة", "Station" }, { "حديقة", "Garden" }, { "منتزه", "Park" }, { "شاطئ", "Beach" }, { "ساحة", "Square" }, { "سوق", "Market" }, { "مغازة", "Shop" }, { "بنك", "Bank" },
        { "ملعب", "Stadium" }, { "نادي", "Club" }, { "دار", "Dar" }, { "مركز", "Center" }, { "شارع", "Street" }, { "نهج", "Street" }, { "الشرطة", "Police" }, { "شرطة", "Police" },
        { "الحرس", "Guard" }, { "الوطني", "National" }, { "الوطنية", "National" }, { "سفارة", "Embassy" }, { "الثقافة", "Culture" },
    };

    static readonly Dictionary<char, string> Letters = new Dictionary<char, string>
    {
        { 'ا', "a" }, { 'أ', "a" }, { 'إ', "i" }, { 'آ', "a" }, { 'ب', "b" }, { 'ت', "t" }, { 'ث', "th" }, { 'ج', "j" }, { 'ح', "h" }, { 'خ', "kh" }, { 'د', "d" }, { 'ذ', "dh" },
        { 'ر', "r" }, { 'ز', "z" }, { 'س', "s" }, { 'ش', "ch" }, { 'ص', "s" }, { 'ض', "dh" }, { 'ط', "t" }, { 'ظ', "dh" }, { 'ع', "a" }, { 'غ', "gh" }, { 'ف', "f" }, { 'ق', "k" },
        { 'ڨ', "g" }, { 'ك', "k" }, { 'ل', "l" }, { 'م', "m" }, { 'ن', "n" }, { 'ه', "h" }, { 'ة', "a" }, { 'و', "ou" }, { 'ؤ', "ou" }, { 'ي', "i" }, { 'ى', "a" }, { 'ئ', "i" }, { 'پ', "p" }, { 'ڤ', "v" },
    };

    static bool IsArabic(char c) { return c >= 0x0600 && c <= 0x06FF; }

    public static string Convert(string name)
    {
        if (string.IsNullOrEmpty(name)) return name;
        bool any = false;
        foreach (char c in name) if (IsArabic(c)) { any = true; break; }
        if (!any) return name;

        var result = new List<string>();
        foreach (string raw in name.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string w = "";
            foreach (char c in raw) if (c < 0x064B || c > 0x0652) w += c;                 // without the small vowel signs
            string known;
            if (Words.TryGetValue(w, out known)) { result.Add(known); continue; }

            bool the = w.Length > 3 && w.StartsWith("ال", StringComparison.Ordinal);
            if (the) w = w.Substring(2);
            if (Words.TryGetValue(w, out known)) { result.Add(known); continue; }
            string latin = "";
            foreach (char c in w)
            {
                string l;
                if (Letters.TryGetValue(c, out l)) latin += l;
                else if (!IsArabic(c)) latin += c;
            }
            if (latin.Length == 0) continue;
            latin = char.ToUpperInvariant(latin[0]) + latin.Substring(1);
            result.Add(the ? "El " + latin : latin);
        }
        return string.Join(" ", result.ToArray());
    }
}
