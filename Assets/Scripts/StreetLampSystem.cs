using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Runs the street lamps made by the Lamp Builder. Lives on the "StreetLamps" object.
/// At night: the lamp heads glow, a soft pool of light shows on the road, and a SMALL pool of real lights
/// jumps to the lamps nearest the camera. By day everything is off and costs nothing.
/// Keep "Real Lights" low: real lights are the expensive part.
/// </summary>
public class StreetLampSystem : MonoBehaviour
{
    [HideInInspector] public Vector3[] bulbPositions = new Vector3[0];

    [Header("When the lamps are on")]
    [Tooltip("Lamps turn on when daylight drops below this (0 = night, 1 = day).")]
    [SerializeField, Range(0f, 1f)] float onBelowDaylight = 0.5f;
    [SerializeField] float fadeSeconds = 3f;
    [Tooltip("Tick to test the lamps without waiting for night.")]
    [SerializeField] bool alwaysOn = false;

    [Header("Real lights (the costly part, keep it small)")]
    [SerializeField] int realLights = 6;
    [SerializeField] float lightRange = 18f;
    [SerializeField] float lightIntensity = 10f;
    [SerializeField] Color lightColor = new Color(1f, 0.78f, 0.45f);
    [Tooltip("Lamps farther than this from the camera never get a real light.")]
    [SerializeField] float maxLightDistance = 90f;
    [SerializeField] float updateSeconds = 0.3f;
    [Tooltip("Seconds a real light takes to fade in or out, so lights never pop on.")]
    [SerializeField] float lightFadeSeconds = 0.8f;
    [Tooltip("The lights go to the lamps around a point this far IN FRONT of the camera, so lamps ahead light up earlier.")]
    [SerializeField] float lookAhead = 35f;

    [Header("Glow look")]
    [SerializeField] Color bulbOffColor = new Color(0.2f, 0.18f, 0.15f);
    [SerializeField] Color bulbOnColor = new Color(3f, 2.1f, 1.1f);
    [SerializeField] Color poolColor = new Color(1f, 0.72f, 0.38f, 0.4f);

    const float Cell = 64f;

    readonly List<MeshRenderer> poles = new List<MeshRenderer>();
    readonly List<MeshRenderer> pools = new List<MeshRenderer>();
    Material bulbMat, poolMat;
    Light[] lights;
    int[] assigned, chosen;
    float[] fade;
    bool[] releasing;
    float[] chosenDist;
    bool[] used;
    Dictionary<long, List<int>> grid;
    Transform viewer;
    float level, lastLevel = -1f, nextUpdate;

    static long Key(int a, int b) { return ((long)a << 32) | (uint)b; }

    void Start()
    {
        // Find the lamp meshes the builder made and give them our own copies of the glow materials,
        // so the material assets in your project are never changed while playing
        var world = GameObject.Find("World");
        if (world != null)
            foreach (var r in world.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (r.name.StartsWith("Lamps_")) poles.Add(r);
                else if (r.name.StartsWith("LampPools_")) pools.Add(r);
            }

        if (poles.Count > 0)
        {
            var m = poles[0].sharedMaterials;
            if (m.Length > 1) bulbMat = new Material(m[1]);
            foreach (var r in poles)
            {
                var ms = r.sharedMaterials;
                if (ms.Length > 1 && bulbMat != null) { ms[1] = bulbMat; r.sharedMaterials = ms; }
            }
        }
        if (pools.Count > 0)
        {
            poolMat = new Material(pools[0].sharedMaterial);
            foreach (var r in pools) r.sharedMaterial = poolMat;
        }

        // Spatial grid of lamps for quick "nearest lamps" searches
        grid = new Dictionary<long, List<int>>();
        for (int i = 0; i < bulbPositions.Length; i++)
        {
            long k = Key(Mathf.FloorToInt(bulbPositions[i].x / Cell), Mathf.FloorToInt(bulbPositions[i].z / Cell));
            List<int> list;
            if (!grid.TryGetValue(k, out list)) { list = new List<int>(); grid[k] = list; }
            list.Add(i);
        }

        // The small pool of real lights
        int n = Mathf.Max(0, realLights);
        lights = new Light[n];
        assigned = new int[n];
        chosen = new int[n];
        chosenDist = new float[n];
        used = new bool[n];
        fade = new float[n];
        releasing = new bool[n];
        for (int i = 0; i < n; i++)
        {
            var go = new GameObject("LampLight" + i);
            go.transform.SetParent(transform, false);
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = lightColor;
            l.range = lightRange;
            l.intensity = 0f;
            l.shadows = LightShadows.None;
            l.enabled = false;
            lights[i] = l;
            assigned[i] = -1;
        }

        SetPoolsEnabled(false);
    }

    void OnDestroy()
    {
        if (bulbMat != null) Destroy(bulbMat);
        if (poolMat != null) Destroy(poolMat);
    }

    void Update()
    {
        float daylight = TimeOfDay.Instance != null ? TimeOfDay.Instance.Daylight : 1f;
        bool wantOn = alwaysOn || daylight < onBelowDaylight;
        level = Mathf.MoveTowards(level, wantOn ? 1f : 0f, Time.deltaTime / Mathf.Max(0.1f, fadeSeconds));
        bool on = level > 0.01f;

        // Glow and light pools: only touched while the level changes
        if (!Mathf.Approximately(level, lastLevel))
        {
            lastLevel = level;
            if (bulbMat != null) bulbMat.color = Color.Lerp(bulbOffColor, bulbOnColor, level);
            if (poolMat != null) { Color c = poolColor; c.a *= level; poolMat.color = c; }
            SetPoolsEnabled(on);
        }

        if (lights == null || lights.Length == 0) return;
        if (!on)
        {
            for (int i = 0; i < lights.Length; i++)
                if (lights[i].enabled) { lights[i].enabled = false; assigned[i] = -1; fade[i] = 0f; releasing[i] = false; }
            return;
        }

        if (Time.time >= nextUpdate)
        {
            nextUpdate = Time.time + updateSeconds;
            AssignLights();
        }

        // Each light fades in on a new lamp and fades out before it is moved, so nothing pops
        float step = Time.deltaTime / Mathf.Max(0.05f, lightFadeSeconds);
        for (int i = 0; i < lights.Length; i++)
        {
            float goal = (assigned[i] >= 0 && !releasing[i]) ? 1f : 0f;
            fade[i] = Mathf.MoveTowards(fade[i], goal, step);
            if (releasing[i] && fade[i] <= 0f) { assigned[i] = -1; releasing[i] = false; }
            lights[i].intensity = lightIntensity * level * fade[i];
            lights[i].enabled = fade[i] > 0.01f;
        }
    }

    void SetPoolsEnabled(bool on)
    {
        foreach (var r in pools) if (r != null) r.enabled = on;     // switched off by day: no cost at all
    }

    // Gives the real lights to the lamps closest to the camera. Lights already on a good lamp stay there.
    void AssignLights()
    {
        if (viewer == null && Camera.main != null) viewer = Camera.main.transform;
        if (viewer == null) return;

        int n = lights.Length;
        Vector3 fwd = viewer.forward;
        fwd.y = 0f;
        if (fwd.sqrMagnitude > 0.01f) fwd.Normalize();
        Vector3 p = viewer.position + fwd * lookAhead;          // look for lamps ahead of the camera
        float maxD2 = maxLightDistance * maxLightDistance;
        int found = 0;
        for (int i = 0; i < n; i++) chosen[i] = -1;

        int cx = Mathf.FloorToInt(p.x / Cell), cz = Mathf.FloorToInt(p.z / Cell);
        int reach = Mathf.CeilToInt(maxLightDistance / Cell);
        for (int dz = -reach; dz <= reach; dz++)
            for (int dx = -reach; dx <= reach; dx++)
            {
                List<int> list;
                if (!grid.TryGetValue(Key(cx + dx, cz + dz), out list)) continue;
                foreach (int idx in list)
                {
                    float d = (bulbPositions[idx] - p).sqrMagnitude;
                    if (d > maxD2) continue;
                    if (found == n && d >= chosenDist[n - 1]) continue;

                    // insert into the sorted list of the n closest
                    int pos = found < n ? found : n - 1;
                    while (pos > 0 && chosenDist[pos - 1] > d)
                    {
                        chosen[pos] = chosen[pos - 1];
                        chosenDist[pos] = chosenDist[pos - 1];
                        pos--;
                    }
                    chosen[pos] = idx;
                    chosenDist[pos] = d;
                    if (found < n) found++;
                }
            }

        // Keep lights that are already on a chosen lamp. The others fade out first, and only then become free for a new lamp.
        for (int i = 0; i < n; i++) used[i] = false;
        for (int li = 0; li < n; li++)
        {
            if (assigned[li] < 0) continue;
            int keep = -1;
            for (int c = 0; c < found; c++) if (chosen[c] == assigned[li]) { keep = c; break; }
            if (keep >= 0) { used[keep] = true; releasing[li] = false; }
            else releasing[li] = true;
        }
        for (int c = 0; c < found; c++)
        {
            if (used[c]) continue;
            for (int li = 0; li < n; li++)
                if (assigned[li] < 0)
                {
                    assigned[li] = chosen[c];
                    releasing[li] = false;
                    fade[li] = 0f;
                    lights[li].transform.position = bulbPositions[chosen[c]];
                    break;
                }
        }
    }
}
