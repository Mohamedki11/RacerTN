using System.Collections.Generic;
using UnityEngine;

// Wheel-collider car built from the numbers of a real car. Pick a Car Type and every value below is filled in;
// after that you can change any value by hand.
//   Size (wheelbase, track, wheel radius) is measured from the car's own wheels.
//   Weight, centre of mass, power, tyres and suspension come from the car type.
//   Springs, anti-roll bars, inertia, brakes, drag and the steering limit are CALCULATED from those when the game starts.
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

    public enum CarType { Auto, KoukiSedan, Police, Coupe, EyaCityCar, OffRoad4x4, SUV, Custom }

    [Header("Which car is this?")]
    [Tooltip("Choosing a type fills in all the values below. Auto = guess from the object (police script, name), otherwise Kouki's sedan. " +
             "To get the original values back: pick Custom, then pick the type again.")]
    [SerializeField] CarType carType = CarType.Auto;
    [SerializeField, HideInInspector] CarType appliedType = CarType.Auto;
    [SerializeField, HideInInspector] int appliedTable;
    const int TableVersion = 2;        // raise this when the numbers in FillFromType change: every car then loads the new ones once

    [Header("Wheels")]
    [SerializeField] Wheel[] wheels;

    [Header("Weight")]
    [SerializeField] float mass = 1550f;
    [Tooltip("Share of the weight on the front wheels. 0.5 = balanced, 0.6 = nose-heavy small car (runs wide in corners).")]
    [Range(0.35f, 0.7f)] [SerializeField] float frontWeight = 0.55f;
    [Tooltip("Static stability factor = half the track width / height of the centre of mass. It is the sideways g that tips the car over. " +
             "Real cars: about 1.4 for a sedan, about 1.17 for an SUV. The centre of mass height is calculated from it.")]
    [SerializeField] float stabilityFactor = 1.41f;

    [Header("Engine and brakes")]
    [SerializeField] float horsepower = 220f;
    [Tooltip("Hardest pull at low speed, in g. 0.3 = small city car, 0.55 = sporty.")]
    [SerializeField] float launchG = 0.5f;
    [SerializeField] float topSpeedKmh = 220f;
    [SerializeField] float reverseSpeedKmh = 40f;
    [Tooltip("Full braking, in g. A good road car is about 0.9 to 1.")]
    [SerializeField] float brakeG = 0.95f;

    [Header("Tyres")]
    [Tooltip("Grip of the real tyre, in g.")]
    [SerializeField] float tyreGrip = 0.95f;
    [Tooltip("Game help: multiplies the grip. 1 = realistic (you must slow down a lot for corners), 1.3 = default, 1.6 = arcade.")]
    [Range(0.7f, 2.5f)] [SerializeField] float gripBoost = 1.3f;
    [Tooltip("Slip angle (degrees) where the tyre grips most. Small = sharp and sporty, big = soft and lazy.")]
    [SerializeField] float peakSlipAngle = 7f;

    [Header("Off road")]
    [Tooltip("How good this car is on dirt, grass and rock. 0 = lost there (coupe), 1 = drives there like on asphalt (4x4). " +
             "The numbers of each ground are in the RoadSurface script.")]
    [Range(0f, 1f)] [SerializeField] float offRoadSkill = 0.25f;
    [SerializeField, HideInInspector] bool offRoadSkillSet;     // so an older car gets its value once, and keeps all its other numbers

    [Header("Steering")]
    [SerializeField] float maxSteerAngle = 32f;
    [Tooltip("How fast the wheels turn toward the key. 3 = full lock in a third of a second.")]
    [SerializeField] float steerSpeed = 3f;
    [SerializeField] float steerReturnSpeed = 5f;

    [Header("Suspension")]
    [Tooltip("Off = keep the wheel colliders exactly as they are in the Inspector.")]
    [SerializeField] bool applyTuning = true;
    [SerializeField] float suspensionDistance = 0.3f;
    [Tooltip("Stiffness in Hz. Road cars 1 to 1.5, sports cars 1.5 to 2.")]
    [SerializeField] float suspensionFrequency = 1.5f;
    [Tooltip("0.3 = soft and floaty, 0.7 = firm, no bouncing.")]
    [SerializeField] float suspensionDamping = 0.45f;
    [Tooltip("How far the body leans in a corner, in degrees per g. The anti-roll bars are calculated from this.")]
    [SerializeField] float bodyLean = 3.5f;

    [Header("Game helps (not in a real car, or stronger than in one)")]
    [Tooltip("Like the stability system (ESC) of a real car: helps the car turn as much as you steer, and stops spins. 0 = off.")]
    [SerializeField] float stabilityControl = 4f;
    [Tooltip("Stops sliding sideways. 0 = off.")]
    [SerializeField] float sideGrip = 0.3f;
    [Tooltip("Pushes the car down more the faster it goes.")]
    [SerializeField] float downforce = 1f;
    [Tooltip("Where the tyre forces push, as a share of the wheel radius above the road. 0 = real (rolls most). Higher = harder to flip.")]
    [Range(0f, 1f)] [SerializeField] float tireForceHeight = 0.4f;
    [Tooltip("m/s a bump may throw the car upward.")]
    [SerializeField] float maxBounceSpeed = 1.5f;
    [Tooltip("Gravity while all wheels are in the air. 1 = real, 2 = very short jumps.")]
    [SerializeField] float airGravity = 1.5f;
    [SerializeField] float airSpinDamping = 1.5f;

    [Header("Body collider")]
    [Tooltip("Lift the bottom of the body box to (wheel radius + clearance) so the belly does not catch on bumps.")]
    [SerializeField] bool liftBodyCollider = false;
    [SerializeField] float bodyClearance = 0.12f;

    [Header("Test")]
    [Tooltip("Shows speed, steering, g and tyre slip on screen while driving.")]
    [SerializeField] bool showTelemetry = false;

    // Set by CarInput (player) or PoliceAI
    [HideInInspector] public float Throttle;
    [HideInInspector] public float Steer;
    [HideInInspector] public float Brake;

    /// <summary>Speed cap in km/h for story moments (0 = no limit). Set by the mission runner.</summary>
    [HideInInspector] public float SpeedLimitKmh;

    /// <summary>For the speedometer.</summary>
    public float TopSpeedKmh => topSpeedKmh;
    public float SpeedKmh => rb != null ? rb.linearVelocity.magnitude * 3.6f : 0f;

    const float G = 9.81f;
    const float RearGrip = 1.06f;      // a little more grip at the back: the car runs wide instead of spinning

    Rigidbody rb;
    readonly List<Wheel[]> axles = new List<Wheel[]>();   // left/right pairs
    float smoothedSteer, steerAngle;
    float wheelbase = 2.6f, track = 1.5f, wheelRadius = 0.35f, frontZ, rearZ, groundY, cgHeight;
    float barStiffness;                // N per metre of height difference, per axle
    float enginePower, launchForce, dragFactor;
    int poweredCount;
    float lateralG;
    RoadSurface surface;
    float[] wheelGrip;                 // grip given to each wheel collider (1 = asphalt)
    float groundGrip = 1f;             // average of the four wheels
    float travelled;                   // metres driven, moves the bumps along
    RoadSurface.Kind groundKind;

    // ================================================================ car types

    /// <summary>Used by "Set Up Car": picks the handling that belongs to a model id (Eya, Police, Coupe, Offroad, SUV).</summary>
    public void SetCarType(string modelId)
    {
        carType = TypeFromName(modelId, CarType.KoukiSedan);
        FillFromType(carType);
        appliedType = carType;
        appliedTable = TableVersion;
    }

    static CarType TypeFromName(string n, CarType fallback)
    {
        n = n.ToLowerInvariant();
        if (n.Contains("police")) return CarType.Police;
        if (n.Contains("coupe")) return CarType.Coupe;
        if (n.Contains("offroad") || n.Contains("4x4")) return CarType.OffRoad4x4;
        if (n.Contains("suv")) return CarType.SUV;
        if (n.Contains("eya")) return CarType.EyaCityCar;
        return fallback;
    }

    static float SkillOf(CarType t)
    {
        switch (t)
        {
            case CarType.OffRoad4x4: return 0.8f;
            case CarType.SUV: return 0.6f;
            case CarType.Coupe: return 0.05f;
            default: return 0.25f;
        }
    }

    void ApplyTypeIfChanged()
    {
        FillTypeIfChanged();
        if (offRoadSkillSet) return;
        offRoadSkill = SkillOf(carType);
        offRoadSkillSet = true;
    }

    void FillTypeIfChanged()
    {
        if (carType == CarType.Auto)
            carType = GetComponent<PoliceAI>() != null ? CarType.Police : TypeFromName(name, CarType.KoukiSedan);
        if (carType == appliedType && appliedTable == TableVersion) return;
        FillFromType(carType);                  // Custom changes nothing
        appliedType = carType;
        appliedTable = TableVersion;
    }

    void OnValidate() => ApplyTypeIfChanged();     // runs when you pick another type in the Inspector

    void FillFromType(CarType t)
    {
        if (t != CarType.Custom) { offRoadSkill = SkillOf(t); offRoadSkillSet = true; }
        switch (t)
        {
            //                            kg    front  SSF    hp    pull   top   brake  tyre  slip steer  speed  travel  Hz    damp   lean
            case CarType.KoukiSedan: Fill(1550, 0.55f, 1.41f, 180f, 0.48f, 155f, 1.00f, 1.05f, 6f, 32f, 3.4f, 0.30f, 1.5f, 0.50f, 3.0f); break;
            case CarType.Police:     Fill(1400, 0.56f, 1.41f, 185f, 0.50f, 170f, 0.95f, 0.95f, 7f, 33f, 3.0f, 0.30f, 1.5f, 0.45f, 3.5f); break;
            case CarType.Coupe:      Fill(1250, 0.52f, 1.50f, 600f, 1.00f, 260f, 1.00f, 0.85f, 8f, 30f, 2.4f, 0.24f, 1.8f, 0.55f, 2.5f); break;
            case CarType.EyaCityCar: Fill( 850, 0.60f, 1.35f,  55f, 0.32f, 145f, 0.80f, 0.80f, 8f, 36f, 2.6f, 0.26f, 1.3f, 0.35f, 5.5f); break;
            case CarType.OffRoad4x4: Fill(1900, 0.52f, 1.17f, 170f, 0.45f, 165f, 0.80f, 0.80f, 9f, 35f, 2.3f, 0.40f, 1.3f, 0.40f, 6.0f); break;
            case CarType.SUV:        Fill(2400, 0.53f, 1.17f, 340f, 0.50f, 215f, 0.85f, 0.85f, 8f, 34f, 2.4f, 0.34f, 1.3f, 0.45f, 5.0f); break;
        }
    }

    void Fill(float kg, float front, float ssf, float hp, float pull, float top, float brake, float tyre, float slip,
              float steerMax, float steerRate, float travel, float hz, float damp, float lean)
    {
        mass = kg; frontWeight = front; stabilityFactor = ssf;
        horsepower = hp; launchG = pull; topSpeedKmh = top; brakeG = brake;
        tyreGrip = tyre; peakSlipAngle = slip;
        maxSteerAngle = steerMax; steerSpeed = steerRate; steerReturnSpeed = 5f;
        suspensionDistance = travel; suspensionFrequency = hz; suspensionDamping = damp; bodyLean = lean;
        // game helps: the same for every car
        gripBoost = 1.3f; stabilityControl = 4f; sideGrip = 0.3f; downforce = 1f;
        tireForceHeight = 0.4f; maxBounceSpeed = 1.5f; airGravity = 1.5f; airSpinDamping = 1.5f;
    }

    // ================================================================ setup

    void Awake()
    {
        ApplyTypeIfChanged();
        rb = GetComponent<Rigidbody>();
        rb.mass = mass;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        if (wheels == null) wheels = new Wheel[0];

        MeasureCar();
        if (liftBodyCollider) LiftBodyCollider();
        SetWeight();
        if (applyTuning) TuneWheels();
        SetEngine();

        surface = GetComponent<RoadSurface>();
        if (surface == null) surface = gameObject.AddComponent<RoadSurface>();
        wheelGrip = new float[wheels.Length];
        for (int i = 0; i < wheelGrip.Length; i++) wheelGrip[i] = 1f;
    }

    // Wheelbase, track, wheel size and road height, read from the car's own wheels
    void MeasureCar()
    {
        float fz = 0f, rz = 0f, yRest = 0f, r = 0f, x = 0f;
        int fn = 0, rn = 0, n = 0;
        poweredCount = 0;
        foreach (var w in wheels)
        {
            if (w.collider == null) continue;
            var c = w.collider;
            Vector3 p = transform.InverseTransformPoint(c.transform.position);
            float drop = c.suspensionDistance * (1f - c.suspensionSpring.targetPosition);
            if (applyTuning)
            {
                // The wheel model stands where the wheel should rest. If the suspension travel changed since the car
                // was built, move the collider so that the ride height stays the same.
                drop = suspensionDistance * 0.5f;
                if (w.visual != null)
                {
                    float want = transform.InverseTransformPoint(w.visual.position).y + drop;
                    if (Mathf.Abs(want - p.y) < 0.2f)
                    {
                        p.y = want;
                        c.transform.position = transform.TransformPoint(p);
                    }
                }
            }
            yRest += p.y - drop; r += c.radius; x += Mathf.Abs(p.x); n++;
            if (w.steering) { fz += p.z; fn++; } else { rz += p.z; rn++; }
            if (w.powered) poweredCount++;
        }
        if (n > 0)
        {
            wheelRadius = r / n;
            track = Mathf.Max(0.8f, 2f * x / n);
            groundY = yRest / n - wheelRadius;
        }
        if (fn > 0 && rn > 0)
        {
            frontZ = fz / fn; rearZ = rz / rn;
            wheelbase = Mathf.Max(1.5f, Mathf.Abs(frontZ - rearZ));
        }

        // left/right pairs, for the anti-roll bars
        axles.Clear();
        for (int i = 0; i < wheels.Length; i++)
            for (int j = i + 1; j < wheels.Length; j++)
            {
                if (wheels[i].collider == null || wheels[j].collider == null) continue;
                Vector3 a = transform.InverseTransformPoint(wheels[i].collider.transform.position);
                Vector3 b = transform.InverseTransformPoint(wheels[j].collider.transform.position);
                if (Mathf.Abs(a.z - b.z) < 0.3f && a.x * b.x < 0f) axles.Add(new[] { wheels[i], wheels[j] });
            }
    }

    void SetWeight()
    {
        cgHeight = track * 0.5f / Mathf.Max(0.5f, stabilityFactor);
        float z = Mathf.Lerp(rearZ, frontZ, frontWeight);
        rb.centerOfMass = new Vector3(0f, groundY + cgHeight, z);

        // How hard the car is to turn (y), pitch (x) and roll (z). Real cars are close to mass x a x b, where a and b
        // are the distances from the centre of mass to the two axles.
        float yaw = mass * wheelbase * wheelbase * frontWeight * (1f - frontWeight);
        float k = 0.4f * track;
        rb.inertiaTensorRotation = Quaternion.identity;
        rb.inertiaTensor = new Vector3(yaw * 0.95f, yaw, mass * k * k);
    }

    void TuneWheels()
    {
        float omega = 2f * Mathf.PI * suspensionFrequency;
        float springSum = 0f;
        foreach (var w in wheels)
        {
            var c = w.collider;
            if (c == null) continue;
            float load = mass * (w.steering ? frontWeight : 1f - frontWeight) * 0.5f;    // kg on this wheel
            float spring = load * omega * omega;
            springSum += spring;

            c.suspensionDistance = suspensionDistance;
            JointSpring js = c.suspensionSpring;
            js.spring = spring;
            js.damper = 2f * suspensionDamping * Mathf.Sqrt(spring * load);
            js.targetPosition = 0.5f;
            c.suspensionSpring = js;
            c.forceAppPointDistance = c.radius * tireForceHeight;
            c.ConfigureVehicleSubsteps(5f, 12, 15);

            float grip = tyreGrip * gripBoost;
            WheelFrictionCurve s = c.sidewaysFriction;
            s.extremumSlip = peakSlipAngle * Mathf.Deg2Rad; s.extremumValue = 1f;
            s.asymptoteSlip = s.extremumSlip * 3.2f; s.asymptoteValue = 0.85f;
            s.stiffness = grip * (w.steering ? 1f : RearGrip);
            c.sidewaysFriction = s;
            WheelFrictionCurve f = c.forwardFriction;
            f.extremumSlip = 0.2f; f.extremumValue = 1f;
            f.asymptoteSlip = 0.6f; f.asymptoteValue = 0.75f;
            f.stiffness = grip * 1.1f;
            c.forwardFriction = f;
        }

        // Anti-roll bars: whatever is missing between the springs and the wanted body lean
        float arm = Mathf.Max(0.05f, cgHeight - wheelRadius * tireForceHeight);
        float wanted = mass * G * arm / (Mathf.Max(0.5f, bodyLean) * Mathf.Deg2Rad) + mass * G * cgHeight;   // Nm per radian
        float fromSprings = springSum * track * track * 0.25f;
        barStiffness = Mathf.Max(0f, wanted - fromSprings) / (2f * track * track);
    }

    void SetEngine()
    {
        enginePower = horsepower * 745.7f * 0.88f;                  // watts at the wheels
        launchForce = launchG * mass * G;
        float top = Mathf.Max(5f, topSpeedKmh / 3.6f);
        dragFactor = enginePower / (top * top * top);                // air drag that balances the engine at top speed
    }

    // Lifts the bottom of the body box above the axle height; the top stays where it is.
    void LiftBodyCollider()
    {
        var box = GetComponent<BoxCollider>();
        if (box == null) return;
        float want = groundY + wheelRadius + bodyClearance;
        Vector3 c = box.center, size = box.size;
        float bottom = c.y - size.y * 0.5f, top = c.y + size.y * 0.5f;
        if (bottom >= want || top - want < 0.2f) return;
        size.y = top - want;
        c.y = want + size.y * 0.5f;
        box.size = size;
        box.center = c;
    }

    // ================================================================ driving

    void FixedUpdate()
    {
        Vector3 vel = rb.linearVelocity;
        float forwardSpeed = Vector3.Dot(vel, transform.forward);
        float absSpeed = Mathf.Abs(forwardSpeed);
        float motor = Throttle, brake = Brake;

        // Pressing the opposite direction while moving = brake, not reverse
        if (Throttle * forwardSpeed < -0.5f) { brake = 1f; motor = 0f; }
        // No gas = gentle engine braking
        else if (Mathf.Approximately(Throttle, 0f)) brake = Mathf.Max(brake, 0.07f);

        // Story speed cap: no power above the limit, and a gentle brake if well above it
        if (SpeedLimitKmh > 0f && motor > 0f)
        {
            float over = forwardSpeed * 3.6f - SpeedLimitKmh;
            if (over > 0f) motor = 0f;
            if (over > 4f) brake = Mathf.Max(brake, Mathf.Clamp01(over / 20f) * 0.5f);
        }

        // Engine: strong pull at low speed, then limited by power (force = power / speed)
        float force = Mathf.Min(launchForce, enginePower / Mathf.Max(1f, absSpeed));
        if (motor < 0f && absSpeed * 3.6f > reverseSpeedKmh) force = 0f;
        float wheelTorque = poweredCount > 0 ? motor * force * wheelRadius / poweredCount : 0f;

        // Steering: the most useful angle is the one the corner needs at this speed, plus the angle where the tyre
        // grips best. More than that only makes the tyre slide.
        bool easing = Mathf.Abs(Steer) < Mathf.Abs(smoothedSteer) || Steer * smoothedSteer < 0f;
        float rate = easing ? steerReturnSpeed : steerSpeed;
        smoothedSteer = Mathf.MoveTowards(smoothedSteer, Steer, rate * Time.fixedDeltaTime);
        float maxG = tyreGrip * gripBoost * groundGrip;
        float v2 = Mathf.Max(1f, forwardSpeed * forwardSpeed);
        float cornerAngle = Mathf.Atan(wheelbase * maxG * G / v2) * Mathf.Rad2Deg;
        steerAngle = smoothedSteer * Mathf.Min(maxSteerAngle, cornerAngle + peakSlipAngle);

        Vector3 normalSum = Vector3.zero;
        int grounded = 0;
        float gripSum = 0f;
        travelled += absSpeed * Time.fixedDeltaTime;
        for (int i = 0; i < wheels.Length; i++)
        {
            var w = wheels[i];
            if (w.collider == null) continue;
            WheelHit hit;
            bool onGround = w.collider.GetGroundHit(out hit);
            if (onGround)
            {
                normalSum += hit.normal; grounded++;
                gripSum += FeelGround(i, w, hit, vel, absSpeed);
            }
            float slip = onGround ? Mathf.Abs(hit.forwardSlip) : 0f;

            // traction control and ABS: less torque when the wheel spins or locks, because a spinning tyre can't steer
            float ease = Mathf.Lerp(1f, 0.2f, Mathf.InverseLerp(0.2f, 0.6f, slip));
            if (w.powered) w.collider.motorTorque = wheelTorque * ease;
            float share = (w.steering ? 0.65f : 0.35f) * 0.5f;       // brakes work harder at the front
            float abs = absSpeed > 3f ? ease : 1f;
            w.collider.brakeTorque = brake * brakeG * mass * G * share * wheelRadius * abs;
            if (w.steering) w.collider.steerAngle = steerAngle;
        }

        if (grounded > 0) groundGrip = Mathf.MoveTowards(groundGrip, gripSum / grounded, Time.fixedDeltaTime * 4f);

        // Anti-roll bars: push the higher side down and the lower side up
        foreach (var pair in axles)
        {
            bool gl, gr;
            float tl = Travel(pair[0].collider, out gl), tr = Travel(pair[1].collider, out gr);
            float f = (tl - tr) * barStiffness;
            if (gl) rb.AddForceAtPosition(-transform.up * f, pair[0].collider.transform.position);
            if (gr) rb.AddForceAtPosition(transform.up * f, pair[1].collider.transform.position);
        }

        rb.AddForce(-vel * vel.magnitude * dragFactor);              // air drag

        if (grounded == 0)
        {
            // in the air: fall a bit faster and stop spinning, so the car lands on its wheels
            rb.AddForce(Physics.gravity * (airGravity - 1f), ForceMode.Acceleration);
            rb.angularVelocity *= 1f - Mathf.Clamp01(airSpinDamping * Time.fixedDeltaTime);
        }
        else rb.AddForce(-transform.up * downforce * mass * 0.001f * vel.sqrMagnitude);

        float yawRate = Vector3.Dot(rb.angularVelocity, transform.up);
        lateralG = yawRate * forwardSpeed / G;

        if (grounded >= 2)
        {
            Vector3 n = (normalSum / grounded).normalized;
            Vector3 right = Vector3.ProjectOnPlane(transform.right, n).normalized;
            rb.AddForce(-right * Vector3.Dot(vel, right) * sideGrip * groundGrip, ForceMode.Acceleration);

            // Stability control: turn the car at the speed the steering asks for, never more than the tyres can hold
            if (absSpeed > 2f)
            {
                float most = maxG * G / absSpeed;
                float want = Mathf.Clamp(forwardSpeed * Mathf.Tan(steerAngle * Mathf.Deg2Rad) / wheelbase, -most, most);
                float push = Mathf.Clamp((want - yawRate) * stabilityControl, -4f, 4f);
                rb.AddTorque(transform.up * push, ForceMode.Acceleration);
            }

            // Limit how fast a bump can throw the car away from the road
            float away = Vector3.Dot(vel, n);
            if (away > maxBounceSpeed) rb.linearVelocity = vel - n * (away - maxBounceSpeed);
        }
    }

    // One wheel on its ground: sets its grip, slows it down and shakes it. Returns the grip.
    float FeelGround(int i, Wheel w, WheelHit hit, Vector3 vel, float absSpeed)
    {
        RoadSurface.Feel feel = surface.Look(i, hit);
        groundKind = feel.kind;

        // Off Road Skill gives back a part of what the ground takes away
        float grip = Mathf.Lerp(feel.grip, 1f, offRoadSkill);
        if (applyTuning && Mathf.Abs(grip - wheelGrip[i]) > 0.01f) { wheelGrip[i] = grip; SetTyre(w, grip); }

        float share = mass * G / Mathf.Max(1, wheels.Length);        // weight on one wheel, in newtons
        Vector3 at = hit.point + transform.up * wheelRadius;

        // Soft ground holds the wheel back. Per wheel, so two wheels on the grass pull the car to that side.
        float slow = feel.slowDown * (1f - 0.7f * offRoadSkill) * (1f + absSpeed / 12f);     // more the faster you go
        if (slow > 0.001f && absSpeed > 0.5f)
            rb.AddForceAtPosition(-vel.normalized * slow * share * Mathf.Clamp01(absSpeed / 3f), at);

        // Bumps: long waves make the body sway, short ones make it shake. Left and right wheels get different ones.
        float bump = feel.bumps * (1f - 0.5f * offRoadSkill) * Mathf.Clamp01(absSpeed / 12f);
        if (bump > 0.001f)
        {
            float d = travelled + (w.steering ? wheelbase : 0f);     // the rear wheels meet the bump later
            float lane = transform.InverseTransformPoint(w.collider.transform.position).x < 0f ? 3.7f : 41.3f;
            float wave = (Mathf.PerlinNoise(d / 6f, lane) - 0.47f) * 5.5f + (Mathf.PerlinNoise(d / 1.3f, lane + 9f) - 0.47f) * 3.5f;
            rb.AddForceAtPosition(transform.up * wave * bump * share, at);
        }
        return grip;
    }

    // Tyre settings of one wheel for the ground it is on. Loose ground: less grip, and it builds up later (the car slides).
    void SetTyre(Wheel w, float ground)
    {
        float grip = tyreGrip * gripBoost * ground;
        WheelFrictionCurve s = w.collider.sidewaysFriction;
        s.extremumSlip = peakSlipAngle * Mathf.Deg2Rad * Mathf.Lerp(1.8f, 1f, Mathf.InverseLerp(0.6f, 1f, ground));
        s.asymptoteSlip = s.extremumSlip * 3.2f;
        s.stiffness = grip * (w.steering ? 1f : RearGrip);
        w.collider.sidewaysFriction = s;
        WheelFrictionCurve f = w.collider.forwardFriction;
        f.stiffness = grip * 1.1f;
        w.collider.forwardFriction = f;
    }

    // How far the wheel hangs down, in metres (more = less pressed)
    static float Travel(WheelCollider w, out bool grounded)
    {
        WheelHit hit;
        grounded = w.GetGroundHit(out hit);
        if (!grounded) return w.suspensionDistance;
        return Mathf.Clamp(-w.transform.InverseTransformPoint(hit.point).y - w.radius, 0f, w.suspensionDistance);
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

    void OnGUI()
    {
        if (!showTelemetry || rb == null) return;
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"{carType}   {SpeedKmh:0} km/h   steer {steerAngle:0.0} deg   side {lateralG:0.00} g (limit {tyreGrip * gripBoost:0.00})");
        sb.AppendLine($"weight {mass:0} kg   wheelbase {wheelbase:0.00}   track {track:0.00}   centre of mass {cgHeight:0.00} m   powered wheels {poweredCount}   ground {groundKind}, grip {groundGrip:0.00}");
        foreach (var w in wheels)
        {
            if (w.collider == null) continue;
            WheelHit h;
            if (w.collider.GetGroundHit(out h))
                sb.AppendLine($"{w.collider.name}: load {h.force:0} N   side slip {h.sidewaysSlip:0.00}   spin {h.forwardSlip:0.00}");
            else sb.AppendLine($"{w.collider.name}: IN THE AIR");
        }
        GUI.Box(new Rect(10, 10, 760, 135), GUIContent.none);
        GUI.Label(new Rect(18, 14, 745, 130), sb.ToString());
    }
}
