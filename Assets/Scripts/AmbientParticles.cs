using UnityEngine;
using UnityEngine.Rendering;

// Life in the air around the camera: floating dust/pollen specks and a few falling leaves.
// Put it on any object in the scene (for example an empty "Ambient Particles" object). It finds the camera itself,
// makes its own textures and materials, and follows the camera. The leaves follow the Tree Wind (direction,
// strength), so a storm blows them faster. About 300 tiny particles: practically free.
public class AmbientParticles : MonoBehaviour
{
    [Header("Dust and pollen")]
    public bool dust = true;
    [Range(0, 1000)] public int dustCount = 300;
    [Tooltip("How far around the camera the specks float (m).")]
    public float dustRadius = 10f;
    [Range(0.01f, 0.2f)] public float dustSize = 0.05f;
    public Color dustColor = new Color(1f, 0.93f, 0.78f, 0.35f);

    [Header("Falling leaves")]
    public bool leaves = true;
    [Range(0, 300)] public int leafCount = 60;
    public float leafRadius = 14f;
    [Range(0.05f, 0.5f)] public float leafSize = 0.16f;
    public Color leafGreen = new Color(0.42f, 0.5f, 0.25f);
    public Color leafDry = new Color(0.62f, 0.5f, 0.28f);

    [Header("Day and night")]
    [Tooltip("Specks fade when the sun is low or off.")]
    public bool fadeAtNight = true;

    Camera cam;
    ParticleSystem dustPs, leafPs;
    float nextUpdate;
    ParticleSystem.Particle[] buf;
    const float DustHalfHeight = 3f, LeafHalfHeight = 5f;

    void Start()
    {
        cam = Camera.main;
        if (dust) dustPs = MakeDust();
        if (leaves) leafPs = MakeLeaves();
        UpdateWindAndLight();
    }

    void LateUpdate()
    {
        if (cam == null) { cam = Camera.main; if (cam == null) return; }
        Vector3 c = cam.transform.position;
        transform.position = c;                                  // the emitters follow the camera
        // Particles live in the world (you drive through them). The ones you leave behind are moved back to the
        // other side of the box around the camera, so there are always some around you, even at full speed.
        Wrap(dustPs, c + Vector3.up * 1f, dustRadius, DustHalfHeight);
        Wrap(leafPs, c + Vector3.up * 3f, leafRadius, LeafHalfHeight);
        if (Time.time >= nextUpdate) { nextUpdate = Time.time + 0.5f; ApplySettings(); UpdateWindAndLight(); }
    }

    void Wrap(ParticleSystem ps, Vector3 center, float r, float hy)
    {
        if (ps == null) return;
        int max = ps.main.maxParticles;
        if (buf == null || buf.Length < max) buf = new ParticleSystem.Particle[Mathf.Max(max, 1000)];
        int n = ps.GetParticles(buf);
        bool moved = false;
        for (int i = 0; i < n; i++)
        {
            Vector3 p = buf[i].position, d = p - center;
            if (d.x > r) { p.x -= 2f * r; moved = true; } else if (d.x < -r) { p.x += 2f * r; moved = true; }
            if (d.z > r) { p.z -= 2f * r; moved = true; } else if (d.z < -r) { p.z += 2f * r; moved = true; }
            if (d.y > hy) { p.y -= 2f * hy; moved = true; } else if (d.y < -hy) { p.y += 2f * hy; moved = true; }
            buf[i].position = p;
        }
        if (moved) ps.SetParticles(buf, n);
    }

    // Your Inspector changes apply while playing (count, size, area)
    void ApplySettings()
    {
        if (dustPs != null)
        {
            dustPs.gameObject.SetActive(dust);
            var main = dustPs.main; main.maxParticles = Mathf.Max(1, dustCount);
            main.startSize = new ParticleSystem.MinMaxCurve(dustSize * 0.5f, dustSize * 1.4f);
            var em = dustPs.emission; em.rateOverTime = dustCount / 8f;
            var sh = dustPs.shape; sh.scale = new Vector3(dustRadius * 2f, DustHalfHeight * 2f, dustRadius * 2f);
        }
        else if (dust) dustPs = MakeDust();
        if (leafPs != null)
        {
            leafPs.gameObject.SetActive(leaves);
            var main = leafPs.main; main.maxParticles = Mathf.Max(1, leafCount);
            main.startSize = new ParticleSystem.MinMaxCurve(leafSize * 0.7f, leafSize * 1.3f);
            var em = leafPs.emission; em.rateOverTime = leafCount / 10f;
            var sh = leafPs.shape; sh.scale = new Vector3(leafRadius * 2f, LeafHalfHeight * 2f, leafRadius * 2f);
        }
        else if (leaves) leafPs = MakeLeaves();
    }

    // ------------------------------------------------------------------ setup

    ParticleSystem MakeDust()
    {
        var ps = NewSystem("Dust", dustCount, MakeMaterial(MakeDot(), true));
        var main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(6f, 10f);
        main.startSize = new ParticleSystem.MinMaxCurve(dustSize * 0.5f, dustSize * 1.4f);
        main.startColor = dustColor;
        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(dustRadius * 2f, DustHalfHeight * 2f, dustRadius * 2f);
        shape.position = new Vector3(0f, 1f, 0f);
        var em = ps.emission; em.rateOverTime = dustCount / 8f;
        var noise = ps.noise;                                  // lazy floating
        noise.enabled = true; noise.strength = 0.25f; noise.frequency = 0.35f; noise.scrollSpeed = 0.15f;
        FadeInOut(ps, 1f);
        ps.Play();
        return ps;
    }

    ParticleSystem MakeLeaves()
    {
        var ps = NewSystem("Leaves", leafCount, MakeMaterial(MakeLeaf(), false));
        var main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(8f, 13f);
        main.startSize = new ParticleSystem.MinMaxCurve(leafSize * 0.7f, leafSize * 1.3f);
        main.startColor = new ParticleSystem.MinMaxGradient(leafGreen, leafDry);
        main.startRotation3D = true;
        main.startRotationX = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startRotationY = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startRotationZ = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.gravityModifier = 0.02f;
        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(leafRadius * 2f, LeafHalfHeight * 2f, leafRadius * 2f);
        shape.position = new Vector3(0f, 3f, 0f);
        var em = ps.emission; em.rateOverTime = leafCount / 10f;
        var rot = ps.rotationOverLifetime;                     // tumbling
        rot.enabled = true; rot.separateAxes = true;
        rot.x = new ParticleSystem.MinMaxCurve(-3f, 3f);
        rot.y = new ParticleSystem.MinMaxCurve(-2f, 2f);
        rot.z = new ParticleSystem.MinMaxCurve(-3f, 3f);
        var noise = ps.noise;                                  // fluttering
        noise.enabled = true; noise.strength = 0.6f; noise.frequency = 0.5f; noise.scrollSpeed = 0.3f;
        FadeInOut(ps, 1f);
        var r = ps.GetComponent<ParticleSystemRenderer>();
        r.alignment = ParticleSystemRenderSpace.World;         // a flat leaf turning in 3D, not a sprite facing you
        ps.Play();
        return ps;
    }

    ParticleSystem NewSystem(string name, int max, Material mat)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.loop = true;
        main.playOnAwake = true;
        main.prewarm = true;
        main.maxParticles = Mathf.Max(1, max);
        main.simulationSpace = ParticleSystemSimulationSpace.World;   // they stay in the air when the car moves
        main.startSpeed = 0f;
        var vel = ps.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(0f, 0f);
        vel.y = new ParticleSystem.MinMaxCurve(0f, 0f);
        vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);
        var r = ps.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.renderMode = ParticleSystemRenderMode.Billboard;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        return ps;
    }

    static void FadeInOut(ParticleSystem ps, float alpha)
    {
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(alpha, 0.2f), new GradientAlphaKey(alpha, 0.8f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
    }

    // ------------------------------------------------------------------ wind and light

    void UpdateWindAndLight()
    {
        // Wind from the Tree Wind object (if there is one): the leaves drift with it, the dust a little
        Vector3 dir = new Vector3(0.34f, 0f, 0.94f); float strength = 1f;
        var w = TreeWind.Instance;
        if (w != null)
        {
            float a = w.direction * Mathf.Deg2Rad;
            dir = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
            strength = w.strength;
        }
        if (leafPs != null)
        {
            var v = leafPs.velocityOverLifetime;
            Vector3 lo = dir * 0.4f * strength, hi = dir * 1.4f * strength;
            v.x = new ParticleSystem.MinMaxCurve(Mathf.Min(lo.x, hi.x), Mathf.Max(lo.x, hi.x));
            v.y = new ParticleSystem.MinMaxCurve(-0.9f, -0.4f);          // falling
            v.z = new ParticleSystem.MinMaxCurve(Mathf.Min(lo.z, hi.z), Mathf.Max(lo.z, hi.z));
        }
        if (dustPs != null)
        {
            var v = dustPs.velocityOverLifetime;
            Vector3 d = dir * 0.25f * strength;
            v.x = new ParticleSystem.MinMaxCurve(d.x - 0.05f, d.x + 0.05f);
            v.y = new ParticleSystem.MinMaxCurve(-0.03f, 0.05f);
            v.z = new ParticleSystem.MinMaxCurve(d.z - 0.05f, d.z + 0.05f);

            float light = 1f;
            Light sun = RenderSettings.sun;
            if (fadeAtNight && sun != null)
            {
                float up = Mathf.Clamp01(-sun.transform.forward.y * 3f);     // sun height above the horizon
                light = sun.enabled ? up * Mathf.Clamp01(sun.intensity) : 0f;
            }
            var main = dustPs.main;
            Color c = dustColor; c.a *= Mathf.Lerp(0.15f, 1f, light);
            main.startColor = c;
        }
    }

    // ------------------------------------------------------------------ textures and materials (made in code)

    static Texture2D MakeDot()
    {
        const int S = 32;
        var t = new Texture2D(S, S, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, name = "AmbientDot" };
        for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(S / 2f, S / 2f)) / (S / 2f);
                float a = Mathf.Clamp01(1f - d); a *= a;
                t.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
        t.Apply();
        return t;
    }

    static Texture2D MakeLeaf()
    {
        const int S = 64;
        var t = new Texture2D(S, S, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, name = "AmbientLeaf" };
        for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                float u = (x + 0.5f) / S * 2f - 1f, v = (y + 0.5f) / S * 2f - 1f;   // leaf along v
                float half = 0.42f * Mathf.Sin(Mathf.Clamp01((v + 0.95f) / 1.9f) * Mathf.PI);   // pointed at both ends
                float inside = Mathf.Clamp01((half - Mathf.Abs(u)) * 30f);
                float stem = (Mathf.Abs(u) < 0.05f && v < -0.8f && v > -1f) ? 1f : 0f;
                float vein = Mathf.Abs(u) < 0.035f ? 0.75f : 1f;
                float shade = 0.85f + 0.15f * (1f - Mathf.Abs(u) / 0.42f);
                float a = Mathf.Max(inside, stem);
                t.SetPixel(x, y, new Color(shade * vein, shade * vein, shade * vein, a));
            }
        t.Apply();
        return t;
    }

    // additive = glowing specks (dust). Otherwise a cut-out leaf, lit by the sun.
    static Material MakeMaterial(Texture2D tex, bool additive)
    {
        Shader sh = Shader.Find(additive ? "Universal Render Pipeline/Particles/Unlit" : "Universal Render Pipeline/Particles/Simple Lit");
        if (sh == null) sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        var m = new Material(sh) { name = additive ? "AmbientDust" : "AmbientLeaves" };
        m.SetTexture("_BaseMap", tex);
        m.SetColor("_BaseColor", Color.white);
        if (additive)
        {
            m.SetFloat("_Surface", 1f);                 // transparent
            m.SetFloat("_Blend", 2f);                   // additive
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)BlendMode.One);
            m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            m.SetFloat("_DstBlendAlpha", (float)BlendMode.One);
            m.SetFloat("_ZWrite", 0f);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)RenderQueue.Transparent;
        }
        else
        {
            m.SetFloat("_Surface", 0f);                 // opaque cut-out: sorts perfectly, cheap
            m.SetFloat("_AlphaClip", 1f);
            m.SetFloat("_Cutoff", 0.5f);
            m.SetFloat("_Cull", 0f);                    // both sides
            m.EnableKeyword("_ALPHATEST_ON");
            m.renderQueue = (int)RenderQueue.AlphaTest;
        }
        return m;
    }
}
