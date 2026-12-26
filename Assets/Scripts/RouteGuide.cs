using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Draws a route line along the real roads from the car to the mission drop-off,
/// in the world and on the minimap. Put on the "Systems" object and drag osm_world.json into "Osm Json".
/// How it works: at start the OSM roads become a graph (junctions = shared points), then A* finds the
/// shortest way over the roads. It is recalculated every second or so, so a wrong turn gives a new route.
/// T = show / hide the line. One-way streets and turn rules are ignored for now.
/// When no mission is running it can also follow a waypoint set from the map (click a place on the map screen).
/// </summary>
public class RouteGuide : MonoBehaviour
{
    public static RouteGuide Instance { get; private set; }

    [Tooltip("Drag Assets/Game/RawData/SidiBouSaid/osm_world.json here.")]
    [SerializeField] TextAsset osmJson;
    [Tooltip("Leave empty: the car is found automatically.")]
    [SerializeField] Transform player;
    [SerializeField] float refreshSeconds = 1.5f;

    [Header("Waypoint picked on the map")]
    [Tooltip("When you are this close (metres) to the place, the route is removed by itself.")]
    [SerializeField] float arriveRadius = 8f;
    [SerializeField] bool showWaypointInfo = true;

    [Header("Line in the world")]
    [SerializeField] Color lineColor = new Color(0.4f, 0.85f, 1f, 1f);
    [SerializeField] float lineWidth = 0.9f;
    [Tooltip("How solid the line is between the arrows. 1 = see-through, 2.5 = almost solid.")]
    [SerializeField] float lineOpacity = 1.8f;
    [Tooltip("Metres above the road surface.")]
    [SerializeField] float heightAboveRoad = 0.05f;
    [SerializeField] float arrowSpacing = 3.5f;
    [SerializeField] float arrowSpeed = 5f;
    [Tooltip("The line is hidden this close to the car (metres), so the car never looks like it sits in it.")]
    [SerializeField] float hideAroundCar = 3.5f;
    [Tooltip("The line fades out this far from the camera (metres).")]
    [SerializeField] float fadeAfter = 250f;
    [Tooltip("Drag Assets/Shaders/RouteLine.shader here. Needed so the line also looks right in a built game.")]
    [SerializeField] Shader lineShader;

    [Header("Line on the minimap")]
    [SerializeField] float mapWidth = 7f;
    [SerializeField] float mapHeight = 250f;        // must be below the minimap camera and above the ground

    /// <summary>Length of the current route in metres (0 = no route).</summary>
    public float RouteLength { get; private set; }

    struct Edge { public int to; public float cost; public bool walk; }

    const float Cell = 64f;
    const float MaxSegment = 15f;                   // long road pieces are cut so the car can snap anywhere
    const float HeuristicScale = 0.85f;             // lowest road cost factor, keeps A* correct

    List<Vector2> nodePos;
    List<List<Edge>> adj;
    Dictionary<long, int> keyToNode;
    Dictionary<long, List<int>> grid;
    bool[] inMain;
    bool[] drivable;                                // the point touches at least one road a car can use
    HashSet<int> noBridge = new HashSet<int>();     // points on bridges / tunnels: never joined to roads below them

    float[] g;
    int[] came, stamp, done;
    int searchId;
    readonly MinHeap heap = new MinHeap();

    LineRenderer worldLine, mapLine;
    Material mat, mapMat;
    bool fancyLine;
    readonly RaycastHit[] hitBuffer = new RaycastHit[16];
    Transform lastDest;
    Vector3 waypoint;
    bool hasWaypoint;
    string waypointName = "";
    string arrivedText = "";
    float arrivedUntil;
    GUIStyle infoStyle;
    float nextRefresh;
    bool graphReady, show = true;
    readonly List<Vector2> pts = new List<Vector2>();

    void Awake() => Instance = this;

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (mat != null) Destroy(mat);
        if (mapMat != null) Destroy(mapMat);
    }

    void Start()
    {
        if (player == null)
        {
            var c = PlayerCar.Find();
            if (c != null) player = c.transform;
        }
        if (osmJson == null || player == null)
        {
            Debug.LogWarning("RouteGuide: drag osm_world.json into 'Osm Json' (and make sure the Car exists).");
            enabled = false;
            return;
        }

        var data = JsonUtility.FromJson<OsmWorldData>(osmJson.text);
        if (data == null || data.roads == null) { Debug.LogWarning("RouteGuide: the JSON has no roads."); enabled = false; return; }
        MapGround.Remember();
        BuildGraph(data);
        CheckMissions();

        Shader plain = Shader.Find("Sprites/Default");
        if (plain == null) plain = Shader.Find("Universal Render Pipeline/Unlit");
        mapMat = new Material(plain);

        // The pretty road line needs RouteLine.shader in the project. Without it, a plain line is used.
        Shader fancy = lineShader != null ? lineShader : Shader.Find("RacerTN/RouteLine");
        fancyLine = fancy != null;
        if (!fancyLine) Debug.LogWarning("RouteGuide: RouteLine.shader not found, using a plain line. Put RouteLine.shader in Assets/Shaders.");
        mat = new Material(fancyLine ? fancy : plain);
        if (fancyLine)
        {
            mat.SetColor("_Color", lineColor);
            mat.SetFloat("_Spacing", arrowSpacing);
            mat.SetFloat("_Speed", arrowSpeed);
            mat.SetFloat("_FadeNear", hideAroundCar);
            mat.SetFloat("_FadeFar", fadeAfter);
            mat.SetFloat("_BodyOpacity", lineOpacity);
        }

        int mapLayer = Mathf.Max(0, LayerMask.NameToLayer("Minimap"));
        worldLine = MakeLine("RouteLine_World", 0, lineWidth, mat, fancyLine ? Color.white : lineColor);
        mapLine = MakeLine("RouteLine_Minimap", mapLayer, mapWidth, mapMat, lineColor);
        graphReady = true;
    }

    LineRenderer MakeLine(string name, int layer, float lineWidth, Material material, Color tint)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);   // the ribbon lies flat, facing up
        go.layer = layer;
        var lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = true;
        lr.alignment = LineAlignment.TransformZ;
        lr.widthMultiplier = lineWidth;
        lr.numCornerVertices = 4;
        lr.numCapVertices = 4;
        lr.textureMode = LineTextureMode.Stretch;     // u goes 0..1 along the whole line, by distance
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.sharedMaterial = material;
        lr.startColor = tint;
        lr.endColor = tint;
        lr.positionCount = 0;
        go.SetActive(false);
        return lr;
    }

    // ---------------------------------------------------------------- update

    void Update()
    {
        var k = Keyboard.current;
        if (k != null && k.tKey.wasPressedThisFrame) show = !show;
        if (!graphReady) return;

        var m = MissionManager.Instance;
        bool mission = m != null && m.State == MissionState.Active && m.Destination != null;

        if (hasWaypoint && !GameState.Paused && player != null)
        {
            Vector3 d = waypoint - player.position;
            d.y = 0f;
            if (d.magnitude <= arriveRadius)
            {
                arrivedText = string.IsNullOrEmpty(waypointName) ? "You have arrived" : "Arrived: " + waypointName;
                arrivedUntil = Time.time + 3f;
                ClearWaypoint();
            }
        }

        bool active = show && (mission || hasWaypoint);
        worldLine.gameObject.SetActive(active);
        worldLine.enabled = MissionHUD.Shown > 0.5f;          // not in the clean opening of the story
        mapLine.gameObject.SetActive(active);
        if (!active) { lastDest = null; RouteLength = 0f; return; }
        if (fancyLine && player != null) mat.SetVector("_FadeCenter", player.position);
        if (GameState.Paused) return;

        // A mission always wins over a waypoint you set by hand
        Transform dest = mission ? m.Destination : null;
        if (dest != lastDest || Time.time >= nextRefresh)
        {
            lastDest = dest;
            nextRefresh = Time.time + refreshSeconds;
            Recalculate(mission ? m.Destination.position : waypoint);
        }
    }

    /// <summary>True when a waypoint set from the map is being followed.</summary>
    public bool HasWaypoint { get { return hasWaypoint; } }

    /// <summary>Where that waypoint is (only meaningful when HasWaypoint is true).</summary>
    public Vector3 Waypoint { get { return waypoint; } }

    /// <summary>Follow a place picked on the map. The line follows the roads to the nearest road point,
    /// then goes straight on to the exact place (so a place in a forest gets a line all the way to it).</summary>
    public void SetWaypoint(Vector3 position) { SetWaypoint(position, ""); }

    public void SetWaypoint(Vector3 position, string placeName)
    {
        waypoint = position;
        waypointName = placeName ?? "";
        hasWaypoint = true;
        show = true;
        lastDest = null;
        nextRefresh = 0f;
        if (graphReady && player != null)
        {
            worldLine.gameObject.SetActive(true);
            mapLine.gameObject.SetActive(true);
            Recalculate(waypoint);                 // draw it at once, even while the map is open
        }
    }

    /// <summary>Name of the picked place ("" when you clicked bare ground).</summary>
    public string WaypointName { get { return waypointName; } }

    /// <summary>Metres still to go to the waypoint: along the route, or straight when close. -1 = no waypoint.</summary>
    public float WaypointDistance
    {
        get
        {
            if (!hasWaypoint || player == null) return -1f;
            Vector3 d = waypoint - player.position;
            d.y = 0f;
            float straight = d.magnitude;
            return (RouteLength > 0f && straight > 40f) ? Mathf.Max(RouteLength, straight) : straight;
        }
    }

    public static string FormatDistance(float meters)
    {
        if (meters < 1000f) return Mathf.RoundToInt(meters) + " m";
        return (meters / 1000f).ToString("0.0") + " km";
    }

    void OnGUI()
    {
        if (!showWaypointInfo || GameState.Paused) return;
        var m = MissionManager.Instance;
        bool missionRunning = m != null && m.State != MissionState.Idle;
        string text = null;
        if (Time.time < arrivedUntil) text = arrivedText;
        else if (hasWaypoint && !missionRunning)
        {
            string dist = FormatDistance(WaypointDistance);
            text = string.IsNullOrEmpty(waypointName) ? dist + " left" : waypointName + "   -   " + dist + " left";
        }
        if (text == null) return;

        float ui = Screen.height / 1080f;
        if (infoStyle == null) infoStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
        infoStyle.fontSize = Mathf.RoundToInt(26 * ui);
        Vector2 size = infoStyle.CalcSize(new GUIContent(text));
        Rect box = new Rect((Screen.width - size.x) * 0.5f - 18 * ui, 64 * ui, size.x + 36 * ui, size.y + 12 * ui);
        GUI.color = new Color(0f, 0f, 0f, 0.55f);
        GUI.DrawTexture(box, Texture2D.whiteTexture);
        GUI.color = Color.white;
        infoStyle.normal.textColor = new Color(0.55f, 0.9f, 1f);
        GUI.Label(box, text, infoStyle);
    }

    public void ClearWaypoint()
    {
        waypointName = "";
        hasWaypoint = false;
        RouteLength = 0f;
        lastDest = null;
    }

    void Recalculate(Vector3 dest)
    {
        Vector2 from = new Vector2(player.position.x, player.position.z);
        Vector2 to = new Vector2(dest.x, dest.z);

        var path = new List<Vector2> { from };
        int a = Nearest(from, false), b = Nearest(to, false);          // the line may use footpaths too
        if (a >= 0 && b >= 0) FindPath(a, b, path, true);             // adds the road points between
        path.Add(to);
        Draw(path);
    }

    void Draw(List<Vector2> path)
    {
        // Cut into pieces of about 4 m so the line follows the shape of the terrain
        pts.Clear();
        float total = 0f;
        for (int i = 0; i < path.Count - 1; i++)
        {
            Vector2 a = path[i], b = path[i + 1];
            float len = Vector2.Distance(a, b);
            total += len;
            int steps = Mathf.Max(1, Mathf.CeilToInt(len / 4f));
            for (int s = 0; s < steps; s++) pts.Add(Vector2.Lerp(a, b, s / (float)steps));
        }
        pts.Add(path[path.Count - 1]);
        RouteLength = total;

        var terrains = Terrain.activeTerrains;
        var w = new Vector3[pts.Count];
        var mp = new Vector3[pts.Count];
        float prevY = player.position.y;
        float length3d = 0f;
        for (int i = 0; i < pts.Count; i++)
        {
            float y = SurfaceY(terrains, pts[i].x, pts[i].y, prevY);
            prevY = y;
            w[i] = new Vector3(pts[i].x, y + heightAboveRoad, pts[i].y);
            mp[i] = new Vector3(pts[i].x, mapHeight, pts[i].y);
            if (i > 0) length3d += Vector3.Distance(w[i - 1], w[i]);
        }
        if (fancyLine) mat.SetFloat("_Length", Mathf.Max(1f, length3d));
        worldLine.positionCount = w.Length;
        worldLine.SetPositions(w);
        mapLine.positionCount = mp.Length;
        mapLine.SetPositions(mp);
    }

    // The real surface here: the road mesh if it has a collider, otherwise the terrain.
    // Only surfaces near the previous point's height count (so a bridge above or a road below is ignored),
    // and among those the highest wins (the road sits on top of the terrain).
    float SurfaceY(Terrain[] terrains, float x, float z, float prevY)
    {
        float ground = GroundY(terrains, x, z);
        int n = Physics.RaycastNonAlloc(new Vector3(x, ground + 10f, z), Vector3.down, hitBuffer, 14f, ~0, QueryTriggerInteraction.Ignore);
        bool found = Mathf.Abs(ground - prevY) < 1.5f;
        float best = found ? ground : float.MinValue;
        float closest = ground, closestDiff = Mathf.Abs(ground - prevY);
        for (int i = 0; i < n; i++)
        {
            var h = hitBuffer[i];
            if (h.collider.attachedRigidbody != null) continue;      // cars
            float y = h.point.y, d = Mathf.Abs(y - prevY);
            if (d < 1.5f && y > best) { best = y; found = true; }
            if (d < closestDiff) { closestDiff = d; closest = y; }
        }
        return found ? best : closest;
    }

    float GroundY(Terrain[] terrains, float x, float z)
    {
        foreach (var t in terrains)
        {
            Vector3 p = t.transform.position;
            Vector3 s = t.terrainData.size;
            if (x >= p.x && x <= p.x + s.x && z >= p.z && z <= p.z + s.z)
                return t.SampleHeight(new Vector3(x, 0f, z)) + p.y;
        }
        return player.position.y;
    }

    // ---------------------------------------------------------------- road API for AI cars

    /// <summary>Road route for AI cars. 'path' becomes: from, road points..., to. False = no road route found.</summary>
    public bool GetRoute(Vector3 from, Vector3 to, List<Vector2> path)
    {
        path.Clear();
        if (!graphReady) return false;
        Vector2 a2 = new Vector2(from.x, from.z), b2 = new Vector2(to.x, to.z);
        path.Add(a2);
        int a = Nearest(a2, true), b = Nearest(b2, true);
        bool ok = a >= 0 && b >= 0 && FindPath(a, b, path, false);
        path.Add(b2);
        return ok;
    }

    /// <summary>The road point closest to a position (keeps the given height).</summary>
    public bool NearestRoadPoint(Vector3 position, out Vector3 point)
    {
        point = position;
        if (!graphReady) return false;
        int i = Nearest(new Vector2(position.x, position.z), true);
        if (i < 0) return false;
        point = new Vector3(nodePos[i].x, position.y, nodePos[i].y);
        return true;
    }

    // ---------------------------------------------------------------- road graph

    // 0 = not a road for cars. Lower = preferred (big roads are a little cheaper).
    static float Factor(string type)
    {
        switch (type)
        {
            case "motorway": case "motorway_link": case "trunk": case "trunk_link":
            case "primary": case "primary_link": return 0.85f;
            case "secondary": case "secondary_link": case "tertiary": case "tertiary_link": return 0.9f;
            case "unclassified": case "residential": return 1f;
            case "living_street": case "service": return 1.3f;
            case "track": return 1.6f;
        }
        return 0f;
    }

    // Footpaths, steps, pedestrian streets: not for cars, but the route line may use them for the last bit.
    static bool IsWalkOnly(string type)
    {
        switch (type)
        {
            case "pedestrian": case "footway": case "path": case "steps": case "cycleway": case "bridleway": case "corridor": return true;
        }
        return false;
    }

    static long Key(int a, int b) { return ((long)a << 32) | (uint)b; }

    void BuildGraph(OsmWorldData data)
    {
        nodePos = new List<Vector2>();
        adj = new List<List<Edge>>();
        keyToNode = new Dictionary<long, int>();
        grid = new Dictionary<long, List<int>>();

        foreach (var road in data.roads)
        {
            float f = Factor(road.type);
            bool walk = false;
            if (f <= 0f && IsWalkOnly(road.type)) { f = 3f; walk = true; }      // expensive, so cars' routes avoid them
            if (f <= 0f || road.points == null || road.points.Length < 2) continue;
            bool special = road.bridge || road.tunnel;

            // The road data goes further than our map: a road point with no ground under it (or deep under the sea) does not exist
            int prev = -1;
            if (MapGround.HasRoadGround(road.points[0], special))
            {
                prev = Node(road.points[0]);
                MarkNode(prev, walk, special);
            }
            for (int i = 1; i < road.points.Length; i++)
            {
                Vector2 a = road.points[i - 1], b = road.points[i];
                int steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / MaxSegment));
                for (int s = 1; s <= steps; s++)
                {
                    Vector2 p = Vector2.Lerp(a, b, s / (float)steps);
                    if (!MapGround.HasRoadGround(p, special)) { prev = -1; continue; }      // the road is cut here
                    int cur = Node(p);
                    MarkNode(cur, walk, special);
                    if (prev >= 0 && cur != prev) Link(prev, cur, f, walk);
                    prev = cur;
                }
            }
        }

        int n = nodePos.Count;

        // Roads that end next to another road without sharing a point (a side street ending beside a long road, a small gap)
        // would stay cut off. Join points of different networks that are closer than 10 m.
        int bestComp, bestSize;
        int[] comp = Components(n, out bestComp, out bestSize);
        int bridges = 0;
        for (int i = 0; i < n; i++)
        {
            if (noBridge.Contains(i)) continue;
            int cx = Mathf.FloorToInt(nodePos[i].x / Cell), cz = Mathf.FloorToInt(nodePos[i].y / Cell);
            int best = -1;
            float bestD = BridgeDistance;
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    List<int> list;
                    if (!grid.TryGetValue(Key(cx + dx, cz + dz), out list)) continue;
                    foreach (int j in list)
                    {
                        if (comp[j] == comp[i] || noBridge.Contains(j)) continue;
                        float d = Vector2.Distance(nodePos[i], nodePos[j]);
                        if (d < bestD) { bestD = d; best = j; }
                    }
                }
            if (best >= 0) { Link(i, best, 1.5f, !drivable[i] || !drivable[best]); bridges++; }
        }
        comp = Components(n, out bestComp, out bestSize);

        // Keep only the biggest connected network, so we never snap onto an isolated bit of road
        inMain = new bool[n];
        for (int i = 0; i < n; i++) inMain[i] = comp[i] == bestComp;

        g = new float[n];
        came = new int[n];
        stamp = new int[n];
        done = new int[n];
        Debug.Log("RouteGuide: road graph with " + n + " points, main network " + bestSize + ", " + bridges + " small gaps joined.");
    }

    const float BridgeDistance = 10f;

    // Tells you in the Console when a mission place is far from every road you can really drive to
    void CheckMissions()
    {
        foreach (var p in FindObjectsByType<MissionPickup>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (!p.autoStart) CheckPlace(p.transform, p.name);
            foreach (var s in p.GetComponentsInChildren<MissionStop>(true))
                if (s.completeWhen == MissionStop.CompleteWhen.Arrive && s.showMarker) CheckPlace(s.transform, p.name + " > " + s.name);
        }
    }

    void CheckPlace(Transform t, string what)
    {
        Vector2 at = new Vector2(t.position.x, t.position.z);
        int i = Nearest(at, true);
        float d = i < 0 ? 9999f : Vector2.Distance(nodePos[i], at);
        if (d > 40f) Debug.LogWarning("RouteGuide: " + what + " is " + Mathf.RoundToInt(d) + " m from the nearest road you can reach. Move it closer to a road.", t);
    }

    void MarkNode(int node, bool walk, bool special)
    {
        while (drivableList.Count <= node) drivableList.Add(false);
        if (!walk) drivableList[node] = true;
        if (special) noBridge.Add(node);
    }
    readonly List<bool> drivableList = new List<bool>();

    int[] Components(int n, out int bestComp, out int bestSize)
    {
        if (drivable == null || drivable.Length != n)
        {
            drivable = new bool[n];
            for (int i = 0; i < n && i < drivableList.Count; i++) drivable[i] = drivableList[i];
        }
        var comp = new int[n];
        for (int i = 0; i < n; i++) comp[i] = -1;
        bestComp = -1; bestSize = 0;
        int id = 0;
        var stack = new Stack<int>();
        for (int s0 = 0; s0 < n; s0++)
        {
            if (comp[s0] >= 0) continue;
            int size = 0;
            comp[s0] = id;
            stack.Push(s0);
            while (stack.Count > 0)
            {
                int u = stack.Pop();
                size++;
                foreach (var e in adj[u])
                    if (comp[e.to] < 0) { comp[e.to] = id; stack.Push(e.to); }
            }
            if (size > bestSize) { bestSize = size; bestComp = id; }
            id++;
        }
        return comp;
    }

    int Node(Vector2 p)
    {
        long key = Key(Mathf.RoundToInt(p.x * 20f), Mathf.RoundToInt(p.y * 20f));   // junctions share the same point
        int id;
        if (keyToNode.TryGetValue(key, out id)) return id;

        id = nodePos.Count;
        nodePos.Add(p);
        adj.Add(new List<Edge>());
        keyToNode[key] = id;

        long gk = Key(Mathf.FloorToInt(p.x / Cell), Mathf.FloorToInt(p.y / Cell));
        List<int> list;
        if (!grid.TryGetValue(gk, out list)) { list = new List<int>(); grid[gk] = list; }
        list.Add(id);
        return id;
    }

    void Link(int a, int b, float factor, bool walk)
    {
        float c = Vector2.Distance(nodePos[a], nodePos[b]) * factor;
        adj[a].Add(new Edge { to = b, cost = c, walk = walk });
        adj[b].Add(new Edge { to = a, cost = c, walk = walk });
    }

    // Nearest road point (in the main network) to a world position, or -1
    int Nearest(Vector2 p, bool needDrive)
    {
        int cx = Mathf.FloorToInt(p.x / Cell), cz = Mathf.FloorToInt(p.y / Cell);
        int best = -1;
        float bestD = float.MaxValue;
        for (int r = 0; r <= 40; r++)
        {
            for (int dz = -r; dz <= r; dz++)
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dz)) != r) continue;   // only the new outer ring
                    List<int> list;
                    if (!grid.TryGetValue(Key(cx + dx, cz + dz), out list)) continue;
                    foreach (int i in list)
                    {
                        if (!inMain[i] || (needDrive && !drivable[i])) continue;
                        float d = Vector2.Distance(nodePos[i], p);
                        if (d < bestD) { bestD = d; best = i; }
                    }
                }
            if (best >= 0 && bestD <= r * Cell) break;     // nothing in the next ring can be closer
        }
        return best;
    }

    // ---------------------------------------------------------------- A*

    // Appends the road points from start to goal to 'result'. Returns false if there is no way.
    bool FindPath(int start, int goal, List<Vector2> result, bool allowWalk)
    {
        searchId++;
        heap.Clear();
        Vector2 goalPos = nodePos[goal];

        g[start] = 0f;
        came[start] = -1;
        stamp[start] = searchId;
        heap.Push(start, Vector2.Distance(nodePos[start], goalPos) * HeuristicScale);

        bool found = false;
        while (heap.Count > 0)
        {
            int u = heap.Pop();
            if (done[u] == searchId) continue;
            done[u] = searchId;
            if (u == goal) { found = true; break; }

            foreach (var e in adj[u])
            {
                if (done[e.to] == searchId) continue;
                if (e.walk && !allowWalk) continue;
                float ng = g[u] + e.cost;
                if (stamp[e.to] != searchId || ng < g[e.to])
                {
                    stamp[e.to] = searchId;
                    g[e.to] = ng;
                    came[e.to] = u;
                    heap.Push(e.to, ng + Vector2.Distance(nodePos[e.to], goalPos) * HeuristicScale);
                }
            }
        }
        if (!found) return false;

        int insertAt = result.Count;
        for (int n = goal; n >= 0; n = came[n]) result.Insert(insertAt, nodePos[n]);   // walk back, keep the order start..goal
        return true;
    }

    // Small binary heap: the node with the lowest key comes out first
    class MinHeap
    {
        int[] nodes = new int[256];
        float[] keys = new float[256];
        public int Count;

        public void Clear() { Count = 0; }

        public void Push(int node, float key)
        {
            if (Count == nodes.Length)
            {
                System.Array.Resize(ref nodes, Count * 2);
                System.Array.Resize(ref keys, Count * 2);
            }
            int i = Count++;
            while (i > 0)
            {
                int p = (i - 1) / 2;
                if (keys[p] <= key) break;
                nodes[i] = nodes[p]; keys[i] = keys[p];
                i = p;
            }
            nodes[i] = node; keys[i] = key;
        }

        public int Pop()
        {
            int top = nodes[0];
            Count--;
            if (Count > 0)
            {
                int node = nodes[Count];
                float key = keys[Count];
                int i = 0;
                while (true)
                {
                    int c = 2 * i + 1;
                    if (c >= Count) break;
                    if (c + 1 < Count && keys[c + 1] < keys[c]) c++;
                    if (keys[c] >= key) break;
                    nodes[i] = nodes[c]; keys[i] = keys[c];
                    i = c;
                }
                nodes[i] = node; keys[i] = key;
            }
            return top;
        }
    }
}

/// <summary>Knows where the map really has ground. Everything outside it is only empty sea.</summary>
public static class MapGround
{
    struct Piece { public Terrain terrain; public Vector3 min, size; }
    static readonly List<Piece> pieces = new List<Piece>();
    static Vector2 centre;

    public static float SeaY { get; private set; }
    public static bool Ready { get { return pieces.Count > 0; } }
    public static Vector2 Centre { get { return centre; } }

    /// <summary>Called once at the start of the map, while every terrain is still switched on.</summary>
    public static void Remember()
    {
        pieces.Clear();
        centre = Vector2.zero;
        foreach (var t in Terrain.activeTerrains)
        {
            var p = new Piece { terrain = t, min = t.transform.position, size = t.terrainData.size };
            pieces.Add(p);
            centre += new Vector2(p.min.x + p.size.x * 0.5f, p.min.z + p.size.z * 0.5f);
        }
        if (pieces.Count > 0) centre /= pieces.Count;
        var ocean = Object.FindFirstObjectByType<OceanSurface>();
        SeaY = ocean != null ? ocean.transform.position.y : 0f;
    }

    static bool Find(float x, float z, out Piece piece)
    {
        foreach (var p in pieces)
            if (x >= p.min.x && x <= p.min.x + p.size.x && z >= p.min.z && z <= p.min.z + p.size.z) { piece = p; return true; }
        piece = default(Piece);
        return false;
    }

    /// <summary>True when there is map here, and also 'margin' metres further in every direction.</summary>
    public static bool Inside(float x, float z, float margin)
    {
        if (!Ready) return true;
        Piece p;
        return Find(x - margin, z, out p) && Find(x + margin, z, out p) && Find(x, z - margin, out p) && Find(x, z + margin, out p);
    }

    public static bool HasRoadGround(Vector2 point, bool bridge)
    {
        if (!Ready) return true;
        if (!Inside(point.x, point.y, 12f)) return false;
        Piece p;
        if (bridge || !Find(point.x, point.y, out p) || p.terrain == null) return true;
        return p.terrain.SampleHeight(new Vector3(point.x, 0f, point.y)) + p.min.y > SeaY - 1f;
    }

    /// <summary>A place where a car can be: on the map and not under the sea.</summary>
    public static bool IsSafe(Vector3 position)
    {
        return !Ready || (Inside(position.x, position.z, 3f) && position.y > SeaY - 1f);
    }
}
