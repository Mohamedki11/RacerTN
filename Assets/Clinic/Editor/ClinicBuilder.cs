using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// RacerTN > Clinic Builder
/// Builds the hospital room and corridor of Mission 3 far away from the map, with its lights, the 18 camera shots,
/// the 22 lines (M3_04 to M3_25), and connects the cutscene to the stop "L1_Clinic".
/// </summary>
public class ClinicBuilder : EditorWindow
{
    const string RootName = "Clinic (Mission 3)";
    static readonly Vector3 HiddenPlace = new Vector3(3000f, 300f, 3000f);

    GameObject eya, skander, father;
    bool fatherHasLyingAnim;
    MissionStop stop;
    string report = "";
    Vector2 scroll;

    [MenuItem("RacerTN/Clinic Builder")]
    static void Open()
    {
        var w = GetWindow<ClinicBuilder>("Clinic Builder");
        w.minSize = new Vector2(400, 460);
        w.Guess();
    }

    void Guess()
    {
        foreach (var a in FindObjectsByType<Animator>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (Root() != null && a.transform.IsChildOf(Root().transform)) continue;
            string n = a.name.ToLower();
            if (eya == null && n.StartsWith("eya")) eya = a.gameObject;
            if (skander == null && n.StartsWith("skander")) skander = a.gameObject;
        }
        if (stop == null)
            foreach (var s in FindObjectsByType<MissionStop>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (s.name.Trim().ToLower().StartsWith("l1_clinic")) stop = s;
    }

    static GameObject Root()
    {
        foreach (var g in EditorSceneManager.GetActiveScene().GetRootGameObjects()) if (g.name == RootName) return g;
        return null;
    }

    static Transform Find(string name)
    {
        var r = Root();
        return r == null ? null : r.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name);
    }

    void OnGUI()
    {
        EditorGUILayout.LabelField("1. The room", EditorStyles.boldLabel);
        stop = (MissionStop)EditorGUILayout.ObjectField("Stop (L1_Clinic)", stop, typeof(MissionStop), true);
        GUI.enabled = !Application.isPlaying;
        if (GUILayout.Button("Build the clinic and its cutscene", GUILayout.Height(32)))
        {
            if (Root() == null || EditorUtility.DisplayDialog("Clinic Builder", "The clinic is already there. Build it again? Changes you made to it will be lost.", "Build again", "Cancel"))
                Build();
        }

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("2. The characters (drag them from the Hierarchy)", EditorStyles.boldLabel);
        eya = (GameObject)EditorGUILayout.ObjectField("Eya", eya, typeof(GameObject), true);
        skander = (GameObject)EditorGUILayout.ObjectField("Skander", skander, typeof(GameObject), true);
        father = (GameObject)EditorGUILayout.ObjectField("Father (can be empty)", father, typeof(GameObject), true);
        fatherHasLyingAnim = EditorGUILayout.ToggleLeft("The father's own animation is already lying down", fatherHasLyingAnim);
        GUI.enabled = !Application.isPlaying && Root() != null;
        if (GUILayout.Button("Put copies of them in the clinic", GUILayout.Height(28))) PutCharacters();

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("3. Extras", EditorStyles.boldLabel);
        if (GUILayout.Button("Show me the room / hide it")) ShowHide();
        GUI.enabled = !Application.isPlaying && Root() != null;
        if (GUILayout.Button("Repair the window, the monitor and the blanket")) Repair();
        GUI.enabled = !Application.isPlaying && stop != null;
        if (GUILayout.Button("Put the clinic sign next to the stop")) BuildSign();
        GUI.enabled = true;

        if (report.Length > 0)
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.HelpBox(report, MessageType.None);
            EditorGUILayout.EndScrollView();
        }
    }

    // ------------------------------------------------------------------------------------------ build

    void Build()
    {
        string folder = Folder();
        if (folder == null) { report = "I can't find the Textures folder next to the Editor folder. Copy the whole Clinic folder into Assets."; return; }
        var old = Root();
        if (old != null) Undo.DestroyObjectImmediate(old);

        var mats = MakeMaterials(folder);
        var root = new GameObject(RootName);
        Undo.RegisterCreatedObjectUndo(root, "Build clinic");
        root.transform.position = HiddenPlace;

        var room = Child(root.transform, "Room", Vector3.zero);
        var geo = Child(room, "Geometry", Vector3.zero);
        Mesh blanket = Blanket(folder);
        foreach (var l in Rows(Parts))
        {
            GameObject g;
            if (l[0] == "K") { g = new GameObject(); g.AddComponent<MeshFilter>().sharedMesh = blanket; g.AddComponent<MeshRenderer>(); }
            else
            {
                g = GameObject.CreatePrimitive(l[0] == "B" ? PrimitiveType.Cube : l[0] == "C" ? PrimitiveType.Cylinder : l[0] == "S" ? PrimitiveType.Sphere : PrimitiveType.Quad);
                DestroyImmediate(g.GetComponent<Collider>());
            }
            g.name = l[1];
            g.transform.SetParent(geo, false);
            g.transform.localPosition = V(l[3]);
            g.transform.localRotation = Quaternion.Euler(V(l[4]));
            g.transform.localScale = V(l[5]);
            var r = g.GetComponent<MeshRenderer>();
            r.sharedMaterial = mats[l[2]];
            bool shell = l[1].Contains("Wall") || l[1].Contains("Ceiling");      // only the walls and ceilings must stop the sun
            r.shadowCastingMode = shell && l[0] == "B" ? UnityEngine.Rendering.ShadowCastingMode.TwoSided : UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        var lamps = Child(room, "Lights", Vector3.zero);
        foreach (var l in Rows(Lights))
        {
            var li = Child(lamps, l[0], V(l[1])).gameObject.AddComponent<Light>();
            li.type = LightType.Point;
            li.range = F(l[2]);
            li.intensity = F(l[3]);
            li.color = Hex(l[4]);
            li.shadows = LightShadows.None;
        }
        foreach (var l in Rows(Spots)) Child(room, l[0], V(l[1])).localRotation = Quaternion.Euler(0f, F(l[2]), 0f);

        var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(folder + "/Audio/clinic_room.wav");
        if (clip != null)
        {
            var a = room.gameObject.AddComponent<AudioSource>();
            a.clip = clip; a.loop = true; a.playOnAwake = true; a.spatialBlend = 0f; a.volume = 0.5f;
        }
        room.gameObject.AddComponent<ClinicRoom>();

        // the cutscene
        var cutT = Child(root.transform, "Cut_Clinic", Vector3.zero);
        var cut = cutT.gameObject.AddComponent<Cutscene>();
        var shots = new List<Cutscene.Shot>();
        int n = 1;
        foreach (var l in Rows(Shots))
        {
            var s = new Cutscene.Shot { linesToPlay = int.Parse(l[1]), seconds = 0.5f };
            s.from = Point(cutT, "shot" + n + "_" + l[0], V(l[2]), V(l[3]));
            s.to = Point(cutT, "shot" + n + "_end", V(l[4]), V(l[5]));
            shots.Add(s);
            n++;
        }
        cut.shots = shots.ToArray();
        int voices;
        cut.lines = MakeLines(out voices);
        cut.fadeInOut = true;
        cut.stopCar = true;
        cut.letterbox = true;
        cut.waitForLines = true;
        cut.delayBefore = 1.2f;
        cut.holdAtEnd = 1.2f;
        if (cut.onStart == null) cut.onStart = new UnityEvent();
        if (cut.onEnd == null) cut.onEnd = new UnityEvent();
        UnityEventTools.AddBoolPersistentListener(cut.onStart, new UnityAction<bool>(room.gameObject.SetActive), true);
        UnityEventTools.AddBoolPersistentListener(cut.onEnd, new UnityAction<bool>(room.gameObject.SetActive), false);

        report = "The clinic is built: " + shots.Count + " shots, " + cut.lines.Length + " lines, " + voices + " voice files found.";
        if (voices < cut.lines.Length) report += "\n!! Some voice files are missing (M3_04 to M3_25). Add them, then build again.";
        if (stop != null)
        {
            Undo.RecordObject(stop, "Connect the clinic cutscene");
            stop.cutscene = cut;
            EditorUtility.SetDirty(stop);
            report += "\nConnected to the stop " + stop.name + ".";
        }
        else report += "\n!! No stop chosen: drag Cut_Clinic into the 'Cutscene' slot of L1_Clinic yourself.";
        report += "\nNow put the characters in (part 2).";

        room.gameObject.SetActive(false);
        EditorSceneManager.MarkSceneDirty(root.scene);
    }

    void PutCharacters()
    {
        report = "";
        if (father != null) LayTheBed();
        Put(eya, "Spot_Eya"); Put(eya, "Spot_Eya_Corridor");
        Put(skander, "Spot_Skander"); Put(skander, "Spot_Skander_Corridor");
        Put(father, "Spot_Father");
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
    }

    void Put(GameObject source, string spotName)
    {
        var spot = Find(spotName);
        if (source == null || spot == null) { report += "--  " + spotName + ": empty\n"; return; }
        for (int i = spot.childCount - 1; i >= 0; i--) Undo.DestroyObjectImmediate(spot.GetChild(i).gameObject);
        var g = Instantiate(source, spot);
        g.name = source.name;
        g.transform.localPosition = Vector3.zero;
        g.transform.localRotation = Quaternion.identity;
        g.transform.localScale = source.transform.lossyScale;
        g.SetActive(true);
        if (source == father && spotName == "Spot_Father") NormalHeight(g, spot);
        Undo.RegisterCreatedObjectUndo(g, "Put character");
        report += "ok  " + spotName + ": " + source.name + "\n";
    }

    // The father: a standing character laid on his back (feet to the foot of the bed, face up), with the blanket over him
    void LayTheBed()
    {
        var spot = Find("Spot_Father");
        if (spot == null) return;
        Undo.RecordObject(spot, "Father spot");
        spot.localPosition = fatherHasLyingAnim ? new Vector3(-0.4f, 0.63f, 1f) : new Vector3(-0.4f, 0.75f, 0.17f);
        spot.localRotation = fatherHasLyingAnim ? Quaternion.identity : Quaternion.Euler(-90f, 180f, 0f);
        FixBlanket();
    }

    void FixBlanket()
    {
        var b = Find("Blanket");
        string folder = Folder();
        if (b == null || folder == null) return;
        b.GetComponent<MeshFilter>().sharedMesh = Blanket(folder);
        b.localPosition = new Vector3(-0.4f, 0.61f, 0.76f);
        b.localScale = new Vector3(1.1f, 0.46f, 1.4f);
    }

    void Repair()
    {
        string folder = Folder();
        if (folder == null) { report = "I can't find the Clinic folder."; return; }
        MakeMaterials(folder);
        FixBlanket();
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        report = "Repaired. Your shots and characters were not touched.";
    }

    // makes the father 1.72 m tall, whatever size the model has (measured while he stands straight)
    static void NormalHeight(GameObject g, Transform spot)
    {
        Quaternion keep = spot.rotation;
        spot.rotation = Quaternion.identity;
        float low = float.MaxValue, high = float.MinValue;
        foreach (var r in g.GetComponentsInChildren<SkinnedMeshRenderer>(true))      // true: the room is switched off right now
        {
            Transform t = r.rootBone != null ? r.rootBone : r.transform;
            Vector3 c = r.localBounds.center, e = r.localBounds.extents;
            for (int i = 0; i < 8; i++)
            {
                float y = t.TransformPoint(c + new Vector3((i & 1) == 0 ? e.x : -e.x, (i & 2) == 0 ? e.y : -e.y, (i & 4) == 0 ? e.z : -e.z)).y;
                low = Mathf.Min(low, y);
                high = Mathf.Max(high, y);
            }
        }
        spot.rotation = keep;
        float h = high - low;
        if (h > 0.2f && h < 50f) g.transform.localScale *= 1.72f / h;
    }

    void ShowHide()
    {
        var room = Find("Room");
        if (room == null) return;
        bool on = !room.gameObject.activeSelf;
        room.gameObject.SetActive(on);
        report = on ? "The room is visible. Use the buttons on Cut_Clinic to look through each shot." : "The room is hidden.";
        if (on && SceneView.lastActiveSceneView != null)
            SceneView.lastActiveSceneView.LookAt(room.position + new Vector3(0.2f, 1.2f, 0.4f), Quaternion.Euler(18f, -35f, 0f), 2.2f);
    }

    void BuildSign()
    {
        string folder = Folder();
        if (folder == null) { report = "I can't find the Clinic folder."; return; }
        var mats = MakeMaterials(folder);
        var sign = new GameObject("Clinic_Sign");
        Undo.RegisterCreatedObjectUndo(sign, "Clinic sign");
        Vector3 p = stop.transform.position + stop.transform.right * 7f;
        RaycastHit hit;
        if (Physics.Raycast(p + Vector3.up * 200f, Vector3.down, out hit, 500f)) p = hit.point;
        sign.transform.position = p;
        sign.transform.rotation = Quaternion.Euler(0f, stop.transform.eulerAngles.y, 0f);
        Part(sign.transform, PrimitiveType.Cylinder, mats["Metal"], new Vector3(-1.1f, 1.2f, 0f), 0f, new Vector3(0.1f, 1.2f, 0.1f));
        Part(sign.transform, PrimitiveType.Cylinder, mats["Metal"], new Vector3(1.1f, 1.2f, 0f), 0f, new Vector3(0.1f, 1.2f, 0.1f));
        Part(sign.transform, PrimitiveType.Cube, mats["White"], new Vector3(0f, 2.3f, 0f), 0f, new Vector3(2.7f, 1.4f, 0.1f));
        Part(sign.transform, PrimitiveType.Quad, mats["Sign"], new Vector3(0f, 2.3f, -0.056f), 0f, new Vector3(2.6f, 1.3f, 1f));
        Part(sign.transform, PrimitiveType.Quad, mats["Sign"], new Vector3(0f, 2.3f, 0.056f), 180f, new Vector3(2.6f, 1.3f, 1f));
        Selection.activeGameObject = sign;
        EditorSceneManager.MarkSceneDirty(sign.scene);
        report = "The sign is next to " + stop.name + " and selected: press F in the Scene view, then move and turn it where you like.";
    }

    static void Part(Transform parent, PrimitiveType type, Material m, Vector3 pos, float yaw, Vector3 scale)
    {
        var g = GameObject.CreatePrimitive(type);
        DestroyImmediate(g.GetComponent<Collider>());
        g.transform.SetParent(parent, false);
        g.transform.localPosition = pos;
        g.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
        g.transform.localScale = scale;
        g.GetComponent<MeshRenderer>().sharedMaterial = m;
    }

    // ------------------------------------------------------------------------------------------ helpers

    // the Clinic folder = the folder that holds Editor/ClinicBuilder.cs
    static string Folder()
    {
        foreach (var guid in AssetDatabase.FindAssets("ClinicBuilder t:MonoScript"))
        {
            string p = AssetDatabase.GUIDToAssetPath(guid);
            string f = Path.GetDirectoryName(Path.GetDirectoryName(p)).Replace('\\', '/');
            if (AssetDatabase.IsValidFolder(f + "/Textures")) return f;
        }
        return null;
    }

    static Transform Child(Transform parent, string name, Vector3 pos)
    {
        var t = new GameObject(name).transform;
        t.SetParent(parent, false);
        t.localPosition = pos;
        return t;
    }

    static Transform Point(Transform parent, string name, Vector3 pos, Vector3 look)
    {
        var t = Child(parent, name, pos);
        t.localRotation = Quaternion.LookRotation(look - pos, Vector3.up);
        return t;
    }

    static MissionLine[] MakeLines(out int voices)
    {
        voices = 0;
        var res = new List<MissionLine>();
        foreach (var l in Rows(Lines))
        {
            var line = new MissionLine { speaker = l[1], text = l[2] };
            foreach (var guid in AssetDatabase.FindAssets(l[0] + " t:AudioClip"))
            {
                string p = AssetDatabase.GUIDToAssetPath(guid);
                if (Path.GetFileNameWithoutExtension(p).ToUpper() == l[0]) { line.voice = AssetDatabase.LoadAssetAtPath<AudioClip>(p); break; }
            }
            if (line.voice != null) voices++;
            res.Add(line);
        }
        return res.ToArray();
    }

    static Dictionary<string, Material> MakeMaterials(string folder)
    {
        if (!AssetDatabase.IsValidFolder(folder + "/Materials")) AssetDatabase.CreateFolder(folder, "Materials");
        var res = new Dictionary<string, Material>();
        foreach (var l in Rows(Mats))
        {
            string path = folder + "/Materials/Clinic_" + l[0] + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(m, path); }
            Color c = Hex(l[1]);
            float glow = F(l[6]);
            bool picture = glow > 0f && l[4].Length > 0;                                      // window, monitor, exit sign: always bright
            var shader = Shader.Find(picture ? "Universal Render Pipeline/Unlit" : "Universal Render Pipeline/Lit");
            if (shader != null && m.shader != shader) m.shader = shader;
            m.SetFloat("_Smoothness", F(l[2]));
            m.SetFloat("_Metallic", F(l[3]));
            if (l[4].Length > 0)
            {
                var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(folder + "/Textures/" + l[4] + ".png");
                var t = l[5].Split(',');
                m.SetTexture("_BaseMap", tex);
                m.SetTextureScale("_BaseMap", new Vector2(F(t[0]), F(t[1])));
            }
            if (glow > 0f && !picture)
            {
                m.EnableKeyword("_EMISSION");
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                m.SetColor("_EmissionColor", c * glow);
            }
            if (l[0] == "Drip")                                                              // see-through plastic and glass
            {
                c.a = 0.55f;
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

    // the blanket: a soft sheet with the shape of the legs under it
    static Mesh Blanket(string folder)
    {
        string path = folder + "/Materials/Clinic_BlanketMesh.asset";
        var old = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        const int n = 48;
        var v = new List<Vector3>();
        var ix = new List<int>();
        for (int j = 0; j <= n; j++)
            for (int i = 0; i <= n; i++)
            {
                float a = i / (float)n * 2f - 1f, b = j / (float)n * 2f - 1f;
                v.Add(new Vector3(a * 0.5f, BlanketHeight(a, b), b * 0.5f));
            }
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                int q = j * (n + 1) + i;
                ix.AddRange(new[] { q, q + n + 1, q + 1, q + 1, q + n + 1, q + n + 2 });
            }
        var m = old != null ? old : new Mesh();
        m.Clear();
        m.name = "Clinic_BlanketMesh";
        m.SetVertices(v);
        m.SetTriangles(ix, 0);
        m.RecalculateNormals();
        m.RecalculateBounds();
        if (old == null) AssetDatabase.CreateAsset(m, path);
        else EditorUtility.SetDirty(m);
        return m;
    }

    static float BlanketHeight(float u, float v)
    {
        float body = Mathf.Exp(-Mathf.Pow(u / 0.62f, 4f)), feet = Mathf.Exp(-Mathf.Pow((v + 0.8f) / 0.13f, 2f));
        float taper = 0.62f + 0.38f * Mathf.Clamp01((v + 1f) * 0.6f);
        float end = v < -0.88f ? Mathf.Max(0f, 1f - (-0.88f - v) / 0.12f * 0.8f) : 1f;
        float h = 0.02f + body * (0.72f * taper + 0.3f * feet) * end + 0.018f * Mathf.Sin(u * 9f + v * 5f) + 0.014f * Mathf.Sin(v * 17f - u * 6f);
        float e = Mathf.Abs(u);
        if (e > 0.86f) h -= Mathf.Pow((e - 0.86f) / 0.14f, 1.2f);
        if (v > 0.9f) h += 0.05f * Mathf.Sin((v - 0.9f) / 0.1f * Mathf.PI);
        return h;
    }

    static IEnumerable<string[]> Rows(string data)
    {
        foreach (var line in data.Split('\n'))
            if (line.Trim().Length > 0) yield return line.Trim().Split('|');
    }

    static float F(string s) { return float.Parse(s, CultureInfo.InvariantCulture); }
    static Vector3 V(string s) { var p = s.Split(','); return new Vector3(F(p[0]), F(p[1]), F(p[2])); }
    static Color Hex(string s) { Color c; ColorUtility.TryParseHtmlString("#" + s, out c); return c; }

    // ------------------------------------------------------------------------------------------ the data

    // shape | name | material | position | rotation | size
    const string Parts = @"
B|Floor|Floor|0,-0.05,0|0,0,0|4.8,0.1,4.4
B|Ceiling|Ceiling|0,2.85,0|0,0,0|5,0.1,4.6
B|WallBack_low|WallLow|0,0.625,2.25|0,0,0|5,1.25,0.1
B|WallBack_high|WallHigh|0,2.025,2.25|0,0,0|5,1.55,0.1
B|WallFront_low|WallLow|0,0.625,-2.25|0,0,0|5,1.25,0.1
B|WallFront_high|WallHigh|0,2.025,-2.25|0,0,0|5,1.55,0.1
B|WallL1_low|WallLow|-2.45,0.625,-1.1|0,0,0|0.1,1.25,2.4
B|WallL1_high|WallHigh|-2.45,2.025,-1.1|0,0,0|0.1,1.55,2.4
B|WallL2_low|WallLow|-2.45,0.625,2|0,0,0|0.1,1.25,0.6
B|WallL2_high|WallHigh|-2.45,2.025,2|0,0,0|0.1,1.55,0.6
B|WallL3_low|WallLow|-2.45,0.475,0.9|0,0,0|0.1,0.95,1.6
B|WallL4_high|WallHigh|-2.45,2.525,0.9|0,0,0|0.1,0.55,1.6
Q|WindowView|Window|-2.49,1.6,0.9|0,-90,0|1.6,1.3,1
B|WinFrame|White|-2.43,1.6,0.1|0,0,0|0.07,1.3,0.05
B|WinFrame|White|-2.43,1.6,0.9|0,0,0|0.07,1.3,0.05
B|WinFrame|White|-2.43,1.6,1.7|0,0,0|0.07,1.3,0.05
B|WinFrame|White|-2.43,0.95,0.9|0,0,0|0.07,0.05,1.65
B|WinFrame|White|-2.43,2.25,0.9|0,0,0|0.07,0.05,1.65
B|WinSill|White|-2.34,0.93,0.9|0,0,0|0.2,0.04,1.75
C|CurtainRail|Metal|-2.3,2.42,0.9|90,0,0|0.03,1.15,0.03
B|Curtain|Curtain|-2.3,1.6,-0.1|0,0,0|0.05,1.62,0.08
B|Curtain|Curtain|-2.3,1.6,1.64|0,0,0|0.05,1.62,0.08
B|Curtain|Curtain|-2.27,1.6,-0.015|0,0,0|0.05,1.62,0.08
B|Curtain|Curtain|-2.27,1.6,1.725|0,0,0|0.05,1.62,0.08
B|Curtain|Curtain|-2.3,1.6,0.07|0,0,0|0.05,1.62,0.08
B|Curtain|Curtain|-2.3,1.6,1.81|0,0,0|0.05,1.62,0.08
B|Curtain|Curtain|-2.27,1.6,0.155|0,0,0|0.05,1.62,0.08
B|Curtain|Curtain|-2.27,1.6,1.895|0,0,0|0.05,1.62,0.08
B|WallR_low|WallLow|2.45,0.625,-2|0,0,0|0.1,1.25,0.4
B|WallR_high|WallHigh|2.45,2.025,-2|0,0,0|0.1,1.55,0.4
B|WallR_low|WallLow|2.45,0.625,0.7|0,0,0|0.1,1.25,3
B|WallR_high|WallHigh|2.45,2.025,0.7|0,0,0|0.1,1.55,3
B|WallR3_high|WallHigh|2.45,2.45,-1.3|0,0,0|0.1,0.7,1
B|Door|Wood|2.45,1.05,-1.3|0,0,0|0.05,2.1,0.98
B|DoorKick|Metal|2.45,0.15,-1.3|0,0,0|0.056,0.25,0.9
C|DoorHandle|Metal|2.39,1.02,-0.93|90,0,0|0.022,0.07,0.022
B|DoorFrame|White|2.45,1.06,-1.82|0,0,0|0.14,2.14,0.05
C|DoorHandle|Metal|2.51,1.02,-0.93|90,0,0|0.022,0.07,0.022
B|DoorFrame|White|2.45,1.06,-0.78|0,0,0|0.14,2.14,0.05
B|DoorFrame|White|2.45,2.13,-1.3|0,0,0|0.14,0.06,1.09
B|Skirt|Skirt|0,0.05,-2.19|0,0,0|4.8,0.1,0.03
B|Skirt|Skirt|0,0.05,2.19|0,0,0|4.8,0.1,0.03
B|Skirt|Skirt|-2.39,0.05,0|0,0,0|0.03,0.1,4.4
B|Skirt|Skirt|2.39,0.05,0.7|0,0,0|0.03,0.1,3
B|WallLine|Skirt|0,1.25,2.195|0,0,0|4.8,0.035,0.015
B|WallLine|Skirt|0,1.25,-2.195|0,0,0|4.8,0.035,0.015
B|WallLine|Skirt|2.395,1.25,0.7|0,0,0|0.015,0.035,3
B|BedFrame|BedGrey|-0.4,0.36,1.1|0,0,0|0.96,0.1,2.06
B|Mattress|Sheet|-0.4,0.51,1.1|0,0,0|0.92,0.2,2
B|BedHead|Wood|-0.4,0.78,2.14|0,0,0|0.98,0.72,0.05
B|BedFoot|Wood|-0.4,0.62,0.06|0,0,0|0.98,0.5,0.05
C|BedLeg|Metal|-0.8,0.2,0.2|0,0,0|0.05,0.12,0.05
C|BedWheel|Dark|-0.8,0.06,0.2|0,0,90|0.12,0.025,0.12
C|BedLeg|Metal|-0.8,0.2,2|0,0,0|0.05,0.12,0.05
C|BedWheel|Dark|-0.8,0.06,2|0,0,90|0.12,0.025,0.12
C|BedLeg|Metal|0,0.2,0.2|0,0,0|0.05,0.12,0.05
C|BedWheel|Dark|0,0.06,0.2|0,0,90|0.12,0.025,0.12
C|BedLeg|Metal|0,0.2,2|0,0,0|0.05,0.12,0.05
C|BedWheel|Dark|0,0.06,2|0,0,90|0.12,0.025,0.12
C|Rail|Metal|-0.9,0.72,1.25|90,0,0|0.025,0.4,0.025
C|Rail|Metal|-0.9,0.86,1.25|90,0,0|0.025,0.4,0.025
C|Rail|Metal|-0.9,0.64,0.87|0,0,0|0.025,0.23,0.025
C|Rail|Metal|-0.9,0.64,1.25|0,0,0|0.025,0.23,0.025
C|Rail|Metal|-0.9,0.64,1.63|0,0,0|0.025,0.23,0.025
C|Rail|Metal|0.1,0.72,1.25|90,0,0|0.025,0.4,0.025
C|Rail|Metal|0.1,0.86,1.25|90,0,0|0.025,0.4,0.025
C|Rail|Metal|0.1,0.64,0.87|0,0,0|0.025,0.23,0.025
C|Rail|Metal|0.1,0.64,1.25|0,0,0|0.025,0.23,0.025
C|Rail|Metal|0.1,0.64,1.63|0,0,0|0.025,0.23,0.025
B|Pillow|White|-0.4,0.67,1.85|-14,0,0|0.62,0.13,0.4
K|Blanket|Blanket|-0.4,0.61,0.76|0,0,0|1.1,0.46,1.4
Q|Chart|Clipboard|-0.4,0.64,0.028|0,0,0|0.22,0.3,1
C|IVPole|Metal|-1.18,1,1.75|0,0,0|0.025,0.975,0.025
B|IVTop|Metal|-1.18,1.95,1.75|0,0,0|0.3,0.02,0.02
B|IVFoot|Metal|-1.18,0.05,1.88|0,0,0|0.03,0.03,0.28
B|IVFoot|Metal|-1.0564,0.05,1.7902|0,72,0|0.03,0.03,0.28
B|IVFoot|Metal|-1.1036,0.05,1.6448|0,144,0|0.03,0.03,0.28
B|IVFoot|Metal|-1.2564,0.05,1.6448|0,216,0|0.03,0.03,0.28
B|IVFoot|Metal|-1.3036,0.05,1.7902|0,288,0|0.03,0.03,0.28
B|IVBag|Drip|-1.07,1.78,1.75|0,0,0|0.12,0.22,0.04
B|IVBag|Drip|-1.29,1.78,1.75|0,0,0|0.12,0.22,0.04
C|IVTube|Drip|-1.03,1.28,1.72|0,0,10|0.009,0.4,0.009
B|IVPump|White|-1.18,1.2,1.69|0,0,0|0.13,0.2,0.12
B|IVPumpScreen|ScreenGreen|-1.18,1.24,1.628|0,0,0|0.08,0.05,0.005
B|Cabinet|White|0.42,0.38,1.93|0,0,0|0.46,0.7,0.44
B|CabinetTop|Wood|0.42,0.745,1.93|0,0,0|0.5,0.03,0.48
B|Drawer|BedGrey|0.42,0.25,1.705|0,0,0|0.4,0.23,0.01
B|Knob|Metal|0.42,0.3,1.695|0,0,0|0.12,0.015,0.015
B|Drawer|BedGrey|0.42,0.52,1.705|0,0,0|0.4,0.23,0.01
B|Knob|Metal|0.42,0.57,1.695|0,0,0|0.12,0.015,0.015
C|Bottle|Drip|0.3,0.87,1.98|0,0,0|0.07,0.11,0.07
C|BottleCap|Blue|0.3,0.99,1.98|0,0,0|0.035,0.015,0.035
C|Glass|Drip|0.42,0.81,1.86|0,0,0|0.06,0.05,0.06
C|Vase|Blue|0.57,0.85,1.99|0,0,0|0.09,0.09,0.09
C|Stem|Green|0.585,0.98,1.99|0,0,0|0.008,0.09,0.008
S|Jasmine|Yellow|0.6,1.0738,1.99|0,0,0|0.05,0.045,0.05
C|Stem|Green|0.5563,0.98,2.0026|0,0,0|0.008,0.09,0.008
S|Jasmine|White|0.5426,1.1044,2.0151|0,0,0|0.05,0.045,0.05
C|Stem|Green|0.5719,0.98,1.9679|0,0,0|0.008,0.09,0.008
S|Jasmine|White|0.5739,1.087,1.9458|0,0,0|0.05,0.045,0.05
C|Stem|Green|0.5857,0.98,2.0105|0,0,0|0.008,0.09,0.008
S|Jasmine|Yellow|0.6014,1.1104,2.031|0,0,0|0.05,0.045,0.05
C|Stem|Green|0.5411,0.98,1.9849|0,0,0|0.008,0.09,0.008
S|Jasmine|White|0.5121,1.1126,1.9797|0,0,0|0.05,0.045,0.05
C|Stem|Green|0.5978,0.98,1.9723|0,0,0|0.008,0.09,0.008
S|Jasmine|White|0.6257,1.0566,1.9546|0,0,0|0.05,0.045,0.05
C|Stem|Green|0.5605,0.98,2.0253|0,0,0|0.008,0.09,0.008
S|Jasmine|Yellow|0.551,1.0513,2.0607|0,0,0|0.05,0.045,0.05
C|Stem|Green|0.5515,0.98,1.9543|0,0,0|0.008,0.09,0.008
S|Jasmine|White|0.533,1.1337,1.9186|0,0,0|0.05,0.045,0.05
C|Stem|Green|0.6111,0.98,2.005|0,0,0|0.008,0.09,0.008
S|Jasmine|White|0.6523,1.0759,2.0201|0,0,0|0.05,0.045,0.05
B|MonitorArm|Metal|-0.98,1.62,2.17|0,0,0|0.06,0.06,0.1
B|Monitor|White|-0.98,1.62,2.08|0,0,0|0.42,0.32,0.1
Q|MonitorScreen|Monitor|-0.98,1.63,2.028|0,0,0|0.37,0.26,1
B|WallUnit|White|-0.4,1.42,2.18|0,0,0|1.25,0.14,0.06
B|WallLamp|Lamp|-0.4,1.52,2.17|0,0,0|0.9,0.04,0.07
C|Gas|Green|-0.02,1.42,2.14|90,0,0|0.05,0.015,0.05
C|Gas|Blue|0.07,1.42,2.14|90,0,0|0.05,0.015,0.05
C|Gas|Yellow|0.16,1.42,2.14|90,0,0|0.05,0.015,0.05
B|Seat|SeatBlue|1.75,0.45,1.55|0,-120,0|0.46,0.06,0.44
B|SeatBack|SeatBlue|1.9492,0.78,1.665|-8,-120,0|0.46,0.42,0.05
C|ChairLeg|Metal|2.0145,0.21,1.4718|0,0,0|0.025,0.21,0.025
C|ChairLeg|Metal|1.6855,0.21,1.2818|0,0,0|0.025,0.21,0.025
C|ChairPost|Metal|2.0492,0.6,1.4918|0,0,0|0.025,0.2,0.025
C|ChairLeg|Metal|1.8145,0.21,1.8182|0,0,0|0.025,0.21,0.025
C|ChairLeg|Metal|1.4855,0.21,1.6282|0,0,0|0.025,0.21,0.025
C|ChairPost|Metal|1.8492,0.6,1.8382|0,0,0|0.025,0.2,0.025
B|Sink|White|-1,0.82,-2.02|0,0,0|0.5,0.14,0.36
B|SinkIn|BedGrey|-1,0.892,-2|0,0,0|0.38,0.005,0.24
C|Tap|Metal|-1,0.97,-2.13|0,0,0|0.025,0.08,0.025
B|Mirror|Mirror|-1,1.55,-2.19|0,0,0|0.45,0.6,0.015
B|Soap|White|-0.62,1.2,-2.14|0,0,0|0.1,0.2,0.1
B|Wardrobe|Wood|0.7,0.95,-2|0,0,0|0.9,1.9,0.36
B|WardrobeGap|Dark|0.7,0.95,-1.818|0,0,0|0.008,1.85,0.004
C|WardrobeHandle|Metal|0.65,1,-1.8|0,0,0|0.015,0.08,0.015
C|WardrobeHandle|Metal|0.75,1,-1.8|0,0,0|0.015,0.08,0.015
Q|Poster|Poster|2.392,1.65,0.35|0,90,0|0.5,0.7,1
C|Clock|White|1.35,2.2,2.18|90,0,0|0.3,0.015,0.3
B|ClockHand|Dark|1.35,2.25,2.16|0,0,0|0.012,0.1,0.005
B|ClockHand|Dark|1.39,2.2,2.16|0,0,0|0.08,0.012,0.005
B|CeilingLamp|Lamp|0,2.79,-0.9|0,0,0|1.15,0.03,0.3
B|CeilingLampEdge|White|0,2.795,-0.9|0,0,0|1.21,0.025,0.36
B|CeilingLamp|Lamp|0,2.79,1|0,0,0|1.15,0.03,0.3
B|CeilingLampEdge|White|0,2.795,1|0,0,0|1.21,0.025,0.36
B|CFloor|CFloor|3.6,-0.05,-2|0,0,0|2.2,0.1,10
B|CCeiling|Ceiling|3.6,2.7,-2|0,0,0|2.4,0.1,10.2
B|CWallR_low|WallLow|4.75,0.625,-2|0,0,0|0.1,1.25,10
B|CWallR_high|WallHigh|4.75,1.95,-2|0,0,0|0.1,1.4,10
B|CWallEnd_low|WallLow|3.6,0.625,3.05|0,0,0|2.4,1.25,0.1
B|CWallEnd_high|WallHigh|3.6,1.95,3.05|0,0,0|2.4,1.4,0.1
B|CWallL_low|WallLow|2.45,0.625,-4.6|0,0,0|0.1,1.25,4.8
B|CWallL_high|WallHigh|2.45,1.95,-4.6|0,0,0|0.1,1.4,4.8
B|CWallL2_low|WallLow|2.45,0.625,2.6|0,0,0|0.1,1.25,0.8
B|CWallL2_high|WallHigh|2.45,1.95,2.6|0,0,0|0.1,1.4,0.8
B|CWallFar1_low|WallLow|2.8,0.625,-7.05|0,0,0|0.7,1.25,0.1
B|CWallFar1_high|WallHigh|2.8,1.95,-7.05|0,0,0|0.7,1.4,0.1
B|CWallFar2_low|WallLow|4.4,0.625,-7.05|0,0,0|0.7,1.25,0.1
B|CWallFar2_high|WallHigh|4.4,1.95,-7.05|0,0,0|0.7,1.4,0.1
B|CWallFar3_low|WallLow|3.6,0.45,-7.05|0,0,0|1,0.9,0.1
B|CWallFar4_high|WallHigh|3.6,2.425,-7.05|0,0,0|1,0.45,0.1
Q|CWindow|Window|3.6,1.55,-7.09|0,180,0|1,1.3,1
B|WinFrame|White|3.1,1.55,-7.03|0,0,0|0.05,1.3,0.07
B|WinFrame|White|3.6,1.55,-7.03|0,0,0|0.05,1.3,0.07
B|WinFrame|White|4.1,1.55,-7.03|0,0,0|0.05,1.3,0.07
B|WinFrame|White|3.6,0.9,-7.03|0,0,0|1.05,0.05,0.07
B|WinFrame|White|3.6,2.2,-7.03|0,0,0|1.05,0.05,0.07
B|CDoor|Wood|2.505,1.05,-5.2|0,0,0|0.03,2.1,0.95
B|CDoorKick|Metal|2.505,0.15,-5.2|0,0,0|0.036,0.25,0.87
B|CDoorFrame|White|2.505,1.06,-5.7|0,0,0|0.06,2.14,0.05
B|CDoorFrame|White|2.505,1.06,-4.7|0,0,0|0.06,2.14,0.05
B|CDoorFrame|White|2.505,2.13,-5.2|0,0,0|0.06,0.06,1.05
C|CHandle|Metal|2.555,1.02,-4.82|90,0,0|0.022,0.07,0.022
B|CDoor|Wood|2.505,1.05,1.7|0,0,0|0.03,2.1,0.95
B|CDoorKick|Metal|2.505,0.15,1.7|0,0,0|0.036,0.25,0.87
B|CDoorFrame|White|2.505,1.06,1.2|0,0,0|0.06,2.14,0.05
B|CDoorFrame|White|2.505,1.06,2.2|0,0,0|0.06,2.14,0.05
B|CDoorFrame|White|2.505,2.13,1.7|0,0,0|0.06,0.06,1.05
C|CHandle|Metal|2.555,1.02,2.08|90,0,0|0.022,0.07,0.022
B|CDoor|Wood|4.695,1.05,-1|0,0,0|0.03,2.1,0.95
B|CDoorKick|Metal|4.695,0.15,-1|0,0,0|0.036,0.25,0.87
B|CDoorFrame|White|4.695,1.06,-1.5|0,0,0|0.06,2.14,0.05
B|CDoorFrame|White|4.695,1.06,-0.5|0,0,0|0.06,2.14,0.05
B|CDoorFrame|White|4.695,2.13,-1|0,0,0|0.06,0.06,1.05
C|CHandle|Metal|4.645,1.02,-0.62|90,0,0|0.022,0.07,0.022
B|CDoor|Wood|4.695,1.05,-4|0,0,0|0.03,2.1,0.95
B|CDoorKick|Metal|4.695,0.15,-4|0,0,0|0.036,0.25,0.87
B|CDoorFrame|White|4.695,1.06,-4.5|0,0,0|0.06,2.14,0.05
B|CDoorFrame|White|4.695,1.06,-3.5|0,0,0|0.06,2.14,0.05
B|CDoorFrame|White|4.695,2.13,-4|0,0,0|0.06,0.06,1.05
C|CHandle|Metal|4.645,1.02,-3.62|90,0,0|0.022,0.07,0.022
B|HandRail|Wood|2.54,0.92,-3.25|0,0,0|0.05,0.1,2.75
B|HandRail|Wood|2.54,0.92,0.45|0,0,0|0.05,0.1,1.3
B|HandRail|Wood|4.66,0.92,-2.5|0,0,0|0.05,0.1,1.8
B|HandRail|Wood|4.66,0.92,1.3|0,0,0|0.05,0.1,3.3
B|HandRail|Wood|4.66,0.92,-5.8|0,0,0|0.05,0.1,2.3
B|CSkirt|Skirt|2.515,0.05,-3.3|0,0,0|0.03,0.1,2.9
B|CSkirt|Skirt|2.515,0.05,0.4|0,0,0|0.03,0.1,1.7
B|CSkirt|Skirt|4.685,0.05,-2.5|0,0,0|0.03,0.1,2
B|CSkirt|Skirt|4.685,0.05,1.3|0,0,0|0.03,0.1,3.5
B|CSkirt|Skirt|4.685,0.05,-5.8|0,0,0|0.03,0.1,2.5
Q|Room12|Room12|2.508,1.6,-0.62|0,-90,0|0.2,0.2,1
Q|Notice|Notice|4.692,1.6,-2.45|0,90,0|0.9,0.6,1
Q|Exit|Exit|3.6,2.42,2.2|0,0,0|0.6,0.2,1
Q|Exit|Exit|3.6,2.42,2.23|0,180,0|0.6,0.2,1
C|ExitWire|Metal|3.38,2.6,2.215|0,0,0|0.008,0.09,0.008
C|ExitWire|Metal|3.82,2.6,2.215|0,0,0|0.008,0.09,0.008
B|BenchSeat|SeatBlue|4.42,0.45,0.6|0,0,0|0.44,0.05,0.48
B|BenchBack|SeatBlue|4.62,0.74,0.6|0,0,-8|0.05,0.4,0.48
B|BenchSeat|SeatBlue|4.42,0.45,1.12|0,0,0|0.44,0.05,0.48
B|BenchBack|SeatBlue|4.62,0.74,1.12|0,0,-8|0.05,0.4,0.48
B|BenchSeat|SeatBlue|4.42,0.45,1.64|0,0,0|0.44,0.05,0.48
B|BenchBack|SeatBlue|4.62,0.74,1.64|0,0,-8|0.05,0.4,0.48
B|BenchBar|Metal|4.44,0.39,1.12|0,0,0|0.06,0.05,1.6
B|BenchLeg|Metal|4.44,0.2,0.45|0,0,0|0.05,0.38,0.05
B|BenchFoot|Metal|4.44,0.02,0.45|0,0,0|0.4,0.03,0.05
B|BenchLeg|Metal|4.44,0.2,1.8|0,0,0|0.05,0.38,0.05
B|BenchFoot|Metal|4.44,0.02,1.8|0,0,0|0.4,0.03,0.05
C|Pot|White|4.4,0.19,-6.6|0,0,0|0.34,0.19,0.34
C|Soil|Dark|4.4,0.38,-6.6|0,0,0|0.3,0.005,0.3
B|Leaf|Green|4.4,0.72,-6.48|18,0,0|0.09,0.72,0.012
B|Leaf|Green|4.4771,0.77,-6.5081|18,40,0|0.09,0.72,0.012
B|Leaf|Green|4.5182,0.82,-6.5792|18,80,0|0.09,0.72,0.012
B|Leaf|Green|4.5039,0.72,-6.66|18,120,0|0.09,0.72,0.012
B|Leaf|Green|4.441,0.77,-6.7128|18,160,0|0.09,0.72,0.012
B|Leaf|Green|4.359,0.82,-6.7128|18,200,0|0.09,0.72,0.012
B|Leaf|Green|4.2961,0.72,-6.66|18,240,0|0.09,0.72,0.012
B|Leaf|Green|4.2818,0.77,-6.5792|18,280,0|0.09,0.72,0.012
B|Leaf|Green|4.3229,0.82,-6.5081|18,320,0|0.09,0.72,0.012
B|CLamp|Lamp|3.6,2.638,-5.6|0,0,0|0.35,0.03,1.1
B|CLampEdge|White|3.6,2.645,-5.6|0,0,0|0.41,0.025,1.16
B|CLamp|Lamp|3.6,2.638,-3|0,0,0|0.35,0.03,1.1
B|CLampEdge|White|3.6,2.645,-3|0,0,0|0.41,0.025,1.16
B|CLamp|Lamp|3.6,2.638,-0.4|0,0,0|0.35,0.03,1.1
B|CLampEdge|White|3.6,2.645,-0.4|0,0,0|0.41,0.025,1.16
B|CLamp|Lamp|3.6,2.638,2|0,0,0|0.35,0.03,1.1
B|CLampEdge|White|3.6,2.645,2|0,0,0|0.41,0.025,1.16";

    const string Lights = @"
Lamp_Room1|-0.3,2.45,0.9|5.5|1.5|FFF4E2
Lamp_Room2|0.6,2.45,-0.9|5|1.0|FFF4E2
Lamp_Window|-1.95,1.7,0.9|4|1.3|DCEBFF
Lamp_Corr1|3.6,2.3,-2.6|5|1.5|F2F8FF
Lamp_Corr2|3.6,2.3,1|4.5|1.1|F2F8FF
Lamp_Corr3|3.6,2.3,-5.8|4.5|1.1|F2F8FF";

    const string Spots = @"
Spot_Father|-0.4,0.63,1|0.00
Spot_Skander|0.62,0,0.95|-50.19
Spot_Eya|-1.5,0,-0.15|41.63
Spot_Skander_Corridor|3.8,0,-3.05|-30.58
Spot_Eya_Corridor|3.15,0,-1.95|149.42";

    // name | lines spoken | camera start | looks at | camera end | looks at
    const string Shots = @"
Wide_Room|2|2.15,1.85,-1.95|-0.5,0.95,1|1.75,1.7,-1.35|-0.5,0.95,1.1
Father_1|1|0.45,1.3,1.15|-0.4,0.86,1.78|0.35,1.25,1.25|-0.4,0.86,1.78
Skander_1|1|-1.05,1.3,1.75|0.62,1.5,0.95|-0.95,1.32,1.7|0.62,1.5,0.95
Father_Eya|2|1,1.4,2.05|-1,1.05,0.55|0.92,1.36,1.98|-1.05,1.08,0.45
Father_2|1|0.4,1.3,1.3|-0.4,0.86,1.78|0.25,1.2,1.4|-0.4,0.86,1.78
Skander_2|1|-0.75,1.35,1.65|0.62,1.6,0.95|-0.62,1.38,1.6|0.62,1.6,0.95
Father_3|1|0.25,1.25,1.5|-0.4,0.86,1.78|0.08,1.15,1.58|-0.4,0.86,1.78
Skander_3|1|-0.55,1.4,1.55|0.62,1.6,0.95|-0.42,1.42,1.5|0.62,1.6,0.95
Wide_Eya_side|2|-2,1.75,-1.8|0.1,1.05,1.3|-1.75,1.7,-1.75|0.1,1.05,1.3
Father_4|1|0.3,1.25,1.25|-0.4,0.86,1.78|0.5,1.35,1.1|-0.4,0.86,1.78
Behind_bed|1|-0.75,1.55,2.08|0.75,1.2,0.1|-0.75,1.6,2.08|0.75,1.2,0.1
Corridor_wide|2|4.35,1.7,0.9|3.4,1.3,-2.5|4.2,1.65,0.2|3.4,1.3,-2.5
Eya_1|1|4,1.62,-2.75|3.15,1.52,-1.95|3.92,1.6,-2.68|3.15,1.52,-1.95
Skander_4|1|2.85,1.6,-2.2|3.8,1.6,-3.05|2.93,1.6,-2.28|3.8,1.6,-3.05
Eya_2|1|4.52,1.66,-3.3|3.3,1.42,-2.2|4.45,1.64,-3.2|3.3,1.42,-2.15
Skander_5|1|2.95,1.6,-2.3|3.8,1.6,-3.05|3.03,1.6,-2.38|3.8,1.6,-3.05
Eya_3|1|3.9,1.6,-2.6|3.15,1.52,-1.95|3.72,1.57,-2.45|3.15,1.52,-1.95
Corridor_end|1|3.45,1.55,-5.2|3.5,1.25,-2|3.5,1.6,-6.5|3.5,1.25,-2";

    // name | colour | smoothness | metallic | texture | tiling | glow
    const string Mats = @"
Floor|FFFFFF|0.35|0|floor|6,5.5|0
CFloor|FFFFFF|0.4|0|floor|2.75,12.5|0
Ceiling|F1F1EC|0.05|0||1,1|0
WallLow|9CC4C2|0.25|0||1,1|0
WallHigh|EFEDE4|0.08|0||1,1|0
Skirt|5E8C8C|0.2|0||1,1|0
White|ECEEEC|0.35|0||1,1|0
Metal|B4B9BD|0.6|0.6||1,1|0
Wood|B98F62|0.3|0||1,1|0
BedGrey|B9C1C6|0.3|0||1,1|0
Sheet|F3F5F5|0.05|0||1,1|0
Blanket|5F93B4|0.04|0||1,1|0
Dark|2B2E31|0.3|0||1,1|0
Curtain|8FB9C9|0.05|0||1,1|0
Drip|DCEBF0|0.75|0||1,1|0
Blue|3C78B4|0.4|0||1,1|0
Green|4E8C4A|0.2|0||1,1|0
Yellow|F0C94A|0.2|0||1,1|0
SeatBlue|3F6F9B|0.3|0||1,1|0
Mirror|A9BCC4|0.9|0.7||1,1|0
Lamp|FFFDF5|0|0||1,1|1.6
ScreenGreen|63FF8C|0|0||1,1|1
Window|FFFFFF|0|0|window|1,1|1
Monitor|FFFFFF|0|0|monitor|1,1|1
Clipboard|FFFFFF|0.1|0|clipboard|1,1|0
Poster|FFFFFF|0.1|0|poster|1,1|0
Room12|FFFFFF|0.2|0|room12|1,1|0
Notice|FFFFFF|0.1|0|notice|1,1|0
Exit|FFFFFF|0|0|exit|1,1|1
Sign|FFFFFF|0.2|0|sign|1,1|0";

    const string Lines = @"
M3_04|Eya|Good morning. Si Abdelaziz is awake, just don't stay too long.
M3_05|Skander|...Morning.
M3_06|Si Abdelaziz|Skander...? Come in, son, come in.
M3_07|Skander|How are you today, Dad?
M3_08|Si Abdelaziz|Alright, thank God... Eya here takes good care of me.
M3_09|Eya|Just doing my job, Si Abdelaziz. Take your time, I'm still finishing up here.
M3_10|Si Abdelaziz|Skander... what's that smell of petrol on your clothes?
M3_11|Skander|...Work, Dad. Helping Kouki at the garage.
M3_12|Si Abdelaziz|You smell of petrol and lies, my son. Like your uncle.
M3_13|Skander|I'm not like him, Dad.
M3_14|Si Abdelaziz|I hope so, son... I hope so. Tell me, did you sleep alright last night?
M3_15|Skander|Yeah, I slept. You take care of yourself.
M3_16|Si Abdelaziz|Don't worry about me... and eat on time, you look worn out.
M3_17|Skander|Okay, Dad. I'll come back this evening.
M3_18|Eya|Wait a second.
M3_19|Skander|...Is something wrong?
M3_20|Eya|You're the driver from that night.
M3_21|Skander|And you're the nurse who tells people to drive slowly.
M3_22|Eya|I didn't ask you then, and I'm not going to ask you today. But your father... he asks for you all the time.
M3_23|Skander|I know. I come to see him every day.
M3_24|Eya|This treatment won't wait, Skander. It has to start as soon as possible.
M3_25|Skander|I know. Thank you, Eya.";
}
