using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

public enum MissionState { Idle, Active, Success, Failed }

/// <summary>
/// The runner of the mission system. Put on the "Systems" GameObject.
/// Idle -> (press E at a pickup, or Auto Start) -> Active -> Success / Failed -> (Continue) -> Idle.
///
/// A mission (MissionPickup) is a list of legs: each MissionStop child is one leg, played in Hierarchy order.
/// A leg ends when you arrive (or when its lines finish, or after some seconds). Then, in this order:
/// arrival lines -> cutscene -> wait for the lines -> fade / screen text / new hour -> next leg.
/// Each leg can have its own clock, speed cap, phone call on the way, and can load or unload the cargo.
/// MissionEvent children still work (ambushes, extra lines...).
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
    [Tooltip("Untick to stop 'Auto Start' missions from starting (handy while building other missions).")]
    [SerializeField] bool allowAutoStart = true;
    [Tooltip("TESTING: start missions at this leg (5 = start at the 5th stop, L5). The car is put at the end of the leg before, " +
             "the cargo and the hour are set as if you played the earlier legs. 0 = normal game. Set it back to 0 when you're done!")]
    [SerializeField] int testStartLeg = 0;

    MissionPickup[] pickups;
    CarReset carReset;
    CargoHealth cargo;
    bool warned;

    List<MissionPickup.StopInfo> stops = new List<MissionPickup.StopInfo>();
    MissionEvent[] events = new MissionEvent[0];
    int stopIndex;
    int stopsReached;
    float elapsed;

    // The current leg
    float legElapsed;
    bool legLinesPlayed;
    bool legTextShown;
    bool clockOn;
    bool cargoLoaded;
    bool busy;                  // an arrival sequence (cutscene, fade...) is running
    MissionStop musicWaits;     // its music starts after a voice line
    bool musicLineHeard;
    int legPay;                 // money paid by legs during this mission (e.g. Chokri's 300)
    Coroutine sequence;

    // Every mission opens from black: the car, the hour and the first leg are set while nobody sees it
    bool choosing;              // E was pressed: the screen is getting dark, the mission has not started yet
    bool opening;               // the mission has started, the screen is still black: no clock, no lines
    Coroutine opener;

    // Checkpoint (saved when you reach a stop that has "Is Checkpoint" ticked)
    int cpStopIndex = -1, cpStopsReached;
    float cpTimeLeft, cpElapsed, cpYaw;
    bool cpClockOn, cpCargoLoaded;
    int cpLegPay;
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
    /// <summary>The last money a leg paid, and when (the HUD shows "+300 DT" for a few seconds).</summary>
    public int LastPay { get; private set; }
    public string LastPayText { get; private set; } = "";
    /// <summary>True if the mission clock was still counting when the mission ended (the result screen shows "Time left" only then).</summary>
    public bool FinishedWithClock { get; private set; }
    /// <summary>True when the mission ended as a scripted bust (a MissionStop with End Mission = StoryBust).</summary>
    public bool ScriptedBust { get; private set; }
    public float LastPayTime { get; private set; } = -99f;
    public int StopIndex => stopIndex;
    public int StopCount => stops.Count;
    /// <summary>Money paid during a mission that is not finished yet. It is only yours when the mission is done (the save file does not count it).</summary>
    public int UnfinishedPay => Current != null && State != MissionState.Success ? legPay : 0;
    public string CurrentStopName => stopIndex < stops.Count ? stops[stopIndex].name : "";
    public float Elapsed => elapsed;
    /// <summary>True when the mission clock is counting down on this leg (the HUD hides it otherwise).</summary>
    public bool ClockRunning => State == MissionState.Active && clockOn;
    /// <summary>True while the cargo is in the car (the HUD hides the cargo bar otherwise).</summary>
    public bool CargoInCar => cargoLoaded;
    /// <summary>The help line of the current leg ("" = none).</summary>
    public string CurrentHint
    {
        get
        {
            if (State != MissionState.Active || busy || stopIndex >= stops.Count || stops[stopIndex].stop == null) return "";
            return stops[stopIndex].stop.hint;
        }
    }
    /// <summary>The place to drive to, or null when this leg has no visible place (a phone call, a cutscene).</summary>
    public Transform Destination
    {
        get
        {
            if (Current == null || stopIndex >= stops.Count || busy) return null;
            var s = stops[stopIndex].stop;
            if (s != null && (!s.showMarker || s.completeWhen != MissionStop.CompleteWhen.Arrive)) return null;
            return stops[stopIndex].transform;
        }
    }
    public bool IsFinished => State == MissionState.Success || State == MissionState.Failed;
    /// <summary>False while the success lines (like the father's voicemail) are still playing: Continue waits for them.</summary>
    public bool CanContinue => !(State == MissionState.Success && MissionDialogue.Busy);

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
        MusicDirector.Radio();                          // coming from the menu: forget the music and sound levels of the last game
        SoundMix.ResetLevels();
        StartCoroutine(AutoStart());
    }

    IEnumerator AutoStart()
    {
        bool black = false;
        if (allowAutoStart) foreach (var p in pickups) if (p.autoStart) black = true;
        if (black)
        {
            choosing = true;
            StartCoroutine(ScreenFader.FadeOut(0f));    // black from the first moment
        }
        yield return new WaitForSeconds(0.5f);          // let the car, terrain and save settle first
        choosing = false;
        if (State != MissionState.Idle) yield break;

        // Only now the save file is loaded for sure ("Continue" in the menu): look again at what is finished
        RefreshAvailability();
        MissionPickup first = null;
        if (allowAutoStart)
            foreach (var p in pickups)
                if (first == null && p.autoStart && IsUnlocked(p) && !IsCompleted(p.name)) first = p;
        if (first != null) { BeginMission(first, true); Open(); }
        else if (black) StartCoroutine(ScreenFader.FadeIn(0.8f));
    }

    void Update()
    {
        if (player == null || GameState.Paused) return;

        if (State == MissionState.Idle)
        {
            var k = Keyboard.current;
            if (!choosing && Nearby != null && k != null && k.eKey.wasPressedThisFrame && !FreeCamera.Active)   // E is 'up' in the free camera
                StartCoroutine(ChooseMission(Nearby));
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
        foreach (var p in pickups) p.SetAvailable(IsUnlocked(p) && !p.autoStart);
        Debug.Log("MissionManager: next story mission = " + NextStoryOrder);
    }

    // ---------------------------------------------------------------- opening a mission (from black)

    IEnumerator ChooseMission(MissionPickup p)
    {
        choosing = true;
        yield return StartCoroutine(ScreenFader.FadeOut(0.5f));
        choosing = false;
        if (State != MissionState.Idle || p == null) { StartCoroutine(ScreenFader.FadeIn(0.5f)); yield break; }
        var rb = player.GetComponent<Rigidbody>();      // don't roll on while the screen is black
        if (rb != null) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
        BeginMission(p, false);
        Open();
    }

    /// <summary>The mission is ready: stay black for a moment (the camera and the light settle), then fade in.</summary>
    void Open()
    {
        if (opener != null) StopCoroutine(opener);
        opener = StartCoroutine(OpenRoutine());
    }

    IEnumerator OpenRoutine()
    {
        opening = true;
        StartCoroutine(ScreenFader.FadeOut(0f));
        yield return new WaitForSecondsRealtime(0.5f);
        opening = false;
        opener = null;
        // an intro cutscene with its own fade opens the screen itself
        bool introFades = busy && Current != null && Current.introCutscene != null && Current.introCutscene.fadeInOut;
        if (!introFades) StartCoroutine(ScreenFader.FadeIn(0.9f));
    }

    // ---------------------------------------------------------------- running a mission

    void Tick()
    {
        if (busy || opening) return;                    // a cutscene or a fade is playing: nothing counts

        float dt = Time.deltaTime;
        if (clockOn) TimeLeft -= dt;
        elapsed += dt;
        legElapsed += dt;

        if (cargo != null && cargoLoaded)
        {
            CargoLeft = cargo.Health;
            if (!warned && CargoLeft < cargoWarningLevel)
            {
                warned = true;
                if (Current.cargoWarning != null && !string.IsNullOrEmpty(Current.cargoWarning.text))
                    MissionDialogue.Play(new[] { Current.cargoWarning }, false);
            }
            if (CargoLeft <= 0f) { Finish(false, "Cargo destroyed!"); return; }
        }

        foreach (var ev in events)
            if (ev != null && ev.ShouldFire(elapsed, TimeLeft, CargoLeft, stopsReached)) ev.Fire(this);
        if (State != MissionState.Active) return;

        var info = stops[stopIndex];
        var s = info.stop;

        // The phone call on the way
        if (!legLinesPlayed && s != null && legElapsed >= s.linesDelay)
        {
            legLinesPlayed = true;
            MissionDialogue.Play(s.linesOnStart, false);
        }

        // A text message that comes in while you drive
        if (!legTextShown && s != null && !string.IsNullOrEmpty(s.textMessage) &&
            s.textWhen == MissionStop.TextWhen.DuringLeg && legElapsed >= s.textDelay)
        {
            legTextShown = true;
            PhoneMessage.Show(s.textFrom, s.textMessage, s.textSeconds);
        }

        if (musicWaits != null) WaitForMusicLine();

        UpdateDistance();
        bool done;
        if (s == null || s.completeWhen == MissionStop.CompleteWhen.Arrive)
            done = Distance <= info.radius || (s != null && s.orAfterSeconds > 0f && legElapsed >= s.orAfterSeconds);
        else if (s.completeWhen == MissionStop.CompleteWhen.LinesFinished) done = legLinesPlayed && !MissionDialogue.Busy;
        else done = legElapsed >= s.completeSeconds;

        if (done) { sequence = StartCoroutine(CompleteLeg()); return; }
        if (clockOn && TimeLeft <= 0f) { TimeLeft = 0f; Finish(false, "Time ran out!"); }
    }

    /// <summary>Starts the leg at stopIndex: marker, clock, speed cap, the call on the way.</summary>
    void BeginLeg()
    {
        var info = stops[stopIndex];
        var s = info.stop;
        legElapsed = 0f;
        legTextShown = false;
        legLinesPlayed = s == null || s.linesOnStart == null || s.linesOnStart.Length == 0;

        Current.ShowStop(info);                          // MissionStop hides its own marker when it should

        if (s == null) clockOn = true;                  // the old single dropoff: the mission clock runs
        else if (s.timer > 0f) { TimeLeft = s.timer; clockOn = true; }
        else if (s.timer == 0f) clockOn = false;
        // timer -1: keep the clock as it is

        player.SpeedLimitKmh = s != null ? s.speedLimitKmh : 0f;
        if (s != null && s.changeSoundLevels) SoundMix.SetLevels(s.carSound, s.worldSound);
        musicWaits = null;
        if (s != null)
        {
            if (s.musicAfterVoice == null) StartMusic(s);
            else { musicWaits = s; musicLineHeard = false; MusicDirector.Silence(); }
        }
        UpdateDistance();
    }

    static void StartMusic(MissionStop s)
    {
        switch (s.music)
        {
            case MissionStop.MusicChoice.CarMusic: MusicDirector.Radio(); break;
            case MissionStop.MusicChoice.Silence: MusicDirector.Silence(); break;
            case MissionStop.MusicChoice.MissionTrack: MusicDirector.Play(s.musicClip, s.musicLoop, s.musicVolume); break;
        }
    }

    // "Music After Voice": the line starts, the line ends, then the music starts
    void WaitForMusicLine()
    {
        bool playing = false;
        if (MissionDialogue.Instance != null)
            foreach (var src in MissionDialogue.Instance.GetComponents<AudioSource>())
                if (src.isPlaying && src.clip == musicWaits.musicAfterVoice) playing = true;
        if (playing) { musicLineHeard = true; return; }
        if (!musicLineHeard) return;
        StartMusic(musicWaits);
        musicWaits = null;
    }

    IEnumerator CompleteLeg()
    {
        busy = true;
        var info = stops[stopIndex];
        var s = info.stop;
        bool last = stopIndex >= stops.Count - 1;
        stopsReached++;
        Current.HideStops();
        musicWaits = null;

        if (s != null)
        {
            if (s.stopMusicOnArrive) MusicDirector.Silence();
            if (s.onArrive != null && s.onArrive.Length > 0) MissionDialogue.Play(s.onArrive, false);
            DoCargo(s.cargo);
            if (!string.IsNullOrEmpty(s.textMessage) && s.textWhen == MissionStop.TextWhen.OnArrive)
                PhoneMessage.Show(s.textFrom, s.textMessage, s.textSeconds);
            if (s.cutscene != null) yield return StartCoroutine(s.cutscene.Play());
            if (s.waitForLines) while (MissionDialogue.Busy) yield return null;


            if (s.fadeToBlack)
            {
                yield return ScreenFader.FadeOut(0.8f);
                if (s.setHour >= 0f && TimeOfDay.Instance != null) TimeOfDay.Instance.SetHour(s.setHour);
                if (!string.IsNullOrEmpty(s.screenText)) yield return ScreenFader.ShowTextAndWait(s.screenText, 2f);
                else yield return new WaitForSeconds(0.6f);
                yield return ScreenFader.FadeIn(0.8f);
            }
            else
            {
                if (s.setHour >= 0f && TimeOfDay.Instance != null) TimeOfDay.Instance.GoToHour(s.setHour, 2.5f);
                if (!string.IsNullOrEmpty(s.screenText)) ScreenFader.ShowText(s.screenText, 2.5f);
            }

            // the payment arrives (after any fade, so the player sees it)
            if (s.pay > 0)
            {
                GameState.Money += s.pay;
                legPay += s.pay;
                LastPay = s.pay;
                LastPayText = string.IsNullOrEmpty(s.payText) ? "Payment received" : s.payText;
                LastPayTime = Time.unscaledTime;
            }
        }

        busy = false;
        sequence = null;
        if (State != MissionState.Active) yield break;   // failed or busted meanwhile

        if (s != null && s.endMission == MissionStop.EndAs.StoryBust) { FinishStoryBust(); yield break; }

        if (last) { Finish(true, ""); yield break; }

        if (s != null) TimeLeft += s.bonusSeconds;
        stopIndex++;
        BeginLeg();
        if (s != null && s.isCheckpoint) SaveCheckpoint();
    }

    void DoCargo(MissionStop.CargoAction action)
    {
        if (action == MissionStop.CargoAction.Load)
        {
            cargoLoaded = true;
            CargoLeft = 1f;
            warned = false;
            if (cargo != null) cargo.Begin(Current.fragility);
        }
        else if (action == MissionStop.CargoAction.Unload)
        {
            cargoLoaded = false;
            if (cargo != null) { CargoLeft = cargo.Health; cargo.End(); }
        }
    }

    void SaveCheckpoint()
    {
        cpStopIndex = stopIndex;
        cpStopsReached = stopsReached;
        cpTimeLeft = TimeLeft;
        cpElapsed = elapsed;
        cpClockOn = clockOn;
        cpCargoLoaded = cargoLoaded;
        cpLegPay = legPay;
        cpPos = player.transform.position;
        cpYaw = player.transform.eulerAngles.y;
        cpEventsFired = new bool[events.Length];
        for (int i = 0; i < events.Length; i++) cpEventsFired[i] = events[i] != null && events[i].HasFired;
        Debug.Log("MissionManager: checkpoint saved (next stop " + (cpStopIndex + 1) + ")");
    }

    /// <summary>Retry from the last checkpoint: same leg, same clock (at least 30 s), full cargo, no police.</summary>
    void ResumeFromCheckpoint()
    {
        var p = Current;
        stopIndex = cpStopIndex;
        stopsReached = cpStopsReached;
        elapsed = cpElapsed;
        TakeBackPay(cpLegPay);
        for (int i = 0; i < events.Length; i++)
            if (events[i] != null) events[i].SetFired(cpEventsFired != null && i < cpEventsFired.Length && cpEventsFired[i]);

        State = MissionState.Active;
        FailReason = "";
        busy = false;
        CargoLeft = 1f;
        warned = false;
        cargoLoaded = cpCargoLoaded;
        if (cargo != null) { if (cargoLoaded) cargo.Begin(p.fragility); else cargo.End(); }

        if (PoliceDirector.Instance != null)
            PoliceDirector.Instance.BeginMission(p.startHeat, p.heatMultiplier, p.maxCops, p.copSpeedMultiplier);
        if (carReset != null) carReset.TeleportTo(cpPos, cpYaw);
        BeginLeg();
        clockOn = cpClockOn;
        TimeLeft = Mathf.Max(cpTimeLeft, 30f);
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
    public void SetNearby(MissionPickup p) { if (State == MissionState.Idle && IsUnlocked(p) && !p.autoStart) Nearby = p; }
    public void ClearNearby(MissionPickup p) { if (Nearby == p) Nearby = null; }

    // The mission is given up or starts again from the beginning: the money paid on the way goes back, so it can't be taken twice
    void TakeBackPay(int keep)
    {
        if (legPay > keep) GameState.Money -= legPay - keep;
        legPay = Mathf.Min(legPay, keep);
    }

    // ---------- called by the UI ----------
    public void RestartMission()
    {
        if (Current == null) return;
        var p = Current;
        StopSequence();
        p.HideStops();
        EndPolice();
        MissionDialogue.Stop();
        GameState.SetPaused(false);
        if (HasCheckpoint) ResumeFromCheckpoint();
        else BeginMission(p, true);
        Open();
    }

    /// <summary>Retry from the pickup even if a checkpoint exists (for a second "From the start" button).</summary>
    public void RestartFromStart()
    {
        cpStopIndex = -1;
        RestartMission();
    }

    public void Continue()
    {
        if (!CanContinue) return;                       // let the success lines (the voicemail) finish first
        StopSequence();
        TakeBackPay(0);
        if (Current != null) Current.HideStops();
        Current = null;
        ScriptedBust = false;
        State = MissionState.Idle;
        PhoneMessage.Clear();
        MissionDialogue.Stop();
        EndPolice();
        if (player != null) player.SpeedLimitKmh = 0f;
        MusicDirector.Radio();                          // back to the normal car music
        SoundMix.ResetLevels();                         // and the normal sound levels
        RefreshAvailability();
        GameState.SetPaused(false);
    }

    public void Bust()
    {
        if (State != MissionState.Active) return;
        string cost = ApplyBustCosts();
        Finish(false, "Busted!" + cost);
    }

    /// <summary>The cost of a bust in a story mission (StoryMission component): days and money. Returns the text for the result screen.</summary>
    string ApplyBustCosts()
    {
        var sm = Current != null ? Current.GetComponent<StoryMission>() : null;
        if (sm == null) return "";
        string text = "";
        if (sm.bustDaysLost > 0)
        {
            DayClock.Spend(sm.bustDaysLost);
            text += "  " + sm.bustDaysLost + " days lost";
        }
        if (sm.bustMoneyPercent > 0)
        {
            int lost = Mathf.RoundToInt(GameState.Money * sm.bustMoneyPercent / 100f);
            GameState.Money -= lost;
            if (lost > 0) text += (text.Length > 0 ? ",  -" : "  -") + lost + " DT";
        }
        if (text.Length > 0) SaveSystem.Save();
        return text;
    }

    // ---------- internals ----------
    void BeginMission(MissionPickup p, bool moveCar)
    {
        var list = p.GetStops();
        if (list.Count == 0)
        {
            Debug.LogError("MissionPickup '" + p.name + "' has no stops: add a MissionStop child, or assign the Dropoff.");
            return;
        }

        StopSequence();
        Current = p;
        cpStopIndex = -1;
        stops = list;
        events = p.GetEvents();
        foreach (var ev in events) if (ev != null) ev.ResetEvent();
        stopIndex = 0;
        stopsReached = 0;
        elapsed = 0f;
        TakeBackPay(0);
        ScriptedBust = false;

        Nearby = null;
        TimeLeft = p.timeLimit;
        clockOn = true;
        State = MissionState.Active;
        FailReason = "";
        CargoLeft = 1f;
        warned = false;

        // Cargo: if any leg loads it, the car starts empty; otherwise it is in the car from the start (old missions)
        bool usesLoad = false;
        foreach (var st in stops) if (st.stop != null && st.stop.cargo == MissionStop.CargoAction.Load) usesLoad = true;
        cargoLoaded = p.hasCargo && !usesLoad;
        if (cargo != null) { if (cargoLoaded) cargo.Begin(p.fragility); else cargo.End(); }

        foreach (var x in pickups) x.SetAvailable(false);

        if (moveCar && carReset != null)
        {
            Transform at = p.startPoint != null ? p.startPoint : p.transform;
            carReset.TeleportTo(at.position, at.eulerAngles.y);
        }

        if (p.startHour >= 0f && TimeOfDay.Instance != null)
            TimeOfDay.Instance.SetHour(p.startHour);     // the screen is black: nobody sees the sun jump
        if (PoliceDirector.Instance != null)
            PoliceDirector.Instance.BeginMission(p.startHeat, p.heatMultiplier, p.maxCops, p.copSpeedMultiplier);

        if (testStartLeg > 1 && testStartLeg <= stops.Count)
        {
            JumpToLeg(testStartLeg - 1);
            return;
        }

        MissionDialogue.Play(p.briefing);
        BeginLeg();
        if (p.introCutscene != null) sequence = StartCoroutine(Intro(p.introCutscene));
    }

    /// <summary>Testing: skip straight to a leg, as if the earlier ones were played.</summary>
    void JumpToLeg(int index)
    {
        float hour = Current.startHour;
        bool loaded = cargoLoaded;
        for (int i = 0; i < index; i++)
        {
            var st = stops[i].stop;
            if (st == null) continue;
            if (st.cargo == MissionStop.CargoAction.Load) loaded = true;
            else if (st.cargo == MissionStop.CargoAction.Unload) loaded = false;
            if (st.setHour >= 0f) hour = st.setHour;
        }
        stopIndex = index;
        stopsReached = index;
        cargoLoaded = loaded;
        if (cargo != null) { if (cargoLoaded) cargo.Begin(Current.fragility); else cargo.End(); }
        if (hour >= 0f && TimeOfDay.Instance != null) TimeOfDay.Instance.SetHour(hour);

        // put the car at the end of the leg before, facing the new stop
        if (carReset != null)
        {
            Vector3 from = stops[index - 1].transform.position;
            Vector3 to = stops[index].transform.position;
            Vector3 dir = to - from; dir.y = 0f;
            float yaw = dir.sqrMagnitude > 0.01f ? Quaternion.LookRotation(dir).eulerAngles.y : 0f;
            carReset.TeleportTo(from, yaw);
        }
        Debug.Log("MissionManager: TEST start at leg " + (index + 1) + " (" + stops[index].name + "). Set 'Test Start Leg' back to 0 for the real game.");
        BeginLeg();
    }

    IEnumerator Intro(Cutscene c)
    {
        busy = true;
        yield return StartCoroutine(c.Play());
        busy = false;
        sequence = null;
    }

    void StopSequence()
    {
        if (sequence != null) StopCoroutine(sequence);
        sequence = null;
        busy = false;
        Cutscene.StopAny();
    }

    void EndPolice()
    {
        if (PoliceDirector.Instance != null) PoliceDirector.Instance.EndMission();
    }

    /// <summary>A scripted bust (the police close in, Walid arrests you...): the story goes on, but the cargo and the mission reward are lost.</summary>
    void FinishStoryBust()
    {
        StopSequence();
        ScriptedBust = true;
        FinishedWithClock = false;
        State = MissionState.Success;                    // the mission counts as done, so the next one unlocks
        string cost = ApplyBustCosts();
        FailReason = "Busted!" + cost;
        Current.HideStops();
        EndPolice();
        if (player != null) player.SpeedLimitKmh = 0f;

        if (cargo != null) cargo.End();
        cargoLoaded = false;
        CargoLeft = 0f;                                  // the cargo is gone

        LastReward = legPay;                             // only what was already paid on the way
        legPay = 0;                                      // it is yours now
        if (Current.daysCost > 0) DayClock.Spend(Current.daysCost);
        completedThisSession.Add(Current.name);
        SaveSystem.RecordMission(Current.name, 0f);
        SaveSystem.Save();

        MissionDialogue.Play(Current.onFail, false);
        GameState.SetPaused(true, false);
    }

    void Finish(bool success, string reason)
    {
        StopSequence();
        FinishedWithClock = clockOn;
        State = success ? MissionState.Success : MissionState.Failed;
        FailReason = reason;
        Current.HideStops();
        EndPolice();
        if (player != null) player.SpeedLimitKmh = 0f;

        if (cargo != null) { if (cargoLoaded) CargoLeft = cargo.Health; cargo.End(); }

        // Damaged cargo pays less: 100% health = full reward, 0% = half
        int missionReward = success ? Mathf.RoundToInt(Current.reward * Mathf.Lerp(0.5f, 1f, CargoLeft)) : 0;
        LastReward = missionReward + (success ? legPay : 0);     // the result screen shows everything earned
        if (success)
        {
            GameState.Money += missionReward;                    // leg pay was already added when it was paid
            legPay = 0;                                          // and it is yours now
            if (Current.daysCost > 0) DayClock.Spend(Current.daysCost);
            completedThisSession.Add(Current.name);
            SaveSystem.RecordMission(Current.name, TimeLeft);
            SaveSystem.Save();
        }

        if (success) MissionDialogue.Play(Current.onSuccess, false);
        else MissionDialogue.Play(Current.onFail);
        GameState.SetPaused(true, false);
    }
}
