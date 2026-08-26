using System.Collections;
using UnityEngine;

/// <summary>
/// Exchanges delivered metal for fighter flights and requests worker maintenance after landing.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(SpriteRenderer), typeof(Animator))]
public class FighterFlightController : MonoBehaviour
{
    private static readonly int IdleStateHash = Animator.StringToHash("FighterIdle");
    private static readonly int TakeoffStateHash = Animator.StringToHash("FighterTakeoff");
    private static readonly int LandingStateHash = Animator.StringToHash("FighterLanding");

    public static FighterFlightController Instance { get; private set; }

    [Header("Resources")]
    [SerializeField, Min(1)] private int resourcesPerFlight = 3;
    [SerializeField] private BaseResourceStorage baseStorage;

    [Header("Animation")]
    [SerializeField] private Animator animator;

    [Header("Flight")]
    [SerializeField, Min(0.1f)] private float departureSpeed = 9f;
    [SerializeField, Min(0f)] private float departureAcceleration = 36f;
    [SerializeField, Min(0.1f)] private float maximumDepartureSpeed = 36f;
    [SerializeField, Min(0f)] private float returnDelay = 10f;
    [Tooltip("Matches the landing animation's 3-pixel step at 10 FPS and 16 pixels per unit.")]
    [SerializeField, Min(0.1f)] private float returnSpeed = 1.875f;
    [SerializeField, Min(1f)] private float departureFramesPerSecond = 24f;
    [SerializeField, Min(1f)] private float returnFramesPerSecond = 10f;
    [SerializeField, Min(0f)] private float offscreenMargin = 1f;
    [SerializeField] private Camera sceneCamera;

    [Header("Safety")]
    [SerializeField, Min(0f)] private float animationTimeoutPadding = 1f;
    [SerializeField, Min(0.1f)] private float fallbackAnimationTimeout = 5f;
    [SerializeField, Min(0.1f)] private float maintenanceRequestRetryInterval = 1f;
    [SerializeField, Min(0f)] private float maximumMaintenanceWaitDuration = 90f;

    private SpriteRenderer spriteRenderer;
    private Vector3 parkedPosition;
    private Coroutine flightRoutine;
    private Coroutine maintenanceWaitRoutine;
    private int deliveredResources;
    private bool awaitingMaintenance;

    public bool IsAway => flightRoutine != null;
    public bool IsAwaitingMaintenance => awaitingMaintenance;
    public int DeliveredResources => deliveredResources;
    public Vector3 ParkedPosition => parkedPosition;

    private void Awake()
    {
        if (Instance == null || Instance == this)
            Instance = this;

        spriteRenderer = GetComponent<SpriteRenderer>();
        if (animator == null) animator = GetComponent<Animator>();
        parkedPosition = transform.position;
        if (baseStorage == null) baseStorage = FindFirstObjectByType<BaseResourceStorage>();
        if (sceneCamera == null) sceneCamera = Camera.main;
    }

    private void OnEnable()
    {
        if (Instance == null || Instance == this)
            Instance = this;

        if (animator != null)
        {
            animator.speed = 1f;
            animator.Play(IdleStateHash, 0, 0f);
            animator.Update(0f);
        }

        if (awaitingMaintenance && maintenanceWaitRoutine == null)
            maintenanceWaitRoutine = StartCoroutine(WaitForMaintenance());
        else if (!awaitingMaintenance)
            TryBeginFlight();
    }

    private void OnDisable()
    {
        bool interruptedFlight = flightRoutine != null;
        StopAllCoroutines();
        flightRoutine = null;
        maintenanceWaitRoutine = null;

        if (interruptedFlight)
            awaitingMaintenance = true;

        if (animator != null)
            animator.speed = 1f;
        if (spriteRenderer != null)
            spriteRenderer.enabled = true;
        transform.position = parkedPosition;

        if (Instance == this)
            Instance = null;
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    public void NotifyWorkerDeposit(BaseResourceStorage storage, int amount)
    {
        if (amount <= 0) return;
        if (baseStorage == null) baseStorage = storage;
        deliveredResources += amount;
        TryBeginFlight();
    }

    private void TryBeginFlight()
    {
        // Reserve the resource cost before starting the asynchronous flight cycle.
        if (flightRoutine != null || awaitingMaintenance || deliveredResources < resourcesPerFlight) return;
        if (baseStorage != null && !baseStorage.TryTakeMetal(resourcesPerFlight)) return;

        deliveredResources -= resourcesPerFlight;
        flightRoutine = StartCoroutine(FlightCycle());
    }

    private IEnumerator FlightCycle()
    {
        parkedPosition = transform.position;
        transform.position = parkedPosition;

        yield return PlayAnimation(TakeoffStateHash);

        Vector3 departurePosition = parkedPosition;
        float leftEdge = GetCameraLeftEdge();
        float departureTargetX = leftEdge - spriteRenderer.bounds.extents.x - offscreenMargin;
        float currentDepartureSpeed = departureSpeed;
        float departureFrameDuration = 1f / departureFramesPerSecond;
        WaitForSeconds departureFrameDelay = new WaitForSeconds(departureFrameDuration);
        while (departurePosition.x > departureTargetX)
        {
            currentDepartureSpeed = Mathf.MoveTowards(
                currentDepartureSpeed,
                maximumDepartureSpeed,
                departureAcceleration * departureFrameDuration);
            departurePosition.x = Mathf.MoveTowards(
                departurePosition.x,
                departureTargetX,
                currentDepartureSpeed * departureFrameDuration);
            transform.position = departurePosition;
            yield return departureFrameDelay;
        }

        spriteRenderer.enabled = false;
        yield return new WaitForSeconds(returnDelay);

        animator.speed = 0f;
        animator.Play(LandingStateHash, 0, 0f);
        animator.Update(0f);

        Vector3 returnPosition = new Vector3(
            parkedPosition.x,
            GetCameraTopEdge() + spriteRenderer.bounds.extents.y + offscreenMargin,
            parkedPosition.z);
        transform.position = returnPosition;
        spriteRenderer.enabled = true;

        float returnFrameDuration = 1f / returnFramesPerSecond;
        WaitForSeconds returnFrameDelay = new WaitForSeconds(returnFrameDuration);
        while (returnPosition.y > parkedPosition.y)
        {
            returnPosition.y = Mathf.MoveTowards(
                returnPosition.y,
                parkedPosition.y,
                returnSpeed * returnFrameDuration);
            transform.position = returnPosition;
            yield return returnFrameDelay;
        }

        transform.position = parkedPosition;
        animator.speed = 1f;
        yield return PlayAnimation(LandingStateHash);

        transform.position = parkedPosition;
        animator.Play(IdleStateHash, 0, 0f);
        animator.Update(0f);
        spriteRenderer.enabled = true;
        flightRoutine = null;
        awaitingMaintenance = true;
        maintenanceWaitRoutine = StartCoroutine(WaitForMaintenance());
    }

    public void NotifyMaintenanceComplete()
    {
        if (!awaitingMaintenance) return;
        awaitingMaintenance = false;
        if (maintenanceWaitRoutine != null)
        {
            StopCoroutine(maintenanceWaitRoutine);
            maintenanceWaitRoutine = null;
        }
        TryBeginFlight();
    }

    private IEnumerator WaitForMaintenance()
    {
        bool requestAccepted = false;
        float elapsed = 0f;
        float retryInterval = Mathf.Max(0.1f, maintenanceRequestRetryInterval);
        WaitForSeconds retryDelay = new WaitForSeconds(retryInterval);

        // Retry until the worker is free; the timeout prevents a missing worker from stalling forever.
        while (awaitingMaintenance)
        {
            if (!requestAccepted)
            {
                WorkerBot worker = WorkerBot.Instance;
                requestAccepted = worker != null && worker.RequestFighterMaintenance();
            }

            if (maximumMaintenanceWaitDuration > 0f && elapsed >= maximumMaintenanceWaitDuration)
            {
                Debug.LogWarning("Fighter maintenance timed out; releasing the Fighter to prevent a permanent lock.", this);
                awaitingMaintenance = false;
                maintenanceWaitRoutine = null;
                TryBeginFlight();
                yield break;
            }

            yield return retryDelay;
            elapsed += retryInterval;
        }

        maintenanceWaitRoutine = null;
    }

    private IEnumerator PlayAnimation(int stateHash)
    {
        animator.speed = 1f;
        animator.Play(stateHash, 0, 0f);
        animator.Update(0f);
        yield return null;

        // Derive the normal wait from the clip but retain a fallback for missing animator states.
        AnimatorStateInfo initialState = animator.GetCurrentAnimatorStateInfo(0);
        float timeout = initialState.shortNameHash == stateHash && initialState.length > 0f
            ? initialState.length + animationTimeoutPadding
            : fallbackAnimationTimeout;
        float elapsed = 0f;

        while (true)
        {
            AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(0);
            if (state.shortNameHash != stateHash || state.normalizedTime >= 1f) break;

            elapsed += Time.deltaTime;
            if (elapsed >= timeout)
            {
                Debug.LogWarning("Fighter animation timed out; continuing the flight cycle to prevent a permanent lock.", this);
                break;
            }
            yield return null;
        }

    }

    private float GetCameraLeftEdge()
    {
        Camera activeCamera = sceneCamera != null ? sceneCamera : Camera.main;
        if (activeCamera == null) return parkedPosition.x - 20f;
        return activeCamera.transform.position.x - activeCamera.orthographicSize * activeCamera.aspect;
    }

    private float GetCameraTopEdge()
    {
        Camera activeCamera = sceneCamera != null ? sceneCamera : Camera.main;
        if (activeCamera == null) return parkedPosition.y + 10f;
        return activeCamera.transform.position.y + activeCamera.orthographicSize;
    }

    private void OnValidate()
    {
        resourcesPerFlight = Mathf.Max(1, resourcesPerFlight);
        departureSpeed = Mathf.Max(0.1f, departureSpeed);
        departureAcceleration = Mathf.Max(0f, departureAcceleration);
        maximumDepartureSpeed = Mathf.Max(departureSpeed, maximumDepartureSpeed);
        returnDelay = Mathf.Max(0f, returnDelay);
        returnSpeed = Mathf.Max(0.1f, returnSpeed);
        departureFramesPerSecond = Mathf.Max(1f, departureFramesPerSecond);
        returnFramesPerSecond = Mathf.Max(1f, returnFramesPerSecond);
        offscreenMargin = Mathf.Max(0f, offscreenMargin);
        animationTimeoutPadding = Mathf.Max(0f, animationTimeoutPadding);
        fallbackAnimationTimeout = Mathf.Max(0.1f, fallbackAnimationTimeout);
        maintenanceRequestRetryInterval = Mathf.Max(0.1f, maintenanceRequestRetryInterval);
        maximumMaintenanceWaitDuration = Mathf.Max(0f, maximumMaintenanceWaitDuration);
    }
}
