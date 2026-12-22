using UnityEngine;

/// <summary>
/// The story clock: days left before Si Abdelaziz's treatment must start.
/// Saved in the save file; when you press Play directly in the map (no save), it lives only for that session.
/// </summary>
public static class DayClock
{
    public const int StartDays = 60;
    /// <summary>The deposit for the father's treatment (shown as a progress bar).</summary>
    public const int Goal = 30000;
    static int sessionDays = StartDays;

    public static int DaysLeft
    {
        get { return SaveSystem.Data != null ? SaveSystem.Data.daysLeft : sessionDays; }
        set
        {
            value = Mathf.Max(0, value);
            if (SaveSystem.Data != null) SaveSystem.Data.daysLeft = value;
            sessionDays = value;
        }
    }

    public static int Day => StartDays - DaysLeft + 1;

    /// <summary>Uses up days (a mission, a night in jail...).</summary>
    public static void Spend(int days) { DaysLeft -= days; }
}
