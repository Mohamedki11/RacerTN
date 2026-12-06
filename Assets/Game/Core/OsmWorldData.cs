using System;
using UnityEngine;

[Serializable]
public class OsmRoad
{
    public string type;        // motorway, primary, residential, footway...
    public string name;
    public int lanes;          // 0 = unknown
    public bool bridge;
    public bool tunnel;
    public bool oneway;        // one direction only (one side of a dual carriageway, a slip road, a roundabout)
    public bool roundabout;    // part of a roundabout ring
    public Vector2[] points;   // game meters: x = east, y = north (game Z)
}

[Serializable]
public class OsmBuilding
{
    public string type;        // yes, house, apartments...
    public int levels;         // 0 = unknown
    public float height;       // meters, 0 = unknown
    public Vector2[] footprint;
}

[Serializable]
public class OsmLine
{
    public Vector2[] points;   // order kept: in OSM the land is on the LEFT of a coastline
}

// A ground-cover area (forest, park, farmland, beach...). One closed outline, last point NOT repeated.
[Serializable]
public class OsmArea
{
    public string kind;        // town, paved, forest, scrub, farmland, dirt, park, cemetery, beach
    public string name;        // "" if OSM has no name for it
    public Vector2[] points;   // game meters, same convention as the others
}

// A named (or unnamed) place of interest: a cafe, hotel, viewpoint, district...
[Serializable]
public class OsmPlace
{
    public string name;        // Latin-letter name when OSM has one (French / English first), "" if none
    public string nameLocal;   // the original OSM name (can be Arabic), "" if the same as name
    public string kind;        // cafe, restaurant, hotel, viewpoint, marina, district...
    public int importance;     // 0 to 100: how big / important it is, for the big map (districts 100, small shops 20)
    public Vector2 position;   // game meters: x = east, y = north (game Z)
}

[Serializable]
public class OsmWorldData
{
    public OsmRoad[] roads;
    public OsmBuilding[] buildings;
    public OsmLine[] coastline;
    public OsmArea[] areas;    // ground-cover areas
    public OsmPlace[] places;  // NEW: named places for missions
}
