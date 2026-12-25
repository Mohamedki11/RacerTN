using UnityEngine;
using UnityEngine.InputSystem;

// Background music plus the sounds of the place: wind that grows with speed, sea waves that get
// louder and clearer the closer you are to the water, birds by day (they sing, then they stop for a while)
// and crickets by night. Day and night swap by themselves with TimeOfDay.
//
// Setup: create an empty GameObject called "Audio", add this component, and drag in your clips.
// Everything is optional: leave a slot empty to skip it. Loops should be seamless (WAV or OGG).
public class AmbienceAudio : MonoBehaviour
{
    [Header("Follow")]
    [SerializeField] Transform car;                   // empty = finds the object with CarController

    [Header("Music")]
    [SerializeField] AudioClip[] music;               // plays in random order, one after another
    [SerializeField, Range(0f, 1f)] float musicVolume = 0.35f;   // keep it low, the world should be heard
    [SerializeField] float musicFade = 3f;            // seconds to fade in and out
    [SerializeField] bool musicOn = true;             // press M in play mode to switch it

    [Header("Ambient loops")]
    [SerializeField] AudioClip windLoop;
    [SerializeField, Range(0f, 1f)] float windVolume = 0.6f;
    [SerializeField] float windFullKmh = 160f;        // speed where the wind is at full volume
    [SerializeField] AudioClip seaLoop;
    [SerializeField, Range(0f, 1f)] float seaVolume = 0.7f;
    [Tooltip("Metres to the water where the sea is at full volume.")]
    [SerializeField] float seaFullWithin = 20f;
    [Tooltip("Metres to the water where you stop hearing it.")]
    [SerializeField] float seaSilentBeyond = 350f;
    [Tooltip("By DAY: birds, distant voices.")]
    [SerializeField] AudioClip townLoop;
    [SerializeField, Range(0f, 1f)] float townVolume = 0.5f;
    [Tooltip("Seconds the birds sing before they stop (random between the two).")]
    [SerializeField] Vector2 birdsSing = new Vector2(4f, 10f);
    [Tooltip("Seconds of silence before they sing again (random between the two).")]
    [SerializeField] Vector2 birdsPause = new Vector2(6f, 16f);
    [Tooltip("By NIGHT: crickets.")]
    [SerializeField] AudioClip nightLoop;
    [SerializeField, Range(0f, 1f)] float nightVolume = 0.4f;
    [Tooltip("How much of the birds and crickets you still hear when you drive fast (120 km/h).")]
    [SerializeField, Range(0f, 1f)] float natureAtSpeed = 0.35f;
    [SerializeField] float loopFade = 0.5f;

    Rigidbody carBody;
    CrossLoop wind, sea, town, night;
    float day = -1f;                                  // 1 = birds, 0 = crickets

    SeaMap seaMap;
    float seaGain, seaPan;
    AudioSource[] seaSources, townSources;
    AudioLowPassFilter[] seaFilters;
    bool singing;
    float phraseEnds, birdGain, birdLevel = 1f;
    AudioSource musicSource;
    int lastTrack = -1;
    float musicGain;

    void Start()
    {
        if (car == null)
        {
            var c = PlayerCar.Find();
            if (c != null) car = c.transform;
        }
        if (car != null) carBody = car.GetComponent<Rigidbody>();

        if (windLoop != null) wind = new CrossLoop(transform, "Wind", windLoop, loopFade);
        if (seaLoop != null) sea = new CrossLoop(transform, "Sea", seaLoop, loopFade);
        if (townLoop != null) town = new CrossLoop(transform, "Town", townLoop, loopFade);
        if (nightLoop != null) night = new CrossLoop(transform, "Night", nightLoop, loopFade);

        seaMap = new SeaMap();
        seaSources = SourcesOf("Sea");
        townSources = SourcesOf("Town");
        seaFilters = new AudioLowPassFilter[seaSources.Length];
        for (int i = 0; i < seaSources.Length; i++) seaFilters[i] = seaSources[i].gameObject.AddComponent<AudioLowPassFilter>();

        var go = new GameObject("Music");
        go.transform.SetParent(transform, false);
        musicSource = go.AddComponent<AudioSource>();
        musicSource.spatialBlend = 0f;
        musicSource.playOnAwake = false;
        musicSource.loop = false;
        musicSource.volume = 0f;
    }

    void Update()
    {
var k = Keyboard.current;
if (k != null)
{
    if (k.kKey.wasPressedThisFrame) musicOn = !musicOn;                 // K = mute / unmute (M is the map)
    if (k.nKey.wasPressedThisFrame && !GameState.Paused
        && musicSource != null && music.Length > 0)
        musicSource.Stop();                                              // UpdateMusic picks the next track
}
        float kmh = carBody != null ? carBody.linearVelocity.magnitude * 3.6f : 0f;
        float height = car != null ? car.position.y : 0f;

        // Wind: a breath when still, strong when fast
        float wv = Mathf.Lerp(0.05f, 1f, Mathf.Clamp01(kmh / Mathf.Max(1f, windFullKmh)));
        if (wind != null) wind.Update(wv * windVolume * SoundMix.World, Mathf.Lerp(0.85f, 1.25f, Mathf.Clamp01(kmh / windFullKmh)));

        // Sea: by the real distance to the water (a cliff high above it counts as far too)
        float nearSea = UpdateSea(height);

        // Birds by day, crickets by night. They swap slowly, also when a mission jumps to another hour.
        float light = TimeOfDay.Instance != null ? Mathf.InverseLerp(0.25f, 0.6f, TimeOfDay.Instance.Daylight) : 1f;
        day = day < 0f ? light : Mathf.MoveTowards(day, light, Time.deltaTime / 3f);
        float nature = (1f - 0.7f * nearSea) * Mathf.Lerp(1f, natureAtSpeed, Mathf.Clamp01(kmh / 120f)) * SoundMix.World;
        if (town != null) town.Update(day * nature * townVolume * Birds(), 1f);
        if (night != null) night.Update((1f - day) * nature * nightVolume, 1f);

        UpdateMusic();
    }

    AudioSource[] SourcesOf(string loopName)
    {
        var list = new System.Collections.Generic.List<AudioSource>();
        foreach (var src in GetComponentsInChildren<AudioSource>(true))
            if (src.name == loopName + "_A" || src.name == loopName + "_B") list.Add(src);
        return list.ToArray();
    }

    /// <summary>0 = far from the sea, 1 = at the water. Also sets the volume, the side it comes from, and how muffled it is.</summary>
    float UpdateSea(float height)
    {
        if (car == null) return 0f;
        Vector3 water;
        float target = 0f, pan = 0f;
        if (seaMap.Nearest(car.position, out water))
        {
            Vector3 to = water - car.position;
            float metres = Mathf.Max(0f, to.magnitude - SeaMap.Cell * 0.5f);
            float x = 1f - Mathf.Clamp01(Mathf.InverseLerp(seaFullWithin, Mathf.Max(seaFullWithin + 1f, seaSilentBeyond), metres));
            target = x * x;                                     // loses most of its volume in the first metres, like a real sound
            var cam = Camera.main;
            if (cam != null)
            {
                to.y = 0f;
                pan = Vector3.Dot(to.normalized, cam.transform.right) * 0.5f * Mathf.Clamp01(metres / 40f);
            }
        }
        seaGain = Mathf.MoveTowards(seaGain, target, Time.deltaTime * 0.6f);       // no jumps when a mission moves the car
        seaPan = Mathf.MoveTowards(seaPan, pan, Time.deltaTime * 0.8f);
        if (sea != null) sea.Update(seaGain * seaVolume * SoundMix.World, 1f);
        for (int i = 0; i < seaSources.Length; i++)
        {
            seaSources[i].panStereo = seaPan;
            seaFilters[i].cutoffFrequency = Mathf.Lerp(900f, 20000f, seaGain);     // far away you only hear the deep part
        }
        return seaGain;
    }

    /// <summary>The birds sing for some seconds, then stop for a while. Every song starts somewhere else in the recording.</summary>
    float Birds()
    {
        if (Time.time >= phraseEnds)
        {
            singing = !singing;
            Vector2 range = singing ? birdsSing : birdsPause;
            phraseEnds = Time.time + Mathf.Max(1f, Random.Range(range.x, range.y));
            if (singing)
            {
                birdLevel = Random.Range(0.55f, 1f);            // nearer or further birds
                float side = Random.Range(-0.6f, 0.6f);
                foreach (var src in townSources)
                {
                    src.panStereo = side;
                    if (src.isPlaying) src.time = Random.Range(0f, src.clip.length * 0.8f);
                }
            }
        }
        birdGain = Mathf.MoveTowards(birdGain, singing ? birdLevel : 0f, Time.deltaTime / 1.5f);
        return birdGain;
    }

    void UpdateMusic()
    {
	if (GameState.Paused) return;
        if (musicSource == null || music == null || music.Length == 0) return;

        if (!musicSource.isPlaying)
        {
            if (!musicOn) { musicGain = 0f; return; }
            int next = Random.Range(0, music.Length);
            if (music.Length > 1 && next == lastTrack) next = (next + 1) % music.Length;
            lastTrack = next;
            if (music[next] == null) return;
            musicSource.clip = music[next];
            musicSource.time = 0f;
            musicSource.Play();
        }

        float len = musicSource.clip.length;
        float t = musicSource.time;
        float fade = Mathf.Max(0.1f, Mathf.Min(musicFade, len * 0.4f));
        float env = Mathf.Min(Mathf.Clamp01(t / fade), Mathf.Clamp01((len - t) / fade));

        musicGain = Mathf.MoveTowards(musicGain, musicOn ? 1f : 0f, Time.deltaTime / 1.5f);   // smooth M on/off
        musicSource.volume = env * musicGain * musicVolume * SoundMix.Music;
    }
}

/// <summary>
/// Knows where the sea is: it reads the ground heights once at the start (a point every 20 m) and remembers,
/// for every point of the map, the closest water. Small puddles inland are ignored.
/// </summary>
public class SeaMap
{
    public const float Cell = 20f;
    const int SmallestSea = 60;                 // squares: less than this is a puddle, not the sea
    readonly int w, h;
    readonly float x0, z0, seaY;
    readonly int[] near;                        // for every square: the closest sea square (-1 = none)

    public SeaMap()
    {
        var terrains = Terrain.activeTerrains;
        if (terrains.Length == 0) return;
        float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
        foreach (var t in terrains)
        {
            Vector3 o = t.transform.position, s = t.terrainData.size;
            minX = Mathf.Min(minX, o.x); minZ = Mathf.Min(minZ, o.z);
            maxX = Mathf.Max(maxX, o.x + s.x); maxZ = Mathf.Max(maxZ, o.z + s.z);
        }
        var ocean = Object.FindFirstObjectByType<OceanSurface>();
        seaY = ocean != null ? ocean.transform.position.y : 0f;
        x0 = minX; z0 = minZ;
        w = Mathf.CeilToInt((maxX - minX) / Cell);
        h = Mathf.CeilToInt((maxZ - minZ) / Cell);

        var wet = new bool[w * h];
        foreach (var t in terrains)
        {
            Vector3 o = t.transform.position, s = t.terrainData.size;
            for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                {
                    float x = x0 + (i + 0.5f) * Cell, z = z0 + (j + 0.5f) * Cell;
                    if (x < o.x || x > o.x + s.x || z < o.z || z > o.z + s.z) continue;
                    wet[j * w + i] = t.SampleHeight(new Vector3(x, 0f, z)) + o.y < seaY - 0.5f;
                }
        }
        near = Build(wet, w, h);
    }

    /// <summary>For every square, the index of the closest square of a big piece of water.</summary>
    public static int[] Build(bool[] wet, int w, int h)
    {
        var near = new int[w * h];
        for (int i = 0; i < near.Length; i++) near[i] = -1;

        // keep only big pieces of water
        var seen = new bool[w * h];
        var piece = new System.Collections.Generic.List<int>();
        for (int start = 0; start < near.Length; start++)
        {
            if (!wet[start] || seen[start]) continue;
            piece.Clear();
            piece.Add(start);
            seen[start] = true;
            for (int k = 0; k < piece.Count; k++)
            {
                int c = piece[k], cx = c % w, cy = c / w;
                for (int d = 0; d < 4; d++)
                {
                    int nx = cx + (d == 0 ? 1 : d == 1 ? -1 : 0), ny = cy + (d == 2 ? 1 : d == 3 ? -1 : 0);
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                    int n = ny * w + nx;
                    if (wet[n] && !seen[n]) { seen[n] = true; piece.Add(n); }
                }
            }
            if (piece.Count >= SmallestSea) foreach (int c in piece) near[c] = c;
        }

        // two sweeps over the map: every square asks its neighbours for their closest water
        for (int pass = 0; pass < 2; pass++)
        {
            for (int j = 0; j < h; j++) { for (int i = 0; i < w; i++) Ask(near, w, h, i, j, -1); for (int i = w - 1; i >= 0; i--) Ask(near, w, h, i, j, -1); }
            for (int j = h - 1; j >= 0; j--) { for (int i = 0; i < w; i++) Ask(near, w, h, i, j, 1); for (int i = w - 1; i >= 0; i--) Ask(near, w, h, i, j, 1); }
        }
        return near;
    }

    static void Ask(int[] near, int w, int h, int i, int j, int row)
    {
        int me = j * w + i;
        for (int dj = 0; dj < 2; dj++)
            for (int di = -1; di <= 1; di++)
            {
                int nx = i + di, ny = j + dj * row;
                if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                int c = near[ny * w + nx];
                if (c >= 0 && (near[me] < 0 || Far(c, i, j, w) < Far(near[me], i, j, w))) near[me] = c;
            }
    }

    static int Far(int c, int i, int j, int w) { int x = c % w - i, y = c / w - j; return x * x + y * y; }

    /// <summary>The closest water to this place. False = there is no sea on this map.</summary>
    public bool Nearest(Vector3 p, out Vector3 water)
    {
        water = p;
        if (near == null) return false;
        int i = Mathf.Clamp(Mathf.FloorToInt((p.x - x0) / Cell), 0, w - 1), j = Mathf.Clamp(Mathf.FloorToInt((p.z - z0) / Cell), 0, h - 1);

        // the closest of the answers around the car, so the distance changes smoothly
        float best = float.MaxValue;
        for (int dj = -1; dj <= 1; dj++)
            for (int di = -1; di <= 1; di++)
            {
                int nx = i + di, ny = j + dj;
                if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                int c = near[ny * w + nx];
                if (c < 0) continue;
                var q = new Vector3(x0 + (c % w + 0.5f) * Cell, seaY, z0 + (c / w + 0.5f) * Cell);
                float d = (q - p).sqrMagnitude;
                if (d < best) { best = d; water = q; }
            }
        return best < float.MaxValue;
    }
}
