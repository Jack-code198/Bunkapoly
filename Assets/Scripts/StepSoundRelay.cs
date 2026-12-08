using UnityEngine;

/// <summary>
/// The "walk" animation has an Animation Event called PlayStepSound. Animation Events only reach scripts on the SAME object as the Animator.
/// The new characters carry their Animator on a child object, so this tiny script passes the event up to the PlayerController.
/// PlayerController adds it by itself - there is nothing to set up.
/// </summary>
public class StepSoundRelay : MonoBehaviour
{
    private PlayerController pc;

    // called by the Animation Event (name must stay PlayStepSound)
    public void PlayStepSound()
    {
        if (pc == null) pc = GetComponentInParent<PlayerController>();
        if (pc != null) pc.PlayStepSoundFromAnimation();
    }
}