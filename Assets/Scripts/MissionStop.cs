using UnityEngine;

/// <summary>
/// One stop of a mission (a place to drive to). Put it on an empty child object of a mission (a MissionPickup).
/// Stops are visited in the order they appear in the Hierarchy. The last one finishes the mission.
/// Place it by hand (just move it in the Scene view), or click "Find places..." in its Inspector to link it to a real place.
/// If the object has no marker of its own, a glowing disc and a light beam are made for it.
/// </summary>
public class MissionStop : MonoBehaviour
{
    [Tooltip("Name shown to the player. Leave empty to use the object's name.")]
    public string label = "";
    [Tooltip("How close (metres) you must get to count as arrived.")]
    public float radius = 10f;
    [Tooltip("Seconds added to the clock when you arrive here (ignored on the last stop).")]
    public float bonusSeconds = 0f;
    [Tooltip("Reaching this stop saves your progress: Retry then restarts from here (not from the pickup). Not used on the last stop.")]
    public bool isCheckpoint = false;
    [Tooltip("Lines played when you arrive.")]
    public MissionLine[] onArrive;

    [Header("Linked place (set by the 'Find places...' button, only used in the editor)")]
    public string placeName = "";

    [Header("Look")]
    [Tooltip("Make a disc and a light beam automatically if this object has no marker of its own.")]
    public bool autoVisual = true;
    public Color color = new Color(1f, 0.8f, 0.15f);

    GameObject visual;

    public string DisplayName => string.IsNullOrEmpty(label) ? name : label;

    void Awake()
    {
        if (!autoVisual || GetComponentInChildren<Renderer>(true) != null) return;

        visual = new GameObject("StopVisual");
        visual.transform.SetParent(transform, false);

        var disc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        disc.name = "Marker";
        Destroy(disc.GetComponent<Collider>());
        disc.transform.SetParent(visual.transform, false);
        disc.transform.localPosition = new Vector3(0f, 0.1f, 0f);
        disc.transform.localScale = new Vector3(radius, 0.1f, radius);
        Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
        if (sh == null) sh = Shader.Find("Sprites/Default");
        var mat = new Material(sh);
        mat.color = color;
        disc.GetComponent<Renderer>().sharedMaterial = mat;

        var beam = visual.AddComponent<MissionBeam>();
        beam.color = color;
        visual.SetActive(false);
    }

    /// <summary>Show or hide this stop's marker.</summary>
    public void SetVisible(bool on)
    {
        if (visual != null) visual.SetActive(on);
    }

    void OnDrawGizmos()
    {
        Gizmos.color = new Color(1f, 0.8f, 0.15f);
        Gizmos.DrawWireSphere(transform.position, radius);
        Gizmos.DrawLine(transform.position, transform.position + Vector3.up * 8f);
    }
}
