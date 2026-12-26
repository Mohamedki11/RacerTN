using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Big fps number + a log of WHERE the game is slow and WHAT was being drawn there.
/// Switched on and off in  RacerTN -> View Distances  ("FPS test"). Starts by itself, nothing to add to the scene.
///
///   F8  hide / show the number
///   F9  "it was bad here": puts a mark in the log and saves a screenshot
///
/// Every drive makes a folder  FPS_Log/date_time  next to the game (in the editor: in the project folder) with
///   Report.txt    read this one: slowest places, and what made them slow
///   Seconds.csv   one line per second, opens in Excel
/// </summary>
public class FpsLog : MonoBehaviour
{
    /// <summary>One second of driving.</summary>
    public class Row
    {
        public float time, hour, x, z, speed, fps, worstMs, cpuMs, renderMs, gpuMs, rain;
        public int trees3D, treePictures, grass, cops;
        public long triangles, drawCalls;
        public bool offRoad, mark;
        public string place = "", graphics = "";
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void StartWithGame()
    {
        var v = ViewSettings.Current;
        if (v == null || !(v.showFps || v.saveFpsLog)) return;
        var go = new GameObject("Fps Log");
        DontDestroyOnLoad(go);
        go.AddComponent<FpsLog>();
    }

    const float Cell = 20f;            // metres: trees and grass are counted once per square of this size
    const float WarmUp = 8f;           // seconds after the map opens that don't count (Unity is still loading)

    readonly List<Row> rows = new List<Row>(4096);
    readonly Dictionary<Vector2Int, int> treeCells = new Dictionary<Vector2Int, int>();
    readonly Dictionary<Vector2Int, int> grassCells = new Dictionary<Vector2Int, int>();
    readonly FrameTiming[] timing = new FrameTiming[1];

    ProfilerRecorder triangles, drawCalls;
    CarController car;
    Rain rain;
    WorldMap map;
    string folder;
    bool hidden, marked, counted;
    float mapSince = -1f, secondStart, worst, cpuSum, renderSum, gpuSum, nextSave = 30f, textAt, textFps = 60f;
    int frames, timed, textFrames, marks;
    Vector3 lastPos;
    string text = "";
    GUIStyle style, shadow;

    void OnEnable()
    {
        triangles = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
        drawCalls = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
    }

    void OnDisable()
    {
        triangles.Dispose();
        drawCalls.Dispose();
        Save();
    }

    void OnApplicationQuit() { Save(); }

    void Update()
    {
        var v = ViewSettings.Current;
        var keys = Keyboard.current;
        if (keys != null && keys.f8Key.wasPressedThisFrame) hidden = !hidden;
        if (keys != null && keys.f9Key.wasPressedThisFrame && v != null && v.saveFpsLog) Mark();

        float dt = Time.unscaledDeltaTime;
        textFrames++;
        if (Time.unscaledTime - textAt > 0.5f)
        {
            textFps = textFrames / Mathf.Max(0.001f, Time.unscaledTime - textAt);
            text = Mathf.RoundToInt(textFps).ToString();
            textAt = Time.unscaledTime;
            textFrames = 0;
        }

        if (v == null || !v.saveFpsLog) return;

        if (car == null)                                     // menu, or the map is still loading
        {
            if (Time.frameCount % 30 != 0) return;
            car = PlayerCar.Find();
            if (car == null) return;
            rain = FindFirstObjectByType<Rain>();
            map = FindFirstObjectByType<WorldMap>();
            mapSince = Time.unscaledTime;
            treeCells.Clear(); grassCells.Clear(); counted = false;
            StopAllCoroutines();
            StartCoroutine(CountPlants());
            NewSecond();
        }
        if (Time.timeScale < 0.01f || Time.unscaledTime - mapSince < WarmUp || !counted) { NewSecond(); return; }

        FrameTimingManager.CaptureFrameTimings();
        if (FrameTimingManager.GetLatestTimings(1, timing) > 0)
        {
            cpuSum += (float)timing[0].cpuMainThreadFrameTime;
            renderSum += (float)timing[0].cpuRenderThreadFrameTime;
            gpuSum += (float)timing[0].gpuFrameTime;
            timed++;
        }
        frames++;
        worst = Mathf.Max(worst, dt * 1000f);
        if (Time.unscaledTime - secondStart >= 1f) { AddRow(v); NewSecond(); }

        if (Time.unscaledTime > nextSave) { nextSave = Time.unscaledTime + 60f; Save(); NewSecond(); }     // in case the game is closed the hard way
    }

    void NewSecond()
    {
        secondStart = Time.unscaledTime;
        frames = timed = 0;
        worst = cpuSum = renderSum = gpuSum = 0f;
        if (car != null) lastPos = car.transform.position;
    }

    void AddRow(ViewSettings v)
    {
        float seconds = Time.unscaledTime - secondStart;
        Vector3 p = car.transform.position;
        var cam = Camera.main;
        Vector3 eye = cam != null ? cam.transform.position : p;
        Vector3 look = cam != null ? cam.transform.forward : car.transform.forward;

        int near = Count(treeCells, eye, look, 0f, v.trees3D);
        var r = new Row
        {
            time = Time.unscaledTime - mapSince,
            hour = TimeOfDay.Instance != null ? TimeOfDay.Instance.hour : 0f,
            x = p.x, z = p.z,
            speed = (p - lastPos).magnitude / Mathf.Max(0.01f, Time.timeScale * seconds) * 3.6f,
            fps = frames / seconds,
            worstMs = worst,
            cpuMs = timed > 0 ? cpuSum / timed : 0f,
            renderMs = timed > 0 ? renderSum / timed : 0f,
            gpuMs = timed > 0 ? gpuSum / timed : 0f,
            rain = rain != null ? rain.Amount : 0f,
            trees3D = near,
            treePictures = Count(treeCells, eye, look, v.trees3D, v.treesVisible),
            grass = Mathf.RoundToInt(Count(grassCells, eye, look, 0f, v.grassDistance) * v.grassAmount),
            cops = PoliceDirector.Instance != null && PoliceDirector.Instance.Chasing ? 1 : 0,
            triangles = triangles.Valid ? triangles.LastValue : 0,
            drawCalls = drawCalls.Valid ? drawCalls.LastValue : 0,
            offRoad = OffRoad(p),
            mark = marked,
            place = Place(p),
            graphics = Graphics(v)
        };
        marked = false;
        rows.Add(r);
    }

    // ------------------------------------------------------------------ where am I, what is around

    static readonly RaycastHit[] hits = new RaycastHit[12];

    // The road meshes are their own objects on top of the ground. Only terrain under the car = grass, dirt or paving.
    bool OffRoad(Vector3 p)
    {
        int n = Physics.RaycastNonAlloc(p + Vector3.up * 1.5f, Vector3.down, hits, 6f, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
            if (!hits[i].transform.IsChildOf(car.transform) && !(hits[i].collider is TerrainCollider)) return false;
        return true;
    }

    string Place(Vector3 p)
    {
        if (map == null || map.labels == null) return "";
        string best = "";
        float d2 = float.MaxValue;
        foreach (var l in map.labels)
        {
            if (l == null || string.IsNullOrEmpty(l.name)) continue;
            float d = (new Vector2(p.x, p.z) - l.position).sqrMagnitude;
            if (d < d2) { d2 = d; best = l.name; }
        }
        return best.Replace(',', ' ').Replace('\n', ' ');
    }

    // How many plants stand in front of the camera between two distances
    static int Count(Dictionary<Vector2Int, int> cells, Vector3 eye, Vector3 look, float from, float to)
    {
        Vector2 e = new Vector2(eye.x, eye.z), f = new Vector2(look.x, look.z).normalized;
        int reach = Mathf.CeilToInt(to / Cell), cx = Mathf.FloorToInt(e.x / Cell), cz = Mathf.FloorToInt(e.y / Cell), sum = 0;
        for (int i = -reach; i <= reach; i++)
            for (int j = -reach; j <= reach; j++)
            {
                int n;
                if (!cells.TryGetValue(new Vector2Int(cx + i, cz + j), out n)) continue;
                Vector2 to2 = new Vector2((cx + i + 0.5f) * Cell, (cz + j + 0.5f) * Cell) - e;
                float d = to2.magnitude;
                if (d > to || d < from) continue;
                if (d > Cell && Vector2.Dot(to2 / d, f) < 0.62f) continue;        // about what a wide screen shows
                sum += n;
            }
        return sum;
    }

    // Counts all trees and grass of the map once, a small piece per frame, so it doesn't freeze the game
    System.Collections.IEnumerator CountPlants()
    {
        foreach (var t in FindObjectsByType<Terrain>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            var td = t.terrainData;
            if (td == null) continue;
            Vector3 at = t.transform.position, size = td.size;
            foreach (var tree in td.treeInstances)
                Add(treeCells, at.x + tree.position.x * size.x, at.z + tree.position.z * size.z, 1);
            yield return null;

            int w = td.detailWidth, h = td.detailHeight;
            for (int layer = 0; layer < td.detailPrototypes.Length; layer++)
            {
                int[,] m = td.GetDetailLayer(0, 0, w, h, layer);
                for (int j = 0; j < h; j++)
                    for (int i = 0; i < w; i++)
                        if (m[j, i] > 0) Add(grassCells, at.x + (i + 0.5f) / w * size.x, at.z + (j + 0.5f) / h * size.z, m[j, i]);
                yield return null;
            }
        }
        counted = true;
    }

    static void Add(Dictionary<Vector2Int, int> cells, float x, float z, int n)
    {
        var k = new Vector2Int(Mathf.FloorToInt(x / Cell), Mathf.FloorToInt(z / Cell));
        int old;
        cells.TryGetValue(k, out old);
        cells[k] = old + n;
    }

    // ------------------------------------------------------------------ files

    string Folder()
    {
        if (folder != null) return folder;
        string root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "FPS_Log"));
        folder = Path.Combine(root, DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss") + (Application.isEditor ? "_editor" : "_game"));
        try { Directory.CreateDirectory(folder); }
        catch (Exception)                                    // the game is in a folder where it may not write
        {
            folder = Path.Combine(Application.persistentDataPath, "FPS_Log", Path.GetFileName(folder));
            Directory.CreateDirectory(folder);
        }
        return folder;
    }

    void Mark()
    {
        marked = true;
        marks++;
        try { ScreenCapture.CaptureScreenshot(Path.Combine(Folder(), "Mark_" + marks + ".png")); }
        catch (Exception e) { Debug.LogWarning("Fps Log: no screenshot. " + e.Message); }
    }

    void Save()
    {
        if (rows.Count < 5) return;
        try
        {
            File.WriteAllText(Path.Combine(Folder(), "Seconds.csv"), Csv(rows));
            File.WriteAllText(Path.Combine(Folder(), "Report.txt"), Report(rows, Header()));
        }
        catch (Exception e) { Debug.LogWarning("Fps Log: could not save. " + e.Message); }
    }

    static string Header()
    {
        var v = ViewSettings.Current;
        var b = new StringBuilder();
        b.AppendLine("RacerTN fps report   " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + (Application.isEditor ? "   (Unity editor)" : "   (the real game)"));
        b.AppendLine("PC: " + SystemInfo.graphicsDeviceName + ", " + SystemInfo.processorType + ", " + SystemInfo.systemMemorySize / 1024 + " GB");
        b.AppendLine("Screen " + Screen.width + " x " + Screen.height + ", quality " + QualitySettings.names[QualitySettings.GetQualityLevel()] +
                     ", battery: " + SystemInfo.batteryStatus + (SystemInfo.batteryStatus == BatteryStatus.Discharging ? "  <-- NOT PLUGGED IN, the PC is slower like this" : ""));
        if (v != null)
            b.AppendLine("View Distances: " + v.preset + ", trees 3D " + N(v.trees3D) + ", visible " + N(v.treesVisible) + ", grass " + N(v.grassDistance) + " x " + v.grassAmount.ToString("0.00", Inv) +
                         ", shadows " + N(v.shadowDistance) + " / " + v.shadowSteps + ", ground " + N(v.groundTextures) + " / " + N(v.groundSimplify) + ", world " + N(v.worldDistance) + ", sharpness " + v.sharpness.ToString("0.00", Inv));
        return b.ToString();
    }

    // The level picked in the Graphics menu, with its numbers
    static string Graphics(ViewSettings v)
    {
        return (v.preset == ViewSettings.Preset.MyOwn ? "Custom" : v.preset.ToString()) + " (sharpness " + v.sharpness.ToString("0.00", Inv) + " trees " + N(v.trees3D) + " / " + N(v.treesVisible) +
               " grass " + N(v.grassDistance) + " x " + v.grassAmount.ToString("0.00", Inv) + " shadows " + N(v.shadowDistance) + " / " + v.shadowSteps + " / " + v.shadowDetail + ")";
    }

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static string N(float f) { return f.ToString("0", Inv); }

    public static string Csv(List<Row> rows)
    {
        var b = new StringBuilder("sep=,\nsecond,hour,place,x,z,kmh,off_road,rain,police,fps,worst_frame_ms,processor_ms,render_thread_ms,graphics_card_ms,trees_3d,tree_pictures,grass_tufts,triangles,draw_calls,mark,graphics\n");
        foreach (var r in rows)
            b.Append(N(r.time)).Append(',').Append(r.hour.ToString("0.0", Inv)).Append(',').Append(r.place).Append(',').Append(N(r.x)).Append(',').Append(N(r.z)).Append(',')
             .Append(N(r.speed)).Append(',').Append(r.offRoad ? 1 : 0).Append(',').Append(r.rain.ToString("0.0", Inv)).Append(',').Append(r.cops).Append(',')
             .Append(r.fps.ToString("0.0", Inv)).Append(',').Append(N(r.worstMs)).Append(',').Append(r.cpuMs.ToString("0.0", Inv)).Append(',').Append(r.renderMs.ToString("0.0", Inv)).Append(',').Append(r.gpuMs.ToString("0.0", Inv)).Append(',')
             .Append(r.trees3D).Append(',').Append(r.treePictures).Append(',').Append(r.grass).Append(',').Append(r.triangles).Append(',').Append(r.drawCalls).Append(',').Append(r.mark ? 1 : 0).Append(',').Append(r.graphics).Append('\n');
        return b.ToString();
    }

    // Average fps of a group of seconds (from the time per frame, so slow seconds count fully)
    static float Fps(List<Row> l)
    {
        float s = 0f;
        foreach (var r in l) s += 1f / Mathf.Max(0.5f, r.fps);
        return l.Count == 0 ? 0f : l.Count / s;
    }

    static void Compare(StringBuilder b, List<Row> rows, string nameA, string nameB, Predicate<Row> isA)
    {
        var a = rows.FindAll(isA);
        var c = rows.FindAll(r => !isA(r));
        if (a.Count < 5 || c.Count < 5) { b.AppendLine("  " + nameA + " / " + nameB + ": not enough driving in both to compare"); return; }
        b.AppendLine("  " + (nameA + ": " + Fps(a).ToString("0.0", Inv)).PadRight(34) + nameB + ": " + Fps(c).ToString("0.0", Inv));
    }

    static void Thirds(StringBuilder b, List<Row> rows, string name, Func<Row, float> value)
    {
        var s = new List<Row>(rows);
        s.Sort((p, q) => value(p).CompareTo(value(q)));
        int n = s.Count / 3;
        if (n < 5) return;
        var low = s.GetRange(0, n);
        var high = s.GetRange(s.Count - n, n);
        float vl = 0f, vh = 0f;
        foreach (var r in low) vl += value(r) / n;
        foreach (var r in high) vh += value(r) / n;
        if (vh - vl < 0.5f) return;
        b.AppendLine("  " + (name + ", few (" + N(vl) + "): " + Fps(low).ToString("0.0", Inv)).PadRight(44) + "many (" + N(vh) + "): " + Fps(high).ToString("0.0", Inv));
    }

    public static string Report(List<Row> rows, string header)
    {
        var b = new StringBuilder(header);
        var sorted = new List<Row>(rows);
        sorted.Sort((p, q) => p.fps.CompareTo(q.fps));
        int under30 = rows.FindAll(r => r.fps < 29.5f).Count, under24 = rows.FindAll(r => r.fps < 23.5f).Count;
        b.AppendLine();
        b.AppendLine("ALL TOGETHER  (" + rows.Count + " seconds of driving)");
        b.AppendLine("  average " + Fps(rows).ToString("0.0", Inv) + " fps, slowest 5% " + Fps(sorted.GetRange(0, Mathf.Max(1, rows.Count / 20))).ToString("0.0", Inv) + ", best second " + sorted[sorted.Count - 1].fps.ToString("0", Inv));
        b.AppendLine("  under 30 fps: " + 100 * under30 / rows.Count + "% of the time.  under 24: " + 100 * under24 / rows.Count + "%");

        float cpu = 0f, gpu = 0f, ren = 0f;
        int t = 0;
        foreach (var r in rows) if (r.gpuMs > 0.1f && r.cpuMs > 0.1f) { cpu += r.cpuMs; ren += r.renderMs; gpu += r.gpuMs; t++; }
        if (t > 5)
        {
            cpu /= t; ren /= t; gpu /= t;
            float c = Mathf.Max(cpu, ren);
            b.AppendLine("  per frame: processor " + cpu.ToString("0.0", Inv) + " ms, render thread " + ren.ToString("0.0", Inv) + " ms, graphics card " + gpu.ToString("0.0", Inv) + " ms");
            b.AppendLine("  -> " + (gpu > c * 1.15f ? "the GRAPHICS CARD is the slow one (sharpness, trees, grass, shadows help)"
                                 : c > gpu * 1.15f ? "the PROCESSOR is the slow one (fewer objects help, sharpness doesn't)"
                                 : "both are about equally busy"));
        }

        var levels = new Dictionary<string, List<Row>>();
        foreach (var r in rows)
        {
            if (!levels.ContainsKey(r.graphics)) levels[r.graphics] = new List<Row>();
            levels[r.graphics].Add(r);
        }
        b.AppendLine();
        b.AppendLine("GRAPHICS LEVELS YOU TRIED  (only fair on the same road)");
        foreach (var l in levels)
            if (l.Value.Count >= 5) b.AppendLine("  " + Fps(l.Value).ToString("0.0", Inv).PadLeft(5) + " fps  " + l.Key + "   (" + l.Value.Count + " s)");

        b.AppendLine();
        b.AppendLine("WHAT MAKES IT SLOWER  (average fps)");
        Compare(b, rows, "on the road", "off the road", r => !r.offRoad);
        Compare(b, rows, "dry", "rain", r => r.rain < 0.1f);
        Compare(b, rows, "no police", "police chase", r => r.cops == 0);
        Compare(b, rows, "day", "night", r => r.hour > 6.5f && r.hour < 18f);
        Thirds(b, rows, "3D trees in view", r => r.trees3D);
        Thirds(b, rows, "tree pictures", r => r.treePictures);
        Thirds(b, rows, "grass tufts", r => r.grass);
        Thirds(b, rows, "draw calls", r => r.drawCalls);

        // squares of 50 m, slowest first
        var places = new Dictionary<Vector2Int, List<Row>>();
        foreach (var r in rows)
        {
            var k = new Vector2Int(Mathf.FloorToInt(r.x / 50f), Mathf.FloorToInt(r.z / 50f));
            if (!places.ContainsKey(k)) places[k] = new List<Row>();
            places[k].Add(r);
        }
        var list = new List<List<Row>>(places.Values);
        list.RemoveAll(l => l.Count < 2);
        list.Sort((p, q) => Fps(p).CompareTo(Fps(q)));
        b.AppendLine();
        b.AppendLine("SLOWEST PLACES  (squares of 50 m)");
        for (int i = 0; i < Mathf.Min(12, list.Count); i++)
        {
            float x = 0f, z = 0f, t3 = 0f, tp = 0f, g = 0f, wet = 0f, h = 0f, n = list[i].Count;
            foreach (var r in list[i]) { x += r.x / n; z += r.z / n; t3 += r.trees3D / n; tp += r.treePictures / n; g += r.grass / n; wet += r.rain / n; h += r.hour / n; }
            b.AppendLine("  " + Fps(list[i]).ToString("0.0", Inv).PadLeft(5) + " fps  near " + (list[i][0].place + "").PadRight(20) + " x " + N(x) + "  z " + N(z) + "   3D trees " + N(t3) + ", pictures " + N(tp) + ", grass " + N(g) +
                         ", " + h.ToString("0.0", Inv) + " h" + (wet > 0.1f ? ", RAIN" : "") + "   (" + list[i].Count + " s)");
        }

        var hitch = rows.FindAll(r => r.worstMs > 150f);
        hitch.Sort((p, q) => q.worstMs.CompareTo(p.worstMs));
        b.AppendLine();
        b.AppendLine("STUTTERS  (one frame longer than 150 ms): " + hitch.Count);
        for (int i = 0; i < Mathf.Min(8, hitch.Count); i++)
            b.AppendLine("  " + N(hitch[i].worstMs) + " ms  near " + hitch[i].place + "  x " + N(hitch[i].x) + "  z " + N(hitch[i].z) + "  at second " + N(hitch[i].time));

        var my = rows.FindAll(r => r.mark);
        if (my.Count > 0)
        {
            b.AppendLine();
            b.AppendLine("YOUR MARKS (F9)");
            for (int i = 0; i < my.Count; i++)
                b.AppendLine("  Mark_" + (i + 1) + ".png  " + my[i].fps.ToString("0", Inv) + " fps  near " + my[i].place + "  x " + N(my[i].x) + "  z " + N(my[i].z) + "  3D trees " + my[i].trees3D + ", grass " + my[i].grass);
        }
        return b.ToString();
    }

    // ------------------------------------------------------------------ the big number

    void OnGUI()
    {
        var v = ViewSettings.Current;
        if (Event.current.type != EventType.Repaint || hidden || v == null || !v.showFps) return;
        if (style == null)
        {
            style = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.UpperLeft, wordWrap = false };
            shadow = new GUIStyle(style);
            shadow.normal.textColor = new Color(0f, 0f, 0f, 0.8f);
        }
        float k = Screen.height / 1080f;
        style.fontSize = shadow.fontSize = Mathf.Max(8, Mathf.RoundToInt(v.fpsSize * k));
        style.normal.textColor = textFps >= 29.5f ? new Color(0.35f, 1f, 0.4f) : textFps >= 23.5f ? new Color(1f, 0.85f, 0.2f) : new Color(1f, 0.3f, 0.25f);
        var r = new Rect(24f * k, 14f * k, 400f * k, 200f * k);
        GUI.depth = -1000;
        GUI.Label(new Rect(r.x + 3f * k, r.y + 3f * k, r.width, r.height), text, shadow);
        GUI.Label(r, text, style);
    }
}
