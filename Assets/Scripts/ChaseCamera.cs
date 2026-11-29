using UnityEngine;

// Chase camera that follows the car down and up hills, pulls in instead of going through the
// ground or walls, ignores small bumps, and backs off a little at speed.
public class ChaseCamera : MonoBehaviour
{
    [Header("Position")]
    [SerializeField] Transform target;
    [SerializeField] float distance = 7.5f;        // meters behind the car
    [SerializeField] float height = 2.8f;          // meters above the car
    [SerializeField] float lookAhead = 5f;         // looks at a point this far in front of the car
    [SerializeField] float lookHeight = 1.3f;
    [SerializeField] float speedPullBack = 2f;     // extra distance at high speed

    [Header("Smoothing")]
    [SerializeField] float headingSpeed = 2.5f;    // how fast the camera swings behind the car
    [SerializeField] float positionSpeed = 8f;
    [SerializeField] float verticalSpeed = 5f;     // slower up and down, so bumps don't shake the view
    [SerializeField] float rotationSpeed = 12f;

    [Header("Hills")]
    [SerializeField, Range(0f, 1f)] float slopeFollow = 0.7f;   // 0 = ignore hills, 1 = tilt fully with the road
    [SerializeField] float slopeSpeed = 2f;

    [Header("Obstacles")]
    [SerializeField] bool avoidObstacles = true;
    [SerializeField] LayerMask obstacleMask = ~0;
    [SerializeField] float collisionRadius = 0.3f;
    [SerializeField] float minDistance = 2.5f;     // never closer to the car than this
    [SerializeField] float groundClearance = 0.8f; // stays at least this high above the ground

    [Header("Field of view")]
    [SerializeField] float baseFov = 60f;
    [SerializeField] float maxFov = 78f;

    Rigidbody rb;
    Camera cam;
    Vector3 heading = Vector3.forward;
    float pitch;
    readonly RaycastHit[] hits = new RaycastHit[16];

    void Start()
    {
        cam = GetComponent<Camera>();
        if (target == null)
        {
            var car = FindFirstObjectByType<CarController>();
            if (car != null) target = car.transform;
        }
        if (target == null) return;

        rb = target.GetComponent<Rigidbody>();
        heading = Flat(target.forward, Vector3.forward);
        transform.position = target.position - heading * distance + Vector3.up * height;
        transform.rotation = Quaternion.LookRotation(target.position + Vector3.up * lookHeight - transform.position);
    }

    void LateUpdate()
    {
        if (target == null) return;
        float dt = Time.deltaTime;

        // Direction the camera swings behind: the car's, leaning towards the real travel direction at speed
        Vector3 carDir = Flat(target.forward, heading);
        Vector3 desired = carDir;
        if (rb != null && rb.linearVelocity.magnitude > 6f)
        {
            Vector3 velDir = Flat(rb.linearVelocity, carDir);
            if (Vector3.Dot(velDir, carDir) > 0.3f)        // moving forward, not reversing
                desired = Vector3.Slerp(carDir, velDir, 0.5f);
        }
        heading = Vector3.Slerp(heading, desired, 1f - Mathf.Exp(-headingSpeed * dt));
        heading = Flat(heading, carDir);

        // Tilt the camera with the hill: on a downhill the camera sits higher behind the car,
        // on an uphill lower, so it stays behind the car along the road instead of inside the slope.
        float carPitch = Mathf.Asin(Mathf.Clamp(target.forward.y, -1f, 1f)) * Mathf.Rad2Deg;   // + = nose up
        pitch = Mathf.Lerp(pitch, carPitch * slopeFollow, 1f - Mathf.Exp(-slopeSpeed * dt));
        Vector3 right = Vector3.Cross(Vector3.up, heading);
        Vector3 aim = Quaternion.AngleAxis(-pitch, right) * heading;

        float speed = rb != null ? rb.linearVelocity.magnitude : 0f;
        float speedT = Mathf.InverseLerp(0f, 50f, speed);
        float dist = distance + speedPullBack * speedT;

        Vector3 pivot = target.position + Vector3.up * lookHeight;
        Vector3 wanted = pivot - aim * dist + Vector3.up * height;

        // Follow: sideways quickly, up and down more slowly
        Vector3 p = transform.position;
        float k = 1f - Mathf.Exp(-positionSpeed * dt);
        float kv = 1f - Mathf.Exp(-verticalSpeed * dt);
        p.x = Mathf.Lerp(p.x, wanted.x, k);
        p.z = Mathf.Lerp(p.z, wanted.z, k);
        p.y = Mathf.Lerp(p.y, wanted.y, kv);

        if (avoidObstacles) p = AvoidObstacles(pivot, p);
        transform.position = p;

        Vector3 lookPoint = pivot + aim * lookAhead;
        Quaternion wantedRot = Quaternion.LookRotation(lookPoint - p, Vector3.up);
        transform.rotation = Quaternion.Slerp(transform.rotation, wantedRot, 1f - Mathf.Exp(-rotationSpeed * dt));

        if (cam != null && rb != null)   // wider view at high speed
            cam.fieldOfView = Mathf.Lerp(cam.fieldOfView, Mathf.Lerp(baseFov, maxFov, speedT), 3f * dt);
    }

    // Pulls the camera towards the car if something is between them, and keeps it above the ground
    Vector3 AvoidObstacles(Vector3 pivot, Vector3 p)
    {
        Vector3 dir = p - pivot;
        float len = dir.magnitude;
        if (len < 0.01f) return p;
        dir /= len;

        int count = Physics.SphereCastNonAlloc(pivot, collisionRadius, dir, hits, len, obstacleMask, QueryTriggerInteraction.Ignore);
        float allowed = len;
        for (int i = 0; i < count; i++)
        {
            RaycastHit h = hits[i];
            if (h.distance <= 0f) continue;                       // started inside something: ignore
            if (h.collider.transform.IsChildOf(target)) continue; // the car itself
            if (h.distance < allowed) allowed = h.distance;
        }
        if (allowed < len) p = pivot + dir * Mathf.Max(allowed, Mathf.Min(minDistance, len));

        count = Physics.RaycastNonAlloc(p + Vector3.up * 1f, Vector3.down, hits, 3f, obstacleMask, QueryTriggerInteraction.Ignore);
        float ground = float.MinValue;
        for (int i = 0; i < count; i++)
        {
            if (hits[i].collider.transform.IsChildOf(target)) continue;
            if (hits[i].point.y > ground) ground = hits[i].point.y;
        }
        if (ground > float.MinValue && p.y < ground + groundClearance) p.y = ground + groundClearance;
        return p;
    }

    static Vector3 Flat(Vector3 v, Vector3 fallback)
    {
        v.y = 0f;
        return v.sqrMagnitude > 0.0001f ? v.normalized : fallback;
    }
}
