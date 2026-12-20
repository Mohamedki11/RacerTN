using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// RacerTN -> Trees -> Set Up Our Trees   (the Tree Builder also runs this by itself when you press Build trees)
// For every tree folder in Assets/Game/OurTrees:
//   <Id>.mesh.bytes   the tree (made by Claude's tree generator: trunk, limbs, leaf clumps, built-in shading)
//   <Id>_Bark.png, <Id>_Leaves.png, <Id>.tree.json   (lists, collider, wind settings)
// It builds <Id>_Mesh.asset, the two wind materials and <Id>.prefab, ready for the Tree Builder.
// (Older trees with <Id>.obj instead of a .mesh.bytes still work.)
public static class SetUpTrees
{
    const string Root = "Assets/Game/OurTrees";

    [System.Serializable]
    class TreeProfile
    {
        public string id;
        public string[] lists;
        public float sway = 0.3f, swayHeight = 8f, bendStart = 0.5f;
        public float flutter = 0.8f, flutterSpeed = 7f, translucency = 0.35f;
        public float leafSmoothness = 0.15f, barkSmoothness = 0.05f;
        public float[] farColor = { 0.3f, 0.45f, 0.25f };
        public string kind;     // grass only: WheatGold, WheatGreen, WildGrass
    }

    // Grass and wheat (Assets/Game/OurGrass/<Id>/<Id>.grass.json). Returns kind -> prefabs.
    public static Dictionary<string, List<GameObject>> SetUpGrassFolder(string root, out string log)
    {
        var result = new Dictionary<string, List<GameObject>>();
        log = "";
        Shader wind = Shader.Find("RacerTN/TreeWind");
        if (wind == null) { log = "Shader RacerTN/TreeWind not found."; return result; }
        foreach (string guid in AssetDatabase.FindAssets("", new[] { root }))
        {
            string jsonPath = AssetDatabase.GUIDToAssetPath(guid);
            if (!jsonPath.EndsWith(".grass.json")) continue;
            var p = JsonUtility.FromJson<TreeProfile>(File.ReadAllText(jsonPath));
            string dir = Path.GetDirectoryName(jsonPath).Replace('\\', '/');
            log += SetUpOne(p, dir, wind) + "\n";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "/" + p.id + ".prefab");
            if (prefab == null) continue;
            var r = prefab.GetComponent<MeshRenderer>();
            if (r != null && r.shadowCastingMode != ShadowCastingMode.Off)   // grass never casts shadows (too expensive)
            {
                var go = PrefabUtility.LoadPrefabContents(dir + "/" + p.id + ".prefab");
                go.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
                go.GetComponent<MeshRenderer>().receiveShadows = true;
                PrefabUtility.SaveAsPrefabAsset(go, dir + "/" + p.id + ".prefab");
                PrefabUtility.UnloadPrefabContents(go);
                prefab = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "/" + p.id + ".prefab");
            }
            string k = string.IsNullOrEmpty(p.kind) ? p.id : p.kind;
            if (!result.ContainsKey(k)) result[k] = new List<GameObject>();
            result[k].Add(prefab);
        }
        AssetDatabase.SaveAssets();
        return result;
    }

    [MenuItem("RacerTN/Trees/Set Up Our Trees")]
    static void SetUpAll()
    {
        if (!AssetDatabase.IsValidFolder(Root)) { EditorUtility.DisplayDialog("Set Up Trees", "Put the tree folders in " + Root + " first.", "OK"); return; }
        string log = SetUpFolder(Root);
        EditorUtility.DisplayDialog("Set Up Trees", log + "\nNow press Build trees in the Tree Builder: it puts them in their lists by itself.", "OK");
    }

    // Used by the Tree Builder too. Returns a short report.
    public static string SetUpFolder(string root)
    {
        Shader wind = Shader.Find("RacerTN/TreeWind");
        if (wind == null) { Debug.LogError("Set Up Trees: shader RacerTN/TreeWind not found."); return "Shader RacerTN/TreeWind not found."; }
        string log = "";
        foreach (string guid in AssetDatabase.FindAssets("", new[] { root }))
        {
            string jsonPath = AssetDatabase.GUIDToAssetPath(guid);
            if (!jsonPath.EndsWith(".tree.json")) continue;
            var p = JsonUtility.FromJson<TreeProfile>(File.ReadAllText(jsonPath));
            string dir = Path.GetDirectoryName(jsonPath).Replace('\\', '/');
            log += SetUpOne(p, dir, wind) + "\n";
        }
        AssetDatabase.SaveAssets();
        if (log == "") log = "No <Id>.tree.json files found in " + root + ".";
        Debug.Log("Set Up Trees:\n" + log);
        return log;
    }

    // The model the Tree Builder should use for a tree folder (prefab if there is one, else the .obj).
    public static GameObject ModelFor(string dir, string id)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "/" + id + ".prefab");
        if (prefab != null) return prefab;
        return AssetDatabase.LoadAssetAtPath<GameObject>(dir + "/" + id + ".obj");
    }

    static string SetUpOne(TreeProfile p, string dir, Shader wind)
    {
        string meshPath = dir + "/" + p.id + ".mesh.bytes";
        string objPath = dir + "/" + p.id + ".obj";
        string barkPath = dir + "/" + p.id + "_Bark.png";
        string leafPath = dir + "/" + p.id + "_Leaves.png";
        bool ours = File.Exists(meshPath);
        if (!ours && !File.Exists(objPath)) return p.id + ": missing " + meshPath;

        // pictures
        var li = AssetImporter.GetAtPath(leafPath) as TextureImporter;
        if (li != null && (!li.alphaIsTransparency || !li.mipMapsPreserveCoverage || li.wrapMode != TextureWrapMode.Clamp))
        {
            li.alphaIsTransparency = true;
            li.wrapMode = TextureWrapMode.Clamp;
            li.mipmapEnabled = true;
            li.mipMapsPreserveCoverage = true;     // leaves don't get thinner far away
            li.alphaTestReferenceValue = 0.5f;
            li.maxTextureSize = 2048;
            li.SaveAndReimport();
        }
        var bi = AssetImporter.GetAtPath(barkPath) as TextureImporter;
        if (bi != null && bi.wrapMode != TextureWrapMode.Repeat) { bi.wrapMode = TextureWrapMode.Repeat; bi.maxTextureSize = 1024; bi.SaveAndReimport(); }

        // materials (same sway on bark and leaves so the leaves stay attached to the branches)
        bool hasBark = File.Exists(barkPath);              // grass has no bark
        Material bark = hasBark ? GetMat(dir + "/" + p.id + "_Bark.mat", wind) : null;
        Material leaves = GetMat(dir + "/" + p.id + "_Leaves.mat", wind);
        foreach (var m in hasBark ? new[] { bark, leaves } : new[] { leaves })
        {
            m.SetFloat("_Sway", p.sway);
            m.SetFloat("_SwayHeight", p.swayHeight);
            m.SetFloat("_BendStart", p.bendStart);
            m.SetFloat("_FlutterSpeed", p.flutterSpeed);
            m.SetFloat("_VertexAO", ours ? 1f : 0f);
            m.SetColor("_BaseColor", Color.white);
            m.enableInstancing = true;
        }
        if (hasBark)
        {
            bark.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(barkPath));
            bark.SetFloat("_Smoothness", p.barkSmoothness);
            bark.SetFloat("_Flutter", 0f);
            bark.SetFloat("_Translucency", 0f);
            bark.SetFloat("_Cull", 2f);
            bark.SetFloat("_AlphaClip", 0f); bark.DisableKeyword("_ALPHATEST_ON");
            EditorUtility.SetDirty(bark);
        }

        leaves.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(leafPath));
        leaves.SetFloat("_Smoothness", p.leafSmoothness);
        leaves.SetFloat("_Flutter", p.flutter);
        leaves.SetFloat("_Translucency", p.translucency);
        leaves.SetFloat("_Cull", 0f);                       // both sides
        leaves.SetFloat("_AlphaClip", 1f); leaves.EnableKeyword("_ALPHATEST_ON");
        leaves.SetFloat("_Cutoff", 0.5f);
        leaves.SetColor("_FarColor", new Color(p.farColor[0], p.farColor[1], p.farColor[2]));
        EditorUtility.SetDirty(leaves);

        if (ours) return p.id + ": " + BuildPrefab(p.id, dir, meshPath, bark, leaves);

        // older trees: plug the materials into the .obj
        var mi = AssetImporter.GetAtPath(objPath) as ModelImporter;
        if (mi != null)
        {
            mi.globalScale = 1f;
            mi.importNormals = ModelImporterNormals.Import;
            mi.addCollider = false;
            mi.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
            mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), p.id + "_Bark"), bark);
            mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), p.id + "_Leaves"), leaves);
            mi.SaveAndReimport();
        }
        return p.id + ": ready (" + objPath + ")";
    }

    // Reads <Id>.mesh.bytes ("RTM1": positions, normals, uvs, colours = built-in shading, two submeshes)
    static string BuildPrefab(string id, string dir, string meshPath, Material bark, Material leaves)
    {
        string assetPath = dir + "/" + id + "_Mesh.asset";
        var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
        bool isNew = mesh == null;
        if (isNew) mesh = new Mesh();
        string err = ReadMesh(meshPath, mesh);
        if (err != null) return err;
        mesh.name = id;
        if (isNew) AssetDatabase.CreateAsset(mesh, assetPath); else EditorUtility.SetDirty(mesh);

        var go = new GameObject(id);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;

        // Cheap shadow shape (one lumpy blob per leaf clump), used by the Tree Builder's "Cheap" tree shadows
        string shadowPath = dir + "/" + id + ".shadow.bytes";
        if (File.Exists(shadowPath))
        {
            string sAsset = dir + "/" + id + "_ShadowMesh.asset";
            var sm = AssetDatabase.LoadAssetAtPath<Mesh>(sAsset);
            bool sNew = sm == null;
            if (sNew) sm = new Mesh();
            if (ReadMesh(shadowPath, sm) == null)
            {
                sm.name = id + "_Shadow";
                if (sNew) AssetDatabase.CreateAsset(sm, sAsset); else EditorUtility.SetDirty(sm);
                string smatPath = dir + "/" + id + "_Shadow.mat";
                var smat = AssetDatabase.LoadAssetAtPath<Material>(smatPath);
                if (smat == null) { smat = new Material(Shader.Find("Universal Render Pipeline/Lit")); smat.enableInstancing = true; AssetDatabase.CreateAsset(smat, smatPath); }
                var sgo = new GameObject("ShadowProxy");
                sgo.transform.SetParent(go.transform, false);
                sgo.AddComponent<MeshFilter>().sharedMesh = sm;
                var smr = sgo.AddComponent<MeshRenderer>();
                smr.sharedMaterial = smat;
                smr.shadowCastingMode = ShadowCastingMode.ShadowsOnly;   // invisible, only casts the shadow
                smr.receiveShadows = false;
            }
        }
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterials = mesh.subMeshCount >= 2 && bark != null ? new[] { bark, leaves } : new[] { leaves };
        mr.shadowCastingMode = bark != null ? ShadowCastingMode.On : ShadowCastingMode.Off;   // grass: no shadows
        PrefabUtility.SaveAsPrefabAsset(go, dir + "/" + id + ".prefab");
        Object.DestroyImmediate(go);
        return "ready (" + (mesh.triangles.Length / 3) + " triangles)";
    }

    // Reads an "RTM1" mesh file into 'mesh'. Returns null if fine, else an error message.
    static string ReadMesh(string path, Mesh mesh)
    {
        mesh.Clear();
        using (var br = new BinaryReader(File.OpenRead(path)))
        {
            if (new string(br.ReadChars(4)) != "RTM1") return "bad mesh file " + path;
            int nv = br.ReadInt32(), nsub = br.ReadInt32();
            int[] ntri = new int[nsub];
            for (int i = 0; i < nsub; i++) ntri[i] = br.ReadInt32();
            var pos = new Vector3[nv]; var nrm = new Vector3[nv]; var uv = new Vector2[nv]; var col = new Color32[nv];
            for (int i = 0; i < nv; i++) pos[i] = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
            for (int i = 0; i < nv; i++) nrm[i] = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
            for (int i = 0; i < nv; i++) uv[i] = new Vector2(br.ReadSingle(), br.ReadSingle());
            for (int i = 0; i < nv; i++) col[i] = new Color32(br.ReadByte(), br.ReadByte(), br.ReadByte(), br.ReadByte());
            mesh.indexFormat = nv > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.vertices = pos; mesh.normals = nrm; mesh.uv = uv; mesh.colors32 = col;
            mesh.subMeshCount = nsub;
            for (int s = 0; s < nsub; s++)
            {
                var idx = new int[ntri[s] * 3];
                for (int i = 0; i < idx.Length; i++) idx[i] = br.ReadInt32();
                mesh.SetTriangles(idx, s);
            }
        }
        mesh.RecalculateBounds();
        return null;
    }

    static Material GetMat(string path, Shader wind)
    {
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(wind); AssetDatabase.CreateAsset(m, path); }
        else m.shader = wind;
        return m;
    }
}
