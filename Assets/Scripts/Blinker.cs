using UnityEngine;

/// <summary>
/// Blinks lights and/or renderers on and off, e.g. a parked car's hazard lights.
/// Put it on the car and drag its orange Lights and light meshes into the lists.
/// Turn it on and off from a Cutscene with On() / Off(), or leave "Start On" ticked.
/// </summary>
public class Blinker : MonoBehaviour
{
    [SerializeField] Light[] lights;
    [SerializeField] Renderer[] renderers;
    [SerializeField] float interval = 0.5f;
    [SerializeField] bool startOn = true;

    bool running, lit;
    float timer;

    void Start() { if (startOn) On(); else Set(false); }

    public void On() { running = true; timer = 0f; }
    public void Off() { running = false; Set(false); }

    void Update()
    {
        if (!running) return;
        timer -= Time.deltaTime;
        if (timer > 0f) return;
        timer = interval;
        Set(!lit);
    }

    void Set(bool on)
    {
        lit = on;
        if (lights != null) foreach (var l in lights) if (l != null) l.enabled = on;
        if (renderers != null) foreach (var r in renderers) if (r != null) r.enabled = on;
    }
}
