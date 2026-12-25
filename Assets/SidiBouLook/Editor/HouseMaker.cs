using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Dresses one building in the style of Sidi Bou Said: doors, windows, shutters, mashrabiyas, balconies, shops, roofs, flowers.
/// Used by the Building Builder. It only makes geometry (lists of points), so the outline, the height and the collider of the
/// building stay exactly what they were. The same seed always gives the same town.
/// </summary>
public class HouseMaker
{
    /// <summary>Which picture (material) a face uses.</summary>
    public enum Mat { Wall, Roof, Openings, OpeningsLit, Cutouts }

    public class Part
    {
        public readonly List<Vector3> verts = new List<Vector3>();
        public readonly List<Vector3> normals = new List<Vector3>();
        public readonly List<Vector2> uvs = new List<Vector2>();
        public readonly List<int> tris = new List<int>();
    }

    public class House
    {
        public List<Vector2> outline;                 // counter-clockwise
        public float roofY, bottomY, topY, floorHeight, area;
        public int doorEdge;                          // the edge that faces the street
        public float doorRoadDistance;
        public string type;                           // from OpenStreetMap: apartments, retail...
        public System.Random rng;
        public System.Func<float, float, float> ground;
        public float windowSpacing = 3.5f;
    }

    // where each picture sits in Openings.png and Cutouts.png
    static readonly Dictionary<string, Rect> Open = new Dictionary<string, Rect>
    {
        { "w_shut", new Rect(0.00073f, 0.82495f, 0.12354f, 0.17432f) },
        { "w_open", new Rect(0.12573f, 0.82495f, 0.12354f, 0.17432f) },
        { "w_grille", new Rect(0.25073f, 0.82495f, 0.12354f, 0.17432f) },
        { "w_arch", new Rect(0.37573f, 0.82495f, 0.12354f, 0.17432f) },
        { "w_alu", new Rect(0.50073f, 0.82495f, 0.12354f, 0.17432f) },
        { "w_roller", new Rect(0.62573f, 0.82495f, 0.12354f, 0.17432f) },
        { "w_mash", new Rect(0.75073f, 0.82495f, 0.12354f, 0.17432f) },
        { "w_small", new Rect(0.87573f, 0.82495f, 0.12354f, 0.17432f) },
        { "d_blue", new Rect(0.00073f, 0.63452f, 0.12354f, 0.18896f) },
        { "d_yellow", new Rect(0.12573f, 0.63452f, 0.12354f, 0.18896f) },
        { "d_sky", new Rect(0.25073f, 0.63452f, 0.12354f, 0.18896f) },
        { "d_green", new Rect(0.37573f, 0.63452f, 0.12354f, 0.18896f) },
        { "d_metal", new Rect(0.50073f, 0.63452f, 0.12354f, 0.18896f) },
        { "d_wood", new Rect(0.62573f, 0.63452f, 0.12354f, 0.18896f) },
        { "d_white", new Rect(0.75073f, 0.63452f, 0.12354f, 0.18896f) },
        { "d_dark", new Rect(0.87573f, 0.63452f, 0.12354f, 0.18896f) },
        { "s_shut", new Rect(0.00073f, 0.43433f, 0.24854f, 0.19873f) },
        { "s_blue", new Rect(0.25073f, 0.43433f, 0.24854f, 0.19873f) },
        { "s_grocery", new Rect(0.50073f, 0.43433f, 0.24854f, 0.19873f) },
        { "s_cafe", new Rect(0.75073f, 0.43433f, 0.24854f, 0.19873f) },
        { "sign0", new Rect(0.00073f, 0.38745f, 0.24854f, 0.04541f) },
        { "sign1", new Rect(0.25073f, 0.38745f, 0.24854f, 0.04541f) },
        { "sign2", new Rect(0.50073f, 0.38745f, 0.24854f, 0.04541f) },
        { "sign3", new Rect(0.75073f, 0.38745f, 0.24854f, 0.04541f) },
        { "sign4", new Rect(0.00073f, 0.34058f, 0.24854f, 0.04541f) },
        { "sign5", new Rect(0.25073f, 0.34058f, 0.24854f, 0.04541f) },
        { "sign6", new Rect(0.50073f, 0.34058f, 0.24854f, 0.04541f) },
        { "sign7", new Rect(0.75073f, 0.34058f, 0.24854f, 0.04541f) },
        { "w_french", new Rect(0.00073f, 0.14526f, 0.12354f, 0.19385f) },
        { "w_frenchb", new Rect(0.12573f, 0.14526f, 0.12354f, 0.19385f) },
        { "ac", new Rect(0.25073f, 0.26733f, 0.09619f, 0.07178f) },
        { "bay", new Rect(0.37573f, 0.11597f, 0.18604f, 0.22314f) },
        { "bayside", new Rect(0.56323f, 0.11597f, 0.06104f, 0.22314f) },
        { "c_blue", new Rect(0.65698f, 0.26733f, 0.07178f, 0.07178f) },
        { "c_stone", new Rect(0.73511f, 0.26733f, 0.07178f, 0.07178f) },
        { "c_grey", new Rect(0.81323f, 0.26733f, 0.07178f, 0.07178f) },
        { "c_terra", new Rect(0.89136f, 0.26733f, 0.07178f, 0.07178f) },
        { "c_sky", new Rect(0.65698f, 0.18921f, 0.07178f, 0.07178f) },
        { "c_iron", new Rect(0.73511f, 0.18921f, 0.07178f, 0.07178f) },
        { "c_white", new Rect(0.81323f, 0.18921f, 0.07178f, 0.07178f) },
        { "c_wood", new Rect(0.89136f, 0.18921f, 0.07178f, 0.07178f) }
    };
    static readonly Dictionary<string, Rect> Cut = new Dictionary<string, Rect>
    {
        { "boug1", new Rect(0.00146f, 0.50146f, 0.49707f, 0.49707f) },
        { "boug2", new Rect(0.50146f, 0.50146f, 0.49707f, 0.49707f) },
        { "rail_b", new Rect(0.00146f, 0.37646f, 0.49707f, 0.12207f) },
        { "rail_w", new Rect(0.00146f, 0.25146f, 0.49707f, 0.12207f) },
        { "laundry", new Rect(0.50146f, 0.25146f, 0.49707f, 0.24707f) },
        { "dish", new Rect(0.00146f, 0.00146f, 0.24707f, 0.24707f) },
        { "pot", new Rect(0.25146f, 0.00146f, 0.24707f, 0.24707f) }
    };

    static readonly string[] OldWindows = { "w_shut", "w_open", "w_grille", "w_arch", "w_mash", "w_small" };
    static readonly string[] NewWindows = { "w_alu", "w_roller", "w_small", "w_open" };
    static readonly string[] OldDoors = { "d_blue", "d_blue", "d_yellow", "d_sky", "d_blue", "d_green" };
    static readonly string[] NewDoors = { "d_metal", "d_wood", "d_white", "d_dark" };
    static readonly string[] Shops = { "s_grocery", "s_cafe", "s_shut", "s_grocery", "s_blue" };

    readonly System.Func<Mat, Vector3, Part> target;  // gives the list to write to (the caller splits the town into tiles)
    readonly float wallTile;
    House h;
    Vector3 at;                                       // used to choose the tile
    public int windows, doors, shops, flowers;

    public HouseMaker(System.Func<Mat, Vector3, Part> target, float wallTile) { this.target = target; this.wallTile = wallTile; }

    float Rnd() { return (float)h.rng.NextDouble(); }
    bool Chance(float p) { return h.rng.NextDouble() < p; }
    T Pick<T>(T[] list) { return list[h.rng.Next(list.Length)]; }

    // ------------------------------------------------------------------------------------------ one building

    // One wall of the building, seen from outside: s = metres from its left corner, y = height in the world
    struct Side { public Vector2 a, dir; public Vector3 dir3, n; public float len; }

    struct Taken { public float s0, s1, y0, y1; }
    readonly List<Taken> taken = new List<Taken>();

    bool Free(float s0, float s1, float y0, float y1)
    {
        foreach (var t in taken) if (s0 < t.s1 && s1 > t.s0 && y0 < t.y1 && y1 > t.y0) return false;
        return true;
    }

    void Take(float s0, float s1, float y0, float y1) { taken.Add(new Taken { s0 = s0, s1 = s1, y0 = y0, y1 = y1 }); }

    public void Dress(House house)
    {
        h = house;
        var o = h.outline;
        int n = o.Count;
        Vector2 mid = Vector2.zero;
        foreach (var p in o) mid += p;
        mid *= 1f / n;
        at = new Vector3(mid.x, h.roofY, mid.y);

        bool big = h.area > 700f || h.type == "apartments" || h.type == "hotel" || h.type == "dormitory" || h.type == "hospital" || h.type == "school" || h.type == "university" || h.type == "office";
        bool hut = h.area < 22f || h.roofY - h.bottomY < 3.2f;
        bool old = !big && Chance(0.62f);             // a traditional house, or a modern one
        string window = old ? Pick(OldWindows) : Pick(NewWindows);
        string upstairs = old && Chance(0.4f) ? Pick(OldWindows) : window;
        bool band = !hut && Chance(old ? 0.45f : 0.15f);
        string bandColour = old ? (Chance(0.8f) ? "c_blue" : "c_sky") : (Chance(0.5f) ? "c_stone" : "c_grey");
        bool balconies = !old && !hut && Chance(big ? 0.75f : 0.5f);
        bool shop = !hut && h.doorEdge >= 0 && (h.type == "retail" || h.type == "commercial" || (h.doorRoadDistance < 11f && Chance(0.10f)));

        for (int i = 0; i < n; i++)
        {
            Vector2 a = o[i], c = o[(i + 1) % n], e = c - a;
            float len = e.magnitude;
            if (len < 0.4f) continue;
            var s = new Side { a = a, dir = e * (1f / len), len = len };
            s.dir3 = new Vector3(s.dir.x, 0f, s.dir.y);
            s.n = new Vector3(s.dir.y, 0f, -s.dir.x);
            taken.Clear();

            Ledge(s, 0f, len, h.roofY - 0.1f, 0.17f, 0.13f);                  // the line along the top of the wall
            bool street = i == h.doorEdge;
            if (street)
            {
                if (shop && len > 5.2f) Shop(s);
                Entrance(s, old, hut);
            }
            if (band && len > 1f) Band(s, bandColour);
            if (len >= 2.6f) Windows(s, street, old, big, hut, window, upstairs, balconies);
        }
        if (!hut) Roof(mid, old, big);
    }

    float Ground(Side s, float x) { Vector2 p = s.a + s.dir * x; return h.ground(p.x, p.y); }
    int Floors(float ground) { return Mathf.Max(1, Mathf.FloorToInt((h.roofY - ground + 0.3f) / h.floorHeight)); }

    // ------------------------------------------------------------------------------------------ the parts of a wall

    void Entrance(Side s, bool old, bool hut)
    {
        float w = old ? 1.75f : 1.6f, high = old ? 2.7f : 2.5f;
        if (hut) { w = 1.2f; high = 1.9f; }
        if (s.len < w + 0.3f) return;
        float x = s.len * 0.5f;
        // beside the shop, if there is one
        if (!Free(x - w * 0.5f, x + w * 0.5f, -9999f, 9999f))
        {
            x = 0.4f + w * 0.5f;
            if (!Free(x - w * 0.5f, x + w * 0.5f, -9999f, 9999f)) return;
        }
        float g = Ground(s, x);
        if (g + high > h.roofY - 0.05f) high = h.roofY - 0.05f - g;
        if (high < 1.5f) return;
        Picture(s, Mat.Openings, Open[old ? Pick(OldDoors) : Pick(NewDoors)], x - w * 0.5f, x + w * 0.5f, g, g + high, 0.05f);
        Take(x - w * 0.5f - 0.1f, x + w * 0.5f + 0.1f, g - 2f, g + high + 0.1f);
        doors++;
        Box(s, x - w * 0.42f, x + w * 0.42f, g - 0.4f, g + 0.13f, 0.02f, 0.42f, Mat.Openings, Open["c_stone"], false);      // the step

        // the blue wooden balcony of Sidi Bou Said, above the door
        float up = g + h.floorHeight + 0.15f;
        if (old && up + 2.1f < h.roofY - 0.1f && s.len > 4f && Chance(0.6f)) Mashrabiya(s, x, up);

        if (old && !hut && Chance(0.38f))                                      // bougainvillea around the door
        {
            float side = Chance(0.5f) ? -1f : 1f, fw = Mathf.Min(3.4f, s.len * 0.45f), fx = Mathf.Clamp(x + side * (w * 0.5f + fw * 0.33f), fw * 0.5f, s.len - fw * 0.5f);
            float top = Mathf.Min(g + 3.7f, h.topY + 0.3f);
            Rect r = Cut[Chance(0.5f) ? "boug1" : "boug2"];
            Picture(s, Mat.Cutouts, r, fx - fw * 0.5f, fx + fw * 0.5f, g - 0.05f, top, 0.16f);
            Picture(s, Mat.Cutouts, r, fx - fw * 0.42f, fx + fw * 0.42f, g + 0.25f, top - 0.1f, 0.42f);        // a second layer gives it depth
            flowers++;
        }
        if (!hut && Chance(0.45f))                                             // flower pots
            foreach (float px in new[] { x - w * 0.5f - 0.4f, x + w * 0.5f + 0.4f })
                if (px > 0.4f && px < s.len - 0.4f) Picture(s, Mat.Cutouts, Cut["pot"], px - 0.38f, px + 0.38f, Ground(s, px) - 0.02f, Ground(s, px) + 0.78f, 0.32f);
    }

    void Shop(Side s)
    {
        float w = 3.5f, high = 2.75f, x = s.len - w * 0.5f - 0.35f;
        float g = Mathf.Max(Ground(s, x - w * 0.5f), Ground(s, x + w * 0.5f));
        if (g + high + 0.75f > h.roofY || Mathf.Abs(Ground(s, x - w * 0.5f) - Ground(s, x + w * 0.5f)) > 0.7f) return;
        Rect r = Open[Pick(Shops)];
        Picture(s, Mat.OpeningsLit, r, x - w * 0.5f, x + w * 0.5f, g - 0.02f, g + high, 0.04f);
        Box(s, x - w * 0.5f, x + w * 0.5f, g + high + 0.04f, g + high + 0.68f, 0.02f, 0.16f, Mat.OpeningsLit, Open["sign" + h.rng.Next(8)], true);
        if (Chance(0.55f))                                                     // a cloth roof over the pavement
        {
            Rect c = Open[Pick(new[] { "c_blue", "c_terra", "c_stone", "c_sky" })];
            float y1 = g + high + 0.02f, y0 = g + high - 0.55f, d = 1.35f;
            Vector3 a = P(s, x - w * 0.5f, y1, 0.05f), b = P(s, x + w * 0.5f, y1, 0.05f), a0 = P(s, x - w * 0.5f, y0, d), b0 = P(s, x + w * 0.5f, y0, d);
            Vector3 up = (s.n * 0.55f + Vector3.up * 1.3f).normalized;
            Face(Mat.Openings, a0, b0, a, b, up, c);
            Face(Mat.Openings, b0, a0, b, a, -up, c);
        }
        Take(x - w * 0.5f - 0.1f, x + w * 0.5f + 0.1f, g - 2f, g + high + 0.75f);
        shops++;
    }

    void Mashrabiya(Side s, float x, float y)
    {
        float w = 1.9f, high = 2.05f, d = 0.62f;
        if (!Free(x - w * 0.5f, x + w * 0.5f, y, y + high)) return;
        Box(s, x - w * 0.5f, x + w * 0.5f, y, y + high, 0f, d, Mat.Openings, Open["bay"], true, Open["bayside"]);
        Box(s, x - w * 0.5f - 0.08f, x + w * 0.5f + 0.08f, y + high, y + high + 0.09f, 0f, d + 0.1f, Mat.Openings, Open["c_blue"], false);
        for (int k = -1; k <= 1; k += 2) Box(s, x + k * w * 0.38f - 0.05f, x + k * w * 0.38f + 0.05f, y - 0.32f, y, 0f, d * 0.6f, Mat.Openings, Open["c_blue"], false);
        Take(x - w * 0.5f - 0.15f, x + w * 0.5f + 0.15f, y - 0.35f, y + high + 0.15f);
    }

    void Band(Side s, string colour)
    {
        // the painted strip at the foot of the wall, cut where the door is
        float x = 0f;
        while (x < s.len - 0.05f)
        {
            float x1 = Mathf.Min(s.len, x + 4f);
            float cut0 = x1, cut1 = x1;
            foreach (var t in taken)
                if (t.y0 < Ground(s, x) + 0.5f && t.s1 > x && t.s0 < x1) { cut0 = Mathf.Max(x, t.s0 + 0.1f); cut1 = t.s1 - 0.1f; break; }
            if (cut0 - x > 0.05f)
            {
                float g0 = Ground(s, x), g1 = Ground(s, cut0);
                if (Mathf.Max(g0, g1) + 1.2f < h.roofY)
                    Face(Mat.Openings, P(s, x, g0 - 0.5f, 0.022f), P(s, cut0, g1 - 0.5f, 0.022f), P(s, x, g0 + 0.85f, 0.022f), P(s, cut0, g1 + 0.85f, 0.022f), s.n, Open[colour]);
            }
            x = cut1 > cut0 ? cut1 : cut0 + 0.0001f;
        }
    }

    void Windows(Side s, bool street, bool old, bool big, bool hut, string window, string upstairs, bool balconies)
    {
        float spacing = h.windowSpacing * (old ? 1.1f : 1f);
        int count = Mathf.Max(1, Mathf.FloorToInt(s.len / spacing));
        bool balconySide = balconies && s.len > 5f && (street || Chance(0.35f));
        int balconyEvery = 1 + h.rng.Next(2), balconyFrom = h.rng.Next(2);
        for (int k = 0; k < count; k++)
        {
            float x = (k + 0.5f) * s.len / count, g = Ground(s, x);
            for (int f = 0; f < 20; f++)
            {
                float y = g + 0.95f + f * h.floorHeight;
                float w = old ? 0.95f : 1.25f, high = 1.35f;
                if (hut) { w = 0.6f; high = 0.6f; y = g + 1.3f; }
                if (y + high > h.roofY - 0.28f) break;
                if (hut && f > 0) break;

                if (balconySide && f > 0 && (k + balconyFrom) % balconyEvery == 0 && s.len / count > 2.6f)
                {
                    float by = g + f * h.floorHeight + 0.02f;
                    if (by + 2.3f < h.roofY - 0.2f && Free(x - 1.2f, x + 1.2f, by - 0.2f, by + 2.4f)) { Balcony(s, x, by, old); continue; }
                }
                if (!Free(x - w * 0.5f - 0.12f, x + w * 0.5f + 0.12f, y - 0.15f, y + high + 0.1f)) continue;

                bool lit = Chance(0.3f);
                string name = f == 0 ? window : upstairs;
                Picture(s, lit ? Mat.OpeningsLit : Mat.Openings, Open[name], x - w * 0.5f, x + w * 0.5f, y, y + high, 0.03f);
                windows++;
                if (!hut) Ledge(s, x - w * 0.5f - 0.09f, x + w * 0.5f + 0.09f, y - 0.08f, 0.08f, 0.13f);           // the sill
                if (old && !hut && f == 0 && name == "w_grille")                                                      // the iron cage stands out from the wall
                    Cage(s, x, y, w, high);
                if (!old && !hut && f > 0 && Chance(0.16f) && x + w * 0.5f + 1.1f < s.len)
                    Box(s, x + w * 0.5f + 0.25f, x + w * 0.5f + 1.05f, y - 0.1f, y + 0.5f, 0.02f, 0.32f, Mat.Openings, Open["ac"], true);
                if (!street && f > 0 && Chance(0.06f))
                    Picture(s, Mat.Cutouts, Cut["laundry"], x - 1.1f, x + 1.1f, y - 1.25f, y - 0.15f, 0.3f);
            }
        }
    }

    void Cage(Side s, float x, float y, float w, float high)
    {
        float d = 0.2f, x0 = x - w * 0.5f, x1 = x + w * 0.5f;
        Rect c = Open["c_blue"];
        foreach (float yy in new[] { y, y + high - 0.05f }) Box(s, x0, x1, yy, yy + 0.05f, 0f, d, Mat.Openings, c, false);
        foreach (float xx in new[] { x0, x1 - 0.04f }) Box(s, xx, xx + 0.04f, y, y + high, 0f, d, Mat.Openings, c, false);
    }

    void Balcony(Side s, float x, float y, bool old)
    {
        float w = 2.3f, d = 1.05f;
        bool lit = Chance(0.35f);
        Picture(s, lit ? Mat.OpeningsLit : Mat.Openings, Open[Chance(0.7f) ? "w_french" : "w_frenchb"], x - 0.7f, x + 0.7f, y + 0.02f, y + 2.15f, 0.03f);
        windows++;
        Box(s, x - w * 0.5f, x + w * 0.5f, y - 0.16f, y, 0f, d, Mat.Wall, new Rect(0, 0, 0, 0), false);
        Rect r = Cut[Chance(0.6f) ? "rail_b" : "rail_w"];
        float t = y + 0.95f;
        Vector3 a = P(s, x - w * 0.5f, y, d - 0.03f), b = P(s, x + w * 0.5f, y, d - 0.03f), ai = P(s, x - w * 0.5f, y, 0f), bi = P(s, x + w * 0.5f, y, 0f);
        Vector3 u = Vector3.up * (t - y);
        var half = new Rect(r.x, r.y, r.width * 0.5f, r.height);
        Face(Mat.Cutouts, a, b, a + u, b + u, s.n, r);
        Face(Mat.Cutouts, ai, a, ai + u, a + u, -s.dir3, half);
        Face(Mat.Cutouts, b, bi, b + u, bi + u, s.dir3, half);
        if (Chance(0.2f)) Picture(s, Mat.Cutouts, Cut["laundry"], x - w * 0.48f, x + w * 0.48f, y + 0.9f, y + 2.0f, d * 0.75f);
        Take(x - w * 0.5f - 0.1f, x + w * 0.5f + 0.1f, y - 0.3f, y + 2.3f);
    }

    // ------------------------------------------------------------------------------------------ the roof

    void Roof(Vector2 mid, bool old, bool big)
    {
        if (!Inside(mid) || h.area < 45f) return;
        // the longest wall gives the direction
        var o = h.outline;
        Vector2 dir = Vector2.right;
        float best = 0f;
        for (int i = 0; i < o.Count; i++) { Vector2 e = o[(i + 1) % o.Count] - o[i]; if (e.magnitude > best) { best = e.magnitude; dir = e * (1f / best); } }
        Vector2 side = new Vector2(-dir.y, dir.x);
        float y = h.roofY;

        if (old && h.area < 260f && Chance(0.16f) && Fits(mid, dir, side, 2.4f, 2.4f)) { Dome(mid, y, Mathf.Min(2.3f, Mathf.Sqrt(h.area) * 0.2f)); return; }

        Vector2 stairs = mid + dir * ((Rnd() - 0.5f) * best * 0.3f);
        if (Fits(stairs, dir, side, 1.9f, 1.6f)) RoofBox(stairs, dir, side, 1.5f, 1.2f, y, 2.3f, true);
        else stairs = new Vector2(99999f, 0f);
        for (int k = 0; k < (big ? 4 : 2); k++)
        {
            Vector2 p = mid + dir * ((Rnd() - 0.5f) * best * 0.75f) + side * ((Rnd() - 0.5f) * 5f);
            if ((p - stairs).magnitude < 3f || !Fits(p, dir, side, 0.9f, 0.9f)) continue;
            if (Chance(0.55f)) Tank(p, y);
            else if (Chance(0.8f)) Dish(p, y);
        }
    }

    bool Fits(Vector2 c, Vector2 d, Vector2 s, float a, float b)
    {
        return Inside(c + d * a + s * b) && Inside(c + d * a - s * b) && Inside(c - d * a + s * b) && Inside(c - d * a - s * b);
    }

    bool Inside(Vector2 p)
    {
        var o = h.outline;
        bool res = false;
        for (int i = 0, j = o.Count - 1; i < o.Count; j = i++)
            if (o[i].y > p.y != o[j].y > p.y && p.x < (o[j].x - o[i].x) * (p.y - o[i].y) / (o[j].y - o[i].y) + o[i].x) res = !res;
        return res;
    }

    void RoofBox(Vector2 c, Vector2 d, Vector2 sd, float a, float b, float y, float high, bool door)
    {
        Vector2[] q = { c - d * a - sd * b, c + d * a - sd * b, c + d * a + sd * b, c - d * a + sd * b };
        for (int i = 0; i < 4; i++)
        {
            Vector2 e = q[(i + 1) % 4] - q[i];
            float len = e.magnitude;
            var s = new Side { a = q[i], dir = e * (1f / len), len = len };
            s.dir3 = new Vector3(s.dir.x, 0f, s.dir.y);
            s.n = new Vector3(s.dir.y, 0f, -s.dir.x);
            WallFace(P(s, 0f, y, 0f), P(s, len, y, 0f), P(s, 0f, y + high, 0f), P(s, len, y + high, 0f), s.n, len, high);
            if (door && i == 0) Picture(s, Mat.Openings, Open["d_metal"], len * 0.5f - 0.6f, len * 0.5f + 0.6f, y, y + 1.95f, 0.02f);
        }
        Flat(q, y + high);
    }

    void Flat(Vector2[] q, float y)
    {
        var part = target(Mat.Roof, at);
        int i = part.verts.Count;
        foreach (var p in q) { part.verts.Add(new Vector3(p.x, y, p.y)); part.normals.Add(Vector3.up); part.uvs.Add(p * 0.25f); }
        part.tris.AddRange(new[] { i, i + 2, i + 1, i, i + 3, i + 2 });
    }

    void Tank(Vector2 c, float y)                      // the white water tank
    {
        const int n = 8;
        float r = 0.55f, y0 = y + 0.25f, y1 = y0 + 1.15f;
        Rect col = Open[Chance(0.7f) ? "c_white" : "c_sky"];
        for (int i = 0; i < n; i++)
        {
            float a0 = i * 6.2832f / n, a1 = (i + 1) * 6.2832f / n;
            Vector3 p0 = new Vector3(c.x + Mathf.Cos(a0) * r, y0, c.y + Mathf.Sin(a0) * r), p1 = new Vector3(c.x + Mathf.Cos(a1) * r, y0, c.y + Mathf.Sin(a1) * r);
            Vector3 u = Vector3.up * (y1 - y0), nn = new Vector3(Mathf.Cos((a0 + a1) * 0.5f), 0f, Mathf.Sin((a0 + a1) * 0.5f));
            Face(Mat.Openings, p0, p1, p0 + u, p1 + u, nn, col);
            Vector3 top = new Vector3(c.x, y1 + 0.18f, c.y);
            Face(Mat.Openings, p0 + u, p1 + u, top, top, (nn + Vector3.up * 2f).normalized, col);
        }
    }

    void Dish(Vector2 c, float y)
    {
        float a = 2.4f + Rnd() * 0.6f, w = 0.55f;        // they all look at the same satellite, more or less
        Vector3 d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)), p = new Vector3(c.x, y, c.y), u = Vector3.up * 1.25f, n = new Vector3(d.z, 0f, -d.x);
        Face(Mat.Cutouts, p - d * w, p + d * w, p - d * w + u, p + d * w + u, n, Cut["dish"]);
    }

    void Dome(Vector2 c, float y, float r)
    {
        const int n = 12, m = 5;
        var part = target(Mat.Wall, at);
        float drum = 0.7f;
        int first = part.verts.Count;
        for (int j = 0; j <= m + 1; j++)
            for (int i = 0; i <= n; i++)
            {
                float a = i * 6.2832f / n, b = j == 0 ? 0f : (j - 1) * 1.5708f / m;
                Vector3 dirn = new Vector3(Mathf.Cos(a) * Mathf.Cos(b), Mathf.Sin(b), Mathf.Sin(a) * Mathf.Cos(b));
                part.verts.Add(new Vector3(c.x, y + (j == 0 ? 0f : drum), c.y) + dirn * r);
                part.normals.Add(dirn);
                part.uvs.Add(new Vector2(i * 0.5f, j * 0.4f));
            }
        for (int j = 0; j <= m; j++)
            for (int i = 0; i < n; i++)
            {
                int q = first + j * (n + 1) + i;
                part.tris.AddRange(new[] { q, q + n + 1, q + 1, q + 1, q + n + 1, q + n + 2 });
            }
    }

    // ------------------------------------------------------------------------------------------ building blocks

    Vector3 P(Side s, float x, float y, float o) { Vector2 p = s.a + s.dir * x; return new Vector3(p.x + s.n.x * o, y, p.y + s.n.z * o); }

    // A picture lying on the wall
    void Picture(Side s, Mat m, Rect r, float x0, float x1, float y0, float y1, float o)
    {
        Face(m, P(s, x0, y0, o), P(s, x1, y0, o), P(s, x0, y1, o), P(s, x1, y1, o), s.n, r);
    }

    // A thin shelf of plaster: front, top and bottom
    void Ledge(Side s, float x0, float x1, float y, float high, float d)
    {
        Vector3 a = P(s, x0, y, d), b = P(s, x1, y, d), ai = P(s, x0, y, 0f), bi = P(s, x1, y, 0f), u = Vector3.up * high;
        float len = x1 - x0;
        WallFace(a, b, a + u, b + u, s.n, len, high);
        WallFace(a + u, b + u, ai + u, bi + u, Vector3.up, len, d);
        WallFace(ai, bi, a, b, Vector3.down, len, d);
    }

    // A box standing out of the wall. picture = the front shows the whole picture, otherwise it is one plain colour
    void Box(Side s, float x0, float x1, float y0, float y1, float o0, float o1, Mat m, Rect r, bool picture, Rect sides = default(Rect))
    {
        Vector3 a = P(s, x0, y0, o1), b = P(s, x1, y0, o1), ai = P(s, x0, y0, o0), bi = P(s, x1, y0, o0), u = Vector3.up * (y1 - y0);
        if (m == Mat.Wall)
        {
            float w = x1 - x0, d = o1 - o0, high = y1 - y0;
            WallFace(a, b, a + u, b + u, s.n, w, high);
            WallFace(ai, a, ai + u, a + u, -s.dir3, d, high);
            WallFace(b, bi, b + u, bi + u, s.dir3, d, high);
            WallFace(a + u, b + u, ai + u, bi + u, Vector3.up, w, d);
            WallFace(ai, bi, a, b, Vector3.down, w, d);
            return;
        }
        Rect plain = sides.width > 0f ? sides : picture ? new Rect(r.x + r.width * 0.01f, r.y + r.height * 0.02f, r.width * 0.01f, r.height * 0.02f) : r;
        Rect lid = sides.width > 0f ? Open["c_blue"] : plain;
        Face(m, a, b, a + u, b + u, s.n, r);
        Face(m, ai, a, ai + u, a + u, -s.dir3, plain);
        Face(m, b, bi, b + u, bi + u, s.dir3, plain);
        Face(m, a + u, b + u, ai + u, bi + u, Vector3.up, lid);
        Face(m, ai, bi, a, b, Vector3.down, lid);
    }

    void WallFace(Vector3 a0, Vector3 b0, Vector3 a1, Vector3 b1, Vector3 n, float w, float high)
    {
        Face(Mat.Wall, a0, b0, a1, b1, n, new Rect(a0.x / wallTile % 1f, a0.y / wallTile % 1f, w / wallTile, high / wallTile));
    }

    // a0 b0 = bottom left and right seen from the front, a1 b1 = top left and right
    void Face(Mat m, Vector3 a0, Vector3 b0, Vector3 a1, Vector3 b1, Vector3 n, Rect r)
    {
        var part = target(m, at);
        int i = part.verts.Count;
        part.verts.Add(a0); part.verts.Add(b0); part.verts.Add(a1); part.verts.Add(b1);
        for (int k = 0; k < 4; k++) part.normals.Add(n);
        part.uvs.Add(new Vector2(r.x, r.y)); part.uvs.Add(new Vector2(r.x + r.width, r.y));
        part.uvs.Add(new Vector2(r.x, r.y + r.height)); part.uvs.Add(new Vector2(r.x + r.width, r.y + r.height));
        part.tris.AddRange(new[] { i, i + 2, i + 1, i + 1, i + 2, i + 3 });
    }
}
