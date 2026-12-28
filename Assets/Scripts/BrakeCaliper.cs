using UnityEngine;

/// <summary>
/// Keeps a brake caliper on its wheel: it goes up and down and steers with the wheel, but does not spin.
/// Set Up Car adds it by itself.
/// </summary>
public class BrakeCaliper : MonoBehaviour
{
    public Transform wheel;

    void LateUpdate()
    {
        if (wheel == null) return;
        transform.position = wheel.position;

        // The wheel's axle (its left-right line) does not move when the wheel spins, only when it steers.
        // So: forward = at a right angle to the axle and to the car's "up".
        Vector3 up = transform.parent.up;
        Vector3 forward = Vector3.Cross(wheel.right, up);
        if (forward.sqrMagnitude > 0.001f) transform.rotation = Quaternion.LookRotation(forward, up);
    }
}
