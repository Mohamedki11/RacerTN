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

    /// <summary>Back to the normal car music.</summary>
    public static void Radio()
    {
        var d = Get();
        d.radioTarget = 1f;
        d.trackTarget = 0f;
    }

    /// <summary>No music at all (the world sounds stay).</summary>
    public static void Silence()
    {
        var d = Get();
        d.radioTarget = 0f;
        d.trackTarget = 0f;
    }

    /// <summary>The car music fades out and this track fades in.</summary>
    public static void Play(AudioClip clip, bool loop, float volume)
    {
        var d = Get();
        d.radioTarget = 0f;
        if (clip == null) { d.trackTarget = 0f; return; }
        d.trackVolume = volume;
        if (d.track.clip != clip || !d.track.isPlaying)
        {
            d.track.clip = clip;
            d.track.loop = loop;
            d.track.volume = 0f;
            d.track.Play();
        }
        d.trackTarget = 1f;
    }

    void Update()
    {
        float step = Time.unscaledDeltaTime / FadeSeconds;
        RadioVolume = Mathf.MoveTowards(RadioVolume, radioTarget, step);
        float v = Mathf.MoveTowards(track.volume / Mathf.Max(0.01f, trackVolume), trackTarget, step);
        track.volume = v * trackVolume * SoundMix.Duck;
        if (trackTarget <= 0f && track.isPlaying && track.volume <= 0.001f) track.Stop();
    }
}
