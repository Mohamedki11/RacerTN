using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using UnityEditor;
using UnityEngine;

// Editor tool: reads an OSM XML export (map.osm), converts lat/lon to game meters
// and saves roads, buildings, the coastline and ground-cover areas as one JSON file.
public class OsmImporter : EditorWindow
{
    [SerializeField] WorldConfig config;
    [SerializeField] string osmPath = "Assets/Game/RawData/SidiBouSaid/map.osm";
    [SerializeField] string outPath = "Assets/Game/RawData/SidiBouSaid/osm_world.json";

    [MenuItem("RacerTN/OSM Importer")]
    static void Open() { GetWindow<OsmImporter>("OSM Importer"); }

    void OnGUI()
    {
        EditorGUILayout.Space();
        config = (WorldConfig)EditorGUILayout.ObjectField("World Config", config, typeof(WorldConfig), false);
        osmPath = EditorGUILayout.TextField("OSM file", osmPath);
        outPath = EditorGUILayout.TextField("Output JSON", outPath);

        if (config == null)
        {
            EditorGUILayout.HelpBox("Drag your WorldConfig asset into the field first.", MessageType.Info);
            return;
        }
        if (GUILayout.Button("Import OSM", GUILayout.Height(28))) Run();
    }

    void Run()
    {
        try { Import(); }
        catch (Exception e) { Debug.LogError("OSM import failed: " + e); }
        finally { EditorUtility.ClearProgressBar(); }
    }

    void Import()
    {
        string full = Path.GetFullPath(osmPath);
        if (!File.Exists(full)) { Debug.LogError("File not found: " + full); return; }

        EditorUtility.DisplayProgressBar("OSM Importer", "Reading file...", 0.2f);
        XElement root = XDocument.Load(full).Root;

        var places = new List<OsmPlace>();
        var nodes = new Dictionary<long, Vector2>();
        foreach (var n in root.Elements("node"))
        {
            double lat = double.Parse((string)n.Attribute("lat"), CultureInfo.InvariantCulture);
            double lon = double.Parse((string)n.Attribute("lon"), CultureInfo.InvariantCulture);
            Vector2 gp = GeoConverter.LatLonToGame(lat, lon, config);
            nodes[long.Parse((string)n.Attribute("id"))] = gp;

            // A tagged node can be a place (cafe, hotel, viewpoint...)
            if (n.Elements("tag").Any())
            {
                var ntags = ReadTags(n);
                string pk = PlaceKind(ntags);
                if (pk != null) places.Add(MakePlace(ntags, pk, gp));
            }
        }

        var roads = new List<OsmRoad>();
        var buildings = new List<OsmBuilding>();
        var coast = new List<OsmLine>();
        var areas = new List<OsmArea>();
        var wayNodeIds = new Dictionary<long, List<long>>();   // remembered for multipolygon relations

        EditorUtility.DisplayProgressBar("OSM Importer", "Reading ways...", 0.5f);
        foreach (var w in root.Elements("way"))
        {
            var tags = ReadTags(w);

            var pts = new List<Vector2>();
            var ids = new List<long>();
            foreach (var nd in w.Elements("nd"))
            {
                long id = long.Parse((string)nd.Attribute("ref"));
                Vector2 p;
                if (nodes.TryGetValue(id, out p)) { pts.Add(p); ids.Add(id); }
            }
            wayNodeIds[long.Parse((string)w.Attribute("id"))] = ids;
            if (pts.Count < 2) continue;

            // A way can be a place too (a restaurant building, a marina, a pier...). Roads are not places.
            if (!tags.ContainsKey("highway"))
            {
                string pk = PlaceKind(tags);
                if (pk != null) places.Add(MakePlace(tags, pk, Centroid(pts)));
            }

            string value;
            if (tags.TryGetValue("highway", out value))
            {
                string roadName;
                tags.TryGetValue("name", out roadName);
                roads.Add(new OsmRoad
                {
                    type = value,
                    name = roadName ?? "",
                    lanes = ParseInt(tags, "lanes"),
                    bridge = IsSet(tags, "bridge"),
                    tunnel = IsSet(tags, "tunnel"),
                    oneway = IsOneway(tags, value),
                    roundabout = IsRoundabout(tags),
                    points = pts.ToArray()
                });
            }
            else if (tags.TryGetValue("building", out value))
            {
                if (pts.Count > 3 && pts[0] == pts[pts.Count - 1]) pts.RemoveAt(pts.Count - 1);
                if (pts.Count < 3) continue;
                buildings.Add(new OsmBuilding
                {
                    type = value,
                    levels = ParseInt(tags, "building:levels"),
                    height = ParseFloat(tags, "height"),
                    footprint = pts.ToArray()
                });
            }
            else if (tags.TryGetValue("natural", out value) && value == "coastline")
            {
                coast.Add(new OsmLine { points = pts.ToArray() });
            }
            else
            {
                // Ground-cover area: only closed outlines count
                string kind = AreaKind(tags);
                if (kind != null && pts.Count >= 4 && pts[0] == pts[pts.Count - 1])
                {
                    pts.RemoveAt(pts.Count - 1);
                    areas.Add(new OsmArea { kind = kind, name = BestName(tags), points = pts.ToArray() });
                    AddAreaPlace(places, tags, kind, pts);
                }
            }
        }

        // Multipolygon relations: big forests, parks, beaches are often stored this way.
        // We join the "outer" ways into closed rings. Inner holes are ignored for now.
        EditorUtility.DisplayProgressBar("OSM Importer", "Reading relations...", 0.8f);
        foreach (var rel in root.Elements("relation"))
        {
            var tags = ReadTags(rel);
            string type;
            if (!tags.TryGetValue("type", out type) || type != "multipolygon") continue;
            string kind = AreaKind(tags);
            if (kind == null) continue;

            var segments = new List<List<long>>();
            foreach (var m in rel.Elements("member"))
            {
                if ((string)m.Attribute("type") != "way") continue;
                if ((string)m.Attribute("role") == "inner") continue;
                List<long> ids;
                if (wayNodeIds.TryGetValue(long.Parse((string)m.Attribute("ref")), out ids) && ids.Count >= 2)
                    segments.Add(new List<long>(ids));
            }

            foreach (var ring in JoinRings(segments))
            {
                var pts = new List<Vector2>();
                for (int i = 0; i < ring.Count - 1; i++) pts.Add(nodes[ring[i]]);   // last id repeats the first
                if (pts.Count >= 3)
                {
                    areas.Add(new OsmArea { kind = kind, name = BestName(tags), points = pts.ToArray() });
                    AddAreaPlace(places, tags, kind, pts);
                }
            }
        }

        places = Deduplicate(places);

        var data = new OsmWorldData
        {
            roads = roads.ToArray(),
            buildings = buildings.ToArray(),
            coastline = coast.ToArray(),
            areas = areas.ToArray(),
            places = places.ToArray()
        };

        string outFull = Path.GetFullPath(outPath);
        Directory.CreateDirectory(Path.GetDirectoryName(outFull));
        File.WriteAllText(outFull, JsonUtility.ToJson(data, false));
        AssetDatabase.Refresh();

        // Report, so you can check that everything landed where it should
        float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
        float roadMeters = 0f;
        foreach (var r in roads)
            for (int i = 0; i < r.points.Length; i++)
            {
                Vector2 p = r.points[i];
                minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x);
                minZ = Mathf.Min(minZ, p.y); maxZ = Mathf.Max(maxZ, p.y);
                if (i > 0) roadMeters += Vector2.Distance(p, r.points[i - 1]);
            }

        string types = string.Join(", ", roads.GroupBy(r => r.type)
            .OrderByDescending(g => g.Count()).Take(8).Select(g => g.Key + " " + g.Count()));
        string areaKinds = string.Join(", ", areas.GroupBy(a => a.kind)
            .OrderByDescending(g => g.Count()).Select(g => g.Key + " " + g.Count()));

        string placeKinds = string.Join(", ", places.GroupBy(pl => pl.kind)
            .OrderByDescending(g => g.Count()).Select(g => g.Key + " " + g.Count()));
        int namedPlaces = places.Count(pl => !string.IsNullOrEmpty(pl.name));

        Debug.Log("OSM import done: " + roads.Count + " roads (" + (roadMeters / 1000f).ToString("F1") + " km), "
                  + buildings.Count + " buildings, " + coast.Count + " coastline pieces, " + areas.Count + " ground areas, "
                  + places.Count + " places (" + namedPlaces + " with a name).\n"
                  + "Road types: " + types + "\n"
                  + "Ground areas: " + areaKinds + "\n"
                  + "Places: " + placeKinds + "\n"
                  + "Road extent in game meters: X " + minX.ToString("F0") + " to " + maxX.ToString("F0")
                  + ", Z " + minZ.ToString("F0") + " to " + maxZ.ToString("F0") + "\nSaved: " + outFull);
    }

    // ---------------------------------------------------------------- ground-cover kinds

    // Turns OSM tags into one of our simple ground kinds, or null if it is not a ground area.
    static string AreaKind(Dictionary<string, string> tags)
    {
        string v;
        if (tags.TryGetValue("natural", out v))
        {
            if (v == "wood") return "forest";
            if (v == "scrub" || v == "heath") return "scrub";
            if (v == "beach" || v == "sand") return "beach";
        }
        if (tags.TryGetValue("landuse", out v))
        {
            switch (v)
            {
                case "forest": return "forest";
                case "residential": case "retail": case "commercial": return "town";
                case "industrial": return "paved";
                case "farmland": case "farmyard": case "orchard": case "vineyard": case "meadow": return "farmland";
                case "brownfield": case "construction": case "quarry": return "dirt";
                case "grass": case "village_green": case "greenfield": case "recreation_ground": return "park";
                case "cemetery": return "cemetery";
            }
        }
        if (tags.TryGetValue("leisure", out v))
        {
            switch (v)
            {
                case "park": case "garden": case "common": case "playground": return "park";
                case "pitch": return "paved";
            }
        }
        if (tags.TryGetValue("amenity", out v) && v == "parking") return "paved";
        return null;
    }

    // Chains way pieces (lists of node ids) end to end into closed rings.
    static List<List<long>> JoinRings(List<List<long>> segments)
    {
        var rings = new List<List<long>>();
        while (segments.Count > 0)
        {
            var cur = segments[0];
            segments.RemoveAt(0);
            bool grew = true;
            while (grew && cur[0] != cur[cur.Count - 1])
            {
                grew = false;
                long end = cur[cur.Count - 1];
                for (int i = 0; i < segments.Count; i++)
                {
                    var s = segments[i];
                    if (s[0] == end) { }
                    else if (s[s.Count - 1] == end) s.Reverse();
                    else continue;
                    cur.AddRange(s.GetRange(1, s.Count - 1));
                    segments.RemoveAt(i);
                    grew = true;
                    break;
                }
            }
            if (cur.Count >= 4 && cur[0] == cur[cur.Count - 1]) rings.Add(cur);   // not closed = cut by the map edge, dropped
        }
        return rings;
    }

    // ---------------------------------------------------------------- places

    // Turns OSM tags into a simple place kind, or null if it is not a place we care about.
    static string PlaceKind(Dictionary<string, string> tags)
    {
        string v;
        if (tags.TryGetValue("amenity", out v))
        {
            switch (v)
            {
                case "cafe": return "cafe";
                case "restaurant": return "restaurant";
                case "fast_food": return "fast_food";
                case "bank": return "bank";
                case "pharmacy": return "pharmacy";
                case "police": return "police";
                case "post_office": return "post_office";
                case "bus_station": return "bus_station";
                case "fuel": return "fuel";
                case "marketplace": return "market";
                case "arts_centre": return "arts";
                case "place_of_worship": return "worship";
                case "school": case "college": case "university": return "school";
            }
        }
        if (tags.TryGetValue("tourism", out v))
        {
            switch (v)
            {
                case "hotel": case "guest_house": case "hostel": return "hotel";
                case "viewpoint": return "viewpoint";
                case "museum": case "gallery": return "museum";
                case "attraction": return "attraction";
            }
        }
        if (tags.ContainsKey("historic")) return "historic";
        if (tags.TryGetValue("man_made", out v))
        {
            switch (v)
            {
                case "pier": return "pier";
                case "breakwater": return "breakwater";
                case "tower": return "tower";
                case "lighthouse": return "lighthouse";
                case "reservoir_covered": return "reservoir";
            }
        }
        if (tags.TryGetValue("leisure", out v))
        {
            switch (v)
            {
                case "marina": return "marina";
                case "sports_centre": return "sports";
            }
        }
        if (tags.TryGetValue("place", out v))
        {
            switch (v)
            {
                case "suburb": case "neighbourhood": case "village": case "town": case "hamlet": case "locality": return "district";
            }
        }
        if (tags.TryGetValue("highway", out v) && v == "bus_stop") return "bus_stop";
        return null;
    }

    // The name to show in the game. Unity's default font cannot draw Arabic, so a name in Latin letters wins:
    // French, English, an international name, the normal name, and only then Arabic.
    static string BestName(Dictionary<string, string> tags)
    {
        string v, firstAny = "";
        foreach (string key in new[] { "name:fr", "name:en", "int_name", "name", "brand", "name:ar" })
        {
            if (!tags.TryGetValue(key, out v) || string.IsNullOrWhiteSpace(v)) continue;
            v = v.Trim();
            if (firstAny.Length == 0) firstAny = v;
            if (IsMostlyLatin(v)) return v;
        }
        return firstAny;
    }

    // The original OSM name (may be Arabic), or "" if it is the same as the shown name.
    static string LocalName(Dictionary<string, string> tags, string shown)
    {
        string v;
        if (tags.TryGetValue("name", out v) && !string.IsNullOrWhiteSpace(v) && v.Trim() != shown) return v.Trim();
        return "";
    }

    static bool IsMostlyLatin(string s)
    {
        int letters = 0, latin = 0;
        foreach (char c in s)
        {
            if (!char.IsLetter(c)) continue;
            letters++;
            if (c < 0x250) latin++;       // basic Latin + accented letters
        }
        return letters > 0 && latin * 2 >= letters;
    }

    static OsmPlace MakePlace(Dictionary<string, string> tags, string kind, Vector2 pos)
    {
        string name = BestName(tags);
        return new OsmPlace { name = name, nameLocal = LocalName(tags, name), kind = kind, position = pos, importance = KindImportance(kind) };
    }

    // How important a kind of place is on the big map: regions first, then landmarks, then shops.
    static int KindImportance(string kind)
    {
        switch (kind)
        {
            case "district": return 100;
            case "marina": case "pier": case "breakwater": case "lighthouse": case "historic": case "attraction": return 75;
            case "beach": case "park": case "forest": case "cemetery": return 60;
            case "viewpoint": case "museum": case "worship": case "reservoir": case "tower": case "hotel": return 50;
            case "police": case "post_office": case "bus_station": case "school": case "arts": case "market": case "sports": return 35;
        }
        return 20;                            // cafes, restaurants, shops, bus stops...
    }

    // Big named parks, beaches, forests and the cemetery become places too, so the map can label them.
    static void AddAreaPlace(List<OsmPlace> places, Dictionary<string, string> tags, string areaKind, List<Vector2> ring)
    {
        string name = BestName(tags);
        if (name.Length == 0) return;
        string kind = null;
        switch (areaKind)
        {
            case "park": case "forest": case "beach": case "cemetery": kind = areaKind; break;
        }
        if (kind == null) return;
        places.Add(new OsmPlace { name = name, nameLocal = LocalName(tags, name), kind = kind, position = Centroid(ring), importance = KindImportance(kind) });
    }

    // Middle of an outline or a line (the repeated closing point is ignored)
    static Vector2 Centroid(List<Vector2> pts)
    {
        int n = pts.Count;
        if (n > 1 && pts[0] == pts[n - 1]) n--;
        Vector2 sum = Vector2.zero;
        for (int i = 0; i < n; i++) sum += pts[i];
        return sum / Mathf.Max(1, n);
    }

    // The same cafe can be both a point and a building outline. Keep one of them.
    static List<OsmPlace> Deduplicate(List<OsmPlace> list)
    {
        var result = new List<OsmPlace>();
        foreach (var p in list)
        {
            bool dup = false;
            foreach (var q in result)
            {
                if (q.kind != p.kind) continue;
                if (Vector2.Distance(q.position, p.position) > 25f) continue;
                if (q.name != p.name && q.name.Length > 0 && p.name.Length > 0) continue;   // two different names: two places
                if (q.name.Length == 0) q.name = p.name;
                dup = true;
                break;
            }
            if (!dup) result.Add(p);
        }
        return result;
    }

    // ---------------------------------------------------------------- small helpers

    static Dictionary<string, string> ReadTags(XElement e)
    {
        var tags = new Dictionary<string, string>();
        foreach (var t in e.Elements("tag"))
            tags[(string)t.Attribute("k")] = (string)t.Attribute("v");
        return tags;
    }

    static bool IsRoundabout(Dictionary<string, string> tags)
    {
        string v;
        return tags.TryGetValue("junction", out v) && (v == "roundabout" || v == "circular");
    }

    // One-way: tagged so, or a roundabout, or a motorway (one-way by default in OSM)
    static bool IsOneway(Dictionary<string, string> tags, string highway)
    {
        string v;
        if (tags.TryGetValue("oneway", out v)) return v == "yes" || v == "1" || v == "true" || v == "-1";
        return IsRoundabout(tags) || highway == "motorway";
    }

    static bool IsSet(Dictionary<string, string> tags, string key)
    {
        string v;
        return tags.TryGetValue(key, out v) && v != "no";
    }

    static int ParseInt(Dictionary<string, string> tags, string key)
    {
        string v; int result;
        return tags.TryGetValue(key, out v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out result) ? result : 0;
    }

    static float ParseFloat(Dictionary<string, string> tags, string key)
    {
        string v; float result;
        if (!tags.TryGetValue(key, out v)) return 0f;
        v = v.Replace("m", "").Trim();
        return float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out result) ? result : 0f;
    }
}
