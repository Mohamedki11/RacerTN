using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

/// <summary>
/// Makes speed feel fast. Three effects, all from the speed of the car:
///  1. PUSH: the view opens when you accelerate and closes a little when you brake.
///  2. VIBRATION: a very small shake at high speed (CameraShake does the shaking).
///  3. BLUR: the sides of the picture stretch at high speed. The player can switch it off in the Graphics menu.
/// It adds itself to the Main Camera. To change the numbers and keep them, put it on the Main Camera yourself.
/// ChaseCamera is not touched: this runs after it, and gives the view back before the next frame.
/// </summary>
[DefaultExecutionOrder(500)]
public class SpeedFeel : MonoBehaviour
{
    [Header("1. Push (degrees)")]
    [SerializeField, Range(0f, 15f)] float pushWhenAccelerating = 6f;
    [SerializeField, Range(0f, 15f)] float closeWhenBraking = 4f;
    [SerializeField, Range(0f, 15f)] float extraAtTopSpeed = 5f;

    [Header("2. Vibration")]
    [SerializeField, Range(0f, 1f)] float vibration = 0.5f;

    [Header("3. Blur")]
    [SerializeField, Range(0f, 1f)] float blur = 0.6f;

    [Header("When (km/h)")]
    [SerializeField] float from = 70f;            // nothing below this
    [SerializeField] float full = 170f;           // everything at this speed

    Camera cam;
    Rigidbody car;
    float normalView, push, lastSpeed, searchAt;
    bool changed;
    BlurPass pass;
    Material material;

    // ---------------------------------------------------------------- the player's choice

    const string BlurKey = "racertn_speedblur";
    public static bool BlurOn
    {
        get { return PlayerPrefs.GetInt(BlurKey, 1) == 1; }
        set { PlayerPrefs.SetInt(BlurKey, value ? 1 : 0); }
    }

    // ---------------------------------------------------------------- start and stop

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void AddItself()
    {
        AddToCamera(SceneManager.GetActiveScene(), LoadSceneMode.Single);
        SceneManager.sceneLoaded -= AddToCamera;
        SceneManager.sceneLoaded += AddToCamera;
    }

    static void AddToCamera(Scene scene, LoadSceneMode mode)
    {
        var c = FindFirstObjectByType<ChaseCamera>();
        if (c != null && c.GetComponent<SpeedFeel>() == null) c.gameObject.AddComponent<SpeedFeel>();
    }

    void OnEnable()
    {
        cam = GetComponent<Camera>();
        var shader = Shader.Find("RacerTN/SpeedBlur");
        if (shader != null) material = new Material(shader);
        pass = new BlurPass(material);
        RenderPipelineManager.beginCameraRendering += DrawBlur;
    }

    void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= DrawBlur;
        CameraShake.Rumble = 0f;
        if (material != null) Destroy(material);
    }

    // ---------------------------------------------------------------- every frame

    // Update runs before ChaseCamera (LateUpdate): give it back the view it left, so our push never adds up
    void Update()
    {
        if (changed) cam.fieldOfView = normalView;
        changed = false;
    }

    void LateUpdate()
    {
        float speed = Speed(), dt = Time.deltaTime;
        bool driving = dt > 0f && !GameState.Paused && !Cutscene.Active && !FreeCamera.Active;
        if (!driving) { fast = 0f; CameraShake.Rumble = 0f; lastSpeed = speed; return; }

        // How fast are we, from 0 to 1
        fast = Mathf.InverseLerp(from, full, speed * 3.6f);

        // How hard do we accelerate or brake, from -1 to 1 (6 m/s2 = as hard as it gets)
        float acceleration = Mathf.Clamp((speed - lastSpeed) / dt / 6f, -1f, 1f);
        lastSpeed = speed;
        float want = acceleration > 0f ? acceleration * pushWhenAccelerating : acceleration * closeWhenBraking;
        push = Mathf.Lerp(push, want * Mathf.Clamp01(speed / 8f), 1f - Mathf.Exp(-2.5f * dt));      // smooth, and nothing when parked

        normalView = cam.fieldOfView;
        cam.fieldOfView = Mathf.Clamp(normalView + push + fast * fast * extraAtTopSpeed, 30f, 95f);
        changed = true;

        CameraShake.Rumble = fast * vibration;
    }

    float fast;

    float Speed()
    {
        if ((car == null || !car.gameObject.activeInHierarchy) && Time.unscaledTime > searchAt)       // the player can change car
        {
            searchAt = Time.unscaledTime + 1f;
            var found = PlayerCar.Find();
            car = found != null ? found.GetComponent<Rigidbody>() : null;
        }
        return car != null ? car.linearVelocity.magnitude : 0f;
    }

    // ---------------------------------------------------------------- the blur

    // Unity calls this for every camera, just before it draws. Slow, or switched off = the pass is never added = it costs nothing.
    void DrawBlur(ScriptableRenderContext context, Camera which)
    {
        if (which != cam || material == null) return;
        float amount = fast * blur;
        if (amount < 0.02f || !BlurOn) return;
        material.SetFloat("_SpeedBlur", amount);
        cam.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(pass);
    }

    /// <summary>One extra step after the world is drawn: copy the picture through the blur shader.</summary>
    class BlurPass : ScriptableRenderPass
    {
        readonly Material material;

        public BlurPass(Material m)
        {
            material = m;
            renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing;
            requiresIntermediateTexture = true;
        }

        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
        {
            var picture = frame.Get<UniversalResourceData>();
            if (picture.isActiveTargetBackBuffer) return;

            var size = graph.GetTextureDesc(picture.activeColorTexture);
            size.name = "SpeedBlur";
            size.clearBuffer = false;
            size.msaaSamples = MSAASamples.None;
            TextureHandle blurred = graph.CreateTexture(size);

            graph.AddBlitPass(new RenderGraphUtils.BlitMaterialParameters(picture.activeColorTexture, blurred, material, 0), "Speed blur");
            picture.cameraColor = blurred;                    // from here on, everybody uses the blurred picture
        }
    }
}
