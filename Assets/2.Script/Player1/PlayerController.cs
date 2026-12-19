using UnityEngine;
using UnityEngine.UI;

[RequireComponent(typeof(CharacterController))]
public class PlayerController : MonoBehaviour
{
    private PlayerNoiseEmitter noiseEmitter;
    private AudioSource hitSpeaker;
    private static AudioClip hitClip;
    private static AudioClip[] painClips;
    private int nextPainClip;

    [Header("Network")]
    public bool isLocalPlayer = true;

    [Header("Movement")]
    public float walkSpeed = 3f;
    public float runSpeed = 6f;

    [Header("Jump & Gravity")]
    public float jumpHeight = 1.5f;
    public float gravity = -9.81f;

    [Header("Jump Tuning")]
    public float coyoteTime = 0.1f;
    private float coyoteTimer;

    [Header("Health")]
    public int maxHealth = 100;
    [SerializeField] private int currentHp;

    [Header("Stamina")]
    public float maxStamina = 100f;
    public float currentStamina = 100f;
    public float staminaDrainPerSecond = 20f;
    public float staminaRecoveryPerSecond = 15f;

    [Header("UI")]
    public Slider hpSlider;
    public Slider staminaSlider;

    private CharacterController controller;
    private Animator animator;

    private Vector3 horizontalMove; //  [변경] 수평 이동 속도를 임시 저장할 변수
    private Vector3 velocity;
    private bool isGrounded;
    private bool isRunning;
    private bool isCrouching;
    private bool isDead;
    private bool isDowned;
    private float downedEndsAt;
    public float crawlSpeed = 0.5f;
    public float crawlDuration = 60f;
    private bool canRun = true;

    // NetworkClient가 읽을 애니메이션/상태값
    public float CurrentAnimSpeed { get; private set; }
    public bool IsRunningState => isRunning;
    public bool IsCrouchingState => isCrouching;
    public bool IsGroundedState => isGrounded;
    public int JumpSequence { get; private set; }
    public bool IsDeadState => isDead;
    public bool IsFullyDeadState => isDead && !isDowned;
    public bool IsDownedState => isDowned;
    public int CurrentHp => currentHp;

    void Awake()
    {
        controller = GetComponent<CharacterController>();
        animator = GetComponent<Animator>();
        if (animator == null) animator = GetComponentInChildren<Animator>();
        noiseEmitter = GetComponent<PlayerNoiseEmitter>();
        if (hitClip == null) hitClip = Resources.Load<AudioClip>("Audio/Combat/PlayerHit");
        if (painClips == null) painClips = Resources.LoadAll<AudioClip>("Audio/Combat/Pain");
        hitSpeaker = gameObject.AddComponent<AudioSource>();
        hitSpeaker.playOnAwake = false;
        hitSpeaker.rolloffMode = AudioRolloffMode.Logarithmic;
        hitSpeaker.minDistance = 2f;
        hitSpeaker.maxDistance = 14f;
        hitSpeaker.dopplerLevel = 0f;

        currentHp = maxHealth;
        currentStamina = maxStamina;

        if (hpSlider != null)
        {
            hpSlider.maxValue = maxHealth;
            hpSlider.value = currentHp;
        }

        if (staminaSlider != null)
        {
            staminaSlider.maxValue = maxStamina;
            staminaSlider.value = currentStamina;
        }

        UpdateUI();
    }

    void Start()
    {
        if (isLocalPlayer)
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }
    }

    void Update()
    {
        if (isDowned && (NetworkClient.Instance == null || NetworkClient.Instance.offlineMode) &&
            Time.unscaledTime >= downedEndsAt)
            CompleteDeath();

        if (isDowned && animator != null && animator.GetFloat("Speed") > 0.1f &&
            animator.GetCurrentAnimatorStateInfo(0).IsName("Low Crawl") &&
            animator.GetCurrentAnimatorStateInfo(0).normalizedTime >= 1f)
            animator.Play("Low Crawl", 0, 0f);

        if (!isLocalPlayer)
            return;

        if (!isDead)
        {
            HandleCrouch();
            HandleMovement();
            HandleStamina();

            // Local debug keys must not change health outside server authority.
            if (NetworkClient.Instance != null && NetworkClient.Instance.offlineMode)
            {
                if (Input.GetKeyDown(KeyCode.H)) TakeDamage(10);
                if (Input.GetKeyDown(KeyCode.K)) Die();
            }
        }
        else if (isDowned)
        {
            Vector3 input = Vector3.ClampMagnitude(transform.right * Input.GetAxis("Horizontal") +
                transform.forward * Input.GetAxis("Vertical"), 1f);
            horizontalMove = input * crawlSpeed;
            CurrentAnimSpeed = input.magnitude;
            if (animator != null) animator.SetFloat("Speed", CurrentAnimSpeed);
        }
        else
        {
            horizontalMove = Vector3.zero;
            return;
        }

        // 수평 이동과 수직 이동을 계산한 뒤, 항상 마지막에 최종 Move()를 처리합니다.
        HandleJumpAndGravity();
    }

    void LateUpdate()
    {
        if (!isDowned || animator == null ||
            !animator.GetCurrentAnimatorStateInfo(0).IsName("Low Crawl")) return;
        animator.speed = animator.GetFloat("Speed") > 0.1f ? 1f : 0f;
    }

    void UpdateUI()
    {
        if (hpSlider != null)
            hpSlider.value = currentHp;

        if (staminaSlider != null)
            staminaSlider.value = currentStamina;
    }

    void HandleMovement()
    {
        if (controller == null || !controller.enabled)
            return;

        float x = Input.GetAxis("Horizontal");
        float z = Input.GetAxis("Vertical");

        Vector3 move = Vector3.ClampMagnitude(transform.right * x + transform.forward * z, 1f);

        bool hasInput = move.magnitude > 0.1f;
        bool runInput = Input.GetKey(KeyCode.LeftShift);

        isRunning = runInput && hasInput && canRun && currentStamina > 0f && !isCrouching;

        float speed = isRunning ? runSpeed : walkSpeed * (isCrouching ? 0.8f : 1f);

        //  [수정] 여기서 직접 Move하지 않고, 속도만 계산해서 저장합니다.
        horizontalMove = move * speed;

        CurrentAnimSpeed = Mathf.Clamp01(move.magnitude);

        if (animator != null)
        {
            animator.SetFloat("Speed", CurrentAnimSpeed);
            animator.SetBool("IsRunning", isRunning);
            animator.SetBool("isCrouching", isCrouching);
        }
    }

    void HandleStamina()
    {
        NetworkClient network = NetworkClient.Instance;
        OfflineTestLighting testMode = network != null && network.offlineMode
            ? network.GetComponent<OfflineTestLighting>() : null;
        if (testMode != null && testMode.IsActive)
        {
            currentStamina = maxStamina;
            canRun = true;
            UpdateUI();
            return;
        }
        if (!Input.GetKey(KeyCode.LeftShift))
            canRun = true;

        if (isRunning)
        {
            currentStamina -= staminaDrainPerSecond * Time.deltaTime;

            if (currentStamina <= 0f)
            {
                currentStamina = 0f;
                canRun = false;
                isRunning = false;
            }
        }
        else
        {
            currentStamina += staminaRecoveryPerSecond * Time.deltaTime;

            if (currentStamina >= maxStamina)
                currentStamina = maxStamina;

        }

        UpdateUI();
    }

    void HandleJumpAndGravity()
    {
        if (controller == null || !controller.enabled)
            return;

        // 단 한 번만 Move가 돌기 때문에 이 값이 정확하게 체크됩니다.
        isGrounded = controller.isGrounded;

        if (animator != null)
        {
            //  [추가] 애니메이터에 현재 땅에 닿아있는지 상태를 계속 쏴줍니다.
            animator.SetBool("isGrounded", isGrounded);
        }

        if (isGrounded)
        {
            coyoteTimer = coyoteTime;

            if (velocity.y < 0)
                velocity.y = -2f;
        }
        else
        {
            coyoteTimer -= Time.deltaTime;
        }

        // 점프 입력
        if (isLocalPlayer && !isDead && Input.GetKeyDown(KeyCode.Space) && coyoteTimer > 0f && (PowerRestoration.Instance == null || !PowerRestoration.Instance.BlocksJump))
        {
            velocity.y = Mathf.Sqrt(jumpHeight * -2f * gravity);
            coyoteTimer = 0f;
            JumpSequence++;

            //  [추가] 점프하는 순간 애니메이터에 Jump 트리거를 날려줍니다.
            if (animator != null)
            {
                animator.SetTrigger("Jump");
            }

            if (noiseEmitter != null)
            {
                noiseEmitter.EmitJumpNoise();
            }
        }

        velocity.y += gravity * Time.deltaTime;

        //  [수정] 수평 이동 속도와 중력/점프 속도를 합쳐서 프레임당 딱 한 번만 Move를 실행합니다.
        Vector3 finalMove = horizontalMove + velocity;
        Vector3 displacement = finalMove * Time.deltaTime;
        if (displacement.y > 0f)
        {
            // A one-sided horizontal MeshCollider can be crossed from below.
            // Its upward-facing surface is still raycastable from above.
            float headY = controller.bounds.max.y;
            Vector3 rayOrigin = new Vector3(transform.position.x,
                headY + displacement.y + 0.05f, transform.position.z);
            float rayLength = displacement.y + 0.08f;
            foreach (RaycastHit hit in Physics.RaycastAll(rayOrigin, Vector3.down, rayLength,
                         ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider.transform.IsChildOf(transform) || hit.normal.y < 0.7f ||
                    hit.point.y < headY - 0.02f) continue;
                displacement.y = Mathf.Min(displacement.y,
                    Mathf.Max(0f, hit.point.y - headY - 0.02f));
            }
            if (displacement.y < finalMove.y * Time.deltaTime - 0.001f)
                velocity.y = 0f;
        }
        CollisionFlags collisions = controller.Move(displacement);
        if ((collisions & CollisionFlags.Above) != 0 && velocity.y > 0f)
            velocity.y = 0f;
    }

    void HandleCrouch()
    {
        if (Input.GetKeyDown(KeyCode.C))
        {
            isCrouching = !isCrouching;

            if (isCrouching)
                isRunning = false;

            if (animator != null)
                animator.SetBool("isCrouching", isCrouching);
        }
    }

    public void TakeDamage(int damage) => TakeDamage(damage, null);

    public void TakeDamage(int damage, Vector3? source)
    {
        if (isDead) return;

        int previousHealth = currentHp;
        currentHp -= damage;

        if (currentHp < 0)
            currentHp = 0;

        if (currentHp < previousHealth && isLocalPlayer)
        {
            Vector2 direction = Vector2.zero;
            Camera view = GetComponentInChildren<Camera>();
            if (view == null || !view.isActiveAndEnabled) view = Camera.main;
            if (source.HasValue && view != null)
            {
                Vector3 delta = source.Value - transform.position;
                Vector3 local = Quaternion.Euler(0f, -view.transform.eulerAngles.y, 0f) * delta;
                direction = new Vector2(local.x, local.z);
            }
            GamePresentation.Ensure().FlashDamage(direction, (previousHealth - currentHp) / (float)Mathf.Max(1, maxHealth));
        }

        if (currentHp < previousHealth)
        {
            // Local damage is clear in the mix; teammates' hits remain positional.
            hitSpeaker.spatialBlend = isLocalPlayer ? 0f : 1f;
            if (hitClip != null)
                hitSpeaker.PlayOneShot(hitClip, isLocalPlayer ? 0.65f : 0.8f);
            // Alternate short nonverbal grunts so repeated hits sound less identical.
            if (painClips != null && painClips.Length > 0)
                StartCoroutine(PlayPainAfterImpact(painClips[nextPainClip++ % painClips.Length],
                    isLocalPlayer ? 0.48f : 0.62f));
        }

        if (currentHp <= 0)
        {
            Die();
            return;
        }

        if (currentHp < previousHealth && animator != null)
        {
            animator.SetTrigger("Hit");
            Debug.Log("Player Hit! Current Health: " + currentHp);
        }

        UpdateUI();
    }

    System.Collections.IEnumerator PlayPainAfterImpact(AudioClip clip, float volume)
    {
        yield return new WaitForSecondsRealtime(0.065f);
        if (clip != null) hitSpeaker.PlayOneShot(clip, volume);
    }

    public void HealToFull()
    {
        if (isDead) return;

        currentHp = maxHealth;
        UpdateUI();

        Debug.Log(gameObject.name + " 체력 전부 회복: " + currentHp);
    }

    public void SetHp(int newHp)
    {
        currentHp = newHp;

        if (currentHp > maxHealth)
            currentHp = maxHealth;

        if (currentHp <= 0)
            Die();

        UpdateUI();
        Debug.Log($"[서버 동기화] {gameObject.name} 체력 갱신: {currentHp}");
    }

    void Die()
    {
        EnterDowned(crawlDuration);
    }

    public void EnterDowned(float seconds)
    {
        if (isDead && !isDowned) return;
        if (isDowned)
        {
            downedEndsAt = Mathf.Max(downedEndsAt, Time.unscaledTime + Mathf.Max(0f, seconds));
            if (isLocalPlayer)
                GamePresentation.Ensure().SetDownedTime(downedEndsAt - Time.unscaledTime);
            return;
        }
        isDead = true;
        isDowned = true;
        downedEndsAt = Time.unscaledTime + Mathf.Max(0f, seconds);
        isRunning = false;
        isCrouching = false;
        CurrentAnimSpeed = 0f;

        horizontalMove = Vector3.zero;
        velocity = Vector3.zero;
        velocity.y = -2f;

        if (animator != null)
        {
            animator.speed = 1f;
            animator.SetFloat("Speed", 0f);
            animator.SetBool("IsRunning", false);
            animator.SetBool("isCrouching", false);
            animator.SetBool("isDead", false);
            animator.SetBool("isDowned", true);
        }

        currentHp = 0;
        UpdateUI();
        if (isLocalPlayer)
            GamePresentation.Ensure().SetDownedTime(downedEndsAt - Time.unscaledTime);
    }

    public void CompleteDeath()
    {
        if (!isDowned) return;
        isDowned = false;
        horizontalMove = Vector3.zero;
        CurrentAnimSpeed = 0f;
        if (animator != null)
        {
            animator.speed = 1f;
            animator.SetBool("isDowned", false);
            animator.SetBool("isDead", true);
            animator.SetFloat("Speed", 0f);
        }
        if (isLocalPlayer && GamePresentation.Instance != null)
        {
            GamePresentation.Instance.SetDowned(false);
            GamePresentation.Instance.SetDeathBlackout(true);
        }
        if (isLocalPlayer && NetworkClient.Instance != null && NetworkClient.Instance.offlineMode)
            StartCoroutine(ShowOfflineDefeatAfterBlackout());
    }

    System.Collections.IEnumerator ShowOfflineDefeatAfterBlackout()
    {
        yield return new WaitForSecondsRealtime(2.8f);
        if (IsFullyDeadState) ClueManager.NotifyOfflineDeath(this);
    }

    public bool IsRunning()
    {
        return isRunning;
    }

    public bool IsDead()
    {
        return isDead;
    }

    public void Revive()
    {
        isDead = false;
        isDowned = false;
        currentHp = maxHealth;
        currentStamina = maxStamina;

        if (animator != null)
        {
            animator.speed = 1f;
            animator.SetBool("isDead", false);
            animator.SetBool("isDowned", false);
            animator.Play("Idle", 0, 0f);
            animator.SetFloat("Speed", 0f);
        }

        horizontalMove = Vector3.zero;
        velocity = Vector3.zero;

        UpdateUI();
        if (isLocalPlayer && GamePresentation.Instance != null)
        {
            GamePresentation.Instance.SetDowned(false);
            GamePresentation.Instance.SetDeathBlackout(false);
        }

        Debug.Log(gameObject.name + "이(가) 완전히 부활하여 다시 움직일 수 있습니다!");
    }

    public void BindUI(Slider newHpSlider, Slider newStaminaSlider)
    {
        hpSlider = newHpSlider;
        staminaSlider = newStaminaSlider;

        if (hpSlider != null)
        {
            hpSlider.maxValue = maxHealth;
            hpSlider.value = currentHp;
        }

        if (staminaSlider != null)
        {
            staminaSlider.maxValue = maxStamina;
            staminaSlider.value = currentStamina;
        }

        UpdateUI();
    }

    // 이 함수는 PlayerRoleSetup 후 호출되도록 연동합니다.
    public void InitializeStatsByRole(PlayerRole role)
    {
        if (role == PlayerRole.Runner)
        {
            // 런너 전용 스탯으로 덮어쓰기
            walkSpeed = 4.5f;       // 기본(3f)보다 빠름
            runSpeed = 8.5f;          // 기본(6f)보다 빠름
            maxStamina = 150f;      // 기본(100f)보다 많음
            staminaRecoveryPerSecond = 25f; // 회복 속도 증가
            maxHealth = 80;         // 밸런스를 위한 체력 페널티

            currentHp = maxHealth;
            currentStamina = maxStamina;
            UpdateUI();
        }
    }
}