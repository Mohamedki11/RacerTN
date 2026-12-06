using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Editor tool: cuts the OSM roads into the built terrain chunks (carve + paint).
// Order: 1) Terrain Builder   2) Road Builder   3) Road Mesh Builder   4) Building Builder
// To get a clean result, rebuild the terrain first, then build the roads.
public class RoadBuilder : EditorWindow
{
    class ChunkInfo
    {
        public Terrain terrain;
        public TerrainData td;
        public float ox, oz, baseY;
    }

    struct Sample
    {
        public Vector2 pos;
        public float halfWidth, shoulder;
        public int layer;      // terrain layer used for the road surface
        public float elev;     // later replaced by the smoothed value
        public int road;       // index of the road, so neighbours on the same road can be joined
    }

    [SerializeField] WorldConfig config;
    [SerializeField] string osmJsonPath = "Assets/Game/RawData/SidiBouSaid/osm_world.json";
    [SerializeField] float spacing = 1f;          // meters between road samples
    [SerializeField] float profileRadius = 15f;   // road height = average terrain height within this distance
    [SerializeField] int profilePasses = 3;
    [SerializeField] float widthScale = 1.2f;     // 1 = real-life width (streets next to buildings get narrower, to leave a pavement)
    [SerializeField] float maxDeviation = 1f;     // the road may sit at most this many meters above or below the original ground
    [SerializeField] float slopeRun = 4f;         // sides of cuts and fills: this many meters of slope per meter of height (bigger = gentler)
    [SerializeField] float finalRadius = 6f;      // NEW: short smoothing after the limit, rounds off bumps and kinks
    [SerializeField] int finalPasses = 2;         // NEW: 0 = off (the old behaviour)
    [SerializeField] float heightGate = 3f;       // NEW: roads are only averaged with roads at a similar ground height (0 = off)

    Dictionary<Vector2Int, ChunkInfo> chunks;
    OsmWorldData data;
    Vector2 scroll;

    [MenuItem("RacerTN/Road Builder")]
    static void Open() { GetWindow<RoadBuilder>("Road Builder"); }

    void OnGUI()
    {
        scroll = EditorGUILayout.BeginScrollView(scroll);
        config = (WorldConfig)EditorGUILayout.ObjectField("World Config", config, typeof(WorldConfig), false);
        osmJsonPath = EditorGUILayout.TextField("OSM JSON", osmJsonPath);
        spacing = EditorGUILayout.FloatField(new GUIContent("Sample spacing (m)", "Meters between road points. 1 is fine."), spacing);
        profileRadius = EditorGUILayout.FloatField(new GUIContent("Smoothing radius (m)", "The road height is the average ground height this far around. Bigger = a smoother road, but it only helps where Max cut / fill does not limit it."), profileRadius);
        profilePasses = EditorGUILayout.IntField(new GUIContent("Smoothing passes", "How many times that averaging is repeated."), profilePasses);
        widthScale = EditorGUILayout.FloatField(new GUIContent("Road width scale", "1 = real width. Keep equal in the Road Mesh, Building, Lamp and Tree builders."), widthScale);
        maxDeviation = EditorGUILayout.FloatField(new GUIContent("Max cut / fill (m)", "The road may sit at most this far above or below the original ground. Bigger = smoother road, but deeper cuts and higher banks."), maxDeviation);
        slopeRun = EditorGUILayout.FloatField(new GUIContent("Side slope (m per m)", "Width of the bank beside a cut or fill. Bigger = gentler, wider banks."), slopeRun);
        finalRadius = EditorGUILayout.FloatField(new GUIContent("Final smoothing radius (m)", "A short smoothing AFTER the cut / fill limit. It removes bumps without making the road deeper."), finalRadius);
        finalPasses = EditorGUILayout.IntField(new GUIContent("Final smoothing passes", "0 = off. 2 is a good start, 4 for a very smooth road."), finalPasses);
        heightGate = EditorGUILayout.FloatField(new GUIContent("Height gate (m)", "A road point is only averaged with road points whose ground is within this many meters in height. It stops streets stacked on a hillside from pulling each other up and down. 0 = off."), heightGate);

        EditorGUILayout.Space();
        if (GUILayout.Button("Build roads", GUILayout.Height(30))) Run(Build);
        if (GUILayout.Button("Drop the Car on a main road", GUILayout.Height(24))) Run(DropCarOnRoad);
        EditorGUILayout.HelpBox("Run the Terrain Builder first. To redo the roads cleanly, rebuild the terrain, then build the roads again.", MessageType.Info);
        EditorGUILayout.EndScrollView();
    }

    void Run(Action action)
    {
        try { action(); }
        catch (Exception e) { Debug.LogError("RoadBuilder failed: " + e); }
        finally { EditorUtility.ClearProgressBar(); }
    }

    // ---------------------------------------------------------------- loading

    bool LoadChunks()
    {
        chunks = new Dictionary<Vector2Int, ChunkInfo>();
        GameObject root = GameObject.Find("World");
        if (root == null) { Debug.LogError("No 'World' object in the scene. Run the Terrain Builder first."); return false; }

        float cs = config.chunkSize;
        foreach (var t in root.GetComponentsInChildren<Terrain>())
        {
            Vector3 p = t.transform.position;
            var key = new Vector2Int(Mathf.RoundToInt(p.x / cs), Mathf.RoundToInt(p.z / cs));
            chunks[key] = new ChunkInfo { terrain = t, td = t.terrainData, ox = p.x, oz = p.z, baseY = p.y };
        }
        if (chunks.Count == 0) { Debug.LogError("No terrain chunks found under 'World'."); return false; }
        return true;
    }

    bool Load(bool needOsm)
    {
        if (config == null) { Debug.LogError("Assign the WorldConfig first."); return false; }
        if (needOsm)
        {
            string full = Path.GetFullPath(osmJsonPath);
            if (!File.Exists(full)) { Debug.LogError("OSM JSON not found: " + full); return false; }
            data = JsonUtility.FromJson<OsmWorldData>(File.ReadAllText(full));
            if (data == null || data.roads == null) { Debug.LogError("The OSM JSON is empty or unreadable."); return false; }
        }
        return LoadChunks();
    }

    // Terrain height (world meters) at a world position, or false if no chunk covers it
    bool TryHeight(float x, float z, out float h)
    {
        float cs = config.chunkSize;
        ChunkInfo c;
        if (!chunks.TryGetValue(new Vector2Int(Mathf.FloorToInt(x / cs), Mathf.FloorToInt(z / cs)), out c))
        {
            h = 0f;
            return false;
        }
        float u = Mathf.Clamp01((x - c.ox) / cs), v = Mathf.Clamp01((z - c.oz) / cs);
        h = c.td.GetInterpolatedHeight(u, v) + c.baseY;
        return true;
    }

    // ---------------------------------------------------------------- main build

    void Build()
    {
        if (!Load(true)) return;
        RoadShaper.Prepare(data);
        float cs = config.chunkSize;

        // 1) Resample the drivable roads into points, with a width that follows the buildings
        var samples = new List<Sample>();
        var tmp = new List<Vector2>();
        int usedRoads = 0, skippedRoads = 0;
        for (int r = 0; r < data.roads.Length; r++)
        {
            OsmRoad road = data.roads[r];
            float width, shoulder; int layer;
            if (!RoadSpec(road, out width, out shoulder, out layer) || road.bridge || road.tunnel)
            {
                skippedRoads++;
                continue;
            }
            width *= widthScale;
            float baseHalf = width * 0.5f;
            tmp.Clear();
            Resample(road.points, spacing, tmp);

            var hw = new float[tmp.Count];
            for (int k = 0; k < hw.Length; k++) hw[k] = RoadShaper.HalfWidth(r, tmp[k], baseHalf);
            RoadShaper.Smooth(hw, 3);

            bool any = false;
            for (int k = 0; k < tmp.Count; k++)
            {
                float hh;
                if (!TryHeight(tmp[k].x, tmp[k].y, out hh)) continue;   // outside the built chunks
                float sh = shoulder * Mathf.Clamp(hw[k] / baseHalf, 0.3f, 1f);
                samples.Add(new Sample { pos = tmp[k], halfWidth = hw[k], shoulder = sh, layer = layer, elev = hh, road = r });
                any = true;
            }
            if (any) usedRoads++;
        }
        int n = samples.Count;
        if (n == 0) { Debug.LogError("No road points fall inside the built chunks."); return; }

        // 2) Smooth the road height: average of the terrain heights of all road points nearby.
        //    Because it is a spatial average, roads that meet at a junction get the same height.
        var elev = new float[n];
        for (int i = 0; i < n; i++) elev[i] = samples[i].elev;
        elev = SpatialSmooth(samples, elev, profileRadius, profilePasses, heightGate);

        // 2b) Keep the road close to the original ground, so it never makes deep trenches or high walls.
        for (int s = 0; s < n; s++)
        {
            float dv = Mathf.Clamp(elev[s] - samples[s].elev, -maxDeviation, maxDeviation);
            elev[s] = samples[s].elev + dv;
        }

        // 2c) Where the limit above is active, the road copies the bumps of the ground. A short, light
        //     smoothing rounds those off. It averages heights that are all inside the limit, so the road
        //     does not get deeper.
        if (finalPasses > 0 && finalRadius > 0.5f) elev = SpatialSmooth(samples, elev, finalRadius, finalPasses, heightGate);

        // 2d) Any cut or fill gets a gentle slope on its sides.
        for (int s = 0; s < n; s++)
        {
            Sample sm = samples[s];
            sm.shoulder = Mathf.Max(sm.shoulder, Mathf.Abs(elev[s] - sm.elev) * slopeRun);
            samples[s] = sm;
        }


        // 3) Carve and paint every chunk
        int chunkNo = 0;
        long carved = 0;
        foreach (var kv in chunks)
        {
            EditorUtility.DisplayProgressBar("Road Builder", "Carving chunk " + kv.Key.x + ", " + kv.Key.y, 0.5f + 0.5f * chunkNo / chunks.Count);
            chunkNo++;

            ChunkInfo c = kv.Value;
            TerrainData td = c.td;
            int R = td.heightmapResolution;
            float step = cs / (R - 1);
            float sizeY = td.size.y;

            var heights = td.GetHeights(0, 0, R, R);
            var weight = new float[R, R];
            var target = new float[R, R];
            var layerMap = new byte[R, R];
            var bestScore = new float[R, R];

            // Every piece of road between two neighbouring points is carved on its own. The road height of
            // each terrain cell is interpolated between those two points. (Giving each cell the height of its
            // nearest point makes 1 m steps on a slope: that was the staircase.)
            for (int s = 0; s < n - 1; s++)
            {
                Sample sa = samples[s], sb = samples[s + 1];
                if (sa.road != sb.road) continue;
                Vector2 ab = sb.pos - sa.pos;
                float len2 = ab.sqrMagnitude;
                if (len2 < 1e-6f || len2 > 9f * spacing * spacing) continue;   // a gap (points outside the chunks)

                float outer = Mathf.Max(sa.halfWidth + sa.shoulder, sb.halfWidth + sb.shoulder);
                float minX = Mathf.Min(sa.pos.x, sb.pos.x) - outer, maxX = Mathf.Max(sa.pos.x, sb.pos.x) + outer;
                float minZ = Mathf.Min(sa.pos.y, sb.pos.y) - outer, maxZ = Mathf.Max(sa.pos.y, sb.pos.y) + outer;
                if (maxX < c.ox || minX > c.ox + cs || maxZ < c.oz || minZ > c.oz + cs) continue;

                int i0 = Mathf.Max(0, Mathf.FloorToInt((minX - c.ox) / step));
                int i1 = Mathf.Min(R - 1, Mathf.CeilToInt((maxX - c.ox) / step));
                int j0 = Mathf.Max(0, Mathf.FloorToInt((minZ - c.oz) / step));
                int j1 = Mathf.Min(R - 1, Mathf.CeilToInt((maxZ - c.oz) / step));

                for (int j = j0; j <= j1; j++)
                {
                    float pz = c.oz + j * step - sa.pos.y;
                    for (int i = i0; i <= i1; i++)
                    {
                        float px = c.ox + i * step - sa.pos.x;
                        float tt = Mathf.Clamp01((px * ab.x + pz * ab.y) / len2);   // where along this piece the cell is
                        float dx = px - ab.x * tt, dz = pz - ab.y * tt;
                        float d = Mathf.Sqrt(dx * dx + dz * dz);
                        float half = Mathf.Lerp(sa.halfWidth, sb.halfWidth, tt);
                        float shoulder = Mathf.Max(0.01f, Mathf.Lerp(sa.shoulder, sb.shoulder, tt));
                        if (d > half + shoulder) continue;

                        float w = d <= half ? 1f : 1f - Mathf.SmoothStep(0f, 1f, (d - half) / shoulder);
                        float score = w - d * 0.001f;   // highest weight wins, the nearest road breaks ties
                        if (score > bestScore[j, i])
                        {
                            bestScore[j, i] = score;
                            weight[j, i] = w;
                            target[j, i] = Mathf.Clamp01((Mathf.Lerp(elev[s], elev[s + 1], tt) - c.baseY) / sizeY);
                            layerMap[j, i] = (byte)(tt < 0.5f ? sa.layer : sb.layer);
                        }
                    }
                }
            }

            for (int j = 0; j < R; j++)
                for (int i = 0; i < R; i++)
                {
                    float w = weight[j, i];
                    if (w <= 0f) continue;
                    heights[j, i] = Mathf.Lerp(heights[j, i], target[j, i], w);
                    carved++;
                }
            td.SetHeights(0, 0, heights);

            // Paint the road surface into the alphamap, with a slightly ragged edge
            int A = td.alphamapResolution;
            float cellA = cs / A;
            var maps = td.GetAlphamaps(0, 0, A, A);
            int layers = maps.GetLength(2);
            if (layers >= 4)
            {
                for (int j = 0; j < A; j++)
                    for (int i = 0; i < A; i++)
                    {
                        float w = weight[j, i];
                        if (w <= 0f) continue;
                        float n2 = Mathf.PerlinNoise((c.ox + i * cellA) * 0.3f + 11.7f, (c.oz + j * cellA) * 0.3f + 5.3f) - 0.5f;
                        float roadW = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.45f + n2 * 0.35f, 0.9f + n2 * 0.2f, w));
                        if (roadW <= 0f) continue;
                        for (int k = 0; k < layers; k++) maps[j, i, k] *= 1f - roadW;
                        maps[j, i, layerMap[j, i]] += roadW;
                    }
                td.SetAlphamaps(0, 0, maps);
            }
            else
            {
                Debug.LogWarning("Chunk " + kv.Key + " has fewer than 4 terrain layers. Run the Terrain Builder with all 4 layers assigned.");
            }

            EditorUtility.SetDirty(td);
            var col = c.terrain.GetComponent<TerrainCollider>();
            if (col != null) col.terrainData = td;
            c.terrain.Flush();
        }

        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkAllScenesDirty();
        Debug.Log("Roads built: " + usedRoads + " roads used, " + skippedRoads + " skipped (footways, paths, bridges, tunnels), "
                  + n + " road points, " + carved + " terrain samples carved.");
    }

    // ---------------------------------------------------------------- helpers

    // Replaces each value with the average of the values of all road points within 'radius' meters, 'passes' times.
    static float[] SpatialSmooth(List<Sample> samples, float[] values, float radius, int passes, float gate)
    {
        int n = samples.Count;
        float cell = Mathf.Max(1f, radius);
        var grid = new Dictionary<long, List<int>>();
        for (int i = 0; i < n; i++)
        {
            long key = Key(Mathf.FloorToInt(samples[i].pos.x / cell), Mathf.FloorToInt(samples[i].pos.y / cell));
            List<int> list;
            if (!grid.TryGetValue(key, out list)) { list = new List<int>(); grid[key] = list; }
            list.Add(i);
        }

        float radius2 = radius * radius;
        for (int pass = 0; pass < passes; pass++)
        {
            EditorUtility.DisplayProgressBar("Road Builder", "Smoothing road heights " + (pass + 1) + "/" + passes, Mathf.Min(0.9f, 0.2f + pass * 0.1f));
            var next = new float[n];
            for (int i = 0; i < n; i++)
            {
                Vector2 p = samples[i].pos;
                float myGround = samples[i].elev;
                int gx = Mathf.FloorToInt(p.x / cell), gz = Mathf.FloorToInt(p.y / cell);
                float sum = 0f; int cnt = 0;
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        List<int> list;
                        if (!grid.TryGetValue(Key(gx + dx, gz + dz), out list)) continue;
                        foreach (int j in list)
                        {
                            if ((samples[j].pos - p).sqrMagnitude > radius2) continue;
                            if (gate > 0f && Mathf.Abs(samples[j].elev - myGround) > gate) continue;   // a road at another level: ignore
                            sum += values[j];
                            cnt++;
                        }
                    }
                next[i] = cnt > 0 ? sum / cnt : values[i];
            }
            values = next;
        }
        return values;
    }

    static long Key(int gx, int gz) { return ((long)gx << 32) | (uint)gz; }

    // Width, shoulder and surface layer by road type. Returns false for roads cars cannot use.
    public static bool RoadSpec(OsmRoad r, out float width, out float shoulder, out int layer)
    {
        layer = 3;      // 3 = asphalt, 0 = sand/dirt
        shoulder = 4f;
        switch (r.type)
        {
            case "motorway":
            case "trunk":          width = 14f; shoulder = 8f; break;
            case "motorway_link":
            case "trunk_link":     width = 8f;  shoulder = 6f; break;
            case "primary":        width = 10f; shoulder = 6f; break;
            case "primary_link":
            case "secondary_link":
            case "tertiary_link":  width = 7f;  shoulder = 5f; break;
            case "secondary":      width = 9f;  shoulder = 5f; break;
            case "tertiary":       width = 8f;  shoulder = 5f; break;
            case "unclassified":
            case "residential":    width = 6.5f; shoulder = 4f; break;
            case "living_street":  width = 5f;  shoulder = 3f; break;
            case "service":        width = 4.5f; shoulder = 3f; break;
            case "track":          width = 3.5f; shoulder = 3f; layer = 0; break;
            default:               width = 0f;  shoulder = 0f; return false;
        }
        if (r.oneway || r.roundabout)
        {
            // One direction only: one side of a dual carriageway, a slip road or a roundabout.
            // Built at full two-way width, they overlapped their twin road.
            bool main = r.type == "motorway" || r.type == "trunk" || r.type == "primary" || r.type == "secondary" || r.type == "tertiary";
            bool link = r.type.EndsWith("_link");
            if (r.lanes > 0) width = r.lanes * 3.4f;
            else if (r.roundabout) width = Mathf.Clamp(width, 5.5f, 7.5f);
            else if (main) width = 7f;
            else if (link) width = 4.5f;
            else width = Mathf.Min(width, 4.5f);
            return true;
        }
        if (r.lanes > 0) width = Mathf.Max(width, r.lanes * 3.3f);
        return true;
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

    static bool IsMainRoad(string type)
    {
        return type == "secondary" || type == "tertiary" || type == "primary" || type == "trunk" ||
               type == "residential" || type == "unclassified";
    }

    // Puts the car on the main road closest to the anchor, facing along the road
    void DropCarOnRoad()
    {
        if (!Load(true)) return;
        var car = FindAnyObjectByType<CarController>();
        if (car == null) { Debug.LogError("No CarController found in the scene."); return; }

        Vector2 anchor = new Vector2(config.anchorGameX, config.anchorGameZ);
        float best = float.MaxValue;
        Vector2 bestPos = anchor, bestDir = Vector2.up;
        bool found = false;

        foreach (var road in data.roads)
        {
            if (!IsMainRoad(road.type) || road.bridge || road.tunnel) continue;
            for (int i = 0; i < road.points.Length - 1; i++)
            {
                Vector2 a = road.points[i], b = road.points[i + 1];
                float len = Vector2.Distance(a, b);
                if (len < 12f) continue;
                Vector2 mid = (a + b) * 0.5f;
                float tmpH;
                if (!TryHeight(mid.x, mid.y, out tmpH)) continue;
                float d = (mid - anchor).sqrMagnitude;
                if (d < best) { best = d; bestPos = mid; bestDir = (b - a) / len; found = true; }
            }
        }
        if (!found) { Debug.LogError("No main road found inside the built chunks."); return; }

        float h;
        TryHeight(bestPos.x, bestPos.y, out h);
        car.transform.SetPositionAndRotation(new Vector3(bestPos.x, h + 1.5f, bestPos.y),
                                             Quaternion.LookRotation(new Vector3(bestDir.x, 0f, bestDir.y)));
        Debug.Log("Car placed on a main road at " + bestPos.x.ToString("F0") + ", " + bestPos.y.ToString("F0"));
    }
}
