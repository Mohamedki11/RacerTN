using UnityEngine;

/// <summary>
/// OPTIONAL extra settings for a story mission. Add it to the same object as the MissionPickup.
/// What a bust costs in this mission (leave it off, or at 0, for a bust that costs nothing).
/// </summary>
public class StoryMission : MonoBehaviour
{
    [Tooltip("Story days lost when the police bust you in this mission (e.g. 7 for a week in jail).")]
    public int bustDaysLost = 0;
    [Tooltip("Percent of your money lost when you are busted (e.g. 20). 0 = none.")]
    [Range(0, 100)] public int bustMoneyPercent = 0;
}
