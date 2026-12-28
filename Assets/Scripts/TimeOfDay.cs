using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Day and night. Moves the sun (and the moon at night), and changes light colour, fog, ambient light and the sky.
///
/// Put it on an empty GameObject (for example "TimeOfDay"). It finds the sun by itself.
///
/// TIME CONTROL
///   - In the Inspector: drag "Hour" (0 to 24) while the game runs, or tick "Freeze Time".
///   - Keys: [ and ] go back / forward one hour, \ freezes or unfreezes time.
///   - From code:  TimeOfDay.Instance.SetHour(22f);            // jump to 22:00 right now
///                 TimeOfDay.Instance.GoToHour(22f, 3f);       // fast-forward to 22:00 in 3 seconds
///   - Right-click the component title for quick buttons (sunrise, noon, sunset, midnight).
/// Sun path: rises in the east (+X), is highest at 12:00, sets in the west. Change "Sun Yaw" to turn it.
/// </summary>
public class TimeOfDay : MonoBehaviour
{
    public static TimeOfDay Instance { get; private set; }

    public enum SkyMode { KeepCurrentSkybox, ProceduralSky, BlendedHdri, RealSky }

    [Header("Time")]
    [Range(0f, 24f)] public float hour = 17.5f;
    [Tooltip("Real minutes for one full day of 24 hours.")]
    [SerializeField] float dayLengthMinutes = 16f;
    public bool freezeTime = false;
    [SerializeField] bool debugKeys = true;
    [SerializeField] bool showClock = true;

    [Header("Sun and moon")]
    [Tooltip("Leave empty: the sun set in Lighting settings, or the first Directional Light, is used.")]
    [SerializeField] Light sun;
    [Tooltip("Direction the sun path points. 270 = rises in the east, sets in the west.")]
    [SerializeField] float sunYaw = 270f;
    [SerializeField] float sunIntensity = 1.6f;
    [SerializeField] float moonIntensity = 0.12f;
    [SerializeField] Color moonColor = new Color(0.55f, 0.65f, 1f);
    [Tooltip("Sun colour by height: left = at the horizon, right = high in the sky.")]
    [SerializeField] Gradient sunColor = DefaultSunColor();
    [Tooltip("Sun strength by height (0 = horizon, 1 = high), multiplied by Sun Intensity.")]
    [SerializeField] AnimationCurve sunStrength = DefaultSunStrength();

    [Tooltip("Higher = the sun gets strong more slowly after sunrise, so mornings and evenings stay soft.")]
    [SerializeField] float sunRampPower = 1.8f;
    [Tooltip("How much clouds weaken the sun (Sky Mode = BlendedHdri). 0 = not at all.")]
    [Range(0f, 1f)] [SerializeField] float cloudSunDimming = 0.4f;

    [Header("Sky")]
    [Tooltip("ProceduralSky: a plain day / night sky that follows the sun. KeepCurrentSkybox: keep your HDRI and only dim it. BlendedHdri: fades between your day, sunset and night HDRIs and adds moving clouds.")]
    [SerializeField] SkyMode skyMode = SkyMode.ProceduralSky;
    [Tooltip("Keep Current Skybox only: how bright the sky is at night (0 to 1).")]
    [SerializeField] float nightExposure = 0.1f;
    [Tooltip("Keep Current Skybox only: slow turning of the sky in degrees per game hour (needs a skybox with a Rotation setting).")]
    [SerializeField] float skyDriftDegreesPerHour = 1.5f;

    [Header("Blended HDRI sky (Sky Mode = BlendedHdri)")]
    [Tooltip("Daytime sky. Pick one where the sun is hidden or high, because the sun in the photo does not move.")]
    [SerializeField] Texture2D dayHdri;
    [Tooltip("Sunrise / sunset sky. Used for both, turned around by 180 degrees for sunrise.")]
    [SerializeField] Texture2D duskHdri;
    [SerializeField] Texture2D nightHdri;
    [SerializeField] float hdriExposure = 1f;
    [Tooltip("How bright the night sky is. Lower = darker night sky and dimmer stars. The day and sunset skies are not affected.")]
    [Range(0f, 1.5f)] [SerializeField] float nightSkyBrightness = 0.5f;
    [Tooltip("If you leave Night Hdri empty, the day or sunset photo is used and darkened to this brightness at night.")]
    [Range(0f, 1f)] [SerializeField] float singleHdriNightBrightness = 0.05f;
    [Tooltip("Turns each photo around (degrees). Use Dusk Yaw to line up the sun in the sunset photo with the real sunset.")]
    [SerializeField] float dayYaw = 0f;
    [SerializeField] float duskYaw = 0f;
    [SerializeField] float nightYaw = 0f;
    [Tooltip("Sun and moon discs drawn on top of the sky, following the light.")]
    [SerializeField] float sunDiscSize = 1.2f;
    [SerializeField] float sunDiscBrightness = 25f;
    [SerializeField] float moonDiscSize = 1.8f;
    [SerializeField] float moonDiscBrightness = 6f;
    [SerializeField] float discGlow = 0.25f;
    [Header("Clouds (Sky Mode = BlendedHdri)")]
    [Range(0f, 1f)] [SerializeField] float cloudAmount = 0.4f;
    [SerializeField] float cloudScale = 1.5f;
    [Range(0f, 1f)] [SerializeField] float cloudOpacity = 0.85f;
    [Tooltip("How fast the clouds drift.")]
    [SerializeField] float cloudSpeed = 0.01f;
    [Tooltip("Wind direction in degrees.")]
    [SerializeField] float windDirection = 45f;
    [SerializeField] float cloudBrightness = 1.2f;
    [SerializeField] Color nightCloudColor = new Color(0.04f, 0.05f, 0.09f);

    [Header("Real sky (Sky Mode = RealSky)")]
    [Tooltip("The photos of the day. RacerTN > Set Up Real Sky fills them in.")]
    [SerializeField] Texture2D skyDawn;
    [SerializeField] Texture2D skySunrise, skyMorning, skyMidday, skyAfternoon, skySunset, skyRain;
    [Tooltip("Strength of the sun at midday.")]
    [SerializeField] float realSunIntensity = 1.9f;
    [Tooltip("How high the sun climbs at 12:00, in degrees. Low = long shadows. The photos were taken at about 35.")]
    [Range(15f, 85f)] [SerializeField] float noonSunHeight = 38f;
    [Tooltip("Sunrise and sunset stay where they are, but at noon the sun stands on the other side.")]
    [SerializeField] bool noonOtherSide = false;
    [Tooltip("Size of the sun in degrees.")]
    [SerializeField] float realSunSize = 0.8f;
    [Tooltip("How fast the clouds of the photos drift. 0 = they stand still. Uses Wind Direction.")]
    [Range(0f, 3f)] [SerializeField] float cloudDrift = 1f;
    [Tooltip("How bright the sky is, and the light that comes from it.")]
    [SerializeField] float realSkyBrightness = 1f;
    [Tooltip("Warm light, blue shadows and more contrast by day. 0 = off. The night is not touched.")]
    [Range(0f, 1f)] [SerializeField] float colorGrading = 0.5f;

    [Header("Light in the shade")]
    [Tooltip("Brighter shade by day, a bit less around noon. 0 = off, exactly as before. Sunset, rain and night are not touched.")]
    [Range(0f, 1f)] [SerializeField] float shadeLight = 0.5f;
    [Tooltip("Warmer sun and walls by day. It fades out when the sun is orange by itself. 0 = off. The walls need Color Grading above 0.")]
    [Range(0f, 1f)] [SerializeField] float warmth = 0.5f;

    [Header("Sun rays (only a drawing, they give no light)")]
    [Tooltip("The glow and rays you see when you look at the sun. 0 = off, 0.35 = soft, 0.7 = medium, 1.15 = strong. Needs SunFlare.shader in a Resources folder.")]
    [Range(0f, 1.5f)] [SerializeField] float sunRays = 0.7f;
    [Tooltip("The coloured circles of a camera lens. 0 = none.")]
    [Range(0f, 1.5f)] [SerializeField] float lensCircles = 0f;

    [Header("Atmosphere")]
    [SerializeField] bool controlFog = true;
    [SerializeField] Color dayFog = new Color(0.62f, 0.72f, 0.82f);
    [SerializeField] Color duskFog = new Color(0.85f, 0.55f, 0.40f);
    [SerializeField] Color nightFog = new Color(0.03f, 0.05f, 0.10f);
    [Tooltip("Ambient light strength by day and night. Works when Lighting > Environment > Source is Skybox.")]
    [SerializeField] float dayAmbient = 1f;
    [SerializeField] float nightAmbient = 0.08f;
    [SerializeField] float dayReflection = 1f;
    [SerializeField] float nightReflection = 0.1f;
    [Tooltip("Ambient light and reflections are recalculated this often (seconds). It is the costly part.")]
    [SerializeField] float ambientUpdateSeconds = 3f;

    /// <summary>0 = full night, 1 = full day. Headlights and street lamps will read this.</summary>
    public float Daylight { get; private set; } = 1f;
    public bool IsNight => Daylight < 0.35f;
    public float Hour => hour;

    Material skyMat;
    bool hasExposure, hasRotation;
    float baseExposure = 1f, baseRotation;
    float ambientTimer;
    bool going;
    float goHour, goTarget, goRate;
    Vector2 cloudOffset;
    bool dimmedNight;
    float drift;
    Volume grade;
    ColorAdjustments gradeColor;
    SplitToning gradeTone;
    GameObject flare;
    bool flareMissing;

    /// <summary>0 = the sky of the hour, 1 = the rain sky. The rain sets it (RealSky only).</summary>
    public float Overcast { get; set; }

    bool Blended => skyMode == SkyMode.BlendedHdri || skyMode == SkyMode.RealSky;
    // Without its photos the real sky falls back to the old one
    bool Real => skyMode == SkyMode.RealSky && skyDawn && skySunrise && skyMorning && skyMidday && skyAfternoon && skySunset;

    void Awake() => Instance = this;

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (skyMat != null) Destroy(skyMat);
        if (grade != null) { Destroy(grade.profile); Destroy(grade.gameObject); }
        if (flare != null)
        {
            Destroy(flare.GetComponent<MeshRenderer>().sharedMaterial);
            Destroy(flare.GetComponent<MeshFilter>().sharedMesh);
            Destroy(flare);
        }
    }

    void Start()
    {
        if (sun == null) sun = RenderSettings.sun != null ? RenderSettings.sun : FindDirectionalLight();
        if (sun == null)
        {
            Debug.LogWarning("TimeOfDay: no Directional Light found. Drag your sun into the 'Sun' slot.");
            enabled = false;
            return;
        }
        RenderSettings.sun = sun;
        if (skyMode == SkyMode.RealSky && !Real)
            Debug.LogWarning("TimeOfDay: the real sky has no photos yet. Use the menu RacerTN > Set Up Real Sky. The old sky is used for now.");

        // Work on a copy of the sky material, so your original asset is never changed
        if (skyMode == SkyMode.ProceduralSky)
        {
            Shader sh = Shader.Find("Skybox/Procedural");
            if (sh != null) { skyMat = new Material(sh); RenderSettings.skybox = skyMat; }
            else Debug.LogWarning("TimeOfDay: Skybox/Procedural shader not found, keeping the current skybox.");
        }
        if (Blended)
        {
            Shader sh = Shader.Find("RacerTN/SkyBlend");
            if (sh == null)
                Debug.LogWarning("TimeOfDay: shader RacerTN/SkyBlend not found. Add SkyBlend.shader to the project.");
            else
            {
                skyMat = new Material(sh);

                // Works with one, two or three photos: empty slots borrow from the others
                Texture2D dayT = dayHdri != null ? dayHdri : (duskHdri != null ? duskHdri : nightHdri);
                Texture2D duskT = duskHdri != null ? duskHdri : dayT;
                Texture2D nightT = nightHdri != null ? nightHdri : duskT;
                dimmedNight = nightHdri == null;       // no night photo: darken the day / sunset one instead
                if (dayT != null)
                {
                    skyMat.SetTexture("_TexDay", dayT);
                    skyMat.SetTexture("_TexDusk", duskT);
                    skyMat.SetTexture("_TexNight", nightT);
                }
                else if (skyMode != SkyMode.RealSky) Debug.LogWarning("TimeOfDay: assign at least one HDRI (Day, Dusk or Night) for the blended sky.");
                RenderSettings.skybox = skyMat;
            }
        }
        if (skyMat == null && RenderSettings.skybox != null)
        {
            skyMat = new Material(RenderSettings.skybox);
            RenderSettings.skybox = skyMat;
        }
        if (skyMat != null)
        {
            hasExposure = skyMat.HasProperty("_Exposure");
            hasRotation = skyMat.HasProperty("_Rotation");
            if (hasExposure) baseExposure = skyMat.GetFloat("_Exposure");
            if (hasRotation) baseRotation = skyMat.GetFloat("_Rotation");
        }

        Apply(true);
    }

    static Light FindDirectionalLight()
    {
        foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None))
            if (l.type == LightType.Directional) return l;
        return null;
    }

    // ---------------------------------------------------------------- time control

    /// <summary>Jump to this hour right now (0 to 24, for example 22.5 = 22:30).</summary>
    public void SetHour(float newHour)
    {
        going = false;
        hour = Mathf.Repeat(newHour, 24f);
        if (sun != null) Apply(true);
    }

    /// <summary>Fast-forward the clock to this hour over 'seconds' real seconds. Time always moves forward.</summary>
    public void GoToHour(float targetHour, float seconds)
    {
        targetHour = Mathf.Repeat(targetHour, 24f);
        float delta = Mathf.Repeat(targetHour - hour, 24f);
        if (seconds <= 0.01f || delta < 0.001f) { SetHour(targetHour); return; }
        goHour = hour;
        goTarget = hour + delta;
        goRate = delta / seconds;
        going = true;
    }

    [ContextMenu("Go to sunrise (6:00)")] void Sunrise() => SetHour(6f);
    [ContextMenu("Go to noon (12:00)")] void Noon() => SetHour(12f);
    [ContextMenu("Go to sunset (18:00)")] void Sunset() => SetHour(18f);
    [ContextMenu("Go to midnight (0:00)")] void Midnight() => SetHour(0f);

    // ---------------------------------------------------------------- update

    void Update()
    {
        if (sun == null) return;

        if (going)
        {
            goHour = Mathf.MoveTowards(goHour, goTarget, goRate * Time.deltaTime);
            hour = Mathf.Repeat(goHour, 24f);
            if (Mathf.Approximately(goHour, goTarget)) going = false;
        }
        else if (!freezeTime)
        {
            hour = Mathf.Repeat(hour + 24f * Time.deltaTime / (Mathf.Max(0.1f, dayLengthMinutes) * 60f), 24f);
        }

        if (Blended && skyMat != null)
        {
            float rad = windDirection * Mathf.Deg2Rad;
            cloudOffset += new Vector2(Mathf.Cos(rad), Mathf.Sin(rad)) * cloudSpeed * Time.deltaTime;
            skyMat.SetVector("_CloudOffset", new Vector4(cloudOffset.x, cloudOffset.y, 0f, 0f));
            drift = Mathf.Repeat(drift + cloudDrift * Time.deltaTime / 40f, 1f);
            skyMat.SetVector("_RealWind", new Vector4(Mathf.Cos(rad), Mathf.Sin(rad), drift, cloudDrift > 0f ? 0.10f : 0f));
        }

        var k = Keyboard.current;
        if (debugKeys && k != null)
        {
            if (k.rightBracketKey.wasPressedThisFrame) SetHour(hour + 1f);
            if (k.leftBracketKey.wasPressedThisFrame) SetHour(hour - 1f);
            if (k.backslashKey.wasPressedThisFrame) freezeTime = !freezeTime;
        }

        Apply(false);
    }

    void Apply(bool force)
    {
        // Sun angle: 0 = sunrise (6:00), 90 = noon, 180 = sunset, 270 = midnight
        float a = Mathf.Repeat((hour - 6f) / 24f * 360f, 360f);
        float sinSun = Mathf.Sin(a * Mathf.Deg2Rad);          // above 0 = sun is up
        bool night = sinSun < 0f;
        float e = Mathf.Abs(sinSun);                           // height of the sun (or moon) in the sky, 0 to 1

        // At night the same light becomes the moon, on the opposite side, so nothing is ever lit from below
        float pitch = night ? a - 180f : a;
        sun.transform.rotation = Quaternion.Euler(pitch, sunYaw, 0f);

        // The shade is too dark by day: 1 in the morning and afternoon, less at noon, 0 at sunset and at night
        float side = ShadeHours(sinSun) * (1f - Overcast);

        if (!night)
        {
            sun.color = sunColor.Evaluate(e);
            float strength = Mathf.Pow(Mathf.Clamp01(sunStrength.Evaluate(e)), sunRampPower);
            if (skyMode == SkyMode.BlendedHdri) strength *= 1f - cloudSunDimming * cloudAmount;
            sun.intensity = sunIntensity * strength;
            if (Real)
            {
                Moment m = MomentAt(hour);
                sun.transform.rotation = Quaternion.LookRotation(-RealSunDirection());
                sun.color = Color.Lerp(m.sun, new Color(.85f, .90f, 1f), Overcast);       // rain light is grey, not orange
                sun.intensity = realSunIntensity * m.power * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 0.08f, e)) * (1f - 0.75f * Overcast);
            }
            Color c = sun.color;                                      // never more orange than this, and an orange sun stays as it is
            sun.color = Color.Lerp(c, new Color(c.r, Mathf.Min(c.g, .90f), Mathf.Min(c.b, .70f)), warmth * side);
            sun.intensity *= 1f - 0.12f * shadeLight * side;          // the shade gets more light, so the white walls get a bit less
        }
        else
        {
            sun.color = moonColor;
            sun.intensity = moonIntensity * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 0.25f, e));
        }

        ApplySunRays(night ? 0f : Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 0.06f, e)));

        // 0 = night, 1 = day, with a short twilight after sunset
        float day = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.08f, 0.25f, sinSun));
        Daylight = day;
        if (skyMat != null && Blended) ApplyBlendedSky(sinSun, night, e, day);

        if (controlFog)
        {
            float glow = 1f - Mathf.Clamp01(Mathf.Abs(sinSun) / 0.3f);      // strongest at the horizon
            Color f = Color.Lerp(nightFog, dayFog, day);
            f = Color.Lerp(f, duskFog, glow * 0.6f * (night ? Mathf.Clamp01(day * 1.5f) : 1f));
            if (Real) f = Color.Lerp(RealFog(sinSun), nightFog, NightPhoto(sinSun));
            RenderSettings.fogColor = f;
        }

        // Real sky: as long as the sky still glows, it lights the ground
        float skyLight = Real ? Mathf.Max(day, 1f - NightPhoto(sinSun)) : day;
        RenderSettings.ambientIntensity = Mathf.Lerp(nightAmbient, dayAmbient, skyLight) * (1f + shadeLight * side);
        RenderSettings.reflectionIntensity = Mathf.Lerp(nightReflection, dayReflection, day);

        if (skyMat != null)
        {
            if (skyMode == SkyMode.KeepCurrentSkybox && hasExposure)
                skyMat.SetFloat("_Exposure", baseExposure * Mathf.Lerp(nightExposure, 1f, day));
            if (skyMode == SkyMode.KeepCurrentSkybox && hasRotation)
                skyMat.SetFloat("_Rotation", Mathf.Repeat(baseRotation + hour * skyDriftDegreesPerHour, 360f));
        }

        // The costly part (ambient light + reflections from the sky): only every few seconds
        ambientTimer -= Time.deltaTime;
        if (force || ambientTimer <= 0f)
        {
            ambientTimer = ambientUpdateSeconds;
            DynamicGI.UpdateEnvironment();
        }
    }

    static float ShadeHours(float sinSun) =>
        Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.15f, 0.40f, sinSun)) * (1f - 0.4f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.80f, 1f, sinSun)));

    // Sets the blended sky: which photo is visible, where the sun and moon are, and the cloud colour
    void ApplyBlendedSky(float sinSun, bool night, float e, float day)
    {
        // Night until the sun is just above the horizon, then sunrise/sunset sky, then full day
        float nightW = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.12f, 0.05f, sinSun));
        float dayW = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.05f, 0.35f, sinSun));
        float duskW = Mathf.Clamp01(1f - nightW - dayW);
        float nightOut = (dimmedNight ? nightW * singleHdriNightBrightness : nightW) * nightSkyBrightness;
        skyMat.SetVector("_Weights", new Vector4(dayW, duskW, nightOut, 0f));
        skyMat.SetVector("_Yaws", new Vector4(dayYaw, hour < 12f ? duskYaw + 180f : duskYaw, nightYaw, 0f));
        skyMat.SetFloat("_Exposure", hdriExposure);

        // Sun / moon disc: it sits where the light is
        float vis = night ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 0.25f, e)) : sunStrength.Evaluate(e);
        Color disc = (night ? moonColor * moonDiscBrightness : sun.color * sunDiscBrightness) * vis;
        skyMat.SetVector("_SunDir", -sun.transform.forward);
        skyMat.SetColor("_SunColor", disc);
        skyMat.SetFloat("_SunSize", night ? moonDiscSize : sunDiscSize);
        skyMat.SetFloat("_SunGlow", discGlow);

        // Clouds: white by day, tinted orange near sunset, dark at night
        float glow = 1f - Mathf.Clamp01(Mathf.Abs(sinSun) / 0.3f);
        Color dayCloud = Color.Lerp(Color.white, sun.color, glow * 0.8f) * cloudBrightness;
        skyMat.SetColor("_CloudColor", Color.Lerp(nightCloudColor, dayCloud, day));
        skyMat.SetFloat("_CloudAmount", cloudAmount);
        skyMat.SetFloat("_CloudScale", cloudScale);
        skyMat.SetFloat("_CloudOpacity", cloudOpacity);

        bool real = Real;
        skyMat.SetFloat("_Real", real ? 1f : 0f);
        skyMat.SetFloat("_HorizonHaze", real ? Mathf.Lerp(0.35f, 0.9f, nightW) : 0.9f);
        skyMat.SetFloat("_HazeHeight", real ? Mathf.Lerp(0.05f, 0.1f, nightW) : 0.1f);
        ApplyGrade(real ? (1f - nightW) * colorGrading : 0f, sinSun);
        if (real) ApplyRealSky(sinSun, night, disc);
    }

    // ---------------------------------------------------------------- real sky

    // One moment of the day: which photo, the colour and power of the sun, and the colour far away
    struct Moment
    {
        public float hour, power;
        public int photo;
        public Color sun, fog;
        public Moment(float hour, int photo, float power, Color sun, Color fog) { this.hour = hour; this.photo = photo; this.power = power; this.sun = sun; this.fog = fog; }
    }

    static readonly Color FogDawn = new Color(.20f, .16f, .17f), FogSunrise = new Color(.34f, .31f, .24f), FogMorning = new Color(.36f, .46f, .58f),
                          FogMidday = new Color(.33f, .42f, .48f), FogAfternoon = new Color(.46f, .60f, .72f), FogSunset = new Color(.18f, .15f, .15f),
                          FogRain = new Color(.40f, .42f, .41f);

    // Two lines with the same photo = that sky stays. Between two different photos they melt into each other.
    static readonly Moment[] Day =
    {
        new Moment( 6.2f, 0, 0.10f, new Color(1f, .50f, .30f), FogDawn),
        new Moment( 6.8f, 1, 0.35f, new Color(1f, .62f, .34f), FogSunrise),
        new Moment( 7.3f, 1, 0.55f, new Color(1f, .74f, .48f), FogSunrise),
        new Moment( 8.2f, 2, 0.85f, new Color(1f, .86f, .68f), FogMorning),
        new Moment( 8.7f, 2, 0.95f, new Color(1f, .93f, .82f), FogMorning),
        new Moment(10.8f, 3, 1.00f, new Color(1f, .95f, .87f), FogMidday),
        new Moment(13.6f, 3, 1.00f, new Color(1f, .95f, .87f), FogMidday),
        new Moment(14.8f, 4, 1.00f, new Color(1f, .93f, .80f), FogAfternoon),
        new Moment(16.3f, 4, 0.95f, new Color(1f, .82f, .58f), FogAfternoon),
        new Moment(17.2f, 5, 0.70f, new Color(1f, .60f, .30f), FogSunset),
        new Moment(18.0f, 5, 0.45f, new Color(1f, .42f, .18f), FogSunset),
    };

    int momentA, momentB;       // photos of the last MomentAt
    float momentMix;

    Moment MomentAt(float h)
    {
        int i = 0;
        while (i < Day.Length - 1 && h > Day[i + 1].hour) i++;
        Moment a = Day[i], b = Day[Mathf.Min(i + 1, Day.Length - 1)];
        float k = b.hour > a.hour ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a.hour, b.hour, h)) : 0f;
        momentA = a.photo; momentB = b.photo; momentMix = k;
        return new Moment(h, k < 0.5f ? a.photo : b.photo, Mathf.Lerp(a.power, b.power, k), Color.Lerp(a.sun, b.sun, k), Color.Lerp(a.fog, b.fog, k));
    }

    Texture2D Photo(int i)
    {
        switch (i)
        {
            case 0: return skyDawn;
            case 1: return skySunrise;
            case 2: return skyMorning;
            case 3: return skyMidday;
            case 4: return skyAfternoon;
            default: return skySunset;
        }
    }

    // Towards the sun. It rises and sets where it always did, but at noon it leans to the side instead of standing overhead.
    Vector3 RealSunDirection()
    {
        float t = (hour - 6f) * 15f * Mathf.Deg2Rad, yaw = sunYaw * Mathf.Deg2Rad, top = noonSunHeight * Mathf.Deg2Rad;
        float across = Mathf.Cos(t), up = Mathf.Sin(t) * Mathf.Sin(top), lean = Mathf.Sin(t) * Mathf.Cos(top) * (noonOtherSide ? -1f : 1f);
        return new Vector3(-Mathf.Sin(yaw) * across + Mathf.Cos(yaw) * lean, up, -Mathf.Cos(yaw) * across - Mathf.Sin(yaw) * lean);
    }

    static float NightPhoto(float sinSun) => 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.12f, 0.05f, sinSun));

    // Rain clouds get darker when the sun goes down
    static float RainLight(float sinSun) => Mathf.Lerp(0.35f, 1f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 0.45f, sinSun)));

    // The colour far away: fog and the bottom of the sky are the same, so the hills melt into it
    Color RealFog(float sinSun)
    {
        Color c = Color.Lerp(MomentAt(hour).fog, FogRain * RainLight(sinSun), Overcast) * realSkyBrightness;
        c.a = 1f;
        return c.gamma;                    // fog colours are written the way you see them, these colours as light
    }

    void ApplyRealSky(float sinSun, bool night, Color moonDisc)
    {
        Moment m = MomentAt(hour);
        skyMat.SetTexture("_TexA", Photo(momentA));
        skyMat.SetTexture("_TexB", Photo(momentB));
        if (skyRain != null) skyMat.SetTexture("_TexRain", skyRain);
        skyMat.SetVector("_RealMix", new Vector4(momentMix, skyRain != null ? Mathf.Clamp01(Overcast * 1.25f) : 0f, RainLight(sinSun), 0f));

        // The sun is in the middle of every photo: turn the photo until that side is where our sun is
        Vector3 s = RealSunDirection();
        skyMat.SetVector("_RealYaw", new Vector4(Mathf.Atan2(s.z, s.x) * Mathf.Rad2Deg, hour * 4f, 0f, 0f));
        skyMat.SetVector("_RealSunDir", s);
        Color c = m.sun * (24f * m.power * Mathf.Pow(1f - Overcast, 6f));      // no sun behind rain clouds
        skyMat.SetVector("_RealSunColor", new Vector4(c.r, c.g, c.b, realSunSize));

        // Only the night photo stays, at its full strength: the shader mixes it with the day
        skyMat.SetVector("_Weights", new Vector4(0f, 0f, (dimmedNight ? singleHdriNightBrightness : 1f) * nightSkyBrightness, 0f));
        skyMat.SetFloat("_RealNight", NightPhoto(sinSun));
        skyMat.SetFloat("_DayScale", realSkyBrightness / Mathf.Max(0.001f, hdriExposure));
        skyMat.SetColor("_CloudColor", nightCloudColor);
        skyMat.SetColor("_SunColor", night ? moonDisc : Color.black);
    }

    // Colour grading by day: a volume of its own, above yours, that fades out at night
    void ApplyGrade(float weight, float sinSun)
    {
        if (grade == null)
        {
            if (weight <= 0f) return;
            var go = new GameObject("DayColours (made by TimeOfDay)");
            go.transform.SetParent(transform, false);
            grade = go.AddComponent<Volume>();
            grade.isGlobal = true;
            grade.priority = 50f;
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            gradeColor = profile.Add<ColorAdjustments>();
            gradeTone = profile.Add<SplitToning>();
            grade.profile = profile;
        }
        grade.weight = weight;
        float golden = 1f - Mathf.Clamp01(Mathf.Abs(sinSun - 0.05f) / 0.3f);
        golden *= 1f - Overcast;
        float side = ShadeHours(sinSun) * (1f - Overcast);
        gradeColor.contrast.Override(Mathf.Lerp(Mathf.Lerp(14f, 4f, shadeLight * side), 6f, Overcast));     // contrast makes the shade darker
        gradeColor.saturation.Override(Mathf.Lerp(Mathf.Lerp(10f, 18f, golden), -10f, Overcast));
        float warm = warmth * side * Mathf.InverseLerp(.62f, .78f, MomentAt(hour).sun.b);                 // 0 when the sun is orange
        Color shade = Color.Lerp(new Color(.46f, .50f, .56f), new Color(.42f, .47f, .62f), golden);         // a bit blue
        gradeTone.shadows.Override(Color.Lerp(shade, new Color(.50f, .50f, .51f), warm));
        Color bright = Color.Lerp(new Color(.52f, .50f, .47f), new Color(.60f, .50f, .38f), golden);
        gradeTone.highlights.Override(Color.Lerp(bright, new Color(.68f, .50f, .28f), warm));               // white walls, not the dark road
        gradeTone.balance.Override(0f);
    }

    // The rays of the sun: a few squares that the SunFlare shader places on the screen, over the sun
    void ApplySunRays(float up)
    {
        float strength = sunRays * up * (1f - Overcast) * (1f - Overcast);
        if (!sun.enabled) strength = 0f;                                  // in the garage there is no sun
        if (flare == null)
        {
            if (strength <= 0f || flareMissing) return;
            Shader sh = Resources.Load<Shader>("SunFlare");
            if (sh == null)
            {
                flareMissing = true;
                Debug.LogWarning("TimeOfDay: SunFlare.shader not found, so the sun has no rays. Put it in Assets/Game/Resources.");
                return;
            }
            var corners = new Vector3[16];
            var triangles = new int[24];
            for (int i = 0; i < 4; i++)                                   // 4 parts: the rays, and 3 circles
            {
                corners[i * 4] = new Vector3(-1f, -1f, i);
                corners[i * 4 + 1] = new Vector3(-1f, 1f, i);
                corners[i * 4 + 2] = new Vector3(1f, 1f, i);
                corners[i * 4 + 3] = new Vector3(1f, -1f, i);
                int[] order = { 0, 1, 2, 0, 2, 3 };
                for (int k = 0; k < 6; k++) triangles[i * 6 + k] = i * 4 + order[k];
            }
            var mesh = new Mesh { name = "Sun rays", vertices = corners, triangles = triangles };
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 100000f);     // always drawn: the shader decides where
            flare = new GameObject("Sun rays (made by TimeOfDay)");
            flare.transform.SetParent(transform, false);
            flare.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = flare.AddComponent<MeshRenderer>();
            r.sharedMaterial = new Material(sh);
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
        }
        flare.SetActive(strength > 0f);
        Material m = flare.GetComponent<MeshRenderer>().sharedMaterial;
        m.SetVector("_FlareDir", Real ? RealSunDirection() : -sun.transform.forward);
        m.SetVector("_FlareColor", new Vector4(sun.color.r, sun.color.g, sun.color.b, strength));
        m.SetFloat("_FlareCircle", lensCircles);
    }

    // ---------------------------------------------------------------- clock on screen

    void OnGUI()
    {
        if (!showClock || sun == null) return;
        GUI.depth = 3;
        Vector2 screen = GuiKit.Begin();
        int h = Mathf.FloorToInt(hour) % 24;
        int m = Mathf.FloorToInt((hour - Mathf.Floor(hour)) * 60f);
        GuiKit.Text(new Rect(screen.x - 330, 68, 300, 40), h.ToString("00") + ":" + m.ToString("00"), 28,
                    new Color(0.85f, 0.85f, 0.85f), TextAnchor.MiddleRight);
        GuiKit.End();
    }

    // ---------------------------------------------------------------- defaults

    static Gradient DefaultSunColor()
    {
        var g = new Gradient();
        g.SetKeys(new[]
        {
            new GradientColorKey(new Color(1f, 0.45f, 0.20f), 0f),
            new GradientColorKey(new Color(1f, 0.62f, 0.35f), 0.08f),
            new GradientColorKey(new Color(1f, 0.88f, 0.70f), 0.25f),
            new GradientColorKey(new Color(1f, 0.96f, 0.90f), 0.6f),
            new GradientColorKey(new Color(1f, 0.98f, 0.95f), 1f)
        }, new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
        return g;
    }

    static AnimationCurve DefaultSunStrength()
    {
        return new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(0.05f, 0.35f), new Keyframe(0.2f, 0.8f),
                                  new Keyframe(0.5f, 1f), new Keyframe(1f, 1f));
    }
}
