using UnityEngine;
using UnityEngine.InputSystem;

// Records camera spots during Play, so you can place many cutscene shots in one go.
// In Play: fly with the free cam, press J at each view you like (free cam only) ("Shot 1 saved", "Shot 2 saved"...).
// After Play: select the shot points in the Hierarchy and press Ctrl+Shift+J
// (RacerTN > Shots > Apply Recorded Shots To Selected). They get the spots in Hierarchy order.
// Works by itself: nothing to add to the scene. Editor only, it does nothing in a built game.
public class ShotRecorder : MonoBehaviour
{
#if UNITY_EDITOR
    public const string Key = "RacerTN_RecordedShots";

    static int lastSavedFrame = -1;
    string message;
    float messageUntil;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Create()
    {
        var go = new GameObject("ShotRecorder (editor only)");
        go.hideFlags = HideFlags.HideInHierarchy;
        DontDestroyOnLoad(go);
        go.AddComponent<ShotRecorder>();
    }

    void Update()
    {
        var k = Keyboard.current;
        if (k == null || !k.jKey.wasPressedThisFrame) return;
        if (lastSavedFrame == Time.frameCount) return;   // another ShotRecorder already saved this press
        lastSavedFrame = Time.frameCount;
        if (!FreeCamera.Active) { Show("Press F (free cam) first"); return; }

        Camera cam = ScreenCamera();
        if (cam == null) { Show("No camera found"); return; }

        Transform t = cam.transform;
        Vector3 p = t.position;
        Vector3 e = t.rotation.eulerAngles;
        string line = $"{p.x:R};{p.y:R};{p.z:R};{e.x:R};{e.y:R};{e.z:R}";

        string all = UnityEditor.EditorPrefs.GetString(Key, "");
        all = string.IsNullOrEmpty(all) ? line : all + "|" + line;
        UnityEditor.EditorPrefs.SetString(Key, all);

        int count = all.Split('|').Length;
        Show($"Shot {count} saved");
    }

    // The camera drawing to the screen (not the minimap one).
    static Camera ScreenCamera()
    {
        Camera best = null;
        foreach (Camera c in Camera.allCameras)
        {
            if (c.targetTexture != null || !c.isActiveAndEnabled) continue;
            if (best == null || c.depth > best.depth) best = c;
        }
        return best;
    }

    void Show(string text)
    {
        message = text;
        messageUntil = Time.unscaledTime + 1.5f;
        Debug.Log("[Shot Recorder] " + text);
    }

    void OnGUI()
    {
        if (Time.unscaledTime > messageUntil || string.IsNullOrEmpty(message)) return;
        var style = new GUIStyle(GUI.skin.box) { fontSize = 22, alignment = TextAnchor.MiddleCenter };
        GUI.Box(new Rect(Screen.width / 2f - 130, 40, 260, 44), message, style);
    }
#endif
}
