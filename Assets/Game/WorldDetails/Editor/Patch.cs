using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// One square of the map (H6, G6... the same names as in Map Photos) with everything a detail needs to know about it:
/// where it is, what is on the ground, which places belong to a mission, and helpers to find assets and save meshes.
/// </summary>
public class Patch
{
    public const string Folder = "Assets/Game/WorldDetails";
    public const float Size = 200f, Cell = 0.5f, Margin = 15f;                 // the grid reaches 15 m into the neighbours

    public string name;
    public Vector2 corner;                                                     // south-west corner (x, z)
    public Vector2 start;                                                      // the same for the grid
    public int n;                                                              // the grid has n x n squares of 0.5 m
    public GardenMaker.Floor[] map;                                            // what is on every square
    public bool[] keepFree;                                                    // mission places, lamps, trees: never build here
    public GardenMaker plan;                                                   // made by GardensDetail: the others stand on its lanes
    public readonly List<SquareMaker.Item> extra = new List<SquareMaker.Item>(); // tables and chairs that a monument asks for
    public int missionPlaces, townSquares;

    /// <summary>Finds the patch in the open scene. Null = there is no patch with that name.</summary>
    public static Patch Find(string name)
    {
        var terrains = Terrain.activeTerrains;
        if (terrains == null || terrains.Length == 0) { Debug.LogError("World Details: open the map scene first."); return null; }
        Vector2 a = new Vector2(float.MaxValue, float.MaxValue), b = -a;
        foreach (var t in terrains)
        {
            Vector3 p = t.transform.position, z = t.terrainData.size;
            a = Vector2.Min(a, new Vector2(p.x, p.z)); b = Vector2.Max(b, new Vector2(p.x + z.x, p.z + z.z));
        }
        int count = Mathf.CeilToInt(Mathf.Max(b.x - a.x, b.y - a.y) / Size - 0.01f), row;
        if (name.Length < 2 || name[0] < 'A' || name[0] >= 'A' + count || !int.TryParse(name.Substring(1), out row) || row < 1 || row > count)
        { Debug.LogError("World Details: \"" + name + "\" is not a patch. Write a letter and a number, like H6."); return null; }
        var patch = new Patch { name = name, corner = a + new Vector2((name[0] - 'A') * Size, (count - row) * Size) };
        patch.start = patch.corner - new Vector2(Margin, Margin);
        return patch;
    }

    // ================================================================ the ground

    public static Terrain TerrainAt(float x, float z)
    {
        foreach (var t in Terrain.activeTerrains)
        {
            Vector3 p = t.transform.position, s = t.terrainData.size;
            if (x >= p.x && x < p.x + s.x && z >= p.z && z < p.z + s.z) return t;
        }
        return null;
    }

    public static float Ground(float x, float z)
    {
        var t = TerrainAt(x, z);
        return t == null ? 0f : t.SampleHeight(new Vector3(x, 0f, z)) + t.transform.position.y;
    }

    /// <summary>Looks at the scene from above, square by square.</summary>
    public void Scan()
    {
        Physics.SyncTransforms();
        n = Mathf.RoundToInt((Size + Margin * 2f) / Cell);
        map = new GardenMaker.Floor[n * n];
        keepFree = new bool[n * n];
        townSquares = 0;
        var paints = new Dictionary<Terrain, float[,,]>();
        for (int y = 0; y < n; y++)
        {
            if (y % 40 == 0) EditorUtility.DisplayProgressBar("World Details", "Looking at " + name + "...", 0.4f * y / n);
            for (int x = 0; x < n; x++)
            {
                float wx = start.x + (x + 0.5f) * Cell, wz = start.y + (y + 0.5f) * Cell;
                var t = TerrainAt(wx, wz);
                if (t == null) continue;
                int i = y * n + x;
                map[i] = What(t, wx, wz, paints, ref keepFree[i]);
                bool inside = wx >= corner.x && wx < corner.x + Size && wz >= corner.y && wz < corner.y + Size;
                if (map[i] == GardenMaker.Floor.Town) { if (inside) townSquares++; else map[i] = GardenMaker.Floor.Outside; }
            }
        }
        KeepMissionsFree();
        MonumentsDetail.KeepFree(this);
    }

    static GardenMaker.Floor What(Terrain t, float x, float z, Dictionary<Terrain, float[,,]> paints, ref bool keep)
    {
        float g = Ground(x, z);
        RaycastHit hit;
        if (Physics.Raycast(new Vector3(x, g + 80f, z), Vector3.down, out hit, 79.7f, ~0, QueryTriggerInteraction.Ignore) && !(hit.collider is TerrainCollider))
        {
            string name = hit.collider.name;
            if (name.StartsWith("Buildings")) return GardenMaker.Floor.House;
            if (name.StartsWith("Roads")) return GardenMaker.Floor.Road;
            if (hit.point.y > g + 0.3f) keep = true;                              // a lamp, a tree, a rock, a car: nothing is built here
        }
        float[,,] paint;
        var td = t.terrainData;
        if (!paints.TryGetValue(t, out paint)) paints[t] = paint = td.GetAlphamaps(0, 0, td.alphamapWidth, td.alphamapHeight);
        int i = Mathf.Clamp(Mathf.RoundToInt((x - t.transform.position.x) / td.size.x * td.alphamapWidth), 0, td.alphamapWidth - 1);
        int j = Mathf.Clamp(Mathf.RoundToInt((z - t.transform.position.z) / td.size.z * td.alphamapHeight), 0, td.alphamapHeight - 1);
        if (td.alphamapLayers > 3 && paint[j, i, 3] > 0.4f) return GardenMaker.Floor.Road;      // layer 3 = asphalt
        int grey = GreyFloor(td);
        return grey >= 0 && paint[j, i, grey] > 0.5f ? GardenMaker.Floor.Town : GardenMaker.Floor.Outside;
    }

    /// <summary>The paint that the Terrain Builder uses for the town: a name like "paved", or else layer 4.</summary>
    public static int GreyFloor(TerrainData td)
    {
        var l = td.terrainLayers;
        for (int i = 4; i < l.Length; i++)
        {
            if (l[i] == null || l[i].name == GardensDetail.StoneLayer) continue;
            string s = l[i].name.ToLowerInvariant();
            if (s.Contains("pav") || s.Contains("town") || s.Contains("concrete")) return i;
        }
        return l.Length > 4 && l[4] != null && l[4].name != GardensDetail.StoneLayer ? 4 : -1;
    }

    void KeepMissionsFree()
    {
        var places = new List<Vector3>();                                       // x, z, radius
        Action<Transform, float> Add = (t, r) => { if (t != null) places.Add(new Vector3(t.position.x, t.position.z, r)); };
        foreach (var s in All<MissionStop>()) if (s.completeWhen == MissionStop.CompleteWhen.Arrive) Add(s.transform, s.radius + 5f);
        foreach (var m in All<MissionPickup>()) { Add(m.transform, 10f); Add(m.startPoint, 10f); Add(m.dropoff, m.dropoffRadius + 5f); }
        foreach (var c in All<Cutscene>()) if (c.shots != null) foreach (var s in c.shots) { Add(s.from, 14f); Add(s.to, 14f); }
        foreach (var a in All<CutsceneActor>()) Add(a.transform, 8f);
        foreach (var p in All<CarPlacer>()) Add(p.transform, 10f);
        missionPlaces = 0;
        foreach (var p in places)
        {
            int cx = Mathf.FloorToInt((p.x - start.x) / Cell), cy = Mathf.FloorToInt((p.y - start.y) / Cell), r = Mathf.CeilToInt(p.z / Cell);
            if (cx >= 0 && cy >= 0 && cx < n && cy < n) missionPlaces++;
            for (int y = Mathf.Max(0, cy - r); y <= Mathf.Min(n - 1, cy + r); y++)
                for (int x = Mathf.Max(0, cx - r); x <= Mathf.Min(n - 1, cx + r); x++)
                    if ((x - cx) * (x - cx) + (y - cy) * (y - cy) <= r * r) keepFree[y * n + x] = true;
        }
    }

    static T[] All<T>() where T : UnityEngine.Object { return UnityEngine.Object.FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None); }

    // ================================================================ assets

    /// <summary>Finds an asset by its exact name, first in the World Details folder.</summary>
    public static T Asset<T>(string name) where T : UnityEngine.Object
    {
        T found = null;
        foreach (string id in AssetDatabase.FindAssets(name))
        {
            string path = AssetDatabase.GUIDToAssetPath(id);
            if (Path.GetFileNameWithoutExtension(path) != name) continue;
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);                   // null when it has the right name but is another kind of asset
            if (asset != null && (found == null || path.StartsWith(Folder + "/"))) found = asset;
        }
        return found;
    }

    /// <summary>A material with one of our pictures. It is made only once, so what you change in it later stays.</summary>
    public static Material Picture(string name, string picture, Color colour, float smoothness, bool leaves, bool bumps = true)
    {
        string path = Folder + "/Materials/" + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m != null) return m;
        MakeFolder(Folder + "/Materials");
        m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name };
        m.SetColor("_BaseColor", colour);
        m.SetFloat("_Smoothness", smoothness);
        if (picture != null)
        {
            m.SetTexture("_BaseMap", Texture(picture, false, leaves));
            if (!leaves && bumps) { m.SetTexture("_BumpMap", Texture(picture + "_normal", true, false)); m.EnableKeyword("_NORMALMAP"); }
        }
        if (leaves)                                                               // see-through around the petals, visible from both sides
        {
            m.SetFloat("_AlphaClip", 1f); m.SetFloat("_Cutoff", 0.4f); m.SetFloat("_Cull", 0f);
            m.EnableKeyword("_ALPHATEST_ON"); m.doubleSidedGI = true; m.SetOverrideTag("RenderType", "TransparentCutout");
            m.renderQueue = (int)RenderQueue.AlphaTest;
        }
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    /// <summary>A picture that is not lit by the sun (what you see through a dark door).</summary>
    public static Material Flat(string name, string picture)
    {
        string path = Folder + "/Materials/" + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m != null) return m;
        MakeFolder(Folder + "/Materials");
        m = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { name = name };
        m.SetTexture("_BaseMap", Texture(picture, false, false));
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    public static Texture2D Texture(string name, bool bumps, bool leaves)
    {
        var t = Asset<Texture2D>(name);
        if (t == null) throw new Exception("the picture " + name + " is missing. Copy the whole WorldDetails folder into Assets/Game.");
        var import = AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(t)) as TextureImporter;
        if (import != null && (bumps && import.textureType != TextureImporterType.NormalMap || leaves && !import.mipMapsPreserveCoverage || import.anisoLevel < 4))
        {
            if (bumps) import.textureType = TextureImporterType.NormalMap;
            if (leaves) { import.alphaIsTransparency = true; import.mipMapsPreserveCoverage = true; import.alphaTestReferenceValue = 0.4f; }     // or the flowers disappear far away
            import.anisoLevel = 4;
            import.SaveAndReimport();
        }
        return t;
    }

    public void SaveMesh(Mesh m)
    {
        MakeFolder(Folder + "/Built");
        string path = Folder + "/Built/" + m.name + ".asset";
        AssetDatabase.DeleteAsset(path);
        AssetDatabase.CreateAsset(m, path);
    }

    public static void MakeFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string up = Path.GetDirectoryName(path).Replace('\\', '/');
        MakeFolder(up);
        AssetDatabase.CreateFolder(up, Path.GetFileName(path));
    }
}
