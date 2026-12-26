using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>
/// ONE place for how far everything is drawn: trees, grass, shadows, ground, the whole world, and sharpness.
///
/// Open it with the menu  RacerTN -> View Distances.  Move a slider: it changes right away, also while playing,
/// and the values STAY when you stop Play (they live in a file, not in the scene).
/// The first time, it copies the values the game already uses, so nothing changes until you move something.
///
/// In the game, the player picks Low / Medium / High / Super High / Custom in the Graphics page (GraphicsMenu.cs).
/// That choice is remembered on the player's PC. Your numbers here are where "Custom" starts.
/// In the editor both work together: the last one you touched wins, this window or the game menu.
///
/// The file is Assets/Game/Resources/ViewSettings.asset. The .exe reads it by itself, nothing to add to the scene.
/// </summary>
public class ViewSettings : ScriptableObject
{
    public enum Preset { MyOwn, Low, Medium, High, SuperHigh }     // MyOwn is called "Custom" in the game

    [Header("Quick choice (your sliders are kept safe in My Own)")]
    [Tooltip("My Own = your numbers. The others are fixed: try them, then pick My Own and your numbers come back.")]
    public Preset preset = Preset.MyOwn;

    [Header("Trees")]
    [Tooltip("Up to here a pine is the full 3D tree, after that it is a picture. Lower = faster. " +
             "Small trees and bushes change sooner than this, very wide ones later.")]
    [Range(10f, 300f)] public float trees3D = 42f;
    [Tooltip("Farther than this there are no trees at all. The pictures are very light, so this can be high.")]
    [Range(80f, 2000f)] public float treesVisible = 250f;

    [Header("Grass (usually the most expensive after trees)")]
    [Tooltip("How far you see grass.")]
    [Range(0f, 250f)] public float grassDistance = 80f;
    [Tooltip("1 = all of it, 0.5 = half of the tufts, 0 = no grass.")]
    [Range(0f, 1f)] public float grassAmount = 1f;

    [Header("Shadows")]
    [Tooltip("How far shadows are drawn. Closer also makes them sharper.")]
    [Range(10f, 300f)] public float shadowDistance = 80f;
    [Tooltip("Steps of shadow quality from near to far. More = nicer far shadows, slower.")]
    [Range(2, 4)] public int shadowSteps = 3;
    [Tooltip("Size of the shadow picture: 1 = 1024, 2 = 2048, 3 = 4096. Bigger = sharper shadow edges.")]
    [Range(1, 3)] public int shadowDetail = 2;

    [Header("Ground and world")]
    [Tooltip("How far the ground has its detailed textures. After that it is a simple picture of itself.")]
    [Range(50f, 2000f)] public float groundTextures = 250f;
    [Tooltip("How simple the shape of far hills may get. Lower = more exact and slower. 8 is fine.")]
    [Range(1f, 30f)] public float groundSimplify = 8f;
    [Tooltip("The camera sees nothing after this. Too low and the sea ends before the horizon.")]
    [Range(1000f, 12000f)] public float worldDistance = 5000f;

    [Header("Sharpness")]
    [Tooltip("1 = every pixel of the screen. 0.85 draws fewer pixels and enlarges the picture: a bit softer, clearly faster. " +
             "Above 1 draws more pixels than the screen has: smoother leaves and edges, only for strong graphics cards.")]
    [Range(0.5f, 2f)] public float sharpness = 1f;

    [Header("FPS test (untick both before you give the game to people)")]
    [Tooltip("Big fps number at the top left. F8 hides / shows it.")]
    public bool showFps = true;
    [Tooltip("Size of the number.")]
    [Range(20, 140)] public int fpsSize = 64;
    [Tooltip("Writes where you were, the fps and what was drawn, every second. Folder FPS_Log, next to the game (or in the project folder).")]
    public bool saveFpsLog = true;

    [SerializeField, HideInInspector] Preset lastPreset = Preset.MyOwn;
    [SerializeField, HideInInspector] float[] mine;      // your own numbers, kept while you try the others

    // SetUpTrees changes a tree into a picture when it is smaller than 0.24 of the screen: 42 m for a normal pine (view angle 60).
    const float PineMeters = 42f;

    static ViewSettings file;         // the file in the project
    static ViewSettings playing;      // the copy the running game uses, so the menu never changes the file

    static ViewSettings File
    {
        get
        {
            if (file == null) file = Resources.Load<ViewSettings>("ViewSettings");
            return file;
        }
    }

    public static ViewSettings Current { get { return playing != null ? playing : File; } }

    // ------------------------------------------------------------------ the player's choice (remembered on this PC)

    const string LevelKey = "racertn_gfx_level", CustomKey = "racertn_gfx_custom", FpsKey = "racertn_gfx_fps";
    const Preset FirstTime = Preset.Medium;      // what a new player gets
    const int Count = 11;

    /// <summary>All the numbers in one row. Used to copy, save and compare them.</summary>
    public float[] Numbers
    {
        get
        {
            return new[] { trees3D, treesVisible, grassDistance, grassAmount, shadowDistance, shadowSteps, groundTextures, groundSimplify,
                           sharpness, shadowDetail, worldDistance };
        }
        set
        {
            if (value == null || value.Length < 8) return;
            trees3D = value[0]; treesVisible = value[1]; grassDistance = value[2]; grassAmount = value[3];
            shadowDistance = value[4]; shadowSteps = Mathf.Clamp(Mathf.RoundToInt(value[5]), 2, 4);
            groundTextures = value[6]; groundSimplify = value[7];
            if (value.Length < Count) return;    // saved before these three existed
            sharpness = value[8]; shadowDetail = Mathf.Clamp(Mathf.RoundToInt(value[9]), 1, 3); worldDistance = value[10];
        }
    }

    // Your own numbers, also while another preset is picked
    float[] OwnNumbers { get { return preset == Preset.MyOwn || mine == null || mine.Length < Count ? Numbers : mine; } }

    /// <summary>For the menu: pick a level. Custom brings back the player's own numbers.</summary>
    public static void Choose(Preset p)
    {
        var v = Current;
        if (v == null) return;
        v.preset = v.lastPreset = p;
        if (p == Preset.MyOwn) v.Numbers = LoadCustom(); else v.Fill();
        PlayerPrefs.SetInt(LevelKey, (int)p);
        v.Apply();
    }

    /// <summary>For the menu: a Custom slider moved.</summary>
    public static void SaveCustom(float[] n)
    {
        var parts = new string[n.Length];
        for (int i = 0; i < n.Length; i++) parts[i] = n[i].ToString("R", CultureInfo.InvariantCulture);
        PlayerPrefs.SetString(CustomKey, string.Join(";", parts));
    }

    static float[] LoadCustom()
    {
        var parts = PlayerPrefs.GetString(CustomKey, "").Split(';');
        var n = new float[Count];
        bool good = parts.Length == Count;
        for (int i = 0; good && i < Count; i++) good = float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out n[i]);
        return good ? n : File.OwnNumbers;       // never changed yet: start from the numbers of the project
    }

    /// <summary>For the menu: the fps number on or off.</summary>
    public static void ShowFps(bool on)
    {
        if (Current != null) Current.showFps = on;
        PlayerPrefs.SetInt(FpsKey, on ? 1 : 0);
    }

    // ------------------------------------------------------------------ apply

    /// <summary>Gives every value to the part of Unity that needs it. Only writes what is different.</summary>
    public void Apply()
    {
        float bias = trees3D / PineMeters;
        if (!Same(QualitySettings.lodBias, bias)) QualitySettings.lodBias = bias;

        foreach (var t in Terrains())
        {
            if (!Same(t.treeDistance, treesVisible)) t.treeDistance = treesVisible;
            if (!Same(t.detailObjectDistance, grassDistance)) t.detailObjectDistance = grassDistance;
            if (!Same(t.detailObjectDensity, grassAmount)) t.detailObjectDensity = grassAmount;
            if (!Same(t.basemapDistance, groundTextures)) t.basemapDistance = groundTextures;
            if (!Same(t.heightmapPixelError, groundSimplify)) t.heightmapPixelError = groundSimplify;
        }

        var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (urp != null)
        {
            if (!Same(urp.shadowDistance, shadowDistance)) urp.shadowDistance = shadowDistance;
            if (urp.shadowCascadeCount != shadowSteps) urp.shadowCascadeCount = shadowSteps;
            int size = 512 << shadowDetail;                                         // 1024, 2048, 4096
            if (urp.mainLightShadowmapResolution != size) urp.mainLightShadowmapResolution = size;
            if (!Same(urp.renderScale, sharpness)) urp.renderScale = sharpness;
            // Below full sharpness AMD's FSR enlarges the picture. It keeps edges much crisper than plain stretching.
            var filter = sharpness < 0.96f ? UpscalingFilterSelection.FSR : UpscalingFilterSelection.Auto;
#pragma warning disable 618
            if (urp.upscalingFilter != filter) urp.upscalingFilter = filter;
#pragma warning restore 618
            // Unity's own value (0.92) sharpens so much that thin wheat gets white edges
            if (!urp.fsrOverrideSharpness) urp.fsrOverrideSharpness = true;
            if (!Same(urp.fsrSharpness, 0.45f)) urp.fsrSharpness = 0.45f;
        }

        var cam = Camera.main;
        if (cam != null && !Same(cam.farClipPlane, worldDistance)) cam.farClipPlane = worldDistance;
    }

    /// <summary>Copies what the game uses right now into the sliders.</summary>
    public void ReadFromGame()
    {
        preset = lastPreset = Preset.MyOwn;
        trees3D = Mathf.Clamp(QualitySettings.lodBias * PineMeters, 10f, 300f);
        foreach (var t in Terrains())
        {
            treesVisible = Mathf.Clamp(t.treeDistance, 80f, 2000f);
            grassDistance = Mathf.Clamp(t.detailObjectDistance, 0f, 250f);
            grassAmount = Mathf.Clamp01(t.detailObjectDensity);
            groundTextures = Mathf.Clamp(t.basemapDistance, 50f, 2000f);
            groundSimplify = Mathf.Clamp(t.heightmapPixelError, 1f, 30f);
            break;
        }
        var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (urp != null)
        {
            shadowDistance = Mathf.Clamp(urp.shadowDistance, 10f, 300f);
            shadowSteps = Mathf.Clamp(urp.shadowCascadeCount, 2, 4);
            shadowDetail = urp.mainLightShadowmapResolution >= 4096 ? 3 : urp.mainLightShadowmapResolution >= 2048 ? 2 : 1;
            sharpness = Mathf.Clamp(urp.renderScale, 0.5f, 2f);
        }
        var cam = Camera.main;
        if (cam != null) worldDistance = Mathf.Clamp(cam.farClipPlane, 1000f, 12000f);
    }

    // The preset field of the file changed in the Inspector
    void Use(Preset p)
    {
        if (lastPreset == Preset.MyOwn && p != Preset.MyOwn) mine = Numbers;      // leaving My Own: remember your numbers first
        preset = lastPreset = p;
        if (p != Preset.MyOwn) Fill();
        else if (mine != null) { Numbers = mine; mine = null; }                   // they are back in the sliders
    }

    // Puts the numbers of the chosen level in the sliders.
    // Medium is made for a laptop without a gaming card. Super High is for a real gaming PC: everything as far as it goes.
    void Fill()
    {
        switch (preset)
        {
            //                                    3D trees, trees, grass m, grass, shadow m, steps, ground, simplify, sharp, shadow size, world
            case Preset.Low:       Numbers = new[] {  28f,  300f,   45f,   0.6f,    50f,   2f,    180f,   12f,    0.70f,  1f,   5000f }; break;
            case Preset.Medium:    Numbers = new[] {  45f,  450f,   70f,   0.8f,    80f,   3f,    300f,    8f,    0.85f,  2f,   5000f }; break;
            case Preset.High:      Numbers = new[] {  90f,  750f,  120f,   1f,     130f,   4f,    500f,    6f,    1f,     2f,   7000f }; break;
            case Preset.SuperHigh: Numbers = new[] { 220f, 2000f,  250f,   1f,     280f,   4f,   1500f,    2f,    1.25f,  3f,  12000f }; break;
        }
    }

    static bool Same(float a, float b) { return Mathf.Abs(a - b) < 0.0005f * Mathf.Max(1f, Mathf.Abs(b)); }

    // All ground pieces, also the ones that are switched off because they are far away.
    static readonly List<Terrain> terrains = new List<Terrain>();
    static List<Terrain> Terrains()
    {
        terrains.RemoveAll(t => t == null);
        if (terrains.Count == 0) terrains.AddRange(FindObjectsByType<Terrain>(FindObjectsInactive.Include, FindObjectsSortMode.None));
        foreach (var t in Terrain.activeTerrains) if (!terrains.Contains(t)) terrains.Add(t);
        return terrains;
    }

    // ------------------------------------------------------------------ in the game (editor Play and .exe)

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetOnPlay() { playing = null; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void StartWithGame()
    {
        if (File == null) return;                    // no settings file made yet: everything stays as it was

        // The old menu had a "Quality" row with a phone version in it. The levels here replace it, so always use the PC one.
        int pc = System.Array.IndexOf(QualitySettings.names, "PC");
        if (pc >= 0 && QualitySettings.GetQualityLevel() != pc) SettingsManager.Quality = pc;

        playing = Instantiate(File);
        playing.name = "View Settings (this game)";
        playing.showFps = PlayerPrefs.GetInt(FpsKey, File.showFps ? 1 : 0) == 1;
        int level = PlayerPrefs.GetInt(LevelKey, (int)FirstTime);
        Choose(level >= 0 && level <= (int)Preset.SuperHigh ? (Preset)level : FirstTime);

        var go = new GameObject("View Settings (Graphics menu)");
        DontDestroyOnLoad(go);
        go.AddComponent<ViewSettingsKeeper>();
    }

#if UNITY_EDITOR
    // ------------------------------------------------------------------ in the editor

    const string Folder = "Assets/Game/Resources";

    [MenuItem("RacerTN/View Distances")]
    static void Open()
    {
        string path = Folder + "/ViewSettings.asset";
        var s = AssetDatabase.LoadAssetAtPath<ViewSettings>(path);
        if (s == null)
        {
            if (FindFirstObjectByType<Terrain>(FindObjectsInactive.Include) == null)
            {
                EditorUtility.DisplayDialog("View Distances", "Open your map scene first (Map_SidiBouSaid), so I can copy the values it uses now.", "OK");
                return;
            }
            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/Game", "Resources");
            s = CreateInstance<ViewSettings>();
            s.ReadFromGame();
            AssetDatabase.CreateAsset(s, path);
            AssetDatabase.SaveAssets();
        }
        if (s.saveFpsLog) PlayerSettings.enableFrameTimingStats = true;
        file = s;
        Selection.activeObject = s;
        EditorGUIUtility.PingObject(s);
    }

    [System.NonSerialized] float[] seen;         // the numbers the Inspector showed last time
    [System.NonSerialized] Preset seenPreset;
    [System.NonSerialized] bool seenFps;

    void Remember() { seen = Numbers; seenPreset = preset; seenFps = showFps; }

    void OnEnable() { Remember(); }

    // Called by Unity every time a slider moves
    void OnValidate()
    {
        if (!AssetDatabase.Contains(this)) return;   // the copy of the running game
        if (preset != lastPreset) Use(preset);
        else if (preset != Preset.MyOwn) Fill();     // a preset is fixed. To change numbers, pick My Own.

        if (seen != null)
        {
            // You touched something here: the game follows, now if it is running, otherwise at the next Play
            bool moved = preset != seenPreset;
            var now = Numbers;
            for (int i = 0; i < Count; i++) moved |= !Same(now[i], seen[i]);
            if (moved)
            {
                if (preset == Preset.MyOwn) SaveCustom(now);
                PlayerPrefs.SetInt(LevelKey, (int)preset);
                if (playing != null) { playing.preset = playing.lastPreset = preset; playing.Numbers = now; }
            }
            if (showFps != seenFps)
            {
                PlayerPrefs.SetInt(FpsKey, showFps ? 1 : 0);
                if (playing != null) playing.showFps = showFps;
            }
            if (playing != null) { playing.fpsSize = fpsSize; playing.saveFpsLog = saveFpsLog; }
        }
        Remember();

        EditorApplication.delayCall -= ApplySoon;
        EditorApplication.delayCall += ApplySoon;    // Unity doesn't like other objects changing during OnValidate
    }

    // After Play, Unity's own settings go back to the numbers of the file
    [InitializeOnLoadMethod]
    static void AfterPlay()
    {
        EditorApplication.playModeStateChanged += state =>
        {
            if (state != PlayModeStateChange.EnteredEditMode) return;
            playing = null;
            if (File != null) File.Apply();
        };
    }

    void ApplySoon()
    {
        if (this != null && saveFpsLog && !PlayerSettings.enableFrameTimingStats) PlayerSettings.enableFrameTimingStats = true;   // lets the .exe tell processor time and graphics card time apart
        if (this != null && playing == null && AssetDatabase.Contains(this)) Apply();
    }
#endif
}

/// <summary>Made by itself when the game starts. Looks twice a second if something else changed a value (or a new camera or map appeared).</summary>
public class ViewSettingsKeeper : MonoBehaviour
{
    float next;

    void Update()
    {
        if (Time.unscaledTime < next) return;
        next = Time.unscaledTime + 0.5f;
        if (ViewSettings.Current != null) ViewSettings.Current.Apply();
    }
}
