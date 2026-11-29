using UnityEngine;

/// <summary>
/// Player settings: master volume, music volume, quality level, fullscreen.
/// Stored with PlayerPrefs (separate from the game save, so "New Game" keeps your settings).
/// Applied automatically at startup in every scene. Nothing to add to the scene.
/// </summary>
public static class SettingsManager
{
    const string MasterKey = "racertn_master";
    const string MusicKey = "racertn_music";
    const string EngineKey = "racertn_engine";
    const string AmbienceKey = "racertn_ambience";
    const string QualityKey = "racertn_quality";
    const string FullscreenKey = "racertn_fullscreen";

    /// <summary>Volume of everything (0..1).</summary>
    public static float Master
    {
        get { return PlayerPrefs.GetFloat(MasterKey, 1f); }
        set
        {
            value = Mathf.Clamp01(value);
            PlayerPrefs.SetFloat(MasterKey, value);
            AudioListener.volume = value;
        }
    }

    /// <summary>Extra volume for the music only (0..1). MusicPlayer multiplies its own volume by this.</summary>
    public static float Music
    {
        get { return PlayerPrefs.GetFloat(MusicKey, 0.8f); }
        set { PlayerPrefs.SetFloat(MusicKey, Mathf.Clamp01(value)); }
    }

    /// <summary>Volume of the car engine sound (0..1). CarEngineSound multiplies by this.</summary>
    public static float Engine
    {
        get { return PlayerPrefs.GetFloat(EngineKey, 1f); }
        set { PlayerPrefs.SetFloat(EngineKey, Mathf.Clamp01(value)); }
    }

    /// <summary>Volume of wind, sea and town sounds (0..1). AmbienceAudio multiplies by this.</summary>
    public static float Ambience
    {
        get { return PlayerPrefs.GetFloat(AmbienceKey, 1f); }
        set { PlayerPrefs.SetFloat(AmbienceKey, Mathf.Clamp01(value)); }
    }

    public static int Quality
    {
        get { return PlayerPrefs.GetInt(QualityKey, QualitySettings.GetQualityLevel()); }
        set
        {
            value = Mathf.Clamp(value, 0, QualitySettings.names.Length - 1);
            PlayerPrefs.SetInt(QualityKey, value);
            QualitySettings.SetQualityLevel(value, true);
        }
    }

    public static bool Fullscreen
    {
        get { return PlayerPrefs.GetInt(FullscreenKey, Screen.fullScreen ? 1 : 0) == 1; }
        set
        {
            PlayerPrefs.SetInt(FullscreenKey, value ? 1 : 0);
            Screen.fullScreen = value;
        }
    }

    public static void Save() { PlayerPrefs.Save(); }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void ApplyAtStartup()
    {
        AudioListener.volume = Master;
        if (PlayerPrefs.HasKey(QualityKey)) QualitySettings.SetQualityLevel(Quality, true);
        if (PlayerPrefs.HasKey(FullscreenKey)) Screen.fullScreen = Fullscreen;
    }
}
