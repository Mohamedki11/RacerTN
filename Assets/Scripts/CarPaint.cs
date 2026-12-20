using UnityEngine;

/// <summary>
/// Change how the car looks: paint colour, shine, windows, trims, rims, tyres and light glow.
/// Put it on the car (Car Model Setup adds it for you). Every slider changes the car straight away,
/// also while playing. Pick a Preset for a quick start, then fine-tune.
/// To keep a look you like: click the small sliders icon at the top right of this component → Save current to...
/// Each car has its own look, so the player car and a police car can share the same model.
/// Needs the RacerTN/CarPaint shader on the body and wheel materials.
/// </summary>
[ExecuteAlways]
[DisallowMultipleComponent]
public class CarPaint : MonoBehaviour
{
    public enum Preset { Custom, PetrolBlue, MidnightBlack, PearlWhite, TunisRed, GunmetalGrey, Police, DesertSand }

    [Tooltip("Pick one to load its look. Changing any slider afterwards keeps your changes.")]
    public Preset preset = Preset.PetrolBlue;

    [Header("Paint")]
    public Color paintColor = new Color32(44, 88, 122, 255);
    [Range(0, 1), Tooltip("0 = plain paint, 1 = metal flake paint")] public float paintMetallic = 0.35f;
    [Range(0, 1), Tooltip("How glossy the paint is. High values show more reflections.")] public float paintShine = 0.53f;
    [Range(0, 1), Tooltip("Light and dark variation in the paint (edges, recesses).")] public float paintVariation = 1f;
    [Range(0, 3), Tooltip("How strongly panel gaps, handles and the grille catch the light.")] public float surfaceDetail = 1f;

    [Header("Windows")]
    [Tooltip("White = as they are. Darker = more tinted.")] public Color windowTint = Color.white;
    [Range(0, 1)] public float windowShine = 0.85f;

    [Header("Black trims (grille, bumper inserts, sills, wheel wells)")]
    [Tooltip("White = as they are. Any colour tints them (e.g. chrome-ish grey, or body colour).")] public Color trimTint = Color.white;
    [Range(0, 1)] public float trimShine = 0.27f;
    [Range(0, 1), Tooltip("Shine of the parts that are none of the above (lamps, badges, exhausts).")] public float otherShine = 0.4f;

    public enum RoofStyle { Glass, Black, BodyColour }

    [Header("Roof")]
    [Tooltip("Glass = panoramic glass roof. Black = black roof panel. Body Colour = roof in the paint colour.")]
    public RoofStyle roof = RoofStyle.Glass;
    [Range(0, 1), Tooltip("Shine of the black roof.")] public float blackRoofShine = 0.6f;
    [Range(-0.5f, 0.6f), Tooltip("Where the roof panel starts at the front (move if it cuts into the windscreen).")] public float roofFrontEdge = 0.12f;
    [Range(-1.6f, -0.3f), Tooltip("Where the roof panel ends at the back (move if it cuts into the rear window).")] public float roofBackEdge = -0.95f;

    [Header("Wheel arches")]
    [Range(0f, 0.7f), Tooltip("Size of the round dark opening around each wheel (metres). 0 = off.")] public float wheelArchSize = 0.45f;
    [Tooltip("Colour of the wheel wells inside the arches.")] public Color wheelWellColor = new Color32(14, 14, 16, 255);

    [Header("Car shape (filled in by Set Up Car, leave as they are)")]
    [Tooltip("Wheel arches: front axle Z, rear axle Z, wheel centre height Y, inner X.")]
    public Vector4 archAxles = new Vector4(1.4319f, -1.4319f, 0.4206f, 0.5f);
    [Tooltip("Height where the flat roof starts (used by the roof style).")]
    public float roofLowestY = 1.33f;

    [Header("Rims")]
    public Color rimColor = new Color32(96, 101, 110, 255);
    [Range(0, 1)] public float rimMetallic = 0.78f;
    [Range(0, 1)] public float rimShine = 0.53f;

    [Header("Tyres")]
    [Range(0, 1), Tooltip("0 = worn grey rubber, 1 = deep black")] public float tyreDarkness = 0.5f;
    [Range(0, 1)] public float tyreShine = 0.16f;

    [Header("Lights")]
    public Color headlightColor = new Color(1f, 0.97f, 0.9f);
    [Range(0, 20)] public float headlightGlow = 2.4f;
    public Color tailLightColor = new Color(1f, 0.08f, 0.06f);
    [Range(0, 20)] public float tailLightGlow = 3f;

    [Header("Parts (found automatically)")]
    [Tooltip("Left empty: uses everything under 'Car Model'.")] public Renderer[] bodyRenderers;
    [Tooltip("Left empty: uses everything under each 'Wheel Model'.")] public Renderer[] wheelRenderers;

    MaterialPropertyBlock block;
    [SerializeField, HideInInspector] Preset applied = Preset.PetrolBlue;   // the preset last loaded (so your own tweaks survive reloads)

    static readonly int PaintColor = Shader.PropertyToID("_PaintColor");
    static readonly int PaintMetallic = Shader.PropertyToID("_PaintMetallic");
    static readonly int PaintSmooth = Shader.PropertyToID("_PaintSmoothness");
    static readonly int PaintDetail = Shader.PropertyToID("_PaintDetail");
    static readonly int BumpScale = Shader.PropertyToID("_BumpScale");
    static readonly int GlassTint = Shader.PropertyToID("_GlassTint");
    static readonly int GlassSmooth = Shader.PropertyToID("_GlassSmoothness");
    static readonly int TrimTint = Shader.PropertyToID("_TrimTint");
    static readonly int TrimSmooth = Shader.PropertyToID("_TrimSmoothness");
    static readonly int OtherSmooth = Shader.PropertyToID("_OtherSmoothness");
    static readonly int HeadColor = Shader.PropertyToID("_HeadColor");
    static readonly int HeadGlow = Shader.PropertyToID("_HeadGlow");
    static readonly int TailColor = Shader.PropertyToID("_TailColor");
    static readonly int TailGlow = Shader.PropertyToID("_TailGlow");
    static readonly int ArchRadius = Shader.PropertyToID("_ArchRadius");
    static readonly int RoofMode = Shader.PropertyToID("_RoofMode");
    static readonly int RoofArea = Shader.PropertyToID("_RoofArea");
    static readonly int ArchAxles = Shader.PropertyToID("_ArchAxles");
    static readonly int RoofSmooth = Shader.PropertyToID("_RoofSmoothness");
    static readonly int WellColor = Shader.PropertyToID("_WellColor");

    void OnEnable()
    {
        Apply();
    }

    void OnValidate()
    {
        if (preset != applied)
        {
            LoadPreset(preset);
            applied = preset;
        }
        Apply();
    }

    void OnDisable()
    {
        // give the renderers back their plain material values
        foreach (var r in All()) if (r != null) r.SetPropertyBlock(null);
    }

    /// <summary>Call this after changing the fields from another script.</summary>
    public void Apply()
    {
        if (block == null) block = new MaterialPropertyBlock();
        FindParts();

        // body
        foreach (var r in bodyRenderers)
        {
            if (r == null) continue;
            r.GetPropertyBlock(block);
            block.SetColor(PaintColor, paintColor);
            block.SetFloat(PaintMetallic, paintMetallic);
            block.SetFloat(PaintSmooth, paintShine);
            block.SetFloat(PaintDetail, paintVariation);
            block.SetFloat(BumpScale, surfaceDetail);
            block.SetColor(GlassTint, windowTint);
            block.SetFloat(GlassSmooth, windowShine);
            block.SetColor(TrimTint, trimTint);
            block.SetFloat(TrimSmooth, trimShine);
            block.SetFloat(OtherSmooth, otherShine);
            block.SetColor(HeadColor, headlightColor);
            block.SetFloat(HeadGlow, headlightGlow);
            block.SetColor(TailColor, tailLightColor);
            block.SetFloat(TailGlow, tailLightGlow);
            block.SetFloat(ArchRadius, wheelArchSize);
            block.SetFloat(RoofMode, (float)roof);
            block.SetVector(RoofArea, new Vector4(roofFrontEdge, roofBackEdge, roofLowestY, 0.05f));
            block.SetVector(ArchAxles, archAxles);
            block.SetFloat(RoofSmooth, blackRoofShine);
            block.SetColor(WellColor, wheelWellColor);
            r.SetPropertyBlock(block);
        }

        // wheels: the shader's "paint" region is the rim, its "trim" region is the tyre
        float tyre = Mathf.Lerp(1.6f, 0.55f, tyreDarkness);
        foreach (var r in wheelRenderers)
        {
            if (r == null) continue;
            r.GetPropertyBlock(block);
            block.SetColor(PaintColor, rimColor);
            block.SetFloat(PaintMetallic, rimMetallic);
            block.SetFloat(PaintSmooth, rimShine);
            block.SetFloat(PaintDetail, 1f);
            block.SetFloat(BumpScale, 0f);
            block.SetColor(TrimTint, new Color(tyre, tyre, tyre, 1f));
            block.SetFloat(TrimSmooth, tyreShine);
            block.SetFloat(OtherSmooth, 0.45f);
            block.SetFloat(HeadGlow, 0f);
            block.SetFloat(TailGlow, 0f);
            block.SetFloat(ArchRadius, 0f);          // no arch circle on the wheels themselves
            block.SetFloat(RoofMode, 0f);
            r.SetPropertyBlock(block);
        }
    }

    void FindParts()
    {
        if (bodyRenderers == null || bodyRenderers.Length == 0 || bodyRenderers[0] == null)
        {
            var list = new System.Collections.Generic.List<Renderer>();
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
                if (t.name == "Car Model") list.AddRange(t.GetComponentsInChildren<Renderer>(true));
            bodyRenderers = list.ToArray();
        }
        if (wheelRenderers == null || wheelRenderers.Length == 0 || wheelRenderers[0] == null)
        {
            var list = new System.Collections.Generic.List<Renderer>();
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
                if (t.name == "Wheel Model") list.AddRange(t.GetComponentsInChildren<Renderer>(true));
            wheelRenderers = list.ToArray();
        }
    }

    System.Collections.Generic.IEnumerable<Renderer> All()
    {
        if (bodyRenderers != null) foreach (var r in bodyRenderers) yield return r;
        if (wheelRenderers != null) foreach (var r in wheelRenderers) yield return r;
    }

    void LoadPreset(Preset p)
    {
        // shared defaults first
        windowTint = Color.white; windowShine = 0.85f;
        trimTint = Color.white; trimShine = 0.27f; otherShine = 0.4f;
        rimColor = new Color32(96, 101, 110, 255); rimMetallic = 0.78f; rimShine = 0.53f;
        tyreDarkness = 0.5f; tyreShine = 0.16f;
        paintVariation = 1f; surfaceDetail = 1f;

        switch (p)
        {
            case Preset.PetrolBlue:
                paintColor = new Color32(44, 88, 122, 255); paintMetallic = 0.35f; paintShine = 0.53f; break;
            case Preset.MidnightBlack:
                paintColor = new Color32(22, 23, 26, 255); paintMetallic = 0.3f; paintShine = 0.62f;
                windowTint = new Color(0.6f, 0.6f, 0.6f); rimColor = new Color32(30, 31, 34, 255); rimShine = 0.6f; break;
            case Preset.PearlWhite:
                paintColor = new Color32(214, 214, 208, 255); paintMetallic = 0.15f; paintShine = 0.55f; paintVariation = 0.8f;
                rimColor = new Color32(170, 172, 178, 255); break;
            case Preset.TunisRed:
                paintColor = new Color32(150, 20, 24, 255); paintMetallic = 0.3f; paintShine = 0.56f; break;
            case Preset.GunmetalGrey:
                paintColor = new Color32(70, 74, 80, 255); paintMetallic = 0.6f; paintShine = 0.5f;
                rimColor = new Color32(25, 26, 28, 255); break;
            case Preset.Police:
                paintColor = new Color32(225, 226, 228, 255); paintMetallic = 0.1f; paintShine = 0.5f; paintVariation = 0.7f;
                trimTint = new Color(0.55f, 0.6f, 0.9f); rimColor = new Color32(150, 152, 158, 255); break;
            case Preset.DesertSand:
                paintColor = new Color32(176, 150, 112, 255); paintMetallic = 0.2f; paintShine = 0.45f;
                rimColor = new Color32(40, 40, 42, 255); break;
            case Preset.Custom:
                break;
        }
    }
}
