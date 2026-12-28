using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

// RacerTN > Set Up Car
// One tool for every car made from a TRELLIS model. A car folder holds:
//   <Id>.car.json          the car's numbers (size, wheel spots, light spots, colours) - made by Claude
//   <Id>_Body.obj / <Id>_Wheel.obj and the T_<Id>_... pictures
//   <Id>_Glass.obj, <Id>_Caliper.obj   only if the car has them: see-through windows, brake calipers
// Pick the folder, choose what the car is for, click Build.
//   Parked   : a new car that stands still (story cars). Light on the frame rate.
//   Drivable : put the new look on a car you can drive (select a copy of your car first).
//   Police   : put the new look on a police car (select a police car in the scene first). Adds the flashing light bar.
public class SetUpCar : EditorWindow
{
    [System.Serializable]
    class CarProfile
    {
        public string id, displayName, role;
        public float length, wheelRadius, wheelWidth, wheelX, frontAxleZ, rearAxleZ;
        public float archRadius, archInnerX, roofLowestY;
        public float[] headLamp, tailLamp, colliderCenter, colliderSize;
        public float mass;
        public float[] paintColor, rimColor;
        public float paintMetallic, paintShine, paintVariation, rimMetallic, rimShine;
        public float headlightGlow, tailLightGlow;
        public float surfaceDetail;                     // 0 = not set (keep the slider as it is)
        public float[] hazardFront, hazardRear;
        public float[] lightBarCenter, lightBarSize;   // police
        public float[] roofLights;                     // x,y,z per lamp (4x4)
        public bool detailedWheel;                     // the wheel has a real picture (needs mip maps, or it flickers)
    }

    enum Role { Parked, Drivable, Police }

    DefaultAsset folder;
    Role role = Role.Parked;
    bool hazards = false;
    GameObject target;
    bool moveColliders = true;

    [MenuItem("RacerTN/Set Up Car")]
    static void Open() => GetWindow<SetUpCar>("Set Up Car");

    void OnSelectionChange() { Repaint(); }

    void OnGUI()
    {
        EditorGUILayout.HelpBox("1. Pick the car's folder (the one with the .car.json file).\n2. Choose what the car is for.\n3. Click Build.",
                                MessageType.Info);
        folder = (DefaultAsset)EditorGUILayout.ObjectField("Car folder", folder, typeof(DefaultAsset), false);
        role = (Role)EditorGUILayout.EnumPopup("Car is for", role);

        if (role == Role.Parked)
        {
            hazards = EditorGUILayout.Toggle(new GUIContent("Hazard lights blinking", "Orange corner lights that blink (a broken-down car)."), hazards);
            EditorGUILayout.HelpBox("Builds a new car in front of the Scene view and saves a prefab in the folder.", MessageType.None);
        }
        else
        {
            if (Selection.activeGameObject != null && Selection.activeGameObject.GetComponent<CarController>() != null)
                target = Selection.activeGameObject;
            target = (GameObject)EditorGUILayout.ObjectField("Car to change", target, typeof(GameObject), true);
            moveColliders = EditorGUILayout.Toggle(new GUIContent("Move wheel colliders", "Put the physics wheels where the new model's wheels are, with the new size."), moveColliders);
            EditorGUILayout.HelpBox(role == Role.Drivable
                ? "Select a COPY of your car in the scene (Ctrl+D on your car, rename it). Its look changes to this car; a prefab is saved in the folder."
                : "Drag your police prefab into the scene and select it. Its look changes to this car (with a flashing light bar); a prefab is saved in the folder. Then put that prefab in PoliceDirector's 'Police Prefab'.",
                MessageType.None);
            if (target != null && target.GetComponent<CarController>() == null)
                EditorGUILayout.HelpBox("This object has no CarController.", MessageType.Error);
        }

        bool ok = folder != null && (role == Role.Parked || (target != null && target.GetComponent<CarController>() != null));
        GUI.enabled = ok;
        if (GUILayout.Button("Build", GUILayout.Height(32))) Build();
        GUI.enabled = true;
    }

    // ================================================================ build

    void Build()
    {
        string dir = AssetDatabase.GetAssetPath(folder);
        if (!AssetDatabase.IsValidFolder(dir)) { Fail("Pick a folder, not a file."); return; }
        string[] jsons = Directory.GetFiles(dir, "*.car.json");
        if (jsons.Length == 0) { Fail("No .car.json file in " + dir + "."); return; }
        var p = JsonUtility.FromJson<CarProfile>(File.ReadAllText(jsons[0]));

        if (!Prepare(dir, p, out var bodyAsset, out var wheelAsset, out var bodyMat, out var wheelMat)) return;

        if (role == Role.Parked) BuildParked(dir, p, bodyAsset, wheelAsset, bodyMat, wheelMat);
        else ApplyToCar(target, dir, p, bodyAsset, wheelAsset, bodyMat, wheelMat, role == Role.Police);
    }

    bool Prepare(string dir, CarProfile p, out GameObject bodyAsset, out GameObject wheelAsset, out Material bodyMat, out Material wheelMat)
    {
        string id = p.id;
        string bodyPath = $"{dir}/{id}_Body.obj", wheelPath = $"{dir}/{id}_Wheel.obj";
        FixModel(bodyPath); FixModel(wheelPath);
        FixTex($"{dir}/T_{id}_Body.png", true, true);
        FixTex($"{dir}/T_{id}_Body_Emission.png", true, true);
        FixTex($"{dir}/T_{id}_Body_Mask.png", false, true);
        FixNormal($"{dir}/T_{id}_Body_Normal.png");
        FixTex($"{dir}/T_{id}_Wheel.png", true, p.detailedWheel);
        FixTex($"{dir}/T_{id}_Wheel_Mask.png", false, p.detailedWheel);
        FixTex($"{dir}/T_{id}_Wheel_MetalSmooth.png", false, false);
        bodyAsset = AssetDatabase.LoadAssetAtPath<GameObject>(bodyPath);
        wheelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(wheelPath);
        bodyMat = wheelMat = null;
        if (bodyAsset == null || wheelAsset == null) { Fail($"Can't find {id}_Body.obj and {id}_Wheel.obj in {dir}."); return false; }
        bodyMat = BodyMaterial(dir, id);
        wheelMat = WheelMaterial(dir, id);
        return true;
    }

    // ---------------------------------------------------------------- parked

    void BuildParked(string dir, CarProfile p, GameObject bodyAsset, GameObject wheelAsset, Material bodyMat, Material wheelMat)
    {
        string id = p.id;
        var root = new GameObject(id);
        Undo.RegisterCreatedObjectUndo(root, "Set Up Car");

        AddBody(root.transform, Vector3.zero, bodyAsset, bodyMat);
        AddGlass(root.transform, dir, id);
        string[] names = { "Wheel FL", "Wheel FR", "Wheel RL", "Wheel RR" };
        for (int i = 0; i < 4; i++)
        {
            bool left = i % 2 == 0, front = i < 2;
            var holder = new GameObject(names[i]);
            holder.transform.SetParent(root.transform, false);
            holder.transform.localPosition = new Vector3(left ? -p.wheelX : p.wheelX, p.wheelRadius, front ? p.frontAxleZ : p.rearAxleZ);
            AddWheel(holder.transform, left, wheelAsset, wheelMat);
            AddCaliper(root.transform, holder.transform, left, dir, id);
        }

        var box = root.AddComponent<BoxCollider>();
        box.center = V3(p.colliderCenter);
        box.size = V3(p.colliderSize);

        SetPaint(root, p);
        if (hazards && p.hazardFront != null && p.hazardFront.Length == 3)
            AddHazards(root, dir, id, V3(p.hazardFront), V3(p.hazardRear));
        if (p.roofLights != null && p.roofLights.Length >= 3) AddRoofLights(root, dir, id, p, Vector3.zero);

        string prefabPath = $"{dir}/{id}.prefab";
        var prefab = PrefabUtility.SaveAsPrefabAssetAndConnect(root, prefabPath, InteractionMode.UserAction);
        var sv = SceneView.lastActiveSceneView;
        if (sv != null) root.transform.position = sv.pivot;
        Selection.activeGameObject = root;
        EditorGUIUtility.PingObject(prefab);
        Debug.Log($"Set Up Car: {p.displayName} built (Parked). Prefab: {prefabPath}");
    }

    // ---------------------------------------------------------------- drivable / police

    void ApplyToCar(GameObject car, string dir, CarProfile p, GameObject bodyAsset, GameObject wheelAsset, Material bodyMat, Material wheelMat, bool police)
    {
        var controller = car.GetComponent<CarController>();
        // a copy of a prefab can't lose its parts: make it a plain object first (it becomes this car's own prefab at the end)
        if (car.scene.IsValid() && PrefabUtility.IsPartOfPrefabInstance(car))
            PrefabUtility.UnpackPrefabInstance(PrefabUtility.GetOutermostPrefabInstanceRoot(car), PrefabUnpackMode.OutermostRoot, InteractionMode.UserAction);
        Undo.RegisterFullObjectHierarchyUndo(car, "Set Up Car");
        Transform root = car.transform;
        var so = new SerializedObject(controller);
        var wheels = so.FindProperty("wheels");
        var sdProp = so.FindProperty("suspensionDistance");
        var tuneProp = so.FindProperty("applyTuning");
        float sd = sdProp != null ? sdProp.floatValue : 0.25f;
        bool tuning = tuneProp != null && tuneProp.boolValue;

        // where the model goes: centred on the current wheels, standing on the ground under them
        var cols = new List<WheelCollider>();
        for (int i = 0; i < wheels.arraySize; i++)
        {
            var c = wheels.GetArrayElementAtIndex(i).FindPropertyRelative("collider").objectReferenceValue as WheelCollider;
            if (c != null) cols.Add(c);
        }
        Vector3 offset = Vector3.zero;
        if (cols.Count > 0)
        {
            Vector3 sum = Vector3.zero; float hub = 0f;
            foreach (var c in cols)
            {
                Vector3 lp = root.InverseTransformPoint(c.transform.TransformPoint(c.center));
                sum += lp;
                hub += lp.y - c.suspensionDistance * (1f - c.suspensionSpring.targetPosition);
            }
            Vector3 mid = sum / cols.Count; hub /= cols.Count;
            offset = new Vector3(mid.x, hub - p.wheelRadius, mid.z);
        }

        // old look: remove our earlier parts, switch off every other visible mesh
        foreach (string n in new[] { "Car Model", "Light Bar", "Roof Lights", "Hazards", "Caliper" })
            foreach (var t in FindAll(root, n)) Undo.DestroyObjectImmediate(t.gameObject);
        foreach (var t in FindAll(root, "Wheel Model")) Undo.DestroyObjectImmediate(t.gameObject);
        int hidden = 0;
        foreach (var r in car.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (!r.enabled) continue;
            Undo.RecordObject(r, "hide old look"); r.enabled = false; hidden++;
        }

        // body
        AddBody(root, offset, bodyAsset, bodyMat);
        AddGlass(root, dir, p.id);

        // wheels (colliders moved to the new wheel spots, visuals get the new wheel)
        for (int i = 0; i < wheels.arraySize; i++)
        {
            var e = wheels.GetArrayElementAtIndex(i);
            var c = e.FindPropertyRelative("collider").objectReferenceValue as WheelCollider;
            var visual = e.FindPropertyRelative("visual").objectReferenceValue as Transform;
            if (c == null) continue;
            Vector3 lp = root.InverseTransformPoint(c.transform.position);
            bool left = lp.x < offset.x, front = lp.z > offset.z;
            if (moveColliders)
            {
                Undo.RecordObject(c.transform, "move wheel"); Undo.RecordObject(c, "wheel radius");
                float travel = tuning ? sd * 0.5f : c.suspensionDistance * (1f - c.suspensionSpring.targetPosition);
                Vector3 want = offset + new Vector3(left ? -p.wheelX : p.wheelX, p.wheelRadius + travel, front ? p.frontAxleZ : p.rearAxleZ);
                c.center = Vector3.zero;
                c.transform.position = root.TransformPoint(want);
                c.radius = p.wheelRadius;
            }
            if (visual == null) { Debug.LogWarning("Set Up Car: wheel " + c.name + " has no Visual, so it gets no wheel model."); continue; }
            AddWheel(visual, left, wheelAsset, wheelMat);
            visual.position = c.transform.position - c.transform.up * (moveColliders ? sd * 0.5f : 0f);
            AddCaliper(root, visual, left, dir, p.id);
        }

        // body collider and weight
        var box = car.GetComponent<BoxCollider>();
        if (box == null) box = Undo.AddComponent<BoxCollider>(car);
        Undo.RecordObject(box, "fit collider");
        box.center = offset + V3(p.colliderCenter);
        box.size = V3(p.colliderSize);
        var rb = car.GetComponent<Rigidbody>();
        if (rb != null && p.mass > 0f) { Undo.RecordObject(rb, "mass"); rb.mass = p.mass; }

        // handling: weight, engine, tyres and suspension that belong to this car
        Undo.RecordObject(controller, "handling");
        controller.SetCarType(p.id);
        EditorUtility.SetDirty(controller);

        // headlights and tail lights
        var lights = car.GetComponent<CarLights>();
        if (lights != null)
        {
            var ls = new SerializedObject(lights);
            SetV(ls, "headOffset", offset + V3(p.headLamp));
            SetV(ls, "tailOffset", offset + V3(p.tailLamp));
            var lb = ls.FindProperty("createLampBoxes"); if (lb != null) lb.boolValue = false;
            ls.ApplyModifiedProperties();
        }

        SetPaint(car, p);
        if (police) AddLightBar(car, dir, p, offset);
        if (p.roofLights != null && p.roofLights.Length >= 3) AddRoofLights(car, dir, p.id, p, offset);

        // save as this car's prefab
        string prefabPath = $"{dir}/{p.id}.prefab";
        if (car.scene.IsValid())
        {
            var prefab = PrefabUtility.SaveAsPrefabAssetAndConnect(car, prefabPath, InteractionMode.UserAction);
            EditorGUIUtility.PingObject(prefab);
        }
        EditorUtility.SetDirty(car);
        Selection.activeGameObject = car;
        Debug.Log($"Set Up Car: {car.name} now looks like {p.displayName} ({(police ? "Police" : "Drivable")}). " +
                  $"{hidden} old meshes switched off. Prefab: {prefabPath}");
    }

    // ================================================================ parts

    static void AddBody(Transform parent, Vector3 at, GameObject asset, Material mat)
    {
        var body = (GameObject)PrefabUtility.InstantiatePrefab(asset);
        Undo.RegisterCreatedObjectUndo(body, "body");
        body.name = "Car Model";
        body.transform.SetParent(parent, false);
        body.transform.localPosition = at;
        body.transform.localRotation = Quaternion.identity;
        body.transform.localScale = Vector3.one;
        foreach (var r in body.GetComponentsInChildren<MeshRenderer>()) { r.sharedMaterial = mat; r.enabled = true; }
    }

    static void AddWheel(Transform parent, bool left, GameObject asset, Material mat)
    {
        var w = (GameObject)PrefabUtility.InstantiatePrefab(asset);
        Undo.RegisterCreatedObjectUndo(w, "wheel");
        w.name = "Wheel Model";
        w.transform.SetParent(parent, false);
        w.transform.localPosition = Vector3.zero;
        w.transform.localRotation = left ? Quaternion.Euler(0f, 180f, 0f) : Quaternion.identity;   // rim faces outward
        w.transform.localScale = Vector3.one;
        foreach (var r in w.GetComponentsInChildren<MeshRenderer>()) { r.sharedMaterial = mat; r.enabled = true; }
    }

    // See-through windows: a separate model inside "Car Model", so Car Paint tints it like the other windows.
    static void AddGlass(Transform car, string dir, string id)
    {
        string path = $"{dir}/{id}_Glass.obj";
        FixModel(path);
        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        Shader sh = Shader.Find("RacerTN/CarGlass");
        if (asset == null) return;                                       // this car has painted windows
        if (sh == null) { Debug.LogError("Set Up Car: CarGlass.shader is missing, so the car has no windows."); return; }
        var m = MakeOrLoad($"{dir}/M_{id}_Glass.mat");
        m.shader = sh;
        m.renderQueue = -1;                                              // use the shader's own place in line (after solid things)
        EditorUtility.SetDirty(m);

        Transform body = null;
        foreach (Transform t in car) if (t.name == "Car Model") body = t;
        var g = (GameObject)PrefabUtility.InstantiatePrefab(asset);
        Undo.RegisterCreatedObjectUndo(g, "glass");
        g.name = "Glass";
        g.transform.SetParent(body, false);
        foreach (var r in g.GetComponentsInChildren<MeshRenderer>())
        {
            r.sharedMaterial = m;
            r.enabled = true;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
    }

    // The red brake caliper: follows its wheel up, down and in the steering, but does not spin with it.
    static void AddCaliper(Transform car, Transform wheel, bool left, string dir, string id)
    {
        string path = $"{dir}/{id}_Caliper.obj";
        FixModel(path);
        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (asset == null) return;
        var g = (GameObject)PrefabUtility.InstantiatePrefab(asset);
        Undo.RegisterCreatedObjectUndo(g, "caliper");
        g.name = "Caliper";
        g.transform.SetParent(car, false);
        g.transform.position = wheel.position;
        g.transform.localScale = new Vector3(left ? -1f : 1f, 1f, 1f);
        Material red = SimpleMat(dir, $"M_{id}_Caliper", new Color(0.62f, 0.03f, 0.03f), Color.black, 0.7f);
        foreach (var r in g.GetComponentsInChildren<MeshRenderer>()) { r.sharedMaterial = red; r.enabled = true; }
        g.AddComponent<BrakeCaliper>().wheel = wheel;
    }

    static void SetPaint(GameObject car, CarProfile p)
    {
        var paint = car.GetComponent<CarPaint>();
        if (paint == null) paint = Undo.AddComponent<CarPaint>(car);
        Undo.RecordObject(paint, "car paint");
        paint.bodyRenderers = null;                       // find the new body and wheels
        paint.wheelRenderers = null;
        paint.paintColor = Col(p.paintColor);
        paint.paintMetallic = p.paintMetallic;
        paint.paintShine = p.paintShine;
        paint.paintVariation = p.paintVariation;
        if (p.surfaceDetail > 0f) paint.surfaceDetail = p.surfaceDetail;
        paint.rimColor = Col(p.rimColor);
        paint.rimMetallic = p.rimMetallic;
        paint.rimShine = p.rimShine;
        paint.roof = CarPaint.RoofStyle.Glass;           // the roof stays as the picture shows it
        paint.wheelArchSize = p.archRadius;
        paint.archAxles = new Vector4(p.frontAxleZ, p.rearAxleZ, p.wheelRadius, p.archInnerX);
        paint.roofLowestY = p.roofLowestY;
        paint.headlightGlow = p.headlightGlow;
        paint.tailLightGlow = p.tailLightGlow;
        var ps = new SerializedObject(paint);            // "Custom" so no preset overwrites these colours
        var pr = ps.FindProperty("preset"); if (pr != null) pr.enumValueIndex = (int)CarPaint.Preset.Custom;
        var ap = ps.FindProperty("applied"); if (ap != null) ap.enumValueIndex = (int)CarPaint.Preset.Custom;
        ps.ApplyModifiedPropertiesWithoutUndo();
        paint.Apply();
        EditorUtility.SetDirty(paint);
    }

    // Police light bar: a dark base, a red half and a blue half. The bright "glow" halves are switched
    // on and off by PoliceSiren (Red Bars / Blue Bars), and its lights sit on the anchors.
    static void AddLightBar(GameObject car, string dir, CarProfile p, Vector3 offset)
    {
        Vector3 c = p.lightBarCenter != null && p.lightBarCenter.Length == 3 ? V3(p.lightBarCenter) : new Vector3(0f, 1.5f, 0f);
        Vector3 s = p.lightBarSize != null && p.lightBarSize.Length == 3 ? V3(p.lightBarSize) : new Vector3(1.2f, 0.12f, 0.32f);
        var bar = new GameObject("Light Bar");
        Undo.RegisterCreatedObjectUndo(bar, "light bar");
        bar.transform.SetParent(car.transform, false);
        bar.transform.localPosition = offset + c;

        Material baseM = SimpleMat(dir, "M_LightBar_Base", new Color(0.05f, 0.05f, 0.06f), Color.black, 0.6f);
        Material redM = SimpleMat(dir, "M_LightBar_Red", new Color(0.35f, 0.02f, 0.02f), Color.black, 0.85f);
        Material blueM = SimpleMat(dir, "M_LightBar_Blue", new Color(0.02f, 0.05f, 0.35f), Color.black, 0.85f);
        Material redG = SimpleMat(dir, "M_LightBar_RedGlow", new Color(1f, 0.1f, 0.1f), new Color(1f, 0.05f, 0.05f) * 6f, 0.9f);
        Material blueG = SimpleMat(dir, "M_LightBar_BlueGlow", new Color(0.2f, 0.35f, 1f), new Color(0.1f, 0.25f, 1f) * 6f, 0.9f);

        float baseH = s.y * 0.35f, lensH = s.y - baseH, half = s.x * 0.5f;
        Box(bar.transform, "Base", new Vector3(0f, baseH * 0.5f, 0f), new Vector3(s.x, baseH, s.z), baseM);
        Box(bar.transform, "Red", new Vector3(-half * 0.5f, baseH + lensH * 0.5f, 0f), new Vector3(half * 0.96f, lensH, s.z * 0.9f), redM);
        Box(bar.transform, "Blue", new Vector3(half * 0.5f, baseH + lensH * 0.5f, 0f), new Vector3(half * 0.96f, lensH, s.z * 0.9f), blueM);
        var rg = Box(bar.transform, "Red Glow", new Vector3(-half * 0.5f, baseH + lensH * 0.5f, 0f), new Vector3(half * 0.98f, lensH * 1.04f, s.z * 0.92f), redG);
        var bg = Box(bar.transform, "Blue Glow", new Vector3(half * 0.5f, baseH + lensH * 0.5f, 0f), new Vector3(half * 0.98f, lensH * 1.04f, s.z * 0.92f), blueG);
        rg.SetActive(false); bg.SetActive(false);
        var ra = new GameObject("Red Anchor"); ra.transform.SetParent(bar.transform, false); ra.transform.localPosition = new Vector3(-half * 0.5f, s.y + 0.05f, 0f);
        var ba = new GameObject("Blue Anchor"); ba.transform.SetParent(bar.transform, false); ba.transform.localPosition = new Vector3(half * 0.5f, s.y + 0.05f, 0f);

        var siren = car.GetComponent<PoliceSiren>();
        if (siren == null) { Debug.LogWarning("Set Up Car: this police car has no PoliceSiren, so the light bar won't flash."); return; }
        var ss = new SerializedObject(siren);
        SetObj(ss, "redAnchor", ra.transform); SetObj(ss, "blueAnchor", ba.transform);
        SetArr(ss, "redBars", rg); SetArr(ss, "blueBars", bg);
        var cl = ss.FindProperty("createLights"); if (cl != null) cl.boolValue = true;
        ss.ApplyModifiedProperties();
    }

    // Roof pod spotlights (4x4): small glowing lamps + two real spot lights, switched with H.
    static void AddRoofLights(GameObject car, string dir, string id, CarProfile p, Vector3 offset)
    {
        var group = new GameObject("Roof Lights");
        Undo.RegisterCreatedObjectUndo(group, "roof lights");
        group.transform.SetParent(car.transform, false);
        group.transform.localPosition = offset;
        Material glow = SimpleMat(dir, $"M_{id}_RoofLamp", new Color(1f, 0.97f, 0.9f), new Color(1f, 0.95f, 0.85f) * 10f, 0.9f);
        var lamps = new List<GameObject>();
        Vector3 sum = Vector3.zero; int n = p.roofLights.Length / 3;
        for (int i = 0; i < n; i++)
        {
            var at = new Vector3(p.roofLights[i * 3], p.roofLights[i * 3 + 1], p.roofLights[i * 3 + 2]);
            sum += at;
            var g = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Object.DestroyImmediate(g.GetComponent<Collider>());
            g.name = "Roof Lamp";
            g.transform.SetParent(group.transform, false);
            g.transform.localPosition = at;
            g.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);       // round face looks forward
            g.transform.localScale = new Vector3(0.11f, 0.02f, 0.11f);
            g.GetComponent<MeshRenderer>().sharedMaterial = glow;
            lamps.Add(g);
        }
        Vector3 mid = sum / Mathf.Max(1, n);
        var beams = new List<Light>();
        foreach (float side in new[] { -0.35f, 0.35f })
        {
            var lg = new GameObject("Roof Beam");
            lg.transform.SetParent(group.transform, false);
            lg.transform.localPosition = mid + new Vector3(side, 0f, 0.1f);
            lg.transform.localRotation = Quaternion.Euler(12f, 0f, 0f);
            var l = lg.AddComponent<Light>();
            l.type = LightType.Spot; l.color = new Color(1f, 0.96f, 0.88f);
            l.range = 70f; l.spotAngle = 60f; l.intensity = 10f; l.shadows = LightShadows.None;
            beams.Add(l);
        }
        var rs = car.GetComponent<RoofSpotlights>();
        if (rs == null) rs = Undo.AddComponent<RoofSpotlights>(car);
        rs.lamps = lamps.ToArray();
        rs.beams = beams.ToArray();
        foreach (var g in lamps) g.SetActive(false);
        foreach (var b in beams) b.enabled = false;
        EditorUtility.SetDirty(rs);
    }

    static void AddHazards(GameObject root, string dir, string id, Vector3 front, Vector3 rear)
    {
        var group = new GameObject("Hazards");
        group.transform.SetParent(root.transform, false);
        Material m = SimpleMat(dir, $"M_{id}_Hazard", new Color(1f, 0.5f, 0.05f), new Color(1f, 0.5f, 0.05f) * 3f, 0.8f);
        Vector3[] spots =
        {
            new Vector3(-front.x, front.y - 0.08f, front.z + 0.04f), new Vector3(front.x, front.y - 0.08f, front.z + 0.04f),
            new Vector3(-rear.x, rear.y, rear.z - 0.04f),            new Vector3(rear.x, rear.y, rear.z - 0.04f),
        };
        foreach (var s in spots)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Object.DestroyImmediate(g.GetComponent<Collider>());
            g.name = "Hazard Lamp";
            g.transform.SetParent(group.transform, false);
            g.transform.localPosition = s;
            g.transform.localScale = Vector3.one * 0.09f;
            g.GetComponent<MeshRenderer>().sharedMaterial = m;
        }
        foreach (var at in new[] { new Vector3(0f, front.y, front.z + 0.3f), new Vector3(0f, rear.y, rear.z - 0.3f) })
        {
            var lg = new GameObject("Hazard Light");
            lg.transform.SetParent(group.transform, false);
            lg.transform.localPosition = at;
            var l = lg.AddComponent<Light>();
            l.type = LightType.Point; l.color = new Color(1f, 0.55f, 0.1f); l.range = 4f; l.intensity = 2f;
            l.shadows = LightShadows.None;
        }
        var blink = root.AddComponent<BlinkLights>();
        blink.targets = new[] { group };
        blink.interval = 0.5f;
    }

    static GameObject Box(Transform parent, string name, Vector3 pos, Vector3 size, Material m)
    {
        var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Object.DestroyImmediate(g.GetComponent<Collider>());
        g.name = name;
        g.transform.SetParent(parent, false);
        g.transform.localPosition = pos;
        g.transform.localScale = size;
        g.GetComponent<MeshRenderer>().sharedMaterial = m;
        return g;
    }

    // ================================================================ materials

    static Material SimpleMat(string dir, string name, Color col, Color emission, float smooth)
    {
        string path = $"{dir}/{name}.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(m, path); }
        m.SetColor("_BaseColor", col);
        m.SetFloat("_Smoothness", smooth);
        if (emission.maxColorComponent > 0.001f)
        {
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", emission);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        }
        else m.DisableKeyword("_EMISSION");
        EditorUtility.SetDirty(m);
        return m;
    }

    static Material BodyMaterial(string dir, string id)
    {
        var m = MakeOrLoad($"{dir}/M_{id}_Body.mat");
        var sh = Shader.Find("RacerTN/CarPaint");
        if (sh != null)
        {
            m.shader = sh;
            m.SetTexture("_BaseMap", Tex($"{dir}/T_{id}_Body.png"));
            m.SetTexture("_MaskMap", Tex($"{dir}/T_{id}_Body_Mask.png"));
            m.SetTexture("_BumpMap", Tex($"{dir}/T_{id}_Body_Normal.png"));
            m.SetTexture("_EmissionMap", Tex($"{dir}/T_{id}_Body_Emission.png"));
        }
        else
        {
            m.shader = Shader.Find("Universal Render Pipeline/Lit");
            m.SetTexture("_BaseMap", Tex($"{dir}/T_{id}_Body.png"));
        }
        EditorUtility.SetDirty(m);
        return m;
    }

    static Material WheelMaterial(string dir, string id)
    {
        var m = MakeOrLoad($"{dir}/M_{id}_Wheel.mat");
        var sh = Shader.Find("RacerTN/CarPaint");
        if (sh != null)
        {
            m.shader = sh;
            m.SetTexture("_BaseMap", Tex($"{dir}/T_{id}_Wheel.png"));
            m.SetTexture("_MaskMap", Tex($"{dir}/T_{id}_Wheel_Mask.png"));
            m.SetTexture("_BumpMap", null);
            m.SetTexture("_EmissionMap", null);
            m.SetFloat("_ArchRadius", 0f);
            m.SetFloat("_HeadGlow", 0f);
            m.SetFloat("_TailGlow", 0f);
        }
        else
        {
            m.shader = Shader.Find("Universal Render Pipeline/Lit");
            m.SetTexture("_BaseMap", Tex($"{dir}/T_{id}_Wheel.png"));
        }
        EditorUtility.SetDirty(m);
        return m;
    }

    static Material MakeOrLoad(string path)
    {
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m != null) return m;
        m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    // ================================================================ import settings

    static void FixModel(string path)
    {
        if (!(AssetImporter.GetAtPath(path) is ModelImporter mi)) return;
        bool changed = mi.importNormals != ModelImporterNormals.Import || mi.materialImportMode != ModelImporterMaterialImportMode.None
                       || mi.globalScale != 1f || mi.isReadable;
        if (!changed) return;
        mi.importNormals = ModelImporterNormals.Import;      // keep the smooth shading made for the car
        mi.materialImportMode = ModelImporterMaterialImportMode.None;
        mi.globalScale = 1f;
        mi.isReadable = false;
        mi.SaveAndReimport();
    }

    static void FixTex(string path, bool srgb, bool mips)
    {
        if (!(AssetImporter.GetAtPath(path) is TextureImporter ti)) return;
        bool changed = ti.sRGBTexture != srgb || ti.maxTextureSize != 2048 || ti.mipmapEnabled != mips || ti.textureType != TextureImporterType.Default;
        if (!changed) return;
        ti.textureType = TextureImporterType.Default;
        ti.sRGBTexture = srgb;
        ti.maxTextureSize = 2048;
        ti.mipmapEnabled = mips;
        ti.anisoLevel = 4;
        ti.SaveAndReimport();
    }

    static void FixNormal(string path)
    {
        if (!(AssetImporter.GetAtPath(path) is TextureImporter ti)) return;
        if (ti.textureType == TextureImporterType.NormalMap && ti.maxTextureSize == 2048) return;
        ti.textureType = TextureImporterType.NormalMap;
        ti.maxTextureSize = 2048;
        ti.SaveAndReimport();
    }

    // ================================================================ small helpers

    static List<Transform> FindAll(Transform root, string name)
    {
        var list = new List<Transform>();
        foreach (var t in root.GetComponentsInChildren<Transform>(true)) if (t != root && t.name == name) list.Add(t);
        return list;
    }
    static void SetV(SerializedObject so, string prop, Vector3 v) { var p = so.FindProperty(prop); if (p != null) p.vector3Value = v; }
    static void SetObj(SerializedObject so, string prop, Object o) { var p = so.FindProperty(prop); if (p != null) p.objectReferenceValue = o; }
    static void SetArr(SerializedObject so, string prop, GameObject g)
    {
        var p = so.FindProperty(prop); if (p == null) return;
        p.arraySize = 1; p.GetArrayElementAtIndex(0).objectReferenceValue = g;
    }
    static Texture2D Tex(string path) => AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    static Vector3 V3(float[] a) => a != null && a.Length >= 3 ? new Vector3(a[0], a[1], a[2]) : Vector3.zero;
    static Color Col(float[] a) => a != null && a.Length >= 3 ? new Color(a[0], a[1], a[2], 1f) : Color.gray;
    static void Fail(string msg) => EditorUtility.DisplayDialog("Set Up Car", msg, "OK");
}
