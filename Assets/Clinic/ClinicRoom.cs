using UnityEngine;

/// <summary>
/// Sits on the hidden hospital room (made by RacerTN > Clinic Builder). The room is only switched on while its cutscene plays,
/// so it costs nothing the rest of the time. While it is on: no engine and no wind, and the characters stand in their Idle animation.
/// </summary>
public class ClinicRoom : MonoBehaviour
{
    [SerializeField] string idleState = "Idle";

    void Awake()
    {
        if (!Cutscene.Active) gameObject.SetActive(false);      // left visible in the editor? hide it when the game starts
    }

    void OnEnable()
    {
        if (!Cutscene.Active) return;
        SoundMix.SetLevels(0f, 0.04f);
        foreach (var a in GetComponentsInChildren<Animator>())
        {
            a.applyRootMotion = false;
            if (a.runtimeAnimatorController != null && a.HasState(0, Animator.StringToHash(idleState))) a.Play(idleState, 0, Random.value);
        }
    }

    void OnDisable() { if (Application.isPlaying) SoundMix.ResetLevels(); }
}
