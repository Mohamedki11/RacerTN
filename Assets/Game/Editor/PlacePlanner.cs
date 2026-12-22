using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// RacerTN > Place Planner
/// Pick as many places as you want on the map (no flying around), see the distance and the driving time
/// between them, and use them later for your missions.
///
///   Click the map        = add a point (it becomes an object under "Planned Points" in the Hierarchy)
///   Drag the map         = move the map, Scroll = zoom
///   Right-click a point  = delete it   (on a trackpad: two-finger tap, or Ctrl + click)
///   List on the left     = rename, reorder (^ v), delete (X), View in the Scene
///   "Put selected here"  = select e.g. a MissionStop in the Hierarchy first, then press it: the object moves there
///
/// The points are normal objects in the scene, so they are saved when you save the scene.
/// Distance by road is exact while the game is playing; before that it is an estimate (straight line x factor).
/// Needs the WorldMap (with its baked map picture) in the open scene.
/// </summary>
public class PlacePlannerWindow : EditorWindow
{
    const string RootName = "Planned Points";

    [MenuItem("RacerTN/Place Planner")]
    static void Open()
    {
        var w = GetWindow<PlacePlannerWindow>("Place Planner");
        w.minSize = new Vector2(980f, 560f);
    }

    [SerializeField] float speedKmh = 100f;
    [SerializeField] float roadFactor = 1.3f;
    [SerializeField] bool snapToPlaces = true;
    [SerializeField] bool faceNext = true;

    WorldMap wm;
    bool inited;
    Vector2 center;
    float viewH = 900f;
    Vector2 listScroll;
    int fromIdx = 0, toIdx = 1;
    int hot = -1;
    float dragDist;
    Vector2 mouseLocal;
    bool mouseInMap;

    GameObject rootCache;
    MissionStop[] stops;
    Texture2D dot;
    GUIStyle txt, txtCenter, small;
    readonly List<MapLabel> labels = new List<MapLabel>();
    readonly Dictionary<string, float> roadCache = new Dictionary<string, float>();
    readonly List<Vector2> tmpPath = new List<Vector2>();

    // ------------------------------------------------------------------ setup

    void OnEnable()
    {
        wantsMouseMove = true;
        EditorApplication.playModeStateChanged += OnPlayMode;
    }

    void OnDisable() { EditorApplication.playModeStateChanged -= OnPlayMode; }

    void OnPlayMode(PlayModeStateChange s)
    {
        roadCache.Clear();
        wm = null; inited = false; rootCache = null; stops = null;
        Repaint();
    }

    void OnHierarchyChange() { stops = null; Repaint(); }

    void EnsureMap()
    {
        if (wm == null)
        {
            wm = Object.FindFirstObjectByType<WorldMap>();
            inited = false;
        }
        if (wm != null && !inited)
        {
            inited = true;
            center = (wm.worldMin + wm.worldMax) * 0.5f;
            viewH = Mathf.Min(900f, wm.worldMax.y - wm.worldMin.y);
            labels.Clear();
            if (wm.labels != null) labels.AddRange(wm.labels);
            if (wm.extraLabels != null) labels.AddRange(wm.extraLabels);
        }
    }

    void EnsureStyles()
    {
        if (txt == null)
        {
            txt = new GUIStyle(EditorStyles.boldLabel) { fontSize = 11, alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Overflow, wordWrap = false };
            txt.normal.textColor = Color.white;
            txtCenter = new GUIStyle(txt) { alignment = TextAnchor.MiddleCenter };
            small = new GUIStyle(EditorStyles.miniLabel) { wordWrap = true };
        }
        if (dot == null)
        {
            const int n = 32;
            dot = new Texture2D(n, n, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear };
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(n * 0.5f, n * 0.5f));
                    float a = Mathf.Clamp01((n * 0.5f - 1f - d) + 0.5f);
                    dot.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            dot.Apply();
        }
    }

    // ------------------------------------------------------------------ points in the scene

    GameObject GetRoot(bool create)
    {
        if (rootCache == null) rootCache = GameObject.Find(RootName);
        if (rootCache == null && create)
        {
            rootCache = new GameObject(RootName);
            Undo.RegisterCreatedObjectUndo(rootCache, "Create planner root");
        }
        return rootCache;
    }

    List<PlannerPoint> GetPoints()
    {
        var list = new List<PlannerPoint>();
        var root = GetRoot(false);
        if (root == null) return list;
        foreach (Transform c in root.transform)
        {
            var p = c.GetComponent<PlannerPoint>();
            if (p != null) list.Add(p);
        }
        return list;
    }

    static float Ground(Vector2 world)
    {
        float y = 0f;
        foreach (var t in Terrain.activeTerrains)
        {
            Vector3 tp = t.transform.position, ts = t.terrainData.size;
            if (world.x >= tp.x && world.x <= tp.x + ts.x && world.y >= tp.z && world.y <= tp.z + ts.z)
            { y = t.SampleHeight(new Vector3(world.x, 0f, world.y)) + tp.y; break; }
        }
        // a road or a floor a bit above the terrain: look down from 3 m above the terrain
        var hits = Physics.RaycastAll(new Vector3(world.x, y + 3f, world.y), Vector3.down, 15f, ~0, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        foreach (var h in hits)
        {
            if (h.rigidbody != null) continue;
            if (h.distance < best) { best = h.distance; y = h.point.y; }
        }
        return y;
    }

    void Defer(System.Action a)
    {
        EditorApplication.delayCall += () => { a(); Repaint(); };
    }

    void AddPoint(Vector2 world, string placeName)
    {
        var root = GetRoot(true);
        var go = new GameObject();
        go.AddComponent<PlannerPoint>();
        go.transform.SetParent(root.transform, false);
        go.transform.position = new Vector3(world.x, Ground(world), world.y);
        go.name = "P" + root.transform.childCount + (string.IsNullOrEmpty(placeName) ? "" : " " + placeName);
        Undo.RegisterCreatedObjectUndo(go, "Add planner point");
        hot = root.transform.childCount - 1;
    }

    void RemovePoint(PlannerPoint p)
    {
        if (p == null) return;
        Undo.DestroyObjectImmediate(p.gameObject);
        hot = -1;
    }

    void ReorderPoint(PlannerPoint p, int dir)
    {
        if (p == null || p.transform.parent == null) return;
        int idx = p.transform.GetSiblingIndex() + dir;
        if (idx < 0 || idx >= p.transform.parent.childCount) return;
        Undo.RegisterFullObjectHierarchyUndo(p.transform.parent.gameObject, "Reorder point");
        p.transform.SetSiblingIndex(idx);
        hot = idx;
    }

    void PutSelectedHere(PlannerPoint p, PlannerPoint next)
    {
        var go = Selection.activeGameObject;
        if (go == null || !go.scene.IsValid() || go.GetComponent<PlannerPoint>() != null || go.name == RootName)
        {
            EditorUtility.DisplayDialog("Place Planner", "First select the object to move in the Hierarchy (for example a MissionStop or a Start Point), then press this button.", "OK");
            return;
        }
        Undo.RecordObject(go.transform, "Move to planner point");
        go.transform.position = p.transform.position;
        if (faceNext && next != null)
        {
            Vector3 d = next.transform.position - p.transform.position; d.y = 0f;
            if (d.sqrMagnitude > 0.01f) go.transform.rotation = Quaternion.Euler(0f, Quaternion.LookRotation(d).eulerAngles.y, 0f);
        }
        EditorUtility.SetDirty(go);
        Debug.Log(go.name + " moved to " + p.name + " (" + p.transform.position.x.ToString("F1") + ", " + p.transform.position.y.ToString("F1") + ", " + p.transform.position.z.ToString("F1") + ").");
    }

    // ------------------------------------------------------------------ distances

    static float Flat(Vector3 a, Vector3 b) { a.y = 0f; b.y = 0f; return (a - b).magnitude; }

    float RoadMeters(Vector3 a, Vector3 b)        // -1 = not known (not playing, or no road found)
    {
        var rg = RouteGuide.Instance;
        if (!Application.isPlaying || rg == null) return -1f;
        string key = Mathf.RoundToInt(a.x) + "," + Mathf.RoundToInt(a.z) + ">" + Mathf.RoundToInt(b.x) + "," + Mathf.RoundToInt(b.z);
        float v;
        if (roadCache.TryGetValue(key, out v)) return v;
        if (!rg.GetRoute(a, b, tmpPath)) return -1f;
        float m = 0f;
        for (int i = 0; i < tmpPath.Count - 1; i++) m += Vector2.Distance(tmpPath[i], tmpPath[i + 1]);
        roadCache[key] = m;
        return m;
    }

    static string Dist(float m)
    {
        return m < 1000f ? Mathf.RoundToInt(m) + " m" : (m / 1000f).ToString("0.00") + " km";
    }

    string Dur(float meters)
    {
        float s = meters / (Mathf.Max(1f, speedKmh) / 3.6f);
        int t = Mathf.RoundToInt(s);
        return t < 60 ? t + " s" : (t / 60) + " min " + (t % 60).ToString("00") + " s";
    }

    // road meters if known, else straight x factor. 'exact' tells which one it is
    float RoadOrEstimate(Vector3 a, Vector3 b, out bool exact)
    {
        float r = RoadMeters(a, b);
        exact = r >= 0f;
        return exact ? r : Flat(a, b) * roadFactor;
    }

    string LegText(Vector3 a, Vector3 b)
    {
        float s = Flat(a, b);
        bool exact;
        float r = RoadOrEstimate(a, b, out exact);
        return "straight " + Dist(s) + " = " + Dur(s) + "\n" +
               "by road " + (exact ? "" : "~") + Dist(r) + " = " + (exact ? "" : "~") + Dur(r) + "  (at " + speedKmh.ToString("0") + " km/h)";
    }

    // ------------------------------------------------------------------ window

    void OnGUI()
    {
        EnsureMap();
        EnsureStyles();
        var pts = GetPoints();
        if (hot >= pts.Count) hot = -1;

        EditorGUILayout.BeginHorizontal();
        EditorGUILayout.BeginVertical(GUILayout.Width(400f));
        DrawPanel(pts);
        EditorGUILayout.EndVertical();
        Rect r = GUILayoutUtility.GetRect(10f, 10f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
        DrawMap(r, pts);
        EditorGUILayout.EndHorizontal();
    }

    void DrawPanel(List<PlannerPoint> pts)
    {
        EditorGUILayout.LabelField("Place Planner", EditorStyles.boldLabel);
        if (Application.isPlaying)
            EditorGUILayout.HelpBox("Play mode: points you add now are lost when you stop. Use Play only to measure the distance by road.", MessageType.Warning);
        EditorGUILayout.HelpBox("Click the map = add a point.  Drag = move the map.  Scroll = zoom.\nRight-click (or Ctrl+click) a point = delete it.", MessageType.None);

        speedKmh = Mathf.Max(1f, EditorGUILayout.FloatField("Car speed (km/h)", speedKmh));
        roadFactor = EditorGUILayout.Slider("Road estimate: straight x", roadFactor, 1f, 2f);
        snapToPlaces = EditorGUILayout.Toggle("Snap to named places", snapToPlaces);
        faceNext = EditorGUILayout.Toggle("'Put here' also faces next point", faceNext);

        EditorGUILayout.Space(4f);
        EditorGUILayout.LabelField("Points (" + pts.Count + ")   order = order in the Hierarchy", EditorStyles.boldLabel);

        listScroll = EditorGUILayout.BeginScrollView(listScroll, GUILayout.MinHeight(180f));
        for (int i = 0; i < pts.Count; i++)
        {
            var p = pts[i];
            var prev = i > 0 ? pts[i - 1] : null;
            var next = i + 1 < pts.Count ? pts[i + 1] : null;

            var old = GUI.backgroundColor;
            if (hot == i) GUI.backgroundColor = new Color(1f, 0.9f, 0.4f);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            GUI.backgroundColor = old;

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button((i + 1).ToString(), GUILayout.Width(26f))) hot = i;
            string nn = EditorGUILayout.TextField(p.gameObject.name);
            if (nn != p.gameObject.name) { Undo.RecordObject(p.gameObject, "Rename point"); p.gameObject.name = nn; }
            if (GUILayout.Button("View", GUILayout.Width(42f)))
            {
                hot = i;
                Selection.activeGameObject = p.gameObject;
                var sv = SceneView.lastActiveSceneView;
                if (sv != null) sv.Frame(new Bounds(p.transform.position, Vector3.one * 40f), false);
            }
            if (GUILayout.Button("^", GUILayout.Width(22f)) && i > 0) { var q = p; Defer(() => ReorderPoint(q, -1)); }
            if (GUILayout.Button("v", GUILayout.Width(22f)) && next != null) { var q = p; Defer(() => ReorderPoint(q, +1)); }
            if (GUILayout.Button("X", GUILayout.Width(22f))) { var q = p; Defer(() => RemovePoint(q)); }
            EditorGUILayout.EndHorizontal();

            Vector3 pos = p.transform.position;
            string info = "x " + pos.x.ToString("F0") + "   z " + pos.z.ToString("F0") + "   height " + pos.y.ToString("F1");
            if (prev != null) info += "\nfrom " + (i) + ":  " + LegText(prev.transform.position, pos);
            EditorGUILayout.LabelField(info, small);

            if (GUILayout.Button("Put selected object here"))
            { var q = p; var qn = next; Defer(() => PutSelectedHere(q, qn)); }
            EditorGUILayout.EndVertical();
        }
        EditorGUILayout.EndScrollView();

        if (pts.Count >= 2)
        {
            EditorGUILayout.Space(4f);
            EditorGUILayout.LabelField("Distance between any two points", EditorStyles.boldLabel);
            var names = new string[pts.Count];
            for (int i = 0; i < pts.Count; i++) names[i] = (i + 1) + ": " + pts[i].gameObject.name;
            fromIdx = Mathf.Clamp(fromIdx, 0, pts.Count - 1);
            toIdx = Mathf.Clamp(toIdx, 0, pts.Count - 1);
            fromIdx = EditorGUILayout.Popup("From", fromIdx, names);
            toIdx = EditorGUILayout.Popup("To", toIdx, names);
            EditorGUILayout.HelpBox(LegText(pts[fromIdx].transform.position, pts[toIdx].transform.position), MessageType.Info);

            float sTot = 0f, rTot = 0f; bool allExact = true;
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                Vector3 a = pts[i].transform.position, b = pts[i + 1].transform.position;
                sTot += Flat(a, b);
                bool ex; rTot += RoadOrEstimate(a, b, out ex); if (!ex) allExact = false;
            }
            EditorGUILayout.LabelField("All points in order:  straight " + Dist(sTot) + " = " + Dur(sTot) +
                "\nby road " + (allExact ? "" : "~") + Dist(rTot) + " = " + (allExact ? "" : "~") + Dur(rTot), small);
        }

        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("Copy table")) EditorGUIUtility.systemCopyBuffer = BuildTable(pts);
        if (GUILayout.Button("Delete all points") && pts.Count > 0 &&
            EditorUtility.DisplayDialog("Place Planner", "Delete all " + pts.Count + " points?", "Delete", "Cancel"))
        {
            var all = pts;
            Defer(() => { foreach (var q in all) if (q != null) Undo.DestroyObjectImmediate(q.gameObject); hot = -1; });
        }
        EditorGUILayout.EndHorizontal();
    }

    string BuildTable(List<PlannerPoint> pts)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Planned points (car speed " + speedKmh.ToString("0") + " km/h)");
        for (int i = 0; i < pts.Count; i++)
        {
            Vector3 p = pts[i].transform.position;
            sb.AppendLine((i + 1) + ". " + pts[i].gameObject.name + "   x=" + p.x.ToString("F1") + " y=" + p.y.ToString("F1") + " z=" + p.z.ToString("F1"));
            if (i > 0)
            {
                Vector3 a = pts[i - 1].transform.position;
                bool ex; float r = RoadOrEstimate(a, p, out ex);
                sb.AppendLine("    from " + i + ": straight " + Dist(Flat(a, p)) + ", by road " + (ex ? "" : "~") + Dist(r) + " = " + (ex ? "" : "~") + Dur(r));
            }
        }
        return sb.ToString();
    }

    // ------------------------------------------------------------------ map

    int ZoomTier()
    {
        if (viewH > 1100f) return 0;
        if (viewH > 600f) return 1;
        if (viewH > 300f) return 2;
        return 3;
    }

    void ClampCenter()
    {
        center.x = Mathf.Clamp(center.x, wm.worldMin.x, wm.worldMax.x);
        center.y = Mathf.Clamp(center.y, wm.worldMin.y, wm.worldMax.y);
    }

    int NearestPoint(List<PlannerPoint> pts, Vector2 mouse, float ox, float oz, float scale, float H)
    {
        int best = -1; float bd = 14f;
        for (int i = 0; i < pts.Count; i++)
        {
            Vector3 p = pts[i].transform.position;
            Vector2 s = new Vector2((p.x - ox) * scale, H - (p.z - oz) * scale);
            float d = Vector2.Distance(s, mouse);
            if (d < bd) { bd = d; best = i; }
        }
        return best;
    }

    void Shadow(Rect rc, string t, GUIStyle s)
    {
        var c = s.normal.textColor;
        s.normal.textColor = Color.black;
        GUI.Label(new Rect(rc.x + 1f, rc.y + 1f, rc.width, rc.height), t, s);
        s.normal.textColor = c;
        GUI.Label(rc, t, s);
    }

    void DrawMap(Rect r, List<PlannerPoint> pts)
    {
        if (wm == null || wm.mapTexture == null)
        {
            GUI.Label(r, "No WorldMap with a baked map picture in the open scene.\nOpen the game scene (the one with the Systems object) and run RacerTN > Map Baker.", EditorStyles.wordWrappedLabel);
            return;
        }

        GUI.BeginClip(r);
        float W = r.width, H = r.height;
        Event e = Event.current;
        float scale = H / viewH;
        float vw = viewH * W / H;
        float ox = center.x - vw * 0.5f, oz = center.y - viewH * 0.5f;
        Rect local = new Rect(0f, 0f, W, H);
        int id = GUIUtility.GetControlID(FocusType.Passive);

        mouseInMap = local.Contains(e.mousePosition);
        if (mouseInMap) mouseLocal = e.mousePosition;

        switch (e.type)
        {
            case EventType.MouseMove:
                Repaint();
                break;

            case EventType.MouseDown:
                if (local.Contains(e.mousePosition))
                {
                    if (e.button == 1 || (e.button == 0 && e.control))
                    {
                        int n = NearestPoint(pts, e.mousePosition, ox, oz, scale, H);
                        if (n >= 0) { var victim = pts[n]; Defer(() => RemovePoint(victim)); }
                        e.Use();
                    }
                    else if (e.button == 0)
                    {
                        GUIUtility.hotControl = id;
                        dragDist = 0f;
                        e.Use();
                    }
                }
                break;

            case EventType.MouseDrag:
                if (GUIUtility.hotControl == id)
                {
                    center.x -= e.delta.x / scale;
                    center.y += e.delta.y / scale;
                    dragDist += e.delta.magnitude;
                    ClampCenter();
                    e.Use();
                    Repaint();
                }
                break;

            case EventType.MouseUp:
                if (GUIUtility.hotControl == id)
                {
                    GUIUtility.hotControl = 0;
                    if (dragDist < 6f)
                    {
                        int n = NearestPoint(pts, e.mousePosition, ox, oz, scale, H);
                        if (n >= 0) hot = n;
                        else
                        {
                            Vector2 world = new Vector2(ox + e.mousePosition.x / scale, oz + (H - e.mousePosition.y) / scale);
                            string pname = "";
                            if (snapToPlaces)
                            {
                                float best = 14f / scale;
                                Vector2 snapped = world;
                                foreach (var l in labels)
                                {
                                    if (l.tier > ZoomTier()) continue;
                                    float d = Vector2.Distance(l.position, world);
                                    if (d < best) { best = d; snapped = l.position; pname = l.name; }
                                }
                                world = snapped;
                            }
                            Vector2 wpos = world; string wname = pname;
                            Defer(() => AddPoint(wpos, wname));
                        }
                    }
                    e.Use();
                    Repaint();
                }
                break;

            case EventType.ScrollWheel:
                if (local.Contains(e.mousePosition))
                {
                    float f = e.delta.y > 0f ? 1.18f : 0.85f;
                    float u = e.mousePosition.x / W, v = 1f - e.mousePosition.y / H;
                    Vector2 before = new Vector2(center.x + (u - 0.5f) * vw, center.y + (v - 0.5f) * viewH);
                    viewH = Mathf.Clamp(viewH * f, 80f, wm.worldMax.y - wm.worldMin.y);
                    float vw2 = viewH * W / H;
                    center = before - new Vector2((u - 0.5f) * vw2, (v - 0.5f) * viewH);
                    ClampCenter();
                    e.Use();
                    Repaint();
                }
                break;
        }

        if (e.type == EventType.Repaint)
        {
            // recompute after pan/zoom
            scale = H / viewH; vw = viewH * W / H;
            ox = center.x - vw * 0.5f; oz = center.y - viewH * 0.5f;

            EditorGUI.DrawRect(local, new Color(0.03f, 0.11f, 0.19f));
            float x0 = Mathf.Max(ox, wm.worldMin.x), x1 = Mathf.Min(ox + vw, wm.worldMax.x);
            float z0 = Mathf.Max(oz, wm.worldMin.y), z1 = Mathf.Min(oz + viewH, wm.worldMax.y);
            if (x1 > x0 && z1 > z0)
            {
                float ww = wm.worldMax.x - wm.worldMin.x, wh = wm.worldMax.y - wm.worldMin.y;
                Rect screen = new Rect((x0 - ox) * scale, H - (z1 - oz) * scale, (x1 - x0) * scale, (z1 - z0) * scale);
                Rect uv = new Rect((x0 - wm.worldMin.x) / ww, (z0 - wm.worldMin.y) / wh, (x1 - x0) / ww, (z1 - z0) / wh);
                GUI.DrawTextureWithTexCoords(screen, wm.mapTexture, uv);
            }

            // place names
            int tier = ZoomTier();
            foreach (var l in labels)
            {
                if (l.tier > tier) continue;
                Vector2 s = new Vector2((l.position.x - ox) * scale, H - (l.position.y - oz) * scale);
                if (!local.Contains(s)) continue;
                Shadow(new Rect(s.x - 100f, s.y - 9f, 200f, 18f), l.name, txtCenter);
            }

            // mission stops that already exist
            if (stops == null) stops = Object.FindObjectsByType<MissionStop>(FindObjectsSortMode.None);
            var oldc = GUI.color;
            foreach (var st in stops)
            {
                if (st == null) continue;
                Vector3 sp = st.transform.position;
                Vector2 s = new Vector2((sp.x - ox) * scale, H - (sp.z - oz) * scale);
                if (!local.Contains(s)) continue;
                GUI.color = new Color(1f, 0.55f, 0.1f);
                GUI.DrawTexture(new Rect(s.x - 4f, s.y - 4f, 8f, 8f), dot);
                if (viewH < 500f) Shadow(new Rect(s.x + 6f, s.y - 8f, 160f, 16f), st.name, txt);
            }
            GUI.color = oldc;

            // lines between the points, in order
            Handles.color = new Color(1f, 0.9f, 0.3f, 0.95f);
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                Vector3 a = pts[i].transform.position, b = pts[i + 1].transform.position;
                Vector2 sa = new Vector2((a.x - ox) * scale, H - (a.z - oz) * scale);
                Vector2 sb = new Vector2((b.x - ox) * scale, H - (b.z - oz) * scale);
                Handles.DrawAAPolyLine(3f, new Vector3(sa.x, sa.y, 0f), new Vector3(sb.x, sb.y, 0f));
                Vector2 mid = (sa + sb) * 0.5f;
                if (local.Contains(mid)) Shadow(new Rect(mid.x - 60f, mid.y - 9f, 120f, 18f), Dist(Flat(a, b)), txtCenter);
            }

            // the points
            for (int i = 0; i < pts.Count; i++)
            {
                Vector3 p = pts[i].transform.position;
                Vector2 s = new Vector2((p.x - ox) * scale, H - (p.z - oz) * scale);
                if (!local.Contains(s)) continue;
                bool isHot = hot == i;
                float rad = isHot ? 13f : 11f;
                GUI.color = Color.black;
                GUI.DrawTexture(new Rect(s.x - rad - 1.5f, s.y - rad - 1.5f, (rad + 1.5f) * 2f, (rad + 1.5f) * 2f), dot);
                GUI.color = isHot ? new Color(1f, 0.9f, 0.3f) : new Color(0.2f, 0.85f, 1f);
                GUI.DrawTexture(new Rect(s.x - rad, s.y - rad, rad * 2f, rad * 2f), dot);
                GUI.color = oldc;
                var oc = txtCenter.normal.textColor; txtCenter.normal.textColor = Color.black;
                GUI.Label(new Rect(s.x - 15f, s.y - 9f, 30f, 18f), (i + 1).ToString(), txtCenter);
                txtCenter.normal.textColor = oc;
                Shadow(new Rect(s.x + rad + 3f, s.y - 9f, 220f, 18f), pts[i].gameObject.name, txt);
            }

            // where the mouse is
            if (mouseInMap)
            {
                float mx = ox + mouseLocal.x / scale, mz = oz + (H - mouseLocal.y) / scale;
                Shadow(new Rect(8f, H - 24f, 300f, 18f), "x " + mx.ToString("F0") + "   z " + mz.ToString("F0"), txt);
            }
        }
        GUI.EndClip();
    }
}

/// <summary>Draws the planned points in the Scene view: a pole, the name, and a yellow line to the next point with its distance.</summary>
public static class PlannerGizmos
{
    [DrawGizmo(GizmoType.Selected | GizmoType.NonSelected | GizmoType.Pickable)]
    static void Draw(PlannerPoint p, GizmoType type)
    {
        Vector3 pos = p.transform.position;
        Gizmos.color = new Color(0.2f, 0.85f, 1f);
        Gizmos.DrawSphere(pos + Vector3.up * 1f, 1.2f);
        Gizmos.DrawLine(pos, pos + Vector3.up * 25f);
        Handles.Label(pos + Vector3.up * 27f, p.name);

        var parent = p.transform.parent;
        if (parent == null) return;
        int i = p.transform.GetSiblingIndex() + 1;
        if (i >= parent.childCount) return;
        var n = parent.GetChild(i);
        if (n.GetComponent<PlannerPoint>() == null) return;
        Vector3 a = pos + Vector3.up, b = n.position + Vector3.up;
        Gizmos.color = new Color(1f, 0.9f, 0.3f);
        Gizmos.DrawLine(a, b);
        Vector3 d = a - b; d.y = 0f;
        float m = d.magnitude;
        Handles.Label((a + b) * 0.5f + Vector3.up * 3f, m < 1000f ? Mathf.RoundToInt(m) + " m" : (m / 1000f).ToString("0.00") + " km");
    }
}
