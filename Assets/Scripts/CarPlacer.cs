using UnityEngine;

/// <summary>
/// Put this on an empty object where you want the player's car to stand (the blue arrow = the way the car faces).
/// Call PlaceCar from a Cutscene's "On Start" (or any UnityEvent) and the car is moved here, stopped.
/// Place the object with the free cam: K to save the spot, then Ctrl+Shift+L on this object.
/// </summary>
public class CarPlacer : MonoBehaviour
{
    public void PlaceCar()
    {
        var car = PlayerCar.Find();
        if (car == null) { Debug.LogWarning("CarPlacer: no player car found"); return; }
        var reset = car.GetComponent<CarReset>();
        if (reset == null) { Debug.LogWarning("CarPlacer: the car has no CarReset"); return; }
        reset.TeleportTo(transform.position, transform.eulerAngles.y, true);
    }

    void OnDrawGizmos()
    {
        Gizmos.color = new Color(1f, 0.8f, 0.2f);
        Matrix4x4 old = Gizmos.matrix;
        Gizmos.matrix = Matrix4x4.TRS(transform.position + Vector3.up * 0.75f, Quaternion.Euler(0f, transform.eulerAngles.y, 0f), Vector3.one);
        Gizmos.DrawWireCube(Vector3.zero, new Vector3(2f, 1.5f, 4.5f));
        Gizmos.DrawLine(Vector3.zero, Vector3.forward * 3.5f);
        Gizmos.matrix = old;
    }
}
