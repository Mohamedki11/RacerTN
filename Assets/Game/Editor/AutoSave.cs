using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Never lose work to a crash again:
///  - saves the open scenes every time you press Play (before the game starts)
///  - and every 5 minutes while you edit (not during Play)
/// Turn it off/on: RacerTN > Auto Save (ticked = on).
/// </summary>
[InitializeOnLoad]
public static class AutoSave
{
    const string Key = "RacerTN_AutoSave";
    const double EverySeconds = 300;
    static double next;

    static AutoSave()
    {
        EditorApplication.playModeStateChanged += OnPlayMode;
        EditorApplication.update += Tick;
        next = EditorApplication.timeSinceStartup + EverySeconds;
    }

    static bool On => EditorPrefs.GetBool(Key, true);

    [MenuItem("RacerTN/Auto Save")]
    static void Toggle() => EditorPrefs.SetBool(Key, !On);

    [MenuItem("RacerTN/Auto Save", true)]
    static bool ToggleCheck() { Menu.SetChecked("RacerTN/Auto Save", On); return true; }

    static void OnPlayMode(PlayModeStateChange s)
    {
        if (s == PlayModeStateChange.ExitingEditMode && On) Save("before Play");
    }

    static void Tick()
    {
        if (!On || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) return;
        if (EditorApplication.timeSinceStartup < next) return;
        next = EditorApplication.timeSinceStartup + EverySeconds;
        Save("every 5 minutes");
    }

    static void Save(string why)
    {
        bool dirty = false;
        for (int i = 0; i < EditorSceneManager.sceneCount; i++)
            if (EditorSceneManager.GetSceneAt(i).isDirty) dirty = true;
        if (!dirty) return;
        if (EditorSceneManager.SaveOpenScenes())
        {
            AssetDatabase.SaveAssets();
            Debug.Log("Auto Save: scene saved (" + why + ").");
        }
    }
}
