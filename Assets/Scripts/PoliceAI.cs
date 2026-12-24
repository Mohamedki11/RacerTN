using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Drives a police car. It fills the same three inputs the player's keyboard does (Throttle, Steer, Brake).
/// It follows the real roads toward the target (using RouteGuide's road graph), slows for corners and
/// obstacles, reverses when stuck, and puts itself back on the road if it flips or stays stuck.
/// The police car prefab must NOT have CarInput, CarReset, CargoHealth or CrashFeedback.
/// </summary>
[RequireComponent(typeof(Rigidbody), typeof(CarController))]
public class PoliceAI : MonoBehaviour
{
    [Header("Driving")]
    [SerializeField] float maxSpeedKmh = 150f;
    [SerializeField] float cornerSpeedKmh = 35f;
    [SerializeField] float lookAheadMin = 8f;
    [SerializeField] float lookAheadPerMetreSecond = 0.5f;
    [Tooltip("Angle (degrees) to the next point that gives full steering.")]
    [SerializeField] float steerFullAngle = 35f;
    [SerializeField] float repathSeconds = 1f;
    [Tooltip("Closer than this to the target, it drives straight at it instead of following the roads.")]
    [SerializeField] float straightAtTargetDistance = 25f;
    [Tooltip("Seconds of being stuck (gas pressed, not moving) before it reverses.")]
    [SerializeField] float stuckSeconds = 1.2f;
    [Tooltip("This many reverse tries in a row, then it is put back on the road.")]
    [SerializeField] int reverseTries = 2;
    [Tooltip("Further than this (metres) from the nearest road for 'Off Road Seconds' = put back on the road.")]
    [SerializeField] float offRoadDistance = 7f;
    [SerializeField] float offRoadSeconds = 2f;

    [Header("Attitude")]
    [Tooltip("0 = polite, 0.5 = normal, 1 = angry: later braking, faster corners, harder hits.")]
    [Range(0f, 1f)] [SerializeField] float aggression = 0.7f;
    [Tooltip("Extra push (m/s per second) while they are 30 to 150 m behind you. 0 = none, 4 = strong, 8 = crazy. " +
             "It fades out further away, so a big lead is still an escape.")]
    [Range(0f, 10f)] [SerializeField] float catchUp = 4f;

    [Tooltip("They leave the road and cut across open ground when the player is closer than this (metres), nothing is in the way " +
             "and the road is a long way around. 0 = always follow the roads.")]
    [SerializeField] float shortcutDistance = 120f;
    [SerializeField] float shortcutSpeedKmh = 110f;

    /// <summary>1 = normal. The mission can make cops faster (1.15) or slower (0.85).</summary>
    public float SpeedMultiplier { get; set; } = 1f;

    public Transform Target { get; set; }
    public bool Chasing { get; set; }

    Rigidbody rb;
    CarController car;
    readonly List<Vector2> path = new List<Vector2>();
    readonly RaycastHit[] hits = new RaycastHit[16];
    bool hasPath, reversing;
    float repathTimer, stuckTimer, reverseTimer, flipTimer, offRoadTimer, offRoadCheck;
    int stuckCount;

    readonly List<float> along = new List<float>();     // metres from the start of the path to each of its points
    WheelCollider[] wheels;
    Rigidbody targetBody;
    float push;                                         // extra acceleration, used in FixedUpdate
    bool shortcut;                                      // cutting across open ground right now
    float shortcutCheck;
    float side;                                         // each cop comes from its own side

    void Awake()
    {
        rb = GetComponent<Rigidbody>();
        wheels = GetComponentsInChildren<WheelCollider>();
        side = Random.value < 0.5f ? -1f : 1f;
        car = GetComponent<CarController>();
        repathTimer = Random.value * repathSeconds;     // cars do not all recalculate on the same frame
    }

    void FixedUpdate()
    {
        if (push <= 0f) return;
        foreach (var w in wheels)
            if (w != null && w.isGrounded)              // only with the wheels on the road
            {
                rb.AddForce(transform.forward * push, ForceMode.Acceleration);
                return;
            }
    }

    void Update()
    {
        push = 0f;
        if (GameState.Paused)
        {
            car.Throttle = 0f; car.Steer = 0f; car.Brake = 0f;
            return;
        }
        if (!Chasing || Target == null)
        {
            car.Throttle = 0f; car.Steer = 0f; car.Brake = 1f;      // stop
            return;
        }

        Vector3 pos = transform.position;
        Vector3 fwd = transform.forward;
        fwd.y = 0f;
        fwd.Normalize();
        float speed = Vector3.Dot(rb.linearVelocity, transform.forward) * 3.6f;   // km/h, negative = reversing

        // Find the way along the roads once per second
        repathTimer -= Time.deltaTime;
        if (repathTimer <= 0f)
        {
            repathTimer = repathSeconds;
            hasPath = RouteGuide.Instance != null && RouteGuide.Instance.GetRoute(pos, Target.position, path);
            MeasurePath();
        }

        if (targetBody == null) targetBody = Target.GetComponentInParent<Rigidbody>();
        Vector3 targetVel = targetBody != null ? targetBody.linearVelocity : Vector3.zero;
        float targetKmh = targetVel.magnitude * 3.6f;
        Vector3 toTarget = Target.position - pos; toTarget.y = 0f;
        float gap = toTarget.magnitude;
        float topSpeed = maxSpeedKmh * SpeedMultiplier;

        Vector3 aim;
        float targetSpeed;
        bool attack = gap < straightAtTargetDistance && !WallBetween(pos, Target.position);

        // The road is a long way around but the ground between us is open: go straight across
        shortcutCheck -= Time.deltaTime;
        if (shortcutCheck <= 0f)
        {
            shortcutCheck = 0.4f;
            float byRoad = hasPath && along.Count > 1 ? along[along.Count - 1] - WhereOnPath(pos) : float.MaxValue;
            shortcut = !attack && gap < shortcutDistance && byRoad > gap * (shortcut ? 1.15f : 1.4f) && OpenGround(pos, Target.position);
        }

        if (shortcut && !attack)
        {
            aim = Target.position + targetVel * Mathf.Clamp(gap / 40f, 0.2f, 1.2f);
            targetSpeed = Mathf.Min(topSpeed, shortcutSpeedKmh);
        }
        else if (attack || !hasPath || path.Count < 2)
        {
            // Close: go for the place where the player will be, from this cop's own side
            float ahead = Mathf.Clamp(gap / 25f, 0.1f, 0.8f);
            aim = Target.position + targetVel * ahead + Target.right * side * Mathf.Clamp(gap * 0.12f, 0f, 2f);
            targetSpeed = Mathf.Min(topSpeed, targetKmh + Mathf.Lerp(15f, 45f, aggression));
            if (targetKmh < 12f && gap < 9f) targetSpeed = 6f;             // the player has stopped: box him in, don't bounce off him
        }
        else
        {
            float here = WhereOnPath(pos);
            aim = PointOnPath(here + lookAheadMin + Mathf.Max(0f, speed / 3.6f) * lookAheadPerMetreSecond, pos.y);
            targetSpeed = Mathf.Min(topSpeed, CornerSpeed(here, Mathf.Max(0f, speed) / 3.6f));
        }

        // Steering: turn toward the aim point
        Vector3 toAim = aim - pos; toAim.y = 0f;
        float angle = Vector3.SignedAngle(fwd, toAim, Vector3.up);        // positive = target is on the right
        float steer = Mathf.Clamp(angle / steerFullAngle, -1f, 1f);

        // Pointing the wrong way: slow down enough to turn around
        targetSpeed = Mathf.Min(targetSpeed, Mathf.Lerp(topSpeed, cornerSpeedKmh, Mathf.InverseLerp(35f, 90f, Mathf.Abs(angle))));

        // Something solid in the way: only as slow as the distance needs
        float free = FreeDistance(pos, toAim, speed);
        if (free < float.MaxValue) targetSpeed = Mathf.Min(targetSpeed, Mathf.Max(20f, Mathf.Sqrt(2f * BrakePower * Mathf.Max(0f, free - 4f)) * 3.6f));

        // Extra push: the mission's speed multiplier, and catching up when far behind (fades out again beyond 150 m)
        if (targetSpeed > speed + 3f && Mathf.Abs(steer) < 0.5f && !reversing)
        {
            float behind = Mathf.InverseLerp(30f, 80f, gap) * Mathf.InverseLerp(200f, 150f, gap);
            push = Mathf.Max(0f, SpeedMultiplier - 1f) * 8f + catchUp * behind;
        }

        float throttle = Mathf.Clamp((targetSpeed - speed) / 12f, -1f, 1f);   // negative = brake
        if (speed < 5f && targetSpeed > 5f) throttle = 1f;

        // Stuck: pushing the gas but not moving -> reverse for a moment; stuck again and again -> put back on the road
        if (!reversing)
        {
            if (Mathf.Abs(speed) < 3f && throttle > 0.3f) stuckTimer += Time.deltaTime; else stuckTimer = 0f;
            if (speed > 15f) stuckCount = 0;
            if (stuckTimer > stuckSeconds)
            {
                stuckTimer = 0f;
                stuckCount++;
                if (stuckCount >= reverseTries) { Recover(); stuckCount = 0; }
                else { reversing = true; reverseTimer = 1.3f; }
            }
        }
        if (reversing)
        {
            reverseTimer -= Time.deltaTime;
            throttle = -1f;
            steer = -steer;
            if (reverseTimer <= 0f) reversing = false;
        }

        // Left the road (on a slope, in a garden...) and not close to the target: put it back on the road
        offRoadCheck -= Time.deltaTime;
        if (offRoadCheck <= 0f)
        {
            offRoadCheck = 0.5f;
            Vector3 rp;
            bool far = Vector2.Distance(new Vector2(pos.x, pos.z), new Vector2(Target.position.x, Target.position.z)) > straightAtTargetDistance;
            if (far && !shortcut && RouteGuide.Instance != null && RouteGuide.Instance.NearestRoadPoint(pos, out rp))
            {
                Vector2 d = new Vector2(pos.x - rp.x, pos.z - rp.z);
                offRoadTimer = d.magnitude > offRoadDistance ? offRoadTimer + 0.5f : 0f;
                if (offRoadTimer >= offRoadSeconds) { Recover(); offRoadTimer = 0f; }
            }
            else offRoadTimer = 0f;
        }

        // Flipped over
        if (Vector3.Dot(transform.up, Vector3.up) < 0.3f)
        {
            flipTimer += Time.deltaTime;
            if (flipTimer > 2f) { Recover(); flipTimer = 0f; }
        }
        else flipTimer = 0f;

        car.Throttle = throttle;
        car.Steer = steer;
        car.Brake = 0f;
    }

    // ---------------------------------------------------------------- reading the road ahead

    const float BrakePower = 7.5f;          // m/s per second the cops count on when braking for a corner

    void MeasurePath()
    {
        along.Clear();
        float d = 0f;
        for (int i = 0; i < path.Count; i++)
        {
            if (i > 0) d += Vector2.Distance(path[i - 1], path[i]);
            along.Add(d);
        }
    }

    // How far along the path the car is now (metres)
    float WhereOnPath(Vector3 pos)
    {
        Vector2 p = new Vector2(pos.x, pos.z);
        float best = float.MaxValue, result = 0f;
        for (int i = 1; i < path.Count && along[i - 1] < 150f; i++)
        {
            Vector2 a = path[i - 1], ab = path[i] - a;
            float len2 = ab.sqrMagnitude;
            float t = len2 > 0.001f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / len2) : 0f;
            float d = (a + ab * t - p).sqrMagnitude;
            if (d < best) { best = d; result = along[i - 1] + Mathf.Sqrt(len2) * t; }
        }
        return result;
    }

    Vector2 OnPath(float metres)
    {
        if (metres <= 0f) return path[0];
        for (int i = 1; i < path.Count; i++)
            if (along[i] >= metres) return Vector2.Lerp(path[i - 1], path[i], Mathf.InverseLerp(along[i - 1], along[i], metres));
        return path[path.Count - 1];
    }

    Vector3 PointOnPath(float metres, float height)
    {
        Vector2 p = OnPath(metres);
        return new Vector3(p.x, height, p.y);
    }

    // The fastest speed (km/h) that still lets the car brake in time for every corner ahead
    float CornerSpeed(float here, float speedMs)
    {
        const float step = 8f, roadRoom = 3f;
        float sideways = Mathf.Lerp(8.5f, 11.5f, aggression);              // m/s2 the tyres may use in a corner
        float see = Mathf.Min(160f, 25f + speedMs * speedMs / (2f * BrakePower));
        float end = along[along.Count - 1];
        float fastest = float.MaxValue;
        for (float d = 0f; d < see && here + d + step < end; d += step * 0.5f)
        {
            Vector2 a = OnPath(here + d - step), b = OnPath(here + d), c = OnPath(here + d + step);
            float turn = Vector2.Angle(b - a, c - b) * Mathf.Deg2Rad;
            if (turn < 0.05f) continue;
            // radius of the bend, plus what the car gains by using the width of the road
            float radius = step / turn + Mathf.Min(25f, roadRoom / (1f - Mathf.Cos(turn * 0.5f)));
            float corner = Mathf.Max(cornerSpeedKmh / 3.6f, Mathf.Sqrt(sideways * radius));
            fastest = Mathf.Min(fastest, Mathf.Sqrt(corner * corner + 2f * BrakePower * Mathf.Max(0f, d - 4f)));
        }
        return fastest == float.MaxValue ? fastest : fastest * 3.6f;
    }

    // Is there a wall between this car and the player?
    bool WallBetween(Vector3 from, Vector3 to)
    {
        from.y += 1f; to.y += 1f;
        int n = Physics.RaycastNonAlloc(from, to - from, hits, Vector3.Distance(from, to), ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++) if (Solid(hits[i])) return true;
        return false;
    }

    // Can a car drive straight from here to there? Looks at the ground every few metres: no buildings, no steep steps,
    // no water, and no trees or walls in between.
    bool OpenGround(Vector3 from, Vector3 to)
    {
        const float step = 5f, steepest = 0.45f, seaHeight = 0.6f;
        Vector3 flat = to - from; flat.y = 0f;
        float length = flat.magnitude;
        int count = Mathf.Max(1, Mathf.CeilToInt(length / step));
        float top = Mathf.Max(from.y, to.y) + 60f;
        Vector3 last = from;
        for (int i = 1; i < count; i++)                                    // the last piece is the player himself
        {
            Vector3 p = from + flat * (i / (float)count);
            RaycastHit h;
            if (!Physics.Raycast(new Vector3(p.x, top, p.z), Vector3.down, out h, 200f, ~0, QueryTriggerInteraction.Ignore)) return false;
            if (h.collider.attachedRigidbody != null) { last = new Vector3(p.x, last.y, p.z); continue; }      // a car on the way
            if (h.point.y < seaHeight) return false;
            if (i > 1 && Mathf.Abs(h.point.y - last.y) > length / count * steepest) return false;              // a roof, a wall or a cliff
            if (i > 1)
            {
                Vector3 a = last + Vector3.up * 1.3f, b = h.point + Vector3.up * 1.3f, d = b - a;
                int n = Physics.SphereCastNonAlloc(a, 0.9f, d.normalized, hits, d.magnitude, ~0, QueryTriggerInteraction.Ignore);
                for (int k = 0; k < n; k++) if (Solid(hits[k])) return false;                                   // a tree, a pole
            }
            last = h.point;
        }
        return true;
    }

    // Metres to the first solid thing on the way to the aim point (MaxValue = free)
    float FreeDistance(Vector3 pos, Vector3 toAim, float speedKmh)
    {
        float dist = Mathf.Min(toAim.magnitude, 8f + Mathf.Max(0f, speedKmh) * 0.15f);
        float free = float.MaxValue;
        int n = Physics.SphereCastNonAlloc(pos + Vector3.up * 0.9f, 0.6f, toAim.normalized, hits, dist, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++) if (Solid(hits[i])) free = Mathf.Min(free, hits[i].distance);
        return free;
    }

    // Walls, trees, poles: yes. The ground, a road going uphill, and other cars: no.
    bool Solid(RaycastHit h)
    {
        if (h.collider is TerrainCollider) return false;
        if (h.collider.attachedRigidbody != null) return false;
        if (h.distance <= 0f) return false;                                // already touching it
        return h.normal.y < 0.6f;
    }

    /// <summary>Puts the car back on the nearest road, facing the target.</summary>
    void Recover()
    {
        Vector3 p = transform.position;
        if (RouteGuide.Instance != null) RouteGuide.Instance.NearestRoadPoint(p, out p);
        Vector3 dir = Target != null ? Target.position - p : transform.forward;
        dir.y = 0f;
        float yaw = dir.sqrMagnitude > 0.01f ? Quaternion.LookRotation(dir).eulerAngles.y : transform.eulerAngles.y;
        Place(p, yaw);
    }

    /// <summary>Places the car on the ground under 'position', facing 'yaw' degrees, upright and stopped.</summary>
    public void Place(Vector3 position, float yaw)
    {
        if (rb == null) rb = GetComponent<Rigidbody>();
        // Ground height: the terrain here, then the road surface just above it.
        // (A ray from the sky would land on roofs and tree tops and leave the car in the air.)
        float terrainY = position.y;
        bool haveTerrain = false;
        foreach (var t in Terrain.activeTerrains)
        {
            Vector3 tp = t.transform.position;
            Vector3 ts = t.terrainData.size;
            if (position.x >= tp.x && position.x <= tp.x + ts.x && position.z >= tp.z && position.z <= tp.z + ts.z)
            {
                terrainY = t.SampleHeight(new Vector3(position.x, 0f, position.z)) + tp.y;
                haveTerrain = true;
                break;
            }
        }
        Vector3 ground = new Vector3(position.x, terrainY, position.z);
        if (haveTerrain)
        {
            var all = Physics.RaycastAll(new Vector3(position.x, terrainY + 3f, position.z), Vector3.down, 6f, ~0, QueryTriggerInteraction.Ignore);
            float bestY = float.MinValue;
            foreach (var h in all)
            {
                if (h.collider.attachedRigidbody != null) continue;      // other cars
                if (h.normal.y < 0.6f) continue;                         // walls, not floors
                if (h.point.y > bestY) { bestY = h.point.y; ground = h.point; }
            }
        }
        else
        {
            var all = Physics.RaycastAll(new Vector3(position.x, position.y + 6f, position.z), Vector3.down, 40f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            foreach (var h in all)
            {
                if (h.collider.attachedRigidbody != null) continue;
                if (h.distance < best) { best = h.distance; ground = h.point; }
            }
        }

        Vector3 pos = ground + Vector3.up * 0.8f;
        Quaternion rot = Quaternion.Euler(0f, yaw, 0f);
        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
        rb.position = pos;
        rb.rotation = rot;
        transform.SetPositionAndRotation(pos, rot);
        Physics.SyncTransforms();
        reversing = false;
        stuckTimer = 0f;
    }
}
