using System.Collections;
using UnityEngine;

/// <summary>
/// Put on a character (a Mixamo model with an Animator). Call these from a Cutscene's On Start / On End
/// (drag the character in, pick CutsceneActor > the method):
///   PlayAnim("Idle")     plays an Animator state by its name
///   WalkTo(point)        walks to a point (plays the "Walk" state, then "Idle" when there)
///   Show() / Hide()      makes the character appear or disappear (e.g. Eya getting into the car)
/// </summary>
public class CutsceneActor : MonoBehaviour
{
    [SerializeField] Animator animator;
    [SerializeField] string walkState = "Walk";
    [SerializeField] string idleState = "Idle";
    [SerializeField] float walkSpeed = 1.4f;       // metres per second
    [SerializeField] float turnSpeed = 360f;       // degrees per second

    Coroutine walking;

    void Awake()
    {
        if (animator == null) animator = GetComponentInChildren<Animator>();
    }

    public void PlayAnim(string state)
    {
        if (animator != null && !string.IsNullOrEmpty(state)) animator.CrossFade(state, 0.2f);
    }

    public void WalkTo(Transform point)
    {
        if (point == null) return;
        if (walking != null) StopCoroutine(walking);
        walking = StartCoroutine(Walk(point.position));
    }

    IEnumerator Walk(Vector3 target)
    {
        PlayAnim(walkState);
        while (true)
        {
            Vector3 d = target - transform.position;
            d.y = 0f;
            if (d.magnitude < 0.1f) break;
            Quaternion look = Quaternion.LookRotation(d.normalized, Vector3.up);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, look, turnSpeed * Time.deltaTime);
            transform.position += d.normalized * Mathf.Min(walkSpeed * Time.deltaTime, d.magnitude);
            yield return null;
        }
        PlayAnim(idleState);
        walking = null;
    }

    public void Show() { gameObject.SetActive(true); }
    public void Hide() { gameObject.SetActive(false); }
}
