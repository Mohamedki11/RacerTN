using UnityEngine;

// Makes objects blink on and off, like hazard lights.
// Put it on any object, then drag the things to blink into "Targets".
public class BlinkLights : MonoBehaviour
{
    [Tooltip("Objects that turn on and off together (lamp spheres, lights...).")]
    public GameObject[] targets;

    [Tooltip("Seconds ON, then the same seconds OFF.")]
    public float interval = 0.5f;

    float timer;
    bool on = true;

    void Update()
    {
        timer += Time.deltaTime;          // count the time that passed
        if (timer < interval) return;     // not time to switch yet

        timer = 0f;                       // restart the count
        on = !on;                         // ON becomes OFF, OFF becomes ON
        foreach (GameObject t in targets)
            if (t != null) t.SetActive(on);
    }
}
