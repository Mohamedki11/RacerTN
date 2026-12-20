using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Extra lights on a car's roof (the 4x4's roof pod). Press H to switch them on and off
/// while driving this car. Set Up Car adds and fills this for you.
/// </summary>
public class RoofSpotlights : MonoBehaviour
{
    [Tooltip("The lamp glass objects that glow when the lights are on.")]
    public GameObject[] lamps;
    [Tooltip("The real lights that light up the road.")]
    public Light[] beams;
    public bool startOn = false;
    [Tooltip("The key that switches them (only on the car you drive).")]
    public Key toggleKey = Key.H;

    bool on;
    CarInput input;

    void Start()
    {
        input = GetComponent<CarInput>();
        Set(startOn);
    }

    void Update()
    {
        var k = Keyboard.current;
        if (k == null || GameState.Paused || FreeCamera.Active) return;
        if (input == null || !input.enabled) return;          // only the car the player drives
        if (k[toggleKey].wasPressedThisFrame) Set(!on);
    }

    public void Set(bool value)
    {
        on = value;
        if (lamps != null) foreach (var l in lamps) if (l != null) l.SetActive(on);
        if (beams != null) foreach (var b in beams) if (b != null) b.enabled = on;
    }
}
