using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Replaces the grey town floor of a patch: cobbled lanes and squares, gardens with walls of white painted stone,
/// studded doors, iron gates, bougainvillea, pots and trees. GardenMaker plans it, this script puts it in the scene.
/// </summary>
public class GardensDetail : WorldDetail
{
    public const string StoneLayer = "Paving_Stone";                              // RoadSurface knows this name as paving
    const float StoneSize = 2.2f;                                                 // metres that one picture of cobbles covers

    // the village squares: patch, middle (x, z) and radius
    public static readonly Dictionary<string, Vector3> Squares = new Dictionary<string, Vector3> { { "H6", new Vector3(5546f, 4881f, 22f) } };

    public override string Title { get { return "Lanes and gardens"; } }
    public override int Order { get { return 0; } }

    public override string Build(Patch patch, Transform parent)
    {
        if (patch.townSquares < 400) return "no grey town floor here, so nothing was changed";
        var materials = new[]                                                     // the same order as GardenMaker.Look
        {
            Patch.Picture("WhiteStone", "Wall_WhiteStone", Color.white, 0.06f, false), Patch.Picture("WhitePlaster", "Plaster_White", Color.white, 0.06f, false),
            Patch.Picture("CarvedStone", "Stone_Carved", Color.white, 0.08f, false), Patch.Picture("StuddedDoor", "Door_Studs", Color.white, 0.32f, false),
            Patch.Picture("BluePaint", null, new Color(0.07f, 0.31f, 0.62f), 0.3f, false), Patch.Picture("Flowers", "Flowers", Color.white, 0.05f, true)
        };
        TerrainLayer stone = Cobbles();

        // ---- plan
        var tiles = new Dictionary<Vector2Int, Dictionary<GardenMaker.Look, GardenMaker.Part>>();
        var maker = new GardenMaker(patch.map, patch.keepFree, patch.n, patch.n, Patch.Cell, patch.start, Patch.Ground, (look, p) =>
        {
            var key = new Vector2Int(Mathf.FloorToInt(p.x / 100f), Mathf.FloorToInt(p.z / 100f));      // one mesh per 100 m, so the far ones are not drawn
            Dictionary<GardenMaker.Look, GardenMaker.Part> tile; GardenMaker.Part part;
            if (!tiles.TryGetValue(key, out tile)) tiles[key] = tile = new Dictionary<GardenMaker.Look, GardenMaker.Part>();
            if (!tile.TryGetValue(look, out part)) tile[look] = part = new GardenMaker.Part();
            return part;
        }, 7);
        Vector3 square;
        if (Squares.TryGetValue(patch.name, out square)) { maker.square = new Vector2(square.x, square.y); maker.squareRadius = square.z; }
        maker.Plan();
        maker.Build();
        patch.plan = maker;

        // ---- build
        int triangles = 0;
        foreach (var tile in tiles) triangles += SaveWalls(patch, parent, tile.Key, tile.Value, materials);
        PlaceProps(maker.props, parent);
        int plants = Plant(maker.plants, parent);
        PaintGround(patch, stone);
        return maker.gardens + " gardens, " + Mathf.RoundToInt(maker.wallMetres) + " m of wall, " + maker.gates + " gates, " + maker.flowers + " bougainvilleas, " + plants + " plants, " + triangles + " triangles";
    }

    static int SaveWalls(Patch patch, Transform parent, Vector2Int key, Dictionary<GardenMaker.Look, GardenMaker.Part> tile, Material[] materials)
    {
        var origin = new Vector3(key.x * 100f, 0f, key.y * 100f);
        var verts = new List<Vector3>(); var normals = new List<Vector3>(); var uvs = new List<Vector2>();
        var used = new List<Material>(); var lists = new List<List<int>>(); var solid = new List<int>();
        for (int k = 0; k < materials.Length; k++)
        {
            GardenMaker.Part p;
            if (!tile.TryGetValue((GardenMaker.Look)k, out p)) continue;
            int first = verts.Count;
            foreach (var v in p.verts) verts.Add(v - origin);
            normals.AddRange(p.normals); uvs.AddRange(p.uvs);
            var tris = new List<int>();
            foreach (int i in p.tris) tris.Add(i + first);
            used.Add(materials[k]); lists.Add(tris);
            var look = (GardenMaker.Look)k;                                       // flowers and the edges of the stones don't stop the car
            if (look == GardenMaker.Look.WhiteStone || look == GardenMaker.Look.Plaster || look == GardenMaker.Look.Door) solid.AddRange(tris);
        }
        string name = "Gardens_" + patch.name + "_" + key.x + "_" + key.y;
        var mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
        mesh.SetVertices(verts); mesh.SetNormals(normals); mesh.SetUVs(0, uvs);
        mesh.subMeshCount = lists.Count;
        int count = 0;
        for (int k = 0; k < lists.Count; k++) { mesh.SetTriangles(lists[k], k); count += lists[k].Count / 3; }
        mesh.RecalculateBounds(); mesh.RecalculateTangents();
        patch.SaveMesh(mesh);
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.position = origin;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterials = used.ToArray();
        if (solid.Count > 0)
        {
            var wall = new Mesh { name = name + "_Solid", indexFormat = IndexFormat.UInt32 };
            wall.SetVertices(verts); wall.SetTriangles(solid, 0); wall.RecalculateBounds();
            patch.SaveMesh(wall);
            go.AddComponent<MeshCollider>().sharedMesh = wall;
        }
        return count;
    }

    // ================================================================ gates and pots

    static void PlaceProps(List<GardenMaker.Placed> list, Transform parent)
    {
        var iron = Patch.Picture("BlueIron", null, new Color(0.04f, 0.22f, 0.52f), 0.5f, false);
        var clay = Patch.Picture("Clay", "Pot_Clay", Color.white, 0.12f, false);
        var group = new GameObject("Gates and pots").transform;
        group.SetParent(parent, false);
        foreach (var p in list)
        {
            bool gate = p.prop == GardenMaker.Prop.IronGate;
            var go = new GameObject(gate ? "Iron gate" : "Pot");
            go.transform.SetParent(group, false);
            go.transform.position = p.pos;
            go.transform.rotation = Quaternion.LookRotation(p.forward);
            go.transform.localScale = gate ? new Vector3(1f, 0.8f, 1f) : new Vector3(p.scale, p.scale, p.scale);
            var near = Shape(go.transform, gate ? "IronGate" : "ClayPot", gate ? iron : clay);
            var lods = go.AddComponent<LODGroup>();
            if (gate)
            {
                var far = Shape(go.transform, "IronGate_Far", iron);              // simple bars when you are not close
                lods.SetLODs(new[] { new LOD(0.10f, new Renderer[] { near }), new LOD(0.012f, new Renderer[] { far }) });
                var box = go.AddComponent<BoxCollider>();
                box.center = new Vector3(0f, 1.4f, 0f); box.size = new Vector3(3f, 2.8f, 0.12f);
            }
            else lods.SetLODs(new[] { new LOD(0.006f, new Renderer[] { near }) });
            lods.RecalculateBounds();
        }
    }

    public static Renderer Shape(Transform parent, string model, Material material)
    {
        var source = Patch.Asset<GameObject>(model);
        if (source == null) throw new Exception("the model " + model + " is missing. Copy the whole WorldDetails folder into Assets/Game.");
        var go = new GameObject(model);
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = source.GetComponentInChildren<MeshFilter>().sharedMesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterials = new[] { material };
        return r;
    }

    static int Plant(List<GardenMaker.Plant> list, Transform parent)
    {
        var prefabs = new[] { Patch.Asset<GameObject>("Tree_Olive"), Patch.Asset<GameObject>("Tree_Palm"), Patch.Asset<GameObject>("Tree_Bougainvillea") };
        if (prefabs[0] == null || prefabs[1] == null || prefabs[2] == null) Debug.LogWarning("World Details: some trees are missing (Tree_Olive, Tree_Palm, Tree_Bougainvillea in Assets/Game/TreePrefabs), so those plants are left out.");
        var group = new GameObject("Plants").transform;
        group.SetParent(parent, false);
        int count = 0;
        foreach (var p in list)
        {
            var prefab = prefabs[(int)p.kind];
            if (prefab == null) continue;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, group);
            go.transform.position = new Vector3(p.pos.x, Patch.Ground(p.pos.x, p.pos.y) - 0.04f, p.pos.y);
            go.transform.rotation = Quaternion.Euler(0f, count * 137.5f % 360f, 0f);
            go.transform.localScale = go.transform.localScale * p.scale;
            count++;
        }
        return count;
    }

    // ================================================================ paint

    static TerrainLayer Cobbles()
    {
        string path = Patch.Folder + "/Materials/" + StoneLayer + ".terrainlayer";
        var layer = AssetDatabase.LoadAssetAtPath<TerrainLayer>(path);
        if (layer != null) return layer;
        Patch.MakeFolder(Patch.Folder + "/Materials");
        layer = new TerrainLayer
        {
            diffuseTexture = Patch.Texture("Paving_Cobbles", false, false), normalMapTexture = Patch.Texture("Paving_Cobbles_normal", true, false),
            normalScale = 1f, tileSize = new Vector2(StoneSize, StoneSize), smoothness = 0.1f, metallic = 0f
        };
        AssetDatabase.CreateAsset(layer, path);
        return layer;
    }

    static void PaintGround(Patch patch, TerrainLayer stone)
    {
        foreach (var t in Terrain.activeTerrains)                                 // the terrains under this patch need the stone in their list
        {
            Vector3 p = t.transform.position, s = t.terrainData.size;
            if (p.x >= patch.corner.x + Patch.Size || p.z >= patch.corner.y + Patch.Size || p.x + s.x <= patch.corner.x || p.z + s.z <= patch.corner.y) continue;
            var layers = new List<TerrainLayer>(t.terrainData.terrainLayers);
            if (layers.Contains(stone)) continue;
            layers.Add(stone);
            t.terrainData.terrainLayers = layers.ToArray();
        }
        TerrainData last = null;
        int grey = -1, paving = -1;
        PatchBackup.EditPaint(patch, (td, paint, j, i, x, z) =>
        {
            if (td != last) { last = td; grey = Patch.GreyFloor(td); paving = Array.IndexOf(td.terrainLayers, stone); }
            if (grey < 0 || paving < 0 || paint[j, i, grey] < 0.01f) return;
            float was = paint[j, i, grey], grass, stones;
            Around(patch, x, z, out grass, out stones);
            paint[j, i, grey] = was * (1f - grass - stones);
            paint[j, i, 1] += was * grass;                                        // layer 1 = grass
            paint[j, i, paving] += was * stones;
        });
        PatchBackup.AddGrass(patch, (x, z) =>
        {
            int a = Mathf.FloorToInt((x - patch.start.x) / Patch.Cell), b = Mathf.FloorToInt((z - patch.start.y) / Patch.Cell);
            if (a < 0 || b < 0 || a >= patch.n || b >= patch.n) return false;
            var f = patch.map[b * patch.n + a];
            return f == GardenMaker.Floor.Garden || f == GardenMaker.Floor.Land;
        });
    }

    // How much grass and how much stone there is around a place (soft edges). Houses and roads don't count.
    static void Around(Patch patch, float x, float z, out float grass, out float stones)
    {
        int edge = Mathf.RoundToInt(Patch.Margin / Patch.Cell);                   // squares outside the patch don't count, so neighbours join without a line
        int cx = Mathf.FloorToInt((x - patch.start.x) / Patch.Cell), cy = Mathf.FloorToInt((z - patch.start.y) / Patch.Cell), g = 0, s = 0, all = 0;
        for (int j = -2; j <= 2; j++)
            for (int i = -2; i <= 2; i++)
            {
                int a = cx + i, b = cy + j;
                if (a < edge || b < edge || a >= patch.n - edge || b >= patch.n - edge) continue;
                var f = patch.map[b * patch.n + a];
                if (f == GardenMaker.Floor.House || f == GardenMaker.Floor.Road) continue;
                all++;
                if (f == GardenMaker.Floor.Garden || f == GardenMaker.Floor.Land) g++;
                if (f == GardenMaker.Floor.Paving) s++;
            }
        grass = all > 0 ? g / (float)all : 0f; stones = all > 0 ? s / (float)all : 0f;
    }
}
