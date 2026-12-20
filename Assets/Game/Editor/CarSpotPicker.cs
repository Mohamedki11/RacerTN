using UnityEditor;
using UnityEngine;

/// <summary>
/// Place mission stops, start points and cutscene points where your car is.
///   1. Press Play, drive (or free-cam + G) to the spot you want, stop the car.
///   2. RacerTN > Car Spot > Save Car Spot   (shortcut: Ctrl+Shift+K)
///   3. Stop Play, select the object (e.g. L5_Pickup).
///   4. RacerTN > Car Spot > Move Selected To Saved Spot   (shortcut: Ctrl+Shift+L)
/// It uses the real world position (also for objects inside a parent) and puts the object on the ground.
/// Undo with Ctrl+Z.
/// </summary>
public static class CarSpotPicker
{
    const string KeyX = "RacerTN_SpotX", KeyY = "RacerTN_SpotY", KeyZ = "RacerTN_SpotZ", KeyYaw = "RacerTN_SpotYaw", KeyHas = "RacerTN_SpotHas";

    [MenuItem("RacerTN/Car Spot/Save Car Spot %#k")]
    static void Save()
    {
        if (!Application.isPlaying)
        {
            EditorUtility.DisplayDialog("Car Spot", "Press Play first, drive to the spot, then save.", "OK");
            return;
        }
        var car = PlayerCar.Find();
        if (car == null) { EditorUtility.DisplayDialog("Car Spot", "Can't find the player car.", "OK"); return; }
        Vector3 p = car.transform.position;
        EditorPrefs.SetFloat(KeyX, p.x);
        EditorPrefs.SetFloat(KeyY, p.y);
        EditorPrefs.SetFloat(KeyZ, p.z);
        EditorPrefs.SetFloat(KeyYaw, car.transform.eulerAngles.y);
        EditorPrefs.SetBool(KeyHas, true);
        Debug.Log($"Car Spot saved: ({p.x:F1}, {p.y:F1}, {p.z:F1}), facing {car.transform.eulerAngles.y:F0}. Stop Play, select the object, then RacerTN > Car Spot > Move Selected To Saved Spot.");
    }

    [MenuItem("RacerTN/Car Spot/Move Selected To Saved Spot %#l")]
    static void Move()
    {
        if (!EditorPrefs.GetBool(KeyHas, false))
        {
            EditorUtility.DisplayDialog("Car Spot", "No spot saved yet. In Play mode, drive there and use Save Car Spot.", "OK");
            return;
        }
        var go = Selection.activeGameObject;
        if (go == null) { EditorUtility.DisplayDialog("Car Spot", "Select the object to move first (e.g. L5_Pickup).", "OK"); return; }

        Vector3 p = new Vector3(EditorPrefs.GetFloat(KeyX), EditorPrefs.GetFloat(KeyY), EditorPrefs.GetFloat(KeyZ));
        // sit on the ground: look down from a bit above the saved spot (ignore cars and triggers)
        var hits = Physics.RaycastAll(p + Vector3.up * 5f, Vector3.down, 30f, ~0, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        foreach (var h in hits)
        {
            if (h.rigidbody != null) continue;               // the car itself, props
            if (h.transform.IsChildOf(go.transform)) continue;
            if (h.distance < best) { best = h.distance; p.y = h.point.y; }
        }
        if (best == float.MaxValue && Terrain.activeTerrain != null)
            p.y = Terrain.activeTerrain.SampleHeight(p) + Terrain.activeTerrain.transform.position.y;

        Undo.RecordObject(go.transform, "Move to car spot");
        go.transform.position = p;                           // world position, also inside a parent
        if (go.GetComponent<MissionStop>() == null)         // start points / shot points also take the car's direction
            go.transform.rotation = Quaternion.Euler(0f, EditorPrefs.GetFloat(KeyYaw), 0f);
        EditorUtility.SetDirty(go);
        SceneView.lastActiveSceneView?.Frame(new Bounds(p, Vector3.one * 30f), false);
        Debug.Log($"{go.name} moved to ({p.x:F1}, {p.y:F1}, {p.z:F1}).");
    }
}
