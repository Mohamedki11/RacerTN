using UnityEngine;

/// <summary>
/// Put on the Car. While a mission is active, hard crashes damage the cargo.
/// Health goes from 1 (perfect) to 0 (destroyed = mission failed).
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class CargoHealth : MonoBehaviour
{
    [Tooltip("Crashes slower than this (m/s) do nothing. 4 m/s = about 14 km/h.")]
    [SerializeField] float minImpactSpeed = 4f;
    [Tooltip("Health lost per m/s above the minimum (1 = full health). 0.035 means a 20 m/s wall hit costs about 55%.")]
    [SerializeField] float damagePerMetre = 0.035f;
    [Tooltip("Landings on flat ground hurt less than hitting walls.")]
    [SerializeField, Range(0f, 1f)] float groundHitFactor = 0.3f;
    [SerializeField] float hitCooldown = 0.3f;

    public float Health { get; private set; } = 1f;     // 0..1
    public bool Active { get; private set; }

    float fragility = 1f;
    float lastHit = -10f;

    public void Begin(float cargoFragility)
    {
        fragility = cargoFragility;
        Health = 1f;
        Active = true;
    }

    public void End() => Active = false;

    void OnCollisionEnter(Collision c)
    {
        if (!Active || Time.time - lastHit < hitCooldown) return;

        Vector3 normal;
        float speed = HitSpeed(c, out normal);
        if (speed < minImpactSpeed) return;

        float damage = (speed - minImpactSpeed) * damagePerMetre * fragility;
        if (normal.y > 0.7f) damage *= groundHitFactor;

        lastHit = Time.time;
        Health = Mathf.Max(0f, Health - damage);
    }

    /// <summary>
    /// How hard a crash really was, in m/s. Also used by CrashFeedback.
    /// The belly of the car rubbing the road at 80 km/h is not a crash. Driving into a wall at 80 is. Two tests, the smaller one wins:
    ///  1. how fast we moved INTO the thing we hit (not along it)
    ///  2. how much speed the hit really took from the car (force / mass)
    /// </summary>
    public static float HitSpeed(Collision c, out Vector3 normal)
    {
        normal = Vector3.up;
        if (c.contactCount == 0) return 0f;

        normal = Vector3.zero;
        for (int i = 0; i < c.contactCount; i++) normal += c.GetContact(i).normal;
        normal = normal.sqrMagnitude > 0.0001f ? normal.normalized : c.GetContact(0).normal;
        float into = Mathf.Abs(Vector3.Dot(c.relativeVelocity, normal));

        Rigidbody car = c.GetContact(0).thisCollider.attachedRigidbody;
        if (car == null) return into;
        float lost = c.impulse.magnitude / car.mass;
        return Mathf.Min(into, lost);
    }
}
