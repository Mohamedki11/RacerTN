using UnityEngine;

/// <summary>
/// One place that says how loud each kind of sound may be right now:
///   Car   = engine and tyres          World = wind, sea, town          Music = the car music
/// Missions set the levels per leg (MissionStop "Sound Levels"), and while a voice line plays,
/// everything is lowered a little so the voice is clear (the "duck").
/// Nothing to set up: it creates itself. The sound scripts multiply their volume by these values.
/// </summary>
public class SoundMix : MonoBehaviour
{
    static SoundMix instance;

    const float FadeSeconds = 1f;
    // How loud the other sounds are while a voice line plays (1 = no change)
    public static float DuckLevel = 0.45f;

    float carTarget = 1f, worldTarget = 1f;
    static float car = 1f, world = 1f, duck = 1f;

    /// <summary>The "Music volume" slider of the menu. Its normal place (80%) changes nothing.</summary>
    public static float MusicSetting { get { return SettingsManager.Music / 0.8f; } }

    // (the Engine and Ambience sliders of the menu are included too)
    /// <summary>0..1 multipliers, read by the sound scripts every frame.</summary>
    public static float Car { get { Ensure(); return car * duck * SettingsManager.Engine; } }
    public static float World { get { Ensure(); return world * duck * SettingsManager.Ambience; } }
    public static float Music { get { Ensure(); return MusicDirector.RadioVolume * duck * MusicSetting; } }
    /// <summary>The voice duck alone (for the mission music track).</summary>
    public static float Duck { get { Ensure(); return duck; } }

    static void Ensure()
    {
        if (instance == null) instance = new GameObject("SoundMix").AddComponent<SoundMix>();
    }

    /// <summary>Sets the target levels (they fade there in about a second).</summary>
    public static void SetLevels(float carLevel, float worldLevel)
    {
        Ensure();
        instance.carTarget = Mathf.Clamp01(carLevel);
        instance.worldTarget = Mathf.Clamp01(worldLevel);
    }

    /// <summary>Everything back to full.</summary>
    public static void ResetLevels() { SetLevels(1f, 1f); }

    void Update()
    {
        float step = Time.unscaledDeltaTime / FadeSeconds;
        car = Mathf.MoveTowards(car, carTarget, step);
        world = Mathf.MoveTowards(world, worldTarget, step);
        float duckTarget = MissionDialogue.VoicePlaying ? DuckLevel : 1f;
        duck = Mathf.MoveTowards(duck, duckTarget, Time.unscaledDeltaTime / 0.3f);
    }
}
