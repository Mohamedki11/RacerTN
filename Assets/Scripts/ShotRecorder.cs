using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Record cutscene shots while playing. Put it on the Main Camera.
///   F  = free camera (fly to the view you want: it is easier than the Scene view)
///   1  = save this view as a new shot
///   2  = save this view as the END of the last shot (the camera will glide from 1 to 2)
///   3  = remove the last shot
/// Stop Play mode, select a Cutscene, click "Add recorded shots".
/// Works in the editor only (nothing happens in a build).
/// </summary>
public class ShotRecorder : MonoBehaviour
{
    RecordedShots library;
    string toast = "";
    float toastUntil;
    GUIStyle style;

    void Start()
    {
        library = Resources.Load<RecordedShots>("RecordedShots");
        if (library == null) Debug.LogWarning("ShotRecorder: no Assets/Resources/RecordedShots.asset yet. Select any Cutscene once in the editor: it creates it.");
    }

    void Update()
    {
#if UNITY_EDITOR
        var k = Keyboard.current;
        if (k == null || library == null) return;
        Transform cam = transform;

        if (k.digit1Key.wasPressedThisFrame)
        {
            library.poses.Add(new RecordedShots.Pose { position = cam.position, rotation = cam.rotation });
            Dirty();
            Say("Shot " + library.poses.Count + " saved");
        }
        else if (k.digit2Key.wasPressedThisFrame)
        {
            if (library.poses.Count == 0) { Say("Press 1 first (start of a shot)"); return; }
            var p = library.poses[library.poses.Count - 1];
            p.hasGlide = true;
            p.glidePosition = cam.position;
            p.glideRotation = cam.rotation;
            Dirty();
            Say("Shot " + library.poses.Count + ": glide end saved");
        }
        else if (k.digit3Key.wasPressedThisFrame && library.poses.Count > 0)
        {
            library.poses.RemoveAt(library.poses.Count - 1);
            Dirty();
            Say("Last shot removed (" + library.poses.Count + " left)");
        }
#endif
    }

    void Dirty()
    {
#if UNITY_EDITOR
        UnityEditor.EditorUtility.SetDirty(library);
#endif
    }

    void Say(string s) { toast = s; toastUntil = Time.unscaledTime + 2f; }

    void OnGUI()
    {
        if (Time.unscaledTime > toastUntil) return;
        if (style == null) style = new GUIStyle(GUI.skin.label) { fontSize = 26, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
        style.normal.textColor = new Color(0.5f, 0.9f, 1f);
        GUI.Label(new Rect(0, Screen.height * 0.15f, Screen.width, 40), toast, style);
    }
}
