using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Saves the paint and the grass of one patch before anything is changed, and puts them back exactly.
/// It also makes the borders soft: next to a square that is not built yet, the new ground fades into the old one.
/// The files are in the folder WorldDetailsBackup, next to Assets.
/// </summary>
public static class PatchBackup
{
    const string Folder = "WorldDetailsBackup";
    struct Area { public Terrain t; public int x, y, w, h; }

    static string DataFile(string patch) { return Folder + "/" + patch + ".bytes"; }
    static string SumFile(string patch) { return Folder + "/" + patch + ".sum"; }
    static string FullFile(string patch) { return Folder + "/" + patch + ".full"; }          // the new paint without soft borders
    public static bool Exists(string patch) { return File.Exists(DataFile(patch)); }

    // The part of every terrain that lies in the patch, in squares of a grid with "across" squares per terrain
    static List<Area> Parts(Patch patch, Func<TerrainData, int> across)
    {
        var list = new List<Area>();
        foreach (var t in Terrain.activeTerrains)
        {
            Vector3 p = t.transform.position, s = t.terrainData.size;
            int n = across(t.terrainData);
            if (n < 1) continue;
            int x0 = At(patch.corner.x - p.x, s.x, n), x1 = At(patch.corner.x + Patch.Size - p.x, s.x, n), y0 = At(patch.corner.y - p.z, s.z, n), y1 = At(patch.corner.y + Patch.Size - p.z, s.z, n);
            if (x1 > x0 && y1 > y0) list.Add(new Area { t = t, x = x0, y = y0, w = x1 - x0, h = y1 - y0 });
        }
        return list;
    }

    static int At(float metres, float size, int n) { return Mathf.Clamp(Mathf.RoundToInt(metres / size * n), 0, n); }

    /// <summary>Goes over all the paint squares of the patch: change(terrain data, paint, row, column, world x, world z).</summary>
    public static void EditPaint(Patch patch, Action<TerrainData, float[,,], int, int, float, float> change)
    {
        foreach (var a in Parts(patch, td => td.alphamapWidth))
        {
            var td = a.t.terrainData;
            Vector3 o = a.t.transform.position;
            var p = td.GetAlphamaps(a.x, a.y, a.w, a.h);
            for (int j = 0; j < a.h; j++)
                for (int i = 0; i < a.w; i++)
                    change(td, p, j, i, o.x + (a.x + i) * td.size.x / td.alphamapWidth, o.z + (a.y + j) * td.size.z / td.alphamapHeight);
            td.SetAlphamaps(a.x, a.y, p);
            EditorUtility.SetDirty(td);
        }
    }

    /// <summary>Adds blades of the wild grass where "here" says so.</summary>
    public static void AddGrass(Patch patch, Func<float, float, bool> here)
    {
        var rng = new System.Random(5);
        foreach (var a in Parts(patch, td => td.detailPrototypes.Length > 0 ? td.detailResolution : 0))
        {
            var td = a.t.terrainData;
            Vector3 o = a.t.transform.position;
            var wild = WildGrass(td);
            foreach (int l in wild)
            {
                var d = td.GetDetailLayer(a.x, a.y, a.w, a.h, l);
                for (int j = 0; j < a.h; j++)
                    for (int i = 0; i < a.w; i++)
                        if (rng.NextDouble() < 0.9 / wild.Count && here(o.x + (a.x + i + 0.5f) * td.size.x / td.detailResolution, o.z + (a.y + j + 0.5f) * td.size.z / td.detailResolution)) d[j, i] += 1;
                td.SetDetailLayer(a.x, a.y, l, d);
            }
            EditorUtility.SetDirty(td);
        }
    }

    static List<int> WildGrass(TerrainData td)
    {
        var list = new List<int>();
        for (int l = 0; l < td.detailPrototypes.Length; l++) { var g = td.detailPrototypes[l].prototype; if (g != null && g.name.Contains("WildGrass")) list.Add(l); }
        return list;
    }

    // ================================================================ save and restore

    /// <summary>Before building.</summary>
    public static void Save(Patch patch)
    {
        Directory.CreateDirectory(Folder);
        using (var f = new BinaryWriter(File.Create(DataFile(patch.name))))
        {
            WritePaint(f, patch);
            var parts = Parts(patch, td => td.detailPrototypes.Length > 0 ? td.detailResolution : 0);
            f.Write(parts.Count);
            foreach (var a in parts)
            {
                var wild = WildGrass(a.t.terrainData);
                f.Write(a.t.name); f.Write(a.x); f.Write(a.y); f.Write(a.w); f.Write(a.h); f.Write(wild.Count);
                foreach (int l in wild)
                {
                    f.Write(l);
                    foreach (int v in a.t.terrainData.GetDetailLayer(a.x, a.y, a.w, a.h, l)) f.Write(v);
                }
            }
        }
    }

    /// <summary>After building: remembers how the paint looks now, to notice later if another tool painted over it.</summary>
    public static void Seal(Patch patch) { File.WriteAllText(SumFile(patch.name), Sum(patch).ToString("R", System.Globalization.CultureInfo.InvariantCulture)); }

    public static bool ChangedSince(Patch patch)
    {
        double then;
        if (!File.Exists(SumFile(patch.name))) return false;                      // the last Build stopped half way: put everything back
        return !double.TryParse(File.ReadAllText(SumFile(patch.name)), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out then) || Math.Abs(Sum(patch) - then) > 1.0;
    }

    static double Sum(Patch patch)
    {
        double sum = 0;
        foreach (var a in Parts(patch, td => td.alphamapWidth))
        {
            var p = a.t.terrainData.GetAlphamaps(a.x, a.y, a.w, a.h);
            for (int j = 0; j < a.h; j++) for (int i = 0; i < a.w; i++) for (int l = 0; l < p.GetLength(2); l++) sum += p[j, i, l] * (1 + (i * 31 + j * 17 + l * 7) % 101);
        }
        return sum;
    }

    public static void Restore(Patch patch)
    {
        using (var f = new BinaryReader(File.OpenRead(DataFile(patch.name))))
        {
            foreach (var old in ReadPaint(f))
            {
                if (old.td == null) { Debug.LogWarning("World Details: a terrain has changed too much, so I left its paint alone."); continue; }
                old.td.SetAlphamaps(old.x, old.y, old.p);
                EditorUtility.SetDirty(old.td);
            }
            for (int k = f.ReadInt32(); k > 0; k--)
            {
                var td = DataOf(f.ReadString());
                int x = f.ReadInt32(), y = f.ReadInt32(), w = f.ReadInt32(), h = f.ReadInt32();
                for (int c = f.ReadInt32(); c > 0; c--)
                {
                    int l = f.ReadInt32();
                    var d = new int[h, w];
                    for (int j = 0; j < h; j++) for (int i = 0; i < w; i++) d[j, i] = f.ReadInt32();
                    if (td == null || l >= td.detailPrototypes.Length || x + w > td.detailResolution || y + h > td.detailResolution) continue;
                    td.SetDetailLayer(x, y, l, d);
                    EditorUtility.SetDirty(td);
                }
            }
        }
    }

    public static void Forget(string patch) { File.Delete(DataFile(patch)); File.Delete(SumFile(patch)); File.Delete(FullFile(patch)); }

    class Paint { public TerrainData td; public Vector3 origin; public int x, y; public float[,,] p; }

    static void WritePaint(BinaryWriter f, Patch patch)
    {
        var parts = Parts(patch, td => td.alphamapWidth);
        f.Write(parts.Count);
        foreach (var a in parts)
        {
            f.Write(a.t.name); f.Write(a.x); f.Write(a.y); f.Write(a.w); f.Write(a.h); f.Write(a.t.terrainData.alphamapLayers);
            foreach (float v in a.t.terrainData.GetAlphamaps(a.x, a.y, a.w, a.h)) f.Write(v);
        }
    }

    // td is null when that terrain doesn't fit any more
    static List<Paint> ReadPaint(BinaryReader f)
    {
        var list = new List<Paint>();
        for (int k = f.ReadInt32(); k > 0; k--)
        {
            var t = Named(f.ReadString());
            var td = t == null ? null : t.terrainData;
            int x = f.ReadInt32(), y = f.ReadInt32(), w = f.ReadInt32(), h = f.ReadInt32(), L = f.ReadInt32(), now = td == null ? L : Mathf.Max(L, td.alphamapLayers);
            var p = new float[h, w, now];                                          // layers that were added since then get 0
            for (int j = 0; j < h; j++) for (int i = 0; i < w; i++) for (int l = 0; l < L; l++) p[j, i, l] = f.ReadSingle();
            bool fits = td != null && td.alphamapLayers == now && x + w <= td.alphamapWidth && y + h <= td.alphamapHeight;
            list.Add(new Paint { td = fits ? td : null, origin = fits ? t.transform.position : Vector3.zero, x = x, y = y, p = p });
        }
        return list;
    }

    // ================================================================ soft borders

    /// <summary>Every patch that is built now.</summary>
    public static List<string> Built()
    {
        var list = new List<string>();
        if (Directory.Exists(Folder)) foreach (string f in Directory.GetFiles(Folder, "*.sum")) if (Exists(Path.GetFileNameWithoutExtension(f))) list.Add(Path.GetFileNameWithoutExtension(f));
        return list;
    }

    /// <summary>Fades the new ground into the old grey floor at every side where the neighbour is not built. False = another tool painted here, so nothing was touched.</summary>
    public static bool SmoothBorders(Patch patch)
    {
        if (!File.Exists(SumFile(patch.name)) || ChangedSince(patch)) return false;
        if (!File.Exists(FullFile(patch.name))) using (var f = new BinaryWriter(File.Create(FullFile(patch.name)))) WritePaint(f, patch);
        List<Paint> before, full;
        using (var f = new BinaryReader(File.OpenRead(DataFile(patch.name)))) before = ReadPaint(f);
        using (var f = new BinaryReader(File.OpenRead(FullFile(patch.name)))) full = ReadPaint(f);

        char c = patch.name[0]; int row = int.Parse(patch.name.Substring(1));
        var next = new[] { (char)(c - 1) + "" + row, (char)(c + 1) + "" + row, c + "" + (row + 1), c + "" + (row - 1) };      // west, east, south, north
        var grey = new float[4][];
        for (int side = 0; side < 4; side++) grey[side] = Exists(next[side]) ? null : GreyBeside(patch, side);

        for (int k = 0; k < full.Count; k++)
        {
            Paint a = before[k], b = full[k];
            if (a.td == null || b.td == null) continue;
            var td = b.td;
            for (int j = 0; j < b.p.GetLength(0); j++)
                for (int i = 0; i < b.p.GetLength(1); i++)
                {
                    float x = b.origin.x + (b.x + i) * td.size.x / td.alphamapWidth - patch.corner.x, z = b.origin.z + (b.y + j) * td.size.z / td.alphamapHeight - patch.corner.y;
                    float keep = 1f;                                               // 1 = the new ground, 0 = the old one
                    for (int side = 0; side < 4; side++)
                    {
                        if (grey[side] == null) continue;
                        float d = side == 0 ? x : side == 1 ? Patch.Size - x : side == 2 ? z : Patch.Size - z;
                        if (d > 24f) continue;
                        float wave = Mathf.PerlinNoise((patch.corner.x + x) * 0.07f, (patch.corner.y + z) * 0.07f) * 15f + Mathf.PerlinNoise((patch.corner.x + x) * 0.4f, (patch.corner.y + z) * 0.4f) * 3f;
                        float fade = Mathf.SmoothStep(0f, 1f, (d - wave) / 5f);
                        keep = Mathf.Min(keep, Mathf.Lerp(1f, fade, grey[side][Mathf.Clamp(Mathf.RoundToInt(side < 2 ? z : x), 0, (int)Patch.Size)]));
                    }
                    if (keep < 1f) for (int l = 0; l < b.p.GetLength(2); l++) b.p[j, i, l] = Mathf.Lerp(l < a.p.GetLength(2) ? a.p[j, i, l] : 0f, b.p[j, i, l], keep);
                }
            td.SetAlphamaps(b.x, b.y, b.p);
            EditorUtility.SetDirty(td);
        }
        Seal(patch);
        return true;
    }

    // For every metre along a side: how grey the floor is just outside. Only there the border needs to be soft.
    static float[] GreyBeside(Patch patch, int side)
    {
        int n = (int)Patch.Size + 1;
        var raw = new float[n]; var soft = new float[n];
        for (int i = 0; i < n; i++)
        {
            float x = patch.corner.x + (side == 0 ? -2f : side == 1 ? Patch.Size + 2f : i), z = patch.corner.y + (side == 2 ? -2f : side == 3 ? Patch.Size + 2f : i);
            var t = Patch.TerrainAt(x, z);
            if (t == null) continue;
            var td = t.terrainData;
            int g = Patch.GreyFloor(td);
            if (g < 0) continue;
            Vector3 o = t.transform.position;
            raw[i] = td.GetAlphamaps(Mathf.Clamp(Mathf.RoundToInt((x - o.x) / td.size.x * td.alphamapWidth), 0, td.alphamapWidth - 1), Mathf.Clamp(Mathf.RoundToInt((z - o.z) / td.size.z * td.alphamapHeight), 0, td.alphamapHeight - 1), 1, 1)[0, 0, g];
        }
        for (int i = 0; i < n; i++)
        {
            float sum = 0f;
            for (int k = -5; k <= 5; k++) sum += raw[Mathf.Clamp(i + k, 0, n - 1)];
            soft[i] = Mathf.Clamp01(sum / 11f * 1.6f);
        }
        return soft;
    }

    static Terrain Named(string name)
    {
        foreach (var t in Terrain.activeTerrains) if (t.name == name) return t;
        return null;
    }

    static TerrainData DataOf(string name) { var t = Named(name); return t == null ? null : t.terrainData; }
}
