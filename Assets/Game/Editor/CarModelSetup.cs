using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// RacerTN > Car Model Setup
/// Puts the new car model (Car_Body.obj + Car_Wheel.obj in Assets/Game/Models/Car) on your car:
///   - makes the materials (paint, glass shine, glowing lights)
///   - adds the body under the car and a wheel under each wheel's "Visual"
///   - can move the WheelColliders so the physics wheels sit exactly in the model's wheel arches
///   - can hide the old car parts and fit the body box collider
///   - can move CarLights' headlight/tail light positions to the model's lamps
/// Everything is undoable (Ctrl+Z).
/// </summary>
public class CarModelSetup : EditorWindow
{
    const string Folder = "Assets/Game/Models/Car";

    // Sizes of the model (metres). Origin = on the ground, halfway between the axles.
    const bool UseClearCoat = false;     // set to true to try the clear-coat paint again
    const float WheelRadius = 0.38f;     // tyre size
    const float ArchCenterY = 0.4206f;   // wheel centre height in the model (middle of the wheel arch)
    const float WheelX = 0.82f;       // left/right distance of each wheel centre
    const float AxleZ = 1.4319f;      // front axle at +AxleZ, rear axle at -AxleZ
    static readonly Vector3 HeadLamp = new Vector3(0.70f, 0.75f, 2.05f);
    static readonly Vector3 TailLamp = new Vector3(0.75f, 0.95f, -2.30f);

    GameObject car;
    bool moveColliders = true;
    bool fitBodyCollider = true;
    bool setLights = true;
    readonly List<Renderer> oldParts = new List<Renderer>();
    readonly List<bool> hideOld = new List<bool>();
    Vector2 scroll;

    [MenuItem("RacerTN/Car Model Setup")]
    static void Open()
    {
        var w = GetWindow<CarModelSetup>("Car Model Setup");
        w.minSize = new Vector2(380, 420);
        if (Selection.activeGameObject != null && Selection.activeGameObject.GetComponentInParent<CarController>() != null)
            w.SetCar(Selection.activeGameObject.GetComponentInParent<CarController>().gameObject);
    }

    void SetCar(GameObject g)
    {
        car = g;
        oldParts.Clear();
        hideOld.Clear();
        if (car == null) return;
        foreach (var r in car.GetComponentsInChildren<Renderer>(true))
        {
            if (IsNewModel(r.transform)) continue;
            oldParts.Add(r);
            string n = r.name.ToLower();
            bool keep = n.Contains("map") || n.Contains("icon") || n.Contains("marker") || n.Contains("arrow") || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer;
            hideOld.Add(!keep && r.enabled);
        }
    }

    static bool IsNewModel(Transform t)
    {
        for (; t != null; t = t.parent)
            if (t.name == "Car Model" || t.name == "Wheel Model") return true;
        return false;
    }

    void OnGUI()
    {
        EditorGUILayout.HelpBox("1. Put Car_Body.obj, Car_Wheel.obj and the 4 T_Car_ pictures in " + Folder + "\n" +
                                "2. Drag your car (the object with CarController) below\n" +
                                "3. Press Set Up", MessageType.Info);

        var newCar = (GameObject)EditorGUILayout.ObjectField("Car", car, typeof(GameObject), true);
        if (newCar != car) SetCar(newCar);

        moveColliders = EditorGUILayout.ToggleLeft("Move the wheel colliders into the model's wheels (recommended)", moveColliders);
        fitBodyCollider = EditorGUILayout.ToggleLeft("Fit the car's Box Collider to the new body", fitBodyCollider);
        setLights = EditorGUILayout.ToggleLeft("Move CarLights to the model's lamps (and turn off the lamp boxes)", setLights);

        if (car != null && oldParts.Count > 0)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Hide these old parts:", EditorStyles.boldLabel);
            scroll = EditorGUILayout.BeginScrollView(scroll, GUILayout.MaxHeight(160));
            for (int i = 0; i < oldParts.Count; i++)
                if (oldParts[i] != null)
                    hideOld[i] = EditorGUILayout.ToggleLeft(Path(oldParts[i].transform), hideOld[i]);
            EditorGUILayout.EndScrollView();
        }

        EditorGUILayout.Space();
        GUI.enabled = car != null && car.GetComponent<CarController>() != null;
        if (GUILayout.Button("Set Up", GUILayout.Height(32))) SetUp();
        GUI.enabled = true;
        if (car != null && car.GetComponent<CarController>() == null)
            EditorGUILayout.HelpBox("Pick the object that has the CarController on it.", MessageType.Warning);
    }

    string Path(Transform t)
    {
        string p = t.name;
        while (t.parent != null && t.parent != car.transform) { t = t.parent; p = t.name + "/" + p; }
        return p;
    }

    void SetUp()
    {
        var bodyAsset = AssetDatabase.LoadAssetAtPath<GameObject>(Folder + "/Car_Body.obj");
        var wheelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(Folder + "/Car_Wheel.obj");
        if (bodyAsset == null || wheelAsset == null)
        {
            EditorUtility.DisplayDialog("Car Model Setup", "Can't find Car_Body.obj and Car_Wheel.obj in " + Folder + ".", "OK");
            return;
        }
        KeepModelNormals("Car_Body");
        FixTextureImport("T_Car_Body", true);
        FixTextureImport("T_Car_Body_Emission", true);
        FixTextureImport("T_Car_Body_MetalSmooth", false);
        FixTextureImport("T_Car_Body_ClearCoat", false);
        MakeNormalMap("T_Car_Body_Normal");
        FixTextureImport("T_Car_Wheel", true, false);
        FixTextureImport("T_Car_Wheel_MetalSmooth", false, false);
        FixTextureImport("T_Car_Body_Mask", false);
        FixTextureImport("T_Car_Wheel_Mask", false, false);
        Material bodyMat = BodyMaterial();
        Material wheelMat = WheelMaterial();

        Undo.RegisterFullObjectHierarchyUndo(car, "Car Model Setup");
        Transform root = car.transform;
        var controller = car.GetComponent<CarController>();
        var so = new SerializedObject(controller);
        var wheels = so.FindProperty("wheels");
        float sd = so.FindProperty("suspensionDistance").floatValue;

        // --- where the model goes: centred on the current wheels, standing on the ground under them ---
        var cols = new List<WheelCollider>();
        for (int i = 0; i < wheels.arraySize; i++)
        {
            var c = wheels.GetArrayElementAtIndex(i).FindPropertyRelative("collider").objectReferenceValue as WheelCollider;
            if (c != null) cols.Add(c);
        }
        Vector3 offset = Vector3.zero;
        if (cols.Count > 0)
        {
            Vector3 sum = Vector3.zero;
            float hub = 0f;
            foreach (var c in cols)
            {
                Vector3 lp = root.InverseTransformPoint(c.transform.TransformPoint(c.center));
                sum += lp;
                hub += lp.y - c.suspensionDistance * (1f - c.suspensionSpring.targetPosition);
            }
            Vector3 mid = sum / cols.Count;
            hub /= cols.Count;
            offset = new Vector3(mid.x, hub - ArchCenterY, mid.z);
        }

        // --- hide old parts ---
        for (int i = 0; i < oldParts.Count; i++)
            if (oldParts[i] != null && hideOld[i]) { Undo.RecordObject(oldParts[i], "hide"); oldParts[i].enabled = false; }

        // --- body ---
        var old = root.Find("Car Model");
        if (old != null) Undo.DestroyObjectImmediate(old.gameObject);
        var body = (GameObject)PrefabUtility.InstantiatePrefab(bodyAsset);
        Undo.RegisterCreatedObjectUndo(body, "body");
        body.name = "Car Model";
        body.transform.SetParent(root, false);
        body.transform.localPosition = offset;
        body.transform.localRotation = Quaternion.identity;
        body.transform.localScale = Vector3.one;
        foreach (var r in body.GetComponentsInChildren<MeshRenderer>()) r.sharedMaterial = bodyMat;

        // --- wheels ---
        for (int i = 0; i < wheels.arraySize; i++)
        {
            var e = wheels.GetArrayElementAtIndex(i);
            var c = e.FindPropertyRelative("collider").objectReferenceValue as WheelCollider;
            var visual = e.FindPropertyRelative("visual").objectReferenceValue as Transform;
            if (c == null) continue;
            Vector3 lp = root.InverseTransformPoint(c.transform.position);
            bool left = lp.x < offset.x;
            bool front = lp.z > offset.z;

            if (moveColliders)
            {
                Undo.RecordObject(c.transform, "move wheel");
                Undo.RecordObject(c, "wheel radius");
                float travel = (controller != null && so.FindProperty("applyTuning").boolValue) ? sd * 0.5f
                             : c.suspensionDistance * (1f - c.suspensionSpring.targetPosition);
                Vector3 want = offset + new Vector3(left ? -WheelX : WheelX, ArchCenterY + travel, front ? AxleZ : -AxleZ);
                c.center = Vector3.zero;
                c.transform.position = root.TransformPoint(want);
                c.radius = WheelRadius;
            }

            if (visual == null)
            {
                Debug.LogWarning("Car Model Setup: wheel " + c.name + " has no Visual, so it gets no wheel model.");
                continue;
            }
            var oldW = visual.Find("Wheel Model");
            if (oldW != null) Undo.DestroyObjectImmediate(oldW.gameObject);
            var wheel = (GameObject)PrefabUtility.InstantiatePrefab(wheelAsset);
            Undo.RegisterCreatedObjectUndo(wheel, "wheel");
            wheel.name = "Wheel Model";
            wheel.transform.SetParent(visual, false);
            wheel.transform.localPosition = Vector3.zero;
            wheel.transform.localRotation = left ? Quaternion.Euler(0f, 180f, 0f) : Quaternion.identity;   // rim faces outward
            wheel.transform.localScale = Vector3.one;
            foreach (var r in wheel.GetComponentsInChildren<MeshRenderer>()) r.sharedMaterial = wheelMat;
            // so it looks right in the Scene view before you press Play
            visual.position = c.transform.position - c.transform.up * (moveColliders ? sd * 0.5f : 0f);
        }

        // --- body collider ---
        if (fitBodyCollider)
        {
            var box = car.GetComponent<BoxCollider>();
            if (box != null)
            {
                Undo.RecordObject(box, "fit collider");
                box.center = offset + new Vector3(0f, 0.85f, -0.04f);
                box.size = new Vector3(1.86f, 1.0f, 4.62f);
            }
        }

        // --- lights ---
        if (setLights)
        {
            var lights = car.GetComponent<CarLights>();
            if (lights != null)
            {
                var ls = new SerializedObject(lights);
                ls.FindProperty("headOffset").vector3Value = offset + HeadLamp;
                ls.FindProperty("tailOffset").vector3Value = offset + TailLamp;
                ls.FindProperty("createLampBoxes").boolValue = false;
                ls.ApplyModifiedProperties();
            }
        }

        // --- look controls ---
        var paint = car.GetComponent<CarPaint>();
        if (paint == null) paint = Undo.AddComponent<CarPaint>(car);
        Undo.RecordObject(paint, "car paint");
        paint.bodyRenderers = null;      // find the new body and wheels
        paint.wheelRenderers = null;
        paint.Apply();
        EditorUtility.SetDirty(paint);

        EditorUtility.SetDirty(car);
        Selection.activeGameObject = car;
        SetCar(car);
        Debug.Log("Car Model Setup: done. Body at " + offset + ". Press Play and drive!");
    }

    // The body file carries extra-smooth shading directions: make sure Unity uses them instead of making its own.
    static void KeepModelNormals(string name)
    {
        var mi = AssetImporter.GetAtPath(Folder + "/" + name + ".obj") as ModelImporter;
        if (mi == null) return;
        if (mi.importNormals != ModelImporterNormals.Import)
        {
            mi.importNormals = ModelImporterNormals.Import;
            mi.SaveAndReimport();
        }
    }

    static void MakeNormalMap(string name)
    {
        var ti = AssetImporter.GetAtPath(Folder + "/" + name + ".png") as TextureImporter;
        if (ti == null) return;
        if (ti.textureType != TextureImporterType.NormalMap || ti.maxTextureSize != 2048)
        {
            ti.textureType = TextureImporterType.NormalMap;
            ti.maxTextureSize = 2048;
            ti.SaveAndReimport();
        }
    }

    static void FixTextureImport(string name, bool srgb, bool mips = true)
    {
        var ti = AssetImporter.GetAtPath(Folder + "/" + name + ".png") as TextureImporter;
        if (ti == null) return;
        bool changed = ti.sRGBTexture != srgb || ti.maxTextureSize != 2048 || ti.mipmapEnabled != mips;
        ti.sRGBTexture = srgb;
        ti.maxTextureSize = 2048;
        ti.mipmapEnabled = mips;   // the wheel's small colour chart must not blur at a distance
        ti.anisoLevel = 4;
        if (changed) ti.SaveAndReimport();
    }

    static Material MakeOrLoad(string name)
    {
        string path = Folder + "/" + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            var sh = Shader.Find("Universal Render Pipeline/Lit");
            m = new Material(sh);
            AssetDatabase.CreateAsset(m, path);
        }
        return m;
    }

    static Shader PaintShader() => Shader.Find("RacerTN/CarPaint");

    static Texture2D Tex(string name) => AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "/" + name + ".png");

    static Material BodyMaterial()
    {
        var m = MakeOrLoad("M_Car_Body");
        if (PaintShader() != null)
        {
            // paintable regions: the CarPaint component on the car sets colours and shine
            m.shader = PaintShader();
            m.SetTexture("_BaseMap", Tex("T_Car_Body"));
            m.SetTexture("_MaskMap", Tex("T_Car_Body_Mask"));
            m.SetTexture("_BumpMap", Tex("T_Car_Body_Normal"));
            m.SetTexture("_EmissionMap", Tex("T_Car_Body_Emission"));
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            EditorUtility.SetDirty(m);
            return m;
        }
        Debug.LogWarning("Car Model Setup: shader RacerTN/CarPaint not found (is CarPaint.shader in Assets/Shaders?). Using the normal Lit shader; CarPaint colours won't work.");
        // Complex Lit = Lit + a clear coat layer (the glossy varnish on car paint)
        // Clear coat is OFF by default: with only the sky to reflect, it made the whole car look milky/white.
        var complex = UseClearCoat ? Shader.Find("Universal Render Pipeline/Complex Lit") : null;
        m.shader = complex != null ? complex : Shader.Find("Universal Render Pipeline/Lit");
        if (complex != null)
        {
            m.SetFloat("_ClearCoat", 1f);
            m.SetFloat("_ClearCoatMask", 1f);
            m.SetFloat("_ClearCoatSmoothness", 0.78f);   // satin-gloss: shiny, but doesn't mirror every dent
            m.EnableKeyword("_CLEARCOAT");
            var cc = AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "/T_Car_Body_ClearCoat.png");
            if (cc != null) { m.SetTexture("_ClearCoatMap", cc); m.EnableKeyword("_CLEARCOATMAP"); }
        }
        else
        {
            m.DisableKeyword("_CLEARCOAT");
            m.DisableKeyword("_CLEARCOATMAP");
        }
        m.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "/T_Car_Body.png"));
        m.SetColor("_BaseColor", Color.white);
        var ms = AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "/T_Car_Body_MetalSmooth.png");
        m.SetTexture("_MetallicGlossMap", ms);
        if (ms != null) m.EnableKeyword("_METALLICSPECGLOSSMAP");
        m.SetFloat("_Smoothness", 1f);                  // the picture's alpha decides the shine
        m.SetFloat("_SmoothnessTextureChannel", 0f);    // alpha of the metallic picture
        // small details: panel gaps, door handles, grille, trims
        var nm = AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "/T_Car_Body_Normal.png");
        m.SetTexture("_BumpMap", nm);
        m.SetFloat("_BumpScale", 1f);
        if (nm != null) m.EnableKeyword("_NORMALMAP");
        m.SetTexture("_EmissionMap", AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "/T_Car_Body_Emission.png"));
        m.SetColor("_EmissionColor", Color.white * 2.4f);   // headlights clearly glow, tail bar a bit softer
        m.EnableKeyword("_EMISSION");
        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        EditorUtility.SetDirty(m);
        return m;
    }

    static Material WheelMaterial()
    {
        var m = MakeOrLoad("M_Car_Wheel");
        if (PaintShader() != null)
        {
            // same paint shader: its "paint" region is the rim, its "trim" region is the tyre
            m.shader = PaintShader();
            m.SetTexture("_BaseMap", Tex("T_Car_Wheel"));
            m.SetTexture("_MaskMap", Tex("T_Car_Wheel_Mask"));
            m.SetTexture("_BumpMap", null);
            m.SetTexture("_EmissionMap", null);
            m.SetFloat("_BumpScale", 0f);
            m.SetFloat("_HeadGlow", 0f);
            m.SetFloat("_TailGlow", 0f);
            m.SetFloat("_ArchRadius", 0f);
            EditorUtility.SetDirty(m);
            return m;
        }
        m.shader = Shader.Find("Universal Render Pipeline/Lit");
        m.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "/T_Car_Wheel.png"));
        m.SetColor("_BaseColor", Color.white);
        var ms = AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "/T_Car_Wheel_MetalSmooth.png");
        m.SetTexture("_MetallicGlossMap", ms);
        if (ms != null) m.EnableKeyword("_METALLICSPECGLOSSMAP");
        m.SetFloat("_Smoothness", 1f);               // rubber dull, gunmetal shiny: comes from the picture
        m.SetFloat("_SmoothnessTextureChannel", 0f);
        EditorUtility.SetDirty(m);
        return m;
    }
}
