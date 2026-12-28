using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Puts the village things in the scene: the square with its fountain and café, benches and lamps in the lanes.
/// SquareMaker decides where. Chairs and tables are loose, so the car can throw them; everything else is solid.
/// </summary>
public class SquareDetail : WorldDetail
{
    public override string Title { get { return "Square, cafes, benches and lamps"; } }
    public override int Order { get { return 10; } }

    Material white, whiteStone, tiles, flowerTiles, water, jets, soil, blueIron, blackIron, glass, wood, blueBench, table, blueChair, plastic, bluePaint;
    Transform group;
    readonly List<Vector3> bulbs = new List<Vector3>();

    public override string Build(Patch patch, Transform parent)
    {
        if (patch.plan == null) return "nothing, because it needs \"Lanes and gardens\" ticked too";
        Materials();
        group = parent;
        bulbs.Clear();
        var maker = new SquareMaker(patch.map, patch.keepFree, patch.n, Patch.Cell, patch.start, patch.plan, Patch.Ground, 11);
        Vector3 square;
        if (GardensDetail.Squares.TryGetValue(patch.name, out square)) maker.Square(new Vector2(square.x, square.y), square.z);
        maker.Lanes(patch.corner, Patch.Size);
        maker.items.AddRange(patch.extra);                                        // the tables in front of a monument

        var count = new Dictionary<SquareMaker.Thing, int>();
        foreach (var it in maker.items)
        {
            Place(it);
            int c; count.TryGetValue(it.thing, out c); count[it.thing] = c + 1;
        }
        if (bulbs.Count > 0 || count.ContainsKey(SquareMaker.Thing.Fountain))
        {
            var life = parent.gameObject.AddComponent<VillageLife>();              // lights at night, moving water, the sound
            life.bulbs = bulbs.ToArray();
            life.glass = glass;
        }
        string text = "";
        foreach (var c in count) text += (text == "" ? "" : ", ") + c.Value + " " + c.Key;
        return text == "" ? "no good place found" : text;
    }

    void Materials()
    {
        white = Patch.Picture("WhitePlaster", "Plaster_White", Color.white, 0.06f, false); whiteStone = Patch.Picture("WhiteStone", "Wall_WhiteStone", Color.white, 0.06f, false);
        tiles = Patch.Picture("TilesBlue", "Tiles_Blue", Color.white, 0.75f, false); flowerTiles = Patch.Picture("TilesFlower", "Tiles_Flower", Color.white, 0.75f, false);
        water = Patch.Picture("Water", "Water", Color.white, 0.95f, false); jets = Patch.Picture("WaterJet", "WaterJet", Color.white, 0.8f, true);
        soil = Patch.Picture("Soil", null, new Color(0.24f, 0.15f, 0.09f), 0.02f, false);
        blueIron = Patch.Picture("BlueIron", null, new Color(0.04f, 0.22f, 0.52f), 0.5f, false); blackIron = Patch.Picture("BlackIron", null, new Color(0.035f, 0.037f, 0.04f), 0.45f, false);
        wood = Patch.Picture("BenchWood", "Bench_Wood", Color.white, 0.25f, false); blueBench = Patch.Picture("BenchBlue", "Bench_Blue", Color.white, 0.25f, false);
        table = Patch.Picture("TableWood", "Table_Wood", Color.white, 0.3f, false); blueChair = Patch.Picture("ChairBlue", "Chair_Blue", Color.white, 0.25f, false);
        plastic = Patch.Picture("WhitePlastic", "Chair_White", Color.white, 0.5f, false);
        bluePaint = Patch.Picture("BluePaint", null, new Color(0.07f, 0.31f, 0.62f), 0.3f, false);
        glass = Glass();
    }

    public static Material Glass()
    {
        var m = Patch.Picture("LampGlass", null, new Color(0.62f, 0.60f, 0.52f), 0.85f, false);
        m.EnableKeyword("_EMISSION");                                             // so the build keeps the glowing version
        m.SetColor("_EmissionColor", Color.white * 0.01f);
        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        return m;
    }

    void Place(SquareMaker.Item it)
    {
        switch (it.thing)
        {
            case SquareMaker.Thing.Fountain:
            {
                var go = Make(it, "Fountain", true, 3f, 0.004f, "Fountain_Stone", white, "Fountain_Tiles", tiles, "Fountain_Water", water, "Fountain_Jets", jets);
                Solid(go, "Fountain_Stone");
                var sound = go.AddComponent<AudioSource>();
                sound.clip = Patch.Asset<AudioClip>("Fountain");
                sound.loop = true; sound.playOnAwake = true; sound.spatialBlend = 1f; sound.volume = 0.5f; sound.dopplerLevel = 0f;
                sound.rolloffMode = AudioRolloffMode.Linear; sound.minDistance = 4f; sound.maxDistance = 45f;
                break;
            }
            case SquareMaker.Thing.OliveSeat:
            {
                var go = Make(it, "Olive seat", true, 2.6f, 0.004f, "Seat_White", white, "Seat_Tiles", flowerTiles, "Seat_Soil", soil);
                Solid(go, "Seat_White");
                var olive = Patch.Asset<GameObject>("Tree_Olive");
                if (olive == null) break;
                var tree = (GameObject)PrefabUtility.InstantiatePrefab(olive, go.transform);
                tree.transform.position = go.transform.position + new Vector3(0f, 0.33f, 0f);
                tree.transform.localScale = tree.transform.localScale * 1.3f;
                break;
            }
            case SquareMaker.Thing.WoodBench: Box(Make(it, "Bench", false, 0f, 0.012f, "Bench_Wood_Seat", wood, "Bench_Wood_Legs", blackIron), new Vector3(0f, 0.42f, -0.05f), new Vector3(2f, 0.84f, 0.55f)); break;
            case SquareMaker.Thing.TiledBench: Box(Make(it, "Tiled bench", false, 0f, 0.01f, "Bench_Tiled", white, "Bench_Tiled_Tiles", tiles), new Vector3(0f, 0.45f, 0f), new Vector3(2.55f, 1.4f, 0.6f)); break;
            case SquareMaker.Thing.BlueBench: Box(Make(it, "Blue bench", false, 0f, 0.012f, "Bench_Blue", blueBench), new Vector3(0f, 0.42f, 0f), new Vector3(1.55f, 0.84f, 0.45f)); break;
            case SquareMaker.Thing.Lamp:
            {
                var go = Make(it, "Lamp", true, 0f, 0.004f, "Lamp", blueIron, "Lamp_Glass", glass);
                Box(go, new Vector3(0f, 1.7f, 0f), new Vector3(0.22f, 3.6f, 0.22f));
                bulbs.Add(go.transform.position + new Vector3(0f, 3.26f, 0f));
                break;
            }
            case SquareMaker.Thing.PillarLamp:
            {
                var go = Make(it, "Lamp pillar", true, 0.4f, 0.006f, "Pillar_Stone", whiteStone, "Pillar_White", white);
                Box(go, new Vector3(0f, 1.3f, 0f), new Vector3(0.7f, 3f, 0.7f));
                foreach (float side in new[] { 1f, -1f })
                {
                    var arm = new GameObject("Lantern").transform;
                    arm.SetParent(go.transform, false);
                    arm.localPosition = new Vector3(0f, 1.35f, 0.31f * side);
                    arm.localRotation = Quaternion.Euler(0f, side > 0f ? 0f : 180f, 0f);
                    GardensDetail.Shape(arm, "Lantern", blackIron); GardensDetail.Shape(arm, "Lantern_Glass", glass);
                    bulbs.Add(go.transform.position + new Vector3(it.forward.x, 0f, it.forward.y) * (0.92f * side) + new Vector3(0f, 2.02f, 0f));
                }
                Lods(go, 0.006f, null);
                break;
            }
            case SquareMaker.Thing.WoodTable: Loose(Make(it, "Table", false, 0f, 0.012f, "Table_Wood", table), 9f, new Vector3(0f, 0.4f, 0f), new Vector3(1.04f, 0.79f, 0.5f)); break;
            case SquareMaker.Thing.WhiteTable: Loose(Make(it, "White table", false, 0f, 0.012f, "Table_White", plastic), 5f, new Vector3(0f, 0.37f, 0f), new Vector3(0.7f, 0.74f, 0.7f)); break;
            case SquareMaker.Thing.RoundTable: Loose(Make(it, "Round table", false, 0f, 0.012f, "Table_Round", bluePaint), 7f, new Vector3(0f, 0.36f, 0f), new Vector3(0.5f, 0.72f, 0.5f)); break;
            case SquareMaker.Thing.BlueChair: Loose(Make(it, "Chair", false, 0f, 0.012f, "Chair_Blue", blueChair), 4f, new Vector3(0f, 0.31f, 0f), new Vector3(0.52f, 0.6f, 0.5f), new Vector3(0f, 0.93f, -0.24f), new Vector3(0.5f, 0.62f, 0.08f)); break;
            case SquareMaker.Thing.WhiteChair: Loose(Make(it, "White chair", false, 0f, 0.012f, "Chair_White", plastic), 2.5f, new Vector3(0f, 0.22f, 0f), new Vector3(0.55f, 0.42f, 0.5f), new Vector3(0f, 0.65f, -0.27f), new Vector3(0.5f, 0.42f, 0.08f)); break;
        }
    }

    // An object made of models and materials (two by two). upright = stays vertical on a hill, and stands on the highest point within "foot" metres.
    GameObject Make(SquareMaker.Item it, string name, bool upright, float foot, float vanish, params object[] parts)
    {
        var go = new GameObject(name);
        go.transform.SetParent(group, false);
        float x = it.pos.x, z = it.pos.y, y = Patch.Ground(x, z);
        for (int k = 0; k < 8 && foot > 0f; k++) y = Mathf.Max(y, Patch.Ground(x + Mathf.Sin(k * 0.785f) * foot, z + Mathf.Cos(k * 0.785f) * foot));
        go.transform.position = new Vector3(x, y + (upright ? 0f : 0.01f), z);
        Vector3 forward = new Vector3(it.forward.x, 0f, it.forward.y), up = Vector3.up;
        if (!upright)
        {
            up = new Vector3(Patch.Ground(x - 0.6f, z) - Patch.Ground(x + 0.6f, z), 1.2f, Patch.Ground(x, z - 0.6f) - Patch.Ground(x, z + 0.6f)).normalized;
            forward = (forward - up * Vector3.Dot(forward, up)).normalized;
        }
        go.transform.rotation = Quaternion.LookRotation(forward, up);
        for (int i = 0; i < parts.Length; i += 2) GardensDetail.Shape(go.transform, (string)parts[i], (Material)parts[i + 1]);
        if (name != "Lamp pillar") Lods(go, vanish, name == "Lamp" ? "Lamp_Far" : null);
        return go;
    }

    // Far away it disappears (or becomes the simple model)
    void Lods(GameObject go, float vanish, string far)
    {
        var near = go.GetComponentsInChildren<Renderer>();
        var lods = go.AddComponent<LODGroup>();
        if (far != null) lods.SetLODs(new[] { new LOD(0.09f, near), new LOD(vanish, new[] { GardensDetail.Shape(go.transform, far, blueIron) }) });
        else lods.SetLODs(new[] { new LOD(vanish, near) });
        lods.RecalculateBounds();
    }

    static void Box(GameObject go, Vector3 middle, Vector3 size)
    {
        var b = go.AddComponent<BoxCollider>();
        b.center = middle; b.size = size;
    }

    static void Solid(GameObject go, string part)
    {
        foreach (var f in go.GetComponentsInChildren<MeshFilter>()) if (f.name == part) f.gameObject.AddComponent<MeshCollider>().sharedMesh = f.sharedMesh;
    }

    // Boxes come two by two (middle, size)
    static void Loose(GameObject go, float kilos, params Vector3[] boxes)
    {
        for (int i = 0; i < boxes.Length; i += 2) Box(go, boxes[i], boxes[i + 1]);
        var body = go.AddComponent<Rigidbody>();
        body.mass = kilos;
        body.linearDamping = 0.1f; body.angularDamping = 0.3f;
    }
}
