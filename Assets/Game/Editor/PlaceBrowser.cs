using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Editor window: lists the real places found in the OSM data (cafes, hotels, viewpoints, piers...).
// Search or filter by kind, click "Show" to fly the Scene view there, or "Marker" to drop an empty object
// named after the place, ready to use as a mission stop.
// Menu: RacerTN > Place Browser. Run the OSM Importer first (it now saves the places).
public class PlaceBrowser : EditorWindow
{
    [SerializeField] string osmJsonPath = "Assets/Game/RawData/SidiBouSaid/osm_world.json";
    [SerializeField] string search = "";
    [SerializeField] int kindIndex = 0;
    [SerializeField] bool onlyNamed = true;
    [SerializeField] bool onlyInsideTerrain = true;
    [SerializeField] bool sortByImportance = true;
    [SerializeField] float viewDistance = 120f;

    OsmPlace[] places = new OsmPlace[0];
    string[] kinds = { "All" };
    List<OsmPlace> shown = new List<OsmPlace>();
    Vector2 scroll;
    string status = "Click Load.";

    [MenuItem("RacerTN/Place Browser")]
    static void Open() { GetWindow<PlaceBrowser>("Place Browser"); }

    void OnEnable() { Load(); }

    void OnGUI()
    {
        EditorGUILayout.Space();
        osmJsonPath = EditorGUILayout.TextField("OSM JSON", osmJsonPath);
        if (GUILayout.Button("Reload places")) Load();

        if (places.Length == 0)
        {
            EditorGUILayout.HelpBox(status, MessageType.Info);
            return;
        }

        EditorGUILayout.BeginHorizontal();
        search = EditorGUILayout.TextField("Search name", search);
        EditorGUILayout.EndHorizontal();
        kindIndex = EditorGUILayout.Popup("Kind", Mathf.Clamp(kindIndex, 0, kinds.Length - 1), kinds);
        onlyNamed = EditorGUILayout.Toggle("Only places with a name", onlyNamed);
        onlyInsideTerrain = EditorGUILayout.Toggle("Only inside the built terrain", onlyInsideTerrain);
        sortByImportance = EditorGUILayout.Toggle("Sort by importance", sortByImportance);
        viewDistance = EditorGUILayout.FloatField("Scene view distance (m)", viewDistance);

        Refilter();
        EditorGUILayout.LabelField(shown.Count + " of " + places.Length + " places", EditorStyles.miniLabel);

        scroll = EditorGUILayout.BeginScrollView(scroll);
        int count = 0;
        foreach (var p in shown)
        {
            if (++count > 300) { EditorGUILayout.LabelField("... more than 300 matches, narrow the search."); break; }
            EditorGUILayout.BeginHorizontal();
            string label = string.IsNullOrEmpty(p.name) ? "(no name)" : p.name;
            GUILayout.Label(label, GUILayout.MinWidth(120));
            GUILayout.Label(new GUIContent(p.kind + " " + p.importance, string.IsNullOrEmpty(p.nameLocal) ? "" : "OSM name: " + p.nameLocal),
                            EditorStyles.miniLabel, GUILayout.Width(90));
            GUILayout.Label(Mathf.RoundToInt(p.position.x) + ", " + Mathf.RoundToInt(p.position.y), EditorStyles.miniLabel, GUILayout.Width(90));
            if (GUILayout.Button("Show", GUILayout.Width(50))) Show(p);
            if (GUILayout.Button("Marker", GUILayout.Width(55))) MakeMarker(p);
            EditorGUILayout.EndHorizontal();
        }
        EditorGUILayout.EndScrollView();

        EditorGUILayout.HelpBox("Show = fly the Scene view there.  Marker = create an empty object named after the place, on the ground, " +
                                "under an object called 'Places'. Use it as a Stop, or move it onto the nearest road by hand.", MessageType.None);
    }

    void Load()
    {
        string full = Path.GetFullPath(osmJsonPath);
        if (!File.Exists(full)) { status = "File not found: " + full; places = new OsmPlace[0]; return; }
        var data = JsonUtility.FromJson<OsmWorldData>(File.ReadAllText(full));
        if (data == null || data.places == null || data.places.Length == 0)
        {
            status = "The JSON has no places yet. Run RacerTN > OSM Importer > Import OSM once, then Reload.";
            places = new OsmPlace[0];
            return;
        }
        places = data.places;
        var list = new List<string> { "All" };
        list.AddRange(places.Select(p => p.kind).Distinct().OrderBy(k => k));
        kinds = list.ToArray();
        kindIndex = 0;
        status = places.Length + " places loaded.";
    }

    void Refilter()
    {
        shown.Clear();
        string k = kindIndex > 0 && kindIndex < kinds.Length ? kinds[kindIndex] : null;
        string s = (search ?? "").Trim().ToLowerInvariant();
        foreach (var p in places)
        {
            if (k != null && p.kind != k) continue;
            if (onlyNamed && string.IsNullOrEmpty(p.name)) continue;
            if (onlyInsideTerrain && !InsideTerrain(p)) continue;
            if (s.Length > 0 && (p.name ?? "").ToLowerInvariant().IndexOf(s, StringComparison.Ordinal) < 0 &&
                p.kind.ToLowerInvariant().IndexOf(s, StringComparison.Ordinal) < 0) continue;
            shown.Add(p);
        }
        shown.Sort((a, b) =>
        {
            if (sortByImportance && a.importance != b.importance) return b.importance.CompareTo(a.importance);
            return string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase);
        });
    }

    // True if the place is above one of the built terrain chunks (so there is ground there)
    static bool InsideTerrain(OsmPlace p)
    {
        var terrains = Terrain.activeTerrains;
        if (terrains == null || terrains.Length == 0) return true;      // no terrain in the scene: do not hide anything
        foreach (var t in terrains)
        {
            Vector3 tp = t.transform.position, size = t.terrainData.size;
            if (p.position.x >= tp.x && p.position.x <= tp.x + size.x && p.position.y >= tp.z && p.position.y <= tp.z + size.z) return true;
        }
        return false;
    }

    static Vector3 Ground(OsmPlace p)
    {
        float y = 0f;
        foreach (var t in Terrain.activeTerrains)
        {
            Vector3 tp = t.transform.position, size = t.terrainData.size;
            if (p.position.x >= tp.x && p.position.x <= tp.x + size.x && p.position.y >= tp.z && p.position.y <= tp.z + size.z)
            {
                y = t.SampleHeight(new Vector3(p.position.x, 0f, p.position.y)) + tp.y;
                break;
            }
        }
        return new Vector3(p.position.x, y, p.position.y);
    }

    void Show(OsmPlace p)
    {
        var view = SceneView.lastActiveSceneView;
        if (view == null) { Debug.LogWarning("PlaceBrowser: open a Scene view first."); return; }
        view.LookAt(Ground(p), Quaternion.Euler(45f, view.rotation.eulerAngles.y, 0f), viewDistance);
    }

    void MakeMarker(OsmPlace p)
    {
        GameObject root = GameObject.Find("Places");
        if (root == null) { root = new GameObject("Places"); Undo.RegisterCreatedObjectUndo(root, "Create Places"); }

        string name = string.IsNullOrEmpty(p.name) ? p.kind : p.name;
        var go = new GameObject("Place_" + name);
        Undo.RegisterCreatedObjectUndo(go, "Create place marker");
        go.transform.SetParent(root.transform, false);
        go.transform.position = Ground(p);
        Selection.activeGameObject = go;
        Show(p);
    }
}
