using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// What is each wheel driving on? Asphalt, town paving, dirt, grass, rock or forest floor?
///   - A wheel on a road mesh (or any other object) = asphalt.
///   - A wheel on the terrain = the paint of the terrain at that point (sand, grass, rock...).
/// CarController asks it for grip, slowing down and shaking. For the player's car it also plays the road sound.
/// Nothing to set up: CarController adds it by itself. Add it to a car by hand only if you want to change the numbers.
/// </summary>
public class RoadSurface : MonoBehaviour
{
    public enum Kind { Asphalt, Paving, Dirt, Grass, Rock, Forest }

    [System.Serializable]
    public class Surface
    {
        [Tooltip("Tyre grip compared to asphalt. 1 = the same, 0.65 = slippery.")]
        [Range(0.1f, 1.2f)] public float grip = 1f;
        [Tooltip("How hard it slows the car down, in g. 0 = nothing, 0.1 = soft ground.")]
        public float slowDown = 0f;
        [Tooltip("How much it shakes the car. 0 = smooth.")]
        public float bumps = 0f;
        [Tooltip("How loud the wheels are on this ground.")]
        [Range(0f, 1f)] public float volume = 0.5f;

        public Surface() { }
        public Surface(float grip, float slowDown, float bumps, float volume)
        {
            this.grip = grip; this.slowDown = slowDown; this.bumps = bumps; this.volume = volume;
        }
    }

    [Header("Sound")]
    [Tooltip("All road sounds together. 1 = normal, 0 = silent, 2 = twice as loud.")]
    [Range(0f, 2f)] [SerializeField] float roadVolume = 1f;
    [Tooltip("Speed (km/h) where the road sound reaches full volume.")]
    [SerializeField] float fullVolumeKmh = 80f;

    [Header("Grounds")]
    [SerializeField] Surface asphalt = new Surface(1.00f, 0.00f, 0.00f, 0.22f);
    [SerializeField] Surface paving  = new Surface(0.95f, 0.00f, 0.08f, 0.40f);
    [SerializeField] Surface dirt    = new Surface(0.65f, 0.07f, 0.45f, 0.60f);
    [SerializeField] Surface grass   = new Surface(0.65f, 0.13f, 0.35f, 0.50f);
    [SerializeField] Surface rock    = new Surface(0.75f, 0.06f, 0.70f, 0.60f);
    [Tooltip("The orange ground under the pines: dry earth, needles and roots.")]
    [SerializeField] Surface forest  = new Surface(0.68f, 0.10f, 0.42f, 0.55f);

    /// <summary>What one wheel feels right now.</summary>
    public struct Feel
    {
        public Kind kind;
        public float grip, slowDown, bumps;
    }

    const int Kinds = 6;
    const float CheckEvery = 0.1f;               // seconds between two looks at the ground, per wheel

    // The type of each paint layer of a terrain, worked out once per terrain
    static readonly Dictionary<TerrainData, Kind[]> layerKinds = new Dictionary<TerrainData, Kind[]>();

    Surface[] table;
    Feel[] feels = new Feel[0];
    float[] nextCheck = new float[0];
    readonly float[] weight = new float[Kinds];

    AudioSource[] sources;
    readonly float[] heard = new float[Kinds];   // how much of each sound we hear now, 0 to 1
    CarController car;

    void Awake()
    {
        FillTable();
        car = GetComponent<CarController>();
        if (GetComponent<CarInput>() != null) MakeSounds();       // only the player's car makes road noise
    }

    void FillTable() => table = new[] { asphalt, paving, dirt, grass, rock, forest };     // same order as Kind

    void OnValidate() { if (table != null) FillTable(); }     // so you can move the sliders while playing

    // ---------------------------------------------------------------- the ground under a wheel

    /// <summary>Call it with a wheel's ground contact. 'wheel' is the wheel's number (0 to 3).</summary>
    public Feel Look(int wheel, WheelHit hit)
    {
        if (wheel >= feels.Length)
        {
            System.Array.Resize(ref feels, wheel + 1);
            System.Array.Resize(ref nextCheck, wheel + 1);
        }
        if (Time.time < nextCheck[wheel]) return feels[wheel];
        nextCheck[wheel] = Time.time + CheckEvery;

        var ground = hit.collider as TerrainCollider;
        if (ground == null || ground.terrainData == null)
        {
            feels[wheel] = Make(Kind.Asphalt);
            return feels[wheel];
        }

        // How much of each paint is on the terrain here
        TerrainData td = ground.terrainData;
        Kind[] kinds = KindsOf(td);
        Vector3 local = hit.point - ground.transform.position;
        int x = Mathf.Clamp((int)(local.x / td.size.x * td.alphamapWidth), 0, td.alphamapWidth - 1);
        int z = Mathf.Clamp((int)(local.z / td.size.z * td.alphamapHeight), 0, td.alphamapHeight - 1);
        float[,,] paint = td.GetAlphamaps(x, z, 1, 1);

        // Mix them: half grass, half dirt feels halfway between the two
        Feel f = new Feel();
        for (int i = 0; i < Kinds; i++) weight[i] = 0f;
        float total = 0f;
        for (int i = 0; i < kinds.Length && i < paint.GetLength(2); i++)
        {
            float w = paint[0, 0, i];
            Surface s = table[(int)kinds[i]];
            weight[(int)kinds[i]] += w;
            f.grip += s.grip * w; f.slowDown += s.slowDown * w; f.bumps += s.bumps * w;
            total += w;
        }
        if (total < 0.01f) { feels[wheel] = Make(Kind.Dirt); return feels[wheel]; }
        f.grip /= total; f.slowDown /= total; f.bumps /= total;
        int best = 0;
        for (int i = 1; i < Kinds; i++) if (weight[i] > weight[best]) best = i;
        f.kind = (Kind)best;
        feels[wheel] = f;
        return f;
    }

    Feel Make(Kind k)
    {
        Surface s = table[(int)k];
        return new Feel { kind = k, grip = s.grip, slowDown = s.slowDown, bumps = s.bumps };
    }

    static Kind[] KindsOf(TerrainData td)
    {
        Kind[] kinds;
        if (layerKinds.TryGetValue(td, out kinds)) return kinds;

        var layers = td.terrainLayers;
        kinds = new Kind[layers.Length];
        var log = new System.Text.StringBuilder("RoadSurface, " + td.name + ": ");
        for (int i = 0; i < layers.Length; i++)
        {
            string n = layers[i] != null ? layers[i].name.ToLowerInvariant() : "";
            kinds[i] = KindOfLayer(i, n);
            log.Append(n).Append(" = ").Append(kinds[i]).Append(", ");
        }
        layerKinds[td] = kinds;
        Debug.Log(log.ToString());
        return kinds;
    }

    // The Terrain Builder always puts sand, grass, rock, asphalt first. The others are recognised by name.
    static Kind KindOfLayer(int index, string n)
    {
        switch (index)
        {
            case 0: return Kind.Dirt;            // sand: also used for the dirt tracks
            case 1: return Kind.Grass;
            case 2: return Kind.Rock;
            case 3: return Kind.Asphalt;
        }
        if (Has(n, "forest", "scrub", "leaves", "needle")) return Kind.Forest;
        if (Has(n, "grass", "moss")) return Kind.Grass;
        if (Has(n, "farm", "dirt", "soil", "mud", "sand", "ground", "field")) return Kind.Dirt;
        if (Has(n, "pav", "town", "cobble", "tile", "brick", "concrete", "stone")) return Kind.Paving;
        return index == 4 ? Kind.Paving : index == 5 ? Kind.Forest : Kind.Dirt;
    }

    static bool Has(string n, params string[] words)
    {
        foreach (string w in words) if (n.Contains(w)) return true;
        return false;
    }

    // ---------------------------------------------------------------- sound

    void MakeSounds()
    {
        sources = new AudioSource[Kinds];
        for (int i = 0; i < Kinds; i++)
        {
            string file = "RoadSounds/Road_" + (Kind)i;
            var clip = Resources.Load<AudioClip>(file);
            if (clip == null)
            {
                Debug.LogWarning("RoadSurface: sound missing: Assets/Resources/" + file + ".wav");
                continue;
            }
            var go = new GameObject("RoadSound_" + (Kind)i);
            go.transform.SetParent(transform, false);
            var a = go.AddComponent<AudioSource>();
            a.clip = clip; a.loop = true; a.playOnAwake = false; a.spatialBlend = 0f; a.volume = 0f;
            sources[i] = a;
        }
    }

    void Update()
    {
        if (sources == null || car == null) return;

        // each wheel on the ground is a quarter of the sound; in the air it goes quiet
        for (int i = 0; i < Kinds; i++) weight[i] = 0f;
        if (!GameState.Paused)
            for (int i = 0; i < feels.Length; i++)
                if (Time.time - nextCheck[i] < 0.1f) weight[(int)feels[i].kind] += 1f / feels.Length;

        float speed = Mathf.Clamp01(car.SpeedKmh / Mathf.Max(1f, fullVolumeKmh));
        for (int i = 0; i < Kinds; i++)
        {
            if (sources[i] == null) continue;
            heard[i] = Mathf.MoveTowards(heard[i], weight[i], Time.unscaledDeltaTime * 5f);
            float v = heard[i] * table[i].volume * Mathf.Pow(speed, 0.8f) * roadVolume * SoundMix.Car;
            sources[i].volume = Mathf.Clamp01(v);
            sources[i].pitch = Mathf.Lerp(0.7f, 1.3f, Mathf.Clamp01(car.SpeedKmh / 140f));
            if (v > 0.003f) { if (!sources[i].isPlaying) sources[i].Play(); }
            else if (sources[i].isPlaying) sources[i].Pause();
        }
    }
}
