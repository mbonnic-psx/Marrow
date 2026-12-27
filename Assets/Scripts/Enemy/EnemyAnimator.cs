using UnityEngine;

public class EnemyAnimator : MonoBehaviour
{
    [SerializeField] private float animTransition = 0.2f;
    private Animator animator;

    void Awake()
    {
        animator = GetComponent<Animator>();
    }

    public void PlayAnimation(string animString)
    {
        animator.CrossFade(animString, animTransition);
    }

    // Starts the clip from its first frame even if it is already playing, so every swing lines up with its damage.
    public void RestartAnimation(string animString)
    {
        animator.CrossFadeInFixedTime(animString, 0.1f, 0, 0f);
    }
}
