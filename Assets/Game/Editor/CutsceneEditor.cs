using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>Buttons on the Cutscene component so you never have to place camera points by hand.</summary>
[CustomEditor(typeof(Cutscene))]
public class CutsceneEditor : Editor
{
    const string LibraryPath = "Assets/Resources/RecordedShots.asset";

    public override void OnInspectorGUI()
    {
        var cut = (Cutscene)target;
        var lib = GetLibrary();

        EditorGUILayout.HelpBox(
            "Easiest: press Play, F = free camera, fly to a view, 1 = save a shot, 2 = end of the glide, 3 = undo the last one. " +
            "Stop Play, then click 'Add recorded shots'.\n" +
            "Or in the Scene view: look where you want, then 'Add shot from Scene view'.", MessageType.Info);

        // Test it right away (only while the game is running)
        GUI.enabled = Application.isPlaying && !Cutscene.Active;
        if (GUILayout.Button(Application.isPlaying ? "▶ Test this cutscene now" : "▶ Test (press Play first)", GUILayout.Height(30)))
            cut.StartCoroutine(cut.Play());
        GUI.enabled = true;

        GUI.enabled = lib != null && lib.poses.Count > 0;
        if (GUILayout.Button("Add recorded shots (" + (lib != null ? lib.poses.Count : 0) + " waiting)", GUILayout.Height(28)))
            AddRecorded(cut, lib);
        GUI.enabled = true;

        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("Add shot from Scene view")) AddFromSceneView(cut, false);
        GUI.enabled = cut.shots != null && cut.shots.Length > 0;
        if (GUILayout.Button("Set glide end of last shot")) AddFromSceneView(cut, true);
        GUI.enabled = true;
        EditorGUILayout.EndHorizontal();

        if (lib != null && lib.poses.Count > 0 && GUILayout.Button("Clear recorded shots"))
        {
            Undo.RecordObject(lib, "Clear recorded shots");
            lib.poses.Clear();
            EditorUtility.SetDirty(lib);
        }

        // Quick look at each shot
        if (cut.shots != null && cut.shots.Length > 0)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Look through a shot (moves the Scene view)", EditorStyles.boldLabel);
            for (int i = 0; i < cut.shots.Length; i++)
            {
                var s = cut.shots[i];
                if (s == null) continue;
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField("Shot " + (i + 1), GUILayout.Width(60));
                GUI.enabled = s.from != null;
                if (GUILayout.Button("Start")) LookThrough(s.from);
                GUI.enabled = s.to != null;
                if (GUILayout.Button("End")) LookThrough(s.to);
                GUI.enabled = true;
                EditorGUILayout.EndHorizontal();
            }
        }

        EditorGUILayout.Space();
        DrawDefaultInspector();
    }

    static RecordedShots GetLibrary()
    {
        var lib = AssetDatabase.LoadAssetAtPath<RecordedShots>(LibraryPath);
        if (lib == null)
        {
            Directory.CreateDirectory("Assets/Resources");
            lib = CreateInstance<RecordedShots>();
            AssetDatabase.CreateAsset(lib, LibraryPath);
            AssetDatabase.SaveAssets();
        }
        return lib;
    }

    static Transform MakePoint(Cutscene cut, string name, Vector3 pos, Quaternion rot)
    {
        var go = new GameObject(name);
        Undo.RegisterCreatedObjectUndo(go, "Add shot point");
        go.transform.SetParent(cut.transform, true);
        go.transform.SetPositionAndRotation(pos, rot);
        return go.transform;
    }

    static void AddShot(Cutscene cut, Cutscene.Shot shot)
    {
        var list = new List<Cutscene.Shot>(cut.shots ?? new Cutscene.Shot[0]) { shot };
        cut.shots = list.ToArray();
    }

    static void AddRecorded(Cutscene cut, RecordedShots lib)
    {
        Undo.RecordObject(cut, "Add recorded shots");
        foreach (var p in lib.poses)
        {
            int n = (cut.shots != null ? cut.shots.Length : 0) + 1;
            var shot = new Cutscene.Shot { seconds = 3f };
            shot.from = MakePoint(cut, "Shot" + n + "_Start", p.position, p.rotation);
            if (p.hasGlide) shot.to = MakePoint(cut, "Shot" + n + "_End", p.glidePosition, p.glideRotation);
            AddShot(cut, shot);
        }
        Undo.RecordObject(lib, "Clear recorded shots");
        lib.poses.Clear();
        EditorUtility.SetDirty(lib);
        EditorUtility.SetDirty(cut);
    }

    static void AddFromSceneView(Cutscene cut, bool glideEnd)
    {
        var view = SceneView.lastActiveSceneView;
        if (view == null) { Debug.LogWarning("Open a Scene view first."); return; }
        Transform c = view.camera.transform;
        Undo.RecordObject(cut, "Add shot");
        if (glideEnd)
        {
            var last = cut.shots[cut.shots.Length - 1];
            last.to = MakePoint(cut, "Shot" + cut.shots.Length + "_End", c.position, c.rotation);
        }
        else
        {
            int n = (cut.shots != null ? cut.shots.Length : 0) + 1;
            AddShot(cut, new Cutscene.Shot { seconds = 3f, from = MakePoint(cut, "Shot" + n + "_Start", c.position, c.rotation) });
        }
        EditorUtility.SetDirty(cut);
    }

    static void LookThrough(Transform t)
    {
        var view = SceneView.lastActiveSceneView;
        if (view == null || t == null) return;
        view.AlignViewToObject(t);
        view.Repaint();
    }
}
