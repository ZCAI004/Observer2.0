using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Controls one in-world Observer avatar driven by a detected viewer's position and activity.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(SpriteRenderer), typeof(Animator))]
public class ObserverBot : MonoBehaviour, IBaseDoorAgent
{
    private static readonly List<ObserverBot> activeInstances = new List<ObserverBot>();
    private static readonly int IsMovingHash = Animator.StringToHash("isMoving");
    private static readonly int HeartHash = Animator.StringToHash("triggerHeart");
    private static readonly int SmileHash = Animator.StringToHash("triggerSmile");
    private static readonly int ObserveHash = Animator.StringToHash("triggerObserve");

    private enum BotState
    {
        WaitingInsideBase,
        Active,
        ReturningToBase,
        WaitingAtDoor,
        EnteredBase
    }

    private enum ProximityReaction
    {
        None,
        ObserveFly,
        HeartRobot
    }

    public enum UiReaction
    {
        None,
        Cheers,
        Shocked
    }

    [Header("Movement")]
    [SerializeField, Min(0.01f)] private float moveSpeed = 2.2f;
    [SerializeField, Min(0.01f)] private float movementSmoothTime = 0.35f;
    [SerializeField, Min(0.001f)] private float stoppingDistance = 0.08f;
    [SerializeField, Min(0f)] private float destinationDeadZone = 0.12f;

    [Header("Animation")]
    [SerializeField] private Animator animator;
    [SerializeField] private SpriteRenderer spriteRenderer;

    [Header("Observer Marker")]
    [SerializeField] private Sprite observerMarkerSprite;
    [SerializeField] private Vector2 observerMarkerOffset = new Vector2(0f, 1.35f);
    [SerializeField, Min(0.05f)] private float observerMarkerBlinkInterval = 0.35f;

    [Header("Reactions")]
    [SerializeField, Min(0f)] private float flyReactionDistance = 2f;
    [SerializeField, Min(0f)] private float robotReactionDistance = 2f;
    [SerializeField, Range(0f, 1f)] private float smileMotionThreshold = 0.18f;
    [SerializeField, Min(0f)] private float reactionCooldown = 4f;
    [SerializeField, Min(0f)] private float reactionPauseDuration = 1.6f;

    private ObserverBotManager owner;
    private BaseDoorController baseDoor;
    private Vector3 destination;
    private BotState state = BotState.WaitingInsideBase;
    private bool leaveRequested;
    private float latestMotion;
    private float reactionCooldownRemaining;
    private float reactionPauseRemaining;
    private float horizontalVelocity;
    private ProximityReaction proximityReaction;
    private bool proximityReactionPending;
    private UiReaction currentUiReaction;
    private GiantFly giantFly;
    private SpriteRenderer observerMarkerRenderer;

    public int ObserverId { get; private set; }
    public bool CanUseBaseDoor => isActiveAndEnabled && state != BotState.EnteredBase;
    public bool IsActivelyObserving => IsInfluencingWorld;
    public bool IsReturningToBase => state == BotState.ReturningToBase || state == BotState.WaitingAtDoor;
    private bool IsInfluencingWorld =>
        isActiveAndEnabled &&
        state == BotState.Active &&
        spriteRenderer != null &&
        spriteRenderer.enabled;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetActiveInstances() => activeInstances.Clear();

    private void OnEnable()
    {
        if (!activeInstances.Contains(this))
            activeInstances.Add(this);
    }

    private void OnDisable() => activeInstances.Remove(this);

    public static bool IsAnyActiveWithinX(float worldX, float distance)
    {
        float allowedDistance = Mathf.Max(0f, distance);
        foreach (ObserverBot observer in activeInstances)
        {
            if (observer != null && observer.IsInfluencingWorld &&
                Mathf.Abs(observer.transform.position.x - worldX) <= allowedDistance)
                return true;
        }

        return false;
    }

    public static bool HasActiveObserver
    {
        get
        {
            foreach (ObserverBot observer in activeInstances)
            {
                if (observer != null && observer.IsInfluencingWorld)
                    return true;
            }

            return false;
        }
    }

    public static UiReaction ActiveUiReaction
    {
        get
        {
            UiReaction result = UiReaction.None;
            foreach (ObserverBot observer in activeInstances)
            {
                if (observer == null || !observer.IsInfluencingWorld || observer.reactionPauseRemaining <= 0f)
                    continue;

                // If multiple observers are enabled later, a shocked reaction
                // takes priority because it represents nearby danger.
                if (observer.currentUiReaction == UiReaction.Shocked)
                    return UiReaction.Shocked;
                if (observer.currentUiReaction == UiReaction.Cheers)
                    result = UiReaction.Cheers;
            }

            return result;
        }
    }

    private void Awake()
    {
        if (animator == null)
            animator = GetComponent<Animator>();
        if (spriteRenderer == null)
            spriteRenderer = GetComponent<SpriteRenderer>();
        CreateObserverMarker();
        giantFly = FindFirstObjectByType<GiantFly>();
    }

    public void Initialize(int observerId, Vector3 target, BaseDoorController door, ObserverBotManager manager)
    {
        ObserverId = observerId;
        destination = target;
        baseDoor = door;
        owner = manager;
        state = BotState.WaitingInsideBase;
        leaveRequested = false;

        transform.position = door.DoorwayPosition;
        spriteRenderer.enabled = false;
        SetMoving(false);

        if (!door.RequestExit(this))
            OnBaseDoorOpened(false);
    }

    public void SetDestination(Vector3 target)
    {
        destination = target;
    }

    public void ApplyObserverInput(Vector3 target, float motion, float idleTime)
    {
        // The manager owns presence and energy; this component only interprets position and activity.
        if (Mathf.Abs(target.x - destination.x) >= destinationDeadZone)
            destination = new Vector3(target.x, destination.y, destination.z);
        latestMotion = Mathf.Clamp01(motion);

        // A renewed signal can cancel the return while the bot is still outside.
        if (state == BotState.ReturningToBase)
        {
            leaveRequested = false;
            state = BotState.Active;
        }
    }

    public void ReturnToBase()
    {
        if (state == BotState.EnteredBase || state == BotState.ReturningToBase || state == BotState.WaitingAtDoor)
            return;

        leaveRequested = true;
        proximityReaction = ProximityReaction.None;
        proximityReactionPending = false;
        reactionPauseRemaining = 0f;
        currentUiReaction = UiReaction.None;
        state = BotState.ReturningToBase;
        destination = baseDoor.DoorwayPosition;
    }

    public void ShowHeart()
    {
        StartReaction(HeartHash, UiReaction.Cheers);
    }

    public void ShowSmile()
    {
        StartReaction(SmileHash, UiReaction.Cheers);
    }

    public void ShowObserve()
    {
        StartReaction(ObserveHash, UiReaction.Shocked);
    }

    private void StartReaction(int triggerHash, UiReaction uiReaction)
    {
        if (animator != null)
            animator.SetTrigger(triggerHash);
        currentUiReaction = uiReaction;
        reactionPauseRemaining = reactionPauseDuration;
    }

    public void OnBaseDoorOpened(bool enteringBase)
    {
        if (enteringBase)
        {
            state = BotState.EnteredBase;
            SetMoving(false);
            spriteRenderer.enabled = false;
            owner.NotifyBotEnteredBase(this);
            return;
        }

        spriteRenderer.enabled = true;
        state = leaveRequested ? BotState.ReturningToBase : BotState.Active;
        if (leaveRequested)
            destination = baseDoor.DoorwayPosition;
    }

    private void Update()
    {
        UpdateObserverMarker();
        reactionCooldownRemaining = Mathf.Max(0f, reactionCooldownRemaining - Time.deltaTime);
        reactionPauseRemaining = Mathf.Max(0f, reactionPauseRemaining - Time.deltaTime);
        if (reactionPauseRemaining <= 0f)
            currentUiReaction = UiReaction.None;

        if (state != BotState.Active && state != BotState.ReturningToBase)
            return;

        if (state == BotState.Active)
        {
            UpdateReaction();
            if (reactionPauseRemaining > 0f)
            {
                horizontalVelocity = 0f;
                SetMoving(false);
                return;
            }
        }

        Vector3 delta = destination - transform.position;
        bool hasDistance = delta.sqrMagnitude > stoppingDistance * stoppingDistance;
        SetMoving(hasDistance);

        if (!hasDistance)
        {
            horizontalVelocity = 0f;
            if (state == BotState.ReturningToBase)
            {
                state = BotState.WaitingAtDoor;
                SetMoving(false);
                if (!baseDoor.RequestEntry(this))
                    OnBaseDoorOpened(true);
            }
            return;
        }

        float newX = Mathf.SmoothDamp(
            transform.position.x,
            destination.x,
            ref horizontalVelocity,
            movementSmoothTime,
            moveSpeed,
            Time.deltaTime);
        transform.position = new Vector3(newX, transform.position.y, transform.position.z);
        if (Mathf.Abs(delta.x) > 0.001f)
            spriteRenderer.flipX = delta.x < 0f;
    }

    private void SetMoving(bool moving)
    {
        if (animator != null)
            animator.SetBool(IsMovingHash, moving);
    }

    private void CreateObserverMarker()
    {
        if (spriteRenderer == null || observerMarkerSprite == null)
            return;

        GameObject markerObject = new GameObject("Observer Marker");
        markerObject.transform.SetParent(transform, false);
        markerObject.transform.localPosition = observerMarkerOffset;

        observerMarkerRenderer = markerObject.AddComponent<SpriteRenderer>();
        observerMarkerRenderer.sprite = observerMarkerSprite;
        observerMarkerRenderer.sortingLayerID = spriteRenderer.sortingLayerID;
        observerMarkerRenderer.sortingOrder = spriteRenderer.sortingOrder + 2;
        observerMarkerRenderer.maskInteraction = spriteRenderer.maskInteraction;
        observerMarkerRenderer.enabled = false;
    }

    private void UpdateObserverMarker()
    {
        if (observerMarkerRenderer == null)
            return;

        bool observerIsVisible = spriteRenderer != null &&
                                 spriteRenderer.enabled &&
                                 state != BotState.WaitingInsideBase &&
                                 state != BotState.EnteredBase;
        bool blinkOn = Time.timeAsDouble % (observerMarkerBlinkInterval * 2.0) <
                       observerMarkerBlinkInterval;
        observerMarkerRenderer.enabled = observerIsVisible && blinkOn;
    }

    private void UpdateReaction()
    {
        ProximityReaction desiredReaction = GetProximityReaction();
        if (desiredReaction != proximityReaction)
        {
            proximityReaction = desiredReaction;
            proximityReactionPending = desiredReaction != ProximityReaction.None;
        }

        if (proximityReactionPending && reactionCooldownRemaining <= 0f)
        {
            if (proximityReaction == ProximityReaction.ObserveFly)
                ShowObserve();
            else if (proximityReaction == ProximityReaction.HeartRobot)
                ShowHeart();

            proximityReactionPending = false;
            reactionCooldownRemaining = reactionCooldown;
            return;
        }

        // Webcam motion remains a fallback when no nearby Agent provides a
        // more meaningful contextual reaction.
        if (proximityReaction == ProximityReaction.None &&
            reactionCooldownRemaining <= 0f &&
            latestMotion > 0.01f &&
            latestMotion >= smileMotionThreshold)
        {
            ShowSmile();
            reactionCooldownRemaining = reactionCooldown;
        }
    }

    private ProximityReaction GetProximityReaction()
    {
        // Threatening fly reactions take precedence over friendly robot reactions.
        float observerX = transform.position.x;

        foreach (AlienFly fly in AlienFly.ActiveInstances)
        {
            if (fly != null && fly.IsTargetable &&
                Mathf.Abs(observerX - fly.transform.position.x) <= flyReactionDistance)
                return ProximityReaction.ObserveFly;
        }

        if (giantFly == null)
            giantFly = FindFirstObjectByType<GiantFly>();
        if (giantFly != null &&
            Mathf.Abs(observerX - giantFly.transform.position.x) <= flyReactionDistance)
            return ProximityReaction.ObserveFly;

        WorkerBot worker = WorkerBot.Instance;
        if (worker != null && worker.IsOperational &&
            Mathf.Abs(observerX - worker.transform.position.x) <= robotReactionDistance)
            return ProximityReaction.HeartRobot;

        GuardBot guard = GuardBot.Instance;
        if (guard != null && guard.IsOperational &&
            Mathf.Abs(observerX - guard.transform.position.x) <= robotReactionDistance)
            return ProximityReaction.HeartRobot;

        return ProximityReaction.None;
    }

    private void OnValidate()
    {
        moveSpeed = Mathf.Max(0.01f, moveSpeed);
        movementSmoothTime = Mathf.Max(0.01f, movementSmoothTime);
        stoppingDistance = Mathf.Max(0.001f, stoppingDistance);
        destinationDeadZone = Mathf.Max(0f, destinationDeadZone);
        observerMarkerBlinkInterval = Mathf.Max(0.05f, observerMarkerBlinkInterval);
        flyReactionDistance = Mathf.Max(0f, flyReactionDistance);
        robotReactionDistance = Mathf.Max(0f, robotReactionDistance);
        smileMotionThreshold = Mathf.Clamp01(smileMotionThreshold);
        reactionCooldown = Mathf.Max(0f, reactionCooldown);
        reactionPauseDuration = Mathf.Max(0f, reactionPauseDuration);
    }
}
