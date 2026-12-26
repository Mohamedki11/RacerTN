using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// RacerTN -> Harbour -> Put boats and rocks.  Run it after "Fix The Coast".
/// It walks along every road and path next to the sea and does two things:
///  1. ROCKS: where the ground falls steeply into the water, it covers the slope with grey rocks.
///  2. BOATS: where the water is deep enough and sheltered (land almost all around = a harbour), it parks a boat.
/// Press it again to make everything new. "Remove" takes it all away. The map itself is never changed.
/// </summary>
public static class HarbourMaker
{
    const string Folder = "Assets/Game/Harbour";                  // models and pictures
    const string RockMeshes = Folder + "/HarbourRocks.asset";     // made by this tool
    const string OsmJson = "Assets/Game/RawData/SidiBouSaid/osm_world.json";
    const int MaxBoats = 70;

    static Terrain[] terrains;
    static float sea;

    [MenuItem("RacerTN/Harbour/Put boats and rocks")]
    static void Make()
    {
        if (!Directory.Exists(Folder)) { EditorUtility.DisplayDialog("Harbour", "Put the Harbour folder in Assets/Game first.", "OK"); return; }
        var data = JsonUtility.FromJson<OsmWorldData>(File.ReadAllText(OsmJson));
        terrains = Object.FindObjectsByType<Terrain>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        if (terrains.Length == 0) { EditorUtility.DisplayDialog("Harbour", "Open the map scene first.", "OK"); return; }
        sea = SeaLevel();
        Clear();

        try
        {
            EditorUtility.DisplayProgressBar("Harbour", "Walking along the walls...", 0.3f);
            var walls = PointsNextToTheSea(data);
            int rocks = PutRocks(walls);
            EditorUtility.DisplayProgressBar("Harbour", "Parking the boats...", 0.8f);
            int boats = PutBoats(walls);
            EditorSceneManager.MarkAllScenesDirty();
            EditorUtility.DisplayDialog("Harbour", boats + " boats and " + rocks + " rocks.\n\nPress Ctrl+S to keep them.", "OK");
        }
        finally { EditorUtility.ClearProgressBar(); }
    }

    [MenuItem("RacerTN/Harbour/Remove boats and rocks")]
    static void Remove() { Clear(); EditorSceneManager.MarkAllScenesDirty(); }

    static void Clear()
    {
        foreach (string name in new[] { "Harbour Boats", "Harbour Rocks" })
        {
            var old = GameObject.Find(name);
            if (old != null) Object.DestroyImmediate(old);
        }
    }

    // ---------------------------------------------------------------- the walk

    /// <summary>One step of the walk: a place on the edge of a road, and the direction from the road to the water.</summary>
    struct Step { public Vector2 place, toWater; public float along; }

    static List<Step> PointsNextToTheSea(OsmWorldData data)
    {
        var steps = new List<Step>();
        foreach (var road in data.roads)
        {
            if (road.points == null || road.bridge || road.tunnel) continue;
            float width, shoulder; int layer;
            if (!RoadBuilder.RoadSpec(road, out width, out shoulder, out layer)) width = 4f;       // a walking path
            float along = 0f;
            for (int i = 0; i + 1 < road.points.Length; i++)
            {
                Vector2 a = road.points[i], b = road.points[i + 1];
                float length = Vector2.Distance(a, b);
                if (length < 0.1f) continue;
                Vector2 forward = (b - a) / length, side = new Vector2(-forward.y, forward.x);
                for (float s = 0f; s < length; s += 1f, along += 1f)
                {
                    Vector2 middle = a + forward * s;
                    float h = Ground(middle);
                    if (h < 0.3f || h > 2.5f) continue;                                             // only low roads, at the sea
                    foreach (int sign in new[] { -1, 1 })
                        steps.Add(new Step { place = middle + side * (sign * width * 0.5f), toWater = side * sign, along = along });
                }
            }
        }
        return steps;
    }

    // ---------------------------------------------------------------- rocks

    static int PutRocks(List<Step> walls)
    {
        var models = new Mesh[3];
        for (int i = 0; i < 3; i++) models[i] = Load("Rock_" + (i + 1));
        Material grey = Paint("Harbour_Rock", 0.15f);
        var random = new System.Random(5);
        var taken = new HashSet<Vector2Int>();                       // one rock per 90 cm square, so they don't pile up
        var tiles = new Dictionary<Vector2Int, List<CombineInstance>>();
        int count = 0;

        foreach (var w in walls)
        {
            float shore = DistanceToWater(w);
            if (shore < 0f) continue;                                // flat beach or no water: no rocks
            for (float d = Mathf.Max(1.2f, shore - 1.6f); d < shore + 2.6f; d += 0.8f)
            {
                Vector2 p = w.place + w.toWater * (d + Random(random, -0.3f, 0.3f));
                float h = Ground(p);
                var square = new Vector2Int(Mathf.FloorToInt(p.x / 0.9f), Mathf.FloorToInt(p.y / 0.9f));
                if (h > 1f || h < -1.6f || !taken.Add(square)) continue;

                float size = Random(random, 0.55f, 1.05f);
                var place = Matrix4x4.TRS(new Vector3(p.x, sea + h + size * 0.15f, p.y),
                                          Quaternion.Euler(Random(random, -25f, 25f), Random(random, 0f, 360f), Random(random, -25f, 25f)), Vector3.one * size);
                var tile = new Vector2Int(Mathf.FloorToInt(p.x / 60f), Mathf.FloorToInt(p.y / 60f));
                if (!tiles.ContainsKey(tile)) tiles[tile] = new List<CombineInstance>();
                tiles[tile].Add(new CombineInstance { mesh = models[random.Next(3)], transform = place });
                count++;
            }
        }

        // All rocks of a 60 m square become one mesh: hundreds of rocks, one thing to draw
        AssetDatabase.DeleteAsset(RockMeshes);
        var root = new GameObject("Harbour Rocks");
        bool first = true;
        foreach (var tile in tiles)
        {
            var mesh = new Mesh { name = "Rocks_" + tile.Key.x + "_" + tile.Key.y, indexFormat = IndexFormat.UInt32 };
            mesh.CombineMeshes(tile.Value.ToArray());
            if (first) AssetDatabase.CreateAsset(mesh, RockMeshes); else AssetDatabase.AddObjectToAsset(mesh, RockMeshes);
            first = false;
            var go = new GameObject(mesh.name);
            go.transform.SetParent(root.transform);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = grey;
            go.AddComponent<MeshCollider>().sharedMesh = mesh;           // so the car can't drive through them
            go.isStatic = true;
        }
        AssetDatabase.SaveAssets();
        return count;
    }

    // How far the water is from the road edge. -1 = no water near, or a flat beach.
    static float DistanceToWater(Step w)
    {
        for (float d = 0.5f; d < 9f; d += 0.5f)
            if (Ground(w.place + w.toWater * d) < 0f)
                return Ground(w.place + w.toWater * (d + 3f)) < -0.9f ? d : -1f;       // 3 m further it must be deep
        return -1f;
    }

    // ---------------------------------------------------------------- boats

    static int PutBoats(List<Step> walls)
    {
        Mesh small = Load("Boat_Fishing"), cabin = Load("Boat_Cabin"), sail = Load("Boat_Sail");
        Material[] fishing = { Paint("Fishing_Blue", 0.35f), Paint("Fishing_White", 0.35f), Paint("Fishing_Sky", 0.35f) };
        Material[] sailing = { Paint("Sail_White", 0.75f), Paint("Sail_White", 0.75f), Paint("Sail_Navy", 0.75f) };
        var random = new System.Random(11);
        var root = new GameObject("Harbour Boats").transform;
        var parked = new List<Vector3>();                             // x, z and radius of every boat

        foreach (var w in walls)
        {
            if (parked.Count >= MaxBoats) break;
            float shore = DistanceToWater(w);
            if (shore < 0f) continue;

            // 25 m of fishing boats, then 25 m of sailing boats, and so on: like in a real harbour
            bool isSail = Mathf.FloorToInt(w.along / 25f) % 2 == 1;
            bool isCabin = !isSail && random.Next(3) == 0;
            float length = isSail ? 9.6f : isCabin ? 8.6f : 6.2f, wide = isSail ? 3.1f : isCabin ? 2.9f : 2.2f;

            // the back of the boat looks at the wall, the front at the open water
            Vector2 back = w.place + w.toWater * (shore + 3.2f), middle = back + w.toWater * (length * 0.5f);
            if (Ground(back) > -0.8f || Ground(middle) > -1f || Ground(back + w.toWater * length) > -1f) continue;
            if (!Free(parked, back, w.toWater, length, wide) || !Sheltered(middle)) continue;
            if (random.Next(7) == 0) { parked.Add(new Vector3(middle.x, middle.y, wide * 0.6f)); continue; }      // an empty place here and there

            AddBoat(root, isSail ? sail : isCabin ? cabin : small, isSail ? sailing[random.Next(3)] : fishing[random.Next(3)], back, w.toWater, random);
            for (float d = 0.5f; d < length; d += 1.5f) { Vector2 p = back + w.toWater * d; parked.Add(new Vector3(p.x, p.y, wide * 0.5f)); }
        }

        int boats = root.childCount;
        root.gameObject.AddComponent<HarbourBoats>();
        return boats;
    }

    static void AddBoat(Transform root, Mesh model, Material paint, Vector2 back, Vector2 forward, System.Random random)
    {
        var go = new GameObject(model.name + "_" + root.childCount);
        go.transform.SetParent(root);
        go.transform.position = new Vector3(back.x, sea - 0.03f, back.y);
        go.transform.rotation = Quaternion.LookRotation(new Vector3(forward.x, 0f, forward.y)) * Quaternion.Euler(0f, Random(random, -4f, 4f), 0f);
        go.AddComponent<MeshFilter>().sharedMesh = model;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = paint;
        go.AddComponent<LODGroup>().SetLODs(new[] { new LOD(0.012f, new Renderer[] { r }) });         // very far = not drawn
    }

    // Sheltered = when you look around from here, there is land in almost every direction
    static bool Sheltered(Vector2 p)
    {
        int land = 0;
        for (int i = 0; i < 16; i++)
        {
            float angle = i * Mathf.PI / 8f;
            var dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            for (float d = 4f; d < 260f; d += 2f)
                if (Ground(p + dir * d) > 0.2f) { land++; break; }
        }
        return land >= 13;
    }

    static bool Free(List<Vector3> parked, Vector2 back, Vector2 forward, float length, float wide)
    {
        for (float d = 0.5f; d < length; d += 1.5f)
        {
            Vector2 p = back + forward * d;
            foreach (var other in parked)
                if ((new Vector2(other.x, other.y) - p).magnitude < other.z + wide * 0.5f + 0.7f) return false;
        }
        return true;
    }

    // ---------------------------------------------------------------- small helpers

    /// <summary>Height of the ground above the sea (negative = under water).</summary>
    static float Ground(Vector2 p)
    {
        foreach (var t in terrains)
        {
            Vector3 o = t.transform.position, s = t.terrainData.size;
            if (p.x >= o.x && p.x <= o.x + s.x && p.y >= o.z && p.y <= o.z + s.z)
                return t.terrainData.GetInterpolatedHeight((p.x - o.x) / s.x, (p.y - o.z) / s.z) + o.y - sea;
        }
        return -30f;
    }

    static float SeaLevel()
    {
        foreach (var r in Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (r.sharedMaterial != null && r.sharedMaterial.shader.name == "RacerTN/Ocean") return r.transform.position.y;
        return 0f;
    }

    static float Random(System.Random random, float from, float to) { return Mathf.Lerp(from, to, (float)random.NextDouble()); }

    static Mesh Load(string name)
    {
        string path = Folder + "/" + name + ".obj";
        var import = AssetImporter.GetAtPath(path) as ModelImporter;
        if (import != null && !import.isReadable) { import.isReadable = true; import.SaveAndReimport(); }     // needed to join the rocks
        foreach (var o in AssetDatabase.LoadAllAssetsAtPath(path))
            if (o is Mesh) return (Mesh)o;
        throw new System.Exception("Model not found: " + path);
    }

    // A simple material with one picture on it
    static Material Paint(string picture, float shine)
    {
        string path = Folder + "/" + picture + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(m, path);
        }
        m.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "/" + picture + ".png"));
        m.SetFloat("_Smoothness", shine);
        m.enableInstancing = true;
        EditorUtility.SetDirty(m);
        return m;
    }
}
