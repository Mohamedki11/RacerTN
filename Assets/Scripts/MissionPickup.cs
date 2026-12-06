using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>One line of dialogue: who says it, the subtitle, and an optional voice recording.</summary>
[Serializable]
public class MissionLine
{
    public string speaker = "Kamel";
    [TextArea(1, 3)] public string text;
    [Tooltip("Optional voice recording. If set, the subtitle stays as long as the clip lasts.")]
    public AudioClip voice;
}

/// <summary>
/// One mission = one pickup marker in the world. Put it on an empty GameObject that has a
/// Collider (it is set to Trigger automatically) and a glowing marker as a child.
/// Where you drive to: either put MissionStop objects as children (one or more, in order), or assign the old
/// "dropoff" object (a single stop). Things that happen during the mission: MissionEvent children.
/// </summary>
[RequireComponent(typeof(Collider))]
public class MissionPickup : MonoBehaviour
{
    public string title = "Delivery";
    [TextArea(1, 3)] public string description = "";
    [Tooltip("Seconds you have to reach the drop-off.")]
    public float timeLimit = 90f;
    [Tooltip("Money (DT) for a perfect delivery. Damaged cargo pays 50% to 100% of this.")]
    public int reward = 100;
    [Tooltip("The drop-off marker object (starts hidden, shown while the mission runs).")]
    public Transform dropoff;
    [Tooltip("How close (metres) you must get to the drop-off to win.")]
    public float dropoffRadius = 10f;

    [Header("Start")]
    [Tooltip("Starts by itself when the game starts (if not finished yet). Use it for the opening mission. Its pickup marker is hidden.")]
    public bool autoStart = false;
    [Tooltip("Optional: the car is moved here when the mission starts or restarts (e.g. the coast road).")]
    public Transform startPoint;
    [Tooltip("Optional: a cutscene that plays when the mission starts.")]
    public Cutscene introCutscene;
    [Tooltip("Story days this mission uses up when it is completed.")]
    public int daysCost = 0;
    [Tooltip("Untick for missions with no cargo at all. With cargo, a leg can 'Load' it later; if none does, it is in the car from the start.")]
    public bool hasCargo = true;

    [Header("Story")]
    [Tooltip("0 = a side mission: always open, can be repeated for money. 1, 2, 3... = story missions, played in that order.")]
    public int storyOrder = 0;
    [Tooltip("Time of day when the mission starts (0 to 24, 22 = 10 pm). -1 = leave the time as it is.")]
    public float startHour = -1f;

    [Header("Police during this mission")]
    [Range(0f, 1f)] [Tooltip("Heat when the mission starts. 1 = the police are on you at once.")]
    public float startHeat = 0f;
    [Tooltip("How fast heat rises when you speed. 1 = normal, 2 = twice as fast, 0 = never.")]
    public float heatMultiplier = 1f;
    [Tooltip("Most police cars at once. -1 = the Police Director's normal number.")]
    public int maxCops = -1;
    [Tooltip("1 = normal. 1.15 = faster cops. 0.85 = slower cops.")]
    public float copSpeedMultiplier = 1f;

    [Header("Cargo")]
    public string cargoName = "Cargo";
    [Tooltip("1 = normal. 2 = the cargo breaks twice as easily. 0.5 = tough.")]
    [Range(0.2f, 3f)] public float fragility = 1f;

    [Header("Story and voice lines (all optional)")]
    public MissionLine[] briefing;        // plays when the mission starts
    public MissionLine cargoWarning;      // plays once when the cargo gets low
    public MissionLine[] onSuccess;
    public MissionLine[] onFail;

    Collider trigger;

    void Awake()
    {
        trigger = GetComponent<Collider>();
        trigger.isTrigger = true;
    }

    void OnTriggerEnter(Collider other)
    {
        if (other.GetComponentInParent<CarInput>() == null) return;
        if (MissionManager.Instance != null) MissionManager.Instance.SetNearby(this);
    }

    void OnTriggerExit(Collider other)
    {
        if (other.GetComponentInParent<CarInput>() == null) return;
        if (MissionManager.Instance != null) MissionManager.Instance.ClearNearby(this);
    }

    /// <summary>Show / hide the pickup marker and enable / disable its trigger.</summary>
    public void SetAvailable(bool available)
    {
        if (trigger == null) trigger = GetComponent<Collider>();
        trigger.enabled = available;
        foreach (var r in GetComponentsInChildren<Renderer>())
            if (r.GetComponentInParent<MissionStop>() == null) r.enabled = available;      // stop markers are handled separately
        if (!available && MissionManager.Instance != null) MissionManager.Instance.ClearNearby(this);
    }

    public void SetDropoffVisible(bool visible)
    {
        if (dropoff != null) dropoff.gameObject.SetActive(visible);
    }

    /// <summary>One place to drive to: a MissionStop, or the old single dropoff.</summary>
    public struct StopInfo
    {
        public Transform transform;
        public float radius;
        public MissionStop stop;       // null for the old single dropoff
        public string name;
    }

    /// <summary>The stops in order: the MissionStop children, or the old dropoff if there are none.</summary>
    public List<StopInfo> GetStops()
    {
        var list = new List<StopInfo>();
        foreach (var st in GetComponentsInChildren<MissionStop>(true))
            list.Add(new StopInfo { transform = st.transform, radius = st.radius, stop = st, name = st.DisplayName });
        if (list.Count == 0 && dropoff != null)
            list.Add(new StopInfo { transform = dropoff, radius = dropoffRadius, stop = null, name = dropoff.name });
        return list;
    }

    public MissionEvent[] GetEvents() { return GetComponentsInChildren<MissionEvent>(true); }

    /// <summary>Hide every stop marker.</summary>
    public void HideStops()
    {
        foreach (var st in GetComponentsInChildren<MissionStop>(true)) st.SetVisible(false);
        SetDropoffVisible(false);
    }

    /// <summary>Show only this stop's marker.</summary>
    public void ShowStop(StopInfo info)
    {
        HideStops();
        if (info.stop != null) info.stop.SetVisible(true);
        else SetDropoffVisible(true);
    }

    // Helps you place missions: green = pickup, yellow = line + win radius at the drop-off.
    void OnDrawGizmos()
    {
        Gizmos.color = Color.green;
        Gizmos.DrawWireSphere(transform.position, 3f);
        Vector3 from = transform.position;
        Gizmos.color = Color.yellow;
        foreach (var st in GetStops())
        {
            Gizmos.DrawLine(from, st.transform.position);
            Gizmos.DrawWireSphere(st.transform.position, st.radius);
            from = st.transform.position;
        }
    }
}
