using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

public enum MissionState { Idle, Active, Success, Failed }

/// <summary>
/// The runner of the mission system. Put on the "Systems" GameObject.
/// Idle -> (press E at a pickup) -> Active -> Success / Failed -> (Continue) -> Idle.
///
/// For every mission it uses only the data on the mission object (a MissionPickup):
///   - story order: story missions (Story Order 1, 2, 3...) open one after the other, side missions (0) are always open
///   - start hour, police settings, briefing lines
///   - goes through the stops in order (MissionStop children, or the old single dropoff)
///   - runs the MissionEvent children (ambushes, lines, time changes...)
///   - fails on time out, destroyed cargo or when busted; pays the reward and saves on success
/// The public members below are used by the HUD, minimap, route line, pause menu and police, so keep their names.
/// </summary>
public class MissionManager : MonoBehaviour
{
    public static MissionManager Instance { get; private set; }

    [Tooltip("Leave empty: the car is found automatically.")]
    [SerializeField] CarController player;
    [Tooltip("The cargo warning line plays once when health drops below this.")]
    [SerializeField, Range(0f, 1f)] float cargoWarningLevel = 0.35f;
    [Tooltip("Tick to open every story mission (for testing).")]
    [SerializeField] bool unlockAllStoryMissions = false;

    MissionPickup[] pickups;
    CarReset carReset;
    CargoHealth cargo;
    bool warned;

    List<MissionPickup.StopInfo> stops = new List<MissionPickup.StopInfo>();
    MissionEvent[] events = new MissionEvent[0];
    int stopIndex;
    int stopsReached;
    float elapsed;

    // Checkpoint (saved when you reach a stop that has "Is Checkpoint" ticked)
    int cpStopIndex = -1, cpStopsReached;
    float cpTimeLeft, cpElapsed, cpYaw;
    Vector3 cpPos;
    bool[] cpEventsFired;

    /// <summary>True if Retry will restart from a checkpoint instead of the pickup.</summary>
    public bool HasCheckpoint { get { return Current != null && cpStopIndex >= 0; } }

    // Story missions finished in this play session (the save file only works when you start from the menu)
    readonly HashSet<string> completedThisSession = new HashSet<string>();

    public MissionState State { get; private set; } = MissionState.Idle;
    public MissionPickup Current { get; private set; }
    public MissionPickup Nearby { get; private set; }
    public float TimeLeft { get; private set; }
    public float Distance { get; private set; }          // metres to the current stop
    public float CargoLeft { get; private set; } = 1f;   // 0..1, live during a mission, kept on the result screen
    public string FailReason { get; private set; } = "";
    public int LastReward { get; private set; }
    public int StopIndex => stopIndex;
    public int StopCount => stops.Count;
    public string CurrentStopName => stopIndex < stops.Count ? stops[stopIndex].name : "";
    public float Elapsed => elapsed;
    public Transform Destination => (Current != null && stopIndex < stops.Count) ? stops[stopIndex].transform : null;
    public bool IsFinished => State == MissionState.Success || State == MissionState.Failed;

    void Awake()
    {
        Instance = this;
        if (player == null) player = PlayerCar.Find();
        if (player != null)
        {
            carReset = player.GetComponent<CarReset>();
            cargo = player.GetComponent<CargoHealth>();
        }
        if (carReset == null) Debug.LogWarning("MissionManager: add the CarReset script to the Car so 'Restart mission' can move it.");
        if (cargo == null) Debug.LogWarning("MissionManager: add the CargoHealth script to the Car to get cargo damage.");
        pickups = FindObjectsByType<MissionPickup>(FindObjectsInactive.Include, FindObjectsSortMode.None);
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    void Start()
    {
        foreach (var p in pickups) p.HideStops();
        RefreshAvailability();
    }

    void Update()
    {
        if (player == null || GameState.Paused) return;

        if (State == MissionState.Idle)
        {
            var k = Keyboard.current;
            if (Nearby != null && k != null && k.eKey.wasPressedThisFrame)
                BeginMission(Nearby);
        }
        else if (State == MissionState.Active)
        {
            Tick();
        }
    }

    // ---------------------------------------------------------------- story order

    bool IsCompleted(string id)
    {
        if (completedThisSession.Contains(id)) return true;
        if (SaveSystem.Data != null)
            foreach (var r in SaveSystem.Data.missions)
                if (r.id == id && r.timesCompleted > 0) return true;
        return false;
    }

    /// <summary>The story number to play next (lowest unfinished). 0 = no story missions, or all done.</summary>
    public int NextStoryOrder
    {
        get
        {
            int best = 0;
            foreach (var p in pickups)
                if (p.storyOrder > 0 && !IsCompleted(p.name) && (best == 0 || p.storyOrder < best)) best = p.storyOrder;
            return best;
        }
    }

    public bool IsUnlocked(MissionPickup p)
    {
        if (p.storyOrder <= 0 || unlockAllStoryMissions) return true;
        int next = NextStoryOrder;
        return next == 0 || p.storyOrder <= next;        // finished story missions can be replayed
    }

    void RefreshAvailability()
    {
        foreach (var p in pickups) p.SetAvailable(IsUnlocked(p));
        Debug.Log("MissionManager: next story mission = " + NextStoryOrder);
    }

    // ---------------------------------------------------------------- running a mission

    void Tick()
    {
        float dt = Time.deltaTime;
        TimeLeft -= dt;
        elapsed += dt;

        if (cargo != null)
        {
            CargoLeft = cargo.Health;
            if (!warned && CargoLeft < cargoWarningLevel)
            {
                warned = true;
                if (Current.cargoWarning != null) MissionDialogue.Play(new[] { Current.cargoWarning }, false);
            }
            if (CargoLeft <= 0f) { Finish(false, "Cargo destroyed!"); return; }
        }

        foreach (var ev in events)
            if (ev != null && ev.ShouldFire(elapsed, TimeLeft, CargoLeft, stopsReached)) ev.Fire(this);

        if (State != MissionState.Active) return;

        UpdateDistance();
        var stop = stops[stopIndex];
        if (Distance <= stop.radius) { ArriveAtStop(); return; }
        if (TimeLeft <= 0f) { TimeLeft = 0f; Finish(false, "Time ran out!"); }
    }

    void ArriveAtStop()
    {
        var stop = stops[stopIndex];
        bool last = stopIndex >= stops.Count - 1;
        stopsReached++;

        if (stop.stop != null && stop.stop.onArrive != null && stop.stop.onArrive.Length > 0)
            MissionDialogue.Play(stop.stop.onArrive, false);

        if (last) { Finish(true, ""); return; }

        if (stop.stop != null) TimeLeft += stop.stop.bonusSeconds;
        stopIndex++;
        Current.ShowStop(stops[stopIndex]);
        UpdateDistance();

        if (stop.stop != null && stop.stop.isCheckpoint) SaveCheckpoint();
    }

    void SaveCheckpoint()
    {
        cpStopIndex = stopIndex;
        cpStopsReached = stopsReached;
        cpTimeLeft = TimeLeft;
        cpElapsed = elapsed;
        cpPos = player.transform.position;
        cpYaw = player.transform.eulerAngles.y;
        cpEventsFired = new bool[events.Length];
        for (int i = 0; i < events.Length; i++) cpEventsFired[i] = events[i] != null && events[i].HasFired;
        Debug.Log("MissionManager: checkpoint saved (next stop " + (cpStopIndex + 1) + ")");
    }

    /// <summary>Retry from the last checkpoint: same stop, same clock (at least 30 s), full cargo, no police.</summary>
    void ResumeFromCheckpoint()
    {
        var p = Current;
        stopIndex = cpStopIndex;
        stopsReached = cpStopsReached;
        elapsed = cpElapsed;
        TimeLeft = Mathf.Max(cpTimeLeft, 30f);
        for (int i = 0; i < events.Length; i++)
            if (events[i] != null) events[i].SetFired(cpEventsFired != null && i < cpEventsFired.Length && cpEventsFired[i]);

        State = MissionState.Active;
        FailReason = "";
        CargoLeft = 1f;
        warned = false;
        if (cargo != null) cargo.Begin(p.fragility);

        p.ShowStop(stops[stopIndex]);
        if (PoliceDirector.Instance != null)
            PoliceDirector.Instance.BeginMission(p.startHeat, p.heatMultiplier, p.maxCops, p.copSpeedMultiplier);
        if (carReset != null) carReset.TeleportTo(cpPos, cpYaw);
        UpdateDistance();
    }

    void UpdateDistance()
    {
        Vector3 d = stops[stopIndex].transform.position - player.transform.position;
        d.y = 0f;
        Distance = d.magnitude;
    }

    /// <summary>Called by events: add or remove seconds on the clock.</summary>
    public void AddTime(float seconds) { TimeLeft = Mathf.Max(1f, TimeLeft + seconds); }

    // ---------- called by the pickups ----------
    public void SetNearby(MissionPickup p) { if (State == MissionState.Idle && IsUnlocked(p)) Nearby = p; }
    public void ClearNearby(MissionPickup p) { if (Nearby == p) Nearby = null; }

    // ---------- called by the UI ----------
    public void RestartMission()
    {
        if (Current == null) return;
        var p = Current;
        p.HideStops();
        EndPolice();
        MissionDialogue.Stop();
        GameState.SetPaused(false);
        if (HasCheckpoint) { ResumeFromCheckpoint(); return; }
        if (carReset != null) carReset.TeleportTo(p.transform.position, p.transform.eulerAngles.y);
        BeginMission(p);
    }

    /// <summary>Retry from the pickup even if a checkpoint exists (for a second "From the start" button).</summary>
    public void RestartFromStart()
    {
        cpStopIndex = -1;
        RestartMission();
    }

    public void Continue()
    {
        if (Current != null) Current.HideStops();
        Current = null;
        State = MissionState.Idle;
        MissionDialogue.Stop();
        EndPolice();
        RefreshAvailability();
        GameState.SetPaused(false);
    }

    public void Bust()
    {
        if (State == MissionState.Active) Finish(false, "Busted!");
    }

    // ---------- internals ----------
    void BeginMission(MissionPickup p)
    {
        var list = p.GetStops();
        if (list.Count == 0)
        {
            Debug.LogError("MissionPickup '" + p.name + "' has no stops: add a MissionStop child, or assign the Dropoff.");
            return;
        }

        Current = p;
        cpStopIndex = -1;
        stops = list;
        events = p.GetEvents();
        foreach (var ev in events) if (ev != null) ev.ResetEvent();
        stopIndex = 0;
        stopsReached = 0;
        elapsed = 0f;

        Nearby = null;
        TimeLeft = p.timeLimit;
        State = MissionState.Active;
        FailReason = "";
        CargoLeft = 1f;
        warned = false;
        if (cargo != null) cargo.Begin(p.fragility);

        foreach (var x in pickups) x.SetAvailable(false);
        p.ShowStop(stops[0]);

        if (p.startHour >= 0f && TimeOfDay.Instance != null) TimeOfDay.Instance.GoToHour(p.startHour, 2.5f);
        if (PoliceDirector.Instance != null)
            PoliceDirector.Instance.BeginMission(p.startHeat, p.heatMultiplier, p.maxCops, p.copSpeedMultiplier);

        MissionDialogue.Play(p.briefing);
        UpdateDistance();
    }

    void EndPolice()
    {
        if (PoliceDirector.Instance != null) PoliceDirector.Instance.EndMission();
    }

    void Finish(bool success, string reason)
    {
        State = success ? MissionState.Success : MissionState.Failed;
        FailReason = reason;
        Current.HideStops();
        EndPolice();

        if (cargo != null) { CargoLeft = cargo.Health; cargo.End(); }

        // Damaged cargo pays less: 100% health = full reward, 0% = half
        LastReward = success ? Mathf.RoundToInt(Current.reward * Mathf.Lerp(0.5f, 1f, CargoLeft)) : 0;
        if (success)
        {
            GameState.Money += LastReward;
            completedThisSession.Add(Current.name);
            SaveSystem.RecordMission(Current.name, TimeLeft);
            SaveSystem.Save();
        }

        if (success) MissionDialogue.Play(Current.onSuccess, false);
        else MissionDialogue.Play(Current.onFail);
        GameState.SetPaused(true, false);
    }
}
