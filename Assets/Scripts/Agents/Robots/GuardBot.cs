using UnityEngine;
using UnityEngine.Serialization;

/// <summary>
/// Coordinates the guard robot's patrol, combat, charging, sleeping, and repair priorities.
/// </summary>
[RequireComponent(typeof(Animator), typeof(SpriteRenderer))]
public class GuardBot : MonoBehaviour, IBaseDoorAgent
{
    private static readonly int AttackHash = Animator.StringToHash("triggerAttack");
    private static readonly int HurtHash = Animator.StringToHash("triggerHurt");
    private static readonly int SleepStateHash = Animator.StringToHash("sleep");
    private static readonly int WakeStateHash = Animator.StringToHash("wake");

    public static GuardBot Instance { get; private set; }

    public enum GuardState
    {
        Sleeping,
        Waking,
        MovingToPatrolRegion,
        MovingToThreat,
        DrivingOffThreat,
        WatchingAfterConflict,
        MovingToCharger,
        Charging,
        MovingToRepair,
        Repairing,
        StandingWatch,
        LookingAround
    }

    [Header("State")]
    public GuardState currentState = GuardState.Sleeping;
    public bool startSleeping = true;
    public bool startInsideBase = true;

    [Header("Movement")]
    public float moveSpeed = 2.8f;
    public float arriveDistance = 0.05f;
    public Camera sceneCamera;
    [Min(0f)] public float sceneEdgePadding = 0.75f;
    public float attackRange = 0.25f;
    [FormerlySerializedAs("driveOffDuration")]
    public float attackImpactDelay = 0.55f;
    public float postConflictWatchDuration = 8f;

    [Header("Watch Routine")]
    [Min(0.1f)] public float patrolDuration = 15f;
    [Min(0.1f)] public float sleepDuration = 10f;
    public float minimumLookInterval = 5f;
    public float maximumLookInterval = 10f;
    public float lookDuration = 0.8f;
    public float awarenessDistance = 3f;
    public float watchBatteryDrainPerSecond = 2f;
    [Min(0f)] public float idlePatrolDistance = 2f;
    [Min(0f)] public float minimumPatrolPause = 1.5f;
    [Min(0f)] public float maximumPatrolPause = 3f;

    [Header("Observer Influence")]
    [Min(1f)] public float observerPatrolDurationMultiplier = 1.5f;

    [Header("Battery")]
    public float maxBattery = 160f;
    public float currentBattery = 160f;
    public float lowBatteryThreshold = 20f;
    public float batteryDrainPerSecond = 2.8f;
    public float chargeRatePerSecond = 25f;
    public float chargingDuration = 10f;

    [Header("Integrity and Protection")]
    public float maximumIntegrity = 100f;
    public float currentIntegrity = 100f;
    public float attackDamage = 16f;
    public float combatCooldown = 6f;
    public float repairDuration = 6f;
    public float hurtAnimationDuration = 0.5f;
    public float wakeAnimationFailsafe = 3f;
    [Min(0f)] public float transitionAnimationPadding = 0.15f;
    public BaseDoorController baseDoor;

    [Header("Scene References")]
    [FormerlySerializedAs("homePoint")]
    public Transform basePatrolPoint;
    public Transform fighterPatrolPoint;
    public Transform chargerPoint;
    public BatteryStation batteryStation;
    public Animator animator;
    public SpriteRenderer spriteRenderer;
    public Sprite chargingStatusSprite;
    public Vector2 statusIconOffset = new Vector2(0f, 1.5f);
    [Min(0.05f)] public float statusIconBlinkInterval = 0.3f;

    private AlienFly currentThreat;
    private float fixedY;
    private float targetX;
    private float stateTimer;
    private float watchTimer;
    private float lookTimer;
    private float combatTimer;
    private float idlePatrolOriginX;
    private float idlePatrolTargetX;
    private float idlePatrolPauseTimer;
    private float idlePatrolDirection = 1f;
    private bool observerPatrolBonusApplied;
    private bool attackAnimationStarted;
    private float wakeFailsafeTimer;
    private float sleepEntryTimer;
    private bool sleepEntryLocked;
    private bool wakePendingAfterSleep;
    private bool chargePendingAfterWake;
    private bool repairPendingAfterWake;
    private SpriteRenderer overheadStatusRenderer;
    private bool hasStarted;
    private bool sleepingForDepletedBattery;
    private double nextBoundaryWarningTime;

    public bool IsOperational => currentIntegrity > 0f &&
                                 currentState != GuardState.MovingToRepair &&
                                 currentState != GuardState.Repairing;
    public bool CanUseBaseDoor => isActiveAndEnabled;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetInstance() => Instance = null;

    private void Awake() => Instance = this;

    private void OnEnable()
    {
        Instance = this;
        if (!hasStarted || currentState != GuardState.Repairing ||
            spriteRenderer == null || spriteRenderer.enabled)
            return;

        // OnDisable cancels delayed calls. Restore whichever safe base action
        // was pending if this object is enabled again during a long session.
        if (currentIntegrity <= 0f)
            Invoke(nameof(FinishRepair), repairDuration);
        else
            Invoke(nameof(RequestInitialDeploymentExit), 0.05f);
    }

    private void Start()
    {
        if (animator == null) animator = GetComponent<Animator>();
        if (spriteRenderer == null) spriteRenderer = GetComponent<SpriteRenderer>();
        if (baseDoor == null) baseDoor = FindFirstObjectByType<BaseDoorController>();
        if (batteryStation == null && chargerPoint != null) batteryStation = chargerPoint.GetComponent<BatteryStation>();
        if (batteryStation == null) batteryStation = FindFirstObjectByType<BatteryStation>();
        if (sceneCamera == null) sceneCamera = Camera.main;
        CreateOverheadStatusIcon();
        hasStarted = true;

        fixedY = transform.position.y;

        if (startInsideBase && baseDoor != null)
        {
            currentState = GuardState.Repairing;
            transform.position = new Vector3(baseDoor.DoorwayPosition.x, fixedY, transform.position.z);
            spriteRenderer.enabled = false;
            SetMovingAnimation(false);
            // Worker registers first; Guard joins the same door queue just after it.
            Invoke(nameof(RequestInitialDeploymentExit), 0.05f);
            return;
        }

        if (startSleeping) EnterSleeping();
        else BeginRandomPatrol();
    }

    private void Update()
    {
        UpdateOverheadStatusIcon();
        combatTimer = Mathf.Max(0f, combatTimer - Time.deltaTime);

        // Resolve unavailable charging and critical integrity before normal patrol or combat.
        // Wake flags preserve the requested high-priority action through the sleep animation.
        if (currentBattery <= 0f && batteryStation != null && batteryStation.IsDamaged &&
            currentState != GuardState.Sleeping && currentState != GuardState.Waking &&
            currentState != GuardState.MovingToRepair && currentState != GuardState.Repairing)
        {
            chargePendingAfterWake = false;
            EnterSleeping(true);
        }

        // Every awake stationary state consumes a smaller amount of power.
        // Moving states already use the full movement drain in their own update.
        if (currentState == GuardState.Waking ||
            currentState == GuardState.DrivingOffThreat ||
            currentState == GuardState.WatchingAfterConflict)
            DrainWatchBattery();

        if ((currentState == GuardState.Sleeping ||
             currentState == GuardState.StandingWatch ||
             currentState == GuardState.LookingAround) &&
            currentBattery <= lowBatteryThreshold &&
            (batteryStation == null || !batteryStation.IsDamaged))
        {
            if (currentState == GuardState.Sleeping)
            {
                chargePendingAfterWake = true;
                RequestWakeFromSleep();
            }
            else
                GoToCharger();
        }

        if (currentIntegrity <= 0f && currentState != GuardState.MovingToRepair && currentState != GuardState.Repairing)
        {
            if (currentState == GuardState.Sleeping || currentState == GuardState.Waking)
            {
                repairPendingAfterWake = true;
                if (currentState == GuardState.Sleeping) RequestWakeFromSleep();
            }
            else
                BeginRepair();
        }

        // Only the active state advances below; transition helpers reset their own timers and poses.
        switch (currentState)
        {
            case GuardState.Sleeping:
                UpdateSleeping();
                break;
            case GuardState.Waking:
                UpdateWaking();
                break;
            case GuardState.StandingWatch:
                UpdateStandingWatch();
                break;
            case GuardState.LookingAround:
                UpdateLookingAround();
                break;
            case GuardState.MovingToPatrolRegion:
                UpdateMovingToPatrolRegion();
                break;
            case GuardState.MovingToThreat:
                UpdateMovingToThreat();
                break;
            case GuardState.DrivingOffThreat:
                UpdateDrivingOffThreat();
                break;
            case GuardState.WatchingAfterConflict:
                UpdateWatchingAfterConflict();
                break;
            case GuardState.MovingToCharger:
                UpdateMovingToCharger();
                break;
            case GuardState.Charging:
                UpdateCharging();
                break;
            case GuardState.MovingToRepair:
                UpdateMovingToRepair();
                break;
        }
    }

    private void RequestInitialDeploymentExit()
    {
        if (baseDoor != null && baseDoor.RequestExit(this)) return;
        spriteRenderer.enabled = true;
        BeginRandomPatrol(true);
    }

    public void ProtectWorker(AlienFly attacker)
    {
        if (!IsOperational) return;

        if (attacker != null && attacker.IsTargetable)
            currentThreat = attacker;
        else
            currentThreat = FindNearestFlyToWorker();

        if (currentThreat == null) return;

        if (currentState == GuardState.Sleeping)
        {
            RequestWakeFromSleep();
            return;
        }

        if (currentState != GuardState.Waking)
            MoveToThreat();
    }

    private void UpdateWaking()
    {
        wakeFailsafeTimer -= Time.deltaTime;
        if (animator != null)
        {
            AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(0);
            if (state.shortNameHash == WakeStateHash && state.normalizedTime < 1f && wakeFailsafeTimer > 0f)
                return;
        }
        else if (wakeFailsafeTimer > 0f)
            return;

        CompleteWakeTransition();
    }

    private AlienFly FindNearestFlyToWorker()
    {
        WorkerBot worker = WorkerBot.Instance;
        if (worker == null) return null;

        AlienFly nearest = null;
        float bestDistance = float.MaxValue;
        foreach (AlienFly fly in AlienFly.ActiveInstances)
        {
            if (fly == null || !fly.IsTargetable) continue;
            float distance = Mathf.Abs(fly.transform.position.x - worker.transform.position.x);
            if (distance >= bestDistance) continue;
            bestDistance = distance;
            nearest = fly;
        }
        return nearest;
    }

    private void MoveToThreat()
    {
        if (currentThreat == null || !currentThreat.IsTargetable)
        {
            MoveToNearestPatrolRegion();
            return;
        }

        currentState = GuardState.MovingToThreat;
        attackAnimationStarted = false;
        PlayMoveImmediately();
    }

    private void UpdateMovingToThreat()
    {
        if (currentThreat == null || !currentThreat.IsTargetable)
        {
            currentThreat = null;
            MoveToNearestPatrolRegion();
            return;
        }

        DrainBattery();
        targetX = ClampToSceneX(currentThreat.transform.position.x);
        MoveAlongX(targetX);

        if (Mathf.Abs(transform.position.x - targetX) <= attackRange && combatTimer <= 0f)
        {
            currentState = GuardState.DrivingOffThreat;
            attackAnimationStarted = false;
            SetMovingAnimation(false);
            FaceThreat();
        }
    }

    private void UpdateDrivingOffThreat()
    {
        if (currentThreat == null || !currentThreat.IsTargetable)
        {
            BeginPostConflictWatch();
            return;
        }

        FaceThreat();

        // Do not cut through the Fly's attack clip. Hold a confronting pose,
        // then drive it off after its attack recovery frames have completed.
        if (currentThreat.IsPerformingAttack)
            return;

        if (!attackAnimationStarted)
        {
            attackAnimationStarted = true;
            stateTimer = attackImpactDelay;
            SetMovingAnimation(false);
            if (animator != null) animator.SetTrigger(AttackHash);
            return;
        }

        stateTimer -= Time.deltaTime;
        if (stateTimer > 0f) return;

        AlienFly threat = currentThreat;
        currentThreat = null;
        threat.ExpelFromRobot(attackDamage);
        combatTimer = combatCooldown;
        FactionDangerSystem.Instance?.ReportDanger(FactionDangerSystem.Faction.Flies, 1f);
        BeginPostConflictWatch();
    }

    private void BeginPostConflictWatch()
    {
        attackAnimationStarted = false;
        currentState = GuardState.WatchingAfterConflict;
        stateTimer = postConflictWatchDuration;
        SetMovingAnimation(false);
    }

    private void UpdateWatchingAfterConflict()
    {
        stateTimer -= Time.deltaTime;
        if (stateTimer <= 0f)
            MoveToNearestPatrolRegion();
    }

    private void FaceThreat()
    {
        if (currentThreat == null || spriteRenderer == null) return;
        spriteRenderer.flipX = currentThreat.transform.position.x < transform.position.x;
    }

    private void BeginRandomPatrol(bool forceMovePose = false)
    {
        bool hasBaseRegion = TryGetBasePatrolX(out float baseX);
        bool hasFighterRegion = TryGetFighterPatrolX(out float fighterX);

        if (hasBaseRegion && hasFighterRegion)
            MoveToPatrolRegion(Random.value < 0.5f ? baseX : fighterX, forceMovePose);
        else if (hasBaseRegion)
            MoveToPatrolRegion(baseX, forceMovePose);
        else if (hasFighterRegion)
            MoveToPatrolRegion(fighterX, forceMovePose);
        else
            MoveToPatrolRegion(transform.position.x, forceMovePose);
    }

    private void MoveToNearestPatrolRegion(bool forceMovePose = false)
    {
        bool hasBaseRegion = TryGetBasePatrolX(out float baseX);
        bool hasFighterRegion = TryGetFighterPatrolX(out float fighterX);
        float regionX = transform.position.x;

        if (hasBaseRegion && hasFighterRegion)
            regionX = Mathf.Abs(transform.position.x - baseX) <= Mathf.Abs(transform.position.x - fighterX)
                ? baseX
                : fighterX;
        else if (hasBaseRegion)
            regionX = baseX;
        else if (hasFighterRegion)
            regionX = fighterX;

        MoveToPatrolRegion(regionX, forceMovePose);
    }

    private void MoveToPatrolRegion(float regionX, bool forceMovePose)
    {
        currentThreat = null;
        idlePatrolOriginX = ClampToSceneX(regionX);
        targetX = idlePatrolOriginX;

        if (Mathf.Abs(transform.position.x - targetX) <= arriveDistance)
        {
            EnterStandingWatch();
            return;
        }

        currentState = GuardState.MovingToPatrolRegion;
        if (forceMovePose) PlayMoveImmediately();
        else SetMovingAnimation(true);
    }

    private bool TryGetBasePatrolX(out float patrolX)
    {
        if (basePatrolPoint != null)
        {
            patrolX = basePatrolPoint.position.x;
            return true;
        }

        if (baseDoor != null)
        {
            patrolX = baseDoor.DoorwayPosition.x;
            return true;
        }

        patrolX = 0f;
        return false;
    }

    private bool TryGetFighterPatrolX(out float patrolX)
    {
        if (fighterPatrolPoint != null)
        {
            patrolX = fighterPatrolPoint.position.x;
            return true;
        }

        FighterFlightController fighter = FighterFlightController.Instance;
        if (fighter != null)
        {
            patrolX = fighter.ParkedPosition.x;
            return true;
        }

        patrolX = 0f;
        return false;
    }

    private void UpdateMovingToPatrolRegion()
    {
        if (currentBattery <= lowBatteryThreshold && chargerPoint != null &&
            (batteryStation == null || !batteryStation.IsDamaged))
        {
            GoToCharger();
            return;
        }
        DrainBattery();
        MoveAlongX(targetX);
        if (Mathf.Abs(transform.position.x - targetX) <= arriveDistance)
            EnterStandingWatch();
    }

    private void EnterStandingWatch(bool resetWatchCycle = true)
    {
        currentState = GuardState.StandingWatch;
        currentThreat = null;
        if (resetWatchCycle)
        {
            watchTimer = patrolDuration;
            observerPatrolBonusApplied = false;
            TryApplyObserverPatrolBonus();
            idlePatrolDirection = Random.value < 0.5f ? -1f : 1f;
            PickNextIdlePatrolTarget();
            idlePatrolPauseTimer = Random.Range(minimumPatrolPause, maximumPatrolPause);
        }
        ResetLookTimer();
        SetMovingAnimation(false);
        if (animator != null)
        {
            animator.ResetTrigger("triggerSleep");
            animator.ResetTrigger("triggerWake");
            animator.Play("idle", 0, 0f);
        }
    }

    private void UpdateStandingWatch()
    {
        DrainWatchBattery();
        TryApplyObserverPatrolBonus();

        AlienFly visibleFly = FindNearestFlyToGuard();
        if (visibleFly != null)
        {
            float distance = Mathf.Abs(visibleFly.transform.position.x - transform.position.x);
            if (distance <= awarenessDistance)
            {
                spriteRenderer.flipX = visibleFly.transform.position.x < transform.position.x;
                if (visibleFly.IsThreateningRobots && combatTimer <= 0f)
                {
                    currentThreat = visibleFly;
                    MoveToThreat();
                    return;
                }
            }
        }

        watchTimer -= Time.deltaTime;
        if (watchTimer <= 0f)
        {
            SetMovingAnimation(false);
            if (IsAreaSafeForSleep()) EnterSleeping();
            return;
        }

        lookTimer -= Time.deltaTime;
        if (lookTimer <= 0f)
        {
            EnterLookingAround();
            return;
        }

        UpdateIdlePatrol();
    }

    private void EnterLookingAround()
    {
        currentState = GuardState.LookingAround;
        stateTimer = lookDuration;
        SetMovingAnimation(false);

        AlienFly fly = FindNearestFlyToGuard();
        if (fly != null && Mathf.Abs(fly.transform.position.x - transform.position.x) <= awarenessDistance)
            spriteRenderer.flipX = fly.transform.position.x < transform.position.x;
        else if (WorkerBot.Instance != null)
            spriteRenderer.flipX = WorkerBot.Instance.transform.position.x < transform.position.x;
        else
            spriteRenderer.flipX = !spriteRenderer.flipX;
    }

    private void UpdateLookingAround()
    {
        DrainWatchBattery();
        TryApplyObserverPatrolBonus();

        AlienFly fly = FindNearestFlyToGuard();
        if (fly != null && fly.IsThreateningRobots &&
            Mathf.Abs(fly.transform.position.x - transform.position.x) <= awarenessDistance &&
            combatTimer <= 0f)
        {
            currentThreat = fly;
            MoveToThreat();
            return;
        }

        watchTimer -= Time.deltaTime;
        if (watchTimer <= 0f && IsAreaSafeForSleep())
        {
            EnterSleeping();
            return;
        }

        stateTimer -= Time.deltaTime;
        if (stateTimer <= 0f) EnterStandingWatch(false);
    }

    private void TryApplyObserverPatrolBonus()
    {
        if (observerPatrolBonusApplied) return;

        ObserverSignalManager signalManager = ObserverSignalManager.Instance;
        bool observerPresent = signalManager != null
            ? signalManager.hasObserverSignal
            : ObserverBot.HasActiveObserver;
        if (!observerPresent) return;

        watchTimer += patrolDuration * (Mathf.Max(1f, observerPatrolDurationMultiplier) - 1f);
        observerPatrolBonusApplied = true;
    }

    private void UpdateIdlePatrol()
    {
        if (idlePatrolDistance <= arriveDistance || moveSpeed <= 0f)
        {
            SetMovingAnimation(false);
            return;
        }

        if (idlePatrolPauseTimer > 0f)
        {
            idlePatrolPauseTimer -= Time.deltaTime;
            SetMovingAnimation(false);
            return;
        }

        float oldX = transform.position.x;
        float newX = Mathf.MoveTowards(oldX, idlePatrolTargetX, moveSpeed * Time.deltaTime);
        transform.position = new Vector3(newX, fixedY, transform.position.z);
        float delta = newX - oldX;
        if (Mathf.Abs(delta) > 0.001f)
            spriteRenderer.flipX = delta < 0f;

        bool arrived = Mathf.Abs(newX - idlePatrolTargetX) <= arriveDistance;
        SetMovingAnimation(!arrived);
        if (!arrived) return;

        idlePatrolPauseTimer = Random.Range(minimumPatrolPause, maximumPatrolPause);
        idlePatrolDirection *= -1f;
        PickNextIdlePatrolTarget();
    }

    private void PickNextIdlePatrolTarget()
    {
        idlePatrolTargetX = ClampToSceneX(idlePatrolOriginX + idlePatrolDirection * idlePatrolDistance);
    }

    private bool IsAreaSafeForSleep()
    {
        if (FactionDangerSystem.Instance != null &&
            FactionDangerSystem.Instance.HasRecentRobotDanger)
            return false;

        AlienFly fly = FindNearestFlyToGuard();
        return fly == null || !fly.IsThreateningRobots ||
               Mathf.Abs(fly.transform.position.x - transform.position.x) > awarenessDistance;
    }

    private void ResetLookTimer()
    {
        lookTimer = Random.Range(minimumLookInterval, maximumLookInterval);
    }

    private void EnterSleeping(bool depletedBattery = false)
    {
        sleepingForDepletedBattery = depletedBattery;
        currentState = GuardState.Sleeping;
        currentThreat = null;
        watchTimer = 0f;
        stateTimer = 0f;
        sleepEntryLocked = true;
        wakePendingAfterSleep = false;
        SetMovingAnimation(false);
        if (animator != null)
        {
            animator.ResetTrigger("triggerWake");
            animator.ResetTrigger("triggerHurt");
            sleepEntryTimer = PlayTransitionAnimation(SleepStateHash);
        }
        else
            sleepEntryTimer = wakeAnimationFailsafe;
    }

    private void UpdateSleeping()
    {
        if (sleepEntryLocked)
        {
            sleepEntryTimer -= Time.deltaTime;
            if (sleepEntryTimer > 0f) return;

            sleepEntryLocked = false;
            stateTimer = sleepDuration;
            if (wakePendingAfterSleep)
                BeginPassiveWake();
            else if (!sleepingForDepletedBattery || batteryStation == null || !batteryStation.IsDamaged)
            {
                if (!IsAreaSafeForSleep()) BeginPassiveWake();
            }
            return;
        }

        if (sleepingForDepletedBattery && batteryStation != null && batteryStation.IsDamaged)
            return;

        stateTimer -= Time.deltaTime;
        if (stateTimer > 0f && IsAreaSafeForSleep()) return;
        BeginPassiveWake();
    }

    private void RequestWakeFromSleep()
    {
        if (currentState != GuardState.Sleeping) return;
        if (sleepEntryLocked)
        {
            wakePendingAfterSleep = true;
            return;
        }

        BeginPassiveWake();
    }

    private void BeginPassiveWake()
    {
        if (sleepEntryLocked)
        {
            wakePendingAfterSleep = true;
            return;
        }

        currentState = GuardState.Waking;
        wakePendingAfterSleep = false;
        SetMovingAnimation(false);
        if (animator != null)
        {
            animator.ResetTrigger("triggerSleep");
            animator.ResetTrigger("triggerHurt");
            wakeFailsafeTimer = PlayTransitionAnimation(WakeStateHash);
        }
        else
            wakeFailsafeTimer = wakeAnimationFailsafe;
    }

    public void OnWakeAnimationFinished()
    {
        if (currentState != GuardState.Waking) return;
        if (animator != null)
        {
            AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(0);
            if (state.shortNameHash == WakeStateHash && state.normalizedTime < 0.99f)
                return;
        }

        CompleteWakeTransition();
    }

    private void CompleteWakeTransition()
    {
        if (currentState != GuardState.Waking) return;
        wakeFailsafeTimer = 0f;

        if (repairPendingAfterWake || currentIntegrity <= 0f)
        {
            repairPendingAfterWake = false;
            chargePendingAfterWake = false;
            BeginRepair();
            return;
        }

        if (chargePendingAfterWake ||
            (currentBattery <= lowBatteryThreshold &&
             (batteryStation == null || !batteryStation.IsDamaged)))
        {
            chargePendingAfterWake = false;
            GoToCharger();
            return;
        }

        chargePendingAfterWake = false;
        if (currentThreat != null && currentThreat.IsTargetable) MoveToThreat();
        else BeginRandomPatrol();
    }

    private float PlayTransitionAnimation(int stateHash)
    {
        animator.speed = 1f;
        animator.Play(stateHash, 0, 0f);
        animator.Update(0f);
        AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(0);
        return state.shortNameHash == stateHash && state.length > 0f
            ? state.length + transitionAnimationPadding
            : wakeAnimationFailsafe;
    }

    private void UpdateMovingToCharger()
    {
        DrainBattery();
        MoveAlongX(targetX);
        if (Mathf.Abs(transform.position.x - targetX) > arriveDistance) return;
        if (batteryStation != null && !batteryStation.TryBeginCharging())
        {
            WorkerBot.Instance?.RequestBatteryRepair();
            MoveToNearestPatrolRegion();
            return;
        }
        currentState = GuardState.Charging;
        stateTimer = chargingDuration;
        SetMovingAnimation(false);
        animator.Play("idle", 0, 0f);
    }

    private void UpdateCharging()
    {
        if (batteryStation != null && batteryStation.IsDamaged)
        {
            WorkerBot.Instance?.RequestBatteryRepair();
            MoveToNearestPatrolRegion();
            return;
        }
        currentBattery = Mathf.Min(maxBattery, currentBattery + chargeRatePerSecond * Time.deltaTime);
        stateTimer -= Time.deltaTime;
        if (currentBattery < maxBattery && stateTimer > 0f) return;

        batteryStation?.CompleteChargingUse();
        MoveToNearestPatrolRegion();
    }

    private void GoToCharger()
    {
        if (chargerPoint == null) { MoveToNearestPatrolRegion(); return; }
        if (batteryStation != null && batteryStation.IsDamaged)
        {
            WorkerBot.Instance?.RequestBatteryRepair();
            MoveToNearestPatrolRegion();
            return;
        }
        currentState = GuardState.MovingToCharger;
        targetX = ClampToSceneX(chargerPoint.position.x);
        SetMovingAnimation(true);
    }

    public void OnBatteryStationRepaired()
    {
        if (currentBattery > lowBatteryThreshold) return;
        if (currentState == GuardState.Sleeping)
        {
            sleepingForDepletedBattery = false;
            chargePendingAfterWake = true;
            RequestWakeFromSleep();
        }
        else if (currentState == GuardState.MovingToPatrolRegion)
            GoToCharger();
    }

    public void TakeDamage(float damage)
    {
        if (!IsOperational) return;
        float appliedDamage = Mathf.Max(0f, damage);
        if (appliedDamage <= 0f) return;

        bool transitionLocked = currentState == GuardState.Sleeping || currentState == GuardState.Waking;
        currentIntegrity = Mathf.Max(0f, currentIntegrity - appliedDamage);
        FactionDangerSystem.Instance?.ReportDanger(FactionDangerSystem.Faction.Robots, 1f);
        if (currentIntegrity <= 0f)
        {
            if (transitionLocked)
            {
                repairPendingAfterWake = true;
                if (currentState == GuardState.Sleeping) RequestWakeFromSleep();
            }
            else
                BeginRepair();
            return;
        }

        if (transitionLocked)
        {
            if (currentThreat == null || !currentThreat.IsTargetable)
                currentThreat = FindNearestFlyToGuard();
            if (currentState == GuardState.Sleeping) RequestWakeFromSleep();
            return;
        }

        if (animator != null) animator.SetTrigger(HurtHash);
    }

    private AlienFly FindNearestFlyToGuard()
    {
        AlienFly nearest = null;
        float bestDistance = float.MaxValue;
        foreach (AlienFly fly in AlienFly.ActiveInstances)
        {
            if (fly == null || !fly.IsTargetable) continue;
            float distance = Mathf.Abs(fly.transform.position.x - transform.position.x);
            if (distance >= bestDistance) continue;
            bestDistance = distance;
            nearest = fly;
        }
        return nearest;
    }

    private void BeginRepair()
    {
        currentIntegrity = 0f;
        currentThreat = null;
        repairPendingAfterWake = false;
        if (baseDoor == null) baseDoor = FindFirstObjectByType<BaseDoorController>();
        if (baseDoor == null)
        {
            currentState = GuardState.Repairing;
            FinishRepair();
            return;
        }
        currentState = GuardState.MovingToRepair;
        targetX = ClampToSceneX(baseDoor.DoorwayPosition.x);
        PlayMoveImmediately();
    }

    private void UpdateMovingToRepair()
    {
        DrainBattery();
        MoveAlongX(targetX);
        if (Mathf.Abs(transform.position.x - targetX) > arriveDistance) return;
        currentState = GuardState.Repairing;
        SetMovingAnimation(false);
        if (!baseDoor.RequestEntry(this)) FinishRepair();
    }

    public void OnBaseDoorOpened(bool enteringBase)
    {
        if (enteringBase)
        {
            spriteRenderer.enabled = false;
            CancelInvoke(nameof(FinishRepair));
            Invoke(nameof(FinishRepair), repairDuration);
            return;
        }

        spriteRenderer.enabled = true;
        BeginRandomPatrol(true);
    }

    private void FinishRepair()
    {
        if (currentState != GuardState.Repairing)
            return;

        currentIntegrity = maximumIntegrity;
        currentBattery = maxBattery;
        if (baseDoor != null && baseDoor.RequestExit(this)) return;
        spriteRenderer.enabled = true;
        BeginRandomPatrol(true);
    }

    private void MoveAlongX(float destinationX)
    {
        destinationX = ClampToSceneX(destinationX);
        float oldX = transform.position.x;
        float newX = Mathf.MoveTowards(oldX, destinationX, moveSpeed * Time.deltaTime);
        transform.position = new Vector3(newX, fixedY, transform.position.z);
        if (Mathf.Abs(newX - oldX) > 0.001f)
            spriteRenderer.flipX = newX < oldX;
        SetMovingAnimation(true);
    }

    private float ClampToSceneX(float worldX)
    {
        Camera activeCamera = sceneCamera != null ? sceneCamera : Camera.main;
        if (activeCamera == null || !activeCamera.orthographic)
            return worldX;

        float halfWidth = activeCamera.orthographicSize * activeCamera.aspect;
        float left = activeCamera.transform.position.x - halfWidth + sceneEdgePadding;
        float right = activeCamera.transform.position.x + halfWidth - sceneEdgePadding;
        if (right < left) return activeCamera.transform.position.x;

        float clamped = Mathf.Clamp(worldX, left, right);
        if (Mathf.Abs(clamped - worldX) > 0.01f && Time.unscaledTimeAsDouble >= nextBoundaryWarningTime)
        {
            nextBoundaryWarningTime = Time.unscaledTimeAsDouble + 10.0;
            Debug.LogWarning(
                $"Guard movement target was outside the scene and has been clamped. " +
                $"state={currentState}, requestedX={worldX:F2}, clampedX={clamped:F2}",
                this);
        }
        return clamped;
    }

    private void DrainBattery()
    {
        currentBattery = Mathf.Max(0f, currentBattery - batteryDrainPerSecond * Time.deltaTime);
    }

    private void DrainWatchBattery()
    {
        currentBattery = Mathf.Max(0f, currentBattery - watchBatteryDrainPerSecond * Time.deltaTime);
    }

    private void PlayMoveImmediately()
    {
        animator.ResetTrigger("triggerSleep");
        animator.ResetTrigger("triggerWake");
        animator.SetBool("isMoving", true);
        animator.Play("move", 0, 0f);
    }

    private void SetMovingAnimation(bool moving)
    {
        if (animator != null) animator.SetBool("isMoving", moving);
    }

    private void CreateOverheadStatusIcon()
    {
        if (spriteRenderer == null) return;
        GameObject iconObject = new GameObject("Overhead Status Icon");
        iconObject.transform.SetParent(transform, false);
        iconObject.transform.localPosition = statusIconOffset;
        overheadStatusRenderer = iconObject.AddComponent<SpriteRenderer>();
        overheadStatusRenderer.sortingLayerID = spriteRenderer.sortingLayerID;
        overheadStatusRenderer.sortingOrder = spriteRenderer.sortingOrder + 2;
        overheadStatusRenderer.maskInteraction = spriteRenderer.maskInteraction;
        overheadStatusRenderer.enabled = false;
    }

    private void UpdateOverheadStatusIcon()
    {
        if (overheadStatusRenderer == null) return;
        Sprite desiredSprite = currentState == GuardState.Charging ? chargingStatusSprite : null;
        overheadStatusRenderer.sprite = desiredSprite;
        float interval = Mathf.Max(0.05f, statusIconBlinkInterval);
        overheadStatusRenderer.enabled = desiredSprite != null &&
                                         Time.timeAsDouble % (interval * 2.0) < interval;
    }

    private void OnDisable()
    {
        CancelInvoke();
        if (Instance == this) Instance = null;
    }

    private void OnValidate()
    {
        moveSpeed = Mathf.Max(0f, moveSpeed);
        arriveDistance = Mathf.Max(0.001f, arriveDistance);
        sceneEdgePadding = Mathf.Max(0f, sceneEdgePadding);
        attackRange = Mathf.Max(0f, attackRange);
        attackImpactDelay = Mathf.Max(0f, attackImpactDelay);
        postConflictWatchDuration = Mathf.Max(0f, postConflictWatchDuration);
        patrolDuration = Mathf.Max(0.1f, patrolDuration);
        observerPatrolDurationMultiplier = Mathf.Max(1f, observerPatrolDurationMultiplier);
        sleepDuration = Mathf.Max(0.1f, sleepDuration);
        minimumLookInterval = Mathf.Max(0.1f, minimumLookInterval);
        maximumLookInterval = Mathf.Max(minimumLookInterval, maximumLookInterval);
        lookDuration = Mathf.Max(0.1f, lookDuration);
        awarenessDistance = Mathf.Max(0f, awarenessDistance);
        watchBatteryDrainPerSecond = Mathf.Max(0f, watchBatteryDrainPerSecond);
        idlePatrolDistance = Mathf.Max(0f, idlePatrolDistance);
        minimumPatrolPause = Mathf.Max(0f, minimumPatrolPause);
        maximumPatrolPause = Mathf.Max(minimumPatrolPause, maximumPatrolPause);
        maxBattery = Mathf.Max(0.01f, maxBattery);
        currentBattery = Mathf.Clamp(currentBattery, 0f, maxBattery);
        lowBatteryThreshold = Mathf.Clamp(lowBatteryThreshold, 0f, maxBattery);
        batteryDrainPerSecond = Mathf.Max(0f, batteryDrainPerSecond);
        chargeRatePerSecond = Mathf.Max(0f, chargeRatePerSecond);
        chargingDuration = Mathf.Max(0.01f, chargingDuration);
        maximumIntegrity = Mathf.Max(1f, maximumIntegrity);
        currentIntegrity = Mathf.Clamp(currentIntegrity, 0f, maximumIntegrity);
        attackDamage = Mathf.Max(0f, attackDamage);
        combatCooldown = Mathf.Max(0f, combatCooldown);
        repairDuration = Mathf.Max(0f, repairDuration);
        hurtAnimationDuration = Mathf.Max(0f, hurtAnimationDuration);
        wakeAnimationFailsafe = Mathf.Max(0.1f, wakeAnimationFailsafe);
        transitionAnimationPadding = Mathf.Max(0f, transitionAnimationPadding);
        statusIconBlinkInterval = Mathf.Max(0.05f, statusIconBlinkInterval);
    }
}
