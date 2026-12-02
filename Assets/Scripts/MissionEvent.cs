using UnityEngine;

/// <summary>
/// Something that happens during a mission: a trigger (when) plus actions (what). Put it on an empty child object
/// of a mission (a MissionPickup). Fill in only the actions you want, the others stay off.
/// Examples:
///   AfterSeconds 40  +  Spawn Cops 1  +  Lines (the radio call)   = a patrol ambush
///   ReachStop 1      +  Set Hour 23                                = it turns to night after the first stop
///   CargoBelow 0.5   +  Lines                                      = the boss complains
/// </summary>
public class MissionEvent : MonoBehaviour
{
    public enum Trigger { MissionStart, AfterSeconds, TimeLeftBelow, ReachStop, CargoBelow }

    [Header("When")]
    public Trigger trigger = Trigger.AfterSeconds;
    [Tooltip("AfterSeconds: seconds since the mission started. TimeLeftBelow: seconds left on the clock.")]
    public float seconds = 30f;
    [Tooltip("ReachStop: 1 = when you arrive at the first stop, 2 = the second...")]
    public int stopNumber = 1;
    [Tooltip("CargoBelow: cargo health from 0 to 1.")]
    [Range(0f, 1f)] public float cargoLevel = 0.5f;

    [Header("What happens (all optional)")]
    [Tooltip("Voice and subtitle lines. They queue after what is already playing.")]
    public MissionLine[] lines;
    [Tooltip("Police appear now and a chase starts. 0 = none.")]
    public int spawnCops = 0;
    [Tooltip("Set the police heat from 0 to 1. -1 = leave it.")]
    public float setHeat = -1f;
    [Tooltip("Change the time of day (0 to 24). -1 = leave it.")]
    public float setHour = -1f;
    [Tooltip("Add (or take away, with a negative number) seconds on the clock.")]
    public float addSeconds = 0f;

    bool fired;

    public void ResetEvent() { fired = false; }
    public bool HasFired { get { return fired; } }
    public void SetFired(bool value) { fired = value; }

    /// <summary>True when the trigger condition is met and the event has not run yet.</summary>
    public bool ShouldFire(float elapsed, float timeLeft, float cargo, int stopsReached)
    {
        if (fired) return false;
        switch (trigger)
        {
            case Trigger.MissionStart: return true;
            case Trigger.AfterSeconds: return elapsed >= seconds;
            case Trigger.TimeLeftBelow: return timeLeft <= seconds;
            case Trigger.ReachStop: return stopsReached >= stopNumber;
            case Trigger.CargoBelow: return cargo <= cargoLevel;
        }
        return false;
    }

    public void Fire(MissionManager mission)
    {
        fired = true;

        if (lines != null && lines.Length > 0) MissionDialogue.Play(lines, false);

        var police = PoliceDirector.Instance;
        if (police != null)
        {
            if (setHeat >= 0f) police.SetHeat(setHeat);
            if (spawnCops > 0) police.SpawnCopsNow(spawnCops);
        }
        if (setHour >= 0f && TimeOfDay.Instance != null) TimeOfDay.Instance.GoToHour(setHour, 2.5f);
        if (Mathf.Abs(addSeconds) > 0.001f) mission.AddTime(addSeconds);
    }
}
