using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// RacerTN > Garage Builder
/// Builds Kouki's garage next to the stop "L8_Garage" in two versions (closed / smashed, see KoukiGarage), and an empty
/// cutscene "Cut_Garage" with the line M3_44, ready for recorded shots.
/// </summary>
public class GarageBuilder : EditorWindow
{
    MissionStop stop;
    GameObject kouki;
    string report = "";

    [MenuItem("RacerTN/Garage Builder")]
    static void Open()
    {
        var w = GetWindow<GarageBuilder>("Garage Builder");
        w.minSize = new Vector2(380, 340);
        foreach (var s in FindObjectsByType<MissionStop>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (w.stop == null && s.name.Trim().ToLower().StartsWith("l8_garage")) w.stop = s;
    }

    static KoukiGarage Existing()
    {
        var all = FindObjectsByType<KoukiGarage>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        return all.Length > 0 ? all[0] : null;
    }

    void OnGUI()
    {
        stop = (MissionStop)EditorGUILayout.ObjectField("Stop (L8_Garage)", stop, typeof(MissionStop), true);
        GUI.enabled = !Application.isPlaying && stop != null;
        if (GUILayout.Button("1. Build the garage and its cutscene", GUILayout.Height(32))) Build();
        EditorGUILayout.Space();
        kouki = (GameObject)EditorGUILayout.ObjectField("Kouki (character)", kouki, typeof(GameObject), true);
        GUI.enabled = !Application.isPlaying && kouki != null;
        if (GUILayout.Button("2. Put a copy of Kouki in front", GUILayout.Height(28))) PutKouki();
        EditorGUILayout.Space();
        GUI.enabled = !Application.isPlaying;
        if (GUILayout.Button("Look at the other version (closed / smashed)")) Swap();
        GUI.enabled = true;
        if (report.Length > 0) EditorGUILayout.HelpBox(report, MessageType.None);
    }

    void Build()
    {
        string folder = Folder();
        if (folder == null) { report = "I can't find the Textures folder. Copy the whole Garage folder into Assets."; return; }
        var old = Existing();
        if (old != null)
        {
            if (!EditorUtility.DisplayDialog("Garage Builder", "The garage is already there. Build it again? It keeps its place, but Kouki must be put in again.", "Build again", "Cancel")) return;
        }

        var mats = MakeMaterials(folder);
        var root = new GameObject("Kouki_Garage");
        Undo.RegisterCreatedObjectUndo(root, "Build garage");
        if (old != null)
        {
            root.transform.SetPositionAndRotation(old.transform.position, old.transform.rotation);
            Undo.DestroyObjectImmediate(old.gameObject);
        }
        else
        {
            Vector3 p = stop.transform.position + stop.transform.right * 10f;
            RaycastHit hit;
            if (Physics.Raycast(p + Vector3.up * 200f, Vector3.down, out hit, 500f)) p = hit.point;
            root.transform.position = p;
            Vector3 away = p - stop.transform.position; away.y = 0f;
            root.transform.rotation = Quaternion.LookRotation(away, Vector3.up);        // the open side looks at the road
        }

        var g = root.AddComponent<KoukiGarage>();
        var shell = Child(root.transform, "Building", Vector3.zero);
        Fill(shell, ShellParts, mats, folder, true);
        var closed = Child(root.transform, "Closed", Vector3.zero);
        Fill(closed, ClosedParts, mats, folder, false);
        var smashed = Child(root.transform, "Smashed", Vector3.zero);
        Fill(smashed, SmashedParts, mats, folder, false);

        var door = closed.gameObject.AddComponent<BoxCollider>();                       // you can't drive through the closed shutter
        door.center = new Vector3(0f, 1.4f, 0f);
        door.size = new Vector3(4.2f, 2.8f, 0.2f);

        g.lamp = Lamp(smashed, "Lamp_Tube", new Vector3(-0.3f, 2.35f, 1.9f), 8f, 2.6f, new Color(0.87f, 0.91f, 1f));
        Lamp(smashed, "Lamp_Coffee", new Vector3(1.05f, 1.6f, 3.1f), 2.4f, 0.8f, new Color(1f, 0.79f, 0.54f));
        var spot = Child(root.transform, "Spot_Kouki", new Vector3(-1.45f, 0f, -1.35f));
        spot.localRotation = Quaternion.Euler(0f, 155f, 0f);
        g.closed = closed.gameObject;
        g.smashed = smashed.gameObject;
        g.kouki = spot.gameObject;
        g.stop = stop;
        closed.gameObject.SetActive(false);                                             // the editor shows the smashed one

        report = "The garage is next to " + stop.name + ". Move and turn 'Kouki_Garage' where it fits, open side to the road.";
        MakeCutscene();
        Selection.activeGameObject = root;
        EditorSceneManager.MarkSceneDirty(root.scene);
    }

    void MakeCutscene()
    {
        if (stop.cutscene != null) { report += "\n" + stop.name + " already has a cutscene, I kept it."; return; }
        var go = new GameObject("Cut_Garage");
        Undo.RegisterCreatedObjectUndo(go, "Garage cutscene");
        go.transform.position = stop.transform.position;
        var cut = go.AddComponent<Cutscene>();
        var line = new MissionLine { speaker = "Kouki", text = "...Keep driving, Skander. Don't stop here." };
        foreach (var guid in AssetDatabase.FindAssets("M3_44 t:AudioClip"))
        {
            string p = AssetDatabase.GUIDToAssetPath(guid);
            if (Path.GetFileNameWithoutExtension(p).ToUpper() == "M3_44") line.voice = AssetDatabase.LoadAssetAtPath<AudioClip>(p);
        }
        cut.lines = new[] { line };
        cut.linesStartShot = 2;                                                         // first the wreck in silence, then Kouki talks
        cut.linesDelay = 0.6f;
        Undo.RecordObject(stop, "Connect the garage cutscene");
        stop.cutscene = cut;
        stop.onArrive = new MissionLine[0];                                             // the line is in the cutscene now (or it would play twice)
        EditorUtility.SetDirty(stop);
        report += "\nCut_Garage is made and connected, with the line M3_44" + (line.voice == null ? " (!! voice file not found)" : "") + ". It needs your shots.";
    }

    void PutKouki()
    {
        var g = Existing();
        if (g == null || g.kouki == null) { report = "Build the garage first."; return; }
        var spot = g.kouki.transform;
        for (int i = spot.childCount - 1; i >= 0; i--) Undo.DestroyObjectImmediate(spot.GetChild(i).gameObject);
        var c = Instantiate(kouki, spot);
        c.name = kouki.name;
        c.transform.localPosition = Vector3.zero;
        c.transform.localRotation = Quaternion.identity;
        c.transform.localScale = kouki.transform.lossyScale;
        c.SetActive(true);
        var a = c.GetComponentInChildren<Animator>();
        if (a != null) a.applyRootMotion = false;
        Undo.RegisterCreatedObjectUndo(c, "Put Kouki");
        report = "Kouki is in front of the garage. Move 'Spot_Kouki' to place him.";
        EditorSceneManager.MarkSceneDirty(c.scene);
    }

    void Swap()
    {
        var g = Existing();
        if (g == null || g.closed == null || g.smashed == null) { report = "Build the garage first."; return; }
        bool showClosed = !g.closed.activeSelf;
        g.closed.SetActive(showClosed);
        g.smashed.SetActive(!showClosed);
        report = showClosed ? "Missions 1 and 2: closed." : "From Mission 3 on: smashed.";
    }

    // ------------------------------------------------------------------------------------------ helpers

    // Builds all the parts, then joins the ones with the same material into one mesh (18 objects to draw instead of 300)
    static void Fill(Transform parent, string data, Dictionary<string, Material> mats, string folder, bool solid)
    {
        var groups = new Dictionary<string, List<CombineInstance>>();
        foreach (var l in Rows(data))
        {
            var p = GameObject.CreatePrimitive(l[0] == "B" ? PrimitiveType.Cube : l[0] == "C" ? PrimitiveType.Cylinder : PrimitiveType.Quad);
            Vector3 pos = V(l[3]), size = V(l[5]);
            var m = Matrix4x4.TRS(pos, Quaternion.Euler(V(l[4])), size);
            if (!groups.ContainsKey(l[2])) groups[l[2]] = new List<CombineInstance>();
            groups[l[2]].Add(new CombineInstance { mesh = p.GetComponent<MeshFilter>().sharedMesh, transform = m });
            DestroyImmediate(p);
            if (solid && l[1] == "Wall")
            {
                var c = parent.gameObject.AddComponent<BoxCollider>();
                c.center = pos;
                c.size = size;
            }
        }
        foreach (var k in groups)
        {
            var mesh = new Mesh { name = parent.name + "_" + k.Key };
            mesh.CombineMeshes(k.Value.ToArray(), true, true);
            mesh.RecalculateBounds();
            string path = folder + "/Materials/Garage_" + mesh.name + ".asset";
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(mesh, path);
            var go = Child(parent, k.Key, Vector3.zero).gameObject;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mats[k.Key];
            if (k.Key == "Oil" || k.Key == "Glass" || k.Key == "Tube" || k.Key == "GreenGlow") r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
    }

    static Light Lamp(Transform parent, string name, Vector3 pos, float range, float intensity, Color c)
    {
        var li = Child(parent, name, pos).gameObject.AddComponent<Light>();
        li.type = LightType.Point;
        li.range = range;
        li.intensity = intensity;
        li.color = c;
        li.shadows = LightShadows.None;
        return li;
    }

    static Transform Child(Transform parent, string name, Vector3 pos)
    {
        var t = new GameObject(name).transform;
        t.SetParent(parent, false);
        t.localPosition = pos;
        return t;
    }

    // the Garage folder = the folder that holds Editor/GarageBuilder.cs
    static string Folder()
    {
        foreach (var guid in AssetDatabase.FindAssets("GarageBuilder t:MonoScript"))
        {
            string f = Path.GetDirectoryName(Path.GetDirectoryName(AssetDatabase.GUIDToAssetPath(guid))).Replace('\\', '/');
            if (AssetDatabase.IsValidFolder(f + "/Textures")) return f;
        }
        return null;
    }

    static Dictionary<string, Material> MakeMaterials(string folder)
    {
        if (!AssetDatabase.IsValidFolder(folder + "/Materials")) AssetDatabase.CreateFolder(folder, "Materials");
        var res = new Dictionary<string, Material>();
        foreach (var l in Rows(Mats))
        {
            string path = folder + "/Materials/Garage_" + l[0] + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(m, path); }
            Color c = Hex(l[1]);
            m.SetFloat("_Smoothness", F(l[2]));
            m.SetFloat("_Metallic", F(l[3]));
            if (l[4].Length > 0) m.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(folder + "/Textures/" + l[4] + ".png"));
            if (F(l[5]) > 0f)
            {
                m.EnableKeyword("_EMISSION");
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                m.SetColor("_EmissionColor", c * F(l[5]));
            }
            if (l[0] == "Oil")                                                          // a see-through stain
            {
                m.SetFloat("_Surface", 1f);
                m.SetFloat("_ZWrite", 0f);
                m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                m.SetOverrideTag("RenderType", "Transparent");
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.renderQueue = 3000;
            }
            m.SetColor("_BaseColor", c);
            EditorUtility.SetDirty(m);
            res[l[0]] = m;
        }
        AssetDatabase.SaveAssets();
        return res;
    }

    static IEnumerable<string[]> Rows(string data)
    {
        foreach (var line in data.Split('\n'))
            if (line.Trim().Length > 0) yield return line.Trim().Split('|');
    }

    static float F(string s) { return float.Parse(s, CultureInfo.InvariantCulture); }
    static Vector3 V(string s) { var p = s.Split(','); return new Vector3(F(p[0]), F(p[1]), F(p[2])); }
    static Color Hex(string s) { Color c; ColorUtility.TryParseHtmlString("#" + s, out c); return c; }

    // shape | name | material | position | rotation | size
    const string ShellParts = @"
B|Wall|Plaster|-2.7,1.65,2|0,0,0|0.2,3.3,4
B|Wall|Plaster|2.7,1.65,2|0,0,0|0.2,3.3,4
B|Wall|Plaster|0,1.65,4.1|0,0,0|5.6,3.3,0.2
B|Wall|Plaster|0,3.42,2|0,0,0|5.9,0.24,4.5
B|Wall|Plaster|-2.4,1.65,0|0,0,0|0.6,3.3,0.25
B|Wall|Plaster|2.4,1.65,0|0,0,0|0.6,3.3,0.25
B|Wall|Plaster|0,3.05,0|0,0,0|5.2,0.5,0.25
B|Band|Blue|-2.4,0.45,-0.135|0,0,0|0.62,0.9,0.02
B|Band|Blue|2.4,0.45,-0.135|0,0,0|0.62,0.9,0.02
B|Foundation|Concrete|0,-0.5,2|0,0,0|5.6,1,4.4
B|Floor|Concrete|0,0.02,1.7|0,0,0|5.4,0.04,4.9
C|Roll|Shutter|0,2.72,0.1|0,0,90|0.34,2.1,0.34
B|Rail|Metal|-2.08,1.4,-0.02|0,0,0|0.06,2.75,0.12
B|Rail|Metal|2.08,1.4,-0.02|0,0,0|0.06,2.75,0.12";

    const string ClosedParts = @"
B|Slat|ShutterDark|0,2.52,-0|6,0,0|4.15,0.105,0.03
B|Slat|Shutter|0,2.41,-0|6,0,0|4.15,0.105,0.03
B|Slat|ShutterDark|0,2.3,-0|6,0,0|4.15,0.105,0.03
B|Slat|Shutter|0,2.19,-0|6,0,0|4.15,0.105,0.03
B|Slat|ShutterDark|0,2.08,-0|6,0,0|4.15,0.105,0.03
B|Slat|Shutter|0,1.97,-0|6,0,0|4.15,0.105,0.03
B|Slat|ShutterDark|0,1.86,-0|6,0,0|4.15,0.105,0.03
B|Slat|Shutter|0,1.75,-0|6,0,0|4.15,0.105,0.03
B|Slat|ShutterDark|0,1.64,-0|6,0,0|4.15,0.105,0.03
B|Slat|Shutter|0,1.53,-0|6,0,0|4.15,0.105,0.03
B|Slat|ShutterDark|0,1.42,-0|6,0,0|4.15,0.105,0.03
B|Slat|Shutter|0,1.31,-0|6,0,0|4.15,0.105,0.03
B|Slat|ShutterDark|0,1.2,-0|6,0,0|4.15,0.105,0.03
B|Slat|Shutter|0,1.09,-0|6,0,0|4.15,0.105,0.03
B|Slat|ShutterDark|0,0.98,-0|6,0,0|4.15,0.105,0.03
B|Slat|Shutter|0,0.87,-0|6,0,0|4.15,0.105,0.03
B|Slat|ShutterDark|0,0.76,-0|6,0,0|4.15,0.105,0.03
B|Slat|Shutter|0,0.65,-0|6,0,0|4.15,0.105,0.03
B|Slat|ShutterDark|0,0.54,-0|6,0,0|4.15,0.105,0.03
B|Slat|Shutter|0,0.43,-0|6,0,0|4.15,0.105,0.03
B|Slat|ShutterDark|0,0.32,-0|6,0,0|4.15,0.105,0.03
B|Slat|Shutter|0,0.21,-0|6,0,0|4.15,0.105,0.03
B|Slat|ShutterDark|0,0.1,-0|6,0,0|4.15,0.105,0.03
B|Slat|Shutter|0,-0.01,-0|6,0,0|4.15,0.105,0.03
Q|Sign|SignClean|0,3.05,-0.36|0,0,0|2.9,0.72,1
B|SignBack|Dark|0,3.05,-0.34|0,0,0|2.94,0.76,0.03
B|Handle|Metal|0,0.35,-0.03|0,0,0|0.3,0.04,0.04";

    const string SmashedParts = @"
Q|Oil|Oil|0.6,0.048,0.4|90,0,0|1.7,1.3,1
Q|Oil|Oil|-1.2,0.046,2.2|90,40,0|1.2,1.1,1
B|Slat|ShutterDark|0,2.52,0.02|0,0,-0|4.15,0.105,0.03
B|Slat|Shutter|0,2.4008,0.02|5,0,-0.726|4.15,0.105,0.03
B|Slat|ShutterDark|0,2.2732,0.02|0,0,-1.584|4.15,0.105,0.03
B|Slat|Shutter|0,2.1372,0.02|5,0,-2.574|4.15,0.105,0.03
B|Slat|ShutterDark|0,1.9928,-0.028|0,0,-3.696|4.15,0.105,0.03
B|Slat|Shutter|-0.165,1.84,-0.1|25,0,-4.95|3.82,0.105,0.03
B|Slat|ShutterDark|-0.33,1.6788,-0.196|24,0,-6.336|3.49,0.105,0.03
B|Slat|Shutter|-0.495,1.5092,-0.316|33,0,-7.854|3.16,0.105,0.03
B|Slat|ShutterDark|-0.66,1.3312,-0.46|32,0,-9.504|2.83,0.105,0.03
B|SlatFallen|Shutter|-1,0.106,-0.7|8,14,2|2.6,0.03,0.11
B|SlatFallen|Shutter|0.9,0.07,-0.95|8,-28,0|1.9,0.03,0.11
B|SlatFallen|Shutter|1.5,0.196,-0.35|8,8,-7|2.2,0.03,0.11
B|SlatFallen|Shutter|-0.3,0.088,-1.35|8,71,1|1.3,0.03,0.11
Q|Sign|Sign|0.12,2.98,-0.36|0,0,-9|2.9,0.72,1
B|SignBack|Dark|0.12,2.98,-0.34|0,0,-9|2.94,0.76,0.03
B|ToolBoard|Wood|-0.9,1.85,3.96|0,0,0|2,1,0.04
B|Tool|Metal|-1.6,2,3.92|0,0,0|0.05,0.4,0.02
B|ToolHead|Metal|-1.6,2,3.915|0,0,0|0.1,0.06,0.02
B|Tool|Metal|-1.3,1.95,3.92|0,0,38|0.05,0.32,0.02
B|ToolHead|Metal|-1.3,1.95,3.915|0,0,38|0.1,0.06,0.02
B|Tool|Metal|-0.35,1.7,3.92|0,0,-70|0.05,0.42,0.02
B|ToolHead|Metal|-0.35,1.7,3.915|0,0,-70|0.1,0.06,0.02
B|ToolGhost|White|-1,1.95,3.937|0,0,0|0.035,0.34,0.004
B|ToolGhost|White|-0.7,1.95,3.937|0,0,0|0.035,0.34,0.004
B|ToolGhost|White|-0.1,1.95,3.937|0,0,0|0.035,0.34,0.004
B|ShelfPost|Red|0.8306,0.1344,2.3357|-78,24,0|0.04,1.9,0.04
B|ShelfPost|Red|0.8645,0.5256,2.4117|-78,24,0|0.04,1.9,0.04
B|ShelfPost|Red|1.8355,0.1344,1.8883|-78,24,0|0.04,1.9,0.04
B|ShelfPost|Red|1.8694,0.5256,1.9643|-78,24,0|0.04,1.9,0.04
B|ShelfBoard|Metal|1.6683,0.1637,2.8649|-78,24,0|1.12,0.03,0.42
B|ShelfBoard|Metal|1.4296,0.2884,2.3287|-78,24,0|1.12,0.03,0.42
B|ShelfBoard|Metal|1.1909,0.4132,1.7926|-78,24,0|1.12,0.03,0.42
B|ShelfBoard|Metal|0.98,0.5234,1.319|-78,24,0|1.12,0.03,0.42
B|ShelfPost|Red|2,0.98,3.65|0,90,0|0.04,1.9,0.04
B|ShelfPost|Red|2.4,0.98,3.65|0,90,0|0.04,1.9,0.04
B|ShelfPost|Red|2,0.98,2.55|0,90,0|0.04,1.9,0.04
B|ShelfPost|Red|2.4,0.98,2.55|0,90,0|0.04,1.9,0.04
B|ShelfBoard|Metal|2.2,0.18,3.1|0,90,0|1.12,0.03,0.42
B|ShelfBoard|Metal|2.2,0.78,3.1|0,90,0|1.12,0.03,0.42
B|ShelfBoard|Metal|2.2,1.38,3.1|0,90,0|1.12,0.03,0.42
B|ShelfBoard|Metal|2.2,1.91,3.1|0,90,0|1.12,0.03,0.42
B|ShelfBox|Blue|2.2,0.35,2.8|0,33.6,0|0.28,0.26,0.3
B|ShelfBox|Dark|2.2,0.35,3.3|0,39.6,0|0.28,0.26,0.3
B|ShelfBox|Yellow|2.15,1.53,3.2|0,38.4,0|0.28,0.26,0.3
B|Tyre|Rubber|-2,0.13,3.55|0,0,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.9043,0.13,3.531|0,22.5,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.8232,0.13,3.4768|0,45,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.769,0.13,3.3957|0,67.5,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.75,0.13,3.3|0,90,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.769,0.13,3.2043|0,112.5,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.8232,0.13,3.1232|0,135,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.9043,0.13,3.069|0,157.5,0|0.115,0.19,0.13
B|Tyre|Rubber|-2,0.13,3.05|0,180,0|0.115,0.19,0.13
B|Tyre|Rubber|-2.0957,0.13,3.069|0,202.5,0|0.115,0.19,0.13
B|Tyre|Rubber|-2.1768,0.13,3.1232|0,225,0|0.115,0.19,0.13
B|Tyre|Rubber|-2.231,0.13,3.2043|0,247.5,0|0.115,0.19,0.13
B|Tyre|Rubber|-2.25,0.13,3.3|0,270,0|0.115,0.19,0.13
B|Tyre|Rubber|-2.231,0.13,3.3957|0,292.5,0|0.115,0.19,0.13
B|Tyre|Rubber|-2.1768,0.13,3.4768|0,315,0|0.115,0.19,0.13
B|Tyre|Rubber|-2.0957,0.13,3.531|0,337.5,0|0.115,0.19,0.13
B|Tyre|Rubber|-2,0.33,3.58|0,0,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.9043,0.33,3.561|0,22.5,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.8232,0.33,3.5068|0,45,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.769,0.33,3.4257|0,67.5,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.75,0.33,3.33|0,90,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.769,0.33,3.2343|0,112.5,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.8232,0.33,3.1532|0,135,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.9043,0.33,3.099|0,157.5,0|0.115,0.19,0.13
B|Tyre|Rubber|-2,0.33,3.08|0,180,0|0.115,0.19,0.13
B|Tyre|Rubber|-2.0957,0.33,3.099|0,202.5,0|0.115,0.19,0.13
B|Tyre|Rubber|-2.1768,0.33,3.1532|0,225,0|0.115,0.19,0.13
B|Tyre|Rubber|-2.231,0.33,3.2343|0,247.5,0|0.115,0.19,0.13
B|Tyre|Rubber|-2.25,0.33,3.33|0,270,0|0.115,0.19,0.13
B|Tyre|Rubber|-2.231,0.33,3.4257|0,292.5,0|0.115,0.19,0.13
B|Tyre|Rubber|-2.1768,0.33,3.5068|0,315,0|0.115,0.19,0.13
B|Tyre|Rubber|-2.0957,0.33,3.561|0,337.5,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.97,0.53,3.53|0,0,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.8743,0.53,3.511|0,22.5,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.7932,0.53,3.4568|0,45,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.739,0.53,3.3757|0,67.5,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.72,0.53,3.28|0,90,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.739,0.53,3.1843|0,112.5,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.7932,0.53,3.1032|0,135,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.8743,0.53,3.049|0,157.5,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.97,0.53,3.03|0,180,0|0.115,0.19,0.13
B|Tyre|Rubber|-2.0657,0.53,3.049|0,202.5,0|0.115,0.19,0.13
B|Tyre|Rubber|-2.1468,0.53,3.1032|0,225,0|0.115,0.19,0.13
B|Tyre|Rubber|-2.201,0.53,3.1843|0,247.5,0|0.115,0.19,0.13
B|Tyre|Rubber|-2.22,0.53,3.28|0,270,0|0.115,0.19,0.13
B|Tyre|Rubber|-2.201,0.53,3.3757|0,292.5,0|0.115,0.19,0.13
B|Tyre|Rubber|-2.1468,0.53,3.4568|0,315,0|0.115,0.19,0.13
B|Tyre|Rubber|-2.0657,0.53,3.511|0,337.5,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.75,0.13,-0.3|0,0,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.6543,0.13,-0.319|0,22.5,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.5732,0.13,-0.3732|0,45,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.519,0.13,-0.4543|0,67.5,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.5,0.13,-0.55|0,90,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.519,0.13,-0.6457|0,112.5,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.5732,0.13,-0.7268|0,135,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.6543,0.13,-0.781|0,157.5,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.75,0.13,-0.8|0,180,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.8457,0.13,-0.781|0,202.5,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.9268,0.13,-0.7268|0,225,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.981,0.13,-0.6457|0,247.5,0|0.115,0.19,0.13
B|Tyre|Rubber|-2,0.13,-0.55|0,270,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.981,0.13,-0.4543|0,292.5,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.9268,0.13,-0.3732|0,315,0|0.115,0.19,0.13
B|Tyre|Rubber|-1.8457,0.13,-0.319|0,337.5,0|0.115,0.19,0.13
B|Tyre|Rubber|2.35,0.13,-0.95|0,0,0|0.115,0.19,0.13
B|Tyre|Rubber|2.4457,0.13,-0.969|0,22.5,0|0.115,0.19,0.13
B|Tyre|Rubber|2.5268,0.13,-1.0232|0,45,0|0.115,0.19,0.13
B|Tyre|Rubber|2.581,0.13,-1.1043|0,67.5,0|0.115,0.19,0.13
B|Tyre|Rubber|2.6,0.13,-1.2|0,90,0|0.115,0.19,0.13
B|Tyre|Rubber|2.581,0.13,-1.2957|0,112.5,0|0.115,0.19,0.13
B|Tyre|Rubber|2.5268,0.13,-1.3768|0,135,0|0.115,0.19,0.13
B|Tyre|Rubber|2.4457,0.13,-1.431|0,157.5,0|0.115,0.19,0.13
B|Tyre|Rubber|2.35,0.13,-1.45|0,180,0|0.115,0.19,0.13
B|Tyre|Rubber|2.2543,0.13,-1.431|0,202.5,0|0.115,0.19,0.13
B|Tyre|Rubber|2.1732,0.13,-1.3768|0,225,0|0.115,0.19,0.13
B|Tyre|Rubber|2.119,0.13,-1.2957|0,247.5,0|0.115,0.19,0.13
B|Tyre|Rubber|2.1,0.13,-1.2|0,270,0|0.115,0.19,0.13
B|Tyre|Rubber|2.119,0.13,-1.1043|0,292.5,0|0.115,0.19,0.13
B|Tyre|Rubber|2.1732,0.13,-1.0232|0,315,0|0.115,0.19,0.13
B|Tyre|Rubber|2.2543,0.13,-0.969|0,337.5,0|0.115,0.19,0.13
B|Tyre|Rubber|-2.05,0.61,1.4|0,82,-0|0.115,0.13,0.19
B|Tyre|Rubber|-2.0367,0.591,1.3053|0,82,-22.5|0.115,0.13,0.19
B|Tyre|Rubber|-2.0254,0.5368,1.2249|0,82,-45|0.115,0.13,0.19
B|Tyre|Rubber|-2.0179,0.4557,1.1713|0,82,-67.5|0.115,0.13,0.19
B|Tyre|Rubber|-2.0152,0.36,1.1524|0,82,-90|0.115,0.13,0.19
B|Tyre|Rubber|-2.0179,0.2643,1.1713|0,82,-112.5|0.115,0.13,0.19
B|Tyre|Rubber|-2.0254,0.1832,1.2249|0,82,-135|0.115,0.13,0.19
B|Tyre|Rubber|-2.0367,0.129,1.3053|0,82,-157.5|0.115,0.13,0.19
B|Tyre|Rubber|-2.05,0.11,1.4|0,82,-180|0.115,0.13,0.19
B|Tyre|Rubber|-2.0633,0.129,1.4947|0,82,-202.5|0.115,0.13,0.19
B|Tyre|Rubber|-2.0746,0.1832,1.5751|0,82,-225|0.115,0.13,0.19
B|Tyre|Rubber|-2.0821,0.2643,1.6287|0,82,-247.5|0.115,0.13,0.19
B|Tyre|Rubber|-2.0848,0.36,1.6476|0,82,-270|0.115,0.13,0.19
B|Tyre|Rubber|-2.0821,0.4557,1.6287|0,82,-292.5|0.115,0.13,0.19
B|Tyre|Rubber|-2.0746,0.5368,1.5751|0,82,-315|0.115,0.13,0.19
B|Tyre|Rubber|-2.0633,0.591,1.4947|0,82,-337.5|0.115,0.13,0.19
B|Chest|Red|-0.35,0.3,1.35|0,-32,4|0.95,0.5,0.55
B|ChestDrawer|Metal|-0.62,0.18,0.92|0,-32,3|0.72,0.09,0.32
B|ChestDrawer|Metal|-0.72,0.32,0.87|0,-32,3|0.72,0.09,0.32
B|ChestDrawer|Metal|-0.82,0.46,0.82|0,-32,3|0.72,0.09,0.32
B|Bench|Wood|0.95,0.88,3.62|0,0,0|1.5,0.07,0.6
B|BenchLeg|Metal|0.27,0.44,3.4|0,0,0|0.06,0.85,0.06
B|BenchLeg|Metal|0.27,0.44,3.84|0,0,0|0.06,0.85,0.06
B|BenchLeg|Metal|1.63,0.44,3.4|0,0,0|0.06,0.85,0.06
B|BenchLeg|Metal|1.63,0.44,3.84|0,0,0|0.06,0.85,0.06
B|Coffee|Red|1.05,1.13,3.69|0,0,0|0.36,0.42,0.26
B|Coffee|Dark|1.05,0.94,3.6|0,0,0|0.38,0.045,0.42
B|Coffee|Metal|1.05,1.31,3.57|0,0,0|0.38,0.09,0.42
C|Coffee|Metal|1.05,1.21,3.48|0,0,0|0.075,0.055,0.075
C|CoffeeHandle|Dark|1.05,1.17,3.36|90,0,0|0.03,0.085,0.03
C|CoffeeCup|White|1.05,1,3.48|0,0,0|0.07,0.0375,0.07
B|CoffeeLight|GreenGlow|1.17,1.31,3.357|0,0,0|0.03,0.03,0.006
C|CoffeeCup|White|0.73,0.955,3.57|0,0,0|0.07,0.0375,0.07
C|CoffeeCup|White|0.63,0.955,3.67|0,0,0|0.07,0.0375,0.07
B|ChairSeat|Blue|-1.35,0.28,0.85|0,20,82|0.42,0.05,0.42
B|ChairBack|Blue|-1.12,0.12,1.02|0,20,-6|0.42,0.05,0.4
C|ChairLeg|Metal|-1.56,0.27,0.91|0,20,86|0.025,0.21,0.025
C|ChairLeg|Metal|-1.56,0.57,0.79|0,20,86|0.025,0.21,0.025
B|Jerry|Red|0.35,0.12,-0.55|0,55,3|0.34,0.18,0.46
C|JerryCap|Dark|0.53,0.14,-0.75|90,55,0|0.06,0.03,0.06
B|Box|Cardboard|-2.1,0.2,-1.15|0,20,4|0.4,0.34,0.44
B|Box|Cardboard|1.9,0.17,0.75|0,-15,4|0.34,0.289,0.374
B|Box|Cardboard|2.05,0.46,0.8|0,30,4|0.26,0.221,0.286
B|Box|Cardboard|0.1,0.13,2.75|0,50,4|0.28,0.238,0.308
B|BoxFlap|Cardboard|1.9,0.33,0.52|-35,-15,0|0.3,0.01,0.16
B|Bonnet|CarBlue|-2.25,0.72,2.35|0,4,-14|0.05,1.3,1.05
C|Bucket|Metal|0.75,0.16,1.15|90,65,0|0.3,0.16,0.3
B|Glass|Glass|-0.2191,0.052,0.2353|0.0941,105.7293,-3.7841|0.1039,0.008,0.0706
B|Glass|Glass|0.0548,0.052,0.4526|-2.3592,16.3207,3.7157|0.0934,0.008,0.0427
B|Glass|Glass|0.8898,0.015,-1.3702|1.8471,110.8013,-4.1101|0.1086,0.008,0.1063
B|Glass|Glass|-2.231,0.052,0.138|-3.0967,5.4149,-0.4328|0.0348,0.008,0.0179
B|Glass|Glass|-0.2736,0.052,1.1115|-0.0027,119.2409,-0.512|0.0715,0.008,0.0561
B|Glass|Glass|-1.0205,0.052,1.5927|2.4937,56.7499,-3.244|0.1097,0.008,0.0991
B|Glass|Glass|-0.9704,0.015,-1.2823|4.159,69.5724,5.4965|0.0913,0.008,0.0585
B|Glass|Glass|1.5976,0.015,-1.4983|-0.3602,176.4646,-1.2309|0.0468,0.008,0.0443
B|Glass|Glass|-1.964,0.052,0.4513|-4.9543,59.8654,5.5689|0.0923,0.008,0.0518
B|Glass|Glass|1.187,0.015,-1.1342|-5.2813,143.4639,-3.8679|0.0497,0.008,0.0229
B|Glass|Glass|0.2728,0.052,-0.113|-4.4284,115.8687,-4.6019|0.0453,0.008,0.038
B|Glass|Glass|-0.3645,0.015,-0.8401|3.6409,54.7461,4.6184|0.0516,0.008,0.0507
B|Glass|Glass|-1.3307,0.052,-0.2777|-4.796,178.0743,-3.4411|0.0984,0.008,0.0772
B|Glass|Glass|-1.1119,0.052,0.8953|-5.1192,16.2211,0.9928|0.0563,0.008,0.0325
B|Glass|Glass|-1.1821,0.052,0.364|5.5096,87.0704,0.8949|0.0597,0.008,0.0401
B|Glass|Glass|1.686,0.015,-0.9332|3.8136,44.9097,-3.7224|0.0423,0.008,0.04
B|Glass|Glass|1.1014,0.052,1.4153|4.5863,108.6362,-0.9425|0.0457,0.008,0.0444
B|Glass|Glass|-1.8223,0.015,-1.38|2.455,46.2567,3.8846|0.107,0.008,0.0581
B|Glass|Glass|0.4437,0.052,-0.5904|-5.1747,41.1113,0.7124|0.044,0.008,0.0366
B|Glass|Glass|1.621,0.052,0.4043|-3.5523,2.9835,-2.7697|0.0524,0.008,0.0498
B|Glass|Glass|-0.2498,0.015,-1.3126|0.866,23.6841,-1.6543|0.0441,0.008,0.0274
B|Glass|Glass|1.7983,0.052,1.5395|1.0133,25.2625,-5.579|0.0826,0.008,0.0673
B|Glass|Glass|-2.2177,0.052,1.3217|-5.7449,114.5132,-0.2132|0.0861,0.008,0.0842
B|Glass|Glass|1.0603,0.052,-0.5114|0.5531,132.661,4.8024|0.1099,0.008,0.0489
B|Glass|Glass|1.0906,0.052,0.6814|-1.778,123.3263,4.81|0.0935,0.008,0.0887
B|Glass|Glass|1.7071,0.052,-0.2068|0.8737,112.4929,-1.412|0.0932,0.008,0.0856
B|Glass|Glass|0.3803,0.052,0.3875|5.9199,158.3625,2.7385|0.0364,0.008,0.0285
B|Glass|Glass|-0.5132,0.052,0.7786|4.0604,15.0808,3.0025|0.0765,0.008,0.0508
B|Glass|Glass|-2.163,0.052,0.364|2.38,89.5051,1.374|0.0685,0.008,0.0368
B|Glass|Glass|1.9341,0.015,-0.7069|2.1376,36.4634,-3.9647|0.0309,0.008,0.0179
B|Glass|Glass|1.8663,0.052,0.546|-2.0765,119.8618,-3.6179|0.0654,0.008,0.0611
B|Glass|Glass|-0.3179,0.052,0.9986|-1.387,104.9593,-2.2022|0.1031,0.008,0.0957
B|Glass|Glass|-1.6736,0.052,0.039|2.5346,171,-2.6784|0.097,0.008,0.0882
B|Glass|Glass|-1.522,0.052,-0.103|-1.0322,112.632,-0.0735|0.052,0.008,0.0275
B|Glass|Glass|-0.8493,0.052,1.1013|-5.1038,5.6674,4.4739|0.1086,0.008,0.0729
B|Glass|Glass|-2.1092,0.052,0.6968|3.4982,3.4405,-4.3694|0.0756,0.008,0.0443
B|Glass|Glass|-0.2078,0.015,-1.4233|-4.3095,8.4497,1.5502|0.0964,0.008,0.0523
B|Glass|Glass|-0.2462,0.052,0.4529|5.5015,123.2087,-3.6079|0.0824,0.008,0.0729
B|Glass|Glass|-0.1143,0.015,-0.9461|2.5701,32.2378,-2.7317|0.0309,0.008,0.0211
B|Glass|Glass|-0.7096,0.052,0.6617|3.0745,70.8329,3.5032|0.0716,0.008,0.0551
B|Glass|Glass|1.8687,0.015,-1.2297|-4.4411,81.6365,1.5066|0.1046,0.008,0.0872
B|Glass|Glass|1.8858,0.052,-0.3319|3.5612,169.9664,-0.4355|0.0755,0.008,0.07
B|Glass|Glass|0.6961,0.015,-0.8648|1.6994,129.1792,-3.4404|0.0878,0.008,0.0782
B|Glass|Glass|1.8399,0.052,1.5395|3.4894,57.6711,4.9199|0.1082,0.008,0.0781
B|Glass|Glass|1.6366,0.052,-0.4196|0.6036,138.282,-0.1506|0.0366,0.008,0.0243
B|Glass|Glass|-2.1693,0.052,1.0083|-3.9252,60.3008,3.4549|0.0351,0.008,0.0309
B|Glass|Glass|-1.6537,0.015,-1.0391|4.0797,124.0869,5.349|0.0713,0.008,0.0595
B|Glass|Glass|-0.0341,0.052,1.4424|0.32,52.2305,2.7461|0.0369,0.008,0.0197
B|Glass|Glass|0.6388,0.052,0.1206|-2.2596,68.6191,4.1431|0.0975,0.008,0.0718
B|Glass|Glass|1.8424,0.015,-0.8545|0.2907,103.138,-3.5884|0.0981,0.008,0.0962
B|Glass|Glass|0.1652,0.052,0.0598|5.6329,92.8832,-1.193|0.0784,0.008,0.0327
B|Glass|Glass|1.3849,0.052,0.2449|-5.2092,96.9688,-1.0347|0.0693,0.008,0.0564
B|Glass|Glass|2.1016,0.052,1.3626|-4.4764,78.062,3.7886|0.0515,0.008,0.0352
B|Glass|Glass|1.8426,0.052,-0.0227|1.4147,166.5487,-4.4465|0.0554,0.008,0.0285
B|Glass|Glass|1.2847,0.015,-1.4294|2.2444,57.9748,-1.7358|0.0455,0.008,0.0244
B|Glass|Glass|0.5509,0.015,-1.1749|0.1256,45.0997,-3.6273|0.0885,0.008,0.0419
B|Glass|Glass|0.1396,0.052,-0.146|0.3522,28.7511,-3.5488|0.0601,0.008,0.0389
B|Glass|Glass|0.604,0.052,0.4792|1.3405,154.2176,-3.2081|0.0724,0.008,0.0659
B|Glass|Glass|1.1075,0.052,1.0126|-2.2201,166.0981,-3.3823|0.1022,0.008,0.0603
B|Glass|Glass|2.2924,0.052,1.2514|2.7189,46.7096,-4.8358|0.0407,0.008,0.0221
B|Glass|Glass|1.528,0.052,-0.1929|-1.1667,123.3387,-5.7869|0.0932,0.008,0.0443
B|Glass|Glass|-1.3757,0.052,0.6154|-4.6151,91.0226,3.0979|0.1029,0.008,0.101
B|Glass|Glass|0.0128,0.052,0.6256|-4.7259,6.7385,0.6201|0.0451,0.008,0.02
B|Glass|Glass|0.0682,0.052,0.2631|-3.553,151.2386,5.8836|0.0417,0.008,0.0213
B|Glass|Glass|1.9637,0.015,-1.2047|-0.4552,137.6497,-2.0781|0.035,0.008,0.0339
B|Glass|Glass|-0.152,0.052,0.0974|-5.841,126.1854,4.1312|0.0644,0.008,0.049
B|Glass|Glass|-1.4662,0.052,-0.0928|-3.6585,29.7138,0.1507|0.0891,0.008,0.0573
B|Glass|Glass|-2.2291,0.052,1.2689|4.3288,113.2895,-1.1459|0.0941,0.008,0.0775
B|Glass|Glass|0.4582,0.052,0.0633|-2.9008,164.0338,2.9332|0.1086,0.008,0.0959
B|Glass|Glass|1.2787,0.052,1.0254|4.5581,125.0638,3.2072|0.0625,0.008,0.0586
C|Bolt|Metal|0.6957,0.055,0.7144|0,12.6993,0|0.028,0.015,0.028
C|Bolt|Metal|-0.5748,0.055,0.8721|0,159.8487,0|0.028,0.015,0.028
C|Bolt|Metal|1.3717,0.055,1.9568|0,41.7793,0|0.028,0.015,0.028
C|Bolt|Metal|1.234,0.055,1.3652|90,38.8886,0|0.028,0.015,0.028
C|Bolt|Metal|-0.3816,0.055,0.1549|0,70.1269,0|0.028,0.015,0.028
C|Bolt|Metal|1.3997,0.055,1.3057|0,137.1131,0|0.028,0.015,0.028
C|Bolt|Metal|1.3403,0.055,-0.2429|0,132.9831,0|0.028,0.015,0.028
C|Bolt|Metal|-0.8301,0.055,0.7039|0,137.0349,0|0.028,0.015,0.028
C|Bolt|Metal|0.344,0.055,-0.273|90,45.1597,0|0.028,0.015,0.028
C|Bolt|Metal|1.1169,0.055,1.0751|90,174.0845,0|0.028,0.015,0.028
C|Bolt|Metal|0.1039,0.055,2.1878|90,145.7151,0|0.028,0.015,0.028
C|Bolt|Metal|-1.3714,0.055,1.1938|0,69.5561,0|0.028,0.015,0.028
C|Bolt|Metal|1.2158,0.055,0.6648|0,154.021,0|0.028,0.015,0.028
C|Bolt|Metal|0.0259,0.055,1.1914|90,170.1492,0|0.028,0.015,0.028
C|Bolt|Metal|-0.3379,0.055,1.0169|90,65.8036,0|0.028,0.015,0.028
C|Bolt|Metal|-0.7427,0.055,1.3378|90,119.4467,0|0.028,0.015,0.028
C|Bolt|Metal|0.6432,0.055,-0.2328|0,105.4454,0|0.028,0.015,0.028
C|Bolt|Metal|0.299,0.055,0.722|90,9.5025,0|0.028,0.015,0.028
C|Bolt|Metal|-0.6546,0.055,0.6944|90,13.2308,0|0.028,0.015,0.028
C|Bolt|Metal|1.1167,0.055,0.7738|90,45.1661,0|0.028,0.015,0.028
C|Bolt|Metal|0.6665,0.055,-0.1864|0,168.7088,0|0.028,0.015,0.028
C|Bolt|Metal|0.5682,0.055,0.8709|0,108.6522,0|0.028,0.015,0.028
C|Bolt|Metal|-1.2547,0.055,1.2606|90,21.2337,0|0.028,0.015,0.028
C|Bolt|Metal|0.9834,0.055,0.5917|0,22.3787,0|0.028,0.015,0.028
C|Bolt|Metal|-0.2714,0.055,1.3697|90,108.1892,0|0.028,0.015,0.028
C|Bolt|Metal|0.3188,0.055,1.405|90,140.034,0|0.028,0.015,0.028
C|Bolt|Metal|-0.0077,0.055,2.1941|90,132.1712,0|0.028,0.015,0.028
C|Bolt|Metal|-0.8848,0.055,-0.0153|90,141.1756,0|0.028,0.015,0.028
B|Paper|White|0.3249,0.05,0.7339|0,48.8721,0|0.21,0.004,0.29
B|Paper|White|0.5291,0.05,1.2687|0,106.5015,0|0.21,0.004,0.29
B|Paper|White|0.3525,0.05,1.7587|0,34.1668,0|0.21,0.004,0.29
B|Paper|White|-0.9535,0.05,2.3473|0,164.83,0|0.21,0.004,0.29
B|Paper|White|1.1878,0.05,-0.0973|0,10.9416,0|0.21,0.004,0.29
B|Paper|White|-0.8788,0.05,0.9055|0,112.2028,0|0.21,0.004,0.29
B|Paper|White|-1.4516,0.05,1.2083|0,13.0487,0|0.21,0.004,0.29
B|Tube|Tube|-0.35,2.62,2|0,0,-17|1.2,0.05,0.09
C|TubeWire|Dark|-0.88,3.02,2|0,0,0|0.012,0.25,0.012
C|TubeWire|Dark|0.22,2.5,2|0,0,12|0.012,0.175,0.012";

    // name | colour | smoothness | metallic | texture | glow
    const string Mats = @"
Plaster|E4E1D6|0.05|0||0
Blue|2F6FA8|0.2|0||0
Concrete|8D8B85|0.12|0||0
Oil|FFFFFF|0.7|0|oil|0
Shutter|A9AFB3|0.45|0.5||0
ShutterDark|8E959A|0.45|0.5||0
Metal|9DA3A7|0.55|0.6||0
Sign|FFFFFF|0.2|0|garage_sign|0
Dark|222426|0.3|0||0
Wood|8A6A47|0.15|0||0
White|E9E9E4|0.2|0||0
Red|A9332B|0.4|0.1||0
Yellow|E0B03A|0.3|0||0
Rubber|1C1C1D|0.15|0||0
Cardboard|B08C5F|0.04|0||0
CarBlue|27466E|0.7|0.3||0
Glass|BFD9DF|0.92|0.1||0
Tube|EAF2FF|0|0||2.2
GreenGlow|4CFF7A|0|0||2
SignClean|FFFFFF|0.2|0|garage_sign_clean|0";
}
