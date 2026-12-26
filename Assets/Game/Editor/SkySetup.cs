using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;

/// <summary>
/// RacerTN > Set Up Real Sky. Gives the sky photos the right import settings, puts them into TimeOfDay of the open scene
/// and switches Sky Mode to RealSky. Your old sky photos stay where they are: Sky Mode = BlendedHdri brings them back.
/// </summary>
public static class SkySetup
{
    static readonly string[,] Photos =
    {
        { "Sky_1_Dawn", "skyDawn" }, { "Sky_2_Sunrise", "skySunrise" }, { "Sky_3_Morning", "skyMorning" }, { "Sky_4_Midday", "skyMidday" },
        { "Sky_5_Afternoon", "skyAfternoon" }, { "Sky_6_Sunset", "skySunset" }, { "Sky_Rain", "skyRain" }
    };

    [MenuItem("RacerTN/Set Up Real Sky")]
    static void Run()
    {
        if (EditorApplication.isPlaying) { Say("Stop Play first, then try again."); return; }

        var found = Object.FindObjectsByType<TimeOfDay>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        TimeOfDay tod = found.Length > 0 ? found[0] : null;
        if (tod == null) { Say("There is no TimeOfDay in this scene. Open Map_SidiBouSaid first."); return; }

        var so = new SerializedObject(tod);
        string missing = "";
        try
        {
            for (int i = 0; i < Photos.GetLength(0); i++)
            {
                string name = Photos[i, 0];
                EditorUtility.DisplayProgressBar("Real sky", name, (float)i / Photos.GetLength(0));
                string path = Find(name);
                if (path == null) { missing += "\n" + name; continue; }
                Import(path);
                so.FindProperty(Photos[i, 1]).objectReferenceValue = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            }
        }
        finally { EditorUtility.ClearProgressBar(); }

        if (missing != "") { Say("These photos are not in the project yet:" + missing + "\n\nCopy the Skies folder into Assets/Game and try again. Nothing was changed."); return; }

        so.FindProperty("skyMode").intValue = (int)TimeOfDay.SkyMode.RealSky;
        so.ApplyModifiedProperties();
        EditorSceneManager.MarkSceneDirty(tod.gameObject.scene);
        Selection.activeObject = tod.gameObject;
        Say("Done! The 7 skies are in TimeOfDay.\n\nPress Ctrl + S, then Play and drag Hour.");
    }

    static string Find(string name)
    {
        foreach (string guid in AssetDatabase.FindAssets(name + " t:Texture2D"))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (System.IO.Path.GetFileNameWithoutExtension(path) == name) return path;
        }
        return null;
    }

    static void Import(string path)
    {
        var im = AssetImporter.GetAtPath(path) as TextureImporter;
        if (im == null) return;
        im.textureType = TextureImporterType.Default;
        im.textureShape = TextureImporterShape.Texture2D;
        im.sRGBTexture = false;
        im.alphaSource = TextureImporterAlphaSource.None;
        im.mipmapEnabled = false;                       // the sky is always the same distance away
        im.npotScale = TextureImporterNPOTScale.None;
        im.wrapModeU = TextureWrapMode.Repeat;
        im.wrapModeV = TextureWrapMode.Clamp;
        im.filterMode = FilterMode.Bilinear;
        im.maxTextureSize = 4096;
        im.SetPlatformTextureSettings(new TextureImporterPlatformSettings
        {
            name = "Standalone", overridden = true, maxTextureSize = 4096, format = TextureImporterFormat.BC6H
        });
        im.SaveAndReimport();
    }

    static void Say(string text) => EditorUtility.DisplayDialog("Real sky", text, "OK");
}
