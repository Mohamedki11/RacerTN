using UnityEngine;

/// <summary>
/// Gives life to what World Details built in one patch: the lamps glow at night, the water of the fountain moves, and its sound follows the Ambience slider.
/// The real light comes from the StreetLamps object: it lends its few lights to these lamps too, so this costs almost nothing.
/// </summary>
public class VillageLife : MonoBehaviour
{
    public Vector3[] bulbs = new Vector3[0];
    public Material glass;
    [Range(0f, 6f)] public float lampBrightness = 3f;
    [Range(0f, 1f)] public float fountainVolume = 0.5f;

    static readonly int Picture = Shader.PropertyToID("_BaseMap_ST"), Glow = Shader.PropertyToID("_EmissionColor");
    Renderer water, jets;
    AudioSource sound;
    Material ownGlass;
    MaterialPropertyBlock block;
    float lastGlow = -1f;

    void Awake()
    {
        // before StreetLampSystem starts: add our lamps to its list
        var street = FindAnyObjectByType<StreetLampSystem>();
        if (street != null && bulbs.Length > 0)
        {
            var all = new Vector3[street.bulbPositions.Length + bulbs.Length];
            street.bulbPositions.CopyTo(all, 0);
            bulbs.CopyTo(all, street.bulbPositions.Length);
            street.bulbPositions = all;
        }
        block = new MaterialPropertyBlock();
        if (glass != null) ownGlass = new Material(glass);                          // our own copy, so the project file never changes
        foreach (var r in GetComponentsInChildren<Renderer>(true))
        {
            if (r.name.EndsWith("_Glass") && ownGlass != null) r.sharedMaterial = ownGlass;
            if (r.name == "Fountain_Water") water = r;
            if (r.name == "Fountain_Jets") jets = r;
        }
        sound = GetComponentInChildren<AudioSource>();
    }

    void Update()
    {
        float day = TimeOfDay.Instance != null ? TimeOfDay.Instance.Daylight : 1f, glow = 1f - Mathf.InverseLerp(0.3f, 0.55f, day);
        if (ownGlass != null && Mathf.Abs(glow - lastGlow) > 0.01f)
        {
            lastGlow = glow;
            ownGlass.SetColor(Glow, new Color(1f, 0.72f, 0.38f) * Mathf.Max(0.01f, glow * lampBrightness));
        }
        if (water != null && water.isVisible) Slide(water, new Vector2(Time.time * 0.05f % 1f, Time.time * 0.03f % 1f));
        if (jets != null && jets.isVisible) Slide(jets, new Vector2(0f, Time.time * 1.7f % 1f));
        if (sound != null) sound.volume = fountainVolume * SoundMix.World;
    }

    void Slide(Renderer r, Vector2 by)
    {
        r.GetPropertyBlock(block);
        block.SetVector(Picture, new Vector4(1f, 1f, by.x, by.y));
        r.SetPropertyBlock(block);
    }

    void OnDestroy() { if (ownGlass != null) Destroy(ownGlass); }
}
