using UnityEngine;

/// <summary>
/// Kouki's garage (made by RacerTN > Garage Builder). It chooses by itself which version to show:
///   before Mission 3: closed.   From Mission 3 on: smashed.
/// Kouki stands in front of it only when the player is on the way to him at night (the stop "L8_Garage") and after it.
/// </summary>
public class KoukiGarage : MonoBehaviour
{
    [SerializeField] int smashedFromMission = 3;
    public GameObject closed;
    public GameObject smashed;
    public GameObject kouki;
    [Tooltip("The stop where Kouki waits (L8_Garage).")]
    public MissionStop stop;
    [Tooltip("The broken lamp that flickers.")]
    public Light lamp;

    float lampBase, nextCheck, nextFlicker;
    bool koukiHere;

    void Start()
    {
        if (lamp != null) lampBase = lamp.intensity;
        Check();
    }

    void Update()
    {
        if (Time.time >= nextCheck) { nextCheck = Time.time + 0.3f; Check(); }

        // a dying tube: mostly on, sometimes a quick drop
        if (lamp != null && smashed != null && smashed.activeSelf && Time.time >= nextFlicker)
        {
            bool drop = Random.value < 0.3f;
            lamp.intensity = lampBase * (drop ? Random.Range(0.05f, 0.4f) : Random.Range(0.9f, 1f));
            nextFlicker = Time.time + (drop ? Random.Range(0.04f, 0.12f) : Random.Range(0.1f, 1.6f));
        }
    }

    void Check()
    {
        var m = MissionManager.Instance;
        if (m == null) return;

        int playing = m.Current != null ? m.Current.storyOrder : 0;      // the mission being played (0 = none)
        int next = m.NextStoryOrder;                                     // the next story mission (0 = all finished)
        bool broken = playing > 0 ? playing >= smashedFromMission : (next == 0 || next > smashedFromMission);
        if (closed != null && closed.activeSelf == broken) closed.SetActive(!broken);
        if (smashed != null && smashed.activeSelf != broken) smashed.SetActive(broken);

        if (playing != smashedFromMission) koukiHere = false;
        else if (stop != null && m.Destination != null)
        {
            Transform d = m.Destination;
            if (d == stop.transform) koukiHere = true;
            else if (d.parent == stop.transform.parent && d.GetSiblingIndex() < stop.transform.GetSiblingIndex()) koukiHere = false;   // restarted
        }
        if (kouki != null && kouki.activeSelf != koukiHere) kouki.SetActive(koukiHere);
    }
}
