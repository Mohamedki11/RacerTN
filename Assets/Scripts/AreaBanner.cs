using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Shows a name at the top of the screen and fades it out:
///   - big:   the region you drive into (SIDI BOU SAÏD, AMILCAR...) and also once when the game starts
///   - medium: a landmark you drive up to (a viewpoint, a marina, a park...)
///   - small: the name of the road you turn onto
/// Put it on the Systems object. Drag osm_world.json into "Osm Json" (only needed for road names).
/// Region and landmark names come from the WorldMap labels, so bake the map first.
/// </summary>
public class AreaBanner : MonoBehaviour
{
    [Tooltip("Drag Assets/Game/RawData/SidiBouSaid/osm_world.json here to get road names. Empty = no road names.")]
    [SerializeField] TextAsset osmJson;
    [SerializeField] bool showRegions = true;
    [SerializeField] bool showLandmarks = true;
    [SerializeField] bool showRoads = true;

    [Header("Timing (seconds)")]
    [SerializeField] float fadeIn = 0.5f;
    [SerializeField] float hold = 2.6f;
    [SerializeField] float fadeOut = 1.2f;

    [Header("Distances (metres)")]
    [SerializeField] float landmarkRadius = 60f;
    [SerializeField] float roadSnap = 9f;
    [Tooltip("The same road name is not shown again for this many seconds.")]
    [SerializeField] float roadRepeatSeconds = 90f;

    class NamedRoad { public string name; public Vector2[] pts; }

    readonly List<NamedRoad> roads = new List<NamedRoad>();
    MapLabel[] regions = new MapLabel[0];
    MapLabel[] landmarks = new MapLabel[0];
    readonly HashSet<MapLabel> landmarkShown = new HashSet<MapLabel>();
    readonly Dictionary<string, float> roadShownAt = new Dictionary<string, float>();

    Transform player;
    MapLabel currentRegion;
    string pendingRoad = "", currentRoad = "";
    float pendingRoadSince, nextCheck, lastBigBanner = -99f;

    // what is on screen now
    string text = "";
    int size;          // 0 = big, 1 = medium, 2 = small
    float shownAt = -99f;
    GUIStyle style;

    void Start()
    {
        var car = PlayerCar.Find();
        if (car != null) player = car.transform;

        var map = FindFirstObjectByType<WorldMap>();
        if (map != null)
        {
            var reg = new List<MapLabel>();
            var lm = new List<MapLabel>();
            var all = new List<MapLabel>(map.labels);
            if (map.extraLabels != null) all.AddRange(map.extraLabels);
            foreach (var l in all)
            {
                if (l == null || string.IsNullOrEmpty(l.name)) continue;
                if (l.tier == 0) reg.Add(l);
                else if (l.tier == 1) lm.Add(l);
            }
            regions = reg.ToArray();
            landmarks = lm.ToArray();
        }
        else Debug.LogWarning("AreaBanner: no WorldMap in the scene, so no region or landmark names. Bake the map first.");

        if (osmJson != null)
        {
            var data = JsonUtility.FromJson<OsmWorldData>(osmJson.text);
            if (data != null && data.roads != null)
                foreach (var r in data.roads)
                {
                    if (string.IsNullOrWhiteSpace(r.name) || r.points == null || r.points.Length < 2 || r.tunnel) continue;
                    if (!IsMostlyLatin(r.name)) continue;                    // the default font cannot draw Arabic
                    roads.Add(new NamedRoad { name = r.name.Trim(), pts = r.points });
                }
        }
        nextCheck = Time.time + 1.5f;       // first region name shortly after the game starts
    }

    static bool IsMostlyLatin(string s)
    {
        int letters = 0, latin = 0;
        foreach (char c in s) { if (!char.IsLetter(c)) continue; letters++; if (c < 0x250) latin++; }
        return letters > 0 && latin * 2 >= letters;
    }

    void Update()
    {
        if (player == null || GameState.Paused || Time.time < nextCheck) return;
        nextCheck = Time.time + 0.35f;
        Vector2 p = new Vector2(player.position.x, player.position.z);

        if (showRegions) CheckRegion(p);
        if (showLandmarks) CheckLandmarks(p);
        if (showRoads) CheckRoad(p);
    }

    // ---------------------------------------------------------------- regions

    void CheckRegion(Vector2 p)
    {
        if (regions.Length == 0) return;
        MapLabel best = null;
        float bestD = float.MaxValue, curD = float.MaxValue;
        foreach (var r in regions)
        {
            float d = Vector2.Distance(r.position, p);
            if (d < bestD) { bestD = d; best = r; }
            if (r == currentRegion) curD = d;
        }
        // Hysteresis: only change when the new region is clearly closer, so the border does not flicker
        if (best != currentRegion && (currentRegion == null || bestD < curD * 0.8f))
        {
            currentRegion = best;
            Show(best.name.ToUpperInvariant(), 0);
        }
    }

    // ---------------------------------------------------------------- landmarks

    void CheckLandmarks(Vector2 p)
    {
        foreach (var l in landmarks)
        {
            float d = Vector2.Distance(l.position, p);
            if (d > 250f) { landmarkShown.Remove(l); continue; }          // can be shown again after you leave
            if (d <= landmarkRadius && !landmarkShown.Contains(l) && Time.time - lastBigBanner > 4f)
            {
                landmarkShown.Add(l);
                Show(l.name, 1);
                return;
            }
        }
    }

    // ---------------------------------------------------------------- roads

    void CheckRoad(Vector2 p)
    {
        if (roads.Count == 0) return;
        string best = "";
        float bestD = roadSnap;
        foreach (var r in roads)
        {
            var pts = r.pts;
            for (int i = 0; i + 1 < pts.Length; i++)
            {
                float d = DistToSegment(p, pts[i], pts[i + 1]);
                if (d < bestD) { bestD = d; best = r.name; }
            }
        }

        if (best != pendingRoad) { pendingRoad = best; pendingRoadSince = Time.time; return; }
        if (best.Length == 0 || best == currentRoad || Time.time - pendingRoadSince < 0.8f) return;   // must stay on it a moment
        currentRoad = best;

        float last;
        if (roadShownAt.TryGetValue(best, out last) && Time.time - last < roadRepeatSeconds) return;
        if (Time.time - lastBigBanner < 4f) return;                        // regions and landmarks come first
        roadShownAt[best] = Time.time;
        Show(best, 2);
    }

    static float DistToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float len2 = ab.sqrMagnitude;
        float t = len2 < 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(p - a, ab) / len2);
        return Vector2.Distance(p, a + ab * t);
    }

    // ---------------------------------------------------------------- drawing

    void Show(string newText, int newSize)
    {
        text = newText;
        size = newSize;
        shownAt = Time.time;
        if (newSize <= 1) lastBigBanner = Time.time;
    }

    void OnGUI()
    {
        if (string.IsNullOrEmpty(text) || GameState.Paused || WorldMap.Active) return;
        float age = Time.time - shownAt;
        float total = fadeIn + hold + fadeOut;
        if (age > total) return;

        float a = age < fadeIn ? age / fadeIn : age > fadeIn + hold ? 1f - (age - fadeIn - hold) / fadeOut : 1f;
        a = a * a * (3f - 2f * a);

        float ui = Screen.height / 1080f;
        if (style == null) style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, wordWrap = false };
        style.fontSize = Mathf.RoundToInt((size == 0 ? 54 : size == 1 ? 34 : 24) * ui);

        float y = (size == 2 ? 300f : 245f) * ui + (1f - a) * -10f * ui;      // below the mission title and timer          // drifts down a little while it fades in
        Vector2 ts = style.CalcSize(new GUIContent(text));
        Rect r = new Rect((Screen.width - ts.x) * 0.5f, y, ts.x, ts.y);

        style.normal.textColor = new Color(0f, 0f, 0f, 0.8f * a);
        for (int dx = -2; dx <= 2; dx += 2)
            for (int dy = -2; dy <= 2; dy += 2)
                if (dx != 0 || dy != 0) GUI.Label(new Rect(r.x + dx * ui, r.y + dy * ui, r.width, r.height), text, style);
        style.normal.textColor = new Color(1f, 1f, 1f, a);
        GUI.Label(r, text, style);

        if (size == 0)                                  // thin line under the region name
        {
            GUI.color = new Color(1f, 1f, 1f, 0.8f * a);
            float w = ts.x * 0.5f;
            GUI.DrawTexture(new Rect((Screen.width - w) * 0.5f, r.yMax + 2f * ui, w, 2f * ui), Texture2D.whiteTexture);
            GUI.color = Color.white;
        }
    }
}
