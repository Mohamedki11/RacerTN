using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

// Editor tool: builds ONE merged road surface over the whole network, with clean junctions and roundabouts.
//
// How it works (version 2):
//  1) OSM roads are joined into long "chains": pieces that simply continue each other become one road, and at a
//     junction the two pieces that go straight on are joined too. So a road is never cut into overlapping bits.
//  2) For every point near a road we measure how far it is from the road edge ("distance field"). All roads are
//     merged with a soft minimum, which gives every junction rounded corners. Overlaps simply melt together.
//  3) A grid that sits exactly on the terrain's own points is cut along the road edge (marching squares).
//     Every point is lifted a few centimetres above the terrain, so the terrain never pokes through.
//  4) The markings are not a texture: each vertex stores "distance from the edge" and "distance from the centre line",
//     and the RacerTN/Road shader paints sharp lines from them. Lines stay straight on curves, follow every corner,
//     and stop before junctions and dead ends.
//  5) Zebra crossings are painted on every arm of a junction in town, a little before the junction.
//  6) Small holes and thin slivers left between roads are filled with plain asphalt.
//  9) Two roads that run side by side less than "Join parallel roads" apart (the two sides of a dual carriageway)
//     are joined into one surface with a solid line down the middle.
// 10) Along the road edges the grid is twice as fine, so edges are smooth without making the whole surface heavy.
// 11) The surface height comes from the ROAD, not from the terrain under each point: each road takes the ground height
//     along its centre line (smoothed), flat across its width. So the edges never climb up a bank (no saw-tooth).
//  8) The terrain under the road is pushed a few centimetres below the surface, so it can never poke through.
//  7) Each 125 m tile gets a collider, so the car drives on the road surface and the route line and lamp pools sit on it.
//
// Order: 1) OSM Importer  2) Terrain Builder  3) Road Builder  4) Road Mesh Builder  5) Building Builder  6) Lamp Builder  7) Tree Builder
public class RoadMeshBuilder : EditorWindow
{
    const string ChunkFolder = "Assets/Game/Chunks";
    const string MaterialPath = "Assets/Game/Materials/M_Road.mat";
    const float SegCell = 8f;
    const float JunctionCell = 16f;
    const float Big = 1e6f;

    [SerializeField] WorldConfig config;
    [SerializeField] string osmJsonPath = "Assets/Game/RawData/SidiBouSaid/osm_world.json";
    [SerializeField] Material roadMaterial;
    [SerializeField] float widthScale = 1.2f;
    [SerializeField] float meshWidthFactor = 0.96f;
    [SerializeField] float detail = 2f;
    [SerializeField] float cornerRounding = 2.5f;
    [SerializeField] float minMarkingWidth = 5f;
    [SerializeField] float minCentreWidthOneway = 6.5f;
    [SerializeField] float dashPeriod = 8f;
    [SerializeField] float deadEndClip = 8f;
    [SerializeField] float lift = 0.06f;
    [SerializeField] float edgeLift = 0.015f;
    [SerializeField] float tileSize = 125f;
    [SerializeField] bool addColliders = true;
    [SerializeField] float fillIslandsUpTo = 60f;
    [SerializeField] float fillSliversUnder = 1.2f;
    [SerializeField] bool pushTerrainDown = true;
    [SerializeField] float joinParallel = 4f;
    [SerializeField] bool zebraCrossings = true;
    [SerializeField] bool zebraOnlyInTown = true;
    [SerializeField] float zebraWidth = 3f;
    [SerializeField] float zebraGap = 1f;

    // ---------------------------------------------------------------- data

    class ChunkInfo
    {
        public Terrain terrain;
        public TerrainData td;
        public float ox, oz, baseY, sizeY;
    }

    class Way
    {
        public int dataIndex;
        public Vector2[] pts;
        public float baseHalf;
        public bool oneway, roundabout;
    }

    struct End
    {
        public int way, at;          // at: 0 = first point, 1 = last point
        public End(int w, int a) { way = w; at = a; }
    }

    struct ChainPoint
    {
        public Vector2 pos;
        public int way;
    }

    class Seg
    {
        public Vector2 a, dir;
        public float len, ha, hb, ta, tb, reach, ya, yb;
        public bool edgeA, edgeB, cenA, cenB, flatA, flatB;
        public int chain;
    }

    struct Junction
    {
        public Vector2 pos;
        public float radius;
    }

    struct VData
    {
        public float sdf;            // < 0 inside the road
        public float y;              // height of the road surface here (before the small lift)
        public float e, s, w, m;     // metres inside the edge, metres from the centre line, centre line on/off, edge lines on/off
        public float c, sn;          // dash phase as cos / sin
        public float z;              // distance to the nearest zebra crossing, in half zebra widths (< 1 = on it)
        public float med, mv;        // distance from the middle line of a joined dual carriageway, and 1 = that line may be drawn here
        public int pair;             // which two roads that middle line belongs to
        public int deep;             // the road this point belongs to most
        public bool overlap;         // inside two roads at once (a junction, or roads running into each other)
    }

    Dictionary<Vector2Int, ChunkInfo> chunks;
    OsmWorldData data;
    List<Way> ways;
    Dictionary<long, int> arms;          // how many road arms meet at a point
    Dictionary<long, int> endArms;       // how many of those are road ENDS
    Dictionary<long, float> maxHalfAt;   // widest road at a point
    Dictionary<long, int> pavedArms;     // arms of asphalt roads only (a dirt track does not make a zebra crossing)
    List<Vector2>[] chainPos;
    List<int>[] chainSrc;
    float[][] chainT;
    bool[][] chainEdge;
    Dictionary<long, List<End>> endsAt;
    Dictionary<End, End> link;
    List<List<ChainPoint>> chains;
    List<Seg> segs;
    Dictionary<long, List<int>> segGrid;
    List<Junction> junctions;
    Dictionary<long, List<int>> junctionGrid;

    // scratch for the per-point search
    float[] chBest, chS, chT, chNx, chNz, chY;
    List<float>[] chainZebras;           // zebra crossing centres, as distance along each road
    bool[] chEdge, chCen;
    int[] chStamp;
    int stampId;
    readonly List<int> touched = new List<int>();

    Vector2 scroll;

    [MenuItem("RacerTN/Road Mesh Builder")]
    static void Open() { GetWindow<RoadMeshBuilder>("Road Mesh Builder"); }

    void OnGUI()
    {
        scroll = EditorGUILayout.BeginScrollView(scroll);
        config = (WorldConfig)EditorGUILayout.ObjectField("World Config", config, typeof(WorldConfig), false);
        osmJsonPath = EditorGUILayout.TextField("OSM JSON", osmJsonPath);
        roadMaterial = (Material)EditorGUILayout.ObjectField(new GUIContent("Road material", "Leave empty: M_Road (RacerTN/Road shader) is made for you in Assets/Game/Materials."), roadMaterial, typeof(Material), false);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Shape", EditorStyles.boldLabel);
        widthScale = EditorGUILayout.FloatField(new GUIContent("Road width scale", "Keep equal to the Road Builder value."), widthScale);
        meshWidthFactor = EditorGUILayout.FloatField(new GUIContent("Mesh width factor", "The surface is a little narrower than the carved road."), meshWidthFactor);
        detail = EditorGUILayout.FloatField(new GUIContent("Detail (m)", "Grid size of the road surface. 2 is light and fine. 1 = smoother edges, about 4 times heavier. It snaps to the terrain grid."), detail);
        cornerRounding = EditorGUILayout.FloatField(new GUIContent("Junction corner rounding (m)", "How round the corners are where roads meet."), cornerRounding);
        lift = EditorGUILayout.FloatField(new GUIContent("Lift above terrain (m)", "Inside the road."), lift);
        edgeLift = EditorGUILayout.FloatField(new GUIContent("Lift at the edge (m)", "The surface comes down to almost the terrain at its edge, so there is no step."), edgeLift);
        tileSize = EditorGUILayout.FloatField(new GUIContent("Tile size (m)", "The surface is cut into tiles this big, so only what you see is drawn."), tileSize);
        addColliders = EditorGUILayout.Toggle(new GUIContent("Colliders", "The car drives on the road surface, and the route line and lamp pools find it."), addColliders);
        fillIslandsUpTo = EditorGUILayout.FloatField(new GUIContent("Fill holes up to (m²)", "Small gaps left between roads that meet at sharp angles are filled with asphalt. 0 = off."), fillIslandsUpTo);
        fillSliversUnder = EditorGUILayout.FloatField(new GUIContent("Fill slivers thinner than (m)", "Long thin strips of grass between two roads are filled too, whatever their length. 0 = off."), fillSliversUnder);
        joinParallel = EditorGUILayout.FloatField(new GUIContent("Join parallel roads closer than (m)", "The two sides of a dual carriageway: the gap between them becomes asphalt with a solid line down the middle. 0 = off."), joinParallel);
        pushTerrainDown = EditorGUILayout.Toggle(new GUIContent("Push terrain under the road", "Lowers the terrain a few centimetres under the road surface (only there), so it can never poke through. Changes the terrain."), pushTerrainDown);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Markings", EditorStyles.boldLabel);
        minMarkingWidth = EditorGUILayout.FloatField(new GUIContent("Min width for markings (m)", "Narrower streets (old town) get no lines at all."), minMarkingWidth);
        minCentreWidthOneway = EditorGUILayout.FloatField(new GUIContent("One-way: lane line from width (m)", "One-way roads wider than this get a dashed line between their two lanes."), minCentreWidthOneway);
        dashPeriod = EditorGUILayout.FloatField(new GUIContent("Dash pattern length (m)", "One dash + one gap. The shader's Dash Length sets how much of it is painted."), dashPeriod);
        deadEndClip = EditorGUILayout.FloatField(new GUIContent("Centre line stops before dead end (m)", ""), deadEndClip);
        zebraCrossings = EditorGUILayout.Toggle(new GUIContent("Zebra crossings", "On every arm of a junction, a little before it."), zebraCrossings);
        zebraOnlyInTown = EditorGUILayout.Toggle(new GUIContent("  Only in town", "Only where there are buildings near the road."), zebraOnlyInTown);
        zebraWidth = EditorGUILayout.FloatField(new GUIContent("  Zebra width (m)", "How long the crossing is, along the road."), zebraWidth);
        zebraGap = EditorGUILayout.FloatField(new GUIContent("  Gap before the junction (m)", ""), zebraGap);

        EditorGUILayout.Space();
        if (GUILayout.Button("Build road meshes", GUILayout.Height(30))) Run(Build);
        if (GUILayout.Button("Remove road meshes", GUILayout.Height(22))) Run(RemoveAll);
        EditorGUILayout.HelpBox("Run the Terrain Builder and the Road Builder first. After rebuilding either of them, run this again, then the Lamp Builder.", MessageType.Info);
        EditorGUILayout.EndScrollView();
    }

    void Run(Action action)
    {
        try { action(); }
        catch (Exception e) { Debug.LogError("RoadMeshBuilder failed: " + e); }
        finally { EditorUtility.ClearProgressBar(); }
    }

    // ---------------------------------------------------------------- loading

    bool Load()
    {
        if (config == null) { Debug.LogError("Assign the WorldConfig first."); return false; }
        string full = Path.GetFullPath(osmJsonPath);
        if (!File.Exists(full)) { Debug.LogError("OSM JSON not found: " + full); return false; }
        data = JsonUtility.FromJson<OsmWorldData>(File.ReadAllText(full));
        if (data == null || data.roads == null) { Debug.LogError("The OSM JSON is empty or unreadable."); return false; }

        GameObject root = GameObject.Find("World");
        if (root == null) { Debug.LogError("No 'World' object in the scene. Run the Terrain Builder first."); return false; }

        chunks = new Dictionary<Vector2Int, ChunkInfo>();
        float cs = config.chunkSize;
        foreach (var t in root.GetComponentsInChildren<Terrain>())
        {
            Vector3 p = t.transform.position;
            var key = new Vector2Int(Mathf.RoundToInt(p.x / cs), Mathf.RoundToInt(p.z / cs));
            chunks[key] = new ChunkInfo { terrain = t, td = t.terrainData, ox = p.x, oz = p.z, baseY = p.y, sizeY = t.terrainData.size.y };
        }
        if (chunks.Count == 0) { Debug.LogError("No terrain chunks found under 'World'."); return false; }
        return true;
    }

    Material GetMaterial()
    {
        Shader sh = Shader.Find("RacerTN/Road");
        if (sh == null) throw new Exception("Shader RacerTN/Road not found. Put Road.shader in Assets/Shaders.");
        if (roadMaterial != null && roadMaterial.shader == sh) return roadMaterial;
        if (roadMaterial != null) Debug.LogWarning("The road material does not use RacerTN/Road, so M_Road is used instead.");

        var mat = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if (mat == null)
        {
            if (!AssetDatabase.IsValidFolder("Assets/Game/Materials")) AssetDatabase.CreateFolder("Assets/Game", "Materials");
            mat = new Material(sh);
            AssetDatabase.CreateAsset(mat, MaterialPath);
        }
        else if (mat.shader != sh) mat.shader = sh;
        roadMaterial = mat;
        return mat;
    }

    static long Key(Vector2 p) { return ((long)Mathf.RoundToInt(p.x * 100f) << 32) | (uint)Mathf.RoundToInt(p.y * 100f); }
    static long Cell(int a, int b) { return ((long)a << 32) | (uint)b; }

    // ---------------------------------------------------------------- build

    void Build()
    {
        if (!Load()) return;
        Material mat = GetMaterial();
        RoadShaper.Prepare(data);

        GameObject root = GameObject.Find("World");
        RemoveOld(root);

        EditorUtility.DisplayProgressBar("Road Mesh Builder", "Joining roads...", 0.02f);
        CollectWays();
        FindJunctionsAndLinks();
        BuildChains();
        BuildSegments();

        if (!AssetDatabase.IsValidFolder(ChunkFolder)) AssetDatabase.CreateFolder("Assets/Game", "Chunks");

        int tiles = 0; long verts = 0, tris = 0;
        int chunkNo = 0;
        foreach (var kv in chunks)
        {
            BuildChunk(root.transform, kv.Key, kv.Value, mat, chunkNo, chunks.Count, ref tiles, ref verts, ref tris);
            chunkNo++;
        }

        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkAllScenesDirty();
        Debug.Log("Road surface built: " + ways.Count + " OSM roads joined into " + chains.Count + " roads, " + junctions.Count + " junctions, "
                  + tiles + " tiles, " + verts + " vertices, " + tris + " triangles.\nNow run the Lamp Builder again so the lamps sit on the new surface.");
    }

    // The asphalt roads that get a surface
    void CollectWays()
    {
        ways = new List<Way>();
        for (int r = 0; r < data.roads.Length; r++)
        {
            OsmRoad road = data.roads[r];
            float width, shoulder; int layer;
            if (road.points == null || road.points.Length < 2) continue;
            if (!RoadBuilder.RoadSpec(road, out width, out shoulder, out layer) || road.bridge || road.tunnel) continue;
            if (layer != 3) continue;                                    // dirt tracks stay painted on the terrain

            var pts = new List<Vector2>();
            foreach (var p in road.points)
                if (pts.Count == 0 || (p - pts[pts.Count - 1]).sqrMagnitude > 0.0001f) pts.Add(p);
            if (pts.Count < 2) continue;

            ways.Add(new Way { dataIndex = r, pts = pts.ToArray(), baseHalf = width * widthScale * 0.5f, oneway = road.oneway, roundabout = road.roundabout });
        }
    }

    // Counts road arms at every point (all drivable roads, also dirt tracks), finds junctions,
    // and decides which road ends continue each other.
    void FindJunctionsAndLinks()
    {
        arms = new Dictionary<long, int>();
        endArms = new Dictionary<long, int>();
        maxHalfAt = new Dictionary<long, float>();
        for (int r = 0; r < data.roads.Length; r++)
        {
            OsmRoad road = data.roads[r];
            if (!RoadShaper.IsDrivable(road)) continue;
            float width, shoulder; int layer;
            RoadBuilder.RoadSpec(road, out width, out shoulder, out layer);
            float half = width * widthScale * 0.5f;
            int n = road.points.Length;
            for (int i = 0; i < n; i++)
            {
                long k = Key(road.points[i]);
                bool end = i == 0 || i == n - 1;
                Add(arms, k, end ? 1 : 2);
                if (end) Add(endArms, k, 1);
                float h;
                if (!maxHalfAt.TryGetValue(k, out h) || half > h) maxHalfAt[k] = half;
            }
        }

        pavedArms = new Dictionary<long, int>();
        foreach (Way wy in ways)
            for (int i = 0; i < wy.pts.Length; i++)
                Add(pavedArms, Key(wy.pts[i]), (i == 0 || i == wy.pts.Length - 1) ? 1 : 2);

        endsAt = new Dictionary<long, List<End>>();
        for (int w = 0; w < ways.Count; w++)
        {
            AddEnd(Key(ways[w].pts[0]), new End(w, 0));
            AddEnd(Key(ways[w].pts[ways[w].pts.Length - 1]), new End(w, 1));
        }

        link = new Dictionary<End, End>();
        float straight = -Mathf.Cos(35f * Mathf.Deg2Rad);
        foreach (var kv in endsAt)
        {
            int a = arms[kv.Key];
            List<End> list = kv.Value;
            if (a == 2)
            {
                // Two road pieces simply continue each other
                if (list.Count == 2 && list[0].way != list[1].way) { link[list[0]] = list[1]; link[list[1]] = list[0]; }
                continue;
            }
            // A junction. If no road passes straight through it, join the two ends that line up best.
            int through = a - endArms[kv.Key];
            if (through > 0 || list.Count < 2) continue;
            float best = straight;
            int bx = -1, by = -1;
            for (int x = 0; x < list.Count; x++)
                for (int y = x + 1; y < list.Count; y++)
                {
                    if (list[x].way == list[y].way) continue;
                    float c = Vector2.Dot(EndDir(list[x]), EndDir(list[y]));
                    if (ways[list[x].way].roundabout && ways[list[y].way].roundabout) c -= 0.5f;   // a ring continues as a ring
                    if (c < best) { best = c; bx = x; by = y; }
                }
            if (bx >= 0) { link[list[bx]] = list[by]; link[list[by]] = list[bx]; }
        }

        junctions = new List<Junction>();
        junctionGrid = new Dictionary<long, List<int>>();
        foreach (var kv in arms)
        {
            if (kv.Value < 3) continue;
            Vector2 p = new Vector2((int)(kv.Key >> 32) / 100f, (int)(uint)(kv.Key & 0xffffffffL) / 100f);
            float rad = maxHalfAt[kv.Key] * meshWidthFactor + 1.5f;
            junctions.Add(new Junction { pos = p, radius = rad });
            int idx = junctions.Count - 1;
            int x0 = Mathf.FloorToInt((p.x - rad) / JunctionCell), x1 = Mathf.FloorToInt((p.x + rad) / JunctionCell);
            int z0 = Mathf.FloorToInt((p.y - rad) / JunctionCell), z1 = Mathf.FloorToInt((p.y + rad) / JunctionCell);
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++) AddTo(junctionGrid, Cell(x, z), idx);
        }
    }

    Vector2 EndDir(End e)
    {
        Vector2[] p = ways[e.way].pts;
        Vector2 a = e.at == 0 ? p[0] : p[p.Length - 1];
        Vector2 b = e.at == 0 ? p[1] : p[p.Length - 2];
        Vector2 d = b - a;
        return d.sqrMagnitude < 1e-8f ? Vector2.up : d.normalized;
    }

    void AddEnd(long k, End e)
    {
        List<End> list;
        if (!endsAt.TryGetValue(k, out list)) { list = new List<End>(); endsAt[k] = list; }
        list.Add(e);
    }

    static void Add(Dictionary<long, int> d, long k, int v) { int o; d.TryGetValue(k, out o); d[k] = o + v; }
    static void AddTo(Dictionary<long, List<int>> d, long k, int v)
    {
        List<int> list;
        if (!d.TryGetValue(k, out list)) { list = new List<int>(); d[k] = list; }
        list.Add(v);
    }

    // Walks the links into long roads
    void BuildChains()
    {
        chains = new List<List<ChainPoint>>();
        var used = new bool[ways.Count];
        for (int w = 0; w < ways.Count; w++)
        {
            if (used[w]) continue;

            // Walk back to where this road starts
            End start = new End(w, 0);
            int guard = 0;
            End other;
            while (link.TryGetValue(start, out other) && guard++ < 100000)
            {
                if (other.way == w) break;                   // went all the way round a loop
                start = new End(other.way, 1 - other.at);
            }

            var chain = new List<ChainPoint>();
            int cw = start.way, cat = start.at;
            guard = 0;
            while (guard++ < 100000)
            {
                used[cw] = true;
                Vector2[] p = ways[cw].pts;
                int n = p.Length;
                for (int i = 0; i < n; i++)
                {
                    int idx = cat == 0 ? i : n - 1 - i;
                    if (i == 0 && chain.Count > 0) continue;   // the shared point is already there
                    chain.Add(new ChainPoint { pos = p[idx], way = cw });
                }
                End next;
                if (!link.TryGetValue(new End(cw, 1 - cat), out next) || used[next.way]) break;
                cw = next.way;
                cat = next.at;
            }
            if (chain.Count >= 2) chains.Add(chain);
        }
    }

    // Cuts every chain into short pieces with width, distance along the road and marking rules
    void BuildSegments()
    {
        chainZebras = new List<float>[chains.Count];
        for (int q = 0; q < chains.Count; q++) chainZebras[q] = new List<float>();
        chainPos = new List<Vector2>[chains.Count];
        chainSrc = new List<int>[chains.Count];
        chainT = new float[chains.Count][];
        chainEdge = new bool[chains.Count][];
        segs = new List<Seg>();
        segGrid = new Dictionary<long, List<int>>();
        var pos = new List<Vector2>();
        var src = new List<int>();

        for (int ci = 0; ci < chains.Count; ci++)
        {
            List<ChainPoint> ch = chains[ci];
            pos = new List<Vector2>(); src = new List<int>();
            Resample(ch, 1.5f, pos, src);
            chainPos[ci] = pos; chainSrc[ci] = src;
            int n = pos.Count;
            if (n < 2) continue;

            var half = new float[n];
            var t = new float[n];
            for (int i = 0; i < n; i++)
            {
                Way w = ways[src[i]];
                half[i] = RoadShaper.HalfWidth(w.dataIndex, pos[i], w.baseHalf);
                if (i > 0) t[i] = t[i - 1] + Vector2.Distance(pos[i - 1], pos[i]);
            }
            RoadShaper.Smooth(half, 3);

            // the road's own height: the ground along its centre line, smoothed so it has no bumps
            var y = new float[n];
            for (int i = 0; i < n; i++) y[i] = GroundY(pos[i]);
            RoadShaper.Smooth(y, 4);

            var edgeOk = new bool[n];
            var cenOk = new bool[n];
            for (int i = 0; i < n; i++)
            {
                Way w = ways[src[i]];
                edgeOk[i] = half[i] * 2f >= minMarkingWidth;
                cenOk[i] = edgeOk[i] && (!w.oneway || half[i] * 2f >= minCentreWidthOneway)
                           && !RoadShaper.NearDeadEnd(w.dataIndex, pos[i], deadEndClip);
                half[i] *= meshWidthFactor;
            }

            bool closed = (pos[0] - pos[n - 1]).sqrMagnitude < 0.01f;
            int a0, a1;
            arms.TryGetValue(Key(ch[0].pos), out a0);
            arms.TryGetValue(Key(ch[ch.Count - 1].pos), out a1);
            bool flatStart = !closed && a0 >= 3, flatEnd = !closed && a1 >= 3;   // ends at a junction: cut flat, not round
            chainT[ci] = t; chainEdge[ci] = edgeOk;

            for (int i = 0; i < n - 1; i++)
            {
                Vector2 d = pos[i + 1] - pos[i];
                float len = d.magnitude;
                if (len < 0.01f) continue;
                var s = new Seg
                {
                    a = pos[i], dir = d / len, len = len,
                    ha = half[i], hb = half[i + 1], ta = t[i], tb = t[i + 1], ya = y[i], yb = y[i + 1],
                    edgeA = edgeOk[i], edgeB = edgeOk[i + 1], cenA = cenOk[i], cenB = cenOk[i + 1],
                    flatA = flatStart && i == 0, flatB = flatEnd && i == n - 2,
                    chain = ci
                };
                s.reach = Mathf.Max(s.ha, s.hb) + cornerRounding + 1f;
                segs.Add(s);
                int idx = segs.Count - 1;
                Vector2 b = pos[i + 1];
                int x0 = Mathf.FloorToInt((Mathf.Min(s.a.x, b.x) - s.reach) / SegCell), x1 = Mathf.FloorToInt((Mathf.Max(s.a.x, b.x) + s.reach) / SegCell);
                int z0 = Mathf.FloorToInt((Mathf.Min(s.a.y, b.y) - s.reach) / SegCell), z1 = Mathf.FloorToInt((Mathf.Max(s.a.y, b.y) + s.reach) / SegCell);
                for (int z = z0; z <= z1; z++)
                    for (int x = x0; x <= x1; x++) AddTo(segGrid, Cell(x, z), idx);
            }
        }

        chBest = new float[chains.Count];
        chS = new float[chains.Count];
        chT = new float[chains.Count];
        chNx = new float[chains.Count];
        chNz = new float[chains.Count];
        chY = new float[chains.Count];
        chEdge = new bool[chains.Count];
        chCen = new bool[chains.Count];
        chStamp = new int[chains.Count];
        stampId = 0;

        // Zebra crossings last: they check the finished road shapes, so they never land where two roads overlap
        if (zebraCrossings)
            for (int ci = 0; ci < chains.Count; ci++)
                if (chainPos[ci] != null && chainPos[ci].Count >= 2)
                    chainZebras[ci] = PlaceZebras(ci, chains[ci], chainPos[ci], chainSrc[ci], chainT[ci], chainEdge[ci]);
    }

    // Zebra crossings: on each side of every junction this road meets, just outside the junction
    List<float> PlaceZebras(int ci, List<ChainPoint> ch, List<Vector2> pos, List<int> src, float[] t, bool[] edgeOk)
    {
        var result = new List<float>();
        int n = pos.Count;
        float total = t[n - 1];
        float along = 0f;
        for (int i = 0; i < ch.Count; i++)
        {
            if (i > 0) along += Vector2.Distance(ch[i - 1].pos, ch[i].pos);
            long k = Key(ch[i].pos);
            int a;
            if (!pavedArms.TryGetValue(k, out a) || a < 3) continue;                   // only where asphalt roads meet
            float r = maxHalfAt[k] * meshWidthFactor + 1.5f;
            for (int side = -1; side <= 1; side += 2)
            {
                float tc = along + side * (r + zebraGap + zebraWidth * 0.5f);
                if (tc < zebraWidth || tc > total - zebraWidth) continue;
                int idx = NearestIndex(t, tc);
                if (!edgeOk[idx] || ways[src[idx]].roundabout) continue;            // no crossings on narrow streets or on a roundabout ring
                if (InJunction(pos[idx])) continue;                                 // would sit inside the next junction
                if (NearOtherJunction(pos[idx], ch[i].pos)) continue;               // a big junction made of several points
                if (zebraOnlyInTown && RoadShaper.DistanceToBuilding(pos[idx]) > 20f) continue;
                if (!ZebraFits(ci, pos, idx)) continue;                              // the whole crossing must be on this road alone
                bool near = false;
                foreach (float o in result) if (Mathf.Abs(o - tc) < zebraWidth * 2f) near = true;
                if (!near) result.Add(tc);
            }
        }
        return result;
    }

    bool NearOtherJunction(Vector2 p, Vector2 own)
    {
        float reach = zebraWidth + 4f;
        foreach (var j in junctions)
        {
            if ((j.pos - own).sqrMagnitude < 0.25f) continue;
            float r = j.radius + reach;
            if ((j.pos - p).sqrMagnitude < r * r) return true;
        }
        return false;
    }

    bool ZebraFits(int ci, List<Vector2> pos, int idx)
    {
        int a = Mathf.Max(0, idx - 1), b = Mathf.Min(pos.Count - 1, idx + 1);
        Vector2 dir = (pos[b] - pos[a]).normalized;
        Vector2 nrm = new Vector2(-dir.y, dir.x);
        for (int q = -2; q <= 2; q++)
        {
            VData v = Eval(pos[idx] + nrm * (q * 1.2f));
            if (v.sdf < 0f && (v.deep != ci || v.overlap)) return false;
        }
        return true;
    }

    float GroundY(Vector2 p)
    {
        float cs = config.chunkSize;
        ChunkInfo c;
        if (!chunks.TryGetValue(new Vector2Int(Mathf.FloorToInt(p.x / cs), Mathf.FloorToInt(p.y / cs)), out c)) return 0f;
        float u = Mathf.Clamp01((p.x - c.ox) / cs), v = Mathf.Clamp01((p.y - c.oz) / cs);
        return c.td.GetInterpolatedHeight(u, v) + c.baseY;
    }

    static int NearestIndex(float[] t, float value)
    {
        int lo = 0, hi = t.Length - 1;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) / 2;
            if (t[mid] < value) lo = mid; else hi = mid;
        }
        return Mathf.Abs(t[lo] - value) < Mathf.Abs(t[hi] - value) ? lo : hi;
    }

    static void Resample(List<ChainPoint> pts, float spacing, List<Vector2> outPos, List<int> outSrc)
    {
        float carry = 0f;
        for (int i = 0; i < pts.Count - 1; i++)
        {
            Vector2 a = pts[i].pos, b = pts[i + 1].pos;
            float len = Vector2.Distance(a, b);
            if (len < 0.001f) continue;
            Vector2 dir = (b - a) / len;
            float d = carry;
            while (d < len)
            {
                outPos.Add(a + dir * d);
                outSrc.Add(pts[i + 1].way);
                d += spacing;
            }
            carry = d - len;
        }
        outPos.Add(pts[pts.Count - 1].pos);
        outSrc.Add(pts[pts.Count - 1].way);
    }

    // ---------------------------------------------------------------- the distance field

    static float SoftMin(float a, float b, float k)
    {
        float h = Mathf.Max(k - Mathf.Abs(a - b), 0f) / k;
        return Mathf.Min(a, b) - h * h * k * 0.25f;
    }

    VData Eval(Vector2 p)
    {
        var v = new VData { sdf = Big, e = -Big, s = 8f, w = 0f, m = 0f, c = 1f, sn = 0f, z = 50f, med = 8f, mv = 0f, pair = -1, deep = -1 };
        List<int> list;
        if (!segGrid.TryGetValue(Cell(Mathf.FloorToInt(p.x / SegCell), Mathf.FloorToInt(p.y / SegCell)), out list)) return v;

        stampId++;
        touched.Clear();
        foreach (int si in list)
        {
            Seg sg = segs[si];
            Vector2 ap = p - sg.a;
            float along = ap.x * sg.dir.x + ap.y * sg.dir.y;
            float perp = sg.dir.x * ap.y - sg.dir.y * ap.x;            // signed: left of the road is positive
            float tt = Mathf.Clamp01(along / sg.len);
            float cx = ap.x - sg.dir.x * tt * sg.len, cz = ap.y - sg.dir.y * tt * sg.len;
            float d = Mathf.Sqrt(cx * cx + cz * cz);
            if (d > sg.reach) continue;

            float h = Mathf.Lerp(sg.ha, sg.hb, tt);
            float sdf = d - h;
            if (along < 0f && sg.flatA) sdf = Mathf.Max(Mathf.Abs(perp) - sg.ha, -along);
            else if (along > sg.len && sg.flatB) sdf = Mathf.Max(Mathf.Abs(perp) - sg.hb, along - sg.len);

            int ch = sg.chain;
            if (chStamp[ch] != stampId)
            {
                chStamp[ch] = stampId;
                chBest[ch] = Big;
                touched.Add(ch);
            }
            if (sdf < chBest[ch])
            {
                chBest[ch] = sdf;
                chS[ch] = perp >= 0f ? d : -d;
                chT[ch] = Mathf.Lerp(sg.ta, sg.tb, tt);
                chY[ch] = Mathf.Lerp(sg.ya, sg.yb, tt);
                float inv = d > 1e-4f ? 1f / d : 0f;
                chNx[ch] = cx * inv;                                   // direction from the road to this point
                chNz[ch] = cz * inv;
                chEdge[ch] = tt < 0.5f ? sg.edgeA : sg.edgeB;
                chCen[ch] = sg.cenA && sg.cenB;
            }
        }
        if (touched.Count == 0) return v;

        float u = Big;
        int deep = -1, second = -1, insideCount = 0;
        foreach (int ch in touched)
        {
            u = u >= Big ? chBest[ch] : SoftMin(u, chBest[ch], cornerRounding);
            if (deep < 0 || chBest[ch] < chBest[deep]) { second = deep; deep = ch; }
            else if (second < 0 || chBest[ch] < chBest[second]) second = ch;
            if (chBest[ch] < -0.2f) insideCount++;
        }
        v.deep = deep;
        v.overlap = insideCount >= 2;

        // Two roads facing each other across a narrow gap (a dual carriageway): fill the gap
        bool median = false;
        float med = 0f;
        if (second >= 0 && joinParallel > 0f)
        {
            float cosA = chNx[deep] * chNx[second] + chNz[deep] * chNz[second];
            float facing = Mathf.Clamp01((-cosA - 0.5f) / 0.3f);            // 0 = side by side at 120 degrees or less, 1 = face to face
            if (facing > 0f)
            {
                float sI = chBest[deep], sJ = chBest[second];
                float bridge = Mathf.Max(sI, sJ) - joinParallel * 0.5f + (1f - facing) * joinParallel;
                u = SoftMin(u, bridge, cornerRounding);
                if (facing > 0.5f && Mathf.Max(sI, sJ) < joinParallel + 0.8f && !InJunction(p))
                {
                    median = true;
                    med = (deep < second ? sI - sJ : sJ - sI) * 0.5f;      // 0 in the middle between the two roads
                }
            }
        }

        v.sdf = u;
        v.e = -u;

        // Height: the roads' own heights, blended where roads meet (the nearer road counts more)
        float ySum = 0f, wSum = 0f;
        foreach (int ch in touched)
        {
            float extra = chBest[ch] - chBest[deep];
            if (extra > 4f) continue;
            float wgt = 1f / ((0.5f + extra) * (0.5f + extra));
            ySum += chY[ch] * wgt;
            wSum += wgt;
        }
        v.y = wSum > 0f ? ySum / wSum : chY[deep];
        v.s = Mathf.Clamp(chS[deep], -8f, 8f);
        float zb = 50f;
        foreach (float tc in chainZebras[deep]) zb = Mathf.Min(zb, Mathf.Abs(chT[deep] - tc) / (zebraWidth * 0.5f));
        v.z = v.overlap ? 50f : zb;
        v.m = chEdge[deep] ? 1f : 0f;
        v.w = (chCen[deep] && !v.overlap && Mathf.Abs(chS[deep]) < 1.5f && !InJunction(p)) ? 1f : 0f;
        float ph = chT[deep] / Mathf.Max(0.5f, dashPeriod) * Mathf.PI * 2f;
        v.c = Mathf.Cos(ph);
        v.sn = Mathf.Sin(ph);
        if (median)
        {
            v.m = 0f;                                                      // no edge lines on the joined sides
            v.z = 50f;
            v.med = Mathf.Clamp(med, -8f, 8f);                              // its own channel: never mixed with the dashes
            v.mv = Mathf.Abs(med) < 2.5f ? 1f : 0f;
            v.pair = Mathf.Min(deep, second) * 100000 + Mathf.Max(deep, second);
        }
        return v;
    }

    bool InJunction(Vector2 p)
    {
        List<int> list;
        if (!junctionGrid.TryGetValue(Cell(Mathf.FloorToInt(p.x / JunctionCell), Mathf.FloorToInt(p.y / JunctionCell)), out list)) return false;
        foreach (int j in list)
            if ((junctions[j].pos - p).sqrMagnitude < junctions[j].radius * junctions[j].radius) return true;
        return false;
    }

    bool AnySegmentNear(float x0, float z0, float x1, float z1)
    {
        for (int z = Mathf.FloorToInt(z0 / SegCell); z <= Mathf.FloorToInt(z1 / SegCell); z++)
            for (int x = Mathf.FloorToInt(x0 / SegCell); x <= Mathf.FloorToInt(x1 / SegCell); x++)
                if (segGrid.ContainsKey(Cell(x, z))) return true;
        return false;
    }

    // ---------------------------------------------------------------- mesh

    class MeshData
    {
        public readonly List<Vector3> verts = new List<Vector3>();
        public readonly List<Vector3> normals = new List<Vector3>();
        public readonly List<Vector4> marks = new List<Vector4>();
        public readonly List<Vector3> dash = new List<Vector3>();
        public readonly List<Vector2> median = new List<Vector2>();
        public readonly List<int> tris = new List<int>();
    }

    // Everything one tile needs while it is being built
    class Tile
    {
        public ChunkInfo c;
        public int i0, j0, nx, nz;           // first grid point and number of grid points
        public float g, step;                // grid size and terrain step (m)
        public float[,] heights;             // the terrain as it was (the surface follows this)
        public VData[,] grid;                // grid points with a 1-point margin: grid[i + 1, j + 1]
        public bool[,] edgeCell;             // cells on the road edge, also with a margin: edgeCell[i + 1, j + 1]
        public Dictionary<long, VData> fine = new Dictionary<long, VData>();
        public Dictionary<long, int> vmap = new Dictionary<long, int>();
        public MeshData md = new MeshData();
        public Vector3 origin;
    }

    void BuildChunk(Transform parent, Vector2Int key, ChunkInfo c, Material mat, int chunkNo, int chunkCount,
                    ref int tiles, ref long verts, ref long tris)
    {
        float cs = config.chunkSize;
        int R = c.td.heightmapResolution;
        float step = cs / (R - 1);
        int k = 1;                                                   // grid = every k-th terrain point
        while (k * 2 * step <= detail * 1.01f && (R - 1) % (k * 2) == 0) k *= 2;
        float g = step * k;
        int G = (R - 1) / k;                                         // grid cells per chunk side
        float[,] heights = c.td.GetHeights(0, 0, R, R);                 // the terrain as it is: the surface follows this
        float[,] pushed = pushTerrainDown ? (float[,])heights.Clone() : null;   // the terrain we write back
        bool changed = false;

        int tilesPerSide = Mathf.Max(1, Mathf.CeilToInt(cs / Mathf.Max(10f, tileSize)));
        int cellsPerTile = Mathf.CeilToInt(G / (float)tilesPerSide);

        for (int tz = 0; tz < tilesPerSide; tz++)
            for (int tx = 0; tx < tilesPerSide; tx++)
            {
                int i0 = tx * cellsPerTile, i1 = Mathf.Min(G, i0 + cellsPerTile);
                int j0 = tz * cellsPerTile, j1 = Mathf.Min(G, j0 + cellsPerTile);
                if (i1 <= i0 || j1 <= j0) continue;
                float wx0 = c.ox + i0 * g, wz0 = c.oz + j0 * g, wx1 = c.ox + i1 * g, wz1 = c.oz + j1 * g;
                if (!AnySegmentNear(wx0 - g, wz0 - g, wx1 + g, wz1 + g)) continue;

                float prog = (chunkNo + (tz * tilesPerSide + tx) / (float)(tilesPerSide * tilesPerSide)) / chunkCount;
                EditorUtility.DisplayProgressBar("Road Mesh Builder", "Chunk " + key.x + "," + key.y + "  tile " + tx + "," + tz, 0.05f + 0.93f * prog);

                var T = new Tile { c = c, i0 = i0, j0 = j0, nx = i1 - i0 + 1, nz = j1 - j0 + 1, g = g, step = step, heights = heights };
                T.origin = new Vector3(wx0, 0f, wz0);

                // 1) distance field on the grid points, with a margin of one point all round
                T.grid = new VData[T.nx + 2, T.nz + 2];
                bool any = false;
                for (int j = -1; j <= T.nz; j++)
                    for (int i = -1; i <= T.nx; i++)
                    {
                        VData v = Eval(new Vector2(c.ox + (i0 + i) * g, c.oz + (j0 + j) * g));
                        T.grid[i + 1, j + 1] = v;
                        if (v.sdf < 0f && i >= 0 && j >= 0 && i < T.nx && j < T.nz) any = true;
                    }
                if (!any) continue;
                if (fillIslandsUpTo > 0f || fillSliversUnder > 0f) FillSmallHoles(T.grid, T.nx + 2, T.nz + 2, g);
                KeepLinesOnOneRoad(T.grid, T.nx + 2, T.nz + 2);

                // 2) which cells are on the road edge (those get 4 smaller cells, for smooth edges)
                T.edgeCell = new bool[T.nx + 1, T.nz + 1];
                for (int j = -1; j < T.nz; j++)
                    for (int i = -1; i < T.nx; i++)
                    {
                        int ins = 0;
                        if (G1(T, i, j).sdf < 0f) ins++;
                        if (G1(T, i + 1, j).sdf < 0f) ins++;
                        if (G1(T, i, j + 1).sdf < 0f) ins++;
                        if (G1(T, i + 1, j + 1).sdf < 0f) ins++;
                        T.edgeCell[i + 1, j + 1] = ins > 0 && ins < 4;
                    }

                // 3) the surface
                for (int j = 0; j < T.nz - 1; j++)
                    for (int i = 0; i < T.nx - 1; i++)
                    {
                        if (T.edgeCell[i + 1, j + 1])
                        {
                            for (int b = 0; b < 2; b++)
                                for (int a = 0; a < 2; a++) MarchCell(T, 2 * i + a, 2 * j + b);
                        }
                        else if (G1(T, i, j).sdf < 0f)
                        {
                            FullCell(T, i, j);
                        }
                    }
                MeshData md = T.md;
                if (md.tris.Count == 0) continue;
                if (pushed != null) changed |= PushTerrain(T, k, pushed);

                string name = "Roads_" + key.x + "_" + key.y + "_" + tx + "_" + tz;
                var mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
                mesh.SetVertices(md.verts);
                mesh.SetNormals(md.normals);
                mesh.SetUVs(1, md.marks);
                mesh.SetUVs(2, md.dash);
                mesh.SetUVs(3, md.median);
                mesh.SetTriangles(md.tris, 0);
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();

                string path = ChunkFolder + "/" + name + ".asset";
                AssetDatabase.DeleteAsset(path);
                AssetDatabase.CreateAsset(mesh, path);

                var go = new GameObject(name);
                go.transform.SetParent(parent, false);
                go.transform.position = T.origin;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = true;
                mr.lightProbeUsage = LightProbeUsage.Off;
                if (addColliders) go.AddComponent<MeshCollider>().sharedMesh = mesh;

                tiles++;
                verts += md.verts.Count;
                tris += md.tris.Count / 3;
            }

        if (changed)
        {
            c.td.SetHeights(0, 0, pushed);
            EditorUtility.SetDirty(c.td);
            c.terrain.Flush();
        }
    }

    static VData G1(Tile T, int i, int j) { return T.grid[i + 1, j + 1]; }

    // A line is drawn from values blended between neighbouring points. If two neighbours belong to different roads,
    // the blend makes fake strokes and dots. So a point next to a point of another road may not carry a line.
    static void KeepLinesOnOneRoad(VData[,] grid, int nx, int nz)
    {
        var noLine = new bool[nx, nz];
        var noMed = new bool[nx, nz];
        for (int j = 0; j < nz; j++)
            for (int i = 0; i < nx; i++)
            {
                VData v = grid[i, j];
                for (int b = Mathf.Max(0, j - 1); b <= Mathf.Min(nz - 1, j + 1); b++)
                    for (int a = Mathf.Max(0, i - 1); a <= Mathf.Min(nx - 1, i + 1); a++)
                    {
                        VData o = grid[a, b];
                        if (o.sdf >= 0f) continue;
                        if (o.deep != v.deep) noLine[i, j] = true;
                        if (o.mv > 0f && o.pair != v.pair) noMed[i, j] = true;
                    }
            }
        for (int j = 0; j < nz; j++)
            for (int i = 0; i < nx; i++)
            {
                if (!noLine[i, j] && !noMed[i, j]) continue;
                VData v = grid[i, j];
                if (noLine[i, j]) { v.w = 0f; v.z = 50f; }
                if (noMed[i, j]) v.mv = 0f;
                grid[i, j] = v;
            }
    }

    static long FineKey(int fi, int fj, int type) { return (((long)(fi + 8) << 32) | (uint)(fj + 8)) * 3 + type; }

    // Values at a point of the fine grid (half the grid size). Even/even points are the normal grid points.
    VData Fine(Tile T, int fi, int fj)
    {
        if ((fi & 1) == 0 && (fj & 1) == 0) return G1(T, fi / 2, fj / 2);
        long key = FineKey(fi, fj, 0);
        VData v;
        if (!T.fine.TryGetValue(key, out v))
        {
            v = Eval(FinePos(T, fi, fj));
            int ci0 = fi >> 1, cj0 = fj >> 1;                      // the coarse cell this point is in (or on the edge of)
            for (int b = 0; b <= 1; b++)
                for (int a = 0; a <= 1; a++)
                {
                    int gi = Mathf.Clamp(ci0 + a, -1, T.nx), gj = Mathf.Clamp(cj0 + b, -1, T.nz);
                    VData o = G1(T, gi, gj);
                    if (o.sdf >= 0f) continue;
                    if (o.deep != v.deep) { v.w = 0f; v.z = 50f; }
                    if (o.pair >= 0 && v.pair >= 0 && o.pair != v.pair) v.mv = 0f;
                }
            T.fine[key] = v;
        }
        return v;
    }

    static Vector2 FinePos(Tile T, int fi, int fj)
    {
        float h = T.g * 0.5f;
        return new Vector2(T.c.ox + T.i0 * T.g + fi * h, T.c.oz + T.j0 * T.g + fj * h);
    }

    // A cell fully inside the road. Where a neighbour was split into 4, its edge point is added here too, so no crack.
    void FullCell(Tile T, int i, int j)
    {
        var poly = new List<int>(8);
        poly.Add(FineVertex(T, 2 * i, 2 * j));
        if (T.edgeCell[i + 1, j]) poly.Add(FineVertex(T, 2 * i + 1, 2 * j));               // neighbour below
        poly.Add(FineVertex(T, 2 * i + 2, 2 * j));
        if (T.edgeCell[i + 2, j + 1]) poly.Add(FineVertex(T, 2 * i + 2, 2 * j + 1));       // neighbour right
        poly.Add(FineVertex(T, 2 * i + 2, 2 * j + 2));
        if (T.edgeCell[i + 1, j + 2]) poly.Add(FineVertex(T, 2 * i + 1, 2 * j + 2));       // neighbour above
        poly.Add(FineVertex(T, 2 * i, 2 * j + 2));
        if (T.edgeCell[i, j + 1]) poly.Add(FineVertex(T, 2 * i, 2 * j + 1));               // neighbour left
        Fan(T, poly);
    }

    // One small cell on the road edge, cut along the edge (marching squares)
    void MarchCell(Tile T, int fi, int fj)
    {
        int[] pi = { fi, fi + 1, fi + 1, fi };
        int[] pj = { fj, fj, fj + 1, fj + 1 };
        var vals = new VData[4];
        bool anyIn = false, allIn = true;
        for (int q = 0; q < 4; q++)
        {
            vals[q] = Fine(T, pi[q], pj[q]);
            bool inside = vals[q].sdf < 0f;
            anyIn |= inside; allIn &= inside;
        }
        if (!anyIn) return;

        var poly = new List<int>(8);
        for (int q = 0; q < 4; q++)
        {
            int qb = (q + 1) & 3;
            if (vals[q].sdf < 0f) poly.Add(FineVertex(T, pi[q], pj[q]));
            if (!allIn && (vals[q].sdf < 0f) != (vals[qb].sdf < 0f))
                poly.Add(FineCrossing(T, pi[q], pj[q], pi[qb], pj[qb], vals[q], vals[qb]));
        }
        Fan(T, poly);
    }

    // The points all lie on the cell border in order, so the polygon is convex: a fan works
    static void Fan(Tile T, List<int> poly)
    {
        for (int q = 1; q < poly.Count - 1; q++)
        {
            T.md.tris.Add(poly[0]); T.md.tris.Add(poly[q + 1]); T.md.tris.Add(poly[q]);   // clockwise from above = facing up
        }
    }

    // A point of the surface on a fine-grid point: on the terrain, lifted a few centimetres
    int FineVertex(Tile T, int fi, int fj)
    {
        long key = FineKey(fi, fj, 0);
        int idx;
        if (T.vmap.TryGetValue(key, out idx)) return idx;
        VData v = Fine(T, fi, fj);
        Vector2 p = FinePos(T, fi, fj);
        float y = v.y + LiftAt(Mathf.Max(0f, v.e));
        AddVertex(T, p, y, v, v.e);
        idx = T.md.verts.Count - 1;
        T.vmap[key] = idx;
        return idx;
    }

    // A point on the road edge, between an inside and an outside fine-grid point
    int FineCrossing(Tile T, int ia, int ja, int ib, int jb, VData va, VData vb)
    {
        int type = ja == jb ? 1 : 2;
        long key = FineKey(Mathf.Min(ia, ib), Mathf.Min(ja, jb), type);
        int idx;
        if (T.vmap.TryGetValue(key, out idx)) return idx;
        float t = Mathf.Clamp(va.sdf / (va.sdf - vb.sdf), 0.02f, 0.98f);
        Vector2 p = Vector2.Lerp(FinePos(T, ia, ja), FinePos(T, ib, jb), t);
        VData vi = va.sdf < 0f ? va : vb;               // the inside point gives the line values
        VData vo = va.sdf < 0f ? vb : va;
        float yo = vo.sdf < Big * 0.5f ? vo.y : vi.y;
        float y = Mathf.Lerp(va.sdf < 0f ? vi.y : yo, va.sdf < 0f ? yo : vi.y, t) + LiftAt(0f);
        AddVertex(T, p, y, vi, 0f);
        idx = T.md.verts.Count - 1;
        T.vmap[key] = idx;
        return idx;
    }

    void AddVertex(Tile T, Vector2 p, float y, VData v, float e)
    {
        T.md.verts.Add(new Vector3(p.x, y, p.y) - T.origin);
        int hi = Mathf.Clamp(Mathf.RoundToInt((p.x - T.c.ox) / T.step), 0, T.heights.GetLength(1) - 1);
        int hj = Mathf.Clamp(Mathf.RoundToInt((p.y - T.c.oz) / T.step), 0, T.heights.GetLength(0) - 1);
        T.md.normals.Add(Vector3.up);                    // replaced by the surface's own normals once the tile is done
        T.md.marks.Add(new Vector4(e, v.s, v.w, v.m));
        T.md.dash.Add(new Vector3(v.c, v.sn, v.z));
        T.md.median.Add(new Vector2(v.med, v.mv));
    }

    // Flattens the terrain wherever it sticks up through the road, down to the road's height (the surface itself sits a few
    // centimetres higher). Terrain already below the road is never touched, so building again never digs anything out.
    bool PushTerrain(Tile T, int k, float[,] pushed)
    {
        bool changed = false;
        ChunkInfo c = T.c;
        for (int j = 0; j < T.nz - 1; j++)
            for (int i = 0; i < T.nx - 1; i++)
            {
                VData v00 = G1(T, i, j), v10 = G1(T, i + 1, j), v01 = G1(T, i, j + 1), v11 = G1(T, i + 1, j + 1);
                if (v00.sdf >= 0f && v10.sdf >= 0f && v01.sdf >= 0f && v11.sdf >= 0f) continue;
                if (v00.sdf >= Big * 0.5f || v10.sdf >= Big * 0.5f || v01.sdf >= Big * 0.5f || v11.sdf >= Big * 0.5f) continue;

                int hi0 = (T.i0 + i) * k, hj0 = (T.j0 + j) * k;
                for (int b = 0; b <= k; b++)
                    for (int a = 0; a <= k; a++)
                    {
                        float fu = a / (float)k, fv = b / (float)k;
                        float sdf = Mathf.Lerp(Mathf.Lerp(v00.sdf, v10.sdf, fu), Mathf.Lerp(v01.sdf, v11.sdf, fu), fv);
                        if (sdf > -0.1f) continue;
                        // flatten only what sticks up above the road, down to the road's own height: never deeper,
                        // so building again and again can never dig the ground out
                        float roadY = Mathf.Lerp(Mathf.Lerp(v00.y, v10.y, fu), Mathf.Lerp(v01.y, v11.y, fu), fv);
                        float target = (roadY - c.baseY) / c.sizeY;
                        if (pushed[hj0 + b, hi0 + a] > target) { pushed[hj0 + b, hi0 + a] = target; changed = true; }
                    }
            }
        return changed;
    }

    // Gaps enclosed by road on all sides (and not touching the tile border) that are small get filled with plain asphalt.
    // The points around them lose their edge lines, so no painted outline is left behind.
    void FillSmallHoles(VData[,] grid, int nx, int nz, float g)
    {
        var seen = new bool[nx, nz];
        var comp = new List<int>();
        var stack = new Stack<int>();
        int maxCells = Mathf.Max(1, Mathf.FloorToInt(fillIslandsUpTo / (g * g)));
        for (int j0 = 0; j0 < nz; j0++)
            for (int i0 = 0; i0 < nx; i0++)
            {
                if (seen[i0, j0] || grid[i0, j0].sdf < 0f) continue;
                comp.Clear();
                bool border = false;
                float widest = 0f;
                stack.Push(j0 * nx + i0);
                seen[i0, j0] = true;
                while (stack.Count > 0)
                {
                    int id = stack.Pop();
                    int i = id % nx, j = id / nx;
                    comp.Add(id);
                    widest = Mathf.Max(widest, grid[i, j].sdf);
                    if (i == 0 || j == 0 || i == nx - 1 || j == nz - 1) border = true;
                    for (int d = 0; d < 4; d++)
                    {
                        int a = i + (d == 0 ? 1 : d == 1 ? -1 : 0), b = j + (d == 2 ? 1 : d == 3 ? -1 : 0);
                        if (a < 0 || b < 0 || a >= nx || b >= nz || seen[a, b] || grid[a, b].sdf < 0f) continue;
                        seen[a, b] = true;
                        stack.Push(b * nx + a);
                    }
                }
                bool small = !border && comp.Count <= maxCells && fillIslandsUpTo > 0f;
                bool sliver = widest < fillSliversUnder * 0.5f;                 // the middle of the strip is this close to a road
                if (!small && !sliver) continue;

                foreach (int id in comp)
                {
                    int i = id % nx, j = id / nx;
                    for (int b = Mathf.Max(0, j - 1); b <= Mathf.Min(nz - 1, j + 1); b++)
                        for (int a = Mathf.Max(0, i - 1); a <= Mathf.Min(nx - 1, i + 1); a++)
                        {
                            VData nb = grid[a, b];
                            nb.m = 0f;
                            nb.w = 0f;
                            grid[a, b] = nb;
                        }
                }
                foreach (int id in comp)
                {
                    int i = id % nx, j = id / nx;
                    VData v = grid[i, j];
                    v.sdf = -0.3f;
                    v.e = 1.5f;
                    v.m = 0f; v.w = 0f; v.z = 50f;
                    grid[i, j] = v;
                }
            }
    }

    float LiftAt(float e)
    {
        return edgeLift + (lift - edgeLift) * Mathf.Clamp01(e / 0.6f);
    }

    static float HeightAt(float[,] h, ChunkInfo c, float x, float z, float step)
    {
        int R = h.GetLength(0);
        float fx = Mathf.Clamp((x - c.ox) / step, 0f, R - 1.001f), fz = Mathf.Clamp((z - c.oz) / step, 0f, R - 1.001f);
        int i = (int)fx, j = (int)fz;
        float u = fx - i, v = fz - j;
        float a = Mathf.Lerp(h[j, i], h[j, i + 1], u), b = Mathf.Lerp(h[j + 1, i], h[j + 1, i + 1], u);
        return Mathf.Lerp(a, b, v) * c.sizeY + c.baseY;
    }

    static Vector3 TerrainNormal(float[,] h, int i, int j, float step, float sizeY)
    {
        int R = h.GetLength(0);
        int il = Mathf.Max(0, i - 1), ir = Mathf.Min(R - 1, i + 1), jd = Mathf.Max(0, j - 1), ju = Mathf.Min(R - 1, j + 1);
        float dx = (h[j, ir] - h[j, il]) * sizeY / ((ir - il) * step);
        float dz = (h[ju, i] - h[jd, i]) * sizeY / ((ju - jd) * step);
        return new Vector3(-dx, 1f, -dz).normalized;
    }

    // ---------------------------------------------------------------- cleanup

    void RemoveAll()
    {
        GameObject root = GameObject.Find("World");
        if (root == null) { Debug.LogWarning("No 'World' object found."); return; }
        RemoveOld(root);
        EditorSceneManager.MarkAllScenesDirty();
    }

    static void RemoveOld(GameObject root)
    {
        for (int i = root.transform.childCount - 1; i >= 0; i--)
        {
            Transform t = root.transform.GetChild(i);
            if (t.name.StartsWith("Roads_")) DestroyImmediate(t.gameObject);
        }
        if (AssetDatabase.IsValidFolder(ChunkFolder))
            foreach (string guid in AssetDatabase.FindAssets("Roads_", new[] { ChunkFolder }))
            {
                string p = AssetDatabase.GUIDToAssetPath(guid);
                if (Path.GetFileName(p).StartsWith("Roads_")) AssetDatabase.DeleteAsset(p);
            }
    }
}
