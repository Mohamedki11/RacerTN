using UnityEngine;

/// <summary>
/// A planned place, made by RacerTN > Place Planner. It is just a marker object in the scene
/// (children of the object called "Planned Points"). The order in the Hierarchy = the order of the list.
/// It does nothing in the game, so you can delete the "Planned Points" object before you release.
/// </summary>
public class PlannerPoint : MonoBehaviour
{
    [TextArea] public string note;
}
