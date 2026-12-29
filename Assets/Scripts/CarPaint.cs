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

    [Header("Realism (0 = off, exactly as before)")]
    [Range(0, 1), Tooltip("Clear layer on the paint, windows and lamps that mirrors the sky. Matte paint has none.")] public float varnish = 0.8f;
    [Range(0, 1), Tooltip("Tail lamps look like red glass with a light inside, instead of one flat red.")] public float lampGlass = 0.8f;
    [Range(0, 1), Tooltip("Soft dark patch on the ground under the car, so it does not float. Only in Play.")] public float groundShadow = 0.6f;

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
    static readonly int Varnish = Shader.PropertyToID("_Varnish");
    static readonly int LampGlass = Shader.PropertyToID("_LampGlass");
    static readonly int CarSky = Shader.PropertyToID("_CarSky");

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
        if (patch != null) Destroy(patch.gameObject);
        if (carpet != null) Destroy(carpet);
        patch = null;
    }

    void LateUpdate()
    {
        if (!Application.isPlaying) return;
        Shader.SetGlobalFloat(CarSky, Garage.Instance == null ? 1f : 0f);      // the garage has its own mirror picture
        MoveGroundShadow();
    }

    // ---------------------------------------------------------------- the shadow under the car

    // It is a small carpet of 3 x 6 points. Every point lies on the road by itself, so the carpet bends with
    // the road and never sinks into it at a junction or on a hill.
    const int Across = 3, Along = 6;

    Transform patch;
    Renderer patchRenderer;
    MaterialPropertyBlock patchBlock;
    Mesh carpet;
    readonly Vector3[] points = new Vector3[Across * Along];
    readonly float[] bend = new float[Across * Along];                // how much each point is above or below the flat carpet
    Vector2 carpetSize;
    Vector3 middle;                                                   // middle of the car, on the ground, seen from the car
    static Material patchMat;
    static readonly RaycastHit[] hits = new RaycastHit[8];
    static readonly int Tint = Shader.PropertyToID("_Color");

    // The ground under a point (not a car). False = nothing there.
    bool Ground(Vector3 p, float above, out float height)
    {
        int n = Physics.RaycastNonAlloc(p + Vector3.up * above, Vector3.down, hits, above + 1.7f, ~0, QueryTriggerInteraction.Ignore);
        height = float.MinValue;
        for (int i = 0; i < n; i++)
            if (hits[i].rigidbody == null && !hits[i].transform.IsChildOf(transform)) height = Mathf.Max(height, hits[i].point.y);
        return height > float.MinValue;
    }

    void MoveGroundShadow()
    {
        if (groundShadow <= 0f) { if (patch != null) patchRenderer.enabled = false; return; }
        if (patch == null && !MakeGroundShadow()) return;

        Vector3 centre = transform.TransformPoint(middle);
        float ground;
        patchRenderer.enabled = Ground(centre, 0.8f, out ground);
        if (!patchRenderer.enabled) return;
        float air = Mathf.Max(0f, centre.y - ground);                 // the shadow gets weaker when the car jumps
        centre.y = ground;

        Vector3 right = transform.right * carpetSize.x, forward = transform.forward * carpetSize.y;
        float follow = 1f - Mathf.Exp(-25f * Time.deltaTime);         // small steps of the road are smoothed
        for (int z = 0, i = 0; z < Along; z++)
            for (int x = 0; x < Across; x++, i++)
            {
                Vector3 p = centre + right * (x / (Across - 1f) - 0.5f) + forward * (z / (Along - 1f) - 0.5f);
                float h;
                float want = Ground(p, 0.8f, out h) ? h - p.y : 0f;
                if (Mathf.Abs(want) > 0.35f) want = 0f;               // a wall or a hole next to the car, not the road
                bend[i] = Mathf.Lerp(bend[i], want, follow);
                p.y += Mathf.Max(bend[i], want) + 0.035f;             // never lower than the road
                points[i] = p - centre;
            }
        carpet.vertices = points;
        carpet.RecalculateBounds();
        patch.position = centre;
        patchBlock.SetColor(Tint, new Color(0f, 0f, 0f, groundShadow * Mathf.Clamp01(1f - air / 0.7f)));
        patchRenderer.SetPropertyBlock(patchBlock);
    }

    bool MakeGroundShadow()
    {
        // Size of the car, from its own model
        FindParts();
        Bounds size = new Bounds();
        bool any = false;
        foreach (var r in bodyRenderers)
        {
            if (r == null) continue;
            Matrix4x4 toCar = transform.worldToLocalMatrix * r.transform.localToWorldMatrix;
            Bounds b = r.localBounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1));
                corner = toCar.MultiplyPoint3x4(corner);
                if (any) size.Encapsulate(corner); else { size = new Bounds(corner, Vector3.zero); any = true; }
            }
        }
        if (!any) return false;
        float ground = size.min.y;
        foreach (var r in wheelRenderers)
            if (r != null) ground = Mathf.Min(ground, transform.InverseTransformPoint(r.bounds.min).y);
        middle = new Vector3(size.center.x, ground, size.center.z);

        if (patchMat == null)
        {
            // A soft dark rectangle, drawn once and shared by all cars
            const int W = 32, H = 64;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    float dx = Mathf.Abs((x + 0.5f) / W * 2f - 1f), dy = Mathf.Abs((y + 0.5f) / H * 2f - 1f);
                    float a = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(0.45f, 1f, dx)) * Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(0.68f, 1f, dy));
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            tex.Apply();
            patchMat = new Material(Shader.Find("Sprites/Default")) { mainTexture = tex, hideFlags = HideFlags.DontSave };
        }

        var uv = new Vector2[Across * Along];
        var triangles = new int[(Across - 1) * (Along - 1) * 6];
        for (int z = 0, i = 0, t = 0; z < Along; z++)
            for (int x = 0; x < Across; x++, i++)
            {
                uv[i] = new Vector2(x / (Across - 1f), z / (Along - 1f));
                if (x == Across - 1 || z == Along - 1) continue;
                triangles[t++] = i; triangles[t++] = i + Across; triangles[t++] = i + 1;
                triangles[t++] = i + 1; triangles[t++] = i + Across; triangles[t++] = i + Across + 1;
            }
        carpet = new Mesh { name = "Ground shadow", hideFlags = HideFlags.DontSave };
        carpet.MarkDynamic();
        carpet.vertices = points;
        carpet.uv = uv;
        carpet.triangles = triangles;

        var go = new GameObject("Ground shadow of " + name) { hideFlags = HideFlags.DontSave };
        patch = go.transform;
        carpetSize = new Vector2(size.size.x * 1.35f, size.size.z * 1.15f);
        go.AddComponent<MeshFilter>().sharedMesh = carpet;
        patchRenderer = go.AddComponent<MeshRenderer>();
        patchRenderer.sharedMaterial = patchMat;
        patchRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        patchRenderer.receiveShadows = false;
        patchBlock = new MaterialPropertyBlock();
        return true;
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
            block.SetFloat(Varnish, varnish);
            block.SetFloat(LampGlass, lampGlass);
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
            block.SetFloat(Varnish, 0f);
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
