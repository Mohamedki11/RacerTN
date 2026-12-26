using UnityEngine;

/// <summary>
/// Makes the boats of the harbour move gently on the water: a little up and down, a little to the sides.
/// Every boat has its own rhythm. Only runs when the camera is near, so it costs almost nothing.
/// The Harbour Maker (RacerTN menu) puts this on the "Harbour Boats" object.
/// </summary>
public class HarbourBoats : MonoBehaviour
{
    [SerializeField] float height = 0.07f;        // metres up and down
    [SerializeField] float roll = 2.2f;           // degrees to the sides
    [SerializeField] float seconds = 4f;          // time for one movement
    [SerializeField] float onlyCloserThan = 400f;

    Transform[] boats;
    Vector3[] places;
    Quaternion[] directions;

    void Start()
    {
        int n = transform.childCount;
        boats = new Transform[n];
        places = new Vector3[n];
        directions = new Quaternion[n];
        for (int i = 0; i < n; i++)
        {
            boats[i] = transform.GetChild(i);
            places[i] = boats[i].position;
            directions[i] = boats[i].rotation;
        }
    }

    void Update()
    {
        if (Camera.main == null) return;
        Vector3 eye = Camera.main.transform.position;
        for (int i = 0; i < boats.Length; i++)
        {
            if ((places[i] - eye).sqrMagnitude > onlyCloserThan * onlyCloserThan) continue;
            float t = Time.time * 2f * Mathf.PI / seconds + i * 1.7f;                  // i * 1.7: not all together
            boats[i].position = places[i] + Vector3.up * (Mathf.Sin(t) * height);
            boats[i].rotation = directions[i] * Quaternion.Euler(Mathf.Sin(t * 0.8f) * roll * 0.4f, 0f, Mathf.Sin(t * 0.6f + 1f) * roll);
        }
    }
}
