using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// RacerTN > Money Missions
/// Makes five side missions (Story Order 0: always open, can be repeated for money), from easy to very hard.
/// Every place is put on the nearest real road, and every clock is counted from the real road distance.
/// They live under one object, "Money Missions". You can move any stop or change any number afterwards:
/// "Only count the clocks again" then keeps your changes and only updates the seconds.
/// Put this file in Assets/Game/Editor.
/// </summary>
public class MoneyMissions : EditorWindow
{
    const string RootName = "Money Missions";
    const string JsonPath = "Assets/Game/RawData/SidiBouSaid/osm_world.json";
    const string MatFolder = "Assets/Game/Materials/Missions";
    const float StartSeconds = 10f;                 // extra seconds on every leg, to start moving

    class Stop
    {
        public string name, from, text; public Vector2 at; public bool load;
        public Stop(string name, float x, float z, string from, string text, bool load = false)
        { this.name = name; at = new Vector2(x, z); this.from = from; this.text = text; this.load = load; }
    }

    class Job
    {
        public string id, title, level, description, cargo;
        public Vector2 start;
        public int reward, maxCops = -1;
        public float averageKmh, fragility = 1f, hour = -1f, startHeat, heat = 1f, copSpeed = 1f;
        public Stop[] stops;                        // the text arrives while you drive TO that stop
    }

    // The average speed is what you need to arrive in time (your own story missions ask for 40 to 48 km/h)
    static readonly Job[] Jobs =
    {
        new Job { id = "Fresh_Bread", title = "Fresh Bread", level = "Easy", description = "A short drive. No police.",
            cargo = "Bread", start = new Vector2(4653, 4781), reward = 250, averageKmh = 28f, fragility = 0.6f, hour = 8f, heat = 0f,
            stops = new[] { new Stop("Village cafe", 5337, 4846, "Uncle Salah", "The cafe opens soon. Bring it warm, my son.") } },

        new Job { id = "Spare_Parts", title = "Spare Parts", level = "Normal", description = "Pick up the parts, bring them to the garage.",
            cargo = "Car parts", start = new Vector2(4409, 4827), reward = 450, averageKmh = 38f, fragility = 0.7f, hour = 14f, maxCops = 1, copSpeed = 1.1f,
            stops = new[] { new Stop("Parts seller", 4804, 5861, "Kouki", "The seller closes soon. And don't scratch my car!", true),
                            new Stop("Garage", 4398, 4514, "Kouki", "Got them? Now the garage. Fast!") } },

        new Job { id = "Wedding_Glasses", title = "Wedding Glasses", level = "Careful", description = "They break very easily. No police.",
            cargo = "Glasses", start = new Vector2(5002, 4595), reward = 700, averageKmh = 38f, fragility = 2.2f, hour = 17f, heat = 0f,
            stops = new[] { new Stop("Wedding hall", 4213, 5704, "The bride's mother", "200 glasses. I counted them. Drive gently.") } },

        new Job { id = "Fresh_Fish", title = "Fresh Fish", level = "Hard", description = "Three restaurants before the ice melts.",
            cargo = "Fish", start = new Vector2(4964, 4210), reward = 1200, averageKmh = 48f, hour = 11f, heat = 1.5f, maxCops = 2, copSpeed = 1.2f,
            stops = new[] { new Stop("Restaurant 1", 4857, 5220, "Fisherman", "Three restaurants. The ice is melting. Go!"),
                            new Stop("Restaurant 2", 5337, 4846, "Fisherman", "One done. The next one is already angry."),
                            new Stop("Restaurant 3", 4894, 5908, "Fisherman", "Last one. I can smell it from here.") } },

        new Job { id = "Night_Shift", title = "Night Shift", level = "Very hard", description = "The police know about it before you start.",
            cargo = "Cigarettes", start = new Vector2(4284, 5721), reward = 2200, averageKmh = 46f, fragility = 1.2f, hour = 23f, startHeat = 1f, maxCops = 3, copSpeed = 1.35f,
            stops = new[] { new Stop("The port", 5505, 4486, "Unknown number", "They know your car. Don't stop."),
                            new Stop("Safe house", 4409, 4827, "Unknown number", "The boat is gone. Hide the rest. Move!") } },
    };

    [SerializeField] float clock = 1f;
    [SerializeField] TextAsset osmJson;
    string report = "";
    Vector2 scroll;

    [MenuItem("RacerTN/Money Missions")]
    static void Open()
    {
        var w = GetWindow<MoneyMissions>("Money Missions");
        w.minSize = new Vector2(460, 420);
    }

    void OnEnable() { if (osmJson == null) osmJson = AssetDatabase.LoadAssetAtPath<TextAsset>(JsonPath); }

    void OnGUI()
    {
        osmJson = (TextAsset)EditorGUILayout.ObjectField("Map data (osm_world)", osmJson, typeof(TextAsset), false);
        clock = EditorGUILayout.Slider("Clock (1.2 = 20% more time)", clock, 0.6f, 2f);
        EditorGUILayout.Space();

        GUI.enabled = !Application.isPlaying && osmJson != null;
        var root = GameObject.Find(RootName);
        if (GUILayout.Button(root == null ? "Make the 5 missions" : "Make them again (your changes to them are lost)", GUILayout.Height(34)))
        {
            if (root == null || EditorUtility.DisplayDialog("Money Missions", "Delete the 5 money missions and make them again?\nYour story missions are not touched.", "Yes", "Cancel"))
                Make();
        }
        if (root != null && GUILayout.Button("Only count the clocks again (after moving a stop)")) CountClocks();
        GUI.enabled = true;

        root = GameObject.Find(RootName);
        if (root != null)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Show me", EditorStyles.boldLabel);
            foreach (Transform t in root.transform)
                if (GUILayout.Button(t.name.Replace('_', ' ')))
                {
                    Selection.activeGameObject = t.gameObject;
                    if (SceneView.lastActiveSceneView != null) SceneView.lastActiveSceneView.Frame(new Bounds(t.position, Vector3.one * 50f), false);
                }
        }

        scroll = EditorGUILayout.BeginScrollView(scroll);
        if (report.Length > 0) EditorGUILayout.HelpBox(report, MessageType.None);
        EditorGUILayout.EndScrollView();
    }

    // ---------------------------------------------------------------- making them

    RoadNet Roads()
    {
        var data = JsonUtility.FromJson<OsmWorldData>(osmJson.text);
        if (data == null || data.roads == null) { report = "This file has no roads. Drag osm_world.json into the first box."; return null; }
        var net = new RoadNet(data, OnTerrain);
        if (net.Count == 0) { report = "No roads found on the terrain. Is the map scene open, with its terrains?"; return null; }
        return net;
    }

    void Make()
    {
        var net = Roads();
        if (net == null) return;
        var old = GameObject.Find(RootName);
        if (old != null) Undo.DestroyObjectImmediate(old);

        // the pickups must not sit on a story pickup
        var taken = new List<Vector2>();
        foreach (var p in Object.FindObjectsByType<MissionPickup>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            taken.Add(new Vector2(p.transform.position.x, p.transform.position.z));

        var root = new GameObject(RootName);
        Undo.RegisterCreatedObjectUndo(root, "Make money missions");
        Material green = PickupMaterial();
        report = "";

        foreach (var job in Jobs)
        {
            int start = net.Nearest(job.start, taken, 40f);
            taken.Add(net.Position(start));

            var go = new GameObject(job.id);
            go.transform.SetParent(root.transform, false);
            go.transform.position = OnRoad(net.Position(start));
            var col = go.AddComponent<SphereCollider>();              // must come before MissionPickup
            col.isTrigger = true;
            col.radius = 6f;
            var m = go.AddComponent<MissionPickup>();
            m.title = job.title;
            m.description = job.description;
            m.reward = job.reward;
            m.daysCost = 1;
            m.storyOrder = 0;
            m.hasCargo = true;
            m.cargoName = job.cargo;
            m.fragility = job.fragility;
            m.startHour = job.hour;
            m.startHeat = job.startHeat;
            m.heatMultiplier = job.heat;
            m.maxCops = job.maxCops;
            m.copSpeedMultiplier = job.copSpeed;
            go.AddComponent<MissionBeam>().color = new Color(0.2f, 1f, 0.4f, 1f);
            Marker(go.transform, green);

            for (int i = 0; i < job.stops.Length; i++)
            {
                var s = job.stops[i];
                var so = new GameObject("L" + (i + 1) + "_" + s.name.Replace(' ', '_'));
                so.transform.SetParent(go.transform, false);
                so.transform.position = OnRoad(net.Position(net.Nearest(s.at, null, 0f)));
                var stop = so.AddComponent<MissionStop>();
                stop.label = s.name;
                stop.radius = 10f;
                stop.cargo = s.load ? MissionStop.CargoAction.Load : MissionStop.CargoAction.Keep;
                stop.textFrom = s.from;
                stop.textMessage = s.text;
                stop.textWhen = MissionStop.TextWhen.DuringLeg;
                stop.textDelay = 1.5f;
                stop.textSeconds = 7f;
            }
        }
        SetClocks(net, root, true);
        EditorSceneManager.MarkAllScenesDirty();
        Selection.activeGameObject = root;
    }

    void CountClocks()
    {
        var net = Roads();
        if (net == null) return;
        report = "";
        SetClocks(net, GameObject.Find(RootName), false);
        EditorSceneManager.MarkAllScenesDirty();
    }

    /// <summary>Every leg: seconds = road metres / average speed + 10. Also turns the pickup so a restart faces the right way.</summary>
    void SetClocks(RoadNet net, GameObject root, bool turn)
    {
        foreach (var job in Jobs)
        {
            Transform t = root.transform.Find(job.id);
            var m = t != null ? t.GetComponent<MissionPickup>() : null;
            if (m == null) { report += job.title + ": not found\n\n"; continue; }
            Undo.RecordObject(m, "Count clocks");
            float metres = 0f, seconds = 0f;
            string clocks = "";
            Vector3 from = t.position;
            bool first = true, ok = true;
            foreach (var stop in t.GetComponentsInChildren<MissionStop>(true))
            {
                Vector2 ahead;
                float d = net.Distance(Flat(from), Flat(stop.transform.position), out ahead);
                if (d < 0f) { ok = false; d = Vector2.Distance(Flat(from), Flat(stop.transform.position)) * 1.4f; }
                float s = Mathf.Ceil((d / (job.averageKmh / 3.6f) + StartSeconds) * clock / 5f) * 5f;
                Undo.RecordObject(stop, "Count clocks");
                stop.timer = s;
                EditorUtility.SetDirty(stop);
                if (first && turn && ahead.sqrMagnitude > 0.01f)
                {
                    // the stops are children: keep them where they are while the pickup turns
                    var keep = new List<Vector3>();
                    foreach (Transform c in t) keep.Add(c.position);
                    t.rotation = Quaternion.Euler(0f, Mathf.Atan2(ahead.x, ahead.y) * Mathf.Rad2Deg, 0f);
                    int k = 0;
                    foreach (Transform c in t) c.position = keep[k++];
                }
                first = false;
                metres += d;
                seconds += s;
                clocks += (clocks.Length > 0 ? " + " : "") + s.ToString("0") + " s";
                from = stop.transform.position;
            }
            m.timeLimit = seconds;
            EditorUtility.SetDirty(m);
            report += m.title + "  (" + job.level + ")   " + (metres / 1000f).ToString("0.0") + " km,  clock " + clocks + ",  " + m.reward + " DT\n" +
                      (ok ? "" : "   No road between two places: move that stop, then count the clocks again.\n") + "\n";
        }
        Debug.Log("Money missions:\n" + report);
    }

    // ---------------------------------------------------------------- places

    static Vector2 Flat(Vector3 p) { return new Vector2(p.x, p.z); }

    static bool OnTerrain(Vector2 p)
    {
        const float edge = 25f;
        foreach (var t in Terrain.activeTerrains)
        {
            Vector3 o = t.transform.position, s = t.terrainData.size;
            if (p.x < o.x || p.x > o.x + s.x || p.y < o.z || p.y > o.z + s.z) continue;
            // not at the edge of the world
            return HasTerrain(p + new Vector2(edge, 0f)) && HasTerrain(p - new Vector2(edge, 0f)) && HasTerrain(p + new Vector2(0f, edge)) && HasTerrain(p - new Vector2(0f, edge));
        }
        return false;
    }

    static bool HasTerrain(Vector2 p)
    {
        foreach (var t in Terrain.activeTerrains)
        {
            Vector3 o = t.transform.position, s = t.terrainData.size;
            if (p.x >= o.x && p.x <= o.x + s.x && p.y >= o.z && p.y <= o.z + s.z) return true;
        }
        return false;
    }

    // The height of the road here (a little above the terrain), never the roof of a car or a bridge high above
    static Vector3 OnRoad(Vector2 p)
    {
        float y = 0f;
        foreach (var t in Terrain.activeTerrains)
        {
            Vector3 o = t.transform.position, s = t.terrainData.size;
            if (p.x < o.x || p.x > o.x + s.x || p.y < o.z || p.y > o.z + s.z) continue;
            y = t.SampleHeight(new Vector3(p.x, 0f, p.y)) + o.y;
            break;
        }
        float best = y;
        foreach (var h in Physics.RaycastAll(new Vector3(p.x, y + 2f, p.y), Vector3.down, 4f, ~0, QueryTriggerInteraction.Ignore))
            if (h.rigidbody == null && h.point.y > best) best = h.point.y;
        return new Vector3(p.x, best, p.y);
    }

    // ---------------------------------------------------------------- look

    static void Marker(Transform parent, Material mat)
    {
        var v = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        v.name = "Marker";
        Object.DestroyImmediate(v.GetComponent<Collider>());
        v.transform.SetParent(parent, false);
        v.transform.localPosition = new Vector3(0f, 0.1f, 0f);
        v.transform.localScale = new Vector3(10f, 0.1f, 10f);
        v.GetComponent<Renderer>().sharedMaterial = mat;
    }

    static Material PickupMaterial()
    {
        string path = MatFolder + "/M_Mission_Pickup.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat != null) return mat;
        Directory.CreateDirectory(MatFolder);
        AssetDatabase.Refresh();
        mat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
        mat.SetColor("_BaseColor", new Color(0.2f, 1f, 0.4f));
        AssetDatabase.CreateAsset(mat, path);
        return mat;
    }

    // ---------------------------------------------------------------- the roads as a network (same rules as the route line)

    internal class RoadNet
    {
        struct Link { public int to; public float metres, cost; }
        readonly List<Vector2> pos = new List<Vector2>();
        readonly List<List<Link>> links = new List<List<Link>>();
        readonly List<bool> street = new List<bool>();              // a normal street: good for a pickup or a stop
        readonly Dictionary<long, int> known = new Dictionary<long, int>();
        readonly HashSet<int> bridges = new HashSet<int>();         // never joined to the road below them
        bool[] main;

        public int Count { get { return pos.Count; } }
        public Vector2 Position(int i) { return pos[i]; }

        public RoadNet(OsmWorldData data, System.Func<Vector2, bool> inside)
        {
            foreach (var r in data.roads)
            {
                float f = Factor(r.type);
                if (f <= 0f || r.points == null) continue;
                bool good = f <= 1f && !r.bridge && !r.tunnel;
                int prev = -1;
                for (int i = 0; i < r.points.Length; i++)
                {
                    Vector2 a = r.points[Mathf.Max(0, i - 1)], b = r.points[i];
                    int steps = i == 0 ? 1 : Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / 15f));
                    for (int s = 1; s <= steps; s++)
                    {
                        Vector2 p = Vector2.Lerp(a, b, s / (float)steps);
                        if (!inside(p)) { prev = -1; continue; }
                        int cur = Node(p);
                        if (!good) street[cur] = false;
                        if (r.bridge || r.tunnel) bridges.Add(cur);
                        if (prev >= 0 && prev != cur) Join(prev, cur, f);
                        prev = cur;
                    }
                }
            }
            JoinGaps();
            KeepBiggest();
        }

        static float Factor(string type)
        {
            switch (type)
            {
                case "motorway": case "motorway_link": case "trunk": case "trunk_link": case "primary": case "primary_link": return 0.85f;
                case "secondary": case "secondary_link": case "tertiary": case "tertiary_link": return 0.9f;
                case "unclassified": case "residential": return 1f;
                case "living_street": case "service": return 1.3f;
                case "track": return 1.6f;
            }
            return 0f;
        }

        int Node(Vector2 p)
        {
            long key = ((long)Mathf.RoundToInt(p.x * 20f) << 32) | (uint)Mathf.RoundToInt(p.y * 20f);
            int id;
            if (known.TryGetValue(key, out id)) return id;
            known[key] = id = pos.Count;
            pos.Add(p);
            links.Add(new List<Link>());
            street.Add(true);
            return id;
        }

        void Join(int a, int b, float factor)
        {
            float d = Vector2.Distance(pos[a], pos[b]);
            links[a].Add(new Link { to = b, metres = d, cost = d * factor });
            links[b].Add(new Link { to = a, metres = d, cost = d * factor });
        }

        int[] Groups()
        {
            var group = new int[pos.Count];
            int id = 0;
            var todo = new Stack<int>();
            for (int i = 0; i < group.Length; i++)
            {
                if (group[i] != 0) continue;
                group[i] = ++id;
                todo.Push(i);
                while (todo.Count > 0)
                    foreach (var l in links[todo.Pop()])
                        if (group[l.to] == 0) { group[l.to] = id; todo.Push(l.to); }
            }
            return group;
        }

        // Two roads that almost touch (less than 10 m) are one road for a car
        void JoinGaps()
        {
            var group = Groups();
            var cells = new Dictionary<long, List<int>>();
            for (int i = 0; i < pos.Count; i++)
            {
                long k = Cell(pos[i], 0, 0);
                List<int> l;
                if (!cells.TryGetValue(k, out l)) cells[k] = l = new List<int>();
                l.Add(i);
            }
            for (int i = 0; i < pos.Count; i++)
            {
                if (bridges.Contains(i)) continue;
                int best = -1;
                float bestD = 10f;
                for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        List<int> l;
                        if (!cells.TryGetValue(Cell(pos[i], dx, dy), out l)) continue;
                        foreach (int j in l)
                        {
                            if (group[j] == group[i] || bridges.Contains(j)) continue;
                            float d = Vector2.Distance(pos[i], pos[j]);
                            if (d < bestD) { bestD = d; best = j; }
                        }
                    }
                if (best >= 0) Join(i, best, 1.5f);
            }
        }

        static long Cell(Vector2 p, int dx, int dy) { return ((long)(Mathf.FloorToInt(p.x / 10f) + dx) << 32) | (uint)(Mathf.FloorToInt(p.y / 10f) + dy); }

        void KeepBiggest()
        {
            var group = Groups();
            var size = new Dictionary<int, int>();
            int best = 0;
            foreach (int x in group)
            {
                int n;
                size.TryGetValue(x, out n);
                size[x] = n + 1;
                if (best == 0 || size[x] > size[best]) best = x;
            }
            main = new bool[pos.Count];
            for (int i = 0; i < main.Length; i++) main[i] = group[i] == best;
        }

        /// <summary>The nearest good street point: not in a junction, and not closer than 'apart' to the taken places.</summary>
        public int Nearest(Vector2 p, List<Vector2> taken, float apart)
        {
            int best = -1;
            float bestScore = float.MaxValue;
            for (int i = 0; i < pos.Count; i++)
            {
                if (!main[i]) continue;
                float score = Vector2.Distance(pos[i], p);
                if (!street[i]) score += 120f;                      // a small service road only if no street is near
                if (links[i].Count != 2) score += 25f;              // junctions and dead ends
                if (taken != null) foreach (var t in taken) if (Vector2.Distance(t, pos[i]) < apart) score += 1000f;
                if (score < bestScore) { bestScore = score; best = i; }
            }
            return best;
        }

        /// <summary>Metres from this place to the nearest road that a car can really reach.</summary>
        public float Gap(Vector2 p)
        {
            int i = Closest(p);
            return i < 0 ? 9999f : Vector2.Distance(pos[i], p);
        }

        int Closest(Vector2 p)
        {
            int best = -1;
            float d = float.MaxValue;
            for (int i = 0; i < pos.Count; i++)
                if (main[i] && (pos[i] - p).sqrMagnitude < d) { d = (pos[i] - p).sqrMagnitude; best = i; }
            return best;
        }

        /// <summary>Metres by road, or -1. 'ahead' = the direction to leave in.</summary>
        public float Distance(Vector2 from, Vector2 to, out Vector2 ahead)
        {
            ahead = Vector2.zero;
            int a = Closest(from), b = Closest(to);
            if (a < 0 || b < 0) return -1f;

            // searched backwards (from the goal), so the way ahead can be read from the start
            var cost = new Dictionary<int, float>();
            var metres = new Dictionary<int, float>();
            var next = new Dictionary<int, int>();
            var done = new HashSet<int>();
            var open = new SortedSet<Entry>(new ByCost());
            cost[b] = 0f;
            metres[b] = 0f;
            open.Add(new Entry { cost = 0f, node = b });
            while (open.Count > 0)
            {
                var e = open.Min;
                open.Remove(e);
                if (!done.Add(e.node)) continue;
                if (e.node == a) break;
                foreach (var l in links[e.node])
                {
                    float c = e.cost + l.cost, old;
                    if (done.Contains(l.to) || (cost.TryGetValue(l.to, out old) && old <= c)) continue;
                    cost[l.to] = c;
                    metres[l.to] = metres[e.node] + l.metres;
                    next[l.to] = e.node;
                    open.Add(new Entry { cost = c, node = l.to });
                }
            }
            if (!done.Contains(a)) return -1f;
            int n = a;
            while (next.ContainsKey(n) && (pos[n] - pos[a]).magnitude < 8f) n = next[n];
            ahead = pos[n] - pos[a];
            return metres[a] + Vector2.Distance(from, pos[a]) + Vector2.Distance(to, pos[b]);
        }

        struct Entry { public float cost; public int node; }
        class ByCost : IComparer<Entry>
        {
            public int Compare(Entry x, Entry y) { int c = x.cost.CompareTo(y.cost); return c != 0 ? c : x.node.CompareTo(y.node); }
        }
    }
}
