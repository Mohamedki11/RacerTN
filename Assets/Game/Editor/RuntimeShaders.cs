using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// A build only keeps shaders it can see being used. Some of our scripts look shaders up by name while the game
/// runs (Shader.Find), so those shaders would be missing in a build: the sky then falls back to the old static
/// skybox, and lines / marks / lamp boxes can turn pink or invisible.
/// This adds them to Project Settings > Graphics > Always Included Shaders.
/// It runs by itself before every build, and you can also run it from the menu: RacerTN > Add Runtime Shaders to Build.
/// </summary>
public class RuntimeShaders : IPreprocessBuildWithReport
{
    static readonly string[] ShaderNames =
    {
        "RacerTN/SkyBlend",                 // TimeOfDay: blended HDRI sky with clouds
        "Skybox/Procedural",                // TimeOfDay: procedural sky
        "Sprites/Default",                  // route line, mission beam, skid marks, light pools
        "Universal Render Pipeline/Unlit",  // car lamp boxes, fallback for the above
    };

    public int callbackOrder => 0;

    public void OnPreprocessBuild(BuildReport report) { AddAll(false); }

    [MenuItem("RacerTN/Add Runtime Shaders to Build")]
    static void AddFromMenu() { AddAll(true); }

    static void AddAll(bool verbose)
    {
        Object[] assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset");
        if (assets == null || assets.Length == 0)
        {
            Debug.LogWarning("RuntimeShaders: could not open the Graphics settings. Add the shaders by hand: Project Settings > Graphics > Always Included Shaders.");
            return;
        }

        var so = new SerializedObject(assets[0]);
        SerializedProperty list = so.FindProperty("m_AlwaysIncludedShaders");
        if (list == null)
        {
            Debug.LogWarning("RuntimeShaders: 'Always Included Shaders' was not found in the Graphics settings. Add the shaders by hand.");
            return;
        }

        var present = new HashSet<Object>();
        for (int i = 0; i < list.arraySize; i++) present.Add(list.GetArrayElementAtIndex(i).objectReferenceValue);

        var added = new List<string>();
        var already = new List<string>();
        var missing = new List<string>();
        foreach (string name in ShaderNames)
        {
            Shader sh = Shader.Find(name);
            if (sh == null) { missing.Add(name); continue; }
            if (present.Contains(sh)) { already.Add(name); continue; }
            list.arraySize++;
            list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = sh;
            added.Add(name);
        }

        if (added.Count > 0)
        {
            so.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();
        }

        if (missing.Count > 0)
            Debug.LogWarning("RuntimeShaders: these shaders were not found in the project: " + string.Join(", ", missing.ToArray()));
        if (verbose || added.Count > 0)
            Debug.Log("RuntimeShaders: added " + added.Count + " (" + string.Join(", ", added.ToArray()) + "), already included " + already.Count + ".");
    }
}
