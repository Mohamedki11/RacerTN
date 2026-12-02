using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// RacerTN > Map Baker. Draws the stylised map picture once: sea with depth, land with soft hill shading, parks / forests /
/// beaches, buildings with a little shadow, and roads with outlines. Then it cleans the place names and puts everything into the
/// WorldMap component in the scene (it creates the component if there is none).
/// Run it after the terrain and roads are built. Needs the terrain chunks in the open scene.
/// </summary>
public class MapBaker : EditorWindow
{
    [SerializeField] string osmJsonPath = "Assets/Game/RawData/SidiBouSaid/osm_world.json";
    [SerializeField] string outputPath = "Assets/Game/Map/WorldMap.png";
    [SerializeField] int size = 2048;
    [SerializeField] bool autoSeaLevel = true;
    [SerializeField] float seaLevel = 0.5f;
    [SerializeField] float hillShade = 1.7f;
    [SerializeField] float vividness = 1.0f;
    [SerializeField] float texture = 1.0f;
    [SerializeField] bool drawBuildings = true;

    [MenuItem("RacerTN/Map Baker")]
    static void Open() { GetWindow<MapBaker>("Map Baker"); }

    void OnGUI()
    {
        GUILayout.Label("Bake the map picture + clean place names", EditorStyles.boldLabel);
        osmJsonPath = EditorGUILayout.TextField("OSM json", osmJsonPath);
        outputPath = EditorGUILayout.TextField("Output png", outputPath);
        size = EditorGUILayout.IntPopup("Picture size", size, new[] { "1024", "2048", "4096" }, new[] { 1024, 2048, 4096 });
        autoSeaLevel = EditorGUILayout.Toggle("Find sea level automatically", autoSeaLevel);
        if (!autoSeaLevel) seaLevel = EditorGUILayout.FloatField("Sea level (height in meters)", seaLevel);
        hillShade = EditorGUILayout.Slider("Hill shading", hillShade, 0f, 4f);
        vividness = EditorGUILayout.Slider("Colour boost (vividness)", vividness, 0.5f, 1.8f);
        texture = EditorGUILayout.Slider("Ground texture (grain, fields, trees)", texture, 0f, 2f);
        drawBuildings = EditorGUILayout.Toggle("Draw buildings", drawBuildings);
        EditorGUILayout.HelpBox("Needs the terrain chunks in the open scene. Takes about 10 to 30 seconds.", MessageType.Info);
        if (GUILayout.Button("Bake map", GUILayout.Height(32))) Bake();
    }

    // ------------------------------------------------------------------ main

    void Bake()
    {
        try { BakeInner(); }
        finally { EditorUtility.ClearProgressBar(); }
    }

    void BakeInner()
    {
        if (!File.Exists(osmJsonPath)) { Debug.LogError("MapBaker: " + osmJsonPath + " not found."); return; }
        var data = JsonUtility.FromJson<OsmWorldData>(File.ReadAllText(osmJsonPath));
        var terrains = Terrain.activeTerrains;
        if (terrains == null || terrains.Length == 0) { Debug.LogError("MapBaker: no terrain in the open scene."); return; }

        // World area = all terrain chunks, made square
        Vector2 wmin = new Vector2(float.MaxValue, float.MaxValue), wmax = new Vector2(float.MinValue, float.MinValue);
        foreach (var t in terrains)
        {
            Vector3 tp = t.transform.position, ts = t.terrainData.size;
            wmin = Vector2.Min(wmin, new Vector2(tp.x, tp.z));
            wmax = Vector2.Max(wmax, new Vector2(tp.x + ts.x, tp.z + ts.z));
        }
        float span = Mathf.Max(wmax.x - wmin.x, wmax.y - wmin.y);
        wmax = wmin + new Vector2(span, span);
        int N = size;
        float mpp = span / N;                    // meters per pixel
        float sc = N / 2048f;                    // line widths are made for 2048

        float sea = autoSeaLevel ? FindSeaLevel() : seaLevel;
        Debug.Log("MapBaker: world " + wmin + " to " + wmax + ", " + mpp.ToString("0.00") + " m per pixel, sea level " + sea);

        // 1. Heights
        var h = new float[N * N];
        var land = new bool[N * N];
        for (int y = 0; y < N; y++)
        {
            if ((y & 63) == 0) EditorUtility.DisplayProgressBar("Map Baker", "Reading the terrain...", y / (float)N * 0.4f);
            float z = wmin.y + (y + 0.5f) * mpp;
            for (int x = 0; x < N; x++)
            {
                float wx = wmin.x + (x + 0.5f) * mpp;
                float hh = float.NaN;
                foreach (var t in terrains)
                {
                    Vector3 tp = t.transform.position, ts = t.terrainData.size;
                    if (wx >= tp.x && wx <= tp.x + ts.x && z >= tp.z && z <= tp.z + ts.z) { hh = t.SampleHeight(new Vector3(wx, 0f, z)) + tp.y; break; }
                }
                h[y * N + x] = hh;
                land[y * N + x] = !float.IsNaN(hh) && hh > sea;
            }
        }

        var col = new Color[N * N];

        // 2. Sea (deeper = darker) and plain land
        Color shallow = new Color(0.17f, 0.40f, 0.44f), deep = new Color(0.03f, 0.11f, 0.19f);
        Color landBase = new Color(0.42f, 0.46f, 0.27f);
        for (int i = 0; i < col.Length; i++)
        {
            if (land[i]) col[i] = landBase;
            else
            {
                float depth = float.IsNaN(h[i]) ? 40f : sea - h[i];
                col[i] = Color.Lerp(shallow, deep, Mathf.Pow(Mathf.Clamp01(depth / 30f), 0.8f));
            }
        }

        // 3. Ground areas (only on land), biggest drawing order as listed
        EditorUtility.DisplayProgressBar("Map Baker", "Parks, forests, beaches...", 0.5f);
        int areaIndex = 0;
        if (data.areas != null)
            foreach (var a in data.areas)
            {
                Color c;
                if (!AreaColor(a.kind, out c)) continue;
                float r = Hash(areaIndex++, 7) - 0.5f;                       // every field / park gets its own slightly different tone
                c = new Color(c.r * (1f + r * 0.28f * texture), c.g * (1f + r * 0.28f * texture), c.b * (1f + r * 0.20f * texture), c.a);
                FillPoly(col, N, a.points, wmin, mpp, c, land);
            }

        // 3b. Grain: soft noise so the ground looks like an aerial photo, with fine speckle on dark green (tree tops)
        EditorUtility.DisplayProgressBar("Map Baker", "Ground texture...", 0.55f);
        if (texture > 0f)
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    int i = y * N + x;
                    if (!land[i]) continue;
                    float nx = x / sc, ny = y / sc;
                    float broad = Fbm(nx * 0.012f, ny * 0.012f) - 0.5f;
                    float fine = Fbm(nx * 0.22f, ny * 0.22f) - 0.5f;
                    Color c0 = col[i];
                    bool green = c0.g > c0.r * 1.05f && c0.g > c0.b * 1.1f;
                    float amount = broad * 0.30f + fine * (green ? 0.34f : 0.14f);
                    float k = 1f + amount * texture;
                    col[i] = new Color(c0.r * k, c0.g * k, c0.b * k, 1f);
                }

        // 4. Hill shading on land
        Vector3 light = new Vector3(-0.6f, 0.8f, 0.6f).normalized;
        float flat = Vector3.Dot(Vector3.up, light);
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                int i = y * N + x;
                if (!land[i]) continue;
                float hl = H(h, N, x - 1, y, h[i]), hr = H(h, N, x + 1, y, h[i]), hd = H(h, N, x, y - 1, h[i]), hu = H(h, N, x, y + 1, h[i]);
                Vector3 n = new Vector3(-(hr - hl) / (2f * mpp), 1f, -(hu - hd) / (2f * mpp)).normalized;
                float shade = 1f + (Vector3.Dot(n, light) - flat) * hillShade;
                shade = Mathf.Clamp(shade, 0.55f, 1.25f);
                col[i] = new Color(col[i].r * shade, col[i].g * shade, col[i].b * shade, 1f);
            }

        // 5. Coast line: a thin darker edge on land that touches water
        Color coast = new Color(0.20f, 0.20f, 0.14f);
        Color foam = new Color(0.42f, 0.68f, 0.68f);
        var edge = new List<int>();
        for (int y = 1; y < N - 1; y++)
            for (int x = 1; x < N - 1; x++)
            {
                int i = y * N + x;
                if (land[i] && (!land[i - 1] || !land[i + 1] || !land[i - N] || !land[i + N])) edge.Add(i);
            }
        foreach (int i in edge) col[i] = Color.Lerp(col[i], coast, 0.45f);
        // bright foam ring in the water right next to the land (3 pixel steps, fading out)
        var near = new bool[N * N];
        var frontier = new List<int>(edge);
        for (int step = 0; step < 4; step++)
        {
            var next = new List<int>();
            foreach (int i in frontier)
            {
                int x = i % N, y = i / N;
                for (int k = 0; k < 4; k++)
                {
                    int nx = x + (k == 0 ? 1 : k == 1 ? -1 : 0), ny = y + (k == 2 ? 1 : k == 3 ? -1 : 0);
                    if (nx < 0 || ny < 0 || nx >= N || ny >= N) continue;
                    int j = ny * N + nx;
                    if (land[j] || near[j]) continue;
                    near[j] = true;
                    col[j] = Color.Lerp(col[j], foam, 0.60f - step * 0.15f);
                    next.Add(j);
                }
            }
            frontier = next;
        }

        // 6. Buildings (shadow first, then the building)
        EditorUtility.DisplayProgressBar("Map Baker", "Buildings...", 0.65f);
        if (drawBuildings && data.buildings != null)
        {
            Color shadow = new Color(0.05f, 0.05f, 0.04f, 0.40f);
            Color roof = new Color(0.80f, 0.77f, 0.70f), roofEdge = new Color(0.46f, 0.42f, 0.36f);
            foreach (var b in data.buildings)
                FillPoly(col, N, b.footprint, wmin + new Vector2(-mpp * 1.2f, mpp * 1.2f), mpp, shadow, null);
            foreach (var b in data.buildings)
            {
                FillPoly(col, N, b.footprint, wmin, mpp, roofEdge, null);
                FillPoly(col, N, Shrink(b.footprint, mpp * 0.6f), wmin, mpp, roof, null);
            }
        }

        // 7. Roads: all outlines first, then all fills, so crossings join up cleanly
        EditorUtility.DisplayProgressBar("Map Baker", "Roads...", 0.8f);
        if (data.roads != null)
        {
            for (int pass = 0; pass < 2; pass++)
                for (int rank = 0; rank <= 5; rank++)
                    foreach (var r in data.roads)
                    {
                        float wpx; int rk; Color fill, casing;
                        if (r.tunnel || r.points == null || !RoadStyle(r.type, out wpx, out rk, out fill, out casing) || rk != rank) continue;
                        wpx *= sc;
                        float half = pass == 0 ? (wpx + 1.4f * sc) * 0.5f : wpx * 0.5f;
                        Color c = pass == 0 ? casing : fill;
                        for (int k = 0; k + 1 < r.points.Length; k++)
                            Capsule(col, N, (r.points[k] - wmin) / mpp, (r.points[k + 1] - wmin) / mpp, half, c);
                    }
        }

        // 8. Save the picture
        EditorUtility.DisplayProgressBar("Map Baker", "Saving...", 0.95f);
        var tex = new Texture2D(N, N, TextureFormat.RGBA32, false);
        for (int i = 0; i < col.Length; i++)
        {
            float hh, ss, vv;
            Color.RGBToHSV(col[i], out hh, out ss, out vv);
            ss = Mathf.Clamp01(ss * vividness);
            vv = Mathf.Clamp01(vv);
            col[i] = Color.HSVToRGB(hh, ss, vv);
            col[i].a = 1f;
        }
        tex.SetPixels(col);
        tex.Apply();
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
        File.WriteAllBytes(outputPath, tex.EncodeToPNG());
        DestroyImmediate(tex);
        AssetDatabase.ImportAsset(outputPath, ImportAssetOptions.ForceUpdate);
        var imp = AssetImporter.GetAtPath(outputPath) as TextureImporter;
        if (imp != null)
        {
            imp.textureType = TextureImporterType.Default;
            imp.mipmapEnabled = false;
            imp.wrapMode = TextureWrapMode.Clamp;
            imp.filterMode = FilterMode.Bilinear;
            imp.maxTextureSize = 4096;
            imp.textureCompression = TextureImporterCompression.Uncompressed;
            imp.npotScale = TextureImporterNPOTScale.None;
            imp.SaveAndReimport();
        }

        // 9. Put it into the scene
        var map = FindFirstObjectByType<WorldMap>();
        if (map == null)
        {
            var go = new GameObject("WorldMap");
            Undo.RegisterCreatedObjectUndo(go, "Create WorldMap");
            map = go.AddComponent<WorldMap>();
        }
        Undo.RecordObject(map, "Bake map");
        map.mapTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(outputPath);
        map.worldMin = wmin;
        map.worldMax = wmax;
        map.labels = BuildLabels(data, wmin, wmax);
        EditorUtility.SetDirty(map);
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(map.gameObject.scene);
        Selection.activeObject = map.gameObject;
        Debug.Log("MapBaker: done. " + map.labels.Length + " labels. Save the scene, then press M in play mode.");
    }

    // ------------------------------------------------------------------ names

    // Cleans the names: the same name only once (the biggest place wins), and small places that only repeat a region's name
    // (like "Cafe Sidi Bou Said") wait until the map is zoomed all the way in.
    static MapLabel[] BuildLabels(OsmWorldData data, Vector2 wmin, Vector2 wmax)
    {
        var result = new List<MapLabel>();
        if (data.places == null) return result.ToArray();

        // Named places inside the map
        var cand = new List<OsmPlace>();
        foreach (var p in data.places)
        {
            if (string.IsNullOrWhiteSpace(p.name)) continue;
            if (p.position.x < wmin.x || p.position.x > wmax.x || p.position.y < wmin.y || p.position.y > wmax.y) continue;
            cand.Add(p);
        }
        cand.Sort((a, b) => b.importance.CompareTo(a.importance));      // biggest first

        // Same name (ignoring accents, spaces and capitals): keep only the biggest one
        var seen = new HashSet<string>();
        var kept = new List<OsmPlace>();
        int dropped = 0;
        foreach (var p in cand)
        {
            string key = Normalize(p.name);
            if (key.Length == 0) continue;
            if (!seen.Add(key)) { dropped++; continue; }
            kept.Add(p);
        }

        // Region names (big places) used to spot small places that only repeat them
        var regions = new List<string>();
        foreach (var p in kept)
            if (p.importance >= 60) { string key = Normalize(p.name); if (key.Length >= 5) regions.Add(key); }

        int hidden = 0;
        foreach (var p in kept)
        {
            int tier = p.importance >= 90 ? 0 : p.importance >= 55 ? 1 : p.importance >= 30 ? 2 : 3;
            if (p.importance < 60)
            {
                string key = Normalize(p.name);
                foreach (var rg in regions)
                    if (key.Contains(rg)) { tier = 3; hidden++; break; }
            }
            result.Add(new MapLabel { name = p.name, kind = p.kind, position = p.position, importance = p.importance, tier = tier });
        }
        Debug.Log("MapBaker: " + dropped + " repeated names removed, " + hidden + " small places that repeat a region name moved to the closest zoom.");
        return result.ToArray();
    }

    // "Sidi Bou Saïd", "SIDI BOU SAID" and "Sidi Boussaid" must all give the same key
    static string Normalize(string s)
    {
        string d = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (char c in d)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    // ------------------------------------------------------------------ helpers

    static float FindSeaLevel()
    {
        foreach (var r in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
        {
            string n = r.gameObject.name.ToLowerInvariant();
            if (n.Contains("ocean") || n.Contains("sea") || n.Contains("water")) return r.bounds.center.y;
        }
        Debug.LogWarning("MapBaker: no object named ocean / sea / water found, using sea level 0.5. Untick 'automatically' to type it.");
        return 0.5f;
    }

    static float H(float[] h, int N, int x, int y, float fallback)
    {
        x = Mathf.Clamp(x, 0, N - 1); y = Mathf.Clamp(y, 0, N - 1);
        float v = h[y * N + x];
        return float.IsNaN(v) ? fallback : v;
    }

    static bool AreaColor(string kind, out Color c)
    {
        switch (kind)
        {
            case "town": c = new Color(0.60f, 0.56f, 0.48f); return true;
            case "paved": c = new Color(0.55f, 0.55f, 0.55f); return true;
            case "park": c = new Color(0.36f, 0.50f, 0.22f); return true;
            case "forest": c = new Color(0.11f, 0.26f, 0.12f); return true;
            case "scrub": c = new Color(0.38f, 0.42f, 0.22f); return true;
            case "farmland": c = new Color(0.58f, 0.56f, 0.28f); return true;
            case "dirt": c = new Color(0.50f, 0.38f, 0.26f); return true;
            case "cemetery": c = new Color(0.32f, 0.44f, 0.28f); return true;
            case "beach": c = new Color(0.82f, 0.76f, 0.58f); return true;
        }
        c = Color.white;
        return false;
    }

    // width in pixels (for a 2048 picture), draw rank (higher = on top), fill and outline colours
    static bool RoadStyle(string type, out float width, out int rank, out Color fill, out Color casing)
    {
        Color dark = new Color(0.10f, 0.10f, 0.09f);
        switch (type)
        {
            case "motorway": case "trunk":
                width = 4.0f; rank = 5; fill = new Color(1f, 0.93f, 0.78f); casing = dark; return true;
            case "motorway_link": case "trunk_link": case "primary":
                width = 3.4f; rank = 4; fill = new Color(1f, 0.96f, 0.86f); casing = dark; return true;
            case "primary_link": case "secondary": case "secondary_link":
                width = 2.8f; rank = 3; fill = new Color(1f, 0.98f, 0.92f); casing = dark; return true;
            case "tertiary": case "tertiary_link":
                width = 2.3f; rank = 2; fill = new Color(0.97f, 0.97f, 0.95f); casing = dark; return true;
            case "unclassified": case "residential": case "living_street":
                width = 1.7f; rank = 1; fill = new Color(0.92f, 0.92f, 0.90f); casing = new Color(0.14f, 0.14f, 0.12f); return true;
            case "service": case "track": case "pedestrian":
                width = 1.1f; rank = 0; fill = new Color(0.80f, 0.80f, 0.77f); casing = new Color(0.16f, 0.16f, 0.14f); return true;
        }
        width = 0f; rank = 0; fill = Color.white; casing = Color.gray;
        return false;
    }

    // ---- noise (no Unity dependencies, so it is the same every bake) ----
    static float Hash(int x, int y)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + y * 668265263);
            h = (h ^ (h >> 13)) * 1274126177u;
            return ((h ^ (h >> 16)) & 0xFFFFFF) / (float)0x1000000;
        }
    }

    static float ValueNoise(float x, float y)
    {
        int xi = Mathf.FloorToInt(x), yi = Mathf.FloorToInt(y);
        float xf = x - xi, yf = y - yi;
        xf = xf * xf * (3f - 2f * xf); yf = yf * yf * (3f - 2f * yf);
        float a = Hash(xi, yi), b = Hash(xi + 1, yi), c = Hash(xi, yi + 1), d = Hash(xi + 1, yi + 1);
        return Mathf.Lerp(Mathf.Lerp(a, b, xf), Mathf.Lerp(c, d, xf), yf);
    }

    static float Fbm(float x, float y)
    {
        float v = 0f, amp = 0.5f;
        for (int o = 0; o < 4; o++) { v += ValueNoise(x, y) * amp; x *= 2.03f; y *= 2.03f; amp *= 0.5f; }
        return v / 0.9375f;
    }

    // A line with soft edges: pixels get covered by how close they are to the segment
    static void Capsule(Color[] buf, int N, Vector2 a, Vector2 b, float half, Color c)
    {
        int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, b.x) - half - 1f));
        int x1 = Mathf.Min(N - 1, Mathf.CeilToInt(Mathf.Max(a.x, b.x) + half + 1f));
        int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, b.y) - half - 1f));
        int y1 = Mathf.Min(N - 1, Mathf.CeilToInt(Mathf.Max(a.y, b.y) + half + 1f));
        Vector2 ab = b - a;
        float len2 = Mathf.Max(ab.sqrMagnitude, 1e-6f);
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                Vector2 p = new Vector2(x + 0.5f, y + 0.5f);
                float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / len2);
                float d = Vector2.Distance(p, a + ab * t);
                float cov = Mathf.Clamp01(half + 0.5f - d);
                if (cov <= 0f) continue;
                int i = y * N + x;
                buf[i] = Color.Lerp(buf[i], new Color(c.r, c.g, c.b, 1f), cov);
            }
    }

    // Fills a polygon (even-odd). If landOnly is given, water pixels are not painted. alpha of c blends.
    static void FillPoly(Color[] buf, int N, Vector2[] pts, Vector2 origin, float mpp, Color c, bool[] landOnly)
    {
        if (pts == null || pts.Length < 3) return;
        int n = pts.Length;
        var p = new Vector2[n];
        float minY = float.MaxValue, maxY = float.MinValue;
        for (int i = 0; i < n; i++)
        {
            p[i] = (pts[i] - origin) / mpp;
            minY = Mathf.Min(minY, p[i].y); maxY = Mathf.Max(maxY, p[i].y);
        }
        int y0 = Mathf.Max(0, Mathf.CeilToInt(minY - 0.5f)), y1 = Mathf.Min(N - 1, Mathf.FloorToInt(maxY - 0.5f));
        var xs = new List<float>();
        for (int y = y0; y <= y1; y++)
        {
            float sy = y + 0.5f;
            xs.Clear();
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                Vector2 a = p[j], b = p[i];
                if ((a.y <= sy && b.y > sy) || (b.y <= sy && a.y > sy))
                    xs.Add(a.x + (sy - a.y) / (b.y - a.y) * (b.x - a.x));
            }
            xs.Sort();
            for (int k = 0; k + 1 < xs.Count; k += 2)
            {
                int xa = Mathf.Max(0, Mathf.CeilToInt(xs[k] - 0.5f)), xb = Mathf.Min(N - 1, Mathf.FloorToInt(xs[k + 1] - 0.5f));
                for (int x = xa; x <= xb; x++)
                {
                    int idx = y * N + x;
                    if (landOnly != null && !landOnly[idx]) continue;
                    buf[idx] = c.a >= 0.999f ? new Color(c.r, c.g, c.b, 1f) : Color.Lerp(buf[idx], new Color(c.r, c.g, c.b, 1f), c.a);
                }
            }
        }
    }

    // Moves every corner a bit toward the middle (for the building edge)
    static Vector2[] Shrink(Vector2[] pts, float amount)
    {
        if (pts == null || pts.Length < 3) return pts;
        Vector2 mid = Vector2.zero;
        foreach (var q in pts) mid += q;
        mid /= pts.Length;
        var r = new Vector2[pts.Length];
        for (int i = 0; i < pts.Length; i++)
        {
            Vector2 d = mid - pts[i];
            float len = d.magnitude;
            r[i] = len < amount * 2f ? mid : pts[i] + d / len * amount;
        }
        return r;
    }
}
