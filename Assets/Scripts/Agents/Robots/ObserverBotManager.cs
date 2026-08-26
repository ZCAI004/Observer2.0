using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Converts observer input into robot lifecycles, including entry, energy depletion, and recovery.
/// </summary>
[DisallowMultipleComponent]
public class ObserverBotManager : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private BaseDoorController baseDoor;
    [SerializeField] private ObserverBot observerBotPrefab;
    [SerializeField] private Transform leftPoint;
    [SerializeField] private Transform centerPoint;
    [SerializeField] private Transform rightPoint;

    [Header("Movement Bounds")]
    [SerializeField] private SpriteRenderer sceneBoundsRenderer;
    [SerializeField, Min(0f)] private float edgePadding = 1f;

    [Header("Webcam Position Mapping")]
    [Tooltip("The webcam margin that is expanded to the scene edge. For example, 0.18 maps face X 0.18-0.82 across the full scene.")]
    [SerializeField, Range(0f, 0.45f)] private float webcamEdgeMargin = 0.18f;

    [Header("Capacity")]
    [SerializeField, Range(1, 4)] private int maximumObservers = 1;

    [Header("Observer Energy Cycle")]
    [SerializeField, Min(1f)] private float maximumActiveDuration = 60f;
    [SerializeField, Min(0f)] private float recoveryDuration = 10f;

    [Header("Observer Entry")]
    [SerializeField, Min(0f)] private float entryAnnouncementDuration = 6f;

    private readonly Dictionary<int, ObserverBot> activeBots = new Dictionary<int, ObserverBot>();
    private readonly Dictionary<int, ObserverSignalManager.ObserverInputState> desiredInputs =
        new Dictionary<int, ObserverSignalManager.ObserverInputState>();
    private readonly Dictionary<int, float> activeDurations = new Dictionary<int, float>();
    private readonly Dictionary<int, float> recoveryTimes = new Dictionary<int, float>();
    private readonly Dictionary<int, float> entryAnnouncementTimes = new Dictionary<int, float>();
    private readonly HashSet<int> depletedObserverIds = new HashSet<int>();
    private readonly HashSet<int> entryAnnouncementCompleted = new HashSet<int>();
    private readonly HashSet<int> statusUiUnlockedObserverIds = new HashSet<int>();
    private readonly List<int> staleBotIds = new List<int>();
    private readonly List<int> recoveryObserverIds = new List<int>();
    private ObserverSignalManager signalManager;
    private bool hasStarted;
    private bool isSubscribed;

    public int ActiveCount
    {
        get
        {
            RemoveMissingBots();
            return activeBots.Count;
        }
    }

    public float GetEnergyRatio(int observerId = 0)
    {
        if (recoveryTimes.TryGetValue(observerId, out float recoveryRemaining))
        {
            if (recoveryDuration <= 0f) return 1f;
            return Mathf.Clamp01(1f - recoveryRemaining / recoveryDuration);
        }

        if (depletedObserverIds.Contains(observerId))
            return 0f;

        if (activeDurations.TryGetValue(observerId, out float activeDuration))
            return Mathf.Clamp01(1f - activeDuration / maximumActiveDuration);

        return 1f;
    }

    public bool IsObserverRecovering(int observerId = 0)
    {
        return recoveryTimes.ContainsKey(observerId);
    }

    public bool IsEntryAnnouncementActive(int observerId = 0)
    {
        return entryAnnouncementTimes.ContainsKey(observerId);
    }

    public bool ShouldShowObserverStatus(int observerId = 0)
    {
        return statusUiUnlockedObserverIds.Contains(observerId) &&
               desiredInputs.TryGetValue(observerId, out ObserverSignalManager.ObserverInputState input) &&
               input.IsPresent;
    }

    private void OnEnable()
    {
        if (hasStarted)
            SubscribeToSignal();
    }

    private void Start()
    {
        hasStarted = true;
        SubscribeToSignal();
    }

    private void Update()
    {
        // Recover automatically if the signal manager is created later or is
        // replaced while the installation keeps running.
        if (!isSubscribed || signalManager == null)
        {
            isSubscribed = false;
            SubscribeToSignal();
        }

        UpdateEntryAnnouncements();
        UpdateObserverEnergy();
        UpdateRecoveryTimers();
    }

    private void OnDisable() => UnsubscribeFromSignal();

    private void OnDestroy() => UnsubscribeFromSignal();

    private void SubscribeToSignal()
    {
        if (isSubscribed) return;
        signalManager = ObserverSignalManager.Instance;
        if (signalManager == null) return;

        signalManager.InputChanged += HandleSingleObserverInput;
        isSubscribed = true;
        HandleSingleObserverInput(signalManager.CurrentInput);
    }

    private void UnsubscribeFromSignal()
    {
        if (isSubscribed && signalManager != null)
            signalManager.InputChanged -= HandleSingleObserverInput;
        isSubscribed = false;
    }

    private void HandleSingleObserverInput(ObserverSignalManager.ObserverInputState input)
    {
        UpdateObserver(0, input);
    }

    public bool UpdateObserver(int observerId, ObserverSignalManager.ObserverInputState input)
    {
        // The current OSC bridge supplies ID 0; accepting an ID here keeps the lifecycle logic
        // ready for future multi-viewer tracking without changing individual bot behaviour.
        RemoveMissingBots();

        if (!input.IsPresent)
        {
            LeaveObserver(observerId);
            return false;
        }

        desiredInputs[observerId] = input;

        // Keep incoming webcam data current, but do not let a continuous face
        // signal cancel a battery-depleted return or bypass the recovery time.
        if (depletedObserverIds.Contains(observerId) || recoveryTimes.ContainsKey(observerId))
            return false;

        Vector3 target = GetContinuousPosition(input.PositionX);

        if (activeBots.TryGetValue(observerId, out ObserverBot existing) && existing != null)
        {
            // A newly detected viewer must finish the announcement before an
            // Observer that was already returning can become active again.
            if (!entryAnnouncementCompleted.Contains(observerId))
            {
                BeginEntryAnnouncement(observerId);
                return false;
            }

            if (existing.IsReturningToBase)
                return false;

            existing.ApplyObserverInput(target, input.Motion, input.IdleTime);
            return true;
        }

        activeBots.Remove(observerId);
        if (activeBots.Count >= maximumObservers || observerBotPrefab == null || baseDoor == null)
            return false;

        if (!entryAnnouncementCompleted.Contains(observerId))
        {
            BeginEntryAnnouncement(observerId);
            return false;
        }

        ObserverBot bot = Instantiate(observerBotPrefab, baseDoor.DoorwayPosition, Quaternion.identity);
        bot.name = "ObserverBot_" + observerId;
        activeBots.Add(observerId, bot);
        activeDurations[observerId] = 0f;
        bot.Initialize(observerId, target, baseDoor, this);
        bot.ApplyObserverInput(target, input.Motion, input.IdleTime);
        return true;
    }

    private void RemoveMissingBots()
    {
        staleBotIds.Clear();
        foreach (KeyValuePair<int, ObserverBot> pair in activeBots)
            if (pair.Value == null)
                staleBotIds.Add(pair.Key);

        foreach (int observerId in staleBotIds)
        {
            activeBots.Remove(observerId);
            activeDurations.Remove(observerId);
            depletedObserverIds.Remove(observerId);
        }
    }

    public void LeaveObserver(int observerId)
    {
        desiredInputs.Remove(observerId);
        entryAnnouncementTimes.Remove(observerId);
        entryAnnouncementCompleted.Remove(observerId);
        statusUiUnlockedObserverIds.Remove(observerId);
        if (activeBots.TryGetValue(observerId, out ObserverBot bot) && bot != null)
            bot.ReturnToBase();
    }

    private void BeginEntryAnnouncement(int observerId)
    {
        if (entryAnnouncementTimes.ContainsKey(observerId)) return;

        if (entryAnnouncementDuration <= 0f)
        {
            entryAnnouncementCompleted.Add(observerId);
            return;
        }

        entryAnnouncementTimes[observerId] = entryAnnouncementDuration;
    }

    private void UpdateEntryAnnouncements()
    {
        if (entryAnnouncementTimes.Count == 0) return;

        recoveryObserverIds.Clear();
        foreach (int observerId in entryAnnouncementTimes.Keys)
            recoveryObserverIds.Add(observerId);

        foreach (int observerId in recoveryObserverIds)
        {
            if (!desiredInputs.TryGetValue(observerId, out ObserverSignalManager.ObserverInputState input) ||
                !input.IsPresent)
            {
                entryAnnouncementTimes.Remove(observerId);
                entryAnnouncementCompleted.Remove(observerId);
                continue;
            }

            float remaining = entryAnnouncementTimes[observerId] - Time.deltaTime;
            if (remaining > 0f)
            {
                entryAnnouncementTimes[observerId] = remaining;
                continue;
            }

            entryAnnouncementTimes.Remove(observerId);
            entryAnnouncementCompleted.Add(observerId);
            UpdateObserver(observerId, input);
        }
    }

    public void NotifyBotEnteredBase(ObserverBot bot)
    {
        if (bot == null) return;

        if (activeBots.TryGetValue(bot.ObserverId, out ObserverBot registered) && registered == bot)
            activeBots.Remove(bot.ObserverId);

        int observerId = bot.ObserverId;
        bool batteryWasDepleted = depletedObserverIds.Remove(observerId);
        activeDurations.Remove(observerId);
        Destroy(bot.gameObject);

        if (batteryWasDepleted)
        {
            recoveryTimes[observerId] = recoveryDuration;
            return;
        }

        if (desiredInputs.TryGetValue(observerId, out ObserverSignalManager.ObserverInputState input))
            UpdateObserver(observerId, input);
    }

    private void UpdateObserverEnergy()
    {
        if (activeBots.Count == 0) return;

        foreach (KeyValuePair<int, ObserverBot> pair in activeBots)
        {
            int observerId = pair.Key;
            ObserverBot bot = pair.Value;
            if (bot == null)
                continue;

            // Unlock the status UI only after the robot has genuinely passed
            // through the Base door. Keep this unlocked during a battery
            // return/recharge as long as the viewer is still detected.
            if (bot.IsActivelyObserving)
                statusUiUnlockedObserverIds.Add(observerId);

            if (depletedObserverIds.Contains(observerId) || !bot.IsActivelyObserving)
                continue;

            activeDurations.TryGetValue(observerId, out float activeDuration);
            activeDuration += Time.deltaTime;
            activeDurations[observerId] = activeDuration;

            if (activeDuration < maximumActiveDuration) continue;

            depletedObserverIds.Add(observerId);
            activeDurations.Remove(observerId);
            bot.ReturnToBase();
        }
    }

    private void UpdateRecoveryTimers()
    {
        if (recoveryTimes.Count == 0) return;

        recoveryObserverIds.Clear();
        foreach (int observerId in recoveryTimes.Keys)
            recoveryObserverIds.Add(observerId);

        foreach (int observerId in recoveryObserverIds)
        {
            float remaining = Mathf.Max(0f, recoveryTimes[observerId] - Time.deltaTime);
            if (remaining > 0f)
            {
                recoveryTimes[observerId] = remaining;
                continue;
            }

            recoveryTimes.Remove(observerId);
            if (desiredInputs.TryGetValue(observerId, out ObserverSignalManager.ObserverInputState input) && input.IsPresent)
                UpdateObserver(observerId, input);
        }
    }

    private Vector3 GetContinuousPosition(float positionX)
    {
        positionX = ExpandWebcamPosition(positionX);

        if (sceneBoundsRenderer != null)
        {
            Bounds bounds = sceneBoundsRenderer.bounds;
            float leftX = bounds.min.x + edgePadding;
            float rightX = bounds.max.x - edgePadding;
            if (rightX < leftX)
            {
                leftX = bounds.center.x;
                rightX = bounds.center.x;
            }

            float y = centerPoint != null ? centerPoint.position.y : bounds.min.y;
            float z = centerPoint != null ? centerPoint.position.z : transform.position.z;
            float worldX = Mathf.Lerp(leftX, rightX, positionX);
            return new Vector3(Mathf.Clamp(worldX, leftX, rightX), y, z);
        }

        if (leftPoint == null && centerPoint == null && rightPoint == null)
            return Vector3.zero;

        Vector3 fallback = leftPoint != null ? leftPoint.position :
                           centerPoint != null ? centerPoint.position : rightPoint.position;
        Vector3 left = leftPoint != null ? leftPoint.position : fallback;
        Vector3 right = rightPoint != null ? rightPoint.position : fallback;
        Vector3 center = centerPoint != null ? centerPoint.position : Vector3.Lerp(left, right, 0.5f);

        return positionX <= 0.5f
            ? Vector3.Lerp(left, center, positionX * 2f)
            : Vector3.Lerp(center, right, (positionX - 0.5f) * 2f);
    }

    private float ExpandWebcamPosition(float positionX)
    {
        float clampedPosition = Mathf.Clamp01(positionX);
        float margin = Mathf.Clamp(webcamEdgeMargin, 0f, 0.45f);

        // Viewers rarely stand at the extreme edge of the camera image.
        // Expand the useful middle range while clamping the result so the
        // Observer can reach, but never move beyond, the scene boundaries.
        return Mathf.Clamp01(Mathf.InverseLerp(margin, 1f - margin, clampedPosition));
    }

    private void OnValidate()
    {
        maximumObservers = Mathf.Clamp(maximumObservers, 1, 4);
        edgePadding = Mathf.Max(0f, edgePadding);
        webcamEdgeMargin = Mathf.Clamp(webcamEdgeMargin, 0f, 0.45f);
        maximumActiveDuration = Mathf.Max(1f, maximumActiveDuration);
        recoveryDuration = Mathf.Max(0f, recoveryDuration);
        entryAnnouncementDuration = Mathf.Max(0f, entryAnnouncementDuration);
    }
}
