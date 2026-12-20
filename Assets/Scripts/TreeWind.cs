using UnityEngine;

// One object in the scene that controls the wind for every tree using the RacerTN/TreeWind shader.
// Works in edit mode too, so you see the trees move while you tweak the sliders.
// Later, rain or a storm can just change strength / gusts from code: TreeWind.Instance.strength = 2f;
[ExecuteAlways]
public class TreeWind : MonoBehaviour
{
    public static TreeWind Instance { get; private set; }

    [Tooltip("How hard the wind pushes. 0 = no wind, 1 = normal breeze, 2-3 = storm.")]
    [Range(0f, 3f)] public float strength = 1f;

    [Tooltip("How fast the trees rock back and forth.")]
    [Range(0.1f, 3f)] public float speed = 1f;

    [Tooltip("Stronger waves of wind that travel across the map.")]
    [Range(0f, 2f)] public float gusts = 0.5f;

    [Tooltip("Where the wind blows TOWARDS, in degrees (0 = north / +Z, 90 = east / +X). Sidi Bou Said: mostly from the sea.")]
    [Range(0f, 360f)] public float direction = 200f;

    static readonly int ParamsId = Shader.PropertyToID("_TreeWindParams");
    static readonly int DirId = Shader.PropertyToID("_TreeWindDir");

    void OnEnable() { Instance = this; Push(); }
    void Update() { Push(); }
    void OnValidate() { Push(); }

    void OnDisable()
    {
        if (Instance == this) Instance = null;
        Shader.SetGlobalVector(ParamsId, Vector4.zero);   // trees fall back to a default breeze
    }

    void Push()
    {
        if (!isActiveAndEnabled) return;
        float a = direction * Mathf.Deg2Rad;
        Shader.SetGlobalVector(ParamsId, new Vector4(strength, speed, gusts, 1f));
        Shader.SetGlobalVector(DirId, new Vector4(Mathf.Sin(a), 0f, Mathf.Cos(a), 0f));
    }
}
