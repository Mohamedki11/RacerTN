using UnityEngine;

/// <summary>
/// Turns the windows and shop signs of the town on when it gets dark (put on the buildings by the Building Builder).
/// All the windows share one material, so this costs nothing.
/// </summary>
public class NightWindows : MonoBehaviour
{
    public Material material;
    [Range(0f, 4f)] public float brightness = 1.6f;

    static NightWindows leader;                 // four parts of the map have this script: one is enough
    float last = -1f;

    void OnEnable() { if (leader == null) leader = this; }

    void Update()
    {
        if (leader == null) leader = this;
        if (leader != this || material == null) return;
        float day = TimeOfDay.Instance != null ? TimeOfDay.Instance.Daylight : 1f;
        float on = 1f - Mathf.InverseLerp(0.2f, 0.55f, day);
        if (Mathf.Abs(on - last) < 0.01f) return;
        last = on;
        material.EnableKeyword("_EMISSION");
        material.SetColor("_EmissionColor", Color.white * Mathf.Max(0.001f, on * brightness));
    }

    void OnDisable()
    {
        if (leader != this) return;
        leader = null;
        last = -1f;
        if (material != null) material.SetColor("_EmissionColor", Color.white * 0.01f);      // as it was, so the project file does not change
    }
}
