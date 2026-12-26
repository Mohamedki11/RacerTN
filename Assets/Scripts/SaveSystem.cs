using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

/// <summary>How the game scene was started. The main menu sets this before loading the map.</summary>
public enum StartMode { None, NewGame, Continue }

[Serializable]
public class MissionRecord
{
    public string id;               // name of the MissionPickup object
    public int timesCompleted;
    public float bestTimeLeft;      // seconds left on the clock at the best run
}

/// <summary>Everything that is written to the save file.</summary>
[Serializable]
public class SaveData
{
    public int version = 1;
    public int money;
    public float playTime;          // seconds
    public bool hasPosition;
    public Vector3 position;
    public float yaw;
    public List<MissionRecord> missions = new List<MissionRecord>();
    public int daysLeft = DayClock.StartDays;   // the story clock (days before the treatment)
    public List<string> ownedCars = new List<string>();     // the cars you bought (names of the car objects)
    public List<CarLook> looks = new List<CarLook>();        // the colours you chose in the garage
    public string savedAt = "";

    public int MissionsCompleted
    {
        get
        {
            int n = 0;
            foreach (var m in missions) if (m.timesCompleted > 0) n++;
            return n;
        }
    }
}

/// <summary>
/// One save slot, stored as a JSON file in the game's data folder.
/// Nothing to add to the scene (use SaveBootstrap in the game scene).
/// </summary>
public static class SaveSystem
{
    /// <summary>Set by the main menu. While it is None (you pressed Play directly in the map) nothing is saved.</summary>
    public static StartMode Mode = StartMode.None;

    /// <summary>The save of the running game.</summary>
    public static SaveData Data;

    static string FilePath { get { return Path.Combine(Application.persistentDataPath, "racertn_save.json"); } }

    public static bool Exists { get { return File.Exists(FilePath); } }

    public static string Folder { get { return Application.persistentDataPath; } }

    /// <summary>Reads the save file. Returns null if there is none or it is unreadable.</summary>
    public static SaveData Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return null;
            return JsonUtility.FromJson<SaveData>(File.ReadAllText(FilePath));
        }
        catch (Exception e)
        {
            Debug.LogWarning("SaveSystem: could not read the save file: " + e.Message);
            return null;
        }
    }

    /// <summary>Writes the current game to the save file (money, car position, play time, mission records).</summary>
    public static void Save()
    {
        if (Data == null || Mode == StartMode.None)
        {
            Debug.Log("SaveSystem: NOT saving (Mode = " + Mode + ", Data = " + (Data == null ? "null" : "ok") + ").");
            return;
        }

        Data.money = GameState.Money;
        if (MissionManager.Instance != null) Data.money -= MissionManager.Instance.UnfinishedPay;     // quit in the middle of a mission: not earned yet
        if (Data.money < 0) Data.money = 0;
        CarController car = PlayerCar.Find();
        if (car != null && MapGround.IsSafe(car.transform.position))        // off the map: keep the last good place
        {
            Data.hasPosition = true;
            Data.position = car.transform.position;
            Data.yaw = car.transform.eulerAngles.y;
        }
        Data.savedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm");

        try
        {
            string tmp = FilePath + ".tmp";               // write to a temp file first, so a crash can't corrupt the save
            File.WriteAllText(tmp, JsonUtility.ToJson(Data, true));
            File.Copy(tmp, FilePath, true);
            File.Delete(tmp);
            Debug.Log("SaveSystem: saved. Car position " + Data.position + " (hasPosition = " + Data.hasPosition + ") -> " + FilePath);
        }
        catch (Exception e)
        {
            Debug.LogWarning("SaveSystem: could not save: " + e.Message);
        }
    }

    /// <summary>Remember a finished mission (and the best time).</summary>
    public static void RecordMission(string id, float timeLeft)
    {
        if (Data == null) return;
        MissionRecord r = Data.missions.Find(m => m.id == id);
        if (r == null)
        {
            r = new MissionRecord { id = id };
            Data.missions.Add(r);
        }
        r.timesCompleted++;
        r.bestTimeLeft = Mathf.Max(r.bestTimeLeft, timeLeft);
    }
}
