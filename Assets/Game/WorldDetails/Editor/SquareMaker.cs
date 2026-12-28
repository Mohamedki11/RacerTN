using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Decides where the things of the village stand: the fountain, the café under the olive tree, benches and lamps.
/// One is common and the others are rare, like the choices we made. It only makes a list; SquareDetail builds it.
/// </summary>
public class SquareMaker
{
    public enum Thing { Fountain, OliveSeat, WoodBench, TiledBench, BlueBench, Lamp, PillarLamp, WoodTable, BlueChair, WhiteTable, WhiteChair, RoundTable }
    public struct Item { public Thing thing; public Vector2 pos, forward; }

    public readonly List<Item> items = new List<Item>();
    readonly GardenMaker.Floor[] map;
    readonly bool[] keepFree;
    readonly int n;
    readonly float cell;
    readonly Vector2 start;
    readonly GardenMaker plan;
    readonly List<Vector3> busy;                                                  // x, z, radius
    readonly Func<float, float, float> ground;
    readonly System.Random rng;

    public SquareMaker(GardenMaker.Floor[] map, bool[] keepFree, int n, float cell, Vector2 start, GardenMaker plan, Func<float, float, float> ground, int seed)
    {
        this.map = map; this.keepFree = keepFree; this.n = n; this.cell = cell; this.start = start; this.plan = plan; this.ground = ground;
        busy = new List<Vector3>(plan.busy);
        rng = new System.Random(seed);
    }

    float Rnd() { return (float)rng.NextDouble(); }
    static Vector2 Dir(float angle) { return new Vector2(Mathf.Sin(angle), Mathf.Cos(angle)); }

    Thing Bench() { float r = Rnd(); return r < 0.76f ? Thing.WoodBench : r < 0.88f ? Thing.TiledBench : Thing.BlueBench; }
    Thing LampKind() { return Rnd() < 0.94f ? Thing.Lamp : Thing.PillarLamp; }

    // ================================================================ the square

    public void Square(Vector2 middle, float radius)
    {
        // the fountain goes on the flattest place close to the middle
        Vector2 best = middle; float score = float.MaxValue;
        for (int i = 0; i < 60; i++)
        {
            Vector2 p = middle + Dir(i * 2.4f) * (i * 0.1f);
            if (!Free(p, 3.4f)) continue;
            float low = float.MaxValue, high = float.MinValue;
            for (int k = 0; k < 8; k++) { Vector2 q = p + Dir(k * Mathf.PI / 4f) * 3f; float g = ground(q.x, q.y); low = Mathf.Min(low, g); high = Mathf.Max(high, g); }
            float s = high - low + i * 0.01f;
            if (s < score) { score = s; best = p; }
        }
        Put(Thing.Fountain, best, new Vector2(0f, 1f), 3.6f);

        // the way in comes from the nearest road and stays open
        float entry = 0f, near = float.MaxValue;
        for (int i = 0; i < map.Length; i++)
        {
            if (map[i] != GardenMaker.Floor.Road) continue;
            Vector2 d = Middle(i) - middle;
            if (d.sqrMagnitude < near) { near = d.sqrMagnitude; entry = Mathf.Atan2(d.x, d.y); }
        }

        // the café: an old olive tree in a round seat, with the tables in its shade
        foreach (float turn in new[] { 2.3f, -2.3f, 3.1f, 1.7f, -1.7f })
        {
            Vector2 cafe = middle + Dir(entry + turn) * (radius * 0.62f);
            if (!Free(cafe, 6.5f)) continue;
            Put(Thing.OliveSeat, cafe, new Vector2(0f, 1f), 2.8f);
            for (int i = 0; i < 7; i++) Table(cafe + Dir(i * Mathf.PI * 2f / 7f + 0.3f) * (4.5f + (i % 2) * 0.9f), 0f);
            busy.Add(new Vector3(cafe.x, cafe.y, 5.5f));
            break;
        }
        for (int i = 0; i < 8; i++)                                               // benches that look at the fountain
        {
            float a = entry + (i + 0.5f) * Mathf.PI / 4f;
            Vector2 p = best + Dir(a) * 6.8f;
            if (Free(p, 1.3f)) Put(Bench(), p, Dir(a) * -1f, 1.4f);
        }
        for (int i = 0; i < 8; i++)                                               // lamps around the edge, one on each side of the way in
        {
            Vector2 p = middle + Dir(entry + (i + 0.5f) * Mathf.PI / 4f) * (radius - 2.2f);
            if (Free(p, 0.5f)) Put(LampKind(), p, middle - p, 0.6f);
        }
    }

    // One table with two or three chairs. Nearly always blue, very rarely white plastic.
    void Table(Vector2 p, float away)
    {
        if (!Free(p, 0.9f + away)) return;
        bool white = Rnd() < 0.07f;
        float turn = Rnd() * 6.28f;
        Put(white ? Thing.WhiteTable : Thing.WoodTable, p, Dir(turn), 0f);
        int chairs = Rnd() < 0.3f ? 2 : 3;
        for (int i = 0; i < chairs; i++)
        {
            float a = turn + (i + 0.5f) * Mathf.PI * 2f / chairs + (Rnd() - 0.5f) * 0.3f;
            Put(white ? Thing.WhiteChair : Thing.BlueChair, p + Dir(a) * (0.86f + Rnd() * 0.12f), Dir(a + (Rnd() - 0.5f) * 0.5f) * -1f, 0f);
        }
        busy.Add(new Vector3(p.x, p.y, 1.4f));
    }

    // ================================================================ the lanes

    /// <summary>Benches and lamps along the garden walls, and a small café in front of one house. A car always has 4.5 m left.</summary>
    public void Lanes(Vector2 corner, float size)
    {
        int[] wall, house, road;
        float[] toWall = plan.Distance(i => map[i] == GardenMaker.Floor.Garden, out wall), toHouse = plan.Distance(i => map[i] == GardenMaker.Floor.House, out house), toRoad = plan.Distance(i => map[i] == GardenMaker.Floor.Road, out road);
        var order = new List<int>();
        for (int i = 0; i < map.Length; i++)
        {
            Vector2 p = Middle(i);
            if (map[i] == GardenMaker.Floor.Paving && p.x > corner.x + 3f && p.y > corner.y + 3f && p.x < corner.x + size - 3f && p.y < corner.y + size - 3f) order.Add(i);
        }
        for (int i = order.Count - 1; i > 0; i--) { int k = rng.Next(i + 1), t = order[i]; order[i] = order[k]; order[k] = t; }

        int cafes = 0, benches = 0, lamps = 0;
        foreach (int i in order)                                                  // a row of three tables along a house
        {
            if (cafes > 0) break;
            if (toHouse[i] < 1.4f || toHouse[i] > 1.9f || toRoad[i] < 5f || toWall[i] < 4.5f) continue;
            Vector2 p = Middle(i), away = Away(i, house[i]), side = new Vector2(away.y, -away.x);
            if (!Open(p, away, 6.5f) || !Clear(p + side * 2.6f, 0.9f) || !Clear(p - side * 2.6f, 0.9f) || !Clear(p, 0.9f)) continue;
            for (int k = -1; k <= 1; k++) Table(p + side * (2.6f * k), 0f);
            cafes++;
        }
        foreach (int i in order)
        {
            if (benches >= 7) break;
            if (toWall[i] < 0.75f || toWall[i] > 1.2f || toHouse[i] < 2.5f || toRoad[i] < 1.6f) continue;
            Vector2 p = Middle(i), away = Away(i, wall[i]);
            if (!Open(p, away, 5.5f) || !Clear(p, 1.3f) || Near(p, 26f, true)) continue;
            Put(Bench(), p, away, 1.5f);
            benches++;
        }
        foreach (int i in order)
        {
            if (lamps >= 12) break;
            if (toWall[i] < 0.5f || toWall[i] > 0.9f || toRoad[i] < 6f) continue;       // the roads have their own lamps
            Vector2 p = Middle(i), away = Away(i, wall[i]);
            if (!Open(p, away, 5f) || !Clear(p, 0.4f) || Near(p, 24f, false)) continue;
            Put(LampKind(), p, away, 0.7f);
            lamps++;
        }
    }

    // ================================================================ small questions

    Vector2 Middle(int i) { return start + new Vector2((i % n + 0.5f) * cell, (i / n + 0.5f) * cell); }

    // from the nearest wall into the lane
    Vector2 Away(int i, int from) { Vector2 d = Middle(i) - Middle(from); return d * (1f / Mathf.Max(0.01f, d.magnitude)); }

    int Index(Vector2 p)
    {
        int x = Mathf.FloorToInt((p.x - start.x) / cell), y = Mathf.FloorToInt((p.y - start.y) / cell);
        return x < 0 || y < 0 || x >= n || y >= n ? -1 : y * n + x;
    }

    // Is there room for a car in front of it?
    bool Open(Vector2 p, Vector2 dir, float metres)
    {
        for (float d = 0.5f; d <= metres; d += 0.5f)
        {
            int i = Index(p + dir * d);
            if (i < 0 || map[i] != GardenMaker.Floor.Paving && map[i] != GardenMaker.Floor.Road && map[i] != GardenMaker.Floor.Land) return false;
        }
        return true;
    }

    // Nothing else stands here, and no mission needs it
    bool Clear(Vector2 p, float r)
    {
        foreach (var b in busy) { Vector2 d = p - new Vector2(b.x, b.y); if (d.magnitude < b.z + r) return false; }
        for (float a = 0f; a < 6.2f; a += 0.785f) { int i = Index(p + Dir(a) * r); if (i < 0 || keepFree[i]) return false; }
        return true;
    }

    // Clear, and stone all around
    bool Free(Vector2 p, float r)
    {
        if (!Clear(p, r)) return false;
        for (float d = 0f; d <= r; d += 0.5f)
            for (float a = 0f; a < 6.2f; a += 0.4f) { int i = Index(p + Dir(a) * d); if (i < 0 || map[i] != GardenMaker.Floor.Paving || keepFree[i]) return false; }
        return true;
    }

    bool Near(Vector2 p, float r, bool bench)
    {
        foreach (var it in items)
            if ((bench ? it.thing >= Thing.WoodBench && it.thing <= Thing.BlueBench : it.thing == Thing.Lamp || it.thing == Thing.PillarLamp) && (it.pos - p).magnitude < r) return true;
        return false;
    }

    void Put(Thing t, Vector2 p, Vector2 forward, float room)
    {
        items.Add(new Item { thing = t, pos = p, forward = forward * (1f / Mathf.Max(0.001f, forward.magnitude)) });
        if (room > 0f) busy.Add(new Vector3(p.x, p.y, room));
    }
}
