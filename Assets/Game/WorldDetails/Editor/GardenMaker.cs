using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Turns the bare town floor of one patch into gardens, paved lanes, a square and planted land. It works on a grid that looks down on the town (0.5 m squares):
///   Garden = up to 7 m around a house, behind a wall. Lanes are always kept free between two gardens and beside the roads.
///   Paving = lanes, pavements and the square.   Land = the other big open places: grass with a few trees.
/// It only makes geometry and lists, so it knows nothing about Unity's scene. GardensDetail gives it the grid and uses the result.
/// </summary>
public class GardenMaker
{
    public enum Floor : byte { Outside, Road, House, Town, Garden, Paving, Land }
    public enum Kind { Olive, Palm, Bush }
    public enum Look { WhiteStone, Plaster, Carved, Door, Paint, Flowers }        // one material each
    public enum Prop { IronGate, Pot }

    public class Part
    {
        public readonly List<Vector3> verts = new List<Vector3>(), normals = new List<Vector3>();
        public readonly List<Vector2> uvs = new List<Vector2>();
        public readonly List<int> tris = new List<int>();
    }
    public struct Plant { public Vector2 pos; public Kind kind; public float scale; }
    public struct Placed { public Prop prop; public Vector3 pos, forward; public float scale; }

    public float gardenDepth = 7f;        // how far a garden reaches from its house
    public float laneWidth = 5.4f;        // free space between two gardens: a car passes easily
    public float roadSide = 3.2f;         // free space beside a road
    public float smallestGarden = 45f;    // m2
    public float bigGarden = 230f;        // m2: from here a garden gets a low wall and an iron gate, so you see inside
    public float treeStep = 9f;           // metres between the trees on open land
    public float flowerAmount = 0.7f;     // 0 = no bougainvillea on the walls, 1 = everywhere
    public float plantAmount = 0.75f;     // 0 = empty gardens, 1 = full gardens
    public Vector2 square;                // the middle of the village square
    public float squareRadius;            // 0 = this patch has no square

    readonly int w, h;
    readonly float cell;
    readonly Vector2 corner;
    readonly Floor[] map;
    readonly bool[] keepFree;
    readonly Func<float, float, float> ground;
    readonly Func<Look, Vector3, Part> target;
    readonly System.Random rng;

    public readonly List<Plant> plants = new List<Plant>();
    public readonly List<Placed> props = new List<Placed>();
    public readonly List<Vector3> busy = new List<Vector3>();       // the gates (x, z, radius): nothing may stand in front of them
    public int gardens, gates, flowers;
    public float wallMetres;

    /// <summary>map and keepFree have w x h squares; square 0 is the south-west one.</summary>
    public GardenMaker(Floor[] map, bool[] keepFree, int w, int h, float cell, Vector2 corner, Func<float, float, float> ground,
                       Func<Look, Vector3, Part> target, int seed)
    {
        this.map = map; this.keepFree = keepFree; this.w = w; this.h = h; this.cell = cell; this.corner = corner;
        this.ground = ground; this.target = target; rng = new System.Random(seed);
    }

    float Rnd() { return (float)rng.NextDouble(); }

    // ================================================================ 1. the plan

    public void Plan()
    {
        int n = w * h;
        int[] nearest;
        float[] toRoad = Distance(i => map[i] == Floor.Road, out nearest);
        float[] toHouse = Distance(i => map[i] == Floor.House, out nearest);
        int[] block = Blocks(Floor.House);
        // the line half way between two houses that belong to different blocks
        var middle = new bool[n];
        for (int y = 0; y < h - 1; y++)
            for (int x = 0; x < w - 1; x++)
            {
                int i = y * w + x, a = Owner(nearest[i], block);
                if (a != Owner(nearest[i + 1], block) || a != Owner(nearest[i + w], block)) middle[i] = true;
            }
        int[] unused;
        float[] toMiddle = Distance(i => middle[i], out unused);

        var garden = new bool[n];
        for (int i = 0; i < n; i++)
            garden[i] = map[i] == Floor.Town && !keepFree[i] && toHouse[i] < gardenDepth && toRoad[i] > roadSide && toMiddle[i] > laneWidth * 0.5f;
        garden = Open(garden, 1.6f);                                   // no thin slices
        DropSmall(garden, smallestGarden);

        var land = new bool[n];
        for (int i = 0; i < n; i++) land[i] = map[i] == Floor.Town && !garden[i] && !keepFree[i] && toHouse[i] > 9f && toRoad[i] > 3.5f;
        land = Open(land, 3f);
        DropSmall(land, 80f);

        for (int i = 0; i < n; i++)
            if (map[i] == Floor.Town) map[i] = garden[i] ? Floor.Garden : land[i] && !InSquare(i) ? Floor.Land : Floor.Paving;
    }

    bool InSquare(int i)
    {
        Vector2 p = corner + new Vector2((i % w + 0.5f) * cell, (i / w + 0.5f) * cell);
        return squareRadius > 0f && (p - square).magnitude < squareRadius;
    }

    static int Owner(int square, int[] block) { return square < 0 ? 0 : block[square]; }

    // Metres from every square to the nearest square that is "it", and which one that is (two sweeps over the grid)
    public float[] Distance(Func<int, bool> it, out int[] nearest)
    {
        int n = w * h;
        var from = new int[n];
        for (int i = 0; i < n; i++) from[i] = it(i) ? i : -1;
        for (int pass = 0; pass < 2; pass++)
        {
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++) { Try(from, x, y, x - 1, y); Try(from, x, y, x, y - 1); Try(from, x, y, x - 1, y - 1); Try(from, x, y, x + 1, y - 1); }
                for (int x = w - 1; x >= 0; x--) Try(from, x, y, x + 1, y);
            }
            for (int y = h - 1; y >= 0; y--)
            {
                for (int x = w - 1; x >= 0; x--) { Try(from, x, y, x + 1, y); Try(from, x, y, x, y + 1); Try(from, x, y, x + 1, y + 1); Try(from, x, y, x - 1, y + 1); }
                for (int x = 0; x < w; x++) Try(from, x, y, x - 1, y);
            }
        }
        var d = new float[n];
        for (int i = 0; i < n; i++) d[i] = from[i] < 0 ? 9999f : Mathf.Sqrt(Square(i % w, i / w, from[i])) * cell;
        nearest = from;
        return d;
    }

    float Square(int x, int y, int to) { float a = x - to % w, b = y - to / w; return a * a + b * b; }

    void Try(int[] from, int x, int y, int nx, int ny)
    {
        if (nx < 0 || ny < 0 || nx >= w || ny >= h) return;
        int other = from[ny * w + nx], i = y * w + x;
        if (other >= 0 && (from[i] < 0 || Square(x, y, other) < Square(x, y, from[i]))) from[i] = other;
    }

    // Removes everything thinner than 2 x r, and rounds the corners a little
    bool[] Open(bool[] m, float r)
    {
        int[] unused;
        float[] inside = Distance(i => !m[i], out unused);
        float[] back = Distance(i => inside[i] > r, out unused);
        var result = new bool[m.Length];
        for (int i = 0; i < m.Length; i++) result[i] = m[i] && back[i] <= r;
        return result;
    }

    int[] Blocks(Floor kind) { int count; return Label(i => map[i] == kind, out count, null); }

    // Gives every connected group of squares its own number (1, 2, 3...). sizes gets the number of squares.
    int[] Label(Func<int, bool> it, out int count, List<int> sizes)
    {
        var label = new int[w * h];
        var todo = new Stack<int>();
        count = 0;
        for (int start = 0; start < label.Length; start++)
        {
            if (label[start] != 0 || !it(start)) continue;
            label[start] = ++count;
            int size = 0;
            todo.Push(start);
            while (todo.Count > 0)
            {
                int i = todo.Pop(), x = i % w, y = i / w;
                size++;
                for (int k = 0; k < 4; k++)
                {
                    int nx = x + (k == 0 ? 1 : k == 1 ? -1 : 0), ny = y + (k == 2 ? 1 : k == 3 ? -1 : 0);
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                    int j = ny * w + nx;
                    if (label[j] == 0 && it(j)) { label[j] = count; todo.Push(j); }
                }
            }
            if (sizes != null) sizes.Add(size);
        }
        return label;
    }

    void DropSmall(bool[] m, float m2)
    {
        int count; var sizes = new List<int>();
        int[] label = Label(i => m[i], out count, sizes);
        for (int i = 0; i < m.Length; i++) if (label[i] > 0 && sizes[label[i] - 1] * cell * cell < m2) m[i] = false;
    }

    Floor At(Vector2 p)
    {
        int x = Mathf.FloorToInt((p.x - corner.x) / cell), y = Mathf.FloorToInt((p.y - corner.y) / cell);
        return x < 0 || y < 0 || x >= w || y >= h ? Floor.Outside : map[y * w + x];
    }

    // ================================================================ 2. walls, gates, flowers

    public void Build()
    {
        int count; var sizes = new List<int>();
        int[] label = Label(i => map[i] == Floor.Garden, out count, sizes);
        gardens = count;
        int[] unused;
        float[] toRoad = Distance(i => map[i] == Floor.Road, out unused);

        var runs = new Dictionary<int, List<Run>>();
        foreach (var loop in Outlines(i => map[i] == Floor.Garden))
        {
            int id = label[loop.square];
            if (!runs.ContainsKey(id)) runs[id] = new List<Run>();
            var pts = Simplify(loop.points, 0.9f);
            for (int i = 0; i < pts.Count; i++) FreeParts(pts[i], pts[(i + 1) % pts.Count], runs[id]);
        }
        foreach (var kv in runs)
        {
            bool big = sizes[kv.Key - 1] * cell * cell > bigGarden;
            // the gate goes in a long piece of wall, close to a road
            Run best = null; float score = float.MaxValue;
            foreach (var r in kv.Value)
            {
                if (r.len < 4.2f) continue;
                Vector2 m = r.a + r.dir * (r.len * 0.5f), out2 = m + new Vector2(r.dir.y, -r.dir.x) * 2f;
                int x = Mathf.Clamp(Mathf.FloorToInt((m.x - corner.x) / cell), 0, w - 1), y = Mathf.Clamp(Mathf.FloorToInt((m.y - corner.y) / cell), 0, h - 1);
                float s = Mathf.Min(toRoad[y * w + x], 60f) - r.len * 0.5f + (At(out2) == Floor.Paving ? 0f : 40f);
                if (s < score) { score = s; best = r; }
            }
            bool iron = big && best != null && best.len > 5f;
            float high = iron ? 1.15f : 1.75f + Rnd() * 0.45f;
            foreach (var r in kv.Value)
            {
                Post(r, 0f, high); Post(r, r.len, high);
                if (r != best) { Wall(r, 0f, r.len, high); continue; }
                float x = r.len * 0.5f, half = iron ? 1.9f : DoorHalf;
                Wall(r, 0f, x - half, high);
                Wall(r, x + half, r.len, high);
                if (iron) IronGate(r, x); else DoorGate(r, x);
                Vector2 mid = r.a + r.dir * x;
                busy.Add(new Vector3(mid.x, mid.y, 3f));
                gates++;
            }
        }
        Planting();
    }

    class Run { public Vector2 a, dir; public float len; }

    // The parts of this side that are not already closed by a house
    void FreeParts(Vector2 a, Vector2 b, List<Run> list)
    {
        float len = (b - a).magnitude;
        if (len < 0.3f) return;
        Vector2 dir = (b - a) * (1f / len), outward = new Vector2(dir.y, -dir.x);
        int n = Mathf.Max(1, Mathf.RoundToInt(len / 0.5f));
        float start = -1f;
        for (int i = 0; i <= n; i++)
        {
            Vector2 p = a + dir * (len * (i + 0.5f) / n);
            bool free = i < n && At(p + outward * 0.6f) != Floor.House && At(p + outward * 1.3f) != Floor.House;
            if (free && start < 0f) start = len * i / n;
            if (!free && start >= 0f)
            {
                // reach into the house a little, so there is no gap
                float s0 = start > 0.01f ? start - 0.6f : 0f, s1 = i < n ? len * i / n + 0.6f : len;
                if (s1 - s0 > 0.8f) list.Add(new Run { a = a + dir * s0, dir = dir, len = s1 - s0 });
                start = -1f;
            }
        }
    }

    const float Thick = 0.28f, DoorHalf = 1.5f;
    static readonly Rect[] Drapes = { new Rect(0f, 0.5f, 0.5f, 0.5f), new Rect(0f, 0.5f, 0.5f, 0.5f), new Rect(0.5f, 0.5f, 0.5f, 0.5f), new Rect(0f, 0f, 0.5f, 0.5f) };      // where the flowers sit in Flowers.png

    void Wall(Run r, float from, float to, float high)
    {
        float len = to - from;
        if (len < 0.3f) return;
        wallMetres += len;
        int n = Mathf.Max(1, Mathf.CeilToInt(len / 3f));                     // steps of 3 m, so it follows the hill
        for (int i = 0; i < n; i++)
        {
            float s0 = from + len * i / n, s1 = from + len * (i + 1) / n;
            float g0 = G(r, s0), g1 = G(r, s1), top = (g0 + g1) * 0.5f + high;
            Box(Look.WhiteStone, r, s0, s1, Mathf.Min(g0, g1) - 0.5f, top, -Thick * 0.5f, Thick * 0.5f);
            Box(Look.Plaster, r, s0, s1, top, top + 0.09f, -Thick * 0.5f - 0.04f, Thick * 0.5f + 0.04f);
        }
        if (high < 1.5f) return;
        for (float s = from + 1.5f; s < to - 1.2f; s += 3.7f)                  // bougainvillea falling over the wall, in two layers
        {
            if (Rnd() > flowerAmount) continue;
            Rect pic = Drapes[rng.Next(Drapes.Length)];
            float wide = Mathf.Min(1.45f + Rnd() * 0.55f, Mathf.Min(s - from, to - s) + 0.15f), up = G(r, s) + high + 0.62f, down = up - high - 0.55f;
            Flowers(r, pic, s - wide, s + wide, down, up, 0.24f, 0.34f);
            Flowers(r, pic, s + wide * 0.85f, s - wide * 0.85f, down + 0.35f, up - 0.06f, 0.36f, 0.5f);
            Flowers(r, pic, s - wide * 0.9f, s + wide * 0.9f, down + 0.5f, up + 0.05f, -0.24f, -0.34f);
            flowers++;
        }
    }

    // A little pillar at every corner: it hides the joint of two walls
    void Post(Run r, float s, float high)
    {
        if (At(r.a + r.dir * s) == Floor.House) return;
        float g = G(r, s);
        Box(Look.WhiteStone, r, s - 0.2f, s + 0.2f, g - 0.6f, g + high + 0.16f, -0.2f, 0.2f);
        Box(Look.Plaster, r, s - 0.25f, s + 0.25f, g + high + 0.16f, g + high + 0.26f, -0.25f, 0.25f);
    }

    // The studded Tunisian door: an arch in a white wall, carved stone around it, a step, two flower pots
    void DoorGate(Run r, float x)
    {
        const float R = 0.86f, H = 2.715f, Top = 3.2f, T = 0.25f;               // half width and height of the opening, height and half thickness of the wall
        const int N = 12;
        float g = G(r, x), low = Mathf.Min(G(r, x - DoorHalf), G(r, x + DoorHalf)) - 0.5f - g;
        var arch = new Vector2[N + 1];
        for (int i = 0; i <= N; i++) { float a = Mathf.PI * (1f - i / (float)N); arch[i] = new Vector2(Mathf.Cos(a) * R, H - R + Mathf.Sin(a) * R); }
        int colour = rng.Next(10); colour = colour < 7 ? 0 : colour < 9 ? 1 : 2;        // blue, sometimes yellow or green
        Func<Vector2, Vector2> doorUv = p => new Vector2((341f + p.x / 0.905f * 340f + colour * 682f) / 2048f, (2f + p.y / 0.905f * 340f) / 1024f);
        foreach (float side in new[] { 1f, -1f })
        {
            Flat(Look.Plaster, r, x, g, new Vector2(-DoorHalf, low), new Vector2(-R, low), new Vector2(-DoorHalf, Top), new Vector2(-R, Top), T, side, null);
            Flat(Look.Plaster, r, x, g, new Vector2(R, low), new Vector2(DoorHalf, low), new Vector2(R, Top), new Vector2(DoorHalf, Top), T, side, null);
            for (int i = 0; i < N; i++)
            {
                Vector2 a = arch[i], b = arch[i + 1];
                Flat(Look.Plaster, r, x, g, a, b, new Vector2(a.x, Top), new Vector2(b.x, Top), T, side, null);
                Flat(Look.Door, r, x, g, new Vector2(a.x, 0f), new Vector2(b.x, 0f), a, b, 0.04f, side, doorUv);
                Reveal(r, x, g, a, b, 0.04f * side, T * side);
            }
            Reveal(r, x, g, new Vector2(-R, 0f), arch[0], 0.04f * side, T * side);
            Reveal(r, x, g, arch[N], new Vector2(R, 0f), 0.04f * side, T * side);
        }
        Vector3 d = new Vector3(r.dir.x, 0f, r.dir.y);
        Quad(Look.Plaster, P(r, x - DoorHalf, g + low, -T), P(r, x - DoorHalf, g + low, T), P(r, x - DoorHalf, g + Top, -T), P(r, x - DoorHalf, g + Top, T), -d, new Rect(0f, 0f, 2f * T / 3f, (Top - low) / 3f));
        Quad(Look.Plaster, P(r, x + DoorHalf, g + low, T), P(r, x + DoorHalf, g + low, -T), P(r, x + DoorHalf, g + Top, T), P(r, x + DoorHalf, g + Top, -T), d, new Rect(0f, 0f, 2f * T / 3f, (Top - low) / 3f));
        Box(Look.Paint, r, x - DoorHalf - 0.1f, x + DoorHalf + 0.1f, g + Top, g + Top + 0.1f, -T - 0.12f, T + 0.12f);
        Box(Look.Carved, r, x - 1.15f, x + 1.15f, g + low, g + 0.05f, -T + 0.01f, 0.62f);

        // carved stones around the door
        const float B = 0.25f, Gap = 0.008f;
        float each = (H - R) / 5f;
        for (int i = 0; i < 5; i++)
        {
            float y0 = i * each + Gap, y1 = (i + 1) * each - Gap;
            Stone(r, x, g, new Vector2(-R - B, y0), new Vector2(-R, y0), new Vector2(-R - B, y1), new Vector2(-R, y1), T, 0.05f);
            Stone(r, x, g, new Vector2(R, y0), new Vector2(R + B, y0), new Vector2(R, y1), new Vector2(R + B, y1), T, 0.05f);
        }
        for (int i = 0; i < 11; i++)
        {
            float a0 = Mathf.PI * (1f - i / 11f) - 0.007f, a1 = Mathf.PI * (1f - (i + 1) / 11f) + 0.007f;
            Vector2 c = new Vector2(0f, H - R), u0 = new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)), u1 = new Vector2(Mathf.Cos(a1), Mathf.Sin(a1));
            Stone(r, x, g, c + u0 * R, c + u1 * R, c + u0 * (R + B), c + u1 * (R + B), T, i == 5 ? 0.09f : 0.05f);
        }
        foreach (float s in new[] { x - 1.42f, x + 1.42f })
            if (Rnd() < 0.8f) Pot(P(r, s, G(r, s), T + 0.32f));
    }

    // The iron gate between two pillars: you see the garden behind it
    void IronGate(Run r, float x)
    {
        float g = G(r, x), low = Mathf.Min(G(r, x - 1.9f), G(r, x + 1.9f)) - 0.5f;
        foreach (float s in new[] { x - 1.7f, x + 1.7f })
        {
            Box(Look.WhiteStone, r, s - 0.22f, s + 0.22f, low, g + 2.3f, -0.22f, 0.22f);
            Box(Look.Plaster, r, s - 0.28f, s + 0.28f, g + 2.3f, g + 2.4f, -0.28f, 0.28f);
            Box(Look.Plaster, r, s - 0.18f, s + 0.18f, g + 2.4f, g + 2.5f, -0.18f, 0.18f);
        }
        Box(Look.Carved, r, x - 1.5f, x + 1.5f, low, g + 0.02f, -0.2f, 0.2f);
        props.Add(new Placed { prop = Prop.IronGate, pos = P(r, x, g + 0.03f, 0f), forward = new Vector3(r.dir.y, 0f, -r.dir.x), scale = 1f });
        foreach (float s in new[] { x - 1.7f, x + 1.7f }) Pot(P(r, s, G(r, s), 0.55f));
    }

    void Pot(Vector3 at)
    {
        props.Add(new Placed { prop = Prop.Pot, pos = at, forward = Vector3.right, scale = 1.75f + Rnd() * 0.4f });
        float turn = Rnd() * 3f;
        for (int k = 0; k < 3; k++)                                          // three crossed pictures make a round plant
        {
            float a = turn + k * Mathf.PI / 3f;
            Vector3 side = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 0.36f, up = new Vector3(0f, 0.46f, 0f), b = at + new Vector3(0f, 0.34f, 0f);
            Quad(Look.Flowers, b - side, b + side, b - side + up, b + side + up, new Vector3(side.z, 0.5f, -side.x).normalized, new Rect(0.565f, 0.1f, 0.385f, 0.25f));
        }
    }

    // ================================================================ 3. plants

    void Planting()
    {
        int[] unused;
        float[] deep = Distance(i => map[i] != Floor.Garden, out unused), open = Distance(i => map[i] != Floor.Land, out unused);
        int s = Mathf.Max(1, Mathf.RoundToInt(3.6f / cell));
        for (int y = 0; y < h; y += s)
            for (int x = 0; x < w; x += s)
            {
                int px = Mathf.Min(w - 1, x + rng.Next(s)), py = Mathf.Min(h - 1, y + rng.Next(s)), i = py * w + px;
                if (deep[i] < 1.3f || Rnd() > plantAmount) continue;
                float r = Rnd();
                Kind k = r < 0.34f && deep[i] > 1.6f ? Kind.Olive : r < 0.46f && deep[i] > 1.8f ? Kind.Palm : Kind.Bush;
                Add(px, py, k, k == Kind.Bush ? 0.6f + Rnd() * 0.45f : 0.5f + Rnd() * 0.25f);
            }
        s = Mathf.Max(1, Mathf.RoundToInt(treeStep / cell));
        for (int y = 0; y < h; y += s)
            for (int x = 0; x < w; x += s)
            {
                int px = Mathf.Min(w - 1, x + rng.Next(s)), py = Mathf.Min(h - 1, y + rng.Next(s)), i = py * w + px;
                if (open[i] < 2f || Rnd() < 0.2f) continue;
                float r = Rnd();
                Kind k = r < 0.6f ? Kind.Olive : r < 0.72f ? Kind.Palm : Kind.Bush;
                Add(px, py, k, k == Kind.Bush ? 0.8f + Rnd() * 0.4f : 0.75f + Rnd() * 0.35f);
            }
    }

    void Add(int x, int y, Kind k, float scale) { plants.Add(new Plant { pos = corner + new Vector2((x + 0.5f) * cell, (y + 0.5f) * cell), kind = k, scale = scale }); }

    // ================================================================ outlines

    public struct Loop { public List<Vector2> points; public int square; }

    /// <summary>The edges of an area, as closed lines with the area on the left side.</summary>
    public List<Loop> Outlines(Func<int, bool> it)
    {
        var next = new Dictionary<long, List<int>>();                       // from a corner: where the border goes (0 right, 1 up, 2 left, 3 down)
        Func<int, int, bool> In = (x, y) => x >= 0 && y >= 0 && x < w && y < h && it(y * w + x);
        Action<int, int, int> Edge = (x, y, d) => { long k = (long)y * (w + 1) + x; List<int> l; if (!next.TryGetValue(k, out l)) next[k] = l = new List<int>(2); l.Add(d); };
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                if (!In(x, y)) continue;
                if (!In(x, y - 1)) Edge(x, y, 0);
                if (!In(x + 1, y)) Edge(x + 1, y, 1);
                if (!In(x, y + 1)) Edge(x + 1, y + 1, 2);
                if (!In(x - 1, y)) Edge(x, y + 1, 3);
            }
        var loops = new List<Loop>();
        foreach (long key in new List<long>(next.Keys))
            while (next[key].Count > 0)
            {
                int x = (int)(key % (w + 1)), y = (int)(key / (w + 1)), last = -1;
                var pts = new List<Vector2>();
                int first = next[key][0], sx = first == 0 ? x : first == 1 ? x - 1 : first == 2 ? x - 1 : x, sy = first == 0 ? y : first == 1 ? y : first == 2 ? y - 1 : y - 1;
                while (true)
                {
                    long k = (long)y * (w + 1) + x;
                    List<int> l;
                    if (!next.TryGetValue(k, out l) || l.Count == 0) break;
                    int d = l[0];
                    if (l.Count > 1 && last >= 0) foreach (int c in l) if (c == (last + 1) % 4) d = c;       // two areas touch at a corner: turn left, stay on ours
                    l.Remove(d);
                    if (d != last) pts.Add(corner + new Vector2(x * cell, y * cell));
                    last = d;
                    x += d == 0 ? 1 : d == 2 ? -1 : 0; y += d == 1 ? 1 : d == 3 ? -1 : 0;
                }
                if (pts.Count >= 4) loops.Add(new Loop { points = pts, square = sy * w + sx });
            }
        return loops;
    }

    /// <summary>Straightens a closed line: no point moves more than "allowed" metres.</summary>
    public static List<Vector2> Simplify(List<Vector2> p, float allowed)
    {
        int a = 0, b = 0;
        for (int i = 1; i < p.Count; i++) if ((p[i] - p[0]).sqrMagnitude > (p[b] - p[0]).sqrMagnitude) b = i;
        for (int i = 0; i < p.Count; i++) if ((p[i] - p[b]).sqrMagnitude > (p[a] - p[b]).sqrMagnitude) a = i;
        if (a > b) { int t = a; a = b; b = t; }
        var keep = new bool[p.Count];
        keep[a] = keep[b] = true;
        Split(p, a, b, allowed, keep);
        Split(p, b, a + p.Count, allowed, keep);
        var result = new List<Vector2>();
        for (int i = 0; i < p.Count; i++) if (keep[i]) result.Add(p[i]);
        return result;
    }

    static void Split(List<Vector2> p, int a, int b, float allowed, bool[] keep)
    {
        int n = p.Count, far = -1;
        float most = allowed;
        Vector2 s = p[a % n], e = p[b % n] - s;
        float len = e.magnitude;
        for (int i = a + 1; i < b; i++)
        {
            Vector2 q = p[i % n] - s;
            float d = len < 0.001f ? q.magnitude : Mathf.Abs(q.x * e.y - q.y * e.x) / len;
            if (d > most) { most = d; far = i; }
        }
        if (far < 0) return;
        keep[far % n] = true;
        Split(p, a, far, allowed, keep);
        Split(p, far, b, allowed, keep);
    }

    // ================================================================ shapes. s = metres along the wall, o = metres towards the street

    float G(Run r, float s) { Vector2 p = r.a + r.dir * s; return ground(p.x, p.y); }
    static Vector3 P(Run r, float s, float y, float o) { Vector2 p = r.a + r.dir * s; return new Vector3(p.x + r.dir.y * o, y, p.y - r.dir.x * o); }

    static float Tile(Look m) { return m == Look.WhiteStone ? 2.4f : m == Look.Carved ? 1.6f : 3f; }                // metres that one picture covers

    void Box(Look m, Run r, float s0, float s1, float y0, float y1, float o0, float o1)
    {
        Vector3 n = new Vector3(r.dir.y, 0f, -r.dir.x), d = new Vector3(r.dir.x, 0f, r.dir.y);
        float t = Tile(m), u = s0 / t, v = y0 / t, len = (s1 - s0) / t, high = (y1 - y0) / t, deep = (o1 - o0) / t;
        Quad(m, P(r, s0, y0, o1), P(r, s1, y0, o1), P(r, s0, y1, o1), P(r, s1, y1, o1), n, new Rect(u, v, len, high));
        Quad(m, P(r, s1, y0, o0), P(r, s0, y0, o0), P(r, s1, y1, o0), P(r, s0, y1, o0), -n, new Rect(u, v, len, high));
        Quad(m, P(r, s0, y0, o0), P(r, s0, y0, o1), P(r, s0, y1, o0), P(r, s0, y1, o1), -d, new Rect(u, v, deep, high));
        Quad(m, P(r, s1, y0, o1), P(r, s1, y0, o0), P(r, s1, y1, o1), P(r, s1, y1, o0), d, new Rect(u, v, deep, high));
        Quad(m, P(r, s0, y1, o1), P(r, s1, y1, o1), P(r, s0, y1, o0), P(r, s1, y1, o0), Vector3.up, new Rect(u, v, len, deep));
        if (m != Look.WhiteStone) Quad(m, P(r, s0, y0, o0), P(r, s1, y0, o0), P(r, s0, y0, o1), P(r, s1, y0, o1), Vector3.down, new Rect(u, v, len, deep));
    }

    // A flat piece on the front (side 1) or the back (side -1) of the gate. a b = lower corners, c d = upper corners, measured from the middle of the gate
    void Flat(Look m, Run r, float x, float g, Vector2 a, Vector2 b, Vector2 c, Vector2 d, float o, float side, Func<Vector2, Vector2> uv)
    {
        if (uv == null) uv = p => p * (1f / Tile(m));
        if (side < 0f) { Vector2 t = a; a = b; b = t; t = c; c = d; d = t; }
        o *= side;
        Four(m, P(r, x + a.x, g + a.y, o), P(r, x + b.x, g + b.y, o), P(r, x + c.x, g + c.y, o), P(r, x + d.x, g + d.y, o), new Vector3(r.dir.y, 0f, -r.dir.x) * side, uv(a), uv(b), uv(c), uv(d));
    }

    // The inside of the arch, from the door (o0) to the face of the wall (o1)
    void Reveal(Run r, float x, float g, Vector2 a, Vector2 b, float o0, float o1)
    {
        Vector2 e = (b - a) * (1f / (b - a).magnitude), inward = new Vector2(e.y, -e.x);
        Vector3 n = new Vector3(r.dir.x * inward.x, inward.y, r.dir.y * inward.x);
        if (o1 < 0f) { Vector2 t = a; a = b; b = t; }
        Quad(Look.Carved, P(r, x + a.x, g + a.y, o1), P(r, x + a.x, g + a.y, o0), P(r, x + b.x, g + b.y, o1), P(r, x + b.x, g + b.y, o0), n, new Rect(0f, a.y / 1.6f, 0.13f, (b - a).magnitude / 1.6f));
    }

    // One carved stone that stands out of the wall
    void Stone(Run r, float x, float g, Vector2 a, Vector2 b, Vector2 c, Vector2 d, float o, float outBy)
    {
        Vector2 shift = new Vector2(Rnd(), Rnd());                            // every stone shows another part of the picture
        Flat(Look.Carved, r, x, g, a, b, c, d, o + outBy, 1f, p => p * (1f / 1.6f) + shift);
        var ring = new[] { a, b, d, c };
        for (int i = 0; i < 4; i++)
        {
            Vector2 p = ring[i], q = ring[(i + 1) % 4], e = (q - p) * (1f / (q - p).magnitude);
            Vector3 n = new Vector3(r.dir.x * e.y, -e.x, r.dir.y * e.y);
            Quad(Look.Carved, P(r, x + p.x, g + p.y, o), P(r, x + q.x, g + q.y, o), P(r, x + p.x, g + p.y, o + outBy), P(r, x + q.x, g + q.y, o + outBy), n, new Rect(shift.x, shift.y, (q - p).magnitude / 1.6f, outBy / 1.6f));
        }
    }

    // A picture of flowers that hangs a little away from the wall. The light comes from above, so it is lit like a round bush.
    void Flowers(Run r, Rect pic, float s0, float s1, float y0, float y1, float oDown, float oUp)
    {
        Vector3 n = (new Vector3(r.dir.y, 0f, -r.dir.x) * (oUp < 0f ? -1f : 1f) + Vector3.up * 0.7f).normalized;
        Quad(Look.Flowers, P(r, s0, y0, oDown), P(r, s1, y0, oDown), P(r, s0, y1, oUp), P(r, s1, y1, oUp), n, pic);
    }

    void Quad(Look m, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, Rect uv)
    {
        Four(m, a, b, c, d, n, new Vector2(uv.x, uv.y), new Vector2(uv.x + uv.width, uv.y), new Vector2(uv.x, uv.y + uv.height), new Vector2(uv.x + uv.width, uv.y + uv.height));
    }

    // a b = lower corners, c d = upper corners, seen from the side where the normal points
    void Four(Look m, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud)
    {
        var part = target(m, a);
        int i = part.verts.Count;
        part.verts.Add(a); part.verts.Add(b); part.verts.Add(c); part.verts.Add(d);
        for (int k = 0; k < 4; k++) part.normals.Add(n);
        part.uvs.Add(ua); part.uvs.Add(ub); part.uvs.Add(uc); part.uvs.Add(ud);
        part.tris.AddRange(new[] { i, i + 2, i + 1, i + 1, i + 2, i + 3 });
    }
}
