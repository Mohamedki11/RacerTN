using UnityEngine;

/// <summary>
/// OPTIONAL extra settings for a story mission. Add it to the same object as the MissionPickup.
/// What a bust costs in this mission (leave it off, or at 0, for a bust that costs nothing), and the phone calls
/// after a scripted bust (a last stop with "Story Bust"). A normal bust or a lost clock never plays those calls.
/// </summary>
public class StoryMission : MonoBehaviour
{
    [Tooltip("Story days lost when the police bust you in this mission (e.g. 7 for a week in jail).")]
    public int bustDaysLost = 0;
    [Tooltip("Percent of your money lost when you are busted (e.g. 20). 0 = none.")]
    [Range(0, 100)] public int bustMoneyPercent = 0;

    [Header("After the scripted bust (over the result screen)")]
    [Tooltip("Seconds before the phone rings.")]
    public float afterBustDelay = 0.8f;
    public MissionLine[] afterBustLines;

    MissionPickup mission;
    bool played;
    float wait;

    void Awake() { mission = GetComponent<MissionPickup>(); }

    void Update()
    {
        var m = MissionManager.Instance;
        if (m == null || !m.IsFinished || !m.ScriptedBust || m.Current != mission) { played = false; wait = 0f; return; }
        if (played) return;
        wait += Time.unscaledDeltaTime;                 // the game is paused on the result screen
        if (wait < afterBustDelay) return;
        played = true;
        MissionDialogue.Play(afterBustLines, false);
    }
}
