using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// RacerTN > Map Photos
/// A real camera flies over the open scene and photographs it, patch by patch. It shows what is really there (not the map data).
///   Overview.jpg       = the whole map, made from all the photos, with the name of every patch
///   Overview_Empty.jpg = the same, with the empty land painted orange
///   Patches/           = one photo from above per patch, e.g. D5_x4600-4800_z5000-5200.jpg
///   Angled/            = the same patches seen from the side
///   Places.txt         = every mission place, and how empty every patch is
/// Dots on the photos: red = mission stop, green = mission start, blue = cutscene (camera, character or car spot).
/// In the window: click a patch to open its photo, click the photo to go to that place in the Scene view.
/// It changes nothing in the scene. The photos are saved next to Assets, and are kept out of Git.
/// Put this file in Assets/Game/Editor.
/// </summary>
public class MapPhotos : EditorWindow
{
    const int PhotoSize = 1600;
    const string Folder = "MapPhotos";
    const float EmptyCell = 10f;          // the empty check looks every 10 m
    const float EmptyDistance = 20f;      // empty = no building or tree within 20 m

    static readonly Color32 Red = new Color32(235, 30, 30, 255), Green = new Color32(40, 200, 70, 255), Blue = new Color32(40, 120, 255, 255);
    static readonly Color32 White = new Color32(255, 255, 255, 255), Black = new Color32(0, 0, 0, 255), Orange = new Color32(255, 140, 0, 255);

    [SerializeField] int patch = 200;
    [SerializeField] bool angled = true;

    /// <summary>One place that belongs to a mission.</summary>
    class Spot { public string tag, name; public Vector3 pos; public float radius; public Color32 color; }

    [MenuItem("RacerTN/Map Photos")]
    static void Open() { GetWindow<MapPhotos>("Map Photos").minSize = new Vector2(900f, 560f); }

    // ================================================================ the size of the map

    Vector2 min;           // south-west corner
    float span;            // metres
    int count;             // patches per side

    bool FindMap()
    {
        var terrains = Terrain.activeTerrains;
        if (terrains == null || terrains.Length == 0) return false;
        Vector2 a = new Vector2(float.MaxValue, float.MaxValue), b = -a;
        foreach (var t in terrains)
        {
            Vector3 p = t.transform.position, s = t.terrainData.size;
            a = Vector2.Min(a, new Vector2(p.x, p.z));
            b = Vector2.Max(b, new Vector2(p.x + s.x, p.z + s.z));
        }
        min = a;
        span = Mathf.Max(b.x - a.x, b.y - a.y);
        count = Mathf.CeilToInt(span / patch - 0.01f);
        return true;
    }

    Vector2 CornerOf(int col, int row) { return min + new Vector2(col * patch, (count - 1 - row) * patch); }     // row 0 = north

    static string NameOf(int col, int row) { return (col < 26 ? "" : ((char)('A' + col / 26 - 1)).ToString()) + (char)('A' + col % 26) + (row + 1); }

    string FileOf(int col, int row)
    {
        Vector2 c = CornerOf(col, row);
        return NameOf(col, row) + "_x" + Mathf.RoundToInt(c.x) + "-" + Mathf.RoundToInt(c.x + patch) + "_z" + Mathf.RoundToInt(c.y) + "-" + Mathf.RoundToInt(c.y + patch) + ".jpg";
    }

    static float Ground(float x, float z)
    {
        foreach (var t in Terrain.activeTerrains)
        {
            Vector3 p = t.transform.position, s = t.terrainData.size;
            if (x >= p.x && x <= p.x + s.x && z >= p.z && z <= p.z + s.z) return t.SampleHeight(new Vector3(x, 0f, z)) + p.y;
        }
        return -1000f;
    }

    static float SeaLevel()
    {
        foreach (var r in Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
        {
            string n = r.gameObject.name.ToLowerInvariant();
            if (n.Contains("ocean") || n == "sea" || n.Contains("water")) return r.bounds.center.y;
        }
        return 0.5f;
    }

    // ================================================================ the mission places

    static List<Spot> FindSpots()
    {
        var list = new List<Spot>();
        var missions = new List<MissionPickup>(Object.FindObjectsByType<MissionPickup>(FindObjectsInactive.Include, FindObjectsSortMode.None));
        missions.Sort((a, b) => a.storyOrder != b.storyOrder ? (a.storyOrder == 0 ? 999 : a.storyOrder).CompareTo(b.storyOrder == 0 ? 999 : b.storyOrder)
                                                             : string.CompareOrdinal(a.title, b.title));
        int side = 0;
        foreach (var m in missions)
        {
            string tag = m.storyOrder > 0 ? "M" + m.storyOrder : "S" + (++side);          // M = story mission, S = side mission
            list.Add(new Spot { tag = tag, name = m.title + " (start)", pos = m.transform.position, radius = 5f, color = Green });
            if (m.startPoint != null) list.Add(new Spot { tag = tag + " CAR", name = m.title + " (car starts here)", pos = m.startPoint.position, radius = 5f, color = Green });
            int n = 0;
            foreach (var s in m.GetStops())
            {
                n++;
                if (s.stop != null && s.stop.completeWhen != MissionStop.CompleteWhen.Arrive) continue;      // these legs have no place
                list.Add(new Spot { tag = tag + "." + n, name = m.title + ": " + s.name, pos = s.transform.position, radius = s.radius, color = Red });
            }
        }
        foreach (var c in Object.FindObjectsByType<Cutscene>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (c.shots == null) continue;
            for (int i = 0; i < c.shots.Length; i++)
            {
                if (c.shots[i].from != null) list.Add(new Spot { tag = "", name = c.name + ", camera of shot " + (i + 1), pos = c.shots[i].from.position, radius = 0f, color = Blue });
                if (c.shots[i].to != null) list.Add(new Spot { tag = "", name = c.name + ", camera end of shot " + (i + 1), pos = c.shots[i].to.position, radius = 0f, color = Blue });
            }
        }
        foreach (var a in Object.FindObjectsByType<CutsceneActor>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            list.Add(new Spot { tag = "", name = a.name + " (character)", pos = a.transform.position, radius = 0f, color = Blue });
        foreach (var p in Object.FindObjectsByType<CarPlacer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            list.Add(new Spot { tag = "", name = p.name + " (car spot)", pos = p.transform.position, radius = 0f, color = Blue });
        return list;
    }

    // ================================================================ taking the photos

    void TakeAll()
    {
        if (!FindMap()) { EditorUtility.DisplayDialog("Map Photos", "Open the map scene first (I found no terrain).", "OK"); return; }
        if (count > 40) { EditorUtility.DisplayDialog("Map Photos", "That is too many patches. Choose a bigger patch size.", "OK"); return; }

        // remember everything we change, to put it back at the end
        var lights = new List<Light>();
        foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None)) if (l.type == LightType.Directional && l.enabled) lights.Add(l);
        bool fog = RenderSettings.fog; float bias = QualitySettings.lodBias; int lod = QualitySettings.maximumLODLevel;
        AmbientMode ambient = RenderSettings.ambientMode; Color ambientColor = RenderSettings.ambientLight; float ambientPower = RenderSettings.ambientIntensity;
        Light sunBefore = RenderSettings.sun;
        var terrains = Terrain.activeTerrains;
        var treeFar = new float[terrains.Length]; var grassFar = new float[terrains.Length]; var blobs = new float[terrains.Length];
        for (int i = 0; i < terrains.Length; i++) { treeFar[i] = terrains[i].treeDistance; grassFar[i] = terrains[i].detailObjectDistance; blobs[i] = terrains[i].treeBillboardDistance; }

        GameObject camObject = null, sunObject = null;
        RenderTexture target = null; Texture2D photo = null;
        bool stopped = false;
        try
        {
            // the same clear daylight for every photo
            foreach (var l in lights) l.enabled = false;
            sunObject = new GameObject("Map Photos sun") { hideFlags = HideFlags.HideAndDontSave };
            sunObject.transform.rotation = Quaternion.Euler(52f, 35f, 0f);
            var sun = sunObject.AddComponent<Light>();
            sun.type = LightType.Directional; sun.intensity = 0.95f; sun.color = Color.white; sun.shadows = LightShadows.None;
            RenderSettings.sun = sun;
            RenderSettings.fog = false;
            RenderSettings.ambientMode = AmbientMode.Flat; RenderSettings.ambientLight = new Color(0.42f, 0.44f, 0.48f);
            QualitySettings.lodBias = 50f; QualitySettings.maximumLODLevel = 0;
            foreach (var t in terrains) { t.treeDistance = 2000f; t.treeBillboardDistance = 2000f; t.detailObjectDistance = 250f; }

            camObject = new GameObject("Map Photos camera") { hideFlags = HideFlags.HideAndDontSave };
            var cam = camObject.AddComponent<Camera>();
            cam.enabled = false;
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.1f, 0.2f, 0.28f);
            cam.cullingMask = Pictured();
            target = new RenderTexture(PhotoSize, PhotoSize, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            photo = new Texture2D(PhotoSize, PhotoSize, TextureFormat.RGB24, false);
            cam.targetTexture = target;

            foreach (string old in new[] { "/Patches", "/Angled" }) if (Directory.Exists(Folder + old)) Directory.Delete(Folder + old, true);
            Directory.CreateDirectory(Folder + "/Patches");
            if (angled) Directory.CreateDirectory(Folder + "/Angled");
            File.WriteAllText(Folder + "/.gitignore", "*\n");

            var spots = FindSpots();
            float sea = SeaLevel();
            int small = Mathf.Max(1, 4000 / count);
            var overview = new Paper(small * count, small * count);
            var table = new List<string>();
            float[,] empty = LookForEmptyLand(sea);

            for (int row = 0; row < count && !stopped; row++)
                for (int col = 0; col < count; col++)
                {
                    if (EditorUtility.DisplayCancelableProgressBar("Map Photos", "Photo " + NameOf(col, row), (row * count + col) / (float)(count * count))) { stopped = true; break; }
                    Vector2 corner = CornerOf(col, row);
                    float cx = corner.x + patch * 0.5f, cz = corner.y + patch * 0.5f, low, high;
                    Heights(corner, out low, out high);
                    high = Mathf.Max(high, sea); low = Mathf.Max(low, sea);

                    // 1. from straight above, without perspective: every pixel is an exact place
                    cam.orthographic = true; cam.orthographicSize = patch * 0.5f; cam.aspect = 1f;
                    cam.nearClipPlane = 0.5f; cam.farClipPlane = high + 90f - Mathf.Min(low, sea) + 40f;
                    camObject.transform.position = new Vector3(cx, high + 80f, cz);
                    camObject.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                    Color32[] pixels = Shoot(cam, target, photo);
                    overview.PutSmaller(pixels, PhotoSize, col * small, (count - 1 - row) * small, small);

                    if (high <= sea + 0.3f) continue;                          // only sea: it is in the overview, that's enough

                    var paper = new Paper(pixels, PhotoSize, PhotoSize);
                    float k = PhotoSize / (float)patch;
                    Rulers(paper, corner, k);
                    foreach (var s in spots) Dot(paper, s, new Vector2((s.pos.x - corner.x) * k, (s.pos.z - corner.y) * k), s.radius * k, 13, 4);
                    paper.Write(NameOf(col, row), 14, PhotoSize - 80, 8, White);
                    Save(paper, photo, Folder + "/Patches/" + FileOf(col, row));

                    // 2. from the side, looking north and down
                    if (angled)
                    {
                        float mid = Ground(cx, cz); if (mid < sea) mid = sea;
                        cam.orthographic = false; cam.fieldOfView = 40f; cam.farClipPlane = patch * 8f + 300f;
                        camObject.transform.rotation = Quaternion.Euler(42f, 0f, 0f);
                        camObject.transform.position = new Vector3(cx, mid, cz) - camObject.transform.forward * (patch * 1.35f);
                        paper = new Paper(Shoot(cam, target, photo), PhotoSize, PhotoSize);
                        foreach (var s in spots)
                        {
                            if (s.pos.x < corner.x || s.pos.x > corner.x + patch || s.pos.z < corner.y || s.pos.z > corner.y + patch) continue;
                            Vector3 p = cam.WorldToScreenPoint(s.pos);
                            if (p.z > 0f) Dot(paper, s, new Vector2(p.x, p.y), 0f, 13, 4);
                        }
                        paper.Write(NameOf(col, row) + "  LOOKING NORTH", 14, PhotoSize - 80, 8, White);
                        Save(paper, photo, Folder + "/Angled/" + FileOf(col, row));
                    }

                    // 3. its line in the list
                    int land = 0, bare = 0;
                    int c0 = Mathf.FloorToInt((corner.x - min.x) / EmptyCell), r0 = Mathf.FloorToInt((corner.y - min.y) / EmptyCell), n = Mathf.RoundToInt(patch / EmptyCell);
                    for (int y = r0; y < r0 + n && y < empty.GetLength(1); y++)
                        for (int x = c0; x < c0 + n && x < empty.GetLength(0); x++)
                            if (empty[x, y] >= 0f) { land++; if (empty[x, y] > EmptyDistance) bare++; }
                    int inside = 0;
                    foreach (var s in spots) if (s.pos.x >= corner.x && s.pos.x < corner.x + patch && s.pos.z >= corner.y && s.pos.z < corner.y + patch) inside++;
                    if (land > n * n / 10)
                        table.Add(string.Format("{0,3}% empty   {1,-4} x {2}-{3}   z {4}-{5}   {6} mission places", 100 * bare / land, NameOf(col, row),
                                                Mathf.RoundToInt(corner.x), Mathf.RoundToInt(corner.x + patch), Mathf.RoundToInt(corner.y), Mathf.RoundToInt(corner.y + patch), inside));
                }

            if (!stopped)
            {
                EditorUtility.DisplayProgressBar("Map Photos", "The big picture...", 1f);
                var painted = overview.Copy();
                PaintEmpty(painted, empty);
                Finish(overview, spots, small, Folder + "/Overview.jpg");
                Finish(painted, spots, small, Folder + "/Overview_Empty.jpg");
                WriteList(spots, table);
            }
        }
        finally
        {
            foreach (var l in lights) if (l != null) l.enabled = true;
            RenderSettings.sun = sunBefore; RenderSettings.fog = fog;
            RenderSettings.ambientMode = ambient; RenderSettings.ambientLight = ambientColor; RenderSettings.ambientIntensity = ambientPower;
            QualitySettings.lodBias = bias; QualitySettings.maximumLODLevel = lod;
            for (int i = 0; i < terrains.Length; i++) { terrains[i].treeDistance = treeFar[i]; terrains[i].treeBillboardDistance = blobs[i]; terrains[i].detailObjectDistance = grassFar[i]; }
            if (camObject != null) DestroyImmediate(camObject);
            if (sunObject != null) DestroyImmediate(sunObject);
            if (target != null) { target.Release(); DestroyImmediate(target); }
            if (photo != null) DestroyImmediate(photo);
            EditorUtility.ClearProgressBar();
            Forget();
        }
        if (!stopped) Debug.Log("Map Photos: done. The photos are in the folder " + Path.GetFullPath(Folder));
    }

    // Everything except the user interface and minimap-only things
    static int Pictured()
    {
        int mask = ~0;
        for (int i = 0; i < 32; i++)
        {
            string n = LayerMask.LayerToName(i);
            if (n == "UI" || n.ToLowerInvariant().Contains("minimap")) mask &= ~(1 << i);
        }
        return mask;
    }

    static Color32[] Shoot(Camera cam, RenderTexture target, Texture2D photo)
    {
        cam.Render();
        var before = RenderTexture.active;
        RenderTexture.active = target;
        photo.ReadPixels(new Rect(0f, 0f, PhotoSize, PhotoSize), 0, 0);
        RenderTexture.active = before;
        return photo.GetPixels32();
    }

    static void Save(Paper paper, Texture2D photo, string path)
    {
        photo.SetPixels32(paper.pixels);
        File.WriteAllBytes(path, photo.EncodeToJPG(85));
    }

    void Heights(Vector2 corner, out float low, out float high)
    {
        low = float.MaxValue; high = -1000f;
        for (int y = 0; y <= 20; y++)
            for (int x = 0; x <= 20; x++)
            {
                float h = Ground(corner.x + patch * x / 20f, corner.y + patch * y / 20f);
                if (h <= -999f) continue;
                low = Mathf.Min(low, h); high = Mathf.Max(high, h);
            }
        if (low > high) low = high;
    }

    // ================================================================ where is it empty?

    // For every 10 m of land: metres to the nearest building, wall or tree. -1 = sea.
    float[,] LookForEmptyLand(float sea)
    {
        EditorUtility.DisplayProgressBar("Map Photos", "Looking for empty land...", 0f);
        Physics.SyncTransforms();
        int n = Mathf.CeilToInt(span / EmptyCell), fine = n * 2;                         // look for things every 5 m
        float step = EmptyCell / 2f;
        var thing = new bool[fine, fine];
        for (int y = 0; y < fine; y++)
            for (int x = 0; x < fine; x++)
            {
                float wx = min.x + (x + 0.5f) * step, wz = min.y + (y + 0.5f) * step, g = Ground(wx, wz);
                RaycastHit hit;
                if (g > sea && Physics.Raycast(new Vector3(wx, g + 60f, wz), Vector3.down, out hit, 58.5f, ~0, QueryTriggerInteraction.Ignore) && hit.rigidbody == null)
                    thing[x, y] = true;                                                  // something solid, more than 1.5 m above the ground
            }
        foreach (var t in Terrain.activeTerrains)
        {
            Vector3 p = t.transform.position, s = t.terrainData.size;
            foreach (var tree in t.terrainData.treeInstances)
            {
                int x = Mathf.FloorToInt((p.x + tree.position.x * s.x - min.x) / step), y = Mathf.FloorToInt((p.z + tree.position.z * s.z - min.y) / step);
                if (x >= 0 && y >= 0 && x < fine && y < fine) thing[x, y] = true;
            }
        }

        var result = new float[n, n];
        int reach = Mathf.CeilToInt(EmptyDistance / step) + 1;
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                if (Ground(min.x + (x + 0.5f) * EmptyCell, min.y + (y + 0.5f) * EmptyCell) <= sea + 0.3f) { result[x, y] = -1f; continue; }
                float best = 999f;
                for (int j = -reach; j <= reach; j++)
                    for (int i = -reach; i <= reach; i++)
                    {
                        int a = x * 2 + 1 + i, b = y * 2 + 1 + j;
                        if (a < 0 || b < 0 || a >= fine || b >= fine || !thing[a, b]) continue;
                        best = Mathf.Min(best, new Vector2(i + 0.5f, j + 0.5f).magnitude * step);
                    }
                result[x, y] = best;
            }
        return result;
    }

    void PaintEmpty(Paper paper, float[,] empty)
    {
        float cell = paper.w / (span / EmptyCell) * (span / (count * patch));
        for (int y = 0; y < empty.GetLength(1); y++)
            for (int x = 0; x < empty.GetLength(0); x++)
                if (empty[x, y] > EmptyDistance)
                    paper.Fill(Mathf.RoundToInt(x * cell), Mathf.RoundToInt(y * cell), Mathf.RoundToInt((x + 1) * cell), Mathf.RoundToInt((y + 1) * cell), Orange, 0.5f);
    }

    // ================================================================ drawing on the photos

    static void Dot(Paper paper, Spot s, Vector2 p, float circle, int size, int letters)
    {
        if (p.x < -circle - 20f || p.y < -circle - 20f || p.x > paper.w + circle + 20f || p.y > paper.h + circle + 20f) return;
        bool big = s.color.r != Blue.r || s.color.g != Blue.g;
        if (circle > size) paper.Ring(p, circle, 3f, s.color);
        float r = big ? size : size * 0.6f;
        paper.Disc(p, r + 3f, White);
        paper.Disc(p, r, s.color);
        if (s.tag != "") paper.Write(s.tag, (int)(p.x + r + 7f), (int)(p.y - letters * 3.5f), letters, White);
    }

    // The coordinates along the bottom and the left side, every 20 m
    void Rulers(Paper paper, Vector2 corner, float k)
    {
        int step = patch <= 100 ? 10 : patch <= 250 ? 20 : 50;
        for (int m = step; m < patch; m += step)
        {
            int at = Mathf.RoundToInt(m * k);
            paper.Fill(at - 1, 0, at + 1, 16, White, 1f);
            paper.Fill(0, at - 1, 16, at + 1, White, 1f);
            paper.Write("X" + Mathf.RoundToInt(corner.x + m), at - 34, 22, 3, White);
            paper.Write("Z" + Mathf.RoundToInt(corner.y + m), 22, at - 10, 3, White);
        }
    }

    void Finish(Paper paper, List<Spot> spots, int small, string path)
    {
        for (int i = 1; i < count; i++)
        {
            paper.Fill(i * small - 1, 0, i * small + 1, paper.h, White, 0.45f);
            paper.Fill(0, i * small - 1, paper.w, i * small + 1, White, 0.45f);
        }
        float k = small / (float)patch;
        foreach (var s in spots) Dot(paper, s, new Vector2((s.pos.x - min.x) * k, (s.pos.z - min.y) * k), 0f, 9, 3);
        int letters = Mathf.Clamp(small / 60, 2, 6);
        for (int row = 0; row < count; row++)
            for (int col = 0; col < count; col++)
                paper.Write(NameOf(col, row), col * small + 8, (count - row) * small - letters * 8 - 6, letters, White);
        var tex = new Texture2D(paper.w, paper.h, TextureFormat.RGB24, false);
        Save(paper, tex, path);
        DestroyImmediate(tex);
    }

    void WriteList(List<Spot> spots, List<string> table)
    {
        var sb = new StringBuilder();
        sb.AppendLine("MISSION PLACES (do not build on these)");
        sb.AppendLine("M = story mission, S = side mission. The number after the point is the leg.");
        sb.AppendLine();
        foreach (var s in spots)
            sb.AppendLine(string.Format("{0,-8} {1,-5} x {2:F0}  y {3:F0}  z {4:F0}   radius {5:F0}   {6}", s.tag == "" ? "cutscene" : s.tag, PatchAt(s.pos), s.pos.x, s.pos.y, s.pos.z, s.radius, s.name));
        sb.AppendLine();
        sb.AppendLine("PATCHES, THE EMPTIEST FIRST (empty = land with no building or tree within " + EmptyDistance + " m; roads and fields count as empty)");
        sb.AppendLine();
        table.Sort((a, b) => string.CompareOrdinal(b, a));
        foreach (string line in table) sb.AppendLine(line);
        File.WriteAllText(Folder + "/Places.txt", sb.ToString());
    }

    string PatchAt(Vector3 p)
    {
        int col = Mathf.FloorToInt((p.x - min.x) / patch), row = count - 1 - Mathf.FloorToInt((p.z - min.y) / patch);
        return col < 0 || row < 0 || col >= count || row >= count ? "out" : NameOf(col, row);
    }

    /// <summary>A picture we can draw on. (0,0) is the bottom left corner.</summary>
    class Paper
    {
        public readonly Color32[] pixels; public readonly int w, h;
        public Paper(int w, int h) { this.w = w; this.h = h; pixels = new Color32[w * h]; }
        public Paper(Color32[] p, int w, int h) { pixels = p; this.w = w; this.h = h; }
        public Paper Copy() { return new Paper((Color32[])pixels.Clone(), w, h); }

        void Mix(int x, int y, Color32 c, float a)
        {
            if (x < 0 || y < 0 || x >= w || y >= h || a <= 0f) return;
            pixels[y * w + x] = Color32.Lerp(pixels[y * w + x], c, a);
        }

        public void Fill(int x0, int y0, int x1, int y1, Color32 c, float a)
        {
            for (int y = Mathf.Max(0, y0); y < Mathf.Min(h, y1); y++) for (int x = Mathf.Max(0, x0); x < Mathf.Min(w, x1); x++) Mix(x, y, c, a);
        }

        public void Disc(Vector2 p, float r, Color32 c)
        {
            for (int y = (int)(p.y - r - 1f); y <= p.y + r + 1f; y++)
                for (int x = (int)(p.x - r - 1f); x <= p.x + r + 1f; x++) Mix(x, y, c, Mathf.Clamp01(r + 0.5f - Vector2.Distance(new Vector2(x, y), p)));
        }

        public void Ring(Vector2 p, float r, float width, Color32 c)
        {
            for (int y = (int)(p.y - r - width); y <= p.y + r + width; y++)
                for (int x = (int)(p.x - r - width); x <= p.x + r + width; x++) Mix(x, y, c, Mathf.Clamp01(width * 0.5f + 0.5f - Mathf.Abs(Vector2.Distance(new Vector2(x, y), p) - r)));
        }

        /// <summary>Puts a square photo here, made smaller (the average of its pixels).</summary>
        public void PutSmaller(Color32[] from, int size, int left, int bottom, int small)
        {
            for (int y = 0; y < small; y++)
                for (int x = 0; x < small; x++)
                {
                    int x0 = x * size / small, x1 = Mathf.Max(x0 + 1, (x + 1) * size / small), y0 = y * size / small, y1 = Mathf.Max(y0 + 1, (y + 1) * size / small);
                    int r = 0, g = 0, b = 0, n = 0;
                    for (int j = y0; j < y1; j++) for (int i = x0; i < x1; i++) { Color32 c = from[j * size + i]; r += c.r; g += c.g; b += c.b; n++; }
                    pixels[(bottom + y) * w + left + x] = new Color32((byte)(r / n), (byte)(g / n), (byte)(b / n), 255);
                }
        }

        // Small letters made of 5 x 7 squares, with a dark box behind them
        public void Write(string text, int x, int y, int size, Color32 c)
        {
            text = text.ToUpperInvariant();
            int width = text.Length * 6 * size - size;
            x = Mathf.Clamp(x, size * 2, Mathf.Max(size * 2, w - width - size * 2)); y = Mathf.Clamp(y, size * 2, Mathf.Max(size * 2, h - size * 9));
            Fill(x - size, y - size, x + width + size, y + 8 * size, Black, 0.65f);
            for (int i = 0; i < text.Length; i++)
            {
                int which = Letters.IndexOf(text[i]);
                if (which < 0) continue;
                for (int row = 0; row < 7; row++)
                    for (int col = 0; col < 5; col++)
                        if ((Shapes[which * 7 + row] >> (4 - col) & 1) == 1)
                            Fill(x + (i * 6 + col) * size, y + (6 - row) * size, x + (i * 6 + col + 1) * size, y + (7 - row) * size, c, 1f);
            }
        }

        const string Letters = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ.-";
        static readonly byte[] Shapes =
        {
            14,17,19,21,25,17,14,  4,12,4,4,4,4,14,  14,17,1,2,4,8,31,  31,2,4,2,1,17,14,  2,6,10,18,31,2,2,  31,16,30,1,1,17,14,
            6,8,16,30,17,17,14,  31,1,2,4,8,8,8,  14,17,17,14,17,17,14,  14,17,17,15,1,2,12,
            14,17,17,31,17,17,17,  30,17,17,30,17,17,30,  14,17,16,16,16,17,14,  28,18,17,17,17,18,28,  31,16,16,30,16,16,31,  31,16,16,30,16,16,16,
            14,17,16,23,17,17,15,  17,17,17,31,17,17,17,  14,4,4,4,4,4,14,  7,2,2,2,2,18,12,  17,18,20,24,20,18,17,  16,16,16,16,16,16,31,
            17,27,21,21,17,17,17,  17,17,25,21,19,17,17,  14,17,17,17,17,17,14,  30,17,17,30,16,16,16,  14,17,17,17,21,18,13,  30,17,17,30,20,18,17,
            15,16,16,14,1,1,30,  31,4,4,4,4,4,4,  17,17,17,17,17,17,14,  17,17,17,17,17,10,4,  17,17,17,21,21,21,10,  17,17,10,4,10,17,17,
            17,17,17,10,4,4,4,  31,1,2,4,8,16,31,  0,0,0,0,0,12,12,  0,0,0,31,0,0,0,
        };
    }

    // ================================================================ the window

    Texture2D big, close;
    int openCol = -1, openRow = -1;
    bool showEmpty, fromSide;
    List<Spot> known;
    Vector3 picked; bool hasPicked;

    void OnEnable() { wantsMouseMove = true; }
    void OnDisable() { Forget(); }

    void Forget()
    {
        if (big != null) DestroyImmediate(big);
        if (close != null) DestroyImmediate(close);
        big = close = null; known = null;
    }

    static Texture2D Load(string path)
    {
        if (!File.Exists(path)) return null;
        var t = new Texture2D(2, 2, TextureFormat.RGB24, false) { hideFlags = HideFlags.HideAndDontSave };
        t.LoadImage(File.ReadAllBytes(path));
        return t;
    }

    void OnGUI()
    {
        // the buttons
        EditorGUILayout.BeginHorizontal();
        int size = EditorGUILayout.IntPopup("Patch size", patch, new[] { "100 m (many photos)", "200 m", "250 m", "400 m" }, new[] { 100, 200, 250, 400 }, GUILayout.Width(300f));
        if (size != patch) { patch = size; openCol = -1; Forget(); }
        angled = EditorGUILayout.ToggleLeft("Also from the side", angled, GUILayout.Width(130f));
        using (new EditorGUI.DisabledScope(Application.isPlaying))
            if (GUILayout.Button("Take the photos", GUILayout.Width(140f))) { openCol = -1; EditorApplication.delayCall += TakeAll; }
        if (Directory.Exists(Folder) && GUILayout.Button("Open the folder", GUILayout.Width(120f))) EditorUtility.RevealInFinder(Folder + "/Overview.jpg");
        GUILayout.FlexibleSpace();
        EditorGUILayout.EndHorizontal();

        if (Application.isPlaying) { EditorGUILayout.HelpBox("Stop the game first.", MessageType.Info); return; }
        if (!FindMap()) { EditorGUILayout.HelpBox("Open the map scene first.", MessageType.Info); return; }
        if (big == null) big = Load(Folder + (showEmpty ? "/Overview_Empty.jpg" : "/Overview.jpg"));
        if (big == null) { EditorGUILayout.HelpBox("No photos yet. Press \"Take the photos\" and wait a few minutes.", MessageType.Info); return; }
        if (!File.Exists(Folder + "/Patches/" + FileOf(Mathf.Max(0, openCol), Mathf.Max(0, openRow))) && !AnyPatchFits())
        { EditorGUILayout.HelpBox("These photos were taken with another patch size. Take them again, or choose that size.", MessageType.Warning); return; }
        if (known == null) known = FindSpots();

        EditorGUILayout.BeginHorizontal();
        bool e = GUILayout.Toggle(showEmpty, "Show empty land (orange)", "Button", GUILayout.Width(180f));
        if (e != showEmpty) { showEmpty = e; DestroyImmediate(big); big = null; Repaint(); }
        bool side = GUILayout.Toggle(fromSide, "Patch from the side", "Button", GUILayout.Width(150f));
        if (side != fromSide) { fromSide = side; OpenPatch(openCol, openRow); }
        if (hasPicked)
        {
            GUILayout.Label("x " + picked.x.ToString("F0") + "   y " + picked.y.ToString("F0") + "   z " + picked.z.ToString("F0"), EditorStyles.boldLabel, GUILayout.Width(190f));
            if (GUILayout.Button("Copy", GUILayout.Width(60f))) EditorGUIUtility.systemCopyBuffer = "x " + picked.x.ToString("F0") + ", z " + picked.z.ToString("F0");
        }
        GUILayout.FlexibleSpace();
        EditorGUILayout.EndHorizontal();
        if (big == null) return;

        // left: the whole map. Right: the patch
        Rect area = GUILayoutUtility.GetRect(10f, 10f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
        float s = Mathf.Min(area.width * 0.5f - 6f, area.height - 24f);
        if (s < 50f) return;
        Rect left = new Rect(area.x, area.y, s, s), right = new Rect(area.x + s + 12f, area.y, s, s), below = new Rect(area.x, area.y + s + 2f, area.width, 22f);
        GUI.DrawTexture(left, big);
        string text = "Click a patch on the left. Then click its photo: the Scene view goes there.";
        Vector2 mouse = Event.current.mousePosition;
        bool click = Event.current.type == EventType.MouseDown && Event.current.button == 0;

        if (openCol >= 0)
        {
            float c = s / count;
            Frame(new Rect(left.x + openCol * c, left.y + openRow * c, c, c));
            if (close != null) GUI.DrawTexture(right, close);
            else GUI.Label(right, "  " + NameOf(openCol, openRow) + ": only sea, or no photo from the side.");
        }
        if (left.Contains(mouse))
        {
            Vector2 at = min + new Vector2((mouse.x - left.x) / s, 1f - (mouse.y - left.y) / s) * (count * patch);
            text = Describe(at, 25f);
            if (click) { OpenPatch(Mathf.Clamp((int)((mouse.x - left.x) / s * count), 0, count - 1), Mathf.Clamp((int)((mouse.y - left.y) / s * count), 0, count - 1)); Event.current.Use(); }
        }
        else if (openCol >= 0 && close != null && right.Contains(mouse))
        {
            if (fromSide) text = "Switch off \"Patch from the side\" to click a place.";
            else
            {
                Vector2 at = CornerOf(openCol, openRow) + new Vector2((mouse.x - right.x) / s, 1f - (mouse.y - right.y) / s) * patch;
                text = Describe(at, 6f);
                if (click) { GoTo(at); Event.current.Use(); }
            }
        }
        GUI.Label(below, text);
        if (Event.current.type == EventType.MouseMove) Repaint();
    }

    bool AnyPatchFits()
    {
        for (int row = 0; row < count; row++) for (int col = 0; col < count; col++) if (File.Exists(Folder + "/Patches/" + FileOf(col, row))) return true;
        return false;
    }

    // "x 5472  z 4960   M1.5 Easy Money: the drop"
    string Describe(Vector2 at, float near)
    {
        string text = PatchAt(new Vector3(at.x, 0f, at.y)) + "    x " + at.x.ToString("F0") + "   z " + at.y.ToString("F0");
        Spot best = null; float d = float.MaxValue;
        foreach (var s in known)
        {
            float m = Vector2.Distance(at, new Vector2(s.pos.x, s.pos.z));
            if (m < d && m < Mathf.Max(near, s.radius)) { d = m; best = s; }
        }
        return best == null ? text : text + "        " + best.tag + "  " + best.name;
    }

    void OpenPatch(int col, int row)
    {
        openCol = col; openRow = row;
        if (close != null) DestroyImmediate(close);
        close = col < 0 ? null : Load(Folder + (fromSide ? "/Angled/" : "/Patches/") + FileOf(col, row));
        Repaint();
    }

    void GoTo(Vector2 at)
    {
        picked = new Vector3(at.x, Ground(at.x, at.y), at.y); hasPicked = true;
        var view = SceneView.lastActiveSceneView;
        if (view != null) view.LookAt(picked, Quaternion.Euler(40f, 0f, 0f), 25f);
    }

    static void Frame(Rect r)
    {
        var c = new Color(1f, 0.85f, 0.2f);
        EditorGUI.DrawRect(new Rect(r.x, r.y, r.width, 2f), c); EditorGUI.DrawRect(new Rect(r.x, r.yMax - 2f, r.width, 2f), c);
        EditorGUI.DrawRect(new Rect(r.x, r.y, 2f, r.height), c); EditorGUI.DrawRect(new Rect(r.xMax - 2f, r.y, 2f, r.height), c);
    }
}
