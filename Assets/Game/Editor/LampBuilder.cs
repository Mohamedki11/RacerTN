using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

// Editor tool: places street lamps along the wide asphalt roads of the OSM data.
// Cheap by design: every lamp is just a few flat boxes merged into ONE mesh per chunk, plus a second mesh with
// a soft light pool on the road. No real lights here: the StreetLampSystem script handles those at night.
// Grounding: poles stand on the LOWEST ground under their four corners and go a bit into it, and the light pool
// is a small draped grid that follows the real road / terrain surface (found with rays), so nothing floats.
// Colliders: each chunk gets one simple collider mesh with just the poles, so cars hit them.
// Order: 1) Terrain Builder  2) Road Builder  3) Road Mesh Builder  4) Building Builder  5) Lamp Builder  6) Tree Builder
public class LampBuilder : EditorWindow
{
    const string ChunkFolder = "Assets/Game/Chunks";
    const string MaterialFolder = "Assets/Game/Materials/Lamps";
    const float RoadCell = 16f, BuildCell = 32f, LampCell = 16f;

    class ChunkInfo
    {
        public TerrainData td;
        public float ox, oz, baseY;
    }

    struct RoadPoint
    {
        public Vector2 pos;
        public float halfWidth;
    }

    class BuildInfo
    {
        public Vector2[] pts;
        public float minX, maxX, minZ, maxZ;
    }

    class MD
    {
        public List<Vector3> verts = new List<Vector3>();
        public List<Vector3> normals = new List<Vector3>();
        public List<Vector2> uvs = new List<Vector2>();
        public List<int>[] tris;
        public MD(int subs)
        {
            tris = new List<int>[subs];
            for (int i = 0; i < subs; i++) tris[i] = new List<int>();
        }
    }

    [SerializeField] WorldConfig config;
    [SerializeField] string osmJsonPath = "Assets/Game/RawData/SidiBouSaid/osm_world.json";

    [SerializeField] float spacing = 35f;             // meters between lamps along a road (they alternate sides)
    [SerializeField] float minRoadWidth = 6.5f;       // only wide roads get lamps
    [SerializeField] float sideOffset = 1.3f;         // meters beside the road edge
    [SerializeField] float minLampDistance = 14f;     // no two lamps closer than this
    [SerializeField] float poleHeight = 6.5f;
    [SerializeField] float armLength = 1.6f;
    [SerializeField] float poolRadius = 3.8f;
    [SerializeField] float buildingClearance = 1.5f;
    [SerializeField] float roadWidthScale = 1.2f;     // keep equal to the Road Builder value
    [SerializeField] int maxLamps = 700;              // safety limit
    [SerializeField] int seed = 1;
    [SerializeField] float poleSink = 1f;             // how far the pole goes into the ground (hides gaps on slopes)
    [SerializeField] float poolLift = 0.08f;          // light pool height above the road surface
    [SerializeField] bool addColliders = true;
    [SerializeField] float colliderThickness = 0.3f;  // a bit thicker than the pole, so fast cars don't pass through

    Dictionary<Vector2Int, ChunkInfo> chunks;
    OsmWorldData data;
    Dictionary<long, List<RoadPoint>> roadGrid;
    List<BuildInfo> buildings;
    Dictionary<long, List<int>> buildGrid;
    Dictionary<long, List<Vector2>> lampGrid;
    Vector2 scroll;

    [MenuItem("RacerTN/Lamp Builder")]
    static void Open() { GetWindow<LampBuilder>("Lamp Builder"); }

    void OnGUI()
    {
        scroll = EditorGUILayout.BeginScrollView(scroll);
        config = (WorldConfig)EditorGUILayout.ObjectField("World Config", config, typeof(WorldConfig), false);
        osmJsonPath = EditorGUILayout.TextField("OSM JSON", osmJsonPath);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Where", EditorStyles.boldLabel);
        spacing = EditorGUILayout.FloatField("Spacing along the road (m)", spacing);
        minRoadWidth = EditorGUILayout.FloatField("Only roads at least this wide (m)", minRoadWidth);
        sideOffset = EditorGUILayout.FloatField("Distance beside the road edge (m)", sideOffset);
        minLampDistance = EditorGUILayout.FloatField("Min distance between lamps (m)", minLampDistance);
        buildingClearance = EditorGUILayout.FloatField("Building clearance (m)", buildingClearance);
        roadWidthScale = EditorGUILayout.FloatField("Road width scale", roadWidthScale);
        maxLamps = EditorGUILayout.IntField("Maximum lamps", maxLamps);
        seed = EditorGUILayout.IntField("Seed", seed);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Look", EditorStyles.boldLabel);
        poleHeight = EditorGUILayout.FloatField("Pole height (m)", poleHeight);
        armLength = EditorGUILayout.FloatField("Arm length (m)", armLength);
        poolRadius = EditorGUILayout.FloatField("Light pool radius (m)", poolRadius);
        poleSink = EditorGUILayout.FloatField("Pole depth into the ground (m)", poleSink);
        poolLift = EditorGUILayout.FloatField("Light pool above the road (m)", poolLift);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Physics", EditorStyles.boldLabel);
        addColliders = EditorGUILayout.Toggle("Poles have colliders", addColliders);
        colliderThickness = EditorGUILayout.FloatField("Collider thickness (m)", colliderThickness);

        EditorGUILayout.Space();
        if (GUILayout.Button("Build street lamps", GUILayout.Height(30))) Run(Build);
        if (GUILayout.Button("Remove street lamps", GUILayout.Height(22))) Run(RemoveAll);
        EditorGUILayout.HelpBox("Run after the Building Builder. Needs the StreetLampSystem script (the tool adds it to a 'StreetLamps' object). Run it again after you rebuild the terrain or the roads, so the lamps sit on the new ground.", MessageType.Info);
        EditorGUILayout.EndScrollView();
    }

    void Run(Action action)
    {
        try { action(); }
        catch (Exception e) { Debug.LogError("LampBuilder failed: " + e); }
        finally { EditorUtility.ClearProgressBar(); }
    }

    // ---------------------------------------------------------------- loading

    bool Load()
    {
        if (config == null) { Debug.LogError("Assign the WorldConfig first."); return false; }
        string full = Path.GetFullPath(osmJsonPath);
        if (!File.Exists(full)) { Debug.LogError("OSM JSON not found: " + full); return false; }
        data = JsonUtility.FromJson<OsmWorldData>(File.ReadAllText(full));
        if (data == null || data.roads == null || data.buildings == null) { Debug.LogError("The OSM JSON is empty or unreadable."); return false; }

        GameObject root = GameObject.Find("World");
        if (root == null) { Debug.LogError("No 'World' object in the scene. Run the Terrain Builder first."); return false; }

        chunks = new Dictionary<Vector2Int, ChunkInfo>();
        float cs = config.chunkSize;
        foreach (var t in root.GetComponentsInChildren<Terrain>())
        {
            Vector3 p = t.transform.position;
            var key = new Vector2Int(Mathf.RoundToInt(p.x / cs), Mathf.RoundToInt(p.z / cs));
            chunks[key] = new ChunkInfo { td = t.terrainData, ox = p.x, oz = p.z, baseY = p.y };
        }
        if (chunks.Count == 0) { Debug.LogError("No terrain chunks found under 'World'."); return false; }
        return true;
    }

    bool Sample(float x, float z, out float h, out float steep, out Vector2Int key)
    {
        float cs = config.chunkSize;
        key = new Vector2Int(Mathf.FloorToInt(x / cs), Mathf.FloorToInt(z / cs));
        ChunkInfo c;
        if (!chunks.TryGetValue(key, out c)) { h = 0f; steep = 0f; return false; }
        float u = Mathf.Clamp01((x - c.ox) / cs), v = Mathf.Clamp01((z - c.oz) / cs);
        h = c.td.GetInterpolatedHeight(u, v) + c.baseY;
        steep = c.td.GetSteepness(u, v);
        return true;
    }

    static long Key(int a, int b) { return ((long)a << 32) | (uint)b; }

    // Height of what is really there (road mesh or terrain). The ray starts just above the terrain,
    // so tree tops are ignored, and anything with a Rigidbody (cars) or a trigger is skipped.
    float GroundAt(float x, float z, float fallback)
    {
        float th, steep; Vector2Int k;
        if (!Sample(x, z, out th, out steep, out k)) th = fallback;
        float best = float.MinValue;
        var hits = Physics.RaycastAll(new Vector3(x, th + 1.5f, z), Vector3.down, 4f, ~0, QueryTriggerInteraction.Ignore);
        foreach (var h in hits)
        {
            if (h.collider.attachedRigidbody != null) continue;
            if (h.point.y > best) best = h.point.y;
        }
        return best > float.MinValue ? Mathf.Max(best, th) : th;
    }

    void BuildTables()
    {
        roadGrid = new Dictionary<long, List<RoadPoint>>();
        var tmp = new List<Vector2>();
        foreach (var road in data.roads)
        {
            float width, shoulder; int layer;
            if (!RoadBuilder.RoadSpec(road, out width, out shoulder, out layer) || road.bridge || road.tunnel) continue;
            float half = width * roadWidthScale * 0.5f;
            tmp.Clear();
            Resample(road.points, 2f, tmp);
            foreach (var p in tmp)
            {
                long k = Key(Mathf.FloorToInt(p.x / RoadCell), Mathf.FloorToInt(p.y / RoadCell));
                List<RoadPoint> list;
                if (!roadGrid.TryGetValue(k, out list)) { list = new List<RoadPoint>(); roadGrid[k] = list; }
                list.Add(new RoadPoint { pos = p, halfWidth = half });
            }
        }

        buildings = new List<BuildInfo>();
        buildGrid = new Dictionary<long, List<int>>();
        foreach (var b in data.buildings)
        {
            if (b.footprint == null || b.footprint.Length < 3) continue;
            var info = new BuildInfo { pts = b.footprint, minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue };
            foreach (var p in b.footprint)
            {
                info.minX = Mathf.Min(info.minX, p.x); info.maxX = Mathf.Max(info.maxX, p.x);
                info.minZ = Mathf.Min(info.minZ, p.y); info.maxZ = Mathf.Max(info.maxZ, p.y);
            }
            info.minX -= buildingClearance; info.maxX += buildingClearance;
            info.minZ -= buildingClearance; info.maxZ += buildingClearance;
            buildings.Add(info);

            int idx = buildings.Count - 1;
            for (int gz = Mathf.FloorToInt(info.minZ / BuildCell); gz <= Mathf.FloorToInt(info.maxZ / BuildCell); gz++)
                for (int gx = Mathf.FloorToInt(info.minX / BuildCell); gx <= Mathf.FloorToInt(info.maxX / BuildCell); gx++)
                {
                    List<int> list;
                    long k = Key(gx, gz);
                    if (!buildGrid.TryGetValue(k, out list)) { list = new List<int>(); buildGrid[k] = list; }
                    list.Add(idx);
                }
        }
        lampGrid = new Dictionary<long, List<Vector2>>();
    }

    // ---------------------------------------------------------------- tests

    static bool Inside(float x, float z, Vector2[] p)
    {
        bool inside = false;
        for (int i = 0, j = p.Length - 1; i < p.Length; j = i++)
        {
            if ((p[i].y > z) != (p[j].y > z) &&
                x < (p[j].x - p[i].x) * (z - p[i].y) / (p[j].y - p[i].y) + p[i].x)
                inside = !inside;
        }
        return inside;
    }

    static float DistToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float len2 = ab.sqrMagnitude;
        float t = len2 < 1e-8f ? 0f : Mathf.Clamp01(Vector2.Dot(p - a, ab) / len2);
        return Vector2.Distance(p, a + ab * t);
    }

    bool NearBuilding(Vector2 p)
    {
        List<int> list;
        if (!buildGrid.TryGetValue(Key(Mathf.FloorToInt(p.x / BuildCell), Mathf.FloorToInt(p.y / BuildCell)), out list)) return false;
        foreach (int i in list)
        {
            BuildInfo b = buildings[i];
            if (p.x < b.minX || p.x > b.maxX || p.y < b.minZ || p.y > b.maxZ) continue;
            if (Inside(p.x, p.y, b.pts)) return true;
            for (int k = 0; k < b.pts.Length; k++)
                if (DistToSegment(p, b.pts[k], b.pts[(k + 1) % b.pts.Length]) < buildingClearance) return true;
        }
        return false;
    }

    bool OnAnyRoad(Vector2 p, float margin)
    {
        int gx = Mathf.FloorToInt(p.x / RoadCell), gz = Mathf.FloorToInt(p.y / RoadCell);
        for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
            {
                List<RoadPoint> list;
                if (!roadGrid.TryGetValue(Key(gx + dx, gz + dz), out list)) continue;
                foreach (var rp in list)
                    if (Vector2.Distance(rp.pos, p) < rp.halfWidth + margin) return true;
            }
        return false;
    }

    bool TooCloseToLamp(Vector2 p)
    {
        int gx = Mathf.FloorToInt(p.x / LampCell), gz = Mathf.FloorToInt(p.y / LampCell);
        for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
            {
                List<Vector2> list;
                if (!lampGrid.TryGetValue(Key(gx + dx, gz + dz), out list)) continue;
                foreach (var q in list) if (Vector2.Distance(q, p) < minLampDistance) return true;
            }
        return false;
    }

    // ---------------------------------------------------------------- build

    void Build()
    {
        if (!Load()) return;
        Material metal, glow, pool;
        EnsureMaterials(out metal, out glow, out pool);

        GameObject root = GameObject.Find("World");
        RemoveOld(root);
        Physics.SyncTransforms();          // so the rays see the scene as it is now
        BuildTables();

        float cs = config.chunkSize;
        var poleMeshes = new Dictionary<Vector2Int, MD>();
        var poolMeshes = new Dictionary<Vector2Int, MD>();
        var colMeshes = new Dictionary<Vector2Int, MD>();
        var bulbs = new List<Vector3>();
        var pts = new List<Vector2>();
        int skippedBuilding = 0, skippedClose = 0, skippedOther = 0;

        for (int r = 0; r < data.roads.Length && bulbs.Count < maxLamps; r++)
        {
            if (r % 50 == 0)
                EditorUtility.DisplayProgressBar("Lamp Builder", "Road " + r + " of " + data.roads.Length, r / (float)data.roads.Length);

            OsmRoad road = data.roads[r];
            float width, shoulder; int layer;
            if (!RoadBuilder.RoadSpec(road, out width, out shoulder, out layer) || road.bridge || road.tunnel) continue;
            if (layer != 3 || width < minRoadWidth) continue;          // only real asphalt roads
            float offset = width * roadWidthScale * 0.5f + sideOffset;

            pts.Clear();
            Resample(road.points, spacing, pts);
            int side = (r % 2 == 0) ? 1 : -1;
            for (int i = 0; i < pts.Count && bulbs.Count < maxLamps; i++)
            {
                Vector2 a = pts[Mathf.Max(0, i - 1)], b = pts[Mathf.Min(pts.Count - 1, i + 1)];
                Vector2 dir = b - a;
                if (dir.sqrMagnitude < 0.01f) continue;
                dir.Normalize();
                Vector2 nrm = new Vector2(-dir.y, dir.x);
                side = -side;                                            // lamps alternate sides
                Vector2 pos = pts[i] + nrm * side * offset;
                Vector2 toRoad = -nrm * side;

                float h, steep; Vector2Int key;
                if (!Sample(pos.x, pos.y, out h, out steep, out key) || h < 1.5f || steep > 40f) { skippedOther++; continue; }
                if (NearBuilding(pos)) { skippedBuilding++; continue; }
                if (OnAnyRoad(pos, 0.6f)) { skippedOther++; continue; }
                if (TooCloseToLamp(pos)) { skippedClose++; continue; }

                long lk = Key(Mathf.FloorToInt(pos.x / LampCell), Mathf.FloorToInt(pos.y / LampCell));
                List<Vector2> ll;
                if (!lampGrid.TryGetValue(lk, out ll)) { ll = new List<Vector2>(); lampGrid[lk] = ll; }
                ll.Add(pos);

                MD pm, qm, cm;
                if (!poleMeshes.TryGetValue(key, out pm)) { pm = new MD(2); poleMeshes[key] = pm; }
                if (!poolMeshes.TryGetValue(key, out qm)) { qm = new MD(1); poolMeshes[key] = qm; }
                if (!colMeshes.TryGetValue(key, out cm)) { cm = new MD(1); colMeshes[key] = cm; }
                Vector3 origin = new Vector3(key.x * cs, 0f, key.y * cs);
                bulbs.Add(AddLamp(pm, qm, cm, pos, h, new Vector3(toRoad.x, 0f, toRoad.y), origin));
            }
        }

        if (!AssetDatabase.IsValidFolder(ChunkFolder)) AssetDatabase.CreateFolder("Assets/Game", "Chunks");
        foreach (var kv in poleMeshes)
        {
            string name = "Lamps_" + kv.Key.x + "_" + kv.Key.y;
            GameObject go = MakeObject(root.transform, name, kv.Value, kv.Key, cs, new[] { metal, glow });
            if (addColliders)
            {
                var mc = go.AddComponent<MeshCollider>();
                mc.sharedMesh = SaveMesh("LampColliders_" + kv.Key.x + "_" + kv.Key.y, colMeshes[kv.Key]);
            }
        }
        foreach (var kv in poolMeshes) MakeObject(root.transform, "LampPools_" + kv.Key.x + "_" + kv.Key.y, kv.Value, kv.Key, cs, new[] { pool });

        // The runtime system, with the lamp positions it needs for the real lights
        GameObject sys = GameObject.Find("StreetLamps");
        if (sys == null) { sys = new GameObject("StreetLamps"); Undo.RegisterCreatedObjectUndo(sys, "Create StreetLamps"); }
        var sls = sys.GetComponent<StreetLampSystem>();
        if (sls == null) sls = sys.AddComponent<StreetLampSystem>();
        sls.bulbPositions = bulbs.ToArray();
        EditorUtility.SetDirty(sls);

        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkAllScenesDirty();
        Debug.Log("Street lamps built: " + bulbs.Count + " lamps in " + poleMeshes.Count + " chunk meshes.\n"
                  + "Skipped: " + skippedBuilding + " too near buildings, " + skippedClose + " too close to another lamp, " + skippedOther + " on slopes, water or other roads.\n"
                  + "At night the lamps glow and the 'StreetLamps' object gives the nearest few a real light. Tick 'Always On' there to test.");
    }

    // One lamp: pole, arm, housing and glowing bulb as boxes, plus a soft light pool draped on the road,
    // plus a simple box in the collider mesh. Returns the bulb position.
    Vector3 AddLamp(MD poles, MD pools, MD cols, Vector2 pos, float terrainH, Vector3 toRoad, Vector3 origin)
    {
        // Stand on the lowest ground under the pole's corners, so no corner floats on a slope
        float g = GroundAt(pos.x, pos.y, terrainH);
        float low = g;
        const float r = 0.25f;
        low = Mathf.Min(low, GroundAt(pos.x - r, pos.y - r, terrainH));
        low = Mathf.Min(low, GroundAt(pos.x + r, pos.y - r, terrainH));
        low = Mathf.Min(low, GroundAt(pos.x - r, pos.y + r, terrainH));
        low = Mathf.Min(low, GroundAt(pos.x + r, pos.y + r, terrainH));

        Vector3 basePos = new Vector3(pos.x, g, pos.y);
        Quaternion rot = Quaternion.LookRotation(toRoad, Vector3.up);
        Vector3 top = basePos + Vector3.up * (poleHeight - 0.1f);
        Vector3 head = top + toRoad * (armLength - 0.1f);

        float bottom = low - poleSink;
        float poleLen = top.y + 0.05f - bottom;
        Vector3 poleCenter = new Vector3(pos.x, bottom + poleLen * 0.5f, pos.y);
        Box(poles, 0, poleCenter, Quaternion.identity, new Vector3(0.16f, poleLen, 0.16f), origin);                                                  // pole
        Box(poles, 0, top + toRoad * (armLength * 0.5f), rot, new Vector3(0.1f, 0.1f, armLength), origin);                                            // arm
        Box(poles, 0, head, rot, new Vector3(0.38f, 0.14f, 0.7f), origin);                                                                           // housing
        Box(poles, 1, head + Vector3.down * 0.08f, rot, new Vector3(0.3f, 0.05f, 0.55f), origin);                                                    // glowing bulb

        // Collider: just the pole, from the ground up to 4 m (cars can't reach higher)
        float colTop = g + 4f;
        Box(cols, 0, new Vector3(pos.x, (bottom + colTop) * 0.5f, pos.y), Quaternion.identity,
            new Vector3(colliderThickness, colTop - bottom, colliderThickness), origin);

        DrapedPool(pools, new Vector2(head.x, head.z), g, origin);
        return head + Vector3.down * 0.2f;
    }

    // The light pool as a small grid whose points each sit on the real surface below them
    void DrapedPool(MD md, Vector2 c, float fallbackH, Vector3 origin)
    {
        const int G = 6;                       // 6 x 6 squares, enough to follow a curb or a cambered road
        float R = poolRadius;
        int start = md.verts.Count;
        for (int j = 0; j <= G; j++)
            for (int i = 0; i <= G; i++)
            {
                float u = i / (float)G, v = j / (float)G;
                float x = c.x + (u * 2f - 1f) * R, z = c.y + (v * 2f - 1f) * R;
                float y = GroundAt(x, z, fallbackH) + poolLift;
                md.verts.Add(new Vector3(x, y, z) - origin);
                md.normals.Add(Vector3.up);
                md.uvs.Add(new Vector2(u, v));
            }
        List<int> t = md.tris[0];
        for (int j = 0; j < G; j++)
            for (int i = 0; i < G; i++)
            {
                int a = start + j * (G + 1) + i, b = a + 1, up = a + G + 1, upR = up + 1;
                t.Add(a); t.Add(up); t.Add(b);              // same winding as Quad (faces up)
                t.Add(b); t.Add(up); t.Add(upR);
            }
    }

    static Mesh SaveMesh(string name, MD md)
    {
        var mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
        mesh.SetVertices(md.verts);
        mesh.SetNormals(md.normals);
        mesh.SetUVs(0, md.uvs);
        mesh.subMeshCount = md.tris.Length;
        for (int s = 0; s < md.tris.Length; s++) mesh.SetTriangles(md.tris[s], s);
        mesh.RecalculateBounds();

        string path = ChunkFolder + "/" + name + ".asset";
        AssetDatabase.DeleteAsset(path);
        AssetDatabase.CreateAsset(mesh, path);
        return mesh;
    }

    GameObject MakeObject(Transform parent, string name, MD md, Vector2Int key, float cs, Material[] mats)
    {
        Mesh mesh = SaveMesh(name, md);

        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.position = new Vector3(key.x * cs, 0f, key.y * cs);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterials = mats;
        mr.shadowCastingMode = ShadowCastingMode.Off;                    // no shadows: cheaper
        mr.lightProbeUsage = LightProbeUsage.Off;
        mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
        if (name.StartsWith("LampPools_")) mr.receiveShadows = false;
        return go;
    }

    // ---------------------------------------------------------------- mesh helpers

    static void Quad(MD md, int sub, Vector3 bl, Vector3 br, Vector3 tl, Vector3 tr, Vector3 n, Vector3 origin)
    {
        int i = md.verts.Count;
        md.verts.Add(bl - origin); md.verts.Add(br - origin); md.verts.Add(tl - origin); md.verts.Add(tr - origin);
        for (int k = 0; k < 4; k++) md.normals.Add(n);
        md.uvs.Add(new Vector2(0, 0)); md.uvs.Add(new Vector2(1, 0)); md.uvs.Add(new Vector2(0, 1)); md.uvs.Add(new Vector2(1, 1));
        List<int> t = md.tris[sub];
        t.Add(i); t.Add(i + 2); t.Add(i + 1);          // clockwise seen from outside = front face in Unity
        t.Add(i + 1); t.Add(i + 2); t.Add(i + 3);
    }

    static void Box(MD md, int sub, Vector3 center, Quaternion rot, Vector3 size, Vector3 origin)
    {
        Vector3 hs = size * 0.5f;
        Face(md, sub, center, rot, hs, 0, 1f, 1, origin);
        Face(md, sub, center, rot, hs, 0, -1f, 1, origin);
        Face(md, sub, center, rot, hs, 1, 1f, 2, origin);
        Face(md, sub, center, rot, hs, 1, -1f, 2, origin);
        Face(md, sub, center, rot, hs, 2, 1f, 1, origin);
        Face(md, sub, center, rot, hs, 2, -1f, 1, origin);
    }

    // One side of a box. nAxis = which local axis the face points along (0 x, 1 y, 2 z), uAxis = which axis is "up" on that face.
    static void Face(MD md, int sub, Vector3 c, Quaternion rot, Vector3 hs, int nAxis, float nSign, int uAxis, Vector3 origin)
    {
        Vector3[] ax = { rot * Vector3.right, rot * Vector3.up, rot * Vector3.forward };
        Vector3 n = ax[nAxis] * nSign;
        Vector3 u = ax[uAxis];
        Vector3 r = Vector3.Cross(n, u);
        int rAxis = 3 - nAxis - uAxis;
        float hr = hs[rAxis], hu = hs[uAxis], hn = hs[nAxis];
        Vector3 fc = c + n * hn;
        Quad(md, sub, fc - r * hr - u * hu, fc + r * hr - u * hu, fc - r * hr + u * hu, fc + r * hr + u * hu, n, origin);
    }

    static void Resample(Vector2[] pts, float spacing, List<Vector2> output)
    {
        float carry = 0f;
        for (int i = 0; i < pts.Length - 1; i++)
        {
            Vector2 a = pts[i], b = pts[i + 1];
            float len = Vector2.Distance(a, b);
            if (len < 0.001f) continue;
            Vector2 dir = (b - a) / len;
            float d = carry;
            while (d < len)
            {
                output.Add(a + dir * d);
                d += spacing;
            }
            carry = d - len;
        }
        output.Add(pts[pts.Length - 1]);
    }

    // ---------------------------------------------------------------- cleanup

    void RemoveAll()
    {
        GameObject root = GameObject.Find("World");
        if (root != null) RemoveOld(root);
        var sys = GameObject.Find("StreetLamps");
        if (sys != null)
        {
            var sls = sys.GetComponent<StreetLampSystem>();
            if (sls != null) { sls.bulbPositions = new Vector3[0]; EditorUtility.SetDirty(sls); }
        }
        EditorSceneManager.MarkAllScenesDirty();
    }

    static void RemoveOld(GameObject root)
    {
        for (int i = root.transform.childCount - 1; i >= 0; i--)
        {
            Transform t = root.transform.GetChild(i);
            if (t.name.StartsWith("Lamps_") || t.name.StartsWith("LampPools_")) DestroyImmediate(t.gameObject);
        }
    }

    // ---------------------------------------------------------------- materials

    void EnsureMaterials(out Material metal, out Material glow, out Material pool)
    {
        if (!AssetDatabase.IsValidFolder("Assets/Game/Materials")) AssetDatabase.CreateFolder("Assets/Game", "Materials");
        if (!AssetDatabase.IsValidFolder(MaterialFolder)) AssetDatabase.CreateFolder("Assets/Game/Materials", "Lamps");

        metal = MakeMat("M_Lamp_Metal", "Universal Render Pipeline/Lit", new Color(0.14f, 0.14f, 0.16f), null);
        metal.SetFloat("_Smoothness", 0.35f);
        glow = MakeMat("M_Lamp_Glow", "Universal Render Pipeline/Unlit", new Color(0.2f, 0.18f, 0.15f), null);
        pool = MakeMat("M_Lamp_Pool", "Sprites/Default", new Color(1f, 0.72f, 0.38f, 0.4f), MakePoolTexture());
        AssetDatabase.SaveAssets();
    }

    static Material MakeMat(string name, string shader, Color color, Texture tex)
    {
        string path = MaterialFolder + "/" + name + ".mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            Shader sh = Shader.Find(shader);
            if (sh == null) throw new Exception("Shader not found: " + shader);
            mat = new Material(sh);
            AssetDatabase.CreateAsset(mat, path);
        }
        mat.color = color;
        if (tex != null) mat.mainTexture = tex;
        EditorUtility.SetDirty(mat);
        return mat;
    }

    // A soft round spot, white in the middle fading to nothing at the edge
    static Texture2D MakePoolTexture()
    {
        string path = MaterialFolder + "/T_LampPool.png";
        if (!File.Exists(Path.GetFullPath(path)))
        {
            const int N = 64;
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false);
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float dx = (x + 0.5f) / N * 2f - 1f, dy = (y + 0.5f) / N * 2f - 1f;
                    float a = Mathf.SmoothStep(0f, 1f, 1f - Mathf.Sqrt(dx * dx + dy * dy));
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a * a));
                }
            File.WriteAllBytes(Path.GetFullPath(path), tex.EncodeToPNG());
            DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path);
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer != null)
            {
                importer.alphaIsTransparency = true;
                importer.mipmapEnabled = false;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.SaveAndReimport();
            }
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }
}
