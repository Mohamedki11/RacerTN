using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Free camera for looking around the map, placing mission spots and taking screenshots. Put on the Main Camera.
/// Made to work without a mouse. Keys are the PLACE on the keyboard, written for AZERTY:
///   F            free camera on / off (starts where the game camera is)
///   Z / S        forward / back                Q / D      slide left / right
///   arrows left/right  turn                    arrows up/down  look up / down
///   E / A        go up / down (Space / Ctrl too)
///   Shift        fast        Alt   slow (for precise placing)        R   look straight ahead (level)
///   + / -        change speed (trackpad scroll or mouse wheel too)
///   Hold right click and move: look around (optional)
///   G            drop the car on the ground under the camera and go back to driving
///   K            save this spot (the ground under the camera) for "RacerTN > Car Spot > Move Selected To Saved Spot"
/// While it is on, the car gets no input. The chase camera is switched off and comes back on exit.
/// </summary>
public class FreeCamera : MonoBehaviour
{
    /// <summary>True while the free camera is flying. CarInput reads this.</summary>
    public static bool Active { get; private set; }

    [SerializeField] Key toggleKey = Key.F;
    [SerializeField] float speed = 20f;
    [SerializeField] float fastMultiplier = 4f;
    [SerializeField] float slowMultiplier = 0.25f;
    [Tooltip("How fast the arrow keys turn the view (degrees per second).")]
    [SerializeField] float turnSpeed = 90f;
    [SerializeField] float lookSensitivity = 0.12f;

    readonly List<MonoBehaviour> switchedOff = new List<MonoBehaviour>();
    float yaw, pitch;
    float turnVel, pitchVel;          // smooth start/stop of the arrow keys
    Vector3 moveVel;                  // smooth start/stop of flying
    string toast; float toastTime;

    void OnDestroy() => Active = false;

    void Update()
    {
        var k = Keyboard.current;
        var m = Mouse.current;
        if (k == null) return;

        if (k[toggleKey].wasPressedThisFrame && !GameState.Paused)
        {
            if (Active) Exit(); else Enter();
        }
        if (!Active || GameState.Paused) return;

        float dt = Time.unscaledDeltaTime;
        bool fast = k.leftShiftKey.isPressed || k.rightShiftKey.isPressed;
        bool slow = k.leftAltKey.isPressed || k.rightAltKey.isPressed;
        float boost = fast ? fastMultiplier : (slow ? slowMultiplier : 1f);

        // Turn and look with the arrow keys (eased, so it doesn't jerk)
        float turnIn = (k.rightArrowKey.isPressed ? 1f : 0f) - (k.leftArrowKey.isPressed ? 1f : 0f);
        float pitchIn = (k.downArrowKey.isPressed ? 1f : 0f) - (k.upArrowKey.isPressed ? 1f : 0f);
        float turnBoost = fast ? 1.8f : (slow ? 0.4f : 1f);
        turnVel = Mathf.MoveTowards(turnVel, turnIn * turnSpeed * turnBoost, turnSpeed * 6f * dt);
        pitchVel = Mathf.MoveTowards(pitchVel, pitchIn * turnSpeed * 0.7f * turnBoost, turnSpeed * 6f * dt);
        yaw += turnVel * dt;
        pitch = Mathf.Clamp(pitch + pitchVel * dt, -89f, 89f);
        if (k.rKey.wasPressedThisFrame) pitch = 0f;

        // Optional: hold right click (trackpad: two-finger click) and move to look
        bool looking = m != null && m.rightButton.isPressed;
        Cursor.lockState = looking ? CursorLockMode.Locked : CursorLockMode.None;
        if (looking)
        {
            Vector2 d = m.delta.ReadValue();
            yaw += d.x * lookSensitivity;
            pitch = Mathf.Clamp(pitch - d.y * lookSensitivity, -89f, 89f);
        }
        transform.rotation = Quaternion.Euler(pitch, yaw, 0f);

        // Speed: + / - keys, mouse wheel or trackpad scroll
        if (k.numpadPlusKey.isPressed || k.equalsKey.isPressed) speed = Mathf.Clamp(speed * (1f + 1.2f * dt), 1f, 500f);
        if (k.numpadMinusKey.isPressed || k.minusKey.isPressed) speed = Mathf.Clamp(speed / (1f + 1.2f * dt), 1f, 500f);
        if (m != null)
        {
            float wheel = m.scroll.ReadValue().y;
            if (Mathf.Abs(wheel) > 0.01f)
            {
                // a mouse wheel notch is big (about 120), a trackpad sends many small values
                float steps = Mathf.Abs(wheel) >= 1f ? Mathf.Clamp(wheel / 120f, -1f, 1f) : wheel * 0.05f;
                if (Mathf.Abs(wheel) >= 1f && Mathf.Abs(steps) < 0.1f) steps = Mathf.Sign(wheel) * 0.1f;
                speed = Mathf.Clamp(speed * Mathf.Pow(1.15f, steps), 1f, 500f);
            }
        }

        // Fly: Z Q S D (= W A S D on a QWERTY keyboard, same keys), E / A up and down
        Vector3 move = Vector3.zero;
        if (k.wKey.isPressed) move += Vector3.forward;   // Z on AZERTY
        if (k.sKey.isPressed) move += Vector3.back;
        if (k.dKey.isPressed) move += Vector3.right;
        if (k.aKey.isPressed) move += Vector3.left;      // Q on AZERTY
        // forward/back follow the flat direction you face, so looking down doesn't dive you into the ground
        Quaternion flat = Quaternion.Euler(0f, yaw, 0f);
        Vector3 want = flat * move.normalized;
        if (k.eKey.isPressed || k.spaceKey.isPressed) want += Vector3.up;
        if (k.qKey.isPressed || k.leftCtrlKey.isPressed) want += Vector3.down;   // A on AZERTY
        want *= speed * boost;
        moveVel = Vector3.MoveTowards(moveVel, want, Mathf.Max(speed * boost, 10f) * 5f * dt);
        transform.position += moveVel * dt;

        // Drop the car here
        if (k.gKey.wasPressedThisFrame)
        {
            var car = PlayerCar.Find();
            var reset = car != null ? car.GetComponent<CarReset>() : null;
            if (reset != null)
            {
                reset.TeleportTo(transform.position, yaw, true);
                Exit();
            }
        }

        // Save the spot under the camera for the editor tool
        if (k.kKey.wasPressedThisFrame) SaveSpot();
    }

    void SaveSpot()
    {
        Vector3 p = transform.position;
        if (Physics.Raycast(p, Vector3.down, out RaycastHit hit, 2000f, ~0, QueryTriggerInteraction.Ignore)) p = hit.point;
        else if (Terrain.activeTerrain != null) p.y = Terrain.activeTerrain.SampleHeight(p) + Terrain.activeTerrain.transform.position.y;
#if UNITY_EDITOR
        UnityEditor.EditorPrefs.SetFloat("RacerTN_SpotX", p.x);
        UnityEditor.EditorPrefs.SetFloat("RacerTN_SpotY", p.y);
        UnityEditor.EditorPrefs.SetFloat("RacerTN_SpotZ", p.z);
        UnityEditor.EditorPrefs.SetFloat("RacerTN_SpotYaw", yaw);
        UnityEditor.EditorPrefs.SetBool("RacerTN_SpotHas", true);
        toast = "Spot saved! Stop Play, select the object, Ctrl+Shift+L";
#else
        toast = "Saving spots only works in the Unity editor";
#endif
        toastTime = 3f;
        Debug.Log($"Free cam: spot saved at ({p.x:F1}, {p.y:F1}, {p.z:F1}), facing {yaw:F0}.");
    }

    void Enter()
    {
        Active = true;
        Vector3 e = transform.eulerAngles;
        yaw = e.y;
        pitch = e.x > 180f ? e.x - 360f : e.x;
        turnVel = pitchVel = 0f;
        moveVel = Vector3.zero;

        // Stop the camera scripts that would fight us (they come back on exit)
        switchedOff.Clear();
        var chase = GetComponent<ChaseCamera>();
        if (chase != null && chase.enabled) { chase.enabled = false; switchedOff.Add(chase); }
        var shake = GetComponent<CameraShake>();
        if (shake != null && shake.enabled) { shake.enabled = false; switchedOff.Add(shake); }
    }

    void Exit()
    {
        Active = false;
        foreach (var c in switchedOff) if (c != null) c.enabled = true;
        switchedOff.Clear();
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = GameState.Paused;
    }

    void OnGUI()
    {
        if (!Active) return;
        GUI.depth = -6;
        Vector2 screen = GuiKit.Begin();
        GuiKit.Text(new Rect(30, screen.y - 96, 1800, 32),
                    "FREE CAM   Z Q S D move   arrows turn / look   E A up, down   Shift fast   Alt slow   + - speed (" +
                    Mathf.RoundToInt(speed) + ")",
                    22, Color.white, TextAnchor.MiddleLeft);
        GuiKit.Text(new Rect(30, screen.y - 62, 1800, 32),
                    "R look level   right click + move: look   K save spot   G drop car here   F exit",
                    22, Color.white, TextAnchor.MiddleLeft);
        if (toastTime > 0f)
        {
            toastTime -= Time.unscaledDeltaTime;
            GuiKit.Text(new Rect(30, screen.y - 140, 1800, 36), toast, 26, new Color(1f, 0.85f, 0.3f), TextAnchor.MiddleLeft);
        }
        GuiKit.End();
    }
}
