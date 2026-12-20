using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

// RacerTN -> Trees -> Make Trees Move (Wind Shader)
//   Switches every tree material used by the Tree Builder's prefabs (Assets/Game/TreePrefabs) to the
//   RacerTN/TreeWind shader, keeping each material's colour and texture. Leaves get flutter and
//   "sun through leaves", trunks stay stiff. Adds a "Tree Wind" object to the scene if there is none.
//   Materials stuck inside model files (.fbx) are copied to Assets/Game/TreeMaterials first, because
//   Unity doesn't let you change those directly.
// RacerTN -> Trees -> Put Back Normal Tree Shader
//   Undo: back to URP Lit with the same colours and textures.
public static class TreeWindTools
{
    const string WrapFolder = "Assets/Game/TreePrefabs";
    const string MatFolder = "Assets/Game/TreeMaterials";
    const string ShaderName = "RacerTN/TreeWind";

    static readonly string[] TrunkWords = { "bark", "wood", "trunk", "branch", "brown", "stem", "log", "root", "stump" };
    static readonly string[] LeafWords = { "leaf", "leave", "foliage", "frond", "needle", "green", "bush", "canopy",
                                           "grass", "flower", "petal", "crop", "wheat", "corn", "plant", "pine", "palm" };

    [MenuItem("RacerTN/Trees/Make Trees Move (Wind Shader)")]
    static void MakeTreesMove()
    {
        Shader wind = Shader.Find(ShaderName);
        if (wind == null)
        {
            EditorUtility.DisplayDialog("Tree Wind", "Shader " + ShaderName + " not found. Put TreeWind.shader in Assets/Game/Shaders first.", "OK");
            return;
        }

        List<Material> mats = TreeMaterials();
        if (mats.Count == 0)
        {
            EditorUtility.DisplayDialog("Tree Wind", "No tree prefabs found in " + WrapFolder + ". Run the Tree Builder first.", "OK");
            return;
        }

        int changed = 0, copied = 0;
        var importers = new HashSet<ModelImporter>();

        foreach (Material m in mats)
        {
            string path = AssetDatabase.GetAssetPath(m);
            bool inModel = !path.EndsWith(".mat");

            if (inModel)   // copy it out of the model file and tell the model to use the copy
            {
                var importer = AssetImporter.GetAtPath(path) as ModelImporter;
                if (importer == null) { Debug.LogWarning("TreeWind: can't change material " + m.name + " in " + path); continue; }
                EnsureFolder(MatFolder);
                string modelName = Path.GetFileNameWithoutExtension(path);
                string newPath = AssetDatabase.GenerateUniqueAssetPath(MatFolder + "/" + modelName + "_" + Safe(m.name) + ".mat");
                var copy = new Material(m);
                Convert(copy, m, wind);
                AssetDatabase.CreateAsset(copy, newPath);
                importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), m.name), copy);
                importers.Add(importer);
                copied++;
            }
            else
            {
                if (m.shader == wind) continue;
                var before = new Material(m);
                Convert(m, before, wind);
                Object.DestroyImmediate(before);
                EditorUtility.SetDirty(m);
            }
            changed++;
        }

        foreach (var imp in importers) imp.SaveAndReimport();
        AssetDatabase.SaveAssets();

        int unbatched = ClearStaticBatching();
        bool added = EnsureWindObject();

        string msg = changed + " tree materials now use the wind shader";
        if (copied > 0) msg += " (" + copied + " copied out of model files into " + MatFolder + ")";
        msg += ".";
        if (unbatched > 0) msg += "\n\nTurned off Static Batching on " + unbatched + " tree objects (it would freeze the wind).";
        msg += added ? "\n\nAdded a \"Tree Wind\" object to the scene: its sliders control the wind for every tree."
                     : "\n\nUse the \"Tree Wind\" object in the scene to control the wind.";
        msg += "\n\nPress Play, or just look in the Scene view: the trees move in edit mode too (turn on \"Always Refresh\" in the Scene view's effects menu).";
        Debug.Log("TreeWind: " + msg);
        EditorUtility.DisplayDialog("Tree Wind", msg, "OK");
    }

    [MenuItem("RacerTN/Trees/Put Back Normal Tree Shader")]
    static void PutBack()
    {
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        int n = 0;
        foreach (Material m in TreeMaterials())
        {
            if (m.shader == null || m.shader.name != ShaderName) continue;
            Color c = m.GetColor("_BaseColor");
            Texture t = m.GetTexture("_BaseMap");
            Vector2 sc = m.GetTextureScale("_BaseMap"), of = m.GetTextureOffset("_BaseMap");
            float cull = m.GetFloat("_Cull");
            bool clip = m.IsKeywordEnabled("_ALPHATEST_ON");
            float cut = m.GetFloat("_Cutoff");
            m.shader = lit;
            m.SetColor("_BaseColor", c);
            m.SetTexture("_BaseMap", t);
            m.SetTextureScale("_BaseMap", sc); m.SetTextureOffset("_BaseMap", of);
            m.SetFloat("_Smoothness", 0.1f);
            m.SetFloat("_Cull", cull);
            m.SetFloat("_AlphaClip", clip ? 1f : 0f);
            m.SetFloat("_Cutoff", cut);
            if (clip) m.EnableKeyword("_ALPHATEST_ON"); else m.DisableKeyword("_ALPHATEST_ON");
            m.enableInstancing = true;
            EditorUtility.SetDirty(m);
            n++;
        }
        AssetDatabase.SaveAssets();
        EditorUtility.DisplayDialog("Tree Wind", n + " tree materials are back on URP Lit (no wind).", "OK");
    }

    // ---------------------------------------------------------------------------------------

    // Materials of the detailed (near) version of every tree prefab. The far blobs are skipped.
    static List<Material> TreeMaterials()
    {
        var list = new List<Material>();
        var seen = new HashSet<Material>();
        if (!AssetDatabase.IsValidFolder(WrapFolder)) return list;
        foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { WrapFolder }))
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
            if (prefab == null) continue;
            foreach (Renderer r in prefab.GetComponentsInChildren<Renderer>(true))
            {
                if (IsFar(r.transform)) continue;
                foreach (Material m in r.sharedMaterials)
                    if (m != null && seen.Add(m)) list.Add(m);
            }
        }
        return list;
    }

    static bool IsFar(Transform t)
    {
        for (; t != null; t = t.parent) if (t.name == "Far") return true;
        return false;
    }

    // Moves colour/texture/cut-out from 'from' into 'm', switches the shader, sets plant settings by name.
    static void Convert(Material m, Material from, Shader wind)
    {
        Color c = Color.white;
        if (from.HasProperty("_BaseColor")) c = from.GetColor("_BaseColor");
        else if (from.HasProperty("_Color")) c = from.GetColor("_Color");

        Texture tex = null; Vector2 sc = Vector2.one, of = Vector2.zero;
        foreach (string p in new[] { "_BaseMap", "_MainTex" })
            if (from.HasProperty(p) && from.GetTexture(p) != null)
            { tex = from.GetTexture(p); sc = from.GetTextureScale(p); of = from.GetTextureOffset(p); break; }

        bool clip = from.IsKeywordEnabled("_ALPHATEST_ON") || (from.HasProperty("_AlphaClip") && from.GetFloat("_AlphaClip") > 0.5f);
        float cut = from.HasProperty("_Cutoff") ? from.GetFloat("_Cutoff") : 0.5f;
        float cull = from.HasProperty("_Cull") ? from.GetFloat("_Cull") : 2f;

        m.shader = wind;
        m.SetColor("_BaseColor", c);
        m.SetTexture("_BaseMap", tex);
        m.SetTextureScale("_BaseMap", sc); m.SetTextureOffset("_BaseMap", of);
        m.SetFloat("_AlphaClip", clip ? 1f : 0f);
        if (clip) m.EnableKeyword("_ALPHATEST_ON"); else m.DisableKeyword("_ALPHATEST_ON");
        m.SetFloat("_Cutoff", cut);
        m.SetFloat("_Cull", cull < 1f ? 0f : 2f);

        string n = from.name.ToLowerInvariant();
        bool trunk = Has(n, TrunkWords);
        bool leaf = !trunk && Has(n, LeafWords);
        m.SetFloat("_Flutter", trunk ? 0f : leaf ? 1f : 0.5f);
        m.SetFloat("_Translucency", trunk ? 0f : leaf ? 0.35f : 0.15f);
        m.SetFloat("_Smoothness", trunk ? 0.05f : 0.15f);
        m.enableInstancing = true;
    }

    static bool Has(string s, string[] words)
    {
        foreach (string w in words) if (s.Contains(w)) return true;
        return false;
    }

    // Static batching merges meshes, which removes each tree's own base point, so the wind can't work.
    static int ClearStaticBatching()
    {
        int n = 0;
        foreach (LODGroup g in Object.FindObjectsByType<LODGroup>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            var src = PrefabUtility.GetCorrespondingObjectFromSource(g.gameObject);
            if (src == null || !AssetDatabase.GetAssetPath(src).StartsWith(WrapFolder)) continue;
            foreach (Transform t in g.GetComponentsInChildren<Transform>(true))
            {
                var flags = GameObjectUtility.GetStaticEditorFlags(t.gameObject);
                if ((flags & StaticEditorFlags.BatchingStatic) == 0) continue;
                GameObjectUtility.SetStaticEditorFlags(t.gameObject, flags & ~StaticEditorFlags.BatchingStatic);
                n++;
            }
        }
        if (n > 0) UnityEditor.SceneManagement.EditorSceneManager.MarkAllScenesDirty();
        return n;
    }

    static bool EnsureWindObject()
    {
        if (Object.FindFirstObjectByType<TreeWind>(FindObjectsInactive.Include) != null) return false;
        var go = new GameObject("Tree Wind");
        go.AddComponent<TreeWind>();
        Undo.RegisterCreatedObjectUndo(go, "Add Tree Wind");
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(go.scene);
        return true;
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }

    static string Safe(string s)
    {
        foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        return s;
    }
}
