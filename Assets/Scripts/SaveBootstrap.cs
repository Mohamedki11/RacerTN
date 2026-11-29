using System.Collections;
using UnityEngine;

/// <summary>
/// Put on the "Systems" GameObject in Map_SidiBouSaid.
/// - Continue: loads the save (money, car position).
/// - New Game: starts clean.
/// - Counts play time and autosaves while you are in free roam.
/// If you press Play directly in the map (not from the main menu), nothing is saved, so testing never touches your real save.
/// </summary>
public class SaveBootstrap : MonoBehaviour
{
    [SerializeField] float autosaveSeconds = 60f;
    float nextAutosave;
    bool ready;          // nothing is saved until the start-up (and the car placement) is finished

    IEnumerator Start()
    {
        nextAutosave = Time.unscaledTime + autosaveSeconds;
        Debug.Log("SaveBootstrap: start mode = " + SaveSystem.Mode);

        switch (SaveSystem.Mode)
        {
            case StartMode.Continue:
                SaveData loaded = SaveSystem.Load();
                if (loaded == null) Debug.LogWarning("SaveBootstrap: the save file is missing or unreadable.");
                SaveSystem.Data = loaded ?? new SaveData();
                GameState.Money = SaveSystem.Data.money;

                // Remember where the car must go NOW, before waiting a frame
                bool hasPos = SaveSystem.Data.hasPosition;
                Vector3 pos = SaveSystem.Data.position;
                float yaw = SaveSystem.Data.yaw;
                Debug.Log("SaveBootstrap: loaded money = " + SaveSystem.Data.money +
                          ", hasPosition = " + hasPos + ", position = " + pos + ", yaw = " + yaw);

                yield return null;               // wait one frame so the car and its scripts are ready
                yield return PlaceCar(hasPos, pos, yaw);
                break;

            case StartMode.NewGame:
                SaveSystem.Data = new SaveData();
                GameState.Money = 0;
                SaveSystem.Save();               // the new save file exists from the start
                break;

            default:
                SaveSystem.Data = new SaveData();   // testing in the Editor: nothing will be written
                break;
        }

        nextAutosave = Time.unscaledTime + autosaveSeconds;
        ready = true;
    }

    // Puts the car back exactly where it was. It is repeated for a few physics steps so that no
    // other start-up script can move the car away again.
    IEnumerator PlaceCar(bool hasPos, Vector3 pos, float yaw)
    {
        if (!hasPos)
        {
            Debug.LogWarning("SaveBootstrap: the save has no car position, the car stays at the default start.");
            yield break;
        }

        CarController car = PlayerCar.Find();
        if (car == null)
        {
            Debug.LogWarning("SaveBootstrap: could not find the car.");
            yield break;
        }

        var rb = car.GetComponent<Rigidbody>();
        Quaternion rot = Quaternion.Euler(0f, yaw, 0f);
        pos.y += 0.5f;                           // small lift so the wheels do not start inside the ground

        for (int i = 0; i < 3; i++)
        {
            if (rb != null)
            {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
                rb.position = pos;
                rb.rotation = rot;
            }
            car.transform.SetPositionAndRotation(pos, rot);
            yield return new WaitForFixedUpdate();
        }
        Debug.Log("SaveBootstrap: car placed at " + pos + ", facing " + yaw);
    }

    void Update()
    {
        if (!ready || SaveSystem.Data == null || SaveSystem.Mode == StartMode.None || GameState.Paused) return;

        SaveSystem.Data.playTime += Time.unscaledDeltaTime;

        // Autosave only in free roam (never in the middle of a mission)
        var m = MissionManager.Instance;
        if (Time.unscaledTime >= nextAutosave && (m == null || m.State == MissionState.Idle))
        {
            SaveSystem.Save();
            nextAutosave = Time.unscaledTime + autosaveSeconds;
        }
    }

    void OnApplicationQuit()
    {
        if (ready) SaveSystem.Save();
    }
}
