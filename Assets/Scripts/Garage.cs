using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Kouki's garage: the 3D room behind the garage menu (GarageMenu draws the buttons).
/// Pause menu > Garage builds it far under the map; closing it removes everything again.
/// - The room and its pictures are in Assets/Game/Resources/Garage. The light is already in the pictures.
/// - The car on the turntable is only a copy of what you see (no engine, no physics).
/// - The shiny floor is a trick: the floor is a little see-through, and under it there is the same room upside down.
/// - The camera films into a picture, and the menu draws that picture over the whole screen.
/// </summary>
public class Garage : MonoBehaviour
{
    public static Garage Instance { get; private set; }

    static readonly Vector3 Place = new Vector3(0f, -2000f, 0f);     // far away from the map
    const float NiceAngle = 215f;
    static readonly int HeadGlow = Shader.PropertyToID("_HeadGlow");

    public RenderTexture Picture { get; private set; }
    /// <summary>1 = black, 0 = clear. The menu uses it when the car changes.</summary>
    public float Dark { get; private set; }

    Camera cam;
    Transform room, mirror;
    readonly Transform[] cars = new Transform[2];                    // the car, and the one in the mirror
    readonly List<KeyValuePair<Renderer, Renderer>> parts = new List<KeyValuePair<Renderer, Renderer>>();    // real part, its copy
    MaterialPropertyBlock block;
    readonly List<Object> made = new List<Object>();                 // thrown away when the garage closes
    float angle = NiceAngle, zoom, wantZoom, untouched;

    // What was there before, to put it back
    Camera gameCam;
    int gameMask;
    Light sun;
    bool fog;
    AmbientMode ambientMode;
    SphericalHarmonicsL2 ambient;
    DefaultReflectionMode reflectionMode;
    Texture reflection;
    float reflectionPower;

    // ================================================================ open and close

    /// <summary>False if the Garage folder is missing.</summary>
    public static bool Open()
    {
        if (Instance != null) return true;
        if (Resources.Load<GameObject>("Garage/Room_Walls") == null || Shader.Find("RacerTN/GarageRoom") == null)
        {
            Debug.LogWarning("Garage: put the Garage folder in Assets/Game/Resources.");
            return false;
        }
        new GameObject("Garage").AddComponent<Garage>();
        return true;
    }

    public static void Close()
    {
        if (Instance == null) return;
        Destroy(Instance.gameObject);
        Instance = null;
    }

    void Awake()
    {
        Instance = this;
        transform.position = Place;
        block = new MaterialPropertyBlock();

        room = MakeRoom("Room", false);
        mirror = MakeRoom("Mirror", true);
        MakeCamera();
        ChangeTheLight();
    }

    void OnDestroy()
    {
        if (gameCam != null) gameCam.cullingMask = gameMask;
        if (sun != null) sun.enabled = true;
        RenderSettings.fog = fog;
        RenderSettings.ambientMode = ambientMode;
        RenderSettings.ambientProbe = ambient;
        RenderSettings.defaultReflectionMode = reflectionMode;
        RenderSettings.customReflectionTexture = reflection;
        RenderSettings.reflectionIntensity = reflectionPower;
        if (Picture != null) Picture.Release();
        foreach (var o in made) Destroy(o);
        if (Instance == this) Instance = null;
    }

    // ================================================================ building it

    Transform MakeRoom(string title, bool upsideDown)
    {
        var root = new GameObject(title).transform;
        root.SetParent(transform, false);
        if (upsideDown) root.localScale = new Vector3(1f, -1f, 1f);

        foreach (string part in new[] { "Walls", "Props", "Floor", "Lamps" })
        {
            if (part == "Floor" && upsideDown) continue;
            var model = Instantiate(Resources.Load<GameObject>("Garage/Room_" + part), root, false);
            var m = NewMaterial();
            if (part == "Lamps") m.SetColor("_Tint", new Color(4f, 3.8f, 3.5f, 1f));
            else m.SetTexture("_MainTex", Resources.Load<Texture2D>("Garage/" + part));
            if (part == "Floor")
            {
                m.SetColor("_Tint", new Color(1f, 1f, 1f, 0.88f));   // 12 % see-through
                m.renderQueue = 3100;                                // after everything that is under it
            }
            foreach (var r in model.GetComponentsInChildren<Renderer>())
            {
                r.sharedMaterial = m;
                r.shadowCastingMode = ShadowCastingMode.Off;
            }
        }

        if (!upsideDown)                                             // the soft dark spot under the car
        {
            var spot = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(spot.GetComponent<Collider>());
            spot.name = "Shadow";
            spot.transform.SetParent(transform, false);
            spot.transform.localPosition = new Vector3(0f, 0.03f, 0f);
            spot.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            spot.transform.localScale = new Vector3(2.9f, 5.9f, 1f);
            var m = NewMaterial();
            m.renderQueue = 3200;
            m.SetTexture("_MainTex", Resources.Load<Texture2D>("Garage/Shadow"));
            spot.GetComponent<Renderer>().sharedMaterial = m;
            shadow = spot.transform;
        }
        return root;
    }

    Transform shadow;

    Material NewMaterial()
    {
        var m = new Material(Shader.Find("RacerTN/GarageRoom"));
        made.Add(m);
        return m;
    }

    void MakeCamera()
    {
        Picture = new RenderTexture(Screen.width, Screen.height, 24) { name = "GaragePicture" };
        made.Add(Picture);
        cam = new GameObject("Garage Camera").AddComponent<Camera>();
        cam.transform.SetParent(transform, false);
        cam.targetTexture = Picture;
        cam.fieldOfView = 36f;
        cam.nearClipPlane = 0.1f;
        cam.farClipPlane = 60f;                                      // it can never see the map
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.02f, 0.02f, 0.025f);
        var data = cam.GetUniversalAdditionalCameraData();
        data.renderPostProcessing = true;
        data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;

        gameCam = Camera.main;                                       // the map is hidden: don't draw it (saves a lot of fps)
        if (gameCam != null)
        {
            gameMask = gameCam.cullingMask;
            gameCam.cullingMask = 0;
        }
    }

    // The sun, the fog and the sky must not change how the car looks in here
    void ChangeTheLight()
    {
        fog = RenderSettings.fog;
        ambientMode = RenderSettings.ambientMode;
        ambient = RenderSettings.ambientProbe;
        reflectionMode = RenderSettings.defaultReflectionMode;
        reflection = RenderSettings.customReflectionTexture;
        reflectionPower = RenderSettings.reflectionIntensity;

        sun = RenderSettings.sun;
        if (sun != null && sun.enabled) sun.enabled = false;
        else sun = null;

        RenderSettings.fog = false;
        var soft = new SphericalHarmonicsL2();
        soft.AddAmbientLight(new Color(0.34f, 0.34f, 0.35f));
        soft.AddDirectionalLight(Vector3.up, new Color(1f, 0.97f, 0.92f), 0.35f);
        RenderSettings.ambientMode = AmbientMode.Custom;
        RenderSettings.ambientProbe = soft;

        var lamp = new GameObject("Garage Light").AddComponent<Light>();
        lamp.transform.SetParent(transform, false);
        lamp.transform.localRotation = Quaternion.Euler(52f, 28f, 0f);
        lamp.type = LightType.Directional;
        lamp.color = new Color(1f, 0.96f, 0.9f);
        lamp.intensity = 1.1f;

        // What the paint reflects: a 360 degree picture of this room, already blurred for matte paint
        var data = Resources.Load<TextAsset>("Garage/Reflection");
        if (data == null) return;
        var cube = new Cubemap(128, TextureFormat.RGBAHalf, true) { name = "GarageReflection" };
        made.Add(cube);
        byte[] bytes = data.bytes;
        int at = 0;
        for (int mip = 0; mip < cube.mipmapCount; mip++)
            for (int face = 0; face < 6; face++)
            {
                cube.SetPixelData(bytes, mip, (CubemapFace)face, at);
                at += (128 >> mip) * (128 >> mip) * 8;
            }
        cube.Apply(false);
        RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
        RenderSettings.customReflectionTexture = cube;
    }

    // ================================================================ the car

    /// <summary>Puts a copy of this car on the turntable.</summary>
    public void Show(GameObject car)
    {
        parts.Clear();
        for (int i = 0; i < 2; i++)
        {
            if (cars[i] != null) Destroy(cars[i].gameObject);
            cars[i] = Copy(car, i == 0 ? room : mirror);
        }
        angle = NiceAngle;
        untouched = 0f;
        Dark = 1f;
        Repaint();
        Turn(0f);
    }

    Transform Copy(GameObject car, Transform parent)
    {
        var copy = new GameObject("Car").transform;
        copy.SetParent(parent, false);
        Matrix4x4 toCar = car.transform.worldToLocalMatrix;
        var paint = car.GetComponent<CarPaint>();
        float lowest = 0f;

        foreach (Renderer r in PartsOf(car))
        {
            var mesh = r != null ? r.GetComponent<MeshFilter>() : null;
            if (mesh == null || !r.enabled) continue;
            Matrix4x4 where = toCar * r.transform.localToWorldMatrix;
            var p = new GameObject(r.name);
            p.transform.SetParent(copy, false);
            p.transform.localPosition = where.GetPosition();
            p.transform.localRotation = where.rotation;
            p.transform.localScale = where.lossyScale;
            p.AddComponent<MeshFilter>().sharedMesh = mesh.sharedMesh;
            var twin = p.AddComponent<MeshRenderer>();
            twin.sharedMaterials = r.sharedMaterials;
            twin.shadowCastingMode = ShadowCastingMode.Off;
            parts.Add(new KeyValuePair<Renderer, Renderer>(r, twin));

            if (paint == null || System.Array.IndexOf(paint.wheelRenderers, r) < 0) continue;
            Bounds b = mesh.sharedMesh.bounds;                       // a wheel: its middle, minus its radius = where it touches the floor
            float radius = Mathf.Max(b.extents.x, b.extents.y, b.extents.z) * Mathf.Abs(where.lossyScale.y);
            lowest = Mathf.Min(lowest, where.MultiplyPoint3x4(b.center).y - radius);
        }
        copy.localPosition = new Vector3(0f, 0.024f - lowest, 0f);
        return copy;
    }

    static IEnumerable<Renderer> PartsOf(GameObject car)
    {
        var paint = car.GetComponent<CarPaint>();
        if (paint == null) return car.GetComponentsInChildren<MeshRenderer>(true);
        paint.Apply();                                               // finds its parts, also on a car that is switched off
        var all = new List<Renderer>(paint.bodyRenderers);
        all.AddRange(paint.wheelRenderers);
        return all;
    }

    /// <summary>Call it after the paint of the real car changed: the copy gets the same colours.</summary>
    public void Repaint()
    {
        foreach (var p in parts)
        {
            p.Key.GetPropertyBlock(block);
            if (block.GetFloat(HeadGlow) > 0.5f) block.SetFloat(HeadGlow, 0.5f);        // softer lamps indoors, in the car's own colour
            p.Value.SetPropertyBlock(block);
        }
    }

    // ================================================================ turning and zooming

    public void Turn(float degrees)
    {
        angle += degrees;
        if (degrees != 0f) untouched = 0f;
        foreach (var c in cars) if (c != null) c.localRotation = Quaternion.Euler(0f, angle, 0f);
        shadow.localRotation = Quaternion.Euler(90f, angle, 0f);
    }

    public void Zoom(float amount) => wantZoom = Mathf.Clamp01(wantZoom + amount);

    void Update()                                                    // the game is paused, so everything uses the real time
    {
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
        untouched += dt;
        if (untouched > 3f) { float keep = untouched; Turn(9f * dt); untouched = keep; }
        Dark = Mathf.MoveTowards(Dark, 0f, dt * 4f);

        zoom = Mathf.Lerp(zoom, wantZoom, 1f - Mathf.Exp(-8f * dt));
        float back = Mathf.Lerp(8.3f, 5.2f, zoom) * Mathf.Clamp(1.78f / cam.aspect, 1f, 1.12f);
        cam.transform.localPosition = new Vector3(0f, Mathf.Lerp(1.75f, 1.35f, zoom), -back);
        cam.transform.localRotation = Quaternion.Euler(Mathf.Lerp(4.5f, 5.5f, zoom), 0f, 0f);
    }

    void LateUpdate() => RenderSettings.reflectionIntensity = 1f;    // TimeOfDay writes it every frame
}
