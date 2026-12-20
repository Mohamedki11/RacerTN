using UnityEngine;
using UnityEditor;
using System.Linq;
using System.Globalization;

// Menu: RacerTN > Shots
//   Apply Recorded Shots To Selected  (Ctrl+Shift+J)  - shot 1 goes to the top selected object, shot 2 to the next...
//   Clear Recorded Shots                               - start again from shot 1
public static class ShotRecorderTools
{
    [MenuItem("RacerTN/Shots/Apply Recorded Shots To Selected %#j")]
    static void Apply()
    {
        string all = EditorPrefs.GetString(ShotRecorder.Key, "");
        if (string.IsNullOrEmpty(all))
        {
            EditorUtility.DisplayDialog("Shots", "No shots recorded. In Play, press J (free cam) at each view first.", "OK");
            return;
        }
        if (Application.isPlaying)
        {
            EditorUtility.DisplayDialog("Shots", "Stop Play first, then apply (changes made in Play are lost).", "OK");
            return;
        }

        string[] shots = all.Split('|');
        Transform[] targets = Selection.transforms.OrderBy(HierarchyOrder).ToArray();
        if (targets.Length == 0)
        {
            EditorUtility.DisplayDialog("Shots", $"{shots.Length} shots recorded. Select the shot points in the Hierarchy (Ctrl+click), then try again.", "OK");
            return;
        }

        int n = Mathf.Min(shots.Length, targets.Length);
        for (int i = 0; i < n; i++)
        {
            float[] v = shots[i].Split(';').Select(s => float.Parse(s, CultureInfo.InvariantCulture)).ToArray();
            Undo.RecordObject(targets[i], "Apply recorded shot");
            targets[i].SetPositionAndRotation(new Vector3(v[0], v[1], v[2]), Quaternion.Euler(v[3], v[4], v[5]));
            Debug.Log($"[Shots] Shot {i + 1} -> {targets[i].name}");
        }
        UnityEditor.SceneManagement.EditorSceneManager.MarkAllScenesDirty();

        string note = shots.Length != targets.Length
            ? $"\n\nNote: {shots.Length} shots recorded but {targets.Length} objects selected, so {n} were applied."
            : "";
        EditorUtility.DisplayDialog("Shots", $"Applied {n} shots.{note}", "OK");
    }

    [MenuItem("RacerTN/Shots/Clear Recorded Shots")]
    static void Clear()
    {
        EditorPrefs.DeleteKey(ShotRecorder.Key);
        Debug.Log("[Shots] Recorded shots cleared.");
    }

    // Sorts by position in the Hierarchy (top to bottom).
    static string HierarchyOrder(Transform t)
    {
        string path = "";
        for (Transform x = t; x != null; x = x.parent)
            path = x.GetSiblingIndex().ToString("D5") + "/" + path;
        return t.gameObject.scene.buildIndex.ToString("D3") + path;
    }
}
