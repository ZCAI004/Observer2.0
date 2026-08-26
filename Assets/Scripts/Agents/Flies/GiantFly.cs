using UnityEngine;

/// <summary>
/// Represents the fly colony hub, storing resources and producing roaming alien flies.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(SpriteRenderer), typeof(Animator))]
public class GiantFly : MonoBehaviour
{
    private static readonly int IsMovingHash = Animator.StringToHash("isMoving");

    [Header("Territory")]
    [SerializeField, Min(0f)] private float roamingHalfWidth = 2.5f;
    [SerializeField, Min(0.01f)] private float moveSpeed = 1.6f;
    [SerializeField, Min(0f)] private float minimumIdleTime = 1.2f;
    [SerializeField, Min(0f)] private float maximumIdleTime = 3f;
    [SerializeField, Min(0.001f)] private float stoppingDistance = 0.08f;

    [Header("Stone Storage")]
    [SerializeField, Min(0)] private int stoneCapacity = 20;
    [SerializeField, Min(0)] private int storedStone = 8;
    [SerializeField, Min(0)] private int metalCapacity = 20;
    [SerializeField, Min(0)] private int storedMetal;
    [SerializeField, Min(1)] private int survivalStoneCost = 1;
    [SerializeField, Min(1f)] private float survivalConsumptionInterval = 30f;
    [SerializeField, Min(0f)] private float maximumSurvival = 100f;
    [SerializeField, Min(0f)] private float currentSurvival = 100f;
    [SerializeField, Min(0f)] private float starvationDamage = 10f;

    [Header("Fly Production")]
    [SerializeField] private GameObject flyPrefab;
    [SerializeField] private Vector2 productionOffset = new Vector2(0.03125f, -0.34375f);
    [SerializeField, Min(0)] private int initialFlyCount = 1;
    [SerializeField, Min(1)] private int maximumActiveFlies = 3;
    [SerializeField, Min(1)] private int flyStoneCost = 3;
    [SerializeField, Min(0.01f)] private float minimumProductionInterval = 12f;
    [SerializeField, Min(0.01f)] private float maximumProductionInterval = 22f;
    [SerializeField, Min(0.1f)] private float extinctionRecoveryDelay = 3f;

    [Header("Animation")]
    [SerializeField] private Animator animator;
    [SerializeField] private SpriteRenderer spriteRenderer;
    [SerializeField] private Sprite threatFrameSprite;

    private float homeX;
    private float fixedY;
    private float destinationX;
    private double idleUntil;
    private float productionTimer;
    private float survivalTimer;
    private bool moving;
    private SpriteRenderer threatFrameRenderer;

    public int StoredStone => storedStone;
    public int StoredMetal => storedMetal;
    public int StoneCapacity => stoneCapacity;
    public float ProductionResourceRatio => stoneCapacity > 0 ? storedStone / (float)stoneCapacity : 0f;
    public int ActiveFlyCount
    {
        get
        {
            int count = 0;
            foreach (AlienFly fly in AlienFly.ActiveInstances)
                if (fly != null && !fly.IsDead) count++;
            return count;
        }
    }
    public float ColonyHealthRatio => maximumActiveFlies > 0 ? ActiveFlyCount / (float)maximumActiveFlies : 0f;
    public float SurvivalRatio => maximumSurvival > 0f ? currentSurvival / maximumSurvival : 0f;
    public bool IsStarving => storedStone < survivalStoneCost;

    private void Awake()
    {
        if (animator == null) animator = GetComponent<Animator>();
        if (spriteRenderer == null) spriteRenderer = GetComponent<SpriteRenderer>();
        homeX = transform.position.x;
        fixedY = transform.position.y;
        destinationX = homeX;
        storedStone = Mathf.Clamp(storedStone, 0, stoneCapacity);
        storedMetal = Mathf.Clamp(storedMetal, 0, metalCapacity);
        currentSurvival = Mathf.Clamp(currentSurvival, 0f, maximumSurvival);
        idleUntil = Time.timeAsDouble + Random.Range(minimumIdleTime, maximumIdleTime);
        survivalTimer = survivalConsumptionInterval;
        ResetProductionTimer();
        CreateThreatFrame();
    }

    private void Start()
    {
        int required = Mathf.Clamp(initialFlyCount, 0, maximumActiveFlies);
        while (ActiveFlyCount < required)
            if (!SpawnFly(false)) break;
    }

    private void Update()
    {
        UpdateSurvival();
        // Production must keep ticking even at zero survival. Otherwise a
        // simultaneous starvation and colony extinction can never recover.
        UpdateFlyProduction();
        if (threatFrameRenderer != null) threatFrameRenderer.enabled = currentSurvival > 0f;
        if (currentSurvival <= 0f)
        {
            SetMoving(false);
            return;
        }

        if (!moving && Time.timeAsDouble >= idleUntil) PickRoamingDestination();
        if (!moving) return;

        float oldX = transform.position.x;
        float newX = Mathf.MoveTowards(oldX, destinationX, moveSpeed * Time.deltaTime);
        transform.position = new Vector3(newX, fixedY, transform.position.z);
        float delta = newX - oldX;
        if (Mathf.Abs(delta) > 0.001f) spriteRenderer.flipX = delta < 0f;

        if (Mathf.Abs(newX - destinationX) <= stoppingDistance)
        {
            transform.position = new Vector3(destinationX, fixedY, transform.position.z);
            BeginIdle();
        }
    }

    public int StoreStone(int amount)
    {
        int accepted = Mathf.Min(Mathf.Max(0, amount), stoneCapacity - storedStone);
        storedStone += accepted;
        return accepted;
    }

    public int StoreMetal(int amount)
    {
        int accepted = Mathf.Min(Mathf.Max(0, amount), metalCapacity - storedMetal);
        storedMetal += accepted;
        return accepted;
    }

    private void UpdateSurvival()
    {
        survivalTimer -= Time.deltaTime;
        if (survivalTimer > 0f) return;
        survivalTimer = survivalConsumptionInterval;

        if (storedStone >= survivalStoneCost)
        {
            storedStone -= survivalStoneCost;
            currentSurvival = Mathf.Min(maximumSurvival, currentSurvival + survivalStoneCost);
        }
        else
        {
            currentSurvival = Mathf.Max(0f, currentSurvival - starvationDamage);
            FactionDangerSystem.Instance?.ReportDanger(FactionDangerSystem.Faction.Flies, 0.5f);
        }
    }

    private void UpdateFlyProduction()
    {
        int activeFlyCount = ActiveFlyCount;
        if (activeFlyCount == 0)
            productionTimer = Mathf.Min(productionTimer, extinctionRecoveryDelay);

        productionTimer -= Time.deltaTime;
        if (productionTimer > 0f || moving) return;
        if (activeFlyCount >= maximumActiveFlies)
        {
            productionTimer = 1f;
            return;
        }

        // Prevent a permanent extinction loop: without a living collector the
        // colony cannot earn the stone needed to restart. The first recovery
        // Fly is free; all later production still consumes stone normally.
        if (activeFlyCount == 0)
        {
            if (SpawnFly(false)) ResetProductionTimer();
            else productionTimer = 1f;
            return;
        }

        if (storedStone < flyStoneCost + survivalStoneCost)
        {
            productionTimer = 2f;
            return;
        }
        if (SpawnFly(true)) ResetProductionTimer();
    }

    private bool SpawnFly(bool consumeStone)
    {
        if (flyPrefab == null) return false;
        if (consumeStone)
        {
            if (storedStone < flyStoneCost + survivalStoneCost) return false;
            storedStone -= flyStoneCost;
        }
        Instantiate(flyPrefab, transform.position + (Vector3)productionOffset, Quaternion.identity);
        return true;
    }

    private void ResetProductionTimer()
    {
        productionTimer = Random.Range(minimumProductionInterval, maximumProductionInterval);
    }

    private void PickRoamingDestination()
    {
        destinationX = homeX + Random.Range(-roamingHalfWidth, roamingHalfWidth);
        SetMoving(true);
    }

    private void BeginIdle()
    {
        SetMoving(false);
        idleUntil = Time.timeAsDouble + Random.Range(minimumIdleTime, maximumIdleTime);
    }

    private void SetMoving(bool value)
    {
        moving = value;
        if (animator != null) animator.SetBool(IsMovingHash, value);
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

    private void OnValidate()
    {
        roamingHalfWidth = Mathf.Max(0f, roamingHalfWidth);
        moveSpeed = Mathf.Max(0.01f, moveSpeed);
        minimumIdleTime = Mathf.Max(0f, minimumIdleTime);
        maximumIdleTime = Mathf.Max(minimumIdleTime, maximumIdleTime);
        stoneCapacity = Mathf.Max(0, stoneCapacity);
        storedStone = Mathf.Clamp(storedStone, 0, stoneCapacity);
        metalCapacity = Mathf.Max(0, metalCapacity);
        storedMetal = Mathf.Clamp(storedMetal, 0, metalCapacity);
        survivalConsumptionInterval = Mathf.Max(1f, survivalConsumptionInterval);
        maximumSurvival = Mathf.Max(0f, maximumSurvival);
        currentSurvival = Mathf.Clamp(currentSurvival, 0f, maximumSurvival);
        survivalStoneCost = Mathf.Max(1, survivalStoneCost);
        starvationDamage = Mathf.Max(0f, starvationDamage);
        maximumActiveFlies = Mathf.Max(1, maximumActiveFlies);
        initialFlyCount = Mathf.Clamp(initialFlyCount, 0, maximumActiveFlies);
        flyStoneCost = Mathf.Max(1, flyStoneCost);
        minimumProductionInterval = Mathf.Max(0.01f, minimumProductionInterval);
        maximumProductionInterval = Mathf.Max(minimumProductionInterval, maximumProductionInterval);
        extinctionRecoveryDelay = Mathf.Max(0.1f, extinctionRecoveryDelay);
    }
}
