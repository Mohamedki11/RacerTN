using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// RacerTN > World Details
/// The one tool for everything that is added to the map. Type a patch (H6), tick what you want, press Build. Remove puts the patch back as it was.
/// It never changes roads, houses, the shape of the ground or the missions.
/// Each kind of addition has its own script in Assets/Game/WorldDetails/Editor and appears here by itself (see WorldDetail.cs).
/// </summary>
public class WorldDetails : EditorWindow
{
    const string RootName = "World Details";
    [SerializeField] string patch = "H6";
    List<WorldDetail> details;

    [MenuItem("RacerTN/World Details")]
    static void OpenWindow() { GetWindow<WorldDetails>("World Details").minSize = new Vector2(330f, 335f); }

    void OnGUI()
    {
        if (details == null) details = FindDetails();
        EditorGUILayout.BeginHorizontal();
        patch = EditorGUILayout.TextField("Patch (like H6)", patch).Trim().ToUpperInvariant();
        if (GUILayout.Button("Look", GUILayout.Width(60f))) Run(Look);
        EditorGUILayout.EndHorizontal();

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("What to add", EditorStyles.boldLabel);
        foreach (var d in details)
        {
            bool now = EditorGUILayout.ToggleLeft(d.Title, Wanted(d));
            if (now != Wanted(d)) EditorPrefs.SetBool(Key(d), now);
        }

        EditorGUILayout.Space();
        using (new EditorGUI.DisabledScope(Application.isPlaying))
        {
            if (GUILayout.Button("Build " + patch, GUILayout.Height(34f))) Run(Build);
            if (GUILayout.Button("Remove " + patch, GUILayout.Height(24f))) Run(() => { var p = Patch.Find(patch); if (p != null && Remove(p)) { SmoothBorders(); Done("World Details: " + p.name + " is empty again."); } });
            if (GUILayout.Button("Smooth the borders", GUILayout.Height(24f))) Run(() => Done("World Details: soft borders in " + SmoothBorders() + "."));
            if (GUILayout.Button("Find invisible walls in " + patch, GUILayout.Height(24f))) Run(FindInvisible);
            if (GUILayout.Button("Fix the tree trunks (whole map)", GUILayout.Height(24f))) Run(FixTrunks);
        }
        EditorGUILayout.HelpBox("Build first removes what this tool made in the patch before. Roads, houses and missions are never changed.", MessageType.Info);
    }

    static string Key(WorldDetail d) { return "RacerTN.WorldDetails." + d.GetType().Name; }
    static bool Wanted(WorldDetail d) { return EditorPrefs.GetBool(Key(d), true); }

    static List<WorldDetail> FindDetails()
    {
        var list = new List<WorldDetail>();
        foreach (var type in TypeCache.GetTypesDerivedFrom<WorldDetail>()) if (!type.IsAbstract) list.Add((WorldDetail)Activator.CreateInstance(type));
        list.Sort((a, b) => a.Order.CompareTo(b.Order));
        return list;
    }

    static void Run(Action action)
    {
        try { action(); }
        catch (Exception e) { Debug.LogError("World Details stopped: " + e.Message + "\n" + e.StackTrace); }
        finally { EditorUtility.ClearProgressBar(); }
    }

    void Look()
    {
        var p = Patch.Find(patch);
        if (p == null || SceneView.lastActiveSceneView == null) return;
        float x = p.corner.x + Patch.Size * 0.5f, z = p.corner.y + Patch.Size * 0.5f;
        SceneView.lastActiveSceneView.LookAt(new Vector3(x, Patch.Ground(x, z), z), Quaternion.Euler(50f, 0f, 0f), 90f);
    }

    void Build()
    {
        var p = Patch.Find(patch);
        if (p == null || !Remove(p)) return;
        p.Scan();
        PatchBackup.Save(p);

        var root = GameObject.Find(RootName);
        if (root == null) root = new GameObject(RootName);
        var parent = new GameObject(p.name).transform;
        parent.SetParent(root.transform, false);
        string report = "";
        try
        {
            foreach (var d in details ?? (details = FindDetails()))
            {
                if (!Wanted(d)) continue;
                EditorUtility.DisplayProgressBar("World Details", d.Title + "...", 0.6f);
                var group = new GameObject(d.Title).transform;
                group.SetParent(parent, false);
                report += "\n" + d.Title + ": " + d.Build(p, group);
            }
        }
        catch { Remove(p); throw; }                                               // never leave a patch half finished
        PatchBackup.Seal(p);
        SmoothBorders();
        Done("World Details: " + p.name + " is ready. " + p.missionPlaces + " mission places kept free. Save the scene (Ctrl+S) if you like it." + report);
    }

    // All the built patches, because a new patch also changes the borders of its neighbours
    static string SmoothBorders()
    {
        string list = "";
        foreach (string name in PatchBackup.Built())
        {
            EditorUtility.DisplayProgressBar("World Details", "Smoothing the borders of " + name + "...", 0.9f);
            var p = Patch.Find(name);
            if (p != null && PatchBackup.SmoothBorders(p)) list += (list == "" ? "" : ", ") + name;
        }
        return list == "" ? "no patch" : list;
    }

    // ================================================================ invisible walls

    // Everything in the patch that stops the car but that you can't see. It asks before it turns anything off (Ctrl+Z brings it back).
    void FindInvisible()
    {
        var p = Patch.Find(patch);
        if (p == null) return;
        Physics.SyncTransforms();
        var bad = new List<Collider>();
        string list = "";
        foreach (var c in FindObjectsByType<Collider>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (!c.enabled || c.isTrigger || c is TerrainCollider || c.name.StartsWith("Buildings") || c.name.StartsWith("Roads") || c.name.StartsWith("Gardens_")) continue;
            Vector3 m = c.bounds.center;
            if (m.x < p.corner.x || m.z < p.corner.y || m.x > p.corner.x + Patch.Size || m.z > p.corner.y + Patch.Size) continue;
            if (c.transform.root.name == RootName || c.GetComponentInParent<Rigidbody>() != null || (c.name.StartsWith("Colliders_") ? TreeAt(m) : Seen(c))) continue;
            bad.Add(c);
            list += "\n" + PathOf(c.transform) + "   x " + m.x.ToString("0") + "  z " + m.z.ToString("0") + "   size " + c.bounds.size.x.ToString("0.0") + " x " + c.bounds.size.y.ToString("0.0") + " x " + c.bounds.size.z.ToString("0.0");
        }
        if (bad.Count == 0) { Debug.Log("World Details: no invisible walls in " + p.name + "."); return; }
        var objects = new List<UnityEngine.Object>();
        foreach (var c in bad) if (!objects.Contains(c.gameObject)) objects.Add(c.gameObject);
        Selection.objects = objects.ToArray();
        Debug.Log("World Details: " + bad.Count + " invisible walls in " + p.name + " (they are selected now):" + list);
        if (!EditorUtility.DisplayDialog("World Details", bad.Count + " invisible walls in " + p.name + ". The list is in the Console.\n\nTurn them off? Ctrl+Z brings them back.", "Turn off", "Only show me")) return;
        foreach (var c in bad) { Undo.RecordObject(c, "Turn off invisible walls"); c.enabled = false; EditorUtility.SetDirty(c); }
        EditorSceneManager.MarkAllScenesDirty();
    }

    // The trunks were solid twice: in World/TreeColliders and inside the terrain colliders, which can keep old trees in their old places.
    // This keeps only the first kind, and makes it again from the trees that are really on the terrains now.
    static void FixTrunks()
    {
        var world = GameObject.Find("World");
        int trees = 0, old = 0, wrongData = 0, off = 0, made = 0;
        bool anySolid = false;
        foreach (var t in Terrain.activeTerrains)
        {
            trees += t.terrainData.treeInstances.Length;
            foreach (var kind in t.terrainData.treePrototypes) anySolid |= Solid(kind.prefab);
        }
        if (world == null || trees == 0) { Debug.LogWarning("World Details: I found no trees on the terrains, so I changed nothing."); return; }
        if (!anySolid) { Debug.LogWarning("World Details: none of the tree prefabs has a trunk collider, so I changed nothing. Send me this message."); return; }

        var before = world.transform.Find("TreeColliders");
        if (before != null) { old = before.GetComponentsInChildren<CapsuleCollider>(true).Length; Undo.DestroyObjectImmediate(before.gameObject); }
        var root = new GameObject("TreeColliders");
        root.transform.SetParent(world.transform, false);
        Undo.RegisterCreatedObjectUndo(root, "Fix the tree trunks");
        foreach (var t in Terrain.activeTerrains)
        {
            var td = t.terrainData;
            var ground = t.GetComponent<TerrainCollider>();
            if (ground != null)
            {
                var data = new SerializedObject(ground);
                var solidTrees = data.FindProperty("m_EnableTreeColliders");
                if (solidTrees != null && solidTrees.boolValue) { solidTrees.boolValue = false; off++; }
                data.ApplyModifiedProperties();
                if (ground.terrainData != td) { Undo.RecordObject(ground, "Fix the tree trunks"); ground.terrainData = td; wrongData++; }
                EditorUtility.SetDirty(ground);
            }
            var solid = new bool[td.treePrototypes.Length];                        // bushes and flowers have no capsule: the car drives through them
            for (int i = 0; i < solid.Length; i++) solid[i] = Solid(td.treePrototypes[i].prefab);
            GameObject go = null;
            foreach (var tree in td.treeInstances)
            {
                if (tree.prototypeIndex >= solid.Length || !solid[tree.prototypeIndex]) continue;
                if (go == null) { go = new GameObject("Colliders_" + t.name); go.transform.SetParent(root.transform, false); go.transform.position = Vector3.zero; go.isStatic = true; }
                Vector3 at = Vector3.Scale(tree.position, td.size) + t.transform.position;
                at.y = t.SampleHeight(at) + t.transform.position.y;
                var trunk = go.AddComponent<CapsuleCollider>();                    // the same size as in the Tree Builder
                trunk.direction = 1;
                trunk.radius = 0.3f * tree.widthScale;
                trunk.height = Mathf.Max(trunk.radius * 2f + 0.1f, 3.2f * tree.heightScale);
                trunk.center = go.transform.InverseTransformPoint(at) + new Vector3(0f, trunk.height * 0.5f, 0f);
                made++;
            }
        }
        Done("World Details: tree trunks fixed. " + made + " solid trunks for " + trees + " trees and bushes (there were " + old + "). Turned off the second copy in " + off
             + " terrains, and " + wrongData + " terrain colliders used old data. Save the scene (Ctrl+S).");
    }

    static bool Solid(GameObject tree) { return tree != null && tree.GetComponentInChildren<CapsuleCollider>() != null; }

    // Is there really a tree at this trunk? (terrain trees, or tree objects under World/Trees)
    static bool TreeAt(Vector3 trunk)
    {
        var t = Patch.TerrainAt(trunk.x, trunk.z);
        if (t != null)
            foreach (var tree in t.terrainData.treeInstances)
            {
                Vector3 at = Vector3.Scale(tree.position, t.terrainData.size) + t.transform.position;
                if (Mathf.Abs(at.x - trunk.x) < 1.5f && Mathf.Abs(at.z - trunk.z) < 1.5f) return true;
            }
        var world = GameObject.Find("World");
        var trees = world != null ? world.transform.Find("Trees") : null;
        if (trees != null)
            foreach (Transform chunk in trees)
                foreach (Transform tree in chunk)
                    if (Mathf.Abs(tree.position.x - trunk.x) < 1.5f && Mathf.Abs(tree.position.z - trunk.z) < 1.5f) return true;
        return false;
    }

    // Does this object, something inside it, or its parent draw a picture at the same place?
    static bool Seen(Collider c)
    {
        var from = c.transform.parent != null && c.transform.parent.childCount < 30 ? c.transform.parent : c.transform;
        foreach (var r in from.GetComponentsInChildren<Renderer>()) if (r.enabled && r.bounds.Intersects(c.bounds)) return true;
        return false;
    }

    static string PathOf(Transform t) { return t.parent == null ? t.name : PathOf(t.parent) + "/" + t.name; }

    static void Done(string message)
    {
        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkAllScenesDirty();
        SceneView.RepaintAll();
        Debug.Log(message);
    }

    /// <summary>Takes everything of this patch away and puts the old ground back. False = the user stopped it.</summary>
    static bool Remove(Patch p)
    {
        if (PatchBackup.Exists(p.name))
        {
            bool painted = PatchBackup.ChangedSince(p);
            if (painted && !EditorUtility.DisplayDialog("World Details", "The ground of " + p.name + " was painted again by another tool after you built here. " +
                    "I will take my walls and plants away, but leave the ground as it is now.", "OK", "Cancel")) return false;
            if (!painted) PatchBackup.Restore(p);
            PatchBackup.Forget(p.name);
        }
        var root = GameObject.Find(RootName);
        var old = root != null ? root.transform.Find(p.name) : null;
        if (old != null) DestroyImmediate(old.gameObject);
        string built = Patch.Folder + "/Built";
        if (AssetDatabase.IsValidFolder(built))
            foreach (string id in AssetDatabase.FindAssets("t:Mesh", new[] { built }))
            {
                string path = AssetDatabase.GUIDToAssetPath(id);
                if (Path.GetFileName(path).Contains("_" + p.name + "_")) AssetDatabase.DeleteAsset(path);
            }
        return true;
    }
}
