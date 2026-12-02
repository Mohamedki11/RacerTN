using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Adds a "Find places..." button to MissionStop. Pick a real place from the OSM file and the stop moves there
/// (placed on the terrain). The position is saved in the scene, so nothing is read from the JSON at runtime.
/// </summary>
[CustomEditor(typeof(MissionStop))]
public class MissionStopEditor : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        EditorGUILayout.Space();
        if (GUILayout.Button("Find places..."))
            PlacePicker.Open((MissionStop)target);
        EditorGUILayout.HelpBox("Or just move this object by hand in the Scene view. Both work.", MessageType.None);
    }
}

public class PlacePicker : EditorWindow
{
    const string JsonPath = "Assets/Game/RawData/SidiBouSaid/osm_world.json";
    MissionStop stop;
    List<OsmPlace> all = new List<OsmPlace>();
    string search = "";
    Vector2 scroll;

    public static void Open(MissionStop s)
    {
        var w = GetWindow<PlacePicker>(true, "Pick a place");
        w.stop = s;
        w.Load();
        w.Show();
    }

    void Load()
    {
        all.Clear();
        if (!File.Exists(JsonPath)) { Debug.LogError("PlacePicker: " + JsonPath + " not found. Run RacerTN > OSM Importer first."); return; }
        var data = JsonUtility.FromJson<OsmWorldData>(File.ReadAllText(JsonPath));
        if (data == null || data.places == null) return;
        foreach (var p in data.places) if (!string.IsNullOrEmpty(p.name)) all.Add(p);
        all.Sort((a, b) => b.importance != a.importance ? b.importance.CompareTo(a.importance) : string.Compare(a.name, b.name));
    }

    void OnGUI()
    {
        if (stop == null) { Close(); return; }
        search = EditorGUILayout.TextField("Search", search);
        scroll = EditorGUILayout.BeginScrollView(scroll);
        int shown = 0;
        foreach (var p in all)
        {
            if (search.Length > 0 && p.name.IndexOf(search, System.StringComparison.OrdinalIgnoreCase) < 0 &&
                p.kind.IndexOf(search, System.StringComparison.OrdinalIgnoreCase) < 0) continue;
            if (++shown > 200) break;
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(p.name, GUILayout.Width(200));
            GUILayout.Label(p.kind, EditorStyles.miniLabel, GUILayout.Width(80));
            if (GUILayout.Button("Use", GUILayout.Width(50))) { Apply(p); Close(); GUIUtility.ExitGUI(); }
            EditorGUILayout.EndHorizontal();
        }
        EditorGUILayout.EndScrollView();
    }

    void Apply(OsmPlace p)
    {
        Undo.RecordObject(stop.transform, "Link stop to place");
        Undo.RecordObject(stop, "Link stop to place");
        Vector3 pos = new Vector3(p.position.x, 0f, p.position.y);
        var t = Terrain.activeTerrain;
        foreach (var tr in Terrain.activeTerrains)
        {
            Vector3 tp = tr.transform.position, size = tr.terrainData.size;
            if (pos.x >= tp.x && pos.x <= tp.x + size.x && pos.z >= tp.z && pos.z <= tp.z + size.z) { t = tr; break; }
        }
        pos.y = t != null ? t.SampleHeight(pos) + t.transform.position.y : 0f;
        stop.transform.position = pos;
        stop.placeName = p.name;
        if (string.IsNullOrEmpty(stop.label)) stop.label = p.name;
        EditorUtility.SetDirty(stop);
    }
}
