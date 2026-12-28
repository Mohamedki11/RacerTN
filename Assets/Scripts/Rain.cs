using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Rain around the camera: drops, small splashes on the ground, sound, a darker sky and shiny wet roads.
/// Put it on an empty object called "Rain". It rains during the mission legs in the list (Mission 1's drive with Eya is
/// found by itself), and stops slowly afterwards. "Rain Now" is for testing.
/// It makes everything it needs, and changes nothing in the other scripts. Untick the component = no rain at all.
/// Driving is not changed: the road only looks slippery.
/// </summary>
public class Rain : MonoBehaviour
{
    [Tooltip("For testing: it rains all the time.")]
    public bool rainNow = false;
    [Tooltip("It rains while the player is on one of these legs (MissionStop). Empty = L8_NightDrive and L9_DriveEya of Mission 1.")]
    public MissionStop[] rainDuring;

    [Header("How strong")]
    [Range(0f, 1f)] public float strength = 0.8f;
    [Tooltip("Seconds to start and to stop.")]
    public float fadeSeconds = 5f;

    [Header("Drops (fewer = better fps)")]
    [Range(100, 2000)] public int drops = 700;
    [Range(0, 200)] public int splashesPerSecond = 90;
    public Color dropColor = new Color(0.75f, 0.82f, 0.92f, 0.32f);

    [Header("Sound")]
    [Tooltip("Optional: your own rain loop. Empty = a sound made by the script.")]
    public AudioClip rainLoop;
    [Range(0f, 1f)] public float volume = 0.45f;

    [Header("Look")]
    [Range(0f, 1f)] public float darkerSky = 0.45f;
    [Range(0f, 1f)] public float wetRoads = 0.75f;
    [Tooltip("How much the cobbles of the village shine in the rain. The other ground only gets darker. 0 = off, as before.")]
    [Range(0f, 1f)] public float wetStones = 0.6f;

    /// <summary>0 = dry, 1 = full rain.</summary>
    public float Amount { get; private set; }

    const float Radius = 14f, HalfHeight = 7f, FallSpeed = 15f;
    const int MaxDrops = 2000;

    Camera cam;
    ParticleSystem dropPs, splashPs;
    ParticleSystemRenderer dropRenderer, splashRenderer;
    bool falling;
    Material dropMat, splashMat;
    Texture2D dropTex, splashTex;
    AudioClip madeClip;
    AudioSource sound;
    readonly ParticleSystem.Particle[] buf = new ParticleSystem.Particle[MaxDrops];
    readonly RaycastHit[] hit = new RaycastHit[1];
    float splashDebt;

    MissionPickup knownMission;
    List<MissionPickup.StopInfo> knownStops;
    int knownLeg = -1;
    float legSince, nextUntil;

    // What the world looked like before the rain
    bool worldChanged;
    float fogDensity, fogEnd;
    class Road { public Material mat; public float smooth; public Color tint; }
    List<Road> roads;
    class Ground { public TerrainLayer layer; public float smooth; public Vector4 colour; public bool stone; }
    List<Ground> grounds;
    float groundWet = -1f;
    bool skyChanged;
    DefaultReflectionMode skyMode;
    Texture skyPicture;

    void Start()
    {
        if (rainDuring == null || rainDuring.Length == 0)
        {
            var found = new List<MissionStop>();
            foreach (var s in FindObjectsByType<MissionStop>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (s.name == "L8_NightDrive" || s.name == "L9_DriveEya") found.Add(s);
            rainDuring = found.ToArray();
        }
    }

    // ---------------------------------------------------------------- when

    bool ShouldRain()
    {
        if (rainNow) return true;
        var m = MissionManager.Instance;
        if (m == null || m.Current == null || rainDuring == null) return false;
        if (m.Current != knownMission) { knownMission = m.Current; knownStops = knownMission.GetStops(); knownLeg = -1; }
        int i = m.StopIndex;
        if (i != knownLeg) { knownLeg = i; legSince = Time.time; nextUntil = 0f; }
        // "That night" on the black screen: look at the leg that comes next, so it already rains (or is already dry) when the picture opens
        bool hasNext = i >= 0 && i + 1 < knownStops.Count && knownStops[i].stop != null && knownStops[i].stop.fadeToBlack;
        if (hasNext && ScreenFader.Blocking && Time.time - legSince > 1.5f) nextUntil = Time.time + 1.5f;
        if (hasNext && Time.time < nextUntil) i++;
        if (i < 0 || i >= knownStops.Count || knownStops[i].stop == null) return false;
        foreach (var s in rainDuring) if (s == knownStops[i].stop) return true;
        return false;
    }

    // After the other scripts: the time of day writes the light in Update, the rain makes it darker here
    void LateUpdate()
    {
        float target = ShouldRain() ? strength : 0f;
        // (while the screen is black the rain is simply there, so a leg that starts at night starts wet)
        Amount = ScreenFader.Blocking ? target : Mathf.MoveTowards(Amount, target, Time.deltaTime / Mathf.Max(0.1f, fadeSeconds));
        if (Amount <= 0f)
        {
            if (falling) Show(false);
            RestoreWorld();
            return;
        }
        if (cam == null) cam = Camera.main;
        if (cam == null) return;
        if (dropPs == null) Make();
        if (!falling) Show(true);

        float day = TimeOfDay.Instance != null ? TimeOfDay.Instance.Daylight : 1f;
        MoveDrops(day);
        Splash(day);
        DarkenWorld(day);
        sound.volume = Amount * volume * SoundMix.World;
    }

    void Show(bool on)
    {
        falling = on;
        dropRenderer.enabled = on;
        splashRenderer.enabled = on;
        if (on)
        {
            dropPs.Play();
            splashPs.Play();
            FillDrops();
            sound.Play();
        }
        else
        {
            dropPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            splashPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            sound.Stop();
        }
    }

    // ---------------------------------------------------------------- drops

    // The same drops all the time: one that you leave behind comes back on the other side of the box around the camera
    void MoveDrops(float day)
    {
        Vector3 c = cam.transform.position;
        int n = dropPs.GetParticles(buf);
        for (int i = 0; i < n; i++)
        {
            Vector3 p = buf[i].position;
            p.x = c.x + Wrap(p.x - c.x, Radius);
            p.z = c.z + Wrap(p.z - c.z, Radius);
            p.y = c.y + Wrap(p.y - c.y, HalfHeight);
            buf[i].position = p;
        }
        dropPs.SetParticles(buf, n);
        Color col = dropColor;
        float light = Mathf.Lerp(0.45f, 1f, day);                  // the drops don't shine at night
        dropMat.color = new Color(col.r * light, col.g * light, col.b * light, col.a * Amount);
    }

    static float Wrap(float d, float r) { return Mathf.Repeat(d + r, 2f * r) - r; }

    void FillDrops()
    {
        int n = Mathf.Clamp(drops, 1, MaxDrops);
        Vector3 c = cam.transform.position;
        dropPs.Clear();
        dropPs.Emit(n);
        n = dropPs.GetParticles(buf);
        for (int i = 0; i < n; i++)
        {
            buf[i].position = c + new Vector3(Random.Range(-Radius, Radius), Random.Range(-HalfHeight, HalfHeight), Random.Range(-Radius, Radius));
            buf[i].velocity = new Vector3(1.6f, -FallSpeed * Random.Range(0.85f, 1.15f), 0.8f);
            buf[i].startLifetime = 100000f;
            buf[i].remainingLifetime = 100000f;
        }
        dropPs.SetParticles(buf, n);
    }

    void Splash(float day)
    {
        float light = Mathf.Lerp(0.4f, 1f, day);
        splashMat.color = new Color(0.85f * light, 0.9f * light, light, 0.4f * Amount);
        splashDebt = Mathf.Min(splashDebt + splashesPerSecond * Amount * Time.deltaTime, 8f);
        while (splashDebt >= 1f)
        {
            splashDebt -= 1f;
            Vector3 from = cam.transform.position + cam.transform.forward * 7f;
            from += new Vector3(Random.Range(-9f, 9f), 0f, Random.Range(-9f, 9f));
            from.y = cam.transform.position.y + 1f;
            if (Physics.RaycastNonAlloc(from, Vector3.down, hit, 12f, ~0, QueryTriggerInteraction.Ignore) == 0 || hit[0].normal.y < 0.7f) continue;
            var e = new ParticleSystem.EmitParams();
            e.position = hit[0].point + Vector3.up * 0.03f;
            e.velocity = Vector3.zero;
            splashPs.Emit(e, 1);
        }
    }

    // ---------------------------------------------------------------- the world gets wet and dark

    void DarkenWorld(float day)
    {
        if (!worldChanged)
        {
            worldChanged = true;
            fogDensity = RenderSettings.fogDensity;
            fogEnd = RenderSettings.fogEndDistance;
            if (roads == null) FindRoads();
        }
        float dark = 1f - darkerSky * Amount;
        if (TimeOfDay.Instance != null && TimeOfDay.Instance.isActiveAndEnabled)       // it writes these again every frame, so they never get darker and darker
        {
            if (RenderSettings.sun != null) RenderSettings.sun.intensity *= (1f - 0.2f * Amount) * Mathf.Lerp(1f, dark, day);
            RenderSettings.ambientIntensity *= Mathf.Lerp(1f, dark, 0.5f);
            TimeOfDay.Instance.Overcast = Amount;                 // Real sky: the clouds close
            var sky = RenderSettings.skybox;
            if (sky != null && sky.shader.name == "RacerTN/SkyBlend") sky.SetFloat("_Exposure", sky.GetFloat("_Exposure") * dark);
        }
        RenderSettings.fogDensity = fogDensity * (1f + 0.8f * Amount);
        RenderSettings.fogEndDistance = fogEnd * (1f - 0.35f * Amount);

        WetGround();
        foreach (var r in roads)
        {
            r.mat.SetFloat("_Smoothness", Mathf.Lerp(r.smooth, Mathf.Max(r.smooth, wetRoads), Amount));
            float t = 1f - 0.3f * Amount * wetRoads;               // wet asphalt is darker
            r.mat.SetColor("_Tint", new Color(r.tint.r * t, r.tint.g * t, r.tint.b * t, r.tint.a));
        }
    }

    // The ground gets darker, and the stones shine
    void WetGround()
    {
        if (wetStones <= 0f && groundWet <= 0f) return;
        if (grounds == null)
        {
            grounds = new List<Ground>();
            foreach (var t in Terrain.activeTerrains)
                foreach (var l in t.terrainData.terrainLayers)
                {
                    if (l == null || grounds.Exists(g => g.layer == l)) continue;
                    string n = l.name.ToLowerInvariant();
                    bool stone = n.Contains("cobble") || n.Contains("stone");      // the lanes of the village, not the plain grey ground
                    grounds.Add(new Ground { layer = l, smooth = l.smoothness, colour = l.diffuseRemapMax, stone = stone });
                }
        }
        float wet = wetStones > 0f ? Amount : 0f;
        if (Mathf.Abs(wet - groundWet) > 0.02f || (wet == strength && groundWet != wet))        // only when it really changes
        {
            groundWet = wet;
            foreach (var g in grounds)
            {
                g.layer.smoothness = Mathf.Lerp(g.smooth, g.stone ? Mathf.Max(g.smooth, wetStones) : g.smooth, wet);
                float dark = Mathf.Lerp(1f, g.stone ? 0.7f : 0.8f, wet);
                g.layer.diffuseRemapMax = new Vector4(g.colour.x * dark, g.colour.y * dark, g.colour.z * dark, g.colour.w);
            }
        }

        // What the wet stones mirror: the live sky that SeaReflection makes for the sea, not the old frozen one
        if (!skyChanged && Garage.Instance == null && Shader.GetGlobalFloat("_SeaReflectionOn") > 0.5f)
        {
            Texture sky = Shader.GetGlobalTexture("_SeaReflection");
            if (sky == null) return;
            skyChanged = true;
            skyMode = RenderSettings.defaultReflectionMode;
            skyPicture = RenderSettings.customReflectionTexture;
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
            RenderSettings.customReflectionTexture = sky;
        }
    }

    void FindRoads()
    {
        roads = new List<Road>();
        var seen = new HashSet<Material>();
        foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            foreach (var m in r.sharedMaterials)
                if (m != null && m.shader.name == "RacerTN/Road" && seen.Add(m))
                    roads.Add(new Road { mat = m, smooth = m.GetFloat("_Smoothness"), tint = m.GetColor("_Tint") });
    }

    void RestoreWorld()
    {
        if (!worldChanged) return;
        worldChanged = false;
        if (TimeOfDay.Instance != null) TimeOfDay.Instance.Overcast = 0f;
        RenderSettings.fogDensity = fogDensity;
        RenderSettings.fogEndDistance = fogEnd;
        if (skyChanged && Garage.Instance == null)
        {
            RenderSettings.defaultReflectionMode = skyMode;
            RenderSettings.customReflectionTexture = skyPicture;
        }
        skyChanged = false;
        if (grounds != null)
            foreach (var g in grounds)
                if (g.layer != null) { g.layer.smoothness = g.smooth; g.layer.diffuseRemapMax = g.colour; }
        grounds = null;
        groundWet = -1f;
        if (roads != null)
            foreach (var r in roads)
                if (r.mat != null) { r.mat.SetFloat("_Smoothness", r.smooth); r.mat.SetColor("_Tint", r.tint); }
    }

    void OnDisable()
    {
        Amount = 0f;
        if (falling && dropPs != null && splashPs != null) Show(false);
        RestoreWorld();                                            // the road material is a file of the project: leave it as it was
    }

    void OnDestroy()
    {
        Destroy(dropMat); Destroy(splashMat); Destroy(dropTex); Destroy(splashTex); Destroy(madeClip);
    }

    // ---------------------------------------------------------------- making the drops, the splashes and the sound

    void Make()
    {
        // soft on every side; the particle itself is stretched into a thin streak
        dropTex = Picture(32, 32, (x, y) => Mathf.Sin(x * Mathf.PI) * Mathf.Sin(y * Mathf.PI));
        // a small ring
        splashTex = Picture(32, 32, (x, y) =>
        {
            float d = new Vector2(x * 2f - 1f, y * 2f - 1f).magnitude;
            return Mathf.Clamp01(1f - Mathf.Abs(d - 0.7f) / 0.22f);
        });
        var shader = Shader.Find("Sprites/Default");               // always in the build, and can be see-through
        dropMat = new Material(shader) { mainTexture = dropTex };
        splashMat = new Material(shader) { mainTexture = splashTex };

        dropPs = NewSystem("Rain Drops", MaxDrops, dropMat, out dropRenderer);
        var main = dropPs.main;
        main.startLifetime = 100000f;
        main.startSize = 0.022f;
        main.startSpeed = 0f;
        dropRenderer.renderMode = ParticleSystemRenderMode.Stretch;
        dropRenderer.velocityScale = 0.035f;
        dropRenderer.lengthScale = 1f;

        splashPs = NewSystem("Rain Splashes", 120, splashMat, out splashRenderer);
        main = splashPs.main;
        main.startLifetime = 0.28f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.1f, 0.22f);
        main.startSpeed = 0f;
        splashRenderer.renderMode = ParticleSystemRenderMode.HorizontalBillboard;
        var size = splashPs.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.25f, 1f, 1f));
        var color = splashPs.colorOverLifetime;
        color.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
        color.color = g;

        if (rainLoop == null) madeClip = RainSound();
        sound = gameObject.AddComponent<AudioSource>();
        sound.clip = rainLoop != null ? rainLoop : madeClip;
        sound.loop = true;
        sound.playOnAwake = false;
        sound.spatialBlend = 0f;
        sound.volume = 0f;
    }

    ParticleSystem NewSystem(string name, int max, Material mat, out ParticleSystemRenderer r)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = max;
        main.loop = true;
        main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
        var emission = ps.emission;
        emission.enabled = false;
        var shape = ps.shape;
        shape.enabled = false;
        r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.maxParticleSize = 1f;
        return ps;
    }

    static Texture2D Picture(int w, int h, System.Func<float, float, float> alpha)
    {
        var t = new Texture2D(w, h, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
        var px = new Color[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) px[y * w + x] = new Color(1f, 1f, 1f, alpha((x + 0.5f) / w, (y + 0.5f) / h));
        t.SetPixels(px);
        t.Apply();
        return t;
    }

    // Steady hiss (filtered noise) plus many single drops. 7 seconds, and the end runs into the start without a click.
    static AudioClip RainSound()
    {
        float[] data = RainSamples(32000, 7f);
        var clip = AudioClip.Create("Rain", data.Length, 1, 32000, false);
        clip.SetData(data, 0);
        return clip;
    }

    public static float[] RainSamples(int rate, float seconds)
    {
        var rnd = new System.Random(7);
        int n = (int)(rate * seconds), fade = rate / 2;
        var raw = new float[n + fade];
        float low = 0f, lower = 0f;
        for (int i = 0; i < raw.Length; i++)
        {
            float white = (float)rnd.NextDouble() * 2f - 1f;
            low += (white - low) * 0.45f;                          // without the sharpest part
            lower += (low - lower) * 0.05f;                        // without the rumble
            raw[i] = (low - lower) * 0.22f;
        }
        int count = (int)(seconds * 170f);
        for (int d = 0; d < count; d++)
        {
            int at = rnd.Next(raw.Length - rate / 40);
            float loud = 0.03f + 0.16f * (float)System.Math.Pow(rnd.NextDouble(), 4.0);
            float pitch = 900f + 2600f * (float)rnd.NextDouble();
            for (int i = 0; i < rate / 40; i++)
            {
                float t = i / (float)rate;
                raw[at + i] += Mathf.Sin(t * pitch * 6.2832f) * Mathf.Exp(-t * 320f) * loud;
            }
        }
        var data = new float[n];
        for (int i = 0; i < n; i++)
        {
            if (i >= fade) { data[i] = raw[i]; continue; }
            float k = i / (float)fade * Mathf.PI * 0.5f;
            data[i] = raw[i] * Mathf.Sin(k) + raw[n + i] * Mathf.Cos(k);
        }
        return data;
    }
}
