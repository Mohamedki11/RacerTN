using System;
using System.Collections.Generic;

/// <summary>
/// The maths behind RacerTN -> Fix The Coast. Only numbers in, numbers out, so it can be tested without Unity.
/// The whole map is one grid of N x N points, 'step' metres apart. Heights are measured from the sea (0 = water level).
/// </summary>
public static class CoastMath
{
    public class Input
    {
        public int n;
        public float step;
        public float[] ground;       // height of the ground at every point
        public float[] road;         // height of the road surface, NaN where there is no road
        public bool[] path;          // small paths without a road mesh (harbour walls)
        public int[] building;       // which building stands here, -1 = none
        public int buildings;

        public float roadLevel = 1f;         // roads never lower than this above the sea
        public float pathLevel = 1.2f;
        public float bank = 0.6f;            // how steep the bank next to a raised road is (0.6 = 60 cm down per metre)
        public float shoulder = 3f;          // flat ground next to the road
        public float keepIsland = 6000f;     // m2: bigger islands stay
        public float fillPool = 5000f;       // m2: bigger water stays
    }

    public class Output
    {
        public float[] change;       // metres up (+) or down (-) at every point
        public float[] houseChange;  // one number per building, so a house moves as one piece
        public bool[] sunk, filled, bank;
        public int islands, pools, roadPoints;
        public float islandArea, poolArea, highest;
    }

    const float Far = 1e9f;

    public static Output Solve(Input a)
    {
        int n = a.n, count = n * n;
        float cell = a.step * a.step;
        var o = new Output { sunk = new bool[count], filled = new bool[count], bank = new bool[count], houseChange = new float[a.buildings] };

        // What we stand on: the road surface where there is a road, else the ground
        var start = new float[count];
        var h = new float[count];
        for (int i = 0; i < count; i++) h[i] = start[i] = float.IsNaN(a.road[i]) ? a.ground[i] : a.road[i];

        // 1. Roads, harbour paths and houses in the water get dry ground under them, with a bank down to the sea floor
        Raise(a, h, i => !float.IsNaN(a.road[i]), a.roadLevel, a.shoulder, o);
        Raise(a, h, i => a.path[i], a.pathLevel, 2f, o);
        Raise(a, h, i => a.building[i] >= 0, a.roadLevel - 0.1f, a.shoulder, o);
        for (int i = 0; i < count; i++) if (!float.IsNaN(a.road[i]) && h[i] - start[i] > 0.05f) o.roadPoints++;

        // 2. Water that is not connected to the sea: fill the small pools
        int[] label; List<int> size; List<bool> edge;
        Label(n, i => h[i] < 0.12f, false, out label, out size, out edge);
        int sea = Biggest(size);
        for (int k = 0; k < size.Count; k++)
            if (k != sea && !edge[k] && size[k] * cell < a.fillPool) { o.pools++; o.poolArea += size[k] * cell; }
        for (int i = 0; i < count; i++)
        {
            int k = label[i];
            o.filled[i] = k >= 0 && k != sea && !edge[k] && size[k] * cell < a.fillPool;
        }
        if (o.pools > 0)
        {
            float[] toPool = Distance(n, a.step, i => o.filled[i]), inside = Distance(n, a.step, i => !o.filled[i]);
            for (int i = 0; i < count; i++)
                if (toPool[i] < 8f) h[i] = Math.Max(h[i], 0.7f - 0.1f * toPool[i] + 0.25f * Math.Min(1f, inside[i] / 12f));
        }

        // 3. Land that is not connected to the mainland: small islands without roads or houses go down
        Label(n, i => h[i] >= 0f, true, out label, out size, out edge);
        int main = Biggest(size);
        var used = new bool[size.Count];
        for (int i = 0; i < count; i++)
            if (label[i] >= 0 && (!float.IsNaN(a.road[i]) || a.path[i] || a.building[i] >= 0)) used[label[i]] = true;
        var keep = new bool[count];
        for (int k = 0; k < size.Count; k++)
            if (k != main && !used[k] && size[k] * cell < a.keepIsland) { o.islands++; o.islandArea += size[k] * cell; }
        for (int i = 0; i < count; i++)
        {
            int k = label[i];
            if (k < 0) continue;
            keep[i] = k == main || used[k] || size[k] * cell >= a.keepIsland;
            o.sunk[i] = !keep[i];
        }

        // 4. The sea floor: gently deeper the farther from the shore. Only goes down, never up. This also removes the sandbanks.
        float[] shore = Distance(n, a.step, i => keep[i]);
        for (int i = 0; i < count; i++)
            if (!keep[i]) h[i] = Math.Min(h[i], -Math.Min(28f, shore[i] * 0.1f));

        // 5. How much everything moves, softened so nothing gets a hard edge
        var d = new float[count];
        for (int i = 0; i < count; i++) d[i] = h[i] - start[i];
        d = Blur(n, Blur(n, d));
        for (int i = 0; i < count; i++) if (!float.IsNaN(a.road[i])) d[i] = Math.Max(d[i], a.roadLevel - 0.1f - start[i]);     // never softened below the promise

        // LOCK: ground, roads and houses that are already high and dry never move, whatever happens next to them
        float dry = Math.Max(a.roadLevel, a.pathLevel) + 0.5f;
        for (int i = 0; i < count; i++) if (keep[i] && start[i] > dry) d[i] = 0f;

        // houses move as one piece
        var sum = new float[a.buildings];
        var num = new int[a.buildings];
        for (int i = 0; i < count; i++) { int b = a.building[i]; if (b >= 0) { sum[b] += d[i]; num[b]++; } }
        for (int b = 0; b < a.buildings; b++) o.houseChange[b] = num[b] > 0 && Math.Abs(sum[b] / num[b]) > 0.02f ? sum[b] / num[b] : 0f;
        for (int i = 0; i < count; i++) { int b = a.building[i]; if (b >= 0 && float.IsNaN(a.road[i])) d[i] = o.houseChange[b]; }
        for (int i = 0; i < count; i++)
        {
            if (Math.Abs(d[i]) < 0.004f) d[i] = 0f;
            o.highest = Math.Max(o.highest, d[i]);
        }
        o.change = d;
        return o;
    }

    static void Raise(Input a, float[] h, Func<int, bool> on, float level, float shoulder, Output o)
    {
        float[] away = Distance(a.n, a.step, on);
        for (int i = 0; i < h.Length; i++)
        {
            if (away[i] > 70f) continue;
            float want = level - a.bank * Math.Max(0f, away[i] - shoulder);
            float before = h[i];
            h[i] = SoftMax(before, want, 0.5f);
            if (h[i] - before > 0.5f && away[i] > shoulder) o.bank[i] = true;
        }
    }

    // max() with a rounded corner
    static float SoftMax(float a, float b, float k)
    {
        float x = Math.Max(k - Math.Abs(a - b), 0f) / k;
        return Math.Max(a, b) + x * x * k * 0.25f;
    }

    /// <summary>Metres to the nearest point where 'on' is true (0 on the point itself).</summary>
    public static float[] Distance(int n, float step, Func<int, bool> on)
    {
        var d = new float[n * n];
        for (int i = 0; i < d.Length; i++) d[i] = on(i) ? 0f : Far;
        float s = step, g = step * 1.4142f;
        for (int r = 0; r < n; r++)
            for (int c = 0; c < n; c++)
            {
                int i = r * n + c; float v = d[i];
                if (c > 0) v = Math.Min(v, d[i - 1] + s);
                if (r > 0)
                {
                    v = Math.Min(v, d[i - n] + s);
                    if (c > 0) v = Math.Min(v, d[i - n - 1] + g);
                    if (c < n - 1) v = Math.Min(v, d[i - n + 1] + g);
                }
                d[i] = v;
            }
        for (int r = n - 1; r >= 0; r--)
            for (int c = n - 1; c >= 0; c--)
            {
                int i = r * n + c; float v = d[i];
                if (c < n - 1) v = Math.Min(v, d[i + 1] + s);
                if (r < n - 1)
                {
                    v = Math.Min(v, d[i + n] + s);
                    if (c < n - 1) v = Math.Min(v, d[i + n + 1] + g);
                    if (c > 0) v = Math.Min(v, d[i + n - 1] + g);
                }
                d[i] = v;
            }
        return d;
    }

    // Numbers every connected piece: 0, 1, 2... (-1 = not part of any). edge = the piece touches the border of the map.
    static void Label(int n, Func<int, bool> on, bool corners, out int[] label, out List<int> size, out List<bool> edge)
    {
        label = new int[n * n];
        size = new List<int>(); edge = new List<bool>();
        for (int i = 0; i < label.Length; i++) label[i] = on(i) ? -2 : -1;
        var todo = new Stack<int>();
        for (int first = 0; first < label.Length; first++)
        {
            if (label[first] != -2) continue;
            int id = size.Count, count = 0; bool touches = false;
            label[first] = id; todo.Push(first);
            while (todo.Count > 0)
            {
                int i = todo.Pop(), r = i / n, c = i % n;
                count++;
                if (r == 0 || c == 0 || r == n - 1 || c == n - 1) touches = true;
                for (int dr = -1; dr <= 1; dr++)
                    for (int dc = -1; dc <= 1; dc++)
                    {
                        if (dr == 0 && dc == 0 || !corners && dr != 0 && dc != 0) continue;
                        int rr = r + dr, cc = c + dc;
                        if (rr < 0 || cc < 0 || rr >= n || cc >= n) continue;
                        int j = rr * n + cc;
                        if (label[j] != -2) continue;
                        label[j] = id; todo.Push(j);
                    }
            }
            size.Add(count); edge.Add(touches);
        }
    }

    static int Biggest(List<int> size)
    {
        int best = -1;
        for (int k = 0; k < size.Count; k++) if (best < 0 || size[k] > size[best]) best = k;
        return best;
    }

    static float[] Blur(int n, float[] v)
    {
        var o = new float[v.Length];
        for (int r = 0; r < n; r++)
            for (int c = 0; c < n; c++)
            {
                int l = Math.Max(0, c - 1), t = Math.Min(n - 1, c + 1), b = Math.Max(0, r - 1) * n, u = Math.Min(n - 1, r + 1) * n, m = r * n;
                o[m + c] = (v[b + l] + v[b + t] + v[u + l] + v[u + t] + 2f * (v[b + c] + v[u + c] + v[m + l] + v[m + t]) + 4f * v[m + c]) / 16f;
            }
        return o;
    }
}
