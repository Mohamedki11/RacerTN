using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Player;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>
/// RacerTN > Build Game
/// 1. Check everything: scenes, code, shaders, pink materials, missions... and says what is wrong in simple words.
/// 2. Fix: repairs what can be repaired by itself.
/// 3. Build: makes the .exe, with the credits and the licences next to it, and opens the folder.
/// Test tools (free camera, F keys, telemetry, test clock, Test Start Leg) are switched off in the .exe by itself.
/// Your scene is not changed by that. Put this file in Assets/Game/Editor.
/// </summary>
public class BuildGame : EditorWindow
{
    const string Menu = "MainMenu", Map = "Map_SidiBouSaid";       // the same names as in SceneLoader
    const string EditorFolder = "Assets/Game/Editor";
    const string MaterialFolder = "Assets/Game/Resources/BuildShaders";

    // Shaders that the scripts look up by name while the game runs: a build would leave them out
    static readonly string[] Shaders =
    {
        "RacerTN/SkyBlend", "RacerTN/RouteLine", "Skybox/Procedural", "Sprites/Default", "Universal Render Pipeline/Unlit",
        "RacerTN/SpeedBlur", "RacerTN/GarageRoom",
    };

    enum Level { Good, Warning, Problem }
    class Item { public Level level; public string text; public Action fix; }

    readonly List<Item> items = new List<Item>();
    [SerializeField] bool testBuild = true;
    Vector2 scroll;
    string result = "";

    [MenuItem("RacerTN/Build Game")]
    static void Open()
    {
        var w = GetWindow<BuildGame>("Build Game");
        w.minSize = new Vector2(520, 480);
    }

    // ---------------------------------------------------------------- window

    void OnGUI()
    {
        GUI.enabled = !Application.isPlaying && !EditorApplication.isCompiling;
        if (GUILayout.Button("1.  Check everything", GUILayout.Height(32))) Later(Check);

        int fixes = items.Count(i => i.fix != null && i.level != Level.Good);
        GUI.enabled = GUI.enabled && fixes > 0;
        if (GUILayout.Button("2.  Fix what can be fixed" + (fixes > 0 ? "  (" + fixes + ")" : ""), GUILayout.Height(32))) Later(FixAll);

        GUI.enabled = !Application.isPlaying && !EditorApplication.isCompiling && items.Count > 0;
        EditorGUILayout.Space();
        testBuild = EditorGUILayout.ToggleLeft("Test build (errors show on the screen). Untick it for your friend.", testBuild);
        if (GUILayout.Button("3.  Build the game", GUILayout.Height(38))) Later(Build);
        GUI.enabled = true;

        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("Open the build folder")) { Directory.CreateDirectory(Root); EditorUtility.RevealInFinder(Root); }
        if (GUILayout.Button("Show the log of the game (send it to Claude if it crashes)"))
        {
            string log = Path.Combine(Application.persistentDataPath, "Player.log");
            EditorUtility.RevealInFinder(File.Exists(log) ? log : Application.persistentDataPath);
        }
        EditorGUILayout.EndHorizontal();
        if (GUILayout.Button("4.  Read the errors of my last test of the .exe", GUILayout.Height(26))) Later(ReadLog);

        scroll = EditorGUILayout.BeginScrollView(scroll);
        if (result.Length > 0) EditorGUILayout.HelpBox(result, MessageType.Info);
        foreach (var i in items.OrderByDescending(x => (int)x.level))
            EditorGUILayout.HelpBox((i.level == Level.Good ? "OK   " : "") + i.text + (i.fix != null && i.level != Level.Good ? "\n(button 2 fixes this)" : ""),
                i.level == Level.Good ? MessageType.None : i.level == Level.Warning ? MessageType.Warning : MessageType.Error);
        EditorGUILayout.EndScrollView();
    }

    // Long work must not run in the middle of drawing the window
    void Later(Action a)
    {
        EditorApplication.delayCall += () =>
        {
            try { a(); }
            finally { EditorUtility.ClearProgressBar(); if (this != null) Repaint(); }
        };
    }

    void Add(Level level, string text, Action fix = null) { items.Add(new Item { level = level, text = text, fix = fix }); }

    // ---------------------------------------------------------------- 1. check

    void Check()
    {
        items.Clear();
        result = "";
        Progress("Scenes", 0.05f); CheckScenes();
        Progress("Code", 0.2f); CheckCode();
        Progress("Shaders", 0.5f); CheckShaders();
        Progress("Objects in the map", 0.6f); CheckMap();
        Progress("Missions", 0.7f); CheckMissions();
        Progress("Important objects", 0.8f); CheckSystems();
        Progress("Cars", 0.85f); CheckCars();
        Progress("Garage", 0.9f); CheckGarage();
        CheckComputer();
        CheckRest();
        int problems = items.Count(i => i.level == Level.Problem), warnings = items.Count(i => i.level == Level.Warning);
        result = problems == 0 ? (warnings == 0 ? "Everything is good. You can build." : "No real problem, " + warnings + " thing(s) to look at. You can build.")
                               : problems + " problem(s) to solve before the build.";
        Debug.Log("Build Game check: " + result + "\n" + string.Join("\n", items.Select(i => i.level + ": " + i.text).ToArray()));
    }

    static void Progress(string what, float f) { EditorUtility.DisplayProgressBar("Build Game", what + "...", f); }

    static string ScenePath(string name)
    {
        foreach (var guid in AssetDatabase.FindAssets(name + " t:Scene"))
        {
            string p = AssetDatabase.GUIDToAssetPath(guid);
            if (p.StartsWith("Assets/") && Path.GetFileNameWithoutExtension(p) == name) return p;
        }
        return null;
    }

    void CheckScenes()
    {
        string menu = ScenePath(Menu), map = ScenePath(Map);
        if (menu == null) Add(Level.Problem, "The scene \"" + Menu + "\" was not found.");
        if (map == null) Add(Level.Problem, "The scene \"" + Map + "\" was not found.");
        if (menu == null || map == null) return;

        var list = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
        if (list.Length == 2 && list[0] == menu && list[1] == map) Add(Level.Good, "Scenes: the menu first, then the map.");
        else Add(Level.Problem, "The scene list is not right. It must be: " + Menu + ", then " + Map + ".", () =>
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(menu, true), new EditorBuildSettingsScene(map, true) });
    }

    void CheckCode()
    {
        // Editor tools that are not in an Editor folder stop the build
        var wrong = new List<string>();
        foreach (var guid in AssetDatabase.FindAssets("t:MonoScript", new[] { "Assets" }))
        {
            string p = AssetDatabase.GUIDToAssetPath(guid);
            if (!p.EndsWith(".cs") || p.Contains("/Editor/")) continue;
            string assembly = UnityEditor.Compilation.CompilationPipeline.GetAssemblyNameFromScriptPath(p) ?? "";
            if (!assembly.StartsWith("Assembly-CSharp") || assembly.Contains("Editor")) continue;      // packages look after themselves
            string code = File.ReadAllText(p);
            if (code.Contains("using UnityEditor") && !code.Contains("#if UNITY_EDITOR")) wrong.Add(p);
        }
        if (wrong.Count > 0)
        {
            Add(Level.Problem, "These tools must be in an Editor folder:\n" + string.Join("\n", wrong.ToArray()), () =>
            {
                Directory.CreateDirectory(EditorFolder);
                AssetDatabase.Refresh();
                foreach (var p in wrong)
                {
                    string error = AssetDatabase.MoveAsset(p, EditorFolder + "/" + Path.GetFileName(p));
                    if (!string.IsNullOrEmpty(error)) Debug.LogError("Could not move " + p + ": " + error);
                }
            });
            return;                                  // the test below would only say the same thing again
        }

        try
        {
            var settings = new ScriptCompilationSettings { target = BuildTarget.StandaloneWindows64, group = BuildTargetGroup.Standalone };
            var r = PlayerBuildInterface.CompilePlayerScripts(settings, "Temp/RacerTN_CompileTest");
            if (r.assemblies != null && r.assemblies.Count > 0) Add(Level.Good, "The code compiles for the .exe.");
            else Add(Level.Problem, "The code does not compile for the .exe. Open the Console and send the red lines to Claude.");
        }
        catch (Exception e) { Add(Level.Problem, "The code test failed: " + e.Message); }
    }

    // ---------------------------------------------------------------- shaders

    void CheckShaders()
    {
        var missing = Shaders.Where(n => Shader.Find(n) == null).ToArray();
        if (missing.Length > 0) Add(Level.Warning, "Shaders not found in the project: " + string.Join(", ", missing));

        var included = Included();
        bool all = Shaders.All(n => Shader.Find(n) == null || InBuild(Shader.Find(n), included)) && ParticleMaterialsExist();
        if (ShaderUtilHasErrors()) Add(Level.Problem, "One of your shaders has an error. Look at the red lines of the Console.");
        if (all) Add(Level.Good, "Shaders used by the scripts are included.");
        else Add(Level.Problem, "Some shaders used by the scripts are not in the build (pink or invisible things).", FixShaders);
    }

    static bool ShaderUtilHasErrors()
    {
        foreach (var guid in AssetDatabase.FindAssets("t:Shader", new[] { "Assets" }))
        {
            var sh = AssetDatabase.LoadAssetAtPath<Shader>(AssetDatabase.GUIDToAssetPath(guid));
            if (sh != null && sh.name.StartsWith("RacerTN/") && ShaderUtil.ShaderHasError(sh)) return true;
        }
        return false;
    }

    // In the list, or in a Resources folder (Unity always takes those)
    static bool InBuild(Shader s, HashSet<Object> included) { return included.Contains(s) || AssetDatabase.GetAssetPath(s).Contains("/Resources/"); }

    static HashSet<Object> Included()
    {
        var set = new HashSet<Object>();
        var list = new SerializedObject(GraphicsSettings.GetGraphicsSettings()).FindProperty("m_AlwaysIncludedShaders");
        for (int i = 0; i < list.arraySize; i++) set.Add(list.GetArrayElementAtIndex(i).objectReferenceValue);
        return set;
    }

    static bool ParticleMaterialsExist()
    {
        return AssetDatabase.LoadAssetAtPath<Material>(MaterialFolder + "/Dust.mat") != null && AssetDatabase.LoadAssetAtPath<Material>(MaterialFolder + "/Leaves.mat") != null;
    }

    static void FixShaders()
    {
        var so = new SerializedObject(GraphicsSettings.GetGraphicsSettings());
        var list = so.FindProperty("m_AlwaysIncludedShaders");
        var have = Included();
        foreach (var n in Shaders)
        {
            var sh = Shader.Find(n);
            if (sh == null || InBuild(sh, have)) continue;
            list.arraySize++;
            list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = sh;
        }
        so.ApplyModifiedPropertiesWithoutUndo();

        // The dust and the leaves make their materials in code. Two sleeping copies keep the right shader versions in the build.
        Directory.CreateDirectory(MaterialFolder);
        AssetDatabase.Refresh();
        if (AssetDatabase.LoadAssetAtPath<Material>(MaterialFolder + "/Dust.mat") == null)
        {
            var sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (sh != null)
            {
                var m = new Material(sh);
                m.SetFloat("_Surface", 1f); m.SetFloat("_Blend", 2f);
                m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); m.SetFloat("_DstBlend", (float)BlendMode.One); m.SetFloat("_ZWrite", 0f);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.renderQueue = (int)RenderQueue.Transparent;
                AssetDatabase.CreateAsset(m, MaterialFolder + "/Dust.mat");
            }
        }
        if (AssetDatabase.LoadAssetAtPath<Material>(MaterialFolder + "/Leaves.mat") == null)
        {
            var sh = Shader.Find("Universal Render Pipeline/Particles/Simple Lit");
            if (sh != null)
            {
                var m = new Material(sh);
                m.SetFloat("_Surface", 0f); m.SetFloat("_AlphaClip", 1f); m.SetFloat("_Cutoff", 0.5f); m.SetFloat("_Cull", 0f);
                m.EnableKeyword("_ALPHATEST_ON");
                m.renderQueue = (int)RenderQueue.AlphaTest;
                AssetDatabase.CreateAsset(m, MaterialFolder + "/Leaves.mat");
            }
        }
        AssetDatabase.SaveAssets();
    }

    // ---------------------------------------------------------------- the map

    void CheckMap()
    {
        var scene = SceneManager.GetSceneByName(Map);
        if (!scene.isLoaded) { Add(Level.Warning, "Open the scene " + Map + " and check again, so I can look inside it."); return; }

        var holes = new List<string>();
        var pink = new List<string>();
        foreach (var root in scene.GetRootGameObjects())
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject) > 0) holes.Add(t.name);
                var r = t.GetComponent<Renderer>();
                if (r == null || !r.enabled || r is ParticleSystemRenderer || r is LineRenderer || r is TrailRenderer) continue;
                foreach (var m in r.sharedMaterials)
                    if (m == null || m.shader == null || m.shader.name == "Hidden/InternalErrorShader" || m.shader.name == "Standard") { pink.Add(t.name); break; }
            }
        if (holes.Count > 0) Add(Level.Warning, "Objects with a missing script (not dangerous, click them and remove the empty component): " + Some(holes));
        if (pink.Count > 0) Add(Level.Warning, "Objects with no material or a pink one: " + Some(pink));
        if (holes.Count == 0 && pink.Count == 0) Add(Level.Good, "Map: no missing scripts, no pink materials.");

        // Missions
        bool good = true;
        foreach (var p in Object.FindObjectsByType<MissionPickup>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (!p.autoStart && p.GetComponent<MissionBeam>() == null)
            {
                good = false;
                Add(Level.Warning, p.name + " has no light beam, the player will not find it. Add a Mission Beam to it.");
            }
            foreach (var s in p.GetComponentsInChildren<MissionStop>(true))
                if (s.music == MissionStop.MusicChoice.MissionTrack && s.musicClip == null)
                {
                    good = false;
                    Add(Level.Warning, p.name + " > " + s.name + ": Music is on Mission Track but there is no clip.");
                }
        }
        if (good) Add(Level.Good, "Missions: every one has a light beam and its music.");
    }

    // ---------------------------------------------------------------- the missions, leg by leg

    static readonly string JsonPath = "Assets/Game/RawData/SidiBouSaid/osm_world.json";

    static bool Arabic(string s) { return !string.IsNullOrEmpty(s) && s.Any(c => c >= 0x0600 && c <= 0x06FF); }

    static bool GroundAt(Vector2 p, out float y)
    {
        y = 0f;
        foreach (var t in Terrain.activeTerrains)
        {
            Vector3 o = t.transform.position, s = t.terrainData.size;
            if (p.x < o.x || p.x > o.x + s.x || p.y < o.z || p.y > o.z + s.z) continue;
            y = t.SampleHeight(new Vector3(p.x, 0f, p.y)) + o.y;
            return true;
        }
        return false;
    }

    // The same rule as the GPS in the game: a road needs ground, and must not be deep under the sea
    static bool RoadGround(Vector2 p)
    {
        const float m = 12f;
        float y, other;
        return GroundAt(p, out y) && y > -1f && GroundAt(p + new Vector2(m, 0f), out other) && GroundAt(p - new Vector2(m, 0f), out other)
            && GroundAt(p + new Vector2(0f, m), out other) && GroundAt(p - new Vector2(0f, m), out other);
    }

    void CheckMissions()
    {
        if (!SceneManager.GetSceneByName(Map).isLoaded) return;
        int before = items.Count(i => i.level != Level.Good);

        MoneyMissions.RoadNet net = null;
        var json = AssetDatabase.LoadAssetAtPath<TextAsset>(JsonPath);
        if (json != null)
        {
            var data = JsonUtility.FromJson<OsmWorldData>(json.text);
            if (data != null && data.roads != null) net = new MoneyMissions.RoadNet(data, RoadGround);
        }

        var pickups = Object.FindObjectsByType<MissionPickup>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (var g in pickups.GroupBy(p => p.name).Where(g => g.Count() > 1))
            Add(Level.Problem, "Two missions have the same name: " + g.Key + ". The save file would mix them up.");
        foreach (var g in pickups.Where(p => p.storyOrder > 0).GroupBy(p => p.storyOrder).Where(g => g.Count() > 1))
            Add(Level.Problem, "Two missions have Story Order " + g.Key + ".");
        var orders = pickups.Where(p => p.storyOrder > 0).Select(p => p.storyOrder).Distinct().OrderBy(o => o).ToList();
        for (int i = 0; i < orders.Count; i++)
            if (orders[i] != i + 1) { Add(Level.Problem, "The Story Order jumps: number " + (i + 1) + " is missing."); break; }

        foreach (var p in pickups) CheckMission(p, net);

        foreach (var c in Object.FindObjectsByType<Cutscene>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (c.GetComponentInParent<MissionStop>(true) != null)
                Add(Level.Problem, "Cutscene " + c.name + " is inside a leg. It gets switched off there. Move it to the Cutscenes object.");
            if (c.shots == null || c.shots.Length == 0) Add(Level.Warning, "Cutscene " + c.name + " has no shots.");
            else for (int i = 0; i < c.shots.Length; i++)
                if (c.shots[i] == null || c.shots[i].from == null) Add(Level.Problem, "Cutscene " + c.name + ": shot " + (i + 1) + " has no camera place (From is empty).");
            CheckLines(c.lines, "Cutscene " + c.name);
        }
        if (items.Count(i => i.level != Level.Good) == before) Add(Level.Good, "Missions: places, clocks, voices, music and cutscenes look right.");
    }

    void CheckMission(MissionPickup p, MoneyMissions.RoadNet net)
    {
        var stops = p.GetComponentsInChildren<MissionStop>(true);
        if (stops.Length == 0) { if (p.dropoff == null) Add(Level.Problem, p.name + " has no stops."); return; }

        if (!p.autoStart) CheckPlace(p.transform.position, p.name + " (the start)", net);
        if (Arabic(p.title) || Arabic(p.description)) Add(Level.Warning, p.name + ": the title or description has Arabic letters. Unity writes them backwards.");
        CheckLines(p.briefing, p.name + " briefing");
        CheckLines(p.onSuccess, p.name + " On Success");
        CheckLines(p.onFail, p.name + " On Fail");

        Vector3 from = p.startPoint != null && p.autoStart ? p.startPoint.position : p.transform.position;
        bool fromKnown = true, silent = false;
        for (int i = 0; i < stops.Length; i++)
        {
            var s = stops[i];
            string name = p.name + " > " + s.name;
            CheckLines(s.linesOnStart, name);
            CheckLines(s.onArrive, name + " (On Arrive)");
            if (Arabic(s.screenText) || Arabic(s.hint) || Arabic(s.textMessage) || Arabic(s.label))
                Add(Level.Warning, name + ": Arabic letters in a screen text. Unity writes them backwards.");
            if (p.storyOrder > 1 && s.screenText != null && s.screenText.ToLowerInvariant().Contains("days left"))
                Add(Level.Warning, name + ": Screen Text says \"" + s.screenText + "\". The money missions use days too, so this number can be wrong.");

            // Music
            if (s.musicAfterVoice != null && (s.linesOnStart == null || !s.linesOnStart.Any(l => l != null && l.voice == s.musicAfterVoice)))
                Add(Level.Problem, name + ": Music After Voice waits for " + s.musicAfterVoice.name + ", but this voice is not in the lines of this leg. The music will never start.");
            if (silent && s.music == MissionStop.MusicChoice.Keep && s.completeWhen == MissionStop.CompleteWhen.Arrive)
                Add(Level.Warning, name + ": Music is on Keep, but the leg before stopped it. This drive has no music. (Car Music brings it back.)");
            silent = s.stopMusicOnArrive || (silent && s.music == MissionStop.MusicChoice.Keep);

            // The place and the clock
            bool arrive = s.completeWhen == MissionStop.CompleteWhen.Arrive;
            if (arrive)
            {
                Vector3 to = s.transform.position;
                CheckPlace(to, name, net);
                if (net != null && fromKnown && s.timer > 0f)
                {
                    Vector2 ahead;
                    float metres = net.Distance(new Vector2(from.x, from.z), new Vector2(to.x, to.z), out ahead);
                    float kmh = metres / s.timer * 3.6f;
                    string way = (metres / 1000f).ToString("0.0") + " km in " + s.timer.ToString("0") + " s = " + kmh.ToString("0") + " km/h on average";
                    if (metres < 0f) Add(Level.Problem, name + ": there is no road from the place before to this one.");
                    else if (s.speedLimitKmh > 0f && kmh > s.speedLimitKmh * 0.9f)
                        Add(Level.Problem, name + ": impossible in time. " + way + ", but the car is limited to " + s.speedLimitKmh.ToString("0") + ".");
                    else if (kmh > 110f) Add(Level.Problem, name + ": almost impossible in time. " + way + ".");
                    else if (kmh > 70f) Add(Level.Warning, name + ": a very hard clock. " + way + ".");
                }
                from = to;
                fromKnown = s.cutscene == null || !MovesTheCar(s.cutscene);
            }
            else fromKnown = false;                          // the player drives around during a call: we don't know where he is
            if (s.completeWhen == MissionStop.CompleteWhen.LinesFinished && (s.linesOnStart == null || s.linesOnStart.Length == 0))
                Add(Level.Problem, name + ": it waits for its lines, but it has no lines.");
            if (s.cutscene != null && !s.cutscene.gameObject.activeInHierarchy)
                Add(Level.Problem, name + ": its cutscene " + s.cutscene.name + " is switched off.");
        }
    }

    static bool MovesTheCar(Cutscene c)
    {
        for (int i = 0; i < c.onStart.GetPersistentEventCount(); i++)
            if (c.onStart.GetPersistentTarget(i) is CarPlacer) return true;
        return false;
    }

    void CheckPlace(Vector3 at, string name, MoneyMissions.RoadNet net)
    {
        float ground;
        Vector2 flat = new Vector2(at.x, at.z);
        if (!GroundAt(flat, out ground)) { Add(Level.Problem, name + " is outside the map."); return; }
        if (ground < -1f && at.y < 1f) Add(Level.Problem, name + " is in the sea.");
        else if (Mathf.Abs(at.y - ground) > 12f) Add(Level.Warning, name + " is " + Mathf.Abs(at.y - ground).ToString("0") + " m " + (at.y > ground ? "above" : "under") + " the ground.");
        float gap = net != null ? net.Gap(flat) : 0f;
        if (gap > 40f) Add(Level.Warning, name + " is " + gap.ToString("0") + " m from the nearest road you can reach.");
    }

    // A line with words but no voice, between lines that have one = a forgotten recording
    void CheckLines(MissionLine[] lines, string where)
    {
        if (lines == null || !lines.Any(l => l != null && l.voice != null)) return;
        for (int i = 0; i < lines.Length; i++)
        {
            var l = lines[i];
            if (l == null) continue;
            if (l.voice == null && !string.IsNullOrEmpty(l.text)) Add(Level.Warning, where + ": line " + i + " has no voice: \"" + l.text + "\"");
            if (Arabic(l.text)) Add(Level.Warning, where + ": the subtitle of line " + i + " is in Arabic. Unity writes it backwards.");
        }
    }

    // ---------------------------------------------------------------- the objects the game can't live without

    void CheckSystems()
    {
        if (!SceneManager.GetSceneByName(Map).isLoaded) return;
        int before = items.Count(i => i.level != Level.Good);
        Need<MissionManager>("MissionManager"); Need<MissionHUD>("MissionHUD"); Need<MissionDialogue>("MissionDialogue"); Need<PoliceDirector>("PoliceDirector");
        Need<RouteGuide>("RouteGuide"); Need<TimeOfDay>("TimeOfDay"); Need<SaveBootstrap>("SaveBootstrap"); Need<PauseMenu>("PauseMenu"); Need<WorldMap>("WorldMap");
        Link<PoliceDirector>("policePrefab", "Police Prefab"); Link<RouteGuide>("osmJson", "Osm Json"); Link<WorldMap>("mapTexture", "Map Texture");

        int ears = Object.FindObjectsByType<AudioListener>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).Count(a => a.enabled);
        if (ears != 1) Add(ears == 0 ? Level.Problem : Level.Warning, ears == 0 ? "There is no Audio Listener: the game has no sound." : "There are " + ears + " Audio Listeners. Only the Main Camera needs one.");

        int cars = Object.FindObjectsByType<CarInput>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).Length;
        if (cars != 1) Add(Level.Problem, cars == 0 ? "No player car is switched on." : cars + " player cars are switched on. Only one must be.");

        foreach (var cop in Object.FindObjectsByType<PoliceAI>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).Where(c => c.enabled))
            Add(Level.Warning, "A chasing police car stands in the scene: " + cop.name + ". The game makes its own, so this one is probably left over.");
        if (items.Count(i => i.level != Level.Good) == before) Add(Level.Good, "Important objects: all there, and connected.");

        // The name of the game, in the menu and in Mission 1
        string menu = ScenePath(Menu);
        if (menu == null) return;
        var m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(menu), @"^  title: (.+)$", System.Text.RegularExpressions.RegexOptions.Multiline);
        var first = Object.FindObjectsByType<MissionPickup>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).FirstOrDefault(p => p.storyOrder == 1);
        if (!m.Success || first == null) return;
        string title = m.Groups[1].Value.Trim().Trim('"', '\'');
        var shown = first.GetComponentsInChildren<MissionStop>(true).FirstOrDefault(s => !string.IsNullOrEmpty(s.screenText));
        if (shown != null && !string.Equals(shown.screenText.Trim(), title, StringComparison.OrdinalIgnoreCase))
            Add(Level.Warning, "Two names for the game: the menu says \"" + title + "\", Mission 1 says \"" + shown.screenText + "\".");
    }

    void Need<T>(string name) where T : MonoBehaviour
    {
        int n = Object.FindObjectsByType<T>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).Count(c => c.enabled);
        if (n == 0) Add(Level.Problem, name + " is missing in the map, or switched off.");
        else if (n > 1) Add(Level.Warning, "There are " + n + " " + name + " in the map. There must be only one.");
    }

    void Link<T>(string field, string label) where T : MonoBehaviour
    {
        foreach (var c in Object.FindObjectsByType<T>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            var f = new SerializedObject(c).FindProperty(field);
            if (f != null && f.propertyType == SerializedPropertyType.ObjectReference && f.objectReferenceValue == null)
                Add(Level.Problem, typeof(T).Name + " on " + c.name + ": the box \"" + label + "\" is empty.");
        }
    }

    // ---------------------------------------------------------------- the computer

    void CheckComputer()
    {
        if (SystemInfo.batteryStatus == BatteryStatus.Discharging) Add(Level.Warning, "Plug in the charger before you build (battery " + Mathf.RoundToInt(SystemInfo.batteryLevel * 100f) + "%).");
        try
        {
            long free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath("."))).AvailableFreeSpace / 1073741824;
            if (free < 5) Add(Level.Warning, "Only " + free + " GB free on the disk. A build needs a few.");
        }
        catch (Exception) { }
        try
        {
            var git = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("git", "status --porcelain")
                { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true, WorkingDirectory = Path.GetFullPath(".") });
            string text = git.StandardOutput.ReadToEnd();
            git.WaitForExit(5000);
            int n = text.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Length;
            if (n > 0) Add(Level.Warning, n + " changed file(s) are not committed. Commit before you build.");
            else if (git.ExitCode == 0) Add(Level.Good, "Git: everything is committed.");
        }
        catch (Exception) { }                                 // git is not on this computer's path: no check
    }

    // ---------------------------------------------------------------- 4. what went wrong in the .exe

    void ReadLog()
    {
        items.Clear();
        string path = Path.Combine(Application.persistentDataPath, "Player.log");
        if (!File.Exists(path)) { result = "No log yet. Play the .exe first, then close it."; return; }
        string[] lines;
        using (var r = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)))
            lines = r.ReadToEnd().Replace("\r", "").Split('\n');

        var found = new Dictionary<string, int>();
        for (int i = 0; i < lines.Length; i++)
        {
            string l = lines[i];
            bool bad = l.Contains("Exception:") || l.Contains("ERROR: Shader") || l.Contains("shader is not supported") || l.StartsWith("RouteGuide: ") && l.Contains("nearest road")
                    || l.Contains("is missing!") || l.StartsWith("Crash!!!");
            if (!bad) continue;
            string where = "";
            for (int j = i + 1; j < Mathf.Min(lines.Length, i + 12); j++)
                if (lines[j].Contains("(at ") || lines[j].TrimStart().StartsWith("at ")) { where = "\n" + lines[j].Trim(); break; }
            string key = l.Trim() + where;
            int n;
            found.TryGetValue(key, out n);
            found[key] = n + 1;
        }
        foreach (var f in found.OrderByDescending(x => x.Value).Take(25)) Add(Level.Problem, f.Key + (f.Value > 1 ? "\n(" + f.Value + " times)" : ""));
        result = "Your last test (" + File.GetLastWriteTime(path).ToString("dd/MM HH:mm") + "): " +
                 (found.Count == 0 ? "no errors in the log." : found.Count + " different error(s). Send a screenshot to Claude.");
    }

    static string Some(List<string> names)
    {
        var d = names.Distinct().ToList();
        return string.Join(", ", d.Take(8).ToArray()) + (d.Count > 8 ? "... and " + (d.Count - 8) + " more" : "");
    }

    // Telemetry on car prefabs (the ones in the scene are switched off by TestToolsOff below)
    void CheckCars()
    {
        var on = new List<string>();
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var car = go != null ? go.GetComponentInChildren<CarController>(true) : null;
            if (car == null) continue;
            var f = new SerializedObject(car).FindProperty("showTelemetry");
            if (f != null && f.boolValue) on.Add(path);
        }
        if (on.Count == 0) { Add(Level.Good, "Cars: telemetry is off."); return; }
        Add(Level.Warning, "Telemetry is on in these cars: " + Some(on.Select(x => Path.GetFileNameWithoutExtension(x)).ToList()), () =>
        {
            foreach (var path in on)
            {
                var car = AssetDatabase.LoadAssetAtPath<GameObject>(path).GetComponentInChildren<CarController>(true);
                var so = new SerializedObject(car);
                so.FindProperty("showTelemetry").boolValue = false;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(car);
            }
            AssetDatabase.SaveAssets();
        });
    }

    // The garage: its room, the car of a new game, and the map picture
    void CheckGarage()
    {
        int before = items.Count(i => i.level != Level.Good);
        var missing = new List<string>();
        foreach (string n in new[] { "Room_Walls", "Room_Props", "Room_Floor", "Room_Lamps" }) if (Resources.Load<GameObject>("Garage/" + n) == null) missing.Add(n);
        foreach (string n in new[] { "Walls", "Props", "Floor", "Shadow" }) if (Resources.Load<Texture2D>("Garage/" + n) == null) missing.Add(n + ".png");
        if (Resources.Load<TextAsset>("Garage/Reflection") == null) missing.Add("Reflection.bytes");
        if (missing.Count > 0) Add(Level.Problem, "Files of the garage are missing in Assets/Game/Resources/Garage: " + string.Join(", ", missing.ToArray()));

        if (SceneManager.GetSceneByName(Map).isLoaded)
        {
            Need<CarManager>("CarManager");
            var first = Object.FindObjectsByType<CarInput>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).FirstOrDefault();
            if (first != null)
            {
                var body = first.GetComponentsInChildren<Transform>(true).FirstOrDefault(x => x.name == "Car Model");
                var mesh = body != null ? body.GetComponentInChildren<MeshFilter>(true) : null;
                string model = mesh != null ? Path.GetFileName(AssetDatabase.GetAssetPath(mesh.sharedMesh)) : "";
                if (model != "" && !model.StartsWith("Kouki"))
                    Add(Level.Problem, "A new game would start with \"" + first.name + "\", for free. Tick Kouki's car in the Hierarchy and untick this one.");
            }

            foreach (var p in Object.FindObjectsByType<MissionPickup>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (p.autoStart != (p.storyOrder == 1))
                    Add(p.storyOrder == 1 ? Level.Problem : Level.Warning, p.name + ": Auto Start is " + (p.autoStart ? "on" : "off") + ". Normally only Mission 1 starts by itself.");
        }
        if (items.Count(i => i.level != Level.Good) == before) Add(Level.Good, "Garage: all the files are there, and a new game starts with Kouki's car and Mission 1.");
    }

    void CheckRest()
    {
        var view = Resources.Load<ViewSettings>("ViewSettings");
        if (view != null && (view.showFps || view.saveFpsLog))
            Add(Level.Good, testBuild ? "Test build: the fps number and the fps log stay on." : "The fps number and the fps log are switched off by themselves in this build.");
        Add(Level.Good, "In the .exe these are switched off by themselves: free camera, F1-F7, telemetry, the old clock, time keys, Test Start Leg, Unlock All.");
        if (LicenceFiles().Count == 0) Add(Level.Warning, "No LICENSE file was found. The Rocketbox characters need theirs (LICENSE.txt in the StoryCharacters folder).");
        else Add(Level.Good, "Licences: " + LicenceFiles().Count + " file(s) will be copied next to the game.");
        Add(Level.Good, "Name of the game: " + PlayerSettings.productName + "   version " + PlayerSettings.bundleVersion + "   (Project Settings > Player)");
    }

    static List<string> LicenceFiles()
    {
        return Directory.GetFiles("Assets", "*", SearchOption.AllDirectories)
            .Where(f => { string n = Path.GetFileName(f).ToLowerInvariant(); return (n.StartsWith("license") || n.StartsWith("licence")) && (n.EndsWith(".txt") || n.EndsWith(".md")); }).ToList();
    }

    // ---------------------------------------------------------------- 2. fix

    void FixAll()
    {
        foreach (var i in items.Where(x => x.fix != null && x.level != Level.Good).ToList())
        {
            try { i.fix(); }
            catch (Exception e) { Debug.LogException(e); }
        }
        AssetDatabase.Refresh();
        items.Clear();
        result = "Done. Press \"Check everything\" again (wait first if Unity is compiling).";
    }

    // ---------------------------------------------------------------- 3. build

    static void FpsTools(ViewSettings v, bool number, bool log)
    {
        v.showFps = number;
        v.saveFpsLog = log;
        EditorUtility.SetDirty(v);
        AssetDatabase.SaveAssets();
    }

    static string Root { get { return Path.GetFullPath("Builds"); } }

    void Build()
    {
        if (items.Any(i => i.level == Level.Problem) &&
            !EditorUtility.DisplayDialog("Build Game", "There are still problems in the list. The build will probably fail or look wrong.", "Build anyway", "Cancel")) return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        string menu = ScenePath(Menu), map = ScenePath(Map);
        if (menu == null || map == null) { result = "A scene is missing."; return; }

        string folder = Path.Combine(Root, testBuild ? "RacerTN_Test" : "RacerTN");
        Directory.CreateDirectory(folder);
        PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow;
        PlayerSettings.defaultIsNativeResolution = true;

        // The game for your friends has no fps number and no fps log. Your own settings come back after the build.
        var view = testBuild ? null : Resources.Load<ViewSettings>("ViewSettings");
        bool number = view != null && view.showFps, log = view != null && view.saveFpsLog;
        if (view != null) FpsTools(view, false, false);

        BuildReport report;
        try { report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { menu, map },
            locationPathName = Path.Combine(folder, "RacerTN.exe"),
            target = BuildTarget.StandaloneWindows64,
            targetGroup = BuildTargetGroup.Standalone,
            options = testBuild ? BuildOptions.Development | BuildOptions.CompressWithLz4 : BuildOptions.CompressWithLz4HC
        }); }
        finally
        {
            view = view != null || testBuild ? view : Resources.Load<ViewSettings>("ViewSettings");       // a build can throw loaded files out of memory
            if (view != null) FpsTools(view, number, log);
        }

        if (report.summary.result != BuildResult.Succeeded)
        {
            var errors = report.steps.SelectMany(s => s.messages).Where(m => m.type == LogType.Error || m.type == LogType.Exception).Select(m => m.content).Distinct().Take(6).ToArray();
            result = "The build did not work.\n" + string.Join("\n", errors) + "\nSend this to Claude, with the red lines of the Console.";
            return;
        }

        var licences = LicenceFiles();
        if (licences.Count > 0)
        {
            string to = Path.Combine(folder, "Licenses");
            Directory.CreateDirectory(to);
            foreach (var f in licences)
                File.Copy(f, Path.Combine(to, Path.GetFileName(Path.GetDirectoryName(f)) + "_" + Path.GetFileNameWithoutExtension(f) + ".txt"), true);
        }
        long bytes = Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Where(f => !f.Contains("DoNotShip") && !f.Contains("DontShip")).Sum(f => new FileInfo(f).Length);
        result = "The game is ready!  " + (bytes / 1048576) + " MB, made in " + report.summary.totalTime.TotalMinutes.ToString("0") + " min.\n" + folder +
                 "\nDouble-click RacerTN.exe. To send it, ZIP the whole folder" + (testBuild ? " (but untick \"Test build\" and build again first)." : ".") +
                 "\nIf there is a folder with \"DoNotShip\" or \"DontShip\" in its name, do not put it in the ZIP.";
        EditorUtility.RevealInFinder(Path.Combine(folder, "RacerTN.exe"));
    }
}

/// <summary>Only while the .exe is made: switches the test tools off in the copy of the scene that goes in the game.</summary>
[BuildCallbackVersion(1)]
class TestToolsOff : IProcessSceneWithReport
{
    public int callbackOrder { get { return 0; } }

    public void OnProcessScene(Scene scene, BuildReport report)
    {
        if (report == null) return;                  // normal Play in the editor: change nothing
        foreach (var root in scene.GetRootGameObjects())
            foreach (var c in root.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (c == null) continue;
                switch (c.GetType().Name)
                {
                    case "FreeCamera": case "PerfToggles": c.enabled = false; break;
                    case "CarController": Set(c, "showTelemetry", 0); break;
                    case "TimeOfDay": Set(c, "showClock", 0); Set(c, "debugKeys", 0); break;
                    case "MissionManager": Set(c, "testStartLeg", 0); Set(c, "unlockAllStoryMissions", 0); Set(c, "allowAutoStart", 1); break;
                }
            }
    }

    static void Set(Object target, string field, int value)
    {
        var so = new SerializedObject(target);
        var p = so.FindProperty(field);
        if (p == null) return;
        if (p.propertyType == SerializedPropertyType.Boolean) p.boolValue = value != 0;
        else p.intValue = value;
        so.ApplyModifiedPropertiesWithoutUndo();
    }
}
