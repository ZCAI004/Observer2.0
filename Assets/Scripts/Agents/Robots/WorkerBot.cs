using UnityEngine;

/// <summary>
/// Runs the worker robot's harvesting, delivery, maintenance, curiosity, escape, and recovery logic.
/// </summary>
[RequireComponent(typeof(Animator), typeof(SpriteRenderer))]
public class WorkerBot : MonoBehaviour, IBaseDoorAgent
{
    private static readonly int HurtHash = Animator.StringToHash("triggerHurt");

    private enum DoorPurpose
    {
        None,
        InitialDeployment,
        Deposit,
        Repair,
        BaseCharge
    }

    public static WorkerBot Instance { get; private set; }

    // Main behaviour states for the worker.
    // The worker moves between these states like a simple state machine.
    public enum WorkerState
    {
        MovingToOre,
        Mining,
        MovingToShip,
        Depositing,
        MovingToCharger,
        Charging,
        Fleeing,
        Idle,
        MovingToRepair,
        Repairing,
        MovingToBatteryRepair,
        RepairingBattery,
        MovingToBaseCharge,
        BaseCharging,
        MovingToFighterMaintenance,
        MaintainingFighter,
        CuriousMoving,
        CuriousObserving
    }

    [Header("State")]
    public WorkerState currentState = WorkerState.Idle;

    [Header("Scene References")]
    public Transform orePoint;
    public Transform shipPoint;
    public Transform chargerPoint;
    public BatteryStation batteryStation;

    [Header("Movement")]
    public float moveSpeed = 2f;
    public float arriveDistance = 0.05f;

    [Header("Movement Bounds")]
    public Camera sceneCamera;
    [Min(0f)] public float sceneEdgePadding = 0.75f;

    [Header("Work Timers")]
    public float miningDuration = 2f;
    public float depositDuration = 1f;
    public float chargingDuration = 5f;

    [Header("Observer Influence")]
    [Min(0f)] public float observerInfluenceDistance = 2f;
    [Min(1f)] public float observerWorkEfficiencyMultiplier = 1.5f;

    [Header("Curiosity")]
    [Min(0f)] public float minimumWorkTimeBeforeCuriosity = 45f;
    [Min(0.01f)] public float workTimeForMaximumCuriosityChance = 180f;
    [Range(0f, 0.25f)] public float maximumCuriosityChance = 0.25f;
    [Min(1f)] public float curiosityDecisionInterval = 45f;
    [Min(0f)] public float curiosityCooldown = 90f;
    [Min(0.1f)] public float minimumCuriosityDuration = 12f;
    [Min(0.1f)] public float maximumCuriosityDuration = 18f;
    [Min(0f)] public float curiosityHalfWidth = 2.5f;
    [Min(0.1f)] public float minimumObservationPause = 1.5f;
    [Min(0.1f)] public float maximumObservationPause = 3.5f;
    [Range(0f, 1f)] public float minimumCuriosityBatteryRatio = 0.5f;
    [Range(0f, 1f)] public float minimumCuriosityIntegrityRatio = 0.6f;

    [Header("Fighter Maintenance")]
    [Min(0f)] public float fighterMaintenanceDuration = 20f;
    [Min(0f)] public float fighterMaintenanceHalfWidth = 1.25f;
    [Min(0f)] public float minimumMaintenancePause = 3f;
    [Min(0f)] public float maximumMaintenancePause = 7f;

    [Header("Battery")]
    public float maxBattery = 150f;
    public float currentBattery = 150f;
    public float batteryDrainPerSecond = 1.7f;
    public float lowBatteryThreshold = 25f;
    public float chargeRatePerSecond = 25f;

    [Header("Integrity and Repair")]
    public float maximumIntegrity = 100f;
    public float currentIntegrity = 100f;
    public float repairDuration = 6f;
    public BaseDoorController baseDoor;
    public BaseResourceStorage baseStorage;
    public bool startInsideBase = true;

    [Header("Long-run Safety")]
    [Min(1f)] public float maximumHiddenInBaseDuration = 20f;

    [Header("Ore")]
    public bool carryingOre = false;

    [Header("Bug Harassment")]
    public float fleeDistance = 0.8f;
    public float fleePauseDuration = 2f;

    [Header("References")]
    public Animator animator;
    public SpriteRenderer spriteRenderer;
    public Sprite spadeStatusSprite;
    public Sprite wrenchStatusSprite;
    public Sprite chargingStatusSprite;
    public Vector2 statusIconOffset = new Vector2(0f, 1.5f);
    [Min(0.05f)] public float statusIconBlinkInterval = 0.3f;

    // Movement target is only stored as an X position.
    // The worker stays on a fixed Y position to keep movement horizontal.
    private float targetX;
    private bool hasMoveTarget = false;
    private float stateTimer = 0f;
    private bool facingRight = true;
    private float fixedY;

    // Counts how many bugs are currently harassing this worker.
    // This is safer than using a single bool, because multiple bugs may overlap.
    private int harassmentCount = 0;
    public bool isHarassed => harassmentCount > 0;

    private ResourceNode oreNode;
    private DoorPurpose doorPurpose;
    private SpriteRenderer overheadStatusRenderer;
    private int pendingFighterMaintenance;
    private bool fighterMaintenanceStarted;
    private float fighterMaintenanceTimeRemaining;
    private float fighterMaintenanceCenterX;
    private float fighterMaintenanceDirection = 1f;
    private float accumulatedWorkTime;
    private double nextCuriosityDecisionTime;
    private float curiosityTimeRemaining;
    private float curiosityCenterX;
    private bool baseChargeStarted;
    private float hiddenInBaseDuration;
    private double nextBoundaryWarningTime;

    public bool IsOperational => currentIntegrity > 0f &&
                                 currentState != WorkerState.MovingToRepair &&
                                 currentState != WorkerState.Repairing &&
                                 currentState != WorkerState.MovingToBaseCharge &&
                                 currentState != WorkerState.BaseCharging;
    public bool CanUseBaseDoor => isActiveAndEnabled;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetInstance()
    {
        Instance = null;
    }

    private void OnEnable()
    {
        if (Instance == null || Instance == this)
            Instance = this;
    }

    private void OnDisable()
    {
        if (Instance == this)
            Instance = null;
    }

    private void Start()
    {
        // Auto-find components if they were not assigned in the Inspector.
        if (animator == null)
            animator = GetComponent<Animator>();

        if (spriteRenderer == null)
            spriteRenderer = GetComponent<SpriteRenderer>();

        fixedY = transform.position.y;
        if (baseDoor == null) baseDoor = FindFirstObjectByType<BaseDoorController>();
        if (baseStorage == null) baseStorage = FindFirstObjectByType<BaseResourceStorage>();
        if (batteryStation == null && chargerPoint != null) batteryStation = chargerPoint.GetComponent<BatteryStation>();
        if (batteryStation == null) batteryStation = FindFirstObjectByType<BatteryStation>();
        if (sceneCamera == null) sceneCamera = Camera.main;
        if (orePoint != null) oreNode = orePoint.GetComponent<ResourceNode>();
        CreateOverheadStatusIcon();

        if (startInsideBase && baseDoor != null)
        {
            doorPurpose = DoorPurpose.InitialDeployment;
            currentState = WorkerState.Repairing;
            transform.position = new Vector3(baseDoor.DoorwayPosition.x, fixedY, transform.position.z);
            spriteRenderer.enabled = false;
            animator.SetBool("isMoving", false);
            if (baseDoor.RequestExit(this)) return;
            doorPurpose = DoorPurpose.None;
            spriteRenderer.enabled = true;
        }

        currentState = WorkerState.Idle;
        DecideNextTask();
    }

    private void Update()
    {
        UpdateBaseVisibilitySafety();
        UpdateOverheadStatusIcon();
        AccumulateProductiveWorkTime();

        // Repair and emergency charging are global interrupts; ordinary task states run only
        // after these safety checks have had a chance to redirect the worker.
        if (currentIntegrity <= 0f && currentState != WorkerState.MovingToRepair && currentState != WorkerState.Repairing)
            BeginRepair();

        if (batteryStation != null && batteryStation.IsDamaged &&
            currentBattery <= lowBatteryThreshold &&
            currentState != WorkerState.MovingToRepair && currentState != WorkerState.Repairing &&
            currentState != WorkerState.MovingToBaseCharge && currentState != WorkerState.BaseCharging)
        {
            GoToBaseCharge();
            return;
        }

        if (currentState == WorkerState.MovingToRepair)
        {
            UpdateMovingToRepair();
            return;
        }

        if (currentState == WorkerState.Repairing)
            return;

        if (currentState == WorkerState.BaseCharging)
        {
            UpdateBaseCharging();
            return;
        }

        // Each state owns one update path, preventing two behaviours from moving or consuming
        // resources during the same frame.
        switch (currentState)
        {
            case WorkerState.MovingToOre:
            case WorkerState.MovingToShip:
            case WorkerState.MovingToCharger:
            case WorkerState.MovingToBatteryRepair:
            case WorkerState.MovingToBaseCharge:
            case WorkerState.MovingToFighterMaintenance:
                UpdateMoving();
                break;

            case WorkerState.CuriousMoving:
                UpdateCuriousMoving();
                break;

            case WorkerState.Mining:
                UpdateMining();
                break;

            case WorkerState.Depositing:
                UpdateDepositing();
                break;

            case WorkerState.Charging:
                UpdateCharging();
                break;

            case WorkerState.RepairingBattery:
                UpdateRepairingBattery();
                break;

            case WorkerState.MaintainingFighter:
                UpdateMaintainingFighter();
                break;

            case WorkerState.CuriousObserving:
                UpdateCuriousObserving();
                break;

            case WorkerState.Fleeing:
                UpdateFleeing();
                break;

            case WorkerState.Idle:
                UpdateIdle();
                break;

            case WorkerState.MovingToRepair:
                UpdateMovingToRepair();
                break;

            case WorkerState.Repairing:
            case WorkerState.BaseCharging:
                break;
        }
    }

    private void UpdateIdle()
    {
        animator.SetBool("isMoving", false);

        // Idle is only a temporary state.
        // The worker immediately checks what it should do next.
        DecideNextTask();
    }

    private void UpdateMoving()
    {
        if (currentState == WorkerState.MovingToFighterMaintenance)
        {
            fighterMaintenanceTimeRemaining -= GetWorkDeltaTime();
            if (fighterMaintenanceTimeRemaining <= 0f)
            {
                FinishFighterMaintenance();
                return;
            }
        }

        if (!hasMoveTarget)
        {
            DecideNextTask();
            return;
        }

        animator.SetBool("isMoving", true);

        // Battery drains while the worker is travelling.
        currentBattery -= batteryDrainPerSecond * Time.deltaTime;
        currentBattery = Mathf.Clamp(currentBattery, 0f, maxBattery);

        float currentX = transform.position.x;
        float newX = Mathf.MoveTowards(currentX, targetX, moveSpeed * Time.deltaTime);
        float moveDelta = newX - currentX;

        // Flip the sprite depending on movement direction.
        if (moveDelta > 0.001f)
        {
            FaceRight(true);
        }
        else if (moveDelta < -0.001f)
        {
            FaceRight(false);
        }

        // Keep the worker locked to the original Y position.
        transform.position = new Vector3(
            newX,
            fixedY,
            transform.position.z
        );

        // Once the worker arrives, change to the next state.
        if (Mathf.Abs(transform.position.x - targetX) <= arriveDistance)
        {
            hasMoveTarget = false;
            OnArrivedAtTarget();
        }
    }

    private void UpdateMining()
    {
        animator.SetBool("isMoving", false);

        // If the worker is harassed, mining pauses.
        if (isHarassed)
            return;

        stateTimer -= GetWorkDeltaTime();

        if (stateTimer <= 0f)
        {
            if (oreNode == null || !oreNode.HasResources)
            {
                currentState = WorkerState.Idle;
                DecideNextTask();
                return;
            }

            if (oreNode.TryHarvest(1))
            {
                carryingOre = true;
                GoToShip();
            }
            else
            {
                currentState = WorkerState.Idle;
                DecideNextTask();
            }
        }
    }

    private void UpdateDepositing()
    {
        animator.SetBool("isMoving", false);
        // Deposit timing is handled while the worker is hidden inside Base.
    }

    private void UpdateCharging()
    {
        animator.SetBool("isMoving", false);

        if (batteryStation != null && batteryStation.IsDamaged)
        {
            if (currentBattery <= lowBatteryThreshold) GoToBaseCharge();
            else GoRepairBattery();
            return;
        }

        // Harassment pauses charging.
        if (isHarassed)
            return;

        currentBattery += chargeRatePerSecond * Time.deltaTime;
        currentBattery = Mathf.Clamp(currentBattery, 0f, maxBattery);

        stateTimer -= Time.deltaTime;

        // Resume work when the battery is full or the charging timer ends.
        if (currentBattery >= maxBattery || stateTimer <= 0f)
        {
            WakeUpFromCharge();
        }
    }

    private void UpdateFleeing()
    {
        if (hasMoveTarget)
        {
            animator.SetBool("isMoving", true);

            float currentX = transform.position.x;
            float newX = Mathf.MoveTowards(currentX, targetX, moveSpeed * Time.deltaTime);
            float moveDelta = newX - currentX;

            if (moveDelta > 0.001f)
            {
                FaceRight(true);
            }
            else if (moveDelta < -0.001f)
            {
                FaceRight(false);
            }

            transform.position = new Vector3(
                newX,
                fixedY,
                transform.position.z
            );

            // After reaching the flee target, pause for a short time.
            if (Mathf.Abs(transform.position.x - targetX) <= arriveDistance)
            {
                hasMoveTarget = false;
                stateTimer = fleePauseDuration;
                animator.SetBool("isMoving", false);
                animator.Play("idle");
            }
        }
        else
        {
            animator.SetBool("isMoving", false);
            stateTimer -= Time.deltaTime;

            if (stateTimer <= 0f)
            {
                // If still harassed, flee again.
                // Otherwise return to the normal work cycle.
                if (isHarassed)
                {
                    AlienFly nearestBug = FindNearestAliveBug();

                    if (nearestBug != null)
                    {
                        EnterFleeState(nearestBug);
                    }
                    else
                    {
                        DecideNextTask();
                    }
                }
                else
                {
                    DecideNextTask();
                }
            }
        }
    }

    private void DecideNextTask()
    {
        if (batteryStation == null && chargerPoint != null) batteryStation = chargerPoint.GetComponent<BatteryStation>();

        // Battery has the highest priority.
        if (currentBattery <= lowBatteryThreshold)
        {
            if (batteryStation != null && batteryStation.IsDamaged) GoToBaseCharge();
            else if (chargerPoint != null) GoToCharger();
            else GoToBaseCharge();
            return;
        }

        if (batteryStation != null && batteryStation.IsDamaged)
        {
            GoRepairBattery();
            return;
        }

        if (pendingFighterMaintenance > 0)
        {
            BeginFighterMaintenance();
            return;
        }

        // Ore is always delivered through the Base door.
        if (carryingOre && (baseDoor != null || shipPoint != null))
        {
            GoToShip();
            return;
        }

        if (TryBeginCuriosity())
            return;

        // If not carrying ore, go mining.
        if (!carryingOre &&
            ResourceNode.FindNearestAvailable(
                ResourceNode.ResourceType.Metal,
                transform.position.x) != null)
        {
            GoToOre();
            return;
        }

        // Fallback state if no valid task is available.
        currentState = WorkerState.Idle;
        animator.SetBool("isMoving", false);
        // Do not replay idle every frame while resources regenerate. Replaying
        // resets the clip to frame zero and looks like a frozen animation.
    }

    private void GoToOre()
    {
        // Choose afresh on every trip so two Metal nodes are both used and
        // scene hierarchy order does not permanently bias the Worker.
        oreNode = ResourceNode.FindRandomAvailable(ResourceNode.ResourceType.Metal);
        if (oreNode == null) return;

        currentState = WorkerState.MovingToOre;
        SetMoveTarget(oreNode.transform.position.x);
    }

    private void GoToShip()
    {
        if (baseDoor == null) baseDoor = FindFirstObjectByType<BaseDoorController>();
        if (baseDoor == null && shipPoint == null) return;

        currentState = WorkerState.MovingToShip;
        SetMoveTarget(baseDoor != null ? baseDoor.DoorwayPosition.x : shipPoint.position.x);
    }

    private void GoToCharger()
    {
        if (chargerPoint == null) return;

        currentState = WorkerState.MovingToCharger;
        SetMoveTarget(chargerPoint.position.x);
    }

    public void RequestBatteryRepair()
    {
        if (batteryStation == null && chargerPoint != null) batteryStation = chargerPoint.GetComponent<BatteryStation>();
        if (batteryStation == null || !batteryStation.IsDamaged || doorPurpose != DoorPurpose.None) return;
        if (currentState == WorkerState.MovingToBatteryRepair || currentState == WorkerState.RepairingBattery ||
            currentState == WorkerState.MovingToBaseCharge || currentState == WorkerState.BaseCharging) return;

        if (currentBattery <= lowBatteryThreshold) GoToBaseCharge();
        else GoRepairBattery();
    }

    public bool RequestFighterMaintenance()
    {
        pendingFighterMaintenance++;

        if (doorPurpose != DoorPurpose.None) return true;
        if (currentState == WorkerState.Idle ||
            currentState == WorkerState.MovingToOre ||
            currentState == WorkerState.Mining ||
            currentState == WorkerState.CuriousMoving ||
            currentState == WorkerState.CuriousObserving)
            BeginFighterMaintenance();
        return true;
    }

    private void AccumulateProductiveWorkTime()
    {
        if (currentState == WorkerState.Mining ||
            currentState == WorkerState.MovingToFighterMaintenance ||
            currentState == WorkerState.MaintainingFighter ||
            currentState == WorkerState.RepairingBattery)
            accumulatedWorkTime += Time.deltaTime;
    }

    private bool TryBeginCuriosity()
    {
        if (accumulatedWorkTime < minimumWorkTimeBeforeCuriosity ||
            Time.timeAsDouble < nextCuriosityDecisionTime ||
            isHarassed || pendingFighterMaintenance > 0 ||
            currentBattery < maxBattery * minimumCuriosityBatteryRatio ||
            currentIntegrity < maximumIntegrity * minimumCuriosityIntegrityRatio)
            return false;

        nextCuriosityDecisionTime = Time.timeAsDouble + curiosityDecisionInterval;
        float chanceProgress = Mathf.Clamp01(
            accumulatedWorkTime / Mathf.Max(0.01f, workTimeForMaximumCuriosityChance));
        float curiosityChance = maximumCuriosityChance * chanceProgress;
        if (Random.value > curiosityChance)
            return false;

        accumulatedWorkTime = 0f;
        nextCuriosityDecisionTime = Time.timeAsDouble + curiosityCooldown;
        curiosityTimeRemaining = Random.Range(minimumCuriosityDuration, maximumCuriosityDuration);
        curiosityCenterX = transform.position.x;
        PickNextCuriosityTarget();
        return true;
    }

    private void PickNextCuriosityTarget()
    {
        float minimumOffset = curiosityHalfWidth * 0.25f;
        float offset = Random.Range(minimumOffset, curiosityHalfWidth);
        float direction = Random.value < 0.5f ? -1f : 1f;
        currentState = WorkerState.CuriousMoving;
        SetMoveTarget(curiosityCenterX + direction * offset);
    }

    private void UpdateCuriousMoving()
    {
        if (ShouldInterruptCuriosity())
        {
            FinishCuriosity();
            return;
        }

        curiosityTimeRemaining -= Time.deltaTime;
        if (curiosityTimeRemaining <= 0f)
        {
            FinishCuriosity();
            return;
        }

        UpdateMoving();
    }

    private void UpdateCuriousObserving()
    {
        animator.SetBool("isMoving", false);
        curiosityTimeRemaining -= Time.deltaTime;
        stateTimer -= Time.deltaTime;

        if (ShouldInterruptCuriosity() || curiosityTimeRemaining <= 0f)
        {
            FinishCuriosity();
            return;
        }

        if (stateTimer <= 0f)
            PickNextCuriosityTarget();
    }

    private bool ShouldInterruptCuriosity()
    {
        return isHarassed ||
               pendingFighterMaintenance > 0 ||
               currentBattery <= lowBatteryThreshold ||
               (batteryStation != null && batteryStation.IsDamaged);
    }

    private void EnterCuriosityObservation()
    {
        currentState = WorkerState.CuriousObserving;
        hasMoveTarget = false;
        stateTimer = Random.Range(minimumObservationPause, maximumObservationPause);
        animator.SetBool("isMoving", false);
        animator.Play("idle");
    }

    private void FinishCuriosity()
    {
        hasMoveTarget = false;
        curiosityTimeRemaining = 0f;
        animator.SetBool("isMoving", false);
        currentState = WorkerState.Idle;

        if (isHarassed)
        {
            AlienFly nearestBug = FindNearestAliveBug();
            if (nearestBug != null)
            {
                EnterFleeState(nearestBug);
                return;
            }
        }

        DecideNextTask();
    }

    private void BeginFighterMaintenance()
    {
        if (pendingFighterMaintenance <= 0) return;

        if (!fighterMaintenanceStarted)
        {
            fighterMaintenanceStarted = true;
            fighterMaintenanceTimeRemaining = fighterMaintenanceDuration;
            FighterFlightController fighter = FighterFlightController.Instance;
            fighterMaintenanceCenterX = fighter != null
                ? fighter.transform.position.x
                : shipPoint != null ? shipPoint.position.x : transform.position.x;
            fighterMaintenanceDirection = Random.value < 0.5f ? -1f : 1f;
        }

        if (fighterMaintenanceTimeRemaining <= 0f)
        {
            FinishFighterMaintenance();
            return;
        }

        MoveToNextFighterMaintenancePoint();
    }

    private void MoveToNextFighterMaintenancePoint()
    {
        float minimumOffset = fighterMaintenanceHalfWidth * 0.35f;
        float offset = Random.Range(minimumOffset, fighterMaintenanceHalfWidth);
        currentState = WorkerState.MovingToFighterMaintenance;
        SetMoveTarget(fighterMaintenanceCenterX + fighterMaintenanceDirection * offset);
        fighterMaintenanceDirection *= -1f;
    }

    private void EnterFighterMaintenancePause()
    {
        currentState = WorkerState.MaintainingFighter;
        hasMoveTarget = false;
        stateTimer = Random.Range(minimumMaintenancePause, maximumMaintenancePause);
        animator.SetBool("isMoving", false);
        animator.Play("idle");
    }

    private void UpdateMaintainingFighter()
    {
        animator.SetBool("isMoving", false);
        fighterMaintenanceTimeRemaining -= GetWorkDeltaTime();
        stateTimer -= Time.deltaTime;

        if (fighterMaintenanceTimeRemaining <= 0f)
        {
            FinishFighterMaintenance();
            return;
        }

        if (stateTimer <= 0f)
            MoveToNextFighterMaintenancePoint();
    }

    private void FinishFighterMaintenance()
    {
        pendingFighterMaintenance = Mathf.Max(0, pendingFighterMaintenance - 1);
        fighterMaintenanceStarted = false;
        fighterMaintenanceTimeRemaining = 0f;
        hasMoveTarget = false;
        animator.SetBool("isMoving", false);

        FighterFlightController.Instance?.NotifyMaintenanceComplete();
        currentState = WorkerState.Idle;
        DecideNextTask();
    }

    private void GoRepairBattery()
    {
        if (batteryStation == null) return;
        currentState = WorkerState.MovingToBatteryRepair;
        SetMoveTarget(batteryStation.transform.position.x);
    }

    private void GoToBaseCharge()
    {
        if (baseDoor == null) baseDoor = FindFirstObjectByType<BaseDoorController>();
        if (baseDoor == null)
        {
            currentBattery = maxBattery;
            currentState = WorkerState.Idle;
            DecideNextTask();
            return;
        }

        baseChargeStarted = false;
        doorPurpose = DoorPurpose.BaseCharge;
        currentState = WorkerState.MovingToBaseCharge;
        SetMoveTarget(baseDoor.DoorwayPosition.x);
    }

    private void SetMoveTarget(float worldX)
    {
        targetX = ClampToSceneX(worldX);
        hasMoveTarget = true;
        if (Mathf.Abs(targetX - transform.position.x) > 0.001f)
            FaceRight(targetX > transform.position.x);
        animator.SetBool("isMoving", true);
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
                $"Worker movement target was outside the scene and has been clamped. " +
                $"state={currentState}, requestedX={worldX:F2}, clampedX={clamped:F2}",
                this);
        }
        return clamped;
    }

    private void UpdateBaseVisibilitySafety()
    {
        if (spriteRenderer == null || spriteRenderer.enabled)
        {
            hiddenInBaseDuration = 0f;
            return;
        }

        hiddenInBaseDuration += Time.deltaTime;
        if (hiddenInBaseDuration < maximumHiddenInBaseDuration) return;
        hiddenInBaseDuration = 0f;

        Debug.LogWarning(
            $"Worker remained hidden in Base too long; retrying its exit. " +
            $"state={currentState}, purpose={doorPurpose}, x={transform.position.x:F2}, " +
            $"doorBusy={(baseDoor != null && baseDoor.IsBusy)}",
            this);

        switch (doorPurpose)
        {
            case DoorPurpose.InitialDeployment:
                if (baseDoor != null && baseDoor.RequestExit(this)) return;
                break;
            case DoorPurpose.Deposit:
                FinishDeposit();
                return;
            case DoorPurpose.Repair:
                FinishRepair();
                return;
            case DoorPurpose.BaseCharge:
                FinishBaseCharge();
                return;
        }

        spriteRenderer.enabled = true;
        doorPurpose = DoorPurpose.None;
        currentState = WorkerState.Idle;
        DecideNextTask();
    }

    private void OnArrivedAtTarget()
    {
        // Choose the correct action depending on where the worker has arrived.
        switch (currentState)
        {
            case WorkerState.MovingToOre:
                currentState = WorkerState.Mining;
                stateTimer = miningDuration;
                animator.SetBool("isMoving", false);
                animator.Play("idle");
                break;

            case WorkerState.MovingToShip:
                currentState = WorkerState.Depositing;
                animator.SetBool("isMoving", false);
                animator.Play("idle");
                doorPurpose = DoorPurpose.Deposit;
                if (baseDoor == null || !baseDoor.RequestEntry(this))
                    FinishDeposit();
                break;

            case WorkerState.MovingToCharger:
                EnterChargingState();
                break;

            case WorkerState.MovingToBatteryRepair:
                EnterBatteryRepairState();
                break;

            case WorkerState.MovingToBaseCharge:
                currentState = WorkerState.BaseCharging;
                hasMoveTarget = false;
                baseChargeStarted = false;
                animator.SetBool("isMoving", false);
                if (!baseDoor.RequestEntry(this)) FinishBaseCharge();
                break;

            case WorkerState.MovingToFighterMaintenance:
                EnterFighterMaintenancePause();
                break;

            case WorkerState.CuriousMoving:
                EnterCuriosityObservation();
                break;
        }
    }

    private void EnterChargingState()
    {
        if (batteryStation != null && !batteryStation.TryBeginCharging())
        {
            if (currentBattery <= lowBatteryThreshold) GoToBaseCharge();
            else GoRepairBattery();
            return;
        }

        currentState = WorkerState.Charging;
        hasMoveTarget = false;
        animator.SetBool("isMoving", false);
        animator.Play("idle");

        stateTimer = chargingDuration;
    }

    private void EnterBatteryRepairState()
    {
        currentState = WorkerState.RepairingBattery;
        hasMoveTarget = false;
        stateTimer = batteryStation != null ? batteryStation.RepairDuration : 5f;
        animator.SetBool("isMoving", false);
        animator.Play("idle");
    }

    private void UpdateRepairingBattery()
    {
        animator.SetBool("isMoving", false);
        if (batteryStation == null || !batteryStation.IsDamaged)
        {
            currentState = WorkerState.Idle;
            DecideNextTask();
            return;
        }

        stateTimer -= GetWorkDeltaTime();
        if (stateTimer > 0f) return;
        batteryStation.Repair();
        currentState = WorkerState.Idle;
        DecideNextTask();
    }

    private float GetWorkDeltaTime()
    {
        bool observerNearby = ObserverBot.IsAnyActiveWithinX(
            transform.position.x,
            observerInfluenceDistance);
        float efficiency = observerNearby ? observerWorkEfficiencyMultiplier : 1f;
        return Time.deltaTime * Mathf.Max(1f, efficiency);
    }

    private void WakeUpFromCharge()
    {
        if (currentState != WorkerState.Charging)
            return;

        currentState = WorkerState.Idle;
        animator.SetBool("isMoving", false);
        animator.Play("idle");

        // A successful use can wear out the station only after charging has
        // completed. If it breaks, the repair request can immediately assign
        // this fully charged Worker to the maintenance task.
        batteryStation?.CompleteChargingUse();
        if (currentState == WorkerState.Idle)
            DecideNextTask();
    }

    private void EnterFleeState(AlienFly bug)
    {
        if (bug == null)
            return;

        currentState = WorkerState.Fleeing;

        // Flee horizontally away from the attacker so the conflict is readable.
        float offsetFromAttacker = transform.position.x - bug.transform.position.x;
        float direction = Mathf.Abs(offsetFromAttacker) > 0.01f
            ? Mathf.Sign(offsetFromAttacker)
            : (Random.value < 0.5f ? -1f : 1f);
        float fleeTargetX = transform.position.x + direction * fleeDistance;

        targetX = ClampToSceneX(fleeTargetX);
        hasMoveTarget = true;
        stateTimer = 0f;
        animator.SetBool("isMoving", true);
    }

    private AlienFly FindNearestAliveBug()
    {
        var bugs = AlienFly.ActiveInstances;

        AlienFly nearestBug = null;
        float nearestDistance = float.MaxValue;

        foreach (AlienFly bug in bugs)
        {
            if (bug == null || bug.IsDead)
                continue;

            float distance = Mathf.Abs(transform.position.x - bug.transform.position.x);

            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearestBug = bug;
            }
        }

        return nearestBug;
    }

    public void StartHarassed()
    {
        // Called by AlienFly when it starts disturbing the worker.
        harassmentCount++;
    }

    public void StopHarassed()
    {
        // Prevent the count from going below zero.
        harassmentCount = Mathf.Max(0, harassmentCount - 1);
    }

    private void FaceRight(bool shouldFaceRight)
    {
        if (spriteRenderer == null)
            return;

        facingRight = shouldFaceRight;
        spriteRenderer.flipX = !facingRight;
    }

    public void OnWakeAnimationFinished()
    {
        // The legacy event may arrive late after another state has already
        // started. Never let it interrupt active work or emergency behaviour.
        if (currentState == WorkerState.Idle)
            DecideNextTask();
    }

    public void TakeDamage(float damage)
    {
        TakeDamage(damage, null);
    }

    public void TakeDamage(float damage, AlienFly attacker)
    {
        if (!IsOperational) return;
        currentIntegrity = Mathf.Max(0f, currentIntegrity - Mathf.Max(0f, damage));
        FactionDangerSystem.Instance?.ReportDanger(FactionDangerSystem.Faction.Robots, 1f);
        GuardBot.Instance?.ProtectWorker(attacker);
        if (currentIntegrity <= 0f)
        {
            BeginRepair();
            return;
        }

        if (animator != null)
            animator.SetTrigger(HurtHash);

        if (attacker != null)
            EnterFleeState(attacker);
    }

    private void BeginRepair()
    {
        currentIntegrity = 0f;
        hasMoveTarget = false;
        harassmentCount = 0;
        if (baseDoor == null) baseDoor = FindFirstObjectByType<BaseDoorController>();
        if (baseDoor == null) { FinishRepair(); return; }
        doorPurpose = DoorPurpose.Repair;
        currentState = WorkerState.MovingToRepair;
        SetMoveTarget(baseDoor.DoorwayPosition.x);
    }

    private void UpdateMovingToRepair()
    {
        animator.SetBool("isMoving", true);
        float currentX = transform.position.x;
        float newX = Mathf.MoveTowards(currentX, targetX, moveSpeed * Time.deltaTime);
        float moveDelta = newX - currentX;
        if (moveDelta > 0.001f) FaceRight(true);
        else if (moveDelta < -0.001f) FaceRight(false);
        transform.position = new Vector3(newX, fixedY, transform.position.z);
        if (Mathf.Abs(newX - targetX) > arriveDistance) return;
        currentState = WorkerState.Repairing;
        hasMoveTarget = false;
        animator.SetBool("isMoving", false);
        if (!baseDoor.RequestEntry(this)) FinishRepair();
    }

    public void OnBaseDoorOpened(bool enteringBase)
    {
        if (enteringBase)
        {
            spriteRenderer.enabled = false;
            if (doorPurpose == DoorPurpose.Deposit)
            {
                CancelInvoke(nameof(FinishDeposit));
                Invoke(nameof(FinishDeposit), depositDuration);
            }
            else if (doorPurpose == DoorPurpose.Repair)
            {
                CancelInvoke(nameof(FinishRepair));
                Invoke(nameof(FinishRepair), repairDuration);
            }
            else if (doorPurpose == DoorPurpose.BaseCharge)
            {
                CancelInvoke(nameof(FinishBaseCharge));
                stateTimer = chargingDuration;
                baseChargeStarted = true;
            }
        }
        else
        {
            spriteRenderer.enabled = true;
            animator.ResetTrigger("triggerSleep");
            animator.ResetTrigger("triggerWake");
            animator.SetBool("isMoving", true);
            animator.Play("move", 0, 0f);
            doorPurpose = DoorPurpose.None;
            currentState = WorkerState.Idle;
            DecideNextTask();
        }
    }

    private void FinishDeposit()
    {
        if (doorPurpose != DoorPurpose.Deposit)
            return;

        if (carryingOre)
        {
            if (baseStorage == null) baseStorage = FindFirstObjectByType<BaseResourceStorage>();
            baseStorage?.StoreMetal(1);
            FighterFlightController.Instance?.NotifyWorkerDeposit(baseStorage, 1);
            carryingOre = false;
        }

        doorPurpose = DoorPurpose.Deposit;
        if (baseDoor != null && baseDoor.RequestExit(this)) return;
        spriteRenderer.enabled = true;
        doorPurpose = DoorPurpose.None;
        currentState = WorkerState.Idle;
        DecideNextTask();
    }

    private void FinishRepair()
    {
        if (doorPurpose != DoorPurpose.Repair)
            return;

        currentIntegrity = maximumIntegrity;
        currentBattery = maxBattery;
        doorPurpose = DoorPurpose.Repair;
        if (baseDoor != null && baseDoor.RequestExit(this)) return;
        spriteRenderer.enabled = true;
        doorPurpose = DoorPurpose.None;
        currentState = WorkerState.Idle;
        DecideNextTask();
    }

    private void FinishBaseCharge()
    {
        if (doorPurpose != DoorPurpose.BaseCharge)
            return;

        baseChargeStarted = false;
        currentBattery = maxBattery;
        doorPurpose = DoorPurpose.BaseCharge;
        if (baseDoor != null && baseDoor.RequestExit(this)) return;
        spriteRenderer.enabled = true;
        doorPurpose = DoorPurpose.None;
        currentState = WorkerState.Idle;
        DecideNextTask();
    }

    private void UpdateBaseCharging()
    {
        animator.SetBool("isMoving", false);
        if (!baseChargeStarted) return;

        // Base charging follows the same rate, duration and completion rules
        // as the normal charging station. Updating the battery every frame
        // also lets FieldStatusUI display the charging progress while hidden.
        currentBattery = Mathf.Min(maxBattery, currentBattery + chargeRatePerSecond * Time.deltaTime);
        stateTimer -= Time.deltaTime;

        if (currentBattery >= maxBattery || stateTimer <= 0f)
            FinishBaseCharge();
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
        Sprite desiredSprite = currentState switch
        {
            WorkerState.Mining => spadeStatusSprite,
            WorkerState.RepairingBattery => wrenchStatusSprite,
            WorkerState.MaintainingFighter => wrenchStatusSprite,
            WorkerState.Charging => chargingStatusSprite,
            _ => null
        };
        overheadStatusRenderer.sprite = desiredSprite;
        float interval = Mathf.Max(0.05f, statusIconBlinkInterval);
        overheadStatusRenderer.enabled = desiredSprite != null &&
                                         Time.timeAsDouble % (interval * 2.0) < interval;
    }

    private void OnValidate()
    {
        moveSpeed = Mathf.Max(0f, moveSpeed);
        arriveDistance = Mathf.Max(0.001f, arriveDistance);
        miningDuration = Mathf.Max(0f, miningDuration);
        depositDuration = Mathf.Max(0f, depositDuration);
        chargingDuration = Mathf.Max(0.01f, chargingDuration);
        fighterMaintenanceDuration = Mathf.Max(0f, fighterMaintenanceDuration);
        fighterMaintenanceHalfWidth = Mathf.Max(0f, fighterMaintenanceHalfWidth);
        minimumMaintenancePause = Mathf.Max(0f, minimumMaintenancePause);
        maximumMaintenancePause = Mathf.Max(minimumMaintenancePause, maximumMaintenancePause);
        maxBattery = Mathf.Max(0.01f, maxBattery);
        currentBattery = Mathf.Clamp(currentBattery, 0f, maxBattery);
        batteryDrainPerSecond = Mathf.Max(0f, batteryDrainPerSecond);
        lowBatteryThreshold = Mathf.Clamp(lowBatteryThreshold, 0f, maxBattery);
        chargeRatePerSecond = Mathf.Max(0f, chargeRatePerSecond);
        fleeDistance = Mathf.Max(0f, fleeDistance);
        fleePauseDuration = Mathf.Max(0f, fleePauseDuration);
        maximumIntegrity = Mathf.Max(1f, maximumIntegrity);
        currentIntegrity = Mathf.Clamp(currentIntegrity, 0f, maximumIntegrity);
        repairDuration = Mathf.Max(0f, repairDuration);
        observerInfluenceDistance = Mathf.Max(0f, observerInfluenceDistance);
        observerWorkEfficiencyMultiplier = Mathf.Max(1f, observerWorkEfficiencyMultiplier);
        minimumWorkTimeBeforeCuriosity = Mathf.Max(0f, minimumWorkTimeBeforeCuriosity);
        workTimeForMaximumCuriosityChance = Mathf.Max(0.01f, workTimeForMaximumCuriosityChance);
        maximumCuriosityChance = Mathf.Clamp(maximumCuriosityChance, 0f, 0.25f);
        curiosityDecisionInterval = Mathf.Max(1f, curiosityDecisionInterval);
        curiosityCooldown = Mathf.Max(0f, curiosityCooldown);
        minimumCuriosityDuration = Mathf.Max(0.1f, minimumCuriosityDuration);
        maximumCuriosityDuration = Mathf.Max(minimumCuriosityDuration, maximumCuriosityDuration);
        curiosityHalfWidth = Mathf.Max(0f, curiosityHalfWidth);
        minimumObservationPause = Mathf.Max(0.1f, minimumObservationPause);
        maximumObservationPause = Mathf.Max(minimumObservationPause, maximumObservationPause);
        minimumCuriosityBatteryRatio = Mathf.Clamp01(minimumCuriosityBatteryRatio);
        minimumCuriosityIntegrityRatio = Mathf.Clamp01(minimumCuriosityIntegrityRatio);
        statusIconBlinkInterval = Mathf.Max(0.05f, statusIconBlinkInterval);
        sceneEdgePadding = Mathf.Max(0f, sceneEdgePadding);
        maximumHiddenInBaseDuration = Mathf.Max(1f, maximumHiddenInBaseDuration);
    }
}
