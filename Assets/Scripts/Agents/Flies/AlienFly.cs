using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Runs the small alien fly's resource-gathering, conflict, retreat, and recovery state machine.
/// </summary>
[RequireComponent(typeof(Animator), typeof(SpriteRenderer))]
public class AlienFly : MonoBehaviour
{
    private static readonly int AttackHash = Animator.StringToHash("triggerAttack");
    private static readonly int HurtHash = Animator.StringToHash("triggerHurt");

    public enum FlyState
    {
        SearchingForStone,
        Patrolling,
        MovingToStone,
        Harvesting,
        ReturningToGiant,
        Warning,
        Expelling,
        Avoiding,
        Recovering,
        Dead
    }

    private static readonly List<AlienFly> activeInstances = new List<AlienFly>();
    public static IReadOnlyList<AlienFly> ActiveInstances => activeInstances;

    [Header("State")]
    [SerializeField] private FlyState currentState = FlyState.SearchingForStone;

    [Header("Movement")]
    [SerializeField, Min(0.01f)] private float moveSpeed = 3.2f;
    [SerializeField, Min(0.001f)] private float arriveDistance = 0.12f;
    [SerializeField] private Camera sceneCamera;
    [SerializeField, Min(0f)] private float sceneEdgePadding = 0.75f;

    [Header("Patrol")]
    [SerializeField, Range(0f, 1f)] private float patrolChance = 0.45f;
    [SerializeField, Min(0f)] private float patrolHalfWidth = 3f;
    [SerializeField, Min(0.1f)] private float minimumPatrolDuration = 4f;
    [SerializeField, Min(0.1f)] private float maximumPatrolDuration = 8f;

    [Header("Harvesting")]
    [SerializeField, Min(0.1f)] private float harvestDuration = 6f;
    [SerializeField, Min(0.1f)] private float searchRetryInterval = 1f;
    [SerializeField, Range(0f, 1f)] private float metalHarvestChance = 0.5f;

    [Header("Conflict")]
    [SerializeField, Range(0f, 1f)] private float minimumAggressionResourceRatio = 0.3f;
    [SerializeField, Min(0f)] private float warningDistance = 1.5f;
    [SerializeField, Min(0f)] private float expelDistance = 0.75f;
    [SerializeField, Min(0f)] private float warningDuration = 1.2f;
    [SerializeField, Min(0f)] private float attackImpactTime = 0.75f;
    [SerializeField, Min(0f)] private float attackWindupDuration = 1.3f;
    [SerializeField, Min(0f)] private float conflictCooldown = 8f;
    [SerializeField, Min(0f)] private float attackDamage = 25f;
    [SerializeField, Range(0f, 1f)] private float noObserverAttackChance = 0.1f;
    [SerializeField, Min(0f)] private float noObserverDecisionCooldown = 16f;
    [SerializeField] private GameObject warningIndicator;

    [Header("Observer Influence")]
    [SerializeField, Min(0f)] private float observerInfluenceDistance = 2f;
    [SerializeField, Range(0f, 1f)] private float observerAttackChance = 0.4f;
    [SerializeField, Range(0f, 1f)] private float nearbyObserverAttackChance = 0.75f;
    [SerializeField, Min(0f)] private float observerDecisionCooldown = 8f;

    [Header("Health")]
    [SerializeField, Min(1f)] private float maximumHealth = 40f;
    [SerializeField, Min(0f)] private float currentHealth = 40f;
    [SerializeField, Range(0.05f, 0.95f)] private float retreatHealthRatio = 0.3f;
    [SerializeField, Min(0f)] private float recoveryPerSecond = 4f;
    [SerializeField, Range(0.1f, 1f)] private float resumeHealthRatio = 0.75f;

    [Header("Lifecycle")]
    [SerializeField, Min(1f)] private float maximumLifetime = 300f;
    [SerializeField, Min(0.1f)] private float deathCleanupDelay = 2f;

    [Header("References")]
    [SerializeField] private Animator animator;
    [SerializeField] private SpriteRenderer spriteRenderer;
    [SerializeField] private Sprite threatFrameSprite;

    private GiantFly giantFly;
    private ObserverBotManager observerBotManager;
    private ResourceNode resourceNode;
    private GuardBot nearbyGuard;
    private WorkerBot nearbyWorker;
    private bool targetingGuard;
    private float fixedY;
    private float stateTimer;
    private float conflictTimer;
    private float lifetimeRemaining;
    private float patrolTargetX;
    private bool carryingResource;
    private ResourceNode.ResourceType carriedResourceType;
    private bool attackStarted;
    private bool attackDamageApplied;
    private float attackElapsed;
    private SpriteRenderer threatFrameRenderer;

    public bool IsDead => currentState == FlyState.Dead;
    public bool IsTargetable => gameObject.activeInHierarchy && !IsDead;
    public bool CanBeEngagedByGuard =>
        IsTargetable &&
        currentState != FlyState.Avoiding &&
        currentState != FlyState.Recovering &&
        currentState != FlyState.Warning &&
        conflictTimer <= 0f;
    public bool IsThreateningRobots => currentState == FlyState.Warning || currentState == FlyState.Expelling;
    public bool IsPerformingAttack => currentState == FlyState.Expelling && attackStarted;
    public float HealthRatio => maximumHealth > 0f ? currentHealth / maximumHealth : 0f;
    public FlyState CurrentState => currentState;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetActiveInstances() => activeInstances.Clear();

    private void OnEnable() { if (!activeInstances.Contains(this)) activeInstances.Add(this); }

    private void Start()
    {
        if (animator == null) animator = GetComponent<Animator>();
        if (spriteRenderer == null) spriteRenderer = GetComponent<SpriteRenderer>();
        giantFly = FindFirstObjectByType<GiantFly>();
        observerBotManager = FindFirstObjectByType<ObserverBotManager>();
        if (sceneCamera == null) sceneCamera = Camera.main;
        fixedY = transform.position.y;
        currentHealth = Mathf.Clamp(currentHealth, 1f, maximumHealth);
        lifetimeRemaining = maximumLifetime;
        SetWarning(false);
        CreateThreatFrame();
        EnterSearch();
    }

    private void Update()
    {
        if (IsDead) return;

        lifetimeRemaining -= Time.deltaTime;
        conflictTimer = Mathf.Max(0f, conflictTimer - Time.deltaTime);
        if (lifetimeRemaining <= 0f) { Die(); return; }

        if (currentState != FlyState.Avoiding && currentState != FlyState.Recovering)
        {
            if (HealthRatio <= retreatHealthRatio) { EnterAvoiding(); }
            else if (currentState != FlyState.Warning &&
                     currentState != FlyState.Expelling &&
                     CanStartWarning())
            {
                EnterWarning();
            }
        }

        switch (currentState)
        {
            case FlyState.SearchingForStone: UpdateSearching(); break;
            case FlyState.Patrolling: UpdatePatrolling(); break;
            case FlyState.MovingToStone: UpdateMovingToStone(); break;
            case FlyState.Harvesting: UpdateHarvesting(); break;
            case FlyState.ReturningToGiant: UpdateReturning(); break;
            case FlyState.Warning: UpdateWarning(); break;
            case FlyState.Expelling: UpdateExpelling(); break;
            case FlyState.Avoiding: UpdateAvoiding(); break;
            case FlyState.Recovering: UpdateRecovering(); break;
        }
    }

    private bool CanStartWarning()
    {
        // Observer presence changes conflict probability but never bypasses range, resource,
        // target, or cooldown requirements.
        if (conflictTimer > 0f || !HasAggressionResources() || !SelectNearbyRobot()) return false;
        if (Mathf.Abs(transform.position.x - GetRobotX()) > warningDistance) return false;

        bool observerPresent = HasObserverPresent();
        bool observerNearby = observerPresent && ObserverBot.IsAnyActiveWithinX(
            transform.position.x,
            observerInfluenceDistance);
        float attackChance = !observerPresent
            ? noObserverAttackChance
            : observerNearby ? nearbyObserverAttackChance : observerAttackChance;

        if (Random.value > attackChance)
        {
            conflictTimer = observerPresent
                ? observerDecisionCooldown
                : noObserverDecisionCooldown;
            return false;
        }

        return true;
    }

    private bool HasObserverPresent()
    {
        ObserverSignalManager signalManager = ObserverSignalManager.Instance;
        if (signalManager != null && signalManager.hasObserverSignal) return true;

        if (observerBotManager == null)
            observerBotManager = FindFirstObjectByType<ObserverBotManager>();
        return observerBotManager != null && observerBotManager.ActiveCount > 0;
    }

    private bool HasAggressionResources()
    {
        if (giantFly == null) giantFly = FindFirstObjectByType<GiantFly>();
        return giantFly != null && giantFly.ProductionResourceRatio >= minimumAggressionResourceRatio;
    }

    private bool SelectNearbyRobot()
    {
        nearbyGuard = GuardBot.Instance;
        nearbyWorker = WorkerBot.Instance;
        float guardDistance = nearbyGuard != null && nearbyGuard.IsOperational
            ? Mathf.Abs(transform.position.x - nearbyGuard.transform.position.x)
            : float.MaxValue;
        float workerDistance = nearbyWorker != null && nearbyWorker.IsOperational
            ? Mathf.Abs(transform.position.x - nearbyWorker.transform.position.x)
            : float.MaxValue;
        targetingGuard = guardDistance <= workerDistance;
        return Mathf.Min(guardDistance, workerDistance) < float.MaxValue;
    }

    private bool HasOperationalRobotTarget()
    {
        return targetingGuard
            ? nearbyGuard != null && nearbyGuard.IsOperational
            : nearbyWorker != null && nearbyWorker.IsOperational;
    }

    private float GetRobotX()
    {
        return targetingGuard ? nearbyGuard.transform.position.x : nearbyWorker.transform.position.x;
    }

    private void UpdateSearching()
    {
        stateTimer -= Time.deltaTime;
        if (stateTimer > 0f) return;
        ResourceNode.ResourceType preferredType =
            Random.value < metalHarvestChance
                ? ResourceNode.ResourceType.Metal
                : ResourceNode.ResourceType.Stone;
        resourceNode = ResourceNode.FindNearestAvailable(preferredType, transform.position.x);
        if (resourceNode == null)
        {
            ResourceNode.ResourceType fallbackType =
                preferredType == ResourceNode.ResourceType.Metal
                    ? ResourceNode.ResourceType.Stone
                    : ResourceNode.ResourceType.Metal;
            resourceNode = ResourceNode.FindNearestAvailable(fallbackType, transform.position.x);
        }

        if (resourceNode == null) { stateTimer = searchRetryInterval; SetMoving(false); return; }
        currentState = FlyState.MovingToStone;
    }

    private void EnterPatrol()
    {
        currentState = FlyState.Patrolling;
        stateTimer = Random.Range(minimumPatrolDuration, maximumPatrolDuration);
        PickPatrolTarget();
    }

    private void UpdatePatrolling()
    {
        stateTimer -= Time.deltaTime;
        if (stateTimer <= 0f)
        {
            BeginHarvestSearch();
            return;
        }

        if (MoveToX(patrolTargetX)) PickPatrolTarget();
    }

    private void PickPatrolTarget()
    {
        float centerX = giantFly != null ? giantFly.transform.position.x : transform.position.x;
        patrolTargetX = centerX + Random.Range(-patrolHalfWidth, patrolHalfWidth);
    }

    private void UpdateMovingToStone()
    {
        if (resourceNode == null || !resourceNode.HasResources) { EnterSearch(); return; }
        if (MoveToX(resourceNode.transform.position.x))
        {
            currentState = FlyState.Harvesting;
            stateTimer = harvestDuration;
            SetMoving(false);
        }
    }

    private void UpdateHarvesting()
    {
        if (resourceNode == null) { EnterSearch(); return; }
        stateTimer -= Time.deltaTime;
        if (stateTimer > 0f) return;
        carriedResourceType = resourceNode.Type;
        carryingResource = resourceNode.TryHarvest(1);
        if (!carryingResource) { EnterSearch(); return; }
        currentState = FlyState.ReturningToGiant;
    }

    private void UpdateReturning()
    {
        if (giantFly == null) giantFly = FindFirstObjectByType<GiantFly>();
        if (giantFly == null) { EnterSearch(); return; }
        if (!MoveToX(giantFly.transform.position.x)) return;
        if (carryingResource)
        {
            if (carriedResourceType == ResourceNode.ResourceType.Metal)
                giantFly.StoreMetal(1);
            else
                giantFly.StoreStone(1);
        }
        carryingResource = false;
        EnterSearch();
    }

    private void EnterWarning()
    {
        currentState = FlyState.Warning;
        stateTimer = warningDuration;
        SetMoving(false);
        SetWarning(true);
        FactionDangerSystem.Instance?.ReportDanger(FactionDangerSystem.Faction.Robots, 0.6f);

        // Alert protection before damage happens, giving the Guard time to wake
        // and visibly respond instead of learning about the conflict afterwards.
        if (!targetingGuard)
            GuardBot.Instance?.ProtectWorker(this);
    }

    private void UpdateWarning()
    {
        stateTimer -= Time.deltaTime;
        if (!HasAggressionResources() ||
            !HasOperationalRobotTarget() ||
            Mathf.Abs(transform.position.x - GetRobotX()) > warningDistance)
        {
            FinishConflict();
            return;
        }
        if (stateTimer <= 0f)
        {
            SetWarning(false);
            currentState = FlyState.Expelling;
        }
    }

    private void UpdateExpelling()
    {
        // Once the attack begins, finish the whole clip before moving away.
        // The target may flee at the impact frame, but that must not cancel the
        // attack recovery frames or make the Fly slide away mid-animation.
        if (attackStarted)
        {
            attackElapsed += Time.deltaTime;

            if (!attackDamageApplied && attackElapsed >= attackImpactTime)
            {
                attackDamageApplied = true;
                if (targetingGuard)
                {
                    if (nearbyGuard != null) nearbyGuard.TakeDamage(attackDamage);
                }
                else
                {
                    if (nearbyWorker != null) nearbyWorker.TakeDamage(attackDamage, this);
                }
                FactionDangerSystem.Instance?.ReportDanger(FactionDangerSystem.Faction.Robots, 1f);
            }

            if (attackElapsed >= attackWindupDuration)
                FinishConflict();
            return;
        }

        if (!HasAggressionResources() || !HasOperationalRobotTarget()) { FinishConflict(); return; }
        if (Mathf.Abs(transform.position.x - GetRobotX()) > expelDistance)
        {
            MoveToX(GetRobotX());
            return;
        }

        attackStarted = true;
        attackDamageApplied = false;
        attackElapsed = 0f;
        SetMoving(false);
        if (animator != null) animator.SetTrigger(AttackHash);
    }

    private void FinishConflict()
    {
        attackStarted = false;
        attackDamageApplied = false;
        attackElapsed = 0f;
        SetWarning(false);
        conflictTimer = conflictCooldown;
        EnterAvoiding();
    }

    private void EnterAvoiding()
    {
        currentState = FlyState.Avoiding;
        SetWarning(false);
    }

    private void UpdateAvoiding()
    {
        if (giantFly == null) giantFly = FindFirstObjectByType<GiantFly>();
        float safeX = giantFly != null ? giantFly.transform.position.x : transform.position.x - 2f;
        if (MoveToX(safeX))
        {
            currentState = FlyState.Recovering;
            SetMoving(false);
        }
    }

    private void UpdateRecovering()
    {
        currentHealth = Mathf.Min(maximumHealth, currentHealth + recoveryPerSecond * Time.deltaTime);
        if (HealthRatio >= resumeHealthRatio && conflictTimer <= 0f) EnterSearch();
    }

    private bool MoveToX(float destinationX)
    {
        destinationX = ClampToSceneX(destinationX);
        float oldX = transform.position.x;
        float newX = Mathf.MoveTowards(oldX, destinationX, moveSpeed * Time.deltaTime);
        transform.position = new Vector3(newX, fixedY, transform.position.z);
        float delta = newX - oldX;
        if (Mathf.Abs(delta) > 0.001f) spriteRenderer.flipX = delta < 0f;
        bool arrived = Mathf.Abs(newX - destinationX) <= arriveDistance;
        SetMoving(!arrived);
        return arrived;
    }

    private float ClampToSceneX(float worldX)
    {
        Camera activeCamera = sceneCamera != null ? sceneCamera : Camera.main;
        if (activeCamera == null || !activeCamera.orthographic)
            return worldX;

        float halfWidth = activeCamera.orthographicSize * activeCamera.aspect;
        float left = activeCamera.transform.position.x - halfWidth + sceneEdgePadding;
        float right = activeCamera.transform.position.x + halfWidth - sceneEdgePadding;
        return right >= left ? Mathf.Clamp(worldX, left, right) : activeCamera.transform.position.x;
    }

    private void EnterSearch()
    {
        if (Random.value < patrolChance)
        {
            EnterPatrol();
            return;
        }

        BeginHarvestSearch();
    }

    private void BeginHarvestSearch()
    {
        currentState = FlyState.SearchingForStone;
        resourceNode = null;
        stateTimer = 0f;
        SetMoving(false);
    }

    public void TakeDamage(float damage)
    {
        if (IsDead) return;
        float appliedDamage = Mathf.Max(0f, damage);
        if (appliedDamage <= 0f) return;

        currentHealth = Mathf.Max(0f, currentHealth - appliedDamage);
        FactionDangerSystem.Instance?.ReportDanger(FactionDangerSystem.Faction.Flies, 1f);
        if (currentHealth <= 0f) Die();
        else
        {
            if (animator != null) animator.SetTrigger(HurtHash);
            if (HealthRatio <= retreatHealthRatio) EnterAvoiding();
        }
    }

    public void ExpelFromRobot(float damage)
    {
        TakeDamage(damage);
        if (IsDead) return;
        conflictTimer = Mathf.Max(conflictTimer, conflictCooldown);
        EnterAvoiding();
    }

    public void Die()
    {
        if (IsDead) return;
        currentState = FlyState.Dead;
        activeInstances.Remove(this);
        if (threatFrameRenderer != null) threatFrameRenderer.enabled = false;
        SetWarning(false);
        SetMoving(false);
        if (animator != null) animator.SetTrigger("triggerDeath");

        // Keep the animation event for precise timing, but never depend on it
        // for cleanup. A missing event must not accumulate dead Fly objects
        // during a long exhibition run.
        Destroy(gameObject, deathCleanupDelay);
    }

    public void OnDeathAnimationFinished() => Destroy(gameObject);

    private void SetMoving(bool value)
    {
        if (animator != null) animator.SetBool("isMoving", value);
    }

    private void SetWarning(bool value)
    {
        if (warningIndicator != null) warningIndicator.SetActive(value);
    }

    private void CreateThreatFrame()
    {
        if (threatFrameSprite == null || spriteRenderer == null) return;

        GameObject frameObject = new GameObject("Threat Frame");
        frameObject.transform.SetParent(transform, false);

        threatFrameRenderer = frameObject.AddComponent<SpriteRenderer>();
        threatFrameRenderer.sprite = threatFrameSprite;
        threatFrameRenderer.sortingLayerID = spriteRenderer.sortingLayerID;
        threatFrameRenderer.sortingOrder = spriteRenderer.sortingOrder + 1;
        threatFrameRenderer.maskInteraction = spriteRenderer.maskInteraction;
    }

    private void OnDisable() => activeInstances.Remove(this);

    private void OnValidate()
    {
        moveSpeed = Mathf.Max(0.01f, moveSpeed);
        arriveDistance = Mathf.Max(0.001f, arriveDistance);
        harvestDuration = Mathf.Max(0.1f, harvestDuration);
        searchRetryInterval = Mathf.Max(0.1f, searchRetryInterval);
        maximumHealth = Mathf.Max(1f, maximumHealth);
        currentHealth = Mathf.Clamp(currentHealth, 0f, maximumHealth);
        maximumLifetime = Mathf.Max(1f, maximumLifetime);
        deathCleanupDelay = Mathf.Max(0.1f, deathCleanupDelay);
        sceneEdgePadding = Mathf.Max(0f, sceneEdgePadding);
        metalHarvestChance = Mathf.Clamp01(metalHarvestChance);
        minimumAggressionResourceRatio = Mathf.Clamp01(minimumAggressionResourceRatio);
        noObserverAttackChance = Mathf.Clamp01(noObserverAttackChance);
        noObserverDecisionCooldown = Mathf.Max(0f, noObserverDecisionCooldown);
        observerInfluenceDistance = Mathf.Max(0f, observerInfluenceDistance);
        observerAttackChance = Mathf.Clamp01(observerAttackChance);
        nearbyObserverAttackChance = Mathf.Clamp(nearbyObserverAttackChance, observerAttackChance, 1f);
        observerDecisionCooldown = Mathf.Max(0f, observerDecisionCooldown);
        conflictCooldown = Mathf.Max(0f, conflictCooldown);
        attackWindupDuration = Mathf.Max(0f, attackWindupDuration);
        attackImpactTime = Mathf.Clamp(attackImpactTime, 0f, attackWindupDuration);
        patrolHalfWidth = Mathf.Max(0f, patrolHalfWidth);
        minimumPatrolDuration = Mathf.Max(0.1f, minimumPatrolDuration);
        maximumPatrolDuration = Mathf.Max(minimumPatrolDuration, maximumPatrolDuration);
    }
}
