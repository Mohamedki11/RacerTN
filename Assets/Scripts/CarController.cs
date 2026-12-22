using System.Collections.Generic;
using UnityEngine;

// Wheel-collider car with: a top speed and engine power that fades with speed, steering that
// gets smaller as you go faster, suspension tuned from the car's mass, anti-roll bars,
// downforce, a side-grip assist (less sliding) and a limit on how hard a small bump can
// throw the car upward.
public class CarController : MonoBehaviour
{
    [System.Serializable]
    public class Wheel
    {
        public WheelCollider collider;
        public Transform visual;   // the "Visual" child
        public bool steering;
        public bool powered;
    }

    [Header("Wheels")]
    [SerializeField] Wheel[] wheels;
    [SerializeField] Transform centerOfMass;

    [Header("Engine")]
    [SerializeField] float motorTorque = 2000f;     // per powered wheel
    [SerializeField] float brakeTorque = 3500f;
    [SerializeField] float topSpeedKmh = 220f;
    [SerializeField] float reverseSpeedKmh = 40f;

    [Header("Steering")]
    [SerializeField] float maxSteerAngle = 30f;
    [SerializeField] float steerFalloffKmh = 90f;   // at this speed the steering angle is halved
    [SerializeField] float steerSpeed = 3.5f;       // how fast the wheel turns toward the key
    [SerializeField] float steerReturnSpeed = 7f;   // how fast it centers when you let go

    [Header("Suspension and grip (applied when the game starts)")]
    [SerializeField] bool applyTuning = true;
    [SerializeField] float mass = 1300f;
    [SerializeField] float suspensionDistance = 0.25f;
    [SerializeField] float suspensionFrequency = 2f;   // Hz. Higher = stiffer. Try 1.5 to 2.5
    [SerializeField] float suspensionDamping = 0.5f;   // 0.3 bouncy ... 0.8 stiff and dead
    [SerializeField] float forwardStiffness = 1.5f;
    [SerializeField] float sidewaysStiffness = 2f;     // more = more grip in corners
    [SerializeField] float antiRoll = 6000f;           // stops body roll and flipping

    [Header("Body collider")]
    [Tooltip("The car's box collider must not hang lower than the wheels' axles, or the belly scrapes on bumps and the car gets stuck. " +
             "When the game starts, the bottom of the box is lifted to (wheel radius + this many metres).")]
    [SerializeField] bool liftBodyCollider = true;
    [SerializeField] float bodyClearance = 0.12f;

    [Header("Weight feel (centre of mass and inertia)")]
    [Tooltip("Put the centre of mass low, near the axle height (a low centre of mass is what stops a car from flipping). " +
             "Untick to use the 'Center Of Mass' object instead.")]
    [SerializeField] bool lowCenterOfMass = true;
    [Tooltip("Height of the centre of mass in wheel radii above the road. 1 = at axle height. 0.7 = lower (very stable). 1.3 = higher (more roll).")]
    [SerializeField] float centerOfMassHeight = 1f;
    [Tooltip("How hard it is to tip the car forward/back and sideways. 1 = like a hollow box, 1.5 to 2.5 = feels like a real, heavy car.")]
    [SerializeField] float inertiaScale = 2f;

    [Header("Stability")]
    [SerializeField] float downforce = 1.5f;           // pushes the car down harder the faster it goes
    [SerializeField] float sideGrip = 1.5f;            // kills sliding sideways. 0 = off
    [SerializeField] float maxBounceSpeed = 1.5f;      // m/s a bump may throw the car upward. Lower = fewer jumps

    // Set by CarInput now, and by AI later
    public float Throttle;
    public float Steer;
    public float Brake;

    /// <summary>Speed cap in km/h for story moments (0 = no limit). Set by the mission runner.</summary>
    public float SpeedLimitKmh;

    /// <summary>For the speedometer.</summary>
    public float TopSpeedKmh => topSpeedKmh;
    public float SpeedKmh => rb != null ? rb.linearVelocity.magnitude * 3.6f : 0f;

    Rigidbody rb;
    float smoothedSteer;
    readonly List<WheelCollider[]> axles = new List<WheelCollider[]>();   // left/right pairs for the anti-roll bar

    void Awake()
    {
        rb = GetComponent<Rigidbody>();
        if (applyTuning)
        {
            rb.mass = mass;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            ApplyWheelTuning();
        }
        if (liftBodyCollider) LiftBodyCollider();
        ReportColliders();
        if (lowCenterOfMass) SetLowCenterOfMass();
        else if (centerOfMass != null) rb.centerOfMass = centerOfMass.localPosition;
        if (inertiaScale > 1.001f)
        {
            // Pitch and roll inertia (x, z): a box collider that is small and light gives a car that tips like a toy
            rb.ResetInertiaTensor();                       // recompute from the (lifted) box first
            Vector3 t = rb.inertiaTensor;
            rb.inertiaTensor = new Vector3(t.x * inertiaScale, t.y, t.z * inertiaScale);
        }
        FindAxles();
    }

    // The body box of the new cars starts only ~13 cm above the road. On a bumpy road, a crest or a dip then
    // catches the belly (or the bumpers) and the car sits on the box with its wheels barely touching.
    // This lifts the bottom of the box above the axle height; the top stays where it is.
    void LiftBodyCollider()
    {
        var box = GetComponent<BoxCollider>();
        if (box == null || wheels == null || wheels.Length == 0 || wheels[0].collider == null) return;
        float want = wheels[0].collider.radius + bodyClearance;      // the car's origin is at road level
        Vector3 c = box.center, size = box.size;
        float bottom = c.y - size.y * 0.5f, top = c.y + size.y * 0.5f;
        if (bottom >= want) return;
        size.y = top - want;
        c.y = want + size.y * 0.5f;
        box.size = size;
        box.center = c;
        Debug.Log("CarController (" + name + "): body box lifted from " + bottom.ToString("0.00") + " m to " + want.ToString("0.00") + " m above the road.");
    }

    // Low centre of mass: in the middle between the axles, at axle height (instead of in the middle of the body box)
    void SetLowCenterOfMass()
    {
        if (wheels == null || wheels.Length == 0 || wheels[0].collider == null) return;
        float zSum = 0f; int n = 0;
        foreach (var w in wheels)
        {
            if (w.collider == null) continue;
            zSum += transform.InverseTransformPoint(w.collider.transform.position).z;
            n++;
        }
        float z = n > 0 ? zSum / n : 0f;
        rb.centerOfMass = new Vector3(0f, wheels[0].collider.radius * centerOfMassHeight, z);
    }

    // Debug help: one Console line that lists every collider on the car (leftovers from an old model would show here)
    void ReportColliders()
    {
        var sb = new System.Text.StringBuilder("CarController (" + name + ") colliders: ");
        foreach (var c in GetComponentsInChildren<Collider>(true))
        {
            if (c is WheelCollider) continue;
            sb.Append(c.name).Append(" [").Append(c.GetType().Name).Append(c.enabled && c.gameObject.activeInHierarchy ? "" : ", OFF")
              .Append(c.isTrigger ? ", trigger" : "").Append("]; ");
        }
        Debug.Log(sb.ToString());
    }

    void ApplyWheelTuning()
    {
        if (wheels == null || wheels.Length == 0) return;
        float sprung = rb.mass / wheels.Length;
        float w = 2f * Mathf.PI * suspensionFrequency;
        float spring = sprung * w * w;
        float damper = 2f * suspensionDamping * Mathf.Sqrt(spring * sprung);

        foreach (var wh in wheels)
        {
            WheelCollider c = wh.collider;
            if (c == null) continue;
            c.suspensionDistance = suspensionDistance;
            JointSpring js = c.suspensionSpring;
            js.spring = spring;
            js.damper = damper;
            js.targetPosition = 0.5f;
            c.suspensionSpring = js;
            c.forceAppPointDistance = 0f;

            WheelFrictionCurve f = c.forwardFriction;
            f.stiffness = forwardStiffness;
            c.forwardFriction = f;
            WheelFrictionCurve s = c.sidewaysFriction;
            s.stiffness = sidewaysStiffness;
            c.sidewaysFriction = s;
        }
    }

    // Pairs wheels on the same axle (same front/back position, opposite sides)
    void FindAxles()
    {
        axles.Clear();
        if (wheels == null) return;
        for (int i = 0; i < wheels.Length; i++)
            for (int j = i + 1; j < wheels.Length; j++)
            {
                if (wheels[i].collider == null || wheels[j].collider == null) continue;
                Vector3 a = transform.InverseTransformPoint(wheels[i].collider.transform.position);
                Vector3 b = transform.InverseTransformPoint(wheels[j].collider.transform.position);
                if (Mathf.Abs(a.z - b.z) < 0.3f && a.x * b.x < 0f)
                    axles.Add(new[] { wheels[i].collider, wheels[j].collider });
            }
    }

    static float Travel(WheelCollider w, out bool grounded)
    {
        WheelHit hit;
        grounded = w.GetGroundHit(out hit);
        if (!grounded) return 1f;
        return (-w.transform.InverseTransformPoint(hit.point).y - w.radius) / w.suspensionDistance;
    }

    void FixedUpdate()
    {
        Vector3 vel = rb.linearVelocity;
        float forwardSpeed = Vector3.Dot(vel, transform.forward);
        float speed = vel.magnitude;
        float motor = Throttle;
        float brake = Brake;

        // Pressing the opposite direction while moving = brake, not reverse
        if (Throttle * forwardSpeed < -0.5f) { brake = 1f; motor = 0f; }
        // No input = gentle engine braking so the car doesn't roll forever
        else if (Mathf.Approximately(Throttle, 0f)) brake = Mathf.Max(brake, 0.15f);

        // Story speed cap: no power above the limit, and a gentle brake if well above it
        if (SpeedLimitKmh > 0f && motor > 0f)
        {
            float over = forwardSpeed * 3.6f - SpeedLimitKmh;
            if (over > 0f) motor = 0f;
            if (over > 4f) brake = Mathf.Max(brake, Mathf.Clamp01(over / 20f) * 0.5f);
        }

        // Engine power fades to zero at top speed
        float limit = (motor >= 0f ? topSpeedKmh : reverseSpeedKmh) / 3.6f;
        float ratio = Mathf.Clamp01(Mathf.Abs(forwardSpeed) / Mathf.Max(1f, limit));
        float powerScale = (motor * forwardSpeed > 0f) ? 1f - ratio * ratio : 1f;

        // Steering: smooth keyboard input, and a much smaller angle at high speed
        float target = Steer;
        bool easing = Mathf.Abs(target) < Mathf.Abs(smoothedSteer) || target * smoothedSteer < 0f;
        smoothedSteer = Mathf.MoveTowards(smoothedSteer, target, (easing ? steerReturnSpeed : steerSpeed) * Time.fixedDeltaTime);
        float fall = Mathf.Max(1f, steerFalloffKmh / 3.6f);
        float v = Mathf.Abs(forwardSpeed) / fall;
        float steerFactor = Mathf.Max(0.08f, 1f / (1f + v * v));
        float steerAngle = smoothedSteer * maxSteerAngle * steerFactor;

        Vector3 normalSum = Vector3.zero;
        int grounded = 0;
        foreach (var w in wheels)
        {
            if (w.collider == null) continue;
            if (w.powered) w.collider.motorTorque = motor * motorTorque * powerScale;
            w.collider.brakeTorque = brake * brakeTorque;
            if (w.steering) w.collider.steerAngle = steerAngle;

            WheelHit hit;
            if (w.collider.GetGroundHit(out hit)) { normalSum += hit.normal; grounded++; }
        }

        // Anti-roll bars
        foreach (var pair in axles)
        {
            bool gl, gr;
            float tl = Travel(pair[0], out gl);
            float tr = Travel(pair[1], out gr);
            float force = (tl - tr) * antiRoll;
            if (gl) rb.AddForceAtPosition(pair[0].transform.up * -force, pair[0].transform.position);
            if (gr) rb.AddForceAtPosition(pair[1].transform.up * force, pair[1].transform.position);
        }

        // Downforce grows with speed squared
        rb.AddForce(-transform.up * downforce * speed * speed);

        if (grounded >= 2)
        {
            Vector3 n = (normalSum / grounded).normalized;

            // Side grip: remove sideways sliding along the road
            Vector3 right = Vector3.ProjectOnPlane(transform.right, n).normalized;
            float lateral = Vector3.Dot(vel, right);
            rb.AddForce(-right * lateral * sideGrip, ForceMode.Acceleration);

            // Limit how fast a bump can throw the car away from the road
            float away = Vector3.Dot(vel, n);
            if (away > maxBounceSpeed)
                rb.linearVelocity = vel - n * (away - maxBounceSpeed);
        }
    }

    void Update()   // visuals follow the physics wheels
    {
        foreach (var w in wheels)
        {
            if (w.collider == null || w.visual == null) continue;
            w.collider.GetWorldPose(out Vector3 pos, out Quaternion rot);
            w.visual.SetPositionAndRotation(pos, rot);
        }
    }
}
