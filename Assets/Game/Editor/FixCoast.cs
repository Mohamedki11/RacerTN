using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// RacerTN -> Fix The Coast. Nothing is rebuilt: the ground, the road, the houses and the lamps move together.
///  - roads and harbour walls that are under water come out of it, on a rocky bank
///  - small islands and sandbanks sink, pools of sea water on the land are filled
/// 1. Look first: draws a map before / after and changes nothing.   2. Fix.   3. Undo: everything back as it was.
/// Run it again after Build terrain or Build roads. Needs CoastMath.cs next to it (both in Assets/Game/Editor).
/// </summary>
public class FixCoast : EditorWindow
{
    [SerializeField] string osmJsonPath = "Assets/Game/RawData/SidiBouSaid/osm_world.json";
    [SerializeField] float roadLevel = 1f, keepIsland = 6000f, fillPool = 5000f;
    [SerializeField] bool harbour = true;

    const string Backup = "CoastBackup/coast.bin";       // next to Assets, not inside
    const int Sand = 0, Rock = 2, Paving = 4;                        // layer order of the Terrain Builder

    string report = "";
    Texture2D before, after;
    Vector2 scroll;

    [MenuItem("RacerTN/Fix The Coast")]
    static void Open() { GetWindow<FixCoast>("Fix The Coast").minSize = new Vector2(560, 560); }

    void OnGUI()
    {
        scroll = EditorGUILayout.BeginScrollView(scroll);
        roadLevel = EditorGUILayout.Slider(new GUIContent("Roads above the sea (m)", "No road is lower than this."), roadLevel, 0.6f, 3f);
        keepIsland = EditorGUILayout.Slider(new GUIContent("Sink islands smaller than (m2)", "Islands with a road or a house always stay."), keepIsland, 0f, 60000f);
        fillPool = EditorGUILayout.Slider(new GUIContent("Fill pools smaller than (m2)"), fillPool, 0f, 30000f);
        harbour = EditorGUILayout.Toggle(new GUIContent("Lift the harbour paths too", "The thin line that goes out into the sea on the map."), harbour);

        GUI.enabled = !Application.isPlaying;
        if (GUILayout.Button("1.  Look first (changes nothing)", GUILayout.Height(32))) Later(() => Work(false));
        if (GUILayout.Button("2.  Fix the coast", GUILayout.Height(32))) Later(() => Work(true));
        GUI.enabled = !Application.isPlaying && File.Exists(Backup);
        if (GUILayout.Button("3.  Undo (everything back as it was)", GUILayout.Height(26))) Later(() => { var w = World.Load(); if (w != null) report = Restore(w) ? "Everything is back as it was." : Stale; });
        GUI.enabled = true;

        if (report.Length > 0) EditorGUILayout.HelpBox(report, MessageType.Info);
        if (before != null && after != null)
        {
            float w = (position.width - 30f) * 0.5f;
            Rect r = GUILayoutUtility.GetRect(position.width - 20f, w + 20f);
            GUI.Label(new Rect(r.x, r.y, w, 18f), "Now", EditorStyles.boldLabel);
            GUI.Label(new Rect(r.x + w + 8f, r.y, w, 18f), "After", EditorStyles.boldLabel);
            GUI.DrawTexture(new Rect(r.x, r.y + 20f, w, w), before, ScaleMode.ScaleToFit);
            GUI.DrawTexture(new Rect(r.x + w + 8f, r.y + 20f, w, w), after, ScaleMode.ScaleToFit);
        }
        EditorGUILayout.EndScrollView();
    }

    const string Stale = "The terrain or the roads were built again after the fix, so the old copy doesn't fit any more. Nothing was changed. You can press Fix again.";

    void Later(Action a)
    {
        EditorApplication.delayCall += () =>
        {
            try { a(); }
            catch (Exception e) { report = "It stopped with an error, send this to Claude:\n" + e.Message; Debug.LogException(e); }
            finally { EditorUtility.ClearProgressBar(); if (this != null) Repaint(); }
        };
    }

    static void Bar(string s, float f) { EditorUtility.DisplayProgressBar("Fix The Coast", s, f); }

    // ---------------------------------------------------------------- the map as one grid

    class Chunk { public Terrain terrain; public TerrainData td; public int ci, cj; public float baseY; }

    class World
    {
        public Transform root;
        public List<Chunk> chunks = new List<Chunk>();
        public int res, n;               // points per chunk side, points of the whole map per side
        public float x0, z0, step, sea;

        public static World Load()
        {
            var go = GameObject.Find("World");
            if (go == null) throw new Exception("No 'World' object. Open the map scene first.");
            var w = new World { root = go.transform, x0 = float.MaxValue, z0 = float.MaxValue };
            var list = go.GetComponentsInChildren<Terrain>(true);
            if (list.Length == 0) throw new Exception("No terrain under 'World'.");
            foreach (var t in list) { w.x0 = Mathf.Min(w.x0, t.transform.position.x); w.z0 = Mathf.Min(w.z0, t.transform.position.z); }
            float side = list[0].terrainData.size.x;
            w.res = list[0].terrainData.heightmapResolution;
            int across = 1;
            foreach (var t in list)
            {
                var c = new Chunk { terrain = t, td = t.terrainData, baseY = t.transform.position.y };
                if (c.td.heightmapResolution != w.res || Mathf.Abs(c.td.size.x - side) > 0.01f) throw new Exception("The terrain pieces don't have the same size.");
                c.ci = Mathf.RoundToInt((t.transform.position.x - w.x0) / side);
                c.cj = Mathf.RoundToInt((t.transform.position.z - w.z0) / side);
                across = Mathf.Max(across, Mathf.Max(c.ci, c.cj) + 1);
                w.chunks.Add(c);
            }
            w.step = side / (w.res - 1);
            w.n = across * (w.res - 1) + 1;
            w.sea = FindSea(go.transform);
            return w;
        }

        static float FindSea(Transform world)
        {
            foreach (var r in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (r.sharedMaterial != null && r.sharedMaterial.shader != null && r.sharedMaterial.shader.name == "RacerTN/Ocean") return r.transform.position.y;
            var sea = world.Find("Sea");
            return sea != null ? sea.position.y : 0f;
        }

        public float Sample(float[] g, float x, float z)
        {
            float fx = Mathf.Clamp((x - x0) / step, 0f, n - 1.001f), fz = Mathf.Clamp((z - z0) / step, 0f, n - 1.001f);
            int i = (int)fx, j = (int)fz, k = j * n + i;
            float u = fx - i, v = fz - j;
            return Mathf.Lerp(Mathf.Lerp(g[k], g[k + 1], u), Mathf.Lerp(g[k + n], g[k + n + 1], u), v);
        }

        public int Nearest(float x, float z)
        {
            int i = Mathf.RoundToInt((x - x0) / step), j = Mathf.RoundToInt((z - z0) / step);
            return i < 0 || j < 0 || i >= n || j >= n ? -1 : j * n + i;
        }

        public float[] Ground()
        {
            var g = new float[n * n];
            for (int i = 0; i < g.Length; i++) g[i] = -28f;
            foreach (var c in chunks)
            {
                var h = c.td.GetHeights(0, 0, res, res);
                float size = c.td.size.y;
                for (int j = 0; j < res; j++)
                    for (int i = 0; i < res; i++) g[(c.cj * (res - 1) + j) * n + c.ci * (res - 1) + i] = h[j, i] * size + c.baseY - sea;
            }
            return g;
        }
    }

    static IEnumerable<MeshFilter> Meshes(World w, string start)
    {
        foreach (Transform t in w.root)
            if (t.name.StartsWith(start)) foreach (var f in t.GetComponentsInChildren<MeshFilter>(true)) if (f.sharedMesh != null) yield return f;
    }

    // ---------------------------------------------------------------- look / fix

    void Work(bool fix)
    {
        Bar("Reading the ground...", 0.05f);
        World w = World.Load();
        if (fix && File.Exists(Backup) && !Restore(w)) File.Delete(Backup);     // already fixed: start again from the original
        if (!fix && File.Exists(Backup) && Fits(w)) { report = "The coast is already fixed. To look at other numbers, press Undo first, or press Fix to use them directly."; return; }

        var a = new CoastMath.Input { n = w.n, step = w.step, ground = w.Ground(), roadLevel = roadLevel, pathLevel = roadLevel + 0.2f, keepIsland = keepIsland, fillPool = fillPool };
        int count = w.n * w.n;
        a.road = new float[count]; a.path = new bool[count]; a.building = new int[count];
        for (int i = 0; i < count; i++) { a.road[i] = float.NaN; a.building[i] = -1; }

        Bar("Reading the roads...", 0.15f);
        int roadMeshes = 0;
        foreach (var f in Meshes(w, "Roads_")) { DrawRoad(w, f, a.road); roadMeshes++; }
        if (roadMeshes == 0) throw new Exception("No road meshes under 'World'. Run the Road Mesh Builder first.");

        var data = File.Exists(osmJsonPath) ? JsonUtility.FromJson<OsmWorldData>(File.ReadAllText(osmJsonPath)) : null;
        if (data == null || data.buildings == null) throw new Exception("Map file not found: " + osmJsonPath);
        var layerOfPath = new Dictionary<int, int>();
        if (harbour && data.roads != null) DrawPaths(w, data, a, layerOfPath);
        a.buildings = data.buildings.Length;
        // only houses that were really built (the ones in the sea were left out, they need no ground)
        var built = new bool[count];
        foreach (var f in Meshes(w, "Buildings"))
        {
            var m = f.transform.localToWorldMatrix;
            foreach (var v in f.sharedMesh.vertices) { Vector3 q = m.MultiplyPoint3x4(v); int k = w.Nearest(q.x, q.z); if (k >= 0) built[k] = true; }
        }
        for (int b = 0; b < data.buildings.Length; b++)
            if (IsBuilt(w, data.buildings[b].footprint, built)) DrawHouse(w, data.buildings[b].footprint, b, a.building);

        Bar("Shaping the coast...", 0.3f);
        var o = CoastMath.Solve(a);

        Picture(w, a, o);
        report = (fix ? "Done.  " : "This is what would happen (nothing is changed yet):  ") +
                 "road out of the water: about " + (o.roadPoints * w.step * w.step / 8f).ToString("0") + " m,  islands sunk: " + o.islands + ",  pools filled: " + o.pools + ".";
        if (!fix) return;

        Apply(w, a, o, layerOfPath);
        report += "\nLast step: RacerTN > Map Baker > Bake map, so the big map shows the new coast. Then save the scene (Ctrl+S).";
        Debug.Log("Fix The Coast: " + report);
    }

    // The height of the road at every grid point it covers
    static void DrawRoad(World w, MeshFilter f, float[] road)
    {
        var verts = f.sharedMesh.vertices;
        var tris = f.sharedMesh.triangles;
        var m = f.transform.localToWorldMatrix;
        for (int i = 0; i < verts.Length; i++) verts[i] = m.MultiplyPoint3x4(verts[i]);
        for (int t = 0; t < tris.Length; t += 3)
        {
            Vector3 p = verts[tris[t]], q = verts[tris[t + 1]], r = verts[tris[t + 2]];
            float det = (q.z - r.z) * (p.x - r.x) + (r.x - q.x) * (p.z - r.z);
            if (Mathf.Abs(det) < 1e-6f) continue;
            int i0 = Mathf.Max(0, Mathf.CeilToInt((Mathf.Min(p.x, Mathf.Min(q.x, r.x)) - w.x0) / w.step - 0.001f)), i1 = Mathf.Min(w.n - 1, Mathf.FloorToInt((Mathf.Max(p.x, Mathf.Max(q.x, r.x)) - w.x0) / w.step + 0.001f));
            int j0 = Mathf.Max(0, Mathf.CeilToInt((Mathf.Min(p.z, Mathf.Min(q.z, r.z)) - w.z0) / w.step - 0.001f)), j1 = Mathf.Min(w.n - 1, Mathf.FloorToInt((Mathf.Max(p.z, Mathf.Max(q.z, r.z)) - w.z0) / w.step + 0.001f));
            for (int j = j0; j <= j1; j++)
                for (int i = i0; i <= i1; i++)
                {
                    float x = w.x0 + i * w.step, z = w.z0 + j * w.step;
                    float u = ((q.z - r.z) * (x - r.x) + (r.x - q.x) * (z - r.z)) / det, v = ((r.z - p.z) * (x - r.x) + (p.x - r.x) * (z - r.z)) / det;
                    if (u < -0.002f || v < -0.002f || u + v > 1.002f) continue;
                    road[j * w.n + i] = u * p.y + v * q.y + (1f - u - v) * r.y - 0.06f - w.sea;
                }
        }
    }

    static void DrawPaths(World w, OsmWorldData data, CoastMath.Input a, Dictionary<int, int> layerOfPath)
    {
        foreach (var road in data.roads)
        {
            float width, shoulder; int layer;
            if (road.points == null || road.bridge || road.tunnel) continue;
            if (!RoadBuilder.RoadSpec(road, out width, out shoulder, out layer))
            {
                if (road.type != "footway" && road.type != "pedestrian" && road.type != "path" && road.type != "pier") continue;
                width = 4f; layer = Paving;                  // the harbour walls are walking paths in the map data
            }
            float half = Mathf.Max(1.2f, width * 0.5f);
            for (int s = 0; s + 1 < road.points.Length; s++)
            {
                Vector2 p = road.points[s], q = road.points[s + 1], d = q - p;
                float len = Mathf.Max(0.001f, d.magnitude);
                int i0 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(p.x, q.x) - half - w.x0) / w.step)), i1 = Mathf.Min(w.n - 1, Mathf.CeilToInt((Mathf.Max(p.x, q.x) + half - w.x0) / w.step));
                int j0 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(p.y, q.y) - half - w.z0) / w.step)), j1 = Mathf.Min(w.n - 1, Mathf.CeilToInt((Mathf.Max(p.y, q.y) + half - w.z0) / w.step));
                for (int j = j0; j <= j1; j++)
                    for (int i = i0; i <= i1; i++)
                    {
                        int k = j * w.n + i;
                        if (!float.IsNaN(a.road[k])) continue;
                        var at = new Vector2(w.x0 + i * w.step, w.z0 + j * w.step);
                        float along = Mathf.Clamp01(Vector2.Dot(at - p, d) / (len * len));
                        if ((at - p - d * along).sqrMagnitude > half * half) continue;
                        a.path[k] = true;
                        layerOfPath[k] = layer;
                    }
            }
        }
    }

    static bool IsBuilt(World w, Vector2[] f, bool[] built)
    {
        if (f == null) return false;
        int corners = 0;
        foreach (var p in f) { int k = w.Nearest(p.x, p.y); if (k >= 0 && built[k]) corners++; }
        return corners * 2 >= f.Length && corners > 0;
    }

    // The ground under a house, and a little around it (balconies, steps)
    static void DrawHouse(World w, Vector2[] f, int id, int[] grid)
    {
        if (f == null || f.Length < 3) return;
        Vector2 lo = f[0], hi = f[0];
        foreach (var p in f) { lo = Vector2.Min(lo, p); hi = Vector2.Max(hi, p); }
        const float around = 1.6f;
        int i0 = Mathf.Max(0, Mathf.FloorToInt((lo.x - around - w.x0) / w.step)), i1 = Mathf.Min(w.n - 1, Mathf.CeilToInt((hi.x + around - w.x0) / w.step));
        int j0 = Mathf.Max(0, Mathf.FloorToInt((lo.y - around - w.z0) / w.step)), j1 = Mathf.Min(w.n - 1, Mathf.CeilToInt((hi.y + around - w.z0) / w.step));
        for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
            {
                var at = new Vector2(w.x0 + i * w.step, w.z0 + j * w.step);
                bool inside = false; float near = float.MaxValue;
                for (int s = 0, t = f.Length - 1; s < f.Length; t = s++)
                {
                    if ((f[s].y > at.y) != (f[t].y > at.y) && at.x < (f[t].x - f[s].x) * (at.y - f[s].y) / (f[t].y - f[s].y) + f[s].x) inside = !inside;
                    Vector2 d = f[t] - f[s];
                    float along = Mathf.Clamp01(Vector2.Dot(at - f[s], d) / Mathf.Max(0.0001f, d.sqrMagnitude));
                    near = Mathf.Min(near, (at - f[s] - d * along).sqrMagnitude);
                }
                int k = j * w.n + i;
                if (inside || near < around * around && grid[k] < 0) grid[k] = id;
            }
    }

    // ---------------------------------------------------------------- change the world

    void Apply(World w, CoastMath.Input a, CoastMath.Output o, Dictionary<int, int> layerOfPath)
    {
        int n = w.n, R = w.res;
        var house = new float[n * n];                 // how much a house on this point moves (NaN = no house)
        for (int i = 0; i < house.Length; i++) house[i] = a.building[i] >= 0 ? o.houseChange[a.building[i]] : float.NaN;

        Directory.CreateDirectory(Path.GetDirectoryName(Backup));
        string temp = Backup + ".new";
        using (var f = new BinaryWriter(File.Create(temp)))
        {
            f.Write(1); f.Write(n);
            foreach (float v in o.change) f.Write(v);
            foreach (float v in house) f.Write(v);
            f.Write(w.chunks.Count);
            for (int ci = 0; ci < w.chunks.Count; ci++)
            {
                Chunk c = w.chunks[ci];
                Bar("Ground, paint, plants...", 0.4f + 0.3f * ci / w.chunks.Count);
                f.Write(c.ci); f.Write(c.cj);
                Func<int, int, int> at = (i, j) => (c.cj * (R - 1) + j) * n + c.ci * (R - 1) + i;

                // ground
                var h = c.td.GetHeights(0, 0, R, R);
                for (int j = 0; j < R; j++)
                    for (int i = 0; i < R; i++)
                    {
                        f.Write(h[j, i]);
                        float d = o.change[at(i, j)];
                        if (d != 0f) h[j, i] = Mathf.Clamp01(h[j, i] + d / c.td.size.y);
                    }

                // paint: rocks on the new banks, sand on what sinks, the path on the harbour walls
                int A = c.td.alphamapResolution, L = c.td.alphamapLayers;
                var paint = c.td.GetAlphamaps(0, 0, A, A);
                var changed = new List<int>();
                for (int j = 0; j < A; j++)
                    for (int i = 0; i < A; i++)
                    {
                        int k = at(Mathf.Min(R - 1, i * (R - 1) / A), Mathf.Min(R - 1, j * (R - 1) / A)), layer = -1;
                        if (!float.IsNaN(a.road[k])) continue;
                        if (a.path[k]) { if (o.change[k] > 0.4f && !layerOfPath.TryGetValue(k, out layer)) layer = -1; }
                        else if (o.bank[k] && a.building[k] < 0) layer = Rock;
                        else if (o.sunk[k]) layer = Sand;
                        if (layer < 0 || layer >= L) continue;
                        changed.Add(j * A + i);
                    }
                f.Write(L); f.Write(changed.Count);
                foreach (int p in changed)
                {
                    int j = p / A, i = p % A, k = at(Mathf.Min(R - 1, i * (R - 1) / A), Mathf.Min(R - 1, j * (R - 1) / A));
                    int layer = a.path[k] ? layerOfPath[k] : o.bank[k] && a.building[k] < 0 ? Rock : Sand;
                    f.Write(p);
                    for (int l = 0; l < L; l++) { f.Write(paint[j, i, l]); paint[j, i, l] = l == layer ? 1f : 0f; }
                }

                // trees: the ones that would be in the sea disappear, the others move with the ground
                var trees = c.td.treeInstances;
                f.Write(trees.Length);
                var stay = new List<TreeInstance>(trees.Length);
                Vector3 size = c.td.size, pos = c.terrain.transform.position;
                foreach (var t0 in trees)
                {
                    var t = t0;
                    f.Write(t.position.x); f.Write(t.position.y); f.Write(t.position.z); f.Write(t.widthScale); f.Write(t.heightScale); f.Write(t.rotation); f.Write(t.prototypeIndex);
                    f.Write(t.color.r); f.Write(t.color.g); f.Write(t.color.b); f.Write(t.color.a); f.Write(t.lightmapColor.r); f.Write(t.lightmapColor.g); f.Write(t.lightmapColor.b); f.Write(t.lightmapColor.a);
                    int k = w.Nearest(pos.x + t.position.x * size.x, pos.z + t.position.z * size.z);
                    if (k >= 0 && (o.sunk[k] || o.bank[k] || a.path[k] && o.change[k] > 0.4f)) continue;
                    if (k >= 0) t.position.y += o.change[k] / size.y;
                    stay.Add(t);
                }

                // grass: none on the sunk islands, the new banks and the harbour paths
                int D = c.td.detailResolution, layers = c.td.detailPrototypes.Length;
                f.Write(D); f.Write(layers);
                for (int l = 0; l < layers; l++)
                {
                    var g = c.td.GetDetailLayer(0, 0, D, D, l);
                    var gone = new List<int>();
                    for (int j = 0; j < D; j++)
                        for (int i = 0; i < D; i++)
                        {
                            if (g[j, i] == 0) continue;
                            int k = at(Mathf.Min(R - 1, i * (R - 1) / D), Mathf.Min(R - 1, j * (R - 1) / D));
                            if (o.sunk[k] || o.bank[k] || a.path[k] && o.change[k] > 0.4f) gone.Add(j * D + i);
                        }
                    f.Write(gone.Count);
                    foreach (int p in gone) { f.Write(p); f.Write(g[p / D, p % D]); g[p / D, p % D] = 0; }
                    if (gone.Count > 0) c.td.SetDetailLayer(0, 0, l, g);
                }

                c.td.SetHeights(0, 0, h);
                if (changed.Count > 0) c.td.SetAlphamaps(0, 0, paint);
                c.td.SetTreeInstances(stay.ToArray(), false);
                EditorUtility.SetDirty(c.td);
                c.terrain.Flush();
            }
            f.Write(Check(w));                       // to know later if the terrain is still the fixed one
        }
        if (File.Exists(Backup)) File.Delete(Backup);
        File.Move(temp, Backup);

        MoveObjects(w, o.change, house, 1f);
        Finish();
    }

    // Roads, houses, lamps, trunk colliders and mission points follow the ground. sign = 1 up, -1 back.
    static void MoveObjects(World w, float[] change, float[] house, float sign)
    {
        Bar("Roads, houses, lamps...", 0.8f);
        var done = new HashSet<Mesh>();
        foreach (Transform t in w.root)
        {
            bool isHouse = t.name.StartsWith("Buildings");
            if (!isHouse && !t.name.StartsWith("Roads_") && !t.name.StartsWith("Lamp")) continue;
            foreach (var f in t.GetComponentsInChildren<MeshFilter>(true)) MoveMesh(w, f.sharedMesh, f.transform, isHouse, change, house, sign, done);
            foreach (var col in t.GetComponentsInChildren<MeshCollider>(true))
            {
                Mesh m = col.sharedMesh;
                if (m == null) continue;
                MoveMesh(w, m, col.transform, isHouse, change, house, sign, done);
                col.sharedMesh = null; col.sharedMesh = m;       // Unity has to cook the collider again
            }
        }

        var lamps = UnityEngine.Object.FindFirstObjectByType<StreetLampSystem>(FindObjectsInactive.Include);
        if (lamps != null && lamps.bulbPositions != null)
        {
            for (int i = 0; i < lamps.bulbPositions.Length; i++) lamps.bulbPositions[i].y += sign * w.Sample(change, lamps.bulbPositions[i].x, lamps.bulbPositions[i].z);
            EditorUtility.SetDirty(lamps);
        }

        var trunks = w.root.Find("TreeColliders");
        if (trunks != null)
            foreach (var cap in trunks.GetComponentsInChildren<CapsuleCollider>(true))
            {
                Vector3 p = cap.transform.TransformPoint(cap.center);
                float d = sign * w.Sample(change, p.x, p.z);
                if (d != 0f) cap.center += new Vector3(0f, d / Mathf.Max(0.001f, cap.transform.lossyScale.y), 0f);
            }

        // Missions: places first, then move, so a child doesn't move twice
        var spots = new List<Transform>();
        foreach (var p in UnityEngine.Object.FindObjectsByType<MissionPickup>(FindObjectsInactive.Include, FindObjectsSortMode.None)) spots.Add(p.transform);
        foreach (var p in UnityEngine.Object.FindObjectsByType<MissionStop>(FindObjectsInactive.Include, FindObjectsSortMode.None)) if (!spots.Contains(p.transform)) spots.Add(p.transform);
        spots.Sort((p, q) => Depth(p).CompareTo(Depth(q)));
        var target = new List<Vector3>();
        foreach (var t in spots) target.Add(t.position + Vector3.up * (w.Nearest(t.position.x, t.position.z) < 0 ? 0f : sign * w.Sample(change, t.position.x, t.position.z)));
        for (int i = 0; i < spots.Count; i++)
            if ((spots[i].position - target[i]).sqrMagnitude > 1e-6f) { spots[i].position = target[i]; EditorUtility.SetDirty(spots[i]); }
    }

    static int Depth(Transform t) { int d = 0; while (t.parent != null) { t = t.parent; d++; } return d; }

    static void MoveMesh(World w, Mesh mesh, Transform t, bool isHouse, float[] change, float[] house, float sign, HashSet<Mesh> done)
    {
        if (mesh == null || !done.Add(mesh)) return;
        var v = mesh.vertices;
        var m = t.localToWorldMatrix;
        bool moved = false;
        for (int i = 0; i < v.Length; i++)
        {
            Vector3 p = m.MultiplyPoint3x4(v[i]);
            int k = w.Nearest(p.x, p.z);
            if (k < 0) continue;
            float d = isHouse && !float.IsNaN(house[k]) ? house[k] : w.Sample(change, p.x, p.z);
            if (d == 0f) continue;
            v[i].y += sign * d / Mathf.Max(0.001f, t.lossyScale.y);
            moved = true;
        }
        if (!moved) return;
        mesh.vertices = v;
        mesh.RecalculateBounds();
        EditorUtility.SetDirty(mesh);
    }

    static void Finish()
    {
        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkAllScenesDirty();
        SceneView.RepaintAll();
    }

    // ---------------------------------------------------------------- undo

    // A number that changes when any height changes
    static double Check(World w)
    {
        double sum = 0;
        foreach (var c in w.chunks)
        {
            var h = c.td.GetHeights(0, 0, w.res, w.res);
            for (int j = 0; j < w.res; j++) for (int i = 0; i < w.res; i++) sum += h[j, i] * (1 + (i * 7 + j * 13) % 101);
        }
        return sum;
    }

    static bool Fits(World w)
    {
        using (var f = new BinaryReader(File.OpenRead(Backup)))
        {
            f.BaseStream.Seek(-8, SeekOrigin.End);
            return Math.Abs(f.ReadDouble() - Check(w)) < 1.0;
        }
    }

    static bool Restore(World w)
    {
        if (!File.Exists(Backup) || !Fits(w)) return false;
        Bar("Putting the old coast back...", 0.1f);
        float[] change, house;
        using (var f = new BinaryReader(File.OpenRead(Backup)))
        {
            f.ReadInt32();
            if (f.ReadInt32() != w.n) return false;
            change = new float[w.n * w.n]; house = new float[w.n * w.n];
            for (int i = 0; i < change.Length; i++) change[i] = f.ReadSingle();
            for (int i = 0; i < house.Length; i++) house[i] = f.ReadSingle();
            int chunks = f.ReadInt32();
            for (int q = 0; q < chunks; q++)
            {
                int ci = f.ReadInt32(), cj = f.ReadInt32();
                Chunk c = w.chunks.Find(e => e.ci == ci && e.cj == cj);
                if (c == null) return false;
                var h = new float[w.res, w.res];
                for (int j = 0; j < w.res; j++) for (int i = 0; i < w.res; i++) h[j, i] = f.ReadSingle();

                int L = f.ReadInt32(), painted = f.ReadInt32(), A = c.td.alphamapResolution;
                var paint = c.td.GetAlphamaps(0, 0, A, A);
                for (int p = 0; p < painted; p++) { int at = f.ReadInt32(); for (int l = 0; l < L; l++) paint[at / A, at % A, l] = f.ReadSingle(); }

                var trees = new TreeInstance[f.ReadInt32()];
                for (int i = 0; i < trees.Length; i++)
                {
                    var t = new TreeInstance();
                    t.position = new Vector3(f.ReadSingle(), f.ReadSingle(), f.ReadSingle());
                    t.widthScale = f.ReadSingle(); t.heightScale = f.ReadSingle(); t.rotation = f.ReadSingle(); t.prototypeIndex = f.ReadInt32();
                    t.color = new Color32(f.ReadByte(), f.ReadByte(), f.ReadByte(), f.ReadByte());
                    t.lightmapColor = new Color32(f.ReadByte(), f.ReadByte(), f.ReadByte(), f.ReadByte());
                    trees[i] = t;
                }

                int D = f.ReadInt32(), layers = f.ReadInt32();
                bool sameGrass = D == c.td.detailResolution && layers == c.td.detailPrototypes.Length;
                for (int l = 0; l < layers; l++)
                {
                    int gone = f.ReadInt32();
                    var g = gone > 0 && sameGrass ? c.td.GetDetailLayer(0, 0, D, D, l) : null;
                    for (int p = 0; p < gone; p++) { int at = f.ReadInt32(), v = f.ReadInt32(); if (g != null) g[at / D, at % D] = v; }
                    if (g != null) c.td.SetDetailLayer(0, 0, l, g);
                }

                c.td.SetHeights(0, 0, h);
                if (painted > 0) c.td.SetAlphamaps(0, 0, paint);
                c.td.SetTreeInstances(trees, false);
                EditorUtility.SetDirty(c.td);
                c.terrain.Flush();
            }
        }
        MoveObjects(w, change, house, -1f);
        File.Delete(Backup);
        Finish();
        return true;
    }

    // ---------------------------------------------------------------- the two little maps

    void Picture(World w, CoastMath.Input a, CoastMath.Output o)
    {
        // zoom on the part that changes
        int n = w.n, x0 = n, x1 = 0, y0 = n, y1 = 0;
        for (int j = 0; j < n; j += 4)
            for (int i = 0; i < n; i += 4)
                if (Mathf.Abs(o.change[j * n + i]) > 0.5f && (a.ground[j * n + i] > -1f || o.change[j * n + i] > 0.5f)) { x0 = Mathf.Min(x0, i); x1 = Mathf.Max(x1, i); y0 = Mathf.Min(y0, j); y1 = Mathf.Max(y1, j); }
        if (x1 <= x0) { x0 = y0 = 0; x1 = y1 = n - 1; }
        int side = Mathf.Min(n - 1, Mathf.Max(x1 - x0, y1 - y0) + 80);
        x0 = Mathf.Clamp((x0 + x1 - side) / 2, 0, n - 1 - side); y0 = Mathf.Clamp((y0 + y1 - side) / 2, 0, n - 1 - side);
        if (before != null) DestroyImmediate(before);
        if (after != null) DestroyImmediate(after);
        before = Draw(a, null, x0, y0, side);
        after = Draw(a, o, x0, y0, side);
    }

    static Texture2D Draw(CoastMath.Input a, CoastMath.Output o, int x0, int y0, int side)
    {
        const int S = 900;
        var px = new Color[S * S];
        Color shallow = new Color(0.35f, 0.75f, 0.72f), deep = new Color(0.04f, 0.2f, 0.36f), sand = new Color(0.85f, 0.75f, 0.52f), hill = new Color(0.45f, 0.5f, 0.3f);
        for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                int k = (y0 + y * side / (S - 1)) * a.n + x0 + x * side / (S - 1);
                bool road = !float.IsNaN(a.road[k]);
                float h = (road ? a.road[k] : a.ground[k]) + (o != null ? o.change[k] : 0f);
                Color c = h < 0f ? Color.Lerp(shallow, deep, Mathf.Sqrt(Mathf.Clamp01(-h / 25f))) : Color.Lerp(sand, hill, Mathf.Clamp01(h / 25f));
                if (o != null && o.bank[k] && h >= 0f) c = new Color(0.5f, 0.48f, 0.45f);
                if (a.building[k] >= 0) c = Color.white;
                else if (road) c = h < 0f ? new Color(0.85f, 0.15f, 0.1f) : new Color(0.15f, 0.15f, 0.17f);      // red = road under water
                else if (a.path[k]) c = h < 0f ? new Color(0.9f, 0.5f, 0.2f) : new Color(0.6f, 0.6f, 0.6f);
                px[y * S + x] = c;
            }
        var t = new Texture2D(S, S, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
        t.SetPixels(px); t.Apply();
        return t;
    }
}
