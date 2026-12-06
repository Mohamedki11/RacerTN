using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Gives the sea a fresh picture of the real sky to reflect, so sunsets, clouds and night show in the water.
/// Without it, the water reflects an old, blurry sky picture that never changes with the time of day.
///
/// Put it on the WaterSurface object. Nothing to drag in.
/// It takes a small 360° picture of the sky every few seconds (and right away when the hour jumps),
/// and hands it to the Ocean shader. Sky only, so it costs almost nothing.
/// </summary>
public class SeaReflection : MonoBehaviour
{
    [Tooltip("Size of the sky picture. 128 is plenty for water. 256 is a bit sharper and costs a bit more.")]
    [SerializeField] int resolution = 128;
    [Tooltip("Seconds between updates. The sky changes slowly, so 2 is enough.")]
    [SerializeField] float refreshSeconds = 2f;
    [Tooltip("What the sea reflects besides the sky. Nothing = sky only (cheapest, recommended). " +
             "Adding layers (for example your terrain) shows hills in the water but costs frame rate.")]
    [SerializeField] LayerMask alsoReflect = 0;

    ReflectionProbe probe;
    float timer;
    float lastHour = -100f;
    int renderId = -1;

    static readonly int TexId = Shader.PropertyToID("_SeaReflection");
    static readonly int HdrId = Shader.PropertyToID("_SeaReflection_HDR");
    static readonly int OnId = Shader.PropertyToID("_SeaReflectionOn");

    void OnEnable()
    {
        QualitySettings.realtimeReflectionProbes = true;     // live reflections must be allowed for this to work

        var go = new GameObject("Sea Reflection Probe");
        go.hideFlags = HideFlags.DontSave;
        probe = go.AddComponent<ReflectionProbe>();
        probe.mode = ReflectionProbeMode.Realtime;
        probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
        probe.timeSlicingMode = alsoReflect.value == 0
            ? ReflectionProbeTimeSlicingMode.NoTimeSlicing          // sky only: all at once, it's cheap
            : ReflectionProbeTimeSlicingMode.IndividualFaces;       // with objects: spread over several frames
        probe.resolution = resolution;
        probe.hdr = true;
        probe.clearFlags = ReflectionProbeClearFlags.Skybox;
        probe.cullingMask = alsoReflect;
        probe.shadowDistance = 0f;
        probe.nearClipPlane = 1f;
        probe.farClipPlane = 5000f;
        probe.size = Vector3.one * 0.1f;     // tiny: it only feeds the sea, cars and buildings keep their own reflections
        probe.importance = 0;

        timer = 0f;
        lastHour = -100f;
        renderId = -1;
    }

    void OnDisable()
    {
        Shader.SetGlobalFloat(OnId, 0f);     // the shader goes back to the old reflection
        if (probe != null) Destroy(probe.gameObject);
        probe = null;
    }

    void LateUpdate()
    {
        if (probe == null) return;

        // Hand the latest picture to the shader
        Texture tex = probe.texture != null ? probe.texture : probe.realtimeTexture;
        if (tex != null)
        {
            Vector4 decode = probe.textureHDRDecodeValues;
            if (decode.x <= 0f) decode = new Vector4(1f, 1f, 0f, 0f);
            Shader.SetGlobalTexture(TexId, tex);
            Shader.SetGlobalVector(HdrId, decode);
            Shader.SetGlobalFloat(OnId, 1f);
        }

        // Time for a new picture? Every few seconds, or right away when the hour jumps (fades, [ ] keys, cutscenes)
        float hour = TimeOfDay.Instance != null ? TimeOfDay.Instance.Hour : 0f;
        bool jumped = Mathf.Abs(Mathf.DeltaAngle(hour * 15f, lastHour * 15f)) > 7.5f;   // more than half an hour
        timer -= Time.unscaledDeltaTime;
        if (timer > 0f && !jumped) return;
        if (!jumped && renderId != -1 && !probe.IsFinishedRendering(renderId)) return;

        timer = refreshSeconds;
        lastHour = hour;

        // Take the picture just above the sea, where the camera is
        Camera cam = Camera.main;
        Vector3 p = cam != null ? cam.transform.position : transform.position;
        probe.transform.position = new Vector3(p.x, transform.position.y + 2f, p.z);
        renderId = probe.RenderProbe();
    }
}
