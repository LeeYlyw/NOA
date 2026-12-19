using UnityEngine;
using UnityEngine.AI;

public class SoundMonsterAI : MonoBehaviour
{
    public enum State
    {
        Idle,
        Investigate,
        Chase,
        Attack
    }

    public NavMeshAgent agent;
    private bool followingDecoy;
    public Transform player;
    private Animator animator; // 애니메이터 추가
    private DoorInteraction[] nearbyDoors;

    [Header("Hearing")]
    public float hearingMultiplier = 2f;
    public float chaseNoiseThreshold = 7f;

    [Header("Vision")]
    public float sightRange = 3.5f;
    [Range(0f, 360f)] public float sightAngle = 60f;
    public float loseSightTime = 3f;

    [Header("Patrol and Movement")]
    public float patrolRadius = 12f;
    public float patrolPause = 1.5f;
    public float patrolSpeed = 1.3f;
    public float chaseSpeed = 3.5f;
    public float searchSpeed = 2f;

    [Header("Investigate")]
    public float investigateWaitTime = 2f;
    public float searchDuration = 6f;
    public float searchRadius = 3f;

    [Header("Attack (Newly Added)")]
    public float attackRange = 2f;
    public int damage = 10;
    public float attackCooldown = 1.5f;
    public float rotateSpeed = 5f;
    private const float AttackImpactSeconds = 0.55f;
    private const float AttackCycleSeconds = 1.5f;
    private float lastAttackTime = -100f;
    private float pendingHitAt = -1f;
    private Transform pendingTarget;
    private Vector3 lastMotionPosition;
    private float nextMotionCheckAt;
    private int stuckChecks;
    private float nextNavMeshWarningAt;
    private Vector3 lastFramePosition;
    private bool movedThisFrame;
    private Quaternion navigationRotation;

    private State currentState = State.Idle;
    private Vector3 investigatePosition;
    private float investigateTimer;
    private float activeSearchDuration;
    private float lostSightTimer;
    private Vector3 lastSeenPosition;
    private bool searchingAround;
    private bool patrolWaiting = true;
    private float pauseUntil;

    public string PresentationState => currentState.ToString();
    public float PresentationAttackTime => lastAttackTime;
    public float NetworkSpeed { get; private set; }
    public bool NetworkIsWalking { get; private set; }
    public bool NetworkIsAttacking { get; private set; }

    void OnEnable()
    {
        PlayerNoiseEmitter.OnNoiseEmitted += OnNoiseHeard;
    }

    void OnDisable()
    {
        PlayerNoiseEmitter.OnNoiseEmitted -= OnNoiseHeard;
        if (animator != null) animator.speed = 1f;
    }

    void Start()
    {
        if (agent == null)
            agent = GetComponent<NavMeshAgent>();

        animator = GetComponent<Animator>();
        nearbyDoors = FindObjectsByType<DoorInteraction>(FindObjectsSortMode.None);
        if (animator == null) animator = GetComponentInChildren<Animator>();
        // MonsterRun and MonsterAttack contain curves on the Animator root.
        // Let the NavMeshAgent simulate independently so those curves cannot
        // keep pulling the agent back to the same point each frame.
        if (agent != null && agent.enabled) agent.updatePosition = false;
        if (animator != null) animator.applyRootMotion = false;
        navigationRotation = transform.rotation;
        lastMotionPosition = transform.position;
        lastFramePosition = transform.position;
        nextMotionCheckAt = Time.time + 1f;
        pauseUntil = Time.time + patrolPause;
    }

    void Update()
    {
        if (agent == null || !agent.enabled) return;
        if (!agent.isOnNavMesh)
        {
            SetAnimationState(0f, false, false);
            if (Time.time >= nextNavMeshWarningAt)
            {
                nextNavMeshWarningAt = Time.time + 10f;
                Debug.LogError($"[SoundMonsterAI] Agent is off NavMesh at {transform.position}; movement disabled until the map or spawn is fixed.");
            }
            return;
        }
        movedThisFrame = (transform.position - lastFramePosition).sqrMagnitude > 0.000025f;
        lastFramePosition = transform.position;

        if (DecoyEffectVisual.TryGetTarget(agent, nearbyDoors, out Vector3 decoyTarget))
        {
            followingDecoy = true;
            currentState = State.Investigate;
            player = null;
            pendingHitAt = -1f;
            pendingTarget = null;
            investigatePosition = decoyTarget;
            investigateTimer = Time.time + 1f;
            agent.speed = searchSpeed;
            if (WaitForNearbyDoor()) { agent.isStopped = true; return; }
            agent.isStopped = false;
            agent.SetDestination(decoyTarget);
            SetAnimationState(movedThisFrame ? 1f : 0f, movedThisFrame, false);
            navigationRotation = transform.rotation;
            return;
        }
        if (followingDecoy)
        {
            followingDecoy = false;
            currentState = State.Idle;
            agent.ResetPath();
        }

        Transform visible = FindNearestVisiblePlayer();
        if (visible != null)
        {
            player = visible;
            lastSeenPosition = visible.position;
            lostSightTimer = 0f;
            currentState = Vector3.Distance(transform.position, visible.position) <= attackRange
                ? State.Attack : State.Chase;
        }

        agent.speed = currentState == State.Chase || currentState == State.Attack ? chaseSpeed :
                      currentState == State.Investigate ? searchSpeed : patrolSpeed;

        if (currentState != State.Attack)
        {
            pendingHitAt = -1f;
            pendingTarget = null;
        }
        if (currentState == State.Chase || currentState == State.Investigate)
        {
            if (WaitForNearbyDoor())
            {
                agent.isStopped = true;
                return;
            }
        }
        switch (currentState)
        {
            case State.Idle:
                UpdateIdle();
                break;
            case State.Investigate:
                UpdateInvestigate();
                break;
            case State.Chase:
                UpdateChase();
                break;
            case State.Attack:
                UpdateAttack();
                break;
        }
        CheckForStuckMovement();
        if (animator != null) animator.speed = currentState == State.Attack ? 1.75f : 1f;
        navigationRotation = transform.rotation;
    }

    void LateUpdate()
    {
        if (agent == null || !agent.enabled || !agent.isOnNavMesh) return;
        // Animation evaluation runs after Update. Keep the world position and
        // facing produced by navigation/attack, regardless of root curves.
        transform.SetPositionAndRotation(agent.nextPosition, navigationRotation);
    }

    bool WaitForNearbyDoor()
    {
        if (nearbyDoors == null) return false;
        foreach (DoorInteraction door in nearbyDoors)
        {
            if (door == null) continue;
            Vector3 offset = door.GetNetworkAnchor() - transform.position;
            if (Mathf.Abs(offset.y) > 2f || new Vector2(offset.x, offset.z).sqrMagnitude > 6.25f)
                continue;
            if (door.WaitForOfflineDoor()) return true;
        }
        return false;
    }

    private void CheckForStuckMovement()
    {
        if (Time.time < nextMotionCheckAt) return;
        bool shouldMove = !agent.isStopped && !agent.pathPending && agent.hasPath &&
            !float.IsInfinity(agent.remainingDistance) &&
            agent.remainingDistance > agent.stoppingDistance + 1f;
        float moved = Vector3.Distance(transform.position, lastMotionPosition);
        stuckChecks = shouldMove && moved < 0.15f ? stuckChecks + 1 : 0;
        lastMotionPosition = transform.position;
        nextMotionCheckAt = Time.time + 1f;
        if (stuckChecks < 3) return;

        Debug.LogWarning($"[SoundMonsterAI] Stuck at {transform.position}, agent next {agent.nextPosition}, velocity {agent.velocity}, destination {agent.destination}, path {agent.pathStatus}, remaining {agent.remainingDistance:F1}m; clearing path in place.");
        stuckChecks = 0;
        agent.ResetPath();
        currentState = State.Idle;
        patrolWaiting = true;
        pauseUntil = Time.time + patrolPause;
        SetAnimationState(0f, false, false);
    }

    void UpdateIdle()
    {
        if (patrolWaiting)
        {
            agent.isStopped = true;
            SetAnimationState(0f, false, false);
            transform.Rotate(0f, 30f * Time.deltaTime, 0f);
            if (Time.time >= pauseUntil)
            {
                patrolWaiting = false;
                Vector3 destination;
                if (TryFindReachablePoint(transform.position, patrolRadius, out destination))
                {
                    agent.isStopped = false;
                    agent.SetDestination(destination);
                }
                else
                {
                    patrolWaiting = true;
                    pauseUntil = Time.time + patrolPause;
                }
            }
            return;
        }

        if (!agent.pathPending && (!agent.hasPath || agent.remainingDistance <= agent.stoppingDistance + 0.2f))
        {
            patrolWaiting = true;
            pauseUntil = Time.time + patrolPause;
            agent.isStopped = true;
        }
        bool walking = !agent.isStopped && movedThisFrame;
        SetAnimationState(walking ? 1f : 0f, walking, false);
    }

    void UpdateInvestigate()
    {
        if (CanSeePlayer())
        {
            lastSeenPosition = player.position;
            lostSightTimer = 0f;
            currentState = State.Chase;
            return;
        }

        agent.isStopped = false;
        if (!searchingAround && !agent.pathPending &&
            (!agent.hasPath || Vector3.Distance(agent.destination, investigatePosition) > 0.3f))
            agent.SetDestination(investigatePosition);

        if (!agent.pathPending && (!agent.hasPath || agent.remainingDistance <= agent.stoppingDistance + 0.2f))
        {
            if (!searchingAround)
            {
                searchingAround = true;
                investigateTimer = Time.time + Mathf.Max(investigateWaitTime, activeSearchDuration);
            }
            if (Time.time >= investigateTimer)
            {
                player = null;
                currentState = State.Idle;
                patrolWaiting = true;
                pauseUntil = Time.time + patrolPause;
                return;
            }
            Vector3 destination;
            if (TryFindReachablePoint(investigatePosition, searchRadius, out destination))
                agent.SetDestination(destination);
        }

        SetAnimationState(movedThisFrame ? 1f : 0f, movedThisFrame, false);
    }

    void UpdateChase()
    {
        if (player == null)
        {
            currentState = State.Idle;
            patrolWaiting = true;
            return;
        }

        bool visible = CanSeePlayer();
        if (visible)
        {
            lastSeenPosition = player.position;
            lostSightTimer = 0f;
        }
        else
        {
            lostSightTimer += Time.deltaTime;
            if (lostSightTimer >= loseSightTime)
            {
                investigatePosition = lastSeenPosition;
                searchingAround = false;
                activeSearchDuration = searchDuration;
                currentState = State.Investigate;
                return;
            }
        }

        float distance = Vector3.Distance(transform.position, player.position);

        if (visible && distance <= attackRange)
        {
            currentState = State.Attack;
            return;
        }

        if (agent.enabled && agent.isOnNavMesh)
        {
            agent.isStopped = false;
            if (!agent.pathPending && (!agent.hasPath ||
                Vector3.Distance(agent.destination, lastSeenPosition) > 1f))
                agent.SetDestination(lastSeenPosition);
        }
        bool moving = movedThisFrame;
        SetAnimationState(moving ? 1f : 0f, moving, false);
    }

    void UpdateAttack()
    {
        if (player == null)
        {
            currentState = State.Idle;
            patrolWaiting = true;
            return;
        }

        float distance = Vector3.Distance(transform.position, player.position);
        if (distance > attackRange || !CanSeePlayer())
        {
            pendingHitAt = -1f;
            pendingTarget = null;
            currentState = State.Chase;
            SetAnimationState(0f, false, false);
            return;
        }

        if (agent.enabled && agent.isOnNavMesh)
        {
            agent.isStopped = true;
        }

        // 플레이어를 향해 부드럽게 회전
        Vector3 dir = player.position - transform.position;
        dir.y = 0f;
        if (dir != Vector3.zero)
        {
            Quaternion targetRot = Quaternion.LookRotation(dir);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, Time.deltaTime * rotateSpeed);
        }

        // 공격 애니메이션
        if (animator != null)
        {
            animator.SetFloat("Speed", 0f);
            animator.SetBool("isWalk", false);
            animator.SetBool("isAttack", true);

        }

        NetworkSpeed = 0f;
        NetworkIsWalking = false;
        NetworkIsAttacking = true;

        // 공격 쿨다운 및 데미지 로직 (오프라인 모드 대응 포함)
        if (pendingHitAt >= 0f && Time.time >= pendingHitAt)
        {
            if (pendingTarget == player && CanSeePlayer() &&
                Vector3.Distance(transform.position, player.position) <= attackRange &&
                NetworkClient.Instance != null && NetworkClient.Instance.offlineMode)
            {
                PlayerController victim = player.GetComponent<PlayerController>();
                if (victim != null && !victim.IsDeadState) victim.TakeDamage(damage, transform.position);
            }
            pendingHitAt = -1f;
            pendingTarget = null;
        }

        if (pendingHitAt < 0f && Time.time >= lastAttackTime + Mathf.Max(attackCooldown, AttackCycleSeconds))
        {
            PlayerRoleSetup roleSetup = player.GetComponent<PlayerRoleSetup>();
            if (roleSetup != null)
            {
                if (animator != null)
                {
                    int attackState = Animator.StringToHash("Base Layer.MonsterAttack");
                    if (animator.HasState(0, attackState))
                    {
                        animator.CrossFadeInFixedTime(attackState, 0.30f, 0, 0f);
                    }
                    else animator.SetTrigger("Attack");
                }
                pendingTarget = player;
                pendingHitAt = Time.time + AttackImpactSeconds;
                lastAttackTime = Time.time;
            }
        }
    }

    void OnNoiseHeard(Vector3 noisePos, float noiseAmount, GameObject source)
    {
        float distance = Vector3.Distance(transform.position, noisePos);
        float hearingRange = noiseAmount * hearingMultiplier;

        if (distance > hearingRange) return;

        // Once the target is in sight, footsteps must not interrupt an attack or chase.
        if ((currentState == State.Chase || currentState == State.Attack) && CanSeePlayer()) return;

        investigatePosition = noisePos;
        searchingAround = false;
        activeSearchDuration = searchDuration + (noiseAmount >= chaseNoiseThreshold ? 2f : 0f);

        if (source != null && source.CompareTag("Player"))
            player = source.transform;

        // Noise provides a location, not continuous knowledge of the player's position.
        currentState = State.Investigate;
    }

    public void HearNetworkNoise(Vector3 noisePos, float noiseAmount, GameObject source)
    {
        OnNoiseHeard(noisePos, noiseAmount, source);
    }

    bool TryFindReachablePoint(Vector3 center, float radius, out Vector3 destination)
    {
        for (int i = 0; i < 8; i++)
        {
            Vector2 offset = Random.insideUnitCircle * radius;
            NavMeshHit hit;
            if (!NavMesh.SamplePosition(center + new Vector3(offset.x, 0f, offset.y),
                                        out hit, 1.5f, agent.areaMask)) continue;
            NavMeshPath path = new NavMeshPath();
            if (agent.CalculatePath(hit.position, path) && path.status == NavMeshPathStatus.PathComplete)
            {
                destination = hit.position;
                return true;
            }
        }
        destination = center;
        return false;
    }

    Transform FindNearestVisiblePlayer()
    {
        Transform nearest = null;
        float nearestDistance = Mathf.Infinity;
        bool nearestTaunting = false;
        foreach (GameObject candidate in GameObject.FindGameObjectsWithTag("Player"))
        {
            PlayerController controller = candidate.GetComponent<PlayerController>();
            if (controller == null || controller.IsDeadState) continue;
            if (!CanSeePlayer(candidate.transform)) continue;
            float distance = Vector3.Distance(transform.position, candidate.transform.position);
            RunnerTaunt taunt = candidate.GetComponent<RunnerTaunt>();
            bool taunting = taunt != null && taunt.IsActive && distance <= 12f;
            if ((taunting && !nearestTaunting) || (taunting == nearestTaunting && distance < nearestDistance))
            {
                nearest = candidate.transform;
                nearestDistance = distance;
                nearestTaunting = taunting;
            }
        }
        return nearest;
    }

    bool CanSeePlayer()
    {
        return CanSeePlayer(player);
    }

    bool CanSeePlayer(Transform target)
    {
        if (target == null) return false;
        PlayerController targetController = target.GetComponent<PlayerController>();
        if (targetController == null || targetController.IsDeadState) return false;

        // 은신 중인 플레이어는 보지 못한 것으로 처리
        PlayerStealth stealth = target.GetComponent<PlayerStealth>();
        if (stealth != null && stealth.isStealth)
        {
            return false;
        }

        float distance = Vector3.Distance(transform.position, target.position);
        RunnerTaunt taunt = target.GetComponent<RunnerTaunt>();
        bool taunting = taunt != null && taunt.IsActive && distance <= 12f;
        if (!taunting && distance > sightRange) return false;

        Vector3 origin = transform.position + Vector3.up * 1.5f;
        Vector3 targetPoint = target.position + Vector3.up * 1.1f;
        Vector3 delta = targetPoint - origin;
        Vector3 planar = Vector3.ProjectOnPlane(delta, Vector3.up);
        if (!taunting && distance > attackRange && planar.sqrMagnitude > 0.001f &&
            Vector3.Angle(transform.forward, planar) > sightAngle * 0.5f) return false;

        if (Physics.Raycast(origin, delta.normalized, out RaycastHit hit, delta.magnitude,
                            ~0, QueryTriggerInteraction.Ignore))
        {
            return hit.collider.GetComponentInParent<PlayerController>() == targetController;
        }

        return false;
    }

    void SetAnimationState(float speed, bool isWalk, bool isAttack)
    {
        NetworkSpeed = speed;
        NetworkIsWalking = isWalk;
        NetworkIsAttacking = isAttack;
        if (animator != null)
        {
            animator.SetFloat("Speed", speed);
            animator.SetBool("isWalk", isWalk);
            animator.SetBool("isAttack", isAttack);
        }
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(transform.position, sightRange); // 시야 범위

        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(transform.position, attackRange); // 공격 범위
    }
}
