using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Hold X to look behind the car. It uses its own second camera placed in front of the car and looking back
/// over it, so the car is in the frame. Your chase camera is never touched: while X is held the Main Camera
/// just stops drawing, and when you let go it carries on exactly where it was.
/// Put this on the Main Camera (next to ChaseCamera).
/// </summary>
public class LookBack : MonoBehaviour
{
    [SerializeField] Key key = Key.X;
    [Tooltip("How far in front of the car the camera sits (metres).")]
    [SerializeField] float ahead = 5.5f;
    [SerializeField] float height = 2.2f;
    [Tooltip("The point it looks at, behind the car (metres).")]
    [SerializeField] float lookBehind = 12f;
    [SerializeField] float lookHeight = 0.8f;

    Camera main, back;
    Transform car;

    public static bool Active { get; private set; }

    void Start()
    {
        main = GetComponent<Camera>();
        var c = PlayerCar.Find();
        if (c != null) car = c.transform;
        if (main == null || car == null) { Debug.LogWarning("LookBack: put it on the Main Camera, and the Car must exist."); enabled = false; return; }

        var go = new GameObject("LookBackCamera");
        back = go.AddComponent<Camera>();
        back.CopyFrom(main);                      // same field of view, clipping, layers...
        back.enabled = false;

        // Same post-processing as the main camera (URP keeps it in a separate component)
        var src = main.GetUniversalAdditionalCameraData();
        var dst = back.GetUniversalAdditionalCameraData();
        if (src != null && dst != null)
        {
            dst.renderPostProcessing = src.renderPostProcessing;
            dst.antialiasing = src.antialiasing;
            dst.renderShadows = src.renderShadows;
        }
    }

    void LateUpdate()
    {
        if (back == null) return;
        var k = Keyboard.current;
        bool want = k != null && k[key].isPressed && !GameState.Paused && !FreeCamera.Active && !WorldMap.Active && !Cutscene.Active;

        if (want)
        {
            // Only the car's heading, so the view does not tilt and shake on bumps
            Vector3 fwd = car.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
            fwd.Normalize();

            Vector3 pos = car.position + fwd * ahead + Vector3.up * height;
            Vector3 target = car.position - fwd * lookBehind + Vector3.up * lookHeight;
            back.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(target - pos, Vector3.up));
            back.fieldOfView = main.fieldOfView;
        }

        if (want != Active)
        {
            Active = want;
            back.enabled = want;
            main.enabled = !want;                  // the chase camera keeps moving, it just isn't drawn
        }
    }

    void OnDisable()
    {
        if (main != null) main.enabled = true;
        if (back != null) back.enabled = false;
        Active = false;
    }
}
