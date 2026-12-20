using UnityEngine;
using UnityEditor;
using System.IO;
using System.Text.RegularExpressions;

// RacerTN -> Fix Mixamo Materials
// Select a folder (for example Assets/Game/Characters) and run it.
// For every extracted Mixamo material (.mat) inside, it plugs in the right
// Diffuse and Normal textures from the same folder, makes it matte (URP Lit),
// and gives hair / eyelashes see-through edges.
//
// Works with both Mixamo naming styles:
//   Ch31_body / Ch31_hair  ->  Ch31_1001_* (body)  and  Ch31_1002_* (hair)
//   Bodymat / Hairmat ...  ->  Remy_Body_* , Remy_Hair_* ...
public static class MixamoMaterialFixer
{
    [MenuItem("RacerTN/Fix Mixamo Materials (selected folder)")]
    [MenuItem("Assets/RacerTN/Fix Mixamo Materials")]
    static void Run()
    {
        string folder = GetSelectedFolder();
        if (folder == null)
        {
            EditorUtility.DisplayDialog("Fix Mixamo Materials",
                "Select a folder in the Project window first (for example Assets/Game/Characters).", "OK");
            return;
        }

        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        if (lit == null) { Debug.LogError("[Mixamo Fixer] URP Lit shader not found."); return; }

        int done = 0, skipped = 0;
        foreach (string g in AssetDatabase.FindAssets("t:Material", new[] { folder }))
        {
            string matPath = AssetDatabase.GUIDToAssetPath(g);
            if (!matPath.EndsWith(".mat")) continue;              // only extracted materials
            Material m = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (m == null) continue;
            if (FixOne(m, matPath, lit)) done++; else skipped++;
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log($"[Mixamo Fixer] Fixed {done} materials in {folder}" + (skipped > 0 ? $" ({skipped} skipped, see warnings)." : "."));
    }

    static bool FixOne(Material m, string matPath, Shader lit)
    {
        string dir = Dir(matPath);
        string name = m.name;
        bool isHair = name.ToLowerInvariant().Contains("hair") || name.ToLowerInvariant().Contains("lash");

        // The word that links this material to its texture files.
        string token;
        Match ch = Regex.Match(name, @"^(Ch\d+)_", RegexOptions.IgnoreCase);
        if (ch.Success)
            token = ch.Groups[1].Value + (isHair ? "_1002_" : "_1001_");
        else
        {
            string part = Regex.Replace(name, "_?mat$", "", RegexOptions.IgnoreCase);   // "Bodymat" -> "Body"
            if (part.ToLowerInvariant().Contains("lash")) part = "Hair";              // eyelashes use the hair pictures
            token = "_" + part + "_";
        }

        Texture2D diffuse = FindTex(dir, token, "diffuse");
        if (diffuse == null)
        {
            Debug.LogWarning($"[Mixamo Fixer] No Diffuse texture found for '{name}' in {dir} (looked for *{token}Diffuse). Extract Textures into this folder first.");
            return false;
        }
        Texture2D normal = FindTex(dir, token, "normal");
        Texture2D opacity = isHair ? FindTex(dir, token, "opacity") : null;

        // Normal maps must be marked as normal maps.
        if (normal != null)
        {
            string np = AssetDatabase.GetAssetPath(normal);
            if (AssetImporter.GetAtPath(np) is TextureImporter ti && ti.textureType != TextureImporterType.NormalMap)
            {
                ti.textureType = TextureImporterType.NormalMap;
                ti.SaveAndReimport();
            }
            normal = AssetDatabase.LoadAssetAtPath<Texture2D>(np);
        }

        // Hair: the see-through part must be in the alpha of the colour picture.
        Texture2D baseTex = diffuse;
        bool clip = false;
        if (isHair)
        {
            if (opacity != null)
            {
                Texture2D combined = MakeAlphaTexture(diffuse, opacity);
                if (combined != null) { baseTex = combined; clip = true; }
            }
            else if (AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(diffuse)) is TextureImporter di
                     && di.DoesSourceTextureHaveAlpha())
            {
                if (!di.alphaIsTransparency) { di.alphaIsTransparency = true; di.SaveAndReimport(); }
                clip = true;
            }
        }

        // Plain matte URP material.
        m.shader = lit;
        m.SetTexture("_BaseMap", baseTex);
        m.SetTexture("_MainTex", baseTex);
        m.SetColor("_BaseColor", Color.white);
        m.SetColor("_Color", Color.white);

        m.SetFloat("_WorkflowMode", 1f);
        m.SetTexture("_MetallicGlossMap", null);
        m.SetTexture("_SpecGlossMap", null);
        m.DisableKeyword("_METALLICSPECGLOSSMAP");
        m.DisableKeyword("_SPECULAR_SETUP");
        m.SetFloat("_Metallic", 0f);
        m.SetFloat("_Smoothness", isHair ? 0.25f : 0.15f);
        m.SetFloat("_SmoothnessTextureChannel", 0f);
        m.DisableKeyword("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A");

        if (normal != null)
        {
            m.SetTexture("_BumpMap", normal);
            m.SetFloat("_BumpScale", 1f);
            m.EnableKeyword("_NORMALMAP");
        }
        else
        {
            m.SetTexture("_BumpMap", null);
            m.DisableKeyword("_NORMALMAP");
        }

        m.DisableKeyword("_EMISSION");
        m.SetColor("_EmissionColor", Color.black);

        // Opaque, with cut-out edges for hair.
        m.SetFloat("_Surface", 0f);
        m.SetFloat("_Blend", 0f);
        m.SetFloat("_SrcBlend", 1f);
        m.SetFloat("_DstBlend", 0f);
        m.SetFloat("_ZWrite", 1f);
        m.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.SetFloat("_AlphaClip", clip ? 1f : 0f);
        m.SetFloat("_Cutoff", 0.5f);
        if (clip) m.EnableKeyword("_ALPHATEST_ON"); else m.DisableKeyword("_ALPHATEST_ON");
        m.SetFloat("_Cull", clip ? 0f : 2f);                      // hair: both sides
        m.SetOverrideTag("RenderType", clip ? "TransparentCutout" : "Opaque");
        m.renderQueue = clip ? (int)UnityEngine.Rendering.RenderQueue.AlphaTest : -1;

        EditorUtility.SetDirty(m);
        Debug.Log($"[Mixamo Fixer] {name}: base = {baseTex.name}, normal = {(normal ? normal.name : "none")}{(clip ? ", see-through edges" : "")}");
        return true;
    }

    // Finds "<anything><token><anything>diffuse" in the same folder (ignores copies like "... 1").
    static Texture2D FindTex(string dir, string token, string suffix)
    {
        string tok = token.ToLowerInvariant();
        foreach (string g in AssetDatabase.FindAssets("t:Texture2D", new[] { dir }))
        {
            string p = AssetDatabase.GUIDToAssetPath(g);
            if (Dir(p) != dir) continue;                                   // same folder only
            string n = Path.GetFileNameWithoutExtension(p).ToLowerInvariant();
            if (n.Contains(tok) && n.EndsWith(suffix))
                return AssetDatabase.LoadAssetAtPath<Texture2D>(p);
        }
        return null;
    }

    // Diffuse colour + Opacity (as alpha) -> new "<Diffuse>_Alpha.png" next to it.
    static Texture2D MakeAlphaTexture(Texture2D diffuse, Texture2D opacity)
    {
        string dp = AssetDatabase.GetAssetPath(diffuse);
        string op = AssetDatabase.GetAssetPath(opacity);
        string outPath = Dir(dp) + "/" + Path.GetFileNameWithoutExtension(dp) + "_Alpha.png";

        Texture2D d = LoadRaw(dp), o = LoadRaw(op);
        if (d == null || o == null)
        {
            Debug.LogWarning($"[Mixamo Fixer] Couldn't read {dp} or {op} (only PNG/JPG work). Hair stays solid.");
            if (d) Object.DestroyImmediate(d);
            if (o) Object.DestroyImmediate(o);
            return null;
        }

        Color[] px = d.GetPixels();
        int w = d.width, h = d.height;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                px[y * w + x].a = o.GetPixelBilinear((x + 0.5f) / w, (y + 0.5f) / h).grayscale;

        var outTex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        outTex.SetPixels(px);
        outTex.Apply();
        File.WriteAllBytes(outPath, outTex.EncodeToPNG());
        Object.DestroyImmediate(d);
        Object.DestroyImmediate(o);
        Object.DestroyImmediate(outTex);

        AssetDatabase.ImportAsset(outPath);
        if (AssetImporter.GetAtPath(outPath) is TextureImporter ti)
        {
            ti.alphaIsTransparency = true;
            ti.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(outPath);
    }

    static Texture2D LoadRaw(string assetPath)
    {
        string full = Path.Combine(Directory.GetCurrentDirectory(), assetPath);
        if (!File.Exists(full)) return null;
        var t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        if (!t.LoadImage(File.ReadAllBytes(full))) { Object.DestroyImmediate(t); return null; }
        return t;
    }

    static string GetSelectedFolder()
    {
        foreach (Object o in Selection.GetFiltered<Object>(SelectionMode.Assets))
        {
            string p = AssetDatabase.GetAssetPath(o);
            if (string.IsNullOrEmpty(p)) continue;
            return AssetDatabase.IsValidFolder(p) ? p : Dir(p);
        }
        return null;
    }

    static string Dir(string path) => Path.GetDirectoryName(path).Replace('\\', '/');
}
