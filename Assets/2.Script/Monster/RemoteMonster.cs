using UnityEngine;

public class RemoteMonster : MonoBehaviour
{
    public float smoothSpeed = 10f;

    private Vector3 targetPosition;
    private Quaternion targetRotation;
    private Vector3 displayedPosition;
    private Quaternion displayedRotation;
    private bool isInitialized = false;

    private Animator animator;
    private bool isSoundMonster;
    private bool isMeleeMonster;
    private bool isStealthMonster;
    private MonsterSpellVisual spellVisual;

    private float targetSpeed;
    private bool targetIsWalk;
    private bool targetIsAttack;

    private int lastAttackSequence;
    private float attackVisualUntil;
    private static readonly int AttackState = Animator.StringToHash("Base Layer.MonsterAttack");
    private const float MeleeAttackGroundOffset = 0.08f;
    public string PresentationState { get; set; } = "Idle";
    public int PresentationAttackSequence => lastAttackSequence;

    void Awake()
    {
        animator = GetComponent<Animator>();
        if (animator == null) animator = GetComponentInChildren<Animator>();
        MonsterNetworkSetup setup = GetComponent<MonsterNetworkSetup>();
        isSoundMonster = setup != null && setup.monsterId % 3 == 2;
        isMeleeMonster = setup != null && setup.monsterId % 3 == 1;
        isStealthMonster = setup != null && setup.monsterId % 3 == 0;
        if (setup != null && (setup.monsterId - 2) % 3 == 0)
            spellVisual = gameObject.AddComponent<MonsterSpellVisual>();

        targetPosition = transform.position;
        targetRotation = transform.rotation;
        displayedPosition = targetPosition;
        displayedRotation = targetRotation;
    }

    void Update()
    {
        if (!isInitialized)
            return;

        displayedPosition = Vector3.Lerp(
            displayedPosition,
            targetPosition,
            Time.deltaTime * smoothSpeed
        );

        displayedRotation = Quaternion.Lerp(
            displayedRotation,
            targetRotation,
            Time.deltaTime * smoothSpeed
        );

        transform.SetPositionAndRotation(displayedPosition, displayedRotation);

        if (animator != null)
        {
            animator.SetFloat("Speed", targetSpeed);
            animator.SetBool("isWalk", targetIsWalk);
            AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(0);
            animator.speed = state.fullPathHash == AttackState ?
                (isStealthMonster ? 1f : isSoundMonster || isMeleeMonster ? 1.75f : 2f) : 1f;
            bool finishingSwing = isSoundMonster && !targetIsWalk && Time.time < attackVisualUntil &&
                state.fullPathHash == AttackState && state.normalizedTime < 1f;
            animator.SetBool("isAttack", targetIsAttack || finishingSwing);

        }
    }

    void LateUpdate()
    {
        if (!isInitialized) return;
        // Monster animation clips contain curves on the root Transform. Unity
        // evaluates them after Update, so they can pull both server monsters
        // back near the scene origin. Restore the interpolated server pose last.
        Vector3 position = displayedPosition;
        if (isMeleeMonster && animator != null &&
            animator.GetCurrentAnimatorStateInfo(0).fullPathHash == AttackState)
            position.y -= MeleeAttackGroundOffset;
        transform.SetPositionAndRotation(position, displayedRotation);
    }

    public void SetState(Vector3 position, Quaternion rotation)
    {
        targetPosition = position;
        targetRotation = rotation;

        if (!isInitialized)
        {
            displayedPosition = position;
            displayedRotation = rotation;
            transform.SetPositionAndRotation(position, rotation);
            isInitialized = true;
        }
    }

    public void SetAnimationState(float speed, bool isWalk, bool isAttack, int attackSequence,
                                  Vector3 spellTarget, float attackElapsed, bool hasSpellTarget, bool snapshot)
    {
        targetSpeed = speed;
        targetIsWalk = isWalk;
        targetIsAttack = isAttack;
        if (!snapshot && attackSequence > lastAttackSequence && animator != null)
        {
            if (spellVisual != null && hasSpellTarget)
                spellVisual.Fire(spellTarget, attackElapsed);
            // The server can start another swing while the Animator is still in
            // MonsterAttack. A trigger alone does not restart that same state.
            animator.SetBool("isAttack", true);
            attackVisualUntil = Time.time + Mathf.Max(0.1f, 1.5f - attackElapsed);
            float normalizedStart = isSoundMonster ? attackElapsed * 1.75f / 2.6333334f :
                isMeleeMonster ? attackElapsed * 1.75f / 2.6333334f :
                isStealthMonster ? attackElapsed / 1.5f : 0f;
            if (animator.HasState(0, AttackState))
            {
                animator.CrossFadeInFixedTime(AttackState,
                    isMeleeMonster ? 0.14f : isStealthMonster ? 0.12f : isSoundMonster ? 0.30f : 0.16f,
                    0, normalizedStart);
            }
            else
                animator.SetTrigger("Attack");
        }
        lastAttackSequence = attackSequence;
    }

    void OnDisable()
    {
        if (animator != null) animator.speed = 1f;
    }
}
