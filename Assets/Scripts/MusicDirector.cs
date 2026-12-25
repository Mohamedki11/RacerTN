using UnityEngine;

/// <summary>
/// Decides what music plays: the normal car music (the "radio"), silence, or a mission's own track.
/// Missions call it (MissionStop "Music" field). Nothing to set up: it creates itself.
/// The car music scripts (AmbienceAudio / MusicPlayer) multiply their volume by RadioVolume.
/// </summary>
public class MusicDirector : MonoBehaviour
{
    static MusicDirector instance;

    const float FadeSeconds = 1.5f;

    AudioSource track;
    float radioTarget = 1f, trackTarget, trackVolume = 0.6f;
    float trackLevel;                   // 0..1, the fade of the track alone (without the voice duck)
    AudioClip nextClip;                 // waits until the old track has faded out
    bool nextLoop;
    float nextVolume;

    /// <summary>0..1, how loud the normal car music may be right now.</summary>
    public static float RadioVolume { get; private set; } = 1f;

    static MusicDirector Get()
    {
        if (instance == null)
        {
            var go = new GameObject("MusicDirector");
            instance = go.AddComponent<MusicDirector>();
            instance.track = go.AddComponent<AudioSource>();
            instance.track.playOnAwake = false;
            instance.track.spatialBlend = 0f;
            instance.track.volume = 0f;
        }
        return instance;
    }

    // Leaving the map (Quit to Menu) in a silent moment: the menu music must not stay silent too
    void OnDestroy()
    {
        if (instance != this) return;
        instance = null;
        RadioVolume = 1f;
    }

    /// <summary>Back to the normal car music.</summary>
    public static void Radio()
    {
        var d = Get();
        d.radioTarget = 1f;
        d.trackTarget = 0f;
        d.nextClip = null;
    }

    /// <summary>No music at all (the world sounds stay).</summary>
    public static void Silence()
    {
        var d = Get();
        d.radioTarget = 0f;
        d.trackTarget = 0f;
        d.nextClip = null;
    }

    /// <summary>The car music fades out and this track fades in.</summary>
    public static void Play(AudioClip clip, bool loop, float volume)
    {
        var d = Get();
        d.radioTarget = 0f;
        d.nextClip = null;
        if (clip == null) { d.trackTarget = 0f; return; }
        if (d.track.isPlaying && d.track.clip != clip && d.trackLevel > 0.01f)
        {
            d.nextClip = clip; d.nextLoop = loop; d.nextVolume = volume;      // the old track fades out first
            d.trackTarget = 0f;
            return;
        }
        d.Begin(clip, loop, volume);
    }

    void Begin(AudioClip clip, bool loop, float volume)
    {
        nextClip = null;
        trackVolume = volume;
        track.loop = loop;
        if (track.clip != clip || !track.isPlaying)
        {
            track.clip = clip;
            track.volume = 0f;
            trackLevel = 0f;
            track.Play();
        }
        trackTarget = 1f;
    }

    void Update()
    {
        float step = Time.unscaledDeltaTime / FadeSeconds;
        RadioVolume = Mathf.MoveTowards(RadioVolume, radioTarget, step);
        trackLevel = Mathf.MoveTowards(trackLevel, trackTarget, step);
        track.volume = trackLevel * trackVolume * SoundMix.Duck * SoundMix.MusicSetting;              // a voice only makes it quieter, it does not stop the fade
        if (trackLevel <= 0f && nextClip != null) Begin(nextClip, nextLoop, nextVolume);
        else if (trackTarget <= 0f && trackLevel <= 0f && track.isPlaying) track.Stop();
    }
}
