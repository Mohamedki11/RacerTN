using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// The real places of Sidi Bou Said, on their real spots from OpenStreetMap. For now: Café des Nattes and the minaret behind it (H6).
/// A monument stands in front of the old house, which stays where it is.
/// </summary>
public class MonumentsDetail : WorldDetail
{
    public class Monument
    {
        public string patch, name;
        public Vector2 place, front;                                              // where it stands (x, z), and the direction it looks at
        public Vector4 room;                                                      // kept free: from left, to right, from back, to front (metres, seen from the front)
    }

    static readonly Monument Cafe = new Monument { patch = "H6", name = "Cafe des Nattes", place = new Vector2(5466.5f, 4957f), front = new Vector2(-0.936f, -0.351f), room = new Vector4(-7.5f, 5.4f, -0.5f, 15.5f) };
    static readonly Monument Minaret = new Monument { patch = "H6", name = "Minaret", place = new Vector2(5509f, 4961f), front = new Vector2(-0.98f, -0.2f), room = new Vector4(-2.4f, 2.4f, -2.4f, 2.4f) };
    public static readonly Monument[] All = { Cafe, Minaret };

    public override string Title { get { return "Monuments (Cafe des Nattes, minaret)"; } }
    public override int Order { get { return 5; } }

    public override string Build(Patch patch, Transform parent)
    {
        string text = "";
        foreach (var m in All)
        {
            if (m.patch != patch.name) continue;
            if (m == Cafe) BuildCafe(patch, parent); else BuildMinaret(parent);
            text += (text == "" ? "" : ", ") + m.name;
        }
        return text == "" ? "none in this patch" : text;
    }

    /// <summary>From the plan of a monument (right, towards the front) to the map (x, z).</summary>
    static Vector2 At(Monument m, float right, float toFront) { return m.place + m.front * toFront + new Vector2(-m.front.y, m.front.x) * right; }

    /// <summary>Marks the room of the monuments, so no garden, lamp or bench is put there.</summary>
    public static void KeepFree(Patch patch)
    {
        foreach (var m in All)
        {
            if (m.patch != patch.name) continue;
            for (float a = m.room.x; a <= m.room.y; a += 0.3f)
                for (float b = m.room.z; b <= m.room.w; b += 0.3f)
                {
                    Vector2 p = At(m, a, b);
                    int x = Mathf.FloorToInt((p.x - patch.start.x) / Patch.Cell), y = Mathf.FloorToInt((p.y - patch.start.y) / Patch.Cell);
                    if (x >= 0 && y >= 0 && x < patch.n && y < patch.n) patch.keepFree[y * patch.n + x] = true;
                }
        }
    }

    // ================================================================ Café des Nattes

    const float Floor = 3.24f, StairsEnd = 8.2f;                                  // height of the terraces, and where the stairs touch the square

    static void BuildCafe(Patch patch, Transform parent)
    {
        // it stands on the ground at the foot of the stairs, but the terraces are never under the hill
        float y = float.MinValue;
        foreach (float right in new[] { -3.2f, -1f, 1.2f }) { Vector2 p = At(Cafe, right, StairsEnd); y = Mathf.Max(y, Patch.Ground(p.x, p.y)); }
        Vector2 door = At(Cafe, 0f, 2f);
        y = Mathf.Max(y, Patch.Ground(door.x, door.y) - Floor + 0.15f);

        var blue = Patch.Picture("BlueWood", "Blue_Wood", Color.white, 0.3f, false);
        var stone = Patch.Picture("StepStone", "Step_Stone", Color.white, 0.1f, false);
        var glass = SquareDetail.Glass();
        var go = Stand(Cafe, parent, y, new Dictionary<string, Material>
        {
            { "Cafe_Plaster", Patch.Picture("WhitePlaster", "Plaster_White", Color.white, 0.06f, false) }, { "Cafe_Stone", stone }, { "Cafe_Tread", stone },
            { "Cafe_Carved", Patch.Picture("CarvedStone", "Stone_Carved", Color.white, 0.08f, false) }, { "Cafe_Soil", Patch.Picture("Soil", null, new Color(0.24f, 0.15f, 0.09f), 0.02f, false) },
            { "Cafe_Kilim", Patch.Picture("Kilim", "Kilim", Color.white, 0.02f, false) }, { "Cafe_RoofGrey", Patch.Picture("RoofGrey", null, new Color(0.40f, 0.41f, 0.42f), 0.1f, false) },
            { "Cafe_Wood", blue }, { "Cafe_White", Patch.Picture("WhitePaint", null, new Color(0.93f, 0.93f, 0.90f), 0.2f, false) },
            { "Cafe_Portal", Patch.Picture("CafePortal", "Cafe_Portal", Color.white, 0.12f, false) }, { "Cafe_Inside", Patch.Flat("CafeInside", "Cafe_Inside") },
            { "Cafe_Stripes", Patch.Picture("CafeStripes", "Cafe_Stripes", Color.white, 0.3f, false, false) }, { "Cafe_Dark", Patch.Picture("DarkGlass", null, new Color(0.05f, 0.065f, 0.085f), 0.7f, false) },
            { "Cafe_Sign", Patch.Picture("CafeSign", "Cafe_Sign", Color.white, 0.2f, false, false) }, { "Cafe_Iron", Patch.Picture("BlackIron", null, new Color(0.035f, 0.037f, 0.04f), 0.45f, false) },
            { "Cafe_Lamp_Glass", glass }, { "Cafe_Goods", Patch.Picture("CafeGoods", "Cafe_Goods", Color.white, 0.2f, false, false) }, { "Cafe_Cypress", Patch.Picture("Cypress", "Cypress", Color.white, 0.05f, true) }
        });
        SolidShape(go, "Cafe_Solid");

        // the three lanterns light up at night with the street lamps
        var life = go.AddComponent<VillageLife>();
        life.glass = glass;
        life.bulbs = new[] { World(go, 0f, Floor + 2.2f, 2.1f), World(go, 1.9f, Floor + 2.1f, 2.9f), World(go, -2.6f, Floor + 2.1f, 2.9f) };

        // the blue tables on the square (SquareDetail builds them), and a small tree
        var rng = new System.Random(4);
        foreach (var t in new[] { new Vector2(-1.6f, 10.6f), new Vector2(-3.9f, 10.9f), new Vector2(-2.6f, 12.7f), new Vector2(-0.6f, 12.9f), new Vector2(-4.8f, 12.9f), new Vector2(-1.7f, 14.6f), new Vector2(-3.8f, 14.7f) })
        {
            Vector2 p = At(Cafe, t.x, t.y);
            patch.extra.Add(new SquareMaker.Item { thing = SquareMaker.Thing.RoundTable, pos = p, forward = Cafe.front });
            float turn = (float)rng.NextDouble() * 6.28f;
            for (int i = 0; i < 3; i++)
            {
                float a = turn + i * 2.094f;
                var d = new Vector2(Mathf.Sin(a), Mathf.Cos(a));
                patch.extra.Add(new SquareMaker.Item { thing = SquareMaker.Thing.BlueChair, pos = p + d * 0.78f, forward = d * -1f });
            }
        }
        var orange = Patch.Asset<GameObject>("Tree_Ficus");
        if (orange != null)
        {
            Vector2 p = At(Cafe, -6.4f, 12.6f);
            var tree = (GameObject)PrefabUtility.InstantiatePrefab(orange, go.transform);
            tree.transform.position = new Vector3(p.x, Patch.Ground(p.x, p.y) - 0.04f, p.y);
            tree.transform.localScale = tree.transform.localScale * 0.45f;
        }
    }

    static Vector3 World(GameObject go, float right, float up, float toFront)
    {
        Vector2 p = At(Cafe, right, toFront);
        return new Vector3(p.x, go.transform.position.y + up, p.y);
    }

    // ================================================================ the minaret

    static void BuildMinaret(Transform parent)
    {
        var go = Stand(Minaret, parent, Patch.Ground(Minaret.place.x, Minaret.place.y), new Dictionary<string, Material>
        {
            { "Minaret_Plaster", Patch.Picture("WhitePlaster", "Plaster_White", Color.white, 0.06f, false) }, { "Minaret_Iron", Patch.Picture("BlackIron", null, new Color(0.035f, 0.037f, 0.04f), 0.45f, false) },
            { "Minaret_Minaret", Patch.Picture("MinaretWindow", "Minaret_Window", Color.white, 0.15f, false, false) }
        });
        var box = go.AddComponent<BoxCollider>();
        box.center = new Vector3(0f, 7.5f, 0f); box.size = new Vector3(4f, 21f, 4f);
    }

    // ================================================================ shared

    static GameObject Stand(Monument m, Transform parent, float y, Dictionary<string, Material> parts)
    {
        var go = new GameObject(m.name);
        go.transform.SetParent(parent, false);
        go.transform.position = new Vector3(m.place.x, y, m.place.y);
        go.transform.rotation = Quaternion.LookRotation(new Vector3(m.front.x, 0f, m.front.y));
        foreach (var p in parts) GardensDetail.Shape(go.transform, p.Key, p.Value);
        return go;
    }

    // An invisible simple shape for the car: flat walls, and a ramp on the stairs
    static void SolidShape(GameObject go, string model)
    {
        var source = Patch.Asset<GameObject>(model);
        if (source == null) throw new Exception("the model " + model + " is missing. Copy the whole WorldDetails folder into Assets/Game.");
        go.AddComponent<MeshCollider>().sharedMesh = source.GetComponentInChildren<MeshFilter>().sharedMesh;
    }
}
